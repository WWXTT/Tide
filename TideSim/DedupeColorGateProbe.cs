using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 查重/门预算/颜色锚数据层探针（2026-11-30 临时，验完删）：
    /// ① 全库（主+教学+训练）SealCard 无重复组（同 CardPipelineVerifier.TestCardLibraryDedupe 口径）；
    /// ② 四门 Budget 三面同源抽验（表=BuildGatePremium=目录）；
    /// ③ 四指示物行 生成色 vs 显式色（同 RunColorAudit 口径）。
    /// 用法：dotnet run --project TideSim -- --dedupe-color-gate-probe
    /// （Unity 侧端到端验证被并行会话编译红挡住时，先用本探针收数据层证据。）
    /// </summary>
    internal static class DedupeColorGateProbe
    {
        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            // ---- ① 全库查重 ----
            var catalog = CardCatalog.LoadAll().ToList();
            Console.WriteLine($"[探针] 全库卡数 = {catalog.Count}");
            var dup = catalog
                .Where(c => c != null && !string.IsNullOrEmpty(c.ID))
                .GroupBy(c => ContentHasher.SealCard(c))
                .Where(g => g.Count() > 1)
                .Select(g => string.Join("、", g.Select(c => $"{c.CardName}({c.ID})")))
                .ToList();
            Assert(dup.Count == 0, $"① 全库功能重复组 = {dup.Count}" + (dup.Count > 0 ? "——" + string.Join("；", dup) : ""));
            Assert(catalog.All(c => c.ID != "C_3D10E1A5"), "① 教学·1 C_3D10E1A5 已删");
            Assert(catalog.All(c => c.ID != "C_FC5BC585"), "① 教学·白板2/4甲 C_FC5BC585 已删");
            Assert(catalog.Any(c => c.ID == "C_7EC71001"), "① 【教学生物·1】 在库");
            Assert(catalog.Any(c => c.ID == "C_7EC71004"), "① 教学生物·53 在库");

            // ---- ② 门预算三面同源（抽四门）----
            var premium = CostDerivationService.BuildGatePremium();
            foreach (var pair in new[] { Tuple.Create("Unique", 5f), Tuple.Create("Devotion", 2f),
                                          Tuple.Create("LifeBelowOpp", 1f), Tuple.Create("FirstEffectThisTurn", 2f) })
            {
                var ok = premium.TryGetValue(pair.Item1, out var b) && Math.Abs(b - pair.Item2) < 0.01f;
                Assert(ok, $"② BuildGatePremium[{pair.Item1}] = {pair.Item2}（实际 {(ok ? b.ToString() : "缺/不符")}）");
            }
            var gates = ComposerCatalog.SituationGates;
            Assert(gates.First(g => g.Id == "Devotion").Budget == 2
                && gates.First(g => g.Id == "Unique").Budget == 5,
                "② 目录侧 Devotion=2 / Unique=5");

            // ---- ③ 四指示物行颜色（生成值 vs 显式值）----
            AtomicEffectTable.Reload();
            foreach (var name in new[] { "攻击力增加", "攻击力减少", "生命值增加", "生命值减少" })
            {
                // 装载映射：JSON「EnumName」列→cfg.DisplayName（中文短名）、「EffectType」列→cfg.EnumName（英文枚举）
                var row = AtomicEffectTable.GetAll().FirstOrDefault(r => r != null && r.DisplayName == name);
                if (row == null || !Enum.TryParse<AtomicEffectType>(row.EnumName, out var t))
                { Assert(false, $"③ 指示物行 {name} 缺行/枚举解析失败"); continue; }
                var want = AtomColorRules.For(t, row.DisplayName); // 行级覆盖键=中文短名（同 Regen 口径）
                var cur = AtomColorRules.FlagsOf(row.ManaList);
                Assert(want != SpecColor.None && cur == want,
                    $"③ {name} 生成色==显式色（应 {AtomColorRules.ColorZh(want)} / 现 {AtomColorRules.ColorZh(cur)}）");
            }

            Console.WriteLine(_fail == 0 ? "[探针] 全绿 PASS" : $"[探针] {_fail} 红 FAIL");
            return _fail == 0 ? 0 : 1;
        }
    }
}
