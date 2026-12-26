using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI.NeuralEnv;
using CardCore.Attribute; // 体力规则扩展（StaminaRules：2026-12-25 横置改耗体，⑨ 力竭 −0.5 探针读数）
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// A4 塑形单价探针（2026-11-24 建；2026-11-29 v4 更新；2026-12-01 塑形收口更新）：
    /// 用户口径「手牌 3 / 地牌 2 / 横置净 +1；角色生命/护甲 0.6；生物属性走推导 0.5/点」——
    /// ① 权重常量钉死（Hand=3/Land=2/Mana=1/WildMana=1（万能货币权重常量保留；Any 彩元素 2026-12-25 已删）/Life=0.6/Armor=0.6/CreatureStatUnit=0.5）；
    /// ② 手牌项：7 张时 Φ 手牌项 = 21；第 8 张仍 +3（手牌无上限——2026-12-25 定稿版彻底取消，
    ///    旧「超出部分回合末先 +3 后 −3」口径作废，线性不翻倍）；
    /// ③ 地 +1 块 = +2；④ 横置产色 = +1（地价不变 + 元素 1.0）；⑤ 彩元素已删（2026-12-25，Any 不再溢价）；
    /// ⑥ 角色护甲 +1 层 = +0.6（v4.4）；
    /// ⑦ 耐久体（结界）满耐久 = 内容价（指示物不另计），耐久 −2 → −1.0（0.5/点）；
    /// ⑧ 易损 2 层 = −1.0（0.5/层，2026-12-01 起按层）；
    /// ⑨ 衍生物：收费 = 推导+2（卡价口径），**盘面值 = 推导**（+2 只是收费，+1 记在召唤行为上）；
    /// ⑩ **力竭**进 Φ **−0.5**（2026-12-03 B 口径：状态价；2026-12-25 横置改耗体后改读 IsExhausted——
    ///    体力用尽才扣，准备阶段 RestoreToFull 自动回 +0.5；非生物体力上限 0 恒不扣；行为项 −1 已删）。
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
            Console.WriteLine("【A4 塑形单价探针：手牌 3 / 地牌 2 / 地横置净 +1 / 生物力竭 −0.5】");
            var catalog = CardCatalog.LoadAll().ToList();
            var unit = catalog.First(c => c.CardName == "教学生物·2");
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
                $"ManaWeight/WildManaWeight = {FieldValueReward.ManaWeight}/{FieldValueReward.WildManaWeight}（期望 1/1 不溢价；彩元素已删、常量保留）");
            // 2026-11-29 v4.4：生命 0.6 / 护甲 0.6 / 生物属性走推导 0.5 费/点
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
                $"手牌 7 张 → Φ 手牌项 = {Near(withHand7 - noHand7)}（期望 21 = 7×3）");
            float pot7 = FieldValueReward.ComputePotential(core, me, true);
            var extra = zm.GetCards(me, Zone.Deck).FirstOrDefault();
            zm.MoveCard(extra, me, Zone.Deck, Zone.Hand);
            float pot8 = FieldValueReward.ComputePotential(core, me, true);
            float withHand8 = FieldValueReward.TotalValue(core, me, true);
            float noHand8 = FieldValueReward.TotalValue(core, me, false);
            Assert(Near(pot8 - pot7) == 3f,
                $"第 8 张手牌 → ΔΦ = {Near(pot8 - pot7)}（期望 +3，线性不翻倍——手牌无上限，2026-12-25 定稿版）");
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

            // ── ⑤ 彩元素已删（2026-12-25 定稿版）：原「Any 彩 +1 不溢价」段退役，直接以 ④ 读数续算 ──
            float res5 = res4;

            // ── ⑥ v4.4：角色护甲 1 层 = 0.6（与生命同价） ──
            float res6 = FieldValueReward.ResourceValue(core, me, true);
            me.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter, 1);
            float res7 = FieldValueReward.ResourceValue(core, me, true);
            Assert(Near(res7 - res6) == 0.6f, $"角色护甲 +1 层 → Δ = {Near(res7 - res6)}（期望 +0.6）");

            // ── ⑥b 红预组专用生命权重（2026-12-01）：该座位 Φ 双方生命 2.0/点，全局仍 0.6 ──
            int oppLife0 = me.Opponent.Life;
            me.Opponent.Life = oppLife0 - 4; // 造 4 点生命差（随后还原）
            float potDefault = FieldValueReward.ComputePotential(core, me, true);
            float potRed = FieldValueReward.ComputePotential(core, me, true, FieldValueReward.RedAggroLifeWeight);
            float lifeDelta = (FieldValueReward.RedAggroLifeWeight - FieldValueReward.LifeWeight)
                              * (me.GetLife() - me.Opponent.GetLife());
            Assert(Near(potRed - potDefault) == Near(lifeDelta) && Near(lifeDelta) == 5.6f,
                $"红专用生命权重：ΔΦ = {Near(potRed - potDefault)}（期望 {Near(lifeDelta)} = 1.4×4）");
            me.Opponent.Life = oppLife0;

            // ── ⑦ 结界/装备（2026-12-01 用户定案）：值 = Σ自动效果值 + 当前耐久 × 0.5，
            //      自动效果值：分支减费 → 奖励x×0.5；未减费 → 效果原费用；代价 → 效果原费用 ──
            // 取一张「未减费」的结界（教学结界·52：效果原费用 2、耐久 2 → 满 3、1/2 → 2.5）
            var enchData = catalog.First(c => c.CardName == "教学结界·52");
            var ench = new CardWrapper(enchData);
            ench.AddCounters(CardCore.Attribute.CounterRules.DurabilityCounter, enchData.Durability);
            float enchFull = FieldValueReward.CardDynamicValue(core, ench);
            Assert(Near(enchFull) == 3f,
                $"结界「{enchData.CardName}」满耐久 → 值 {Near(enchFull)}（期望 3 = 效果原费用 2 + 耐久 2×0.5）");
            int halfDur = Math.Max(1, enchData.Durability / 2);
            CardCore.Attribute.CounterRules.LoseDurability(core, ench, enchData.Durability - halfDur, "a4-probe");
            float enchPart = FieldValueReward.CardDynamicValue(core, ench);
            Assert(Near(enchPart) == 2.5f,
                $"结界 耐久 {halfDur}/{enchData.Durability} → 值 {Near(enchPart)}（期望 2.5 = 效果 2 + 耐久 1×0.5）");
            // 衍生物结界（潮痕碑：分支奖励 x=2 → 2×0.5=1；耐久 4×0.5=2 → 满 3、2/4 → 2）
            var tokEnchData = catalog.First(c => c.IsTokenTemplate && c.Supertype == Cardtype.Enchantment);
            var tokEnch = new CardWrapper(tokEnchData);
            tokEnch.AddCounters(CardCore.Attribute.CounterRules.DurabilityCounter, tokEnchData.Durability);
            Assert(Near(FieldValueReward.CardDynamicValue(core, tokEnch)) == 3f,
                $"衍生物结界「{tokEnchData.CardName}」满耐久 → 值 {Near(FieldValueReward.CardDynamicValue(core, tokEnch))}"
                + "（期望 3 = 奖励 2×0.5 + 耐久 4×0.5）");
            CardCore.Attribute.CounterRules.LoseDurability(core, tokEnch, tokEnchData.Durability / 2, "a4-probe");
            Assert(Near(FieldValueReward.CardDynamicValue(core, tokEnch)) == 2f,
                $"衍生物结界 耐久减半 → 值 {Near(FieldValueReward.CardDynamicValue(core, tokEnch))}"
                + "（期望 2 = 奖励 1 + 耐久 2×0.5）");

            // ── ⑧ 易损 = 0.5/层（2026-12-01 收口：此前每卡只扣一次） ──
            var vulnData = catalog.First(c => c.CardName == "教学生物·7");
            var plainUnit = new CardWrapper(vulnData);
            var brittleUnit = new CardWrapper(vulnData);
            brittleUnit.AddCounters(CardCore.Attribute.CounterRules.VulnerableCounter, 2);
            float vPlain = FieldValueReward.CardDynamicValue(core, plainUnit);
            float vBrittle = FieldValueReward.CardDynamicValue(core, brittleUnit);
            Assert(Near(vPlain - vBrittle) == 1f,
                $"易损 2 层 → 盘面值 −{Near(vPlain - vBrittle)}（期望 −1.0 = 0.5/层）");

            // ── ⑨ 力竭进 Φ **−0.5**（2026-12-03 B 口径：状态价；2026-12-25 横置改耗体——
            //    CardDynamicValue 末项改读 IsExhausted，SpendStamina 耗尽即扣，准备阶段恢复自动回） ──
            var tapUnit = new CardWrapper(vulnData);
            float untapped = FieldValueReward.CardDynamicValue(core, tapUnit);
            Assert(tapUnit.GetMaxStamina() > 0 && tapUnit.GetStamina() == tapUnit.GetMaxStamina(),
                $"夹具前提：生物体力满额 {tapUnit.GetStamina()}/{tapUnit.GetMaxStamina()}");
            Assert(tapUnit.SpendStamina(tapUnit.GetStamina(), "a4-probe 力竭") && tapUnit.IsExhausted(), "SpendStamina 耗尽 → IsExhausted");
            float tapped = FieldValueReward.CardDynamicValue(core, tapUnit);
            Assert(Near(tapped - untapped) == -0.5f,
                $"力竭 → 盘面值 {Near(tapped - untapped)}（期望 −0.5 = Φ 状态价；准备阶段恢复自动回 +0.5）");
            Assert(tapUnit.RestoreToFull(isTurnStartReset: false) == tapUnit.GetMaxStamina()
                   && Near(FieldValueReward.CardDynamicValue(core, tapUnit) - untapped) == 0f,
                "恢复满额 → 盘面值回满（+0.5 自动回）");
            // 0 值生物力竭同样 −0.5（减在 Math.Max 之后，可为负）：用易损层（0.5/层）把盘面值压到恰 0 再耗尽。
            // 2026-12-25 横置改耗体：非生物体力上限 0 不可力竭——原「潮痕碑横置 −0.5」不再成立，改断言其恒不扣。
            int zeroLayers = (int)Math.Round(untapped / 0.5f);
            var zeroUnit = new CardWrapper(vulnData);
            zeroUnit.AddCounters(CardCore.Attribute.CounterRules.VulnerableCounter, zeroLayers);
            float zeroBase = FieldValueReward.CardDynamicValue(core, zeroUnit);
            Assert(Near(zeroBase) == 0f, $"易损 {zeroLayers} 层把盘面值压到 0（实际 {Near(zeroBase)}）");
            zeroUnit.SpendStamina(zeroUnit.GetStamina(), "a4-probe 力竭");
            Assert(Near(FieldValueReward.CardDynamicValue(core, zeroUnit) - zeroBase) == -0.5f,
                "0 值生物力竭同样 −0.5（减在 Math.Max 之后，可为负）");
            var zeroTok = new CardWrapper(catalog.First(c => c.CardName == "潮痕碑"));
            zeroTok.AddCounters(CardCore.Attribute.CounterRules.DurabilityCounter, 4);
            float tokBefore = FieldValueReward.CardDynamicValue(core, zeroTok);
            Assert(zeroTok.GetMaxStamina() == 0 && !zeroTok.SpendStamina(1, "a4-probe")
                   && Near(FieldValueReward.CardDynamicValue(core, zeroTok) - tokBefore) == 0f,
                "非生物（体力上限 0）不可耗体/力竭：盘面值恒不扣 −0.5（潮痕碑等衍生物建筑）");

            // ── ⑩ 场上无效只有「沉睡」：整卡自动效果不再纳入塑形价 → 扣印刷效果价 E ──
            var effUnitData = catalog.First(c => c.Supertype == Cardtype.Creature
                                                && (CardCostService.Derive(c)?.EAnchor ?? 0) > 0
                                                && !FieldValueReward.IsAuraSource(c));
            var effUnit = new CardWrapper(effUnitData);
            float eAnchor = CardCostService.Derive(effUnitData).EAnchor;
            float beforeSleep = FieldValueReward.CardDynamicValue(core, effUnit);
            effUnit.AddCounters(CardCore.Attribute.KeywordRules.SleepCounter, 1);
            float afterSleep = FieldValueReward.CardDynamicValue(core, effUnit);
            Assert(Near(beforeSleep - afterSleep) == Near(eAnchor),
                $"沉睡 → 值 −{Near(beforeSleep - afterSleep)}（期望 = 印刷效果价 E {eAnchor}）");

            // ── ⑪ 光环/连接源：自身记 0（威胁按受益卡数算，2026-12-01 用户定案） ──
            var auraSrcData = catalog.FirstOrDefault(c => FieldValueReward.IsAuraSource(c));
            if (auraSrcData != null)
            {
                var auraSrc = new CardWrapper(auraSrcData);
                if (auraSrcData.Durability > 0)
                    auraSrc.AddCounters(CardCore.Attribute.CounterRules.DurabilityCounter, auraSrcData.Durability);
                Assert(Near(FieldValueReward.CardDynamicValue(core, auraSrc)) == 0f,
                    $"光环源「{auraSrcData.CardName}」→ 值 {Near(FieldValueReward.CardDynamicValue(core, auraSrc))}（期望 0）");
            }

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

            // 诊断（2026-12-01）：diff≠3 的样本（供「打出来掉分/白赚」归因）
            foreach (var s in catalog
                         .Where(c => c.Supertype != Cardtype.Spell)
                         .Select(c => (c, d: CardCostService.Derive(c)))
                         .Where(t => t.d != null
                                     && CardCostService.ContentPriceOf(t.c) - t.d.DerivedTier != 3)
                         .OrderBy(t => CardCostService.ContentPriceOf(t.c) - t.d.DerivedTier)
                         .Take(6)
                         .Concat(catalog
                             .Where(c => c.Supertype != Cardtype.Spell)
                             .Select(c => (c, d: CardCostService.Derive(c)))
                             .Where(t => t.d != null
                                         && CardCostService.ContentPriceOf(t.c) - t.d.DerivedTier > 3)
                             .OrderByDescending(t => CardCostService.ContentPriceOf(t.c) - t.d.DerivedTier)
                             .Take(4)))
            {
                int content = CardCostService.ContentPriceOf(s.c);
                Console.WriteLine($"    [diff≠3] {s.c.CardName} 内容={content} 收费={s.d.DerivedTotal} 档={s.d.DerivedTier} "
                    + $"内容−收费={content - s.d.DerivedTotal} S={s.d.S} K={s.d.K} E={s.d.EAnchor} 守={s.c.GuardAbility}");
            }

            // v4.3 诊断（2026-12-01）：衍生物口径核对——设计=「无底盘推导费 + 2」的召唤价，
            // Φ 记内容全价 ⇒ 召唤成功净 +1（与横置地 +1 同族）。
            foreach (var s in catalog.Where(c => c.IsTokenTemplate))
            {
                var d = CardCostService.Derive(s);
                float summon = CardCostService.SummonUnitPrice(s);
                Assert(Near(summon - d.DerivedTotal) == 2f,
                    $"衍生物 {s.CardName}：收费 {summon} = 推导 {d.DerivedTotal} + 2（卡价口径）");
                // 盘面值**不分衍生物/使用卡**，按卡型走同一套：生物=内容价、结界=推导×耐久比
                var inst = new CardWrapper(s);
                if (s.Durability > 0)
                    inst.AddCounters(CardCore.Attribute.CounterRules.DurabilityCounter, s.Durability);
                float board = FieldValueReward.CardDynamicValue(core, inst);
                float expect;
                if (s.Supertype == Cardtype.Creature) expect = CardCostService.ContentPriceOf(s);
                else
                {
                    float ev = 0f;
                    foreach (var df in CardEffectConverter.ConvertAll(s.Effects, s.ID))
                        if (df != null && !df.IsActivatedEffect) ev += FieldValueReward.AutomaticEffectValue(df);
                    expect = ev + s.Durability * 0.5f;
                }
                Assert(Near(board) == Near(expect),
                    $"衍生物 {s.CardName}（{s.Supertype}）：盘面值 {Near(board)} = {Near(expect)}"
                    + "（生物=内容价 / 结界=Σ效果值+耐久×0.5，与是否衍生物无关）");
            }

            Console.WriteLine(_fail == 0 ? "A4 塑形单价探针：全部通过" : $"A4 塑形单价探针：{_fail} 项失败");
            return _fail == 0 ? 0 : 1;
        }
    }
}
