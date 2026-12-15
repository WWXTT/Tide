using System.Collections.Generic;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 根反应与头注视的调参（2026-10-12 随程序动画立项；本文件现役内容 = 人形驱动借用的根反应模块
    /// <see cref="RootIdleModule"/>〔攻击前扑等〕、头注视夹角、以及无驱动/表现缺失时的兜底节拍。
    /// 目录驱动的非人形程序动画〔脊柱波/尾摆/振翅/腿步态/头注视/散落等模块与它们的调参〕已于 2026-12-13
    /// 退役——归档「我的程序动画.unitypackage」后从工程移除）。
    /// 所有幅度/方向符号集中于此：坐标转换修正重烘后若横向语义镜像，改 MirrorX 一处即可全局翻转。
    ///
    /// 频率规约：所有周期动作 = 基频 2π*k/BasePeriod（k 为整数谐波）。
    /// </summary>
    public static class RigMotionTuning
    {
        public const float BasePeriod = 12f;

        /// <summary>横向摆动全局符号（坐标系重烘后如左右镜像改 -1）。</summary>
        public static float MirrorX = 1f;
        /// <summary>总幅度倍率（恒 1。原 Tools/YGO模型 预览窗口的幅度滑杆已随旧库工具于 2026-12-09 删除，
        /// 现行「模型陈列」窗口不调幅度——要整体调强弱只能改这个静态值）。</summary>
        public static float GlobalAmplitude = 1f;

        // 谐波次数（2026-10-12 用户验收：行走左右摇摆频率×2）
        public const int KBreath = 3;   // 呼吸 4s
        public const int KSway = 2;     // 重心/缓摆 6s（原 12s）
        public const int KGait = 8;     // 步态 1.5s（原 3s）——根模块「有翅飞行」起伏支路用（RootIdleModule.WingedFlight）

        // 根
        public const float RootBobAmp = 0.025f;
        public const float RootSwayDeg = 0.8f;

        // 头注视：最近敌方单位 → 对方角色 → 无目标则完全不控头
        public const float LookYawClampDeg = 40f;
        public const float LookPitchClampDeg = 25f;
        public const float LookHeadShare = 0.5f;   // 头骨承担份额，其余颈链均摊
        public const float LookSpeed = 6f;         // 平滑速率（1/s，2026-10-12 用户验收提速）
        public const float LookRecenterEpsDeg = 0.5f;

        // 召唤起落（2026-10-12 用户重定）：原点上方升 2 单位——0.3s 速升 + 0.6s 缓落，
        // 单起落、无落地回弹、无缩放弹出
        public const float PopRiseHeight = 2f;
        public const float PopRiseTime = 0.3f;
        public const float PopFallTime = 0.6f;
        /// <summary>召唤起落总时长。2026-12-13 起只剩 RootIdleModule 的召唤起落支路在读——人形驱动
        ///（HumanoidUnitAnimator）从不触发那条支路，等于无人调用；守卫赴挡的就位窗口原先也借这个值，同日赴挡改播
        /// 防御片段后自带常量 CombatChoreographer.GuardCoverReadySeconds，不再读它（2026-12-15 取消瞬移
        /// 后该值改为守卫到达与攻击者到达的提前量，仍不读本常量）。</summary>
        public const float PopDuration = 0.9f;

        // 受击压扁：阻尼弹簧回弹
        public const float HitDecayRate = 8f;
        public const float HitOscFreq = 20f;
        public const float HitAmp = 0.25f;

        // 攻击（一次性前扑）
        public const float AttackDuration = 0.45f;
        public const float AttackPushDist = 0.3f;
        public const float AttackPitchDeg = 10f;
        /// <summary>攻击起手到命中的兜底提前量（秒）：无驱动 / 攻击者表现缺失（并行演出降级）时，战场按它结算命中
        /// （原 CombatChoreographer.ImpactDelayMs=180 的真源，2026-12-09 并入）。它原是程序动画前扑的节拍——
        /// 程序动画 2026-12-13 退役后只剩兜底用途；人形片段动画另报自己的提前量（HumanoidAnimTuning）。</summary>
        public const float ImpactLeadSeconds = 0.18f;

        /// <summary>行走时根浮动增幅（根模块的行走态支路；现役人形驱动把根浮动整个关掉，不走这条）。</summary>
        public const float WalkBobBoost = 1.4f;

        /// <summary>死亡退场驻留兜底（秒）：模型没有死亡状态、驱动自报不出死亡片段时长时的回落值
        /// （2026-12-09 起为 IUnitAnimator.DeathHoldSeconds 的兜底档，原 BattleFieldView.DeathRestSeconds 私有常量并入此处；
        /// 它原是程序动画散落后的沉降等待——程序动画 2026-12-13 退役后只剩兜底用途）。</summary>
        public const float DeathRestSeconds = 0.5f;

        /// <summary>飞行振翅的同步上下起伏增幅（根浮动额外倍率；根模块「有翅飞行」支路用）。</summary>
        public const float FlightBobBoost = 1.8f;

        public static float Phase(float t, int k) => Mathf.PI * 2f * k * t / BasePeriod;
        public static float EaseOutBack(float u)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float v = u - 1f;
            return 1f + c3 * v * v * v + c1 * v * v;
        }
    }

    /// <summary>头注视目标链：最近敌方单位 → 敌方角色 → null（默认不控头）。
    /// 纯函数，战场宿主层接入时喂数据即可（敌方单位世界坐标集 + 对方角色坐标）。</summary>
    public static class MonsterLookTarget
    {
        public static Vector3? Resolve(Vector3 self, IReadOnlyList<Vector3> enemyUnits, Vector3? enemyHero)
        {
            Vector3? n = Nearest(self, enemyUnits);
            if (n.HasValue) return n;
            return enemyHero;
        }

        public static Vector3? Nearest(Vector3 self, IReadOnlyList<Vector3> candidates)
        {
            if (candidates == null || candidates.Count == 0) return null;
            float best = float.MaxValue;
            Vector3 bestPos = candidates[0];
            for (int i = 0; i < candidates.Count; i++)
            {
                float d = (candidates[i] - self).sqrMagnitude;
                if (d < best) { best = d; bestPos = candidates[i]; }
            }
            return bestPos;
        }
    }

    /// <summary>骨骼引用：捕获 rest 姿态（烘焙 idle）+ 父系换算基准。根反应一律
    /// 「在 rest 上叠加增量」，绝不停留在增量姿态（ApplyRest 可精确还原）。
    /// OriginalParent 现无人读取（原供倒地散落〔ScatterSim〕后复活时挂回原层级；倒地散落已随程序动画于 2026-12-13 退役）。</summary>
    public class BoneRef
    {
        public Transform T;
        public Quaternion RestLocal;
        public Vector3 RestLocalPos;
        public Vector3 RestLocalScale;
        /// <summary>捕获时父世界旋转（世界轴→父系轴换算基准，重捕获即随放置更新）。</summary>
        public Quaternion ParentRestWorld;
        /// <summary>捕获时的原父级（倒地平铺前的层级）。</summary>
        public Transform OriginalParent;

        public Vector3 WorldAxisInParent(Vector3 worldAxis)
            => Quaternion.Inverse(ParentRestWorld) * worldAxis;

        public void ApplyRest()
        {
            if (T == null) return;
            T.localRotation = RestLocal;
            T.localPosition = RestLocalPos;
            T.localScale = RestLocalScale;
        }
    }

    public interface IMotionModule
    {
        void Tick(float t, float dt);
        /// <summary>本模块对所辖骨骼的最大旋转偏移（度）——验证器钳制断言用。</summary>
        float MaxAngularDeltaDeg { get; }
    }

    /// <summary>受「呼吸↔行走」状态混合影响的模块（幅度随 blend 0→1 增强）。</summary>
    public interface IGaitBlend
    {
        float GaitBlend { get; set; }
    }

    // ============================ 根：浮动 + 反应 ============================

    /// <summary>根模块：浮动（上下呼吸浮动+微摆，行走时增强）与反应包络
    /// （召唤冒出/受击压扁/攻击前扑）。只碰根 Transform，不碰任何骨骼。</summary>
    public class RootIdleModule : IMotionModule, IGaitBlend
    {
        readonly BoneRef _root;
        readonly Vector3 _upLocal;      // 世界 up 在根父系的表达
        readonly Vector3 _fwdLocal;     // 根前向=攻击前扑方向（父系表达）
        readonly Vector3 _rightLocal;   // 根右向（攻击俯冲轴，父系表达）
        float _popT = -1f;              // <0 = 未激活
        float _hitT = -1f;
        float _atkT = -1f;
        public float GaitBlend { get; set; }
        /// <summary>有翅生物（移动方式=翅膀）：行走态根浮动与振翅同频且增幅（上下起伏）。
        /// 2026-12-13 程序动画退役后无人置 true（原由程序动画装配层按目录条目喂入），恒 false。</summary>
        public bool WingedFlight;
        /// <summary>行走态根抬升（米）：腿步态切到垂直伸直参考后身体需抬高使脚尖贴地（模型直立、根仅偏航，up≈世界 Y）。
        /// 2026-12-13 程序动画退役后无人赋值（原由腿步态模块算出、装配层喂入），恒 0。</summary>
        public float WalkRootLift;
        /// <summary>根浮动（呼吸上下浮动+缓摆）开关，默认开。人形片段动画（HumanoidUnitAnimator）复用
        /// 本模块的根反应（攻击前扑/召唤起落）时置 false——片段自带呼吸，再叠浮动会让站立的脚离地。</summary>
        public bool FloatEnabled = true;

        public RootIdleModule(BoneRef root, Vector3 rootUpWorld, Vector3 rootFwdWorld, Vector3 rootRightWorld)
        {
            _root = root;
            _upLocal = root.WorldAxisInParent(Vector3.up);
            _fwdLocal = root.WorldAxisInParent(rootFwdWorld);
            _rightLocal = root.WorldAxisInParent(rootRightWorld);
        }

        public float MaxAngularDeltaDeg => RigMotionTuning.RootSwayDeg + RigMotionTuning.AttackPitchDeg;

        public void PlaySummonPop() => _popT = 0f;
        public void PlayHit() => _hitT = 0f;
        public void PlayAttack() => _atkT = 0f;

        public void Tick(float t, float dt)
        {
            float g = RigMotionTuning.GlobalAmplitude;
            // 根浮动：有翅生物行走（飞行）时与振翅同频（波形交叉淡化，勿相位混合——同 WingBreath 注）、
            // 幅度增强=上下起伏
            float bobBoost = 1f + RigMotionTuning.WalkBobBoost * GaitBlend
                * (WingedFlight ? RigMotionTuning.FlightBobBoost : 1f);
            float bobWave = WingedFlight
                ? Mathf.Sin(RigMotionTuning.Phase(t, RigMotionTuning.KBreath)) * (1f - GaitBlend)
                  + Mathf.Sin(RigMotionTuning.Phase(t, RigMotionTuning.KGait)) * GaitBlend
                : Mathf.Sin(RigMotionTuning.Phase(t, RigMotionTuning.KBreath));
            float floatScale = FloatEnabled ? 1f : 0f;
            float bob = RigMotionTuning.RootBobAmp * bobBoost * g * bobWave * floatScale;
            float sway = RigMotionTuning.MirrorX * RigMotionTuning.RootSwayDeg * g * floatScale
                * Mathf.Sin(RigMotionTuning.Phase(t, RigMotionTuning.KSway));

            // 攻击前扑：正弦包络前推+俯冲（一次性，叠在当前状态上）
            Vector3 atkOff = Vector3.zero;
            float atkPitch = 0f;
            if (_atkT >= 0f)
            {
                _atkT += dt;
                float u = _atkT / RigMotionTuning.AttackDuration;
                if (u >= 1f) _atkT = -1f;
                else
                {
                    float atkS = Mathf.Sin(Mathf.PI * u);
                    atkOff = _fwdLocal * (RigMotionTuning.AttackPushDist * atkS);
                    atkPitch = RigMotionTuning.AttackPitchDeg * atkS;
                }
            }

            // 召唤起落：原点上方 2 单位——速升 0.3s（easeOutCubic）后缓落 0.6s（easeInOutSine），
            // 单起落、无落地回弹；全程伴随「从小到大」缩放过渡（easeOutBack 轻过冲）
            float popY = 0f;
            float popScaleF = 1f;
            if (_popT >= 0f)
            {
                _popT += dt;
                if (_popT >= RigMotionTuning.PopDuration) { _popT = -1f; popScaleF = 1f; }
                else
                {
                    popScaleF = Mathf.Lerp(0.05f, 1f,
                        RigMotionTuning.EaseOutBack(Mathf.Clamp01(_popT / RigMotionTuning.PopDuration)));
                    if (_popT < RigMotionTuning.PopRiseTime)
                    {
                        float u = _popT / RigMotionTuning.PopRiseTime;
                        float e = 1f - (1f - u) * (1f - u) * (1f - u);
                        popY = RigMotionTuning.PopRiseHeight * e;
                    }
                    else
                    {
                        float u = (_popT - RigMotionTuning.PopRiseTime) / RigMotionTuning.PopFallTime;
                        float e = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * u);
                        popY = RigMotionTuning.PopRiseHeight * (1f - e);
                    }
                }
            }

            // 受击压扁：阻尼弹簧回弹
            Vector3 hitScale = Vector3.one;
            if (_hitT >= 0f)
            {
                _hitT += dt;
                float decay = RigMotionTuning.HitAmp * Mathf.Exp(-RigMotionTuning.HitDecayRate * _hitT)
                    * Mathf.Cos(RigMotionTuning.HitOscFreq * _hitT);
                if (Mathf.Abs(decay) < 0.005f) { _hitT = -1f; }
                else hitScale = new Vector3(1f + decay, 1f - decay, 1f + decay);
            }

            var tr = _root.T;
            tr.localPosition = _root.RestLocalPos + _upLocal * (bob + popY + WalkRootLift * GaitBlend) + atkOff;
            tr.localRotation = Quaternion.AngleAxis(sway, _upLocal)
                * Quaternion.AngleAxis(atkPitch, _rightLocal)
                * _root.RestLocal;
            Vector3 s = _root.RestLocalScale;
            tr.localScale = new Vector3(
                s.x * popScaleF * hitScale.x,
                s.y * popScaleF * hitScale.y,
                s.z * popScaleF * hitScale.z);
        }
    }

}
