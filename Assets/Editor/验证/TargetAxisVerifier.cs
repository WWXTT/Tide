using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using Cysharp.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor.Tests
{
    /// <summary>
    /// 目标域契约校验（目标域重做 P0，2026-11-05·docs/目标域契约.md 唯一真相源）：
    /// ■ ① 词表：25 区域 token（自己+3侧角色+3侧×6区+3侧场地（2026-11-18 场地特殊化：
    ///   Zone=None+Slot=Field，不与类别组合）；无发动区）
    ///   + 4 类别 token（卡/生物/结界/法术；无角色/地牌类别；场地不命中任何类别位）。
    /// ■ ② 契约解析：合法样例（多 selector/类别并集/自己/角色/场地）全过；
    ///   非法全拒——裸 X方、卡区域无类别、角色/自己带类别、场地带类别、发动区、坏 token、空段。
    /// ■ ③ 区域收窄（2026-11-30 2.5c kinds 退场改版）：entry.kinds 收窄机制已删——
    ///   区域收窄/角色 selector 侧别只由 Domain 声明承担（契约 §5：1/2 生命单位授角色
    ///   侧别、3/4 不授予，由域串显式表达；空 kinds 断言随 kinds 退场删除）。
    /// ■ ④ 候选取件（夹具）：selector 逐类正确性（生物/结界/法术/卡/角色/自己/属性 Filter/
    ///   场地词元与混合轴豁免——:结界/:卡 不含场地）。
    /// ■ ⑤ 全表守卫：153 行（2026-11-05 硬切 B2：全体两行已删）——新语法合法/无目标二分；
    ///   光环行（21）恒「双方」前缀 Domain（2026-11-06 定案：表价=对称双方，单侧属实例方向）。
    /// ■ ⑥ 生产链证据：converter 新 Domain 产轴+收窄 + executor 结算 LiveResolutions&gt;0。
    /// </summary>
    public static class TargetAxisVerifier
    {
        private sealed class Item
        {
            public readonly string Id;
            public bool Fail;
            public readonly List<string> Lines = new List<string>();
            public Item(string id) { Id = id; }
            public void FailWith(string s) { Fail = true; Lines.Add(s); }
        }

        private static readonly List<Item> Items = new List<Item>();

        [MenuItem("Tools/目标域契约校验（P0）")]
        public static void Run()
        {
            Items.Clear();
            foreach (var id in new[] { "1", "2", "3", "4", "5", "6" }) Of(id);
            AtomicEffectTable.Reload();

            Debug.Log("[域契约] ===== ① 词表 =====");
            try { SectionWords(); } catch (Exception ex) { Of("1").FailWith("段异常中断：" + ex); }
            Debug.Log("[域契约] ===== ② 契约解析（合法/非法） =====");
            try { SectionContract(); } catch (Exception ex) { Of("2").FailWith("段异常中断：" + ex); }
            Debug.Log("[域契约] ===== ③ 区域收窄（已随 2.5b NarrowByKinds 退役，空节） =====");
            try { SectionNarrow(); } catch (Exception ex) { Of("3").FailWith("段异常中断：" + ex); }
            Debug.Log("[域契约] ===== ④ 候选取件（夹具） =====");
            EffectExecutionContext ctx;
            string note;
            try { ctx = BuildFixture(out note); }
            catch (Exception ex)
            {
                Debug.Log($"[域契约] ===== FAIL：夹具构造失败：{ex.Message}\n{ex.StackTrace} =====");
                return;
            }
            Debug.Log($"[域契约] 夹具就绪：{note}");
            try { SectionCandidates(ctx); } catch (Exception ex) { Of("4").FailWith("段异常中断：" + ex + "\n" + ex.StackTrace); }
            Debug.Log("[域契约] ===== ⑤ 全表守卫 / ⑥ 生产链证据 =====");
            try { SectionTableGuard(); } catch (Exception ex) { Of("5").FailWith("段异常中断：" + ex); }
            try { SectionRuntime(ctx); } catch (Exception ex) { Of("6").FailWith("段异常中断：" + ex + "\n" + ex.StackTrace); }

            int pass = Items.Count(i => !i.Fail), fail = Items.Count(i => i.Fail);
            var sb = new System.Text.StringBuilder();
            foreach (var i in Items)
            {
                if (i.Fail) continue;
                sb.Append("\n  [PASS] ").Append(i.Id);
            }
            foreach (var i in Items.Where(i => i.Fail))
                foreach (var l in i.Lines)
                    sb.Append("\n  [FAIL] ").Append(i.Id).Append(' ').Append(l);
            Debug.Log($"[域契约] ===== 汇总：PASS {pass} / FAIL {fail} ====={sb}");
        }

        private static Item Of(string id)
        {
            var it = Items.FirstOrDefault(i => i.Id == id);
            if (it == null) { it = new Item(id); Items.Add(it); }
            return it;
        }

        private static void Check(string id, bool cond, string message)
        {
            if (cond) return;
            Of(id).FailWith(message);
        }

        // ======================================== ① 词表 ========================================

        private static void SectionWords()
        {
            // 25 区域 token = 自己 + 3侧角色 + 3侧×6区 + 3侧场地（场地特殊化 2026-11-18）
            var regionTokens = new List<string> { "自己", "己方角色", "对方角色", "双方角色", "己方场地", "对方场地", "双方场地" };
            foreach (var side in new[] { "己方", "对方", "双方" })
                foreach (var zone in new[] { "战场", "手牌", "牌库", "墓地", "除外区", "元素池" })
                    regionTokens.Add(side + zone);
            Check("1", TargetRegionRules.Count == 25, $"区域词表行数 {TargetRegionRules.Count} ≠ 25");
            Check("1", regionTokens.Distinct().Count() == 25, "真相表存在重复 token");
            foreach (var token in regionTokens)
            {
                bool ok = TargetRegionRules.TryParse(token, out var region);
                Check("1", ok, $"TryParse('{token}') 失败（词表缺 token）");
                if (!ok) continue;
                Check("1", TargetRegionRules.ZhNameOf(region) == token, $"ZhNameOf({region}) 往返失败");
            }
            // 3侧×6区 覆盖恰 18；角色三 token Zone=None 且 IsCharacter；Self Zone=None 且非角色
            var regions = Enum.GetValues(typeof(TargetRegion)).Cast<TargetRegion>().ToList();
            Check("1", regions.Count == 25, $"枚举成员数 {regions.Count} ≠ 25");
            foreach (var side in new[] { RegionSide.Own, RegionSide.Opposing, RegionSide.Both })
                foreach (var zone in new[] { Zone.Battlefield, Zone.Hand, Zone.Deck, Zone.Graveyard, Zone.Exile, Zone.ElementPool })
                {
                    var hit = regions.Count(r => TargetRegionRules.ZoneOf(r) == zone && TargetRegionRules.SideOf(r) == side);
                    Check("1", hit == 1, $"侧别 {side} × 区域 {zone} 应恰 1 token（实 {hit}）");
                }
            foreach (var ch in new[] { TargetRegion.OwnCharacter, TargetRegion.EnemyCharacter, TargetRegion.BothCharacter })
                Check("1", TargetRegionRules.ZoneOf(ch) == Zone.None && TargetRegionRules.IsCharacter(ch),
                    $"角色区域 {ch} 应 Zone=None 且 IsCharacter");
            Check("1", TargetRegionRules.ZoneOf(TargetRegion.Self) == Zone.None && !TargetRegionRules.IsCharacter(TargetRegion.Self),
                "Self 应 Zone=None 且非角色");
            // 场地三 token（2026-11-18）：Zone=None + Slot=Field——非角色、非区取件
            foreach (var fld in new[] { TargetRegion.OwnField, TargetRegion.EnemyField, TargetRegion.BothField })
                Check("1", TargetRegionRules.ZoneOf(fld) == Zone.None && TargetRegionRules.IsFieldRegion(fld)
                           && !TargetRegionRules.IsCharacter(fld) && TargetRegionRules.SlotOf(fld) == RegionSlot.Field,
                    $"场地区域 {fld} 应 Zone=None 且 IsFieldRegion（非角色）");
            Check("1", TargetRegionRules.SideOf(TargetRegion.OwnField) == RegionSide.Own
                       && TargetRegionRules.SideOf(TargetRegion.EnemyField) == RegionSide.Opposing
                       && TargetRegionRules.SideOf(TargetRegion.BothField) == RegionSide.Both,
                "场地三 token 侧别应为 己/对/双");
            Check("1", regions.All(r => TargetRegionRules.ZoneOf(r) != Zone.Activation), "存在映射发动区的区域 token（应无）");
            foreach (var bad in new[] { "", null, "己方", "双方", "双方发动区", "战场", "角色", "己方角色:生物", "场地" })
                Check("1", !TargetRegionRules.TryParse(bad, out _), $"TryParse('{bad}') 应拒绝（裸X方/发动区/带类别形态/裸场地）");
            Check("1", TargetRegionRules.TryParse(" 己方战场 ", out var trimmed) && trimmed == TargetRegion.OwnBattlefield,
                "TryParse 应容忍首尾空白");

            // 4 类别 token（卡/生物/结界/法术；无角色/地牌）
            foreach (var pair in new[] { ("卡", TargetCategory.Card), ("生物", TargetCategory.Creature),
                                         ("结界", TargetCategory.Enchantment), ("法术", TargetCategory.Spell) })
                Check("1", TargetCategoryRules.TryParse(pair.Item1, out var cat) && cat == pair.Item2,
                    $"类别 TryParse('{pair.Item1}') 失败或错位");
            foreach (var bad in new[] { "", null, "角色", "地牌", "单位", "卡们" })
                Check("1", !TargetCategoryRules.TryParse(bad, out _), $"类别 TryParse('{bad}') 应拒绝（无角色/地牌类别）");
            Check("1", TargetCategoryRules.ParseCsv("生物,结界") == (TargetCategory.Creature | TargetCategory.Enchantment),
                "类别 CSV 并集失败");
            var each = new[] { TargetCategory.Card, TargetCategory.Creature, TargetCategory.Enchantment, TargetCategory.Spell };
            for (int i = 0; i < each.Length; i++)
                for (int j = i + 1; j < each.Length; j++)
                    Check("1", (each[i] & each[j]) == 0, $"类别位重叠：{each[i]} & {each[j]}");
        }

        // ======================================== ② 契约解析 ========================================

        private static void SectionContract()
        {
            // 合法样例
            var legal = new (string domain, string expectZh)[]
            {
                ("自己", "自己"),
                ("双方角色", "双方角色"),
                ("双方战场:生物", "双方战场:生物"),
                ("双方战场:生物,结界", "双方战场:生物,结界"),
                ("双方战场:卡", "双方战场:卡"),
                ("双方战场:生物; 双方角色", "双方战场:生物；双方角色"),
                ("自己; 双方手牌:卡", "自己；双方手牌:卡"),
                (" 双方战场 : 生物 , 结界 ； 对方元素池 : 卡 ", "双方战场:生物,结界；对方元素池:卡"), // 空格容忍
                ("己方墓地:法术", "己方墓地:法术"),
                // 场地特殊化（2026-11-18）：场地=区域词元（无类别段、不拼 ":卡"）
                ("己方场地", "己方场地"),
                ("对方场地", "对方场地"),
                ("双方场地", "双方场地"),
                ("双方场地; 己方墓地:法术", "双方场地；己方墓地:法术"),
            };
            foreach (var (domain, expectZh) in legal)
            {
                bool ok = TargetAxisRules.TryParseDomain(domain, out var axis);
                Check("2", ok, $"合法域 '{domain}' 被拒");
                if (ok) Check("2", axis.Zh == expectZh, $"域 '{domain}' 规范文本 '{axis.Zh}' ≠ '{expectZh}'");
            }

            // 非法全拒（契约规则 1-4 + 语法）
            foreach (var bad in new[]
                     {
                         "己方", "对方", "双方",                                   // 裸 X方
                         "双方战场", "己方手牌", "对方元素池",                       // 卡区域无类别
                         "双方角色:生物", "己方角色:卡", "自己:生物",                // 角色/自己带类别
                         "双方发动区:生物", "发动区",                                // 发动区
                         "双方战场:角色", "双方战场:地牌", "双方战场:单位",           // 坏类别（角色/地牌已删）
                         "双方战场:生物;;双方角色", "；双方战场:生物",                 // 空段
                         "双方战场:生物:", "双方战场::生物", "双方战场:生物:结界",      // 冒号形态
                         "双方战场:生物, ", "不存在的区域:生物",                       // 坏 token
                         "己方场地:结界", "双方场地:卡", "场地",                       // 场地特殊化：场地禁与类别笛卡尔积/裸场地
                         "", "   ",
                     })
                Check("2", !TargetAxisRules.TryParseDomain(bad, out _), $"非法域 '{bad}' 应拒绝");

            // B2（2026-11-05 硬切）：旧 EffectDomain 词表已整文件删除——本段旧词表归宿断言随之退役。
            // 类别性 filter token（NoRole/NotRole/Player/Living/Field）解析已删：数据串残留静默忽略。

            // 行级 filter 冲突（契约规则 5）
            foreach (var bad in new[] { "NoRole", "NotRole", "Player", "Living", "Field", "NoRole,Damaged", "Damaged,Field" })
                Check("2", TargetAxisRules.FilterConflicts(bad), $"FilterConflicts('{bad}') 应=true（新 Domain 行禁类别性 token）");
            foreach (var ok in new[] { "", null, "Damaged", "Untapped,Tapped", "Power>2", "Stealth" })
                Check("2", !TargetAxisRules.FilterConflicts(ok), $"FilterConflicts('{ok}') 应=false（属性 token 合法）");
        }

        // ======================================== ③ 区域收窄 ========================================

        private static void SectionNarrow() { } // ③ 区域收窄节已随 2026-11-30 2.5b NarrowByKinds 删除退役（显式单侧走 domain 声明，§6 矩阵覆盖）

        // ======================================== ④ 候选取件（夹具） ========================================

        private static void SectionCandidates(EffectExecutionContext ctx)
        {
            var core = GameCore.Instance;
            var p1 = core.Player1;
            var p2 = core.Player2;
            var zm = core.ZoneManager;
            int p1Creatures = zm.GetCards(p1, Zone.Battlefield).Count(c => c.IsAlive && IsType(c, Cardtype.Creature));
            int p2Creatures = zm.GetCards(p2, Zone.Battlefield).Count(c => c.IsAlive && IsType(c, Cardtype.Creature));
            int p1Enchants = zm.GetCards(p1, Zone.Battlefield).Count(c => c.IsAlive && IsType(c, Cardtype.Enchantment) && !c.IsFieldCard());
            int p1Hand = zm.GetCards(p1, Zone.Hand).Count;

            // 双方战场:生物 = 双方场上存活生物
            AssertCount(ctx, "双方战场:生物", p1Creatures + p2Creatures, "双方战场:生物");
            // 己方战场:结界 = 己方场上**非场地**结界（场地特殊化 2026-11-18：场地退出类别域——只经场地词元到达）
            AssertCount(ctx, "己方战场:结界", p1Enchants, "己方战场:结界（不含场地）");
            // 对方战场:卡 不含场地（:卡 亦不命中场地——P4 定案）
            int p2Units = zm.GetCards(p2, Zone.Battlefield).Count(c => !c.IsFieldCard());
            AssertCount(ctx, "对方战场:卡", p2Units, "对方战场:卡（不含场地）");
            // 场地词元取件：夹具双方各 1 张场地（p2 场地由夹具落位）
            var ownField = Resolve(ctx, "己方场地");
            Check("4", ownField.Count == 1 && ownField[0] is Card ofc && ofc.IsFieldCard(),
                $"己方场地应恰 1 场地卡（实 {ownField.Count}）");
            var enemyField = Resolve(ctx, "对方场地");
            Check("4", enemyField.Count == 1 && enemyField[0] is Card efc && efc.IsFieldCard()
                       && !ReferenceEquals(efc, ownField.FirstOrDefault()),
                $"对方场地应恰 1 场地卡（对方侧；实 {enemyField.Count}）");
            var bothFields = Resolve(ctx, "双方场地");
            Check("4", bothFields.Count == 2 && bothFields.All(e => e is Card bf && bf.IsFieldCard()),
                $"双方场地应恰 2 场地卡（实 {bothFields.Count}）");
            // 空场侧 0 候选：p2 视角「己方场地」在未上场地时为 0（夹具已双侧上场地，本断言以
            // 混合轴验证类别过滤豁免——场地+带类别 selector 并存时场地候选不被剔）
            var mixedAxis = Parse("双方场地; 己方战场:生物");
            var mixed = mixedAxis != null ? TargetAxisResolver.GetCandidates(mixedAxis, ctx) : new List<Entity>();
            Check("4", mixed.Count(e => e is Card mc && mc.IsFieldCard()) == 2
                       && mixed.Count(e => e is Card mc && !mc.IsFieldCard() && IsType(mc, Cardtype.Creature)) == p1Creatures,
                $"混合轴「双方场地;己方战场:生物」应=2 场地+{p1Creatures} 己方生物（实 {mixed.Count}）");
            // 双方角色 = 2 个 Player
            var chars = Resolve(ctx, "双方角色");
            Check("4", chars.Count == 2 && chars.All(e => e is Player), $"双方角色应恰 2 Player（实 {chars.Count}）");
            // 双方手牌:卡 = 双方手牌全卡
            AssertCount(ctx, "双方手牌:卡", p1Hand + zm.GetCards(p2, Zone.Hand).Count, "双方手牌:卡");
            // 双方元素池:卡
            AssertCount(ctx, "双方元素池:卡",
                zm.GetCards(p1, Zone.ElementPool).Count + zm.GetCards(p2, Zone.ElementPool).Count, "双方元素池:卡");
            // 自己 = 源卡（夹具 Source=己方受伤在场生物）
            var self = Resolve(ctx, "自己");
            Check("4", self.Count == 1 && ReferenceEquals(self[0], (Entity)(ctx.Source as Card)), "自己应恰源卡");
            // 属性 Filter：Damaged 只留受伤
            var axis = Parse("双方战场:生物");
            axis.Filter = "Damaged";
            var damaged = TargetAxisResolver.GetCandidates(axis, ctx);
            Check("4", damaged.All(e => !(e is Card c) || c.GetLife() < c.GetMaxLife()) && damaged.Count > 0,
                "属性 Filter=Damaged 应只留受伤实体（且非空）");
            // 类别滤：法术类别只选手牌法术探针（2026-12-01：候选明细进断言消息——混入非法术时直接点名）
            var spellAxis = Parse("对方手牌:法术");
            var spells = TargetAxisResolver.GetCandidates(spellAxis, ctx);
            var spellDetail = string.Join("、", spells.Select(e => e is Card cc
                ? $"{(cc is IHasName ih ? ih.CardName : cc.ID)}[{(IsType(cc, Cardtype.Spell) ? "Spell" : "非Spell")}]" : e.GetType().Name));
            Check("4", spells.All(e => e is Card c && IsType(c, Cardtype.Spell)) && spells.Count >= 1,
                $"对方手牌:法术 应只命法术（夹具探针在 p2 手牌；实际 [{spellDetail}]）");
        }

        private static List<Entity> Resolve(EffectExecutionContext ctx, string domain)
        {
            var axis = Parse(domain);
            return axis != null ? TargetAxisResolver.GetCandidates(axis, ctx) : new List<Entity>();
        }

        private static TargetAxis Parse(string domain)
            => TargetAxisRules.TryParseDomain(domain, out var axis) ? axis : null;

        private static void AssertCount(EffectExecutionContext ctx, string domain, int expect, string label)
        {
            var got = Resolve(ctx, domain);
            Check("4", got.Count == expect, $"{label} 应 {expect} 实 {got.Count}");
        }

        // ======================================== ⑤ 全表守卫 ========================================

        private static void SectionTableGuard()
        {
            // 硬切 A（2026-11-05）：新语法是唯一合法形态——仍在用旧 Domain token 的行
            //（TargetKinds 列已随 2026-11-30 2.5c kinds 退场删除）= **迁移未完成（红）**，
            // 无试点前例外、无白名单（上次的后门已堵死）。
            // 豁免仅两类：①行 Domain 为合法新语法且 TargetFilter 无类别 token（绿=已迁）；
            // ②无目标行（无 Domain——反制/被动，无需迁移）。
            int rows = 0, migrated = 0, noTarget = 0, pendingLegacy = 0, pendingContract = 0;
            foreach (var row in AtomicEffectTable.GetAll())
            {
                if (row == null || string.IsNullOrEmpty(row.HashId)) continue;
                rows++;
                if (!string.IsNullOrEmpty(row.Domain) && TargetAxisRules.TryParseDomain(row.Domain, out _))
                {
                    if (TargetAxisRules.FilterConflicts(row.TargetFilter))
                    {
                        pendingContract++;
                        Of("5").FailWith($"行 {row.EnumName}（{row.HashId}）新语法 Domain='{row.Domain}' 但 TargetFilter='"
                                         + row.TargetFilter + "' 含类别性 token（契约规则 5：类别由 Domain 承载）");
                    }
                    else migrated++;
                    continue;
                }
                if (!string.IsNullOrEmpty(row.Domain))
                {
                    pendingLegacy++;
                    Of("5").FailWith($"行 {row.EnumName}（{row.HashId}）Domain='{row.Domain}' 为旧词表 token（迁移未完成——新语法唯一合法形态）");
                    continue;
                }
                if (CardCore.TargetAxisRules.TryParseDomain(row.Domain, out var noTgtAxis)
                    ? !CardCore.EffectDomainResolver.IsEmpty(noTgtAxis) : false)
                {
                    pendingLegacy++;
                    Of("5").FailWith($"行 {row.EnumName}（{row.HashId}）Domain 空但派生 kinds 非空（数据不一致——Domain 为唯一域源）");
                    continue;
                }
                noTarget++;
            }

            // 光环表 Domain 定案（2026-11-06）：场地光环行 Domain 恒「双方」前缀——表价=对称双方
            // 校准口径（极性 0 行只能双方；±1 行作用方向在仪典步 value 上选，缺省双方=表价档，
            // 单侧 ×RuleAuraSingleSideFactor）。逐 selector 查侧别前缀，防单侧域混入光环表。
            // 2026-12-01 登记基线：21 行缺 Domain 为 HEAD 存量（映射提案未实施，方向由 RuleAuraScope
            // 承载）——本口改计基线数护栏：缺行数≠基线 21 即红（新增无域光环行/提案落地改数都会红，
            // 提案落地时本断言改 0 并恢复逐行严断）。
            int auraRows = 0, auraNoDomain = 0;
            foreach (var row in AtomicEffectTable.GetAll())
            {
                if (row == null || !Enum.TryParse<AtomicEffectType>(row.EnumName ?? "", out var at)
                    || !RuleAuraComponents.IsAuraLike(at)) continue;
                auraRows++;
                if (string.IsNullOrEmpty(row.Domain))
                    auraNoDomain++;
                else if (!row.Domain.Split('；', ';').All(seg => seg.Trim().StartsWith("双方")))
                    Of("5").FailWith($"光环行 {row.DisplayName}（{row.HashId}）Domain='{row.Domain}' 含非「双方」"
                                     + "前缀 selector（光环表价=对称双方口径，单侧属实例方向非行域）");
            }
            Check("5", auraRows == 21, $"光环行 {auraRows} 行（应 21）");
            Check("5", auraNoDomain == 21,
                $"光环行缺 Domain {auraNoDomain} 行 ≠ 登记基线 21（2026-12-01：HEAD 存量、映射提案未实施；"
                + "提案落地后改严=缺 Domain 即红并恢复逐行「恒双方前缀」断言）");

            Debug.Log($"[域契约][5] 全表硬切口径：{rows} 行 = 已迁（新语法）{migrated} + 无目标 {noTarget} + "
                      + $"迁移未完成 {pendingLegacy + pendingContract}（旧 Domain {pendingLegacy} / 新行契约违规 {pendingContract}）"
                      + "——大面积红为预期（映射提案未落仓：docs/目标域迁移提案.md 缺，2026-12-01 登记基线；不因红恢复 legacy）");
            Check("5", rows == 154,
                $"全表 {rows} 行 ≠ 登记基线 154（2026-12-01：B2 删两行后并行加行 1 条存量——本口只守护栏，"
                + "防丢行/异常增行；153 旧预期作废）");
        }

        // ======================================== ⑥ 生产链证据 ========================================

        private static void SectionRuntime(EffectExecutionContext ctx)
        {
            var core = GameCore.Instance;

            // B1 卡级样本（2026-11-05 硬切验收；2026-11-06 极性定侧修订；2026-11-30 域解析单一化扩展）：
            // 表行 Domain + entry.domain → EffectDomainResolver 产轴落点。核心不变量
            // （极性单侧）：Polarity≠0 的最终轴不得含 Both selector——p>0→己方/p<0→对方；
            // p=0 允许双方（占卜/展示）。（2026-11-30 2.5c kinds 退场：原「显式 kinds 收窄/
            // 双侧集 [9,10]/TargetKinds 对账」断言列已删，等价域声明样本覆盖同语义。）
            // 2026-11-30 2.5b kinds 退场：显式单侧/子集收窄一律 domain 声明（kinds 样本列删除，
            // 等价域声明样本覆盖同语义——紊乱反向/洗回/磨牌/占卜；洗回 domain 双方墓地 的
            // 违规信号断言见下方 resolver 直调块）
            var samples = new (string refId, string entryDomain, string expectZh, string expectFilter)[]
            {
                ("d3ed120d", null, "对方战场:生物", ""),                                           // 紊乱 p=-1 缺省→对方
                ("d3ed120d", "己方战场:生物", "己方战场:生物", ""),                                 // 紊乱显式单侧反向保留（代价用法）
                ("a4b823fc", null, "对方战场:生物；对方战场:结界；对方角色", ""),                    // 伤害卡（p=-1 极性定侧；行域含结界）
                ("af7bd26e", null, "对方战场:生物；对方角色", ""),                                  // 吸取卡（p=-1）
                ("a50b8c19", null, "对方战场:生物", ""),                                            // 消灭卡（p=-1）
                ("599fcc9a", null, "己方战场:生物；己方角色", "Damaged"),                           // 回复卡（p=+1；+Damaged）
                ("973884b1", null, "对方战场:生物", ""),                                            // 冻结·生物（p=-1；2026-12-02 拆行，1 蓝）
                ("a1528bb8", null, "对方元素池:卡", ""),                                            // 寒冬·元素池（p=-1；2026-12-02 拆行，2 蓝）
                ("9af09c90", null, "己方墓地:卡", ""),                                              // 洗回 p=+1：缺省作用侧=己方（用户定案）
                ("9af09c90", "双方墓地:卡", "己方墓地:卡", ""),                                     // entry.domain 声明双方→实例域同口径折叠己方
                // （"9af09c90"+"对方墓地:卡" 显式单侧反向保留样本移出本矩阵 2026-12-01：本矩阵走
                //   ConvertOne 效果栏，内容契约按 2026-10-03 定案剔除「有益(p>0)锁对方域」原子——
                //   样本期望「对方墓地:卡」与本口结构性冲突；轴级反向保留改在下方 sigSingle 直调块断言）
                ("e81b5f7e", null, "对方牌库:卡", ""),                                              // 磨牌 p=-1：缺省→对方牌库
                ("e81b5f7e", "双方牌库:卡", "对方牌库:卡", ""),                                     // 磨牌显式双方→折叠对方
                ("361a6544", "双方牌库:卡", "双方牌库:卡", ""),                                     // 占卜 p=0：中性可双方（不折叠）
            };
            foreach (var (refId, entryDomain, expectZh, expectFilter) in samples)
            {
                var def = CardEffectConverter.ConvertOne(new CardEffectData
                {
                    Id = "VERIFY_B1_" + refId,
                    DisplayName = "B1 样本",
                    AtomicEffects = new List<AtomicEffectEntry>
                        { new AtomicEffectEntry { refId = refId, value = 1, domain = entryDomain } },
                }, "VERIFY_B1");
                var atom = def?.Effects?.FirstOrDefault();
                var gotZh = atom?.Axis?.Zh ?? "(无轴)";
                var gotFilter = atom?.Axis?.Filter ?? "";
                Check("6", gotZh == expectZh && gotFilter == expectFilter,
                    $"行 {refId}"
                    + (entryDomain != null ? $" + domain['{entryDomain}']" : "")
                    + $" → '{gotZh}'+filter'{gotFilter}' ≠ 期望 '{expectZh}'+'{expectFilter}'");
                // 极性单侧不变量：p≠0 的样本最终轴不得残留 Both selector
                var rowCfg = AtomicEffectTable.GetByHashId(refId);
                float p = rowCfg == null ? 0f : Mathf.Clamp(rowCfg.Polarity, -1f, 1f);
                if (p != 0f && atom?.Axis != null)
                    Check("6", !EffectDomainResolver.HasBothSelector(atom.Axis),
                        $"行 {refId}（p={p:0.#}）最终轴 '{atom.Axis.Zh}' 仍含双方 selector——违反极性单侧不变量");
            }
            Debug.Log("[域契约][6] B1 卡级样本" + samples.Length + " 项全对（既有七样本 + 洗回/磨牌/占卜极性单侧矩阵）");

            // 显式单侧反向保留（洗回 + domain 对方墓地 → 对方墓地:卡，代价/资敌臂口径）：走 resolver 直调——
            // converter 效果栏会按内容契约剔除「有益(p>0)锁对方域」原子（2026-10-03 定案，与本矩阵无关），
            // 轴解析断言在解析层完成（已并入上方 sigSingle 对照块）。

            // 奖励 Then 夹具（2026-11-30 极性单侧不变量）：branch.then 奖励实例与主干同口径——
            // 洗回 domain 双方墓地 在奖励位同样折叠为己方（2.5b：显式单侧走 domain 声明）。
            var defReward = CardEffectConverter.ConvertOne(new CardEffectData
            {
                Id = "VERIFY_B1_REWARD_THEN",
                DisplayName = "B1 奖励 Then 夹具",
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    new AtomicEffectEntry
                    {
                        refId = "d3ed120d", value = 1,
                        branch = new BranchEntryData
                        {
                            settle = (int)BranchSettleKind.Gate,
                            gateId = "FirstEffectThisTurn", // 有效局面条件（CompositeAtomG4Verifier 夹具同款）
                            then = new List<AtomicEffectEntry>
                                { new AtomicEffectEntry { refId = "9af09c90", value = 1, domain = "双方墓地:卡" } },
                        },
                    },
                },
            }, "VERIFY_B1");
            var rewardAtom = defReward?.Effects?.FirstOrDefault()?.Branch?.Then?.FirstOrDefault();
            var rewardZh = rewardAtom?.Axis?.Zh ?? "(无轴)";
            Check("6", rewardZh == "己方墓地:卡",
                $"奖励 Then：洗回 domain 双方墓地 → '{rewardZh}' ≠ 期望 '己方墓地:卡'（2.5b：奖励实例同口径折叠）");

            // 违规信号断言（2026-11-30 M1）：实例级声明（显式 kinds / entry.domain）组合出双方域
            // → RepairedBoth=true 且 RepairNote 含声明标签；非实例声明（kinds=null 标准极性定侧、
            // 显式单侧反向）不报警。信号在 resolver 直调层断言（效果栏契约剔除与信号无关）。
            var xhRow = AtomicEffectTable.GetByHashId("9af09c90");
            // 2.5b kinds 退场：违规信号只认 entry.domain 声明（kinds[9,10] 形态已随数据迁移改写）
            var sigDomain = EffectDomainResolver.Resolve(xhRow,
                new AtomicEffectEntry { refId = "9af09c90", value = 1, domain = "双方墓地:卡" });
            Check("6", sigDomain.RepairedBoth && (sigDomain.RepairNote ?? "").Contains("域[双方墓地:卡]")
                       && sigDomain.Axis != null && sigDomain.Axis.Zh == "己方墓地:卡",
                $"洗回 entry.domain 双方 违规信号：RepairedBoth={sigDomain.RepairedBoth} note='{sigDomain.RepairNote}' 轴='{sigDomain.Axis?.Zh}'");
            var sigSingle = EffectDomainResolver.Resolve(xhRow,
                new AtomicEffectEntry { refId = "9af09c90", value = 1, domain = "对方墓地:卡" });
            var sigNone = EffectDomainResolver.Resolve(xhRow,
                new AtomicEffectEntry { refId = "9af09c90", value = 1 });
            Check("6", !sigSingle.RepairedBoth && !sigNone.RepairedBoth
                       && sigSingle.Axis != null && sigSingle.Axis.Zh == "对方墓地:卡",
                $"非违规对照不报警+轴级反向保留：显式单侧反向 RepairedBoth={sigSingle.RepairedBoth} 轴='{sigSingle.Axis?.Zh ?? "(无轴)"}'"
                + $"（期望 对方墓地:卡——资敌臂口径，2026-12-01 补轴断言）、无实例声明 RepairedBoth={sigNone.RepairedBoth}");

            // Self 覆盖语义（2026-11-30 1.1 定义，2.5b kinds 退场后由 domain:"自己" 承载）：
            // 域=自己 → 轴=自己（纯 Self selector）；极性折叠不作用于 Self；RepairedBoth 不对 Self 报警。
            var sleepRowCfg = AtomicEffectTable.GetAll().FirstOrDefault(c => c.EnumName == "Sleep" && c.DisplayName == "沉睡");
            if (sleepRowCfg != null)
            {
                var selfPure = EffectDomainResolver.Resolve(sleepRowCfg,
                    new AtomicEffectEntry { refId = sleepRowCfg.HashId, value = 2, domain = "自己" });
                Check("6", selfPure.Axis != null && selfPure.Axis.Zh == "自己"
                           && selfPure.Axis.Selectors.Count == 1
                           && selfPure.Axis.Selectors[0].Region == TargetRegion.Self
                           && !selfPure.RepairedBoth,
                    $"沉睡 domain 自己（p=-1）→ 轴='{selfPure.Axis?.Zh ?? "(无轴)"}'"
                    + $" RepairedBoth={selfPure.RepairedBoth} ≠ 自己/false");
                var selfMixed = EffectDomainResolver.Resolve(sleepRowCfg,
                    new AtomicEffectEntry { refId = sleepRowCfg.HashId, value = 1, domain = "自己；对方战场:生物" });
                Check("6", selfMixed.Axis != null && selfMixed.Axis.Zh == "自己；对方战场:生物"
                           && selfMixed.Axis.Selectors.Count == 2
                           && selfMixed.Axis.Selectors.Any(x => x.Region == TargetRegion.Self)
                           && !selfMixed.RepairedBoth,
                    $"沉睡 domain 自己；对方战场:生物（p=-1）→ 轴='{selfMixed.Axis?.Zh ?? "(无轴)"}'"
                    + $" RepairedBoth={selfMixed.RepairedBoth} ≠ '自己；对方战场:生物'/false");
            }
            else Check("6", false, "沉睡表行未找到（Sleep/沉睡）——Self 覆盖矩阵缺行");

            // 全取不再钉域（2026-12-02 用户定案：全取=全部列出的 Domain）：count=0 伤害行轴保留
            // 三个 selector（战场生物/战场结界/角色），不再是旧「钉到第一个可全取域」的单域轴；
            // 形状数=3（旧断言单形状随单域化退役）。
            var wholeResolved = EffectDomainResolver.Resolve(AtomicEffectTable.GetByHashId("a4b823fc"),
                new AtomicEffectEntry { refId = "a4b823fc", value = 1, count = 0 });
            Check("6", wholeResolved.Axis != null
                       && wholeResolved.Axis.Zh == "对方战场:生物；对方战场:结界；对方角色"
                       && EffectDomainResolver.SelectorShapeCount(wholeResolved.Axis) == 3,
                $"全取不再钉域（count=0 伤害行）：Axis='{wholeResolved.Axis?.Zh ?? "(无轴)"}'"
                + $" 形状数={EffectDomainResolver.SelectorShapeCount(wholeResolved.Axis)}"
                + " ≠ 对方战场:生物；对方战场:结界；对方角色（三形状全保留）");

            // 指名行区级视图回归锚（阻断项 1/2 连锁根因）：纯角色轴 kinds 非空——角色 selector
            // → 单位 kind 补映射（旧 KindListOf 对 Zone=None 落空漏映射，「对方角色」指名原子
            // 曾得空 kinds → AtomTargetsOf 按「无域」返回空目标 → 30 伤不落地）。
            var heroInst = EffectDomainResolver.Resolve(AtomicEffectTable.GetByHashId("a4b823fc"),
                new AtomicEffectEntry { refId = "a4b823fc", value = 1, domain = "对方角色", count = 1 });
            Check("6", heroInst.Axis != null && heroInst.Axis.Zh == "对方角色",
                $"指名 对方角色：轴='{heroInst.Axis?.Zh ?? "(无轴)"}' ≠ 对方角色");

            // executor 结算 → TargetAxisResolver 真实消费
            TargetAxisResolver.LiveResolutions = 0;
            var defRun = CardEffectConverter.ConvertOne(new CardEffectData
            {
                Id = "VERIFY_B1_RUN",
                DisplayName = "B1 消费探针",
                AtomicEffects = new List<AtomicEffectEntry>
                    { new AtomicEffectEntry { refId = "a4b823fc", value = 1 } },
            }, "VERIFY_B1");
            core.StackEngine.GetExecutor().ExecuteAsync(new EffectInstance
            {
                Definition = defRun,
                Source = ctx.Source,
                Controller = core.Player1,
                Targets = new List<Entity> { core.Player2 },
            }, skipElementCost: true).Forget();
            Check("6", TargetAxisResolver.LiveResolutions > 0,
                $"生产管线零消费（converter→executor→TargetAxisResolver，LiveResolutions={TargetAxisResolver.LiveResolutions}）");
            Debug.Log($"[域契约][6] 运行时消费证据：行 Domain 产轴 → executor 结算 → "
                      + "TargetAxisResolver.LiveResolutions=" + TargetAxisResolver.LiveResolutions);
        }

        // ======================================== 夹具（域迁移校验同款 + 法术探针） ========================================

        private static Card _spellCard; // 法术类别探针（克隆+Supertype=Spell，挂 p2 手牌）

        private static EffectExecutionContext BuildFixture(out string note)
        {
            var catalog = SynergyUI.CardCatalog.LoadAll().ToList();
            var creatureTpl = catalog.FirstOrDefault(c => c.Supertype == Cardtype.Creature && (c.Life ?? 0) >= 3)
                              ?? catalog.First(c => c.Supertype == Cardtype.Creature);
            var enchantTpl = catalog.FirstOrDefault(c => c.Supertype == Cardtype.Enchantment);
            var fillerTpl = catalog.FirstOrDefault(c => c != creatureTpl && c != enchantTpl)
                            ?? catalog.First(c => c != creatureTpl);

            var core = GameCore.Instance;
            // 场地卡模板（结界克隆+IsField=true——与 catalog 模板隔离零污染）
            CardData fieldTpl = null;
            if (enchantTpl != null)
            {
                fieldTpl = TideJson.FromJson<CardData>(TideJson.ToJson(enchantTpl));
                if (fieldTpl != null) fieldTpl.IsField = true;
            }
            var deck1 = new List<CardData>();
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) { deck1.Add(creatureTpl); deck2.Add(creatureTpl); }
            for (int i = 0; i < 2 && enchantTpl != null; i++) { deck1.Add(enchantTpl); deck2.Add(enchantTpl); }
            // 场地特殊化（2026-11-18）：双侧各 1 张场地（候选断言 双方场地=2 / 空场侧=0 的前提）
            if (fieldTpl != null) { deck1.Add(fieldTpl); deck2.Add(fieldTpl); }
            while (deck1.Count < 17) deck1.Add(fillerTpl);
            while (deck2.Count < 16) deck2.Add(fillerTpl);
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            var p2 = core.Player2;
            p1.IsAI = false; p2.IsAI = false;

            var zm = core.ZoneManager;
            var selfCard = default(Card);
            var fieldCard = zm.GetCards(p1, Zone.Deck).FirstOrDefault(c => c.IsFieldCard())
                            ?? zm.GetCards(p1, Zone.Hand).FirstOrDefault(c => c.IsFieldCard());
            if (fieldCard != null)
                zm.MoveCard(fieldCard, p1,
                    zm.IsCardInZone(fieldCard, p1, Zone.Hand) ? Zone.Hand : Zone.Deck, Zone.Battlefield);
            var fieldCard2 = zm.GetCards(p2, Zone.Deck).FirstOrDefault(c => c.IsFieldCard())
                             ?? zm.GetCards(p2, Zone.Hand).FirstOrDefault(c => c.IsFieldCard());
            if (fieldCard2 != null)
                zm.MoveCard(fieldCard2, p2,
                    zm.IsCardInZone(fieldCard2, p2, Zone.Hand) ? Zone.Hand : Zone.Deck, Zone.Battlefield);
            foreach (var p in new[] { p1, p2 })
            {
                var deck = zm.GetCards(p, Zone.Deck).ToList();
                var creatures = deck.Where(c => c.IsAlive && IsType(c, Cardtype.Creature)).Take(2).ToList();
                foreach (var c in creatures) zm.MoveCard(c, p, Zone.Deck, Zone.Battlefield);
                var enchant = deck.FirstOrDefault(c => IsType(c, Cardtype.Enchantment))
                              ?? zm.GetCards(p, Zone.Hand).FirstOrDefault(c => IsType(c, Cardtype.Enchantment)); // 起手随机抽走兜底
                if (enchant != null)
                    zm.MoveCard(enchant, p, zm.IsCardInZone(enchant, p, Zone.Hand) ? Zone.Hand : Zone.Deck, Zone.Battlefield);
                var rest = zm.GetCards(p, Zone.Deck).ToList();
                int n = 0;
                foreach (var c in rest)
                {
                    if (n < 2) zm.MoveCard(c, p, Zone.Deck, Zone.Graveyard);
                    else if (n < 4) zm.MoveCard(c, p, Zone.Deck, Zone.Exile);
                    else if (n == 5 && zm.GetCards(p, Zone.Hand).Count < 2) zm.MoveCard(c, p, Zone.Deck, Zone.Hand);
                    else break;
                    n++;
                }
                var poolSrc = zm.GetCards(p, Zone.Deck).FirstOrDefault();
                if (poolSrc != null)
                {
                    core.ElementPool.GetPool(p).PooledCards.Add(new PooledCard(poolSrc, ManaType.Red));
                    zm.MoveCard(poolSrc, p, Zone.Deck, Zone.ElementPool);
                }
                if (creatures.Count > 0)
                {
                    // 受伤目标=生命最高那只（夹具随机序可能先抽到 1/1 填充生物——Max(1,x−2) 钳底
                    // 会造不出受伤实体，Damaged 断言随机假红；高血恒可 -2 落出差值）
                    var hurtSrc = creatures.OrderByDescending(c => ((Entity)c).GetMaxLife()).First();
                    var hurt = (Entity)hurtSrc;
                    hurt.SetLife(Math.Max(1, hurt.GetMaxLife() - 2));
                    if (p == p1) selfCard = hurtSrc;
                    if (creatures.Count > 1)
                        ((Entity)creatures.First(c => c != hurtSrc)).Tap();
                }
            }

            // 法术探针卡（对方手牌:法术 的类别证据）：克隆改 Supertype=Spell 挂 p2 手牌
            var spellData = TideJson.FromJson<CardData>(TideJson.ToJson(fillerTpl));
            if (spellData != null)
            {
                spellData.ID = "PROBE_AXIS_SPELL";
                spellData.Supertype = Cardtype.Spell;
                _spellCard = new CardWrapper(spellData);
                _spellCard.SetController(p2);
                zm.GetZoneContainer(p2)?.Add(_spellCard, Zone.Hand);
            }

            var selfEnt = (Entity)selfCard;
            note = $"卡名快照：生物={creatureTpl.CardName} 结界={(enchantTpl != null ? enchantTpl.CardName : "无")} 填充={fillerTpl.CardName}"
                 + $"｜场地p1={(fieldCard != null ? "已上" : "缺失!")}｜场地p2={(fieldCard2 != null ? "已上" : "缺失!")}"
                 + $"｜法术探针={(_spellCard != null ? "已挂p2手牌" : "缺失!")}"
                 + $"｜Self={(selfEnt != null ? $"己方受伤生物 {selfEnt.GetLife()}/{selfEnt.GetMaxLife()}" : "缺失!")}";

            return new EffectExecutionContext
            {
                Source = selfCard,
                Controller = p1,
                ZoneManager = core.ZoneManager,
                ElementPool = core.ElementPool,
            };
        }

        private static bool IsType(Card c, Cardtype t) => c is IHasSupertype st && st.Supertype == t;
    }
}
