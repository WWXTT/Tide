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

        /// <summary>中线行（2026-10-29 P11 缩 5 格居中）：两半场之间 5 格（x1..x5，归属 -1）
        /// ——画面左→右（画面左=x0）：阶段显示(x1) / 可用时间(x2·当前操作方合一格) /
        /// 空(x3·不认领) / 连锁速度(x4) / 回合结束(x5，贴己方右手边)；x0/x6 槽位=缺口，无实体格。
        /// 2026-12-14 对称重排：连锁速度由正中 x3 与空闲 x4 对调——x2↔x4 内层对称、x1↔x5 外层对称、
        /// 正中 x3 留空，中线五格功能布局左右镜像。</summary>
        Middle,

        // 万能元素展示格（CellRole.Any，2026-10-29 P11 立）已于 2026-12-23 D1 整删：彩元素改产临时灰、
        // 不再有盘面展示位；原 (1,0)/(6,6) 列入 NoTileAt 缺口（用户定案「删除，后续重新排布」）。
        // 旧 CellRole.Extra（额外区格）更早随 P11 定案整删——Zone.Extra 区域本身保留。
    }

    /// <summary>
    /// 7×7 对战棋盘布局常量表（唯一真相源；盘形沿革：9×6 → 10-14 中线加行 9×7 → 当晚 8×7
    /// → 2026-10-28 元素缩编 7876787 → 2026-10-29 P11 盘面重塑 6-7-6 → 当晚对座镜像修订：
    /// 双方六格行同列带（x1..x6），P2 由 180° 旋转像改上下镜像像 MirrorSeat）。
    ///
    /// 37 = 中线 5 + 单位区 20（每方 5+5=10）+ 地牌 6（每方 3——2026-12-23 D1 灰格/万能格整删）+ 特殊格 6（每方 3：
    /// 角色 (0,1)/(6,5)、除外 (6,2)/(1,4)、卡组 (6,0)/(1,6)——墓地格 2026-12-25 定稿版删除）+
    /// 缺口 12（7×7=49 格位数 − 37 实格）：x0 列四格（z0/z2/z4/z6 六格行行首）
    /// + 中线两端 (0,3)/(6,3) + 地牌行两端各 1（P1 (1,0)/(5,0)、P2 镜像 (6,6)/(2,6)——
    /// 原 万能格/灰地格 位，2026-12-23 D1 删除，后续重新排布）+ 原墓地格 (6,1)/(0,5)（2026-12-25 删除）；
    /// （原场地格 (1,2)/(6,4) 2026-12-04 复用为第 10 个单位格）；
    /// 对称=对座镜像（MirrorSeat：z→6−z；六格行 x→7−x、七格行/中线 x→6−x）——
    /// 双方半场画面上同形同列带对齐（旧 180° 旋转在 odd-r 奇行 +0.5 偏移下会使
    /// 两半场六格行错开一列，2026-10-29 用户定案废弃），中线 5 格自对称
    ///（(1,3)↔(5,3)、(3,3) 自映），玩法归属恒 -1。
    /// 归属以玩家序号表达（0 = P1 下半场 / 1 = P2 上半场，中线 = -1），与具体 Player 对象解耦，
    /// 由 BoardState 建立 Player ↔ 序号的映射。
    ///
    /// 画面方位（战场相机在 -z 侧朝 +z 俯拍——**画面底边=z0 贴玩家、画面左=x0**）。
    /// 玩家自身视角半场（行格数 6/7/6，六格行自第二列 x1 起）：
    /// <code>
    ///        x0        x1        x2 …… x5      x6
    ///  z2   （缺口）  单位(1,2)  单位 单位 单位 除外(6,2)
    ///  z1   角色(0,1)  单位 单位 单位 单位 单位  （缺口·原墓地）
    ///  z0   （缺口）   （缺口）   红(2,0) 蓝(3,0) 绿(4,0) （缺口）  卡组(6,0)
    /// </code>
    /// 中线行 z3 共 5 格（x1..x5，归属 -1）：lx1=阶段显示、lx2=可用时间（当前操作方合一格）、
    /// lx3=空（不认领；掷币落点仍固定在此）、lx4=连锁速度、lx5=回合结束（贴己方右手边）；
    /// lx0/lx6 槽位=缺口（无 tile）。
    /// 施放中的卡（发动区占位期）落在单位区空格上呈现（2026-10-15 定案沿用）。
    /// </summary>
    public static class BoardLayout
    {
        public const int Width = BoardMath.Width;    // 7
        public const int Height = BoardMath.Height;  // 7

        // ---- P1 半场行（下半场=z0..z2 贴玩家；P2 = 对座镜像=上半场）----
        public const int P1UnitFarZ = 2;   // P1 单位区·近中线行（5 格 x1..x5——x1=原场地格复用、x6=除外格）
        public const int P1UnitNearZ = 1;  // P1 单位区·近己方行（5 格 x1..x5——x0=角色格、x6=缺口〔原墓地格〕）
        public const int P1LandZ = 0;      // P1 地牌行（贴己方边缘；2026-12-23 D1：x2..x4=红蓝绿三色、x6=卡组；x0/x1/x5=缺口〔原万能/灰地位〕）
        public const int P2UnitFarZ = 4;   // P2 单位区·近中线行（P1 视角下；镜像像 4 格 x2..x5）
        public const int P2UnitNearZ = 5;  // P2 单位区·近己方行（镜像像 5 格 x1..x5）
        public const int P2LandZ = 6;
        public const int MiddleZ = 3;      // 中线行（P11：5 格居中）
        public const int MiddleStartX = 1;     // 中线行首格（x1；5 格 x1..x5 居中——镜像自对称）
        public const int MiddleCellCount = 5;  // 中线行格数（x0/x6 槽=缺口）

        /// <summary>无实体格缺口（2026-10-29 对座镜像盘形）：x0 列四格（z0/z2/z4/z6 六格行行首）
        /// + 中线两端 (0,3)/(6,3) + 地牌行两端（2026-12-23 D1：P1 (1,0)/(5,0)、P2 镜像 (6,6)/(2,6)
        /// ——原万能展示格 (1,0) 与原绿格 (5,0) 位；色带左移一格后原灰格 (2,0) 复用为红格；删除待重新排布）：
        /// + 原墓地格 (6,1)/(0,5)（2026-12-25 定稿版墓地区移除，BattleStage.prefab 该 tile 需随重烘焙清理）：
        /// BattleHexBoard 不拼 tile、BattlePathfinder 视作占用
        ///（演出不可借道驻留）。原场地格 (1,2)/(6,4) 已于 2026-12-04 复用为单位格（不再缺口）。</summary>
        public static bool NoTileAt(int x, int z)
            => (z == MiddleZ && (x < MiddleStartX || x >= MiddleStartX + MiddleCellCount))
            || (x == 0 && (z == P1LandZ || z == P1UnitFarZ || z == P2LandZ || z == P2UnitFarZ))
            || IsRetiredGraveGap(x, z)
            || IsLandRowGap(x, z);

        /// <summary>原墓地格缺口（2026-12-25 定稿版墓地区移除）：P1 (6,1) 与 P2 镜像 (0,5)。</summary>
        private static bool IsRetiredGraveGap(int x, int z)
            => (x == P1ExileX && z == P1UnitNearZ) || (x == 0 && z == P2UnitNearZ);

        /// <summary>地牌行缺口判定（2026-12-23 D1）：P1 行 (z0) 的 x1/x5 与 P2 镜像行 (z6) 的 x6/x2——
        /// 原万能展示格 (1,0)/(6,6) 与原绿格 (5,0)/(2,6) 位（原灰格 (2,0)/(5,6) 复用为红格——色带左移一格）；
        /// 地牌行缩为 x2..x4 红蓝绿三格后两端留空，
        /// 用户定案「删除，后续重新排布」（BattleStage.prefab 回落路径里的 tile-1-0/tile-2-0 需随重烘焙清理）。</summary>
        private static bool IsLandRowGap(int x, int z)
        {
            if (z == P1LandZ) return x == 1 || x == 5;
            if (z == P2LandZ) return x == 6 || x == 2;
            return false;
        }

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
            for (int x = MiddleStartX; x < MiddleStartX + MiddleCellCount; x++)
                Set(CellRole.Middle, x, MiddleZ, -1); // 中线状态行 5 格（x0/x6 槽=缺口，保持 Edge）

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

        /// <summary>对座镜像（2026-10-29 晚定案：P2 半场=上下镜像像，不再是网格 180° 旋转像——
        /// odd-r 奇行 +0.5 偏移下旋转会使两半场六格行错开一列）：z→6−z；
        /// x 按行带宽翻转——六格行（z0/z2/z4/z6）x→7−x、七格行/中线（z1/z3/z5）x→6−x。</summary>
        public static (int x, int z) MirrorSeat(int x, int z)
        {
            int mx = (z == P1LandZ || z == P1UnitFarZ || z == P2LandZ || z == P2UnitFarZ)
                ? Width - x
                : Width - 1 - x;
            return (mx, Height - 1 - z);
        }

        public static CellRole RoleOf(int x, int z) => _roles[BoardMath.Index(x, z)];

        /// <summary>格子归属玩家序号（0/1；边缘/中线 = -1）</summary>
        public static int OwnerOf(int x, int z) => _owners[BoardMath.Index(x, z)];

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
