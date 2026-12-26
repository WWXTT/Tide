using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using CardCore.Attribute;

namespace CardCore.Attribute.Handlers
{
    // ================================================================
    // 第二批规则原语 handler — 状态/控制/反制/战斗/特殊类（2026-09-03 原子表整体修正后存留）
    // 已删除：UntapAll/AddCounters/DoubleCounters/ModifyAllStats/AddKeyword/RemoveKeyword/
    //         SwapStats/StealControl/SwapController/SetController/CounterSpell/CounterTargetSpell/
    //         PreventDamage/FightTarget/TrampleDamage/CopyCard（表行随枚举一并移除）
    // Nullify → Purify（净化：去除目标全部关键词和指示物）
    // ================================================================

    /// <summary>本批 handler 共享的辅助方法</summary>
    internal static class HandlerHelpers
    {
        /// <summary>发布游戏事件——经 GameCore 统一路由（静态辅助类版，与 handler 基类 PublishEvent 同口径）</summary>
        internal static void PublishRouted<T>(T gameEvent) where T : IGameEvent
        {
            if (GameCore.Instance != null) GameCore.Instance.PublishEvent(gameEvent);
            else EventManager.Instance.Publish(gameEvent);
        }

        /// <summary>按层引擎计算当前攻击力（无层引擎时退化为基础值）</summary>
        internal static int CurrentPower(Entity e)
        {
            var le = GameCore.Instance?.LayerEngine;
            if (le != null) return le.CalculatePower(e);
            return e.GetPower();
        }

        // ApplyCounterStat（±1/±1 指示物直改 P/T）已删（2026-10-08 零调用死代码：
        // 属性层即时影响统一走 CounterRules.ApplyStatDelta，成长机制同日删除）。

        /// <summary>
        /// 变更控制者：跨玩家迁移战场容器 + 改写控制者 + 发布事件。
        /// 定案：控制权变更 = 场内迁移，不产生新占用——不经入场容量闸门
        /// （满场偷取仍生效，卡从旧控制者半场迁入新控制者名下；棋盘层按列表顺序派生呈现）。
        /// </summary>
        internal static void ChangeControl(EffectExecutionContext context, Card card, Player newController, bool permanent)
        {
            if (card == null || newController == null) return;
            var oldController = card.GetController();
            if (oldController == newController) return;

            if (context.ZoneManager != null && oldController != null)
                context.ZoneManager.GetZoneContainer(oldController)?.Remove(card, Zone.Battlefield);

            card.SetController(newController);
            card.SetZone(Zone.Battlefield);

            // 2026-09-13 定案（控制权第三档=改写持有者）：永久控制换手同时**改写 owner**——
            // 此后死亡去持有者的除外区（临时档不改写：到期归还；弹回/洗回 2026-12-26 已删，
            // 墓地 2026-12-25 已改除外区）。
            if (permanent)
                card._owner = newController;

            if (context.ZoneManager != null)
                context.ZoneManager.GetZoneContainer(newController)?.Add(card, Zone.Battlefield);

            // 时点接线定案：控制权变更事件改走统一路由（直发总线会让 TriggerEngine 收不到），
            // 并补发入场事件（Source=ControlChange）——OnSummon/OnOtherCreatureEnter 观察者可见。
            // 不恢复体力入场状态：卡已在场，保持体力状态与关键词现状。
            PublishRouted(new AttrControlChangeEvent
            {
                Target = card,
                OldController = oldController,
                NewController = newController,
                IsPermanent = permanent,
                Source = context.Source
            });
            PublishRouted(new ControlChangeEvent
            {
                ChangedEntity = card,
                OldController = oldController,
                NewController = newController
            });
            PublishRouted(new CardPutToBattlefieldEvent
            {
                Card = card,
                Controller = newController,
                    Tapped = false, // 墓碑载荷：生物横置已移除
                FromZone = Zone.Battlefield,
                Source = EnterSource.ControlChange
            });
        }
    }

