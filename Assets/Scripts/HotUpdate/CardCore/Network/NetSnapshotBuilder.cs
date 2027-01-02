using System;
using System.Linq;
using CardCore.Serialization;
using GameBoard;

namespace CardCore.Network
{
    /// <summary>
    /// 快照构造器（M1 协议下行）：GameCore → MsgGameStateSync（viewerSeat 视角）。
    ///
    /// - 隐藏信息：己方手牌传 RuntimeId（CardHandInfo.OwnRuntimeIds）、对方只数量；
    ///   牌库只数量；阵亡档案(Graveyard)/除外/战场/元素池/**额外区**全量公开。
    ///   阵亡档案（2026-12-26 D7）：普通死亡卡进 ZoneCards(Graveyard)，CellX/CellZ 携带阵亡原格
    ///   （供客户端点格 Information 与残骸显示）；原格被活体占用时由客户端视图让位；仅湮灭进 Exile 不记档。
    ///   例外（信息轴 2026-10-02 定案）：隐藏区中被展示（Exposed 指示物）的卡经 RevealedZoneCards
    ///   恒全量下发——持续暴露对双方可见。
    /// - 字节稳定：Counters 按键排序后序列化（同状态两次序列化 byte[] 相等——确定性回归断言用）。
    /// - 时点约束：常规快照在稳定点下发；有响应反问时允许在等待点投影双速与暂停条目。
    /// - 手牌口径（S3b 收口 2026-11-05 定案·五处同源）：施放中的卡留手牌区但**不算手牌**——
    ///   HandCount / CardHandInfo(Count+OwnRuntimeIds) / viewer 手牌 ZoneCards 一律剔除
    ///   （IsPendingCast 单口）。同口径：观测 g[5]/g[6]、手牌上限、UI 手牌扇（BuildLocal/RefreshFans）。
    ///   施放卡的对局呈现由 StackV2 承载（链 UI），不占手牌位。
    /// </summary>
    public static class NetSnapshotBuilder
    {
        /// <summary>手牌可用卡（S3b 口径）：剔除施放中的卡（卡在区但不算手牌——与观测/上限/手牌扇同源）。</summary>
        private static System.Collections.Generic.List<Card> UsableHand(GameCore core, Player player)
        {
            var hand = core.ZoneManager.GetCards(player, Zone.Hand) ?? new System.Collections.Generic.List<Card>();
            var stack = core.StackEngine;
            if (stack != null)
                hand = hand.Where(c => !(c is Card hc && stack.IsPendingCast(hc))).ToList();
            return hand;
        }
        /// <summary>公开区域（进 ZoneCards 全量）；Hand/Deck 不在此列——隐私经 CardHandInfo/Count 承载。
        /// Extra=额外区（衍生物模板区，2026-10-22 补入快照）：双方可见，客户端按格位识别。
        /// Graveyard 2026-12-26 D7 恢复为阵亡档案容器（公开：双方阵亡记录都可见）——进快照区列表，
        /// 阵亡原格经 CellX/CellZ 下发（PlayerState.GraveyardCount 恢复为实际档案卡数）。
        /// S3b（2026-11-04 删发动区）：Activation 退役——施放卡由 StackV2 承载（客户端读栈）。</summary>
        private static readonly Zone[] PublicZones =
        {
            Zone.Battlefield, Zone.Exile, Zone.Graveyard,
            Zone.ElementPool, Zone.FieldZone, Zone.Extra,        };

        public static MsgGameStateSync Build(GameCore core, int viewerSeat)
            => Build(core, viewerSeat, fullInfo: false);

        public static MsgGameStateSync Build(GameCore core, int viewerSeat, bool fullInfo)
            => Build(core, viewerSeat, fullInfo, null);

