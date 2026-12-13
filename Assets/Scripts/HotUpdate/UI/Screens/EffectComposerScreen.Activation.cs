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
    /// EffectComposerScreen·发动方式：发动下拉构建、切换回调、动态数量归一、发动/设置行显隐同步与发动条下拉绑定。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        private void BuildActivationDropdown()
        {
            _activationDropdown?.SetOptions(ActivationChoices.Select(c => c.label).ToList(), ActivationIndex(_graph.header.ActivationType));
            SyncActivationVisibility();
            _activationDropdown?.Describe(
                "发动方式：自动=条件满足时弹窗问你要不要发动（可以不发动）；强制=条件满足就发动，不能拒绝；主动=你手动发动。",
                idx => idx >= 0 && idx < ActivationChoices.Length && ActivationChoices[idx].value == (int)EffectActivationType.Mandatory
                    ? "强制：触发时机一到就自动发动，不会问你、也不能拒绝（旧「自动」的效果都是这一档）。"
                    : idx >= 0 && idx < ActivationChoices.Length && ActivationChoices[idx].value == (int)EffectActivationType.Voluntary
                        ? "主动：由你手动发动——发动时才支付费用并横置这张卡。"
                        : "自动：触发时机一到，游戏弹窗问你「发不发动」；选不发动就跳过这次触发，什么时候问由「触发时机」决定，不比拼速度。");
            if (_activationDropdown != null)
            {
                // 同 OnTimingChanged：具名处理 + 先退订再挂（每次进屏执行，防处理函数累加）
                _activationDropdown.Changed -= OnActivationChanged;
                _activationDropdown.Changed += OnActivationChanged;
            }
        }

        /// <summary>发动方式下拉变更：宿主形状闸/主干钉/法术主动钉的非法选择弹回不改值；合法选择写回并
        /// 重绑动态数量档与顶栏计价。</summary>
        private void OnActivationChanged(int idx, string _)
        {
            if (idx >= 0 && idx < ActivationChoices.Length)
            {
                // 宿主形状闸（2026-10-15 深夜改版）：法术只挂主动、结界禁主动——非法选择弹回不改值
                var pick = ActivationChoices[idx];
                // 主干发动方式钉（2026-11-08 规则地基；2026-12-13 三值恢复后其余引擎行钉强制）：
                // 四类主动行仅主动、其余引擎行仅强制——非法选择弹回
                var pin = EngineActivationPin();
                if (pin != null && pick.value != (int)pin.Value)
                {
                    ShowToast(pin.Value == EffectActivationType.Voluntary
                        ? "该主干仅主动（附加诅咒/附加祝福=主动效果）"
                        : "该引擎仅强制（评估口内生于引擎事件——不接受询问/拒绝）");
                    SyncActivationVisibility(); // 弹回当前合法值
                    return;
                }
                if (HostForbidsVoluntary && pick.value == (int)EffectActivationType.Voluntary)
                {
                    ShowToast("结界禁主动效果——只挂自动/强制/光环（2026-12-03 用户确认）");
                    SyncActivationVisibility();
                    return;
                }
                if (HostRequiresVoluntary && pick.value != (int)EffectActivationType.Voluntary)
                {
                    ShowToast("法术只挂主动效果（施放时弹窗抉择其一）");
                    SyncActivationVisibility();
                    return;
                }
                _graph.header.ActivationType = pick.value;
                NormalizeDynamicCountsForActivation(); // 切离主动：动态数量收 1（结算会再兜底）
            }
            SyncActivationVisibility();
            RefreshSlots(); // 动态数量档随主动/自动切换重绑（dd-num 选项面）
            RefreshName();
        }

        /// <summary>动态数量仅主动效果可用（2026-11-14）：发动方式切离主动（自动/强制）时，
        /// 把主干原子的 count=-3 收为 1 并提示——防 UI 显示动态但保存/装载被归一的口径分裂。</summary>
        private void NormalizeDynamicCountsForActivation()
        {
            if (_graph?.header == null
                || _graph.header.ActivationType == (int)EffectActivationType.Voluntary) return;
            int cleared = 0;
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                if (s.atomic.count == AtomicEffectInstance.DynamicTargetCount)
                {
                    s.atomic.count = 1;
                    cleared++;
                }
            }
            if (cleared > 0)
                ShowToast($"动态数量仅主动效果可用——已把 {cleared} 个原子收为 1 个目标");
        }

        /// <summary>宿主形状谓词（2026-12-03 用户确认；2026-12-13 三值恢复后措辞更新）：
        /// 结界仍禁主动（只挂自动/强制/光环）；法术只挂主动（1~3 个，施放时弹窗抉择其一）。
        /// 效果库模式（无宿主）三态全开。</summary>
        private bool HostForbidsVoluntary
            => _editingCard != null && _editingCard.Supertype == Cardtype.Enchantment;

        private bool HostRequiresVoluntary
            => _editingCard != null && _editingCard.Supertype == Cardtype.Spell;

        /// <summary>宿主禁挂**当前光环形态**（2026-10-15 改版；2026-12-03 生物开放范围光环）：
        /// 法术禁一切光环（只挂主动效果）；生物只禁连接光环——范围光环形态可挂。
        /// 连接光环仍为结界专属（载体需箭头/条目，生物无连接位）。</summary>
        private bool HostBlocksAura
            => _editingCard != null
               && (_editingCard.Supertype == Cardtype.Spell
                   || (_editingCard.Supertype == Cardtype.Creature && _mode != ComposeMode.RangeAura));

        /// <summary>发动方式/时机的可见性与档位锁定（2026-10-05 两槽定案；2026-12-13 三值恢复）：
        /// 并列=自动/强制/主动三态全开（主动档时机钉 Activate_*、离开回落 OnPlay——2026-10-02 定案不变；
        /// 分支钉档已删——分支时机由槽级 branch 载荷承载，不再锁效果头）；
        /// 光环=无时机/方式（载体入场即生效，离场/被无效即失效）——时机钉 OnPlay、隐藏两下拉，
        /// 发动方式记强制（0=无询问；不落盘为可选语义）。</summary>
        private void SyncActivationVisibility()
        {
            if (_timingRow == null && _activationDropdown == null) return;
            bool aura = IsAuraMode(_mode);
            var h = _graph.header;

            // 宿主形状归一（2026-12-03 用户确认——载入旧数据/切换宿主时兜底）：
            // 结界禁主动（钉回强制）；法术只挂主动（钉 Voluntary+Activate_*）。
            if (!aura)
            {
                if (HostForbidsVoluntary && h.ActivationType == (int)EffectActivationType.Voluntary)
                    h.ActivationType = (int)EffectActivationType.Mandatory;
                if (HostRequiresVoluntary && h.ActivationType != (int)EffectActivationType.Voluntary)
                    h.ActivationType = (int)EffectActivationType.Voluntary;
            }

            if (aura)
            {
                h.ActivationType = (int)EffectActivationType.Mandatory; // 光环=入场生效，无发动方式
                _activationDropdown?.SetIndex(0);
                h.TriggerTiming = (int)TriggerTiming.OnPlay;
            }
            else
            {
                // 宿主归一/时机回落可能改了值——下拉显示同步（SetIndex 不触发 Changed，防递归）
                _activationDropdown?.SetIndex(ActivationIndex(h.ActivationType));
                bool voluntary = h.ActivationType == (int)EffectActivationType.Voluntary;
                int t = h.TriggerTiming;
                if (voluntary)
                {
                    if (t != (int)TriggerTiming.Activate_Active
                        && t != (int)TriggerTiming.Activate_Instant
                        && t != (int)TriggerTiming.Activate_Response)
                        h.TriggerTiming = (int)TriggerTiming.Activate_Active;
                }
                else if (t == (int)TriggerTiming.Activate_Active
                         || t == (int)TriggerTiming.Activate_Instant
                         || t == (int)TriggerTiming.Activate_Response)
                {
                    h.TriggerTiming = (int)TriggerTiming.OnPlay;
                }
            }

            _wayGroup?.gameObject.SetActive(!aura); // 方式组整体（标签+下拉）——光环无发动方式
            _timingRow?.gameObject.SetActive(!aura && h.ActivationType != (int)EffectActivationType.Voluntary);

            SyncSettingsRowVisibility(); // 发动行显隐联动（设置盒随最新绑定卡对齐）
        }

        /// <summary>发动行显隐（2026-10-05 定案；2026-10-09 activate-bar 迁移；速度组 2026-10-15 退役；
        /// **生效次数组 2026-10-30 定案整删**——take-effect 常驻隐藏、不再写盘；
        /// P5 代价行 2026-10-30 整删——本口暂无逐行显隐项，保留联动锚点）。</summary>
        private void SyncSettingsRowVisibility()
        {
        }

        /// <summary>activate-bar 组内下拉绑定（2026-10-09 prefab 重排：组名 → 子节点 dropdown）。</summary>
        private UiKit.Dropdown BindActivateBarDropdown(string group, List<string> options, int index)
        {
            var node = UiKit.FindDeep(_activateBar, group);
            var tmp = node != null ? node.GetComponentInChildren<TMP_Dropdown>(true) : null;
            if (tmp == null)
            {
                Debug.LogError($"[EffectComposer] activate-bar/{group} 缺 dropdown——检查 EffectUI.prefab");
                return null;
            }
            return new UiKit.Dropdown(tmp, options, index, null);
        }
    }
}