    /// <summary>
    /// 占卜排列辅助（2026-09-11 排列实现；2026-10-08 占卜/刺探合并后仅 LookAtTopCards 一条活跃路径）。
    /// 隐藏域（7/8 牌库）的组合目标不解析（ResolveCompositionTargetsAsync 对
    /// SelectionMode=None 返回空、不弹选——牌库是隐藏信息），牌库侧别由原子有效域判定；
    /// 排列交互 = 逐张单选（从顶到底），AI/无头由 TargetSelectionService 自动取剩余首张
    /// = 维持原序（排列为无操作，训练/对拍确定性）。
    /// </summary>
    internal static class DeckArrangeHelper
    {
        /// <summary>
        /// 按原子有效域解析牌库归属：目标已解析为玩家则用之（Manual 域例外路径）；
        /// 域锁对方牌库(8)归对手，其余（7/双域/默认）归控制者——与送墓 SideLock 同口径
        /// （2026-10-08 占卜/刺探合并：双域 {7,8} 默认看自己，实例域锁 {8} 才看对手；
        /// 旧「含 8 即对手」对合并双域恒判对手，与送墓约定相反）。
        /// </summary>
        internal static Player ResolveDeckOwner(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (context.PrimaryTarget is Player targeted) return targeted;
            if (context.Controller == null) return null;

            // 2026-11-30 2.5a：实例域侧别走轴（kinds 读取退役）；实例无轴回落行级视图（2.5b 随字段迁）
            var axis = effect.Axis;
            int side = !EffectDomainResolver.IsEmpty(axis)
                ? EffectDomainResolver.AxisSide(axis)
                : (CardCore.TargetAxisRules.TryParseDomain(AtomicEffectTable.GetByType(effect.Type)?.Domain, out var rowAxis)
                    ? EffectDomainResolver.AxisSide(rowAxis) : 0);
            if (side == 1)
                return context.Controller.Opponent;
            return context.Controller;
        }

        /// <summary>读取牌库顶 N 张（不移除；数量兜底至少 1——表定案：模板无 {value} 固定 1）。
        ///（占卜加成 extra 外补参数已随 2026-11-02 占卜加成仪典删除退役。）</summary>
        internal static List<Card> PeekTop(AtomicEffectInstance effect, EffectExecutionContext context, Player owner)
        {
            if (context?.ZoneManager == null || owner == null) return new List<Card>();
            int count = context.GetValueAfterModifiers(effect.Value);
            if (count < 1) count = 1;
            return context.ZoneManager.GetTopCards(owner, count);
        }

        /// <summary>
        /// 排列交互：chooser 逐张选定新顶序（先选的在最顶；最后一张无需再问）。
        /// 返回与入参同量的新顺序；自动路径（AI/无头/超时）等价于维持原序。
        /// </summary>
        internal static async UniTask<List<Card>> ArrangeAsync(List<Card> top, Player chooser, bool enemyDeck)
        {
            if (top == null || top.Count <= 1) return top;

            var remaining = new List<Card>(top);
            var ordered = new List<Card>();
            string side = enemyDeck ? "对手" : "自己";

            while (remaining.Count > 1)
            {
                var labels = new List<string>(remaining.Count);
                foreach (var c in remaining)
                    labels.Add(c is IHasName n && !string.IsNullOrEmpty(n.CardName) ? n.CardName : c.ID);

                int idx = await TargetSelectionService.RequestOneIndexAsync(chooser, labels,
                    $"排列{side}牌库顶：选第 {ordered.Count + 1} 张（先选的在最顶）");
                if (idx < 0 || idx >= remaining.Count) idx = 0;

                ordered.Add(remaining[idx]);
                remaining.RemoveAt(idx);
            }
            ordered.Add(remaining[0]);
            return ordered;
        }
    }

    // ======================= 状态变更 =======================

