using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 绿线 option 整段执行器（v24 2026-12-01 P2 结构段，docs/AI训练_P2_改代码单_2026-12.md §1.4）。
    ///
    /// GreenCycle=14 的 [4]modeIndex 0..3：0=旧两步（LegalActionEnumerator.ApplyGreenCycle 保留兼容）、
    /// 1=OpenT2、2=OpenT4、3=Payoff——把脚本固定段（GreenRampStrategy.ForcePlayCard 的 turn==1/3/5
    /// 分支）移植成**一次决策内同步执行**的图元序列，把 20 步承诺降到 3–5 个入口决策
    ///（规划 §5.1；模型只学「进/不进/中途改道/放弃」，回收后的铺地与压阿格洛斯先按 option 内部执行）。
    ///
    /// 机制沿用 ApplyGreenCycle 已验证链路（E04 留下的执行器）：每个图元**重枚举合法行**找目标行 →
    /// 总价/可付性由 CanAffordCast 与行存在性把关 → GameActions 正口 → DrainStack（技能/施放入栈
    /// 不结算会拒付）。**任一图元失败返回 false**——BattleDecisionLoop 按摘行+重观测处理（不回滚，
    /// 部分效果保留，引擎语义如此）；option 只覆盖「执行」不覆盖「选择」（脚本 gating 上限仍在）。
    ///
    /// 图元铺地规则与铺地折叠同源：只烧非 key 卡（GreenPlan.IsKeyForLandFold 排除 keep 集 ∪ 最后一张
    /// 归根/阿格洛斯）∧ 无「费用降低（绿）」指示物，挑牌序=GreenPlan.LandBurnPriority 降序。
    /// </summary>
    public static class GreenOptionExecutor
    {
        public const int ModeGreenCycle = 0; // 旧两步（牺牲→归根），由 LAE.ApplyGreenCycle 处理
        public const int ModeOpenT2 = 1;     // 落地 → 2 精灵 → 献 → 沃土
        public const int ModeOpenT4 = 2;     // 落地 → 沃土#2 → 全献 → 归根 → 重铺 → 沃土#3
        public const int ModePayoff = 3;     // 献 → 归根 → 重铺 → （减费载体）→ 阿格洛斯

        /// <summary>最近一次失败图元（诊断只读：T2:spirit/T2:sac/Payoff:return… 段名:图元；
        /// 成功后为 null）。驱动/验证器排查 option 段断点用，不进任何逻辑分支。</summary>
        public static string LastFail;

        public static bool Apply(GameCore core, Player me, int modeIndex)
        {
            LastFail = null;
            switch (modeIndex)
            {
                case ModeOpenT2: return ApplyOpenT2(core, me);
                case ModeOpenT4: return ApplyOpenT4(core, me);
                case ModePayoff: return ApplyPayoff(core, me);
                default: return false; // mode 0 不走这里（LAE.Apply 分发前置分流）
            }
        }

        private static bool Fail(string where)
        {
            if (LastFail == null) LastFail = where; // 内层细分（sac:activate 等）优先，外层段名只作兜底
            return false;
        }

        // ===================================================== 段形（移植自脚本固定段） =====

        /// <summary>OpenT2（脚本 turn==1 分支）：先手 T1 形=落 1 地→精灵→献(1)→精灵#2（沃土留手——
        /// T1 只有 1 费，2 精灵+沃土=4 付不起）；后手 T2 形=落 2 地→精灵×2→献(2)→沃土。
        /// 前置=LAE 侧 StartupKeyReady（2 精灵+1 沃土在手）。</summary>
        private static bool ApplyOpenT2(GameCore core, Player me)
        {
            if (ReferenceEquals(core.Player1, me))
            {
                LayLandsTo(core, me, 1);
                if (!PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("T2P1:spirit1");
                if (!Sacrifice(core, me, 1)) return Fail("T2P1:sac");
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && !PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("T2P1:spirit2");
                return true;
            }
            LayLandsTo(core, me, 2);
            if (!PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("T2P2:spirit1");
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                && !PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("T2P2:spirit2");
            if (!Sacrifice(core, me, 2)) return Fail("T2P2:sac");
            if (!PlayByName(core, me, GreenPlan.NameBloom)) return Fail("T2P2:bloom");
            return true;
        }

        /// <summary>OpenT4（脚本 turn==3 分支）：后手 T4 形=铺到 6→沃土#2→全献→归根→铺到 7→沃土#3；
        /// 先手 T3 形=沃土#2→精灵→全献→归根→铺到 5→精灵×2（尽力）→沃土#3
        ///（先手 T3 池只有 3，后手「池≥6 才开沃土#2」闸不适用——脚本同判）。</summary>
        private static bool ApplyOpenT4(GameCore core, Player me)
        {
            if (ReferenceEquals(core.Player1, me))
            {
                if (!PlayByName(core, me, GreenPlan.NameBloom)) return Fail("T4P1:bloom1");
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && !PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("T4P1:spirit");
                if (!Sacrifice(core, me, -1)) return Fail("T4P1:sac");
                if (!PlayByName(core, me, GreenPlan.NameReturn)) return Fail("T4P1:return");
                LayLandsTo(core, me, 5);
                // 归根后打 2 精灵（−4 给沃土#3 的唯一付款来源之一，脚本实测步进口径：尽力打，打不动继续）
                for (int i = 0; i < 2; i++)
                {
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 0) break;
                    if (!PlayByName(core, me, GreenPlan.NameSpirit)) break;
                }
                if (!PlayByName(core, me, GreenPlan.NameBloom)) return Fail("T4P1:bloom3");
                return true;
            }
            LayLandsTo(core, me, 6);
            if (!PlayByName(core, me, GreenPlan.NameBloom)) return Fail("T4P2:bloom2");
            if (!Sacrifice(core, me, -1)) return Fail("T4P2:sac");
            if (!PlayByName(core, me, GreenPlan.NameReturn)) return Fail("T4P2:return");
            LayLandsTo(core, me, 7);
            if (!PlayByName(core, me, GreenPlan.NameBloom)) return Fail("T4P2:bloom3");
            return true;
        }

        /// <summary>Payoff（规划 §5.1 表 + 脚本 turn==5 分支的费判）：献（cap=GreenPlan.SacrificeCap，
        /// tScale&lt;7 全献/≥7 按费用缺口）→ 归根 → 重铺到 11（LandTarget——零余量费账 15=11地+4彩）→
        /// 阿格洛斯（**付得起先出**：先打精灵会把 11 地打成 10、15 立刻变 14 付不出，脚本同判；
        /// 付不出才打 1 只小精灵当减费载体〔−2 绿，阿格洛斯只吃一层〕再出）。</summary>
        private static bool ApplyPayoff(GameCore core, Player me)
        {
            if (!Sacrifice(core, me, GreenPlan.SacrificeCap(core, me))) return Fail("Payoff:sac");
            if (!PlayByName(core, me, GreenPlan.NameReturn)) return Fail("Payoff:return");
            LayLandsTo(core, me, GreenPlan.LandTarget);
            if (!PlayByName(core, me, GreenPlan.NamePanther))
            {
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && !PlayByName(core, me, GreenPlan.NameSpirit)) return Fail("Payoff:spirit");
                if (!PlayByName(core, me, GreenPlan.NamePanther)) return Fail("Payoff:panther");
            }
            return true;
        }

        // ===================================================== 图元 =====

        /// <summary>图元·按名打手牌：手牌按名+CanAffordCast 取第一张 → 重枚举取其 PlayCard 行 →
        /// Apply → DrainStack（施放在栈上，不结算后续图元会被引擎拒）。</summary>
        private static bool PlayByName(GameCore core, Player me, string name)
        {
            Card target = null;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                if (GameActions.CanAffordCast(core, me, c, 0)) { target = c; break; }
            }
            if (target == null) return Fail("PBN:" + name + ":notfound");
            var en = new LegalActionEnumerator();
            en.Enumerate(core, me);
            foreach (var a in en.Actions)
            {
                if (a.Type != TideActionType.PlayCard || a.Card == null || !ReferenceEquals(a.Card, target)) continue;
                bool ok = LegalActionEnumerator.Apply(core, me, a);
                if (ok && !core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
                if (!ok) return Fail("PBN:" + name + ":apply");
                return true;
            }
            return Fail("PBN:" + name + ":norow");
        }

        /// <summary>图元·牺牲：候选收集镜像策略 HeroSkillTargets（战场全部 + 池两路收——OrderSacrifice
        /// 内部排除归根/场上阿格洛斯并做「场上段→池段」排序）→ cap 截断 → 重枚举取牺牲技能行 →
        /// ActivateHeroSkill → DrainStack。cap=-1 全献；cap≥0 取排序前 cap 张。</summary>
        private static bool Sacrifice(GameCore core, Player me, int cap)
        {
            var raw = new List<Entity>();
            var seen = new HashSet<Card>();
            foreach (var x in core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                if (x != null && seen.Add(x)) raw.Add(x);
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                var c = pc?.SourceCard;
                if (c != null && seen.Add(c)) raw.Add(c);
            }
            foreach (var c in core.ZoneManager.GetCards(me, Zone.ElementPool) ?? new List<Card>())
                if (c != null && seen.Add(c)) raw.Add(c);
            if (raw.Count == 0) return Fail("sac:nocand");
            var list = HeroSkillTargetPolicy.OrderSacrifice(core, me, raw);
            if (cap >= 0 && list.Count > cap) list = list.Take(cap).ToList();
            if (list.Count == 0) return Fail("sac:empty");
            var en = new LegalActionEnumerator();
            en.Enumerate(core, me);
            var sacRow = LegalActionEnumerator.FindSacrificeRow(en.Actions);
            if (sacRow == null) return Fail("sac:norow");
            if (!GameActions.ActivateHeroSkill(core, me, sacRow.Value.ModeIndex, list, null, null, out _))
                return Fail("sac:activate");
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            return true;
        }

        /// <summary>图元·铺地到目标地数：尽力铺（CanAddLand 停/无非 key 可作地卡停/护栏 12 张），
        /// **不因未达目标判失败**——后续图元自身的 CanAffordCast 会把关（铺不到=付不出=false）。
        /// 挑牌/锁色与铺地折叠同源（PickLandFoldCard + GreenPlan.LandColor）。key 卡不在此消耗——
        /// 铺不动时留给模型逐张决策或放弃 option。</summary>
        private static void LayLandsTo(GameCore core, Player me, int target)
        {
            int guard = 0;
            while (GreenPlan.TotalLands(core, me) < target && core.ElementPool.CanAddLand(me) && guard++ < 12)
            {
                var pick = LegalActionEnumerator.PickLandFoldCard(core, me);
                if (pick == null) return;
                var color = GreenPlan.LandColor(core, me, pick);
                if (!GameActions.AddToElementPool(core, me, pick, color)) return;
            }
        }
    }
}
