using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using Newtonsoft.Json;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 教学式固定盘面场景回归（2026-11-04 建，2026-11-13 削弱版改版；2026-11-30 炸弹出组改版；
    /// 2026-12-04 先手 T1 不进攻；**2026-12-23 D2 撤销**）——红快攻策略的**行为级**验证（场景 8 个）：
    /// · 先手 T1 照常进攻（2026-12-23）：后手补偿改回 +5 永久护甲（ArmorCounter）→ T1 有攻击宣言、
    ///   预置火苗体力已扣（2026-12-25 体力规则：普攻耗 1 体力；旧「横置」改义）、伤害落在护甲上
    ///   （旧「10 层临时护甲打不穿→零攻击」口径作废）。火灵·攻在 T1 **付不起留手**：推导费 灰1红1=2，
    ///   而地牌上限曲线 T1 只放 1 块地（旧「预组地牌上限加成」随 2026-12-25 角色技能系统删除，
    ///   旧「火灵登场」断言作废）。
    /// · 血偿：只打生命 &gt;4 的敌方单位；没有就留手（手里没别的牌可出才考虑打脸）。
    /// · 拆波：对手有能拦截的守卫（体力足；2026-12-25 横置改耗体）或留费 ≥4，且我方 ≥2 只同攻（≥2）可攻击单位 →
    ///   出牌循环前先打一轮（先攻后铺）；混编（4攻+2攻）不拆。
    /// · 战后收尾（2026-11-30 新增，替旧「炸弹+血偿 combo」斩杀线）：生物攻击完成 →
    ///   有代价生物 + 对手有效生命 ≤5 + 手里有血偿 → 资源反问（差 1/2 红放产红新地——
    ///   红套=多余的血偿当地）→ 打最后 5 点。断言顺序：attack &lt; land &lt; play。
    /// 活体炸弹场景已随 2026-11-30 出组整删（引擎级连锁口径保留在 TideSim/ChainCastCheck.cs）。
    ///
    /// 盘面来自 Assets/TutorialData/红快攻策略场景.json——scenario 块与教学配置
    /// （Assets/Configs/TutorialConfig2.json）同构，直接反序列化成教学侧同一 TutorialScenario
    /// 数据类，经 TutorialScenarioSeeder 静默注入（教学直入口径：InitGame(deferStart) →
    /// 棋盘 → Seeder.Apply → StartGame），随后 SimpleAI(RedAggro) 以 TakeTurn 走完整回合。
    /// 断言只认外部证据：牌去了哪个区 / 生命读数 / 事件先后（CardPlayEvent vs AttackDeclarationEvent
    /// vs ElementPoolAddEvent），不读策略内部状态下结论。
    /// 2026-12-25 定稿版「常规交互锁相邻 1 格」：场景盘面无坐标，C# 侧把 P1 场上单位钉到 P2 角色格
    /// 相邻的 (6,4)/(5,5)（见 RunScenario 相邻夹具注释）——否则所有「攻击 P2 角色」场景零攻击宣言。
    /// 两张法术「只有先结算的那张付代价」的引擎级口径见 TideSim/ChainCastCheck.cs（--chain-cast）。
    /// 用法：dotnet run --project TideSim -- --tutorial-scenario
    /// </summary>
    internal static class TutorialScenarioCheck
    {
        private const string ScenarioFileName = "红快攻策略场景";
        private const int RngSeed = 20261104;

        private static int _fail;
        private static bool _earlyCombatProbe; // 回合开始时的 WantEarlyCombat 读数（TakeTurn 步骤 1.5 同款盘面）
        private static bool _wantCombatProbe;  // 回合开始时的 WantCombat 读数（2026-12-04 先手 T1 战斗闸）
        private static readonly List<TraceLine> _trace = new List<TraceLine>();
        private static int _seq;
        private static GameBoard.BoardState _board;

        private sealed class TraceLine
        {
            public string Kind;   // play / attack / land（地牌入池，2026-11-30 收尾轨迹）
            public int Seq;       // 全局先后序号
            public string Detail; // 卡名
        }

        // ===== JSON 装载 DTO：envelope 是本文件私有的，scenario 块 = 教学 TutorialScenario 同一数据类 =====

        private sealed class ScenarioEntry
        {
            public string id;
            public string name;
            public string note;
            public TutorialScenario scenario;
        }

        private sealed class ScenarioFile
        {
            public List<ScenarioEntry> scenarios;
        }

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            string path = CardDataPaths.TutorialFileIn(ScenarioFileName + ".json");
            if (!File.Exists(path))
            {
                Console.WriteLine($"✗ 场景文件不存在：{path}");
                return 1;
            }
            ScenarioFile file;
            try
            {
                file = JsonConvert.DeserializeObject<ScenarioFile>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Console.WriteLine($"✗ 场景文件解析失败：{e.Message}");
                return 1;
            }
            if (file?.scenarios == null || file.scenarios.Count == 0)
            {
                Console.WriteLine("✗ 场景文件没有可用条目（scenarios 为空）");
                return 1;
            }

            Console.WriteLine("【教学场景回归】红快攻（2026-11-30 炸弹出组改版 + 2026-12-23 先手 T1 照常进攻）：" +
                              "先手 T1 进攻 + 血偿准入 + 拆波 + 战后血偿收尾（固定盘面，注入走 TutorialScenarioSeeder）");
            foreach (var entry in file.scenarios)
                RunScenario(entry);

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "教学场景回归：通过" : $"教学场景回归：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // ======================================== 单场景 ========================================

        private static void RunScenario(ScenarioEntry entry)
        {
            Console.WriteLine();
            Console.WriteLine($"—— {entry.id}：{entry.name}");
            if (!string.IsNullOrEmpty(entry.note)) Console.WriteLine($"    盘面：{entry.note}");

            var deck1 = BuildDeck(TutorialScenario.DeckIdsOf(entry.scenario?.player), $"{entry.id}.player");
            var deck2 = BuildDeck(TutorialScenario.DeckIdsOf(entry.scenario?.ai), $"{entry.id}.ai");
            if (deck1 == null || deck2 == null || entry.scenario == null) return;

            var core = GameCore.Instance;
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: RngSeed, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            AttachBoard(core);
            AiStrategyRegistry.Bind(core.Player1, AiStrategy.RedAggro); // 受测方：红快攻
            AiStrategyRegistry.Bind(core.Player2, AiStrategy.General);  // 对手：通用策略
            ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;

            _trace.Clear();
            _seq = 0;
            Action<CardPlayEvent> onPlay = e =>
            {
                if (e?.Player == core.Player1 && !e.IsResponseCast)
                    _trace.Add(new TraceLine { Kind = "play", Seq = ++_seq, Detail = NameOf(e.PlayedCard) });
            };
            Action<AttackDeclarationEvent> onAttack = e =>
            {
                if (e?.AttackingPlayer == core.Player1)
                    _trace.Add(new TraceLine { Kind = "attack", Seq = ++_seq, Detail = NameOf(e.Attacker) });
            };
            Action<ElementPoolAddEvent> onLandAdd = e =>
            {
                if (e?.Player == core.Player1)
                    _trace.Add(new TraceLine { Kind = "land", Seq = ++_seq, Detail = NameOf(e.AddedCard) });
            };
            EventManager.Instance.Subscribe(onPlay);
            EventManager.Instance.Subscribe(onAttack);
            EventManager.Instance.Subscribe(onLandAdd);
            try
            {
                // 教学直入口径（BattleController.StartNewGame(scenario≠null) 同序）：
                // 静默注入 → StartGame（TurnEngine 已预置起跳回合 → 落到 startTurn/Main，跳过准备阶段自动化）
                TutorialScenarioSeeder.Apply(core, entry.scenario, _board);
                core.StartGame();
                _board.Resync(); // 首铺落位兜底（BattleController 同口）：未钉格单位按序填空，盘面读数确定

                var p1 = core.Player1;
                var p2 = core.Player2;
                // 相邻夹具（2026-12-25 定稿版「常规交互锁相邻 1 格，中线透明」）：场景盘面无坐标，first-free 把
                // P1 单位落在己方近中线行 (1,2)/(2,2)…，而 P2 角色格 (6,5) 的相邻单位格只有 (6,4)/(5,5)
                //（均在对座半场）——不钉格则全部「攻击 P2 角色」场景（③④⑤⑦⑧）零攻击宣言。这里把 P1 场上
                // 单位依次钉到这两格（BoardState 钉子可落任一侧单位格）；对手单位按粘滞/first-free 落 P2 行，
                // 仍在邻域内可被攻击/可拦截。只补几何前提，攻击决策与顺序仍由 RedAggro + 引擎裁决。
                // ② 除外：火灵·守是血偿牺牲位（下方力竭），不参与攻击，盘面保持原样。
                if (entry.id != "blood-hit-7hp")
                {
                    var faceCells = new[] { (6, 4), (5, 5) };
                    int slot = 0;
                    foreach (var c in core.ZoneManager.GetCards(p1, Zone.Battlefield) ?? new List<Card>())
                    {
                        if (c == null || slot >= faceCells.Length) continue;
                        _board.PinCard(c, faceCells[slot].Item1, faceCells[slot].Item2);
                        slot++;
                    }
                }
                // 收尾场景夹具（2026-11-30）：注入的地牌全未横置——横置前 2 块制造「3 地只剩 1 红」，
                // 主阶段血偿（净红 2）付不起才会留到战后收尾。StartGame 后、TakeTurn 前设置
                //（TakeTurn 不再触发回合开始解横置，SkipElementPool 为防御性 no-op）。
                if (entry.id == "post-combat-blood-finisher")
                {
                    var pooled = core.ElementPool.GetPool(p1).PooledCards;
                    for (int i = 0; i < pooled.Count && i < 2; i++) pooled[i].IsTapped = true;
                }
                // 先手 T1（2026-12-23 D2）：真实开局口径注入后手 +5 永久护甲
                //（BattleController/AiDuelRunner 同口；startTurn=1 的局才需要——起跳 ≥2 无开局补偿）
                if (entry.id == "opening-turn-attacks")
                    core.Player2.AddCounters(KeywordRules.ArmorCounter,
                        GameCore.SecondPlayerArmorBonus, core.Player2);
                // ② 夹具修正（攻守为生物固有：CardLoader 已忽略 attackAbility/guardAbility——火灵·守 也能宣攻）：
                // 配置文案「火灵·守 不可攻击、读数不被补刀污染」不再成立：0 攻守卫去撞 7/7 会把自己送进除外区，
                // 血偿的代价（消灭一个己方生物）随之失去唯一候选 → 血偿付不出。C# 侧把它体力预耗至力竭
                //（2026-12-25 体力系统取代横置：力竭=不能耗体行动）保住牺牲位。
                if (entry.id == "blood-hit-7hp")
                    foreach (var c in core.ZoneManager.GetCards(p1, Zone.Battlefield) ?? new List<Card>())
                        if (c is IHasName n && n.CardName == "火灵")
                            c.SpendStamina(c.GetMaxStamina(), "夹具：火灵·守 力竭防其宣攻");
                _earlyCombatProbe = AiStrategy.RedAggro.WantEarlyCombat(core, p1);
                _wantCombatProbe = AiStrategy.RedAggro.WantCombat(core, p1);
                new SimpleAI(AiStrategy.RedAggro).TakeTurn(new BattleController()); // P1 走一个完整回合

                switch (entry.id)
                {
                    case "blood-hold-1hp":
                        // 2026-11-04 修订：手里还有别的牌时留着；别的牌打完后就是「无牌可出」→ 打脸，不打 1/1。
                        // 小怪可能被火苗的攻击换掉（正常解场），所以只认「血偿的 5 伤落在脸上」这一条硬证据
                        // 2026-11-13 代价改版：血偿代价=消灭一个己方生物——先下场的火苗是唯一候选，
                        // 被代价消灭（原「火苗已下场」断言随之改为打出轨迹+落点证据）。
                        // 2026-12-25 定稿版：墓地移除——结算完毕的法术/被消灭单位一律进 **Zone.Exile**（除外区）。
                        Assert(p2.Life == 25, "① 血偿 5 伤落在脸（30→25），没有浪费在 1/1 上");
                        Assert(In(core, p1, Zone.Exile, "血偿") != null, "① 血偿没浪费在小怪上（进了除外区=打脸）");
                        Assert(p2.Life == 25, $"① 5 伤打脸（30→25，实际 {p2.Life}）");
                        Assert(_trace.Any(t => t.Kind == "play" && t.Detail == "火苗"), "① 出牌循环照常运转（火苗已打出）");
                        Assert(In(core, p1, Zone.Graveyard, "火苗") != null && In(core, p1, Zone.Exile, "火苗") == null,
                            "① 火苗作为血偿代价被消灭（唯一候选；2026-12-26 D7：普通死亡入阵亡档案、不进除外区）");
                        break;

                    case "blood-hit-7hp":
                        Assert(In(core, p1, Zone.Exile, "血偿") != null, "② 血偿对 7 血目标：出手（已进除外区）");
                        Assert(Life(Unit(core, p2, "教学生物·8")) == 2, "② 5 伤砸在 7 血单位身上（7→2）");
                        break;

                    case "post-combat-blood-finisher":
                        // 2026-11-30 战后收尾（替旧炸弹+血偿 combo 斩杀线）：P2 4 命、P1 3 地横 2（剩 1 红）、
                        // 手[血偿×2]、场[火苗]。主阶段血偿付不起（差 1 红）；火苗攻击 4→2；
                        // 战后收尾：第二张血偿入池当第 4 地（锁红）→ 血偿打脸 5 点，P2 ≤0。
                        Assert(p2.Life <= 0, $"⑦ 战后收尾完成斩杀（P2 生命 {p2.Life}）");
                        Assert(In(core, p1, Zone.Exile, "血偿") != null, "⑦ 收尾血偿已结算（进除外区）");
                        Assert(core.ElementPool.GetPool(p1).PooledCards.Count == 4, "⑦ 元素池 4 张（多余血偿已当第 4 地）");
                        Assert(Unit(core, p1, "火苗") == null && In(core, p1, Zone.Graveyard, "火苗") != null
                               && In(core, p1, Zone.Exile, "火苗") == null,
                            "⑦ 火苗作为血偿代价被消灭（不在场、入阵亡档案、不进除外区）");
                        {
                            int seqAttack = FirstSeq("attack");
                            int seqLand = _trace.Where(t => t.Kind == "land" && t.Detail == "血偿").Select(t => t.Seq).FirstOrDefault();
                            int seqBlood = _trace.Where(t => t.Kind == "play" && t.Detail == "血偿").Select(t => t.Seq).FirstOrDefault();
                            Assert(seqAttack > 0 && seqBlood > 0 && seqAttack < seqBlood, "⑦ 顺序：攻击完成后才打出收尾血偿");
                            Assert(seqLand > 0 && seqAttack < seqLand && seqLand < seqBlood, "⑦ 顺序：attack < 地牌入池（血偿当第 4 地）< 血偿打出");
                        }
                        break;

                    case "wave-split-same-atk":
                        Assert(_earlyCombatProbe, "③ 策略闸：同攻 2/2×2 + 对手留 4 费 → WantEarlyCombat=true");
                        Assert(FirstSeq("attack") > 0 && FirstSeq("play") > 0, "③ 本回合攻击与出牌都发生过");
                        Assert(FirstSeq("attack") < FirstSeq("play"), "③ 拆波序：首个攻击宣言早于首次出牌（先攻后铺）");
                        Assert(CountBefore("attack", FirstSeq("play")) >= 2, "③ 第一波两只 2/2 都在铺场前完成攻击宣言");
                        break;

                    case "wave-mixed-no-split":
                        Assert(!_earlyCombatProbe, "④ 策略闸：混编 4攻+2攻 → WantEarlyCombat=false（不拆）");
                        Assert(FirstSeq("attack") > 0 && FirstSeq("play") > 0, "④ 本回合攻击与出牌都发生过");
                        Assert(FirstSeq("play") < FirstSeq("attack"), "④ 常规序：首次出牌早于首个攻击宣言（先铺后攻）");
                        break;

                    case "blood-face-no-cards":
                        Assert(In(core, p1, Zone.Hand, "血偿") == null, "⑥ 血偿：无牌可出 → 主阶段打出（不在手）");
                        Assert(p2.Life == 25, $"⑥ 5 伤打脸（30→25，实际 {p2.Life}）");
                        Assert(Life(Unit(core, p2, "【教学生物·3】")) == 1, "⑥ 小怪没吃伤害（仍 1 血）");
                        break;

                    case "wave-split-guard":
                        Assert(_earlyCombatProbe, "⑤ 策略闸（守卫臂）：对手有能拦截的守卫（CanSpendStamina 守卫价；2026-12-25 横置改耗体） → WantEarlyCombat=true");
                        Assert(FirstSeq("attack") > 0 && FirstSeq("play") > 0, "⑤ 本回合攻击与出牌都发生过");
                        Assert(FirstSeq("attack") < FirstSeq("play"), "⑤ 拆波序：首个攻击宣言早于首次出牌（先攻后铺）");
                        break;

                    case "opening-turn-attacks":
                        // 2026-12-23 D2：先手 T1 照常进攻——只认行为证据（攻击事件/体力/铺场/护甲掉层）
                        Assert(_wantCombatProbe, "⑧ 策略闸：先手首回合 → WantCombat=true（T1 进入战斗）");
                        Assert(FirstSeq("attack") > 0, "⑧ 本回合有攻击宣言");
                        {
                            var seeds = (core.ZoneManager.GetCards(p1, Zone.Battlefield) ?? new List<Card>())
                                .Where(c => c is IHasName n && n.CardName == "火苗").ToList();
                            // 2026-12-25 体力系统：普攻耗 1 点体力（警戒 0）——「已横置=宣言过攻击」改读「体力低于上限」
                            Assert(seeds.Count == 3 && seeds.Count(c => c.GetStamina() < c.GetMaxStamina()) >= 2,
                                $"⑧ 场上 3 只火苗（预置 2 + T1 召唤 1）且预置两只体力已扣（宣言过攻击；" +
                                $"实际 {seeds.Count} 只，扣体力 {seeds.Count(c => c.GetStamina() < c.GetMaxStamina())} 只）");
                        }
                        Assert(_trace.Any(t => t.Kind == "play" && t.Detail == "火苗"), "⑧ 铺场照常：0 费火苗已登场");
                        // 2026-12-25 定稿版：火灵推导费 灰1红1（合计 2），T1 地牌上限曲线只放 1 块地=1 元素付不起
                        //——旧「预组地牌上限加成」随角色技能系统删除，旧「火灵登场」断言作废；改断言留手 + 地牌恰 1 块
                        Assert(core.ElementPool.GetPool(p1).PooledCards.Count == 1,
                            $"⑧ T1 地牌上限 1（曲线；实际 {core.ElementPool.GetPool(p1).PooledCards.Count} 块）——1 元素付不起火灵（灰1红1）");
                        Assert(In(core, p1, Zone.Hand, "火灵") != null,
                            "⑧ 铺场照常：1 费火灵（C_57BA44EC）T1 付不起留手（推导费 灰1红1 > 1 地）");
                        Assert(core.Player2.GetCounterCount(KeywordRules.ArmorCounter) < GameCore.SecondPlayerArmorBonus,
                            $"⑧ T1 伤害落在后手护甲上（护甲 {GameCore.SecondPlayerArmorBonus}→{core.Player2.GetCounterCount(KeywordRules.ArmorCounter)}）");
                        break;

                    default:
                        Assert(false, $"未知场景 id：{entry.id}（C# 断言表没有对应分支）");
                        break;
                }

                Console.WriteLine("    轨迹：" + string.Join(" → ", _trace.Select(t => $"{t.Kind}:{t.Detail}")));
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onPlay);
                EventManager.Instance.Unsubscribe(onAttack);
                EventManager.Instance.Unsubscribe(onLandAdd);
                AiStrategyRegistry.Clear();
                ResponseWindowService.AiResponder = null;
                TargetSelectionService.AiOrder = null;
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = null;
                DetachBoard();
            }
        }

        // ======================================== 断言辅助 ========================================

        private static int FirstSeq(string kind)
        {
            var first = _trace.FirstOrDefault(t => t.Kind == kind);
            return first?.Seq ?? 0;
        }

        private static int CountBefore(string kind, int seq)
            => _trace.Count(t => t.Kind == kind && t.Seq < seq);

        private static Card In(GameCore core, Player p, Zone zone, string name)
            => (core.ZoneManager.GetCards(p, zone) ?? new List<Card>())
                .FirstOrDefault(c => c is IHasName n && n.CardName == name);

        private static Card Unit(GameCore core, Player p, string name)
            => In(core, p, Zone.Battlefield, name);

        private static int Life(Card c) => c?.GetLife() ?? -1;

        private static string NameOf(Entity e)
        {
            if (e is CardWrapper w) return w.GetData()?.CardName ?? "?";
            if (e is Player p) return p.Name;
            return e?.GetType().Name ?? "null";
        }

        // ======================================== 装载/棋盘（与 AiDuelRunner 同口径） ========================================

        /// <summary>scenario 一侧的全卡并集 → CardData 卡组（缺 id 即失败——固定盘面必须完整）。</summary>
        private static List<CardData> BuildDeck(List<string> ids, string label)
        {
            var deck = new List<CardData>();
            foreach (var id in ids ?? new List<string>())
            {
                var d = CardCatalog.GetById(id);
                if (d == null)
                {
                    Console.WriteLine($"    ✗ 夹具：卡 id 不在卡池：{id}（{label}）——场景作废");
                    _fail++;
                    return null;
                }
                deck.Add(d);
            }
            if (deck.Count == 0)
            {
                Console.WriteLine($"    ✗ 夹具：{label} 卡组为空——场景作废");
                _fail++;
                return null;
            }
            return deck;
        }

        private static void AttachBoard(GameCore core)
        {
            DetachBoard();
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors;
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole;
            BranchEngines.UnityAdjacentCountOf = _board.AdjacentOccupantCount;
            GameBoard.LinkAuraSystem.Attach(_board);
        }

        private static void DetachBoard()
        {
            _board?.Dispose();
            _board = null;
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
            BranchEngines.UnityAdjacentCountOf = null;
            GameBoard.LinkAuraSystem.Detach();
        }
    }
}
