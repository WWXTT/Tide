using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UInputField = TMPro.TMP_InputField;

namespace SynergyUI
{
    public sealed partial class CardComposerScreen : UIScreen
    {
        // ======================================== 中栏：卡面即编辑器 ========================================

        private void BindMiddleCard()
        {
            // 卡面=只读实时预览（2026-11-06 布局改版）：ACardView 按卡型点亮类型块/立绘/徽章/效果行，
            // 与手牌/战场渲染同源（FromCardDataFull 静态快照，无运行态订阅）
            _cardFace = Find("ACard");
            if (_cardFace != null)
            {
                _previewView = _cardFace.GetComponent<ACardView>() ?? _cardFace.gameObject.AddComponent<ACardView>();
                _previewView.Bind();
                // 单击卡面=放大展示（2026-11-06：DeckBuilder 预览同款——运行时补 Button，
                // 编辑走下方表单/槽行，卡面本体只读+可放大）
                var faceBtn = _cardFace.GetComponent<UnityEngine.UI.Button>();
                if (faceBtn == null)
                {
                    faceBtn = _cardFace.gameObject.AddComponent<UnityEngine.UI.Button>();
                    faceBtn.transition = UnityEngine.UI.Button.Transition.None;
                }
                faceBtn.onClick.RemoveAllListeners();
                faceBtn.onClick.AddListener(() => OpenZoom(_card));
                Describe(faceBtn, "单击放大查看全卡（点空白遮罩还原）——卡面为实时预览，编辑请用右侧表单与效果槽行");
            }

            // 编辑区锚点：CardPreView 直属子树（fields/add-slot/form-scroll 与 ACard 实例平级）——
            // 直查路径绑定，防深扫与卡面内部同名节点（name/effect/passives/keys）串线
            _editorRoot = Find("CardPreView");
            _fields = _editorRoot != null ? _editorRoot.Find("fields") as RectTransform : null;
            if (_fields == null)
                Debug.LogError("[CardComposer] 屏内缺 CardPreView/fields（CardUI.prefab）——表单输入区不可用");

            // 费用公式文本节点（fields/cost-row 下；节点名带尾空格 "CostSquares "）——
            // 按名前缀深扫防尾空格丢失；开启自动换行（公式长于行宽）
            _typeCostText = FindCostFormulaText(_fields);
            if (_typeCostText != null) _typeCostText.enableWordWrapping = true;

            _nameInput = FindInputUnder(_fields, "name");
            if (_nameInput != null)
                _nameInput.onValueChanged.AddListener(v => { _card.CardName = v; RefreshPreview(); });

            _attributeZone = UiKit.FindDeep(_fields, "attribute");
            _attackInput = BindIntInput(_attributeZone, "attack",
                v => { _card.Power = ClampStat(v, _attackInput); RefreshKeywordBudget(); Recalculate(); },
                $"攻击力为 0 至 {MaxCreatureStat}，每点 0.5 灰。攻击和防御权限各 0.75 灰，每个效果槽 1 灰，共用 3 灰底盘", MaxCreatureStat);
            _lifeInput = BindIntInput(_attributeZone, "life",
                v => { _card.Life = ClampLife(v, _lifeInput); RefreshKeywordBudget(); Recalculate(); },
                $"生物生命值——计入自动算费（区间 [{MinCreatureLife}, {MaxCreatureStat}]，生命最低 1=0.5 灰；0.5 灰/点，从 3 灰底盘抵扣）", MaxCreatureStat);
            // 2026-12-26 D1：烘焙「耐久」输入行复用为生物「体力」输入（建筑时仍是耐久）——不新建任何节点。
            // 同一 onValueChanged 按当前卡型路由：生物写 Stamina（区间 1..99，缺省 1），建筑写 Durability。
            _durabilityInput = BindIntInput(_attributeZone, "durability",
                v =>
                {
                    if (_kind == CardKind.Creature)
                    {
                        _card.Stamina = ClampStamina(v, _durabilityInput);
                        Recalculate();
                        return;
                    }
                    _card.Durability = Math.Max(1, v);
                    if (v < 1) _durabilityInput.SetTextWithoutNotify("1");
                    Recalculate();
                },
                $"生物体力为 {MinCreatureStamina} 至 {MaxCreatureStat}，每点 1 灰。建筑耐久至少为 1，每点 0.5 灰。能力槽另计 1 灰");
            _staminaInput = _durabilityInput; // 同一烘焙输入框双用（生物=体力 / 建筑=耐久）
            BindSpareAttrRowVisuals();

            // 场地开关已随 2026-12-03 场地概念移除（不再有 isField 标记/场地卡）。

            // v2 只读预览层（name-view/kind-view/face-note）已随 ACardView 实时渲染退役（prefab 节点同批删除）

            var formCt = FormContent();
            _effectZone = formCt != null ? formCt.Find("effect") as RectTransform : null;
            _passivesZone = formCt != null ? formCt.Find("passives") as RectTransform : null;
            _keysZone = formCt != null ? formCt.Find("keys") as RectTransform : null;

            // 三区节点=单槽模板（cost 模板已随 2026-11-06 代价挪构筑期退役）：prefab 恒 inactive，
            // 槽行=运行时克隆；捕获主 Outline 原色（选中行变白/取消还原），登记模板供克隆
            RegisterSlotTemplate(ZoneId.Effect, _effectZone);
            RegisterSlotTemplate(ZoneId.Passives, _passivesZone);
            RegisterSlotTemplate(ZoneId.Keys, _keysZone);
            BindBasicAbility();
            BindAddSlotButtons();
        }