        /// <summary>
        /// 全量快照（viewerSeat 视角）。fullInfo=true 为**观战全信息**视角（2026-09-23 定案，
        /// M2 会话层）：双方手牌 RuntimeIds 皆下发、双方手牌区皆进 ZoneCards——直播/复盘口径；
        /// 仅允许 viewerSeat=-1（观战）携带，玩家座位一律 false（隐藏信息口径不变）。
        /// board（v19 落格坐标权威化，可空）：宿主 BoardState——盘面区（Battlefield/ElementPool）
        /// 的卡状态覆盖 CellX/CellZ（**绝对棋盘坐标**，客户端按 ViewerSeat 镜像到观察者坐标）。
        /// null=无棋盘环境（旧测试/无宿主），坐标恒 -1，客户端走 first-free fallback。
        /// </summary>
        public static MsgGameStateSync Build(GameCore core, int viewerSeat, bool fullInfo, BoardState board)
        {
            if (core == null) return null;
            if (fullInfo && viewerSeat >= 0) viewerSeat = -1; // 防误用：全信息只在观战视角合法

            var snapshot = new MsgGameStateSync
            {
                CurrentTurn = core.TurnEngine?.TurnNumber ?? 0,
                CurrentPhase = (int)(core.TurnEngine?.CurrentPhase?.Phase ?? PhaseType.Standby),
                ViewerSeat = viewerSeat,
                ActiveSeat = NetEntityMapper.SeatOf(core.TurnEngine?.TurnPlayer),
                PrioritySeat = NetEntityMapper.SeatOf(core.StackEngine?.CurrentPriorityHolder),
                Players = BuildPlayers(core),
                Hands = BuildHands(core, viewerSeat, fullInfo),
                StackV2 = BuildStack(core.StackEngine?.GetStackContents()),
                ProcessingStack = BuildStack(core.StackEngine?.ProcessingStack),
                DeclaredSpeed = core.StackEngine?.SpeedCounter.DeclaredSpeed ?? 0,
                ProcessingSpeed = core.StackEngine?.SpeedCounter.ProcessingSpeed ?? 0,
                IsResolving = core.StackEngine?.IsResolving == true,
                ResolutionMode = core.StackEngine?.ResolutionMode == true,
                WaitingForPlayer = core.StackEngine?.WaitingForPlayer == true,
                // 蓄力锁格（2026-12-25 定稿版「蓄力预警」）：当前全部待结算蓄力，客户端据此高亮预警
                DeathHistory = Attribute.DeathArchive.History.Select(r => new NetDeathRecord
                {
                    Id = r.Id, X = r.X, Z = r.Z, OwnerSeat = NetEntityMapper.FromPlayer(r.Owner).Seat,
                    CardId = r.CardId, Creature = r.Creature, Consumed = r.Consumed
                }).ToArray(),
                ChargeLocks = Effects.ChargeSystem.Pending
                    .Select(r => new NetChargeLock
                    {
                        Charger = NetEntityMapper.FromCard(r.Charger),
                        CellX = r.CellX, CellZ = r.CellZ,
                        Keywords = string.Join(",", r.Keywords),
                        FromX = r.FromX, FromZ = r.FromZ,
                        HitCells = r.Cells.Select(c => GameBoard.BoardMath.Index(c.x, c.z)).ToArray(),
                        Protected = r.Assists.Keys.Select(NetEntityMapper.FromEntity).ToArray(),
                        Protectors = r.Assists.Values.Select(NetEntityMapper.FromCard).ToArray(),
                    })
                    .ToArray(),
            };

            // 区域全量（公开区 + viewer 自己的手牌；观战全信息=双方手牌）
            var zones = new System.Collections.Generic.List<NetZoneCards>();
            foreach (var seat in new[] { 0, 1 })
            {
                var player = NetEntityDirectory.SeatToPlayer(core, seat);
                if (player == null) continue;

                foreach (var zone in PublicZones)
                    zones.Add(BuildZone(core, seat, player, zone, board));
                if (seat == viewerSeat || fullInfo)
                    zones.Add(BuildZone(core, seat, player, Zone.Hand, board));
            }
            snapshot.ZoneCards = zones.ToArray();

            // 展示卡（信息轴 2026-10-02 定案）：隐藏区（手牌/牌库）中被展示（Exposed 指示物）的卡
            // 对双方公开——恒全量下发（不受 viewer 座位约束；未启用时为空数组，空区省略条目）。
            // UI「点击对方手牌/牌库查看被展示的卡」的数据源。
            snapshot.RevealedZoneCards = BuildRevealedZoneCards(core);

            // 旧字段兼容填充（Battlefield 全量）
            snapshot.BattlefieldCards = snapshot.ZoneCards
                .Where(z => z.Zone == (int)Zone.Battlefield)
                .SelectMany(z => z.Cards)
                .ToArray();

            return snapshot;
        }

