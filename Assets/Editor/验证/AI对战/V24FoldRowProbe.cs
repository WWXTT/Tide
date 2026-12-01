using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using CardCore;
using CardCore.AI.NeuralEnv;
using SynergyUI;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor.Tests
{
    /// <summary>v24 P2 折叠行数探针（2026-12-01，验收补件）：**绿·慢速真实预组卡组**在决策点的
    /// PlayLand 行数对照取证——v23=全逐张（每张可作地卡 × 每锁色一行）、v24=keep 逐张 + 每色 macro。
    /// 双树可编译（v23 基线 / v24 当前）：不引用 GreenPlan/GreenOptionExecutor——keep 信息经反射读取
    /// （基线无该类型时打印 skip）；PickMode 自 v22 起两树同义（3=v24 macro 标记，基线恒 0/1/2）。
    /// 入口：Unity batchmode -executeMethod CardCore.Editor.Tests.V24FoldRowProbe.Main（结果走 stdout）。
    /// 两个盘面：A=T1 自然开抽（真实起手）；B=T1 整备手（2 精灵+1 沃土+1 归根+4 杂——keep 段确定性口径）。</summary>
    public static class V24FoldRowProbe
    {
        public static void Main()
        {
            var sb = new StringBuilder();
            try { sb.Append(RunProbe()); }
            catch (Exception ex)
            {
                sb.Append("[V24FoldRowProbe] 异常：").Append(ex.GetType().Name).Append(": ").Append(ex.Message)
                  .Append("\n").Append(ex.StackTrace);
            }
            Console.WriteLine(sb.ToString());
            EditorApplication.Exit(0);
        }

        private static string RunProbe()
        {
            var themes = BattleDeckSources.ThemeDecks();
            var green = themes.FirstOrDefault(t => t.key == "green").deck;
            var red = themes.FirstOrDefault(t => t.key == "red").deck;
            if (green == null || green.Count == 0 || red == null || red.Count == 0)
                return "[V24FoldRowProbe] 预组缺失（green/red）\n";
            var core = GameCore.Instance;
            core.InitGame(CardLoader.BuildDeck(green, 1), CardLoader.BuildDeck(red, 1),
                skillCardId1: "C_AC7FC01F", rngSeed: 20261202);
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            var sb = new StringBuilder();
            sb.Append("[V24FoldRowProbe] 绿·慢速预组（").Append(green.Count).Append(" 张）vs 红·快攻；T1 先手决策点\n");

            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                AdvanceMain(core, p1);
                var zm = core.ZoneManager;

                // ---- 盘面 A：自然开抽 ----
                sb.Append(DescribeState("A 自然开抽", core, p1, zm));

                // ---- 盘面 B：整备手（keep 段确定口径）----
                foreach (var extra in zm.GetCards(p1, Zone.Hand).ToList())
                    zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                TakeN(zm, p1, "小精灵", 2);
                TakeN(zm, p1, "沃土", 1);
                TakeN(zm, p1, "归根", 1);
                TakeN(zm, p1, "系命者 阿格洛斯", 1);
                TakeN(zm, p1, "萌芽", 0); // 现卡组无（历史卡名）——占位说明杂牌从 deck 顶补
                // 杂牌：从牌库顶直接补 3 张（不挑名——真实分布里多为精灵/沃土余册）
                for (int i = 0; i < 3; i++)
                {
                    var d = zm.GetCards(p1, Zone.Deck).FirstOrDefault();
                    if (d != null) zm.MoveCard(d, p1, Zone.Deck, Zone.Hand);
                }
                sb.Append(DescribeState("B 整备手", core, p1, zm));
            }
            return sb.ToString();
        }

        private static void TakeN(ZoneManager zm, Player p, string name, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var c = zm.GetCards(p, Zone.Deck).FirstOrDefault(x => (x as CardWrapper)?.GetData()?.CardName == name);
                if (c == null) break;
                zm.MoveCard(c, p, Zone.Deck, Zone.Hand);
            }
        }

        /// <summary>枚举一次并打印 PlayLand 行构成（总数/逐张/macro/[8] 直方图）+ 手牌构成 + keep（反射）。</summary>
        private static string DescribeState(string tag, GameCore core, Player p1, ZoneManager zm)
        {
            var lae = new LegalActionEnumerator();
            lae.Enumerate(core, p1);
            var land = lae.Actions.Where(a => a.Type == TideActionType.PlayLand).ToList();
            int perCard = land.Count(a => a.PickMode != 3);
            int macro = land.Count(a => a.PickMode == 3);
            int all = lae.Actions.Count;

            // [8] 严重度直方图（v24；基线恒 -1 → 全落 -1 桶）
            var hist = new Dictionary<int, int>();
            foreach (var a in land)
            {
                int b = lae.Actions.IndexOf(a) * TideObservation.NAction + 8;
                int sev = Mathf.RoundToInt(b < lae.Features.Length ? lae.Features[b] : -1f);
                hist[sev] = hist.TryGetValue(sev, out var v) ? v + 1 : 1;
            }

            var handNames = string.Join("+", zm.GetCards(p1, Zone.Hand)
                .Where(c => c != null)
                .GroupBy(c => (c as CardWrapper)?.GetData()?.CardName ?? "?")
                .Select(g => g.Key + "×" + g.Count()).ToArray());

            // keep 反射（基线树无 GreenPlan → skip）
            string keepDesc = "skip（无 GreenPlan=v23 基线）";
            var gp = Type.GetType("CardCore.AI.GreenPlan, Tide.HotUpdate");
            if (gp != null)
            {
                var m = gp.GetMethod("BuildKeepSet", BindingFlags.Public | BindingFlags.Static);
                var keep = m?.Invoke(null, new object[] { core, p1 }) as HashSet<Card>;
                keepDesc = keep == null ? "null（非固定段）"
                    : string.Join("+", keep.Select(c => (c as CardWrapper)?.GetData()?.CardName ?? "?").ToArray());
            }

            return $"[{tag}] 全表行={all}｜PlayLand 总={land.Count}（逐张 {perCard} + macro {macro}）"
                + $"｜[8]直方图 {string.Join("/", hist.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}").ToArray())}"
                + $"\n    手牌：{handNames}｜keep：{keepDesc}\n";
        }

        /// <summary>相位推进（反射复用 LaeMultiTargetVerifier.AdvanceToMainPhase——双树同名同签名；
        /// 注意该验证器在 Assembly-CSharp-Editor（非 LAE 所在的 Tide.HotUpdate）——用本类同程序集定位）。</summary>
        private static void AdvanceMain(GameCore core, Player p1)
        {
            var t = typeof(V24FoldRowProbe).Assembly.GetType("CardCore.Editor.Tests.LaeMultiTargetVerifier");
            var m = t?.GetMethod("AdvanceToMainPhase", BindingFlags.NonPublic | BindingFlags.Static);
            if (m == null) throw new InvalidOperationException("AdvanceToMainPhase 反射失败");
            m.Invoke(null, new object[] { core, p1 });
        }
    }
}
