using Cysharp.Threading.Tasks;
using Unity.Cinemachine;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// Main Camera → Camera（Map 下的战场相机）的 Cinemachine 过渡（2026-12-08 新增：装 com.unity.cinemachine 包）。
    ///
    /// 场景约定（Main.unity，与 BattleStageDirector 同一套按名绑定，两相机均为场景手调、位姿以序列化值为准）：
    /// - "Main Camera"：菜单相机（FOV 60，depth 5，Tag=MainCamera，渲染在最上层）；
    /// - "Camera"：战场相机（FOV 25，depth 0，Skybox 清屏 + 后处理，Map 的子节点）。
    ///
    /// 结构（运行时懒建：brain 挂 "Camera"，两台虚拟相机为场景根临时节点，不新增序列化场景对象）：
    /// - VCam_Menu：位姿/FOV 快照自 "Main Camera"（priority 10，菜单态 live 相机）；
    /// - VCam_Battle：位姿/FOV 快照自 "Camera"（priority 0/20 切换触发 blend）；
    /// 过渡期间由 brain 驱动 "Camera" 的位姿/FOV，终点=其场景手调值（只在 Play 态写入，场景文件不受影响）。
    ///
    /// 渲染权切换：向战场过渡时禁用 "Main Camera" 的 Camera 组件（GameObject 保持激活），
    /// "Camera"（Skybox+后处理）成为唯一渲染相机；回菜单混合结束后再恢复 Main Camera。
    /// 两台相机都挂 AudioListener（场景各一枚）：渲染权切换时同步切监听权，避免双监听告警/叠音。
    /// 相机属性与 Brain 控制权：本类只读两台真实相机的场景值做快照，不改清屏/FOV 等序列化属性。
    ///
    /// 调用方：<see cref="SceneModeDirector"/> 进/出战斗时 await；返回 false=场景缺件未过渡
    /// （非 Main.unity 的调试场景），调用方据此决定是否继续收/亮模式。
    /// </summary>
    public static class CameraTransition
    {
        private const string MainCameraName = "Main Camera";   // 菜单相机（Main.unity 手调）
        private const string BattleCameraName = "Camera";      // 战场相机（Map 下，Main.unity 手调）
        private const string MenuVcamName = "VCam_Menu";       // 运行时快照虚拟相机（菜单位姿）
        private const string BattleVcamName = "VCam_Battle";   // 运行时快照虚拟相机（战场位姿）
        private const int MenuPriority = 10;                   // 菜单态 live 优先级
        private const int BattlePriority = 20;                 // 战场态 live 优先级（高于菜单即触发混合）

        private static CinemachineBrain _brain;      // 挂在战场相机上的 brain（过渡驱动器）
        private static CinemachineCamera _menuVcam;  // 菜单位姿虚拟相机
        private static CinemachineCamera _battleVcam;// 战场位姿虚拟相机
        private static Camera _mainCam;              // "Main Camera"（只读其位姿/FOV，过渡期禁用其渲染）
        private static Camera _battleCam;            // "Camera"（brain 宿主，快照源）
        private static AudioListener _mainListener;  // 菜单相机监听（过渡期关）
        private static AudioListener _battleListener;// 战场相机监听（过渡期开）
        private static bool _blending;               // 过渡重入防抖

        /// <summary>是否正在混合（SceneModeDirector 的时序探针用）。</summary>
        public static bool Blending => _blending;

        /// <summary>域重载关闭（Enter Play Mode Options）防跨 Play 残留：清全部静态缓存
        /// （与 BattleStageDirector.ResetStatics 同款；临时 vcam 节点随场景卸载销毁）。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _brain = null;
            _menuVcam = null;
            _battleVcam = null;
            _mainCam = null;
            _battleCam = null;
            _mainListener = null;
            _battleListener = null;
            _blending = false;
        }

        /// <summary>
        /// 从 Main Camera 过渡到 Camera（战场相机）。seconds=混合时长（秒，EaseInOut）。
        /// 行为：立即禁用 Main Camera 渲染与它的 AudioListener → brain 把 "Camera" 从菜单位姿/FOV
        /// 平滑混到战场位姿/FOV；结束时 "Camera" 停在自身场景手调值（=VCam_Battle 快照）。
        /// 缺件（非 Main.unity 的调试场景）告警并返回 false，不改任何相机状态。
        /// </summary>
        public static async UniTask<bool> BlendMainToCameraAsync(float seconds = 1.5f)
        {
            if (!BlendStart(seconds, out var delayMs)) return false;
            try
            {
                _mainCam.enabled = false;                // 战场相机接管渲染（Skybox+后处理，本就是 depth 0 底层）
                if (_mainListener != null) _mainListener.enabled = false;
                if (_battleListener != null) _battleListener.enabled = true;
                _menuVcam.Priority = MenuPriority;       // 菜单 vcam 回基准优先级（反向过渡后曾升到 BattlePriority）
                _battleVcam.Priority = MenuPriority - 1; // 战场 vcam 暂低于菜单
                await UniTask.NextFrame();               // 等 brain 先把 VCam_Menu 设为 live（首帧无 live 时切换不产生混合）
                _battleVcam.Priority = BattlePriority;   // 触发 Menu → Battle 混合
                await UniTask.Delay(delayMs);
                return true;
            }
            finally { _blending = false; }
        }

        /// <summary>
        /// 反向过渡：Camera（战场）→ Main Camera（菜单）。混合期间 Main Camera 保持禁用，
        /// 结束后恢复其渲染与监听——"Camera" 混回菜单位姿/FOV 与 Main Camera 画面一致，切换无缝。
        /// </summary>
        public static async UniTask<bool> BlendCameraToMainAsync(float seconds = 1.5f)
        {
            if (!BlendStart(seconds, out var delayMs)) return false;
            try
            {
                _battleVcam.Priority = MenuPriority - 1; // 战场 vcam 回基准（低优先级）
                _menuVcam.Priority = BattlePriority;     // 触发 Battle → Menu 混合（菜单 vcam 升为 live）
                await UniTask.Delay(delayMs);
                _mainCam.enabled = true;                 // 混合完成再恢复菜单相机渲染（避免混合中双相机叠画）
                if (_mainListener != null) _mainListener.enabled = true;
                if (_battleListener != null) _battleListener.enabled = false;
                return true;
            }
            finally { _blending = false; }
        }

        /// <summary>混合前置：解析/懒建 Cinemachine 结构 + 设混合曲线 + 重入防抖。</summary>
        private static bool BlendStart(float seconds, out int delayMs)
        {
            delayMs = Mathf.Max(0, (int)(seconds * 1000));
            if (!EnsureSetup()) return false;
            if (_blending)
            {
                Debug.LogWarning("[CameraTransition] 过渡进行中，忽略重入");
                return false;
            }
            _blending = true;
            _brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, seconds);
            return true;
        }

        /// <summary>懒建 brain 与两台快照虚拟相机；任一相机缺失（非 Main.unity）返回 false。</summary>
        private static bool EnsureSetup()
        {
            if (_brain != null && _menuVcam != null && _battleVcam != null
                && _mainCam != null && _battleCam != null) return true;

            _mainCam = FindCamera(MainCameraName);
            _battleCam = FindCamera(BattleCameraName);
            if (_mainCam == null || _battleCam == null)
            {
                Debug.LogWarning($"[CameraTransition] 场景缺相机（需 '{MainCameraName}' 与 '{BattleCameraName}'）——过渡停用");
                return false;
            }

            _mainListener = _mainCam.GetComponent<AudioListener>();
            _battleListener = _battleCam.GetComponent<AudioListener>();

            _brain = _battleCam.GetComponent<CinemachineBrain>();
            if (_brain == null) _brain = _battleCam.gameObject.AddComponent<CinemachineBrain>();

            _menuVcam = CreateSnapshotVcam(MenuVcamName, _mainCam);
            _battleVcam = CreateSnapshotVcam(BattleVcamName, _battleCam);
            _menuVcam.Priority = MenuPriority;       // 菜单态起始 live
            _battleVcam.Priority = MenuPriority - 1; // 战场初始低于菜单（0）
            return true;
        }

        /// <summary>建一台无 Follow/LookAt 的静态虚拟相机：位姿/FOV/远近裁剪面快照自源相机。
        /// 不做子父级（brain 宿主与 vcam 挂同一层级会形成位姿回写环路）。</summary>
        private static CinemachineCamera CreateSnapshotVcam(string name, Camera source)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            var vcam = go.AddComponent<CinemachineCamera>();
            vcam.Lens.FieldOfView = source.fieldOfView;
            vcam.Lens.NearClipPlane = source.nearClipPlane;
            vcam.Lens.FarClipPlane = source.farClipPlane;
            return vcam;
        }

        /// <summary>按名找已启用相机（场景相机均非 prefab 实例、名唯一；inactive 相机不参与过渡）。
        /// Map 收起时战场相机会是 inactive——调用方必须先打开 Map 再过渡。</summary>
        private static Camera FindCamera(string name)
        {
            foreach (var cam in Camera.allCameras)
                if (cam.name == name) return cam;
            return null;
        }
    }
}