        /// <summary>登记槽模板并捕获主 Outline 原色（缺节点 LogError 空转不炸）。
        /// 模板登记即压回 inactive（2026-11-06 prefab 改版后模板可能烘成激活态——CloneTemplateFrom
        /// 只收 inactive 模板：激活态会静默不克隆，且模板自身常驻显示成三条空行）。</summary>
        private void RegisterSlotTemplate(ZoneId id, RectTransform zone)
        {
            if (zone == null) return;
            zone.gameObject.SetActive(false);
            _slotTemplates[id] = zone;
            var ol = zone.GetComponent<Outline>();
            if (ol != null) _slotOutlineBase[id] = (ol.effectColor, ol.enabled);
        }

        // ---- setderivant（2026-11-06 改版）：主动/自动槽行内「设置衍生物」钮——效果含召唤衍生物/
        // 变形原子才显形（用户定案）；点击开选卡器（候选过滤单源 TokenTemplateCandidateOk），选中写
        // 原子 str=定义期直绑（保存闸对未绑 CardRef 原子照拦）。旧 derive 行模板/addderive 钮已随
        // prefab 布局改版退役 ----

        /// <summary>槽行 setderivant 钮接线（MakeSlotRow 逐行调用）：显隐=该效果是否含
        /// SummonToken/GrantMorph 槽（空槽/关键词行/无槽效果恒隐）；目标=该效果第一个未绑槽
        /// （全绑=首个槽，重选）；标签随绑定对账（已绑显卡名）。</summary>
        private void BindSetDerivant(RectTransform row, int dataIndex)
        {
            var btnRt = UiKit.FindDeep(row, "setderivant");
            if (btnRt == null) return; // keys 模板/旧 prefab 兼容——无钮空转
            var mine = DeckTokenSupport.EnumerateSlots(_card)
                .Where(s => s.EffectIndex == dataIndex).ToList();
            btnRt.gameObject.SetActive(mine.Count > 0);
            if (mine.Count == 0) return;
            var btn = btnRt.GetComponent<UnityEngine.UI.Button>();
            if (btn == null) return;
            var target = mine.FirstOrDefault(s => s.NeedsBinding) ?? mine[0];
            var label = UiKit.FindDeep(btnRt, "label")?.GetComponent<TMP_Text>();
            var tpl = string.IsNullOrEmpty(target.FixedTemplateId)
                ? null : CardCatalog.GetById(target.FixedTemplateId);
            if (label != null)
                label.text = tpl != null
                    ? (target.IsMorph ? "变形:" : "衍生物:") + (string.IsNullOrEmpty(tpl.CardName) ? tpl.ID : tpl.CardName)
                    : "设置衍生物";
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() =>
            {
                Debug.Log("[UI点击] setderivant 效果#" + (dataIndex + 1));
                OpenDerivePicker(target);
            });
            Describe(btn, (target.IsMorph ? "变形" : "召唤衍生物") + "槽：点按从卡表选模板卡——候选须"
                    + "生物/建筑·不带代价、自身不含衍生物/变形（不可嵌套）；选中即写进效果引用"
                    + (target.IsReward && !target.IsMorph
                        ? "。本槽在奖励位：数量恒 1，模板单只计价=推导费+2"
                          + (target.RewardCap >= 0 ? $" 须 ≤ 分支上限 {target.RewardCap}" : "（本分支无费用上限）")
                        : ""));
        }

