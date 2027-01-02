using System;
using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;

namespace GameBoard
{
    /// <summary>规则档位：Tactical = 故事模式（落差参与距离）/ Flat = P2P（完全平面）</summary>
    public enum BoardRulesMode
    {
        Tactical,
        Flat,
    }

    /// <summary>权威棋盘占用与格位。四排单位格连续，角色固定。移动后按新格重算光环和攻击距离。</summary>
    public class BoardState : IDisposable
    {
        /// <summary>默认攻击距离（平地 2 格 / 落差 1 的 1 格——两组设计示例都恰好取等）</summary>
        public const int DefaultAttackRange = 1;

        public BoardRulesMode Mode { get; set; } = BoardRulesMode.Flat;

        /// <summary>拼合后的整场地形（表现 + 战棋预留数据源）</summary>
        public ComposedField Field { get; }

        private readonly GameCore _core;
        private readonly Player _p1; // 布局归属 0（下半场）
        private readonly Player _p2; // 布局归属 1（上半场）

        // 占用索引：单写入口（Resync），双向成对维护
        private readonly Dictionary<int, Card> _occupant = new Dictionary<int, Card>(); // cellIndex -> 卡（单位/地牌色组首张）
        private readonly Dictionary<Card, int> _cellOf = new Dictionary<Card, int>();   // 反向（地牌同色组共享同格）

        // 落位钉子（2026-10-06 教学直入）：卡 → 指定格 index。Resync 时带钉卡优先占钉格
        // （钉格须属其所在区的格集，否则按无钉顺延），其余卡先回上轮格（位置粘滞）再填空。
        // 卡离场（不再落格）钉子在 Resync 尾自动清除。
        private readonly Dictionary<Card, int> _pinnedCells = new Dictionary<Card, int>();
        //
        // 施放占格已退役（S3b 收口 2026-11-05 定案「栈没有实体」）：施放中的卡**不再投影到
        // 单位区格**——BoardState 只落战场真单位/地牌；施放卡的对局呈现走链列表
        //（BattleViewData.CastingCards 从栈来、X/Z=-1 悬浮语义）与 StackLines 链 UI。
        // 旧 _castingCellOf/_castingOccupant/PlaceCasting/TryGetCastingCell/IsCasting 随之删除
        //（CardAt 不再合并施放卡——出牌选格不再为施放卡让格）。

        private bool _autoResync;
        private readonly List<IDisposable> _subscriptions = new List<IDisposable>();

        // 在役棋盘登记（阵亡档案按 GameCore 找宿主：DeathArchive.TryRevive / Revivable 过滤用）。
        // 只做静态查找，不参与规则真源；Dispose 注销；同一 core 多棋盘取最近构造者。
        private static readonly List<BoardState> _instances = new List<BoardState>();

        /// <summary>按对局核心找宿主棋盘（最近构造的在役实例；未装配=null）。</summary>
        public static BoardState FindForGame(GameCore core)
        {
            if (core == null) return null;
            for (int i = _instances.Count - 1; i >= 0; i--)
                if (ReferenceEquals(_instances[i]._core, core)) return _instances[i];
            return null;
        }

        public BoardState(GameCore core, Player p1, Player p2,
            HalfFieldData half1 = null, HalfFieldData half2 = null)
        {
            _core = core;
            _p1 = p1;
            _p2 = p2;
            Field = ComposedField.Compose(half1, half2);
            _instances.Add(this);
        }

        // ======================================== 重建（重连即重建） ========================================

