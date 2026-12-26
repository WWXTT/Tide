using System;
using System.Collections.Generic;
using GameBoard;

namespace CardCore.Attribute
{
    /// <summary>
    /// 体力规则（2026-12-25 定稿版「物理战棋规则」）：全面移除战场生物「横置」，由新基础属性「体力」驱动一切行动——
    /// <list type="bullet">
    /// <item>移动：消耗 1 点体力向相邻 1 格空位移动（不消耗元素费用）；</item>
    /// <item>普通攻击：消耗 1 点体力（警戒 0），只能打相邻 1 格；登场回合不可主动宣攻（可立即守卫）；
    ///       每回合最多主动宣攻 1 次（连击 2 次）；</item>
    /// <item>守卫拦截：消耗 1 点体力；</item>
    /// <item>主动 / 自身自动效果：消耗 max(1, 六边形格距) 点体力（作用于自身或无目标时最低 1；
    ///       关键词被动触发不耗体力）；</item>
    /// <item>体力恢复：己方准备阶段己方场上全部生物恢复满额（对手回合不恢复——「进攻耗尽 vs 留体守卫」博弈）；</item>
    /// <item>力竭：体力归 0 不死亡不离场，仅无法消耗体力行动；被动光环与受击常规反击保留；</item>
    /// <item>冻结=锁定目标本回合无法消耗体力行动（并打断蓄力）；沉睡=锁定行动且封锁主动/自动效果。</item>
    /// </list>
    /// 地牌（元素池 PooledCard）的「横置/恢复」不受影响——那是资源机制，不走本类。
    /// 格距：六边形距离，中线（HUD 状态行）透明——双方近中线行镜像配对格视为相邻（跨中线距离 −1），
    /// 见 <see cref="BoardMath.StepDistance"/>。
    /// </summary>
    public static class StaminaRules
    {
        /// <summary>普攻体力单价</summary>
        public const int AttackCost = 1;
        /// <summary>守卫体力单价</summary>
        public const int GuardCost = 1;
        /// <summary>移动体力单价</summary>
        public const int MoveCost = 1;
        /// <summary>每回合主动宣攻上限（连击 ×2）</summary>
        public const int AttacksPerTurn = 1;

        // ---- 余额 / 上限 ----

        /// <summary>当前体力余额（非生物恒 0）。</summary>
        public static int GetStamina(this Card card) => card?._stamina ?? 0;

        /// <summary>体力上限（=卡面印刷值；非生物 0）。</summary>
        public static int GetMaxStamina(this Card card) => card?._maxStamina ?? 0;

        /// <summary>力竭：有体力上限且余额 ≤ 0（不死亡不离场，仅不能耗体行动）。</summary>
        public static bool IsExhausted(this Card card)
            => card != null && card._maxStamina > 0 && card._stamina <= 0;

        /// <summary>行动许可（冻结/沉睡/失效/死亡/力竭均 false）——移动/普攻/守卫/主动发动/自动触发的统一闸。
        /// 冻结=本回合无法消耗体力行动；沉睡=锁定行动且封锁主动/自动效果；两者读数经 SuppressRules 效果口径。</summary>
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
            card._stamina -= amount;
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

        /// <summary>两实体六边形步距（中线透明）；任一未落格 → -1。</summary>
        public static int StepDistance(Entity a, Entity b)
        {
            var ca = CellOf(a);
            var cb = CellOf(b);
            if (ca == null || cb == null) return -1;
            return BoardMath.StepDistance(ca.Value.x, ca.Value.z, cb.Value.x, cb.Value.z);
        }

        /// <summary>是否相邻 1 格（含跨中线镜像配对格）。</summary>
        public static bool AreAdjacent(Entity a, Entity b) => StepDistance(a, b) == 1;

        /// <summary>主动/自动效果的体力单价：作用于自身或无目标 → 1；有目标 → max(1, 到最远目标的格距)。</summary>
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
