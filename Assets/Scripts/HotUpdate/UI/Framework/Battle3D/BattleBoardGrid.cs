using System.Text;
using GameBoard;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 对战棋盘格位服务（2026-10-13 战场重做二段→缩盘定案二段：HexMap/DOTS 已整体迁出，
    /// 战场=BattleHex 单枚 mesh 运行时拼装 8×7 全盘（2026-10-14 中线加行 9×7 → 当晚缩盘），见 BattleHexBoard）。
    ///
    /// 8×7 odd-r 六角格心公式（单一事实源，与 BoardMath 邻居规则配套）：
    /// local = ((x + (z&amp;1)·0.5) × InnerRadius·2, 0, z × OuterRadius·1.5)。
    /// 2026-10-30 格距 ×1.1 定案（地块 mesh×1.2 后缝仅 ~7.5%——放大格距给操作高光留表现空间，
    /// 缝回到 ~16%）。正/逆公式（BattleRevealDirector）、SelfCheck、LocalBounds、蜂窝面全走本组
    /// 常量自动一致；BattleStage.prefab 烘焙摆位须同步重摆（绕盘心等比扩，世界盘心不动）。
    /// 生命周期：BattleStageDirector 装台 Mount(实例根)/拆台 Unmount；
    /// BattleFieldView 摆位、取景、BoardMountSmoke 冒烟统一消费 WorldPositionOf。
    /// </summary>
    public static class BattleBoardGrid
    {
        public const float OuterRadius = 1.1f;           // 格距 ×1.1（2026-10-30 前为 1）
        public const float InnerRadius = 0.952627944f;   // = √3/2 × OuterRadius（前 0.866025404）

        /// <summary>地块视觉缩格比例（2026-10-23 战场美化 P0：整盘统一缩小露缝，缝下见祭坛台面）。
        /// 格心/点选面积不变——拼装设 localScale=TileScale，BattleHexBoard 加同名反缩拾取代理
        /// （预制体根实况=MeshCollider 非简报所记 BoxCollider）；挂格子的平贴文字（中线行/
        /// 地牌计数条）按 1/TileScale 反缩保原尺寸。单一来源勿写魔数。</summary>
        public const float TileScale = 0.82f;

        /// <summary>地块 mesh 几何放大系数（2026-10-30 用户定案：地块大小在 TileScale 视觉基础上
        /// 整体 ×1.2——直接改 BattleHex.asset 顶点而非 localScale）。本常量只作单源备注：
        /// 格面挂件（壳/拾取代理）的缩放补偿统一走 CellFillScale。</summary>
        public const float HexMeshScale = 1.2f;

        /// <summary>整格填充缩放（2026-10-30 高光连成一片定案）：tile 子件铺满整格到格界——
        /// 世界外接=OuterRadius，相邻格边贴边：菲涅尔壳高光连成一片无暗缝（shader Cull Back
        /// 互剔共格界墙面，无叠面闪），拾取代理点击无死区。
        /// = OuterRadius / (mesh 原外接 0.94 × HexMeshScale × TileScale) ≈ 1.18925。
        /// 消费：BattleTileFx.EnsureGlow（菲涅尔壳 xz）、BattleHexBoard.PopulateTiles（拾取代理）；
        /// BattleStage.prefab 已同步烘焙（38 代理）。</summary>
        public const float CellFillScale = 1.18925f;

        /// <summary>Board 直接子节点应有的格数（2026-12-09 六边形改回代码创建）：盘形 7×7 共 43 格
        /// 全在 Board 内（含中线 5 格 tile-*-3——BattleHudRow 装台时按名认领改名 hud-tile-*，不挪出）。
        /// 预制体烘焙口径（中线 5 格被手工挪出 Board）下为 <see cref="BakedBoardTiles"/>，SelfCheck 同样放行；
        /// 再改盘形/挪格须同步这两个值。</summary>
        public const int ExpectedBoardTiles = 43;
        /// <summary>预制体烘焙口径的 Board 格数（2026-12-08：中线 5 格挪到 Board 之外，Board 下只剩 38）。</summary>
        public const int BakedBoardTiles = 38;

        /// <summary>棋盘实例根（装台后非 null；null=未装台）。</summary>
        public static Transform Root { get; private set; }

        /// <summary>格心局部坐标（prefab 本地系；世界位 = Root.TransformPoint）。</summary>
        public static Vector3 CellCenterLocal(int x, int z)
            => new Vector3((x + (z & 1) * 0.5f) * InnerRadius * 2f, 0f, z * OuterRadius * 1.5f);

        /// <summary>逻辑格 → 世界坐标（未装台返回局部值——调用方用 Ready 门禁）。</summary>
        public static Vector3 WorldPositionOf(int x, int z)
            => Root != null ? Root.TransformPoint(CellCenterLocal(x, z)) : CellCenterLocal(x, z);

        /// <summary>棋盘就绪（装台完成；mesh 为预生成资产，无流式装载等待）。</summary>
        public static bool Ready => Root != null;

        /// <summary>棋盘局部包围盒（取景用；含 0.2 高度余量）。算全盘
        /// （0..Width−1 × 0..Height−1=拼装域，含两侧特殊格列与中线行）——取景贴合 7×7 实际可见盘。</summary>
        public static Bounds LocalBounds()
        {
            var min = CellCenterLocal(0, 0);
            var max = CellCenterLocal(BoardLayout.Width - 1, BoardLayout.Height - 1);
            var pad = new Vector3(OuterRadius, 0.2f, OuterRadius);
            return new Bounds((min + max) * 0.5f, max - min + pad * 2f);
        }

        public static void Mount(Transform root) => Root = root;
        public static void Unmount() => Root = null;

        /// <summary>格名 → 逻辑格（tile-{x}-{z}，拼装命名见 BattleHexBoard；中线行认领改名 hud-tile-* 不匹配）。
        /// 逐帧射线拾取专用（CombatChoreographer/BattleCellPicker 的 RaycastCell）的零分配解析——不走
        /// string.Split（2026-12-13 代码优化批：旧口径每次命中分配 1 数组+3 子串）。只认拼装生成的形式：
        /// "tile-" + 非负十进制整数 + "-" + 非负十进制整数（各至少 1 位、不溢出 int）；带空白/正负号/尾缀
        /// 的变体一律 false。true 时 x/z 为解析值；false 时 x=z=-1（与两处调用方的前置初值一致）。</summary>
        public static bool TryParseTileName(string name, out int x, out int z)
        {
            x = -1;
            z = -1;
            if (name == null || name.Length < 8 || !name.StartsWith("tile-", System.StringComparison.Ordinal))
                return false; // 最短合法名 tile-0-0 = 8 字符
            int i = 5; // 跳过 "tile-"
            int px = 0, pz = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int value = 0, start = i;
                while (i < name.Length && name[i] >= '0' && name[i] <= '9')
                {
                    int digit = name[i] - '0';
                    if (value > (int.MaxValue - digit) / 10) return false; // 溢出=解析失败（同 int.TryParse）
                    value = value * 10 + digit;
                    i++;
                }
                if (i == start) return false;                               // 该段无数字
                if (pass == 0)
                {
                    if (i >= name.Length || name[i] != '-') return false;   // x 段后必须恰有一个分隔符
                    px = value;
                    i++;
                }
                else
                {
                    if (i != name.Length) return false;                      // 尾部多余字符=非拼装格名
                    pz = value;
                }
            }
            x = px;
            z = pz;
            return true;
        }

        /// <summary>装台自检（数据层证据）：实例根/mesh/subMesh 数/材质数/格心公式抽样对拍，明细走日志。</summary>
        public static bool SelfCheck()
        {
            var sb = new StringBuilder("[BattleBoardGrid]");
            bool ok = Root != null;
            sb.Append($" 根={(Root != null ? Root.name : "null!")}");

            var mf = Root != null ? Root.GetComponentInChildren<MeshFilter>() : null;
            var mr = Root != null ? Root.GetComponentInChildren<MeshRenderer>() : null;
            if (mf == null || mf.sharedMesh == null) { ok = false; sb.Append(" mesh=缺失!"); }
            else sb.Append($" mesh顶点={mf.sharedMesh.vertexCount} subMesh={mf.sharedMesh.subMeshCount}");
            if (mr == null || mr.sharedMaterials.Length != mf.sharedMesh.subMeshCount)
            { ok = false; sb.Append($" 材质数={(mr != null ? mr.sharedMaterials.Length : 0)}≠subMesh!"); }
            else sb.Append($" 材质={mr.sharedMaterials.Length}");

            // 格心公式抽样对拍（BoardLayout 常量格，独立复算口径与 CellCenterLocal 同式）
            int spotBad = 0;
            foreach (var (x, z) in new[] { (1, 0), (2, 0), (3, 3), (6, 5), (0, 1) })
            {
                var expect = new Vector3((x + (z & 1) * 0.5f) * InnerRadius * 2f, 0f, z * OuterRadius * 1.5f);
                if ((WorldPositionOf(x, z) - (Root != null ? Root.TransformPoint(expect) : expect)).sqrMagnitude > 1e-6f)
                    spotBad++;
            }
            sb.Append($" 公式抽拍异常={spotBad}");
            if (spotBad > 0) ok = false;

            // 拼装规格（2026-12-09 六边形改回代码创建）：Board 下 43 tile——全盘 7×7 盘形 43 格全在
            // Board 内（中线 5 格 tile-*-3 由 BattleHudRow 随后按名认领改名 hud-tile-*，仍留在 Board 下，
            // 浮起/沉底随行同走）。预制体烘焙口径（2026-12-08：中线 5 格被手工挪出 Board）下 Board 只有
            // 38 格，同样放行。逐 tile 须带 MeshFilter/sharedMesh。
            int tiles = 0, tileBad = 0;
            if (Root != null)
                foreach (Transform child in Root)
                {
                    tiles++;
                    var f = child.GetComponent<MeshFilter>();
                    if (f == null || f.sharedMesh == null) tileBad++;
                }
            bool countOk = tiles == ExpectedBoardTiles || tiles == BakedBoardTiles;
            sb.Append($" 格数={tiles}(期望{ExpectedBoardTiles}·烘焙口径{BakedBoardTiles}) 缺mesh格={tileBad}");
            if (!countOk || tileBad > 0) ok = false;

            Debug.Log(ok ? $"[PASS]{sb}" : $"[FAIL]{sb}");
            return ok;
        }
    }
}
