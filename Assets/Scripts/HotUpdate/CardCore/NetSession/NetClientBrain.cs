using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Serialization;
using SynergyUI;

namespace CardCore.Network
{
    /// <summary>大脑的发送通道（客户端宿主实现：验证器=SocketTestClient，独立客户端=NetClientHost）。</summary>
    public interface IBrainChannel
    {
        void Send<T>(NetworkMessageType type, T payload) where T : class;
    }

    /// <summary>
    /// headless 客户端大脑（M3，2026-09-23）：快照驱动的确定性决策层——
    /// SimpleAI 启发式的**客户端移植**（客户端没有引擎，只有 MsgGameStateSync + 反问/错误流）。
    ///
    /// 确定性关键 = **修订锁步**：只在「收到新快照帧」或「收到新 Error 帧」后行动一次——
    /// 行动序列是服务器下行序列的纯函数，与 wall-clock / TCP 粘包/合批无关（同种子对拍的基石）。
    /// 被拒动作无新快照，靠错误计数解锁重试；tried 集合防同帧拒绝风暴。
    ///
    /// 决策阶梯（每次机会取第一个可行动作）：
    ///   ①反问应答（不受锁步限制——服务器在等）→ ②栈上让行（优先权在我 → Pass；
    ///   **先于行动方判断**——响应窗口的持有者常非 ActiveSeat，门错位即互相等待死锁）
    ///   付不起由服务器拒绝并跳过）→ 预约援护、按体力攻防、向对方角色靠近 → EndTurn。
    ///   战场生物 → 对方角色）→ EndTurn。
    /// 卡表查本地 CardCatalog（与客户端本地渲染同源——"线上只传 ID"定案）。
    /// </summary>
    public sealed class NetClientBrain
    {
        private readonly Dictionary<string, CardData> _cardById = new Dictionary<string, CardData>();

        // ---- 客户端侧状态（宿主喂入）----
        public int MyEngineSeat = -1;
        public MsgRoomState RoomState;
        public MsgGameStateSync Snapshot;
        public readonly List<MsgSelectRequest> PendingSelects = new List<MsgSelectRequest>();
        public readonly List<MsgTextRequest> PendingTexts = new List<MsgTextRequest>(); // 文本反问（2026-10-31 阶段C）
        public int SnapshotsSeen;
        public int ErrorsSeen;
        public int ConcedeCount;

        // ---- 锁步游标：上次行动时的 (快照帧号, 错误帧数)——任一前进才允许再行动 ----
        private int _actedAtSnapshot = -1;
        private int _actedAtErrors = -1;

        // ---- 回合内状态（快照 CurrentTurn 变化时重置）----
        private int _turnStamp = -1;
        private bool _landDropped;
        private readonly HashSet<(uint,int)> _attackedThisTurn = new HashSet<(uint,int)>();
        // 错误帧允许重新决策，须按动作、来源和格去重，避免同一条被拒意图循环发送。
        private readonly HashSet<(uint unit, int stamina, int cell, NetworkMessageType type)> _triedBoard = new();
        private readonly HashSet<uint> _triedPlayThisTurn = new HashSet<uint>();

        public NetClientBrain()
        {
            foreach (var card in CardCatalog.LoadAll())
                _cardById[card.ID] = card;
        }

        /// <summary>喂入新快照（宿主收到 GameStateSyncV2 时调用）。</summary>
        public void OnSnapshot(MsgGameStateSync snapshot)
        {
            Snapshot = snapshot;
            SnapshotsSeen++;
        }

