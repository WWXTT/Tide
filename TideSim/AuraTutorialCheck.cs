using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SynergyUI;

namespace TideSim
{
    /// <summary>
    /// 原教学四·光环课（auto_effects，2026-12-13 建；2026-12-15 新五课制移出课序，配置保留）配置与引擎回归：
    /// · 结构校验：TutorialConfigAutoEffects.json 装载（本地 DTO 镜像——不引 UI 侧 TutorialScript/TutorialGuide）、
    ///   16 步 / 2 换场 / 3 段盘面 / completeOnConfirm 收尾、全部引用卡 id 在卡表、
    ///   guide 攻击步 attacker/target 与出牌步 card 落在所属段、aiScript 2 回合的 attacker/target 可解析。
    /// · 数据对账：新卡（号令手/号令旗手/木桩/离散仪典台）、复用的火苗与新效果（离散仪典）的表行——
    ///   id=C_+HashCard、hash 列、costList=EnsureCost 现推导值；效果 id/hash=HashEffect、
    ///   锚价=现推导值（费用只认推导，不认手填）。
    /// · 出牌费用钉子（2026-12-13 连接光环开放生物载体：生物连接光环条目照常计价——号令手由 0 费变 1 红）：
    ///   段0 玩家无地牌，号令手推导费由 scenario.player.bank 预置临时元素支付，断言「bank ≥ 号令手推导费」。
    /// · 走查教训两条钉在数据层（本探针直驱引擎、不经人类响应窗与表现层闸，测不出，只能由配置形状保证）：
    ///   ① 玩家单位一律不带守卫（guardAbility）——对手在 AI 回合攻击时，场上只要有一只能守卫，游戏就给
    ///     玩家开守卫响应窗（速度 1 档、无倒计时），不点「不连锁」就一直停，玩家若守卫则后续文案失真；
    ///   ② 号令手/号令旗手/木桩不能主动攻击（attackAbility=false）——留空的攻击步放行任意己方生物，
    ///     1/1 的旗手能打的话引导照样推进而木桩打不碎；attackAbility 只管主动宣言，挨打仍按攻击力反击。
    /// · 引擎断言：三段逐段重开（TutorialScenarioSeeder 静默注入同口径），按引导步/aiScript 直驱
    ///   GameActions.PlayCard/DeclareAttack/EndTurn（回合间补 TurnEngine.CheckPhaseTransition 泵）——
    ///   教案文案里的每个读数（4/2、一击打碎、2 点抬成 3、8 点压成 5、同名闸拒因、载体碎即失效）在此钉死。
    /// · 文案依据补测（内存构造探针卡，不入表）：无光环时 2 点打不掉 0/4、关键词光环授予与断链。
    ///   属性降低（范围光环的另一表现）只留读数不断言——引擎对负生命光环条目的既有缺口已于 2026-12-13 修复
    ///   （LinkAuraSystem.InvalidateCache 原先按「原始上限 + 加成」裁原始生命，负加成多裁一次：满血 4/4 归零、
    ///   3/5 读数 1/1；现裁剪线=原始上限，回归断言在 CardPipelineVerifier 4c-2 段），读数已是正确值；
    ///   演示与断言仍待补进本课（届时把「只留读数」改成断言）。
    /// 用法：dotnet run --project TideSim -- --aura-scenario
    /// </summary>
    internal static class AuraTutorialCheck
    {
        private const string CourseId = "auto_effects";

        // 新卡/新效果（TutorialCards / TutorialEffects 表行）
        private const string HeraldId = "C_26857410";   // 教学·号令手：1/1，箭头 Down，攻击 +2
        private const string FlagId = "C_D9F27342";     // 教学·号令旗手：1/1，箭头 Down+LowerRight，攻击 +2
        private const string DummyId = "C_1D08219A";    // 教学·木桩：0/4
        private const string AltarId = "C_FA74FB85";    // 教学·离散仪典台：结界 5 耐久，登场=离散仪典
        private const string RitualFxId = "192F85E9";   // 效果·离散仪典（原子 c752bd98，规则短名 DamageCap）
        // 玩家侧白板 2/2（TutorialCards 表行）——2026-12-13 起用预组红套的【火苗】：原为课内新增的
        // 「教学·白板2/2」，与火苗功能完全重复（E2E 牌库查重① 红），用户定案删白板卡、留预组那一张。
        // **必须不带守卫**（2026-12-13 Play 走查实测）：最初复用「教学生物·7」（guardAbility=true）——对手 3/3 攻击
        // 号令手时游戏照常给玩家开守卫响应窗（BattleDecisionHub 速度 1 档、无倒计时）：不点「不连锁」就一直停，
        // 玩家若守卫则号令手不死、后续文案全部失真。本探针直驱引擎不经人类响应窗测不出，故钉在数据层。
        private const string White22Id = "C_138CE290";  // 火苗：2/2，无守卫，无效果（纯白板）
        // 复用的既有教学卡
        private const string White33Id = "C_BA6BE8EC";  // 教学·白板3/3甲
        private const string White88Id = "C_8C47525E";  // 教学生物·9：8/8

        private static int _fail;
        private static GameBoard.BoardState _board;
        private static readonly Dictionary<string, CardData> _cards = new Dictionary<string, CardData>();

        // BattleRevealDirector.Solo 认识的演出令牌（UI 侧类，TideSim 不编译——词表在此镜像，改 Solo 时同步）
        private static readonly HashSet<string> RevealVocabulary = new HashSet<string>
        {
            "scene", "board", "heroes", "props", "lands", "all", "hand", "units",
            "zone:role", "zone:activation", "zone:right", "zone:mid", "zone:p1-land",
        };

        // ===== 本地 DTO 镜像（TutorialConfigAutoEffects 私有 envelope；scenario 块 = 教学 TutorialScenario 同一数据类） =====

        private sealed class ConfigFile { public List<CourseDto> tutorials; }

        private sealed class CourseDto
        {
            public string id;
            public string name;
            public int rngSeed;
            public TutorialScenario scenario;
            public TutorialScenario skipScenario;
            public List<TutorialScenario> phaseScenarios;
            public List<StepDto> guide;
            public List<TurnDto> aiScript;
        }

        private sealed class StepDto
        {
            public string type;
            public string attacker;
            public string target;
            public string card;
            public string reveal;
            public string hint;
            public string audio;
            public bool completeOnConfirm;
            public bool waitTurnStart;
            public List<HighlightDto> highlight;
        }

        private sealed class HighlightDto { public string target; }

        private sealed class TurnDto { public int turn; public List<ActionDto> actions; }

        private sealed class ActionDto { public string type; public string card; public string attacker; public string target; public string targets; public string fallback; }

        private static void Assert(bool ok, string what)
        {
            Console.WriteLine($"    {(ok ? "✓" : "✗")} {what}");
            if (!ok) _fail++;
        }

