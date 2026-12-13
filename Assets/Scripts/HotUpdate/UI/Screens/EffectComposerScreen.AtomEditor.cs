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
    /// EffectComposerScreen·槽内编辑操作与行识别谓词：原子/奖励 editor 展开、移动与删除、平行槽/奖励落槽资格与写入、限重复校验，以及召唤衍生/变形/模拟/单目标/宣言编码行的判定。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // 槽内原子卡 / Then 奖励 editor 的展开切换（ToggleExpand / ToggleRewardExpand 及 _expandedAtoms /
        // _expandedRewards 展开态集合）已随 2026-12-09 用户定案删除：卡头不再可点展开，可编辑项常显
        //（替代口径=MakeAtomCard / MakeRewardSlot 直接激活 editor）。

        // ---- 并列槽操作 ----
        private void MoveParallel(int index, int delta)
        {
            int target = index + delta;
            if (index < 0 || index >= _graph.steps.Count || target < 0 || target >= _graph.steps.Count) return;
            (_graph.steps[index], _graph.steps[target]) = (_graph.steps[target], _graph.steps[index]);
            if (_selSlot == SelKind.Parallel && _selSlotIndex == index) _selSlotIndex = target;
            else if (_selSlot == SelKind.Parallel && _selSlotIndex == target) _selSlotIndex = index;
            RefreshSlots();
        }
        private void RemoveAtom(SelKind kind, int index)
        {
            switch (kind)
            {
                case SelKind.Parallel:
                {
                    var removed = _graph.steps[index]?.atomic;
                    var branch = removed?.branch;
                    _graph.steps.RemoveAt(index);
                    // 有限分支：删掉带分支的原子时，把门/奖励迁到新的最后原子（保持"挂最后原子"）
                    if (_mode == ComposeMode.LimitedBranch && branch != null)
                    {
                        var atoms = LimitedTrunkAtoms();
                        if (atoms.Count > 0) atoms[atoms.Count - 1].branch = branch;
                    }
                    break;
                }
                case SelKind.Reward:
                    var br = BranchOfSlot(index);
                    br?.then?.Clear();
                    break;
            }
            RefreshSlots();
            RefreshLibrary(); // 全局唯一（隐藏口径）：删除后原子回归库
        }
        // ---- 落槽资格与写入（点击替换选中槽） ----

        // 并列主干槽可落：主动位原子∪引擎主干行，且非错边（内容契约：效果区禁错边——错边只能进代价槽）；
        // 2026-12-02：并列免疫原子（位 11）只作并列槽 2——第一槽拒落。
        private bool ParallelCanDrop(object payload)
            => payload is LibPayload lp && lp.CanBeTrunk && !lp.IsWrongSideOnly
               && (!lp.IsParallelOnly || _selSlotIndex == 1);
        // 槽内 Then 奖励可落：开放奖励挂载位+非错边+可实现费用上限内（两槽定案；2026-10-09 上限口径
        // ——产出条件=条件预算，自由分支=引擎预算·无上限封顶 5）；
        // 代价门（2026-11-06）：候选口径=CostGateCandidate（一般效果行·双侧域）。
        private bool RewardCanDrop(object payload, BranchEntryData b)
        {
            if (!(payload is LibPayload lp)) return false;
            if (IsCostGate(b)) return CostGateCandidate(lp, CostGateColors());
            if (!lp.CanBeBranchReward) return false; // 2026-11-29：奖励不查错边（IsWrongSideOnly 只管主干/代价槽）
            if (b != null && IsCurseEngine((BranchEngineKind)b.engine)) return true; // 原子载荷无 6 费帽
            if (b != null && ComposerCatalog.IsAtomOnlyEngine((BranchEngineKind)b.engine))
                return EngineRewardWithinCap(lp.Entry(), b);
            if (_mode == ComposeMode.LimitedBranch)
                return RewardColorAllowed(lp, CostGateColors())
                       && RewardWithinFilterCap(lp.Entry(), RewardCapOf(b));
            return RewardWithinFilterCap(lp.Entry(), RewardCapOf(b));
        }
        /// <summary>槽内 Then 奖励落槽（两槽定案）：写入该槽 branch.then（单奖励槽）。
        /// 2026-10-06 定案：非自由主干奖励参数按预算自动生成不可控（editor 恒隐藏）；
        /// 自由主干（引擎）/代价门=手控参数（editor 常显——2026-12-09 展开逻辑移除，无「落槽即展开」一说）。
        /// 参数归一在 MakeRewardSlot 渲染期 AutoFitRewardParams 统一执行。
        /// 代价门（2026-11-06）：条目按代价域收窄锁侧（PayloadCostDomain——同 FillPayloadCost 口径），
        /// 落槽即可手控参数（value 可编·超3回退），不经 AutoFit。</summary>
        private void DropBranchReward(LibPayload lp, int slotIndex)
        {
            var b = BranchOfSlot(slotIndex);
            if (b == null) return;
            var entry = EntryForEffectSlot(lp);
            bool free = (BranchSettleKind)b.settle == BranchSettleKind.Engine;
            bool costGate = IsCostGate(b);
            if (costGate)
            {
                // 2026-11-06 同色定案（同日基准收口=效果主干色）：落槽防御（候选已过滤，旁路/旧数据兜底）——异色代价拒收
                if (!CostGateCandidate(lp, CostGateColors()))
                {
                    var colors = CostGateColors();
                    ShowToast("代价只能添加与效果同色的原子（当前效果色："
                              + (colors.Count == 0 ? "无彩" : string.Join("/", colors.Select(ManaTypeNames.ZhNameOf))) + "）");
                    return;
                }
                var (lockedAxis, _) = CostDerivationService.PayloadCostDomain(lp.Cfg);
                if (lockedAxis != null) entry.domain = lockedAxis.Zh; // 2.5b：锁侧写 domain（p<0 锁己方·p>0 锁对方）
            }
            b.then = new List<AtomicEffectEntry> { entry };
            // 前 6 引擎=原子单通道：清掉任何残留效果引用（旧数据/切引擎）
            if (free && ComposerCatalog.IsAtomOnlyEngine((BranchEngineKind)b.engine)) b.effectId = null;
            _selSlot = SelKind.Reward;
            _selRewardSlot = slotIndex;
            RefreshSlots();
        }
        // ---- 全局唯一规则（2026-10-09 定案·隐藏口径）+ 衍生物行 ----

        /// <summary>组合内限重复行已用 refId 集（主干槽+Then 奖励——与 DuplicateAtomError 同口径）。
        /// 2026-10-19 放开定案后仅引擎主干/仪典行（ComposerCatalog.DuplicateRestricted）用过即隐
        /// （不拒绝），换掉/删除后随 RefreshLibrary 回归；其余行可重复不隐藏。</summary>
        private HashSet<string> RestrictedUsedRefIds()
        {
            var set = new HashSet<string>();
            void Add(string refId)
            {
                if (string.IsNullOrEmpty(refId)) return;
                if (ComposerCatalog.DuplicateRestricted(AtomicEffectTable.GetByHashId(refId))) set.Add(refId);
            }
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                Add(s.atomic.refId);
                foreach (var r in s.atomic.branch?.then ?? new List<AtomicEffectEntry>())
                    if (r != null) Add(r.refId);
            }
            return set;
        }
        /// <summary>校验区口径的限重复检查（null=合规）：库隐藏口径下正常组合不会产生重复
        /// ——本区仅拦载入的旧数据/旁路落位（报错时保存禁用，删其一即解）。
        /// 2026-10-19 放开定案：仅引擎主干/仪典行限重复，其余行可重复。</summary>
        private string DuplicateAtomError()
        {
            var seen = new HashSet<string>();
            string dupName = null;
            void Check(AtomicEffectEntry a)
            {
                if (a == null || !string.IsNullOrEmpty(dupName) || string.IsNullOrEmpty(a.refId)) return;
                if (!ComposerCatalog.DuplicateRestricted(AtomicEffectTable.GetByHashId(a.refId))) return;
                if (!seen.Add(a.refId))
                    dupName = AtomicEffectTable.GetByHashId(a.refId)?.DisplayName ?? a.refId;
            }
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                Check(s.atomic);
                foreach (var r in s.atomic.branch?.then ?? new List<AtomicEffectEntry>()) Check(r);
            }
            return dupName == null ? null
                : $"重复效果「{dupName}」——引擎主干/仪典在一个组合中只能出现一次（并列槽与奖励均计入）";
        }
        private static bool IsSummonTokenEntry(AtomicEffectEntry a)
            => AtomicEffectTable.GetByHashId(a?.refId)?.EnumName == nameof(AtomicEffectType.SummonToken);
        /// <summary>变形原子（原变形赋予，2026-10-30 用户改名）：与召唤衍生物共用「引用卡ID」输入行
        ///（2026-10-30 起效果组合期不再填——卡组构筑期绑定，行隐藏）。</summary>
        private static bool IsGrantMorphEntry(AtomicEffectEntry a)
            => AtomicEffectTable.GetByHashId(a?.refId)?.EnumName == nameof(AtomicEffectType.GrantMorph);
        /// <summary>模拟原子（原临摹，2026-10-30 用户改名·挪入自由分支）：目标数量固定 1——数量档禁改。</summary>
        private static bool IsImitateEntry(AtomicEffectEntry a)
            => AtomicEffectTable.GetByHashId(a?.refId)?.EnumName == nameof(AtomicEffectType.Morph);
        /// <summary>域内单目标行（2026-11-15 用户定案）：行模板不含 {target} 的域行——默认从目标域取
        /// 1 个目标，数量档钉 1（禁用 2/3/全部/动态；张数由 value 表达，再乘数量档=重复收费）。
        /// 与转换器 count 收口、计价 QuantityFactor 同判（单源=AtomicEffectConfig.IsSingleTargetRow）。</summary>
        private static bool IsSingleTargetRow(AtomicEffectEntry a)
            => AtomicEffectTable.GetByHashId(a?.refId)?.IsSingleTargetRow == true;
        /// <summary>宣言编码行（2026-10-29 阶段3c 信息轴；2026-10-30 族改版后四行共用——
        /// 箭头宣言退役；2026-10-31 窃取入伙=五行）：derivative 输入行写 str（"维度:值"，
        /// ProphecyDimension 编码；输入域按行分化，见 DeclarationStrDomainHint）。</summary>
        private static bool IsDeclarationStrEntry(AtomicEffectEntry a)
        {
            var name = AtomicEffectTable.GetByHashId(a?.refId)?.EnumName;
            return name == nameof(AtomicEffectType.DeclareHand)
                   || name == nameof(AtomicEffectType.DeclareDeck)
                   || name == nameof(AtomicEffectType.DeclareDeckTop)
                   || name == nameof(AtomicEffectType.ProphecyNextCard)
                   || name == nameof(AtomicEffectType.RevealByDimension);
        }
        /// <summary>宣言编码输入域提示（2026-10-30 族改版：按行分化——强夺/窃取只收卡名、
        /// 预言两行只收类别（2026-11-02 押注行同收紧）、筛选展示维度全量）。</summary>
        private static string DeclarationStrDomainHint(AtomicEffectEntry a)
        {
            var name = AtomicEffectTable.GetByHashId(a?.refId)?.EnumName;
            if (name == nameof(AtomicEffectType.DeclareHand))
                return "宣言编码：Name:卡名（如 Name:青眼白龙——强夺宣言卡名，从对手手牌获得该卡；"
                       + "运行时只收卡名档，其他编码作未命中）";
            if (name == nameof(AtomicEffectType.DeclareDeck))
                return "宣言编码：Name:卡名（如 Name:青眼白龙——窃取宣言卡名，从对手牌库获得该卡；"
                       + "运行时只收卡名档，其他编码作未命中）";
            if (name == nameof(AtomicEffectType.DeclareDeckTop))
                return "宣言编码：Type:Creature / Type:Spell / Type:Enchantment（3 选 1——隐秘宣言类别，"
                       + "对手下回合首张同类卡发动无效；运行时只收类别档）";
            if (name == nameof(AtomicEffectType.ProphecyNextCard))
                return "宣言编码：Type:Creature / Type:Spell / Type:Enchantment（3 选 1——押注对手下回合"
                       + "首张出牌类别，命中触发奖励·预算 3；运行时只收类别档，战斗期弹类别三选一）";
            return "宣言编码（维度:值）：Type:Creature|Spell|Enchantment / Name:卡名 / Color:Red|Blue|Green|Gray / "
                   + "CostParity:Odd|Even / CostExact:0-7（筛选展示维度——运行时按档两段反问）";
        }
    }
}
