using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using GameBoard;
using CardCore.Attribute.Handlers;
using Cysharp.Threading.Tasks;

namespace CardCore.Editor
{
    public static partial class CardPipelineVerifier
    {
        // ======================================== 逐原子目标制（2026-10-09 定案） ========================================

        /// <summary>
        /// 逐原子目标制端到端（2026-10-09 定案：并列组合无效果级作用范围声明 → 各原子按自身
        /// 极性过滤域独立解析，弹窗全部落结算期连续等待，数量档/随机档各原子各自生效；
        /// 单条效果作用域并集上限 4）：
        /// ①判别与域：无 header=PerAtomTargets+并集域；header 声明=共享口径不回归；
        /// ②极性过滤助手锚（TargetKindRules.PolarityFilter）；
        /// ③行为端到端：域不交的 DealDamage（对方侧）+永久属性增加（己方侧）同卡并列——
        ///   旧交集口径下不可构筑的组合，现各自独立解析结算（无头连弹自动代选不挂起）；
        /// ④无域原子（DrawCard）与有域原子并列自结算共存；
        /// ⑤强制档照常结算期解析目标（2026-12-13 三值恢复：不再「强制类无窗口自动全取」）；
        /// ⑥并集 >4 装载兜底拦截（合成器加入门的 backstop）。
        /// </summary>
        private static void TestPerAtomTargeting(GameCore core, Player p1, Player p2)
        {
            EnsureMainPhase(core, p1);

            // ---- 1. 判别与域 ----
            var dmgEntry = AtomRefs.New(CardCore.AtomicEffectType.DealDamage, value: 2);          // p=-1 域{1,2}→{2}
            var plusEntry = AtomRefs.New(CardCore.AtomicEffectType.AddPermanentPowerUp, value: 1); // p=+1 域{1,2}→{1}
            var perAtomDef = CardEffectConverter.ConvertOne(new CardEffectData
            {
                Id = "VERIFY_PA",
                AtomicEffects = new List<AtomicEffectEntry> { dmgEntry, plusEntry },
            }, "VERIFY_PA");
            Assert(perAtomDef.PerAtomTargets
                   && perAtomDef.Effects.Count == 2
                   && perAtomDef.Effects[0].Axis != null && perAtomDef.Effects[0].Axis.Zh.Contains("对方")
                   && perAtomDef.Effects[1].Axis != null && perAtomDef.Effects[1].Axis.Zh.Contains("己方"),
                $"无 header=逐原子模式（2026-11-30 2.5b：TargetDomain 字段退役——域=各原子轴，"
                + $"伤害行 p=-1 轴对方、属性行 p=+1 轴己方；"
                + $"实际 flag={perAtomDef.PerAtomTargets} 轴=[{perAtomDef.Effects[0].Axis?.Zh}/{perAtomDef.Effects[1].Axis?.Zh}]）");
            // header 声明共享口径已随 2026-11-30 2.5b TargetKinds/TargetDomain 字段删除退役（原 sharedDef 断言删除）。

            // ---- 2. Union 助手（逐原子组合域=并集来源；运行时不做极性过滤——双域原子可选两侧、
            //     跨侧命中走错边黑白发放经济，与旧共享口径一致；极性收窄是合成器 UI 的选择集口径） ----
            // Union 助手断言已随 2026-11-30 2.5c TargetKind 删除退役（并集口径=UnionAxisOf 原子轴并集）。

            // ---- 3/4. 行为端到端：域不交双原子并列 + 无域原子共存（无头连弹自动代选） ----
            int seq = 0;
            Card Spawn(Player owner, int power, int life)
            {
                var data = new CardData
                {
                    ID = "VERIFY_PA_" + (++seq), CardName = "PA" + seq,
                    Supertype = Cardtype.Creature, Power = power, Life = life,
                };
                var card = new CardWrapper(data);
                card.SetController(owner);
                Assert(core.ZoneManager.TryAddToBattlefield(card, owner), $"逐原子段合成随从入场（{data.CardName}）");
                card.Untap();
                return card;
            }

            var saveP1Field = new List<Card>(core.ZoneManager.GetCards(p1, Zone.Battlefield));
            var saveP2Field = new List<Card>(core.ZoneManager.GetCards(p2, Zone.Battlefield));
            foreach (var c in saveP1Field) core.ZoneManager.MoveCard(c, p1, Zone.Battlefield, Zone.Graveyard);
            foreach (var c in saveP2Field) core.ZoneManager.MoveCard(c, p2, Zone.Battlefield, Zone.Graveyard);
            var pool1 = core.ElementPool.GetPool(p1);
            var snap = new Dictionary<ManaType, int>(pool1.TempElements);
            try
            {
                FillSixColors(pool1, 99);
                var a = Spawn(p1, 2, 5);
                var b = Spawn(p2, 2, 5);
                int p1Deck = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
                Assert(p1Deck > 0, "逐原子段前提：牌库非空（DrawCard 自结算观察点）");

                var paCardData = new CardData
                {
                    ID = "VERIFY_PA_CR", CardName = "逐原子验证", Supertype = Cardtype.Spell,
                    Cost = CostOf((ManaType.Gray, 1f)),
                };
                paCardData.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_PA_ONPLAY",
                    TriggerTiming = (int)TriggerTiming.OnPlay,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        // 显式域收窄（逐原子卡的标准形态：每原子声明自己的作用范围）——对方单位 {2}/己方单位 {1}
                        AtomRefs.New(CardCore.AtomicEffectType.DealDamage, value: 2, domain: "对方战场:生物"),
                        AtomRefs.New(CardCore.AtomicEffectType.AddPermanentPowerUp, value: 1, domain: "己方战场:生物"),
                    },
                });
                var paCard = InjectCard(core, p1, paCardData);
                Assert(GameActions.PlayCard(core, p1, paCard), "打出域不交逐原子组合（旧交集口径不可构筑）");
                GameActions.DrainStack(core);
                Assert(b.GetLife() == 3 && a.GetPower() == 3,
                    $"逐原子独立解析：DealDamage 落对方生物（b 生 {b.GetLife()}=3）、"
                    + $"永久+1 落己方生物（a 攻 {a.GetPower()}=3）——两原子域不交各自结算");

