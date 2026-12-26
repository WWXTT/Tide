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
        // ======================================== 右栏视图切换 ========================================

        private void ShowRightView(bool cards)
        {
            _rightShowCards = cards;
            if (_libraryList?.Rect != null) _libraryList.Rect.gameObject.SetActive(!cards);
            if (_poolList?.Rect != null) _poolList.Rect.gameObject.SetActive(cards);
            if (_filterRow != null) _filterRow.gameObject.SetActive(true); // 颜色+搜索两列表通用（2026-10-16 类别 chips 退役）
            if (_btnSwitchTable != null)
            {
                var t = _btnSwitchTable.GetComponentInChildren<TMP_Text>(true);
                if (t != null) t.text = cards ? "切换效果库" : "切换卡池"; // 按钮文案=去向
            }
        }

        // ======================================== 左栏：立绘画廊（回收式） ========================================

        // 2026-10-13 立绘随卡类型定案：生物=模型库模型名（卡面立绘+战场 3D 同名双源；2026-12-09 起模型库
        // = Assets/Art/SyntyMonsters，旧方块库 YGOMonstersRig 已移除）；
        // 奇迹/建筑：2026-10-15 曾=无合适立绘（画廊无选项）→ 2026-11-06 改为各一张默认图 Title；
        // 2026-12-09 建筑增建筑库（Assets/Art/SyntyMonsters/Building，塔/基站——Title 之外逐个列出，
        // 卡面立绘+战场建筑同名双源，MonsterRigAssets.BuildingNames）；奇迹仍只有 Title。
        // 2026-10-21 虚拟化：贴片结构建一次（MakeArtTile 工厂——2026-12-09 换肤起=克隆烘焙模板
        // art-gallery/Content/tpl-tile），数据/高亮反复绑（BindArtTile）——
        // 换类型才重铺，载入/新建卡只重绑可见格（滚动位置不再被重置）。
        // 2026-12-10 风格筛选：左栏 field-art-style 下拉（选项=模型库世界观文件夹，按当前文件夹分类走）
        // 与搜索词 AND 过滤入列（ArtNameMatches）；换风格/换搜索词=重铺，换卡型=选项换源+选择复位。
        private CardKind? _galleryForKind;

        private void BuildArtGallery(bool force = false)
        {
            if (_galleryList == null) return;
            SyncArtStyleOptions(); // 选项随卡型换源（先于下方同型短路：换型时风格先复位，首铺即按新选项过滤）
            if (!force && _galleryForKind == _kind) { _galleryList.RebindVisible(); return; } // 同类型：仅对账高亮
            _galleryForKind = _kind;
            _artNames = new List<string>();
            if (_kind == CardKind.Creature)
            {
                foreach (var n in CreatureArtNames())
                    if (ArtNameMatches(n, _galleryQuery, _artStyle)) _artNames.Add(n);
            }
            else
            {
                // 2026-11-06 默认图定案：奇迹/建筑各一张默认图 Title（Assets/Art/Icons/Title.png——
                // ACard.prefab 同图已烘为两类型块的立绘占位，未选时卡面回落同一张图）
                if (ArtNameMatches("Title", _galleryQuery, _artStyle)) _artNames.Add("Title");
                // 2026-12-09 建筑建筑库：建筑类型在 Title 之后列出建筑（立绘=库内同名 png，战场=同名建筑）
                if (_kind == CardKind.Enchantment)
                    foreach (var n in Tide.HotUpdate.MonsterRigAssets.BuildingNames())
                        if (ArtNameMatches(n, _galleryQuery, _artStyle)) _artNames.Add(n);
            }
            // 2026-11-06 去占位定案：占位项（清空立绘）退役——画廊只列真实可选图；
            // 未选立绘（null）=无高亮格，卡面回落烘焙占位图
            if (_galleryCount != null)
                _galleryCount.text = _artNames.Count + " 张"; // 计数=筛选后入列数
            _galleryList.SetGrid(_artNames.Count); // 格几何（184×184·间8·2 列）由 Attach 从 GLG 吸收（2026-10-27 左栏 400 两列化）
        }

        // ---- 风格筛选（2026-12-10：field-art-style 下拉=模型库世界观文件夹分类） ----

        /// <summary>风格下拉绑定：pool-panel/field-art-style（行根自带「风格：」标签）下烘焙 TMP 下拉
        /// （子节点 dropdown）。选项随卡型换源（SyncArtStyleOptions，首铺时定）；换选 → 重铺画廊。
        /// 缺节点/缺组件 LogError 空转：行根隐藏、画廊照常全量。</summary>
        private void BindArtStyleFilter()
        {
            _artStyleRow = FindOptional("field-art-style");
            _artStyleForKind = null; // Build=每次进屏重建：换型守卫复位，首铺必重算选项
            _artStyle = "";
            _artStyleDrop = BindDropdown("field-art-style", new[] { ArtStyleAll }, 0, OnArtStyleChanged);
        }

        /// <summary>风格下拉选项换源（换卡型时）：首项「全部」+ 当前画廊名单里出现过的世界观
        /// （<see cref="ArtStyleWorldsOf"/>），选择复位「全部」（不同卡型的世界观集不同，如 Kaiju 只有生物）。
        /// 无风格可选=整行隐藏且不限风格——奇迹立绘未备（现只有 Title 默认图，2026-12-10 现不管）、
        /// 真机名单不带世界观、下拉缺失三种情况同一表现。</summary>
        private void SyncArtStyleOptions()
        {
            if (_artStyleDrop == null)
            {
                if (_artStyleRow != null) _artStyleRow.gameObject.SetActive(false);
                _artStyle = "";
                return;
            }
            if (_artStyleForKind == _kind) return; // 同型：选项与当前选择都不动
            _artStyleForKind = _kind;
            _artStyle = "";
            var options = new List<string> { ArtStyleAll };
            // 奇迹立绘未备（现只有 Title，无风格可言）=不加选项；生物=false 取生物名单、建筑=true 取建筑名单
            if (_kind != CardKind.Spell) options.AddRange(ArtStyleWorldsOf(_kind == CardKind.Enchantment));
            _artStyleDrop.SetOptions(options, 0); // notify=false：换型复位不回调（画廊由调用方铺）
            if (_artStyleRow != null) _artStyleRow.gameObject.SetActive(options.Count > 1);
        }

        /// <summary>风格换选：「全部」=不限；其余=只留该世界观文件夹下的立绘（与搜索词 AND），重铺画廊。</summary>
        private void OnArtStyleChanged(int index, string value)
        {
            _artStyle = value == ArtStyleAll ? "" : value ?? "";
            BuildArtGallery(true);
        }

        /// <summary>风格下拉的世界观选项（去重、Ordinal 排序）：building=false 取生物名单（Humanoid+
        /// Monster 两类的世界观并集——同世界观的人类与怪物归同一风格）/ true 取建筑建筑名单（Building）。
        /// 按名回查 <see cref="Tide.HotUpdate.MonsterRigAssets.WorldOf"/>：选项跟着库内现有文件夹走；
        /// 查不到世界观的名字不计入（真机平铺名单=空表）。internal（2026-12-10）：编辑器探针按目录对账。</summary>
        internal static List<string> ArtStyleWorldsOf(bool building)
        {
            var names = building ? Tide.HotUpdate.MonsterRigAssets.BuildingNames() : Tide.HotUpdate.MonsterRigAssets.Names();
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var n in names)
            {
                var world = Tide.HotUpdate.MonsterRigAssets.WorldOf(n);
                if (!string.IsNullOrEmpty(world)) set.Add(world);
            }
            return new List<string>(set);
        }

        /// <summary>立绘入列条件（2026-12-10 增风格）：搜索词子串匹配（空=不限）AND 风格匹配——限定了
        /// 风格时只留 <see cref="Tide.HotUpdate.MonsterRigAssets.WorldOf"/> 命中该世界观的名字；查不到
        /// 世界观的名字（Title 默认图、真机平铺名单）限定风格时不显示。
        /// internal（2026-12-10）：编辑器探针断言过滤口径。</summary>
        internal static bool ArtNameMatches(string artName, string query, string world)
        {
            if (string.IsNullOrEmpty(artName)) return false;
            if (!string.IsNullOrEmpty(query)
                && artName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return string.IsNullOrEmpty(world)
                   || Tide.HotUpdate.MonsterRigAssets.WorldOf(artName) == world;
        }

        /// <summary>生物立绘可选名（=模型名，与战场 MonsterModelResolver 同源：MonsterRigAssets.Names()
        /// ——真机 #names 名单/编辑器直扫源目录，全平台同一条路径）。打包侧只收「prefab+预览图齐全」的
        /// 目录——名单即全部可选。旧编辑器直扫 YGOMonstersRig 目录版已随 2026-10-17 StreamingAssets 化退役
        ///（#if 空体正是 CS0161 根因：非编辑器编译下方法体无 yield 无 return）。</summary>
        private static IEnumerable<string> CreatureArtNames()
        {
            return Tide.HotUpdate.MonsterRigAssets.Names();
        }

        /// <summary>贴片结构（工厂，只建一次；2026-12-09 换肤起不再运行时拼节点）：克隆烘焙模板
        /// art-gallery/Content/tpl-tile（Attach 接管时 inactive 直属子自动停靠 tpl-park）——
        /// 184×184 满格=圆角底板+缩略 thumb（绑图前透明）+底部半透明名称条+按钮+金框选中描边，
        /// 版式/字号/颜色全在模板，代码只绑数据。内部无布局组（GLG 控格）。
        /// 缺模板=报错返回 null（引擎侧回落空行）——UI 只绑定不生成，不补建。</summary>
        private RectTransform MakeArtTile()
        {
            // 停靠点在滚动根（art-gallery）下：Content→Viewport→滚动根（原 ScrollRect 接管后禁用但仍在，组件引用可用）
            var galleryRt = _galleryContent != null && _galleryContent.parent != null
                ? _galleryContent.parent.parent as RectTransform
                : null;
            var park = UiKit.RecycledList.TemplatePark(new UiKit.Scroll
            {
                Rect = galleryRt != null ? galleryRt.GetComponent<ScrollRect>() : null,
                Content = _galleryContent,
            });
            var tile = UiKit.CloneTemplateFrom(park, "tpl-tile", _galleryContent);
            if (tile == null)
                Debug.LogError("[CardComposer] 缺 art-gallery/Content/tpl-tile 模板（CardUI.prefab）——立绘画廊无法铺格");
            return tile;
        }

        /// <summary>贴片绑定：立绘图/名称/选中描边/点击监听（原 HighlightArtTile 高亮并入此处）。
        /// 2026-11-06 去占位：数据源无 null 项——占位分支退役，全部条目都是真实可选图。</summary>
        private void BindArtTile(RectTransform tile, int index)
        {
            var spriteName = _artNames[index];

            var thumb = tile.Find("thumb") as RectTransform;
            var img = thumb != null ? thumb.GetComponent<Image>() : null;
            if (img != null)
            {
                var sp = CardArtLibrary.Load(spriteName); // 按名称两级回落（内部带缓存）
                img.sprite = sp; // 池行复用须显式清旧图
                img.preserveAspect = true;
                img.color = sp != null ? Color.white : new Color(0f, 0f, 0f, 0.25f);
            }
            var label = thumb != null ? thumb.Find("label")?.GetComponent<TMP_Text>() : null;
            if (label != null) label.text = spriteName;

            var ol = tile.GetComponent<Outline>();
            if (ol != null) ol.enabled = (_card.Illustration ?? "") == spriteName; // 高亮=与当前立绘对账

            var btn = tile.GetComponent<UnityEngine.UI.Button>();
            if (btn == null) return;
            var captured = spriteName;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() =>
            {
                Debug.Log("[UI点击] 立绘 " + captured);
                _card.Illustration = captured;
                Recalculate(); // 卡面立绘随 RefreshCardFace 对账
                _galleryList.RebindVisible(); // 画廊高亮同帧对账（原 HighlightArtTile 全量重描）
                ShowToast("立绘已选：" + captured);
            });
            Describe(tile, $"选用立绘 {captured}——卡面立绘与战场 3D 模型同名双源");
        }

        // ======================================== 自动算费（终值直写） ========================================

        /// <summary>卡费文字公式（2026-10-16 二次改版：type 区方格退役，参考效果组合界面费用公式）：
        /// 构成项逐段「S/K/A/E 标签＝值」＋L3 挂载折扣×f ＝ D 合计（建议分布）＋黑白获得。
        /// 完整逐行明细见 type 区悬浮 desc-strip。</summary>
        private static string CardCostFormulaText(CardCostCalculator.Result r)
        {
            if (r == null) return "费用构成";
            var parts = new List<string>();
            float factor = 1f;
            foreach (var l in r.Breakdown)
            {
                if (string.IsNullOrEmpty(l.Label) || l.Label[0] != '[') continue;
                int close = l.Label.IndexOf(']');
                if (close <= 1) continue;
                var stage = l.Label.Substring(1, close - 1);
                if (stage == "f")
                {
                    if (l.Value > 0f) factor = l.Value;
                    continue;
                }
                if (stage != "S" && stage != "K" && stage != "A" && stage != "E") continue;
                if (Mathf.Approximately(l.Value, 0f)) continue; // 主动效果「构筑期不计锚价」等 0 值行不列
                parts.Add(FormulaPartLabel(stage, l.Label) + "＝" + l.Value.ToString("0.##"));
            }
            var text = "费用：" + (parts.Count > 0 ? string.Join("＋", parts) : "0")
                + (factor < 1f ? "×f" + factor.ToString("0.###") : "");
            if (r.PayloadPrice > 0)
            {
                // P4 §1.2 + 2026-10-31 色锁定案：三段式显净费（构成合计=抵扣前推导费；实抵 N=min(全价,可产出色容量)，
                // 只作用于代价原子可产出色——明细行「[P] 代价抵扣 −N（限X·至多清零该色）」在费用区悬浮构成里）。
                text += "＝D" + ((int)r.PrePayloadCost.Total).ToString("0") + "（" + CostZh(r.PrePayloadCost) + "）"
                        + $" − 代价抵扣 {r.PayloadApplied}（限{r.PayloadScopeZh}）"
                        + " ＝ 净费 D" + r.Total.ToString("0") + "（" + CostZh(r.SuggestedCost) + "）";
            }
            else
                text += "＝D" + r.Total.ToString("0") + "（" + CostZh(r.SuggestedCost) + "）";
            var grants = r.Grants.Where(kv => kv.Value != 0)
                .Select(kv => ManaTypeNames.ZhNameOf((ManaType)kv.Key) + Mathf.Abs(kv.Value).ToString("0.#"))
                .ToList();
            if (grants.Count > 0) text += "｜获得 " + string.Join("", grants);
            return text;
        }

        /// <summary>构成项短标签：S 保留身材/耐久变量（「S(攻2/血3)」）；K/A/E 去尾部括注（「K关键词 Guard」）。</summary>
        private static string FormulaPartLabel(string stage, string label)
        {
            var body = label.Substring(label.IndexOf(']') + 1).Trim(); // 去 "[X] " 前缀
            if (stage == "S")
                return "S" + body.Replace("身材费 ", "").Replace("耐久费 ", "");
            int cut = body.IndexOf('(');
            int cut2 = body.IndexOf('（');
            if (cut2 >= 0 && (cut < 0 || cut2 < cut)) cut = cut2;
            if (cut > 0) body = body.Substring(0, cut).Trim();
            return stage + body;
        }

        /// <summary>费用文本化（效果组合界面 CostZh 同口径）：非零色按序拼「N色」；全零=0。</summary>
        private static string CostZh(ElementCost cost)
        {
            if (cost == null || cost.IsZero) return "0";
            var parts = new List<string>();
            foreach (var color in cost.NonzeroColors())
                parts.Add(cost[color].ToString("0.##") + ManaTypeNames.ZhNameOf(color));
            return string.Join("", parts);
        }

        private void Recalculate()
        {
            // 2026-11-14 免费属性自由分配定案：属性不再有「免费底托底」——属性输入只钳上限，
            // 免费点数在计价侧合并抵扣（白拿的点不用完作废，不下压属性）。
            var result = CardCostCalculator.Calculate(_card);

            // 自动算费直写（2026-10-16 定案：手动声明/采纳/建议标签全退役）——费用恒=内容推导分布。
            //（2026-10-22 恒推导定案后 CostDict=SuggestedCost=DerivedCost，无声明回显分支可绕。）
            var suggested = result.SuggestedCost;
            bool same = _card.Cost != null && suggested != null && _card.Cost.v.SequenceEqual(suggested.v);
            if (!same)
            {
                _card.Cost = suggested != null && !suggested.IsZero ? suggested.Clone() : null;
                _card.ResetCache();
            }

            RefreshCardFace(result);
        }

        // ======================================== 保存（覆盖替换） ========================================

        private void OnSave()
        {
            ApplyTextLists();
            EnsureCardLists();

            // 不可组合原子 → 独立奇迹（2026-12-26 用户定案）：不可与别的效果并列，固定一个槽、2 速。
            // 与 CardLoader/DeckCompositionValidator/对局速度读取同一谓词，保存期先拦。
            string uncombinableReason = EffectEligibility.UncombinableMiracleRejectReason(_card);
            if (uncombinableReason != null)
            {
                ShowToast(uncombinableReason);
                return;
            }

            // 减费三选一保存闸（2026-11-02 定案·单源=EffectComposerScreen.DiscountConflictOf）：
            // ① 同一效果只能三选一（有限分支/自由分支/代价）；② 并列两效果禁代价；
            // ③ 光环类（生物/建筑载体的范围光环/连接光环/仪典行）禁代价；④ 代价行全价 ≤3
            //（2026-11-03 收回——当日放宽 4 作废）。
            string discountConflict = EffectComposerScreen.DiscountConflictOf(_card);
            if (discountConflict != null)
            {
                ShowToast(discountConflict);
                return;
            }

            // 唯一分支限量保存闸（2026-11-29 定案）：一张卡最多挂 1 个「唯一」分支
            //（卡组侧再按卡限量=每卡组只能有一张卡带一个此分支；混合两槽各挂一个的情况在此拦死）。
            int uniqueBranches = ComposerCatalog.CountUniqueGateBranches(_card);
            if (uniqueBranches > 1)
            {
                ShowToast($"「唯一」分支一张卡最多挂 1 个（现 {uniqueBranches} 个）——每卡组只允许一张卡带一个此分支的效果");
                return;
            }

            // 专一卡级保存闸（2026-11-30 定案，镜像上一闸）：一张卡最多挂 1 个「专一」分支。
            // 旧「专一与其他分支不能混挂」拦截已于 2026-12-13 随专一门改口径删除——卡可以这样写并保存，
            // 只是这种卡所在的卡组恒不纯、对局里它的专一无效（卡组界面的专一警告会点名）。
            var devotionScan = ComposerCatalog.ScanDevotion(_card);
            if (devotionScan.DevotionBranches > 1)
            {
                ShowToast($"「专一」分支一张卡最多挂 1 个（现 {devotionScan.DevotionBranches} 个）");
                return;
            }

            // 形状拦截（2026-10-15 深夜三类卡改版）：
            // 奇迹=主动 1~3（总效果数 ≤4）；建筑=主动全拒。
            if (_kind == CardKind.Spell)
            {
                int count = _card.Effects?.Count ?? 0;
                int activeCount = 0;
                foreach (var e in _card.Effects ?? new List<CardEffectData>())
                {
                    int t = e?.TriggerTiming ?? -1;
                    if (t != (int)TriggerTiming.Activate_Active && t != (int)TriggerTiming.Activate_Instant)
                    {
                        ShowToast($"奇迹效果「{e.DisplayName ?? e.Id}」须为主动效果（奇迹只挂主动，自动/触发/响应式不收）");
                        return;
                    }
                    activeCount++;
                }
                if (count < 1 || count > 4 || activeCount < 1 || activeCount > 3)
                {
                    ShowToast($"奇迹须挂 1~3 个主动效果（现 {activeCount}——施放时择一发动）");
                    return;
                }
            }
            else if (_kind == CardKind.Enchantment)
            {
                foreach (var e in _card.Effects ?? new List<CardEffectData>())
                {
                    int t = e?.TriggerTiming ?? -1;
                    if (t == (int)TriggerTiming.Activate_Active || t == (int)TriggerTiming.Activate_Instant
                        || t == (int)TriggerTiming.Activate_Response)
                    {
                        ShowToast($"建筑效果「{e.DisplayName ?? e.Id}」为主动效果——建筑只挂自动/光环（2026-12-03 用户确认）");
                        return;
                    }
                }
            }

            // 奇迹禁挂光环（2026-10-15 定案；2026-12-26：生物同样禁挂——只有建筑可挂光环）。
            bool hasConnectionAura = _card.ArrowDirections != HexDirection.None
                || (_card.LinkAuras != null && _card.LinkAuras.Any(a => a != null && a.scope <= 0));
            if (_kind == CardKind.Spell && (hasConnectionAura || AuraEffectCount > 0))
            {
                ShowToast("奇迹只挂主动效果——移除光环后保存");
                return;
            }

            // 2026-12-26 关键词系统改版容量闸：槽位只作数量限制（槽位费已退役）；
            // 生物 主动≤1 / 自动≤1 / 不可光环 / 关键词按档位属性点预算；
            // 建筑 自动或光环二选一·固定1个（禁主动）；奇迹仍 1~3 个主动槽。
            if (_kind == CardKind.Creature)
            {
                if (AuraEffectCount > 0 || _card.ArrowDirections != HexDirection.None
                    || (_card.LinkAuras != null && _card.LinkAuras.Count > 0))
                {
                    ShowToast($"生物不可挂光环效果（当前光环 {Math.Max(AuraEffectCount, 1)} 个）——删除光环/箭头后保存");
                    return;
                }
                if (ActiveEffectCount > 1)
                {
                    ShowToast($"生物主动效果至多 1 个（现 {ActiveEffectCount} 个）——删除多余主动效果后保存");
                    return;
                }
                if (AutoEffectCount > 1)
                {
                    ShowToast($"生物自动效果至多 1 个（现 {AutoEffectCount} 个）——删除多余自动效果后保存");
                    return;
                }
                if (string.IsNullOrWhiteSpace(_attackInput?.text) || string.IsNullOrWhiteSpace(_lifeInput?.text))
                {
                    ShowToast("生物必填项：攻击/生命（留空=未填）");
                    return;
                }
                if ((_card.Power ?? 0) > MaxCreatureStat || (_card.Life ?? 0) > MaxCreatureStat)
                {
                    ShowToast($"生物基础属性上限 {MaxCreatureStat}——攻/血至多 {MaxCreatureStat}，调整后保存");
                    return;
                }
                var keywordBudget = KeywordThreshold.BudgetError(_card);
                if (keywordBudget != null)
                {
                    ShowToast(keywordBudget + "——按关键词档位占用攻击/最大生命属性点，删关键词或调高属性后保存");
                    return;
                }
                // 2026-11-14 免费属性自由分配定案：**取消属性下限闸**——免费点数改成池子
                //（底盘剩余×2，攻/血任意分配，未用完作废），不再强制攻/血各 ≥n。
            }
            else if (_kind == CardKind.Enchantment)
            {
                if (ActiveEffectCount > 0)
                {
                    ShowToast($"建筑禁主动（现 {ActiveEffectCount} 个主动效果）——删除后保存");
                    return;
                }
                int passiveCount = AuraEffectCount + AutoEffectCount;
                if (passiveCount != 1)
                {
                    ShowToast($"建筑固定只能有 1 个自动效果或 1 个光环效果（现 {passiveCount} 个）——二选一后保存");
                    return;
                }
            }
            if (_kind != CardKind.Creature && _card.Keywords != null && _card.Keywords.Count > 0)
            {
                ShowToast("关键词为生物专属——清空关键词或切换为生物后保存");
                return;
            }

            // 参数列 CardRef 选择闸（2026-10-31 阶段C）：变形/模拟/召唤衍生物等引用卡原子未选卡
            // → 拦截保存——与装载期 ValidateAtomParams 同口径（引擎主干行带 then 载荷豁免：
            // 附加诅咒/附加祝福的载荷通道=branch.then，不收 str）。
            string missing = CardRefMissingMessage();
            if (missing != null)
            {
                ShowToast(missing);
                return;
            }

            // 奖励位召唤复检闸（2026-11-20 用户定案·无存量豁免一律拦）：奖励位（branch.then）
            // 召唤数量恒 1、模板单只计价（推导费+2）须 ≤ 分支奖励上限——效果组合器保存时模板
            // 常未绑（费 0 恒过闸），此处对绑定结果复检；与装载期 CardLoader.CheckBranchPayload 同口径。
            string summonGate = RewardSummonCapMessage();
            if (summonGate != null)
            {
                ShowToast(summonGate);
                return;
            }

            // 名称缺省（2026-10-16 槽位化）：留空=用卡 ID 当卡名。
            // 2026-11-05 ID 冻结：编辑既有卡沿用其 id（名字不再参与身份）；新建/另存才按内容指纹分配。
            bool nameFromId = string.IsNullOrWhiteSpace(_card.CardName);
            string savedId = string.IsNullOrEmpty(_card.ID)
                ? "C_" + ContentHasher.HashCard(_card)
                : _card.ID;
            if (nameFromId) _card.CardName = savedId;
            bool replacing = !_editingPresetSource // 预设卡恒另存（源档=教学数据，覆盖替换概念不适用）
                             && !string.IsNullOrEmpty(_editingOriginalId) && _editingOriginalId != savedId;

            // 功能内容查重闸（2026-11-13 用户定案：牌库不允许保存一模一样的卡）：名称/标签/立绘
            // 不参与功能身份（ContentHasher.SealCard 同口径——名字不同但功能相同=重复），命中异 id
            // 同封印（只有名字不同的另一张卡）→ 拒存。豁免仅两项：savedId（本次落盘的自身行）与
            //「将被覆盖替换的旧卡」（旧卡随后删除）。预设另存时源档仍在库里，不在豁免内——否则
            // 未改内容直接另存＝又造一张一模一样的卡（火苗/余烬 的成因）。
            var duplicate = CardCatalog.FindFunctionalDuplicate(
                _card, savedId, replacing ? _editingOriginalId : null);
            if (duplicate != null)
            {
                ShowToast($"已存在功能完全相同的卡「{duplicate.CardName}」（{duplicate.ID}）——"
                          + "只有名称不同不算新卡，修改内容或删除旧卡后再保存");
                return;
            }

            // 覆盖替换前置检查（2026-09-24 定案）：旧卡被卡组引用则拦截（删除会使卡组引用悬空）
            if (replacing)
            {
                var refs = ReferenceAudit.DecksReferencingCard(_editingOriginalId);
                if (refs.Count > 0)
                {
                    ShowToast($"旧卡仍被卡组引用（{string.Join("、", refs)}）——先到卡组构建中替换该卡再保存");
                    return;
                }
            }

            var path = CardConfigSerializer.Save(_card, null, replacing ? _editingOriginalId : null);
            if (path == null)
            {
                ShowToast("保存失败");
                return;
            }
            // savedId 已在保存前算定（= ToEntry 落盘 id：既有卡沿用原 id，新卡=内容指纹）
            CardCatalog.Invalidate();
            CorpusCache.Clear();
            TutorialCreationFlow.NotifyCardsChanged(); // 教学四走查检查点检测（未开课零行为）

            ShowToast(replacing
                ? $"已覆盖替换：{_card.CardName}（{_editingOriginalId} → {savedId}）"
                : $"已保存到卡表：{System.IO.Path.GetFileName(path)}（{savedId}）");

            OnNewCard();
            RefreshLibrary();
        }

        private void ApplyTextLists()
        {
            _card.CardName = string.IsNullOrWhiteSpace(_nameInput?.text) ? null : _nameInput.text.Trim(); // null=保存时缺省成 ID
            // 标签输入已退役（2026-10-16 prefab 重做）：_card.Tags 载入/保存透传，不再从输入框覆写
        }

        /// <summary>奖励位召唤复检（2026-11-20 定案保存闸·与装载期 CardLoader.CheckBranchPayload
        /// 同口径·无存量豁免一律拦）：EnumerateSlots 已下钻 branch.then——奖励位召唤槽
        /// ①数量恒 1（Max(1,·) 容忍旧档 value=0/1——与运行时钳 1 同口径，>1 拦）；
        /// ②模板单只计价 CardCostService.SummonUnitPrice（=推导费+2）须 ≤ 分支奖励上限
        /// （TokenSlot.RewardCap=ComposerCatalog.BranchRewardCapOf 单源；-1=无上限——附加祝福
        /// 载荷位与并列位不查 cap）。变形槽不入本闸（奖励位恒变形不可达——动态费用位排除）。</summary>
        private string RewardSummonCapMessage()
        {
            foreach (var slot in DeckTokenSupport.EnumerateSlots(_card))
            {
                if (!slot.IsReward || slot.IsMorph) continue;
                var atom = slot.Atom;
                if (Mathf.Max(1, atom == null ? 1 : atom.value) != 1)
                    return $"效果「{slot.EffectDisplayName ?? "?"}」的奖励位召唤数量恒 1——"
                           + "到效果组合器改回 1（一次召唤多个请放并列位）";
                if (slot.RewardCap < 0 || string.IsNullOrEmpty(slot.FixedTemplateId)) continue;
                var tpl = CardCatalog.GetById(slot.FixedTemplateId);
                if (tpl == null) continue; // 断链另由 CardRefMissingMessage/装载期点名
                float price = CardCostService.SummonUnitPrice(tpl);
                if (price > slot.RewardCap)
                {
                    string name = string.IsNullOrEmpty(tpl.CardName) ? tpl.ID : tpl.CardName;
                    return $"效果「{slot.EffectDisplayName ?? "?"}」奖励位召唤的模板「{name}」"
                           + $"单只计价 {price:0.#}（推导费+2）超出该分支奖励上限 {slot.RewardCap}——换更便宜的模板";
                }
            }
            return null;
        }

        /// <summary>CardRef 未选检查（2026-10-31 阶段C 保存闸）：枚举全效果原子（与装载期
        /// ValidateAtomParams 同一嵌套枚举），参数列=CardRef 且 str 为空 → 返回拦截文案；
        /// null=全齐可存。引擎主干行带 then 载荷豁免（附加诅咒/附加祝福——载荷通道=branch.then）。</summary>
        private string CardRefMissingMessage()
        {
            foreach (var eff in _card.Effects ?? new List<CardEffectData>())
            {
                if (eff == null) continue;
                foreach (var atom in CardLoader.EnumerateAtomEntries(eff))
                {
                    var row = AtomicEffectTable.GetByHashId(atom?.refId);
                    if (row == null || row.Param != AtomicParamKind.CardRef) continue;
                    if (ComposerCatalog.IsEngineTrunkRow(row)
                        && atom.branch?.then != null && atom.branch.then.Count > 0)
                        continue; // 引擎主干行：载荷走 branch.then（同装载期豁免）
                    if (string.IsNullOrEmpty(atom.str))
                        return $"效果「{eff.DisplayName ?? eff.Id}」的原子「{row.DisplayName}」未选择模板卡"
                               + "——在卡面衍生物槽（或进效果组合点该原子的「选择卡牌」）选卡后再保存";
                }
            }
            return null;
        }

        /// <summary>操作反馈（2026-10-16 toast 退役定案）：Console 必落，desc-strip 尽力显示
        /// （悬浮事件随后自然覆盖——两机制共存）。2026-12-10 讲解范围收窄为中栏后本口不收窄：
        /// 反馈仍全屏共用描述条——它是保存闸/挂载拒绝原因/载入结果等唯一显示口，左栏（立绘已选）、
        /// 右栏（挂载与拒绝原因）触发的反馈照上条。</summary>
        private void ShowToast(string message)
        {
            Debug.Log("[CardComposer] " + message);
            SetDescStrip(message);
        }

        // ======================================== 列表行模板克隆 ========================================

        /// <summary>克隆列表自带 inactive row 模板（Image+Button+费标 cost+name+meta；list-library 模板另带
        /// 默认隐藏的行内 edit「编辑」/fix「去修改」钮，2026-12-09 换肤烘入）——
        /// tpl-root 体系已随 2026-10-16 prefab 重做消失，行视觉以两列表模板为单一来源。
        /// 表头/提示/新建钮等辅助行各有烘焙模板（tpl-*），见 Library/Pool 的辅助行工厂。</summary>
        private RectTransform CloneRow(UiKit.Scroll list)
        {
            if (list?.Content == null) return null;
            // 模板已被虚拟化接管搬去 tpl-park（content 只装活行）——从停靠点克隆
            var clone = UiKit.CloneTemplateFrom(UiKit.RecycledList.TemplatePark(list), "row", list.Content);
            if (clone == null)
                Debug.LogError("[CardComposer] 缺行模板 row（tpl-park/content 直属 inactive row）——该行跳过");
            return clone;
        }

        /// <summary>只清本屏运行时行（rt- 前缀）——prefab 静态子（标题/方格/des）不动。</summary>
        private static void ClearRuntimeChildren(RectTransform zone)
        {
            if (zone == null) return;
            for (int i = zone.childCount - 1; i >= 0; i--)
            {
                var child = zone.GetChild(i);
                if (!child.name.StartsWith("rt-", StringComparison.Ordinal)) continue;
                child.SetParent(null);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }
    }
}
