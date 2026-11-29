using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI.NeuralEnv;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 动作预测 S2 零漂移 A/B（2026-11-29，docs/动作预测_实施计划.md §6 S2 验收）：
    /// 同一 build、同一 seed 跑两臂各 21 局三套预组（交叉对阵 × 7 局、换边轮替）：
    ///   A 臂 = 生产路径原样（不做任何额外观测）；
    ///   B 臂 = 每个 TurnStartEvent 上额外做「TideObservation.Build → LegalActionEnumerator.Enumerate
    ///          → FillPlayability」——把 v23 新观测代码在真实对局里跑起来。
    /// 判定：逐局 winner / reason / turn 必须 IDENTICAL（观测是只读投影，不得改变引擎行为）；
    /// 另打印回填读数（己方手牌 mask 分布）证明 B 臂确实算出了非零读数，以及异常计数。
    /// 用法：dotnet run --project TideSim -- --playability-drift
    /// </summary>
    internal static class PlayabilityDriftProbe
    {
        private sealed class Outcome
        {
            public string Winner;
            public string Reason;
            public int Turns;
            public string Key => $"{Winner ?? "-"}|{Reason ?? "-"}|{Turns}";
            public string Describe => $"winner={Winner ?? "-"} reason={Reason ?? "-"} turn={Turns}";
        }

        private static bool _hookOn;
        private static int _builds, _fills, _exceptions;
        private static int _handRows, _costRows, _colorRows, _targetRows, _otherRows, _playableRows;
        private static string _firstError;

        private static void OnTurnStart(TurnStartEvent e)
        {
            if (!_hookOn) return;
            _builds++;
            try
            {
                var core = GameCore.Instance;
                var p = e?.TurnPlayer;
                if (core == null || p == null) return;
                var obs = TideObservation.Build(core, p, false, null);
                var legal = new LegalActionEnumerator();
                legal.Enumerate(core, p);
                obs.FillPlayability(core, p, legal);
                _fills++;
                for (int s = 0; s < TideObservation.MaxCardsTotal; s++)
                {
                    int b = s * TideObservation.NCard;
                    if (obs.Cards[b] < 0.5f) continue;                                   // 空槽
                    if ((int)obs.Cards[b + TideObservation.ZoneKindSlot] != 2) continue;  // 只看手牌
                    if (obs.Cards[b + 1] >= 0.5f) continue;                              // 只看己方
                    int mask = (int)obs.Cards[b + TideObservation.UnmetMaskSlot];
                    _handRows++;
                    if (mask == 0) _playableRows++;
                    if ((mask & CardPlayability.ReasonCost) != 0) _costRows++;
                    if ((mask & CardPlayability.ReasonColor) != 0) _colorRows++;
                    if ((mask & CardPlayability.ReasonTarget) != 0) _targetRows++;
                    if ((mask & (CardPlayability.ReasonPayload | CardPlayability.ReasonOther)) != 0) _otherRows++;
                }
            }
            catch (Exception ex)
            {
                _exceptions++;
                if (_firstError == null) _firstError = $"{ex.GetType().Name}: {ex.Message}";
            }
        }

        public static int Run()
        {
            Console.WriteLine("【动作预测 S2：零漂移 A/B（21 局 × winner/reason/turn）】");
            var catalog = CardCatalog.LoadAll().ToList();
            TideCardIndex.Register(catalog); // WriteCardRow 身份下标（与验证器同口径）

            var decks = new List<DeckSpec>();
            foreach (var name in CardDataPaths.PresetDeckNames)
            {
                var d = DeckSim.LoadDeck(name);
                if (d == null) { Console.WriteLine($"预组装载失败：{name}"); return 1; }
                decks.Add(d);
            }
            if (decks.Count != 3) { Console.WriteLine($"预组应有 3 套，实际 {decks.Count}"); return 1; }
            var red = decks.First(d => d.Name == "红·快攻");
            var blue = decks.First(d => d.Name == "蓝·控制");
            var green = decks.First(d => d.Name == "绿·慢速");

            // 三格交叉对阵 × 7 局（换边轮替先手）：红-绿 / 绿-蓝 / 蓝-红
            const int seedBase = 20261129;
            var cells = new List<(DeckSpec a, DeckSpec b, string label)>
            {
                (red, green, "红-绿"),
                (green, blue, "绿-蓝"),
                (blue, red, "蓝-红"),
            };

            // ── A 臂：生产原样 ──
            var aOut = new List<Outcome>();
            foreach (var (a, b, _) in cells)
                for (int g = 0; g < 7; g++)
                    aOut.Add(ToOutcome(DeckSim.Play(a, b, g % 2 == 0, seedBase + g, 200, false)));

            // ── B 臂：每个回合开始额外建 obs + 枚举 legal + 回填 mask ──
            EventManager.Instance.Subscribe<TurnStartEvent>(OnTurnStart);
            var bOut = new List<Outcome>();
            _hookOn = true;
            try
            {
                foreach (var (a, b, _) in cells)
                    for (int g = 0; g < 7; g++)
                        bOut.Add(ToOutcome(DeckSim.Play(a, b, g % 2 == 0, seedBase + g, 200, false)));
            }
            finally
            {
                _hookOn = false;
                EventManager.Instance.Unsubscribe<TurnStartEvent>(OnTurnStart);
            }

            // ── 对拍 ──
            int mismatches = 0;
            for (int i = 0; i < aOut.Count; i++)
            {
                if (aOut[i].Key == bOut[i].Key) continue;
                mismatches++;
                var (_, _, label) = cells[i / 7];
                Console.WriteLine($"    ✗ {label} 第 {i % 7 + 1} 局：A[{aOut[i].Describe}] ≠ B[{bOut[i].Describe}]");
            }
            Console.WriteLine($"    局数={aOut.Count} 不一致={mismatches}");
            Console.WriteLine($"    B 臂读数：建 obs={_builds} 次、回填={_fills} 次、异常={_exceptions}"
                + (_firstError != null ? $"（首个：{_firstError}）" : ""));
            Console.WriteLine($"    手牌 mask 分布：行数={_handRows} 可用(0)={_playableRows} 费用不足(1)={_costRows}"
                + $" 缺色(2)={_colorRows} 无动作行(4)={_targetRows} 代价/其他(8|16)={_otherRows}");

            bool pass = mismatches == 0 && _exceptions == 0 && _fills > 0;
            Console.WriteLine(pass
                ? "动作预测 S2 零漂移 A/B：IDENTICAL（0 不一致、0 异常）"
                : $"动作预测 S2 零漂移 A/B：FAIL（不一致 {mismatches}、异常 {_exceptions}、回填 {_fills}）");
            return pass ? 0 : 1;
        }

        private static Outcome ToOutcome(GameResult r) => new Outcome
        {
            Winner = r.Winner,
            Reason = r.Reason,
            Turns = r.Turns,
        };
    }
}
