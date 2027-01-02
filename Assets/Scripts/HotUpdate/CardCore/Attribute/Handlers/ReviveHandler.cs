using System.Linq;
using CardCore.Attribute;

namespace CardCore.Attribute.Handlers
{
    /// <summary>
    /// 复活（2026-12-26 D7 新增一般效果原子：绿5，表行 5a67c4e5「复活目标单位」）：
    /// 目标=**己方阵亡生物**（死亡档案 <see cref="DeathArchive"/> = Zone.Graveyard；域「己方墓地:生物」+
    /// Filter「Revivable」= 带原格且原格当前为空）。执行口 <see cref="DeathArchive.TryRevive"/>：
    /// 回原格、回满生命/体力、清空指示物、保留关键词、移出阵亡档案（走统一入场口 EnterSource.Revived）。
    /// 不满足（非己方/非生物/无原格/原格被占）逐目标空转并告警，不抛错——整卡结算照常收尾。
    /// 目标选择走既有目标域/spec 计划（CollectAtomTargetSpecs → TargetSelectionService / RegionTargetSelector /
    /// 网络选择面），无需专用选择 UI；无头/测试可直调 <see cref="DeathArchive.TryRevive"/>。
    /// </summary>
    public class ReviveHandler : AtomicEffectHandlerBase
    {
        protected override AtomicEffectType DefaultEffectType => AtomicEffectType.Revive;

        public override void Execute(AtomicEffectInstance effect, EffectExecutionContext context)
        {
            if (context == null || context.Targets == null || context.Targets.Count == 0) return;
            var core = GameCore.Instance;
            var controller = context.Controller;
            foreach (var target in context.Targets.OfType<Card>())
            {
                int id = 0;
                if (context.DeathTargets != null && !context.DeathTargets.TryGetValue(target, out id)) continue;
                if (DeathArchive.TryRevive(target, controller, core, context.ZoneManager, out string reason, recordId: id))
                {
                    context.LastOutcome?.AffectedTargets.Add(target);
                    continue;
                }
                TideLog.Warn($"[Revive] {target?.ID}#{target?.RuntimeId} 未复活：{reason}");
            }
        }

        protected override string DescribeTemplate(AtomicEffectInstance effect) => "复活目标单位";
    }
}
