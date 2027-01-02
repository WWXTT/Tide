using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：动作到引擎调用桥：Apply/ActivateWithTargets/兜底/Pin；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>把动作映射回引擎调用。返回 false 表示引擎拒绝（枚举口径漂移时的保守兜底，driver 据此重观测）。</summary>
        public static bool Apply(GameCore core, Player me, TideAction a)
        {
            switch (a.Type)
            {
                case TideActionType.PlayCard:
                    // v10 牌库顶变体行：卡在牌库（TopDeckAsHandAura 授权）→ fromZone=Deck
                    //（引擎 PlayCard 内 TopDeckPlaySource 终审，未授权安全拒）；否则照旧手牌源
                    // 2026-11-15 目标选择对齐：预选目标 + 动态数量原样交给引擎（结算期不再反问）
                {
                    // P1 v0.3：交互参数随声明入栈
                    var played = GameActions.PlayCard(core, me, a.Card, a.Targets,
                        core.ZoneManager.IsCardInZone(a.Card, me, Zone.Deck) ? Zone.Deck : Zone.Hand,
                        a.ModeIndex, null, a.DynamicCounts, a.Interaction, out _);
                    if (played) TryPinPlacementCell(core, me, a); // P2：声明成功即 Pin（入场 Resync 钉优先）
                    return played;
                }
                case TideActionType.PlayLand:
                    // ModeIndex 复用为锁色选择（2026-10-11：-1=缺省主色，否则=ManaType 枚举值）。
                    // v24（2026-12-01 P2）macro 行（PickMode=3、Card=null）：按 GreenPlan.LandBurnPriority
                    // 从非 key 可作地卡里挑一张（排除折叠 key 与带「费用降低（绿）」指示物的卡——与脚本
                    // 「折扣卡永不当地」同口径），锁色=行 ModeIndex（不重算，模型选了哪色就是哪色）；
                    /// 无可挑（keep 漂移等）返回 false 交 driver 重观测。
                    if (a.Card == null && a.PickMode == 3)
                    {
                        var pick = PickLandFoldCard(core, me);
                        if (pick == null) return false;
                        return GameActions.AddToElementPool(core, me, pick,
                            a.ModeIndex >= 0 ? (ManaType)a.ModeIndex : (ManaType?)null);
                    }
                    return GameActions.AddToElementPool(core, me, a.Card,
                        a.ModeIndex >= 0 ? (ManaType)a.ModeIndex : (ManaType?)null);
                case TideActionType.Activate:
                case TideActionType.RespondActivate:
                    return ActivateWithTargets(core, me, a.Effect, a.Card, a.Targets, a.DynamicCounts,
                        a.Type == TideActionType.RespondActivate, a.Interaction);
                case TideActionType.MoveUnit:
                    return GameActions.MoveUnit(core, me, a.Card, a.CellX, a.CellZ);
                case TideActionType.DeclareCharge:
                    return GameActions.DeclareCharge(core, me, a.Card, a.CellX, a.CellZ);
                case TideActionType.TakeStance:
                    return GameActions.TakeStance(core, me, a.Card, out _);
                case TideActionType.ReserveAssist:
                    return GameActions.ReserveAssist(core, me, a.Card, a.Charger, a.Target, out _);
                case TideActionType.Attack:
                    return GameActions.DeclareAttack(core, me, a.Card, a.Target);
                case TideActionType.EndTurn:
                    return GameActions.EndTurn(core, me);
                // case TideActionType.HeroSkill 已随 2026-12-25 定稿版移除角色技能系统删除
                //（GameActions.ActivateHeroSkill 四重载同批退役；枚举器不再产生该行，落 default 返回 false）。
                case TideActionType.VoluntaryTrigger:
                    return a.Pending != null && core.StackEngine.PlayerActivateVoluntary(a.Pending);
                case TideActionType.PassPriority:
                    return GameActions.PassPriority(core, me);
                case TideActionType.RespondPlay:
                {
                    var played = GameActions.PlayCardInResponse(core, me, a.Card, a.Targets, a.ModeIndex,
                        null, a.DynamicCounts, a.Interaction, out _); // P1 v0.3：交互参数随声明入栈
                    if (played) TryPinPlacementCell(core, me, a); // P2：声明成功即 Pin
                    return played;
                }
                case TideActionType.Guard:
                    // 角色守卫（2026-11-15）：Guarder 承载生物/角色（Apply 收口单源）
                    return a.Guarder != null && a.AttackInstance != null
                        && core.StackEngine.PushGuardDeclaration(a.Guarder, a.AttackInstance, me);
                case TideActionType.TapCreature:
                    return GameActions.TapCreatureForElement(core, me, a.Card);
                case TideActionType.GreenCycle:
                    // v24（2026-12-01 P2）：[4]modeIndex 分流——0=旧两步「牺牲→归根」（原 ApplyGreenCycle）；
                    // 2026-12-25 英雄技能退役：其牺牲臂（HeroSkill 行查找 → GameActions.ActivateHeroSkill）
                    // 整段删除，且 mode 0 行自 2026-12-07 起不再枚举——该档恒不可执行，返回 false 交 driver
                    // 重观测（不回滚）。3=Payoff / 4=尾段 PayoffCast = GreenOptionExecutor 整段内部执行
                    //（任一图元失败返回 false 交 driver 重观测，不回滚）。
                    if (a.ModeIndex == 0) return false;
                    return GreenOptionExecutor.Apply(core, me, a.ModeIndex);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 响应窗口停靠预检：手牌是否存在任一可响应卡（速度门 + 基础可玩性 + 任一模式可付）。
        /// 与 EnumerateResponses 的 RespondPlay 预检同口径（早退版）——driver 据此判定
        /// 「候选 &gt; 0 停靠」，避免停靠后枚举出空表（契约第 4 节：停靠仅在候选&gt;0 时发生）。
        /// </summary>
        public static bool HasRespondableHandCard(GameCore core, Player p)
        {
            var engine = core?.StackEngine;
            var zm = core?.ZoneManager;
            if (engine == null || zm == null || p == null || engine.IsEmpty || (engine.IsResolving && !engine.NestedWindowActive)) return false;
            if (engine.CurrentPriorityHolder != p) return false;

            var hand = zm.GetCards(p, Zone.Hand) ?? new List<Card>();
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            foreach (var c in hand)
            {
                if (c == null || !RuleHooks.CanPlay(core, p, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, p, c) != null) continue; // 代价门槛镜像（2026-10-04：全价过地牌上限/代价无目标）
                if (!engine.SpeedCounter.CanActivate(
                        SpeedCalculator.GetCardCastSpeed(c), EffectActivationType.Voluntary, engine.IsEmpty)) continue;
                if (!IsSpell(c) && !zm.HasBattlefieldSpace(p)) continue; // 2026-12-03 场地概念移除：永久物统一占容量
                int modes = ModeCount(c);
                for (int m = 0; m < modes; m++)
                    if (GameActions.CanAffordCast(core, p, c, m)) return true;
            }
            return false;
        }

        /// <summary>
        /// 按签名摘除动作（本回合内引擎已拒绝/无进展的动作不再出现在选项表里——「只给可以操作的选项」），
        /// 特征张量同步重建。EndTurn/PassPriority 永远不会被摘除（driver 只对兜底动作之外的记签名）。
        /// </summary>
        public void RemoveAll(HashSet<string> banned)
        {
            if (banned == null || banned.Count == 0 || Actions.Count == 0) return;
            Actions.RemoveAll(a => a.Type != TideActionType.EndTurn && a.Type != TideActionType.PassPriority
                                    && banned.Contains(a.Signature));
            BuildFeatures();
        }

        /// <summary>
        /// 空表兜底（2026-09-30 v2 修复，当晚复发修正）：动作表为空时补一行保证回合/窗口必然流动——
        /// 响应停靠 = PassPriority，Main 停靠 = EndTurn。空表曾致自对弈整局冻结：
        /// 零合法行 → 模型全掩码下均匀采样 → 下标越界 → driver 无操作兜底 → 同状态死循环
        /// （实测熵恒 ln512、每步随引擎态变慢、最终单步超时杀死训练）。
        /// 空表成因 = 停靠判定（TryResolveResponseWindow 候选&gt;0，不查 IsResolving）与
        /// EnumerateResponses 早退守卫（栈空/解析中/优先权人≠停靠者）读到不一致的引擎瞬态。
        /// **特征必须就地手写、不能走 BuildFeatures**：早退路径下 _core/_me 为 null，BuildFeatures
        /// 的空上下文守卫会写全 0 特征（valid=0），兜底行对模型仍是掩码位——首版兜底因此无效复发。
        /// </summary>
        public void AppendFallback(bool responseStop)
        {
            if (Actions.Count > 0) return;
            var type = responseStop ? TideActionType.PassPriority : TideActionType.EndTurn;
            Actions.Add(responseStop
                ? new TideAction { Type = TideActionType.PassPriority, ResponseContext = true, SourceIndex = -1, TargetIndex = -1 }
                : new TideAction { Type = TideActionType.EndTurn });
            Features = new float[TideObservation.NAction];
            Features[0] = 1f;          // valid —— 兜底行必须可选，否则全掩码均匀采样照旧
            Features[1] = (int)type;
        }

        // ===================================================== Apply 辅助 =====================================================

        /// <summary>
        /// 带目标的主动激活（镜像 NetworkIntentApplier.ActivateWithTargets）：targets 空 → 公共入口
        /// ActivateEffect（响应窗口走 ActivateEffectInResponse——主阶段闸不适用于连锁）；
        /// 有预选目标 → PendingEffect.Create 携带 SelectedTargets 走 PlayerActivateVoluntary
        /// （速度门/记速器在栈机器内；横置消耗同口径）。
        /// 2026-11-15 目标选择对齐：dynamicCounts 先落效果原子（base×N 计价；null=无动态）。
        /// </summary>
        /// <summary>P2（2026-11-19 §3.1）：永久物落格——声明成功后 PinCard（镜像
        /// SimpleAI.TryPinPlacement 时点：声明成功即 Pin，入场 Resync 钉优先生效）。
        /// 无棋盘（无头/服务器未装配 MoveUnitRules）/非法下标/格已占（竞态）=自然跳过，
        /// 引擎 first-free 兜底——SimpleAI 行为不变（其自带 TryPinPlacement 不经此口）。</summary>
        private static void TryPinPlacementCell(GameCore core, Player me, TideAction a)
        {
            if (a.PlacementCell < 0 || a.Card == null || a.Card.IsSpellCard()) return;
            var board = GameBoard.MoveUnitRules.Current;
            if (board == null) return;
            var cells = GameBoard.BoardLayout.UnitCells(board.PlayerIndex(me));
            if (a.PlacementCell >= cells.Count) return;
            var cell = cells[a.PlacementCell];
            if (board.CardAt(cell.x, cell.z) != null) return; // 竞态占用：不 Pin，引擎兜底
            board.PinCard(a.Card, cell.x, cell.z);
        }

        private static bool ActivateWithTargets(GameCore core, Player player, EffectDefinition effect,
            Card source, List<Entity> targets, IReadOnlyList<int> dynamicCounts, bool responseContext,
            InteractionParams interaction = null)
        {
            if (effect == null) return false;
            // 动态数量：预检/扣费/执行同表（幂等；null 无操作）
            CostDerivationService.ApplyDynamicCounts(effect, dynamicCounts);
            if (targets == null || targets.Count == 0)
            {
                // P1 v0.3：无目标行（AutoTake 免弹档/无域效果）也要带交互参数——
                // 移动格随声明入栈，结算期 handler 消费（此前早退丢参 → 移动空转）；
                // 修复（2026-11-19 反馈）：响应位改走 ActivateEffectInResponse 正口带参
                ///（此前借道 ActivateEffect 会错过响应门/优先权判定）
                if (responseContext)
                    return GameActions.ActivateEffectInResponse(core, player, effect, source, interaction, out _);
                return GameActions.ActivateEffect(core, player, effect, source, null, null, 0, interaction, out _);
            }

            // 2026-12-03：预选目标路径同源预检/支付发动代价（结界耐久/生物横置）。
            if (effect.IsActivatedEffect && !Attribute.CounterRules.CanPayActivationCost(source, out _))
                return false;

            var pending = PendingEffect.Create(
                effect, source, player,
                core.TurnEngine.TurnPlayer,
                core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby);
            pending.SelectedTargets = targets;
            if (interaction != null) pending.Interaction = interaction; // P1 v0.3：交互参数随待发入栈
            var activated = core.StackEngine.PlayerActivateVoluntary(pending);
            if (activated && effect.IsActivatedEffect && source != null)
                Attribute.CounterRules.PayActivationCost(core, source);
            return activated;
        }

        // ===================================================== Main 枚举 =====================================================

        private static TideAction EndTurnAction() => new TideAction { Type = TideActionType.EndTurn };
    }
}
