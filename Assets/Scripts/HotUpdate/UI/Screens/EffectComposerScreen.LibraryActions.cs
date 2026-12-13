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
    /// EffectComposerScreen·效果库操作：全量刷新、删除库效果（含被替换遗留处理）、模式条与组合形态切换。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 整体刷新 ========================================

        private void RefreshAll()
        {
            RefreshModeBar();

            SyncActivationVisibility(); // 显隐随形态（分支/光环锁定——2026-10-03 定案）
            UpdateDeleteState();
            RefreshSlots();
            RefreshLibrary();
            RefreshName();
        }

        /// <summary>删除按钮显隐（2026-10-24 改版）：仅"从效果表载入的库效果"显示——
        /// 按钮已挪到右栏「切换效果表」旁，卡编辑/新建态直接隐藏。</summary>
        private void UpdateDeleteState()
        {
            if (_deleteBtn != null)
            {
                bool loaded = _editingCard == null && !string.IsNullOrEmpty(_loadedFromLibraryId);
                _deleteBtn.gameObject.SetActive(loaded);
                _deleteBtn.interactable = loaded;
            }
        }

        /// <summary>删除当前载入的库效果（btn-delete）：按源 id 清档后重置为新建空效果。
        /// 2026-10-16 强制删除机制：被卡引用时 TipPanel 提示+允许强制（ReferenceAudit 反查，
        /// 2026-10-18 弹窗统一）——强删后引用卡装载时该效果被跳过（卡组合界面卡池行标记⚠断链）。
        /// 不重建两下拉——防 Changed 重复订阅（Build*Dropdown 只在进屏时挂一次）。</summary>
        private void OnDeleteEffect()
        {
            if (_editingCard != null || string.IsNullOrEmpty(_loadedFromLibraryId)) return;
            var removed = _loadedFromLibraryId;
            var refs = ReferenceAudit.CardsReferencingEffect(removed);
            if (refs.Count > 0)
            {
                ConfirmForceDeleteEffectAsync(removed, refs).Forget();
                return;
            }
            DeleteEffectFromLibrary(removed, 0);
        }

        /// <summary>强删确认（TipPanel 双键）：取消/拆屏=null/否=不动。</summary>
        private async UniTaskVoid ConfirmForceDeleteEffectAsync(string removed, List<string> refs)
        {
            if (await Tips.ShowAsync(
                    $"效果 {removed}（{_graph?.name}）被 {refs.Count} 张卡引用：\n{string.Join("、", refs)}\n\n"
                    + "强制删除后这些卡的效果引用断链（卡组合界面卡池行会标记⚠，卡装载时该效果被跳过）。",
                    "强制删除", "取消") != true)
                return;
            DeleteEffectFromLibrary(removed, refs.Count);
        }

        /// <summary>保存替换旧版效果的去留询问（TipPanel 二选一，fire-and-forget）：删除旧版=引用卡
        /// 断链（同删效果口径）；保留旧版=新旧共存。null（拆屏/顶替）=按保留处理不提示——数据口径
        /// 与保留一致（旧版留存），只是没有确认 toast。</summary>
        private async UniTaskVoid HandleReplacedLegacyAsync(string oldId, List<string> refs)
        {
            var picked = await Tips.ShowAsync(
                $"旧版 {oldId} 被 {refs.Count} 张卡引用：{string.Join("、", refs)}。\n\n"
                + "「保留旧版」=新旧共存，引用卡继续用旧版；「删除旧版」=引用卡断链（装载时该效果被跳过）。",
                "删除旧版", "保留旧版");
            if (picked == true)
            {
                EffectLibrarySerializer.DeleteById(oldId);
                ShowToast($"旧版 {oldId} 已删——{refs.Count} 张卡引用断链（卡组合界面已标记⚠）");
                if (_rightMode == RightMode.Effects) RefreshEffectsList();
            }
            else if (picked == false)
                ShowToast($"已保留旧版 {oldId}（{refs.Count} 张卡仍引用旧版）");
        }

        private void DeleteEffectFromLibrary(string removed, int brokenCards)
        {
            EffectLibrarySerializer.DeleteById(removed);
            _loadedFromLibraryId = null;
            _presetSourceId = null;
                _presetSnapshotHash = null;
            _graph = CardEffectToGraph(null, out _);
            _mode = InferMode(_graph);
            EnsureDefaultSelection();
            SyncTimingDropdown();
            SyncActivationVisibility();
            RefreshAll();
            SetRightMode(RightMode.Atoms);
            ShowToast(brokenCards > 0
                ? $"效果 {removed} 已删——{brokenCards} 张卡引用断链（卡组合界面已标记⚠）"
                : $"效果 {removed} 已从效果库删除");
        }

        private void RefreshModeBar()
        {
            if (_modeBar == null) return;
            // 不清重建：模式片按名绑定烘焙节点（mode-Parallel/FreeBranch/LimitedBranch/LinkAura/RangeAura）；
            // 芯片文案以预制体为准（2026-10-09 定案：代码不覆写 UI 设置好的文本——BindableButton 传 null
            // 跳过回写），刷新只更新态色/接线；缺节点 BindableButton 已 LogError 跳过（兜底构建全退）
            MakeModeChip(ComposeMode.Parallel,
                "并列形态：最多两个槽，各放一颗原子组成效果，两原子并列生效——要给原子挂条件或引擎请切分支形态");
            MakeModeChip(ComposeMode.FreeBranch,
                "自由分支：主干是一颗事件引擎（倒计时/拼抢/运势等），事件达成时发放下方 Then 奖励——奖励在 1-6 费区间自由调整，门槛随计费推导");
            MakeModeChip(ComposeMode.LimitedBranch,
                "有限分支：一颗主干原子加一个局面门槛，当前局面达标时发放 Then 奖励——不达标不奖励也不惩罚（奖励免费）");
            MakeModeChip(ComposeMode.LinkAura,
                "连接光环：只放增益条目（属性/关键词），效果挂在连接箭头指向的单位上——箭头必选（至少一支），在光环槽底部选；"
                + "载体可为生物/结界（2026-12-13）");
            MakeModeChip(ComposeMode.RangeAura,
                "范围光环：挂一条仪典或属性降低条目持续生效——卡组可带多张同名（添加仅弹窗警告），"
                + "场上同名光环生效时双方都无法使用带该光环的卡；"
                + "载体可为生物/结界（2026-12-03）；作用面随极性钉死（增益仅己方、减益仅对方），属性降低双方可叠加");

            // 卡编辑模式提示（常驻节点按名绑定——非编辑时隐藏；新建才定宽，烘焙宽以节点为准）
            bool tagExisted = _modeBar.Find("editing-tag") != null;
            var tag = UiKit.BindableLabel("editing-tag", _modeBar,
                _editingCard != null ? $"正在编辑：{_editingCard.CardName} #{_editingIndex + 1}" : "",
                UiStyle.MiniSize, UiStyle.TextHint);
            var tagNode = _modeBar.Find("editing-tag");
            if (tagNode != null) tagNode.gameObject.SetActive(_editingCard != null);
            if (!tagExisted && tag != null) UiKit.Size(tag, w: 200f);
        }

        // 形态钮态色（2026-12-08 EffectUI 换皮 UltimateCleanGUIPack「Modern Dark」试点时落屏内常量；
        // 2026-12-09 UiStyle 整体切资源包配色后并入统一取色，屏内常量删除）：选中=资源包主蓝 #008BE2 + 白字，
        // 未选=资源包卡色 #2B3C57 + 次级字色 #C9D3DF。
        // 预制体 mode-* 烘焙同值（并列=选中色）保持编辑器预览与运行一致。
        private void MakeModeChip(ComposeMode mode, string desc)
        {
            bool active = mode == _mode;
            // label=null：不覆写预制体文本（UiKit.BindableButton text==null 跳过回写）——只换态色/挂接线
            // 形态恒可点（2026-11-06 修订：代价迁入效果级后带代价卡普增，chip 硬禁让三形态在编辑
            // 带代价卡时全锁死不可重塑——互斥改由保存闸/槽区校验拦，形态自由切换）
            var btn = UiKit.BindableButton($"mode-{mode}", _modeBar, null, () => SwitchMode(mode),
                active ? UiStyle.ChipActiveBg : UiStyle.ChipBg,
                active ? UiStyle.ChipActiveText : UiStyle.ChipText);
            UiKit.Described(btn, desc);
        }

        /// <summary>宿主（卡编辑会话）是否挂代价：效果自身 Costs 行（legacy 通道）或宿主卡卡级/效果级行。</summary>
        private bool HostHasCost()
        {
            if (_graph?.header?.Costs != null)
                foreach (var ce in _graph.header.Costs)
                    if (ce != null && ce.AllPayloads().Count > 0) return true;
            return _editingCard != null && CardHasCost(_editingCard);
        }

        /// <summary>形态切换（2026-10-23 五分类，best-effort 数据搬运）：
        /// →并列：保留前 2 原子，拆分支载荷（奖励随之丢弃）；
        /// →自由分支：保留首个引擎行（无则清空提示先选引擎主干），奖励随载荷保留；
        /// →有限分支：保留首个非引擎原子，门槛/奖励保留（引擎载荷不跟普通原子）；
        /// →连接光环：清 steps（仪典步不入）、箭头重选（光环字段只在光环形态存续）；
        /// →规则光环（2026-10-30 起名「范围光环」）：箭头清空、增益·关键词条目清空，保留仪典步与负属性条目。
        ///（旧「切换后收起展开卡」已随 2026-12-09 卡头展开逻辑移除而废弃——可编辑项常显，无展开态可收。）
        /// 2026-12-13 结构重排（行为零漂移）：本方法只留早退与分派，五形态的数据搬运各自成方法——
        /// <see cref="SwitchToParallel"/> / <see cref="SwitchToFreeBranch"/> /
        /// <see cref="SwitchToLimitedBranch"/> / <see cref="SwitchToLinkAura"/> / <see cref="SwitchToRangeAura"/>。</summary>
        private void SwitchMode(ComposeMode newMode)
        {
            if (newMode == _mode) return;
            // 形态恒可切（2026-11-06 修订：chip 硬禁与切换闸随代价迁入效果级一并退役——
            // 代价×分支/光环互斥由保存闸/槽区校验拦）
            var h = _graph.header;
            _graph.steps ??= new List<EffectStepData>();

            switch (newMode)
            {
                case ComposeMode.Parallel:
                    SwitchToParallel(h);
                    break;
                case ComposeMode.FreeBranch:
                    SwitchToFreeBranch(h);
                    break;
                case ComposeMode.LimitedBranch:
                    SwitchToLimitedBranch(h);
                    break;
                case ComposeMode.LinkAura:
                    SwitchToLinkAura(h);
                    break;
                case ComposeMode.RangeAura:
                    SwitchToRangeAura(h);
                    break;
            }

            // 逐原子目标制（2026-10-09；2026-11-30 2.5b TargetKinds 字段删除——无残留可清）

            _mode = newMode;
            EnsureDefaultSelection();
            RefreshAll();
        }
        /// <summary>切到并列（SwitchMode 的 Parallel 分支）：保留前 2 原子，拆分支载荷。</summary>
        private void SwitchToParallel(CardEffectData h)
        {
            // 保留前 2 原子，拆分支载荷（奖励随之丢弃——toast 明示）
            var kept = new List<EffectStepData>();
            int seen = 0;
            foreach (var s in _graph.steps)
            {
                if (s?.kind == 0)
                {
                    if (seen >= ParallelSlotCount) continue;
                    seen++;
                    if (s.atomic != null
                        && !(s.atomic.branch != null
                             && (BranchSettleKind)s.atomic.branch.settle == BranchSettleKind.Engine
                             && (BranchEngineKind)s.atomic.branch.engine == BranchEngineKind.DeathToll))
                        s.atomic.branch = null; // 2026-11-10：DeathToll 增幅标记保留
                }
                kept.Add(s);
            }
            _graph.steps.Clear();
            _graph.steps.AddRange(kept);
            h.AtomicEffects = null; // 扁平/奖励通道退役——防夹带
            h.ArrowDirections = 0;
            h.LinkAuras = null;
            ShowToast("切换为并列——已保留前两颗原子，分支载荷与 Then 奖励已丢弃");
        }
        /// <summary>切到自由分支（SwitchMode 的 FreeBranch 分支）：保留首个引擎行，奖励随载荷保留。</summary>
        private void SwitchToFreeBranch(CardEffectData h)
        {
            h.AtomicEffects = null;
            h.ArrowDirections = 0;
            h.LinkAuras = null;
            var engine = _graph.steps.FirstOrDefault(s => s?.kind == 0 && s.atomic != null
                && ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(s.atomic.refId)));
            _graph.steps.Clear();
            if (engine != null)
            {
                _graph.steps.Add(new EffectStepData { kind = 0, atomic = engine.atomic });
                ShowToast("切换为自由分支——已保留引擎主干与 Then 奖励");
            }
            else ShowToast("自由分支主干=引擎行——无可保留主干已清空，先到右侧选引擎主干");
        }
        /// <summary>切到有限分支（SwitchMode 的 LimitedBranch 分支）：保留首个非引擎原子，门槛/奖励保留
        ///（引擎载荷不跟普通原子）。</summary>
        private void SwitchToLimitedBranch(CardEffectData h)
        {
            h.AtomicEffects = null;
            h.ArrowDirections = 0;
            h.LinkAuras = null;
            int dropped = 0;
            EffectStepData trunk = null;
            foreach (var s in _graph.steps)
            {
                if (s?.kind != 0 || s.atomic == null
                    || ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(s.atomic.refId)))
                {
                    if (s != null) dropped++;
                    continue;
                }
                trunk = s;
                break;
            }
            _graph.steps.Clear();
            if (trunk != null)
            {
                if (trunk.atomic.branch != null
                    && (BranchSettleKind)trunk.atomic.branch.settle == BranchSettleKind.Engine)
                    trunk.atomic.branch = null; // 引擎载荷不跟普通原子
                _graph.steps.Add(trunk);
                ShowToast(trunk.atomic.branch != null
                    ? $"切换为有限分支——主干/门槛/奖励已保留" + (dropped > 0 ? $"（丢弃 {dropped} 步）" : "")
                    : $"切换为有限分支——主干已保留，门槛未选（点门槛卡到右栏选择）" + (dropped > 0 ? $"（丢弃 {dropped} 步）" : ""));
            }
            else ShowToast("有限分支主干=普通原子——无可保留主干，先到右侧选一颗原子");
        }
        /// <summary>切到连接光环（SwitchMode 的 LinkAura 分支）：清 steps、箭头重选，只留增益/关键词条目。</summary>
        private void SwitchToLinkAura(CardEffectData h)
        {
            // 连接光环（效果层定案）＝箭头+增益条目随效果合成；仪典步不入（切范围光环再配）；
            // 属性降低条目属范围光环（2026-10-30 挪入）——切入即清，只留增益/关键词条目
            h.AtomicEffects = null;
            h.ArrowDirections = 0; // 切入箭头恒 0——连接方向的光环在光环槽底部选箭头
            _graph.steps.Clear();
            if (h.LinkAuras != null)
                h.LinkAuras = h.LinkAuras.Where(a => a != null
                    && (string.IsNullOrEmpty(a.stat) || a.value > 0)).ToList();
            ShowToast("连接光环：只放增益条目（属性/关键词）——右侧光环库点击换选（新选即替换上一个）；箭头在光环槽底部必选");
        }
        /// <summary>切到范围光环（SwitchMode 的 RangeAura 分支）：箭头清空、增益·关键词条目清空，仪典步与
        /// 负属性条目保留。</summary>
        private void SwitchToRangeAura(CardEffectData h)
        {
            // 范围光环＝仪典步/属性降低条目专用面：箭头清空、增益·关键词条目清空（属连接光环），
            // 仪典步与负属性条目保留（2026-10-30 属性降低入范围光环）
            h.AtomicEffects = null;
            h.ArrowDirections = 0;
            if (h.LinkAuras != null)
                h.LinkAuras = h.LinkAuras.Where(a => a != null
                    && !string.IsNullOrEmpty(a.stat) && a.value < 0).ToList();
            _graph.steps.RemoveAll(s => s == null || s.kind != 0 || s.atomic == null
                || !IsRuleAuraRow(AtomicEffectTable.GetByHashId(s.atomic.refId)));
            ShowToast("范围光环：右侧仪典库/属性降低条目点击选择（新选即替换；属性降低双方可叠加）");
        }

        private AtomicEffectEntry FirstKind0Atom()
        {
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
                if (s?.kind == 0 && s.atomic != null) return s.atomic;
            return null;
        }
    }
}
