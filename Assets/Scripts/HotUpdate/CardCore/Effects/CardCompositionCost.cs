using System;
using System.Collections.Generic;

namespace CardCore
{
    /// <summary>
    /// 卡层组合费用（「效果→卡」组合层，2026-09-07 定案）——独立的第三层计价：
    /// · 原子层（CostDerivationService）：原子→效果锚价（并发取总 / 条件奖励免费 / 抉择 per-mode）；
    /// · 规则一（CardCostService.Derive）：声明档位推导 D(C) 与代价抵扣校验；
    /// · 本层：只对「卡的结构性弹性」收额外费——玩家为灵活性付费，与效果本身的强度无关。
    ///
 /// 当前规则（2026-10-15 卡型默认分配定案 + 2026-10-15 深夜三类卡改版；速度口径 2026-10-31 P12 回归）：
 /// 效果组合界面不再能设置发动速度；三个免费额度（底盘 = 显性三万能色：入组 1 + 抽牌 2）按卡型默认分配：
 /// · 奇迹 = 速度 3−槽数（2026-10-31 P12 回归，P6c 5−N 退役）：1 槽=速2、2 槽=速1、3 槽=速0、
 ///   4 槽=速0（**代价行不计槽**——2026-11-02 减费三选一改版：
 ///   代价=并列槽位添加不占槽位费，挂代价不再压速度；
 ///   速度不收钱、卡费一分不变，只变速度门），动态计算不落字段（KindSpeedBonusOf 单源；
 ///   SpeedBonus 字段退役）。
 ///   奇迹只挂 1~3 个主动效果（发动时弹窗抉择其一）：出牌费不含效果锚价，
 ///   发动=现付所选效果锚价（cast 结算步并入账单），无额外费用。
 ///   效果发动速度=卡的发动速度（奇迹专享通道）；从手牌打出即按此速度过门（GetCardCastSpeed）。
 /// · 建筑禁主动（2026-12-03 用户确认）：速度通道仍不适用（EnchantSpeedBonusOf 删除），
 ///   免费点折免费耐久底（FreeDurabilityBaseOf=剩余÷耐久单价；2026-11-04 碑族0费改版——
 ///   旧「入场+N 堆叠」（DurabilityBonusOf）退役：碑按印刷耐久入场，底内免卡价）；
 ///   耐久=受击（按伤害全额）/被动触发/主动次数池（每次扣表值，默认 1）。
    /// · 生物 = **攻守底盘 1**（2026-12-26 二改恢复；「生物最低基准 攻守 1 + 体力 1 + 血 1，只留 0.5 灰 = 1 个属性点」）
    ///   + 每个效果槽 1（含印刷关键词槽）——**结构项>3 的差额入灰**（2026-10-22 最终定案）：
    ///   纯白板（0 效果）盈余 2 灰 → 作属性免费额度（白板属性超额 = max(0, 攻×0.5+血×0.5+体×体力单价−2)；
    ///   1/1/1 与 0/2/1 都恰好 0 灰）；1 效果槽 → 盈余 1 灰；2 槽 → 0；3 槽 → 1 灰槽位费；4 槽 → 2。
    ///   生物可挂连接光环/范围光环（2026-12-13 用户定案「光环可放生物和建筑上」；旧 2026-10-15
    ///   「生物禁挂连接光环」作废——连接光环费 A 与建筑同链计价，不因生物宿主免收）。
    /// · 生物和建筑从手牌使用的默认速度是 0（仅己方主要阶段，目前无效果能改）。
    /// ①底盘结构项（占额度）：生物 = 攻守底盘 1（2026-12-26 二改）+ 效果槽 ×CountEffectSlots；
    ///   非生物 = 效果槽 ×CountEffectSlots（抉择分支计槽 2026-09-21 维持；主动照常计槽；
    ///   代价行不计槽——2026-11-02 减费三选一改版：代价不再占 1 灰槽位费）。
    /// ②免费点 N = 3 − 结构项（≥0），按卡型固定去向：奇迹 → 提速（N=槽数余量，槽位从速度扣）；
    ///   建筑 → 折免费耐久底（⌊N÷DurabilityUnitCost⌋，计价侧免除、入场耐久=印刷值下限1——
    ///   2026-11-04 碑族0费改版，取代旧「全入耐久=入场+N」）；
    ///   地牌/其余 → 全额抵价（ReduceBuckets 先灰后最高色）；
    ///   生物 → **属性免费额度**（单位=灰，2026-12-26 二改）：3 灰底盘 − 攻守底盘 1 − 效果槽 = 免费属性额度 n 灰；
    ///   属性按各自单价合计（攻 0.5、血 0.5、**体 1 灰（2026-12-26 暂定）**）后一次扣 n 灰，超出按灰计；
    ///   白板 n=2 → 属性超额 = max(0, 攻击力×0.5 + 生命值×0.5 + 体力×体力单价 − 2)；最低基准 血1+体1 = 1.5 灰，
    ///   余 0.5 灰 = 1 个属性点 → 1/1/1 或 0/2/1。
    ///   旧 2026-11-14「免费点数池 2n（攻/血/体同价 0.5）」口径作废。
    /// ③超槽加价（2026-11-28 三卡型同式）：结构项>3 的差额 × 费率入灰（取整后入灰、不吃 d(C)）；
    ///   生物 3 效果 = 1 + 3 槽 = 4 项 → 1 灰；纯白板（0 效果）→ 无加价、盈余 2 灰折属性。
    /// ④抵价落位：非生物 d(C) 取整后总价逐点扣，先灰后最高费用色（ReduceBuckets）；
    ///   生物无抵价步（免费属性底已在计价桶内免除）。
    /// ⑤衍生物无底盘（CardCostService.ContentPriceOf/ByColor 口径）：未走「入组/抽牌」通道，
    ///   结构费全额计（攻守底盘 1 + 槽全算，2026-12-26 二改恢复）、无免费点可支配——见 CostDerivation SummonToken 分支。
    ///
    /// 应用点：CardCostService.Derive/DeriveModeCosts 统一附加；
    /// 运行时消费口：GameActions（奇迹提速）/ EquipRules·MorphSystem（建筑入场耐久=
    /// 印刷值·TotalDurabilityOf 单源）/ CardCostService（免费耐久底·FreeDurabilityBaseOf）。
    /// 参数见 ValueSystemRuntimeConfig.CardCompositionConfig（表 Category=CardComposition）。
    /// </summary>
    public static class CardCompositionCost
    {
        /// <summary>生物固有攻守合占的底盘结构项 = **0**（**2026-12-26 三改**·用户定案「攻守分别按 0.75 算，把底盘用光」：
        /// 攻/守改为按项计价 `AbilityUnitCost`（各 0.75 灰）并计入身材，不再占固定底盘项）。
        /// 结构项只剩效果槽/印刷关键词槽（各 1 灰）：`SurplusOf = 3 − 槽数`。</summary>
        public const int CreatureCombatChassisItems = 0;

