using System.Collections;
using System.Collections.Generic;
using System.Text;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Physics;
using Live2D.Cubism.Rendering;
using UnityEngine;

namespace Tide.Live2D
{
    /// <summary>
    /// 主界面 Live2D 开销 A/B 测试：同一个 Play 会话里依次测"全开 / 只关渲染 / 再关物理 / 全关"，
    /// 每阶段采 <see cref="_sampleFrames"/> 帧的帧时长，输出 avg / p50 / p95 / p99 / max 与每帧 GC 分配。
    ///
    /// 为什么要四个阶段：只有"全开 vs 全关"分不清钱花在哪。
    ///   全开 − 只关渲染        ≈ GPU（透明叠层填充 + 绘制）
    ///   只关渲染 − 再关物理    ≈ 物理 CPU（physics3.json 的 39 条链）
    ///   再关物理 − 全关        ≈ Cubism 参数写回 + 网格更新 + 本驱动的 CPU
    ///   全开 − 全关            = 总开销
    ///
    /// 用法：挂到 Main 场景任意常驻物体上（或模型自己身上），勾 Run On Start，Play，看 Console。
    /// 注意：
    ///  - 测量期间临时关掉 vsync / 解除 targetFrameRate，避免被 60 帧上限压平；测完恢复。
    ///  - 编辑器里跑的数字含编辑器开销，绝对值只作参考；**要上线数字请打 Development Build 再跑一次**。
    ///  - 只关渲染那一档是把 178 个 MeshRenderer 关掉，Cubism 的网格更新照常跑，所以 CPU 不被削。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Live2DBenchmark : MonoBehaviour
    {
        [Header("目标")]
        /// <summary>要测的模型根节点（CubismModel 所在物体）；留空自动在场景里找第一个。</summary>
        [SerializeField]
        private GameObject _model;

        [Header("采样")]
        [SerializeField]
        private bool _runOnStart = true;

        /// <summary>
        /// 进场后等多久才开始（秒）。别设 0：Launch 场景切主菜单、配置装载、带调用栈的 Debug.Log
        /// 全挤在开头几秒，会把第一档（全开）的 p99/max 顶到几十毫秒——那不是 Live2D 的开销。
        /// </summary>
        [SerializeField, Range(0f, 30f)]
        private float _startDelaySeconds = 6f;

        /// <summary>每个阶段开始前先空转的秒数（丢掉初始化/热机帧）。</summary>
        [SerializeField, Range(0f, 5f)]
        private float _settleSeconds = 1f;

        /// <summary>每个阶段采样的帧数。默认 600 帧 ≈ 10s@60fps。</summary>
        [SerializeField, Range(60, 3000)]
        private int _sampleFrames = 600;

        private CubismPhysicsController _physics;
        private MeshRenderer[] _meshes;

        private void Start()
        {
            if (_runOnStart)
            {
                StartCoroutine(RunAfterDelay());
            }
        }

        private IEnumerator RunAfterDelay()
        {
            var end = Time.unscaledTime + Mathf.Max(0f, _startDelaySeconds);

            while (Time.unscaledTime < end)
            {
                yield return null;
            }

            yield return Run();
        }

        [ContextMenu("跑一次 A/B 测试")]
        private void RunFromMenu()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[Live2D Benchmark] 只能在 Play 模式跑。");

                return;
            }

