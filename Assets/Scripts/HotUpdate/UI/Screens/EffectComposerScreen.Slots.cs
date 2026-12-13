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
    /// EffectComposerScreen·槽位列表：刷新、宿主限制报错、选中态与右侧面板联动。
    /// 槽位卡模板（槽/原子卡装配、内联编辑器）住 EffectComposerScreen.SlotTemplates.cs；类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 左：槽位区（卡片=摘要+内联编辑） ========================================

        /// <summary>槽位区整体重建（选中/换模式/载入/改原子后调用；2026-12-13 结构重排·行为零漂移——
        /// 各形态分区下沉为独立方法）：清场 → 校正选中 → 按形态分建（并列=<see cref="BuildParallelSlots"/>、
        /// 自由分支=<see cref="BuildFreeBranchSlots"/>、有限分支=<see cref="BuildLimitedBranchSlots"/>、
        /// 光环双形态=<see cref="MakeAuraPanel"/>）→ 引擎效果头锁 → 刷名 → 槽区校验。</summary>
        private void RefreshSlots()
        {
            ResetGuideFrame(); // 高亮框可能挂在即将销毁的区下——先回家（EffectUI 根）防连带销毁
            ClearContent(_slotArea.Content);
            _slotZones.Clear(); // 槽区校验区随重建
            ClampSelection();
            _graph.steps ??= new List<EffectStepData>();


            switch (_mode)
            {
                case ComposeMode.Parallel:
                    BuildParallelSlots();
                    break;
                case ComposeMode.FreeBranch:
                    BuildFreeBranchSlots();
                    break;
                case ComposeMode.LimitedBranch:
                    BuildLimitedBranchSlots();
                    break;
                case ComposeMode.LinkAura:
                case ComposeMode.RangeAura:
                    MakeAuraPanel(_slotArea.Content);
                    break;
            }

            // 设置盒已随 2026-10-09 prefab 重排拆除：发动四参数=activate-bar 静态组（Build 一次绑定），
            // 数量/随机/衍生物=每原子卡面行（MakeAtomCard/MakeRewardSlot 逐卡绑定）
            //（充能效果头钉档已随 2026-11-05 充能系统动作化改版删除——充能不再是卡上效果。）
            ApplyEngineHeaderLock(); // 引擎在案→效果头四值钉预设+四控件禁用（2026-10-09 九项定案，含载入/换引擎路径）
            RefreshName();
            ValidateZones(); // 槽区重建后立即校验
        }
        /// <summary>并列形态槽区（RefreshSlots 的 Parallel 分支）。</summary>
        private void BuildParallelSlots()
        {
            // 并列（2026-10-23 五分类回归纯并列）：两槽原子、无分支——分支两形态独立成 chip
            // 减费三选一（2026-11-02）：宿主已挂代价 → 并列封锁单槽（并列添加两个效果与代价互斥；
            // 第二槽不可选中/不可再填——已填原子卡保留删除通道可清）
            bool costLock = HostHasCost();
            RectTransform firstEmptySlot = null;
            int slotCount = ParallelSlotCount;
            for (int i = 0; i < slotCount; i++)
            {
                int idx = i;
                bool slotBlocked = costLock && i >= 1;
                var slot = MakeSlot($"原子槽 {i + 1}");
                if (slot == null) continue; // 模板缺失——该槽跳过（MakeSlot 已报）
                MarkSelected(slot, SelKind.Parallel, i);
                // 越过空档的槽不可选（保持无空档填充）；挂代价封锁槽恒不可选
                SelectOnClick(slot, SelKind.Parallel, i, slotBlocked || i > _graph.steps.Count);
                if (i < _graph.steps.Count)
                {
                    var step = _graph.steps[i];
                    if (step.kind == 0 && step.atomic != null)
                        MakeAtomCard(slot, step.atomic, idx, SelKind.Parallel);
                    else MakeReadonlyStepBadge(slot, step); // 抉择等只读
                }
                else
                {
                    // 空槽占位引导（2026-10-23 改版）：空槽卡区内常驻一行「从右侧选原子填入」
                    if (i == _graph.steps.Count && !slotBlocked) firstEmptySlot ??= slot;
                    MakeHint(slot, slotBlocked ? "（已封锁——本卡挂代价，并列限单原子）" : "从右侧选原子填入");
                }
            }
            if (costLock && _graph.steps.Count(s => s != null && s.kind == 0 && s.atomic != null) >= 2)
                _slotZones.Add(MakeZone(_slotArea.Content, () =>
                    "本卡已挂代价——并列添加了两个效果时不允许再挂代价：删除第二颗原子或移除代价"));
            if (_graph.steps.Count >= ParallelSlotCount)
                MakeHint(_slotArea.Content, "已满 2 原子——点击槽选中后，右侧点击即替换");
            // 校验：并列模式至少一个原子（只读抉择步计入内容——卡组成阶段产物）
            if (firstEmptySlot != null)
                _slotZones.Add(MakeZone(firstEmptySlot, () =>
                    !_graph.steps.Any(s => s != null && ((s.kind == 0 && s.atomic != null) || s.kind == 2))
                        ? "效果为空——并列模式至少需要一个原子（选中槽后点击右侧库行）" : null));
            // 限重复（2026-10-09 全局唯一 → 2026-10-19 放开修订：仅引擎主干/仪典）：
            // 库已隐不可再添，本区仅拦载入旧数据/旁路（隐藏交互、不拒绝）
            _slotZones.Add(MakeZone(_slotArea.Content, DuplicateAtomError));
        }
        /// <summary>自由分支形态槽区（RefreshSlots 的 FreeBranch 分支）：主干槽模板缺失即整形态跳过。</summary>
        private void BuildFreeBranchSlots()
        {
            // 自由分支：单主干槽（引擎行）+ 槽内 Then 奖励块（引擎预设锁效果头）
            //（模拟/变形 2026-11-08 退役出组合·2026-11-20 摘「系统」位——改挂「动态费用」位
            //  直接引用专属整库隐藏，卡直接引用+卡组合界面绑定）
            var slot = MakeSlot("主干（引擎行）");
            if (slot == null) return; // 模板缺失——MakeSlot 已报
            MarkSelected(slot, SelKind.Parallel, 0);
            SelectOnClick(slot, SelKind.Parallel, 0, false);
            var atom = FirstKind0Atom();
            if (atom != null)
            {
                MakeAtomCard(slot, atom, 0, SelKind.Parallel);
                if (ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(atom.refId)))
                {
                    var engineKind = ComposerCatalog.EngineKindOf(ResolveType(atom));
                    var b = atom.branch ?? new BranchEntryData { settle = (int)BranchSettleKind.Engine };
                    b.settle = (int)BranchSettleKind.Engine; // 引擎载荷落槽即挂（载入/换行双保险）
                    if (engineKind != BranchEngineKind.None) b.engine = (int)engineKind;
                    atom.branch = b;
                    if (IsCurseEngine(engineKind))
                    {
                        // 附加诅咒/祝福（2026-11-10 用户定案）：载荷=单个原子 + 主动·并列组合效果
                        // 引用双通道，可并存；张数=附加张数（每张各自完整载荷）；附加费=载荷费减半入卡价。
                        MakeHint(slot, $"{ComposerCatalog.EngineZhOf(engineKind)}：载荷=单个原子 和/或 主动·并列效果"
                            + (engineKind == BranchEngineKind.BlessingOnDraw
                                ? "（主动·极性+1——附加祝福给自己牌库）"
                                : "（主动·极性−1——附加诅咒给对手牌库）")
                            + "——原子点本槽落库，组合效果点「载荷效果」行；两者可并存；"
                            + "附加费=载荷费减半入卡价；抽到该卡时自动结算（一次性）");
                        MakeRewardSlot(slot, b);
                        _slotZones.Add(MakeZone(slot, () => CursePayloadError(atom, engineKind)));
                    }
                    else
                    {
                        // 前 6 引擎（2026-11-10 用户定案）：奖励=单个原子，原子费×宿主时机系数 ≤6；
                        // 不允许组合效果引用。门槛=原子费×系数实时推导。
                        MakeHint(slot, $"{ComposerCatalog.EngineZhOf(engineKind)}门槛=奖励原子费×时机系数"
                            + "（奖励=单个原子——点本槽到右栏选；原子费×宿主效果头时机系数 ≤6；"
                            + "门槛随原子费变；同一张卡每回合只触发一次）"
                            + $"——见顶栏预览「自由分支·{ComposerCatalog.EngineZhOf(engineKind)}x」");
                        MakeRewardSlot(slot, b);
                    }
                }
                else
                {
                    atom.branch = null; // 引擎载荷只配引擎主干行（旧形状静默归位）
                    MakeHint(slot, "该行不是引擎主干——到右侧重新选择");
                }
            }
            else MakeHint(slot, "主干为空——到右侧选择引擎行（倒计时/拼抢/运势/死亡计数/元素充盈…）");
            _slotZones.Add(MakeZone(slot, () =>
            {
                var a = FirstKind0Atom();
                if (a == null) return "主干为空——到右侧选择引擎主干行";
                return ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(a.refId))
                    ? null : "自由分支主干必须是引擎行——到右侧重新选择";
            }));
        }
        /// <summary>有限分支形态槽区（RefreshSlots 的 LimitedBranch 分支）。</summary>
        private void BuildLimitedBranchSlots()
        {
            // 有限分支（2026-11-10 用户定案）：第一槽=1~2 个内联原子（不引用效果 ID）；
            // 门/奖励/代价挂在**最后一个主干原子**上；第一个槽可留空第二原子=单原子形态。
            var trunkAtoms = LimitedTrunkAtoms();
            var branchAtom = LimitedBranchAtom();
            for (int i = 0; i < ParallelSlotCount; i++)
            {
                int idx = i;
                var slot = MakeSlot(i == 0 ? "主干（原子槽 1）" : "主干（原子槽 2，可选）");
                if (slot == null) continue; // 模板缺失——MakeSlot 已报
                MarkSelected(slot, SelKind.Parallel, i);
                SelectOnClick(slot, SelKind.Parallel, i, false);
                if (i < trunkAtoms.Count)
                {
                    var atom = trunkAtoms[i];
                    MakeAtomCard(slot, atom, i, SelKind.Parallel);
                    if (atom.branch != null
                        && (BranchSettleKind)atom.branch.settle == BranchSettleKind.Engine
                        && (BranchEngineKind)atom.branch.engine != BranchEngineKind.DeathToll)
                        atom.branch = null; // 引擎载荷不配普通原子（DeathToll 增幅标记例外）
                    if (ReferenceEquals(atom, branchAtom))
                    {
                        MakeGateCard(slot, atom);
                        var ab = atom.branch;
                        if (ab != null && !BranchEntryRules.IsPhantom(ab)) MakeRewardSlot(slot, ab);
                    }
                }
                else
                {
                    MakeHint(slot, i == 0
                        ? "主干为空——到右侧选 1~2 个原子（引擎行请切「自由分支」）"
                        : "可选第二原子——与第一原子组成并列效果；留空=单原子");
                }
            }
            _slotZones.Add(MakeZone(_slotArea.Content, () =>
            {
                var atoms = LimitedTrunkAtoms();
                if (atoms.Count == 0) return "主干为空——到右侧选择 1~2 个原子";
                foreach (var a in atoms)
                    if (ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(a.refId)))
                        return "有限分支主干须为普通原子——引擎行请切「自由分支」形态";
                if (atoms.Count > 2) return "第一槽最多 2 个原子（并列形状）";
                return null;
            }));
        }
        // ========================================（充能形态契约已删 2026-11-05） ========================================
        // GraphHasChargeAtom/ApplyChargeHeaderLock/ChargeShapeError 三口随「充能系统动作化」改版删除：
        // 充能不再是卡上原子效果（原子表行已删，原子库本就不列系统位行），效果合成器无充能形态可言。

        /// <summary>图内是否含引擎载荷（settle=Engine——步骤/扁平双扫）：引擎=无上限触发，
        /// 2026-11-13 收口后只有结界可挂（生物没有耐久对价）——宿主闸据此拒生物，不再豁免。</summary>
        private static bool GraphHasEnginePayload(EffectGraphData g)
        {
            if (g?.steps != null)
                foreach (var s in g.steps)
                    if (s?.atomic?.branch != null && s.atomic.branch.settle == (int)BranchSettleKind.Engine)
                        return true;
            if (g?.header?.AtomicEffects != null)
                foreach (var a in g.header.AtomicEffects)
                    if (a?.branch != null && a.branch.settle == (int)BranchSettleKind.Engine)
                        return true;
            return false;
        }
        /// <summary>宿主时机档位闸（2026-12-03 大改 + 用户确认「结界仍禁主动」）：生物/结界都可挂
        /// 全部自动时机（含一回合多次，生物触发横置/结界扣耐久）；结界禁主动与生物动作族；
        /// 法术仅登场（一次性形态）。违规=保存禁用。效果库模式无宿主不查。</summary>
        private string HostTimingTierError()
        {
            if (_editingCard == null) return null;
            var h = _graph?.header;
            if (h == null) return null;
            var t = (TriggerTiming)h.TriggerTiming;
            if (t == TriggerTiming.Activate_Active || t == TriggerTiming.Activate_Instant
                || t == TriggerTiming.Activate_Response)
            {
                if (_editingCard.Supertype == Cardtype.Enchantment)
                    return $"本卡宿主（{_editingCard.CardName}）禁主动效果——结界只挂自动/光环；"
                           + "请改为生物/法术宿主，或把效果改为自动/光环";
                return null; // 主动档无时机（现付）
            }
            string zh = TimingZh.TryGetValue(t, out var name) ? name : t.ToString();
            if (_editingCard.Supertype == Cardtype.Enchantment && EffectEligibility.IsTapAnchoredTiming(t))
                return $"本卡宿主（{_editingCard.CardName}）挂不住生物动作时机「{zh}」——攻/守/横置/重置只有生物会做"
                       + "（结界不横置、不宣言攻击）；请改一回合一次/稀有/一回合多次时机，或把卡改为生物";
            if (_editingCard.Supertype == Cardtype.Spell && t != TriggerTiming.OnPlay)
                return $"本卡宿主（{_editingCard.CardName}）是一次性法术，只能挂「登场」时机；"
                       + "请改登场，或改为生物/结界宿主";
            return null;
        }
        /// <summary>宿主×光环形态闸（2026-12-03）：法术禁一切光环；
        /// 生物只禁连接光环（LinkAura）——范围光环（RangeAura，仪典/属性降低）可挂。
        /// 库入口另有 HostBlocksAura 拦截；本闸兜住「载入旧数据/直改宿主」路径，违规=保存禁用。</summary>
        private string HostAuraShapeError()
        {
            if (_editingCard == null || !IsAuraMode(_mode)) return null;
            if (_editingCard.Supertype == Cardtype.Spell)
                return "法术不能挂光环（只挂主动效果）——切回主动形态或改为生物/结界宿主";
            if (_editingCard.Supertype == Cardtype.Creature && _mode == ComposeMode.LinkAura)
                return "生物只能挂范围光环，不能挂连接光环（2026-12-03）——切「范围光环」形态后再选";
            return null;
        }
        // ======================================== 槽位选中（右侧点击=替换选中槽） ========================================

        /// <summary>槽高亮：颜色只跟选中槽走（单选——选别处即褪色）；选中态=焦点底色
        ///（Outline 描边已随闪光体系退役）。旧口径「与展开卡一致 / 展开态多卡并存」已废弃
        ///（2026-12-09 用户定案移除卡头展开逻辑——可编辑项常显，槽不再有展开态）。</summary>
        private void MarkSelected(RectTransform slot, SelKind kind, int index)
        {
            bool selected = _selSlot == kind && _selSlotIndex == index;
            if (selected)
            {
                var img = slot.GetComponent<Image>();
                if (img != null) img.color = new Color(70f / 255f, 110f / 255f, 170f / 255f, 0.32f); // 焦点态底（USS .drop-slot--selected）
            }
        }
        /// <summary>槽点击=选中（整槽可点）。卡头不带按钮（2026-12-09 展开逻辑移除）——点卡头冒泡到槽=选中本槽。</summary>
        private void SelectOnClick(RectTransform slot, SelKind kind, int index, bool disabled)
        {
            var btn = slot.gameObject.GetComponent<Button>();
            if (btn == null)
            {
                btn = slot.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.targetGraphic = slot.GetComponent<Image>();
            }
            btn.onClick.AddListener(() =>
            {
                if (disabled) { ShowToast("请按顺序填入——先选前面的槽"); return; }
                bool already = kind == SelKind.Reward
                    ? _selSlot == SelKind.Reward && _selRewardSlot == index
                    : _selSlot == kind && _selSlotIndex == index;
                if (already) return;
                SelectSlot(kind, index);
            });
        }
        private void SelectSlot(SelKind kind, int index)
        {
            if (kind == SelKind.Reward) _selRewardSlot = index;
            else _selSlotIndex = index;
            _selSlot = kind;
            RefreshSlots();
            RefreshRightPanels(); // 库按选中槽重过滤
        }
        /// <summary>右栏列表刷新：选中槽/门变化后按可用性重过滤。</summary>
        private void RefreshRightPanels()
        {
            RefreshLibrary();
        }
        /// <summary>进入/切模式/载入时的默认选中（2026-10-23 五分类）：并列=原子 1；分支=主干；
        /// 光环双形态=唯一光环槽（仪典入槽）。门槛选中态（Gate）只由点门槛卡进入。</summary>
        private void EnsureDefaultSelection()
        {
            _selSlot = SelKind.Parallel;
            _selSlotIndex = 0;
        }
        /// <summary>每次刷新前校正当选中槽（模式变化/删除原子/清门槛后防悬挂）；
        /// 并列槽允许 0..min(已填数,槽位数-1)（首空槽可追加）；分支形态恒主干槽，
        /// 奖励选中态须仍有分支载荷，门槛选中态（Gate）只在有限分支。</summary>
        private void ClampSelection()
        {
            var stepsNow = _graph.steps ?? new List<EffectStepData>();

            switch (_mode)
            {
                case ComposeMode.Parallel:
                    if (_selSlot != SelKind.Parallel) { _selSlot = SelKind.Parallel; _selSlotIndex = 0; }
                    int max = Mathf.Min(stepsNow.Count, ParallelSlotCount - 1);
                    if (_selSlotIndex > max) _selSlotIndex = max;
                    break;
                case ComposeMode.FreeBranch:
                case ComposeMode.LimitedBranch:
                    // 2026-11-10：自由分支单主干；有限分支第一槽可 1~2 原子——选中允许 0/1。
                    _selSlotIndex = _mode == ComposeMode.LimitedBranch
                        ? Mathf.Clamp(_selSlotIndex, 0, 1)
                        : 0;
                    if (_selSlot == SelKind.Reward && BranchOfSlot(0) == null) _selSlot = SelKind.Parallel;
                    if (_selSlot == SelKind.Gate && _mode != ComposeMode.LimitedBranch) _selSlot = SelKind.Parallel;
                    if (_selSlot != SelKind.Parallel && _selSlot != SelKind.Reward && _selSlot != SelKind.Gate)
                        _selSlot = SelKind.Parallel;
                    break;
                case ComposeMode.LinkAura:
                case ComposeMode.RangeAura:
                    _selSlot = SelKind.Parallel; // 光环单槽：选中恒槽 0（奖励/门槛选中态不适用）
                    _selSlotIndex = 0;
                    break;
            }
        }
    }
}