        public static int Run()
        {
            CardCatalog.LoadAll();
            string path = FindRepoFile(Path.Combine("Assets", "Configs", "TutorialConfigAutoEffects.json"));
            if (path == null)
            {
                Console.WriteLine("✗ 找不到 Assets/Configs/TutorialConfigAutoEffects.json（从运行目录向上回溯无命中）");
                return 1;
            }
            CourseDto course;
            try
            {
                var file = JsonConvert.DeserializeObject<ConfigFile>(File.ReadAllText(path));
                course = file?.tutorials?.FirstOrDefault(t => t.id == CourseId);
            }
            catch (Exception e)
            {
                Console.WriteLine($"✗ TutorialConfigAutoEffects.json 解析失败：{e.Message}");
                return 1;
            }
            if (course == null)
            {
                Console.WriteLine($"✗ TutorialConfigAutoEffects.json 没有 {CourseId} 条目");
                return 1;
            }

            Console.WriteLine("【光环课回归】auto_effects（已移出五课序，配置保留）：结构校验 + 数据对账 + 3 段引擎断言");
            ValidateStructure(course);
            ValidateNewRows(course);

            var segments = BuildSegments(course);
            if (segments.Count < 3 || segments.Any(s => s == null))
            {
                Console.WriteLine("✗ 盘面不足三段——引擎断言中止");
                return 1;
            }
            // 段序：0 连接光环·箭头指向  1 连接光环·两支箭头  2 全局光环·仪典
            RunSeg0(course, segments[0]);
            RunSeg1(course, segments[1]);
            RunSeg2(course, segments[2]);
            Facts_KeywordAura();
            Facts_StatDownReadings();

            Console.WriteLine();
            Console.WriteLine(_fail == 0 ? "光环课回归：通过" : $"光环课回归：失败 {_fail} 项");
            return _fail == 0 ? 0 : 1;
        }

        // ======================================== 结构校验 ========================================

        private static void ValidateStructure(CourseDto course)
        {
            Console.WriteLine("  —— 结构校验");
            Assert(!string.IsNullOrEmpty(course.name), $"课名在位（{course.name}）");
            Assert(course.scenario != null && course.skipScenario != null, "scenario/skipScenario 在位");
            Assert(course.phaseScenarios != null && course.phaseScenarios.Count == 1,
                $"phaseScenarios=1（实际 {course.phaseScenarios?.Count ?? -1}）");
            Assert(course.guide != null && course.guide.Count == 16, $"guide 16 步（实际 {course.guide?.Count ?? -1}）");
            if (course.guide == null) return;
            int midCount = course.guide.Count(s => s?.reveal == "midTransition");
            Assert(midCount == 2, $"midTransition 换场步 2 个（实际 {midCount}）");
            var last = course.guide.LastOrDefault();
            Assert(last != null && last.type == "intro" && last.completeOnConfirm, "收尾步=intro+completeOnConfirm");
            Assert(course.guide.Count(s => s != null && s.completeOnConfirm) == 1, "completeOnConfirm 仅收尾一步");
            Assert(course.guide.Count(s => s != null && s.type == "end" && s.waitTurnStart) == 2, "end+waitTurnStart 2 步（段0/段2 各一）");
            Assert(course.guide.Count(s => s?.type == "play") == 2 && course.guide.Count(s => s?.type == "attack") == 2,
                "操作步=出牌 2（号令手/离散仪典台）+ 攻击 2");
            Assert(course.guide.All(s => s != null && !string.IsNullOrEmpty(s.hint)), "每步都有引导文案");
            Assert(course.guide.All(s => string.IsNullOrEmpty(s.audio)), "全程文字引导（配音未录——带 audio 的步为 0）");
            Assert(course.aiScript != null && course.aiScript.Select(t => t.turn).OrderBy(v => v).SequenceEqual(new[] { 1, 2 }),
                "aiScript 回合 1..2");
            Assert(course.rngSeed != 0, $"rngSeed 钉子非 0（{course.rngSeed}——复现局）");

            var segments = BuildSegments(course);
            Assert(segments.Count == 3 && segments.All(sc => sc != null && sc.FirstIsPlayer1 == true && sc.startTurn >= 1),
                "三段盘面齐全且起跳回合归 P1（操作步落在己方回合）");
            if (segments.Count != 3 || segments.Any(s => s == null)) return;

            // 引用卡 id 全在卡表
            var referenced = new HashSet<string>();
            foreach (var sc in segments)
            {
                CollectIds(sc.player, referenced);
                CollectIds(sc.ai, referenced);
            }
            foreach (var s in course.guide)
            {
                if (!string.IsNullOrEmpty(s?.attacker)) referenced.Add(s.attacker);
                if (!string.IsNullOrEmpty(s?.target) && s.target != "hero") referenced.Add(s.target);
                if (!string.IsNullOrEmpty(s?.card)) referenced.Add(s.card);
            }
            foreach (var t in course.aiScript ?? new List<TurnDto>())
                foreach (var a in t.actions ?? new List<ActionDto>())
                {
                    if (!string.IsNullOrEmpty(a?.card)) referenced.Add(a.card);
                    if (!string.IsNullOrEmpty(a?.attacker)) referenced.Add(a.attacker);
                    if (!string.IsNullOrEmpty(a?.target) && a.target != "hero") referenced.Add(a.target);
                    if (!string.IsNullOrEmpty(a?.fallback) && a.fallback != "hero") referenced.Add(a.fallback);
                }
            var missing = referenced.Where(id => CardCatalog.GetById(BaseId(id)) == null).ToList();
            Assert(missing.Count == 0, $"全部 {referenced.Count} 个引用卡 id 在卡表（缺失：{string.Join(",", missing)}）");

            // guide 操作步落段（引导闸=实例 id 精确匹配：TutorialGuide.GateAttack/GatePlay）：
            // 攻击步 attacker 可空（宽松=任意己方生物）或 ∈所属段 P1 units；target=hero 或 ∈所属段 P2 units。
            // 出牌步 card 可空（宽松=任意，引擎费用闸兜底）或 ∈所属段 P1 手牌。
            // 防呆：同模板多实例在场/在手时步规格必须留空——精确 id 只认首张，玩家点另一张会被闸拒，
            // 且拒因文案里两个名字相同（「引导要求用【教学生物·7】攻击（【教学生物·7】现在不可操作）」）。
            int bad = 0, twin = 0;
            for (int i = 0; i < course.guide.Count; i++)
            {
                var s = course.guide[i];
                if (s == null || (s.type != "attack" && s.type != "play")) continue;
                int seg = SegmentOfStep(course, i);
                bool attack = s.type == "attack";
                var mine = attack
                    ? segments[seg].player.units.Select(u => u.card).ToList()
                    : (segments[seg].player.hand ?? new List<string>());
                var theirs = segments[seg].ai.units.Select(u => u.card).ToHashSet();
                if (!mine.Any()) bad++;
                if (attack && !(s.target == "hero" || theirs.Contains(BaseId(s.target)))) bad++;
                string key = attack ? s.attacker : s.card;
                if (string.IsNullOrEmpty(key)) continue; // 宽松步
                if (!mine.Contains(BaseId(key))) bad++;
                if (mine.Count(id => id == BaseId(key)) >= 2) twin++;
            }
            Assert(bad == 0, $"guide 攻击步/出牌步全部落段（异常 {bad} 处）");
            Assert(twin == 0, $"多实例同名卡的步规格一律留空走宽松（违例 {twin} 处——精确 id 会被另一张卡住）");

            // aiScript（ScriptedAi 口径：attacker/target/fallback 均按实例 id 精确匹配，首选目标解析不到才用 fallback）：
            // 回合→段映射（turn1→段0 白板3/3甲→号令手〔玩家本段刚打出的卡〕；turn2→段2 教学生物·9→离散仪典台）。
            // 目标若指向玩家手牌里将被打出的卡：该模板在手几张，{target,fallback} 就得盖住几张——
            // 玩家先出哪张实例（首张裸 id / 第 2 张 #2）剧本都得打得到。
            var turnSeg = new Dictionary<int, int> { { 1, 0 }, { 2, 2 } };
            int badAi = 0;
            foreach (var t in course.aiScript ?? new List<TurnDto>())
            {
                if (!turnSeg.TryGetValue(t.turn, out var seg)) { badAi++; continue; }
                var aiUnits = InstanceIdsOf(segments[seg].ai, onlyKind: "unit").ToHashSet();
                var p1Units = InstanceIdsOf(segments[seg].player, onlyKind: "unit").ToHashSet();
                var p1Hand = InstanceIdsOf(segments[seg].player, onlyKind: "hand");
                foreach (var a in t.actions ?? new List<ActionDto>())
                {
                    if (a?.type != "attack") { badAi++; continue; }
                    if (!aiUnits.Contains(a.attacker)) badAi++;
                    if (p1Units.Contains(a.target)) continue;
                    var handCopies = p1Hand.Where(id => id == BaseId(a.target)).ToList();
                    if (handCopies.Count == 0) { badAi++; continue; }
                    var cover = new HashSet<string> { a.target };
                    if (!string.IsNullOrEmpty(a.fallback)) cover.Add(a.fallback);
                    if (!handCopies.All(cover.Contains)) badAi++;
                }
            }
            Assert(badAi == 0, "aiScript 两条攻击按实例 id 可解析，手牌目标的双实例被 target+fallback 盖住（异常 " + badAi + " 处）");

            // 介绍段演出闸（BattleRevealDirector.BeginIntroReveal）：guide 以 intro 开头=首步即上闸——
            // 手牌扇/单位/角色柱默认闸住，须由步骤 reveal 令牌放出；只配 midTransition 的话首段全程
            // 看不到手牌、点不到单位（到换场步才 End 全恢复）。本课首段就要看手牌出牌：首步 reveal
            // 必须放出 hand+units（前置 heroes,all=角色柱与整块盘面一并放全）。
            var firstReveal = (course.guide[0].reveal ?? "").Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
            Assert(firstReveal.SequenceEqual(new[] { "heroes", "all", "units", "hand" }),
                $"首步 reveal=heroes,all,units,hand（实际 [{string.Join(",", firstReveal)}]）");
            var unknownReveal = course.guide.SelectMany(s => (s?.reveal ?? "").Split(',')).Select(t => t.Trim())
                .Where(t => t.Length > 0 && t != "midTransition" && !RevealVocabulary.Contains(t)).ToList();
            Assert(unknownReveal.Count == 0,
                $"全部 reveal 令牌在 BattleRevealDirector.Solo 词表内（未知：{string.Join(",", unknownReveal)}）");

            // 段0 落位引导：出牌步高亮格=号令手 Down 箭头唯一能指着 (2,1) 的己方单位格；
            // 紧挨着的 (2,2) 不被任何己方单位格的 Down 箭头指着——文案对「放对/放错」都成立
            var heraldStep = course.guide.FirstOrDefault(s => s?.type == "play" && BaseId(s.card) == HeraldId);
            string hlCell = heraldStep?.highlight?.FirstOrDefault()?.target;
            Assert(hlCell == "cell:3:2", $"号令手出牌步高亮落位格 cell:3:2（实际 {hlCell ?? "无"}）");
            Assert(DownArrowCellsHitting(2, 1).SequenceEqual(new[] { (3, 2) }),
                "Down 箭头能指着 (2,1) 的己方单位格只有 (3,2)");
            Assert(DownArrowCellsHitting(2, 2).Count == 0, "没有任何己方单位格的 Down 箭头指着 (2,2)——紧挨着的那只永不被指");
        }

