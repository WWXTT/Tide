using System;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 战场单位动作驱动契约（2026-12-09 人形接 Synty 资源包动画后立）：编舞器/退场/受击只认本接口，
    /// 不再绑定具体驱动——
    /// · 无人形骨架（或没挂战斗控制器）的 = <see cref="MonsterRigAnimator"/>（程序骨骼动画，沿用 2026-10-12 起那套
    ///   MonsterRigCatalog 目录驱动；只作兜底——非人形类别已于 2026-12-09 取消，库内现无此类模型）；
    /// · 人形 = <see cref="HumanoidUnitAnimator"/>（Animator 播资源包片段，控制器烘在人形 prefab 的 Animator 上）。
    /// 两套驱动的动作语义一致（<see cref="MonsterAction"/>），战场侧分流点在 BattleFieldView.CreateUnit。
    /// </summary>
    public interface IUnitAnimator
    {
        /// <summary>按动作类别播放（语义见 <see cref="MonsterAction"/>）。</summary>
        void Play(MonsterAction action);

        /// <summary>定向受击（2026-12-13 用户定案：按攻击者相对受击者的方位播不同方向的受击，受伤和死亡两类）：
        /// attackFrom = 这一击的来向点（世界坐标——攻击者位置 / 弹体起点 / 法术源锚点）。人形驱动按它相对自身朝向的
        /// 方位（前/后/左/右，<see cref="HitSide"/>）选受击片段，并记下这一击的来向——紧接着的倒地
        ///（<see cref="MonsterAction.FallDown"/>）按同一来向选死亡片段。程序动画没有分方向的受击/倒地片段，等同
        /// <see cref="Play"/>(Hit)。没有来向点的受击（范围伤害等）照旧调 <see cref="Play"/>(Hit)（整池随机）。</summary>
        void PlayHitFrom(Vector3 attackFrom);

        /// <summary>倒地/死亡后复活复位。人形驱动不做复活动作、直接切回待机（复活在战场上有完整的粒子演出，
        /// 2026-12-09 用户定案）；非人形程序动画 = 部件归位补间回 rest。</summary>
        void Revive();

        /// <summary>召唤现身。人形驱动不做动作（召唤在战场上有完整的粒子演出，2026-12-09 用户定案）；
        /// 非人形程序动画 = 模型根起落。</summary>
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
        /// 对齐用的提前量（烘在状态表里，与片段倍速/起始偏移同批生成）。持握攻击（弓/法杖）不出招，
        /// 命中节拍 = 弹体飞行时长（BattleRangedAttackFx，2026-12-13），这个值只在弹体放不出来时当兜底节拍。</summary>
        float ImpactLeadSeconds { get; }

        /// <summary>攻击时是否「持握站立」（弓/法杖，2026-12-09 晚用户定案）：不播攻击片段——编舞把模型转向目标、
        /// 攻击者原地站着（不飞临目标），具体攻击内容交给粒子效果，不在动画这边处理（2026-12-13 起编舞与回放
        /// 两条链都接上了弹体 + 命中件：BattleRangedAttackFx）。命中提前量照 <see cref="ImpactLeadSeconds"/>
        ///（人形 = 状态表那份；程序动画 = 前扑节拍常量），仅作弹体放不出来时的兜底节拍。程序动画（前扑）恒 false。</summary>
        bool HoldsWhenAttacking { get; }
    }
}
