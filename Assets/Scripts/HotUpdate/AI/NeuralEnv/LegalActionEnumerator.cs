using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>动作类型（离散下标 → 桥接映射回 GameActions.*）。
    /// v2（2026-09-30 动作空间二期契约）：新增 HeroSkill/VoluntaryTrigger/PassPriority/
    /// RespondPlay/RespondActivate/Guard——模型获得效果发动时机（自愿桶）
    /// 与对方回合响应窗口（守卫/响应出牌/响应发动/让过）的决策点；
    /// 指向性目标 = 同表逐目标展开（动作行=(卡,模式,目标)，与攻击动作同构，单步 argmax）。
    /// v3（2026-10-14 契约）：补漏 TapCreature 横置地牌特性生物产元素。
    /// 2026-11-06 墓碑清理：历史空洞（墓地出牌 2 / 立约 13）移除，枚举连续重排 0..12——
    /// 动作类型号全线漂移，旧模型权重作废（与 LAYOUT_VERSION 12 同批重训）。
    /// 2026-12-25 定稿版（LAYOUT_VERSION 27）：HeroSkill=5 / DiscardChoice=13 退为墓碑号位——
    /// 角色技能系统整链删除、手牌上限彻底取消，枚举器不再产生这两类行、Apply 不再分派；
    /// 编号不复用（保持其余类型号稳定，Python 侧 ACTION_TYPES 同步标注）。</summary>
    public enum TideActionType : int
    {
        PlayCard = 0,            // 手牌打出（含抉择模式 + 指向目标展开）
        PlayLand = 1,            // 手牌放入元素池（当地产元素）
        Activate = 2,            // 效果发动：战场卡的主动（Activate_*）能力（含目标展开）
        Attack = 3,              // 攻击宣言（attacker → 对方随从 / 对方玩家）
        EndTurn = 4,             // 结束回合
        HeroSkill = 5,           // 墓碑位（2026-12-25 定稿版移除角色技能系统，不复用编号；枚举器不产生、Apply 不分派）
        VoluntaryTrigger = 6,    // 发动自愿桶待发效果（触发式可选项；响应窗口内同类型复用）
        PassPriority = 7,        // 响应窗口让过/放弃（仅响应窗口出现，Main 阶段不出现）
        RespondPlay = 8,         // 响应出牌（带目标展开；速度门/费用/优先权全检）
        RespondActivate = 9,     // 响应发动（主动；镜像 NetworkIntentApplier.ActivateWithTargets）
        Guard = 10,              // 守卫宣言（拦截栈上的攻击宣言对象）
        TapCreature = 11,        // 带地牌特性(LandTrait)的生物耗 1 体力产 1 元素进临时钱包（主阶段；产色自动=费用首色；
                                 // 2026-12-25 横置改耗体，类型号/方法名沿用）
        Charge = 12,             // 墓碑位（2026-11-15 充能整链删除，不复用编号；枚举器不再产生本动作）
        DiscardChoice = 13,      // 墓碑位（2026-12-25 定稿版彻底取消手牌上限：HandLimitDiscardGate /
                                 // EnumerateDiscardChoices 已删，不复用编号；枚举器不产生、Apply 不分派）
        GreenCycle = 14,         // 绿线复合动作（2026-11-29 用户定；v24 2026-12-01 P2 扩 [4]modeIndex 档）。
        MoveUnit = 15,
        DeclareCharge = 16,
        TakeStance = 17,
        ReserveAssist = 18,
                                 // 2026-12-07 P1/P2 路线宏教师：mode 0（旧两步）/1（OpenT2）/2（OpenT4）行
                                 // 已从枚举表删除（模型侧不再有绿宏入口）；Apply 分发保留作兼容。
                                 // 现行档：3=Payoff / 4=尾段 PayoffCast = GreenOptionExecutor 整段内部执行
                                 //（TIDE_GREEN_NO_FULLPAYOFF=1 时 mode3 不出；TIDE_GREEN_NO_TAILPAYOFF=1 时
                                 // mode4 不出——2026-12-10 M3 单步教师课程的两个诊断开关，默认都不设=照旧）；
                                 // 5/6=判别闸「不开」零状态档。
                                 // 合法性=各档前置（见 EnumerateGreenCycle 注释），回收后的铺地与压
                                 // 阿格洛斯先按 option 内部执行，后续再放开给模型逐张决策。
    }

    /// <summary>一个可执行动作：模型输出离散下标 → 桥接按此结构调用 GameActions.*。</summary>
    public struct TideAction
    {
        public TideActionType Type;
        // 坐标按权威绝对格；预约使用独立的蓄力者引用。
        public int CellX, CellZ;
        public Card Charger;
        public Card Card;                 // 来源卡（PlayCard/PlayLand/Activate/Guard 等；EndTurn/PassPriority 为 null）
        public Entity Target;             // 攻击目标（=Targets[0] 的兼容别名）；其余为 null
        public List<Entity> Targets;      // 展开的目标组合（null = 无目标/随机 → 引擎自动解析；任意数量/动态数量现在也展开成显式目标集）
        /// <summary>动态数量（2026-11-15 目标选择对齐）：下标=效果原子序，值=本次所选目标数（0=该原子非动态）。
        /// null=非动态。Apply 时随 targets 一起交给引擎（base×N 计价 + 按 N 消费预选）。
        /// 任意数量（-1）不需要它——目标集本身就是选择结果。</summary>
        public List<int> DynamicCounts;
        /// <summary>声明期交互参数（P1 2026-11-19 v0.3）：移动落格/宣言卡名——含移动/宣言原子的
        /// 行逐参数展开（null=普通行）。Apply 原样交给引擎（随 cast/发动入栈，结算期 handler 消费）；
        /// 宣言候选序号在 Interaction.DeclaredIndex（特征 [16]）。</summary>
        public InteractionParams Interaction;
        /// <summary>永久物落格（P2 2026-11-19：BoardLayout.UnitCells(己方) 的格下标，v25 起 0..9，-1=无/非落格行）。
        /// 构造点（BuildTargetedRow）显式置 -1（struct 默认 0 会误读为格 0）；特征 [17]。
        /// Apply：声明成功后 PinCard（镜像 SimpleAI.TryPinPlacement 时点——入场 Resync 钉优先生效）。
        /// v20 扩义（计划 §3.3）：召唤计划行复用承载「计划首格」（含 Activate/RespondActivate 行）。</summary>
        public int PlacementCell;
        /// <summary>召唤落位计划（v20 2026-11-20 计划 §3.3，仅特征/签名用——Apply 不读，
        /// 落位实际走 Interaction.SummonCells）：0=默认计划 / 1..10=锚点计划（首格 UnitCells 下标+1；v25 战场 10 格）/
        /// -1=非召唤行。构造点显式置 -1。特征 [18]。</summary>
        public int SummonPlan;
        /// <summary>该计划落位后己方团结达标数 0..6（SummonPlacementRules.PredictUnityHits 单源；
        /// -1=非召唤/不可估）。动作特征 [19]——与 [5]actionCost 同层非观测泄露（2026-11-20 拍板保留）。</summary>
        public int SummonUnityHits;
        public EffectDefinition Effect;   // Activate/RespondActivate/VoluntaryTrigger 的效果定义
        public int ModeIndex;             // 抉择模式下标（非抉择恒 0；PlayLand 行复用=锁色、GreenCycle 行复用=option 档位）
        public PendingEffect Pending;     // VoluntaryTrigger/RespondActivate 的待发对象（引擎队列实例）
        public EffectInstance AttackInstance; // Guard 行：被拦截的攻击宣言栈对象
        /// <summary>守卫者（2026-11-15 审计 §2.2 角色守卫入动作空间）：生物=SourceCard；
        /// 角色守卫=Player（Card 为 null、SourceIndex=-1——TargetKindCode 已表达类别）。</summary>
        public Entity Guarder;

        /// <summary>来源卡在 cards_ 中的槽位（-1 = 无 / 未编码区）。</summary>
        public int SourceIndex;
        /// <summary>目标在 cards_ 中的槽位（-1 = 无 / 玩家目标——由 TargetKindCode 区分）。</summary>
        public int TargetIndex;
        /// <summary>目标类别特征（动作特征 [7]）：0=无/区域自结算，1=卡目标，2=对方玩家，3=己方玩家。</summary>
        public int TargetKindCode;
        // A6（2026-11-24 逐目标单选）：TargetIndex2/TargetIndex3（v8 次目标槽位）随组合行退役删除——
        // 特征 [8]/[9] 恒 -1（次目标维废止，见 BuildFeatures），多目标信息改由拾取步序列表达。
        /// <summary>参照单位（步5 §3.5 参照 Enumerate spec 的选择结果镜像——参照=数值基准锚，
        /// 与受体 Targets 分角色编码；v1 单参照=行内首个 Reference 角色选位）。null=本动作无参照。</summary>
        public Entity Reference;
        /// <summary>参照槽位（动作特征 [11]，LayoutVersion 13）：参照卡的 cards_ 槽位；
        /// -1 = 无参照/玩家参照（与 TargetIndex 同口径）。</summary>
        public int ReferenceIndex;
        /// <summary>攻击者=自己角色（2026-10-10 角色参战遗留收口）：Card 恒 null、SourceIndex 恒 -1，
        /// Apply 分流 DeclareAttack(core, me, me, target)——弹药结算后引擎烧光。</summary>
        public bool HeroAttacker;
        /// <summary>响应窗口动作（签名区分上下文：同一动作在 Main 与响应窗口不互相摘除）。</summary>
        public bool ResponseContext;
        /// <summary>A6（2026-11-24 逐目标单选）：剩余待选目标数（含本步），特征 [10]。
        /// 默认=构造点口径（BuildTargetedRow：单步行有目标=1、无目标=0）；
        /// 多步计划首步行=计划需选总数（≥2）或 **-1**（计划含可变数量 spec——开放步数无法编码为定值）；
        /// 提交行=0（Targets=规范化已选集合——「本步不选目标，只提交」）。
        /// 旧口径（[10]=nTargets 目标数）随组合/子集/前缀行退役废止。</summary>
        public int PicksRemaining;
        /// <summary>A6：多步拾取计划（首步行携带；null=普通行——单步可 Apply）。
        /// 不进特征值/签名（计划由枚举态决定）；驱动 Step 据它开 TargetPickGate。
        /// 闸内步行的 PickPlan 恒 null（由 gate.HasPending 区分）。
        /// v22 S2a：macro 模式下「选项提交行」（PickMode=1）也携带本字段（Targets=空）。</summary>
        public TargetPickPlan PickPlan;
        /// <summary>v22（2026-11-26 二期 S2a）：拾取行模式标记，特征 [20]——0=普通行（struct 默认）、
        /// 1=选项提交行（macro：多步计划的一次性完成行，Targets=空、[10] 语义保持；选中后
        /// TargetPickGate.OpenAndAutoComplete 按共享序选满提交）、2=闸内选项步（step 路径诊断标记）。
        /// v24（2026-12-01 P2）扩 **3=铺地 macro 行**（绿座位非 key 铺地折叠，见 EnumeratePlayLand——
        /// Card=null、SourceIndex=-1、ModeIndex=锁色，Apply 时引擎按 GreenPlan.LandBurnPriority 挑牌）。
        /// 进 Signature（防选项行与无目标行同键被「本回合摘除无效动作」误并）；特征行含 [20]
        /// ⇒ 自然入 FoldEquivalentRows 键。</summary>
        public int PickMode;

        /// <summary>v24（2026-12-01 P2）：key 烧牌严重度，特征 [8]（GreenPlan.KeyBurnSeverity 单源）——
        /// 2=烧手里最后一张归根/阿格洛斯、1=烧当前段 keep 集 key、0=非 key（含非绿座位的全部逐张行）。
        /// 仅 PlayLand 逐张行携带；macro/非铺地行由 BuildFeatures 写 -1。Python 侧 key mask
        /// 三段退火按本值分档禁行（0-50k 禁 ==2；50k-100k 禁 ≥1；100k-150k 线性放开）。</summary>
        public int KeyBurn;

        /// <summary>预言类别（信念批次 2026-12-04 隐藏信息闭环；**不是动作特征维**）：0=非预言行 /
        /// 1=Creature / 2=Spell / 3=Enchantment。随协议 info.belief.prophecyType 回传 Python，
        /// 供信念头 argmax 在训练/评估侧改选同组兄弟行（[16] 仍是类别档 0/1/2）。</summary>
        public int ProphecyType;

        /// <summary>预言行分组（同一次展开的 3 行同组；0=非预言行）——改选只在同组内进行。</summary>
        public int ProphecyGroup;

        public override string ToString()
        {
            string t = Target is Card tc ? tc.ID : (Target is Player ? "(player)" : "-");
            return $"{Type}({Card?.ID ?? "-"} → {t}, mode={ModeIndex}, n={Targets?.Count ?? 0})";
        }

        /// <summary>
        /// 动作签名（Type|来源卡|效果Id|目标集|模式|上下文|尾段恒 -）：跨枚举稳定（EffectDefinition 每次枚举都是新对象，
        /// 不同目的格或援护预约必须分开判重。引用判等不可用；Id 是转换自卡表的稳定键）。供「本回合摘除无效动作」判重。
        /// </summary>
        public string Signature
        {
            get
            {
                string t = TargetsKey();
                string ctx = ResponseContext ? "R" : "M";
                string d = DynamicCounts == null || DynamicCounts.Count == 0
                    ? "-" : string.Join(".", DynamicCounts);
                // P1/P2 修复（2026-11-19 反馈）：Interaction（宣言名/移动格）与 PlacementCell 入键——
                // 否则同目标集的不同宣言/落格行同键（拒一禁全、去重误并），强夺 3 候选行塌缩成 1。
                // v20（计划 §3.3）：SummonCells/SummonPlan 入键——否则不同落位计划同键被
                // FoldEquivalentRows 误并成 1 行（[17] 特征闸修复同批）。
                // v22 S2a：PickMode 入键——macro 选项行与同卡「无目标/引擎自动」行 Type/Card/Targets
                // 全同，不区分则摘除判重会互相误并（计划 §7 风险表点名）。
                string i = Interaction == null
                    ? "-"
                    : $"{Interaction.DeclaredName ?? "-"}@{Interaction.MoveX},{Interaction.MoveZ}"
                      + (Interaction.HasSummonCells ? "@" + string.Join(".", Interaction.SummonCells) : "");
                return $"{(int)Type}|{Card?.ID ?? "-"}|{Effect?.Id ?? "-"}|{t}|{ModeIndex}|{ctx}|{d}|{i}|{PlacementCell}|{SummonPlan}|{PickMode}|{CellX},{CellZ},{Charger?.RuntimeId}";
            }
        }

        private string TargetsKey()
        {
            if (Targets == null || Targets.Count == 0)
                return Target is Card tc0 ? tc0.ID : (Target is Player ? "P" : "-");
            var sb = new System.Text.StringBuilder();
            foreach (var e in Targets)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(e is Card tc ? tc.ID : "P");
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// 合法动作枚举器：把 Tide 的动作来源 + 响应窗口收敛成扁平离散列表
    /// （每步枚举 → 固定下标 → 模型输出离散 int）。合法性谓词复用引擎权威判定，与 SimpleAI 同口径。
    ///
    /// 两个枚举入口（v2，2026-09-30 契约）：
    ///  - <see cref="Enumerate"/>：己方回合主阶段（回合玩家）——PlayLand/PlayCard/Activate/Attack/
    ///    VoluntaryTrigger/TapCreature/GreenCycle + EndTurn 恒末位（HeroSkill 行 2026-12-25 退役）；
    ///  - <see cref="EnumerateResponses"/>：响应窗口（优先权持有者，栈非空）——GameActions.CollectAvailableResponses
    ///    映射（守卫/自愿桶/主动）+ 手牌响应卡（RespondPlay，速度门全检）+ PassPriority 恒末位。
    ///
    /// 指向性目标逐目标展开（镜像 SimpleAI.ChooseTargets 的 ResolveCandidates 口径）：
    ///  - **A6（2026-11-24 逐目标单选）**：组合/子集/prefix-k 行全部退役——多目标效果改
    ///    「每步选 1 个目标」：主表只出**首步行**（1 目标/行，携 TargetPickPlan），驱动开
    ///    TargetPickGate 累积，收满/提交后按计划序拼全集走原 Apply（同目标集同结算）；
    ///    单步行（恰 1 个模型选择）保持旧行形直发。特征 [10]=PicksRemaining（剩余待选数）。
    ///  - Single/SingleUnion（单一 spec）：仍是逐候选一行（=单步行，行为不变）；
    ///    None/Whole/WholeUnion/Random：单行（targets=null 或全取占位，引擎自动解析）。
    ///
    /// 文档化简化（v1 沿袭）：横置地牌由 driver 回合初自动完成（LandTapPolicy），不建模。
    /// </summary>
    public sealed partial class LegalActionEnumerator
    {
        // SuppressGreenSacrificeBeforeBloom（2026-12-04 绿「沃土先于牺牲」主表顺序闸开关）已随 2026-12-25
        // 英雄技能退役删除：闸只作用于 HeroSkill 行，行源消失后无读者。

        // A6（2026-11-24 逐目标单选）：MaxTargetCombos=24 / MaxSubsetRows=64 / MaxPrefixRows=24 /
        // MaxExpansionRows=128 四常量随组合/子集/前缀行退役删除——动作表不再按目标组合爆炸，
        // 多步行数=当前 spec 候选数（+可变档提交行 1 条）；多步累积见 TargetPickGate。

        /// <summary>移动行上限（P1 2026-11-19 v0.3 §3.1）：每效果 目标×合法空格 ≤20（v25 战场 10 格×2 目标内）。</summary>
        private const int MaxMoveRows = 20;

        // 宣言行上限：2026-12-04 信念批次恢复候选枚举，上限见 DeclarationCandidates.MaxCandidates=16
        //（[16] 0..15）；2026-11-29~12-03 的「空宣言单行」口径已废。

        /// <summary>落格行上限（P2 2026-11-19 §3.1；v25 战场 10 格）：每卡×模式×目标集×交互变体的落格维 ≤10
        ///（= 单位区格数；总行数继续走 MaxActions 硬上限）。</summary>
        private const int MaxPlaceRows = 10;

        /// <summary>动作表硬上限（v3 契约 §6：与 Python MAX_ACTIONS / OnnxTidePolicy.MaxActions 三处同步）。
        /// 超限时保留前 MaxActions-1 行 + 恒保末位兜底行（Main=EndTurn / 响应=PassPriority）——
        /// Python pad_or_truncate_actions 是头截断，无此守卫会把兜底行切掉（模型无法结束回合，
        /// v2 空表冻结死循环的同族风险）。</summary>
        public const int MaxActions = 512;

        public List<TideAction> Actions = new List<TideAction>();
        /// <summary>动作特征张量（Actions.Count × TideObservation.NAction），供模型输入。
        /// 11 维布局（v8 契约；[8]/[9]/[10] A6 2026-11-24 改义）：[0]valid [1]type [2]sourceIndex
        /// [3]targetIndex [4]modeIndex [5]actionCost [6]effectIdentity [7]targetKind
        /// [8]/[9]=恒 -1（组合行退役，次目标维废止）[10]=PicksRemaining 剩余待选数
        ///（0=无目标/提交行、1=单步行/最后一步、N=纯固定计划剩余步数、-1=计划含可变数量 spec）。</summary>
        public float[] Features = Array.Empty<float>();

        public int Count => Actions.Count;

        /// <summary>行集被外部改写后重建特征张量（2026-12-04 P0 引导：主表过滤成「沃土 + EndTurn」）。
        /// 与 BuildFeatures 同源（_core/_me 已在 Enumerate 时缓存），保证行-特征逐行对齐。</summary>
        public void RebuildFeatures() => BuildFeatures();

        /// <summary>D2d 停靠窗口行→候选映射（2026-11-22 对手回合响应停靠）：与 Actions 同长——
        /// EnumerateParkedResponses 专填；第 i 行对应的 _parkOptions 下标（PassPriority 兜底行=-1）。
        /// 驱动 Step 据此把所选行映射回 ResponseOption（行上 Targets/DynamicCounts 写回候选——
        /// 泵 PlayCardInResponse 按声明期预选目标消费）。其他枚举口不填不读（BuildResult 每次新建实例）。</summary>
        public List<int> ParkedOptionOfRow = new List<int>();

        // 枚举上下文缓存（BuildFeatures 的槽位反查 / RemoveAll 后重建特征用）
        private GameCore _core;
        private Player _me;
        /// <summary>信念批次（2026-12-04）：预言行分组序号——每次 InteractionVariants 展开取一个，
        /// 3 行同组（0=非预言行）。仅协议回传，供 Python 信念 argmax 在同组内改选。</summary>
        private int _prophecyGroupSeq;

        /// <summary>枚举当前回合玩家的全部合法动作（Main 阶段；含 EndTurn 兜底）。</summary>
        public void Enumerate(GameCore core, Player me)
        {
            Actions.Clear();
            Features = Array.Empty<float>();
            if (core == null || me == null || core.TurnEngine.TurnPlayer != me) return;
            if (core.IsGameOver) return;
            _core = core;
            _me = me;

            if (core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main)
            {
                // 非主阶段：driver 不应在此刻询问，兜底只给 EndTurn。
                Actions.Add(EndTurnAction());
                BuildFeatures();
                return;
            }

            var opp = me.Opponent;
            var zm = core.ZoneManager;

            EnumeratePlayLand(core, me, zm);
            EnumeratePlayCard(core, me, zm);
            EnumerateActivate(core, me, zm);
            EnumerateAttack(core, me, opp, zm);
            // EnumerateHeroSkill（英雄技能行）已随 2026-12-25 定稿版移除角色技能系统删除。
            EnumerateVoluntaryTriggers(core, me);
            EnumerateTapCreatures(core, me, zm);
            EnumerateGreenCycle(core, me);   // 2026-11-29 绿线复合行（须在 EndTurn 前加；内部插到最前防火）
            Actions.Add(EndTurnAction());

            FoldEquivalentRows();                       // L3-B 折叠（2026-11-18 循环治理 §5.5）
            EnforceActionCap(TideActionType.EndTurn);
            BuildFeatures();
        }

        /// <summary>枚举响应窗口候选（优先权持有者，栈非空）：守卫/自愿桶/响应激活/响应出牌 + PassPriority 恒末位。
        /// 候选映射 GameActions.CollectAvailableResponses（引擎权威收集）+ 手牌响应卡（速度门镜像
        /// PlayCardInResponse/PushCardCast 预检）。候选=0 时调用方应自动 Pass（不停靠）。</summary>
        public void EnumerateResponses(GameCore core, Player me)
        {
            Actions.Clear();
            Features = Array.Empty<float>();
            if (core == null || me == null || core.IsGameOver) return;
            var engine = core.StackEngine;
            if (engine == null || engine.IsEmpty || (engine.IsResolving && !engine.NestedWindowActive)) return; // 结算窗在途（2026-12-23 P3）=合法响应窗（候选由收集口按窗模式过滤）
            if (engine.CurrentPriorityHolder != me) return;
            _core = core;
            _me = me;

            foreach (var opt in GameActions.CollectAvailableResponses(core, me))
            {
                if (opt == null) continue;
                switch (opt.Kind)
                {
                    case ResponseOption.ResponseKind.GuardAbility:
                        // 角色守卫（2026-11-15 审计 §2.2）：SourcePlayer 候选此前被滤掉——AI 拿攻击弹药
                        // 也不会用角色拦截，与本地人类能力不对齐。
                        if (opt.AttackInstance != null && (opt.SourceCard != null || opt.SourcePlayer != null))
                            Actions.Add(BuildGuardAction(core, me, opt));
                        break;
                    case ResponseOption.ResponseKind.VoluntaryEffect:
                        if (opt.Pending?.Effect != null)
                            Actions.Add(BuildVoluntaryAction(core, me, opt.Pending));
                        break;
                    case ResponseOption.ResponseKind.ActivatedAbility:
                        if (opt.Definition != null && opt.SourceCard != null)
                            AddActivatedRows(core, me, opt.SourceCard, opt.Definition, TideActionType.RespondActivate);
                        break;
                    //（充能响应档已随 2026-11-05 充能系统动作化改版删除：充能=速度0系统动作，
                    //  只能己方主阶段空栈首动宣入，不经响应窗口。）
                }
            }

            EnumerateRespondPlay(core, me);
            Actions.Add(new TideAction
            {
                Type = TideActionType.PassPriority,
                ResponseContext = true,
                SourceIndex = -1,
                TargetIndex = -1,
            });

            EnforceActionCap(TideActionType.PassPriority);
            BuildFeatures();
        }

        /// <summary>
        /// D2d 停靠窗口行枚举（2026-11-22 对手回合响应停靠）：从**泵给定的候选列表**建行——
        /// 脚本回合内引擎泵（SettleResponseWindowAsync）问 AiAsyncResponder 时收集的 options
        /// 原样传入（泵 await 挂起期间引擎状态即收集时状态，不重收集、不做早退守卫——守卫失配
        /// 由 AppendFallback 的 PassPriority 兜底降级为让过）。行构造复用 EnumerateResponses 的
        /// 各构造器（Guard/Voluntary/Activated 一候选一行；HandCard 按候选 ModeIndex 逐目标组合
        /// 展开——多行同指一个候选），PassPriority 恒末位；<see cref="ParkedOptionOfRow"/> 同步记
        /// 行→候选下标（兜底行=-1）。与 EnumerateResponses 的差异：行集来自给定 options——驱动
        /// Step 完成 TCS 时按映射取回 ResponseOption 并把行上 Targets/DynamicCounts 写回候选。
        /// 上限守卫与 EnforceActionCap 同口径但同步维护映射表（超限截断可选性，兜底行不丢）。
        /// </summary>
        public void EnumerateParkedResponses(GameCore core, Player me, List<ResponseOption> options)
        {
            Actions.Clear();
            Features = Array.Empty<float>();
            ParkedOptionOfRow.Clear();
            if (core == null || me == null || core.IsGameOver || options == null)
            {
                Actions.Add(PassFallback());
                ParkedOptionOfRow.Add(-1);
                BuildFeatures();
                return;
            }
            _core = core;
            _me = me;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b 同口径

            for (int oi = 0; oi < options.Count; oi++)
            {
                var opt = options[oi];
                if (opt == null) continue;
                switch (opt.Kind)
                {
                    case ResponseOption.ResponseKind.GuardAbility:
                        // 角色守卫（SourcePlayer）/单位守卫（SourceCard）同口径
                        if (opt.AttackInstance != null && (opt.SourceCard != null || opt.SourcePlayer != null))
                        {
                            Actions.Add(BuildGuardAction(core, me, opt));
                            ParkedOptionOfRow.Add(oi);
                        }
                        break;
                    case ResponseOption.ResponseKind.VoluntaryEffect:
                        if (opt.Pending?.Effect != null)
                        {
                            Actions.Add(BuildVoluntaryAction(core, me, opt.Pending));
                            ParkedOptionOfRow.Add(oi);
                        }
                        break;
                    case ResponseOption.ResponseKind.ActivatedAbility:
                        if (opt.Definition != null && opt.SourceCard != null)
                        {
                            int before = Actions.Count;
                            AddActivatedRows(core, me, opt.SourceCard, opt.Definition, TideActionType.RespondActivate);
                            for (int k = before; k < Actions.Count; k++) ParkedOptionOfRow.Add(oi);
                        }
                        break;
                    case ResponseOption.ResponseKind.HandCard:
                    {
                        var c = opt.SourceCard;
                        if (c == null || !RuleHooks.CanPlay(core, me, c, Zone.Hand)) break;
                        int m = opt.ModeIndex; // 收集期已过可付/目标域门（每卡一票的首个可行模式）
                        var castDefs = GameActions.GetCastableEffectDefinitions(c);
                        if (m < castDefs.Count && UnsupportedForAi(castDefs[m])) break; // 镜像 EnumerateRespondPlay 闸
                        int hi = hand.FindIndex(x => ReferenceEquals(x, c));
                        if (hi < 0) break; // 收集后离手（S3b 声明期上栈）——本窗口已不可响应
                        int src = TideObservation.CardIndex(me, me, Zone.Hand, hi);
                        foreach (var set in ExpandCardTargets(core, me, c, m))
                        {
                            AddRowsWithInteraction(core, me, m < castDefs.Count ? castDefs[m] : null,
                                TideActionType.RespondPlay, c, m, src, set.Targets, response: true,
                                reference: ReferencePickOf(core, me, c, m, set.Targets),
                                pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 目标随行 + A6 多步计划随行（Counts 由闸提交时重建）；v22 S2a macro 选项行
                            ParkedOptionOfRow.Add(oi);
                        }
                        break;
                    }
                }
            }

            Actions.Add(PassFallback());
            ParkedOptionOfRow.Add(-1);
            if (Actions.Count > MaxActions) // 与 EnforceActionCap 同口径——同步截映射表，兜底行不丢
            {
                int keep = MaxActions - 1;
                Actions.RemoveRange(keep, Actions.Count - keep);
                ParkedOptionOfRow.RemoveRange(keep, ParkedOptionOfRow.Count - keep);
                Actions.Add(PassFallback());
                ParkedOptionOfRow.Add(-1);
            }
            BuildFeatures();
        }

        /// <summary>让过兜底行（响应窗停靠，两处复用）。</summary>
        private static TideAction PassFallback()
            => new TideAction { Type = TideActionType.PassPriority, ResponseContext = true, SourceIndex = -1, TargetIndex = -1 };

        // ===================================================== L3-B 动作表折叠（2026-11-18 循环治理 §5.5） =====

        // static 字段而非 const = 编辑器反射可翻转（A/B 验证/紧急回退免改源码重编译）；默认恒开/关。
        private static bool EquivalentFoldEnabled = true;  // 折叠开关（回退用）
        private static bool EquivalentFoldLog = false;     // [ActionFold] 日志开关（验收取证用，防训练刷屏）

        /// <summary>v22（2026-11-26 二期 S2a）目标拾取行模式——多步拾取计划的出行形态：
        /// "macro"（默认）=只产**选项提交行**（PickMode=1，选中后 OpenAndAutoComplete 按共享序
        /// 一次选满提交——献祭 12 步折叠为 1 步，时域/粒度修复）；"step"=A6 逐步行（首步行+闸内
        /// 拾取，现状口径）；"both"=并存（仅诊断，摊薄 logits 不进训练）。
        /// 驱动 reset 经协议 picksMode 下发设置（tide_env_tcp 按次覆盖+回显断言）；
        /// static 字段=同 EquivalentFoldEnabled 惯例（编辑器反射可翻转）。</summary>
        public static string PicksMode = "macro";

        /// <summary>P2 单步教师（2026-12-07，docs/绿预组策略执行.md §3；原《绿预组_P2_单步教师_20261207》§1.4，2026-12-13 并入，旧文全文在提交 `84f17de5`）：按匹配键
        /// 找动作行下标。匹配键：`Type`、`Card`（同引用；macro 铺地行双方均 null）、`ModeIndex`
        /// （铺地=锁色/出牌=抉择档）、`PickMode`（macro 铺地行=3 与逐张行区分）；want.Targets 非空
        /// 再比 Targets **集合**（个数一致 + 逐元素同引用，顺序无关——提交行规范化重排）。
        /// 找不到 → **-1，不做近似匹配**（教错比不教更糟）。宏行 mode 0/1/2 已删（P1 §0.4），
        /// 教师永远不应匹配到宏行。</summary>
        public static int FindRowIndex(IReadOnlyList<TideAction> acts, TideAction want)
        {
            if (acts == null) return -1;
            var wantTargets = want.Targets != null
                ? want.Targets.Where(t => t != null).ToList() : null;
            int wantCount = wantTargets?.Count ?? 0;
            for (int i = 0; i < acts.Count; i++)
            {
                var a = acts[i];
                if (a.Type != want.Type) continue;
                if (!ReferenceEquals(a.Card, want.Card)) continue;
                if (a.ModeIndex != want.ModeIndex) continue;
                if (a.PickMode != want.PickMode) continue;
                var rowTargets = a.Targets != null
                    ? a.Targets.Where(t => t != null).ToList() : null;
                int rowCount = rowTargets?.Count ?? 0;
                if (wantCount != rowCount) continue;
                if (wantCount == 0) return i;   // 双方都无目标：Type/Card/Mode/PickMode 全同
                bool all = true;                // 集合语义：want 的每个目标在行里都找得到同引用
                foreach (var t in wantTargets)
                {
                    bool found = false;
                    foreach (var r in rowTargets)
                        if (ReferenceEquals(r, t)) { found = true; break; }
                    if (!found) { all = false; break; }
                }
                if (all) return i;
            }
            return -1;
        }

        /// <summary>等价行动作折叠（方案 §5.5，仅 Enumerate 主表——响应表本就小）：
        /// 键 = 动作特征行去掉 [2]sourceIndex——对模型而言唯一不可区分差异是「来源卡在
        /// cards_ 的第几格」（同名同费同模式同目标的第 2..N 张手牌）。同键只留第一行：
        /// 深潭碑类局面 177 行 → 约 8 行，EndTurn 概率不再被稀释到 1/177，同时省算力。
        /// 费用/效果身份/目标槽/参照/区域特征+**来源区（A7 2026-11-24）**全在键内——费用指示物
        /// 不同的同名牌不会被误折；牌库顶行（来源=Deck）不再被同名手牌行（来源=Hand）并掉。
        /// 位于 EnforceActionCap 之前（折叠后通常远离 512 上限）。</summary>
        private void FoldEquivalentRows()
        {
            if (!EquivalentFoldEnabled || Actions.Count <= 1) return;
            BuildFeatures(); // 先按全表建特征——键语义=真实特征行（避免另写一套键计算与特征漂移）
            var seen = new HashSet<string>(Actions.Count);
            int w = 0;
            for (int k = 0; k < Actions.Count; k++)
            {
                if (!seen.Add(FeatureKeyExceptSource(k))) continue; // 等价重复行：丢弃（保第一行）
                if (w != k) Actions[w] = Actions[k];
                w++;
            }
            if (w == Actions.Count) return;
            int raw = Actions.Count;
            Actions.RemoveRange(w, Actions.Count - w);
            BuildFeatures(); // 特征张量必须按折叠后新表同步重建（错位=直接毁训练）
            if (EquivalentFoldLog)
                Console.WriteLine($"[ActionFold] raw={raw} folded={w}");
        }

        /// <summary>动作 k 的特征行去掉 sourceIndex（[2]）后的等价键（float 用 R 往返格式）。
        /// A7（2026-11-24 回到一期训练目标）：键尾追加**来源卡当前 Zone**——牌库顶虚拟手牌行
        ///（TopDeckAsHandAura，来源=Deck）与同名手牌行特征全同、仅 [2] 槽位异，去 sourceIndex
        /// 后被误并成一行（11-18 起 DeckVerifier ⑨ 两条红的根因：可出的牌库顶行被吞）。
        /// 同区同内容副本仍折叠（折叠本意不变）；无来源卡的行（EndTurn 等）区键="—"。
        /// v22 S2-1b（C8，2026-11-26 二期 S2a）：**PlayLand 例外并来源卡身份**——放地行只有 [2]
        /// 不同（同费同锁色），折叠后 4 张可当地只剩 1 行且恒取手牌序第一张，模型对「烧哪张」
        /// 没有选择权（实测 开折叠 17 行/放地 1 行 vs 关折叠 28 行/放地 4 行）。其它类型不动
        ///（PlayCard 已有 [5]cost/[6]effectIdentity 可分）。
        /// B1b 修正（2026-11-26 lae ⑩ 实证）：身份必须用 **RuntimeId（实例唯一）**而非 Card.ID——
        /// CardWrapper 构造 ID=data.ID（模板 ID，BuildDeck 副本共享；Entity.RuntimeId 注释明示
        /// 不能复用），首版并 Card.ID 后同卡多张仍同键折成 1 行（⑩ 夹具：4 张同卡 开折叠 1 行
        /// vs 关折叠 4 行——计划 §4 B1b「行数==可当地张数」判据红）。改并 RuntimeId 后逐实例
        /// 可分（放地行数=手牌中可作地的张数——2026-12-25 起无手牌上限，实战峰值远低于 512 上限；同种子对拍确定性不受影响——
        /// RuntimeId 按实体构造序自增，重放口径同源）。</summary>
        private string FeatureKeyExceptSource(int k)
        {
            int b = k * TideObservation.NAction;
            var parts = new string[TideObservation.NAction - 1];
            for (int j = 0, i = 0; j < TideObservation.NAction; j++)
            {
                if (j == 2) continue;
                parts[i++] = Features[b + j].ToString("R");
            }
            var src = Actions[k].Card;
            var zoneKey = src != null ? src.GetZone().ToString() : "—";
            // S2-1b：放地行并来源卡实例身份（同区同名同模板的多张副本也须可分——模型选哪张当地）
            if (Actions[k].Type == TideActionType.PlayLand && src != null)
                zoneKey += "#" + src.RuntimeId;
            return string.Join(",", parts) + "|" + zoneKey;
        }

        /// <summary>动作表硬上限守卫（v3 契约 §6）：超过 MaxActions 时保留前 MaxActions-1 行，
        /// 末位兜底行（EndTurn/PassPriority）恒不被截断——Python 侧 pad_or_truncate_actions
        /// 头截断永不会切掉「回合/窗口必然流动」的那一行。截断只丢可选性（与契约 §4 口径一致）。</summary>
        private void EnforceActionCap(TideActionType fallbackType)
        {
            if (Actions.Count <= MaxActions) return;
            int keep = MaxActions - 1;
            // 末位兜底行必然存在（Enumerate/EnumerateResponses 恒以 EndTurn/PassPriority 收尾）
            var fallback = Actions[Actions.Count - 1];
            if (fallback.Type != fallbackType)
            {
                // 防御：末位不是预期兜底（不应发生）——补一行，保证流动
                fallback = fallbackType == TideActionType.PassPriority
                    ? new TideAction { Type = TideActionType.PassPriority, ResponseContext = true, SourceIndex = -1, TargetIndex = -1 }
                    : EndTurnAction();
            }
            Actions.RemoveRange(keep, Actions.Count - keep);
            Actions.Add(fallback);
        }

    }
}
