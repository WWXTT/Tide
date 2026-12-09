using Cysharp.Threading.Tasks;
using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 主场景（Main.unity）的模式舞台导演（2026-12-08 用户定案）：把「菜单模式 MainMode」与
    /// 「战斗模式 BattleMode」的生成、显隐、相机切换收在一处。
    ///
    /// 结构约定（Main.unity，按名绑定，两个预制体都是**运行时生成**；场景里现有实例只用于调试，
    /// 代码见到就认领、不会重复生成——2026-12-08 用户说明）：
    /// - 菜单：MainMode.prefab 根节点放在 (0,0,-300)；内部含主菜单 3D 布景。立绘 catmodel
    ///   统一挂到 "Main Camera" 下、局部坐标 (1.5,-0.75,2)（2026-12-08 用户定案；场景没有就
    ///   运行时实例化 catmodel.prefab），立绘在布景显形后再单独显形。
    /// - 战斗：「Map」节点（场景根，内含 "Camera" 与 "Battlemodel"）。进战斗=打开 Map、
    ///   生成/激活 BattleMode.prefab，同时把渲染相机从 "Main Camera" 混合到 Map/Camera；
    ///   过渡期间两套模式同时在场（用户定案），过渡完成后再收起 MainMode。
    ///
    /// 相机混合由 <see cref="CameraTransition"/>（Cinemachine）执行；模型消融由
    /// <see cref="StageDissolveDirector"/>（Advanced Dissolve 球形遮罩，只管 Mainmodel/Battlemodel
    /// 两套布景）执行，本类只负责顺序与显隐。先后口径（2026-12-09 用户定案）：
    /// - 进战斗：主场景消融 + 战斗场景出现（同时）→ 挪镜头 → 装台后六边形棋格从下往上浮现
    ///   （棋格走独立 shader 不参与消融，由战斗屏装台时创建）；
    /// - 返回：棋格等非消融内容先沉底隐藏 → 战斗场景消融 → 挪镜头 → 主场景出现 → 立绘显形。
    ///
    /// 生命周期：进战斗由 <see cref="BattleStageDirector.EnterBattleAsync"/> 统一入口调用；
    /// 离战斗由 <see cref="BattleStageDirector.OnScreenActivated"/> 在「新屏不是战斗屏」时调用
    /// （这样教学局内的 Replace&lt;BattleScreen&gt; 同屏重开不会误触发退场）。
    ///
    /// 域重载关闭（Enter Play Mode Options）防跨 Play 残留：静态缓存全清（场景对象随场景重载销毁）。
    /// </summary>
    public static class SceneModeDirector
    {
        // ---- 预制体（YooAsset 地址=文件名；编辑器兜底路径与 UIScreen 同口径） ----
        public const string MenuModeAddress = "MainMode";
        public const string MenuModePath = "Assets/Art/Prefab/MainMode.prefab";
        public const string BattleModeAddress = "BattleMode";
        public const string BattleModePath = "Assets/Art/Prefab/BattleMode.prefab";
        public const string CatPrefabAddress = "catmodel";
        public const string CatPrefabPath = "Assets/Art/Prefab/catmodel.prefab";

        /// <summary>主菜单布景的生成位（用户定案 0,0,-300；场景实例已在该位时保持不动）。</summary>
        public static readonly Vector3 MenuModePosition = new Vector3(0f, 0f, -300f);

        private const string MenuInstanceName = "Mainmodel";   // 场景现有实例名（调试用）
        private const string MenuRootName = "MainMode";        // 运行时生成/改名口径
        private const string MenuAltName = "MainMode";         // 兼容已改名实例
        private const string CatNodeName = "model";            // 立绘节点名（catmodel）
        private const string MainCameraName = "Main Camera";   // 立绘挂载点（屏幕锚定）
        private const string CubismDriverTypeName = "Tide.Live2D.CubismCharacterDriver"; // AOT 侧类型全名
        private const string MapName = "Map";                  // 战斗根（含 Camera + Battlemodel）
        private const string BattleInstanceName = "Battlemodel";
        private const string BattleRootName = "BattleMode";
        private const string BattleAltName = "BattleMode";

        private static GameObject _menuMode;
        private static GameObject _battleMode;
        private static Transform _map;
        private static Transform _cat;        // MainMode 下的立绘节点缓存
        private static bool _menuIntroDone;   // 本次场景载入只播一次入场
        private static bool _inBattle;        // 战斗模式已打开（相机已在 Map/Camera）
        private static bool _busy;            // 进/退场重入防抖
        private static bool _battleModeReleased; // BattleMode 已被拆台销毁：下一场跳过「认领」直接重建
                                                 // （Destroy 延迟到帧末，同帧 Replace 会误认领正在销毁的实例）
        private static bool _catWarned;          // 立绘缺失告警只报一次

        /// <summary>主菜单布景根（null=未生成/已销毁）。过渡实现可从这里取材质做消融。</summary>
        public static GameObject MenuMode => _menuMode;

        /// <summary>战斗模式根（null=未生成/已销毁）。</summary>
        public static GameObject BattleMode => _battleMode;

        /// <summary>战斗根节点 Map（含 Camera 与 Battlemodel）。</summary>
        public static Transform Map => _map;

        /// <summary>主菜单立绘节点（catmodel；null=场景里找不到 "model"）。</summary>
        public static Transform MenuCat => _cat;

        /// <summary>立绘在 Main Camera 下的局部坐标（2026-12-08 用户定案 1.5,-0.75,2）。</summary>
        public static readonly Vector3 MenuCatLocalPosition = new Vector3(1.5f, -0.75f, 2f);

        /// <summary>是否处于战斗模式（相机已切到 Map/Camera、MainMode 已收起）。</summary>
        public static bool InBattle => _inBattle;

        /// <summary>本次场景载入的入场过渡是否已播完。</summary>
        public static bool MenuIntroDone => _menuIntroDone;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _menuMode = null;
            _battleMode = null;
            _map = null;
            _cat = null;
            _menuIntroDone = false;
            _inBattle = false;
            _busy = false;
            _battleModeReleased = false;
            _catWarned = false;
        }

        // ======================================== 对外入口 ========================================

        /// <summary>
        /// 生成/认领主菜单布景（不改显隐，供 MainMenuScreen.Build 早期调用——立绘点击入口
        /// 需要场景里已有 CubismCharacterDriver 才能挂上碰撞体回调）。缺失预制体只告警返回 null。
        /// </summary>
        public static GameObject EnsureMenuModeInstance()
        {
            if (_menuMode != null)
            {
                EnsureMenuCat(); // 每次进菜单都校正一次立绘挂点（相机下 1.5,-0.75,2）
                return _menuMode;
            }

            var existing = FindSceneRoot(MenuInstanceName) ?? FindSceneRoot(MenuAltName);
            if (existing != null)
            {
                _menuMode = existing;
                EnsureMenuCat();
                return _menuMode;
            }

            var prefab = HotUpdateAssets.Load<GameObject>(MenuModeAddress, MenuModePath);
            if (prefab == null)
            {
                Debug.LogError($"[SceneMode] MainMode 预制体缺失：YooAsset[{MenuModeAddress}] / {MenuModePath}");
                return null;
            }

            _menuMode = Object.Instantiate(prefab);
            _menuMode.name = MenuRootName;
            _menuMode.transform.position = MenuModePosition; // 预制体自带旋转，只钉生成位
            EnsureMenuCat();
            return _menuMode;
        }

        /// <summary>
        /// 主菜单入场：布景显形 → 立绘显形（先过渡后立绘，用户定案）。首次进入播两段过渡，
        /// 之后从战斗返回只保证布景/立绘可见（入场不重播）。
        /// 战斗中或退场中直接返回（由 <see cref="ExitBattleAsync"/> 负责点亮）。
        /// </summary>
        public static async UniTask EnterMenuAsync()
        {
            while (_busy) await UniTask.Yield(); // 入场/退场/进战斗在途：等它收口，别把状态踩乱
            if (_inBattle) return;
            var menu = EnsureMenuModeInstance();
            if (menu == null) return;

            // 菜单态收起战斗根 Map（2026-12-08：Map 里挂着战场相机与 Battlemodel，不收起会
            // 白渲染一份战场，且两台相机各带 AudioListener 会触发重复监听告警）。
            var sceneMap = FindSceneRoot(MapName);
            if (sceneMap != null)
            {
                _map = sceneMap.transform;
                SetActive(sceneMap, false);
            }

            if (_menuIntroDone)
            {
                SetActive(menu, true);
                SetCatVisible(true);
                return;
            }

            _menuIntroDone = true;
            _busy = true;
            try
            {
                // 布景先在场（AD 消融要对它的渲染器取包围盒），立绘后显
                SetCatVisible(false);
                SetActive(menu, true);
                await StageDissolveDirector.MenuIntroAsync(menu, MainCameraPosition(),
                    StageDissolveDirector.IntroSeconds);
                await CatAppearAsync(); // 立绘只做显隐/缩放（Live2D 自定义着色器不进 AD）
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// 进战斗：打开 Map（出现 Battlemodel）→ AD 消融（两套模式同时在场，播完为止）→
        /// 相机 Main Camera→Map/Camera → 收起 MainMode。消融播完才挪镜头（2026-12-09 用户定案，
        /// 取代旧的「相机延后 0.3s 与消融并行」）。最后一步收起是为了战斗视口里不残留菜单布景
        /// （Map 相机看不到它，但省渲染）。
        /// 时长（2026-12-09 用户定案「每条切换流程共加 1s 表现时间」）：进战斗流程的 +1s 加在 AD 消融
        /// 这一拍（<see cref="StageDissolveDirector.EnterSeconds"/>）；挪镜头与棋格浮起时长未改。
        /// </summary>
        public static async UniTask EnterBattleAsync()
        {
            while (_busy) await UniTask.Yield(); // 入场过渡在途：等它播完再切战斗（否则 Show<BattleScreen> 会在无 Map 时进来）
            if (_inBattle) return;
            _busy = true;
            try
            {
                EnsureMap();
                if (_map != null) SetActive(_map.gameObject, true);
                var battle = EnsureBattleMode();
                if (battle != null) SetActive(battle, true);

                // 过渡期间两套模式都在场（用户定案）：Mainmodel 与 Battlemodel 同时被 AD 球形遮罩扫过。
                // 2026-12-09 用户定案改序：先把 AD 消融播完（主场景消失、战场出现），再挪镜头；
                // 六边形棋格不参与消融——战斗屏装台（本方法返回后）才创建并自下浮现。
                var origin = MainCameraPosition();
                await StageDissolveDirector.BattleEnterAsync(_menuMode, battle, origin,
                    StageDissolveDirector.EnterSeconds);
                await CameraTransition.BlendMainToCameraAsync();
                StageDissolveDirector.CompleteBattleEnter(); // 收起 Mainmodel（此时已被遮罩全隐）
                _inBattle = true;
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// 出战斗（2026-12-09 用户定案四拍）：① 六边形棋格等非消融内容先沉底隐藏 → ② 战斗场景消融
        /// （Battlemodel 从战场相机位置向外隐去）→ ③ 相机 Map/Camera→Main Camera → ④ 主场景出现
        /// （Mainmodel 从主相机位置向外长出）后立绘显形 → 拆台并关闭 Map。
        /// 拆台放在最后：Battlemodel 实例（含棋盘）要等消融/镜头走完才销毁。
        /// 时长（2026-12-09 用户定案「每条切换流程共加 1s 表现时间」）：返回流程的 +1s 平分给两拍 AD，
        /// ②④ 各 <see cref="StageDissolveDirector.ReturnSeconds"/>；①沉底与 ③挪镜头时长未改。
        /// </summary>
        public static async UniTask ExitBattleAsync()
        {
            while (_busy) await UniTask.Yield(); // 进战斗/退场在途：排队，避免相机与 Map 被两边同时改
            if (!_inBattle) return;
            _busy = true;
            try
            {
                SetCatVisible(false); // 立绘随主场景在末拍显形（先布景后立绘，与入场同序）；菜单相机停渲期间它本就不可见

                // ① 非 AD 内容先沉底隐藏（棋格走独立 shader 不参与消融）
                await BattleStageDirector.SinkStageContentAsync();

                // ② 战斗场景消融：球心=战场相机（玩家当前视角）
                await StageDissolveDirector.BattleHideAsync(_battleMode, BattleCameraPosition(),
                    StageDissolveDirector.ReturnSeconds);

                // ③ 挪镜头（Mainmodel 仍是收起态：主场景要等镜头到位才出现）
                await CameraTransition.BlendCameraToMainAsync();

                // ④ 主场景出现：Mainmodel 从主相机位置向外长出，布景显形后立绘再显
                var menu = EnsureMenuModeInstance();
                if (menu != null)
                {
                    SetActive(menu, true);
                    await StageDissolveDirector.MenuRevealAsync(menu, MainCameraPosition(),
                        StageDissolveDirector.ReturnSeconds);
                    await CatAppearAsync();
                }

                StageDissolveDirector.CompleteBattleExit(); // 收起 Battlemodel、Mainmodel 置全显
                BattleStageDirector.DismountBoard();
                StageDissolveDirector.ReleaseBattle();
                if (_map != null) SetActive(_map.gameObject, false);
                _inBattle = false;
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// 战斗根 Map：优先认领场景节点（含未激活），缺失才运行时新建（新根 identity，
        /// 战场相机/棋盘由调用方保证存在；调试场景缺件时只降级不抛）。
        /// </summary>
        public static Transform EnsureMap()
        {
            if (_map != null) return _map;
            var existing = FindSceneRoot(MapName);
            _map = existing != null ? existing.transform : new GameObject(MapName).transform;
            return _map;
        }

        /// <summary>
        /// 战斗模式根：认领 Map 下已有的 "Battlemodel"/"BattleMode"（含未激活），
        /// 缺失才实例化 BattleMode.prefab 到 Map 下（local 0，与场景手摆位一致）。
        /// 返回 null=预制体缺失（战斗屏回落旧 BattleStage.prefab 装台）。
        /// BattleMode 每次拆台即销毁（见 <see cref="BattleStageDirector.DismountBoard"/>），
        /// 所以已释放的下一场直接重建，不再回头认领同帧正在销毁的僵尸实例。
        /// </summary>
        public static GameObject EnsureBattleMode()
        {
            if (_battleMode != null) return _battleMode;

            var map = EnsureMap();
            if (map == null) return null;

            if (_battleModeReleased)
            {
                _battleModeReleased = false;
                return CreateBattleMode(map);
            }

            var existing = FindChild(map, BattleInstanceName) ?? FindChild(map, BattleAltName);
            if (existing != null)
            {
                _battleMode = existing.gameObject;
                return _battleMode;
            }

            return CreateBattleMode(map);
        }

        /// <summary>BattleMode 实例即将被拆台销毁：清缓存并标记下一场重建
        /// （BattleStageDirector.DismountBoard 调；Destroy 是帧末生效，不能靠 fake-null 判断）。</summary>
        public static void ReleaseBattleMode()
        {
            _battleMode = null;
            _battleModeReleased = true;
        }

        private static GameObject CreateBattleMode(Transform map)
        {
            var prefab = HotUpdateAssets.Load<GameObject>(BattleModeAddress, BattleModePath);
            if (prefab == null)
            {
                Debug.LogWarning($"[SceneMode] BattleMode 预制体缺失：YooAsset[{BattleModeAddress}] / {BattleModePath}"
                    + "——回落 BattleStage.prefab 装台");
                return null;
            }

            _battleMode = Object.Instantiate(prefab, map, false);
            _battleMode.name = BattleRootName;
            _battleMode.transform.localPosition = Vector3.zero;
            _battleMode.transform.localRotation = Quaternion.identity;
            return _battleMode;
        }

        // ======================================== 内部 ========================================

        private static void SetActive(GameObject go, bool on)
        {
            if (go != null && go.activeSelf != on) go.SetActive(on);
        }

        /// <summary>立绘显隐（节点缺失时静默——立绘不是流程必需品）。</summary>
        private static void SetCatVisible(bool on)
        {
            if (_cat == null) EnsureMenuCat();
            if (_cat == null) return;
            if (_cat.gameObject.activeSelf != on) _cat.gameObject.SetActive(on);
        }

        /// <summary>
        /// 立绘挂点校正（2026-12-08 用户定案：model 实例化到 Main Camera 下，局部坐标 1.5,-0.75,2）：
        /// - 场景里已有立绘（可能在 MainMode 内，也可能已被摆到相机下）→ 认领并挂到相机下；
        /// - 一只都没有 → 运行时实例化 catmodel.prefab 到相机下；
        /// - 多出来的（例如 MainMode 预制体里自带的一只）→ 停用，避免同屏两只猫；
        /// - 改完父/位后调 CubismCharacterDriver.RebaseSwayOrigin（反射，AOT 侧方法），
        ///   否则驱动的 LateUpdate 会按 Awake 缓存把模型写回旧世界位。
        /// </summary>
        private static void EnsureMenuCat()
        {
            var camGo = FindSceneRoot(MainCameraName);
            if (camGo == null)
            {
                if (!_catWarned) { _catWarned = true; Debug.LogWarning("[SceneMode] 场景没有 Main Camera——立绘挂载跳过"); }
                return;
            }
            var cam = camGo.transform;

            // 优先保留已在相机下的那只；其余收进 extras 后停用
            Transform chosen = null;
            var extras = new System.Collections.Generic.List<Transform>();
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t == null || t.name != CatNodeName || !HasCubismDriver(t)) continue;
                if (chosen == null || (t.parent == cam && chosen.parent != cam))
                {
                    if (chosen != null) extras.Add(chosen);
                    chosen = t;
                }
                else
                {
                    extras.Add(t);
                }
            }

            if (chosen == null)
            {
                var prefab = HotUpdateAssets.Load<GameObject>(CatPrefabAddress, CatPrefabPath);
                if (prefab == null)
                {
                    if (!_catWarned) { _catWarned = true; Debug.LogError($"[SceneMode] 立绘预制体缺失：{CatPrefabPath}"); }
                    return;
                }
                var go = Object.Instantiate(prefab, cam, false);
                go.name = CatNodeName;
                chosen = go.transform;
            }
            else if (chosen.parent != cam)
            {
                chosen.SetParent(cam, false); // 保局部值；下一步直接钉坐标
            }

            chosen.localPosition = MenuCatLocalPosition;
            RebaseCatAnchor(chosen);
            _cat = chosen;

            foreach (var extra in extras)
            {
                if (extra == null || extra == chosen || !extra.gameObject.activeSelf) continue;
                extra.gameObject.SetActive(false);
                Debug.LogWarning($"[SceneMode] 发现多余立绘 \"{extra.name}\"（父={extra.parent?.name}）——已停用，"
                    + "请从 MainMode.prefab 或场景里删掉重复的一只");
            }
        }

        /// <summary>触发 CubismCharacterDriver 重采样晃动零点（AOT 类型，按全名反射调用）。</summary>
        private static void RebaseCatAnchor(Transform cat)
        {
            foreach (var mb in cat.GetComponents<MonoBehaviour>())
            {
                if (mb == null || mb.GetType().FullName != CubismDriverTypeName) continue;
                var mi = mb.GetType().GetMethod("RebaseSwayOrigin",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (mi != null) mi.Invoke(mb, null);
                else Debug.LogWarning("[SceneMode] CubismCharacterDriver 缺 RebaseSwayOrigin——AOT 程序集未更新？");
                return;
            }
        }

        /// <summary>节点上是否挂 CubismCharacterDriver（AOT 侧类型，热更侧按全名反射判真）。</summary>
        private static bool HasCubismDriver(Transform t)
        {
            foreach (var mb in t.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb.GetType().FullName == CubismDriverTypeName) return true;
            }
            return false;
        }

        /// <summary>立绘出现（用户定案：只做显隐/缩放，不换 AD 材质）：0.25s 从 92% 缩放到原尺寸。</summary>
        private static async UniTask CatAppearAsync()
        {
            if (_cat == null) EnsureMenuCat();
            if (_cat == null) return;
            SetCatVisible(true);

            var target = _cat.localScale;
            if (target.sqrMagnitude <= 0f) return;
            var from = target * 0.92f;
            _cat.localScale = from;

            const float dur = 0.25f;
            float t = 0f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                _cat.localScale = Vector3.LerpUnclamped(from, target, Mathf.SmoothStep(0f, 1f, k));
                await UniTask.Yield();
            }
            _cat.localScale = target;
        }

        /// <summary>消融球心：主菜单相机世界位（进战斗/菜单入场都用它，保证「从主相机位置出发」）。</summary>
        private static Vector3 MainCameraPosition()
        {
            var go = FindSceneRoot(MainCameraName);
            if (go != null) return go.transform.position;
            return _menuMode != null ? _menuMode.transform.position : Vector3.zero;
        }

        /// <summary>返程消融球心：战场相机世界位（玩家当前视角），缺相机回落主相机位。</summary>
        private static Vector3 BattleCameraPosition()
        {
            if (_map != null)
            {
                foreach (var cam in _map.GetComponentsInChildren<Camera>(true))
                    if (cam != null && cam.name == "Camera") return cam.transform.position;
            }
            return MainCameraPosition();
        }

        /// <summary>场景根节点按名查找（含未激活）。只认场景根，避免命中预制体内部的同名子件。</summary>
        private static GameObject FindSceneRoot(string name)
        {
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t == null || t.parent != null || t.name != name) continue;
                return t.gameObject;
            }
            return null;
        }

        /// <summary>子层级按名查找（含未激活；深度优先，名字唯一约定同 UIScreen 的按名绑定）。</summary>
        private static Transform FindChild(Transform root, string name)
        {
            if (root == null) return null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == root) continue;
                if (t.name == name) return t;
            }
            return null;
        }
    }
}
