using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.Effects;
using GameBoard;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 全资源场面价值势能 Φ(s) 与奖励塑形（v4，2026-11-29 用户定案）。
    ///
    ///   Φ(s) = V(me) − V(opp)
    ///   V = V_battlefield + V_resources
    ///
    ///   V_battlefield：
    ///     · **普通战场卡 = 无底盘内容全价** `CardCostService.ContentPriceOf`（v4.3 2026-11-29）：
    ///       身材（含耐久）+ 关键词 K + 被动效果 E（**主动效果构筑期 0 费**）
    ///       + 结构费全额（攻/守/每个效果槽 ×1，**不吃 3 点底盘预算**）；
    ///       底盘 3 费已由「手牌 3/张固定」承担，战场不重复计底盘；
    ///     · **衍生物例外（2026-12-01 用户定案）：盘面值只走推导费** `DerivedTotal`（无底盘）；
    ///       「+2」是**收费**（`SummonUnitPrice` = 推导 + 2，卡价/奖励上限口径），不进盘面；
    ///       「凭空得一张卡（3）− 收费（2）= +1」记在**召唤行为**上（driver 行为项）——
    ///       盘面/收费/行为三处互不重复；
    ///     · 生物（含衍生物，**不分来源**）= 内容价（攻/血 0.5/点 + 攻/守/槽结构费 + K + 被动 E）
    ///       + 运行时攻血变化×0.5（伤害/增益经 GetPower/GetLife 反映，0.5=推导单价）；
    ///     · 结界/装备（含衍生物，**不分来源**）= **推导费 × 当前耐久 / 印刷耐久**（2026-12-01 用户定案：
    ///       满耐久 = 推导费；例 3 费 4 耐久 → 满 3、2/4 → 1.5；潮痕碑推导 0 → 0）；
    ///       不再用内容价、也不是"耐久 0.5/点"；
    ///     · 卡上状态按极性并入本卡价值：护甲 +1/层；毒素 −0.3/层；易损 **−0.5/层**（2026-12-01 修正：
    ///       此前每卡只扣一次、无视层数）；沉默 −30%（折扣「内容价 + 指示物/护甲项」，关键词折扣后另加）；
    ///       其余非属性指示物（圣盾/复生/潜行/坚韧/荆棘…及光环附加指示物）正面 +1/层、负面 −1/层；
    ///       冻结 ×0.7（与召唤失调同为状态折扣）；**力竭 −0.5**（2026-12-25 体力规则：体力余额归 0 的生物
    ///       扣 0.5，准备阶段恢复满额自动回 +0.5——承自 2026-12-03「横置 −0.5 进 Φ」口径，旧 ×0.8 与
    ///       行为项 −1 均退役）；
    ///     · 关键词：印刷词已含在推导档位 K 项；只补**运行时授予**的未印刷词（Grant 固定费计价，
    ///       缴械为负、其余为正）。
    ///   V_resources：
    ///     · 角色生命 **0.6/点**（v4.4：高于生物 0.5/点）；角色护甲 **0.6/层**（挡的是生命）；
    ///       角色临时护甲 **0.3/层**（2026-12-03 新增：吸收同护甲、对手回合末整清，按半价计）；
    ///     · 临时法力 1.0/个（四色同价不溢价；原 Any 彩 2026-12-25 定稿版已删）；地牌 2.0/块（横置不减地价，
    ///       收益在产出元素那一项——地牌横置=资源机制，不受生物耗体规则影响）；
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
    ///  - 2026-11-29 晚 v4.4：角色生命/护甲 1.2 → **0.6**（权重表同步）。
    ///  - 2026-12-01 塑形收口（用户定案「以塑形为唯一权威」）：清理三处自身不一致——
    ///    ① driver 侧 2026-11-23 的「战斗伤害 0.5 修正」删除（文档 §2.2 早登记为已删，代码此前未落地；
    ///       残留时打脸被压到 0.1/点、打对方生物 0/点，自对弈还归因错边）；
    ///    ② 易损改按层（原每卡只扣一次）；③ 耐久不再「内容价 0.5/点 + 指示物 1/层」双计，统一 0.5/点。
    ///  - 2026-12-03（B 口径）：横置从行为项 −1 改为 **Φ 状态价 −0.5**（重置自动回 +0.5；
    ///    0 值 token 可到 −0.5）；攻击/守卫 +0.5 行为奖励同批删除，普通攻击净额仍 −0.5。
    ///  - 2026-12-25（体力规则）：上面的「横置 −0.5」改义为**力竭 −0.5**（`IsExhausted()`）——
    ///    普攻只耗 1 体力，体力上限 &gt;1 的生物打一次不再力竭、不再扣这 0.5（见 CardDynamicValue 末尾）。
    /// </summary>
    public static class FieldValueReward
    {
        // ---- 权重参数（2026-11-29 v4 定案，单位统一=费）----
        /// <summary>角色生命权重（2026-11-29 v4.4：**0.6**/点——高于生物 0.5/点，低于 1.0；
        /// 打脸 2 伤 = 1.2，仍低于击杀横置 2/2（内容价 ≥2））</summary>
        public static float LifeWeight = 0.6f;
        /// <summary>角色护甲权重（2026-11-29 v4.4：**0.6**/层——挡的是生命，与生命同价）</summary>
        public static float ArmorWeight = 0.6f;
        /// <summary>角色临时护甲权重（2026-12-03 随临时护甲新增）：**0.3**/层——吸收口径与护甲同
        ///（挡的是生命），但对手回合末整清（2026-12-04 用户定案）、期望存续 ≤1 回合，按护甲半价计（与原子表
        /// 0.25 vs 0.5 的半价口径同向）。后手开局补偿 2026-12-03~12-22 曾为 10 层临时护甲，2026-12-23 起改回
        /// +5 永久护甲（走 ArmorWeight）。</summary>
        public static float TempArmorWeight = 0.3f;
        /// <summary>红快攻专用角色生命权重（2026-12-01 用户定案）：红的主要收益是打脸、实战里解场更强，
        /// **只对红预组座位**把角色生命从 0.6/点提到 **2.0/点**（该座位的 Φ 双方生命同权），全局仍 0.6。
        /// 消费口：`TideHeadlessDriver.Step` 按 `_seatTheme[seat]=="red"` 传 lifeWeight。</summary>
        public static float RedAggroLifeWeight = 2.0f;
        /// <summary>绿慢速专用地牌权重（v24 2026-12-01 P2 曾把绿座位提到 3.0；**2026-12-04 用户定案
        /// 撤回**：绿座位不再特殊，地牌统一 2.0/块——该座位 Φ 双方地牌同权，铺地净 −3+2=−1，
        /// 与其它卡组一致；横置产元素 +1 才补回。见下方 <see cref="LandTokenWeight"/> 全局值。
        /// 消费口：`TideHeadlessDriver.Step` 按 `_seatTheme[seat]=="green"` 传 landWeight。</summary>
        public static float GreenSeatLandWeight = 2.0f;   // 2026-12-04 用户定案：绿座位不再特殊——手牌 3、地 2（与其它卡组一致），落下即 −1，横置产费 +1 才补回
        /// <summary>绿座位「地牌上限」势能权重（2026-12-06 用户口径：早盘杠杆加给沃土）。
        /// 上限只由沃土 +2/张抬 → 每张沃土 = +2×该权重 的 Φ；状态项，不是固定奖金。
        /// 只在绿座位生效（driver 按 `_seatTheme=="green"` 传入；其它座位 0 = 旧行为零差）。
        /// 2026-12-07：加环境变量口 `TIDE_LAND_CAP_WEIGHT`（默认 0.5 = 旧行为零差），
        /// 供「上限权重是否改变早盘行为」的对照 run 用（M2f 诊断 §四）。静态初始化只在进程启动读一次。</summary>
        public static float GreenSeatLandCapWeight = ReadFloatEnv("TIDE_LAND_CAP_WEIGHT", 0.5f);

        /// <summary>浮点环境变量读取（缺省/非法 → fallback）；供 Φ 权重做对照实验用。</summary>
        private static float ReadFloatEnv(string name, float fallback)
        {
            var s = Environment.GetEnvironmentVariable(name);
            return float.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
        }
        /// <summary>临时法力权重（产出元素 = 1 费）</summary>
        public static float ManaWeight = 1.0f;
        /// <summary>（历史）万用元素权重（= 1 费，不溢价）——Any 彩元素 2026-12-25 定稿版已删，
        /// 钱包只有四色；常量保留供对账探针读。</summary>
        public static float WildManaWeight = 1.0f;
        /// <summary>地牌权重（2026-11-24 A4：3.0 → 2.0——「手牌 3 / 地牌 2 / 横置净 +1」；横置不打折）</summary>
        public static float LandTokenWeight = 2.0f;
        /// <summary>手牌权重（2026-11-24 A4：每张固定 +3，不乘卡面费）</summary>
        public static float HandWeight = 3.0f;
        /// <summary>生物属性单价（v4.2 2026-11-29：**0.5 费/点**，与推导同源 StatUnit=2）。
        /// 取值 = 当前 (攻+血)×0.5——运行时伤害/增益经 GetPower/GetLife 反映（属性类指示物回写），
        /// 静态部分另由 `DerivedTier − 印刷攻血×0.5` 补关键词/被动效果价。</summary>
        public static float CreatureStatUnit = 0.5f;
        /// <summary>耐久单价（仅**无卡数据的裸 Card** 兜底用；有卡数据的结界走「Σ效果值 + 耐久×0.5」）。</summary>
        public static float DurabilityUnitCost = 0.5f;
        // 2026-12-01 退役：CardArmorWeight/ToxinWeight/VulnerableWeight/SilenceDiscount/TappedDiscount
        // 全部删除——指示物统一走「极性 × 单层费用（原子表）× 层数」，横置不再折价。
        // 2026-12-03：横置改 Φ 状态价 −0.5（见 CardDynamicValue 末尾；TappedDiscount 仍不复活）；
        // 2026-12-25：横置改耗体后该项改义为力竭 −0.5。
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
        /// 手牌项=每张固定 HandWeight。
        /// lifeWeight：角色生命权重覆盖（2026-12-01 红预组专用：见 <see cref="RedAggroLifeWeight"/>）；
        /// null=用全局 <see cref="LifeWeight"/>（0.6）。
        /// landWeight：地牌权重覆盖（v24 2026-12-01 绿预组专用：见 <see cref="GreenSeatLandWeight"/>）；
        /// null=用全局 <see cref="LandTokenWeight"/>（2.0）。
        /// landCapWeight（2026-12-06 用户口径：早盘杠杆加给沃土）：只对我方加「地牌上限」项
        /// `w·landCap`——上限只由沃土 +2/张抬，等价于「每张沃土 +2w」，但它是状态项不是固定奖金，
        /// 不改探索逻辑。只加我方（对方上限随回合曲线免费涨，不能对减；见 GreenSeatLandCapWeight）。</summary>
        public static float ComputePotential(GameCore core, Player me, bool includeHand = true, float? lifeWeight = null, float? landWeight = null, float landCapWeight = 0f)
        {
            if (core == null || me == null) return 0f;
            float myTotal = TotalValue(core, me, includeHand, lifeWeight, landWeight);
            float oppTotal = TotalValue(core, me.Opponent, includeHand, lifeWeight, landWeight);
            float capBonus = landCapWeight != 0f ? landCapWeight * core.ElementPool.GetLandCap(me) : 0f;
            return myTotal - oppTotal + capBonus;
        }

        /// <summary>单步塑形奖励 λ·(Φ' − Φ)。</summary>
        public static float ShapingDelta(float potentialBefore, float potentialAfter, float lambda)
            => lambda * (potentialAfter - potentialBefore);

        /// <summary>某玩家的全部价值（战场 + 资源），供 TideObservation 使用（includeHand 语义见 ComputePotential）。</summary>
        public static float TotalValue(GameCore core, Player player, bool includeHand = true, float? lifeWeight = null, float? landWeight = null)
        {
            if (core == null || player == null) return 0f;
            return BattlefieldValue(core, player) + ResourceValue(core, player, includeHand, lifeWeight, landWeight);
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

        /// <summary>单卡动态价值（2026-12-01）：生物 = 内容价（攻/血+结构+K+被动 E）+ 运行时攻血；
        /// 结界/装备 = 推导费 × 当前耐久/印刷耐久；状态/关键词按极性并入。**不分衍生物/使用卡**。</summary>
        public static float CardDynamicValue(GameCore core, Card card)
        {
            if (card == null) return 0f;

            int pw = card.GetPower();
            int lf = card.GetLife();
            bool isCreature = (card is CardWrapper bw && bw.GetData()?.Supertype == Cardtype.Creature)
                              || (!(card is CardWrapper) && pw + lf > 0); // 裸 Card（token/复制）按属性

            var data = (card as CardWrapper)?.GetData();

            // 1) 基础价（2026-12-01 用户定案：**塑形只算场上内容**，且**不分衍生物/使用卡**）：
            //    生物 = 内容价（攻/血 0.5/点 + 攻/守/槽结构费 + K + 被动效果 E）+ 运行时攻血变化×0.5；
            //    结界/装备 = **推导费 × 当前耐久 / 原耐久**（不再用内容价：耐久是它的"身材"），
            //                挂载的自动效果费另算（当前仍含在推导费里，动态增删见 §4 待办）；
            //    法术不留在场上，本函数不处理。
            float value;
            if (data != null)
            {
                if (isCreature && pw + lf > 0)
                {
                    value = CardCostService.ContentPriceOf(data);
                    int printed = (data.Power ?? 0) + (data.Life ?? 0);
                    value += (pw + lf - printed) * CreatureStatUnit;
                }
                else if (!isCreature)
                {
                    // 结界/装备（含衍生物，**不分来源**）：2026-12-01 用户定案
                    //   值 = Σ 每个自动效果的费用 + 当前耐久 × 0.5
                    //   · 普通效果：效果原费用（DeriveElementCosts）
                    //   · 被分支减费的效果：用**奖励 x**（BranchRewardDerivedCost / EngineRewardCost）
                    //   例：潮痕碑（奖励 2 + 耐久 4×0.5=2）→ 满 4、2/4 → 3。
                    float effects = 0f;
                    foreach (var def in CardEffectConverter.ConvertAll(data.Effects, data.ID))
                    {
                        if (def == null || def.IsActivatedEffect) continue;
                        effects += AutomaticEffectValue(def);
                    }
                    int durNow = card.GetCounterCount(CounterRules.DurabilityCounter);
                    value = effects + durNow * 0.5f;
                }
                else
                {
                    value = CardCostService.ContentPriceOf(data);
                }
            }
            else
            {
                // 裸 Card（token/复制）：无卡数据，按属性推导单价兜底；非生物按耐久指示物兜底
                value = isCreature && pw + lf > 0 ? (pw + lf) * CreatureStatUnit : 0f;
                if (!isCreature)
                    value += card.GetCounterCount(CounterRules.DurabilityCounter) * DurabilityUnitCost;
            }

            // 1b) 动态效果（2026-12-01 用户定案：读卡的状态）：
            //     · **沉睡**（唯一的「场上无效」指示物）→ 整卡全部自动效果不再纳入塑形价，扣印刷效果价 E；
            //       栈上的「发动/效果无效」（`_isNullified`/`NullifyCounter`）与战场无关，**不影响**本计算。
            //     · **效果授予**（光环 `effectRef`，`LinkAuraSystem.GetGrantedEffectAuras` 单源，
            //       绝缘体受益者已在链内剔除）→ 加该效果价（与卡价 E 项同源 `DeriveElementCosts` 合计）。
            //     · **关键词授予**（光环 keyword 条目）→ 加该关键词价（与 K 项同源）；
            //       攻/血光环已在 GetPower/GetLife 体现，经运行时攻血差计价，不在此重复。
            //     指示物赋予已由下方 2) 逐类计价。
            if (data != null)
            {
                if (card.GetCounterCount(KeywordRules.SleepCounter) > 0)
                    value -= CardCostService.Derive(data)?.EAnchor ?? 0;
                // 光环/连接源（2026-12-01 Q5 用户定案）：**只把「光环部分」记 0**——扣掉该卡自己的
                // 连接光环费（LinkAuraPriceOf），身材/其它内容照算；光环价改由受益卡承担。
                if (IsAuraSource(data)) value -= CardCostService.LinkAuraPriceOf(data);
                var grants = LinkAuraSystem.GetGrantedEffectAuras(card);
                for (int i = 0; i < grants.Count; i++)
                    value += AuraGrantUnitPrice(grants[i].aura.effectRef);
                // 关键词授予走**指示物**（Q9 2026-12-01），已由 2) 逐层计价——不在此重复。
            }

            // 2) 状态指示物（StatKind 属性类跳过——已在 GetPower/GetLife 里）
            //    2026-12-01 Q6：指示物 = **极性符号 × 单层费用 × 层数**；单层费用取原子表该指示物
            //    授予原子行的价（`AtomicEffectTable` 的 ManaList 合计 = 单层费用），不再用固定 1/层；
            //    沉默不再折价（2026-12-01 Q8 删除 `SilenceDiscount`），按普通负面指示物计。
            foreach (var kv in card.EnumerateCounters())
            {
                if (kv.Value <= 0) continue;
                var spec = CounterRules.Find(kv.Key);
                if (spec == null) continue;
                if (spec.StatKind != StatCounterKind.None) continue; // 属性类：已回写
                if (spec.Id == CounterRules.DurabilityCounter) continue; // 结界身体：1) 已按耐久×0.5
                if (spec.Id == KeywordRules.SleepCounter) continue;      // 沉睡：1b 已按 −E
                if (spec.LayerRole == CounterLayerRole.Clock) continue;  // 冻结/紊乱走状态折扣

                float unit = CounterUnitPrice(spec.Id);
                value += kv.Value * unit
                         * (spec.Polarity == CounterPolarity.Negative ? -1f : 1f);
            }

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

            // 4) 状态折扣（召唤失调、冻结）
            float stateDiscount = 1f;
            if (KeywordRules.HasRushSickness(card)) stateDiscount *= RushSicknessDiscount;
            if (card.GetCounterCount(KeywordRules.FreezeCounter) > 0) stateDiscount *= FreezeDiscount;

            float finalValue = Math.Max(0f, value * stateDiscount); // 内容项保底 0（负面极端情况不拖累总势能）
            // 2026-12-03 用户定案（B 口径）：**横置计入 Φ 状态价 −0.5**——攻击/守卫/产费/自动触发
            // 一视同仁；回合开始重置自动回 +0.5。减在保底之后，0 值 token 横置可为 −0.5
            //（旧文档「横置另扣 1，可为 −1」的 0.5 版）。行为项里不再有「横置 −1」。
            // 2026-12-25 体力规则：横置改耗体，本项改读 **力竭**（IsExhausted：有体力上限且余额 ≤0）——
            // 任何耗体行动把体力用尽才扣；准备阶段 RestoreToFull 自动回 +0.5。非生物（上限 0）恒不扣。
            if (card.IsExhausted()) finalValue -= 0.5f;
            return finalValue;
        }

        /// <summary>指示物 → 授予原子（原子表「单层费用」= 该行 ManaList 合计）。2026-12-01 Q6。</summary>
        private static readonly Dictionary<string, AtomicEffectType> CounterAtomMap =
            new Dictionary<string, AtomicEffectType>
            {
                [KeywordRules.ArmorCounter] = AtomicEffectType.AddArmor,
                [KeywordRules.TempArmorCounter] = AtomicEffectType.AddTempArmor,   // 2026-12-03 随临时护甲新增
                [CounterRules.DivineShieldCounter] = AtomicEffectType.GrantDivineShield,
                [CounterRules.RebornCounter] = AtomicEffectType.GrantReborn,
                [CounterRules.StealthCounter] = AtomicEffectType.GrantStealth,
                [CounterRules.SpellShieldCounter] = AtomicEffectType.GrantSpellShield,
                [CounterRules.ToughnessCounter] = AtomicEffectType.GrantToughness,
                [CounterRules.RetaliationCounter] = AtomicEffectType.GrantRetaliation,
                [CounterRules.ToxinCounter] = AtomicEffectType.AddToxin,
                [CounterRules.VulnerableCounter] = AtomicEffectType.AddVulnerable,
                [CounterRules.SilenceCounter] = AtomicEffectType.Silence,
                [CounterRules.NullifyCounter] = AtomicEffectType.AddNullify,
            };

        /// <summary>指示物单层费用（原子表授予原子行的 ManaList 合计）；未登记 → <see cref="StateFallbackValue"/>。</summary>
        public static float CounterUnitPrice(string counterId)
        {
            if (string.IsNullOrEmpty(counterId)) return 0f;
            if (!CounterAtomMap.TryGetValue(counterId, out var type)) return StateFallbackValue;
            var cfg = AtomicEffectTable.GetByType(type);
            float cost = cfg?.TotalUnitCost ?? 0f;
            return cost > 0f ? cost : StateFallbackValue;
        }

        /// <summary>结界「一个自动效果」的场值（2026-12-01 用户定案）：
        /// · 未减费的效果 → **效果原费用**（`DeriveElementCosts`，不折）；
        /// · 被**分支减费**的效果（奖励带限制条件）→ **奖励 x × 0.5**
        ///   （`EngineRewardCost` / `BranchRewardDerivedCost`，与卡价分支阈值同源）；
        /// · **代价例外**：效果带代价载荷（`CostInstance.Payloads`）→ 直接用**效果原费用**（不 ×0.5，
        ///   代价减免的部分在代价支付处另付，见 §3 代价口径）。</summary>
        public static float AutomaticEffectValue(EffectDefinition def)
        {
            if (def == null) return 0f;
            var branch = FindBranch(def);
            if (branch == null) return CostDerivationService.DeriveElementCosts(def).Total;
            if (HasPayloadCost(def)) return CostDerivationService.DeriveElementCosts(def).Total;
            float x = branch.Settle == BranchSettleKind.Engine
                ? CostDerivationService.EngineRewardCost(branch.Then, def.TriggerTiming)
                : CostDerivationService.BranchRewardDerivedCost(branch.Then, branch.EffectId);
            return x * 0.5f;
        }

        /// <summary>效果是否带「代价」载荷（CostType.Payload 且 Payloads 非空）。</summary>
        private static bool HasPayloadCost(EffectDefinition def)
        {
            if (def?.Costs == null) return false;
            foreach (var c in def.Costs)
                if (c != null && c.Payloads != null && c.Payloads.Count > 0) return true;
            return false;
        }

        /// <summary>效果内的分支载荷（扁平 Effects / 节点化 Steps 双扫——与 HasEnginePayload 同扫法）。</summary>
        private static BranchPayload FindBranch(EffectDefinition def)
        {
            if (def?.Effects != null)
                foreach (var a in def.Effects)
                    if (a?.Branch != null) return a.Branch;
            if (def?.Steps != null)
                foreach (var s in def.Steps)
                    if (s?.Atomic?.Branch != null) return s.Atomic.Branch;
            return null;
        }

        /// <summary>光环/连接源判定：卡面带 `LinkAuras` 条目（stat/keyword/effectRef 任一）。
        /// 这类卡自身在场上记 0（威胁按「实际作用到的卡数」在受益者身上计）——2026-12-01 用户定案。</summary>
        public static bool IsAuraSource(CardData data)
            => data?.LinkAuras != null && data.LinkAuras.Count > 0;

        /// <summary>光环授予效果单价（与卡价 E 项同源：`DeriveElementCosts(def).Total`）；
        /// 取不到定义/解析失败 = 0（不猜价）。授权链=TriggerEngine.ResolveAuraGrant 同款。</summary>
        public static float AuraGrantUnitPrice(string effectRef)
        {
            if (string.IsNullOrEmpty(effectRef)) return 0f;
            try
            {
                var dto = EffectsLibrary.Get(effectRef);
                if (dto == null) return 0f;
                var def = CardEffectConverter.ConvertOne(EffectSlim.ToCardEffect(dto), dto.id ?? "");
                return def == null ? 0f : CostDerivationService.DeriveElementCosts(def).Total;
            }
            catch
            {
                return 0f;
            }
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

        /// <summary>某玩家的资源价值（生命 + 护甲 + 法力 bank + 地牌 + 手牌）。
        /// landWeight：地牌权重覆盖（2026-12-04 起绿座位与全局同值 2.0；v24 的 3.0 已退役——
        /// null=全局 LandTokenWeight=2.0，双方地牌同权，与红座位生命先例同型）。</summary>
        public static float ResourceValue(GameCore core, Player player, bool includeHand = true, float? lifeWeight = null, float? landWeight = null)
        {
            if (core == null || player == null) return 0f;

            float value = 0f;

            // 1) 生命（v4.4 2026-11-29 全局 **0.6/点**；红预组例外见 RedAggroLifeWeight=2.0）
            value += player.GetLife() * (lifeWeight ?? LifeWeight);

            // 1b) 护甲（v4.4 2026-11-29：**0.6/层**——挡的是生命，与生命同价）
            value += player.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter) * ArmorWeight;
            // 1c) 临时护甲（2026-12-03 新增：**0.3/层**——吸收同护甲但对手回合末整清，按半价计；
            //     后手补偿 2026-12-23 起为永久护甲，走上方 1b 项）
            value += player.GetCounterCount(CardCore.Attribute.KeywordRules.TempArmorCounter) * TempArmorWeight;

            // 2) 临时钱包（2026-10-11 现取现用：bank 退役；万能货币 Any 按 WildManaWeight 估值——
            //    彩元素 2026-12-25 定稿版已删——钱包只有四色，WildManaWeight 常量保留供对账探针）
            var pool = core.ElementPool.GetPool(player);
            if (pool != null)
            {
                foreach (var kv in pool.TempElements)
                    value += kv.Value * ManaWeight;
            }

            // 3) 地牌（横置不打折——地价恒定，横置的收益体现在「产出元素」那一项上，
            //    于是"横置一块地"净 Φ = 0（地）+ 1.0（元素）= +1。
            //    2026-12-04 用户定案：地价全卡组统一 2.0（绿座位 3.0 退役）——
            //    "把一张手牌当地打出"净 Φ = −3（手）+2（地）= −1；横置产费 +1 才回到 0）
            var pooledCards = core.ElementPool.GetPooledCards(player);
            if (pooledCards != null)
            {
                foreach (var pc in pooledCards)
                {
                    if (pc == null) continue;
                    value += landWeight ?? LandTokenWeight;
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