    /// <summary>消耗体力（2026-12-25 定稿版：原「横置」改义——目标失去 {value} 点体力，缺省 1；
    /// 余额不够扣到 0 即力竭；不受行动许可闸——它是施加方的负面效果）。</summary>
    public class TapHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Tap;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = Math.Max(1, context.GetValueAfterModifiers(effect.Value));
            foreach (var target in context.Targets)
            {
                if (!(target is Card card) || card.GetMaxStamina() <= 0) continue;
                card._stamina = Math.Max(0, card._stamina - amount);
                PublishEvent(new StaminaSpentEvent { TappedEntity = card, Amount = amount, Remaining = card._stamina, Reason = "被消耗体力" });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"消耗{{target}} {Math.Max(1, effect.Value)} 点体力";
    }

    /// <summary>激励（2026-12-25 定稿版：原「重置/解除横置」改义——恢复目标 {value} 点体力，缺省 1，封顶上限）。</summary>
    public class UntapHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Untap;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int amount = Math.Max(1, context.GetValueAfterModifiers(effect.Value));
            foreach (var target in context.Targets)
            {
                if (target is Card card) card.RestoreStamina(amount, "激励");
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"恢复{{target}} {Math.Max(1, effect.Value)} 点体力";
    }

    // ======================= 资源转化 =======================

    // 采掘（Mine）2026-10-11 资源重做退役（表行 4fd4c954 同批删除）；光合作用
    // 元素合成（GainAnyElementHandler）2026-11-09 整链删除：原子行 6d711f7a 与教学条目
    // F660BB7F 同批退役（教学二改挂牺牲 84136d36 送墓产彩，零消费者）——枚举位/注册/AI 白名单
    // （SimpleAI）/验证器色表（CardPipelineVerifier.Regen）同批清理。

    // ======================= 控制相关 =======================

