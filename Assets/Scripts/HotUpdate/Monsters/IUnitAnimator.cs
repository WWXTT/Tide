using System;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 战场单位动作驱动契约（2026-12-09 人形接 Synty 资源包动画后立）：编舞器/退场/受击只认本接口，
    /// 不再绑定具体驱动——
    /// · 非人形 = <see cref="MonsterRigAnimator"/>（程序骨骼动画，沿用 2026-10-12 起那套 MonsterRigCatalog 目录驱动）；
    /// · 人形 = <see cref="HumanoidUnitAnimator"/>（Animator 播资源包片段，控制器烘在人形 prefab 的 Animator 上）。
    /// 两套驱动的动作语义一致（<see cref="MonsterAction"/>），战场侧分流点在 BattleFieldView.CreateUnit。
    /// </summary>
    public interface IUnitAnimator
    {
        /// <summary>按动作类别播放（语义见 <see cref="MonsterAction"/>）。</summary>
        void Play(MonsterAction action);

        /// <summary>倒地/死亡后复活复位。</summary>
        void Revive();

        /// <summary>召唤现身（模型根起落）。</summary>
        void PlaySummonPop();

        /// <summary>注视目标供应器（返回 null=不控头）。</summary>
        void SetLookTarget(Func<Vector3?> supplier);

        /// <summary>当前生效动作（暂停 &gt; 倒地 &gt; 基础态）。</summary>
        MonsterAction CurrentAction { get; }

        /// <summary>死亡退场驻留时长（秒）：从倒地到收走的等待，驱动自报（退场演出不写死）——
        /// 程序动画=散落后的固定沉降等待；人形=死亡片段播完再停一拍。</summary>
        float DeathHoldSeconds { get; }

        /// <summary>攻击起手到命中的提前量（秒）：编舞器播攻击后等这么久结算命中，驱动自报——
        /// 程序动画=前扑节拍常量（RigMotionTuning.ImpactLeadSeconds）；人形=资源包攻击片段接触帧
        /// 对齐用的提前量（烘在状态表里，与片段倍速/起始偏移同批生成）。</summary>
        float ImpactLeadSeconds { get; }
    }
}
