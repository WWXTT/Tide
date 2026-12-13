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
    /// EffectComposerScreen·分支奖励规则：分支预算、奖励可实现费用上限/筛选上限/同色过滤、引擎奖励过滤。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ---- 分支载荷工具（2026-10-05 两槽定案；2026-10-23 五分类：分支恒挂首主干） ----

        private BranchEntryData BranchOfSlot(int slotIndex)
        {
            // 2026-11-10：有限分支的门/奖励恒挂"最后一个主干原子"（第一槽可 1~2 原子）；
            // 其余形态仍按槽位索引取。
            if (_mode == ComposeMode.LimitedBranch) return LimitedBranchAtom()?.branch;
            var steps = _graph.steps ?? new List<EffectStepData>();
            if (slotIndex < 0 || slotIndex >= steps.Count) return null;
            var s = steps[slotIndex];
            return s?.kind == 0 ? s.atomic?.branch : null;
        }

        /// <summary>分支奖励预算（两槽定案）：Gate=门预算（表 Budget 列——SituationGates/BuildGatePremium 同源）；
        /// Outcome=产出条件预算；Engine=引擎预算（2026-10-09 自平衡统一：全引擎 -1 无上限——门槛与预算同源于 Then 锚价推导）。</summary>
        private static int BranchBudget(BranchEntryData b)
        {
            if (b == null) return -1;
            switch ((BranchSettleKind)b.settle)
            {
                case BranchSettleKind.Gate:
                    var gate = GateSpecOf(b.gateId);
                    return gate != null ? ComposerCatalog.GateBudget(gate) : -1;
                case BranchSettleKind.Outcome:
                    var oc = ComposerCatalog.OutcomeConditions.FirstOrDefault(g => g.Id == b.outcomeId);
                    return oc != null ? ComposerCatalog.GateBudget(oc) : -1;
                case BranchSettleKind.Engine:
                    return ComposerCatalog.EngineRewardBudget((BranchEngineKind)b.engine, b.engineParam);
                default:
                    return -1;
            }
        }

        /// <summary>奖励可实现费用上限（2026-10-09 定案·四口共用；2026-11-02 减费三选一改版；
        /// 2026-11-20 口径迁 CardCore 单源 ComposerCatalog.BranchRewardCapOf——装载期/卡合成保存/
        /// 衍生物选卡器与 UI 共用一处）：
        /// 有限分支=门预算（表 Budget 列 1/2；唯一（原命运一抽，2026-11-29 改名）=3）钳全局上界 1~3；
        /// 产出条件=条件预算（恒 2）同钳；自由分支=引擎分支恒 6（原 5 同批放宽一档——引擎预算全 -1，
        /// 玩家在 1-6 费区间自由调奖励、门槛随计费推导）
        /// ——库展示、落槽校验、槽区保存校验（超限禁存）与费用预览分支段共用一口。
        /// 单源对诅咒载荷位返回 -1（无上限），本口为旧口径兼容回落 6——诅咒位本就不经本口
        ///（RewardCanDrop/CurrentSlotPredicate 早退无帽），此处回落仅防御。</summary>
        private static int RewardFilterCap(BranchEntryData b)
        {
            int cap = ComposerCatalog.BranchRewardCapOf(b);
            return cap >= 0 ? cap : FreeBranchFeeCap;
        }

        /// <summary>预言族奖励预算覆盖（2026-11-02 押注行收紧定案）：预言分支（ProphecyHit/Miss·Outcome）
        /// 的 Then 锚价上限=预言押注行（ProphecyNextCard）的表行 Budget（现值 3——类别三选一押注；
        /// 2026-10-29 旧口径「类别 ≤1、卡名 ≤3」随卡名档退役作废）；无押注行的手写数据按 1
        /// 收口。其余分支照旧 RewardFilterCap。</summary>
        private int RewardCapOf(BranchEntryData b)
        {
            int cap = RewardFilterCap(b);
            if (b == null || (BranchSettleKind)b.settle != BranchSettleKind.Outcome
                || (b.outcomeId != "ProphecyHit" && b.outcomeId != "ProphecyMiss"))
                return cap;
            if (_graph?.steps != null)
                foreach (var s in _graph.steps)
                {
                    if (s?.kind != 0 || s.atomic == null) continue;
                    var cfg = AtomicEffectTable.GetByHashId(s.atomic.refId);
                    if (cfg?.EnumName != nameof(AtomicEffectType.ProphecyNextCard)) continue;
                    return cfg.Budget > 0 ? cfg.Budget : 3;
                }
            return 1;
        }

        /// <summary>奖励原子是否过筛选上限（value=1 锚价口径=库行费用方格同源；转换失败=不过）。
        /// 2026-10-06 修正：推导价与表价（ManaList=行方格展示价）取大比对——检索行宣言名空时推导价
        /// 落单维度档 1 而表价 3（ExactCard 档），旧口径曾致 3 费行漏进 ≤2 的门预算筛选
        /// （库展示与落槽校验共用本口，一并修复）。</summary>
        private static bool RewardWithinFilterCap(AtomicEffectEntry entry, int cap)
        {
            var inst = CardEffectConverter.ConvertAtomForUI(entry);
            if (inst == null) return false;
            float derived = CostDerivationService.RewardDerivedCost(new List<AtomicEffectInstance> { inst });
            float declared = AtomicEffectTable.GetByHashId(entry?.refId)?.TotalUnitCost ?? 0f;
            return Mathf.Max(derived, declared) <= cap;
        }

        /// <summary>有限分支第二槽同色过滤（2026-11-10）：无色/纯灰原子放行；有彩原子须落在
        /// 第一槽颜色并集内（与代价同色口径同源）。</summary>
        private static bool RewardColorAllowed(LibPayload lp, HashSet<ManaType> colors)
        {
            var mana = lp?.Cfg?.ManaList;
            if (mana == null) return true; // 零费/无表价行=无色
            bool hasColor = false;
            foreach (var c in mana.NonzeroColors())
                if (c != ManaType.Gray && c != ManaType.Any && mana[c] > 0f) { hasColor = true; break; }
            if (!hasColor) return true;
            return CardCostService.PayloadColorAllowed(mana, colors);
        }

        /// <summary>自由分支前 6 引擎奖励过滤（2026-11-10）：原子费 × 宿主效果头时机系数 ≤6。
        /// 表价也按同一系数放大后取大值，防「推导价≤6 但表价过 6」漏进。</summary>
        private bool EngineRewardWithinCap(AtomicEffectEntry entry, BranchEntryData b)
        {
            if (b == null || !ComposerCatalog.IsAtomOnlyEngine((BranchEngineKind)b.engine)) return false;
            var inst = CardEffectConverter.ConvertAtomForUI(entry);
            if (inst == null) return false;
            var timing = (TriggerTiming)(_graph?.header?.TriggerTiming ?? (int)TriggerTiming.Activate_Active);
            var insts = new List<AtomicEffectInstance> { inst };
            float derived = CostDerivationService.RewardDerivedCost(insts); // 引擎奖励不乘时机系数
            float declared = AtomicEffectTable.GetByHashId(entry?.refId)?.TotalUnitCost ?? 0f;
            if (Mathf.Max(derived, declared) > FreeBranchFeeCap) return false;
            int engineCap = ComposerCatalog.EngineThresholdCap((BranchEngineKind)b.engine);
            if (engineCap > 0 && CostDerivationService.EngineRewardThreshold(insts, timing) > engineCap)
                return false;
            return true;
        }

        /// <summary>原子引用 → 枚举（行缺失回退 DealDamage——门行兜底口径同旧）。</summary>
        private static AtomicEffectType ResolveType(AtomicEffectEntry a)
        {
            var row = AtomicEffectTable.GetByHashId(a?.refId);
            return row != null && Enum.TryParse<AtomicEffectType>(row.EnumName, out var t)
                ? t : AtomicEffectType.DealDamage;
        }
    }
}
