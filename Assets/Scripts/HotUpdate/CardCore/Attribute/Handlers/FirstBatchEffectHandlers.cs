using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using CardCore.Attribute;

namespace CardCore.Attribute.Handlers
{
    // ================================================================
    // 第一批基础效果 — 补齐的 handler（与 BuiltinEffectHandlers 配套）
    // 复用 EntityEffectExtensions / ZoneManagerExtensions 原语
    // ================================================================

    // ---------------- 伤害类 ----------------

    // 穿透伤害 handler（PierceDamageHandler）已删（2026-10-31 定案）：穿透档整体退役——
    // 一切伤害照走防护层，「绕过伤害」的需求由 LifeDown 生命上限降低（非伤害路径）承担。

    /// <summary>吸取生命（对目标造成伤害，控制者回复等量生命）</summary>
    public class DrainLifeHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DrainLife;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int drained = 0;
            foreach (var target in context.Targets)
            {
                // 2026-09-13 数值随机：每目标独立掷（吸取量按各目标实扣累计）
                int dmg = context.GetValueAfterModifiers(effect.GetRolledValue());
                int lifeBefore = target.GetLife();
                target.TakeDamage(dmg, context.Source); // 关键词管线
                int actual = System.Math.Max(0, lifeBefore - target.GetLife());
                drained += actual;
                context.LastOutcome.RecordDamage(target, lifeBefore, actual);
                PublishEvent(new AtomicDamageEvent
                {
                    Source = context.Source,
                    Target = target,
                    Damage = dmg,
                    IsCombatDamage = false,
                    DamageType = DamageType.LifeLoss,
                    EffectTint = effect.AnchorTint()
                });
            }

            if (context.Controller != null && drained > 0)
            {
                // HealEvent 已收口 Entity.Heal 单点发布（2026-11-13 A4：实际回血量口径）
                context.Controller.Heal(drained);
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"吸取 {effect.Value} 点生命";
    }

    // PoisonHandler（剧毒指示物原子）已删（2026-10-08 剧毒转关键词 GrantVenom·落定追加式消灭）——
    // 表行 20c06d52 改挂 GrantVenom，回合末死亡裁决随 CounterRules.PoisonCounter 一并退役。

    // ---------------- 卡牌移动 / 牌库操作 ----------------

    /// <summary>
    /// 弃牌：被弃方从手牌中自选弃掉 {value} 张牌（2026-10-24 自选落地：人类被弃方经
    /// TargetSelectionService 弹窗自选——代价栏 Payload 强制执行同样自选，强制只免「是否支付」
    /// 不免「弃哪张」；AI/无头维持启发式代选：价值升序弃最差；手牌数 ≤ 弃数无选择余地直接全弃）。
    /// 被弃方判定（2026-09-14 代价原子化）：目标中的 Player > 目标手牌卡的控制者 > 控制者的对手——
    /// 双域 {5,6} 效果栏用法=指向谁弃谁（原「恒对手」口径废除，与域模型对齐）；
    /// 代价栏 Payload 锁己方 {5}（解析出己方手牌卡）→ 弃自己 = 资源支付语义。
    /// 交互目标解析层已由被弃方本人（=效果控制者）钉选的手牌**真子集**视为已自选沿用，防双弹；
    /// 全量候选（代价付费步/域填充）不视为钉选，照常弹窗。
    /// 2026-11-30 S3b 回归修复：正在被释放的卡（context.CastCard，S3b 后施放中仍留手）**不是合法
    /// 弃牌目标**——代价/效果两侧一致（声明期 ② 门槛同口径已剔本卡）；「寒冬是唯一手牌」由此在
    /// 声明期即整卡不可用（CheckDiscardCostSelfExclusion「另有一张」闸），付费步候选为空 → 白打。
    /// </summary>
    public class DiscardCardHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DiscardCard;