        /// <summary>
        /// 从核心区域列表重建全部占用（幂等、确定性——同状态必得同布局）。
        /// 战场列表 → 己方单位区格序 钉优先→上轮格粘滞→first-free；元素池列表 → 地牌行格序。
        /// 容量外（控制权迁移等边缘）不落格、不抛错。
        /// </summary>
        public void Resync()
        {
            // 上一轮落位快照（位置粘滞用）：先留档再清表——无钉单位优先回自己上轮的格
            var prevCells = _cellOf.Count > 0 ? new Dictionary<Card, int>(_cellOf) : null;
            // 阵亡档案（D7）：清上一轮落格提示——死亡瞬间的定格在 DeathArchive.CaptureDeath（先于离场事件），
            // 本处只维护「当前在单位格」的只读镜像，不碰档案原格。
            if (_cellOf.Count > 0)
                foreach (var prevCard in _cellOf.Keys)
                    DeathArchive.SetBoardCell(prevCard, DeathArchive.NoCell, DeathArchive.NoCell);

            _occupant.Clear();
            _cellOf.Clear();

            // 跨中线驻留（2026-12-25 定稿版）：先分 P1 再分 P2——后者以前者已占格为「外方占用」避让；
            // P1 先避让 P2 的钉格（P2 钉子可能是上回合跨线站住的格，须保留）。
            var p2Pins = new HashSet<int>();
            foreach (var c in SafeGetCards(_p2, Zone.Battlefield) ?? new List<Card>())
                if (c != null && _pinnedCells.TryGetValue(c, out int pi)) p2Pins.Add(pi);
            AssignCells(_p1, Zone.Battlefield, BoardLayout.UnitCells(0), prevCells, p2Pins);
            var foreign = new HashSet<int>(_occupant.Keys);
            AssignCells(_p2, Zone.Battlefield, BoardLayout.UnitCells(1), prevCells, foreign);
            AssignCells(_p1, Zone.ElementPool, BoardLayout.LandCells(0));
            AssignCells(_p2, Zone.ElementPool, BoardLayout.LandCells(1));
            // 阵亡档案（D7）：把本轮单位格落位镜像到卡上（死亡瞬间定格原格用；元素池地牌不登记=无原格）
            foreach (var player in new[] { _p1, _p2 })
            {
                var onBoard = SafeGetCards(player, Zone.Battlefield);
                if (onBoard == null) continue;
                foreach (var bc in onBoard)
                    if (bc != null && _cellOf.TryGetValue(bc, out int bci) && cellOfUnit(bci))
                        DeathArchive.SetBoardCell(bc, bci % BoardMath.Width, bci / BoardMath.Width);
            }

            // 施放占格投影已退役（S3b 收口 2026-11-05）：Resync 不再把施放卡落单位区格

            // 落位钉子清理：**已离场**（卡自身 Zone 已非 战场/手牌/牌库）的卡钉子不保留。
            // 判据按卡 Zone 字段、非本轮 _cellOf（v19 联机落格权威化修正）：声明期即钉的卡
            //（出牌选格后尚未入场——S3b 后卡留手牌，牌库顶施放同理，入场发生在 cast 结算）
            // 不落格但仍在局，钉子必须活到入场 Resync 才能钉优先生效；旧判据（不在 _cellOf
            // 即清）会在每次 Resync 尾部把声明期钉子洗掉（回退 first-free）。已离场回的卡钉子保留
            //（重打出落旧格=粘滞语义）；墓/除外/无区=离场，清。
            if (_pinnedCells.Count > 0)
            {
                var stale = new List<Card>();
                foreach (var card in _pinnedCells.Keys)
                {
                    var z = card.GetZone();
                    if (z != Zone.Battlefield && z != Zone.Hand && z != Zone.Deck) stale.Add(card);
                }
                foreach (var card in stale) _pinnedCells.Remove(card);
            }
        }

