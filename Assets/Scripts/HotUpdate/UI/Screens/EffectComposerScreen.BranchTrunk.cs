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
    /// EffectComposerScreen·门槛/有限分支主干：门槛行点击写入局面门、有限分支第一槽落子与门槛卡装配。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 门槛卡与分支主干（2026-10-23 五分类） ========================================

        /// <summary>分支形态主干落槽（自由=引擎行自动挂 Engine 载荷；有限=普通原子、保留既有门槛/奖励载荷
        /// ——门槛与奖励属效果不属原子，换主干原子不丢）。落位后选中停在主干槽。</summary>
        private void ReplaceBranchTrunk(AtomicEffectEntry entry, bool keepBranch)
        {
            _graph.steps ??= new List<EffectStepData>();
            var old = _graph.steps.Count > 0 && _graph.steps[0].kind == 0 ? _graph.steps[0].atomic : null;
            if (keepBranch && old?.branch != null) entry.branch = old.branch;
            _graph.steps.Clear();
            _graph.steps.Add(new EffectStepData { kind = 0, atomic = entry });
            _selSlot = SelKind.Parallel;
            _selSlotIndex = 0;
            RefreshSlots();
        }

        /// <summary>有限分支主干原子列表（2026-11-10：第一槽 1~2 个内联原子；超过 2 截断）。</summary>
        private List<AtomicEffectEntry> LimitedTrunkAtoms()
            => (_graph?.steps ?? new List<EffectStepData>())
                .Where(s => s != null && s.kind == 0 && s.atomic != null)
                .Select(s => s.atomic).Take(2).ToList();

        /// <summary>有限分支门/奖励的挂载原子：优先带真实分支的原子（新数据=最后一个原子），
        /// 否则回落最后一个主干原子（空组合=null）。</summary>
        private AtomicEffectEntry LimitedBranchAtom()
        {
            var atoms = LimitedTrunkAtoms();
            for (int i = atoms.Count - 1; i >= 0; i--)
                if (atoms[i].branch != null && !BranchEntryRules.IsPhantom(atoms[i].branch))
                    return atoms[i];
            return atoms.Count > 0 ? atoms[atoms.Count - 1] : null;
        }

        /// <summary>有限分支第一槽落子（2026-11-10：索引 0/1，最多 2 原子）。落第二原子时把门/奖励
        /// 分支从旧最后原子迁到新原子；换第一原子时分支留在最后原子。</summary>
        private void ReplaceLimitedTrunk(AtomicEffectEntry entry, int slotIndex, bool keepBranch)
        {
            _graph.steps ??= new List<EffectStepData>();
            var trunks = _graph.steps.Where(s => s != null && s.kind == 0 && s.atomic != null).ToList();
            int idx = Mathf.Clamp(slotIndex, 0, 1);
            var oldLast = trunks.Count > 0 ? trunks[trunks.Count - 1].atomic : null;
            var branch = keepBranch ? oldLast?.branch : null;
            if (branch != null && BranchEntryRules.IsPhantom(branch)) branch = null;

            if (idx < trunks.Count)
                trunks[idx].atomic = entry;
            else
                _graph.steps.Add(new EffectStepData { kind = 0, atomic = entry });

            // 分支恒挂"最后一个主干原子"：先把所有真实分支摘掉，再挂到新的最后原子
            foreach (var s in _graph.steps)
                if (s?.kind == 0 && s.atomic != null && s.atomic != entry) s.atomic.branch = null;
            var atoms = LimitedTrunkAtoms();
            if (atoms.Count > 0 && branch != null) atoms[atoms.Count - 1].branch = branch;
            _selSlot = SelKind.Parallel;
            _selSlotIndex = atoms.Count - 1;
            RefreshSlots();
        }

        /// <summary>右栏门槛行点击 → 写入 branch{settle=Gate, gateId, then=原奖励保留}——
        /// 历史 Outcome 载荷被整体换成 Gate（产出条件不再新建，2026-10-23 裁定）；
        /// 写入后选中自动切奖励块（下一步必是填奖励），右栏随 RefreshLibrary 切奖励候选。</summary>
        private void ApplySituationGate(ComposerCatalog.GateSpec gate)
        {
            var atom = LimitedBranchAtom() ?? FirstKind0Atom();
            if (atom == null) { ShowToast("先到右侧选一颗主干原子——门槛挂在主干上"); return; }
            var b = atom.branch ?? new BranchEntryData();
            b.then ??= new List<AtomicEffectEntry>();
            b.settle = (int)BranchSettleKind.Gate;
            b.gateId = gate.Id;
            b.outcomeId = null;
            b.engine = 0; b.engineParam = 0; b.condParam = 0; b.condStr = null;
            atom.branch = b;
            _selSlot = SelKind.Reward; // 门槛已选——下一步必是填奖励
            _selRewardSlot = 0;
            RefreshSlots();
            RefreshLibrary();
            ShowToast(gate.Id == ComposerCatalog.CostGateId
                ? "代价门已选——到右侧挑一个代价原子（一般效果行·双侧域·与效果同色，减免 ≤3）"
                : "门槛已选——到右侧挑一个奖励原子");
        }

        /// <summary>门槛卡（2026-10-23 五分类·有限分支；2026-10-30 预制体化）：tpl-slot 内烘焙
        /// gate-card（head/text + des），克隆 aura-card 退役——代码只填字接线，不建结构。
        /// 空态=引导点选；已选=◈ 名【奖励B】；历史 Outcome 载荷只读展示「产出条件（旧版）」。
        /// 点卡=选中门槛（右栏切 11 条门槛列表）；换选门槛即整条覆盖（prefab 未烘 del——清空口不提供）。
        /// 选中态=焦点底色（与原子槽/奖励块同款）。</summary>
        private void MakeGateCard(RectTransform slot, AtomicEffectEntry atom)
        {
            var card = slot.Find("gate-card") as RectTransform;
            if (card == null)
            {
                Debug.LogError("[EffectComposer] tpl-slot 缺 gate-card 门槛卡——检查 EffectUI.prefab");
                return;
            }
            card.gameObject.SetActive(true);

            var b = atom?.branch;
            bool phantom = b == null || BranchEntryRules.IsPhantom(b);
            bool legacyOutcome = !phantom && (BranchSettleKind)b.settle == BranchSettleKind.Outcome;
            var gate = !phantom && (BranchSettleKind)b.settle == BranchSettleKind.Gate ? GateSpecOf(b.gateId) : null;
            bool costGate = !phantom && IsCostGate(b); // 代价门（2026-11-06）：第二槽=代价原子

            var text = UiKit.FindDeep(card, "text")?.GetComponent<TMP_Text>();
            if (text == null) Debug.LogError("[EffectComposer] gate-card 缺 text 摘要文本——门槛卡不可显；检查 EffectUI.prefab");
            else
            {
                text.text = gate != null
                    ? costGate
                        ? $"◈ {gate.DisplayName}【减免≤{CostDiscountCap}】"
                        : $"◈ {gate.DisplayName}【奖励{ComposerCatalog.GateBudget(gate)}】"
                    : legacyOutcome
                        ? $"产出条件（旧版）：{ComposerCatalog.OutcomeConditions.FirstOrDefault(g => g.Id == b.outcomeId)?.DisplayName ?? b.outcomeId}"
                        : "门槛：未选——点击本卡后在右侧选择有限分支";
                UiKit.Size(text, fw: 1f);
            }
            var des = UiKit.FindDeep(card, "des")?.GetComponent<TMP_Text>();
            if (des == null) Debug.LogError("[EffectComposer] gate-card 缺 des 参数文本——门槛卡不可显；检查 EffectUI.prefab");
            else
            {
                des.text = costGate
                    ? "支付代价：使用时强制发动下方代价原子——减免等值费用（全价≤3；消灭只允许 1 个目标、"
                      + "造成伤害数值≤3；抵扣只作用该原子可产出色的卡费；保存回写卡级代价行）"
                    : "有限分支：达标发放下方奖励，不达标不奖励也不惩罚（奖励免费）";
                UiKit.Size(des, fw: 1f);
            }

            // 点卡=选中门槛（右栏切门槛列表）——整个卡区都可点：卡根+标题行双路接线
            //（prefab head 烘焙了自带 Button 会吃掉点击不冒泡到卡根——2026-10-23 用户反馈修正）
            void SelectGate()
            {
                if (LimitedBranchAtom() == null) { ShowToast("先选主干原子——门槛挂在主干上"); return; }
                SelectSlot(SelKind.Gate, 0);
            }
            var img = card.GetComponent<Image>();
            var btn = card.gameObject.GetComponent<Button>();
            if (btn == null)
            {
                btn = card.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.targetGraphic = img;
            }
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(SelectGate);
            var head = UiKit.FindDeep(card, "head");
            if (head != null)
            {
                foreach (var headBtn in head.GetComponents<Button>())
                {
                    headBtn.transition = Selectable.Transition.None;
                    headBtn.onClick.RemoveAllListeners();
                    headBtn.onClick.AddListener(SelectGate);
                }
            }
            UiKit.Described(btn,
                "门槛：当前局面达标时发放下方 Then 奖励——点击本卡任意位置后到右侧点选一条局面门槛（11 条，表驱动）");
            if (_selSlot == SelKind.Gate && img != null)
            {
                img.enabled = true;
                img.color = new Color(70f / 255f, 110f / 255f, 170f / 255f, 0.32f); // 焦点态底（与槽/奖励块同款）
            }

            // 校验：门槛未选（主干空由主干区报——此处只管有主干没门槛）
            _slotZones.Add(MakeZone(card, () =>
            {
                var a = LimitedBranchAtom();
                if (a == null) return null;
                return a.branch == null || BranchEntryRules.IsPhantom(a.branch)
                    ? "门槛未选——点击门槛卡后到右侧选择有限分支" : null;
            }));
        }

        /// <summary>gateId → 目录项（局面门）。</summary>
        private static ComposerCatalog.GateSpec GateSpecOf(string gateId)
            => ComposerCatalog.SituationGates.FirstOrDefault(g => g.Id == gateId);
    }
}