        /// <summary>攻击能力 / 守卫能力 各 0.75 灰（**2026-12-26 三改**·用户定案）：生物最低基准 =
        /// 攻能 0.75 + 守能 0.75 + 体力 1（1 灰）+ 血 1（0.5 灰）= **3 灰 → 3 灰底盘用光**（`AttackAbility` /
        /// `GuardAbility` 各自按 0.75 计；缺一项省 0.75）。0 攻/1 血/1 体（带攻守）= 0 费；+1 攻或 +1 血各 +0.5 灰；
        /// +1 体力 +1 灰。旧 12-26 二改「攻守底盘 1 灰合并占项」口径作废。</summary>
        public const float AbilityUnitCost = 0.75f;

        /// <summary>建筑固定关键词「**重型装甲**」价 2.5 灰（**2026-12-26 三改**·用户定案：原「建筑减伤」关键词更名；
        /// 建筑是卡的类型名）——+ 最低 1 耐久（0.5 灰）= 3 灰 → **建筑 3 灰底盘用光**；额外耐久 0.5 灰/点；
        /// 每个效果槽 +1 灰（结构项超预算 1 灰/槽）。所有战场建筑固定带此关键词（不占槽、不在 Keywords 列表另计）。</summary>
        public const float BuildingArmorCost = 2.5f;

