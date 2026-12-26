using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 合成器共享目录（2026-09-14 合成器重做；2026-10-05 两槽定案重构）：
    /// 槽级分支条件目录（代码侧）——UI（EffectComposerScreen）与验证器（TestComposerModel）同源消费，防两套口径。
    ///
    /// 三条件族（BranchSettleKind）：
    /// - 有限分支（Gate）＝局面状态门：与原子产出无关、任意主干原子可挂，效果结算时评估一次；
    ///   达标→Then 奖励，不达标→不奖励也不惩罚（2026-10-09 定案——原对赌惩罚面不还原）；
    /// - 自由分支·产出条件（Outcome）＝读主干 per-target 产出（"伤害击杀 Then xx"），producer 匹配挂条件上；
    /// - 自由分支·事件引擎（Engine）＝倒计时/拼抢等，条件时机内生于引擎事件（参数/预算见 EngineParamRange）。
    /// 条件评估真源仍是 BranchConditionEvaluator（运行时）；此处只暴露「用户可拼」目录与定价（GatePremium）。
    /// 预言族（延迟验证）不进目录（无 premium 定价口径——目录恢复时再议）。
    /// </summary>
    public static class ComposerCatalog
    {
        // ======================================== 自由分支·事件引擎 ========================================

        /// <summary>引擎主干行 → BranchEngineKind 映射（2026-10-05 回表定案；2026-10-08 附加诅咒/附加祝福入列）：
        /// 表行 EffectType 名（EngineCountdown 等）→ 引擎枚举；非引擎行返回 None。</summary>
        public static BranchEngineKind EngineKindOf(AtomicEffectType type)
        {
            switch (type)
            {
                case AtomicEffectType.EngineCountdown: return BranchEngineKind.Countdown;
                case AtomicEffectType.EngineLuckRoll: return BranchEngineKind.LuckRoll;
                case AtomicEffectType.EngineClash: return BranchEngineKind.Clash;
                case AtomicEffectType.EngineManaSurplus: return BranchEngineKind.ManaSurplus;
                case AtomicEffectType.EngineUnity: return BranchEngineKind.Unity;
                case AtomicEffectType.EngineCurseOnDraw: return BranchEngineKind.CurseOnDraw;
                case AtomicEffectType.EngineBlessingOnDraw: return BranchEngineKind.BlessingOnDraw;
                default: return BranchEngineKind.None;
            }
        }

        /// <summary>表行是否引擎主干行（MountKinds 位 5）。</summary>
        public static bool IsEngineTrunkRow(Attribute.AtomicEffectConfig row)
            => HasMountBit(row, MountKind.EngineTrunk);

        /// <summary>2026-11-10 用户定案：自由分支前 6 种引擎奖励=**单个原子**——
        /// 倒计时/运势/拼抢/死亡计数/元素充盈；不允许组合效果引用。
        /// 团结例外（2026-11-16 用户定案：奖励=原子 / 效果引用 / 多原子，用于「回合结束全体攻+2+血+2」
        /// 这类一次触发多原子组合，装载口同源放行）——本谓词不再含 Unity。
        /// 附加诅咒/祝福是另一例外（.IsCursePayloadEngine：原子 + 主动·并列效果引用双通道）。</summary>
        public static bool IsAtomOnlyEngine(BranchEngineKind kind)
            => kind == BranchEngineKind.Countdown || kind == BranchEngineKind.LuckRoll
               || kind == BranchEngineKind.Clash
               || kind == BranchEngineKind.ManaSurplus;

        /// <summary>附加诅咒/附加祝福载荷引擎（双通道：原子 Then + 主动·并列效果引用）。</summary>
        public static bool IsCursePayloadEngine(BranchEngineKind kind)
            => kind == BranchEngineKind.CurseOnDraw || kind == BranchEngineKind.BlessingOnDraw;

        /// <summary>引擎奖励门槛 x 的机制上限（2026-11-10 用户定案：计算引擎自身的限制）：
        /// 元素充盈差值封顶 6、拼抢差额封顶 6——奖励费×时机系数推导出的 x 超过此值即
        /// 条件永远不可达（死档），UI 禁存/装载期点名；其余引擎 -1=无固定上限（倒计时回合、
        /// 运势/团结手填参数；死亡计数已随 2026-11-20 原子属性化不再是门槛引擎，满值口径一并退役）。
        /// 2026-11-18 拼抢改比费后差额封顶 6，旧「拼抢无上限」作废。</summary>
        public static int EngineThresholdCap(BranchEngineKind kind)
            => kind == BranchEngineKind.ManaSurplus || kind == BranchEngineKind.Clash ? 6 : -1;

        /// <summary>组合内限重复行（2026-10-09 全局唯一定案 → 2026-10-19 放开修订）：仅引擎主干
        /// （位 5，倒计时等引擎状态按卡单台账共槽）与规则光环仪典（位 6，运行时同名一槽）维持
        /// 「同一效果一个组合中只出现一次（并列与奖励均计入）」；其余行放开可重复——逐原子目标制下
        /// 按实例独立解析/独立计价，重复=双倍价双倍效。合成期隐藏口径与构筑期兜底共用此单源。
        /// null 行（断链）不拦——断链另有断链告警。</summary>
        public static bool DuplicateRestricted(Attribute.AtomicEffectConfig row)
            => HasMountBit(row, MountKind.EngineTrunk) || HasMountBit(row, MountKind.RuleAura);

        /// <summary>引擎中文名（2026-10-09 代码侧单一来源——AtomText 短文案「自由分支·{名}{x}」消费；
        /// 原界面侧 EngineZh 已随引擎标识行退役删除）。</summary>
        public static string EngineZhOf(BranchEngineKind engine) => engine switch
        {
            BranchEngineKind.Countdown => "倒计时",
            BranchEngineKind.LuckRoll => "运势",
            BranchEngineKind.Clash => "拼抢",
            BranchEngineKind.DeathToll => "死亡计数增幅（已清除·墓碑）",
            BranchEngineKind.ManaSurplus => "元素充盈",
            BranchEngineKind.Unity => "团结",
            BranchEngineKind.CurseOnDraw => "附加诅咒",
            BranchEngineKind.BlessingOnDraw => "附加祝福",
            _ => engine.ToString(),
        };

        /// <summary>引擎参数 x 的钳制范围（UI 输入框与运行时判定共用）。
        /// 2026-10-09 自平衡统一：死亡计数/元素充盈并入拼抢式派生门槛（IsDerivedThresholdEngine）
        /// ——参数区间随「预算=x」旧制一并退役（落入 default；合成器不再出参数行，运行时读推导门槛）。
        /// 团结（2026-10-20 效果序位换轴）为手填参数：x∈[1,6]=所需相邻单位数（六邻封顶 6）。</summary>
        public static void EngineParamRange(BranchEngineKind kind, out int min, out int max)
        {
            switch (kind)
            {
                case BranchEngineKind.LuckRoll: min = 1; max = 6; break;      // 概率门槛：双骰≥x（x=6 双 6 才中=1/36）
                case BranchEngineKind.Unity: min = 1; max = 6; break;         // 团结：所需相邻单位数 x（六邻天然封顶 6）
                case BranchEngineKind.CurseOnDraw: min = 1; max = 3; break;   // 附加诅咒：附加张数（每张各自完整载荷）
                case BranchEngineKind.BlessingOnDraw: min = 1; max = 3; break; // 附加祝福：附加张数（同上）
                default: min = 0; max = 99; break;                            // Countdown：0=按奖励推导费自动换算
            }
        }

        /// <summary>引擎奖励预算（Then 原子锚价合计上限）。2026-10-09 自平衡统一：全引擎 -1 无上限——
        /// 拼抢/倒计时/运势本就无上限；死亡计数/元素充盈/手牌序位原「预算=x（EngineParam）」旧制退役
        /// （门槛与预算同源于 Then 锚价推导，见 CostDerivationService.RewardThreshold）；
        /// 可实现费用上限由 <see cref="BranchRewardCapOf"/> 单源封顶（atom-only 引擎 6）。</summary>
        public static int EngineRewardBudget(BranchEngineKind kind, int engineParam)
            => -1;

        // ---- 分支奖励上限单源（2026-11-20 召唤衍生物入奖励位定案） ----
        // 常量自 EffectComposerScreen 迁入（UI 侧改为 const 别名引用——全仓口径一处改）。

        /// <summary>有限分支奖励费值区间上限：Then 奖励费 0~3（门槛行 Budget 1/2/3 均在此内——本值为全局上界）。</summary>
        public const int LimitedBranchFeeCap = 3;
        /// <summary>自由分支（atom-only 引擎）奖励费值区间上限：0~6（下界 0 允许零费奖励；
        /// 附加诅咒/祝福载荷位不设上限——见 BranchRewardCapOf）。</summary>
        public const int FreeBranchFeeCap = 6;

        /// <summary>分支奖励可实现费用上限（2026-11-20 自 UI RewardFilterCap 提取 CardCore 单源——
        /// UI 库过滤/落槽校验、卡合成保存闸、装载期 CheckBranchPayload、衍生物选卡器 cap 过滤共用）：
        /// · Gate（有限分支）＝门槛行 Budget（AtomicEffectTable.GateBudgetOf——与观测 [3] branchBudget
        ///   同查表口）钳全局上界 LimitedBranchFeeCap；
        /// · Outcome（产出条件·已停新建只读保留）＝条件预算同钳；
        /// · Engine＝附加诅咒/祝福载荷位 **-1 无上限**（2026-11-20 用户定案——延迟与不确定性即代价）；
        ///   其余引擎（atom-only 前四 + 团结）恒 FreeBranchFeeCap。
        /// 注意：UI 侧预言押注行的 Budget 覆盖（RewardCapOf）是展示期特例，不入本口——预言分支
        /// 已停新建，装载/保存复检按本表基础口径。
        /// 另：门槛 Budget=1 时召唤恒放不下（单只最低 2 费=0费模板+2）——选卡器空候选+提示，不放宽。</summary>
        public static int BranchRewardCapOf(BranchEntryData b)
        {
            if (b == null) return -1;
            switch ((BranchSettleKind)b.settle)
            {
                case BranchSettleKind.Gate:
                    return Math.Min(AtomicEffectTable.GateBudgetOf(b.gateId), LimitedBranchFeeCap);
                case BranchSettleKind.Outcome:
                    return Math.Min(OutcomeBudgetOf(b.outcomeId), LimitedBranchFeeCap);
                case BranchSettleKind.Engine:
                    return IsCursePayloadEngine((BranchEngineKind)b.engine) ? -1 : FreeBranchFeeCap;
                default:
                    return -1;
            }
        }

        /// <summary>产出条件预算（Outcome——条件行在 OutcomeConditions 目录，预算 GateBudget 同源查表；
        /// 查不到=0（按无预算编码，奖励会被钳到 0——产出条件已停新建，仅存量只读）。</summary>
        private static int OutcomeBudgetOf(string outcomeId)
        {
            var oc = OutcomeConditions.FirstOrDefault(g => g.Id == outcomeId);
            return oc != null ? GateBudget(oc) : 0;
        }

        /// <summary>派生门槛引擎（2026-10-09 自平衡统一单源）：拼抢/死亡计数/元素充盈——
        /// 门槛 x=Then 奖励锚价实时推导（RewardThreshold），无手填参数、无独立预算。
        /// 消费：合成器参数行门控（EffectComposerScreen）、装载诊断跳参（CardLoader）、
        /// 短文案 x 口径（AtomText）与运行时判定（BranchEngines）。
        /// 团结（2026-10-20 效果序位换轴）不入此族：x∈[1,6] 手填（EngineParamRange），门槛=x。</summary>
        public static bool IsDerivedThresholdEngine(BranchEngineKind kind) => kind switch
        {
            BranchEngineKind.Clash => true,
            BranchEngineKind.ManaSurplus => true, // 2026-12-26：DeathToll 开关已清除（原 2026-11-10 退出派生门槛）
            _ => false,
        };

        // ======================================== 引擎发动方式·奖励发动档（2026-11-08 规则地基单一事实源） ========================================

        /// <summary>自由分支主动行（2026-11-08 规则地基定案；同日模拟/变形退役出组合——
        /// 两行动态主干出列，挂「系统」位转卡直接引用）：附加诅咒（EngineCurseOnDraw）/
        /// 附加祝福（EngineBlessingOnDraw）——发动方式钉主动。
        /// 消费：EngineActivationPinOf（合成器钉值/下拉闸）。（历史消费者 EngineRewardRulesVerifier
        /// 已随 Tools/验证 清理删除，2026-12-08。）</summary>
        public static bool IsActiveFreeBranchRow(AtomicEffectType type)
            => type == AtomicEffectType.EngineCurseOnDraw || type == AtomicEffectType.EngineBlessingOnDraw;

        /// <summary>自动引擎行（主动行以外的全部引擎主干行）：倒计时/运势/拼抢/死亡计数/
        /// 元素充盈/团结——发动方式钉自动（评估口内生于引擎事件）。</summary>
        public static bool IsAutomaticFreeBranchRow(AtomicEffectType type)
            => EngineKindOf(type) != BranchEngineKind.None && !IsActiveFreeBranchRow(type);

        /// <summary>主动奖励引擎（2026-11-08 规则地基定案；同日阶段3修订发射口径）：倒计时/死亡计数/
        /// 元素充盈——奖励只能挂主动效果（Activate_*；发射口 LaunchReward **直发**——固定三主干触发
        /// 立即生效，主动奖励不入待发队列、忽略 tactivate）。资格闸=EffectEligibility.EngineRewardRejectReason。</summary>
        public static bool IsActiveRewardEngine(BranchEngineKind kind)
            => kind == BranchEngineKind.Countdown
               || kind == BranchEngineKind.ManaSurplus;

        /// <summary>自动奖励引擎：运势/拼抢/团结——奖励只能挂自动效果（真实触发时机，达标直发）。</summary>
        public static bool IsAutomaticRewardEngine(BranchEngineKind kind)
            => kind == BranchEngineKind.LuckRoll || kind == BranchEngineKind.Clash
               || kind == BranchEngineKind.Unity;

        /// <summary>引擎主干发动方式单值钉（2026-11-08 定案，取代 2026-10-30 双选组——
        /// EngineActivationFree 已随双选面整删）：主动行（附加诅咒/祝福） → Voluntary；其余引擎行 → Automatic；
        /// 非引擎 → null（宿主形状闸照旧管辖）。
        /// 消费：合成器 EngineActivationPin（图形态判定后委派本口）/发动方式下拉 Changed 闸/验证器。</summary>
        public static EffectActivationType? EngineActivationPinOf(AtomicEffectType type)
            => IsActiveFreeBranchRow(type) ? EffectActivationType.Voluntary
             : IsAutomaticFreeBranchRow(type) ? (EffectActivationType?)EffectActivationType.Automatic
             : null;

        /// <summary>引擎效果头固定档（2026-10-09 自由分支九项定案）：引擎=单原子形态效果，发动方式/时机/
        /// 速度/生效次数由引擎内生触发事件决定——效果头四值按引擎钉死：合成器锁定不可改（ApplyEngineHeaderLock），
        /// 转换期（ConvertOne）对旧数据/手写数据兜底归一。引擎运行时本就无视效果头（BranchEngines 自订阅
        /// 事件）——此表保证显示/计价/数据三面与引擎真实语义一致。
        /// 2026-10-30 注：Limit 已无运行时消费方（效果无次数上限；2026-11-13 起自由分支引擎奖励也取消每回合上限
        /// ，频率由耐久/挂载价付费），保留仅为引擎效果头存档值/内容哈希稳定。
        /// 2026-10-16 解绑定案：运势 FreeTiming=true——时机不再钉死（掷骰随声明时机判定），表内
        /// Timing/Activation 退化为**缺省值**，合成器解锁时机可改，转换期声明值优先、未声明回落此缺省。
        /// 2026-10-20 倒计时固定触发定案：倒计时退回钉死组（自动·回合开始——归零直接触发奖励，
        /// 主干/奖励不拆开，tactivate 不适用）。</summary>
        public readonly struct EngineHeaderPreset
        {
            public readonly EffectActivationType Activation;
            public readonly TriggerTiming Timing;
            public readonly int Speed;
            public readonly int Limit; // 历史成效次数（-1=无限）——2026-10-30 起无消费方，仅供存档/哈希稳定
            /// <summary>自由时机引擎（2026-10-16 解绑）：true=时机可自由声明，
            /// 表内 Activation/Timing 为缺省而非钉死值；速度仍钉。</summary>
            public readonly bool FreeTiming;

            public EngineHeaderPreset(EffectActivationType activation, TriggerTiming timing, int speed, int limit,
                bool freeTiming = false)
            { Activation = activation; Timing = timing; Speed = speed; Limit = limit; FreeTiming = freeTiming; }
        }

        /// <summary>各引擎固定档（null=非引擎）——2026-11-08 规则地基定案分三组：
        /// ① 固定三引擎（倒计时/死亡计数/元素充盈）保持原固定时机（奖励=主动效果，发射口直发
        ///（2026-11-08 阶段3：主干触发立即生效、忽略 tactivate），
        ///    主干表头时机=真实系统时点）：倒计时=自动·准备阶段·无限（2026-10-20 固定触发定案）；
        ///    死亡计数=自动·其他生物死亡·无限；元素充盈=自动·效果结算后·无限（2026-11-06 判据七：
        ///    真实评估口=连锁终点 FlushCardCastSettled，时机列=真实时点）。
        /// ② 自然缺省组（运势/拼抢/团结，2026-11-08 起不再给固定时机——奖励=自动效果自带真实触发
        ///    时机，主干表头时机只是**无奖励时的占位缺省**，可改）：运势缺省准备阶段（掷骰随声明时机）、
        ///    拼抢缺省攻击宣言、团结缺省使用卡牌时——发动方式恒钉自动（EngineActivationPinOf）。
        /// ③ 附加诅咒/祝福=主动·主动钉档·速度 0（部署点=施放结算，主动打出即生效）。</summary>
        public static EngineHeaderPreset? EngineHeaderPresetOf(BranchEngineKind kind) => kind switch
        {
            BranchEngineKind.Countdown => new EngineHeaderPreset(EffectActivationType.Automatic, TriggerTiming.OnStandbyPhase, 0, -1),
            BranchEngineKind.LuckRoll => new EngineHeaderPreset(EffectActivationType.Automatic, TriggerTiming.OnStandbyPhase, 0, -1, freeTiming: true),
            BranchEngineKind.Clash => new EngineHeaderPreset(EffectActivationType.Automatic, TriggerTiming.OnAttack, 0, -1, freeTiming: true),
            BranchEngineKind.ManaSurplus => new EngineHeaderPreset(EffectActivationType.Automatic, TriggerTiming.OnCardCastSettled, 0, -1),
            BranchEngineKind.Unity => new EngineHeaderPreset(EffectActivationType.Automatic, TriggerTiming.OnCardPlayed, 0, -1, freeTiming: true),
            BranchEngineKind.CurseOnDraw => new EngineHeaderPreset(EffectActivationType.Voluntary, TriggerTiming.Activate_Active, 0, 1),
            BranchEngineKind.BlessingOnDraw => new EngineHeaderPreset(EffectActivationType.Voluntary, TriggerTiming.Activate_Active, 0, 1),
            _ => (EngineHeaderPreset?)null,
        };

        // ======================================== 自由分支·产出条件目录 ========================================

        /// <summary>产出条件目录项。Budget（门附加费=Then 预算）：产出条件族=代码常量（各 2）；
        /// 局面门族从表派生（SituationGates 直通）——勿双写。</summary>
        public sealed class GateSpec
        {
            /// <summary>条件 id（评估走 BranchConditionEvaluator，如 "DmgKillsTarget"）。</summary>
            public string Id;
            /// <summary>中文名（UI 显示）。</summary>
            public string DisplayName;
            /// <summary>适用产出族标签（2026-10-06 迁表+中文化定案）：原子表行 Tags 列携带的中文族标签
            /// （如 "伤害产出族"）；null = 非产出条件。</summary>
            public string ProducerTag;
            /// <summary>「如果」句式从句（2026-10-05 文本表述定案）：产出条件摘要走自然句
            /// 「{主干}，如果{IfClause}，{奖励}」（如"消灭了目标"）——与 DisplayName（"消灭目标时"）
            /// 并存：DisplayName 用于 gate-row 下拉名，IfClause 用于摘要句子。null 时回退去尾「时」。</summary>
            public string IfClause;
            /// <summary>门预算（Then 原子锚价上限）：产出条件族=代码常量 2；局面门族=表 Budget 列直通。
            /// 2026-10-23 入表定案：目录项自带预算（与 BuildGatePremium 同源），GateLabel/GateBudget 读此。</summary>
            public int Budget;
        }

        /// <summary>产出族标签词表（2026-10-06 迁表+中文化：族成员名单由原子表 Tags 列维护，代码不再持有数组；
        /// 词表中文、可多标签逗号并列）：伤害族=造成/吸取（穿透档已删 2026-10-31）；诅咒族=附加诅咒；
        /// 宣言族/预言族原子尚未入表（枚举先行）——行入表时带标签即生效。</summary>
        public const string DamageProducerTag = "伤害产出族";
        public const string DeclareProducerTag = "宣言产出族";
        public const string ProphecyProducerTag = "预言产出族";

        /// <summary>自由分支·产出条件全集（原 OutcomeGate 产出族——2026-10-05 两槽定案改归自由分支；
        /// 同日删除：TargetSurvived/Overkill/TargetStillWounded/Overheal）。
        /// 2026-10-23 入表定案的边界：产出条件族保持代码常量（预算 2 内联）——不迁表。</summary>
        public static readonly GateSpec[] OutcomeConditions =
        {
            new GateSpec { Id = "DmgKillsTarget", DisplayName = "消灭目标时", IfClause = "消灭了目标", ProducerTag = DamageProducerTag, Budget = 2 },
            new GateSpec { Id = "DeclareHit",     DisplayName = "宣言命中时", IfClause = "宣言命中",   ProducerTag = DeclareProducerTag, Budget = 2 },
            new GateSpec { Id = "DeclareMiss",    DisplayName = "宣言落空时", IfClause = "宣言落空",   ProducerTag = DeclareProducerTag, Budget = 2 },
            new GateSpec { Id = "ProphecyHit",    DisplayName = "预言命中时", IfClause = "预言命中",   ProducerTag = ProphecyProducerTag, Budget = 2 },
            new GateSpec { Id = "ProphecyMiss",   DisplayName = "预言落空时", IfClause = "预言落空",   ProducerTag = ProphecyProducerTag, Budget = 2 },
        };

        /// <summary>是否产出条件族 id（converter 折叠遗留门步骤时按此归类 Outcome）。</summary>
        public static bool IsOutcomeCondition(string conditionId)
            => !string.IsNullOrEmpty(conditionId)
               && OutcomeConditions.Any(g => g.Id == conditionId);

        /// <summary>某主干原子可挂的产出条件：原子表行 Tags 含条件的族标签才命中（迁表定案）；
        /// 无表行/无族标签 → 空=该原子不可挂产出条件。</summary>
        public static IEnumerable<GateSpec> OutcomeConditionsFor(AtomicEffectType trunk)
        {
            var tags = AtomicEffectTable.GetByType(trunk)?.GetTagList();
            if (tags == null || tags.Count == 0) return Enumerable.Empty<GateSpec>();
            return OutcomeConditions.Where(g => g.ProducerTag != null && tags.Contains(g.ProducerTag));
        }

        // ======================================== 有限分支（局面状态门）目录 ========================================

        /// <summary>门槛行新型 → GateId 静态映射（2026-10-31 阶段D EffectType 唯一化：原
        /// SituationGate 11 行共享拆型，身份改从类型派生）。值=BranchConditionEvaluator
        /// 判定谓词注册 id（卡数据 branch.gateId / IsUniqueGate 同键——不随拆型漂移）；
        /// 表 GateId 列保留作显示/兼容（未翻新行回落读列）。</summary>
        private static readonly System.Collections.Generic.Dictionary<AtomicEffectType, string> _gateIdOfTypes
            = new System.Collections.Generic.Dictionary<AtomicEffectType, string>
        {
            { AtomicEffectType.GateFirstDrawOfTurn, "Unique" }, // 唯一（2026-11-29 由「命运一抽」改版：
                                                               // 判定恒真、限量改走唯一门 IsUniqueGate）
            { AtomicEffectType.GateLifeBelow, "LifeBelowOpp" },
            { AtomicEffectType.GateLifeAbove, "LifeAboveOpp" },
            { AtomicEffectType.GateDeckBelow, "DeckBelowOpp" },
            { AtomicEffectType.GateDeckAbove, "DeckAboveOpp" },
            { AtomicEffectType.GateCreatureBelow, "CreaturesBelowOpp" },
            { AtomicEffectType.GateCreatureAbove, "CreaturesAboveOpp" },
            { AtomicEffectType.GateFirstCardOfTurn, "FirstEffectThisTurn" },
            { AtomicEffectType.GateLandsAtLeast7, "LandsGe7" },
            { AtomicEffectType.GateLandsAtMost3, "LandsLe3" },
            { AtomicEffectType.GateHandEmpty, "HandEmpty" },
            { AtomicEffectType.GateLifeAtMost7, "LifeLe7" },
        };

        /// <summary>是否门槛行新型。</summary>
        public static bool IsGateType(AtomicEffectType type) => _gateIdOfTypes.ContainsKey(type);

        /// <summary>有限分支条件全集（局面状态族）：不读主干产出、任意原子可挂，效果结算时评估一次——
        /// 达标→Then 奖励，不达标→不奖励也不惩罚（2026-10-09 定案，纯条件奖励）。
        /// 2026-10-23 入表定案 + 2026-10-31 阶段D：目录**每次从原子表派生**（表重读即生效）：
        /// 取 MountKinds 含「有限分支」位（MountKind.SituationGate）的行，顺序=表序（装载序号）；
        /// 身份 Id 从行类型派生（_gateIdOfTypes——EffectType 唯一化），表 EffectType 列未翻新行
        /// （仍=SituationGate）回落 GateId 列；判定谓词仍由 BranchConditionEvaluator 代码注册。
        /// 诅咒门（CurseOnDraw）不在列——诅咒通道=引擎主干行 EngineCurseOnDraw（2026-10-08 接棒）。</summary>
        public static GateSpec[] SituationGates => Attribute.AtomicEffectTable.GetAll()
            .Where(r => r != null && HasMountBit(r, MountKind.SituationGate) && !string.IsNullOrEmpty(r.GateId))
            .OrderBy(r => r.Id)
            .Select(r => new GateSpec
            {
                Id = Enum.TryParse<AtomicEffectType>(r.EnumName, out var t) && _gateIdOfTypes.TryGetValue(t, out var gid)
                    ? gid
                    : r.GateId,
                DisplayName = r.DisplayName,
                Budget = r.Budget,
                ProducerTag = null,
            })
            .ToArray();

        /// <summary>代价门哨兵 gateId（2026-11-06 代价挪入有限分支定案·2026-11-08 效果级化）：
        /// 门条件列表的「支付代价」行（原子表_系统.json GateId=本值）——第二槽=代价原子
        ///（减免等值费用，全价 ≤3）。效果合成器加载时把本效果代价行（header.Costs）
        /// **展示期合成**为该门分支编辑，保存时反向回写效果级代价行并剥除哨兵分支——
        /// 哨兵永不落盘（Effects/库均剥），BranchConditionEvaluator 不注册=即使数据泄漏
        /// 也默认不触发（fail-safe）。</summary>
        public const string CostGateId = "CostGate";

        /// <summary>是否局面状态门 id（converter 折叠遗留门步骤时按此归类 Gate）。</summary>
        public static bool IsSituationCondition(string conditionId)
            => SituationGates.Any(g => g.Id == conditionId);

        // ======================================== 构筑限量键（唯一=每卡组 1 张；容量门=按卡组规模） ========================================

        /// <summary>「唯一」门的 gateId（2026-11-29 由命运一抽改版定案）：构筑限量=**每卡组 1 张**
        /// （不同卡 id 也互斥），对局内奖励无条件触发。判定谓词见 BranchConditionEvaluator（恒真）。</summary>
        public const string UniqueGateId = "Unique";

        /// <summary>唯一门（2026-10-11 起）：使用该门的卡每个卡组限 1 张（不同卡 id 也互斥）。
        /// 单一事实源两条：① 结构化——gateId == <see cref="UniqueGateId"/>（2026-11-29「唯一」；
        /// 表行名不再承担判定，改名不破限量）；② 历史——显示名带「【唯一】」后缀的局面门
        ///（表行加后缀即生效，构筑 UI 拦截/随机组卡过滤自动跟进）。
        /// 2026-11-02 命运一抽曾退役唯一改走容量门；2026-11-29 容量门整族退役、改回唯一门。</summary>
        public static bool IsUniqueGate(string gateId)
            => !string.IsNullOrEmpty(gateId)
               && (gateId == UniqueGateId
                   || SituationGates.Any(g => g.Id == gateId
                       && g.DisplayName != null && g.DisplayName.EndsWith("【唯一】", StringComparison.Ordinal)));

        /// <summary>唯一门显示名（未知名回退 id 本身——提示文案用）。</summary>
        public static string UniqueGateDisplayName(string gateId)
            => SituationGates.FirstOrDefault(g => g.Id == gateId)?.DisplayName ?? gateId;

        /// <summary>构筑槽容量（唯一门仍硬限）：唯一门恒 **1**；范围光环键也返回 1，但仅作
        /// 随机组卡/旧调用方的避重读数——构筑添加/保存、联机提交已改**警告制**，不再用本容量硬拦
        /// 同名光环（2026-12-03 用户定案：卡组可带多张同 ID 光环，对局中场上光环生效时带同 ID
        /// 光环的卡无法使用）。调用方须先用 <see cref="IsAuraSlot"/> 分流。
        /// **容量门已退役**（2026-11-02 由命运一抽引入、2026-11-29「唯一」改版删除——原「每 10 张
        /// 牌库卡 1 张」规则不再存在）；deckCardCount 仅为签名兼容保留。</summary>
        public static int SlotCapacity(string slotKey, int deckCardCount) => 1;

        /// <summary>构筑限量键是否属于范围光环（「aura:规则id」）——2026-12-03 起同名光环
        /// 不再是硬性每卡组 1 张：构筑添加弹窗警告、保存/联机提交放行；对局同名闸仍由
        /// RuleAuraSystem.BlocksDuplicatePlay 执行。</summary>
        public static bool IsAuraSlot(string slotKey)
            => !string.IsNullOrEmpty(slotKey) && slotKey.StartsWith("aura:", StringComparison.Ordinal);

        /// <summary>构筑限量槽（2026-10-11 构筑规则②；2026-11-29 起唯一门恒「每卡组 1 张」——
        /// 容量门整族退役；2026-12-03 范围光环改警告制）：卡的构筑限量身份
        ///（容量=SlotCapacity；范围光环读 1 仅作避重，不再是硬限）。</summary>
        public sealed class DeckUniqueSlot
        {
            /// <summary>身份键（族前缀+id：「gate:{局面门 id}」/「aura:{仪典短名}」）——同键不同卡互斥。</summary>
            public string Key;
            /// <summary>提示用显示名（如 苦痛仪典/唯一）。</summary>
            public string Display;
        }

        /// <summary>卡携带的构筑限量槽全集（消费方：DeckBuilderScreen 添加/保存拦截、
        /// NetMatchHandshake 联机提交、BattleController.RandomDeckFrom 随机组卡过滤）。三族：
        /// ① 唯一门——槽级 branch 载荷（settle=Gate）gateId 命中 IsUniqueGate（每卡组 1 张；含 2026-11-29
        ///   「唯一」的结构化判定）；
        /// ② 范围光环（仪典类）——RuleAura 原子步（表行 MountKinds 含 RuleAura 位；规则 id 由行类型
        ///   派生），键=「aura:规则id」（**与唯一门同一检测法**；载体可为生物或建筑——2026-12-03
        ///   开放生物载体，检测口不变）。**同名光环不再是每卡组 1 张硬限**（2026-12-03 用户定案）：
        ///   构筑添加时用本键判重并弹窗警告，保存/联机提交放行；对局中场上光环生效时带同 ID 光环的卡
        ///   无法使用（RuleAuraSystem 同名闸），异名可共存。
        ///   属性降低条目（LinkAuras.scope>0）是可叠加条目，不在此键——与运行时口径一致。
        /// （原 ② 容量门「每 10 张牌库卡 1 张」已随 2026-11-29「唯一」改版整族删除。）
        /// 扫描全部效果步骤（含抉择嵌套与旧版 then/else 扁平列）与扁平 AtomicEffects。</summary>
        public static List<DeckUniqueSlot> DeckUniqueSlots(CardData card)
        {
            var slots = new List<DeckUniqueSlot>();
            if (card?.Effects == null) return slots;
            foreach (var fx in card.Effects)
            {
                if (fx == null) continue;
                CollectDeckUniqueSlots(fx.Steps, slots);
                CollectDeckUniqueSlots(fx.AtomicEffects, slots);
            }
            return slots;
        }

        private static void CollectDeckUniqueSlots(List<EffectStepData> steps, List<DeckUniqueSlot> slots)
        {
            if (steps == null) return;
            foreach (var step in steps)
            {
                if (step == null) continue;
                CollectDeckUniqueSlot(step.atomic, slots);
                CollectDeckUniqueSlots(step.thenSteps, slots);
                CollectDeckUniqueSlots(step.elseSteps, slots);
                if (step.choices == null) continue;
                foreach (var choice in step.choices)
                    CollectDeckUniqueSlots(choice?.steps, slots);
            }
        }

        private static void CollectDeckUniqueSlots(List<AtomicEffectEntry> atoms, List<DeckUniqueSlot> slots)
        {
            if (atoms == null) return;
            foreach (var atom in atoms)
                CollectDeckUniqueSlot(atom, slots);
        }

        private static void CollectDeckUniqueSlot(AtomicEffectEntry atom, List<DeckUniqueSlot> slots)
        {
            if (atom == null) return;
            var b = atom.branch;
            if (b != null && (BranchSettleKind)b.settle == BranchSettleKind.Gate && IsUniqueGate(b.gateId))
                AddDeckUniqueSlot(slots, "gate:" + b.gateId, UniqueGateDisplayName(b.gateId));
            var row = AtomicEffectTable.GetByHashId(atom.refId);
            // 阶段D（2026-10-31）：规则 id 从行类型派生（RuleAuraComponents 映射）优先——
            // 表 EffectType 翻新后合成器不再写 str；未翻新行回落 str=规则短名（过渡）
            if (!HasMountBit(row, MountKind.RuleAura)) return;
            var rid = Enum.TryParse<AtomicEffectType>(row?.EnumName ?? "", out var t)
                ? RuleAuraComponents.RuleIdOfType(t)
                  ?? (t == AtomicEffectType.ModifyGameRule ? atom.str : null)
                : atom.str;
            if (!string.IsNullOrEmpty(rid))
                AddDeckUniqueSlot(slots, "aura:" + rid, row?.DisplayName ?? rid);
        }

        private static void AddDeckUniqueSlot(List<DeckUniqueSlot> slots, string key, string display)
        {
            foreach (var s in slots)
                if (s.Key == key) return; // 同卡同键去重
            slots.Add(new DeckUniqueSlot { Key = key, Display = display });
        }

        /// <summary>卡内「唯一」门分支出现次数（**不去重**；2026-11-29 定案）：一张卡最多 1 个——
        /// 规则原文「一个卡组只能有一张卡带有一个此分支的效果」。卡组级限量按**卡**计数
        ///（DeckUniqueSlots 同卡同键去重），本口按**分支**计数，供合成器保存闸与卡组校验拦
        /// 「同一张卡挂两个唯一分支」这种脏卡（现有数据旧档也走卡组校验兜底）。</summary>
        public static int CountUniqueGateBranches(CardData card)
        {
            if (card?.Effects == null) return 0;
            int n = 0;
            foreach (var fx in card.Effects)
            {
                if (fx == null) continue;
                n += CountUniqueGateBranches(fx.Steps);
                n += CountUniqueGateBranches(fx.AtomicEffects);
            }
            return n;
        }

        private static int CountUniqueGateBranches(List<EffectStepData> steps)
        {
            if (steps == null) return 0;
            int n = 0;
            foreach (var step in steps)
            {
                if (step == null) continue;
                n += CountUniqueGateBranch(step.atomic);
                n += CountUniqueGateBranches(step.thenSteps);
                n += CountUniqueGateBranches(step.elseSteps);
                if (step.choices == null) continue;
                foreach (var choice in step.choices)
                    n += CountUniqueGateBranches(choice?.steps);
            }
            return n;
        }

        private static int CountUniqueGateBranches(List<AtomicEffectEntry> atoms)
        {
            if (atoms == null) return 0;
            int n = 0;
            foreach (var atom in atoms) n += CountUniqueGateBranch(atom);
            return n;
        }

        private static int CountUniqueGateBranch(AtomicEffectEntry atom)
        {
            var b = atom?.branch;
            return b != null && (BranchSettleKind)b.settle == BranchSettleKind.Gate && IsUniqueGate(b.gateId) ? 1 : 0;
        }

        // ======================================== 专一门·卡组纯度（2026-11-30 定案；2026-12-13 改「可带、不纯则无效」） ========================================

        /// <summary>「专一」门的 gateId（2026-11-30 定案）：纯构筑纯度标识；**2026-12-13 用户定案改口径**：
        /// 卡组**可以带**不纯的牌（构筑界面只警告、联机提交放行），但纯度不达标的卡组**专一无效**——
        /// 对局内由 BranchConditionEvaluator "Devotion" case 读入局卡表跑 <see cref="AuditDevotion"/>，
        /// 不纯=门恒假、奖励不触发；纯=奖励无条件触发。纯度口径（<see cref="AuditDevotion"/> 单源）：
        /// ① 卡组只能由**一种卡**携带专一分支——两张不同卡即使奖励内容完全相同也不算同一种
        ///   （「一种卡带一种专一效果」）；同一种卡多册可共存；
        /// ② 卡组一旦含专一卡，任何卡不得再携带其他有限分支（含唯一门）/自由分支效果
        ///   （<see cref="HasNonDevotionBranch"/>）。
        /// 卡级仍留一条兜底（DeckCompositionValidator.CheckEffectLegality / CardComposerScreen 保存闸 /
        /// CardLoader 装载告警）：一张卡最多 1 个专一分支。「专一与其他分支混挂同一张卡」自 2026-12-13
        /// 起不再拦卡（这种卡所在的卡组恒不纯→专一无效，由卡组面警告说明）。
        /// 不进 DeckUniqueSlots 限量槽体系——专一不是「每卡组 1 张」的限制，<see cref="IsUniqueGate"/>
        /// 的结构化/后缀两分支均不会命中它。</summary>
        public const string DevotionGateId = "Devotion";

        /// <summary>专一门判定（结构化单源：gateId == <see cref="DevotionGateId"/>——表行名不承担判定，改名不破校验）。</summary>
        public static bool IsDevotionGate(string gateId)
            => gateId == DevotionGateId;

        /// <summary>单卡专一扫描结果（<see cref="ScanDevotion"/> 一次遍历产出两面）。</summary>
        public sealed class DevotionScan
        {
            /// <summary>专一分支出现次数（**不去重**，同 CountUniqueGateBranches 口径）——一张卡最多 1 个。</summary>
            public int DevotionBranches;
            /// <summary>是否携带专一以外的分支载荷：非幽灵 branch（settle 1/2/3——有限门/产出条件/事件引擎，
            /// 唯一门在内）、旧 kind==1 条件步（then/else 奖励）、引擎主干原子（元素充盈/团结/附加诅咒/附加祝福
            /// ——填入槽即自由分支；诅咒/祝福奖励走 str 旧通道可无 branch 载荷，按表行位兜住）。</summary>
            public bool OtherBranch;
        }

        /// <summary>单卡专一扫描（遍历形状同 CountUniqueGateBranches：Steps 含 thenSteps/elseSteps/choices
        /// 嵌套 + AtomicEffects）。消费方：CountDevotionGateBranches / HasNonDevotionBranch / AuditDevotion。</summary>
        public static DevotionScan ScanDevotion(CardData card)
        {
            var s = new DevotionScan();
            if (card?.Effects == null) return s;
            foreach (var fx in card.Effects)
            {
                if (fx == null) continue;
                ScanDevotionSteps(fx.Steps, s);
                ScanDevotionAtoms(fx.AtomicEffects, s);
            }
            return s;
        }

        private static void ScanDevotionSteps(List<EffectStepData> steps, DevotionScan s)
        {
            if (steps == null) return;
            foreach (var step in steps)
            {
                if (step == null) continue;
                // 旧步骤形态条件门（then/else 奖励）——DeckCompositionValidator.CheckEffectLegality 同口径
                if (step.kind == 1 && ((step.thenSteps?.Count ?? 0) > 0 || (step.elseSteps?.Count ?? 0) > 0))
                    s.OtherBranch = true;
                ScanDevotionAtom(step.atomic, s);
                ScanDevotionAtoms(step.thenSteps, s);
                ScanDevotionAtoms(step.elseSteps, s);
                if (step.choices == null) continue;
                foreach (var choice in step.choices)
                    ScanDevotionSteps(choice?.steps, s);
            }
        }

        private static void ScanDevotionAtoms(List<AtomicEffectEntry> atoms, DevotionScan s)
        {
            if (atoms == null) return;
            foreach (var atom in atoms) ScanDevotionAtom(atom, s);
        }

        private static void ScanDevotionAtom(AtomicEffectEntry atom, DevotionScan s)
        {
            if (atom == null) return;
            var b = atom.branch;
            if (b != null && !BranchEntryRules.IsPhantom(b))
            {
                if ((BranchSettleKind)b.settle == BranchSettleKind.Gate && IsDevotionGate(b.gateId))
                    s.DevotionBranches++;
                else
                    s.OtherBranch = true; // 有限门（含唯一）/产出条件/事件引擎——专一以外的一切分支形态
            }
            if (HasMountBit(Attribute.AtomicEffectTable.GetByHashId(atom.refId), MountKind.EngineTrunk))
                s.OtherBranch = true; // 引擎主干原子=自由分支（2026-10-07 定案「填入槽即自由分支」）
        }

        /// <summary>卡内「专一」门分支出现次数（不去重；镜像 CountUniqueGateBranches）：一张卡最多 1 个。</summary>
        public static int CountDevotionGateBranches(CardData card) => ScanDevotion(card).DevotionBranches;

        /// <summary>卡是否携带专一以外的分支载荷（有限门/产出条件/事件引擎/旧条件步/引擎主干原子）。</summary>
        public static bool HasNonDevotionBranch(CardData card) => ScanDevotion(card).OtherBranch;

        /// <summary>卡组专一纯度审计结果（Problems=人读的「专一为什么无效」，空=纯→专一有效）。
        /// 2026-12-13 起只作警告/对局判定依据，不再是构筑与联机提交的硬约束。</summary>
        public sealed class DevotionAudit
        {
            /// <summary>卡组是否含专一分支（false 时卡组不受专一约束，Problems 恒空）。</summary>
            public bool HasDevotion;
            public List<string> Problems = new List<string>();
            public bool Ok => Problems.Count == 0;
        }

        /// <summary>卡组专一纯度审计（单源；消费方：BranchConditionEvaluator 专一门判定（对局内）、
        /// DeckCompositionValidator.Check（构筑警告）、DeckBuilderScreen 添加口警告提示、
        /// NetMatchHandshake.ValidateDeckSubmit（放行、只记日志））：无专一 → 恒过；有专一 →
        /// ① 卡组只能有**一种卡**携带专一分支（两张不同卡即使奖励内容相同也报，2026-11-30 追加；
        ///    同一种卡多册可共存）；② 任何卡不得携带其他分支载荷（点名首例）。
        /// 不纯的后果（2026-12-13 用户定案）=该卡组的专一门恒假（专一无效），不是禁止携带。
        /// 调用方负责去重/解析卡实例（断链卡此处跳过，由各自的缺卡检查另报）。</summary>
        public static DevotionAudit AuditDevotion(IEnumerable<CardData> cards)
        {
            var audit = new DevotionAudit();
            if (cards == null) return audit;
            string firstCardKey = null, firstName = null, offender = null;
            foreach (var card in cards)
            {
                if (card == null) continue;
                var name = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName;
                var scan = ScanDevotion(card);
                if (scan.DevotionBranches > 0)
                {
                    audit.HasDevotion = true;
                    var cardKey = string.IsNullOrEmpty(card.ID) ? name : card.ID;
                    if (firstCardKey == null)
                    {
                        firstCardKey = cardKey;
                        firstName = name;
                    }
                    else if (cardKey != firstCardKey && audit.Problems.Count == 0)
                        audit.Problems.Add($"专一无效：专一只允许一种卡携带（已有「{firstName}」，不能同时带「{name}」）");
                }
                if (scan.OtherBranch && offender == null) offender = name;
            }
            if (audit.HasDevotion && offender != null)
                audit.Problems.Add($"专一无效：带专一的卡组不允许携带其他有限分支/自由分支效果（如 {offender}）");
            return audit;
        }

        // ======================================== 可挂范围判定（MountKinds=唯一权威，合成器/装载共用） ========================================

        /// <summary>表行挂载位判定小工具（全判定统一走 ParseCsv——空串=空集=未声明）。</summary>
        public static bool HasMountBit(Attribute.AtomicEffectConfig row, MountKind bit)
            => MountKindExtensions.ParseCsv(row?.MountKinds ?? "").Contains(bit);

        /// <summary>表行 TargetFilter 是否含指定 token。</summary>
        public static bool HasFilterToken(Attribute.AtomicEffectConfig row, string token)
        {
            var filter = row?.TargetFilter ?? "";
            if (string.IsNullOrEmpty(filter)) return false;
            foreach (var t in filter.Split(','))
                if (t.Trim() == token) return true;
            return false;
        }

        /// <summary>生物侧可赋予行：表行 TargetFilter 含 "NoRole"（仅生物）——
        /// 消费方：关键词面板资格（KeywordCatalog，另叠加关键词位门槛）。
        /// （2026-10-05 自 MountKinds 位5 迁移；2026-10-07 回响改普通效果后 Spell token 退役，
        /// 奇迹侧可赋予行判定 IsSpellGrantRow 随之删除。）</summary>
        public static bool IsCreatureGrantRow(Attribute.AtomicEffectConfig row)
            => HasFilterToken(row, "NoRole");

        /// <summary>行级「可否作连接光环条目」统一判定（2026-10-07 深夜终版：光环库/装载拦截/保存校验共用）：
        /// 位 7 不可作为连接光环（消耗型黑名单）一票否决 → 位 1 指示物硬拒（永不可无例外——防误标；
        /// 坚韧 2026-10-08 指示物化即经此位退出光环族）→ 位 0 关键词默认可 → 其余看位 3 可以作为连接光环
        ///（一般效果行光环化源——属性增加/减少）。原位 7「仅可」已删（IsAuraOnlyRow 随之退役）。</summary>
        public static bool CanMountAsAura(Attribute.AtomicEffectConfig row)
        {
            if (row == null) return false;
            if (HasMountBit(row, MountKind.NoLinkAura)) return false;
            if (HasMountBit(row, MountKind.Counter)) return false;
            if (HasMountBit(row, MountKind.ParallelOnly)) return false; // 2026-12-02：免疫原子不入光环
            if (HasMountBit(row, MountKind.Keyword)) return true;
            return HasMountBit(row, MountKind.LinkAura);
        }

        /// <summary>主干槽可落资格（2026-10-07 位 0「入效果栏」删除后派生，合成器 LibPayload 与装载校验共用）：
        /// 非规则光环即可（原位 7「仅可」已删）。引擎行经 EngineTrunk
        /// 位进主干槽（填槽即自由分支）；指示物行以授予形态落槽。
        /// **关键词行不进效果主干（2026-12-03 定案）**：关键词只能由卡面本体（effectIds 直引 Grant）
        /// 或连接光环 keyword 条目提供——效果层（主动/自动/倒计时/奖励/代价）一律不得赋予。
        /// 2026-10-23 有限分支入表：门槛行（位 8）不得作主干——表行只承载门槛身份/挂载/预算，
        /// 防门槛行漏进原子库与卡组合。
        /// **2026-11-29 不可组合位（NoCompose）：显式禁组合**——攻击/守卫/设置攻血费/宣判/展示/
        /// 牺牲/蛰伏/额外回合/跳过回合等；替代此前「无 Domain 即排除」的懒判据
        /// （无域不再等于不可组合，抽牌/弃牌/移动/检索/成长/宣言/召唤衍生物等照常组合）。</summary>
        public static bool CanBeTrunkRow(Attribute.AtomicEffectConfig row)
            => row != null && !HasMountBit(row, MountKind.RuleAura)
               && !HasMountBit(row, MountKind.SituationGate)
               && !HasMountBit(row, MountKind.NoCompose)
               && !HasMountBit(row, MountKind.Keyword);

        /// <summary>奖励上下文受限行（2026-11-29）：奖励解析没有响应栈/目标域上下文——
        /// 发动无效/效果无效（需 context.RespondedEntry）与无域「筛选展示」（须有指向手牌的
        /// 域声明，无域则筛选空转）作奖励会静默空转；奖励原子与奖励效果引用资格排除（主效果/卡直接引用照旧）。
        /// 有域后的筛选展示行不排除（域可解析手牌）。</summary>
        public static bool IsRewardContextLimitedRow(Attribute.AtomicEffectConfig row)
            => row != null && (row.EnumName == nameof(AtomicEffectType.NegateActivation)
                || row.EnumName == nameof(AtomicEffectType.NegateEffect)
                || (row.EnumName == nameof(AtomicEffectType.RevealByDimension)
                    // 2.5a：无域判定=行轴判空（行级 kinds 视图退役）
                    && (TargetAxisRules.TryParseDomain(row.Domain, out var revAxis)
                        ? EffectDomainResolver.IsEmpty(revAxis) : true)));

        /// <summary>槽内 Then 奖励资格（2026-10-07 位 3「分支奖励」删除后派生）：
        /// 派生主干资格 ∩ 非引擎行（引擎行=条件载体零域，不作奖励）。
        /// 预算/可逆转/颜色过滤在调用点照旧（**2026-11-29 起不再查错边**——奖励=减费执行效果）。
        /// 2026-10-23 有限分支入表：门槛行随主干排除一并出局（位 8）。
        /// 2026-10-24 动态费用位：临摹/变形赋予挂位 9 排除出奖励——补差随局内动态情况，
        /// 奖励入价锚定在构筑期无法覆盖；主干照旧。
        /// 2026-11-29 不可组合位：NoCompose 行随主干资格一并排除（攻击/守卫/牺牲/蛰伏/额外回合等）。
        /// 召唤衍生物 2026-11-29 定案：作为**普通无域原子**——可组合/可引用/可奖励，只是无目标参数
        /// 因而不可作代价（不作为 NoCompose，不在此排除）。
        /// 同日补 <see cref="IsRewardContextLimitedRow"/>：无效化/无域筛选展示作奖励无上下文=空转。</summary>
        public static bool CanBeRewardRow(Attribute.AtomicEffectConfig row)
            => CanBeTrunkRow(row) && !HasMountBit(row, MountKind.EngineTrunk)
               && !HasMountBit(row, MountKind.DynamicCost)
               && !HasMountBit(row, MountKind.ParallelOnly) // 2026-12-02：免疫原子只作并列槽 2，不作奖励
               && !IsRewardContextLimitedRow(row);

        /// <summary>直接引用专属行（2026-11-20 定案）：位 9 动态费用行=补差随局内动态情况、
        /// 构筑期无法锚价——组合排除不依赖系统位，效果合成器库整库隐藏（IsLockedKeywordRow 读本谓词）。
        /// 现行仅模拟/变形（2026-11-08 曾挂「系统」位整库隐藏，2026-11-20 摘除改挂本位）；
        /// 其余不可组合行走位 10（NoCompose）——两者分工：本位=资格保留、仅库隐藏；位 10=资格排除。
        /// 资格/装载/执行照旧：CanBeTrunkRow 保留（数据可挂），卡直接引用与卡组合界面绑定引用卡不变。</summary>
        public static bool IsDirectReferenceOnlyRow(Attribute.AtomicEffectConfig row)
            => HasMountBit(row, MountKind.DynamicCost);

        // ========================================（充能识别族已删） ========================================
        // IsChargeAtom/IsChargeRow/IsChargeEffect/HasChargeEffect 整族随 2026-11-05 改版删除；
        // 2026-11-15 充能整链删除——充能不再是卡上原子效果，也不再是系统动作。

        /// <summary>关键词 Grant 判定（2026-12-03 定案，取代 2026-10-02 的「自指关键词型」判据）：
        /// GrantKeywordHandlerFactory.Specs 登记的 Grant 行 = 关键词原子。
        /// 效果层一律禁挂（主动/自动/倒计时/奖励/代价）；唯一合法口=卡面本体 effectIds 直引
        /// 与连接光环 keyword 条目。消费方：装载校验（CardEffectConverter / CardLoader）与
        /// EffectEligibility——同源防两套口径。</summary>
        public static bool IsKeywordGrant(AtomicEffectType t)
            => Attribute.Handlers.GrantKeywordHandlerFactory.TryGetKeywordId(t, out _);

        /// <summary>按表行判关键词 Grant（工厂映射；未登记/缺行=false）。</summary>
        public static bool IsKeywordGrantRow(Attribute.AtomicEffectConfig row)
        {
            if (row == null || string.IsNullOrEmpty(row.EnumName)) return false;
            return Enum.TryParse<AtomicEffectType>(row.EnumName, out var type) && IsKeywordGrant(type);
        }

        /// <summary>关键词 id 是否可作连接光环条目（2026-09-23 定案·数据驱动；2026-10-07 晚默认翻转）：
        /// 经关键词定义 → Grant 原子表行 → CanMountAsAura——关键词**默认可**，
        /// 黑名单表标位 7（现值：守护/再生/绝缘体——与光环 live-query 持续语义冲突）——名单在表不在代码。
    /// 指示物化关键词（圣盾/潜行 2026-10-08、法术护盾 10-09；复生 2026-12-26 已整链删除）已退出关键词目录，恒 false；
        /// 无实体（11-02）2026-12-03 更名巨构+新无实体双双关键词化回关键词目录（可挂性随表行 MountKinds）。</summary>
        public static bool IsAuraMountableKeyword(string keywordId)
        {
            if (string.IsNullOrEmpty(keywordId)) return false;
            var def = CardLoader.LoadKeywords().TryGetValue(keywordId, out var d) ? d : null;
            if (def == null || string.IsNullOrEmpty(def.atomicEffect)) return false;
            return CanMountAsAura(Attribute.AtomicEffectTable.GetByEnumName(def.atomicEffect));
        }

        /// <summary>光环关键词下拉数据源（UI 用）：全部可作光环条目的 Grant 行（CanMountAsAura——
        /// 关键词默认可−消耗型拉黑）。desc=条目效果说明（2026-10-05：光环库行不再用
        /// 统一"live-query"术语文案——逐条给真实效果，{target} 模板代词按光环语义换写为「连接的单位」）。</summary>
        public static List<(string id, string label, string desc)> AuraKeywordChoices()
        {
            var list = new List<(string, string, string)>();
            foreach (var kv in CardLoader.LoadKeywords())
            {
                var def = kv.Value;
                if (def == null || string.IsNullOrEmpty(def.id)) continue;
                // 2026-12-26：「重型装甲」=建筑固定关键词（无 Grant 原子，atomicEffect=null）——不是可挂光环条目，跳过
                // （旧无此条 → GetByEnumName(null) 抛 ArgumentNullException，TestComposerModel 卡死）。
                if (string.IsNullOrEmpty(def.atomicEffect)) continue;
                var row = Attribute.AtomicEffectTable.GetByEnumName(def.atomicEffect);
                if (!CanMountAsAura(row)) continue;
                string desc = (def.description ?? "")
                    .Replace("{target}", "连接的单位").Replace("{value}", "×N");
                list.Add((def.id, string.IsNullOrEmpty(def.nameZh) ? def.id : def.nameZh, desc));
            }
            return list;
        }

        /// <summary>条件的显示文本（含【奖励x】——x=目录项 Budget：产出条件族=代码常量，
        /// 局面门族=表 Budget 列；2026-10-23 入表起与 BuildGatePremium 同源（都从表派生））。</summary>
        public static string GateLabel(GateSpec gate)
            => $"{gate.DisplayName}【奖励{gate.Budget}】";

        /// <summary>门预算（Then 原子推导费上限）：目录项 Budget 直通（灰）——
        /// 局面门族=表 Budget 列（SituationGates 同源），产出条件族=代码常量 2。</summary>
        public static int GateBudget(GateSpec gate)
            => gate.Budget;
    }
}
