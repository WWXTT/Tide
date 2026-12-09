using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 棋盘浮起拼装（2026-10-13 定案 → 2026-10-23 13:00 v3 改版：出生点从「投到视锥外」
    /// （观感=自地下/画外钻入）改为**原地自下 0.2m 轻落**，总窗口 ≤0.6s；逐格时长/到达随机。
    /// 落位钉回格心公式位姿（BoardMountSmoke 坐标对拍口径不受动画影响）。
    /// 挂点：BattleStageDirector.MountBoardAndDawnAsync 取景后启动（与日出并行，FireAndForget）；
    /// BoardMountSmoke 以 Running 门禁等落位后再对拍（Running 语义保留）。中途拆台（root 销毁）自动弃演。
    ///
    /// 2026-12-09（用户定案）六边形改回代码创建、不参与 AD 消融：浮起时机=战斗场景出现并播完、
    /// 相机已挪到战场之后（战斗屏装台才建格），观感=格自台面下钻出（格顶 y=0、台面约 y=-0.18，
    /// 起点低 0.2m 已没入台面被平台挡住）；退场镜像 <see cref="SinkAsync"/>：先沉底隐藏再消融战场。
    /// </summary>
    public static class BattleBoardAssemble
    {
        /// <summary>拼装窗口上限（v3：轻落总窗口 0.6s）。</summary>
        public const float WindowSeconds = 0.6f;

        private const float DurationMin = 0.32f; // 单格轻落时长下限（速度随机=时长随机）
        private const float DurationMax = 0.5f;
        private const float DropHeight = 0.2f;   // 自下轻落高度（v3：不再画外飞入；沉底同值=没入台面）
        private const float MaxDelay = 0.12f;    // 逐格错峰上限（delay+duration ≤ 窗口）
        private const float ExtraSinkDepth = 0.6f;   // 非棋盘挂件根的沉底下沉量（不贴台面：下沉后整根隐藏）
        private const float ExtraSinkSeconds = 0.4f;  // 非棋盘挂件根的下沉时长（≤ 棋盘沉底窗口）

        /// <summary>棋盘位移动画进行中（浮起拼装 / 退场沉底；冒烟等待与按压采样门禁）。
        /// 未启动/已落位/已沉底=false。</summary>
        public static bool Running { get; private set; }

        /// <summary>逐格轻落。root 缺件直接返回（降级=静态盘，不阻塞日出）；cam 兼容保留参数（v3 不用）。</summary>
        public static async UniTask PlayAsync(Transform root, Camera cam)
        {
            if (root == null) return;

            var tiles = new List<Transform>();
            foreach (Transform child in root) tiles.Add(child);
            if (tiles.Count == 0) return;

            Running = true;
            try
            {
                var target = new Vector3[tiles.Count];
                var delay = new float[tiles.Count];
                var duration = new float[tiles.Count];
                float worstArrival = 0f;

                for (int i = 0; i < tiles.Count; i++)
                {
                    target[i] = tiles[i].localPosition; // 格心公式位（Build 摆好的终态）
                    duration[i] = Random.Range(DurationMin, DurationMax);
                    delay[i] = Random.Range(0f, Mathf.Min(MaxDelay, WindowSeconds - duration[i]));
                    worstArrival = Mathf.Max(worstArrival, delay[i] + duration[i]);
                    tiles[i].localPosition = target[i] + Vector3.down * DropHeight; // 出生=终态正下方 0.2m
                }

                float t0 = Time.realtimeSinceStartup;
                while (true)
                {
                    await UniTask.Yield();
                    if (root == null) return; // 中途拆台：实例已销毁，弃演

                    float now = Time.realtimeSinceStartup - t0;
                    bool done = true;
                    for (int i = 0; i < tiles.Count; i++)
                    {
                        if (tiles[i] == null) continue;
                        float k = Mathf.Clamp01((now - delay[i]) / duration[i]);
                        if (k < 1f) done = false;
                        float e = 1f - (1f - k) * (1f - k); // easeOut：快落缓停
                        tiles[i].localPosition = Vector3.Lerp(target[i] + Vector3.down * DropHeight, target[i], e);
                    }
                    if (done) break;
                }

                // 落位钉死：位姿回到格心公式精确值（消浮点残差，对拍口径不变）
                for (int i = 0; i < tiles.Count; i++)
                    if (tiles[i] != null)
                        tiles[i].localPosition = target[i];

                Debug.Log($"[BattleBoardAssemble][PASS] 轻落拼装 {tiles.Count} 格" +
                          $" 最晚到达={worstArrival:0.00}s（窗口 {WindowSeconds:0.0}s·v3 自下{DropHeight:0.00}m）");
            }
            finally
            {
                Running = false;
            }
        }

        /// <summary>退场沉底隐藏（2026-12-09 用户定案：非 AD 内容先沉底，再消融战场）——
        /// <see cref="PlayAsync"/> 的镜像：逐格自当前位置下沉 <see cref="DropHeight"/>（没入台面，
        /// easeIn 加速）后钉在下沉位，Board 整根隐藏；extras（Map/战场根下其它非消融挂件根）同窗口
        /// 下沉 <see cref="ExtraSinkDepth"/> 后隐藏。浮起尚在途则先等它落位（两个窗口不同帧改位）。
        /// root 缺件直接返回（降级=无沉底，不阻塞退场）。</summary>
        public static async UniTask SinkAsync(Transform root, IList<Transform> extras)
        {
            while (Running) await UniTask.Yield(); // 浮起在途：等落位再沉
            if (root == null) return;

            var tiles = new List<Transform>();
            foreach (Transform child in root) tiles.Add(child);
            var extraRoots = new List<Transform>();
            if (extras != null)
                foreach (var t in extras)
                    if (t != null) extraRoots.Add(t);
            if (tiles.Count == 0 && extraRoots.Count == 0) return;

            Running = true;
            try
            {
                int n = tiles.Count;
                var start = new Vector3[n];
                var delay = new float[n];
                var duration = new float[n];
                float worstArrival = 0f;

                for (int i = 0; i < n; i++)
                {
                    start[i] = tiles[i].localPosition; // 当前位=格心公式位（终态）
                    duration[i] = Random.Range(DurationMin, DurationMax);
                    delay[i] = Random.Range(0f, Mathf.Min(MaxDelay, WindowSeconds - duration[i]));
                    worstArrival = Mathf.Max(worstArrival, delay[i] + duration[i]);
                }
                var extraStart = new Vector3[extraRoots.Count];
                for (int i = 0; i < extraRoots.Count; i++) extraStart[i] = extraRoots[i].localPosition;

                float t0 = Time.realtimeSinceStartup;
                while (true)
                {
                    await UniTask.Yield();
                    if (root == null) return; // 中途拆台：实例已销毁，弃演

                    float now = Time.realtimeSinceStartup - t0;
                    bool done = true;
                    for (int i = 0; i < n; i++)
                    {
                        if (tiles[i] == null) continue;
                        float k = Mathf.Clamp01((now - delay[i]) / duration[i]);
                        if (k < 1f) done = false;
                        float e = k * k; // easeIn：缓起加速沉入
                        tiles[i].localPosition = Vector3.Lerp(start[i], start[i] + Vector3.down * DropHeight, e);
                    }
                    float extraK = Mathf.Clamp01(now / ExtraSinkSeconds);
                    if (extraK < 1f) done = false;
                    float extraE = extraK * extraK;
                    for (int i = 0; i < extraRoots.Count; i++)
                        if (extraRoots[i] != null)
                            extraRoots[i].localPosition = Vector3.Lerp(extraStart[i],
                                extraStart[i] + Vector3.down * ExtraSinkDepth, extraE);
                    if (done) break;
                }

                // 沉底钉位后隐藏：棋盘整根 + 挂件根（之后的消融/相机过渡期间不再渲染）
                for (int i = 0; i < n; i++)
                    if (tiles[i] != null)
                        tiles[i].localPosition = start[i] + Vector3.down * DropHeight;
                foreach (var t in extraRoots)
                    if (t != null && t.gameObject.activeSelf) t.gameObject.SetActive(false);
                root.gameObject.SetActive(false);

                Debug.Log($"[BattleBoardAssemble][PASS] 沉底隐藏 {n} 格 + {extraRoots.Count} 挂件根" +
                          $" 最晚到达={worstArrival:0.00}s（自上沉入{DropHeight:0.00}m·挂件根" +
                          $" {ExtraSinkDepth:0.00}m/{ExtraSinkSeconds:0.0}s）");
            }
            finally
            {
                Running = false;
            }
        }
    }
}
