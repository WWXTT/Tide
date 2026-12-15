using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CardCore;
using CardCore.AI;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 绿预组「通用脚本 AI」生存实验（2026-12-07，用户委托）：
    /// **绿座位不使用专属策略 GreenRamp**，改用通用脚本 AI 的默认启发（AiStrategy.General，
    /// 即 SimpleAI 的策略无关行为）；红座位仍用红预组专属策略 RedAggro。只测绿方先手/后手
    /// 能活到第几回合，不测胜率。
    ///
    /// 口径（单源，报告里原样输出）：
    /// · **全局回合 Tx** = 绿方生命归零时所在的全局回合号（= AiDuelRunner.TotalTurns）。
    ///   绿方「活到了 T(Tx−1)、在 Tx 被打死」；Tx 越大越能活。
    /// · **绿方己方回合 k** = 死亡前完整走完的绿方回合数（k = 已结束的己方回合数）。
    ///   绿只可能死在红方回合，故绿先手 k=Tx/2、绿后手 k=(Tx−1)/2；若出现死在自己回合
    ///   （反伤/代价类，理论少见）则按实际回合行数扣 1。
    /// · 每局 Detail=true 但 Log=null：逐回合行只进 LogLines，不刷控制台；解析出的
    ///   `[turn]` 行给「绿方每个己方回合开始时的生命/池地」曲线。
    ///
    /// 与既有口径的一致性：InitGame/后手临时护甲/End→Standby 补泵/响应窗全部复用
    /// AiDuelRunner（与 TideSim DeckSim、Unity 单局同一执行器），不另写推进逻辑。
    /// </summary>
    internal static class GreenGeneralSurvival
    {
        private const string DeckGreen = "绿·慢速";
        private const string DeckRed = "红·快攻";

        /// <summary>`[turn] T7 绿·慢速 地3 血24/30 手[...]`（AiDuelRunner.LogTurnStart）。</summary>
        private static readonly Regex TurnLine =
            new Regex(@"^\[turn\] T(\d+) (.+?) 地(-?\d+) 血(-?\d+)/(-?\d+) ", RegexOptions.Compiled);
        /// <summary>`[play] T2 绿·慢速 火苗` / `[skill] T1 绿·慢速 发动技能 牺牲（第 1 次）`。</summary>
        private static readonly Regex PlayLine =
            new Regex(@"^\[play\] T(\d+) (.+?) ", RegexOptions.Compiled);
        private static readonly Regex SkillLine =
            new Regex(@"^\[skill\] T(\d+) (.+?) 发动技能", RegexOptions.Compiled);

        private sealed class GameRow
        {
            public int Seed;
            public bool GreenFirst;
            public string Outcome;      // green-win / red-win / draw / unfinished / error
            public string Reason;
            public int Tx;              // 终局全局回合号（绿方存活到 Tx−1；未完=MaxTurns）
            public int GreenLife;
            public int RedLife;
            public int GreenTurnRows;   // 绿方 `[turn]` 行数（活着的己方回合数）
            public int GreenCompletedTurns; // 死亡前完整走完的己方回合数 k
            public bool DiedInOwnTurn;
            public int GreenPlays;      // 绿方主动出牌次数（[play] 行）
            public int GreenSkillUses;  // 绿方英雄技能发动次数（[skill] 行）
            public Dictionary<string, int> GreenPlayCards = new Dictionary<string, int>(); // 出牌构成
            public List<int> OwnTurnTurns = new List<int>();   // 每个己方回合的全局回合号
            public List<int> OwnTurnLives = new List<int>();   // 每个己方回合开始时的生命
            public List<int> OwnTurnLands = new List<int>();   // 每个己方回合开始时的池地
            public string Error;
        }

        public static int Run(SimOptions o)
        {
            var green = DeckSim.LoadDeck(DeckGreen);
            var red = DeckSim.LoadDeck(DeckRed);
            if (green == null || red == null) return 1;

            // 实验自变量：绿=通用（General），红=专属（RedAggro）。覆盖 LoadDeck 的默认绑定。
            // --no-green-skill = 诊断臂：只关掉通用 AI 对绿英雄技能「牺牲」的自动发动，
            // 其余（铺地/出牌/攻击/目标排序）仍是通用行为。
            AiStrategy greenStrategy = o.NoGreenHeroSkill
                ? (AiStrategy)new GeneralNoHeroSkill()
                : AiStrategy.General;
            green.Strategy = greenStrategy;
            red.Strategy = AiStrategy.RedAggro;
            string arm = o.NoGreenHeroSkill ? "通用（关闭英雄技能·诊断臂）" : "通用（默认含英雄技能启发式）";

            int perSide = o.Games; // --games = 每一边的局数（先手 N + 后手 N）
            Console.WriteLine($"[green-general] 绿策略={greenStrategy.Key}（{arm}，无 GreenRamp）｜" +
                              $"红策略={red.Strategy.Key}｜每边 {perSide} 局，seed 基 {o.Seed}｜" +
                              $"后手临时护甲={GameCore.SecondPlayerTempArmorBonus}");

            var rows = new List<GameRow>();
            for (int s = 0; s < perSide; s++)
            {
                int seed = o.Seed + s;
                foreach (bool greenFirst in new[] { true, false })
                {
                    var row = PlayOne(green, red, greenFirst, seed, o.MaxTurns, o.Detail);
                    rows.Add(row);
                    Console.WriteLine($"[green-general] seed={seed} 绿{(greenFirst ? "先手" : "后手")} " +
                                      $"{Describe(row)}");
                }
            }

            WriteReports(rows, o, perSide, arm, o.NoGreenHeroSkill);
            return rows.Any(r => r.Outcome == "error") ? 1 : 0;
        }

        private static GameRow PlayOne(DeckSpec green, DeckSpec red, bool greenFirst, int seed, int maxTurns, bool detail)
        {
            var d1 = greenFirst ? green : red;
            var d2 = greenFirst ? red : green;
            var cfg = new DuelConfig
            {
                Deck1 = d1.Cards,
                Deck2 = d2.Cards,
                SkillCardId1 = d1.SkillCardId,
                SkillCardId2 = d2.SkillCardId,
                SkillEffectIndex1 = d1.SkillEffectIndex,
                SkillEffectIndex2 = d2.SkillEffectIndex,
                Strategy1 = d1.Strategy,
                Strategy2 = d2.Strategy,
                Seed = seed,
                MaxTurns = maxTurns,
                Detail = true,
                Label1 = d1.Name,
                Label2 = d2.Name,
                // 默认只进 LogLines（避免每局刷屏）；--detail 时透传到控制台便于人工核对。
                Log = detail ? (Action<string>)Console.WriteLine : null,
            };
            var d = AiDuelRunner.Run(cfg);

            var row = new GameRow { Seed = seed, GreenFirst = greenFirst };
            if (d.Errors.Count > 0)
            {
                row.Outcome = "error";
                row.Error = string.Join("；", d.Errors);
                row.Tx = d.TotalTurns;
                row.GreenLife = greenFirst ? d.Life1 : d.Life2;
                row.RedLife = greenFirst ? d.Life2 : d.Life1;
                ParseTurnLines(row, d.LogLines);
                return row;
            }

            bool greenIsP1 = greenFirst;
            bool greenWon = d.Winner != null &&
                            ReferenceEquals(d.Winner, greenIsP1 ? GameCore.Instance.Player1 : GameCore.Instance.Player2);
            row.Outcome = !d.Completed ? "unfinished"
                        : d.Winner == null ? "draw"
                        : greenWon ? "green-win" : "red-win";
            row.Reason = d.Reason;
            row.Tx = d.TotalTurns;
            row.GreenLife = greenFirst ? d.Life1 : d.Life2;
            row.RedLife = greenFirst ? d.Life2 : d.Life1;
            ParseTurnLines(row, d.LogLines);

            if (row.Outcome == "red-win" || row.Outcome == "draw")
            {
                // 绿方死亡回合：绿色最后一条 [turn] 行的回合号（绿方在该回合开始还活着）。
                int lastGreenTurn = row.GreenTurnRows > 0 ? row.OwnTurnTurns.Last() : 0;
                row.DiedInOwnTurn = row.Outcome == "red-win" && lastGreenTurn == row.Tx
                                    && (greenFirst ? row.Tx % 2 == 1 : row.Tx % 2 == 0);
                // 死在红回合 = 走完了全部己方回合；死在自己回合 = 该回合未走完。
                row.GreenCompletedTurns = Math.Max(0, row.GreenTurnRows - (row.DiedInOwnTurn ? 1 : 0));
            }
            else if (row.Outcome == "green-win")
            {
                row.GreenCompletedTurns = row.GreenTurnRows;
            }
            return row;
        }

        // 解析 `[turn]` / `[play]` / `[skill]` 行：只取绿方（label 等于绿预组名）。
        private static void ParseTurnLines(GameRow row, List<string> lines)
        {
            if (lines == null) return;
            foreach (var line in lines)
            {
                var turn = TurnLine.Match(line);
                if (turn.Success && turn.Groups[2].Value == DeckGreen)
                {
                    row.OwnTurnTurns.Add(int.Parse(turn.Groups[1].Value, CultureInfo.InvariantCulture));
                    row.OwnTurnLands.Add(int.Parse(turn.Groups[3].Value, CultureInfo.InvariantCulture));
                    row.OwnTurnLives.Add(int.Parse(turn.Groups[4].Value, CultureInfo.InvariantCulture));
                    continue;
                }
                var play = PlayLine.Match(line);
                if (play.Success && play.Groups[2].Value == DeckGreen)
                {
                    row.GreenPlays++;
                    // 出牌行尾=卡名（可能带空格，如「系命者 阿格洛斯」）；连锁行尾带「（连锁）」。
                    int at = line.IndexOf(" " + DeckGreen + " ", StringComparison.Ordinal);
                    if (at >= 0)
                    {
                        string name = line.Substring(at + DeckGreen.Length + 2).Replace("（连锁）", "").Trim();
                        if (name.Length > 0)
                            row.GreenPlayCards[name] = row.GreenPlayCards.GetValueOrDefault(name) + 1;
                    }
                    continue;
                }
                var skill = SkillLine.Match(line);
                if (skill.Success && skill.Groups[2].Value == DeckGreen) row.GreenSkillUses++;
            }
            row.GreenTurnRows = row.OwnTurnTurns.Count;
        }

        private static string Describe(GameRow r)
        {
            switch (r.Outcome)
            {
                case "green-win":
                    return $"绿胜（{r.Reason}，Tx={r.Tx}，绿血 {r.GreenLife}/红血 {r.RedLife}）";
                case "red-win":
                    return $"绿死（{r.Reason}，Tx={r.Tx}，走完己方 {r.GreenCompletedTurns} 回合，绿血 {r.GreenLife}）";
                case "draw":
                    return $"平局（{r.Reason}，Tx={r.Tx}）";
                case "unfinished":
                    return $"未完（{r.Reason}，Tx={r.Tx}）";
                default:
                    return $"异常：{r.Error}";
            }
        }

        // ======================================== 报告 ========================================

        private static void WriteReports(List<GameRow> rows, SimOptions o, int perSide, string arm, bool noSkill)
        {
            // TideSim 的 cwd 通常是仓库根（dotnet run）或 bin/Debug/net10.0（直接跑 dll）；
            // 统一以工程根（含 TideSim/TideSim.csproj）为准，找不到就落当前目录（见 FindRepoZtmp）。
            string dir = FindRepoZtmp();
            Directory.CreateDirectory(dir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            var csv = new StringBuilder();
            csv.AppendLine("seed,green_first,outcome,reason,tx,green_completed_turns,green_turn_rows,died_in_own_turn,green_life,red_life,green_plays,green_skill_uses,turn_lives,turn_lands,error");
            foreach (var r in rows)
                csv.AppendLine($"{r.Seed},{(r.GreenFirst ? 1 : 0)},{r.Outcome},{r.Reason},{r.Tx}," +
                               $"{r.GreenCompletedTurns},{r.GreenTurnRows},{(r.DiedInOwnTurn ? 1 : 0)}," +
                               $"{r.GreenLife},{r.RedLife},{r.GreenPlays},{r.GreenSkillUses}," +
                               $"{string.Join("|", r.OwnTurnLives)},{string.Join("|", r.OwnTurnLands)},{r.Error ?? ""}");
            string prefix = noSkill ? "green_general_noskill" : "green_general_survival";
            string csvPath = Path.Combine(dir, $"{prefix}_{stamp}.csv");
            File.WriteAllText(csvPath, csv.ToString(), new UTF8Encoding(true));

            var md = new StringBuilder();
            md.AppendLine($"# 绿预组·通用脚本 AI 生存实验（TideSim --green-general-survival，{DateTime.Now:yyyy-MM-dd HH:mm}）");
            md.AppendLine();
            md.AppendLine($"**口径**：绿座位策略=**{arm}**（SimpleAI 通用启发，卡组无关，不使用 GreenRampStrategy）；" +
                          $"红座位策略=**{AiStrategy.RedAggro.Key}**（红预组专属）。不测胜率，只测绿方存活回合。" +
                          (noSkill ? "**本文件是诊断臂：绿方英雄技能「牺牲」不自动发动。**" : ""));
            md.AppendLine();
            md.AppendLine($"**Tx 定义**：绿方生命归零时所在的全局回合号（AiDuelRunner.TotalTurns）——" +
                          $"绿方活到了 T(Tx−1)、在 Tx 被打死。**k 定义**：死亡前完整走完的绿方己方回合数。");
            md.AppendLine();
            md.AppendLine($"样本：seed {o.Seed}…{o.Seed + perSide - 1}，每 seed 两局（绿先手/绿后手），" +
                          $"共 {rows.Count} 局；后手临时护甲 {GameCore.SecondPlayerTempArmorBonus}；" +
                          $"每局回合上限 {o.MaxTurns}。");
            md.AppendLine();

            foreach (bool first in new[] { true, false })
            {
                var rs = rows.Where(r => r.GreenFirst == first).ToList();
                string side = first ? "绿先手" : "绿后手";
                md.AppendLine($"## {side}（{rs.Count} 局）");
                md.AppendLine();
                md.AppendLine("| 结果 | 局数 |");
                md.AppendLine("|---|---:|");
                foreach (var g in rs.GroupBy(r => r.Outcome).OrderBy(g => g.Key))
                    md.AppendLine($"| {OutcomeLabel(g.Key)} | {g.Count()} |");
                md.AppendLine();
                md.AppendLine($"**绿方行为签名（均值/局）**：主动出牌 {rs.Average(r => r.GreenPlays):0.00} 次｜" +
                              $"英雄技能「牺牲」发动 {rs.Average(r => r.GreenSkillUses):0.00} 次｜" +
                              $"终局剩血 {rs.Average(r => r.GreenLife):0.00}");
                var cardCounts = rs.SelectMany(r => r.GreenPlayCards)
                    .GroupBy(kv => kv.Key)
                    .Select(g => (name: g.Key, count: g.Sum(kv => kv.Value)))
                    .OrderByDescending(x => x.count)
                    .Take(8)
                    .ToList();
                md.AppendLine("**绿方出牌构成（全样本计数）**：" +
                              string.Join("｜", cardCounts.Select(x => $"{x.name} ×{x.count}")));
                md.AppendLine();

                var dead = rs.Where(r => r.Outcome == "red-win").ToList();
                if (dead.Count == 0)
                {
                    md.AppendLine("_没有绿方被击败的局。_");
                    md.AppendLine();
                }
                else
                {
                    md.AppendLine("**Tx 分布（绿方被击败的局）**");
                    md.AppendLine();
                    md.AppendLine("| 指标 | Tx（全局回合） | k（绿方己方回合） |");
                    md.AppendLine("|---|---:|---:|");
                    var tx = dead.Select(r => r.Tx).OrderBy(x => x).ToList();
                    var kk = dead.Select(r => r.GreenCompletedTurns).OrderBy(x => x).ToList();
                    md.AppendLine($"| 最小 | {tx.First()} | {kk.First()} |");
                    md.AppendLine($"| 25% | {Pct(tx, 0.25)} | {Pct(kk, 0.25)} |");
                    md.AppendLine($"| 中位 | {Pct(tx, 0.5)} | {Pct(kk, 0.5)} |");
                    md.AppendLine($"| 均值 | {tx.Average():0.00} | {kk.Average():0.00} |");
                    md.AppendLine($"| 75% | {Pct(tx, 0.75)} | {Pct(kk, 0.75)} |");
                    md.AppendLine($"| 最大 | {tx.Last()} | {kk.Last()} |");
                    md.AppendLine();
                    md.AppendLine("**死亡率直方图（按终局全局回合 Tx）**");
                    md.AppendLine();
                    md.AppendLine("| Tx | " + string.Join(" | ", Enumerable.Range(1, 16)) + " |");
                    md.AppendLine("|---|" + string.Concat(Enumerable.Repeat("---:|", 16)));
                    var hist = Enumerable.Range(1, 16)
                        .Select(t => dead.Count(r => r.Tx == t)).ToList();
                    md.AppendLine("| 局数 | " + string.Join(" | ", hist) + " |");
                    md.AppendLine();
                }

                // 绿方每个己方回合开始时的生命/池地均值（只统计到达该回合的局）
                md.AppendLine("**绿方己方回合剖面（均值，仅统计到达该回合的局）**");
                md.AppendLine();
                md.AppendLine("| 己方回合 | 到达局数 | 生命 | 池地 |");
                md.AppendLine("|---|---:|---:|---:|");
                for (int i = 0; i < 8; i++)
                {
                    var lives = rs.Where(r => r.OwnTurnLives.Count > i).Select(r => r.OwnTurnLives[i]).ToList();
                    var lands = rs.Where(r => r.OwnTurnLands.Count > i).Select(r => r.OwnTurnLands[i]).ToList();
                    if (lives.Count == 0) break;
                    md.AppendLine($"| 第 {i + 1} 个 | {lives.Count} | {lives.Average():0.00} | {lands.Average():0.00} |");
                }
                md.AppendLine();
            }

            md.AppendLine("## 逐局明细");
            md.AppendLine();
            md.AppendLine("| seed | 绿先手 | 结果 | 终局原因 | Tx | k | 绿血 | 红血 | 出牌 | 牺牲 | 己方回合生命 | 己方回合池地 |");
            md.AppendLine("|---:|---|---|---|---:|---:|---:|---:|---:|---:|---|---|");
            foreach (var r in rows.OrderBy(r => r.Seed).ThenByDescending(r => r.GreenFirst))
                md.AppendLine($"| {r.Seed} | {(r.GreenFirst ? "是" : "否")} | {OutcomeLabel(r.Outcome)} | {r.Reason} | " +
                              $"{r.Tx} | {r.GreenCompletedTurns} | {r.GreenLife} | {r.RedLife} | " +
                              $"{r.GreenPlays} | {r.GreenSkillUses} | " +
                              $"{string.Join("/", r.OwnTurnLives)} | {string.Join("/", r.OwnTurnLands)} |");
            md.AppendLine();
            md.AppendLine("> 复现：`dotnet TideSim\\bin\\Debug\\net10.0\\TideSim.dll --green-general-survival " +
                          $"--games {perSide} --seed {o.Seed} --max-turns {o.MaxTurns}`");
            md.AppendLine("> 备注：`k` 是「死亡前完整走完的己方回合数」；若绿方在红方回合被打死，" +
                          "其最后一条己方回合行仍是已走完的回合。");
            string mdPath = Path.Combine(dir, $"{prefix}_{stamp}.md");
            File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));

            Console.WriteLine();
            Console.WriteLine($"[green-general] 明细 CSV：{csvPath}");
            Console.WriteLine($"[green-general] 报告 MD：{mdPath}");
            foreach (bool first in new[] { true, false })
            {
                var rs = rows.Where(r => r.GreenFirst == first && r.Outcome == "red-win").ToList();
                string side = first ? "绿先手" : "绿后手";
                if (rs.Count == 0) continue;
                var tx = rs.Select(r => r.Tx).OrderBy(x => x).ToList();
                var kk = rs.Select(r => r.GreenCompletedTurns).OrderBy(x => x).ToList();
                Console.WriteLine($"[green-general] {side} 被击败 {rs.Count} 局：Tx 中位 {Pct(tx, 0.5)}" +
                                  $"(均值 {tx.Average():0.00}，{tx.First()}–{tx.Last()})｜" +
                                  $"k 中位 {Pct(kk, 0.5)}（均值 {kk.Average():0.00}）");
            }
        }

        /// <summary>找仓库根下的 .ztmp（TideSim 从仓库根或 bin 目录启动都可用）。</summary>
        private static string FindRepoZtmp()
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            for (int i = 0; i < 6 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(dir.FullName, "TideSim", "TideSim.csproj")))
                    return Path.Combine(dir.FullName, ".ztmp");
                dir = dir.Parent;
            }
            return Path.Combine(Directory.GetCurrentDirectory(), ".ztmp");
        }

        private static string OutcomeLabel(string outcome)
        {
            switch (outcome)
            {
                case "green-win": return "绿胜";
                case "red-win": return "绿死（红胜）";
                case "draw": return "平局";
                case "unfinished": return "未完";
                default: return "异常";
            }
        }

        /// <summary>最近秩次分位（与常见 percentile 不同：取 ordered[floor(p×(n−1))]，足够本报告用）。</summary>
        private static int Pct(List<int> ordered, double p)
        {
            if (ordered.Count == 0) return 0;
            int i = (int)Math.Floor(p * (ordered.Count - 1));
            return ordered[Math.Clamp(i, 0, ordered.Count - 1)];
        }
    }

    /// <summary>
    /// 诊断臂：完全沿用 General 的通用启发，只把英雄技能「牺牲」的自动发动关掉。
    /// 用于分离「通用 AI 不会铺场/防守」与「通用 AI 用牺牲把自己的地/生物献掉」两条成因；
    /// 不是主实验口径（主口径=未改动的 AiStrategy.General）。
    /// </summary>
    internal sealed class GeneralNoHeroSkill : AiStrategy
    {
        public override string Key => "general-noskill";
        public override string DisplayName => "通用（关闭英雄技能，诊断臂）";
        public override bool WantHeroSkill(GameCore core, Player me) => false;
    }
}