        private static PlayerState[] BuildPlayers(GameCore core)
        {
            var players = new System.Collections.Generic.List<PlayerState>(2);
            foreach (var seat in new[] { 0, 1 })
            {
                var player = NetEntityDirectory.SeatToPlayer(core, seat);
                if (player == null) continue;

                var bank = new System.Collections.Generic.List<ManaEntryDTO>();
                foreach (ManaType type in Enum.GetValues(typeof(ManaType)))
                {
                    int count = core.ElementPool.GetAvailableManaCount(type, player);
                    if (count > 0)
                        bank.Add(new ManaEntryDTO { ManaType = (int)type, Value = count });
                }

                players.Add(new PlayerState
                {
                    Seat = seat,
                    Name = player.Name,
                    Life = player.Life,
                    MaxHealth = player.MaxHealth,
                    DeckCount = core.ZoneManager.GetCards(player, Zone.Deck)?.Count ?? 0,
                    HandCount = UsableHand(core, player).Count, // S3b 口径：剔除施放中（五处同源）
                    IsAI = player.IsAI,
                    FatigueCount = player.FatigueCount,
                    LandCap = core.ElementPool.GetLandCap(player),
                    ElementBank = bank.ToArray(),
                    GraveyardCount = core.ZoneManager.GetCards(player, Zone.Graveyard)?.Count ?? 0, // 阵亡档案张数（D7 复义；含无原格的地牌阵亡）
                    ExileCount = core.ZoneManager.GetCards(player, Zone.Exile)?.Count ?? 0,
                    Counters = ToSortedCounters(player),
                    // HeroSkillEffectIndex 已随 2026-12-25 定稿版移除角色技能系统删除（协议 v22）
                });
            }
            return players.ToArray();
        }

        private static CardHandInfo[] BuildHands(GameCore core, int viewerSeat, bool fullInfo)
        {
            var hands = new System.Collections.Generic.List<CardHandInfo>(2);
            foreach (var seat in new[] { 0, 1 })
            {
                var player = NetEntityDirectory.SeatToPlayer(core, seat);
                if (player == null) continue;

                var hand = UsableHand(core, player); // S3b 口径：剔除施放中（Count 与 OwnRuntimeIds 同源）
                var info = new CardHandInfo
                {
                    Seat = seat,
                    Count = hand.Count,
                    OwnRuntimeIds = seat == viewerSeat || fullInfo
                        ? hand.Select(c => c.RuntimeId).ToArray()
                        : Array.Empty<uint>(),
                };
                hands.Add(info);
            }
            return hands.ToArray();
        }

        // 等待栈和已弹出的执行记录用同一投影，均按外层到内层传输。
        private static StackItemDTO[] BuildStack(System.Collections.Generic.IReadOnlyList<EffectInstance> contents)
        {
            if (contents == null || contents.Count == 0) return Array.Empty<StackItemDTO>();

            // 栈顶在数组尾（LIFO 结算）——按下标原序传输，客户端取末尾即栈顶
            return contents.Select(instance => new StackItemDTO
            {
                Source = NetEntityMapper.FromEntity(instance.Source),
                IsCardCast = instance.IsCardCast,
                EffectId = instance.Definition?.Id,
                ModeIndex = instance.ModeIndex,
                Targets = instance.Targets?.Select(NetEntityMapper.FromEntity).ToArray() ?? Array.Empty<NetEntityRef>(),
                // 参照选位（步5 协议 v10 §3.3）：分角色随栈条目传输（与 Targets 分离，按 SpecKey 对齐）
                References = instance.Refs != null && instance.Refs.Count > 0
                    ? instance.Refs.Select(NetEntityMapper.FromEntity).ToArray()
                    : null,
                ActivationSpeed = instance.DeclaredSpeed,
                ProcessingSpeed = instance.ProcessingSpeed,
                ControllerSeat = NetEntityMapper.SeatOf(instance.Controller),
                StackObjectType = (int)instance.Type,
            }).ToArray();
        }