        private void AssignCells(Player player, Zone zone, IReadOnlyList<(int x, int z)> cells,
            Dictionary<Card, int> prev = null, HashSet<int> foreignOccupied = null)
        {
            // 地牌走按色叠格（2026-10-14 定案：同色叠一格，颜色按首现序占格）——独立路径
            if (zone == Zone.ElementPool) { AssignLandCells(player, cells); return; }

            var cards = SafeGetCards(player, zone);
            if (cards == null) return;

            // 2026-12-03 场地概念移除：战场卡全部走单位区分配（不再有场地卡摘出/固定落格）。
            // 落位钉子优先：本批带合法钉的卡占住钉格；其余卡先回自己上轮的格（位置粘滞，
            // 2026-10-16 死亡不挪位：同批死亡/离场只让出自己的格，其余单位不再顺移补空），
            // 回不上（新入场/格被钉占/换半场）才按列表序填剩余空格。
            // 可驻留格域（2026-12-25 定稿版）：双方单位格全部可驻留——生物可跨过中线占据敌方部署空位；
            // 钉子/粘滞可落任一侧单位格，first-free 兜底仍只填己方格（召唤仅限己方空位）。
            var cellIndex = new HashSet<int>();
            foreach (var c in BoardLayout.UnitCells(0)) cellIndex.Add(BoardMath.Index(c.x, c.z));
            foreach (var c in BoardLayout.UnitCells(1)) cellIndex.Add(BoardMath.Index(c.x, c.z));

            var pinned = new Dictionary<int, Card>(); // cellIdx -> 卡（同批先到先得）
            var unpinned = new List<Card>();
            foreach (var card in cards)
            {
                if (_pinnedCells.TryGetValue(card, out int idx)
                    && cellIndex.Contains(idx) && !pinned.ContainsKey(idx)
                    && (foreignOccupied == null || !foreignOccupied.Contains(idx)))
                    pinned[idx] = card;
                else
                    unpinned.Add(card);
            }

            var usage = foreignOccupied != null ? new HashSet<int>(foreignOccupied) : new HashSet<int>();
            foreach (var k in pinned.Keys) usage.Add(k);
            // 阵亡档案复活回原格（D7）：持阵亡原格的卡（Graveyard→Battlefield 归来）优先回原格——
            // 仅当原格是单位格且本轮尚未被占（原格当前必须为空）。未获原格的卡照常走粘滞/first-free；
            // 落位成功的卡在下方统一清档（离档=不再是阵亡档案）。
            var origPlaced = new HashSet<Card>();
            foreach (var card in unpinned)
            {
                if (!DeathArchive.TryGetDeathCell(card, out int ox, out int oz)) continue;
                int oidx = BoardMath.Index(ox, oz);
                if (!cellIndex.Contains(oidx) || usage.Contains(oidx)) continue;
                usage.Add(oidx);
                _occupant[oidx] = card;
                _cellOf[card] = oidx;
                origPlaced.Add(card);
            }
            // 两轮分配：先回座（位置粘滞），后 first-free——新入场者不挤已就座者
            var reseated = new HashSet<Card>();
            foreach (var card in unpinned)
            {
                if (origPlaced.Contains(card)) continue;
                if (prev != null && prev.TryGetValue(card, out int old)
                    && cellIndex.Contains(old) && !usage.Contains(old))
                {
                    usage.Add(old);
                    _occupant[old] = card;
                    _cellOf[card] = old;
                    reseated.Add(card);
                }
            }
            foreach (var card in unpinned)
            {
                if (reseated.Contains(card)) continue;
                int placed = -1;
                foreach (var c in cells)
                {
                    int idx = BoardMath.Index(c.x, c.z);
                    if (!usage.Contains(idx)) { placed = idx; break; }
                }
                if (placed < 0)
                {
                    // 2026-10-21 段零召唤物无视觉取证：容量外不落格原口径静默——埋点显形
                    TideLog.Warn($"[BoardState] {card?.ID} 容量外未落格（本区格数={cells.Count} 已占={usage.Count}）");
                    break;
                }
                usage.Add(placed);
                _occupant[placed] = card;
                _cellOf[card] = placed;
            }
            foreach (var kv in pinned)
            {
                _occupant[kv.Key] = kv.Value;
                _cellOf[kv.Value] = kv.Key;
            }
            // 落位即离档：本批已在战场的卡清掉阵亡档案身份（原格信息不再保留；再次死亡重新定格）。
            foreach (var placedCard in _cellOf.Keys) DeathArchive.ClearRecord(placedCard);
        }

        /// <summary>格 index 是否单位格（双方单位区；地牌行不登记原格）。</summary>
        private static bool cellOfUnit(int idx)
            => BoardLayout.RoleOf(idx % BoardMath.Width, idx / BoardMath.Width) == CellRole.Unit;

