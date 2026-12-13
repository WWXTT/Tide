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
    /// EffectComposerScreen·槽内 Then 奖励槽区：奖励槽装配（MakeRewardSlot）、奖励参数自适应与只读步徽标。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>槽内 Then 奖励槽区（2026-10-06 预制体化；2026-10-23 五分类：分支两形态共用——
        /// 自由分支=引擎载荷（free），有限分支=门槛/产出载荷）：content 烘焙 reward-slot → tpl-reward-slot
        /// 跨级克隆进槽，视觉不再代码构建——slot-title 标题行 + head 摘要行 + editor 参数区。
        /// 非自由主干（局面门/产出条件——预算=门槛 Budget/条件 2）奖励参数按预算自动生成不可控
        /// ——editor 恒隐藏（无可编辑项）；
        /// 自由主干（引擎）/代价门=手控参数：editor 常显编辑数值（奖励已填时）。
        /// 2026-12-09 用户定案：卡头「点击展开」逻辑移除（旧口径「自由主干 head 点击展开 editor」废弃）
        /// ——head 不带按钮，点击冒泡到本区=选中奖励块；▶/▼ 前缀随退役。
        /// 奖励=双通道（2026-11-07 分支奖励效果化；**2026-11-10 R4 修订**推翻 2026-11-08 阶段4
        /// 单通道——引擎分支恢复 then 原子+effectId 组合效果两通道并存，附加诅咒/祝福不经本槽）。
        /// 2026-12-13 结构重排（行为零漂移）：原单体按区块拆分——标题/摘要行/删除钮=<see cref="BindRewardHead"/>、
        /// 参数行=<see cref="BindRewardRows"/>、参数区=<see cref="BindRewardEditor"/>、选中与点击=
        /// <see cref="BindRewardSelection"/>、校验口径=<see cref="RewardSlotZoneError"/>；摘要刷新委托由
        /// BindRewardHead 产出、各处共用。</summary>
        private void MakeRewardSlot(RectTransform slot, BranchEntryData b)
        {
            bool free = (BranchSettleKind)b.settle == BranchSettleKind.Engine;
            bool costGate = IsCostGate(b);         // 代价门（2026-11-06）：第二槽=代价原子（减免等值费用）
            bool curse = free && IsCurseEngine((BranchEngineKind)b.engine);
            bool atomOnly = free && ComposerCatalog.IsAtomOnlyEngine((BranchEngineKind)b.engine);
            bool manualParams = free || costGate;  // 手控参数=自由主干（引擎）/代价门
            var reward = b.then?.FirstOrDefault();
            // 非自由主干：参数随预算自动生成（落槽/换门/载入统一归一）——代价门例外（减免量=代价
            // 全价口径 PayloadUnitGrant，不做预算上探；超限由 editor 回退闸与槽区校验拦）
            // 奖励位召唤（2026-11-20 定案）在 AutoFit 内部显式归一（数量恒 1——含引擎位）。
            if (reward != null && !costGate) AutoFitRewardParams(reward, b);

            var area = UiKit.CloneTemplateFrom(_slotArea.Content, "tpl-reward-slot", slot);
            var img = area != null ? area.GetComponent<Image>() : null;
            if (area == null || img == null)
            {
                if (area != null) UnityEngine.Object.Destroy(area.gameObject); // 残缺克隆体先弃——防空行残留
                Debug.LogError("[EffectComposer] 缺 tpl-reward-slot 模板或根缺背景 Image——本槽奖励区跳过；检查 EffectUI.prefab");
                return; // 兜底构建已退役（2026-10-07）
            }
            img.raycastTarget = true; // 整区可点（选中奖励槽）
            // 防御（2026-10-06）：克隆体结构子节点强制激活——不依赖 prefab 烘焙的 active 状态
            UiKit.FindDeep(area, "slot-title")?.gameObject.SetActive(true);
            UiKit.FindDeep(area, "head")?.gameObject.SetActive(true);

            BindRewardHead(area, b, reward, costGate, curse, atomOnly, out var head, out var refreshText);

            // ——「载荷效果」选择行（2026-11-10）：只有附加诅咒/祝福有主动·并列效果引用通道；
            // 自由分支前 6 引擎=单原子、有限分支第二槽=单原子，均不显示本行。——
            if (curse) MakeRewardFxRow(area, b, head, refreshText);

            BindRewardRows(area, b, reward, free, costGate, manualParams, refreshText);
            BindRewardEditor(area, b, reward, costGate, manualParams, refreshText);
            BindRewardSelection(area, img);

            // 校验：分支未设奖励（converter 折叠为无分支——条件空转）+ 可实现费用内。
            // 2026-10-09 定案：上限统一走 RewardFilterCap——自由分支（引擎）恒 6（2026-11-02 减费三选一：
            // 1-5 放宽一档；此前 -1 直通=「校验恒满足」根因）；有限分支=门槛 Budget（全局上界 1~3）。
            // 2026-11-07 分支奖励效果化：奖励效果引用费并入合计（双通道至少其一非空即不空转）。
            // **2026-11-10 R4**：引擎分支恢复双通道——then/effectId 至少一个（2026-11-08 阶段4 的
            // 「引擎分支不再支持 Then 原子」红框退役）；奖励资格走 R4 单谓词 BranchRewardRejectReason
            //（与装载期 ValidateAtomParams 同口径）；引用费超上限照旧拦。超限=GuideFrame 红框+禁存。
            _slotZones.Add(MakeZone(area, () => RewardSlotZoneError(b, reward, costGate, curse, atomOnly)));
            refreshText();
        }

        /// <summary>奖励区头部：标题（按形态措辞）、摘要行（空槽=填入提示）与删除按钮。
        /// 产出摘要刷新委托 refreshText——参数/预算变化后原地重绘摘要并复验（参数行、发动下拉、
        /// 数值输入、载荷效果行共用）。</summary>
        private void BindRewardHead(RectTransform area, BranchEntryData b, AtomicEffectEntry reward, bool costGate, bool curse, bool atomOnly,
            out RectTransform head, out Action refreshText)
        {
            var title = UiKit.FindDeep(area, "slot-title")?.GetComponent<TMP_Text>();
            if (title == null) Debug.LogError("[EffectComposer] tpl-reward-slot 缺 slot-title——检查 EffectUI.prefab");
            else
            {
                title.text = RewardSlotTitle(b, costGate, curse, atomOnly);
                UiKit.Size(title, fw: 1f);
            }

            // ---- head：奖励摘要行（空槽=填入提示）----
            head = UiKit.FindDeep(area, "head") as RectTransform;
            var text = head != null ? UiKit.FindDeep(head, "text")?.GetComponent<TMP_Text>() : null;
            if (head == null || text == null)
                Debug.LogError("[EffectComposer] tpl-reward-slot 缺 head/text 摘要行——检查 EffectUI.prefab");
            else UiKit.Size(text, fw: 1f);
            void RefreshText()
            {
                RefreshRewardSummary(text, b, reward, costGate, curse, atomOnly);
                RefreshName();
                ValidateZones(); // 参数/预算变化原地复验
            }

            var delNode = head != null ? UiKit.FindDeep(head, "del") : null;
            if (delNode == null)
                Debug.LogError("[EffectComposer] tpl-reward-slot 缺 del 删除按钮——检查 EffectUI.prefab（兜底创建已退役）");
            else
            {
                BindCardButton(delNode, "删除", true, () =>
                {
                    b.then?.Clear();
                    RefreshSlots();
                    RefreshLibrary(); // 全局唯一（隐藏口径）：奖励删除后该原子回归库
                });
                delNode.gameObject.SetActive(reward != null);
            }
            refreshText = RefreshText;
        }

        /// <summary>奖励区标题：按形态措辞（代价门 / 载荷 / 仅原子引擎 / 预算）。</summary>
        private string RewardSlotTitle(BranchEntryData b, bool costGate, bool curse, bool atomOnly)
        {
            return costGate
                ? $"代价（减免 ≤{CostDiscountCap}）"
                : curse
                    ? "载荷（单个原子 / 主动·并列效果引用）"
                    : atomOnly
                            ? "Then 奖励（单个原子，原子费×时机系数 ≤6）"
                        : $"Then 奖励（预算 {RewardCapOf(b)} 以内）";
        }

        /// <summary>奖励摘要行重绘：已填=效果引用前缀 + 原子成句（+多原子计数）；空槽=按形态的填入提示。</summary>
        private void RefreshRewardSummary(TMP_Text text, BranchEntryData b, AtomicEffectEntry reward, bool costGate, bool curse, bool atomOnly)
        {
            if (text == null) return;

            // 奖励效果引用前缀（2026-11-07 分支奖励效果化）：双通道=先效果后原子
            //（2026-11-10 R4：引擎分支同口径——2026-11-08 阶段4 单通道摘要退役）
            string fxPrefix = "";
            if (curse && !string.IsNullOrEmpty(b.effectId))
            {
                var fxg = EffectsLibrary.Get(b.effectId);
                fxPrefix = $"【效果】{(fxg != null ? fxg.name : b.effectId + "(悬空)")}｜";
            }
            if (reward != null)
            {
                // 代价门合成视图可含多原子（存量代价行多 payload）——首原子成句+尾注计数，
                // 未展示原子保存时原样回写不动；代价原子走代价渲染口（资敌主语「对手…」）
                string more = b.then != null && b.then.Count > 1 ? $" 等{b.then.Count}个原子" : "";
                string body = costGate
                    ? AtomText.RenderCostAtomEntry(reward)
                    : AtomText.RenderRewardAtomEntry(reward);
                text.text = fxPrefix + body + more;
            }
            else
            {
                text.text = costGate
                    ? "选中后点击库中的代价原子填入（一般效果行·双侧域·与效果同色，全价 ≤3）"
                    : curse
                        ? fxPrefix.Length > 0
                            ? fxPrefix + "（可再点库追加单个载荷原子——双通道并存）"
                            : "点本槽在右栏选单个载荷原子，或点「载荷效果」行选主动·并列组合效果（两者可并存）"
                        : atomOnly
                            ? "点本槽在右栏选单个奖励原子（原子费×宿主时机系数 ≤6）"
                            : "选中后点击库中的奖励原子填入（单个原子，与第一槽同色且 ≤ 门预算）";
            }
        }

        /// <summary>奖励区参数行：原子表行四参数 des + 每原子目标行/衍生物行/奖励发动下拉
        /// （2026-10-09 下沉定案；持续行随层化退役）——仅手控参数（自由主干/代价门）且已填奖励时显示，
        /// 否则占位与衍生物行隐藏。</summary>
        private void BindRewardRows(RectTransform area, BranchEntryData b, AtomicEffectEntry reward, bool free, bool costGate, bool manualParams,
            Action refreshText)
        {
            var rewardCfg = AtomicEffectTable.GetByHashId(reward?.refId);
            // 传实例（2026-11-06 代价门第二槽修复）：代价原子的锁侧镜像 kinds（如对方牌库）
            // 必须进作用范围行——此前只按表行极性收窄，代价实例锁侧被吞。
            // 2026-11-30 起 domain 亦带锁侧（BindAtomTargetRow 载入归一：空/错侧 → 锁定侧首选项），
            // 与 kinds 同侧一致，des/下拉所见即锁侧。
            // 双通道（2026-11-10 R4）：效果引用单通道时无原子可显示——des 行隐藏，避免残留「—」占位。
            if (reward != null) BindAtomDes(area, rewardCfg, reward);
            else UiKit.FindDeep(area, "des")?.gameObject.SetActive(false);
            if (!(manualParams && reward != null))
            {
                UiKit.FindDeep(area, "placeholder")?.gameObject.SetActive(false);
                UiKit.FindDeep(area, "derivative")?.gameObject.SetActive(false);
                return;
            }

            // 费用指示物（四色增减 8 行）奖励数量钉 1（2026-10-09 定案，见 BindAtomTargetRow/IsAddCostDownRow）；
            // costGate=代价门数量档剔 0（禁整体——A2 定案创作期补闸，2026-11-06）
            BindAtomTargetRow(area, reward, refreshText, pinCountOne: IsAddCostDownRow(rewardCfg),
                costGate: costGate);
            // 奖励位传参（2026-11-20）：召唤衍生物数量恒 1——derivative 行只读展示
            BindAtomDerivativeRow(area, reward, inRewardSlot: true);
            BindRewardActivationDropdown(area, b, free, refreshText);
        }

        /// <summary>奖励发动方式下拉（2026-10-20 定案：奖励=一般效果按自身发动方式发射，主干只管触发判定）：
        /// 仅自由主干（引擎）——代价门不经此档（代价=使用时强制发动）。克隆区内现有下拉代码建
        /// （prefab 不动，同「目标选择」做法）。倒计时不建（2026-10-20 固定触发定案：主干/奖励不拆开
        /// ——归零恒自动直发，tactivate 不适用）。</summary>
        private void BindRewardActivationDropdown(RectTransform area, BranchEntryData b, bool free, Action refreshText)
        {
            var srcDd = free && (BranchEngineKind)b.engine == BranchEngineKind.Countdown
                ? null
                : area.GetComponentInChildren<TMP_Dropdown>(true);
            if (srcDd == null) return;

            var tgo = UnityEngine.Object.Instantiate(srcDd.gameObject, area, false);
            tgo.name = "dd-tactivate";
            var trt = (RectTransform)tgo.transform;
            trt.SetAsLastSibling();
            trt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, trt.rect.width + 50f);
            BindTierDropdown(trt, new[] { -1, 2, 0 }, b.tactivate,
                v =>
                {
                    b.tactivate = v;
                    refreshText();
                },
                "奖励发动：条件达成后奖励按此方式发射——主动=待发由你在响应窗发动（0 费上栈可连锁）；强制=达成即直发；未声明=随主干（旧口径；2026-12-13 三值恢复后奖励不再提供「自动=询问」档，达成即直发=强制）。",
                labelOf: v => v == -1 ? "随主干" : v == 2 ? "主动" : "强制",
                optionDesc: v => v == -1 ? "未声明（默认）：奖励随主干的发动方式（向后兼容旧数据）。"
                    : v == 2 ? "主动：条件达成后奖励待发，由你在响应窗中发动（0 费上栈，可被连锁）。"
                    : "强制：条件达成后奖励立即结算（不经询问/响应窗）。");
        }

        /// <summary>奖励区 editor 参数区：非自由主干恒隐藏（2026-10-06 参数不可控定案；手控形态常显——
        /// 2026-12-09 卡头展开逻辑移除；空槽无参数可编同样隐藏）。显示时接数值输入或给出只读提示。</summary>
        private void BindRewardEditor(RectTransform area, BranchEntryData b, AtomicEffectEntry reward, bool costGate, bool manualParams,
            Action refreshText)
        {
            bool showEditor = manualParams && reward != null;
            var editor = UiKit.FindDeep(area, "editor") as RectTransform;
            if (editor == null) Debug.LogError("[EffectComposer] tpl-reward-slot 缺 editor 参数区——检查 EffectUI.prefab");
            else editor.gameObject.SetActive(showEditor);
            if (editor == null || !showEditor) return;

            var cfg = AtomicEffectTable.GetByHashId(reward.refId);
            // 奖励位召唤（2026-11-20 定案）：数量恒 1——{value} 模板不开放输入
            //（数量锁在 derivative 行只读展示），藏 field-value 防「能改却违规」。
            bool summonReward = IsSummonTokenEntry(reward);
            bool hasValue = !summonReward && (cfg?.Description ?? "").Contains("{value}");
            var valueNode = UiKit.FindDeep(editor, "field-value");
            if (valueNode != null)
            {
                valueNode.gameObject.SetActive(hasValue);
                if (hasValue)
                {
                    var input = valueNode.GetComponent<TMP_InputField>()
                        ?? valueNode.GetComponentInChildren<TMP_InputField>(true);
                    if (input != null) BindRewardValueInput(input, b, reward, costGate, cfg, refreshText);
                }
            }
            if (!hasValue) MakeHint(editor, summonReward
                ? "召唤数量恒 1（2026-11-20 定案——要多个请放并列位）；模板在卡牌合成界面「设置衍生物」选择"
                : "该原子无可调参数（无数值模板）——行为由描述与目标域决定");
        }

        /// <summary>奖励数值输入：整数输入 → 写回 reward.value；代价门两道收口（造成伤害数值上限、
        /// 全价超上限回退上一合法值），改完刷新摘要。</summary>
        private void BindRewardValueInput(TMP_InputField input, BranchEntryData b, AtomicEffectEntry reward, bool costGate,
            AtomicEffectConfig cfg, Action refreshText)
        {
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.text = reward.value.ToString();
            input.onEndEdit.RemoveAllListeners();
            input.onEndEdit.AddListener(_ =>
            {
                if (!int.TryParse(input.text, out var v))
                {
                    input.text = reward.value.ToString();
                    return;
                }
                // 代价=造成伤害（2026-11-29 用户定案）：数值上限 3——伤害 1 点=1 费，
                // 3 点即减免上限 CostDiscountCap；输入直接收口（不靠下方超限回退跳回旧值）
                if (costGate && cfg != null
                    && cfg.EnumName == nameof(AtomicEffectType.DealDamage)
                    && v > CostDiscountCap)
                    v = CostDiscountCap;
                int prev = reward.value;
                reward.value = v;
                if (costGate)
                {
                    // 代价门全价上限（≤CostDiscountCap）——超限回退上一合法值
                    //（同卡组合 BindCostGenerate 口径；全价=逐原子 PayloadUnitGrant）
                    float pts = 0f;
                    foreach (var a in b.then ?? new List<AtomicEffectEntry>()) pts += CostAtomPrice(a);
                    if (pts > CostDiscountCap)
                    {
                        reward.value = prev;
                        input.text = prev.ToString();
                        ShowToast($"代价减免 {pts:0.#} 点超上限（≤{CostDiscountCap}）——参数已回退");
                        return;
                    }
                    input.text = reward.value.ToString(); // 回显收口后的值（如输入 7→3）
                }
                refreshText();
            });
            UiKit.Described(input, ValueFieldDesc);
        }

        /// <summary>奖励区选中态与点击：选中色只跟奖励槽选中走（2026-10-09：焦点蓝与原子槽一致——MarkSelected
        /// 同色；选别处即褪色，编辑器常显不携带色）；整区点击=选中该奖励块（卡头不带按钮——2026-12-09
        /// 展开逻辑移除，卡头点击同样冒泡到本区）。</summary>
        private void BindRewardSelection(RectTransform area, Image img)
        {
            if (_selSlot == SelKind.Reward && _selRewardSlot == 0)
            {
                img.enabled = true; // 防御：组件禁用态强制开启——选中色必可见
                img.color = new Color(70f / 255f, 110f / 255f, 170f / 255f, 0.32f);
            }

            var btn = area.gameObject.GetComponent<Button>();
            if (btn == null)
            {
                btn = area.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.targetGraphic = img;
            }
            btn.onClick.AddListener(() => SelectSlot(SelKind.Reward, 0));
        }

        /// <summary>奖励区校验口径（GuideFrame 红框+禁存；null=合规）：奖励位召唤数量恒 1 → 代价门
        /// （未填 / 全价超上限，存量代价行豁免）→ 附加诅咒/祝福载荷 → 效果引用与原子的互斥 → 奖励未填/
        /// 超数 → 仅原子引擎的 6 费与门槛上限 → 有限分支同色 → 门槛预算。</summary>
        private string RewardSlotZoneError(BranchEntryData b, AtomicEffectEntry reward, bool costGate, bool curse, bool atomOnly)
        {
            // 奖励位召唤数量闸（2026-11-20 定案）：恒 1——Max(1,·) 容忍旧档 value=0/1
            //（运行时 SummonTokenHandler/显示同口径钳 1；AutoFit 渲染归一已收 >1，此处防御
            // 不经 AutoFit 的旁路数据——直改 JSON 后载入即红框）。
            if (reward != null && IsSummonTokenEntry(reward) && Mathf.Max(1, reward.value) != 1)
                return "奖励位召唤数量恒 1（一次只召唤 1 个）——删奖励重点选即复位（要多个请放并列位）";
            if (costGate)
            {
                if (b.then == null || b.then.Count == 0)
                    return "代价未填——点本区选中后到右栏挑一个代价原子（一般效果行·双侧域·与效果同色，减免 ≤3）";
                // 代价门全价=逐原子 PayloadUnitGrant（与卡级代价行 CostRowPrice 同锚）；
                // 存量代价行未改动（与合成快照一致）豁免——绕过UI数据可超上限，零漂移往返
                if (CostGateUnchanged(b.then)) return null;
                float pts = 0f;
                foreach (var a in b.then) pts += CostAtomPrice(a);
                return pts > CostDiscountCap
                    ? $"代价减免 {pts:0.#} 点超上限（≤{CostDiscountCap}）——调低数值或换原子"
                    : null;
            }

            if (curse)
            {
                // 双通道：原子 Then（≤1）+ 主动·并列效果引用（branch.effectId / legacy atom.str）
                var err = CursePayloadError(FirstKind0Atom(), (BranchEngineKind)b.engine);
                if (err != null) return err;
                if (b.then != null && b.then.Count > 1)
                    return "载荷原子超过 1 个——附加诅咒/祝福只收单个原子（并列组合请用效果引用）";
                return null;
            }

            if (!string.IsNullOrEmpty(b.effectId))
                return atomOnly
                    ? "前 6 引擎奖励只收单个原子——删除 effectId（组合效果请用并列/有限分支/光环）"
                    : "有限分支第二槽只收原子——组合效果请放进第一槽或改用自由分支";

            if (b.then == null || b.then.Count == 0)
                return atomOnly
                    ? "奖励未填——点本区选中后到右栏挑一个奖励原子（原子费×宿主时机系数 ≤6）"
                    : "奖励未填——点本区选中后到右栏挑一个奖励原子（与第一槽同色，≤门槛预算）";
            if (b.then.Count > 1)
                return "奖励原子超过 1 个——本槽只收单个原子";

            if (atomOnly)
            {
                var inst = CardEffectConverter.ConvertAtomForUI(b.then[0]);
                var insts = inst == null ? new List<AtomicEffectInstance>() : new List<AtomicEffectInstance> { inst };
                var timing = (TriggerTiming)_graph.header.TriggerTiming;
                float cost = CostDerivationService.EngineRewardCost(insts, timing);
                if (cost > FreeBranchFeeCap)
                    return $"奖励超出 6 费上限（{cost:0.#}/6，基础原子费）——换更便宜的原子";
                int engineCap = ComposerCatalog.EngineThresholdCap((BranchEngineKind)b.engine);
                if (engineCap > 0)
                {
                    int x = CostDerivationService.EngineRewardThreshold(insts, timing);
                    if (x > engineCap)
                        return $"{ComposerCatalog.EngineZhOf((BranchEngineKind)b.engine)}门槛 x={x} 超过引擎自身上限 {engineCap}"
                               + "——条件永远不可达（死档）；请降奖励数值或换更便宜的原子";
                }
                return null;
            }

            if (_mode == ComposeMode.LimitedBranch)
            {
                var cfg = AtomicEffectTable.GetByHashId(b.then[0].refId);
                if (!RewardColorAllowed(new LibPayload(default, cfg), CostGateColors()))
                {
                    var colors = CostGateColors();
                    return "奖励原子与第一槽不同色——只能加第一槽包含的颜色（当前："
                           + (colors.Count == 0 ? "无彩" : string.Join("/", colors.Select(ManaTypeNames.ZhNameOf))) + "）";
                }
            }
            int cap = RewardCapOf(b);
            float rewardCost = RewardCost(b.then[0]);
            return rewardCost > cap
                ? $"奖励超出门槛预算（{rewardCost:0.#}/{cap}）——换更便宜的原子"
                : null;
        }

        /// <summary>非自由主干（局面门/产出条件，2026-10-06 定案）奖励参数自动生成——玩家不可控：
        /// 该类奖励预算恒 1/2/3，数值=推导费不超预算的最大整数（锚价随值线性单调，自 1 上探；零锚价行回落 1）、
        /// 随机幅度清零。渲染期统一归一（落槽/换门缩预算/载入旧数据三路同口）。
        /// 自由主干（引擎）预算可达 9/无上限——维持手控，不经此函数。
        /// **奖励位召唤（2026-11-20 定案，全形态含引擎）：数量恒 1**——不上探预算、随机清零；
        /// >1 收 1（渲染归一——此前自由位可手输多只的旧数据载入即复位），value=0/1 旧档原样保留
        ///（运行时 Max(1,·) 同口径，拍板容忍 0/1、不重写）。</summary>
        private static void AutoFitRewardParams(AtomicEffectEntry reward, BranchEntryData b)
        {
            if (reward == null || b == null) return;
            // 召唤分支须在引擎早退**之前**——引擎位召唤同样锁 1（此前数学上恒落 1 属巧合，
            // 显式化防未来模板单价/预算表变化破坏；模板费+2≤上限的复检在卡合成绑定与装载期）。
            var summonRow = AtomicEffectTable.GetByHashId(reward.refId);
            if (summonRow != null && summonRow.EnumName == nameof(AtomicEffectType.SummonToken))
            {
                reward.amp = 0f;
                if (reward.value > 1) reward.value = 1;
                return;
            }
            if ((BranchSettleKind)b.settle == BranchSettleKind.Engine) return;
            int budget = BranchBudget(b);
            if (budget < 0) return;
            reward.amp = 0f; // 随机幅度=参数之一——自动生成恒 0
            var cfg = AtomicEffectTable.GetByHashId(reward.refId);
            if (cfg == null || !(cfg.Description ?? "").Contains("{value}")) return;
            reward.value = 1;
            if (RewardCost(reward) <= 0f) return; // 零锚价行——数值不参与预算，维持默认 1
            int best = 1;
            for (int v = 2; v <= 99; v++)
            {
                reward.value = v;
                if (RewardCost(reward) > budget) break;
                best = v;
            }
            reward.value = best;
        }

        private static void MakeReadonlyStepBadge(RectTransform slot, EffectStepData step)
        {
            var badge = UiKit.Column("readonly", slot, spacing: 2f, pad: 6f);
            var bg = badge.gameObject.AddComponent<Image>();
            bg.sprite = UiKit.RoundedSprite;
            bg.type = Image.Type.Sliced;
            bg.color = UiStyle.PanelBg;
            UiKit.Size(badge, fw: 1f);
            var text = UiKit.Label("text", badge, step.kind == 2
                ? $"抉择步骤（kind=2）——2026-10-31 P12 已退役：法术多主动效果在施放时择一，此遗留数据不生效"
                : $"步骤 kind={step.kind}（只读）",
                RowSmallSize, UiStyle.TextBody, wrap: true);
            UiKit.Size(text, fw: 1f);
        }
    }
}
