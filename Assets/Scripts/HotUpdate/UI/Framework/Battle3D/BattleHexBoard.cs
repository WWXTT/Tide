using System.Collections.Generic;
using GameBoard;
using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 六边形棋盘运行时拼装器（2026-10-13 战场重做二段定案：BattleHexMeshBuilder 只产一枚
    /// 六边形 mesh 资产，摆位归运行时装配——整盘烘焙路线两硬伤已弃：多 subMesh 落盘丢区、
    /// 绕序反了俯视被剔）。
    ///
    /// 2026-10-13 晚 材质资产化改版（用户定案）：格子=Assets/Art/Prefab/BattleHex.prefab
    /// 预制体实例（自带 mesh 引用 + 材质资产引用 + BoxCollider）——运行时 new Material 配色
    /// 整链退役（材质实例会被 Unity 在域边界销毁而静态字典跨边界残留 fake-null，重开工程后
    /// 全盘粉红；资产材质引用永生）。分区配色（BattleBoardZones 15 区）待材质资产化方案回归。
    ///
    /// 规格=全盘 7×7 盘形 6765676（2026-10-29 P11 盘面重塑→当晚对座镜像修订）：BoardLayout
    /// 全盘实拼 43 tile（每半场行格数 6/7/6——六格行同列带 x1..x6 + 中线 5 格居中；
    /// 缺口 6=x0 列四格（z0/z2/z4/z6 行首）+ 中线两端 (0,3)/(6,3)）——双方可用带 + 中线行 +
    /// 两侧特殊格（角色/除外/卡组）全部入盘拼装，角色柱不再悬空（墓地格 2026-12-25、万能格 2026-12-23
    /// 先后整删为 NoTileAt 缺口——BattleStage.prefab 的 tile-6-1/tile-0-5 需随重烘焙清理）。
    /// BoardLayout 常量重映射后拼装自动跟随（遍历全盘常量而非硬编码坐标）。
    /// 2026-12-04（单位区 9→10）：原场地格 (1,2)/(6,4) 复用为单位格，BattleStage.prefab 的
    /// tile-1-2/tile-6-4 保留，材质已换成单位区配色（Zone02/Zone09）；
    /// 再改盘形须同步重烘焙（编辑器侧反射 BoardLayout 单源拼装，勿手摆格子）。
    ///
    /// 通路：BattleStageDirector 装台③ → Build() → BattleBoardGrid.Mount；
    /// 格心公式单一事实源=BattleBoardGrid.CellCenterLocal。
    ///
    /// 2026-12-09（用户定案）六边形恢复代码创建：BattleMode.prefab 的 Board 不再烘焙格——六边形走
    /// 独立 shader，不参与主场景/战场的 Advanced Dissolve 消融，所以不随战斗场景一起出现，而是
    /// 装台时（相机已挪到战场之后）才由本类按格实例化，再由 BattleBoardAssemble 自下浮现。
    /// Board 下已有格（预制体烘焙口径）则直接认领，不重复拼。
    /// </summary>
    public static class BattleHexBoard
    {
        private const string TilePrefabAddress = "BattleHex";
        private const string TilePrefabPath = "Assets/Art/Prefab/BattleHex.prefab";

        // v3 预制体化（2026-10-23 13:00）：战场=可编辑资产 BattleStage.prefab
        //（Board 50 格+Env+Stairs 预烘焙——盘形随 BoardLayout 定案手工维护/编辑器内改）
        // 2026-12-08 双模式改版：正式战场改为 BattleMode.prefab（从原战场拆出，Board+Env，
        // 无 Stairs），由 SceneModeDirector 运行时生成到 Map 下；本路径只作缺失回落。
        private const string StagePrefabAddress = "BattleStage";
        private const string StagePrefabPath = "Assets/Art/Battle3D/Prefab/BattleStage.prefab";

        // 分区材质（2026-10-13 配色恢复·资产化）：Materials/BattleTile_Zone{NN}_{段}.mat
        //（一次性生成落盘，Inspector 调色归用户）。资产引用跨域边界永生；fake-null 防御同 ZoneMaterial 语义。
        private static readonly Dictionary<byte, Material> _zoneMats = new Dictionary<byte, Material>();

        private static Material ZoneMaterial(byte zone)
        {
            if (_zoneMats.TryGetValue(zone, out var mat) && mat != null) return mat; // fake-null 判死重载
            mat = HotUpdateAssets.Load<Material>(
                "BattleTile_Zone" + zone.ToString("00"),
                $"Assets/Art/Materials/BattleTile_Zone{zone:00}_{BattleBoardZones.ZoneFileLabel(zone)}.mat");
            if (mat != null) _zoneMats[zone] = mat; // 未生成不入缓存（生成后下次装载即命中）
            return mat; // null=资产未生成：回落预制体自带材质
        }

        /// <summary>拼装战场（2026-12-08 双模式改版；2026-12-09 棋格改回代码创建）：优先认领/生成
        /// SceneModeDirector 的 BattleMode（BattleMode.prefab：Env 已烘焙；Board 节点下**不再烘焙格**，
        /// 无格即按格实例化——六边形走独立 shader 不参与消融，装台时才出现），
        /// BattleMode 缺失才回落旧 BattleStage.prefab（Board 预烘焙），再缺才 BuildLegacy。
        /// 返回=战场总根：现役=BattleMode（Board/Env 为其子节点，由 BattleStageDirector 认领）。</summary>
        public static GameObject Build()
        {
            var sceneStage = SceneModeDirector.EnsureBattleMode();
            if (sceneStage != null)
            {
                // 环境风（2026-10-23 v4 §10.5）：单一驱动器挂战场根——BattleMode.prefab 已烘该组件，
                // 认领时判重避免二次挂载（同屏重开走的是同一实例）。
                if (sceneStage.GetComponent<BattleEnvWind>() == null)
                    sceneStage.AddComponent<BattleEnvWind>();
                var board = sceneStage.transform.Find("Board");

                // 2026-12-09：Board 下没有格（预制体不再烘焙）就按格实例化；已有烘焙格则直接用。
                var tileParent = board != null ? board : sceneStage.transform;
                int built = 0;
                if (!HasAnyTile(tileParent))
                    built = PopulateTiles(tileParent, LoadTilePrefab());
                Debug.Log($"[BattleHexBoard] 战斗模式装台：{SceneModeDirector.BattleModePath}" +
                          $"（Board格={tileParent.childCount}，其中代码拼装 {built} + Env 预烘焙 + BattleEnvWind）");
                return sceneStage;
            }

            var prefab = HotUpdateAssets.Load<GameObject>(StagePrefabAddress, StagePrefabPath);
            if (prefab != null)
            {
                var stage = Object.Instantiate(prefab);
                stage.name = "BattleStage";
                // 环境风（2026-10-23 v4 §10.5）：单一驱动器挂战场根——植物摆动+篝火倾斜/横向风
                //（组件走运行时挂载：prefab 保持零脚本引用，热更程序集无序列化耦合）
                if (stage.GetComponent<BattleEnvWind>() == null)
                    stage.AddComponent<BattleEnvWind>();
                var board = stage.transform.Find("Board");
                // 2026-12-04：原场地格 (1,2)/(6,4) 已复用为单位格（单位区 9→10）——prefab 里的
                // tile-1-2/tile-6-4 保留并已由生成器/手工改为单位区材质，装台不再删除。
                Debug.Log($"[BattleHexBoard] 战场预制体装台：{StagePrefabPath}" +
                          $"（Board格={board?.childCount ?? 0} + Env/Stairs 预烘焙 + BattleEnvWind；" +
                          "2026-12-04 原场地格 tile-1-2/tile-6-4 复用为单位格）");
                return stage;
            }
            Debug.LogWarning("[BattleHexBoard] BattleStage.prefab 缺失——回落运行时拼装（生成菜单 Tools/战场/生成战场预制体；P3 打包前须生成）");
            return BuildLegacy();
        }

        /// <summary>BattleHex 预制体（格实例母本）；缺失报错返回 null（装台降级，不阻塞日出）。</summary>
        private static GameObject LoadTilePrefab()
        {
            var prefab = HotUpdateAssets.Load<GameObject>(TilePrefabAddress, TilePrefabPath);
            if (prefab == null)
                Debug.LogError("[BattleHexBoard] BattleHex.prefab 缺失（" + TilePrefabPath
                               + "）——棋盘拼装降级，不阻塞日出");
            return prefab;
        }

        /// <summary>parent 直接子节点里是否已有棋格（tile-* / hud-tile-*，含未激活）。</summary>
        private static bool HasAnyTile(Transform parent)
        {
            foreach (Transform child in parent)
                if (child != null && (child.name.StartsWith("tile-") || child.name.StartsWith("hud-tile-")))
                    return true;
            return false;
        }

        /// <summary>运行时逐格拼装（2026-10-23 v3 前的 Build 原体；2026-12-09 抽成 BattleMode 装台与
        /// 回落路径共用）：每格一枚 BattleHex 预制体实例（tile-x-z 命名+缩格+同名拾取代理），分区配色
        /// 资产引用，落在 root 的本地系（格心公式位姿）。prefab 为空返回 0（装台降级，不阻塞日出）。</summary>
        private static int PopulateTiles(Transform root, GameObject prefab)
        {
            if (prefab == null) return 0;
            int count = 0, zoned = 0;
            for (int z = 0; z < BoardLayout.Height; z++)
                for (int x = 0; x < BoardLayout.Width; x++)
                {
                    if (BoardLayout.NoTileAt(x, z)) continue; // 缺口（六格行尾格 + 中线两端）不拼格
                    var tile = Object.Instantiate(prefab, root, false);
                    tile.name = $"tile-{x}-{z}";
                    tile.transform.localPosition = BattleBoardGrid.CellCenterLocal(x, z);
                    // P0 缩格（2026-10-23 战场美化）：格心不变，视觉缩 0.82 露缝。
                    // 点选补偿（红线：拾取=单发 Physics.Raycast 认 tile- 名）：预制体根实况=六边形
                    // MeshCollider（非 BoxCollider——随根缩会缩水 18%，BoxCollider.size 补偿不适用）。
                    // 方案=同名子代理缩放 CellFillScale（铺满整格到格界：2026-10-30 连成一片定案，
                    // 点击无死区；相邻格代理边贴边共格界，无重叠歧义）；
                    // 根 MeshCollider 销毁防双份。代理与格同名 tile-{x}-{z}，射线名字路由无感。
                    // 中线功能行（z3）例外：不加代理不毁根碰撞体——BattleHudRow 认领改名 hud-tile-*
                    // 后仍靠根碰撞体路由点击（结束回合/悬停），其面积随视觉缩属预期。
                    tile.transform.localScale = Vector3.one * BattleBoardGrid.TileScale;
                    if (z != BoardLayout.MiddleZ)
                    {
                        var mf = tile.GetComponent<MeshFilter>();
                        var rootCol = tile.GetComponent<Collider>();
                        if (mf != null && mf.sharedMesh != null && rootCol is MeshCollider)
                        {
                            var pick = new GameObject(tile.name); // 与格同名：名字路由零改动
                            pick.transform.SetParent(tile.transform, false);
                            pick.transform.localPosition = Vector3.zero;
                            pick.transform.localScale = Vector3.one * BattleBoardGrid.CellFillScale;
                            var mc = pick.AddComponent<MeshCollider>();
                            mc.sharedMesh = mf.sharedMesh;
                            mc.convex = ((MeshCollider)rootCol).convex;
                            Object.Destroy(rootCol);
                        }
                    }
                    var zoneMat = ZoneMaterial(BattleBoardZones.ZoneOf(BoardLayout.RoleOf(x, z), BoardLayout.OwnerOf(x, z)));
                    if (zoneMat != null)
                    {
                        tile.GetComponent<MeshRenderer>().sharedMaterial = zoneMat;
                        zoned++;
                    }
                    count++;
                }

            Debug.Log($"[BattleHexBoard] 拼装 {BoardLayout.Width}×{BoardLayout.Height}（盘形6765676·缺口6）：{count} 格"
                      + $"（BattleHex.prefab 实例，分区配色 {zoned}/{count}，未配格=预制体自带材质）");
            return count;
        }

        /// <summary>回落路径：独立棋盘根 BattleBoardRoot（世界位 (0.187,0,-1.2)——2026-10-30 格距×1.1：
        /// 绕盘心等比扩、世界盘心不动（与 BattleStage.prefab 烘焙口径一致）：新盘面 x 0..12.383 中心 6.192，
        /// root 0.187 复位旧盘心 x=6.379；z 0..9.9 中心 4.95，root −1.2 复位 3.75）下按格拼装。
        /// 预制体缺失返回 null（装台降级，不阻塞日出）。</summary>
        public static GameObject BuildLegacy()
        {
            var prefab = LoadTilePrefab();
            if (prefab == null) return null;

            var root = new GameObject("BattleBoardRoot");
            root.transform.position = new Vector3(0.1871f, 0f, -1.2f);
            PopulateTiles(root.transform, prefab);
            return root;
        }
    }
}
