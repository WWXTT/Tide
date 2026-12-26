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

    /// <summary>蓄力中断事件（到点重检未过：被击杀/冻结/沉睡/强制位移/攻跌破门槛）。</summary>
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

    /// <summary>
    /// 蓄力预警系统（2026-12-25 定稿版「生物行动、移动、蓄力与残骸」§2，取代旧战场横置的重型攻击口径）。
    /// <list type="bullet">
    /// <item><b>触发前提</b>：生物必须先挂载对应重型关键词（重击 Siege / 横扫 Sweep / 贯穿 Pierce）方可宣言蓄力
    ///   （2026-12-26 关键词系统改版：旧 6 档攻≥6 与局内休眠闸退役，档位只作构筑期属性点预算）。</item>
    /// <item><b>锁格预警与释放</b>：己方主阶段消耗 <see cref="StaminaCost"/> 点体力宣言蓄力（不入效果栈），
    ///   棋盘锁定受击六边形格并高亮预警（锁格不锁人）；对手拥有完整 1 回合通过 1 体力移动躲避或反制；
    ///   至<b>下一回合己方准备阶段</b>自动向锁定格结算重型攻击（GameCore.RunStandbyAutomation 抽牌前）。</item>
    /// <item><b>物理打断</b>：蓄力期间蓄力者被击杀、冻结/沉睡、强制位移（格位变动），或攻击力跌破关键词门槛
    ///   → 本次蓄力直接中断失效（到点重检口径，同 SBA「窗口内可救」哲学；2026-12-26 起不再因减攻门槛休眠中断）。</item>
    /// <item><b>重型攻击形态</b>：重击=锁定格单体，无视重甲减伤（并击穿建筑重型装甲）；横扫=锁定格及其相邻左右4格；
    ///   贯穿=锁定格及其后方1格。伤害=蓄力者当前攻击力的战斗伤害（重击 isHeavy：击穿减伤；
    ///   吸血/剧毒等战斗后果照常）。只打对方控制者一侧的单位与角色（不误伤己方）。</item>
    /// <item><b>范围</b>：<see cref="ChargeRange"/>=2 步距（含跨中线）——对手 1 步可躲出单体重击格，但可能仍在横扫域内。</item>
    /// </list>
    /// 运行时状态（每蓄力者至多一条）为引擎内存态；联机经事件流（ChargeDeclared/Interrupted/Resolved）下行，
    /// 快照锁格字段见 NetSnapshotBuilder.ChargeLocks。
    /// </summary>
    public static class ChargeSystem
    {
        /// <summary>蓄力宣言的体力单价（2026-12-25 定稿版：与普攻同价——「消耗对应体力」）。</summary>
        public const int StaminaCost = 1;
        /// <summary>锁格范围（步距，中线透明）：锁定格与蓄力者的 StepDistance ≤ 本值。</summary>
        public const int ChargeRange = 2;

        /// <summary>蓄力记录：蓄力者 → 锁定格 + 宣言时格位（位移检测）+ 承载关键词。</summary>
        public sealed class ChargeRecord
        {
            public Card Charger;
            public int CellX, CellZ;
            public int FromX, FromZ;
            public int DeclaredTurn;
            public Player Controller;
            public List<string> Keywords = new List<string>();
        }

        private static readonly List<ChargeRecord> _pending = new List<ChargeRecord>();
        /// <summary>当前待结算的蓄力（只读快照——UI/快照/LAE 消费）。</summary>
        public static IReadOnlyList<ChargeRecord> Pending => _pending;
        /// <summary>是否存在待结算蓄力（GameCore.PublishEventRouted 快速闸）。</summary>
        public static bool HasPending => _pending.Count > 0;
        [ThreadStatic] private static bool _validating;

        /// <summary>局重置回收（GameCore.Reset）。</summary>
        public static void Reset() => _pending.Clear();

        /// <summary>该生物当前可承载蓄力的重型关键词（HasKeyword 含门槛休眠闸）。</summary>
        public static List<string> HeavyKeywordsOf(Entity entity)
        {
            var list = new List<string>();
            if (entity == null) return list;
            if (entity.HasKeyword(Attribute.KeywordRules.Siege)) list.Add(Attribute.KeywordRules.Siege);
            if (entity.HasKeyword(Attribute.KeywordRules.Sweep)) list.Add(Attribute.KeywordRules.Sweep);
            if (entity.HasKeyword(Attribute.KeywordRules.Pierce)) list.Add(Attribute.KeywordRules.Pierce);
            return list;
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
            if (keywords.Count == 0) { reason = "该单位未挂载重型蓄力关键词（重击/横扫/贯穿）"; return false; }
            if (_pending.Any(r => ReferenceEquals(r.Charger, charger))) { reason = "该单位已在蓄力中"; return false; }
            if (!charger.CanSpendStamina(StaminaCost)) { reason = charger.IsExhausted() ? "力竭：体力不足" : "冻结/沉睡：无法蓄力"; return false; }
            if (GameBoard.LinkAuraSystem.TryGetCellOf == null) { reason = "未装配棋盘"; return false; }
            var cell = Attribute.StaminaRules.CellOf(charger);
            if (cell == null) { reason = "蓄力者未落格"; return false; }
            int dist = GameBoard.BoardMath.StepDistance(cell.Value.x, cell.Value.z, x, z);
            if (dist < 0 || dist > ChargeRange) { reason = $"锁定格须在 {ChargeRange} 步以内"; return false; }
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
            charger.SpendStamina(StaminaCost, "蓄力");
            _pending.Add(rec);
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

        /// <summary>即时打断（2026-12-26 改版「攻击看当前攻击力…攻击力降到 5 会使关键词休眠并立即打断这次蓄力」）：
        /// 每次状态事件派发后到点重检全部待结算蓄力——失去/压制重型关键词（或死亡/冻结/沉睡/离场/位移）
        /// 立即中断并清记录；之后即使恢复也不会补发，须重新宣言。2026-12-26 起不再因攻击力下降触发休眠中断。
        /// 由 GameCore.PublishEventRouted 尾部调用（`_validating` 防重入）。</summary>
        public static void ValidatePending(GameCore core)
        {
            if (_validating || core == null || _pending.Count == 0) return;
            _validating = true;
            try
            {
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
                _pending.Remove(rec);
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
            if (rec.Keywords.Any(k => !c.HasKeyword(k))) { reason = "失去重型关键词（被清除或压制）"; return false; }
            return true;
        }

        /// <summary>按关键词形态结算重型攻击（isHeavy 击穿建筑减伤）；返回命中目标数。</summary>
        private static int ResolveHeavyAttack(GameCore core, ChargeRecord rec, string keyword, int power)
        {
            if (power <= 0) return 0;
            var cells = HeavyAttackCells(rec, keyword);
            int hits = 0;
            var opponent = rec.Controller?.Opponent;
            if (opponent == null) return 0;
            // 2026-12-26：**只有「重击」为击穿减伤的重型攻击**——横扫/贯穿是范围/直线战斗攻击，
            // 仍受建筑重型装甲与重甲关键词减伤（单次钳 1）；旧「所有重击共用 isHeavy → 横扫/贯穿也穿甲」口径作废。
            bool pierceBuilding = keyword == Attribute.KeywordRules.Siege;
            if (pierceBuilding) Attribute.KeywordRules.BeginHeavyAttack();
            try
            {
                foreach (var (x, z) in cells)
                {
                    // 角色格命中：对方角色格在域内→直伤角色
                    var oppIdx = GameBoard.LinkAuraSystem.PlayerIndexOf?.Invoke(opponent) ?? -1;
                    if (oppIdx >= 0)
                    {
                        var cc = GameBoard.BoardLayout.CharacterCell(oppIdx);
                        if (cc.x == x && cc.z == z && opponent.IsAlive)
                        {
                            Attribute.KeywordRules.ApplyDamage(rec.Charger, opponent, power, isCombat: true);
                            hits++;
                        }
                    }
                    var occupant = GameBoard.MoveUnitRules.Current?.CardAt(x, z);
                    if (occupant == null || !occupant.IsAlive || ReferenceEquals(occupant, rec.Charger)) continue;
                    if (occupant.GetController() == rec.Controller) continue; // 不误伤己方
                    Attribute.KeywordRules.ApplyDamage(rec.Charger, occupant, power, isCombat: true);
                    hits++;
                }
            }
            finally
            {
                if (pierceBuilding) Attribute.KeywordRules.EndHeavyAttack();
            }
            return hits;
        }

        /// <summary>重型攻击覆盖格（2026-12-26 用户表文）：重击=锁定格；横扫=锁定格及其相邻左右4格
        /// （以蓄力者→锁定格方向为朝向，取锁定格除正前/正后外的4邻格；锁定自身格时无朝向，保守取六邻格）；
        /// 贯穿=锁定格及其后方1格（沿同一朝向继续1步）。</summary>
        private static List<(int x, int z)> HeavyAttackCells(ChargeRecord rec, string keyword)
        {
            var cells = new List<(int x, int z)> { (rec.CellX, rec.CellZ) };
            BoardDirection? facing = FacingOf(rec);
            if (keyword == Attribute.KeywordRules.Sweep)
            {
                foreach (BoardDirection dir in Enum.GetValues(typeof(BoardDirection)))
                {
                    if (facing.HasValue && (dir == facing.Value
                        || dir == GameBoard.BoardMath.Opposite(facing.Value))) continue;
                    var (nx, nz) = GameBoard.BoardMath.Neighbor(rec.CellX, rec.CellZ, dir);
                    if (GameBoard.BoardMath.InBounds(nx, nz) && !cells.Contains((nx, nz))) cells.Add((nx, nz));
                }
            }
            else if (keyword == Attribute.KeywordRules.Pierce)
            {
                if (facing.HasValue)
                {
                    var (bx, bz) = GameBoard.BoardMath.Neighbor(rec.CellX, rec.CellZ, facing.Value);
                    if (GameBoard.BoardMath.InBounds(bx, bz) && !cells.Contains((bx, bz))) cells.Add((bx, bz));
                }
            }
            return cells;
        }

        /// <summary>蓄力者→锁定格的六向朝向（距 1 或 2 步可识别；锁自身格返回 null）。</summary>
        private static BoardDirection? FacingOf(ChargeRecord rec)
        {
            if (rec.FromX == rec.CellX && rec.FromZ == rec.CellZ) return null;
            foreach (BoardDirection dir in Enum.GetValues(typeof(BoardDirection)))
            {
                var (x1, z1) = GameBoard.BoardMath.Neighbor(rec.FromX, rec.FromZ, dir);
                if (x1 == rec.CellX && z1 == rec.CellZ) return dir;
                var (x2, z2) = GameBoard.BoardMath.Neighbor(x1, z1, dir);
                if (x2 == rec.CellX && z2 == rec.CellZ) return dir;
            }
            return null;
        }
    }
}