        /// <summary>地牌固定元素格（2026-10-14 晚定案·2026-10-28 元素缩编）：第 i 格元素身份=
        /// BoardLayout.LandCellElementOrder[i]（红蓝绿——2026-12-23 D1 灰格整删）——颜色直接落自己的格（同色全部叠进同一格）。
        /// 无锁色映射的异常卡回落序首格（LandCellOfElement 防御口径）。旧「首现序占格+地牌钉优先」随定案退役：固定映射天然稳定
        ///（Resync 幂等），_pinnedCells 只剩单位格路径消费。
        /// 旧「每格两层叠放」（2026-10-09）更早已退役：IsStackedLand/_stackOccupant 已删。</summary>
        private void AssignLandCells(Player player, IReadOnlyList<(int x, int z)> cells)
        {
            var cards = SafeGetCards(player, Zone.ElementPool);
            if (cards == null) return;

            // 锁色映射（池包装权威，卡上无地牌字段）：SourceCard -> LockedColor
            var lockedOf = new Dictionary<Card, ManaType>();
            var pooled = _core?.ElementPool?.GetPooledCards(player);
            if (pooled != null)
                foreach (var pc in pooled)
                    if (pc?.SourceCard != null) lockedOf[pc.SourceCard] = pc.LockedColor;

            // 按色分组（无锁色映射的异常卡按灰聚拢）→ 各落自己的固定元素格（BoardLayout 单源）
            int pIdx = PlayerIndex(player);
            var byColor = new Dictionary<ManaType, List<Card>>();
            foreach (var card in cards)
            {
                if (card == null) continue;
                var color = lockedOf.TryGetValue(card, out var locked) ? locked : ManaType.Gray;
                if (!byColor.TryGetValue(color, out var list))
                {
                    list = new List<Card>();
                    byColor[color] = list;
                }
                list.Add(card);
            }
            foreach (var kv in byColor)
            {
                var cell = BoardLayout.LandCellOfElement(pIdx, kv.Key);
                if (cell.x < 0) break; // 地牌行格集为空（防御）
                int idx = BoardMath.Index(cell.x, cell.z);
                _occupant[idx] = kv.Value[0];
                foreach (var card in kv.Value) _cellOf[card] = idx;
            }
        }

        /// <summary>地牌落格预览（2026-10-14 箭头放地）：假想 newColor 此刻入池的落格——
        /// 固定元素格映射即答案（BoardLayout.LandCellOfElement 单源，与 AssignLandCells 同源恒一致），
        /// 供 UI 放地箭头高亮"该色将落的格"；正式落格仍以入池后 Resync 的 AssignLandCells 为准。</summary>
        public (int x, int z)? PreviewLandCell(Player player, ManaType newColor)
        {
            var cells = BoardLayout.LandCells(PlayerIndex(player));
            if (cells.Count == 0) return null;
            var cell = BoardLayout.LandCellOfElement(PlayerIndex(player), newColor);
            return cell.x < 0 ? null : ((int x, int z)?)cell;
        }

        // 场地格查询 FieldCardOf/FieldOccupied 已删（2026-12-03 场地概念移除）。

        /// <summary>教学落位钉子（2026-10-06 教学直入）：钉住一张卡的 Resync 落位格——
        /// 该卡之后每次重建优先回到钉格（须属其所在区格集，否则按无钉顺延）；卡离场钉子
        /// 自动清除。供 TutorialScenarioSeeder 预设场面、出牌选格（声明成功即钉）用。</summary>
        public void PinCard(Card card, int x, int z)
        {
            if (card == null || !BoardMath.InBounds(x, z)) return;
            if (TryGetCell(card, out int oldX, out int oldZ) && (oldX != x || oldZ != z))
                CardCore.Effects.ChargeSystem.OnDisplaced(_core, card);
            _pinnedCells[card] = BoardMath.Index(x, z);
            Resync();
            LinkAuraSystem.InvalidateCache(); // 钉格/移动不会换区，也必须立刻撤销已离开范围的授予。
        }

