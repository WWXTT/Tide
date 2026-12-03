#if UNITY_EDITOR
using Live2D.Cubism.Core;
using Live2D.Cubism.Rendering;
using UnityEditor;
using UnityEngine;

namespace Tide.Live2D.EditorTools
{
    /// <summary>
    /// 编辑器内逐帧预览 Live2D 动作（不进入 Play 模式）。
    ///
    /// 为什么不直接用 Animator / Animation 窗口：
    ///   1. OW 模式的动作由 <see cref="Live2D.Cubism.Framework.Motion.CubismMotionController"/> 用 PlayableGraph 播，
    ///      而它 OnEnable 明确要求 <c>Animator.runtimeAnimatorController == null</c>；
    ///      给 Animator 挂 controller 会让动作控制器直接 return，运行时反而不播。
    ///   2. 编辑模式下 <see cref="Live2D.Cubism.Framework.CubismUpdateController"/> 只执行
    ///      <c>NeedsUpdateOnEditing == true</c> 的组件（只有 RenderController 是 true，物理/姿势/表情都是 false），
    ///      所以 Animation 窗口改了参数值也不会重算模型，看起来"没反应"。
    ///
    /// 这里的做法：用 <see cref="AnimationClip.SampleAnimation"/> 把曲线写进 CubismParameter.Value，
    /// 再调 <see cref="CubismModel.ForceUpdateNow"/>（SDK 注释里写明给编辑器用）强制 Core 重算，
    /// 最后让 <see cref="CubismRenderController.OnLateUpdate"/> 刷新网格。
    ///
    /// 限制：物理（头发/衣服/袖子）在编辑模式不跑，所以预览里这些是静止的；要连物理一起看只能进 Play 模式。
    /// </summary>
    public sealed class CubismMotionPreviewWindow : EditorWindow
    {
        [SerializeField] private GameObject _target;
        [SerializeField] private AnimationClip _clip;
        [SerializeField, Range(0f, 1f)] private float _normalizedTime;
        [SerializeField] private bool _playing;
        [SerializeField] private float _speed = 1f;

        private double _lastTick;
        private float[] _savedValues;
        private GameObject _savedTarget;

        [MenuItem("Tools/Live2D/动作预览")]
        private static void Open()
        {
            var window = GetWindow<CubismMotionPreviewWindow>("Live2D 动作预览");
            window.minSize = new Vector2(380f, 190f);
        }

        private void OnEnable()
        {
            _lastTick = EditorApplication.timeSinceStartup;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            Restore();
        }

        private void OnEditorUpdate()
        {
            if (!_playing || _clip == null || _clip.length <= 0f)
            {
                return;
            }

            var now = EditorApplication.timeSinceStartup;
            var deltaTime = (float)(now - _lastTick);
            _lastTick = now;

            _normalizedTime += deltaTime * Mathf.Max(0.01f, _speed) / _clip.length;

            if (_normalizedTime >= 1f)
            {
                _normalizedTime -= 1f;
            }

            Sample();
            Repaint();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField(
                "1) 把挂 CubismModel 的模型根节点拖进来；2) 拖一条 Cubism 生成的动作 .anim。\n"
                + "物理（头发/衣服）在编辑模式不跑，预览里这部分是静止的。",
                EditorStyles.wordWrappedLabel);

            EditorGUILayout.Space();

            var newTarget = (GameObject)EditorGUILayout.ObjectField("模型根节点", _target, typeof(GameObject), true);
            var newClip = (AnimationClip)EditorGUILayout.ObjectField("动作剪辑", _clip, typeof(AnimationClip), false);

            if (newTarget != _target || newClip != _clip)
            {
                Restore();
                _target = newTarget;
                _clip = newClip;
                _normalizedTime = 0f;
                Save();
                Sample();
            }

            using (new EditorGUI.DisabledScope(_clip == null))
            {
                EditorGUI.BeginChangeCheck();
                _normalizedTime = EditorGUILayout.Slider("进度", _normalizedTime, 0f, 1f);

                if (EditorGUI.EndChangeCheck())
                {
                    Sample();
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(_playing ? "暂停" : "播放", GUILayout.Height(22f)))
                    {
                        _playing = !_playing;
                        _lastTick = EditorApplication.timeSinceStartup;
                    }

                    if (GUILayout.Button("回到 0", GUILayout.Height(22f)))
                    {
                        _normalizedTime = 0f;
                        Sample();
                    }

                    GUILayout.Label("速度", GUILayout.Width(32f));
                    _speed = GUILayout.HorizontalSlider(_speed, 0.1f, 2f, GUILayout.Width(120f));
                }

                if (_clip != null)
                {
                    EditorGUILayout.LabelField(
                        "时间",
                        string.Format("{0:0.000} / {1:0.000} s", _normalizedTime * _clip.length, _clip.length));
                }
            }

            if (_target != null && ResolveModel() == null)
            {
                EditorGUILayout.HelpBox("这个物体（及其子物体）上没有 CubismModel。", MessageType.Warning);
            }
        }

        /// <summary>记录预览前的参数值，关闭窗口/换模型时恢复，避免把场景里的模型留在半路姿势。</summary>
        private void Save()
        {
            _savedTarget = _target;
            _savedValues = null;

            var model = ResolveModel();

            if (model == null)
            {
                return;
            }

            var parameters = model.Parameters;
            _savedValues = new float[parameters.Length];

            for (var i = 0; i < parameters.Length; i++)
            {
                _savedValues[i] = parameters[i].Value;
            }
        }

        private void Restore()
        {
            if (_savedTarget == null || _savedValues == null)
            {
                return;
            }

            var model = ResolveModel();

            if (model != null)
            {
                var parameters = model.Parameters;
                var count = Mathf.Min(parameters.Length, _savedValues.Length);

                for (var i = 0; i < count; i++)
                {
                    parameters[i].Value = _savedValues[i];
                }

                ForceUpdate(model);
            }

            _savedValues = null;
            _savedTarget = null;
        }

        private CubismModel ResolveModel()
        {
            if (_target == null)
            {
                return null;
            }

            var model = _target.GetComponent<CubismModel>();

            return model != null ? model : _target.GetComponentInChildren<CubismModel>();
        }

        private void Sample()
        {
            if (_target == null || _clip == null)
            {
                return;
            }

            var model = ResolveModel();

            if (model == null)
            {
                return;
            }

            _clip.SampleAnimation(_target, _clip.length * _normalizedTime);
            ForceUpdate(model);
        }

        private static void ForceUpdate(CubismModel model)
        {
            model.ForceUpdateNow();

            var renderController = model.GetComponent<CubismRenderController>();

            if (renderController == null)
            {
                renderController = model.GetComponentInChildren<CubismRenderController>();
            }

            if (renderController != null)
            {
                renderController.OnLateUpdate();
            }

            SceneView.RepaintAll();
        }
    }
}
#endif
