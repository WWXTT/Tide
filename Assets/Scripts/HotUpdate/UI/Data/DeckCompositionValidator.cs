using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;

namespace SynergyUI
{
    /// <summary>
    /// 卡组构成检测：断链/形状/黑白代价覆盖（硬约束——不过不可保存）+ 地源（advisory 提示）。
    /// 卡组构筑界面（DeckBuilderScreen 统计区/保存口）与挑战/对战入口（Usable/UnusableTag）
    /// 共用本验证器——同一口径，改一处两边生效。
    ///
    /// 主题双色约束已删（2026-10-26 用户定案）：那是三套主题预组卡组构建期的临时检查，
    /// 不面向玩家——玩家自构筑多色卡组不受限（旧档载入/挑战/对战入口不再按卡组名首字判违色）。
    ///
    /// 费用口径：出牌费 card.Cost=恒推导（EnsureCost 刷新；奇迹施放账单=卡面费+锚价并入，
    /// 见 BuildCastSurfaces）；主动效果运行时锚价构筑期不占卡费。
    /// 断链（cardIds 在 Cards.json 无此 ID）单列——卡被强删后卡组引用悬空的历史坑。
    ///
    /// 黑白代价覆盖（2026-10-26 定案，硬约束）：CheckBWCostCoverage——需黑/白元素的卡
    /// 须至少带 1 张对应补偿色的代价卡（数量不限）。
    /// 地源检查（2026-10-26，advisory）：CheckLandSupport——施放费是否有足够可放地的卡支撑
    /// （红3 需 ≥3 张可产红的卡），只提示不拦保存（Ok/UnusableTag 不含）。
    /// 专一纯度（2026-11-30 定案为卡组级硬约束；2026-12-13 用户定案改 advisory）：卡组可以带，
    /// 纯度不达标时对局里专一无效——Report.DevotionWarnings 只提示，不计入 Ok/UnusableTag。
    /// </summary>
    public static class DeckCompositionValidator
    {
        public sealed class Report
        {
            public string DeckName;
            public List<string> MissingIds = new List<string>();
            /// <summary>类型×形状违规（2026-12-26 五改：生物禁一切光环/主动≤1/自动≤1、关键词属性点预算；
            /// 建筑自动或光环二选一固定1个且禁主动；奇迹1~3主动槽）。</summary>
            public List<string> ShapeErrors = new List<string>();
            /// <summary>衍生物区/槽绑定违规（P9b 2026-10-29：空槽未绑定/绑定不在区/类型不符/区超容
            /// 或重复——不过不可保存）。仅 Check(DeckData) 口径（绑定数据随 DeckData 携带）。</summary>
            public List<string> TokenErrors = new List<string>();
            /// <summary>专一纯度提示（2026-11-30 定案为卡组级硬约束；**2026-12-13 用户定案改为仅警告**——
            /// 卡组可以带，纯度不达标时对局里专一无效，不拦保存/提交）：卡组含专一卡时，只能由一种卡携带专一
            ///（不同卡即使奖励内容相同也不算同一种，同名多张可），且任何卡不得携带其他有限分支/自由分支效果。
            /// 单源 ComposerCatalog.AuditDevotion；不计入 <see cref="Ok"/>。</summary>
            public List<string> DevotionWarnings = new List<string>();
            /// <summary>含该色的册数（出牌费口径，与统计区色点行同语义）。</summary>
            public Dictionary<ManaType, int> CardsByColor = new Dictionary<ManaType, int>();
            /// <summary>该色费点合计（出牌费口径）。</summary>
            public Dictionary<ManaType, float> PipsByColor = new Dictionary<ManaType, float>();
            public int CardCount;
            /// <summary>卡组可用性（硬约束）：断链/形状/衍生物绑定任一不过即不可用。专一纯度是提示，
            /// 不参与（2026-12-13）。</summary>
            public bool Ok => MissingIds.Count == 0 && ShapeErrors.Count == 0 && TokenErrors.Count == 0;
        }

        // 展示序=CostSquaresView.DisplayOrder 同款（红蓝绿灰；白/黑席位已删 2026-10-28 P2）
        private static readonly ManaType[] DisplayOrder =
        {
            ManaType.Red, ManaType.Blue, ManaType.Green, ManaType.Gray,
        };

