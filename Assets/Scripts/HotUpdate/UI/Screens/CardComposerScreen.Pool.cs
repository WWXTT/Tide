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
        // ======================================== 左栏：卡池筛选 ========================================

        /// <summary>过滤 chips 绑定（颜色行预制体烘焙 chip-{Color}；缺 chip 容错跳过——2026-10-16 prefab 无 chip-Gray）。
        /// 多选定案：再点同色移除；「全部」=清空。白/黑 chip 已随 2026-10-29 P4 色序清尾失活
        ///（UIColor 成员删除后不接线——防「可见但点不动」）。</summary>
        private void BindPoolFilter()
        {
            if (_poolFilter == null) return;
            foreach (var legacy in new[] { "chip-Black", "chip-White" })
            {
                var dead = UiKit.FindDeep(_poolFilter, legacy);
                if (dead != null) dead.gameObject.SetActive(false);
            }
            foreach (UIColor color in Enum.GetValues(typeof(UIColor)))
            {
                var captured = color;
                var chipRt = UiKit.FindDeep(_poolFilter, $"chip-{captured}");
                var chip = chipRt != null ? chipRt.GetComponentInChildren<UnityEngine.UI.Button>(true) : null;
                if (chip == null) continue;
                chip.onClick.AddListener(() =>
                {
                    if (captured == UIColor.All) _colorFilterSet.Clear();
                    else if (!_colorFilterSet.Remove(captured)) _colorFilterSet.Add(captured);
                    UpdatePoolFilter();
                    RefreshPool();
                });
                Describe(chip, captured == UIColor.All
                    ? "颜色筛选「全部」：清空已选颜色，不过滤"
                    : $"{ManaTypeNames.ZhNameOf(ManaOf(captured))}筛选（可多选）：只保留费用颜色都在所选集合内的卡；「全部」=清空");
                _filterChips[captured] = chip;
            }
            UpdatePoolFilter();
        }

        private void UpdatePoolFilter()
        {
            foreach (var kv in _filterChips)
            {
                bool active = kv.Key == UIColor.All ? _colorFilterSet.Count == 0 : _colorFilterSet.Contains(kv.Key);
                var img = kv.Value.GetComponent<Image>();
                if (img != null)
                {
                    if (!_filterChipBase.TryGetValue(kv.Key, out var baseCol)) _filterChipBase[kv.Key] = baseCol = img.color;
                    img.color = active ? UiStyle.ChipActiveBg : baseCol;
                }
                var ol = kv.Value.GetComponent<Outline>();
                if (active && ol == null)
                {
                    ol = kv.Value.gameObject.AddComponent<Outline>();
                    ol.effectColor = UiStyle.ChipActiveEdge;
                    ol.effectDistance = new Vector2(1.5f, -1.5f);
                }
                if (ol != null)
                {
                    ol.effectColor = UiStyle.ChipActiveEdge;
                    ol.enabled = active;
                }
            }
        }

        // ChipColors/Rgb（关键词 chip 配色）随 tpl-kwchip 退役删除——关键词槽行走统一模板视觉。

        // 行高=烘焙模板行高（2026-12-09 换肤：tpl-clr 44 / row 56）；字号不再由代码持有、全烘在模板
        // （行名 20 / meta·提示 16 / 表头·按钮文案 18）——原 25/18/16 三档字阶常量随之退役。
        private const float PoolRowH = 56f;   // 卡行高=模板行（56·32 圆片费标+名称+右侧标签，2026-10-27 对齐 DeckUI 行规格）
        private const float PoolBtnH = 44f;   // 空态「清除全部」钮行高=tpl-clr 模板
        private HashSet<string> _poolLibIds;  // 本轮刷新的库效果 id 集（断链标记，bind 时消费）
        private Color _poolRowBgDefault = Color.white; // 卡行模板底色（选中态还原基准，工厂首次捕获）
        private TMP_Text _helperMeasure; // 辅助行量高件=烘焙节点 right-panel/text-measurer（常激活·全透明，版式每次从模板标签抄）

        /// <summary>辅助行（提示/表头）行高=按模板标签版式在量高件上实测的 preferred 高度 + 上下各 4 内缩。
        /// <paramref name="tplName"/>=该行的模板名（tpl-hint 提示 16 号 / tpl-hdr 表头 18 号粗体），
        /// <paramref name="list"/>=该行所在列表（取内容宽=列表宽−16：列表内缩 4+标签内缩 4；模板取自其停靠点）。
        /// 量高件必须常激活（2026-12-09 实测）：TMP 对未激活对象（如停靠中的模板标签）不补动态字体字形，
        /// 量高恒 1.8px；UiKit.MeasureTextHeight 走 TMP 默认字体的隐藏量高件，与 PZD 标签度量不一致
        /// （一行字会量成数行高）。版式每次从模板标签抄——改模板字号无需同步代码；缺量高件才回落旧口径。</summary>
        private float HelperRowHeight(string text, string tplName, UiKit.Scroll list)
        {
            var ct = list != null ? list.Content : (_poolList != null ? _poolList.Content : _libraryList != null ? _libraryList.Content : null);
            float width = ct != null ? ct.rect.width - 16f : 610f;
            if (_helperMeasure == null)
            {
                var measurer = FindOptional("text-measurer");
                _helperMeasure = measurer != null ? measurer.GetComponent<TMP_Text>() : null;
            }
            var park = list != null ? UiKit.RecycledList.TemplatePark(list) : null;
            var tpl = park != null ? UiKit.FindDeep(park, tplName) : null;
            var lbl0 = tpl != null ? tpl.GetComponentInChildren<TMP_Text>(true) : null;
            if (_helperMeasure == null)
                return UiKit.MeasureTextHeight(text, width, lbl0 != null ? (int)lbl0.fontSize : 18) + 8f;
            if (lbl0 != null)
            {
                _helperMeasure.font = lbl0.font;
                _helperMeasure.fontStyle = lbl0.fontStyle;
                _helperMeasure.fontSize = lbl0.fontSize;
                _helperMeasure.characterSpacing = lbl0.characterSpacing;
                _helperMeasure.wordSpacing = lbl0.wordSpacing;
                _helperMeasure.lineSpacing = lbl0.lineSpacing;
            }
            return _helperMeasure.GetPreferredValues(text ?? "", Mathf.Max(50f, width), float.PositiveInfinity).y + 8f;
        }

        private void RefreshPool()
        {
            if (_poolRows == null) return;
            var pool = CardCatalog.LoadPlayPool(); // 教学专用卡/衍生物不进编辑器卡池预览
            _poolLibIds = ReferenceAudit.LibraryEffectIds(); // 卡池行⚠断链标记（删库效果联动）

            // 预组段（2026-10-31 参考效果库预设段定案）：主表回设计态清空后卡池常态空——
            // 预组卡组引用的卡只读并入展示（同 ID 副本已在主池则不重复列）；载入走另存通道
            var presets = PresetPoolCards(pool);

            IEnumerable<CardData> cards = pool;
            IEnumerable<CardData> presetCards = presets;
            if (_colorFilterSet.Count > 0)
            {
                cards = cards.Where(c => CostColorsWithin(c, _colorFilterSet));
                presetCards = presetCards.Where(c => CostColorsWithin(c, _colorFilterSet));
            }
            var tokens = _searchField != null ? TokenizeSearch(_searchField.text) : new List<string>();
            if (tokens.Count > 0)
            {
                cards = cards.Where(c => MatchCorpus(CorpusOf(c), tokens));
                presetCards = presetCards.Where(c => MatchCorpus(CorpusOf(c), tokens));
            }

            var sorted = CardSorter.Sort(cards).ToList();
            var sortedPresets = CardSorter.Sort(presetCards).ToList();
            if (tokens.Count > 0) // 搜索态名称命中置前
            {
                sorted = sorted.OrderByDescending(c => NameHitsAny(c, tokens)).ToList();
                sortedPresets = sortedPresets.OrderByDescending(c => NameHitsAny(c, tokens)).ToList();
            }

            _poolItems.Clear();
            // 排序仍按组分（生物前/法术后·2024-09-24 口径）；分组标题 UI 已删（2024-10-21）
            foreach (var c in sorted.Where(c => c.Supertype == Cardtype.Creature))
                _poolItems.Add(new PoolRowData { Kind = 1, Card = c, H = PoolRowH });
            foreach (var c in sorted.Where(c => c.Supertype != Cardtype.Creature))
                _poolItems.Add(new PoolRowData { Kind = 1, Card = c, H = PoolRowH });

            if (sortedPresets.Count > 0)
            {
                const string t = "—— 预设卡组卡（教学数据·载入改动保存＝另存新卡，源档不可删）——";
                _poolItems.Add(new PoolRowData
                {
                    Kind = 2, Text = t,
                    H = HelperRowHeight(t, "tpl-hint", _poolList),
                });
                foreach (var c in sortedPresets.Where(c => c.Supertype == Cardtype.Creature))
                    _poolItems.Add(new PoolRowData { Kind = 1, Card = c, Preset = true, H = PoolRowH });
                foreach (var c in sortedPresets.Where(c => c.Supertype != Cardtype.Creature))
                    _poolItems.Add(new PoolRowData { Kind = 1, Card = c, Preset = true, H = PoolRowH });
            }
            else if (sorted.Count == 0)
                AddPoolEmptyItems(pool.Count == 0 && presets.Count == 0, tokens);

            string poolSig = string.Join("|", _poolItems.Select(x => x.Card != null ? x.Card.ID : x.Kind + ":" + x.Text));
            if (_poolItems.Count > 0 && poolSig == _poolSig && _poolRows.Count == _poolItems.Count)
            {
                _poolRows.RebindVisible(); // 数据未变（点选载入仅选中高亮变）：不回顶重铺
                return;
            }
            _poolSig = poolSig;
            _poolRows.SetItems(_poolItems.Count, i => _poolItems[i].H);
        }

        /// <summary>预组卡组引用的卡集（预设段数据源·同效果库 AppendPresetEffectRows 口径）：
        /// DeckCatalog 预组 → cardIds → 逐 id 取卡；主池已存同 ID 副本不重复列（主表行为准）；
        /// 衍生物模板卡不进池（同 LoadPlayPool 口径）；多卡组同卡去重。</summary>
        private static List<CardData> PresetPoolCards(List<CardData> pool)
        {
            var poolIds = new HashSet<string>(pool.Select(c => c.ID));
            var result = new List<CardData>();
            var seen = new HashSet<string>();
            foreach (var deck in DeckCatalog.LoadPresets())
            {
                if (deck?.cardIds == null) continue;
                foreach (var cardId in deck.cardIds)
                {
                    if (string.IsNullOrEmpty(cardId) || !seen.Add(cardId)) continue;
                    if (poolIds.Contains(cardId)) continue;
                    var card = CardCatalog.GetById(cardId);
                    if (card == null || card.IsTokenTemplate) continue;
                    result.Add(card);
                }
            }
            return result;
        }

        /// <summary>卡池行工厂路由（kind 分池：1 卡行 / 2 提示 / 3 清筛选钮）。</summary>
        private UiKit.RecycledList.MakeFn PoolRowFactory(int kind)
        {
            switch (kind)
            {
                case 2: return MakePoolHintRow;
                case 3: return MakePoolClearRow;
                default: return MakePoolCardRow;
            }
        }

        /// <summary>辅助行工厂（提示/清筛选钮）：克隆 list-effects 的烘焙模板 tpl-*（inactive 直属子，
        /// Attach 接管时停靠 tpl-park）——版式/字号/图标在模板，代码只填数据（2026-12-09 换肤起不再
        /// 运行时拼节点）。缺模板=报错并回落空节点（绑定侧按缺控件空转）。</summary>
        private RectTransform MakePoolHelper(string tplName)
        {
            var rt = UiKit.CloneTemplateFrom(UiKit.RecycledList.TemplatePark(_poolList), tplName, _poolList.Content);
            if (rt == null)
            {
                Debug.LogError("[CardComposer] 缺 list-effects 辅助行模板 " + tplName + "（CardUI.prefab）——该行空白");
                rt = UiKit.Node(tplName.StartsWith("tpl-", StringComparison.Ordinal) ? tplName.Substring(4) : tplName, _poolList.Content);
            }
            return rt;
        }

        /// <summary>提示行结构（工厂）：克隆 tpl-hint（16 号提示色标签 lbl，内缩 4、自动换行——行高装配时
        /// 按该模板标签版式在量高件上实测，见 HelperRowHeight）。</summary>
        private RectTransform MakePoolHintRow() => MakePoolHelper("tpl-hint");

        /// <summary>清筛选钮行结构（工厂）：克隆 tpl-clr（左置按钮 btn=图标+「清除全部」18 号粗体，
        /// 清颜色+搜索词，空态用；监听 bind 时挂）。</summary>
        private RectTransform MakePoolClearRow() => MakePoolHelper("tpl-clr");

        /// <summary>卡行结构（工厂）：list-effects 自带 inactive row 模板克隆（Image+Button+cost 费标+name+meta）。</summary>
        private RectTransform MakePoolCardRow()
        {
            var row = CloneRow(_poolList);
            if (row == null) return UiKit.Node("row-miss", _poolList.Content);
            var img = row.GetComponent<Image>();
            if (img != null) _poolRowBgDefault = img.color; // 选中态还原基准
            return row;
        }

        /// <summary>卡池绑定：kind 分派（卡行/提示/清筛选钮）。</summary>
        private void BindPoolRow(RectTransform row, int index)
        {
            var item = _poolItems[index];
            switch (item.Kind)
            {
                case 2:
                {
                    var lbl = row.GetComponentInChildren<TMP_Text>(true);
                    if (lbl != null) lbl.text = item.Text;
                    return;
                }
                case 3:
                {
                    var btn = row.GetComponentInChildren<UnityEngine.UI.Button>(true);
                    if (btn == null) return;
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(() =>
                    {
                        _colorFilterSet.Clear();
                        if (_searchField != null) _searchField.SetTextWithoutNotify("");
                        UpdatePoolFilter();
                        RefreshPool();
                    });
                    Describe(btn, "清空颜色/搜索词全部筛选，恢复完整卡池");
                    return;
                }
            }

            // ---- 卡行（2026-10-27 行模板：f18 名称+右侧 f16 标签+26 圆片费标；详情文案在下方 Describe——
            // 2026-12-10 起右栏不在讲解范围，悬浮不上条，要看详情点行载入中间） ----
            var card = item.Card;
            bool selected = !string.IsNullOrEmpty(_editingOriginalId) && card.ID == _editingOriginalId;
            bool broken = (card.Effects ?? new List<CardEffectData>())
                .Any(fx => fx != null && !string.IsNullOrEmpty(fx.Id) && !_poolLibIds.Contains(fx.Id));

            var keywords = (card.Keywords ?? new List<string>())
                .Select(KeywordZh).Where(s => !string.IsNullOrEmpty(s)).ToList();
            var summaries = (card.Effects ?? new List<CardEffectData>())
                .Select(fx => AtomText.RenderEffectSummary(
                    new EffectGraphData(fx.DisplayName) { header = fx, steps = fx.Steps }, card))
                .Where(s => !string.IsNullOrEmpty(s)).ToList();
            var detailParts = new List<string>();
            if (keywords.Count > 0) detailParts.Add(string.Join("·", keywords));
            if (summaries.Count > 0) detailParts.Add(string.Join("｜", summaries));

            string displayName = (string.IsNullOrEmpty(card.CardName) ? card.ID : card.CardName);
            if (item.Preset) displayName = "［预设］" + displayName;
            var nameText = UiKit.FindDeep(row, "name")?.GetComponent<TMP_Text>();
            if (nameText != null)
            {
                nameText.text = (broken ? "⚠ " : "") + displayName;
                nameText.color = broken ? UiStyle.ErrorRed : new Color(0.88f, 0.9f, 0.93f); // 行池复用须显式还原
            }
            var metaText = UiKit.FindDeep(row, "meta")?.GetComponent<TMP_Text>();
            if (metaText != null) metaText.text = CardRowText.TypeStatOf(card);
            CardRowText.BindCostNode(row, card); // 费用=消耗+代价（2026-11-13 统一缩略写法，构筑界面同源）

            var img = row.GetComponent<Image>();
            if (img != null) img.color = selected ? UiStyle.SelectedRowBg : _poolRowBgDefault; // 池行复用须显式还原
            var btn2 = row.GetComponent<UnityEngine.UI.Button>();
            if (btn2 != null)
            {
                btn2.onClick.RemoveAllListeners();
                btn2.onClick.AddListener(() =>
                {
                    if (item.Preset) LoadCardForEdit(card, presetSource: true);
                    else LoadCardForEdit(card);
                });
            }
            Describe(row, (item.Preset
                    ? $"点击载入预设卡「{displayName}」到中间编辑（预设=教学数据源档，保存＝另存新卡、不可删）"
                    : $"点击载入「{displayName}」到中间编辑（保存=覆盖替换旧卡）")
                + $"｜{CardRowText.TypeStatOf(card)}"
                + (detailParts.Count > 0 ? "\n" + string.Join("\n", detailParts) : "")
                + (broken ? "\n⚠该卡有效果引用断链（库效果已删/换代），装载时该效果会被跳过" : ""));
        }

        /// <summary>费用徽标写值（效果库行专用——卡池行的卡费走 CardRowText.BindCostNode 统一口径）：
        /// 无费用数据/全零=隐藏（行池复用须显式还原）。</summary>
        private static void BindCostBadge(RectTransform row, ElementCost cost)
        {
            var badge = UiKit.FindDeep(row, "cost");
            if (badge == null) return;
            if (cost == null || cost.IsZero)
            {
                badge.gameObject.SetActive(false);
                return;
            }
            badge.gameObject.SetActive(true);
            var num = badge.GetComponentInChildren<TMP_Text>(true);
            // 2026-11-09：Unity Mathf.Round 是银行家舍入（4.5→4）本就不对；改逐色进位同款 ceil 兜底
            //（调用方多已传进位后整数，两者一致——防直传真值时显示偏低）
            if (num != null) num.text = Mathf.CeilToInt(cost.Total - 1e-4f).ToString();
        }

        private static string KeywordZh(string keywordId)
        {
            var def = CardLoader.GetKeywordDefinition(keywordId);
            return string.IsNullOrEmpty(def?.nameZh) ? keywordId : def.nameZh;
        }

        // ======================================== 检索与分面 ========================================

        // 语义契约：空白切词、多词 AND（非连续子串）、OrdinalIgnoreCase、无词不过滤。
        private static List<string> TokenizeSearch(string query) =>
            string.IsNullOrWhiteSpace(query)
                ? new List<string>()
                : query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).ToList();

        private static bool MatchCorpus(string corpus, List<string> tokens) =>
            tokens.All(t => corpus.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool NameHitsAny(CardData card, List<string> tokens) =>
            tokens.Any(t => (card.CardName ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>卡级语料：卡名∪ID∪卡型中文∪关键词∪Tags∪效果全文∪原子中文短名。缓存按卡 ID（内容寻址）。</summary>
        private static string CorpusOf(CardData card)
        {
            if (card == null) return "";
            if (CorpusCache.TryGetValue(card.ID ?? "", out var cached)) return cached;
            var parts = new List<string> { card.CardName ?? "", card.ID ?? "", CardSorter.TypeName(card) };
            foreach (var k in card.Keywords ?? new List<string>())
            {
                parts.Add(k);
                var def = CardLoader.GetKeywordDefinition(k);
                if (!string.IsNullOrEmpty(def?.nameZh)) parts.Add(def.nameZh);
            }
            parts.AddRange(card.Tags ?? new List<string>());
            foreach (var fx in card.Effects ?? new List<CardEffectData>())
            {
                if (fx == null) continue;
                if (!string.IsNullOrEmpty(fx.DisplayName)) parts.Add(fx.DisplayName);
                parts.Add(AtomText.RenderEffectSummary(
                    new EffectGraphData(fx.DisplayName) { header = fx, steps = fx.Steps }, card));
            }
            foreach (var n in CardAtomShortNames(card)) parts.Add(n);
            var corpus = string.Join("\n", parts.Where(s => !string.IsNullOrEmpty(s)));
            CorpusCache[card.ID ?? ""] = corpus;
            return corpus;
        }

        /// <summary>卡内效果原子的表行中文短名集合（config.DisplayName；含分支 then 奖励原子）。</summary>
        private static HashSet<string> CardAtomShortNames(CardData card)
        {
            var names = new HashSet<string>();
            if (card?.Effects == null) return names;
            foreach (var fx in card.Effects)
            {
                if (fx == null) continue;
                foreach (var atom in ProjectLinear(fx.Steps))
                {
                    if (atom == null || string.IsNullOrEmpty(atom.refId)) continue;
                    var cfg = AtomicEffectTable.GetByHashId(atom.refId);
                    if (!string.IsNullOrEmpty(cfg?.DisplayName)) names.Add(cfg.DisplayName);
                }
            }
            return names;
        }

        private static readonly UIColor[] FilterColorOrder =
            { UIColor.Gray, UIColor.Red, UIColor.Blue, UIColor.Green }; // 白/黑已随 2026-10-28 P2 席位收缩移除

        /// <summary>颜色多选子集语义：费用所用色集 ⊆ 选中集；0 费/无费用数据仅在未选任何色时显示。</summary>
        private static bool CostColorsWithin(CardData card, HashSet<UIColor> selected) =>
            CostColorsWithin(card?.Cost, selected);

        private static bool CostColorsWithin(ElementCost cost, HashSet<UIColor> selected)
        {
            if (cost == null || cost.IsZero) return false;
            foreach (var color in FilterColorOrder)
                if (cost[ManaOf(color)] > 0f && !selected.Contains(color)) return false;
            return true;
        }

        private static ManaType ManaOf(UIColor color)
        {
            switch (color)
            {
                case UIColor.Red: return ManaType.Red;
                case UIColor.Blue: return ManaType.Blue;
                case UIColor.Green: return ManaType.Green;
                default: return ManaType.Gray; // All/灰落灰（白/黑已随 2026-10-29 P4 色序清尾删除）
            }
        }

        // ---- 效果类别 chips：已随 2026-10-16 槽位化定案退役（右栏只留颜色多选+模糊串搜索） ----

        /// <summary>空态可解释（条目装配）：库空 vs 无匹配分开说；无匹配时列出当前生效筛选 +「清除全部」。</summary>
        private void AddPoolEmptyItems(bool poolEmpty, List<string> tokens)
        {
            if (poolEmpty)
            {
                const string t = "卡池为空（0 张）——检查 StreamingAssets/Card/Cards.json 与 Console 的 [CardCatalog]/[CardLoader] 警告";
                _poolItems.Add(new PoolRowData { Kind = 2, Text = t, H = HelperRowHeight(t, "tpl-hint", _poolList) });
                return;
            }
            var constraints = new List<string>();
            if (_colorFilterSet.Count > 0)
                constraints.Add("色：" + string.Join("/", _colorFilterSet.Select(c => c.ToString())));
            if (tokens.Count > 0)
                constraints.Add("词：" + string.Join(" ", tokens));
            var text = constraints.Count == 0
                ? "（无卡牌可显示）"
                : "（无匹配卡牌）当前筛选：" + string.Join(" ＋ ", constraints);
            _poolItems.Add(new PoolRowData { Kind = 2, Text = text, H = HelperRowHeight(text, "tpl-hint", _poolList) });
            if (constraints.Count > 0)
                _poolItems.Add(new PoolRowData { Kind = 3, Text = "清除全部", H = PoolBtnH });
        }

    }
}
