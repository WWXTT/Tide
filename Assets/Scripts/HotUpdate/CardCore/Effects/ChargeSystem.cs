using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;
using GameBoard;

namespace CardCore.Effects
{
    /// <summary>蓄力宣言事件（2026-12-25 定稿版「蓄力预警」）：主阶段宣言蓄力成功——棋盘锁定受击六边形格
    /// （锁格不锁人），UI 据此高亮预警（红环）；协议事件流下行。</summary>
    public class ChargeDeclaredEvent : GameEventBase
    {
        public Card Charger { get; set; }
        public int CellX { get; set; }
        public int CellZ { get; set; }
        /// <summary>本次蓄力承载的重型关键词（Siege/Sweep/Pierce，逗号分隔——多关键词同时承载）。</summary>
        public string Keywords { get; set; }
        public Player Controller { get; set; }
    }

    /// <summary>蓄力取消事件。离场、强制位移、冻结、沉睡、攻击资格丢失、降至 1 攻及直接打断都不退款。</summary>
    public class ChargeInterruptedEvent : GameEventBase
    {
        public Card Charger { get; set; }
        public string Reason { get; set; }
    }

    /// <summary>蓄力结算事件（下回合己方准备阶段自动向锁定格结算重型攻击）。</summary>
    public class ChargeResolvedEvent : GameEventBase
    {
        public Card Charger { get; set; }
        public int CellX { get; set; }
        public int CellZ { get; set; }
        public string Keyword { get; set; }
        /// <summary>受击目标数（命中 0 也发——空劈是「锁格不锁人」的预期结果）。</summary>
        public int Hits { get; set; }
    }

    /// <summary>锁定相邻主格、起点与命中格。体力只在宣言扣除，下一己方准备回体后按当时占位释放。</summary>
    public static class ChargeSystem
    {
        public const int StaminaCost = 1;
        public const int ChargeRange = 1;

        /// <summary>预警及逐受击者的援护预约。</summary>
        public sealed class ChargeRecord
        {
            public Card Charger;
            public int CellX, CellZ;
            public int FromX, FromZ;
            public int DeclaredTurn;
            public Player Controller;
            public List<string> Keywords = new List<string>();
            public List<(int x,int z)> Cells = new List<(int,int)>();
            public readonly Dictionary<Entity,Card> Assists = new Dictionary<Entity,Card>();
        }

        private static readonly List<ChargeRecord> _pending = new List<ChargeRecord>();
        /// <summary>当前待结算的蓄力（只读快照——UI/快照/LAE 消费）。</summary>
        public static IReadOnlyList<ChargeRecord> Pending => _pending;
        /// <summary>是否存在待结算蓄力（GameCore.PublishEventRouted 快速闸）。</summary>
        public static bool HasPending => _pending.Count > 0;
        [ThreadStatic] private static bool _validating;

        /// <summary>局重置回收（GameCore.Reset）。</summary>
        private static readonly HashSet<Card> _defenders = new HashSet<Card>();
        public static void Reset()
        {
            _pending.Clear();
            foreach (var card in _defenders) card.Stance = DefenseStyle.None;
            _defenders.Clear();
        }

        public static AttackStyle Style(Card card) => (card as CardWrapper)?.GetData()?.AttackStyle ?? AttackStyle.None;
        public static bool Charging(Card card) => _pending.Any(r => r.Charger == card);
        public static bool ActionLocked(Card card) => card != null && (Charging(card) || card.Stance != DefenseStyle.None);
        public static bool Reserved(Card card) => _pending.Any(r => r.Assists.ContainsValue(card));

        public static List<string> HeavyKeywordsOf(Entity entity)
        {
            var card = entity as Card;
            var style = Style(card);
            if (card != null && card.HasAttackAbility() && (style == AttackStyle.Siege || style == AttackStyle.Sweep || style == AttackStyle.Pierce))
                return new List<string> { style.ToString() };
            return new List<string>();
        }

        private static bool CanMaintain(Card card) => card != null && card.GetZone() == Zone.Battlefield
            && card.HasGuardAbility() && card.GetPower() > 1 && card.CanSpendStamina(1);

        public static bool CanTakeStance(Card card) => CanMaintain(card) && !ActionLocked(card) && !Reserved(card)
            && (card as CardWrapper)?.GetData()?.DefenseStyle is DefenseStyle.Parry or DefenseStyle.Counter;

        public static void ClearStance(Card card)
        {
            _defenders.Remove(card);
            card.Stance = DefenseStyle.None;
        }

        public static void EndDefense(Player turnPlayer)
        {
            foreach (var card in _defenders.ToArray())
                if (card.GetController() != turnPlayer) ClearStance(card);
        }

        internal static void TakeStance(Card card)
        {
            card.Stance = ((CardWrapper)card).GetData().DefenseStyle;
            _defenders.Add(card);
        }

