using System;
using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 双杀=平局 探针（2026-12-23 P4，Tide_无效设计检查「双杀→先手负只在设计文稿里」）：
    /// ① 双方同时归 0 → SBA 同批双 ZeroLife → GameOverEvent{Winner=null, Reason=Draw}（不分先后手、不宣判亡语）；
    /// ② 单方归 0 照旧宣判→亡语宣告对手胜（LifeZero/EffectVictory）——平局不误伤；
    /// ③ 复生救回一方 → 另一方照旧宣判（复生闸先于平局计数）；
    /// ④ 兜底口同口径：CheckLifeGameOver 双亡=平局。
    /// 用法：dotnet run --project TideSim -- --double-ko-probe
    /// </summary>
    internal static class DoubleKoProbe
    {
        private const string CardId = "C_F245F2F9"; // 小精灵（任意普通卡，仅作牌库填充）
        private static int _fail;
        private static GameBoard.BoardState _board;
        private static GameOverEvent _lastOver;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        private static void OnOver(GameOverEvent e) => _lastOver = e;

        public static int Run()
        {
            CardCatalog.LoadAll();
            Console.WriteLine("【双杀=平局 探针（2026-12-23 P4）】");
            EventManager.Instance.Subscribe<GameOverEvent>(OnOver);
            try
            {
                // ① 双方同时归 0 → 平局
                _lastOver = null;
                var core = Setup();
                core.Player1.Life = 0;
                core.Player2.Life = 0;
                core.SBAEngine.CheckAndExecute();
                Assert(_lastOver != null, "① 双方归零：终局事件已发");
                Assert(_lastOver != null && _lastOver.IsDraw, "① Winner=null（平局）");
                Assert(_lastOver != null && _lastOver.Loser == null, "① Loser=null");
                Assert(_lastOver != null && _lastOver.Reason == GameOverReason.Draw, "① Reason=Draw");
                Assert(!core.SBAEngine.IsProclaimed(core.Player1) && !core.SBAEngine.IsProclaimed(core.Player2),
                    "① 双方均未走宣判（RoleDeathEvent 不发，亡语不入场）");
                Assert(core.IsGameOver, "① 引擎进入 Ended");
                Teardown();

                // ② 单方归 0 → 宣判 → 兜底 CheckLifeGameOver 判 P1 胜（平局不误伤单杀；
                //    引擎无内置亡语注入——GameCore.cs「注入亡语属冗余层」，终局由 CheckLifeGameOver 兜底）
                _lastOver = null;
                core = Setup();
                core.Player2.Life = 0;
                core.SBAEngine.CheckAndExecute();
                Assert(core.SBAEngine.IsProclaimed(core.Player2), "② 单方归零：P2 已宣判（亡语链启动）");
                var checkGameOver = typeof(GameCore).GetMethod("CheckLifeGameOver",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                checkGameOver?.Invoke(core, null);
                Assert(_lastOver != null && !_lastOver.IsDraw && _lastOver.Winner == core.Player1,
                    $"② 兜底判负后 P1 胜（Reason={_lastOver?.Reason}）——平局不误伤单杀");
                Teardown();

                // ③ 复生救回 P2 → 只剩 P1 归零 → 只宣判 P1（复生闸先于平局计数）
                _lastOver = null;
                core = Setup();
                core.Player1.Life = 0;
                core.Player2.Life = 0;
                core.Player2.AddCounters(CounterRules.RebornCounter, 1, core.Player2);
                core.SBAEngine.CheckAndExecute();
                Assert(core.Player2.Life > 0, $"③ 复生消耗后 P2 回血（实际 {core.Player2.Life}）");
                Assert(_lastOver == null || !_lastOver.IsDraw, "③ 不判平局");
                Assert(core.SBAEngine.IsProclaimed(core.Player1) && !core.SBAEngine.IsProclaimed(core.Player2),
                    "③ 只宣判 P1");
                Teardown();

                // ④ 兜底口：CheckLifeGameOver 双亡=平局（internal 口经反射调）
                _lastOver = null;
                core = Setup();
                core.Player1.Life = 0;
                core.Player2.Life = 0;
                checkGameOver?.Invoke(core, null);
                Assert(_lastOver != null && _lastOver.IsDraw, "④ CheckLifeGameOver 双亡 → 平局");
                Teardown();
            }
            finally
            {
                EventManager.Instance.Unsubscribe<GameOverEvent>(OnOver);
                Teardown();
            }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "双杀平局探针：通过" : $"双杀平局探针：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        private static GameCore Setup()
        {
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            var deck2 = new List<CardData>();
            for (int i = 0; i < 30; i++) deck1.Add(CardCatalog.GetById(CardId));
            for (int i = 0; i < 30; i++) deck2.Add(CardCatalog.GetById(CardId));
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: 20261223, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
            core.StartGame();
            return core;
        }

        private static void Teardown()
        {
            _board?.Dispose();
            _board = null;
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
        }
    }
}
