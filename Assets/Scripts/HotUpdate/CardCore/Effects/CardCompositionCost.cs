using System;
using System.Collections.Generic;

namespace CardCore
{
    /// <summary>生物与建筑先合计属性、权限、实际槽位，再统一抵扣底盘。内容费另算。</summary>
    public static class CardCompositionCost
    {
        /// <summary>每项权限包含一种固定方式。</summary>
        public const float AbilityUnitCost = 0.75f;

        /// <summary>生物与建筑每个实际能力槽 1 灰。关键词不占槽，奇迹槽数决定速度。</summary>
        public const float CreatureSlotCost = 1f;

        /// <summary>建筑固有重甲和绝缘合计 2.5 灰，均不占槽。</summary>
        public const float BuildingArmorCost = 2.5f;

        /// <summary>
        /// 底盘额度 N（恒 ≥0）：**2026-12-26 D3 口径：生物/建筑/地牌恒取满底盘额度 ChassisBudget（3）**；
        /// 奇迹仍返回自身速度额度（3−效果槽数，KindSpeedBonusOf 单源）。
        /// 消费：生物 3 灰底盘抵扣「战斗能力+属性+效果槽」（FreeAttrBaseOf 同值，CardCostService.StatBucketsOf /
        /// ComputeStatValue 在合计后一次扣减）；建筑免费耐久底（FreeDurabilityBaseOf）已在价内；
        /// 其余卡型（地牌等）走 PriceOffsetOf 抵价；奇迹只作 UI 明细显示，无抵价、不收费。
        /// </summary>
        public static int SurplusOf(CardData card)
        {
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            int budget = (int)Math.Max(0f, cfg.ChassisBudget);
            if (card != null && card.Supertype == Cardtype.Spell) return KindSpeedBonusOf(card);
            return budget;
        }

        /// <summary>计价侧抵价点数：建筑/生物/奇迹=0（各自在身材/速度口径内免除）；地牌/其余=底盘额度。</summary>
        public static int PriceOffsetOf(CardData card)
        {
            if (card == null) return 0;
            int surplus = SurplusOf(card);
            if (surplus <= 0) return 0;
            if (card.Supertype == Cardtype.Enchantment) return 0;
            if (card.Supertype == Cardtype.Creature) return 0;
            if (card.Supertype == Cardtype.Spell) return 0;
            return surplus;
        }

        /// <summary>生物的 3 灰底盘抵扣属性、每项攻防权限 0.75 灰及每槽 1 灰。</summary>
        public static int FreeAttrBaseOf(CardData card)
        {
            if (card == null || card.Supertype != Cardtype.Creature) return 0;
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            return (int)Math.Max(0f, cfg.ChassisBudget);
        }

        /// <summary>卡型速度加成单源：**奇迹 = max(0, 3 − 效果槽数)**（CountEffectSlots 只数效果条目；
        /// 关键词不占槽）；含「不可组合」原子的独立奇迹固定 2 速。建筑/生物/地牌=0。
        /// 速度不收钱、只影响施放速度门；2026-12-26 D3 起生物效果槽重新收费（CreatureSlotCost）不影响本速度口径；
        /// 奇迹技能槽/速度不动、不收槽位费。</summary>
        public static int KindSpeedBonusOf(CardData card)
        {
            if (card == null) return 0;
            if (card.Supertype == Cardtype.Spell)
            {
                if (EffectEligibility.HasNoComposeMiracleAtom(card)) return 2;
                return Math.Max(0, 3 - CostDerivationService.CountEffectSlots(card));
            }
            return 0;
        }

        /// <summary>只计算底盘抵扣固有双词后能覆盖的耐久。建筑另有一项必选能力，按实际槽收费。</summary>
        public static int FreeDurabilityBaseOf(CardData card)
        {
            if (card == null || card.Supertype != Cardtype.Enchantment) return 0;
            return 1;
        }

        /// <summary>建筑入场耐久总层数（单源）：建筑至少 1 耐久（印刷耐久下限 1）；非建筑返回印刷值。</summary>
        public static int TotalDurabilityOf(CardData card)
        {
            if (card == null) return 0;
            if (card.Supertype != Cardtype.Enchantment) return card.Durability;
            return Math.Max(1, card.Durability);
        }

        /// <summary>
        /// 抵价逐点扣桶：先扣灰桶（≥1 才扣），灰不足逐点从最高费用色桶扣（并列取枚举序靠前者）。
        /// 全桶空则停。消费方=地牌等其余卡型抵价。
        /// </summary>
        public static void ReduceBuckets(Dictionary<ManaType, float> mounted, int points)
        {
            for (int i = 0; i < points; i++)
            {
                if (mounted.TryGetValue(ManaType.Gray, out var g) && g >= 1f)
                {
                    mounted[ManaType.Gray] = g - 1f;
                    continue;
                }
                ManaType best = default;
                float bestV = 0f;
                foreach (var kv in mounted)
                    if (kv.Key != ManaType.Gray && kv.Value > bestV) { bestV = kv.Value; best = kv.Key; }
                if (bestV <= 0f) break;
                mounted[best] = bestV - 1f;
            }
        }

        /// <summary>代价抵扣逐点扣桶·色锁版：只在代价原子可产出色内扣（先灰后最高费用色，并列取枚举序靠前者），
        /// 每色下限 0、溢出丢弃、不穿底到他色。返回实际扣减点数。</summary>
        public static int ReduceBucketsLocked(Dictionary<ManaType, float> mounted, int points, HashSet<ManaType> allowed)
        {
            if (allowed == null || allowed.Count == 0) return 0;
            int applied = 0;
            for (int i = 0; i < points; i++)
            {
                if (allowed.Contains(ManaType.Gray)
                    && mounted.TryGetValue(ManaType.Gray, out var g) && g >= 1f - 1e-4f)
                {
                    mounted[ManaType.Gray] = Math.Max(0f, g - 1f);
                    applied++;
                    continue;
                }
                ManaType best = default;
                float bestV = 0f;
                foreach (var kv in mounted)
                    if (allowed.Contains(kv.Key) && kv.Key != ManaType.Gray && kv.Value > bestV)
                    {
                        bestV = kv.Value;
                        best = kv.Key;
                    }
                if (bestV <= 1e-4f) break;
                mounted[best] = Math.Max(0f, bestV - 1f);
                applied++;
            }
            return applied;
        }
    }
}
