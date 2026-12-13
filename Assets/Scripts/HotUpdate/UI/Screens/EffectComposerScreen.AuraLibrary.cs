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
    /// EffectComposerScreen·光环库刷新（范围/连接双形态的光环行表）。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>右栏·光环库（点击换选——2026-10-23 五分类双面）：
        /// 连接光环=属性光环（位 3 表驱动：设置攻击力/生命力系统行）+ 关键词光环（CanMountAsAura——
        /// 默认可−消耗型拉黑），**不列规则光环行**（仪典属规则光环）；
        /// 规则光环=仪典行（位 6）——只列规则光环。单槽定案：库点击即整组替换上一个选中；
        /// 近似搜索按显示名过滤。
        /// 2026-12-13 结构重排（行为零漂移）：本方法只留宿主光环闸与两面分派——范围面=
        /// <see cref="BuildRangeAuraLibrary"/>、连接面=<see cref="BuildLinkAuraLibrary"/>（属性/关键词/效果
        /// 光环三行段各自成方法）；入表=<see cref="AddAuraLibraryRow"/>，两类选中写回=
        /// <see cref="ApplyAuraSelection"/> / <see cref="ApplyRuleAuraSelection"/>（原局部函数转正）。</summary>
        private void RefreshAuraLibrary()
        {
            // 宿主光环闸（2026-10-15 改版；2026-12-03 生物开放范围光环）：法术禁一切光环；
            // 生物只禁连接光环——切「范围光环」形态后出库。
            if (HostBlocksAura)
            {
                AddTableHint(_atomItems, _libraryList, _editingCard.Supertype == Cardtype.Creature
                    ? "生物不可挂连接光环（连接光环专属结界）——切「范围光环」形态后再选（2026-12-03 范围光环可挂生物）"
                    : "法术只挂主动效果（施放时抉择其一），不可挂光环");
                return;
            }

            if (_mode == ComposeMode.RangeAura)
            {
                BuildRangeAuraLibrary();
                return;
            }
            BuildLinkAuraLibrary();
        }
        /// <summary>光环库行（原 RefreshAuraLibrary 局部函数 AddRow）：近似搜索（2026-10-13 多词 AND）
        /// 标题∪meta 命中才入表。</summary>
        private void AddAuraLibraryRow(string title, string meta, UIColor color, Action onAdd)
        {
            // 近似搜索（2026-10-13 多词 AND）：标题∪meta
            if (!SearchQuery.Match(title + "\n" + meta, _filterName.text)) return;
            _atomItems.Add(new TableRowData
            {
                Meta = meta,
                Dot = DotColor(color),
                OnClick = onAdd,
                H = TableRowH,
            });
        }
        /// <summary>属性/关键词/效果光环条目选中写回（原局部函数 AddAura；2026-10-09 单槽定案）：条目整组
        /// 替换上一个选中（规则原子随选清空——库点击即替代上一个选中）；范围光环面（2026-10-30 属性降低
        /// 入范围光环）：条目恒 scope=对方、无箭头。只刷左栏槽卡——右栏行保持，可连点换选。</summary>
        private void ApplyAuraSelection(LinkAuraData entry)
        {
            // 2026-10-09 单槽定案：条目整组替换（规则原子随选清空——库点击即替代上一个选中）；
            // 范围光环面（2026-10-30 属性降低入范围光环）：条目恒 scope=对方、无箭头
            _graph.steps?.Clear();
            _graph.header.LinkAuras = new List<LinkAuraData> { entry };
            if (_mode == ComposeMode.RangeAura) _graph.header.ArrowDirections = 0;
            RefreshSlots(); // 左栏槽卡/校验/费用随选择刷新（右栏行保持——可连点换选）
        }
        /// <summary>规则级光环选中写回（原局部函数 AddRuleAura）：落 steps 为 ModifyGameRule 登场原子
        ///（str=规则短名）——引擎 RuleAuraSystem 多槽（2026-10-07 唯一性改版：异名共存、同名在场禁打出）；
        /// 作用范围=entry.value（RuleAuraScope；2026-11-06 定案：落选缺省恒双方=表价档——极性 0 行卡面
        /// 锁双方不可改，±1 行卡面可收窄极性单侧（+1 己方/−1 对方），计价 ×RuleAuraSingleSideFactor）；
        /// 不占 LinkAura 连接位（无箭头）。新选即整组替换（属性降低条目同槽互斥）。</summary>
        private void ApplyRuleAuraSelection(AtomicEffectConfig cfg)
        {
            // 阶段D（2026-10-31）：规则 id 从行类型派生（RuleAuraComponents 映射单源）——
            // 新型行不再写 str（投放/同名闸/构筑唯一槽全走类型）；表 EffectType 未翻新行
            //（仍=ModifyGameRule）回落 RuleAuraIds 显示名映射并写 str（handler 过渡回落）
            Enum.TryParse<AtomicEffectType>(cfg.EnumName ?? "", out var rt);
            var rid = RuleAuraComponents.RuleIdOfType(rt)
                      ?? (RuleAuraIds.TryGetValue(cfg.DisplayName, out var r) ? r : cfg.DisplayName);
            _graph.steps = new List<EffectStepData> { new EffectStepData { kind = 0,
                atomic = new AtomicEffectEntry { refId = cfg.HashId,
                    value = (int)RuleAuraScope.Both, // 缺省双方=表价档（极性 0 行唯一合法值）
                    str = rt == AtomicEffectType.ModifyGameRule ? rid : null } } };
            _graph.header.LinkAuras = null; // 仪典与属性降低条目同槽互斥——落仪典清条目
            _graph.header.ArrowDirections = 0; // 规则级无箭头（MakeAuraPanel 范围面分支同置——落位即写一致）
            RefreshSlots();
        }
        /// <summary>范围光环面（2026-10-30 自规则光环改名）：仪典行（位 6）+ 属性降低条目（自连接光环挪入）。</summary>
        private void BuildRangeAuraLibrary()
        {
            AddTableHint(_atomItems, _libraryList, "当前：仪典/属性降低——点击选择（新选即替换；极性 0 仪典恒对双方，±1 仪典卡面可选单侧（计价 ×1.5），属性降低仅对对方生物生效）");
            foreach (var r in AllTableRows())
            {
                var rule = r;
                if (!IsRuleAuraRow(rule)) continue;
                AddAuraLibraryRow($"范围光环·{rule.DisplayName}",
                    $"{rule.Description}——{RuleAuraScopeOf(rule)}，卡组可带多张同名（添加仅警告）；"
                    + "场上同名光环生效时双方都无法使用带该光环的卡（异名可共存），"
                    + "载体离场/被无效即失效（载体可为生物/结界）",
                    ColorFilter.OfTagsCsv(rule.Tags),
                    () => ApplyRuleAuraSelection(rule));
            }
            // 属性降低（2026-10-30 挪入范围光环；2026-11-02 属性±行删除——源行改攻/血单轴两档）：
            // 源行=攻击力减少/生命值减少（AddPowerDown/AddLifeDown）行光环化；
            // 条目恒仅对方、双方各一份可叠加（不入仪典唯一性——LinkAura 多源累加）
            foreach (var mst in new[] { AtomicEffectType.AddPowerDown, AtomicEffectType.AddLifeDown })
            {
                var mrow = AllTableRows().FirstOrDefault(x =>
                    Enum.TryParse<AtomicEffectType>(x?.EnumName ?? "", out var t) && t == mst);
                if (mrow == null) continue;
                var st2 = mst;
                var mcolor = ColorFilter.OfAtomic(st2);
                string mzh = st2 == AtomicEffectType.AddPowerDown ? "攻击力" : "生命值";
                string msid = st2 == AtomicEffectType.AddPowerDown ? "Power" : "Life";
                AddAuraLibraryRow($"属性降低·{mzh}−1",
                    $"{mzh}−1——受光环影响的对方生物持续降低（数值可在条目卡调大）；双方各挂一份可叠加，载体离场/被无效即失效",
                    mcolor, () => ApplyAuraSelection(new LinkAuraData { stat = msid, value = -1, scope = 3 }));
            }
        }
        /// <summary>连接光环面（2026-10-30 只留增益）：属性 + 关键词条目 + 效果光环（仪典/属性降低不入——
        /// 切「范围光环」配）。</summary>
        private void BuildLinkAuraLibrary()
        {
            AddTableHint(_atomItems, _libraryList, "当前：增益条目——点击换选（新选即替换上一个；只作用于连接箭头指向的单位，箭头在光环槽底部必选）");
            AddAttributeAuraRows();
            AddKeywordAuraRows();
            AddEffectAuraRows();
        }
        /// <summary>属性光环行：攻/血单轴增行各一条的光环化（2026-10-07 深夜改源；2026-10-08 库行细分定案；
        /// 2026-10-30 只留 +1——属性减少挪范围光环；2026-11-02 属性±行删除——不再拆三档）；计价取源行走
        /// 通用光环化公式。</summary>
        private void AddAttributeAuraRows()
        {
            // 属性光环（2026-10-07 深夜改源；2026-10-08 库行细分定案；2026-10-30 只留 +1——
            // 属性减少挪范围光环；2026-11-02 属性±行删除——增益面=攻/血单轴增行各一条，不再拆三档）：
            // 攻击力增加/生命值增加（原子表位 3 行）的光环化；计价取源行走通用光环化公式。
            foreach (var r in AllTableRows())
            {
                var cfg = r;
                if (IsRuleAuraRow(cfg) || !ComposerCatalog.HasMountBit(cfg, MountKind.LinkAura)) continue;
                if (!Enum.TryParse<AtomicEffectType>(cfg.EnumName, out var st)) continue;
                string statZh, statId; UIColor color;
                switch (st)
                {
                    // 色取表行派生单源（2026-10-29 P4 色序清尾：白/黑 UIColor 成员已删，±1 行表色=灰）
                    case AtomicEffectType.AddPowerUp: statZh = "攻击力"; statId = "Power"; color = ColorFilter.OfAtomic(st); break;
                    case AtomicEffectType.AddLifeUp: statZh = "生命值"; statId = "Life"; color = ColorFilter.OfAtomic(st); break;
                    default: continue; // 位 3 非增益属性行不进光环面；属性减少档在「范围光环」面配
                }
                const int sign = 1;
                AddAuraLibraryRow($"属性光环·{statZh}+{sign}",
                    $"{statZh}+{sign}——源行光环化计价；只作用于箭头指向的生物（无作用面档/全体档）",
                    color, () => ApplyAuraSelection(new LinkAuraData { stat = statId, value = sign }));
            }
        }
        /// <summary>关键词光环行：ComposerCatalog.AuraKeywordChoices 单源。</summary>
        private void AddKeywordAuraRows()
        {
            foreach (var c in ComposerCatalog.AuraKeywordChoices())
            {
                var captured = c;
                AddAuraLibraryRow($"关键词光环·{captured.label}",
                    captured.desc,
                    ColorFilter.OfKeyword(captured.id),
                    () => ApplyAuraSelection(new LinkAuraData { keyword = captured.id }));
            }
        }
        /// <summary>效果光环行（2026-11-05）：引用效果库组合效果——授予资格单源
        /// EffectEligibility.AuraGrantRejectReason。</summary>
        private void AddEffectAuraRows()
        {
            // ---- 效果光环（2026-11-05）：引用效果库组合效果——授予资格单源
            // EffectEligibility.AuraGrantRejectReason（非主动∧生物可挂的一回合一次/稀有档∧非可选∧
            // 无代价∧非引擎主干；一回合多次不可授予——受益者不横置，次数无法限流）；箭头指向的单位在覆盖期间视为持有
            // 该触发效果（live-query：断链/载体离场即失效；受益者失效/沉睡照发、仅绝缘体不收；
            // 元素费不逐次收——锚价随载体卡价）。
            // 2026-11-06 三修：①库源=主∪教学（此前只读主表=空壳恒「暂无」；训练表不入——不随包
            // 下发，玩家设备引用悬空）；②去重=已挂到本光环（已加连接箭头）的效果不再显示，
            // 删条目随刷新回归（同 RestrictedUsedRefIds 交互）；③挂上即刷库（隐藏即时生效）+
            // 色筛接入。条目制维持单槽整组替换（2026-11-06 定案：始终只能添加一个效果）。 ----
            var grantableFx = EffectLibrarySerializer.LoadAll()               // 主表
                .Concat(EffectLibrarySerializer.LoadAll(tutorial: true))      // 教学副表（重复 id 保主表）
                .GroupBy(g => g.id).Select(grp => grp.First())
                .Where(g => g?.header != null && EffectEligibility.AuraGrantRejectReason(g.header) == null)
                .ToList();
            var usedEffectRefs = new HashSet<string>(
                (_graph.header.LinkAuras ?? new List<LinkAuraData>())
                .Where(a => a != null && !string.IsNullOrEmpty(a.effectRef))
                .Select(a => a.effectRef));
            grantableFx.RemoveAll(g => usedEffectRefs.Contains(g.id));       // 已挂效果不显示
            if (grantableFx.Count == 0)
                AddTableHint(_atomItems, _libraryList,
                    "效果光环：效果库暂无可授予效果（要求生物可挂的**强制**触发式·非主动·非自动〔自动=询问可拒绝，授予侧无询问窗〕·无代价——一回合多次不可授予〔受益者不横置，次数无法限流〕，先在效果表组合）");
            foreach (var g in grantableFx)
            {
                var captured = g;
                var parts = EffectAtomCfgs(captured);
                if (_colorFilter != UIColor.All && !parts.Any(c => AtomMatchesColor(c, _colorFilter))) continue;
                var timing = (TriggerTiming)captured.header.TriggerTiming;
                string timingZh = AtomText.TimingZh.TryGetValue(timing, out var tz) ? tz : timing.ToString();
                AddAuraLibraryRow($"效果光环·{captured.name}",
                    $"授予「{captured.name}」（{timingZh}触发）——箭头指向的单位视为持有该触发效果；断链/载体离场即失效，"
                    + "受益者失效/沉睡照发（仅绝缘体不收）；费用=效果锚价×箭头数，触发不另收元素费",
                    ColorFilter.OfTagsCsv(parts.FirstOrDefault()?.Tags),
                    () =>
                    {
                        ApplyAuraSelection(new LinkAuraData { effectRef = captured.id });
                        RefreshLibrary(keepScroll: true); // 已挂即隐——挂上刷库（属性/关键词仍整组替换不刷；保位）
                    });
            }
        }
    }
}
