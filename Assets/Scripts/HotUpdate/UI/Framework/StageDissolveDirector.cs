using AmazingAssets.AdvancedDissolve;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 主场景双模式的 Advanced Dissolve 模型消融（2026-12-08 用户定案，晚间改用 Global Control）：
    /// 过渡作用在 **Mainmodel 与 Battlemodel 的渲染器本身**，用 AD 的几何球形遮罩从主相机位置
    /// 向外扩散——Mainmodel 逐渐隐藏、Battlemodel 逐渐显示；返回时逆向。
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
    ///
    /// 球形遮罩语义（AD 源码 Core.cginc）：invert=false = **只显示球内**（球外裁掉），
    /// invert=true = **隐藏球内**。所以：
    /// 入场=Mainmodel 用 false、半径 0→R（从相机向外长出）；
    /// 进战斗=Mainmodel 用 true（从相机向外隐藏）、Battlemodel 用 false（从相机向外显示）；
    /// 返回=同进战斗，半径 R→0 即逆向；静止态=true + 半径 0（不裁任何东西）。
    ///
    /// 调用时序由 <see cref="SceneModeDirector"/> 负责（含相机混合延后 0.3s），本类只做
    /// 「校验材质关键字 → 播半径」。
    /// </summary>
    public static class StageDissolveDirector
    {
        /// <summary>默认消融时长（秒）。</summary>
        public const float DefaultSeconds = 1.2f;
        /// <summary>消融开始到相机混合开始的延后（秒，用户定案 0.3）。</summary>
        public const float CameraDelaySeconds = 0.3f;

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

        // ======================================== 对外：三拍 ========================================

        /// <summary>首次进主界面：Mainmodel 从主相机位置向外长出（球内可见 → 半径 0→R）。</summary>
        public static async UniTask MenuIntroAsync(GameObject menuRoot, Vector3 origin, float seconds = DefaultSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID)) return;
            await TweenAsync(origin, 0f, 1f, seconds, menuInvert: false, battleInvert: false);
        }

        /// <summary>切战场：Mainmodel 从相机向外隐藏、Battlemodel 从相机向外显示（半径 0→R）。
        /// 相机混合由调用方在 0.3s 后自行启动，与本消融并行。</summary>
        public static async UniTask BattleEnterAsync(GameObject menuRoot, GameObject battleRoot, Vector3 origin,
            float seconds = DefaultSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID) | !Prepare(battleRoot, ref _battle, BattleGlobalControlID)) return;
            await TweenAsync(origin, 0f, 1f, seconds, menuInvert: true, battleInvert: false);
        }

        /// <summary>返回主界面：半径 R→0，Mainmodel 反向显形、Battlemodel 反向消失（逆向）。
        /// 调用前 Mainmodel 必须已 SetActive(true)。</summary>
        public static async UniTask BattleExitAsync(GameObject menuRoot, GameObject battleRoot, Vector3 origin,
            float seconds = DefaultSeconds)
        {
            if (!Prepare(menuRoot, ref _menu, MenuGlobalControlID) | !Prepare(battleRoot, ref _battle, BattleGlobalControlID)) return;
            await TweenAsync(origin, 1f, 0f, seconds, menuInvert: true, battleInvert: false);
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

        private static async UniTask TweenAsync(Vector3 origin, float from, float to, float seconds,
            bool menuInvert, bool battleInvert)
        {
            float menuRadius = RadiusFor(_menu, origin);
            float battleRadius = RadiusFor(_battle, origin);

            Setup(_menu, origin, menuRadius, menuInvert, from);
            Setup(_battle, origin, battleRadius, battleInvert, from);

            if (seconds > 0f)
            {
                float t0 = Time.realtimeSinceStartup;
                while (true)
                {
                    float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / seconds);
                    float t = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, k));
                    SetRadius(_menu, menuRadius * t);
                    SetRadius(_battle, battleRadius * t);
                    if (k >= 1f) break;
                    await UniTask.Yield();
                }
            }

            SetRadius(_menu, menuRadius * to);
            SetRadius(_battle, battleRadius * to);
            Settle();
        }

        private static void Setup(Stage s, Vector3 origin, float radius, bool invert, float startT)
        {
            if (s == null || s.Controller == null) return;
            var c = s.Controller;
            c.type = AdvancedDissolveKeywords.CutoutGeometricType.Sphere;
            c.count = AdvancedDissolveKeywords.CutoutGeometricCount.One;
            c.updateMode = AdvancedDissolveGeometricCutoutController.UpdateMode.EveryFrame;
            c.invert = invert;
            c.noise = EdgeNoise;
            c.target1StartPointTransform = null;
            c.target1StartPointPosition = origin;
            c.target1Radius = radius * Mathf.Clamp01(startT);
            c.ForceUpdateShaderData();
        }

        private static void SetRadius(Stage s, float radius)
        {
            if (s == null || s.Controller == null) return;
            s.Controller.target1Radius = radius;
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