        /// <summary>整套卡组检测（DeckData 口径）——含 P9b 衍生物区/槽绑定（deck.tokenCardIds/
        /// tokenBindings 参与；硬约束——不过不可用/不可保存，校验单源 DeckTokenSupport.ValidateDeck）。</summary>
        public static Report Check(DeckData deck)
        {
            if (deck == null) return new Report();
            var report = Check(deck.name, deck.cardIds);
            report.TokenErrors.AddRange(DeckTokenSupport.ValidateDeck(
                deck.cardIds, deck.tokenCardIds, deck.tokenBindings));
            return report;
        }

        /// <summary>整套卡组检测：去重逐卡解析，出牌费入统计；断链/形状单列（主题违色已随
        /// 主题约束删除——2026-10-26）。deckName 仅入报告（Describe 用），不再参与判定。</summary>
        public static Report Check(string deckName, IEnumerable<string> cardIds)
        {
            var report = new Report
            {
                DeckName = deckName ?? "",
            };
            if (cardIds == null) return report;

            // 同卡多册聚合（统计按册计）
            var copiesById = new Dictionary<string, int>();
            foreach (var id in cardIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                report.CardCount++;
                copiesById.TryGetValue(id, out var n);
                copiesById[id] = n + 1;
            }

            // 解析成功的去重卡集（专一纯度审计用——按卡不按册）
            var resolved = new List<CardData>();

            foreach (var kv in copiesById)
            {
                var card = CardCatalog.GetById(kv.Key);
                if (card == null)
                {
                    report.MissingIds.Add(kv.Key);
                    continue;
                }
                resolved.Add(card);

                // 类型×形状校验（2026-10-15 深夜改版，与 CardLoader 装载校验同口径）——任何卡组都报
                foreach (var err in CheckShape(card))
                    report.ShapeErrors.Add(err);

                // 效果组合合法性（2026-11-13 定案）——代价/分支奖励不得并存，见 CheckEffectLegality
                foreach (var err in CheckEffectLegality(card))
                    report.ShapeErrors.Add(err);

                // 统计=出牌费构成（含该色册数/费点合计；灰也计入）
                if (card.Cost != null && !card.Cost.IsZero)
                {
                    foreach (var color in card.Cost.NonzeroColors())
                    {
                        float amount = card.Cost[color];
                        if (amount <= 0f) continue;
                        report.CardsByColor.TryGetValue(color, out int c);
                        report.CardsByColor[color] = c + kv.Value;
                        report.PipsByColor.TryGetValue(color, out float p);
                        report.PipsByColor[color] = p + amount * kv.Value;
                    }
                }
            }

            // 专一纯度（2026-11-30 定案；2026-12-13 改仅警告——卡组可以带，纯度不达标时对局里专一无效）：
            // 含专一卡时——只能由一种卡携带专一（不同卡即使奖励内容相同也不算同一种），且任何卡不得携带
            // 其他有限分支/自由分支效果。单源 ComposerCatalog.AuditDevotion（与对局内专一门判定、联机提交
            // 放行日志同口径）；卡级「一张卡最多 1 个专一」见 CheckEffectLegality。
            report.DevotionWarnings.AddRange(ComposerCatalog.AuditDevotion(resolved).Problems);
            return report;
        }