        /// <summary>决策并发送至多一条 intent（锁步；无行动则静默）。</summary>
        public void Think(IBrainChannel channel, int turnConcedeCap)
        {
            // 回合上限兜底：确定性认输（同种子两局在同一点触发）
            if (Snapshot != null && Snapshot.CurrentTurn > turnConcedeCap && ConcedeCount == 0)
            {
                ConcedeCount = 1;
                channel.Send<object>(NetworkMessageType.IntentConcede, null);
                return;
            }

            // ① 反问优先——服务器在等应答，不受锁步限制
            //   文本反问（2026-10-31 阶段C）：确定性回默认值（无默认=null=取消空转——
            //   与引擎侧 AI/无头「defaultValue 即结果」口径一致，M3 同种子对拍不发散）
            if (PendingTexts.Count > 0)
            {
                var textReq = PendingTexts[0];
                PendingTexts.RemoveAt(0);
                channel.Send(NetworkMessageType.TextResponse, new MsgTextResponse
                {
                    RequestId = textReq.RequestId,
                    Text = string.IsNullOrWhiteSpace(textReq.Default) ? null : textReq.Default.Trim(),
                });
                return;
            }
            if (PendingSelects.Count > 0)
            {
                var req = PendingSelects[0];
                PendingSelects.RemoveAt(0);
                int pool = req.Candidates != null && req.Candidates.Length > 0
                    ? req.Candidates.Length
                    : (req.Labels?.Length ?? 0);
                int count = Math.Max(1, Math.Min(req.Min, pool));
                channel.Send(NetworkMessageType.SelectResponse, new MsgSelectResponse
                {
                    RequestId = req.RequestId,
                    Indices = Enumerable.Range(0, count).ToArray(),
                });
                return;
            }

            if (Snapshot == null || MyEngineSeat < 0) return;
            // 锁步门：快照与错误计数都未前进 → 不对旧快照重复出手
            if (SnapshotsSeen == _actedAtSnapshot && ErrorsSeen == _actedAtErrors) return;

            var snap = Snapshot;

            // 服务器反问时只用 SelectResponse 回答，旁观方也须等新快照，防止抢发 Pass/出牌。
            if (snap.WaitingForPlayer || snap.IsResolving) return;

            // ③ 栈上让行——**先于行动方判断**：我的施放在栈上等对手响应时，对手不是
            // ActiveSeat 但持有优先权——此时不让行 = 双方互等死锁（M3 首跑实锤）。
            if (snap.PrioritySeat == MyEngineSeat && snap.StackV2 != null && snap.StackV2.Length > 0)
            {
                MarkActed();
                channel.Send<object>(NetworkMessageType.IntentPassPriority, null);
                return;
            }

            if (snap.ActiveSeat != MyEngineSeat) return; // 非我回合：等下一帧

            if (snap.CurrentTurn != _turnStamp)
            {
                _turnStamp = snap.CurrentTurn;
                _landDropped = false;
                _attackedThisTurn.Clear();
                _triedBoard.Clear();
                _triedPlayThisTurn.Clear();
            }

            var phase = (PhaseType)snap.CurrentPhase;

            // ② Standby → Main
            if (phase == PhaseType.Standby)
            {
                MarkActed();
                channel.Send<object>(NetworkMessageType.IntentSkipStandby, null);
                return;
            }

            if (phase != PhaseType.Main) return;

            // 优先落第一张可锁色的合法地牌。纯灰生物不能锁色，不能占用本回合的尝试。
            var hand = ZoneCards(snap, MyEngineSeat, Zone.Hand);
            if (!_landDropped)
            {
                var land = hand.FirstOrDefault(CanPlaceAsLand);
                if (land != null)
                {
                    MarkActed();
                    _landDropped = true;
                    channel.Send(NetworkMessageType.IntentAddToElementPool,
                        new MsgIntentAddToElementPool { CardRuntimeId = land.RuntimeId, ModeIndex = -1 }); // 2026-12-26 修正：ModeIndex 复用为锁色（-1=缺省主色；旧缺省 0=灰 自 D1 灰不可锁地起被拒）
                    return;
                }
            }

            // ④-2.5 英雄技能臂已随 2026-12-25 定稿版移除角色技能系统删除

            // ④-3 出牌：手牌快照序（每张每回合只试一次——付不起被拒后本回合不重试）
            var play = hand.FirstOrDefault(c => !_triedPlayThisTurn.Contains(c.RuntimeId));
            if (play != null)
            {
                MarkActed();
                _triedPlayThisTurn.Add(play.RuntimeId);
                channel.Send(NetworkMessageType.IntentPlayCard, new MsgIntentPlayCard
                {
                    CardRuntimeId = play.RuntimeId,
                    FromZone = (int)Zone.Hand,
                    ModeIndex = 0,
                    Targets = null, // 目标交引擎反问解析（① 应答覆盖）
                });
                return;
            }

            // 用绝对格与已公开的预警决策。保护者留下体力，不再派去进攻。
            var allies = ZoneCards(snap, MyEngineSeat, Zone.Battlefield);
            var enemies = ZoneCards(snap, 1 - MyEngineSeat, Zone.Battlefield);
            var locks = snap.ChargeLocks ?? Array.Empty<NetChargeLock>();
            bool Ready(SerializableRuntimeCardState c) => c.Stance == 0 && !c.IsFrozen && !c.IsNullified
                && c.Stamina > 0 && c.CellX >= 0 && !locks.Any(r => r.Charger?.RuntimeId == c.RuntimeId
                    || r.Protectors?.Any(p => p.RuntimeId == c.RuntimeId) == true);
            NetEntityRef UnitRef(SerializableRuntimeCardState c) =>
                new NetEntityRef { Seat = MyEngineSeat, RuntimeId = c.RuntimeId, CardId = c.ID };
            bool TryOnce(SerializableRuntimeCardState c, int x, int z, NetworkMessageType type)
                => _triedBoard.Add((c.RuntimeId,c.Stamina,GameBoard.BoardMath.Index(x,z),type));
            foreach (var warning in locks)
            {
                if (warning.Charger == null || warning.Charger.Seat == MyEngineSeat || warning.HitCells == null) continue;
                foreach (var cell in warning.HitCells)
                {
                    var home = GameBoard.BoardLayout.CharacterCell(MyEngineSeat);
                    var target = allies.FirstOrDefault(c => GameBoard.BoardMath.Index(c.CellX,c.CellZ) == cell);
                    if (target == null && GameBoard.BoardMath.Index(home.x,home.z) != cell) continue;
                    var victim = target == null ? new NetEntityRef { IsPlayer = true, Seat = MyEngineSeat } : UnitRef(target);
                    if (warning.Protected?.Any(v => victim.IsPlayer ? v.IsPlayer : v.RuntimeId == victim.RuntimeId) == true) continue;
                    int x = target?.CellX ?? home.x, z = target?.CellZ ?? home.z;
                    var guard = allies.FirstOrDefault(c => Ready(c) && c.DefenseStyle != 0
                        && GameBoard.BoardMath.StepDistance(c.CellX,c.CellZ,x,z) == 1
                        && TryOnce(c,x,z,NetworkMessageType.IntentDefense));
                    if (guard == null) continue;
                    MarkActed();
                    channel.Send(NetworkMessageType.IntentDefense, new MsgIntentDefense
                        { Unit = UnitRef(guard), Charger = warning.Charger, Victim = victim });
                    return;
                }
            }

            // 只在合法射程内出手。体力变化后可以再次选择同一生物。
            foreach (var attacker in allies)
            {
                if (!Ready(attacker) || attacker.AttackStyle == 0 || attacker.Power <= 0
                    || _attackedThisTurn.Contains((attacker.RuntimeId, attacker.Stamina))) continue;
                var from = (attacker.CellX, attacker.CellZ);
                bool Reach((int x,int z) to)
                {
                    int d = GameBoard.BoardMath.StepDistance(from.CellX, from.CellZ, to.x, to.z);
                    return d == 1 || (d > 1 && attacker.AttackStyle == (int)AttackStyle.Ranged && d <= attacker.Stamina
                        && !enemies.Any(e => GameBoard.BoardMath.EntersCell(from, to, (e.CellX, e.CellZ)))
                        && !GameBoard.BoardMath.EntersCell(from, to, GameBoard.BoardLayout.CharacterCell(1 - MyEngineSeat)));
                }
                var victim = new NetEntityRef { Seat = 1 - MyEngineSeat, IsPlayer = true };
                if (!Reach(GameBoard.BoardLayout.CharacterCell(victim.Seat)))
                {
                    var enemy = enemies.FirstOrDefault(c => c.CellX >= 0 && Reach((c.CellX, c.CellZ)));
                    if (enemy == null) continue;
                    victim.IsPlayer = false;
                    victim.RuntimeId = enemy.RuntimeId;
                    victim.CardId = enemy.ID;
                }
                MarkActed();
                // 最后一点体力对相邻单位蓄力，直接打角色和远程射击仍走即时攻击。
                if (!victim.IsPlayer && attacker.Stamina == 1 && attacker.Power > 1
                    && attacker.AttackStyle != (int)AttackStyle.Ranged)
                {
                    var locked = enemies.First(c => c.RuntimeId == victim.RuntimeId);
                    if (TryOnce(attacker,locked.CellX,locked.CellZ,NetworkMessageType.IntentDeclareCharge))
                    {
                        channel.Send(NetworkMessageType.IntentDeclareCharge, new MsgIntentDeclareCharge
                            { Charger = UnitRef(attacker), CellX = locked.CellX, CellZ = locked.CellZ });
                        return;
                    }
                }
                _attackedThisTurn.Add((attacker.RuntimeId, attacker.Stamina));
                channel.Send(NetworkMessageType.IntentDeclareAttack, new MsgIntentDeclareAttack
                {
                    Attacker = new NetEntityRef { RuntimeId = attacker.RuntimeId, Seat = MyEngineSeat, CardId = attacker.ID },
                    Target = victim,
                });
                return;
            }

            // 向敌方角色移动时只取缩短距离的一步。不能推进时可用余体防御。
            var goal = GameBoard.BoardLayout.CharacterCell(1 - MyEngineSeat);
            foreach (var unit in allies.Where(Ready))
            {
                if (unit.AttackStyle != 0 && unit.Power > 0)
                {
                    int distance = GameBoard.BoardMath.StepDistance(unit.CellX,unit.CellZ,goal.x,goal.z);
                    foreach (GameBoard.BoardDirection dir in Enum.GetValues(typeof(GameBoard.BoardDirection)))
                    {
                        var next = GameBoard.BoardMath.Neighbor(unit.CellX,unit.CellZ,dir);
                        if (GameBoard.BoardLayout.RoleOf(next.x,next.z) != GameBoard.CellRole.Unit
                            || GameBoard.BoardMath.StepDistance(next.x,next.z,goal.x,goal.z) >= distance
                            || allies.Concat(enemies).Any(c => c.CellX == next.x && c.CellZ == next.z)
                            || !TryOnce(unit,next.x,next.z,NetworkMessageType.IntentMoveUnit)) continue;
                        MarkActed();
                        channel.Send(NetworkMessageType.IntentMoveUnit, new MsgIntentMoveUnit
                            { Unit = UnitRef(unit), CellX = next.x, CellZ = next.z });
                        return;
                    }
                }
                if (unit.DefenseStyle != 0 && unit.Power > 1 && TryOnce(unit,unit.CellX,unit.CellZ,NetworkMessageType.IntentDefense))
                {
                    MarkActed();
                    channel.Send(NetworkMessageType.IntentDefense, new MsgIntentDefense { Unit = UnitRef(unit) });
                    return;
                }
            }
            // ④-5 EndTurn
            MarkActed();
            channel.Send<object>(NetworkMessageType.IntentEndTurn, null);
        }

        private void MarkActed()
        {
            _actedAtSnapshot = SnapshotsSeen;
            _actedAtErrors = ErrorsSeen;
        }

        private static SerializableRuntimeCardState[] ZoneCards(MsgGameStateSync snap, int seat, Zone zone)
            => snap.ZoneCards.FirstOrDefault(z => z.Seat == seat && (Zone)z.Zone == zone)?.Cards
               ?? Array.Empty<SerializableRuntimeCardState>();

        private bool CanPlaceAsLand(SerializableRuntimeCardState card)
            => _cardById.TryGetValue(card.ID, out var data) && ElementPoolSystem.CanPlaceAsLand(data);
    }
}
