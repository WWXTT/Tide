using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardCore;
using Newtonsoft.Json.Linq;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 教学一延迟起跳回归（2026-12-01「掷币前无回合」定案；2026-12-14 起手/准备阶段改版；2026-12-25 探针对齐
    /// 定稿版数值：起手 GameCore.OpeningHandSize=5、准备抽 GameCore.DrawPerTurn=2——不再硬编码 7/8/1，随常量单源）：
    /// 验证 scenario 局的 deferStart 契约——InitGame(deferStart) → 注入 → **不 StartGame**（引擎 NotStarted：无回合/
    /// 无 GameStartEvent）→ 延迟期发牌（DealOpeningAsync 等价——NotStarted 态直抽，双方各起手张数，准备抽留待确认补抽）→
    /// 补跳 StartGame（BattleController.BeginDeferredScenarioStart 的引擎等价）→ 回合 1/P1/准备阶段（holdStandby 挂起）
    /// → 确认补抽 DrawPerTurn 张 → Main。
    ///
    /// 断言只认外部证据：状态机/回合引擎读数、区牌数、GameStartEvent 到达时序（起跳瞬间、
    /// FirstPlayer=P1）。夹具=真配置（TutorialConfig1.json basics.scenario）——顺带守护
    /// startTurn=1（2026-12-01 修复：v4 中途局面遗留的 2 已废）与 firstPlayer=P1（掷币钉蓝叙事）。
    /// BattleController 的挂账封装（deferScenarioStart 参数/幂等）不属 TideSim 编译集——
    /// 其引擎侧契约由本探针覆盖，UI 侧触发点（dealOpening 演出后）走 Play 走查。
    /// 用法：dotnet run --project TideSim -- --tutorial-deferred-start
    /// </summary>
    internal static class TutorialDeferredStartCheck
    {
        private static int _fail;
        private static GameBoard.BoardState _board;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            string repo = FindRepoRoot(Directory.GetCurrentDirectory());
            if (repo == null) { Console.WriteLine("✗ 找不到仓库根（向上回溯无 .git）"); return 1; }
            string configPath = Path.Combine(repo, "Assets", "Configs", "TutorialConfig1.json");
            if (!File.Exists(configPath)) { Console.WriteLine($"✗ 教学配置缺档：{configPath}"); return 1; }

            // 2026-12-25 定稿版：起手 5 / 准备抽 2（GameRules 单源，本探针不硬编码）
            int opening = GameCore.OpeningHandSize;
            int perTurn = Math.Max(0, GameCore.DrawPerTurnForTurn(1)); // 首回合（全局回合 1=自然增长期间）→ 抽 2
            Console.WriteLine($"【教学一·延迟起跳回归】掷币/发牌（各 {opening} 张）期引擎 NotStarted → 起跳停在准备阶段 → 补抽 {perTurn} 张 → Main");

            // ---- A. 配置守护：basics.scenario 真值 ----
            TutorialScenario scenario;
            JToken guide;
            try
            {
                var root = JToken.Parse(File.ReadAllText(configPath));
                var basics = root["tutorials"]?.FirstOrDefault(t => t["id"]?.ToString() == "basics");
                scenario = basics?["scenario"]?.ToObject<TutorialScenario>();
                guide = basics?["guide"];
            }
            catch (Exception e)
            {
                Console.WriteLine($"✗ TutorialConfig1.json 解析失败：{e.Message}");
                return 1;
            }
            if (scenario == null || guide == null)
            {
                Console.WriteLine("✗ basics 条目缺 scenario/guide");
                return 1;
            }
            Console.WriteLine("—— A. 配置守护（basics.scenario 真值）");
            Assert(scenario.startTurn == 1, $"startTurn=1（2026-12-01 修复守护；现值 {scenario.startTurn}）");
            Assert(string.Equals(scenario.firstPlayer, "P1", StringComparison.OrdinalIgnoreCase),
                $"firstPlayer=P1（掷币钉蓝=我方先手叙事；现值 {scenario.firstPlayer}）");
            bool hasDealOpening = guide.OfType<JObject>()
                .Any(s => s["dealOpening"]?.Value<bool?>() == true);
            Assert(hasDealOpening, "guide 含 dealOpening 步（延迟起跳判定条件）");
            Assert(guide.OfType<JObject>().Any(s => s["holdStandby"]?.Value<bool?>() == true),
                "guide 含 holdStandby 步（basics_11 准备阶段挂起/补抽）");

            // ---- B. 引擎 defer 契约（BattleController.StartNewGame(deferScenarioStart) 同序） ----
            var deck1 = BuildDeck(TutorialScenario.DeckIdsOf(scenario.player), "basics.player");
            var deck2 = BuildDeck(TutorialScenario.DeckIdsOf(scenario.ai), "basics.ai");
            if (deck1 == null || deck2 == null) return 1;

            var core = GameCore.Instance;
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: 20261201, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai2: true);
            core.Player2.IsAI = true;
            AttachBoard(core);
            // deferTurnLedger=true（BattleController defer 分支同参）：预置起跳回合但**不写回合台账**
            TutorialScenarioSeeder.Apply(core, scenario, _board, deferTurnLedger: true);

            Console.WriteLine("—— B. 延迟期（InitGame 后、补跳前）");
            Assert(core.StateManager.CurrentState == GameState.NotStarted, "状态机=NotStarted");
            Assert(core.TurnEngine.TurnNumber == 0, "TurnNumber=0");
            Assert(core.TurnEngine.CurrentPhase == null, "CurrentPhase=null（掷币前无回合——TurnPlayer 不可作判据：TurnEngine.Initialize 在 InitGame 即预置 P1）");
            Assert(core.ElementPool.GetPool(core.Player1).GlobalTurnIndex == 0
                   && core.ElementPool.GetPool(core.Player2).GlobalTurnIndex == 0,
                "延迟期地牌上限=0（回合派生量不随进场景出现——投完硬币起跳后才抬 1）");

            // 回合/开局事件探针（「无回合」权威证据=TurnStartEvent 计数；GameStartEvent 记到达时序）
            int turnStarts = 0;
            int gameStartAtTurn = -1;
            Player gameStartFirst = null;
            Action<CardCore.TurnStartEvent> onTurnStart = e => turnStarts++;
            Action<GameStartEvent> onGameStart = e =>
            {
                gameStartAtTurn = core.TurnEngine.TurnNumber;
                gameStartFirst = e.FirstPlayer;
            };
            EventManager.Instance.Subscribe(onTurnStart);
            EventManager.Instance.Subscribe(onGameStart);
            try
            {
                // 延迟期发牌（DealOpeningAsync 等价）：P1 逐张 + P2 静默（各起手张数；准备抽留待确认后补抽）
                for (int i = 0; i < opening; i++) ZoneContainerDraw(core, core.Player1);
                for (int i = 0; i < opening; i++) ZoneContainerDraw(core, core.Player2);
                int p1Deck = core.ZoneManager.GetCards(core.Player1, Zone.Deck).Count;
                int p2Deck = core.ZoneManager.GetCards(core.Player2, Zone.Deck).Count;
                Assert(core.ZoneManager.GetCards(core.Player1, Zone.Hand).Count == opening, $"发牌后 P1 手牌={opening}（起手 OpeningHandSize）");
                Assert(core.ZoneManager.GetCards(core.Player2, Zone.Hand).Count == opening, $"发牌后 P2 手牌={opening}（起手 OpeningHandSize）");
                Assert(gameStartAtTurn == -1, "发牌全程未发 GameStartEvent（战报起手快照冻结点=发完后）");
                Assert(turnStarts == 0, "发牌全程零 TurnStartEvent（掷币/发牌期无回合）");

                Console.WriteLine("—— C. 补跳 + 准备阶段挂起（holdStandby → 补抽准备张数 → Main）");
                core.TurnEngine.HoldStandbyAdvance = true; // basics_11 holdStandby：起跳即挂住准备阶段
                core.StartGame(); // TurnEngine 已预置起跳回合 → StartNewTurn 落到 startTurn/Standby（推进被挂起）
                TutorialScenarioSeeder.SeedTurnLedger(core, scenario.startTurn); // 起跳点台账对齐（跳过闸拦掉自动化）
                Assert(turnStarts == 1, "补跳恰发一次 TurnStartEvent");
                Assert(gameStartAtTurn == 0 && ReferenceEquals(gameStartFirst, core.Player1),
                    "GameStartEvent=补跳瞬间发布（TurnNumber 尚 0、FirstPlayer=P1）");
                Assert(core.StateManager.CurrentState == GameState.Running, "状态机=Running");
                Assert(core.TurnEngine.TurnNumber == 1, "TurnNumber=1（startTurn=1 起跳）");
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, core.Player1), "TurnPlayer=P1（掷币蓝=我方先手）");
                Assert(core.TurnEngine.CurrentPhase?.Phase == PhaseType.Standby,
                    "CurrentPhase=Standby（holdStandby 挂住准备阶段——解说卡在位）");
                Assert(core.ZoneManager.GetCards(core.Player1, Zone.Hand).Count == opening,
                    $"挂起期不抽牌（起手={opening}；准备阶段的 {perTurn} 张等解说确认）");
                var pool1 = core.ElementPool.GetPool(core.Player1);
                Assert(pool1.GlobalTurnIndex == 1, "P1 地牌上限曲线=1（SeedTurnLedger 起跳点抬升——玩家 T1 放 1 块地）");
                var pool2 = core.ElementPool.GetPool(core.Player2);
                Assert(pool2.GlobalTurnIndex == 1, "P2 地牌上限曲线=1（双方同步对齐，AI 首回合开始时抬到 2）");

                // 解说确认（ResumeStandbyAfterHoldAsync 引擎等价）：补抽 DrawPerTurn 张（首张 firstDrawOfTurn，同
                // RunStandbyAutomation）→ 解挂 → 推进
                for (int i = 0; i < perTurn; i++)
                    core.ZoneManager.DrawCard(core.Player1, firstDrawOfTurn: i == 0);
                core.TurnEngine.HoldStandbyAdvance = false;
                core.TurnEngine.AdvanceFromStandby();
                Assert(core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main,
                    $"确认后补抽 {perTurn} 张 → Main（准备阶段→主要）");
                Assert(core.ZoneManager.GetCards(core.Player1, Zone.Hand).Count == opening + perTurn,
                    $"确认后 P1 手牌={opening + perTurn}（起手 {opening}+准备抽 {perTurn}）");
                Assert(core.ZoneManager.GetCards(core.Player2, Zone.Hand).Count == opening,
                    $"P2 仍是 {opening}（准备抽牌只归回合玩家；AI 自己的准备阶段再抽）");

                // 后手护甲（FinishScenarioStart 同序：StartGame 后注入）——读口=EnumerateCounters（滤 0）
                // 2026-12-23 D2 回迁：10 临时护甲→5 永久护甲（ArmorCounter）
                core.Player2.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter,
                    GameCore.SecondPlayerArmorBonus, core.Player2);
                int p2Armor = core.Player2.EnumerateCounters()
                    .Where(k => k.Key == CardCore.Attribute.KeywordRules.ArmorCounter)
                    .Select(k => k.Value).FirstOrDefault();
                Assert(p2Armor == GameCore.SecondPlayerArmorBonus,
                    $"后手护甲注入（P2 +{GameCore.SecondPlayerArmorBonus}）");

                Console.WriteLine("—— D. 守卫（二次起跳拒）");
                core.StartGame(); // 状态机非 NotStarted → GameStateManager.StartGame 拒（挂账空转的引擎面）
                Assert(core.TurnEngine.TurnNumber == 1 && core.StateManager.CurrentState == GameState.Running,
                    "二次 StartGame 被状态机拒（回合状态不变）");

                // ---- E. 准备阶段挂起不依赖询问窗（2026-12-14 定案：假暂停窗退役） ----
                // 旧版在 StartGame 前 PushPhaseWindow(教学·准备阶段)，把回合停在准备阶段并弹人类
                // 询问窗（进场景即见的「假暂停窗口」）；新口径=不压窗，用 TurnEngine.HoldStandbyAdvance
                // 挂住准备阶段，解挂后由 AdvanceFromStandby 推进。
                core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: 20261201, lockDeckOrder: true,
                    skipOpeningDraw: true, deferStart: true, ai2: true);
                core.Player2.IsAI = true;
                AttachBoard(core);
                TutorialScenarioSeeder.Apply(core, scenario, _board, deferTurnLedger: true);
                Assert(!core.StackEngine.HasPhaseWindowOnStack(), "E1 起跳前栈上无教学询问窗");
                core.TurnEngine.HoldStandbyAdvance = true;
                core.StartGame();
                TutorialScenarioSeeder.SeedTurnLedger(core, scenario.startTurn);
                Assert(core.TurnEngine.CurrentPhase?.Phase == PhaseType.Standby,
                    "E1 holdStandby 挂在准备阶段（无询问窗/无响应窗口）");
                Assert(!core.StackEngine.HasPhaseWindowOnStack(), "E1 起跳后栈上无教学询问窗");
                core.TurnEngine.HoldStandbyAdvance = false;
                core.TurnEngine.AdvanceFromStandby();
                Assert(core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main,
                    "E1 解挂后推进到主阶段");
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onGameStart);
                EventManager.Instance.Unsubscribe(onTurnStart);
                DetachBoard();
            }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "教学一·延迟起跳回归：通过" : $"教学一·延迟起跳回归：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        /// <summary>NotStarted 态直抽（DealOpeningAsync 同口：ZoneManager.DrawCard 扩展）。</summary>
        private static void ZoneContainerDraw(GameCore core, Player p)
            => core.ZoneManager.DrawCard(p);

        private static List<CardData> BuildDeck(List<string> ids, string label)
        {
            var deck = new List<CardData>();
            foreach (var id in ids ?? new List<string>())
            {
                var d = CardCatalog.GetById(id);
                if (d == null)
                {
                    Console.WriteLine($"    ✗ 夹具：卡 id 不在卡池：{id}（{label}）——场景作废");
                    _fail++;
                    return null;
                }
                deck.Add(d);
            }
            if (deck.Count == 0)
            {
                Console.WriteLine($"    ✗ 夹具：{label} 卡组为空——场景作废");
                _fail++;
                return null;
            }
            return deck;
        }

        private static void AttachBoard(GameCore core)
        {
            DetachBoard();
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
            BranchEngines.UnityAdjacentCountOf = _board.AdjacentOccupantCount;
            GameBoard.LinkAuraSystem.Attach(_board);
        }

        private static void DetachBoard()
        {
            if (_board == null) return;
            GameBoard.LinkAuraSystem.Detach();
            _board = null;
        }

        private static string FindRepoRoot(string start)
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, ".git"))) return dir.FullName;
                dir = dir.Parent;
            }
            return null;
        }
    }
}
