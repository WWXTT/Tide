using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore.Attribute
{
    /// <summary>按格保留唯一序号、所有者和消费状态。生物正常死亡与建筑损毁记档，牺牲、放逐、湮灭不新增记录。复活重查己方未用记录与空位，按印刷状态返回原格，仅消费该记录。</summary>
    public static class DeathArchive
    {
        /// <summary>无棋盘坐标的哨兵值。</summary>
        public const int NoCell = -1;

        /// <summary>一次死亡一个序号，保留印刷身份与归属。复活、再死亡、覆盖该格均不删除历史。</summary>
        public sealed class Record
        {
            public readonly int Id, X, Z;
            public readonly string CardId;
            public readonly Player Owner;
            public readonly Card Card;
            public readonly bool Creature;
            public bool Consumed { get; internal set; }
            internal Record(Card card)
            {
                Card = card;
                Id = card._deathSeq;
                X = card._deathCellX;
                Z = card._deathCellZ;
                Owner = card.GetOwner() ?? card.GetController();
                CardId = card.ID;
                Creature = card is IHasSupertype st && st.Supertype == Cardtype.Creature;
            }
        }
        private static int _seq;
        private static readonly List<Record> _history = new List<Record>();
        public static IReadOnlyList<Record> History => _history;
        public static IEnumerable<Record> HistoryAt(int x, int z) => _history.Where(r => r.X == x && r.Z == z);
        public static int CurrentId(Card card) => card?._deathSeq ?? 0;
        public static void ResetForNewGame() { _seq = 0; _history.Clear(); }

        // ==================== 原格提示（棋盘落格快照 → 死亡时定格） ====================
        // Card 零坐标真源不变：_boardCellX/Z 只是 BoardState 落格结果的只读镜像，供死亡瞬间定格原格；
        // 权威坐标仍只在 BoardState._cellOf。

        /// <summary>BoardState 对账落格提示（-1=不在单位格）。仅单位区卡登记，元素池地牌不登记（无原格）。</summary>
        internal static void SetBoardCell(Card card, int x, int z)
        {
            if (card == null) return;
            card._boardCellX = x;
            card._boardCellZ = z;
        }

        /// <summary>死亡瞬间定格原格并登记阵亡档案（先于任何离场事件/换区；BoardState 自动对账前调用）。</summary>
        public static void CaptureDeath(Card card)
        {
            if (card == null) return;
            card._hasDeathRecord = true;
            if (card._boardCellX >= 0 && card._boardCellZ >= 0)
            {
                card._deathCellX = card._boardCellX;
                card._deathCellZ = card._boardCellZ;
            }
            else
            {
                card._deathCellX = NoCell;
                card._deathCellZ = NoCell;
            }
            card._deathSeq = ++_seq;
            _history.Add(new Record(card));
            CardCore.Effects.ChargeSystem.OnDisplaced(GameCore.Instance, card);
            CardCore.Effects.ChargeSystem.ClearStance(card);
        }

        /// <summary>不进档案（湮灭/抹除）时清掉本条记录（含可能的历史档案身份）。</summary>
        public static void ClearRecord(Card card)
        {
            if (card == null) return;
            card._hasDeathRecord = false;
            card._deathCellX = NoCell;
            card._deathCellZ = NoCell;
            card._deathSeq = 0;
        }

        /// <summary>是否持有阵亡档案记录。</summary>
        public static bool HasRecord(Card card) => card != null && card._hasDeathRecord;

        /// <summary>取阵亡原格（无记录/无原格 = false）。</summary>
        public static bool TryGetDeathCell(Card card, out int x, out int z)
        {
            x = NoCell;
            z = NoCell;
            if (card == null || !card._hasDeathRecord) return false;
            if (card._deathCellX < 0 || card._deathCellZ < 0) return false;
            x = card._deathCellX;
            z = card._deathCellZ;
            return true;
        }

        /// <summary>复活判定/目标选择单源：己方阵亡生物 ∧ 原格可复活（单位格 ∧ 当前为空）。</summary>
        /// <param name="board">棋盘；null=按 core 找宿主 BoardState（测试/无头按 GameCore 单例找）。</param>
        public static bool IsRevivable(Card card, Player controller, GameCore core, GameBoard.BoardState board,
            out int x, out int z, out string reason)
        {
            x = NoCell;
            z = NoCell;
            reason = null;
            if (card == null) { reason = "空目标"; return false; }
            if (controller == null || core == null) { reason = "无对局上下文"; return false; }
            if (card.GetZone() != Zone.Graveyard) { reason = "目标不在阵亡档案"; return false; }
            var owner = card.GetOwner() ?? card.GetController();
            if (owner != null && !ReferenceEquals(owner, controller)) { reason = "只能复活己方阵亡生物"; return false; }
            if (!(card is IHasSupertype st) || st.Supertype != Cardtype.Creature) { reason = "只能复活阵亡生物"; return false; }
            if (!TryGetDeathCell(card, out x, out z)) { reason = "该阵亡记录没有原格"; return false; }
            if (!GameBoard.BoardMath.InBounds(x, z) || GameBoard.BoardLayout.RoleOf(x, z) != GameBoard.CellRole.Unit)
            { reason = "原格不是单位格"; x = z = NoCell; return false; }
            board ??= GameBoard.BoardState.FindForGame(core);
            if (board == null) { reason = "棋盘未装配"; return false; }
            if (board.CardAt(x, z) != null) { reason = "原格已被占用"; return false; }
            return true;
        }

        /// <summary>
        /// 复活（绿5 原子 handler 的唯一执行口；也可无头直调）：
        /// 校验 → 回满生命/体力 → 走统一入场口 <see cref="ZoneManagerExtensions.TryMoveToBattlefield"/>
        /// （EnterSource.Revived：CounterRules.ClearAll 清指示物、印刷关键词保留、发布入场事件）→
        /// 落回原格（BoardState 原格优先；必要时 PinCard 兜底）→ 移出档案（ClearRecord）。
        /// 成功返回 true；失败不改任何状态（reason 给出原因）。
        /// 入场事件口径：按引擎常规走 CardPutToBattlefieldEvent(Source=Revived)，会触发 OnSummon/OnPlay
        /// 常规入场时点；已删除的 OnReturnFromGraveyard 不再产生（D7 记录给 lead 复核）。
        /// </summary>
        public static bool TryRevive(Card card, Player controller, GameCore core, ZoneManager zoneManager,
            out string reason, GameBoard.BoardState board = null, int recordId = 0)
        {
            if (zoneManager == null) zoneManager = core?.ZoneManager;
            board ??= core != null ? GameBoard.BoardState.FindForGame(core) : null;
            board ??= GameBoard.MoveUnitRules.Current;
            if (!IsRevivable(card, controller, core, board, out int x, out int z, out reason)) return false;
            if (zoneManager == null) { reason = "无区域管理器"; return false; }
            // 2026-12-26 D7：仅【湮灭】死亡进除外区——复活不得因入场失败把档案卡送除外。
            // 原格为空必然存在空位；这里再显式闸一次（失败原地返回，不改状态/不触发入场失败移区）。
            if (!zoneManager.HasBattlefieldSpace(controller)) { reason = "战场已满"; return false; }

            // 回满生命/体力（按卡面/永久修正后的上限；装备/光环加成在入场后由层引擎重新施加）
            // 只消费声明绑定的那一次死亡。原格上新的一次死亡有独立序号。
            var record = _history.LastOrDefault(r => r.Id == card._deathSeq);
            if (record == null || record.Consumed || record.Card != card || (recordId != 0 && record.Id != recordId))
            { reason = "死亡记录已失效"; return false; }
            if (card is CardWrapper wrapper && wrapper.GetData() is CardData printed)
            {
                card._power = Math.Max(0, printed.Power ?? 0);
                card._maxLife = Math.Max(1, printed.Life ?? 1);
                card._maxStamina = Math.Max(1, printed.Stamina ?? 1);
            }
            card._life = card._maxLife;
            card._stamina = card._maxStamina;
            CardCore.Effects.ChargeSystem.ClearStance(card);

            // 清空指示物（D7 明确口径）：换区 ClearAll 只清非例外类（护甲/圣盾/坚韧/易损/毒素/诅咒等
            // Exception 类按设计跨区存活）——复活是「新的一命」，先 PurgeAll 清掉例外类（非系统），
            // 再 ClearAll 清掉系统类（耐久/倒计时/触发计数/变形等）；过载=回合预算冻结计数器
            // （换区/净化都不清、回合末自清）也按「清空指示物」一并移除。全在入场事件之前完成，
            // 入场触发式新增的指示物不受影响。
            CounterRules.PurgeAll(card);
            CounterRules.ClearAll(card);
            int overloadLayers = card.GetCounterCount(CounterRules.OverloadCounter);
            if (overloadLayers > 0) card.AddCounters(CounterRules.OverloadCounter, -overloadLayers, null);

            card.IsAlive = true;
            // 统一入场口：换区清理（指示物/临时关键词等）、刷新印刷关键词、注册触发式、发布入场事件。
            if (!zoneManager.TryMoveToBattlefield(card, controller, Zone.Graveyard, EnterSource.Revived))
            {
                // 上面已闸战场空位；走到这里只可能是容器/参数异常。统一入场口失败会按旧规则把非 Exile 来源
                // 移入 Exile（TryMoveToBattlefield 的满员分支）——D7 不允许复活路径把卡送除外：拉回档案。
                if (card.GetZone() == Zone.Exile)
                    zoneManager.MoveCard(card, controller, Zone.Exile, Zone.Graveyard);
                card.IsAlive = false;
                reason = "入场失败（已保留阵亡档案）";
                return false;
            }

            // 回原格：BoardState.AssignCells 会按档案原格优先落位；未自动对账或未落回时显式 Resync/PinCard 兜底。
            if (!board.TryGetCell(card, out int rx, out int rz) || rx != x || rz != z)
            {
                board.Resync();
                if (!board.TryGetCell(card, out rx, out rz) || rx != x || rz != z)
                    board.PinCard(card, x, z);
            }
            if (record != null) record.Consumed = true;
            ClearRecord(card);
            GameBoard.LinkAuraSystem.InvalidateCache();
            return true;
        }

        // ==================== 按格查询（点格 Information / 表现层残骸） ====================

        /// <summary>按格返回双方阵亡记录（阵亡序号升序；只在档案容器内且记录原格匹配）。</summary>
        public static List<Card> RecordsAt(GameCore core, int x, int z)
        {
            var result = new List<Card>();
            if (core == null || x < 0 || z < 0) return result;
            foreach (var player in new[] { core.Player1, core.Player2 })
            {
                if (player == null) continue;
                List<Card> cards;
                try { cards = core.ZoneManager.GetCards(player, Zone.Graveyard); }
                catch (KeyNotFoundException) { continue; }
                if (cards == null) continue;
                foreach (var c in cards)
                {
                    if (c == null || !c._hasDeathRecord) continue;
                    if (c._deathCellX == x && c._deathCellZ == z) result.Add(c);
                }
            }
            return result.OrderBy(c => c._deathSeq).ThenBy(c => c.RuntimeId).ToList();
        }

        /// <summary>该格是否有阵亡记录（点格信息入口优先地牌/活体之后调用）。</summary>
        public static bool HasRecordsAt(GameCore core, int x, int z) => RecordsAt(core, x, z).Count > 0;
    }
}

namespace CardCore
{
    /// <summary>阵亡档案身份/原格字段（D7）：由 <see cref="DeathArchive"/> 维护；非坐标真源、不入序列化。</summary>
    public partial class Card
    {
        /// <summary>是否为阵亡档案条目（普通死亡入档；湮灭/抹除/复活离档后 false）。</summary>
        internal bool _hasDeathRecord;
        /// <summary>当前死亡记录是否有效。无格记录不能作为复活目标。</summary>
        internal int _deathCellX = DeathArchive.NoCell;
        internal int _deathCellZ = DeathArchive.NoCell;
        /// <summary>阵亡序号（档案展示排序）。</summary>
        internal int _deathSeq;
        /// <summary>BoardState 落格提示（死亡瞬间定格原格用；-1=当前不在单位格）。</summary>
        internal int _boardCellX = DeathArchive.NoCell;
        internal int _boardCellZ = DeathArchive.NoCell;
    }
}
