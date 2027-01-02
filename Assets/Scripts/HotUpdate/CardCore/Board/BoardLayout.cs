using System.Collections.Generic;

namespace GameBoard
{
    /// <summary>格子语义角色</summary>
    public enum CellRole
    {
        /// <summary>边缘环（无玩法意义，视觉边框）</summary>
        Edge,

        /// <summary>单位区（随从/衍生物/建筑共用，每方近中线行 5 + 近己方行 5 = 10；与核心战场容量 10 对应，2026-12-04 原场地格并入）</summary>
        Unit,

        /// <summary>地牌行（每方 1×3：红蓝绿三色一元素一格——2026-12-23 D1：灰地格与万能展示格整删，
        /// 地牌不可锁灰、彩元素不再由地牌/万能格承载；见 LandCellElementOrder）。</summary>
        Land,

        /// <summary>卡组格</summary>
        Deck,

        // 墓地格（CellRole.Graveyard）已于 2026-12-25 定稿版随墓地区移除整删：原格位 (6,1)/(0,5)
        // 列入 NoTileAt 缺口（用户定案「删除，后续重新排布」——与 2026-12-23 D1 万能格同口径）。

        /// <summary>除外格</summary>
        Exile,

        /// <summary>角色格（玩家生命在棋盘上的可交互位置；指向玩家 = 指向此格）</summary>
        Character,

        // 场地格（Field）角色已删（2026-12-03 场地概念移除）；2026-12-04 复用：原场地格坐标
        // (1,2)/(6,4) 重新入册为**单位格**（CellRole.Unit）——单位区 9→10 的增量格。

        // 发动格（Activation·2026-10-15 拆除）/技能格（Skill·2026-10-16 撤销）/地牌上限格
        //（LandCap·2026-10-14 晚退役）三角色位退役——不再有任何格持有；枚举位已随
        // 2026-10-30 枚举收拢删除。

        /// <summary>旧视图保留值，逻辑棋盘不分配此类型。</summary>
        Middle,

        // 万能元素展示格（CellRole.Any，2026-10-29 P11 立）已于 2026-12-23 D1 整删：彩元素改产临时灰、
        // 不再有盘面展示位；原 (1,0)/(6,6) 列入 NoTileAt 缺口（用户定案「删除，后续重新排布」）。
        // 旧 CellRole.Extra（额外区格）更早随 P11 定案整删——Zone.Extra 区域本身保留。
    }

    /// <summary>四排相接的作战区，两边各 5×2 单位格，另有角色及后方资源格。</summary>
    public static class BoardLayout
    {
        public const int Width = BoardMath.Width;    // 7
        public const int Height = BoardMath.Height;  // 7

        // ---- P1 半场行（下半场=z0..z2 贴玩家；P2 = 对座镜像=上半场）----
        public const int P1UnitFarZ = 2;   // P1 单位区·近中线行（5 格 x1..x5——x1=原场地格复用、x6=除外格）
        public const int P1UnitNearZ = 1;  // P1 单位区·近己方行（5 格 x1..x5——x0=角色格、x6=缺口〔原墓地格〕）
        public const int P1LandZ = 0;      // P1 地牌行（贴己方边缘；2026-12-23 D1：x2..x4=红蓝绿三色、x6=卡组；x0/x1/x5=缺口〔原万能/灰地位〕）
        public const int P2UnitFarZ = 3;
        public const int P2UnitNearZ = 4;
        public const int P2LandZ = 5;
        // 兼容尚未迁移的战场显示层。没有任何格的角色为 Middle。
        public const int MiddleZ = -1;
        public const int MiddleStartX = 1;
        public const int MiddleCellCount = 0;

        /// <summary>所有非玩法孔位留空，无中线或跨侧补偿。</summary>
        public static bool NoTileAt(int x, int z) => !BoardMath.InBounds(x, z) || RoleOf(x, z) == CellRole.Edge;

        // ---- P1 特殊格（P2 = MirrorSeat 后逐一对应。
        // 地牌上限格 2026-10-14 晚退役；发动格 2026-10-15 拆除；技能格 2026-10-16 撤销；
        // 额外区格 2026-10-29 P11 整删（Zone.Extra 保留、无盘面入口），
        // 万能展示格改独立 Any 角色只做展示 ----
        public const int P1CharX = 0,   P1CharZ = 1;  // 角色格：左列中间（七格行独占 x0——六格行 x0 皆缺口）
        // P1FieldX/Z 已删（2026-12-03 场地概念移除）：原 (1,2)/(6,4) 2026-12-04 复用为单位格（见 UnitFarXStart=1）。
        public const int P1ExileX = 6,  P1ExileZ = 2; // 除外格：六格行尾（近中线行 x6——原墓地格 (6,1) 2026-12-25 删除为缺口）
        public const int P1DeckX = 6,   P1DeckZ = 0;  // 卡组格：地盘行尾（x6）
        // P1AnyX/P1AnyZ（万能元素展示格）已于 2026-12-23 D1 整删——见 CellRole 尾注与 NoTileAt。
        // 角色格邻接（2026-10-29 对座镜像重推导；2026-12-04 原场地格归位后口径）：奇行 (0,1)
        // 六邻圈内带 tile 的邻格=单位 (1,1) + 单位 (1,2)（原场地格复用）
        //（(0,0)/(1,0)/(0,2) 已收边缺口——(1,0) 2026-12-23 起为地牌行缺口）——「至少一个邻接单位格」约束成立（两格），
        // 几何扫描锚随本表。

