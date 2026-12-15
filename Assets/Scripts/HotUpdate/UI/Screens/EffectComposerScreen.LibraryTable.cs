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
    /// EffectComposerScreen·右栏表：当前槽候选谓词、原子/效果表刷新（回收式虚拟化）、行工厂与行绑定（费用方格/部位配色）。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        private static IEnumerable<AtomicEffectConfig> AllTableRows()
            => AtomicEffectTable.GetAll().Where(r => r != null && !string.IsNullOrEmpty(r.EnumName));

        /// <summary>原子行搜索语料（2026-10-13）：名∪描述模板∪Tags∪MountKinds∪TargetKinds
        ///（后三者中文 CSV 直收——搜「关键词」「指示物」「连接光环」等类别词即中）。</summary>
        private static string AtomCorpus(AtomicEffectConfig row)
            => row == null ? "" : string.Join("\n",
                row.DisplayName, row.Description, row.Tags, row.MountKinds, row.Domain); // B2：TargetKinds→Domain

        /// <summary>当前选中槽的可放置性谓词（库只展示可用项——与分类/搜索取交集；2026-10-23 五分类）。
        /// 附带中文上下文（右栏顶部 AddTableHint 提示行消费）。并列=普通主干原子（排除引擎行）；
        /// 自由分支主干=仅引擎行（位 5）；有限分支主干=普通原子（排引擎/门槛行）；奖励块=BranchReward
        /// 位+非错边+预算内（自由恒 6、有限=门槛 Budget 钳 1~3）。门槛选中态/光环形态不走本口（RefreshLibrary 分流）。</summary>
        private Func<LibPayload, bool> CurrentSlotPredicate(out string contextZh)
        {
            switch (_mode)
            {
                case ComposeMode.Parallel:
                {
                    contextZh = _selSlotIndex == 1
                        ? "并列槽 2（主动原子·非错边）"
                        : "并列槽 1（主动原子·非错边）";
                    // 五分类：并列无分支——引擎行不入并列槽（要引擎请切自由分支）。
                    // 2026-11-29：组合资格改由 MountKinds.NoCompose 显式位承担——不再看有无 Domain；
                    // 攻击/守卫/牺牲/蛰伏/召唤/额外回合等行标 NoCompose 后由 CanBeTrunkRow 排除，
                    // 抽牌/弃牌/移动/检索/成长/宣言等无域效果照常可组合。
                    // 2026-12-02：并列免疫原子（位 11）只作并列槽 2——选中第一槽时不显示。
                    return lp => lp.CanBeTrunk && !lp.IsWrongSideOnly && !lp.IsEngineTrunk
                                 && (!lp.IsParallelOnly || _selSlotIndex == 1);
                }
                case ComposeMode.FreeBranch:
                {
                    if (_selSlot == SelKind.Reward)
                    {
                        var b = BranchOfSlot(0);
                        // 2026-11-10 用户定案：
                        // · 附加诅咒/祝福：原子 Then（单个）+ 主动·并列效果引用双通道——原子照常点库落槽，
                        //   组合效果走「载荷效果」行（不入本库）。
                        // · 2026-11-20 补极性过滤（与 CursePayloadError 保存闸同式：祝福 +1 / 诅咒 −1）——
                        //   此前库不滤极性，召唤衍生物(+1)等不匹配行能拖进诅咒槽却存不了（断头交互），
                        //   现在库层直接不列（含召唤——运行时方向与极性模型的矛盾见 CurseSystem：载荷
                        //   控制者=施加方，+1 召唤会落施加方场，非「塞给对手」）。
                        // · 自由分支前 6 引擎：奖励=单个原子，按原子费×宿主时机系数 ≤6 过滤；无效果引用。
                        if (b != null && IsCurseEngine((BranchEngineKind)b.engine))
                        {
                            bool wantPositive = (BranchEngineKind)b.engine == BranchEngineKind.BlessingOnDraw;
                            contextZh = wantPositive
                                ? "载荷（单个原子·极性 +1——点库落槽；主动·并列组合效果走「载荷效果」行）"
                                : "载荷（单个原子·极性 −1——点库落槽；主动·并列组合效果走「载荷效果」行）";
                            return lp => lp.CanBeBranchReward && !lp.IsWrongSideOnly
                                         && (wantPositive ? lp.Cfg.Polarity >= 0.5f : lp.Cfg.Polarity <= -0.5f);
                        }
                        contextZh = "Then 奖励（单个原子——原子费×宿主时机系数 ≤6）";
                        // 2026-11-29 用户定案：奖励=减费执行效果，不涉及错边——不再按 IsWrongSideOnly 过滤
                        //（错边只限制主干/代价槽；奖励原子照常执行，效果方向由原子自身域/极性决定）。
                        return lp => b != null && lp.CanBeBranchReward
                                     && EngineRewardWithinCap(lp.Entry(), b);
                    }
                    contextZh = "主干（引擎行——倒计时/拼抢/运势/死亡计数/元素充盈/团结/附加诅咒·祝福）";
                    return lp => lp.IsEngineTrunk;
                }
                case ComposeMode.LimitedBranch:
                {
                    if (_selSlot == SelKind.Reward)
                    {
                        var b = BranchOfSlot(0);
                        // 代价门（2026-11-06）：第二槽=代价原子——候选=一般效果行·双侧域·有计价色
                        //（CostGateCandidate；减免=全价口径，超3由槽区校验拦），不走奖励预算筛选
                        if (b != null && IsCostGate(b))
                        {
                            var costColors = CostGateColors();
                            contextZh = "代价（一般效果行·双侧域·与效果同色——减免等值费用 ≤3）";
                            return lp => CostGateCandidate(lp, costColors);
                        }
                        // 有限分支第二槽（2026-11-10）：奖励=单个原子，与第一槽颜色并集同色，
                        // ≤ 门 Budget；不再接受组合效果引用（第一槽才是组合效果的位置）。
                        int cap = RewardCapOf(b);
                        var slotColors = CostGateColors();
                        contextZh = b != null
                            ? $"Then 奖励（单个原子·与第一槽同色·≤{cap} 费）"
                            : null;
                        return lp => b != null && lp.CanBeBranchReward
                                     && RewardColorAllowed(lp, slotColors)
                                     && RewardWithinFilterCap(lp.Entry(), cap);
                    }
                    contextZh = "主干（1~2 原子内联·非错边——引擎行请切自由分支）";
                    // 2026-11-29：组合资格=MountKinds.NoCompose 显式位（不再按有无 Domain 过滤）。
                    // 2026-12-02：并列免疫原子（位 11）不进分支主干——只作并列槽 2。
                    return lp => lp.CanBeTrunk && !lp.IsWrongSideOnly && !lp.IsEngineTrunk && !lp.IsParallelOnly;
                }
                case ComposeMode.LinkAura:
                case ComposeMode.RangeAura:
                    contextZh = null; // 光环库走 RefreshAuraLibrary 分流
                    return null;
            }
            contextZh = null;
            return null;
        }

        /// <param name="keepScroll">点选落位路径（QuickAdd/光环挂载）传 true：保位重铺
        /// （2026-11-07 修复——落位原子隐藏刷库曾整体回顶，滑动选中即弹回第一行）。
        /// 筛选/搜索/模式切换/门槛选择（列表内容整个换掉）保持回顶。</param>
        private void RefreshLibrary(bool keepScroll = false)
        {
            if (_atomRows == null) return;
            _atomItems.Clear();
            void Apply() =>
                _atomRows.SetItems(_atomItems.Count, i => _atomItems[i].H);

            // 光环双形态：右栏=光环条目库（连接）/仪典库（范围）——点击换选，编辑在左栏
            if (IsAuraMode(_mode))
            {
                RefreshAuraLibrary();
                if (keepScroll) _atomRows.SetItemsKeepScroll(_atomItems.Count, i => _atomItems[i].H);
                else Apply();
                return;
            }

            // 有限分支·门槛选中态：右栏=11 条门槛（表驱动——颜色筛选不适用，门槛无费用色；搜索照旧可筛）
            if (_mode == ComposeMode.LimitedBranch && _selSlot == SelKind.Gate)
            {
                AddGateLibraryRows();
                Apply();
                return;
            }

            AddTrunkLibraryRows();
            AddCompositeLibraryRows();
            if (keepScroll) _atomRows.SetItemsKeepScroll(_atomItems.Count, i => _atomItems[i].H);
            else Apply();
        }

        /// <summary>有限分支·门槛选中态的右栏候选行：11 条门槛逐条过搜索过滤后铺行（表驱动——颜色筛选
        /// 不适用，门槛无费用色；门槛行无费用方格，点击即填入），目录为空补提示行。
        /// 2026-12-13 超长方法拆分：原 RefreshLibrary 的「门槛选中态铺行」段。</summary>
        private void AddGateLibraryRows()
        {
            AddTableHint(_atomItems, _libraryList, "当前：填入门槛——点一条即填入（达标发奖，不达标不奖不惩）");
            foreach (var g in ComposerCatalog.SituationGates)
            {
                var captured = g;
                // 支付代价门 2026-11-08 效果级化放开：库独立模式也可选——代价随效果落库（EffectSlim costs）
                if (!SearchQuery.Match(captured.DisplayName ?? "", _filterName.text)) continue;
                _atomItems.Add(new TableRowData
                {
                    Meta = ComposerCatalog.GateLabel(captured),
                    Dot = DotColor(UIColor.All),
                    Costs = null, // 门槛行无费用方格
                    OnClick = () => ApplySituationGate(captured),
                    H = TableRowH,
                });
            }
            if (_atomItems.Count == 1) // 只剩提示行=门槛目录为空
                AddTableHint(_atomItems, _libraryList, "门槛目录为空——原子表未装载门槛行（查 Console）");
        }

        /// <summary>主干/奖励候选行：取当前槽谓词并铺顶部上下文提示行，原子表行按锁定关键词/限重复/
        /// 颜色/搜索过滤、与槽位可用性取交集后费用升序铺行。
        /// 2026-12-13 超长方法拆分：原 RefreshLibrary 的「谓词+过滤+铺行」段。</summary>
        private void AddTrunkLibraryRows()
        {
            var pred = CurrentSlotPredicate(out var contextZh);
            if (!string.IsNullOrEmpty(contextZh)) // 顶部上下文提示行（2026-10-23 五分类：告知右栏当前填什么）
                AddTableHint(_atomItems, _libraryList, $"当前：{contextZh}");
            // 限重复隐藏（2026-10-09 隐藏口径 → 2026-10-19 放开修订）：引擎主干/仪典已入组合即隐
            // ——用过即隐不拒绝，换掉/删除后随本刷新回归；其余行可重复不隐。与颜色/搜索/槽位可用性取交集
            var usedRefIds = RestrictedUsedRefIds();
            var payloads = new List<LibPayload>();
            foreach (var row in AllTableRows())
            {
                if (!Enum.TryParse<AtomicEffectType>(row.EnumName, out var type)) continue;
                // 锁定关键词（攻击/守卫 + 系统内部行）直接隐藏——不可组合成效果
                if (IsLockedKeywordRow(row)) continue;
                if (usedRefIds.Contains(row.HashId)) continue;
                if (!AtomMatchesColor(row, _colorFilter)) continue;
                // 近似搜索（2026-10-13 语料扩展+多词 AND）：名∪描述∪Tags∪MountKinds∪TargetKinds
                if (!SearchQuery.Match(AtomCorpus(row), _filterName.text)) continue;

                var payload = new LibPayload(type, row);
                // 槽位可用性：与颜色/搜索取交集——只展示当前选中槽真正可落的原子
                if (pred != null && !pred(payload)) continue;
                payloads.Add(payload);
            }
            // 费用升序（2026-10-13 定案）：按表行 ManaList 合计（小数直通口径）排——不计价行合计 0
            // 列最前；同价保表序（OrderBy 稳定排序）
            foreach (var payload in payloads.OrderBy(p => p.Cfg?.ManaList?.Total ?? 0f))
                _atomItems.Add(new TableRowData
                {
                    Tag = AtomicEffectTable.CategoryZhOf(payload.Cfg.TableCategory), // 所在原子表（2026-11-05：表色回填色名退役）
                    // 关键词行（2026-11-07 特判）：库行把 {target} 换成「己方战场生物」——不再是自指；
                    // 卡面效果文本另走 AtomText（按实际实例域/数量渲染）。
                    Meta = (payload.IsKeywordAtom
                            ? (payload.Cfg.Description ?? "").Replace("{target}", "己方战场生物")
                            : payload.Cfg.Description)
                           + CounterClearSuffix(payload.Cfg.Tags), // 2026-10-13 定案：指示物类行统一追加清除方式
                    Dot = DotColor(ColorFilter.OfTagsCsv(payload.Cfg.Tags)),
                    Costs = AtomCosts(payload.Cfg),
                    OnClick = () => QuickAdd(payload),
                    H = TableRowH,
                });
        }

        /// <summary>「我的词条」分区（G5 合成器投影）：内置行后追加虚拟词条行——元数据从展开体派生、
        /// 搜索同筛（词条跨色，v1 不参与色筛）。
        /// 2026-12-13 超长方法拆分：原 RefreshLibrary 的「我的词条分区」段。</summary>
        private void AddCompositeLibraryRows()
        {
            // —— 我的词条分区（G5 合成器投影 2026-11-08 · 地基计划 §8）：内置行后追加，不新开界面。
            //    元数据从**展开体**派生（CompositeAtomProjection——价=Σ展开行单价·占槽数=展开原子数·
            //    描述=词条名+展开体行文案），不从词条自述读；搜索同筛（词条跨色，v1 不参与色筛）。
            var compositeDefs = CardCore.CompositeAtomTable.GetAll();
            if (compositeDefs.Count > 0)
            {
                AddTableHint(_atomItems, _libraryList, "—— 我的词条（虚拟原子·点击填入并列主干·展开计价）——");
                foreach (var def in compositeDefs.OrderBy(d => d.id, System.StringComparer.Ordinal))
                {
                    var captured = def;
                    var info = CardCore.CompositeAtomProjection.Project(captured);
                    if (!SearchQuery.Match(captured.name + " " + captured.id + " " + info.Description,
                            _filterName.text)) continue;
                    _atomItems.Add(new TableRowData
                    {
                        Tag = "词条",
                        Meta = info.Description,
                        Dot = DotColor(UIColor.All),
                        Costs = info.Cost != null && !info.Cost.IsZero ? info.Cost : null,
                        OnClick = () => QuickAddComposite(captured),
                        H = TableRowH,
                    });
                }
            }
        }

        /// <summary>词条落槽（G5）：v1 只作并列主干——写入 @ 引用步（value=Value 参缺省绑定）；
        /// 计价/校验经 ConvertAll 的展开面（CardEffectConverter 词条步展开）；保存写回 @ 引用步
        ///（重载不变形——展开只发生在转换/装载消费口，编辑图恒保引用形态）。</summary>
        private void QuickAddComposite(CardCore.CompositeAtomDef def)
        {
            if (_mode != ComposeMode.Parallel)
            {
                ShowToast("词条只能作并列主干（v1——分支奖励/门槛/光环不收词条）");
                return;
            }
            var entry = new AtomicEffectEntry { refId = def.id, value = 1 };
            foreach (var p in def.@params ?? new List<CardCore.CompositeAtomParam>())
                if (p != null && p.type != "Str" && p.defaultValue > 0) entry.value = p.defaultValue;
            ReplaceParallel(entry);
            RefreshLibrary(keepScroll: true);
        }

        /// <summary>指示物类原子介绍栏统一后缀（2026-10-13 定案）：清除方式按表行 Tags 四分类标注
        ///（CounterClass 的表侧镜像——衰退=回合末倒数+换区清 / 换区清除=常驻不自动消退 /
        /// 生效自减=生效消耗层·换区不清）。非指示物行返回空串；系统型无玩家表行，不设分支。</summary>
        private static string CounterClearSuffix(string tagsCsv)
        {
            if (string.IsNullOrEmpty(tagsCsv)) return "";
            if (tagsCsv.Contains("衰退型"))
                return "；清除方式：持有者回合结束−1层、归零消失，换区清除";
            if (tagsCsv.Contains("换区清除型"))
                return "；清除方式：换区清除（常驻，不随时间消退）";
            if (tagsCsv.Contains("生效自减型"))
                return "；清除方式：生效时消耗层，不随换区清除（跨区存活），净化可清";
            return "";
        }

        /// <summary>原子单价 → 方格明细（费用构成各色份额取整；序数序=枚举序；null=不计价行）。</summary>
        private static ElementCost AtomCosts(AtomicEffectConfig cfg)
        {
            var cost = cfg?.ManaList;
            if (cost == null || cost.IsZero) return null;
            return cost;
        }

        // ---- 右栏行工厂/绑定（2026-10-21 回收式虚拟化；行视觉以模板为单一来源） ----

        // 2026-10-24 观感改版：字号阶梯下两档 14→18、12→16（行模板/提示行同口径），
        // 行高随字号 44→64、提示行量高用本常量——不动 UiStyle 全局档（仅本屏）
        private const float TableRowH = 64f;

        private const int RowSmallSize = 16; // 提示行/次行小字（原 UiStyle.SmallSize=12）

        /// <summary>提示条目装配（量高：按内容宽测 preferred 高）。</summary>
        private static void AddTableHint(List<TableRowData> items, UiKit.Scroll list, string text) =>
            items.Add(new TableRowData
            {
                IsHint = true,
                Meta = text,
                H = UiKit.MeasureTextHeight(text, list.Content.rect.width - 16f, RowSmallSize) + 12f,
            });

        /// <summary>右栏行工厂路由（kind 分池：0 数据行 / 1 提示行）。两列表行结构同构——闭包区分父级。</summary>
        private UiKit.RecycledList.MakeFn AtomRowFactory(int kind) => kind == 1 ? MakeTableHintRow : MakeTableRow;

        private UiKit.RecycledList.MakeFn EffectRowFactory(int kind) => kind == 1 ? MakeTableHintRowEx : MakeTableRowEx;

        /// <summary>数据行结构：克隆模板「row」——虚拟化接管后模板停靠在 tpl-park（content 只装活行）。</summary>
        private RectTransform MakeTableRow()
        {
            var tpl = UiKit.CloneTemplate("row", UiKit.RecycledList.TemplatePark(_libraryList));
            if (tpl == null)
            {
                Debug.LogError("[EffectComposer] 列表缺 row 模板（tpl-park/content 直属、不激活）——本行跳过；检查 EffectUI.prefab");
                return UiKit.Node("row-miss", _libraryList.Content);
            }
            return tpl;
        }

        private RectTransform MakeTableRowEx()
        {
            var tpl = UiKit.CloneTemplate("row", UiKit.RecycledList.TemplatePark(_effectsList));
            if (tpl == null)
            {
                Debug.LogError("[EffectComposer] 列表缺 row 模板（tpl-park/content 直属、不激活）——本行跳过；检查 EffectUI.prefab");
                return UiKit.Node("row-miss", _effectsList.Content);
            }
            return tpl;
        }

        /// <summary>提示行结构：16 号·暗色·自动换行（原子表侧）。</summary>
        private RectTransform MakeTableHintRow()
        {
            var rt = UiKit.Node("hint", _libraryList.Content);
            var lbl = UiKit.Label("lbl", rt, "", RowSmallSize, UiStyle.TextHint, wrap: true);
            UiKit.StretchInset(lbl.rectTransform, 4f, 4f);
            return rt;
        }

        /// <summary>提示行结构（效果表侧）。</summary>
        private RectTransform MakeTableHintRowEx()
        {
            var rt = UiKit.Node("hint", _effectsList.Content);
            var lbl = UiKit.Label("lbl", rt, "", RowSmallSize, UiStyle.TextHint, wrap: true);
            UiKit.StretchInset(lbl.rectTransform, 4f, 4f);
            return rt;
        }

        /// <summary>右栏行绑定（原子表侧）：meta 文本 + 费用方格（无实例回落 dot 染色）+ 点击监听。</summary>
        private void BindAtomRow(RectTransform row, int index) => BindTableRow(row, _atomItems[index]);

        /// <summary>右栏行绑定（效果表侧）。</summary>
        private void BindEffectRow(RectTransform row, int index) => BindTableRow(row, _effectItems[index]);

        /// <summary>右栏行绑定共用（2026-10-24 改版）：首行=费用方格(32)+标签(16 右对齐)
        ///（2026-11-06：名称文本退役——效果无名字，模板 name 节点已删），
        /// 次行=meta 单行小字（溢出省略）；悬浮整行经描述条看全文。行尾操作钮已退役——
        /// 整行点击即装载（与原按钮同源 OnClick）；行宽绑定时钉到列宽（左右对齐有稳定右缘）。</summary>
        private void BindTableRow(RectTransform row, TableRowData item)
        {
            if (item.IsHint)
            {
                var lbl = row.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.text = item.Meta;
                return;
            }

            // 固定行宽=预制体侧（list content VLG childForceExpandWidth——行模板被拉伸至列宽），
            // 代码不再钉宽（2026-10-24 定案：UI 表现归预制体，好手改）
            var tagT = UiKit.FindDeep(row, "tag")?.GetComponent<TMP_Text>();
            if (tagT != null) tagT.text = item.Tag ?? "";
            var descT = UiKit.FindDeep(row, "desc")?.GetComponent<TMP_Text>();
            if (descT == null)
                Debug.LogError("[EffectComposer] row 模板缺 desc 文本——本行描述丢失；检查 EffectUI.prefab");
            else descT.text = item.Meta ?? "";

            var rowView = row.GetComponentInChildren<CostSquaresView>(true);
            if (rowView != null)
            {
                // 0费=单块灰「0」占位（2026-11-03 手牌定案·2026-11-06 全局统一——全零也 SetCosts）
                if (item.Costs != null) rowView.SetCosts(item.Costs);
                else rowView.Clear();
            }
            else SetPartColor(row, "dot", item.Dot);

            var tbtn = row.GetComponent<Button>();
            if (tbtn == null)
            {
                tbtn = row.gameObject.AddComponent<Button>();
                tbtn.transition = Selectable.Transition.None;
                if (tbtn.targetGraphic == null) tbtn.targetGraphic = row.GetComponent<Image>();
            }
            var onClick = item.OnClick;
            tbtn.onClick.RemoveAllListeners();
            tbtn.onClick.AddListener(() => onClick?.Invoke()); // 2026-10-28 修复：行点击装载（整行曾被误删致右栏不可选）
            UiKit.Described(tbtn, item.Meta); // 悬浮行=完整描述（指示物清除方式等后缀全量）上描述条
        }

        private static void SetPartColor(RectTransform row, string child, Color color)
        {
            var img = UiKit.FindDeep(row, child)?.GetComponent<Image>();
            if (img != null) img.color = color;
        }
    }
}
