using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using CardCore.Attribute.Handlers;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 场景回归（2026-11-04 用户口径；2026-11-30 红预组改版；2026-12-04 先手 T1 战斗闸——
    /// **2026-12-23 D2 撤销**）——红快攻的准入闸 + 拆波闸 + 战后收尾资源闸：
    /// · 先手 T1 照常进攻（2026-12-23）：后手补偿改回 +5 永久护甲，T1 攻击有真实推进——
    ///   WantCombat 全回合恒 true（旧「回合 1 WantCombat=false」口径作废）。
    /// · 血偿：只处理生命 &gt;4 的目标；没有就留着；手里没别的牌可出才打脸。
    /// · 拆波：仅当有 ≥2 个可攻击且**同攻**的单位、且对手留费 ≥4 时，交错召唤与攻击。
    /// · 战后收尾（2026-11-30 新增）：对手有效生命 ≤5 + 有代价生物 + 手里有血偿 → 资源反问
    ///   （剩余费用 / 0–2 块**产红**新地）。红套产红废牌按价值取：多余的血偿首选，其次火灵
    ///   （1 红；火苗 0 费禁地）——夹具用第二/三张血偿当地。
    /// 活体炸弹场景已随 2026-11-30 出组整删（引擎级连锁口径保留在 TideSim/ChainCastCheck.cs）。
    /// 用法：dotnet run --project TideSim -- --scenario
    /// </summary>
    internal static class ScenarioCheck
    {
        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"{(ok ? "  ✓" : "  ✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            Console.WriteLine("【场景回归】红快攻：先手 T1 照常进攻 + 血偿准入 + 拆波闸 + 战后收尾资源闸（2026-12-23）");
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            var core = GameCore.Instance;
            SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
            core.InitGame(BuildRedDeck(), BuildRedDeck(), copiesPerCard: 1, rngSeed: 20261110,
                tokenBindings1: null, tokenBindings2: null, ai1: true, ai2: true);
            // （2026-12-25 定稿版移除角色技能系统：InitGame 不再收 skillCardId/skillEffectIndex）
            var p1 = core.Player1;
            var p2 = core.Player2;
            // 火苗 0费→1灰（2026-11-06 加价口径），「手里还有付得起的牌」判据需 1 点钱包灰兜底
            //（策略闸测试与出牌经济解耦——不挂地牌，避免牵动留费/拆波判据）；
            // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）
            core.ElementPool.GetPool(p1).TempElements[ManaType.Gray] += 1;
            var strategy = AiStrategy.RedAggro;

            // ---- ⓪ 先手 T1 照常进攻（2026-12-23 D2）：全局回合 1 = 先手首回合 ----
            // 后手补偿=+5 永久护甲，T1 攻击有真实推进 → WantCombat=true（2026-12-04~12-22 的「不进攻」闸已撤销）。
            // 本场景 InitGame 未传 startingPlayer → P1 恒先手、TurnNumber=1。
            Assert(core.TurnEngine.TurnNumber == 1, $"⓪ 夹具：本局处于先手首回合（TurnNumber={core.TurnEngine.TurnNumber}）");
            Assert(strategy.WantCombat(core, p1), "⓪ 先手 T1 → WantCombat=true（照常进入战斗）");

            // ---- 盘面：P1 一只 2/2 火苗（可攻击）；P2 一只 2 血小怪 ----
            var fireSeed = TakeFrom(core, p1, "火苗", Zone.Hand) ?? TakeFrom(core, p1, "火苗", Zone.Deck);
            Assert(fireSeed != null, "夹具：拿得到火苗");
            if (fireSeed == null) return 1;
            core.ZoneManager.TryAddToBattlefield(fireSeed, p1);
            core.ZoneManager.TryAddToBattlefield(MakeUnit("测试小怪", 0, 2), p2);

            var blood = TakeFrom(core, p1, "血偿", Zone.Deck) ?? TakeFrom(core, p1, "血偿", Zone.Hand);
            ToHand(core, p1, blood);

            // ---- ① 血偿：敌方只有 2 血小怪、手里还有别的牌 → 留手 ----
            Assert(blood != null && strategy.ShouldHold(core, p1, blood), "① 血偿：没有 >4 血目标（还有牌可出）→ 留手");

            // ---- ② 血偿：出现 7 血目标 → 留手等攻击前一拍 ----
            var big7 = MakeUnit("测试大个", 0, 7);
            core.ZoneManager.TryAddToBattlefield(big7, p2);
            Assert(blood != null && strategy.ShouldHold(core, p1, blood), "② 血偿：有 7 血目标且场上有攻击手 → 留手等攻击前一拍");

            // ---- ③ 血偿：手里没别的牌可出 → 直接打脸（不留） ----
            // 夹具清场（2026-12-25 定稿版：墓地移除，移出战场一律落除外区）
            core.ZoneManager.MoveCard(big7, p2, Zone.Battlefield, Zone.Exile);
            foreach (var c in (core.ZoneManager.GetCards(p1, Zone.Hand) ?? new List<Card>()).ToList())
                if (!ReferenceEquals(c, blood)) core.ZoneManager.MoveCard(c, p1, Zone.Hand, Zone.Deck);
            Assert(blood != null && !strategy.ShouldHold(core, p1, blood), "③ 血偿：无牌可出 → 打脸（不留）");

            // ---- ④ 拆波：混编不拆；同攻 2 手 + 对手留费才拆 ----
            var big4 = MakeUnit("测试四攻", 4, 2);
            core.ZoneManager.TryAddToBattlefield(big4, p1);
            Assert(!strategy.WantEarlyCombat(core, p1), "④ 混编（4 攻 + 2 攻）→ 不拆");
            core.ZoneManager.MoveCard(big4, p1, Zone.Battlefield, Zone.Exile); // 清场→除外区（2026-12-25）
            var second = TakeFrom(core, p1, "火苗", Zone.Deck);
            if (second != null)
            {
                core.ZoneManager.TryAddToBattlefield(second, p1);
                Assert(!strategy.WantEarlyCombat(core, p1), "④ 对手没留费 → 同攻也不拆");

                core.ElementPool.GetPool(p2).TempElements[ManaType.Red] += 4; // 夹具播种直写绕持有钳
                Assert(core.ElementPool.GetRemainingElementTotal(p2) >= 4, "预置：对手留 4 费");
                Assert(strategy.WantEarlyCombat(core, p1), "④ 同攻 2/2 + 2/2 + 对手留 4 费 → 拆波");
            }

            // ======================================== 战后收尾资源闸（2026-11-30） ========================================

            // 夹具：3 张血偿入池锁红当地（GlobalTurnIndex=10 → 上限 10），按闸横置控制剩余红。
            // 产红废牌=多余的血偿（首选）与火灵（1 红；2026-12-04 修正旧「1 灰锁灰」口径）；
            // 火苗 0 费禁地——这正是红套资源反问的答案。
            core.ElementPool.GetPool(p1).GlobalTurnIndex = 10;
            var pool = core.ElementPool.GetPool(p1).PooledCards;
            pool.Clear();
            var used = new HashSet<Card>();
            for (int i = 0; i < 3; i++)
            {
                var landBlood = TakeCard(core, p1, "血偿", used);
                if (landBlood == null) { Assert(false, "夹具：血偿不够铺 3 地（卡组需 ≥6 张）"); return 1; }
                used.Add(landBlood);
                ToHand(core, p1, landBlood); // 放地口要求卡在手牌（牌库取的先入手）
                if (!GameActions.AddToElementPool(core, p1, landBlood, ManaType.Red))
                { Assert(false, $"夹具：血偿第 {i + 1} 块地入池失败"); return 1; }
            }
            var bloodA = TakeCard(core, p1, "血偿", used); used.Add(bloodA); ToHand(core, p1, bloodA);
            var bloodB = TakeCard(core, p1, "血偿", used); used.Add(bloodB); ToHand(core, p1, bloodB);
            var bloodC = TakeCard(core, p1, "血偿", used); used.Add(bloodC); ToHand(core, p1, bloodC);
            var guardSpirit = TakeCardById(core, p1, "C_5F93DCDD", used); used.Add(guardSpirit); ToHand(core, p1, guardSpirit);
            Assert(bloodA != null && bloodB != null && bloodC != null && guardSpirit != null,
                "夹具：收尾闸手牌 [血偿×3, 火灵·守] 就位");
            Assert(guardSpirit != null && ElementPoolSystem.GetLandColorChoices(guardSpirit).Contains(ManaType.Red),
                "夹具：火灵·守锁色候选含红（1 红；2026-12-04 修正旧「1 灰锁灰」口径）");

            void SetTapped(int tapped)
            {
                for (int i = 0; i < pool.Count; i++) pool[i].IsTapped = i < tapped;
            }

            // ---- ⑤ k=1：P2 4 命、有代价生物、1 红（横置 2 块）→ 计划=第二张血偿当地 ----
            p2.Life = 4;
            SetTapped(2); // 3 地横 2 → 剩 1 红
            Assert(strategy.WantsPostCombatFinisher(core, p1), "⑤ 1 红 + 血偿×2 + P2 4 命 → 收尾成立（差 1 红）");
            Assert(strategy.BeginPostCombatFinisher(core, p1), "⑤ Begin：进入收尾循环");
            Assert(strategy.WantsLandTopUp(core, p1), "⑤ WantsLandTopUp：计划还有 1 块地要放");
            Assert(bloodB != null && strategy.WantLand(core, p1, bloodB), "⑤ WantLand(多余血偿)：计划内第 1 块放行");
            Assert(bloodB != null && strategy.ShouldLand(core, p1, bloodB), "⑤ ShouldLand(多余血偿)：放行");
            Assert(guardSpirit != null && !strategy.WantLand(core, p1, guardSpirit)
                   && !strategy.ShouldLand(core, p1, guardSpirit),
                "⑤ 火灵·守（同样产红）不作首选：第 1 块仍取多余的血偿（血偿优先级更高）");
            Assert(bloodA != null && !strategy.ShouldHold(core, p1, bloodA), "⑤ ShouldHold(收尾血偿)=false：计划内这张要打");
            Assert(bloodB != null && bloodC != null && guardSpirit != null
                   && strategy.ShouldHold(core, p1, bloodB) && strategy.ShouldHold(core, p1, bloodC)
                   && strategy.ShouldHold(core, p1, guardSpirit), "⑤ 收尾态其余手牌全扣（防 1 红被挪用）");
            strategy.EndPostCombatFinisher(core, p1);
            Assert(!strategy.WantsLandTopUp(core, p1), "⑤ End：收尾态复位（补地闸回默认）");

            // ---- ⑥ k=2：0 红 + 手里 3 张血偿 → 计划 2 块地（WantLand 按放地顺序逐块放行） ----
            SetTapped(3); // 3 地全横 → 剩 0 红
            Assert(strategy.WantsPostCombatFinisher(core, p1), "⑥ 0 红 + 血偿×3 → 收尾成立（差 2 红）");
            Assert(strategy.BeginPostCombatFinisher(core, p1), "⑥ Begin：进入收尾循环");
            Assert(bloodB != null && strategy.WantLand(core, p1, bloodB), "⑥ WantLand：计划内第 1 块（多余血偿）放行");
            Assert(bloodC != null && !strategy.WantLand(core, p1, bloodC), "⑥ 第 2 块未轮到（按放地顺序逐块放行）");
            GameActions.AddToElementPool(core, p1, bloodB, ManaType.Red); // 放第 1 块（池=4）
            Assert(bloodC != null && strategy.WantLand(core, p1, bloodC), "⑥ 放完第 1 块 → 第 2 块（血偿C）放行");
            strategy.EndPostCombatFinisher(core, p1);

            // ---- ⑦ 资源不足：0 红 + 只剩 1 张废牌 → false ----
            // 夹具：火灵·守也是产红废牌（1 红，见上条夹具断言）——先移出手中，才构成「只手牌 1 张废牌」
            core.ZoneManager.MoveCard(guardSpirit, p1, Zone.Hand, Zone.Deck);
            SetTapped(4); // 4 地全横 → 剩 0 红；手里废牌只剩血偿C（差 2 红只补得 1 块）
            Assert(!strategy.WantsPostCombatFinisher(core, p1), "⑦ 0 红 + 只 1 张废牌（差 2 红）→ 收尾不成立");

            // ---- ⑧ 5 点边界：P2 6 命 → false（5 伤不够）；P2 5 命 → true（正好斩杀） ----
            SetTapped(3); // 4 地横 3 → 剩 1 红（bloodB 地）+ 废牌 bloodC（k=1 可解）
            p2.Life = 6;
            Assert(!strategy.WantsPostCombatFinisher(core, p1), "⑧ P2 6 命：5 伤不够 → 不收尾");
            p2.Life = 5;
            Assert(strategy.WantsPostCombatFinisher(core, p1), "⑧ P2 5 命：5 伤正好斩杀 → 收尾成立");

            // ---- ⑨ 无代价生物 → false（血偿代价=消灭一个己方生物；场上两只火苗全清） ----
            foreach (var c in (core.ZoneManager.GetCards(p1, Zone.Battlefield) ?? new List<Card>()).ToList())
                core.ZoneManager.MoveCard(c, p1, Zone.Battlefield, Zone.Exile); // 清场→除外区（2026-12-25）
            p2.Life = 4;
            Assert(!strategy.WantsPostCombatFinisher(core, p1), "⑨ 己方无生物（没代价）→ 收尾不成立");

            // ---- ⑩ 回合 2 照常战斗 ----
            core.TurnEngine.StartNewTurn(p2);
            Assert(core.TurnEngine.TurnNumber == 2, $"⑩ 进入回合 2（实际 {core.TurnEngine.TurnNumber}）");
            Assert(strategy.WantCombat(core, p2), "⑩ 回合 2 → WantCombat=true（照常开打）");

            Console.WriteLine(_fail == 0 ? "场景回归：通过" : $"场景回归：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // ======================================== 夹具 ========================================

        private static List<CardData> BuildRedDeck()
        {
            // 2026-11-30 红预组口径：炸弹已出组；血偿 ×6 供收尾闸铺地（早段手里 1 张被复用为第 1 块地 + 2 地 + 手牌 3 张）
            var ids = new[]
            {
                "C_138CE290", "C_138CE290", "C_138CE290", "C_138CE290", "C_138CE290", "C_138CE290",
                "C_57BA44EC", "C_57BA44EC", "C_5F93DCDD", "C_5F93DCDD",
                "C_E105FABA", "C_E105FABA", "C_E105FABA", "C_E105FABA", "C_E105FABA", "C_E105FABA",
                "C_138CE290", "C_138CE290",
            };
            var list = new List<CardData>();
            foreach (var id in ids)
            {
                var d = CardCatalog.GetById(id);
                if (d != null) list.Add(d);
            }
            return list;
        }

        private static Card TakeFrom(GameCore core, Player p, string name, Zone zone)
            => (core.ZoneManager.GetCards(p, zone) ?? new List<Card>())
                .FirstOrDefault(c => c is IHasName n && n.CardName == name);

        /// <summary>按名取一张未用过的卡（手牌优先、牌库兜底；收尾闸需要多张同名血偿）。</summary>
        private static Card TakeCard(GameCore core, Player p, string name, HashSet<Card> used)
            => (core.ZoneManager.GetCards(p, Zone.Hand) ?? new List<Card>())
                .Concat(core.ZoneManager.GetCards(p, Zone.Deck) ?? new List<Card>())
                .FirstOrDefault(c => c is IHasName n && n.CardName == name && !used.Contains(c));

        /// <summary>按卡 id 取一张未用过的卡（2026-12-04）：火灵·攻/守 卡面同名「火灵」，
        /// 按名取会串——收尾闸要的是只守卫那张，只能按 id 指定。</summary>
        private static Card TakeCardById(GameCore core, Player p, string id, HashSet<Card> used)
            => (core.ZoneManager.GetCards(p, Zone.Hand) ?? new List<Card>())
                .Concat(core.ZoneManager.GetCards(p, Zone.Deck) ?? new List<Card>())
                .FirstOrDefault(c => c != null && c.ID != null
                                     && (c.ID == id || c.ID.StartsWith(id + "#"))
                                     && !used.Contains(c));

        private static void ToHand(GameCore core, Player p, Card card)
        {
            if (card == null || card.GetZone() == Zone.Hand) return;
            core.ZoneManager.MoveCard(card, p, card.GetZone(), Zone.Hand);
        }

        private static Card MakeUnit(string name, int power, int life, bool guardian = false)
            => new CardWrapper(new CardData
            {
                ID = "T_" + name,
                CardName = name,
                Supertype = Cardtype.Creature,
                Power = power,
                Life = life,
                // 2026-11-06 opt-in 改版：夹具单位保留旧默认口径（攻/守齐备），行为零漂移
                AttackAbility = true,
                GuardAbility = true,
                Keywords = guardian ? new List<string> { "Guardian" } : new List<string>(),
            });
    }
}
