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
        // ======================================== 载入编辑 / 新建 / 删除 ========================================

        /// <summary>载入已有卡编辑（覆盖替换语义；深拷贝容器、共享效果实例——效果合成器写回=整实例替换）。
        /// presetSource=true＝预设段预组卡（2026-10-31 参考效果库预设段）：另存通道——保存不触发
        /// 覆盖替换闸（源档=教学数据，改后内容哈希必换新 ID=另存新卡；被预组卡组引用不拦截）。</summary>
        private void LoadCardForEdit(CardData src, bool presetSource = false)
        {
            // 2026-11-05 ID 冻结：编辑既有卡带上原 id——保存走原地覆盖，卡组/存档引用不断。
            // 预设段=另存语义，故意清空 id 让其按内容重新分配。
            _card.ID = presetSource ? null : src.ID;
            _card.CardName = src.CardName;
            _card.Supertype = src.Supertype;
            _card.Illustration = src.Illustration;
            _card.Power = src.Power;
            _card.Life = src.Life;
            // 体力（2026-12-26 D1）：拷贝源卡体力；非生物不填（null）。null=未填——输入框回显缺省 1，保存闸按 1 落值。
            _card.Stamina = src.Supertype == Cardtype.Creature ? src.Stamina : null;
            _card.Durability = src.Durability;
            // 缺失的引用无法由表单还原，必须提示并阻止覆盖原稿。
            _card.ImportErrors.Clear();
            _card.ImportErrors.AddRange(src.ImportErrors);
            _card.Keywords = src.Keywords != null ? new List<string>(src.Keywords) : new List<string>();
            _card.Tags = src.Tags != null ? new List<string>(src.Tags) : new List<string>();
            _card.Effects = src.Effects != null ? new List<CardEffectData>(src.Effects) : new List<CardEffectData>();
            _card.Cost = src.Cost != null ? src.Cost.Clone() : null;
            //（卡级 PayloadCost 已随 2026-11-08 代价效果级化整删——代价随效果 Costs 走效果数据）
            _card.ArrowDirections = src.ArrowDirections;
            _card.LinkAuras = src.LinkAuras != null ? new List<LinkAuraData>(src.LinkAuras) : null;
            // 打开旧卡保留单独权限，不代选缺失的方式。
            _card.AttackAbility = src.AttackAbility;
            _card.GuardAbility = src.GuardAbility;
            _card.AttackStyle = src.AttackStyle;
            _card.DefenseStyle = src.DefenseStyle;
            _card.SpeedBonus = src.SpeedBonus;
            _card.ResetCache();
            _card.AggregateEffectAuras(true);
            _editingOriginalId = src.ID;
            _editingPresetSource = presetSource;
            _kind = MapKind(src.Supertype);
            ResetSlotState(); // 槽位选中/空槽随载入复位（追加态）

            // 载入归一（2026-10-16 槽位化）：生物属性 null 视作 0（必填口径只看输入框留空）；
            // 非生物关键词违规旧卡直接清空（关键词=生物专属），防隐藏区无法移除的死锁
            bool purgedKeywords = _kind != CardKind.Creature && _card.Keywords.Count > 0;
            if (purgedKeywords) _card.Keywords = new List<string>();
            if (_kind == CardKind.Creature)
            {
                // D1 最低身材：攻击最低 0、生命最低 1、体力最低 1（旧卡 null/0 归一；输入框留空仍按未填拦保存）
                _card.Power = Math.Max(0, _card.Power ?? 0);
                _card.Life = Math.Max(MinCreatureLife, _card.Life ?? MinCreatureLife);
                if (_card.Stamina.HasValue) _card.Stamina = Math.Max(MinCreatureStamina, _card.Stamina.Value);
            }

            SyncNameInput();
            SyncKindButtons();
            RebuildCardPanels();
            ShowToast((purgedKeywords ? "该卡带本体关键词——已按「关键词为生物专属」清空；" : "")
                + $"编辑：{_card.CardName ?? src.ID}"
                + (presetSource ? "（预设卡——保存＝另存新卡，源档不动）" : "（保存将覆盖替换旧卡）"));
        }

        private void OnNewCard()
        {
            _card.ID = null; // 2026-11-05 ID 冻结：新建卡无 id，保存时按内容指纹分配
            _card.CardName = $"新建·{++_newCardSeq}"; // 默认名（2026-10-23 定案：不补零、无上限）；玩家可改
            _card.Supertype = Cardtype.Creature;
            _card.Illustration = null; // 立绘复位（画廊高亮随 RefreshCardFace 对账）
            _card.Power = 0;
            _card.Life = MinCreatureLife;          // 2026-12-26 D1 最低身材：生命缺省 1
            _card.Stamina = MinCreatureStamina;    // 2026-12-26 D1 体力输入：缺省 1
            _card.Durability = 0;
            _card.ImportErrors.Clear();
            _card.Keywords = new List<string>();
            _card.Tags = new List<string>();
            _card.Effects = new List<CardEffectData>();
            _card.Cost = null;
            //（卡级 PayloadCost 已随 2026-11-08 代价效果级化整删）
            _card.ArrowDirections = default;
            _card.LinkAuras = null;
            _card.AttackAbility = _card.GuardAbility = false;
            _card.AttackStyle = AttackStyle.None;
            _card.DefenseStyle = DefenseStyle.None;
            _card.SpeedBonus = 0;
            _card.ResetCache();
            _editingOriginalId = null;
            _editingPresetSource = false;
            _kind = CardKind.Creature;
            ResetSlotState(); // 槽位选中/空槽复位（追加态）

            SyncNameInput();
            SyncKindButtons();
            RebuildCardPanels();
        }

        /// <summary>槽位选中态与空槽全清（载入/新建复位；不触右栏刷新——调用方随全量刷新）。</summary>
        private void ResetSlotState()
        {
            _selType = null;
            _selIndex = -1;
            _emptySlots.Clear();
        }

        private void RebuildCardPanels()
        {
            SyncZoneVisibility();
            SyncBasicAbility();
            SyncAttributeInputs(); // 2026-12-26 D1：载入/新建/切型后属性区显隐 + 第三行「体力/耐久」文案与图标对账
            BuildArtGallery(); // 画廊高亮随载入/新建对账（类型换源后的统一收口）
            RefreshSlots();
            SetAttrTexts(); // 攻/血留空口径：新建空、载入回显
            _card.AggregateEffectAuras(true);
            Recalculate();
            RefreshPool();
        }

        // ======================================== 教学四探针（2026-12-13，CreationGuideOverlay.Probe 的只读口） ========================================

        /// <summary>教学四开课强制回到空白新卡（CreationGuide.EnterStage 调）：屏实例按类型缓存——玩家此前
        /// 手动编辑过的卡会留在实例里，不复位就会被当成「正在做的卡」。右栏复位到卡池视图（默认入口同款；
        /// 随后的加槽步会自动切到效果库）。</summary>
        internal void GuideBeginNewCard()
        {
            OnNewCard();
            RefreshLibrary();
            ShowRightView(true);
        }

        /// <summary>判据 card.statsFilled：攻击/生命两框都已是 ≥1 的整数。输入框默认带「0」——只判非空的话
        /// 一进屏判据就成立，玩家还没动这一步就被跳走（2026-12-13 Play 走查实测）；解析口径与
        /// BindIntInput 的 onValueChanged（int.TryParse）一致。</summary>
        internal bool GuideStatsFilled()
            => PositiveInt(_attackInput?.text) && PositiveInt(_lifeInput?.text);

        private static bool PositiveInt(string s)
            => int.TryParse(s?.Trim(), out var v) && v > 0;

        /// <summary>判据 card.slotAdded：卡上存在对应类型的空槽（active=主动槽，否则=自动槽）。</summary>
        internal bool GuideHasEmptySlot(bool active)
            => _emptySlots.TryGetValue(active ? ZoneId.Effect : ZoneId.Passives, out var n) && n > 0;

        /// <summary>判据 card.effectAttached：卡上已挂的效果里有一条的 id 在给定集合内（按 Id 与内容哈希双查——
        /// 效果库图 id=内容哈希，快照内容不变时两者相同）。</summary>
        internal bool GuideHasAnyEffect(HashSet<string> ids)
            => ids != null && _card.Effects != null && _card.Effects.Any(fx =>
                   fx != null && (ids.Contains(fx.Id) || ids.Contains(ContentHasher.HashEffectOf(fx))));

        /// <summary>删除卡池中的当前卡（2026-10-16 强制删除机制定案）：无引用直接删；
        /// 被卡组引用→TipPanel 提示+允许强制（2026-10-18 弹窗统一）——强删后卡组断链，卡组界面按
        /// DeckCompositionValidator.MissingIds 标记「不可用」。</summary>
        private void OnDeleteCard()
        {
            if (_editingPresetSource)
            {
                ShowToast("预设卡为教学数据源档，不可删——载入改动保存即另存新卡");
                return;
            }
            if (string.IsNullOrEmpty(_editingOriginalId))
            {
                ShowToast("未在编辑已有卡——先在右栏「卡池」点击要删的卡载入，再点删除");
                return;
            }
            var refs = ReferenceAudit.DecksReferencingCard(_editingOriginalId);
            if (refs.Count == 0)
            {
                DeleteCurrentCard(0);
                return;
            }
            ConfirmForceDeleteCardAsync(refs).Forget();
        }

        /// <summary>强删确认（TipPanel 双键）：取消/拆屏=null/否=不动。</summary>
        private async UniTaskVoid ConfirmForceDeleteCardAsync(List<string> refs)
        {
            if (await Tips.ShowAsync(
                    $"「{_card.CardName}」被 {refs.Count} 个卡组引用：\n{string.Join("、", refs)}\n\n"
                    + "强制删除后这些卡组将断链（卡组界面会标记「断链·不可用」）。",
                    "强制删除", "取消") != true)
                return;
            DeleteCurrentCard(refs.Count);
        }

        private void DeleteCurrentCard(int brokenDecks)
        {
            if (!CardConfigSerializer.Remove(_editingOriginalId))
            {
                ShowToast("删除失败：卡表中未找到该 ID（可能已被外部修改——重进界面刷新卡池）");
                return;
            }
            CardCatalog.Invalidate();
            CorpusCache.Clear();
            TutorialCreationFlow.NotifyCardsChanged(); // 教学四走查检查点检测（未开课零行为）
            var deleted = _card.CardName;
            OnNewCard();
            RefreshLibrary();
            ShowToast(brokenDecks > 0
                ? $"已删除「{deleted}」——{brokenDecks} 个卡组引用断链，卡组界面已标记不可用"
                : $"已从卡表删除「{deleted}」");
        }

        // ======================================== 中栏表单逻辑 ========================================

        private static CardKind MapKind(Cardtype type)
        {
            switch (type)
            {
                case Cardtype.Spell: return CardKind.Spell;
                case Cardtype.Enchantment: return CardKind.Enchantment;
                default: return CardKind.Creature;
            }
        }

        // ---------- 业务类型 → 后端字段 ----------
        // 设置 Supertype；清掉与新类型无关的额外字段（保持模型干净）。
        private void ApplyKindToCard()
        {
            switch (_kind)
            {
                case CardKind.Creature:
                    _card.Supertype = Cardtype.Creature;
                    _card.AttackAbility = _card.GuardAbility = false;
                    _card.AttackStyle = AttackStyle.None;
                    _card.DefenseStyle = DefenseStyle.None;
                    // 最低身材（D1）：攻击最低 0、生命最低 1、体力最低 1（从非生物切回时 null 归一到缺省值）
                    _card.Power = Math.Max(0, _card.Power ?? 0);
                    _card.Life = Math.Max(MinCreatureLife, _card.Life ?? MinCreatureLife);
                    _card.Stamina = Math.Max(MinCreatureStamina, _card.Stamina ?? MinCreatureStamina);
                    _card.Durability = 0; // 耐久是建筑专属
                    _card.SpeedBonus = 0; // 字段已退役（2026-10-15 改版：速度动态算不落字段）
                    if (_card.Illustration == "Title") _card.Illustration = null; // Title=奇迹/建筑默认图，生物清回占位
                    // 2026-12-26 关键词系统改版：生物不可挂光环（连接/范围都拒）——切到生物时
                    // 清掉与生物类型不匹配的光环形态效果/箭头/条目（旧 12-13「切到生物保留光环」作废）。
                    _card.LinkAuras = new List<LinkAuraData>();
                    _card.ArrowDirections = HexDirection.None;
                    _card.Effects?.RemoveAll(fx => IsAuraEffect(fx));
                    break;
                case CardKind.Spell:
                    _card.Supertype = Cardtype.Spell;
                    _card.Power = null;
                    _card.Life = null;
                    _card.Stamina = null; // 体力=生物专属（D1）；非生物不填
                    _card.Durability = 0;
                    _card.AttackAbility = _card.GuardAbility = false;
                    _card.AttackStyle = AttackStyle.None;
                    _card.DefenseStyle = DefenseStyle.None;
                    _card.SpeedBonus = 0;
                    _card.Illustration = "Title"; // 2026-11-06 默认图定案：奇迹自动选 Title（占位项可清空）
                    _card.LinkAuras = new List<LinkAuraData>(); // 奇迹只挂主动效果
                    _card.ArrowDirections = HexDirection.None;
                    _card.Keywords = new List<string>(); // 关键词=生物专属（2026-10-16 槽位化）
                    break;
                case CardKind.Enchantment:
                    _card.Supertype = Cardtype.Enchantment;
                    _card.Durability = System.Math.Max(1, _card.Durability); // 建筑最低耐久，切卡型即同步表单
                    _card.Power = null;
                    _card.Life = null; // 建筑=耐久体（2026-09-24 定案），不用攻/血
                    _card.Stamina = null; // 体力=生物专属（D1）；非生物不填
                    _card.AttackAbility = _card.GuardAbility = false;
                    _card.AttackStyle = AttackStyle.None;
                    _card.DefenseStyle = DefenseStyle.None;
                    _card.SpeedBonus = 0; // 速度通道退役（2026-10-15 改版：建筑禁主动，免费点全投耐久）
                    _card.Illustration = "Title"; // 2026-11-06 默认图定案：建筑自动选 Title（占位项可清空）
                    _card.Keywords = new List<string>(); // 关键词=生物专属（2026-10-16 槽位化）
                    break;
            }
        }

        private bool HasStats => _kind == CardKind.Creature;
        private bool HasDurability => _kind == CardKind.Enchantment;

        // ======================================== 效果槽（effect 区=主动 / passives 区=其余） ========================================

        /// <summary>主动效果判据（CardOverlayItem.FromCardDataFull / FromHand 同源）：主动=时机 ∈
        /// {Activate_Active, Activate_Instant}。预览侧多主动奇迹（≥2）逐效果成行（ActiveEffectLines），
        /// 单主动卡才「首个上 effect 区」，其余（自动/触发）归被动。
        /// internal（2026-11-13）：DeckStatsAccountant 卡组统计口径复用。</summary>
        internal static bool IsActiveEffect(CardEffectData fx)
        {
            if (fx == null) return false;
            var t = (TriggerTiming)fx.TriggerTiming;
            return t == TriggerTiming.Activate_Active || t == TriggerTiming.Activate_Instant;
        }

        /// <summary>效果级净费（2026-11-06 方格改版数据源）：带效果级代价的主动效果=发动费−抵扣
        ///（EffectActivationGate.NetBill 单源：先灰后最高费用色、逐色 ≥0）；无代价行 null
        ///（调用方回落锚价/模式费账单）。原「发动费→抵扣→净费」公式文本随本改版退役——
        /// 信息由 CostSquares 双组承载（费用组=净费、代价组=EffectPayloadCostOf）。
        /// 2026-11-09 逐色进位：返回值=卡侧显示/支付整数口径；<see cref="ActiveEffectCostParts"/>
        /// 仍出真值（它是代价抵扣计算的输入，勿在彼处取整）。</summary>
        internal static ElementCost ActiveEffectNetCost(CardEffectData fx)
        {
            var (fee, pts, net, atom) = ActiveEffectCostParts(fx);
            return fee == null ? null : ElementPaymentValidator.CeilBill(net);
        }

        /// <summary>效果级代价分色面 → ElementCost（Cost2 代价组数据源，2026-11-06）：经 ConvertOne
        /// 契约转换（违约行剔除同运行时）→ PayloadGrantByColor 按原子可产出色记账。
        /// null=无效果级代价（调用方回落卡级施放代价 PayloadCost）。</summary>
        internal static ElementCost EffectPayloadCostOf(CardEffectData fx)
        {
            if (fx?.Costs == null) return null;
            var def = CardEffectConverter.ConvertOne(fx, "COMPOSER_COST_PREVIEW");
            var special = def?.Costs != null
                ? def.Costs.Where(c => c != null && c.Type != CostType.ElementConsume).ToList()
                : null;
            if (special == null || special.Count == 0) return null;
            var grant = CardCostService.PayloadGrantByColor(special);
            if (grant == null || grant.Count == 0) return null;
            var cost = new ElementCost();
            foreach (var kv in grant) cost[kv.Key] = kv.Value;
            return cost.IsZero ? null : cost;
        }

        /// <summary>P5 净费四段（发动费/抵扣点/净费/首个代价原子）：数据口=fx.Costs 首个 payload 条目，经
        /// CardEffectConverter 装载（契约校验同运行时）→ EffectActivationGate 抵扣；无代价行 fee=null。
        /// internal（P4 2026-10-29）：ACard 卡面内联同源复用。</summary>
        internal static (ElementCost fee, int pts, ElementCost net, CardCore.AtomicEffectInstance atom) ActiveEffectCostParts(CardEffectData fx)
        {
            if (!IsActiveEffect(fx) || fx?.Costs == null) return (null, 0, null, null);
            // payload/payloads 两形态同收（2026-11-06 修复：此前只认 legacy ce.payload——
            // 新形态 payloads 的代价行文本有、净费公式/抵扣读数恒缺）
            bool hasPayload = false;
            foreach (var ce in fx.Costs)
            {
                var ps = ce?.AllPayloads();
                if (ps == null) continue;
                foreach (var p in ps)
                    if (p != null && !string.IsNullOrEmpty(p.refId)) { hasPayload = true; break; }
                if (hasPayload) break;
            }
            if (!hasPayload) return (null, 0, null, null);
            var def = CardEffectConverter.ConvertOne(fx, "COMPOSER_NET_PREVIEW");
            var special = def?.Costs != null
                ? def.Costs.Where(c => c != null && c.Type != CostType.ElementConsume).ToList()
                : null;
            if (special == null || special.Count == 0) return (null, 0, null, null); // 契约违约被剔除——不显示
            int pts = EffectActivationGate.DeductionPoints(special);
            if (pts <= 0) return (null, 0, null, null);
            var fee = CostDerivationService.DeriveElementCosts(def, 0);
            var atom = special.SelectMany(c => c.Payloads ?? new List<CardCore.AtomicEffectInstance>())
                .FirstOrDefault(a => a != null);
            return (fee, pts, EffectActivationGate.NetBill(fee, special), atom);
        }

        /// <summary>槽行重建（2026-10-16 二次改版）：四类槽行=克隆对应单槽模板（text 标题/des 内容/delete 删除钮）；
        /// 已填槽在前、空槽在后；选中槽=白描边+行底色。效果全文写进 des。</summary>
        private void RefreshSlots()
        {
            EnsureCardLists();
            if (_editorRoot == null) return;
            // 删槽后选中下标越界回收（空槽 -1 不动）
            if (_selIndex >= 0)
            {
                if (_selType == ZoneId.Effect || _selType == ZoneId.Passives)
                {
                    if (_selIndex >= _card.Effects.Count) _selIndex = -1;
                }
                else if (_selType == ZoneId.Keys && _selIndex >= _card.Keywords.Count)
                {
                    _selIndex = -1;
                }
            }
            ClearRuntimeChildren(FormContent());
            BuildSlots(ZoneId.Effect); // cost 区已随 2026-11-06 代价挪构筑期退役（模板删除）
            BuildSlots(ZoneId.Passives);
            BuildSlots(ZoneId.Keys);
            SyncAddSlotButtons();
            if (_selType == ZoneId.Keys) RefreshLibrary();
            RefreshPreview(); // 卡面效果行随槽内容同拍（多数路径随后还有 Recalculate 兜底）
        }

        /// <summary>逐槽行渲染：已填（数据下标）在前、空槽（_emptySlots）在后；
        /// 与卡型不匹配的已填槽仍渲染（可删——保存闸兜底拦）。</summary>
        private void BuildSlots(ZoneId id)
        {
            if (!_slotTemplates.TryGetValue(id, out var tpl) || tpl == null) return;
            int filled = FilledSlotCount(id);
            int empties = EmptySlotCount(id);
            if (filled == 0 && empties == 0) return;
            int ordinal = 0;
            for (int i = 0; i < filled; i++) MakeSlotRow(id, tpl, i, ordinal++);
            for (int e = 0; e < empties; e++) MakeSlotRow(id, tpl, -1, ordinal++);
        }

        /// <summary>中栏表单滚动内容（2026-11-06 布局改版：CardPreView 内联 form-scroll/viewport/content）——
        /// 槽模板与克隆行的共同父（与 ACard 卡面实例的内部 form-scroll 是两棵树）。</summary>
        private RectTransform FormContent()
        {
            if (_formContent == null && _editorRoot != null)
                _formContent = _editorRoot.Find("form-scroll/viewport/content") as RectTransform;
            return _formContent;
        }

        /// <summary>单槽行（克隆模板）：text=序号标题、des=效果全文/关键词/代价文案（空槽=操作提示）、
        /// delete=删除（已填删数据/空槽删占位）；行点击=选中该槽（右栏按槽类型过滤，点选候选填入）。
        /// 模板版式（2026-12-09 换肤）：760×76 横向布局行=标题 104+des 弹性宽（58 高·16 号 13–16 自适应·
        /// 三行内省略——行高与原版 76 一致，长效果全文仍可读）+
        /// setderivant 自然宽钮（仅 effect/passives 模板带，BindSetDerivant 控显隐）+delete 72×32。
        /// 行内横向溢出由 des 独自吸收：其 LayoutElement 为弹性填充件（最小宽 0/首选宽显式 0/弹性 1，
        /// 首选宽填 −1＝忽略、TMP 自然宽会顶上），标题/setderivant/delete 保持自身宽度不被等比压缩。</summary>
        private void MakeSlotRow(ZoneId id, RectTransform tpl, int dataIndex, int ordinal)
        {
            var formCt = FormContent();
            var row = formCt != null ? UiKit.CloneTemplateFrom(formCt, tpl.name, formCt) : null;
            if (row == null) return;
            row.name = "rt-slot";
            // 紧跟同类型模板之后排布（content 内三类分组：effect→passives→keys；cost 模板已随
            // 2026-11-08 代价效果级化退役；加钮行 add-slot 不在 content 内——是 CardPreView 直属节点，
            // 与小节标题 hdr-slots 同行、在其右侧）
            row.SetSiblingIndex(tpl.GetSiblingIndex() + 1 + ordinal);

            bool selected = _selType == id && _selIndex == dataIndex;
            var img = row.GetComponent<Image>();
            if (img != null && selected) img.color = UiStyle.SelectedRowBg;
            var ol = row.GetComponent<Outline>();
            if (ol != null)
            {
                if (selected)
                {
                    ol.effectColor = UiStyle.TextPrimary; // 选中=白描边
                    ol.enabled = true;
                }
                else if (_slotOutlineBase.TryGetValue(id, out var b))
                {
                    ol.effectColor = b.color;
                    ol.enabled = b.on;
                }
            }

            var title = UiKit.FindDeep(row, "text")?.GetComponent<TMP_Text>();
            if (title != null) title.text = SlotTitle(id, ordinal);
            var des = UiKit.FindDeep(row, "des")?.GetComponent<TMP_Text>();
            if (des != null)
            {
                des.text = SlotDesText(id, dataIndex);
                des.color = dataIndex < 0 ? UiStyle.TextHint
                    : (!TypeEnabledForKind(id) ? UiStyle.ErrorRed : UiStyle.TextBody);
            }

            var del = UiKit.FindDeep(row, "delete")?.GetComponent<UnityEngine.UI.Button>();
            if (del != null)
            {
                var capturedIndex = dataIndex;
                del.onClick.RemoveAllListeners();
                del.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] 槽delete " + id + " #" + (capturedIndex + 1));
                    DeleteSlot(id, capturedIndex);
                });
                Describe(del, capturedIndex < 0
                    ? $"删除这个空{TypeZh(id)}槽（未填内容，不影响卡数据）"
                    : $"删除该{TypeZh(id)}槽内容（卡面光环随剩余内容重算；要改内容=删后重挂）");
            }

            var btn = row.GetComponent<UnityEngine.UI.Button>();
            if (btn != null)
            {
                var capturedIndex = dataIndex;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() =>
                {
                    Debug.Log("[UI点击] 槽行选中 " + id + " #" + (capturedIndex + 1));
                    SelectSlot(id, capturedIndex);
                });
            }
            Describe((Component)btn ?? row, SlotRowDesc(id, dataIndex));
            BindSetDerivant(row, dataIndex); // 显隐=该效果含衍生物/变形原子（无钮模板空转）
        }

        private static string SlotTitle(ZoneId id, int ordinal) =>
            (id == ZoneId.Effect ? "主动槽" : id == ZoneId.Passives ? "自动槽" : "关键词")
            + (char)('①' + ordinal) + "：";

        /// <summary>槽行 des 内容：已填=渲染摘要单遍（效果名即全文定案下不再名+摘要并列）/关键词；
        /// 空槽=操作提示。与卡型不匹配的已填槽前缀⚠（保存闸兜底）。
        ///（代价槽已随 2026-11-08 代价效果级化整退役——代价=效果 Costs，编辑在效果合成器。）</summary>
        private string SlotDesText(ZoneId id, int dataIndex)
        {
            if (dataIndex < 0)
                return $"（空槽）点击行选中 → 右栏按「{TypeZh(id)}」过滤 → 点候选项填入此槽";
            string body;
            if (id == ZoneId.Keys)
            {
                body = KeywordZh(_card.Keywords[dataIndex]);
                var costZh = KeywordThreshold.Describe(_card.Keywords[dataIndex]);
                if (!string.IsNullOrEmpty(costZh)) body = $"[{costZh}] {body}";
                KeywordThreshold.UsedPoints(_card.Keywords, out int attack, out int life);
                if (!KeywordThreshold.TryGet(_card.Keywords[dataIndex], out _, out char stat, out _))
                    body = "[缺少档位] " + body;
                else if (stat == 'L' ? life > (_card.Life ?? 0) : attack > (_card.Power ?? 0))
                    body = "[超支] " + body;
            }
            else
            {
                var fx = _card.Effects[dataIndex];
                var name = string.IsNullOrEmpty(fx?.DisplayName) ? $"效果 #{dataIndex + 1}" : fx.DisplayName;
                // des 只显渲染摘要单遍（2026-11-06 修复双写）：效果名=保存时渲染全文（效果合成器
                // 2026-10-03 定案 CurrentDisplayName=RenderEffectSummary）——名+摘要并列把同一效果
                // 写两遍，渲染文案改版后两遍句式还会分叉（「；若」旧名 vs「，如果」新析）。
                // 与卡面 FromCardDataFull/卡池行同源；空摘要（无步骤）回落名字。
                string prefix = id == ZoneId.Passives && IsAuraEffect(fx) ? "[光环] " : "";
                var summary = fx == null ? "" : AtomText.RenderEffectSummary(
                    new EffectGraphData(name) { header = fx, steps = fx.Steps }, _card);
                body = string.IsNullOrEmpty(summary) ? prefix + name : prefix + summary;
                // 卡级代价显示口已随 2026-11-06「代价全面并入效果级」定案退役——效果级 Costs 的
                // 「，【代价】…」由 RenderEffectSummary 拼进 summary；净费/代价读数在中栏 ACard 行级方格
            }
            return TypeEnabledForKind(id) ? body : "⚠与本卡类型不匹配（保存会被拦）——删除或换型\n" + body;
        }

        private string SlotRowDesc(ZoneId id, int dataIndex) => dataIndex < 0
            ? $"选中这个空{TypeZh(id)}槽：右栏自动按「{TypeZh(id)}」过滤候选，点选填入此槽"
            : id switch
            {
                ZoneId.Keys => "关键词：选中后右栏列出关键词目录（点选=替换；无槽位数量上限，受属性点预算约束）",
                _ => "效果槽：选中后右栏列出对应形态的效果（点选=整实例替换此槽）",
            };

        /// <summary>槽删除：已填=删数据（效果/关键词），空槽=回收占位。
        ///（代价槽已随 2026-11-08 代价效果级化整退役——代价随效果删除。）</summary>
        private void DeleteSlot(ZoneId id, int dataIndex)
        {
            if (dataIndex < 0)
            {
                _emptySlots[id] = Mathf.Max(0, EmptySlotCount(id) - 1);
                if (_selType == id && _selIndex < 0) DeselectSlot();
                else RefreshSlots();
                return;
            }
            switch (id)
            {
                case ZoneId.Effect:
                case ZoneId.Passives:
                    RemoveAttachedAt(dataIndex); // 内部已刷新+重算
                    return;
                default:
                    _card.Keywords.RemoveAt(dataIndex);
                    _card.ResetCache();
                    break;
            }
            if (_selType == id && _selIndex == dataIndex) DeselectSlot();
            else RefreshSlots();
            Recalculate();
        }

        /// <summary>填入成功后回收一个该类型空槽（选中空槽填入=显式消费；全量视图追加=兜底回收防空槽累计超容）。</summary>
        private void ConsumeEmptySlot(ZoneId id)
        {
            _emptySlots[id] = Mathf.Max(0, EmptySlotCount(id) - 1);
        }

        private void RemoveAttachedAt(int index)
        {
            if (index < 0 || index >= _card.Effects.Count) return;
            _card.Effects.RemoveAt(index);
            // 光环随效果回收：移除效果后按剩余效果重算卡面光环
            _card.AggregateEffectAuras(true);
            _card.ResetCache();
            if ((_selType == ZoneId.Effect || _selType == ZoneId.Passives) && _selIndex == index) DeselectSlot();
            else RefreshSlots();
            Recalculate();
        }

        // ======================================== 代价栏（已整退役 2026-11-08 代价效果级化） ========================================
        //（FillPayloadCost/CostEligibleRow/CostRowPreview/BuildLibraryPayloadView/_costParamValue
        //  随卡级代价整删——代价唯一编辑口=效果合成器有限分支「支付代价」门，数据=CardEffectData.Costs；
        //  代价行文案/抵扣读数随效果行渲染（EffectPayloadCostOf 行级代价组）。）

        /// <summary>代价全价合计（逐原子 PayloadUnitGrant 求和——门槛/补偿同锚）。</summary>
        private static int PayloadTotalGrant(List<CardCore.AtomicEffectEntry> atoms)
        {
            int total = 0;
            foreach (var e in atoms ?? new List<CardCore.AtomicEffectEntry>())
            {
                var inst = CardEffectConverter.ConvertPayloadForDisplay(e);
                if (inst != null) total += CostDerivationService.PayloadUnitGrant(inst);
            }
            return total;
        }

        // ======================================== 关键词（keys 行；生物专属；2026-12-26 无槽位数量上限，按属性点预算） ========================================

        // 关键词区并入统一槽行渲染（克隆 keys 模板），删除走槽行 delete，添加走 addkeys 进入关键词目录。
        // 2026-12-26 D3：印刷关键词不占效果槽、不计槽位费（生物效果槽 1 灰/槽只按效果条数计）；数量由 KeywordThreshold 档位属性点预算决定。

        /// <summary>右栏关键词候选行点击 → 填入关键词列表（选中已填关键词=替换；未选=追加；
        /// 去重+档位属性点预算闸；保存时以 effectIds 直接引用原子 refId）。</summary>
        private void FillKeyword(KeywordCatalogEntry kw)
        {
            if (kw == null || string.IsNullOrEmpty(kw.Id)) return;
            if (_kind != CardKind.Creature)
            {
                ShowToast("关键词为生物专属——奇迹/建筑不可装关键词");
                return;
            }
            bool replacing = _selType == ZoneId.Keys && _selIndex >= 0 && _selIndex < _card.Keywords.Count;
            if (_card.Keywords.Where((k, i) => i != (_selType == ZoneId.Keys ? _selIndex : -1)).Contains(kw.Id))
            {
                ShowToast($"已有关键词：{kw.DisplayName}");
                return;
            }
            int replaceIndex = replacing ? _selIndex : -1;
            if (!KeywordThreshold.CanConfigure(_card, kw.Id, replaceIndex, out var budgetReason))
            {
                ShowToast($"无法添加「{kw.DisplayName}」：{budgetReason}");
                return;
            }
            if (replacing) _card.Keywords[_selIndex] = kw.Id;
            else _card.Keywords.Add(kw.Id);
            _card.ResetCache();
            RefreshSlots();
            Recalculate();
            ShowToast(replacing ? $"已替换关键词 {_selIndex + 1}：{kw.DisplayName}" : $"已添加关键词：{kw.DisplayName}");
        }

        // ========================================（系统效果直加段已删 2026-11-05） ========================================

        // 充能直加行（AddChargeDirectRow/FillChargeDirect）已随 2026-11-05 改版删除；
        // 2026-11-15 充能整链删除——卡组合界面不再提供充能挂载。

    }
}
