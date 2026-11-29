using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.Effects;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 全资源场面价值势能 Φ(s) 与奖励塑形（v4，2026-11-29 用户定案）。
    ///
    ///   Φ(s) = V(me) − V(opp)
    ///   V = V_battlefield + V_resources
    ///
    ///   V_battlefield：
    ///     · **所有战场卡 = 无底盘内容全价** `CardCostService.ContentPriceOf`（v4.3 2026-11-29）：
    ///       身材（含耐久）+ 关键词 K + 被动效果 E（**主动效果构筑期 0 费**）
    ///       + 结构费全额（攻/守/每个效果槽 ×1，**不吃 3 点底盘预算**）；
    ///       底盘 3 费已由「手牌 3/张固定」承担，战场不重复计底盘；
    ///     · 生物另加 **运行时攻血变化×0.5**（伤害/增益经 GetPower/GetLife 反映，0.5=推导单价）；
    ///     · 卡上状态按极性并入本卡价值：护甲 +1/层；毒素 −0.3/层；易损 −0.5；沉默 −30% 基础价；
    ///       其余非属性指示物（圣盾/复生/潜行/坚韧/荆棘…及光环附加指示物）正面 +1/层、负面 −1/层；
    ///       冻结 ×0.7（与横置/召唤失调同为状态折扣）；
    ///     · 关键词：印刷词已含在推导档位 K 项；只补**运行时授予**的未印刷词（Grant 固定费计价，
    ///       缴械为负、其余为正）。
    ///   V_resources：
    ///     · 角色生命 **0.6/点**（v4.4：高于生物 0.5/点）；角色护甲 **0.6/层**（挡的是生命）；
    ///     · 临时法力 1.0/个（Any 不溢价）；地牌 2.0/块（横置不减地价，收益在产出元素那一项）；
    ///     · 手牌 3.0/张固定（不乘卡面费）。
    ///
    ///   每步塑形奖励 = λ·(Φ(s') − Φ(s))。
    ///   势能塑形理论上不改变最优策略——前提是塑形累计量 ≪ 终局奖励。这条是设计红线。
    ///
    /// 【历史】
    ///  - 2026-09-22：λ 0.05 → 0.005（λ=0.05 时双方整局塑形累计 ≈ +3.1，是终局 ±1 的 3 倍，
    ///    且 Φ 含手牌让「每回合摸牌」成为白拿的正奖励流——自对弈收敛到拖局）。
    ///  - 2026-11-23/24：塑形口径 v3（A4：手牌 3/张、地牌 2/块、生命/护甲/元素 1.0、生物 (攻+血)×0.5）。
    ///  - 2026-11-29：v4.1 → v4.2 → v4.3（用户定案）——角色生命/护甲 **1.2**；生物属性**走推导
    ///    0.5/点**；战场改用**无底盘内容全价**（攻/守/槽结构费全额，手牌 3 已含底盘）；
    ///    0.5 战斗折扣删除。
    /// </summary>
    public static class FieldValueReward
    {
        // ---- 权重参数（2026-11-29 v4 定案，单位统一=费）----
        /// <summary>角色生命权重（2026-11-29 v4.4：**0.6**/点——高于生物 0.5/点，低于 1.0；
        /// 打脸 2 伤 = 1.2，仍低于击杀横置 2/2（内容价 ≥2））</summary>
        public static float LifeWeight = 0.6f;
        /// <summary>角色护甲权重（2026-11-29 v4.4：**0.6**/层——挡的是生命，与生命同价）</summary>
        public static float ArmorWeight = 0.6f;
        /// <summary>临时法力权重（产出元素 = 1 费）</summary>
        public static float ManaWeight = 1.0f;
        /// <summary>万用元素（Any）权重（= 1 费，不溢价）</summary>
        public static float WildManaWeight = 1.0f;
        /// <summary>地牌权重（2026-11-24 A4：3.0 → 2.0——「手牌 3 / 地牌 2 / 横置净 +1」；横置不打折）</summary>
        public static float LandTokenWeight = 2.0f;
        /// <summary>手牌权重（2026-11-24 A4：每张固定 +3，不乘卡面费）</summary>
        public static float HandWeight = 3.0f;
        /// <summary>生物属性单价（v4.2 2026-11-29：**0.5 费/点**，与推导同源 StatUnit=2）。
        /// 取值 = 当前 (攻+血)×0.5——运行时伤害/增益经 GetPower/GetLife 反映（属性类指示物回写），
        /// 静态部分另由 `DerivedTier − 印刷攻血×0.5` 补关键词/被动效果价。</summary>
        public static float CreatureStatUnit = 0.5f;
        // v4.3：攻击/守卫/效果槽的价值已由「无底盘内容全价」的结构费承担（各 ×1），不再单独加。
        /// <summary>卡上护甲权重（2026-11-29：1 层 = 1 费；角色护甲另按 ArmorWeight=2.0）</summary>
        public static float CardArmorWeight = 1.0f;
        /// <summary>毒素权重（每层 −0.3：回合末受=层数伤害后减半，留存层持续伤害）</summary>
        public static float ToxinWeight = 0.3f;
        /// <summary>易损权重（−0.5：受伤 +1）</summary>
        public static float VulnerableWeight = 0.5f;
        /// <summary>沉默折扣（−30% 基础价：不可发动效果）</summary>
        public static float SilenceDiscount = 0.3f;
        /// <summary>横置状态折扣</summary>
        public static float TappedDiscount = 0.8f;
        /// <summary>召唤失调折扣</summary>
        public static float RushSicknessDiscount = 0.7f;
        /// <summary>冻结折扣（2026-11-29：无法重置＝损失一回合行动，按状态折扣计）</summary>
        public static float FreezeDiscount = 0.7f;
        /// <summary>未登记价的关键词/指示物兜底单价（1 费）</summary>
        public static float StateFallbackValue = 1.0f;

        /// <summary>负面关键词集合（按极性计负价；其余关键词默认正面）</summary>
        private static readonly HashSet<string> NegativeKeywords = new HashSet<string>
        {
            KeywordRules.Disarm, // 缴械：禁止反击/行动许可（CombatSystem 481）
        };

        // ======================================== 公开 API ========================================

        /// <summary>己方净势能（me − opponent）。
        /// includeHand：驱动器塑形 2026-11-23 起传 true；TideObservation 观测口径（g[30]/g[31]）恒 true。
        /// 手牌项=每张固定 HandWeight。</summary>
        public static float ComputePotential(GameCore core, Player me, bool includeHand = true)
        {
            if (core == null || me == null) return 0f;
            float myTotal = TotalValue(core, me, includeHand);
            float oppTotal = TotalValue(core, me.Opponent, includeHand);
            return myTotal - oppTotal;
        }

        /// <summary>单步塑形奖励 λ·(Φ' − Φ)。</summary>
        public static float ShapingDelta(float potentialBefore, float potentialAfter, float lambda)
            => lambda * (potentialAfter - potentialBefore);

        /// <summary>某玩家的全部价值（战场 + 资源），供 TideObservation 使用（includeHand 语义见 ComputePotential）。</summary>
        public static float TotalValue(GameCore core, Player player, bool includeHand = true)
        {
            if (core == null || player == null) return 0f;
            return BattlefieldValue(core, player) + ResourceValue(core, player, includeHand);
        }

        // ======================================== 战场价值（动态） ========================================

        /// <summary>战场上所有卡的动态价值总和。</summary>
        public static float BattlefieldValue(GameCore core, Player player)
        {
            if (core == null || player == null) return 0f;
            var field = core.ZoneManager.GetCards(player, Zone.Battlefield);
            if (field == null) return 0f;
            float sum = 0f;
            foreach (var c in field) sum += CardDynamicValue(core, c);
            return sum;
        }

        /// <summary>单卡动态价值（v4）：生物按攻+血、非生物按费用；状态/关键词按极性并入。</summary>
        public static float CardDynamicValue(GameCore core, Card card)
        {
            if (card == null) return 0f;

            int pw = card.GetPower();
            int lf = card.GetLife();
            bool isCreature = (card is CardWrapper bw && bw.GetData()?.Supertype == Cardtype.Creature)
                              || (!(card is CardWrapper) && pw + lf > 0); // 裸 Card（token/复制）按属性

            var data = (card as CardWrapper)?.GetData();

            // 1) 基础价（v4.3）：
            //    战场卡 = **无底盘内容全价** `CardCostService.ContentPriceOf`
            //      = 身材(含耐久) + 关键词 K + 被动效果 E（主动效果构筑期 0）
            //        + 结构费全额（攻/守/每个效果槽 ×1，**不吃 3 点底盘预算**）
            //    底盘 3 费已由「手牌 3/张固定」承担，战场不再重复计底盘。
            //    生物另加运行时攻血变化×0.5（伤害/增益经 GetPower/GetLife 反映）。
            float value;
            if (data != null)
            {
                value = CardCostService.ContentPriceOf(data);
                if (isCreature && pw + lf > 0)
                {
                    int printed = (data.Power ?? 0) + (data.Life ?? 0);
                    value += (pw + lf - printed) * CreatureStatUnit;
                }
            }
            else
            {
                // 裸 Card（token/复制）：无卡数据，按属性推导单价兜底
                value = isCreature && pw + lf > 0 ? (pw + lf) * CreatureStatUnit : 0f;
            }

            // 2) 状态指示物（StatKind 属性类跳过——已在 GetPower/GetLife 里）
            int armorLayers = 0;
            bool silenced = false;
            foreach (var kv in card.EnumerateCounters())
            {
                if (kv.Value <= 0) continue;
                var spec = CounterRules.Find(kv.Key);
                if (spec == null) continue;
                if (spec.StatKind != StatCounterKind.None) continue; // 属性类：已回写

                if (spec.Id == KeywordRules.ArmorCounter) { armorLayers += kv.Value; continue; }
                if (spec.Id == CounterRules.ToxinCounter) { value -= kv.Value * ToxinWeight; continue; }
                if (spec.Id == CounterRules.VulnerableCounter) { value -= VulnerableWeight; continue; }
                if (spec.Id == CounterRules.SilenceCounter) { silenced = true; continue; }
                if (spec.LayerRole == CounterLayerRole.Clock) continue; // 冻结/沉睡/紊乱走状态折扣

                // 其余指示物（圣盾/复生/潜行/坚韧/荆棘/耐久…及光环附加）：正面 +1/层、负面 −1/层
                value += kv.Value * StateFallbackValue
                         * (spec.Polarity == CounterPolarity.Negative ? -1f : 1f);
            }
            value += armorLayers * CardArmorWeight;
            if (silenced) value *= (1f - SilenceDiscount);

            // 3) 关键词（v4.2：印刷关键词已含在推导档位 K 项，只补**运行时授予**的未印刷关键词）
            if (isCreature)
            {
                var kws = (card as IHasKeywords)?.Keywords;
                if (kws != null)
                {
                    var printedKws = data?.Keywords;
                    foreach (var kw in kws)
                    {
                        if (string.IsNullOrEmpty(kw)) continue;
                        if (printedKws != null && printedKws.Contains(kw)) continue; // 防双计
                        float kv = KeywordUnitValue(kw);
                        value += NegativeKeywords.Contains(kw) ? -kv : kv;
                    }
                }
            }

            // 4) 状态折扣（横置、召唤失调、冻结）
            float stateDiscount = 1f;
            if (card.IsTapped()) stateDiscount *= TappedDiscount;
            if (KeywordRules.HasRushSickness(card)) stateDiscount *= RushSicknessDiscount;
            if (card.GetCounterCount(KeywordRules.FreezeCounter) > 0) stateDiscount *= FreezeDiscount;

            float finalValue = value * stateDiscount;
            return Math.Max(0f, finalValue); // 保底 0（负面极端情况不拖累总势能）
        }

        /// <summary>关键词单价：该关键词 Grant 原子的固定费（与牌价 K 项同源）。
        /// 未登记/解析失败回退 <see cref="StateFallbackValue"/>。</summary>
        public static float KeywordUnitValue(string keywordId)
        {
            if (string.IsNullOrEmpty(keywordId)) return 0f;
            try
            {
                CardLoader.LoadKeywords();
                var def = CardLoader.GetKeywordDefinition(keywordId);
                if (def == null || string.IsNullOrEmpty(def.atomicEffect)
                    || !Enum.TryParse(def.atomicEffect, out AtomicEffectType grantType))
                    return StateFallbackValue;
                var cfg = AtomicEffectTable.GetByType(grantType);
                float cost = cfg != null ? cfg.TotalUnitCost : 0f;
                return cost > 0f ? cost : StateFallbackValue;
            }
            catch
            {
                return StateFallbackValue;
            }
        }

        // ======================================== 资源价值 ========================================

        /// <summary>某玩家的资源价值（生命 + 护甲 + 法力 bank + 地牌 + 手牌）。</summary>
        public static float ResourceValue(GameCore core, Player player, bool includeHand = true)
        {
            if (core == null || player == null) return 0f;

            float value = 0f;

            // 1) 生命（2026-11-29 v4：2.0/点——胜负表达，高于生物 1/点）
            value += player.GetLife() * LifeWeight;

            // 1b) 护甲（2026-11-29 v4：2.0/层——挡的是生命，与生命同价）
            value += player.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter) * ArmorWeight;

            // 2) 临时钱包（2026-10-11 现取现用：bank 退役；万能货币 Any 按 WildManaWeight 估值）
            var pool = core.ElementPool.GetPool(player);
            if (pool != null)
            {
                foreach (var kv in pool.TempElements)
                    value += kv.Value * (kv.Key == ManaType.Any
                        ? WildManaWeight : ManaWeight);
            }

            // 3) 地牌（横置不打折——地价恒定，横置的收益体现在「产出元素」那一项上，
            //    于是"横置一块地"净 Φ = 0（地）+ 1.0（元素）= +1）
            var pooledCards = core.ElementPool.GetPooledCards(player);
            if (pooledCards != null)
            {
                foreach (var pc in pooledCards)
                {
                    if (pc == null) continue;
                    value += LandTokenWeight;
                }
            }

            // 4) 手牌（2026-11-24 A4：每张固定 +3.0，不乘 DerivedTier）
            if (includeHand)
            {
                var hand = core.ZoneManager.GetCards(player, Zone.Hand);
                if (hand != null)
                {
                    foreach (var c in hand)
                        if (c != null) value += HandWeight;
                }
            }

            return value;
        }
    }
}
