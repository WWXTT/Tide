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
        // ======================================== 分支体系正规化（2026-09-13 定案） ========================================

        /// <summary>
        /// 固定分支门附加费（伤害命中1/击杀2/宣言命中2，灰；奖励原子 0 费）+ 动态分支引擎端到端：
        /// 倒计时（奖励推导费换算回合，1费=1回合；归零发奖并重置）/ 运势（2d6 双&gt;x，x=1 钉种子 20 回合内必中）/
        /// 拼抢（双方牌库各随机取样一张生物比攻击力，差额≥门槛；只读取样；无生物=0）。
        /// </summary>
        private static void TestBranchEngines(GameCore core, Player p1, Player p2)
        {
            EnsureMainPhase(core, p1);

            // ---- 1. 固定分支条件附加费（2026-10-05 载荷口径：槽级 Branch 载荷承载条件+Then）----
            CardCore.EffectDefinition GateDef(string gateId)
            {
                var data = new CardEffectData
                {
                    Id = "VERIFY_GATE_" + gateId,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        // 产出条件族（DmgKillsTarget/DeclareHit）走 Outcome 载荷——与 converter 折叠归类同源；
                        // 局面门走 Gate 载荷（2026-10-09 还原：达标奖励/不达标无事）
                        CardCore.ComposerCatalog.IsOutcomeCondition(gateId)
                            ? OutcomeAtom(CardCore.AtomicEffectType.DealDamage, 3, gateId,
                                AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1))
                            : GateAtom(CardCore.AtomicEffectType.DealDamage, 3, gateId,
                                AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                    },
                };
                return CardEffectConverter.ConvertOne(data, "VERIFY_GATE");
            }
            int GrayOf(CardCore.EffectDefinition d) => (int)CardCore.CostDerivationService.DeriveElementCosts(d)[CardCore.ManaType.Gray];
            int BlueOf(CardCore.EffectDefinition d) => (int)CardCore.CostDerivationService.DeriveElementCosts(d)[CardCore.ManaType.Blue];
            // 2026-09-14 用户口径定案（废除 09-13 灰费）：分支=纯校验上限，零计价——奖励免费，条件不产生任何费用
            Assert(GrayOf(GateDef("DmgKillsTarget")) == 0, "产出条件零计价：击杀门不产生灰费（奖励免费）");
            Assert(GrayOf(GateDef("DeclareHit")) == 0, "产出条件零计价：宣言门不产生灰费");
            Assert(GrayOf(GateDef("LifeBelowOpp")) == 0, "局面门零计价：有限分支还原后同口径（奖励免费）");
            Assert(BlueOf(GateDef("DmgKillsTarget")) == 0, "条件奖励免费：then 抽1（锚蓝2）不计入费用");
            CardCore.EffectDefinition SubGateDef()
            {
                var data = new CardEffectData
                {
                    Id = "VERIFY_GATE_SUB",
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        OutcomeAtom(CardCore.AtomicEffectType.DealDamage, 3, "DmgKillsTarget",
                            AtomRefs.New(CardCore.AtomicEffectType.Heal, value: 2)), // 锚1（回2命=1费）< 门预算2，合法
                    },
                };
                return CardEffectConverter.ConvertOne(data, "VERIFY_GATE_SUB");
            }
            Assert(GrayOf(SubGateDef()) == 0 && CardCore.CostDerivationService.DeriveElementCosts(SubGateDef())
                   [CardCore.ManaType.Green] == 0,
                   "奖励低于预算同样零计价（预算只是放置校验上限，不是收费）");

            // ---- 1b. 护甲部分吸收（毒刺/冰晶改写族 2026-10-15 整体退役——「剩余改写」断言随退；
            //      本段改钉现行护甲语义：逐层吸收、剩余照常落血）----
            var stingSrc = SpawnTier(core, p1, 3, 3);
            var stingTgt = SpawnTier(core, p2, 3, 5);
            // 防护层优先：圣盾完全挡住（全额吸收、盾层消耗）
            var shielded = SpawnTier(core, p2, 3, 5);
            shielded.AddCounters(CardCore.Attribute.CounterRules.DivineShieldCounter, 1, shielded); // 圣盾已指示物化
            int shieldLife = shielded.GetLife();
            CardCore.Attribute.KeywordRules.ApplyDamage(stingSrc, shielded, 3, true);
            Assert(shielded.GetLife() == shieldLife
                   && shielded.GetCounterCount(CardCore.Attribute.CounterRules.DivineShieldCounter) == 0,
                   "防护优先：圣盾完全挡住（盾层消耗、无落血）");
            RetireCards(core, p2, shielded);

            // 部分吸收：护甲 2 挡 3 伤中的 2 → 剩余 1 照常落血（护甲耗尽）
            var armoredTgt = SpawnTier(core, p2, 3, 5);
            armoredTgt.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter, 2);
            int armoredLife = armoredTgt.GetLife();
            CardCore.Attribute.KeywordRules.ApplyDamage(stingSrc, armoredTgt, 3, true);
            Assert(armoredTgt.GetLife() == armoredLife - 1
                   && armoredTgt.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter) == 0,
                   $"部分吸收：护甲逐层吃掉 2、剩余 1 照常落血（护甲耗尽）——实际 life {armoredLife}→{armoredTgt.GetLife()} 护甲×{armoredTgt.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter)}");
            RetireCards(core, p2, armoredTgt);
            RetireCards(core, p1, stingSrc);

            // 巨构（原无实体；2026-12-03 更名+关键词化回归，表行 6c38edaa ID 冻结随迁关键词表）：
            // 持有期间每次受到的伤害固定变为 1——战斗+非战斗同口；关键词全轨取代不叠加
            var wardUnit = SpawnTier(core, p1, 2, 5);
            wardUnit.AddKeyword(CardCore.Attribute.KeywordRules.Spellban, CardCore.KeywordLane.Temp, wardUnit);
            int wardLife = wardUnit.GetLife();
            CardCore.Attribute.KeywordRules.ApplyDamage(p2, wardUnit, 3, false);
            Assert(wardUnit.GetLife() == wardLife - 1, "巨构：非战斗伤害变为 1");
            CardCore.Attribute.KeywordRules.ApplyDamage(p2, wardUnit, 3, true);
            Assert(wardUnit.GetLife() == wardLife - 2, "巨构：战斗伤害同为 1（累计 -2）");
            RetireCards(core, p1, wardUnit);

            // 无实体（2026-12-03 新关键词，绿8 表行 78d75f5e）：受到的**战斗伤害**为 0（效果伤害照常）
            var incorUnit = SpawnTier(core, p1, 2, 5);
            incorUnit.AddKeyword(CardCore.Attribute.KeywordRules.Incorporeal, CardCore.KeywordLane.Temp, incorUnit);
            int incorLife = incorUnit.GetLife();
            CardCore.Attribute.KeywordRules.ApplyDamage(p2, incorUnit, 3, true);
            Assert(incorUnit.GetLife() == incorLife, "无实体：战斗伤害清零");
            CardCore.Attribute.KeywordRules.ApplyDamage(p2, incorUnit, 3, false);
            Assert(incorUnit.GetLife() == incorLife - 3, "无实体：效果伤害照常全额（累计 -3）");
            RetireCards(core, p1, incorUnit);

            // 绝缘体（2026-11-09 用户口径：**全部指示物不拦添加**——层照常落账，效果走效果口径
            // 读数压制；失效/沉睡两个压制源=死层：层照常落账并正常倒数，但不横置、不拦重置、
            // 不压自动/主动，正反序一致）。
            var insUnit = SpawnTier(core, p1, 2, 5);
            insUnit.AddKeyword(CardCore.Attribute.KeywordRules.Insulator, CardCore.KeywordLane.Temp, insUnit);
            var insCtl = SpawnTier(core, p1, 2, 5);
            insUnit.AddCounters(CardCore.Attribute.KeywordRules.FreezeCounter, 2, p2);
            Assert(insUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 2
                   && insUnit.GetEffectiveCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 0,
                   "绝缘体：敌方冻结层照常落账（不拦添加），效果读数压制为 0");
            insUnit.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter, 1, p1);
            Assert(insUnit.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter) == 1
                   && insUnit.GetEffectiveCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter) == 0,
                   "绝缘体：己方护甲同样入账无己/敌豁免，效果读 0");
            insCtl.AddCounters(CardCore.Attribute.KeywordRules.FreezeCounter, 2, p2);
            Assert(insCtl.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 2
                   && insCtl.GetEffectiveCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 2,
                   "绝缘体对照：无关键词单位冻结正常上 2 层且生效");

            // 失效层：照常落账 + 零效果（正序）
            var insNull = SpawnTier(core, p1, 2, 5);
            insNull.AddKeyword(CardCore.Attribute.KeywordRules.Insulator, CardCore.KeywordLane.Temp, insNull);
            int nullDelta = insNull.AddCounters(CardCore.Attribute.CounterRules.NullifyCounter, 1, p2);
            Assert(nullDelta == 1
                   && insNull.GetCounterCount(CardCore.Attribute.CounterRules.NullifyCounter) == 1
                   && insNull.HasKeyword(CardCore.Attribute.KeywordRules.Insulator)
                   && !CardCore.Attribute.SuppressRules.IsAutoSuppressed(insNull),
                   $"绝缘体：失效层照常落账、零效果（+{nullDelta} 层；绝缘体仍真、自动效果不被压）");

            // 沉睡层（真实原子口）：照常落账、不横置、不拦重置、不压效果
            var insSleep = SpawnTier(core, p1, 2, 5);
            insSleep.AddKeyword(CardCore.Attribute.KeywordRules.Insulator, CardCore.KeywordLane.Temp, insSleep);
            new SleepHandler().Execute(
                new AtomicEffectInstance { Type = AtomicEffectType.Sleep, Value = 1 },
                new EffectExecutionContext
                {
                    Source = p2, Controller = p2,
                    Targets = new List<Entity> { insSleep },
                    ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                });
            Assert(insSleep.GetCounterCount(CardCore.Attribute.KeywordRules.SleepCounter) == 1
                   && !insSleep.IsTapped()
                   && insSleep.GetEffectiveCounterCount(CardCore.Attribute.KeywordRules.SleepCounter) == 0
                   && !CardCore.Attribute.SuppressRules.IsAutoSuppressed(insSleep),
                   "绝缘体：沉睡层照常落账、不横置、零效果");
            Assert(!CardCore.Attribute.SleepFreezeUntapBlockRule.Instance.BlocksUntap(insSleep),
                   "绝缘体：沉睡层不拦重置（效果口径）");

            // 反序：先失效后获绝缘——失效层转死层，绝缘体不被压
            var lateIns = SpawnTier(core, p1, 2, 5);
            lateIns.AddCounters(CardCore.Attribute.CounterRules.NullifyCounter, 1, p2);
            lateIns.AddKeyword(CardCore.Attribute.KeywordRules.Insulator, CardCore.KeywordLane.Temp, lateIns);
            Assert(lateIns.GetCounterCount(CardCore.Attribute.CounterRules.NullifyCounter) == 1
                   && lateIns.HasKeyword(CardCore.Attribute.KeywordRules.Insulator)
                   && !CardCore.Attribute.SuppressRules.IsAutoSuppressed(lateIns),
                   "绝缘体反序：先失效后获绝缘——失效层被无效化（正反序一致）");

            // 时序：先沉睡后获绝缘——沉睡转死层，绝缘体立刻生效，其后新加冻结照常落账但效果读 0
            var insOrder = SpawnTier(core, p1, 2, 5);
            insOrder.AddCounters(CardCore.Attribute.KeywordRules.SleepCounter, 1, p2);
            insOrder.AddKeyword(CardCore.Attribute.KeywordRules.Insulator, CardCore.KeywordLane.Temp, insOrder);
            int orderFreeze = insOrder.AddCounters(CardCore.Attribute.KeywordRules.FreezeCounter, 1, p2);
            Assert(orderFreeze == 1
                   && insOrder.HasKeyword(CardCore.Attribute.KeywordRules.Insulator)
                   && insOrder.GetEffectiveCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 0,
                   "绝缘体反序：先沉睡后获绝缘——沉睡转死层，其后冻结照常落账但效果读 0");
            RetireCards(core, p1, insUnit);
            RetireCards(core, p1, insCtl);
            RetireCards(core, p1, insNull);
            RetireCards(core, p1, insSleep);
            RetireCards(core, p1, lateIns);
            RetireCards(core, p1, insOrder);

            // ---- 2. 倒计时（槽级载荷）：奖励推导费换算回合；归零发奖并重置 ----
            // 引擎宿主用真实生物（0/0 结界会在 DrainStack 的 SBA 泵里被"防御归零"送墓——死亡计数段同款教训）
            var cdData = new CardData
            {
                ID = "VERIFY_ENGINE_CD", CardName = "验证倒计时", Supertype = Cardtype.Creature, Power = 3, Life = 3,
            };
            cdData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_CD_MAIN",
                // 主动时机=主干不随施放/入场自动结算（主动轮询制）——引擎宿主惰性化：
                // BranchEngines 只扫 def.Effects 的 Branch 载荷，主干 DrawCard 不在场外偷跑
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    // 主干=抽1（宿主原子，不入场不结算）；倒计时载荷 Then=抽1（锚价 2 → 2 回合）
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.Countdown, 0,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var cdCard = new CardWrapper(cdData);
            cdCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(cdCard, p1), "倒计时：引擎宿主入场");

            int deckBefore = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            // 入场挂 2 层（奖励锚价 2 → 2 回合）→ 每回合开始 -1 → 归零发奖（抽1）→ 重置回 2。
            // 拦截器跳过回合自动化（防回合抽牌污染牌库读数——拼抢段同款口径）
            {
                var cdDef = CardEffectConverter.ConvertAll(cdData.Effects, cdData.ID)
                    .FirstOrDefault(d => d?.Effects != null && d.Effects.Any(a =>
                        a?.Branch?.EngineKind == CardCore.BranchEngineKind.Countdown));
                Crumb($"cd debug: CountdownTurns={cdDef?.Effects.FirstOrDefault(a => a?.Branch != null)?.Branch.CountdownTurns} counterAtStart={cdCard.GetCounterCount(CardCore.Attribute.CounterRules.CountdownCounter)} deck={deckBefore}");
            }
            var cdShield = new TurnStartAutomationShield();
            RuleHooks.RegisterTurnStartInterceptor(cdShield);
            try
            {
                // 2026-10-26 精准切分：回合自动化（含回合抽牌）已迁 RunStandbyAutomation——合成
                // TurnStartEvent 不再触发抽牌，倒计时 tick 显式调用（隔离盾随之只挡显式自动化路径；
                // 新语义=跳过闸连倒计时一并跳，本段隔离口径已由显式 tick 取代）
                CardCore.BranchEngines.RunCountdownTick(p1);
                GameActions.DrainStack(core);
                Crumb($"cd after t1: counter={cdCard.GetCounterCount(CardCore.Attribute.CounterRules.CountdownCounter)} deckNow={core.ZoneManager.GetCards(p1, Zone.Deck).Count}");
                Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == deckBefore
                       && cdCard.GetCounterCount(CardCore.Attribute.CounterRules.CountdownCounter) == 1,
                       "倒计时：首回合 2→1 未归零不发奖（tick 显式调用，牌库只受引擎影响）");
                CardCore.BranchEngines.RunCountdownTick(p1);
                GameActions.DrainStack(core);
            }
            finally { RuleHooks.UnregisterTurnStartInterceptor(cdShield); }
            // 倒计时发射窗=持有者准备阶段（引擎头预设默认 OnStandbyPhase——2026-11-14 档位制起
            // OnTurnStart 不再归一，只有显式声明才走回合开始）：归零自动发奖（抽1）并重挂回初值。
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == deckBefore - 1,
                   $"倒计时：归零自动发奖抽1（引擎发射窗=准备相位）——诊断 deck {deckBefore}→{core.ZoneManager.GetCards(p1, Zone.Deck).Count}");
            Assert(cdCard.GetCounterCount(CardCore.Attribute.CounterRules.CountdownCounter) == 2,
                   "倒计时：归零后重置回初值（2 层——奖励锚价 2 换算）");
            core.ZoneManager.MoveCard(cdCard, p1, Zone.Battlefield, Zone.Graveyard); // 清场（换区清计数）

            // ---- 3. 运势（槽级载荷）：2d6 双 > x；x 费灰；x=1 钉种子 20 回合内必中 ----
            var luckData = new CardData
            {
                ID = "VERIFY_ENGINE_LUCK", CardName = "验证运势", Supertype = Cardtype.Creature, Power = 3, Life = 3,
            };
            luckData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_LUCK_MAIN",
                // 2026-10-16 解绑：掷骰随**声明时机**的事件驱动（OnRoutedEvent）——须 OnTurnStart
                // 才会在回合事件上评估（Activate 无对应事件永不会被掷）；主干改 ModifyPower（抽牌
                // 主干会每回合自动抽 1 污染牌库读数——OnTurnStart 宿主无法再用主动惰性化）
                TriggerTiming = (int)CardCore.TriggerTiming.OnTurnStart,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    // 干干须为**表行原子**（ModifyPower 系运行时原子无表行——refId 解析失败会被
                    // 转换器整颗剔除、载荷陪葬）；Heal 0 无牌库/生命可观察副作用。
                    //（2026-12-03：Grant 关键词原子已禁入效果层，原 GrantTaunt 夹具改 Heal 0。）
                    EngineAtom(CardCore.AtomicEffectType.Heal, 0, CardCore.BranchEngineKind.LuckRoll, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var luckDef = CardEffectConverter.ConvertOne(luckData.Effects[0], luckData.ID);
            int luckGray = (int)CardCore.CostDerivationService.DeriveElementCosts(luckDef)[CardCore.ManaType.Gray];
            Assert(luckGray == 0, "运势计价（2026-09-15 废灰费）：x=纯概率门槛，零计价（奖励原子 0 费）");

            var luckCard = new CardWrapper(luckData);
            luckCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(luckCard, p1), "运势：引擎宿主入场");
            deckBefore = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            GameRng.Reseed(20260913);
            bool luckHit = false;
            var luckEvents = new List<string>();
            void OnLuckApplied(CardCore.KeywordAppliedEvent e) { if (e?.Keyword == "运势") luckEvents.Add(e.Detail); }
            int luckTurnStarts = 0; int luckAdvanceFails = 0;
            void OnLuckTurnStart(TurnStartEvent e) => luckTurnStarts++;
            EventManager.Instance.Subscribe<CardCore.KeywordAppliedEvent>(OnLuckApplied);
            EventManager.Instance.Subscribe<TurnStartEvent>(OnLuckTurnStart);
            var luckShield = new TurnStartAutomationShield();
            RuleHooks.RegisterTurnStartInterceptor(luckShield); // 隔离回合抽牌——只测引擎自身发奖
            try
            {
                for (int i = 0; i < 20 && !luckHit; i++)
                {
                    // 裸 EventManager.Publish 不走路由（GameCore.PublishEventRouted）——掷骰评估
                    // 须真实回合流转，TurnStartEvent 才会经 GameCore 路由到 BranchEngines
                    var luckTurnPlayer = core.TurnEngine.TurnPlayer;
                    GameActions.SkipElementPool(core, luckTurnPlayer);
                    if (!EndTurnPumped(core, luckTurnPlayer)) luckAdvanceFails++;
                    GameActions.DrainStack(core);
                    if (core.ZoneManager.GetCards(p1, Zone.Deck).Count < deckBefore) luckHit = true;
                }
            }
            finally
            {
                RuleHooks.UnregisterTurnStartInterceptor(luckShield);
                EventManager.Instance.Unsubscribe<CardCore.KeywordAppliedEvent>(OnLuckApplied);
                EventManager.Instance.Unsubscribe<TurnStartEvent>(OnLuckTurnStart);
            }
            Crumb($"luck diag: turnStarts={luckTurnStarts} advanceFails={luckAdvanceFails} hits={luckEvents.Count}");
            Assert(luckHit, $"运势运行时：x=1（25/36 命中）真实回合流转 20 回合内至少中一次并执行奖励（掷骰随声明时机事件——2026-10-16 解绑；诊断：回合事件×{luckTurnStarts} 推进失败×{luckAdvanceFails} 命中×{luckEvents.Count}）");
            core.ZoneManager.MoveCard(luckCard, p1, Zone.Battlefield, Zone.Graveyard);

            // ---- 4. 拼抢（槽级载荷·2026-11-18 改版）：双方手牌各暗选舍弃一张卡（可拒绝=费用0），
            //      己方舍弃费用−对手舍弃费用（封顶6）≥ 门槛；抉择卡取最高分支费用 ----
            var clashData = new CardData
            {
                ID = "VERIFY_ENGINE_CLASH", CardName = "验证拼抢", Supertype = Cardtype.Creature, Power = 3, Life = 3,
            };
            clashData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_CLASH_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active, // 引擎宿主惰性化（同倒计时段注）
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.Clash, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var clashDef = CardEffectConverter.ConvertOne(clashData.Effects[0], clashData.ID);
            int clashGray = (int)CardCore.CostDerivationService.DeriveElementCosts(clashDef)[CardCore.ManaType.Gray];
            Assert(clashGray == 0, "拼抢计价（2026-09-15 门槛制）：门槛=奖励锚价（运行时差额≥门槛判），零计价");
            int clashThreshold = CardCore.CostDerivationService.RewardThresholdOf(
                clashDef.Effects[0].Branch.Then, clashDef.Effects[0].Branch.EffectId);
            Assert(clashThreshold == 2, $"拼抢门槛夹具前提：then=抽1 锚价 2（实际 {clashThreshold}）");

            // 2026-11-18 改版（手牌暗舍弃比费用）：确定性夹具——清双方牌库与手牌（移入墓地；后续
            // 2026-09-22 段前有 PadDeck 15 张兜底），双方手牌各置唯一弃子（p1 高费 9/1 / p2 零费 0/1）、
            // p1 牌库置 1 张抽牌填充 → 代选策略（发起方弃最高费≥门槛才弃、应对方恒弃最高费）→
            // 差额 = cM−0 ≥ 门槛 2 → 必中；奖励=抽 1（牌库 −1）；弃子真实落墓（非只读展示）。
            foreach (var c in core.ZoneManager.GetCards(p1, Zone.Deck).ToList())
                core.ZoneManager.MoveCard(c, p1, Zone.Deck, Zone.Graveyard);
            foreach (var c in core.ZoneManager.GetCards(p2, Zone.Deck).ToList())
                core.ZoneManager.MoveCard(c, p2, Zone.Deck, Zone.Graveyard);
            foreach (var c in core.ZoneManager.GetCards(p1, Zone.Hand).ToList())
                core.ZoneManager.MoveCard(c, p1, Zone.Hand, Zone.Graveyard);
            foreach (var c in core.ZoneManager.GetCards(p2, Zone.Hand).ToList())
                core.ZoneManager.MoveCard(c, p2, Zone.Hand, Zone.Graveyard);
            System.Func<CardData, int> costOf = d =>
            {
                CardCore.CardCostService.EnsureCost(d);
                return CardCore.ElementPaymentValidator.NormalizeBill(d.Cost).Values.Sum();
            };
            var topMine = new CardData { ID = "VERIFY_CLASH_TOP_M", CardName = "拼抢弃子M",
                Supertype = Cardtype.Creature, Power = 9, Life = 1 };
            var topFoe = new CardData { ID = "VERIFY_CLASH_TOP_F", CardName = "拼抢弃子F",
                Supertype = Cardtype.Creature, Power = 0, Life = 1 };
            int myCost = costOf(topMine), foeCost = costOf(topFoe);
            Assert(myCost >= clashThreshold, $"拼抢夹具前提：发起方弃子费 {myCost} ≥ 门槛 {clashThreshold}");
            Assert(foeCost == 0, $"拼抢夹具前提：应对方弃子 0 费（实际 {foeCost}）");
            core.ZoneManager.GetZoneContainer(p1).Add(new CardWrapper(topMine), Zone.Hand, DeckPosition.Top);
            core.ZoneManager.GetZoneContainer(p2).Add(new CardWrapper(topFoe), Zone.Hand, DeckPosition.Top);
            var clashDraw = new CardData { ID = "VERIFY_CLASH_DRAW", CardName = "拼抢抽牌填充",
                Supertype = Cardtype.Creature, Power = 0, Life = 1 };
            core.ZoneManager.GetZoneContainer(p1).Add(new CardWrapper(clashDraw), Zone.Deck, DeckPosition.Top);

            var clashCard = new CardWrapper(clashData);
            clashCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(clashCard, p1), "拼抢：引擎宿主入场");
            deckBefore = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            Crumb($"clash pre: myCost={myCost} foeCost={foeCost} threshold={clashThreshold} p1deck={deckBefore}");
            // 2026-10-09 触发改版：拼抢由攻击宣言触发（仅攻击方战场引擎卡·无限次，无回合自动化干扰）——
            // 攻击宣言无回合抽牌副作用，无需拦截器。2026-11-08 阶段3：评估自 AttackDeclarationEvent
            // 总线订阅迁 GameCore.PublishEventRouted 钩子（OnRoutedEvent·归属=攻击方）——裸
            // EventManager.Publish 只进总线不再触发引擎，须反射 internal 路由单口发布（同效果光环段
            // FireTap 先例）。2026-11-18 改版：无头（Current==null）暗选链同步完成——发布口返回时
            // 弃牌已落墓、奖励已执行，断言可直接读区。
            var clashPublish = typeof(GameCore).GetMethod("PublishEventRouted",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert(clashPublish != null, "拼抢段前提：GameCore.PublishEventRouted 可反射（internal 事件路由单口）");
            clashPublish.Invoke(core, new object[] { new AttackDeclarationEvent { AttackingPlayer = p1 }, false });
            GameActions.DrainStack(core);
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == deckBefore - 1,
                $"拼抢运行时（2026-11-18 改版：攻击宣言·手牌暗舍弃比费用）：{myCost} − {foeCost} = {myCost - foeCost} ≥ 门槛 {clashThreshold} → 执行奖励（抽 1，牌库 −1）");
            Assert(core.ZoneManager.GetCards(p1, Zone.Graveyard).Any(c =>
                       (c as CardWrapper)?.GetData()?.ID == "VERIFY_CLASH_TOP_M"),
                "拼抢：发起方弃子真实落墓（舍弃=弃牌入墓，非只读展示）");
            Assert(core.ZoneManager.GetCards(p2, Zone.Graveyard).Any(c =>
                       (c as CardWrapper)?.GetData()?.ID == "VERIFY_CLASH_TOP_F"),
                "拼抢：应对方弃子真实落墓（应对方代选=恒弃最高费）");
            core.ZoneManager.MoveCard(clashCard, p1, Zone.Battlefield, Zone.Graveyard);

            // ======================================== 2026-09-22 定案：死亡计数 / 元素充盈 / 状态门 / 改写门 =======

            // 本段抽牌断言密集——牌库保底（见 PadDeck 注释：抽干=净 0 / 疲劳判负两类失效模式）
            PadDeck(core, p1, 15, "VERIFY_0922_P1_");
            PadDeck(core, p2, 15, "VERIFY_0922_P2_");

            // ---- 5. 死亡计数增幅（2026-11-20 原子属性化；2026-11-24 口径更新）：**只在手牌中累计**
            //      ——双方生物每死 1 只 +1，**无满值**（旧「增幅档满 9 / 普通档满 6」随用户 2026-11-24
            //      定案取消）；**奖励引擎退役**——不再有门槛→Then 奖励（死亡零抽牌）；进战场**冻结**
            //      （手牌→战场换区保留计数，场上死亡不再累计）；离场**清零**（战场→任何区清，含回手）；
            //      计数留作该卡 {value} 原子的增幅：执行期 bonus = floor(计数 / 每 +1 value 的费)
            //      （1死亡=1费，单价随原子行，不封顶），经 EffectHandlerRegistry 临时加到 value、
            //      结算后还原；计价侧开启标记（原子属性 deathToll）= 基价 +2 平费
            //      （CostDerivationService.DeathTollEnableFee——旧 ×4 总费口径退役）。----
            var tollData = new CardData
            {
                ID = "VERIFY_ENGINE_TOLL", CardName = "验证死亡计数增幅", Supertype = Cardtype.Creature, Power = 3, Life = 3,
            };
            tollData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_TOLL_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active, // 宿主惰性化（同倒计时段注）——增幅标记不随施放/入场自动结算
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    AmpAtom(CardCore.AtomicEffectType.DealDamage, 2), // 2 伤 + deathToll 开启（+2 平费计价）
                },
            });
            var tollDef = CardEffectConverter.ConvertOne(tollData.Effects[0], tollData.ID);
            Assert(tollDef.Effects.Count == 1 && tollDef.Effects[0].DeathToll
                   && tollDef.Effects[0].Branch == null,
                   "死亡计数增幅：原子属性 DeathToll 直通、无分支载荷（旧 engine=DeathToll 分支装载期剥离——奖励引擎退役）");
            var tollAtom = tollDef.Effects[0];
            // 计价（2026-11-10 定案）：增幅标记原子费 = 基准 ×4；增幅费口 AmplificationFeeOf = +3×正常总费
            var plainTollDef = CardEffectConverter.ConvertOne(new CardEffectData
            {
                Id = "VERIFY_TOLL_PLAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                AtomicEffects = new List<AtomicEffectEntry> { AtomRefs.New(CardCore.AtomicEffectType.DealDamage, 2) },
            }, tollData.ID);
            float tollAmpFee = CardCore.CostDerivationService.ComputeAtomCostByColor(
                tollAtom, tollDef, null,
                CardCore.Attribute.AtomicEffectTable.GetByHashId(tollAtom.RowHashId)).Values.Sum();
            float tollPlainFee = CardCore.CostDerivationService.ComputeAtomCostByColor(
                plainTollDef.Effects[0], plainTollDef, null,
                CardCore.Attribute.AtomicEffectTable.GetByHashId(plainTollDef.Effects[0].RowHashId)).Values.Sum();
            Assert(tollPlainFee > 0f
                   && System.Math.Abs(tollAmpFee - tollPlainFee - CardCore.CostDerivationService.DeathTollEnableFee) < 0.01f,
                   $"死亡计数计价：开启费=基价+2（实际 amp={tollAmpFee:0.##} plain={tollPlainFee:0.##}）——旧「×4 总费 / 引擎零计价」口径均退役");
            Assert(System.Math.Abs(CardCore.CostDerivationService.AmplificationFeeOf(tollAtom, tollDef, null)
                       - CardCore.CostDerivationService.DeathTollEnableFee) < 0.01f,
                   "死亡计数计价：开启费口 AmplificationFeeOf = +2（与基价+2 口径同源）");

            // 运行时：A=DealDamage 宿主；B=Heal 宿主（同为 deathToll 开启——属性化后无档位之分）——双双入手（计数载体=手牌）
            var tollCard = new CardWrapper(tollData);
            tollCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(tollCard, p1), "死亡计数：宿主 A 占位入场（转手前置）");
            core.ZoneManager.MoveCard(tollCard, p1, Zone.Battlefield, Zone.Hand); // 载体进手牌
            var toll6Data = new CardData
            {
                ID = "VERIFY_ENGINE_TOLL6", CardName = "验证死亡计数第二宿主", Supertype = Cardtype.Creature, Power = 3, Life = 3,
            };
            toll6Data.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_TOLL6_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    AmpAtom(CardCore.AtomicEffectType.Heal, 1), // 第二宿主：Heal 1 + deathToll（旧「普通档 engineParam=0」档位退役）
                },
            });
            var toll6Card = new CardWrapper(toll6Data);
            toll6Card.SetController(p1);
            Assert(CardEffectConverter.ConvertOne(toll6Data.Effects[0], toll6Data.ID).Effects[0].DeathToll,
                   "死亡计数：第二宿主原子属性 DeathToll 直通（无档位——旧 engineParam=0/9 双档退役）");
            core.ZoneManager.TryAddToBattlefield(toll6Card, p1);
            core.ZoneManager.MoveCard(toll6Card, p1, Zone.Battlefield, Zone.Hand);

            int deckAtToll = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            System.Func<int> tollCount = () =>
                tollCard.GetCounterCount(CardCore.Attribute.CounterRules.DeathTollCounter);
            System.Func<int> toll6Count = () =>
                toll6Card.GetCounterCount(CardCore.Attribute.CounterRules.DeathTollCounter);
            System.Func<string> tollState = () =>
                $"A={tollCount()} B={toll6Count()} deck={core.ZoneManager.GetCards(p1, Zone.Deck).Count} tollZone={tollCard.GetZone()}";
            int tollKillSeq = 0;
            void TollKill()
            {
                var victim = tollKillSeq % 2 == 0 ? SpawnTier(core, p2, 1, 1) : SpawnTier(core, p1, 1, 1); // 双方交替死
                tollKillSeq++;
                CardCore.Attribute.KeywordRules.ApplyDamage(tollKillSeq % 2 == 1 ? p2 : p1, victim, 99, false);
                core.SBAEngine.CheckAndExecute(); // 直接 ApplyDamage 不经栈——手动泵 SBA 送墓（标死→死透→CardDestroyEvent）
                Crumb($"toll kill{tollKillSeq}: " + tollState());
            }
            TollKill(); TollKill(); // 对手侧 + 己方各 1 死
            Assert(tollCount() == 2 && toll6Count() == 2
                   && core.ZoneManager.GetCards(p1, Zone.Deck).Count == deckAtToll,
                   "死亡计数：手牌累计双方生物死亡（对手/己方各 +1 → A=2 B=2）——死亡零抽牌（奖励引擎退役）");
            for (int i = 0; i < 8; i++) TollKill(); // 累计 10 死：无满值（2026-11-24 取消上限）
            Assert(tollCount() == 10 && toll6Count() == 10
                   && core.ZoneManager.GetCards(p1, Zone.Deck).Count == deckAtToll,
                   $"死亡计数：累计无上限（10 死后 A=10 B=10——旧「满 9/满 6」封顶口径退役）——实际 {tollState()}");
            core.ZoneManager.MoveCard(tollCard, p1, Zone.Hand, Zone.Battlefield); // 进战场
            Assert(tollCount() == 10, "死亡计数：手牌→战场换区**保留**计数（冻结载体——ClearAll(Hand,Battlefield) 豁免口）");
            TollKill(); // 场上死亡：A 已冻结不加；B 仍在手牌继续累计
            Assert(tollCount() == 10 && toll6Count() == 11,
                   "死亡计数：进战场后冻结——场上死亡不再累计（EvaluateDeathTollCounters 只扫手牌；B 无满值继续 +1）");

            // 增幅消费：执行 A 的 {value} 原子（DealDamage 2）——bonus=floor(计数/每+1费) 临时加值（不封顶）
            var bigVictim = SpawnTier(core, p2, 0, 99); // 大血靶（不会死于本段伤害；无封顶后 bonus 可超 20）
            float tollStep = CardCore.CostDerivationService.ValueStepFee(tollAtom, tollDef);
            int tollBonus = tollStep > 0.0001f ? (int)System.Math.Floor(10f / tollStep) : 0; // A 计数=10（冻结在读数上）
            Crumb($"toll amplification: step={tollStep:0.###} deaths=10 → bonus={tollBonus}");
            System.Func<int> AmpDeal = () =>
            {
                int before = bigVictim.GetLife();
                Assert(CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(tollAtom, new EffectExecutionContext
                {
                    Source = p1, Controller = p1, CastCard = tollCard, ResolvingEffect = tollDef, // 增幅单价 ValueStepFee 读 def——缺此位则 step=0 零增幅
                    Targets = new List<Entity> { bigVictim },
                    ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                }), "死亡计数增幅：DealDamage 经执行器结算（handler 就绪）");
                return before - bigVictim.GetLife();
            };
            int ampDamage = AmpDeal();
            Assert(ampDamage == 2 + tollBonus && tollBonus > 0
                   && tollAtom.Value == 2,
                   $"死亡计数增幅：执行期 value 2+{tollBonus}（bonus=floor(10/step={tollStep:0.##}) 不封顶——旧 min(9) 随满值退役；实际伤害 {ampDamage}）——结算后原子 value 还原 2");
            core.ZoneManager.MoveCard(tollCard, p1, Zone.Battlefield, Zone.Hand); // 离场 → 清零
            Assert(tollCount() == 0, "死亡计数：离场清零（战场→手：ClearAll 无豁免——增幅随计数消失）");
            Assert(AmpDeal() == 2,
                   "死亡计数增幅：离场清零后执行同原子——零增幅回落基础 2（计数=增幅的唯一来源）");
            core.ZoneManager.MoveCard(tollCard, p1, Zone.Hand, Zone.Graveyard);
            core.ZoneManager.MoveCard(toll6Card, p1, Zone.Hand, Zone.Graveyard);

            // ---- 6. 元素充盈（2026-11-18 第三版·己方施放法术后只评估施放者本人）：
            //      连锁结算完成（NoteCastSettled 记账 → StackEngine.FinishResolution 稳定点
            //      FlushCardCastSettled）对「施放者本人 ∧ 施放物是**法术**」评估其场上引擎：
            //      双方剩余元素总量（GetRemainingElementTotal=未横置地牌+钱包，支付先扣后算）
            //      之差（封顶 6）**≥** 门槛（Then 锚价推导）即触发；无每回合次数闸——结界宿主每次
            //      触发扣 1 耐久（耐久买次数），同差可重复；生物宿主 2026-12-03 起触发批末横置，
            //      同回合第二次施放时已横置→不再评估（本段要跑多次阶梯，故宿主统一用结界）。
            //      对手施放/结界生物施放/非施放支付均不评估（第三版断链面）。
            //      历史：2026-11-06「双方施放·双方评估」→ 2026-11-14 ≥x → 2026-11-18 第三版定稿。----
            // 引擎宿主用**耐久结界**（2026-12-03 宿主矩阵：结界承载引擎载荷=每次奖励扣 1 耐久，
            // 可同回合多次；生物宿主首次奖励后横置，下一次施放不再触发）。SBA 零防御只对活体生物生效——
            // 结界（无生命单位）不会因攻/防为 0 被收尸，故耐久宿主可长期驻场（旧“0/0 结界收尸”注记已作废）。
            var surgeData = new CardData
            {
                ID = "VERIFY_ENGINE_SURGE", CardName = "验证元素充盈", Supertype = Cardtype.Enchantment, Durability = 40,
            };
            surgeData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_SURGE_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active, // 引擎宿主惰性化（同倒计时段注）
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.ManaSurplus, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var surgeCard = new CardWrapper(surgeData);
            surgeCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(surgeCard, p1), "元素充盈：引擎宿主入场");
            // 门槛 6 宿主（Then=3×DrawCard1 锚价 6）提前入场——阶梯从差 6 起步，全程参与评估
            var surgeData2 = new CardData
            {
                ID = "VERIFY_ENGINE_SURGE2", CardName = "验证充盈封顶", Supertype = Cardtype.Enchantment, Durability = 40,
            };
            surgeData2.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_SURGE2_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active, // 引擎宿主惰性化（同上）
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.ManaSurplus, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var surgeCard2 = new CardWrapper(surgeData2);
            surgeCard2.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(surgeCard2, p1), "元素充盈：封顶宿主入场");
            // 第二门槛2宿主（TriggerLimitPerTurn=1 历史列留档——2026-11-13 起无运行时消费，同差重复证据）
            var cappedData = new CardData
            {
                ID = "VERIFY_ENGINE_SURGE_CAP", CardName = "验证充盈·限一", Supertype = Cardtype.Enchantment, Durability = 40,
            };
            cappedData.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_SURGE_CAP_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                TriggerLimitPerTurn = 1, // 历史列留档（2026-11-13 起无运行时消费）
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.ManaSurplus, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                },
            });
            var cappedCard = new CardWrapper(cappedData);
            cappedCard.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(cappedCard, p1), "元素充盈：限一宿主入场");
            // 封顶 6 独立证据宿主（门槛 7=死档）：Then 锚价 2+2+2+1=7 > SurplusCap 6——评估器对
            // x>封顶判死档不触发。若无封顶，主阶梯首步未钳差 7 ≥ 7 即发（抽 3）→ 恰合计 18 破——
            // 它与门槛 6 宿主的区分度正是「封顶存在」的证明（死档判定顺带各评估发一条引擎 Warn 属预期）。
            var surge7Data = new CardData
            {
                ID = "VERIFY_ENGINE_SURGE7", CardName = "验证充盈死档", Supertype = Cardtype.Enchantment, Durability = 40,
            };
            surge7Data.Effects.Add(new CardEffectData
            {
                Id = "VERIFY_SURGE7_MAIN",
                TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    EngineAtom(CardCore.AtomicEffectType.DrawCard, 1, CardCore.BranchEngineKind.ManaSurplus, 1,
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),
                        AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1),
                        AtomRefs.New(CardCore.AtomicEffectType.AddPowerUp, value: 2)),
                },
            });
            var surgeCard7 = new CardWrapper(surge7Data);
            surgeCard7.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(surgeCard7, p1), "元素充盈：门槛7死档宿主入场");
            // 载体法术（AddPowerUp）需要合法生物目标：结界宿主不可被加攻，补一个白板生物当靶。
            // 它不挂引擎，不参与充盈评估，只为让「付 1 红」的载体能正常打出（无合法目标=出牌被拒）。
            var surgeDummy = new CardWrapper(new CardData
            {
                ID = "VERIFY_SURGE_TARGET", CardName = "充盈靶", Supertype = Cardtype.Creature, Power = 0, Life = 3,
            });
            surgeDummy.SetController(p1);
            Assert(core.ZoneManager.TryAddToBattlefield(surgeDummy, p1), "元素充盈：载体法术合法目标入场");
            PadDeck(core, p1, 40, "VERIFY_SURGE_DECK_");  // 阶梯 18 + 同差重复 2 + 回合翻转抽牌余量
            PadDeck(core, p2, 12, "VERIFY_SURGE_DECK2_");  // 对手负证段施放 1 张 + 回合翻转抽牌——垫牌防疲劳干扰

            // 判据供能：无地牌纯钱包口径（剩余=钱包余额；钱包任一回合结束清空——EnsureMainPhase 后重灌）
            var surgePool = core.ElementPool.GetPool(p1);
            var surgePool2 = core.ElementPool.GetPool(p2);
            surgePool.PooledCards.Clear();
            surgePool2.PooledCards.Clear();
            void SurgeWallets(int p1Red, int p2Red)
            {
                foreach (ManaType t in System.Enum.GetValues(typeof(ManaType)))
                { surgePool.TempElements[t] = 0; surgePool2.TempElements[t] = 0; }
                // 2026-12-01 用户定案（原子表权威·夹具跟表走）：AddPowerUp=红 0.5/层 → 载体账单
                // 1 红/张，钱包随之播种红（11-30 蓝钱包口径作废——表回红后蓝钱包付不起红账单；
                // 阶梯只看剩余总量，色盲——数值口径不变）
                surgePool.TempElements[ManaType.Red] = p1Red;
                surgePool2.TempElements[ManaType.Red] = p2Red;
            }
            // 载体：Spell+AddPowerUp2（红0.5/层→支付 1 红/张——2026-12-01 用户定案表回红口径，
            // 11-30 蓝/更早灰口径作废；红钱包直付红账单，付后剩余总量恰 −1/张，阶梯按施放后差精确步进）。
            // 主动档（法术只挂主动效果——OnPlay 档会进 Derive E 桶与施放锚双扣）；
            // 不带 kinds——正极性原子锁对方域（kinds{2}）违反内容契约会被整颗剔除（空效果零费）。
            CardData SurgeSpell()
            {
                var d = new CardData
                {
                    ID = "VERIFY_SURGE_SPELL", CardName = "充盈载体", Supertype = Cardtype.Spell,
                };
                d.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_SURGE_SPELL_FX",
                    TriggerTiming = (int)CardCore.TriggerTiming.Activate_Active,
                    AtomicEffects = new List<AtomicEffectEntry>
                        { AtomRefs.New(CardCore.AtomicEffectType.AddPowerUp, value: 2) },
                });
                return d;
            }
            // 拒因直读（出牌失败时面包屑留痕——上游段落状态级联排查用）
            bool SurgeCast(Player caster, CardData data, string tag)
            {
                var c = InjectCard(core, caster, data);
                if (!GameActions.PlayCard(core, caster, c, null, Zone.Hand, 0, out var why))
                { Crumb($"surge {tag} reject: {why}"); return false; }
                GameActions.DrainStack(core);
                return true;
            }
            int surgeDeck = -1; // 每次 EnsureMainPhase 后重钉基数（回合翻转抽牌会漂移）
            System.Func<string> surgeState = () =>
                $"remain1={core.ElementPool.GetRemainingElementTotal(p1)} remain2={core.ElementPool.GetRemainingElementTotal(p2)} "
                + $"deck1={core.ZoneManager.GetCards(p1, Zone.Deck).Count} surgeZone={surgeCard.GetZone()} "
                + $"turn={core.TurnEngine.TurnPlayer?.Name}";

            // ---- 负证①：对手施放法术 → 己方引擎不评估（第三版「只评估施放者本人」）----
            EnsureMainPhase(core, p2); // p2 回合——p2 是施放者
            SurgeWallets(p1Red: 8, p2Red: 1);
            surgeDeck = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            Assert(SurgeCast(p2, SurgeSpell(), "opp-cast"), "元素充盈：对手1费载体打出（差 6 被压制侧）");
            Crumb("surge opp-cast: " + surgeState());
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck,
                   $"元素充盈：对手施放 → 己方引擎零评估（差 ≥6 也不发——只评估施放者本人；实际抽 {surgeDeck - core.ZoneManager.GetCards(p1, Zone.Deck).Count}）");

            // ---- 主阶梯（p1 自己施放法术）：钱包 p1=8/p2=0 → 每张载体付 1 红，
            //      付后 mine=7..2，差=min(mine,6)：6,6,5,4,3,2——
            //      门槛2双宿主差 ≥2 每档各 1（6 档 ×2=12）；门槛6宿主差 ≥6 两档各 3（2 档 ×3=6）；合计 18。----
            EnsureMainPhase(core, p1);
            SurgeWallets(p1Red: 8, p2Red: 0);
            surgeDeck = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            // 负证②：非施放支付（直接扣款）不触发——p1 直付 2 红（付后差 6 ≥门槛，宿主预算全新），
            // 零抽=直付无评估的强证据（评估只在施放结算口）
            core.ElementPool.TryPayCostWithAutoTap(CostOf((ManaType.Red, 2f)), p1);
            Crumb("surge manualpay: " + surgeState());
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck,
                   "元素充盈：非出牌支付（直接扣款→差6）不触发——评估只在施放结算口");
            // 负证③：施放**生物**不评估（第三版「施放物必须是法术」）——1/1 白板入战场后送墓
            SurgeWallets(p1Red: 8, p2Red: 0);
            var surgeCreatureData = new CardData
            {
                ID = "VERIFY_SURGE_CREATURE", CardName = "充盈生物载体", Supertype = Cardtype.Creature, Power = 1, Life = 1,
            };
            var surgeCreature = InjectCard(core, p1, surgeCreatureData);
            Assert(GameActions.PlayCard(core, p1, surgeCreature, null, Zone.Hand, 0, out var creatureWhy),
                   $"元素充盈：1费生物载体打出（拒因={creatureWhy}）");
            GameActions.DrainStack(core);
            Crumb("surge creature-cast: " + surgeState());
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck,
                   "元素充盈：施放生物 → 不评估（付后差 6 也不发——施放物必须是法术）");
            core.ZoneManager.MoveCard(surgeCreature, p1, Zone.Battlefield, Zone.Graveyard);
            // 阶梯六连：期望抽牌累计 5,10,12,14,16,18（差 6,6,5,4,3,2）
            SurgeWallets(p1Red: 8, p2Red: 0);
            int[] surgeStepDraw = { 5, 5, 2, 2, 2, 2 };
            int surgeCum = 0;
            for (int k = 0; k < surgeStepDraw.Length; k++)
            {
                Assert(SurgeCast(p1, SurgeSpell(), $"ladder{k + 1}"), $"元素充盈：己方载体{k + 1}（付后差 {System.Math.Min(7 - k, 6)}）打出");
                surgeCum += surgeStepDraw[k];
                Crumb($"surge ladder{k + 1}: " + surgeState());
                Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck - surgeCum,
                       $"元素充盈：载体{k + 1} 结算后累计抽 {surgeCum}（差 ≥2 双门槛2各1；差 ≥6 门槛6再 3；实际 −{surgeDeck - core.ZoneManager.GetCards(p1, Zone.Deck).Count}）");
            }
            // 同差重复评估（无每回合上限）：重钉差 2（钱包 3→付 1→2）再施放一张——两门槛2宿主再各发 1
            SurgeWallets(p1Red: 3, p2Red: 0);
            Assert(SurgeCast(p1, SurgeSpell(), "repeat"), "元素充盈：同差段载体（付后差仍2）打出");
            Crumb("surge repeat: " + surgeState());
            surgeCum += 2;
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck - surgeCum,
                   $"元素充盈：同差重复评估——两门槛2宿主再次各发 1（无每回合次数闸；结界每次触发扣 1 耐久；累计 −{surgeCum}，实际 −{surgeDeck - core.ZoneManager.GetCards(p1, Zone.Deck).Count}）");
            // 封顶 6 独立证据（点名）：门槛 7 死档宿主全程零抽——阶梯/同差两段的精确合计（18+2）已隐含
            // 其零贡献；若无 SurplusCap=6，首步未钳差 7 ≥ 7 它即发抽 3、合计立刻破。此处复述合计为
            // 命名锚，防后人只看断言名不知封顶由谁证明。
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck - surgeCum,
                   $"元素充盈：封顶 6——门槛 7 宿主（未封顶首步差 7 应发）死档零抽，合计恰 {surgeCum}（实际 −{surgeDeck - core.ZoneManager.GetCards(p1, Zone.Deck).Count}）");
            // 差 1 下界负证：付后差 1 < 门槛 2 → 全场宿主零发（≥x 判据的下界）
            SurgeWallets(p1Red: 2, p2Red: 0);
            Assert(SurgeCast(p1, SurgeSpell(), "diff1"), "元素充盈：下界段载体（付后差1）打出");
            Crumb("surge diff1: " + surgeState());
            Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == surgeDeck - surgeCum,
                   $"元素充盈：差 1 < 门槛 2 不触发（下界负证；累计仍 −{surgeCum}，实际 −{surgeDeck - core.ZoneManager.GetCards(p1, Zone.Deck).Count}）");

            core.ZoneManager.MoveCard(surgeCard, p1, Zone.Battlefield, Zone.Graveyard); // 宿主退场防连带
            core.ZoneManager.MoveCard(surgeCard2, p1, Zone.Battlefield, Zone.Graveyard);
            core.ZoneManager.MoveCard(cappedCard, p1, Zone.Battlefield, Zone.Graveyard);
            core.ZoneManager.MoveCard(surgeCard7, p1, Zone.Battlefield, Zone.Graveyard);
            core.ZoneManager.MoveCard(surgeDummy, p1, Zone.Battlefield, Zone.Graveyard); // 载体靶退场
            SurgeWallets(0, 0); // 段界卫生：钱包/地牌不留段
            surgePool.PooledCards.Clear();
            surgePool2.PooledCards.Clear();
            // 段界回合一并复位（同旧口径：段尾停在对手回合）——阶梯在 p1 回合累计了 9 次
            // CardsPlayed；下一状态门段的 FirstEffectThisTurn 门要求「自己的回合」且读回合层统计
            //（回合翻转清零），故把回合翻回 p1（2026-11-29 改口径后不再用假 TurnStartEvent 兜）。
            EnsureMainPhase(core, p1);
            // 回合层清零（等价旧「假 TurnStartEvent」那步）：EnsureMainPhase 在已是 p1 主阶段时**直接返回**、
            // 不会触发 TurnEnd，本段前面打出的卡已把 EffectsStarted 累到 >0——不显式清会让「第一个效果」恒假。
            CardCore.MatchStatsService.Instance.ClearTurnScope();

            // ---- 7. 局面状态门（评估器直测 + 口径断言；有限分支 2026-10-09 还原）----

            var sctx = new EffectExecutionContext
            { Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool };
            bool EvalGate(string id) => CardCore.BranchConditionEvaluator.Evaluate(id, new CardCore.EffectOutcome(), 0, null, sctx);

            int lifeKeep1 = p1.Life, lifeKeep2 = p2.Life;
            p1.Life = 10; p2.Life = 20;
            Assert(EvalGate("LifeBelowOpp") && !EvalGate("LifeAboveOpp"), "状态门：生命 10<20 → 低于真/高于假");
            p1.Life = 25;
            Assert(EvalGate("LifeAboveOpp") && !EvalGate("LifeBelowOpp"), "状态门：生命 25>20 → 高于真");
            p1.Life = 20;
            Assert(!EvalGate("LifeAboveOpp") && !EvalGate("LifeBelowOpp"), "状态门：生命相等 → 双假（严格比较）");
            p1.Life = lifeKeep1; p2.Life = lifeKeep2;

            int deckP1 = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            int deckP2 = core.ZoneManager.GetCards(p2, Zone.Deck).Count;
            Assert(EvalGate("DeckBelowOpp") == (deckP1 < deckP2) && EvalGate("DeckAboveOpp") == (deckP1 > deckP2),
                   $"状态门：卡组剩余对比与实际一致（{deckP1} vs {deckP2}）");

            int crP1 = core.ZoneManager.GetCards(p1, Zone.Battlefield)
                .Count(c => c is CardCore.IHasSupertype st && st.Supertype == Cardtype.Creature);
            int crP2 = core.ZoneManager.GetCards(p2, Zone.Battlefield)
                .Count(c => c is CardCore.IHasSupertype st && st.Supertype == Cardtype.Creature);
            Assert(EvalGate("CreaturesBelowOpp") == (crP1 < crP2) && EvalGate("CreaturesAboveOpp") == (crP1 > crP2),
                   $"状态门：场上生物对比与实际一致（{crP1} vs {crP2}）");

            Assert(!EvalGate("FirstEffectThisTurn"), "状态门：回合开始未发动效果 → 非首个");
            // 2026-11-29 口径：本门数「本回合发动过的效果」（主动+自动都算），源=EffectsStarted。
            CardCore.MatchStatsService.Instance.RecordEffectStarted(p1);
            Assert(EvalGate("FirstEffectThisTurn"), "状态门：本回合第一个效果发动 → 真（EffectsStarted ThisTurn==1）");
            CardCore.MatchStatsService.Instance.RecordEffectStarted(p1);
            Assert(!EvalGate("FirstEffectThisTurn"), "状态门：第二个效果发动后 → 假（EffectsStarted==2）");
            // 唯一（2026-11-29 由命运一抽改版）：判定恒真，限量在构筑侧（唯一门）
            Assert(EvalGate("Unique"), "状态门：唯一 → 恒真（奖励无条件触发）");
            // 专一（2026-11-30 定案；2026-12-13 改口径）：判定看**入局卡组纯度**——纯=真、不纯=假（卡组可以带，
            // 但带了专一无效）；纯度单源 AuditDevotion（见下方 7a 段）。本局：门与审计同读入局卡表，结果必须一致。
            Assert(ReferenceEquals(core, GameCore.Instance), "专一门定向前置：测试核心就是 GameCore.Instance");
            bool deckPure = CardCore.ComposerCatalog.AuditDevotion(GameCore.Instance.OriginalDeckOf(p1) ?? new List<CardData>()).Ok;
            Assert(EvalGate("Devotion") == deckPure,
                   $"状态门：专一 → 与入局卡组纯度一致（本局卡组{(deckPure ? "纯 → 真" : "不纯 → 假")}）");

            // ---- 7a. 专一纯度审计（2026-11-30 定案，同日追加「一种卡」限制；AuditDevotion/ScanDevotion 单源直测）----
            CardData DevotionFixture(string id, string name, params AtomicEffectEntry[] atoms)
                => new CardData
                {
                    ID = id, CardName = name, Supertype = Cardtype.Creature, Power = 1, Life = 1,
                    Effects = new List<CardEffectData>
                    {
                        new CardEffectData
                        {
                            Id = id + "-fx", DisplayName = name + "效果",
                            AtomicEffects = atoms.ToList(),
                        },
                    },
                };
            var devSame1 = DevotionFixture("VERIFY_DEV_A", "专一甲",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 2)));
            var devSame2 = DevotionFixture("VERIFY_DEV_A2", "专一甲同款",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 2)));
            var devDiff = DevotionFixture("VERIFY_DEV_B", "专一乙",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 3)));
            var devUniquePeer = DevotionFixture("VERIFY_DEV_U", "唯一同伴",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Unique",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)));
            var devPlain = DevotionFixture("VERIFY_DEV_P", "无分支卡",
                AtomRefs.New(CardCore.AtomicEffectType.DealDamage, 3));
            var devEnginePeer = DevotionFixture("VERIFY_DEV_E", "引擎同伴",
                new AtomicEffectEntry { refId = "fd645778" }); // 元素充盈行（引擎主干位=自由分支；ID 冻结不改）
            // 一种卡限制（2026-11-30 用户追加）：两张不同卡即使奖励内容相同也不得同带；
            // 同一种卡多册可共存。此前「多卡同奖励可共存」口径已被本条覆盖。
            var devSamePair = CardCore.ComposerCatalog.AuditDevotion(new[] { devSame1, devSame2, devPlain });
            Assert(!devSamePair.Ok && devSamePair.Problems.Any(p => p.Contains("一种卡")),
                "专一纯度：两张不同卡同奖励内容 → 不纯=专一无效（一种专一只能由一种卡带，2026-11-30 追加）");
            Assert(CardCore.ComposerCatalog.AuditDevotion(new[] { devSame1, devSame1, devPlain }).Ok,
                "专一纯度：同一种卡多册 + 无分支卡 → 过（同名卡可多张）");
            var devConflict = CardCore.ComposerCatalog.AuditDevotion(new[] { devSame1, devDiff });
            Assert(!devConflict.Ok && devConflict.Problems.Any(p => p.Contains("一种卡")),
                "专一纯度：两张不同卡（奖励不同）→ 不纯=专一无效（同属多卡，点名两卡）");
            var devMixed = CardCore.ComposerCatalog.AuditDevotion(new[] { devSame1, devUniquePeer });
            Assert(!devMixed.Ok && devMixed.Problems.Any(p => p.Contains("不允许携带其他")),
                "专一纯度：卡组含专一 + 唯一门卡 → 不纯=专一无效（唯一属有限分支，同在禁列）");
            var devEngine = CardCore.ComposerCatalog.AuditDevotion(new[] { devSame1, devEnginePeer });
            Assert(!devEngine.Ok && devEngine.Problems.Any(p => p.Contains("不允许携带其他")),
                "专一纯度：卡组含专一 + 引擎主干原子卡（元素充盈）→ 不纯=专一无效（填入槽即自由分支）");
            Assert(CardCore.ComposerCatalog.AuditDevotion(new[] { devUniquePeer, devPlain }).Ok,
                "专一纯度：无专一卡组不受约束（唯一门+无分支卡照常组）→ 过");
            // 2026-12-13 定向：把入局卡表临时换成纯/不纯两组，专一门必须跟着变（换完在 finally 还原）
            var deckField = typeof(GameCore).GetField("_originalDeck1",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert(deckField != null, "专一门定向前置：能取到入局卡表字段 _originalDeck1");
            if (deckField != null)
            {
                var savedDeck = core.OriginalDeckOf(p1);
                try
                {
                    deckField.SetValue(core, new List<CardData> { devSame1, devSame1, devPlain });
                    Assert(EvalGate("Devotion"),
                        "专一门：入局卡组纯（一种专一卡多册 + 无分支卡）→ 真（奖励触发）");
                    deckField.SetValue(core, new List<CardData> { devSame1, devUniquePeer });
                    Assert(!EvalGate("Devotion"),
                        "专一门：入局卡组不纯（专一卡 + 唯一门卡）→ 假（专一无效，奖励不触发——2026-12-13「带了专一无效」）");
                    deckField.SetValue(core, new List<CardData> { devSame1, devDiff });
                    Assert(!EvalGate("Devotion"), "专一门：入局卡组有两种专一卡 → 假（专一无效）");
                }
                finally
                {
                    deckField.SetValue(core, savedDeck);
                }
            }
            // 卡级检出（ScanDevotion）：一卡两专一（DevotionBranches>1）仍是硬违规——卡组校验/合成器保存闸按此拦；
            // 专一混挂他分支（DevotionBranches>0 ∧ OtherBranch）自 2026-12-13 起只作「所在卡组不纯」的依据，不再是卡面违规
            //（2026-12-13 前：两种都拦；现在卡可以这样写并进卡组，对局里专一无效——见本段末的卡面校验）
            var devDirty2 = DevotionFixture("VERIFY_DEV_D2", "双专一脏卡",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 2)),
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 2)));
            Assert(CardCore.ComposerCatalog.ScanDevotion(devDirty2).DevotionBranches == 2,
                "专一卡级：一卡两专一分支可检出（卡组校验/合成器保存闸按此拦）");
            var devDirtyMix = DevotionFixture("VERIFY_DEV_DM", "专一混挂脏卡",
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Devotion",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 2)),
                GateAtom(CardCore.AtomicEffectType.DealDamage, 3, "Unique",
                    AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)));
            var dirtyMixScan = CardCore.ComposerCatalog.ScanDevotion(devDirtyMix);
            Assert(dirtyMixScan.DevotionBranches == 1 && dirtyMixScan.OtherBranch,
                "专一卡级：专一+唯一混挂可检出");
            // 2026-12-13 改口径后的卡面校验：一卡两专一仍是硬违规；专一混挂不再是违规
            //（卡可以这样写并进卡组，只是所在卡组恒不纯——对局里专一无效，卡组界面以警告点名）
            Assert(SynergyUI.DeckCompositionValidator.CheckEffectLegality(devDirty2).Any(e => e.Contains("专一")),
                "专一卡面校验：一卡两专一仍报违规（一张卡最多 1 个）");
            Assert(!SynergyUI.DeckCompositionValidator.CheckEffectLegality(devDirtyMix).Any(e => e.Contains("专一")),
                "专一卡面校验：专一+其他分支混挂不再报违规（2026-12-13——卡组面 DevotionWarnings 警告，对局里专一无效）");

            // 前面段可能已把牌库抽空：补两张探针卡（本测试只验抽牌事件登记；禁抽令按回合计，若命中则下方前置断言报出）
            for (int i = 0; i < 2; i++)
            {
                var probeData = new CardData
                {
                    ID = "VERIFY_DRAW_PROBE" + i, CardName = "抽牌探针" + i,
                    Supertype = Cardtype.Creature, Power = 1, Life = 1,
                };
                var probeCard = new CardWrapper(probeData);
                probeCard.SetController(p1);
                core.ZoneManager.GetZoneContainer(p1).Add(probeCard, Zone.Deck, DeckPosition.Top);
            }
            var standbyDrawn = ZoneManagerExtensions.DrawCard(core.ZoneManager, p1, firstDrawOfTurn: true);
            var effectDrawn = ZoneManagerExtensions.DrawCard(core.ZoneManager, p1, firstDrawOfTurn: false);
            Assert(standbyDrawn != null && effectDrawn != null,
                   "状态门前置：牌库可抽（补探针卡后自然抽/效果抽各 1 张）");
            var dctxStandby = new EffectExecutionContext
            { Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool, CastCard = standbyDrawn };
            var dctxEffect = new EffectExecutionContext
            { Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool, CastCard = effectDrawn };
            Assert(CardCore.BranchConditionEvaluator.Evaluate("DrawnInStandbyThisTurn", new CardCore.EffectOutcome(), 0, null, dctxStandby),
                   "状态门：本回合第一张抽到的卡（FirstDrawOfTurn 自然抽）→ 真");
            Assert(!CardCore.BranchConditionEvaluator.Evaluate("DrawnInStandbyThisTurn", new CardCore.EffectOutcome(), 0, null, dctxEffect),
                   "状态门：效果抽牌（非准备阶段）→ 假");

            // ---- 7b. 局面状态门·二批（2026-09-22 追加，预算 2：操控地≥7 / 手牌=0 / 生命≤7）----
            // 生命≤7（7 真 / 8 假，恢复原值）
            int lifeKeepB = p1.Life;
            p1.Life = 7;
            Assert(EvalGate("LifeLe7"), "状态门二批：生命 7 ≤ 7 → 真");
            p1.Life = 8;
            Assert(!EvalGate("LifeLe7"), "状态门二批：生命 8 > 7 → 假");
            p1.Life = lifeKeepB;

            // 手牌=0：临时清手（手→牌库）→ 真 → 还原
            var handSnapshot = core.ZoneManager.GetCards(p1, Zone.Hand).ToList();
            Assert(EvalGate("HandEmpty") == (handSnapshot.Count == 0), "状态门二批：手牌判与实际张数一致（清空前）");
            foreach (var hc in handSnapshot)
                core.ZoneManager.MoveCard(hc, p1, Zone.Hand, Zone.Deck);
            Assert(EvalGate("HandEmpty"), "状态门二批：手牌清空 → 真");
            foreach (var hc in handSnapshot)
                core.ZoneManager.MoveCard(hc, p1, Zone.Deck, Zone.Hand);

            // 操控地≥7：红1 费生物卡垫地到 7 张（surge 段已置 GlobalTurnIndex=9 → 上限 9），结束回收
            var addedLands = new List<Card>();
            Assert(EvalGate("LandsGe7") == (core.ElementPool.GetPooledCards(p1).Count >= 7),
                   "状态门二批：地数判与实际张数一致（垫前）");
            while (core.ElementPool.GetPooledCards(p1).Count < 7)
            {
                var landData = new CardData
                {
                    ID = "VERIFY_GATE_LAND_" + addedLands.Count, CardName = "状态门垫地",
                    Supertype = Cardtype.Creature, Power = 0, Life = 1,
                };
                // 声明费退役（2026-11-05）：锁色读内容推导——挂红锚原子（DealDamage=红1）保入池锁色
                landData.Effects.Add(new CardEffectData
                {
                    Id = "VERIFY_GATE_LAND_FX",
                    TriggerTiming = (int)TriggerTiming.OnPlay,
                    AtomicEffects = new List<AtomicEffectEntry> { AtomRefs.New(AtomicEffectType.DealDamage, value: 1) },
                });
                var land = CardLoader.BuildDeck(new List<CardData> { landData }, 1)[0];
                land.SetController(p1);
                if (!core.ElementPool.AddCardToPool(land, p1)) break; // 上限兜底（不应发生：cap=9）
                addedLands.Add(land);
            }
            Assert(EvalGate("LandsGe7"), $"状态门二批：操控地 {core.ElementPool.GetPooledCards(p1).Count} ≥ 7 → 真");
            foreach (var land in addedLands)
            {
                core.ElementPool.RemoveCardFromPool(land, p1);
                // 裸 AddCardToPool 的容器账（zone 字段未写——MoveCard 不可用，容器直删；
                // 残留条目会毒化后续牺牲段的池候选序）
                core.ZoneManager.GetZoneContainer(p1).Remove(land, Zone.ElementPool);
            }

            // ---- 8. 拦截式改写门断言已删（2026-10-05：DmgRewrite* 四门随四条改写迁唯一光环退役——
            //      差价计价 / converter 配对守卫 / 效果伤害拦截三路同批废除，无头侧锚见 V9.p；
            //      战斗伤害改写族=关键词侧（毒刺/冰晶等），另测未动）----

            // ---- 9. 团结（2026-10-20 效果序位换轴·空间轴）：与此卡相邻的单位数（生物/结界占格、角色格、
            //      非空地牌格各算一；施放占位卡不计）≥ x 时执行奖励——评估口=OnCardCastSettled（己方出牌
            //      结算后，充盈同拍），每次达标都触发；只观察己方场上引擎卡（手牌无格）；x∈[1,6] 手填；
            //      邻接计数经 UnityAdjacentCountOf 注入（编辑器无棋盘——注假计数） ----
            EnsureMainPhase(core, p1);
            PadDeck(core, p1, 6, "VERIFY_UNI_FILL_"); // 奖励观测口径=抽牌数（引擎奖励抽 2，垫足 6）
            CardData UnityCard(string id, int x)
            {
                var d = new CardData
                {
                    ID = id, CardName = "验证团结x" + x,
                    Supertype = Cardtype.Creature, Power = 2, Life = 2,
                };
                // 主干=引擎行（EngineUnity，条件载体非效果——执行按 Settle==Engine 跳过）
                // + x 手填（=所需相邻单位数）+ Then=抽 1
                d.Effects.Add(new CardEffectData
                {
                    Id = id + "_EFF",
                    TriggerTiming = (int)CardCore.TriggerTiming.OnCardPlayed,
                    AtomicEffects = new List<AtomicEffectEntry>
                    {
                        EngineAtom(CardCore.AtomicEffectType.EngineUnity, 1, CardCore.BranchEngineKind.Unity, x,
                            AtomRefs.New(CardCore.AtomicEffectType.DrawCard, value: 1)),
                    },
                });
                return d;
            }
            var uniDef = CardEffectConverter.ConvertOne(UnityCard("VERIFY_UNI_A", 2).Effects[0], "VERIFY_UNI_A");
            Assert(uniDef != null && uniDef.Effects.Count == 1 && uniDef.Effects[0].Branch != null
                   && uniDef.Effects[0].Branch.Settle == CardCore.BranchSettleKind.Engine
                   && uniDef.Effects[0].Branch.EngineKind == CardCore.BranchEngineKind.Unity
                   && uniDef.Effects[0].Branch.Then.Count == 1
                   && uniDef.TriggerTiming == CardCore.TriggerTiming.OnCardPlayed
                   && uniDef.ActivationType == CardCore.EffectActivationType.Automatic
                   && uniDef.TriggerLimitPerTurn == -1,
                   "团结：槽级载荷转存 Then + 引擎头钉死 使用卡牌时+自动+无限（2026-10-20 效果序位换轴口径）");
            Assert((int)CardCore.CostDerivationService.DeriveElementCosts(uniDef)[CardCore.ManaType.Gray] == 0,
                   "团结计价：引擎零计价（x=所需相邻单位数判定条件非收费；Then 奖励不并入卡费）");

            Card UnityToZone(CardData data, Zone zone)
            {
                var card = new CardWrapper(data);
                card.SetController(p1);
                card.IsAlive = true;
                core.ZoneManager.GetZoneContainer(p1).Add(card, zone);
                return card;
            }
            // 隔离：清 p1 战场残留（前段夹具可能留有充盈等引擎卡——同口评估会串扰抽牌计数）
            foreach (var uniStale in core.ZoneManager.GetCards(p1, Zone.Battlefield).ToList())
                if (uniStale != null) core.ZoneManager.GetZoneContainer(p1).Remove(uniStale, Zone.Battlefield);
            var uniA = UnityToZone(UnityCard("VERIFY_UNI_A", 2), Zone.Battlefield); // x=2
            var uniB = UnityToZone(UnityCard("VERIFY_UNI_B", 3), Zone.Battlefield); // x=3
            var uniC = UnityToZone(UnityCard("VERIFY_UNI_C", 1), Zone.Hand);        // 手牌载体：无格不观察
            int uniDeck0 = core.ZoneManager.GetCards(p1, Zone.Deck).Count;
            try
            {
                // 2026-11-08 阶段3：团结评估已自 OnCardCastSettled 直调迁 OnRoutedEvent（时机=奖励效果
                // 时机——本夹具声明 OnCardPlayed → 驱动口=发布 CardPlayEvent·归属=施放者）。
                CardCore.CardPlayEvent UnityPump() => new CardCore.CardPlayEvent { Player = p1 };

                // 未接线（编辑器默认无棋盘）=0 恒不触发
                CardCore.BranchEngines.UnityAdjacentCountOf = null;
                CardCore.BranchEngines.OnRoutedEvent(UnityPump());
                Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == uniDeck0,
                       "团结：邻接计数未接线 = 0 恒不触发（无头/编辑器默认）");

                // 邻接不足（1 < 2/3）不触发；手牌载体(x=1)不受 1 达标——观察面=仅场上
                CardCore.BranchEngines.UnityAdjacentCountOf = c => 1;
                CardCore.BranchEngines.OnRoutedEvent(UnityPump());
                Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == uniDeck0,
                       "团结：相邻单位数 1 < x=2/3 不触发（手牌载体无格不观察）");

                // 达标 2：A(x=2) 触发抽 1（B=3 未达）
                CardCore.BranchEngines.UnityAdjacentCountOf = c => 2;
                CardCore.BranchEngines.OnRoutedEvent(UnityPump());
                Assert(core.ZoneManager.GetCards(p1, Zone.Deck).Count == uniDeck0 - 1,
                       "团结：相邻单位数 2 ≥ x=2 → A 触发抽 1（B(x=3) 未达不触发）");
            }
            finally { CardCore.BranchEngines.UnityAdjacentCountOf = null; } // 静态委托防跨段泄漏
            core.ZoneManager.MoveCard(uniA, p1, Zone.Battlefield, Zone.Graveyard); // 清场防跨段连带
            core.ZoneManager.MoveCard(uniB, p1, Zone.Battlefield, Zone.Graveyard);
            core.ZoneManager.MoveCard(uniC, p1, Zone.Hand, Zone.Graveyard);
        }

        /// <summary>
        /// 测试拦截器：合成 TurnStartEvent 期间跳过 GameCore 回合自动化（回合抽牌/地牌曲线/重置）——
        /// 分支引擎段断言只测量引擎奖励自身的抽牌，隔离环境副作用（2026-09-13 拼抢口径修复配套）。
        /// </summary>
        private sealed class TurnStartAutomationShield : ITurnStartInterceptor
        {
            public bool ShouldSkipTurnStartAutomation(Player player) => true;
        }

        // ======================================== 档位收缩定案（2026-09-13；2026-09-16 指示物统一档追改） ========================================

        /// <summary>
        /// ①冻结（2026-12-02 拆行：生物 973884b1=1 蓝 / 元素池寒冬 a1528bb8=2 蓝）：横置+挂冻结指示物——
        /// 层=持续回合，持有期间无法重置，持有者回合末 −1 归零解除；
        /// ②关键词赋予通道（2026-11-09 换区清除定案）**已于 2026-12-03 整删**：效果层 Grant 原子
        /// 由转换器剔除；关键词只保留卡面本体（Printed）与连接光环两条路径（本段改测剔除/印刷正例）；
        /// ③计价梯三族（2026-10-09 清理：Duration 档计价随三轨统一退役，断言已删——价梯以 CounterSpec 为准）。
        /// </summary>
        private static void TestTierConsolidation(GameCore core, Player p1, Player p2)
        {
            EnsureMainPhase(core, p1);

            // ---- 1. 冻结（2026-10-08 层即持续定案：层=持续回合，持有者回合末 −1、叠加=延长） ----
            var frozenUnit = SpawnTier(core, p1, 3, 3);
            var freezeAtom = new CardCore.AtomicEffectInstance { Type = AtomicEffectType.Freeze, Value = 0 };
            var fctx = new EffectExecutionContext
            {
                Source = p2, Controller = p2, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                Targets = new List<Entity> { frozenUnit },
            };
            CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(freezeAtom, fctx); // 默认 1 层
            Assert(frozenUnit.IsTapped() && frozenUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 1,
                   "冻结：默认 1 层");
            CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(freezeAtom, fctx); // 再施加 = 层数累计（延长）
            Assert(frozenUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 2,
                   "冻结叠加：层数累计（层即持续——2 层=2 回合）");
            CardCore.Attribute.CounterRules.OnTurnEnd(p2, core.ZoneManager); // 施加方回合末：不碰持有者侧
            Assert(frozenUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 2 && frozenUnit.IsTapped(),
                   "冻结：施加方回合末不倒数（持有者侧结算域，仍冻结仍横置）");
            CardCore.Attribute.CounterRules.OnTurnEnd(p1, core.ZoneManager); // 持有者回合末①：−1
            Assert(frozenUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 1 && frozenUnit.IsTapped(),
                   "冻结倒数：持有者回合末 −1（2→1，期间无法重置）");
            CardCore.Attribute.CounterRules.OnTurnEnd(p1, core.ZoneManager); // 持有者回合末②：归零解除
            Assert(frozenUnit.GetCounterCount(CardCore.Attribute.KeywordRules.FreezeCounter) == 0,
                   "冻结解除：层归零（下回合可重置）");
            RetireCards(core, p1, frozenUnit);

            // ---- 2. 关键词赋予通道（2026-12-03 定案：效果层整删——只允许卡面本体/连接光环）：
            //      Grant 原子出现在效果里一律被转换器剔除；印刷关键词仍由 CardWrapper 直接持有 ----
            var grantFx = new CardEffectData
            {
                Id = "VERIFY_KW_GRANT_CHANNEL",
                TriggerTiming = (int)CardCore.TriggerTiming.OnPlay,
                AtomicEffects = new List<AtomicEffectEntry>
                {
                    AtomRefs.New(AtomicEffectType.GrantTaunt),
                    AtomRefs.New(AtomicEffectType.GrantVigilance),
                },
            };
            var grantDef = CardEffectConverter.ConvertOne(grantFx, "VERIFY_KW_SRC");
            Assert(!grantDef.Effects.Any(a => a.Type == AtomicEffectType.GrantTaunt
                                              || a.Type == AtomicEffectType.GrantVigilance),
                   "效果层关键词赋予：Grant 原子被转换器整颗剔除（2026-12-03 通道删除）");
            var printedKw = new CardWrapper(new CardData
            {
                ID = "VERIFY_KW_PRINTED", CardName = "印刷关键词验证", Supertype = Cardtype.Creature,
                Power = 2, Life = 2, Keywords = new List<string> { CardCore.Attribute.KeywordRules.Taunt },
            });
            Assert(printedKw.HasKeyword(CardCore.Attribute.KeywordRules.Taunt),
                   "卡面本体关键词照旧生效（Printed 轨=直装通道）");
            Assert(!ComposerCatalog.CanBeTrunkRow(CardCore.Attribute.AtomicEffectTable.GetByEnumName("GrantTaunt")),
                   "关键词行效果主干资格=false（合成器库不列；光环 keyword 条目走独立通道）");

            // 2026-10-09 清理：计价梯三族（控制权 1.2/1.6/3.0、Grant 四档、费用修改两档）断言删除——
            // Duration 档计价已随 2026-10-05 三轨统一 + 2026-10-08 指示物化退役（价梯以 CounterSpec 为准）

            // ---- 改写持有者归属路由端到端：偷取→死亡/弹回均归新主 ----
            var stealTgt = SpawnTier(core, p2, 2, 3);
            var stealAtom = new CardCore.AtomicEffectInstance { Type = AtomicEffectType.ChangeOwner, Value = 1 };
            var stealCtx = new EffectExecutionContext
            {
                Source = p1, Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                Targets = new List<Entity> { stealTgt },
            };
            Assert(CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(stealAtom, stealCtx), "改写持有者原子执行");
            Assert(stealTgt.GetController() == p1 && stealTgt.GetOwner() == p1, "改写持有者：控制权与 owner 均换到新主");
            CardCore.Attribute.DeathRules.TryKill(stealTgt, CardCore.Attribute.DeathCause.DestroyEffect, p1, core.ZoneManager);
            Assert(core.ZoneManager.GetCards(p1, Zone.Graveyard).Contains(stealTgt)
                   && !core.ZoneManager.GetCards(p2, Zone.Graveyard).Contains(stealTgt),
                   "归属路由：改写后死亡进**新主**墓地");

            var stealTgt2 = SpawnTier(core, p2, 2, 3);
            stealCtx.Targets = new List<Entity> { stealTgt2 };
            CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(stealAtom, stealCtx);
            var bounceAtom = new CardCore.AtomicEffectInstance { Type = AtomicEffectType.ReturnToHand, Value = 1 };
            var bounceCtx = new EffectExecutionContext
            {
                Source = p1, Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                Targets = new List<Entity> { stealTgt2 },
            };
            CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(bounceAtom, bounceCtx);
            Assert(core.ZoneManager.GetCards(p1, Zone.Hand).Contains(stealTgt2),
                   "归属路由：改写后弹回进**新主**手牌");

            // 对照：临时控制（非改写）死亡回原主墓地
            var tempTgt = SpawnTier(core, p2, 2, 3);
            var tempAtom = new CardCore.AtomicEffectInstance { Type = AtomicEffectType.GainControl, Value = 1 };
            var tempCtx = new EffectExecutionContext
            {
                Source = p1, Controller = p1, ZoneManager = core.ZoneManager, ElementPool = core.ElementPool,
                Targets = new List<Entity> { tempTgt },
                Duration = DurationType.UntilEndOfTurn,
            };
            CardCore.Attribute.EffectHandlerRegistry.ExecuteEffect(tempAtom, tempCtx);
            CardCore.Attribute.DeathRules.TryKill(tempTgt, CardCore.Attribute.DeathCause.DestroyEffect, p1, core.ZoneManager);
            Assert(core.ZoneManager.GetCards(p2, Zone.Graveyard).Contains(tempTgt),
                   "归属对照：临时控制（未改写 owner）死亡回**原主**墓地");

            // 2026-10-09 清理：Grant 四档/费用修改两档（Duration 档计价）随上段一并删除——
            // 关键词统一计价=行锚×max(1,层数)（2026-10-08 关键词不叠加定案），不再按持续档分梯
        }

        private static Card SpawnTier(GameCore core, Player owner, int power, int life)
        {
            var data = new CardData
            {
                ID = "VERIFY_TIER_" + System.Guid.NewGuid().ToString("N").Substring(0, 6),
                CardName = "档位段", Supertype = Cardtype.Creature, Power = power, Life = life,
            };
            var card = new CardWrapper(data);
            card.SetController(owner);
            card.SetOwner(owner); // 2026-09-13 修复：合成卡未设 owner → GetOwner() 为 null，
                                  // 临时控制后死亡按 controller 落墓（归属对照断言失真）；补 owner=归属者
            Assert(core.ZoneManager.TryAddToBattlefield(card, owner), "档位段合成随从入场");
            card.Untap();
            return card;
        }

    }
}
