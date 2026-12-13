using System;
using System.Collections.Generic;
using System.Linq;


namespace CardCore
{
    /// <summary>
    /// 状态动作检查器接口
    /// </summary>
    public interface ISBAChecker
    {
        /// <summary>
        /// 检查并添加状态动作
        /// </summary>
        void Check(StateBasedActions sba, GameCore gameCore);
    }

    /// <summary>
    /// 玩家生命值归零检查器
    /// </summary>
    public class ZeroLifeChecker : ISBAChecker
    {
        public void Check(StateBasedActions sba, GameCore gameCore)
        {
            // 宣判排除（2026-09-15 角色亡语定案）：RoleDeathEvent 已发的玩家不再检出——
            // 否则 Life 恒 ≤0 会让每个后续轮重开 SBA 窗口、重发死亡事件
            if (gameCore.Player1.Life <= 0 && !sba.IsProclaimed(gameCore.Player1))
            {
                sba.AddAction(new SBAActionRecord
                {
                    Type = SBAActionType.ZeroLife,
                    AffectedEntity = gameCore.Player1
                });
            }
            if (gameCore.Player2.Life <= 0 && !sba.IsProclaimed(gameCore.Player2))
            {
                sba.AddAction(new SBAActionRecord
                {
                    Type = SBAActionType.ZeroLife,
                    AffectedEntity = gameCore.Player2
                });
            }
        }
    }

    /// <summary>
    /// 单位防御力归零检查器
    /// </summary>
    public class ZeroToughnessChecker : ISBAChecker
    {
        // 取证开关 TIDE_DEBUG_SBA：进程内读一次（2026-12-13，原每次检出都读环境变量）——开关是给人事先设的，
        // 域重载后才生效。
        private static readonly bool DebugSbaEnabled
            = System.Environment.GetEnvironmentVariable("TIDE_DEBUG_SBA") == "1";

        public void Check(StateBasedActions sba, GameCore gameCore)
        {
            foreach (var player in new[] { gameCore.Player1, gameCore.Player2 })
            {
                var battlefield = gameCore.ZoneManager.GetCards(player, Zone.Battlefield);
                foreach (var card in battlefield)
                {
                    // 两类捕获：① 战场尸体（已标死但未离场——伤害致死路径只标死，送墓靠本检查器）；
                    // ② 活着但按层引擎计算的当前防御 ≤ 0（减益致死）。
                    // 2026-10-02 三类卡型定案：生命死亡管线只对活体单位（生物）生效——
                    // 结界（无生命单位）的耐久归零走 CounterRules.LoseDurability 直毁（Smashed），不进本检查器。
                    if (card.IsLivingUnit() && (!card.IsAlive ||
                        (card.IsAlive && gameCore.LayerEngine.CalculateToughness(card) <= 0)))
                    {
                        // 取证探针（TIDE_DEBUG_SBA=1）：入场即死类问题看「alive/防御/区域」三项即可定位
                        //（2026-11-15 绿套回收→重打小精灵「防御归零」即由 alive=False 查出）。
                        if (DebugSbaEnabled)
                            System.Console.WriteLine($"[dbg-sba] {card.ID} {(card as CardWrapper)?.GetData()?.CardName} zone={card.GetZone()} alive={card.IsAlive} tough={gameCore.LayerEngine.CalculateToughness(card)}");
                        sba.AddAction(new SBAActionRecord
                        {
                            Type = SBAActionType.ZeroToughness,
                            AffectedEntity = card
                        });
                    }
                }
            }
        }
    }

    /// <summary>
    /// 区域变更检查器：侦测卡牌迁移。
    /// ZoneManager.MoveCard 本身不发布事件，故由此 SBA 统一补发 CardZoneChangeEvent，
    /// 使「离开/进入区域」类触发式得以观察区域变化。
    ///
    /// 快照口径（2026-12-13 改造：一回合一次全量，其余按变更记录增量）：
    /// - 全量扫描：每回合的首次检查（回合号变化）、以及 <see cref="RequestFullScan"/> 之后（GameCore.Reset→
    ///   ClearHistory）做一次——重建全局面板并与基线逐卡对比，是增量路径的兜底。
    /// - 增量检查：其余检查只核对 ZoneContainer 变更记录里的卡（Move/Add/Remove/Clear 各写口登记）。每次行动
    ///   会触发很多遍检查，旧实现每遍都拷贝双方全部区域列表并重建字典；现在没有移牌的检查是零成本。
    /// - 与旧全量扫描逐值等价：记录只回答「哪些卡可能变过」，这些卡的现所在仍按旧扫描同一条规则现查
    ///   （先玩家 1 全部区域、后玩家 2，区域按枚举序；卡同时挂在多个区域时首见位置定序、末见区域定值）；
    ///   没被记录过的卡成员未变、不可能产生记录。消失的卡静默出基线、首次见到的卡只建基线——均沿旧口径。
    /// </summary>
    public class ZoneChangeChecker : ISBAChecker
    {
        private static readonly Zone[] AllZones = (Zone[])Enum.GetValues(typeof(Zone));