        /// <summary>类型×形状校验（2026-12-26 关键词系统改版，与 CardLoader 各 Shape 校验同口径）：
        /// · 生物**不可挂光环效果**；主动效果至多 1 个、自动效果至多 1 个（不含攻/守系统动作）；
        /// · 建筑**固定只有 1 个效果**——1 个自动效果或 1 个光环效果（二选一）；禁主动；
        /// · 奇迹=1~3 个主动效果、禁内嵌抉择分支（3 槽口径不变）；
        /// · 生物印刷关键词按档位属性点预算校验（KeywordThreshold.BudgetError）。
        /// 返回人读错误串（空=合规）。</summary>
        public static List<string> CheckShape(CardData card)
        {
            var errors = new List<string>();
            if (card == null) return errors;
            string name = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName;
        // 2026-12-26：不可组合原子 → 独立奇迹规则（与 CardLoader/卡牌合成保存同源 EffectEligibility.UncombinableMiracleRejectReason）
        var uncombinableReason = EffectEligibility.UncombinableMiracleRejectReason(card);
        if (uncombinableReason != null) errors.Add($"{name}：{uncombinableReason}");
        // 2026-12-26：普通奇迹速度 = 3 − 槽位；不可组合独立奇迹固定 2 速——基础速度 BaseSpeed 必须 0（非法值即拒绝）
        if (card.Supertype == Cardtype.Spell && card.Effects != null)
            foreach (var e in card.Effects)
                if (e != null && e.BaseSpeed != 0)
                    errors.Add($"{name}：奇迹效果「{e.DisplayName ?? e.Id}」BaseSpeed={e.BaseSpeed} 非法——奇迹速度=3−槽位（不可组合独立奇迹固定 2 速），基础速度必须 0");

            if (card.Supertype == Cardtype.Creature)
            {
                bool hasAura = card.ArrowDirections != HexDirection.None
                               || (card.LinkAuras != null && card.LinkAuras.Count > 0)
                               || (card.Effects != null && card.Effects.Any(EffectEligibility.IsAuraShape));
                if (hasAura)
                    errors.Add($"{name}：生物不可挂光环效果（连接/范围均不再开放）");
                int active = 0, auto = 0;
                foreach (var e in card.Effects ?? new List<CardEffectData>())
                {
                    if (e == null) continue;
                    int t = e.TriggerTiming;
                    if (t == (int)TriggerTiming.Activate_Active || t == (int)TriggerTiming.Activate_Instant
                        || t == (int)TriggerTiming.Activate_Response) active++;
                    else auto++;
                }
                if (active > 1) errors.Add($"{name}：生物主动效果至多 1 个（现 {active} 个）");
                if (auto > 1) errors.Add($"{name}：生物自动效果至多 1 个（现 {auto} 个）");
                var keywordBudget = CardCore.Attribute.KeywordThreshold.BudgetError(card);
                if (keywordBudget != null) errors.Add($"{name}：{keywordBudget}");
            }

            if (card.Supertype == Cardtype.Enchantment)
            {
                int effectCount = card.Effects?.Count ?? 0;
                bool legacyCardAura = effectCount == 0
                                      && (card.ArrowDirections != HexDirection.None
                                          || (card.LinkAuras != null && card.LinkAuras.Count > 0));
                if (effectCount != 1 && !legacyCardAura)
                    errors.Add($"{name}：建筑固定只能有 1 个自动效果或 1 个光环效果（现 {effectCount} 个）");
                foreach (var e in card.Effects ?? new List<CardEffectData>())
                {
                    int t = e?.TriggerTiming ?? -1;
                    if (t == (int)TriggerTiming.Activate_Active || t == (int)TriggerTiming.Activate_Instant
                        || t == (int)TriggerTiming.Activate_Response)
                        errors.Add($"{name}：建筑效果「{e.DisplayName ?? e.Id}」为主动效果（建筑只挂自动/光环）");
                }
            }

            if (card.Supertype == Cardtype.Spell)
            {
                int count = card.Effects?.Count ?? 0;
                if (count < 1 || count > 3)
                    errors.Add($"{name}：奇迹须挂 1~3 个主动效果（现 {count} 个）");
                if (card.Effects != null)
                {
                    foreach (var e in card.Effects)
                    {
                        int t = e?.TriggerTiming ?? -1;
                        if (t != (int)TriggerTiming.Activate_Active && t != (int)TriggerTiming.Activate_Instant)
                            errors.Add($"{name}：奇迹效果「{e.DisplayName ?? e.Id}」须为主动效果");
                        if (e?.Steps != null)
                            foreach (var s in e.Steps)
                                if (s?.choices != null && s.choices.Count > 1)
                                    errors.Add($"{name}：奇迹效果「{e.DisplayName ?? e.Id}」内嵌抉择分支（modeIndex 已被效果抉择占用）");
                    }
                }
            }
            return errors;
        }

        // ======================================== 效果组合合法性（2026-11-13 硬约束） ========================================

