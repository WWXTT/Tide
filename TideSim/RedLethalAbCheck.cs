using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CardCore;
using CardCore.AI;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 新旧红策略 A/B（2026-11-30 红预组改版验收；2026-12-04 起新版含先手 T1 不进攻）：同一套
    /// 「红·快攻」（火灵攻/守×5+火苗×10+血偿×10，炸弹已出组），新版=RedAggro（战后血偿 5 点收尾
    /// + 先手 T1 只铺场不进攻），旧版=RedAggroLegacyStrategy（A/B 冻结副本，无 T1 闸，
    /// 见 TideSim/RedAggroLegacyStrategy.cs）。**每个 seed 两局**：新先手 vs 旧后手 + 旧先手 vs 新后手
    /// ——同 seed 牌序同源；--games 200 = 每边各 100 局。注意：新版差异自 2026-12-04 起不止收尾一项，
    /// 红镜读数会被 T1 闸主导（红镜 P1 24.5%→69.0%，见 docs/预组改造方案.md §2）。
    /// 事件计数：血偿打出 / 同回合双血偿 / 第 4、5 块地入池 / 攻击后血偿（按座位+回合）。
    /// 报告落盘 Logs/TideSim_RedLethalAB_&lt;stamp&gt;.md / .csv；退出码：有 error → 1。
    /// 统计口径：单边 100 局 CI 约 ±10pp——只报观测值，不做显著性结论。
    /// 用法：dotnet run -c Release --project TideSim -- --red-lethal-ab --games 200 --seed 20261130
    /// </summary>
    internal static class RedLethalAbCheck
    {
        private const string BloodName = "血偿";

        // ---- 单局事件累加器（每局 Play 前重置） ----
        private static bool _newIsP1;
        private static readonly Dictionary<string, SeatStats> _seat = new Dictionary<string, SeatStats>();

        private sealed class SeatStats
        {
            public int BloodPlays;          // 血偿打出（含响应窗出牌）
            public int DoubleBloodTurns;    // 同回合打出 ≥2 张血偿的回合数
            public int Lands4, Lands5;      // 第 4 / 第 5 块地入池
            public int AfterAttackBloods;   // 攻击宣言之后（同座位同回合）打出的血偿
            public readonly HashSet<string> BloodTurns = new HashSet<string>();     // 座位|回合 → 已出 ≥1 张血偿
            public readonly HashSet<string> SawAttack = new HashSet<string>();      // 座位|回合 → 攻击后标志
        }

        public static int Run(int games, int seed, int maxTurns, bool detail)
        {
            if (games < 2) { Console.WriteLine("--games 必须 ≥2（每 seed 两局，新旧各半）"); return 2; }
            int perSeat = games / 2; // 每 seed 两局 → 每边局数 = games/2（奇数截断）

            Console.WriteLine($"[red-lethal-ab] 新旧红策略 A/B：{perSeat} 个 seed × 2 局 = {perSeat * 2} 局；" +
                              $"seed 基数 {seed}；回合上限 {maxTurns}");
            var all = CardCatalog.LoadAll();
            Console.WriteLine($"[red-lethal-ab] 卡表={all?.Count ?? 0} 张；后手临时护甲={GameCore.SecondPlayerTempArmorBonus}");

            var newDeck = DeckSim.LoadDeck("红·快攻");
            var oldDeck = DeckSim.LoadDeck("红·快攻");
            if (newDeck == null || oldDeck == null) return 1;
            newDeck.Name = "红·快攻（新收尾）";
            oldDeck.Name = "红·快攻·旧版";
            oldDeck.Strategy = new RedAggroLegacyStrategy();

            var rows = new List<AbRow>();
            var onPlay = new Action<CardPlayEvent>(OnPlay);
            var onAttack = new Action<AttackDeclarationEvent>(OnAttack);
            var onLandAdd = new Action<ElementPoolAddEvent>(OnLandAdd);
            EventManager.Instance.Subscribe(onPlay);
            EventManager.Instance.Subscribe(onAttack);
            EventManager.Instance.Subscribe(onLandAdd);
            try
            {
                for (int s = 0; s < perSeat; s++)
                {
                    int gameSeed = seed + s;
                    // ① 新先手（新=P1）② 新后手（旧=P1）——同 seed 两局牌序同源
                    foreach (bool newFirst in new[] { true, false })
                    {
                        ResetSeat();
                        _newIsP1 = newFirst;
                        var r = DeckSim.Play(newFirst ? newDeck : oldDeck, newFirst ? oldDeck : newDeck,
                            aIsP1: true, gameSeed, maxTurns, detail);
                        rows.Add(new AbRow
                        {
                            Seed = gameSeed,
                            Phase = newFirst ? "new-first" : "new-second",
                            Result = r.Result,
                            WinnerStrategy = r.Result == "seat1" ? r.Strategy1
                                          : r.Result == "seat2" ? r.Strategy2 : "",
                            Turns = r.Turns,
                            Reason = r.Reason,
                            Error = r.Error,
                            New = Snapshot("new"),
                            Old = Snapshot("old"),
                        });
                        Console.WriteLine($"[red-lethal-ab] seed={gameSeed} {rows[^1].Phase} " +
                                          $"{Describe(rows[^1])}");
                    }
                }
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onPlay);
                EventManager.Instance.Unsubscribe(onAttack);
                EventManager.Instance.Unsubscribe(onLandAdd);
            }

            WriteReports(rows, seed, perSeat);
            return rows.Any(x => x.Result == "error") ? 1 : 0;
        }

        // ======================================== 事件计数 ========================================

        private static void ResetSeat()
        {
            _seat["new"] = new SeatStats();
            _seat["old"] = new SeatStats();
        }

        private static SeatStats StatsOf(Player p)
        {
            string side = SideOf(p);
            return side != null && _seat.TryGetValue(side, out var st) ? st : null;
        }

        private static string SideOf(Player p)
        {
            var core = GameCore.Instance;
            if (core == null || p == null) return null;
            if (ReferenceEquals(p, core.Player1)) return _newIsP1 ? "new" : "old";
            if (ReferenceEquals(p, core.Player2)) return _newIsP1 ? "old" : "new";
            return null;
        }

        private static (SeatStats st, string turnKey) KeyOf(Player p)
        {
            var st = StatsOf(p);
            int turn = GameCore.Instance?.TurnEngine?.TurnNumber ?? 0;
            return (st, $"{SideOf(p)}|{turn}");
        }

        private static bool IsBlood(Card c) => c is IHasName n && n.CardName == BloodName;

        private static void OnPlay(CardPlayEvent e)
        {
            if (e?.Player == null || !IsBlood(e.PlayedCard)) return;
            var (st, key) = KeyOf(e.Player);
            if (st == null) return;
            st.BloodPlays++;
            if (st.BloodTurns.Contains(key)) st.DoubleBloodTurns++;
            else st.BloodTurns.Add(key);
            if (st.SawAttack.Contains(key)) st.AfterAttackBloods++; // 攻击宣言后（同座位同回合）的血偿=收尾口径
        }

        private static void OnAttack(AttackDeclarationEvent e)
        {
            if (e?.AttackingPlayer == null) return;
            var (st, key) = KeyOf(e.AttackingPlayer);
            if (st == null) return;
            st.SawAttack.Add(key);
        }

        private static void OnLandAdd(ElementPoolAddEvent e)
        {
            if (e?.Player == null) return;
            var st = StatsOf(e.Player);
            if (st == null) return;
            int count = GameCore.Instance.ElementPool.GetPool(e.Player).PooledCards.Count;
            if (count == 4) st.Lands4++;   // 第 4 块地入池（越过红停手线 3——收尾资源反问的信号）
            else if (count == 5) st.Lands5++;
        }

        private static SeatStats Snapshot(string side) => _seat.TryGetValue(side, out var st) ? st : new SeatStats();

        // ======================================== 报告 ========================================

        private sealed class AbRow
        {
            public int Seed;
            public string Phase;           // new-first / new-second
            public string Result;          // seat1/seat2/draw/unfinished/error（seat1=P1 胜）
            public string WinnerStrategy;  // red / red-legacy / ""
            public int Turns;
            public string Reason;
            public string Error;
            public SeatStats New, Old;
        }

        private static string Describe(AbRow r)
        {
            return r.Result switch
            {
                "error" => $"异常：{r.Error}",
                "draw" => $"平局（{r.Reason}，{r.Turns} 回合）",
                "unfinished" => $"未完（{r.Reason}，{r.Turns} 回合）",
                _ => $"{(r.WinnerStrategy == "red" ? "新" : r.WinnerStrategy == "red-legacy" ? "旧" : "?")} 胜（{r.Reason}，{r.Turns} 回合）",
            };
        }

        private sealed class Totals
        {
            public int Games, Wins, Losses, Draws, Unfinished, Errors;
            public int BloodPlays, DoubleBlood, Lands4, Lands5, AfterAttack;
        }

        private static Totals Sum(IEnumerable<AbRow> rows, string side)
        {
            var t = new Totals();
            foreach (var r in rows)
            {
                t.Games++;
                if (r.Result == "error") t.Errors++;
                else if (r.Result == "draw") t.Draws++;
                else if (r.Result == "unfinished") t.Unfinished++;
                else if (side == "new" ? r.WinnerStrategy == "red" : r.WinnerStrategy == "red-legacy") t.Wins++;
                else t.Losses++;
                var st = side == "new" ? r.New : r.Old;
                t.BloodPlays += st.BloodPlays;
                t.DoubleBlood += st.DoubleBloodTurns;
                t.Lands4 += st.Lands4;
                t.Lands5 += st.Lands5;
                t.AfterAttack += st.AfterAttackBloods;
            }
            return t;
        }

        private static string Rate(Totals t)
        {
            int decided = t.Wins + t.Losses;
            return decided > 0 ? $"{t.Wins * 100.0 / decided:0.0}%（{t.Wins}/{decided} 已决胜）" : "-";
        }

        private static void WriteReports(List<AbRow> rows, int seed, int perSeat)
        {
            string logsDir = Path.GetFullPath(Path.Combine(TidePaths.DataPath, "..", "Logs"));
            Directory.CreateDirectory(logsDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            var totalNew = Sum(rows, "new");
            var totalOld = Sum(rows, "old");
            var newFirst = Sum(rows.Where(r => r.Phase == "new-first"), "new");
            var newSecond = Sum(rows.Where(r => r.Phase == "new-second"), "new");

            var md = new StringBuilder();
            md.AppendLine($"# 新旧红策略 A/B（TideSim --red-lethal-ab，{DateTime.Now:yyyy-MM-dd HH:mm}）");
            md.AppendLine();
            md.AppendLine($"口径：同一套「红·快攻」（炸弹已出组）；新=RedAggro（战后血偿 5 点收尾 + 先手 T1 不进攻），" +
                          $"旧=RedAggroLegacyStrategy（A/B 冻结副本，无 T1 闸、炸弹分支为死代码）；每 seed 两局（新先手/新后手），" +
                          $"seed 基数 {seed}，共 {rows.Count} 局；回合上限同 --max-turns；后手临时护甲 {GameCore.SecondPlayerTempArmorBonus}。" +
                          $"单边 100 局 CI 约 ±10pp——只报观测值；红镜差异自 2026-12-04 起主要由 T1 闸贡献。");
            md.AppendLine();
            md.AppendLine("## 总表");
            md.AppendLine("| 策略 | 局数 | 胜 | 负 | 平 | 未完 | 错误 | 总胜率 | 已决胜率 |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|");
            md.AppendLine($"| 新（战后收尾） | {totalNew.Games} | {totalNew.Wins} | {totalNew.Losses} | {totalNew.Draws} | {totalNew.Unfinished} | {totalNew.Errors} | {totalNew.Wins * 100.0 / totalNew.Games:0.0}% | {Rate(totalNew)} |");
            md.AppendLine($"| 旧（冻结副本） | {totalOld.Games} | {totalOld.Wins} | {totalOld.Losses} | {totalOld.Draws} | {totalOld.Unfinished} | {totalOld.Errors} | {totalOld.Wins * 100.0 / totalOld.Games:0.0}% | {Rate(totalOld)} |");
            md.AppendLine();
            md.AppendLine("## 先手 / 后手（新视角）");
            md.AppendLine("| 新的座位 | 局数 | 新胜 | 新负 | 平 | 未完 | 错误 | 已决胜率 |");
            md.AppendLine("|---|---|---|---|---|---|---|---|");
            md.AppendLine($"| 新先手 | {newFirst.Games} | {newFirst.Wins} | {newFirst.Losses} | {newFirst.Draws} | {newFirst.Unfinished} | {newFirst.Errors} | {Rate(newFirst)} |");
            md.AppendLine($"| 新后手 | {newSecond.Games} | {newSecond.Wins} | {newSecond.Losses} | {newSecond.Draws} | {newSecond.Unfinished} | {newSecond.Errors} | {Rate(newSecond)} |");
            md.AppendLine();
            md.AppendLine("## 触发计数");
            md.AppendLine("| 策略 | 血偿打出 | 同回合双血偿(回合数) | 第4地入池 | 第5地入池 | 攻击后血偿 |");
            md.AppendLine("|---|---|---|---|---|---|");
            md.AppendLine($"| 新 | {totalNew.BloodPlays} | {totalNew.DoubleBlood} | {totalNew.Lands4} | {totalNew.Lands5} | {totalNew.AfterAttack} |");
            md.AppendLine($"| 旧 | {totalOld.BloodPlays} | {totalOld.DoubleBlood} | {totalOld.Lands4} | {totalOld.Lands5} | {totalOld.AfterAttack} |");
            md.AppendLine();
            md.AppendLine("「攻击后血偿」= 同座位同回合内、攻击宣言之后打出的血偿（新策略收尾口径的行为签名）；" +
                          "第 4/5 地=越过红停手线 3 的入池（收尾资源反问的信号，旧策略主阶段不放第 4 块地）。");
            md.AppendLine();
            md.AppendLine("## 逐局");
            md.AppendLine("| seed | 局 | 胜者策略 | 结果 | 回合 | 新:血偿/双/4地/5地/攻后 | 旧:血偿/双/4地/5地/攻后 |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var r in rows)
                md.AppendLine($"| {r.Seed} | {(r.Phase == "new-first" ? "新先手" : "新后手")} | " +
                              $"{(r.WinnerStrategy == "red" ? "新" : r.WinnerStrategy == "red-legacy" ? "旧" : "-")} | " +
                              $"{(r.Result == "error" ? $"异常:{r.Error}" : r.Result)} | {r.Turns} | " +
                              $"{r.New.BloodPlays}/{r.New.DoubleBloodTurns}/{r.New.Lands4}/{r.New.Lands5}/{r.New.AfterAttackBloods} | " +
                              $"{r.Old.BloodPlays}/{r.Old.DoubleBloodTurns}/{r.Old.Lands4}/{r.Old.Lands5}/{r.Old.AfterAttackBloods} |");

            string mdPath = Path.Combine(logsDir, $"TideSim_RedLethalAB_{stamp}.md");
            File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));

            var csv = new StringBuilder();
            csv.AppendLine("seed,phase,result,winner_strategy,turns,reason," +
                           "new_blood,new_double,new_land4,new_land5,new_after_attack," +
                           "old_blood,old_double,old_land4,old_land5,old_after_attack,error");
            foreach (var r in rows)
                csv.AppendLine($"{r.Seed},{r.Phase},{r.Result},{r.WinnerStrategy},{r.Turns},{r.Reason}," +
                               $"{r.New.BloodPlays},{r.New.DoubleBloodTurns},{r.New.Lands4},{r.New.Lands5},{r.New.AfterAttackBloods}," +
                               $"{r.Old.BloodPlays},{r.Old.DoubleBloodTurns},{r.Old.Lands4},{r.Old.Lands5},{r.Old.AfterAttackBloods}," +
                               $"{r.Error ?? ""}");
            string csvPath = Path.Combine(logsDir, $"TideSim_RedLethalAB_{stamp}.csv");
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));

            Console.WriteLine();
            Console.WriteLine($"[red-lethal-ab] 总表：新 {totalNew.Wins} 胜 {totalNew.Losses} 负（总胜率 {totalNew.Wins * 100.0 / totalNew.Games:0.0}%，已决胜率 {Rate(totalNew)}）；" +
                              $"旧 {totalOld.Wins} 胜 {totalOld.Losses} 负");
            Console.WriteLine($"[red-lethal-ab] 新先手 {Rate(newFirst)}；新后手 {Rate(newSecond)}");
            Console.WriteLine($"[red-lethal-ab] 触发计数（新/旧）：血偿 {totalNew.BloodPlays}/{totalOld.BloodPlays}，" +
                              $"双血偿回合 {totalNew.DoubleBlood}/{totalOld.DoubleBlood}，第4地 {totalNew.Lands4}/{totalOld.Lands4}，" +
                              $"第5地 {totalNew.Lands5}/{totalOld.Lands5}，攻击后血偿 {totalNew.AfterAttack}/{totalOld.AfterAttack}");
            Console.WriteLine($"[red-lethal-ab] 报告：{mdPath}");
            Console.WriteLine($"[red-lethal-ab] 明细：{csvPath}");
        }
    }
}
