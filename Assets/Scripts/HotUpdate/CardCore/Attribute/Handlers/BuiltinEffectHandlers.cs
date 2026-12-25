using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore.Attribute.Handlers
{
    // ================================================================
    // 红色效果 - 伤害与破坏
    // ================================================================

    /// <summary>造成伤害</summary>
    public class DealDamageHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DealDamage;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                // 2026-09-13 数值随机定案：每目标独立掷（掷值在修饰链前——先掷名义值再吃增伤/减伤；
                // 幅度 0 时恒名义值，行为与旧版一致）
                int dmg = context.GetValueAfterModifiers(effect.GetRolledValue());
                int lifeBefore = target.GetLife();
                target.TakeDamage(dmg, context.Source); // 关键词管线：圣盾/护甲/坚韧/吸血
                int actual = System.Math.Max(0, lifeBefore - target.GetLife());
                context.LastOutcome.RecordDamage(target, lifeBefore, actual);
                PublishEvent(new AtomicDamageEvent
                {
                    Source = context.Source,
                    Target = target,
                    Damage = dmg,
                    IsCombatDamage = false,
                    EffectTint = effect.AnchorTint(),
                    IsArea = context.Targets.Count > 1, // 范围伤害（2026-11-13 战场美术 L4-4）：同批多目标——表现层 AOE 走 Area 大件
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            return $"造成 {effect.Value} 点伤害";
        }
    }

    // 【墓碑】全体对象原子两度退役，合并留档（2026-12-13：原为两段重叠注释，后一段 summary 未闭合）：
    // ① 固有全域原子（SweepDamage/SweepHeal）2026-09-21 退役——Handler、注册与枚举位均已删
    //    （2026-10-05 墓碑清理）；全域改由组合期 domain+全取档表达（原「TargetKinds+全取档」表述随
    //    2026-11-30 kinds 退场作废）。
    // ② 2026-10-09 复归改道：全体对象不再走「全取档」（选取歧义），改独立原子 DealDamageAllEnemiesHandler
    //   （敌方全体伤害，红3基准：对敌方全体生物各造成 {value} 点伤害）——该 handler 又随 2026-11-05
    //    硬切 B2 删除（用户定案：删除全体原子——由单体效果选全域（count=0 全取）生成；枚举墓碑保留于
    //    AtomicEffects）。

    /// <summary>
    /// 宣告胜利（2026-09-15 终局原子，黑）：效果控制者的对手获得游戏胜利——
    /// 亡语「对手获得胜利」等终局效果载体。经 GameCore.EndGame→PublishGameOverOnce
    ///（Ended 状态守卫幂等——同批已有终局时本宣告搁浅）。无目标原子（域=空轴）。
    /// 含本原子的效果经 converter 闸一律强制（2026-09-16：纯强制批合成双 Pass 直接结算，宣判即终局）。
    /// ⚠ 方向未接线（2026-09-16 标记）：表内「效果控制者获得胜利」行与本行同 EffectType，
    /// AtomicEffectTable.GetByType 按 Type 查行互相遮蔽，且本 handler 硬编码 winner=对手——
    /// 「自己胜」方向运行时不可达。等真有卡使用时再拆枚举或加方向参数。
    /// **双杀=平局（2026-12-23 P4）**：被宣告获胜的对手此刻也已归零（亡语链上双方同倒——一方宣判后的
    /// 亡语把另一方也打到 0，或双方宣判后亡语各自「宣告对手获胜」先到先得）→ 改判平局（Draw），
    /// 不再按入队顺序让先结算的亡语定胜负。
    /// </summary>
    public class DeclareVictoryHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DeclareVictory;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var winner = context.Controller?.Opponent;
            if (winner == null) return;
            if (GameCore.Instance != null)
            {
                if (winner is Player p && p.Life <= 0)
                {
                    GameCore.Instance.EndGameAsDraw(GameOverReason.Draw); // 双杀（2026-12-23 P4）
                    return;
                }
                GameCore.Instance.EndGame(winner, GameOverReason.EffectVictory);
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "效果控制者的对手获得胜利";
    }

    // ================================================================
    // 蓝色效果 - 控制与知识
    // ================================================================

    /// <summary>抽牌</summary>
    public class DrawCardHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DrawCard;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int count = context.GetValueAfterModifiers(effect.Value);
            if (context.ZoneManager != null && context.Controller != null)
            {
                // 抽牌归属=执行控制器（资敌抽牌经 CostCompensationService.ExecutePayloadAtomAsync
                // 的受惠侧执行已把 Controller 翻转为对手——蓝套磨牌流「对手抽牌」代价即走此路，
                // handler 无需再看域；效果栏「有益锁对方」原子被内容契约剔除，恒为己方抽）。
                // 抽牌事件单源：ZoneManagerExtensions.DrawCard 内经 GameCore 统一路由发布一次
                // （2026-10-15 修复：handler 此前自发布一次=效果抽牌同卡双事件，OnDraw 触发/计数双跑）。
                for (int i = 0; i < count; i++)
                {
                    ZoneManagerExtensions.DrawCard(context.ZoneManager, context.Controller);
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            // 主语（2026-11-04 战报定案）：裸「抽 {value} 张牌」不说谁抽。此为无执行场景的模板口径
            //（代价行战报/卡面纯模板），按原子域推导：锁对方侧（SideLock=+1）=「对手抽」——
            // 对手抽牌类代价（受惠侧执行抽牌方是对手，执行期由 GetDescription 补实名）；其余
            //（无域/己方/双侧）=「己方抽」——效果栏抽牌恒己方是内容契约，双侧域行只在代价栏收窄到对方。
            bool enemy = EffectDomainResolver.AxisSide(effect.Axis) == 1; // 2.5a：kinds 读取改轴（空域=0 同旧判）
            return $"{(enemy ? "对手" : "己方")}抽 {effect.Value} 张牌";
        }

        public new string GetDescription(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            // 执行期主语=真实抽牌方（执行控制器——资敌抽牌代价经受惠侧执行已翻转）：中立实名与
            // 效果摘要行同口径，观侧替换（Player 1→【己方角色】）由 MatchLogRenderer 统一做。
            if (effect == null) return "";
            if (context != null && context.Controller != null)
                return $"{EffectText.Name(context.Controller)}抽 {effect.Value} 张牌";
            return base.GetDescription(effect, context);
        }
    }

    /// <summary>回响（2026-10-07 关键词→普通效果改版，蓝1；2026-10-22 改版：不再恒以自己为目标）：
    /// 选择双方战场的一张卡（表行域四单位类+NotRole——与临摹同口径），将其临时复制加入手牌——
    /// 完全复制（null 覆盖：属性/费用/效果不变），临时性=1 层临时指示物（TempCounter，2026-10-10
    /// 指示物化——回合末口=CounterRules.OnTurnEnd ②块：不在战场从游戏中移除；在战场不生效
    /// 也不倒数（2026-10-12 生效自减改稿——层保留，转正退役）），
    /// 复制带效果栏（连锁天然保留）。时点=结算期（旧宣言时点关键词形态退役——发动无效=无复制；
    /// 无候选/空过=不产生复制）。</summary>
    public class EchoCopyHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.EchoCopy;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            // 复制源=结算期所选目标卡（2026-10-22 改版：旧版取施放宿主卡/Source=恒以自己为目标，
            // 现由表行域解析弹选——生物带回响仍可选自身，法术则任选场上卡）
            var data = (context.Targets?.OfType<CardWrapper>().FirstOrDefault())?.GetData();
            TempCopyRules.CreateTemporaryCopy(data, null, null, null, context.Controller, context.ZoneManager);
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "将所选卡的临时复制加入手牌";
    }

    /// <summary>弹回手牌</summary>
    public class ReturnToHandHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ReturnToHand;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target is Card card)
                {
                    // 归属路由（2026-09-13 定案：弹回回**持有者**手牌）——临时偷取的单位被弹回原主手牌；
                    // 改写持有者后归新主。与弹回牌库/洗回同口径。
                    var owner = card.GetOwner() ?? card.GetController();
                    if (context.ZoneManager != null && owner != null)
                        context.ZoneManager.MoveCard(card, owner, Zone.Battlefield, Zone.Hand);

                    PublishEvent(new CardReturnToHandEvent
                    {
                        Card = card,
                        Source = context.Source
                    });
                }
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            return "将目标移回手牌";
        }
    }

    /// <summary>冻结（2026-11-02 回退指示物版·表行 973884b1 回指示物表，费用 1→2 蓝）：
    /// 横置 + 挂冻结指示物（层=持续回合，持有期间无法重置，持有者回合末 −1 归零解除）。</summary>
    public class FreezeHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Freeze;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                // 冻结（衰退类，2026-10-08 层即持续定案）：层=持续回合数——强制横置 + 持有期间无法重置
                //（BlocksUntap），持有者回合末 −1、归零解除（叠加=延长）。效果级持续档不参与
                //（旧 duration 死参数已随层即持续定案删除）。
                // 2026-10-31 晚定案：一次发动按 value 给层（层=持续回合数，≤0/未填=1）
                int layers = CounterRules.ResolveLayers(KeywordRules.FreezeCounter, context.GetValueAfterModifiers(effect.Value));
                // 冻地（2026-10-29 阶段3a 冻结扩展到元素池）：目标为元素池中的地牌卡——不挂指示物
                //（地牌不是 Entity），改写池内包装：强制横置 + 冻结层叠加（层=剩余回合，持有者回合末
                // −1、层>0 不重置、归零后下个回合开始恢复——ElementPool.OnTurnStart/OnTurnEnd 同口径）。
                if (target is Card poolCard && poolCard.GetZone() == Zone.ElementPool)
                {
                    var poolOwner = poolCard.GetOwner() ?? poolCard.GetController();
                    var pooled = context.ElementPool?.GetPool(poolOwner)?.PooledCards
                        .FirstOrDefault(pc => pc != null && pc.SourceCard == poolCard);
                    if (pooled != null)
                    {
                        pooled.IsTapped = true;
                        pooled.FreezeLayers += layers;
                        PublishEvent(new FreezeEvent
                        {
                            Target = poolCard,
                            Source = context.Source
                        });
                    }
                    continue;
                }
                target.Freeze(layers, context.Source);
                PublishEvent(new FreezeEvent
                {
                    Target = target,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            return "冻结目标";
        }
    }

    /// <summary>蛰伏（2026-11-18 蓝技能改版·表行 EnumName=蛰伏）：横置所选己方元素池地牌——
    /// 此横置**不产生元素**（非支付横置，走冻地同款直写池内包装口）；每张叠 1 层蛰伏，
    /// 持有者自己的下个准备阶段（ElementPool.OnTurnStart 解横置后）每层兑现 1 点临时灰元素（2026-12-23 D1 前为彩）。
    /// 已横置的地（本回合已付过费）跳过——再横置无意义也不重复计层。</summary>
    public class DormancyHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Dormancy;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            // 无 Domain 原子：作用域写死在这里——没预选时自己选「己方元素池未横置的地」。
            var targets = context.Targets;
            if (targets == null || targets.Count == 0)
            {
                var pooled = context.ElementPool?.GetPooledCards(context.Controller);
                targets = pooled != null
                    ? pooled.Where(pc => pc?.SourceCard != null && !pc.IsTapped)
                        .Select(pc => (Entity)pc.SourceCard).ToList()
                    : new List<Entity>();
            }
            foreach (var target in targets)
            {
                if (!(target is Card poolCard) || poolCard.GetZone() != Zone.ElementPool) continue;
                // 只蛰伏效果控制者自己的地（域=己方元素池:卡，防御性双保险）
                var owner = poolCard.GetOwner() ?? poolCard.GetController();
                if (owner == null || !ReferenceEquals(owner, context.Controller)) continue;
                var pooled = context.ElementPool?.GetPool(owner)?.PooledCards
                    .FirstOrDefault(pc => pc != null && pc.SourceCard == poolCard);
                if (pooled == null || pooled.IsTapped) continue;
                pooled.IsTapped = true;
                pooled.DormancyLayers += 1;
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "横置所选己方地牌（不产生元素），自己的下个准备阶段每张获得1点临时灰色元素（只能支付灰色费用）";
    }

    // ================================================================
    // 绿色效果 - 恢复（成长机制 2026-10-08 已删除，本区仅剩治疗）
    // ================================================================

    /// <summary>治疗</summary>
    public class HealHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Heal;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            // 取证（2026-11-05 SBA 救回排查）：治疗有没有跑、打到谁
            GameActions.Crumb($"[HEAL] targets={context.Targets?.Count ?? 0} " +
                              $"first={(context.Targets != null && context.Targets.Count > 0 ? ((context.Targets[0] as Card)?.ID ?? context.Targets[0].GetType().Name) : "无")}");
            foreach (var target in context.Targets)
            {
                // 2026-09-13 数值随机定案：每目标独立掷（掷值在修饰链前；幅度 0 恒名义值）
                int amount = context.GetValueAfterModifiers(effect.GetRolledValue());
                int lifeBefore = target.GetLife();
                target.Heal(amount, effect.AnchorTint()); // 回复吃效果色（2026-11-13 战场美术 L4-1）
                context.LastOutcome.RecordHeal(target, lifeBefore, amount);
                // HealEvent 已收口 Entity.Heal 单点发布（2026-11-13 A4：实际回血量口径，防同次回复双行）
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            return $"恢复 {effect.Value} 点生命";
        }
    }

    /// <summary>
    /// 修改攻击力（2026-10-08 来源分轨退役）：经 StatGrantRouter 直改 _power——永久、
    /// 跨区保留、净化不清（视同本体）。临时层（换区清）用 AddPowerUp/AddPowerDown。
    /// </summary>
    public class ModifyPowerHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.ModifyPower;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;
                int oldPower = card.GetPower();
                StatGrantRouter.ModifyPower(card, amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = target,
                    StatType = StatType.Power,
                    OldValue = oldPower,
                    NewValue = target.GetPower(),
                    Delta = amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
        {
            string sign = effect.Value >= 0 ? "+" : "";
            return $"攻击力 {sign}{effect.Value}";
        }
    }

    // ================================================================
    // 永久攻血四轴（2026-11-02 拆分定案）：原 AddPermanentPlusOne/MinusOneHandler（±X/±X 双属性
    // 直写，表行 9256b41a/e5da6dd9）退役，拆单轴四行各费 1——均走 CounterRules.ApplyStatDelta
    // 的单轴直写分支（不挂计数层），本局永久、跨区保留、净化不清（视同本体），与来源无关。
    // ================================================================

    /// <summary>永久攻击力增加（表行 c5340751）：攻击力永久 +{value} 直写；value 为负时反向按减轴写。</summary>
    public class AddPermanentPowerUpHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.AddPermanentPowerUp;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;
                int oldPower = card.GetPower();
                CounterRules.ApplyStatDelta(card,
                    amount >= 0 ? StatCounterKind.PowerUp : StatCounterKind.PowerDown,
                    amount >= 0 ? amount : -amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = card,
                    StatType = StatType.Power,
                    OldValue = oldPower,
                    NewValue = card.GetPower(),
                    Delta = amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => $"攻击力永久+{effect.Value}";
    }

    /// <summary>永久攻击力减少（表行 8ae22c02）：攻击力永久 −{value} 直写；value 为负时反向按增轴写。</summary>
    public class AddPermanentPowerDownHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.AddPermanentPowerDown;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;
                int oldPower = card.GetPower();
                CounterRules.ApplyStatDelta(card,
                    amount >= 0 ? StatCounterKind.PowerDown : StatCounterKind.PowerUp,
                    amount >= 0 ? amount : -amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = card,
                    StatType = StatType.Power,
                    OldValue = oldPower,
                    NewValue = card.GetPower(),
                    Delta = -amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => $"攻击力永久−{effect.Value}";
    }

    /// <summary>永久生命值增加（表行 0afd7173）：生命上限与当前各永久 +{value} 直写。</summary>
    public class AddPermanentLifeUpHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.AddPermanentLifeUp;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;
                int oldLife = card.GetLife();
                CounterRules.ApplyStatDelta(card,
                    amount >= 0 ? StatCounterKind.LifeUp : StatCounterKind.LifeDown,
                    amount >= 0 ? amount : -amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = card,
                    StatType = StatType.Life,
                    OldValue = oldLife,
                    NewValue = card.GetLife(),
                    Delta = amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => $"生命值永久+{effect.Value}";
    }

    /// <summary>永久生命值减少（表行 e97b8001）：上限永久 −{value}（削至 0 止）、有效生命归零
    /// 标死交 SBA——死亡来源=施加方（与生命值减少指示物同口径）。</summary>
    public class AddPermanentLifeDownHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.AddPermanentLifeDown;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || !card.IsAlive) continue;
                int oldLife = card.GetLife();
                CounterRules.ApplyStatDelta(card,
                    amount >= 0 ? StatCounterKind.LifeDown : StatCounterKind.LifeUp,
                    amount >= 0 ? amount : -amount, context.Source);
                PublishEvent(new StatModifyEvent
                {
                    Target = card,
                    StatType = StatType.Life,
                    OldValue = oldLife,
                    NewValue = card.GetLife(),
                    Delta = -amount,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => $"生命值永久−{effect.Value}";
    }

    // ================================================================
    // 灰色效果 - 通用与变化
    // ================================================================

    /// <summary>临摹（2026-10-13 重做：原「变形」改名，行价 0·后付补价）：
    /// 自身（效果源卡，须在场）以效果目标（场上生物/结界）为模板——连身份一起复制
    ///（卡名/ID/类别/攻血费/印刷关键词），以其文本效果取代自身文本效果（跳过其规则光环步），
    /// 附加 1 层变形指示物（中性 Resident）：换区/净化解除即**纯回滚**原形态（含横置态）；
    /// 变为结界形态自动非横置+初始化耐久；变为生物形态发动主动效果时按变形前后声明费差额以灰色元素补差（任意颜色可垫付）
    ///（结界形态禁主动，2026-12-03 用户确认）。</summary>
    public class MorphHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Morph;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var self = context.Source as Card;
            if (self == null) return; // 自身须是卡（在场守卫在 MorphSystem.ApplyLinmo）

            foreach (var t in context.Targets)
            {
                if (!(t is Card target) || ReferenceEquals(target, self)) continue;
                MorphSystem.ApplyLinmo(self, target, context.Source);
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "模拟目标：以其文本效果取代自身（跳过其范围光环），附加一层变形指示物，解除时还原；发动主动效果按变形前后费差以灰色元素补差（任意颜色可垫付）";
    }

    /// <summary>变形赋予（2026-10-13 新增，引用卡ID 形式·行价 0·同临摹后付）：
    /// 将效果目标（场上生物/结界）变成引用卡（StringValue=真实卡 ID，经
    /// SummonTokenHandler.ResolveTemplate 解析——与召唤衍生物共用引用卡ID 解析器）；
    /// 复制面与临摹完全一致（身份/属性/关键词/文本效果·跳规则光环+变形指示物+解除纯回滚+
    /// 结界形态非横置/耐久初始化+发动差额灰色元素补差）；数量恒 1。</summary>
    public class GrantMorphHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.GrantMorph;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var resolver = SummonTokenHandler.ResolveTemplate; // 引用卡ID 解析器（组合根注入；临摹不占此口）
            if (resolver == null) return;
            // P9b：模板 ID 先走卡实例绑定（卡组期），空槽无绑定回落原子 str；两者皆空=显性 Error
            string refId = SummonTokenHandler.ResolveBoundTemplateId(effect, context);
            if (string.IsNullOrEmpty(refId))
            {
                TideLog.Error($"[GrantMorphHandler] 变形槽未绑定——本局卡组未提供模板且效果无固定绑定，空转"
                              + "（装载期校验应已拦截，此处运行时兜底）");
                return;
            }
            var form = resolver(refId);
            if (form == null)
            {
                TideLog.Error($"[GrantMorphHandler] 引用卡 {refId} 解析失败——空转");
                return;
            }

            // 引用卡类型闸（构筑校验兜底）：生物或结界——其余形态不可作变形模板
            var supertype = form is IHasSupertype ht ? ht.Supertype : form.Supertype;
            if (supertype != Cardtype.Creature && supertype != Cardtype.Enchantment)
            {
                TideLog.Warn($"[GrantMorphHandler] 引用卡 {refId} 不是生物/结界，跳过");
                return;
            }

            foreach (var t in context.Targets)
            {
                if (!(t is Card target)) continue;
                MorphSystem.ApplyForm(target, form, context.Source);
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "将目标变成引用卡（复制其身份/属性/文本效果，跳过其范围光环），附加一层变形指示物，解除时还原；发动主动效果按变形前后费差以灰色元素补差（任意颜色可垫付）";
    }

    // ============ 战斗底盘（2026-09-10 攻击/守卫效果化） ============

    /// <summary>
    /// 攻击原子（速度0主动效果，2026-09-16）：底盘能力的计价/组合锚。
    /// 战斗流程由 CombatSystem 消费（宣言→响应窗口→结算），不走常规原子执行——
    /// 本 handler 仅满足注册完整性（VerifyHandlerCoverage 契约），直调为防御性空转。
    /// 附带「以可用状态参战至结算完成」由默认攻击能力的明文组合承载（Untap 自身，持续到攻击结算）。
    /// </summary>
    public class AttackHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Attack;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            TideLog.Warn("[Attack] 攻击原子不应经常规原子路径执行（战斗流程走 CombatSystem）");
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "攻击（速度0·结算期横置）";
    }

    /// <summary>
    /// 守卫原子（速度1响应拦截，2026-09-16）：底盘能力的计价/组合锚。
    /// 拦截流程由 CombatSystem 目标确认段消费（友方被指→横置自身→转移目标），
    /// 本 handler 仅满足注册完整性，直调为防御性空转。
    /// </summary>
    public class GuardHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Guard;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            TideLog.Warn("[Guard] 守卫原子不应经常规原子路径执行（拦截走 CombatSystem）");
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "守卫（速度1·响应拦截）";
    }
}