        // 容量单源（2026-10-13）：单位格数直接引用 ZoneManager 的表驱动容量，消灭手工双写
        public static int UnitCellsPerPlayer => CardCore.ZoneManager.BattlefieldCapacityPerPlayer;
        public const int LandCellsPerPlayer = 3;  // 1×3 —— 红蓝绿三色一元素一格（x2..x4；2026-12-23 D1 灰格删除）
        public const int LandBandStartX = 2;      // 地牌色带起点（P1 半场；行首 x1/行尾 x5 为缺口、卡组 (6,0) 占行尾）

        /// <summary>地牌行固定元素序（玩家自身视角左→右）：红蓝绿（2026-12-23 D1：灰退出地牌锁色——
        /// 灰地被有色地严格支配，`ElementPool.GetLandColorChoices` 同步排除 Gray）——
        /// LandCells(player)[i] 的元素身份恒为本序第 i 位（引擎落格/UI 图标/悬停文案共用单源）。
        /// 彩元素（Any）不再有盘面位（万能展示格已删，Any 退役为无生产者）。</summary>
        public static readonly CardCore.ManaType[] LandCellElementOrder =
        {
            CardCore.ManaType.Red, CardCore.ManaType.Blue, CardCore.ManaType.Green,
        };

        /// <summary>固定元素格映射：元素 → 该玩家地牌行格（LandCellElementOrder 序）。
        /// 未知色/灰/彩回落序首（红格——防御口径；2026-12-23 起灰与彩都不是地牌锁色，正常不可达）。</summary>
        public static (int x, int z) LandCellOfElement(int player, CardCore.ManaType element)
        {
            var cells = LandCells(player);
            if (cells.Count == 0) return (-1, -1);
            int i = System.Array.IndexOf(LandCellElementOrder, element);
            if (i < 0 || i >= cells.Count) i = 0;
            return cells[i];
        }

        // AnyElementCell（万能元素展示格）已于 2026-12-23 D1 整删：彩元素改产临时灰、Any 退役为无生产者。

        // 场地格 FieldCell 已删（2026-12-03 场地概念移除）；原 (1,2)/(6,4) 2026-12-04 复用为单位格。

        // ---- 表（静态构造一次）----
        private static readonly CellRole[] _roles = new CellRole[Width * Height];
        private static readonly int[] _owners = new int[Width * Height]; // 0/1，-1 = 边缘/中线无归属

        static BoardLayout()
        {
            for (int i = 0; i < _roles.Length; i++)
            {
                _roles[i] = CellRole.Edge;
                _owners[i] = -1;
            }

            // P1 半场（归属 0），P2 半场由对座镜像生成（归属 1）——同列带对齐由构造保证
            SetSpecial(CellRole.Character, P1CharX, P1CharZ);
            // 原场地格 (1,2)/(6,4) 不设特殊角色——由 UnitFar 行循环（x1..x5）覆盖为单位格。
            SetSpecial(CellRole.Exile, P1ExileX, P1ExileZ);
            // 墓地格 SetSpecial 已随 2026-12-25 定稿版墓地区移除删除——(6,1)/(0,5) 为 NoTileAt 缺口
            SetSpecial(CellRole.Deck, P1DeckX, P1DeckZ);
            for (int x = UnitFarXStart; x <= UnitFarXEnd; x++)
                Set(CellRole.Unit, x, P1UnitFarZ, 0);
            for (int x = UnitNearXStart; x <= UnitNearXEnd; x++)
                Set(CellRole.Unit, x, P1UnitNearZ, 0);
            for (int x = LandBandStartX; x < LandBandStartX + LandCellsPerPlayer; x++)
                Set(CellRole.Land, x, P1LandZ, 0);

            // P2 = 对座镜像：把归属 0 的每个格子经 MirrorSeat 复制为归属 1
            for (int z = 0; z < Height; z++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = BoardMath.Index(x, z);
                    if (_owners[i] != 0) continue;
                    var (mx, mz) = MirrorSeat(x, z);
                    int mi = BoardMath.Index(mx, mz);
                    _roles[mi] = _roles[i];
                    _owners[mi] = 1;
                }
            }
        }

        private static void Set(CellRole role, int x, int z, int owner)
        {
            int i = BoardMath.Index(x, z);
            _roles[i] = role;
            _owners[i] = owner;
        }

