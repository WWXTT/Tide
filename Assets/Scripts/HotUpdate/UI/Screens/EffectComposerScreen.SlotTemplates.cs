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
    /// EffectComposerScreen·槽位卡模板：槽/提示/原子卡装配、放大滑条与卡按钮绑定、槽内原子编辑器内联面板。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>槽位/设置盒模板接管（2026-10-05 prefab 静态化）：prefab 在 slot-area/content 烘焙了
        /// slot 样板（slot-title + atom-card[head/editor]）与 settings 样板（row0 目标行+row1 发动行）
        /// ——Build 时分别转隐藏模板 tpl-slot 等（ClearChildren 放行 tpl-* 不销毁）；
        /// MakeSlot 每槽克隆；设置盒模板已随 2026-10-09 prefab 重排拆除（发动四参数=activate-bar 静态组）。
        /// 2026-10-06 箭头盒同批接管：烘焙 arrows 节点（head + arrow-picker 预制体实例）→ tpl-arrows，
        /// 光环形态克隆、并列形态不克隆（隐藏）。</summary>
        private void PrepareSlotTemplates()
        {
            var content = _slotArea?.Content;
            if (content == null) return;
            var tpl = content.Find("slot") as RectTransform;
            if (tpl != null)
            {
                tpl.name = "tpl-slot";
                tpl.gameObject.SetActive(false);
                // 模板内 atom-card 预先收起（克隆体由 MakeAtomCard 按需激活）
                var card = tpl.Find("atom-card");
                if (card != null) card.gameObject.SetActive(false);
                // 模板内 gate-card 预先收起（2026-10-30 预制体化：有限分支克隆体由 MakeGateCard 按需激活）
                var gateCard = tpl.Find("gate-card");
                if (gateCard != null) gateCard.gameObject.SetActive(false);
            }
            var rewardSlot = content.Find("reward-slot");
            if (rewardSlot != null)
            {
                // Then 奖励槽（2026-10-06 预制体化：slot-title 标题 + head 摘要 + editor 参数区）——
                // MakeRewardSlot 每槽跨级克隆；无分支不克隆（整区隐藏）
                rewardSlot.name = "tpl-reward-slot";
                rewardSlot.gameObject.SetActive(false);
            }
            var arrows = content.Find("arrows");
            if (arrows != null)
            {
                arrows.name = "tpl-arrows"; // 光环连接箭头盒（head + arrow-picker 预制体实例）
                arrows.gameObject.SetActive(false);
            }
            var auraSlot = content.Find("aura-slot") as RectTransform;
            if (auraSlot != null)
            {
                // 光环专用槽（2026-10-07 定案：光环不再与普通原子槽混用——tpl-slot 只归并列）
                auraSlot.name = "tpl-aura-slot";
                auraSlot.gameObject.SetActive(false);
                var acard = auraSlot.Find("aura-card");
                if (acard != null) acard.gameObject.SetActive(false); // 卡片按需激活（克隆体各自实例化）
            }
        }

        /// <summary>槽位克隆（2026-10-07 兜底退役）：tpl-slot 模板克隆+按名绑定；缺模板返回 null
        ///（调用方跳过该槽）、缺件 LogError——不再代码构建槽体。</summary>
        private RectTransform MakeSlot(string title)
        {
            var slot = UiKit.CloneTemplate("tpl-slot", _slotArea.Content);
            if (slot == null)
            {
                Debug.LogError("[EffectComposer] 缺 tpl-slot 槽模板（克隆失败）——检查 EffectUI.prefab");
                return null;
            }
            // 闪光提示的 Outline 已退役（违规提示=GuideFrame 遮罩框）——烘焙模板自带的 Outline 克隆时剥除
            foreach (var ol in slot.GetComponents<Outline>()) UnityEngine.Object.Destroy(ol);
            var img = slot.GetComponent<Image>();
            if (img == null) Debug.LogError("[EffectComposer] tpl-slot 根缺背景 Image——检查 EffectUI.prefab");
            else img.raycastTarget = true; // 槽整体可点（选中）
            UiKit.Size(slot, fw: 1f);
            var lbl = UiKit.FindDeep(slot, "slot-title")?.GetComponent<TMP_Text>();
            if (lbl == null) Debug.LogError("[EffectComposer] tpl-slot 缺 slot-title 文本——检查 EffectUI.prefab");
            else
            {
                lbl.text = title;
                UiKit.Size(lbl, fw: 1f);
            }
            return slot;
        }

        /// <summary>动态提示行（2026-12-09 改「只绑定不生成」）：克隆宿主下烘焙的隐藏模板 tpl-hint（不激活的
        /// 直属子节点；字号/换行/颜色由预制体携带，代码只填字），克隆体名 hint、置宿主末位。同一宿主多次调用
        /// =多行按调用序堆叠（模板按 tpl- 前缀恒可再克隆）。宿主随 RefreshSlots 整区重建时克隆体一并销毁，
        /// 模板由 ClearChildren 放行。缺模板 LogError 不补建——不再运行时 UiKit.Label 现建文本。
        /// 模板位（EffectUI.prefab）：slot / aura-slot / 两处 atom-card 的 editor / slot-area 的 content。</summary>
        private static void MakeHint(RectTransform parent, string text)
        {
            var hint = UiKit.CloneTemplate("tpl-hint", parent);
            var lbl = hint != null ? hint.GetComponentInChildren<TMP_Text>(true) : null;
            if (lbl == null)
            {
                if (hint != null) UnityEngine.Object.Destroy(hint.gameObject); // 残缺克隆体不留空行
                Debug.LogError("[EffectComposer] 宿主缺 tpl-hint 提示模板（" + (parent != null ? parent.name : "空")
                    + "）——检查 EffectUI.prefab");
                return;
            }
            lbl.text = text;
            UiKit.Size(lbl, fw: 1f);
        }

        // 槽内原子卡：摘要行（描述+↑↓删除）+ 内联编辑常显（prefab 静态模板：head/des/editor）。
        // 2026-12-09 用户定案：卡头「点击展开可编辑项」逻辑移除——可编辑项默认全部展示，卡头不再带按钮
        //（▶/▼ 前缀随退役），点卡头冒泡到槽=选中本槽（SelectOnClick）。
        private void MakeAtomCard(RectTransform slot, AtomicEffectEntry atom, int index, SelKind selKind)
        {
            var card = slot.Find("atom-card") as RectTransform;
            if (card == null)
            {
                Debug.LogError("[EffectComposer] 槽内缺 atom-card 模板节点（2026-10-05 prefab 静态化）——检查 EffectUI.prefab");
                return; // 兜底构建已退役（2026-10-07）——缺失即缺卡
            }
            card.gameObject.SetActive(true);

            var text = UiKit.FindDeep(card, "text")?.GetComponent<TMP_Text>();
            if (text == null) Debug.LogError("[EffectComposer] atom-card 缺 text 摘要文本——检查 EffectUI.prefab");
            if (text != null)
            {
                // 2026-10-24 定案：换行/溢出表现归预制体（Text Wrapping Mode 在 prefab 上改）——代码只填字
                // 2026-11-29 死亡计数增幅面板入口移除：旧［死亡计数增幅］尾巴同步停用（branch 形态已随
                // 2026-11-20 原子属性化失效；atom.deathToll 的「增幅」标注由 AtomText.RenderAtomEntry 自带）
                text.text = AtomText.RenderAtomEntry(atom, _graph.header);
                // + (atom?.branch != null
                //    && (BranchSettleKind)atom.branch.settle == BranchSettleKind.Engine
                //    && (BranchEngineKind)atom.branch.engine == BranchEngineKind.DeathToll
                //     ? "［死亡计数增幅］" : "");
                UiKit.Size(text, fw: 1f);
            }

            bool par = selKind == SelKind.Parallel && _mode == ComposeMode.Parallel; // 换序仅并列双槽有意义
            BindCardButton(UiKit.FindDeep(card, "up"), "↑", par, () => MoveParallel(index, -1));
            BindCardButton(UiKit.FindDeep(card, "down"), "↓", par, () => MoveParallel(index, 1));
            BindCardButton(UiKit.FindDeep(card, "del"), "删除", true, () => RemoveAtom(selKind, index));

            // 原子表行四参数 des（2026-10-09 定案：作用范围/筛选标签/极性/费用基准——卡面常显）；
            // 传实例（2026-11-06）：组合器收窄/代价锁侧的作用范围按实例 kinds 收窄显示
            BindAtomDes(card, AtomicEffectTable.GetByHashId(atom?.refId), atom);

            // 每原子目标行/衍生物行（2026-10-09 下沉定案：placeholder=数量+随机、derivative=召唤配置）
            void RefreshCard()
            {
                if (text != null) text.text = AtomText.RenderAtomEntry(atom, _graph.header);
                RefreshName();
                ValidateZones();
            }
            // 模拟/变形目标数量钉 1（2026-10-30 定案：目标恒单个——数量下拉禁改；2026-11-08 变形
            // 对齐同口径——「变成{target}」恒单目标）；域内单目标行（2026-11-15 定案：行模板不含
            // {target} 的域行=默认从目标域取 1 个，数量档钉 1 防「数量档 × value」重复收费）；其余行走默认
            BindAtomTargetRow(card, atom, RefreshCard,
                pinCountOne: IsImitateEntry(atom) || IsGrantMorphEntry(atom) || IsSingleTargetRow(atom),
                allowDynamic: true); // 动态数量（2026-11-14）：仅主动效果主干预选数量生效（函数内再判）
            BindAtomDerivativeRow(card, atom);

            MakeAtomEditorInline(card, atom, selKind, text); // 可编辑项常显（2026-12-09：无展开态）
        }

        /// <summary>prefab 的 amplification Toggle（2026-11-10 用户定案）：只对带 {value} 的非引擎原子、
        /// 且无其他分支时显示。打开=DeathToll 增幅（engineParam=9=计数上限 9）；关闭=拆标记。
        /// 切换后 RefreshName 同步 lbl-effect-name / lbl-effect-cost。
        /// **2026-11-29 用户定案：死亡计数增幅太复杂，先从面板移除（当前无卡使用，未来版本再做）**——
        /// 预制体 amplification 节点常隐、旧接线整段注释停用。旧实现写的是 engine=DeathToll 分支标记，
        /// 而 2026-11-20 起增幅开关已迁原子属性 atom.deathToll（converter 装载会剥离旧分支）；恢复时
        /// 必须按 atom.deathToll + CostDerivationService.DeathTollEnableFee（+2 平费）重接，勿照抄旧写法。</summary>
        private void BindAmplificationToggle(RectTransform editor, AtomicEffectEntry atom, SelKind selKind)
        {
            // 面板入口移除（2026-11-29）：节点常隐，不再建/写任何增幅标记。
            var toggle = UiKit.FindDeep(editor, "amplification")?.GetComponent<Toggle>();
            if (toggle != null) toggle.gameObject.SetActive(false);
            return;

            // ==== 旧实现（2026-11-10；2026-11-29 面板移除，整段注释停用——勿恢复旧写法）====
            // var cfg = AtomicEffectTable.GetByHashId(atom.refId);
            // bool eligible = selKind == SelKind.Parallel && cfg != null
            //                 && !ComposerCatalog.IsEngineTrunkRow(cfg)
            //                 && !string.IsNullOrEmpty(cfg.Description) && cfg.Description.Contains("{value}");
            // var branch = atom.branch;
            // bool isDt = branch != null
            //             && (BranchSettleKind)branch.settle == BranchSettleKind.Engine
            //             && (BranchEngineKind)branch.engine == BranchEngineKind.DeathToll;
            // bool hasOther = branch != null && !isDt;
            // toggle.gameObject.SetActive(eligible && !hasOther);
            // if (!eligible || hasOther) return;
            //
            // toggle.SetIsOnWithoutNotify(isDt && branch.engineParam == 9);
            // toggle.onValueChanged.RemoveAllListeners();
            // toggle.onValueChanged.AddListener(on =>
            // {
            //     if (on)
            //         atom.branch = new BranchEntryData
            //         {
            //             settle = (int)BranchSettleKind.Engine,
            //             engine = (int)BranchEngineKind.DeathToll,
            //             engineParam = 9, // 增幅：积累上限 9
            //         };
            //     else
            //         atom.branch = null;
            //     RefreshName(); // lbl-effect-name + lbl-effect-cost
            //     RefreshAll();
            // });
        }

        /// <summary>prefab 烘焙的卡片头部小按钮绑定（组件缺失补建；visible=false 直接隐藏）。</summary>
        private static void BindCardButton(RectTransform node, string label, bool visible, Action onClick)
        {
            if (node == null) return;
            node.gameObject.SetActive(visible);
            if (!visible) return;
            var lbl = node.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null) lbl.text = label;
            var btn = node.gameObject.GetComponent<Button>() ?? node.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.targetGraphic = node.GetComponent<Image>();
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => onClick());
        }

        // 赋予类持续行已随 2026-10-09 指示物层化定案退役（原 BindGrantDurationRow/aura-duration 行删除）：
        // 关键词/指示物持续由各自机制承载，效果级 Duration 不再编辑——保存路径哨兵清空回落 Once 锚

        /// <summary>原子内联编辑器（prefab 静态 editor 节点：field-value 输入行[内含 slider-amp]）。
        /// headLabel=卡片摘要行（值/随机改动原地重渲，不重建槽区——修复滑条拖动中失焦）。
        /// 2026-10-09 持续行/每原子目标行迁出编辑器：持续档随指示物层化退役；数量/随机/衍生物=卡面常显行。
        /// 2026-12-09 起恒由 MakeAtomCard 调用（卡头展开逻辑移除——可编辑项常显）；关键词类原子编辑器内
        /// 无可编辑项 → 整个 editor 隐藏（常显口径下不留空白带）。
        /// 2026-12-13 结构重排（行为零漂移）：本方法留骨架（找 editor/放大 Toggle/原子表行/早退闸），
        /// 数值输入=<see cref="BindAtomValueField"/>、随机滑条=<see cref="BindAtomAmpSlider"/>、尾部提示=
        /// <see cref="MakeAtomEditorHints"/>；摘要原地刷新委托由本方法的局部函数产出、两处共用。</summary>
        private void MakeAtomEditorInline(RectTransform card, AtomicEffectEntry atom, SelKind selKind, TMP_Text headLabel)
        {
            var editor = UiKit.FindDeep(card, "editor");
            if (editor == null)
            {
                Debug.LogError("[EffectComposer] atom-card 缺 editor 节点——数值/随机不可编辑");
                return;
            }
            editor.gameObject.SetActive(true);
            BindAmplificationToggle(editor, atom, selKind); // 2026-11-10：prefab 的 amplification Toggle
            // 2026-10-09 prefab 重组：editor 只剩 field-value（内含数值输入+slider-amp）——
            // 动态提示直接挂 editor 根（原 dd-trunk* 主干下拉遗留已随设置盒重排清场）
            var inject = editor;

            var cfg = AtomicEffectTable.GetByHashId(atom.refId);
            if (cfg == null || !Enum.TryParse<AtomicEffectType>(cfg.EnumName, out var type))
            {
                MakeHint(inject, $"（原子表引用缺失：{atom.refId ?? "空"}）");
                return;
            }
            var mounts = MountKindExtensions.ParseCsv(cfg?.MountKinds ?? "");
            bool hasValue = (cfg?.Description ?? "").Contains("{value}");


            // 原地刷新：值/随机改动只更新摘要/顶栏——不再 RefreshSlots 整区重建
            // （描述行已去重——head 摘要即 RenderAtomEntry 全量渲染）
            void RefreshTexts()
            {
                if (headLabel != null)
                    headLabel.text = AtomText.RenderAtomEntry(atom, _graph.header);
                RefreshName();
                ValidateZones(); // 值/随机改动可能触发预算超限——原地复验
            }

            var valueNode = UiKit.FindDeep(editor, "field-value");
            var sliderNode = UiKit.FindDeep(editor, "slider-amp");

            // ---- 关键词类原子（MountKinds 含 Keyword 位）：卡面行已承载参数——编辑器内无参数可编 ----
            //（2026-12-09 常显口径：无可编辑项则整个 editor 隐藏——否则留一条空白带）
            if (mounts.Contains(MountKind.Keyword))
            {
                editor.gameObject.SetActive(false);
                return;
            }

            // ---- 范围光环原子（位 6 RuleAura）：Value=作用范围（RuleAuraScope）非数值——数值/随机不显示；
            // 作用面随极性钉死（2026-10-30：±1 行单侧唯一——+1 仅己方/−1 仅对方，单侧计价 ×1.5）----
            if (mounts.Contains(MountKind.RuleAura))
            {
                valueNode?.gameObject.SetActive(false);
                sliderNode?.gameObject.SetActive(false);
                MakeHint(inject, "仪典无数值参数：作用面随极性钉死——增益仪典仅己方、减益仪典仅对方（单侧档计价 ×1.5）；中性改写行三档在卡面「作用范围」行选");
                return;
            }

            // ---- Value（TMP 输入框静态绑定；无 {value} 模板则隐藏+只读说明）----
            bool showValue = hasValue;
            BindAtomValueField(valueNode, inject, atom, showValue, RefreshTexts);
            // ---- 数值随机滑条（uGUI Slider 静态绑定；0-100% → RandomAmplitude；
            // 2026-10-07 黑名单翻转：含 {value} 默认可随机，标「不可随机」位的行禁随机）----
            bool showAmp = hasValue && !mounts.Contains(MountKind.NoRandom);
            BindAtomAmpSlider(sliderNode, atom, showAmp, RefreshTexts);
            // 原子级目标域下拉/目标随机已上移设置盒（2026-10-05 并列相同目标定案——作用范围升级效果级 TargetKinds）

            MakeAtomEditorHints(inject, mounts, type);
        }
        /// <summary>原子 Value 输入框（editor 的 field-value；2026-12-13 自 MakeAtomEditorInline 抽出，行为
        /// 零漂移）：TMP 输入框静态绑定，整数写回 atom.value 后原地刷新摘要/顶栏；无 {value} 模板则隐藏并给
        /// 只读说明。</summary>
        private void BindAtomValueField(RectTransform valueNode, RectTransform inject, AtomicEffectEntry atom, bool showValue,
            Action refreshTexts)
        {
            if (valueNode != null)
            {
                valueNode.gameObject.SetActive(showValue);
                if (showValue)
                {
                    var input = valueNode.GetComponent<TMP_InputField>()
                        ?? valueNode.GetComponentInChildren<TMP_InputField>(true);
                    if (input != null)
                    {
                        input.contentType = TMP_InputField.ContentType.IntegerNumber;
                        input.text = atom.value.ToString();
                        input.onEndEdit.RemoveAllListeners();
                        input.onEndEdit.AddListener(_ =>
                        {
                            if (int.TryParse(input.text, out var v))
                            {
                                atom.value = v;
                                refreshTexts();
                            }
                            else input.text = atom.value.ToString();
                        });
                        UiKit.Described(input, ValueFieldDesc);
                    }
                }
            }
            if (!showValue) MakeHint(inject, "无数值参数（该原子 Value 不参与语义）");
        }
        /// <summary>数值随机开关（2026-12-26 改版：随机=单开关——原 0-100% 幅度滑条退役，区间固定走配置 RandomPercentMin/Max 默认 0%–200%）：
        /// 复用 editor 的 slider-amp 节点作二态开关（0=关 / ≥1=开 → atom.amp 0/1）；不可随机的行（showAmp=false）隐藏。</summary>
        private void BindAtomAmpSlider(RectTransform sliderNode, AtomicEffectEntry atom, bool showAmp, Action refreshTexts)
        {
            if (sliderNode != null)
            {
                sliderNode.gameObject.SetActive(showAmp);
                if (showAmp)
                {
                    var sl = sliderNode.GetComponent<Slider>() ?? sliderNode.GetComponentInChildren<Slider>(true);
                    if (sl != null)
                    {
                        sl.minValue = 0;
                        sl.maxValue = 1; // 2026-12-26：随机开关（0=关/1=开）
                        sl.wholeNumbers = true;
                        sl.SetValueWithoutNotify(atom.amp > 0f ? 1f : 0f);
                        sl.onValueChanged.RemoveAllListeners();
                        sl.onValueChanged.AddListener(v =>
                        {
                            atom.amp = v >= 0.5f ? 1f : 0f; // 2026-12-26：随机开关——开=原值 0%–200% 浮动（上下限走配置）
                            refreshTexts();
                        });
                        var slLbl = UiKit.FindDeep(sliderNode, "label")?.GetComponent<TMP_Text>();
                        if (slLbl != null) slLbl.text = "数值随机（开=0%–200%）";
                        UiKit.Described(sl, AmpSliderDesc);
                    }
                }
            }
        }
        /// <summary>原子编辑器尾部提示（2026-12-13 自 MakeAtomEditorInline 抽出，行为零漂移）：指示物持续/
        /// 检索按维度档计费/模拟与变形动态主干三条。</summary>
        private void MakeAtomEditorHints(RectTransform inject, HashSet<MountKind> mounts, AtomicEffectType type)
        {
            // 位 2：指示物持续提示（2026-10-08 层即持续定案：持续与计价均由指示物规格承载——
            //     计价=表行锚×max(1,层数)，效果级持续档不生效）
            if (mounts.Contains(MountKind.Counter))
                MakeHint(inject, "指示物原子：持续与计价均由指示物规格承载（表行锚×max(1,层数)，四分类见 Tags）——效果级持续档不生效");

            // 检索按维度档计费提示（2026-10-09 定案：宣言在对局中以文本输入——组合期不设输入口）
            if (type == AtomicEffectType.SearchDeck)
                MakeHint(inject, "检索按维度档计费：宣言在对局中以文本输入（组合期不填——空=单维度 1 档）");

            // 模拟/变形动态主干提示（2026-10-30 挪入自由分支·均仅主动）：引用卡在卡牌合成界面选
            //（选中后显示卡牌列表，不带衍生物的卡均可选）、模拟目标数量恒 1
            if (type == AtomicEffectType.Morph)
                MakeHint(inject, "模拟（仅主动）：变成场上目标单位（跳过其范围光环）——目标数量恒 1；"
                    + "发动主动效果按变形前后费差以灰色元素补差（任意颜色可垫付）");
            else if (type == AtomicEffectType.GrantMorph)
                MakeHint(inject, "变形（仅主动）：引用卡不在此填——在卡牌合成界面选择（选中后显示卡牌列表，"
                    + "不带衍生物的卡均可选）；目标数量恒 1，发动主动效果按变形前后费差以灰色元素补差（任意颜色可垫付）");
        }
    }
}