        /// <summary>己方单位格里，Down（SW）箭头正好指着 (tx,tz) 的格子集合（BoardMath.Neighbor 同口径）。</summary>
        private static List<(int, int)> DownArrowCellsHitting(int tx, int tz)
            => GameBoard.BoardLayout.UnitCells(0)
                .Where(c => GameBoard.BoardMath.Neighbor(c.x, c.z, GameBoard.BoardDirection.SW) == (tx, tz))
                .ToList();

        // ======================================== 数据对账（新卡/新效果表行） ========================================

        private static void ValidateNewRows(CourseDto course)
        {
            Console.WriteLine("  —— 数据对账（id/费用只认推导）");
            string cardsPath = FindRepoFile(Path.Combine("Assets", "Data", "TutorialData", "TutorialCards.json"));
            string fxPath = FindRepoFile(Path.Combine("Assets", "Data", "TutorialData", "TutorialEffects.json"));
            Assert(cardsPath != null && fxPath != null, "教学卡表/教学效果表可读");
            if (cardsPath == null || fxPath == null) return;

            // 效果行：离散仪典——原子行=离散仪典表行、规则短名=DamageCap；id/hash=现算 HashEffect；锚价=现推导
            var fxRow = (JsonConvert.DeserializeObject<JObject>(File.ReadAllText(fxPath))?["items"] as JArray)
                ?.OfType<JObject>().FirstOrDefault(o => o.Value<string>("id") == RitualFxId);
            Assert(fxRow != null, $"效果表有 {RitualFxId} 行");
            var fxAtom = fxRow?["steps"]?.FirstOrDefault()?["atom"];
            Assert(fxAtom != null && fxAtom.Value<string>("refId") == "c752bd98"
                   && fxAtom.Value<string>("str") == RuleAuraComponents.DamageCap,
                "效果原子=离散仪典表行 c752bd98 + 规则短名 DamageCap（缺 str 引擎空转）");
            var atomRow = AtomicEffectTable.GetByHashId("c752bd98");
            Assert(atomRow != null && MountKindExtensions.ParseCsv(atomRow.MountKinds).Contains(MountKind.RuleAura),
                "原子表 c752bd98 行标「范围光环」位");
            var dto = EffectsLibrary.Get(RitualFxId);
            Assert(dto != null, "EffectsLibrary 合并视图能取到该效果（卡表 effectIds 可解析）");
            if (dto != null && fxRow != null)
            {
                var fx = EffectSlim.ToCardEffect(dto);
                var graph = new EffectGraphData(dto.name) { header = fx, steps = fx.Steps ?? new List<EffectStepData>() };
                string hashNow = ContentHasher.HashEffect(graph);
                Assert(hashNow == RitualFxId && fxRow.Value<string>("hash") == RitualFxId,
                    $"效果 id/hash=现算 HashEffect（现算 {hashNow}）");
                var def = CardEffectConverter.ConvertOne(fx, "AURA_CHECK");
                var anchor = def != null ? CostDerivationService.DeriveElementCosts(def, 0) : null;
                Assert(anchor != null && dto.cost != null && dto.cost.Count >= 1 && dto.cost[0] == anchor[ManaType.Gray]
                    && dto.cost.Skip(1).All(v => v == 0),
                    $"效果锚价=现推导值（表 {string.Join(",", dto.cost ?? new List<float>())} / 现推导 {anchor}）");
                Assert(fx.TriggerTiming == (int)TriggerTiming.OnPlay, "效果时点=登场（OnPlay）——载体入场即投放规则");
            }

            // 卡行：五张新卡——id=C_+HashCard、hash 列、costList=EnsureCost 现推导值
            var fileRows = (JsonConvert.DeserializeObject<JObject>(File.ReadAllText(cardsPath))?["cards"] as JArray)
                ?.OfType<JObject>().ToList() ?? new List<JObject>();
            var loaded = CardLoader.LoadCardsFromText(File.ReadAllText(cardsPath)) ?? new List<CardData>();
            foreach (var id in new[] { HeraldId, FlagId, DummyId, AltarId, White22Id })
            {
                var row = fileRows.FirstOrDefault(o => o.Value<string>("id") == id);
                var card = loaded.FirstOrDefault(c => c.ID == id);
                Assert(row != null && card != null, $"卡表有 {id} 行且装载成功");
                if (row == null || card == null) continue;
                card.ResetCache();
                CardCostService.EnsureCost(card);
                string hashNow = ContentHasher.HashCard(card);
                Assert(id == "C_" + hashNow && row.Value<string>("hash") == hashNow,
                    $"{card.CardName}：id=C_+HashCard 且 hash 列一致（现算 {hashNow}）");
                var fileCost = (row["costList"] as JArray)?.Select(v => (float)v).ToList() ?? new List<float>();
                string derived = $"{card.Cost[ManaType.Gray]},{card.Cost[ManaType.Red]},{card.Cost[ManaType.Blue]},{card.Cost[ManaType.Green]}";
                bool costOk = fileCost.Count == 4
                              && fileCost[0] == card.Cost[ManaType.Gray] && fileCost[1] == card.Cost[ManaType.Red]
                              && fileCost[2] == card.Cost[ManaType.Blue] && fileCost[3] == card.Cost[ManaType.Green];
                Assert(costOk, $"{card.CardName}：costList=现推导费用（表 [{string.Join(",", fileCost)}] / 现推导 [{derived}]）");
                var r = CardCostService.Derive(card);
                Console.WriteLine($"      [推导明细] {card.CardName} 费用 [{derived}]：S={r.S} K={r.K} E={r.EAnchor} D={r.DerivedTotal} 档位={r.DerivedTier}");
            }

            // 卡面内容与教案口径一致
            var herald = loaded.FirstOrDefault(c => c.ID == HeraldId);
            var flag = loaded.FirstOrDefault(c => c.ID == FlagId);
            var dummy = loaded.FirstOrDefault(c => c.ID == DummyId);
            var altar = loaded.FirstOrDefault(c => c.ID == AltarId);
            // 号令手/号令旗手/木桩一律不能主动攻击（attackAbility=false，不进哈希不进计价）：
            // · 段1 攻击步 attacker 留空=任意己方生物都能过引导闸——若号令旗手（1/1）能主动攻击，玩家拿它打木桩，
            //   引导同样在宣言瞬间推进，下一步「4 点一击打碎」就不成立；不能主动攻击则只有两只 4/2 能完成本步。
            // · attackAbility **只管能否主动宣言**：被攻击时照常按攻击力反击（实测号令手挨打仍让 3/3 掉 1 血）；
            //   木桩「不反击」实为「反击伤害=攻击力 0」。
            Assert(herald != null && herald.ArrowDirections == HexDirection.Down && herald.LinkAuras.Count == 1
                && herald.LinkAuras[0].stat == "Power" && herald.LinkAuras[0].value == 2 && herald.Power == 1 && herald.Life == 1
                && !herald.AttackAbility,
                "号令手=1/1、不能主动攻击、箭头 Down、光环条目「攻击 +2」");
            Assert(flag != null && flag.ArrowDirections == (HexDirection.Down | HexDirection.LowerRight)
                && flag.LinkAuras.Count == 1 && flag.LinkAuras[0].stat == "Power" && flag.LinkAuras[0].value == 2
                && !flag.AttackAbility,
                "号令旗手=不能主动攻击、箭头 Down+LowerRight、光环条目「攻击 +2」");
            Assert(dummy != null && dummy.Power == 0 && dummy.Life == 4 && !dummy.AttackAbility,
                "木桩=0/4、不能主动攻击（反击伤害=攻击力 0）");
            Assert(altar != null && altar.Supertype == Cardtype.Enchantment && altar.Durability == 5
                && altar.Effects.Count == 1 && altar.ArrowDirections == HexDirection.None,
                "离散仪典台=结界、5 耐久、挂 1 个登场效果、无箭头（全局光环不占箭头）");

            // 玩家单位不带守卫（走查教训）：三段里玩家场上的每一只都得 GuardAbility=false——对手在 AI 回合攻击
            // 玩家单位（turn1 打号令手、turn2 打仪典台），场上只要有一只能守卫，游戏就会给玩家开守卫响应窗
            //（速度 1 档、无倒计时）：不点「不连锁」就一直停，玩家若守卫则后续文案全部失真。
            // 带守卫的卡不得当本课的玩家单位（「教学生物·7」guardAbility=true 即反例）。
            int guarders = 0;
            foreach (var sc in BuildSegments(course))
                foreach (var u in sc.player.units ?? new List<TutorialUnitSpec>())
                {
                    var unit = CardCatalog.GetById(BaseId(u?.card));
                    if (unit != null && unit.GuardAbility) { guarders++; Console.WriteLine($"      [守卫单位] {unit.CardName}（{unit.ID}）guardAbility=true"); }
                }
            Assert(guarders == 0, $"三段玩家单位全部不带守卫（可守卫的单位 {guarders} 只——对手攻击时会弹玩家守卫询问）");
            var white22 = loaded.FirstOrDefault(c => c.ID == White22Id);
            Assert(white22 != null && white22.Power == 2 && white22.Life == 2 && white22.AttackAbility
                && !white22.GuardAbility && white22.ArrowDirections == HexDirection.None && white22.LinkAuras.Count == 0,
                "火苗（玩家侧白板）=2/2、能攻击、不带守卫、无箭头无光环（纯白板）");
        }

