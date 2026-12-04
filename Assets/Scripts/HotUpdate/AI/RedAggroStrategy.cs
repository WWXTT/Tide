using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
    /// <summary>
    /// 红快攻（2026-11-30 改版；2026-12-01 张数均衡）：**活体炸弹已出组**，卡组 30 张 = 五卡各 6：
    /// 火灵·攻 ×6 / 火灵·守 ×6 / 火苗(1/3) ×6 / 火苗(3/1) ×6 / 血偿 ×6（原血偿5/炸弹5 → 血偿8/炸弹2 → 炸弹全除组、余额并入血偿 ×10 → 五卡各 6；
    /// 余烬与火苗功能相同，按牌库查重定案并入火苗；**2026-11-30 深夜火苗拆两型**：同名两张
    /// （1/3=加攻载体·高生命吃 BuffScore×10 权重 / 3/1=5攻大哥胚子），均纯攻击 0 费，
    /// 旧 2/2 行（C_138CE290）保留供策略场景/ChainCastCheck 夹具。工蜂/工蜂母巢已删除
    /// （3/1 与工蜂功能封印撞查重，用户拍板删孤儿蜂巢线）。炸弹的参照族判定/出牌口径已随出组整删
    /// （2026-11-30；旧版冻结副本见 TideSim/RedAggroLegacyStrategy.cs，仅供 A/B）。
    ///
    /// 卡组两条线：0 费火种铺场（火苗 1/3×6 + 3/1×6，纯攻击无守卫，同名同封印段不撞）+
    /// 1 费火灵（登场 +2 攻，攻/守两版各 6）+ 血偿 ×6（5 伤敌，挂并列代价「**消灭一个己方生物**」，现表净红 2/张）。
    /// 策略零名字逻辑：两型火苗按场上活体数值自然分流（成本/攻资格/效果原子判定），同名不影响执行。
    ///
    /// **代价的引擎口径（2026-11-13 定案，TideSim --chain-cast 取证）**：
    /// ① 发动前闸：声明期确认每张卡都有有效代价才允许发动——两张血偿各自都看到那只唯一生物，
    ///    所以两张都能上栈连锁。
    /// ② 结算期先付代价、代价失败=该张效果无效（CostCompensationService.PayPayloadsAsync 返回 false
    ///    → EffectExecutionEngine 空转）——所以第二张结算时若已无生物可牺牲，那张牌白打（0 伤）。
    /// 由此的斩杀线：**每张血偿各吃一只己方生物、5 伤**——1 只生物时第二张白打；双血偿同回合
    /// 净红 2×2=4 也超 3 地（3 红）付不起，主阶段单回合最多一张血偿。
    /// 火灵奖励门由「手牌为0」换「操控地≤3」（LandsLe3，2026-11-16 曾削到 ≤2，同日改回 ≤3）——早期地少=快攻奖励窗，越早下越赚。
    /// 放地口径（2026-11-03 用户定案）：**铺到 3 块就停**——3 块地=每回合 3 红，血偿打得动；
    /// 第 4 块地只多 1 红、没有新牌可打；门=≤3 时第 4 块地落地才关门（停手线 3 恰好不关）。
    /// 3 块之前按「打不出的牌当地」自然铺，不主动烧能打的牌。
    /// **例外——战后收尾**（2026-11-30 新增，见下）按资源补 0–2 块地，可越过停手线。
    ///
    /// **战后收尾（2026-11-30 定案，血偿 5 点收尾）**：生物攻击完成 → 有代价生物 + 对手有效生命
    /// ≤5（有效生命=生命+护甲；5 点正好斩杀）+ 手里有血偿 → 反问资源：剩余费用够 2 红直接打
    ///（0 块新地）；差 1/2 红则放 1/2 块**能产红的**新地补费再打。产红废牌按价值取：多余的血偿
    /// 首选（打不出的死牌），其次火灵等生物（**2026-12-04 修正口径**：火灵卡面 1 红→锁色候选含红，
    /// 不是旧的「1 灰锁灰、灰不垫红」；火苗 0 费禁地）。主阶段（出牌/留手/目标/攻击）完全走旧逻辑；新增的只有
    /// 战斗后的这 5 点，不是回合开始铺地，也不是旧的双法术 combo。若生物在战斗中被换掉
    /// （代价生物没了）收尾自然不成立。
    ///
    /// **先手 T1 不进攻（2026-12-04 用户定案）**：先手首回合（全局回合 1）对手持后手补偿
    /// **10 层临时护甲**（GameCore.SecondPlayerTempArmorBonus）——红 T1 全部可用伤害
    /// （0 费火苗两型 + 火灵·攻的 +2，≤9）打不穿；且这 10 层在**我方回合末**即整清
    /// （CounterTickPolicy.OpponentTurnEndRemove），T1 的每一击都只是替对手消耗即将自然消失的
    /// 护甲，生命推进恒 0、还白横置攻击手。故 T1 只铺场（火苗/火灵），不宣言任何攻击
    /// （WantCombat=false：单位攻击/角色攻击/攻击前一拍整段跳过）；
    /// 回合 2 护甲已清，照常开打。后手局（我方首回合=全局回合 2）不触发。
    ///
    /// 打法口径（用户 2026-11-02 四条，2026-11-13 随代价改版收缩）：
    /// ① 对手**有可阻拦生物**时，加攻/激励优先给**高生命**的己方单位（1 点伤害就能点掉 1 命攻兵）；
    /// ② **斩杀线 = 单张血偿 5 伤/回合 + 战后收尾的 5 点**——每张血偿各吃一只己方生物；
    /// ③ **只带守卫的火灵**留着保护大哥——场上还没有大哥（攻击 ≥4：2026-11-30 火苗拆型后
    ///    = 3/1 火苗 +2 → 5 攻；1/3 火苗 +2 只到 3 攻不算大哥）之前不打；
    /// ④ **哪个火种被养到 4 攻，谁就是大哥**：加攻把攻击**分散**到不同单位
    ///    （总伤害不变、更稳；连击已除组，不再有「集中爆发」口径）。
    ///    有阻拦时 BuffScore 高生命×10 优先给 1/3 火苗（变 3/3 站桩），无阻拦分散养。
    /// 攻击口径沿用 2026-11-01：致死斩杀 &gt; 正收益解场 &gt; 打脸（赚的换子照换）。
    /// 代价目标=己方生物（2026-11-13 起）；候选 &gt;1 时对手选消灭哪个（DispatchOrder 按对手视角最大化损失）。
    /// </summary>
    public sealed class RedAggroStrategy : AiStrategy
    {
        public override string Key => "red";
        public override string DisplayName => "红快攻";

        /// <summary>地牌停手线（2026-11-03 用户定案）：火灵的免费抽牌门是「操控地≤3」（2026-11-16 曾削到 ≤2，同日改回）——
        /// 3 块地=每回合 3 红，血偿（净红 2）打得动；3 红是这个卡组的运转下限，停手线 3 时奖励门恰好仍开
        /// （第 4 块地才关门）。3 块之前仍只在「打不出的牌」里铺地（不主动烧能打的牌）。
        /// 例外：战后收尾（2026-11-30）按资源反问可越过停手线补 0–2 块**产红**新地（见 WantsLandTopUp）。</summary>
        private const int LandStop = 3;

        /// <summary>是否允许把这张打不出的牌当地：
        /// · 收尾态（2026-11-30）只放行**计划内**的下一块产红废牌（SimpleAI 战后收尾循环调用）；
        /// · 旧口径：地数未到 3 才放行；且**异色费牌不当土地**
        ///（红套无蓝绿源——异色费卡打不出就留手，别烧成异色地自断 3 红）。</summary>
        public override bool ShouldLand(GameCore core, Player me, Card card)
        {
            if (_postCombatFinisher && _finisherPlan != null)
            {
                int played = LandCount(core, me) - _finisherStartLands;
                return played >= 0 && played < _finisherPlan.Lands.Count
                       && ReferenceEquals(card, _finisherPlan.Lands[played]);
            }
            if (LandCount(core, me) >= LandStop) return false;
            var cost = GameActions.GetCardCost(card, 0);
            if (cost != null)
            {
                foreach (var color in cost.NonzeroColors())
                    if (color != ManaType.Gray && color != ManaType.Any && color != ManaType.Red)
                        return false;
            }
            return true;
        }

        private static int LandCount(GameCore core, Player me)
            => core.ElementPool.GetPooledCards(me)?.Count ?? 0;

        // ======================================== 战后收尾（2026-11-30 血偿 5 点收尾） ========================================

        /// <summary>收尾计划：Blood=要打出的血偿；Lands=补费用的产红新地（0..2 张，按放地顺序）。
        /// 地牌锁红理由：红账单只能用红/任意付，且红套里锁色候选含红的废牌是多余的血偿（首选）
        /// 与火灵（1 红；火苗 0 费禁地）——「多余的血偿当地」即资源反问的首选答案。</summary>
        private sealed class BloodFinisherPlan
        {
            public Card Blood;
            public List<Card> Lands = new List<Card>();   // 0..2 张，按放地顺序
        }

        /// <summary>收尾态标志（SimpleAI 战斗后收尾循环期间为 true；回合串行 + finally 复位，
        /// 红镜像共用单例亦安全）。主阶段恒 false=旧行为零变化。</summary>
        private bool _postCombatFinisher;

        /// <summary>本回合收尾计划（Begin 时固化；End 清空）。</summary>
        private BloodFinisherPlan _finisherPlan;

        /// <summary>收尾起始地数（放地进度=LandCount−本值，按序取 Lands[played]）。</summary>
        private int _finisherStartLands;

        /// <summary>战斗后是否进入收尾循环（2026-11-30）：能建出收尾计划即进。</summary>
        public override bool WantsPostCombatFinisher(GameCore core, Player me)
            => TryBuildBloodFinisher(core, me, out _);

        /// <summary>进入收尾循环：固化收尾计划与起始地数。</summary>
        public override bool BeginPostCombatFinisher(GameCore core, Player me)
        {
            _finisherPlan = TryBuildBloodFinisher(core, me, out var p) ? p : null;
            _postCombatFinisher = _finisherPlan != null;
            _finisherStartLands = LandCount(core, me);
            return _postCombatFinisher;
        }

        /// <summary>退出收尾循环：状态复位（SimpleAI 在 finally 调用）。</summary>
        public override void EndPostCombatFinisher(GameCore core, Player me)
        {
            _postCombatFinisher = false;
            _finisherPlan = null;
        }

        /// <summary>收尾循环内的补地闸（2026-11-30）：计划还有地没放完才要补（非收尾态恒 false=旧行为）。
        /// 循环里 PlayLands 由本口触发，ShouldLand/WantLand 同步收窄到计划内下一块。</summary>
        public override bool WantsLandTopUp(GameCore core, Player me)
        {
            if (!_postCombatFinisher || _finisherPlan == null) return false;
            int played = LandCount(core, me) - _finisherStartLands;
            return played >= 0 && played < _finisherPlan.Lands.Count;
        }

        /// <summary>收尾循环内的主动铺地闸：只放行计划内的下一块（其余 false=默认行为）。</summary>
        public override bool WantLand(GameCore core, Player me, Card card)
        {
            if (!_postCombatFinisher || _finisherPlan == null) return false;
            int played = LandCount(core, me) - _finisherStartLands;
            return played >= 0 && played < _finisherPlan.Lands.Count
                   && ReferenceEquals(card, _finisherPlan.Lands[played]);
        }

        /// <summary>收尾判定（2026-11-30 定案，5 点收尾）：对手有效生命 ≤5（5 伤正好斩杀；
        /// 有效生命=生命+护甲，圣盾/减半盾未计——红对局通常没有，遇到再扩展）+ 有代价生物 +
        /// 手里一张血偿且 5 伤 ≥ 有效生命；然后反问资源：
        /// k=0 剩余费用直接付得起（0 块新地）；k=1..2 差 1/2 红 → 放 k 块产红新地后付得起。
        /// 约束：地数+k ≤ 地牌槽上限；k 张互不相同的可作地牌废牌（不含这张血偿、能产红）；
        /// 放完后 CanPayCostWithAutoTap(血偿账单−k 红) 为真；代价生物仍在。</summary>
        private bool TryBuildBloodFinisher(GameCore core, Player me, out BloodFinisherPlan plan)
        {
            plan = null;
            var opp = me?.Opponent;
            if (opp == null) return false;

            int effLife = opp.Life + opp.GetEffectiveCounterCount(KeywordRules.ArmorCounter)
                          + opp.GetEffectiveCounterCount(KeywordRules.TempArmorCounter); // 2026-12-03：临时护甲同吸收，计入有效生命（后手补偿 10 层期会抬高斩杀线）
            if (effLife <= 0 || effLife > 5) return false;          // 5 点收尾（≤5=正好斩杀）
            if (OwnLivingUnits(core, me).Count == 0) return false;  // 血偿代价=消灭一个己方生物

            var blood = HandCards(core, me).FirstOrDefault(IsDirectDamageSpell);
            if (blood == null) return false;
            if (DirectDamageValue(blood) < effLife) return false;   // 这张的 5 伤 ≥ 对手有效生命

            var cost = GameActions.GetCardCost(blood, 0);
            if (cost == null) return false;

            // k = 0：现有剩余费用（钱包+未横置地）直接付得起
            if (GameActions.CanAffordCast(core, me, blood, 0))
            {
                plan = new BloodFinisherPlan { Blood = blood };
                return true;
            }

            // k = 1..2：补产红新地（越过停手线，但只在本回合真能收尾时执行）
            for (int k = 1; k <= 2; k++)
            {
                if (LandCount(core, me) + k > core.ElementPool.GetLandCap(me)) continue;
                if (!core.ElementPool.CanAddLand(me)) continue;

                var lands = ChooseFinisherLands(core, me, blood, k);
                if (lands.Count < k) continue;
                if (CanPayWithExtraLands(core, me, cost, lands))
                {
                    plan = new BloodFinisherPlan { Blood = blood, Lands = lands };
                    return true;
                }
            }
            return false;
        }

        /// <summary>废牌选择（红套单色）：手里除这张血偿外的「可作地牌 + 锁色候选含红」的牌，
        /// 按废牌优先级（多余血偿最优先）取前 k 张。红套里够格的是多余的血偿（首选）与火灵
        /// （1 红→锁色候选含红；火苗 0 费禁地）。2026-12-04 修正：旧口径「火灵 1 灰锁灰、灰不垫红」
        /// 与当前卡面费不符（火灵 = 1 红）。混色套需更精确支付规划，本阶段不做。</summary>
        private static List<Card> ChooseFinisherLands(GameCore core, Player me, Card blood, int k)
            => HandCards(core, me)
                .Where(c => !ReferenceEquals(c, blood))
                .Where(c => ElementPoolSystem.CanPlaceAsLand(core, c, me))
                .Where(c => ElementPoolSystem.GetLandColorChoices(c).Contains(ManaType.Red))
                .OrderBy(FinisherFodderPriority)
                .Take(k)
                .ToList();

        /// <summary>收尾废牌优先级：多余血偿（法术直伤）最优先，其次只守卫的产红废牌（火灵·守：
        /// 丢身体不丢攻击线），再次其它产红生物（火灵·攻），最后其它非 0 费可作地牌。</summary>
        private static int FinisherFodderPriority(Card c)
            => IsDirectDamageSpell(c) ? 0        // 多余血偿：打不出的这张换 1 红，值
             : IsGuardOnly(c) ? 1                // 只守卫的产红废牌（火灵·守 = 1 红）
             : IsCreatureCard(c) ? 2             // 产红生物废牌（火灵·攻 = 1 红）
             : 3;                                // 其它非 0 费可作地牌

        /// <summary>补地可付性（预演）：账单每抵一块产红新地减 1 红，再看现有资源付不付得起。
        /// 例：血偿红 2，现有 1 红，k=1 → 账单改红 1，可付；现有 0 红，k=2 → 账单改红 0，可付。</summary>
        private static bool CanPayWithExtraLands(GameCore core, Player me, ElementCost cost, List<Card> lands)
        {
            var adjusted = cost.Clone();
            foreach (var land in lands)
            {
                var colors = ElementPoolSystem.GetLandColorChoices(land);
                if (!colors.Contains(ManaType.Red)) return false; // 计划内的地必须真能产红
                adjusted[ManaType.Red] = Math.Max(0f, adjusted[ManaType.Red] - 1f);
            }
            return core.ElementPool.CanPayCostWithAutoTap(adjusted, me);
        }

        public override float CardPlayScore(GameCore core, Player me, Card card,
            Func<Card, bool> containsHarmfulAtom, Func<Card, float> totalCost)
        {
            float score = 0f;
            bool isCreature = card is IHasSupertype ht && ht.Supertype == Cardtype.Creature;
            float cost = totalCost(card);
            var data = DataOf(card);

            // ① 0 费火苗（1/3 与 3/1 两型，2026-11-30 拆型；旧 2/2 仅存场景夹具）最优先：不花资源先铺场
            //    2026-11-04：火种仅攻击（无守卫资格），费用 0；2026-11-14 基础属性归灰（攻/血同灰）。
            //    同名两型按 cost 闸统一进本行——类型差异留给 BuffScore/大哥按活体数值分流，不按名字。
            if (isCreature && cost <= 0.5f) score += 1200f;
            else if (isCreature && data != null && !data.AttackAbility) score += 150f; // 火灵·守：等大哥（ShouldHold 闸；2026-11-06 opt-in：无攻资格）
            else if (isCreature) score += 400f;                                  // 火灵·攻

            // ② 血偿（5 伤直伤）：抽到、付得起就打；对手进斩杀线时提最高。
            //    代价会吃掉一只己方生物（对手挑最高单位价值），斩杀线优先、平时当解牌。
            //    收尾态（2026-11-30）：计划内这张=最后 5 点，提最高（2500）——收尾循环里
            //    其余牌全被 ShouldHold 扣住，评分只决定它自己先于谁，不引入新行为。
            if (IsDirectDamageSpell(card))
                score += (_postCombatFinisher && _finisherPlan != null
                          && ReferenceEquals(card, _finisherPlan.Blood))
                         ? 2500f
                         : (me.Opponent != null && me.Opponent.Life <= 5 ? 1300f : 700f);

            score -= cost * 5f; // 低费先出
            return score;
        }

        /// <summary>
        /// 攒牌/让位闸：
        /// · 收尾态（2026-11-30）：只放行计划内那张血偿——其余全扣，防止收尾循环把 1 红花在
        ///   火灵/火苗上、破坏第二块地的账。
        /// · 火灵·守（只带守卫）——留到大哥登场再下（生命 ≤10 自救除外）。
        /// 血偿的代价=**消灭一个己方生物**（候选 &gt;1 时对手选）——场上没有己方生物时引擎闸拦
        ///（不可付），本口不需额外留手；弃牌相关闸归蓝套。
        /// </summary>
        public override bool ShouldHold(GameCore core, Player me, Card card)
        {
            if (_postCombatFinisher && _finisherPlan != null)
                return !ReferenceEquals(card, _finisherPlan.Blood); // 收尾时只允许血偿出牌

            if (IsGuardOnly(card) && !HasBigBrother(core, me) && me.Life > 10)
                return true;

            // 血偿（2026-11-04 用户定案）：**只处理生命 >4 的目标**——有小怪但没有大目标时留着
            //（5 伤砸 1/1 是烧牌，还赔一只生物）；只有「手里再没有别的牌可出」时才直接打脸。
            if (IsDirectDamageSpell(card))
            {
                // 有正经目标（>4 血）→ 主阶段留手，等「攻击前一拍」跟着攻击一起打（规则 3）
                // 有攻击手才等「攻击前一拍」；本回合根本没人能攻击 → 主阶段直接打 >4 目标（别把牌烂在手里）
                if (HasEnemyAboveLife(core, me, 4)) return HasReadyAttacker(core, me);
                return HasOtherPlayable(core, me, card);                // 还有牌可出 → 留着；没牌 → 打脸
            }

            return false;
        }

        /// <summary>敌方场上是否有生命 > life 的单位（血偿的「正经目标」门）。</summary>
        private static bool HasEnemyAboveLife(GameCore core, Player me, int life)
        {
            var opp = me?.Opponent;
            if (opp == null) return false;
            foreach (var c in core.ZoneManager.GetCards(opp, Zone.Battlefield) ?? new List<Card>())
                if (c != null && c.IsAlive && c.GetLife() > life) return true;
            return false;
        }

        /// <summary>手里还有没有「别的、付得起、非直伤法术」的牌可出（血偿的「无牌可出才打脸」判据）。
        /// 只数生物/其它非速度牌——避免与 ShouldHold 自递归。</summary>
        private static bool HasOtherPlayable(GameCore core, Player me, Card self)
        {
            foreach (var c in HandCards(core, me))
            {
                if (c == null || ReferenceEquals(c, self)) continue;
                if (IsDirectDamageSpell(c)) continue;
                if (GameActions.CanAffordCast(core, me, c, 0)) return true;
            }
            return false;
        }

        /// <summary>有未横置、可宣言攻击的己方单位（响应窗的价值前提）。</summary>
        private static bool HasReadyAttacker(GameCore core, Player me)
        {
            foreach (var c in OwnLivingUnits(core, me))
                if (c != null && core.CombatSystem.CanDeclareAttack(c, me)) return true;
            return false;
        }

        /// <summary>对手有未横置守卫（能被守卫生效拦下——只有带守卫的关键词单位可拦截）。</summary>
        private static bool EnemyCanBlock(GameCore core, Player me)
        {
            var opp = me?.Opponent;
            if (opp == null) return false;
            foreach (var c in core.ZoneManager.GetCards(opp, Zone.Battlefield) ?? new List<Card>())
                if (c != null && c.IsAlive && !c.IsTapped() && c.HasKeyword(KeywordRules.Guardian)) return true;
            return false;
        }

        /// <summary>
        /// 先手一波（2026-11-04 交替定案）：对手**留得出回应费**（≥4——一张 AOE/大解的量级）+
        /// 我方有 **2 个以上「同攻击」** 的可攻击单位时，先打一轮再铺场。
        /// 理由：旧序「铺满→打」把整回合的场一次性暴露给对手的 AOE/响应，打空即零伤害；
        /// 先打一波，对手的回应只能吃掉这一波，之后的铺场仍然出手（用户 2026-11-04 实局观察）。
        /// **同攻限定**（用户 2026-11-04 定案）：只有攻击力相同的单位互换筹码不变，拆波不损失增益价值；
        /// 混编（如 4 攻 + 2 攻/或要喂火灵 +2 的 2+1）仍按「先加攻再打」——第一波吃不到增益反而少伤害。
        /// 攻击力 <2 的也不拆（1 攻单位打不动人，先铺更有价值）。
        /// </summary>
        public override bool WantEarlyCombat(GameCore core, Player me)
        {
            var opp = me?.Opponent;
            if (opp == null) return false;
            // 拆波触发条件（用户 2026-11-04）：对手**有未横置守卫** 或 **留费 ≥4**——两条都是"对手能回应"的公开信号
            if (!EnemyCanBlock(core, me) && core.ElementPool.GetRemainingElementTotal(opp) < 4) return false;

            int power = -1, count = 0;
            foreach (var c in OwnLivingUnits(core, me))
            {
                if (c == null || !core.CombatSystem.CanDeclareAttack(c, me)) continue;
                int p = PowerOf(core, c);
                if (count == 0) power = p;
                else if (p != power) return false; // 混编 → 不拆波
                count++;
            }
            return count >= 2 && power >= 2;
        }

        /// <summary>
        /// 先手首回合不进攻（2026-12-04 用户定案；门因见类注「先手 T1 不进攻」）：
        /// 全局回合 1 = 先手首回合——对手持后手补偿 10 层临时护甲，红 T1 可用伤害（≤9）
        /// 打不穿，且护甲在我方回合末整清，打出去的伤害全部落在即将消失的护甲上（生命推进=0）。
        /// → T1 只铺场不宣言攻击；SimpleAI.DoCombatAsync 在战斗入口按本口整段跳过
        /// （单位/角色/攻击前一拍都不发生）。回合 2 起恒 true=旧行为；后手局/教学起跳≥2 不触发。
        /// 实测（2026-12-04，TideSim 同种子 20263973、200 局/对，新旧逐局对拍）：红×蓝 82/67→82/67、
        /// 红×绿 64/57→63/57、**红镜 P1 24.5%→69.0%**——镜像翻盘的主因不是护甲而是**横置**：
        /// T1 攻击过的己方生物在对手首回合不反击，对手换子估值（EvaluateTrade 的 canCounter）变好；
        /// 不进攻=保住反击威胁，opponent 的 T2 换子不再白赚。
        /// </summary>
        public override bool WantCombat(GameCore core, Player me)
            => !IsFirstPlayerOpeningTurn(core, me);

        /// <summary>先手首回合判定：全局回合 1（TurnNumber 从 1 起，回合 1 只属于先手）
        /// 且当前正是我的回合——非先手座位/教学场景起跳 ≥2 的局恒 false。</summary>
        private static bool IsFirstPlayerOpeningTurn(GameCore core, Player me)
        {
            var te = core?.TurnEngine;
            return te != null && me != null
                   && te.TurnNumber == 1
                   && ReferenceEquals(te.TurnPlayer, me);
        }

        /// <summary>英雄技能=激励（重置一个己方单位）：
        /// ① 常规：只为一只能再打一波的攻击单位发动（已横置、有效伤害 ≥4——被 +2 攻养过），不空放；
        /// ② 2026-11-14 用户定案：**手里还有余费、但没有任何能花掉它的牌**时绕开 ≥4 门槛——
        ///    费反正要浪费，重置任意已横置攻击手（哪怕 2 伤）再打一波都是净赚。
        ///    （0 费牌不花余费——它们照打，不算「有牌可用」；否则红套永远有 0 费火苗挡着，规则等于空转。
        ///    余费 1 点或 2+ 都算：只看「技能付得起 + 没有 >0 费牌可出」，不再限定恰好 1 费。）</summary>
        public override bool WantHeroSkill(GameCore core, Player me)
        {
            if (!base.WantHeroSkill(core, me)) return false;
            if (BestUntapTarget(core, me) != null) return true;
            return RemainingElements(core, me) >= 1
                   && !HasAffordableManaCard(core, me)
                   && BestTappedAttacker(core, me) != null;
        }

        /// <summary>剩余元素总量（钱包+未横置地牌，与支付同口径）——「还有余费」判据。</summary>
        private static int RemainingElements(GameCore core, Player me)
            => core?.ElementPool?.GetRemainingElementTotal(me) ?? 0;

        /// <summary>手里是否还有**能花掉这 1 费**的牌：可支付且总费 &gt;0（0 费牌不挡技能）。</summary>
        private static bool HasAffordableManaCard(GameCore core, Player me)
        {
            foreach (var c in HandCards(core, me))
            {
                if (c == null) continue;
                var cost = GameActions.GetCardCost(c, 0);
                if (cost == null || cost.IsZero) continue;
                if (GameActions.CanAffordCast(core, me, c, 0)) return true;
            }
            return false;
        }

        /// <summary>任意已横置攻击手（有效伤害最高）——绕开 ≥4 门槛的兜底重置目标。</summary>
        private static Card BestTappedAttacker(GameCore core, Player me)
        {
            Card best = null;
            int bestDmg = 0;
            foreach (var c in OwnLivingUnits(core, me))
            {
                if (!c.IsTapped() || !c.HasAttackAbility()) continue;
                int dmg = EffectiveDamage(core, c);
                if (dmg > bestDmg) { best = c; bestDmg = dmg; }
            }
            return best;
        }

        // ======================================== 连锁响应（2026-11-02 用户新定案） ========================================

        /// <summary>
        /// 连锁响应（2026-11-13 削弱版收缩）：**我的攻击被守卫拦下时**（对手宣告阻拦 → 攻方响应窗），
        /// 3 红只够一张血偿——用它把守卫打死，守卫结算失效 → 攻击回到原目标。
        /// 抉择：开路后本回合剩余伤害够斩 → 打；否则只是打死一个守卫也不亏（5 伤换守卫）。
        /// 连击已于 2026-11-13 除组；活体炸弹已随 2026-11-30 出组整删，响应窗只剩血偿一条线。
        /// 其余响应面（防守方守卫决策等）一律交回内置启发（返回 null）。
        /// </summary>
        public override ResponseOption PickResponse(GameCore core, Player me, List<ResponseOption> options)
        {
            if (core == null || me == null || options == null || options.Count == 0) return null;

            var stack = core.StackEngine?.SnapshotStack();
            if (stack == null || stack.Count < 2) return null;
            var attack = stack.LastOrDefault(e => e != null && e.IsAttackDeclaration
                                                  && ReferenceEquals(e.Controller, me));
            if (attack == null) return null; // 不是我的攻击被响应 → 不做主
            var guard = stack.LastOrDefault(e => e != null && e.IsGuardDeclaration
                                                 && ReferenceEquals(e.InterceptedAttack, attack));
            if (guard == null || guard.Source == null) return null;

            var attacker = attack.Source as Card;
            if (attacker == null) return null;

            ResponseOption dmgOpt = null;
            foreach (var o in options)
            {
                if (o == null || o.Kind != ResponseOption.ResponseKind.HandCard || o.SourceCard == null) continue;
                if (IsDirectDamageSpell(o.SourceCard) && dmgOpt == null) dmgOpt = o;
            }
            if (dmgOpt == null) return null;

            int myPow = PowerOf(core, attacker);
            int oppLife = me.Opponent?.Life ?? 0;

            // 守卫者是生物才能算「打死」；角色守卫（无生命值概念）不在此口径内 → 让过交内置
            var guarder = guard.Source as Card;
            if (guarder == null || !guarder.IsAlive) return null;
            int gLife = guarder.GetLife();

            bool dmgKills = DirectDamageValue(dmgOpt.SourceCard) >= gLife;
            if (!dmgKills) return null; // 打不死守卫 → 让过（正常战斗）

            bool faceLethal = myPow >= oppLife;                  // 这一击回到脸就赢
            // 若直伤开路后攻击回到脸，本回合剩余伤害够不够斩杀（不含已用的这张直伤）
            bool lethalAfterOpen = CanFinishAfterOpen(core, me, myPow, dmgOpt.SourceCard);
            if (faceLethal || lethalAfterOpen)
                return WithTargets(dmgOpt, guarder);             // ① 血偿开路且够斩
            return WithTargets(dmgOpt, guarder);                 // ② 5 伤换掉守卫本身也不亏（开路让这一击回到原目标）
        }

        /// <summary>血偿的目标口径（2026-11-04 用户定案）：只处理生命 &gt;4 的敌方单位
        /// （没有就不打，留给打脸时机）。收尾态（2026-11-30）例外：计划内这张直指对手角色——
        /// 收尾的目的就是打完最后 5 点，不再等「正经目标」。</summary>
        public override List<Entity> PickSpellTargets(GameCore core, Player me, Card card, int modeIndex)
        {
            // 收尾（2026-11-30）：计划内血偿直接打脸收掉最后 5 点
            if (IsDirectDamageSpell(card)
                && _postCombatFinisher && _finisherPlan != null
                && ReferenceEquals(card, _finisherPlan.Blood)
                && me?.Opponent != null)
                return new List<Entity> { me.Opponent };

            if (IsDirectDamageSpell(card))
            {
                var best = (core.ZoneManager.GetCards(me?.Opponent, Zone.Battlefield) ?? new List<Card>())
                    .Where(c => c != null && c.IsAlive && c.GetLife() > 4)
                    .OrderByDescending(c => c.GetLife()).FirstOrDefault();
                if (best != null) return new List<Entity> { best };
                // 没有 >4 血目标：只有「手里再没有别的牌可出」才打脸（规则 1 的兜底），否则这次不打
                if (!HasOtherPlayable(core, me, card) && me?.Opponent != null)
                    return new List<Entity> { me.Opponent };
                return new List<Entity>();
            }
            return null; // 其它牌不接管
        }

        /// <summary>攻击前一拍：目标 &gt;4 血先血偿开路（5 伤；代价由对手挑一只己方生物）。
        /// 连击已除组；其余情况返回 null（不额外行动）。</summary>
        public override Card PickAttackTimeSpell(GameCore core, Player me, Card attacker, Entity target,
            List<Entity> outTargets)
        {
            if (attacker == null || outTargets == null) return null;
            outTargets.Clear();

            // 血偿：目标 >4 血 且 付得起（代价吃掉哪只由对手挑——2 只以上时才用，别把唯一攻击手当代价）
            if (target is Card t && t.IsAlive && t.GetLife() > 4 && OwnLivingUnits(core, me).Count >= 2)
            {
                var dmg = HandCards(core, me).FirstOrDefault(c => IsDirectDamageSpell(c) && GameActions.CanAffordCast(core, me, c, 0));
                if (dmg != null) { outTargets.Add(t); return dmg; }
            }
            return null;
        }
        /// <summary>响应选项写入声明期目标（AI 侧不走人类的目标预选收集，这里直接钉死）。</summary>
        private static ResponseOption WithTargets(ResponseOption opt, Entity target)
        {
            if (opt == null) return null;
            opt.Targets = new List<Entity> { target };
            return opt;
        }

        /// <summary>直伤开路（守卫死亡、攻击回到原目标）后，本回合剩余伤害是否足以斩杀：
        /// 这一击的打脸值 + 其它未横置攻击手的有效伤害 + 手里其它可付直伤（排除刚用的这张）。
        /// 活体炸弹已随 2026-11-30 出组整删，不再计入。</summary>
        private static bool CanFinishAfterOpen(GameCore core, Player me, int thisHit, Card exclude)
        {
            var opp = me?.Opponent;
            if (opp == null) return false;
            var stack = core.StackEngine.SnapshotStack();
            int burst = thisHit;
            foreach (var c in OwnLivingUnits(core, me))
            {
                if (c == null || !c.HasAttackAbility()) continue;
                if (stack.Any(e => e != null && e.IsAttackDeclaration && ReferenceEquals(e.Source, c)))
                    continue; // 已在栈上的这次攻击已计入 thisHit
                if (!c.IsTapped() && core.CombatSystem.CanDeclareAttack(c, me))
                    burst += EffectiveDamage(core, c);
            }
            foreach (var c in HandCards(core, me))
            {
                if (ReferenceEquals(c, exclude)) continue;
                if (IsDirectDamageSpell(c) && GameActions.CanAffordCast(core, me, c, 0))
                    burst += DirectDamageValue(c);
            }
            return burst >= opp.Life;
        }


        /// <summary>
        /// 地牌投放优先级（2026-11-03 v6）：铺地总量由 <see cref="ShouldLand"/> 钳在 3 块；
        /// 3 块之前，血偿等直伤打不出去时优先当地占坑（PlayLands 只对「打不出的卡」调用本口）。
        /// </summary>
        public override float LandPriority(GameCore core, Player me, Card card, Func<Card, float> totalCost)
            => IsDirectDamageSpell(card)
                ? 10000f
                : base.LandPriority(core, me, card, totalCost);

        /// <summary>
        /// AI 目标排序（2026-11-04 代价改摧毁地后）：
        /// · 代价=摧毁一个己方地（元素池卡）→ 由 <see cref="DispatchOrder"/> 的「对手选」接管
        ///   （挑最痛的地），本口不重复插手（req.IsCostTarget 直通）；
        /// · 血偿直伤效果 → 直接打脸（角色优先，不可指才回落敌方生物）；
        /// · 加攻 → 见 <see cref="BuffScore"/>（有阻拦给高生命 / 无阻拦分散）；
        /// · 激励（重置）→ 先挑已横置、有效伤害最高的攻击手。
        /// </summary>
        public override List<Entity> OrderTargetCandidates(GameCore core, Player me, TargetSelectionRequest req)
        {
            var list = req?.Candidates;
            if (list == null || list.Count <= 1) return list;

            if (req.IsCostTarget) return list; // 代价目标：对手选（DispatchOrder 接管），本口不排序

            if (req.PromptAtom == AtomicEffectType.Untap)
                return OrderUntapTargets(core, me, list);

            if (req.PromptAtom == AtomicEffectType.AddPowerUp
                || req.PromptAtom == AtomicEffectType.ModifyPower)
                return OrderBuffTargets(core, me, list);

            // 血偿直伤（5 伤）：只处理生命 >4 的目标（没有就打脸）。
            // 活体炸弹的主伤/奖励行已随 2026-11-30 出组整删（参照族分支不再接管）。
            if (req.PromptAtom == AtomicEffectType.DealDamage)
                return OrderBloodPriceTargets(core, me, list);

            return list;
        }

        /// <summary>血偿目标（2026-11-04 用户定案）：**只处理生命 >4 的敌方单位**（生命降序）；
        /// 没有大目标就打脸（「无牌可出直接打脸」由 ShouldHold 放行）。</summary>
        private static List<Entity> OrderBloodPriceTargets(GameCore core, Player me, List<Entity> list)
        {
            var opp = me?.Opponent;
            var big = list.Where(e => e is Card c && c.IsAlive && c.GetLife() > 4)
                          .OrderByDescending(e => ((Card)e).GetLife()).ToList();
            var face = list.Where(e => ReferenceEquals(e, opp)).ToList();
            var rest = list.Where(e => !big.Contains(e) && !face.Contains(e)).ToList();
            return big.Concat(face).Concat(rest).ToList();
        }
        /// <summary>有益目标（SimpleAI 逐原子预选口）：与 OrderTargetCandidates 的加攻同口径。</summary>
        public override IEnumerable<Entity> OrderBeneficialTargets(GameCore core, Player me, IEnumerable<Entity> candidates)
            => OrderBuffTargets(core, me, candidates?.ToList() ?? new List<Entity>());

        /// <summary>有害目标排序：红套直伤=打脸——角色优先，角色不可指才回落生物威胁降序。
        /// 活体炸弹的「候选全己方=参照窗」分支已随 2026-11-30 出组整删。</summary>
        public override IEnumerable<Entity> OrderHarmfulTargets(GameCore core, Player me, IEnumerable<Entity> candidates)
        {
            var list = candidates?.ToList() ?? new List<Entity>();
            var opp = me?.Opponent;
            if (opp != null && list.Contains(opp)) return OrderFaceTargets(core, me, list);
            return base.OrderHarmfulTargets(core, me, list);
        }

        public override Entity PickAttackTarget(GameCore core, Player me, Card unit, Player opp)
        {
            var combat = core.CombatSystem;

            // ① 全队斩杀（2026-11-30 口径：连击已除组、炸弹已出组，按攻击+至多一张血偿）：这一波够杀 → 全队打脸
            if (CanLethalThisTurn(core, me, opp) && combat.CanAttackTarget(unit, opp, me)) return opp;

            // ② 单兵致死
            if (EffectiveDamage(core, unit) >= opp.Life && combat.CanAttackTarget(unit, opp, me)) return opp;

            // ③ 正收益解场无条件做（2026-11-01：红也先解场——赚的换子优先于打脸）
            if (TryFindBestTrade(core, me, unit, opp, out var trade) && trade.Gain > 0f)
                return trade.Target;

            // ④ 不赚的换子让位给打脸（失血速度就是胜利条件；守卫拦截由引擎响应窗口承担）
            return combat.CanAttackTarget(unit, opp, me) ? opp : null;
        }

        // ======================================== 红快攻专用（v5 2026-11-02） ========================================

        /// <summary>目标打分：加攻该给谁。
        /// 对手有可阻拦生物 → 高生命优先（1 点伤害点不掉）；
        /// 其余 → 分散：先给还没被加过攻击的单位（总伤害不变、更稳；连击已除组）。
        /// 只带守卫的单位（不可攻击）永远排最后——加攻对它是浪费。</summary>
        private static float BuffScore(GameCore core, Player me, Entity e, bool blockers)
        {
            if (!(e is Card c) || !c.IsAlive || !ReferenceEquals(c.GetController(), me)) return -10000f;
            if (!c.HasAttackAbility()) return -5000f;
            float s = 0f;
            if (blockers) s += c.GetLife() * 10f;
            else s -= c.GetCounterCount(CounterRules.PowerUpCounter) * 30f;
            s += c.GetLife() * 0.5f;          // 次级：活得久更稳
            s += PowerOf(core, c) * 0.1f;
            return s;
        }

        private static List<Entity> OrderBuffTargets(GameCore core, Player me, List<Entity> list)
        {
            bool blockers = EnemyHasBlocker(core, me);
            var attacker = PendingAttacker(core, me);
            return list.OrderByDescending(e =>
                    BuffScore(core, me, e, blockers)
                    + (attacker != null && ReferenceEquals(e, attacker) ? 10000f : 0f)) // 连锁中：先把加攻贴给正在揍人的那只
                .ToList();
        }

        /// <summary>栈上属于我的攻击宣言的攻击者（响应链里加攻的落点）。</summary>
        private static Card PendingAttacker(GameCore core, Player me)
        {
            var stack = core?.StackEngine?.SnapshotStack();
            if (stack == null) return null;
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                var e = stack[i];
                if (e != null && e.IsAttackDeclaration && ReferenceEquals(e.Controller, me))
                    return e.Source as Card;
            }
            return null;
        }

        /// <summary>栈上拦我这一击的守卫（响应链里直伤开路的落点）。</summary>
        private static Card PendingGuarder(GameCore core, Player me)
        {
            var stack = core?.StackEngine?.SnapshotStack();
            if (stack == null) return null;
            EffectInstance attack = null;
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                var e = stack[i];
                if (e != null && e.IsAttackDeclaration && ReferenceEquals(e.Controller, me)) { attack = e; break; }
            }
            if (attack == null) return null;
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                var e = stack[i];
                if (e != null && e.IsGuardDeclaration && ReferenceEquals(e.InterceptedAttack, attack))
                    return e.Source as Card;
            }
            return null;
        }

        /// <summary>激励（重置）目标：已横置的攻击手优先，其次有效伤害最高。</summary>
        private static List<Entity> OrderUntapTargets(GameCore core, Player me, List<Entity> list)
            => list.OrderByDescending(e =>
                    e is Card c && c.IsAlive && ReferenceEquals(c.GetController(), me) && c.HasAttackAbility()
                        ? (c.IsTapped() ? 1000 : 0) + EffectiveDamage(core, c)
                        : -1)
                .ToList();

        /// <summary>血偿直伤：守卫拦截中先打守卫（开路），否则角色优先，其余按敌方攻击力降序。</summary>
        private static List<Entity> OrderFaceTargets(GameCore core, Player me, List<Entity> list)
        {
            var guarder = PendingGuarder(core, me);
            return list.OrderByDescending(e =>
                    guarder != null && ReferenceEquals(e, guarder) ? 2
                    : e is Player && ReferenceEquals(e, me.Opponent) ? 1
                    : 0)
                .ThenByDescending(e => e is Card c && c.GetController() == me.Opponent && c.IsAlive
                    ? PowerOf(core, c) : int.MinValue)
                .ToList();
        }

        // ---------------- 小件 ----------------

        private static CardData DataOf(Card card) => (card as CardWrapper)?.GetData();

        private static bool IsCreatureCard(Card card) => DataOf(card)?.Supertype == Cardtype.Creature;

        /// <summary>只带守卫：生物 + 无攻资格（火灵·守，2026-11-06 opt-in 口径）——可拦截、不能攻击。</summary>
        private static bool IsGuardOnly(Card card)
        {
            var d = DataOf(card);
            return d != null && d.Supertype == Cardtype.Creature && !d.AttackAbility;
        }

        /// <summary>直伤法术（主序列含 DealDamage 且不是参照直伤——参照直伤走专线，
        /// 数据信号=分段原子（G6 收口）：不再按枚举点名）。</summary>
        private static bool IsDirectDamageSpell(Card card)
            => DataOf(card)?.Supertype == Cardtype.Spell
               && HasAtomAnywhere(card, AtomicEffectType.DealDamage)
               && !HasSegmentedAtom(card, negative: true);

        private static int PowerOf(GameCore core, Card c) => core.LayerEngine.CalculatePower(c);

        /// <summary>有效伤害（2026-11-13：连击已除组，恒=攻击力；留单口防两处口径分叉）。</summary>
        private static int EffectiveDamage(GameCore core, Card c) => PowerOf(core, c);

        /// <summary>直伤法术的实际伤害值（主序列 DealDamage 的 value——血偿=5）。</summary>
        private static int DirectDamageValue(Card card)
        {
            if (!(card is CardWrapper w)) return 0;
            var data = w.GetData();
            if (data?.Effects == null) return 0;
            foreach (var def in CardEffectConverter.ConvertAll(data.Effects, data.ID))
            {
                if (def == null) continue;
                foreach (var atom in CardEffectConverter.EnumerateMainSequenceAtoms(def.Steps, 0))
                    if (atom != null && atom.Type == AtomicEffectType.DealDamage) return Math.Max(1, atom.Value);
                if (def.Steps != null && def.Steps.Count > 0) continue;
                foreach (var atom in def.Effects)
                    if (atom != null && atom.Type == AtomicEffectType.DealDamage) return Math.Max(1, atom.Value);
            }
            return 0;
        }

        private static List<Card> OwnLivingUnits(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Where(c => c != null && c.IsAlive && c.IsLivingUnit()).ToList();

        private static List<Card> HandCards(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>()).Where(c => c != null).ToList();

        /// <summary>对手是否有可阻拦的生物（守卫资格：生物且声明 GuardAbility）。</summary>
        private static bool EnemyHasBlocker(GameCore core, Player me)
        {
            var opp = me?.Opponent;
            if (opp == null) return false;
            foreach (var c in core.ZoneManager.GetCards(opp, Zone.Battlefield) ?? new List<Card>())
                if (c != null && c.IsAlive && c.IsLivingUnit() && c.HasGuardAbility()) return true;
            return false;
        }

        /// <summary>大哥（被火灵养大的火种）= 己方战场攻击力最高的存活单位；
        /// 只认攻击 ≥4（2026-11-30 火苗拆型后：3/1 本体 +2 → 5 攻达标；1/3 +2 只到 3 攻不算），
        /// 没养起来之前不算。</summary>
        private static Card BigBrother(GameCore core, Player me)
        {
            Card best = null;
            int bestPow = 3; // 攻击 ≥4 才算大哥
            foreach (var c in OwnLivingUnits(core, me))
            {
                int life = c.GetLife();
                int pow = PowerOf(core, c);
                if (pow > bestPow || (pow == bestPow && life > (best?.GetLife() ?? 0)))
                {
                    best = c; bestPow = pow;
                }
            }
            return best;
        }

        private static bool HasBigBrother(GameCore core, Player me) => BigBrother(core, me) != null;

        /// <summary>值得用激励重置的单位：已横置、可攻击、有效伤害 ≥4（被火灵养过）。</summary>
        private static Card BestUntapTarget(GameCore core, Player me)
        {
            Card best = null;
            int bestDmg = 3; // 有效伤害 ≥4 才值得再打一波
            foreach (var c in OwnLivingUnits(core, me))
            {
                if (!c.IsTapped() || !c.HasAttackAbility()) continue;
                int dmg = EffectiveDamage(core, c);
                if (dmg > bestDmg) { best = c; bestDmg = dmg; }
            }
            return best;
        }

        /// <summary>本回合能否斩杀（攻击宣言目标用，2026-11-30 炸弹出组后口径）：场上未横置
        /// 攻击手的伤害合计 + 手里付得起的**至多一张血偿**（主阶段净红最多付一张），≥ 对手生命。
        /// 血偿须有代价生物（≥1 只）才成立。法术斩杀成功率高于生物攻击（结算即中、不会被守卫
        /// 改道），故把法术打脸值算满。战后收尾（0–2 块补地的 5 点）不参与本判定——由
        /// TryBuildBloodFinisher 在攻击完成后另问。</summary>
        private static bool CanLethalThisTurn(GameCore core, Player me, Player opp)
        {
            if (opp == null) return false;
            int burst = 0;
            foreach (var c in OwnLivingUnits(core, me))
                if (c.HasAttackAbility() && core.CombatSystem.CanDeclareAttack(c, me))
                    burst += EffectiveDamage(core, c);

            bool bloodReady = false;
            int bloodValue = 0;
            foreach (var c in HandCards(core, me))
            {
                if (!GameActions.CanAffordCast(core, me, c, 0)) continue;
                if (IsDirectDamageSpell(c))
                {
                    bloodReady = true;
                    bloodValue = Math.Max(bloodValue, DirectDamageValue(c));
                }
            }

            if (bloodReady && OwnLivingUnits(core, me).Count >= 1) // 代价生物在场才吃得到这 5 伤
                burst += bloodValue;
            return burst >= opp.Life;
        }

        /// <summary>卡上是否含指定原子（含主动效果与 Branch.Then 奖励——血偿的法术效果是「主动」
        /// 形态，CardHasAtom 会跳过，故本口不筛激活类型）。</summary>
        private static bool HasAtomAnywhere(Card card, params AtomicEffectType[] types)
        {
            if (!(card is CardWrapper w)) return false;
            var data = w.GetData();
            if (data?.Effects == null) return false;
            foreach (var def in CardEffectConverter.ConvertAll(data.Effects, data.ID))
            {
                if (def == null) continue;
                foreach (var atom in CardEffectConverter.EnumerateMainSequenceAtoms(def.Steps, 0))
                    if (AtomMatches(atom, types)) return true;
                foreach (var atom in def.Effects)
                    if (AtomMatches(atom, types)) return true;
            }
            return false;
        }

        private static bool AtomMatches(AtomicEffectInstance atom, AtomicEffectType[] types)
        {
            if (atom == null) return false;
            if (Array.IndexOf(types, atom.Type) >= 0) return true;
            if (atom.Branch?.Then != null)
                foreach (var t in atom.Branch.Then)
                    if (AtomMatches(t, types)) return true;
            return false;
        }

        // 「手牌为 0 时抽 1」触发检测（HasHandEmptyDraw/HasDrawAtom）已随 2026-11-03 火灵换门退役：
        // 奖励门改「操控地≤3」（2026-11-16 曾削到 ≤2 同日改回）后，空手排队调度的意义已不存在。
    }
}
