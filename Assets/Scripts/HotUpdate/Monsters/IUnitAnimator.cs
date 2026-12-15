using System;
using UnityEngine;

namespace MonsterRig
{
    /// <summary>
    /// 战场单位动作驱动契约（2026-12-09 人形接 Synty 资源包动画后立）：编舞器/退场/受击只认本接口，
    /// 不再绑定具体驱动——
    /// · 人形 = <see cref="HumanoidUnitAnimator"/>（Animator 播资源包片段，控制器烘在人形 prefab 的 Animator 上）；
    /// · 非人形程序动画驱动（原 MonsterRigAnimator，2026-10-12 起那套目录驱动的程序骨骼动画）已于 2026-12-13
    ///   退役（归档「我的程序动画.unitypackage」后从工程移除）：库内模型都带人形骨架，没有样本；没挂人形控制器的
    ///   模型与占位胶囊一样不挂驱动（BattleFieldView.CreateUnit），调用方按 null 判空。
    /// 动作语义见 <see cref="MonsterAction"/>。
    /// </summary>
    public interface IUnitAnimator
    {
        /// <summary>按动作类别播放（语义见 <see cref="MonsterAction"/>）。</summary>
        void Play(MonsterAction action);

        /// <summary>定向受击（2026-12-13 用户定案：按攻击者相对受击者的方位播不同方向的受击，受伤和死亡两类）：
        /// attackFrom = 这一击的来向点（世界坐标——攻击者位置 / 弹体起点 / 法术源锚点）。人形驱动按它相对自身朝向的
        /// 方位（前/后/左/右，<see cref="HitSide"/>）选受击片段，并记下这一击的来向——紧接着的倒地
        ///（<see cref="MonsterAction.FallDown"/>）按同一来向选死亡片段。没有来向点的受击（范围伤害等）照旧调
        /// <see cref="Play"/>(Hit)（整池随机）。</summary>
        void PlayHitFrom(Vector3 attackFrom);

        /// <summary>倒地/死亡后复活复位。人形驱动不做复活动作、直接切回待机（复活在战场上有完整的粒子演出，
        /// 2026-12-09 用户定案）。</summary>
        void Revive();

        /// <summary>召唤现身。人形驱动不做动作（召唤在战场上有完整的粒子演出，2026-12-09 用户定案）。
        /// 接口保留（原非人形程序动画的根起落已于 2026-12-13 退役）。</summary>
        void PlaySummonPop();

        /// <summary>注视目标供应器（返回 null=不控头）。</summary>
        void SetLookTarget(Func<Vector3?> supplier);

        /// <summary>横置态（2026-12-14）：横置时停掉随机待机小动作，只维持基础呼吸待机；
        /// 解横置/重置后恢复随机待机。不改变当前攻击/受击/死亡等一次性动作。</summary>
        void SetTapped(bool tapped);

        /// <summary>对象池复用前复位（2026-12-14）：清死亡/倒地/一次性动作/横置态与随机序列，
        /// 下次 OnEnable 重新按新实例掷随机种子——每个生物拥有独立的待机相位与攻击动作。</summary>
        void ResetForReuse();

        /// <summary>当前生效动作（暂停 &gt; 倒地 &gt; 基础态）。</summary>
        MonsterAction CurrentAction { get; }

        /// <summary>死亡退场驻留时长（秒）：从倒地到收走的等待，驱动自报（退场演出不写死）——
        /// 人形=死亡片段播完再停一拍。</summary>
        float DeathHoldSeconds { get; }

        /// <summary>攻击起手到命中的提前量（秒）：编舞器播攻击后等这么久结算命中，驱动自报——
        /// 人形=资源包攻击片段接触帧对齐用的提前量（烘在状态表里，与片段倍速/起始偏移同批生成）；无驱动 /
        /// 攻击者表现缺失时战场按兜底档 RigMotionTuning.ImpactLeadSeconds（原程序动画前扑节拍）。持握攻击（弓/法杖）不出招，
        /// 命中节拍 = 弹体飞行时长（BattleRangedAttackFx，2026-12-13），这个值只在弹体放不出来时当兜底节拍。</summary>
        float ImpactLeadSeconds { get; }

        /// <summary>攻击时是否「持握站立」（弓/法杖，2026-12-09 晚用户定案）：不播攻击片段——编舞把模型转向目标、
        /// 攻击者原地站着（不飞临目标），具体攻击内容交给粒子效果，不在动画这边处理（2026-12-13 起编舞与回放
        /// 两条链都接上了弹体 + 命中件：BattleRangedAttackFx）。命中提前量照 <see cref="ImpactLeadSeconds"/>
        ///（人形 = 状态表那份），仅作弹体放不出来时的兜底节拍。</summary>
        bool HoldsWhenAttacking { get; }
    }
}
