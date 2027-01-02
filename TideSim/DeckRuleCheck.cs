using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 卡组校验·效果组合合法性回归（2026-11-13 定案）：代价与门奖励不能并存（自由分支/有限分支
    /// 与代价三选一）、两种分支不能叠加、奖励不能再嵌分支。DeckCompositionValidator.CheckEffectLegality
    /// 是消费口；本检查既跑真实卡（活体炸弹已删首卡奖励、必须合规），也跑一棵合成违规树
    /// （代价 + 首卡门奖励 = 改版前的活体炸弹形状，必须被点名）。
    /// 同时校验印刷关键词目录、替换预算、生物槽数与紧凑卡表往返。
    /// 用法：dotnet run --project TideSim -- --deck-rule
    /// </summary>
    internal static class DeckRuleCheck
    {
        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"  {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            Console.WriteLine("【卡组校验】效果组合合法性（代价×门奖励互斥）");

            // ---- 真实卡：活体炸弹（代价「消灭一个己方生物」，门奖励已删）必须合规 ----
            var bomb = CardCatalog.GetById("C_5705F9FE");
            Assert(bomb != null, "夹具：卡池取到活体炸弹");
            if (bomb != null)
            {
                var errs = DeckCompositionValidator.CheckEffectLegality(bomb);
                Assert(errs.Count == 0, "活体炸弹（只剩代价、无门奖励）合规"
                                        + (errs.Count == 0 ? "" : "——" + string.Join("；", errs)));
            }

            // ---- 合成违规树：代价 + 首卡门奖励（= 改版前活体炸弹）必须被点名 ----
            var illegal = BuildIllegalBombShape();
            var bad = DeckCompositionValidator.CheckEffectLegality(illegal);
            Assert(bad.Count >= 1, "代价+门奖励并存被点名" + (bad.Count > 0 ? "——" + bad[0] : "（未命中）"));

            // ---- 合成违规树：自由分支 + 有限分支同挂 → 点名 ----
            var both = BuildTwoBranchShape();
            var bothErrs = DeckCompositionValidator.CheckEffectLegality(both);
            Assert(bothErrs.Any(e => e.Contains("两种分支") || e.Contains("有限分支") || e.Contains("自由分支")),
                "自由分支+有限分支并存被点名" + (bothErrs.Count > 0 ? "——" + bothErrs[0] : "（未命中）"));

            var words = KeywordCatalog.LoadAll();
            Assert(words.Count == 15 && !words.Any(k => k.Id == "Incorporeal" || k.Id == "FirstStrike") && words.Select(k => k.Id).Distinct().Count() == words.Count
                && words.All(k => k.Tier > 0 && k.AttributeCost > 0),
                $"印刷关键词目录与 15 个有效档位一致（实际 {words.Count}）");
            var card = new CardData { ID = "D4", Supertype = Cardtype.Creature, Power = 0, Life = 1 };
            var word = words.First(k => k.AttributeStat == 'P');
            Assert(!KeywordThreshold.CanConfigure(card, word.Id, -1, out _)
                && !KeywordThreshold.CanConfigure(card, "MissingTier", -1, out _), "攻击不足或没有档位时不可添加");
            card.Power = word.AttributeCost;
            Assert(KeywordThreshold.CanConfigure(card, word.Id, -1, out _), "刚好够预算可以添加");
            card.Keywords.Add(word.Id);
            Assert(!KeywordThreshold.CanConfigure(card, word.Id, -1, out _)
                && KeywordThreshold.CanConfigure(card, word.Id, 0, out _), "追加重复被拒，原位替换不重复收费");
            for (int i = 0; i < 4; i++) card.Effects.Add(new CardEffectData
            {
                Id = "D4_auto" + i, TriggerTiming = (int)TriggerTiming.OnDraw,
                ActivationType = (int)EffectActivationType.Automatic,
            });
            Assert(DeckCompositionValidator.CheckShape(card).Count > 0, "生物最多一个自动槽");

            var entry = new CardConfigEntry { id = "D1", cardName = "攻守", supertype = "Creature",
                life = 1, stamina = 4, attackAbility = false, guardAbility = false };
            string Json() => CardConfigCompact.EmitCompact(new List<CardConfigEntry> { entry });
            var loaded = CardLoader.LoadCardsFromText(Json()).Single();
            Assert(!loaded.CombatAbility && loaded.Stamina == 4, "紧凑保存保留两列 false 和体力");
            entry.guardAbility = true;
            loaded = CardLoader.LoadCardsFromText(Json()).Single();
            Assert(!loaded.AttackAbility && loaded.GuardAbility
                && DeckCompositionValidator.CheckShape(loaded).Count > 0, "独立权限被保留，缺防御方式不能入组");
            // v3 固定攻防方式的紧凑存档往返。旧箭头不允许再次写入。
            entry.attackAbility = true;
            entry.arrows = "Up";
            foreach (string attack in new[] { "Siege", "Pierce", "Sweep", "Ranged" })
            foreach (string defense in new[] { "Parry", "Counter" })
            {
                entry.attackStyle = attack;
                entry.defenseStyle = defense;
                string saved = Json();
                loaded = CardLoader.LoadCardsFromText(saved).Single();
                Assert(!saved.Contains("arrows") && loaded.AttackStyle.ToString()==attack
                    && loaded.DefenseStyle.ToString()==defense && !DeckCompositionValidator.CheckShape(loaded).Any(),
                    $"C01/C02 紧凑保存 {attack}/{defense}");
            }
            entry.attackStyle = "Pierce,Sweep";
            Assert(DeckCompositionValidator.CheckShape(CardLoader.LoadCardsFromText(Json()).Single()).Any(),
                "C08 多个蓄力方式不可保存");
            entry.attackStyle = null;
            entry.effectIds = new List<string> { "0b6cef4c" };
            loaded = CardLoader.LoadCardsFromText(Json()).Single();
            Assert(loaded.AttackStyle == AttackStyle.Pierce && !DeckCompositionValidator.CheckShape(loaded).Any(),
                "C08 单一贯穿等价迁移为穿刺");
            foreach (string old in new[] { "56a67952", "8c988c18", "799fb440" })
            {
                entry.effectIds = new List<string> { "0b6cef4c", old };
                loaded = CardLoader.LoadCardsFromText(Json()).Single();
                Assert(DeckCompositionValidator.CheckShape(loaded).Any(), $"C08/E07 拦截旧引用 {old}");
            }
            entry.attackAbility = null;
            Assert(CardLoader.LoadCardsFromText(TideJson.ToJson(
                new { cards = new[] { entry } })).Count == 0, "装载时缺少攻守任一列的生物被丢弃");

            Console.WriteLine(_fail == 0 ? "卡组校验回归：通过" : $"卡组校验回归：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        /// <summary>改版前活体炸弹形状：效果级代价（消灭一个己方生物）+ 首卡门奖励（+2 伤害）。</summary>
        private static CardData BuildIllegalBombShape()
        {
            var cost = new CostEntry { CostType = (int)CostType.Payload };
            cost.payloads = new List<AtomicEffectEntry>
            {
                new AtomicEffectEntry { refId = "a50b8c19", domain = "己方战场:生物" }
            };
            var main = new AtomicEffectEntry
            {
                refId = "2cca9b23",
                domain = "己方战场:生物",
                branch = new BranchEntryData
                {
                    settle = (int)BranchSettleKind.Gate,
                    gateId = "FirstEffectThisTurn",
                    then = new List<AtomicEffectEntry> { new AtomicEffectEntry { refId = "a4b823fc", value = 2 } },
                },
            };
            return new CardData
            {
                ID = "T_ILLEGAL_BOMB",
                CardName = "测试·代价+门奖励",
                Supertype = Cardtype.Spell,
                Effects = new List<CardEffectData>
                {
                    new CardEffectData
                    {
                        Id = "T_ILLEGAL_BOMB_FX",
                        DisplayName = "测试·代价+门奖励",
                        TriggerTiming = (int)TriggerTiming.Activate_Active,
                        ActivationType = (int)EffectActivationType.Voluntary,
                        Costs = new List<CostEntry> { cost },
                        Steps = new List<EffectStepData>
                        {
                            new EffectStepData { kind = 0, atomic = main }
                        },
                    }
                },
            };
        }

        /// <summary>自由分支（Engine）+ 有限分支（Gate）同挂一棵树。</summary>
        private static CardData BuildTwoBranchShape()
        {
            var engineAtom = new AtomicEffectEntry
            {
                refId = "2cca9b23",
                branch = new BranchEntryData
                {
                    settle = (int)BranchSettleKind.Engine,
                    engine = 1,
                    then = new List<AtomicEffectEntry> { new AtomicEffectEntry { refId = "a4b823fc", value = 1 } },
                },
            };
            var gateAtom = new AtomicEffectEntry
            {
                refId = "2cca9b23",
                branch = new BranchEntryData
                {
                    settle = (int)BranchSettleKind.Gate,
                    gateId = "LifeLe7",
                    then = new List<AtomicEffectEntry> { new AtomicEffectEntry { refId = "a4b823fc", value = 1 } },
                },
            };
            return new CardData
            {
                ID = "T_TWO_BRANCH",
                CardName = "测试·双分支",
                Supertype = Cardtype.Spell,
                Effects = new List<CardEffectData>
                {
                    new CardEffectData
                    {
                        Id = "T_TWO_BRANCH_FX",
                        DisplayName = "测试·双分支",
                        TriggerTiming = (int)TriggerTiming.Activate_Active,
                        ActivationType = (int)EffectActivationType.Voluntary,
                        Steps = new List<EffectStepData>
                        {
                            new EffectStepData { kind = 0, atomic = engineAtom },
                            new EffectStepData { kind = 0, atomic = gateAtom },
                        },
                    }
                },
            };
        }
    }
}
