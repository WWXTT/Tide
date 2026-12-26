using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI.NeuralEnv;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 动作预测 S1/S2 探针（2026-11-29）：CardPlayability 的 mask/fixable 在夹具局面下的读数，
    /// 以及 S2 的观测契约（LayoutVersion 27 / NCard 160——v27=2026-12-25 定稿版迁移）与 FillPlayability 写入范围。
    /// 用法：dotnet run --project TideSim -- --playability-probe
    /// </summary>
    internal static class PlayabilityProbe
    {
        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            Console.WriteLine("【动作预测 S1/S2：CardPlayability mask/fixable + 观测布局 v27】");
            var catalog = CardCatalog.LoadAll().ToList();

            // ── S2 布局常量（v26 2026-12-07：卡特征 160、卡槽 193、globals 115——+3 key 计数 + M1Done + M2KeyReady；
            //    [158] unmetMask/[159] fixable 自 v23）。布局升版时本断言必须同批改（2026-12-25 探针对齐到 v27：
            //    定稿版三项迁移——槽 [36..65] 墓地→除外区溢出段、英雄技能块/手牌上限/墓地计数 globals 位置零、
            //    卡特征 [6] 横置→力竭 & [7] canAttack 改体力闸；维度全部保留，NCard/卡槽/NGlobal/NAction 不变）──
            Assert(TideObservation.LayoutVersion == 27 && TideObservation.NCard == 160
                && TideObservation.UnmetMaskSlot == 158 && TideObservation.FixableSlot == 159
                && TideObservation.NGlobal == 115 && TideObservation.NAction == 26
                && TideObservation.MaxCardsTotal == 193,
                $"[S2-0] 布局 v27 常量：layout={TideObservation.LayoutVersion} NCard={TideObservation.NCard}"
                + $" 槽=[{TideObservation.UnmetMaskSlot}]/[{TideObservation.FixableSlot}]"
                + $" NGlobal={TideObservation.NGlobal} NAction={TideObservation.NAction}"
                + $" MaxCardsTotal={TideObservation.MaxCardsTotal}");
            var unit = catalog.First(c => c.CardName == "教学生物·2");
            var core = GameCore.Instance;
            var deck1 = Enumerable.Repeat(unit, 12).ToList();
            var deck2 = Enumerable.Repeat(unit, 8).ToList();
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));

            var me = core.TurnEngine.TurnPlayer;
            var zm = core.ZoneManager;
            var pool = core.ElementPool.GetPool(me);
            while (zm.GetCards(me, Zone.Hand).Count < 5)
            {
                var c = zm.GetCards(me, Zone.Deck).FirstOrDefault();
                if (c == null) break;
                zm.MoveCard(c, me, Zone.Deck, Zone.Hand);
            }
            var card = zm.GetCards(me, Zone.Hand).FirstOrDefault();
            var cost = GameActions.GetCardCost(card);
            Console.WriteLine($"    夹具卡：{unit.CardName} 费用={cost.Total} 非零色={string.Join(",", cost.NonzeroColors())}");

            // A) 空池 → 费用不足（总量 0 < 费用）
            pool.TempElements.Clear();
            var (mA, fA) = CardPlayability.Evaluate(core, me, card, hasActionRow: true);
            Assert((mA & CardPlayability.ReasonCost) != 0,
                $"[A] 空池 → mask={mA} fixable={fA}（期望 费用不足；fixable 由地牌余位/手牌决定）");

            // B) 付得起但没有动作行 → 目标不合法
            foreach (var c in cost.NonzeroColors()) pool.TempElements[c] = (int)Math.Ceiling(cost[c]); // 逐色注资（彩元素已删）
            var (mB, fB) = CardPlayability.Evaluate(core, me, card, hasActionRow: false);
            Assert((mB & CardPlayability.ReasonTarget) != 0 || mB == 0,
                $"[B] 付得起、无动作行 → mask={mB}（期望 目标不合法=4；若代价闸另拦则打印）");

            // C) 付得起 + 有动作行 → 0（干净可打）
            var (mC, fC) = CardPlayability.Evaluate(core, me, card, hasActionRow: true);
            Assert(mC == 0 && !fC, $"[C] 付得起、有动作行 → mask={mC} fixable={fC}（期望 0/0）");

            // E) 空池 + 手里只剩被评估的这张卡 → 费用不足且不可修（不能拿自己垫地）
            pool.TempElements.Clear();
            foreach (var h in zm.GetCards(me, Zone.Hand).ToList())
                if (!ReferenceEquals(h, card)) zm.MoveCard(h, me, Zone.Hand, Zone.Deck);
            var (mE, fE) = CardPlayability.Evaluate(core, me, card, hasActionRow: true);
            Assert((mE & CardPlayability.ReasonCost) != 0 && !fE,
                $"[E] 空池+无他牌可垫 → mask={mE} fixable={fE}（期望 费用不足/不可修）");

            // D) 总量够但颜色不对 → 缺色（换一张带彩色的卡；Gray 是通用费，任何色都能付）
            var tinted = catalog.FirstOrDefault(c =>
            {
                if (c.Supertype != Cardtype.Creature) return false;
                var dc = CardCostService.Derive(c)?.DerivedCost;
                return dc != null && dc.NonzeroColors().Any(x =>
                    x == ManaType.Red || x == ManaType.Blue || x == ManaType.Green);
            });
            if (tinted != null)
            {
                var d1 = Enumerable.Repeat(tinted, 12).ToList();
                var d2 = Enumerable.Repeat(tinted, 8).ToList();
                core.InitGame(CardLoader.BuildDeck(d1, 1), CardLoader.BuildDeck(d2, 1));
                var me2 = core.TurnEngine.TurnPlayer;
                var zm2 = core.ZoneManager;
                for (int i = 0; i < 5; i++)
                {
                    var top = zm2.GetCards(me2, Zone.Deck).FirstOrDefault();
                    if (top == null) break;
                    zm2.MoveCard(top, me2, Zone.Deck, Zone.Hand);
                }
                var card2 = zm2.GetCards(me2, Zone.Hand).FirstOrDefault();
                var cost2 = card2 != null ? GameActions.GetCardCost(card2) : null;
                var need = cost2?.NonzeroColors().FirstOrDefault(x =>
                    x == ManaType.Red || x == ManaType.Blue || x == ManaType.Green) ?? ManaType.Gray;
                bool hasNeed = need == ManaType.Red || need == ManaType.Blue || need == ManaType.Green;
                if (card2 != null && hasNeed)
                {
                    var wrongColor = need == ManaType.Red ? ManaType.Blue : ManaType.Red;
                    var pool2 = core.ElementPool.GetPool(me2);
                    pool2.TempElements.Clear();
                    pool2.TempElements[wrongColor] = (int)Math.Ceiling(cost2.Total);
                    var (mD, fD) = CardPlayability.Evaluate(core, me2, card2, hasActionRow: true);
                    Assert((mD & CardPlayability.ReasonColor) != 0,
                        $"[D] {tinted.CardName} 需 {need}，只给 {wrongColor}×{cost2.Total} → mask={mD}（期望 缺色=2）");
                }
                else
                {
                    Console.WriteLine($"    [D] 跳过：{tinted.CardName} 运行时无彩色费用");
                }
            }

            // F) 代价未满足（8）：找一张带 payload 的卡，空场（没有牺牲目标）时应判代价闸失败
            var payloadCard = catalog.FirstOrDefault(c =>
                c.Effects != null && c.Effects.Any(e =>
                    e?.Costs != null && e.Costs.Any(x => x != null && x.AllPayloads().Count > 0)));
            if (payloadCard != null)
            {
                var p1 = Enumerable.Repeat(payloadCard, 12).ToList();
                var p2 = Enumerable.Repeat(payloadCard, 8).ToList();
                core.InitGame(CardLoader.BuildDeck(p1, 1), CardLoader.BuildDeck(p2, 1));
                var me3 = core.TurnEngine.TurnPlayer;
                var zm3 = core.ZoneManager;
                for (int i = 0; i < 5; i++)
                {
                    var top = zm3.GetCards(me3, Zone.Deck).FirstOrDefault();
                    if (top == null) break;
                    zm3.MoveCard(top, me3, Zone.Deck, Zone.Hand);
                }
                var card3 = zm3.GetCards(me3, Zone.Hand).FirstOrDefault();
                var cost3 = card3 != null ? GameActions.GetCardCost(card3) : null;
                var pool3 = core.ElementPool.GetPool(me3);
                pool3.TempElements.Clear();
                if (cost3 != null)
                    foreach (var c in cost3.NonzeroColors()) pool3.TempElements[c] = (int)Math.Ceiling(cost3[c]);
                var (mF, fF) = CardPlayability.Evaluate(core, me3, card3, hasActionRow: true);
                Console.WriteLine($"    [F] 带代价卡 {payloadCard.CardName}（空场）→ mask={mF} fixable={fF}"
                    + "（参考读数、不设断言；代价位断言见 [G]）");
            }
            else
            {
                Console.WriteLine("    [F] 跳过：卡表里没找到带 payload 的卡");
            }

            // G) 用户指定夹具：3 红地、场上无生物，手牌血偿 → 元素够但代价（消灭己方生物）付不出 = 8
            var blood = catalog.FirstOrDefault(c => c.CardName == "血偿");
            if (blood != null)
            {
                var b1 = Enumerable.Repeat(blood, 12).ToList();
                var b2 = Enumerable.Repeat(blood, 8).ToList();
                core.InitGame(CardLoader.BuildDeck(b1, 1), CardLoader.BuildDeck(b2, 1));
                var me4 = core.TurnEngine.TurnPlayer;
                var zm4 = core.ZoneManager;
                var pool4 = core.ElementPool.GetPool(me4);
                pool4.PooledCards.Clear();
                pool4.TempElements.Clear();
                // 3 点红费（T1 地牌上限=1，夹具放不下 3 块红地；用临时红元素等价提供费用，
                //   “3 红地”盘面留到 Unity 场景夹具验证——本探针只验代价位）
                pool4.TempElements[ManaType.Red] = 3;
                // 手牌：血偿
                var top = zm4.GetCards(me4, Zone.Deck).FirstOrDefault();
                if (top != null) zm4.MoveCard(top, me4, Zone.Deck, Zone.Hand);
                var card4 = zm4.GetCards(me4, Zone.Hand).FirstOrDefault();
                var cost4 = card4 != null ? GameActions.GetCardCost(card4) : null;
                if (cost4 != null)
                    Console.WriteLine($"    [G] 血偿费用={cost4.Total} 分色=" + string.Join(",",
                        cost4.NonzeroColors().Select(c => $"{c}:{cost4[c]}")));
                var bd = CardCostService.Derive(blood);
                Console.WriteLine($"    [G] 推导拆分：S={bd.S} K={bd.K} E={bd.EAnchor} P={bd.PayloadApplied} "
                    + $"D={bd.DerivedTier}/{bd.DerivedTotal}");
                var (mG, fG) = CardPlayability.Evaluate(core, me4, card4, hasActionRow: true);
                Assert((mG & CardPlayability.ReasonPayload) != 0,
                    $"[G] 3 红地 + 空场 + 血偿 → mask={mG} fixable={fG}（期望 代价未满足=8：没有可牺牲生物）");
            }
            else
            {
                Console.WriteLine("    [G] 跳过：卡表没找到「血偿」");
            }

            // H) S2 观测回填（FillPlayability）：写入范围=己方手牌+战场，其余区/对方恒 0；空池 → 手牌 mask=1
            {
                var dimCard = catalog.First(c => c.CardName == "教学生物·2");
                core.InitGame(CardLoader.BuildDeck(Enumerable.Repeat(dimCard, 12).ToList(), 1),
                              CardLoader.BuildDeck(Enumerable.Repeat(dimCard, 8).ToList(), 1));
                var me5 = core.TurnEngine.TurnPlayer;
                var zm5 = core.ZoneManager;
                while (zm5.GetCards(me5, Zone.Hand).Count < 4)
                {
                    var top5 = zm5.GetCards(me5, Zone.Deck).FirstOrDefault();
                    if (top5 == null) break;
                    zm5.MoveCard(top5, me5, Zone.Deck, Zone.Hand);
                }
                // 除外区放一张（范围外区：应恒 0——旧实现按 controller 判会把区外卡写成 4/1）。
                // 2026-12-25 定稿版：墓地移除，区外样本改落 Zone.Exile（观测 zoneKind=9，TideObservation.ZoneKindOf）。
                var toExile = zm5.GetCards(me5, Zone.Hand).LastOrDefault();
                if (toExile != null) zm5.MoveCard(toExile, me5, Zone.Hand, Zone.Exile);
                // 清空临时元素（不 Clear 字典：WriteGlobals g[17..22] 直接索引四色键，字典缺键会抛
                //  KeyNotFound——生产侧从未 Clear/Remove，这里按值清零以保持同一字典形态）
                var pool5 = core.ElementPool.GetPool(me5);
                foreach (var key in pool5.TempElements.Keys.ToList()) pool5.TempElements[key] = 0;
                for (int i = 0; i <= (int)ManaType.Green; i++)
                    if (!pool5.TempElements.ContainsKey((ManaType)i)) pool5.TempElements[(ManaType)i] = 0;

                var obs = TideObservation.Build(core, me5, false, null);
                var legal = new LegalActionEnumerator();
                legal.Enumerate(core, me5);
                obs.FillPlayability(core, me5, legal);

                int handRows = 0, handCost = 0, deckRows = 0, deckBad = 0;
                int exileRows = 0, exileBad = 0, oppRows = 0, oppBad = 0;
                for (int s = 0; s < TideObservation.MaxCardsTotal; s++)
                {
                    int b = s * TideObservation.NCard;
                    if (obs.Cards[b] < 0.5f) continue; // 空槽
                    int zk = (int)obs.Cards[b + TideObservation.ZoneKindSlot];
                    bool own = obs.Cards[b + 1] < 0.5f;
                    int mask = (int)obs.Cards[b + TideObservation.UnmetMaskSlot];
                    int fix = (int)obs.Cards[b + TideObservation.FixableSlot];
                    if (own && zk == 2)
                    {
                        handRows++;
                        if ((mask & CardPlayability.ReasonCost) != 0) handCost++;
                    }
                    else if (own && (zk == 6 || zk == 7)) { deckRows++; if (mask != 0 || fix != 0) deckBad++; }
                    else if (own && zk == 9) { exileRows++; if (mask != 0 || fix != 0) exileBad++; } // 9=除外区
                    else if (!own) { oppRows++; if (mask != 0 || fix != 0) oppBad++; }
                }
                Console.WriteLine($"    [H] 行数：手牌={handRows}（费用不足 {handCost}）牌库块={deckRows} "
                    + $"除外区={exileRows} 对方={oppRows}");
                Assert(handRows > 0 && handCost == handRows,
                    $"[H] 空池 → 己方手牌 [158] 全含费用不足位（{handCost}/{handRows}）");
                Assert(deckRows > 0 && deckBad == 0, $"[H] 牌库块范围外恒 0（{deckRows} 行，越界 {deckBad}）");
                Assert(exileRows > 0 && exileBad == 0, $"[H] 除外区范围外恒 0（{exileRows} 行，越界 {exileBad}）");
                Assert(oppBad == 0, $"[H] 对方卡恒 0（{oppRows} 行，越界 {oppBad}）");
            }

            Console.WriteLine(_fail == 0 ? "动作预测 S1/S2 探针：全部通过" : $"动作预测 S1/S2 探针：{_fail} 项失败");
            return _fail == 0 ? 0 : 1;
        }
    }
}
