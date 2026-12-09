using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using CardCore.AI;
using CardCore.AI.NeuralEnv;
using CardCore.Attribute;
using CardCore.Editor.Tests;
using SynergyUI;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor
{
    /// <summary>
    /// 绿循环回归验证器（2026-12-09 建，用户要求「给绿循环补回归」——此前副本里 ⑪–⑬ 三个 v24 场景停在
    /// 12-01/02 的旧口径，绿循环执行器一直没有有效的自动回归）。
    ///
    /// 覆盖面（全部走现行代码，不夹带旧 option 档口径）：
    /// ① 共享判据 <see cref="GreenPlan"/>：路线 key / M1 窗口 / keep 集 / 牺牲上限 / 铺地折叠 key /
    ///    小精灵减费落点共享序（强制档·评分档·模型座「先给归根」·绿费已清不再吃减费·小精灵剔除）。
    /// ② M1 启动段 <see cref="GreenOptionExecutor.ExecuteM1Perfect"/>（先手 T1 / 后手 T2 两种段形）：
    ///    端态、每只小精灵恰 +2 层且全落沃土（2026-12-09「双减费」修复）、入口负例的零改动拒绝。
    /// ③ M2 段 <see cref="GreenOptionExecutor.Apply"/>(ModeOpenT4)：入口闸原因与零改动拒绝（M1 未完成 / 先手标准 key 手在
    ///    T3 被守恒闸判死 sac-guard）、先手 T3 宽手与后手 T4 两段整段成功、端态（归根入墓）。
    /// ④ Payoff / 尾段 option 行（LAE 现行只枚举 mode 3/4）：行形态与表头顺序、入口各拒绝原因；两个整段正例用
    ///    **合成钱包**（把多回合攒费压进单回合，只验段形执行不验攒费——镜像已退役的旧 ⑬ 场景口径）；
    ///    另沿先手路线推进到 T5 读自然状态下的入口判读（宽手里没有阿格洛斯 → 两行都不出）；后手路线推进到 T6
    ///    的自然状态（不播种钱包）另跑一段 Payoff 整段。
    /// ⑤ 归根回手后的减费（2026-12-09 引擎修复：卡进手牌复位 IsAlive）——被献掉的小精灵回手后能吃减费；
    ///    带一条反例（手动把回手卡标回 IsAlive=false → 加层原子跳过它），证明断言可证伪。
    /// ⑥ 脚本座整局读数（<see cref="AiDuelRunner"/>，真实预组 + AutoMatch 策略，固定种子）：同种子零漂移、
    ///    终局手牌无死标记卡、整批覆盖到牺牲/归根/阿格洛斯；各段读数写进报告（不设门槛——读数随卡表与
    ///    规则变动是预期内的，门槛类判据在 tide_rl 的脚本基线表）。
    ///
    /// 夹具口径：真实预组「绿·慢速 / 红·快攻」+ 预组自带技能卡（不写死卡 ID）；开局后按卡名摆手牌，
    /// 换回合用真实的 EndTurn（对方什么都不做），需要时把指定卡摆到牌库顶控制抽牌；棋盘 / 技能卡 /
    /// 后手临时护甲 / 新局清零 / 归根·沃土打出记账与 TideHeadlessDriver.ResetCore + OnChainCardPlay 同口径。
    /// 脚本座默认不走执行器（GreenRampStrategy.UseOptionExecutor 默认 false，只有 TideSim 的 --green-opt 实验开关
    /// 置位），所以执行器的回归靠这里的夹具直接打，脚本整局（⑥）覆盖不到它。
    ///
    /// 入口：菜单 验证/绿循环回归；<see cref="Run"/> 返回报告文本（全过=「全过」行）；
    /// 批处理：-executeMethod CardCore.Editor.GreenCycleVerifier.RunBatch（报告落 Logs/GreenCycleVerify.txt，
    /// 失败数 > 0 时退出码 1）。纯判据段用反射临时改回合号（只影响刻度判据），段末恢复。
    /// </summary>
    public static class GreenCycleVerifier
    {
        private const string GreenDeckName = "绿·慢速";
        private const string RedDeckName = "红·快攻";
        private const int Seed = 20261209;
        private const string NSpirit = GreenPlan.NameSpirit;
        private const string NBloom = GreenPlan.NameBloom;
        private const string NReturn = GreenPlan.NameReturn;
        private const string NPanther = GreenPlan.NamePanther;
        private const string ReportPath = "Logs/GreenCycleVerify.txt";

        private static int _pass, _fail;
        private static StringBuilder _log;

        private static void Assert(bool cond, string text)
        {
            if (cond) { _pass++; return; }
            _fail++;
            _log.AppendLine("[FAIL] " + text);
        }

        private static void Info(string line) => _log.AppendLine(line);

        // ======================================== 入口 ========================================

        [MenuItem("Tools/验证/绿循环回归")]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        /// <summary>批处理入口：报告落盘 + 失败数 > 0 时退出码 1（Unity -batchmode -quit -executeMethod）。</summary>
        public static void RunBatch()
        {
            Run();
            if (Application.isBatchMode) EditorApplication.Exit(_fail == 0 ? 0 : 1);
        }

        public static string Run()
        {
            _pass = 0;
            _fail = 0;
            _log = new StringBuilder();
            var saved = GreenStatic.Capture();
            var relief = new GreenHandRelief();
            var savedExplicit = TargetSelectionService.ExplicitAutoOrder;
            var savedOverride = TargetSelectionService.AiOrderOverride;
            var savedTpl = global::CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate;
            RuleHooks.RegisterHandLimitModifier(relief);
            try
            {
                var scenarios = new (string name, Action body)[]
                {
                    ("① 共享判据", () => S1Judgements()),
                    ("② M1 启动段", () => S2M1()),
                    ("③ M2 段", () => S3M2()),
                    ("④ Payoff / 尾段行", () => S4Payoff()),
                    ("⑤ 归根回手减费", () => S5ReturnDiscount()),
                    ("⑥ 脚本座整局读数", () => S6ScriptSmoke()),
                };
                foreach (var (name, body) in scenarios)
                {
                    ResetGreenStatic();
                    try { body(); }
                    catch (Exception ex)
                    {
                        Assert(false, $"[{name}] 场景异常中断：{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
            finally
            {
                RuleHooks.UnregisterHandLimitModifier(relief);
                TargetSelectionService.ExplicitAutoOrder = savedExplicit;
                TargetSelectionService.AiOrderOverride = savedOverride;
                global::CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = savedTpl;
                saved.Restore();
            }
            _log.AppendLine(_fail == 0
                ? $"==== GreenCycleVerifier 全过（{_pass} 项断言）===="
                : $"==== GreenCycleVerifier 失败 {_fail}/{_pass + _fail} 项 ====");
            string report = _log.ToString();
            try { System.IO.File.WriteAllText(ReportPath, report); } catch { }
            Debug.Log(report);
            return report;
        }

        // ======================================== 绿循环静态态（新局清零 / 事后恢复） ========================================

        private sealed class GreenStatic
        {
            public bool M1A, M2A, M1P1, M1P2, Route;
            public int Guide, RetTurn, SacTurn, BloomTurn;
            public Player RetPlayer, BloomPlayer;

            public static GreenStatic Capture() => new GreenStatic
            {
                M1A = GreenPlan.M1JudgeAnswered, M2A = GreenPlan.M2JudgeAnswered,
                M1P1 = GreenPlan.M1DoneP1, M1P2 = GreenPlan.M1DoneP2, Route = GreenPlan.RouteActive,
                Guide = GreenPlan.GuideMode, RetTurn = GreenPlan.ReturnCastTurn, SacTurn = GreenPlan.SacrificeCastTurn,
                BloomTurn = GreenPlan.BloomCastTurn, RetPlayer = GreenPlan.ReturnCastPlayer, BloomPlayer = GreenPlan.BloomCastPlayer,
            };

            public void Restore()
            {
                GreenPlan.M1JudgeAnswered = M1A; GreenPlan.M2JudgeAnswered = M2A;
                GreenPlan.M1DoneP1 = M1P1; GreenPlan.M1DoneP2 = M1P2; GreenPlan.RouteActive = Route;
                GreenPlan.GuideMode = Guide; GreenPlan.ReturnCastTurn = RetTurn; GreenPlan.SacrificeCastTurn = SacTurn;
                GreenPlan.BloomCastTurn = BloomTurn; GreenPlan.ReturnCastPlayer = RetPlayer; GreenPlan.BloomCastPlayer = BloomPlayer;
            }
        }

        /// <summary>新局清零，与 TideHeadlessDriver.ResetCore 的清零行逐项同口径。</summary>
        private static void ResetGreenStatic()
        {
            GreenPlan.M1JudgeAnswered = false;
            GreenPlan.M2JudgeAnswered = false;
            GreenPlan.ResetM1Completed();
            GreenPlan.ResetRoute();
            GreenPlan.GuideMode = 0;
            GreenPlan.ReturnCastPlayer = null;
            GreenPlan.ReturnCastTurn = 0;
            GreenPlan.SacrificeCastTurn = 0;
            GreenPlan.BloomCastPlayer = null;
            GreenPlan.BloomCastTurn = 0;
        }

        /// <summary>夹具手牌上限放宽（镜像端到端验证器的 VerifierHandLimitRelief）：摆手牌 / 归根整批回手不被上限截流。</summary>
        private sealed class GreenHandRelief : IHandLimitModifier
        {
            public int Modify(Player p, int currentLimit) => currentLimit + 64;
        }

        // ======================================== 小工具 ========================================

        private static string Name(Entity e) => (e as IHasName)?.CardName ?? GreenPlan.NameOf(e as Card);

        private static string Names(IEnumerable<Entity> xs) => string.Join(",", xs.Select(x => x == null ? "null" : Name(x)));

        private static int CountName(IEnumerable<Card> xs, string name) => xs.Count(c => c != null && Name(c) == name);

        private static string LayersText(IEnumerable<Card> hand) => string.Join(",", hand
            .Select(c => Name(c) + (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0
                ? "*" + c.GetCounterCount(CounterRules.CostDownGreenCounter) : "")));

        private static string GreenModes(LegalActionEnumerator lae) => string.Join(",", lae.Actions
            .Where(a => a.Type == TideActionType.GreenCycle).Select(a => a.ModeIndex));

        private static FieldInfo _turnNumberField;

        /// <summary>纯判据段临时改回合号（TurnEngine.TurnNumber 只读，刻度判据单读它）；段末恢复。</summary>
        private static void PokeTurnNumber(GameCore core, int n)
        {
            if (_turnNumberField == null)
            {
                _turnNumberField = core.TurnEngine.GetType()
                    .GetField("_turnNumber", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (_turnNumberField == null)
                    throw new InvalidOperationException("反射找不到 TurnEngine._turnNumber（字段改名？验证器须跟进）");
            }
            _turnNumberField.SetValue(core.TurnEngine, n);
        }

        private static void AdvanceToMain(GameCore core)
        {
            int guard = 0;
            while (guard++ < 40 && (core.TurnEngine.CurrentPhase == null
                                    || core.TurnEngine.CurrentPhase.Phase != PhaseType.Main))
            {
                var ph = core.TurnEngine.CurrentPhase == null ? PhaseType.Standby : core.TurnEngine.CurrentPhase.Phase;
                if (core.IsGameOver) return;
                if (ph == PhaseType.Standby) GameActions.SkipElementPool(core, core.TurnEngine.TurnPlayer);
                else core.TurnEngine.CheckPhaseTransition();
            }
        }

        /// <summary>合成钱包：四色 + 万能彩各 +20，直写临时钱包（绕持有钳；只用于「只验段形不验攒费」的整段场景）。</summary>
        private static void SeedWallet(GameCore core, Player me)
        {
            var wal = core.ElementPool.GetPool(me).TempElements;
            foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray, ManaType.Any })
                wal[color] = (wal.TryGetValue(color, out var v0) ? v0 : 0) + 20;
        }

        /// <summary>把一张手牌锁绿铺进元素池（等价于模型点一条 PlayLand 行）。</summary>
        private static bool Lay(Fx fx, Card card) => GameActions.AddToElementPool(fx.Core, fx.Green, card, ManaType.Green);

        /// <summary>找「牺牲」技能行并献掉指定目标（镜像执行器 SacrificeWith：技能行 → ActivateHeroSkill → DrainStack）。</summary>
        private static bool Sacrifice(Fx fx, params Entity[] targets)
        {
            var core = fx.Core;
            var me = fx.Green;
            var en = new LegalActionEnumerator { SuppressGreenSacrificeBeforeBloom = false };
            en.Enumerate(core, me);
            TideAction? row = null;
            foreach (var a in en.Actions)
                if (a.Type == TideActionType.HeroSkill) { row = a; break; }
            if (!row.HasValue) return false;
            if (!GameActions.ActivateHeroSkill(core, me, row.Value.ModeIndex, targets.ToList(), null, null, out _)) return false;
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            return true;
        }

        // ======================================== 夹具 ========================================

        /// <summary>一局受控对局：绿方按名摆手牌，对方什么都不做。构造时已在绿方（或先手）主阶段。</summary>
        private sealed class Fx : IDisposable
        {
            public readonly GameCore Core;
            public readonly Player Green;
            public readonly Player Foe;
            public readonly bool GreenIsP1;
            public readonly global::GameBoard.BoardState Board;
            private readonly Action<CardPlayEvent> _onPlay;

            public Fx(bool greenIsP1, string[] greenHand)
            {
                ResetGreenStatic();
                global::CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
                Core = GameCore.Instance;
                var green = BattleDeckSources.LoadDeckByName(GreenDeckName);
                var red = BattleDeckSources.LoadDeckByName(RedDeckName);
                string greenSkill = DeckCatalog.Load(GreenDeckName)?.skillCardId;
                string redSkill = DeckCatalog.Load(RedDeckName)?.skillCardId;
                if (green == null || red == null || green.Count == 0 || red.Count == 0)
                    throw new InvalidOperationException($"预组卡组缺失：{GreenDeckName} / {RedDeckName}");
                GreenIsP1 = greenIsP1;
                Core.InitGame(greenIsP1 ? green : red, greenIsP1 ? red : green, copiesPerCard: 1, rngSeed: Seed,
                    skillCardId1: greenIsP1 ? greenSkill : redSkill,
                    skillCardId2: greenIsP1 ? redSkill : greenSkill,
                    ai1: true, ai2: true);
                Core.Player1.IsAI = true;
                Core.Player2.IsAI = true;
                if (GameCore.SecondPlayerTempArmorBonus > 0)
                    Core.Player2.AddCounters(KeywordRules.TempArmorCounter, GameCore.SecondPlayerTempArmorBonus, Core.Player2);
                Green = greenIsP1 ? Core.Player1 : Core.Player2;
                Foe = greenIsP1 ? Core.Player2 : Core.Player1;
                // 棋盘接线：与 AiDuelRunner.AttachBoard / TideHeadlessDriver.ResetCore 同口径
                Board = new global::GameBoard.BoardState(Core, Core.Player1, Core.Player2,
                    global::GameBoard.HalfFieldData.Flat(), global::GameBoard.HalfFieldData.Flat());
                Board.EnableAutoResync();
                global::GameBoard.MoveUnitRules.Attach(Board);
                CombatSystem.AdjacentResolver = Board.FlankNeighbors;
                CombatSystem.RoleAdjacentResolver = Board.FlankNeighborsOfRole;
                BranchEngines.UnityAdjacentCountOf = Board.AdjacentOccupantCount;
                global::GameBoard.LinkAuraSystem.Attach(Board);
                // 归根 / 沃土「从手牌打出」记账：镜像驱动的 OnChainCardPlay（尾段 option 读 ReturnCastPlayer）
                _onPlay = e =>
                {
                    if (e?.PlayedCard == null || e.FromZone != Zone.Hand) return;
                    string n = GreenPlan.NameOf(e.PlayedCard);
                    if (n == NReturn) { GreenPlan.ReturnCastPlayer = e.Player; GreenPlan.ReturnCastTurn = Core.TurnEngine.TurnNumber; }
                    else if (n == NBloom) { GreenPlan.BloomCastPlayer = e.Player; GreenPlan.BloomCastTurn = Core.TurnEngine.TurnNumber; }
                };
                EventManager.Instance.Subscribe<CardPlayEvent>(_onPlay);
                AdvanceToMain(Core);
                if (greenHand != null) SetHand(Green, greenHand);
            }

            public void Dispose()
            {
                EventManager.Instance.Unsubscribe(_onPlay);
                Board.Dispose();
                CombatSystem.AdjacentResolver = null;
                CombatSystem.RoleAdjacentResolver = null;
                BranchEngines.UnityAdjacentCountOf = null;
                global::GameBoard.LinkAuraSystem.Detach();
                global::GameBoard.MoveUnitRules.Detach();
            }

            public List<Card> Hand(Player p) => Core.ZoneManager.GetCards(p, Zone.Hand) ?? new List<Card>();

            public Card ByName(Player p, Zone zone, string name)
                => Core.ZoneManager.GetCards(p, zone)?.FirstOrDefault(c => c != null && Name(c) == name);

            /// <summary>把手牌整批换成指定卡名顺序的牌（原手牌挪到牌库底）。</summary>
            public List<Card> SetHand(Player p, string[] names)
            {
                var zm = Core.ZoneManager;
                foreach (var c in Hand(p).ToList())
                    zm.GetZoneContainer(p).Move(c, Zone.Hand, Zone.Deck, DeckPosition.Bottom);
                var hand = new List<Card>();
                foreach (var n in names)
                {
                    Card c = ByName(p, Zone.Deck, n);
                    if (c == null) throw new InvalidOperationException($"夹具：{p.Name} 的牌库里没有「{n}」");
                    zm.MoveCard(c, p, Zone.Deck, Zone.Hand);
                    hand.Add(c);
                }
                return hand;
            }

            /// <summary>把一张指定名的卡摆到牌库顶（控制下一次抽牌）。</summary>
            public void ToDeckTop(Player p, string name)
            {
                Card c = ByName(p, Zone.Deck, name);
                if (c == null) throw new InvalidOperationException($"夹具：{p.Name} 的牌库里没有「{name}」可摆顶");
                Core.ZoneManager.GetZoneContainer(p).ReorderTop(Zone.Deck, new List<Card> { c });
            }

            /// <summary>从牌库按名取一张放进手牌（夹具补牌：模拟手牌更多的局）。</summary>
            public Card Inject(Player p, string name)
            {
                Card c = ByName(p, Zone.Deck, name);
                if (c == null) throw new InvalidOperationException($"夹具：{p.Name} 的牌库里没有「{name}」可补进手牌");
                Core.ZoneManager.MoveCard(c, p, Zone.Deck, Zone.Hand);
                return c;
            }

            /// <summary>当前回合方结束回合（什么都不做），推进到下一回合方主阶段。nextDraw=下一位回合方的抽牌。</summary>
            public void PassTurn(string nextDraw = null)
            {
                var prev = Core.TurnEngine.TurnPlayer;
                if (nextDraw != null) ToDeckTop(prev.Opponent, nextDraw);
                if (!GameActions.EndTurn(Core, prev))
                    throw new InvalidOperationException($"夹具：EndTurn 被拒（T{Core.TurnEngine.TurnNumber} {prev.Name}）");
                AdvanceToMain(Core);
                if (ReferenceEquals(Core.TurnEngine.TurnPlayer, prev))
                    throw new InvalidOperationException($"夹具：EndTurn 后回合方没换（T{Core.TurnEngine.TurnNumber} 相位 {Core.TurnEngine.CurrentPhase?.Phase}）");
            }

            public string State(Player p)
            {
                int layers(Card c) => c.GetCounterCount(CounterRules.CostDownGreenCounter);
                string hand = string.Join(",", Hand(p).Select(c =>
                    Name(c) + (layers(c) > 0 ? "*" + layers(c) : "") + (c.IsAlive ? "" : "!")));
                var pooled = Core.ElementPool.GetPooledCards(p).ToList();
                string pool = string.Join(",", pooled.Select(pc => pc?.SourceCard != null ? Name(pc.SourceCard) : "?"));
                var wal = Core.ElementPool.GetPool(p)?.TempElements;
                string wallet = wal == null ? "" : string.Join(",", wal.Where(kv => kv.Value > 0).Select(kv => kv.Key + "=" + kv.Value));
                string field = string.Join(",", (Core.ZoneManager.GetCards(p, Zone.Battlefield) ?? new List<Card>()).Select(Name));
                string gy = string.Join(",", (Core.ZoneManager.GetCards(p, Zone.Graveyard) ?? new List<Card>())
                    .Select(c => Name(c) + (c.IsAlive ? "" : "!")));
                var skill = HeroSkillSystem.ResolveSkillCard(Core, p);
                return $"T{Core.TurnEngine.TurnNumber}(刻度{GreenPlan.TurnScale(Core, p)}) {(ReferenceEquals(Core.TurnEngine.TurnPlayer, p) ? "自己回合" : "对方回合")}"
                       + $" 手[{hand}] 地{pooled.Count}/{Core.ElementPool.GetLandCap(p)}[{pool}] 彩[{wallet}] 费{Core.ElementPool.GetRemainingElementTotal(p)}"
                       + $" 场[{field}] 墓[{gy}] 技能={(skill != null && skill.IsTapped() ? "横置" : "可用")}"
                       + $" 归根记={(ReferenceEquals(GreenPlan.ReturnCastPlayer, p) ? GreenPlan.ReturnCastTurn : -1)}"
                       + $" 沃土记={(ReferenceEquals(GreenPlan.BloomCastPlayer, p) ? GreenPlan.BloomCastTurn : -1)}";
            }
        }

        // ======================================== ① 共享判据 ========================================

        private static void S1Judgements()
        {
            using (var fx = new Fx(true, new[] { NSpirit, NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther }))
            {
                var core = fx.Core;
                var me = fx.Green;
                Assert(GreenPlan.TurnScale(core, me) == 1 && GreenPlan.IsLoopDeck(core, me),
                    "① 刻度=1（先手 T1）∧ 归根循环卡组识别（IsLoopDeck）");
                Assert(GreenPlan.RouteKeyReady(core, me) && GreenPlan.M1Window(core, me) && GreenPlan.M1ShouldStart(core, me),
                    "① 先手路线 key：3 精灵+1 沃土+1 归根 → RouteKeyReady ∧ M1Window ∧ M1ShouldStart");
                Assert(GreenPlan.SacrificeCap(core, me) == 1, $"① 牺牲上限：先手刻度 1 = 1（实际 {GreenPlan.SacrificeCap(core, me)}）");
                var keep = GreenPlan.BuildKeepSet(core, me);
                Assert(keep.Count == 4 && CountName(keep, NSpirit) == 2 && CountName(keep, NBloom) == 1 && CountName(keep, NReturn) == 1,
                    $"① T1 keep 集 = 2 精灵+1 沃土+1 归根（实际 [{Names(keep)}]）");

                var hand = fx.Hand(me);
                Card b1 = hand[3], b2 = hand[4], r = hand[5], pan0 = hand[6];
                Func<List<Entity>, bool, int, bool, bool, List<Entity>> order = (list, used, turn, both, first) =>
                    GreenPlan.OrderCostDownTargets(core, me, list, used, turn, both, returnFirst: first);
                var all = hand.Cast<Entity>().ToList();
                string OrderText(List<Entity> xs) => string.Join(",", xs.Select(Name));

                b1.AddCounters(CounterRules.CostDownGreenCounter, 2, null);
                var o = order(all, false, 0, false, false);
                Assert(o.Count == 2 && ReferenceEquals(o[0], b1) && ReferenceEquals(o[1], b2),
                    $"① 减费落点·刻度 1 强制档：只落沃土、层数多的那册优先（实际 [{Names(o)}]）");

                PokeTurnNumber(core, 3);
                try
                {
                    o = order(all, false, 3, false, false);
                    Assert(o.Count == 1 && ReferenceEquals(o[0], r), $"① 减费落点·刻度 3 强制档（先手·归根未打）：只给归根（实际 [{Names(o)}]）");
                    o = order(all, true, 3, false, false);
                    Assert(o.Count == 2 && o.All(e => Name(e) == NBloom), $"① 减费落点·刻度 3 强制档（先手·归根已打）：给沃土（实际 [{Names(o)}]）");

                    // 模型座（returnFirst）：同名里绿费已清的那册不再吃减费
                    fx.SetHand(me, new[] { NSpirit, NSpirit, NSpirit, NBloom, NBloom, NReturn, NReturn });
                    hand = fx.Hand(me);
                    Card r1 = hand[5], r2 = hand[6];
                    r2.AddCounters(CounterRules.CostDownGreenCounter, 6, null);
                    all = hand.Cast<Entity>().ToList();
                    o = order(all, false, 3, false, true);
                    Assert(o.Count == 1 && ReferenceEquals(o[0], r1),
                        $"① 减费落点·模型座：同名里绿费已清（6 层）的归根不再吃减费，只给另一册（实际 [{Names(o)}]）");
                    Assert(GreenPlan.GreenCostRemaining(r2) == 0f && GreenPlan.GreenCostRemaining(r1) > 0f,
                        "① GreenCostRemaining：6 层归根绿费=0、无层归根绿费>0");
                }
                finally { PokeTurnNumber(core, 1); }

                // 评分档（刻度 5，scriptTurn=5）
                fx.SetHand(me, new[] { NSpirit, NSpirit, NBloom, NReturn, NPanther, NReturn });
                hand = fx.Hand(me);
                Card bloom = hand[2], ret1 = hand[3], pan = hand[4], ret2 = hand[5];
                all = hand.Cast<Entity>().ToList();
                PokeTurnNumber(core, 5);
                try
                {
                    o = order(all, false, 5, false, false);
                    Assert(OrderText(o) == $"{NBloom},{NReturn},{NReturn},{NPanther}",
                        $"① 评分档·脚本座（刻度 5·归根未打）：沃土 > 归根 > 阿格洛斯，小精灵剔除（实际 [{OrderText(o)}]）");
                    o = order(all, true, 5, false, false);
                    Assert(o.Count == 4 && ReferenceEquals(o[0], pan) && Name(o[1]) == NBloom,
                        $"① 评分档·脚本座（归根已打）：阿格洛斯最先，其次沃土（实际 [{OrderText(o)}]）");
                    o = order(all, false, 5, false, true);
                    Assert(o.Count == 4 && (ReferenceEquals(o[0], ret1) || ReferenceEquals(o[0], ret2))
                           && (ReferenceEquals(o[1], ret1) || ReferenceEquals(o[1], ret2)) && ReferenceEquals(o[2], bloom),
                        $"① 评分档·模型座（刻度 5·归根未打）：先给归根、其次沃土（实际 [{OrderText(o)}]）");
                    o = order(all, true, 5, false, true);
                    Assert(o.Count == 4 && ReferenceEquals(o[0], pan),
                        $"① 评分档·模型座（归根已打）：给阿格洛斯（实际 [{OrderText(o)}]）");
                    // 模型座：绿费已清的册压到 0.5 分——排在所有还要绿费的候选之后、小精灵之前
                    ret2.AddCounters(CounterRules.CostDownGreenCounter, 6, null);
                    o = order(all, false, 5, false, true);
                    Assert(o.Count == 4 && ReferenceEquals(o[o.Count - 1], ret2) && ReferenceEquals(o[0], ret1)
                           && ReferenceEquals(o[1], bloom) && ReferenceEquals(o[2], pan),
                        $"① 评分档·模型座：绿费已清的归根排最后（实际 [{OrderText(o)}]）");
                    o = order(new List<Entity> { hand[0], hand[1] }, false, 5, false, true);
                    Assert(o.Count == 2, $"① 手里只剩小精灵时保留原候选（专一原子不空转）（实际 {o.Count} 个）");
                }
                finally { PokeTurnNumber(core, 1); }

                // 铺地折叠 key：手里最后一张归根 / 阿格洛斯
                Assert(GreenPlan.IsKeyForLandFold(core, me, pan, null) && !GreenPlan.IsKeyForLandFold(core, me, ret1, null)
                       && !GreenPlan.IsKeyForLandFold(core, me, bloom, null) && !GreenPlan.IsKeyForLandFold(core, me, hand[0], null),
                    "① IsKeyForLandFold：最后一张阿格洛斯=key；两册归根 / 沃土 / 小精灵不是");
                Assert(!GreenPlan.RouteKeyReady(core, me), "① 起手 2 精灵（非 3）→ 先手 RouteKeyReady=false");
            }
        }

        // ======================================== ② M1 启动段 ========================================

        private static readonly string[] RouteHandP1 = { NSpirit, NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther };
        /// <summary>先手宽手（8 张 = 起手 7 + 先手首回合抽 1，T1 主阶段的真实手牌数）：6 精灵 + 1 沃土 + 归根。
        /// M1 铺地烧 1 只精灵、打出 2 只，T3 抽 1 只后手里 4 只精灵；M2 的 keep 集保 2 只
        ///（T3 归根前：墓地 ≤1 张时按「归根后」口径保 2 精灵 + 2 沃土），余下 2 只可烧，才凑得齐守恒闸要的「段前铺 2 张地」。
        /// 标准 3 精灵手（RouteHandP1）在 T3 只剩 1 张可烧，会被 sac-guard 判死（见 ③ 负例）。</summary>
        private static readonly string[] WideHandP1 = { NSpirit, NSpirit, NSpirit, NSpirit, NSpirit, NSpirit, NBloom, NReturn };
        private static readonly string[] RouteHandP2 = { NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther, NPanther };

        private static void S2M1()
        {
            // 负例①：key 不齐（先手只有 1 只小精灵）→ 零改动拒绝
            using (var fx = new Fx(true, new[] { NSpirit, NBloom, NBloom, NReturn, NPanther, NPanther, NPanther }))
            {
                var core = fx.Core;
                var me = fx.Green;
                string before = fx.State(me);
                int seq = GreenOptionExecutor.M1SuccessSeq;
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT2);
                Assert(!cs && GreenOptionExecutor.LastCanStartWhy == "m1-window-or-key",
                    $"② M1 入口·key 不齐：CanStart=false why=m1-window-or-key（实际 {cs}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                bool ok = GreenOptionExecutor.ExecuteM1Perfect(core, me);
                Assert(!ok && GreenOptionExecutor.LastFail == "m1:not-ready" && !GreenOptionExecutor.LastBroken
                       && fx.State(me) == before && GreenOptionExecutor.M1SuccessSeq == seq,
                    $"② M1 key 不齐：零改动拒绝（LastFail={GreenOptionExecutor.LastFail}，局面逐值不变）");
            }

            // 先手 T1：落 1 地 → 精灵 → 献 1 → 精灵#2
            using (var fx = new Fx(true, RouteHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                string before = fx.State(me);
                // 负例②：技能已横置 → 不接管；解除横置后照常
                var skill = HeroSkillSystem.ResolveSkillCard(core, me);
                skill?.Tap();
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT2);
                Assert(skill != null && !cs && GreenOptionExecutor.LastCanStartWhy == "skill-tapped",
                    $"② M1 入口·技能已横置：why=skill-tapped（实际 {cs}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                string beforeTapped = fx.State(me);
                int seq = GreenOptionExecutor.M1SuccessSeq;
                bool ok = GreenOptionExecutor.ExecuteM1Perfect(core, me);
                Assert(!ok && GreenOptionExecutor.LastFail == "m1:not-ready" && fx.State(me) == beforeTapped && GreenOptionExecutor.M1SuccessSeq == seq,
                    "② M1 技能已横置：零改动拒绝");
                skill?.Untap();

                cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT2);
                Assert(cs && GreenOptionExecutor.LastCanStartWhy == null,
                    $"② M1 入口·key 齐 + 技能可用：CanStart=true 且 why 清空（实际 {cs}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                int esf = GreenOptionExecutor.EndStateFails;
                ok = GreenOptionExecutor.ExecuteM1Perfect(core, me);
                var hand = fx.Hand(me);
                Info($"[M1 先手] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} 前：{before}");
                Info($"[M1 先手] 后：{fx.State(me)}");
                // 注：献祭成功后 LastBroken 按设计恒为 true（「已发生不可逆消耗」），成功断言不看它。
                Assert(ok && GreenOptionExecutor.LastFail == null
                       && GreenOptionExecutor.M1SuccessSeq == seq + 1 && GreenOptionExecutor.EndStateFails == esf
                       && GreenPlan.M1Completed(core, me) && GreenOptionExecutor.M1EndStateOk(core, me),
                    $"② M1 先手：整段成功（M1SuccessSeq +1、端态不符不增、M1Completed）fail={GreenOptionExecutor.LastFail ?? "-"}");
                Assert(GreenPlan.SpiritsOnField(core, me) == 1 && GreenPlan.GyCount(core, me) == 1,
                    $"② M1 先手端态：场 1 精灵、墓 1 张（献发生）（实际 场{GreenPlan.SpiritsOnField(core, me)} 墓{GreenPlan.GyCount(core, me)}）");
                var pooled = core.ElementPool.GetPooledCards(me).ToList();
                Assert(pooled.Count == 1 && pooled.Count(pc => pc?.SourceCard != null && Name(pc.SourceCard) == NBloom) == 1,
                    $"② M1 先手端态：池 1 地，由多出的那张沃土充当（实际 [{Names(pooled.Select(pc => pc?.SourceCard))}]）");
                Assert(CountName(hand, NSpirit) == 1 && CountName(hand, NBloom) == 1 && CountName(hand, NReturn) == 1 && CountName(hand, NPanther) == 1,
                    $"② M1 先手端态：手牌 = 1 精灵+1 沃土+1 归根+1 阿格洛斯（实际 [{LayersText(hand)}]）");
                var layered = hand.Where(c => c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0).ToList();
                Assert(layered.Count == 1 && Name(layered[0]) == NBloom && layered[0].GetCounterCount(CounterRules.CostDownGreenCounter) == 4,
                    $"② 双减费修复：两只小精灵各 +2、全落在沃土 = 恰 4 层，别的手牌 0 层（实际 [{LayersText(hand)}]）");
                Assert(hand.All(c => c.IsAlive) && GreenPlan.SacrificeCastTurn == core.TurnEngine.TurnNumber,
                    "② M1 先手：手牌全存活标记 ∧ SacrificeCastTurn=本回合");
            }

            // 后手 T2：落 2 地 → 精灵×2 → 献 2 → 沃土 → 铺到上限
            using (var fx = new Fx(false, RouteHandP2))
            {
                var core = fx.Core;
                var me = fx.Green;
                fx.PassTurn(NSpirit); // 先手（红）结束 T1；绿方 T2 的抽牌钉成小精灵
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 1
                       && GreenPlan.RouteKeyReady(core, me),
                    $"② 推进到后手 T2（刻度 1）且路线 key 齐（2 精灵+2 沃土+1 归根）；{fx.State(me)}");
                int seq = GreenOptionExecutor.M1SuccessSeq;
                int esf = GreenOptionExecutor.EndStateFails;
                Info($"[M1 后手] 前：{fx.State(me)}");
                bool ok = GreenOptionExecutor.ExecuteM1Perfect(core, me);
                Info($"[M1 后手] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} 后：{fx.State(me)}");
                var hand = fx.Hand(me);
                Assert(ok && GreenOptionExecutor.LastFail == null
                       && GreenOptionExecutor.M1SuccessSeq == seq + 1 && GreenOptionExecutor.EndStateFails == esf
                       && GreenPlan.M1Completed(core, me) && GreenOptionExecutor.M1EndStateOk(core, me),
                    $"② M1 后手：整段成功 fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}");
                Assert(GreenPlan.SpiritsOnField(core, me) == 0 && GreenPlan.GraveCopies(core, me, NBloom) >= 1 && GreenPlan.GyCount(core, me) >= 3,
                    $"② M1 后手端态：两只精灵都献掉（场 0）、沃土已结算进墓（实际 场{GreenPlan.SpiritsOnField(core, me)} 墓沃土{GreenPlan.GraveCopies(core, me, NBloom)}）");
                Assert(GreenPlan.TotalLands(core, me) >= 2 && CountName(hand, NReturn) == 1,
                    $"② M1 后手端态：地 ≥2、归根留手（实际 地{GreenPlan.TotalLands(core, me)} 归根手{CountName(hand, NReturn)}）");
                Assert(hand.All(c => c.GetCounterCount(CounterRules.CostDownGreenCounter) <= 4)
                       && hand.All(c => c.IsAlive),
                    $"② M1 后手：手牌无多余减费层（≤4）∧ 全存活标记（实际 [{LayersText(hand)}]）");
            }
        }

        // ======================================== ③ M2 段 ========================================

        /// <summary>先手路线推进到 T3 主阶段并跑完 M1（M2 的前置）。</summary>
        private static void RouteP1ThroughM1(Fx fx)
        {
            if (!GreenOptionExecutor.ExecuteM1Perfect(fx.Core, fx.Green))
                throw new InvalidOperationException("③/④ 夹具：先手 M1 没跑通 " + GreenOptionExecutor.LastFail);
            fx.PassTurn(null);
            fx.PassTurn(NSpirit);
        }

        private static void S3M2()
        {
            // 负例：M1 未完成 → M2 入口关闭，Apply 零改动拒绝
            using (var fx = new Fx(true, RouteHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                string before = fx.State(me);
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4);
                Assert(!cs && GreenOptionExecutor.LastCanStartWhy == "m1-not-done",
                    $"③ M2 入口·M1 未完成：why=m1-not-done（实际 {cs}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4);
                Assert(!ok && GreenOptionExecutor.LastFail == "m2:not-ready" && !GreenOptionExecutor.LastBroken
                       && fx.State(me) == before && GreenOptionExecutor.EndStateFails == esf,
                    $"③ M2 不可开时 Apply：零改动拒绝（LastFail={GreenOptionExecutor.LastFail}）");
            }

            // 先手 T3·负例：标准 key 手（3 精灵）跑完 M1 后，T3 手里可烧的牌只有 1 张 → 守恒预估「献后付不出归根」→ 闸在献之前判死
            using (var fx = new Fx(true, RouteHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                RouteP1ThroughM1(fx);
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 3 && GreenPlan.M2Window(core, me),
                    $"③ 推进到先手 T3（刻度 3）主阶段；{fx.State(me)}");
                string before = fx.State(me);
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4);
                string why = GreenOptionExecutor.LastCanStartWhy;
                Info($"[M2 先手 T3·标准手] canStart={cs} why={why ?? "-"} proj={GreenOptionExecutor.LastM2Proj ?? "-"}｜{before}");
                Assert(!cs && why == "sac-guard",
                    $"③ M2 入口·先手 T3 标准 key 手：守恒闸判死 why=sac-guard（实际 {cs}/{why ?? "null"} proj={GreenOptionExecutor.LastM2Proj ?? "-"}）");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4);
                Assert(!ok && GreenOptionExecutor.LastFail == "m2:not-ready" && !GreenOptionExecutor.LastBroken
                       && fx.State(me) == before && GreenOptionExecutor.EndStateFails == esf,
                    $"③ M2 闸判死后 Apply：零改动拒绝（LastFail={GreenOptionExecutor.LastFail}，局面逐值不变）");
            }

            // 先手 T3·正例：宽手（见 WideHandP1）→ T3 有 2 张可烧 → 闸放行、整段跑完
            using (var fx = new Fx(true, WideHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                RouteP1ThroughM1(fx);
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 3,
                    $"③ 推进到先手 T3（刻度 3）主阶段；{fx.State(me)}");
                string before = fx.State(me);
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4);
                string why = GreenOptionExecutor.LastCanStartWhy;
                Info($"[M2 先手 T3·宽手] canStart={cs} why={why ?? "-"} proj={GreenOptionExecutor.LastM2Proj ?? "-"}｜{before}");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = cs && GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4);
                Info($"[M2 先手 T3·宽手] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}｜后：{fx.State(me)}");
                Assert(cs, $"③ M2 先手 T3·宽手：入口闸放行（实际 why={why ?? "-"} proj={GreenOptionExecutor.LastM2Proj ?? "-"}）");
                Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf,
                    $"③ M2 先手 T3：整段成功、端态校验通过（fail={GreenOptionExecutor.LastFail ?? "-"}）");
                Assert(GreenPlan.GraveCopies(core, me, NReturn) >= 1,
                    $"③ M2 先手 T3 端态：归根已结算入墓（实际 墓归根{GreenPlan.GraveCopies(core, me, NReturn)}）");
                Assert(fx.Hand(me).All(c => c.IsAlive), "③ M2 先手 T3：归根回手的牌全部带存活标记（IsAlive 复位）");
            }

            // 后手 T4
            using (var fx = new Fx(false, RouteHandP2))
            {
                var core = fx.Core;
                var me = fx.Green;
                fx.PassTurn(NSpirit);
                if (!GreenOptionExecutor.ExecuteM1Perfect(core, me))
                    throw new InvalidOperationException("③ 夹具：后手 M1 没跑通 " + GreenOptionExecutor.LastFail);
                fx.PassTurn(null);
                fx.PassTurn(NSpirit);
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 3,
                    $"③ 推进到后手 T4（刻度 3）主阶段；{fx.State(me)}");
                bool cs = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4);
                string why = GreenOptionExecutor.LastCanStartWhy;
                Info($"[M2 后手 T4] canStart={cs} why={why ?? "-"} proj={GreenOptionExecutor.LastM2Proj ?? "-"}");
                Info($"[M2 后手 T4] 前：{fx.State(me)}");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = cs && GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4);
                Info($"[M2 后手 T4] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}");
                Info($"[M2 后手 T4] 后：{fx.State(me)}");
                Assert(cs, $"③ M2 后手 T4：入口闸放行（实际 why={why ?? "-"}）");
                Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf,
                    $"③ M2 后手 T4：整段成功、端态校验通过（fail={GreenOptionExecutor.LastFail ?? "-"}）");
                Assert(GreenPlan.GraveCopies(core, me, NReturn) >= 1, "③ M2 后手 T4 端态：归根已结算入墓");
                Assert(fx.Hand(me).All(c => c.IsAlive), "③ M2 后手 T4：归根回手的牌全部带存活标记");
            }
        }

        // ======================================== ④ Payoff / 尾段 option 行 ========================================

        private static void S4Payoff()
        {
            // 行契约：M1/M2/判别闸行不再枚举；mode 3/4 的形态与表头顺序
            using (var fx = new Fx(true, RouteHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, me);
                var modes = lae.Actions.Where(a => a.Type == TideActionType.GreenCycle).Select(a => a.ModeIndex).ToList();
                Assert(modes.All(m => m == GreenOptionExecutor.ModePayoff || m == GreenOptionExecutor.ModePayoffCast),
                    $"④ LAE 绿宏行只含 Payoff(3)/尾段(4)——旧两步 / M1 / M2 / 判别闸行（0/1/2/5/6）不再枚举（实际 [{string.Join(",", modes)}]）");
                Assert(modes.Count == 0 || modes.SequenceEqual(new[] { 3 }) || modes.SequenceEqual(new[] { 4 })
                       || modes.SequenceEqual(new[] { 3, 4 }),
                    $"④ 绿宏行表头顺序 = [mode3, mode4]（T1 无行 = 空表合法；实际 [{string.Join(",", modes)}]）");
                bool cs3 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff);
                Assert(!cs3 && GreenOptionExecutor.LastCanStartWhy == "return-not-affordable",
                    $"④ Payoff 入口·归根付不出：why=return-not-affordable（实际 {cs3}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                foreach (var a in lae.Actions.Take(modes.Count))
                    Assert(a.Type == TideActionType.GreenCycle && a.Card == null && a.PickMode == 2 && a.SourceIndex == -1 && a.TargetIndex == -1,
                        $"④ option 行形态：Card=null / PickMode=2 / SourceIndex=-1 / TargetIndex=-1（mode {a.ModeIndex}）");
                bool cs4 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast);
                Assert(!cs4 && GreenOptionExecutor.LastCanStartWhy == "return-not-cast",
                    $"④ 尾段入口·归根还没从手牌打出：why=return-not-cast（实际 {cs4}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
            }

            // Payoff（mode 3）整段。合成钱包：把「多回合攒费」压进单回合，只验段形执行不验攒费
            //（镜像已退役的旧 ⑬ 场景口径——那个场景红在 option 行为空，这里把行的前置逐项摆齐）。
            using (var fx = new Fx(true, new[] { NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther, NPanther }))
            {
                var core = fx.Core;
                var me = fx.Green;
                SeedWallet(core, me);
                var hand = fx.Hand(me);
                Assert(PlayPinned(fx, hand[0], hand[4]) && GreenPlan.SpiritsOnField(core, me) == 1,
                    "④ Payoff 夹具：小精灵登场（场上有可献材料），减费钉在归根上");
                Assert(Lay(fx, hand[5]) && GreenPlan.HasPantherInPool(core, me) && GreenPlan.HandCopies(core, me, NPanther) == 1,
                    $"④ Payoff 夹具：一张阿格洛斯当土地进池（池侧材料）、一张留手（入口读账单用）；{fx.State(me)}");
                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, me);
                bool p3 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff);
                Info($"[Payoff] canStart={p3} why={GreenOptionExecutor.LastCanStartWhy ?? "-"} 绿宏行=[{GreenModes(lae)}]｜{fx.State(me)}");
                Assert(p3 && GreenOptionExecutor.LastCanStartWhy == null,
                    $"④ Payoff 入口：放行（实际 {p3}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                Assert(GreenModes(lae) == "3" && lae.Actions[0].Type == TideActionType.GreenCycle,
                    $"④ LAE 表头恰一行 Payoff(3)——尾段行不出（归根还没从手牌打出）（实际 [{GreenModes(lae)}]，共 {lae.Actions.Count} 行）");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = LegalActionEnumerator.Apply(core, me, lae.Actions[0]);
                Info($"[Payoff] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}｜后：{fx.State(me)}");
                Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf,
                    $"④ Payoff 整段（沃土 → 献 → 归根 → 重铺 → 阿格洛斯）：成功、端态校验通过（fail={GreenOptionExecutor.LastFail ?? "-"}）");
                Assert(GreenPlan.AgrosOnField(core, me) == 1 && GreenPlan.HandCopies(core, me, NPanther) == 0,
                    $"④ Payoff 端态：阿格洛斯入场、手里不再有（实际 场{GreenPlan.AgrosOnField(core, me)} 手{GreenPlan.HandCopies(core, me, NPanther)}）");
                Assert(fx.Hand(me).All(c => c.IsAlive), "④ Payoff：归根回手的牌全部带存活标记");
                bool p4 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast);
                Assert(!p4 && GreenOptionExecutor.LastCanStartWhy == "panther-not-in-hand",
                    $"④ 尾段入口·阿格洛斯已打出（手里没有）：why=panther-not-in-hand——入口先查手里有没有，再查在不在场（实际 {p4}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
            }

            // 尾段（mode 4）整段。Setup 已完成态 = 归根从手牌打出过 ∧ 阿格洛斯回手 ∧ 池 + 可铺够得到 11
            using (var fx = new Fx(true, new[] { NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther, NPanther }))
            {
                var core = fx.Core;
                var me = fx.Green;
                SeedWallet(core, me);
                core.ElementPool.GetPool(me).GlobalTurnIndex = 12; // 地牌上限曲线推到 10（多回合攒地压进单回合）
                var hand = fx.Hand(me);
                Card b1 = hand[2], r = hand[4];
                Assert(PlayPinned(fx, b1, null) && core.ElementPool.GetLandCap(me) >= 11,
                    $"④ 尾段夹具：沃土把地牌上限抬到 ≥11（实际 cap={core.ElementPool.GetLandCap(me)}）");
                foreach (var c in fx.Hand(me).Where(c => !ReferenceEquals(c, r)).ToList()) Lay(fx, c);
                for (int guard = 0; GreenPlan.TotalLands(core, me) < 11 && guard < 12; guard++)
                    Lay(fx, fx.Inject(me, NSpirit));
                Assert(GreenPlan.TotalLands(core, me) >= 11 && GreenPlan.HandCopies(core, me, NReturn) == 1,
                    $"④ 尾段夹具：手牌（除归根）全铺成地、补小精灵铺到 11 地（实际 地{GreenPlan.TotalLands(core, me)}/{core.ElementPool.GetLandCap(me)} 归根手{GreenPlan.HandCopies(core, me, NReturn)}）");
                Card poolPanther = null;
                foreach (var pc in core.ElementPool.GetPooledCards(me))
                    if (pc?.SourceCard != null && Name(pc.SourceCard) == NPanther) { poolPanther = pc.SourceCard; break; }
                Assert(poolPanther != null && Sacrifice(fx, poolPanther) && !poolPanther.IsAlive,
                    "④ 尾段夹具：献掉池里的一张阿格洛斯（进墓、带死亡标记）");
                Assert(PlayPinned(fx, r, null) && ReferenceEquals(GreenPlan.ReturnCastPlayer, me)
                       && GreenPlan.HandCopies(core, me, NPanther) == 1 && poolPanther.IsAlive,
                    $"④ 尾段夹具：归根把阿格洛斯捞回手（Setup 完成、存活标记复位）；{fx.State(me)}");
                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, me);
                bool p4 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast);
                Info($"[尾段] canStart={p4} why={GreenOptionExecutor.LastCanStartWhy ?? "-"} 绿宏行=[{GreenModes(lae)}]｜{fx.State(me)}");
                Assert(p4 && GreenOptionExecutor.LastCanStartWhy == null,
                    $"④ 尾段入口：放行（实际 {p4}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                Assert(GreenModes(lae) == "4" && lae.Actions[0].Type == TideActionType.GreenCycle,
                    $"④ LAE 表头恰一行尾段(4)——Payoff(3) 不出（归根不在手）（实际 [{GreenModes(lae)}]，共 {lae.Actions.Count} 行）");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = LegalActionEnumerator.Apply(core, me, lae.Actions[0]);
                Info($"[尾段] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}｜后：{fx.State(me)}");
                Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf
                       && GreenPlan.AgrosOnField(core, me) == 1,
                    $"④ 尾段整段（重铺 → 阿格洛斯）：成功、阿格洛斯入场（fail={GreenOptionExecutor.LastFail ?? "-"} 场{GreenPlan.AgrosOnField(core, me)}）");
            }

            // 路线推进到 T5：看 Payoff / 尾段行与端态
            using (var fx = new Fx(true, WideHandP1))
            {
                var core = fx.Core;
                var me = fx.Green;
                RouteP1ThroughM1(fx);
                if (!GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4))
                    throw new InvalidOperationException("④ 夹具：先手 M2 没跑通 " + GreenOptionExecutor.LastFail);
                fx.PassTurn(null);
                fx.PassTurn(NSpirit);
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 5,
                    $"④ 推进到先手 T5（刻度 5）主阶段");
                ProbeGreenRows(fx, "T5");
                // 这条路线（宽手里没有阿格洛斯）走到 T5：池 / 墓 / 手都没有阿格洛斯 → 两个 option 行都不出，入口各报各的原因
                bool t5p3 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff);
                Assert(!t5p3 && GreenOptionExecutor.LastCanStartWhy == "panther-not-in-pool-grave",
                    $"④ T5 入口·池 / 墓没有阿格洛斯：Payoff why=panther-not-in-pool-grave（实际 {t5p3}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
                bool t5p4 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast);
                Assert(!t5p4 && GreenOptionExecutor.LastCanStartWhy == "panther-not-in-hand",
                    $"④ T5 入口·手里没有阿格洛斯：尾段 why=panther-not-in-hand（实际 {t5p4}/{GreenOptionExecutor.LastCanStartWhy ?? "null"}）");
            }

            // 后手 T6 · 自然状态的 Payoff 整段（不播种钱包）：后手路线 M1(T2) → M2(T4) 之后补 3 张小精灵进手牌
            //（模拟手牌更多的局）→ 池里有阿格洛斯、手里有归根与阿格洛斯 → Payoff 行在，整段跑到阿格洛斯入场。
            // 2026-12-09 实测过的疑点：入口闸把 0 层归根算进「可铺手牌」，段内两只小精灵的 −4 落到归根上后它不能再当地——
            // 这个局面下献前闸照样过（多出来的小精灵补上了），没有出现「行在却 Payoff:gate:tail」。
            using (var fx = new Fx(false, RouteHandP2))
            {
                var core = fx.Core;
                var me = fx.Green;
                fx.PassTurn(NSpirit);
                if (!GreenOptionExecutor.ExecuteM1Perfect(core, me))
                    throw new InvalidOperationException("④ 夹具：后手 M1 没跑通 " + GreenOptionExecutor.LastFail);
                fx.PassTurn(null);
                fx.PassTurn(NSpirit);
                if (!GreenOptionExecutor.Apply(core, me, GreenOptionExecutor.ModeOpenT4))
                    throw new InvalidOperationException("④ 夹具：后手 M2 没跑通 " + GreenOptionExecutor.LastFail);
                fx.PassTurn(null);
                fx.PassTurn(NSpirit);
                Assert(ReferenceEquals(core.TurnEngine.TurnPlayer, me) && GreenPlan.TurnScale(core, me) == 5,
                    $"④ 推进到后手 T6（刻度 5）主阶段");
                for (int i = 0; i < 3; i++) fx.Inject(me, NSpirit);
                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, me);
                bool p3 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff);
                Info($"[T6·后手] canStart={p3} why={GreenOptionExecutor.LastCanStartWhy ?? "-"} 绿宏行=[{GreenModes(lae)}]｜{fx.State(me)}");
                Assert(p3 && GreenOptionExecutor.LastCanStartWhy == null && GreenModes(lae) == "3",
                    $"④ 后手 T6 自然状态：Payoff 行在、尾段行不出（实际 {p3}/{GreenOptionExecutor.LastCanStartWhy ?? "null"} 行=[{GreenModes(lae)}]）");
                int esf = GreenOptionExecutor.EndStateFails;
                bool ok = LegalActionEnumerator.Apply(core, me, lae.Actions[0]);
                Info($"[T6·后手] ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}｜后：{fx.State(me)}");
                Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf
                       && GreenPlan.AgrosOnField(core, me) == 1,
                    $"④ 后手 T6 Payoff 整段：成功、阿格洛斯入场（fail={GreenOptionExecutor.LastFail ?? "-"} 场{GreenPlan.AgrosOnField(core, me)}）");
                Assert(fx.Hand(me).All(c => c.IsAlive), "④ 后手 T6 Payoff：归根回手的牌全部带存活标记");
            }
        }

        /// <summary>枚举当前绿宏行并打印入口读数；表里有绿宏行就 Apply 掉第一行，断言「阿格洛斯入场」端态
        ///（mode 3 / mode 4 的 VerifyEndState 同判）。没有行只打印不断言（读数供人判）。</summary>
        private static void ProbeGreenRows(Fx fx, string tag)
        {
            var core = fx.Core;
            var me = fx.Green;
            var lae = new LegalActionEnumerator();
            lae.Enumerate(core, me);
            bool p3 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff);
            string w3 = GreenOptionExecutor.LastCanStartWhy;
            bool p4 = GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast);
            string w4 = GreenOptionExecutor.LastCanStartWhy;
            Info($"[{tag}] {fx.State(me)}");
            Info($"[{tag}] 行数={lae.Actions.Count} 绿宏行=[{GreenModes(lae)}] 手=[{LayersText(fx.Hand(me))}]");
            Info($"[{tag}] Payoff(3) canStart={p3} why={w3 ?? "-"} | 尾段(4) canStart={p4} why={w4 ?? "-"}");
            Info($"[{tag}] 行类型=[{string.Join(",", lae.Actions.GroupBy(a => a.Type).Select(g => g.Key + "x" + g.Count()))}]");
            TideAction? row = null;
            foreach (var a in lae.Actions)
                if (a.Type == TideActionType.GreenCycle) { row = a; break; }
            if (!row.HasValue) return;
            int esf = GreenOptionExecutor.EndStateFails;
            bool ok = LegalActionEnumerator.Apply(core, me, row.Value);
            Info($"[{tag}] Apply mode={row.Value.ModeIndex} ok={ok} fail={GreenOptionExecutor.LastFail ?? "-"} detail={GreenOptionExecutor.LastFailDetail ?? "-"}");
            Info($"[{tag}] 后：{fx.State(me)}");
            Assert(ok && GreenOptionExecutor.LastFail == null && GreenOptionExecutor.EndStateFails == esf
                   && GreenPlan.AgrosOnField(core, me) == 1,
                $"④ {tag}：option 行（mode {row.Value.ModeIndex}）Apply 后阿格洛斯入场、端态校验通过（fail={GreenOptionExecutor.LastFail ?? "-"} 场{GreenPlan.AgrosOnField(core, me)}）");
            Assert(fx.Hand(me).All(c => c.IsAlive), $"④ {tag}：段末手牌全部带存活标记");
        }

        // ======================================== ⑤ 归根回手减费（IsAlive） ========================================

        /// <summary>直接走引擎打一张手牌，并像执行器 Cast 那样把小精灵的「专一 +2 层」钉在指定手牌上
        ///（本方法**没有补层兜底**——涨没涨层完全由引擎的加层原子决定）。</summary>
        private static bool PlayPinned(Fx fx, Card card, Card pin)
        {
            var core = fx.Core;
            var me = fx.Green;
            var saved = TargetSelectionService.ExplicitAutoOrder;
            TargetSelectionService.ExplicitAutoOrder = req =>
            {
                if (req == null || req.PromptAtom != AtomicEffectType.AddCostDownGreen || req.Candidates == null) return null;
                Entity hit = req.Candidates.FirstOrDefault(e => e != null && ReferenceEquals(e, pin));
                if (hit == null) return null;
                var ordered = new List<Entity> { hit };
                foreach (var e in req.Candidates) if (!ReferenceEquals(e, hit)) ordered.Add(e);
                return ordered;
            };
            try
            {
                var action = new TideAction
                {
                    Type = TideActionType.PlayCard, Card = card, ModeIndex = 0,
                    Targets = pin != null ? new List<Entity> { pin } : null,
                    SourceIndex = -1, TargetIndex = -1,
                };
                if (!LegalActionEnumerator.Apply(core, me, action)) return false;
                if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
                return true;
            }
            finally { TargetSelectionService.ExplicitAutoOrder = saved; }
        }

        private static void S5ReturnDiscount()
        {
            using (var fx = new Fx(true, new[] { NSpirit, NSpirit, NSpirit, NBloom, NBloom, NReturn, NPanther }))
            {
                var core = fx.Core;
                var me = fx.Green;
                // 钱包直写播种（镜像旧 ⑬ 场景的「⑤ 式」：只验回手后的加层，不验攒费）
                var wal = core.ElementPool.GetPool(me).TempElements;
                foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray, ManaType.Any })
                    wal[color] = (wal.TryGetValue(color, out var v0) ? v0 : 0) + 20;

                var hand = fx.Hand(me);
                Card s1 = hand[0], s2 = hand[1], r = hand[5];
                int Layers(Card c) => c.GetCounterCount(CounterRules.CostDownGreenCounter);
                bool In(Card c, Zone z) => core.ZoneManager.IsCardInZone(c, me, z);

                // 1) 小精灵登场 → 专一 +2 层钉在归根上（引擎原子直接生效）
                Assert(PlayPinned(fx, s1, r) && Layers(r) == 2 && In(r, Zone.Hand),
                    $"⑤ 小精灵 #1：专一 +2 层落在归根（实际 {Layers(r)} 层）");
                // 2) 把它献掉：进墓并带死亡标记
                bool sacOk = Sacrifice(fx, s1);
                Assert(sacOk && In(s1, Zone.Graveyard) && !s1.IsAlive,
                    $"⑤ 献掉场上的小精灵：进墓且带死亡标记 IsAlive=false（实际 sacOk={sacOk} 墓={In(s1, Zone.Graveyard)} alive={s1.IsAlive}）");
                // 3) 归根：整批墓地回手 → 引擎在进手牌时复位存活标记
                Assert(PlayPinned(fx, r, null) && In(s1, Zone.Hand) && s1.IsAlive,
                    $"⑤ 归根回手：小精灵回到手牌且 IsAlive 已复位（实际 手={In(s1, Zone.Hand)} alive={s1.IsAlive}）");
                Assert(fx.Hand(me).All(c => c.IsAlive), $"⑤ 归根回手后手牌全存活标记（实际 [{LayersText(fx.Hand(me))}]）");
                // 4) 回手的小精灵能吃减费：第二只的 +2 层钉在它身上，恰好 +2（本方法无补层兜底）
                int before = Layers(s1);
                Assert(PlayPinned(fx, s2, s1) && Layers(s1) == before + 2,
                    $"⑤ 回手卡吃减费：被钉住的回手小精灵恰 +2 层（实际 {before}→{Layers(s1)}）");
                Assert(fx.Hand(me).Where(c => !ReferenceEquals(c, s1)).All(c => Layers(c) == (ReferenceEquals(c, r) ? 2 : 0)),
                    $"⑤ 减费没有落到别的手牌上（实际 [{LayersText(fx.Hand(me))}]）");
                // 5) 反例（可证伪）：把回手卡标回 IsAlive=false（= 修复前归根回手的状态）→ 加层原子跳过它
                s1.IsAlive = false;
                before = Layers(s1);
                var caster = fx.Hand(me).FirstOrDefault(c => Name(c) == NSpirit && !ReferenceEquals(c, s1));
                Assert(caster != null && PlayPinned(fx, caster, s1) && Layers(s1) == before,
                    $"⑤ 反例：IsAlive=false 的手牌吃不到减费（实际 {before}→{Layers(s1)}）");
                s1.IsAlive = true;
                Info($"[⑤] 收：{fx.State(me)}");
            }
        }

        // ======================================== ⑥ 脚本座整局读数 ========================================

        private sealed class ScriptStat
        {
            public string Fingerprint;
            public int ReturnPlays, PantherPlays, BloomPlays, SkillUses;
            public bool GreenWon, Completed;
            public int Errors, DeadHandCards, Turns;
        }

        private static ScriptStat PlayScript(List<CardData> d1, string sk1, List<CardData> d2, string sk2, bool greenIsP1, int seed)
        {
            ResetGreenStatic();
            var core = GameCore.Instance;
            var st = new ScriptStat();
            Action<CardPlayEvent> onPlay = e =>
            {
                var green = greenIsP1 ? core.Player1 : core.Player2;
                if (e?.PlayedCard == null || green == null || !ReferenceEquals(e.Player, green) || e.FromZone != Zone.Hand) return;
                string n = GreenPlan.NameOf(e.PlayedCard);
                if (n == NReturn) st.ReturnPlays++;
                else if (n == NPanther) st.PantherPlays++;
                else if (n == NBloom) st.BloomPlays++;
            };
            Action<HeroSkillActivatedEvent> onSkill = e =>
            {
                var green = greenIsP1 ? core.Player1 : core.Player2;
                if (green != null && e != null && ReferenceEquals(e.Player, green)) st.SkillUses++;
            };
            EventManager.Instance.Subscribe<CardPlayEvent>(onPlay);
            EventManager.Instance.Subscribe<HeroSkillActivatedEvent>(onSkill);
            try
            {
                var res = AiDuelRunner.Run(new DuelConfig
                {
                    Deck1 = d1, Deck2 = d2, SkillCardId1 = sk1, SkillCardId2 = sk2, Seed = seed,
                    Strategy1 = AiStrategy.AutoMatch(d1), Strategy2 = AiStrategy.AutoMatch(d2),
                    Label1 = greenIsP1 ? "绿" : "红", Label2 = greenIsP1 ? "红" : "绿",
                });
                st.Completed = res.Completed;
                st.Errors = res.Errors.Count;
                st.Turns = res.TotalTurns;
                st.GreenWon = res.Winner != null && ReferenceEquals(res.Winner, greenIsP1 ? core.Player1 : core.Player2);
                foreach (var p in new[] { core.Player1, core.Player2 })
                {
                    var h = core.ZoneManager.GetCards(p, Zone.Hand);
                    if (h != null) st.DeadHandCards += h.Count(c => c != null && !c.IsAlive);
                }
                st.Fingerprint = $"{(res.Winner == null ? "-" : ReferenceEquals(res.Winner, core.Player1) ? "P1" : "P2")}|{res.Reason}|{res.TotalTurns}"
                                  + $"|{res.Life1}|{res.Life2}|{res.Plays1}|{res.Plays2}|{res.SkillUses1}|{res.SkillUses2}|{res.Errors.Count}";
                return st;
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onPlay);
                EventManager.Instance.Unsubscribe(onSkill);
            }
        }

        private static void S6ScriptSmoke()
        {
            string greenSkill = DeckCatalog.Load(GreenDeckName)?.skillCardId;
            string redSkill = DeckCatalog.Load(RedDeckName)?.skillCardId;
            var green = BattleDeckSources.LoadDeckByName(GreenDeckName);
            var red = BattleDeckSources.LoadDeckByName(RedDeckName);
            if (green == null || red == null || green.Count == 0 || red.Count == 0)
            {
                Assert(false, $"⑥ 预组卡组缺失：{GreenDeckName} / {RedDeckName}");
                return;
            }
            var comp = new Dictionary<string, int>();
            foreach (var c in green) comp[c.CardName] = (comp.TryGetValue(c.CardName, out var k) ? k : 0) + 1;
            Info($"⑥ 绿预组 {green.Count} 张：" + string.Join("、", comp.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "×" + kv.Value))
                 + $"；技能卡={greenSkill ?? "无"}；红预组 {red.Count} 张，技能卡={redSkill ?? "无"}");

            var matchups = new (string label, List<CardData> d1, string sk1, List<CardData> d2, string sk2, bool greenIsP1)[]
            {
                ("绿先手 打 红", green, greenSkill, red, redSkill, true),
                ("绿后手 打 红", red, redSkill, green, greenSkill, false),
                ("绿 镜像（只读先手）", green, greenSkill, green, greenSkill, true),
            };
            const int games = 12;
            int sumReturn = 0, sumPanther = 0, sumSkill = 0, sumBloom = 0;
            foreach (var m in matchups)
            {
                int detFail = 0, errors = 0, unfinished = 0, dead = 0, wins = 0;
                int ret = 0, panther = 0, skill = 0, bloom = 0, turns = 0, agrosTurnSum = 0;
                var fps = new List<string>();
                for (int i = 0; i < games; i++)
                {
                    int seed = Seed + i;
                    var st = PlayScript(m.d1, m.sk1, m.d2, m.sk2, m.greenIsP1, seed);
                    if (st.Errors > 0) errors++;
                    if (!st.Completed) unfinished++;
                    dead += st.DeadHandCards;
                    if (st.GreenWon) wins++;
                    ret += st.ReturnPlays; panther += st.PantherPlays; skill += st.SkillUses; bloom += st.BloomPlays; turns += st.Turns;
                    fps.Add(st.Fingerprint);
                    if (i < 4)
                    {
                        var again = PlayScript(m.d1, m.sk1, m.d2, m.sk2, m.greenIsP1, seed);
                        if (again.Fingerprint != st.Fingerprint) detFail++;
                    }
                }
                sumReturn += ret; sumPanther += panther; sumSkill += skill; sumBloom += bloom;
                Info($"⑥ {m.label}：{games} 局（seed {Seed}..{Seed + games - 1}）绿胜 {wins}/{games}，均 {turns / (float)games:F1} 回合；"
                     + $"绿方合计 牺牲 {skill} 次 / 沃土 {bloom} / 归根 {ret} / 阿格洛斯 {panther} 次；异常 {errors}，未完 {unfinished}，终局死标记手牌 {dead}；"
                     + $"同种子重跑不一致 {detFail}/4");
                Assert(errors == 0, $"⑥ {m.label}：无异常对局（实际 {errors} 局）");
                Assert(unfinished == 0, $"⑥ {m.label}：全部打到终局（实际 {unfinished} 局未完）");
                Assert(dead == 0, $"⑥ {m.label}：终局双方手牌没有死标记卡（IsAlive 复位；实际 {dead} 张）");
                Assert(detFail == 0, $"⑥ {m.label}：同种子重跑逐值相同（零漂移；实际不一致 {detFail}/4）");
            }
            Assert(sumReturn > 0 && sumPanther > 0 && sumSkill > 0,
                $"⑥ 整批覆盖到绿循环（合计 牺牲 {sumSkill} / 归根 {sumReturn} / 阿格洛斯 {sumPanther} 次，均应 > 0）");
        }
    }
}