        private static NetZoneCards BuildZone(GameCore core, int seat, Player player, Zone zone, BoardState board)
        {
            // viewer/fullInfo 手牌区走 S3b 口径（剔除施放中——与 HandCount/OwnRuntimeIds 同源）；
            // 公开区照实全量（施放中卡不在公开区，无需过滤）
            var cards = zone == Zone.Hand
                ? UsableHand(core, player)
                : core.ZoneManager.GetCards(player, zone) ?? new System.Collections.Generic.List<Card>();
            var states = cards.Select(ToSortedCardState).ToArray();

            // v19 盘面区带绝对坐标：Battlefield（单位（场地卡已随 2026-12-03 移除））与
            // ElementPool（地牌色格）按 BoardState 真值覆盖；TryGetCell 未命中保持 -1
            //（未落格/容量外），客户端走 fallback。手牌/墓地/除外等非盘面区天然不命中。
            if (board != null && (zone == Zone.Battlefield || zone == Zone.ElementPool))
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    if (cards[i] == null || states[i] == null) continue;
                    if (board.TryGetCell(cards[i], out int cx, out int cz))
                    {
                        states[i].CellX = cx;
                        states[i].CellZ = cz;
                    }
                }
            }
            // 阵亡档案（2026-12-26 D7）：阵亡原格走 CellX/CellZ（绝对坐标，客户端按 ViewerSeat 镜像）——
            // 只有持原格的阵亡记录才写（元素池地牌阵亡无原格保持 -1）。点格 Information 与残骸按此还原格位。
            else if (zone == Zone.Graveyard)
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    if (cards[i] == null || states[i] == null) continue;
                    if (Attribute.DeathArchive.TryGetDeathCell(cards[i], out int dx, out int dz))
                    {
                        states[i].CellX = dx;
                        states[i].CellZ = dz;
                    }
                }
            }

            // 地牌权威态在 PooledCard 包装（锁色/横置不在卡字段上）：按包装覆盖——
            // 否则网络端恒显「未锁色」且横置态丢失（2026-09-30 联机修复同位；2026-10-11 锁色化）
            if (zone == Zone.ElementPool && core.ElementPool != null)
            {
                var pooled = core.ElementPool.GetPooledCards(player);
                if (pooled != null)
                {
                    foreach (var s in states)
                    {
                        var wrap = pooled.FirstOrDefault(pc => pc?.SourceCard != null
                                                               && pc.SourceCard.RuntimeId == s.RuntimeId);
                        if (wrap == null) continue;
                        s.LockedColor = (int)wrap.LockedColor;
                        s.IsTapped = wrap.IsTapped;
                    }
                }
            }

            return new NetZoneCards
            {
                Seat = seat,
                Zone = (int)zone,
                Cards = states,
            };
        }

        /// <summary>玩家指示物投影（2026-10-10 角色参战遗留收口）：键排序保证字节稳定
        ///（同 ToSortedCardState 口径；空=空数组同卡侧 FromCard）。</summary>
        private static CounterEntryDTO[] ToSortedCounters(Player player)
        {
            if (player._counters == null || player._counters.Count == 0)
                return Array.Empty<CounterEntryDTO>();
            return player._counters
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new CounterEntryDTO { Key = kv.Key, Value = kv.Value })
                .ToArray();
        }

        /// <summary>FromCard + Counters 键排序（字典迭代序不定，排序保证同状态字节稳定）。</summary>
        private static SerializableRuntimeCardState ToSortedCardState(Card card)
        {
            var dto = SerializableRuntimeCardState.FromCard(card);
            if (dto.Counters != null && dto.Counters.Length > 1)
                dto.Counters = dto.Counters.OrderBy(c => c.Key, StringComparer.Ordinal).ToArray();
            return dto;
        }

        /// <summary>隐藏区中被展示的卡（双方手牌+牌库过滤 Exposed 指示物；恒全量——信息轴 2026-10-02）。</summary>
        private static NetZoneCards[] BuildRevealedZoneCards(GameCore core)
        {
            var revealed = new System.Collections.Generic.List<NetZoneCards>();
            foreach (var seat in new[] { 0, 1 })
            {
                var player = NetEntityDirectory.SeatToPlayer(core, seat);
                if (player == null) continue;

                foreach (var zone in new[] { Zone.Hand, Zone.Deck })
                {
                    var exposed = Attribute.RevealRules.GetExposedCards(core.ZoneManager, player, zone);
                    if (exposed.Count == 0) continue;
                    revealed.Add(new NetZoneCards
                    {
                        Seat = seat,
                        Zone = (int)zone,
                        Cards = exposed.Select(ToSortedCardState).ToArray(),
                    });
                }
            }
            return revealed.ToArray();
        }
    }
}