        /// <summary>效果组合合法性（2026-11-13 用户定案，卡组面硬约束）：同一效果上
        /// ① **代价与门奖励不能并存**——带效果级代价行（CostType.Payload）的效果不得再挂分支奖励
        ///   （有限分支 Gate/Outcome 的 then、自由分支 Engine 的 then）；与合成器「代价/有限分支/
        ///   自由分支三选一」同一口径，此处兜住绕过合成器的手作/导入数据（先例：活体炸弹曾同时挂
        ///   「消灭一个己方生物」代价与「本回合首卡 +2」门奖励）。
        /// ② **自由分支与有限分支不能叠加**——同一效果不得同时挂 Engine 与 Gate/Outcome 奖励。
        /// ③ **奖励不能再被分支强化**——奖励原子自身带 branch（then 里套 then）= 被两种分支叠加强化。
        /// 返回人读错误串（空=合规）。</summary>
        public static List<string> CheckEffectLegality(CardData card)
        {
            var errors = new List<string>();
            if (card?.Effects == null) return errors;
            string name = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName;

            foreach (var fx in card.Effects)
            {
                if (fx == null) continue;
                string fxName = string.IsNullOrEmpty(fx.DisplayName) ? (fx.Id ?? "?") : fx.DisplayName;
                bool hasCost = HasPayloadCost(fx);
                bool limited = false, free = false, nested = false;

                foreach (var st in fx.Steps ?? new List<EffectStepData>())
                {
                    if (st == null) continue;
                    if (st.kind == 0)
                    {
                        ScanBranch(st.atomic?.branch, ref limited, ref free, ref nested);
                    }
                    else if (st.kind == 1)
                    {
                        // 旧步骤形态的产出条件门（then/else 奖励）
                        if ((st.thenSteps?.Count ?? 0) > 0 || (st.elseSteps?.Count ?? 0) > 0)
                        {
                            limited = true;
                            if (HasBranchAtom(st.thenSteps) || HasBranchAtom(st.elseSteps)) nested = true;
                        }
                    }
                }
                foreach (var atom in fx.AtomicEffects ?? new List<AtomicEffectEntry>())
                    if (atom != null) ScanBranch(atom.branch, ref limited, ref free, ref nested);

                if (hasCost && (limited || free))
                    errors.Add($"{name}：效果「{fxName}」同时挂了代价与分支奖励"
                               + "（代价和门奖励不能并存——代价/有限分支/自由分支三选一）");
                if (limited && free)
                    errors.Add($"{name}：效果「{fxName}」同时挂了有限分支与自由分支奖励（自由分支和有限分支不能叠加）");
                if (nested)
                    errors.Add($"{name}：效果「{fxName}」的分支奖励里再嵌分支（不能被两种分支叠加强化）");
            }

            // 唯一分支限量（2026-11-29 定案）：一张卡最多 1 个「唯一」分支——
            // 「一个卡组只能有一张卡带有一个此分支的效果」；卡组级按卡计数，此处按分支计数兜底。
            int uniqueBranches = CardCore.ComposerCatalog.CountUniqueGateBranches(card);
            if (uniqueBranches > 1)
                errors.Add($"{name}：挂了 {uniqueBranches} 个「唯一」分支——一张卡最多 1 个"
                           + "（每卡组只允许一张卡带一个此分支的效果）");

            // 专一卡级兜底（2026-11-30 定案，卡面硬约束——镜像「唯一」先例）：一张卡最多 1 个「专一」分支。
            // 旧第二条「专一与其他分支不得混挂同一张卡」已于 2026-12-13 随专一门改口径删除——卡可以这样写，
            // 只是这种卡所在的卡组恒不纯（卡组面 DevotionWarnings 会点名），对局里它的专一无效。
            var devotionScan = CardCore.ComposerCatalog.ScanDevotion(card);
            if (devotionScan.DevotionBranches > 1)
                errors.Add($"{name}：挂了 {devotionScan.DevotionBranches} 个「专一」分支——一张卡最多 1 个");
            return errors;
        }

        /// <summary>效果级代价行里是否有实际原子（Payload 只执行不发放；空行不算代价）。</summary>
        private static bool HasPayloadCost(CardEffectData fx)
        {
            if (fx?.Costs == null) return false;
            foreach (var c in fx.Costs)
                if (c != null && c.CostType == (int)CostType.Payload && c.AllPayloads().Count > 0) return true;
            return false;
        }

        /// <summary>扫一条槽级分支载荷：settle=1/2 → 有限分支（Gate/Outcome），settle=3 → 自由分支（Engine）；
        /// 奖励原子自带 branch → 嵌套强化。</summary>
        private static void ScanBranch(BranchEntryData b, ref bool limited, ref bool free, ref bool nested)
        {
            if (BranchEntryRules.IsPhantom(b)) return; // 幽灵分支（settle=0）不算
            if (b.settle == (int)BranchSettleKind.Engine) free = true;
            else limited = true; // Gate / Outcome
            if (HasBranchAtom(b.then)) nested = true; // 奖励原子自身带分支=叠加强化
        }

        private static bool HasBranchAtom(List<AtomicEffectEntry> atoms)
        {
            if (atoms == null) return false;
            foreach (var a in atoms)
                if (a != null && !BranchEntryRules.IsPhantom(a.branch)) return true;
            return false;
        }

        // ======================================== 黑白代价覆盖（2026-10-26 硬约束） ========================================

        /// <summary>黑白代价缺口（不过=不可保存）：需该色的卡组没有任何对应补偿色的代价卡。</summary>
        public sealed class BWGap
        {
            public ManaType Color;   // 黑/白
            public string CardName;  // 首例需求卡（人读示例）
        }

