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
    /// EffectComposerScreen·费用与命名文案：自动命名、效果/分支/并列/光环费用摘要、未知费用说明与计价部件文案。
    /// 效果库操作（刷新/删除/模式条/切换形态）住 EffectComposerScreen.LibraryActions.cs；类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 主动效果代价行（2026-10-29 P5 建 · 2026-10-30 用户定案整删） ========================================
        // cost-row 代码建组（标签+下拉+参数输入）与候选/回写/写入链全部退役——效果组合界面不再编辑
        // 效果级代价；header.Costs 存量数据保留（运行时净费闸照常消费）。「代价→净费」③段公式文本
        // 已随 2026-11-06 方格改版退役——净费/代价进费用徽标双组（CostBadgeCosts）。

        // ======================================== 效果名自动构成 ========================================

        /// <summary>自动名（2026-10-05 两槽定案）：并列=逐槽 AtomText.RenderAtomEntry+BranchSuffix 拼接
        ///（空槽不占位）；光环=条目列表×箭头数；规则级光环=仪典名（双方生效·全局唯一，无箭头）。
        /// FreeBranch/OutcomeGate 专属文案分支已随形态删除。</summary>
        private string AutoName()
        {
            var h = _graph.header;
            if (IsAuraMode(_mode))
            {
                // 投放步（仪典/改写，2026-10-07 定案句式）：仪典=「规则光环：【范围】描述」
                //（表 Description 已带「规则光环：」前缀——剥离后插范围）；改写（降级连接光环）
                //=「【范围】受光环影响的…」（表文案原样）。
                var ruleParts = new List<string>();
                foreach (var s in _graph.steps ?? new List<EffectStepData>())
                {
                    if (s?.kind != 0 || s.atomic == null) continue;
                    var rc = AtomicEffectTable.GetByHashId(s.atomic.refId);
                    if (!IsRitualStepRow(rc)) continue;
                    string scopeZh = RuleAuraSystem.RuleAuraScopeZh(s.atomic.value);
                    if (IsRuleAuraRow(rc))
                    {
                        var desc = rc.Description ?? "";
                        const string Prefix = "范围光环：";
                        if (desc.StartsWith(Prefix)) desc = desc.Substring(Prefix.Length);
                        ruleParts.Add($"范围光环：【{scopeZh}】{desc}");
                    }
                    else ruleParts.Add($"【{scopeZh}】{rc.Description}");
                }
                if (ruleParts.Count > 0) return string.Join("；", ruleParts);

                // 连接条目（2026-10-07 句式；2026-10-12 改稿）：作用面条目=【范围】前缀+「受光环影响的…」
                //（关键词条目含角色尾注）；连接方向档=「×N箭头，箭头指向的…」——箭头数前置，主语换成指向者
                var scopedParts = new List<string>();
                var arrowParts = new List<string>();
                foreach (var a in h.LinkAuras ?? new List<LinkAuraData>())
                {
                    if (a == null) continue;
                    string subject = a.scope > 0 ? "受光环影响的" : "箭头指向的";
                    string body;
                    if (!string.IsNullOrEmpty(a.stat))
                        body = $"{subject}生物{StatZhOf(a.stat)}{a.value:+0;-0}";
                    else if (!string.IsNullOrEmpty(a.effectRef))
                        body = $"{subject}单位获得效果「{EffectsLibrary.Get(a.effectRef)?.name ?? a.effectRef}」";
                    else if (!string.IsNullOrEmpty(a.keyword))
                        body = $"{subject}单位获得{KeywordZh(a.keyword)}"; // 关键词条目恒含角色（2026-10-09 裁定）
                    else continue;
                    if (a.scope > 0)
                        scopedParts.Add($"【{LinkScopeZh(a.scope)}】{body}");
                    else arrowParts.Add(body);
                }
                if (scopedParts.Count > 0 || arrowParts.Count > 0)
                {
                    var all = new List<string>(scopedParts);
                    if (arrowParts.Count > 0)
                    {
                        int n = CountArrowBits((HexDirection)h.ArrowDirections);
                        all.Add(n > 0 ? $"×{n}箭头，{string.Join("，", arrowParts)}" : string.Join("，", arrowParts));
                    }
                    return string.Join("；", all);
                }
            }
            // 并列：逐槽 主干描述+分支后缀（BranchSuffix 无载荷返回空串）
            var parts = new List<string>();
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic == null) continue;
                string body = AtomText.RenderAtomEntry(s.atomic, h);
                string suffix = AtomText.BranchSuffix(s.atomic);
                parts.Add(suffix.Length > 0 ? $"{body}{suffix}" : body);
            }
            return parts.Count == 0 ? "（空）" : string.Join("＋", parts);
        }
        /// <summary>光环关键词中文名（2026-10-09 改口径：与卡组合/构筑/悬浮卡三处 KeywordZh 同源
        /// ——关键词定义 nameZh=原子表中文短名，关键词不单独开表；未登记回落旧脏值映射，
        /// "Armor"→坚韧为 2026-10-08 指示物化前的旧数据兼容显示，再回落原样 id）。</summary>
        private static string KeywordZh(string keywordId)
        {
            var def = CardLoader.GetKeywordDefinition(keywordId);
            if (!string.IsNullOrEmpty(def?.nameZh)) return def.nameZh;
            return keywordId switch
            {
                "Armor" => "坚韧",
                "Guardian" => "守护",
                null or "" => "？",
                _ => keywordId,
            };
        }
        /// <summary>条目 stat 短名（Both=属性——攻生同值 ±1/±1，2026-10-07 深夜三档）。</summary>
        private static string StatZhOf(string stat)
            => stat.Equals("Life", StringComparison.OrdinalIgnoreCase) ? "生命"
             : stat.Equals("Both", StringComparison.OrdinalIgnoreCase) ? "属性" : "攻击";
        /// <summary>条目级作用范围短名（2026-10-08 actuating-range：0=连接方向/1己/2双/3对）。</summary>
        private static string LinkScopeZh(int scope)
            => scope == 1 ? "己方" : scope == 2 ? "双方" : scope == 3 ? "对方" : "连接方向";
        /// <summary>顶栏效果名=完整效果描述（2026-10-03 定案：不再简写组合名——空效果回落自动名占位）；
        /// 光环形态（2026-10-07）改走 AutoName 三段句式（仪典/改写/条目——范围前置、描述取表行）。
        /// 2026-10-09 单源化：顶栏预览与保存（graph.name/header.DisplayName）同取此串——
        /// 名字同时是效果 id 的哈希基底（HashEffect NM 段），两处不同源会出现「预览对、存后名字不一致」。</summary>
        private string CurrentDisplayName()
        {
            var full = AtomText.RenderEffectSummary(_graph);
            return IsAuraMode(_mode) ? AutoName()
                : (string.IsNullOrEmpty(full) ? AutoName() : full);
        }
        private void RefreshName()
        {
            _nameLabel.text = CurrentDisplayName();
            // 2026-10-30 区域扩容改版：顶栏=徽标＋多行明细（构成/合计+实付/代价→净费）；悬浮描述条留完整构成
            if (_costLabel != null)
            {
                _costLabel.text = CostSummaryText();
                var costTag = _costLabel.GetComponent<UiKit.DescTag>();
                if (costTag != null) costTag.Text = EffectCostText();
            }
            if (_costBadgeView != null)
            {
                var (badgeCost, badgePay, unknown) = CostBadgeCosts();
                // 0费=单块灰「0」占位（2026-11-03 手牌定案·2026-11-06 全局统一）——净费全零也 SetCosts；
                // 未知费用（2026-11-29）=单块灰「?」占位（动态数量/模拟·变形/召唤衍生物——见 UnknownCostReason）
                if (unknown) _costBadgeView.SetCostsUnknown();
                else if (badgeCost != null) _costBadgeView.SetCosts(badgeCost);
                else _costBadgeView.Clear();
                _costBadgeView.SetPayloadCosts(badgePay); // 效果级代价组（null=藏 Cost2）
                if (_costBadgeNode != null)
                    _costBadgeNode.gameObject.SetActive(unknown || badgeCost != null || badgePay != null);
            }
        }
        /// <summary>费用完整构成（2026-10-23 改版：不再直显顶栏——悬浮费用区经描述条单行滚动展开）：
        /// 并列=主干段（参数合规才显示：效果锚价完整构成——逐原子贡献＋合计＋黑白获得）
        /// ＋分支段（2026-10-09 定案：只声明「分支（奖励免费）」——奖励锚价/上限不随段列出，
        /// 超上限提示由槽区校验红框承载、保存已禁；分支段独立于主干校验恒显——超限时主干段隐藏，
        /// 分支段在案提示）；光环=条目平价直列（2026-10-12：箭头费入条目价、预览卡携带预选箭头，
        /// 无「费用（光环条目）：」冠语）；主干校验违规/转换失败/推导异常→对应段空串。
        /// 2026-11-29：最终费用不可知（动态数量/模拟·变形/召唤衍生物）→ 主干段显「费用：？」+原因，
        /// 不再给确定数字（与徽标「?」同口径）。</summary>
        private string EffectCostText()
        {
            try
            {
                if (IsAuraMode(_mode)) return AuraTopCostText();
                string trunk = ZonesAllValid() ? ParallelCostText() : "";
                string branch = BranchCostText();
                if (trunk.Length == 0) return branch;
                return branch.Length == 0 ? trunk : trunk + "｜" + branch;
            }
            catch
            {
                return "";
            }
        }
        /// <summary>顶栏费用多行明细（2026-10-30 区域扩容改版：一行摘要→分行直显，2026-10-23 缩进
        /// 悬浮的逐原子公式链随区域扩容回迁顶栏）：
        /// ① 构成行=「费用：逐原子 基准×系数链＝贡献」（ParallelCostBreakdown 单源）；
        /// ② 合计行=合计真值（真实小数）＋对战实付（逐色进1——整数费两值同则省略）＋分支段；
        /// ③ 代价行=「代价（臂）：名 值（价P）→ 净费 X（实付 Y·进1）」（带代价行才显）。
        /// 光环=「合计 X（N 条目）」（光环价入卡价非对战现付——不附实付段）；转换失败只留分支段。
        /// 完整构成仍留悬浮描述条（EffectCostText——与顶栏同源不冲突）。
        /// 2026-11-29：最终费用不可知（<see cref="UnknownCostReason"/>）→ **构成行照常展开**：
        /// 可算原子给真值，动态数量给「基数 X×N＝？」，模拟/变形/未绑模板召唤标「？/＋？」；
        /// 合计行=「合计 可算部分 X＋？」+原因+分支段（不再整段只写「合计 ？」丢掉已知项）。</summary>
        private string CostSummaryText()
        {
            try
            {
                if (IsAuraMode(_mode))
                {
                    var (auraTotal, n) = AuraCostTotal();
                    return n > 0 ? $"合计 {CostZh(auraTotal)}（{n} 条目）" : "";
                }
                string branch = BranchCostText();
                if (!ZonesAllValid()) return branch;
                var (body, total, def) = ParallelCostBreakdown();
                if (def == null) return branch; // 转换失败=旧口径：只留分支段
                // 未知费用（2026-11-29 用户定案；同日文本修正）：不再整段只写「合计 ？」——
                // 构成行照常展开（逐原子可算项给真值，不可算项标 ?/原因），合计行给「可算部分 X＋？」。
                var unknown = UnknownCostReason(def);
                if (unknown != null)
                {
                    var unknownLines = new List<string>();
                    if (body.Length > 0) unknownLines.Add(body);
                    var known = KnownSubtotalOf(def);
                    var unknownSumLine = known.IsZero ? "合计 ？" : $"合计 {CostZh(known)}＋？";
                    unknownSumLine += $"（{unknown}）";
                    if (branch.Length > 0) unknownSumLine += "｜" + branch;
                    unknownLines.Add(unknownSumLine);
                    return string.Join("\n", unknownLines);
                }
                var lines = new List<string>();
                if (body.Length > 0) lines.Add(body); // ① 构成行（逐原子公式链）
                var sumLine = $"合计 {CostZh(total)}"; // ② 合计行：真值＋代价抵扣＋净费＋对战实付＋分支
                // 代价抵扣→净费（2026-11-06）：带效果级代价的主动效果——抵扣=合计−净费的逐色实抵
                //（NetBill 色锁扣桶后的差额，比 DeductionPoints 潜在上限更准）——费用预览三段式
                //「合计 X｜代价抵扣 Y｜净费 Z」，与引擎发动闸/徽标费用组同源
                var special = def.Costs != null
                    ? def.Costs.Where(c => c != null && c.Type != CostType.ElementConsume).ToList() : null;
                //（2026-11-10 R4 阶段3：去 IsActivatedEffect 前置——非主动效果带代价门同样显示
                //  「全费 − 代价 = 净费」；def 经 PreviewEffectWithCosts 合成临时 Costs）
                if (special != null && special.Count > 0
                    && EffectActivationGate.DeductionPoints(special) > 0)
                {
                    var net = EffectActivationGate.NetBill(total, special);
                    var deduction = new ElementCost();
                    for (int ci = 0; ci < ElementCost.Length; ci++)
                        deduction.v[ci] = Math.Max(0f, total.v[ci] - net.v[ci]);
                    if (!deduction.IsZero)
                        sumLine += $"｜代价抵扣 {CostZh(deduction)}｜净费 {CostZh(net)}";
                }
                var pay = PayZh(total);
                if (pay != CostZh(total)) sumLine += $"｜对战实付 {pay}（小数逐色进1）";
                // 动态数量/模拟·变形/未绑模板召唤已在上方 unknown 分支单独处理（构成行给可算项，
                // 合计行「可算部分＋？」）；此路径是费用完全可算的常规合计。
                if (branch.Length > 0) sumLine += "｜" + branch;
                lines.Add(sumLine);
                // ③「代价→净费」段已随 2026-11-06 方格改版退役——信息进费用徽标双组
                //（费用组=净费、代价组=效果级代价，CostBadgeCosts）
                return string.Join("\n", lines);
            }
            catch
            {
                return "";
            }
        }
        /// <summary>最终费用不可知分项（2026-11-29 用户定案）：主序列原子含
        /// ① 动态数量（<see cref="AtomicEffectInstance.DynamicTargetCount"/>——发动时按实际目标数计费）；
        /// ② 模拟/变形（Morph/GrantMorph——表行锚价 0，运行时按变形前后费差以灰色元素补价（任意颜色可垫付））；
        /// ③ 召唤衍生物（SummonToken——模板在卡牌合成界面绑定，本屏解析不到最终单价；旧档直绑
        ///    str 且解析成功的例外，按已知价）。</summary>
        private static (bool dynamic, bool morph, bool summon) UnknownCostKinds(EffectDefinition def)
        {
            bool dynamic = false, morph = false, summon = false;
            if (def?.Effects != null)
                foreach (var atom in def.Effects)
                {
                    if (atom == null) continue;
                    if (atom.TargetCount == AtomicEffectInstance.DynamicTargetCount) dynamic = true;
                    switch (atom.Type)
                    {
                        case AtomicEffectType.Morph:
                        case AtomicEffectType.GrantMorph:
                            morph = true;
                            break;
                        case AtomicEffectType.SummonToken:
                            // 模板可解析（旧档直绑 str）=单价可知；卡组合界面绑定/未绑=本屏不可知
                            CardData tpl = string.IsNullOrEmpty(atom.StringValue) ? null
                                : CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(atom.StringValue);
                            if (tpl == null) summon = true;
                            break;
                    }
                }
            return (dynamic, morph, summon);
        }
        /// <summary>最终费用是否不可知（原因文案；null=费用可知）：消费方=徽标（SetCostsUnknown「?」）
        /// 与顶栏合计行/悬浮构成（「合计 ？」）。分项展示见 <see cref="UnknownCostAtomNote"/>。</summary>
        private static string UnknownCostReason(EffectDefinition def)
        {
            var (dynamic, morph, summon) = UnknownCostKinds(def);
            if (!dynamic && !morph && !summon) return null;
            var parts = new List<string>();
            if (dynamic) parts.Add("动态数量按发动时实际目标数计");
            if (morph) parts.Add("模拟/变形按变形前后费差补价");
            if (summon) parts.Add("召唤衍生物按卡组合界面所选模板");
            return string.Join("；", parts);
        }
        /// <summary>原子级不可知注记（2026-11-29 文本修正）：null=该原子费用可完整计算；
        /// 动态数量=「基数 X×N＝？」（X=未解析按 1 个的原子基数，N=发动时实际目标数）；
        /// 模拟/变形=按费差补价；召唤未绑模板=表行基准可算、模板段待定。</summary>
        private static string UnknownCostAtomNote(AtomicEffectInstance atom)
        {
            if (atom == null) return null;
            if (atom.TargetCount == AtomicEffectInstance.DynamicTargetCount)
                return "动态数量×N＝？（N=发动时实际目标数）";
            if (atom.Type == AtomicEffectType.Morph || atom.Type == AtomicEffectType.GrantMorph)
                return "？模拟/变形按变形前后费差补价";
            if (atom.Type == AtomicEffectType.SummonToken
                && (string.IsNullOrEmpty(atom.StringValue)
                    || CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(atom.StringValue) == null))
                return "？召唤模板在卡组合界面绑定，模板段构筑期不可算（表行基准照列）";
            return null;
        }
        /// <summary>可算部分合计（2026-11-29 文本修正）：从整效果推导合计中**扣掉动态数量原子**
        /// （其基数×N 未知；未解析时推导按 1 个计，故扣掉该原子 shim 的整段贡献）——其余原子
        /// （含未绑模板召唤的表行基准、模拟/变形锚价 0、引擎附加费）都算可算部分。
        /// 供「合计 可算部分 X＋？」使用；不再整段丢成 ?。</summary>
        private static ElementCost KnownSubtotalOf(EffectDefinition def)
        {
            if (def == null) return new ElementCost();
            var sum = CostDerivationService.DeriveElementCosts(def, 0);
            if (sum == null) return new ElementCost();
            foreach (var atom in BillableAtomsOf(def))
            {
                if (atom == null || atom.TargetCount != AtomicEffectInstance.DynamicTargetCount) continue;
                var part = CostDerivationService.DeriveElementCosts(PricingShim(def, atom), 0);
                if (part == null) continue;
                foreach (var color in part.NonzeroColors())
                    sum[color] = Math.Max(0f, sum[color] - part[color]);
            }
            return sum;
        }
        /// <summary>费用徽标双组（2026-11-06 方格改版：原「代价→净费」③段公式文本退役）：
        /// 费用组=净费（光环=条目合计；并列=推导合计；带效果级代价=全费−抵扣=NetBill——
        /// 2026-11-10 R4 阶段3 起不限主动档：非主动效果带代价门同样显示净费）；
        /// 代价组=效果级代价分色面（PayloadGrantByColor——Cost2，有代价才显组）。
        /// def 经 PreviewEffectWithCosts（代价门哨兵→临时 Costs 只读合成）。无效组合=null。
        /// 2026-11-29：unknown=最终费用构筑期不可知（<see cref="UnknownCostReason"/>）——费用组
        /// 由调用方改显「?」占位（fee=null，不定账单）；代价组照常（代价面本身可算）。</summary>
        private (ElementCost fee, ElementCost pay, bool unknown) CostBadgeCosts()
        {
            try
            {
                if (IsAuraMode(_mode))
                {
                    var (auraTotal, n) = AuraCostTotal();
                    return (n > 0 ? auraTotal : null, null, false);
                }
                if (!ZonesAllValid()) return (null, null, false);
                var def = PreviewEffectWithCosts();
                if (def == null) return (null, null, false);
                var special = def.Costs != null
                    ? def.Costs.Where(c => c != null && c.Type != CostType.ElementConsume).ToList()
                    : null;
                var grant = special != null && special.Count > 0
                    ? CardCostService.PayloadGrantByColor(special) : null;
                var pay = new ElementCost();
                if (grant != null)
                    foreach (var kv in grant) pay[kv.Key] = kv.Value;
                // 未知费用（2026-11-29）：费用组不出数（调用方 SetCostsUnknown），只留代价组
                if (UnknownCostReason(def) != null)
                    return (null, pay.IsZero ? null : pay, true);
                var badge = CostDerivationService.DeriveElementCosts(def, 0);
                //（2026-11-10 R4 阶段3：去 IsActivatedEffect 前置——非主动效果带代价门同样
                //  费用组=净费；代价组仍显示代价分色面 PayloadGrantByColor）
                if (special != null && special.Count > 0
                    && EffectActivationGate.DeductionPoints(special) > 0)
                    badge = EffectActivationGate.NetBill(badge, special); // 带代价行——费用组=净费
                return (badge, pay.IsZero ? null : pay, false);
            }
            catch
            {
                return (null, null, false);
            }
        }
        /// <summary>光环条目费用合计（Stage A 明细按色累加；n=条目行数——AuraTopCostText 同源）。</summary>
        private (ElementCost total, int n) AuraCostTotal()
        {
            var lines = CardCore.CardCostService.Derive(AuraPreviewCard()).Breakdown
                .Where(l => l != null && l.Stage == "A").ToList();
            var total = new ElementCost();
            foreach (var l in lines)
            {
                if (l.Color.HasValue) total[l.Color.Value] += l.Value;
                else total[(int)ManaType.Gray] += l.Value;
            }
            return (total, lines.Count);
        }
        /// <summary>分支段文本（2026-10-09 定案）：引擎/其余分支只声明「分支（奖励免费）」；
        /// **代价门**（2026-11-10 R4 阶段3）显示「代价（减免 N）」——代价=费用抵扣不是奖励
        ///（N=逐原子全价 PayloadUnitGrant 合计，≤3 上限由槽区校验拦；2026-11-29 起输入侧已先收口——
        /// 代价=消灭数量恒 1、造成伤害数值≤3，见 BindAtomTargetRow/MakeRewardSlot；2026-11-30 补收口——
        /// 代价目标域含牌库数量恒 1、域下拉按锁侧解析且单域锁死，见 BindAtomTargetRow）；
        /// **附加诅咒/祝福例外**（同日附加指示物定案）——不再奖励免费：按分支实际载荷费用减半向上取整入价
        ///（2026-11-06 载荷效果化：载荷=效果库组合效果引用——按引用效果锚价取费；
        /// EngineBranchSurchargeHalfOf 与卡价 DeriveElementCosts.EngineBranchSurcharge 同源）；
        /// 超上限提示由槽区校验红框承载（保存已禁），未设载荷的分支不列（槽区校验拦）。</summary>
        private string BranchCostText()
        {
            var steps = _graph.steps ?? new List<EffectStepData>();
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var b = step?.kind == 0 ? step.atomic?.branch : null;
                if (b == null) continue;
                var ek = Enum.IsDefined(typeof(BranchEngineKind), b.engine) ? (BranchEngineKind)b.engine : BranchEngineKind.None;
                if (ek == BranchEngineKind.CurseOnDraw || ek == BranchEngineKind.BlessingOnDraw)
                {
                    float half = CurseSurchargeHalfOf(step.atomic, b);
                    if (half > 0f) return $"分支（{ComposerCatalog.EngineZhOf(ek)}费减半：{half:0.#}）";
                    continue; // 未设载荷——槽区校验已拦（CursePayloadError），费用段不列
                }
                if (IsCostGate(b))
                {
                    // 代价门（2026-11-10 R4 阶段3）：代价=费用抵扣不是奖励——减免量=逐原子全价合计
                    //（与槽区校验/保存回写同锚；未填由槽区红框拦，费用段不列）
                    if (b.then == null || b.then.Count == 0) continue;
                    float pts = 0f;
                    foreach (var a in b.then) pts += CostAtomPrice(a);
                    return $"代价（减免 {pts:0.#}）";
                }
                if (b.then?.FirstOrDefault() == null) continue;
                return "分支（奖励免费）";
            }
            return "";
        }
        /// <summary>附加诅咒/祝福附加费标量（2026-11-10 双通道）：效果引用（branch.effectId 优先，
        /// legacy atom.str 兼容）+ Then 原子 合计后 ceil 减半——与 CostDerivation.CursePayloadFullCost 同口径。</summary>
        private static float CurseSurchargeHalfOf(AtomicEffectEntry atom, BranchEntryData b)
        {
            var fxId = !string.IsNullOrEmpty(b?.effectId) ? b.effectId : atom?.str;
            var insts = new List<AtomicEffectInstance>();
            if (b?.then != null)
                foreach (var t in b.then)
                {
                    var inst = CardEffectConverter.ConvertAtomForUI(t);
                    if (inst != null) insts.Add(inst);
                }
            float full = CostDerivationService.BranchRewardDerivedCost(insts, fxId);
            return full > 0f ? (float)Math.Ceiling(full / 2f) : 0f;
        }
        /// <summary>全部校验区合规（无副作用查询：只跑 Check 判空，不动红框/错误标签——与 ValidateZones 互不干扰）。</summary>
        private bool ZonesAllValid()
        {
            foreach (var z in _slotZones)
            {
                if (z?.Zone == null || z.Check == null) continue;
                string err = null;
                try { err = z.Check(); } catch { /* 校验异常按合规处理——同 ValidateZones 口径 */ }
                if (!string.IsNullOrEmpty(err)) return false;
            }
            return true;
        }
        /// <summary>并列效果费用构成（效果锚价口径：ConvertOne+DeriveElementCosts 纯表累加、
        /// 无减免抵消；代价不参与——代价栏已上移卡组合层）。逐原子贡献=同头单原子 shim 单独推导
        /// （与 RewardDerivedCost 同手法）。逐原子 shim 各自为真值（2026-10-30 真实小数定案：
        /// 合成期不再逐色取整），分账加总与合计允许浮点尾差——合计行才是真值。
        /// 2026-10-10 参与变量写全：逐原子不再只报数——展开「基准×系数链＝结果」
        ///（AtomCostFormula 与 ComputeAtomCost 同批判定原语，如 造成伤害5：基准1红×5×速度档2＝10红）。
        /// 2026-11-29：最终费用不可知（<see cref="UnknownCostReason"/>）→ **仍逐原子展开**：
        /// 可算原子「基准×系数链＝真值」；动态数量「基数 X×N＝？」；模拟/变形「？」；
        /// 未绑模板召唤「基准＋？」——合计行另由 <see cref="KnownSubtotalOf"/> 给可算部分。</summary>
        private string ParallelCostText()
        {
            var (body, total, def) = ParallelCostBreakdown();
            if (def == null) return "";
            var unknown = UnknownCostReason(def);
            if (unknown != null)
            {
                var known = KnownSubtotalOf(def);
                var sumLine = known.IsZero ? "合计 ？" : $"合计 {CostZh(known)}＋？";
                return (body.Length > 0 ? body + "｜" : "") + sumLine + $"（{unknown}）";
            }
            return body.Length == 0 ? "" : body + $"｜合计 {CostZh(total)}";
        }
        /// <summary>并列费用分账单源（ParallelCostText 悬浮全文与顶栏明细 CostSummaryText 共用）：
        /// body=「费用：逐原子公式链」（空组合=""）；total=合计真值（真实小数）；
        /// def=装载后效果定义（费用徽标双组 CostBadgeCosts 消费——省一次重复 ConvertOne）。
        /// 2026-11-10 R4 阶段3：def 经 PreviewEffectWithCosts 构造——代价门哨兵剥除+临时 Costs
        /// 合成（净费/代价组预览=保存后真实账单；不写回 _graph）。</summary>
        private (string body, ElementCost total, EffectDefinition def) ParallelCostBreakdown()
        {
            var def = PreviewEffectWithCosts();
            if (def == null) return ("", new ElementCost(), null);
            var total = CostDerivationService.DeriveElementCosts(def, 0);

            var parts = new List<string>();
            foreach (var atom in BillableAtomsOf(def))
            {
                var shim = PricingShim(def, atom);
                var atomCost = CostZh(CostDerivationService.DeriveElementCosts(shim, 0));
                var (baseExpr, factors) = CostDerivationService.AtomCostFormula(atom, shim,
                    CostDerivationService.PricingVisitDomain(shim, atom)); // 2.5a：PricingVisitDomain 已改轴返回
                var chain = factors.Count == 0 ? baseExpr : baseExpr + "×" + string.Join("×", factors);
                var note = UnknownCostAtomNote(atom);
                if (note != null)
                {
                    if (atom.TargetCount == AtomicEffectInstance.DynamicTargetCount)
                    {
                        // 动态数量：只列可算的基准与固定系数；数量 N 留给发动时——「基数 X×N＝？」
                        var fixedFactors = factors.Where(f => !f.StartsWith("动态", StringComparison.Ordinal)).ToList();
                        var fixedChain = fixedFactors.Count == 0
                            ? baseExpr : baseExpr + "×" + string.Join("×", fixedFactors);
                        parts.Add($"{AtomPartLabel(atom)}：{fixedChain}×N＝？（基数 {atomCost}，N=发动时实际目标数）");
                    }
                    else if (atom.Type == AtomicEffectType.SummonToken)
                    {
                        // 未绑模板：表行基准可算，模板段待定——基准照列，尾部 ?
                        parts.Add($"{AtomPartLabel(atom)}：{chain}＝{atomCost}＋？");
                    }
                    else
                    {
                        // 模拟/变形：表行锚价 0，最终按变形前后费差补价
                        parts.Add($"{AtomPartLabel(atom)}：？");
                    }
                    continue;
                }
                // 引擎附加费（附加诅咒/祝福分支减半入价）非乘法链——尾注展开，防「公式≠结果」
                //（2026-11-06 载荷效果化：载荷=效果引用时按引用效果锚价取费——HalfOf 双通道同源）
                var b = atom.Branch;
                if (b != null && b.Settle == BranchSettleKind.Engine
                    && (b.EngineKind == BranchEngineKind.CurseOnDraw || b.EngineKind == BranchEngineKind.BlessingOnDraw))
                {
                    float half = CostDerivationService.EngineBranchSurchargeHalfOf(b);
                    if (half > 0f) chain += $"＋附加减半{half:0.#}";
                }
                parts.Add($"{AtomPartLabel(atom)}：{chain}＝{atomCost}");
            }
            // 黑白获得尾注已删（2026-10-28 P1：错边/代价不再产出元素——DeriveElementGrants 退役）
            return (parts.Count == 0 ? "" : "费用：" + string.Join("＋", parts), total, def);
        }
        /// <summary>计费原子遍历（镜像 CostDerivationService.VisitBillableAtoms 主序列口径——
        /// 主干原子；分支 Then 奖励免费不列——分支段另见 BranchCostText。抉择首模式扫描已随
        /// 2026-10-31 P12 抉择退役删除——converter 不再生成 Choice 步）。</summary>
        private static IEnumerable<AtomicEffectInstance> BillableAtomsOf(EffectDefinition def)
        {
            if (def.Steps != null && def.Steps.Count > 0)
            {
                foreach (var step in def.Steps)
                {
                    if (step == null) continue;
                    if (step.Kind == RuntimeStepKind.Atomic && step.Atomic != null)
                        yield return step.Atomic;
                }
            }
            else if (def.Effects != null)
            {
                foreach (var atom in def.Effects)
                    if (atom != null) yield return atom;
            }
        }
        /// <summary>单原子计价 shim：克隆影响计价的全部效果头字段（持续/目标数量/选择模式/
        /// 触发时机/发动速度/逐原子目标制/组合域），Effects 只装该原子——推导值＝该原子在当前参数下的真实贡献。</summary>
        private static EffectDefinition PricingShim(EffectDefinition def, AtomicEffectInstance atom) =>
            new EffectDefinition
            {
                Id = "COST_PART_PREVIEW",
                DisplayName = def.DisplayName,
                ActivationType = def.ActivationType,
                TriggerTiming = def.TriggerTiming,
                BaseSpeed = def.BaseSpeed,             // 速度入价（2026-10-09）：分账与合计同乘
                Duration = def.Duration,
                DurationValue = def.DurationValue,
                SelectionMode = def.SelectionMode,
                TargetCount = def.TargetCount,
                RandomTarget = def.RandomTarget,
                PerAtomTargets = def.PerAtomTargets,   // 逐原子口径（2026-10-09）：分账不回落共享臂
                Effects = new List<AtomicEffectInstance> { atom },
            };
        /// <summary>原子行短标签：中文短名＋数值（有 {value} 模板才带值——同槽卡摘要口径）。</summary>
        private static string AtomPartLabel(AtomicEffectInstance atom)
        {
            var cfg = AtomicEffectTable.GetByType(atom.Type);
            if (cfg == null) return atom.Type.ToString();
            bool hasValue = (cfg.Description ?? "").Contains("{value}");
            return hasValue ? $"{cfg.DisplayName}{atom.Value}" : cfg.DisplayName;
        }
        /// <summary>费用文本化：非零色按序拼「N色」（如 2红1蓝；全零=0）。
        /// 2026-10-12 小数直通：效果级预览按真值显示小数（0.6绿/3.6红——整数不带小数位）；
        /// 卡层费用由 CardCostService 在代价抵扣前逐色向上取整（2026-11-09 定案），不经此口。</summary>
        private static string CostZh(ElementCost cost)
        {
            if (cost == null || cost.IsZero) return "0";
            var parts = new List<string>();
            foreach (var color in cost.NonzeroColors())
                parts.Add($"{cost[color]:0.##}{ColorZh(color)}");
            return string.Join("", parts);
        }
        /// <summary>对战实付文本（2026-10-30 支付进1定案）：费用经支付终点 NormalizeBill
        /// 逐色向上取整后的实际扣费账单（大于 0 也消耗 1）——与引擎实付同单源。</summary>
        private static string PayZh(ElementCost cost)
        {
            var bill = ElementPaymentValidator.NormalizeBill(cost);
            var c = new ElementCost();
            foreach (var kv in bill) c[kv.Key] = kv.Value;
            return CostZh(c);
        }
        /// <summary>光环模式顶栏费用：条目平价（Stage A 明细，AuraPreviewCard 同源——
        /// 2026-10-07 面板 aura-cost 行退役后顶栏独占；2026-10-12 删「费用（光环条目）：」
        /// 冠语——行首直入条目公式；箭头费已入条目价，预览卡携带预选箭头同计）。</summary>
        private string AuraTopCostText()
        {
            var lines = CardCore.CardCostService.Derive(AuraPreviewCard()).Breakdown
                .Where(l => l != null && l.Stage == "A").ToList();
            if (lines.Count == 0) return "";
            var parts = lines.Select(l =>
                $"{l.Label}＝{l.Value:0.#}{(l.Color.HasValue ? ColorZh(l.Color.Value) : "")}");
            return string.Join("；", parts);
        }
        private static string ColorZh(ManaType m) => m switch
        {
            ManaType.Red => "红",
            ManaType.Blue => "蓝",
            ManaType.Green => "绿",
            ManaType.Gray => "灰",
            _ => m.ToString(),
        };
    }
}