        /// <summary>
        /// 施放占格（2026-10-15 发动格拆除；S3b A 切源 2026-11-04：数据源改读栈）：
        // PlaceCasting（施放占格投影）已随 S3b 收口 2026-11-05 删除——施放卡不落单位区格；
        // CastingPlacements/AppendCasting 施放占格快照口同批退役（呈现层改读栈）。

        /// <summary>表现层不得抛错：玩家未注册区域容器时返回 null</summary>
        private List<Card> SafeGetCards(Player player, Zone zone)
        {
            if (_core?.ZoneManager == null || player == null) return null;
            try
            {
                return _core.ZoneManager.GetCards(player, zone);
            }
            catch (KeyNotFoundException)
            {
                return null;
            }
        }

        // ======================================== 查询（选择/表现层的映射 API） ========================================

        /// <summary>格上的卡：单位/地牌格返回占用者；无占用 = null
        ///（施放卡不占格——S3b 收口 2026-11-05：施放卡不再投影到单位区格）</summary>
        public Card CardAt(int x, int z)
        {
            if (!BoardMath.InBounds(x, z)) return null;
            return _occupant.TryGetValue(BoardMath.Index(x, z), out var card) ? card : null;
        }

        /// <summary>卡所在格（未落格 = false；战场/光环/距离口径均以本表为准）</summary>
        public bool TryGetCell(Card card, out int x, out int z)
        {
            x = z = -1;
            if (card == null || !_cellOf.TryGetValue(card, out int idx)) return false;
            x = idx % BoardMath.Width;
            z = idx / BoardMath.Width;
            return true;
        }

        // TryGetCastingCell/IsCasting（施放占格查询）已随 S3b 收口 2026-11-05 删除——
        // 施放卡无落格，邻接/战斗/呈现查询一律走 TryGetCell（恒 false 于施放卡）。

        /// <summary>玩家角色格坐标（核心不存坐标——这就是布局常量）</summary>
        public (int x, int z) CharacterCell(Player player) => BoardLayout.CharacterCell(PlayerIndex(player));

        public int PlayerIndex(Player player) => player == _p2 ? 1 : 0;

        /// <summary>作战距离只按格心坐标计算，视觉高度不参与。</summary>
        public int AttackDistance(int x1, int z1, int x2, int z2)
            => BoardMath.StepDistance(x1, z1, x2, z2);

        /// <summary>两张在场卡是否在攻击距离内（未落格 = false）</summary>
        public bool InAttackRange(Card a, Card b, int range = DefaultAttackRange)
        {
            if (!TryGetCell(a, out int ax, out int az) || !TryGetCell(b, out int bx, out int bz))
                return false;
            return AttackDistance(ax, az, bx, bz) <= range;
        }

        /// <summary>卡所在格的 6 邻格占用卡（通用邻接查询；未落格 = 空枚举）。
        /// 施放卡不落格（S3b 收口 2026-11-05）——CardAt 恒不返回施放卡，无需过滤。</summary>
        public IEnumerable<Card> Neighbors(Card card)
        {
            if (!TryGetCell(card, out int x, out int z)) yield break;
            foreach (BoardDirection dir in Enum.GetValues(typeof(BoardDirection)))
            {
                var (nx, nz) = BoardMath.Neighbor(x, z, dir);
                var neighbor = CardAt(nx, nz);
                if (neighbor != null && neighbor != card)
                    yield return neighbor;
            }
        }

        /// <summary>团结邻接计数（2026-11-16 用户口径）：**只数 6 邻格中的相邻己方生物，不包含自身**——
        /// 敌方生物、建筑、角色格、地牌格、非空地牌格一律不计；自身不计；未落格=0；六邻天然封顶 6。</summary>
        public int AdjacentOccupantCount(Card card)
        {
            if (!TryGetCell(card, out int x, out int z)) return 0;
            int count = 0;
            foreach (BoardDirection dir in Enum.GetValues(typeof(BoardDirection)))
            {
                var (nx, nz) = BoardMath.Neighbor(x, z, dir);
                if (!BoardMath.InBounds(nx, nz)) continue;
                var occupant = CardAt(nx, nz);
                if (occupant != null && occupant != card && occupant.IsAlive && occupant.IsLivingUnit()
                    && ReferenceEquals(occupant.GetController(), card.GetController()))
                    count++;
            }
            return count;
        }

