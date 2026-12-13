namespace MonsterRig
{
    /// <summary>动作类别（挂在模型根上的 IUnitAnimator.Play 播放；现役驱动 = HumanoidUnitAnimator 的资源包片段，
    /// 各项语义见枚举括注）。非人形程序动画驱动（原 MonsterRigAnimator：前扑/压扁/散落那套）已于 2026-12-13 退役——
    /// 归档「我的程序动画.unitypackage」后从工程移除；人形攻击的前扑仍走保留下来的根反应模块 RootIdleModule。</summary>
    public enum MonsterAction
    {
        Breath,   // 待机（循环待机片段；从走跑/一次性动作回待机）
        Walk,     // 行走（走跑片段；宿主移动模型时播这个）
        Pause,    // 暂停（Animator 倍速归 0 冻结当前姿态；再播 Breath/Walk 恢复）
        Attack,   // 攻击（一次性攻击片段，另叠根前扑 RootIdleModule；持握攻击不出招）
        Guard,    // 防御（一次性防御片段：抬手格挡→保持→收手，2026-12-13 守卫赴挡用；受击片段打断它，没人打断则播完回待机）
        Hit,      // 受击（一次性受击片段，整池随机；按来向选招见 PlayHitFrom）
        FallDown, // 倒地（死亡片段播完定格；复活用 Revive()）
    }
}
