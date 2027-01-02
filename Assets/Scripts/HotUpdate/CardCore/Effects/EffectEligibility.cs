using System.Collections.Generic;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 效果适用卡型单源（2026-10-29 P9 定案；**2026-11-14 档位制**；**2026-12-03 大改**）：
    /// 输入效果定义（激活方式 + 触发时机 + 原子构成），输出可挂载的卡型集合与逐卡型拒绝原因。
    /// 生物最多一个自动效果。无攻防权限时另有一个主动槽，不允许光环。
    /// 建筑固定一个自动或光环槽。奇迹一至三个主动槽。形状校验由构筑、读卡和联机共享。
    /// · 奇迹与生物主动效果的印刷基速均为 0。奇迹整卡速度取决于槽数或独立奇迹规则。
    /// · 只有生物可印刷关键词，效果不能直接授予关键词。
    /// · 生物/建筑均可挂一回合一次、稀有及一回合多次触发，奇迹不挂触发效果。
    /// · 攻/守/体力/恢复体力四个生物动作族（IsTapAnchoredTiming）：**只有生物可挂**（建筑不耗体）。
    /// · 被攻击（OnAttacked）：双宿主（生物/建筑都可挂）。
    /// · 引擎载荷：生物/建筑都可挂；生物按自动效果体力、建筑按耐久支付。
    /// · 光环效果引用（effectRef）：授予资格单源=非主动∧生物臂可挂∧非可选∧无代价∧非引擎主干
    ///   ∧非全局光环原子∧非一回合多次（授予的自动效果由受益生物支付体力）。
    /// · 附加诅咒/祝福载荷：载荷资格单源=主动∧极性匹配引擎行∧非引擎主干。
    /// 消费方：效果合成器顶栏「适用」实时推导、卡组合候选过滤（不静默隐藏——计数行+原因+跳转）、
    /// 装载期 CardShapeErrors（CardLoader 兜底，防直改 JSON/旧档）。
    /// 卡型校验不代替制卡界面的生物槽位上限与保存流程。
    /// </summary>
    public static class EffectEligibility
    {
        /// <summary>三卡型全表（显示序=合成器顶栏）。</summary>
        public static readonly IReadOnlyList<Cardtype> AllHosts =
            new[] { Cardtype.Creature, Cardtype.Enchantment, Cardtype.Spell };

        /// <summary>可挂载卡型集合（P9 契约口；auraShape=局部光环形态标记——EffectDefinition
        /// 不携带光环条目，由调用侧按图形态传入）。</summary>
        public static IReadOnlyList<Cardtype> AllowedHosts(EffectDefinition def, bool auraShape = false,
            bool rangeAuraShape = false)
            => AllHosts.Where(h => RejectReason(h, def, auraShape, rangeAuraShape) == null).ToList();

        /// <summary>
        /// 可否被局部光环 effectRef 条目引用（2026-11-05 效果光环定案·资格谓词单源——
        /// 组合器光环效果库筛选 / 装载校验闸 / 触发引擎授予缓存三处共用）：
        /// 非主动 ∧ 生物臂可挂（受益者=生物）∧ 非可选触发（Voluntary 需玩家选择窗口）∧
        /// 无代价行（授予=免费自动效果，2026-11-05 拍板）∧ 非引擎主干（引擎效果不入触发管线，
        /// 合成条目会成孤儿栈项）∧ 非全局光环原子（2026-12-03：全局光环=载体自带的驻场全局唯一语义，
        /// 不能经局部光环转授）∧ 非一回合多次（2026-12-03：受益者不因光环授予体力，次数无法限流）。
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
                return "全局光环不可被局部光环转授（全局光环=载体自带的驻场全局唯一语义）";
            if (IsMultiPerTurnTiming(timing))
                return "一回合多次效果不可被局部光环授予（授予的自动效果由受益生物支付体力）";
            // 2026-11-10 用户定案：局部光环可赋予**所有自动触发效果**（含 OnPlay 登场档）。
            if (TriggerTimingDefaults.GetEventType(timing) == null)
                return "该时机没有真实事件锚，不可被光环授予（只授予自动触发效果）";
            var creatureArm = RejectReason(Cardtype.Creature, def);
            if (creatureArm != null) return creatureArm; // 全局光环原子/主动档等
            if (def.ActivationType == EffectActivationType.Voluntary) return "可选触发不可被光环授予（授予=自动效果）";
            if (data.Costs != null && data.Costs.Count > 0) return "带代价行的效果不可被光环授予（免费自动效果）";
            if (CardEffectConverter.EngineKindOfDefinition(def) != BranchEngineKind.None)
                return "引擎主干不入触发管线";
            // 局部光环只授予极性 +1 效果（2026-11-07 定案）：只授予己方相邻生物（中间信息条隔断，
            // 指不到对手战场）——减益/中性效果挂上去只会打自己人，直接拒绝。
            bool sawAtom = false;
            foreach (var a in AtomsDeepOf(def))
            {
                if (a == null) continue;
                sawAtom = true;
                if (a.Polarity < 0.5f)
                    return "局部光环只授予极性 +1 效果（只授予己方相邻生物，减益/中性不可）";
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
        /// 非引擎主干（引擎主干自持事件经济，作奖励=奖励永不发射）∧ 非光环形态（局部光环条目=
        /// 驻场持续语义，奖励是单次结算）∧ 无全局光环步（RuleAura 驻场全局唯一）∧ 非空原子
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
            if ((data.LinkAuras != null && data.LinkAuras.Count > 0))
                return "光环不可用作分支奖励";
            if (data.Costs != null && data.Costs.Count > 0)
                return "带代价行的效果不可作分支奖励（代价=费用抵扣不是奖励——全价≤3、同色逐行抵扣）";
            var def = CardEffectConverter.ConvertOne(data, data.Id ?? "");
            if (def == null) return "空效果";
            if (CardEffectConverter.EngineKindOfDefinition(def) != BranchEngineKind.None)
                return "引擎主干不作分支奖励（引擎不经奖励管线，条件永不评估）";
            if (HasRuleAuraAtom(def)) return "全局光环步不可作分支奖励（驻场全局唯一语义）";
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

    // ================= 2026-12-26：不可组合 → 独立奇迹规则（原三改无效原子特例已泛化） =================

    /// <summary>「效果无效」原子 refId（f1cf5ce6）。</summary>
    public const string NegateEffectAtomRef = "f1cf5ce6";
    /// <summary>「发动无效」原子 refId（c3d65a3d）。</summary>
    public const string NegateActivationAtomRef = "c3d65a3d";

        /// <summary>直构卡也须遵守奇迹印刷基速为零。算速器的上限保护不能替代声明校验。</summary>
        internal static bool HasInvalidSpellSpeed(Card card)
        {
            var data = (card as CardWrapper)?.GetData();
            return data?.Supertype == Cardtype.Spell && data.Effects?.Any(f => f != null && f.BaseSpeed != 0) == true;
        }

        /// <summary>制卡保存、装载诊断、组牌及联机共用的卡型规则。生物效果数只在制卡面板限制。
        /// 装载保留可修复的旧卡，正式构筑和提交须无错误。旧建筑允许单独的卡面光环。</summary>
        public static List<string> CardShapeErrors(CardData card)
        {
            var errors = new List<string>();
            if (card == null) return errors;
            string name = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName;
            void Reject(string message) => errors.Add($"{name}：{message}");
            foreach (var issue in card.ImportErrors) Reject(issue);
            var independent = UncombinableMiracleRejectReason(card);
            if (independent != null) Reject(independent);
            int count = card.Effects?.Count ?? 0;
            bool cardAura = card.LinkAuras?.Count > 0;
            bool aura = cardAura || card.Effects?.Any(e => e != null && IsAuraShape(e)) == true;
            if (card.Supertype != Cardtype.Creature && card.Keywords?.Count > 0)
                Reject("印刷关键词仅限生物");
            switch (card.Supertype)
            {
                case Cardtype.Creature:
                    if (card.Power < 0 || card.Life < 1 || card.Stamina < 1) Reject("生物攻击力至少为 0，生命和体力至少为 1");
                    if (aura) Reject("生物不可挂光环效果");
                    if (card.AttackAbility != (card.AttackStyle != AttackStyle.None)
                        || !System.Enum.IsDefined(typeof(AttackStyle), card.AttackStyle)) Reject("攻击权限须选择重击、穿刺、横扫、远程之一");
                    if (card.GuardAbility != (card.DefenseStyle != DefenseStyle.None)
                        || !System.Enum.IsDefined(typeof(DefenseStyle), card.DefenseStyle)) Reject("防御权限须选择招架或反击");
                    int activeCount = card.Effects?.Count(f => f != null && (HostCanTakeTiming(Cardtype.Spell, (TriggerTiming)f.TriggerTiming)
                        || (TriggerTiming)f.TriggerTiming == TriggerTiming.Activate_Response)) ?? 0;
                    if (activeCount > 0 && card.CombatAbility) Reject("具备攻守权限的生物不可安装主动效果");
                    if (activeCount > 1 || count - activeCount > 1) Reject("生物最多安装一个主动和一个自动效果");
                    var budget = Attribute.KeywordThreshold.BudgetError(card);
                    if (budget != null) Reject(budget);
                    break;
                case Cardtype.Enchantment:
                    if (count != 1 && !(count == 0 && cardAura))
                        Reject($"建筑须有 1 个自动或光环效果（现 {count} 个）");
                    if (card.Durability < 1) Reject("建筑至少需要 1 点耐久");
                    if (cardAura && count == 1 && !IsAuraShape(card.Effects[0])) Reject("建筑不可同时安装自动效果和光环");
                    if (card.LinkAuras?.Count > 1) Reject("建筑只能选择一项光环");
                    if (card.LinkAuras?.Any(a => a == null || a.scope < 0 || a.scope > 3) == true) Reject("光环范围无效");
                    break;
                case Cardtype.Spell:
                    if (aura) Reject("奇迹不可挂光环效果");
                    if (count < 1 || count > 3) Reject($"奇迹须挂 1~3 个主动效果（现 {count} 个）");
                    break;
            }
            if (card.Effects == null) return errors;
            foreach (var fx in card.Effects)
            {
                if (fx == null) { Reject("存在空效果"); continue; }
                var timing = (TriggerTiming)fx.TriggerTiming;
                bool active = HostCanTakeTiming(Cardtype.Spell, timing);
                // 旧档主动标记不能在运行时把一个自动槽改成第二个主动槽。
                if (fx.ActivationType == (int)EffectActivationType.Voluntary && !active && timing != TriggerTiming.Activate_Response)
                    Reject($"效果「{fx.DisplayName ?? fx.Id}」发动方式与时机冲突");
                foreach (var entry in CardLoader.EnumerateAtomEntries(fx))
                    if (!string.IsNullOrEmpty(entry?.refId) && Attribute.AtomicEffectTable.GetByHashId(entry.refId) == null)
                        Reject($"找不到效果原子「{entry.refId}」");
                if (CardLoader.EnumerateAtomEntries(fx).Any(a => a != null && !string.IsNullOrEmpty(a.refId)
                    && ComposerCatalog.HasMountBit(Attribute.AtomicEffectTable.GetByHashId(a.refId), MountKind.Keyword)))
                    Reject("效果不可直接赋予关键词");
                bool manual = active || timing == TriggerTiming.Activate_Response;
                string label = fx.DisplayName ?? fx.Id;
                if (card.Supertype == Cardtype.Spell)
                {
                    if (!active) Reject($"奇迹效果「{label}」须为主动效果");
                    if (fx.BaseSpeed != 0) Reject($"奇迹效果「{label}」基础速度必须为 0");
                    if (fx.Steps?.Any(step => step?.choices?.Count > 1) == true)
                        Reject($"奇迹效果「{label}」不可内嵌抉择分支");
                }
                else if (card.Supertype == Cardtype.Enchantment)
                {
                    if (manual) Reject($"建筑效果「{label}」不可为主动效果");
                    else if (IsTapAnchoredTiming(timing)) Reject($"建筑效果「{label}」不可用生物行动时机");
                }
                else if (card.Supertype == Cardtype.Creature && manual && fx.BaseSpeed != 0)
                    Reject($"生物主动效果「{label}」基础速度必须为 0");
            }
            return errors;
        }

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

        /// <summary>候选效果的卡型限制，与整卡校验一致。只检查效果的印刷基速，奇迹整卡另行算速。</summary>
        public static string RejectReason(Cardtype host, EffectDefinition def, bool auraShape = false,
            bool rangeAuraShape = false)
        {
            if (def == null) return null;
            if (host != Cardtype.Spell && AtomsDeepOf(def).Any(a =>
                a.Type == AtomicEffectType.NegateEffect || a.Type == AtomicEffectType.NegateActivation))
                return "「效果无效」和「发动无效」只能制成奇迹";
            if (HasKeywordAtom(def)) return "效果不可直接赋予关键词";
            if (host != Cardtype.Enchantment && (auraShape || rangeAuraShape || HasRuleAuraAtom(def)))
                return "只有建筑可以挂光环效果";
            if (host == Cardtype.Spell)
            {
                if (!HostCanTakeTiming(host, def.TriggerTiming)) return "奇迹只能挂主动效果";
                return def.BaseSpeed == 0 ? null : "奇迹效果的基础速度必须为 0";
            }
            if (host == Cardtype.Enchantment)
            {
                // 2026-12-03 用户确认：建筑仍禁主动——只挂自动/全局光环/局部光环。
                if (def.IsActivatedEffect)
                    return "建筑禁主动效果（只挂自动/光环）——主动效果专属生物/奇迹";
                if (def.IsTriggeredEffect && IsTapAnchoredTiming(def.TriggerTiming))
                    return "建筑不能使用攻击、守卫、耗体或恢复体力时机";
                return null;
            }
            if (def.IsActivatedEffect && def.BaseSpeed != 0)
                return "生物主动效果的基础速度必须为 0";
            return null;
        }

        /// <summary>2026-12-26：数据侧是否为光环形态效果——局部光环（光环条目）或全局光环
        /// （含规则光环原子步）。供卡面保存闸/装载校验统一判定「生物不可挂光环」。</summary>
        public static bool IsAuraShape(CardEffectData data)
        {
            if (data == null) return false;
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
        /// （一回合一次/稀有/一回合多次全开）；奇迹=主动或即时主动。
        /// 效果库模式（无宿主）不调用本口、全开。</summary>
        public static bool HostCanTakeTiming(Cardtype host, TriggerTiming t)
        {
            if (host == Cardtype.Spell) return t == TriggerTiming.Activate_Active || t == TriggerTiming.Activate_Instant;
            if (host == Cardtype.Creature) return CreatureCanTakeTiming(t);
            if (host == Cardtype.Enchantment)
                return !IsTapAnchoredTiming(t) && t != TriggerTiming.Activate_Active
                       && t != TriggerTiming.Activate_Instant && t != TriggerTiming.Activate_Response;
            return true;
        }

        /// <summary>一回合多次档判定（2026-12-03：生物/建筑都可挂；生物每次触发耗体、建筑扣耐久）。
        /// 消费方：局部光环授予资格（受益者不耗体，仍拒 Multi）。</summary>
        public static bool IsMultiPerTurnTiming(TriggerTiming t)
            => TimingWeights.TierOf(t) == TimingTier.Multi;

        /// <summary>是否携带引擎载荷（settle=Engine——扁平 Effects 与节点化 Steps 双扫）：
        /// 效果头时机=奖励发射窗，不代表主干发射次数。2026-12-03 起生物/建筑都可挂：
        /// 生物按自动效果体力、建筑按耐久支付。</summary>
        public static bool HasEnginePayload(EffectDefinition def)
            => CostDerivationService.HasEnginePayload(def);

        /// <summary>是否携带关键词原子（表行 Keyword 挂位 ∪ 工厂登记的关键词 Grant——与
        /// KeywordCatalog/装载校验同口径；Effects 主序列、Steps 节点与槽级 Branch.Then 深扫）。
        /// 2026-12-03 起效果层一律拒绝（关键词只允许卡面本体/局部光环）。</summary>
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
