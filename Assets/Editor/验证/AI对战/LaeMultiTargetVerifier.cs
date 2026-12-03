using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using CardCore;
using CardCore.AI;          // ⑪ v24（2026-12-01 P2）：GreenPlan 共享判据（铺地折叠 keep/keep 集名）
using CardCore.AI.NeuralEnv;
using SynergyUI;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor.Tests
{
    /// <summary>
    /// LAE 多目标动作空间回归验证器（2026-11-02 多目标验收；**A6 2026-11-24 逐目标单选改版**——
    /// 组合/子集/prefix-k 行退役，多目标效果改「首步行+TargetPickGate 累积」）：
    /// ① Multiple 分档——诱敌（count=2，单原子 kinds=[2]）按敌人数：3 敌（候选&gt;需求）=3 行**首步
    ///    单选**（1 目标/行、[10]=2、携计划）；2 敌=1 行全取占位（AutoTake 档，[10]=1）；
    ///    1 敌=1 行单目标；0 敌=不可施放。
    /// ② PerAtomTargets 逐原子——「伤 2（敌）+疗 2（己）」两选一 spec=固定 2 步计划：LAE 首步行=敌方
    ///    候选 3 行；闸驱动 Open→第 2 步己方候选 2 行[10]=1→收满自动完成→BuildFinal=[敌,己]计划序；
    ///    SimpleAI 逐原子预选与引擎结算不变（脚本路径不经闸）。
    /// ③ 并列效果分段（A6 验收 ⑧.1/⑧.2 主场）——「弹回×2+回收×2」并列卡=固定 4 步计划：
    ///    **4 个连续单选步**（每步 1 目标、行数=剩余候选数）；墓地段**乱序拾取**→BuildFinal 规范化
    ///    回候选序 == 旧 combos 一次提交序（等价断言）；引擎交叉结算弹回/回收各只落指定目标。
    /// ⑤ P0 无域原子（2026-11-19；A6 改版）——牺牲/蛰伏=**可变数量计划**（[10]=-1 开放步数）：
    ///    T5 纯池 11 地=11 行首步单选、闸拾 11 张+提交行；T7 阿格洛斯被排除、拾 6 张；蛰伏拾 2 张
    ///    恰 2 张横置计层；应用走 BuildFinal→Apply→ActivateHeroSkill 预选透传。
    /// ⑥ P1 移动/宣言交互行（2026-11-19 v0.3 §6.2/6.3/6.4；**宣言口径 2026-12-04 恢复每候选一行**）——
    ///    训练·疾行者（MoveUnit）行=单位×合法空格、[14]/[15]=格坐标、满盘 0 行；
    ///    训练·强夺/窃取/检索：LAE 按 DeclarationCandidates **每候选一行**、[16]=序号，
    ///    应用=命中迁移（候选空才保留单行空宣言=空转）；SimpleAI 端 PickMoveCell 保留。
    /// ⑦ P2 落格专项（2026-11-19 反馈；v25 战场 10 格）——空场生物行=容量（[17]=0..9 互异）、应用指定格实际落格、
    ///    占格递减、满区 0 行、法术行 -1。⑧ 弃牌专项（P3 2026-11-19 §4.1 建·A0 2026-11-24 逐张弃
    ///    改版）——EnumerateDiscardChoices 每张手牌一行、特征 [10]=1、停靠门 Park/Snapshot/Complete
    ///    单卡链、引擎真实 EndTurn 链 9 张/上限 7 → 恰 2 个连续弃牌步、非模型座回落。⑨ P3.2 预言专项——
    ///    合成预言卡 3 行（Type:*）、[16]=0/1/2、Signature 互异（反馈回归）、应用直通。⑩ B1b 放地
    ///    行数判据（2026-11-26 S1/S2 收尾）——N 张同费同色同名手牌（仅卡实例异）PlayLand 行数==N、
    ///    各行 [2]sourceIndex 两两互异、关折叠口径行数一致（C8 修复 FeatureKeyExceptSource 并来源卡
    ///    ID 的常驻证据——修复前 4 张可当地折叠成 1 行恒取首张）。
    /// 入口：菜单 验证/LAE多目标组合枚举；Run() 返回报告文本（全过=PASS 结尾）。
    /// 夹具定位按**卡名**解析+动作行按**卡实例**过滤（教学池 ID 随内容重推漂移——2026-11-02
    /// 火炬即被并行改版换号，硬编码 ID 会假阴）。
    /// </summary>
    public static class LaeMultiTargetVerifier
    {
        private const string LureName = "诱敌";
        // 2026-11-03 教学池红卡改名对齐：火灵→火灵·攻/守、火种→火种·锐/厚、火炬退役——夹具随之更名
        // 2026-12-01 夹具再跟进（火灵 2026-11-30 回改**同名双型**：仅攻/仅守各 1/1、同效果，名字不可分）：
        //   A 取 ByName 首型=仅攻（与旧火灵·攻逐位同属性）；C 改唯一名 1/1 白板「教学·灰源」——
        //   本文件对 C 只用作敌垫材/地垫材/墓地素材（守卫语义无断言；地垫走 PooledCard 直构不查可作地性）。
        private const string EnemyAName = "火灵";       // 1 血（同名双型，ByName 解析到首型=仅攻）
        private const string EnemyBName = "教学·3";   // 1/1 白板（原火种·锐已改 2/2，移出 1 血夹具）
        private const string EnemyCName = "教学·灰源"; // 1/1 白板 0 费（原火灵·守同名双型不可按名分辨，替以唯一名白板）
        private const string OwnBigName = "虚空巨像"; // 9/9
        // P0 无域原子 prefix-k 场景（2026-11-19）：牺牲/蛰伏夹具素材（卡名定位——ID 随内容重推漂移）
        private const string LandName = "教学生物1";           // 地（池候选素材；原教学·1 已并入——2026-11-30 查重）
        private const string AgrosName = "系命者 阿格洛斯";   // 场上排除项（HeroSkillTargetPolicy.OrderSacrifice 白名单排除）

        private readonly struct Check
        {
            public readonly bool Pass;
            public readonly string Text;
            public Check(bool pass, string text) { Pass = pass; Text = text; }
        }

        [MenuItem("Tools/验证/LAE多目标组合枚举")]
        public static void RunFromMenu()
        {
            var report = Run();
            Debug.Log(report);
        }

        public static string Run()
        {
            var log = new StringBuilder();
            var checks = new List<Check>();
            // 2026-12-01（v24 批）：场景逐个兜底——此前单个 try 包全场，任一场景夹具断（如 ② 的
            // 效果表漂移 Sequence 异常）会杀死其后全部场景，既有红与新场景混在一起不可分。
            // 兜底只隔离异常（各场景断言本身不动）；异常以该场景名记一条 FAIL。
            // 同批补静态态快照恢复：② 这类中途抛异常的场景可能改了 LAE 的静态开关
            // （PicksMode/EquivalentFoldEnabled）来不及还原，泄漏污染其后场景（实测 ② 崩溃后
            // ⑤ 的 macro 断言全部按 step 口径跑）——每场景前快照、后恢复，与异常隔离同层。
            var scenarios = new (string name, Action body)[]
            {
                ("① 诱敌", () => RunLureScenarios(log, checks)),
                ("② 逐原子", () => RunPerAtomScenario(log, checks)),
                ("③ 并列弹回回收", () => RunParallelBounceRecoverScenario(log, checks)),
                ("④ 目标区域特征", () => RunTargetZoneFeatureScenario(log, checks)),
                ("⑤ 无域牺牲/蛰伏", () => RunNoDomainPrefixScenarios(log, checks)),
                ("⑥ 移动/宣言", () => RunMoveDeclareScenarios(log, checks)),
                ("⑦ 落格", () => RunPlacementScenario(log, checks)),
                ("⑧ 弃牌", () => RunDiscardChoiceScenario(log, checks)),
                ("⑨ 预言", () => RunProphecyScenario(log, checks)),
                ("⑩ 放地行数", () => RunPlayLandRowCountScenario(log, checks)),
                ("⑪ v24 绿折叠", () => RunV24GreenFoldScenario(log, checks)),
                ("⑫ v24 OpenT4 端态", () => RunV24GreenT4Scenario(log, checks)),
                ("⑬ v24 Payoff 端态", () => RunV24GreenPayoffScenario(log, checks)),
            };
            var fldFold = typeof(LegalActionEnumerator).GetField("EquivalentFoldEnabled",
                BindingFlags.NonPublic | BindingFlags.Static);
            foreach (var (name, body) in scenarios)
            {
                var savedPicks = LegalActionEnumerator.PicksMode;
                var savedFold = fldFold != null ? (bool)fldFold.GetValue(null) : true;
                try { body(); }
                catch (Exception ex)
                {
                    checks.Add(new Check(false,
                        $"[{name}] 场景异常中断：{ex.GetType().Name}: {ex.Message}（其后该场景断言未执行）"));
                }
                finally
                {
                    LegalActionEnumerator.PicksMode = savedPicks;
                    if (fldFold != null) fldFold.SetValue(null, savedFold);
                }
            }
            int fails = checks.Count(c => !c.Pass);
            log.AppendLine(fails == 0
                ? $"==== LaeMultiTargetVerifier 全过（{checks.Count} 项断言）===="
                : $"==== LaeMultiTargetVerifier 失败 {fails}/{checks.Count} 项 ====");
            foreach (var c in checks.Where(c => !c.Pass))
                log.AppendLine("[FAIL] " + c.Text);
            return log.ToString();
        }

        // ======================================== ① 诱敌组合枚举分档 ========================================

        private static void RunLureScenarios(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            // 2026-11-06 诱敌卡已删出教学池（④同色违规清除）——卡池取不到时从教学效果库合成夹具卡
            var lure = catalog.FirstOrDefault(c => IsName(c, LureName)) ?? LureFixture();

            // 数据链：count=2 → def.TargetCount=2（Multiple 走组合枚举的前提）。
            // 诱敌单效果——效果 ID 随 DisplayName 哈希漂移，不硬编码。
            var lureDefs = CardEffectConverter.ConvertAll(lure.Effects, lure.ID);
            checks.Add(new Check(lureDefs.Count == 1, $"诱敌效果数={lureDefs.Count}（期望 1——断言口径前提）"));
            var def = lureDefs[0];
            checks.Add(new Check(def.SelectionMode == SelectionMode.Multiple, $"诱敌 SelectionMode={def.SelectionMode}（期望 Multiple）"));
            checks.Add(new Check(def.TargetCount == 2 && !def.DynamicTargetCount && !def.RandomTarget,
                $"诱敌 TargetCount={def.TargetCount} dyn={def.DynamicTargetCount} rand={def.RandomTarget}（期望 2/false/false）"));

            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 6; i++) deck1.Add(lure);
            for (int i = 0; i < 3; i++) deck1.Add(ByName(catalog, EnemyCName)); // 填充：兼作蓝地垫材（开抽随机性脱敏）
            var deck2 = new List<CardData>();
            // 12 张：开抽最多 7 + 三敌上场，牌库恒余 ≥2——诱敌资敌代价（对方抽 1）须对方牌库非空，
            // 库存抽空会把整卡拦成「不可施放」（夹具假阴）
            for (int i = 0; i < 4; i++) { deck2.Add(ByName(catalog, EnemyAName)); deck2.Add(ByName(catalog, EnemyBName)); deck2.Add(ByName(catalog, EnemyCName)); }
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            var p2 = core.Player2;
            p1.IsAI = false; p2.IsAI = false;
            using (var board = new GameBoard.BoardState(core, p1, p2, GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                CombatSystem.AdjacentResolver = board.FlankNeighbors;
                GameBoard.LinkAuraSystem.Attach(board);
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;

                    // 三敌上场
                    var enemies = new List<Card>();
                    foreach (var n in new[] { EnemyAName, EnemyBName, EnemyCName })
                        enemies.Add(FindAndMoveByName(zm, p2, n, Zone.Battlefield));

                    // 手里恰好一张诱敌；蓝地垫材从 牌库∪手牌 取（开抽随机性脱敏——诱敌 payload 代价「蓝2」须蓝地门槛）
                    var handLure = FindAndMoveByName(zm, p1, LureName, Zone.Hand);
                    var pool = core.ElementPool.GetPool(p1);
                    var landFodder = new List<Card>();
                    landFodder.AddRange(zm.GetCards(p1, Zone.Deck).Where(c => IsName(c, EnemyCName)));
                    landFodder.AddRange(zm.GetCards(p1, Zone.Hand).Where(c => IsName(c, EnemyCName)));
                    landFodder.AddRange(zm.GetCards(p1, Zone.Deck).Where(c => IsName(c, LureName)));
                    landFodder.AddRange(zm.GetCards(p1, Zone.Hand).Where(c => IsName(c, LureName) && c != handLure));
                    int lands = 0;
                    foreach (var c in landFodder) { if (lands >= 2) break; pool.PooledCards.Add(new PooledCard(c, ManaType.Blue)); lands++; }
                    foreach (var c in zm.GetCards(p1, Zone.Hand).Where(c => IsName(c, LureName) && c != handLure).ToList())
                        zm.MoveCard(c, p1, Zone.Hand, Zone.Graveyard);
                    core.ElementPool.GetPool(p1).TempElements[ManaType.Red] += 10; // 诱敌 4.5 红 → 实付 5（播种直写绕持有钳）

                    var lae = new LegalActionEnumerator();
                    for (int scen = 3; scen >= 0; scen--)
                    {
                        while (zm.GetCards(p2, Zone.Battlefield).Count > scen)
                        {
                            var bf = zm.GetCards(p2, Zone.Battlefield);
                            zm.MoveCard(bf[0], p2, Zone.Battlefield, Zone.Graveyard);
                        }
                        lae.Enumerate(core, p1);
                        var rows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard && ReferenceEquals(a.Card, handLure)).ToList();
                        string describe(TideAction a) => a.Targets == null ? "null"
                            : "n=" + a.Targets.Count + "[" + string.Join("+", a.Targets.Select(NameOf).ToArray()) + "]"
                            + (a.PickPlan != null ? $"PR={a.PicksRemaining}[10]={FeatureOf(lae, a, 10)}" : "plan=null");
                        log.AppendLine($"[诱敌] 敌人={scen} → 行数={rows.Count} :: {string.Join(" ; ", rows.Select(describe).ToArray())}");

                        switch (scen)
                        {
                            case 3:
                                // v22 二期 S2a（2026-11-26）双模式断言：
                                //   macro（默认）：选 2/3 敌折叠为 1 条选项提交行（PickMode=1、Targets=null、
                                //     携计划、[10] 语义保持=FixedTotal 2）——OpenAndAutoComplete 一次完成；
                                //   step：A6 口径 3 条首步行（1 目标/行、[10]=2、携计划）。
                                checks.Add(new Check(rows.Count == 1 && rows[0].PickMode == 1
                                    && rows[0].PickPlan != null && rows[0].Targets == null
                                    && FeatureOf(lae, rows[0], 10) == 2f && FeatureOf(lae, rows[0], 20) == 1f,
                                    $"3 敌 macro 期望 1 选项行（PickMode=1/Targets=null/[10]=2 携计划），实际 {rows.Count} 行（{string.Join(" ; ", rows.Select(describe).ToArray())}）"));
                                var savedMode = LegalActionEnumerator.PicksMode;
                                LegalActionEnumerator.PicksMode = "step";
                                try
                                {
                                    lae.Enumerate(core, p1);
                                    var stepRows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard
                                        && ReferenceEquals(a.Card, handLure)).ToList();
                                    checks.Add(new Check(stepRows.Count == 3 && stepRows.All(r => r.Targets != null && r.Targets.Count == 1
                                        && r.PickPlan != null && r.PicksRemaining == 2 && FeatureOf(lae, r, 10) == 2f),
                                        $"3 敌 step 期望 3 行首步单选（Targets=1/[10]=2/携计划），实际 {stepRows.Count} 行（{string.Join(" ; ", stepRows.Select(describe).ToArray())}）"));
                                    var singles = stepRows.Select(r => r.Targets[0]).Distinct().ToList();
                                    checks.Add(new Check(singles.Count == 3 && singles.All(t => t is Card tc && tc.GetController() == p2),
                                        "3 敌首步行候选两两不同（逐候选=敌方战场——旧 C(3,2) 组合口径退役）"));
                                }
                                finally { LegalActionEnumerator.PicksMode = savedMode; }
                                break;
                            case 2:
                                checks.Add(new Check(rows.Count == 1 && rows[0].Targets != null && rows[0].Targets.Count == 2
                                    && rows[0].PickPlan == null && FeatureOf(lae, rows[0], 10) == 1f,
                                    $"2 敌期望 1 行全取占位（候选≤需求 AutoTake 档，[10]=1 单步确认），实际 {rows.Count} 行（{string.Join(" ; ", rows.Select(describe).ToArray())}）"));
                                break;
                            case 1:
                                checks.Add(new Check(rows.Count == 1 && rows[0].Targets != null && rows[0].Targets.Count == 1
                                    && rows[0].PickPlan == null && FeatureOf(lae, rows[0], 10) == 1f,
                                    $"1 敌期望 1 行单目标（AutoTake 占位，[10]=1），实际 {rows.Count} 行"));
                                break;
                            case 0:
                                checks.Add(new Check(rows.Count == 0, $"0 敌期望不可施放（0 行），实际 {rows.Count} 行"));
                                break;
                        }
                    }
                    CheckZoneFeatures(lae, core, p1, checks, "诱敌场景");
                }
                finally
                {
                    GameBoard.LinkAuraSystem.Detach();
                }
            }
        }

        // ======================================== ② PerAtomTargets 逐原子 ========================================

        private static void RunPerAtomScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var tmp = BuildTempPerAtomCard();

            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 4; i++) deck1.Add(tmp);
            for (int i = 0; i < 3; i++) deck1.Add(ByName(catalog, OwnBigName));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 6; i++) { deck2.Add(ByName(catalog, EnemyAName)); deck2.Add(ByName(catalog, EnemyBName)); } // 12 张防开抽抽空
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            var p2 = core.Player2;
            p1.IsAI = true; p2.IsAI = true; // 出牌结算自动收敛
            using (var board = new GameBoard.BoardState(core, p1, p2, GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                CombatSystem.AdjacentResolver = board.FlankNeighbors;
                GameBoard.LinkAuraSystem.Attach(board);
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;

                    var e1 = FindAndMoveByName(zm, p2, EnemyAName, Zone.Battlefield);
                    var e2 = FindAndMoveByName(zm, p2, EnemyBName, Zone.Battlefield);
                    var ow = FindAndMoveByName(zm, p1, OwnBigName, Zone.Battlefield);
                    var tCard = FindAndMoveByName(zm, p1, tmp.CardName, Zone.Hand);
                    foreach (var c in zm.GetCards(p1, Zone.Hand).Where(c => IsName(c, tmp.CardName) && c != tCard).ToList())
                        zm.MoveCard(c, p1, Zone.Hand, Zone.Graveyard);
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）

                    // 巨像 9→6、角色 -5：Heal 行 Damaged 滤下己方候选=2（巨像+角色）
                    typeof(Card).GetField("_life", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(ow, 6);
                    p1.Life -= 5;
                    int heroBefore = p1.Life;

                    // 数据链：PerAtomTargets=true，两原子各自域
                    var def = CardEffectConverter.ConvertAll(tmp.Effects, tmp.ID).First();
                    checks.Add(new Check(def.PerAtomTargets, "临时卡 PerAtomTargets 应为 true（header 未声明 kinds）"));
                    var ctx = new EffectExecutionContext { Source = p1, Controller = p1, ZoneManager = zm, ElementPool = core.ElementPool, ModeIndex = 0 };
                    var specs = Attribute.EffectHandlerRegistry.CollectAtomTargetSpecs(def, ctx);
                    checks.Add(new Check(specs.Count == 2 && specs[0].Candidates.Count == 3 && specs[1].Candidates.Count == 2
                        && !specs[0].AutoTake && !specs[1].AutoTake,
                        $"原子规格期望 伤(3 候选)+疗(2 候选) 且均占选择权，实际 " +
                        string.Join(" ; ", specs.Select(s => $"{s.Atom.Type}:{s.Candidates.Count}c/auto={s.AutoTake}").ToArray())));

                    // LAE（A6 逐目标单选）：两个选一 spec（伤 3 候选+疗 2 候选）=固定 2 步计划——
                    // 首步行=敌方域候选逐个（3 行、1 目标、[10]=2、携计划）；旧 3×2 笛卡尔行退役
                    bool IsEnemySide(Entity t) => ReferenceEquals(t, p2) || (t is Card tc && tc.GetController() == p2);
                    bool IsOwnSide(Entity t) => ReferenceEquals(t, p1) || (t is Card oc && oc.GetController() == p1);
                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "逐原子场景");
                    var rows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard && ReferenceEquals(a.Card, tCard)).ToList();
                    // v22 S2a（2026-11-26）macro（默认）：两个 Fixed(1) spec 折叠为 **1 条选项提交行**
                    //（PickMode=1/Targets=null/[10]=2 携计划）；OpenAndAutoComplete 按候选序首位一次
                    // 完成（敌域首位+己域首位），只建最终动作不 Apply——引擎状态零扰动。随后本场景
                    // 整体切 step 跑下方 A6 闸机链（跑完还原 macro）。
                    checks.Add(new Check(rows.Count == 1 && rows[0].PickMode == 1 && rows[0].PickPlan != null
                        && rows[0].Targets == null && FeatureOf(lae, rows[0], 10) == 2f && FeatureOf(lae, rows[0], 20) == 1f,
                        $"macro 期望 1 选项行（PickMode=1/Targets=null/[10]=2 携计划），实际 {rows.Count} 行"));
                    try
                    {
                        var optFinal = TargetPickGate.OpenAndAutoComplete(core, p1, rows[0], null);
                        TargetPickGate.ConsumeParked();
                        checks.Add(new Check(optFinal.Targets != null && optFinal.Targets.Count == 2
                            && IsEnemySide(optFinal.Targets[0]) && IsOwnSide(optFinal.Targets[1])
                            && !TargetPickGate.HasPending,
                            "macro OpenAndAutoComplete：候选序首位各一（敌+己）、收口清闸 ✓（v22 S2a）"));
                    }
                    finally { TargetPickGate.Reset(); }
                    var savedPicks = LegalActionEnumerator.PicksMode;
                    LegalActionEnumerator.PicksMode = "step"; // 下方闸机链按 A6 step 口径验收（gate 机制 v22 不变）
                    lae.Enumerate(core, p1);
                    rows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard && ReferenceEquals(a.Card, tCard)).ToList();
                    log.AppendLine("[逐原子] step 首步行数=" + rows.Count + " :: " + string.Join(" ; ",
                        rows.Select(r => r.Targets == null ? "null" : "[" + NameOf(r.Targets[0]) + "]").ToArray()));
                    checks.Add(new Check(rows.Count == 3 && rows.All(r => r.Targets != null && r.Targets.Count == 1
                        && r.PickPlan != null && IsEnemySide(r.Targets[0]) && FeatureOf(lae, r, 10) == 2f),
                        $"LAE 期望 3 行首步单选（敌方候选、[10]=2=固定剩余两步），实际 {rows.Count} 行"));

                    // AI：SimpleAI.ChooseTargets 逐原子预选（两域各一）
                    var ai = new SimpleAI();
                    var mi = typeof(SimpleAI).GetMethod("ChooseTargets", BindingFlags.NonPublic | BindingFlags.Instance);
                    var picked = mi.Invoke(ai, new object[] { core, p1, tCard, 0 }) as List<Entity>;
                    bool aiOk = picked != null && picked.Count == 2
                        && picked[0] is Card pc0 && pc0.GetController() == p2
                        && (ReferenceEquals(picked[1], p1) || (picked[1] is Card pc1 && pc1.GetController() == p1));
                    log.AppendLine("[逐原子] AI picked=" + (picked == null ? "null" : string.Join("+", picked.Select(NameOf).ToArray())));
                    checks.Add(new Check(aiOk, $"AI 期望 2 目标（敌一 + 己一·不同域），实际 " + (picked == null ? "null" : picked.Count + " 个")));

                    // 闸驱动（A6）：Open（首步选火种）→ 第 2 步=己方候选 2 行[10]=1（末步）→
                    // Pick(巨像) → Fixed 收满自动完成 → BuildFinal=[火种,巨像]（计划序）→ Apply 走引擎
                    try
                    {
                        var firstRow = rows.First(r => ReferenceEquals(r.Targets[0], e2));
                        TargetPickGate.Open(firstRow, null);
                        checks.Add(new Check(TargetPickGate.HasPending && !TargetPickGate.Completed, "闸：Open 后进行中、未收口"));
                        var stepLae = LegalActionEnumerator.EnumeratePickSteps(core, p1);
                        var stepRows = stepLae.Actions.Where(r => r.PicksRemaining != 0).ToList();
                        checks.Add(new Check(stepRows.Count == 2 && stepRows.All(r => r.Targets.Count == 1 && IsOwnSide(r.Targets[0])
                            && FeatureOf(stepLae, r, 10) == 1f),
                            $"闸第 2 步=己方候选 2 行[10]=1（末步），实际 {stepRows.Count} 行"));
                        TargetPickGate.Pick(stepRows.First(r => ReferenceEquals(r.Targets[0], ow)));
                        checks.Add(new Check(TargetPickGate.Completed, "闸：第二 spec 收满自动完成（Fixed 档无提交行）"));
                        var final = TargetPickGate.BuildFinal(core, p1);
                        TargetPickGate.ConsumeParked();
                        checks.Add(new Check(final.Targets.Count == 2 && ReferenceEquals(final.Targets[0], e2)
                            && ReferenceEquals(final.Targets[1], ow) && !TargetPickGate.HasPending,
                            "BuildFinal Targets=[火种,巨像]（计划序=原子执行序）"));

                        // 引擎：闸提交全集 [伤=火种, 疗=巨像] —— 按原子序消费
                        int e1L = EntityEffectExtensions.GetLife(e1), e2L = EntityEffectExtensions.GetLife(e2), owL = EntityEffectExtensions.GetLife(ow);
                        var ok = LegalActionEnumerator.Apply(core, p1, final);
                        int drain = 0;
                        while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                        int dE1 = EntityEffectExtensions.GetLife(e1) - e1L, dE2 = EntityEffectExtensions.GetLife(e2) - e2L;
                        int dOw = EntityEffectExtensions.GetLife(ow) - owL, dHero = p1.Life - heroBefore;
                        int wantDE2 = -Math.Min(2, e2L); // 1 血单位受 2 伤=死亡钳 0（Δ=-1），高血单位 Δ=-2
                        log.AppendLine($"[逐原子] 闸提交结算 Δ：火灵={dE1} 火种={dE2} 巨像={dOw} 角色={dHero}");
                        checks.Add(new Check(ok && dE2 == wantDE2 && dOw == +2 && dE1 == 0 && dHero == 0,
                            $"引擎期望 伤只落在火种（Δ={wantDE2}·血量钳底）、疗+2 只落在巨像（其余 0），实际 Δ火灵={dE1} Δ火种={dE2} Δ巨像={dOw} Δ角色={dHero}"));
                    }
                    finally { TargetPickGate.Reset(); }
                    LegalActionEnumerator.PicksMode = savedPicks; // v22：还原进入时的拾取模式（不污染后续场景）
                }
                finally
                {
                    GameBoard.LinkAuraSystem.Detach();
                }
            }
        }

        /// <summary>内存合成临时卡（不落盘）：DealDamage2(kinds=[2]) + Heal2(kinds=[1])，header 无 kinds。</summary>
        private static CardData BuildTempPerAtomCard()
        {
            var dmg = Attribute.AtomicEffectTable.GetByType(AtomicEffectType.DealDamage);
            var heal = Attribute.AtomicEffectTable.GetByType(AtomicEffectType.Heal);
            var eff = new CardEffectData
            {
                Id = "EFF_TMP_PROBE",
                DisplayName = "伤2+疗2",
                TriggerTiming = 19, // Activate_Active（法术施放档，与诱敌同）
                ActivationType = 2, // Voluntary
                SelectionMode = -1, // None：选择参数在原子上（PerAtomTargets）
                TargetCount = -2,   // 未声明——每原子 count=1 显式声明
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    // 2026-12-01 修（kind 删除引发的迁移缺口）：旧 kinds 含「角色」，迁到 Domain 时漏掉——
                    // 补上角色域后候选恢复 伤 3（2 敌兵+对方角色）/ 疗 2（巨像+己方角色），两 spec 均占选择权。
                    new AtomicEffectEntry { refId = dmg.HashId, value = 2, domain = "对方战场:生物；对方角色", count = 1 },
                    new AtomicEffectEntry { refId = heal.HashId, value = 2, domain = "己方战场:生物；己方角色", count = 1 },
                },
            };
            return new CardData { ID = "C_TMP_PERATOM_PROBE", CardName = "探针·逐原子", Supertype = Cardtype.Spell, Effects = new List<CardEffectData> { eff } };
        }

        // ======================================== ③ 并列效果分段选目标（弹回2 + 回收2） ========================================

        /// <summary>并列效果分段选取端到端（2026-11-02「取消并列收缩作用域」配套验收）：
        /// 内存合成临时卡 = 并列两原子〔弹回×2（对方单位·NoRole 滤）+ 回收×2（己方墓地）〕，
        /// 合成器数据形状（header 无 kinds → PerAtomTargets；每原子 value+count 各自声明）。
        /// 三面断言：LAE 逐原子组合展开 = C(3,2)×C(4,2)=18 行、行内 4 目标分两段（前 2 敌方战场/
        /// 后 2 己方墓地）；SimpleAI 预选 4 目标（2 敌 + 2 墓地卡）；引擎交叉预选结算——弹回只落
        /// 指定两敌（入对方手牌·持有者路由）、回收只落指定两卡（入己方手牌），其余候选零变化。</summary>
        private static void RunParallelBounceRecoverScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var tmp = BuildParallelBounceRecoverCard();

            // 数据链：header 无 kinds → PerAtomTargets=true，两原子各自域/数量
            var def = CardEffectConverter.ConvertAll(tmp.Effects, tmp.ID).First();
            checks.Add(new Check(def.PerAtomTargets, "并列临时卡 PerAtomTargets 应为 true（header 未声明 kinds）"));
            checks.Add(new Check(def.Effects.Count == 2
                && def.Effects[0].EffectiveTargetCount(def) == 2 && def.Effects[1].EffectiveTargetCount(def) == 2,
                $"并列两原子 effCount 均应为 2，实际 {def.Effects.Count} 原子："
                + string.Join(" ; ", def.Effects.Select(a => $"{a.Type}#{a.EffectiveTargetCount(def)}").ToArray())));

            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 4; i++) deck1.Add(tmp);
            for (int i = 0; i < 6; i++) deck1.Add(ByName(catalog, EnemyCName)); // 填充兼墓地素材（火炬 1/1）
            var deck2 = new List<CardData>();
            for (int i = 0; i < 4; i++) { deck2.Add(ByName(catalog, EnemyAName)); deck2.Add(ByName(catalog, EnemyBName)); deck2.Add(ByName(catalog, EnemyCName)); }
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            var p2 = core.Player2;
            p1.IsAI = true; p2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, p2, GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                CombatSystem.AdjacentResolver = board.FlankNeighbors;
                GameBoard.LinkAuraSystem.Attach(board);
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;

                    // 敌方战场：火灵/火种/火炬各一（弹回候选=3——NoRole 滤掉双方角色）
                    var e1 = FindAndMoveByName(zm, p2, EnemyAName, Zone.Battlefield);
                    var e2 = FindAndMoveByName(zm, p2, EnemyBName, Zone.Battlefield);
                    var e3 = FindAndMoveByName(zm, p2, EnemyCName, Zone.Battlefield);
                    // 己方墓地：火炬×4（回收候选）
                    var grave = new List<Card>();
                    while (grave.Count < 4)
                    {
                        var c = TakeByName(zm, p1, EnemyCName, Zone.Deck) ?? TakeByName(zm, p1, EnemyCName, Zone.Hand);
                        if (c == null) break;
                        zm.MoveCard(c, p1, zm.IsCardInZone(c, p1, Zone.Hand) ? Zone.Hand : Zone.Deck, Zone.Graveyard);
                        grave.Add(c);
                    }
                    // 手里恰好一张临时卡；多余副本沉回牌库（防污染墓地候选）
                    var tCard = FindAndMoveByName(zm, p1, tmp.CardName, Zone.Hand);
                    foreach (var c in zm.GetCards(p1, Zone.Hand).Where(c => IsName(c, tmp.CardName) && c != tCard).ToList())
                        zm.MoveCard(c, p1, Zone.Hand, Zone.Deck);
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 12; // 夹具播种直写绕持有钳（12>曲线顶 10——夹具口径允许）

                    var setupOk = e1 != null && e2 != null && e3 != null && grave.Count == 4 && tCard != null;
                    checks.Add(new Check(setupOk,
                        $"夹具：敌三 {e1 != null}{e2 != null}{e3 != null} 墓地四 {grave.Count} 手卡 {tCard != null}"));
                    if (!setupOk) return;

                    var ctx = new EffectExecutionContext { Source = p1, Controller = p1, ZoneManager = zm, ElementPool = core.ElementPool, ModeIndex = 0 };
                    var specs = Attribute.EffectHandlerRegistry.CollectAtomTargetSpecs(def, ctx);
                    checks.Add(new Check(specs.Count == 2 && specs[0].Candidates.Count == 3 && specs[1].Candidates.Count == 4
                        && !specs[0].AutoTake && !specs[1].AutoTake,
                        "原子规格期望 弹回(3 候选)+回收(4 候选) 且均占选择权，实际 "
                        + string.Join(" ; ", specs.Select(s => $"{s.Atom.Type}:{s.Candidates.Count}c/auto={s.AutoTake}").ToArray())));

                    // LAE（A6 2026-11-24 逐目标单选）：并列两 Fixed(2) spec=固定 4 步计划——
                    // 首步行=弹回 spec 候选逐个（3 行、1 目标、[10]=4、携计划）；旧 18 行组合口径退役
                    // v22 S2a（2026-11-26）双模式：macro（默认）=1 条选项提交行（PickMode=1/Targets=null/
                    // [10]=4 携计划）+ OpenAndAutoComplete 探针（Fixed 前缀=各 spec 候选序前 2，不 Apply）；
                    // 随后切 step 跑下方 A6 闸机链（「乱序拾取规范化 == 一次提交」等价断言原样保留）。
                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "并列弹回回收场景");
                    var rows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard && ReferenceEquals(a.Card, tCard)).ToList();
                    var enemySet = new HashSet<Card> { e1, e2, e3 };
                    var graveSet = new HashSet<Card>(grave);
                    checks.Add(new Check(rows.Count == 1 && rows[0].PickMode == 1 && rows[0].PickPlan != null
                        && rows[0].Targets == null && FeatureOf(lae, rows[0], 10) == 4f && FeatureOf(lae, rows[0], 20) == 1f,
                        $"macro 期望 1 选项行（PickMode=1/Targets=null/[10]=4 携计划），实际 {rows.Count} 行"));
                    try
                    {
                        var optFinal = TargetPickGate.OpenAndAutoComplete(core, p1, rows[0], null);
                        TargetPickGate.ConsumeParked();
                        var ot = optFinal.Targets;
                        checks.Add(new Check(ot != null && ot.Count == 4
                            && ot.Take(2).All(t => enemySet.Contains(t as Card))
                            && ot.Skip(2).All(t => graveSet.Contains(t as Card))
                            && !TargetPickGate.HasPending,
                            "macro OpenAndAutoComplete：各 spec 候选序前 2（敌 2+墓 2）、收口清闸 ✓（v22 S2a）"));
                    }
                    finally { if (TargetPickGate.HasPending) TargetPickGate.Reset(); }
                    var savedPicks = LegalActionEnumerator.PicksMode;
                    LegalActionEnumerator.PicksMode = "step";
                    lae.Enumerate(core, p1);
                    rows = lae.Actions.Where(a => a.Type == TideActionType.PlayCard && ReferenceEquals(a.Card, tCard)).ToList();
                    bool rowsOk = rows.Count == 3 && rows.All(r => r.PickPlan != null && r.Targets != null && r.Targets.Count == 1
                        && enemySet.Contains(r.Targets[0] as Card) && FeatureOf(lae, r, 10) == 4f);
                    log.AppendLine("[并列弹回回收] step 首步行数=" + rows.Count + " :: "
                        + string.Join(" ; ", rows.Select(r => "[" + NameOf(r.Targets[0]) + "]").ToArray()));
                    checks.Add(new Check(rowsOk,
                        $"LAE 期望 3 行首步单选（弹回候选、[10]=4=固定总步数），实际 {rows.Count} 行"));

                    // 闸驱动（A6 验收 ⑧.1/⑧.2）：**4 个连续单选步**（每步 1 目标、行数=剩余候选数）；
                    // 墓地段**乱序拾取**（先墓3后墓2）——BuildFinal 须规范化回候选序
                    //= 旧 combos 一次提交序（「N 步累积目标集 == 一次提交同目标集」等价断言）
                    TideAction gateFinal = default;
                    try
                    {
                        TargetPickGate.Open(rows.First(r => ReferenceEquals(r.Targets[0], e2)), null); // 步1：弹回选火种
                        var step2 = LegalActionEnumerator.EnumeratePickSteps(core, p1);                // 步2：弹回第 2 目标
                        checks.Add(new Check(step2.Actions.Count == 2
                            && step2.Actions.All(r => r.Targets.Count == 1 && enemySet.Contains(r.Targets[0] as Card)
                                && FeatureOf(step2, r, 10) == 3f),
                            $"步2 弹回剩余候选 2 行[10]=3，实际 {step2.Actions.Count} 行"));
                        TargetPickGate.Pick(step2.Actions.First(r => ReferenceEquals(r.Targets[0], e3)));
                        var step3 = LegalActionEnumerator.EnumeratePickSteps(core, p1);                 // 步3：回收第 1 目标
                        checks.Add(new Check(step3.Actions.Count == 4
                            && step3.Actions.All(r => graveSet.Contains(r.Targets[0] as Card) && r.Targets.Count == 1)
                            && step3.Actions.All(r => FeatureOf(step3, r, 10) == 2f),
                            $"步3 回收候选 4 行[10]=2（首目标均己方墓地），实际 {step3.Actions.Count} 行"));
                        TargetPickGate.Pick(step3.Actions.First(r => ReferenceEquals(r.Targets[0], grave[3]))); // 乱序：先拾墓3
                        var step4 = LegalActionEnumerator.EnumeratePickSteps(core, p1);                 // 步4：回收第 2 目标
                        checks.Add(new Check(step4.Actions.Count == 3 && step4.Actions.All(r => r.Targets.Count == 1
                                && FeatureOf(step4, r, 10) == 1f),
                            $"步4 回收剩余候选 3 行[10]=1（末步），实际 {step4.Actions.Count} 行"));
                        TargetPickGate.Pick(step4.Actions.First(r => ReferenceEquals(r.Targets[0], grave[2]))); // 后拾墓2
                        checks.Add(new Check(TargetPickGate.Completed, "4 步收满自动完成（Fixed 计划无提交行）"));
                        gateFinal = TargetPickGate.BuildFinal(core, p1);
                        TargetPickGate.ConsumeParked();
                    }
                    finally { if (TargetPickGate.HasPending) TargetPickGate.Reset(); }

                    var chosen = gateFinal.Targets; // 乱序拾取 → 规范化=候选序拼接（提交行 Targets 单源）
                    bool equiv = chosen != null && chosen.Count == 4
                        && ReferenceEquals(chosen[0], e2) && ReferenceEquals(chosen[1], e3)
                        && ReferenceEquals(chosen[2], grave[2]) && ReferenceEquals(chosen[3], grave[3]);
                    log.AppendLine("[并列弹回回收] 4 步累积(墓段乱序) → final="
                        + (chosen == null ? "null" : string.Join("+", chosen.Select(NameOf).ToArray())));
                    checks.Add(new Check(equiv,
                        "等价断言：乱序拾取规范化 Targets==[火种,火炬敌,墓3,墓4]（=旧 combos 一次提交序）"));

                    // AI：SimpleAI 逐原子预选 4 目标（2 敌 + 2 墓地卡）
                    var ai = new SimpleAI();
                    var mi = typeof(SimpleAI).GetMethod("ChooseTargets", BindingFlags.NonPublic | BindingFlags.Instance);
                    var picked = mi.Invoke(ai, new object[] { core, p1, tCard, 0 }) as List<Entity>;
                    bool aiOk = picked != null && picked.Count == 4
                        && picked.Take(2).All(t => enemySet.Contains(t as Card))
                        && picked.Skip(2).All(t => graveSet.Contains(t as Card));
                    log.AppendLine("[并列弹回回收] AI picked=" + (picked == null ? "null" : string.Join("+", picked.Select(NameOf).ToArray())));
                    checks.Add(new Check(aiOk, $"AI 期望 4 目标分段（敌 2 + 墓地 2），实际 " + (picked == null ? "null" : picked.Count + " 个")));

                    // 引擎：闸提交全集 [弹回=火种+火炬敌, 回收=墓3+墓4] —— 按原子序分段消费
                    //（equiv 前置闸：驱动失败不落无效 Apply）
                    // 夹具稳定化（2026-11-24）：弹回=回持有者手牌——P2 手牌 7 张满额时回手
                    // 溢出直接入除外（对手回合超 7 规则），断言随开局抽牌位置随机抖；
                    // 先把 P2 手牌压到 ≤5（沉回牌库）保证两个弹回目标必落手牌
                    foreach (var hc in zm.GetCards(p2, Zone.Hand).ToList().Skip(5))
                        zm.MoveCard(hc, p2, Zone.Hand, Zone.Deck);
                    var ok = equiv && LegalActionEnumerator.Apply(core, p1, gateFinal);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    bool engineOk = ok
                        && zm.IsCardInZone(e2, p2, Zone.Hand) && zm.IsCardInZone(e3, p2, Zone.Hand) // 弹回=回持有者(P2)手牌
                        && zm.IsCardInZone(e1, p2, Zone.Battlefield)                                 // 未选敌不动
                        && zm.IsCardInZone(grave[2], p1, Zone.Hand) && zm.IsCardInZone(grave[3], p1, Zone.Hand) // 回收入己方手牌
                        && zm.IsCardInZone(grave[0], p1, Zone.Graveyard) && zm.IsCardInZone(grave[1], p1, Zone.Graveyard); // 未选卡留墓地
                    log.AppendLine($"[并列弹回回收] 引擎交叉结算：火种入手2={zm.IsCardInZone(e2, p2, Zone.Hand)} 火炬敌入手2={zm.IsCardInZone(e3, p2, Zone.Hand)}"
                        + $" e2实际区={e2.GetZone()} e3实际区={e3.GetZone()}"
                        + $" 火灵留场={zm.IsCardInZone(e1, p2, Zone.Battlefield)} 墓3入手1={zm.IsCardInZone(grave[2], p1, Zone.Hand)} 墓4入手1={zm.IsCardInZone(grave[3], p1, Zone.Hand)}"
                        + $" 墓1留={zm.IsCardInZone(grave[0], p1, Zone.Graveyard)} 墓2留={zm.IsCardInZone(grave[1], p1, Zone.Graveyard)}");
                    checks.Add(new Check(engineOk,
                        "引擎分段结算：弹回两指定敌应入 P2 手牌、回收两指定卡应入 P1 手牌、其余候选不动（见上行读数）"));
                    LegalActionEnumerator.PicksMode = savedPicks; // v22：还原进入时的拾取模式（不污染后续场景）
                }
                finally
                {
                    GameBoard.LinkAuraSystem.Detach();
                }
            }
        }

        /// <summary>内存合成并列卡（不落盘）：弹回 value=2·kinds=[2]·count=2 ＋ 回收 value=2·kinds=[9]·count=2，
        /// header 无 kinds/selection=None（合成器保存形状——逐原子目标制）。</summary>
        private static CardData BuildParallelBounceRecoverCard()
        {
            var bounce = Attribute.AtomicEffectTable.GetByType(AtomicEffectType.ReturnToHand);
            var recover = Attribute.AtomicEffectTable.GetByType(AtomicEffectType.RecoverToHand);
            var eff = new CardEffectData
            {
                Id = "EFF_TMP_PARALLEL",
                DisplayName = "弹二收二",
                TriggerTiming = 19,
                ActivationType = 2,
                SelectionMode = -1,
                TargetCount = -2,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    new AtomicEffectEntry { refId = bounce.HashId, value = 2, domain = "对方战场:生物", count = 2 },
                    new AtomicEffectEntry { refId = recover.HashId, value = 2, domain = "己方墓地:卡", count = 2 },
                },
            };
            return new CardData { ID = "C_TMP_PARALLEL_PROBE", CardName = "探针·并列弹回回收", Supertype = Cardtype.Spell, Effects = new List<CardEffectData> { eff } };
        }

        /// <summary>按卡名取出一首张（不移区——调用方自行 MoveCard）。</summary>
        private static Card TakeByName(ZoneManager zm, Player owner, string name, Zone zone)
            => zm.GetCards(owner, zone).FirstOrDefault(c => IsName(c, name));

        // ======================================== ④ 目标区域特征（v14 [12]/[13]，2026-11-15 规格 v0.2 §9.5） ========================================

        /// <summary>盘面（A6 2026-11-24 重写断言口径）：己方元素池 2 张地 + 战场 1 只己方生物
        ///（教学·2=牺牲原子宿主——2026-11-20 改版后其主动效果=固定 1 牺牲原子，CollectSpecPlan
        /// 对 count=1 无域牺牲不产 Enumerate spec（P0 白名单只收任意数量档），LAE 只出**默认行**
        /// Targets=null，引擎自动代选——旧「池地/战场逐候选行 [12]/[13]」断言随宿主改版废弃）。
        /// **2026-12-01 用户定：默认 Activate 行断言删除**；仅保留区域特征恒等式与 EndTurn 行。</summary>
        private static void RunTargetZoneFeatureScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var unitData = ByName(catalog, "教学·2");
            var landData = ByName(catalog, "教学生物1");
            checks.Add(new Check(unitData != null && landData != null, "教学·2/教学生物1 在卡池（区域特征场景前提）"));
            if (unitData == null || landData == null) return;

            var core = GameCore.Instance;
            var deck1 = new List<CardData> { unitData, landData, landData, landData };
            var deck2 = new List<CardData> { unitData, unitData };
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = false; core.Player2.IsAI = false;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    var unit = TakeByName(zm, p1, "教学·2", Zone.Hand) ?? TakeByName(zm, p1, "教学·2", Zone.Deck);
                    checks.Add(new Check(unit != null, "教学·2 可寻"));
                    if (unit == null) return;
                    zm.MoveCard(unit, p1, unit.GetZone(), Zone.Battlefield);
                    var lands = new List<Card>();
                    foreach (var c in zm.GetCards(p1, Zone.Hand).Concat(zm.GetCards(p1, Zone.Deck))
                                 .Where(c => IsName(c, "教学生物1")).ToList())
                    {
                        if (lands.Count >= 2) break;
                        lands.Add(c);
                    }
                    // 直接入池（绕地牌槽上限——夹具播种；区域真源经 MoveCard 同步，镜像
                    // GameActions.AddToElementPool 的落地两步：PooledCards.Add + Hand→ElementPool）
                    var pool = core.ElementPool.GetPool(p1);
                    foreach (var c in lands)
                    {
                        pool.PooledCards.Add(new PooledCard(c, ManaType.Green));
                        zm.MoveCard(c, p1, c.GetZone(), Zone.ElementPool);
                    }
                    checks.Add(new Check(lands.Count == 2, $"池内 2 张教学生物1（实际 {lands.Count}）"));

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "区域特征场景");

                    var actRows = lae.Actions
                        .Where(a => a.Type == TideActionType.Activate && ReferenceEquals(a.Card, unit)).ToList();
                    log.AppendLine($"[区域特征] Activate 行={actRows.Count}（A6 口径：默认行=引擎自动代选）");
                    // 2026-12-01 用户定：旧「默认 Activate 行」断言删除——目标域迁移后该路径不再产出
                    // 可判行（count=1 无域牺牲走引擎代选），保留日志、不再作为回归项。
                    var endRow = lae.Actions.FirstOrDefault(a => a.Type == TideActionType.EndTurn);
                    // 2026-11-15 DSH 修：TideAction 已是 struct，FirstOrDefault 返回 default，
                    // 不能再用 `endRow != null`（CS0019）。EndTurn=4 ≠ default(0=PlayCard)，
                    // 故以 Type 判"是否枚举到该行"，语义与原 `!= null` 等价。
                    checks.Add(new Check(endRow.Type == TideActionType.EndTurn
                            && FeatureOf(lae, endRow, 12) == -1f && FeatureOf(lae, endRow, 13) == -1f,
                        "无目标行（EndTurn）[12]=[13]=-1"));
                }
                finally { }
            }
        }

        // ======================================== ⑤ P0 无域原子 prefix-k（牺牲/蛰伏，2026-11-19） ========================================

        /// <summary>P0 无域原子目标（docs/AI动作空间补全_修改计划.md §1.4 B；A6 2026-11-24 改版）：
        /// 牺牲（C_AC7FC01F/FXGREEN08）与蛰伏（C_23EE2486/E31E9EB0）的原子行无 Domain、作用域
        /// 写死在 handler——白名单（NoDomainTargetScopes）按域串产候选、HeroSkillTargetPolicy
        /// 共享序排序。A6 起改**可变数量计划**（首步行 [10]=-1 开放步数）：「祭几张」由闸拾取+
        /// 提交行表达（候选序=共享序，逐取首行=旧 prefix-k 同集）。
        /// 三盘面：T5=纯池 11 地（11 行首步，闸拾 11 全献——临时彩 min(11,cap) 入持有钳断言）；
        /// T7=场上阿格洛斯+池 11 地（候选不含阿格洛斯，闸拾 6 恰献 6 张池地）；蓝蛰伏=池 3 未横置地
        ///（3 行首步，闸拾 2 恰 2 张横置计层、第 3 张不动）。另附无目标行回归（EndTurn [10]=0、[12]/[13]=-1）。</summary>
        private static void RunNoDomainPrefixScenarios(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var greenSkill = catalog.FirstOrDefault(c => c.ID == "C_AC7FC01F"); // 牺牲
            var blueSkill = catalog.FirstOrDefault(c => c.ID == "C_23EE2486");  // 蛰伏
            checks.Add(new Check(greenSkill != null && blueSkill != null,
                "牺牲/蛰伏技能卡在卡池（P0 场景前提）"));
            if (greenSkill == null || blueSkill == null) return;

            RunSacrificeBoard(catalog, log, checks, fieldAgros: false); // T5
            RunSacrificeBoard(catalog, log, checks, fieldAgros: true);  // T7
            RunDormancyBoard(catalog, log, checks);                    // 蓝蛰伏
        }

        /// <summary>牺牲盘面（T5/T7；A6：断言口径随 prefix-k 退役改首步行+闸驱动）：绿技能=牺牲；
        /// 元素池直入 11 张地（夹具播种绕槽上限，镜像 ④ 的池两步落地）；fieldAgros=true 时
        /// 场上加 1 张阿格洛斯（OrderSacrifice 排除项）。</summary>
        private static void RunSacrificeBoard(List<CardData> catalog, StringBuilder log, List<Check> checks, bool fieldAgros)
        {
            string tag = fieldAgros ? "P0牺牲T7" : "P0牺牲T5";
            var landData = ByName(catalog, LandName);
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 12; i++) deck1.Add(landData); // 11 张入池 + 1 张余量
            if (fieldAgros) deck1.Add(ByName(catalog, AgrosName));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 4; i++) deck2.Add(ByName(catalog, OwnBigName)); // 对面填充（防开抽抽空）
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                skillCardId1: "C_AC7FC01F");
            var p1 = core.Player1;
            p1.IsAI = false; core.Player2.IsAI = false;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    // 夹具播种直写（技能锚价可付·脱敏）+ 曲线索引推到 12（标准曲线 cap=10）：
                    // 2026-11-21 持有钳后 AddMana 官方口每类型余额封顶地牌上限——播种绕钳走直写；
                    // 索引推进令 T5 应用 k=11 落在钳口（临时彩=min(11,10)=10，钳行为本身入断言）。
                    core.ElementPool.GetPool(p1).GlobalTurnIndex = 12;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10;

                    // 池直入 11 张地（MoveCard 同步区域真源——镜像 GameActions.AddToElementPool 两步）
                    var lands = new List<Card>();
                    foreach (var c in zm.GetCards(p1, Zone.Deck).Concat(zm.GetCards(p1, Zone.Hand))
                                 .Where(c => IsName(c, LandName)))
                    {
                        if (lands.Count >= 11) break;
                        lands.Add(c);
                    }
                    var pool = core.ElementPool.GetPool(p1);
                    foreach (var c in lands)
                    {
                        pool.PooledCards.Add(new PooledCard(c, ManaType.Green));
                        zm.MoveCard(c, p1, c.GetZone(), Zone.ElementPool);
                    }
                    Card agros = null;
                    if (fieldAgros) agros = FindAndMoveByName(zm, p1, AgrosName, Zone.Battlefield);
                    checks.Add(new Check(lands.Count == 11 && (!fieldAgros || agros != null),
                        $"{tag} 夹具：池 11 地（实际 {lands.Count}）{(fieldAgros ? "+ 场上阿格洛斯" : "")}"));
                    if (lands.Count < 11) return;

                    var skillCard = HeroSkillSystem.ResolveSkillCard(core, p1);
                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, tag);
                    var rows = lae.Actions
                        .Where(a => a.Type == TideActionType.HeroSkill && ReferenceEquals(a.Card, skillCard)).ToList();
                    string Describe(TideAction a) => "n=" + (a.Targets?.Count ?? -1);
                    log.AppendLine($"[{tag}] HeroSkill 行数={rows.Count} :: {string.Join(" ; ", rows.Select(Describe).ToArray())}");

                    // v22 S2a（2026-11-26）macro（默认）：牺牲=可变数量计划 → **1 条选项提交行**
                    //（PickMode=1/Targets=null/[10]=-1 携计划）；OpenAndAutoComplete=可变档全选
                    //（T5/T7 候选同为 11 张池地——场上的阿格洛斯被 OrderSacrifice 排除），只建最终
                    // 动作不 Apply。随后切 step 跑下方 A6 逐步链（跑完还原模式）。
                    checks.Add(new Check(rows.Count == 1 && rows[0].PickMode == 1 && rows[0].PickPlan != null
                        && rows[0].Targets == null && FeatureOf(lae, rows[0], 10) == -1f && FeatureOf(lae, rows[0], 20) == 1f,
                        $"{tag} macro 期望 1 选项行（PickMode=1/Targets=null/[10]=-1 携计划），实际 {rows.Count} 行"));
                    try
                    {
                        var optFinal = TargetPickGate.OpenAndAutoComplete(core, p1, rows[0], null);
                        TargetPickGate.ConsumeParked();
                        var ot = optFinal.Targets;
                        checks.Add(new Check(ot != null && ot.Count == 11
                            && ot.All(t => t is Card lc && IsName(lc, LandName))
                            && (agros == null || ot.All(t => !ReferenceEquals(t, agros)))
                            && !TargetPickGate.HasPending,
                            $"{tag} macro OpenAndAutoComplete：可变档全选 11 池地（阿格洛斯排除）、收口清闸 ✓（v22 S2a）"));
                    }
                    finally { if (TargetPickGate.HasPending) TargetPickGate.Reset(); }
                    var savedPicks = LegalActionEnumerator.PicksMode;
                    LegalActionEnumerator.PicksMode = "step";

                    // A6：prefix-k 退役——牺牲=可变数量计划（[10]=-1 开放步数）：首步行=池地候选逐个
                    //（11 行、1 目标、携计划）；「祭几张」改闸拾取+提交行表达
                    lae.Enumerate(core, p1);
                    rows = lae.Actions
                        .Where(a => a.Type == TideActionType.HeroSkill && ReferenceEquals(a.Card, skillCard)).ToList();
                    checks.Add(new Check(rows.Count == 11 && rows.All(r => r.Targets != null && r.Targets.Count == 1
                        && r.PickPlan != null && FeatureOf(lae, r, 10) == -1f),
                        $"{tag} 期望 11 行首步单选（[10]=-1 开放步数），实际 {rows.Count} 行"));
                    checks.Add(new Check(rows.Count == 11 && rows.Select(r => r.Targets[0]).Distinct().Count() == 11
                            && rows.All(r => FeatureOf(lae, r, 12) == 2f && FeatureOf(lae, r, 13) == 0f),
                        $"{tag} 首步行候选两两不同、首目标 [12]=2/[13]=0（元素池/己方）"));
                    if (fieldAgros)
                        checks.Add(new Check(rows.All(r => !ReferenceEquals(r.Targets[0], agros)),
                            $"{tag} 首步行目标不含场上的阿格洛斯（OrderSacrifice 排除）"));

                    // 无目标行回归：EndTurn [10]=0、[12]=[13]=-1
                    var endRow = lae.Actions.FirstOrDefault(a => a.Type == TideActionType.EndTurn);
                    checks.Add(new Check(endRow.Type == TideActionType.EndTurn
                            && FeatureOf(lae, endRow, 10) == 0f
                            && FeatureOf(lae, endRow, 12) == -1f && FeatureOf(lae, endRow, 13) == -1f,
                        $"{tag} 无目标行回归：EndTurn [10]=0、[12]=[13]=-1"));

                    // 应用（A6）：闸拾 applyK 张（候选序=OrderSacrifice 共享序——逐取首行=旧前缀 k 行
                    ///同集）→ 提交行收口 → BuildFinal→Apply。T5=全拾 11；T7=6（阿格洛斯留场）
                    int applyK = fieldAgros ? 6 : 11;
                    var final = DriveVariablePick(core, p1, rows[0], applyK, checks, tag);
                    var ok = final.Targets != null && LegalActionEnumerator.Apply(core, p1, final);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    int graveLands = zm.GetCards(p1, Zone.Graveyard).Count(c => IsName(c, LandName));
                    int poolLeft = core.ElementPool.GetPooledCards(p1).Count;
                    int tempAny = core.ElementPool.GetPool(p1).TempElements.TryGetValue(ManaType.Any, out var ta) ? ta : 0;
                    // 2026-11-21 持有钳：临时彩实得 = min(k, 地牌上限)（夹具 GlobalTurnIndex=12 → cap=10；
                    // 牺牲照常全数入墓，只有 Any 入账被封顶——T5 k=11 验钳口、T7 k=6 验足额）
                    int landCap = core.ElementPool.GetLandCap(p1);
                    int expectAny = Math.Min(applyK, landCap);
                    bool agrosSafe = !fieldAgros || (zm.IsCardInZone(agros, p1, Zone.Battlefield) && agros.IsAlive);
                    log.AppendLine($"[{tag}] 应用 k={applyK}：ok={ok} 池余={poolLeft} 墓地地={graveLands} "
                        + $"临时彩={tempAny}/{expectAny}（cap={landCap}） 阿格洛斯留场={agrosSafe} 技能横置={skillCard.IsTapped()}");
                    checks.Add(new Check(ok && poolLeft == 11 - applyK && graveLands == applyK
                            && tempAny == expectAny && agrosSafe && skillCard.IsTapped(),
                        $"{tag} 应用 k={applyK}：{applyK} 张池地入墓、临时彩=={expectAny}{(applyK > landCap ? $"（持有钳 min(k,{landCap})）" : "")}、池余 {11 - applyK}、技能横置"
                        + (fieldAgros ? "、阿格洛斯仍在场" : "")));
                    LegalActionEnumerator.PicksMode = savedPicks; // v22：还原进入时的拾取模式（不污染后续场景）
                }
                finally { }
            }
        }

        /// <summary>A6 闸驱动（验证器白盒，2026-11-24 逐目标单选）：可变数量计划——首步行 Open
        ///（拾 1 张）→ 逐步拾候选首行（候选序=共享序，逐取首行=旧 prefix-k 同集）至 want 张 →
        /// 提交行收口 → BuildFinal。中途断言：每步候选行=剩余候选、提交行自第 2 步起可见
        ///（[10]=0、Targets=已选数）、Submit 后收口。</summary>
        private static TideAction DriveVariablePick(GameCore core, Player me, TideAction firstRow, int want,
            List<Check> checks, string tag)
        {
            try
            {
                TargetPickGate.Open(firstRow, null); // 首步行=第 1 拾取
                for (int picked = 1; picked < want; picked++)
                {
                    var step = LegalActionEnumerator.EnumeratePickSteps(core, me);
                    var cand = step.Actions.Where(r => r.PicksRemaining != 0).ToList();
                    var submit = step.Actions.FirstOrDefault(r => r.PicksRemaining == 0);
                    checks.Add(new Check(cand.Count > 0 && submit.Targets != null
                            && submit.Targets.Count == picked && FeatureOf(step, submit, 10) == 0f,
                        $"{tag} 第 {picked + 1} 步：候选 {cand.Count} 行 + 提交行（已选 {picked}、[10]=0）"));
                    if (cand.Count == 0) return default;
                    TargetPickGate.Pick(cand[0]);
                }
                var last = LegalActionEnumerator.EnumeratePickSteps(core, me);
                var submitRow = last.Actions.FirstOrDefault(r => r.PicksRemaining == 0);
                checks.Add(new Check(submitRow.Targets != null && submitRow.Targets.Count == want,
                    $"{tag} 拾满 {want} 张 → 提交行 Targets={want}"));
                TargetPickGate.Submit();
                checks.Add(new Check(TargetPickGate.Completed, $"{tag} Submit 后序列收口"));
                var final = TargetPickGate.BuildFinal(core, me);
                TargetPickGate.ConsumeParked();
                return final;
            }
            finally { if (TargetPickGate.HasPending) TargetPickGate.Reset(); }
        }

        /// <summary>蓝蛰伏盘面：蓝技能=蛰伏；池 3 张未横置地 → 3 行首步单选（A6 可变数量计划）；
        /// 闸拾 2 张（OrderDormancy 共享序前 2）恰 2 张横置+各 1 层 DormancyLayers，第 3 张不动。</summary>
        private static void RunDormancyBoard(List<CardData> catalog, StringBuilder log, List<Check> checks)
        {
            var landData = ByName(catalog, LandName);
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 5; i++) deck1.Add(landData); // 3 张入池 + 余量
            var deck2 = new List<CardData>();
            for (int i = 0; i < 4; i++) deck2.Add(ByName(catalog, OwnBigName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                skillCardId1: "C_23EE2486");
            var p1 = core.Player1;
            p1.IsAI = false; core.Player2.IsAI = false;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）

                    var lands = new List<Card>();
                    foreach (var c in zm.GetCards(p1, Zone.Deck).Concat(zm.GetCards(p1, Zone.Hand))
                                 .Where(c => IsName(c, LandName)))
                    {
                        if (lands.Count >= 3) break;
                        lands.Add(c);
                    }
                    var pool = core.ElementPool.GetPool(p1);
                    foreach (var c in lands)
                    {
                        pool.PooledCards.Add(new PooledCard(c, ManaType.Blue));
                        zm.MoveCard(c, p1, c.GetZone(), Zone.ElementPool);
                    }
                    checks.Add(new Check(lands.Count == 3, $"P0蛰伏 夹具：池 3 未横置地（实际 {lands.Count}）"));
                    if (lands.Count < 3) return;

                    var skillCard = HeroSkillSystem.ResolveSkillCard(core, p1);
                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "P0蛰伏");
                    var rows = lae.Actions
                        .Where(a => a.Type == TideActionType.HeroSkill && ReferenceEquals(a.Card, skillCard)).ToList();
                    // v22 S2a（2026-11-26）macro（默认）：蛰伏=可变数量计划 → 1 条选项提交行
                    //（PickMode=1/Targets=null/[10]=-1）；OpenAndAutoComplete=全选 3 未横置池地（不 Apply）。
                    checks.Add(new Check(rows.Count == 1 && rows[0].PickMode == 1 && rows[0].PickPlan != null
                        && rows[0].Targets == null && FeatureOf(lae, rows[0], 10) == -1f && FeatureOf(lae, rows[0], 20) == 1f,
                        $"P0蛰伏 macro 期望 1 选项行（PickMode=1/Targets=null/[10]=-1 携计划），实际 {rows.Count} 行"));
                    try
                    {
                        var optFinal = TargetPickGate.OpenAndAutoComplete(core, p1, rows[0], null);
                        TargetPickGate.ConsumeParked();
                        checks.Add(new Check(optFinal.Targets != null && optFinal.Targets.Count == 3
                            && !TargetPickGate.HasPending,
                            "P0蛰伏 macro OpenAndAutoComplete：可变档全选 3 地、收口清闸 ✓（v22 S2a）"));
                    }
                    finally { if (TargetPickGate.HasPending) TargetPickGate.Reset(); }
                    var savedPicks = LegalActionEnumerator.PicksMode;
                    LegalActionEnumerator.PicksMode = "step";
                    lae.Enumerate(core, p1);
                    rows = lae.Actions
                        .Where(a => a.Type == TideActionType.HeroSkill && ReferenceEquals(a.Card, skillCard)).ToList();
                    log.AppendLine($"[P0蛰伏] step HeroSkill 行数={rows.Count} :: "
                        + string.Join(" ; ", rows.Select(r => "[" + NameOf(r.Targets[0]) + "]").ToArray()));
                    checks.Add(new Check(rows.Count == 3
                            && rows.All(r => r.Targets != null && r.Targets.Count == 1 && r.PickPlan != null
                                && FeatureOf(lae, r, 10) == -1f)
                            && rows.All(r => FeatureOf(lae, r, 12) == 2f && FeatureOf(lae, r, 13) == 0f),
                        "P0蛰伏 期望 3 行首步单选（[10]=-1 开放步数）首目标=元素池"));

                    // 应用（A6）：闸拾 2 张（OrderDormancy 共享序前 2 = 旧 prefix-2 同集）→ 提交行收口
                    var final = DriveVariablePick(core, p1, rows[0], 2, checks, "P0蛰伏");
                    var ok = final.Targets != null && LegalActionEnumerator.Apply(core, p1, final);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    var pooled = core.ElementPool.GetPooledCards(p1);
                    int tappedLayers = pooled.Count(pc => pc != null && pc.IsTapped && pc.DormancyLayers == 1);
                    int untouched = pooled.Count(pc => pc != null && !pc.IsTapped && pc.DormancyLayers == 0);
                    log.AppendLine($"[P0蛰伏] 应用 k=2：ok={ok} 横置+1层={tappedLayers} 未动={untouched} 技能横置={skillCard.IsTapped()}");
                    checks.Add(new Check(ok && tappedLayers == 2 && untouched == 1 && skillCard.IsTapped(),
                        "P0蛰伏 应用 k=2：恰 2 张横置+各 1 层、第 3 张不动、技能横置"));
                    LegalActionEnumerator.PicksMode = savedPicks; // v22：还原进入时的拾取模式
                }
                finally { }
            }
        }

        // ======================================== ⑥ P1 移动/宣言交互行（2026-11-19 v0.3） ========================================

        /// <summary>P1 v0.3（docs/AI动作空间_移动与宣言_规格_v0.3.md §6.2/6.3/6.4）：移动选格 +
        /// 宣言卡名进 LAE 动作空间（InteractionParams 透传）。移动盘面=训练·疾行者（MoveUnit 主动）：
        /// 行=单位×合法空格、特征 [14]/[15]=格坐标、应用后单位实际落格、满盘 0 行、SimpleAI 端
        /// PickMoveCell 默认首格；宣言盘面=训练·强夺/窃取（对手手牌/牌库已展示卡名）与训练·检索
        ///（己方牌库去重名）：行=候选名、[16] 候选序号互异、应用后命中迁移、无展示 0 行、
        /// 手牌/牌库候选互不混区、SimpleAI 端候选空=不发动。</summary>
        private static void RunMoveDeclareScenarios(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var runner = catalog.FirstOrDefault(c => IsName(c, "训练·疾行者"));   // MoveUnit 主动（BA66529D）
            var seize = catalog.FirstOrDefault(c => IsName(c, "训练·强夺"));      // DeclareHand（对手手牌已展示）
            var steal = catalog.FirstOrDefault(c => IsName(c, "训练·窃取"));      // DeclareDeck（对手牌库已展示）
            var search = catalog.FirstOrDefault(c => IsName(c, "训练·检索"));     // SearchDeck（己方牌库去重名）
            checks.Add(new Check(runner != null && seize != null && steal != null && search != null,
                "训练·疾行者/强夺/窃取/检索 在卡池（P1 场景前提）"));
            if (runner == null || seize == null || steal == null || search == null) return;

            RunMoveScenario(catalog, log, checks, runner);
            RunDeclareScenario(catalog, log, checks, seize, steal);
            RunSearchScenario(catalog, log, checks, search);
        }

        /// <summary>移动盘面：疾行者（己方战场，钉格）+若干填充单位；LAE Activate 行=单位×合法空格。</summary>
        private static void RunMoveScenario(List<CardData> catalog, StringBuilder log, List<Check> checks, CardData runner)
        {
            var unitData = ByName(catalog, "教学·2"); // 填充单位（兼移动目标候选）
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 2; i++) deck1.Add(runner);
            for (int i = 0; i < 10; i++) deck1.Add(unitData); // 满盘场景的填充材
            var deck2 = new List<CardData>();
            for (int i = 0; i < 6; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = false; core.Player2.IsAI = false;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                GameBoard.MoveUnitRules.Attach(board); // P1：移动原子棋盘装配（BattleController/AiDuelRunner 同款）
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）

                    // 场上：疾行者钉在首格（含 CanActivate 主动口）
                    var r0 = FindAndMoveByName(zm, p1, "训练·疾行者", Zone.Battlefield);
                    var first = GameBoard.BoardLayout.UnitCells(0)[0];
                    board.PinCard(r0, first.x, first.z);
                    checks.Add(new Check(r0 != null, "P1移动 夹具：疾行者上field钉格"));

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "P1移动");
                    var rows = lae.Actions
                        .Where(a => a.Type == TideActionType.Activate && ReferenceEquals(a.Card, r0)).ToList();
                    var legal = GameBoard.MoveUnitRules.LegalDestinations(r0);
                    string D(TideAction a) => $"({a.Interaction?.MoveX},{a.Interaction?.MoveZ})";
                    log.AppendLine($"[P1移动] Activate 行数={rows.Count}（合法空格 {legal.Count}）:: "
                        + string.Join(" ; ", rows.Select(D).ToArray()));

                    checks.Add(new Check(rows.Count == legal.Count,
                        $"P1移动 行数=合法空格数（{rows.Count} 行 vs {legal.Count} 格）"));
                    if (rows.Count == 0) return; // 行缺失已计 FAIL——后续应用断言无对象，防 default(struct) NRE
                    checks.Add(new Check(rows.All(r => r.Interaction != null && r.Interaction.HasMoveCell
                            && legal.Any(c => c.x == r.Interaction.MoveX && c.z == r.Interaction.MoveZ)
                            && FeatureOf(lae, r, 14) == r.Interaction.MoveX
                            && FeatureOf(lae, r, 15) == r.Interaction.MoveZ
                            && FeatureOf(lae, r, 16) == -1f),
                        "P1移动 全行 [14]/[15]=格坐标、[16]=-1（非宣言行）"));

                    // 应用：选末行（非首格）→ 单位实际落格
                    var pick = rows[rows.Count - 1];
                    var ok = LegalActionEnumerator.Apply(core, p1, pick);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    bool moved = board.TryGetCell(r0, out int nx, out int nz)
                                 && nx == pick.Interaction.MoveX && nz == pick.Interaction.MoveZ;
                    log.AppendLine($"[P1移动] 应用格=({pick.Interaction.MoveX},{pick.Interaction.MoveZ}) → 实际=({nx},{nz}) ok={ok}");
                    checks.Add(new Check(ok && moved, "P1移动 应用行后单位实际落格（Interaction 透传 → MoveUnitHandler）"));
                    r0.Untap(); // 应用横置了源卡——满盘/反射段用第二张前先复原首张可用性

                    // SimpleAI 端：TryBuildInteraction（反射）默认首格——须在满盘 setup 前有空格
                    var ai = new SimpleAI();
                    var mi = typeof(SimpleAI).GetMethod("TryBuildInteraction",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    var r0cells = GameBoard.MoveUnitRules.LegalDestinations(r0);
                    object[] args = { core, p1, r0, CardEffectConverter.ConvertAll(runner.Effects, runner.ID).First(),
                        new List<Entity> { r0 }, null };
                    bool aiMove = (bool)mi.Invoke(ai, args);
                    var aiInter = args[5] as InteractionParams; // out 参在末位（第 6 参）
                    checks.Add(new Check(r0cells.Count > 0 && aiMove && aiInter != null
                            && aiInter.MoveX == r0cells[0].x && aiInter.MoveZ == r0cells[0].z,
                        $"SimpleAI PickMoveCell 默认首格（{aiInter?.MoveX},{aiInter?.MoveZ}）"));

                    // 满盘：9 单位区全占 → 0 行
                    var fillers = new List<Card>();
                    foreach (var c in zm.GetCards(p1, Zone.Deck).Concat(zm.GetCards(p1, Zone.Hand))
                                 .Where(c => IsName(c, "教学·2")))
                    {
                        if (fillers.Count >= 8) break;
                        fillers.Add(c);
                    }
                    foreach (var c in fillers)
                    {
                        zm.MoveCard(c, p1, c.GetZone(), Zone.Battlefield);
                        foreach (var cell in GameBoard.BoardLayout.UnitCells(0))
                            if (board.CardAt(cell.x, cell.z) == null) { board.PinCard(c, cell.x, cell.z); break; }
                    }
                    // 疾行者已在声明后横置——重开一局满盘太重，直接对第二张疾行者验
                    var r1 = FindAndMoveByName(zm, p1, "训练·疾行者", Zone.Battlefield);
                    foreach (var cell in GameBoard.BoardLayout.UnitCells(0))
                        if (board.CardAt(cell.x, cell.z) == null) { board.PinCard(r1, cell.x, cell.z); break; }
                    var lae2 = new LegalActionEnumerator();
                    lae2.Enumerate(core, p1);
                    var rowsFull = lae2.Actions
                        .Where(a => a.Type == TideActionType.Activate && ReferenceEquals(a.Card, r1)).ToList();
                    log.AppendLine($"[P1移动] 满盘（单位区 {GameBoard.BoardLayout.UnitCells(0).Count} 格全占）行数={rowsFull.Count}");
                    checks.Add(new Check(rowsFull.Count == 0, "P1移动 无空格 → 0 行（不发动，不白付）"));

                }
                finally
                {
                    GameBoard.MoveUnitRules.Detach();
                }
            }
        }

        /// <summary>宣言盘面：强夺（对手手牌已展示）/窃取（对手牌库已展示）——候选不混区、命中迁移、空集 0 行。</summary>
        private static void RunDeclareScenario(List<CardData> catalog, StringBuilder log, List<Check> checks,
            CardData seize, CardData steal)
        {
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 3; i++) deck1.Add(seize);
            for (int i = 0; i < 3; i++) deck1.Add(steal);
            for (int i = 0; i < 4; i++) deck1.Add(ByName(catalog, EnemyCName)); // 填充
            var deck2 = new List<CardData>();
            for (int i = 0; i < 6; i++) deck2.Add(ByName(catalog, EnemyBName)); // 对面手牌/牌库素材（教学·3）
            for (int i = 0; i < 6; i++) deck2.Add(ByName(catalog, EnemyAName)); // 火灵·攻（牌库展示样本）
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            var p2 = core.Player2;
            p1.IsAI = true; p2.IsAI = true; // 镜像 ②：cast 声明后 DrainStack 自动收敛（非 AI 等人响应停摆）
            using (var board = new GameBoard.BoardState(core, p1, p2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）

                    var handSeize = FindAndMoveByName(zm, p1, seize.CardName, Zone.Hand);
                    var handSteal = FindAndMoveByName(zm, p1, steal.CardName, Zone.Hand); // 窃取留手（PlayCard 只扫手牌）
                    // 盘面 A：对手手牌样本——取**已在手**的卡（p2 手牌满 7 时 MoveCard 入手会触发
                    // 手牌上限把新卡直接除外——「对手回合超 7 入除外」规则，夹具须避开）
                    var p2Hand = zm.GetCards(p2, Zone.Hand);
                    var handCard = p2Hand.FirstOrDefault(c => IsName(c, EnemyBName)); // 教学·3——与牌库样本异名
                    var handName = handCard != null ? NameOf(handCard) : "?";
                    var deckCard = TakeByName(zm, p2, EnemyAName, Zone.Deck);                  // 盘面 C：对手牌库
                    checks.Add(new Check(handCard != null && deckCard != null,
                        $"P1宣言 夹具：对手手牌/牌库样本就位（{handCard != null}{deckCard != null}）"));
                    if (handCard == null || deckCard == null) return;
                    CardCore.Attribute.RevealRules.Reveal(handCard, null); // 手牌展示 → 强夺候选
                    CardCore.Attribute.RevealRules.Reveal(deckCard, null); // 牌库展示 → 窃取候选

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "P1宣言");
                    // 按卡名过滤：枚举器对同 ID 卡按签名去重只留首实例行，ReferenceEquals(移库实例) 会假阴性
                    var seizeRows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, seize.CardName)).ToList();
                    var stealRows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, steal.CardName)).ToList();
                    log.AppendLine($"[P1宣言] 强夺行={seizeRows.Count}（名={string.Join("/", seizeRows.Select(r => r.Interaction?.DeclaredName).ToArray())}）"
                        + $" 窃取行={stealRows.Count}（名={string.Join("/", stealRows.Select(r => r.Interaction?.DeclaredName).ToArray())}）");

                    // 2026-12-04 用户定案：强夺/窃取只取 RevealedNameMemory 见过的对手该区名字中
                    // 分数最高的一名（不再用预组常见名/公开区名）；检索仍按己方牌库去重名多行。
                    var seizeAtom = CardEffectConverter.ConvertAll(seize.Effects, seize.ID)
                        .SelectMany(d => d.Effects).FirstOrDefault(a => a != null && a.Type == AtomicEffectType.DeclareHand);
                    var stealAtom = CardEffectConverter.ConvertAll(steal.Effects, steal.ID)
                        .SelectMany(d => d.Effects).FirstOrDefault(a => a != null && a.Type == AtomicEffectType.DeclareDeck);
                    var wantSeize = DeclarationCandidates.For(core, p1, seizeAtom);
                    var wantSteal = DeclarationCandidates.For(core, p1, stealAtom);
                    bool SeizeNamesOk() => seizeRows.Select(r => r.Interaction?.DeclaredName).SequenceEqual(wantSeize);
                    bool StealNamesOk() => stealRows.Select(r => r.Interaction?.DeclaredName).SequenceEqual(wantSteal);
                    checks.Add(new Check(seizeRows.Count == wantSeize.Count && SeizeNamesOk()
                            && seizeRows.All(r => FeatureOf(lae, r, 14) == -1f && FeatureOf(lae, r, 15) == -1f),
                        $"盘面A 强夺行=候选数 {wantSeize.Count}、逐名一行、[14]/[15]=-1（信念批次 候选口径）"));
                    checks.Add(new Check(stealRows.Count == wantSteal.Count && StealNamesOk(),
                        $"盘面C 窃取行=候选数 {wantSteal.Count}、逐名一行（信念批次 候选口径）"));
                    if (seizeRows.Count == 0 || stealRows.Count == 0) return; // 行缺失已 FAIL——应用断言防越界

                    // 应用「已展示手牌名」行 → 命中迁移（信念批次：不再是空宣言空转）
                    var seizeHit = seizeRows.FirstOrDefault(r => r.Interaction?.DeclaredName == handName);
                    var ok = seizeHit.Interaction != null && LegalActionEnumerator.Apply(core, p1, seizeHit);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    bool stolen = zm.IsCardInZone(handCard, p1, Zone.Hand) && !zm.IsCardInZone(handCard, p2, Zone.Hand);
                    log.AppendLine($"[P1宣言] 强夺应用（名={handName}）：命中迁移={stolen} ok={ok}");
                    checks.Add(new Check(ok && stolen,
                        "盘面A 强夺「已展示手牌名」行应用=命中迁移：该卡到施放方手牌"));

                    // 盘面 B：已展示实例被强夺离开原区后，仍以「见过的名字」兜底一行（不猜新名；
                    // 分数极低但保证效果可发动——用户 2026-12-04 口径「收益少一点没关系」）
                    var lae2 = new LegalActionEnumerator();
                    lae2.Enumerate(core, p1);
                    var seizeRows2 = lae2.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, seize.CardName)).ToList();
                    string seenName2 = seizeRows2.Count > 0 ? seizeRows2[0].Interaction?.DeclaredName : null;
                    log.AppendLine($"[P1宣言] 已展示实例离开后 → 强夺行={seizeRows2.Count}（名={seenName2}）");
                    checks.Add(new Check(seizeRows2.Count == 1
                            && seizeRows2[0].Interaction?.DeclaredName == handName,
                        "盘面B 已展示名实例离开 → 仍以见过的名字兜底一行（不猜未见过名）"));

                    // 应用「已展示牌库名」行 → 命中迁移（信念批次：逐名一行后不再是空转）
                    var deckName = NameOf(deckCard);
                    var stealHit = stealRows.FirstOrDefault(r => r.Interaction?.DeclaredName == deckName);
                    var ok2 = stealHit.Interaction != null && LegalActionEnumerator.Apply(core, p1, stealHit);
                    drain = 0;
                    while (ok2 && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    bool stolenDeck = zm.IsCardInZone(deckCard, p1, Zone.Hand);
                    log.AppendLine($"[P1宣言] 窃取应用（名={deckName}）：牌库卡入手={stolenDeck} ok={ok2}");
                    checks.Add(new Check(ok2 && stolenDeck,
                        "盘面C 窃取「已展示牌库名」行应用=命中迁移：该卡入手"));

                    // SimpleAI：空宣言路径不再「候选空=不发动」——旧断言随候选枚举一起删除（2026-12-01）。
                }
                finally { }
            }
        }

        /// <summary>检索盘面（2026-11-29 空宣言口径）：LAE 恒 1 行 DeclaredName=null、[16]=-1；
        /// 应用=空转（牌库张数不变）。候选计算仅作日志对照，不再参与断言。</summary>
        private static void RunSearchScenario(List<CardData> catalog, StringBuilder log, List<Check> checks, CardData search)
        {
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 3; i++) deck1.Add(search);
            for (int i = 0; i < 5; i++) deck1.Add(ByName(catalog, LandName));
            for (int i = 0; i < 3; i++) deck1.Add(ByName(catalog, OwnBigName));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true; // 镜像 ②：cast 声明后 DrainStack 自动收敛
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）
                    var handCard = FindAndMoveByName(zm, p1, search.CardName, Zone.Hand);

                    // 期望候选=己方牌库去重名（DeclarationCandidates 单源镜像）
                    var def = CardEffectConverter.ConvertAll(search.Effects, search.ID).First();
                    var atom = def.Effects.FirstOrDefault(a => a != null && a.Type == AtomicEffectType.SearchDeck);
                    var want = DeclarationCandidates.For(core, p1, atom);

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    var rows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, search.CardName)).ToList(); // 按名过滤（同 ID 去重只留首实例）
                    var gotNames = rows.Select(r => r.Interaction?.DeclaredName).ToList();
                    log.AppendLine($"[P1检索] 行数={rows.Count}（候选对照 {want.Count}）:: {string.Join("/", gotNames.ToArray())}");
                    // 信念批次（2026-12-04 隐藏信息闭环）：检索恢复「每候选一行」——行数=己方牌库去重名，
                    // [16]=序号；应用某候选名 → 该名卡从牌库入手（不再是空宣言空转）。
                    checks.Add(new Check(rows.Count == want.Count && gotNames.SequenceEqual(want)
                            && rows.All(r => r.Interaction != null && r.Interaction.DeclaredIndex >= 0),
                        $"盘面D 检索行={want.Count}、逐名一行、[16]=序号（信念批次 候选口径）"));
                    if (rows.Count == 0) { checks.Add(new Check(false, "盘面D 检索 0 行（夹具）")); return; }

                    int deckBefore = zm.GetCards(p1, Zone.Deck).Count;
                    int handBefore = zm.GetCards(p1, Zone.Hand).Count;
                    var ok = LegalActionEnumerator.Apply(core, p1, rows[0]);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    int deckAfter = zm.GetCards(p1, Zone.Deck).Count;
                    int handAfter = zm.GetCards(p1, Zone.Hand).Count;
                    log.AppendLine($"[P1检索] 应用「{gotNames[0]}」行：牌库 {deckBefore}→{deckAfter} "
                        + $"手牌 {handBefore}→{handAfter} ok={ok}");
                    checks.Add(new Check(ok && deckAfter == deckBefore - 1 && handAfter >= handBefore,
                        "盘面D 检索候选名行应用=命中迁移：牌库 −1、该卡入手"));
                }
                finally { }
            }
        }


        // ======================================== ⑦⑧⑨ P2/P3 专项（2026-11-19 反馈追补） ========================================

        /// <summary>⑦ P2 落格专项：空场生物 PlayCard 行=空格数（9）、特征 [17]=UnitCells 下标互异、
        /// 应用指定格→单位实际落该格；占格递减；满区 0 行；法术行恒 -1。</summary>
        private static void RunPlacementScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var unitData = ByName(catalog, "教学·2");
            var spellData = ByName(catalog, "训练·检索");
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 6; i++) deck1.Add(unitData);
            for (int i = 0; i < 4; i++) deck1.Add(spellData); // 10 张：抽 8 后 deck 恒余 2（检索候选保底）
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                GameBoard.MoveUnitRules.Attach(board);
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）
                    // 先取检索（拿走 deck 至多 1 张→候选仍非空）；unit **只从手牌取**（开抽 8 张必有，
                    // 不再动 deck）——否则两次 Find 会把 deck（10-8=2 张）抽干→检索候选空集 0 行（夹具坑×2）
                    var spell = FindAndMoveByName(zm, p1, spellData.CardName, Zone.Hand);
                    var unit = TakeByName(zm, p1, "教学·2", Zone.Hand);

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "P2落格");
                    var unitRows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, "教学·2")).ToList();
                    var spellRows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, spellData.CardName)).ToList();
                    var unitCells = GameBoard.BoardLayout.UnitCells(0);
                    log.AppendLine("[P2落格] 生物行=" + unitRows.Count + " cells="
                        + string.Join(",", unitRows.Select(r => r.PlacementCell).OrderBy(x => x).ToArray())
                        + " 法术行=" + spellRows.Count + "（[17]=" + string.Join(",", spellRows.Select(r => r.PlacementCell).ToArray()) + "）");
                    checks.Add(new Check(unitRows.Count == unitCells.Count,
                        $"⑦空场生物行=空格数（{unitRows.Count} vs {unitCells.Count}）"));
                    checks.Add(new Check(unitRows.Select(r => r.PlacementCell).OrderBy(x => x)
                            .SequenceEqual(Enumerable.Range(0, unitCells.Count))
                            && unitRows.All(r => FeatureOf(lae, r, 17) == r.PlacementCell),
                        "⑦全行 [17]=0..9 互异且特征一致"));
                    bool coordMatch = unitRows.All(r =>
                    {
                        var cell = unitCells[r.PlacementCell];
                        return board.CardAt(cell.x, cell.z) == null; // 行格=当前空格
                    });
                    checks.Add(new Check(coordMatch, "⑦行内格下标与 UnitCells 坐标一致（均空格）"));
                    checks.Add(new Check(spellRows.Count > 0 && spellRows.All(r => r.PlacementCell == -1
                            && FeatureOf(lae, r, 17) == -1f),
                        $"⑦法术行 [17] 恒 -1（{spellRows.Count} 行=宣言候选数，deck 保底非空）"));

                    var pick = unitRows.FirstOrDefault(r => r.PlacementCell == 8);
                    var want = unitCells[8];
                    var ok = LegalActionEnumerator.Apply(core, p1, pick);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    // 落格断言用 pick.Card（上场的是去重保留行实例；unit 变量可能是另一同名实例→假阴性）
                    bool landed = board.TryGetCell(pick.Card, out int ux, out int uz) && ux == want.x && uz == want.z;
                    log.AppendLine($"[P2落格] 应用 cell8({want.x},{want.z}) → 实际=({ux},{uz}) ok={ok}");
                    checks.Add(new Check(ok && landed, "⑦应用 [17]=8 行 → 单位落 UnitCells[8]（声明后 Pin 生效）"));

                    // 占三格（已落 1 + 上两单位）→ 行=6
                    var fill1 = FindAndMoveByName(zm, p1, "教学·2", Zone.Battlefield);
                    var fill2 = FindAndMoveByName(zm, p1, "教学·2", Zone.Battlefield);
                    foreach (var c2 in new[] { fill1, fill2 })
                        foreach (var cell in unitCells)
                            if (board.CardAt(cell.x, cell.z) == null) { board.PinCard(c2, cell.x, cell.z); break; }
                    var lae2 = new LegalActionEnumerator();
                    lae2.Enumerate(core, p1);
                    var rows2 = lae2.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, "教学·2")).ToList();
                    log.AppendLine($"[P2落格] 占三格后行={rows2.Count}");
                    checks.Add(new Check(rows2.Count == unitCells.Count - 3,
                        $"⑦占三格后行={rows2.Count}（期望 {unitCells.Count - 3}）"));

                    // 满区：按容量填满（v25 起 10 格）→ 0 行。用通用填充卡直达容量，
                    // 不依赖同名单位库存（旧夹具按 9 格凑 6 张 fillers，容量变化后必假红）。
                    var container = zm.GetZoneContainer(p1);
                    int needFill = ZoneManager.BattlefieldCapacityPerPlayer - container.GetCount(Zone.Battlefield);
                    for (int i = 0; i < needFill; i++)
                    {
                        var filler = new Card { ID = "VERIFY_FILLER" };
                        filler.SetController(p1);
                        container.Add(filler, Zone.Battlefield);
                        foreach (var cell in unitCells)
                            if (board.CardAt(cell.x, cell.z) == null) { board.PinCard(filler, cell.x, cell.z); break; }
                    }
                    var lae3 = new LegalActionEnumerator();
                    lae3.Enumerate(core, p1);
                    var rows3 = lae3.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, "教学·2")).ToList();
                    log.AppendLine($"[P2落格] 满区行={rows3.Count}（填 {needFill} 张至容量 {ZoneManager.BattlefieldCapacityPerPlayer}）");
                    checks.Add(new Check(rows3.Count == 0, "⑦满区（容量全占）→ 0 行（不白付）"));
                }
                finally { GameBoard.MoveUnitRules.Detach(); }
            }
        }

        /// <summary>⑧ 弃牌专项（P3 2026-11-19 §4.1 建·A0 2026-11-24 逐张弃改版）：
        /// EnumerateDiscardChoices 每张手牌一行（Targets=1、特征 [10]=1）；停靠门
        /// Park→Snapshot→Complete 单卡链；**引擎真实 EndTurn 链**——9 张/上限 7 → 恰 2 个
        /// 连续弃牌步、每步只弃 1 张、终态 7 张（EnforceHandLimitAsync 有界循环的端到端验收）；
        /// 非模型座回落 RequestAsync 旧行为。</summary>
        private static void RunDiscardChoiceScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var unitData = ByName(catalog, "教学·2");
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 12; i++) deck1.Add(unitData);
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    var hand5 = new List<Card>();
                    while (hand5.Count < 5)
                    {
                        var c = TakeByName(zm, p1, "教学·2", Zone.Deck) ?? TakeByName(zm, p1, "教学·2", Zone.Hand);
                        if (c == null) break;
                        if (zm.IsCardInZone(c, p1, Zone.Deck)) zm.MoveCard(c, p1, Zone.Deck, Zone.Hand);
                        hand5.Add(c);
                    }
                    foreach (var extra in zm.GetCards(p1, Zone.Hand).Where(c => !hand5.Contains(c)).ToList())
                        zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                    checks.Add(new Check(hand5.Count == 5, $"⑧夹具：恰 5 张手牌（{hand5.Count}）"));
                    if (hand5.Count < 5) return;

                    // ── 1) 枚举器（A0 逐张弃）：每张手牌一行 ──
                    var lae = LegalActionEnumerator.EnumerateDiscardChoices(core, p1, hand5);
                    log.AppendLine($"[⑧弃牌] 5 张手牌 → 行={lae.Actions.Count}（每张一行）");
                    checks.Add(new Check(lae.Actions.Count == 5
                            && lae.Actions.All(r => r.Type == TideActionType.DiscardChoice && r.Targets.Count == 1)
                            && lae.Actions.Select(r => r.Targets[0]).Distinct().Count() == 5,
                        "⑧枚举：每张手牌一行（5 行/Targets=1/两两不同）"));
                    checks.Add(new Check(lae.Actions.All(r => FeatureOf(lae, r, 10) == 1f),
                        "⑧枚举：特征 [10]=1（单卡行）"));

                    // ── 2) 停靠门全链（逐张）：Park（剩余 over=2）→ Snapshot → 每张一行 →
                    //       Complete 单卡 → 手动镜像引擎余段入墓 ──
                    HandLimitDiscardGate.Reset();
                    HandLimitDiscardGate.Bind(p2 => ReferenceEquals(p2, p1));
                    var hand4 = hand5.Take(4).ToList();
                    foreach (var extra in hand5.Skip(4).ToList()) zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                    checks.Add(new Check(HandLimitDiscardGate.TryPark(p1, hand4, 2) && HandLimitDiscardGate.HasPending,
                        "⑧停靠门 TryPark（模型座）→ HasPending"));
                    var snap = HandLimitDiscardGate.Snapshot();
                    var laeD = LegalActionEnumerator.EnumerateDiscardChoices(core, p1, snap.cards);
                    var pickRow = laeD.Actions.FirstOrDefault(r => r.Targets.Contains(hand4[3]));
                    checks.Add(new Check(snap.player == p1 && snap.over == 2 && laeD.Actions.Count == 4,
                        $"⑧Snapshot（player/剩余over=2）→ 驱动侧枚举每张一行 4 行"));
                    var picked = pickRow.Targets.Cast<Card>().ToList();
                    HandLimitDiscardGate.Complete(picked);
                    foreach (var c2 in picked)
                        if (zm.IsCardInZone(c2, p1, Zone.Hand)) zm.MoveCard(c2, p1, Zone.Hand, Zone.Graveyard);
                    log.AppendLine($"[⑧弃牌] Complete(单卡)→释放={!HandLimitDiscardGate.HasPending} 入墓={picked.Count}");
                    checks.Add(new Check(!HandLimitDiscardGate.HasPending
                            && picked.All(c2 => zm.IsCardInZone(c2, p1, Zone.Graveyard)),
                        "⑧Complete 释放门 + 选中 1 张入墓（镜像余段）"));

                    // ── 3) 引擎真实链路（A0 核心验收）：手牌摆到 9 张（上限 7）→ EndTurn 回合末
                    //       EnforceHandLimitAsync 有界循环——每 Complete 1 张后仍超限会再挂起，
                    //       恰 2 个连续弃牌步、共弃 2 张、终态 7 张 ──
                    var hand9 = new List<Card>(zm.GetCards(p1, Zone.Hand));
                    while (hand9.Count < 9)
                    {
                        var c = TakeByName(zm, p1, "教学·2", Zone.Deck);
                        if (c == null) break;
                        zm.MoveCard(c, p1, Zone.Deck, Zone.Hand);
                        hand9.Add(c);
                    }
                    checks.Add(new Check(hand9.Count == 9, $"⑧引擎链夹具：恰 9 张手牌（{hand9.Count}）"));
                    int graveBefore = zm.GetCards(p1, Zone.Graveyard).Count;
                    int parks = 0;
                    if (hand9.Count == 9)
                    {
                        // 直接发 TurnEndEvent 走同一 OnTurnEnded 入口（EnforceHandLimitAsync 挂起点）：
                        // 不走 GameActions.EndTurn——窗①（End 相位响应窗）会**延发** TurnEndEvent 到
                        // 相位泵排干之后，同步验证器里永远等不到（驱动器由 AdvanceToDecision 泵，不受影响）
                        EventManager.Instance.Publish(new TurnEndEvent { TurnPlayer = p1 });
                        while (HandLimitDiscardGate.HasPending && parks < 8)
                        {
                            parks++;
                            var s2 = HandLimitDiscardGate.Snapshot();
                            var first = s2.cards[0]; // 模拟模型选第一行
                            HandLimitDiscardGate.Complete(new List<Card> { first }); // 内联余段：入墓+重算+必要时再挂
                        }
                    }
                    var handAfter = zm.GetCards(p1, Zone.Hand).Count;
                    var graveAfter = zm.GetCards(p1, Zone.Graveyard).Count;
                    log.AppendLine($"[⑧弃牌] EndTurn 链：parks={parks} 手牌 9→{handAfter} 墓地 +{graveAfter - graveBefore} 挂起余={HandLimitDiscardGate.HasPending}");
                    checks.Add(new Check(parks == 2 && handAfter == 7 && graveAfter - graveBefore == 2
                            && !HandLimitDiscardGate.HasPending,
                        $"⑧引擎逐张弃：9→7 恰 2 个连续弃牌步（parks={parks} 手牌={handAfter} 入墓={graveAfter - graveBefore}）"));

                    // ── 4) 非模型座回落 ──
                    HandLimitDiscardGate.Bind(null);
                    checks.Add(new Check(!HandLimitDiscardGate.TryPark(p1, zm.GetCards(p1, Zone.Hand), 1),
                        "⑧非模型座（未绑定）TryPark=false → 回落 RequestAsync 旧行为"));
                }
                finally { HandLimitDiscardGate.Reset(); HandLimitDiscardGate.Bind(null); }
            }
        }

        /// <summary>⑨ P3.2 预言专项（2026-12-04 二次定案）：类别改 C# 规则（ProphecyTypeMemory），
        /// LAE 只产 **1 行** Type:*（无观测时默认 Creature）、[16]=0、其余交互维 -1；
        /// 应用一行结算成功（AskDimensionAsync 读 DeclaredName 直通）。</summary>
        private static void RunProphecyScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var atom = Attribute.AtomicEffectTable.GetByType(AtomicEffectType.ProphecyNextCard);
            checks.Add(new Check(atom != null, "⑨原子表有 ProphecyNextCard 行"));
            if (atom == null) return;
            var fx = new CardEffectData
            {
                Id = "EFF_TMP_PROPHECY",
                DisplayName = "预言·探针",
                TriggerTiming = 19,
                ActivationType = 2,
                SelectionMode = 0,
                TargetCount = 1,
                Steps = new List<EffectStepData>
                {
                    new EffectStepData { kind = 0, atomic = new AtomicEffectEntry { refId = atom.HashId, count = 1 } },
                },
            };
            var tmp = new CardData
            {
                ID = "C_TMP_PROPHECY_PROBE", CardName = "探针·预言", Supertype = Cardtype.Spell,
                Effects = new List<CardEffectData> { fx },
            };

            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 4; i++) deck1.Add(tmp);
            for (int i = 0; i < 6; i++) deck1.Add(ByName(catalog, EnemyCName));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                try
                {
                    AdvanceToMainPhase(core, p1);
                    var zm = core.ZoneManager;
                    foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                        core.ElementPool.GetPool(p1).TempElements[color] += 10; // 夹具播种直写（2026-11-21 持有钳：AddMana 官方口余额封顶地牌上限——播种绕钳）
                    var handCard = FindAndMoveByName(zm, p1, tmp.CardName, Zone.Hand);

                    var lae = new LegalActionEnumerator();
                    lae.Enumerate(core, p1);
                    CheckZoneFeatures(lae, core, p1, checks, "⑨预言");
                    var rows = lae.Actions
                        .Where(a => a.Type == TideActionType.PlayCard && a.Card != null && IsName(a.Card, tmp.CardName)).ToList(); // 按名过滤（同 ID 去重只留首实例）
                    var names = rows.Select(r => r.Interaction?.DeclaredName).ToList();
                    log.AppendLine($"[⑨预言] 行={rows.Count} :: {string.Join("/", names.ToArray())}");
                    checks.Add(new Check(rows.Count == 1
                            && names[0] == "Type:Creature",
                        "⑨预言行=1、无观测默认 Type:Creature（C# 规则）"));
                    var idx16 = rows.Select(r => FeatureOf(lae, r, 16)).ToList();
                    checks.Add(new Check(idx16.Count == 1 && idx16[0] == 0f
                            && rows.All(r => FeatureOf(lae, r, 14) == -1f && FeatureOf(lae, r, 15) == -1f
                                && FeatureOf(lae, r, 17) == -1f),
                        "⑨特征 [16]=0、[14]/[15]/[17]=-1"));
                    checks.Add(new Check(rows.Select(r => r.Signature).Distinct().Count() == 1,
                        "⑨单行 Signature 自洽"));
                    if (rows.Count == 0) { checks.Add(new Check(false, "⑨预言 0 行（夹具）")); return; }

                    var pick = rows[0];
                    var ok = LegalActionEnumerator.Apply(core, p1, pick);
                    int drain = 0;
                    while (ok && !core.StackEngine.IsEmpty && drain++ < 10) GameActions.DrainStack(core);
                    log.AppendLine($"[⑨预言] 应用 Type:Creature：ok={ok} drains={drain}");
                    checks.Add(new Check(ok, "⑨应用预言行（AskDimensionAsync 读 DeclaredName 直通，无反问窗）"));
                }
                finally { }
            }
        }

        /// <summary>全行恒等式（v14 规格验收）：每行动作特征 [12]/[13] 与 TargetZoneGrouping
        /// 单源判定（首目标）逐行一致——三条既有场景各自枚举后调用。</summary>
        private static void CheckZoneFeatures(LegalActionEnumerator lae, GameCore core, Player me,
            List<Check> checks, string tag)
        {
            int nAction = TideObservation.NAction;
            int bad = 0; int total = 0;
            for (int k = 0; k < lae.Actions.Count; k++)
            {
                var a = lae.Actions[k];
                var first = a.Targets != null && a.Targets.Count > 0 ? a.Targets[0] : a.Target;
                float wantZone = first is Card tc ? TargetZoneGrouping.ZoneRankOf(tc.GetZone())
                    : first != null ? 0f : -1f;
                float wantSide = first != null ? TargetZoneGrouping.SideRankOf(first, me) : -1f;
                float gotZone = lae.Features[k * nAction + 12];
                float gotSide = lae.Features[k * nAction + 13];
                total++;
                if (gotZone != wantZone || gotSide != wantSide) bad++;
            }
            checks.Add(new Check(bad == 0,
                $"{tag}：全 {total} 行 [12]/[13] 与单源判定一致（坏 {bad} 行）"));
        }

        /// <summary>⑩ 放地行数判据（B1b，2026-11-26 S1/S2 收尾）——C8（v22 S2-1b）修复的常驻证据：
        /// 修复前放地行只差 [2]（同费同锁色），FoldEquivalentRows 把 N 张可当地手牌并成 1 行且恒取
        /// 手牌序第一张，模型对「烧哪张」没有选择权（C8 注实测：开折叠 17 行/放地 1 行 vs 关折叠
        /// 28 行/放地 4 行）。修复后 FeatureKeyExceptSource 对 PlayLand 并来源卡 ID——本场景把修复
        /// 变成判据：N 张**同费同色同名**（仅卡实例 ID 异，最严口径）手牌枚举一次：
        /// ① PlayLand 行数 == N；② 各行 [2]sourceIndex 两两互异且与 Action.SourceIndex 一致；
        /// ③ 来源卡实例互异（不塌缩到首张）；④ 关折叠口径行数一致（EquivalentFoldEnabled 反射
        /// 翻转对拍，finally 还原不污染后续场景）。</summary>
        private static void RunPlayLandRowCountScenario(StringBuilder log, List<Check> checks)
        {
            const int landCount = 4;
            var catalog = CardCatalog.LoadAll().ToList();
            var unitData = ByName(catalog, "教学·2");
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 12; i++) deck1.Add(unitData);
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, EnemyAName));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1));
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                AdvanceToMainPhase(core, p1);
                var zm = core.ZoneManager;
                // 手牌清空再摆恰 N 张同卡：同费同色同名（仅卡实例异）=修复前必折叠的最严口径
                foreach (var extra in zm.GetCards(p1, Zone.Hand).ToList())
                    zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                var hand = new List<Card>();
                for (int i = 0; i < landCount; i++)
                {
                    var c = TakeByName(zm, p1, "教学·2", Zone.Deck);
                    if (c == null) break;
                    zm.MoveCard(c, p1, Zone.Deck, Zone.Hand);
                    hand.Add(c);
                }
                checks.Add(new Check(hand.Count == landCount,
                    $"⑩夹具：恰 {landCount} 张手牌（{hand.Count}）"));
                if (hand.Count < landCount) return;
                // 口径前提：全部可当地且锁色候选唯一（多色卡每候选色一行——行数==N 只对单色候选成立）
                checks.Add(new Check(hand.All(c => ElementPoolSystem.CanPlaceAsLand(c))
                        && hand.All(c => ElementPoolSystem.GetLandColorChoices(c).Count == 1),
                    "⑩前提：N 张全可当地且锁色候选唯一（行数==N 的口径前提）"));

                // ① 开折叠（默认）枚举一次：PlayLand 行数 == 可当地张数
                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, p1);
                var landRows = lae.Actions.Where(a => a.Type == TideActionType.PlayLand).ToList();
                log.AppendLine($"[⑩放地] 手牌 {hand.Count} 张同卡可当地 → PlayLand 行={landRows.Count}");
                checks.Add(new Check(landRows.Count == landCount,
                    $"⑩PlayLand 行数==可当地张数（{landRows.Count} vs {landCount}——C8 修复判据）"));

                // ② 各行 [2]sourceIndex 指向互异手牌槽（修复前全行同键只留首张，[2] 恒手牌序第一张）
                checks.Add(new Check(landRows.Select(r => r.SourceIndex).Distinct().Count() == landCount
                        && landRows.All(r => r.SourceIndex >= 0 && FeatureOf(lae, r, 2) == r.SourceIndex),
                    "⑩各行 [2]sourceIndex 两两互异且与特征一致（逐卡可分=「烧哪张」可选）"));

                // ③ 来源卡实例互异——行不塌缩到手牌序第一张
                checks.Add(new Check(landRows.All(r => r.Card != null)
                        && landRows.Select(r => r.Card).Distinct().Count() == landCount,
                    "⑩行来源卡实例互异（修复前恒取第一张）"));

                // ④ 关折叠口径行数一致（EquivalentFoldEnabled 私有静态反射翻转——折叠开关注释
                //    明示「编辑器反射可翻转」惯例；finally 还原，不污染后续场景）
                var fld = typeof(LegalActionEnumerator).GetField("EquivalentFoldEnabled",
                    BindingFlags.NonPublic | BindingFlags.Static);
                if (fld == null)
                {
                    checks.Add(new Check(false, "⑩关折叠对拍：EquivalentFoldEnabled 字段不存在（LAE 改版须跟进）"));
                    return;
                }
                var savedFold = (bool)fld.GetValue(null);
                int rawLandRows = -1;
                try
                {
                    fld.SetValue(null, false);
                    var laeRaw = new LegalActionEnumerator();
                    laeRaw.Enumerate(core, p1);
                    rawLandRows = laeRaw.Actions.Count(a => a.Type == TideActionType.PlayLand);
                }
                finally { fld.SetValue(null, savedFold); }
                checks.Add(new Check(rawLandRows == landCount,
                    $"⑩关折叠口径行数一致（{rawLandRows} vs {landCount}）"));
            }
        }

        /// <summary>⑫ v24 P2（2026-12-01）OpenT4 option 端态（**先手形**整段——段形按座位分流，
        /// 先手=沃土#2→精灵→全献→归根→铺5→精灵×2（尽力）→沃土#3）。夹具：绿循环卡组+技能卡
        /// C_AC7FC01F（⑪ 同款）；钱包/曲线 ⑤ 式直写播种（GlobalTurnIndex=12→地牌上限 10、四色 +20
        /// ——把「多回合攒费」压进单回合执行，只验段形执行不验攒费）；手牌=7 精灵+2 沃土+1 归根。
        /// 断言：Apply=true；沃土打光（#2/#3 都离手）；归根入墓；铺地 ≥5；场精灵 ≥1。
        /// （后手形与先手形同构异序——铺到 6/7 的地数断言依赖池曲线细节，先手形已覆盖全部图元：
        /// PlayByName/ Sacrifice(-1)/ LayLandsTo/ 归根回收，后手形不再重复夹具。）</summary>
        private static void RunV24GreenT4Scenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 9; i++) deck1.Add(ByName(catalog, "小精灵"));
            for (int i = 0; i < 9; i++) deck1.Add(ByName(catalog, "沃土"));
            for (int i = 0; i < 8; i++) deck1.Add(ByName(catalog, "归根"));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, "教学·2"));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                skillCardId1: "C_AC7FC01F");
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                AdvanceToMainPhase(core, p1);
                var zm = core.ZoneManager;
                foreach (var extra in zm.GetCards(p1, Zone.Hand).ToList())
                    zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                for (int i = 0; i < 7; i++) { var c = TakeByName(zm, p1, "小精灵", Zone.Deck); if (c == null) break; zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); }
                for (int i = 0; i < 2; i++) { var c = TakeByName(zm, p1, "沃土", Zone.Deck); if (c == null) break; zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); }
                { var c = TakeByName(zm, p1, "归根", Zone.Deck); if (c != null) zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); }
                checks.Add(new Check(GreenPlan.HandCopies(core, p1, "小精灵") == 7
                        && GreenPlan.HandCopies(core, p1, "沃土") == 2
                        && GreenPlan.HandCopies(core, p1, "归根") == 1,
                    $"⑫夹具：手牌 7 精灵+2 沃土+1 归根（实际 {GreenPlan.HandCopies(core, p1, "小精灵")}"
                    + $"/{GreenPlan.HandCopies(core, p1, "沃土")}/{GreenPlan.HandCopies(core, p1, "归根")}）"));
                // ⑤ 式播种：曲线推到 cap=10 + 四色钱包 +20（绕持有钳直写）
                core.ElementPool.GetPool(p1).GlobalTurnIndex = 12;
                foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                    core.ElementPool.GetPool(p1).TempElements[color] += 20;

                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, p1);
                TideAction? openT4 = null;
                foreach (var a in lae.Actions)
                    if (a.Type == TideActionType.GreenCycle && a.ModeIndex == 2) { openT4 = a; break; }
                checks.Add(new Check(openT4 != null, "⑫OpenT4 行在列（沃土+归根在手 → 先手形前置）"));
                bool t4Ok = openT4 != null && LegalActionEnumerator.Apply(core, p1, openT4.Value);
                bool retInGy = (zm.GetCards(p1, Zone.Graveyard) ?? new List<Card>())
                    .Any(c => c != null && GreenPlan.NameOf(c) == "归根");
                log.AppendLine($"[⑫OpenT4] ok={t4Ok} lastFail={GreenOptionExecutor.LastFail ?? "-"} "
                    + $"lands={GreenPlan.TotalLands(core, p1)} bfSpirits={GreenPlan.SpiritsOnField(core, p1)} "
                    + $"handB={GreenPlan.HandCopies(core, p1, "沃土")} retInGy={retInGy}");
                checks.Add(new Check(t4Ok
                        && GreenPlan.HandCopies(core, p1, "沃土") == 0
                        && retInGy
                        && GreenPlan.TotalLands(core, p1) >= 5
                        && GreenPlan.SpiritsOnField(core, p1) >= 1,
                    $"⑫OpenT4 端态：沃土打光/归根入墓/地≥5/场精灵≥1（实际 沃土手={GreenPlan.HandCopies(core, p1, "沃土")}"
                    + $" 地={GreenPlan.TotalLands(core, p1)} 场精灵={GreenPlan.SpiritsOnField(core, p1)} 归根墓={retInGy}）"));
            }
        }

        /// <summary>⑬ v24 P2（2026-12-01）Payoff option 端态：池阿格洛斯+1 池精灵 + 归根在手 + 钱包播种。
        /// 段形：献（SacrificeCap@T1 先手=2 → 池两张全献进墓）→ 归根（回收阿格洛斯+精灵）→ 重铺到
        /// LandTarget=11（受 cap=10 与可烧柴数约束；**手里唯一阿格洛斯被 key 保护不进池**——
        /// IsKeyForLandFold 最后一张口径）→ 阿格洛斯直接可付（灰10红2绿3，钱包足）→ 入场。
        /// 断言：Apply=true；AgrosOnField==1；手阿格洛斯==0；铺地 ≥8（10 精灵柴-keep2）。</summary>
        private static void RunV24GreenPayoffScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            // 精灵 14 只：手 10（keep2 → 8 柴）+ 池垫 1 + 开抽余量——首版只放 8 只致夹具断（池精灵取空）
            for (int i = 0; i < 14; i++) deck1.Add(ByName(catalog, "小精灵"));
            for (int i = 0; i < 2; i++) deck1.Add(ByName(catalog, "沃土"));
            for (int i = 0; i < 8; i++) deck1.Add(ByName(catalog, "归根"));
            for (int i = 0; i < 6; i++) deck1.Add(ByName(catalog, "系命者 阿格洛斯"));
            var deck2 = new List<CardData>();
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, "教学·2"));
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                skillCardId1: "C_AC7FC01F");
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                AdvanceToMainPhase(core, p1);
                var zm = core.ZoneManager;
                foreach (var extra in zm.GetCards(p1, Zone.Hand).ToList())
                    zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                for (int i = 0; i < 10; i++) { var c = TakeByName(zm, p1, "小精灵", Zone.Deck); if (c == null) break; zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); }
                { var c = TakeByName(zm, p1, "归根", Zone.Deck); if (c != null) zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); }
                // 池播种（⑤ 式直写）：阿格洛斯×1（锁绿）+ 精灵×1——Payoff 的「池/墓有阿格洛斯」材料
                var pool = core.ElementPool.GetPool(p1);
                var poolAgros = TakeByName(zm, p1, "系命者 阿格洛斯", Zone.Deck);
                var poolSpirit = TakeByName(zm, p1, "小精灵", Zone.Deck);
                int seeded = 0;
                if (poolAgros != null) { pool.PooledCards.Add(new PooledCard(poolAgros, ManaType.Green)); zm.MoveCard(poolAgros, p1, Zone.Deck, Zone.ElementPool); seeded++; }
                if (poolSpirit != null) { pool.PooledCards.Add(new PooledCard(poolSpirit, ManaType.Green)); zm.MoveCard(poolSpirit, p1, Zone.Deck, Zone.ElementPool); seeded++; }
                checks.Add(new Check(seeded == 2 && GreenPlan.HandCopies(core, p1, "归根") == 1
                        && GreenPlan.HandCopies(core, p1, "小精灵") == 10,
                    $"⑬夹具：手 10 精灵+1 归根、池阿格洛斯+精灵（实际 seed={seeded}）"));
                core.ElementPool.GetPool(p1).GlobalTurnIndex = 12;
                foreach (var color in new[] { ManaType.Red, ManaType.Green, ManaType.Blue, ManaType.Gray })
                    core.ElementPool.GetPool(p1).TempElements[color] += 20;

                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, p1);
                TideAction? payoff = null;
                foreach (var a in lae.Actions)
                    if (a.Type == TideActionType.GreenCycle && a.ModeIndex == 3) { payoff = a; break; }
                // 诊断：Payoff 三门（genel 行/池·墓阿格洛斯/可献材料）+ 全部 option 档
                bool genelFound = lae.Actions.Any(a => a.Type == TideActionType.PlayCard
                    && a.Card != null && GreenPlan.NameOf(a.Card) == "归根");
                log.AppendLine($"[⑬枚举] genel={genelFound} poolAgros={GreenPlan.HasPantherInPool(core, p1)} "
                    + $"gyAgros={GreenPlan.HasPantherInGrave(core, p1)} "
                    + $"opts=[{string.Join(",", lae.Actions.Where(a => a.Type == TideActionType.GreenCycle).Select(a => a.ModeIndex).ToArray())}] "
                    + $"lands={GreenPlan.TotalLands(core, p1)}");
                checks.Add(new Check(payoff != null, "⑬Payoff 行在列（池阿格洛斯+归根可付）"));
                bool pOk = payoff != null && LegalActionEnumerator.Apply(core, p1, payoff.Value);
                log.AppendLine($"[⑬Payoff] ok={pOk} lastFail={GreenOptionExecutor.LastFail ?? "-"} "
                    + $"agrosField={GreenPlan.AgrosOnField(core, p1)} lands={GreenPlan.TotalLands(core, p1)} "
                    + $"handAgros={GreenPlan.HandCopies(core, p1, "系命者 阿格洛斯")}");
                checks.Add(new Check(pOk
                        && GreenPlan.AgrosOnField(core, p1) == 1
                        && GreenPlan.HandCopies(core, p1, "系命者 阿格洛斯") == 0
                        && GreenPlan.TotalLands(core, p1) >= 8,
                    $"⑬Payoff 端态：阿格洛斯入场/手=0/重铺≥8（实际 场={GreenPlan.AgrosOnField(core, p1)}"
                    + $" 手={GreenPlan.HandCopies(core, p1, "系命者 阿格洛斯")} 地={GreenPlan.TotalLands(core, p1)}）"));
            }
        }

        private static float FeatureOf(LegalActionEnumerator lae, TideAction a, int slot)
            => lae.Features[lae.Actions.IndexOf(a) * TideObservation.NAction + slot];

        /// <summary>⑪ v24 P2（2026-12-01）绿座位专项：铺地折叠（非 key→每色 1 macro 行 / key 保留逐张行
        /// 且带 [8] 严重度）+ GreenCycle option 行（mode 1/2/3 前置与出行）+ 观测 g[100..107] 相位/缺口。
        /// 夹具：绿循环卡组（归根 8 册 ≥5）；T1 先手（tScale=1，keep 集=2 小精灵+1 沃土+1 归根），
        /// 手牌 = 6 小精灵（2 keep + 3+ 余册当柴）+ 1 沃土 + 1 归根；无阿格洛斯、池/场空。断言：
        /// ① 逐张铺地行只来自 keep 集（2 精灵+沃土+归根，各 1 行）；② [8]：归根=2（单册）、其余 key=1；
        /// ③ macro 行恰 1 条（柴=小精灵，绿单色；PickMode=3、Card=null、[8]=-1）；
        /// ④ option 行：OpenT2 在（StartupKeyReady）、OpenT4 在（先手形=沃土+归根）、Payoff 不在
        ///   （无池/墓阿格洛斯且归根 6 费付不出）、mode0 旧两步不在（无可献候选）；
        /// ⑤ g[102]=1（T2 相位）/g[105]=0、g[109]=4/5（keep 集 4 张）、g[107]=g[108]=1（0 可付→满缺口；v25 槽位 +2）；
        /// ⑥ macro 行 Apply：烧一张非 key 柴（手精灵 6→5、池地 0→1）；
        /// ⑦ OpenT2 Apply（先手 T1 形：精灵→献 1→精灵#2，沃土留手）：池地=1、场精灵=1、墓≥1、沃土在手。</summary>
        private static void RunV24GreenFoldScenario(StringBuilder log, List<Check> checks)
        {
            var catalog = CardCatalog.LoadAll().ToList();
            var core = GameCore.Instance;
            var deck1 = new List<CardData>();
            for (int i = 0; i < 9; i++) deck1.Add(ByName(catalog, "小精灵"));
            for (int i = 0; i < 9; i++) deck1.Add(ByName(catalog, "沃土"));
            for (int i = 0; i < 8; i++) deck1.Add(ByName(catalog, "归根"));
            var deck2 = new List<CardData>();
            // v24 注：敌方卡组内容与本场景断言无关，用「教学·2」自足——EnemyAName（火灵·攻）
            // 已随 2026-11-30 红预组火苗拆型从卡池删除，整套火灵夹具断裂属既有红（另行汇报）。
            for (int i = 0; i < 8; i++) deck2.Add(ByName(catalog, "教学·2"));
            // 绿技能=牺牲（与 ⑤ 场景同卡 C_AC7FC01F）——不挂技能卡则无 HeroSkill 行，
            // option 段的牺牲图元找不到行（sac:norow，首版夹具即踩此坑）。
            core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                skillCardId1: "C_AC7FC01F");
            var p1 = core.Player1;
            p1.IsAI = true; core.Player2.IsAI = true;
            using (var board = new GameBoard.BoardState(core, p1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat()))
            {
                board.EnableAutoResync();
                AdvanceToMainPhase(core, p1);
                var zm = core.ZoneManager;
                foreach (var extra in zm.GetCards(p1, Zone.Hand).ToList())
                    zm.MoveCard(extra, p1, Zone.Hand, Zone.Deck);
                int spirit = 0, bloom = 0, ret = 0;
                while (spirit < 6) { if (TakeByName(zm, p1, "小精灵", Zone.Deck) is { } c) { zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); spirit++; } else break; }
                while (bloom < 1) { if (TakeByName(zm, p1, "沃土", Zone.Deck) is { } c) { zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); bloom++; } else break; }
                while (ret < 1) { if (TakeByName(zm, p1, "归根", Zone.Deck) is { } c) { zm.MoveCard(c, p1, Zone.Deck, Zone.Hand); ret++; } else break; }
                checks.Add(new Check(spirit == 6 && bloom == 1 && ret == 1,
                    $"⑪夹具：手牌 6 小精灵 + 1 沃土 + 1 归根（实际 {spirit}/{bloom}/{ret}）"));
                if (spirit < 6 || bloom < 1 || ret < 1) return;

                var lae = new LegalActionEnumerator();
                lae.Enumerate(core, p1);
                var landRows = lae.Actions.Where(a => a.Type == TideActionType.PlayLand).ToList();
                var perCard = landRows.Where(r => r.PickMode != 3).ToList();
                var macro = landRows.Where(r => r.PickMode == 3).ToList();

                // ① 逐张行只来自 keep 集（2 精灵 + 沃土 + 归根；柴精灵无逐张行）
                checks.Add(new Check(perCard.Count == 4
                        && perCard.Count(r => GreenPlan.NameOf(r.Card) == "小精灵") == 2
                        && perCard.Count(r => GreenPlan.NameOf(r.Card) == "沃土") == 1
                        && perCard.Count(r => GreenPlan.NameOf(r.Card) == "归根") == 1,
                    $"⑪逐张铺地行=keep 集 4 张（2 精灵+沃土+归根；实际 {perCard.Count} 行）"));

                // ② [8] 严重度：归根单册=2（最小 key mask 保护对象）、其余 keep=1
                TideAction? genRow = null;
                foreach (var r in perCard)
                    if (GreenPlan.NameOf(r.Card) == "归根") { genRow = r; break; }
                checks.Add(new Check(genRow != null && FeatureOf(lae, genRow.Value, 8) == 2f
                        && perCard.Where(r => GreenPlan.NameOf(r.Card) != "归根").All(r => FeatureOf(lae, r, 8) == 1f),
                    "⑪[8] 严重度：归根=2（手里最后一张）、其余 keep=1"));

                // ③ macro 行：柴=小精灵（绿单色）→ 恰 1 条；Card=null、[2]=-1、[8]=-1
                checks.Add(new Check(macro.Count == 1
                        && macro.All(r => r.Card == null && r.SourceIndex == -1 && FeatureOf(lae, r, 8) == -1f),
                    $"⑪macro 铺地行恰 1 条（实际 {macro.Count}；Card=null/[2]=-1/[8]=-1）"));

                // ④ option 行：OpenT2/OpenT4 在、Payoff/mode0 不在
                var opts = lae.Actions.Where(a => a.Type == TideActionType.GreenCycle).ToList();
                checks.Add(new Check(
                    opts.Any(a => a.ModeIndex == 1) && opts.Any(a => a.ModeIndex == 2)
                    && !opts.Any(a => a.ModeIndex == 3) && !opts.Any(a => a.ModeIndex == 0),
                    $"⑪option 行：OpenT2 在、OpenT4 在、Payoff 不在、mode0 不在（实际档位 [{string.Join(",", opts.Select(a => a.ModeIndex).OrderBy(x => x))}]）"));

                // ⑤ 观测 g[100..107]（T1=tScale1→T2 相位；keep 4 张；0 可付→满缺口）
                var obs = TideObservation.Build(core, p1, false, board);
                checks.Add(new Check(Mathf.Approximately(obs.Globals[TideObservation.PlanPhaseStart], 1f)
                        && Mathf.Approximately(obs.Globals[TideObservation.PlanPhaseStart + 3], 0f)
                        && Mathf.Approximately(obs.Globals[TideObservation.KeepSizeSlot], 4f / 5f)
                        && Mathf.Approximately(obs.Globals[TideObservation.ReturnGapSlot], 1f)
                        && Mathf.Approximately(obs.Globals[TideObservation.PantherGapSlot], 1f),
                    $"⑪g[100..107]：T2 相位/keep=4/5/归根·阿格洛斯缺口=1（实际 "
                    + $"{obs.Globals[TideObservation.PlanPhaseStart]}/{obs.Globals[TideObservation.KeepSizeSlot]}"
                    + $"/{obs.Globals[TideObservation.ReturnGapSlot]}/{obs.Globals[TideObservation.PantherGapSlot]}）"));

                // ⑤b 总行数断言（v24 折叠口径）：逐张（keep 集）+ macro = 全部铺地行；柴（3 精灵）无逐张行
                checks.Add(new Check(landRows.Count == perCard.Count + macro.Count && landRows.Count == 5,
                    $"⑪铺地总行数=keep 4+macro 1（实际 {landRows.Count}={perCard.Count}+{macro.Count}）"));

                // ⑤c 折叠开关对拍（⑩ 同款反射翻转）：关折叠 → 全部可作地手牌逐张行（每色 1 行）——
                //    折叠只重排绿座位的行集，关掉即回到 v23 口径（行数=Σ GetLandColorChoices）。
                var fldV24 = typeof(LegalActionEnumerator).GetField("EquivalentFoldEnabled",
                    BindingFlags.NonPublic | BindingFlags.Static);
                int expectedOff = 0;
                foreach (var c in zm.GetCards(p1, Zone.Hand) ?? new List<Card>())
                    if (c != null && ElementPoolSystem.CanPlaceAsLand(c))
                        expectedOff += ElementPoolSystem.GetLandColorChoices(c).Count;
                int foldOffRows = -1;
                if (fldV24 != null)
                {
                    var savedFold = (bool)fldV24.GetValue(null);
                    try
                    {
                        fldV24.SetValue(null, false);
                        var laeOff = new LegalActionEnumerator();
                        laeOff.Enumerate(core, p1);
                        foldOffRows = laeOff.Actions.Count(a => a.Type == TideActionType.PlayLand);
                    }
                    finally { fldV24.SetValue(null, savedFold); }
                }
                checks.Add(new Check(foldOffRows == expectedOff && expectedOff >= 8,
                    $"⑪关折叠对拍：8 张全逐张（期望 {expectedOff}，实际 {foldOffRows}）——v23 口径回归面"));

                // ⑥ macro 行 Apply：烧一张非 key 柴（手精灵 6→5、池地 0→1）
                int spiritsBefore = GreenPlan.HandCopies(core, p1, "小精灵");
                bool macroOk = macro.Count == 1 && LegalActionEnumerator.Apply(core, p1, macro[0]);
                checks.Add(new Check(macroOk
                        && GreenPlan.HandCopies(core, p1, "小精灵") == spiritsBefore - 1
                        && GreenPlan.TotalLands(core, p1) == 1,
                    $"⑪macro Apply：烧 1 张非 key 柴（精灵 {spiritsBefore}→{GreenPlan.HandCopies(core, p1, "小精灵")}、池地 {GreenPlan.TotalLands(core, p1)}）"));

                // ⑦ OpenT2 Apply（先手 T1 形：精灵→献 1→精灵#2；沃土留手）
                var lae2 = new LegalActionEnumerator();
                lae2.Enumerate(core, p1);
                TideAction? openT2 = null;
                foreach (var a in lae2.Actions)
                    if (a.Type == TideActionType.GreenCycle && a.ModeIndex == 1) { openT2 = a; break; }
                bool t2Ok = openT2 != null && LegalActionEnumerator.Apply(core, p1, openT2.Value);
                log.AppendLine($"[⑪OpenT2] ok={t2Ok} lastFail={GreenOptionExecutor.LastFail ?? "-"}");
                checks.Add(new Check(t2Ok
                        && GreenPlan.TotalLands(core, p1) == 1
                        && GreenPlan.SpiritsOnField(core, p1) == 1
                        && GreenPlan.GyCount(core, p1) >= 1
                        && GreenPlan.HandCopies(core, p1, "沃土") == 1,
                    $"⑪OpenT2 Apply：池地=1/场精灵=1/墓≥1/沃土留手（实际 {GreenPlan.TotalLands(core, p1)}"
                    + $"/{GreenPlan.SpiritsOnField(core, p1)}/{GreenPlan.GyCount(core, p1)}/{GreenPlan.HandCopies(core, p1, "沃土")}）"));
            }
        }

        // ======================================== 夹具辅助 ========================================

        private static void AdvanceToMainPhase(GameCore core, Player p1)
        {
            int guard = 0;
            while (guard++ < 20 && (core.TurnEngine.CurrentPhase == null || core.TurnEngine.CurrentPhase.Phase != PhaseType.Main))
            {
                var ph = core.TurnEngine.CurrentPhase == null ? PhaseType.Standby : core.TurnEngine.CurrentPhase.Phase;
                if (ph == PhaseType.Standby) GameActions.SkipElementPool(core, core.TurnEngine.TurnPlayer);
                else core.TurnEngine.CheckPhaseTransition();
            }
        }

        private static CardData ByName(List<CardData> catalog, string name)
            => catalog.FirstOrDefault(c => IsName(c, name))
               ?? throw new InvalidOperationException($"卡池找不到「{name}」（教学池卡名变更？验证器夹具须跟进）");

        private static bool IsName(CardData c, string name)
            => c != null && c.CardName == name;

        private static bool IsName(Card c, string name)
            => c is IHasName n && n.CardName == name;

        /// <summary>诱敌夹具卡合成（2026-11-06）：诱敌卡（C_AC7E3467，卡级蓝抽卡代价×红效果=④同色
        /// 违规）已删出教学池——本验证改从教学效果库取条目合成：效果 88C651B8（Multiple·count=2·
        /// 两敌弹回）保留在库专供本夹具，形态断言口径不变；「对方抽1」代价行 2026-11-08 效果级化
        /// 改挂该效果 Costs（主动行=法术施放净费账单——对局行为前提等价）。ToGraph 不回填
        /// header.Steps，手动接 graph.steps（同 EffectLibrarySerializer.DeriveAnchorCost 口径）。
        /// 效果内容若改动换号，按显示名兜底。</summary>
        private static CardData LureFixture()
        {
            var graphs = EffectLibrarySerializer.LoadAll(tutorial: true);
            var g = graphs.FirstOrDefault(x => x != null && x.id == "88C651B8")
                 ?? graphs.FirstOrDefault(x => x?.header != null
                      && x.header.DisplayName == "将两个对方单位弹回手牌");
            if (g?.header == null)
                throw new InvalidOperationException(
                    "教学效果库缺诱敌夹具条目（id=88C651B8 / 将两个对方单位弹回手牌）——卡已删，效果条目须保留");
            g.header.Steps = g.steps != null && g.steps.Count > 0 ? g.steps : null;
            g.header.Costs = new List<CostEntry>
            {
                new CostEntry
                {
                    CostType = (int)CostType.Payload,
                    payloads = new List<AtomicEffectEntry>
                    {
                        new AtomicEffectEntry { refId = "03c85bc4", domain = "对方牌库:卡", value = 1 },
                    },
                },
            };
            return new CardData
            {
                ID = "C_LURE_FIXTURE",
                CardName = LureName,
                Supertype = Cardtype.Spell,
                Effects = new List<CardEffectData> { g.header },
            };
        }

        /// <summary>按卡名在牌库/手牌找到首张并移到目标区（已在目标区=幂等直返；找不到返回 null）。</summary>
        private static Card FindAndMoveByName(ZoneManager zm, Player owner, string name, Zone to)
        {
            Card found = zm.GetCards(owner, Zone.Deck).FirstOrDefault(c => IsName(c, name))
                         ?? zm.GetCards(owner, Zone.Hand).FirstOrDefault(c => IsName(c, name));
            if (found == null) return null;
            var from = zm.IsCardInZone(found, owner, Zone.Hand) ? Zone.Hand : Zone.Deck;
            if (from != to) zm.MoveCard(found, owner, from, to);
            return found;
        }

        private static string NameOf(Entity e)
            => e is Player p ? (p.Name ?? (ReferenceEquals(p, GameCore.Instance.Player1) ? "己方角色" : "对方角色"))
             : (e as IHasName)?.CardName ?? "?";
    }
}
