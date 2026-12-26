using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 蓝策略闸（2026-11-30 v4「5 地/5 费硬门槛 + 纯充盈保命」）：8 项固定盘面直调
    /// <see cref="BlueControlStrategy"/> 判定口（不跑 SimpleAI——判定函数单点验证）。
    /// 钉死：5 费硬门槛（可用费=未横置地+钱包，认总费不认地主数）、寒冬余牌作地吃 1 留 1、
    /// 固定序按「自己的第一个回合」（P2 全局第 2 回合同样走）、蛰伏「没有**可打的**寒冬」口径、
    /// 5 费寒冬在 ForcePlayCard 四级序里的最高位。
    /// 用法：dotnet run --project TideSim -- --blue-winter-check
    /// 盘面构造走 TutorialScenarioSeeder（教学 scenario 同构、代码内构造 TutorialScenario）。
    /// 2026-12-25 定稿版同步：① 墓地移除——闸 8「回收窗成立」的碑改放 **Zone.Exile**（seeder.grave 入场后
    /// ParkInExile 挪位），并加 8b 对照（无寒冬时回收窗应把潮落抢首张）；② 移除角色技能系统——蛰伏
    /// 技能卡播种与 WantHeroSkill 断言（5b/5c/6b 的技能半句）删除，只留寒冬可打性判定。
    /// </summary>
    internal static class BlueWinterStrategyCheck
    {
        private const int RngSeed = 20261130;
        private const string LandCarrier = "C_11B82155";   // 教学生物·35：地牌载体，tokenType 锁色
        private const string Winter = "C_7A11E001";        // 寒冬（净费蓝3+弃1）
        private const string ChaoQi = "C_DDB09243";        // 潮起（0费抽1）
        private const string ChaoLuo = "C_F604F751";       // 潮落（2蓝抽1+首效回收——自除外区回收，2026-12-25）
        private const string Stele = "C_2BD6EDE2";         // 深潭碑（充盈召唤潮痕碑）
        private const string Filler = "C_DA499FAE";        // 【教学生物·3】（1灰填充/弃牌料）
        private const string ExiledMonument = "C_DF45065E"; // 闸 8 放进除外区的碑（回收窗前提）

        private static int _fail;

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
            var strat = new BlueControlStrategy();
            try
            {
                Console.WriteLine("【蓝策略闸】5 地/5 费硬门槛 + 纯充盈保命（8 项，直调判定口）");

                // —— 闸 1：5 费正证全套 ——
                {
                    var (core, p1, _) = BuildFixture(blueLands: 5, hand: new[] { Winter, ChaoQi },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5);
                    var winter = HandCard(core, p1, "寒冬");
                    var chaoqi = HandCard(core, p1, "潮起");
                    Assert(BlueControlStrategy.WinterTriggersOverflow(core, p1, winter),
                        "1a WinterTriggersOverflow=true（5 地付 3 剩 2、对面钱包 0）");
                    Assert(!strat.ShouldHold(core, p1, winter), "1b ShouldHold(寒冬)=false（5 费放行）");
                    Assert(NameOf(strat.ForcePlayCard(core, p1)) == "寒冬",
                        "1c ForcePlayCard=寒冬（① 5 费立即最高位）");
                    float wScore = strat.CardPlayScore(core, p1, winter, _ => false, TotalCost);
                    float qScore = strat.CardPlayScore(core, p1, chaoqi, _ => false, TotalCost);
                    Assert(wScore > qScore, $"1d CardPlayScore 寒冬({wScore:F0})>潮起({qScore:F0})");
                }

                // —— 闸 2：4 负费硬门槛 ——
                {
                    var (core, p1, _) = BuildFixture(blueLands: 4, hand: new[] { Winter },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5);
                    var winter = HandCard(core, p1, "寒冬");
                    Assert(!BlueControlStrategy.WinterPlayable(core, p1, winter),
                        "2a WinterPlayable=false（4 地付 3 剩 1、冻后差 1<2）");
                    Assert(strat.ShouldHold(core, p1, winter), "2b ShouldHold(寒冬)=true（4 费扣住留手）");
                    Assert(NameOf(strat.ForcePlayCard(core, p1)) != "寒冬",
                        "2c ForcePlayCard≠寒冬");
                }

                // —— 闸 3：4 地 + 1 钱包 = 总可用 5 → 放行（认总费不认地主数） ——
                {
                    var bank = new int[6]; bank[(int)ManaType.Blue] = 1;
                    var (core, p1, _) = BuildFixture(blueLands: 4, hand: new[] { Winter },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5, blueBank: bank);
                    var winter = HandCard(core, p1, "寒冬");
                    Assert(BlueControlStrategy.WinterPlayable(core, p1, winter),
                        "3a WinterPlayable=true（4 地+1 钱包=总可用 5）");
                    Assert(!strat.ShouldHold(core, p1, winter), "3b ShouldHold=false（硬门槛认总费）");
                }

                // —— 闸 4：对面钱包垫高差值 → 不放行 ——
                {
                    var bank = new int[6]; bank[(int)ManaType.Red] = 1;
                    var (core, p1, _) = BuildFixture(blueLands: 5, hand: new[] { Winter },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5, redBank: bank);
                    var winter = HandCard(core, p1, "寒冬");
                    Assert(!BlueControlStrategy.WinterPlayable(core, p1, winter),
                        "4a WinterPlayable=false（付后 2−对面钱包 1=1<2）");
                    Assert(strat.ShouldHold(core, p1, winter), "4b ShouldHold=true");
                }

                // —— 闸 5：蛰伏「没有可打的寒冬」口径（红 3 地=4−3=1<2 达不成充盈） ——
                // （2026-12-25 移除角色技能系统：蛰伏 WantHeroSkill 断言删除，只留 HasPlayableWinter 判定）
                {
                    var (core, p1, _) = BuildFixture(blueLands: 4, hand: new[] { Winter },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 3);
                    Assert(!BlueControlStrategy.HasPlayableWinter(core, p1),
                        "5a HasPlayableWinter=false（4 费握寒冬不可打）");

                    var (core2, p1b, _) = BuildFixture(blueLands: 4, hand: Array.Empty<string>(),
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 3);
                    Assert(!BlueControlStrategy.HasPlayableWinter(core2, p1b),
                        "5c 手里无寒冬：HasPlayableWinter=false（「没有寒冬」=「没有可打的寒冬」）");
                }

                // —— 闸 6：后手（P2）全局第 2 回合=自己的第一个回合，固定序 ——
                {
                    var (core, _, p2) = BuildFixture(blueLands: 0, hand: Array.Empty<string>(),
                        deck: new[] { Filler }, units: Array.Empty<string>(),
                        redLands: 2, aiHand: new[] { ChaoQi, ChaoLuo },
                        startTurn: 2, firstPlayer: "P2");
                    var q = HandCard(core, p2, "潮起");
                    var l = HandCard(core, p2, "潮落");
                    Assert(strat.ShouldHold(core, p2, q) && strat.ShouldHold(core, p2, l),
                        "6a ShouldHold(潮起/潮落)=true（自己的第一个回合全留手）");
                    Assert(strat.ForcePlayCard(core, p2) == null, "6c ForcePlayCard=null（T1/T2 不强制出牌）");
                }

                // —— 闸 7：寒冬余牌作地吃 1 留 1 ——
                {
                    var (core, p1, _) = BuildFixture(blueLands: 4, hand: new[] { Winter, Winter },
                        deck: new[] { Filler, Filler }, units: Array.Empty<string>());
                    var w0 = HandCard(core, p1, "寒冬");
                    Assert(strat.ShouldLand(core, p1, w0), "7a 手 2 张寒冬：ShouldLand=true（余牌作地，吃 1 留 1）");

                    var (core2, p1b, _) = BuildFixture(blueLands: 4, hand: new[] { Winter },
                        deck: new[] { Filler, Filler }, units: Array.Empty<string>());
                    var w1 = HandCard(core2, p1b, "寒冬");
                    Assert(!strat.ShouldLand(core2, p1b, w1), "7b 手 1 张寒冬：ShouldLand=false（单张不作地）");
                }

                // —— 闸 8：5 费寒冬优先于潮落首效回收 ——
                // 2026-12-25 定稿版：墓地移除——潮落「首效回收」的域是除外区，回收窗成立与否看 Zone.Exile；
                // 夹具经 seeder.grave 把碑送入场再 ParkInExile 挪进除外区（seeder 的 grave 字段仍落墓碑位）。
                {
                    var (core, p1, _) = BuildFixture(blueLands: 5, hand: new[] { Winter, ChaoLuo },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5,
                        blueGrave: new[] { ExiledMonument });
                    ParkInExile(core, p1, ExiledMonument);
                    Assert(core.ZoneManager.GetCards(p1, Zone.Exile).Any(c => c.ID == ExiledMonument),
                        "8pre 除外区有碑（潮落回收窗前提成立）");
                    Assert(NameOf(strat.ForcePlayCard(core, p1)) == "寒冬",
                        "8a 除外区有卡时 ForcePlayCard 仍先返寒冬（5 费立即 > 潮落首效回收）");
                }
                {
                    // 8b 对照：手里没有寒冬、除外区有卡 → 回收窗成立，潮落抢首张。
                    // 若此处返回 null：说明被测策略的回收窗判定仍在读已退役的 Zone.Graveyard（引擎侧残留）。
                    var (core, p1, _) = BuildFixture(blueLands: 5, hand: new[] { ChaoLuo },
                        deck: new[] { Filler, Filler }, units: new[] { Stele }, redLands: 5,
                        blueGrave: new[] { ExiledMonument });
                    ParkInExile(core, p1, ExiledMonument);
                    Assert(NameOf(strat.ForcePlayCard(core, p1)) == "潮落",
                        "8b 除外区有卡、手里无寒冬 → ForcePlayCard=潮落（回收窗按除外区判定）");
                }
            }
            finally
            {
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = null;
            }

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "蓝策略闸：通过（8 项，含 8pre/8b 除外区回收窗对照）" : $"蓝策略闸：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // ======================================== 夹具 ========================================

        /// <summary>构造固定盘面（TutorialScenarioSeeder 注入）。蓝(P1)=blueLands 蓝地+units+hand+deck；
        /// 红(P2)=redLands 红地+aiHand。startTurn/firstPlayer 可调（闸 6 用 P2 起跳）。
        /// blueGrave：经 seeder.grave 入场的卡（seeder 仍把它落在墓碑位 Zone.Graveyard——引擎侧字段
        /// 保留；探针口径一律随后 ParkInExile 挪到除外区）。</summary>
        private static (GameCore core, Player p1, Player p2) BuildFixture(
            int blueLands, string[] hand, string[] deck, string[] units,
            int redLands = 0, int[] blueBank = null, int[] redBank = null,
            string[] aiHand = null, int startTurn = 10, string firstPlayer = "P1",
            string[] blueGrave = null)
        {
            var scenario = new TutorialScenario
            {
                startTurn = startTurn,
                firstPlayer = firstPlayer,
                player = new TutorialSideState
                {
                    life = 30,
                    bank = blueBank ?? new int[6],
                    lands = LandSpecs(blueLands, "Blue"),
                    units = (units ?? Array.Empty<string>()).Select(u => new TutorialUnitSpec { card = u }).ToList(),
                    hand = (hand ?? Array.Empty<string>()).ToList(),
                    deck = (deck ?? Array.Empty<string>()).ToList(),
                    grave = (blueGrave ?? Array.Empty<string>()).ToList(),
                },
                ai = new TutorialSideState
                {
                    life = 30,
                    bank = redBank ?? new int[6],
                    lands = LandSpecs(redLands, "Red"),
                    hand = (aiHand ?? Array.Empty<string>()).ToList(),
                    deck = new List<string> { Filler },
                    grave = new List<string>(),
                },
            };

            var core = GameCore.Instance;
            core.InitGame(DeckOf(scenario.player), DeckOf(scenario.ai), copiesPerCard: 1, rngSeed: RngSeed,
                lockDeckOrder: true, skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            TutorialScenarioSeeder.Apply(core, scenario, null);
            core.StartGame(scenario.FirstIsPlayer1 ? null : core.Player2);
            return (core, core.Player1, core.Player2);
        }

        private static List<TutorialLandSpec> LandSpecs(int n, string color)
            => Enumerable.Range(0, n)
                .Select(_ => new TutorialLandSpec { card = LandCarrier, tokenType = color })
                .ToList();

        /// <summary>一侧的全卡并集 → CardData 卡组（缺 id 即失败——固定盘面必须完整）。</summary>
        private static List<CardData> DeckOf(TutorialSideState side)
        {
            var deck = new List<CardData>();
            foreach (var id in TutorialScenario.DeckIdsOf(side))
            {
                var d = CardCatalog.GetById(id);
                if (d == null) throw new Exception($"夹具卡 id 不在卡池：{id}");
                deck.Add(d);
            }
            return deck;
        }

        // （AssignDormancy——播种蛰伏英雄技能卡——已随 2026-12-25 移除角色技能系统删除）

        /// <summary>把某卡静默放进除外区（夹具用）：seeder.grave 落在墓碑位 Zone.Graveyard（2026-12-25 定稿版
        /// 墓地移除，引擎不再有生产代码写入该区），探针口径一律除外区——从墓碑位摘出后容器直写 Exile
        ///（与 seeder 同款静默口径：不发区域事件；已在除外区则不动）。</summary>
        private static void ParkInExile(GameCore core, Player p, string id)
        {
            var container = core.ZoneManager.GetZoneContainer(p);
            var card = (core.ZoneManager.GetCards(p, Zone.Graveyard) ?? new List<Card>())
                .Concat(core.ZoneManager.GetCards(p, Zone.Exile) ?? new List<Card>())
                .FirstOrDefault(x => x.ID == id);
            if (card == null || card.GetZone() == Zone.Exile) return;
            container.Remove(card, Zone.Graveyard);
            container.Add(card, Zone.Exile);
        }

        private static Card HandCard(GameCore core, Player p, string name)
            => (core.ZoneManager.GetCards(p, Zone.Hand) ?? new List<Card>())
                .FirstOrDefault(c => c is IHasName n && n.CardName == name);

        private static string NameOf(Entity e)
        {
            if (e is CardWrapper w) return w.GetData()?.CardName ?? "?";
            if (e is Player p) return p.Name;
            return e?.GetType().Name ?? "null";
        }

        private static float TotalCost(Card c)
            => GameActions.GetCardCost(c, 0)?.Total ?? 0f;
    }
}
