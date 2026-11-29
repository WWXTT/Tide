using System;
using System.Collections.Generic;
using CardCore;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 每卡「当前能不能用 / 为什么不能用 / 本回合能不能修」判定（2026-11-29 动作预测 S1）。
    ///
    /// 输出两维（观测 [158]/[159]，LayoutVersion 23）：
    ///   unmetMask：1 费用不足 / 2 缺对应色 / 4 目标不合法 / 8 代价未满足 / 16 其他；0=当前可用
    ///   fixableThisTurn：**费用不足与缺色都查**（2026-11-29 用户定案）——本回合能否靠
    ///                    「放一块地 + 横置」补上缺口：地牌槽有余位 + 手里有可作地卡，
    ///                    且缺口点数 ≤ 可放地牌数；彩色缺口须由该色地补，灰色缺口任意色可补。
    ///                    目标/代价/其他位一律 0；被评估的这张卡不参与垫地。
    ///
    /// 规矩：**不复制规则**——费用/代价用 GameActions 现成闸，目标用调用方已枚举出的动作行
    /// （hasActionRow），颜色补地用 ElementPoolSystem 的可放地判定。
    /// </summary>
    public static class CardPlayability
    {
        public const int ReasonCost = 1;
        public const int ReasonColor = 2;
        public const int ReasonTarget = 4;
        public const int ReasonPayload = 8;
        public const int ReasonOther = 16;

        /// <summary>判定一张卡。
        /// hasActionRow：本决策点 LegalActionEnumerator 是否存在该卡的动作行（目标合法性由枚举器单源）。</summary>
        public static (int mask, bool fixable) Evaluate(GameCore core, Player me, Card card, bool hasActionRow)
        {
            if (core == null || me == null || card == null) return (ReasonOther, false);
            var data = (card as CardWrapper)?.GetData();
            if (data == null) return (ReasonOther, false); // token/复制：无卡数据不判

            var cost = GameActions.GetCardCost(card);

            // 1) 元素费用（含自动横置）可付？
            if (GameActions.CanAfford(core, me, cost))
            {
                // 2) 代价可付？（CanAffordCast = 元素 + CostPayability 代价闸同口径）
                if (!GameActions.CanAffordCast(core, me, card, 0))
                    return (ReasonPayload, false);
                // 3) 付得起但没有动作行 = 目标/时机不合法（时机窗已由枚举器前置过滤）
                return hasActionRow ? (0, false) : (ReasonTarget, false);
            }

            // 4) 元素不够：先看总量（元素 + 未横置地各 1），总量不够 = 费用不足
            var byColor = AvailableByColor(core, me);
            float avail = 0f;
            foreach (var kv in byColor) avail += kv.Value;

            // 5) 本回合能否靠「放地 + 横置」补上缺口（费用不足/缺色都查；2026-11-29 用户定案）
            bool fixable = CanCoverShortfallWithLands(core, me, card, cost, byColor, avail);
            return (avail < cost.Total ? ReasonCost : ReasonColor, fixable);
        }

        /// <summary>按色可动用余额：临时元素 + 每块未横置地按其锁定色 1 点（自动横置同口径）。</summary>
        private static Dictionary<ManaType, float> AvailableByColor(GameCore core, Player me)
        {
            var d = new Dictionary<ManaType, float>();
            var pool = core.ElementPool.GetPool(me);
            if (pool != null)
                foreach (var kv in pool.TempElements)
                    d[kv.Key] = d.GetValueOrDefault(kv.Key) + kv.Value;

            var lands = core.ElementPool.GetPooledCards(me);
            if (lands != null)
                foreach (var pc in lands)
                    if (pc != null && !pc.IsTapped)
                        d[pc.LockedColor] = d.GetValueOrDefault(pc.LockedColor) + 1f;
            return d;
        }

        /// <summary>本回合能否靠「放一块地 + 横置」补上缺口（费用不足与缺色共用；2026-11-29 用户定案）：
        /// 地槽有余位 + 手里有可作地的卡；彩色缺口必须由该色地补，灰色缺口任意色地可补。
        /// 每块新地本回合只能产 1 点，所以「缺口点数」不得超过可用地牌张数。</summary>
        private static bool CanCoverShortfallWithLands(GameCore core, Player me, Card card, ElementCost cost,
            Dictionary<ManaType, float> byColor, float availTotal)
        {
            int slots = core.ElementPool.GetLandCap(me) - core.ElementPool.GetPooledCards(me).Count;
            if (slots <= 0) return false;

            // 彩色缺口（Gray=通用费，任意色可补）
            var need = new Dictionary<ManaType, int>();
            int coloredNeed = 0;
            foreach (var c in cost.NonzeroColors())
            {
                if (c == ManaType.Any || c == ManaType.Gray) continue;
                int have = (int)Math.Floor(byColor.GetValueOrDefault(c));
                int n = (int)Math.Ceiling(cost[c]) - have;
                if (n > 0) { need[c] = n; coloredNeed += n; }
            }

            int totalNeed = (int)Math.Ceiling(cost.Total - availTotal);
            int grayNeed = Math.Max(0, totalNeed - coloredNeed);
            if (coloredNeed + grayNeed <= 0) return false;

            // 手里可作地的卡 → 各自可锁色
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (hand == null) return false;
            var landChoices = new List<List<ManaType>>();
            foreach (var h in hand)
            {
                if (h == null || ReferenceEquals(h, card)) continue; // 不能拿被评估的这张卡自己垫
                if (!ElementPoolSystem.CanPlaceAsLand(core, h, me)) continue;
                var choices = ElementPoolSystem.GetLandColorChoices(h);
                if (choices != null && choices.Count > 0) landChoices.Add(choices);
            }
            if (landChoices.Count < coloredNeed + grayNeed) return false;

            // 彩色缺口逐个指派：每块地只能补一种色
            var used = new bool[landChoices.Count];
            foreach (var kv in need)
            {
                for (int k = 0; k < kv.Value; k++)
                {
                    int pick = -1;
                    for (int i = 0; i < landChoices.Count; i++)
                        if (!used[i] && landChoices[i].Contains(kv.Key)) { pick = i; break; }
                    if (pick < 0) return false;
                    used[pick] = true;
                }
            }

            // 灰色缺口：剩余未指派的地牌任意色都可补
            int remain = 0;
            foreach (var u in used) if (!u) remain++;
            return remain >= grayNeed;
        }
    }
}
