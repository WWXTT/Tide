using System;
using System.Collections.Generic;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 代价可支付闸（2026-10-28 P1 定案；P1b 补资敌臂）：可用性 = 净费可付 ∧ 代价可支付——
    /// 代价不可支付 → 整卡/整效果**直接不可用**（声明期闸，不是结算期失败）。
    ///
    /// 谓词按原子 EffectType 分派（自伤臂 p&lt;0：弃牌→手牌数、流失生命→当前生命（不允许代价致死）、
    /// 磨牌→牌库张数、有域原子→目标候选非空）；目标候选复用 EffectHandlerRegistry.ResolveCandidates
    /// （支付者视角，与 GameActions.EvaluatePayloadGate 目标门槛同源）。
    /// 资敌臂（2026-10-28 P1b，p&gt;0 锁对方）：判定 = 域内有合法目标，且该目标**确实会被改变**——
    /// 治疗（Damaged）须对方有受伤单位；防护类（圣盾/复生/不灭/帷幕…）须对方有未持有同名
    /// 指示物/关键词的单位；抽牌恒可付（2026-11-02 满手概念删除——上限只是回合结束闸门）；
    /// 禁止「能付但无效果」白嫖减费。
    /// 结算期目标失效（响应窗口内全灭）的回退仍由 PayloadTargetsAllLost 承担——本闸不替代。
    /// </summary>
    public static class CostPayability
    {
        /// <summary>单原子：该原子此刻能否被支付/执行（payer 视角）。</summary>
        public static bool CanPay(AtomicEffectInstance atom, Player payer, ZoneManager zm, CostContext ctx)
        {
            if (atom == null) return true;
            payer = payer ?? ctx?.Payer;
            zm = zm ?? ctx?.ZoneManager;
            if (payer == null || zm == null) return false;

            // 资敌臂（2026-10-28 P1b）：p>0 锁对方——按「确实会被改变」判（禁白嫖）；
            // p<0 自伤臂与无极性兜底走下方 Type 分派不变。
            if (atom.Polarity > 0f)
                return !TryRejectBenefitEnemy(atom, payer, zm, ctx, out _);

            int value = Math.Max(0, atom.Value);
            switch (atom.Type)
            {
                case AtomicEffectType.DiscardCard: // 锁己方手牌（施放中的宿主卡不计——2026-11-30）
                    return DiscardableHandCount(zm, payer, ctx) >= value;

                case AtomicEffectType.LifeLoss: // 流失生命/上限——不允许代价致死（严格 >）
                    return payer.Life > value;

                case AtomicEffectType.MillCard: // 磨己方牌库
                    return ZoneCount(zm, payer, Zone.Deck) >= value;

                case AtomicEffectType.Sleep: // 自我沉睡（域恰 {Self}）恒可付
                    if (IsSelfDomain(atom)) return true;
                    return HasDomain(atom) ? HasCandidates(atom, payer, zm, ctx) : true;

                default: // 有域 → 目标候选非空；无域 → true
                    return HasDomain(atom) ? HasCandidates(atom, payer, zm, ctx) : true;
            }
        }

        /// <summary>一组代价：全部可支付才 true（Payload 逐原子；ElementConsume 走处理器注册表）。</summary>
        public static bool AllPayable(IEnumerable<CostInstance> costs, CostContext ctx)
        {
            if (costs == null) return true;
            foreach (var cost in costs)
            {
                if (cost == null) continue;
                if (cost.Type == CostType.Payload)
                {
                    if (cost.Payloads == null) continue;
                    foreach (var atom in cost.Payloads)
                        if (!CanPay(atom, ctx?.Payer, ctx?.ZoneManager, ctx))
                            return false;
                }
                else if (!CostHandlerRegistry.CanPay(cost, ctx))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// 重放轮可付口径（2026-11-02 重放改版·用户定案：**溢出支付制**——库存 ≥1 即可付、
        /// 执行层付光现有为准；无支付目标=失败→重复无效、层保留）：弃牌/磨牌两臂自声明期
        /// 「量足」放宽为「≥1」（执行层 DiscardCard/MillCard 对不足量本就全弃/全磨=天然溢出）；
        /// 自伤臂沿用代价致死禁令（Life &gt; value）；资敌禁白嫖/有域候选非空/无域恒可付
        /// 与声明期同口径（default 直接复用 <see cref="CanPay"/>）。仅重放轮使用——
        /// 首轮施放/发动的声明闸仍走量足口径不变。
        /// </summary>
        public static bool CanPayForReplay(AtomicEffectInstance atom, Player payer, ZoneManager zm, CostContext ctx)
        {
            if (atom == null) return true;
            payer = payer ?? ctx?.Payer;
            zm = zm ?? ctx?.ZoneManager;
            if (payer == null || zm == null) return false;
            int value = Math.Max(0, atom.Value);
            switch (atom.Type)
            {
                case AtomicEffectType.DiscardCard: // 弃 N·手牌 ≥1 即可付（不足量弃光=溢出；施放中宿主卡不计）
                    return value <= 0 || DiscardableHandCount(zm, payer, ctx) >= 1;
                case AtomicEffectType.MillCard:    // 磨 N·牌库 ≥1 即可付（同溢出口径）
                    return value <= 0 || ZoneCount(zm, payer, Zone.Deck) >= 1;
                default:
                    return CanPay(atom, payer, zm, ctx);
            }
        }

        /// <summary>重放轮一组代价：全部可付才 true（Payload 逐原子按重放口径；结构同 AllPayable）。</summary>
        public static bool AllPayableForReplay(IEnumerable<CostInstance> costs, CostContext ctx)
        {
            if (costs == null) return true;
            foreach (var cost in costs)
            {
                if (cost == null) continue;
                if (cost.Type == CostType.Payload)
                {
                    if (cost.Payloads == null) continue;
                    foreach (var atom in cost.Payloads)
                        if (!CanPayForReplay(atom, ctx?.Payer, ctx?.ZoneManager, ctx))
                            return false;
                }
                else if (!CostHandlerRegistry.CanPay(cost, ctx))
                    return false;
            }
            return true;
        }

        /// <summary>给 UI/AI 的拒绝原因串（可支付返回 null）：手牌不足/生命不足/牌库不足/无合法目标
        /// /资敌无有效目标（对方满血·已持有防护等；满手不拒——2026-11-02 满手概念删除）。</summary>
        public static string RejectReason(IEnumerable<CostInstance> costs, CostContext ctx)
        {
            if (costs == null) return null;
            var payer = ctx?.Payer;
            var zm = ctx?.ZoneManager;
            foreach (var cost in costs)
            {
                if (cost == null) continue;
                if (cost.Type == CostType.Payload)
                {
                    if (cost.Payloads == null) continue;
                    foreach (var atom in cost.Payloads)
                    {
                        if (atom == null) continue;
                        int value = Math.Max(0, atom.Value);
                        string reason = atom.Type switch
                        {
                            AtomicEffectType.DiscardCard
                                => DiscardableHandCount(zm, payer, ctx) >= value ? null : $"手牌不足（需弃 {value} 张，现 {DiscardableHandCount(zm, payer, ctx)} 张——施放中的本卡不计）",
                            AtomicEffectType.LifeLoss
                                => payer != null && payer.Life > value ? null : $"生命不足（代价不允许致死：需生命 > {value}）",
                            AtomicEffectType.MillCard
                                => ZoneCount(zm, payer, Zone.Deck) >= value ? null : $"牌库不足（需磨 {value} 张，现 {ZoneCount(zm, payer, Zone.Deck)} 张）",
                            _ => null,
                        };
                        if (reason != null) return reason;
                        if (atom.Polarity > 0f)
                        {
                            // 资敌臂（P1b）：按「确实会被改变」判（禁白嫖）——先于通用候选检查
                            if (TryRejectBenefitEnemy(atom, payer, zm, ctx, out var enemyReason))
                                return enemyReason;
                        }
                        else if (atom.Type != AtomicEffectType.Sleep || !IsSelfDomain(atom)) // 自我沉睡恒可付
                        {
                            // 有域原子：候选空 → 无合法目标
                            //（单位域同口径——2026-10-31 定案：指定一个目标即可发动，无数值门槛）
                            if (HasDomain(atom) && !HasCandidates(atom, payer, zm, ctx))
                                return $"代价无合法目标（{atom.Type}）——卡的发动无效";
                        }
                    }
                }
                else if (!CostHandlerRegistry.CanPay(cost, ctx))
                    return $"代价不可支付（{cost.Type}）";
            }
            return null;
        }

        // ======================================== 资敌臂（2026-10-28 P1b：p>0 锁对方） ========================================

        /// <summary>防护类指示物原子 → 同名指示物（执行侧 IndicatorHandler 挂层同源；
        /// 关键词族防护不在此表——走 GrantKeywordHandlerFactory 同名关键词）。</summary>
        private static readonly Dictionary<AtomicEffectType, string> ProtectionCounters =
            new Dictionary<AtomicEffectType, string>
            {
                { AtomicEffectType.GrantDivineShield, Attribute.CounterRules.DivineShieldCounter },
                { AtomicEffectType.GrantReborn, Attribute.CounterRules.RebornCounter },
                { AtomicEffectType.GrantStealth, Attribute.CounterRules.StealthCounter },
                { AtomicEffectType.GrantSpellShield, Attribute.CounterRules.SpellShieldCounter },
                { AtomicEffectType.GrantToughness, Attribute.CounterRules.ToughnessCounter },
            };

        /// <summary>资敌原子可支付判定（P1b §2.3）：域内有合法目标，且该目标**确实会被改变**——
        /// 禁止「能付但无效果」白嫖减费（治疗满血单位、给已持圣盾者再赋圣盾都不算可付）。
        /// 返回 true = 拒绝（reason 非空）；无域原子区域自结算，不作资敌检查（可付）。</summary>
        private static bool TryRejectBenefitEnemy(AtomicEffectInstance atom, Player payer, ZoneManager zm,
            CostContext ctx, out string reason)
        {
            reason = null;
            if (!HasDomain(atom)) return false;

            // 抽牌/送牌族（对方卡域）：2026-11-02 用户定案删除「满手牌」概念——手牌上限只是
            // 回合结束的弃牌闸门（GameCore.EnforceHandLimit），回合中抽牌/获得卡不限张数、
            // 无爆牌——对方手牌再满，抽牌代价照付照结算（空牌库抽=疲劳，同样有效非白嫖）。

            var candidates = ResolveDomainCandidates(atom, payer, zm, ctx)
                .Where(e => IsOpponentSide(e, payer)).ToList(); // A2 定案（2026-11-05）：只看对手侧是否满足
            if (candidates.Count == 0)
            {
                reason = $"资敌代价无合法目标（{atom.Type}，仅对手侧判定）——卡的发动无效";
                return true;
            }

            // 治疗：须存在会被改变的受伤目标（行 Damaged 滤通常已收窄，此处按 DamagedFilter
            // 同口径兜底——反疗改写/丰盈溢出目标视为会被改变：治疗转伤害或溢出加上限恒非白嫖）。
            if (atom.Type == AtomicEffectType.Heal && !candidates.Any(IsHealChangeable))
            {
                reason = $"资敌代价无目标：对方无受伤单位（{atom.Type} 治疗满血=白嫖）——卡的发动无效";
                return true;
            }

            // 防护族（Grant*）：须存在未持有同名指示物/关键词的可赋予目标
            if (atom.Type.ToString().StartsWith("Grant") && TryAlreadyHeld(atom.Type, out var alreadyHeld)
                && !candidates.Any(c => !alreadyHeld(c)))
            {
                reason = $"资敌代价无目标：对方单位均已持有该防护（{atom.Type}）——卡的发动无效";
                return true;
            }

            // 其余（属性增益 +1/+1 等——可增益目标恒会被改变）：候选非空即可付
            return false;
        }

        /// <summary>实体归属对方侧（A2 定案：资敌闸只看对手——Player=对方本人；卡=控制器为对方）。</summary>
        private static bool IsOpponentSide(Entity e, Player payer)
        {
            var opp = payer?.Opponent;
            if (opp == null || e == null) return false;
            if (e is Player p) return ReferenceEquals(p, opp);
            return e is Card c && ReferenceEquals(c.GetController() ?? c.GetOwner(), opp);
        }

        /// <summary>域内是否含对方侧卡区（送牌族判定输入；2026-11-30 2.5a：kinds 读取改轴——
        /// 卡区=Hand/Deck/Graveyard/Exile/ElementPool 五功能区，战场/角色/场地/Self 不在内）。</summary>
        private static bool HasEnemyCardZone(AtomicEffectInstance atom)
            => atom?.Axis != null && atom.Axis.Selectors.Any(s => s != null
               && TargetRegionRules.SideOf(s.Region) == RegionSide.Opposing
               && TargetRegionRules.ZoneOf(s.Region) is not Zone.None and not Zone.Battlefield);

        /// <summary>治疗会被改变（与 DamagedFilter 同口径：未满血，或满血仍有实得——反疗改写/
        /// 丰盈溢出，单源 RuleAuraComponents.IsHealMeaningfulAtFullHp，2026-11-02 补丰盈支）。</summary>
        private static bool IsHealChangeable(Entity e)
            => e.GetLife() < e.GetMaxLife() || RuleAuraComponents.IsHealMeaningfulAtFullHp(e);

        /// <summary>防护类原子的「已持有」判定：指示物族=同名指示物层数&gt;0；
        /// 关键词族=同名关键词（GrantKeywordHandlerFactory 唯一映射源）。</summary>
        private static bool TryAlreadyHeld(AtomicEffectType type, out Func<Entity, bool> alreadyHeld)
        {
            if (ProtectionCounters.TryGetValue(type, out var counter))
            {
                alreadyHeld = e => e.GetCounterCount(counter) > 0;
                return true;
            }
            if (Attribute.Handlers.GrantKeywordHandlerFactory.TryGetKeywordId(type, out var keyword))
            {
                alreadyHeld = e => e.HasKeyword(keyword);
                return true;
            }
            alreadyHeld = null;
            return false;
        }

        // ======================================== 内部 ========================================

        // ---- 单位域代价（2026-10-31 用户定案：代价支付禁用全域） ----
        // 代价原子域指向战场单位时只作用于**一个**单位（结算期经
        // TargetSelectionService 现选：本地弹选/联机反问/AI 自动代选），不再全域逐目标结算。
        // 可付性=能指定一个目标即可（无数值门槛；1/1 指定扣成 -1/-1 亦成立，死亡照常）——
        // 代价量级限制归数据侧，不在引擎闸。

        /// <summary>单位域代价原子（旧判据=kinds 含战场单位种类 1-4——轴等价=战场/角色/场地
        /// selector 任一在场；场地派生 kinds 3/4 同属单位位，2026-11-30 2.5a 改轴判定）。</summary>
        public static bool IsUnitDomainCost(AtomicEffectInstance atom)
            => atom != null && atom.Axis != null && atom.Axis.Selectors.Any(s => s != null
               && (TargetRegionRules.ZoneOf(s.Region) == Zone.Battlefield
                   || (s.Region != TargetRegion.Self
                       && (TargetRegionRules.IsCharacter(s.Region) || TargetRegionRules.IsFieldRegion(s.Region)))));

        private static bool HasDomain(AtomicEffectInstance atom)
            => !EffectDomainResolver.IsEmpty(atom?.Axis);

        private static bool IsSelfDomain(AtomicEffectInstance atom)
            => EffectDomainResolver.IsSelfOnly(atom?.Axis);

        private static int ZoneCount(ZoneManager zm, Player player, Zone zone)
        {
            if (zm == null || player == null) return 0;
            var cards = zm.GetCards(player, zone);
            return cards?.Count ?? 0;
        }

        /// <summary>可弃手牌数（2026-11-30 S3b 回归修复）：扣除正在被释放的宿主卡（CastCard 施放中
        /// 仍留手）——与 CheckDiscardCostSelfExclusion「本卡不计」/声明期 ② 目标门槛剔除同口径；
        /// ctx 无 CastCard（非施放路径）= 原手牌计数不变。</summary>
        private static int DiscardableHandCount(ZoneManager zm, Player payer, CostContext ctx)
        {
            if (zm == null || payer == null) return 0;
            var hand = zm.GetCards(payer, Zone.Hand);
            int n = hand?.Count ?? 0;
            if (ctx?.CastCard != null && hand != null && hand.Any(c => ReferenceEquals(c, ctx.CastCard))) n--;
            return n;
        }

        /// <summary>域候选解析（支付者视角——与 EvaluatePayloadGate 目标门槛同源谓词）。</summary>
        private static List<Entity> ResolveDomainCandidates(AtomicEffectInstance atom, Player payer,
            ZoneManager zm, CostContext ctx)
        {
            if (payer == null || zm == null) return new List<Entity>();
            var resolveCtx = new EffectExecutionContext
            {
                Controller = payer,
                Source = payer,
                ZoneManager = zm,
                ElementPool = ctx?.ElementPool,
            };
            return Attribute.EffectHandlerRegistry.ResolveCandidates(atom.Axis, atom.Filter, resolveCtx) // 2.5a：kinds 读取改轴
                   ?? new List<Entity>();
        }

        private static bool HasCandidates(AtomicEffectInstance atom, Player payer, ZoneManager zm, CostContext ctx)
            => ResolveDomainCandidates(atom, payer, zm, ctx).Count > 0;
    }
}