        /// <summary>黑白代价覆盖检查【已退役 2026-10-28 P1】：代价只执行、不产出元素
        ///（黑白获得经济删除）——「需黑/白元素的卡须带对应补偿色代价卡」的硬约束失去基础，
        /// 恒返回空表。调用面（DeckBuilderScreen 两处）零改动；文案/显示清理归 P4。</summary>
        public static List<BWGap> CheckBWCostCoverage(IEnumerable<string> cardIds)
        {
            return new List<BWGap>();
        }

        // PayloadAtomsOf（卡的代价原子枚举）已随 CheckBWCostCoverage 退役删除（2026-10-28 P1）。

        // ======================================== 地源检查（2026-10-26） ========================================

        /// <summary>地源不足项（advisory 提示：不进 Ok/UnusableTag、不拦保存——只提示「完全没有可能释放」的卡）。</summary>
        public sealed class LandShortage
        {
            public string CardName;
            public string CardId;
            public int Copies;
            public string Surface; // 施放面（「出牌费 {费用串}」）
            public string Detail;  // 人读明细（缺哪种源/差多少）
        }

        /// <summary>单个不满足的地源条件（null=可付）。</summary>
        private sealed class LandFail
        {
            public string Detail;
        }

        /// <summary>一张卡的一个施放账单面（抉择/多效果卡=多面，任一面可付即整卡可用）。</summary>
        private sealed class CastSurface
        {
            public ElementCost Bill;
        }

        /// <summary>地源检查（2026-10-26）：卡组内是否有足够「可放地」的卡支撑每张卡的**施放**账单
        /// （如加一张红3，至少还需 3 张可产红的卡放地才能释放）。advisory——不拦保存。
        /// · 账单口径=GetCardCost 静态镜像：奇迹=卡面费+所选效果锚价（逐主动效果一面，次数坍缩×1，
        ///   SpellCastAnchor 同参）；抉择永久物=逐模式卡面费；其余=单面卡面费。费用指示物
        ///   属运行态不计；永久物主动效果的发动费不属「释放」门槛，不查。
        /// · 支付口径=地牌静态最优（支付链同源）：红/蓝/绿仅同色地牌可付、灰任意地牌可付；黑白/任意
        ///   不由地牌产出（获取=代价补偿/元素合成等结算路径，卡组面无法判定）——对应需求不判。
        /// · 供给=除手中待释放的一册外全部册数可放地（放地不限次；同卡多册可留场作地）；
        ///   锁色候选=ElementPoolSystem.GetLandColorChoices 非空。地牌槽自然上限 10 可被「成长」
        ///   无限抬高，故不设上限闸（只查卡组源的色量）。
        /// · Hall 子集校验：多色账单与多候选源卡（一卡只能锁一色）须全子集满足，防「红池蓝池各自
        ///   够、合起来不够」的漏报。
        /// 整卡全部施放面均不可付才入列（抉择/多效果卡有任一面可付=可用）。</summary>
        public static List<LandShortage> CheckLandSupport(IEnumerable<string> cardIds)
        {
            var result = new List<LandShortage>();
            if (cardIds == null) return result;

            // 同卡多册聚合（统计按册计；判定=整卡全部施放面不可付）
            var copiesById = new Dictionary<string, int>();
            foreach (var id in cardIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                copiesById.TryGetValue(id, out var n);
                copiesById[id] = n + 1;
            }

            // 源池：锁色候选非空的册才可放地。subsetPool[mask]=候选∩mask≠∅ 的册数（mask 位 0/1/2=红/蓝/绿）
            var landColors = new[] { ManaType.Red, ManaType.Blue, ManaType.Green };
            var subsetPool = new int[8];
            int landCapableTotal = 0;
            var candCache = new Dictionary<string, List<ManaType>>();
            foreach (var kv in copiesById)
            {
                var card = CardCatalog.GetById(kv.Key);
                var cands = card != null ? ElementPoolSystem.GetLandColorChoices(card) : new List<ManaType>();
                candCache[kv.Key] = cands;
                // 与入池同口径（2026-11-17 唯一判定口）：非抉择/非0费才算地牌来源
                if (cands.Count == 0 || !ElementPoolSystem.CanPlaceAsLand(card)) continue;
                landCapableTotal += kv.Value;
                int mask = 0;
                for (int i = 0; i < landColors.Length; i++)
                    if (cands.Contains(landColors[i])) mask |= 1 << i;
                for (int sub = 1; sub < 8; sub++)
                    if ((sub & mask) != 0) subsetPool[sub] += kv.Value;
            }

            foreach (var kv in copiesById)
            {
                var card = CardCatalog.GetById(kv.Key);
                if (card == null || card.IsTokenTemplate) continue; // 断链另报；衍生物模板落额外区不施放
                var surfaces = BuildCastSurfaces(card);
                if (surfaces.Count == 0) continue;

                LandShortage worst = null; // 全部面不可付才报——记录首面明细
                foreach (var surface in surfaces)
                {
                    var fail = FirstLandFail(surface.Bill, candCache[kv.Key], subsetPool, landCapableTotal);
                    if (fail == null) { worst = null; break; } // 任一面可付=整卡可用
                    if (worst == null)
                        worst = new LandShortage
                        {
                            CardName = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName,
                            CardId = card.ID,
                            Surface = "出牌费 " + FormatCost(surface.Bill),
                            Detail = fail.Detail,
                        };
                }
                if (worst != null)
                {
                    worst.Copies = kv.Value;
                    result.Add(worst);
                }
            }
            return result;
        }