        /// <summary>结构项数（未乘费率；2026-10-22 最终定案；**2026-12-26 二改：生物恢复攻守底盘 1 项**）：
        /// **生物 = 攻守底盘 1 + 效果槽（含印刷关键词槽）×1**（CountEffectSlots；CreatureCombatChassisItems=1）；
        /// 非生物 = 效果槽。三点免费底盘被占用后的盈余按卡型分配，结构项>3 的差额入灰加价。
        /// </summary>
        public static int ChassisItems(CardData card)
        {
            // 2026-12-26 三改：三卡型同式——结构项 = 效果槽 + 印刷关键词槽（攻/守改为按项计价，不计入结构项）
            int slots = CostDerivationService.CountEffectSlots(card);
            return CreatureCombatChassisItems + slots;
        }

        /// <summary>
        /// 超槽加价（恒 ≥0、永不退费，取整后入灰不吃 d(C)）；2026-10-22 最终定案统一为
        /// **结构项 × 费率 − 3 点额度**（生物/非生物同式）：
        /// **2026-12-26 二改（生物最低基准：攻守底盘 1 + 体力 1 + 血 1）**：纯白板 = 1 项（攻守）→ 盈余 2 灰入属性；
        /// 1 效果生物 = 2 项 → 盈余 1 灰；2 效果生物 = 3 项 → 盈余 0；3 效果 = 4 项 → 1 灰；4 效果 → 2 灰。
        /// 白板属性超额 = max(0, 攻×0.5 + 血×0.5 + 体×体力单价 − 2)；最低身材 1/1/1 或 0/2/1 恰好用满（= 0 灰）。
        /// </summary>
        public static int StructuralSurcharge(CardData card)
        {
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            int budget = (int)Math.Max(0f, cfg.ChassisBudget);
            int rate = Math.Max(1, (int)Math.Max(0f, cfg.ChassisItemRate));
            // 2026-11-28 用户定案（统一口径，取代 2026-11-03 生物特例）：三卡型同式——
            // 结构项按「效果槽 → 攻/守能力 → 剩余归特殊属性（奇迹速度/建筑耐久/生物属性减免）」的
            // 优先级占 3 点预算，**结构项>3 的差额入灰**；原先「首槽占预算、其余槽恒 +1 灰」的生物
            // 特例（slots−1）删除——两种写法对总价等价（差额−减免 恒等），但特例把「攻/守占不占预算」
            // 与「第几槽」混在一起，读不出用户要的优先级。
            return Math.Max(0, ChassisItems(card) * rate - budget);
        }

        /// <summary>
        /// 免费点 N（恒 ≥0）：3 点额度被结构项占用后的盈余，按卡型固定去向（类头②）——
        /// 奇迹=提速 / 建筑=折免费耐久底（FreeDurabilityBaseOf）/ 生物=免费属性底（FreeAttrBaseOf）/ 地牌=全额抵价。
        /// </summary>
        public static int SurplusOf(CardData card)
        {
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            int budget = (int)Math.Max(0f, cfg.ChassisBudget);
            int rate = Math.Max(1, (int)Math.Max(0f, cfg.ChassisItemRate));
            return Math.Max(0, budget - ChassisItems(card) * rate);
        }

        /// <summary>计价侧抵价点数（ApplyChassis 消费·ReduceBuckets 先灰后最高色）：建筑/生物/奇迹 = 0
        ///（建筑走免费耐久底、生物走免费属性底、奇迹走提速——均已在各自计价口内免除，无剩余抵价）；
        /// 地牌/其余 = N。</summary>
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