            StopAllCoroutines();
            StartCoroutine(Run());
        }

        private CubismModel ResolveModel()
        {
            if (_model != null)
            {
                var typed = _model.GetComponent<CubismModel>();

                return typed != null ? typed : _model.GetComponentInChildren<CubismModel>(true);
            }

            return FindAnyObjectByType<CubismModel>();
        }

        private IEnumerator Run()
        {
            var model = ResolveModel();

            if (model == null)
            {
                Debug.LogError("[Live2D Benchmark] 场景里找不到 CubismModel。");

                yield break;
            }

            var root = model.gameObject;

            // 如果测试脚本本身挂在模型内部，"全关"那一步会把它一起关掉（协程直接终止）。
            if (root.transform == transform || transform.IsChildOf(root.transform))
            {
                Debug.LogError("[Live2D Benchmark] 本组件在模型层级内部：全关阶段会把自己也禁用。"
                    + "请把它挂到模型外部的常驻物体（如 GameManager）上。");

                yield break;
            }

            _physics = model.GetComponentInChildren<CubismPhysicsController>(true);
            _meshes = model.GetComponentsInChildren<MeshRenderer>(true);

            var wasActive = root.activeSelf;
            var wasPhysics = _physics != null && _physics.enabled;
            var wasVsync = QualitySettings.vSyncCount;
            var targetFps = Application.targetFrameRate;

            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;

            var sb = new StringBuilder();

            sb.Append("[Live2D Benchmark] 模型=").Append(root.name)
                .Append("  drawables=").Append(model.Drawables.Length)
                .Append("  meshRenderer=").Append(_meshes.Length)
                .Append("  物理=").Append(_physics != null ? "有" : "无")
                .Append("  采样=").Append(_sampleFrames).Append(" 帧/阶段");

            Debug.Log(sb.ToString());

            var stages = new List<(string name, Stats stats)>();

            // ---- 1) 全开 ----
            SetRendering(true);
            SetPhysics(true);
            root.SetActive(true);
            yield return Settle();

            Stats full = null;
            yield return Measure(s => full = s);
            stages.Add(("全开", full));

            // ---- 2) 只关渲染（Cubism 网格更新照跑，物理照跑） ----
            SetRendering(false);
            yield return Settle();

            Stats noDraw = null;
            yield return Measure(s => noDraw = s);
            stages.Add(("关渲染", noDraw));

            // ---- 3) 再关物理 ----
            SetPhysics(false);
            yield return Settle();

            Stats noPhysics = null;
            yield return Measure(s => noPhysics = s);
            stages.Add(("关渲染+关物理", noPhysics));

            // ---- 4) 全关 ----
            root.SetActive(false);
            yield return Settle();

            Stats off = null;
            yield return Measure(s => off = s);
            stages.Add(("全关", off));

            // ---- 还原 ----
            SetRendering(true);
            SetPhysics(wasPhysics);
            root.SetActive(wasActive);
            QualitySettings.vSyncCount = wasVsync;
            Application.targetFrameRate = targetFps;

            Report(stages, _meshes.Length, model);
        }

        /// <summary>
        /// 只开关 MeshRenderer，不动 Cubism 的更新链：这样"关渲染"那一档 CPU 与全开一致，
        /// 差值才是纯 GPU（填充/绘制）。
        /// </summary>
        private void SetRendering(bool enabled)
        {
            if (_meshes == null)
            {
                return;
            }

            for (var i = 0; i < _meshes.Length; i++)
            {
                if (_meshes[i] != null)
                {
                    _meshes[i].enabled = enabled;
                }
            }
        }

        private void SetPhysics(bool enabled)
        {
            if (_physics != null)
            {
                _physics.enabled = enabled;
            }
        }

        private IEnumerator Settle()
        {
            var end = Time.unscaledTime + _settleSeconds;

            while (Time.unscaledTime < end)
            {
                yield return null;
            }
        }

        private IEnumerator Measure(System.Action<Stats> onDone)
        {
            var stats = new Stats(_sampleFrames);
            var last = Time.unscaledTime;

            // 先空一帧，避免把上一阶段的状态切换帧算进来。
            yield return null;
            last = Time.unscaledTime;

            for (var i = 0; i < _sampleFrames; i++)
            {
                var before = System.GC.GetAllocatedBytesForCurrentThread();

                yield return null;

                var now = Time.unscaledTime;
                var ms = (now - last) * 1000f;
                last = now;

                var gc = System.GC.GetAllocatedBytesForCurrentThread() - before;
                stats.Add(ms, gc);
            }

            onDone?.Invoke(stats);
        }

        private void Report(List<(string name, Stats stats)> stages, int meshCount, CubismModel model)
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine("[Live2D Benchmark] 结果（每帧时长，越小越好；vsync 已临时关闭）");
            sb.AppendLine("  阶段                 avg(ms)   p50    p95    p99    max    GC(KB/帧)");

            foreach (var stage in stages)
            {
                var s = stage.stats;
                sb.AppendFormat("  {0,-18}{1,8:0.00}{2,8:0.00}{3,8:0.00}{4,8:0.00}{5,8:0.00}{6,11:0.0}",
                    stage.name, s.Average, s.P50, s.P95, s.P99, s.Max, s.GcPerFrame / 1024f);
                sb.AppendLine();
            }

            var full = stages[0].stats;
            var noDraw = stages[1].stats;
            var noPhysics = stages[2].stats;
            var off = stages[3].stats;

            sb.AppendLine();
            sb.AppendFormat("  GPU（绘制/填充）     ≈ {0,6:0.00} ms   全开 − 关渲染", full.Average - noDraw.Average).AppendLine();
            sb.AppendFormat("  物理 CPU             ≈ {0,6:0.00} ms   关渲染 − 关渲染+关物理", noDraw.Average - noPhysics.Average).AppendLine();
            sb.AppendFormat("  Cubism+驱动 CPU      ≈ {0,6:0.00} ms   关渲染+关物理 − 全关", noPhysics.Average - off.Average).AppendLine();
            sb.AppendFormat("  合计                 ≈ {0,6:0.00} ms   全开 − 全关", full.Average - off.Average).AppendLine();
            sb.AppendLine();

            sb.AppendFormat("  全开 avg {0:0.00} ms ≈ {1:0.0} fps；全关 avg {2:0.00} ms ≈ {3:0.0} fps；"
                + " drawables={4}，MeshRenderer={5}（URP Cubism 合批开启时 draw call 会被压到个位数）",
                full.Average, 1000f / Mathf.Max(0.01f, full.Average),
                off.Average, 1000f / Mathf.Max(0.01f, off.Average),
                model.Drawables.Length, meshCount);

            Debug.Log(sb.ToString());
        }

        private sealed class Stats
        {
            private readonly List<float> _ms;
            private readonly int _capacity;

            public long GcBytes { get; private set; }
            public float Max { get; private set; }

            public Stats(int capacity)
            {
                _capacity = capacity;
                _ms = new List<float>(capacity);
            }

            public void Add(float ms, long gcBytes)
            {
                _ms.Add(ms);
                GcBytes += gcBytes;

                if (ms > Max)
                {
                    Max = ms;
                }
            }

            public float Average
            {
                get
                {
                    if (_ms.Count == 0)
                    {
                        return 0f;
                    }

                    var sum = 0f;

                    for (var i = 0; i < _ms.Count; i++)
                    {
                        sum += _ms[i];
                    }

                    return sum / _ms.Count;
                }
            }

            public float GcPerFrame
            {
                get { return _ms.Count == 0 ? 0f : (float)GcBytes / _ms.Count; }
            }

            public float P50
            {
                get { return Percentile(0.50f); }
            }

            public float P95
            {
                get { return Percentile(0.95f); }
            }

            public float P99
            {
                get { return Percentile(0.99f); }
            }

            private float Percentile(float p)
            {
                if (_ms.Count == 0)
                {
                    return 0f;
                }

                var sorted = new List<float>(_ms);
                sorted.Sort();

                var index = Mathf.Clamp((int)(sorted.Count * p) - 1, 0, sorted.Count - 1);

                return sorted[index];
            }
        }
    }
}
