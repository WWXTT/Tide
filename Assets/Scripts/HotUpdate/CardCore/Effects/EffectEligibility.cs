using System.Collections.Generic;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 效果适用卡型单源（2026-10-29 P9 定案；**2026-11-14 档位制**；**2026-12-03 大改**）：
    /// 输入效果定义（激活方式 + 触发时机 + 原子构成），输出可挂载的卡型集合与逐卡型拒绝原因。
    /// 2026-12-26 关键词系统改版：
    /// · **生物不可挂光环效果**（连接光环与范围光环都拒；旧 12-13「光环可放生物和建筑上」作废）。
    /// · 生物可挂**一回合多次**自动效果（每次自动触发耗体，见 StackEngine）；自动效果至多 1 个、主动至多 1 个。
    /// · 建筑只挂自动/光环（两者合计固定 1 个，二选一）；奇迹仍禁一切光环、只挂主动。
    /// · 奇迹专属能力=可挂**速度 &gt;0 的主动效果**；生物主动速度必须为 0，**建筑禁主动**。
    /// · 生物主动仍体力；奇迹主动按施放速度门。
    /// · 关键词（表行 Keyword 挂位 ∪ Grant* 域恰 {Self}）：生物✓ 建筑✓ 奇迹✗；
    /// · 一回合一次（PerTurn）/稀有（Rare）/一回合多次（Multi）：生物✓ 建筑✓；
    ///   奇迹仅「登场」通过（施放即结算的一次性形态）。
    /// · 攻/守/体力/恢复体力四个生物动作族（IsTapAnchoredTiming）：**只有生物可挂**（建筑不耗体）。
    /// · 被攻击（OnAttacked）：双宿主（生物/建筑都可挂）。
    /// · 引擎载荷：生物/建筑都可挂；生物按自动效果体力、建筑按耐久支付。
    /// · 光环效果引用（effectRef）：授予资格单源=非主动∧生物臂可挂∧非可选∧无代价∧非引擎主干
    ///   ∧非范围光环原子∧非一回合多次（受益者不耗体，次数无法限流）。
    /// · 附加诅咒/祝福载荷：载荷资格单源=主动∧极性匹配引擎行∧非引擎主干。
    /// 消费方：效果合成器顶栏「适用」实时推导、卡组合候选过滤（不静默隐藏——计数行+原因+跳转）、
    /// 装载期 ValidateCreatureShape / ValidateEnchantShape（CardLoader 兜底，防直改 JSON/旧档）。
    /// 注意：本类只判「能不能挂」，不管槽位容量与保存闸——既有形状闸（FillSelectedSlot）与
    /// 宿主钉值（SyncActivationVisibility）仍在调用侧前置。
    /// </summary>
    public static class EffectEligibility
    {
        /// <summary>三卡型全表（显示序=合成器顶栏）。</summary>
        public static readonly IReadOnlyList<Cardtype> AllHosts =
            new[] { Cardtype.Creature, Cardtype.Enchantment, Cardtype.Spell };

        /// <summary>可挂载卡型集合（P9 契约口；auraShape=连接光环形态标记——EffectDefinition
        /// 不携带箭头/条目，由调用侧按图形态传入）。</summary>
        public static IReadOnlyList<Cardtype> AllowedHosts(EffectDefinition def, bool auraShape = false,
            bool rangeAuraShape = false)
            => AllHosts.Where(h => RejectReason(h, def, auraShape, rangeAuraShape) == null).ToList();

        /// <summary>
        /// 可否被连接光环 effectRef 条目引用（2026-11-05 效果光环定案·资格谓词单源——
        /// 组合器光环效果库筛选 / 装载校验闸 / 触发引擎授予缓存三处共用）：
        /// 非主动 ∧ 生物臂可挂（受益者=生物）∧ 非可选触发（Voluntary 需玩家选择窗口）∧
        /// 无代价行（授予=免费自动效果，2026-11-05 拍板）∧ 非引擎主干（引擎效果不入触发管线，
        /// 合成条目会成孤儿栈项）∧ 非范围光环原子（2026-12-03：范围光环=载体自带的驻场全局唯一语义，
        /// 不能经连接光环转授）∧ 非一回合多次（2026-12-03：受益者不因光环授予体力，次数无法限流）。
        /// 返回 null=可引用，否则拒绝原因（UI 筛选提示/装载告警共用文案）。
        /// </summary>
        public static string AuraGrantRejectReason(CardEffectData data)
        {
            if (data == null) return "空效果";
            var timing = (TriggerTiming)data.TriggerTiming;
            if (timing < 0 || timing > TriggerTiming.OnCardCastSettled) return "时机值非法";
            var def = CardEffectConverter.ConvertOne(data, data.Id ?? "");
            if (def.IsActivatedEffect) return "主动效果不可被光环授予（只授予自动触发式）";
            if (HasRuleAuraAtom(def))
                return "范围光环不可被连接光环转授（范围光环=载体自带的驻场全局唯一语义）";
            if (IsMultiPerTurnTiming(timing))
                return "一回合多次效果不可被连接光环授予（受益者不耗体，次数无法限流）";
            // 2026-11-10 用户定案：连接光环可赋予**所有自动触发效果**（含 OnPlay 登场档）。
            if (TriggerTimingDefaults.GetEventType(timing) == null)
                return "该时机没有真实事件锚，不可被光环授予（只授予自动触发效果）";
            var creatureArm = RejectReason(Cardtype.Creature, def);
            if (creatureArm != null) return creatureArm; // 范围光环原子/主动档等
            if (def.ActivationType == EffectActivationType.Voluntary) return "可选触发不可被光环授予（授予=自动效果）";
            if (data.Costs != null && data.Costs.Count > 0) return "带代价行的效果不可被光环授予（免费自动效果）";
            if (CardEffectConverter.EngineKindOfDefinition(def) != BranchEngineKind.None)
                return "引擎主干不入触发管线";
            // 连接光环只授予极性 +1 效果（2026-11-07 定案）：箭头只能指向己方战场（中间信息条隔断，
            // 指不到对手战场）——减益/中性效果挂上去只会打自己人，直接拒绝。
            bool sawAtom = false;
            foreach (var a in AtomsDeepOf(def))
            {
                if (a == null) continue;
                sawAtom = true;
                if (a.Polarity < 0.5f)
                    return "连接光环只授予极性 +1 效果（箭头只能指向己方战场，减益/中性不可）";
            }
            if (!sawAtom) return "空效果（无原子）";
            return null;
        }

        /// <summary>
        /// 可否作附加诅咒/附加祝福的载荷效果（2026-11-06 载荷效果化定案·资格谓词单源——
        /// 组合器载荷效果选择器 / 装载校验闸 / 装载期 ValidateAtomParams 三处共用）：
        /// **主动效果**（Activate_*——抽到时按声明结算，不依赖场上触发语境）∧ **极性匹配引擎行**
        ///（附加祝福=给自己 → 极性 +1 效果；附加诅咒=给对手 → 极性 −1 效果——全部原子须同极性，
        /// 中性/混合极性效果不可作载荷）∧ 非引擎主干（引擎主干不经载荷管线，挂上=静默空转）。
        /// 返回 null=可作载荷，否则拒绝原因（UI 筛选提示/装载告警共用文案）。
        /// 输入契约：**完整卡内效果**（Steps/AtomicEffects 任一形态携带原子）——效果库条目须先经
        /// `EffectsLibrary.Resolve`（还原 Steps）再入；`EffectGraphData.header` 只带头部字段不含原子，
        /// 直接喂入会极性判定恒空（合成器选择器曾踩）。
        /// </summary>
        public static string CursePayloadRejectReason(CardEffectData data, float enginePolarity)
        {
            if (data == null) return "空效果";
            var timing = (TriggerTiming)data.TriggerTiming;
            if (timing < 0 || timing > TriggerTiming.OnCardCastSettled) return "时机值非法";
            var def = CardEffectConverter.ConvertOne(data, data.Id ?? "");
            if (def == null) return "空效果";
            if (!def.IsActivatedEffect) return "非主动效果不可作附加诅咒/祝福载荷（只挂主动效果）";
            if (CardEffectConverter.EngineKindOfDefinition(def) != BranchEngineKind.None)
                return "引擎主干不作载荷（引擎不经载荷管线，抽到时静默空转）";
            bool wantPositive = enginePolarity >= 0.5f;
            bool sawAtom = false;
            foreach (var a in AtomsDeepOf(def))
            {
                if (a == null) continue;
                sawAtom = true;
                bool positive = a.Polarity >= 0.5f, negative = a.Polarity <= -0.5f;
                if ((wantPositive && !positive) || (!wantPositive && !negative))
                    return wantPositive
                        ? "极性不匹配——附加祝福只挂极性 +1 的效果（全部原子须增益极性；中性/混合不可）"
                        : "极性不匹配——附加诅咒只挂极性 −1 的效果（全部原子须减益极性；中性/混合不可）";
            }
            if (!sawAtom) return "空效果（无原子）";
            return null;
        }

        /// <summary>
        /// 可否作自由分支/有限分支的 Then 奖励效果引用（2026-11-07 分支奖励效果化定案·资格谓词单源
        /// ——合成器奖励效果选择器 / 槽区保存闸 / 装载期 ValidateAtomParams 共用；**2026-11-10 R4
        /// 修订**：引擎奖励与一般分支奖励合并为同一谓词，不再按发动档分档）：
        /// 非引擎主干（引擎主干自持事件经济，作奖励=奖励永不发射）∧ 非光环形态（箭头/连接光环条目=
        /// 驻场持续语义，奖励是单次结算）∧ 无范围光环步（RuleAura 驻场全局唯一）∧ 非空原子
        /// ∧ **无代价行**（代价=费用抵扣不是奖励——全价≤3、同色逐行抵扣口径）∧ **无任何嵌套分支**
        ///（含遗留 kind=1 门步折算后的 Gate/Outcome 载荷——奖励=并列整效果单次结算，条件/引擎
        /// 嵌套请拆独立效果；深扫递归 Then）∧ **无不可组合原子**（2026-11-29 用户定案：资格改由
        /// MountKinds.NoCompose 显式位承担，不再以「有无 Domain」切割——抽牌/弃牌/移动/检索/成长/
        /// 宣言等无域效果照常可作奖励；攻击/守卫/牺牲/蛰伏/额外回合等标 NoCompose 行拒绝
        ///（召唤衍生物是普通无域原子：可组合/引用/奖励，无目标参数故不可作代价）；
        /// 无效化/无域筛选展示等需响应栈/目标域上下文的行拒绝——奖励解析无此上下文会空转）
        /// ∧ **并列形状（1~2 主干原子）**
        ///（与合成器并列槽同口径——奖励是扁平并列效果，不是长链编排）。
        /// 不限发动方式与极性——奖励发射口 LaunchReward 自理（固定三直发/自动三按外层效果头时机
        /// 评估），奖励目标由控制者结算期弹选（极性=目标侧语义，与诅咒/祝福载荷的极性闸不同源）。
        /// 输入契约同 <see cref="CursePayloadRejectReason"/>：完整卡内效果（EffectsLibrary.Resolve 还原）。
        /// 自引用（分支奖励引用宿主效果自身）由选择器排除+运行时深度闸兜底，不在本谓词判。
        /// </summary>
        public static string BranchRewardRejectReason(CardEffectData data)
        {
            if (data == null) return "空效果";
            var timing = (TriggerTiming)data.TriggerTiming;
            if (timing < 0 || timing > TriggerTiming.OnCardCastSettled) return "时机值非法";
            if (data.ArrowDirections != 0 || (data.LinkAuras != null && data.LinkAuras.Count > 0))
                return "光环形态效果不可作分支奖励（箭头/光环条目=驻场持续语义，奖励是单次结算）";
            if (data.Costs != null && data.Costs.Count > 0)
                return "带代价行的效果不可作分支奖励（代价=费用抵扣不是奖励——全价≤3、同色逐行抵扣）";
            var def = CardEffectConverter.ConvertOne(data, data.Id ?? "");
            if (def == null) return "空效果";
            if (CardEffectConverter.EngineKindOfDefinition(def) != BranchEngineKind.None)
                return "引擎主干不作分支奖励（引擎不经奖励管线，条件永不评估）";
            if (HasRuleAuraAtom(def)) return "范围光环步不可作分支奖励（驻场全局唯一语义）";
            int trunkCount = 0;
            foreach (var a in AtomsDeepOf(def))
            {
                if (a == null) continue;
                if (a.Branch != null)
                    return "分支嵌套效果不可作奖励（奖励=并列整效果单次结算——条件/引擎嵌套请拆独立效果）";
                var row = CardCore.Attribute.AtomicEffectTable.GetByType(a.Type);
                if (row != null && ComposerCatalog.HasMountBit(row, MountKind.NoCompose))
                    return "效果含不可组合原子（攻击/守卫/牺牲/蛰伏/召唤/额外回合等）——不可作奖励";
                if (row != null && ComposerCatalog.IsRewardContextLimitedRow(row))
                    return "效果含奖励上下文受限原子（无效化/无域筛选展示——奖励无响应栈/目标域）——不可作奖励";
                trunkCount++;
            }
            if (trunkCount == 0) return "空效果（无原子）";
            if (trunkCount > 2)
                return $"非并列形状不可作奖励（主干原子 {trunkCount} 个超两槽——奖励=1~2 原子的并列效果）";
            return null;
        }

        /// <summary>引擎奖励效果引用资格（2026-11-08 阶段4 曾按发动档分档——主动奖励引擎只收主动/
        /// 自动奖励引擎只收自动且带真实时机；**2026-11-10 R4 修订**：分档闸整删，引擎奖励与一般
        /// 分支奖励合并走 <see cref="BranchRewardRejectReason"/> 同一谓词——任意发动档的并列效果
        /// 均可作奖励，发射/评估时机由引擎自理（固定三直发；自动三按外层效果头时机评估——
        /// 否则主动效果作运势奖励时事件类型永不匹配）。engine 参数保留仅为调用方签名兼容。
        /// 载荷引擎（附加诅咒/祝福）载荷资格另走 CursePayloadRejectReason，不经本口。</summary>
        public static string EngineRewardRejectReason(CardEffectData data, BranchEngineKind engine)
            => BranchRewardRejectReason(data);

        /// <summary>逐卡型拒绝原因（null=可挂载）。多特征叠加时任一命中即拒。
        /// 2026-11-14 档位制：生物=一回合一次+稀有两档（CreatureCanTakeTiming 单源）；
        /// 攻/守/体力/恢复体力四个生物动作=只有生物可挂；引擎载荷生物/建筑都可挂。
        /// 2026-12-13：连接光环（auraShape）对生物放行——与范围光环（rangeAuraShape，含仪典礼与
        /// 属性降低条目）同归「光环可挂生物/建筑」；奇迹仍禁一切光环。rangeAuraShape 自此不参与
        /// 卡型判定（保留形参稳住调用方签名）。OnTurnStart 已随档位制开放（一回合一次，与
        /// OnStandbyPhase 并列，不再系统专用）。</summary>

    // ================= 2026-12-26：不可组合 → 独立奇迹规则（原三改无效原子特例已泛化） =================

    /// <summary>「效果无效」原子 refId（f1cf5ce6）。</summary>
    public const string NegateEffectAtomRef = "f1cf5ce6";
    /// <summary>「发动无效」原子 refId（c3d65a3d）。</summary>
    public const string NegateActivationAtomRef = "c3d65a3d";

    /// <summary>原子条目是否为表行标「不可组合」（MountKinds.NoCompose）：按 refId 查现行表。</summary>
    public static bool IsNoComposeAtomEntry(AtomicEffectEntry entry)
    {
        if (entry == null || string.IsNullOrEmpty(entry.refId)) return false;
        var row = Attribute.AtomicEffectTable.GetByHashId(entry.refId);
        return row != null && ComposerCatalog.HasMountBit(row, MountKind.NoCompose);
    }

    /// <summary>卡牌是否在奇迹中使用了「不可组合」原子（用于速度/槽位读取；合法性另见
    /// <see cref="UncombinableMiracleRejectReason"/>）。</summary>
    public static bool HasNoComposeMiracleAtom(CardData card)
    {
        if (card?.Effects == null || card.Supertype != Cardtype.Spell) return false;
        foreach (var fx in card.Effects)
            if (fx != null && CardLoader.EnumerateAtomEntries(fx).Any(IsNoComposeAtomEntry)) return true;
        return false;
    }

    /// <summary>2026-12-26 用户定案：「不可组合」原子（MountKinds.NoCompose）原本不出现在原子组合界面，
    /// 现在还意味着**制作奇迹时不能和别的效果并列——固定一个槽、2 速**（速度/槽位另由
    /// SpeedCalculator/CardCompositionCost/CostDerivation 按同一谓词读 2 / 1）。
    /// 本口校验奇迹独立形态：全卡仅 1 个效果槽、该槽仅承载这 1 个不可组合原子、无其他并列原子/
    /// 分支/步骤/代价。Steps 单步形态（现行 Dormancy/Sacrifice 卡）与扁平 AtomicEffects 单原子形态
    /// 同权放行。非奇迹仍沿用「发动无效/效果无效只能制成奇迹」的宿主限制（其他 NoCompose 行在
    /// 生物/建筑上仍可作能力）。返回 null=合规；否则人读错误串。</summary>
    public static string UncombinableMiracleRejectReason(CardData card)
    {
        if (card?.Effects == null) return null;
        bool hasNegate = card.Effects.Any(fx => fx != null
            && CardLoader.EnumerateAtomEntries(fx).Any(a => a != null
                && (a.refId == NegateEffectAtomRef || a.refId == NegateActivationAtomRef)));
        if (card.Supertype != Cardtype.Spell)
        {
            return hasNegate
                ? "「效果无效」/「发动无效」只能制成奇迹（不能作为生物/建筑的能力）"
                : null;
        }

        if (!HasNoComposeMiracleAtom(card)) return null;
        if (card.Effects.Count != 1)
            return "不可组合原子只能单独制成奇迹（固定一个槽：全卡仅 1 个效果）";
        var fx = card.Effects[0];
        if (fx == null) return "不可组合原子只能单独制成奇迹（效果为空）";
        if (fx.Costs != null && fx.Costs.Count > 0)
            return "不可组合原子制成的奇迹不得挂代价（固定一个槽的独立奇迹）";

        bool stepForm = fx.Steps != null && fx.Steps.Count > 0;
        if (stepForm)
        {
            if (fx.Steps.Count != 1)
                return "不可组合原子只能单独制成奇迹（固定一个槽：不得挂多步/其他效果）";
            var step = fx.Steps[0];
            if (step == null || step.kind != 0 || step.atomic == null
                || step.atomic.branch != null
                || (step.choices != null && step.choices.Count > 0)
                || (step.thenSteps != null && step.thenSteps.Count > 0)
                || (step.elseSteps != null && step.elseSteps.Count > 0)
                || !string.IsNullOrEmpty(step.conditionId))
                return "不可组合原子只能单独制成奇迹（固定一个槽：不得挂分支/其他步骤）";
        }
        else
        {
            if (fx.AtomicEffects == null || fx.AtomicEffects.Count != 1
                || fx.AtomicEffects[0] == null || fx.AtomicEffects[0].branch != null)
                return "不可组合原子只能单独制成奇迹（全卡仅此一个原子，不得并列其他原子/分支）";
        }

        var entries = CardLoader.EnumerateAtomEntries(fx).ToList();
        if (entries.Count != 1 || !IsNoComposeAtomEntry(entries[0]))
            return "不可组合原子只能单独制成奇迹（全卡仅此一个原子，不得并列其他效果）";
        return null;
    }

        public static string RejectReason(Cardtype host, EffectDefinition def, bool auraShape = false,
            bool rangeAuraShape = false)
        {
            if (def == null) return null;
        // 2026-12-26 三改（连锁修订·核对建议 4）：无效原子只能制成奇迹——不得作为生物/建筑的能力。
        if (host != Cardtype.Spell && def.Effects != null
            && def.Effects.Any(a => a != null && (a.Type == AtomicEffectType.NegateEffect || a.Type == AtomicEffectType.NegateActivation)))
            return "「效果无效」/「发动无效」只能制成奇迹（不能作为生物/建筑的能力）";
            // 关键词赋予通道（2026-12-03 定案）：效果层一律禁挂关键词 Grant——关键词只能由
            // 卡面本体（effectIds 直引）或连接光环 keyword 条目提供；主动/自动/倒计时同权拒绝。
            if (HasKeywordAtom(def)) return "效果层不得赋予关键词（2026-12-03 定案——只允许卡面本体/连接光环）";
            if (host == Cardtype.Spell)
            {
                if (auraShape) return "光环（连接/范围）专属生物/建筑载体（奇迹只挂主动效果）";
                if (HasRuleAuraAtom(def)) return "范围光环专属生物/建筑载体（奇迹不驻场）";
                if (def.IsTriggeredEffect)
                    return def.TriggerTiming == TriggerTiming.OnPlay
                        ? null // 登场=施放即结算的一次性——奇迹的合法形态
                        : "奇迹一次性施放，只能挂「登场」时机（死亡/回合/反复触发在奇迹上无从发生）";
                return null; // 主动=抉择槽形态；速度 >0 为奇迹专属能力
            }
            if (host == Cardtype.Enchantment)
            {
                // 2026-12-03 用户确认：建筑仍禁主动——只挂自动/范围光环/连接光环。
                if (def.IsActivatedEffect)
                    return "建筑禁主动效果（只挂自动/光环）——主动效果专属生物/奇迹";
                if (def.IsTriggeredEffect && IsTapAnchoredTiming(def.TriggerTiming))
                    return "攻/守/耗体/恢复体力族（4 值）为生物动作时机——建筑不耗体、不宣言攻击，无从触发"
                           + "（2026-11-14 档位制；被攻击 OnAttacked 仍为双宿主）";
                return null; // 一回合一次/稀有/一回合多次=都放行（多次=耐久即次数池）
            }
            // 生物（及其他无耐久宿主）：一回合多次可挂——每次自动触发耗体，体力即天然限频
            //（见 StackEngine.ProcessTriggeredEffects）；主动效果速度必须为 0。
            // 2026-12-26 关键词系统改版：生物不可添加光环效果（连接/范围都拒；旧 12-13 开放口径作废）。
            if (auraShape || rangeAuraShape || HasRuleAuraAtom(def))
                return "生物不可挂光环效果（连接/范围光环均不再开放）";
            if (def.IsActivatedEffect && def.BaseSpeed > 0)
                return "速度大于 0 的主动效果为奇迹专属（生物主动效果只能速度 0）";
            return null;
        }

        /// <summary>2026-12-26：数据侧是否为光环形态效果——连接光环（箭头/条目）或范围光环
        /// （含规则光环原子步）。供卡面保存闸/装载校验统一判定「生物不可挂光环」。</summary>
        public static bool IsAuraShape(CardEffectData data)
        {
            if (data == null) return false;
            if (data.ArrowDirections != 0) return true;
            if (data.LinkAuras != null && data.LinkAuras.Count > 0) return true;
            var def = CardEffectConverter.ConvertOne(data, data.Id ?? "");
            return def != null && HasRuleAuraAtom(def);
        }

        /// <summary>生物可挂时机判定（2026-12-03 起全部触发时机开放——一回合多次由「触发即耗体」
        /// 限频，不再以建筑专属为由拒绝）。保留方法名供 RejectReason/装载校验/验证器单源调用；
        /// 主动档（Activate_*）不经本口。</summary>
        public static bool CreatureCanTakeTiming(TriggerTiming t) => true;

        /// <summary>生物专属自动效果族（攻/守/体力——攻击宣言/阻拦宣言/体力/恢复体力 4 值；2026-11-14
        /// 档位制下归「一回合一次」档，系数 1，OnAttacked 为双宿主不计入本族）：
        /// 体力状态即天然限频锚，只有生物可挂（建筑不耗体、奇迹不驻场，无从触发）。</summary>
        public static bool IsTapAnchoredTiming(TriggerTiming t)
            => t == TriggerTiming.OnAttack
               || t == TriggerTiming.OnBlockDeclare || t == TriggerTiming.OnTap || t == TriggerTiming.OnUntap;

        /// <summary>双宿主时机（生物与建筑都可挂，一回合一次档）：现仅 OnAttacked（被攻击：
        /// 建筑受击有真实事件锚）。档位由 TimingWeights.TierOf=PerTurn 决定，系数 1。</summary>
        public static bool IsDualHostTiming(TriggerTiming t)
            => t == TriggerTiming.OnAttacked;

        /// <summary>宿主×时机可见性粗筛（合成器时机下拉；与 RejectReason 同口径）：
        /// 生物=全触发时机（2026-12-03 起一回合多次开放，触发即耗体限频）；建筑=非生物动作族
        /// （一回合一次/稀有/一回合多次全开）；奇迹=仅登场（施放即结算的一次性形态）。
        /// 效果库模式（无宿主）不调用本口、全开。</summary>
        public static bool HostCanTakeTiming(Cardtype host, TriggerTiming t)
        {
            if (host == Cardtype.Spell) return t == TriggerTiming.OnPlay;
            if (host == Cardtype.Creature) return CreatureCanTakeTiming(t);
            if (host == Cardtype.Enchantment) return !IsTapAnchoredTiming(t);
            return true;
        }

        /// <summary>一回合多次档判定（2026-12-03：生物/建筑都可挂；生物每次触发耗体、建筑扣耐久）。
        /// 消费方：连接光环授予资格（受益者不耗体，仍拒 Multi）。</summary>
        public static bool IsMultiPerTurnTiming(TriggerTiming t)
            => TimingWeights.TierOf(t) == TimingTier.Multi;

        /// <summary>是否携带引擎载荷（settle=Engine——扁平 Effects 与节点化 Steps 双扫）：
        /// 效果头时机=奖励发射窗，不代表主干发射次数。2026-12-03 起生物/建筑都可挂：
        /// 生物按自动效果体力、建筑按耐久支付。</summary>
        public static bool HasEnginePayload(EffectDefinition def)
            => CostDerivationService.HasEnginePayload(def);

        /// <summary>是否携带关键词原子（表行 Keyword 挂位 ∪ 工厂登记的关键词 Grant——与
        /// KeywordCatalog/装载校验同口径；Effects 主序列、Steps 节点与槽级 Branch.Then 深扫）。
        /// 2026-12-03 起效果层一律拒绝（关键词只允许卡面本体/连接光环）。</summary>
        public static bool HasKeywordAtom(EffectDefinition def)
        {
            foreach (var a in AtomsDeepOf(def))
            {
                var row = CardCore.Attribute.AtomicEffectTable.GetByType(a.Type);
                if (ComposerCatalog.HasMountBit(row, MountKind.Keyword)) return true;
                if (ComposerCatalog.IsKeywordGrant(a.Type)) return true;
            }
            return false;
        }

        /// <summary>是否携带规则光环投放原子（表行 RuleAura 挂位）。</summary>
        public static bool HasRuleAuraAtom(EffectDefinition def)
        {
            foreach (var a in AtomsOf(def))
                if (ComposerCatalog.HasMountBit(
                        CardCore.Attribute.AtomicEffectTable.GetByType(a.Type), MountKind.RuleAura))
                    return true;
            return false;
        }

        private static IEnumerable<AtomicEffectInstance> AtomsOf(EffectDefinition def)
        {
            if (def == null) yield break;
            if (def.Steps != null)
                foreach (var s in def.Steps)
                    if (s?.Atomic != null) yield return s.Atomic;
            if (def.Effects != null)
                foreach (var a in def.Effects)
                    if (a != null) yield return a;
        }

        /// <summary>深枚举原子（主序列 ∪ 槽级 Branch.Then 奖励递归）——载荷极性判定用：
        /// 主动效果的 Then 奖励（如引擎/门分支）也是效果内容的一部分，极性口径须整体一致。
        /// AtomsOf 维持浅扫（关键词/规则光环挂位判定不进奖励——既有口径不动）。</summary>
        private static IEnumerable<AtomicEffectInstance> AtomsDeepOf(EffectDefinition def)
        {
            if (def == null) yield break;
            foreach (var a in AtomsOf(def))
            {
                if (a == null) continue;
                yield return a;
                if (a.Branch?.Then == null) continue;
                var stack = new Stack<AtomicEffectInstance>(a.Branch.Then);
                while (stack.Count > 0)
                {
                    var r = stack.Pop();
                    if (r == null) continue;
                    yield return r;
                    if (r.Branch?.Then != null)
                        foreach (var rr in r.Branch.Then) stack.Push(rr);
                }
            }
        }
    }
}
