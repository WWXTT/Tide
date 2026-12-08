using Cysharp.Threading.Tasks;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>
    /// 勾选打钩弹跳：挂在 Toggle 的勾选图（Checkmark）上，值由关变开时缩放 0.4→峰值→1。
    /// 逐帧读 <see cref="Toggle.isOn"/> 而非订阅 onValueChanged——行池重绑会 RemoveAllListeners，
    /// 订阅式会被顺手清掉；轮询只在值翻转那一帧起跳，平时零成本。
    /// 下拉列表项的勾选图同款：列表展开时选中项的钩自弹一下=指明当前选择。
    ///
    /// 文件约定见 <see cref="UiMotion"/>（一类一文件，否则烘焙进预制体会丢脚本）。
    /// </summary>
    public sealed class UiMotionPop : MonoBehaviour
    {
        [Tooltip("时长（秒，非缩放时间）。")]
        [SerializeField, Min(0.01f)] private float _duration = 0.26f;

        [Tooltip("起始缩放倍率。")]
        [SerializeField] private float _from = 0.4f;

        [Tooltip("过冲峰值倍率（前 60% 时间冲到峰值，后 40% 回落到 1）。")]
        [SerializeField] private float _peak = 1.3f;

        private RectTransform _rt;
        private Toggle _toggle;
        private Vector3 _scale0 = Vector3.one;
        private bool _wasOn;
        private bool _warned;
        private int _runId;

        private void OnEnable()
        {
            if (_rt == null) _rt = (RectTransform)transform;
            if (_toggle == null) _toggle = GetComponentInParent<Toggle>(true);
            if (_toggle == null)
            {
                if (!_warned) Debug.LogWarning($"[UiMotion] UiMotionPop 节点 {name} 的父链上没有 Toggle——不弹跳（检查预制体）");
                _warned = true;
                return; // 逐帧早退（Update 里 _toggle==null 直接返回），不自我禁用——免得反复激活刷警告
            }
            _scale0 = _rt.localScale;
            _wasOn = _toggle.isOn;
        }

        private void OnDisable()
        {
            ++_runId;
            if (_rt != null) _rt.localScale = _scale0;
        }

        private void Update()
        {
            if (_toggle == null) return;
            bool on = _toggle.isOn;
            if (on && !_wasOn) Play();
            _wasOn = on;
        }

        private void Play()
        {
            Run(++_runId, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid Run(int id, CancellationToken token)
        {
            float start = Time.unscaledTime;
            while (id == _runId && this != null && _rt != null)
            {
                float t = Mathf.Min(1f, (Time.unscaledTime - start) / _duration);
                float s = t < 0.6f
                    ? Mathf.Lerp(_from, _peak, UiMotionEnter.EaseOutCubic(t / 0.6f))
                    : Mathf.Lerp(_peak, 1f, (t - 0.6f) / 0.4f);
                _rt.localScale = new Vector3(_scale0.x * s, _scale0.y * s, _scale0.z);
                if (t >= 1f) return;
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }
    }
}
