using Cysharp.Threading.Tasks;
using CardCore;
using CardCore.Attribute;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UInputField = TMPro.TMP_InputField;

namespace SynergyUI
{
    /// <summary>
    /// EffectComposerScreen·代价/减费规则：减费上限常量、代价门识别、代价行全价，
    /// 以及减费三选一/效果级代价/分支奖励超限三类冲突检测（保存闸与校验区共用单源）。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 减费三选一（2026-11-02 定案） ========================================

        /// <summary>代价减费上限：每条代价行全价 ≤3（2026-11-03 当日两改：先放宽回 4，同日收回 3——
        /// 寒锥/退潮/缓兵/蚀忆四张 4 点行随收回报超限，降回 ≤3 由表侧跟进）。
        /// 口径=代价行全价（逐原子 PayloadUnitGrant 求和）——抵扣色容量另有运行时钳，本闸管构筑期。
        /// 2026-11-29 用户定案（输入侧收口）：代价门里「消灭」目标数量恒 1（单原子价 3=上限）、
        /// 「造成伤害」数值上限 3——见 EffectComposerScreen.AtomRows / EffectComposerScreen.AtomEditor 对应注释。
        /// 2026-11-30 用户定案（锁侧收口）：代价域下拉按锁侧=受益方反面解析且单域锁死不可选
        ///（抽牌代价=对方牌库·对手抽牌 / 弃牌代价=己方手牌·自己弃牌）、目标域含牌库数量恒 1
        ///（隐藏区不可逐张指定）——见 EffectComposerScreen.AtomRows 对应注释。</summary>
        public const int CostDiscountCap = 3;

        /// <summary>有限分支减费区间上限（2026-11-20 迁 ComposerCatalog 单源——本处 const 别名，
        /// 装载期 CheckBranchPayload/卡合成保存闸/衍生物选卡器与 UI 共用一处口径）。</summary>
        public const int LimitedBranchFeeCap = ComposerCatalog.LimitedBranchFeeCap;

        /// <summary>自由分支减费区间上限（同上迁移——下界 0 允许零费召唤/零费奖励；
        /// 附加诅咒/祝福载荷位无上限，见 ComposerCatalog.BranchRewardCapOf）。</summary>
        public const int FreeBranchFeeCap = ComposerCatalog.FreeBranchFeeCap;

        /// <summary>branch 是否代价门载荷（settle=Gate + ComposerCatalog.CostGateId 哨兵——
        /// 2026-11-06 代价挪入有限分支：展示期合成/保存回写专用，永不落盘）。</summary>
        private static bool IsCostGate(BranchEntryData b)
            => b != null && (BranchSettleKind)b.settle == BranchSettleKind.Gate
               && b.gateId == ComposerCatalog.CostGateId;

        /// <summary>代价原子全价（单原子 PayloadUnitGrant——ConvertPayloadForDisplay 代价契约口，
        /// 转换失败回落 ConvertAtomForUI）。</summary>
        private static float CostAtomPrice(AtomicEffectEntry a)
        {
            if (a == null || string.IsNullOrEmpty(a.refId)) return 0f;
            var inst = CardEffectConverter.ConvertPayloadForDisplay(a) ?? CardEffectConverter.ConvertAtomForUI(a);
            return inst != null ? CostDerivationService.PayloadUnitGrant(inst) : 0f;
        }

        /// <summary>代价门候选（2026-11-06）：一般效果行 + 有计价色 + PayloadCostDomain 可入
        ///（p≠0·双侧域——规则本体单源 CostDerivationService.PayloadCostDomain，与
        /// CardComposerScreen.CostEligibleRow 同口径；错边单侧行天然出局）+ **与效果同色**
        ///（2026-11-06 定案：代价只能添加和效果同色的原子——异色抵扣纯空转，候选直接不列。
        /// 同日基准收口：比对效果主干色而非卡有效色——吸取 红+绿 只能从红/绿里选代价，
        /// 单绿效果不得以吸取作代价）。</summary>
        private static bool CostGateCandidate(LibPayload lp, HashSet<ManaType> effectColors)
        {
            var cfg = lp?.Cfg;
            if (cfg == null || string.IsNullOrEmpty(cfg.HashId)) return false;
            if (cfg.TableCategory != AtomicEffectTable.CategoryGeneral) return false;
            if (cfg.ManaList == null || cfg.ManaList.IsZero) return false;
            if (!CardCostService.PayloadColorAllowed(cfg.ManaList, effectColors)) return false;
            return CostDerivationService.PayloadCostDomain(cfg).eligible;
        }

