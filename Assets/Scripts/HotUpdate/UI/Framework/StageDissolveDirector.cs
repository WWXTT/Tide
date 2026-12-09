using AmazingAssets.AdvancedDissolve;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 主场景双模式的 Advanced Dissolve 模型消融（2026-12-08 用户定案，晚间改用 Global Control）：
    /// 过渡作用在 **Mainmodel 与 Battlemodel 的渲染器本身**，用 AD 的几何球形遮罩从「观众当前所在
    /// 相机位置」向外扩散——「消融」= 从相机向外隐藏，「出现」= 从相机向外显示。
    ///
    /// 控制方式（Global Control ID，用户定案：One=主场景、Two=战场）：
    /// - 材质关键字决定读哪一路**全局值**：MainMode 的 AD 材质挂 Global Control ID One、
    ///   BattleMode 的挂 Two（材质由已删的编辑器 AdMaterialConverter 烘焙——2026-12-08 删，烘焙产物已是
    ///   静态材质资产不再依赖该工具；两套预制体共用源材质，
    ///   所以按预制体分开生成 AD 材质资产）；
    /// - 控制器把 globalControlID 对准同一路，只写全局 shader 属性（Shader.SetGlobal*），
    ///   **不使用 materials 列表**——不存在「列表里引用的材质 ≠ 模型身上渲染的材质」的错位
    ///   （用户实测踩过：列表推的是资产/克隆，画面不动）；
    /// - 预制体根上由转换器烘焙了一个静止态控制器（EveryFrame + invert=true + 半径 0 = 全显），
    ///   [ExecuteAlways] 让编辑态也持续有人写全局值，预制体不会凭空消失；运行时本类接管
    ///   同一个控制器推半径。
    /// - 边缘高光（2026-12-09 用户要求「模型过渡边缘的高光」）：材质关键字 Edge Base Source=
    ///   Cutout Geometric；Global Control 下边缘的宽度/颜色/强度**不读材质**而读 `_ID1/_ID2`
    ///   全局值，由预制体根上的 `AdvancedDissolvePropertiesController`（MainMode=One /
    ///   BattleMode=Two，EveryFrame，materials 须为非空列表否则不写）逐帧写入。调边缘观感去
    ///   MainMode.prefab / BattleMode.prefab 根节点的 AD Properties Controller → Edge Base
    ///   （宽度=世界单位 0..1，初始 0.3；青白 (0.45,0.85,1)；Smooth；强度 1.1）。本类不写这些值。
    ///
    /// 球形遮罩语义（AD 源码 Core.cginc）：invert=false = **只显示球内**（球外裁掉），
    /// invert=true = **隐藏球内**。所以每个动作都是半径 0→R：
    /// 「出现」用 false（球内可见 → 从球心向外长出）；「消融」用 true（球内隐藏 → 从球心向外隐去）。
    ///
    /// 四拍（2026-12-09 用户定案；调用时序由 <see cref="SceneModeDirector"/> 负责，本类只做
    /// 「校验材质关键字 → 播半径」）：
    /// - 入场 <see cref="MenuIntroAsync"/>：Mainmodel 出现（球心=主相机）；
    /// - 进战斗 <see cref="BattleEnterAsync"/>：Mainmodel 消融 + Battlemodel 出现同时播（球心=主相机），
    ///   播完调用方才挪镜头；
    /// - 返回第一拍 <see cref="BattleHideAsync"/>：Battlemodel 消融（球心=战场相机）——调用方先让
    ///   六边形棋格等非 AD 内容沉底隐藏，再播这一拍；
        /// - 返回末拍 <see cref="MenuRevealAsync"/>：Mainmodel 出现（球心=主相机）——调用方挪完镜头再播。
        ///
        /// 时长（2026-12-09 用户定案「每条切换流程共加 1s 表现时间」，加在 AD 消融上）：
        /// 进战斗 <see cref="EnterSeconds"/>（2.2s）；返回两拍各 <see cref="ReturnSeconds"/>（1.7s）；
        /// 开局入场 <see cref="IntroSeconds"/>（1.2s，不属于切换流程、不在 +1s 范围内）。
        /// 挪镜头（CameraTransition）与棋格浮起/沉底（BattleBoardAssemble）的时长不在本类、未改。
        /// 静止态=true + 半径 0（不裁任何东西）。
    /// </summary>
    public static class StageDissolveDirector
    {
        /// <summary>进战斗消融时长（秒）。2026-12-09 用户定案「每条切换流程共加 1s 表现时间」：
        /// 进战斗流程只有这一拍 AD（主场景消融 + 战斗场景出现同时播），+1s 全加在这里（1.2→2.2s）。</summary>
        public const float EnterSeconds = 2.2f;

        /// <summary>返回流程两拍（战场消融 / 主场景出现）各自的时长（秒）：每拍 +0.5s，
        /// 返回流程合计 +1s（1.2→1.7s）——同 2026-12-09 用户定案。</summary>
        public const float ReturnSeconds = 1.7f;

        /// <summary>开局入场（主场景出现）时长（秒）。不属于菜单↔战斗的切换流程，
        /// 不在「+1s」范围内，维持 1.2s。</summary>
        public const float IntroSeconds = 1.2f;

        /// <summary>主场景（MainMode）AD 材质的 Global Control ID（用户定案 One）。</summary>
        public const AdvancedDissolveKeywords.GlobalControlID MenuGlobalControlID =
            AdvancedDissolveKeywords.GlobalControlID.One;
        /// <summary>战场（BattleMode）AD 材质的 Global Control ID（用户定案 Two）。</summary>
        public const AdvancedDissolveKeywords.GlobalControlID BattleGlobalControlID =
            AdvancedDissolveKeywords.GlobalControlID.Two;

        /// <summary>球半径在模式包围盒之外再留的余量（保证 t=1 时整块都在球内）。</summary>
        private const float RadiusMargin = 3f;

        /// <summary>消融边缘噪声（AD 几何遮罩的 noise，0=硬边）。</summary>
        private const float EdgeNoise = 0.05f;

        /// <summary>AD 材质上 Global Control ID 关键字的序列化属性名（int 枚举）。</summary>
        private const string GlobalControlKeywordFloat = "_AdvancedDissolveKeywordGlobalControlID";

        /// <summary>AD 着色器名前缀（区分「已烘焙」与「未转换」的材质）。</summary>
        private const string AdShaderPrefix = "Amazing Assets/Advanced Dissolve/";

        private sealed class Stage
        {
            public GameObject Root;
            public AdvancedDissolveGeometricCutoutController Controller;
            public bool Prepared;
        }

        private static Stage _menu;
        private static Stage _battle;
        private static bool _warned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _menu = null;
            _battle = null;
            _warned = false;
        }

        // ======================================== 对外：四拍 ========================================

        /// <summary>入场：Mainmodel 从主相机位置向外长出（出现：invert=false，半径 0→R，
        /// 默认 <see cref="IntroSeconds"/>）。</summary>
        public static async UniTask MenuIntroAsync(GameObject menuRoot, Vector3 origin, float seconds = IntroSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID)) return;
            await PlayAsync(_menu, origin, invert: false, seconds);
        }

        /// <summary>切战场：Mainmodel 消融（invert=true）+ Battlemodel 出现（invert=false）同时播，
        /// 半径各自 0→R、球心=主相机。相机混合由调用方在本消融播完后启动（2026-12-09 用户定案）。
        /// 默认时长 <see cref="EnterSeconds"/>（进战斗流程的 +1s 加在这一拍）。</summary>
        public static async UniTask BattleEnterAsync(GameObject menuRoot, GameObject battleRoot, Vector3 origin,
            float seconds = EnterSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID) | !Prepare(battleRoot, ref _battle, BattleGlobalControlID)) return;
            var menuPlay = PlayAsync(_menu, origin, invert: true, seconds);
            var battlePlay = PlayAsync(_battle, origin, invert: false, seconds);
            await UniTask.WhenAll(menuPlay, battlePlay);
        }

        /// <summary>返回第一拍：战斗场景消融——Battlemodel 从战场相机位置向外隐去（消融：invert=true，
        /// 半径 0→R，默认时长 <see cref="ReturnSeconds"/>）。六边形棋格走独立 shader 不在本拍内，
        /// 由调用方先沉底隐藏。</summary>
        public static async UniTask BattleHideAsync(GameObject battleRoot, Vector3 origin, float seconds = ReturnSeconds)
        {
            if (!Prepare(battleRoot, ref _battle, BattleGlobalControlID)) return;
            await PlayAsync(_battle, origin, invert: true, seconds);
        }

        /// <summary>返回末拍：主场景出现——Mainmodel 从主相机位置向外长出（出现：invert=false，
        /// 半径 0→R，默认时长 <see cref="ReturnSeconds"/>）。调用前 Mainmodel 必须已 SetActive(true)。</summary>
        public static async UniTask MenuRevealAsync(GameObject menuRoot, Vector3 origin, float seconds = ReturnSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID)) return;
            await PlayAsync(_menu, origin, invert: false, seconds);
        }

        /// <summary>进战斗结束：收起 Mainmodel（已被球遮罩全隐），两套控制器停更。</summary>
        public static void CompleteBattleEnter()
        {
            if (_menu != null && _menu.Root != null) _menu.Root.SetActive(false);
            Settle();
        }

        /// <summary>返回菜单结束：收起 Battlemodel，Mainmodel 置为全显（半径 0 + 反向遮罩；球半径 0 不裁任何东西）。</summary>
        public static void CompleteBattleExit()
        {
            if (_battle != null && _battle.Root != null) _battle.Root.SetActive(false);
            if (_menu != null && _menu.Controller != null)
            {
                _menu.Controller.target1Radius = 0f;
                _menu.Controller.invert = true;
                _menu.Controller.ForceUpdateShaderData();
            }
            Settle();
        }

        /// <summary>Battlemodel 实例被拆台销毁时清缓存（下一场重新校验/接管控制器）。</summary>
        public static void ReleaseBattle()
        {
            _battle = null;
        }

        // ======================================== 内部 ========================================

        /// <summary>单边补间：球心钉到 origin，半径 0→R（R=该模式包围盒到球心的最远距离+余量），
        /// SmoothStep 缓动；补间中控制器走 EveryFrame 逐帧推全局值，收尾切 Manual 并钉终值。
        /// 同一帧内先写起点（半径 0）再进循环，中间不渲染半成品帧。</summary>
        private static async UniTask PlayAsync(Stage s, Vector3 origin, bool invert, float seconds)
        {
            if (s == null || s.Controller == null) return;
            var c = s.Controller;
            float radius = RadiusFor(s, origin);

            c.type = AdvancedDissolveKeywords.CutoutGeometricType.Sphere;
            c.count = AdvancedDissolveKeywords.CutoutGeometricCount.One;
            c.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.EveryFrame;
            c.invert = invert;
            c.noise = EdgeNoise;
            c.target1StartPointTransform = null;
            c.target1StartPointPosition = origin;
            c.target1Radius = 0f;
            c.ForceUpdateShaderData();

            if (seconds > 0f)
            {
                float t0 = Time.realtimeSinceStartup;
                while (true)
                {
                    float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / seconds);
                    c.target1Radius = radius * Mathf.SmoothStep(0f, 1f, k);
                    if (k >= 1f) break;
                    await UniTask.Yield();
                }
            }

            c.target1Radius = radius;
            c.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.Manual;
            c.ForceUpdateShaderData();
        }

        /// <summary>停更（手动模式），并强制推一次最终值到全局属性。</summary>
        private static void Settle()
        {
            if (_menu != null && _menu.Controller != null)
            {
                _menu.Controller.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.Manual;
                _menu.Controller.ForceUpdateShaderData();
            }
            if (_battle != null && _battle.Controller != null)
            {
                _battle.Controller.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.Manual;
                _battle.Controller.ForceUpdateShaderData();
            }
        }

        /// <summary>球心到该模式所有可见渲染器外接球的最远距离 + 余量（无渲染器给 1）。</summary>
        private static float RadiusFor(Stage s, Vector3 origin)
        {
            if (s == null || s.Root == null) return 1f;
            float max = 1f;
            foreach (var r in s.Root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                float d = Vector3.Distance(origin, b.center) + b.extents.magnitude;
                if (d > max) max = d;
            }
            return max + RadiusMargin;
        }

        /// <summary>接管预制体根上的 AD 控制器（幂等）。Global Control 模式下不需要材质列表；
        /// 但要求渲染器身上的 AD 材质关键字挂对路（One=主场景 / Two=战场），否则写了全局也没人读。</summary>
        private static bool Prepare(GameObject root, ref Stage stage, AdvancedDissolveKeywords.GlobalControlID controlId)
        {
            if (root == null) return false;
            if (stage != null && stage.Root == root && stage.Prepared) return true;

            // 校验：渲染器身上要有 AD 材质，且 Global Control ID 关键字对准本路（用户定案分路口径）。
            // 关键字没挂对=转换菜单没跑/跑的是旧版——写了全局属性材质不读，画面必然不动。
            int expected = (int)controlId;
            int found = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    if (!m.shader.name.StartsWith(AdShaderPrefix)) continue;
                    found++;
                    if (!m.HasProperty(GlobalControlKeywordFloat) ||
                        m.GetInt(GlobalControlKeywordFloat) != expected)
                    {
                        Debug.LogError($"[StageDissolve] 材质 {m.name} 的 Global Control ID 不是 {controlId}"
                            + "——重跑 Tools/主场景/AD 材质/转换 MainMode 与 BattleMode 材质");
                        return false;
                    }
                }
            }
            if (found == 0)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogError($"[StageDissolve] {root.name} 没有 AD 材质——重跑"
                        + " Tools/主场景/AD 材质/转换 MainMode 与 BattleMode 材质，过渡退化为直接显隐");
                }
                return false;
            }

            // 接管（或补挂）控制器：Global Control 只写全局值，materials 列表不用。
            // 预制体上烘焙的静止态控制器（EveryFrame+全显）在此被切到 Manual，由过渡流程驱动。
            var c = root.GetComponent<AdvancedDissolveGeometricCutoutController>();
            if (c == null) c = root.AddComponent<AdvancedDissolveGeometricCutoutController>();
            c.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.Manual;
            c.drawGizmos = false;
            c.globalControlID = controlId;
            c.type = AdvancedDissolveKeywords.CutoutGeometricType.Sphere;
            c.count = AdvancedDissolveKeywords.CutoutGeometricCount.One;
            c.invert = true;
            c.noise = EdgeNoise;
            c.target1StartPointTransform = null;
            c.target1StartPointPosition = Vector3.zero;
            c.target1Radius = 0f;
            c.materials = null; // Global Control 分支不读列表；显式置空避免预制体残留旧引用
            c.ForceUpdateShaderData();

            stage = new Stage { Root = root, Controller = c, Prepared = true };
            Debug.Log($"[StageDissolve] {root.name}：接管控制器，Global Control ID = {controlId}");
            return true;
        }
    }
}