        // ======================================== 费用超自动上限（advisory，2026-11-14 用户定案） ========================================

        /// <summary>费用超自动上限的卡（2026-11-14 用户定案·advisory 不拦保存）：
        /// 卡组**不带成长**（任何卡效果树含 IncreaseLandCap 原子，含步骤/子效果/分支奖励）时，
        /// 地牌上限只能靠自然曲线——自动上限=GameRules.LandCurveCap（现值 10）；施放总费超它的卡
        /// 本局付不出。带成长=整组不提示（成长可无限抬上限）。</summary>
        public sealed class CostCapGap
        {
            public string CardName;
            public int Copies;
            public int Cost;   // 施放总费（ceil，逐施放面取最小——任一模式付得起即不算打不出）
            public int Cap;    // 自动上限（LandCurveCap）
        }

        /// <summary>费用超自动上限检测（advisory；2026-11-14 用户定案）——口径：
        /// ①「带成长」= 卡组任一卡的效果树里出现 AtomicEffectType.IncreaseLandCap（步骤原子、
        ///    子效果、槽级 branch.then 都算）→ 直接返回空；
        /// ② 上限 = GameRules.LandCurveCap（不写死 10）；
        /// ③ 费用 = 各施放面的总额向上取整，取**最小面**（BuildCastSurfaces 单源，奇迹含锚价）；
        /// ④ 断链卡/衍生物模板跳过（断链另有硬约束报）。</summary>
        public static List<CostCapGap> CheckCostOverNaturalCap(IEnumerable<string> cardIds)
        {
            var result = new List<CostCapGap>();
            if (cardIds == null) return result;
            var copies = new Dictionary<string, int>();
            foreach (var id in cardIds)
            {
                if (string.IsNullOrEmpty(id)) continue;
                copies.TryGetValue(id, out var n);
                copies[id] = n + 1;
            }
            if (copies.Count == 0) return result;

            foreach (var id in copies.Keys)
            {
                var c = CardCatalog.GetById(id);
                if (c != null && HasLandGrowth(c)) return result; // 带成长=上限可抬，整组不提示
            }

            int cap = (int)CardCore.ValueSystemConfigManager.Instance.GetOrCreateConfig().GameRulesConfig.LandCurveCap;
            foreach (var kv in copies)
            {
                var card = CardCatalog.GetById(kv.Key);
                if (card == null || card.IsTokenTemplate) continue;
                int cost = MinCastTotal(card);
                if (cost <= cap) continue;
                result.Add(new CostCapGap
                {
                    CardName = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName,
                    Copies = kv.Value,
                    Cost = cost,
                    Cap = cap,
                });
            }
            return result;
        }

        /// <summary>本卡组是否带成长（含效果树的子效果/分支奖励）。</summary>
        private static bool HasLandGrowth(CardData card)
        {
            if (card?.Effects == null) return false;
            foreach (var def in CardEffectConverter.ConvertAllCached(card))
            {
                if (def?.Effects == null) continue;
                foreach (var atom in def.Effects)
                    if (ContainsAtom(atom, AtomicEffectType.IncreaseLandCap)) return true;
            }
            return false;
        }

        private static bool ContainsAtom(AtomicEffectInstance atom, AtomicEffectType type)
        {
            if (atom == null) return false;
            if (atom.Type == type) return true;
            if (atom.SubEffects != null)
                foreach (var sub in atom.SubEffects)
                    if (ContainsAtom(sub, type)) return true;
            if (atom.Branch?.Then != null)
                foreach (var reward in atom.Branch.Then)
                    if (ContainsAtom(reward, type)) return true;
            return false;
        }

