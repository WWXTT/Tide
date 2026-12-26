using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 两层无效·入栈时机拆分 探针（2026-12-23 P3，Tide_无效设计检查「发动无效/效果无效一字之隔后果差一整笔费用」）：
    /// ① 发动无效=发动时连锁（普通发动窗 PlayCardInResponse）：火球被无效——**对方费用照付**（旧「不付费」废止）、无伤害、进除外区；
    /// ② 效果无效不能在发动窗打（拒绝：只能在结算时连锁）；
    /// ③ 效果无效在结算窗打（DrainStack→ResolveStack 弹栈前开窗，AiResponder 代选）：火球被无效、无伤害、双方费用照付；
    /// ④ 结算窗内效果无效被对方「发动无效」反制（窗内转普通发动窗）：效果无效进除外区且无效，火球照常结算 1 伤；
    /// ⑤ 无效果无效候选时不开窗（行为与旧版一致：火球照常 1 伤）。
    /// 落点口径（2026-12-25 定稿版）：墓地已移除，被无效/结算完毕的法术一律进 **Zone.Exile**（除外区）——
    /// 本探针所有「入墓」断言改读除外区；Setup 清手牌改送除外区。
    /// 用法：dotnet run --project TideSim -- --negate-window-probe
    /// </summary>
    internal static class NegateWindowProbe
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
            Console.WriteLine("【两层无效·入栈时机拆分 探针（2026-12-23 P3）】");
            try
            {
                var naRow = AtomicEffectTable.GetByEnumName("NegateActivation");
                var neRow = AtomicEffectTable.GetByEnumName("NegateEffect");
                var ddRow = AtomicEffectTable.GetByType(AtomicEffectType.DealDamage);
                Assert(naRow != null && neRow != null && ddRow != null, "夹具：表行齐备（发动无效/效果无效/造成伤害）");
                if (naRow == null || neRow == null || ddRow == null) return 1;

                // ---------- ① 发动无效=发动时连锁：费用照付 ----------
                var core = Setup(out var o1, out var o2, out var w1, out var w2);
                Card Spell(string id, string name, int speed, AtomicEffectConfig row, Player owner, string domain = null)
                {
                    var data = new CardData { ID = id, CardName = name, Supertype = Cardtype.Spell };
                    data.Effects.Add(new CardEffectData
                    {
                        Id = id + "_EFF",
                        TriggerTiming = (int)TriggerTiming.Activate_Active,
                        BaseSpeed = speed,
                        SelectionMode = -1,
                        AtomicEffects = new List<AtomicEffectEntry> { new AtomicEffectEntry { refId = row.HashId, value = 1, domain = domain } },
                    });
                    var card = new CardWrapper(data);
                    card.SetController(owner);
                    core.ZoneManager.GetZoneContainer(owner).Add(card, Zone.Hand);
                    return card;
                }
                int life0 = o2.Life;
                int total1 = w1.Values.Sum();
                var fbA = Spell("NG_FB_A", "探针火球A", 0, ddRow, o1, "双方战场:生物；双方角色");
                var naA = Spell("NG_NA_A", "探针发动无效A", 2, naRow, o2);
                Assert(GameActions.PlayCard(core, o1, fbA, new List<Entity> { o2 }), "① 火球A打出（发动窗开）");
                Assert(GameActions.PlayCardInResponse(core, o2, naA, new List<Entity> { fbA }, 0, out var r1), $"① 发动窗内打出发动无效（拒因：{r1 ?? "无"}）");
                GameActions.DrainStack(core);
                Assert(o2.Life == life0, $"① 发动无效：无伤害（life {life0}→{o2.Life}）");
                Assert(w1.Values.Sum() == total1 - 1, $"① 发动无效：**对方费用照付**（火球 1 红实扣；钱包 {total1}→{w1.Values.Sum()}）");
                Assert(core.ZoneManager.GetCards(o1, Zone.Exile).Contains(fbA), "① 火球进除外区");
                Teardown();

                // ---------- ② 效果无效不能在发动窗打 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbB = Spell("NG_FB_B", "探针火球B", 0, ddRow, o1, "双方战场:生物；双方角色");
                var neB = Spell("NG_NE_B", "探针效果无效B", 2, neRow, o2);
                life0 = o2.Life;
                Assert(GameActions.PlayCard(core, o1, fbB, new List<Entity> { o2 }), "② 火球B打出");
                bool playedNe = GameActions.PlayCardInResponse(core, o2, neB, new List<Entity> { fbB }, 0, out var r2);
                Assert(!playedNe && (r2 ?? "").Contains("结算时连锁"), $"② 发动窗内效果无效被拒（{r2 ?? "竟然成功"}）");
                Assert(!core.ZoneManager.GetCards(o2, Zone.Exile).Contains(neB), "② 效果无效仍在手（未入栈）");
                Teardown();

                // ---------- ③ 效果无效在结算窗打 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbC = Spell("NG_FB_C", "探针火球C", 0, ddRow, o1, "双方战场:生物；双方角色");
                var neC = Spell("NG_NE_C", "探针效果无效C", 2, neRow, o2);
                life0 = o2.Life;
                total1 = w1.Values.Sum();
                int total2 = w2.Values.Sum();
                int inquiries = 0;
                ResponseWindowService.AiResponder = (c, holder, options) =>
                {
                    inquiries++;
                    return options.FirstOrDefault(o => o.Kind == ResponseOption.ResponseKind.HandCard && o.SourceCard == neC);
                };
                try
                {
                    Assert(GameActions.PlayCard(core, o1, fbC, new List<Entity> { o2 }), "③ 火球C打出");
                    GameActions.DrainStack(core);
                }
                finally { ResponseWindowService.AiResponder = null; }
                Assert(inquiries >= 1, $"③ 结算窗开过（询问 {inquiries} 次）");
                Assert(core.ZoneManager.GetCards(o2, Zone.Exile).Contains(neC), "③ 效果无效已入栈结算进除外区");
                Assert(o2.Life == life0, $"③ 效果无效：无伤害（life {life0}→{o2.Life}）");
                Assert(w1.Values.Sum() == total1 - 1, $"③ 对方费用照付（火球 1 红实扣）");
                Assert(w2.Values.Sum() == total2 - 3, $"③ 效果无效自身费用照付（蓝3；钱包 {total2}→{w2.Values.Sum()}）");
                Assert(core.ZoneManager.GetCards(o1, Zone.Exile).Contains(fbC), "③ 火球进除外区");
                Teardown();

                // ---------- ④ 结算窗内效果无效被「发动无效」反制 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbD = Spell("NG_FB_D", "探针火球D", 0, ddRow, o1, "双方战场:生物；双方角色");
                var neD = Spell("NG_NE_D", "探针效果无效D", 2, neRow, o2);
                var naD = Spell("NG_NA_D", "探针发动无效D", 2, naRow, o1);
                life0 = o2.Life;
                ResponseWindowService.AiResponder = (c, holder, options) =>
                    options.FirstOrDefault(o => o.Kind == ResponseOption.ResponseKind.HandCard
                                                && (ReferenceEquals(holder, o2) ? o.SourceCard == neD : o.SourceCard == naD));
                try
                {
                    Assert(GameActions.PlayCard(core, o1, fbD, new List<Entity> { o2 }), "④ 火球D打出");
                    GameActions.DrainStack(core);
                }
                finally { ResponseWindowService.AiResponder = null; }
                Assert(core.ZoneManager.GetCards(o2, Zone.Exile).Contains(neD), "④ 效果无效已进除外区（被发动无效）");
                Assert(core.ZoneManager.GetCards(o1, Zone.Exile).Contains(naD), "④ 发动无效已进除外区");
                Assert(o2.Life == life0 - 1, $"④ 火球照常结算 1 伤（life {life0}→{o2.Life}）");
                Teardown();

                // ---------- ⑤ 无效果无效候选：不开窗 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbE = Spell("NG_FB_E", "探针火球E", 0, ddRow, o1, "双方战场:生物；双方角色");
                life0 = o2.Life;
                Assert(!GameActions.HasNegateEffectCandidate(core), "⑤ 无人持有效果无效（探针=false）");
                Assert(GameActions.PlayCard(core, o1, fbE, new List<Entity> { o2 }), "⑤ 火球E打出");
                GameActions.DrainStack(core);
                Assert(o2.Life == life0 - 1, $"⑤ 火球照常 1 伤（life {life0}→{o2.Life}）");
                Teardown();
            }
            finally { ResponseWindowService.AiResponder = null; Teardown(); }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "两层无效探针：通过" : $"两层无效探针：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        private static GameCore Setup(out Player o1, out Player o2, out Dictionary<ManaType, int> w1, out Dictionary<ManaType, int> w2)
        {
            var core = GameCore.Instance;
            var filler = Enumerable.Range(0, 8).Select(i => new CardData
            {
                ID = "NG_fill_" + i, CardName = "NG填充" + i, Supertype = Cardtype.Creature, Power = 1, Life = 1,
            }).ToList();
            core.InitGame(CardLoader.BuildDeck(filler, 2), CardLoader.BuildDeck(filler, 2), ai1: true, ai2: true);
            o1 = core.Player1;
            o2 = core.Player2;
            o1.IsAI = true;
            o2.IsAI = true;
            foreach (var p in new[] { o1, o2 })
            {
                foreach (var h in core.ZoneManager.GetCards(p, Zone.Hand).ToList())
                    core.ZoneManager.MoveCard(h, p, Zone.Hand, Zone.Exile); // 清手牌（2026-12-25：墓地移除→除外区）
                var pool = core.ElementPool.GetPool(p);
                foreach (ManaType t in Enum.GetValues(typeof(ManaType)))
                    pool.TempElements[t] = 99;
                pool.GlobalTurnIndex = 9;
            }
            w1 = core.ElementPool.GetPool(o1).TempElements;
            w2 = core.ElementPool.GetPool(o2).TempElements;
            _board = new GameBoard.BoardState(core, o1, o2, GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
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
