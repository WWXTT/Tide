using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 新旧蓝策略 A/B（2026-11-30 蓝预组 v4「5 地/5 费硬门槛 + 纯充盈保命」验收）：
    /// 同一套「深蓝」（潮起×12/深潭碑×8/潮落×6/寒冬×4），新版=BlueControl（5 地线+寒冬 5 费硬门槛+
    /// 纯充盈评分+新蛰伏条件），旧版=BlueControlLegacyStrategy（A/B 冻结副本=4 地+控制骨架版，
    /// 见 TideSim/BlueControlLegacyStrategy.cs）。**每个 seed 两局**：新先手 vs 旧后手 + 旧先手 vs 新后手
    /// ——同 seed 牌序同源；--games 200 = 每边各 100 局。
    /// 事件计数（保命核心读数）：寒冬施放 / 元素充盈触发 / 潮痕碑 2 伤次数 / 潮痕碑击杀
    ///（本局被潮痕碑 2 伤命中过的对方单位死亡数——蓝无其他伤害源，近似=击杀） / 5 地到达局数。
    /// 报告落盘 Logs/TideSim_BlueWinterAB_&lt;stamp&gt;.md / .csv；退出码：有 error → 1。
    /// 统计口径：单边 100 局 CI 约 ±10pp——只报观测值，不做显著性结论。
    /// 用法：dotnet run -c Release --project TideSim -- --blue-winter-ab --games 200 --seed 20261130
    /// </summary>
    internal static class BlueWinterAbCheck
    {
        private const string WinterName = "寒冬";
        private const string TokenName = "潮痕碑";

        // ---- 单局事件累加器（每局 Play 前重置） ----
        private static bool _newIsP1;
        private static readonly Dictionary<string, SeatStats> _seat = new Dictionary<string, SeatStats>();

        private sealed class SeatStats
        {
            public int WinterPlays;         // 寒冬施放
            public int OverflowFires;       // 元素充盈触发（己方碑）
            public int MonumentDamages;     // 潮痕碑 2 伤次数（含打脸）
            public int MonumentUnitHits;    // 潮痕碑 2 伤命中对方单位的次数（削场读数）
            public int MonumentKills;       // 潮痕碑击杀（本局被本方潮痕碑命中过的对方单位死亡数）
            public bool Reached5Lands;      // 本局到过 5 地
            public readonly HashSet<Card> MonumentHitUnits = new HashSet<Card>();  // 被本方潮痕碑命中过的对方单位
        }

        public static int Run(int games, int seed, int maxTurns, bool detail)
        {
            if (games < 2) { Console.WriteLine("--games 必须 ≥2（每 seed 两局，新旧各半）"); return 2; }
            int perSeat = games / 2; // 每 seed 两局 → 每边局数 = games/2（奇数截断）

            Console.WriteLine($"[blue-winter-ab] 新旧蓝策略 A/B：{perSeat} 个 seed × 2 局 = {perSeat * 2} 局；" +
                              $"seed 基数 {seed}；回合上限 {maxTurns}");
            var all = CardCatalog.LoadAll();
            Console.WriteLine($"[blue-winter-ab] 卡表={all?.Count ?? 0} 张；后手临时护甲={GameCore.SecondPlayerArmorBonus}");

            var newDeck = DeckSim.LoadDeck("深蓝");
            var oldDeck = DeckSim.LoadDeck("深蓝");
            if (newDeck == null || oldDeck == null) return 1;
            newDeck.Name = "深蓝（v4 硬门槛）";
            oldDeck.Name = "深蓝·旧版";
            oldDeck.Strategy = new BlueControlLegacyStrategy();

            var rows = new List<AbRow>();
            var onPlay = new Action<CardPlayEvent>(OnPlay);
            var onKeyword = new Action<KeywordAppliedEvent>(OnKeyword);
            var onDamage = new Action<AtomicDamageEvent>(OnDamage);
            var onLandAdd = new Action<ElementPoolAddEvent>(OnLandAdd);
            EventManager.Instance.Subscribe(onPlay);
            EventManager.Instance.Subscribe(onKeyword);
            EventManager.Instance.Subscribe(onDamage);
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
                        var core = GameCore.Instance;
                        int life1 = core?.Player1?.Life ?? -1;
                        int life2 = core?.Player2?.Life ?? -1;
                        var newStats = Snapshot("new");
                        var oldStats = Snapshot("old");
                        // 局终击杀对账（活体单位死亡无单一事件——hunt 先例同款快照差集口径）：
                        // 被本方潮痕碑命中过的对方单位 ∩ 对方除外区 = 击杀数（2026-12-25 定稿版：墓地移除，死亡落除外区）。
                        newStats.MonumentKills = CountKilled(core, _newIsP1 ? core.Player2 : core.Player1, newStats.MonumentHitUnits);
                        oldStats.MonumentKills = CountKilled(core, _newIsP1 ? core.Player1 : core.Player2, oldStats.MonumentHitUnits);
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
                            New = newStats,
                            Old = oldStats,
                            NewFinalLife = _newIsP1 ? life1 : life2,
                            OldFinalLife = _newIsP1 ? life2 : life1,
                        });
                        Console.WriteLine($"[blue-winter-ab] seed={gameSeed} {rows[^1].Phase} " +
                                          $"{Describe(rows[^1])}");
                    }
                }
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onPlay);
                EventManager.Instance.Unsubscribe(onKeyword);
                EventManager.Instance.Unsubscribe(onDamage);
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

        private static string SideOfCard(Card c)
            => SideOf(c?.GetController() ?? c?.GetOwner());

        private static bool IsWinter(Card c) => c is IHasName n && n.CardName == WinterName;
        private static bool IsToken(Card c) => c is IHasName n && n.CardName == TokenName;

        private static void OnPlay(CardPlayEvent e)
        {
            if (e?.Player == null || !IsWinter(e.PlayedCard)) return;
            var st = StatsOf(e.Player);
            if (st == null) return;
            st.WinterPlays++;
        }

        private static void OnKeyword(KeywordAppliedEvent e)
        {
            // 元素充盈播报：Target=触发碑——归到碑控制者侧（充盈评估只看施放者本人场上的碑）。
            if (e == null || e.Keyword != "元素充盈") return;
            var card = e.Target as Card;
            if (card == null) return;
            var st = StatsOf(card.GetController() ?? card.GetOwner());
            if (st == null) return;
            st.OverflowFires++;
        }

        private static void OnDamage(AtomicDamageEvent e)
        {
            if (e?.Source == null || !(e.Source is Card src) || !IsToken(src)) return;
            var st = StatsOf(src.GetController() ?? src.GetOwner());
            if (st == null) return;
            st.MonumentDamages++;
            if (e.Target is Card unit && unit.IsLivingUnit())
            {
                st.MonumentUnitHits++;
                st.MonumentHitUnits.Add(unit);
            }
        }

        private static void OnLandAdd(ElementPoolAddEvent e)
        {
            if (e?.Player == null) return;
            var st = StatsOf(e.Player);
            if (st == null) return;
            int count = GameCore.Instance.ElementPool.GetPool(e.Player).PooledCards.Count;
            if (count >= 5) st.Reached5Lands = true;   // 5 地到达（v4 地线；旧策略停 4 永不触达）
        }

        /// <summary>局终击杀对账：hit 集合（被本方潮痕碑命中过的对方单位）里已进对方除外区的张数。
        /// 活体单位死亡无单一发布事件（MarkLethal 挂起+SBA 消费）——按除外区终态对账（2026-12-25：墓地移除），
        /// 战斗补刀/溅射连带也计入（观测口径非精确归因，与 hunt 击杀侦测同思路）。</summary>
        private static int CountKilled(GameCore core, Player owner, HashSet<Card> hit)
        {
            if (core == null || owner == null || hit.Count == 0) return 0;
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(owner, Zone.Exile) ?? new List<Card>())
                if (c != null && hit.Contains(c)) n++;
            return n;
        }

        private static SeatStats Snapshot(string side) => _seat.TryGetValue(side, out var st) ? st : new SeatStats();

        // ======================================== 报告 ========================================

        private sealed class AbRow
        {
            public int Seed;
            public string Phase;           // new-first / new-second
            public string Result;          // seat1/seat2/draw/unfinished/error（seat1=P1 胜）
            public string WinnerStrategy;  // blue / blue-legacy / ""
            public int Turns;
            public string Reason;
            public string Error;
            public SeatStats New, Old;
            public int NewFinalLife, OldFinalLife;
        }

        private static string Describe(AbRow r)
        {
            return r.Result switch
            {
                "error" => $"异常：{r.Error}",
                "draw" => $"平局（{r.Reason}，{r.Turns} 回合）",
                "unfinished" => $"未完（{r.Reason}，{r.Turns} 回合）",
                _ => $"{(r.WinnerStrategy == "blue" ? "新" : r.WinnerStrategy == "blue-legacy" ? "旧" : "?")} 胜（{r.Reason}，{r.Turns} 回合）",
            };
        }

        private sealed class Totals
        {
            public int Games, Wins, Losses, Draws, Unfinished, Errors;
            public int WinterPlays, OverflowFires, MonumentDamages, MonumentUnitHits, MonumentKills, Reach5;
            public int SumTurns, SumLife, LifeRows;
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
                else if (side == "new" ? r.WinnerStrategy == "blue" : r.WinnerStrategy == "blue-legacy") t.Wins++;
                else t.Losses++;
                var st = side == "new" ? r.New : r.Old;
                t.WinterPlays += st.WinterPlays;
                t.OverflowFires += st.OverflowFires;
                t.MonumentDamages += st.MonumentDamages;
                t.MonumentUnitHits += st.MonumentUnitHits;
                t.MonumentKills += st.MonumentKills;
                if (st.Reached5Lands) t.Reach5++;
                t.SumTurns += r.Turns;
                t.SumLife += side == "new" ? r.NewFinalLife : r.OldFinalLife;
                t.LifeRows++;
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
            md.AppendLine($"# 新旧蓝策略 A/B（TideSim --blue-winter-ab，{DateTime.Now:yyyy-MM-dd HH:mm}）");
            md.AppendLine();
            md.AppendLine($"口径：同一套「深蓝」（潮起×12/深潭碑×8/潮落×6/寒冬×4，卡数据不改）；" +
                          $"新=BlueControl（2026-11-30 v4：5 地线+寒冬 5 费硬门槛+纯充盈评分+新蛰伏条件），" +
                          $"旧=BlueControlLegacyStrategy（A/B 冻结副本=4 地+控制骨架版）；每 seed 两局（新先手/新后手），" +
                          $"seed 基数 {seed}，共 {rows.Count} 局；回合上限同 --max-turns；后手临时护甲 {GameCore.SecondPlayerArmorBonus}。" +
                          $"单边 100 局 CI 约 ±10pp——只报观测值。");
            md.AppendLine();
            md.AppendLine("## 总表");
            md.AppendLine("| 策略 | 局数 | 胜 | 负 | 平 | 未完 | 错误 | 总胜率 | 已决胜率 | 平均回合 | 终局生命均值 |");
            md.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|");
            md.AppendLine($"| 新（v4 硬门槛） | {totalNew.Games} | {totalNew.Wins} | {totalNew.Losses} | {totalNew.Draws} | {totalNew.Unfinished} | {totalNew.Errors} | {totalNew.Wins * 100.0 / totalNew.Games:0.0}% | {Rate(totalNew)} | {totalNew.SumTurns * 1.0 / Math.Max(1, totalNew.Games):0.0} | {totalNew.SumLife * 1.0 / Math.Max(1, totalNew.LifeRows):0.0} |");
            md.AppendLine($"| 旧（冻结副本） | {totalOld.Games} | {totalOld.Wins} | {totalOld.Losses} | {totalOld.Draws} | {totalOld.Unfinished} | {totalOld.Errors} | {totalOld.Wins * 100.0 / totalOld.Games:0.0}% | {Rate(totalOld)} | {totalOld.SumTurns * 1.0 / Math.Max(1, totalOld.Games):0.0} | {totalOld.SumLife * 1.0 / Math.Max(1, totalOld.LifeRows):0.0} |");
            md.AppendLine();
            md.AppendLine("## 先手 / 后手（新视角）");
            md.AppendLine("| 新的座位 | 局数 | 新胜 | 新负 | 平 | 未完 | 错误 | 已决胜率 |");
            md.AppendLine("|---|---|---|---|---|---|---|---|");
            md.AppendLine($"| 新先手 | {newFirst.Games} | {newFirst.Wins} | {newFirst.Losses} | {newFirst.Draws} | {newFirst.Unfinished} | {newFirst.Errors} | {Rate(newFirst)} |");
            md.AppendLine($"| 新后手 | {newSecond.Games} | {newSecond.Wins} | {newSecond.Losses} | {newSecond.Draws} | {newSecond.Unfinished} | {newSecond.Errors} | {Rate(newSecond)} |");
            md.AppendLine();
            md.AppendLine("## 触发计数（保命核心读数）");
            md.AppendLine("| 策略 | 寒冬施放 | 元素充盈触发 | 潮痕碑 2 伤 | └ 命中单位 | 潮痕碑击杀 | 5 地到达局数 |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            md.AppendLine($"| 新 | {totalNew.WinterPlays} | {totalNew.OverflowFires} | {totalNew.MonumentDamages} | {totalNew.MonumentUnitHits} | {totalNew.MonumentKills} | {totalNew.Reach5} |");
            md.AppendLine($"| 旧 | {totalOld.WinterPlays} | {totalOld.OverflowFires} | {totalOld.MonumentDamages} | {totalOld.MonumentUnitHits} | {totalOld.MonumentKills} | {totalOld.Reach5} |");
            md.AppendLine();
            md.AppendLine("「潮痕碑击杀」=局终对账：本局被本方潮痕碑 2 伤命中过的对方单位中已进对方除外区的张数" +
                          "（活体单位死亡无单一事件，除外区终态口径——2026-12-25 墓地移除；战斗补刀也计入——观测值非精确归因）；" +
                          "**蓝蓝镜像局双方均无生物，「命中单位/击杀」恒 0**——潮痕碑 2 伤主序落在**对方碑**" +
                          "（OrderDamageTargets 解场序：打碎对方引擎）与对方脸；「5 地到达」=v4 地线信号，旧策略 4 地停手永不触达。");
            md.AppendLine();
            md.AppendLine("## 逐局");
            md.AppendLine("| seed | 局 | 胜者策略 | 结果 | 回合 | 新:寒冬/充盈/碑伤/碑杀/5地 | 旧:寒冬/充盈/碑伤/碑杀/5地 |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var r in rows)
                md.AppendLine($"| {r.Seed} | {(r.Phase == "new-first" ? "新先手" : "新后手")} | " +
                              $"{(r.WinnerStrategy == "blue" ? "新" : r.WinnerStrategy == "blue-legacy" ? "旧" : "-")} | " +
                              $"{(r.Result == "error" ? $"异常:{r.Error}" : r.Result)} | {r.Turns} | " +
                              $"{r.New.WinterPlays}/{r.New.OverflowFires}/{r.New.MonumentDamages}/{r.New.MonumentKills}/{(r.New.Reached5Lands ? 1 : 0)} | " +
                              $"{r.Old.WinterPlays}/{r.Old.OverflowFires}/{r.Old.MonumentDamages}/{r.Old.MonumentKills}/{(r.Old.Reached5Lands ? 1 : 0)} |");

            string mdPath = Path.Combine(logsDir, $"TideSim_BlueWinterAB_{stamp}.md");
            File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));

            var csv = new StringBuilder();
            csv.AppendLine("seed,phase,result,winner_strategy,turns,reason," +
                           "new_winter,new_overflow,new_mon_dmg,new_mon_unit,new_mon_kill,new_reach5,new_life," +
                           "old_winter,old_overflow,old_mon_dmg,old_mon_unit,old_mon_kill,old_reach5,old_life,error");
            foreach (var r in rows)
                csv.AppendLine($"{r.Seed},{r.Phase},{r.Result},{r.WinnerStrategy},{r.Turns},{r.Reason}," +
                               $"{r.New.WinterPlays},{r.New.OverflowFires},{r.New.MonumentDamages},{r.New.MonumentUnitHits},{r.New.MonumentKills},{(r.New.Reached5Lands ? 1 : 0)},{r.NewFinalLife}," +
                               $"{r.Old.WinterPlays},{r.Old.OverflowFires},{r.Old.MonumentDamages},{r.Old.MonumentUnitHits},{r.Old.MonumentKills},{(r.Old.Reached5Lands ? 1 : 0)},{r.OldFinalLife}," +
                               $"{r.Error ?? ""}");
            string csvPath = Path.Combine(logsDir, $"TideSim_BlueWinterAB_{stamp}.csv");
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));

            Console.WriteLine();
            Console.WriteLine($"[blue-winter-ab] 总表：新 {totalNew.Wins} 胜 {totalNew.Losses} 负（总胜率 {totalNew.Wins * 100.0 / totalNew.Games:0.0}%，已决胜率 {Rate(totalNew)}）；" +
                              $"旧 {totalOld.Wins} 胜 {totalOld.Losses} 负");
            Console.WriteLine($"[blue-winter-ab] 新先手 {Rate(newFirst)}；新后手 {Rate(newSecond)}");
            Console.WriteLine($"[blue-winter-ab] 触发计数（新/旧）：寒冬 {totalNew.WinterPlays}/{totalOld.WinterPlays}，" +
                              $"充盈 {totalNew.OverflowFires}/{totalOld.OverflowFires}，潮痕碑伤 {totalNew.MonumentDamages}/{totalOld.MonumentDamages}，" +
                              $"潮痕碑杀 {totalNew.MonumentKills}/{totalOld.MonumentKills}，5 地到达 {totalNew.Reach5}/{totalOld.Reach5}");
            Console.WriteLine($"[blue-winter-ab] 报告：{mdPath}");
            Console.WriteLine($"[blue-winter-ab] 明细：{csvPath}");
        }
    }
}
