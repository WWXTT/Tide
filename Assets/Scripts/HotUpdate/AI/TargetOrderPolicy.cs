using System.Collections.Generic;
using CardCore;

namespace CardCore.AI
{
    /// <summary>
    /// 无域原子（牺牲/蛰伏）的候选顺序/排除单源（P0 2026-11-19；原类名 HeroSkillTargetPolicy——2026-12-25 定稿版移除角色技能系统后更名 TargetOrderPolicy，被 EffectHandlerRegistry/NoDomainTargetScopes/LAE/GreenRampStrategy/SimpleAI 共用）：
    /// 牺牲（Sacrifice）/蛰伏（Dormancy）的作用域写死在 handler、原子表无 Domain——
    /// A6（2026-11-24 逐目标单选）起 LAE 以本序为**候选序**产出可变数量计划的首步行/闸拾取行
    ///（旧 prefix-k 前缀行退役；逐取前 k 行=旧前缀行同集），与 GreenRampStrategy.HeroSkillTargets
    /// **共用本类**决定「哪些候选可进名单、按什么顺序」，不得各写一份。
    /// 顺序语义：场上段在前、池段在后，组内保持传入（引擎解析）序——与 GreenRampStrategy
    /// HeroSkillTargets 2026-11-18 定案的顺序逐行等价（A/B 200 局验证口径）。
    /// 卡名常量依赖（阿格洛斯现行；归根 2026-12-26 已随删卡退役为哨兵）：卡改名时须同批改常量并全仓 grep。
    /// </summary>
    public static class TargetOrderPolicy
    {
        /// <summary>已删除的归根（2026-12-26 第 1 组）改用不可命中的墓碑哨兵，与 GreenPlan 同源。</summary>
        private const string NameReturn = GreenPlan.NameReturn;

        /// <summary>系命者 阿格洛斯（**场上的**不献=站场单位；池里的照献，献进除外区〔原墓地〕由归根回收当回合再打出——牺牲技能 2026-12-25 退役，本序仍供蛰伏/教师只读消费）。</summary>
        private const string NamePanther = "系命者 阿格洛斯";

        /// <summary>牺牲候选排序（2026-11-18 定案口径）：
        /// 场上段=己方战场存活单位/结界，排除「归根」与**场上的**「阿格洛斯」；
        /// 池段=其余候选全部保留（含池里的阿格洛斯/归根副本）；组内保持传入序。
        /// GreenRampStrategy.HeroSkillTargets 传「场上全部+池两路」原始候选，本口过滤+排序；
        /// LAE 传白名单域轴解析候选（NoDomainTargetScopes 牺牲域），同口。</summary>
        public static List<Entity> OrderSacrifice(GameCore core, Player me, List<Entity> candidates)
        {
            var result = new List<Entity>();
            var poolTail = new List<Entity>();
            if (candidates == null) return result;
            var seen = new HashSet<Entity>();
            foreach (var e in candidates)
            {
                if (e == null || !seen.Add(e)) continue;
                if (!(e is Card c)) continue;
                if (c.GetZone() == Zone.Battlefield)
                {
                    // 场上段：非归根/非阿格洛斯 且存活（标死未送墓的不献——handler 同判跳过）
                    string name = (c as IHasName)?.CardName;
                    if (!c.IsAlive || name == NameReturn || name == NamePanther) continue;
                    result.Add(e);
                }
                else
                {
                    poolTail.Add(e); // 池段全留（含池里的阿格洛斯/归根副本）
                }
            }
            result.AddRange(poolTail);
            return result;
        }

        /// <summary>蛰伏候选过滤（DormancyHandler 作用域同口径）：只留「己方元素池**未横置**的地」，保持传入序。
        /// 未横置态查 PooledCard 包装——池内地牌的横置态不在 Card._isTapped 上（支付/蛰伏横置
        /// 都写包装位），TargetFilter 的 Untapped token 对池地无效，必须经池包装判定。
        /// 2026-11-20 起声明窗/拒发闸候选口同走本过滤（EffectHandlerRegistry.NoDomainScopeCandidates
        /// 单源重载）——全横置=候选空=拒发不扣费（「没有可横置的地牌无法发动」定案）。</summary>
        public static List<Entity> OrderDormancy(GameCore core, Player me, List<Entity> candidates)
            => OrderDormancy(core != null ? core.ElementPool : null, me, candidates);

        /// <summary>重载（2026-11-20 声明窗/拒发闸共用单源）：直接吃元素池实例——
        /// EffectHandlerRegistry 声明路径上下文只持 context.ElementPool（无 GameCore 引用；
        /// 无头/训练环境 GameCore.Instance 可为 null，不得经 core 口转发）。</summary>
        public static List<Entity> OrderDormancy(ElementPoolSystem pool, Player me, List<Entity> candidates)
        {
            var result = new List<Entity>();
            if (candidates == null || pool == null || me == null) return result;
            var untapped = new HashSet<Card>();
            foreach (var pc in pool.GetPooledCards(me))
                if (pc?.SourceCard != null && !pc.IsTapped) untapped.Add(pc.SourceCard);
            foreach (var e in candidates)
                if (e is Card c && untapped.Contains(c)) result.Add(c);
            return result;
        }
    }
}