        /// <summary>施放总费（多面取最小，ceil）：BuildCastSurfaces 单源。</summary>
        private static int MinCastTotal(CardData card)
        {
            var surfaces = BuildCastSurfaces(card);
            if (surfaces.Count == 0) return 0;
            int best = int.MaxValue;
            foreach (var s in surfaces)
            {
                int total = (int)Math.Ceiling((s.Bill?.Total ?? 0f) - 1e-4f);
                if (total < best) best = total;
            }
            return best == int.MaxValue ? 0 : best;
        }

        /// <summary>施放账单面枚举（GetCardCost 镜像）：奇迹=卡面费+逐主动效果锚价（施放时择一效果，
        /// 每效果一面；modeIndex 传效果序同 GetCardCost 实参）；抉择永久物=逐模式费；其余=单面卡面费。</summary>
        private static List<CastSurface> BuildCastSurfaces(CardData card)
        {
            var list = new List<CastSurface>();
            if (card.Supertype == Cardtype.Spell)
            {
                var actives = new List<EffectDefinition>();
                foreach (var def in CardEffectConverter.ConvertAllCached(card))
                    if (def != null && def.IsActivatedEffect) actives.Add(def);
                if (actives.Count == 0) // 无主动效果（形状违规另报）——退单面卡面费
                {
                    list.Add(new CastSurface { Bill = CardCostService.GetRuntimeCost(card, 0) });
                    return list;
                }
                for (int e = 0; e < actives.Count; e++)
                {
                    var bill = CardCostService.GetRuntimeCost(card, e);
                    var anchor = CostDerivationService.DeriveElementCosts(actives[e], 0);
                    if (anchor != null)
                        foreach (var color in anchor.NonzeroColors())
                            bill[color] = bill[color] + anchor[color];
                    list.Add(new CastSurface { Bill = bill });
                }
                return list;
            }
            if (CostDerivationService.HasChoiceEffect(card))
            {
                int modeCount = CostDerivationService.GetModeCount(card);
                for (int m = 0; m < modeCount; m++)
                    list.Add(new CastSurface { Bill = CardCostService.GetModeCost(card, m) });
                return list;
            }
            list.Add(new CastSurface { Bill = CardCostService.GetRuntimeCost(card, 0) });
            return list;
        }

        /// <summary>单账单的地源可付性（null=可付）：彩池按 Hall 子集（子集需求 ≤ 候选并集册数 −
        /// 待释放一册）；灰+彩合计 ≤ 可放地总册数（灰任意地可付）。黑白/任意需求地牌付不了也不判。</summary>
        private static LandFail FirstLandFail(ElementCost bill, List<ManaType> selfCands,
            int[] subsetPool, int landCapableTotal)
        {
            var b = ElementPaymentValidator.NormalizeBill(bill);
            int r = b.TryGetValue(ManaType.Red, out var rv) ? rv : 0;
            int bl = b.TryGetValue(ManaType.Blue, out var bv) ? bv : 0;
            int g = b.TryGetValue(ManaType.Green, out var gv) ? gv : 0;
            int y = b.TryGetValue(ManaType.Gray, out var yv) ? yv : 0;
            if (r == 0 && bl == 0 && g == 0 && y == 0) return null; // 无地牌可判需求（黑白/任意/零费）

            var landColors = new[] { ManaType.Red, ManaType.Blue, ManaType.Green };
            var demands = new[] { r, bl, g };
            int selfMask = 0; // 待释放一册占用的候选位（在场作地的供给要扣掉它）
            for (int i = 0; i < landColors.Length; i++)
                if (selfCands.Contains(landColors[i])) selfMask |= 1 << i;

            // 子集序：单色（红/蓝/绿）先行给最直白的「差几源」文案，再双色、后三色
            int[] subsetOrder = { 1, 2, 4, 3, 5, 6, 7 };
            foreach (int sub in subsetOrder)
            {
                int demand = 0;
                for (int i = 0; i < 3; i++)
                    if ((sub & (1 << i)) != 0) demand += demands[i];
                if (demand == 0) continue;
                int pool = subsetPool[sub] - ((selfMask & sub) != 0 ? 1 : 0);
                if (demand > pool)
                    return new LandFail { Detail = SubsetDetail(sub, landColors, demands, pool) };
            }

            int total = r + bl + g + y;
            int poolAll = landCapableTotal - (selfCands.Count > 0 ? 1 : 0);
            if (total > poolAll)
            {
                string grayPart = y > 0 ? $"（含灰{y}·任意地可付）" : "";
                return new LandFail { Detail = $"可放地的卡仅 {poolAll} 张，需 {total} 张同时供费{grayPart}" };
            }
            return null;
        }