        /// <summary>生物免费属性额度（**单位：灰**；2026-12-26 二改）：3 灰底盘扣掉结构项（攻守底盘 1 + 效果槽/关键词槽）
        /// 后的剩余（白板 = 2 灰；1 槽 = 1 灰；≥2 槽 = 0）。攻/血/体按各自单价合计后一次扣减：
        /// 白板属性超额 = max(0, 攻×0.5 + 血×0.5 + 体×体力单价 − 2)；最低基准 血 1（0.5）+ 体力 1（1 灰）= 1.5 灰，
        /// 余 0.5 灰 = 1 个属性点 → 白板可出 1 攻 1 血（1/1/1）或 0 攻 2 血（0/2/1）。体力单价见
        /// CardCostConfig.StaminaUnitCost（2026-12-26 暂定 1 灰/点）。非生物恒 0。旧「点数池 2n」口径作废。</summary>
        public static int FreeAttrBaseOf(CardData card)
        {
            if (card == null || card.Supertype != Cardtype.Creature) return 0;
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            int budget = (int)Math.Max(0f, cfg.ChassisBudget);
            int rate = Math.Max(1, (int)Math.Max(0f, cfg.ChassisItemRate));
            // 2026-11-28 用户定案：底盘优先级 = 效果槽 → 攻/守能力 → 特殊属性。
            // 生物「特殊属性」= 属性费用减免（2 点属性/剩余点）；攻/守与效果槽一起先占预算，
            // 不再有「只数首个槽」或「攻/守不占坑」的特例（与 StructuralSurcharge 同式，总价等价）。
            int items = ChassisItems(card);
            return Math.Max(0, budget - items * rate);
        }

        /// <summary>卡型速度加成单源（2026-10-15 定案：速度归卡型免费额度默认分配；
        /// 2026-10-29 P6c 曾改 5−槽数，**2026-10-31 P12 回归 3−槽数**）：
        /// 奇迹 = max(0, 3 − 效果槽数)（CountEffectSlots 计全部效果槽；
        /// 代价行不计槽——2026-11-02 减费三选一改版：代价不占槽不压速度；
        /// 1 槽=速2、2 槽=速1、3 槽=速0、4 槽=速0；速度不收钱，卡费不变只变速度门，动态计算不落字段，
        /// SpeedBonus 字段已退役不再消费）；建筑/生物/地牌 = 0（建筑禁主动；
        /// 生物/建筑从手牌使用恒 0 速）。
        /// 注意：**不动 SurplusOf**——免费点仍管生物属性抵扣 / 建筑耐久 / 地牌抵价（改它会连带改价）。
        /// 消费口：GameActions.GetCardEffectDefinitions（效果 BaseSpeed 加和）、
        /// SpeedCalculator.GetCardCastSpeed（奇迹整卡施放速度门）、AtomText.ActivationPrefix（句首显示）。</summary>
        public static int KindSpeedBonusOf(CardData card)
        {
            if (card == null) return 0;
            if (card.Supertype == Cardtype.Spell)
                return Math.Max(0, 3 - CostDerivationService.CountEffectSlots(card));
            return 0;
        }

        /// <summary>建筑免费耐久底（2026-11-04 碑族0费改版）：免费点按耐久单价折算的免费耐久数
        /// ⌊SurplusOf ÷ DurabilityUnitCost⌋——1 槽碑=免费点 2 → 底 4（印刷耐久 4 内免卡价，
        /// 超出部分 0.5灰/点计价）。耐久单价≤0（全局免费耐久）→ 底=印刷值全免。非建筑恒 0。
        /// 计价消费：CardCostService.ComputeStatValue / StatBucketsOf（applyFreeBase 口径同生物属性底）。
        /// 取代旧「免费点全投耐久=入场+N 堆叠」（DurabilityBonusOf 同批退役）。</summary>
        public static int FreeDurabilityBaseOf(CardData card)
        {
            // 2026-12-26 三改：建筑底盘 3 灰 = 重型装甲 2.5 + 最低 1 耐久 0.5 → 用光；免费耐久底 = 1（额外 0.5 灰/点）。
            // 有槽位时结构项超预算（每槽 +1 灰），不再另扣耐久底（仍按最低 1 耐久 + 槽 1 灰/槽计）。
            if (card == null || card.Supertype != Cardtype.Enchantment) return 0;
            return 1;
        }