        /// <summary>卡所在格左右同排（E/W 两向）邻格占用者（碾压 AdjacentResolver 接线用；
        /// 未落格 = 空枚举）。2026-11-09 碾压溅射域改版：占用者不限类别——生物/建筑照返，
        /// 邻格为角色格时返该方 Player（核心无角色卡实体，按格判归属）；地牌行与单位区
        /// 不同排，E/W 邻格天然不含地牌。</summary>
        public IEnumerable<Entity> FlankNeighbors(Card card)
        {
            if (!TryGetCell(card, out int x, out int z)) yield break;
            foreach (var occupant in FlankOccupants(x, z))
            {
                if (occupant is Card c && c == card) continue;
                yield return occupant;
            }
        }

        /// <summary>枚举角色格的真实六邻格。</summary>
        public IEnumerable<Entity> FlankNeighborsOfRole(Player player)
        {
            var (x, z) = CharacterCell(player);
            foreach (var occupant in FlankOccupants(x, z))
                yield return occupant;
        }

        /// <summary>左右邻格占用者单源（FlankNeighbors/FlankNeighborsOfRole 共用）：
        /// 角色格 → 该方 Player（按 CharacterCell 布局常量判归属）；其余格 → 格上卡（无占用不出）。</summary>
        private IEnumerable<Entity> FlankOccupants(int x, int z)
        {
            foreach (var dir in new[] { BoardDirection.E, BoardDirection.W })
            {
                var (nx, nz) = BoardMath.Neighbor(x, z, dir);
                if (!BoardMath.InBounds(nx, nz)) continue;
                if (BoardLayout.RoleOf(nx, nz) == CellRole.Character)
                {
                    if (_p1 != null && BoardLayout.CharacterCell(0) == (nx, nz)) yield return _p1;
                    else if (_p2 != null && BoardLayout.CharacterCell(1) == (nx, nz)) yield return _p2;
                    continue;
                }
                var neighbor = CardAt(nx, nz);
                if (neighbor != null)
                    yield return neighbor;
            }
        }

        // ======================================== 一致性自检（验证器用） ========================================

        /// <summary>占用双向索引是否成对一致、无悬挂（TestBoard 的核心断言之一；
        /// 地牌同色组多卡共享一格——正向表按格计，反向表每张卡都须指向有占用者的格。</summary>
        public bool IsConsistent()
        {
            foreach (var kv in _occupant)
            {
                if (!_cellOf.TryGetValue(kv.Value, out int idx) || idx != kv.Key) return false;
            }
            foreach (var kv in _cellOf)
            {
                if (!_occupant.ContainsKey(kv.Value)) return false;
            }
            return true;
        }

        // ======================================== 自动刷新（可选） ========================================

        /// <summary>
        /// 订阅核心事件自动 Resync（幂等全量重建，事件多刷无害）。
        /// 验证器/确定性断言场景不启用，手动调 Resync。
        /// </summary>
        public void EnableAutoResync()
        {
            if (_autoResync) return;
            _autoResync = true;

            void Hook<T>() where T : class, IGameEvent
            {
                Action<T> handler = _ => Resync();
                EventManager.Instance.Subscribe(handler);
                _subscriptions.Add(new Subscription<T>(handler));
            }

            Hook<CardPutToBattlefieldEvent>();
            Hook<CardLeaveBattlefieldEvent>(); // 战场离场（死亡/放逐/移区等）同步事件——容器层直发；
            // 2026-09-26 补钩（BattlefieldVerifier S2 发现）：漏钩时离场只能等 SBA 快照扫描
            // 补发 CardZoneChangeEvent 才追上，窗口期内棋盘留幽灵占用（HUD/碾压邻接过期）
            Hook<CardZoneChangeEvent>();
            // Enter/Leave Activation 已随 S3b 删发动区退役（2026-11-04）——
            // 施放中卡占格改由 StackAddEvent/StackResolutionEndEvent/Failed/ZoneChange 驱动
            Hook<StackAddEvent>();
            Hook<StackResolutionEndEvent>();
            Hook<CardActivationFailedEvent>();
            Hook<ElementPoolAddEvent>();
            // ElementPoolDepleteEvent 已删（2026-10-11 指示物/耗竭退役）——地牌离池改由
            // 摧毁/抹除 handler 发 CardDestroyEvent/CardMoveEvent，AutoResync 经常规钩子同步
            Hook<TokenCreatedEvent>();

            Resync();
        }