        /// <summary>子集缺口文案：单色=「红源不足：可产红的卡仅 N 张，需 M 张」；
        /// 多色=「可产红/蓝的卡仅 N 张，需 M 张（红2+蓝2）」。</summary>
        private static string SubsetDetail(int sub, ManaType[] landColors, int[] demands, int pool)
        {
            var names = new List<string>();
            var parts = new List<string>();
            int demand = 0;
            for (int i = 0; i < 3; i++)
                if ((sub & (1 << i)) != 0)
                {
                    names.Add(ColorZh(landColors[i]));
                    parts.Add($"{ColorZh(landColors[i])}{demands[i]}");
                    demand += demands[i];
                }
            return names.Count == 1
                ? $"{names[0]}源不足：可产{names[0]}的卡仅 {pool} 张，需 {demand} 张"
                : $"可产{string.Join("/", names)}的卡仅 {pool} 张，需 {demand} 张（{string.Join("+", parts)}）";
        }

        public static string ColorZh(ManaType m)
        {
            switch (m)
            {
                case ManaType.Red: return "红";
                case ManaType.Blue: return "蓝";
                case ManaType.Green: return "绿";
                default: return "灰";
            }
        }

        /// <summary>费用串「红2+蓝0.5+灰1」（展示序红蓝绿灰）；空/全零=「0」。
        /// 2026-11-09 逐色进位：入参先 CeilBill 再拼文案（只影响显示——门槛判定已有 NormalizeBill，不动）。</summary>
        public static string FormatCost(ElementCost cost)
        {
            if (cost == null || cost.IsZero) return "0";
            cost = ElementPaymentValidator.CeilBill(cost);
            return string.Join("+", DisplayOrder
                .Where(c => cost[c] > 0f)
                .Select(c => $"{ColorZh(c)}{cost[c]:0.#}"));
        }

        /// <summary>报告单行摘要（编辑器日志/toast 共用）：名（张数）：构成统计；通过/断链形状计数。</summary>
        public static string Describe(Report report)
        {
            if (report == null) return "(空报告)";
            string stats = report.CardsByColor.Count == 0
                ? "无费用"
                : string.Join(" · ", DisplayOrder
                    .Where(report.CardsByColor.ContainsKey)
                    .Select(c => $"{ColorZh(c)} {report.CardsByColor[c]}卡/{report.PipsByColor[c]:0.#}点"));
            string devotionNote = report.DevotionWarnings.Count > 0
                ? $"（专一无效 ×{report.DevotionWarnings.Count}：{report.DevotionWarnings[0]}）"
                : "";
            string verdict = report.Ok
                ? $"√ 通过{devotionNote}"
                : $"× 断链{report.MissingIds.Count}张/形状{report.ShapeErrors.Count}项/衍生物{report.TokenErrors.Count}项{devotionNote}";
            return $"{report.DeckName}（{report.CardCount}张）：{stats}——{verdict}";
        }

        /// <summary>卡组可用性单源（2026-10-16 全局对齐定案；2026-10-26 主题违色随主题约束删除；
        /// P9b 2026-10-29 增衍生物绑定）：断链/形状违规/绑定缺失任一即不可用——卡组界面（列表标记/
        /// 保存拦截）、挑战入口（标记+开战回落）、对战入口（下拉标记+提交拦截）共用本判定。</summary>
        public static bool Usable(DeckData deck) => Check(deck).Ok;

        /// <summary>不可用标签（三入口列表/下拉共用文案）："断链2/形状1/衍生物1·不可用"；可用=""。</summary>
        public static string UnusableTag(DeckData deck)
        {
            if (deck == null) return "";
            var r = Check(deck);
            if (r.Ok) return "";
            var parts = new List<string>();
            if (r.MissingIds.Count > 0) parts.Add("断链" + r.MissingIds.Count);
            if (r.ShapeErrors.Count > 0) parts.Add("形状" + r.ShapeErrors.Count);
            if (r.TokenErrors.Count > 0) parts.Add("衍生物" + r.TokenErrors.Count);
            // 专一纯度不进不可用标签（2026-12-13 改仅警告——卡组可保存可对战，对局里专一无效）
            return string.Join("/", parts) + "·不可用";
        }
    }
}