        /// <summary>同步兼容口（现无调用方——注册表 ExecuteEffect 未被使用）：无 UI，自动策略。</summary>
        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var (victim, hand, count) = Resolve(effect, context);
            if (victim == null) return;
            DiscardCards(context, victim, AutoPicks(hand, count));
        }

        public override async UniTask ExecuteAsync(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var (victim, hand, count) = Resolve(effect, context);
            if (victim == null) return;

            // 交互目标解析层已钉选的手牌卡（效果栏 {5} 自弃——声明/结算弹选即被弃方本人自选）
            var pinnedCards = context.Targets.OfType<Card>().Where(c => hand.Contains(c)).ToList();

            List<Card> picks;
            if (hand.Count <= count)
            {
                picks = hand; // 无选择余地：全弃（同 ShouldAutoTake「操作越省越好」口径）
            }
            else if (victim == context.Controller && pinnedCards.Count >= count && pinnedCards.Count < hand.Count)
            {
                picks = pinnedCards.Take(count).ToList(); // 真子集=本人钉选：沿用防双弹；全量=域填充照常问
            }
            else if (victim.IsAI || TargetSelectionService.Current == null)
            {
                picks = AutoPicks(hand, count); // AI/无头：启发式代选——价值升序弃最差
            }
            else
            {
                var chosen = await TargetSelectionService.RequestAsync(new TargetSelectionRequest
                {
                    Candidates = hand.Cast<Entity>().ToList(),
                    MinCount = count,
                    MaxCount = count,
                    Chooser = victim,
                    Title = $"从手牌中自选弃掉 {count} 张牌",
                    AllowCancel = false,
                    PromptSource = (Entity)context.CastCard ?? context.Source,
                });
                picks = chosen.OfType<Card>().ToList();
                if (picks.Count == 0) picks = AutoPicks(hand, count); // 超时兜底双保险（Service 已代选）
            }

            DiscardCards(context, victim, picks);
        }

        private (Player victim, List<Card> hand, int count) Resolve(
            AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int count = context.GetValueAfterModifiers(effect.Value);
            if (context.ZoneManager == null || context.Controller == null || count <= 0)
                return (null, null, count);

            var victim = context.Targets.OfType<Player>().FirstOrDefault()
                ?? context.Targets.OfType<Card>().Select(c => c.GetController()).FirstOrDefault(c => c != null)
                ?? context.Controller.Opponent;
            if (victim == null) return (null, null, count);

            // 2026-11-30 S3b 回归修复：施放中的宿主卡不作弃牌目标（见类头注释）。
            var hand = context.ZoneManager.GetCards(victim, Zone.Hand)
                .Where(c => !ReferenceEquals(c, context.CastCard)).ToList();
            return (victim, hand, count);
        }

        /// <summary>启发式代选（代弃方视角）：价值升序弃最差——费用低→攻击低 优先。</summary>
        private static List<Card> AutoPicks(List<Card> hand, int count)
            => hand.OrderBy(c => c.GetCost()).ThenBy(c => c.GetPower()).Take(count).ToList();

        private void DiscardCards(EffectExecutionContext context, Player victim, List<Card> picks)
        {
            foreach (var card in picks)
            {
                context.ZoneManager.GetZoneContainer(victim).Move(card, Zone.Hand, Zone.Graveyard);
                PublishEvent(new CardDiscardEvent { Player = victim, Card = card, Source = context.Source });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"对手从手牌中自选弃掉 {effect.Value} 张牌";
    }

    /// <summary>除外（将目标移入流放区）</summary>
    public class ExileHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Exile;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target is Card card)
                {
                    var fromZone = card.GetZone();
                    var controller = card.GetController();
                    if (context.ZoneManager != null && controller != null)
                        context.ZoneManager.GetZoneContainer(controller).Move(card, fromZone, Zone.Exile);
                    PublishEvent(new CardExileEvent { Card = card, Source = context.Source, FromZone = fromZone });
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将目标除外";
    }

    /// <summary>洗入牌库（将目标随机洗回拥有者牌库）</summary>
    public class ShuffleIntoDeckHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ShuffleIntoDeck;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target is Card card)
                {
                    var owner = card.GetOwner() ?? card.GetController();
                    var fromZone = card.GetZone();
                    if (context.ZoneManager != null && owner != null)
                    {
                        context.ZoneManager.GetZoneContainer(owner).Move(card, fromZone, Zone.Deck);
                        context.ZoneManager.ShuffleDeck(owner);
                    }
                    PublishEvent(new CardShuffleIntoDeckEvent { Card = card, Source = context.Source });
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将目标洗入牌库";
    }

    /// <summary>
    /// 检索牌库（定案改语义）：宣言一个卡名（StringValue 构筑期预置），从牌库检索对应的卡入手。
    /// 命中 = 卡名或卡 ID 匹配宣言文本；未命中 = 空手而归（宣言分支可挂 DeclareHit/Miss——
    /// 命中写 LastOutcome.DeclareHit 供紧邻分支判定）。
    /// </summary>
    public class SearchDeckHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SearchDeck;

        /// <summary>结算期宣言反问（2026-10-31 阶段C）：弹卡名输入窗替换构筑期预置（裸卡名/卡 ID
        /// 匹配——编码契约与强夺的 Name: 前缀不同，nameEncoded:false）；取消/超时=本次效果不结算
        ///（已付费用不退）。AI/无头=预置即结果（无预置空转=旧「未预置宣言名不检索」行为）。</summary>
        public override async UniTask ExecuteAsync(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (!await ProphecyHandlerUtil.AskCardNameAsync(effect, context,
                    "检索：宣言一个卡名（从己方牌库检索该卡入手）", nameEncoded: false))
                return;
            Execute(effect, context);
        }

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (context.ZoneManager == null || context.Controller == null) return;

            string declared = effect.StringValue;
            if (string.IsNullOrEmpty(declared)) return; // 未预置宣言名：不检索

            var deck = context.ZoneManager.GetCards(context.Controller, Zone.Deck).ToList();
            // 牌库顶锁（S3b 收口 2026-11-05）：施放中的卡不可被检索拿走
            var found = deck.FirstOrDefault(c => !ZoneManagerExtensions.IsDeckLocked(c) && MatchesDeclaration(c, declared));
            if (found == null)
            {
                context.LastOutcome.DeclareHit = false;
                context.LastOutcome.Declaration = declared;
                return;
            }

            context.ZoneManager.MoveCard(found, context.Controller, Zone.Deck, Zone.Hand);
            PublishEvent(new RevealCardsEvent
            {
                Player = context.Controller,
                Cards = new List<Card> { found },
                Source = context.Source
            });
            context.LastOutcome.DeclareHit = true;
            context.LastOutcome.Declaration = declared;
        }

        /// <summary>宣言匹配：卡名（CardData.CardName）或卡 ID 等值（构筑期预置的宣言文本）。</summary>
        private static bool MatchesDeclaration(Card card, string declared)
        {
            if (card.ID == declared) return true;
            if (card is CardWrapper wrapper && wrapper.GetData()?.CardName == declared) return true;
            return false;
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"宣言「{effect.StringValue}」并从牌库检索对应的卡";
    }

    /// <summary>弹回牌库顶</summary>
    public class BounceToTopHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.BounceToTop;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target is Card card)
                {
                    var owner = card.GetOwner() ?? card.GetController();
                    var fromZone = card.GetZone();
                    if (context.ZoneManager != null && owner != null)
                        context.ZoneManager.GetZoneContainer(owner).Move(card, fromZone, Zone.Deck, DeckPosition.Top);
                    PublishEvent(new CardReturnToHandEvent { Card = card, Source = context.Source });
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将目标放回牌库顶";
    }

    /// <summary>弹回牌库底</summary>
    public class BounceToBottomHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.BounceToBottom;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target is Card card)
                {
                    var owner = card.GetOwner() ?? card.GetController();
                    var fromZone = card.GetZone();
                    if (context.ZoneManager != null && owner != null)
                        context.ZoneManager.GetZoneContainer(owner).Move(card, fromZone, Zone.Deck, DeckPosition.Bottom);
                    PublishEvent(new CardReturnToHandEvent { Card = card, Source = context.Source });
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将目标放回牌库底";
    }

    /// <summary>苏生（原名"墓地返回"，2026-09-03 改名）：将目标从坟墓场放回战场</summary>
    public class ReturnFromGraveyardHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ReturnFromGraveyard;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (context.ZoneManager == null || context.Controller == null) return;

            int count = context.Targets != null && context.Targets.Count > 0
                ? context.Targets.Count
                : (effect.Value > 0 ? context.GetValueAfterModifiers(effect.Value) : 1); // 2026-11-14：张数=目标数（模板无 {value}）
            // 正式召唤闸已拆（2026-10-10：游戏王额外区适配遗物——额外区全面移除后死因不再区分）：
            // 墓地生物一律可回场（打出/弃置/送墓/衍生物同规）；类型闸=生物（表行「{target}生物从墓地
            // 返回到己方战场」——墓地混有法术/结界，不可裸取前 N 张）。
            var revivable = context.Targets != null && context.Targets.Count > 0
                ? context.Targets.OfType<Card>().Where(c => (c as IHasSupertype)?.Supertype == Cardtype.Creature).ToList()
                : context.ZoneManager.GetCards(context.Controller, Zone.Graveyard)
                    .Where(c => c is IHasSupertype ht && ht.Supertype == Cardtype.Creature).ToList();
            for (int i = 0; i < count && i < revivable.Count; i++)
            {
                var card = revivable[i];
                // 经入场容量闸门：满则失败——卡留在墓地（来源即墓地，无移动），发失败事件
                if (!context.ZoneManager.TryMoveToBattlefield(card, context.Controller, Zone.Graveyard))
                    continue;
                card.SetController(context.Controller);
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "从墓地返回到战场";
    }

    /// <summary>墓地回收到手牌（将控制者墓地前 N 张放回手牌；费用锚点：回收 1 张 = 1 费）。
    /// 目标分支归属路由（2026-11-02 洗回改版对齐）：所选卡回**拥有者**手牌——跨双方墓地
    /// 选取（kinds [9,10]/表默认双域）下对方卡回对方手牌，与弹回/弹回牌库/洗回/除外回收同口径。</summary>
    public class RecoverToHandHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.RecoverToHand;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (context.ZoneManager == null || context.Controller == null) return;

            // 2026-11-14 修复（回收类表病）：**张数=目标数**——「取几张」由 count/目标选择表达，
            // 不再读 value（回收行模板无 {value}；value 只作旧数据/无目标兜底的回退张数）。
            // 2026-12-23 D3：手牌无入手闸——回收一律入手，超上限只在自己回合末由玩家选弃
            //（2026-11-18「放不下的留在墓地/改投除外区」口径随入手闸退役）。
            var controller = context.Controller;
            var targeted = context.Targets?.OfType<Card>().ToList();
            int fallback = effect.Value > 0 ? context.GetValueAfterModifiers(effect.Value) : 1;
            var graveyard = context.ZoneManager.GetCards(controller, Zone.Graveyard).ToList();
            // value=99 = 「全部」：**已废弃（2026-11-30 归根改 count=0 全域/selection=Whole 正规表达，
            // 替代口径=目标选择层全取，不再经 value 魔数）**。路径保留兜底手写数据（99 仍取整墓、
            // 忽略目标列表——旧行为不变），现行表数据已无 99 用例。
            List<Card> toRecover = effect.Value >= 99
                ? graveyard
                : (targeted != null && targeted.Count > 0
                    ? targeted.ToList()
                    : graveyard.Take(fallback).ToList());

            foreach (var card in toRecover)
            {
                var owner = card.GetOwner() ?? card.GetController() ?? context.Controller;
                context.ZoneManager.MoveCard(card, owner, Zone.Graveyard, Zone.Hand);
                PublishEvent(new CardReturnToHandEvent { Card = card, Source = context.Source });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "从墓地回收到手牌";
    }

    /// <summary>除外回收（2026-10-29 阶段3a；表行 0afb06ce）：将所选目标卡从除外区洗回
    /// 其持有者牌库（2026-11-10 改版：回手牌→回牌库，用户表侧 DisplayName 改定；落位与
    /// 「洗回」同口径=随机+洗牌。域=己方除外区；目标不在除外区则跳过该目标——防域外交错引用）。</summary>
    public class RecoverFromExileHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.RecoverFromExile;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || card.GetZone() != Zone.Exile) continue;
                var owner = card.GetOwner() ?? card.GetController();
                if (context.ZoneManager == null || owner == null) continue;
                context.ZoneManager.GetZoneContainer(owner).Move(card, Zone.Exile, Zone.Deck);
                context.ZoneManager.ShuffleDeck(owner);
                PublishEvent(new CardShuffleIntoDeckEvent { Card = card, Source = context.Source });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将目标卡从除外区洗回牌库";
    }

    /// <summary>
    /// 占卜（2026-09-11 排列实现；2026-10-08 并入刺探为单行）：查看牌库顶 {value} 张并任意排列——
    /// 域锁对方(8)看对手牌库，其余（7/双域默认）看自己（排列者恒为发动方）。
    ///（占卜加成 ScryBonusAura 外补链已随 2026-11-02 占卜加成仪典删除退役。）
    /// 主路径 ExecuteAsync：排列交互逐张单选（先选的在最顶），整段写回新顶序；
    /// AI/无头/超时自动取剩余首张 = 维持原序（训练确定性）。
    /// 同步 Execute 仅查看播报（旧同步/触发路径兼容，不弹排列）。
    /// 2026-11-03 展示定案：隐藏区的卡被查看即自动展示——查看的牌库顶 {value} 张挂 Exposed
    ///（RevealRules.Reveal 单源，二值不叠层，换区清；双方可查看），ScryEvent 保持原样照发。
    /// </summary>
    public class LookAtTopCardsHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.LookAtTopCards;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var owner = DeckArrangeHelper.ResolveDeckOwner(effect, context);
            var top = DeckArrangeHelper.PeekTop(effect, context, owner);
            if (top.Count == 0) return;
            foreach (var c in top) RevealRules.Reveal(c, context.Source);
            PublishEvent(new ScryEvent { Player = owner, Cards = top, Source = context.Source });
        }

        public override async UniTask ExecuteAsync(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var owner = DeckArrangeHelper.ResolveDeckOwner(effect, context);
            var top = DeckArrangeHelper.PeekTop(effect, context, owner);
            if (top.Count == 0) return;
            foreach (var c in top) RevealRules.Reveal(c, context.Source);

            var final = top;
            if (top.Count > 1)
            {
                var ordered = await DeckArrangeHelper.ArrangeAsync(top, context.Controller,
                    enemyDeck: owner != context.Controller);
                if (ordered != null && ordered.Count == top.Count)
                {
                    context.ZoneManager.GetZoneContainer(owner).ReorderTop(Zone.Deck, ordered);
                    final = ordered;
                }
            }
            PublishEvent(new ScryEvent { Player = owner, Cards = final, Source = context.Source });
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"占卜：查看牌库顶 {effect.Value} 张并任意排列（域锁对方则看对手）";
    }

    // 展示手牌原子已删除（2026-09-03 原子表整体修正）——手牌可见性口径：对手手牌内容
    // 只经强夺（DeclareHand 夺取，2026-10-30）/筛选展示（RevealByDimension）间接可见。

    // ---------------- 状态变更 ----------------

    /// <summary>
    /// 修改生命值（2026-10-08 来源分轨退役）：经 StatGrantRouter 设置轨直写——Card 走
    /// ApplyStatDelta 字段直写（减=削上限、有效生命归零标死交 SBA）、Player 走
    /// IncreaseMaxHealth/扣血+LifeChangeEvent。永久、跨区保留、净化不清；
    /// 临时层（换区清）用 AddLifeUp/AddLifeDown。
    /// </summary>
    public class ModifyLifeHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ModifyLife;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (target == null || !target.IsAlive) continue;
                int oldLife = target.GetLife();
                StatGrantRouter.ModifyLife(target, amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = target,
                    StatType = StatType.Life,
                    OldValue = oldLife,
                    NewValue = target.GetLife(),
                    Delta = amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            string sign = effect.Value >= 0 ? "+" : "";
            return $"生命值 {sign}{effect.Value}";
        }
    }

    /// <summary>设置攻击力</summary>
    // ==================== 设置系（2026-09-09 三轨制重建复活；2026-10-08 来源分轨退役改口径） ====================
    // Set 族是**显式设置原子**：天然=设置类（不参与来源路由，任何来源都直改）；
    // 与 Modify 族（StatGrantRouter 设置轨直写）同语义——跨区保留、净化不清（视同本体）。
    // 临时层（换区清）一律由指示物原子族（AddPlusOne/AddLifeUp 等）显式表达，与来源无关。
    public class SetPowerHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SetPower;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int value = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                int oldPower = target.GetPower();
                target.SetPower(value);
                PublishEvent(new StatSetEvent
                {
                    Target = target,
                    StatType = StatType.Power,
                    OldValue = oldPower,
                    NewValue = value,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"将攻击力设为 {effect.Value}";
    }

    /// <summary>设置生命值</summary>
    public class SetLifeHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SetLife;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int value = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                int oldLife = target.GetLife();
                if (target is Card card)
                {
                    card.SetLife(value);
                    if (value > card._maxLife) card._maxLife = value;
                    // 归零标死交 SBA——死亡来源=设置施加方（对齐 LifeDown 减益致死归因口径）
                    if (card._life <= 0)
                    {
                        card._pendingDeathSource = context.Source;
                        card.IsAlive = false;
                    }
                }
                else if (target is Player player)
                {
                    player.Life = value; // 角色=生物单位世界观：设置生命直接改当前生命
                }
                PublishEvent(new StatSetEvent
                {
                    Target = target,
                    StatType = StatType.Life,
                    OldValue = oldLife,
                    NewValue = target.GetLife(),
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"将生命值设为 {effect.Value}";
    }

    /// <summary>
    /// 攻守互换（2026-11-09 新增，蓝2 表行 b5998037）：将{target}（双方战场生物）的攻击力与
    /// 生命值上限两值互换——走系统的设置属性路径（Set 族：直写本体、跨区保留、净化不清）。
    /// 读数走系统读数（GetPower/GetMaxLife 含连接光环——交换当前值后光环照常叠加）；
    /// 当前生命保持不动、超出新上限钳至新上限（LifeDown 同款钳口——只压不抬），
    /// 有效生命（含光环）归零标死交 SBA、死亡来源=施加方（对齐 LifeDown/永久血减归因口径）。
    /// </summary>
    public class SwapPowerLifeHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SwapPowerLife;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;

                int oldPower = card.GetPower();
                int oldMax = card.GetMaxLife();
                int oldLife = card.GetLife();

                card.SetPower(oldMax);      // 新攻=旧上限（系统设置属性路径）
                card._maxLife = oldPower;   // 新上限=旧攻（上限直写=系统惯例，SetLifeHandler 同款）
                if (card._life > card._maxLife) card._life = card._maxLife;
                if (card._life + GameBoard.LinkAuraSystem.GetLifeBonus(card) <= 0)
                {
                    // 归零标死交 SBA——死亡来源=施加方（AddPermanentLifeDown 同口径）
                    card._pendingDeathSource = context.Source;
                    card.IsAlive = false;
                }

                PublishEvent(new StatSetEvent
                {
                    Target = card,
                    StatType = StatType.Power,
                    OldValue = oldPower,
                    NewValue = card.GetPower(),
                    Source = context.Source
                });
                PublishEvent(new StatSetEvent
                {
                    Target = card,
                    StatType = StatType.Life,
                    OldValue = oldLife,
                    NewValue = card.GetLife(),
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "将攻击力与生命值上限互换";
    }

    /// <summary>
    /// 设置费用（新增原子）：直接改卡的基本费用（_baseCost），持续到游戏结束——
    /// 与设置攻击力/生命值同族（直改基本属性、跨区保留），区别于费用指示物（仅手牌、离手消失）。
    /// 目标=手牌卡。
    /// </summary>
    public class SetCostHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SetCost;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int value = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card)) continue;
                int oldCost = target.GetCost();
                target.SetCost(value);
                PublishEvent(new CostModifyEvent
                {
                    Target = target,
                    OldCost = oldCost,
                    NewCost = target.GetCost(),
                    Delta = value - oldCost,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"将费用设为 {effect.Value}";
    }

    /// <summary>
    /// 修改费用（2026-10-08 来源分轨退役）：经 StatGrantRouter 直改 _baseCost（跨区保留，
    /// 与「设置费用」同口径）；仅手牌生效的临时轨用四色费用指示物族（CostUp*/CostDown*）。
    /// 目标门禁=手牌（表过滤承担）。
    /// </summary>
    public class ModifyCostHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ModifyCost;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || card.GetZone() != Zone.Hand) continue; // 费用目标门禁=手牌
                int oldCost = target.GetCost();
                StatGrantRouter.ModifyCost(card, amount, context.Source);
                PublishEvent(new CostModifyEvent
                {
                    Target = target,
                    OldCost = oldCost,
                    NewCost = target.GetCost(),
                    Delta = amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            string sign = effect.Value >= 0 ? "+" : "";
            return $"费用 {sign}{effect.Value}";
        }
    }
}
