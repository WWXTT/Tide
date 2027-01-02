using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.Network;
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
    /// ⑥ 直构超速、同一张卡重复声明与自我反制；⑦ 网络反问；⑧ 多步嵌套插入与速度快照；⑨ 返回慢速条目；⑩ 致死状态检查。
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
                Card Spell(string id, string name, AtomicEffectConfig row, Player owner, string domain = null, int invalidBase = 0)
                {
                    var data = new CardData { ID = id, CardName = name, Supertype = Cardtype.Spell };
                    data.Effects.Add(new CardEffectData
                    {
                        Id = id + "_EFF",
                        TriggerTiming = (int)TriggerTiming.Activate_Active,
                        BaseSpeed = invalidBase,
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
                var fbA = Spell("NG_FB_A", "探针火球A", ddRow, o1, "对方战场:生物；对方角色");
                var naA = Spell("NG_NA_A", "探针发动无效A", naRow, o2);
                Assert(GameActions.PlayCard(core, o1, fbA, new List<Entity> { o2 }), "① 火球A打出（发动窗开）");
                Assert(GameActions.PlayCardInResponse(core, o2, naA, new List<Entity> { fbA }, 0, out var r1), $"① 发动窗内打出发动无效（拒因：{r1 ?? "无"}）");
                GameActions.DrainStack(core);
                Assert(o2.Life == life0, $"① 发动无效：无伤害（life {life0}→{o2.Life}）");
                Assert(w1.Values.Sum() == total1 - 1, $"① 发动无效：**对方费用照付**（火球 1 红实扣；钱包 {total1}→{w1.Values.Sum()}）");
                Assert(core.ZoneManager.GetCards(o1, Zone.Exile).Contains(fbA), "① 火球进除外区");
                Teardown();

                // ---------- ② 效果无效不能在发动窗打 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbB = Spell("NG_FB_B", "探针火球B", ddRow, o1, "对方战场:生物；对方角色");
                var neB = Spell("NG_NE_B", "探针效果无效B", neRow, o2);
                life0 = o2.Life;
                Assert(GameActions.PlayCard(core, o1, fbB, new List<Entity> { o2 }), "② 火球B打出");
                bool playedNe = GameActions.PlayCardInResponse(core, o2, neB, new List<Entity> { fbB }, 0, out var r2);
                Assert(!playedNe && (r2 ?? "").Contains("结算时连锁"), $"② 发动窗内效果无效被拒（{r2 ?? "竟然成功"}）");
                Assert(!core.ZoneManager.GetCards(o2, Zone.Exile).Contains(neB), "② 效果无效仍在手（未入栈）");
                Teardown();

                // ---------- ③ 效果无效在结算窗打 ----------
                core = Setup(out o1, out o2, out w1, out w2);
                var fbC = Spell("NG_FB_C", "探针火球C", ddRow, o1, "对方战场:生物；对方角色");
                var neC = Spell("NG_NE_C", "探针效果无效C", neRow, o2);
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
                var fbD = Spell("NG_FB_D", "探针火球D", ddRow, o1, "对方战场:生物；对方角色");
                var neD = Spell("NG_NE_D", "探针效果无效D", neRow, o2);
                var naD = Spell("NG_NA_D", "探针发动无效D", naRow, o1);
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
                var fbE = Spell("NG_FB_E", "探针火球E", ddRow, o1, "对方战场:生物；对方角色");
                life0 = o2.Life;
                Assert(!GameActions.HasNegateEffectCandidate(core), "⑤ 无人持有效果无效（探针=false）");
                Assert(GameActions.PlayCard(core, o1, fbE, new List<Entity> { o2 }), "⑤ 火球E打出");
                GameActions.DrainStack(core);
                Assert(o2.Life == life0 - 1, $"⑤ 火球照常 1 伤（life {life0}→{o2.Life}）");
                Teardown();

                core = Setup(out o1, out o2, out w1, out w2);
                var raw = Spell("NG_RAW", "超速奇迹", ddRow, o1, "对方角色", 1);
                var rawE = Spell("NG_BAD_NE", "超速效果无效", neRow, o2, invalidBase: 2);
                var rawA = Spell("NG_BAD_NA", "超速发动无效", naRow, o2, invalidBase: 1);
                var own = Spell("NG_SELF", "己方效果无效", neRow, o1);
                var hit = Spell("NG_HIT", "探针火球", ddRow, o1, "对方角色");
                Assert(!GameActions.PlayCard(core, o1, raw, new List<Entity> { o2 })
                    && !core.StackEngine.PushCardCast(raw, o1, null) && core.StackEngine.IsEmpty,
                    "⑥ 直构超速奇迹在声明口和入栈口均拒绝");
                Assert(GameActions.PlayCard(core, o1, hit, new List<Entity> { o2 })
                    && !GameActions.HasNegateEffectCandidate(core, core.StackEngine.PeekStack())
                    && !GameActions.PlayCardInResponse(core, o2, rawA, null)
                    && GameActions.CollectAvailableResponses(core, o2).Count == 0
                    && !GameActions.CollectAvailableResponses(core, o1).Any(o => o.SourceCard == hit),
                    "⑥ 非法基速、自己的效果无效和已声明手牌均无窗口");
                GameActions.DrainStack(core);
                Assert(own.GetZone() == Zone.Hand && rawE.GetZone() == Zone.Hand && rawA.GetZone() == Zone.Hand,
                    "⑥ 被拒卡不离手");
                Teardown();

                core = Setup(out o1, out o2, out w1, out w2);
                hit = Spell("NG_NET", "联机火球", ddRow, o1, "对方角色");
                var netE = Spell("NG_NET_NE", "联机效果无效", neRow, o2);
                life0 = o2.Life;
                o1.IsAI = o2.IsAI = false;
                var selector = new NetworkTargetSelector();
                int requests = 0;
                selector.SendAsync = req =>
                {
                    requests++;
                    var snap = NetSnapshotBuilder.Build(core, 1);
                    Assert(req.ChooserSeat == 1 && req.Labels?.Length == 2 && snap.IsResolving
                        && snap.ResolutionMode && snap.WaitingForPlayer && snap.PrioritySeat == 1
                        && snap.DeclaredSpeed == 2 && snap.ProcessingSpeed == 1,
                        "⑦ 处理窗只问对手让过或效果无效，快照区分 2 速声明和 1 速处理");
                    var reply = new MsgSelectResponse { RequestId = req.RequestId, Indices = new[] { 1 } };
                    Assert(!selector.TryComplete(reply, 0, out _) && selector.TryComplete(reply, 1, out _),
                        "⑦ 错座不能代选，持有者可正常应答");
                    return Cysharp.Threading.Tasks.UniTask.CompletedTask;
                };
                selector.Attach();
                try
                {
                    Assert(GameActions.PlayCard(core, o1, hit, new List<Entity> { o2 }), "⑦ 联机火球上栈");
                    GameActions.SettleResponseWindowAsync(core).GetAwaiter().GetResult();
                    Assert(requests == 1 && !selector.HasPending && netE.GetZone() == Zone.Exile
                        && o2.Life == life0 && core.StackEngine.IsEmpty, "⑦ 联机应答真实结算，无残留反问");
                }
                finally { selector.Detach(); Teardown(); }

                CheckInsertions();

                // 合法的 1 速普通奇迹，上面压一张 2 速奇迹，回到底层再开「效果无效」。
                core = Setup(out o1, out o2, out w1, out w2);
                var low = (CardWrapper)Spell("NG_LOW", "慢速奇迹", ddRow, o1, "对方角色");
                low.GetData().Effects.Add(new CardEffectData
                {
                    Id = "NG_DRAW", TriggerTiming = (int)TriggerTiming.Activate_Active, SelectionMode = -1,
                    AtomicEffects = new List<AtomicEffectEntry> { new AtomicEffectEntry {
                        refId = AtomicEffectTable.GetByType(AtomicEffectType.DrawCard).HashId, value = 1 } },
                });
                var high = Spell("NG_HIGH", "快速奇迹", ddRow, o2, "对方角色");
                var other = Spell("NG_OTHER", "普通响应", ddRow, o2, "对方角色");
                var negate = Spell("NG_PEAK_NE", "效果无效", neRow, o2);
                int before1 = o1.Life, before2 = o2.Life;
                bool lowerAsked = false;
                ResponseWindowService.AiResponder = (game, holder, options) =>
                {
                    var engine = game.StackEngine;
                    if (!engine.ResolutionMode || engine.PeekStack()?.Source != low) return null;
                    lowerAsked = true;
                    Assert(engine.SpeedCounter.ProcessingSpeed == 0 && options.All(o => o.SourceCard == negate)
                        && !GameActions.PlayCardInResponse(game, holder, other, new List<Entity> { o1 }),
                        "⑨ 返回慢速条目后仅允许效果无效，直接提交普通奇迹也被拒");
                    return options.FirstOrDefault(o => o.SourceCard == negate);
                };
                Assert(GameActions.PlayCard(core, o1, low, new List<Entity> { o2 })
                    && GameActions.PlayCardInResponse(core, o2, high, new List<Entity> { o1 }), "⑨ 快慢奇迹声明成功");
                GameActions.SettleResponseWindowAsync(core).GetAwaiter().GetResult();
                Assert(lowerAsked && o1.Life == before1 - 1 && o2.Life == before2 && negate.GetZone() == Zone.Exile
                    && other.GetZone() == Zone.Hand, "⑨ 上层照常结算，下层被无效，普通奇迹仍在手");
                ResponseWindowService.AiResponder = null;
                Teardown();

                core = Setup(out o1, out o2, out w1, out w2);
                var lethal = (CardWrapper)Spell("NG_LETHAL", "致死伤害", ddRow, o1, "对方角色");
                lethal.GetData().Effects[0].AtomicEffects[0].value = o2.Life + 1;
                Assert(GameActions.PlayCard(core, o1, lethal, new List<Entity> { o2 }), "⑩ 致死奇迹声明成功");
                var stack = core.StackEngine;
                stack.PlayerPass(stack.CurrentPriorityHolder).GetAwaiter().GetResult();
                stack.PlayerPass(stack.CurrentPriorityHolder).GetAwaiter().GetResult();
                Assert(core.IsGameOver && stack.IsEmpty && !stack.WaitingForPlayer, "⑩ 状态检查直接判负，不再开放救场窗");
                Teardown();
            }
            finally { ResponseWindowService.AiResponder = null; Teardown(); }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "两层无效探针：通过" : $"两层无效探针：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // 以执行事件而非 Push 次序核对 B1 → C1 → D → C2 → B2 → A。
        private static void CheckInsertions()
        {
            var core = Setup(out var a, out var b, out _, out _);
            AtomicEffectEntry Atom(AtomicEffectType type, int value, string domain = null)
                => new AtomicEffectEntry { refId = AtomicEffectTable.GetByType(type).HashId, value = value, domain = domain };
            AtomicEffectEntry Damage(int value) => Atom(AtomicEffectType.DealDamage, value, "对方角色");
            Card Make(string id, Player owner, TriggerTiming timing, params AtomicEffectEntry[] steps)
            {
                bool unit = timing != TriggerTiming.Activate_Active;
                var data = new CardData
                {
                    ID = id, CardName = id, Supertype = unit ? Cardtype.Creature : Cardtype.Spell,
                    Power = unit ? 1 : 0, Life = unit ? 3 : 0, Stamina = unit ? 2 : null,
                };
                data.Effects.Add(new CardEffectData
                {
                    Id = id + "_FX", SelectionMode = -1, TriggerTiming = (int)timing,
                    ActivationType = (int)(unit ? EffectActivationType.Automatic : EffectActivationType.Voluntary),
                    Steps = steps.Select(atom => new EffectStepData { kind = 0, atomic = atom }).ToList(),
                });
                // A 选一档造成伤害，另一个合法槽将发动速度降至 1。
                if (id == "A") data.Effects.Add(new CardEffectData
                {
                    Id = "A_DRAW", SelectionMode = -1, TriggerTiming = (int)TriggerTiming.Activate_Active,
                    AtomicEffects = new List<AtomicEffectEntry> { Atom(AtomicEffectType.DrawCard, 1) },
                });
                var card = new CardWrapper(data);
                card.SetController(owner);
                core.ZoneManager.GetZoneContainer(owner).Add(card, unit ? Zone.Battlefield : Zone.Hand);
                if (unit)
                {
                    var def = GameActions.GetCardEffectDefinitions(card).First();
                    def.ElementCostPrepaid = true;
                    core.TriggerEngine.RegisterEffect(def, card, owner);
                }
                return card;
            }
            var x = Make("A", a, TriggerTiming.Activate_Active, Damage(1));
            var y = Make("B", b, TriggerTiming.Activate_Active, Atom(AtomicEffectType.DrawCard, 1), Damage(2));
            var c = Make("C", b, TriggerTiming.OnDraw, Atom(AtomicEffectType.DealDamage, 1, "对方战场:生物"), Damage(3));
            var d = Make("D", a, TriggerTiming.OnTakeDamage, Damage(4));
            var order = new List<string>();
            var frames = new List<string>();
            void Record(string step)
            {
                var frame = NetSnapshotBuilder.Build(core, 0);
                order.Add(step);
                frames.Add($"{frame.ProcessingStack.Length}/{frame.ProcessingSpeed}");
            }
            Action<CardDrawEvent> draw = e => Record("抽牌");
            // 奇迹伤害的事件源可能是玩家，实际执行卡以正在处理的条目为准。
            Action<AtomicDamageEvent> damage = e =>
                Record((core.StackEngine.ProcessingStack.Last().Source as Card)?.ID + e.Damage);
            EventManager.Instance.Subscribe(draw);
            EventManager.Instance.Subscribe(damage);
            try
            {
                ResponseWindowService.AiResponder = (game, seat, options) => null;
                Assert(GameActions.PlayCard(core, a, x, new List<Entity> { b })
                    && GameActions.PlayCardInResponse(core, b, y, new List<Entity> { a }), "⑧ 1 速 A 接 2 速 B");
                var before = NetSnapshotBuilder.Build(core, 0);
                Assert(before.StackV2.Select(i => i.ActivationSpeed).SequenceEqual(new[] { 1, 2 })
                    && before.StackV2.Select(i => i.ProcessingSpeed).SequenceEqual(new[] { 0, 1 }),
                    "⑧ 快照逐条保留声明和处理速度");
                GameActions.SettleResponseWindowAsync(core).GetAwaiter().GetResult();
                Assert(string.Join(",", order) == "抽牌,C1,D4,C3,B2,A1", "⑧ 嵌套步骤顺序 " + string.Join(" → ", order));
                Assert(string.Join(",", frames) == "1/1,2/0,3/0,2/0,1/1,1/0",
                    "⑧ 插入后恢复各自的处理速度 " + string.Join(" → ", frames));
                var end = NetSnapshotBuilder.Build(core, 0);
                Assert(c.GetStamina() == 1 && d.GetStamina() == 1 && end.StackV2.Length == 0
                    && end.ProcessingStack.Length == 0 && end.DeclaredSpeed == 0 && end.ProcessingSpeed == 0,
                    "⑧ 两次自动效果各付一次体力，栈和速度复位");
            }
            finally
            {
                EventManager.Instance.Unsubscribe(draw);
                EventManager.Instance.Unsubscribe(damage);
                ResponseWindowService.AiResponder = null;
                Teardown();
            }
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
