using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：主阶段行枚举：铺地/出牌/发动/攻击；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        private void EnumeratePlayLand(GameCore core, Player me, ZoneManager zm)
        {
            // 各自地牌槽上限（2026-10-11：个人曲线，共享计数器废止——与 AddCardToPool 权威校验同口径）
            if (!core.ElementPool.CanAddLand(me)) return;
            var hand = zm.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            // v24（2026-12-01 P2 铺地折叠，用户拍板**仅绿座位**生效）：非 key 卡的逐张铺地行折叠为
            // **每种颜色至多 1 条 macro 行**（PickMode=3、ModeIndex=色、SourceIndex=-1、Card=null），
            /// 引擎按 GreenPlan.LandBurnPriority 从非 key 卡里挑一张（Apply 分支）；key 卡（当前段 keep 集
            /// ∪ 手里最后一张归根/阿格洛斯，GreenPlan.IsKeyForLandFold）仍保留逐张行——「烧不烧、
            /// 烧哪一张 key」由模型决定，key 下限保护由 mask（[8] 严重度+退火）控制，不是规则。
            /// 红蓝/随机池座位：全部逐张行（原口径不变，[8]=0 恒不被退火 mask 命中）。
            /// 折叠受 EquivalentFoldEnabled 总开关闸（⑩/⑪ 反射翻转的回退口径）：关折叠=全座位回
            /// v23 逐张行（含绿），验证器 A/B 与紧急回退走同一开关。
            bool greenFold = EquivalentFoldEnabled && GreenPlan.IsLoopDeck(core, me);
            HashSet<Card> keep = null;
            if (greenFold) keep = GreenPlan.BuildKeepSet(core, me); // tScale∉{1,3,5} 时为 null（无 keep 集）
            var macroColors = greenFold ? new SortedSet<int>() : null;
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                // 可作地牌（唯一判定口，2026-11-17 收口：三型/非衍生物/非临时复制/非抉择/非0费/有可锁色）
                if (!ElementPoolSystem.CanPlaceAsLand(c)) continue;
                // 锁色维度展开（2026-10-11）：每候选色一行（单色卡=1 行不变；ModeIndex=锁色枚举值）
                var colors = ElementPoolSystem.GetLandColorChoices(c);
                if (greenFold && !GreenPlan.IsKeyForLandFold(core, me, c, keep))
                {
                    // 非 key 卡：不产逐张行，只贡献 macro 行的候选色
                    foreach (var color in colors) macroColors.Add((int)color);
                    continue;
                }
                foreach (var color in colors)
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.PlayLand,
                        Card = c,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Hand, i),
                        TargetIndex = -1,
                        ModeIndex = (int)color,
                        KeyBurn = greenFold ? GreenPlan.KeyBurnSeverity(core, me, c, keep) : 0,
                    });
                }
            }
            if (macroColors != null)
            {
                foreach (var color in macroColors)
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.PlayLand,
                        Card = null,            // macro 行不绑卡——Apply 时按烧牌优先级挑一张非 key 卡
                        SourceIndex = -1,
                        TargetIndex = -1,
                        ModeIndex = color,
                        PickMode = 3,           // [20]=3 铺地 macro 标记（与折叠键/Signature 天然可分）
                    });
                }
            }
        }

        /// <summary>v24（2026-12-01 P2）铺地 macro 行挑牌：非 key（GreenPlan.IsKeyForLandFold）∧
        /// CanPlaceAsLand ∧ 无「费用降低（绿）」指示物的手牌卡里，按 GreenPlan.LandBurnPriority
        /// **降序**取第一张（与脚本 PlayLands 的 OrderByDescending 同序——先烧富余成长件、
        /// 核心件经 key/折扣闸排除）。施放中的卡（IsPendingCast）不参与。
        /// internal——GreenOptionExecutor 的铺地图元复用（option 内部铺地=同一挑牌序）。</summary>
        internal static Card PickLandFoldCard(GameCore core, Player me)
        {
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList();
            var keep = GreenPlan.BuildKeepSet(core, me);
            Card best = null;
            float bestPri = float.MinValue;
            foreach (var c in hand ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue; // 折扣卡永不当地（脚本同口径）
                if (GreenPlan.IsKeyForLandFold(core, me, c, keep)) continue;
                float pri = GreenPlan.LandBurnPriority(core, me, c);
                if (pri > bestPri) { bestPri = pri; best = c; }
            }
            return best;
        }

        private void EnumeratePlayCard(GameCore core, Player me, ZoneManager zm)
        {
            var hand = zm.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                if (!RuleHooks.CanPlay(core, me, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, me, c) != null) continue; // 代价门槛镜像（①可支付②无目标③按色地牌——2026-10-31 代价地牌统一定案）

                int modes = ModeCount(c);
                var castDefs = GameActions.GetCastableEffectDefinitions(c); // 模式序=Effects 声明序（modeIndex 同源）
                for (int m = 0; m < modes; m++)
                {
                    if (!IsSpell(c) && !c.IsFieldCard() && !zm.HasBattlefieldSpace(me)) continue; // 场地卡落场地格不计容量（P8）
                    if (!TargetDomainService.HasPlayableTargets(core, me, c, m)) continue; // 域空不可出（镜像 PlayCard 预检）
                    // 2026-11-15 审计 §1：所选模式含 AI 无法执行的原子（选格/无预置卡名）→ 不枚举
                    if (m < castDefs.Count && UnsupportedForAi(castDefs[m])) continue;

                    int src = TideObservation.CardIndex(me, me, Zone.Hand, i);
                    // 普通行：全净费可付（动态数量行按 base×N 预过滤，见 ExpandCardTargets）；
                    // P1（2026-11-19 v0.3）：含移动/宣言原子的效果经 AddRowsWithInteraction 逐参数展开
                    if (GameActions.CanAffordCast(core, me, c, m))
                        foreach (var set in ExpandCardTargets(core, me, c, m))
                            AddRowsWithInteraction(core, me, m < castDefs.Count ? castDefs[m] : null,
                                TideActionType.PlayCard, c, m, src, set.Targets,
                                reference: ReferencePickOf(core, me, c, m, set.Targets),
                                pickPlan: set.Plan, pickMacro: set.Macro); // A6 计划随行；v22 S2a macro 选项行
                }
            }

            // v10（2026-11-02）牌库顶虚拟手牌：TopDeckAsHandAura 光环命中己方且牌库非空 → deck[0]
            // 与手牌出牌同构枚举（镜像引擎 PlayCard fromZone=Deck 路径；授权口=TopDeckPlaySource，
            // 引擎侧终审）。不放地/不充能（虚拟手牌规则：不计手牌上限/不可弃/放地）；响应窗口不枚举
            //（RespondPlay 恒手牌源，与引擎 PlayCardInResponse 口径一致）。
            // sourceIndex=观测牌库顶槽 [184]（zoneKind=7 同卡同槽，模型可分）。
            if (!RuleAuraSystem.ScopeHits(RuleAuraComponents.TopDeckAsHandAura, me)) return;
            var deck = zm.GetCards(me, Zone.Deck);
            if (deck == null || deck.Count == 0) return;
            var top = deck[0];
            if (!RuleHooks.CanPlay(core, me, top, Zone.Deck)) return;
            if (GameActions.GetPayloadGateReject(core, me, top) != null) return;
            int topModes = ModeCount(top);
            var topDefs = GameActions.GetCastableEffectDefinitions(top);
            for (int m = 0; m < topModes; m++)
            {
                if (!IsSpell(top) && !top.IsFieldCard() && !zm.HasBattlefieldSpace(me)) continue;
                if (!TargetDomainService.HasPlayableTargets(core, me, top, m)) continue;
                if (!GameActions.CanAffordCast(core, me, top, m)) continue;
                if (m < topDefs.Count && UnsupportedForAi(topDefs[m])) continue; // 2026-11-15 审计 §1 同手牌口径
                foreach (var set in ExpandCardTargets(core, me, top, m))
                    AddRowsWithInteraction(core, me, m < topDefs.Count ? topDefs[m] : null,
                        TideActionType.PlayCard, top, m, TideObservation.DeckTopSlot, set.Targets,
                        reference: ReferencePickOf(core, me, top, m, set.Targets),
                        pickPlan: set.Plan, pickMacro: set.Macro); // A6 计划随行；v22 S2a macro 选项行
            }
        }

        private void EnumerateActivate(GameCore core, Player me, ZoneManager zm)
        {
            var executor = core.StackEngine.GetExecutor();
            var phase = core.TurnEngine.CurrentPhase.Phase;
            int turn = core.TurnEngine.TurnNumber;

            var bf = BattlefieldUnits(zm, me); // v15 拆场地：i 与观测战场单位槽序对齐（场地不占单位槽）
            for (int i = 0; i < bf.Count; i++)
            {
                var src = bf[i];
                // 结界禁主动效果（2026-10-15 改版）——镜像引擎 ActivateEffect 来源闸，直接跳过
                if (Attribute.CounterRules.UsesDurabilityEconomy(src)) continue;
                // §11 预检：过载卡主动效果失效——不入动作空间（不记账；运行时闸在 GameActions）
                if (Attribute.SuppressRules.IsOverloaded(src)) continue;
                foreach (var def in GetEffectDefinitions(src))
                {
                    if (!def.IsActivatedEffect) continue;
                    // 移动原子（2026-10-31 场面轴3c）+ 卡名宣言（2026-11-15 审计 §1.2）：不枚举——
                    // 枚举器的动作行无选格/卡名参数，AI 发动=白付代价空转
                    if (UnsupportedForAi(def)) continue;
                    //（充能跳过已随 2026-11-05 充能系统动作化改版删除——充能不再是卡上效果。）
                    if (!executor.CanActivate(def, src, me, me, phase, turn)) continue;

                    int slot = TideObservation.CardIndex(me, me, Zone.Battlefield, i);
                    AddActivatedRows(core, me, src, def, TideActionType.Activate, slot);
                }
            }
        }

        /// <summary>与 SimpleAI.UnsupportedForAi 同口径（2026-11-15 审计 §1 立，P1/P3 2026-11-19 清空）：
        /// MoveUnit/SearchDeck/DeclareHand/DeclareDeck/ProphecyNextCard 已全部接线
        /// InteractionParams（逐参数展开，见 InteractionVariants），本闸现无条目——保留给未来
        /// 新增交互原子（接线前照旧整效果裁剪防白付）。</summary>
        private static bool UnsupportedForAi(EffectDefinition def)
        {
            // P1（2026-11-19 v0.3）：移动选格与宣言卡名已接线（InteractionParams 透传 + 本枚举器
            // 逐参数展开，见 InteractionVariants），原「MoveUnit / 无预置 SearchDeck·DeclareHand·
            ///DeclareDeck」两条裁剪删除——本闸当前无条目，保留口子给未来新增交互原子（接线前照旧裁剪防白付）。
            return false;
        }

        /// <summary>主动动作行（带逐目标展开）：Main=Activate / 响应窗口=RespondActivate 共用。
        /// 展开口径：def 自身 SelectionMode/组合域（主动无抉择模式，modeIndex 恒 0）。
        /// A6（2026-11-24 逐目标单选）：多目标/任意数量/动态数量改首步行（TargetPickPlan 随行，
        /// 驱动开闸累积）；动态可付性预滤随 Counts 退役（EmitFromPlan 存在性检查收口）。</summary>
        private void AddActivatedRows(GameCore core, Player me, Card src, EffectDefinition def,
            TideActionType type, int sourceSlot = -2)
        {
            if (UnsupportedForAi(def)) return; // 2026-11-15 审计 §1：交互原子不支持（主动/响应共用闸）
            if (sourceSlot == -2) sourceSlot = TideObservation.IndexOfCard(core, me, src);
            var expansions = new List<TargetSet>();
            ExpandDefinitionTargets(core, me, src, def, 0, expansions);
            if (expansions.Count == 0) expansions.Add(default);
            bool response = type == TideActionType.RespondActivate;
            foreach (var set in expansions)
                AddRowsWithInteraction(core, me, def, type, src, 0, sourceSlot, set.Targets,
                    response, effect: def, pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 展开 + A6 计划随行；v22 S2a macro 选项行
        }

        private void EnumerateAttack(GameCore core, Player me, Player opp, ZoneManager zm)
        {
            // 2026-09-16 战斗接入栈机器：攻击=速度0栈对象逐攻击开窗——动作语义不变
            //（Apply→GameActions.DeclareAttack 上栈，随后响应窗口/DrainStack 结算）。
            // v15 拆场地：攻方/对方单位列表剔场地（i/j 与观测战场单位槽序对齐）；
            // 场地可被攻击（2026-11-18 场地特殊化拍板）——目标槽=场地专用槽 [189]/[190]。
            var bf = BattlefieldUnits(zm, me);
            var oppBf = BattlefieldUnits(zm, opp);
            var oppField = FieldCardOf(zm, opp);
            for (int i = 0; i < bf.Count; i++)
            {
                var atk = bf[i];
                if (Attribute.SuppressRules.IsOverloaded(atk)) continue; // §11 预检：过载卡拒绝宣言——不入动作空间（不记账）
                if (!core.CombatSystem.CanDeclareAttack(atk, me)) continue;

                for (int j = 0; j < oppBf.Count; j++)
                {
                    var t = oppBf[j];
                    if (!core.CombatSystem.CanAttackTarget(atk, t, me)) continue;
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = t,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = TideObservation.CardIndex(me, opp, Zone.Battlefield, j),
                        TargetKindCode = 1,
                    });
                }

                // 攻击对方场地（每次结算固定 −1 耐久——引擎侧 FieldRules 口径）：
                // TargetIndex=场地专用槽（FieldSlotOf），TargetKindCode=1（卡目标——角色攻击行同）。
                if (oppField != null && core.CombatSystem.CanAttackTarget(atk, oppField, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = oppField,
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = TideObservation.FieldSlotOf(me, opp),
                        TargetKindCode = 1,
                    });
                }

                if (core.CombatSystem.CanAttackTarget(atk, opp, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = atk,
                        Target = opp, // 对方玩家（无卡槽 → TargetIndex = -1）
                        SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                        TargetIndex = -1,
                        TargetKindCode = 2,
                    });
                }
            }

            // 角色攻击行（2026-10-10 角色参战遗留收口）：弹药=HeroAttackCounter 层数（CanDeclareAttack
            // 的 GetPower 分支同门），无卡槽 → Card=null/SourceIndex=-1；Apply 按 HeroAttacker 分流。
            if (core.CombatSystem.CanDeclareAttack(me, me))
            {
                for (int j = 0; j < oppBf.Count; j++)
                {
                    var t = oppBf[j];
                    if (!core.CombatSystem.CanAttackTarget(me, t, me)) continue;
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = t,
                        SourceIndex = -1,
                        TargetIndex = TideObservation.CardIndex(me, opp, Zone.Battlefield, j),
                        TargetKindCode = 1,
                    });
                }

                if (core.CombatSystem.CanAttackTarget(me, opp, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = opp,
                        SourceIndex = -1,
                        TargetIndex = -1,
                        TargetKindCode = 2,
                    });
                }

                // 角色攻击对方场地（v15：目标=场地专用槽，与单位攻击行同口径）
                if (oppField != null && core.CombatSystem.CanAttackTarget(me, oppField, me))
                {
                    Actions.Add(new TideAction
                    {
                        Type = TideActionType.Attack,
                        Card = null,
                        HeroAttacker = true,
                        Target = oppField,
                        SourceIndex = -1,
                        TargetIndex = TideObservation.FieldSlotOf(me, opp),
                        TargetKindCode = 1,
                    });
                }
            }
        }
    }
}
