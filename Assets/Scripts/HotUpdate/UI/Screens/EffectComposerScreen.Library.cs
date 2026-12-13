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
    /// EffectComposerScreen·右栏列表入口与装载：原子库/效果表切换、效果表刷新与预设段、库效果/预设载入、颜色筛选。
    /// 表体刷新住 EffectComposerScreen.LibraryTable.cs，光环库住 .AuraLibrary.cs，快捷添加住 .QuickAdd.cs；类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 右：双模式展示区 ========================================

        /// <summary>表切换（合并按钮）：原子库↔效果表来回切；切回原子库时重读表（承接原 btn-reload-atoms 语义）
        /// 并失效身份缓存——不然指纹/下标仍按旧表计算。</summary>
        private void SwitchTable()
        {
            if (_rightMode == RightMode.Atoms)
            {
                SetRightMode(RightMode.Effects);
                return;
            }
            AtomicEffectTable.Reload();
            CardIdentityService.InvalidateTableCache();
            SetRightMode(RightMode.Atoms); // 内含 RefreshLibrary（颜色筛选跨模式保留）
            ShowToast($"原子表已重读：{_libraryList?.Content?.childCount ?? 0} 行入列");
        }
        private void SetRightMode(RightMode mode)
        {
            _rightMode = mode;
            // 面板包装层已删（2026-10-03 手改）：显隐直接驱动滚动区本体（UiKit.Scroll 包装类走 .Rect）
            _libraryList.Rect.gameObject.SetActive(mode == RightMode.Atoms);
            _effectsList.Rect.gameObject.SetActive(mode == RightMode.Effects);

            // 筛选栏两模式共用：颜色筛选/搜索跨模式保留（原分类下拉随 dropdown-filter-type 退役）

            // 合并切换按钮标签：常显"将切到哪边"
            if (_tableToggleLabel != null)
                _tableToggleLabel.text = mode == RightMode.Atoms ? "切换效果表" : "切换原子表";

            if (mode == RightMode.Effects) RefreshEffectsList();
            else RefreshLibrary();
        }
        /// <summary>效果库读盘快照（2026-12-13 代码优化批）：此前每次刷新都 EffectsLibrary.Reload() +
        /// EffectLibrarySerializer.LoadAll()×2（主表/教学表各一次，JsonUtility 全量解析）——搜索框每敲一字、
        /// 点颜色 chip 都读盘。现强制重读只留「进效果表 / 保存 / 删旧版」三个入口与写库时机，筛选刷新走快照；
        /// 两表任一 mtime 变了（外部直改 Effects.json）仍重读——外部直改的可见性不丢。</summary>
        private List<EffectGraphData> _mainEffectsSnapshot;
        private List<EffectGraphData> _presetEffectsSnapshot;
        private DateTime _mainEffectsStampUtc;
        private DateTime _presetEffectsStampUtc;

        /// <summary>效果表刷新。rereadDisk=false（搜索框逐键/颜色 chip）= 不强制读盘，走
        /// <see cref="LoadEffectTables"/> 快照；默认 true = 强制重读（进效果表/保存/删旧版后）。</summary>
        private void RefreshEffectsList(bool rereadDisk = true)
        {
            if (_effectRows == null) return;
            LoadEffectTables(rereadDisk);
            var effects = _mainEffectsSnapshot;
            _effectItems.Clear();
            // 卡 hash 反查语料（2026-10-26）：效果表语料此前只有效果自身 id——输卡 ID（如
            // C_1DBF77BC）或卡名查不到"这张卡用了哪些效果行"。此处把「引用本效果的卡（ID·名）」
            // 并入语料补齐反向（卡池侧 CorpusOf 已含卡 ID，hash 搜卡那边本就通）。CardCatalog.LoadAll 带缓存
            // （自带 mtime 自检），每刷重建小映射开销可忽略；教学卡同入（教学表 effectIds 同样解析到库行）。
            var effectUsers = new Dictionary<string, List<string>>();
            foreach (var c in CardCatalog.LoadAll())
            {
                if (c?.Effects == null || c.Effects.Count == 0) continue;
                string label = string.IsNullOrEmpty(c.CardName) ? c.ID : c.ID + "·" + c.CardName;
                foreach (var fx in c.Effects)
                {
                    if (fx == null || string.IsNullOrEmpty(fx.Id)) continue;
                    if (!effectUsers.TryGetValue(fx.Id, out var list)) effectUsers[fx.Id] = list = new List<string>();
                    if (!list.Contains(label)) list.Add(label);
                }
            }
            if (effects.Count == 0)
            {
                // 2026-10-28：主库空不再短路——预设卡组效果段照列（主表被清理/新装档常态为空）
                AddTableHint(_effectItems, _effectsList, "效果库为空——左侧编辑后「保存」即入库；下方列出预设卡组使用的组合效果");
                AppendPresetEffectRows(effects, effectUsers);
                _effectRows.SetItems(_effectItems.Count, i => _effectItems[i].H);
                return;
            }
            string q = _filterName.text;
            // 费用升序（2026-11-06，与原子表 2026-10-13 定案同口径）：按效果锚价合计排——
            // 不计价/零费列最前；同价稳定排序保表序
            foreach (var fx in effects.OrderBy(f => f?.header?.AnchorCost?.Total ?? 0f))
            {
                var captured = fx;
                var parts = EffectAtomCfgs(captured); // 组成部分表行（分类/色点/简称检索共用）

                // 颜色筛选：任一组成部分费用含选中色即入选（不计价效果仅「全部」下出现）
                if (_colorFilter != UIColor.All && !parts.Any(c => AtomMatchesColor(c, _colorFilter))) continue;

                // 近似检索（2026-10-13 语料扩展+多词 AND）：名∪id∪组成简称∪完整摘要文本∪引用卡
                if (SearchQuery.IsActive(q))
                {
                    string abbr = string.Concat(parts.Select(c => c?.DisplayName ?? ""));
                    string corpus = string.Join("\n", captured.name, captured.id, abbr,
                        AtomText.RenderEffectSummary(captured),
                        effectUsers.TryGetValue(captured.id, out var refs) ? string.Join("\n", refs) : "");
                    if (!SearchQuery.Match(corpus, q)) continue;
                }

                _effectItems.Add(new TableRowData
                {
                    Tag = EffectTableTag(captured, parts), // 表归属∪组合方式（2026-11-05：组成简称退役）
                    Meta = AtomText.RenderEffectSummary(captured), // 完整效果描述（2026-10-03 定案：不再简写）
                    Dot = DotColor(ColorFilter.OfTagsCsv(parts.FirstOrDefault()?.Tags)),
                    Costs = captured.header?.AnchorCost ?? new ElementCost(), // 0费显灰0（紧凑发射省略零费列→null 归一，CostSquares 统一口径）
                    OnClick = () => LoadEffectFromLibrary(captured),
                    H = TableRowH,
                });
            }
            AppendPresetEffectRows(effects, effectUsers);
            _effectRows.SetItems(_effectItems.Count, i => _effectItems[i].H);
        }

        /// <summary>取效果库快照：<paramref name="force"/> 或任一表 mtime 变 = 重读。戳在读之前取——装载中途
        /// 被改则下次比对不等再读；读失败抛出时不记账，下次照旧重试。引擎侧引用库 EffectsLibrary 只在
        /// 重读时同步 Reload，其余时候靠它自带的 mtime 自检（EffectsLibrary.EnsureLoaded，2 秒节流）。</summary>
        private void LoadEffectTables(bool force)
        {
            string mainPath = CardDataPaths.FileIn("Effects.json");
            string presetPath = CardDataPaths.TutorialFileIn("TutorialEffects.json");
            if (!force && _mainEffectsSnapshot != null && _presetEffectsSnapshot != null
                && StampOf(mainPath) == _mainEffectsStampUtc && StampOf(presetPath) == _presetEffectsStampUtc)
                return;
            DateTime mainStamp = StampOf(mainPath), presetStamp = StampOf(presetPath);
            EffectsLibrary.Reload(); // 外部可能直改 Effects.json——进效果表/写库后即重读
            _mainEffectsSnapshot = EffectLibrarySerializer.LoadAll();
            _presetEffectsSnapshot = EffectLibrarySerializer.LoadAll(true);
            _mainEffectsStampUtc = mainStamp;
            _presetEffectsStampUtc = presetStamp;
        }

        /// <summary>文件 mtime（缺文件=DateTime.MinValue：与「建快照后文件才出现」可区分）。</summary>
        private static DateTime StampOf(string path)
            => !string.IsNullOrEmpty(path) && System.IO.File.Exists(path)
                ? System.IO.File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

        /// <summary>预设卡组用到的组合效果段（2026-10-28 定案）：教学效果表只读展示——
        /// DeckCatalog 预组 → 卡 → 效果 id 引用集；主表已含同 id（玩家另存过同内容副本）不重复列。
        /// 行点击载入左栏（LoadPresetEffect）——修改保存=另存新条目，源档不可覆盖不可删。
        /// 数据源=效果库快照 <see cref="_presetEffectsSnapshot"/>（2026-12-13：不再每次刷新读教学表）。</summary>
        private void AppendPresetEffectRows(List<EffectGraphData> mainEffects, Dictionary<string, List<string>> effectUsers)
        {
            // 预组卡组 → 引用效果 id → 卡组名（Tag 展示「预设·卡组名」）
            var presetRefs = new Dictionary<string, List<string>>();
            foreach (var deck in DeckCatalog.LoadPresets())
            {
                if (deck?.cardIds == null) continue;
                foreach (var cardId in deck.cardIds)
                {
                    var card = CardCatalog.GetById(cardId);
                    if (card?.Effects == null) continue;
                    foreach (var fx in card.Effects)
                    {
                        if (fx == null || string.IsNullOrEmpty(fx.Id)) continue;
                        if (!presetRefs.TryGetValue(fx.Id, out var decks)) presetRefs[fx.Id] = decks = new List<string>();
                        if (!decks.Contains(deck.name)) decks.Add(deck.name);
                    }
                }
            }
            if (presetRefs.Count == 0) return;

            var mainIds = new HashSet<string>();
            foreach (var f in mainEffects)
                if (f != null && !string.IsNullOrEmpty(f.id)) mainIds.Add(f.id);

            string q = _filterName.text;
            int shown = 0;
            // 费用升序（2026-11-06）：预设段同口径——锚价合计升序，同价稳定
            foreach (var fx in _presetEffectsSnapshot
                         .OrderBy(f => f?.header?.AnchorCost?.Total ?? 0f))
            {
                var captured = fx;
                if (captured == null || string.IsNullOrEmpty(captured.id)) continue;
                if (!presetRefs.ContainsKey(captured.id)) continue; // 只列预组真正用到的
                if (mainIds.Contains(captured.id)) continue;        // 玩家已另存同内容副本——主表行为准
                var parts = EffectAtomCfgs(captured);

                // 颜色筛选/近似检索与主表行同口径：名∪id∪组成简称∪摘要∪卡组名∪引用卡
                if (_colorFilter != UIColor.All && !parts.Any(c => AtomMatchesColor(c, _colorFilter))) continue;
                if (SearchQuery.IsActive(q))
                {
                    string abbr = string.Concat(parts.Select(c => c?.DisplayName ?? ""));
                    string corpus = string.Join("\n", captured.name, captured.id, abbr,
                        AtomText.RenderEffectSummary(captured),
                        string.Join("\n", presetRefs[captured.id]),
                        effectUsers.TryGetValue(captured.id, out var refs) ? string.Join("\n", refs) : "");
                    if (!SearchQuery.Match(corpus, q)) continue;
                }

                if (shown == 0)
                    AddTableHint(_effectItems, _effectsList,
                        "以下为预设卡组使用的组合效果（只读）——点击载入查看；修改后保存会另存为新效果，原效果不可改删");
                shown++;
                _effectItems.Add(new TableRowData
                {
                    Tag = EffectTableTag(captured, parts), // 表归属∪组合方式（2026-11-05：预设卡组名退役——出处仍在搜索语料）
                    Meta = AtomText.RenderEffectSummary(captured) + "（预设效果——保存另存为新效果，不可删除）",
                    Dot = DotColor(ColorFilter.OfTagsCsv(parts.FirstOrDefault()?.Tags)),
                    Costs = captured.header?.AnchorCost ?? new ElementCost(), // 0费显灰0（同主表口径）
                    OnClick = () => LoadPresetEffect(captured),
                    H = TableRowH,
                });
            }
        }
        /// <summary>点击预设效果行 → 载入左栏编辑（2026-10-28 定案）：保存恒另存新条目（同内容拦存）、
        /// 源教学表不可覆盖不可删——删除钮随 _loadedFromLibraryId=null 隐藏（UpdateDeleteState）。</summary>
        private void LoadPresetEffect(EffectGraphData fx)
        {
            if (_editingCard != null)
            {
                ShowToast("卡编辑模式不可载入预设效果（先保存或返回）");
                return;
            }
            _graph = fx;
            _graph.header ??= new CardEffectData();
            _graph.steps ??= new List<EffectStepData>();
            _loadedFromLibraryId = null;
            _presetSourceId = _graph.id;
            var note = NormalizeLoadedGraph(_graph);
            SynthesizeCostGateView(); // 代价门视图合成（2026-11-08 效果级化）：预设代价行同样进编辑视图

            _mode = InferMode(_graph);
            EnsureDefaultSelection();
            SyncTimingDropdown();
            _activationDropdown?.SetIndex(ActivationIndex(_graph.header.ActivationType));
            SyncActivationVisibility();
            RefreshAll();
            UpdateDeleteState(); // 预设载入=删除钮隐藏
            // 快照在归一化/代价门合成/效果头对齐（RefreshAll 链内 SyncActivationVisibility 等可能钉时机）全部落定后拍
            _presetSnapshotHash = PresetContentHash(_graph);
            ShowToast(note != null
                ? $"已载入预设效果：{_graph.name}（修改保存=另存新效果）——{note}"
                : $"已载入预设效果：{_graph.name}（修改保存=另存新效果，原预设不可改删）");
        }
        /// <summary>点击效果表条目 → 载入左侧编辑（保存覆盖原名，自动改名清旧档）。
        /// 载入即归一化（2026-10-05 两槽定案）：遗留 kind=1 门步骤折入槽级 branch 载荷——UI 恒载荷形态。</summary>
        private void LoadEffectFromLibrary(EffectGraphData fx)
        {
            if (_editingCard != null)
            {
                ShowToast("卡编辑模式不可载入库效果（先保存或返回）");
                return;
            }
            _graph = fx;
            _graph.header ??= new CardEffectData();
            _graph.steps ??= new List<EffectStepData>();
            _loadedFromLibraryId = _graph.id;
            _presetSourceId = null;
                _presetSnapshotHash = null; // 常规库条目接管——预设只读态退出
            var note = NormalizeLoadedGraph(_graph);
            SynthesizeCostGateView(); // 代价门视图合成（2026-11-08 效果级化）：库条目代价行进编辑视图

            _mode = InferMode(_graph);
            EnsureDefaultSelection();
            SyncTimingDropdown();
            _activationDropdown?.SetIndex(ActivationIndex(_graph.header.ActivationType));
            SyncActivationVisibility();
            RefreshAll();
            ShowToast(note != null
                ? $"已载入：{_graph.name}（编辑后保存覆盖）——{note}"
                : $"已载入：{_graph.name}（编辑后保存覆盖）");
        }
        // ---- 筛选栏（2026-10-13 分类下拉退役：pool-filter 颜色行接管） ----

        /// <summary>颜色行绑定：pool-filter 预制体烘焙 chip-{Color}，Build 一次接线；单选——
        /// 点色即筛费用含该色的原子、点「全部」复位（再点已选色不动作）；激活态=Outline 开关，
        /// 默认「全部」亮。缺 chip 容错跳过（本 prefab 无灰 chip——灰费行仅在「全部」下出现）。</summary>
        private void BindPoolFilter()
        {
            if (_poolFilter == null)
            {
                Debug.LogError("[EffectComposer] 缺 pool-filter（颜色筛选行）——检查 EffectUI.prefab");
                return;
            }
            foreach (UIColor color in Enum.GetValues(typeof(UIColor)))
            {
                var captured = color;
                var chipRt = UiKit.FindDeep(_poolFilter, $"chip-{captured}");
                var chip = chipRt != null ? chipRt.GetComponentInChildren<Button>(true) : null;
                if (chip == null) continue;
                chip.onClick.AddListener(() =>
                {
                    if (_colorFilter == captured) return;
                    _colorFilter = captured;
                    UpdateFilterChips();
                    RefreshLibrary();
                    if (_rightMode == RightMode.Effects) RefreshEffectsList(false); // 筛选刷新：走快照不强制读盘（2026-12-13）
                });
                _filterChips[captured] = chip;
            }
            UpdateFilterChips();
        }
        /// <summary>激活态切换（单选）：选中 chip 加描边；Outline 缺失时补挂（同 CardComposerScreen 口径）。</summary>
        private void UpdateFilterChips()
        {
            foreach (var kv in _filterChips)
            {
                bool active = kv.Key == _colorFilter;
                var ol = kv.Value.GetComponent<Outline>();
                if (active && ol == null)
                {
                    ol = kv.Value.gameObject.AddComponent<Outline>();
                    ol.effectColor = UiStyle.TextPrimary;
                    ol.effectDistance = new Vector2(1.5f, -1.5f);
                }
                if (ol != null) ol.enabled = active;
            }
        }
        /// <summary>选色判定：「全部」恒过；选色要求费用含该色份额（>0）——不计价行仅在全模式下出现。</summary>
        private static bool AtomMatchesColor(AtomicEffectConfig cfg, UIColor color)
        {
            if (color == UIColor.All) return true;
            var cost = cfg?.ManaList;
            return cost != null && cost[ManaOf(color)] > 0f;
        }
        private static ManaType ManaOf(UIColor color)
        {
            switch (color)
            {
                case UIColor.Red: return ManaType.Red;
                case UIColor.Blue: return ManaType.Blue;
                case UIColor.Green: return ManaType.Green;
                default: return ManaType.Gray; // 白/黑 chip（UI 遗留）落灰
            }
        }
        /// <summary>效果的组成部分表行（分类/色点/简称检索共用）：各步骤原子 + 槽级分支 then 奖励
        /// + 遗留 kind=1 门奖励（两槽定案：引擎主干行已删，条件不再占表行）。</summary>
        private static List<AtomicEffectConfig> EffectAtomCfgs(EffectGraphData fx)
        {
            var list = new List<AtomicEffectConfig>();
            if (fx?.header == null) return list;
            if (fx.steps != null)
            {
                foreach (var s in fx.steps)
                {
                    if (s == null) continue;
                    if (s.kind == 0)
                    {
                        AddRefRow(list, s.atomic);
                        if (s.atomic?.branch?.then != null)
                            foreach (var a in s.atomic.branch.then) AddRefRow(list, a);
                    }
                    else if (s.kind == 1 && s.thenSteps != null)
                        foreach (var a in s.thenSteps) AddRefRow(list, a);
                }
            }
            return list;
        }
        private static void AddRefRow(List<AtomicEffectConfig> list, AtomicEffectEntry a)
        {
            var cfg = AtomicEffectTable.GetByHashId(a?.refId);
            if (cfg != null) list.Add(cfg);
        }
    }
}
