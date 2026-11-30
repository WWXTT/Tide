using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 原子效果受体域解析结果（2026-11-30 目标域单侧解析单一化）：
    /// <see cref="EffectDomainResolver.Resolve"/> 的唯一产出——运行时轴与区级 kinds 视图的
    /// 单一来源。行为/显示消费口（converter、AtomText、组合器 des/域下拉、校验器）一律取本
    /// 结果，不再各自维护「实例 domain → 行 Domain → kinds → 极性」的优先级实现。
    /// </summary>
    public sealed class ResolvedEffectDomain
    {
        /// <summary>最终受体轴（已按极性单侧不变量折叠；null=无域声明/非法/FilterConflicts）。</summary>
        public TargetAxis Axis;

        /// <summary>区级 kinds 视图——**取钉域前轴派生**（2026-11-30 阻断项 2 单一口径）：区级/
        /// 分组视图保持多 selector 并集粒度（spec 分组 SameTargetGroup 分组键、SideLock/隐藏区/
        /// handler 区级路由消费），不被全取钉域收窄成单域；候选唯一来源是钉域后的 Axis。
        /// Axis=null → 空集；纯 [0] Self 覆盖轴 → [0]。</summary>
        public List<int> Kinds;

        /// <summary>是否有可用受体轴（Axis != null）。</summary>
        public bool HasDomain => Axis != null;

        /// <summary>显式 kinds 收窄后仍会产出双方域、被极性单侧不变量折叠（校验器/日志用——true 即
        /// 数据待归一）。kinds=null 条目的折叠是 2026-11-06 极性定侧的标准口径（行域「双方」=双极性
        /// 并集声明），**不计**修复——违规信号只指向「显式 kinds 组合出双方」的实例。</summary>
        public bool RepairedBoth;

        /// <summary>折叠说明（例如 "p=+1 + kinds[9,10] → 己方"）；未折叠时 null。</summary>
        public string RepairNote;

        /// <summary>count=0 多 selector 已钉到第一个可全取域（全取单域化 2026-11-29 同口径）。</summary>
        public bool AllTargetPinned;
    }

    /// <summary>
    /// 目标域单侧解析唯一实现（2026-11-30 用户定案，计划 .ztmp/zcode_域解析统一_执行计划.md）：
    /// ■ 不变量：Polarity != 0 的效果，最终受体轴必须单侧——p&gt;0 → 己方侧、p&lt;0 → 对方侧，
    ///   最终 Axis 不得残留任何 Both selector；显式 kinds 只能收窄到单侧（允许与极性相反的单侧，
    ///   例如代价/紊乱），**不得用 [9,10] 这类双侧集恢复双方**；Polarity == 0 允许双方（占卜/展示）。
    ///   （洗回缺省作用侧=己方即由 p=+1 自然落得，禁止任何 refId/枚举特判。）
    /// ■ 豁免（不纳入不变量）：场地光环/连接光环行不产目标轴（方向由 RuleAuraScope 承载）；
    ///   RefDomain 参照轴独立（参照行 receptor 轴忽略 entry.kinds 收窄，但极性折叠照常）；
    ///   代价 payload 锁侧走 CostDerivationService.PayloadCostDomain（wantEnemy 口径，单侧原样）。
    /// ■ 解析顺序（唯一顺序，写死在 Resolve 内）：①基底域（entry.domain 合法则用 → row.Domain）
    ///   → ②实例收窄（entry.kinds 非空 → NarrowByKinds；**kinds 含 0=单侧 Self 覆盖**——纯 [0]
    ///   → 轴=自己、混合 → 自己 selector+其余收窄；参照行豁免）→ ③极性折叠（p != 0 无条件
    ///   NarrowByPolarity——不再因 entry.kinds 非空跳过；Self selector 不受折叠）→ ⑤派生 kinds
    ///   （KindsOfAxis(**钉域前**轴)——区级/分组视图不吃钉域收窄，阻断项 2 单一口径）→
    ///   ④全取单域（count=0 且轴多 selector → FirstAllTargetDomain 钉域，仅改 Axis）→ ⑥防御断言
    ///   （p != 0 且轴仍含 Both → TideLog.Error 并强制剔除）。
    /// ■ 带极性判定阈值统一为 p != 0（无 ±0.5 死区——表数据恒 -1/0/1，行为不变，语义单点）。
    /// </summary>
    public static class EffectDomainResolver
    {
        /// <summary>RepairedBoth 点名日志去重键（行 × 数量档 × 极性——装载/预览链路高频调用防刷屏）。</summary>
        private static readonly HashSet<string> RepairedBothWarned = new HashSet<string>();

        /// <summary>引用型原子受体域解析（converter 单一入口）：
        /// declaredCount=-2 时取 atom.count（-2=未声明回落效果级，不触发全取钉域）；
        /// polarityOverride 供显示层以显式极性重解（null=行极性）。</summary>
        public static ResolvedEffectDomain Resolve(
            AtomicEffectConfig row, AtomicEffectEntry atom,
            int declaredCount = -2, float? polarityOverride = null)
        {
            var result = new ResolvedEffectDomain();

            // 豁免①：场地光环/连接光环行不产目标轴（2026-11-06 定案——行 Domain 仅声明/展示，
            // 方向由 RuleAuraScope 承载；kinds 恒空保持「空 Domain=无目标」运行时行为）
            bool auraRow = row != null && Enum.TryParse<AtomicEffectType>(row.EnumName ?? "", out var auraType)
                                        && RuleAuraComponents.IsAuraLike(auraType);
            if (row == null || auraRow)
            {
                result.Kinds = new List<int>();
                return result;
            }

            // 带极性判定（单一口径）：阈值 0，无死区。p 已归一为 -1/0/+1（表数据恒三值）。
            float effPol = polarityOverride ?? Math.Clamp(row.Polarity, -1f, 1f);
            float p = effPol < 0f ? -1f : effPol > 0f ? 1f : 0f;

            // ① 基底域：entry.domain（合法新语法=实例级覆盖）→ row.Domain；两者都非法/空 → 无域。
            //（旧词表 token 天然解析失败 → 无域，告警可见——与原 converter 口径一致）
            string domainDecl = null;
            if (TargetAxisRules.TryParseDomain(atom?.domain, out _)) domainDecl = atom.domain;
            else if (TargetAxisRules.TryParseDomain(row.Domain, out _)) domainDecl = row.Domain;
            else if (!string.IsNullOrEmpty(row.Domain))
                TideLog.Warn($"[EffectDomainResolver] 行 {row.EnumName}（{row.HashId}）Domain='{row.Domain}'"
                             + " 非合法新语法（旧词表残留？）——无轴，该原子无候选");

            // 豁免②：参照行（RefDomain 非空）受体轴忽略 entry.kinds（§2.4——kinds 不承载受体域语义）；
            // 其 RefDomain 参照轴由 converter 独立产轴，不经本口。
            bool refRow = !string.IsNullOrEmpty(row.RefDomain);

            TargetAxis axis = null;
            if (domainDecl != null)
            {
                TargetAxisRules.TryParseDomain(domainDecl, out var parsed); // 已验证必成功
                // FilterConflicts（契约规则 5）：类别性 filter token 与新语法 Domain 双写冲突——不产轴
                if (TargetAxisRules.FilterConflicts(row.TargetFilter))
                {
                    TideLog.Warn($"[EffectDomainResolver] 原子 {row.EnumName}（行 {atom?.refId}）新语法 Domain='{domainDecl}'"
                                 + $" 与 TargetFilter='{row.TargetFilter}' 含类别性 token 冲突（契约规则 5）"
                                 + "——不产轴（表数据错误，B1 后应无）");
                }
                else
                {
                    parsed.Filter = row.TargetFilter ?? "";
                    axis = parsed;
                }
            }

            if (axis != null)
            {
                // ② 实例收窄（2026-11-30 1.1 定义——kinds 里的 0=自己 是**单侧覆盖**，不是双方域）：
                // 纯 [0] → 最终轴=自己（实例声明替换行域）；混合 [0,...] → 自己 selector + 其余
                // 单侧收窄；极性折叠不作用于 Self selector（NarrowByPolarity 原样保留）；RepairedBoth
                // 不对 Self 报警（自己轴不含 Both）。其余显式 kinds 收窄后仍留双侧 selector（如
                // [9,10] 双侧集）=「组合出双方域」，由下方极性折叠强制收单侧。
                var kindsInput = refRow ? null : atom?.kinds;
                bool kindsNarrowed = kindsInput != null && kindsInput.Count > 0;
                bool selfOverride = kindsNarrowed && kindsInput.Contains((int)TargetKind.Self);
                if (selfOverride && kindsInput.All(k => k == (int)TargetKind.Self))
                {
                    // 纯 [0]：轴=自己（Categories=Card 与解析文法的无类别段 Self 形态同形）
                    var selfAxis = new TargetAxis { Filter = row.TargetFilter ?? "" };
                    selfAxis.Selectors.Add(new TargetSelector { Region = TargetRegion.Self, Categories = TargetCategory.Card });
                    axis = selfAxis;
                }
                else
                {
                    if (kindsNarrowed)
                        axis = TargetAxisRules.NarrowByKinds(axis, kindsInput); // 0 由 NarrowByKinds 分流跳过
                    if (selfOverride && !axis.Selectors.Any(s => s != null && s.Region == TargetRegion.Self))
                        axis.Selectors.Insert(0, new TargetSelector { Region = TargetRegion.Self, Categories = TargetCategory.Card });
                }

                // ③ 极性折叠（不变量核心）：p != 0 无条件折叠——显式 kinds 只能收窄，不得恢复双方；
                // 单侧/自己 selector 原样保留（允许与极性相反的单侧，如代价/紊乱）。
                if (p != 0f)
                {
                    bool hadBoth = HasBothSelector(axis);
                    axis = TargetAxisRules.NarrowByPolarity(axis, p);
                    bool stillBoth = HasBothSelector(axis);
                    // 违规信号（2026-11-30 M1 收口）：**实例级声明**（显式 kinds 或 entry.domain）把
                    // 带极性原子组合出双方域才记 RepairedBoth——kinds=null 无实例声明的折叠是
                    // 2026-11-06 极性定侧的标准口径（行域「双方」=双极性并集声明），不记修复。
                    bool instanceDeclared = kindsNarrowed
                        || (!string.IsNullOrEmpty(atom?.domain) && TargetAxisRules.TryParseDomain(atom.domain, out _));
                    if (instanceDeclared && hadBoth)
                    {
                        result.RepairedBoth = true;
                        result.RepairNote = $"p={Signed(p)} + {DeclLabel(refRow, atom)} → {(p > 0f ? "己方" : "对方")}";
                    }
                    // ⑥ 防御断言：折叠后仍残留 Both（NarrowByPolarity 恒折叠干净——本分支不可达，
                    // 可达即解析器映射缺口）→ 报错并强制剔除双方 selector，不让违规轴进运行时。
                    if (stillBoth)
                    {
                        TideLog.Error($"[EffectDomainResolver] 原子 {row.EnumName}（行 {atom?.refId}）p={Signed(p)}"
                                      + $" 折叠后轴仍含双方 selector '{axis.Zh}'——强制剔除（解析器映射缺口，请报告）");
                        axis = CollapseBothSelectors(axis);
                    }
                }
            }

            // ⑤ 派生 kinds（2026-11-30 阻断项 2 单一口径）：取**钉域前**轴派生——Kinds=区级/分组
            // 视图（spec 分组 SameTargetGroup 的分组键粒度=多 selector 并集，不被全取钉域收窄成
            // 单域，否则全取原子与同 kinds 指名原子串成同一 spec）；Axis=钉域后候选唯一来源。
            // 二者分工固定：kinds 吃钉域前视图、候选只认 Axis——勿再让 kinds 消费钉域后轴。
            TargetAxis prePinAxis = axis;

            // ④ 全取单域（2026-11-29 定案）：count=0 且轴多 selector → 钉到第一个可全取域——
            // 全取只吃该域，不把多个 selector 并成「全部」；无可全取域不动（count 闸由调用方收 1）。
            int effCount = declaredCount != -2 ? declaredCount : (atom?.count ?? -2);
            if (effCount == 0 && axis != null && axis.Selectors.Count > 1)
            {
                var singleDomain = TargetAxisRules.FirstAllTargetDomain(axis);
                if (singleDomain != null)
                {
                    axis = singleDomain;
                    result.AllTargetPinned = true;
                }
            }

            result.Axis = axis;
            result.Kinds = KindsOfAxis(prePinAxis);

            // RepairedBoth 点名（2026-11-30 极性单侧不变量）：数据归一在执行计划阶段 3——装载暂不拦截，
            // 一次 Error 让存量违规可见（按 行×数量档×极性 去重）。
            if (result.RepairedBoth)
            {
                var key = $"{row.HashId}|{KindsLabel(refRow, atom?.kinds)}|{effCount}|{p}";
                if (RepairedBothWarned.Add(key))
                    TideLog.Error($"[EffectDomainResolver] 带极性(p={Signed(p)})的原子组合出双方域，已折叠："
                                  + $"行 {row.EnumName}（{row.HashId}）域[{domainDecl}]"
                                  + $" kinds[{(atom?.kinds == null ? "null" : string.Join(",", atom.kinds))}]"
                                  + $" → {axis.Zh}（kinds [{string.Join(",", result.Kinds)}]）——{result.RepairNote}"
                                  + "（极性单侧不变量 2026-11-30：数据待归一，装载不拦截）");
            }
            return result;
        }

        /// <summary>行级选项轴（组合器「作用范围」显示源，阶段 2 接线）：行域整轴按极性折叠后的单轴。
        /// costContext=true 时按代价语境取受益方反面（p&gt;0 → 对方 / p&lt;0 → 己方，与
        /// CostDerivationService.PayloadCostDomain wantEnemy 同口径）。光环行/非法域 → null（下拉隐藏）。</summary>
        public static TargetAxis ResolveRowForOptions(AtomicEffectConfig row, float polarity, bool costContext = false)
        {
            if (row == null) return null;
            if (Enum.TryParse<AtomicEffectType>(row.EnumName ?? "", out var auraType)
                && RuleAuraComponents.IsAuraLike(auraType)) return null; // 光环行不产域选项（UI 定案）
            if (!TargetAxisRules.TryParseDomain(row.Domain, out var axis)) return null;
            // 代价语境取反（锁定受益方反面）；效果语境照旧行极性。阈值 0 与主解析同口径。
            float p = costContext
                ? (polarity > 0f ? -1f : polarity < 0f ? 1f : 0f)
                : (polarity < 0f ? -1f : polarity > 0f ? 1f : 0f);
            return p != 0f ? TargetAxisRules.NarrowByPolarity(axis, p) : axis;
        }

        /// <summary>行域逐 selector 出选项（组合器 dd-domain 专用，阶段 2 接线）：同一极性折叠逻辑，
        /// 返回每个单 selector 的最终轴；UI 只负责格式化/去重/场地过滤，不再自己调 NarrowByPolarity。
        /// 光环行/非法域 → 空表。</summary>
        public static List<TargetAxis> ResolveRowOptions(AtomicEffectConfig row, float polarity)
        {
            var options = new List<TargetAxis>();
            if (row == null) return options;
            if (Enum.TryParse<AtomicEffectType>(row.EnumName ?? "", out var auraType)
                && RuleAuraComponents.IsAuraLike(auraType)) return options; // 光环行不产域选项
            if (!TargetAxisRules.TryParseDomain(row.Domain, out var axis)) return options;
            float p = polarity < 0f ? -1f : polarity > 0f ? 1f : 0f;
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                var single = new TargetAxis();
                single.Selectors.Add(s);
                options.Add(p != 0f ? TargetAxisRules.NarrowByPolarity(single, p) : single);
            }
            return options;
        }

        /// <summary>轴 → 区级 kinds 视图（2026-11-30 单一化：映射本体自 AtomicEffectConfig.KindListOf
        /// **逐字迁移**，语义不变——自己→{0}；战场 selector→对应侧单位 kind（1/2，类别含结界派生无生命
        /// 位 3/4）；区域 selector→Zone+Side 匹配的区域 kind（5..16）；角色 selector→对应侧单位 kind
        /// （角色经单位 kind 承载侧别）；场地 selector→3/4（场地特殊化——不走 ZoneOf，场地 Zone=None）。
        /// 类别细分（生物/结界/法术/卡）不进 kinds——候选走 TargetAxis。null 轴 → 空集。</summary>
        public static List<int> KindsOfAxis(TargetAxis axis)
        {
            if (axis == null) return new List<int>();
            var kinds = new List<int>();
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                if (s.Region == TargetRegion.Self)
                {
                    if (!kinds.Contains(0)) kinds.Add(0);
                    continue;
                }
                // 角色 selector → 对应侧有生命单位 kind（1/2；Both→1,2）——角色经单位 kind 承载
                // 侧别（Player 滤器语义）。原 KindListOf 对 Zone=None 的角色 selector 落空漏映射
                //（文档承诺口径未实现——行级视图时代无消费者故未爆）；2026-11-30 轴派生 kinds
                // 成为唯一源后补齐：「对方角色」指名原子等纯角色轴必须有非空区级视图。
                if (TargetRegionRules.IsCharacter(s.Region))
                {
                    var cSide = TargetRegionRules.SideOf(s.Region);
                    if (cSide == RegionSide.Own || cSide == RegionSide.Both)
                        if (!kinds.Contains(1)) kinds.Add(1);
                    if (cSide == RegionSide.Opposing || cSide == RegionSide.Both)
                        if (!kinds.Contains(2)) kinds.Add(2);
                    continue;
                }
                // 场地 selector（场地特殊化 2026-11-18）：派生区级 kinds 3/4（己方/对方无生命单位
                // ——场地的区级视图；与 CostPayability/SideLock/EffectExecutionEngine 预检等
                // kinds 消费口同视角），Both 取 3,4。不走 ZoneOf 映射（场地 Zone=None）。
                if (TargetRegionRules.IsFieldRegion(s.Region))
                {
                    var fSide = TargetRegionRules.SideOf(s.Region);
                    if (fSide == RegionSide.Own || fSide == RegionSide.Both)
                        if (!kinds.Contains(3)) kinds.Add(3);
                    if (fSide == RegionSide.Opposing || fSide == RegionSide.Both)
                        if (!kinds.Contains(4)) kinds.Add(4);
                    continue;
                }
                var zone = TargetRegionRules.ZoneOf(s.Region);
                var side = TargetRegionRules.SideOf(s.Region);
                // 类别细分（2026-11-05 B2 修正）：战场 selector 的类别含结界才派生无生命位 3/4，
                // 否则只派生有生命位 1/2——沉睡/牺牲等生物域行派生保持旧口径 {1,2}。
                // 注：单位 kind 1-4 是跨区实体类（TargetKindRules.ZoneOf 返回 None）——战场位在此手写。
                if (zone == Zone.Battlefield)
                {
                    if (side == RegionSide.Own || side == RegionSide.Both)
                    {
                        if (!kinds.Contains(1)) kinds.Add(1);
                        if (WantNonLivingFor(s) && !kinds.Contains(3)) kinds.Add(3);
                    }
                    if (side == RegionSide.Opposing || side == RegionSide.Both)
                    {
                        if (!kinds.Contains(2)) kinds.Add(2);
                        if (WantNonLivingFor(s) && !kinds.Contains(4)) kinds.Add(4);
                    }
                    continue;
                }
                for (int k = 5; k <= 16; k++)
                {
                    var (kZone, kOwn) = TargetKindRules.ZoneOf(k);
                    if (kZone != zone) continue;
                    bool sideMatch = side == RegionSide.Both
                        || (side == RegionSide.Own && kOwn)
                        || (side == RegionSide.Opposing && !kOwn);
                    if (sideMatch && !kinds.Contains(k)) kinds.Add(k);
                }
            }
            kinds.Sort();
            return kinds;
        }

        /// <summary>战场 selector 是否含结界类别（派生无生命位 3/4 的条件）——自 AtomicEffectConfig
        /// wantNonLivingFor 迁移（映射本体已收口 KindsOfAxis）。</summary>
        private static bool WantNonLivingFor(TargetSelector s)
            => (s.Categories & TargetCategory.Enchantment) != 0;

        /// <summary>轴是否残留双侧（Both）selector——极性单侧不变量的判定原语（校验器亦用）。</summary>
        public static bool HasBothSelector(TargetAxis axis)
            => axis != null && axis.Selectors.Any(s => s != null
                                                   && TargetRegionRules.SideOf(s.Region) == RegionSide.Both);

        /// <summary>防御性强制折叠：剔除全部 Both selector（保留单侧/自己——只在 NarrowByPolarity
        /// 意外漏折叠时触底，正常不可达）。</summary>
        private static TargetAxis CollapseBothSelectors(TargetAxis axis)
        {
            var result = new TargetAxis { Filter = axis.Filter };
            foreach (var s in axis.Selectors)
                if (s != null && TargetRegionRules.SideOf(s.Region) != RegionSide.Both)
                    result.Selectors.Add(s);
            return result;
        }

        /// <summary>kinds 展示标签（日志去重键用）：参照行=忽略、空=null、其余 CSV。</summary>
        private static string KindsLabel(bool refRow, List<int> kinds)
            => refRow ? "参照行忽略" : kinds == null || kinds.Count == 0 ? "null" : string.Join(",", kinds);

        /// <summary>实例声明标签（RepairNote 用）：显式 kinds / entry.domain 的违规声明组合。</summary>
        private static string DeclLabel(bool refRow, AtomicEffectEntry atom)
        {
            var parts = new List<string>();
            bool kindsDeclared = !refRow && atom?.kinds != null && atom.kinds.Count > 0;
            if (kindsDeclared) parts.Add($"kinds[{string.Join(",", atom.kinds)}]");
            if (!string.IsNullOrEmpty(atom?.domain)) parts.Add($"域[{atom.domain}]");
            return parts.Count > 0 ? string.Join("+", parts) : $"kinds[{KindsLabel(refRow, atom?.kinds)}]";
        }

        /// <summary>极性符号文本（+1/-1——p 已归一三值）。</summary>
        private static string Signed(float p) => p > 0f ? "+1" : "-1";
    }
}