        /// <summary>衍生物模板选卡器（卡表全量+无代价/不嵌套过滤+搜索）：选中写原子 str=定义期直绑
        ///（运行时解析=实例绑定→原子 str，同 SummonTokenHandler.ResolveBoundTemplateId）。
        /// 奖励位召唤（2026-11-20 定案）：候选另按「单只计价=推导费+2 ≤ 分支奖励上限」过滤
        ///（TokenTemplateCandidateOk cap 参——上限单源 BranchRewardCapOf；无上限位如祝福载荷不滤）。</summary>
        private void OpenDerivePicker(DeckTokenSupport.TokenSlot slot)
        {
            if (_deriveModal != null) { _deriveModal.Close(); _deriveModal = null; } // 重复点开=换卡窗
            bool creatureOnly = false; // 2026-11-18：召唤/变形模板均可生物或建筑
            // 奖励位召唤 cap（-1=无上限：并列位/变形/祝福载荷位——不滤费；命名避开下方分页 const cap=150）
            bool rewardSummon = slot.IsReward && !slot.IsMorph;
            int rewardCap = rewardSummon ? slot.RewardCap : -1;
            string capZh = rewardCap >= 0 ? $"·推导费+2 ≤ {rewardCap}" : "";
            var kindZh = slot.IsMorph ? "变形" : "召唤衍生物";
            var modal = UiKit.ModalBox(Root,
                $"选择模板卡——{kindZh}（生物/建筑·无代价·不可嵌套{capZh}）",
                width: 660f, height: 600f);
            _deriveModal = modal;

            var searchRow = UiKit.Row("search", modal.Panel, spacing: 8f);
            UiKit.Size(UiKit.Label("lbl", searchRow, "搜索：", 13, UiStyle.TextSecondary), w: 40f);
            var searchField = UiKit.InputField("input", searchRow, "卡名 / ID 关键词", "", width: 400f);
            UiKit.Button("btn-close", searchRow, "关闭", () =>
            {
                _deriveModal?.Close();
                _deriveModal = null;
            }, height: 30f, fontSize: 13);

            var scroll = UiKit.ScrollColumn("list", modal.Panel);
            UiKit.Size(scroll.Rect, fw: 1f, fh: 1f);

            void Rebuild()
            {
                for (int i = scroll.Content.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.Destroy(scroll.Content.GetChild(i).gameObject);
                string key = (searchField.text ?? "").Trim();
                var candidates = CardSorter.Sort(CardCatalog.LoadAll()
                        .Where(c => DeckTokenSupport.TokenTemplateCandidateOk(c, creatureOnly, rewardCap))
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
                    UiKit.Size(UiKit.Label("meta", line, DeriveMetaOf(pick), 12, UiStyle.TextFaint), fw: 1f);
                    bool current = slot.FixedTemplateId == pick.ID;
                    UiKit.Button("btn-pick", line, current ? "已选 √" : "选择", () =>
                    {
                        slot.Atom.str = pick.ID; // 定义期直绑
                        Recalculate();           // 卡面效果文案 {引用卡}→卡名 同拍
                        RefreshSlots();          // setderivant 标签随绑定对账
                        _deriveModal?.Close();
                        _deriveModal = null;
                    }, bg: current ? UiStyle.SelectedRowBg : null, height: 30f, fontSize: 13);
                }
                UiKit.Label("count", scroll.Content,
                    candidates.Count == 0
                        ? rewardCap >= 2
                            ? $"（无匹配卡——候选须为生物/建筑、无代价、不含衍生物/变形，且推导费+2 ≤ {rewardCap}）"
                            : rewardCap >= 0
                                ? $"（预算 {rewardCap} 放不下召唤——单只最低 2 费（0 费模板+2），请换更高预算的分支或放并列位）"
                                : "（无匹配卡——候选须为生物/建筑、无代价、不含衍生物/变形）"
                        : shown < candidates.Count ? $"共 {candidates.Count} 张，仅列前 150 张——用搜索缩小范围"
                        : $"共 {candidates.Count} 张", 12, UiStyle.TextHint);
            }

            searchField.onValueChanged.RemoveAllListeners();
            searchField.onValueChanged.AddListener(_ => Rebuild());
            Rebuild();
        }

        /// <summary>候选行 meta 文本：类型 + 攻/血（生物，缺项显 ?）或类型标注（同 CardRef 选卡口径）。</summary>
        private static string DeriveMetaOf(CardData card)
            => card.Supertype == Cardtype.Creature
                ? $"生物 {(card.Power.HasValue ? card.Power.Value.ToString() : "?")}/{(card.Life.HasValue ? card.Life.Value.ToString() : "?")}"
                : card.Supertype == Cardtype.Enchantment ? "建筑" : card.Supertype.ToString();

        // ---- add-slot 三钮：新建空槽（容量按型闸；新建即选中→右栏按槽类型过滤） ----

        private void BindAddSlotButtons()
        {
            // addcost 已随 2026-11-06 代价挪构筑期退役（prefab 同批删除；既有代价行编辑口=效果合成器）
            BindAddSlot(ZoneId.Effect, "addeffect", "添加主动效果",
                "无攻守权限的生物可安装一个主动效果。奇迹可装一到三个，施放时选择一个");
            BindAddSlot(ZoneId.Passives, "addpassives", "添加自动效果",
                "生物可装一个自动效果。建筑须选一个自动效果、局部光环或全局光环");
            BindAddSlot(ZoneId.Keys, "addkeys", "添加关键词",
                "添加生物关键词，按各词消耗攻击或最大生命预算");
        }

        private void BindAddSlot(ZoneId id, string node, string label, string desc)
        {
            var btn = BindButton(node, () => AddEmptySlot(id));
            if (btn == null) return;
            _addButtons[id] = btn;
            Describe(btn, desc);
        }

        /// <summary>新建空槽：容量闸（已用=已填+空槽）；新建即选中（右栏自动过滤到该类型）。</summary>
        private void AddEmptySlot(ZoneId id)
        {
            // 2026-12-26 关键词系统改版：关键词不再有固定槽位数/空占位——按钮只进入「添加关键词」选择态，
            // 通过 KeywordThreshold.CanConfigure 的属性点预算校验决定能否加入。
            if (id == ZoneId.Keys)
            {
                if (_kind != CardKind.Creature)
                {
                    ShowToast("关键词为生物专属——奇迹/建筑不可装关键词");
                    return;
                }
                _selType = ZoneId.Keys;
                _selIndex = -1;
                ShowRightView(false);
                RefreshSlots();
                RefreshLibrary();
                return;
            }
            int cap = SlotCapacity(id);
            if (cap <= 0)
            {
                ShowToast(TypeZh(id) + "槽与本卡类型不匹配——不可添加");
                return;
            }
            if (FilledSlotCount(id) + EmptySlotCount(id) >= cap)
            {
                ShowToast($"{TypeZh(id)}槽已满（{FilledSlotCount(id)}/{cap}）——先删除槽内条目再添加");
                return;
            }
            _emptySlots[id] = EmptySlotCount(id) + 1;
            Debug.Log("[UI点击] add-slot " + id);
            SelectSlot(id, -1);
        }

        /// <summary>add 三钮显隐/可用随卡型与容量（容量 0 整钮隐藏；有上限的槽满时禁用）。
        /// 2026-12-26 D4：生物主动/自动两钮共用「合计 3 槽」总闸（已填+空槽），满 3 后两钮均禁用；
        /// 关键词无固定上限：生物恒可用，点选后按属性点预算校验。</summary>
        private void SyncAddSlotButtons()
        {
            foreach (var kv in _addButtons)
            {
                int cap = SlotCapacity(kv.Key);
                kv.Value.gameObject.SetActive(cap > 0);
                if (kv.Key == ZoneId.Keys)
                    kv.Value.interactable = cap > 0;
                else
                    kv.Value.interactable = FilledSlotCount(kv.Key) + EmptySlotCount(kv.Key) < cap;
            }
        }

        //（EffectShapeBlocksCost 已随 2026-11-08 代价效果级化整删——无消费方：形态互斥在
        //  EffectComposerScreen.EffectCostConflictOf 效果级单源判定。）

        private static UInputField FindInputUnder(RectTransform scope, string name) =>
            scope != null ? UiKit.FindDeep(scope, name)?.GetComponentInChildren<UInputField>(true) : null;

        /// <summary>费用公式节点深扫（v2：节点在表单网格 cost-row 下；名带尾空格按前缀匹配）。</summary>
        private static TMP_Text FindCostFormulaText(RectTransform scope)
        {
            if (scope == null) return null;
            for (int i = 0; i < scope.childCount; i++)
            {
                var c = scope.GetChild(i);
                if (c.name.StartsWith("CostSquares", StringComparison.Ordinal))
                {
                    var t = c.GetComponent<TMP_Text>();
                    if (t != null) return t;
                }
                var deep = FindCostFormulaText(c as RectTransform);
                if (deep != null) return deep;
            }
            return null;
        }

        private UInputField BindIntInput(RectTransform scope, string node, Action<int> onChanged, string desc,
            int max = int.MaxValue)
        {
            var field = FindInputUnder(scope, node);
            if (field == null) return null;
            field.contentType = TMP_InputField.ContentType.IntegerNumber;
            field.onValueChanged.AddListener(s =>
            {
                if (!int.TryParse(s, out var v)) return;
                if (v > max)
                {
                    v = max;
                    field.SetTextWithoutNotify(v.ToString()); // 回写钳后值——输入框显示与卡数据不脱钩
                }
                onChanged(v);
            });
            Describe(field, desc);
            return field;
        }

        private void SyncNameInput()
        {
            if (_nameInput != null) _nameInput.SetTextWithoutNotify(_card.CardName ?? "");
        }

        /// <summary>生物攻击输入钳制（2026-12-26 D1 最低身材）：区间=[0, MaxCreatureStat]（攻击最低 0）。
        /// 越界输入即时钳制回写；费用由 CardCostService 统一推导（3 灰底盘抵扣，未用完不返还）。非生物不钳。</summary>
        private int ClampStat(int v, UInputField field)
        {
            if (_kind != CardKind.Creature) return v;
            int clamped = Math.Max(0, Math.Min(MaxCreatureStat, v));
            if (clamped != v && field != null)
                field.SetTextWithoutNotify(clamped.ToString()); // 回写钳后值——输入框显示与卡数据不脱钩
            return clamped;
        }

        /// <summary>生物生命输入钳制（2026-12-26 D1 最低身材）：区间 [MinCreatureLife(1), MaxCreatureStat(99)]——
        /// 生命最低 1（0.5 灰）；越界即时钳制回写。非生物不钳（建筑/奇迹无此输入）。</summary>
        private int ClampLife(int v, UInputField field)
        {
            if (_kind != CardKind.Creature) return v;
            int clamped = Math.Max(MinCreatureLife, Math.Min(MaxCreatureStat, v));
            if (clamped != v && field != null)
                field.SetTextWithoutNotify(clamped.ToString());
            return clamped;
        }

        /// <summary>生物体力输入钳制（2026-12-26 D1）：区间 [MinCreatureStamina(1), MaxCreatureStat(99)]，
        /// 越界立即钳制回写；空串/非法输入不即时改数据（保存闸按缺省 1 收口）。</summary>
        private int ClampStamina(int v, UInputField field)
        {
            int clamped = Math.Max(MinCreatureStamina, Math.Min(MaxCreatureStat, v));
            if (clamped != v && field != null)
                field.SetTextWithoutNotify(clamped.ToString());
            return clamped;
        }

        /// <summary>当前生物体力（CardData.Stamina 缺省=1；与费用/引擎口径 Math.Max(1, Stamina ?? 1) 一致）。</summary>
        private int EffectiveStamina() => Math.Max(MinCreatureStamina, _card.Stamina ?? MinCreatureStamina);

        /// <summary>生物生命下限（CardData.Life 缺省=1；与费用推导 Math.Max(1, Life) 同口径）。</summary>
        private int EffectiveLife() => Math.Max(MinCreatureLife, _card.Life ?? MinCreatureLife);

        /// <summary>复用烘焙「耐久」属性行做体力输入的视觉对账（2026-12-26 D1）：只改烘焙节点上的文案/图标
        /// （label、Placeholder、icon），不新建任何 UI 节点；建筑时还原为耐久文案与原图标。</summary>
        private void BindSpareAttrRowVisuals()
        {
            if (_durabilityInput == null) return;
            var row = _durabilityInput.transform.parent as RectTransform;
            if (row == null) return;
            _spareAttrLabel = UiKit.FindDeep(row, "label")?.GetComponent<TMP_Text>();
            _spareAttrPlaceholder = UiKit.FindDeep(row, "Placeholder")?.GetComponent<TMP_Text>();
            _spareAttrIcon = UiKit.FindDeep(row, "icon")?.GetComponent<Image>();
            if (_spareAttrIcon != null)
            {
                _spareAttrIconOriginal = _spareAttrIcon.sprite;
                var lifeRow = _lifeInput != null ? _lifeInput.transform.parent as RectTransform : null;
                _staminaIconSprite = lifeRow != null
                    ? UiKit.FindDeep(lifeRow, "icon")?.GetComponent<Image>()?.sprite : null;
            }
        }

        /// <summary>生物时该行=「体力」（图标借用生命行）、建筑时=「耐久」（原图标/文案）。</summary>
        private void SyncSpareAttrRowVisuals()
        {
            bool staminaMode = _kind == CardKind.Creature;
            if (_spareAttrLabel != null) _spareAttrLabel.text = staminaMode ? "体力" : "耐久";
            if (_spareAttrPlaceholder != null) _spareAttrPlaceholder.text = staminaMode ? "点击输入体力" : "点击输入耐久";
            if (_spareAttrIcon != null)
                _spareAttrIcon.sprite = staminaMode && _staminaIconSprite != null ? _staminaIconSprite : _spareAttrIconOriginal;
        }

        /// <summary>属性输入框显隐+回写（生物=攻/血、建筑=耐久、奇迹=attribute 整区隐藏）。
        /// 攻/血文本回显收窄到 SetAttrTexts（留空=未填，保存闸口径）；生物第三行=体力（复用烘焙耐久行）、
        /// 建筑第三行=耐久，恒回显数字。
        /// v2：输入在表单网格行壳内（icon+label+input）——行壳随输入一起显隐。</summary>
        private void SyncAttributeInputs()
        {
            if (_attributeZone != null)
                _attributeZone.gameObject.SetActive(HasStats || HasDurability);
            SetAttrActive(_attackInput, HasStats);
            SetAttrActive(_lifeInput, HasStats);
            // 2026-12-26 D1：第三行生物=体力 / 建筑=耐久（同一烘焙行双用）
            SetAttrActive(_durabilityInput, HasStats || HasDurability);
            SyncSpareAttrRowVisuals();
            if (_durabilityInput != null)
                _durabilityInput.SetTextWithoutNotify(
                    (_kind == CardKind.Creature ? EffectiveStamina() : _card.Durability).ToString());
        }

        /// <summary>输入框连同其行壳显隐（行壳=输入的直接父级，若非 attribute 区本身）。</summary>
        private void SetAttrActive(UInputField field, bool on)
        {
            if (field == null) return;
            var go = field.gameObject;
            var row = field.transform.parent as RectTransform;
            if (row != null && row != _attributeZone && row.name.EndsWith("-row", StringComparison.Ordinal))
                go = row.gameObject;
            go.SetActive(on);
        }

        /// <summary>攻/血输入框回显（2026-10-16 属性必填定案）：留空=未填（新建/清空后保存拦截）；
        /// 载入旧卡 null 视作 0 已在 LoadCardForEdit 归一——此处只回显非空值。</summary>
        private void SetAttrTexts()
        {
            if (_attackInput != null)
                _attackInput.SetTextWithoutNotify(
                    _kind == CardKind.Creature && _card.Power.HasValue ? _card.Power.Value.ToString() : "");
            if (_lifeInput != null)
                _lifeInput.SetTextWithoutNotify(
                    _kind == CardKind.Creature && _card.Life.HasValue ? _card.Life.Value.ToString() : "");
            if (_durabilityInput != null)
                _durabilityInput.SetTextWithoutNotify(
                    (_kind == CardKind.Creature ? EffectiveStamina() : _card.Durability).ToString());
        }

        // ======================================== 槽位选中制（2026-10-16 二次改版） ========================================

        /// <summary>类型中文名（提示语/标题用）。</summary>
        private static string TypeZh(ZoneId id) => id switch
        {
            ZoneId.Cost => "代价",
            ZoneId.Effect => "主动",
            ZoneId.Passives => "自动",
            _ => "关键词",
        };

        /// <summary>生物主动与自动各至多一槽，具任一攻防权限不能装主动。建筑一槽。奇迹一至三槽。</summary>
        private int SlotCapacity(ZoneId id) => id switch
        {
            ZoneId.Cost => 0, // 代价槽退役（2026-11-08 效果级化）——编辑走效果合成器
            ZoneId.Effect => ActiveSlotCapacity,
            ZoneId.Passives => PassiveSlotCapacity,
            _ => _kind == CardKind.Creature ? int.MaxValue : 0,
        };

        /// <summary>该类型已填槽数（数据侧计数；空槽另计 EmptySlotCount）。</summary>
        private int FilledSlotCount(ZoneId id) => id switch
        {
            ZoneId.Cost => 0, // 代价槽退役（2026-11-08）——卡级代价行不存在
            ZoneId.Effect => ActiveEffectCount,
            ZoneId.Passives => AuraEffectCount + AutoEffectCount,
            _ => _card.Keywords?.Count ?? 0,
        };

        private int EmptySlotCount(ZoneId id) =>
            _emptySlots.TryGetValue(id, out var n) ? n : 0;

        /// <summary>该槽类型是否与当前卡型匹配（不匹配的已填槽仍渲染、可删——保存闸兜底拦）。</summary>
        private bool TypeEnabledForKind(ZoneId id) => id switch
        {
            ZoneId.Cost => true,
            //（P12「建筑主动槽只收充能/奇迹充能位」已随 2026-11-05 充能系统动作化改版收回——
            //  充能不再是卡上效果：建筑禁主动（容量 0），奇迹主动槽=1~3。）
            ZoneId.Effect => true,
            ZoneId.Passives => _kind != CardKind.Spell,
            _ => _kind == CardKind.Creature,
        };

        /// <summary>选中槽（再点同槽=取消）：行内主 Outline 变白；右栏自动切效果库并按槽类型过滤。</summary>
        private void SelectSlot(ZoneId type, int index)
        {
            if (_selType == type && _selIndex == index)
            {
                DeselectSlot();
                return;
            }
            _selType = type;
            _selIndex = index;
            ShowRightView(false);
            RefreshSlots();
            RefreshLibrary();
        }

        /// <summary>取消选中（右栏回全量效果图；槽行重建还原描边）。</summary>
        private void DeselectSlot()
        {
            _selType = null;
            _selIndex = -1;
            RefreshSlots();
            RefreshLibrary();
        }

        /// <summary>卡型可见性（2026-10-16 二次改版；2026-11-06 opt-in 修订）：四区模板恒 inactive（槽行运行时克隆）；
        /// 此处只管 add 四钮（容量 0 隐藏）——basicability 行可见性归 SyncBasicAbility（非生物整区收起）。</summary>
        private void SyncZoneVisibility()
        {
            SyncBasicAbility();
            SyncAddSlotButtons();
            if (_selType != null && SlotCapacity(_selType.Value) == 0) DeselectSlot();
        }

        private void BindBasicAbility()
        {
            _basicAbilityZone = UiKit.FindDeep(_fields, "basicability");
            foreach (var key in new[] { "Siege", "Pierce", "Sweep", "Ranged", "Parry", "Counter" })
            {
                var toggle = UiKit.FindDeep(_basicAbilityZone, key)?.GetComponent<Toggle>();
                if (toggle == null) { Debug.LogError($"[CardComposer] 缺少战斗方式 {key}"); continue; }
                _combatStyles[key] = toggle;
                bool attack = System.Enum.TryParse<AttackStyle>(key, out var style);
                Describe(toggle, attack ? "攻击权限包含轻击与一种固定攻击方式，消耗 0.75 灰。再次点击取消"
                    : "防御权限包含援护与一种固定姿态，消耗 0.75 灰。再次点击取消");
                toggle.onValueChanged.RemoveAllListeners();
                toggle.onValueChanged.AddListener(on =>
                {
                    if (_kind != CardKind.Creature) return;
                    if (on && ActiveEffectCount > 0)
                    {
                        ShowToast("请先移除主动效果");
                        SyncBasicAbility();
                        return;
                    }
                    if (attack)
                    {
                        _card.AttackAbility = on;
                        _card.AttackStyle = on ? style : AttackStyle.None;
                    }
                    else
                    {
                        _card.GuardAbility = on;
                        _card.DefenseStyle = on ? (DefenseStyle)System.Enum.Parse(typeof(DefenseStyle), key) : DefenseStyle.None;
                    }
                    if (on) _emptySlots[ZoneId.Effect] = 0;
                    _card.ResetCache();
                    SyncBasicAbility();
                    DeselectSlot();
                    Recalculate();
                });
            }
            SyncBasicAbility();
        }

        private void SyncBasicAbility()
        {
            bool creature = _kind == CardKind.Creature;
            if (_basicAbilityZone != null) _basicAbilityZone.gameObject.SetActive(creature);
            foreach (var pair in _combatStyles)
                pair.Value.SetIsOnWithoutNotify(creature && (pair.Key == _card.AttackStyle.ToString()
                    || pair.Key == _card.DefenseStyle.ToString()));
        }

        // 生物主动与攻守权限互斥，自动独立占一槽。
        private int ActiveSlotCapacity => _kind == CardKind.Spell ? 3 : (_kind == CardKind.Creature && !_card.CombatAbility ? 1 : 0);
        private int PassiveSlotCapacity => _kind == CardKind.Spell ? 0 : 1;
        /// <summary>光环形态判据（与效果合成器 InferMode 同源）：连接/规则光环都走光环形态效果图（IsAuraMode）。</summary>
        private static bool IsAuraEffect(CardEffectData fx)
            => EffectEligibility.IsAuraShape(fx);

        private static bool IsActiveGraph(EffectGraphData g)
        {
            var fx = g?.header;
            if (fx == null) return false;
            var t = (TriggerTiming)fx.TriggerTiming;
            return t == TriggerTiming.Activate_Active || t == TriggerTiming.Activate_Instant;
        }

        // ---- P9（2026-10-29）宿主适用分区：EffectEligibility 单源——候选不静默隐藏 ----

        private static Cardtype HostOf(CardKind kind) => kind switch
        {
            CardKind.Enchantment => Cardtype.Enchantment,
            CardKind.Spell => Cardtype.Spell,
            _ => Cardtype.Creature,
        };

        /// <summary>宿主×图 适用判定的**唯一分区谓词**（效果库槽视图过滤与「隐藏计数行」共用；
        /// 验证器按此断言「光环图不在生物候选里出现」）。null=可挂；非空=拒绝原因。
        /// 2026-12-26 关键词系统改版：生物不可挂光环（连接/范围均拒）；只有建筑可挂光环。</summary>
        public static string HostRejectReason(Cardtype host, EffectGraphData g)
        {
            var mode = EffectComposerScreen.InferMode(g);
            bool auraShape = EffectComposerScreen.IsAuraMode(mode);
            bool rangeAuraShape = mode == EffectComposerScreen.ComposeMode.RangeAura;
            return EffectEligibility.RejectReason(host, EligibilityProbeDef(g), auraShape, rangeAuraShape);
        }

        /// <summary>图 → 适用判定探针 def（只装激活方式/时机/基础速度/原子类型——不跑完整装载转换，
        /// 不触发费用/校验副作用；原子来自 steps 优先、扁平 AtomicEffects 兜底）。</summary>
        private static CardCore.EffectDefinition EligibilityProbeDef(EffectGraphData g)
        {
            var def = new CardCore.EffectDefinition
            {
                Id = "ELIG_PROBE",
                BaseSpeed = g?.header?.BaseSpeed ?? 0,
                TriggerTiming = (TriggerTiming)(g?.header?.TriggerTiming ?? 0),
                ActivationType = (EffectActivationType)(g?.header?.ActivationType ?? 0),
                Effects = new List<CardCore.AtomicEffectInstance>(),
            };
            void Add(AtomicEffectEntry e)
            {
                var inst = e == null ? null : CardEffectConverter.ConvertAtomForUI(e);
                if (inst != null) def.Effects.Add(inst);
            }
            bool fromSteps = false;
            foreach (var s in g?.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                fromSteps = true;
                Add(s.atomic);
            }
            if (!fromSteps && g?.header?.AtomicEffects != null)
                foreach (var e in g.header.AtomicEffects) Add(e);
            return def;
        }

        private int ActiveEffectCount
        {
            get
            {
                int n = 0;
                foreach (var fx in _card.Effects ?? new List<CardEffectData>()) if (IsActiveEffect(fx)) n++;
                return n;
            }
        }

        private int AuraEffectCount
        {
            get
            {
                int n = 0;
                foreach (var fx in _card.Effects ?? new List<CardEffectData>()) if (IsAuraEffect(fx)) n++;
                return n;
            }
        }

        private int AutoEffectCount
        {
            get
            {
                int n = 0;
                foreach (var fx in _card.Effects ?? new List<CardEffectData>())
                    if (fx != null && !IsAuraEffect(fx) && !IsActiveEffect(fx)) n++;
                return n;
            }
        }

        // ---- 卡面刷新（Recalculate 统一收口） ----

        /// <summary>卡面实时预览（2026-11-06 布局改版）：ACardView 静态快照——类型块/立绘/徽章/
        /// 效果行全量重绘（与手牌/战场渲染同源；FromCardDataFull 无运行态订阅，幂等）。</summary>
        private void RefreshPreview()
        {
            if (_previewView != null)
                _previewView.Apply(CardOverlayItem.FromCardDataFull(_card, "ComposerPreview"), CardOverlayLayout.Full);
        }

        private void RefreshCardFace(CardCostCalculator.Result result)
        {
            RefreshPreview();

            // fields/cost-row "CostSquares " 文本节点=卡费文字公式（2026-10-16 二次改版：方格退役，
            // 口式参考效果组合界面费用公式——逐项「标签＝值」＋折扣＋合计/分布）
            if (_typeCostText != null)
                _typeCostText.text = CardCostFormulaText(result);

            // 悬浮费用构成（完整逐行明细；文本公式是它的紧凑投影）——挂费用公式节点
            if (_typeCostText != null && result != null)
            {
                var lines = new List<string>();
                foreach (var l in result.Breakdown) lines.Add($"{l.Label} {l.Value:0.0}");
                if (result.Grants.Count > 0)
                    lines.Add("获得 " + string.Join(" ", result.Grants.Select(kv => $"{(ManaType)kv.Key} {(int)kv.Value}")));
                lines.Add($"总档位 D={result.Total:0}");
                Describe(_typeCostText, "卡牌费用（自动算费，手动声明已退役）——构成：\n" + string.Join("\n", lines));
            }
        }

        // ---- 卡面放大（2026-11-06）：全屏遮罩 + 放大卡居中（DeckBuilder OpenZoom 同款） ----

        /// <summary>放大当前组合卡：遮罩点亮、卡面层池化挂入放大槽（点卡面不关闭——控制器给卡实例
        /// 挂的空 OnClick 吞点击；点遮罩/空白还原）。</summary>
        private void OpenZoom(CardData card)
        {
            if (card == null) return;
            EnsureZoomOverlay();
            if (_zoomOverlay == null || _zoomSlot == null) return;
            _zoomBindings.Clear();
            _zoomBindings.Add(new CardOverlayBinding
            {
                Slot = _zoomSlot,
                Item = CardOverlayItem.FromCardDataFull(card, "ComposerZoom"),
                Layout = CardOverlayLayout.Full,
            });
            CardOverlayController.Instance.Bind(_zoomBindings);
            if (_zoomSlot.childCount > 0)
                ((RectTransform)_zoomSlot.GetChild(0)).localScale = Vector2.one * ZoomCardScale;
            _zoomOverlay.SetAsLastSibling(); // 置顶（表单/弹层之上）
            _zoomOverlay.gameObject.SetActive(true);
            Debug.Log("[UI点击] 卡面放大（组合预览）");
        }

        /// <summary>放大遮罩绑定（首次放大时）：遮罩烘焙在 CardUI.prefab overlay/zoom-overlay
        ///（2026-12-09 换肤起不再运行时建——全屏暗底 zoom-mask〔Button=点按还原〕+居中 360×648
        /// zoom-card 槽，默认隐藏；淡入动效在模板）。缺节点=报错空转，放大不可用（UI 只绑定不生成）。</summary>
        private void EnsureZoomOverlay()
        {
            if (_zoomOverlay != null) return;
            _zoomOverlay = Find("zoom-overlay");
            _zoomSlot = _zoomOverlay != null ? UiKit.FindDeep(_zoomOverlay, "zoom-card") : null;
            if (_zoomOverlay == null || _zoomSlot == null)
            {
                Debug.LogError("[CardComposer] 缺 overlay/zoom-overlay/zoom-card（CardUI.prefab）——卡面放大不可用");
                _zoomOverlay = null;
                _zoomSlot = null;
                return;
            }
            var maskBtn = UiKit.FindDeep(_zoomOverlay, "zoom-mask")?.GetComponent<UnityEngine.UI.Button>();
            if (maskBtn != null)
            {
                maskBtn.onClick.RemoveAllListeners();
                maskBtn.onClick.AddListener(CloseZoom);
            }
            _zoomOverlay.gameObject.SetActive(false);
        }

        /// <summary>还原放大态：关遮罩+清绑定（UGUI 卡面层回收放大卡实例；未开过=空转）。</summary>
        private void CloseZoom()
        {
            if (_zoomOverlay == null || !_zoomOverlay.gameObject.activeSelf) return;
            _zoomBindings.Clear();
            CardOverlayController.ClearActive();
            _zoomOverlay.gameObject.SetActive(false);
        }

    }
}