        // ======================================== 段引擎驱动 ========================================

        private static GameCore Start(CourseDto course, TutorialScenario sc)
        {
            var core = GameCore.Instance;
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
            var deck1 = TutorialScenario.DeckIdsOf(sc.player).Select(CardCatalog.GetById).ToList();
            var deck2 = TutorialScenario.DeckIdsOf(sc.ai).Select(CardCatalog.GetById).ToList();
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: course.rngSeed, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            AttachBoard(core);
            ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;
            TutorialScenarioSeeder.Apply(core, sc, _board);
            core.StartGame();
            return core;
        }

        private static void End(GameCore core)
        {
            AiStrategyRegistry.Clear();
            ResponseWindowService.AiResponder = null;
            TargetSelectionService.AiOrder = null;
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = null;
            DetachBoard();
        }

        // ---------- 段0：连接光环·箭头指向 ----------

        private static void RunSeg0(CourseDto course, TutorialScenario sc)
        {
            Console.WriteLine("  —— 段1 连接光环·箭头指向（玩家落位号令手：只有被 Down 箭头指着的 2/2 变 4/2；来源被打死即回落）");
            var core = Start(course, sc);
            try
            {
                var p1 = core.Player1; var p2 = core.Player2;
                var a = OnField(core, p1, White22Id);
                var b = OnField(core, p1, White22Id + "#2");
                Assert(a != null && b != null && Cell(a) == (2, 1) && Cell(b) == (2, 2),
                    $"两只 2/2 落 (2,1)/(2,2)（实际 {Cell(a)}/{Cell(b)}）");
                if (a == null || b == null) return;
                Assert(a.GetPower() == 2 && a.GetLife() == 2 && b.GetPower() == 2 && b.GetLife() == 2, "开局两只都是 2/2");

                // 出牌费用钉子（2026-12-13 连接光环开放生物载体——生物连接光环条目照常计价，号令手不再是 0 费）：
                // 段0 玩家无地牌，推导费须由 scenario.player.bank 预置的临时元素付得起（下标=ManaType 色序）。
                var heraldData = CardCatalog.GetById(HeraldId);
                bool bankOk = heraldData != null && sc.player.bank != null && sc.player.bank.Length >= 4;
                string bankZh = "[" + string.Join(",", sc.player.bank ?? new int[0]) + "]";
                string costZh = "n/a";
                if (heraldData != null)
                {
                    CardCostService.EnsureCost(heraldData);
                    costZh = string.Format("[{0},{1},{2},{3}]", heraldData.Cost[ManaType.Gray], heraldData.Cost[ManaType.Red],
                        heraldData.Cost[ManaType.Blue], heraldData.Cost[ManaType.Green]);
                    if (bankOk)
                        for (int i = 0; i < 4 && bankOk; i++) bankOk = sc.player.bank[i] >= heraldData.Cost[(ManaType)i];
                }
                Assert(bankOk, $"段0 bank 预置覆盖号令手推导费（bank {bankZh} / 费用 灰,红,蓝,绿 {costZh}）");

                // 出牌步（guide play：号令手 → 高亮格 cell:3:2 = 玩家所选落位）
                var playStep = course.guide.First(s => s?.type == "play" && BaseId(s.card) == HeraldId);
                var cell = ParseCellToken(playStep.highlight?.FirstOrDefault()?.target);
                Assert(Play(core, p1, playStep.card, cell.Item1, cell.Item2), $"打出【教学·号令手】到 ({cell.Item1},{cell.Item2})");
                var herald = OnFieldBase(core, p1, HeraldId);
                Assert(herald != null && Cell(herald) == (3, 2), $"号令手落位 (3,2)（实际 {Cell(herald)}）");
                Assert(a.GetPower() == 4 && a.GetLife() == 2,
                    $"被箭头指着的靠下那只：2/2 → 4/2（实际 {a.GetPower()}/{a.GetLife()}）");
                Assert(b.GetPower() == 2 && b.GetLife() == 2,
                    $"紧挨着号令手却没被箭头指着的靠上那只：仍是 2/2（实际 {b.GetPower()}/{b.GetLife()}）");
                Assert(herald == null || (herald.GetPower() == 1 && herald.GetLife() == 1), "号令手自己不吃自己的光环（仍 1/1）");

                // end+waitTurnStart：玩家结束回合 → AI turn1 白板3/3甲 打死号令手 → 玩家回合开始
                GameActions.EndTurn(core, p1);
                Pump(core);
                var aiLog = RunAiTurn(course, core, p2, 1);
                Assert(aiLog.Count > 0 && aiLog.All(l => l.EndsWith("=ok")), $"aiScript turn1 全量落地（{string.Join("; ", aiLog)}）");
                Assert(OnFieldBase(core, p1, HeraldId) == null, "号令手 1/1 被对面 3/3 打死离场");
                var ai33 = OnField(core, p2, White33Id);
                Assert(ai33 != null && ai33.GetLife() == 2,
                    $"attackAbility 只管主动宣言——号令手挨打时照常按攻击力反击 1 点：对面 3/3 剩 2（实际 {(ai33 != null ? ai33.GetLife().ToString() : "离场")}）");
                Assert(a.GetPower() == 2 && a.GetLife() == 2,
                    $"来源一离场：它指着的 2/2 立刻回落（实际 {a.GetPower()}/{a.GetLife()}）");
                Assert(b.GetPower() == 2, "另一只全程 2 点攻击");
            }
            finally { End(core); }

            // 放错格对照：号令手放别的空格时箭头没指着任何单位——两只都还是 2/2（文案「如果两只都没变…」成立）
            foreach (var (x, z) in new[] { (4, 2), (3, 1), (5, 2) })
            {
                var core2 = Start(course, sc);
                try
                {
                    var p1 = core2.Player1;
                    bool ok = Play(core2, p1, HeraldId, x, z);
                    var a2 = OnField(core2, p1, White22Id);
                    var b2 = OnField(core2, p1, White22Id + "#2");
                    Assert(ok && a2 != null && b2 != null && a2.GetPower() == 2 && b2.GetPower() == 2,
                        $"放错格对照：号令手放 ({x},{z})——箭头没指着任何单位，两只都还是 2/2（实际 {a2?.GetPower()}/{b2?.GetPower()}）");
                }
                finally { End(core2); }
            }
        }