        /// <summary>预约只关联这一格当前的受击者。离开后即解除，不能转移给新占位者。</summary>
        public static bool CanReserve(ChargeRecord rec, Card guard, Entity victim)
        {
            var pos = StaminaRules.CellOf(victim);
            return rec != null && pos.HasValue && rec.Cells.Contains(pos.Value)
                && rec.Controller.Opponent == guard?.GetController() && !rec.Assists.ContainsKey(victim)
                && CombatSystem.CanAssist(guard, victim);
        }

        public static void OnDisplaced(GameCore core, Card card)
        {
            Interrupt(core, card, "蓄力者被位移");
            foreach (var rec in _pending)
            {
                rec.Assists.Remove(card);
                foreach (var key in rec.Assists.Where(p => p.Value == card).Select(p => p.Key).ToList())
                    rec.Assists.Remove(key);
            }
        }

        /// <summary>能否向 (x,z) 宣言蓄力（带原因版；锁格不锁人——空格也可锁）。</summary>
        public static bool CanDeclareCharge(GameCore core, Player player, Card charger, int x, int z, out string reason)
        {
            reason = null;
            if (core == null || player == null || charger == null) { reason = "内部错误：空参数"; return false; }
            if (!GameBoard.BoardMath.InBounds(x, z)) { reason = "锁定格越界"; return false; }
            if (GameBoard.BoardLayout.RoleOf(x, z) != GameBoard.CellRole.Unit
                && !(GameBoard.BoardLayout.RoleOf(x, z) == GameBoard.CellRole.Character))
            { reason = "只能锁定单位格或角色格"; return false; }
            if (!core.ZoneManager.IsCardInZone(charger, player, Zone.Battlefield) || charger.GetController() != player)
            { reason = "只能以己方战场单位蓄力"; return false; }
            var keywords = HeavyKeywordsOf(charger);
            if (keywords.Count == 0 || charger.GetPower() <= 1) { reason = "蓄力需要固定蓄力方式且攻击力大于 1"; return false; }
            if (ActionLocked(charger) || SuppressRules.IsOverloaded(charger)
                || RuleAuraSystem.ScopeHits(RuleAuraComponents.NoAttackAura, player))
            { reason = "当前无法蓄力"; return false; }
            if (!charger.CanSpendStamina(StaminaCost)) { reason = charger.IsExhausted() ? "力竭：体力不足" : "冻结/沉睡：无法蓄力"; return false; }
            if (GameBoard.LinkAuraSystem.TryGetCellOf == null) { reason = "未装配棋盘"; return false; }
            var cell = Attribute.StaminaRules.CellOf(charger);
            if (cell == null) { reason = "蓄力者未落格"; return false; }
            int dist = GameBoard.BoardMath.StepDistance(cell.Value.x, cell.Value.z, x, z);
            if (dist != ChargeRange) { reason = "只能锁定相邻格"; return false; }
            return true;
        }

        /// <summary>宣言蓄力（GameActions.DeclareCharge 调）：扣体力、登记记录、发 ChargeDeclaredEvent。返回 false 不扣。</summary>
        public static bool Declare(GameCore core, Player player, Card charger, int x, int z, out string reason)
        {
            if (!CanDeclareCharge(core, player, charger, x, z, out reason)) return false;
            var cell = Attribute.StaminaRules.CellOf(charger);
            var rec = new ChargeRecord
            {
                Charger = charger,
                CellX = x, CellZ = z,
                FromX = cell.Value.x, FromZ = cell.Value.z,
                DeclaredTurn = core.TurnEngine?.TurnNumber ?? -1,
                Controller = player,
                Keywords = HeavyKeywordsOf(charger),
            };
            rec.Cells = HitCells(rec.FromX, rec.FromZ, x, z, Style(charger));
            _pending.Add(rec);
            if (!charger.SpendStamina(StaminaCost, "蓄力")) { _pending.Remove(rec); reason = "无法支付体力"; return false; }
            CardEffectBudget.Instance.Commit(charger, CardEffectCommitKind.Attack, out _);
            core.PublishEvent(new ChargeDeclaredEvent
            {
                Charger = charger, CellX = x, CellZ = z,
                Keywords = string.Join(",", rec.Keywords), Controller = player,
            });
            return true;
        }

        /// <summary>外部打断口（冻结/沉睡施加、强制位移、死亡等即时点可调；到点重检为兜底）。</summary>
        public static void Interrupt(GameCore core, Card charger, string reason)
        {
            var rec = _pending.FirstOrDefault(r => ReferenceEquals(r.Charger, charger));
            if (rec == null) return;
            _pending.Remove(rec);
            core?.PublishEvent(new ChargeInterruptedEvent { Charger = charger, Reason = reason });
        }

