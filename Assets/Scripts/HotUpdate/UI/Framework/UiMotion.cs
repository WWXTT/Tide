using Cysharp.Threading.Tasks;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>
    /// UI 动效宿主（2026-12-08 EffectUI 试点；用户定案：动效走 UniTask 补间——从当前值平滑过渡，
    /// 资源包 UltimateCleanGUIPack 只出形状图/图标）。挂在屏根，职责两件：
    /// ① 进屏入场：整屏淡入（根 CanvasGroup）+ 开启入场窗口——窗口内激活的
    ///    <see cref="UiMotionEnter"/>（IntroOnly 模式）才播放出现动效；
    /// ② 按压反馈扫补：0.25s 节流遍历子树 Selectable，给缺 <see cref="UiMotionFeedback"/> 的
    ///    补挂（含运行时实例化的列表行/槽克隆体——烘焙节点与克隆体同一套手感，
    ///    同 <see cref="UiClickSfxAutoAttach"/> 的扫补口径）。
    ///
    /// 边界（与"UI 只绑定不生成"同源）：动效**不生成任何节点**、不改锚点/尺寸/兄弟序；
    /// 只动 localScale / CanvasGroup.alpha / 非 layout 接管节点的 anchoredPosition，
    /// **不写 Graphic.color**——选中态/焦点态配色仍由各屏代码独占。
    /// 根节点的位置与缩放归 <see cref="SafeAreaFitter"/> 接管，本组件不碰。
    /// 时间口径=非缩放时间（Time.unscaledTime），不受 timeScale 影响。
    ///
    /// 文件约定：动效四件（UiMotion / UiMotionFeedback / UiMotionEnter / UiMotionPop）**一类一文件**——
    /// Unity 只为"类名=文件名"的 MonoBehaviour 生成 MonoScript，多个类挤在一个 .cs 里时
    /// 其余类能运行时 AddComponent，但烘焙进预制体会存成 {fileID: 0} 丢失脚本（2026-12-08 踩坑）。
    /// </summary>
    public sealed class UiMotion : MonoBehaviour
    {
        private const float ScanIntervalSec = 0.25f;

        [Header("进屏入场")]
        [Tooltip("整屏淡入时长（秒，非缩放时间）。")]
        [SerializeField, Min(0f)] private float _fadeIn = 0.22f;

        [Tooltip("入场窗口（秒，自整屏淡入结束起算）：窗口内激活的 IntroOnly 出现动效才播放——"
                 + "窗口后的槽区重建/筛选刷新不重播，防逐键编辑时整列闪烁。")]
        [SerializeField, Min(0f)] private float _introHold = 0.45f;

        [Header("按压反馈")]
        [Tooltip("给子树全部 Selectable 补挂按压反馈（输入框/无目标图的 Selectable/下拉列表项除外）。")]
        [SerializeField] private bool _attachFeedback = true;

        private CanvasGroup _rootGroup;
        private float _introUntil = float.NegativeInfinity;
        private float _nextScanAt;
        private int _runId;
        private Selectable[] _buffer = new Selectable[64];

        /// <summary>入场窗口内：子节点 <see cref="UiMotionEnter"/>（IntroOnly 模式）此刻激活是否播放出现动效。</summary>
        public bool IntroActive => isActiveAndEnabled && Time.unscaledTime < _introUntil;

        private void OnEnable()
        {
            // 根 CanvasGroup：优先用预制体烘焙的（编辑器可见），缺则补挂非视觉组件
            if (_rootGroup == null) _rootGroup = GetComponent<CanvasGroup>();
            if (_rootGroup == null) _rootGroup = gameObject.AddComponent<CanvasGroup>();
            _introUntil = Time.unscaledTime + _fadeIn + _introHold;
            _nextScanAt = 0f;
            FadeIn(++_runId, _fadeIn, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void OnDisable()
        {
            ++_runId; // 在途淡入作废
            if (_rootGroup != null) _rootGroup.alpha = 1f; // 复用/再激活不留半透明
        }

        private void Update()
        {
            if (!_attachFeedback) return;
            if (Time.unscaledTime < _nextScanAt) return;
            _nextScanAt = Time.unscaledTime + ScanIntervalSec;
            UiMotionFeedback.AttachAll(transform, ref _buffer);
        }

        /// <summary>整屏淡入：OnEnable 同步置 0（实例化当帧即生效，无首帧全显闪现）。</summary>
        private async UniTaskVoid FadeIn(int id, float duration, CancellationToken token)
        {
            if (_rootGroup == null) return;
            if (duration <= 0f)
            {
                _rootGroup.alpha = 1f;
                return;
            }
            _rootGroup.alpha = 0f;
            float start = Time.unscaledTime;
            while (true)
            {
                float t = Mathf.Min(1f, (Time.unscaledTime - start) / duration);
                if (id != _runId || _rootGroup == null) return;
                _rootGroup.alpha = UiMotionEnter.EaseOutCubic(t);
                if (t >= 1f) return;
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
    }
}