                var paDrawData = new CardData
                {
                    ID = "VERIFY_PA_DRAW", CardName = "逐原子抽卡", Supertype = Cardtype.Spell,
                    Cost = CostOf((ManaType.Gray, 1f)),
                };
                paDrawData.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_PA_DRAW_ONPLAY",
                    TriggerTiming = (int)TriggerTiming.OnPlay,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),             // 隐藏区（牌库）自结算
                        AtomRefs.New(CardCore.AtomicEffectType.AddPermanentPowerUp, value: 1, domain: "己方战场:生物"),
                    },
                });
                var paDrawCard = InjectCard(core, p1, paDrawData);
                Assert(GameActions.PlayCard(core, p1, paDrawCard), "打出无域+有域并列组合");
                GameActions.DrainStack(core);
                Assert(a.GetPower() == 4
                       && core.ZoneManager.GetCards(p1, Zone.Deck).Count == p1Deck - 1,
                    "无域原子自结算共存：DrawCard 抽 1（牌库 -1）、永久+1 照常落己方生物（a 攻 4）");

                // ---- 5. 强制档照常结算期解析目标（2026-12-13 三值恢复：强制≠系统无窗口）——
                //      直构 def（ActivationType 显式 Mandatory）；PerAtomTargets 手动置位。
                //      无预选/无人工应答时由 TargetSelectionService 代选（取首个候选） ----
                var mandDef = new CardCore.EffectDefinition
                {
                    Id = "VERIFY_PA_MAND",
                    DisplayName = "强制逐原子",
                    ActivationType = CardCore.EffectActivationType.Mandatory,
                    TriggerTiming = TriggerTiming.OnPlay,
                    ElementCostPrepaid = true,
                    PerAtomTargets = true,
                    Effects = new List<CardCore.AtomicEffectInstance>
                    {
                        new CardCore.AtomicEffectInstance
                        {
                            Type = CardCore.AtomicEffectType.DealDamage, Value = 1,
                            Polarity = -1f,
                            // 2.5b：直构实例域=Axis（TargetKinds 字段已删）
                            Axis = CardCore.TargetAxisRules.TryParseDomain("对方战场:生物", out var mandAxis) ? mandAxis : null,
                            RowHashId = CardCore.Attribute.AtomicEffectTable.GetByType(CardCore.AtomicEffectType.DealDamage)?.HashId,
                        },
                    },
                };
                int ubLife0 = b.GetLife(), p2Life0 = p2.Life;
                core.StackEngine.GetExecutor().ExecuteAsync(new EffectInstance
                {
                    Definition = mandDef,
                    Source = p1,
                    Controller = p1,
                    Targets = new List<Entity>(),
                }).GetAwaiter().GetResult();
                Assert(b.GetLife() == ubLife0 - 1 && p2.Life == p2Life0,
                    $"强制档结算期选目标（无预选=Service 代选首个）：对方生物受 1（{ubLife0}→{b.GetLife()}）、角色不动（{p2Life0}→{p2.Life}）"
                    + "——域=对方战场:生物（不含角色 selector，角色自然不动）");
            }
            finally
            {
                foreach (var kv in snap) pool1.TempElements[kv.Key] = kv.Value;
                var kill = new List<Card>(core.ZoneManager.GetCards(p1, Zone.Battlefield).Concat(
                    core.ZoneManager.GetCards(p2, Zone.Battlefield)));
                foreach (var c in kill) core.ZoneManager.MoveCard(c, c.GetController(), Zone.Battlefield, Zone.Graveyard);
                foreach (var c in saveP1Field) core.ZoneManager.MoveCard(c, p1, Zone.Graveyard, Zone.Battlefield);
                foreach (var c in saveP2Field) core.ZoneManager.MoveCard(c, p2, Zone.Graveyard, Zone.Battlefield);
            }
            // ---- 6. 并集 >4 装载兜底（合成器加入门的 backstop） ----
            // 2026-11-30 域解析单一化后 kinds 收窄到**行域并集内**——超限须靠多原子并集构造：
            // 5 原子各声明落在自身行域内的区级 kind（伤害[2]/[4]、弃牌[6]、磨牌[8]、洗回[9]）
            // → 效果级并集 5 > 4 触发兜底；各原子单侧反/正向均过效果栏契约（p>0 锁己方侧合法）。
            string RowId(CardCore.AtomicEffectType t) => CardCore.Attribute.AtomicEffectTable.GetByType(t)?.HashId;
            var overAtoms = "\"atomicEffects\":["
                + $"{{\"refId\":\"{RowId(CardCore.AtomicEffectType.DealDamage)}\",\"value\":1,\"kinds\":[2]}},"
                + $"{{\"refId\":\"{RowId(CardCore.AtomicEffectType.DealDamage)}\",\"value\":1,\"kinds\":[4]}},"
                + $"{{\"refId\":\"{RowId(CardCore.AtomicEffectType.DiscardCard)}\",\"value\":1,\"kinds\":[6]}},"
                + $"{{\"refId\":\"{RowId(CardCore.AtomicEffectType.MillCard)}\",\"value\":1,\"kinds\":[8]}},"
                + $"{{\"refId\":\"{RowId(CardCore.AtomicEffectType.ShuffleIntoDeck)}\",\"value\":1,\"kinds\":[9]}}]";
            var prevSink = TideLog.Sink;
            var errs = new List<string>();
            TideLog.Sink = (level, msg) =>
            {
                // 负向探针的装载拦截 Error 只捕获不上控制台（断言读 errs；转发 prevSink 会染红 Console）
                if (level == TideLogLevel.Error) errs.Add(msg);
            };
            try
            {
                var overJson = "{\"cards\":[{\"id\":\"VERIFY_PA_OVER\",\"cardName\":\"并集超限\","
                             + "\"supertype\":\"Spell\",\"effects\":[{\"id\":\"E1\",\"triggerTiming\":19," + overAtoms + "}]}]}";
                CardLoader.LoadCardsFromText(overJson); // 5 原子区级并集 [2,4,6,8,9] → 5 > 4
                Assert(errs.Any(e => e.Contains("并集") && e.Contains("超上限")),
                    "并集 >4 装载兜底：TideLog Error 点名超上限（逐原子单条效果限 4 个作用范围）");

                errs.Clear();
                var okJson = "{\"cards\":[{\"id\":\"VERIFY_PA_OK\",\"cardName\":\"并集合规\","
                           + "\"supertype\":\"Spell\",\"effects\":[{\"id\":\"E1\",\"triggerTiming\":19,\"atomicEffects\":[{\"refId\":\""
                           + RowId(CardCore.AtomicEffectType.DealDamage) + "\",\"value\":1,\"kinds\":[2,4]"
                           + "}]}]}]}";
                CardLoader.LoadCardsFromText(okJson);
                Assert(!errs.Any(),
                    "并集 ≤4 合规装载：零 Error（主动时点 19 + 并集恰 2——无任何连带拒绝）");
            }
            finally
            {
                TideLog.Sink = prevSink;
            }
        }

        // ======================================== 沉睡（2026-09-11 改造） ========================================

        /// <summary>
        /// 沉睡端到端：①表行锚（2026-09-13 用户改表：绿2 Pol=-1 域={1,2} NoRole——通用赋予域）
        /// ②普通施放全价入场，手动横置+挂沉睡层建立「沉睡中」状态
        /// ③沉睡期间无法重置（回合开始扣层代替重置、扣完即醒）+ 效果无效（OnTurnEnd 触发被拦）
        /// ④通用授予（Value 层数直接给）。效果/指示物分离：持续规则全在指示物上（本原子只赋予）。
        /// </summary>
        private static void TestSleep(GameCore core, Player p1, Player p2)
        {
            EnsureMainPhase(core, p1);

            // ---- 0. 表行锚（表为单一来源：颜色/价格钉断言已删——沉睡表价绿→黑随表改面漂移，不钉） ----
            var sleepCfg = CardCore.Attribute.AtomicEffectTable.GetAll()
                .FirstOrDefault(c => c.EnumName == "Sleep" && c.DisplayName == "沉睡");
            Assert((sleepCfg?.TargetFilter ?? "") == ""
                   && CardCore.TargetAxisRules.TryParseDomain(sleepCfg?.Domain, out var sleepAxis)
                   && sleepAxis.Zh == "双方战场:生物",
                   "沉睡域=双方战场:生物（B1 硬切·Domain 迁移；类别滤角色——NoRole 已随类别语义退役；"
                   + "2.5b kinds 退场后域=Domain 唯一声明）");

            // ---- 0b. 域兜底断言（2026-10-31 沉睡只能以生物为目标定案）：结界=无生命建筑，词义上不可沉睡。
            // 目标域由表保证（沉睡行只列双方有生命单位 {1,2}+NoRole，无「无生命单位」{3,4}）——
            // 此处只做现场解析断言，不加代码特判：用沉睡表行 Domain+filter 解析候选（kinds 已退场），
            // 结界与角色不得在列、生物在列（正向对照防候选空转伪绿）。
            {
                var probeCreature = InjectCard(core, p1, new CardData
                {
                    ID = "VERIFY_SLEEP_PROBE_CR", CardName = "验证沉睡域生物", Supertype = Cardtype.Creature, Power = 1, Life = 1,
                });
                var probeEnchant = InjectCard(core, p1, new CardData
                {
                    ID = "VERIFY_SLEEP_PROBE_ENCH", CardName = "验证沉睡域结界", Supertype = Cardtype.Enchantment,
                });
                core.ZoneManager.TryMoveToBattlefield(probeCreature, p1, Zone.Hand);
                core.ZoneManager.TryMoveToBattlefield(probeEnchant, p1, Zone.Hand);
                Assert(core.ZoneManager.IsCardInZone(probeCreature, p1, Zone.Battlefield)
                       && core.ZoneManager.IsCardInZone(probeEnchant, p1, Zone.Battlefield),
                       "沉睡域前置：对照生物与结界均已入场");
                var domainCtx = new EffectExecutionContext
                {
                    Controller = p1, Source = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                };
                CardCore.TargetAxisRules.TryParseDomain(sleepCfg?.Domain, out var sleepDomainAxis);
                var domain = Attribute.EffectHandlerRegistry.ResolveCandidates(
                    sleepDomainAxis, sleepCfg.TargetFilter, domainCtx);
                Assert(domain != null && domain.Contains(probeCreature), "沉睡域正向对照：生物在候选内");
                Assert(domain.All(e => !(e is Card c && c.IsNonLivingUnit())),
                       "沉睡域不含无生命单位（结界不可沉睡——2026-10-31 定案）");
                Assert(domain.All(e => !(e is Player)), "沉睡域不含角色（NoRole 现场解析）");
                core.ZoneManager.MoveCard(probeCreature, p1, Zone.Battlefield, Zone.Graveyard);
                core.ZoneManager.MoveCard(probeEnchant, p1, Zone.Battlefield, Zone.Graveyard);
            }

            var pool1 = core.ElementPool.GetPool(p1);
            var snapBank = new Dictionary<ManaType, int>(pool1.TempElements);

            try
            {
                FillSixColors(pool1, 99);

                // ---- 1. 沉睡夹具：普通施放全价入场，手动横置+挂沉睡层建立「沉睡中」状态 ----
                var sleepData = new CardData
                {
                    ID = "VERIFY_SLEEP_CR", CardName = "验证沉睡生物", Supertype = Cardtype.Creature, Power = 4, Life = 4,
                    Cost = CostOf((ManaType.Red, 2), (ManaType.Gray, 3)),
                };
                sleepData.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_SLEEP_TURNEND",
                    TriggerTiming = (int)TriggerTiming.OnTurnEnd,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        // 直伤=红色锚（推导色随内容走，Declared Cost 仅显示缓存——P2a 改表后不钉色形）
                        Atom(AtomicEffectType.DealDamage, value: 1, domain: "对方战场:生物"),
                        // 观测探针（2026-11-07 关键词特判后）：Grant 走 Temp，OnTurnEnd 发的关键词会在
                        // 同一回合末被清，不能作观测——改用攻击力增加指示物（Resident 持久），
                        // 锁实例域=自己；仅确认 OnTurnEnd 效果确实发动，不测关键词域/轨。
                        new AtomicEffectEntry { refId = AtomRefs.New(AtomicEffectType.AddPowerUp).refId, domain = "自己" },
                        // 绿锚探针（2026-11-15 P0 夹具校准）：4/4 身材的「血→绿」口径随 2026-11-14
                        // 基础属性归灰湮灭（推导红1 绿0 灰3），「红绿彩三色全价照扣」测试意图断源——
                        // 补 GrantToughness(绿·生存轴) domain=自己 保住绿字来源（断言全动态读不钉数值）。
                        new AtomicEffectEntry { refId = AtomRefs.New(AtomicEffectType.GrantToughness).refId, domain = "自己" }
                    },
                });
                var sleepCard = InjectCard(core, p1, sleepData);

                // p2 侧靶子单位：直伤锚原子（敌方单位域）的声明期目标域预检候选——
                // HasPlayableTargets 不过滤触发时点（OnTurnEnd 效果同样当场验域）
                var dummyCard = InjectCard(core, p2, new CardData
                {
                    ID = "VERIFY_SLEEP_DUMMY", CardName = "验证沉睡靶子", Supertype = Cardtype.Creature, Power = 2, Life = 4,
                });
                core.ZoneManager.TryMoveToBattlefield(dummyCard, p2, Zone.Hand);

                // 全价口径（恒推导不钉数值——断言对表价漂移免疫）
                var sleepFull = GameActions.GetCardCost(sleepCard);
                int redFull = (int)sleepFull[ManaType.Red];
                int grayFull = (int)sleepFull[ManaType.Gray], greenFull = (int)sleepFull[ManaType.Green];
                Assert(redFull > 0 && greenFull > 0,
                       $"前置：本卡推导含红绿彩色（红{redFull} 绿{greenFull} 灰{grayFull}）");

                // 普通施放：全价照扣（无免灰变体）
                int redBefore = pool1.TempElements[ManaType.Red];
                int grayBefore = pool1.TempElements[ManaType.Gray];
                int greenBefore = pool1.TempElements[ManaType.Green];
                Assert(GameActions.PlayCard(core, p1, sleepCard), "普通施放沉睡生物（全价）");
                GameActions.DrainStack(core);

                Assert(pool1.TempElements[ManaType.Red] == redBefore - redFull
                       && pool1.TempElements[ManaType.Gray] == grayBefore - grayFull
                       && pool1.TempElements[ManaType.Green] == greenBefore - greenFull,
                       $"全价照扣：红{redBefore - pool1.TempElements[ManaType.Red]}/{redFull}，"
                       + $"灰{grayBefore - pool1.TempElements[ManaType.Gray]}/{grayFull}，"
                       + $"绿{greenBefore - pool1.TempElements[ManaType.Green]}/{greenFull}");
                Assert(core.ZoneManager.IsCardInZone(sleepCard, p1, Zone.Battlefield), "已入场");

                // 手动建立沉睡态：横置+2 层（供②③段周期断言消费）
                const int totalLayers = 2;
                sleepCard.Tap();
                sleepCard.AddCounters(Attribute.KeywordRules.SleepCounter, totalLayers, p1);
                Assert(sleepCard.IsTapped() && sleepCard.GetCounterCount(Attribute.KeywordRules.SleepCounter) == totalLayers,
                       $"沉睡态建立：横置+沉睡指示物{totalLayers}层");

                // ---- 2. 周期推进：沉睡期间无法重置 + OnTurnEnd 被拦；totalLayers 次己方回合结束后倒数归零 ----
                // 周期 = p1回合结束(③块倒数+触发口被拦) → p2空过 → p1回合开始(BlocksUntap 判定) → 回主阶段
                // （2026-10-08 层即持续定案：倒数从回合开始挪回合末——归零后下回合开始自然重置）
                for (int cycle = 1; cycle <= totalLayers; cycle++)
                {
                    int countersBefore = sleepCard.GetCounterCount(Attribute.KeywordRules.SleepCounter);
                    EndTurnPumped(core, p1);                 // p1 回合结束：③块倒数 −1 层；沉睡中 → OnTurnEnd 被拦
                    int tickedTo = sleepCard.GetCounterCount(Attribute.KeywordRules.SleepCounter);
                    Assert(tickedTo == countersBefore - 1,
                           $"周期{cycle}：回合末倒数一层（{countersBefore}→{tickedTo}）");
                    GameActions.SkipElementPool(core, p2);
                    EndTurnPumped(core, p2);                 // p2 空过 → p1 回合开始
                    GameActions.SkipElementPool(core, p1);

                    if (tickedTo == 0)
                        Assert(!sleepCard.IsTapped(), "沉睡解除：层归零后下回合开始自然重置");
                    else
                        Assert(sleepCard.IsTapped(), $"周期{cycle}：沉睡期间无法重置（仍横置）");
                    Assert(sleepCard.GetCounterCount(CardCore.Attribute.CounterRules.PowerUpCounter) == 0,
                           $"周期{cycle}：沉睡期间 OnTurnEnd 效果无效（未获攻击力+1指示物）");
                }
                Assert(!sleepCard.IsTapped() && sleepCard.GetCounterCount(Attribute.KeywordRules.SleepCounter) == 0, "倒数归零后沉睡完全解除");

            // ---- 3. 沉睡解除后 OnTurnEnd 恢复 ----
            Crumb($"awake pre: sleep={sleepCard.GetCounterCount(Attribute.KeywordRules.SleepCounter)} tapped={sleepCard.IsTapped()}");
            EndTurnPumped(core, p1);
            FillSixColors(pool1, 99); // 回合结束清空钱包后再灌——
            // 触发式效果执行走执行器计费口，欠费会静默跳过（排干前灌足保证金可付）
            GameActions.DrainStack(core); // OnTurnEnd 触发式入栈后显式排干（同打出路径 PlayCardSync 先例）
            GameActions.SkipElementPool(core, p2);
            EndTurnPumped(core, p2);
            GameActions.SkipElementPool(core, p1);
            Assert(sleepCard.GetCounterCount(CardCore.Attribute.CounterRules.PowerUpCounter) == 1, "沉睡解除后 OnTurnEnd 效果恢复生效（获攻击力+1指示物——AddPowerUp 实例域=自己探针）");

                // ---- 4. 显式 Value 沉睡：灰费**不**豁免；层数恒 1（2026-10-31 指示物定案：数量参数退役） ----
                var fixedData = new CardData
                {
                    ID = "VERIFY_SLEEP_FIXED", CardName = "验证定长沉睡", Supertype = Cardtype.Creature, Power = 3, Life = 3,
                    Cost = CostOf((ManaType.Gray, 2), (ManaType.Green, 1)),
                };
                fixedData.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_SLEEP_FIXED_EFF",
                    TriggerTiming = (int)TriggerTiming.OnPlay,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        AtomRefs.New(AtomicEffectType.Sleep, value: 2, domain: "自己"), // 域=自己（2.5b kinds 退场）定长 2
                    },
                });
                var fixedCard = InjectCard(core, p1, fixedData);
                FillSixColors(pool1, 99); // 上一周期的回合结束已清空钱包——重灌
                // 全价动态读数（P2a 改表后推导色形漂移，不钉「2 灰」数值——只钉「灰不豁免」语义）
                int grayExpect4 = (int)GameActions.GetCardCost(fixedCard)[ManaType.Gray];
                // 2026-11-05 删除「定长卡推导含灰费」断言：卡费恒推导，端到端不替代码验算推导公式
                int grayBefore4 = pool1.TempElements[ManaType.Gray];
                // B2 后行 Domain（双方战场:生物）接管目标域，生物 OnPlay 不吃 cast 预选（永久物
                // 入场走触发路径）——醒转的沉睡生物先行送墓，场上唯一候选=自身，自动代选不漂移
                core.ZoneManager.MoveCard(sleepCard, p1, Zone.Battlefield, Zone.Graveyard);
                Assert(GameActions.PlayCard(core, p1, fixedCard), "打出定长沉睡生物");
                GameActions.DrainStack(core);
                Assert(pool1.TempElements[ManaType.Gray] == grayBefore4 - grayExpect4,
                       $"定长沉睡不走灰豁免：照扣推导灰{grayExpect4}（实际余 {pool1.TempElements[ManaType.Gray]}）");
                Assert(fixedCard.GetCounterCount(Attribute.KeywordRules.SleepCounter) == 2,
                       $"沉睡行数量语义：显式 Value 2 给 2 层（表行「{{value}}层」+ 2026-10-31 晚定案按 value 给层；实际 {fixedCard.GetCounterCount(Attribute.KeywordRules.SleepCounter)}）");
            }
            finally
            {
                foreach (var kv in snapBank) pool1.TempElements[kv.Key] = kv.Value;
                // 战场残留（沉睡生物/同伴/靶子）送墓清理，不污染后续段落
                foreach (var pl in new[] { p1, p2 })
                    foreach (var c in core.ZoneManager.GetCards(pl, Zone.Battlefield)
                                 .Where(c => c.ID.StartsWith("VERIFY_SLEEP")).ToList())
                        core.ZoneManager.MoveCard(c, pl, Zone.Battlefield, Zone.Graveyard);
            }
        }


    }
}
