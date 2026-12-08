using Cysharp.Threading.Tasks;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>
    /// 按压反馈（宿主 <see cref="UiMotion"/> 运行时自动补挂，不烘焙；同节点与 Button 各收各的指针事件）：
    /// 悬停放大 / 按下缩小 / 松手回弹，阻尼弹簧从当前值起步——中途换态无跳变；
    /// 下拉（TMP_Dropdown）额外把右侧箭头翻转 180°。
    ///
    /// 不占颜色：Button 的 ColorTint（悬停提亮/按下压暗）照常生效，本组件只动
    /// 目标图（按钮本体 / 滑条与滚动条手柄）的 localScale。幅度按面积自适应：
    /// 小按钮 5%，宽行（宽>400）收到 0.6%——行贴着滚动视口边，放大过多会被遮罩裁掉圆角。
    /// 禁用/失活一律复位到挂载时的缩放。
    ///
    /// 静止缩放的口径：目标节点上若有 <see cref="UiMotionEnter"/>（行/保存钮/下拉面板等），以它的
    /// <see cref="UiMotionEnter.RestScale"/> 为准，且入场播放期间不写缩放——宿主扫补落在入场动画中途时，
    /// "当前缩放"是起步中间值，当静止值会让行池复用后卡在 0.985（2026-12-08 修复）。
    /// 没有入场组件的目标（普通按钮/滑条手柄）挂载时无人动它的缩放，直接读当前值。
    ///
    /// 文件约定见 <see cref="UiMotion"/>（一类一文件，否则烘焙进预制体会丢脚本）。
    /// </summary>
    public sealed class UiMotionFeedback : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        // 弹簧参数（半隐式欧拉，dt 上限 1/30 防卡顿帧过冲）：阻尼比≈0.6——到位带轻微过冲
        private const float HoverStiffness = 900f;
        private const float HoverDamping = 40f;
        private const float PressStiffness = 2600f;
        private const float PressDamping = 64f;
        private const float SettleEpsilon = 0.0004f;
        private const float WideWidth = 400f;

        private Selectable _selectable;
        private RectTransform _target;
        private UiMotionEnter _enter;                 // 目标节点上的入场动效（缺=null）：缩放权归它
        private Vector3 _restScale = Vector3.one;
        private float _hoverScale = 1.04f;
        private float _pressScale = 0.96f;
        private bool _hover;
        private bool _pressed;
        private bool _running;
        private bool _resync;                         // 入场刚让出缩放权：下一帧从当前缩放重新起步
        private float _s = 1f; // 相对挂载时缩放的倍率
        private float _vel;
        private int _runId;

        // 下拉箭头翻转
        private TMP_Dropdown _dropdown;
        private RectTransform _arrow;
        private bool _expanded;
        private float _arrowAngle;

        /// <summary>补挂入口（宿主节流调用；幂等）：返回本次新挂数（探针/断言口）。</summary>
        internal static int AttachAll(Transform root, ref Selectable[] buffer)
        {
            int n = Selectable.allSelectableCount;
            if (buffer.Length < n) buffer = new Selectable[Mathf.Max(n, 64)];
            int count = Selectable.AllSelectablesNoAlloc(buffer);
            int added = 0;
            for (int i = 0; i < count; i++)
            {
                var s = buffer[i];
                if (s == null || !s.transform.IsChildOf(root)) continue; // 只管本屏子树
                if (s.GetComponent<UiMotionFeedback>() != null) continue;
                RectTransform target;
                float hover, press;
                if (!TryResolve(s, out target, out hover, out press)) continue;
                var fb = s.gameObject.AddComponent<UiMotionFeedback>();
                fb.Setup(s, target, hover, press);
                added++;
            }
            return added;
        }

        /// <summary>Selectable → 反馈目标与幅度（数据层可断言的纯规则）。</summary>
        private static bool TryResolve(Selectable s, out RectTransform target, out float hover, out float press)
        {
            target = null;
            hover = 1f;
            press = 1f;
            if (s is TMP_InputField) return false;    // 输入框：打字时缩放晃眼
            if (s.targetGraphic == null) return false; // 无目标图=纯点击捕获面

            var slider = s as Slider;
            if (slider != null)
            {
                target = slider.handleRect;            // 滑条：只放大手柄
                if (target == null) return false;
                hover = 1.18f;
                press = 1.3f;
                return true;
            }
            var scrollbar = s as Scrollbar;
            if (scrollbar != null)
            {
                target = scrollbar.handleRect;
                if (target == null) return false;
                hover = 1.2f;
                press = 1.2f;
                return true;
            }

            var toggle = s as Toggle;
            if (toggle != null && s.GetComponentInParent<TMP_Dropdown>(true) != null) return false; // 下拉列表项：不缩放
            target = s.transform as RectTransform;
            if (target == null) return false;

            hover = target.rect.width > WideWidth ? 1.006f
                : 1f + Mathf.Min(0.05f, 3.45f / Mathf.Sqrt(Mathf.Max(1f, target.rect.width * target.rect.height)));
            press = 1f - (0.6f * (hover - 1f) + 0.012f);
            return true;
        }

        internal void Setup(Selectable owner, RectTransform target, float hover, float press)
        {
            _selectable = owner;
            _target = target;
            _enter = target.GetComponent<UiMotionEnter>();
            _restScale = _enter != null ? _enter.RestScale : target.localScale;
            _hoverScale = hover;
            _pressScale = press;
            _dropdown = owner as TMP_Dropdown;
            if (_dropdown != null) _arrow = transform.Find("Arrow") as RectTransform; // 烘焙箭头节点（按名，缺=不翻转）
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsUsable()) return;
            _hover = true;
            StartLoop();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hover = false;
            StartLoop();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;
            if (!IsUsable()) return;
            _pressed = true;
            StartLoop();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!_pressed) return;
            _pressed = false;
            StartLoop();
        }

        private void OnDisable()
        {
            ++_runId;
            _running = false;
            _resync = false;
            _hover = false;
            _pressed = false;
            _s = 1f;
            _vel = 0f;
            if (_target != null) _target.localScale = _restScale;
        }

        // 下拉收起不经过本节点的指针事件（点选项时事件落在列表项上）——逐帧读 IsExpanded 补发
        private void Update()
        {
            if (_dropdown == null) return;
            bool expanded = _dropdown.IsExpanded;
            if (expanded == _expanded) return;
            _expanded = expanded;
            StartLoop();
        }

        private bool IsUsable() => this != null && _selectable != null && _selectable.IsInteractable();

        /// <summary>当前缩放相对静止缩放的倍率（静止缩放 x 为 0 的退化情形按 1 计）。</summary>
        private float CurrentRatio() => _restScale.x > Mathf.Epsilon ? _target.localScale.x / _restScale.x : 1f;

        private void StartLoop()
        {
            if (_target == null) return;
            if (!_running)
            {
                // 从当前值起步（外部可能写过缩放），速度清零=静置后重新起跳
                _s = CurrentRatio();
                _vel = 0f;
                _running = true;
            }
            Run(++_runId, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid Run(int id, CancellationToken token)
        {
            while (true)
            {
                // 换态/失活会让 _runId 前移：旧循环静默退场——_running 归新循环独管，这里不动
                if (id != _runId || this == null || _target == null)
                {
                    if (id == _runId) _running = false;
                    return;
                }
                // 同节点的入场动画持有缩放权：它播完之前不写，播完后从当时的缩放重新起步
                if (_enter != null && _enter.IsPlaying)
                {
                    _resync = true;
                    await UniTask.Yield(PlayerLoopTiming.Update, token);
                    continue;
                }
                if (_resync)
                {
                    _resync = false;
                    _s = CurrentRatio();
                    _vel = 0f;
                }
                float dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
                bool usable = IsUsable();
                bool pressed = _pressed && usable;
                float goal = pressed ? _pressScale : _hover && usable ? _hoverScale : 1f;

                _vel += (goal - _s) * (pressed ? PressStiffness : HoverStiffness) * dt;
                _vel *= Mathf.Exp(-(pressed ? PressDamping : HoverDamping) * dt);
                _s += _vel * dt;
                _target.localScale = new Vector3(_restScale.x * _s, _restScale.y * _s, _restScale.z);

                bool arrowSettled = StepArrow(dt);
                if (Mathf.Abs(goal - _s) < SettleEpsilon && Mathf.Abs(_vel) < SettleEpsilon * 8f && arrowSettled)
                {
                    _target.localScale = _restScale * goal; // 落位到目标值（消除残差）
                    _running = false;
                    return;
                }
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }

        /// <summary>下拉箭头朝展开态缓动（指数趋近）；到位返回 true。无箭头恒 true。</summary>
        private bool StepArrow(float dt)
        {
            if (_arrow == null) return true;
            float goal = _expanded ? 180f : 0f;
            _arrowAngle += (goal - _arrowAngle) * (1f - Mathf.Exp(-22f * dt));
            _arrow.localEulerAngles = new Vector3(0f, 0f, _arrowAngle);
            if (Mathf.Abs(goal - _arrowAngle) < 0.3f)
            {
                _arrowAngle = goal;
                _arrow.localEulerAngles = new Vector3(0f, 0f, goal);
                return true;
            }
            return false;
        }
    }
}
