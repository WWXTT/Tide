using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：绿线复合动作辅助：牺牲候选/可付性/ApplyGreenCycle；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>绿「归根」卡 ID（与 TideHeadlessDriver.IdGreenRecall / ScriptActionProbe.GenelCardId 同源）。</summary>
        public const string GreenReturnCardId = "C_D1A00009";

        /// <summary>绿线兑现生物「系命者 阿格洛斯」卡 ID（2026-11-29 可行性检测：牺牲目标排除表）。
        /// 它 12/6 是这条线的兑现点，被「牺牲」送墓等于自己把线掐死。</summary>
        public const string GreenPayoffCardId = "C_B0EF3C08";

        /// <summary>绿线牺牲材料「小精灵」卡名（脚本 GreenRampStrategy.NameSpirit 同源）：
        /// 它既是产费单位也是 T5 的送墓材料，允许进复合行的牺牲集合；其它战场单位是战力，不进。</summary>
        public const string GreenSpiritCardName = "小精灵";

        /// <summary>GreenCycle 的牺牲候选（2026-11-29 04:3x 按用户口径收紧）：
        /// **只收「资源」**——己方元素池卡 + 场上的小精灵（送墓材料）；**其它战场单位是战力，不进集合**
        /// （用户原话：献全部只在 T5 对，后续把场上战力也献祭肯定不对）。
        /// 顺序仍走 `HeroSkillTargetPolicy.OrderSacrifice`（与脚本/普通行同一份）。</summary>
        private static List<Card> GreenCycleCandidates(GameCore core, Player me)
        {
            var zm = core.ZoneManager;
            var cands = new List<Entity>();
            foreach (var c in BattlefieldUnits(zm, me))
                if (c != null && (c as IHasName)?.CardName == GreenSpiritCardName) cands.Add(c);
            var poolCards = zm.GetCards(me, Zone.ElementPool);
            if (poolCards != null) cands.AddRange(poolCards);

            var ordered = HeroSkillTargetPolicy.OrderSacrifice(core, me, cands);
            var result = new List<Card>(ordered.Count);
            foreach (var e in ordered)
                if (e is Card c) result.Add(c);
            return result;
        }

        /// <summary>复合法的最低成本目标（K=1 口径的展示/校验用）：共享序里第一个非地特性候选，
        /// 没有就第一个。带地特性的单位同时是产费来源，K=1 时送掉它容易让 8 费归根付不出。</summary>
        private static Card PickGreenSacrifice(GameCore core, Player me)
        {
            var ordered = GreenCycleCandidates(core, me);
            foreach (var c in ordered)
                if (!c.HasKeyword(Attribute.KeywordRules.LandTrait)) return c;
            return ordered.Count > 0 ? ordered[0] : null;
        }

        /// <summary>找「牺牲」技能行（效果名以「牺牲」开头；退路=第一个 HeroSkill 行）。
        /// v24：internal——GreenOptionExecutor 复用（option 段内的牺牲图元同源找行）。</summary>
        internal static TideAction? FindSacrificeRow(List<TideAction> actions)
        {
            TideAction? fallback = null;
            foreach (var a in actions)
            {
                if (a.Type != TideActionType.HeroSkill) continue;
                if (a.Effect != null && (a.Effect.DisplayName ?? "").StartsWith("牺牲")) return a;
                if (fallback == null) fallback = a;
            }
            return fallback;
        }

        /// <summary>复合动作的总价是否付得出：**归根费 + 牺牲技能费**（2026-11-29 实测：
        /// 牺牲技能要 2 费，只查「归根现在付得出」会在技能扣费后剩 6 费、归根当场付不出
        /// ——6 局里 2 局如此，且牺牲不可回滚）。用引擎自己的付费规划（含自动横置补足）
        /// 判，不自己算颜色。</summary>
        private static bool GreenCycleAffordable(GameCore core, Player me, TideAction genel, TideAction sac)
        {
            if (core?.ElementPool == null || genel.Card == null || sac.Effect == null) return false;
            var bill = GameActions.GetCardCost(genel.Card, genel.ModeIndex, null).Clone();
            bill.Add(CostDerivationService.DeriveElementCosts(sac.Effect, 0, null));
            return core.ElementPool.CanPayCostWithAutoTap(bill, me);
        }

        /// <summary>GreenCycle 执行（2026-11-29 首版 → 当晚按可行性检测结论重写）。
        ///
        /// 流程：选牺牲目标（见 <see cref="PickGreenSacrifice"/>）→ 找牺牲技能的效果序号 →
        /// 显式目标 `GameActions.ActivateHeroSkill` → `GameActions.DrainStack` → 重枚举 → 归根行 Apply。
        ///
        /// 与首版的两处实质差别：
        /// 1) **牺牲目标由本方法给定**，不再取技能行的 `Targets`——macro 选项行 Targets 为空，
        ///    首版等价于「共享序第一只」，会把阿格洛斯送墓；
        /// 2) **两步之间必须 DrainStack**：技能发动入栈后栈非空，主阶段直接再出牌会被引擎拒，
        ///    首版在这里会呈现「牺牲成功、归根失败」。
        ///
        /// 牺牲已执行而归根失败时返回 false（driver 重观测；牺牲不回滚——引擎语义如此）。
        /// 回收的牌铺地（PlayLand）不在此执行，仍由模型逐张决定。</summary>
        private static bool ApplyGreenCycle(GameCore core, Player me)
        {
            // 2026-11-29 04:3x：集合已收紧为「资源」（池卡 + 场上小精灵），一次全献；
            // 不再有 K 档位（用户口径：献几张不是模型要学的）。
            var cands = GreenCycleCandidates(core, me);
            if (cands.Count == 0) return false;
            var sacTargets = new List<Entity>(cands.Count);
            foreach (var c in cands) sacTargets.Add(c);
            if (sacTargets.Count == 0) return false;

            var en = new LegalActionEnumerator();
            en.Enumerate(core, me);
            var sacRow = FindSacrificeRow(en.Actions);
            if (sacRow == null) return false;
            TideAction? genelRow = null;
            foreach (var a in en.Actions)
            {
                if (a.Type == TideActionType.PlayCard && a.Card != null && a.Card.ID == GreenReturnCardId)
                {
                    genelRow = a;
                    break;
                }
            }
            if (genelRow == null) return false;
            // 付不起「归根 + 牺牲」就别动——牺牲不可回滚（2026-11-29 实测 2/5 局在这里翻车）
            if (!GreenCycleAffordable(core, me, genelRow.Value, sacRow.Value)) return false;

            if (!GameActions.ActivateHeroSkill(core, me, sacRow.Value.ModeIndex,
                    sacTargets, null, null, out _))
                return false;
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32); // 技能在栈上→先结算再出归根

            var en2 = new LegalActionEnumerator();
            en2.Enumerate(core, me);
            foreach (var a in en2.Actions)
            {
                if (a.Type != TideActionType.PlayCard || a.Card == null || a.Card.ID != GreenReturnCardId) continue;
                bool ok = Apply(core, me, a);
                if (ok && !core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32); // 归根也在栈上
                return ok;
            }
            return false;
        }
    }
}