        private static void SetSpecial(CellRole role, int x, int z) => Set(role, x, z, 0);

        /// <summary>偶数行 odd-r 布局的 180 度旋转，奇偶行互换。</summary>
        public static (int x, int z) MirrorSeat(int x, int z) => (Width - 1 - x, Height - 1 - z);

        // 盘外格（包括兼容字段 MiddleZ）没有归属，不能折入下一排。
        public static CellRole RoleOf(int x, int z) => BoardMath.InBounds(x, z) ? _roles[BoardMath.Index(x, z)] : CellRole.Edge;

        /// <summary>格子归属玩家序号（0/1；边缘/中线 = -1）</summary>
        public static int OwnerOf(int x, int z) => BoardMath.InBounds(x, z) ? _owners[BoardMath.Index(x, z)] : -1;

        /// <summary>玩家序号 → 角色格坐标（玩家生命在棋盘上的位置；核心不存坐标，这是布局常量）</summary>
        public static (int x, int z) CharacterCell(int player)
        {
            return player == 0 ? (P1CharX, P1CharZ) : MirrorSeat(P1CharX, P1CharZ);
        }

        /// <summary>玩家序号 → 地牌行格序列（P1=x2..x5（自身视角左→右），P2=镜像像；固定元素格——
        /// 第 i 格元素身份恒为 LandCellElementOrder[i]，同色全部叠进自己那格）。</summary>
        public static IReadOnlyList<(int x, int z)> LandCells(int player) => player == 0 ? _landCells0 : _landCells1;

        /// <summary>
        /// 玩家序号 → 单位区格序列（确定性 first-free 分配的固定顺序：
        /// 按该玩家自身视角「近中线行 → 近己方行」、左→右）。
        /// </summary>
        public static IReadOnlyList<(int x, int z)> UnitCells(int player) => player == 0 ? _unitCells0 : _unitCells1;

        private static readonly (int x, int z)[] _unitCells0 = BuildUnitCells(P1UnitFarZ, P1UnitNearZ);
        private static readonly (int x, int z)[] _unitCells1 = MirrorRow(_unitCells0); // P2=镜像像（自身视角左→右自动成立）
        private static readonly (int x, int z)[] _landCells0 = BuildLandCells();
        private static readonly (int x, int z)[] _landCells1 = MirrorRow(_landCells0);

        // P1 单位区行内列带（2026-10-29 对座镜像；2026-12-04 单位区 9→10）：近中线行 5 格
        //（x1=原场地格复用、x6=除外格让位两端），近己方行 5 格（x0=角色格、x6=缺口〔原墓地格〕让位两端）
        private const int UnitFarXStart = 1, UnitFarXEnd = 5;   // z2：5 格
        private const int UnitNearXStart = 1, UnitNearXEnd = 5; // z1：5 格

        private static (int x, int z)[] BuildUnitCells(int farZ, int nearZ)
        {
            // 防呆（沿用 2026-10-13）：容量配置与单位区几何必须一致，否则格序列出现空尾 null 格
            int geometryCells = (UnitFarXEnd - UnitFarXStart + 1) + (UnitNearXEnd - UnitNearXStart + 1);
            if (UnitCellsPerPlayer != geometryCells)
                throw new System.InvalidOperationException(
                    $"战场容量配置 {UnitCellsPerPlayer} 与单位区几何 {geometryCells}（5+5 两行）不一致——" +
                    "须同步改 ValueSystemConfig.GameRules.BattlefieldCapacityPerPlayer");
            var cells = new (int x, int z)[UnitCellsPerPlayer];
            int i = 0;
            foreach (int z in new[] { farZ, nearZ })
            {
                int x0 = z == farZ ? UnitFarXStart : UnitNearXStart;
                int x1 = z == farZ ? UnitFarXEnd : UnitNearXEnd;
                for (int x = x0; x <= x1; x++)
                    cells[i++] = (x, z);
            }
            return cells;
        }

        /// <summary>P1 地牌格序列：玩家自身视角左→右（x 递增）x2..x4 共 3 格（一元素一格红蓝绿；
        /// 2026-12-23 D1 起行首 x1/行尾 x5 为缺口、卡组 (6,0) 占行尾）。</summary>
        private static (int x, int z)[] BuildLandCells()
        {
            var cells = new (int x, int z)[LandCellsPerPlayer];
            for (int i = 0; i < LandCellsPerPlayer; i++)
                cells[i] = (LandBandStartX + i, P1LandZ);
            return cells;
        }

        /// <summary>P2 格序列 = P1 序列的对座镜像像（自身视角左→右自动成立）。</summary>
        private static (int x, int z)[] MirrorRow((int x, int z)[] source)
        {
            var cells = new (int x, int z)[source.Length];
            for (int i = 0; i < source.Length; i++)
                cells[i] = MirrorSeat(source[i].x, source[i].z);
            return cells;
        }
    }
}
