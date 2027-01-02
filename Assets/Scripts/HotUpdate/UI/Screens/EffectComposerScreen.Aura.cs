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
    /// <summary>建筑光环界面绑定。局部固定距离一，全局按阵营和目标域。</summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // 光环模式随效果保存。


        /// <summary>从已有模板绑定光环编辑控件，局部光环无需选择方向。</summary>
        private void MakeAuraPanel(RectTransform parent)
        {
            var h = _graph.header;
            var slot = UiKit.CloneTemplate("tpl-aura-slot", _slotArea.Content);
            if (slot == null)
            {
                Debug.LogError("[EffectComposer] 缺 tpl-aura-slot 光环槽模板——光环槽区跳过（校验区随缺）；检查 EffectUI.prefab");
                return;
            }
            foreach (var ol in slot.GetComponents<Outline>()) UnityEngine.Object.Destroy(ol);
            var slotImg = slot.GetComponent<Image>();
            if (slotImg != null) slotImg.raycastTarget = true; // 整槽可点（选中）
            var auraTitle = UiKit.FindDeep(slot, "slot-title")?.GetComponent<TMP_Text>();
            if (auraTitle == null) Debug.LogError("[EffectComposer] tpl-aura-slot 缺 slot-title——检查 EffectUI.prefab");
            else { auraTitle.text = _mode == ComposeMode.RangeAura ? "全局光环（仪典/属性降低）" : "光环槽（增益条目）"; UiKit.Size(auraTitle, fw: 1f); }
            MarkSelected(slot, SelKind.Parallel, 0);
            SelectOnClick(slot, SelKind.Parallel, 0, false);

            if (_mode == ComposeMode.RangeAura)
            {
                BuildRangeAuraFace(parent, slot, h);
                return;
            }
            BuildLinkAuraEntries(parent, slot, h);
            h.ArrowDirections = 0;
            // 校验：至少一条有效光环内容 + 关键词条目须位 5 可挂 + 效果引用须可授予（仪典唯一性属规则光环面）
            _slotZones.Add(MakeZone(slot, () =>
            {
                if (ValidAuraCount(h.LinkAuras) == 0)
                    return "请选择一项局部光环";
                if (ValidAuraCount(h.LinkAuras) > 1) return "每个建筑只能选择一项光环";
                foreach (var a in h.LinkAuras)
                {
                    if (a == null) continue;
                    if (!string.IsNullOrEmpty(a.keyword)
                        && !ComposerCatalog.IsAuraMountableKeyword(a.keyword))
                        return $"关键词「{a.keyword}」不可作光环——表行标「不可作为局部光环」"
                             + "，请改选其他关键词";
                    // 效果引用条目（2026-11-05）：悬空/资格不符拦截（AuraGrantRejectReason 单源；
                    // Get 不告警防校验循环刷屏，装载闸有 Warn 兜底）
                    if (!string.IsNullOrEmpty(a.effectRef))
                    {
                        var dto = EffectsLibrary.Get(a.effectRef);
                        var reject = dto == null ? "引用不在效果库（悬空——效果可能已被删除）"
                            : EffectEligibility.AuraGrantRejectReason(EffectSlim.ToCardEffect(dto));
                        if (reject != null)
                            return $"效果「{a.effectRef}」{reject}——请改选效果库中的可授予效果";
                    }
                }
                return null;
            }));
        }
        /// <summary>全局光环面（MakeAuraPanel 的 RangeAura 分支；2026-10-30 属性降低入全局光环）：仪典步 +
        /// 负属性条目（无箭头）。</summary>
        private void BuildRangeAuraFace(RectTransform parent, RectTransform slot, CardEffectData h)
        {
            h.ArrowDirections = 0; // 全局光环恒无箭头（仪典按作用面、属性降低按对方侧——写盘一致）
            h.LinkAuras ??= new List<LinkAuraData>();
            // 条目归属归一：本面只留负属性条目（增益/关键词条目属局部光环——防御旧档/旁路），
            // scope 恒对方（3）——极性 −1 单侧口径
            if (h.LinkAuras.Count > 0)
            {
                h.LinkAuras = h.LinkAuras.Where(a => a != null
                    && !string.IsNullOrEmpty(a.stat) && a.value < 0).ToList();
                foreach (var a in h.LinkAuras) a.scope = 3;
            }
            MakeHint(parent, "全局光环由建筑提供，按规定阵营生效。建筑离场时失效");
            int ritual = 0, foreign = 0;
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) { if (s != null) foreign++; continue; }
                if (!IsRitualStepRow(AtomicEffectTable.GetByHashId(s.atomic.refId))) { foreign++; continue; }
                if (ritual == 0) MakeAuraRuleCard(slot, s.atomic); // 仪典卡=摘要+作用面（光环专用卡）
                ritual++;
            }
            for (int i = 0; i < h.LinkAuras.Count; i++)
                MakeAuraEntryCard(slot, i); // 属性降低条目卡（数值可调——恒负、恒对方）
            if (ritual == 0 && h.LinkAuras.Count == 0)
                MakeHint(slot, "尚无内容——右侧仪典库/属性降低条目点击选择（新选即替换）");
            else if (ritual > 1)
                MakeHint(slot, $"已装 {ritual} 条仪典——通常一条就够；同名光环在场时，带同 ID 光环的卡"
                    + "无法使用（多的会用不出去，但不会被送入除外区）");
            if (foreign > 0)
                MakeHint(slot, $"另有 {foreign} 步非仪典内容（历史数据）——本面不展示，保存时原样保留");
            _slotZones.Add(MakeZone(slot, () => RuleAtomCount(_graph) == 0 && ValidAuraCount(h.LinkAuras) == 0
                ? "全局光环至少配一条仪典或属性降低条目——右侧点击选择" : null));
        }
        /// <summary>局部光环面条目段（MakeAuraPanel 的连接面；2026-10-30 只留增益）：增益/关键词/效果条目卡
        ///（仪典/属性降低不入——切「全局光环」配）。</summary>
        private void BuildLinkAuraEntries(RectTransform parent, RectTransform slot, CardEffectData h)
        {
            MakeHint(parent, "建筑周围六个相邻格中的己方生物获得增益。移出范围或建筑离场时失去增益");
            h.LinkAuras ??= new List<LinkAuraData>();
            // 局部固定距离一，按六邻格内合法目标投递。
            if (h.LinkAuras.Count > 0)
            {
                h.LinkAuras = h.LinkAuras.Where(a => a != null
                    && (string.IsNullOrEmpty(a.stat) || a.value > 0)).ToList();
                foreach (var a in h.LinkAuras) a.scope = 0;
            }
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
                if (s?.kind == 0 && s.atomic != null)
                    MakeReadonlyStepBadge(slot, s); // 历史仪典/原子步只读（连接面不编辑——切全局光环处理）
            for (int i = 0; i < h.LinkAuras.Count; i++)
                MakeAuraEntryCard(slot, i);
            if (h.LinkAuras.Count == 0)
                MakeHint(slot, "尚无光环——右侧增益库点击选择（属性/关键词/效果；新选即替换旧选）");
            MakeHint(slot, "局部光环覆盖六个相邻格内的合法目标，按覆盖范围和内容计费");
        }
        /// <summary>steps 中的规则光环原子数（光环槽内仪典计数——全局唯一提醒用）。</summary>
        private static int RuleAtomCount(EffectGraphData g)
        {
            int n = 0;
            foreach (var s in g?.steps ?? new List<EffectStepData>())
                if (s?.kind == 0 && s.atomic != null && IsRuleAuraRow(AtomicEffectTable.GetByHashId(s.atomic.refId))) n++;
            return n;
        }

        /// <summary>有效光环条目数（stat/keyword/effectRef 至少一项非空——2026-11-05 效果光环扩三空）。</summary>
        private static int ValidAuraCount(List<LinkAuraData> auras)
            => auras?.Count(a => a != null && (!string.IsNullOrEmpty(a.stat) || !string.IsNullOrEmpty(a.keyword)
                                              || !string.IsNullOrEmpty(a.effectRef))) ?? 0;

        /// <summary>光环卡克隆源（2026-10-07 光环专用卡）：tpl-aura-slot 内 pristine aura-card——
        /// head 摘要(text+del) + field-value 数值 + aura-duration 行(placeholder 标签 + aura-kinds 下拉)。
        /// 缺卡 LogError 返回 null——不代码补建。</summary>
        private RectTransform CloneAuraCard(RectTransform slot)
        {
            var tplCard = _slotArea.Content.Find("tpl-aura-slot")?.Find("aura-card") as RectTransform;
            var card = tplCard != null
                ? UnityEngine.Object.Instantiate(tplCard, slot, false) as RectTransform
                : null;
            if (card == null)
            {
                Debug.LogError("[EffectComposer] tpl-aura-slot 缺 aura-card——本卡跳过；检查 EffectUI.prefab");
                return null;
            }
            card.gameObject.SetActive(true);
            return card;
        }

        /// <summary>仪典卡（光环专用）：aura-card 摘要+删除——仪典无参数（field-value/种类行隐藏）；
        /// 普通原子卡（atom-card）不再进光环槽（2026-10-07 不混用定案）。</summary>
        private void MakeAuraRuleCard(RectTransform slot, AtomicEffectEntry atom)
        {
            var card = CloneAuraCard(slot);
            if (card == null) return;
            var text = UiKit.FindDeep(card, "text")?.GetComponent<TMP_Text>();
            if (text == null) Debug.LogError("[EffectComposer] aura-card 缺 text 摘要文本——检查 EffectUI.prefab");
            else
            {
                text.text = "◈ " + AtomText.RenderAtomEntry(atom, _graph.header);
                UiKit.Size(text, fw: 1f);
            }
            var head = UiKit.FindDeep(card, "head");
            var delNode = head != null ? UiKit.FindDeep(head, "del") : null;
            if (delNode == null) Debug.LogError("[EffectComposer] aura-card 缺 del——仪典不可删；检查 EffectUI.prefab");
            else BindCardButton(delNode, "删除", true, () => RemoveAtom(SelKind.Parallel, 0));
            UiKit.FindDeep(card, "field-value")?.gameObject.SetActive(false); // 仪典无数值

            // 仪典作用范围（2026-10-09 设置盒拆除迁入 actuating-range 行）：绑 step.atomic.value
            //（RuleAuraScope 序=方向码−1；选项极性门控——2026-11-06 定案翻转：极性 0 行只能双方、
            // ±1 行=极性单侧+双方两档，缺省双方=表价档）——原 BindAuraScopeSettings/dd-kinds 复用退役；
            // 仪典无「含角色」概念——player Toggle 恒隐（prefab 未烘焙亦不报缺）
            var range = UiKit.FindDeep(card, "actuating-range") as RectTransform;
            var rangeDd = range != null ? UiKit.FindDeep(range, "aura-kinds")?.GetComponent<TMP_Dropdown>() : null;
            var rcfg = AtomicEffectTable.GetByHashId(atom?.refId);
            float ritualPol = Mathf.Clamp(rcfg?.Polarity ?? 0f, -1f, 1f);
            if (rcfg != null && Mathf.Abs(ritualPol) < 0.5f)
            {
                // 极性 0 行（2026-11-06 定案）：只能作用于双方——实例 value 恒写 Both、
                // 隐藏作用范围下拉行（表价即实价，无单侧档）
                atom.value = (int)RuleAuraScope.Both;
                if (range != null) range.gameObject.SetActive(false);
            }
            else if (range == null || rangeDd == null || rcfg == null)
            {
                Debug.LogError("[EffectComposer] 仪典卡缺 actuating-range/aura-kinds 或表行——作用范围不可编；检查 EffectUI.prefab");
            }
            else
            {
                UiKit.FindDeep(range, "player")?.gameObject.SetActive(false);
                var opts = AllowedScopesOfPolarity(rcfg.Polarity); // ±1 行：{极性单侧, 双方}
                int cur = atom.value + 1; // RuleAuraScope 序 → 方向码
                if (!opts.Contains(cur)) cur = opts.Contains(2) ? 2 : opts[opts.Count - 1]; // 存量旧档值回落双方=表价档
                atom.value = cur - 1;

                rangeDd.ClearOptions();
                rangeDd.AddOptions(opts.Select(LinkScopeZh).ToList());
                rangeDd.SetValueWithoutNotify(Mathf.Max(0, opts.IndexOf(cur)));
                rangeDd.RefreshShownValue();
                rangeDd.onValueChanged.RemoveAllListeners();
                rangeDd.onValueChanged.AddListener(i =>
                {
                    int v = opts[Mathf.Clamp(i, 0, opts.Count - 1)];
                    if (v > 0) atom.value = v - 1;
                    BindAtomDes(card, rcfg, atom); // des 的作用范围随选择刷新
                    RefreshName(); // 范围影响计价——费用预览随改随刷
                });
                UiKit.DescribedOptions(rangeDd,
                    "作用范围：仪典对哪一侧生效——表价按对称双方校准；极性 0 行恒双方，±1 行可收窄单侧。",
                    i =>
                    {
                        if (i < 0 || i >= opts.Count) return null;
                        int v = opts[i];
                        return v == 1 ? "己方：只为你（光环控制者）一侧生效（单侧档计价 ×1.5）。"
                            : v == 3 ? "对方：只为对手一侧生效（单侧档计价 ×1.5）。"
                            : "双方：两侧都生效（对称面，表价即实价——缺省档）。";
                    });
            }

            // des 放最后：作用范围已归一（RuleAuraScope）——读 atom.value，不读 Domain
            BindAtomDes(card, AtomicEffectTable.GetByHashId(atom?.refId), atom);
        }

        /// <summary>局部光环不保存方向。</summary>
        private void MakeAuraEntryCard(RectTransform slot, int index)
        {
            var aura = _graph.header.LinkAuras[index];
            var card = CloneAuraCard(slot);
            if (card == null) return;
            bool isStat = !string.IsNullOrEmpty(aura.stat);
            bool field = _mode == ComposeMode.RangeAura; // 全局光环面：属性降低条目（恒负·恒对方）

            // 局部按阵营过滤，全局按作用域。
            UiKit.FindDeep(card, "des")?.gameObject.SetActive(false);

            var head = UiKit.FindDeep(card, "head");
            var text = UiKit.FindDeep(card, "text")?.GetComponent<TMP_Text>();
            if (text == null) Debug.LogError("[EffectComposer] aura-card 缺 text 摘要文本——检查 EffectUI.prefab");
            if (text != null) UiKit.Size(text, fw: 1f);
            void RefreshText()
            {
                if (text != null) text.text = AuraEntryText(aura);
                RefreshName(); // 顶栏费用（AuraTopCostText 同源）随条目改动刷新
                ValidateZones();
            }
            RefreshText();

            var delNode = head != null ? UiKit.FindDeep(head, "del") : null;
            if (delNode == null) Debug.LogError("[EffectComposer] aura-card 缺 del——条目不可删；检查 EffectUI.prefab");
            else BindCardButton(delNode, "删除", true, () =>
            {
                _graph.header.LinkAuras.RemoveAt(index);
                RefreshSlots();
            });

            // ---- 数值（属性条目）：连接面恒正（只留增益，≤0 收 1）；场地面恒负（≤−1 收 −1） ----
            var valNode = UiKit.FindDeep(card, "field-value");
            if (valNode == null) Debug.LogError("[EffectComposer] aura-card 缺 field-value——检查 EffectUI.prefab");
            else
            {
                valNode.gameObject.SetActive(isStat);
                if (isStat)
                {
                    var input = valNode.GetComponentInChildren<TMP_InputField>(true);
                    if (input != null)
                    {
                        input.contentType = TMP_InputField.ContentType.IntegerNumber;
                        input.text = aura.value.ToString();
                        input.onEndEdit.RemoveAllListeners();
                        input.onEndEdit.AddListener(_ =>
                        {
                            if (int.TryParse(input.text, out var v))
                            {
                                aura.value = field ? Math.Min(v, -1) : Math.Max(v, 1);
                                RefreshSlots();
                            }
                            else input.text = aura.value.ToString();
                        });
                        UiKit.Described(input, field
                            ? "数值：受光环影响的对方生物持续降低的量——恒为负数（至少 −1），数值越大降得越多；"
                              + "双方各挂一份时叠加生效。"
                            : "相邻己方生物获得的属性加成。不同来源可叠加");
                    }
                }
            }

            // 局部范围码为零，全局使用非零阵营码。
            aura.scope = field ? 3 : 0;
            UiKit.FindDeep(card, "actuating-range")?.gameObject.SetActive(false);
        }

        /// <summary>条目摘要（2026-10-08 作用面版）：作用面档=【范围】前缀；
        /// 属性=「属性：攻击 +1」（Both=属性——攻生同值 ±1/±1）；关键词=「关键词：帷幕」（库外脏值直显 id）；
        /// 效果（2026-11-05 效果光环）=「效果：名」（库外悬空直显 id）。
        /// 含角色尾注已随 2026-10-09 裁定退役（关键词条目恒含角色，不再逐条目标注）。</summary>
        private static string AuraEntryText(LinkAuraData aura)
        {
            if (aura == null) return "（空条目）";
            string scopeZh = aura.scope > 0 ? $"【{LinkScopeZh(aura.scope)}】" : "";
            if (!string.IsNullOrEmpty(aura.stat))
                return $"{scopeZh}属性：{StatZhOf(aura.stat)} {(aura.value >= 0 ? "+" : "")}{aura.value}";
            if (!string.IsNullOrEmpty(aura.effectRef))
                return $"{scopeZh}效果：{EffectsLibrary.Get(aura.effectRef)?.name ?? aura.effectRef}";
            var c = ComposerCatalog.AuraKeywordChoices().FirstOrDefault(k => k.id == aura.keyword);
            return $"{scopeZh}关键词：{c.label ?? aura.keyword ?? "？"}";
        }

        /// <summary>切换光环类型时重置旧范围数据。</summary>
        private CardData AuraPreviewCard()
        {
            var h = _graph.header;
            return new CardData
            {
                CardName = "AURA_PREVIEW",
                Supertype = Cardtype.Enchantment,
                ArrowDirections = HexDirection.None,
                LinkAuras = h.LinkAuras != null && h.LinkAuras.Count > 0
                    ? new List<LinkAuraData>(h.LinkAuras) : new List<LinkAuraData>(),
            };
        }
    }
}
