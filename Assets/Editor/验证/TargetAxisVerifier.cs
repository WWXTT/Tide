using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor.Tests
{
    /// <summary>
    /// 目标域契约校验（目标域重做 P0，2026-11-05·docs/目标域契约.md）：
    /// 2026-12-03 场地概念移除；2026-12-26 D7 复活原子恢复墓地三 token 后词表 22 token = 自己 + 3侧角色 +
    /// 3侧×6区（战场/手牌/牌库/除外区/元素池/墓地）。场地三 token（己方/对方/双方场地）必须被拒绝；
    /// 墓地三 token 恢复合法（域=己方墓地:生物 等，取件=Zone.Graveyard 阵亡档案）。类别仍是 4 token（卡/生物/建筑/奇迹）。
    /// 本验证器只做词表/语法/表行守卫，不再构造场地区域夹具（场地概念已不存在）。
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
            foreach (var id in new[] { "1", "2", "5" }) Of(id);
            AtomicEffectTable.Reload();

            try { SectionWords(); } catch (Exception ex) { Of("1").FailWith("段异常中断：" + ex); }
            try { SectionContract(); } catch (Exception ex) { Of("2").FailWith("段异常中断：" + ex); }
            try { SectionTableGuard(); } catch (Exception ex) { Of("5").FailWith("段异常中断：" + ex); }

            int pass = Items.Count(i => !i.Fail), fail = Items.Count(i => i.Fail);
            var sb = new System.Text.StringBuilder();
            foreach (var i in Items.Where(i => !i.Fail))
                sb.Append("\n  [PASS] ").Append(i.Id);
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
            if (!cond) Of(id).FailWith(message);
        }

        // ======================================== ① 词表 ========================================

        private static void SectionWords()
        {
            var regionTokens = new List<string> { "自己", "己方角色", "对方角色", "双方角色" };
            // 2026-12-26 D7：墓地三 token 以新枚举位恢复（己方/对方/双方墓地 = 阵亡档案取件）
            var zones = new[] { "战场", "手牌", "牌库", "除外区", "元素池", "墓地" };
            foreach (var side in new[] { "己方", "对方", "双方" })
                foreach (var zone in zones)
                    regionTokens.Add(side + zone);

            // token 数由词表派生（4 + 3×6 = 22），与 TargetRegionRules.Count 双向核对——不再写死
            int expected = regionTokens.Count;
            Check("1", TargetRegionRules.Count == expected, $"区域词表行数 {TargetRegionRules.Count} ≠ {expected}");
            Check("1", regionTokens.Distinct().Count() == expected, "真相表存在重复 token");
            foreach (var token in regionTokens)
            {
                bool ok = TargetRegionRules.TryParse(token, out var region);
                Check("1", ok, $"TryParse('{token}') 失败（词表缺 token）");
                if (ok) Check("1", TargetRegionRules.ZhNameOf(region) == token, $"ZhNameOf({region}) 往返失败");
            }

            var regions = Enum.GetValues(typeof(TargetRegion)).Cast<TargetRegion>().ToList();
            Check("1", regions.Count == expected, $"枚举成员数 {regions.Count} ≠ {expected}");
            foreach (var side in new[] { RegionSide.Own, RegionSide.Opposing, RegionSide.Both })
                foreach (var zone in new[] { Zone.Battlefield, Zone.Hand, Zone.Deck, Zone.Exile, Zone.ElementPool, Zone.Graveyard })
                {
                    int hit = regions.Count(r => TargetRegionRules.ZoneOf(r) == zone && TargetRegionRules.SideOf(r) == side);
                    Check("1", hit == 1, $"侧别 {side} × 区域 {zone} 应恰 1 token（实 {hit}）");
                }

            // 场地三 token（2026-12-03）已移除：必须解析失败（墓地三 token 2026-12-26 D7 恢复合法，不再列此）。
            foreach (var bad in new[] { "己方场地", "对方场地", "双方场地" })
                Check("1", !TargetRegionRules.TryParse(bad, out _), $"已移除的 token '{bad}' 仍可解析");
        }

        // ======================================== ② 契约解析 ========================================

        private static void SectionContract()
        {
            foreach (var ok in new[]
                     {
                         "自己", "己方角色", "双方角色", "己方战场:生物", "双方战场:建筑",
                         "双方战场:生物,建筑", "己方手牌:卡", "双方除外区:奇迹", "己方元素池:卡",
                         "己方战场:生物; 对方角色", "己方墓地:生物", "双方墓地:奇迹",
                     })
                Check("2", TargetAxisRules.TryParseDomain(ok, out _), $"合法域 '{ok}' 被拒");

            foreach (var bad in new[]
                     {
                         "", "己方", "双方", "己方场地", "己方场地:建筑", "双方场地:卡",
                         "己方战场", "己方战场:", "己方角色:生物", "自己:卡", "双方发动区:卡", "坏token:卡",
                     })
                Check("2", !TargetAxisRules.TryParseDomain(bad, out _), $"非法域 '{bad}' 被接受");
        }

        // ======================================== ⑤ 全表守卫 ========================================

        private static void SectionTableGuard()
        {
            int rows = 0, auraRows = 0, bad = 0;
            foreach (var row in AtomicEffectTable.GetAll())
            {
                if (row == null) continue;
                rows++;
                var mounts = MountKindExtensions.ParseCsv(row.MountKinds);
                bool aura = mounts.Contains(MountKind.RuleAura);
                if (aura) auraRows++;
                if (string.IsNullOrEmpty(row.Domain)) continue;
                if (!TargetAxisRules.TryParseDomain(row.Domain, out _))
                {
                    bad++;
                    Of("5").FailWith($"行 {row.EnumName}（{row.HashId}）Domain 解析失败：{row.Domain}");
                }
                if (aura && !row.Domain.TrimStart().StartsWith("双方"))
                    Of("5").FailWith($"范围光环行 {row.EnumName} Domain 应恒「双方」前缀（实 {row.Domain}）");
            }
            Check("5", rows > 100, $"表行数 {rows} 过少（装载异常？）");
            Check("5", auraRows == 21, $"范围光环行 {auraRows}（应 21）");
            Check("5", bad == 0, $"Domain 解析失败 {bad} 行");
        }
    }
}
