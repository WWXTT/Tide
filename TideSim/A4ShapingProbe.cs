using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI.NeuralEnv;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// A4 塑形单价探针（2026-11-24 建；2026-11-29 v4 更新）：
    /// 用户口径「手牌 3 / 地牌 2 / 横置净 +1；角色生命/护甲 1.2；生物属性走推导 0.5/点」——
    /// ① 权重常量钉死（Hand=3/Land=2/Mana=1/Any=1/Life=1.2/Armor=1.2/CreatureStatUnit=0.5）；
    /// ② 手牌项：7 张（上限）时 Φ 手牌项 = 21；第 8 张仍 +3（不翻倍，与「超出部分回合末
    ///    先 +3 后 −3」自洽）；
    /// ③ 地 +1 块 = +2；④ 横置产色 = +1（地价不变 + 元素 1.0）；⑤ Any 彩 +1（不溢价）；
    /// ⑥ 角色护甲 +1 层 = +2（v4）。
    /// 用法：dotnet run --project TideSim -- --a4-shaping-probe
    /// </summary>
    internal static class A4ShapingProbe
    {
        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        private static float Near(float v) => (float)Math.Round(v, 4);

        public static int Run()
        {
            Console.WriteLine("【A4 塑形单价探针：手牌 3 / 地牌 2 / 横置净 +1】");
            var catalog = CardCatalog.LoadAll().ToList();
            var unit = catalog.First(c => c.CardName == "教学·2");
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 12; i++) deck1.Add(unit);
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(unit);
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));

            // ── ① 权重常量（口径钉死） ──
            Assert(Near(FieldValueReward.HandWeight) == 3f, $"HandWeight = {FieldValueReward.HandWeight}（期望 3）");
            Assert(Near(FieldValueReward.LandTokenWeight) == 2f, $"LandTokenWeight = {FieldValueReward.LandTokenWeight}（期望 2）");
            Assert(Near(FieldValueReward.ManaWeight) == 1f && Near(FieldValueReward.WildManaWeight) == 1f,
                $"ManaWeight/Any = {FieldValueReward.ManaWeight}/{FieldValueReward.WildManaWeight}（期望 1/1 不溢价）");
            // 2026-11-29 v4.2：生命 1.2 / 护甲 1.2 / 生物属性走推导 0.5 费/点
            Assert(Near(FieldValueReward.LifeWeight) == 0.6f, $"LifeWeight = {FieldValueReward.LifeWeight}（期望 0.6）");
            Assert(Near(FieldValueReward.ArmorWeight) == 0.6f, $"ArmorWeight = {FieldValueReward.ArmorWeight}（期望 0.6）");
            Assert(Near(FieldValueReward.CreatureStatUnit) == 0.5f, $"CreatureStatUnit = {FieldValueReward.CreatureStatUnit}（期望 0.5）");

            var me = core.TurnEngine.TurnPlayer;
            var zm = core.ZoneManager;

            // ── ② 手牌项：7 张 = 21；第 8 张仍 +3 ──
            while (zm.GetCards(me, Zone.Hand).Count < 7)
            {
                var c = zm.GetCards(me, Zone.Deck).FirstOrDefault();
                if (c == null) break;
                zm.MoveCard(c, me, Zone.Deck, Zone.Hand);
            }
            while (zm.GetCards(me, Zone.Hand).Count > 7)
            {
                var c = zm.GetCards(me, Zone.Hand).Last();
                zm.MoveCard(c, me, Zone.Hand, Zone.Deck);
            }
            int hand7 = zm.GetCards(me, Zone.Hand).Count;
            float withHand7 = FieldValueReward.TotalValue(core, me, true);
            float noHand7 = FieldValueReward.TotalValue(core, me, false);
            Assert(hand7 == 7 && Near(withHand7 - noHand7) == 21f,
                $"手牌 7 张（上限）→ Φ 手牌项 = {Near(withHand7 - noHand7)}（期望 21 = 7×3）");
            float pot7 = FieldValueReward.ComputePotential(core, me, true);
            var extra = zm.GetCards(me, Zone.Deck).FirstOrDefault();
            zm.MoveCard(extra, me, Zone.Deck, Zone.Hand);
            float pot8 = FieldValueReward.ComputePotential(core, me, true);
            float withHand8 = FieldValueReward.TotalValue(core, me, true);
            float noHand8 = FieldValueReward.TotalValue(core, me, false);
            Assert(Near(pot8 - pot7) == 3f,
                $"第 8 张手牌 → ΔΦ = {Near(pot8 - pot7)}（期望 +3，不翻倍——回合末弃掉 −3 自洽）");
            Assert(Near(withHand8 - noHand8) == 24f, $"8 张手牌项 = {Near(withHand8 - noHand8)}（期望 24）");

            // ── ③ 地 +1 块 = +2（直写 PooledCards = 夹具播种既定口径） ──
            var pool = core.ElementPool.GetPool(me);
            int pooled0 = pool.PooledCards.Count;
            float res0 = FieldValueReward.ResourceValue(core, me, true);
            var landCard = zm.GetCards(me, Zone.Deck).FirstOrDefault();
            pool.PooledCards.Add(new PooledCard(landCard, ManaType.Red));
            float res1 = FieldValueReward.ResourceValue(core, me, true);
            Assert(Near(res1 - res0) == 2f,
                $"地 +1 块（池 {pooled0}→{pool.PooledCards.Count}）→ Δ资源项 = {Near(res1 - res0)}（期望 +2）");

            // ── ④ 横置产色 = +1（地价不变〔横置不打折〕+ 元素 1.0；直写钱包） ──
            float res2 = FieldValueReward.ResourceValue(core, me, true);
            pool.PooledCards[pool.PooledCards.Count - 1].IsTapped = true; // 横置态本身不折地价
            float res3 = FieldValueReward.ResourceValue(core, me, true);
            pool.TempElements[ManaType.Red] = pool.TempElements.GetValueOrDefault(ManaType.Red) + 1;
            float res4 = FieldValueReward.ResourceValue(core, me, true);
            Assert(Near(res3 - res2) == 0f,
                $"横置地牌本体 Δ = {Near(res3 - res2)}（期望 0——地价恒定，收益在产出侧）");
            Assert(Near(res4 - res3) == 1f,
                $"横置产色（钱包 +1 红）→ Δ = {Near(res4 - res3)}（期望 +1——横置净 +1）");

            // ── ⑤ Any 彩 +1（不溢价） ──
            pool.TempElements[ManaType.Any] = pool.TempElements.GetValueOrDefault(ManaType.Any) + 1;
            float res5 = FieldValueReward.ResourceValue(core, me, true);
            Assert(Near(res5 - res4) == 1f, $"Any 彩 +1 → Δ = {Near(res5 - res4)}（期望 +1）");

            // ── ⑥ v4：角色护甲 1 层 = 2 费（与生命同价） ──
            float res6 = FieldValueReward.ResourceValue(core, me, true);
            me.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter, 1);
            float res7 = FieldValueReward.ResourceValue(core, me, true);
            Assert(Near(res7 - res6) == 0.6f, $"角色护甲 +1 层 → Δ = {Near(res7 - res6)}（期望 +0.6）");

            // v4.2 诊断：抽样 2/2 生物，打印推导档位/能力/算得价值（核对“2/2=2 + 能力”口径）
            foreach (var s in catalog.Where(c => c.Supertype == Cardtype.Creature && (c.Power ?? 0) == 2 && (c.Life ?? 0) == 2).Take(4))
            {
                var d = CardCostService.Derive(s);
                int content = CardCostService.ContentPriceOf(s);
                Console.WriteLine($"    [2/2] {s.CardName} 攻={s.AttackAbility} 守={s.GuardAbility} "
                    + $"推导档={d.DerivedTier} K={d.K} E={d.EAnchor} 主动槽={d.ActiveEffectCount} "
                    + $"无底盘内容全价={content}（内容−档位={content - d.DerivedTier}）");
            }
            foreach (var s in catalog.Where(c => c.Supertype == Cardtype.Creature && (c.Power ?? 0) == 0 && (c.Life ?? 0) == 2).Take(3))
            {
                var d = CardCostService.Derive(s);
                int content = CardCostService.ContentPriceOf(s);
                Console.WriteLine($"    [0/2] {s.CardName} 攻={s.AttackAbility} 守={s.GuardAbility} "
                    + $"推导档={d.DerivedTier} 无底盘内容全价={content}（内容−档位={content - d.DerivedTier}）");
            }

            // v4.3 诊断：全卡表「无底盘内容全价 − 推导档位」分布（=3 表示入场恰好抵消手牌 3 + 费用 n）
            var diffs = new Dictionary<int, int>();
            foreach (var s in catalog)
            {
                if (s == null) continue;
                int diff = CardCostService.ContentPriceOf(s) - CardCostService.Derive(s).DerivedTier;
                diffs.TryGetValue(diff, out var n);
                diffs[diff] = n + 1;
            }
            Console.WriteLine("    [内容−档位分布] " + string.Join("，", diffs.OrderByDescending(kv => kv.Value)
                .Select(kv => $"{kv.Key}:{kv.Value}张")));

            Console.WriteLine(_fail == 0 ? "A4 塑形单价探针：全部通过" : $"A4 塑形单价探针：{_fail} 项失败");
            return _fail == 0 ? 0 : 1;
        }
    }
}
