using System;
using System.Collections.Generic;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 人形单位的附属程序动画（2026-12-09 用户定案）：带翅膀/尾巴的模型，除通用人形片段外，翅膀开合、
    /// 尾巴摆动由程序动画补——**自动运行、不参与动作变换**。通用人形片段只驱动 Avatar 映射的人形骨骼，
    /// 翅膀/尾巴骨骼不在映射里、片段碰不到，所以这里每帧直接写「rest + 增量」（不叠加、不累积）。
    /// 由 <see cref="HumanoidUnitAnimator"/> 持有并每帧 <see cref="Tick"/>；调参在 <see cref="HumanoidAnimTuning"/>。
    ///
    /// 识别（<see cref="Build"/> 按节点名扫一次，不靠逐模型配置）：节点名含 tail / wing（马尾辫 ponytail 除外），且
    /// · 是活动蒙皮网格的骨骼 → 尾巴：从头到尾串成一条链（下一节 = 独子且也是骨骼）；翅膀：一个骨骼一片；
    /// · 是活动网格渲染器本体（整片翅膀直接挂在脊椎上、没有骨骼）→ 整片一件，绕自身支点开合。
    /// 容器节点、蒙皮网格本体（顶点跟骨骼走，转它没用）不算。
    ///
    /// 轴向：尾巴绕模型的上轴左右摆 + 绕右轴轻微俯仰，沿链相位延迟、越靠尾端幅度越大（尾尖合计
    /// TailTipSwingDeg）；翅膀绕模型的前轴开合，左右两片按各自侧向取反 → 同起同落。
    /// 轴在建驱动时按 rest 姿态换算到各节点的父系，模型根怎么转都跟着。
    /// 驱动器的两个例外（不是动作变换，是「整身停」）：暂停 = 驱动不调 Tick、原地冻结；倒地 = <see cref="Tick"/>
    /// 传 live=false 向 rest 收敛。<see cref="ApplyRest"/> 立即还原（驱动停用/销毁时调）。
    /// </summary>
    public sealed class AppendageSway
    {
        /// <summary>一件 = 一个被程序动画直接写的节点（尾巴的一节骨骼 / 一片翅膀）。</summary>
        public sealed class Piece
        {
            public Transform Node;
            public Quaternion RestLocal;
            /// <summary>摆动轴（父系内）：尾巴 = 模型上轴 / 模型右轴；翅膀 = 模型前轴（只用了 A）。</summary>
            public Vector3 AxisA, AxisB;
            /// <summary>翅膀：+1 = 模型右侧那片，−1 = 左侧；尾巴：链内序号（0 = 根部）。</summary>
            public int Side;
            /// <summary>尾巴链的节数；翅膀 = 0。</summary>
            public int ChainLength;
            /// <summary>尾巴链各节幅度系数之和（把尾尖摆角摊到各节）；翅膀 = 0。</summary>
            public float TaperSum;
            public bool IsWing;
        }

        readonly List<Piece> _pieces = new List<Piece>();
        /// <summary>全部件（自检读数用，勿改）。</summary>
        public IReadOnlyList<Piece> Pieces => _pieces;
        public int TailChains { get; private set; }
        public int TailBones { get; private set; }
        public int Wings { get; private set; }

        static bool IsTail(string nodeName)
        {
            string n = (nodeName ?? "").ToLowerInvariant();
            return n.Contains("tail") && !n.Contains("ponytail");
        }

        static bool IsWing(string nodeName) => (nodeName ?? "").ToLowerInvariant().Contains("wing");

        /// <summary>按节点名扫模型，找出翅膀/尾巴部件并捕获 rest 与轴向。模型须处于 rest 姿态（Animator 求值前）。
        /// 没有这类部件返回 null。</summary>
        public static AppendageSway Build(Transform root)
        {
            if (root == null) return null;
            var all = root.GetComponentsInChildren<Transform>(true);
            var skinBones = new HashSet<Transform>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (smr.bones == null) continue;
                foreach (var b in smr.bones) if (b != null) skinBones.Add(b);
            }
            // 资产里 activeInHierarchy 恒 false，沿父链看 activeSelf 才可信
            var active = new HashSet<Transform>();
            foreach (var t in all)
            {
                bool on = true;
                for (var n = t; n != null; n = n.parent) if (!n.gameObject.activeSelf) { on = false; break; }
                if (on) active.Add(t);
            }
            Vector3 up = root.rotation * Vector3.up, right = root.rotation * Vector3.right, fwd = root.rotation * Vector3.forward;
            var app = new AppendageSway();
            var used = new HashSet<Transform>();

            // ---- 尾巴：名字含 tail 的骨骼当起点（父节点不是这类骨骼的才算起点），向下串链
            var tailBones = new HashSet<Transform>();
            foreach (var t in all)
                if (active.Contains(t) && skinBones.Contains(t) && IsTail(t.name)) tailBones.Add(t);
            foreach (var start in all)
            {
                if (!tailBones.Contains(start) || used.Contains(start)) continue;
                var chain = new List<Transform>();
                for (var cur = start; cur != null && skinBones.Contains(cur) && !used.Contains(cur); cur = cur.childCount == 1 ? cur.GetChild(0) : null)
                {
                    chain.Add(cur);
                    used.Add(cur);
                }
                if (chain.Count == 0) continue;
                app.TailChains++;
                app.TailBones += chain.Count;
                int n = chain.Count;
                float taperSum = 0f;
                var tapers = new float[n];
                for (int i = 0; i < n; i++) { tapers[i] = n <= 1 ? 1f : 0.4f + 0.6f * i / (n - 1); taperSum += tapers[i]; }
                for (int i = 0; i < n; i++)
                    app._pieces.Add(new Piece
                    {
                        Node = chain[i], RestLocal = chain[i].localRotation,
                        AxisA = ParentAxis(chain[i], up), AxisB = ParentAxis(chain[i], right),
                        Side = i, ChainLength = n, TaperSum = taperSum, IsWing = false,
                    });
            }

            // ---- 翅膀
            foreach (var t in all)
            {
                if (!active.Contains(t) || used.Contains(t) || !IsWing(t.name)) continue;
                Vector3 center;
                if (skinBones.Contains(t))
                {
                    // 骨骼翅膀只认最末端的：下面还有带 wing 名的骨骼 = 容器（两片翅膀共同的挂点）
                    bool container = false;
                    foreach (var c in t.GetComponentsInChildren<Transform>(true))
                        if (c != t && skinBones.Contains(c) && IsWing(c.name)) { container = true; break; }
                    if (container) continue;
                    center = Vector3.zero;
                    int uses = 0;
                    foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        if (smr.bones == null || Array.IndexOf(smr.bones, t) < 0) continue;
                        center += smr.bounds.center;
                        uses++;
                    }
                    if (uses == 0) continue;
                    center /= uses;
                }
                else
                {
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr == null || t.GetComponent<SkinnedMeshRenderer>() != null) continue; // 容器 / 蒙皮网格本体
                    center = mr.bounds.center;
                }
                used.Add(t);
                app.Wings++;
                app._pieces.Add(new Piece
                {
                    Node = t, RestLocal = t.localRotation,
                    AxisA = ParentAxis(t, fwd),
                    Side = Vector3.Dot(center - t.position, right) >= 0f ? 1 : -1,
                    IsWing = true,
                });
            }
            return app._pieces.Count == 0 ? null : app;
        }

        /// <summary>世界轴换算到某节点的父系（按当前=rest 姿态的父旋转）。没有父节点按世界系。</summary>
        static Vector3 ParentAxis(Transform node, Vector3 worldAxis)
        {
            Quaternion parentWorld = node.parent != null ? node.parent.rotation : Quaternion.identity;
            return Quaternion.Inverse(parentWorld) * worldAxis;
        }

        /// <summary>每帧写姿态。t = 附属动画的时钟（秒）；live=false（倒地）时向 rest 收敛而不是硬切。</summary>
        public void Tick(float t, float dt, bool live)
        {
            float g = RigMotionTuning.GlobalAmplitude;
            float k = 1f - Mathf.Exp(-3f * Mathf.Max(dt, 0f) / HumanoidAnimTuning.AppendageSettleSeconds);
            float tailWave = RigMotionTuning.Phase(t, HumanoidAnimTuning.TailHarmonic);
            float flap = HumanoidAnimTuning.WingFlapDeg * g * Mathf.Sin(RigMotionTuning.Phase(t, HumanoidAnimTuning.WingHarmonic));
            for (int i = 0; i < _pieces.Count; i++)
            {
                var p = _pieces[i];
                if (p.Node == null) continue;
                Quaternion target;
                if (!live) target = p.RestLocal;
                else if (p.IsWing) target = Quaternion.AngleAxis(p.Side * flap, p.AxisA) * p.RestLocal;
                else
                {
                    float taper = p.ChainLength <= 1 ? 1f : 0.4f + 0.6f * p.Side / (p.ChainLength - 1);
                    float amp = HumanoidAnimTuning.TailTipSwingDeg * g * taper / Mathf.Max(p.TaperSum, 1e-4f);
                    float yaw = amp * Mathf.Sin(tailWave - p.Side * HumanoidAnimTuning.TailSegDelayRad);
                    float pitch = amp * HumanoidAnimTuning.TailPitchShare
                        * Mathf.Sin(tailWave + 1.1f - p.Side * HumanoidAnimTuning.TailSegDelayRad);
                    target = Quaternion.AngleAxis(yaw, p.AxisA) * Quaternion.AngleAxis(pitch, p.AxisB) * p.RestLocal;
                }
                p.Node.localRotation = live ? target : Quaternion.Slerp(p.Node.localRotation, target, k);
            }
        }

        /// <summary>全部件写回 rest（驱动停用/销毁时调）。</summary>
        public void ApplyRest()
        {
            for (int i = 0; i < _pieces.Count; i++)
                if (_pieces[i].Node != null) _pieces[i].Node.localRotation = _pieces[i].RestLocal;
        }

        /// <summary>诊断读数：「尾×2链/7节 翅×2」。</summary>
        public string Describe()
            => "尾×" + TailChains + "链/" + TailBones + "节 翅×" + Wings;
    }
}
