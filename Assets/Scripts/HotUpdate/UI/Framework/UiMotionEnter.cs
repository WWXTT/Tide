using Cysharp.Threading.Tasks;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>
    /// 出现动效（烘焙在节点上；激活即播，失活复位）：淡入 + 缩放（+ 位移，仅非 layout 接管的节点）。
    /// 两种播放时机：
    /// - IntroOnly：仅宿主 <see cref="UiMotion"/> 入场窗口内激活才播——列表行/槽模板。槽区每次编辑
    ///   都会整列重建，行池出池也走激活；窗口外一律不播，避免"改一个数值整列闪一下"。
    /// - Always：每次激活都播——下拉面板（Template）、条件出现的保存/删除钮与费用徽标、描述条。
    /// 逐条错峰：延迟 = Delay + Stagger × 兄弟下标（列表入场自上而下依次出现）。
    /// 不生成节点、不改锚点/尺寸；位移只写 anchoredPosition 且仅当父级无布局组（ILayoutGroup）——
    /// 布局组逐帧回写位置的节点（滚动 content 的行）只做缩放与淡入。
    /// 同节点可同时挂 <see cref="UiMotionFeedback"/>（行/保存钮等 Selectable）：缩放权归本组件——
    /// 静止缩放以 <see cref="RestScale"/> 为准，入场播放期间反馈不写缩放。
    ///
    /// 文件约定见 <see cref="UiMotion"/>（一类一文件，否则烘焙进预制体会丢脚本）。
    /// </summary>
    public sealed class UiMotionEnter : MonoBehaviour
    {
        public enum Mode
        {
            IntroOnly,
            Always,
        }

        private const float StaggerCap = 0.6f;

        [Tooltip("IntroOnly=仅宿主入场窗口内激活才播（列表行/槽模板）；Always=每次激活都播（下拉面板/弹出钮）。")]
        [SerializeField] private Mode _mode = Mode.Always;

        [Tooltip("起始延迟（秒）。")]
        [SerializeField, Min(0f)] private float _delay;

        [Tooltip("逐条错峰：延迟 += 本值 × 兄弟下标（合计封顶 0.6s）。")]
        [SerializeField, Min(0f)] private float _stagger;

        [Tooltip("时长（秒，非缩放时间）。")]
        [SerializeField, Min(0.01f)] private float _duration = 0.18f;

        [Tooltip("起始位移偏移（从原位偏移处滑回；父级有布局组时忽略）。")]
        [SerializeField] private Vector2 _fromOffset;

        [Tooltip("起始缩放（相对挂载时缩放）。")]
        [SerializeField] private float _fromScale = 0.97f;

        [Tooltip("起始透明度（缺 CanvasGroup 时自动补挂）。")]
        [SerializeField, Range(0f, 1f)] private float _fromAlpha;

        [Tooltip("回弹收尾（缩放轻微过冲）——弹出按钮/徽标用。")]
        [SerializeField] private bool _overshoot;

        private RectTransform _rt;
        private CanvasGroup _group;
        private Vector2 _pos0;
        private Vector3 _scale0 = Vector3.one;
        private bool _animatePos;
        private bool _playing;
        private int _runId;

        /// <summary>
        /// 节点的设计缩放（激活时的 localScale，入场动画的基准）。同节点上的 <see cref="UiMotionFeedback"/>
        /// 以此为静止缩放，**不读"当前缩放"**——宿主首次扫补落在入场动画进行中，读到的会是起步中间值
        /// （2026-12-08 修复：行池复用后缩放卡在 0.985，滚动后行宽不一致）。
        /// </summary>
        internal Vector3 RestScale => _scale0;

        /// <summary>入场动画进行中：同节点的 <see cref="UiMotionFeedback"/> 此时不写缩放（两套动画互抢会来回跳）。</summary>
        internal bool IsPlaying => _playing;

        private void OnEnable()
        {
            if (_rt == null) _rt = (RectTransform)transform;
            // 设计位/缩放先记再判窗口：窗口外早退的行（池复用）再激活时 RestScale 也必须重新取真值
            _pos0 = _rt.anchoredPosition;
            _scale0 = _rt.localScale;
            if (_mode == Mode.IntroOnly && !IntroActive()) return; // 窗口外：原样显示

            // 有淡入才需要 CanvasGroup：优先用烘焙的（编辑器可见），缺则补挂非视觉组件
            if (_fromAlpha < 1f && _group == null) _group = GetComponent<CanvasGroup>();
            if (_fromAlpha < 1f && _group == null) _group = gameObject.AddComponent<CanvasGroup>();
            _animatePos = _fromOffset.sqrMagnitude > 0f && !IsLayoutPositioned();
            _playing = true;
            Run(++_runId, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void OnDisable()
        {
            ++_runId; // 在途动画作废
            if (!_playing || _rt == null) return;
            Restore();
        }

        private void Restore()
        {
            _playing = false;
            if (_animatePos) _rt.anchoredPosition = _pos0;
            _rt.localScale = _scale0;
            if (_group != null) _group.alpha = 1f;
        }

        private bool IntroActive()
        {
            var host = GetComponentInParent<UiMotion>(true);
            return host != null && host.IntroActive;
        }

        /// <summary>父级有布局组=位置归布局逐帧回写（行/槽/横向条内的按钮）——位移不参与。</summary>
        private bool IsLayoutPositioned()
        {
            var le = GetComponent<LayoutElement>();
            if (le != null && le.ignoreLayout) return false;
            var parent = _rt.parent;
            return parent != null && parent.GetComponent<ILayoutGroup>() != null;
        }

        private async UniTaskVoid Run(int id, CancellationToken token)
        {
            float wait = Mathf.Min(StaggerCap, _delay + _stagger * _rt.GetSiblingIndex());
            Apply(0f);
            if (wait > 0f)
            {
                await UniTask.Delay(System.TimeSpan.FromSeconds(wait), DelayType.UnscaledDeltaTime,
                    PlayerLoopTiming.Update, token);
            }
            float start = Time.unscaledTime;
            while (id == _runId && this != null && _rt != null)
            {
                float t = Mathf.Min(1f, (Time.unscaledTime - start) / _duration);
                Apply(t);
                if (t >= 1f)
                {
                    _playing = false;
                    return;
                }
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }

        private void Apply(float t)
        {
            float move = 1f - EaseOutCubic(t);
            if (_animatePos) _rt.anchoredPosition = _pos0 + _fromOffset * move;
            float s = Mathf.LerpUnclamped(_fromScale, 1f, _overshoot ? EaseOutBack(t) : EaseOutCubic(t));
            _rt.localScale = new Vector3(_scale0.x * s, _scale0.y * s, _scale0.z);
            if (_group != null) _group.alpha = Mathf.Lerp(_fromAlpha, 1f, EaseOutCubic(t));
        }

        internal static float EaseOutCubic(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

        /// <summary>回弹缓出（c1=1.70158：过冲约 10% 后回落）。</summary>
        internal static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }
    }
}
