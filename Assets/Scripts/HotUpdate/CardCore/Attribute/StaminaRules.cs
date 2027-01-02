using System;
using System.Collections.Generic;
using GameBoard;

namespace CardCore.Attribute
{
    /// <summary>体力是跨回合的行动余额。轻击、移动、援护和自动各 1，远程与主动按距离。</summary>
    public static class StaminaRules
    {
        /// <summary>普攻体力单价</summary>
        public const int AttackCost = 1;
        /// <summary>守卫体力单价</summary>
        public const int GuardCost = 1;
        /// <summary>移动体力单价</summary>
        public const int MoveCost = 1;


        // ---- 余额 / 上限 ----

        /// <summary>当前体力余额（非生物恒 0）。</summary>
        public static int GetStamina(this Card card) => card?._stamina ?? 0;

        /// <summary>体力上限（=卡面印刷值；非生物 0）。</summary>
        public static int GetMaxStamina(this Card card) => card?._maxStamina ?? 0;

        /// <summary>力竭：有体力上限且余额 ≤ 0（不死亡不离场，仅不能耗体行动）。</summary>
        public static bool IsExhausted(this Card card)
            => card != null && card._maxStamina > 0 && card._stamina <= 0;

        /// <summary>状态许可独立于体力余额，耗体行动还需通过 CanSpendStamina。</summary>
        public static bool CanAct(this Entity entity)
        {
            if (!(entity is Card card) || !card.IsAlive) return false;
            if (card.IsFrozen()) return false;
            if (card.GetEffectiveCounterCount(KeywordRules.SleepCounter) > 0) return false;
            if (SuppressRules.IsAutoSuppressed(card)) return false;
            return true;
        }

        /// <summary>能否消耗 amount 点体力（行动许可 ∧ 余额充足）。</summary>
        public static bool CanSpendStamina(this Entity entity, int amount)
            => entity is Card card && amount >= 0 && card.CanAct() && card._stamina >= amount;

        /// <summary>消耗体力：不足或无行动许可 → false（不部分扣）；归零即力竭（不死亡）。
        /// 发布 <see cref="StaminaSpentEvent"/>（触发时点 OnTap 的锚事件）。</summary>
        public static bool SpendStamina(this Card card, int amount, string reason)
        {
            if (card == null || amount < 0) return false;
            if (!card.CanAct() || card._stamina < amount) return false;
            return Debit(card, amount, reason);
        }

        // 攻击命中前已核验反击资格，致死伤害不能撤销本次支付。
        internal static bool SpendCounterStamina(this Card card)
            => card._stamina > 0 && Debit(card, 1, "反击");

        private static bool Debit(Card card, int amount, string reason)
        {
            card._stamina -= amount;
            if (card._stamina == 0 && card.Stance != DefenseStyle.None) Effects.ChargeSystem.ClearStance(card);
            if (amount > 0 || card._maxStamina > 0)
            {
                var e = new StaminaSpentEvent
                {
                    TappedEntity = card,
                    Amount = amount,
                    Remaining = card._stamina,
                    Reason = reason,
                };
                if (GameCore.Instance != null) GameCore.Instance.PublishEvent(e);
                else EventManager.Instance.Publish(e);
            }
            return true;
        }

        /// <summary>恢复体力（封顶上限）。发布 <see cref="StaminaRestoredEvent"/>（触发时点 OnUntap 的锚事件）；
        /// isTurnStartReset=true 时不出逐单位战报行（由 StandbyResetEvent 汇总）。</summary>
        public static int RestoreStamina(this Card card, int amount, string reason = null, bool isTurnStartReset = false)
        {
            if (card == null || card._maxStamina <= 0 || amount <= 0) return 0;
            int before = card._stamina;
            card._stamina = Math.Min(card._maxStamina, card._stamina + amount);
            int gained = card._stamina - before;
            if (gained > 0)
            {
                var e = new StaminaRestoredEvent
                {
                    UntappedEntity = card,
                    Amount = gained,
                    Current = card._stamina,
                    IsTurnStartReset = isTurnStartReset,
                };
                if (GameCore.Instance != null) GameCore.Instance.PublishEvent(e);
                else EventManager.Instance.Publish(e);
            }
            return gained;
        }

        /// <summary>准备阶段恢复满额（己方场上全部生物）。</summary>
        public static int RestoreToFull(this Card card, bool isTurnStartReset = true)
            => card.RestoreStamina(card._maxStamina - card._stamina, "准备阶段", isTurnStartReset);

        // ---- 格距 ----

        /// <summary>实体的棋盘格（卡=所在格；角色=角色格；无棋盘/未落格 → null）。</summary>
        public static (int x, int z)? CellOf(Entity entity)
        {
            if (entity is Card card)
            {
                var get = GameBoard.LinkAuraSystem.TryGetCellOf;
                return get != null ? get(card) : null;
            }
            if (entity is Player player)
            {
                var idx = GameBoard.LinkAuraSystem.PlayerIndexOf;
                if (idx == null) return null;
                int i = idx(player);
                return i < 0 ? ((int x, int z)?)null : BoardLayout.CharacterCell(i);
            }
            return null;
        }

        /// <summary>真实六边形距离。任一未落格返回负值。</summary>
        public static int StepDistance(Entity a, Entity b)
        {
            var ca = CellOf(a);
            var cb = CellOf(b);
            if (ca == null || cb == null) return -1;
            return BoardMath.StepDistance(ca.Value.x, ca.Value.z, cb.Value.x, cb.Value.z);
        }

        /// <summary>前排直接相邻，双方均按一步距离判定。</summary>
        public static bool AreAdjacent(Entity a, Entity b) => StepDistance(a, b) == 1;

        /// <summary>主动/自动效果的体力单价：作用于自身或无目标 → 1；有目标 → max(1, 到最远目标的格距)。</summary>
        /// <summary>自动效果只能作用于自己、邻格或不在棋盘上的合法目标。主动与奇迹不受此限制。</summary>
        public static bool InEffectRange(EffectExecutionContext context, Entity target)
        {
            if (!(context?.Source is Card source) || target == source || target == null
                || source.IsSpellCard() || (target is Card c && c.GetZone() != Zone.Battlefield)) return true;
            if (!CounterRules.UsesDurabilityEconomy(source)
                && (context.ResolvingEffect?.IsActivatedEffect == true
                    || (context.ResolvingEffect == null && context.TriggeringEvent == null))) return true;
            if (GameBoard.MoveUnitRules.Current == null) return true;
            if (source.GetZone() == Zone.Battlefield) return AreAdjacent(source, target);
            // 最后一次扣耐久可能令建筑在自动效果执行前损毁。仍按损毁格筛选，不能因此取得全局射程。
            if (!DeathArchive.TryGetDeathCell(source, out int x, out int z)) return true;
            var to = CellOf(target);
            return to.HasValue && BoardMath.StepDistance(x,z,to.Value.x,to.Value.z) == 1;
        }

        /// <summary>主动效果取最远目标距离，至少一体。</summary>
        public static int EffectStaminaCost(Entity source, IReadOnlyList<Entity> targets)
        {
            int cost = 1;
            if (source == null || targets == null) return cost;
            foreach (var t in targets)
            {
                if (t == null || ReferenceEquals(t, source)) continue;
                int d = StepDistance(source, t);
                if (d > cost) cost = d;
            }
            return cost;
        }
    }
}
