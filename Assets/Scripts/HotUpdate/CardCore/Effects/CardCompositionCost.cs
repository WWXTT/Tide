using System;
using System.Collections.Generic;

namespace CardCore
{
    /// <summary>
    /// 卡层组合费用（「效果→卡」组合层）——独立于原子层与规则一。
    ///
    /// **2026-12-26 关键词系统改版（五改）：槽位费退役。**
    /// 旧口径「每个效果槽/印刷关键词槽各占 1 灰底盘（结构项），结构项>3 的差额入灰」整链删除：
    /// · 效果槽与关键词槽**不再计价**（不再占用 3 灰底盘、不再产生「超槽加价」）；
    /// · 槽位只作**数量限制**：生物主动≤1、自动≤1、不可挂光环；建筑自动或光环二选一固定 1 个；
    ///   奇迹仍至多 3 个主动效果，速度仍按 3−效果槽数 计算（KindSpeedBonusOf，速度规则未退役）；
    /// · 生物 3 灰底盘全部作属性免费额度（攻能 0.75 + 守能 0.75 + 血1 0.5 + 体1 1 = 3 用光）；
    /// · 建筑 3 灰底盘 = 固定重型装甲 2.5 + 最低 1 耐久 0.5 = 用光，额外耐久 0.5 灰/点；
    /// · 地牌等其余卡型仍按免费点 ReduceBuckets（先灰后最高色）抵价；
    /// · 衍生物无底盘、内容全价——但不再另加任何槽位结构费。
    ///
    /// 身材单价（2026-12-26 三改）：攻击能力 0.75、守卫能力 0.75、攻 0.5/点、血 0.5/点、体力 1/点（暂定）、
    /// 耐久 0.5/点。参数见 ValueSystemRuntimeConfig.CardCompositionConfig（表 Category=CardComposition，
    /// 现仅 ChassisBudget=3 灰；ChassisItemRate 已随槽位费退役删除）。
    /// </summary>
    public static class CardCompositionCost
    {
        /// <summary>攻击能力 / 守卫能力 各 0.75 灰（2026-12-26 三改）：生物最低基准 =
        /// 攻能 0.75 + 守能 0.75 + 体力 1（1 灰）+ 血 1（0.5 灰）= 3 灰 → 3 灰底盘用光。</summary>
        public const float AbilityUnitCost = 0.75f;

        /// <summary>建筑固定关键词「重型装甲」价 2.5 灰（2026-12-26 三改）——+ 最低 1 耐久 0.5 灰 = 3 灰 →
        /// 建筑 3 灰底盘用光；所有战场建筑固定带此关键词（不占槽、不入 Keywords、不计属性点预算）。</summary>
        public const float BuildingArmorCost = 2.5f;

        /// <summary>
        /// 免费点 N（恒 ≥0）：**2026-12-26 五改槽位费退役后，生物/建筑/地牌恒取满底盘额度 ChassisBudget（3）**；
        /// 奇迹仍返回自身速度额度（3−效果槽数，未退役的速度口径，KindSpeedBonusOf 单源）。
        /// 消费：生物免费属性底（FreeAttrBaseOf）、建筑免费耐久底（FreeDurabilityBaseOf）已在各自价内；
        /// 其余卡型（地牌等）走 PriceOffsetOf 抵价；奇迹只作 UI 明细显示，无抵价。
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

        /// <summary>生物免费属性额度（单位：灰；2026-12-26 五改）：槽位费退役 → 生物恒得 3 灰底盘
        /// （旧「3 灰底盘 − 结构项」口径作废）。非生物恒 0。消费：CardCostService.StatBucketsOf /
        /// ComputeStatValue 在身材合计后一次扣减。</summary>
        public static int FreeAttrBaseOf(CardData card)
        {
            if (card == null || card.Supertype != Cardtype.Creature) return 0;
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            return (int)Math.Max(0f, cfg.ChassisBudget);
        }

        /// <summary>卡型速度加成单源：**奇迹 = max(0, 3 − 效果槽数)**（CountEffectSlots 只数效果条目；
        /// 关键词不占槽）；含「不可组合」原子的独立奇迹固定 2 速。建筑/生物/地牌=0。
        /// 速度不收钱、只影响施放速度门；2026-12-26 槽位费退役不影响本速度口径。</summary>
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

        /// <summary>建筑免费耐久底（2026-12-26 三改）：3 灰底盘 = 重型装甲 2.5 + 1 耐久 0.5 → 底 1；额外耐久 0.5/点。
        /// 2026-12-26 五改槽位费退役后没有槽位再扣底盘，恒为 1。</summary>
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