        // ---------- 段1：连接光环·两支箭头 ----------

        private static void RunSeg1(CourseDto course, TutorialScenario sc)
        {
            Console.WriteLine("  —— 段2 连接光环·两支箭头（号令旗手同时照应两只 2/2；4/2 一击打碎 0/4 木桩）");
            var step = course.guide.First(s => s?.type == "attack" && BaseId(s.target) == DummyId);
            // 攻击步 attacker 留空=任意己方生物：两只 4/2 任一出手都得成立（各跑一遍）
            foreach (var attackerId in new[] { White22Id, White22Id + "#2" })
            {
                var core = Start(course, sc);
                try
                {
                    var p1 = core.Player1; var p2 = core.Player2;
                    var a = OnField(core, p1, White22Id);
                    var b = OnField(core, p1, White22Id + "#2");
                    var flag = OnField(core, p1, FlagId);
                    var dummy = OnFieldBase(core, p2, DummyId);
                    Assert(a != null && b != null && flag != null && dummy != null, "场面在位（两只 2/2 + 号令旗手；对面 0/4 木桩）");
                    if (a == null || b == null || flag == null || dummy == null) continue;
                    Assert(Cell(flag) == (3, 2) && Cell(a) == (2, 1) && Cell(b) == (3, 1),
                        $"号令旗手 (3,2)、两只 2/2 在其身前 (2,1)/(3,1)（实际 {Cell(flag)}/{Cell(a)}/{Cell(b)}）");
                    Assert(a.GetPower() == 4 && a.GetLife() == 2 && b.GetPower() == 4 && b.GetLife() == 2,
                        $"两支箭头各指一只：两只都是 4/2（实际 {a.GetPower()}/{a.GetLife()}、{b.GetPower()}/{b.GetLife()}）");

                    // guide 攻击步（attacker 留空=宽松；target 取自配置）：引擎闸只认声明者与目标。
                    // 留空后引导闸放行任意己方生物——号令旗手不能攻击，引擎资格闸把它拦下（本步只有两只 4/2 能完成）
                    Assert(string.IsNullOrEmpty(step.attacker), "guide 攻击步 attacker 留空（宽松：两只同名 4/2 任一可出手）");
                    bool flagCanAttack = GameActions.DeclareAttack(core, p1, flag, dummy, out var flagReason);
                    Assert(!flagCanAttack && OnFieldBase(core, p2, DummyId) != null && dummy.GetLife() == 4,
                        $"号令旗手不能攻击：引擎拒绝其宣言（{(flagCanAttack ? "宣言成功" : flagReason)}）——宽松攻击步只有 4/2 能完成");
                    Assert(Attack(core, p1, OnField(core, p1, attackerId), dummy),
                        $"用 {attackerId} 攻击 guide 目标 {step.target} 可执行");
                    Assert(OnFieldBase(core, p2, DummyId) == null, "4 点一击打碎 0/4 木桩");
                    var survivor = attackerId == White22Id ? a : b;
                    Assert(survivor.GetLife() == 2 && survivor.GetPower() == 4, "木桩不反击：出手那只 4/2 无伤存活");
                }
                finally { End(core); }
            }

            // 对照：没有号令旗手时同一只 2/2 打不掉木桩（文案「没有光环的话，2/2 得打两次」）
            var noAura = CloneWithoutFlag(sc);
            var core2 = Start(course, noAura);
            try
            {
                var p1 = core2.Player1; var p2 = core2.Player2;
                var a2 = OnField(core2, p1, White22Id);
                var dummy2 = OnFieldBase(core2, p2, DummyId);
                Assert(a2 != null && dummy2 != null, "对照场面在位（摘掉号令旗手）");
                if (a2 == null || dummy2 == null) return;
                int power = a2.GetPower();
                Assert(power == 2 && Attack(core2, p1, a2, dummy2), $"对照：没有光环时 2/2（攻击 {power}）攻击木桩");
                dummy2 = OnFieldBase(core2, p2, DummyId);
                Assert(dummy2 != null && dummy2.GetLife() == 2, $"2 点只打掉一半（木桩剩 {dummy2?.GetLife() ?? -1} 血）");
            }
            finally { End(core2); }
        }

