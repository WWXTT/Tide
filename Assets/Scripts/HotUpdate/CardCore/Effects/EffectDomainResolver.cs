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
    ///   最终 Axis 不得残留任何 Both selector（2026-11-30 2.5c kinds 退场——原「显式 kinds 收窄/
    ///   双侧集 [9,10]」机制已删，单侧不变量只由极性折叠承担）；Polarity == 0 允许双方（占卜/展示）。
    ///   （洗回缺省作用侧=己方即由 p=+1 自然落得，禁止任何 refId/枚举特判。）
    /// ■ 豁免（不纳入不变量）：场地光环/连接光环行不产目标轴（方向由 RuleAuraScope 承载）；
    ///   RefDomain 参照轴独立（参照行 receptor 轴按行 Domain 产轴，极性折叠照常——entry.kinds 已退场）；
    ///   代价 payload 锁侧走 CostDerivationService.PayloadCostDomain（wantEnemy 口径，单侧原样）。
    /// ■ 解析顺序（唯一顺序，写死在 Resolve 内）：①基底域（entry.domain 合法则用 → row.Domain）
    ///   → ②极性折叠（p != 0 无条件 NarrowByPolarity；Self selector 不受折叠——Self 覆盖由
    ///   domain:"自己" 承载，2026-11-30 2.5b kinds 退场）→ ④全取单域（count=0 且轴多 selector →
    ///   FirstAllTargetDomain 钉域，仅改 Axis）→ ⑥防御断言（p != 0 且轴仍含 Both →
    ///   TideLog.Error 并强制剔除）。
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

            // 豁免②：参照行（RefDomain 非空）受体轴按行 Domain 产轴（§2.4——entry.kinds 已随
            // 2026-11-30 2.5c kinds 退场删除）；其 RefDomain 参照轴由 converter 独立产轴，不经本口。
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

            if (axis != null && p != 0f)
            {
                // ③ 极性折叠（不变量核心，2026-11-30 2.5b kinds 退场后唯一收窄口径）：
                // 单侧 selector 原样（允许与极性相反的单侧，如代价/紊乱）；
                // Self 覆盖（旧 kinds[0]）由 domain:"自己" 承载——自己 selector 折叠天然免疫。
                bool hadBoth = HasBothSelector(axis);
                axis = TargetAxisRules.NarrowByPolarity(axis, p);
                bool stillBoth = HasBothSelector(axis);
                // 违规信号（M1）：**实例级声明**（entry.domain）组合出双方域才记 RepairedBoth——
                // kinds=null 标准极性定侧不报。
                bool instanceDeclared = !string.IsNullOrEmpty(atom?.domain)
                    && TargetAxisRules.TryParseDomain(atom.domain, out _);
                if (instanceDeclared && hadBoth)
                {
                    result.RepairedBoth = true;
                    result.RepairNote = $"p={Signed(p)} + 域[{atom.domain}] → {(p > 0f ? "己方" : "对方")}";
                }
                if (stillBoth)
                {
                    TideLog.Error($"[EffectDomainResolver] 原子 {row.EnumName}（行 {atom?.refId}）p={Signed(p)}"
                                  + $" 折叠后轴仍含双方 selector '{axis.Zh}'——强制剔除（解析器映射缺口，请报告）");
                    axis = CollapseBothSelectors(axis);
                }
            }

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

            // RepairedBoth 点名（2026-11-30 极性单侧不变量）：数据归一在执行计划阶段 3——装载暂不拦截，
            // 一次 Error 让存量违规可见（按 行×数量档×极性 去重）。
            if (result.RepairedBoth)
            {
                var key = $"{row.HashId}|{atom?.domain ?? "null"}|{effCount}|{p}";
                if (RepairedBothWarned.Add(key))
                    TideLog.Error($"[EffectDomainResolver] 带极性(p={Signed(p)})的原子组合出双方域，已折叠："
                                  + $"行 {row.EnumName}（{row.HashId}）域[{domainDecl}]"
                                  + $" domain[{atom?.domain ?? "null"}]"
                                  + $" → {axis.Zh}——{result.RepairNote}"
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



        /// <summary>极性符号文本（+1/-1——p 已归一三值）。</summary>
        private static string Signed(float p) => p > 0f ? "+1" : "-1";

        // ======================================== 轴助手（2026-11-30 2.5a：kinds 退场过渡口） ========================================
        // kinds 族读取（atom.TargetKinds/effect.TargetDomain/SideLock(List<int>)/AllHiddenZone(List<int>)）
        // 的轴等价判定单源——2.5a 期间消费方逐个迁来，2.5b 删字段后本组成为唯一域判定口。

        /// <summary>轴空（null 或无 selector）——等价旧 kinds.Count==0（无域）判定。</summary>
        public static bool IsEmpty(TargetAxis axis)
            => axis == null || axis.Selectors.Count == 0;

        /// <summary>轴是否纯自己（非空且全 Self selector——kinds=[0] 等价）。</summary>
        public static bool IsSelfOnly(TargetAxis axis)
            => axis != null && axis.Selectors.Count > 0
               && axis.Selectors.All(s => s != null && s.Region == TargetRegion.Self);

        /// <summary>轴是否含自己 selector（kinds 含 0 等价）。</summary>
        public static bool HasSelf(TargetAxis axis)
            => axis != null && axis.Selectors.Any(s => s != null && s.Region == TargetRegion.Self);

        /// <summary>整轴是否全落隐藏区（对方手牌+双方牌库；空轴=false——空域判定由调用方先行）。
        /// 与 TargetKindRules.AllHiddenZone 等价（隐藏 kind 集=EnemyHand/OwnDeck/EnemyDeck）。</summary>
        public static bool AllHiddenZone(TargetAxis axis)
            => axis != null && axis.Selectors.Count > 0
               && axis.Selectors.All(s => s != null
                   && (s.Region == TargetRegion.EnemyHand
                       || TargetRegionRules.ZoneOf(s.Region) == Zone.Deck));

        /// <summary>轴是否含指定功能区（可选侧别过滤）——kinds 区域包含判定等价。
        /// side=null=不过滤侧别；自己/角色 selector 不参与（无功能区）。
        /// 双侧（Both）selector 视为覆盖任一单侧（2026-12-01 修复：「双方战场:生物」对 Own/Opposing
        /// 侧查询均命中——原实现只匹配精确侧别，双侧轴恒 false，DealDamage 表默认域断言红）。</summary>
        public static bool ContainsZone(TargetAxis axis, Zone zone, RegionSide? side = null)
            => axis != null && axis.Selectors.Any(s => s != null
               && s.Region != TargetRegion.Self
               && !TargetRegionRules.IsCharacter(s.Region)
               && TargetRegionRules.ZoneOf(s.Region) == zone
               && (side == null
                   || TargetRegionRules.SideOf(s.Region) == side.Value
                   || TargetRegionRules.SideOf(s.Region) == RegionSide.Both));

        /// <summary>轴是否含指定区域 selector（精确区域词元）。</summary>
        public static bool ContainsRegion(TargetAxis axis, TargetRegion region)
            => axis != null && axis.Selectors.Any(s => s != null && s.Region == region);

        /// <summary>非空 selector 数。</summary>
        public static int SelectorCount(TargetAxis axis)
            => axis == null ? 0 : axis.Selectors.Count(s => s != null);

        /// <summary>作用范围形状数（2026-12-01 更名 ZoneKindCount→SelectorShapeCount——旧名"kind 数"
        /// 易误导为 kinds 视图仍在；2026-11-30 2.5c 起实现=轴 selector 的（区域×侧别×类别）去重计数，
        /// 单范围校验/并集上限共用）。</summary>
        public static int SelectorShapeCount(TargetAxis axis)
        {
            if (axis == null) return 0;
            var shapes = new HashSet<string>();
            foreach (var s2 in axis.Selectors)
            {
                if (s2 == null) continue;
                if (s2.Region == TargetRegion.Self) { shapes.Add("self"); continue; }
                var side = TargetRegionRules.SideOf(s2.Region);
                var zone = TargetRegionRules.ZoneOf(s2.Region);
                if (TargetRegionRules.IsCharacter(s2.Region)) { shapes.Add("role-" + side); continue; }
                if (TargetRegionRules.IsFieldRegion(s2.Region)) { shapes.Add("field-" + side); continue; }
                shapes.Add(zone + "-" + side + "-bio");
                if ((s2.Categories & TargetCategory.Enchantment) != 0) shapes.Add(zone + "-" + side + "-ench");
            }
            return shapes.Count;
        }

        /// <summary>轴侧别（替代 SideLock(List<int>)，约定同尺）：纯己方=-1 / 纯对方=+1 /
        /// 双方或空=0。自己 selector 计己方侧（旧 kinds[0]→own 分支同义——自指代价原子锁己方）。</summary>
        public static int AxisSide(TargetAxis axis)
        {
            if (IsEmpty(axis)) return 0;
            bool own = false, enemy = false;
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                if (s.Region == TargetRegion.Self) { own = true; continue; }
                var side = TargetRegionRules.SideOf(s.Region);
                if (side == RegionSide.Own) own = true;
                else if (side == RegionSide.Opposing) enemy = true;
                else if (side == RegionSide.Both) { own = true; enemy = true; }
            }
            if (own && !enemy) return -1;
            if (enemy && !own) return 1;
            return 0;
        }

        /// <summary>效果级并集轴（def.TargetDomain 的轴等价）：主序列原子各自 resolver 轴的
        /// selector 并集（去重，保序）+ **filter 合并**（成员轴 Filter token 之 AND 并集去重——
        /// 与 converter CombinedFilterOfMode 同口径，2026-11-30 用户指令「从原子轴合并 filter」）
        /// ——header 共享口径的预检/AI/并集上限过渡消费口；2.5b 删 TargetDomain 后为 header 域
        /// 唯一来源。共享口径原语义=原子域**交集**——并集轴在此仅作「是否有域/上限计数」等
        /// 粗粒度判定，候选解析仍逐原子走。</summary>
        public static TargetAxis UnionAxisOf(EffectDefinition def)
        {
            var union = new TargetAxis();
            if (def?.Effects == null) return union;
            var filterTokens = new List<string>();
            foreach (var a in def.Effects)
            {
                if (a == null) continue;
                var axis = a.ReferenceAxis != null ? a.ReferenceAxis : a.Axis;
                if (axis == null) continue;
                foreach (var s in axis.Selectors)
                    if (s != null && !union.Selectors.Any(x =>
                            x != null && x.Region == s.Region && x.Categories == s.Categories))
                        union.Selectors.Add(s);
                foreach (var t in (axis.Filter ?? "").Split(','))
                {
                    var trimmed = t.Trim();
                    if (trimmed.Length > 0 && !filterTokens.Contains(trimmed)) filterTokens.Add(trimmed);
                }
            }
            union.Filter = string.Join(",", filterTokens);
            return union;
        }
    }
}