        /// <summary>当前编辑效果的主干色（2026-11-06 同色定案·同日基准收口：效果色取代卡有效色）：
        /// 代价门候选过滤/落槽防御共用。枚举单源=CardCostService.TrunkColorsOfSteps（与费用推导报警
        /// PayloadColorMismatches 同一基准，勿在此复制逻辑）。</summary>
        private HashSet<ManaType> CostGateColors()
            => CardCostService.TrunkColorsOfSteps(_graph.steps);

        /// <summary>效果主干原子数（kind==0 计数——「并列添加两个效果」判定口径）。</summary>
        public static int TrunkAtomCount(CardEffectData fx)
        {
            if (fx?.Steps == null) return 0;
            int n = 0;
            foreach (var s in fx.Steps)
                if (s != null && s.kind == 0 && s.atomic != null) n++;
            return n;
        }

        /// <summary>教学五探针（2026-12-13，CreationGuideOverlay.Probe 判据 effect.atomFilled 的只读口）：
        /// 当前编辑图里的主干原子数（与 <see cref="TrunkAtomCount"/> 同口径，读的是正在组合的图）——
        /// 填进第一颗原子即成立，不等校验全过（校验未过时保存钮不出现，由步骤表的回落目标接手）。</summary>
        internal int GuideTrunkAtomCount
        {
            get
            {
                int n = 0;
                var steps = _graph?.steps;
                if (steps == null) return 0;
                foreach (var s in steps)
                    if (s != null && s.kind == 0 && s.atomic != null) n++;
                return n;
            }
        }

        /// <summary>效果是否分支形态（有限/自由——三选一的分支两形态）。</summary>
        public static bool IsBranchEffect(CardEffectData fx)
        {
            if (fx == null) return false;
            var mode = InferMode(new EffectGraphData(fx.DisplayName ?? "") { header = fx, steps = fx.Steps });
            return mode == ComposeMode.LimitedBranch || mode == ComposeMode.FreeBranch;
        }

        /// <summary>效果是否「并列添加了两个效果」（Parallel 形态且 ≥2 颗主干原子）。</summary>
        public static bool IsParallelTwoEffect(CardEffectData fx)
        {
            if (fx == null) return false;
            var mode = InferMode(new EffectGraphData(fx.DisplayName ?? "") { header = fx, steps = fx.Steps });
            return mode == ComposeMode.Parallel && TrunkAtomCount(fx) >= 2;
        }

        /// <summary>效果是否光环类（生物/结界载体的范围光环·仪典行——连接/范围双形态）。</summary>
        public static bool IsAuraEffectData(CardEffectData fx)
        {
            if (fx == null) return false;
            return IsAuraMode(InferMode(new EffectGraphData(fx.DisplayName ?? "") { header = fx, steps = fx.Steps }));
        }

        /// <summary>卡是否挂了代价（任一效果级行——2026-11-08 效果级化：卡级行已整删）。</summary>
        public static bool CardHasCost(CardData card)
        {
            if (card == null) return false;
            if (card.Effects != null)
                foreach (var fx in card.Effects)
                {
                    if (fx?.Costs == null) continue;
                    foreach (var ce in fx.Costs)
                        if (ce != null && ce.AllPayloads().Count > 0) return true;
                }
            return false;
        }

        /// <summary>代价行全价（逐原子 PayloadUnitGrant 求和——CardCostService.RowPayloadPrice 同口径，
        /// 单行版：上限 ≤<see cref="CostDiscountCap"/> 的判定数。转换走 ConvertPayloadForDisplay
        ///（代价契约口——ConvertAtomForUI 对代价条目返回 null 会漏计）。</summary>
        public static float CostRowPrice(CardCore.CostEntry row)
        {
            if (row == null) return 0f;
            float pts = 0f;
            foreach (var a in row.AllPayloads())
            {
                var inst = CardEffectConverter.ConvertPayloadForDisplay(a);
                if (inst != null) pts += CostDerivationService.PayloadUnitGrant(inst);
            }
            return pts;
        }