        /// <summary>复制一份场面并摘掉号令旗手（不动配置对象——静默注入只读场面数据）。</summary>
        private static TutorialScenario CloneWithoutFlag(TutorialScenario sc)
        {
            var clone = JsonConvert.DeserializeObject<TutorialScenario>(JsonConvert.SerializeObject(sc));
            clone.player.units.RemoveAll(u => u != null && u.card == FlagId);
            return clone;
        }

        // ---------- 段2：全局光环·仪典 ----------

        private static void RunSeg2(CourseDto course, TutorialScenario sc)
        {
            Console.WriteLine("  —— 段3 全局光环·仪典（离散仪典台登场→伤害离散；同名闸；载体被打碎即失效）");
            var playStep = course.guide.First(s => s?.type == "play" && string.IsNullOrEmpty(s.card));
            // 玩家先出哪张实例都要走得通：首张（裸 id）或第 2 张（#2）。出第 2 张时在场的是 #2、
            // 裸 id 那张留在手里——剧本 AI 首选目标解析不到，靠 fallback 才打得到
            RunSeg2Variant(course, sc, playStep, AltarId);
            RunSeg2Variant(course, sc, playStep, AltarId + "#2");
        }

        private static void RunSeg2Variant(CourseDto course, TutorialScenario sc, StepDto playStep, string playedId)
        {
            string tag = playedId == AltarId ? "〔先出首张〕" : "〔先出第二张#2〕";
            var core = Start(course, sc);
            try
            {
                var p1 = core.Player1; var p2 = core.Player2;
                var a = OnField(core, p1, White22Id);
                var big = OnField(core, p2, White88Id);
                Assert(a != null && big != null, tag + " 场面在位（己方 2/2；对面 8/8）");
                if (a == null || big == null) return;
                Assert(!RuleAuraSystem.IsActive(RuleAuraComponents.DamageCap), tag + " 开局：离散仪典未生效");
                Assert(a.GetPower() == 2 && big.GetPower() == 8 && big.GetLife() == 8, tag + " 开局读数：2/2 对 8/8");
                Assert(string.IsNullOrEmpty(playStep.card), "guide 出牌步 card 留空（宽松：两张同名仪典台任一可出）");
                var handCopies = (core.ZoneManager.GetCards(p1, Zone.Hand) ?? new List<Card>())
                    .Where(c => c.ID.StartsWith(AltarId)).Select(c => c.ID).ToList();
                Assert(handCopies.Count == 2 && handCopies.Contains(AltarId) && handCopies.Contains(AltarId + "#2"),
                    tag + " 手牌两张仪典台的实例 id = 裸 id + #2（实际 " + string.Join(",", handCopies) + "）");

                var dmgLog = new List<string>();
                Action<DamageEvent> onDmg = ev => dmgLog.Add(
                    $"{(ev.Source as Card)?.ID ?? (ev.Source as Player)?.Name ?? "?"}→" +
                    $"{(ev.Target as Card)?.ID ?? (ev.Target as Player)?.Name ?? "?"} {ev.Amount}");
                EventManager.Instance.Subscribe(onDmg);
                try
                {
                    // 出牌步（guide play：离散仪典台——全局光环不看站位，落任意空格；打出玩家所选实例）
                    Assert(Play(core, p1, playedId, 1, 1), tag + " 打出【教学·离散仪典台】" + playedId + "（bank 预置 7 灰支付）");
                    var altar = OnField(core, p1, playedId);
                    Assert(RuleAuraSystem.IsActive(RuleAuraComponents.DamageCap), tag + " 仪典台一登场：离散仪典生效");
                    Assert(altar != null && altar.GetCounterCount("Durability") == 5, tag + " 仪典台入场自带耐久 5");
                    Assert(OnFieldBase(core, p1, AltarId) == altar, tag + " 场上仪典台恰一张");

                    // guide 攻击步：2/2 打 8/8
                    var step = course.guide.First(s => s?.type == "attack" && BaseId(s.target) == White88Id);
                    Assert(Attack(core, p1, OnFieldBase(core, p1, step.attacker), big),
                        tag + $" guide 攻击步可执行：{step.attacker} → {step.target}");
                    Console.WriteLine("      [伤害读数]" + tag + " " + string.Join(" | ", dmgLog));
                    Assert(dmgLog.Count == 2 && dmgLog[0].EndsWith(" 3") && dmgLog[1].EndsWith(" 5"),
                        tag + $" 2 点被抬成 3、8 点反击被压成 5（实际 {string.Join(" | ", dmgLog)}）");
                    Assert(big.GetLife() == 5, tag + $" 8/8 掉 3 点：8 → 5（实际 {big.GetLife()}）");
                    Assert(OnField(core, p1, White22Id) == null || !a.IsAlive, tag + " 2/2 吃 5 点反击阵亡");

                    // 同名闸：场上仪典生效时手里那张打不出（文案引号内即拒因原文）
                    string dupReason;
                    bool dupOk = Play(core, p1, BaseId(playedId), 2, 1, out dupReason);
                    Assert(!dupOk && dupReason == RuleAuraSystem.DuplicatePlayMessage,
                        tag + $" 手里那张离散仪典台被同名闸拒（实际：{(dupOk ? "打出成功" : dupReason)}）");
                    Assert(altar != null && OnFieldBase(core, p1, AltarId) == altar, tag + " 被拒的那张没上战场（场上仍是原来那张）");

                    // end+waitTurnStart：AI turn2 8/8 打仪典台（目标按实例 id 精确解析——#2 在场时走 fallback）
                    GameActions.EndTurn(core, p1);
                    Pump(core);
                    var aiLog = RunAiTurn(course, core, p2, 2);
                    Assert(aiLog.Count > 0 && aiLog.All(l => l.EndsWith("=ok")), tag + $" aiScript turn2 全量落地（{string.Join("; ", aiLog)}）");
                    Console.WriteLine("      [伤害读数]" + tag + " " + string.Join(" | ", dmgLog));
                    Assert(dmgLog.Count == 3 && dmgLog[2].StartsWith(White88Id + "→" + playedId + " 5"),
                        tag + $" 8/8 打的正是场上那张仪典台、伤害被离散成 5（实际 {dmgLog.LastOrDefault()}）");
                    Assert(OnFieldBase(core, p1, AltarId) == null, tag + " 8/8 一击（8 点被离散成 5）打碎 5 耐久仪典台");
                    Assert(!RuleAuraSystem.IsActive(RuleAuraComponents.DamageCap), tag + " 载体离场：离散仪典失效");
                }
                finally { EventManager.Instance.Unsubscribe(onDmg); }
            }
            finally { End(core); }
        }

