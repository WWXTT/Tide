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
    /// 教学式固定盘面场景回归（2026-11-04；2026-11-06 判据七改版；2026-11-14 条件开放为 ≥）——蓝方碑族**元素充盈**引擎的行为级验证：
    /// · 判据（已定稿口径，本文件只验证不改）：连锁结算完成后（连锁终点补发 CardCastSettledEvent）
    ///   **只评估施放者本人、且仅当施放物是法术**（2026-11-18 第三版定稿——结界/生物施放不触发；
    ///   同日早先「仅对手回合」第二版与 2026-11-06「双方各自评估」第一版均已退役）——我方剩余元素（未横置地+钱包）−对方剩余元素，
    ///   封顶 6，**达到或超过** x（Then 锚价推导，两碑 x=2）即触发；每次施放每卡至多结算一次
    ///   （2026-11-13 起无每回合上限；2026-11-14 起每次触发扣固定表值耐久——2026-11-20 起
    ///   ValueSystemConfig GameRules.AutoEffectDurabilityCost，默认 1，结界宿主）。
    /// · 盘面来自 Assets/TutorialData/蓝充盈场景.json（scenario 块=教学 TutorialScenario 同构，
    ///   TutorialScenarioSeeder 静默注入）。场景①-⑤=红（P2）施放驱动；场景⑥=**己方释放法术后正例**
    ///   （蓝自己施放法术 → 评估恰 1 次；旧「己方回合负例」属第二版口径，断言已随第三版翻新）。
    /// · 断言只认外部证据：KeywordAppliedEvent(元素充盈) 播报明细（含触发口/判据归属）、以碑为源的
    ///   AtomicDamageEvent、TempCounter 挂层/手牌读数、区域终态；不读引擎内部状态下结论。
    /// · 2026-11-30 v4 增补 ⑦⑧⑨=寒冬硬门槛盘面（不跑 SimpleAI——GameActions.PlayCard+DrainStack
    ///   直调显式施放，旧策略会扣住寒冬/开蛰伏横空全部地破坏盘面）：
    ///   ⑦=5费付3剩2+冻5地→差2触发（付费后评估正证）；⑧=4费付3剩1→零触发（策略侧 5 费硬门槛的
    ///   引擎负证）；⑨=寒冬后连打潮起，场上召唤体潮痕碑同回合参评→连锁反应（播报 3 条）。
    /// 用法：dotnet run --project TideSim -- --tutorial-scenario（红快攻 7 场景 + 蓝充盈 9 场景一起跑；红场景数 2026-11-30 炸弹出组改版 9→7）
    /// </summary>
    internal static class BlueFullnessScenarioCheck
    {
        private const string ScenarioFileName = "蓝充盈场景";
        private const int RngSeed = 20261104;

        private static int _fail;
        private static GameBoard.BoardState _board;

        // —— 事件序外部证据（每场景重置）——
        private static readonly List<string> _fullness = new List<string>();          // 元素充盈播报明细（触发口归属看前缀）
        private static readonly List<(string Target, int Dmg)> _monumentDamage =      // 以受测碑为源的原子伤害
            new List<(string, int)>();
        private static readonly List<string> _tempCopies = new List<string>();        // 临时指示物(遗忘)挂层（深潭碑已改召唤，仅保留历史观测）
        private static readonly List<(string Target, string Source)> _freezes =       // 冻结事件（目标,源）——⑦⑧⑨ 寒冬盘面（红池地逐块 1 条）
            new List<(string, string)>();
        private static int _redPlays;                                                  // 红（P2）本回合出牌数
        private static int _bluePlays;                                                 // 蓝（P1）本回合出牌数（场景⑥己方自触发）
        private static int _redAttacks;                                                // 红（P2）本回合攻击宣言数
        private static Card _monument;                                                 // 本场景受测碑（伤害事件 Source 比对）

        // —— 诊断通道（定位奖励目标解析行为；结论落定后保留无害）——
        private static readonly List<string> _allDamage = new List<string>();          // 全部原子伤害（任意源）
        private static readonly List<string> _handEnters = new List<string>();         // 入手事件（回响复制/抽牌）

        /// <summary>探针策略（=General 行为，仅把每次无头目标选择的候选池打到控制台——
        /// 断言不读它，只作外部证据留档）。</summary>
        private sealed class ProbeStrategy : AiStrategy
        {
            public override string Key => "probe";
            public override string DisplayName => "探针(General同款)";

            public override List<Entity> OrderTargetCandidates(GameCore core, Player me, TargetSelectionRequest req)
            {
                var list = base.OrderTargetCandidates(core, me, req);
                Console.WriteLine($"    [选择] chooser={req?.Chooser?.Name} atom={req?.PromptAtom} " +
                                  $"min={req?.MinCount}/{req?.MaxCount} 候选=[{string.Join(",", (req?.Candidates ?? new List<Entity>()).Select(NameOf))}]");
                return list;
            }
        }

        // ===== JSON 装载 DTO：envelope 本文件私有，scenario 块 = 教学 TutorialScenario 同一数据类 =====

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

            Console.WriteLine("【教学场景回归】蓝·元素充盈：潮痕碑/深潭碑 触发·高差仍触发·同回合多次触发（固定盘面，注入走 TutorialScenarioSeeder）");
            Console.WriteLine("红池推导费探针（GetRuntimeCost——出牌是否横置地牌的依据）：");
            foreach (var id in new[] { "C_138CE290", "C_E105FABA", "C_03E4B181", "C_57BA44EC" })
            {
                var d = CardCatalog.GetById(id);
                Console.WriteLine($"  {d?.CardName}（{id}）← {CardCostService.GetRuntimeCost(d)}");
            }
            foreach (var entry in file.scenarios)
                RunScenario(entry);

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "蓝充盈场景回归：通过" : $"蓝充盈场景回归：失败 {_fail} 项");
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
            AiStrategyRegistry.Bind(core.Player1, AiStrategy.General); // 蓝：场景①-⑤挂机（红回合），场景⑥自己走回合（双方触发面）
            AiStrategyRegistry.Bind(core.Player2, AiStrategy.General); // 红=①-⑤受测回合的行动方（出牌/横置/攻击）
            ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;

            var p1 = core.Player1;
            var p2 = core.Player2;

            _fullness.Clear();
            _monumentDamage.Clear();
            _tempCopies.Clear();
            _freezes.Clear();
            _redPlays = 0;
            _bluePlays = 0;
            _redAttacks = 0;
            _monument = null;

            Action<CardCore.KeywordAppliedEvent> onKeyword = e =>
            {
                if (e?.Keyword == "元素充盈") _fullness.Add(e.Detail ?? "");
            };
            Action<AtomicDamageEvent> onDamage = e =>
            {
                if (_monument != null && e?.Source is Card src && ReferenceEquals(src, _monument))
                    _monumentDamage.Add((NameOf(e.Target), e.Damage));
            };
            Action<CardPlayEvent> onPlay = e =>
            {
                if (e?.Player == p2 && !e.IsResponseCast) _redPlays++;
                if (e?.Player == p1 && !e.IsResponseCast) _bluePlays++;
            };
            Action<AttackDeclarationEvent> onAttack = e =>
            {
                if (e?.AttackingPlayer == p2) _redAttacks++;
            };
            Action<CounterChangedEvent> onCounter = e =>
            {
                if (e?.CounterType == CounterRules.TempCounter && e.Amount > 0)
                    _tempCopies.Add(NameOf(e.Target));
            };
            Action<AtomicDamageEvent> onAnyDamage = e =>
            {
                if (e != null) _allDamage.Add($"{NameOf(e.Source)}→{NameOf(e.Target)} −{e.Damage}");
            };
            Action<CardEnterHandEvent> onHandEnter = e =>
            {
                if (e != null) _handEnters.Add($"{e.Player?.Name}:{NameOf(e.Card)}{(e.IsDraw ? "(抽)" : "")}");
            };
            Action<FreezeEvent> onFreeze = e =>
            {
                if (e != null) _freezes.Add((NameOf(e.Target), NameOf(e.Source)));
            };
            EventManager.Instance.Subscribe(onKeyword);
            EventManager.Instance.Subscribe(onDamage);
            EventManager.Instance.Subscribe(onPlay);
            EventManager.Instance.Subscribe(onAttack);
            EventManager.Instance.Subscribe(onCounter);
            EventManager.Instance.Subscribe(onAnyDamage);
            EventManager.Instance.Subscribe(onHandEnter);
            EventManager.Instance.Subscribe(onFreeze);
            try
            {
                // 教学直入口径（与红快攻场景回归同序）：Seeder.Apply → StartGame → SimpleAI 走完整回合。
                // 先手按 scenario.firstPlayer 注入（StartGame 无参恒 P1——P2 起跳回合必须显式传 P2，
                // 否则 SimpleAI.TakeTurn 的回合归属守卫会静默空转）
                TutorialScenarioSeeder.Apply(core, entry.scenario, _board);
                core.StartGame(entry.scenario.FirstIsPlayer1 ? null : core.Player2);

                // 相邻夹具（2026-12-25 定稿版「常规交互锁相邻 1 格，两侧直接相接」）：④ 红 7/7 要打蓝角色——
                // 蓝角色格 (0,1) 的相邻单位格只有 (1,2)/(1,1)（蓝方半场），红单位 first-free 落己方 (6,4)
                // 够不着 → 零攻击宣言。钉到 (1,2) 只补几何前提，攻击决策与结算仍由 General 策略 + 引擎裁决
                //（蓝碑被挤到下一空格，仍是场上建筑）。
                if (entry.id == "no-trigger-no-play")
                {
                    _board.Resync();
                    var redUnit = Unit(core, p2, "教学生物·8");
                    if (redUnit != null) _board.PinCard(redUnit, 1, 2);
                }

                // 盘面读数（外部证据：门槛推导值 + 双方剩余元素差——与引擎判定同式）
                _monument = In(core, p1, Zone.Battlefield, MonumentNameOf(entry.id));
                int x = BranchEngines.MaxManaSurplusThreshold(p1);
                int blueRem = core.ElementPool.GetRemainingElementTotal(p1);
                int redRem = core.ElementPool.GetRemainingElementTotal(p2);
                Console.WriteLine($"    读数：受测碑={NameOf(_monument)}，门槛x={x}（Then锚价推导），"
                                  + $"蓝剩余={blueRem} 红剩余={redRem}，差={Math.Min(blueRem - redRem, 6)}（封顶6）");
                Assert(x == 2, $"门槛x=2（实际{x}）——判据七板面按x=2设计（潮痕碑2伤／深潭碑召唤4耐久潮痕碑），锚价漂移须重调板面");
                foreach (var c in core.ZoneManager.GetCards(p2, Zone.Hand) ?? new List<Card>())
                {
                    var d = (c as CardWrapper)?.GetData();
                    Console.WriteLine($"    红手牌：{NameOf(c)} 推导费={CardCostService.GetRuntimeCost(d)?.Total.ToString() ?? "?"}");
                }
                if (_monument != null)
                    foreach (var def in GameActions.GetCardEffectDefinitions(_monument) ?? new List<EffectDefinition>())
                        foreach (var a in def?.Effects ?? new List<AtomicEffectInstance>())
                            if (a?.Branch != null)
                                Console.WriteLine($"    [碑载荷] def={def.Id} 主干={a.Type} engine={a.Branch.EngineKind} " +
                                                  $"then原子数={a.Branch.Then?.Count ?? 0}（门槛x随then合计推导——载荷重复计数会直接抬高x并双发奖励）");

                _allDamage.Clear();
                _handEnters.Clear();
                if (IsWinterScenario(entry.id))
                    RunWinterCasts(core, p1, entry.id); // ⑦⑧⑨：PlayCard 直调显式施放（不跑 SimpleAI——旧策略会扣住寒冬/开蛰伏破坏盘面）
                else
                    new SimpleAI(new ProbeStrategy()).TakeTurn(new BattleController()); // P2（红）走一个完整回合

                switch (entry.id)
                {
                    case "tide-trigger-on-play":
                        Assert(_bluePlays >= 1, "① 蓝确实释放法术（潮起 0 费走钱包，全程不横置地）");
                        Assert(_fullness.Count == 1, $"① 充盈触发恰 1 次（实际 {_fullness.Count}）");
                        Assert(_fullness.Count == 1 && _fullness[0].Contains("效果结算后") && _fullness[0].Contains("≥ 2"),
                            $"① 触发口=效果结算后·判据 ≥x（明细：{_fullness.FirstOrDefault() ?? "无"}）");
                        Assert(_monumentDamage.Count == 1 && _monumentDamage[0].Dmg == 2
                            && _monumentDamage[0].Target == "教学·灰源",
                            $"① 潮痕碑奖励=2 伤落在教学·灰源（实际 {DescribeDamage()}）");
                        Assert(In(core, p2, Zone.Graveyard, "教学·灰源") != null
                              || !(Unit(core, p2, "教学·灰源")?.IsAlive ?? false),
                            "① 教学·灰源 1/1 吃 2 伤阵亡（进阵亡档案/不再存活；D7 普通死亡不进除外区）");
                        break;

                    case "deep-echo-on-play":
                        Assert(_bluePlays >= 1, "② 蓝确实释放法术（潮起 0 费）");
                        Assert(_fullness.Count == 1, $"② 充盈触发恰 1 次（实际 {_fullness.Count}）");
                        // 2026-11-18 深潭碑改版：Then=召唤1个潮痕碑（4耐久衍生物），不再回响复制。
                        var token = In(core, p1, Zone.Battlefield, "潮痕碑");
                        Assert(token != null,
                            "② 深潭碑触发后召唤 1 个潮痕碑到蓝方战场（实际无）");
                        Assert(token != null && token.GetCounterCount(CounterRules.DurabilityCounter) == 4,
                            $"② 潮痕碑衍生物=4 耐久（实际 {(token == null ? "无" : token.GetCounterCount(CounterRules.DurabilityCounter).ToString())}）");
                        Assert(_monumentDamage.Count == 0,
                            $"② 深潭碑=召唤，不产生碑伤（实际 {DescribeDamage()}）");
                        Assert(_tempCopies.Count == 1 && token != null
                               && token.GetCounterCount(CounterRules.TempCounter) == 1,
                            $"② 召唤体自带 1 层遗忘（不是手牌复制；实际挂层 {_tempCopies.Count}）");
                        break;

                    case "no-trigger-high-diff":
                        Assert(_bluePlays >= 1, "③ 蓝确实释放法术（差超过门槛≠没施放）");
                        Assert(_fullness.Count == 1, $"③ 差 6 ≥ 门槛 2：≥ 判据仍触发一次（实际 {_fullness.Count}）");
                        Assert(_fullness.Count == 1 && _fullness[0].Contains("≥ 2"),
                            $"③ 播报明细=≥x（实际：{_fullness.FirstOrDefault() ?? "无"}）");
                        Assert(_monumentDamage.Count == 1 && _monumentDamage[0].Dmg == 2
                            && _monumentDamage[0].Target == "教学·灰源",
                            $"③ 差超过门槛仍发 2 伤（实际 {DescribeDamage()}）");
                        Assert(In(core, p2, Zone.Graveyard, "教学·灰源") != null
                              || !(Unit(core, p2, "教学·灰源")?.IsAlive ?? false),
                            "③ 教学·灰源 1/1 吃 2 伤阵亡（≥ 判据不再要求恰好相等；D7 入阵亡档案）");
                        Assert(_tempCopies.Count == 0, "③ 无临时复制入手（潮痕碑=伤害奖励）");
                        break;

                    case "no-trigger-no-play":
                        Assert(_redPlays == 0, $"④ 红本回合未出牌（空手；实际出牌 {_redPlays}）");
                        Assert(_redAttacks >= 1, $"④ 红只做了场上动作（攻击宣言 {_redAttacks} 次）");
                        Assert(p1.Life < 30, $"④ 攻击真实结算（蓝脸被打开：{p1.Life} < 30）");
                        Assert(_fullness.Count == 0, $"④ 零充盈播报——差恰=2 也不评估：非施放动作无评估口（实际 {_fullness.Count}）");
                        Assert(_monumentDamage.Count == 0, $"④ 零碑伤（实际 {DescribeDamage()}）");
                        Assert(Life(Unit(core, p2, "教学生物·8")) == 7, "④ 教学生物·8 无伤存活（蓝无单位无反伤）");
                        break;

                    case "once-per-turn":
                        Assert(_bluePlays >= 2, $"⑤ 蓝同回合至少连放两张法术（实际 {_bluePlays}，潮起抽牌可能带出额外可打牌）");
                        Assert(_fullness.Count == 2,
                            $"⑤ ≥ 判据+无每回合上限：首张差2、次张差3 都触发（实际 {_fullness.Count}）");
                        Assert(_monumentDamage.Count == 2 && _monumentDamage.All(d => d.Dmg == 2),
                            $"⑤ 碑 2 伤发生两次（实际 {DescribeDamage()}）");
                        int grave = CountIn(core, p2, Zone.Graveyard, "教学·灰源"); // 2026-12-26 D7：普通死亡→阵亡档案
                        int field = CountAlive(core, p2, "教学·灰源");
                        Assert(grave == 2, $"⑤ 两只教学·灰源 都被充盈 2 伤打死进阵亡档案（实际档案 {grave}）");
                        Assert(field == 0, $"⑤ 场上无教学·灰源 存活（实际场 {field}）");
                        break;

                    case "own-turn-self-trigger":
                        Assert(_bluePlays >= 1, $"⑥ 蓝确实自己释放法术（实际 {_bluePlays}）——己方回合受测动作");
                        Assert(_redPlays == 0, $"⑥ 红全程未施放（实际 {_redPlays}）");
                        Assert(_fullness.Count == 1,
                            $"⑥ 己方释放法术后评估：充盈触发恰 1 次（实际 {_fullness.Count}）");
                        Assert(_monumentDamage.Count == 1 && _monumentDamage[0].Dmg == 2
                            && _monumentDamage[0].Target == "教学·灰源",
                            $"⑥ 潮痕碑 2 伤落在教学·灰源（实际 {DescribeDamage()}）");
                        Assert(In(core, p2, Zone.Graveyard, "教学·灰源") != null,
                            "⑥ 教学·灰源 1/1 吃 2 伤阵亡进阵亡档案（D7 不进除外区）");
                        Assert(p2.Life == 30, $"⑥ 红终态 30（碑伤打的是教学·灰源，不是红脸）——实际 {p2.Life}");
                        break;

                    case "winter-trigger-after-freeze":
                        Assert(_freezes.Count == 5,
                            $"⑦ 冻结事件 5 条（红 5 块地逐块冻结；实际 {_freezes.Count}）");
                        Assert(AllPoolLandsFrozen(core, p2), "⑦ 红 5 块池地全部 IsTapped 且 FreezeLayers≥1");
                        Assert(core.ElementPool.GetRemainingElementTotal(p1) == 2,
                            $"⑦ 蓝剩余 2（5 地付寒冬净费 3；实际 {core.ElementPool.GetRemainingElementTotal(p1)}）");
                        Assert(core.ElementPool.GetRemainingElementTotal(p2) == 0,
                            $"⑦ 红剩余 0（冻地后只剩钱包=空；实际 {core.ElementPool.GetRemainingElementTotal(p2)}）");
                        Assert(_fullness.Count == 1 && _fullness[0].Contains("效果结算后")
                               && _fullness[0].Contains("己 2−对 0") && _fullness[0].Contains("≥ 2"),
                            $"⑦ 充盈恰 1 条且明细=效果结算后·己 2−对 0·≥2（实际：{_fullness.FirstOrDefault() ?? "无"}）");
                        var token7 = In(core, p1, Zone.Battlefield, "潮痕碑");
                        Assert(token7 != null && token7.GetCounterCount(CounterRules.DurabilityCounter) == 4
                               && token7.GetCounterCount(CounterRules.TempCounter) == 1,
                            "⑦ 深潭碑触发召唤 1 个潮痕碑（4 耐久+1 层遗忘；实际无或不符）");
                        Assert(_monument != null && _monument.GetCounterCount(CounterRules.DurabilityCounter) == 3,
                            $"⑦ 深潭碑耐久 4→3（实际 {_monument?.GetCounterCount(CounterRules.DurabilityCounter).ToString() ?? "无碑"}）");
                        Assert(p2.Life == 30,
                            $"⑦ 红生命 30（深潭碑=召唤不产碑伤；实际 {p2.Life}）");
                        Assert(CountIn(core, p1, Zone.Exile, "寒冬") == 1
                               && (core.ZoneManager.GetCards(p1, Zone.Hand) ?? new List<Card>()).Count == 0,
                            "⑦ 寒冬进除外区、蓝手牌 0（弃牌代价吃掉【教学生物·3】——剔除施放中本卡的口径）");
                        break;

                    case "winter-four-mana-no-trigger":
                        Assert(_freezes.Count == 5, $"⑧ 红 5 地全冻（冻结事件 {_freezes.Count} 条）");
                        Assert(AllPoolLandsFrozen(core, p2), "⑧ 红 5 块池地全部 IsTapped 且 FreezeLayers≥1");
                        Assert(core.ElementPool.GetRemainingElementTotal(p1) == 1,
                            $"⑧ 蓝剩余 1（4 地付 3；实际 {core.ElementPool.GetRemainingElementTotal(p1)}）");
                        Assert(core.ElementPool.GetRemainingElementTotal(p2) == 0, "⑧ 红剩余 0（冻地后只剩钱包=空）");
                        Assert(_fullness.Count == 0,
                            $"⑧ 差 1 <2：零充盈播报——4 费即使打了也不触发（实际 {_fullness.Count}）");
                        Assert(In(core, p1, Zone.Battlefield, "潮痕碑") == null, "⑧ 无潮痕碑");
                        Assert(_monument != null && _monument.GetCounterCount(CounterRules.DurabilityCounter) == 4,
                            $"⑧ 深潭碑耐久仍 4（零触发；实际 {_monument?.GetCounterCount(CounterRules.DurabilityCounter).ToString() ?? "无碑"}）");
                        break;

                    case "winter-then-tide-continues":
                        Assert(_fullness.Count == 3,
                            $"⑨ 播报 3 条=寒冬(深潭碑)+潮起(深潭碑+场上潮痕碑#1 参评)（实际 {_fullness.Count}）");
                        Assert(_fullness.All(d => d.Contains("己 2−对 0") && d.Contains("≥ 2")),
                            $"⑨ 三条明细差均为 2−0≥2（首条：{_fullness.FirstOrDefault() ?? "无"}）");
                        Assert(CountAlive(core, p1, "潮痕碑") == 2,
                            $"⑨ 潮痕碑 2 个（寒冬召#1+潮起召#2；实际 {CountAlive(core, p1, "潮痕碑")}）");
                        Assert(_monument != null && _monument.GetCounterCount(CounterRules.DurabilityCounter) == 2,
                            $"⑨ 深潭碑耐久 4→2（两次触发；实际 {_monument?.GetCounterCount(CounterRules.DurabilityCounter).ToString() ?? "无碑"}）");
                        var fired = (core.ZoneManager.GetCards(p1, Zone.Battlefield) ?? new List<Card>())
                            .Where(c => c != null && c is IHasName n && n.CardName == "潮痕碑")
                            .Select(c => c.GetCounterCount(CounterRules.DurabilityCounter)).OrderBy(v => v).ToList();
                        Assert(fired.Count == 2 && fired[0] == 3 && fired[1] == 4,
                            $"⑨ 潮痕碑耐久 [3,4]——#1 开火扣 1、#2 满耐久（实际 [{string.Join(",", fired)}]）");
                        Assert(core.ElementPool.GetRemainingElementTotal(p1) == 2,
                            $"⑨ 蓝剩余仍 2（寒冬付 3 后潮起 0 费；实际 {core.ElementPool.GetRemainingElementTotal(p1)}）");
                        Assert(p2.Life == 28,
                            $"⑨ 红 30→28（潮痕碑#1 的 2 伤落红脸——红空场；实际 {p2.Life}）");
                        Assert(_monumentDamage.Count == 0,
                            $"⑨ 受测碑=深潭碑，零碑伤（实际 {DescribeDamage()}）");
                        break;

                    default:
                        Assert(false, $"未知场景 id：{entry.id}（C# 断言表没有对应分支）");
                        break;
                }

                Console.WriteLine($"    轨迹：红出牌 {_redPlays} 次 / 攻击宣言 {_redAttacks} 次 / "
                                  + $"充盈播报 {_fullness.Count} 条 / 碑伤 {_monumentDamage.Count} 次 / 临时复制 {_tempCopies.Count} 张 / "
                                  + $"终态生命 蓝={p1.Life} 红={p2.Life}");
                foreach (var d in _fullness) Console.WriteLine($"    [充盈] {d}");
                foreach (var d in _allDamage) Console.WriteLine($"    [伤害] {d}");
                foreach (var h in _handEnters) Console.WriteLine($"    [入手] {h}");
            }
            finally
            {
                EventManager.Instance.Unsubscribe(onKeyword);
                EventManager.Instance.Unsubscribe(onDamage);
                EventManager.Instance.Unsubscribe(onPlay);
                EventManager.Instance.Unsubscribe(onAttack);
                EventManager.Instance.Unsubscribe(onCounter);
                EventManager.Instance.Unsubscribe(onAnyDamage);
                EventManager.Instance.Unsubscribe(onHandEnter);
                EventManager.Instance.Unsubscribe(onFreeze);
                AiStrategyRegistry.Clear();
                ResponseWindowService.AiResponder = null;
                TargetSelectionService.AiOrder = null;
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = null;
                DetachBoard();
            }
        }

        // ======================================== 断言辅助 ========================================

        /// <summary>场景受测碑名（①③④⑤⑥=潮痕碑；②⑦⑧⑨=深潭碑——⑦⑧⑨ 寒冬盘面的奖励走深潭碑召唤）。</summary>
        private static string MonumentNameOf(string id)
            => id == "deep-echo-on-play" || id == "winter-trigger-after-freeze"
               || id == "winter-four-mana-no-trigger" || id == "winter-then-tide-continues"
                ? "深潭碑" : "潮痕碑";

        /// <summary>⑦⑧⑨ 寒冬硬门槛盘面。</summary>
        private static bool IsWinterScenario(string id)
            => id == "winter-trigger-after-freeze" || id == "winter-four-mana-no-trigger"
               || id == "winter-then-tide-continues";

        private static int UntappedPoolLands(GameCore core, Player p)
            => core.ElementPool.GetPooledCards(p)?.Count(pc => pc != null && !pc.IsTapped) ?? 0;

        private static bool AllPoolLandsFrozen(GameCore core, Player p)
        {
            var pool = core.ElementPool.GetPooledCards(p);
            return pool != null && pool.Count > 0
                   && pool.All(pc => pc != null && pc.IsTapped && pc.FreezeLayers >= 1);
        }

        /// <summary>⑦⑧⑨ 冬盘面驱动：GameActions.PlayCard + DrainStack 直调显式施放（不跑 SimpleAI）。
        /// StartGame→StartNewTurn 末尾已自动推进到主阶段（SkipElementPool 自 2026-09-24 起为幂等兼容口），
        /// 直调满足「回合方+主阶段」双守卫；弃牌代价自动选目标剔除施放中本卡（EvaluatePayloadGate 口径）。
        /// 施放前打印判据读数作外部证据；失败时按 TIDE_DEBUG_OVERFLOW=1 看 [dbg-overflow] 行。</summary>
        private static void RunWinterCasts(GameCore core, Player p1, string id)
        {
            var p2 = p1.Opponent;
            Console.WriteLine($"    [施放前] 门槛x={BranchEngines.MaxManaSurplusThreshold(p1)}，"
                              + $"蓝剩余={core.ElementPool.GetRemainingElementTotal(p1)}（未横置地 {UntappedPoolLands(core, p1)}），"
                              + $"红剩余={core.ElementPool.GetRemainingElementTotal(p2)}（未横置地 {UntappedPoolLands(core, p2)}），"
                              + $"蓝手=[{string.Join(",", (core.ZoneManager.GetCards(p1, Zone.Hand) ?? new List<Card>()).Select(NameOf))}]");
            // 播种碑不带耐久层（播种器不走 CardPutToBattlefieldEvent → OnEnterBattlefield 未跑；
            // LoseDurability cur<=0 早退=不扣不毁）——夹具补跑引擎自己的入场初始化口（Init 档豁免
            // 场地指示物闸），让「每次触发扣 1 耐久」成为 ⑦⑧⑨ 的可观察断言（⑦:4→3、⑧:仍4、⑨:4→2）。
            if (_monument != null)
            {
                EquipRules.OnEnterBattlefield(_monument);
                Console.WriteLine($"    [夹具] 碑类型={_monument.GetType().Name} 数据耐久={((_monument as CardWrapper)?.GetData()?.Durability.ToString() ?? "?")}"
                                  + $" 初始化后耐久层={_monument.GetCounterCount(CounterRules.DurabilityCounter)}");
            }
            var winter = In(core, p1, Zone.Hand, "寒冬");
            if (winter == null)
            {
                Assert(false, "夹具错误：蓝手牌里没有寒冬");
                return;
            }
            bool ok = GameActions.PlayCard(core, p1, winter, null, Zone.Hand, 0, out var reason);
            Console.WriteLine($"    [施放] 寒冬 ok={ok} reject={reason ?? "-"}");
            Assert(ok, $"寒冬直调施放成功（reject={reason ?? "-"}）");
            GameActions.DrainStack(core, 64);
            Console.WriteLine($"    [施放后] 蓝剩余={core.ElementPool.GetRemainingElementTotal(p1)} 红剩余={core.ElementPool.GetRemainingElementTotal(p2)}"
                              + $" 冻结事件 {_freezes.Count} 条 蓝手=[{string.Join(",", (core.ZoneManager.GetCards(p1, Zone.Hand) ?? new List<Card>()).Select(NameOf))}]");
            if (id != "winter-then-tide-continues") return;

            var chaoqi = In(core, p1, Zone.Hand, "潮起");
            if (chaoqi == null)
            {
                Assert(false, "⑨ 寒冬弃牌代价把两张潮起都吃掉了（夹具/代价选取异常）");
                return;
            }
            bool ok2 = GameActions.PlayCard(core, p1, chaoqi, null, Zone.Hand, 0, out var reason2);
            Console.WriteLine($"    [施放] 潮起 ok={ok2} reject={reason2 ?? "-"}");
            Assert(ok2, $"⑨ 寒冬后仍握有潮起并施放成功（reject={reason2 ?? "-"}）");
            GameActions.DrainStack(core, 64);
        }

        private static string DescribeDamage()
            => _monumentDamage.Count == 0 ? "无"
             : string.Join("；", _monumentDamage.Select(d => $"{d.Target} −{d.Dmg}"));

        private static Card In(GameCore core, Player p, Zone zone, string name)
            => (core.ZoneManager.GetCards(p, zone) ?? new List<Card>())
                .FirstOrDefault(c => c is IHasName n && n.CardName == name);

        private static Card Unit(GameCore core, Player p, string name)
            => In(core, p, Zone.Battlefield, name);

        private static int Life(Card c) => c?.GetLife() ?? -1;

        private static int CountIn(GameCore core, Player p, Zone zone, string name)
            => (core.ZoneManager.GetCards(p, zone) ?? new List<Card>())
                .Count(c => c is IHasName n && n.CardName == name);

        private static int CountAlive(GameCore core, Player p, string name)
            => (core.ZoneManager.GetCards(p, Zone.Battlefield) ?? new List<Card>())
                .Count(c => c.IsAlive && c is IHasName n && n.CardName == name);

        private static string NameOf(Entity e)
        {
            if (e is CardWrapper w) return w.GetData()?.CardName ?? "?";
            if (e is Player p) return p.Name;
            return e?.GetType().Name ?? "null";
        }

        // ======================================== 装载/棋盘（与红快攻场景回归同口径） ========================================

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

