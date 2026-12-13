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
    /// EffectComposerScreen·引擎头锁：档位下拉、引擎种类判定、自由分支发动方式单值钉与效果头锁定刷新。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>仪典作用方向可选集（方向码：1=己方/2=双方/3=对方；2026-11-06 定案翻转）：
        /// 极性 0 行只能双方（表价即实价，无单侧档）；±1 行=极性单侧+双方两档
        ///（缺省双方=表价档，单侧计价 ×RuleAuraSingleSideFactor）。仅仪典卡作用面下拉消费
        ///（连接光环条目作用范围已删、范围光环属性降低条目恒对方）。</summary>
        private static List<int> AllowedScopesOfPolarity(float p)
            => p >= 0.5f ? new List<int> { 1, 2 } : p <= -0.5f ? new List<int> { 3, 2 } : new List<int> { 2 };

        /// <summary>档位下拉静态绑定（两段式描述）：desc=头部总述；optionDesc=选中项介绍
        ///（index→文本，null/空＝保持总述）。标签由档位值生成（默认 -1/0=「全部」；可传 labelOf
        /// 直显数字）；现值不在档内=首档占位显示不写回（存量兼容——改选才落值，
        /// 同发动方式的系统强制档占位策略）。</summary>
        private static TMP_Dropdown BindTierDropdown(RectTransform node, int[] tiers, int current,
            Action<int> write, string desc, Func<int, string> labelOf = null, Func<int, string> optionDesc = null)
        {
            var dd = DdOf(node);
            if (dd == null) return null;
            labelOf ??= v => v == -1 || v == 0 ? "全部" : v.ToString();
            dd.ClearOptions();
            dd.AddOptions(tiers.Select(labelOf).ToList());
            dd.SetValueWithoutNotify(Mathf.Max(0, Array.IndexOf(tiers, current)));
            dd.RefreshShownValue();
            dd.onValueChanged.RemoveAllListeners();
            dd.onValueChanged.AddListener(i => write(tiers[Mathf.Clamp(i, 0, tiers.Length - 1)]));
            UiKit.DescribedOptions(dd, desc, optionDesc != null
                ? i => optionDesc(tiers[Mathf.Clamp(i, 0, tiers.Length - 1)]) : null);
            return dd;
        }

        /// <summary>当前效果引擎种类（与 InferMode 同口径：**仅引擎主干行**算引擎在案——行身份∪其槽级
        /// 引擎载荷；非引擎行挂的旧引擎载荷按并列单行展示（2026-10-26 定案），不再触发效果头锁定。
        /// null=无引擎）。</summary>
        private BranchEngineKind? EngineKindOfGraph()
        {
            var atom = _graph?.steps?.FirstOrDefault(s => s?.kind == 0 && s.atomic != null)?.atomic;
            if (atom == null) return null;
            var cfg = AtomicEffectTable.GetByHashId(atom.refId);
            if (!ComposerCatalog.IsEngineTrunkRow(cfg)) return null;
            if (atom.branch != null && (BranchSettleKind)atom.branch.settle == BranchSettleKind.Engine
                && Enum.IsDefined(typeof(BranchEngineKind), atom.branch.engine))
                return (BranchEngineKind)atom.branch.engine;
            if (cfg != null && Enum.TryParse<AtomicEffectType>(cfg.EnumName, out var t)) // 行身份兜底（引擎行落槽即挂载荷——双保险）
            {
                var k = ComposerCatalog.EngineKindOf(t);
                if (k != BranchEngineKind.None) return k;
            }
            return null;
        }

        /// <summary>自由分支主干发动方式单值钉（2026-11-08 规则地基定案，取代 2026-10-30 双选组；
        /// 2026-12-13 三值恢复后其余引擎行由自动改钉强制）：主动行（附加诅咒/附加祝福）=仅主动；
        /// 其余引擎行（倒计时/运势/拼抢/死亡计数/元素充盈/团结）=仅强制（引擎由事件自订阅，
        /// 不接受「发不发动」的询问）；非引擎主干（并列/有限分支/光环）=null（宿主形状闸照旧管辖）。
        ///（模拟/变形 2026-11-08 退役出组合——不再经此口。）
        /// 钉值表单源=ComposerCatalog.EngineActivationPinOf（与验证器共用，图形态判定在调用侧）。
        /// 消费：ApplyEngineHeaderLock（钉值+锁下拉）、发动方式下拉 Changed 闸（非法选择弹回）。</summary>
        private EffectActivationType? EngineActivationPin()
        {
            var atom = _graph?.steps?.FirstOrDefault(s => s?.kind == 0 && s.atomic != null)?.atomic;
            if (atom == null) return null;
            var cfg = AtomicEffectTable.GetByHashId(atom.refId);
            if (!ComposerCatalog.IsEngineTrunkRow(cfg)) return null;
            return Enum.TryParse<AtomicEffectType>(cfg.EnumName, out var t)
                ? ComposerCatalog.EngineActivationPinOf(t)
                : null;
        }

        /// <summary>引擎效果头锁定（2026-10-09 自由分支九项定案；2026-11-08 规则地基定案修订；
        /// **2026-11-10 R4 / 2026-12-13 三值恢复修订**）：首槽引擎在案 → 速度/生效次数按
        /// ComposerCatalog.EngineHeaderPresetOf 归一；发动方式按 EngineActivationPinOf 单值钉
        ///（四类主动行=仅主动、其余引擎行=仅强制——下拉锁定）；
        /// 时机——主动钉 Activate_*；固定组（倒计时/死亡计数/元素充盈）钉预设时机；
        /// 自然缺省组（运势/拼抢/团结，FreeTiming）时机可改：外层时机=引擎评估窗口由玩家选
        ///（2026-11-08 阶段4「时机随奖励效果钉」随 R4 退役——主动效果作奖励时引用时机反钉会令
        /// 事件类型永不匹配；预设 Timing 仅作落槽瞬间且图值缺省 OnPlay(0) 时的占位缺省），
        /// 无奖励/有奖励均解锁下拉（时机影响 BranchEngines.OnRoutedEvent 的评估窗口）。
        /// 引擎主干零计价——limit=-1 档无费用影响。
        /// 消费点：RefreshSlots 尾部（覆盖引擎落槽/换引擎/载入/选中奖励四路径）。</summary>
        private BranchEngineKind? _lastEngineLockKind; // 落槽种类跟踪：FreeTiming 缺省只在切换瞬间补，刷新不覆写用户值

        private void ApplyEngineHeaderLock()
        {
            var h = _graph?.header;
            if (h == null) return;
            var engKind = EngineKindOfGraph();
            var preset = engKind != null ? ComposerCatalog.EngineHeaderPresetOf(engKind.Value) : null;
            bool locked = preset != null;
            bool freeTiming = locked && preset.Value.FreeTiming;
            bool justLanded = engKind != _lastEngineLockKind; // null→kind 落槽 / kindA→kindB 换引擎
            _lastEngineLockKind = engKind;

            // 发动方式单值钉（2026-11-08 规则地基）：四类主动行=主动、其余引擎行=自动；null=非引擎主干
            var actPin = EngineActivationPin();

            if (locked)
            {
                if (actPin != null)
                {
                    // 钉死组（全部在册引擎行）：发动方式恒钉值；时机=主动钉 Activate_*、自动固定组钉预设；
                    // 自然缺省组时机可改——只在落槽瞬间补占位缺省，其余刷新不动用户值
                    //（2026-11-10 R4：不再随奖励效果时机反钉——评估窗口由玩家在此选）
                    h.ActivationType = (int)actPin.Value;
                    if (freeTiming)
                    {
                        if (justLanded && h.TriggerTiming == 0) h.TriggerTiming = (int)preset.Value.Timing;
                    }
                    else
                    {
                        h.TriggerTiming = actPin == EffectActivationType.Voluntary
                            ? (int)TriggerTiming.Activate_Active : (int)preset.Value.Timing;
                    }
                }
                else
                {
                    // 未知引擎行兜底（表新增未登记行）：预设 Activation 仅落槽缺省——合法声明值保留
                    if (justLanded || (h.ActivationType != (int)EffectActivationType.Mandatory
                                     && h.ActivationType != (int)EffectActivationType.Automatic
                                     && h.ActivationType != (int)EffectActivationType.Voluntary))
                        h.ActivationType = (int)preset.Value.Activation;
                    bool vol = h.ActivationType == (int)EffectActivationType.Voluntary;
                    h.TriggerTiming = (int)(vol ? TriggerTiming.Activate_Active : preset.Value.Timing);
                }
                h.BaseSpeed = preset.Value.Speed;
                h.TriggerLimitPerTurn = preset.Value.Limit;
            }

            // 值对齐先行，禁用态最后落——防同步链覆写锁定
            _activationDropdown?.SetIndex(ActivationIndex(h.ActivationType));
            SyncActivationVisibility();
            SyncTimingDropdown();

            // 禁用面（2026-11-08 规则地基修订；2026-11-10 R4）：发动下拉=引擎主干一律锁定
            //（主动行/自动引擎行均单值钉）；时机=自动固定组锁、自然缺省组（运势/拼抢/团结）解锁
            //——评估窗口=外层时机由玩家选（2026-11-08 阶段4「先选奖励以确定时机」占位锁随 R4 退役）；
            // 速度组已退役无控件；次数选项已整删。
            if (_activationDropdown != null)
                _activationDropdown.Interactable = actPin == null;
            if (_timingDropdown != null)
                _timingDropdown.Interactable = !locked || freeTiming;
        }

        /// <summary>费用指示物行判定（四色增减 8 行，2026-10-31 四色化）——奖励槽数量钉 1 定案配套
        ///（BindAtomTargetRow；handler 恒 1 层，数量档对全族无效）。</summary>
        private static bool IsAddCostDownRow(AtomicEffectConfig cfg)
            => cfg != null && Enum.TryParse<AtomicEffectType>(cfg.EnumName, out var t)
               && (t == AtomicEffectType.AddCostUpGray || t == AtomicEffectType.AddCostUpRed
                   || t == AtomicEffectType.AddCostUpBlue || t == AtomicEffectType.AddCostUpGreen
                   || t == AtomicEffectType.AddCostDownGray || t == AtomicEffectType.AddCostDownRed
                   || t == AtomicEffectType.AddCostDownBlue || t == AtomicEffectType.AddCostDownGreen);

        /// <summary>prefab 静态下拉取件（节点在而组件缺=数据层可见错误，不静默）。</summary>
        private static TMP_Dropdown DdOf(RectTransform node)
        {
            var dd = node?.GetComponent<TMP_Dropdown>() ?? node?.GetComponentInChildren<TMP_Dropdown>(true);
            if (node != null && dd == null)
                Debug.LogError($"[EffectComposer] 节点 {node.name} 缺 TMP_Dropdown 组件（2026-10-05 prefab 静态化）");
            return dd;
        }
    }
}