        // 上一次检查时每张卡的所在（控制者, 区域）。首次见到的卡仅建立基线，不触发事件。
        private readonly Dictionary<Card, (Player owner, Zone zone)> _lastSeen
            = new Dictionary<Card, (Player owner, Zone zone)>();

        private int _fullScanTurn = -1;      // 上次全量扫描时的回合号（不同 = 本回合还没扫过）
        private bool _fullScanPending = true; // Reset/重置后置真：下一次检查做全量

        // 增量检查的复用缓冲（零稳态分配）
        private readonly List<Card> _touched = new List<Card>();
        private readonly List<Located> _located = new List<Located>();
        private static readonly Comparison<Located> LocatedOrder = CompareLocated;

        /// <summary>一张被记录的卡现所在：排序键 = 旧扫描序里的首见位置，值 = 末见所在。</summary>
        private struct Located
        {
            public Card Card;
            public int PlayerIndex;
            public int ZoneIndex;
            public int Order;      // 首见位置的区域内下标（定序用）
            public Player Owner;   // 末见所在
            public Zone Zone;
        }

        private static int CompareLocated(Located a, Located b)
        {
            if (a.PlayerIndex != b.PlayerIndex) return a.PlayerIndex.CompareTo(b.PlayerIndex);
            if (a.ZoneIndex != b.ZoneIndex) return a.ZoneIndex.CompareTo(b.ZoneIndex);
            return a.Order.CompareTo(b.Order);
        }

        /// <summary>要求下一次检查做全量扫描（StateBasedActions.ClearHistory 调——新局/夹具重置后重建基线）。</summary>
        public void RequestFullScan()
        {
            _fullScanPending = true;
        }

        public void Check(StateBasedActions sba, GameCore gameCore)
        {
            if (gameCore?.TurnEngine == null) return;
            int turn = gameCore.TurnEngine.TurnNumber;
            if (_fullScanPending || turn != _fullScanTurn)
            {
                _fullScanPending = false;
                _fullScanTurn = turn;
                CheckFullScan(sba, gameCore);
                return;
            }
            CheckIncremental(sba, gameCore);
        }

        /// <summary>全量扫描（旧实现原样）：重建全局面板 → 与基线逐卡对比 → 基线整体替换 → 丢弃全部变更记录。</summary>
        private void CheckFullScan(StateBasedActions sba, GameCore gameCore)
        {
            var current = new Dictionary<Card, (Player owner, Zone zone)>();
            ZoneContainer first = null, second = null;
            foreach (var player in new[] { gameCore.Player1, gameCore.Player2 })
            {
                if (player == null) continue;
                foreach (var zone in AllZones)
                {
                    foreach (var card in gameCore.ZoneManager.GetCards(player, zone))
                        current[card] = (player, zone);
                }
                var container = gameCore.ZoneManager.GetZoneContainer(player);
                if (first == null) first = container; else second = container;
            }

            foreach (var kv in current)
            {
                if (_lastSeen.TryGetValue(kv.Key, out var prev) &&
                    (prev.zone != kv.Value.zone || prev.owner != kv.Value.owner))
                {
                    sba.AddAction(new SBAActionRecord
                    {
                        Type = SBAActionType.ZoneChange,
                        AffectedEntity = kv.Key,
                        OldValue = prev.zone,
                        NewValue = kv.Value.zone
                    });
                }
            }

            _lastSeen.Clear();
            foreach (var kv in current)
                _lastSeen[kv.Key] = kv.Value;

            // 基线已整体重建，变更记录才作废——中途异常时记录原样保留
            first?.DropTouched(int.MaxValue);
            second?.DropTouched(int.MaxValue);
        }

