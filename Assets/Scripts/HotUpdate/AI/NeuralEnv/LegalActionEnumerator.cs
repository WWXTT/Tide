using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>动作类型（离散下标 → 桥接映射回 GameActions.*）。
    /// v2（2026-09-30 动作空间二期契约）：新增 HeroSkill/VoluntaryTrigger/PassPriority/
    /// RespondPlay/RespondActivate/Guard——模型获得效果发动时机（自愿桶/英雄技能）
    /// 与对方回合响应窗口（守卫/响应出牌/响应发动/让过）的决策点；
    /// 指向性目标 = 同表逐目标展开（动作行=(卡,模式,目标)，与攻击动作同构，单步 argmax）。
    /// v3（2026-10-14 契约）：补漏 TapCreature 横置地牌特性生物产元素。
    /// 2026-11-06 墓碑清理：历史空洞（墓地出牌 2 / 立约 13）移除，枚举连续重排 0..12——
    /// 动作类型号全线漂移，旧模型权重作废（与 LAYOUT_VERSION 12 同批重训）。</summary>
    public enum TideActionType : int
    {
        PlayCard = 0,            // 手牌打出（含抉择模式 + 指向目标展开）
        PlayLand = 1,            // 手牌放入元素池（当地产元素）
        Activate = 2,            // 效果发动：战场卡的主动（Activate_*）能力（含目标展开）
        Attack = 3,              // 攻击宣言（attacker → 对方随从 / 对方玩家）
        EndTurn = 4,             // 结束回合
        HeroSkill = 5,           // 己方回合主阶段发动英雄技能（2026-10-07 卡牌化：技能=结界卡，Card 承载）
        VoluntaryTrigger = 6,    // 发动自愿桶待发效果（触发式可选项；响应窗口内同类型复用）
        PassPriority = 7,        // 响应窗口让过/放弃（仅响应窗口出现，Main 阶段不出现）
        RespondPlay = 8,         // 响应出牌（带目标展开；速度门/费用/优先权全检）
        RespondActivate = 9,     // 响应发动（主动；镜像 NetworkIntentApplier.ActivateWithTargets）
        Guard = 10,              // 守卫宣言（拦截栈上的攻击宣言对象）
        TapCreature = 11,        // 横置带地牌特性(LandTrait)的生物产 1 元素进临时钱包（主阶段；产色自动=费用首色）
        Charge = 12,             // 墓碑位（2026-11-15 充能整链删除，不复用编号；枚举器不再产生本动作）
        DiscardChoice = 13,      // 手牌上限弃牌（P3 2026-11-19 §4.1 建；A0 2026-11-24 逐张弃：每步
                                 // Targets=选中 1 张；独立枚举口 EnumerateDiscardChoices，随
                                 // HandLimitDiscardGate 生命周期）
        GreenCycle = 14,         // 绿线复合动作（2026-11-29 用户定；v24 2026-12-01 P2 扩 [4]modeIndex 档）：
                                 // 0=牺牲→归根两步（ApplyGreenCycle：显式目标发动牺牲 → DrainStack →
                                 // 归根行 Apply——macro 行 Targets 为空、技能入栈不结算会拒付）；
                                 // 1=OpenT2 / 2=OpenT4 / 3=Payoff = GreenOptionExecutor 整段内部执行
                                 //（脚本固定段移植；任一图元失败返回 false 由 driver 重观测，不回滚）。
                                 // 合法性=各档前置（见 EnumerateGreenCycle 注释），回收后的铺地与压
                                 // 阿格洛斯先按 option 内部执行，后续再放开给模型逐张决策。
    }

    /// <summary>一个可执行动作：模型输出离散下标 → 桥接按此结构调用 GameActions.*。</summary>
    public struct TideAction
    {
        public TideActionType Type;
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
        /// <summary>永久物落格（P2 2026-11-19：BoardLayout.UnitCells(己方) 的格下标 0..8，-1=无/非落格行）。
        /// 构造点（BuildTargetedRow）显式置 -1（struct 默认 0 会误读为格 0）；特征 [17]。
        /// Apply：声明成功后 PinCard（镜像 SimpleAI.TryPinPlacement 时点——入场 Resync 钉优先生效）。
        /// v20 扩义（计划 §3.3）：召唤计划行复用承载「计划首格」（含 Activate/RespondActivate 行）。</summary>
        public int PlacementCell;
        /// <summary>召唤落位计划（v20 2026-11-20 计划 §3.3，仅特征/签名用——Apply 不读，
        /// 落位实际走 Interaction.SummonCells）：0=默认计划 / 1..9=锚点计划（首格 UnitCells 下标+1）/
        /// -1=非召唤行。构造点显式置 -1。特征 [18]。</summary>
        public int SummonPlan;
        /// <summary>该计划落位后己方团结达标数 0..6（SummonPlacementRules.PredictUnityHits 单源；
        /// -1=非召唤/不可估）。动作特征 [19]——与 [5]actionCost 同层非观测泄露（2026-11-20 拍板保留）。</summary>
        public int SummonUnityHits;
        public EffectDefinition Effect;   // Activate/RespondActivate/VoluntaryTrigger 的效果定义
        public int ModeIndex;             // 抉择模式下标（非抉择恒 0；HeroSkill 行恒 0——技能卡在 Card 上）
        public PendingEffect Pending;     // VoluntaryTrigger/RespondActivate 的待发对象（引擎队列实例）
        public EffectInstance AttackInstance; // Guard 行：被拦截的攻击宣言栈对象
        /// <summary>守卫者（2026-11-15 审计 §2.2 角色守卫入动作空间）：生物=SourceCard；
        /// 角色守卫=Player（Card 为 null、SourceIndex=-1——TargetKindCode 已表达类别）。</summary>
        public Entity Guarder;

        /// <summary>来源卡在 cards_ 中的槽位（-1 = 无 / 未编码区如 FieldZone 技能卡）。</summary>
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
        /// 默认=构造点口径（BuildTargetedRow：单步行有目标=1、无目标=0；DiscardChoice 行=1）；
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

        public override string ToString()
        {
            string t = Target is Card tc ? tc.ID : (Target is Player ? "(player)" : "-");
            return $"{Type}({Card?.ID ?? "-"} → {t}, mode={ModeIndex}, n={Targets?.Count ?? 0})";
        }

        /// <summary>
        /// 动作签名（Type|来源卡|效果Id|目标集|模式|上下文|尾段恒 -）：跨枚举稳定（EffectDefinition 每次枚举都是新对象，
        /// 引用判等不可用；Id 是转换自卡表的稳定键）。供「本回合摘除无效动作」判重。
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
                return $"{(int)Type}|{Card?.ID ?? "-"}|{Effect?.Id ?? "-"}|{t}|{ModeIndex}|{ctx}|{d}|{i}|{PlacementCell}|{SummonPlan}|{PickMode}";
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
    ///    HeroSkill/VoluntaryTrigger + EndTurn 恒末位；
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
    public sealed class LegalActionEnumerator
    {
        // A6（2026-11-24 逐目标单选）：MaxTargetCombos=24 / MaxSubsetRows=64 / MaxPrefixRows=24 /
        // MaxExpansionRows=128 四常量随组合/子集/前缀行退役删除——动作表不再按目标组合爆炸，
        // 多步行数=当前 spec 候选数（+可变档提交行 1 条）；多步累积见 TargetPickGate。

        /// <summary>移动行上限（P1 2026-11-19 v0.3 §3.1）：每效果 目标×合法空格 ≤18（9 格×2 目标内）。</summary>
        private const int MaxMoveRows = 18;

        // 宣言行上限 MaxDeclareRows 已删（2026-11-29：宣言默认空字符串，不再枚举候选名）。

        /// <summary>落格行上限（P2 2026-11-19 §3.1）：每卡×模式×目标集×交互变体的落格维 ≤9
        ///（= 单位区格数；总行数继续走 MaxActions 硬上限）。</summary>
        private const int MaxPlaceRows = 9;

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

        /// <summary>D2d 停靠窗口行→候选映射（2026-11-22 对手回合响应停靠）：与 Actions 同长——
        /// EnumerateParkedResponses 专填；第 i 行对应的 _parkOptions 下标（PassPriority 兜底行=-1）。
        /// 驱动 Step 据此把所选行映射回 ResponseOption（行上 Targets/DynamicCounts 写回候选——
        /// 泵 PlayCardInResponse 按声明期预选目标消费）。其他枚举口不填不读（BuildResult 每次新建实例）。</summary>
        public List<int> ParkedOptionOfRow = new List<int>();

        // 枚举上下文缓存（BuildFeatures 的槽位反查 / RemoveAll 后重建特征用）
        private GameCore _core;
        private Player _me;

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
            EnumerateHeroSkill(core, me);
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
            if (engine == null || engine.IsEmpty || engine.IsResolving) return;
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
        /// 可分（手牌上限 12 ⇒ 放地行峰值 ≤12，远低于 512 上限；同种子对拍确定性不受影响——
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

        /// <summary>绿「归根」卡 ID（与 TideHeadlessDriver.IdGreenRecall / ScriptActionProbe.GenelCardId 同源）。</summary>
        public const string GreenReturnCardId = "C_D1A00009";

        /// <summary>绿线兑现生物「系命者 阿格洛斯」卡 ID（2026-11-29 可行性检测：牺牲目标排除表）。
        /// 它 12/6 是这条线的兑现点，被「牺牲」送墓等于自己把线掐死。</summary>
        public const string GreenPayoffCardId = "C_B0EF3C08";

        /// <summary>绿线牺牲材料「小精灵」卡名（脚本 GreenRampStrategy.NameSpirit 同源）：
        /// 它既是产费单位也是 T5 的送墓材料，允许进复合行的牺牲集合；其它战场单位是战力，不进。</summary>
        public const string GreenSpiritCardName = "小精灵";

        /// <summary>GreenCycle 的牺牲候选（2026-11-29 04:3x 按用户口径收紧）：
        /// **只收「资源」**——己方元素池卡 + 场上的小精灵（送墓材料）；**其它战场单位是战力，不进集合**
        /// （用户原话：献全部只在 T5 对，后续把场上战力也献祭肯定不对）。
        /// 顺序仍走 `HeroSkillTargetPolicy.OrderSacrifice`（与脚本/普通行同一份）。</summary>
        private static List<Card> GreenCycleCandidates(GameCore core, Player me)
        {
            var zm = core.ZoneManager;
            var cands = new List<Entity>();
            foreach (var c in BattlefieldUnits(zm, me))
                if (c != null && (c as IHasName)?.CardName == GreenSpiritCardName) cands.Add(c);
            var poolCards = zm.GetCards(me, Zone.ElementPool);
            if (poolCards != null) cands.AddRange(poolCards);

            var ordered = HeroSkillTargetPolicy.OrderSacrifice(core, me, cands);
            var result = new List<Card>(ordered.Count);
            foreach (var e in ordered)
                if (e is Card c) result.Add(c);
            return result;
        }

        /// <summary>复合法的最低成本目标（K=1 口径的展示/校验用）：共享序里第一个非地特性候选，
        /// 没有就第一个。带地特性的单位同时是产费来源，K=1 时送掉它容易让 8 费归根付不出。</summary>
        private static Card PickGreenSacrifice(GameCore core, Player me)
        {
            var ordered = GreenCycleCandidates(core, me);
            foreach (var c in ordered)
                if (!c.HasKeyword(Attribute.KeywordRules.LandTrait)) return c;
            return ordered.Count > 0 ? ordered[0] : null;
        }

        /// <summary>找「牺牲」技能行（效果名以「牺牲」开头；退路=第一个 HeroSkill 行）。
        /// v24：internal——GreenOptionExecutor 复用（option 段内的牺牲图元同源找行）。</summary>
        internal static TideAction? FindSacrificeRow(List<TideAction> actions)
        {
            TideAction? fallback = null;
            foreach (var a in actions)
            {
                if (a.Type != TideActionType.HeroSkill) continue;
                if (a.Effect != null && (a.Effect.DisplayName ?? "").StartsWith("牺牲")) return a;
                if (fallback == null) fallback = a;
            }
            return fallback;
        }

        /// <summary>复合动作的总价是否付得出：**归根费 + 牺牲技能费**（2026-11-29 实测：
        /// 牺牲技能要 2 费，只查「归根现在付得出」会在技能扣费后剩 6 费、归根当场付不出
        /// ——6 局里 2 局如此，且牺牲不可回滚）。用引擎自己的付费规划（含自动横置补足）
        /// 判，不自己算颜色。</summary>
        private static bool GreenCycleAffordable(GameCore core, Player me, TideAction genel, TideAction sac)
        {
            if (core?.ElementPool == null || genel.Card == null || sac.Effect == null) return false;
            var bill = GameActions.GetCardCost(genel.Card, genel.ModeIndex, null).Clone();
            bill.Add(CostDerivationService.DeriveElementCosts(sac.Effect, 0, null));
            return core.ElementPool.CanPayCostWithAutoTap(bill, me);
        }

        /// <summary>GreenCycle 执行（2026-11-29 首版 → 当晚按可行性检测结论重写）。
        ///
        /// 流程：选牺牲目标（见 <see cref="PickGreenSacrifice"/>）→ 找牺牲技能的效果序号 →
        /// 显式目标 `GameActions.ActivateHeroSkill` → `GameActions.DrainStack` → 重枚举 → 归根行 Apply。
        ///
        /// 与首版的两处实质差别：
        /// 1) **牺牲目标由本方法给定**，不再取技能行的 `Targets`——macro 选项行 Targets 为空，
        ///    首版等价于「共享序第一只」，会把阿格洛斯送墓；
        /// 2) **两步之间必须 DrainStack**：技能发动入栈后栈非空，主阶段直接再出牌会被引擎拒，
        ///    首版在这里会呈现「牺牲成功、归根失败」。
        ///
        /// 牺牲已执行而归根失败时返回 false（driver 重观测；牺牲不回滚——引擎语义如此）。
        /// 回收的牌铺地（PlayLand）不在此执行，仍由模型逐张决定。</summary>
        private static bool ApplyGreenCycle(GameCore core, Player me)
        {
            // 2026-11-29 04:3x：集合已收紧为「资源」（池卡 + 场上小精灵），一次全献；
            // 不再有 K 档位（用户口径：献几张不是模型要学的）。
            var cands = GreenCycleCandidates(core, me);
            if (cands.Count == 0) return false;
            var sacTargets = new List<Entity>(cands.Count);
            foreach (var c in cands) sacTargets.Add(c);
            if (sacTargets.Count == 0) return false;

            var en = new LegalActionEnumerator();
            en.Enumerate(core, me);
            var sacRow = FindSacrificeRow(en.Actions);
            if (sacRow == null) return false;
            TideAction? genelRow = null;
            foreach (var a in en.Actions)
            {
                if (a.Type == TideActionType.PlayCard && a.Card != null && a.Card.ID == GreenReturnCardId)
                {
                    genelRow = a;
                    break;
                }
            }
            if (genelRow == null) return false;
            // 付不起「归根 + 牺牲」就别动——牺牲不可回滚（2026-11-29 实测 2/5 局在这里翻车）
            if (!GreenCycleAffordable(core, me, genelRow.Value, sacRow.Value)) return false;

            if (!GameActions.ActivateHeroSkill(core, me, sacRow.Value.ModeIndex,
                    sacTargets, null, null, out _))
                return false;
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32); // 技能在栈上→先结算再出归根

            var en2 = new LegalActionEnumerator();
            en2.Enumerate(core, me);
            foreach (var a in en2.Actions)
            {
                if (a.Type != TideActionType.PlayCard || a.Card == null || a.Card.ID != GreenReturnCardId) continue;
                bool ok = Apply(core, me, a);
                if (ok && !core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32); // 归根也在栈上
                return ok;
            }
            return false;
        }

        /// <summary>把动作映射回引擎调用。返回 false 表示引擎拒绝（枚举口径漂移时的保守兜底，driver 据此重观测）。</summary>
        public static bool Apply(GameCore core, Player me, TideAction a)
        {
            switch (a.Type)
            {
                case TideActionType.PlayCard:
                    // v10 牌库顶变体行：卡在牌库（TopDeckAsHandAura 授权）→ fromZone=Deck
                    //（引擎 PlayCard 内 TopDeckPlaySource 终审，未授权安全拒）；否则照旧手牌源
                    // 2026-11-15 目标选择对齐：预选目标 + 动态数量原样交给引擎（结算期不再反问）
                {
                    // P1 v0.3：交互参数随声明入栈
                    var played = GameActions.PlayCard(core, me, a.Card, a.Targets,
                        core.ZoneManager.IsCardInZone(a.Card, me, Zone.Deck) ? Zone.Deck : Zone.Hand,
                        a.ModeIndex, null, a.DynamicCounts, a.Interaction, out _);
                    if (played) TryPinPlacementCell(core, me, a); // P2：声明成功即 Pin（入场 Resync 钉优先）
                    return played;
                }
                case TideActionType.PlayLand:
                    // ModeIndex 复用为锁色选择（2026-10-11：-1=缺省主色，否则=ManaType 枚举值）。
                    // v24（2026-12-01 P2）macro 行（PickMode=3、Card=null）：按 GreenPlan.LandBurnPriority
                    // 从非 key 可作地卡里挑一张（排除折叠 key 与带「费用降低（绿）」指示物的卡——与脚本
                    // 「折扣卡永不当地」同口径），锁色=行 ModeIndex（不重算，模型选了哪色就是哪色）；
                    /// 无可挑（keep 漂移等）返回 false 交 driver 重观测。
                    if (a.Card == null && a.PickMode == 3)
                    {
                        var pick = PickLandFoldCard(core, me);
                        if (pick == null) return false;
                        return GameActions.AddToElementPool(core, me, pick,
                            a.ModeIndex >= 0 ? (ManaType)a.ModeIndex : (ManaType?)null);
                    }
                    return GameActions.AddToElementPool(core, me, a.Card,
                        a.ModeIndex >= 0 ? (ManaType)a.ModeIndex : (ManaType?)null);
                case TideActionType.Activate:
                case TideActionType.RespondActivate:
                    return ActivateWithTargets(core, me, a.Effect, a.Card, a.Targets, a.DynamicCounts,
                        a.Type == TideActionType.RespondActivate, a.Interaction);
                case TideActionType.Attack:
                    return a.HeroAttacker
                        ? GameActions.DeclareAttack(core, me, me, a.Target) // 角色=攻击者（弹药即攻击力）
                        : GameActions.DeclareAttack(core, me, a.Card, a.Target);
                case TideActionType.EndTurn:
                    return GameActions.EndTurn(core, me);
                case TideActionType.HeroSkill:
                    // 2026-11-15 目标选择对齐：英雄技能走带目标/动态数量的官方口（预选随
                    // PendingEffect 入栈，结算期按预选队列消费，不再依赖 AiOrder 代选）。
                    // ModeIndex=法术效果抉择序号；技能 2026-11-29 起恰好 1 效果、恒 0；targets/counts 为 null 时行为同旧口。
                    return GameActions.ActivateHeroSkill(core, me, a.ModeIndex, a.Targets, a.DynamicCounts,
                        a.Interaction, out _); // P1 v0.3：交互参数随发动入栈
                case TideActionType.VoluntaryTrigger:
                    return a.Pending != null && core.StackEngine.PlayerActivateVoluntary(a.Pending);
                case TideActionType.PassPriority:
                    return GameActions.PassPriority(core, me);
                case TideActionType.RespondPlay:
                {
                    var played = GameActions.PlayCardInResponse(core, me, a.Card, a.Targets, a.ModeIndex,
                        null, a.DynamicCounts, a.Interaction, out _); // P1 v0.3：交互参数随声明入栈
                    if (played) TryPinPlacementCell(core, me, a); // P2：声明成功即 Pin
                    return played;
                }
                case TideActionType.Guard:
                    // 角色守卫（2026-11-15）：Guarder 承载生物/角色（Apply 收口单源）
                    return a.Guarder != null && a.AttackInstance != null
                        && core.StackEngine.PushGuardDeclaration(a.Guarder, a.AttackInstance, me);
                case TideActionType.TapCreature:
                    return GameActions.TapCreatureForElement(core, me, a.Card);
                case TideActionType.GreenCycle:
                    // v24（2026-12-01 P2）：[4]modeIndex 分流——0=旧两步（ApplyGreenCycle 原口径）；
                    // 1..3=OpenT2/OpenT4/Payoff 整段（GreenOptionExecutor 内部执行，任一图元失败
                    // 返回 false 交 driver 重观测，不回滚）。
                    return a.ModeIndex == 0
                        ? ApplyGreenCycle(core, me)
                        : GreenOptionExecutor.Apply(core, me, a.ModeIndex);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 响应窗口停靠预检：手牌是否存在任一可响应卡（速度门 + 基础可玩性 + 任一模式可付）。
        /// 与 EnumerateResponses 的 RespondPlay 预检同口径（早退版）——driver 据此判定
        /// 「候选 &gt; 0 停靠」，避免停靠后枚举出空表（契约第 4 节：停靠仅在候选&gt;0 时发生）。
        /// </summary>
        public static bool HasRespondableHandCard(GameCore core, Player p)
        {
            var engine = core?.StackEngine;
            var zm = core?.ZoneManager;
            if (engine == null || zm == null || p == null || engine.IsEmpty || engine.IsResolving) return false;
            if (engine.CurrentPriorityHolder != p) return false;

            var hand = zm.GetCards(p, Zone.Hand) ?? new List<Card>();
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            foreach (var c in hand)
            {
                if (c == null || !RuleHooks.CanPlay(core, p, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, p, c) != null) continue; // 代价门槛镜像（2026-10-04：全价过地牌上限/代价无目标）
                if (!engine.SpeedCounter.CanActivate(
                        SpeedCalculator.GetCardCastSpeed(c), EffectActivationType.Voluntary, engine.IsEmpty)) continue;
                if (!IsSpell(c) && !c.IsFieldCard() && !zm.HasBattlefieldSpace(p)) continue; // 场地卡落场地格不计容量（P8）
                int modes = ModeCount(c);
                for (int m = 0; m < modes; m++)
                    if (GameActions.CanAffordCast(core, p, c, m)) return true;
            }
            return false;
        }

        /// <summary>
        /// 按签名摘除动作（本回合内引擎已拒绝/无进展的动作不再出现在选项表里——「只给可以操作的选项」），
        /// 特征张量同步重建。EndTurn/PassPriority 永远不会被摘除（driver 只对兜底动作之外的记签名）。
        /// </summary>
        public void RemoveAll(HashSet<string> banned)
        {
            if (banned == null || banned.Count == 0 || Actions.Count == 0) return;
            Actions.RemoveAll(a => a.Type != TideActionType.EndTurn && a.Type != TideActionType.PassPriority
                                    && banned.Contains(a.Signature));
            BuildFeatures();
        }

        /// <summary>
        /// 空表兜底（2026-09-30 v2 修复，当晚复发修正）：动作表为空时补一行保证回合/窗口必然流动——
        /// 响应停靠 = PassPriority，Main 停靠 = EndTurn。空表曾致自对弈整局冻结：
        /// 零合法行 → 模型全掩码下均匀采样 → 下标越界 → driver 无操作兜底 → 同状态死循环
        /// （实测熵恒 ln512、每步随引擎态变慢、最终单步超时杀死训练）。
        /// 空表成因 = 停靠判定（TryResolveResponseWindow 候选&gt;0，不查 IsResolving）与
        /// EnumerateResponses 早退守卫（栈空/解析中/优先权人≠停靠者）读到不一致的引擎瞬态。
        /// **特征必须就地手写、不能走 BuildFeatures**：早退路径下 _core/_me 为 null，BuildFeatures
        /// 的空上下文守卫会写全 0 特征（valid=0），兜底行对模型仍是掩码位——首版兜底因此无效复发。
        /// </summary>
        public void AppendFallback(bool responseStop)
        {
            if (Actions.Count > 0) return;
            var type = responseStop ? TideActionType.PassPriority : TideActionType.EndTurn;
            Actions.Add(responseStop
                ? new TideAction { Type = TideActionType.PassPriority, ResponseContext = true, SourceIndex = -1, TargetIndex = -1 }
                : new TideAction { Type = TideActionType.EndTurn });
            Features = new float[TideObservation.NAction];
            Features[0] = 1f;          // valid —— 兜底行必须可选，否则全掩码均匀采样照旧
            Features[1] = (int)type;
        }

        // ===================================================== Apply 辅助 =====================================================

        /// <summary>
        /// 带目标的主动激活（镜像 NetworkIntentApplier.ActivateWithTargets）：targets 空 → 公共入口
        /// ActivateEffect（响应窗口走 ActivateEffectInResponse——主阶段闸不适用于连锁）；
        /// 有预选目标 → PendingEffect.Create 携带 SelectedTargets 走 PlayerActivateVoluntary
        /// （速度门/记速器在栈机器内；横置消耗同口径）。
        /// 2026-11-15 目标选择对齐：dynamicCounts 先落效果原子（base×N 计价；null=无动态）。
        /// </summary>
        /// <summary>P2（2026-11-19 §3.1）：永久物落格——声明成功后 PinCard（镜像
        /// SimpleAI.TryPinPlacement 时点：声明成功即 Pin，入场 Resync 钉优先生效）。
        /// 无棋盘（无头/服务器未装配 MoveUnitRules）/非法下标/格已占（竞态）=自然跳过，
        /// 引擎 first-free 兜底——SimpleAI 行为不变（其自带 TryPinPlacement 不经此口）。</summary>
        private static void TryPinPlacementCell(GameCore core, Player me, TideAction a)
        {
            if (a.PlacementCell < 0 || a.Card == null || a.Card.IsSpellCard() || a.Card.IsFieldCard()) return;
            var board = GameBoard.MoveUnitRules.Current;
            if (board == null) return;
            var cells = GameBoard.BoardLayout.UnitCells(board.PlayerIndex(me));
            if (a.PlacementCell >= cells.Count) return;
            var cell = cells[a.PlacementCell];
            if (board.CardAt(cell.x, cell.z) != null) return; // 竞态占用：不 Pin，引擎兜底
            board.PinCard(a.Card, cell.x, cell.z);
        }

        private static bool ActivateWithTargets(GameCore core, Player player, EffectDefinition effect,
            Card source, List<Entity> targets, IReadOnlyList<int> dynamicCounts, bool responseContext,
            InteractionParams interaction = null)
        {
            if (effect == null) return false;
            // 动态数量：预检/扣费/执行同表（幂等；null 无操作）
            CostDerivationService.ApplyDynamicCounts(effect, dynamicCounts);
            if (targets == null || targets.Count == 0)
            {
                // P1 v0.3：无目标行（AutoTake 免弹档/无域效果）也要带交互参数——
                // 移动格随声明入栈，结算期 handler 消费（此前早退丢参 → 移动空转）；
                // 修复（2026-11-19 反馈）：响应位改走 ActivateEffectInResponse 正口带参
                ///（此前借道 ActivateEffect 会错过响应门/优先权判定）
                if (responseContext)
                    return GameActions.ActivateEffectInResponse(core, player, effect, source, interaction, out _);
                return GameActions.ActivateEffect(core, player, effect, source, null, null, 0, interaction, out _);
            }

            var pending = PendingEffect.Create(
                effect, source, player,
                core.TurnEngine.TurnPlayer,
                core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby);
            pending.SelectedTargets = targets;
            if (interaction != null) pending.Interaction = interaction; // P1 v0.3：交互参数随待发入栈
            var activated = core.StackEngine.PlayerActivateVoluntary(pending);
            if (activated && effect.IsActivatedEffect && source != null && Attribute.KeywordRules.ShouldTap(source))
                source.Tap();
            return activated;
        }

        // ===================================================== Main 枚举 =====================================================

        private static TideAction EndTurnAction() => new TideAction { Type = TideActionType.EndTurn };

        private void EnumeratePlayLand(GameCore core, Player me, ZoneManager zm)
        {
            // 各自地牌槽上限（2026-10-11：个人曲线，共享计数器废止——与 AddCardToPool 权威校验同口径）
            if (!core.ElementPool.CanAddLand(me)) return;
            var hand = zm.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            // v24（2026-12-01 P2 铺地折叠，用户拍板**仅绿座位**生效）：非 key 卡的逐张铺地行折叠为
            // **每种颜色至多 1 条 macro 行**（PickMode=3、ModeIndex=色、SourceIndex=-1、Card=null），
            /// 引擎按 GreenPlan.LandBurnPriority 从非 key 卡里挑一张（Apply 分支）；key 卡（当前段 keep 集
            /// ∪ 手里最后一张归根/阿格洛斯，GreenPlan.IsKeyForLandFold）仍保留逐张行——「烧不烧、
            /// 烧哪一张 key」由模型决定，key 下限保护由 mask（[8] 严重度+退火）控制，不是规则。
            /// 红蓝/随机池座位：全部逐张行（原口径不变，[8]=0 恒不被退火 mask 命中）。
            bool greenFold = GreenPlan.IsLoopDeck(core, me);
            HashSet<Card> keep = null;
            if (greenFold) keep = GreenPlan.BuildKeepSet(core, me); // tScale∉{1,3,5} 时为 null（无 keep 集）
            var macroColors = greenFold ? new SortedSet<int>() : null;
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                // 可作地牌（唯一判定口，2026-11-17 收口：三型/非衍生物/非临时复制/非抉择/非0费/有可锁色）
                if (!ElementPoolSystem.CanPlaceAsLand(c)) continue;
                // 锁色维度展开（2026-10-11）：每候选色一行（单色卡=1 行不变；ModeIndex=锁色枚举值）
                var colors = ElementPoolSystem.GetLandColorChoices(c);
                if (greenFold && !GreenPlan.IsKeyForLandFold(core, me, c, keep))
                {
                    // 非 key 卡：不产逐张行，只贡献 macro 行的候选色
                    foreach (var color in colors) macroColors.Add((int)color);
                    continue;
                }
                foreach (var color in colors)
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.PlayLand,
                        Card = c,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Hand, i),
                        TargetIndex = -1,
                        ModeIndex = (int)color,
                        KeyBurn = greenFold ? GreenPlan.KeyBurnSeverity(core, me, c, keep) : 0,
                    });
                }
            }
            if (macroColors != null)
            {
                foreach (var color in macroColors)
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.PlayLand,
                        Card = null,            // macro 行不绑卡——Apply 时按烧牌优先级挑一张非 key 卡
                        SourceIndex = -1,
                        TargetIndex = -1,
                        ModeIndex = color,
                        PickMode = 3,           // [20]=3 铺地 macro 标记（与折叠键/Signature 天然可分）
                    });
                }
            }
        }

        /// <summary>v24（2026-12-01 P2）铺地 macro 行挑牌：非 key（GreenPlan.IsKeyForLandFold）∧
        /// CanPlaceAsLand ∧ 无「费用降低（绿）」指示物的手牌卡里，按 GreenPlan.LandBurnPriority
        /// **降序**取第一张（与脚本 PlayLands 的 OrderByDescending 同序——先烧富余成长件、
        /// 核心件经 key/折扣闸排除）。施放中的卡（IsPendingCast）不参与。
        /// internal——GreenOptionExecutor 的铺地图元复用（option 内部铺地=同一挑牌序）。</summary>
        internal static Card PickLandFoldCard(GameCore core, Player me)
        {
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList();
            var keep = GreenPlan.BuildKeepSet(core, me);
            Card best = null;
            float bestPri = float.MinValue;
            foreach (var c in hand ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue; // 折扣卡永不当地（脚本同口径）
                if (GreenPlan.IsKeyForLandFold(core, me, c, keep)) continue;
                float pri = GreenPlan.LandBurnPriority(core, me, c);
                if (pri > bestPri) { bestPri = pri; best = c; }
            }
            return best;
        }

        private void EnumeratePlayCard(GameCore core, Player me, ZoneManager zm)
        {
            var hand = zm.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                if (!RuleHooks.CanPlay(core, me, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, me, c) != null) continue; // 代价门槛镜像（①可支付②无目标③按色地牌——2026-10-31 代价地牌统一定案）

                int modes = ModeCount(c);
                var castDefs = GameActions.GetCastableEffectDefinitions(c); // 模式序=Effects 声明序（modeIndex 同源）
                for (int m = 0; m < modes; m++)
                {
                    if (!IsSpell(c) && !c.IsFieldCard() && !zm.HasBattlefieldSpace(me)) continue; // 场地卡落场地格不计容量（P8）
                    if (!TargetDomainService.HasPlayableTargets(core, me, c, m)) continue; // 域空不可出（镜像 PlayCard 预检）
                    // 2026-11-15 审计 §1：所选模式含 AI 无法执行的原子（选格/无预置卡名）→ 不枚举
                    if (m < castDefs.Count && UnsupportedForAi(castDefs[m])) continue;

                    int src = TideObservation.CardIndex(me, me, Zone.Hand, i);
                    // 普通行：全净费可付（动态数量行按 base×N 预过滤，见 ExpandCardTargets）；
                    // P1（2026-11-19 v0.3）：含移动/宣言原子的效果经 AddRowsWithInteraction 逐参数展开
                    if (GameActions.CanAffordCast(core, me, c, m))
                        foreach (var set in ExpandCardTargets(core, me, c, m))
                            AddRowsWithInteraction(core, me, m < castDefs.Count ? castDefs[m] : null,
                                TideActionType.PlayCard, c, m, src, set.Targets,
                                reference: ReferencePickOf(core, me, c, m, set.Targets),
                                pickPlan: set.Plan, pickMacro: set.Macro); // A6 计划随行；v22 S2a macro 选项行
                }
            }

            // v10（2026-11-02）牌库顶虚拟手牌：TopDeckAsHandAura 光环命中己方且牌库非空 → deck[0]
            // 与手牌出牌同构枚举（镜像引擎 PlayCard fromZone=Deck 路径；授权口=TopDeckPlaySource，
            // 引擎侧终审）。不放地/不充能（虚拟手牌规则：不计手牌上限/不可弃/放地）；响应窗口不枚举
            //（RespondPlay 恒手牌源，与引擎 PlayCardInResponse 口径一致）。
            // sourceIndex=观测牌库顶槽 [184]（zoneKind=7 同卡同槽，模型可分）。
            if (!RuleAuraSystem.ScopeHits(RuleAuraComponents.TopDeckAsHandAura, me)) return;
            var deck = zm.GetCards(me, Zone.Deck);
            if (deck == null || deck.Count == 0) return;
            var top = deck[0];
            if (!RuleHooks.CanPlay(core, me, top, Zone.Deck)) return;
            if (GameActions.GetPayloadGateReject(core, me, top) != null) return;
            int topModes = ModeCount(top);
            var topDefs = GameActions.GetCastableEffectDefinitions(top);
            for (int m = 0; m < topModes; m++)
            {
                if (!IsSpell(top) && !top.IsFieldCard() && !zm.HasBattlefieldSpace(me)) continue;
                if (!TargetDomainService.HasPlayableTargets(core, me, top, m)) continue;
                if (!GameActions.CanAffordCast(core, me, top, m)) continue;
                if (m < topDefs.Count && UnsupportedForAi(topDefs[m])) continue; // 2026-11-15 审计 §1 同手牌口径
                foreach (var set in ExpandCardTargets(core, me, top, m))
                    AddRowsWithInteraction(core, me, m < topDefs.Count ? topDefs[m] : null,
                        TideActionType.PlayCard, top, m, TideObservation.DeckTopSlot, set.Targets,
                        reference: ReferencePickOf(core, me, top, m, set.Targets),
                        pickPlan: set.Plan, pickMacro: set.Macro); // A6 计划随行；v22 S2a macro 选项行
            }
        }

        private void EnumerateActivate(GameCore core, Player me, ZoneManager zm)
        {
            var executor = core.StackEngine.GetExecutor();
            var phase = core.TurnEngine.CurrentPhase.Phase;
            int turn = core.TurnEngine.TurnNumber;

            var bf = BattlefieldUnits(zm, me); // v15 拆场地：i 与观测战场单位槽序对齐（场地不占单位槽）
            for (int i = 0; i < bf.Count; i++)
            {
                var src = bf[i];
                // 结界禁主动效果（2026-10-15 改版）——镜像引擎 ActivateEffect 来源闸，直接跳过
                if (Attribute.CounterRules.UsesDurabilityEconomy(src)) continue;
                // §11 预检：过载卡主动效果失效——不入动作空间（不记账；运行时闸在 GameActions）
                if (Attribute.SuppressRules.IsOverloaded(src)) continue;
                foreach (var def in GetEffectDefinitions(src))
                {
                    if (!def.IsActivatedEffect) continue;
                    // 移动原子（2026-10-31 场面轴3c）+ 卡名宣言（2026-11-15 审计 §1.2）：不枚举——
                    // 枚举器的动作行无选格/卡名参数，AI 发动=白付代价空转
                    if (UnsupportedForAi(def)) continue;
                    //（充能跳过已随 2026-11-05 充能系统动作化改版删除——充能不再是卡上效果。）
                    if (!executor.CanActivate(def, src, me, me, phase, turn)) continue;

                    int slot = TideObservation.CardIndex(me, me, Zone.Battlefield, i);
                    AddActivatedRows(core, me, src, def, TideActionType.Activate, slot);
                }
            }
        }

        /// <summary>与 SimpleAI.UnsupportedForAi 同口径（2026-11-15 审计 §1 立，P1/P3 2026-11-19 清空）：
        /// MoveUnit/SearchDeck/DeclareHand/DeclareDeck/ProphecyNextCard 已全部接线
        /// InteractionParams（逐参数展开，见 InteractionVariants），本闸现无条目——保留给未来
        /// 新增交互原子（接线前照旧整效果裁剪防白付）。</summary>
        private static bool UnsupportedForAi(EffectDefinition def)
        {
            // P1（2026-11-19 v0.3）：移动选格与宣言卡名已接线（InteractionParams 透传 + 本枚举器
            // 逐参数展开，见 InteractionVariants），原「MoveUnit / 无预置 SearchDeck·DeclareHand·
            ///DeclareDeck」两条裁剪删除——本闸当前无条目，保留口子给未来新增交互原子（接线前照旧裁剪防白付）。
            return false;
        }

        /// <summary>主动动作行（带逐目标展开）：Main=Activate / 响应窗口=RespondActivate 共用。
        /// 展开口径：def 自身 SelectionMode/组合域（主动无抉择模式，modeIndex 恒 0）。
        /// A6（2026-11-24 逐目标单选）：多目标/任意数量/动态数量改首步行（TargetPickPlan 随行，
        /// 驱动开闸累积）；动态可付性预滤随 Counts 退役（EmitFromPlan 存在性检查收口）。</summary>
        private void AddActivatedRows(GameCore core, Player me, Card src, EffectDefinition def,
            TideActionType type, int sourceSlot = -2)
        {
            if (UnsupportedForAi(def)) return; // 2026-11-15 审计 §1：交互原子不支持（主动/响应共用闸）
            if (sourceSlot == -2) sourceSlot = TideObservation.IndexOfCard(core, me, src);
            var expansions = new List<TargetSet>();
            ExpandDefinitionTargets(core, me, src, def, 0, expansions);
            if (expansions.Count == 0) expansions.Add(default);
            bool response = type == TideActionType.RespondActivate;
            foreach (var set in expansions)
                AddRowsWithInteraction(core, me, def, type, src, 0, sourceSlot, set.Targets,
                    response, effect: def, pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 展开 + A6 计划随行；v22 S2a macro 选项行
        }

        private void EnumerateAttack(GameCore core, Player me, Player opp, ZoneManager zm)
        {
            // 2026-09-16 战斗接入栈机器：攻击=速度0栈对象逐攻击开窗——动作语义不变
            //（Apply→GameActions.DeclareAttack 上栈，随后响应窗口/DrainStack 结算）。
            // v15 拆场地：攻方/对方单位列表剔场地（i/j 与观测战场单位槽序对齐）；
            // 场地可被攻击（2026-11-18 场地特殊化拍板）——目标槽=场地专用槽 [189]/[190]。
            var bf = BattlefieldUnits(zm, me);
            var oppBf = BattlefieldUnits(zm, opp);
            var oppField = FieldCardOf(zm, opp);
            for (int i = 0; i < bf.Count; i++)
            {
                var atk = bf[i];
                if (Attribute.SuppressRules.IsOverloaded(atk)) continue; // §11 预检：过载卡拒绝宣言——不入动作空间（不记账）
                if (!core.CombatSystem.CanDeclareAttack(atk, me)) continue;

                for (int j = 0; j < oppBf.Count; j++)
                {
                    var t = oppBf[j];
                    if (!core.CombatSystem.CanAttackTarget(atk, t, me)) continue;
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = t,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = TideObservation.CardIndex(me, opp, Zone.Battlefield, j),
                        TargetKindCode = 1,
                    });
                }

                // 攻击对方场地（每次结算固定 −1 耐久——引擎侧 FieldRules 口径）：
                // TargetIndex=场地专用槽（FieldSlotOf），TargetKindCode=1（卡目标——角色攻击行同）。
                if (oppField != null && core.CombatSystem.CanAttackTarget(atk, oppField, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = oppField,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = TideObservation.FieldSlotOf(me, opp),
                        TargetKindCode = 1,
                    });
                }

                if (core.CombatSystem.CanAttackTarget(atk, opp, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = opp, // 对方玩家（无卡槽 → TargetIndex = -1）
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = -1,
                        TargetKindCode = 2,
                    });
                }
            }

            // 角色攻击行（2026-10-10 角色参战遗留收口）：弹药=HeroAttackCounter 层数（CanDeclareAttack
            // 的 GetPower 分支同门），无卡槽 → Card=null/SourceIndex=-1；Apply 按 HeroAttacker 分流。
            if (core.CombatSystem.CanDeclareAttack(me, me))
            {
                for (int j = 0; j < oppBf.Count; j++)
                {
                    var t = oppBf[j];
                    if (!core.CombatSystem.CanAttackTarget(me, t, me)) continue;
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = t,
                        SourceIndex = -1,
                        TargetIndex = TideObservation.CardIndex(me, opp, Zone.Battlefield, j),
                        TargetKindCode = 1,
                    });
                }

                if (core.CombatSystem.CanAttackTarget(me, opp, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = opp,
                        SourceIndex = -1,
                        TargetIndex = -1,
                        TargetKindCode = 2,
                    });
                }

                // 角色攻击对方场地（v15：目标=场地专用槽，与单位攻击行同口径）
                if (oppField != null && core.CombatSystem.CanAttackTarget(me, oppField, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = oppField,
                        SourceIndex = -1,
                        TargetIndex = TideObservation.FieldSlotOf(me, opp),
                        TargetKindCode = 1,
                    });
                }
            }
        }

        /// <summary>战场单位列表（v15 拆场地）：剔场地卡按原序——枚举器循环下标与观测
        /// 战场槽 [0..8] 的单位序编码对齐（CardIndex(zoneIndex)=单位序号）。</summary>
        private static List<Card> BattlefieldUnits(ZoneManager zm, Player p)
        {
            var cards = zm.GetCards(p, Zone.Battlefield);
            var units = new List<Card>(cards.Count);
            foreach (var c in cards)
                if (c != null && !c.IsFieldCard()) units.Add(c);
            return units;
        }

        /// <summary>该侧场地卡（v15：与 BoardState.FieldCardOf 同口径——异常多张取首张）。</summary>
        private static Card FieldCardOf(ZoneManager zm, Player p)
        {
            var cards = zm.GetCards(p, Zone.Battlefield);
            foreach (var c in cards)
                if (c != null && c.IsFieldCard()) return c;
            return null;
        }

        /// <summary>英雄技能行（2026-10-15 改版：技能=技能区法术、每回合一次=横置闸）：技能卡在场/
        /// 未横置/未沉默 + 逐效果 CanActivate 预检（ActivateAsync 守卫镜像）。
        /// 挂 1~3 效果——**逐效果展开目标集**（ModeIndex=效果序号，发动时抉择）；技能卡在场地区——
        /// v3 起场地区槽 [45] 已编码，SourceIndex 可解析。
        /// 2026-11-15 目标选择对齐：与人类的「结算帧选择窗」同源展开（CollectSpecPlan 候选）——
        /// A6（2026-11-24 逐目标单选）：选 N/任意数量/动态数量改首步行（TargetPickPlan 随行开闸
        /// 累积，提交行按预选队列序拼全集）；结算期按预选队列消费（不再靠 AiOrder 代选）。
        /// 目标源=技能卡（与声明收集/结算同源）。</summary>
        private void EnumerateHeroSkill(GameCore core, Player me)
        {
            var skillCard = HeroSkillSystem.ResolveSkillCard(core, me);
            if (skillCard == null) return;                        // 不在场（未标记/被摧毁/弹回）→ 无技能
            if (!core.ZoneManager.GetCards(me, Zone.FieldZone).Contains(skillCard)) return;
            if (skillCard.IsTapped()) return;                     // 每回合一次闸（回合开始 ResetSkillForTurn 解横置）
            if (skillCard.GetEffectiveCounterCount(CounterRules.SilenceCounter) > 0) return; // 沉默不可发动主动效果（效果口径读数——绝缘体同引擎口径）
            var effects = HeroSkillSystem.SkillEffectsOf(skillCard);
            if (effects.Count == 0) return;

            var executor = core.StackEngine.GetExecutor();
            if (executor == null) return;
            var phase = core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby;
            int turn = core.TurnEngine.TurnNumber;

            for (int e = 0; e < effects.Count; e++)
            {
                var effect = effects[e];
                if (UnsupportedForAi(effect)) continue; // 2026-11-15 审计 §1：技能效果含不支持原子 → 该效果行不枚举
                if (!executor.CanActivate(effect, skillCard, me, me, phase, turn)) continue;
                var slots = new List<TargetSet>();
                ExpandDefinitionTargets(core, me, skillCard, effect, 0, slots, sourceOverride: skillCard);
                if (slots.Count == 0) slots.Add(default);
                int slot = TideObservation.IndexOfCard(core, me, skillCard); // 场地区槽（v3 已编码）
                foreach (var set in slots)
                    AddRowsWithInteraction(core, me, effect, TideActionType.HeroSkill, skillCard, e, slot,
                        set.Targets, effect: effect, pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 展开 + A6 计划随行；v22 S2a macro 选项行
            }
        }

        /// <summary>自愿桶待发效果行（v2）：栈机器待发队列中可发动的自愿效果（触发式可选项——
        /// 「响应期自愿触发」决策点）。主动不在此（走 EnumerateActivate 的卡面扫描口径）。
        /// Apply → StackEngine.PlayerActivateVoluntary（速度门在栈机器内）。</summary>
        private void EnumerateVoluntaryTriggers(GameCore core, Player me)
        {
            foreach (var pe in core.StackEngine.GetActivatableVoluntaryEffects(me))
            {
                if (pe?.Effect == null) continue;
                if (pe.Effect.IsActivatedEffect) continue;
                if (UnsupportedForAi(pe.Effect)) continue; // 未来交互原子闸（镜像 SimpleAI；P1 后现无条目）
                Actions.Add(BuildVoluntaryAction(core, me, pe));
            }
        }

        /// <summary>横置产元素行（v3 契约 §1 TapCreature=12）：带地牌特性(LandTrait)的未横置生物，
        /// 横置产 1 元素进临时钱包（产色自动=费用首色，无分支——只决策"哪只/何时"）。
        /// 资格镜像 GameActions.TapCreatureForElement 守卫（教学闸在 RL 为 null 不检）。</summary>
        private void EnumerateTapCreatures(GameCore core, Player me, ZoneManager zm)
        {
            var bf = BattlefieldUnits(zm, me); // v15 拆场地：i 与观测战场单位槽序对齐
            for (int i = 0; i < bf.Count; i++)
            {
                var c = bf[i];
                if (!c.IsAlive || c.IsTapped()) continue;
                if (!c.HasKeyword(Attribute.KeywordRules.LandTrait)) continue;
                if (!ReferenceEquals(c.GetController(), me)) continue;
                Actions.Add(new TideAction
                {
                    Type = TideActionType.TapCreature,
                    Card = c,
                    SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                    TargetIndex = -1,
                });
            }
        }

        // ===================================================== 绿线复合动作（2026-11-29；v24 扩 option 档） =====================================================
        /// <summary>绿「牺牲 → 归根」复合行（mode 0）+ v24（2026-12-01 P2）option 档 modeIndex 1..3——
        /// <see cref="GreenOptionExecutor"/>：OpenT2/OpenT4/Payoff 整段内部执行，把 20 步承诺降到
        /// 3–5 个入口决策（规划 §5.1；模型只学「进/不进/中途改道/放弃」）。
        /// mode 0 合法性（2026-11-29 晚修订）：**手里有归根（PlayCard 行在列）且执行器真能选到牺牲目标**
        /// （GreenCycleCandidates 非空）；总价（归根+牺牲）付不出不算合法。不要求池地≥3。
        /// mode 1..3 前置（判据=GreenPlan 单源，与脚本同判据）：OpenT2=2 精灵+1 沃土在手
        /// （StartupKeyReady）；OpenT4=沃土+归根在手 ∧ 后手再要求可再铺 ≥2 地（先手 T3 形池 3 即费基，
        /// 不预铺地——脚本同判）；Payoff=池/墓有阿格洛斯 ∧ 归根行在列（可付）∧ 有可献材料。
        /// 全部插最前：EnforceActionCap 截断保「前 MaxActions-1 + 末位」，option 行不能被截掉。
        /// mode1..3 行 Card=null/SourceIndex=-1/PickMode=2（复合标记），档位在 [4]modeIndex
        /// （Signature 含 ModeIndex，四档互不误并）。</summary>
        private void EnumerateGreenCycle(GameCore core, Player me)
        {
            TideAction? genel = null;
            foreach (var a in Actions)
            {
                if (a.Type == TideActionType.PlayCard && a.Card != null && a.Card.ID == GreenReturnCardId)
                {
                    genel = a;
                    break;
                }
            }

            // ===== v24 option 档（mode 1..3）：倒序插入，最终表头顺序 = [mode0, mode1, mode2, mode3] =====
            var options = new List<TideAction>();
            if (GreenPlan.StartupKeyReady(core, me))
            {
                options.Add(new TideAction
                {
                    Type = TideActionType.GreenCycle,
                    Card = null, SourceIndex = -1, TargetIndex = -1,
                    ModeIndex = GreenOptionExecutor.ModeOpenT2, PicksRemaining = 0, PickMode = 2,
                });
            }
            bool first = ReferenceEquals(core.Player1, me);
            bool t4Key = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                         && GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) > 0;
            if (t4Key && !first)
            {
                // 后手 T4 形要「落 2 地」：地牌上限余量 ≥2 且非 key 可作地卡 ≥2（挑牌同 macro 行口径）
                int landSlack = core.ElementPool.GetLandCap(me) - GreenPlan.TotalLands(core, me);
                if (landSlack >= 2 && CountLandFoldEligible(core, me) >= 2)
                {
                    options.Add(new TideAction
                    {
                        Type = TideActionType.GreenCycle,
                        Card = null, SourceIndex = -1, TargetIndex = -1,
                        ModeIndex = GreenOptionExecutor.ModeOpenT4, PicksRemaining = 0, PickMode = 2,
                    });
                }
            }
            else if (t4Key && first)
            {
                options.Add(new TideAction
                {
                    Type = TideActionType.GreenCycle,
                    Card = null, SourceIndex = -1, TargetIndex = -1,
                    ModeIndex = GreenOptionExecutor.ModeOpenT4, PicksRemaining = 0, PickMode = 2,
                });
            }
            if (genel != null
                && (GreenPlan.HasPantherInPool(core, me) || GreenPlan.HasPantherInGrave(core, me))
                && HasGreenSacrificeMaterial(core, me))
            {
                options.Add(new TideAction
                {
                    Type = TideActionType.GreenCycle,
                    Card = null, SourceIndex = -1, TargetIndex = -1,
                    ModeIndex = GreenOptionExecutor.ModePayoff, PicksRemaining = 0, PickMode = 2,
                });
            }
            for (int i = options.Count - 1; i >= 0; i--) Actions.Insert(0, options[i]);

            // ===== mode 0 旧两步（原口径不动） =====
            var cands = GreenCycleCandidates(core, me);
            if (cands.Count == 0) return;
            if (genel == null) return;
            // 2026-11-29 追加：总价（归根 + 牺牲）付不出就不算合法——只查归根会在技能扣费后失败
            var sacRow = FindSacrificeRow(Actions);
            if (sacRow == null || !GreenCycleAffordable(core, me, genel.Value, sacRow.Value)) return;
            // 2026-11-29 04:3x（用户口径）：**只出一条复合行**，不做 1/2/全部的档位——
            // 「献几张」不是模型要学的东西；复合行=「把资源（池卡+小精灵）一次献掉 → 归根」。
            // PicksRemaining 只作信息位（本次会增加几个彩元素），用于标定对齐，不作档位。
            // 插到最前：EnforceActionCap 截断时保「前 MaxActions-1 + 末位」，复合行不能被截掉
            Actions.Insert(0, new TideAction
            {
                Type = TideActionType.GreenCycle,
                Card = genel.Value.Card,
                SourceIndex = genel.Value.SourceIndex,
                TargetIndex = -1,
                PicksRemaining = cands.Count,
                PickMode = 2,          // 2 = 复合动作标记（0=普通行 / 1=选项提交行）
                ModeIndex = 0,         // v24：档位显式置 0（旧两步；struct 默认同值，显式化防歧义）
            });
        }

        /// <summary>v24（2026-12-01 P2）：铺地折叠意义下「可当土地烧」的手牌张数（macro/option 铺地
        /// 同口径：CanPlaceAsLand ∧ 非 key ∧ 无费用降低指示物）——OpenT4 后手前置「2 地」的计数。</summary>
        private static int CountLandFoldEligible(GameCore core, Player me)
        {
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList();
            var keep = GreenPlan.BuildKeepSet(core, me);
            int n = 0;
            foreach (var c in hand ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (GreenPlan.IsKeyForLandFold(core, me, c, keep)) continue;
                n++;
            }
            return n;
        }

        /// <summary>v24（2026-12-01 P2）：有无绿牺牲材料（Payoff 前置——镜像 GreenOptionExecutor.Sacrifice
        /// 的候选收集：战场任意单位 / 池卡 / 元素池区卡 任一存在即可，OrderSacrifice 内部再排除归根/场上阿格洛斯）。</summary>
        private static bool HasGreenSacrificeMaterial(GameCore core, Player me)
        {
            if ((core.ZoneManager.GetCards(me, Zone.Battlefield)?.Count ?? 0) > 0) return true;
            if (core.ElementPool.GetPooledCards(me).Any(pc => pc?.SourceCard != null)) return true;
            if ((core.ZoneManager.GetCards(me, Zone.ElementPool)?.Count ?? 0) > 0) return true;
            return false;
        }

        // ===================================================== 响应窗口枚举辅助 =====================================================

        private static TideAction BuildGuardAction(GameCore core, Player me, ResponseOption opt)
        {
            var attackTarget = opt.AttackInstance.Targets != null && opt.AttackInstance.Targets.Count > 0
                ? opt.AttackInstance.Targets[0]
                : null;
            return new TideAction
            {
                Type = TideActionType.Guard,
                Card = opt.SourceCard,
                Guarder = opt.SourceCard != null ? (Entity)opt.SourceCard : (Entity)opt.SourcePlayer,
                Target = attackTarget,
                Targets = attackTarget != null ? new List<Entity> { attackTarget } : null,
                AttackInstance = opt.AttackInstance,
                SourceIndex = TideObservation.IndexOfCard(core, me, opt.SourceCard),
                TargetIndex = attackTarget is Card tc ? TideObservation.IndexOfCard(core, me, tc) : -1,
                TargetKindCode = attackTarget is Player ? 2 : (attackTarget is Card ? 1 : 0),
                ResponseContext = true,
            };
        }

        private static TideAction BuildVoluntaryAction(GameCore core, Player me, PendingEffect pe)
        {
            var srcCard = pe.Source as Card;
            return new TideAction
            {
                Type = TideActionType.VoluntaryTrigger,
                Card = srcCard,
                Effect = pe.Effect,
                Pending = pe,
                SourceIndex = srcCard != null ? TideObservation.IndexOfCard(core, me, srcCard) : -1,
                TargetIndex = -1, // 触发式目标由定义解析，不展开
                ResponseContext = true,
            };
        }

        /// <summary>响应出牌行（v2）：手牌卡在响应窗口打出（发动无效/效果无效等反制）。
        /// 预检镜像 GameActions.PlayCardInResponse/PushCardCast：速度门（2026-11-01 统一口径：
        /// 速≥1 且 速≥记速器——同速可接；响应窗口恒非空栈，空栈首动豁免不触发）
        /// + RuleHooks + 战场容量 + 费用（含 pending 承诺）+ 目标域；目标逐张展开。</summary>
        private void EnumerateRespondPlay(GameCore core, Player me)
        {
            var engine = core.StackEngine;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                if (!RuleHooks.CanPlay(core, me, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, me, c) != null) continue; // 代价门槛镜像（①可支付②无目标③按色地牌——2026-10-31 代价地牌统一定案）
                int castSpeed = SpeedCalculator.GetCardCastSpeed(c);
                if (castSpeed < 1 || castSpeed < engine.SpeedCounter.CurrentSpeed) continue; // 同速可接（镜像 PushCardCast/CollectAvailableResponses）
                if (!IsSpell(c) && !c.IsFieldCard() && !core.ZoneManager.HasBattlefieldSpace(me)) continue; // 场地卡落场地格不计容量（P8）

                int modes = ModeCount(c);
                var castDefs = GameActions.GetCastableEffectDefinitions(c);
                for (int m = 0; m < modes; m++)
                {
                    if (!GameActions.CanAffordCast(core, me, c, m)) continue;
                    if (!TargetDomainService.HasPlayableTargets(core, me, c, m)) continue;
                    if (m < castDefs.Count && UnsupportedForAi(castDefs[m])) continue; // 2026-11-15 审计 §1：镜像 EnumeratePlayCard 闸

                    int src = TideObservation.CardIndex(me, me, Zone.Hand, i);
                    foreach (var set in ExpandCardTargets(core, me, c, m))
                        AddRowsWithInteraction(core, me, m < castDefs.Count ? castDefs[m] : null,
                            TideActionType.RespondPlay, c, m, src, set.Targets, response: true,
                            reference: ReferencePickOf(core, me, c, m, set.Targets),
                            pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 展开 + A6 多步计划随行；v22 S2a macro 选项行
                }
            }
        }

        /// <summary>带目标组合的动作行构造（PlayCard/RespondPlay/Activate/RespondActivate）：
        /// 填 Target 兼容别名、槽位与目标类别特征。reference=参照角色选位镜像（步5 §3.5——
        /// Reference Enumerate spec 的选择结果带进动作行，特征 [11] 编码；null=无参照）。
        /// A6（2026-11-24）：PicksRemaining 单步行默认哨兵化（有目标=1/无目标=0）——
        /// 首步行/提交行由 AttachPickPlan / EnumeratePickSteps 显式覆盖。</summary>
        private TideAction BuildTargetedRow(TideActionType type, Card card, int modeIndex, int sourceSlot,
            List<Entity> targets, bool response = false, EffectDefinition effect = null, Entity reference = null)
        {
            var a = new TideAction
            {
                Type = type,
                Card = card,
                ModeIndex = modeIndex,
                Targets = targets,
                Effect = effect,
                SourceIndex = sourceSlot,
                ResponseContext = response,
                Reference = reference,
                ReferenceIndex = reference is Card rc ? TideObservation.IndexOfCard(_core, _me, rc) : -1,
            };
            a.PlacementCell = -1; // P2：落格行由展开层写格下标（struct 默认 0 须显式哨兵化）
            a.SummonPlan = -1;    // v20：召唤计划行由 EmitSummonPlanRows 写（哨兵化同理）
            a.SummonUnityHits = -1;
            a.PicksRemaining = targets != null && targets.Count > 0 ? 1 : 0; // A6：单步行默认
            if (targets != null && targets.Count > 0)
            {
                a.Target = targets[0];
                a.TargetIndex = targets[0] is Card tc ? TideObservation.IndexOfCard(_core, _me, tc) : -1;
                a.TargetKindCode = targets[0] is Card ? 1 : (ReferenceEquals(targets[0], _me) ? 3 : 2);
            }
            else
            {
                a.TargetIndex = -1;
                a.TargetKindCode = 0;
            }
            return a;
        }

        // ===================================================== 目标展开（镜像 SimpleAI.ChooseTargets 口径） =====================================================

        /// <summary>目标集合行（2026-11-15 目标选择对齐；**A6 2026-11-24 逐目标单选改版**）：
        /// Targets=预选目标集（null=引擎自动解析；单步行=计划序拼接含 Forced 占位；首步行=单候选）。
        /// Counts 随组合/子集/前缀行退役删除——动态数量的 Counts 由 TargetPickGate 提交时重建。</summary>
        private readonly struct TargetSet
        {
            public readonly List<Entity> Targets;
            /// <summary>A6 多步拾取计划（null=单步行/引擎自动——可直发 Apply）。</summary>
            public readonly TargetPickPlan Plan;
            /// <summary>v22 S2a：macro=选项提交行（Targets=null + Plan；EmitFromPlan 的
            /// macro/both 模式产，行构造层置 PickMode=1）。</summary>
            public readonly bool Macro;
            public TargetSet(List<Entity> targets) { Targets = targets; Plan = null; Macro = false; }
            public TargetSet(List<Entity> targets, TargetPickPlan plan, bool macro = false)
            { Targets = targets; Plan = plan; Macro = macro; }
        }

        /// <summary>出牌目标展开（PlayCard/RespondPlay 共用）：FirstDomainEffect 找带组合域的施放即结算效果，
        /// 按其 SelectionMode 展开；无目标效果返回 [null]（单行，引擎自动解析）。</summary>
        private static List<TargetSet> ExpandCardTargets(GameCore core, Player me, Card card, int modeIndex)
        {
            var result = new List<TargetSet>();
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null)
            {
                result.Add(default); // 无需选目标 → 引擎自动
                return result;
            }
            ExpandDefinitionTargets(core, me, card, def, modeIndex, result);
            // A6：动态数量可付性预滤随 Counts 退役——改为 EmitFromPlan 内的可付完成存在性检查
            //（TargetPickGate.CompletionExists）；全不可付时上方已兜底默认行
            if (result.Count == 0) result.Add(default);
            return result;
        }

        /// <summary>按效果定义的目标模式展开（**A6 2026-11-24 逐目标单选改版**；v8/2026-11-15 的
        /// 组合/子集/前缀行口径已退役）：两口径（PerAtomTargets 逐原子 / header 域共享）都先构建
        /// <see cref="TargetPickPlan"/>（CollectSpecPlan / SelectionMode 单源），再由
        /// <see cref="EmitFromPlan"/> 按计划出行——剩余恰 1 步=旧行形逐候选一行；多步/含可变=
        /// 首步行（逐候选 1 目标/行，驱动开 TargetPickGate 累积）；纯 Forced/全自动=单行占位。</summary>
        private static void ExpandDefinitionTargets(GameCore core, Player me, Card card, EffectDefinition def,
            int modeIndex, List<TargetSet> sink, Entity sourceOverride = null)
        {
            var plan = def.PerAtomTargets
                ? BuildPerAtomPlan(core, me, card, def, sourceOverride)
                : BuildHeaderPlan(core, me, card, def, modeIndex, sourceOverride);
            EmitFromPlan(core, me, plan, sink);
            if (sink.Count == 0) sink.Add(default); // 全自动/无域/全不可付 → 单行 null（引擎自解析）
        }

        /// <summary>参照角色选位（步5 §3.5）：效果 spec 计划首个 Enumerate spec 为 Reference 时，
        /// 行内 Targets 首个选位即参照（v1 单参照）——镜像进 TideAction.Reference/ReferenceIndex
        /// 供特征 [11] 编码（AI 枚举了参照，特征里必须看得到，否则等于没学）。
        /// null=非参照先行卡（普通目标行）。</summary>
        private static Entity ReferencePickOf(GameCore core, Player me, Card card, int modeIndex, List<Entity> targets)
        {
            if (targets == null || targets.Count == 0) return null;
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null || !def.PerAtomTargets) return null;
            var ctx = BuildTargetCtx(core, me, card);
            var plan = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx);
            var first = plan.FirstOrDefault(s => s.AiMode == CardCore.Attribute.AiPickMode.Enumerate);
            return first != null && first.Role == CardCore.Attribute.TargetSpecRole.Reference
                ? targets[0] : null;
        }

        /// <summary>逐原子拾取计划构建（A6 2026-11-24 逐目标单选；v8/步5/2026-11-15/P0 历史口径收敛）：
        /// 按 CollectSpecPlan 规格**仅取 AiMode=Enumerate 的 spec**，逐 spec 分档——
        /// 任意数量（-1）/动态数量（-3）= <see cref="TargetPickPlan.SpecKind.Variable"/>（prefix 原子
        /// 候选过 HeroSkillTargetPolicy 共享序——「祭几张」型自由拾取）；AutoTake∧effCount&lt;=1=跳过
        /// （引擎自动取，无占位）；AutoTake= Forced（前 N 候选占位）；选一= Fixed(1)；选 N= Fixed(k)
        ///（k&gt;候选数=丢弃该 spec——旧组合枚举无组合口径）。计划序=specs 收集序
        ///（=引擎预选队列消费序，提交行 Targets 顺序单源）。无模型 spec 返回 null。</summary>
        private static TargetPickPlan BuildPerAtomPlan(GameCore core, Player me, Card card, EffectDefinition def,
            Entity sourceOverride)
        {
            var ctx = BuildTargetCtx(core, me, card, sourceOverride);
            var specs = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx)
                .Where(s => s.AiMode == CardCore.Attribute.AiPickMode.Enumerate)
                .ToList();
            if (specs.Count == 0) return null;

            var plan = new TargetPickPlan
            {
                AtomCount = def.Effects?.Count ?? 0,
                Def = def,
                FirstSpecIsReference = specs[0].Role == CardCore.Attribute.TargetSpecRole.Reference,
                Key = $"{card?.ID ?? "-"}/{def?.Id ?? "-"}",
            };
            foreach (var spec in specs)
            {
                var cands = spec.Candidates ?? new List<Entity>();
                bool dynamic = spec.EffCount == AtomicEffectInstance.DynamicTargetCount;
                if (spec.EffCount == -1 || dynamic)
                {
                    // P0（2026-11-19 无域原子目标）：牺牲/蛰伏候选过共享 policy 序（排除归根/场上
                    // 阿格洛斯、蛰伏滤未横置池地）——顺序单源 CardCore.AI.HeroSkillTargetPolicy
                    //（A6 起由 prefix-k 收窄行改自由拾取，提交时按该序规范化=旧前缀行序兼容）。
                    List<Entity> ordered = cands;
                    if (NoDomainTargetScopes.IsPrefixAtom(spec.Atom, def))
                        ordered = spec.Atom.Type == AtomicEffectType.Sacrifice
                            ? HeroSkillTargetPolicy.OrderSacrifice(core, me, cands)
                            : HeroSkillTargetPolicy.OrderDormancy(core, me, cands);
                    if (ordered.Count == 0) continue; // 空 Variable=丢弃（旧子集行 0 行口径）
                    plan.Specs.Add(new TargetPickPlan.Spec
                    {
                        Kind = TargetPickPlan.SpecKind.Variable,
                        Candidates = ordered,
                        AtomIndex = dynamic ? spec.AtomIndex : -1,
                        Dynamic = dynamic, // -3：提交行重建 Counts（base×N 计价）
                    });
                    plan.HasVariable = true;
                    plan.HasDynamic |= dynamic;
                }
                else if (spec.AutoTake && spec.EffCount <= 1)
                {
                    continue; // 单目标免弹档：不预选、无占位（引擎自动取）
                }
                else if (spec.AutoTake)
                {
                    var forced = new List<Entity>(); // 候选≤需求的选 N 档：占位=前 N 候选（与引擎 AutoTake 同取值）
                    for (int i = 0; i < cands.Count && i < spec.EffCount; i++) forced.Add(cands[i]);
                    if (forced.Count == 0) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    {
                        Kind = TargetPickPlan.SpecKind.Forced,
                        Candidates = cands,
                        ForcedTargets = forced,
                    });
                }
                else if (spec.EffCount <= 1)
                {
                    if (cands.Count == 0) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    { Kind = TargetPickPlan.SpecKind.Fixed, K = 1, Candidates = cands });
                }
                else
                {
                    // 选 N：候选≤需求已由 AutoTake 吸收（ShouldAutoTake）；k>候选数=丢弃（旧口径无组合）
                    if (spec.EffCount > cands.Count) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    { Kind = TargetPickPlan.SpecKind.Fixed, K = spec.EffCount, Candidates = cands });
                }
            }
            foreach (var s in plan.Specs)
                if (s.Kind == TargetPickPlan.SpecKind.Fixed) plan.FixedTotal += s.K;
            return plan.Specs.Count > 0 ? plan : null;
        }

        /// <summary>header 域共享口径计划构建（A6 2026-11-24；旧 SelectionMode 分支收敛）：
        /// 无域/None/随机 → null（单行交引擎）；Whole/WholeUnion 与全取兜底（need≤0 或 ≥候选）=
        /// Forced 全取；选一 = Fixed(1)；任意数量（-1）= Variable（非动态——目标集即选择结果，
        /// 无 base×N 计价）；Multiple/MultipleUnion = Fixed(k)。
        /// 候选 = ResolveCandidates（与引擎 ResolveCompositionTargetsAsync / SimpleAI.ChooseTargets 同源）。</summary>
        private static TargetPickPlan BuildHeaderPlan(GameCore core, Player me, Card card, EffectDefinition def,
            int modeIndex, Entity sourceOverride)
        {
            var domain = DomainOfMode(def, modeIndex);
            if (domain == null || EffectDomainResolver.IsEmpty(domain) || def.SelectionMode == SelectionMode.None) return null;
            var ctx = BuildTargetCtx(core, me, card, sourceOverride);
            var candidates = CardCore.Attribute.EffectHandlerRegistry.ResolveCandidates(domain, def.TargetFilter, ctx);
            if (candidates == null || candidates.Count == 0) return null;

            var plan = new TargetPickPlan { Def = def, Key = $"{card?.ID ?? "-"}/{def?.Id ?? "-"}" };
            void AddForced()
            {
                plan.Specs.Add(new TargetPickPlan.Spec
                {
                    Kind = TargetPickPlan.SpecKind.Forced,
                    Candidates = candidates,
                    ForcedTargets = new List<Entity>(candidates), // 全取占位（不弹选择）
                });
            }
            if (def.SelectionMode == SelectionMode.Whole || def.SelectionMode == SelectionMode.WholeUnion)
            {
                AddForced();
                return plan;
            }
            if (def.RandomTarget) return null; // 随机自动抽取：单行交引擎
            if (SelectionModeRules.IsPickOne(def.SelectionMode))
            {
                plan.Specs.Add(new TargetPickPlan.Spec
                { Kind = TargetPickPlan.SpecKind.Fixed, K = 1, Candidates = candidates });
                plan.FixedTotal = 1;
                return plan;
            }
            if (def.TargetCount == -1)
            {
                // 任意数量（2026-11-15 对齐人类「任意数量」窗）→ 可变拾取（非动态）
                plan.Specs.Add(new TargetPickPlan.Spec
                { Kind = TargetPickPlan.SpecKind.Variable, Candidates = candidates });
                plan.HasVariable = true;
                return plan;
            }
            int need = def.TargetCount;
            if (need <= 0 || need >= candidates.Count)
            {
                AddForced(); // 未声明/超出候选 → 全取兜底
                return plan;
            }
            plan.Specs.Add(new TargetPickPlan.Spec
            { Kind = TargetPickPlan.SpecKind.Fixed, K = need, Candidates = candidates });
            plan.FixedTotal = need;
            return plan;
        }

        /// <summary>按计划出行（A6 2026-11-24 逐目标单选）：
        /// ① 纯 Forced（引擎代选占位/全取）→ 单行 Targets=占位拼接（旧全取行口径）；
        /// ② 剩余恰 1 步且无可变 → 旧行形：逐候选一行，Targets=计划序拼接（Forced 占位在位）；
        /// ③ 多步/含可变 → **首步行**：首个模型 spec 逐候选（1 目标/行）+ 计划引用（驱动开闸累积）；
        /// 动态可付完成存在性预检（全不可付 → 0 行 → 调用方兜底默认行，旧 RemoveAll 空→default 口径）。</summary>
        private static void EmitFromPlan(GameCore core, Player me, TargetPickPlan plan, List<TargetSet> sink)
        {
            if (plan == null || plan.Specs.Count == 0) return;
            if (plan.FixedTotal == 0 && !plan.HasVariable)
            {
                sink.Add(new TargetSet(CanonicalForced(plan)));
                return;
            }
            if (plan.FixedTotal == 1 && !plan.HasVariable)
            {
                for (int i = 0; i < plan.Specs.Count; i++)
                {
                    var s = plan.Specs[i];
                    if (s.Kind != TargetPickPlan.SpecKind.Fixed) continue;
                    foreach (var c in s.Candidates)
                        sink.Add(new TargetSet(SpliceSingle(plan, i, c)));
                }
                return;
            }
            int first = plan.FirstModelSpecIndex();
            if (first < 0) return; // 防御（纯 Forced 已在 ① 收口）
            var fs = plan.Specs[first];
            var empty = new List<List<Entity>>();
            foreach (var s in plan.Specs) empty.Add(new List<Entity>());
            if (!TargetPickGate.CompletionExists(core, me, plan, empty, first, 1))
                return; // 全不可付 → 默认行（引擎自动）
            // v22 S2a（时域/粒度修复，docs/二期训练架构_实施计划.md §4）：多步计划按 PicksMode 出行——
            //   macro（默认）：只产 **1 条选项提交行**（Targets=null、[10] 语义保持、[20]=1；选中后
            //     OpenAndAutoComplete 按共享序一次选满提交——「祭 11 张」12 个决策步折叠为 1 步；
            //     链折叠后跨度 35→22、每局步数 40.4→28.4）；
            //   step：A6 现状（首步行逐候选 1 目标/行）；both：并存（诊断用，摊薄 logits）。
            bool emitSteps = PicksMode != "macro";
            bool emitMacro = PicksMode != "step";
            if (emitMacro)
            {
                // 2026-11-29 04:3x（用户口径回退）：**不做 K∈{1,2,全部} 档位**——「献几张」不是模型
                // 要学的东西；可变数量档仍出**一条**全选行（macro 的 Variable 自动补全=全选）。
                // 复合行（GreenCycle）另行收紧候选集合（只收资源，不收战力）。
                sink.Add(new TargetSet(null, plan, macro: true));
            }
            if (emitSteps)
                foreach (var c in fs.Candidates)
                    sink.Add(new TargetSet(new List<Entity> { c }, plan));
        }

        /// <summary>计划序拼接（单步行 Targets）：specIndex 位替换为 [c]，其余 Forced 占位在位
        ///（= 旧笛卡尔行序——同目标集同结算的行形兼容）。</summary>
        private static List<Entity> SpliceSingle(TargetPickPlan plan, int specIndex, Entity c)
        {
            var list = new List<Entity>();
            for (int i = 0; i < plan.Specs.Count; i++)
            {
                if (i == specIndex) { list.Add(c); continue; }
                var s = plan.Specs[i];
                if (s.Kind == TargetPickPlan.SpecKind.Forced && s.ForcedTargets != null)
                    list.AddRange(s.ForcedTargets);
            }
            return list;
        }

        /// <summary>纯 Forced 计划的占位拼接（全取行 Targets）。</summary>
        private static List<Entity> CanonicalForced(TargetPickPlan plan)
        {
            var list = new List<Entity>();
            foreach (var s in plan.Specs)
                if (s.Kind == TargetPickPlan.SpecKind.Forced && s.ForcedTargets != null)
                    list.AddRange(s.ForcedTargets);
            return list;
        }

        // A6（2026-11-24 逐目标单选）：MergeCartesian / AddSubsetRows / AddPrefixRows / EmitCombinations
        // 随组合/子集/前缀行退役删除——多 spec 不再笛卡尔串接（改 TargetPickPlan 计划序逐 spec 拾取），
        // 任意/动态/prefix 数量改「逐候选拾取 + 提交行」（TargetPickGate），Counts 由闸提交时重建。

        /// <summary>P3（2026-11-19 §4.1 建）手牌上限弃牌行——**独立枚举口**（非主动作流）：
        /// 驱动（TideHeadlessDriver）在 HandLimitDiscardGate 挂起时停靠调用。A0（2026-11-24
        /// 回到一期训练目标·逐张弃）改为**每张手牌一行**（Targets=单卡、特征 [10]=1、[3]=该卡槽、
        /// [14..17]=-1）；原「over 张组合行 + MaxDiscardRows=24 截断 + 默认组兜底」随
        /// 「一次选完 over 张」旧语义废弃（over→剩余张数只剩引擎侧元数据，不再进枚举签名）。
        /// 恒至少一行（空手防御行：无目标，交引擎兜底弃第一张）。</summary>
        public static LegalActionEnumerator EnumerateDiscardChoices(GameCore core, Player me,
            IReadOnlyList<Card> hand)
        {
            var lae = new LegalActionEnumerator { _core = core, _me = me };
            var cards = new List<Card>();
            if (hand != null)
                foreach (var c in hand)
                    if (c != null) cards.Add(c); // 不滤 IsAlive——手牌卡 IsAlive=false 是常态（仅战场/在场为 true，池地牌同例）
            if (cards.Count == 0)
            {
                lae.Actions.Add(new TideAction { Type = TideActionType.DiscardChoice, SourceIndex = -1, TargetIndex = -1, PicksRemaining = 0 });
                return lae;
            }

            foreach (var c in cards)
            {
                lae.Actions.Add(new TideAction
                {
                    Type = TideActionType.DiscardChoice,
                    Targets = new List<Entity> { c },
                    SourceIndex = -1,
                    TargetIndex = TideObservation.IndexOfCard(core, me, c),
                    TargetKindCode = 1,
                    PicksRemaining = 1, // A6：每步弃 1 张（构造点不走 BuildTargetedRow，显式哨兵）
                });
            }
            lae.BuildFeatures();
            return lae;
        }

        /// <summary>A6（2026-11-24 逐目标单选）闸内拾取步行枚举——**独立枚举口**（镜像
        /// EnumerateDiscardChoices 的停靠生命周期）：驱动 BuildResult 在 TargetPickGate.HasPending
        /// 时调用。行集=当前 spec 的**剩余候选**（1 目标/行；[10]=计划含可变=-1 / 否则 Fixed 剩余
        /// 总数）+（Variable 且已选≥1 且定格后可付完成）**提交行**（Targets=规范化已选、[10]=0、
        /// [5]=当前选择实价 base×N）。不折叠/不摘除/无兜底行；闸内表恒非空（防御性强制提交行保底）。
        /// 交互参数/落格/召唤计划随 prototype（首步行已带——模型在首步行已选定变体）。</summary>
        public static LegalActionEnumerator EnumeratePickSteps(GameCore core, Player me)
        {
            var lae = new LegalActionEnumerator { _core = core, _me = me };
            var plan = TargetPickGate.PendingPlan;
            if (plan == null)
                return lae; // 防御：空表（调用方 AppendFallback 兜底——不应发生）
            var proto = TargetPickGate.Prototype;
            int cur = TargetPickGate.CurrentSpecIndex;
            if (cur < 0)
                return lae; // 防御：序列已收口（不应发生——驱动收口即清闸）
            var spec = plan.Specs[cur];
            var picked = TargetPickGate.Picked;
            int remaining = plan.FixedRemaining(picked);
            int curPicked = picked[cur] != null ? picked[cur].Count : 0;
            bool candidateAffordable = TargetPickGate.CompletionExists(core, me, plan, picked, cur, 1);
            int firstModel = plan.FirstModelSpecIndex();

            foreach (var c in spec.Candidates)
            {
                if (TargetPickGate.AlreadyPicked(cur, c)) continue;
                if (!candidateAffordable) break; // 可付性只看数量与候选个体无关——一次判定整体收口
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    new List<Entity> { c }, proto.ResponseContext, proto.Effect,
                    plan.FirstSpecIsReference && cur == firstModel ? c : proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.PicksRemaining = plan.HasVariable ? -1 : remaining; // 固定计划：剩余总数（末步=1）
                row.PickMode = 2; // v22 S2a：闸内选项步（step 路径诊断标记，特征 [20]）
                lae.Actions.Add(row);
            }
            if (spec.Variable && curPicked >= 1
                && TargetPickGate.CompletionExists(core, me, plan, picked, cur, 0))
            {
                var sofar = TargetPickGate.CanonicalSoFar();
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    sofar, proto.ResponseContext, proto.Effect, proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.DynamicCounts = TargetPickGate.BuildCountsForCurrent(); // [5] 实价 base×N 可见
                row.PicksRemaining = 0; // 提交行：本步不选目标，只提交当前选择
                row.PickMode = 2;       // v22 S2a：闸内选项步（提交行同属 step 路径）
                lae.Actions.Add(row);
            }
            if (lae.Actions.Count == 0)
            {
                // 防御：候选尽/全不可付而提交行缺位——强制提交当前选择（引擎终审）
                var sofar = TargetPickGate.CanonicalSoFar();
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    sofar, proto.ResponseContext, proto.Effect, proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.DynamicCounts = TargetPickGate.BuildCountsForCurrent();
                row.PicksRemaining = 0;
                row.PickMode = 2; // v22 S2a：闸内选项步（防御强制提交行同标记）
                lae.Actions.Add(row);
            }
            lae.BuildFeatures();
            return lae;
        }

        /// <summary>prototype 随行字段拷贝（交互参数/落格/召唤计划/守卫/待发——首步行选定的变体）。
        /// TideAction 是 struct——row 必须 ref（按值改副本会被丢）。ReferenceIndex 不拷
        ///（BuildTargetedRow 已按本行 reference 现算）。</summary>
        private static void CopyProtoExtras(TideAction proto, ref TideAction row)
        {
            row.Interaction = proto.Interaction;
            row.PlacementCell = proto.PlacementCell;
            row.SummonPlan = proto.SummonPlan;
            row.SummonUnityHits = proto.SummonUnityHits;
            row.Pending = proto.Pending;
            row.AttackInstance = proto.AttackInstance;
            row.Guarder = proto.Guarder;
        }

        // ===================================================== P1（2026-11-19 v0.3）移动/宣言交互行 =====================================================

        /// <summary>含移动/宣言原子的效果的交互参数展开（v0.3 §3.1/§4.2）：
        /// 返回 null=效果无这两类原子（行原样单行）；空表=不可用（无空格/多目标移动——
        /// 该效果不产生行，AI 不发动，不白付）；非空=逐参数一行。
        /// 移动=单目标 v1（targets 中恰 1 个己方战场单位；多目标/无目标不枚举，v0.3 §8），
        /// 行=目标×合法空格（MoveUnitRules 单源，≤MaxMoveRows）；
        /// 宣言=**2026-11-29 起默认空字符串**（不再枚举候选名——空宣言=空转、相当于无奖励卡；
        /// 仅产出一行 InteractionParams），训练侧按空宣言样本降采样/降权。
        /// 两类并存取笛卡尔。declaredNames 仅供预言类别（特征 [16]）。</summary>
        private static List<InteractionParams> InteractionVariants(GameCore core, Player me, Card card,
            EffectDefinition def, List<Entity> targets, out List<string> declaredNames)
        {
            declaredNames = null;
            AtomicEffectInstance moveAtom = null, declareAtom = null, prophecyAtom = null;
            if (def?.Effects != null)
                foreach (var a in def.Effects)
                {
                    if (a == null) continue;
                    if (a.Type == AtomicEffectType.MoveUnit && moveAtom == null) moveAtom = a;
                    if ((a.Type == AtomicEffectType.SearchDeck
                         || a.Type == AtomicEffectType.DeclareHand
                         || a.Type == AtomicEffectType.DeclareDeck)
                        && string.IsNullOrWhiteSpace(a.StringValue) && declareAtom == null) declareAtom = a;
                    // P3（2026-11-19 §4.2）预言类别：封闭三选一（Type:Creature/Spell/Enchantment——
                    // ProphecyHandlerUtil.TypeOptions 同款编码），消费口 AskDimensionAsync 读 DeclaredName
                    if (a.Type == AtomicEffectType.ProphecyNextCard && prophecyAtom == null) prophecyAtom = a;
                }
            if (moveAtom == null && declareAtom == null && prophecyAtom == null) return null;

            // P3-4.2：预言类别三选一行（Type:Creature/Spell/Enchantment——
            // ProphecyHandlerUtil.TypeOptions 同款编码；消费口 AskDimensionAsync 读 DeclaredName，
            /// 特征 [16]=0/1/2）。与移动/宣言并存时在文末统一取笛卡尔（现表无并存卡，防御路径）。
            List<InteractionParams> prophecyVariants = null;
            List<string> prophecyNames = null;
            if (prophecyAtom != null)
            {
                prophecyNames = new List<string> { "Type:Creature", "Type:Spell", "Type:Enchantment" };
                prophecyVariants = new List<InteractionParams>();
                foreach (var n in prophecyNames) prophecyVariants.Add(new InteractionParams { DeclaredName = n });
                if (moveAtom == null && declareAtom == null)
                {
                    declaredNames = prophecyNames;
                    return prophecyVariants;
                }
            }

            // 移动：单目标 v1——targets 恰 1 个己方战场单位才有落格可言
            List<(int x, int z)> cells = null;
            if (moveAtom != null)
            {
                Card unit = null;
                int units = 0;
                if (targets != null)
                    foreach (var t in targets)
                        if (t is Card c && c.IsAlive && c.GetZone() == Zone.Battlefield
                            && ReferenceEquals(c.GetController() ?? c.GetOwner(), me))
                        {
                            unit = c;
                            units++;
                        }
                if (units == 0)
                {
                    // 单目标免弹档（AutoTake）：行 Targets=null（引擎自动取首候选）——从 spec 计划
                    // 取该原子候选定落格单位（AutoTake=候选≤需求，need=1 时恰 1 个；行内 Targets
                    // 保持 null，结算期引擎自动解析出同一单位 + Interaction 落格）
                    var ctx = BuildTargetCtx(core, me, card);
                    var spec = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx)
                        .FirstOrDefault(s => ReferenceEquals(s.Atom, moveAtom));
                    if (spec?.Candidates != null)
                        foreach (var cand in spec.Candidates)
                            if (cand is Card c2 && c2.IsAlive && c2.GetZone() == Zone.Battlefield
                                && ReferenceEquals(c2.GetController() ?? c2.GetOwner(), me))
                            {
                                unit = c2;
                                units++;
                            }
                }
                if (units != 1)
                {
                    // 修复（2026-11-19 反馈）：多目标/无目标移动不展开落格（v0.3 §8）——但**宣言/预言
                    // 变体不受牵连**：无移动维继续走宣言/预言路径（此前整效果弃行=同卡宣言被移动拖死）；
                    // 纯移动效果维持不产生行（无格可指=不发动，不白付）。
                    if (declareAtom == null && prophecyAtom == null) return new List<InteractionParams>();
                    cells = null;
                }
                else
                {
                    cells = GameBoard.MoveUnitRules.LegalDestinations(unit);
                    if (cells.Count == 0) return new List<InteractionParams>(); // 无空格不发动
                    if (cells.Count > MaxMoveRows) cells = cells.Take(MaxMoveRows).ToList();
                }
            }

            // 2026-11-29 用户定案：检索/强夺/窃取的宣言默认空字符串——不枚举候选名、不猜名；
            // 空宣言=效果空转（相当于无奖励的卡），训练侧按空宣言样本降采样/降权。
            // 仍产出一行（DeclaredName=null），让策略可打这张牌并从奖励里学到它没有收益。
            var variants = new List<InteractionParams>();
            if (cells != null)
                foreach (var cell in cells)
                    variants.Add(new InteractionParams { MoveX = cell.x, MoveZ = cell.z });
            if (declareAtom != null && variants.Count == 0)
                variants.Add(new InteractionParams());

            // P3-4.2：预言类别与移动/宣言并存（现表无，防御）——笛卡尔（宣言名位给类别档）
            if (prophecyVariants != null)
            {
                var mixed = new List<InteractionParams>();
                if (variants.Count == 0) variants.Add(new InteractionParams());
                foreach (var v in variants)
                    foreach (var pv in prophecyVariants)
                        mixed.Add(new InteractionParams
                        {
                            DeclaredName = pv.DeclaredName,
                            MoveX = v.MoveX, MoveZ = v.MoveZ,
                        });
                declaredNames = prophecyNames;
                return mixed;
            }
            return variants;
        }

        /// <summary>（P2 2026-11-19 §3.1）永久物落格候选：BoardLayout.UnitCells(己方) 中**空格**的
        /// 格下标（0..8，≤MaxPlaceRows）。仅生物/结界（法术/场地不占单位区格）。
        /// 棋盘未装配（无头/服务器）=几何全格（占用不可知——声明侧不裁，引擎首格兜底；
        /// Apply 侧无棋盘自然不 Pin）。返回 null=非落格行（法术/场地，单行直发）。
        /// v20：空格判定改走单源 SummonPlacementRules.FreeCells（与召唤落位计划共用口径）。</summary>
        private static List<int> PlacementCellChoices(GameCore core, Player me, Card card)
        {
            if (card == null || card.IsSpellCard() || card.IsFieldCard()) return null;
            var board = GameBoard.MoveUnitRules.Current;
            if (board == null)
            {
                // 无棋盘：几何全格（占用不可知——声明侧不裁，≤MaxPlaceRows）
                int ownerIdx = ReferenceEquals(core.Player1, me) ? 0 : 1;
                var geo = GameBoard.BoardLayout.UnitCells(ownerIdx);
                var all = new List<int>();
                for (int i = 0; i < geo.Count && all.Count < MaxPlaceRows; i++) all.Add(i);
                return all;
            }
            var free = GameBoard.SummonPlacementRules.FreeCells(board, me);
            if (free.Count > MaxPlaceRows) free = free.Take(MaxPlaceRows).ToList();
            return free;
        }

        /// <summary>主序列含召唤衍生物原子（v20 2026-11-20 计划 §3.3）：该动作的召唤带落位计划——
        /// 召唤是不可组合原子（MountKinds.NoCompose，2026-11-29 收紧；新合成器不与其他原子同槽，
        /// 历史数据兼容扫描）；计划行展开见 EmitSummonPlanRows，
        /// 结算期 SummonTokenHandler 消费 Interaction.SummonCells。</summary>
        private static bool HasMainSummon(EffectDefinition def)
            => def?.Effects != null
               && def.Effects.Any(a => a != null && a.Type == AtomicEffectType.SummonToken);

        /// <summary>（P1 v0.3 / P2 / v20 计划 §3.3）按目标集出行：无交互原子的效果单行直发；
        /// 含移动/宣言原子的效果逐交互参数一行（变体空集=不产生行）；**永久物（生物/结界）再乘
        /// 落格维一行一格**（PlacementCell=UnitCells 下标，特征 [17]；无空格=该行不产生——上层
        /// HasBattlefieldSpace 已闸满区）。
        /// v20 召唤落位计划行（2026-11-20 计划）：主序列含召唤原子的**法术出牌/主动发动**效果
        ///（非永久物出牌——永久物召唤以自身钉格为聚集核走默认计划）按「默认计划 1 行 + 每空格
        /// 锚点计划各 1 行」展开（合计 ≤MaxSummonRows=12；去重同序列留首；候选空=0 行=不发动）。
        /// 每行带 Interaction.SummonCells（结算期 SummonTokenHandler 逐只按序落位）、
        /// SummonPlan（0=默认/1..9=锚点，特征 [18]）、SummonUnityHits（PredictUnityHits，
        /// 特征 [19]）、PlacementCell=计划首格（特征 [17]——含 Activate 行，防 FoldEquivalentRows 误并）。
        /// 特征 [14]/[15]/[16]/[17]/[18]/[19] 由 BuildFeatures 读取。</summary>
        private void AddRowsWithInteraction(GameCore core, Player me, EffectDefinition def,
            TideActionType type, Card card, int modeIndex, int sourceSlot, List<Entity> targets,
            bool response = false, Entity reference = null, EffectDefinition effect = null,
            TargetPickPlan pickPlan = null, bool pickMacro = false)
        {
            var variants = InteractionVariants(core, me, card, def, targets, out var declaredNames);
            if (variants != null && variants.Count == 0) return; // 交互不可用（空格/候选空/多目标移动）

            // v20 召唤计划行：独立分流（不入 InteractionVariants——不污染宣言/移动/预言路径；
            // 召唤为不可组合原子（NoCompose，2026-11-29）——新组合器不与其它原子同槽，恒无宣言/移动变体）。
            // 永久物出牌仍走 P2 落格行（下方）。
            bool permanentPlay = (type == TideActionType.PlayCard || type == TideActionType.RespondPlay)
                                 && card != null && !card.IsSpellCard() && !card.IsFieldCard();
            if (HasMainSummon(def) && !permanentPlay)
            {
                EmitSummonPlanRows(core, me, def, type, card, modeIndex, sourceSlot, targets,
                    response, reference, effect, pickPlan, pickMacro);
                return;
            }

            // P2：落格维（仅 PlayCard/RespondPlay 的永久物行；Activate/技能不落格）
            List<int> placeCells = null;
            if ((type == TideActionType.PlayCard || type == TideActionType.RespondPlay)
                && (variants == null || variants.Count <= 1))
                placeCells = PlacementCellChoices(core, me, card);
            if (placeCells != null && placeCells.Count == 0) return; // 满区无空格（防御——上层已闸）

            void Emit(InteractionParams inter)
            {
                if (placeCells == null)
                {
                    var row0 = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                        reference);
                    row0.Interaction = inter;
                    if (inter != null && declaredNames != null)
                        inter.DeclaredIndex = Math.Min(declaredNames.IndexOf(inter.DeclaredName), 15);
                    AttachPickPlan(ref row0, pickPlan); // A6：多步计划随行（struct 须 ref——按值改副本会被丢）
                    if (pickMacro) row0.PickMode = 1;   // v22 S2a：选项提交行（Targets=null+Plan）
                    Actions.Add(row0);
                    return;
                }
                foreach (var ci in placeCells)
                {
                    var row = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                        reference);
                    row.Interaction = inter;
                    if (inter != null && declaredNames != null)
                        inter.DeclaredIndex = Math.Min(declaredNames.IndexOf(inter.DeclaredName), 15);
                    row.PlacementCell = ci; // P2：格下标 0..8（特征 [17]）
                    AttachPickPlan(ref row, pickPlan); // A6：多步计划随行（含落格变体各自行）
                    if (pickMacro) row.PickMode = 1;   // v22 S2a：选项提交行（各落格变体各自一条）
                    Actions.Add(row);
                }
            }

            if (variants == null) Emit(null);
            else foreach (var v in variants) Emit(v);
        }

        /// <summary>A6（2026-11-24 逐目标单选）：首步行挂接多步计划——
        /// PicksRemaining=计划需选总数（≥2）；含可变数量 spec=-1（开放步数哨兵）。
        /// TideAction 是 struct——必须 ref 传入，否则改的是副本。</summary>
        private static void AttachPickPlan(ref TideAction row, TargetPickPlan plan)
        {
            if (plan == null) return;
            row.PickPlan = plan;
            row.PicksRemaining = plan.HasVariable ? -1 : plan.FixedTotal;
        }

        /// <summary>召唤计划行总数上限（计划 §3.3：默认 1 + 锚点 ≤9 + 去重余量）。</summary>
        private const int MaxSummonRows = 12;

        /// <summary>召唤计划行展开（v20 计划 §3.3）：默认计划 1 行（SummonCells=null=结算期
        /// DefaultCell）+ 每空格锚点计划 1 行（BuildAnchorPlan 确定性填充）。行特征：
        /// [17]=计划首格（默认行=-1）、[18]=SummonPlan、[19]=SummonUnityHits；Signature 含
        /// plan/cells（防折叠误并）。无空格=0 行（不发动）。count 取召唤原子 value（Max(1,·)）。 </summary>
        private void EmitSummonPlanRows(GameCore core, Player me, EffectDefinition def,
            TideActionType type, Card card, int modeIndex, int sourceSlot, List<Entity> targets,
            bool response, Entity reference, EffectDefinition effect, TargetPickPlan pickPlan,
            bool pickMacro = false)
        {
            var board = GameBoard.MoveUnitRules.Current;
            var free = GameBoard.SummonPlacementRules.FreeCells(board, me);
            if (free.Count == 0) return; // 计划 §3.3：候选空=0 行=不发动

            var summonAtom = def.Effects.First(a => a.Type == AtomicEffectType.SummonToken);
            int count = Math.Max(1, summonAtom.Value);
            var battlefield = core.ZoneManager.GetCards(me, Zone.Battlefield);
            // 计划格衍生物模板的团结门槛（模板自带团结卡时预测含新格自身）
            int tplThreshold = 0;
            if (!string.IsNullOrEmpty(summonAtom.StringValue))
            {
                var tpl = Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(summonAtom.StringValue);
                if (tpl != null) tplThreshold = GameBoard.SummonPlacementRules.UnityThresholdOf(
                    new CardWrapper(tpl) { ID = summonAtom.StringValue });
            }

            int emittedRows = 0;
            void AddRow(List<int> cells, int planId)
            {
                var row = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                    reference);
                AttachPickPlan(ref row, pickPlan); // A6：多步计划随行（各落位计划行共用同一计划；struct 须 ref）
                if (pickMacro) row.PickMode = 1;   // v22 S2a：选项提交行（默认/各锚点计划各一条）
                if (cells != null)
                {
                    row.Interaction = new InteractionParams { SummonCells = new List<int>(cells) };
                    row.PlacementCell = cells[0];
                }
                row.SummonPlan = planId; // 0=默认 / 1..9=锚点（锚点 UnitCells 下标+1）
                // 默认行 [19]=-1（未估——2026-11-20 验收定案）：默认计划=结算期引擎自适应
                //（母巢 2×3 块/贪心逐格现算），声明期格序未定、预测必低估（只算现有团结卡不含
                // 新衍生物）——置 -1 不造假信号；锚点行才给真实预测（站位选择的学习信号）。
                row.SummonUnityHits = cells != null
                    ? GameBoard.SummonPlacementRules.PredictUnityHits(board, me, battlefield, cells, tplThreshold)
                    : -1;
                Actions.Add(row);
                emittedRows++;
            }

            AddRow(null, 0); // 默认计划行（无 SummonCells → 结算期 DefaultCell）
            var emitted = new HashSet<string> { "-" }; // 序列去重（默认行哨兵）
            foreach (var anchor in free)
            {
                if (emittedRows >= MaxSummonRows) break; // 上限兜底（默认 1 + 锚点 ≤9 + 余量）
                var plan = GameBoard.SummonPlacementRules.BuildAnchorPlan(board, me, anchor, count);
                if (plan == null || plan.Count == 0) continue;
                string key = string.Join(".", plan);
                if (!emitted.Add(key)) continue; // 相同序列只留首
                AddRow(plan, anchor + 1);
            }
        }

        // A6（2026-11-24 逐目标单选）：NewCounts / DynamicCountAffordable / EmitCombinations 随
        // 组合/子集/前缀行退役删除——Counts 由 TargetPickGate.BuildCounts 提交时重建；
        // 可付性粗检移 TargetPickGate.CompletionExists（存在性口径）；组合枚举不再需要
        //（等价对拍 verifier 自带局部工具）。

        // ===================================================== 特征构造 =====================================================

        private void BuildFeatures()
        {
            int n = Actions.Count;
            if (_core == null || _me == null)
            {
                // 无枚举上下文（不应发生）——按全 0 特征兜底，维度保持正确
                Features = new float[n * TideObservation.NAction];
                return;
            }
            Features = new float[n * TideObservation.NAction];
            for (int k = 0; k < n; k++)
            {
                var a = Actions[k];
                int b = k * TideObservation.NAction;
                Features[b + 0] = 1f;                                        // valid
                Features[b + 1] = (int)a.Type;                               // type 0..12（2026-11-06 重排后连续无洞）
                Features[b + 2] = a.SourceIndex;                             // cards_ 槽下标（-1=无）
                Features[b + 3] = a.TargetIndex;                             // cards_ 槽下标（-1=无/玩家目标）
                Features[b + 4] = a.ModeIndex;                               // 抉择模式 / HeroSkill=skillId
                Features[b + 5] = ActionCost(a);                             // 费用总和（含 Activate/Voluntary/HeroSkill）
                Features[b + 6] = a.Effect != null                           // 效果定义哈希注册下标 / 1024
                    ? TideCardIndex.IndexOfEffectDefinition(a.Effect) / 1024f
                    : 0f;
                Features[b + 7] = a.TargetKindCode;                          // 0 无/1 卡/2 对方玩家/3 己方玩家
                // A6（2026-11-24 逐目标单选）：组合行退役——[9] 次目标维废止恒 -1；[8] v24（2026-12-01 P2）
                // 改义为 key 烧牌严重度（GreenPlan.KeyBurnSeverity，枚举时缓存于 a.KeyBurn）：
                // 2=烧手里最后一张归根/阿格洛斯 / 1=烧 keep 集 key / 0=非 key / -1=非逐张铺地行（含 macro）。
                // [10]=PicksRemaining 剩余待选数（含本步）：0=无目标/提交行、1=单步行/最后一步、
                // N=纯固定计划剩余步数（≤16 钳）、**-1=计划含可变数量 spec（开放步数哨兵）**。
                bool expanded = a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                    || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate
                    || a.Type == TideActionType.HeroSkill // 2026-11-15：英雄技能也按目标集展开
                    || a.Type == TideActionType.GreenCycle // 2026-11-29：复合行 [10]=献几张（K 变体区分）
                    || a.Type == TideActionType.DiscardChoice; // P3 2026-11-19：弃牌行 [10]=1（逐张）
                Features[b + 8] = a.Type == TideActionType.PlayLand && a.PickMode != 3 ? a.KeyBurn : -1;
                Features[b + 9] = -1;
                Features[b + 10] = expanded
                    ? Math.Max(-1, Math.Min(a.PicksRemaining, 16)) // -1 哨兵原样；N 钳 16（防特征尖峰）
                    : (a.TargetKindCode > 0 ? 1 : 0);              // Attack/Guard 单目标=1，无目标=0
                // v13 参照槽位（步5 2026-11-08 参照 Enumerate 进动作空间）：Reference 角色选位镜像——
                // AI 枚举了参照（活体炸弹的己方生物参照），特征必须可分（否则策略看不到选了哪个参照）。
                // -1=无参照/玩家参照（与 TargetIndex 同口径）。
                Features[b + 11] = expanded ? a.ReferenceIndex : -1;
                // v14 目标区域（2026-11-15 共享规格 v0.2 §6）：首目标的区域序/归属——判定走
                // TargetZoneGrouping 公开单源（枚举者视角=me），LAE 不另写规则；无目标=-1。
                // 多目标只编码首目标（与 target2/3 截断同口径，其余经观测 zoneKind 可分辨）。
                var firstTarget = a.Targets != null && a.Targets.Count > 0 ? a.Targets[0] : a.Target;
                Features[b + 12] = firstTarget is Card tc1
                    ? TargetZoneGrouping.ZoneRankOf(tc1.GetZone())
                    : firstTarget != null ? 0 : -1; // Player 候选=角色组（rank0）
                Features[b + 13] = firstTarget != null ? TargetZoneGrouping.SideRankOf(firstTarget, _me) : -1;
                // P1（2026-11-19 v0.3）移动/宣言参数维：[14]/[15]=Interaction.MoveX/Z（-1=无/非展开行），
                // [16]=宣言候选序号（同效果候选表内 0..15；-1=非宣言行）。移动行=目标×合法空格、
                // 宣言行=候选名逐行——非法格/空候选不产生行（Apply 前已过滤）。
                Features[b + 14] = expanded && a.Interaction != null ? a.Interaction.MoveX : -1;
                Features[b + 15] = expanded && a.Interaction != null ? a.Interaction.MoveZ : -1;
                Features[b + 16] = expanded && a.Interaction != null ? a.Interaction.DeclaredIndex : -1;
                // P2（2026-11-19 §3.1）落格维：永久物 PlayCard/RespondPlay 行=UnitCells(己方) 格下标
                ///（0..8；-1=非落格行）。声明成功即 Pin（TryPinPlacementCell），入场 Resync 钉优先生效。
                // v20（计划 §3.3）闸修复+扩义：召唤计划行（含 Activate/RespondActivate——战斗母巢
                /// 主动召唤）也写「计划首格」——此前类型闸漏 Activate 致 9 个锚点行 [17] 恒 -1，
                /// 被 FoldEquivalentRows 误并成 1 行（AI 看不到站位选择）。
                Features[b + 17] = (a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                                    || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate)
                    ? a.PlacementCell
                    : -1;
                // v20 召唤计划维（计划 §5，NAction 18→20）：[18]=计划 id（0=默认/1..9=锚点/-1=非召唤）；
                // [19]=该计划落位后团结达标数（0..6/-1=默认行未估/非召唤）——站位计划与团结收益
                // 直接关联（拍板保留）。**类型闸必加**（2026-11-20 验收修复）：Attack/Guard/PlayLand/
                // TapCreature/EndTurn/DiscardChoice 等构造点不走 BuildTargetedRow，struct 默认 0
                // 会被误读为「默认召唤计划」——与 [17] 同款类型闸 + BuildTargetedRow 哨兵 -1 双保险。
                bool summonRow = a.SummonPlan >= 0
                    && (a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                        || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate);
                Features[b + 18] = summonRow ? a.SummonPlan : -1;
                Features[b + 19] = summonRow ? a.SummonUnityHits : -1;
                // v22（2026-11-26 二期 S2a）动作语义补盲，NAction 20→26：
                // [20]=pickMode（0=普通行〔struct 默认〕/1=选项提交行〔macro：多步计划一次性完成〕/
                //   2=闸内选项步〔step 诊断〕）——选项行 Targets=空、[10] 语义保持；[20] 已进
                //   Signature 与折叠键（特征行含 [20] 自然入键），选项行不会与普通行误并。
                // [21..24]=该效果（a.Effect，与 [6]effectIdentity 同域——Activate/RespondActivate/
                //   VoluntaryTrigger/HeroSkill 行携带；PlayCard 行 Effect=null 恒 0，效果原子经
                //   卡身份通路可见）前 4 个原子的 AtomTypeIndex/4096（不足补 0；无效果行全 0）。
                //   动机：[6] 是 1024 池标量，玩家自组卡组时近似随机数——原子类型让「这条行在
                //   做什么」对未见卡可读（计划 §4 S2-3）。
                // [25]=原子数/16（钳 16；无效果=0）。
                Features[b + 20] = a.PickMode;
                var atoms = a.Effect?.Effects;
                if (atoms != null)
                {
                    for (int ai = 0; ai < 4; ai++)
                        Features[b + 21 + ai] = ai < atoms.Count && atoms[ai] != null
                            ? CardIdentityService.AtomTypeIndex(atoms[ai].Type.ToString()) / 4096f
                            : 0f;
                    Features[b + 25] = Math.Min(atoms.Count, 16) / 16f;
                }
            }
        }

        private static float ActionCost(TideAction a)
        {
            switch (a.Type)
            {
                case TideActionType.PlayCard:
                case TideActionType.RespondPlay:
                    return GameActions.GetCardCost(a.Card, a.ModeIndex, a.DynamicCounts).Total; // 动态数量：base×N 同表
                case TideActionType.Activate:
                case TideActionType.RespondActivate:
                case TideActionType.VoluntaryTrigger:
                case TideActionType.HeroSkill: // 技能发动费（2026-11-01 锚价现付定案）：与主动效果同价源现推
                    // 2026-11-15：动态数量行按本次所选 N 现推（base×N），与 Apply 的实际扣费同表
                    return CostDerivationService.DeriveElementCosts(a.Effect, 0, a.DynamicCounts).Total; // 效果费现推（主动/自愿桶发动时现付——L1 现推口径）
                default:
                    return 0f;
            }
        }

        // ===================================================== 辅助谓词（SimpleAI 同源口径） =====================================================

        private static int ModeCount(Card c)
        {
            if (!(c is CardWrapper w)) return 1;
            // 法术模式数（CostDerivationService 单源——P12 充能排除已随 2026-11-05 充能系统动作化改版失效）
            return Math.Max(1, CostDerivationService.GetModeCount(w.GetData()));
        }

        private static bool IsSpell(Card c)
            => c is IHasSupertype s && s.Supertype == Cardtype.Spell;

        // 费用可付性：GameActions.CanAfford（含 pending 声明承诺 + 统一混付口径）——消除动作掩码/引擎门槛分叉。

        private static List<EffectDefinition> GetEffectDefinitions(Card card)
        {
            if (!(card is CardWrapper wrapper)) return new List<EffectDefinition>();
            var data = wrapper.GetData();
            if (data?.Effects == null || data.Effects.Count == 0) return new List<EffectDefinition>();
            return CardEffectConverter.ConvertAll(data.Effects, data.ID);
        }

        // ---- 目标展开的 SimpleAI 镜像（ChooseTargets/FirstDomainEffect/DomainOfMode/BuildTargetCtx 同源） ----

        /// <summary>第一个带组合域的非主动效果定义（施放即结算才会随出牌自动跑）；
        /// None 模式（区域自结算类）跳过——不为其选目标。
        /// 法术（2026-10-15 改版）：效果全为主动、施放时抉择其一——modeIndex=效果序号，
        /// 目标展开按所选那条（其余效果本局不发动）。
        /// v8（2026-11-02）：None 过滤对逐原子口径（PerAtomTargets）豁免——选择参数在原子上
        ///（atom.domain/count——kinds 已 2026-11-30 退场），header None 不代表无交互原子。</summary>
        private static EffectDefinition FirstDomainEffect(Card card, int modeIndex)
        {
            var defs = GetEffectDefinitions(card);
            if (card.IsSpellCard())
            {
                // P12：modeIndex 索引非充能可施放列表（充能不算法术模式——与引擎
                // SpellCastAnchor/ResolveSpellEffects 同序；旧按全量 defs 取模式会错位到充能行）
                var castable = GameActions.GetCastableEffectDefinitions(card);
                if (castable.Count == 0) return null;
                var spellDef = castable[Math.Clamp(modeIndex, 0, castable.Count - 1)];
                if (spellDef == null) return null;
                if (spellDef.SelectionMode == SelectionMode.None && !spellDef.PerAtomTargets) return null;
                // 2026-11-30 2.5a：域判空=原子轴并集（TargetDomain 读取退役）
                return !EffectDomainResolver.IsEmpty(EffectDomainResolver.UnionAxisOf(spellDef)) ? spellDef : null;
            }
            foreach (var def in defs)
            {
                if (def.IsActivatedEffect) continue;
                if (def.SelectionMode == SelectionMode.None && !def.PerAtomTargets) continue;
                var domain = DomainOfMode(def, modeIndex);
                if (domain != null && !EffectDomainResolver.IsEmpty(domain)) return def;
            }
            return null;
        }

        /// <summary>def 的组合域（ChoiceDomains 已随 2026-10-31 P12 抉择退役恒 null——
        /// 2026-11-30 2.5a：域=原子轴并集，TargetDomain 读取退役）。</summary>
        private static TargetAxis DomainOfMode(EffectDefinition def, int modeIndex)
        {
            return EffectDomainResolver.UnionAxisOf(def);
        }

        /// <summary>目标解析上下文（镜像引擎来源归因：法术效果来源=角色、场上卡效果来源=该卡）。
        /// sourceOverride：英雄技能=技能卡本体（与声明期收集 CollectEffectDeclarationTargetsAsync /
        /// 结算 PendingEffect.Source 同源——技能卡是法术卡，但效果来源不是角色）。</summary>
        private static EffectExecutionContext BuildTargetCtx(GameCore core, Player me, Card card,
            Entity sourceOverride = null)
        {
            return new EffectExecutionContext
            {
                Source = sourceOverride ?? (card.IsSpellCard() ? (Entity)me : card),
                Controller = me,
                ZoneManager = core.ZoneManager,
                ElementPool = core.ElementPool,
                ModeIndex = 0,
            };
        }
    }
}