        // ======================================== 文案依据补测（内存探针卡，不入表） ========================================

        private static void Facts_KeywordAura()
        {
            Console.WriteLine("  —— 关键词也能靠连接光环给（收尾文案「可以加属性，也可以给关键词」）");
            BuildProbeCards();
            var core = StartProbe(new TutorialScenario
            {
                startTurn = 10, firstPlayer = "P1",
                player = new TutorialSideState
                {
                    units = new List<TutorialUnitSpec> { U("P_WHITE22", 2, 1), U("P_KEYWORD", 3, 2) },
                    deck = new List<string> { "P_WHITE22" },
                },
                ai = new TutorialSideState
                {
                    units = new List<TutorialUnitSpec> { U("P_WHITE33", 3, 4) },
                    deck = new List<string> { "P_WHITE22" },
                },
            });
            try
            {
                var p1 = core.Player1; var p2 = core.Player2;
                var a = OnField(core, p1, "P_WHITE22");
                var src = OnField(core, p1, "P_KEYWORD");
                Assert(src != null && a != null && a.HasKeyword("FirstStrike"),
                    $"箭头指着的 2/2 获得先攻（实际 {(a != null && a.HasKeyword("FirstStrike") ? "有" : "无")}）");
                Assert(a != null && GameBoard.LinkAuraSystem.HasAuraKeyword(a, "FirstStrike"),
                    "读数走 LinkAuraSystem.HasAuraKeyword（live-query，不入卡面关键词）");
                GameActions.EndTurn(core, p1);
                Pump(core);
                Attack(core, p2, OnField(core, p2, "P_WHITE33"), src);
                Assert(OnField(core, p1, "P_KEYWORD") == null && a != null && !a.HasKeyword("FirstStrike"),
                    "来源被打死：关键词随之消失");
            }
            finally { End(core); }
        }

        private static void Facts_StatDownReadings()
        {
            Console.WriteLine("  —— 属性降低读数（引擎负生命光环的缺口已于 2026-12-13 修复：读数=规则口径；本课暂不演示，断言待补）");
            BuildProbeCards();
            var core = StartProbe(new TutorialScenario
            {
                startTurn = 10, firstPlayer = "P1",
                player = new TutorialSideState
                {
                    bank = new[] { 0, 0, 6, 0, 0, 0 },
                    hand = new List<string> { "P_OPPRESS" },
                    deck = new List<string> { "P_WHITE22" },
                },
                ai = new TutorialSideState
                {
                    units = new List<TutorialUnitSpec> { U("P_WHITE44", 2, 4), U("P_WHITE35", 5, 4) },
                    deck = new List<string> { "P_WHITE22" },
                },
            });
            try
            {
                var p2 = core.Player2;
                var big = OnField(core, p2, "P_WHITE44");
                var mid = OnField(core, p2, "P_WHITE35");
                if (!Play(core, core.Player1, "P_OPPRESS", 1, 1))
                {
                    Console.WriteLine("      [读数] 探针结界打出失败——无读数");
                    return;
                }
                bool bigGone = OnField(core, p2, "P_WHITE44") == null;
                bool midGone = OnField(core, p2, "P_WHITE35") == null;
                Console.WriteLine($"      [读数] 对面 4/4 → {(bigGone ? "已离场" : big.GetPower() + "/" + big.GetLife())}（规则口径应为 2/2）；" +
                                  $"3/5 → {(midGone ? "已离场" : mid.GetPower() + "/" + mid.GetLife())}（规则口径应为 1/3）");
                Console.WriteLine("      [读数] 缺口回顾（已修）：LinkAuraSystem.InvalidateCache 原先在生命加成回落时按「原始上限+新加成」裁原始生命 _life，" +
                                  "而 GetLife=_life+加成——负加成被叠两次（旧读数 4/4→0/0、3/5→1/1）；现裁剪线=原始上限，回归断言在 CardPipelineVerifier 4c-2 段。");
            }
            finally { End(core); }
        }

        private static void BuildProbeCards()
        {
            _cards.Clear();
            _cards["P_WHITE22"] = ProbeCreature("P_WHITE22", "probe-w22", 2, 2);
            _cards["P_WHITE33"] = ProbeCreature("P_WHITE33", "probe-w33", 3, 3);
            _cards["P_WHITE44"] = ProbeCreature("P_WHITE44", "probe-w44", 4, 4);
            _cards["P_WHITE35"] = ProbeCreature("P_WHITE35", "probe-w35", 3, 5);
            _cards["P_KEYWORD"] = ProbeCreature("P_KEYWORD", "probe-kw", 1, 1, HexDirection.Down,
                new List<LinkAuraData> { new LinkAuraData { keyword = "FirstStrike" } });
            _cards["P_OPPRESS"] = new CardData
            {
                ID = "P_OPPRESS", CardName = "probe-oppress", Supertype = Cardtype.Enchantment, Durability = 1,
                LinkAuras = new List<LinkAuraData> { new LinkAuraData { stat = "Both", value = -2, scope = 3 } },
            };
        }

        private static CardData ProbeCreature(string id, string name, int power, int life,
            HexDirection arrows = HexDirection.None, List<LinkAuraData> auras = null)
        {
            var c = new CardData
            {
                ID = id, CardName = name, Supertype = Cardtype.Creature, Power = power, Life = life, AttackAbility = true,
                ArrowDirections = arrows,
            };
            if (auras != null) c.LinkAuras = auras;
            return c;
        }

        private static GameCore StartProbe(TutorialScenario sc)
        {
            var core = GameCore.Instance;
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = ProbeIdOf;
            var deck1 = TutorialScenario.DeckIdsOf(sc.player).Select(ProbeIdOf).ToList();
            var deck2 = TutorialScenario.DeckIdsOf(sc.ai).Select(ProbeIdOf).ToList();
            core.InitGame(deck1, deck2, copiesPerCard: 1, rngSeed: 20261213, lockDeckOrder: true,
                skipOpeningDraw: true, deferStart: true, ai1: true, ai2: true);
            core.Player1.IsAI = true;
            core.Player2.IsAI = true;
            AttachBoard(core);
            ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;
            TutorialScenarioSeeder.Apply(core, sc, _board);
            core.StartGame();
            return core;
        }

        private static CardData ProbeIdOf(string id)
            => _cards.TryGetValue(id, out var d) ? d : CardCatalog.GetById(id);

        // ======================================== 工具 ========================================

        private static TutorialUnitSpec U(string card, int x, int z) => new TutorialUnitSpec { card = card, x = x, z = z };

        private static List<TutorialScenario> BuildSegments(CourseDto course)
        {
            var list = new List<TutorialScenario> { course.scenario, course.skipScenario };
            list.AddRange(course.phaseScenarios ?? new List<TutorialScenario>());
            return list;
        }

        private static int SegmentOfStep(CourseDto course, int stepIndex)
        {
            int seg = 0;
            for (int i = 0; i <= stepIndex && i < course.guide.Count; i++)
                if (course.guide[i]?.reveal == "midTransition") seg++;
            return seg;
        }

