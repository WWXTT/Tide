using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 分支条件运行时评估器。两族：
    /// ① 产出条件族（自由分支·Outcome，2026-10-05 定案收敛五项）：DmgKillsTarget/DeclareHit/DeclareMiss
    ///   读当前目标的 EffectOutcome 即时判定；ProphecyHit/Miss 为延迟验证——引擎拦截为 PendingProphecy，
    ///   由 ProphecySystem 在验证时刻结算（此处兜底恒假）。
/// ② 局面状态族（有限分支·Gate，2026-09-22）读 EffectExecutionContext（生命/卡组/生物对比、
///   本回合第一个效果、「唯一」无条件门（纯构筑限量标识）与「专一」纯度门（2026-12-13 起：入局卡组
///   纯度不达标=假——纯度标识）——通用门，任意主
///   效果原子可挂，per-target 结果恒同；
    ///   2026-11-29 起主动效果与自动（触发/登场）效果**都可挂**：谓词只读局面，不看效果形态。
    /// 有限分支语义（2026-10-09 定案）：达标 → Then 奖励；不达标 → 不奖励也不惩罚（纯条件奖励）。
    /// 产出族其余条件（TargetSurvived/Overkill/TargetStillWounded/Overheal）已删（2026-10-05 用户定案）。
    /// 拦截式改写族（DmgRewrite*）已随四条改写迁往唯一光环退役（2026-10-05）。
    /// 诅咒门（CurseOnDraw）不还原——诅咒通道=引擎主干行 EngineCurseOnDraw（2026-10-08 接棒）。
    /// </summary>
    public static class BranchConditionEvaluator
    {
        public static bool Evaluate(
            string conditionId,
            EffectOutcome outcome,
            int param = 0,
            string stringParam = null,
            EffectExecutionContext context = null)
        {
            if (string.IsNullOrEmpty(conditionId) || outcome == null)
                return false;

            switch (conditionId)
            {
                // ---- 伤害族 ----
                case "DmgKillsTarget":
                    return outcome.AnyKilled;

                // ---- 信息族：宣言（即时验证，读产出） ----
                case "DeclareHit":
                    return outcome.DeclareHit;
                case "DeclareMiss":
                    return !outcome.DeclareHit;

                // ---- 信息族：预言（延迟验证）----
                // 不应被内联评估：执行引擎拦截为 PendingProphecy，由 ProphecySystem 在验证时刻结算。
                // 此处为防御性兜底（未命中）。
                case "ProphecyHit":
                case "ProphecyMiss":
                    return false;

                // ---- 局面状态族（有限分支·Gate，2026-09-22 定案：读 context 而非产出，通用门——任意主效果原子可挂；
                //      2026-11-29 起同时支持主动与自动（触发/登场）效果挂载：谓词只读局面，与效果形态无关）----
                // per-target 评估结果恒同（幂等读局面），沿用逐目标评估无害。
                case "Unique": // 唯一（2026-11-29 由「命运一抽」改版）：纯构筑限量标识，**奖励无条件触发**——
                    // 限量改走唯一门（每卡组 1 张，ComposerCatalog.IsUniqueGate），不再看准备阶段是否自然抽到。
                    return true;
                case "Devotion": // 专一（2026-11-30 定案；2026-12-13 改口径）：看**入局卡组的纯度**——
                    // 卡组可以带（构筑界面只警告），但纯度不达标的卡组专一无效（本门恒假，奖励不触发）。
                    // 纯度单源 ComposerCatalog.AuditDevotion：只能由一种卡携带专一（不同卡即使奖励内容
                    // 相同也不算同一种，同名多张可），且卡组不含其他任何有限分支/自由分支效果。
                    // 入局卡表未留存（教学直入/无头夹具等没走 InitGame 的场合）沿旧口径恒真。
                    return DevotionPure(context);
                case "DrawnInStandbyThisTurn": // 已废弃（2026-11-29 唯一改版，表行 GateId 已改 Unique）——
                    // 保留旧键仅作存档数据兜底；无门引用，判定回落「准备阶段自然抽到」。
                    return HostCard(context) != null
                        && MatchStatsService.Instance?.WasDrawnInStandbyThisTurn(context.Controller, HostCard(context)) == true;
                case "LifeBelowOpp":   // 生命低于对手
                    return Opp(context) != null && context.Controller.GetLife() < Opp(context).GetLife();
                case "LifeAboveOpp":   // 生命高于对手
                    return Opp(context) != null && context.Controller.GetLife() > Opp(context).GetLife();
                case "DeckBelowOpp":   // 卡组剩余低于对手
                    return Opp(context) != null && DeckCount(context, context.Controller) < DeckCount(context, Opp(context));
                case "DeckAboveOpp":   // 卡组剩余高于对手
                    return Opp(context) != null && DeckCount(context, context.Controller) > DeckCount(context, Opp(context));
                case "CreaturesBelowOpp": // 场上生物低于对手
                    return Opp(context) != null && CreatureCount(context, context.Controller) < CreatureCount(context, Opp(context));
                case "CreaturesAboveOpp": // 场上生物高于对手
                    return Opp(context) != null && CreatureCount(context, context.Controller) > CreatureCount(context, Opp(context));
                case "FirstEffectThisTurn": // 本回合的第一个效果（2026-11-29 由「本回合使用的第一张卡」改口径）：
                    // **自己的回合中、该玩家第一个「发动」的效果**——主动与自动都算（法术/激活/响应/事件触发/
                    // 登场各算一次），计数源 MatchStatsService.EffectsStarted（ExecuteAsync 入口登记，含正在
                    // 结算的这个，故结算期读 1 即「自己就是第一个」）。旧口径读 CardsPlayed（只数出牌宣言），
                    // 已废弃。
                    // 预评口径（SimulatedPreview，2026-10-21 金圈时序）：宣言未登记——本回合尚未发动效果（0）
                    // = 这将是第一个，金圈应在发动前就亮。
                    if (context?.Controller == null) return false;
                    var gateCore = GameCore.Instance;
                    if (gateCore?.TurnEngine != null && gateCore.TurnEngine.TurnPlayer != null
                        && gateCore.TurnEngine.TurnPlayer != context.Controller)
                        return false; // 不是自己的回合 → 本门恒假（「自己的回合中」是门语义的一部分）
                    return MatchStatsService.Instance != null
                        && MatchStatsService.Instance.GetStat(context.Controller,
                            MatchStatsService.EffectsStarted, StatScope.ThisTurn)
                            == (context.SimulatedPreview ? 0 : 1);
                // ---- 局面状态族·二批（2026-09-22 追加，预算 2）----
                case "LandsGe7":   // 操控地数量 ≥ 7（地牌=元素池中未耗尽的地牌张数）
                    return context?.Controller != null && context.ElementPool != null
                        && context.ElementPool.GetPooledCards(context.Controller).Count >= 7;
                case "LandsGt9":   // 操控地数量 ≥ 9（2026-11-03 用户定案：门 = ≥9；
                                   //  **key 名保留 LandsGt9 兼容存量数据**，语义以原子表行「操控地数量≥9」为准）
                    return context?.Controller != null && context.ElementPool != null
                        && context.ElementPool.GetPooledCards(context.Controller).Count >= 9;
                case "HandEmpty":  // 手牌数量 = 0（预评口径同 FirstEffectThisTurn：手里只剩本张=发动后即空）
                    return context?.Controller != null
                        && (context.ZoneManager?.GetCards(context.Controller, Zone.Hand)?.Count ?? 1)
                            == (context.SimulatedPreview ? 1 : 0);
                case "LifeLe7":    // 角色生命值 ≤ 7
                    return context?.Controller != null && context.Controller.GetLife() <= 7;
                case "LandsLe3":   // 操控地数量 ≤ 3（2026-11-16 曾削弱 ≤3 → ≤2，同日用户改回 ≤3——早期地少=快攻奖励窗；
                                   //  **key 名保留 LandsLe3 兼容存量数据**（同 LandsGt9 先例），语义以原子表行「操控地数量≤3」为准；
                                   //  地牌口径同 LandsGe7：元素池中未耗尽的地牌张数）
                    return context?.Controller != null && context.ElementPool != null
                        && context.ElementPool.GetPooledCards(context.Controller).Count <= 3;

                default:
                    return false; // 未知条件 id 恒假
            }
        }

        private static Player Opp(EffectExecutionContext context) => context?.Controller?.Opponent;

        /// <summary>专一门判定（2026-12-13 用户定案「可以带，带了专一无效」）：读宿主卡控制者的入局卡表
        /// 快照（GameCore.OriginalDeckOf——InitGame 装载点留存、洗牌抽牌前的卡组，token 模板卡不入册）
        /// 跑 ComposerCatalog.AuditDevotion；纯=真，不纯=假。无活动对局/无控制者/未留存入局卡表=真
        ///（沿用旧「恒真」口径，避免纯函数评估与无头夹具被误判）。</summary>
        private static bool DevotionPure(EffectExecutionContext context)
        {
            var controller = context?.Controller;
            var deck = controller != null ? GameCore.Instance?.OriginalDeckOf(controller) : null;
            return deck == null || ComposerCatalog.AuditDevotion(deck).Ok;
        }

        /// <summary>宿主卡：施放链路上的卡实例（魔法卡 Source=角色，先读 CastCard 退回 Source）。</summary>
        private static Card HostCard(EffectExecutionContext context)
            => context == null ? null : (context.CastCard ?? context.Source as Card);

        private static int DeckCount(EffectExecutionContext context, Player player)
            => context?.ZoneManager?.GetCards(player, Zone.Deck)?.Count ?? 0;

        private static int CreatureCount(EffectExecutionContext context, Player player)
        {
            var cards = context?.ZoneManager?.GetCards(player, Zone.Battlefield);
            if (cards == null) return 0;
            return cards.Count(c => c is IHasSupertype st && st.Supertype == Cardtype.Creature);
        }

        /// <summary>条件 id 是否被评估器识别（验证器/自检用：条件目录=本评估器 switch，原 BranchConfigTable 已删）</summary>
        public static bool IsKnownCondition(string conditionId)
        {
            switch (conditionId)
            {
                case "DmgKillsTarget":
                case "DeclareHit":
                case "DeclareMiss":
                case "ProphecyHit":
                case "ProphecyMiss":
                // 局面状态族（有限分支·Gate，2026-09-22）
                case "Unique":
                case "Devotion": // 专一（2026-11-30）：纯构筑纯度标识，判定看入局卡组纯度（2026-12-13 起不纯=假）
                case "DrawnInStandbyThisTurn": // 已废弃键（2026-11-29 唯一改版）——仅存档数据兜底
                case "LifeBelowOpp":
                case "LifeAboveOpp":
                case "DeckBelowOpp":
                case "DeckAboveOpp":
                case "CreaturesBelowOpp":
                case "CreaturesAboveOpp":
                case "FirstEffectThisTurn":
                // 局面状态族·二批（2026-09-22 追加）
                case "LandsGe7":
                case "LandsGt9":
                case "HandEmpty":
                case "LifeLe7":
                case "LandsLe3":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>是否为延迟验证条件（预言族）——执行引擎据此把分支打包成 PendingProphecy 而非即时结算</summary>
        public static bool IsDelayedCondition(string conditionId)
        {
            return conditionId == "ProphecyHit" || conditionId == "ProphecyMiss";
        }

        /// <summary>有限分支（Gate）逐门预评单源（2026-11-30 用户定案：对战卡面奖励绿/红着色）：
        /// 「host 这张卡现在打出/触发，该门是否即达成」——与 BattleScreen.Fans.GateArmedNow（金圈判据）
        /// 同口径的 SimulatedPreview 预评（FirstEffectThisTurn/HandEmpty 按「打出后」读数），Controller
        /// 读宿主卡控制者（金圈原用 P1——手牌卡等价，战场单位/对手卡由此泛化）。
        /// 返回 null=不可评估（非 Gate 载荷/空 gateId/CostGate 哨兵/未知门/无活动对局）——消费方
        /// 据此不上色；true=能达成；false=未达成。局面门族条件只读局面（outcome 不参与），
        /// 传全新 EffectOutcome 即可；**不可**改用 BranchEngines.EvaluateActiveCondition（拼抢
        /// 分支有弃牌副作用）。消费面=金圈 GateArmedNow（卡面文字着色已于 2026-11-30 二次定案改固定色，
        /// 不再走此口）。</summary>
        public static bool? IsGateArmedPreview(Card host, BranchEntryData b)
        {
            if (host == null || b == null || (BranchSettleKind)b.settle != BranchSettleKind.Gate
                || string.IsNullOrEmpty(b.gateId))
                return null;
            if (b.gateId == ComposerCatalog.CostGateId) return null; // 代价门=UI 哨兵不落盘，防御
            if (!IsKnownCondition(b.gateId)) return null;             // 未知门（含存档废键）不上色
            var core = GameCore.Instance;
            if (core == null || core.ZoneManager == null || core.ElementPool == null) return null;
            var ctx = new EffectExecutionContext
            {
                Controller = host.GetController(),
                Source = host,
                CastCard = host,
                ZoneManager = core.ZoneManager,
                ElementPool = core.ElementPool,
                SimulatedPreview = true, // 预评口径：按「这张打出/触发后」评估（首效果计 0、手牌剩 1 等）
            };
            return Evaluate(b.gateId, new EffectOutcome(), b.condParam, b.condStr, ctx);
        }
    }
}