    /// <summary>获得控制权（永久）</summary>
    public class GainControlHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.GainControl;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            bool permanent = context.Duration == DurationType.Permanent;
            foreach (var target in context.Targets)
                if (target is Card card)
                    HandlerHelpers.ChangeControl(context, card, context.Controller, permanent);
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "获得目标的控制权";
    }

    // ======================= 净化 =======================

    /// <summary>
    /// 净化（原子表行名「驱散」；2026-09-09 语义重定义：变回生物原有状态）：
    /// 保留卡面本体关键词（Printed）与设置类（Setting——设置后即「原本属性效果」）；
    /// 清除战中附加关键词（Temp 等其余轨），
    /// 以及除系统指示物外的全部指示物（CounterRules.PurgeAll——含 Exception 生效自减层，属性层先反向回写；
    /// 系统指示物不受净化与驱散影响，用户 2026-12-13 定案，PurgeAll 自 2026-12-07 起豁免）。
    /// 神佑净化抗性已随 2026-10-13 神佑删除退役（PurgeProtectedKeywords 豁免名单同步删除）。
    /// 事件：CleanseEvent。
    /// </summary>
    public class PurifyHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Purify;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target == null) continue;

                KeywordRules.PurifyKeywords(target); // 关键词按轨别清（保留 Printed/Setting）
                CounterRules.PurgeAll(target);       // 指示物清除（含生效自减层，属性层先反向回写；系统指示物不清）

                // 净化总是播报（即使目标本就干净，也确认净化时点）
                PublishEvent(new CleanseEvent
                {
                    Target = target,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "净化目标：变回原有状态（清临时赋予与指示物，保留本体与设置）";
    }

    /// <summary>减益解除（2026-10-13，白2=净化−1；原子表行名「净化」）：移除目标全部**负面**指示物
    ///（ClearNegative 极性口径——正面/中性保留，与驱散全清分野）；体力不在此恢复。
    /// 中性变形指示物不受影响（临摹状态在）。系统指示物不清（用户 2026-12-13 定案：系统指示物不受净化与
    /// 驱散影响——负面极性的过载只由 CardEffectBudget.OnNewTurn 移除，此前会被本原子剥掉）。</summary>
    public class RemoveDebuffsHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.RemoveDebuffs;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                if (target == null) continue;
                target.RemoveAllDebuffs(); // EntityEffectExtensions → CounterRules.ClearNegative（仅 Card 生效）

                // 与净化同事件族（时点观测口）；总是播报（即使本就无减益，也确认时点）
                PublishEvent(new CleanseEvent
                {
                    Target = target,
                    Source = context.Source
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => "解除目标的减益：移除其全部负面指示物（正面指示物保留）";
    }

    // ======================= 战斗 / 伤害 =======================

    /// <summary>造成战斗伤害</summary>
    public class DealCombatDamageHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.DealCombatDamage;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            int dmg = context.GetValueAfterModifiers(effect.Value);
            foreach (var target in context.Targets)
            {
                target.TakeDamage(dmg, context.Source, isCombat: true);
                PublishEvent(new AtomicDamageEvent
                {
                    Source = context.Source, Target = target, Damage = dmg,
                    IsCombatDamage = true, DamageType = DamageType.Combat,
                    EffectTint = effect.AnchorTint()
                });
                PublishEvent(new CombatDamageEvent
                {
                    Attacker = context.Source, Defender = target, Damage = dmg
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"造成 {effect.Value} 点战斗伤害";
    }

    /// <summary>失去生命（不可防止，非伤害）。角色目标扣**生命上限**（2026-09-14 对齐流失扣上限定案，
    /// 代价原子化后本原子即「流失生命」的代价载体——代价栏 Payload 锁己方域，付费步执行+错边补偿黑）。</summary>
    public class LifeLossHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.LifeLoss;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            foreach (var target in context.Targets)
            {
                // 2026-09-13 数值随机：每目标独立掷（掷值在修饰链前）
                int amount = context.GetValueAfterModifiers(effect.GetRolledValue());
                // 生命流失（术语定案）：非伤害、不可防止——不走伤害管线（圣盾/护甲/坚韧不挡），
                // 无伤害来源。死因=LifeLoss（归零族），死亡来源=效果来源（归因到引发流失的效果卡）。
                // 卡归零走即时决策表（效果驱动路径先例：牺牲/吞噬/湮灭/剧毒）；角色扣上限（2026-09-11 定案：
                // 流失及所有扣命改扣 MaxHealth——治愈回复不了已扣的上限），归零=正常死亡交生命判定收尾。
                if (target is Card card)
                {
                    card._life -= amount;
                    // 生命锁（2026-10-29 阶段3b Floor 档）：单位流失落血同口钳——生命不低于 1
                    int cardLocked = ProtectionRules.ClampLife(card, card._life);
                    if (cardLocked != card._life)
                    {
                        card._life = cardLocked;
                        PublishEvent(new KeywordAppliedEvent
                        {
                            Target = card,
                            Keyword = "延时保护",
                            Detail = $"生命锁：{EffectText.Name(card)} 生命值锁定不低于 1",
                            Source = context.Source
                        });
                    }
                    if (card._life <= 0)
                    {
                        card._life = 0;
                        Attribute.DeathRules.TryKill(card, Attribute.DeathCause.LifeLoss,
                            context.Source, context.ZoneManager);
                    }
                }
                else if (target is Player player)
                {
                    // 血偿旧转嫁分支已删（2026-10-04 光环改造：血偿改为 DamageEvent 替代件
                    // 「己方回合角色受伤→对手角色承担」，见 RuleAuraSystem.BloodPactDamageRedirectReplacement；
                    // 代价流失恢复常规路径——流失自己=支付、扣自己上限）。
                    int oldLife = player.Life;
                    player.DecreaseMaxHealth(amount);
                    // 生命锁（2026-10-29 阶段3b Floor 档）：流失落血同口钳——生命不低于 1
                    //（ApplyDamage 角色分支同口；只钳生命，上限照扣）。
                    int locked = ProtectionRules.ClampLife(player, player.Life);
                    if (locked != player.Life)
                    {
                        player.Life = locked;
                        PublishEvent(new KeywordAppliedEvent
                        {
                            Target = player,
                            Keyword = "延时保护",
                            Detail = $"生命锁：{EffectText.Name(player)} 生命值锁定不低于 1",
                            Source = context.Source
                        });
                    }
                    PublishEvent(new LifeChangeEvent
                    {
                        Player = player,
                        OldLife = oldLife,
                        NewLife = player.Life,
                        Source = context.Source
                    });
                    // 流失**自己**生命上限=支付语义（2026-09-14 代价原子化：替代原 LifePayment 代价
                    // 的域事件发布口）——MatchStats 生命支付统计照常；流失敌方=攻击，不发。
                    if (ReferenceEquals(player, context.Controller))
                        PublishEvent(new LifePaymentCostEvent
                        {
                            Player = player,
                            Amount = amount,
                            Source = context.Source
                        });
                }

                PublishEvent(new AtomicDamageEvent
                {
                    Source = context.Source, Target = target, Damage = amount,
                    IsCombatDamage = false, DamageType = DamageType.LifeLoss,
                    EffectTint = effect.AnchorTint()
                });
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => $"失去 {effect.Value} 点生命";
    }

    // ======================= 特殊 =======================

    /// <summary>额外回合（2026-10-29 阶段3a 表行补齐 7da143c9——蓝9「额外回合」，此前长期能力侧
    /// 无表行不可配置）：TurnEngine.GrantExtraTurn 只对当前回合玩家挂起额外回合
    ///（2026-11-02 表行补「不可叠加」：至多挂起一个，同回合多次发动不累积；额外回合中
    /// 再次发动照常串行接续），非当前回合玩家静默忽略。
    /// ⚠ 2026-12-26 用户裁定：**高危、与现有框架有冲突，不删，仅注释**（现行表行 5756fa58「额外回合」）。</summary>
    public class TakeExtraTurnHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.TakeExtraTurn;

        public override bool CanExecute(AtomicEffectInstance effect, EffectExecutionContext context) => context != null;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var player = (context.PrimaryTarget as Player) ?? context.Controller;
            if (player == null) return;
            player.AddExtraTurn();
            PublishEvent(new ExtraTurnEvent { Player = player, Source = context.Source });
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "获得额外回合";
    }

    /// <summary>跳过回合（2026-10-29 阶段3a 三相位行入表；2026-10-31 阶段D EffectType 唯一化）：
    /// **相位档改从行类型派生**——SkipTurn（整回合档，沿用原名）/SkipTurnStandby/SkipTurnMain/
    /// SkipTurnEnd → TurnSkipMode，StringValue 相位分派退役（表 EffectType 列未翻新期间行仍
    /// =SkipTurn，按 str 回落过渡；旧卡带 str=End/Standby/Main 新链路忽略）。
    /// **整回合档 2026-11-30 用户定案改为「操控回合锁」**（TurnEngine.LockNextTurnFor）：对手
    /// 下回合完整走完每个阶段（重置/抽牌/地牌推进/各相位事件照常）但无法进行任何操作并自动
    /// 结束回合（木桩 AI 行为）——旧「整回合作废顺延」与 TakeExtraTurn「获得额外回合」执行
    /// 结果重复（都是让对方少一个/自己多一个回合），故废弃。Standby 只跳其下回合准备阶段自动化
    /// （抽牌/重置/地牌推进，与 ITurnStartInterceptor 同口）；Main 只跳主要阶段（准备后直进
    /// 结束，无出牌/攻击窗口）；End 只跳结束阶段（进入即折返下一回合，不发 TurnEndEvent）。</summary>
    /// <remarks>⚠ 2026-12-26 用户裁定（高危·与现有框架有冲突·仅注释）：本 handler 承载的
    /// 心智冻结（旧共享类型 SkipTurn + Whole/操控回合锁）、跳过准备阶段（Standby）、跳过主要阶段（Main）
    /// 均保留表行、handler 与运行时行为不改；跳过结束阶段（End）同样高危仅注释，其原子表行 0da83d4b
    /// 已按用户指令删除，handler/枚举代码暂留不删。</remarks>
    public class SkipTurnHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.SkipTurn;

        public override bool CanExecute(AtomicEffectInstance effect, EffectExecutionContext context) => context != null;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            var player = (context.PrimaryTarget as Player) ?? context.Controller?.Opponent;
            if (player == null) return;
            var engine = CardCore.GameCore.Instance?.TurnEngine;
            if (engine == null) return;
            if (ModeOf(effect) == TurnSkipMode.Whole)
                engine.LockNextTurnFor(player); // 整回合档=操控回合锁（2026-11-30 改版，见类注）
            else
                engine.SkipNextTurnFor(player, ModeOf(effect));
            PublishEvent(new SkipTurnEvent { Player = player, Source = context.Source });
        }

        /// <summary>相位档解析（阶段D：类型派生优先；旧共享型 SkipTurn 回落 str 相位档）。</summary>
        internal static TurnSkipMode ModeOf(AtomicEffectInstance effect)
        {
            switch (effect.Type)
            {
                case AtomicEffectType.SkipTurnEnd: return TurnSkipMode.End;
                case AtomicEffectType.SkipTurnStandby: return TurnSkipMode.Standby;
                case AtomicEffectType.SkipTurnMain: return TurnSkipMode.Main;
                default: return effect.Type == AtomicEffectType.SkipTurn ? LegacyModeOf(effect.StringValue) : TurnSkipMode.Whole;
            }
        }

        /// <summary>旧 str 相位档（仅未翻新行/旧实例数据走到）。</summary>
        private static TurnSkipMode LegacyModeOf(string str)
        {
            switch (str)
            {
                case "Standby": return TurnSkipMode.Standby;
                case "Main": return TurnSkipMode.Main;
                case "End": return TurnSkipMode.End;
                default: return TurnSkipMode.Whole;
            }
        }

        /// <summary>整回合档=操控回合锁（2026-11-30 改版）：描述回落表行短名（操控心智）；
        /// 相位档仍「跳过回合」。</summary>
        protected override string DescribeTemplate(AtomicEffectInstance effect)
            => ModeOf(effect) == TurnSkipMode.Whole
                ? GetConfig(effect.Type)?.DisplayName ?? "操控回合"
                : "跳过回合";
    }

    /// <summary>第二批 handler 工厂</summary>
    public static class SecondBatchHandlerFactory
    {
        public static IAtomicEffectHandler[] CreateAll()
        {
            return new IAtomicEffectHandler[]
            {
                // 状态（旧 AdditionalEnergyHandler 已随 2026-10-11 资源重做退役——
                // 新 PhotosynthesisHandler 注册在 EffectExecutionEngine 资源族批次，勿在此重复）
                new TapHandler(),
                new UntapHandler(),

                // 控制
                new GainControlHandler(),

                // 净化（原 Nullify）
                new PurifyHandler(),
                // 减益解除（2026-10-13，白2=净化−1）：只清负面指示物（正面/中性保留）
                new RemoveDebuffsHandler(),

                // 战斗 / 伤害
                new DealCombatDamageHandler(),
                new LifeLossHandler(),

                // 特殊
                // ⚠ 2026-12-26 用户裁定：额外回合 / 心智冻结 / 跳过主要阶段 / 跳过准备阶段 / 跳过结束阶段
                // 高危、与现有框架有冲突——仅注释；跳过结束阶段表行已删但以下 handler 注册与运行时行为暂留。
                new TakeExtraTurnHandler(),
                new SkipTurnHandler(),
                // 阶段D（2026-10-31）EffectType 唯一化：跳过三相位新型别名注册（同一 handler 分派）
                new SkipTurnHandler { OverrideEffectType = AtomicEffectType.SkipTurnEnd },
                new SkipTurnHandler { OverrideEffectType = AtomicEffectType.SkipTurnStandby },
                new SkipTurnHandler { OverrideEffectType = AtomicEffectType.SkipTurnMain },
            };
        }
    }
}
