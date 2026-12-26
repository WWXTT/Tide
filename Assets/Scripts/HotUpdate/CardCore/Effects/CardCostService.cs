using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>一行计价明细：标签 + 数值 + 颜色桶 + 阶段（S/K/E/f/Req/O）。</summary>
    public sealed class CostBreakdownLine
    {
        public string Label;
        public float Value;
        public ManaType? Color;
        public string Stage;

        public CostBreakdownLine(string stage, string label, float value, ManaType? color = null)
        {
            Stage = stage;
            Label = label;
            Value = value;
            Color = color;
        }
    }

    /// <summary>统一计价结果 —— 规则一·平衡的完整输出。</summary>
    public sealed class CardCostResult
    {
        /// <summary>推导档位 Ĉ = 实际卡费总额（逐色进位后）钳档帽（0=无内容；UI 卡面费数字）。
        /// 2026-10-22 恒推导定案：不读存档 costList——档位由推导自决，无「声明」概念；
        /// 2026-11-09 逐色进位定案：口径从 round(S+E+K) 改实际卡费总额。</summary>
        public int DerivedTier;

        /// <summary>推导价 D(Ĉ)，逐色向上取整（=支付价；2026-11-09 定案，ε=1e-4 与 NormalizeBill 同规则）。</summary>
        public ElementCost DerivedCost = new ElementCost();

        /// <summary>身材费 S（灰桶）。</summary>
        public int S;

        /// <summary>关键词费 K（Grant 原子固定费合计）。</summary>
        public int K;

        /// <summary>效果锚价 E（DeriveElementCosts 口径合计）。</summary>
        public int EAnchor;

        /// <summary>挂载效果定义数 N_active。</summary>
        public int ActiveEffectCount;

        /// <summary>D 逐色向上取整后的总和（恒整数）。</summary>
        public int DerivedTotal;

        /// <summary>抵扣需求 Req = max(0, D_total − C_total)（信息行——2026-09-11 规则一简化后不再有当量抵扣）。</summary>
        public int OffsetRequirement;

        /// <summary>符合规则一 ⟺ D ≤ C（2026-09-11 简化定案：代价当量抵扣下线，补偿改发黑/白元素）。</summary>
        public bool Conformant;

        /// <summary>【已废弃 2026-10-28 P1】黑白元素获得经济退役：代价=构筑期抵扣（P 行），不再产出元素。
        /// 本字段恒空——消费引用清理归 P4。</summary>
        public ElementCost Grants = new ElementCost();

        /// <summary>代价抵扣（P 行）**前**的逐色推导费（2026-10-29 P7 建造配套）：
        /// 代价抵扣作用前的 mounted（含底盘调整）。建造（BuildPaid）的
        /// 「每色卡费」账单基数与建额上限单源——预付先扣、代价后扣的重放起点。</summary>
        public ElementCost PrePayloadCost = new ElementCost();

        /// <summary>卡层代价价合计（P 行生成面=逐原子全价，2026-10-31 起可能大于实抵——超出可抵色容量即丢弃）。</summary>
        public int PayloadPrice;

        /// <summary>实际抵扣点数（2026-10-31 色锁定案 = min(价合计, 可产出色容量)）——净费公式与
        /// P 行明细的显示值；与 PayloadPrice 的差=超出「至多清零对应色」上限的无效生成面。</summary>
        public int PayloadApplied;

        /// <summary>抵扣色中文名（如「红」；无代价/无抵扣面=空串）——代价原子可产出色集合的显示形态。</summary>
        public string PayloadScopeZh = "";

        /// <summary>逐行明细（S / K 逐关键词 / E 逐效果 / C 结构 / P 代价 / D 推导费 / Req）。</summary>
        public List<CostBreakdownLine> Breakdown = new List<CostBreakdownLine>();
    }

    /// <summary>
    /// 统一卡牌计价服务 —— 规则一·平衡的唯一推导入口（UI 建议价与校验共用，不再有第二套公式）。
    ///
    ///   锚价（即时价，奇迹定价）= CostDerivationService.DeriveElementCosts（原样复用，含持续折扣）。
    ///   身材费 S(灰)  = (攻+血) / StatUnit（StatUnit=2：1费=2属性）。
    ///   关键词费 K    = Σ 关键词对应 Grant 原子的 BaseCost（固定费，颜色=原子亲和）。
    ///   卡层组合费用  = CardCompositionCost（底盘预算：超槽加价 / 剩余抵价，不参与锚价）。
    ///   D(Ĉ) = S灰 + 挂载包 + 卡层调整（减免发生在组合层：E/K 合计一次取整、最大余数法分色；
    ///   卡费在代价抵扣前**逐色向上取整**——2026-11-09 定案，与支付终点 NormalizeBill 同 ε 同规则）；D 只算一次，不迭代。
    ///   档位 Ĉ = 实际卡费总额（逐色进位后）钳档帽（2026-10-22 恒推导定案：不读存档 costList，
    ///   无循环依赖、无「声明」）；支付/地牌锁色/UI/召唤门槛全走推导值——costList 仅为显示缓存
    ///   （EnsureCost 装载时刷新，与推导不一致仅告警）。
    ///   **阶梯减价/延迟折已整删（2026-10-31 用户定案：f=d(Ĉ) 退役——无前中后期卡组概念，
    ///   所有卡组开局即榨取整体能力上限，高费卡不再按额度打折，S+E+K 全额计价）。**
    ///   抵扣需求 Req = max(0, D_total − (Ĉ + 结构费))（结构加价计入锚——支付不超「内容+结构」；
    ///   Req>0 只可能来自取整漂移，规则一巡检兜底用）。
    /// </summary>
    public static class CardCostService
    {
        /// <summary>召唤衍生物单只计价（2026-11-20 自 CostDerivation 召唤段提取单源）：
        /// = 模板卡推导费 DerivedTotal（负值钳 0）**+ 2**（召唤本体固定加成）。
        /// 2026-11-16 用户口径（最终）：召唤效果本体 0 费；1/1 去守卫/去攻击后推导费=0，故 0 费模板单只=2。
        /// 消费方（四处同源，防口径漂移）：①计价 ComputeAtomBaseAmount 召唤段（×数量成总价）；
        /// ②卡合成衍生物选卡器 cap 过滤（TokenTemplateCandidateOk）；③卡合成保存闸与装载期
        /// CheckBranchPayload 的「奖励位模板费+2 ≤ 分支奖励上限」复检；④奖励上限常量口径见
        /// ComposerCatalog.BranchRewardCapOf。模板 null（断链）返回 2——调用方另有断链报错，此处不重复拦。
        ///
        /// 递归闸（2026-12-13）：模板的效果召唤自身（A→A），或几张模板互召（A→B→A），会让
        /// Derive→原子计价召唤段→本方法无限递归到栈溢出杀进程——只有手写/直改 JSON 才造得出，装载校验不拦。
        /// 镜像引用效果深度的 <c>CostDerivationService._refCostDepth</c> 闸：重入到第 <see cref="MaxSummonPriceDepth"/> + 1 层
        /// 按断链口径返回 2。合法数据的模板链只有一两层，走不到闸——结果不变。</summary>
        public static float SummonUnitPrice(CardData template)
        {
            if (template == null || _summonPriceDepth >= MaxSummonPriceDepth) return 2f;
            _summonPriceDepth++;
            try
            {
                float unit = Derive(template)?.DerivedTotal ?? 0f;
                if (unit < 0f) unit = 0f;
                return unit + 2f;
            }
            finally { _summonPriceDepth--; }
        }

        /// <summary>召唤模板链计价的最大重入层数（见 <see cref="SummonUnitPrice"/> 的递归闸说明）。</summary>
        private const int MaxSummonPriceDepth = 8;

        // 当前线程的召唤模板计价重入层数（无头桥在后台线程跑对局，故 ThreadStatic——同 _refCostDepth）
        [ThreadStatic] private static int _summonPriceDepth;

        /// <summary>主入口：由卡内容推导完整结果（档位 Ĉ=推导总额所在档——不读存档 costList）。</summary>
        public static CardCostResult Derive(CardData card)
        {
            var result = new CardCostResult();
            if (card == null) return result;

            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig();
            var cc = cfg.CardCostConfig;

            // ---- 1) 身材费 S（灰桶）----
            float statValue = ComputeStatValue(card, cc, result.Breakdown);

            // ---- 2) 关键词费 K（Grant 原子固定费，无 value 缩放）----
            float keywordTotal;
            var kwBuckets = ComputeKeywordBuckets(card, result.Breakdown, out keywordTotal);

            // ---- 2b) 连接光环费 A（三轨制 2026-09-09；2026-10-12 持续折算退役：光环默认存在
            //即持续——不在这里收持续费），并入关键词桶同级参与取整 ----
            float auraTotal;
            var auraBuckets = ComputeLinkAuraBuckets(card, result.Breakdown, out auraTotal);
            foreach (var kv in auraBuckets)
            {
                kwBuckets.TryGetValue(kv.Key, out var prevKw);
                kwBuckets[kv.Key] = prevKw + kv.Value;
            }
            keywordTotal += auraTotal;

            // ---- 3) 效果锚价 E（经 CardEffectConverter，与运行时执行同口径）----
            // 主动能力（Activate_*，2026-09-08 定案）：构筑期不占卡费——元素锚价运行时现付
            // （发动 = 体力 + 扣锚价 + 选目标），不进 E 桶；但仍占技能挂载口（效果槽照常计——
            // 2026-10-02 用户定案维持：效果槽是 AI 侧每卡最大原子数限制的可见性锚，不可免）。
            float effectTotal = 0f;
            var effBuckets = new Dictionary<ManaType, float>();
            var effectDefs = CardEffectConverter.ConvertAllCached(card);
            foreach (var def in effectDefs)
            {
                if (def == null) continue;
                result.ActiveEffectCount++;
                if (def.IsActivatedEffect
                    && !(card.Supertype == Cardtype.Spell && !CostDerivationService.HasChoiceEffect(card)))
                {
                    // 2026-11-18 用户定案：**单效果奇迹的卡面费 = 主动效果锚价**（奇迹没有"场上发动"这回事）；
                    // 生物/建筑仍走"构筑期不计、发动时现付"，抉择奇迹由逐模式费（GetModeCost）承载。
                    result.Breakdown.Add(new CostBreakdownLine("E", $"主动 {def.DisplayName ?? def.Id}（构筑期不计锚价，运行时现付；占挂载口）", 0f));
                    continue;
                }

                float defTotal = 0f;
                // 作用次数档已随 2026-10-30 无上限定案整删——不再对非生物卡型归一次数分量；
                // 时机三档（2026-11-09：单次/多次 ×1；攻/守/体力生物专属 ×1.5）由 CostDerivation 内乘，
                // 多次成本由建筑耐久承担，生物专属次数由宿主自身行动承担。
                var defCost = CostDerivationService.DeriveElementCosts(def, 0); // 奇迹宿主永久档由迁移回填承载（Duration=Permanent）
                // 2026-11-18 修正：单效果奇迹的卡面费=主动锚价，但锚价必须是**效果级代价抵扣后的净费**
                //（血偿 6 红毛锚 − 消灭己方生物 3 = 净 3）。此前只把毛锚价计入 E 桶，代价净扣在
                // GetCardCost 的 AnchorDelta 里被减成 0 → 卡面/实付双涨。此处按 NetBill 单源入桶，
                // 与施放账单、拼抢比费同口径；抉择奇迹仍由逐模式费承载，不进 E 桶。
                if (def.IsActivatedEffect && card.Supertype == Cardtype.Spell
                    && !CostDerivationService.HasChoiceEffect(card))
                {
                    defCost = EffectActivationGate.NetBill(defCost, def.Costs);
                }
                // 宿主挂载系数（2026-11-13）：生物自动效果=原价×f；建筑=原价（频率由耐久付）。
                float mountFactor = CostDerivationService.HostMountFactor(def, card.Supertype);
                foreach (var color in defCost.NonzeroColors())
                {
                    var amount = defCost[color] * mountFactor;
                    effBuckets.TryGetValue(color, out var prev);
                    effBuckets[color] = prev + amount;
                    effectTotal += amount;
                    defTotal += amount;
                }
                result.Breakdown.Add(new CostBreakdownLine("E", $"效果 {def.DisplayName ?? def.Id} (锚价)", defTotal));
            }

            // ---- 4) 取整前推导总额（规则一对照用）----
            // 档位 Ĉ 的赋值已移至 DerivedTotal 之后（2026-11-09 逐色进位定案：口径=实际卡费总额钳档帽——
            // 旧 round(S+E+K) 档位概念源自已退役的延迟折 d(Ĉ)，现在只作显示数字）。
            // 档帽=地牌槽自然封顶 LandCurveCap 单源（2026-11-03 接入；旧独立 MaxTier=14 退役——
            // 池侧 14 硬顶 2026-10-15 已退役，此处是最后一处残留；成长效果加槽无上限，不影响本显示钳）。
            float rawTotal = statValue + keywordTotal + effectTotal;

            // ---- 5) L2 组合：E/K 汇桶 + S 入单灰桶（2026-11-14 基础属性归灰：攻/血/耐久同锚），E/K 总额一次取整、最大余数法分色（无延迟折）；
            // 卡费出口的逐色向上取整见 5b ----
            // 底盘预算（2026-09-10 攻/守效果化，取代旧挂载口曲线）：取整后落位——
            // 退费先灰后最高色（奇迹常无灰分量），加价入灰。
            // 底盘（2026-10-22 最终定案，取代 10-15 生物按槽加价）：结构项=攻/守+效果槽，
            // 结构项>3 差额入灰（生物/非生物同式）；免费点按卡型：生物→属性（灰桶 S）、奇迹→提速、
            // 建筑→耐久、地牌→全额抵价（先灰后最高色）。
            int surcharge = CardCompositionCost.StructuralSurcharge(card);
            if (surcharge > 0)
                result.Breakdown.Add(new CostBreakdownLine("C",
                    $"结构项 {CardCompositionCost.ChassisItems(card)} − 预算3 → +{surcharge} 入灰",
                    surcharge, ManaType.Gray));
            // 生物/建筑：免费额度 = 3 灰底盘 − 结构项（2026-12-26 三改：攻能/守能各 0.75 计入身材；建筑固定
            // 重型装甲 2.5 + 1 耐久 0.5 = 3 灰底盘用光；生物 0攻/1血/1体+攻守 = 3 灰用光 = 0 费）
            if (card.Supertype == Cardtype.Creature || card.Supertype == Cardtype.Enchantment)
            {
                int freeBase = CardCompositionCost.SurplusOf(card);
                if (freeBase > 0)
                    result.Breakdown.Add(new CostBreakdownLine("C",
                        $"免费额度 {freeBase} 灰（3 灰底盘 − 结构项 {CardCompositionCost.ChassisItems(card)}；2026-12-26 三改："
                        + (card.Supertype == Cardtype.Creature
                            ? "攻守能力各 0.75 灰计入身材，生物最低基准 0攻/1血/1体+攻守=3 灰用光"
                            : "建筑固定「重型装甲」2.5 + 1 耐久 0.5 = 3 灰用光") + "）", 0f));
            }
            else
            {
                int surplus = CardCompositionCost.SurplusOf(card);
                if (surplus > 0)
                {
                    if (card.Supertype == Cardtype.Spell)
                    {
                        result.Breakdown.Add(new CostBreakdownLine("C",
                            $"免费点 {surplus} → 发动速度 {surplus}（槽位从速度扣：{CardCompositionCost.ChassisItems(card)} 槽=速{surplus}；无抵价）",
                            0f));
                    }
                    else
                        result.Breakdown.Add(new CostBreakdownLine("C",
                            $"免费点 {surplus} → 抵价 {surplus}（先灰后最高色）", -surplus));
                }
            }

            var mounted = ApportionMounted(effBuckets, kwBuckets, StatBucketsOf(card, cc, applyFreeBase: true));
            ApplyChassis(card, mounted);

            // ---- 5b) 卡费逐色向上取整（2026-11-09 定案：卡组合阶段费用恒为整数）----
            // 口径 = 支付终点同款逐色进1（ε=1e-4）：卡上每色数字 == 实际每色扣费。
            // 进位在代价抵扣之前——抵扣是整数点，作用于玩家真正要付的整数卡费
            //（否则会出现「显示 1 红、红代价却抵不掉」的不一致）。
            // 进位尾差 ceilDrift 只喂规则一比较，不计超模。
            int ceilDrift = CeilBucketsInPlace(mounted);
            if (ceilDrift > 0)
                result.Breakdown.Add(new CostBreakdownLine("C",
                    $"逐色进位 +{ceilDrift}（0.5/点 身材·耐久进 1——卡组合阶段费用取整）", ceilDrift));

            // ---- 5c) 代价抵扣（2026-10-28 P1 定案：代价 = 构筑期抵扣；2026-10-31 色锁定案+指向化） ----
            // 施放期代价行（卡级行任指 + 非主动效果行）逐原子 PayloadUnitGrant 求和，
            // 只在代价原子可产出色（行 ManaList 非零色）内逐点扣、每色下限 0（溢出丢弃）——
            // 单个代价至多把对应色费用清零，不溢出到他色。衍生物内容全价不抵扣（ContentPrice*）。
            int payloadPoints = SumPayloadPrice(card);
            result.PrePayloadCost = ToElementCost(mounted); // P7：抵扣前留影（建造账单基数/上限单源）
            result.PayloadPrice = payloadPoints;
            // 奇迹不在此桶预扣（2026-10-31 代价指向化）：施放期代价对「基价+锚价」整笔施放账单
            // 色锁净费——单源在 GameActions.GetCardCost 奇迹分支（在此预扣会造成锚价合并后双扣）。
            // 纯奇迹 Derive 桶本就恒空（效果全主动不入 E 桶），实际差异面=带非主动内容的奇迹。
            if (payloadPoints > 0 && card.Supertype != Cardtype.Spell)
            {
                result.PayloadApplied = ApplyPayloadDeduction(mounted, card);
                result.PayloadScopeZh = PayloadScopeZh(card);
                result.Breakdown.Add(new CostBreakdownLine("P",
                    $"代价抵扣 −{result.PayloadApplied}（限{result.PayloadScopeZh}·至多清零该色）", -result.PayloadApplied));
            }

            foreach (var kv in mounted)
            {
                result.DerivedCost[kv.Key] = kv.Value;
                result.Breakdown.Add(new CostBreakdownLine("D", $"推导费 {kv.Key} ×{kv.Value}", kv.Value, kv.Key));
            }
            result.S = (int)Math.Round(statValue, MidpointRounding.AwayFromZero);
            result.K = (int)Math.Round(keywordTotal, MidpointRounding.AwayFromZero);
            result.EAnchor = (int)Math.Round(effectTotal, MidpointRounding.AwayFromZero);
            // 2026-11-09 逐色进位定案：DerivedCost 已恒整数——总额取整仅清浮点尾差（必然整数）。
            result.DerivedTotal = (int)Math.Round(result.DerivedCost.Total, MidpointRounding.AwayFromZero);
            // 推导档位 Ĉ = 实际卡费总额钳档帽（0=无内容；仅作 UI 卡面费数字，不参与计价）
            result.DerivedTier = result.DerivedTotal > 0
                ? Math.Clamp(result.DerivedTotal, 1, (int)cfg.GameRulesConfig.LandCurveCap) : 0;

            // ---- 6) 规则一：D ≤ Ĉ + 结构费 直判（2026-10-31 阶梯减价删除后锚含结构费）----
            // 延迟折删除后 D = ceil(真值) + 结构加价 − 底盘抵价 − 代价抵扣：结构加价是「内容+结构」锚内的
            // 真实费用（超槽=多占预算），不再视为超模；Req>0 只可能来自取整漂移——巡检兜底用。
            // 代价抵扣（5c）先于本判——净费参与。对照值 Ĉ₁=max(1, ceil(S+E+K)) 上不钳档帽
            //（2026-10-29）：若照钳后档判，rawTotal>档帽的卡 Ĉ 恒钉上限而 D 随内容增长，
            // D≤Ĉ 结构性不可满足（教学三 Boss 末日降临 rawTotal34→档14/D26 即此——时值旧帽14）；下钳 1 与档位口径一致。
            // 规则一按「进位前」比较（round → ceil 同步换，2026-11-09）：逐色进位漂移不算超模——
            // ceilBase = ceil(抵扣前真值) − 实抵（抵扣是整数点，恒等）。
            int ruleTier = rawTotal > 0f ? Math.Max(1, (int)Math.Ceiling(rawTotal - 1e-4f)) : 0;
            int ceilBase = result.DerivedTotal - ceilDrift;
            result.OffsetRequirement = Math.Max(0, ceilBase - ruleTier - surcharge);
            result.Conformant = result.OffsetRequirement == 0;
            result.Breakdown.Add(new CostBreakdownLine("Req",
                $"规则一 D{result.DerivedTotal} ≤ Ĉ{ruleTier}+结构{surcharge}（逐色进位 +{ceilDrift} 不计超模）", result.OffsetRequirement));

            // ---- 6b) 黑白获得汇总已删（2026-10-28 P1 定案）：代价=构筑期抵扣（5b），不再发放任何元素；
            // Grants 字段留空不填（引用清理 P4 处理）----
            return result;
        }

        // ======================================== 衍生物内容全价（2026-10-10 无底盘定案） ========================================

        /// <summary>卡面「光环条目部分」的价格合计（与 Derive/ContentPrice 同一计价链；2026-12-13 起
        /// 生物宿主的全部条目——连接光环 scope<=0 与范围光环 scope>0——都与建筑同链计价）。
        /// Φ 用（2026-12-01 Q5）：光环/连接源卡只把**光环部分**记 0，其价格改由受益卡按实际作用数承担。</summary>
        public static float LinkAuraPriceOf(CardData card)
        {
            if (card == null) return 0f;
            ComputeLinkAuraBuckets(card, null, out var total);
            return total;
        }

        /// <summary>
        /// 衍生物内容全价（总量）：S（含耐久）+ K + E 逐色口径全额，再 + 结构费全额
        /// （攻/守/槽 × ChassisItemRate，无 3 点预算抵扣）——衍生物没走「入组 1 + 抽牌 2」通道，
        /// 吃不到底盘，SummonToken 单价 = 本值（CostDerivation 消费）。
        /// 口径与 Derive 同源：主动不进 E 桶
        /// （运行时现付——衍生物持续在场时同规则，槽位费已由结构费全额承担）；
        /// 取整同法（一次 AwayFromZero + 最大余数分色，结构费取整后入灰）。
        /// </summary>
        public static int ContentPriceOf(CardData card)
        {
            // 2026-11-03 属性费真实小数：桶值 float——总量四舍五入（衍生物内容价随口径走小数）
            int total = 0;
            foreach (var v in ContentPriceByColor(card).Values) total += (int)Math.Round(v, MidpointRounding.AwayFromZero);
            return total;
        }

        /// <summary>衍生物内容全价（逐色分布；SummonToken 分色计价同构成）。白板模板 = 灰（S+结构费）。</summary>
        public static Dictionary<ManaType, float> ContentPriceByColor(CardData card)
        {
            var empty = new Dictionary<ManaType, float>();
            if (card == null) return empty;

            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig();
            var cc = cfg.CardCostConfig;

            float keywordTotal;
            var kwBuckets = ComputeKeywordBuckets(card, null, out keywordTotal);
            float auraTotal;
            foreach (var kv in ComputeLinkAuraBuckets(card, null, out auraTotal))
            {
                kwBuckets.TryGetValue(kv.Key, out var prevKw);
                kwBuckets[kv.Key] = prevKw + kv.Value;
            }

            var effBuckets = new Dictionary<ManaType, float>();
            foreach (var def in CardEffectConverter.ConvertAllCached(card))
            {
                if (def == null || def.IsActivatedEffect) continue;
                var defCost = CostDerivationService.DeriveElementCosts(def, 0);
                float mountFactor = CostDerivationService.HostMountFactor(def, card.Supertype); // 生物×f / 建筑原价
                foreach (var color in defCost.NonzeroColors())
                {
                    effBuckets.TryGetValue(color, out var prev);
                    effBuckets[color] = prev + defCost[color] * mountFactor;
                }
            }

            // 全额计价 + 结构费全额入灰——不走 ApplyChassis（衍生物无底盘，无剩余可支配）
            //（2026-11-14 基础属性归灰：衍生物身材同样入单灰桶，结构费仍灰）
            var mounted = ApportionMounted(effBuckets, kwBuckets, StatBucketsOf(card, cc));
            int structureFee = CardCompositionCost.StructureFeeFull(card);
            if (structureFee > 0)
            {
                mounted.TryGetValue(ManaType.Gray, out var g);
                mounted[ManaType.Gray] = g + structureFee;
            }
            return mounted;
        }

        /// <summary>
        /// 装载/构造统一计价口（2026-10-22 恒推导定案，取代「声明优先」惯例）：内容身份 + 推导费刷新。
        /// card.Cost 为**显示缓存**——恒刷新为推导值（非抉择=Derive 分布；抉择=最大模式费）；
        /// 存档值与推导不一致仅告警（定位陈旧 costList 用），不参与运行时支付。
        /// D=0（无身材无效果无关键词）→ 空费用=0 费卡（GetRuntimeCost 返回全零，不落 {Gray:1} 默认）。
        ///
        /// 抉择卡（2026-09-07 定案沿用）：①构筑期推导全部模式费写入 ModeCostCache
        ///（发动时只读不重推导）；②支付与**地牌产元素**均按玩家所选模式（GameActions.GetCardCost /
        /// ElementPool.AddCardToPool 的 modeIndex，与出牌同口径）；Cost 显示缓存=最大模式费（UI/排序口径）。
        /// </summary>
        public static void EnsureCost(CardData card)
        {
            if (card == null) return;

            // 内容身份与费用同管线重推算（2026-09-09 定案）：拆散的效果内容哈希 + 组合哈希，
            // 混入原子表指纹——表冻结则身份稳定；此处先于一切分支，保证所有装载/重生成路径都推导。
            CardIdentityService.EnsureIdentity(card);

            // 代价栏契约已随 2026-10-31 代价指向化退役：不再「单卡单条」——代价逐行挂目标
            //（卡级行 TargetAttr 指向基础属性 / 效果级行挂所在效果），每行各占 1 槽、各算各的
            //（施放期 vs 发动期两桶见 CollectCostEntries）。

            if (CostDerivationService.HasChoiceEffect(card))
            {
                var modes = DeriveModeCosts(card);
                var maxCost = MaxModeCost(modes);
                WarnIfCostStale(card, maxCost);
                card.Cost = maxCost;
                card.ResetCache(); // 清 _totalCost/费用缓存——最后回填
                card.ModeCostCache = modes;
                WarnPayloadColorMismatch(card); // 2026-11-06 同色定案：费用推导期非法代价报警
                return;
            }

            var derived = card.DerivedCostCache;
            if (derived == null)
            {
                derived = Derive(card).DerivedCost;
                card.DerivedCostCache = derived;
            }
            WarnIfCostStale(card, derived);
            card.Cost = derived.Clone();
            card.ResetCache();
            card.DerivedCostCache = derived; // ResetCache 会清，回填
            WarnPayloadColorMismatch(card); // 2026-11-06 同色定案：费用推导期非法代价报警
        }

        /// <summary>2026-11-06 同色定案报警（EnsureCost 单口，一次性去重；同日基准收口=效果主干色）：
        /// 代价原子色不在**归属效果**主干色内 → TideLog.Warn（只报不改；数据沿旧档仍可加载，由人改数）。
        /// 编辑器菜单域 TideLog 无 sink 只进 Editor.log——RunDiscountExclusiveAudit ④段复扫补可见性。</summary>
        private static readonly HashSet<string> _payloadColorWarned = new HashSet<string>(StringComparer.Ordinal);
        private static void WarnPayloadColorMismatch(CardData card)
        {
            if (card == null || !HasPayloadCost(card)) return;
            List<string> bad;
            try { bad = PayloadColorMismatches(card); }
            catch (Exception e) { TideLog.Warn($"[CardCostService] 代价同色检查异常：{e.Message}"); return; }
            if (bad.Count == 0) return;
            string key = (card.ID ?? card.CardName ?? "?") + "|" + string.Join(";", bad);
            if (!_payloadColorWarned.Add(key)) return;
            foreach (var b in bad)
                TideLog.Warn($"[CardCostService] 代价色不符：卡「{card.CardName ?? card.ID}」({card.ID}) {b}");
        }

        /// <summary>存档 costList 与推导不一致 → 告警（仅观测不阻塞——编辑器定位陈旧费用快照用；
        /// 运行时支付价恒走推导，与存档无关）。空存档（null/全零）不算陈旧——首次装载/新生卡常态。
        /// 2026-11-09 逐色进位：比对改进位口径——旧档带 .5 的快照（0.5 ↔ 1）不算陈旧，
        /// 避免 84 张旧 costList 每张刷一条 Warning。</summary>
        private static void WarnIfCostStale(CardData card, ElementCost derived)
        {
            var stored = card.Cost;
            if (stored == null || stored.IsZero) return;
            foreach (ManaType color in Enum.GetValues(typeof(ManaType)))
            {
                if (Math.Abs((int)Math.Ceiling(stored[color] - 1e-4f) - derived[color]) > 0.001f)
                {
                    TideLog.Warn($"[CardCostService] 卡 {card.ID}({card.CardName}) 存档费用 {stored} 与推导 {derived} 不一致" +
                        "——已按恒推导定案刷新显示缓存（调原子表/内容后重存卡表即可消除本告警）");
                    return;
                }
            }
        }

        // ======================================== 抉择 per-mode 计价 ========================================

        /// <summary>
        /// 构筑期推导全部模式费用（与 Derive 同口径：L1 原子锚价 → L2 组合含挂载口 → 整卡取整分色；
        /// 延迟折已删，2026-10-31）。
        /// 两遍式：第一遍取各模式效果锚桶（未取整）——「模式0=最高消耗」契约按原始锚价判；
        /// 第二遍组装（S 入灰桶——档位逐模式自决，不读存档 costList）。
        /// 无抉择卡返回空表。
        /// prePayloadOut（2026-10-29 P7 建造配套）：非 null 时逐模式追加**代价抵扣前**的费用
        ///（与返回表同序同长——GetPrePayloadCost 抉择分支消费）。
        /// </summary>
        public static List<ElementCost> DeriveModeCosts(CardData card, List<ElementCost> prePayloadOut = null)
        {
            var result = new List<ElementCost>();
            int modeCount = CostDerivationService.GetModeCount(card);
            if (card == null || modeCount <= 1) return result;

            var cfg = ValueSystemConfigManager.Instance.GetOrCreateConfig();
            var cc = cfg.CardCostConfig;

            // 模式无关三块（与 Derive 共用助手，防口径漂移；无 breakdown 记录）
            float keywordTotal;
            var kwBuckets = ComputeKeywordBuckets(card, null, out keywordTotal);

            // 连接光环费并入关键词桶（与 Derive 的 2b 同口径）
            float auraTotal;
            foreach (var kv in ComputeLinkAuraBuckets(card, null, out auraTotal))
            {
                kwBuckets.TryGetValue(kv.Key, out var prevKw);
                kwBuckets[kv.Key] = prevKw + kv.Value;
            }
            keywordTotal += auraTotal;

            var effectDefs = CardEffectConverter.ConvertAllCached(card);
            // 2026-11-14 基础属性归灰：抉择各模式共用同一份身材单灰桶（模式无关块）；
            // 2026-11-03 底盘改版：免费属性底在桶内免除（与 Derive 同基）
            var statBuckets = StatBucketsOf(card, cc, applyFreeBase: true);

            // ---- 第一遍：各模式效果锚桶（DeriveElementCosts 的 modeIndex 分支，未折未取整）----
            // 主动能力与 Derive 同口径：构筑期不占卡费（运行时现付），各模式桶一律跳过。
            var modeBuckets = new List<Dictionary<ManaType, float>>();
            var rawTotals = new List<float>();
            for (int m = 0; m < modeCount; m++)
            {
                var effBuckets = new Dictionary<ManaType, float>();
                foreach (var def in effectDefs)
                {
                    if (def == null) continue;
                    if (def.IsActivatedEffect) continue;
                    var defCost = CostDerivationService.DeriveElementCosts(def, m); // 奇迹宿主永久档由迁移回填承载（Duration=Permanent）
                    float mountFactor = CostDerivationService.HostMountFactor(def, card.Supertype); // 生物×f / 建筑原价
                    foreach (var color in defCost.NonzeroColors())
                    {
                        effBuckets.TryGetValue(color, out var prev);
                        effBuckets[color] = prev + defCost[color] * mountFactor;
                    }
                }
                modeBuckets.Add(effBuckets);

                float total = 0f;
                foreach (var v in effBuckets.Values) total += v;
                rawTotals.Add(total);
            }

            // 数据契约（2026-09-07 用户定案）：模式序号 0 = 最高消耗——编辑界面遵守；
            // 规则一 Derive 按首模式推导即按最大模式，口径由此闭合。违约仅警告不纠正（计价按真实数据算）。
            float tierMax = 0f;
            foreach (var t in rawTotals) if (t > tierMax) tierMax = t;
            if (rawTotals[0] < tierMax - 0.001f)
                TideLog.Warn($"[CardCostService] 抉择卡 {card.ID} 模式0非最高消耗（{rawTotals[0]} < {tierMax}）——违反数据契约（编辑界面应把最高消耗放在序号0）");

            // 卡层组合费用：抉择价差溢价已废（2026-09-21）——身材费入单灰桶（2026-11-14 基础属性归灰）；
            // 抉择的弹性费在结构项计槽（每分支一个效果槽，CountEffectSlots），对模式均匀。

            // ---- 第二遍：L2 组合 + 逐色进位（与 Derive 的 ApportionMounted/5b 同口径）----
            // 支付按所选模式（延迟折已删，各模式费随各自总额全额，不读存档 costList）。
            for (int m = 0; m < modeCount; m++)
            {
                var mounted = ApportionMounted(modeBuckets[m], kwBuckets, statBuckets);
                ApplyChassis(card, mounted); // 底盘（2026-10-10 可支配）：超槽加价入灰 / 剩余抵价（先灰后最高色）
                CeilBucketsInPlace(mounted); // 逐色进位（2026-11-09 定案，与 Derive 5b 同口径）——进位后 prePayloadOut 即整数快照
                if (prePayloadOut != null) prePayloadOut.Add(ToElementCost(mounted)); // P7：抵扣前留影
                // 代价抵扣（2026-10-31 色锁定案+指向化）：抉择卡逐模式吃同一笔施放期代价
                //（色锁单源——只扣可产出色；主动效果行不在此桶，各模式容量不同，实抵随模式自决）。
                // 奇迹跳过——施放账单净费单源在 GetCardCost（整笔=基价+锚价，防双扣）。
                if (SumPayloadPrice(card) > 0 && card.Supertype != Cardtype.Spell)
                    ApplyPayloadDeduction(mounted, card);
                result.Add(ToElementCost(mounted));
            }
            return result;
        }

        /// <summary>
        /// 读取某模式的支付费用（构筑期缓存；缓存缺失时兜底重推导——正常路径 EnsureCost 已填）。
        /// 返回副本：调用方在其上叠加 CostUp/CostDown 指示物层，不污染缓存。
        /// 全零=该模式免费（推导为 0 是定价结果，不落 {Gray:1} 默认）。
        /// </summary>
        public static ElementCost GetModeCost(CardData card, int modeIndex)
        {
            if (card == null) return new ElementCost();
            if (card.ModeCostCache == null || card.ModeCostCache.Count == 0)
                card.ModeCostCache = DeriveModeCosts(card); // 兜底：手构卡未走装载链
            if (card.ModeCostCache.Count == 0) return new ElementCost();

            int idx = Math.Clamp(modeIndex, 0, card.ModeCostCache.Count - 1);
            return card.ModeCostCache[idx].Clone();
        }

        /// <summary>
        /// 运行时支付价单源（2026-10-22 恒推导定案）：抉择卡=所选模式费；其余=整卡推导费。
        /// GameActions.GetCardCost 全消费面（预检/扣费/pending/AI/UI 预览）经此口——存档 costList
        /// 不参与支付。DerivedCostCache 记忆化（ResetCache 失效），AI 枚举高频调用不逐次重推导。
        /// 返回副本：调用方叠加指示物/锚价层，不污染缓存。全零=免费（推导为 0 是定价结果）。
        /// </summary>
        public static ElementCost GetRuntimeCost(CardData card, int modeIndex = 0)
        {
            if (card == null) return new ElementCost();
            if (CostDerivationService.HasChoiceEffect(card)) return GetModeCost(card, modeIndex);
            var cached = card.DerivedCostCache;
            if (cached == null)
            {
                cached = Derive(card).DerivedCost;
                card.DerivedCostCache = cached;
            }
            return cached.Clone();
        }

        /// <summary>最大模式费（总额最高的那套分布；全空返回全零）。地牌值/排序键用。</summary>
        public static ElementCost MaxModeCost(List<ElementCost> modes)
        {
            ElementCost best = null;
            float bestTotal = -1f;
            foreach (var m in modes)
            {
                if (m == null) continue;
                float total = m.Total;
                if (total > bestTotal)
                {
                    bestTotal = total;
                    best = m;
                }
            }
            return best?.Clone() ?? new ElementCost();
        }

        /// <summary>
        /// 代价抵扣（P 行）**前**的逐色卡费 + 实际抵扣点数（2026-10-31 色锁口径）：
        /// 建造（BuildPaid）的账单基数与建额上限同口——预付先扣、代价后扣的重放起点。
        /// payloadApplied=min(价合计, 可产出色容量)——净费公式「推导 X − 抵扣 N = 净费 Y」的 N，
        /// 与 Derive 内实际扣减量同值；重放扣桶本身走 ApplyPayloadDeduction 单源。
        /// 抉择卡返回所选模式；无缓存直推导（仅已建额非零的卡走此口——冷路径，不做记忆化，
        /// 与 GetRuntimeCost 的热路径隔离）。
        /// </summary>
        public static void GetPrePayloadCost(CardData card, int modeIndex, out ElementCost preCost, out int payloadApplied)
        {
            preCost = new ElementCost();
            payloadApplied = 0;
            if (card == null) return;

            if (CostDerivationService.HasChoiceEffect(card))
            {
                var pre = new List<ElementCost>();
                DeriveModeCosts(card, pre);
                if (pre.Count > 0)
                {
                    preCost = pre[Math.Clamp(modeIndex, 0, pre.Count - 1)];
                    payloadApplied = Math.Min(PayloadPriceOf(card), PayloadCapacity(preCost, card));
                    return;
                }
                // 单模式退化（HasChoiceEffect 而 GetModeCount≤1——防御）：走整卡推导
            }
            var result = Derive(card);
            preCost = result.PrePayloadCost;
            payloadApplied = result.PayloadApplied;
        }

        /// <summary>卡层代价价合计公开口（P7 建造账单重放 ReduceBuckets 消费；SumPayloadPrice 单源包装）。</summary>
        public static int PayloadPriceOf(CardData card) => card == null ? 0 : SumPayloadPrice(card);

        // ======================================== 代价同色（2026-11-06 定案） ========================================

        /// <summary>卡牌有效色集合（不含灰/任意）：Derive 的**抵扣前**推导色（身材/关键词/非主动效果）
        /// ∪ 每个主动效果锚价色。等价于「玩家实际会付的非灰颜色」。
        /// 2026-11-06 同色定案当日基准收口：代价同色基准已改用**效果主干色**
        /// <see cref="EffectTrunkColors"/>（逐行归属效果比对），本口不再是代价色基准——保留作卡级配色参考口。</summary>
        public static HashSet<ManaType> EffectiveColorsOf(CardData card)
        {
            var set = new HashSet<ManaType>();
            if (card == null) return set;
            void AddColors(ElementCost cost)
            {
                if (cost == null) return;
                foreach (var m in cost.NonzeroColors())
                    if (m != ManaType.Gray && cost[m] > 0f) set.Add(m);
            }
            AddColors(Derive(card).PrePayloadCost);
            if (card.Effects != null)
                foreach (var fx in card.Effects)
                    if (fx != null && CostDerivationService.IsActivatedEffectData(fx))
                        AddColors(fx.AnchorCost);
            return set;
        }

        /// <summary>效果主干色集合（不含灰）——2026-11-06 同色定案·同日基准收口：代价同色基准
        /// 从卡有效色改为**效果主干色**（吸取 红+绿 → 代价只能从红/绿里选；单绿效果不得以吸取作代价）。
        /// 口径 = 效果 Steps 主干原子（kind==0）计价色并集；门分支载荷不参与（代价色不得自证）；
        /// 主干空=空集（仅纯灰代价合法）。消费方：PayloadColorMismatches（费用推导报警·逐行归属）、
        /// EffectComposerScreen.CostGateColors（代价门候选过滤/落槽防御）——两处共用，勿分叉。</summary>
        public static HashSet<ManaType> EffectTrunkColors(CardEffectData fx)
            => TrunkColorsOfSteps(fx?.Steps);

        /// <summary>主干色枚举本体（EffectTrunkColors 的步骤级口——合成器编辑态传 _graph.steps，
        /// 审计态传 CardEffectData.Steps，同一枚举勿复制）。</summary>
        public static HashSet<ManaType> TrunkColorsOfSteps(List<EffectStepData> steps)
        {
            var set = new HashSet<ManaType>();
            if (steps == null) return set;
            foreach (var s in steps)
            {
                if (s == null || s.kind != 0 || s.atomic == null) continue;
                var mana = AtomicEffectTable.GetByHashId(s.atomic.refId)?.ManaList;
                if (mana == null) continue;
                foreach (var m in mana.NonzeroColors())
                    if (m != ManaType.Gray && mana[m] > 0f) set.Add(m);
            }
            return set;
        }

        /// <summary>代价原子色是否允许（2026-11-06 同色定案）：原子的每个非灰色都必须落在
        /// 卡牌有效色内；纯灰/无色代价视为中性放行（不参与同色约束）。</summary>
        public static bool PayloadColorAllowed(ElementCost atomCost, HashSet<ManaType> cardColors)
        {
            if (atomCost == null) return false;
            foreach (var m in atomCost.NonzeroColors())
            {
                if (m == ManaType.Gray || atomCost[m] <= 0f) continue;
                if (cardColors == null || !cardColors.Contains(m)) return false;
            }
            return true;
        }

        /// <summary>代价同色违规扫描（2026-11-06 定案·同日基准收口；只报不改）：逐行**归属效果**比对——
        /// 效果级行（fx.Costs）对照所在效果主干色 <see cref="EffectTrunkColors(CardEffectData)"/>
        ///（卡级行已随 2026-11-08 代价效果级化整删——代价只挂效果）。
        /// 返回「行归属/原子/原子色/效果色」明细。费用推导口（EnsureCost）据此打一次性 Warning
        ///（编辑器菜单域 TideLog 无 sink 只进 Editor.log——RunDiscountExclusiveAudit ④段复扫补可见性）；
        /// 不并入 PayloadCostViolations 硬断言，避免存量数据（如退潮 红3 带蓝抽卡代价）直接卡死
        /// 验证——先报警、由人改数。</summary>
        public static List<string> PayloadColorMismatches(CardData card)
        {
            var result = new List<string>();
            if (card == null) return result;
            string Zh(HashSet<ManaType> set)
                => set.Count == 0 ? "无彩" : string.Join("/", set.Select(ManaTypeNames.ZhNameOf));
            void Check(List<CostEntry> rows, HashSet<ManaType> effectColors, string where)
            {
                if (rows == null) return;
                string colorsZh = Zh(effectColors);
                foreach (var row in rows)
                {
                    if (row == null) continue;
                    foreach (var pe in row.AllPayloads())
                    {
                        if (pe == null || string.IsNullOrEmpty(pe.refId)) continue;
                        var cfg = AtomicEffectTable.GetByHashId(pe.refId);
                        if (cfg?.ManaList == null || cfg.ManaList.IsZero) continue;
                        if (PayloadColorAllowed(cfg.ManaList, effectColors)) continue;
                        string atomZh = string.Join("/", cfg.ManaList.NonzeroColors()
                            .Where(m => m != ManaType.Gray && cfg.ManaList[m] > 0f)
                            .Select(ManaTypeNames.ZhNameOf));
                        result.Add($"{where} 代价原子[{cfg.DisplayName}#{pe.refId}] 色={atomZh}，效果色={colorsZh}"
                                   + "——代价只能添加与效果同色的原子（2026-11-06 定案·基准=效果主干色）");
                    }
                }
            }
            if (card.Effects != null)
                foreach (var fx in card.Effects)
                    if (fx != null) Check(fx.Costs, EffectTrunkColors(fx), $"效果[{fx.DisplayName ?? fx.Id}]");
            return result;
        }


        /// <summary>是否携带代价（2026-10-31 衍生物两限制配套）：任意效果级代价行（含主动）
        /// 有 payload 原子即 true。衍生物模板禁带代价（DeckTokenSupport.ValidateDeck 消费）。</summary>
        public static bool HasPayloadCost(CardData card) => CollectCostEntries(card, includeActiveEffects: true).Count > 0;

        /// <summary>计价内部 float 桶 → ElementCost（组合层机械的边界口；2026-11-03 底盘改版：
        /// 属性费真实小数直通——ElementCost 本就 float 位置数组，显示 0.## 直显、支付逐色进 1）。</summary>
        private static ElementCost ToElementCost(Dictionary<ManaType, float> dict)
        {
            var c = new ElementCost();
            if (dict == null) return c;
            foreach (var kv in dict)
                if (kv.Value != 0) c[kv.Key] = kv.Value;
            return c;
        }

        /// <summary>代价原子条目收集单源（2026-11-08 代价效果级化——卡级行整删）：
        /// · **施放期桶**（includeActiveEffects=false）= **非主动**效果的效果级行——随卡施放：
        ///   抵扣卡费（Derive 色锁）、cast 付费步执行、施放地牌门槛（EvaluatePayloadGate ③）；
        /// · 全量桶（true）另含主动效果级行——身份/限制口径（HasPayloadCost）用。
        /// 主动效果行**永不入施放期桶**（2026-10-31 用户定案：主动效果不计入卡费，其代价同理——
        /// 只在该效果发动时净费抵扣/执行/过门槛，见 EffectActivationGate 与 GetCardCost 奇迹分支）。
        /// 价合计（SumPayloadPrice）/抵扣色集合（PayloadDeductColors）/按色生成面（PayloadGrantByColor）
        /// 共用本收集，防口径漂移。</summary>
        private static List<AtomicEffectEntry> CollectCostEntries(CardData card, bool includeActiveEffects)
        {
            var entries = new List<AtomicEffectEntry>();
            if (card == null) return entries;
            if (card.Effects != null)
            {
                foreach (var eff in card.Effects)
                {
                    if (eff?.Costs == null) continue;
                    if (CostDerivationService.IsActivatedEffectData(eff) && !includeActiveEffects) continue;
                    foreach (var ce in eff.Costs)
                    {
                        if (ce == null) continue;
                        entries.AddRange(ce.AllPayloads());
                    }
                }
            }
            return entries;
        }

        /// <summary>施放期代价行枚举（cast 口径：非主动效果行——卡级行已整删）——**保留行结构**，
        /// 供逐行色锁抵扣（2026-10-31 色锁定案单位=「单个代价」：每行只扣自己可产出色的卡费）。</summary>
        private static List<CostEntry> CastCostRows(CardData card)
        {
            var rows = new List<CostEntry>();
            if (card == null) return rows;
            if (card.Effects != null)
            {
                foreach (var eff in card.Effects)
                {
                    if (eff?.Costs == null) continue;
                    if (CostDerivationService.IsActivatedEffectData(eff)) continue; // 主动行=发动期桶
                    foreach (var ce in eff.Costs)
                        if (ce != null && ce.AllPayloads().Count > 0) rows.Add(ce);
                }
            }
            return rows;
        }

        /// <summary>施放期代价原子（cast 口径单源：只含卡级行+非主动效果行）。</summary>
        private static List<AtomicEffectEntry> CastCostEntries(CardData card)
        {
            var entries = new List<AtomicEffectEntry>();
            foreach (var row in CastCostRows(card)) entries.AddRange(row.AllPayloads());
            return entries;
        }

        /// <summary>单行代价价合计（契约过滤：ConvertPayloadForDisplay 违约原子不计价）。</summary>
        private static int RowPayloadPrice(CostEntry row)
        {
            int total = 0;
            foreach (var pe in row.AllPayloads())
            {
                var inst = CardEffectConverter.ConvertPayloadForDisplay(pe);
                if (inst == null) continue;
                total += CostDerivationService.PayloadUnitGrant(inst);
            }
            return total;
        }

        /// <summary>单行可产出色集合（行内原子行 ManaList 非零色并集；行缺失=无抵扣面）。</summary>
        private static HashSet<ManaType> RowDeductColors(CostEntry row)
        {
            var colors = new HashSet<ManaType>();
            foreach (var pe in row.AllPayloads())
            {
                if (pe == null || string.IsNullOrEmpty(pe.refId)) continue;
                var ml = Attribute.AtomicEffectTable.GetByHashId(pe.refId)?.ManaList;
                if (ml == null) continue;
                foreach (var c in ml.NonzeroColors())
                    colors.Add(c);
            }
            return colors;
        }

        /// <summary>施放期代价价合计（2026-10-28 P1；2026-10-31 色锁前置+指向化：只收卡级行+非主动
        /// 效果行）：逐原子 PayloadUnitGrant 求和（=生成面）。供 Derive / DeriveModeCosts /
        /// ApplyPayloadDeduction 消费。主动效果行不在此（发动期经 EffectActivationGate 净费）。
        /// 契约过滤（p&lt;0 锁己方）在 ConvertPayloadForDisplay——违约原子不计价（转换返回 null）。</summary>
        private static int SumPayloadPrice(CardData card)
        {
            int total = 0;
            foreach (var pe in CastCostEntries(card))
            {
                var inst = CardEffectConverter.ConvertPayloadForDisplay(pe);
                if (inst == null) continue; // 表行缺失/代价契约违约（p≥0）：不折价（装载口另有 Error 日志）
                total += CostDerivationService.PayloadUnitGrant(inst);
            }
            return total;
        }

        // ======================================== 代价抵扣色锁（2026-10-31 代价槽改版定案） ========================================
        // 代价=对原子表·一般效果行的单原子引用；抵扣只作用于该原子**可产出色**（行 ManaList 非零色）
        // 的卡费——不溢出他色、不穿底为负；生成面超出可抵色容量即丢弃（=单个代价至多将对应色费用清零）。

        /// <summary>施放期代价原子可产出色集合：逐原子行 ManaList 非零色取并集（与 SumPayloadPrice
        /// 同源收集）；行缺失/不计价（ManaList null/全零）= 该原子无抵扣面。</summary>
        public static HashSet<ManaType> PayloadDeductColors(CardData card)
        {
            var colors = new HashSet<ManaType>();
            foreach (var pe in CastCostEntries(card))
            {
                if (pe == null || string.IsNullOrEmpty(pe.refId)) continue;
                var ml = Attribute.AtomicEffectTable.GetByHashId(pe.refId)?.ManaList;
                if (ml == null) continue;
                foreach (var c in ml.NonzeroColors())
                    colors.Add(c);
            }
            return colors;
        }

        /// <summary>抵扣色中文名（消费口显示形态；无色=空串）。</summary>
        public static string PayloadScopeZh(CardData card)
        {
            var colors = PayloadDeductColors(card);
            return colors.Count == 0 ? "" : string.Concat(
                new[] { ManaType.Gray, ManaType.Red, ManaType.Blue, ManaType.Green }
                    .Where(colors.Contains)
                    .Select(ManaTypeNames.ZhNameOf));
        }

        /// <summary>代价可抵容量（色锁上限，读数口）：Σ(可产出色 × 抵扣前该色卡费)——
        /// 实际抵扣 = min(价合计, 本值)。UI 上限显示与验证器共用。</summary>
        public static int PayloadCapacity(ElementCost preCost, CardData card)
        {
            if (preCost == null || card == null) return 0;
            int cap = 0;
            foreach (var c in PayloadDeductColors(card))
                cap += (int)Math.Round(preCost[c]);
            return cap;
        }

        /// <summary>施放期代价生成面按色合计（2026-10-31 代价地牌门槛定案+指向化：只收卡级行+非主动
        /// 效果行——主动效果行的门槛在发动口，见 EffectActivationGate）：逐原子 PayloadUnitGrant
        /// 记入该原子可产出色（行 ManaList 非零色——与 PayloadDeductColors 同收集同并集口径，
        /// 现表全单色行）。不同类型代价在同一张卡上按色加算；与 SumPayloadPrice 同源
        ///（CastCostEntries——契约违约原子 p≥0 同口径不计）。
        /// 消费口：GameActions.EvaluatePayloadGate ③ 地牌门槛——代价按色需等量同色地牌。</summary>
        public static Dictionary<ManaType, int> PayloadGrantByColor(CardData card)
        {
            var byColor = new Dictionary<ManaType, int>();
            if (card == null) return byColor;
            foreach (var pe in CastCostEntries(card))
            {
                if (pe == null || string.IsNullOrEmpty(pe.refId)) continue;
                var inst = CardEffectConverter.ConvertPayloadForDisplay(pe);
                if (inst == null) continue; // 表行缺失/代价契约违约（p≥0）：不折价同口径不进门
                int grant = CostDerivationService.PayloadUnitGrant(inst);
                if (grant <= 0) continue;
                var ml = Attribute.AtomicEffectTable.GetByHashId(pe.refId)?.ManaList;
                if (ml == null) continue;
                foreach (var c in ml.NonzeroColors())
                {
                    byColor.TryGetValue(c, out var v);
                    byColor[c] = v + grant;
                }
            }
            return byColor;
        }

        /// <summary>发动期代价生成面按色（2026-10-31 代价指向化：「使用主动效果时同理」）：
        /// 运行时 CostInstance 形态（效果级行——转换后 Payload 原子），PayloadUnitGrant 记入
        /// 原子可产出色。消费口：EffectActivationGate 发动地牌门槛 + 施放口奇迹所选模式分支
        ///（奇迹施放=使用该主动效果）。</summary>
        public static Dictionary<ManaType, int> PayloadGrantByColor(List<CostInstance> costs)
        {
            var byColor = new Dictionary<ManaType, int>();
            if (costs == null) return byColor;
            foreach (var c in costs)
            {
                if (c == null || c.Type != CostType.Payload || c.Payloads == null) continue;
                foreach (var atom in c.Payloads)
                {
                    if (atom == null) continue;
                    int grant = CostDerivationService.PayloadUnitGrant(atom);
                    if (grant <= 0) continue;
                    var ml = Attribute.AtomicEffectTable.GetByHashId(atom.RowHashId)?.ManaList;
                    if (ml == null) continue;
                    foreach (var col in ml.NonzeroColors())
                    {
                        byColor.TryGetValue(col, out var v);
                        byColor[col] = v + grant;
                    }
                }
            }
            return byColor;
        }

        /// <summary>代价抵扣单源（Derive / DeriveModeCosts / GameActions 建造重放三口共用）：
        /// **逐行色锁扣桶**（2026-10-31 色锁定案单位=单个代价：每行只扣该行原子可产出色，
        /// 行序=声明序；行与行不共享抵扣面——红原子的代价点数不能清灰费），返回实际抵扣点数。</summary>
        public static int ApplyPayloadDeduction(Dictionary<ManaType, float> mounted, CardData card)
        {
            int applied = 0;
            foreach (var row in CastCostRows(card))
            {
                int price = RowPayloadPrice(row);
                if (price <= 0) continue;
                applied += CardCompositionCost.ReduceBucketsLocked(mounted, price, RowDeductColors(row));
            }
            return applied;
        }

        /// <summary>ElementCost 色锁抵扣（float 桶版，2026-10-31 代价指向化配套）：
        /// 与 <see cref="CardCompositionCost.ReduceBucketsLocked"/> 同序同锁——只扣 allowed 色
        ///（先灰后最高费用色，每点减 1.0、下限 0、溢出丢弃），返回实际抵扣点数。
        /// 消费口：ApplyCastDeduction（奇迹施放账单逐行补扣）。</summary>
        public static int ApplyLockedDeduction(ElementCost bill, int points, HashSet<ManaType> allowed)
        {
            if (bill == null || allowed == null || allowed.Count == 0 || points <= 0) return 0;
            int applied = 0;
            for (int i = 0; i < points; i++)
            {
                if (allowed.Contains(ManaType.Gray) && bill[ManaType.Gray] > 1e-4f)
                {
                    bill[ManaType.Gray] = Math.Max(0f, bill[ManaType.Gray] - 1f);
                    applied++;
                    continue;
                }
                ManaType best = ManaType.Gray;
                float bestV = 0f;
                for (int c = 0; c < ElementCost.Length; c++)
                {
                    var color = (ManaType)c;
                    if (color == ManaType.Gray || !allowed.Contains(color)) continue;
                    if (bill[color] > bestV + 1e-4f) { bestV = bill[color]; best = color; }
                }
                if (bestV <= 0f) break;
                bill[best] = Math.Max(0f, bill[best] - 1f);
                applied++;
            }
            return applied;
        }

        /// <summary>施放期代价对 ElementCost 账单**逐行色锁补扣**（2026-10-31 代价指向化）：
        /// 每行只扣该行可产出色（与 ApplyPayloadDeduction 同「单个代价」单位，行序=声明序）。
        /// 消费口：GameActions.GetCardCost 奇迹分支——Derive 桶对奇迹不预扣，施放期代价在
        /// 「基价+锚价」整笔账单上一次性落账（奇迹施放=使用该主动效果）。</summary>
        public static int ApplyCastDeduction(ElementCost bill, CardData card)
        {
            int applied = 0;
            foreach (var row in CastCostRows(card))
            {
                int price = RowPayloadPrice(row);
                if (price <= 0) continue;
                applied += ApplyLockedDeduction(bill, price, RowDeductColors(row));
            }
            return applied;
        }

        // ======================================== 内部 ========================================

        // —— 模式无关的三块（Derive 与 DeriveModeCosts 共用，防口径漂移；breakdown 传 null 则不记行）——

        /// <summary>身材费 S（**2026-12-26 三改**——属性按各自单价 + 攻守能力按项计价 + 建筑固定「重型装甲」）：
        /// · 生物：body = 攻能×0.75 + 守能×0.75（`AbilityUnitCost`）+ 攻×0.5 + 血×0.5 + 体×StaminaUnitCost(暂定 1 灰)；
        ///   免费额度 = 3 灰底盘 − 结构项（`SurplusOf` = 3 − 效果槽/关键词槽）→ 身材费 = max(0, body − 额度)。
        ///   最低基准 0 攻/1 血/1 体（带攻守）= 0.75+0.75+0.5+1.0 = 3.0 灰 → **底盘用光 = 0 费**；
        ///   +1 攻 或 0/2 各 +0.5 灰；+1 体力 +1 灰。
        /// · 建筑：body = 重型装甲 2.5（`BuildingArmorCost`）+ 耐久（≥1）×0.5；超额 = max(0, body − (3 − 槽数))。
        ///   1 耐久 0 槽 = 2.5+0.5 = 3 → 0 费；额外耐久 0.5/点；每槽 +1 灰。
        /// · 其他带耐久（装备等）：耐久 ×0.5。与 StatBucketsOf 同基（桶与标量两侧口径一致，规则一 D≤Ĉ 才闭合）。</summary>
        private static float ComputeStatValue(CardData card, CardCostConfig cc, List<CostBreakdownLine> breakdown)
        {
            float unit = Math.Max(1f, cc.StatUnit);
            float staminaUnit = Math.Max(0f, cc.StaminaUnitCost);
            float freeGray = (card.Supertype == Cardtype.Creature || card.Supertype == Cardtype.Enchantment)
                ? CardCompositionCost.SurplusOf(card) : 0f; // 3 灰底盘 − 结构项（效果槽+关键词槽）
            float statValue = 0f;

            if (card.Supertype == Cardtype.Creature)
            {
                int power = card.Power ?? 0;
                int life = card.Life ?? 0;
                int stamina = Math.Max(1, card.Stamina ?? 1); // 生物未填=卡面下限 1
                float ability = (card.AttackAbility ? CardCompositionCost.AbilityUnitCost : 0f)
                              + (card.GuardAbility ? CardCompositionCost.AbilityUnitCost : 0f);
                float bodyCost = ability + Math.Max(0, power) / unit + Math.Max(0, life) / unit + stamina * staminaUnit;
                float freeUsed = Math.Min(freeGray, bodyCost);
                statValue = Math.Max(0f, bodyCost - freeGray);
                if (ability > 0f)
                    breakdown?.Add(new CostBreakdownLine("S",
                        $"攻守能力 (攻{(card.AttackAbility ? "能" : "无")}+守{(card.GuardAbility ? "能" : "无")}×{CardCompositionCost.AbilityUnitCost:0.##}灰)",
                        ability, ManaType.Gray));
                breakdown?.Add(new CostBreakdownLine("S", $"身材费·攻 (攻{power})", power / unit, ManaType.Gray));
                breakdown?.Add(new CostBreakdownLine("S", $"身材费·血 (血{life})", life / unit, ManaType.Gray));
                breakdown?.Add(new CostBreakdownLine("S", $"身材费·体 (体{stamina}×{staminaUnit:0.##}灰)", stamina * staminaUnit, ManaType.Gray));
                if (freeUsed > 0)
                    breakdown?.Add(new CostBreakdownLine("S",
                        $"免费额度 −{freeUsed:0.##} 灰（3 灰底盘 − 结构项 {CardCompositionCost.ChassisItems(card)} = {freeGray} 灰；"
                        + "攻守能力×0.75 + 攻×0.5 + 血×0.5 + 体×1 合计后一次扣减）",
                        -freeUsed, ManaType.Gray));
            }
            else if (card.Supertype == Cardtype.Enchantment)
            {
                int dur = Math.Max(1, card.Durability); // 建筑最低 1 耐久
                float bodyCost = CardCompositionCost.BuildingArmorCost + dur * cc.DurabilityUnitCost;
                float freeUsed = Math.Min(freeGray, bodyCost);
                statValue = Math.Max(0f, bodyCost - freeGray);
                breakdown?.Add(new CostBreakdownLine("S",
                    $"固定关键词·重型装甲 ({CardCompositionCost.BuildingArmorCost:0.##}灰)", CardCompositionCost.BuildingArmorCost, ManaType.Gray));
                breakdown?.Add(new CostBreakdownLine("S", $"耐久费 (耐久{dur})", dur * cc.DurabilityUnitCost, ManaType.Gray));
                if (freeUsed > 0)
                    breakdown?.Add(new CostBreakdownLine("S",
                        $"免费额度 −{freeUsed:0.##} 灰（3 灰底盘 − 结构项 {CardCompositionCost.ChassisItems(card)} = {freeGray} 灰；"
                        + "重型装甲 2.5 + 1 耐久 0.5 = 3 灰底盘用光；额外耐久 0.5/点、每槽 +1 灰）",
                        -freeUsed, ManaType.Gray));
            }
            else if (card.Durability > 0)
            {
                float durValue = card.Durability * cc.DurabilityUnitCost;
                statValue += durValue;
                breakdown?.Add(new CostBreakdownLine("S", $"耐久费 (耐久{card.Durability})", durValue, ManaType.Gray));
            }
            return statValue;
        }

        /// <summary>身材费分桶（**2026-12-26 三改**）：生物（攻能/守能 0.75 各 + 攻/血/体）与建筑（重型装甲 2.5 + 耐久）
        /// 的身材总价 **同入单灰桶** = max(0, body − (3 − 结构项))；其他带耐久卡 = 耐久 ×0.5。
        /// applyFreeBase（Derive/DeriveModeCosts 传 true）才扣 3 灰底盘；衍生物内容全价（ContentPriceByColor）传 false。
        /// 消费口：Derive / ContentPriceByColor / DeriveModeCosts 三处的 ApportionMounted statAdd。</summary>
        public static Dictionary<ManaType, float> StatBucketsOf(CardData card, CardCostConfig cc, bool applyFreeBase = false)
        {
            var buckets = new Dictionary<ManaType, float>();
            if (card == null) return buckets;
            float unit = Math.Max(1f, cc.StatUnit);
            float staminaUnit = Math.Max(0f, cc.StaminaUnitCost);
            float freeGray = applyFreeBase ? CardCompositionCost.SurplusOf(card) : 0f;
            float statAdd = 0f;
            if (card.Supertype == Cardtype.Creature)
            {
                float ability = (card.AttackAbility ? CardCompositionCost.AbilityUnitCost : 0f)
                              + (card.GuardAbility ? CardCompositionCost.AbilityUnitCost : 0f);
                int stamina = Math.Max(1, card.Stamina ?? 1);
                float body = ability + Math.Max(0, card.Power ?? 0) / unit + Math.Max(0, card.Life ?? 0) / unit + stamina * staminaUnit;
                statAdd = Math.Max(0f, body - freeGray);
            }
            else if (card.Supertype == Cardtype.Enchantment)
            {
                float body = CardCompositionCost.BuildingArmorCost + Math.Max(1, card.Durability) * cc.DurabilityUnitCost;
                statAdd = Math.Max(0f, body - freeGray);
            }
            else if (card.Durability > 0)
            {
                statAdd = card.Durability * cc.DurabilityUnitCost;
            }
            if (statAdd > 0f) buckets[ManaType.Gray] = statAdd;
            return buckets;
        }

        /// <summary>关键词费 K：Grant 原子固定费按颜色分桶（无 value 缩放）。</summary>
        private static Dictionary<ManaType, float> ComputeKeywordBuckets(CardData card,
            List<CostBreakdownLine> breakdown, out float keywordTotal)
        {
            keywordTotal = 0f;
            var kwBuckets = new Dictionary<ManaType, float>();
            if (card.Keywords != null)
            {
                CardLoader.LoadKeywords(); // 惰性建目录（GetKeywordDefinition 不自动建）
                foreach (var kwId in card.Keywords)
                {
                    if (string.IsNullOrEmpty(kwId)) continue;
                    var def = CardLoader.GetKeywordDefinition(kwId);
                    if (def == null || string.IsNullOrEmpty(def.atomicEffect)
                        || !Enum.TryParse<AtomicEffectType>(def.atomicEffect, out var grantType))
                    {
                        breakdown?.Add(new CostBreakdownLine("K", $"关键词 {kwId}（未登记 Grant 原子，计 0）", 0f));
                        continue;
                    }

                    var atomCfg = AtomicEffectTable.GetByType(grantType);
                    // ManaList 分色（2026-09-14；2026-10-04 位置数组化）：关键词费=表行费用构成逐色入桶。
                    // 黑白照常进生物费用列表（2026-09-14 撤销「转主动/不计费」定案）——
                    // 参杂黑白的生物可作地牌，地牌不从黑白份额产指示物（ElementPool 过滤），
                    // 黑白获取通道不变（=卡结算：错边/Payload 补偿）。
                    float baseCost = atomCfg?.TotalUnitCost ?? 0f;
                    var kwCost = atomCfg?.ManaList;
                    if (kwCost != null)
                    {
                        foreach (var color in kwCost.NonzeroColors())
                        {
                            var amount = kwCost[color];
                            if (amount <= 0f) continue;
                            kwBuckets.TryGetValue(color, out var prev);
                            kwBuckets[color] = prev + amount;
                            keywordTotal += baseCost;
                            breakdown?.Add(new CostBreakdownLine("K", $"关键词 {kwId} (Grant 固定费)", baseCost, color));
                        }
                    }
                }
            }
            return kwBuckets;
        }

        /// <summary>箭头位数（CardData.ArrowDirections 六向 Flags 计位；连接光环箭头档按单位数计价用）。</summary>
        private static int CountArrowBits(HexDirection arrows)
        {
            int n = 0;
            if ((arrows & HexDirection.Up) != 0) n++;
            if ((arrows & HexDirection.UpperRight) != 0) n++;
            if ((arrows & HexDirection.LowerRight) != 0) n++;
            if ((arrows & HexDirection.Down) != 0) n++;
            if ((arrows & HexDirection.LowerLeft) != 0) n++;
            if ((arrows & HexDirection.UpperLeft) != 0) n++;
            return n;
        }

        /// <summary>箭头计价数（2026-12-03 用户定案）：**1..4 支**——一个单位相邻生物最多 4 个，
        /// 第 5 支在合成器里自动顶掉最早选的一支；0 支=无效光环，按 1 支兜底防误乘「全部」档。</summary>
        private static int ArrowPriceCount(HexDirection arrows)
            => System.Math.Max(1, System.Math.Min(4, CountArrowBits(arrows)));

        /// <summary>
        /// 光环条目费 A（三轨制定案 2026-09-09）：卡面 linkAuras 声明按**恒持续**计价——
        /// 2026-10-12 定案：光环默认存在就是持续，不在这里收持续费（单回合折算 ×0.6 退役）。
        /// 2026-12-03：范围光环开放生物载体；2026-12-13：连接光环同样开放生物载体（用户定案
        /// 「光环可放生物和建筑上」）——生物的全部光环条目（箭头档 scope<=0 / 范围档 scope>0）
        /// 与建筑同链计价，旧「scope<=0 的箭头档连接条目只属于建筑（生物跳过）」口径作废。
        /// stat 条目按 stat 走专用行（攻击力增/减＝红1、生命值增/减＝绿1，Both＝属性增/减 白2/黑2）
        /// ×max(1,|value|)；keyword 行经关键词目录反查 Grant 原子固定费。
        /// 箭头费（条目级作用面）累乘在条目（明细显示为 目标系数【×N】）：选择己方/对方=4 目标档（×3）、
        /// 全体=2 目标档（×1.5）、关键词条目恒含角色=5 目标档（×3）；箭头档=卡面箭头位数
        /// （1/1.5/2/3 数量档，上限 4 支）。
        /// 返回桶并入关键词桶（Derive 2b / DeriveModeCosts），参与组合层取整。
        /// </summary>
        private static Dictionary<ManaType, float> ComputeLinkAuraBuckets(CardData card,
            List<CostBreakdownLine> breakdown, out float auraTotal)
        {
            auraTotal = 0f;
            var buckets = new Dictionary<ManaType, float>();
            if (card?.LinkAuras == null || card.LinkAuras.Count == 0) return buckets;

            CardLoader.LoadKeywords(); // 惰性建目录（keyword 行反查 Grant 原子）

            foreach (var aura in card.LinkAuras)
            {
                if (aura == null) continue;

                AtomicEffectType rep;
                int magnitude = 1;
                string label;
                if (!string.IsNullOrEmpty(aura.stat))
                {
                    // 属性光环=位3「可以作为连接光环」表行的光环化（2026-10-07 深夜定案；2026-10-12
                    // 裁决按 stat 细分光源行——此前无脑走属性增加/减少是错行）：Power 走攻击力专用行
                    //（+→攻击力增加 39a3106c 红1 / −→攻击力减少 d00b4a7d 红1）、Life 走生命值专用行
                    //（7a97f666/d3d792bb 绿1）；Both（±1/±1 双轨）2026-11-02 属性±行删除后不再有
                    // 独立源行——按攻行+血行两锚并列计价（合成器同批已不产 Both 档，此处为存量防御口径）。
                    // 走下方通用光环化计价（行 ManaList × mult × magnitude；Both 不加倍——两轴各行天然 ±1）。
                    bool isLife = aura.stat.Equals("Life", System.StringComparison.OrdinalIgnoreCase);
                    bool isBoth = aura.stat.Equals("Both", System.StringComparison.OrdinalIgnoreCase);
                    rep = isLife || isBoth ? (aura.value >= 0 ? AtomicEffectType.AddLifeUp : AtomicEffectType.AddLifeDown)
                                           : (aura.value >= 0 ? AtomicEffectType.AddPowerUp : AtomicEffectType.AddPowerDown);
                    magnitude = System.Math.Max(1, System.Math.Abs(aura.value));
                    label = $"{(isBoth ? "属性" : isLife ? "生命" : "攻击")}{(aura.value >= 0 ? "+" : "")}{aura.value}";
                }
                else if (!string.IsNullOrEmpty(aura.keyword))
                {
                    // 光环化关键词（2026-09-13 定案；2026-10-07 深夜统一：与通用关键词同口径——
                    // 行 ManaList × mult × magnitude × 单回合折算。坚韧 2026-10-08 指示物化退出光环族
                    //（表行位 1 硬拒），无限次数档乘数 countFactor 随之整条退役）。
                    var def = CardLoader.GetKeywordDefinition(aura.keyword);
                    if (def == null || string.IsNullOrEmpty(def.atomicEffect)
                        || !System.Enum.TryParse<AtomicEffectType>(def.atomicEffect, out rep))
                    {
                        breakdown?.Add(new CostBreakdownLine("A", $"连接光环 {aura.keyword}（未登记 Grant 原子，计 0）", 0f));
                        continue;
                    }
                    // 明细 label 用表中文短名（def.nameZh——2026-10-09 与合成器文案同口径；空回落 id）
                    label = string.IsNullOrEmpty(def.nameZh) ? aura.keyword : def.nameZh;
                    // 关键词条目值化（2026-10-07 深夜）：magnitude=|value|（Boolean 关键词 value=0 恒 1）
                    magnitude = System.Math.Max(1, System.Math.Abs(aura.value));
                }
                else if (!string.IsNullOrEmpty(aura.effectRef))
                {
                    // 效果光环条目（2026-11-05 定案）：费用=引用效果锚价（钉死行直读 cost 列、
                    // 其余实时推导——与效果库存库 DeriveAnchorCost 同口径）×作用面系数
                    //（箭头档=位数、作用面档=目标数量档 1/1.5/2/3，上限 4 支）；次数乘数恒 1
                    //（拍板：平衡杠杆=载体可被拆除，触发不另收元素费）。悬空/推导失败计 0 价注明
                    //（资格与悬空的拦截在装载闸与编辑器校验口，此处不重复）。
                    var dto = EffectsLibrary.Get(aura.effectRef);
                    if (dto == null)
                    {
                        breakdown?.Add(new CostBreakdownLine("A", $"效果光环 {aura.effectRef}（悬空引用，计 0）", 0f));
                        continue;
                    }
                    ElementCost anchor;
                    try
                    {
                        if (dto.costPin != 0 && dto.cost != null)
                            anchor = new ElementCost(dto.cost.ToArray());
                        else
                        {
                            var fxData = EffectSlim.ToCardEffect(dto);
                            var fxDef = CardEffectConverter.ConvertOne(fxData, dto.id ?? "");
                            anchor = (fxDef != null ? CostDerivationService.DeriveElementCosts(fxDef, 0) : null)
                                     ?? new ElementCost();
                        }
                    }
                    catch
                    {
                        anchor = new ElementCost(); // 推导失败不阻断计价（费用预览显示 0——同库存库容错）
                    }
                    int fxLadder = aura.scope > 0 ? 5 : ArrowPriceCount(card.ArrowDirections);
                    float fxSurface = CostDerivationService.TargetQuantityFactor(fxLadder);
                    float fxFirst = 0f, fxFirstRaw = 0f;
                    ManaType fxFirstColor = ManaType.Gray;
                    foreach (var color in anchor.NonzeroColors())
                    {
                        float amount = anchor[color] * fxSurface;
                        if (amount <= 0f) continue;
                        buckets.TryGetValue(color, out var prev);
                        buckets[color] = prev + amount;
                        auraTotal += amount;
                        if (fxFirst == 0f) { fxFirst = amount; fxFirstRaw = anchor[color]; fxFirstColor = color; }
                    }
                    string fxBaseZh = $"{fxFirstRaw:0.##}{ColorZh(fxFirstColor)}";
                    string fxArrowZh = fxSurface > 1f ? $"目标系数【×{fxSurface:0.###}】" : "";
                    breakdown?.Add(new CostBreakdownLine("A",
                        $"效果·{dto.name ?? aura.effectRef} 费用基准【{fxBaseZh}】{fxArrowZh}",
                        fxFirst, fxFirstColor));
                    continue;
                }
                else continue;

                var atomCfg = AtomicEffectTable.GetByType(rep);
                if (atomCfg == null || atomCfg.TotalUnitCost <= 0f) continue;

                // 2026-10-12 定案：光环默认存在就是持续——不在这里收持续费（单回合折算 ×0.6 退役）。
                float mult = atomCfg.CostMultiplier > 0f ? atomCfg.CostMultiplier : 1f;
                // 无限次数档乘数 countFactor 已删（2026-10-08 坚韧指示物化）：唯一适用对象是坚韧光环，
                // 坚韧退出关键词/光环族后无值语义条目——光环关键词恒按单次档（一回合一次）计（守护已先行退出光环族）。
                const float countFactor = 1f;
                // 条目级箭头费（2026-10-08 actuating-range 定案，取代旧卡级箭头块；2026-12-03 改
                // 目标数量档）：选择己方/对方=4 目标档（×3）、全体（双方）=2 目标档（×1.5）；关键词条目
                // 恒含角色（2026-10-09 裁定：不可作光环的行已拉黑、通道无条件开放）=5 目标档（×3）；
                // 箭头档（scope=0）=卡面箭头位数（1/1.5/2/3、上限 4 支；预览卡预选箭头同样计费）。
                bool roleUnits = string.IsNullOrEmpty(aura.stat);
                int ladder = aura.scope > 0
                    ? (roleUnits ? 5 : (aura.scope == 2 ? 2 : 4))
                    : ArrowPriceCount(card.ArrowDirections);
                float surface = CostDerivationService.TargetQuantityFactor(ladder);
                // ManaList 分色（2026-09-14；2026-10-04 位置数组化）：光环费逐色入桶（首色承担明细则行）
                float firstAmount = 0f;
                float firstRaw = 0f; // 首色行锚原价（费用基准【x】用——不含箭头累乘）
                ManaType firstColor = ManaType.Gray;
                // Both 双轨另一轴（攻/血对侧行）锚价并列入桶——不进明细则（首轴行承担）。
                // isBoth/isLife 声明在上文 stat 分支内，此处重取（stat 光环恒非空才会是 Both）
                bool bothAxis = "Both".Equals(aura.stat, System.StringComparison.OrdinalIgnoreCase);
                if (bothAxis)
                {
                    bool lifeAxis = "Life".Equals(aura.stat, System.StringComparison.OrdinalIgnoreCase);
                    var otherRep = lifeAxis
                        ? (aura.value >= 0 ? AtomicEffectType.AddPowerUp : AtomicEffectType.AddPowerDown)
                        : (aura.value >= 0 ? AtomicEffectType.AddLifeUp : AtomicEffectType.AddLifeDown);
                    var otherCost = AtomicEffectTable.GetByType(otherRep)?.ManaList;
                    if (otherCost != null)
                        foreach (var color in otherCost.NonzeroColors())
                        {
                            float oamount = otherCost[color] * mult * magnitude * countFactor * surface;
                            if (oamount <= 0f) continue;
                            buckets.TryGetValue(color, out var oprev);
                            buckets[color] = oprev + oamount;
                            auraTotal += oamount;
                        }
                }
                var atomCost = atomCfg.ManaList;
                if (atomCost != null)
                {
                    foreach (var color in atomCost.NonzeroColors())
                    {
                        float amount = atomCost[color] * mult * magnitude * countFactor * surface;
                        if (amount <= 0f) continue;
                        buckets.TryGetValue(color, out var prev);
                        buckets[color] = prev + amount;
                        auraTotal += amount;
                        if (firstAmount == 0f) { firstAmount = amount; firstRaw = atomCost[color]; firstColor = color; }
                    }
                }
                // 明细句式（2026-10-12）：「条目 费用基准【锚价×量级】目标系数【×N】」——
                // 不再冠「连接光环」前缀、不列持续档（光环恒持续）；箭头/作用面累乘只报系数值
                //（用途=随目标数放大——箭头档=箭头位数（1/1.5/2/3，上限 4）、己/对方=4、全体=2、含角色=5 均按数量档 1/1.5/2/3），
                // 系数=1 不列（同 AtomCostFormula 口径）
                string baseZh = $"{firstRaw:0.##}{ColorZh(firstColor)}";
                if (mult > 1f) baseZh += $"×{mult:0.##}";
                if (magnitude > 1) baseZh += $"×{magnitude}";
                string arrowZh = surface > 1f ? $"目标系数【×{surface:0.###}】" : "";
                breakdown?.Add(new CostBreakdownLine("A",
                    $"{label} 费用基准【{baseZh}】{arrowZh}",
                    firstAmount, firstColor));
            }

            return buckets;
        }

        /// <summary>色中文名（明细行费用基准【x】显示用；与 CostDerivation.AnchorZh 同字面）。</summary>
        private static string ColorZh(ManaType m) => m switch
        {
            ManaType.Red => "红",
            ManaType.Blue => "蓝",
            ManaType.Green => "绿",
            ManaType.Gray => "灰",
            _ => m.ToString(),
        };

        // ComputeMountFactor / FindSuggestedTier / BuildCostAtTier 已删（2026-10-22 恒推导定案：
        // 档位 Ĉ=round(S+E+K) 所在档直取，无搜索）；f=d(Ĉ) 延迟折已随 2026-10-31 阶梯减价删除整链退役。
        // OffsetProvided 已删（2026-09-11 规则一简化：代价当量抵扣下线，D≤C 直判；
        // 当量表转由 CostCompensationService 消费——付代价=得黑/白元素）。

        /// <summary>底盘落位（取整后，2026-11-03 底盘分配改版）：超槽 → 加价入灰（生物=首槽外每槽 1 灰，
        /// 非生物=结构项>3 差额——StructuralSurcharge 单源）；生物**无抵扣步**（免费属性额度（3 灰 − 效果槽）已在
        /// StatBucketsOf 桶内合并免除，旧「先红后绿扣桶」退役）；其余卡型 → 抵价（PriceOffsetOf：
        /// 奇迹扣除提速份额、建筑 0=速1+耐久、地牌全额；ReduceBuckets 先灰后最高色）。
        /// 与 Derive/DeriveModeCosts 两处共用，防口径漂移。桶值 float（属性费真实小数）。</summary>
        private static void ApplyChassis(CardData card, Dictionary<ManaType, float> mounted)
        {
            int surcharge = CardCompositionCost.StructuralSurcharge(card);
            if (surcharge > 0)
            {
                mounted.TryGetValue(ManaType.Gray, out var g);
                mounted[ManaType.Gray] = g + surcharge; // 加价入灰（取整后）
            }
            if (card != null && card.Supertype == Cardtype.Creature) return; // 免费属性底已在桶内免除——无抵扣步
            int offset = CardCompositionCost.PriceOffsetOf(card);
            if (offset > 0) CardCompositionCost.ReduceBuckets(mounted, offset);
        }

        /// <summary>卡费逐色向上取整（in-place；2026-11-09 卡组合阶段定案）：各色 ceil(值−1e-4)、
        /// ≤1e-5 色剔除，返回进位尾差合计（0.5→1 记 1——规则一比较剔除用，不计超模）。
        /// Derive（5b）与 DeriveModeCosts 两处共用防口径漂移；进位先于代价抵扣
        ///（抵扣是整数点，作用于玩家真正要付的整数卡费）。与支付终点
        /// ElementPaymentValidator.CeilBill/NormalizeBill 同 ε 同规则（幂等）。</summary>
        private static int CeilBucketsInPlace(Dictionary<ManaType, float> mounted)
        {
            int drift = 0;
            foreach (var color in mounted.Keys.ToList())
            {
                float raw = mounted[color];
                float ceil = (float)Math.Ceiling(raw - 1e-4f);
                if (ceil <= 1e-5f) { mounted.Remove(color); continue; }
                drift += (int)Math.Round(ceil - raw, MidpointRounding.AwayFromZero);
                mounted[color] = ceil;
            }
            return drift;
        }

        /// <summary>
        /// 组合层计价（2026-11-03 底盘分配改版口径）：**E/K 桶**（效果锚+关键词）合计一次
        /// AwayFromZero 取整、最大余数法把整数实付分摊回颜色（余数大者优先，并列取桶值大者，
        /// 再并列按枚举序）；**身材桶（statAdd）不再参与取整**——属性费真实小数直通
        ///（0.5/点，与效果锚价同款真实小数路线；显示 0.## 直显）。卡层出口由
        /// CeilBucketsInPlace 逐色向上取整（2026-11-09 定案），支付终点 NormalizeBill 同规则（幂等）。
        /// statAdd：身材费单灰桶（攻/血/耐久同锚，StatBucketsOf 单源；结构费/抵价由
        /// ApplyChassis 在取整后另行落位）。返回 float 桶（≤1e-5 剔除）。
        /// </summary>
        private static Dictionary<ManaType, float> ApportionMounted(Dictionary<ManaType, float> effBuckets,
            Dictionary<ManaType, float> kwBuckets, Dictionary<ManaType, float> statAdd)
        {
            var ek = new Dictionary<ManaType, float>();
            foreach (var kv in effBuckets)
            {
                ek.TryGetValue(kv.Key, out var prev);
                ek[kv.Key] = prev + kv.Value;
            }
            foreach (var kv in kwBuckets)
            {
                ek.TryGetValue(kv.Key, out var prev);
                ek[kv.Key] = prev + kv.Value;
            }

            // E/K 整数分摊（旧整卡取整算法收窄到 E/K 部分）
            float ekTotal = 0f;
            foreach (var kv in ek) ekTotal += kv.Value;
            int payInt = (int)Math.Round(ekTotal, MidpointRounding.AwayFromZero);

            var ekInt = new Dictionary<ManaType, int>();
            int floorSum = 0;
            var fracs = new List<(ManaType color, float frac, float bucket)>();
            foreach (var kv in ek)
            {
                int fl = (int)Math.Floor(kv.Value);
                ekInt[kv.Key] = fl;
                floorSum += fl;
                fracs.Add((kv.Key, kv.Value - fl, kv.Value));
            }
            int remainder = payInt - floorSum;
            foreach (var t in fracs.OrderByDescending(x => x.frac).ThenByDescending(x => x.bucket).ThenBy(x => (int)x.color))
            {
                if (remainder <= 0 || t.frac <= 0f) break;
                ekInt[t.color] += 1;
                remainder--;
            }
            if (remainder > 0 && ek.Count > 0) // 兜底（浮点尾差理论不可达）：加给最大桶
            {
                var maxKey = ek.OrderByDescending(x => x.Value).First().Key;
                ekInt[maxKey] += remainder;
            }

            // 合成：E/K 整数 + 身材真实小数
            var result = new Dictionary<ManaType, float>();
            foreach (var kv in ekInt)
                if (kv.Value > 0) result[kv.Key] = kv.Value;
            if (statAdd != null)
                foreach (var kv in statAdd)
                {
                    result.TryGetValue(kv.Key, out var prev);
                    result[kv.Key] = prev + kv.Value;
                }
            foreach (var k in result.Where(x => x.Value <= 1e-5f).Select(x => x.Key).ToList()) result.Remove(k);
            return result;
        }
    }
}