        /// <summary>重查姿态和蓄力。普通受伤及降攻后仍大于 1 时保留预警。</summary>
        public static void ValidatePending(GameCore core)
        {
            if (_validating || core == null || (_pending.Count == 0 && _defenders.Count == 0)) return;
            _validating = true;
            try
            {
                foreach (var defender in _defenders.ToArray())
                    if (!CanMaintain(defender)) ClearStance(defender);
                foreach (var rec in _pending.ToList())
                {
                    if (Recheck(core, rec, out var reason)) continue;
                    _pending.Remove(rec);
                    core.PublishEvent(new ChargeInterruptedEvent { Charger = rec.Charger, Reason = reason });
                }
            }
            finally { _validating = false; }
        }

        /// <summary>准备阶段结算（GameCore.RunStandbyAutomation：己方准备阶段、抽牌前）：逐条到点重检→结算或中断。</summary>
        public static void ResolvePending(GameCore core, Player turnPlayer)
        {
            if (core == null || turnPlayer == null || _pending.Count == 0) return;
            var due = _pending.Where(r => ReferenceEquals(r.Controller, turnPlayer)).ToList();
            foreach (var rec in due)
            {
                if (!_pending.Remove(rec)) continue;
                string interrupt;
                if (!Recheck(core, rec, out interrupt))
                {
                    core.PublishEvent(new ChargeInterruptedEvent { Charger = rec.Charger, Reason = interrupt });
                    continue;
                }
                int power = rec.Charger.GetPower();
                foreach (var kw in rec.Keywords)
                {
                    var hits = ResolveHeavyAttack(core, rec, kw, power);
                    core.PublishEvent(new ChargeResolvedEvent
                    {
                        Charger = rec.Charger, CellX = rec.CellX, CellZ = rec.CellZ, Keyword = kw, Hits = hits,
                    });
                }
            }
        }

        /// <summary>到点重检：存活在场、未冻结/沉睡、未位移、仍持有该关键词（未被压制/清除）。</summary>
        private static bool Recheck(GameCore core, ChargeRecord rec, out string reason)
        {
            reason = null;
            var c = rec.Charger;
            if (c == null || !c.IsAlive || c.GetZone() != Zone.Battlefield) { reason = "蓄力者已离场"; return false; }
            if (c.IsFrozen()) { reason = "蓄力者被冻结"; return false; }
            if (c.GetEffectiveCounterCount(Attribute.KeywordRules.SleepCounter) > 0) { reason = "蓄力者沉睡"; return false; }
            var cell = Attribute.StaminaRules.CellOf(c);
            if (cell == null || cell.Value.x != rec.FromX || cell.Value.z != rec.FromZ) { reason = "蓄力者被位移"; return false; }
            if (!c.CanAct() || c.GetController() != rec.Controller || c.GetPower() <= 1
                || !HeavyKeywordsOf(c).SequenceEqual(rec.Keywords)
                || RuleAuraSystem.ScopeHits(RuleAuraComponents.NoAttackAura, rec.Controller))
            { reason = "攻击资格失效或攻击力不足"; return false; }
            return true;
        }

        private static int ResolveHeavyAttack(GameCore core, ChargeRecord rec, string style, int power)
        {
            int hits = 0;
            foreach (var cell in rec.Cells)
            {
                Entity victim = MoveUnitRules.Current?.CardAt(cell.x, cell.z);
                var enemy = rec.Controller.Opponent;
                if (StaminaRules.CellOf(enemy) == cell) victim = enemy;
                if (victim == null || !victim.IsAlive || (victim is Card unit && unit.GetController() != enemy)) continue;
                rec.Assists.TryGetValue(victim, out var protector);
                CombatSystem.ResolveHit(rec.Charger, victim, protector, power, style);
                hits++;
            }
            return hits;
        }

        /// <summary>主格加共同邻格，或沿原朝向继续一步。只裁切盘外和不可受击格。</summary>
        public static List<(int x,int z)> HitCells(int ax, int az, int bx, int bz, AttackStyle style)
        {
            var cells = new List<(int x,int z)>();
            if (BoardMath.StepDistance(ax, az, bx, bz) != 1) return cells;
            void Add((int x,int z) p)
            {
                if (!BoardMath.InBounds(p.x, p.z)) return;
                var role = BoardLayout.RoleOf(p.x, p.z);
                if (role == CellRole.Unit || role == CellRole.Character) cells.Add(p);
            }
            Add((bx,bz));
            foreach (BoardDirection dir in Enum.GetValues(typeof(BoardDirection)))
            {
                var n = BoardMath.Neighbor(ax, az, dir);
                if (style == AttackStyle.Sweep && BoardMath.StepDistance(n.x,n.z,bx,bz) == 1) Add(n);
                if (style == AttackStyle.Pierce && n == (bx,bz)) Add(BoardMath.Neighbor(bx,bz,dir));
            }
            return cells;
        }
    }
}