        /// <summary>增量检查：只核对自上次检查以来被变更记录点名的卡。</summary>
        private void CheckIncremental(StateBasedActions sba, GameCore gameCore)
        {
            var p1 = gameCore.Player1;
            var p2 = gameCore.Player2;
            var c1 = p1 != null ? gameCore.ZoneManager.GetZoneContainer(p1) : null;
            var c2 = p2 != null ? gameCore.ZoneManager.GetZoneContainer(p2) : null;
            int n1 = c1 != null ? c1.TouchedCount : 0;
            int n2 = c2 != null ? c2.TouchedCount : 0;

            _touched.Clear();
            for (int i = 0; i < n1; i++) AddUnique(c1.GetTouched(i));
            for (int i = 0; i < n2; i++) AddUnique(c2.GetTouched(i));

            if (_touched.Count > 0)
            {
                _located.Clear();
                for (int i = 0; i < _touched.Count; i++)
                {
                    var card = _touched[i];
                    var hit = Locate(card, c1, c2);
                    if (hit.Card != null) _located.Add(hit);
                }
                _located.Sort(LocatedOrder);

                for (int i = 0; i < _located.Count; i++)
                {
                    var hit = _located[i];
                    bool seen = _lastSeen.TryGetValue(hit.Card, out var prev);
                    if (seen && (prev.zone != hit.Zone || prev.owner != hit.Owner))
                    {
                        sba.AddAction(new SBAActionRecord
                        {
                            Type = SBAActionType.ZoneChange,
                            AffectedEntity = hit.Card,
                            OldValue = prev.zone,
                            NewValue = hit.Zone
                        });
                    }
                    _lastSeen[hit.Card] = (hit.Owner, hit.Zone);
                }
                // 被记录、但现已不在任何区域的卡（移出后未再落位）：静默出基线，不发事件（旧口径）
                for (int i = 0; i < _touched.Count; i++)
                {
                    var card = _touched[i];
                    if (!InList(_located, card)) _lastSeen.Remove(card);
                }
            }

            // 基线已前移、记录已入账，才丢弃变更记录——中途异常时记录原样保留，下次检查重算
            c1?.DropTouched(n1);
            c2?.DropTouched(n2);
        }

        private void AddUnique(Card card)
        {
            if (card != null && !_touched.Contains(card)) _touched.Add(card);
        }

        /// <summary>按旧全量扫描同一条规则找卡现所在（玩家 1 全部区域 → 玩家 2 全部区域，区域按枚举序）。</summary>
        private static Located Locate(Card card, ZoneContainer c1, ZoneContainer c2)
        {
            var result = default(Located);
            result.Card = card;
            bool found = false;
            for (int pass = 0; pass < 2; pass++)
            {
                var container = pass == 0 ? c1 : c2;
                if (container == null) continue;
                var owner = container.Owner;
                for (int z = 0; z < AllZones.Length; z++)
                {
                    int index = container.IndexOfCard(AllZones[z], card);
                    if (index < 0) continue;
                    if (!found)
                    {
                        found = true;
                        result.PlayerIndex = pass;
                        result.ZoneIndex = z;
                        result.Order = index;
                    }
                    result.Owner = owner;
                    result.Zone = AllZones[z];
                }
            }
            return found ? result : default(Located);
        }

        private static bool InList(List<Located> list, Card card)
        {
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i].Card, card)) return true;
            return false;
        }
    }

    /// <summary>
    /// 文本变更检查器。
    /// 当前 Card 数据模型不含规则文本/可变文本字段，无可对比的文本源，故为有意的空实现，
    /// 也不在 GameCore 注册。待模型引入文本字段后再补实现。
    /// </summary>
    public class TextChangeChecker : ISBAChecker
    {
        public void Check(StateBasedActions sba, GameCore gameCore)
        {
        }
    }

    // 特征变更检查器（±1/+1 成对湮灭，MTG 704.5q）2026-10-13 用户裁定删除——湮灭会丢失效果来源，
    // 两类计数层允许混挂（AddPlusOne/AddMinusOne 表行 2026-11-02 已删——计数器表示保留但无产生口；
    // 枚举位随 2026-10-30 枚举收拢删除）。
}
