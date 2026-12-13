using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    // ================================================================
    // 代价接口与数据
    // ================================================================

    /// <summary>
    /// 代价类型（2026-09-14 代价原子化定案：资源类特殊代价——弃牌/生命/沉睡/送墓/自紊乱/对手增益——
    /// 全部退役，由**代价栏 Payload 原子**承载（流失生命=LifeLoss、弃手牌=DiscardCard、送墓=MillCard
    /// 等，付费步执行——2026-10-28 P1：只执行、不发放）。2026-10-31 墓碑清理：原中段值已删、
    /// Payload 由保号 =7 重排为 =1；全仓数据同步迁移（仅 TutorialEffects.json 一处 cost.type）。
    /// </summary>
    public enum CostType
    {
        /// <summary>元素消耗</summary>
        ElementConsume = 0,
        /// <summary>效果型代价（2026-09-11 定案）：代价栏装载的强制原子效果（如「弃自己 2 张手牌」
        ///「流失 2 点生命上限」），付费步执行（2026-10-28 P1：只执行、不发放——价值在构筑期抵扣）。
        /// Payload 字段承载原子。</summary>
        Payload = 1,
    }

    /// <summary>
    /// 代价实例
    /// </summary>
    [Serializable]
    public class CostInstance
    {
        /// <summary>代价类型</summary>
        public CostType Type;

        /// <summary>数值（元素数量/Payload 未用）</summary>
        public int Value;

        /// <summary>法力类型（元素消耗专用）</summary>
        public ManaType ManaType;

        /// <summary>效果型代价的原子序列（CostType.Payload 专用，2026-09-11；2026-10-16 组装效果代价）：
        /// 付费步逐原子强制执行并按各原子全价/极性色补偿黑/白（多原子可黑白混合）。</summary>
        public List<AtomicEffectInstance> Payloads;
    }

    /// <summary>
    /// 代价执行上下文
    /// </summary>
    public class CostContext
    {
        /// <summary>支付者</summary>
        public Player Payer;

        /// <summary>区域管理器</summary>
        public ZoneManager ZoneManager;

        /// <summary>元素池系统</summary>
        public ElementPoolSystem ElementPool;

        /// <summary>效果来源</summary>
        public Entity Source;

        /// <summary>声明期预选的代价目标（出牌两阶段 2026-10-04 定案；2026-10-16 组装效果代价）：
        /// 出牌声明期（PlayCard/PlayCardInResponse）预选、cast 结算付费步消费——
        /// **按 payload 原子序**逐原子存候选（ExecutePayloadAtomAsync 按 atomIndex 沿用，不重选）；
        /// 无域原子位为 null。null = 非出牌路径（主动/动态效果），结算期照常解析。</summary>
        public List<List<Entity>> PreselectedCostTargets;

        /// <summary>宿主施放卡（2026-11-30 S3b 回归修复）：正在被释放的卡 S3b 后**留在手牌**——
        /// 代价目标解析/弃牌可付计数须沿用声明期「本卡不作代价目标」口径（EvaluatePayloadGate ②
        /// 的 RemoveAll 同源），否则付费步重解析全手牌会把施放中的卡本身捞回弃牌候选。
        /// null=非施放路径（场上主动效果/重放等），无排除语义。</summary>
        public Card CastCard;
    }

    // ================================================================
    // 代价处理器接口与注册表
    // ================================================================

    /// <summary>
    /// 代价处理器接口
    /// </summary>
    public interface ICostHandler
    {
        /// <summary>处理的代价类型</summary>
        CostType CostType { get; }

        /// <summary>检查是否可以支付</summary>
        bool CanPay(CostInstance cost, CostContext context);

        /// <summary>执行支付</summary>
        void Pay(CostInstance cost, CostContext context);

        /// <summary>获取代价描述</summary>
        string GetDescription(CostInstance cost);
    }

    /// <summary>
    /// 代价处理器注册表
    /// </summary>
    public static class CostHandlerRegistry
    {
        private static readonly Dictionary<CostType, ICostHandler> _handlers
            = new Dictionary<CostType, ICostHandler>();

        public static void Register(ICostHandler handler)
        {
            if (handler != null)
                _handlers[handler.CostType] = handler;
        }

        public static ICostHandler GetHandler(CostType type)
        {
            return _handlers.TryGetValue(type, out var handler) ? handler : null;
        }

        public static bool CanPay(CostInstance cost, CostContext context)
        {
            var handler = GetHandler(cost.Type);
            return handler?.CanPay(cost, context) ?? false;
        }

        public static bool Pay(CostInstance cost, CostContext context)
        {
            var handler = GetHandler(cost.Type);
            if (handler == null) return false;
            if (!handler.CanPay(cost, context)) return false;
            handler.Pay(cost, context);
            return true;
        }

        /// <summary>
        /// 检查所有代价是否都可以支付
        /// </summary>
        public static bool CanPayAll(List<CostInstance> costs, CostContext context)
        {
            return costs.All(c => CanPay(c, context));
        }

        /// <summary>
        /// 支付所有代价（原子：先确认可支付「全部」代价，再逐项支付）。
        /// 遵循 MTG 601.2 的「确定总代价 → 不可撤销地支付」模型：
        /// 任一代价不可支付则整体失败且不支付任何代价，从而避免「部分支付」造成的资源丢失。
        /// （不采用支付后回滚：代价事件一旦发布即可能触发观察者，真正的撤销并不安全。）
        /// </summary>
        public static bool PayAll(List<CostInstance> costs, CostContext context)
        {
            if (costs == null || costs.Count == 0)
                return true;

            // 预检：未能确认可支付全部代价时，不开始任何支付
            if (!CanPayAll(costs, context))
                return false;

            foreach (var cost in costs)
            {
                if (!Pay(cost, context))
                    return false;
            }
            return true;
        }
    }

    // ================================================================
    // 内置代价处理器
    // ================================================================

    /// <summary>
    /// 元素消耗代价处理器
    /// 复用 ElementPoolSystem 的 ConsumeElement / CanConsume
    /// </summary>
    public class ElementConsumeCostHandler : ICostHandler
    {
        public CostType CostType => CostType.ElementConsume;

        public bool CanPay(CostInstance cost, CostContext context)
        {
            if (context.ElementPool == null || context.Payer == null) return false;
            var costArr = ElementCost.FromValue(cost.ManaType, cost.Value);
            // 自动横置补足（2026-09-30）：与 GameActions.CanAfford / 出牌付费同口径
            return context.ElementPool.CanPayCostWithAutoTap(costArr, context.Payer);
        }

        public void Pay(CostInstance cost, CostContext context)
        {
            var costArr = ElementCost.FromValue(cost.ManaType, cost.Value);
            // 战报来源标注（2026-09-21）：效果费挂在哪个来源（场上卡/角色）上
            string note = context?.Source != null ? "效果费·" + EffectText.Name(context.Source) : "效果费";
            context.ElementPool.TryPayCostWithAutoTap(costArr, context.Payer, note);
        }

        public string GetDescription(CostInstance cost)
        {
            return $"消耗 {cost.Value} 点{cost.ManaType} 元素";
        }
    }

    // ================================================================
    // 代价相关事件（域事件——发布方为原子 handler，消费方=对局统计）
    // ================================================================
    // 2026-09-14 代价原子化：资源类代价处理器（弃牌/生命/沉睡/送墓/自紊乱/对手增益）随
    // CostOffset 抵消系统退役——资源支付改由**代价栏 Payload 原子**承载（付费步执行 +
    // 错边全价补偿黑/白）。下列域事件保留：改由对应原子 handler 发布——
    // MillCard（磨**自己**牌库=送墓语义）与 LifeLoss（流失**自己**生命上限=支付语义）
    // 在归属==控制者时发布，MatchStatsService 等既有订阅零改动。

    /// <summary>送墓（自己牌库）事件：MillCard 原子磨自己牌库时发布（批量）。</summary>
    public class MillDeckCostEvent : GameEventBase
    {
        public Player Player { get; set; }
        public List<Card> Cards { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>生命支付事件：LifeLoss 原子流失**自己**生命上限时发布（流失敌方=攻击非支付，不发）。</summary>
    public class LifePaymentCostEvent : GameEventBase
    {
        public Player Player { get; set; }
        public int Amount { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 效果型代价处理器（2026-09-11 定案）：代价栏装载的强制原子效果（如「弃自己 2 张手牌」
    /// 「流失 2 点生命上限」「磨自己 5 张牌库」）。
    /// CanPay 恒真（强制效果无支付门槛；声明期可支付闸在 CostPayability）；实际执行在
    /// CostCompensationService.PayPayloadsAsync（付费步异步路径——ICostHandler 接口为同步，
    /// 此处只做注册占位与描述，防双执行）。
    /// </summary>
    public class PayloadCostHandler : ICostHandler
    {
        public CostType CostType => CostType.Payload;

        public bool CanPay(CostInstance cost, CostContext context)
            => cost?.Payloads != null && cost.Payloads.Count > 0;

        public void Pay(CostInstance cost, CostContext context)
        {
            // 异步执行与补偿在 CostCompensationService（付费步），此处不动
        }

        public string GetDescription(CostInstance cost)
        {
            if (cost?.Payloads == null || cost.Payloads.Count == 0) return "代价效果";
            var parts = new List<string>();
            foreach (var atom in cost.Payloads)
                if (atom != null) parts.Add(atom.GetDescription());
            return "代价效果：" + string.Join("；", parts);
        }
    }

    // ================================================================
    // 元素代价支付（2026-09-14：原 CostOffsetService 的元素支付段——兑换面板随抵消系统退役）
    // ================================================================

    /// <summary>
    /// 元素代价支付（纯支付，无兑换）：按颜色聚合需求 → 统一规划器一次出方案（现取现用）。
    /// 2026-10-11 重做：与出牌共用 ElementPool.PlanBill（临时钱包+未横置地牌合成模型）——
    /// 支付链=三色仅本色、灰=[灰,黑,白,三色]（黑白只垫灰）；每种货币（**含灰**）单次贡献 ≤ 地牌槽上限；
    /// 纯色需求量超上限不论货币不可付。黑白获取通道唯一=卡结算（错边/Payload 补偿），落临时钱包。
    /// </summary>
    public static class ElementCostPayment
    {
        /// <summary>非破坏性预检：临时钱包+可横置地牌能否支付全部元素代价（与出牌门禁同口径）。</summary>
        public static bool CanPay(List<CostInstance> elementCosts, CostContext ctx)
        {
            var need = AggregateNeed(elementCosts);
            if (need.Count == 0) return true;
            if (ctx?.Payer == null || ctx.ElementPool == null) return false;
            return ctx.ElementPool.CanPayCostWithAutoTap(need, ctx.Payer);
        }

        /// <summary>同 CanPay（2026-10-04 位置数组口径——DeriveElementCosts 输出直付）。</summary>
        public static bool CanPay(ElementCost elementCosts, CostContext ctx)
        {
            var need = ElementPaymentValidator.NormalizeBill(elementCosts);
            if (need.Count == 0) return true;
            if (ctx?.Payer == null || ctx.ElementPool == null) return false;
            return ctx.ElementPool.CanPayCostWithAutoTap(need, ctx.Payer);
        }

        /// <summary>支付一组元素代价（原子：整账单一次规划，失败不动任何状态）。失败返回 false（调用方中止结算）。
        /// 支付事件携带实际货币组合（临时钱包+系统横置地牌合计口径）。</summary>
        public static bool Pay(List<CostInstance> elementCosts, CostContext ctx)
        {
            var need = AggregateNeed(elementCosts);
            return PayBill(need, ctx);
        }

        /// <summary>同 Pay（2026-10-04 位置数组口径——DeriveElementCosts 输出直付）。</summary>
        public static bool Pay(ElementCost elementCosts, CostContext ctx)
        {
            var need = ElementPaymentValidator.NormalizeBill(elementCosts);
            return PayBill(need, ctx);
        }

        private static bool PayBill(Dictionary<ManaType, int> need, CostContext ctx)
        {
            if (need.Count == 0) return true;
            if (ctx?.Payer == null || ctx.ElementPool == null) return false;

            // 现取现用（2026-10-11）：统一规划「钱包消耗+系统横置」并原子执行
            return ctx.ElementPool.TryPayBillWithAutoTap(need, ctx.Payer, "效果费");
        }

        private static Dictionary<ManaType, int> AggregateNeed(List<CostInstance> elementCosts)
        {
            var need = new Dictionary<ManaType, int>();
            if (elementCosts == null) return need;
            foreach (var c in elementCosts)
            {
                if (c == null || c.Type != CostType.ElementConsume || c.Value <= 0) continue;
                need.TryGetValue(c.ManaType, out var prev);
                need[c.ManaType] = prev + c.Value;
            }
            return need;
        }
    }

    // ================================================================
    // 代价执行服务（2026-09-11 黑白补偿经济；2026-10-28 P1 定案：代价只执行、不发放）
    // ================================================================

    /// <summary>
    /// 代价执行服务（2026-10-28 P1 定案：**代价只执行、不发放**——黑白获得经济退役）：
    /// 代价（Payload 原子）在付费步**强制执行**，不再按全价补偿黑/白元素；
    /// 代价的价值在构筑期以抵扣兑现（CardCostService 代价抵扣 P 行，先灰后最高费用色）。
    /// cast 付费步与主动/动态效果统一走 PayPayloadsAsync。
    /// </summary>
    public static class CostCompensationService
    {
        /// <summary>
        /// 强制支付一组代价（cast 付费步与主动/动态效果共用的唯一路径；2026-10-28 P1：只执行、不发放）。
        /// Payload 在此异步执行（恒可付=强制效果；可支付闸在声明期 CostPayability）。
        /// 逐原子按其自身域解析目标执行（声明期预选目标按 atomIndex 沿用，不重选）；
        /// **任一原子执行失败（无有效目标）→ 整体返回 false**（2026-11-13 定案：代价执行失败=效果无效——
        /// 调用方（cast 付费步/EffectExecutionEngine）据此中止本卡效果；旧口径「该原子跳过、其余照常」
        /// 会让响应窗内代价目标消失的第二张法术白嫖发动）。
        /// </summary>
        public static async Cysharp.Threading.Tasks.UniTask<bool> PayPayloadsAsync(
            List<CostInstance> costs, CostContext ctx)
        {
            if (costs == null || costs.Count == 0) return true;
            if (ctx?.Payer == null) return false;

            bool paid = true;
            foreach (var cost in costs)
            {
                if (cost == null) continue;
                var atoms = cost.Payloads;
                if (atoms == null) continue;
                for (int i = 0; i < atoms.Count; i++)
                {
                    var atom = atoms[i];
                    if (atom == null) continue;
                    if (!await ExecutePayloadAtomAsync(atom, ctx, i))
                        paid = false; // 代价执行失败 → 本效果无效（调用方中止）
                }
            }
            return paid;
        }

        /// <summary>旧名转发（2026-10-28 P1 改名 PayPayloadsAsync；保留防调用点漏改）。</summary>
        [Obsolete("2026-10-28 P1：代价只执行不发放，改用 PayPayloadsAsync")]
        public static Cysharp.Threading.Tasks.UniTask<bool> PayWithCompensationAsync(
            List<CostInstance> costs, CostContext ctx)
            => PayPayloadsAsync(costs, ctx);

        /// <summary>地牌域代价（己方/对方元素池）：与单位域同走「只作用一个目标 + 对手选」。</summary>
        private static bool IsLandCostDomain(AtomicEffectInstance atom)
            => EffectDomainResolver.ContainsZone(atom?.Axis, Zone.ElementPool); // 2.5a：kinds 读取改轴

        /// <summary>执行单个 Payload 原子：按其自身域解析目标，无域以无目标执行（2026-10-28 P1：只执行、不发放）。
        /// 单位域原子（2026-10-31 定案）只作用于一个单位：存活候选唯一直接用；候选 &gt;1 由**对手**现选
        /// （2026-11-02 定案：代价可选目标 &gt;1 时选择权=对手——支付方不再自选；TargetSelectionService，
        /// 不可取消）；域空 → false。
        /// 受惠侧执行：对方域锁定的 payload 以**对手**为控制者执行——产出型原子（SummonToken 等）
        /// 落在控制者侧；己方/双侧以支付者执行。
        /// atomIndex=组装代价的原子序（声明期预选目标按序沿用；单位域声明期不预选=恒现选）。
        /// 返回是否**作用于有效目标**：有域而目标为空 → false（该原子不执行）；
        /// 无域（无目标语义）/正常执行 → true。</summary>
        private static async Cysharp.Threading.Tasks.UniTask<bool> ExecutePayloadAtomAsync(
            AtomicEffectInstance atom, CostContext ctx, int atomIndex)
        {
            if (atom == null) return true;

            bool hasDomain = !EffectDomainResolver.IsEmpty(atom?.Axis); // 2.5a：kinds 读取改轴

            var executor = hasDomain && EffectDomainResolver.AxisSide(atom.Axis) == 1 && ctx.Payer.Opponent != null
                ? ctx.Payer.Opponent
                : ctx.Payer;

            var ectx = new EffectExecutionContext
            {
                Controller = executor,
                Source = ctx.Payer, // 来源=支付者角色（来源归因定案 2026-09-09）
                ZoneManager = ctx.ZoneManager,
                ElementPool = ctx.ElementPool,
                Duration = DurationType.Once,          // 与 PayloadUnitGrant 计价同口径
                SummonDropZone = Zone.Battlefield,
                IsCostPayload = true,                  // 2026-11-04 日志口径：代价原子执行标（销毁事件据此标「代价」）
                CastCard = ctx.CastCard,               // 2026-11-30 S3b 回归修复：施放中的卡不作代价目标（DiscardCard 等消费）
            };

            List<Entity> targets;
            var preselected = ctx.PreselectedCostTargets != null && atomIndex < ctx.PreselectedCostTargets.Count
                ? ctx.PreselectedCostTargets[atomIndex]
                : null;
            if (!hasDomain)
            {
                targets = new List<Entity>(); // 无域代价（无目标语义）：按无目标执行、照常补偿
            }
            else if (CostPayability.IsUnitDomainCost(atom) || IsLandCostDomain(atom))
            {
                // 单位域代价（2026-10-31 用户定案：代价支付禁用全域）——只作用于**一个**单位：
                // 按**支付者视角**解析存活候选——唯一 → 直接用；多个 → 对手现选（2026-11-02 用户定案：
                // 代价可选目标 >1 时选择权=**对手**，不由支付方自选——本地弹选给对手/联机反问下发给
                // 对手座席/AI 代选按对手视角排序，不可取消）；域空 → 本原子不执行（false）。
                // 可付性=能指定一个目标即可（无数值门槛；全额扣减可致属性为负/死亡，量级限制归数据侧）。
                // 2026-11-04：扩展地牌域（己方/对方元素池）——「摧毁一个己方地」类代价也只选一个，
                // 且同样由对手选落点（不能一口气把元素池全摧毁）。
                if (preselected != null && preselected.Count > 0)
                {
                    targets = new List<Entity> { preselected[0] }; // 显式预选路径：只取首个（恒单目标）
                }
                else
                {
                    var resolveCtx = new EffectExecutionContext
                    {
                        Controller = ctx.Payer,
                        Source = ctx.Payer,
                        ZoneManager = ctx.ZoneManager,
                        ElementPool = ctx.ElementPool,
                    };
                    var candidates = EffectHandlerRegistry.ResolveCandidates(atom.Axis, atom.Filter, resolveCtx) /* 2.5a：kinds 读取改轴 */
                        ?? new List<Entity>();
                    candidates.RemoveAll(e => e == null || (e is Card unit && !unit.IsAlive));
                    if (candidates.Count == 0) return false; // 无可指定单位：不执行（声明期闸已拦，此处兜底响应窗口内恶化）
                    targets = candidates.Count == 1 ? candidates
                        : await TargetSelectionService.RequestAsync(new TargetSelectionRequest
                        {
                            Candidates = candidates,
                            MinCount = 1,
                            MaxCount = 1,
                            Chooser = ctx.Payer.Opponent ?? ctx.Payer, // 2026-11-02 定案：候选>1 选择权=对手（无对手位兜底支付者）
                            Title = "为对手指定代价目标",
                            Hint = "对手支付的代价只作用于一个单位，由你指定落点",
                            PromptAtom = atom.Type, // AI 候选排序：代价原子类型（2026-11-01）
                            PromptValue = atom.Value, // 对手视角排序：判「能否打死」（2026-11-02）
                            IsCostTarget = true, // AI 排序按标记判代价语义（不依赖中文标题）
                            CostPayer = ctx.Payer, // AI 排序视角锚：支付方（对手选择=最大化支付方损失）
                            AllowCancel = false, // 强制效果口径：必须选（空答/超时=引擎代选；越界/重复/超量=RequestAsync.ShapePicked
                                                 // 整形——对手无法借应答取消发动，2026-12-13 用户定案「代价选取者不能取消效果发动」）
                        });
                    if (targets == null || targets.Count == 0) return false;
                }
            }
            else if (preselected != null)
            {
                // 出牌两阶段（2026-10-04 定案）：声明期预选的代价目标优先沿用（不重选——
                // 响应窗口内目标死亡/离场由各 handler 过滤；全灭拦截在 ResolveCardCastAsync 扣费前）。
                targets = new List<Entity>(preselected);
            }
            else
            {
                // 目标域按**支付者视角**解析（2026-09-13 修复）：atom 的"对方域"以支付者为基准编写——
                // 原以 executor（受惠侧控制者）视角解析，{2} 敌方被反解成支付者自己，产出落错侧。
                // 受惠侧控制者只承担"产出落在受惠侧"（SummonToken 落区按目标侧/控制器），不参与域解析。
                var resolveCtx = new EffectExecutionContext
                {
                    Controller = ctx.Payer,
                    Source = ctx.Payer,
                    ZoneManager = ctx.ZoneManager,
                    ElementPool = ctx.ElementPool,
                };
                targets = EffectHandlerRegistry.ResolveCandidates(atom.Axis, atom.Filter, resolveCtx) /* 2.5a：kinds 读取改轴 */
                    ?? new List<Entity>();
                // 2026-11-30 S3b 回归修复：施放中的卡（留手）不作代价目标——与声明期 ② 目标门槛
                // 的 RemoveAll(本卡) 同口径（此前仅声明期剔除，付费步重解析全手牌把本卡又捞回来，
                // 弃牌代价可把施放中的自己弃掉）。单位/地牌域分支不剔（源单位自牺牲合法）。
                targets.RemoveAll(e => ReferenceEquals(e, ctx.CastCard));
            }

            if (hasDomain && targets.Count == 0)
            {
                // 2026-10-04 本轮定案：代价没有作用于有效目标 → 不执行、不补偿
                return false;
            }

            ectx.Targets = targets;

            // 战报叙事（2026-11-04）：代价与效果同一执行口，先出一行「〔代价〕X 支付：…」——
            // 否则玩家只看到结果（对手莫名获得护甲 / 自己的地莫名被摧毁），分不清是谁的动作。
            var costHandler = EffectHandlerRegistry.GetHandler(atom.Type);
            if (costHandler != null)
            {
                string desc = costHandler.GetDescription(atom, null); // 模板口径：目标名在下一行结果里
                // 受惠侧执行（原子域锁对手侧）：模板按施动方书写，会读成「支付者自己抽/自己得」——
                // 补执行方，玩家才知道这一笔落在谁头上（如「对手抽 1 张」类代价）。
                if (ectx.Controller != null && ctx.Payer != null && ectx.Controller != ctx.Payer)
                    desc += "（对手执行）";
                var paid = new CostPaidEvent
                {
                    Player = ctx.Payer,
                    Source = ctx.Source,
                    Description = desc,
                };
                if (GameCore.Instance != null) GameCore.Instance.PublishEvent(paid);
                else EventManager.Instance.Publish(paid);
            }

            await EffectHandlerRegistry.ExecuteEffectAsync(atom, ectx);
            return true;
        }
    }

    public static class BuiltinCostHandlers
    {
        public static void RegisterAll()
        {
            CostHandlerRegistry.Register(new ElementConsumeCostHandler());
            CostHandlerRegistry.Register(new PayloadCostHandler());
        }
    }
}