        private static void CollectIds(TutorialSideState side, HashSet<string> into)
        {
            foreach (var u in side?.units ?? new List<TutorialUnitSpec>()) into.Add(u.card);
            foreach (var l in side?.lands ?? new List<TutorialLandSpec>()) into.Add(l.card);
            foreach (var id in side?.hand ?? new List<string>()) into.Add(id);
            foreach (var id in side?.deck ?? new List<string>()) into.Add(id);
            foreach (var id in side?.grave ?? new List<string>()) into.Add(id);
        }

        private static string BaseId(string id)
        {
            if (string.IsNullOrEmpty(id)) return id;
            int i = id.IndexOf('#');
            return i > 0 ? id.Substring(0, i) : id;
        }

        /// <summary>`cell:x:z` → (x,z)；解析不了=(-1,-1)。</summary>
        private static (int, int) ParseCellToken(string token)
        {
            var parts = (token ?? "").Split(':');
            return parts.Length == 3 && parts[0] == "cell" && int.TryParse(parts[1], out int x) && int.TryParse(parts[2], out int z)
                ? (x, z) : (-1, -1);
        }

        /// <summary>按 aiScript 回合条目直驱对手动作（ScriptedAi 同口径：attacker/target/fallback 均按实例 id
        /// 精确匹配、先己方后对方战场；首选目标解析不到才用 fallback；"hero"=对方角色；attack=宣言+排干栈；
        /// end=截断）。返回逐动作成败。</summary>
        private static List<string> RunAiTurn(CourseDto course, GameCore core, Player ai, int turn)
        {
            var log = new List<string>();
            var actions = (course.aiScript?.FirstOrDefault(t => t.turn == turn)?.actions) ?? new List<ActionDto>();
            foreach (var action in actions)
            {
                if (action == null) continue;
                if (action.type == "end") break;
                if (action.type == "attack")
                {
                    var attacker = FindOnBattlefield(core, ai, action.attacker);
                    Entity target = string.IsNullOrEmpty(action.target) || action.target == "hero"
                        ? (Entity)ai.Opponent : FindOnBattlefield(core, ai, action.target);
                    bool viaFallback = target == null;
                    if (target == null && !string.IsNullOrEmpty(action.fallback))
                        target = FindOnBattlefield(core, ai, action.fallback);
                    bool ok = Attack(core, ai, attacker, target);
                    log.Add($"attack:{action.attacker}->{action.target}{(viaFallback ? "(fallback)" : "")}={(ok ? "ok" : "FAIL")}");
                }
                else log.Add($"{action.type}=unsupported");
            }
            return log;
        }

        /// <summary>ScriptedAi.FindOnBattlefield 同口径：实例 id 精确匹配，先 p 战场后对方战场。</summary>
        private static Card FindOnBattlefield(GameCore core, Player p, string id)
            => OnField(core, p, id) ?? OnField(core, p.Opponent, id);

        /// <summary>一侧各卡的实例 id（镜像 TutorialScenarioSeeder.UniquifyDeckCardIds：按 DeckIdsOf 序
        ///〔手牌→地牌→单位→grave→牌库〕同模板第 2 张起 `id#N`，首张保留裸 id）。onlyKind 非空=只取该区
        ///（hand/land/unit/grave/deck）。grave=引擎侧 TutorialSideState.grave 字段（2026-12-25 墓地移除后
        /// seeder 仍把它落在墓碑位 Zone.Graveyard——现有教学配置均为空数组，仅作结构镜像保留）。</summary>
        private static List<string> InstanceIdsOf(TutorialSideState side, string onlyKind = null)
        {
            var result = new List<string>();
            if (side == null) return result;
            var ordered = new List<KeyValuePair<string, string>>(); // id → 区
            foreach (var id in side.hand ?? new List<string>()) ordered.Add(new KeyValuePair<string, string>(id, "hand"));
            foreach (var l in side.lands ?? new List<TutorialLandSpec>())
                if (l?.card != null) ordered.Add(new KeyValuePair<string, string>(l.card, "land"));
            foreach (var u in side.units ?? new List<TutorialUnitSpec>())
                if (u?.card != null) ordered.Add(new KeyValuePair<string, string>(u.card, "unit"));
            foreach (var id in side.grave ?? new List<string>()) ordered.Add(new KeyValuePair<string, string>(id, "grave"));
            foreach (var id in side.deck ?? new List<string>()) ordered.Add(new KeyValuePair<string, string>(id, "deck"));
            var seen = new Dictionary<string, int>();
            foreach (var entry in ordered)
            {
                seen.TryGetValue(entry.Key, out int n);
                n++;
                seen[entry.Key] = n;
                if (onlyKind != null && entry.Value != onlyKind) continue;
                result.Add(n >= 2 ? $"{entry.Key}#{n}" : entry.Key);
            }
            return result;
        }

        private static string FindRepoFile(string relative)
        {
            var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
            while (dir != null)
            {
                var p = Path.Combine(dir.FullName, relative);
                if (File.Exists(p)) return p;
                dir = dir.Parent;
            }
            return null;
        }

        private static Card OnField(GameCore core, Player p, string id)
            => (core.ZoneManager.GetCards(p, Zone.Battlefield) ?? new List<Card>()).FirstOrDefault(c => c.ID == id);

        /// <summary>按模板 id 取场上任一实例（`模板#N` 实例后缀不敏感）。</summary>
        private static Card OnFieldBase(GameCore core, Player p, string id)
            => (core.ZoneManager.GetCards(p, Zone.Battlefield) ?? new List<Card>())
                .FirstOrDefault(c => c.ID == id || c.ID.StartsWith(BaseId(id) + "#"));

        private static (int, int) Cell(Card c)
            => c != null && _board != null && _board.TryGetCell(c, out int x, out int z) ? (x, z) : (-1, -1);

        private static bool Attack(GameCore core, Player p, Card attacker, Entity target)
        {
            if (attacker == null || target == null) { Console.WriteLine("    [attack] 攻击者/目标缺失"); return false; }
            if (!GameActions.DeclareAttack(core, p, attacker, target, out var reason))
            {
                Console.WriteLine($"    [attack] {attacker.ID} 被拒：{reason}");
                return false;
            }
            GameActions.DrainStack(core);
            return true;
        }

        /// <summary>手牌出牌并钉到玩家所选格（镜像 BattleScreen 永久物出牌：声明成功即 PinCard）。</summary>
        private static bool Play(GameCore core, Player p, string cardId, int x, int z)
            => Play(core, p, cardId, x, z, out _);

        private static bool Play(GameCore core, Player p, string cardId, int x, int z, out string reason)
        {
            var hand = core.ZoneManager.GetCards(p, Zone.Hand) ?? new List<Card>();
            // 实例后缀 `模板#N` 仅作唯一化（首张裸 id、第 2 张起 #N）——精确未命中按模板取任一剩余副本
            var card = hand.FirstOrDefault(c => c.ID == cardId)
                       ?? hand.FirstOrDefault(c => BaseId(c.ID) == BaseId(cardId));
            if (card == null) { reason = $"手牌无 {cardId}"; Console.WriteLine($"    [play] {reason}"); return false; }
            GameActions.DrainStack(core);
            if (!GameActions.PlayCard(core, p, card, null, Zone.Hand, 0, out reason))
            {
                Console.WriteLine($"    [play] {cardId} 被拒：{reason}");
                return false;
            }
            _board.PinCard(card, x, z);
            GameActions.DrainStack(core);
            return true;
        }

        private static void Pump(GameCore core) => core.TurnEngine.CheckPhaseTransition();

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
