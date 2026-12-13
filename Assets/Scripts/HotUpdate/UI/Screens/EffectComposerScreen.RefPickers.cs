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
    /// EffectComposerScreen·引用选择控件：召唤数量/引用卡/载荷效果/分支奖励效果四类字段绑定与选择弹层，
    /// 含附加诅咒载荷校验。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>CardRef 行选择控件（2026-10-31 阶段C）：InputField 退化为只读显示位
        ///（已选=卡名缩略+ID，未选=占位提示），点按本体开卡牌选择弹层。</summary>
        /// <summary>召唤数量输入（2026-11-18）：走 atom.value（任意正整数），与 target count 的
        /// 1/2/3 档完全分开——效果组合期不选召唤对象，只改数量/时机。
        /// 奖励位（2026-11-20 定案）：数量恒 1——只读展示（显示口径 Max(1,·) 与运行时
        /// SummonTokenHandler 同源钳 1），**不回写 atom.value**（旧档 value=0 原样保留，拍板容忍 0/1）；
        /// 数量违规（value>1）由槽区 zone 红框拦，不在此静默改数。</summary>
        private void BindSummonQuantityField(RectTransform row, AtomicEffectEntry atom, bool inRewardSlot)
        {
            var field = UiKit.FindDeep(row, "InputField")?.GetComponentInChildren<TMP_InputField>(true);
            if (field == null)
            {
                Debug.LogError("[EffectComposer] derivative 行缺 InputField——召唤数量不可编；检查 EffectUI.prefab");
                return;
            }
            field.gameObject.SetActive(true);
            field.contentType = TMP_InputField.ContentType.IntegerNumber;
            int value = Mathf.Max(1, atom.value);
            if (inRewardSlot)
            {
                field.readOnly = true;
                field.interactable = false;
                field.SetTextWithoutNotify("1");
                field.onValueChanged.RemoveAllListeners();
                UiKit.Described(field, "召唤数量（奖励位）：恒 1——一次只召唤 1 个衍生物（2026-11-20 定案）；"
                                       + "要一次召唤多个请把召唤放并列位（数量任意正整数）。"
                                       + "模板在卡牌合成界面「设置衍生物」选择（受该分支奖励上限约束）。");
                return;
            }
            field.readOnly = false;
            field.interactable = true;
            field.SetTextWithoutNotify(value.ToString());
            field.onValueChanged.RemoveAllListeners();
            field.onValueChanged.AddListener(text =>
            {
                if (int.TryParse(text, out var v) && v >= 1) atom.value = v;
            });
            UiKit.Described(field, "召唤数量（value）：任意正整数——一次召唤几个衍生物；"
                                   + "这里的 1/2/3 不是目标数量档（target count），两者独立。");
        }

        private void BindCardRefField(RectTransform row, AtomicEffectEntry atom, bool creatureOnly)
        {
            var idField = UiKit.FindDeep(row, "InputField")?.GetComponentInChildren<TMP_InputField>(true);
            if (idField == null)
            {
                Debug.LogError("[EffectComposer] derivative 行缺 InputField——引用卡不可选；检查 EffectUI.prefab");
                return;
            }
            idField.interactable = false;
            idField.readOnly = true;
            RefreshCardRefField(idField, atom.str, creatureOnly);
            BindInputFieldTap(idField, () => OpenCardRefPicker(atom, creatureOnly,
                () => RefreshCardRefField(idField, atom.str, creatureOnly)));
            UiKit.Described(idField, creatureOnly
                ? "选择卡牌（召唤衍生物）：指向一张真实生物/结界卡——实例=该卡全参数复制、恒落战场。"
                  + "未选则保存被拦（与装载期校验同口径）。"
                : "选择卡牌（变形/模拟/诅咒/祝福载荷）：指向一张真实生物或结界卡——选中写卡 ID 进原子。"
                  + "未选则保存被拦（与装载期校验同口径）。");
        }

        /// <summary>引用卡显示位刷新：已选=卡名缩略（ID 备查·断链照实报）；未选=占位提示。</summary>
        private static void RefreshCardRefField(TMP_InputField field, string str, bool creatureOnly)
        {
            CardData picked = string.IsNullOrEmpty(str) ? null : CardCatalog.GetById(str);
            field.SetTextWithoutNotify(picked != null
                ? $"已选：{(string.IsNullOrEmpty(picked.CardName) ? picked.ID : picked.CardName)}"
                : "");
            if (field.placeholder is TMP_Text ph)
                ph.text = string.IsNullOrEmpty(str)
                    ? (creatureOnly ? "（未选——点此选择生物/结界卡）" : "（未选——点此选择生物/结界卡）")
                    : (picked == null ? $"[断链] {str}" : $"（点此重选·现 {str}）");
        }

        /// <summary>卡牌选择弹层（2026-10-31 阶段C；2026-11-18 放宽）：
        /// 召唤/变形模板可生物或结界；模板不再排除衍生物模板/教学/训练，费用不再要求 ≥1；
        /// 仍要求不带代价且不嵌套引用卡槽（TokenTemplateCandidateOk 单源）。</summary>
        private UiKit.Modal _cardRefModal;

        private void OpenCardRefPicker(AtomicEffectEntry atom, bool creatureOnly, Action onPicked)
        {
            if (_cardRefModal != null) { _cardRefModal.Close(); _cardRefModal = null; } // 重复点开=换卡窗
            bool tokenSlotAtom = IsSummonTokenEntry(atom) || IsGrantMorphEntry(atom);
            var rowName = AtomicEffectTable.GetByHashId(atom?.refId)?.DisplayName ?? "引用卡";
            var modal = UiKit.ModalBox(Root, $"选择卡牌——{rowName}（{(tokenSlotAtom ? "生物/结界" : (creatureOnly ? "仅生物" : "生物/结界"))}）",
                width: 660f, height: 600f);
            _cardRefModal = modal;

            var searchRow = UiKit.Row("search", modal.Panel, spacing: 8f);
            UiKit.Size(UiKit.Label("lbl", searchRow, "搜索：", 13, UiStyle.TextSecondary), w: 40f);
            var searchField = UiKit.InputField("input", searchRow, "卡名 / ID 关键词", "",
                width: 400f);
            UiKit.Button("btn-close", searchRow, "关闭", () =>
            {
                _cardRefModal?.Close();
                _cardRefModal = null;
            }, height: 30f, fontSize: 13);

            var scroll = UiKit.ScrollColumn("list", modal.Panel);
            UiKit.Size(scroll.Rect, fw: 1f, fh: 1f);

            void Rebuild()
            {
                for (int i = scroll.Content.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.Destroy(scroll.Content.GetChild(i).gameObject);
                string key = (searchField.text ?? "").Trim();
                var candidates = CardSorter.Sort(CardCatalog.LoadAll()
                        .Where(c => tokenSlotAtom
                            ? DeckTokenSupport.TokenTemplateCandidateOk(c, creatureOnly)
                            : CardRefCandidateOk(c, creatureOnly))
                        .Where(c => string.IsNullOrEmpty(key)
                                    || (c.CardName ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)
                                    || (c.ID ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                const int cap = 150;
                int shown = 0;
                foreach (var card in candidates)
                {
                    if (shown++ >= cap) break;
                    var pick = card;
                    var line = UiKit.Row("card-" + pick.ID, scroll.Content, spacing: 8f);
                    UiKit.Size(UiKit.Label("cost", line, ((int)pick.TotalCost).ToString(), 13, UiStyle.TextFaint), w: 30f);
                    UiKit.Size(UiKit.Label("name", line,
                        string.IsNullOrEmpty(pick.CardName) ? pick.ID : pick.CardName, 13), w: 200f);
                    UiKit.Size(UiKit.Label("meta", line, CardRefMetaOf(pick), 12, UiStyle.TextFaint), fw: 1f);
                    bool current = atom.str == pick.ID;
                    UiKit.Button("btn-pick", line, current ? "已选 √" : "选择", () =>
                    {
                        atom.str = pick.ID;
                        RefreshSlots(); // 摘要（{引用卡}→卡名）与装载校验随写刷新
                        onPicked?.Invoke();
                        _cardRefModal?.Close();
                        _cardRefModal = null;
                    }, bg: current ? UiStyle.SelectedRowBg : null, height: 30f, fontSize: 13);
                }
                UiKit.Label("count", scroll.Content,
                    candidates.Count == 0
                        ? "（无匹配卡——换关键词）"
                        : shown < candidates.Count ? $"共 {candidates.Count} 张，仅列前 {cap} 张——用搜索缩小范围"
                        : $"共 {candidates.Count} 张", 12, UiStyle.TextHint);
            }

            searchField.onValueChanged.RemoveAllListeners();
            searchField.onValueChanged.AddListener(_ => Rebuild());
            Rebuild();
        }

        /// <summary>选择器候选资格（2026-10-31 阶段C；2026-11-18 召唤/变形改走
        /// TokenTemplateCandidateOk）：非召唤/变形引用卡——剔除衍生物模板（IsTokenTemplate）、
        /// 教学卡与训练卡（2026-11-03 分家：训练池不可见）。</summary>
        private static bool CardRefCandidateOk(CardData card, bool creatureOnly)
        {
            if (card == null || string.IsNullOrEmpty(card.ID) || card.IsTokenTemplate) return false;
            if (CardCatalog.IsTeachingCard(card)) return false;
            if (CardCatalog.IsTrainingCard(card)) return false;
            return creatureOnly
                ? card.Supertype == Cardtype.Creature
                : card.Supertype == Cardtype.Creature || card.Supertype == Cardtype.Enchantment;
        }

        // ======================================== 附加诅咒/祝福·载荷效果（2026-11-06 载荷效果化） ========================================

        /// <summary>当前主干是否为附加诅咒/附加祝福引擎（载荷=效果引用通道）。</summary>
        private static bool IsCurseEngine(BranchEngineKind kind)
            => kind == BranchEngineKind.CurseOnDraw || kind == BranchEngineKind.BlessingOnDraw;

        /// <summary>附加诅咒/祝福载荷校验（2026-11-10 双通道）：原子 Then（≤1）与主动·并列效果引用
        /// 至少一个；效果引用须解析成功、主动、极性匹配（祝福+1/诅咒−1）、并列形状。null=合规。
        /// 槽区校验与 ZonesAllValid 共用；装载期 ValidateAtomParams 同口径兜底直改 JSON。</summary>
        private static string CursePayloadError(AtomicEffectEntry atom, BranchEngineKind kind)
        {
            bool blessing = kind == BranchEngineKind.BlessingOnDraw;
            var b = atom?.branch;
            var fx = !string.IsNullOrEmpty(b?.effectId) ? b.effectId : atom?.str;
            bool hasAtom = b?.then != null && b.then.Count > 0;
            if (!hasAtom && string.IsNullOrEmpty(fx))
                return blessing
                    ? "附加祝福：载荷=单个原子 和/或 主动·极性+1 的并列效果——点本槽选原子，或点「载荷效果」行选组合效果"
                    : "附加诅咒：载荷=单个原子 和/或 主动·极性−1 的并列效果——点本槽选原子，或点「载荷效果」行选组合效果";
            if (b?.then != null && b.then.Count > 1)
                return $"载荷原子 {b.then.Count} 个——附加诅咒/祝福只收单个原子（并列组合请用效果引用）";
            if (hasAtom)
            {
                var row = AtomicEffectTable.GetByHashId(b.then[0]?.refId);
                if (row == null) return $"载荷原子 {b.then[0]?.refId} 不在原子表——请改选";
                if (!ComposerCatalog.CanBeRewardRow(row)) return $"载荷原子 {row.DisplayName} 无奖励资格——请改选";
                bool positive = row.Polarity >= 0.5f, negative = row.Polarity <= -0.5f;
                if ((blessing && !positive) || (!blessing && !negative))
                    return $"载荷原子 {row.DisplayName} 极性不匹配（祝福只收 +1 / 诅咒只收 −1）——请改选";
            }
            if (string.IsNullOrEmpty(fx)) return null;
            var data = EffectsLibrary.Resolve(fx);
            if (data == null) return $"载荷效果 '{fx}' 不在效果库（悬空——效果可能已被删除），请改选";
            var rowCfg = AtomicEffectTable.GetByHashId(atom.refId);
            var reason = EffectEligibility.CursePayloadRejectReason(data, rowCfg?.Polarity ?? 0f)
                         ?? EffectEligibility.BranchRewardRejectReason(data);
            return reason != null ? $"载荷效果 '{fx}' {reason}——请改选" : null;
        }

        /// <summary>EffectRef 行选择控件（2026-11-06 载荷效果化）：InputField 只读显示位
        ///（已选=效果名+ID，未选=占位提示），点按开载荷效果选择弹层。资格单源
        /// EffectEligibility.CursePayloadRejectReason——只列主动效果且极性匹配引擎行
        ///（附加祝福=+1 给自己 / 附加诅咒=−1 给对手）。</summary>
        private void BindEffectRefField(RectTransform row, AtomicEffectEntry atom)
        {
            var idField = UiKit.FindDeep(row, "InputField")?.GetComponentInChildren<TMP_InputField>(true);
            if (idField == null)
            {
                Debug.LogError("[EffectComposer] derivative 行缺 InputField——载荷效果不可选；检查 EffectUI.prefab");
                return;
            }
            var cfg = AtomicEffectTable.GetByHashId(atom?.refId);
            float polarity = cfg?.Polarity ?? 0f;
            idField.interactable = false;
            idField.readOnly = true;
            RefreshEffectRefField(idField, atom.str, polarity);
            BindInputFieldTap(idField, () => OpenEffectRefPicker(atom,
                () => RefreshEffectRefField(idField, atom.str, polarity)));
            UiKit.Described(idField, polarity >= 0.5f
                ? "选择载荷效果（附加祝福→给自己牌库）：只列主动效果且极性 +1 的组合效果——抽到该卡时以你为控制者自动结算（一次性）。"
                  + "未选则保存被拦（与装载期校验同口径）。"
                : "选择载荷效果（附加诅咒→给对手牌库）：只列主动效果且极性 −1 的组合效果——对手抽到该卡时以你为控制者自动结算（一次性）。"
                  + "未选则保存被拦（与装载期校验同口径）。");
        }

        /// <summary>载荷效果显示位刷新：已选=效果名缩略（ID 备查·断链照实报）；未选=占位提示。</summary>
        private static void RefreshEffectRefField(TMP_InputField field, string str, float polarity)
        {
            var picked = string.IsNullOrEmpty(str) ? null : EffectsLibrary.Get(str);
            field.SetTextWithoutNotify(picked != null ? $"已选：{picked.name}" : "");
            if (field.placeholder is TMP_Text ph)
                ph.text = string.IsNullOrEmpty(str)
                    ? (polarity >= 0.5f ? "（未选——点此选择极性+1主动效果）" : "（未选——点此选择极性−1主动效果）")
                    : (picked == null ? $"[断链] {str}" : $"（点此重选·现 {str}）");
        }

        /// <summary>载荷效果选择弹层（2026-11-06 载荷效果化）：搜索 + 效果库列表（主∪教学——
        /// 训练表不随包下发不入；重复 id 保主表，与光环效果库同口径）。只列主动效果且极性匹配
        /// 引擎行的组合效果（资格单源 CursePayloadRejectReason）。选中写 atom.str=效果 id。</summary>
        private UiKit.Modal _effectRefModal;

        private void OpenEffectRefPicker(AtomicEffectEntry atom, Action onPicked)
        {
            if (_effectRefModal != null) { _effectRefModal.Close(); _effectRefModal = null; } // 重复点开=换窗
            var cfg = AtomicEffectTable.GetByHashId(atom?.refId);
            float polarity = cfg?.Polarity ?? 0f;
            bool blessing = polarity >= 0.5f;
            var rowName = cfg?.DisplayName ?? "载荷效果";
            var modal = UiKit.ModalBox(Root,
                $"选择载荷效果——{rowName}{(blessing ? "（主动·极性+1·给自己）" : "（主动·极性−1·给对手）")}",
                width: 660f, height: 600f);
            _effectRefModal = modal;

            var searchRow = UiKit.Row("search", modal.Panel, spacing: 8f);
            UiKit.Size(UiKit.Label("lbl", searchRow, "搜索：", 13, UiStyle.TextSecondary), w: 40f);
            var searchField = UiKit.InputField("input", searchRow, "效果名 / ID 关键词", "", width: 400f);
            UiKit.Button("btn-close", searchRow, "关闭", () =>
            {
                _effectRefModal?.Close();
                _effectRefModal = null;
            }, height: 30f, fontSize: 13);

            var scroll = UiKit.ScrollColumn("list", modal.Panel);
            UiKit.Size(scroll.Rect, fw: 1f, fh: 1f);

            void Rebuild()
            {
                for (int i = scroll.Content.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.Destroy(scroll.Content.GetChild(i).gameObject);
                string key = (searchField.text ?? "").Trim();
                // 资格判定走运行时同源通道：EffectsLibrary.Resolve 还原完整 Steps（EffectGraphData.header
                // 只带头部字段不带原子——直接喂 header 会极性判定恒空）；EffectId/结算/装载校验同链。
                var candidates = EffectLibrarySerializer.LoadAll()               // 主表
                    .Concat(EffectLibrarySerializer.LoadAll(tutorial: true))      // 教学副表（重复 id 保主表）
                    .GroupBy(g => g.id).Select(grp => grp.First())
                    .Where(g => g != null && !string.IsNullOrEmpty(g.id))
                    .Select(g => new { graph = g, data = EffectsLibrary.Resolve(g.id) })
                    .Where(t => t.data != null
                                && EffectEligibility.CursePayloadRejectReason(t.data, polarity) == null
                                && EffectEligibility.BranchRewardRejectReason(t.data) == null)
                    .Where(t => string.IsNullOrEmpty(key)
                                || (t.graph.name ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)
                                || (t.graph.id ?? "").Contains(key, StringComparison.OrdinalIgnoreCase))
                    .Select(t => t.graph)
                    .ToList();
                const int cap = 150;
                int shown = 0;
                foreach (var g in candidates)
                {
                    if (shown++ >= cap) break;
                    var pick = g;
                    var timing = (TriggerTiming)pick.header.TriggerTiming;
                    string timingZh = AtomText.TimingZh.TryGetValue(timing, out var tz) ? tz : timing.ToString();
                    int atomN = 0;
                    foreach (var s in pick.steps ?? new List<EffectStepData>())
                        if (s?.kind == 0 && s.atomic != null) atomN++;
                    var line = UiKit.Row("fx-" + pick.id, scroll.Content, spacing: 8f);
                    UiKit.Size(UiKit.Label("name", line,
                        string.IsNullOrEmpty(pick.name) ? pick.id : pick.name, 13), w: 220f);
                    UiKit.Size(UiKit.Label("meta", line,
                        $"{timingZh}·主动·{(blessing ? "极性+1" : "极性−1")}·{atomN} 原子", 12, UiStyle.TextFaint), fw: 1f);
                    bool current = atom.str == pick.id;
                    UiKit.Button("btn-pick", line, current ? "已选 √" : "选择", () =>
                    {
                        atom.str = pick.id;
                        RefreshSlots(); // 摘要/校验/附加费预览随写刷新
                        onPicked?.Invoke();
                        _effectRefModal?.Close();
                        _effectRefModal = null;
                    }, bg: current ? UiStyle.SelectedRowBg : null, height: 30f, fontSize: 13);
                }
                UiKit.Label("count", scroll.Content,
                    candidates.Count == 0
                        ? $"（无可选效果——只列主动·{(blessing ? "极性+1" : "极性−1")}的组合效果，先在效果表组合）"
                        : shown < candidates.Count ? $"共 {candidates.Count} 条，仅列前 {cap} 条——用搜索缩小范围"
                        : $"共 {candidates.Count} 条", 12, UiStyle.TextHint);
            }

            searchField.onValueChanged.RemoveAllListeners();
            searchField.onValueChanged.AddListener(_ => Rebuild());
            Rebuild();
        }

        /// <summary>候选行 meta 文本：类型 + 攻/血（生物，缺项显 ?）或类型标注。</summary>
        private static string CardRefMetaOf(CardData card)
            => card.Supertype == Cardtype.Creature
                ? $"生物 {(card.Power.HasValue ? card.Power.Value.ToString() : "?")}/{(card.Life.HasValue ? card.Life.Value.ToString() : "?")}"
                : card.Supertype == Cardtype.Enchantment ? "结界" : card.Supertype.ToString();

        // ======================================== 分支奖励效果（2026-11-07 分支奖励效果化） ========================================

        /// <summary>槽内「奖励效果」选择行（2026-11-07 分支奖励效果化；**2026-11-10 R4 修订**：
        /// 引擎分支与有限分支共用同一双通道——奖励=组合效果引用+原子并存，效果经弹层选择（右栏库仍
        /// 只列原子），原子照旧点库落槽；两通道费合计并入分支预算（超限禁存）与引擎门槛/倒计时换算
        /// 推导。2026-11-08 阶段4 的「引擎奖励单通道/时机锁定」文案随 R4 退役——弹层统一按
        /// BranchRewardRejectReason 单谓词过滤（只列并列、无代价、无嵌套分支、无无域原子的效果，
        /// 任意发动档；自动三评估窗口=外层时机由玩家在发动条选）。</summary>
        private void MakeRewardFxRow(RectTransform area, BranchEntryData b, RectTransform head, Action refresh)
        {
            var row = UiKit.Row("fx-reward-ref", area, spacing: 6f);
            if (head != null) row.SetSiblingIndex(head.GetSiblingIndex() + 1); // 紧随摘要行
            UiKit.Size(UiKit.Label("lbl", row, "载荷效果：", 12, UiStyle.TextSecondary), w: 62f);
            var state = UiKit.Label("state", row, "", 12);
            UiKit.Size(state, fw: 1f);
            void RefreshState()
            {
                var fxg = string.IsNullOrEmpty(b.effectId) ? null : EffectsLibrary.Get(b.effectId);
                state.text = string.IsNullOrEmpty(b.effectId)
                    ? "（未选——可选主动·并列组合效果；与原子载荷可并存）"
                    : fxg != null ? $"已选：{fxg.name}（{b.effectId}）" : $"[断链] {b.effectId}";
            }
            RefreshState();
            UiKit.Button("btn-pick", row, "选择", () => OpenRewardFxPicker(b), height: 26f, fontSize: 12);
            UiKit.Button("btn-clear", row, "清除", () =>
            {
                b.effectId = null;
                RefreshState();
                refresh?.Invoke();
            }, height: 26f, fontSize: 12);
            UiKit.Described(state,
                "选择载荷效果（2026-11-10）：只列主动发动、并列形状（1~2 原子、无代价/无嵌套分支）且极性匹配的组合效果；"
                + "抽到被诅咒/祝福的卡时先结算该效果、再结算原子载荷；附加费=载荷费减半入卡价。");
        }

        /// <summary>分支奖励效果校验（2026-11-07 分支奖励效果化——保存闸）：须在效果库解析成功、
        /// 通过奖励资格（R4 单谓词 EffectEligibility.BranchRewardRejectReason——并列/无代价/无嵌套
        /// 分支/无无域原子/非引擎主干/非光环）、且不得引用本效果自身（自引用环）。null=合规。
        /// 与装载期 ValidateAtomParams 同口径（自由/有限/引擎分支统一）。</summary>
        private string BranchRewardFxError(BranchEntryData b)
        {
            var fxId = b?.effectId;
            if (string.IsNullOrEmpty(fxId)) return null;
            if (fxId == _graph?.id) return "分支奖励效果不能引用本效果自身（自引用环）——请改选";
            var data = EffectsLibrary.Resolve(fxId);
            if (data == null) return $"奖励效果 '{fxId}' 不在效果库（悬空——效果可能已被删除），请改选";
            var reason = EffectEligibility.BranchRewardRejectReason(data);
            return reason != null ? $"奖励效果 '{fxId}' {reason}——请改选" : null;
        }

        /// <summary>分支奖励效果选择弹层（2026-11-07 分支奖励效果化；**2026-11-10 R4**：自由分支与
        /// 有限分支共用同一选择器）：搜索 + 效果库列表（主∪教学——训练表不随包下发不入，重复 id 保
        /// 主表，与载荷效果弹层同口径）。只列奖励资格通过的组合效果（资格单源 R4 单谓词
        /// BranchRewardRejectReason——只列并列、无代价、无嵌套分支、无无域原子的效果，任意发动档）；
        /// 排除本效果自身防自引用环。选中写 b.effectId——不清 then（双通道并存）。</summary>
        private UiKit.Modal _rewardFxModal;

        private void OpenRewardFxPicker(BranchEntryData b)
        {
            if (_rewardFxModal != null) { _rewardFxModal.Close(); _rewardFxModal = null; } // 重复点开=换窗
            var selfId = _graph?.id;
            var trunkCfg = AtomicEffectTable.GetByHashId(FirstKind0Atom()?.refId);
            float cursePolarity = trunkCfg?.Polarity ?? 0f;
            var modal = UiKit.ModalBox(Root, "选择载荷效果（附加诅咒/祝福·主动·并列效果）", width: 660f, height: 600f);
            _rewardFxModal = modal;

            var searchRow = UiKit.Row("search", modal.Panel, spacing: 8f);
            UiKit.Size(UiKit.Label("lbl", searchRow, "搜索：", 13, UiStyle.TextSecondary), w: 40f);
            var searchField = UiKit.InputField("input", searchRow, "效果名 / ID 关键词", "", width: 400f);
            UiKit.Button("btn-close", searchRow, "关闭", () =>
            {
                _rewardFxModal?.Close();
                _rewardFxModal = null;
            }, height: 30f, fontSize: 13);

            var scroll = UiKit.ScrollColumn("list", modal.Panel);
            UiKit.Size(scroll.Rect, fw: 1f, fh: 1f);

            void Rebuild()
            {
                for (int i = scroll.Content.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.Destroy(scroll.Content.GetChild(i).gameObject);
                string key = (searchField.text ?? "").Trim();
                // 资格判定走运行时同源通道：EffectsLibrary.Resolve 还原完整 Steps（header 不带原子）
                var candidates = EffectLibrarySerializer.LoadAll()               // 主表
                    .Concat(EffectLibrarySerializer.LoadAll(tutorial: true))      // 教学副表（重复 id 保主表）
                    .GroupBy(g => g.id).Select(grp => grp.First())
                    .Where(g => g != null && !string.IsNullOrEmpty(g.id) && g.id != selfId)
                    .Select(g => new { graph = g, data = EffectsLibrary.Resolve(g.id) })
                    .Where(t => t.data != null
                                && EffectEligibility.CursePayloadRejectReason(t.data, cursePolarity) == null
                                && EffectEligibility.BranchRewardRejectReason(t.data) == null)
                    .Where(t => string.IsNullOrEmpty(key)
                                || (t.graph.name ?? "").Contains(key, StringComparison.OrdinalIgnoreCase)
                                || (t.graph.id ?? "").Contains(key, StringComparison.OrdinalIgnoreCase))
                    .Select(t => new { t.graph, cost = CostDerivationService.ReferencedEffectCostByColor(t.graph.id).Total })
                    .ToList();
                const int cap = 150;
                int shown = 0;
                foreach (var c in candidates)
                {
                    if (shown++ >= cap) break;
                    var pick = c.graph;
                    var timing = (TriggerTiming)pick.header.TriggerTiming;
                    string timingZh = AtomText.TimingZh.TryGetValue(timing, out var tz) ? tz : timing.ToString();
                    int atomN = 0;
                    foreach (var s in pick.steps ?? new List<EffectStepData>())
                        if (s?.kind == 0 && s.atomic != null) atomN++;
                    var line = UiKit.Row("fx-" + pick.id, scroll.Content, spacing: 8f);
                    UiKit.Size(UiKit.Label("name", line,
                        string.IsNullOrEmpty(pick.name) ? pick.id : pick.name, 13), w: 220f);
                    UiKit.Size(UiKit.Label("meta", line,
                        $"{timingZh}·{c.cost:0.#} 费·{atomN} 原子", 12, UiStyle.TextFaint), fw: 1f);
                    bool current = b.effectId == pick.id;
                    UiKit.Button("btn-pick", line, current ? "已选 √" : "选择", () =>
                    {
                        b.effectId = pick.id;
                        RefreshSlots(); // 摘要/校验/门槛预览随写刷新（then 保留——双通道并存）
                        _rewardFxModal?.Close();
                        _rewardFxModal = null;
                    }, bg: current ? UiStyle.SelectedRowBg : null, height: 30f, fontSize: 13);
                }
                UiKit.Label("count", scroll.Content,
                    candidates.Count == 0
                        ? "（无可选效果——奖励只收并列·无代价·无嵌套分支的组合效果，先在效果表组合）"
                        : shown < candidates.Count ? $"共 {candidates.Count} 条，仅列前 {cap} 条——用搜索缩小范围"
                        : $"共 {candidates.Count} 条", 12, UiStyle.TextHint);
            }

            searchField.onValueChanged.RemoveAllListeners();
            searchField.onValueChanged.AddListener(_ => Rebuild());
            Rebuild();
        }
    }
}