        /// <summary>建筑入场耐久总层数（单源，2026-10-17 定案：建筑一律走耐久经济）：
        /// 印刷耐久（下限 1——建筑必有耐久池；2026-11-04 碑族0费改版：免费点改抵卡价，
        /// 旧「印刷+免费点+N 堆叠」退役）；非建筑返回印刷值（装备=纯数据驱动）。
        /// 消费：EquipRules/MorphSystem 入场初始化 + 各显示口（卡面耐久/头顶配色基准）。</summary>
        public static int TotalDurabilityOf(CardData card)
        {
            if (card == null) return 0;
            if (card.Supertype != Cardtype.Enchantment) return card.Durability;
            return Math.Max(1, card.Durability);
        }

        /// <summary>结构费全额（费率 × 结构项，**无预算抵扣**）——衍生物口径专用
        ///（ContentPriceOf 组成部分：衍生物没走「入组 1 + 抽牌 2」，吃不到 3 点底盘）。
        /// 口径 = 攻/守/槽全算（分配改版不影响衍生物——无底盘即无免费点，三项照旧全额）。</summary>
        public static int StructureFeeFull(CardData card)
        {
            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig().CardCompositionConfig;
            int rate = Math.Max(1, (int)Math.Max(0f, cfg.ChassisItemRate));
            bool isCreature = card != null && card.Supertype == Cardtype.Creature;
            int items = (isCreature ? CreatureCombatChassisItems : 0)
                + CostDerivationService.CountEffectSlots(card);
            return items * rate;
        }

        /// <summary>
        /// 抵价逐点扣桶（原 ApplyChassisRefund 默认算法复活；RefundColor 自标已随字段删除退役）：
        /// 先扣灰桶（≥1 才扣），灰不足（奇迹常无灰分量）逐点从最高费用色桶扣（并列取枚举序靠前者）。
        /// 全桶空则停——抵价后可为 0（2026-10-10 放宽：免费地板=抵价耗尽即可，非「内容为 0 才免费」）。
        /// 2026-11-03 底盘改版配套：桶值浮点化（属性费真实小数后 mounted 恒 float，扣减仍逐整数点）。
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

        /// <summary>代价抵扣逐点扣桶·色锁版（2026-10-31 代价槽改版定案）：只在代价原子**可产出色**
        ///（allowed=引用行 ManaList 非零色）内扣——扣序同 <see cref="ReduceBuckets"/>（先灰后最高费用色，
        /// 并列取枚举序靠前者），每色下限 0、溢出丢弃、不穿底到他色。allowed 空=无抵扣面（分文不扣）。
        /// 返回实际扣减点数：生成面超出可抵色容量即失效——「单个代价至多将这张卡对应色费用完全清零」
        /// 由下限 0+不溢出他色两条共同保证。消费口：CardCostService.ApplyPayloadDeduction 单源。
        /// 2026-11-03 底盘改版配套：桶值浮点化（扣减仍逐整数点，≥1 阈值 1e-4 容差）。</summary>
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

        // 抉择价差溢价已废（2026-09-21）——抉择分支计槽 + 地牌按所选模式产元素承担防套利。
        // 底盘退费（ApplyChassisRefund）/瞬间奇迹豁免（IsInstantSpell）/SurplusToSpeed 计价豁免
        // 已删（2026-10-10 可支配底盘定案）；2026-10-15 卡型默认分配定案再退役：
        // 建筑二选一（ActivationFeeOffsetOf 发动费抵扣 / SurplusToDurability 字段——EffectExecutionEngine
        // 抵扣块与合成器开关同批拆除），改固定拆分「速1+其余入耐久」。
    }
}
