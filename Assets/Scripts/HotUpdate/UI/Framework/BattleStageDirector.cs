using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 战场舞台导演（2026-10-03；2026-12-08 主场景双模式改版）：负责战场棋盘的装台/拆台与
    /// 主光源日出，并把「进/出战斗」的场景时序转交 <see cref="SceneModeDirector"/>。
    ///
    /// 场景约定（Main.unity）：
    /// - 菜单 = MainMode.prefab（运行时生成到 (0,0,-300)），含主菜单布景与立绘；
    /// - 战斗 = Map 节点（场景根）下的 Camera + Battlemodel（BattleMode.prefab，运行时生成/认领）；
    /// - 主光源 "Directional Light" 烘在 BattleMode 的 Env 下（Map 收起时是 inactive，按层级找）；
    /// - 战场相机 = Map/Camera（本类只读其位姿/FOV/清屏，不写序列化属性）；
    /// - 菜单黑洞 "BlackHole" 仍作主菜单背景，由 UIManager.Activate 的舞台钩子开关。
    ///
    /// 进战斗时序（2026-12-08 用户定案；2026-12-09 改序）：打开 Map（出现 Battlemodel）→ AD 消融
    /// 播完（主场景消融、战斗场景出现）→ 相机 Main Camera→Map/Camera → 收起 MainMode，然后才
    /// Show&lt;BattleScreen&gt;。这一步在 <see cref="EnterBattleAsync"/> 里完成；战斗屏 OnEnter 只做装台③④：
    /// 认领/生成 BattleMode（Board 无格则代码拼格）→ 格位/道具/行/环境挂载 → 棋格自下浮现 + 主光日出。
    /// 六边形棋格走独立 shader 不参与消融，所以装台在相机到位之后——棋格出现即「从下往上浮现」。
    ///
    /// 退场时序（2026-12-09 用户定案，由 SceneModeDirector.ExitBattleAsync 驱动）：
    /// <see cref="SinkStageContentAsync"/>（棋格等非消融内容沉底隐藏）→ 战斗场景消融 → 相机混合
    /// → 主场景出现 → <see cref="DismountBoard"/>。
    ///
    /// 2026-10-24 战场 3D 定案：相机位姿/FOV/清屏与主光强度/环境光一律以场景序列化值为准
    /// （v7 装台定档+快照还原整链退役，本类对相机只读）；仅保留主光角度 -20°↔45° 过渡
    /// （只写 x，不动手调的 yaw/roll）。
    /// </summary>
    public static class BattleStageDirector
    {
        // ---- 过渡参数（只保留主光日出；相机混合时长在 CameraTransition 的默认参数） ----
        private const float BattleLightX = 45f;     // ④ 战场高角
        private const float LightUpSeconds = 1.2f;  // ④ 日出时长

        private const string BlackHoleName = "BlackHole";
        private const string LightName = "Directional Light";
        private const string BattleCameraName = "Camera";
        private const string EnvName = "Env";        // 战场环境节点（降落平台=AD 消融负责，退场不沉底）

        /// <summary>开场演出件容器节点名（BattleMode.prefab 根下，容器常开——见 <see cref="OpeningRoot"/>）。</summary>
        public const string OpeningName = "Opening";

        private static readonly int HorizonId = Shader.PropertyToID("_HorizonScale");

        private static Renderer _blackHole;          // 相机下的黑洞球体（MeshRenderer）
        private static Material _blackHoleMat;       // 实例材质（renderer.material，改视界不污染资产）
        private static float _menuHorizonScale = MenuHorizonScale; // 首次解析时读材质烘焙值（与 BlackHole.mat 同源）
        private static Transform _light;             // 主光源（BattleMode/Env 下，Map 收起时 inactive）
        private static Camera _worldCam;             // 战场相机（Map/Camera；位姿/FOV/清屏全程场景控制，本类只读）
        private static GameObject _stageRoot;        // 战场总根（=BattleMode；认领或运行时生成）
        private static GameObject _boardRoot;        // 棋盘 Board 节点（stage 子节点；缺失=stage 自身）
        private static Transform _mapRoot;           // 战斗根「Map」（含 Camera/Battlemodel）
        private static bool _mounting;               // 装台重入防抖

        /// <summary>Map 下允许参与退场沉底隐藏的挂件根名（每场重建、拆台时销毁）：优先权光条根、
        /// 回落态环境根。名单外的 Map 子节点（battle-post-volume 等常驻件、自管理生命周期的
        /// 特效/单位根）不参与——见 <see cref="SinkStageContentAsync"/>。</summary>
        private static readonly string[] SinkableMapRoots = { "fx-priority-bars", "EnvRoot" };

        private const float MenuHorizonScale = 0.0067f; // 菜单常态视界（BlackHole.mat 烘焙值同源；
        // 2026-10-24 按 FOV 60→20 等比 0.02×20/60，菜单 FOV 再改须同步重算）

        /// <summary>世界相机（战场点击射线/3D→屏幕投影用；装台前可能 null——调用方判空）。</summary>
        public static Camera WorldCam => _worldCam;

        /// <summary>域重载关闭（Enter Play Mode Options）防跨 Play 残留：进 Play 早期清全部静态缓存。
        /// SubsystemRegistration 早于场景加载/UIBootstrap.OnEnable——上局已销毁的黑洞材质/引用
        /// 绝不漏进本局（2026-10-03 实机踩坑：MissingReference on Material）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _blackHole = null;
            _blackHoleMat = null;
            _light = null;
            _worldCam = null;
            _boardRoot = null;
            _stageRoot = null;
            _mapRoot = null;
            _mounting = false;
        }

        // ======================================== 舞台分发（UIManager.Activate 挂点） ========================================

        /// <summary>界面装屏后的舞台态分发：主菜单=黑洞态；战场自行装台（OnEnter 时序）；其它屏隐藏黑洞。
        /// 新屏不是战斗屏时，顺带把场景从战斗模式切回菜单模式（沉底隐藏→消融→相机混合→
        /// 主场景出现/关闭 Map/拆台）——
        /// 放在这里而不是 BattleScreen.OnExit，是为了让教学局的 Replace&lt;BattleScreen&gt; 同屏重开
        /// 不触发退场（2026-12-08）。
        /// 编辑态（场景载入/重编译 UIBootstrap 也会走 Show）不导演——免改脏场景、免编辑态材质实例泄漏。</summary>
        public static void OnScreenActivated(UIScreen screen)
        {
            if (!Application.isPlaying) return;
            if (screen is MainMenuScreen) ShowMenuStage();
            else if (screen is BattleScreen) { /* 装台由 BattleScreen.OnEnter → MountBoardAndDawnAsync 驱动 */ }
            else HideBlackHole();

            if (!(screen is BattleScreen)) SceneModeDirector.ExitBattleAsync().Forget();
        }

        /// <summary>菜单舞台：黑洞可见（视界回常态）。主光源归 BattleMode 所有（Map 收起时不参与菜单）。</summary>
        public static void ShowMenuStage()
        {
            if (!ResolveBlackHole()) return;
            _blackHole.gameObject.SetActive(true);
            if (_blackHoleMat == null)
                _blackHoleMat = _blackHole.material; // 材质实例中途被销毁（异常路径）→ 从渲染器重取
            if (_blackHoleMat != null)
                _blackHoleMat.SetFloat(HorizonId, _menuHorizonScale);
        }

        /// <summary>立即隐藏黑洞（非战场的其它界面）。</summary>
        public static void HideBlackHole()
        {
            if (!ResolveBlackHole()) return;
            _blackHole.gameObject.SetActive(false);
        }

        // ======================================== 进战场（场景时序转交 SceneModeDirector） ========================================

        /// <summary>进战斗统一入口（木桩/联机/教学/挑战同口）：打开 Map + 相机混合 + 收起菜单布景
        /// （细节在 <see cref="SceneModeDirector.EnterBattleAsync"/>），完成后回调切战场屏。
        /// 场景缺件时 SceneModeDirector 内部降级，回调照常执行——不能把玩家卡在菜单。</summary>
        public static async UniTaskVoid EnterBattleAsync(Action onReady)
        {
            await SceneModeDirector.EnterBattleAsync();
            onReady?.Invoke();
        }

        // ======================================== 战场装台 ③④（棋盘 + 日出） ========================================

        /// <summary>装台③④：认领/生成 BattleMode（环境烘在预制体里；棋格 2026-12-09 起恢复代码创建——
        /// Board 下无格即 BattleHexBoard 按格实例化）→ 格位服务/道具/功能行/环境挂载 → 棋格自下浮现
        /// （≤0.6s，与日出并行；时机=战斗场景消融播完、相机已挪到战场之后）→ 主光源 -20°→45° 日出。
        /// 同屏重开（教学 Replace&lt;BattleScreen&gt;）先拆一次再装，防重复挂件。
        /// 注：棋格不参与 AD 消融（独立 shader）——装台前 Battlemodel 只有 Env，消融只管战斗场景布景。</summary>
        public static async UniTaskVoid MountBoardAndDawnAsync()
        {
            if (_mounting) return;
            _mounting = true;
            try
            {
                if (_stageRoot != null) DismountBoard(); // 同屏重开：清旧挂件再装

                _worldCam = ResolveBattleCamera();
                if (_worldCam == null)
                    Debug.LogWarning("[BattleStage] 找不到 Map/Camera——战场射线/后处理将拿不到相机");

                _mapRoot = SceneModeDirector.EnsureMap();
                if (_mapRoot != null) _mapRoot.gameObject.SetActive(true);

                var built = BattleHexBoard.Build(); // BattleMode（Board 无格则代码拼格；缺失回落 BattleStage.prefab）
                if (built != null)
                {
                    _stageRoot = built;
                    if (_stageRoot.transform.parent != _mapRoot)
                        _stageRoot.transform.SetParent(_mapRoot, false); // Map 是唯一父级；已在则不重挂
                    _stageRoot.SetActive(true);

                    var board = _stageRoot.transform.Find("Board");
                    var env = _stageRoot.transform.Find("Env");
                    var stairs = _stageRoot.transform.Find("Stairs");
                    _boardRoot = board != null ? board.gameObject : _stageRoot;
                    BattleBoardGrid.Mount(_boardRoot.transform);
                    BattleBoardGrid.SelfCheck(); // 数据层自检（格数/mesh/材质/格心公式）
                    BattleZoneProps.Mount(); // 特殊格道具：卡组卡堆+除外漩涡（挂 tile 下随浮起同走；墓地漩涡 2026-12-25 随墓地区移除删除）
                    BattleHudRow.Mount(); // 功能地块行（返回/结束回合，独立根）
                    BattleRevealDirector.PumpBoardReady(); // 显隐指令即时补拍（2026-11-21 教学一改版）
                    if (env != null) BattleArenaStage.Attach(env, stairs); // 预制体态：Env/Stairs 已烘焙
                    else BattleArenaStage.Mount(_mapRoot); // 回落态：运行时铺（独立 EnvRoot）
                    if (_worldCam != null)
                        Tide.RenderFX.BattlePostFx.Ensure(_worldCam, _mapRoot); // 战场后处理装配
                }

                if (_boardRoot != null)
                    BattleBoardAssemble.PlayAsync(_boardRoot.transform, _worldCam).Forget(); // 与日出并行

                // ④ 战场日出：主光源 x -20° → 45°（光源在 BattleMode/Env 下，Map 已打开）
                _light = ResolveBattleLight();
                await TweenLightX(BattleLightX, LightUpSeconds);
            }
            finally
            {
                _mounting = false;
            }
        }

        /// <summary>退场第一拍（2026-12-09 用户定案）：非消融内容先沉底隐藏——六边形棋格（独立 shader，
        /// 不参与 AD 消融）逐格沉入台面后 Board 整根隐藏。同拍下沉后隐藏的挂件根只认**每场重建**的件：
        /// 战场根下除 Board/Env/Opening 外的子节点（如被挪出 Board 的 hud-tile-*，随战场根销毁）+ Map 下的
        /// <see cref="SinkableMapRoots"/>（拆台时销毁）。不动：Map/Camera（过渡链静态引用）、战场 Env
        /// （降落平台=消融负责）、battle-post-volume 等常驻件与自管理生命周期的特效/单位根——
        /// 隐藏它们会跨场残留（后处理 Volume 靠静态引用常驻，不会重建）。
        /// 未装台（无棋盘根）直接返回。由 <see cref="SceneModeDirector.ExitBattleAsync"/> 在
        /// 战斗场景消融之前 await。</summary>
        public static async UniTask SinkStageContentAsync()
        {
            if (_boardRoot == null) return;
            var board = _boardRoot.transform;
            bool boardIsStage = _stageRoot != null && _stageRoot.transform == board; // 回落态无 Board 节点：格直接挂战场根

            var extras = new System.Collections.Generic.List<Transform>();
            if (_mapRoot != null)
                foreach (Transform child in _mapRoot)
                    if (System.Array.IndexOf(SinkableMapRoots, child.name) >= 0)
                        extras.Add(child);
            if (_stageRoot != null && !boardIsStage)
                foreach (Transform child in _stageRoot.transform)
                {
                    if (child == board) continue;        // 棋格逐格沉（BattleBoardAssemble 负责）
                    if (child.name == EnvName) continue;  // 降落平台=消融负责
                    if (child.name == OpeningName) continue; // 开场演出件容器=预制体常驻部分（演出结束即已隐藏，随根销毁）
                    extras.Add(child);
                }

            await BattleBoardAssemble.SinkAsync(board, extras);
        }

        /// <summary>战场拆台（退场相机混合完成后由 <see cref="SceneModeDirector.ExitBattleAsync"/> 调）：
        /// 清格位服务/地块特效/道具/功能行/优先权光条/环境挂载，并销毁 BattleMode 实例。
        /// 与旧版同口径「每场重建」——BattleTileFx/ZoneProps 的挂件对象都挂在棋格下，随根销毁最干净
        ///（若改成隐藏复用，这些子件会跨局累积）。Map 与 Map/Camera 保留：相机挂着 CinemachineBrain，
        /// 销毁会让过渡链的静态引用失效；下次进战斗由 SceneModeDirector 重新生成 BattleMode。</summary>
        public static void DismountBoard()
        {
            BattleTileFx.Unmount(); // 特效对象挂 tile 下随根销毁，此处只清索引
            BattleZoneProps.Unmount(); // 特殊格道具同口径（卡堆/漩涡随根销毁，运行时 mesh 显式销毁）
            BattleHudRow.Unmount(); // 功能地块行（独立根+运行时材质实例显式销毁）
            BattlePriorityGlow.Unmount(); // 优先权底部光条（Map 下独立根，显式销毁+清引用）
            BattleArenaStage.Unmount(); // 祭坛环境（Mount 态 EnvRoot 显式销毁；预制体态只清引用）
            BattleBoardGrid.Unmount();
            if (_stageRoot != null)
            {
                SceneModeDirector.ReleaseBattleMode(); // 帧末才真正销毁：先清缓存，下一场直接重建
                if (Application.isPlaying) UnityEngine.Object.Destroy(_stageRoot);
                else UnityEngine.Object.DestroyImmediate(_stageRoot);
            }
            _stageRoot = null;
            _boardRoot = null;
            _mapRoot = null;
            _light = null;
        }

        /// <summary>战斗根「Map」（含 Camera/Battlemodel；null=未装台/已关闭）——运行时临时对象收进本根。</summary>
        public static Transform MapRoot => _mapRoot;

        /// <summary>开场演出件容器（BattleMode.prefab 根下的 <see cref="OpeningName"/>；容器常开，显隐由内部各件
        /// 自己的激活位决定）：掷币硬币 coin-toss、结果浮字挂点 coin-result-text、选卡组根 deckpick-root 都烘在这里
        ///（2026-12-13 用户定案：常驻界面件烘进原预制体，代码只按名取用——激活/定位/实例化卡堆模板，
        /// 不再运行时拼装；消费方 BattleCoinToss / BattleDeckPickStage；硬币与选卡组根默认隐藏）。
        /// null=回落装台没有 BattleMode 实例或预制体被改——开场演出降级（掷币不演直接出结果、
        /// 选卡组随机兜底，由消费方各报一次错）。
        /// 容器是战场根的一部分：随 BattleMode 每场重建（状态自然复位），退场不参与沉底（见
        /// <see cref="SinkStageContentAsync"/>）。</summary>
        public static Transform OpeningRoot
            => SceneModeDirector.BattleMode != null ? SceneModeDirector.BattleMode.transform.Find(OpeningName) : null;

        // ======================================== 内部 ========================================

        /// <summary>黑洞解析（含 inactive；2026-10-13 修复：场景 BlackHole 可能默认 inactive）。
        /// 只读渲染器/材质实例，不改激活态（开关由调用方负责）。</summary>
        private static bool ResolveBlackHole()
        {
            if (_blackHole != null) return true;
            var bhGo = FindByName(BlackHoleName);
            if (bhGo == null)
            {
                Debug.LogWarning("[BattleStage] 场景缺件 BlackHole——菜单黑洞舞台停用");
                return false;
            }
            _blackHole = bhGo.GetComponent<Renderer>();
            if (_blackHole != null)
            {
                _blackHoleMat = _blackHole.material; // 实例化：运行时改视界不写回资产
                _menuHorizonScale = _blackHoleMat.GetFloat(HorizonId); // 首态即菜单常态
            }
            return _blackHole != null;
        }

        /// <summary>战场相机 = Map 下的 "Camera"（含 inactive；Map 收起时也能解析，供装台前的日志/降级）。
        /// 找不到回落 Camera.main（旧场景/调试场景）。</summary>
        private static Camera ResolveBattleCamera()
        {
            var map = SceneModeDirector.Map;
            if (map != null)
            {
                foreach (var cam in map.GetComponentsInChildren<Camera>(true))
                    if (cam != null && cam.name == BattleCameraName) return cam;
            }
            return Camera.main;
        }

        /// <summary>主光源 = BattleMode/Env 下的 "Directional Light"（Map 收起时 inactive，须含未激活查找）。</summary>
        private static Transform ResolveBattleLight()
        {
            var map = SceneModeDirector.Map;
            if (map == null) return null;
            foreach (var t in map.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == LightName) return t;
            return null;
        }

        private static GameObject FindByName(string name)
        {
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t != null && t.name == name) return t.gameObject;
            }
            return null;
        }

        /// <summary>主光源 x 缓动（y/z 冻结；fromX 归一化到 ±180 防 340→45 绕远路）。</summary>
        private static async UniTask TweenLightX(float toX, float seconds)
        {
            if (_light == null) return;
            float fromX = Mathf.DeltaAngle(0f, _light.eulerAngles.x);
            float yaw = _light.eulerAngles.y;
            float roll = _light.eulerAngles.z;
            float t0 = Time.realtimeSinceStartup;
            while (true)
            {
                if (_light == null) return; // Play 中途停止/拆台：光源引用已清，弃演
                float k = seconds <= 0f ? 1f : Mathf.Clamp01((Time.realtimeSinceStartup - t0) / seconds);
                _light.eulerAngles = new Vector3(
                    Mathf.LerpAngle(fromX, toX, Mathf.SmoothStep(0f, 1f, k)), yaw, roll);
                if (k >= 1f) break;
                await UniTask.Yield();
            }
        }
    }
}