        public void Dispose()
        {
            _instances.Remove(this);
            foreach (var sub in _subscriptions) sub.Dispose();
            _subscriptions.Clear();
            _autoResync = false;
        }

        /// <summary>延迟 Unsubscribe 的小包装（存 handler 供释放）</summary>
        private sealed class Subscription<T> : IDisposable where T : class, IGameEvent
        {
            private readonly Action<T> _handler;
            public Subscription(Action<T> handler) => _handler = handler;
            public void Dispose() => EventManager.Instance.Unsubscribe(_handler);
        }
    }

    /// <summary>移动合法性与执行共用当前棋盘。主阶段耗一体移至任一相邻空单位格，钉格并刷新占用和局部光环。</summary>
    public static class MoveUnitRules
    {
        private static BoardState _board;

        /// <summary>宿主装配（AttachBoard 调；幂等换挂）。</summary>
        public static void Attach(BoardState board) => _board = board;

        /// <summary>当前装配的棋盘（未装配=null；召唤衍生物做聚集落格时读）。</summary>
        public static BoardState Current => _board;

        /// <summary>宿主卸载（DetachBoard 调——静态不清理会指向过期占用层，S5 口径）。</summary>
        public static void Detach() => _board = null;

        /// <summary>相邻的空单位格，含对方部署区。未落格、体力不足或行动被锁时无目的格。</summary>
        public static List<(int x, int z)> LegalDestinations(Card unit)
        {
            var result = new List<(int x, int z)>();
            var board = _board;
            if (board == null || unit == null || !unit.CanSpendStamina(StaminaRules.MoveCost)
                || CardCore.Effects.ChargeSystem.ActionLocked(unit)) return result;
            if (!board.TryGetCell(unit, out int ux, out int uz)) return result;
            foreach (var cell in AllUnitCells())
            {
                if (cell.x == ux && cell.z == uz) continue;         // 原地不可
                if (BoardMath.StepDistance(ux, uz, cell.x, cell.z) != 1) continue; // 相邻 1 格
                if (board.CardAt(cell.x, cell.z) != null) continue; // 占用真值
                result.Add((cell.x, cell.z));
            }
            return result;
        }

        /// <summary>
        /// 执行移动：终检（相邻 1 格 · 任一单位格 · 空格 · 非原地）后 PinCard（内含 Resync）。
        /// 通过返回 true；任何不合法返回 false 不动盘面。
        /// </summary>
        public static bool TryMove(Card unit, int x, int z)
        {
            var board = _board;
            if (board == null || unit == null || !BoardMath.InBounds(x, z)) return false;
            if (!board.TryGetCell(unit, out int ux, out int uz)) return false;      // 未落格不可移动
            if (ux == x && uz == z) return false;                   // 原地
            if (BoardMath.StepDistance(ux, uz, x, z) != 1) return false; // 相邻 1 格（含跨中线）
            if (!IsUnitCell(x, z)) return false;                    // 须为单位格（中线 HUD 行不可驻留）
            if (board.CardAt(x, z) != null) return false;           // 空格
            board.PinCard(unit, x, z);
            return true;
        }

        /// <summary>双方单位格全集（可驻留域）。</summary>
        private static IEnumerable<(int x, int z)> AllUnitCells()
        {
            foreach (var c in BoardLayout.UnitCells(0)) yield return c;
            foreach (var c in BoardLayout.UnitCells(1)) yield return c;
        }

        private static bool IsUnitCell(int x, int z)
            => BoardLayout.RoleOf(x, z) == CellRole.Unit;
    }
}