        /// <summary>减费三选一冲突检测（2026-11-08 代价效果级化修订·单源：卡组合保存闸/效果合成器
        /// 保存闸/CardPipelineVerifier 共用）。效果级语义（代价行挂 CardEffectData.Costs）：
        /// ④ 代价行全价 ≤3（2026-11-03 收回——当日放宽 4 作废）；①②③ 同一效果只能三选一
        ///（有限分支/自由分支/代价——带代价行的效果不得同时是分支/并列两效果/光环形态）。
        /// 返回 null=合规；非空=违规描述（卡名+效果+违规类型）。</summary>
        public static string DiscountConflictOf(CardData card)
        {
            if (card == null) return null;
            string name = string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName;
            foreach (var fx in card.Effects ?? new List<CardEffectData>())
            {
                var v = EffectCostConflictOf(fx, name);
                if (v != null) return v;
            }
            return null;
        }

        /// <summary>单效果代价冲突（2026-11-08 效果级化单源——合成器保存闸直调，卡级聚合口逐效果转发）：
        /// ④ 逐行全价 ≤3（CostRowPrice 同源）；①②③ 带代价行的效果不得同时挂普通分支/光环。
        /// 2026-11-10：有限分支第一槽 1~2 原子 + 代价门合法（保存后无分支、1~2 主干原子）——
        /// 「并列两效果不许代价」旧闸删除；正常链路天然合规，本口拦手写数据/旁路。</summary>
        public static string EffectCostConflictOf(CardEffectData fx, string cardName = null)
        {
            if (fx == null || fx.Costs == null) return null;
            string fxName = string.IsNullOrEmpty(fx.DisplayName) ? fx.Id : fx.DisplayName;
            string who = string.IsNullOrEmpty(cardName)
                ? $"效果「{fxName}」"
                : $"卡「{cardName}」效果「{fxName}」";
            bool hasCost = false;
            foreach (var row in fx.Costs)
            {
                if (row == null || row.AllPayloads().Count == 0) continue;
                hasCost = true;
                float pts = CostRowPrice(row);
                if (pts > CostDiscountCap)
                    return $"{who}：代价行减费 {pts:0.#} 点超上限（≤{CostDiscountCap}）";
            }
            if (!hasCost) return null;
            if (IsBranchEffect(fx))
                return $"{who}：已挂代价，不能再选分支——同一效果只能三选一（有限分支/自由分支/代价）";
            if (IsAuraEffectData(fx))
                return $"{who}：光环类（生物/结界载体的范围光环/连接光环/仪典行）不允许挂代价";
            return null;
        }

        /// <summary>分支奖励费值超限检测（2026-11-02 减费三选一·分支=Then 奖励费值口径）：
        /// 有限分支（Gate/Outcome）奖励费值须在 0~<see cref="LimitedBranchFeeCap"/>、
        /// 自由分支（Engine）在 0~<see cref="FreeBranchFeeCap"/>（下界=0：零费召唤/零费奖励合法；
        /// 空奖励另有未填闸）。返回 null=合规；非空=违规描述。</summary>
        public static string BranchRewardCapViolationOf(CardEffectData fx)
        {
            if (fx?.Steps == null) return null;
            string fxName = string.IsNullOrEmpty(fx.DisplayName) ? fx.Id : fx.DisplayName;
            foreach (var s in fx.Steps)
            {
                var b = s?.atomic?.branch;
                if (b?.then == null || b.then.Count == 0) continue;
                if (IsCostGate(b)) continue; // 代价门（2026-11-06）：展示期合成载荷，全价闸在槽区/DiscountConflictOf
                var insts = new List<CardCore.AtomicEffectInstance>();
                foreach (var a in b.then)
                {
                    var inst = CardEffectConverter.ConvertAtomForUI(a);
                    if (inst != null) insts.Add(inst);
                }
                if (insts.Count == 0) continue;
                float fee = CostDerivationService.RewardDerivedCost(insts);
                var settle = (BranchSettleKind)b.settle;
                if (settle == BranchSettleKind.Gate || settle == BranchSettleKind.Outcome)
                {
                    if (fee > LimitedBranchFeeCap)
                        return $"效果「{fxName}」：有限分支减费 {fee:0.#} 超区间（0~{LimitedBranchFeeCap}）";
                    if (fee < 0f)
                        return $"效果「{fxName}」：有限分支减费 {fee:0.#} 低于区间下界（0~{LimitedBranchFeeCap}）";
                }
                else if (settle == BranchSettleKind.Engine)
                {
                    if (fee > FreeBranchFeeCap)
                        return $"效果「{fxName}」：自由分支减费 {fee:0.#} 超区间（0~{FreeBranchFeeCap}）";
                    if (fee < 0f)
                        return $"效果「{fxName}」：自由分支减费 {fee:0.#} 低于区间下界（0~{FreeBranchFeeCap}）";
                }
            }
            return null;
        }
    }
}
