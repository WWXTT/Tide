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
    /// EffectComposerScreen·每原子行绑定：描述与作用域、参数文本、代价锁极性、域展示与 chip、目标数量行（dd-num 动态档）与引用卡行。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 每原子行与卡面 des（2026-10-09 下沉定案） ========================================

        /// <summary>原子表行四参数 des 文本绑定（2026-10-09 定案格式——卡面常显，槽/奖励/光环卡共用；
        /// 行缺失 cfg=null 显「—」）。atom=条目实例（2026-11-06 实例域修复）：作用范围按实例显式
        /// domain 收窄；costGate=true 时作用范围显示代价锁侧（受益方反面——与 dd-domain chip 同源）。
        /// 不传/实例无显式域=行域按极性折叠，主干/奖励/光环行不受影响。</summary>
        private static void BindAtomDes(RectTransform host, AtomicEffectConfig cfg, AtomicEffectEntry atom = null,
            bool costGate = false)
        {
            var des = UiKit.FindDeep(host, "des")?.GetComponent<TMP_Text>();
            if (des == null)
            {
                Debug.LogError("[EffectComposer] 卡面缺 des 参数文本——检查 EffectUI.prefab");
                return;
            }
            des.text = cfg != null ? AtomParamLine(cfg, atom, costGate) : "—";
            UiKit.Size(des, fw: 1f);
        }
        /// <summary>作用范围轴（des 与 dd-domain chip 单源）：效果语境=resolver 轴（实例 domain→
        /// 行 Domain，极性折叠）；代价语境=实例显式 domain 按声明显示，否则按
        /// <see cref="CostLockPolarity"/> 取受益方反面解析（抽牌代价=对方牌库等，2026-11-30 定案）。
        /// count=0 不再钉域（2026-12-02）——全取时轴保留全部 selector，与 chip 展示一致。</summary>
        private static TargetAxis ScopeAxisOf(AtomicEffectConfig cfg, AtomicEffectEntry atom, bool costGate)
        {
            if (!costGate) return EffectDomainResolver.Resolve(cfg, atom).Axis;
            bool instanceDeclared = atom != null && !string.IsNullOrEmpty(atom.domain)
                && TargetAxisRules.TryParseDomain(atom.domain, out _);
            return EffectDomainResolver.Resolve(cfg, atom,
                instanceDeclared ? (float?)null : CostLockPolarity(cfg)).Axis;
        }
        /// <summary>原子表行四参数文本（2026-10-09 定案格式；2026-11-30 阶段2 作用范围单源化；
        /// 2026-12-02 全取不再钉域）：作用范围=<see cref="ScopeAxisOf"/> 轴（实例 domain 折叠显示、
        /// 极性折叠、count=0 全部 selector——与候选/摘要/运行时同口径；实例 domain 不再原样输出）、
        /// 筛选标签=TargetFilter 原文（域内属性筛选）、极性=±1/0、费用基准=ManaList 非零色文本化
        ///（保留小数锚）；空项显「无」。costGate=true 显示代价锁侧（与旧 dd-domain 下拉显示值一致）。</summary>
        private static string AtomParamLine(AtomicEffectConfig cfg, AtomicEffectEntry atom = null, bool costGate = false)
        {
            // 范围光环行（2026-11-07 定案）：**不读 Domain**——作用方向由仪典步 value（RuleAuraScope）
            // 承载（己方/对方/双方），这里直接显示所选范围（resolver 对光环行不产轴，豁免一致）。
            bool auraRow = Enum.TryParse<AtomicEffectType>(cfg?.EnumName ?? "", out var auraType)
                && RuleAuraComponents.IsAuraLike(auraType);
            string scope;
            if (auraRow)
                scope = RuleAuraSystem.RuleAuraScopeZh(atom?.value ?? (int)RuleAuraScope.Both);
            else
            {
                // 作用范围单源（2026-11-30 阶段2；2026-12-02 全取不钉域）：resolver 轴
                //（atom=null 行级显示=行域极性折叠）；轴空（行域非法/legacy）→ 行域原文/「无」。
                var scopeAxis = ScopeAxisOf(cfg, atom, costGate);
                scope = scopeAxis != null ? scopeAxis.Zh
                    : !string.IsNullOrEmpty(cfg?.Domain) ? cfg.Domain : "无";
            }
            string filter = string.IsNullOrEmpty(cfg?.TargetFilter) ? "无" : cfg.TargetFilter;
            float p = UnityEngine.Mathf.Clamp(cfg?.Polarity ?? 0f, -1f, 1f);
            string polarity = p > 0.5f ? "+1" : p < -0.5f ? "−1" : "0";
            var cost = cfg?.ManaList;
            string mana = cost == null || cost.IsZero ? "无"
                : string.Join("", cost.NonzeroColors().Select(c => $"{cost[c]:0.#}{ColorZh(c)}"));
            // 参照域独立行（步4 §2.1：参照/受体各自独立——合成器只读显示，目标下拉只用 Domain）
            string refSeg = !string.IsNullOrEmpty(cfg?.RefDomain)
                ? $" 参照域：{cfg.RefDomain}（{(string.IsNullOrEmpty(cfg.RefPick) ? "Cast" : cfg.RefPick)}）"
                : "";
            return $"作用范围：{scope}{refSeg} 筛选标签：{filter} 极性：{polarity} 费用基准：{mana}";
        }
        /// <summary>代价锁侧极性（2026-11-30 用户定案·单源）：代价原子锁**受益方反面**——
        /// p&gt;0（有益）→ −1（锁对方=资敌，如抽牌代价=对手抽牌）、p&lt;0（有害）→ +1（锁己方=自伤，
        /// 如弃牌代价=自己弃牌）、p=0 → 0。与 CostDerivationService.PayloadCostDomain 的
        /// wantEnemy=p&gt;0 同口径（阈值 0，非 NarrowByPolarity 的 ±0.5 档——代价候选行极性恒 ±1
        /// 无分歧，但判定阈值以本口为准）；ScopeAxisOf/DomainDisplayOf 代价语境经取反极性收窄，验证器共用本口
        ///（public 与 AtomText.Render 同惯例——Editor 验证程序集直调）。</summary>
        public static float CostLockPolarity(AtomicEffectConfig cfg)
        {
            float p = UnityEngine.Mathf.Clamp(cfg?.Polarity ?? 0f, -1f, 1f);
            return p > 0f ? -1f : p < 0f ? 1f : 0f;
        }
        /// <summary>dd-domain 只读展示项（2026-12-02 用户定案：下拉选项→展示 chip）：
        /// 按实际解析（实例 domain→行 Domain、极性折叠、代价锁侧）逐 selector 产一枚域串——
        /// 一段一项，全部并列展示、不可修改（预制体已改为「作用范围：」标签 + Domain 子项）。
        /// 返回顺序=轴 selector 顺序，去重；光环行/非法域=空表（dd-domain 隐藏）。
        /// 授予行（关键词/指示物）不出场地 chip（赋加行对场地空转——与装载告警/运行时闸三面一致）。
        /// 代价语境（2026-11-30 定案，2026-12-02 保持）：实例显式 domain 按声明显示，否则按
        /// <see cref="CostLockPolarity"/> 取受益方反面（抽牌代价=对方牌库、弃牌代价=己方手牌）。
        /// public 与 AtomText.Render 同惯例——Editor 验证程序集直调（作用范围/锁侧断言）。</summary>
        public static List<string> DomainDisplayOf(AtomicEffectConfig cfg, AtomicEffectEntry atom,
            bool grantRow, bool costGate = false)
        {
            var list = new List<string>();
            bool auraRow = Enum.TryParse<AtomicEffectType>(cfg?.EnumName ?? "", out var auraType)
                && RuleAuraComponents.IsAuraLike(auraType);
            if (auraRow) return list; // 光环方向由 RuleAuraScope 承载，dd-domain 隐藏（2026-11-07 定案）
            var axis = ScopeAxisOf(cfg, atom, costGate);
            if (axis == null) return list;
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                var zh = s.Zh;
                if (!list.Contains(zh)) list.Add(zh);
            }
            return list;
        }
        /// <summary>dd-domain chip 渲染（2026-12-02 用户定案；预制体已改为展示容器）：
        /// 克隆预制体烘焙的隐藏模板 Domain（dd-domain 直属子节点）逐项实例化，填 label 文本并按
        /// 文本宽度撑开 chip；先清上一轮克隆（同一行重绑幂等）。不建视觉结构——样式/底色/行高
        /// 全由 Domain 模板携带。</summary>
        private static void RenderDomainChips(RectTransform domNode, List<string> domains)
        {
            var tpl = domNode.Find("Domain") as RectTransform;
            if (tpl == null)
            {
                Debug.LogError("[EffectComposer] dd-domain 缺 Domain 展示模板（按实际解析创建 Domain）——检查 EffectUI.prefab");
                return;
            }
            // 清上一轮克隆（Destroy 延迟到帧末，先失活防布局残留）
            for (int i = domNode.childCount - 1; i >= 0; i--)
            {
                var child = domNode.GetChild(i);
                if (child.name != "domain-chip") continue;
                child.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
            foreach (var d in domains)
            {
                var go = UnityEngine.Object.Instantiate(tpl.gameObject, domNode, false);
                go.name = "domain-chip";
                go.SetActive(true);
                var chip = (RectTransform)go.transform;
                var label = UiKit.FindDeep(chip, "label")?.GetComponent<TMP_Text>();
                if (label != null)
                {
                    label.text = d;
                    float w = Mathf.Max(100f, label.GetPreferredValues(d).x + 18f);
                    chip.sizeDelta = new Vector2(w, chip.sizeDelta.y);
                }
                var img = go.GetComponent<Image>();
                if (img != null)
                    UiKit.Described(img, $"作用范围：{d}——按表行/实例 Domain 与极性解析的实际作用域，只读；"
                                       + "要改域请改卡/效果数据（本界面不再提供域下拉）。");
            }
        }
        /// <summary>数量档判定用有效轴（2026-11-30 阶段2 单源化；2026-12-02 全取不钉域）：resolver 轴
        ///（实例域→行域、极性折叠——与显示/运行时候选同源）；全域只看区域（战场/手牌 vs 牌库/墓地/
        /// 除外区/元素池），侧别收窄不改区域。</summary>
        private static TargetAxis CountAxisOf(AtomicEffectConfig cfg, AtomicEffectEntry atom)
            => EffectDomainResolver.Resolve(cfg, atom).Axis;
        /// <summary>每原子目标行（placeholder：dd-num 目标数量 1/2/3 + rand 随机目标 Toggle——2026-10-09
        /// 数量/随机下沉每原子；2026-10-20 增 dd-select 目标选择方式=预选/结算期）：写 atom.count/atom.rand
        /// /atom.defer（未声明=首档占位/显 off 不写回——回落效果级）；
        /// 零域原子（引擎主干/条件行）无目标可选，整行隐藏。槽卡与奖励卡共用。
        /// 2026-10-09 自由分支定案两钉：①隐蔽域强制随机——表行**原生** TargetKinds 含 对方手牌/对方牌库
        ///（隐蔽信息不可指定，随机必须开启不可改；己方牌库可自查不入列；指示物授予注入的 {1..8} 全域
        /// 不参与判定——单位指示物仍可手指定；已展示卡运行时经预选透传点名）；②pinCountOne——
        /// 费用减少指示物奖励数量钉 1（分支奖励计价=REWARD_SHIM TargetCount=1，数量本不改价——钉 1 使
        /// UI=计价=行为）。
        /// 2026-11-14 动态数量（用户定案）：dd-num 在 1/2/3/全部 之外增「动态」档——仅**主干原子**
        /// 开放（allowDynamic=true 由槽位传入；奖励/代价原子不收）；动态=任意数量目标窗（1..候选数），
        /// 费用=基准×实际目标数（不享数量档减免）。选中时若效果还是自动，自动切「主动」并提示
        /// （动态必须发动时计费；结界/光环/引擎钉档拒绝）。allowDynamic=false 不出现该档。
        /// 2026-11-29 代价门数量收口（用户定案）：代价原子推导价必须 ≤CostDiscountCap(3)——代价=消灭
        /// 目标数量恒 1（单原子价 3 已是上限，多目标无价差）；造成伤害的数值上限 3 在参数编辑器收口
        /// （见 BindRewardValueInput，EffectComposerScreen.RewardSlot.cs）。
        /// 2026-11-30 代价门锁侧收口（用户定案）：① 作用范围按代价锁侧=受益方反面解析（ScopeAxisOf
        /// costGate 语境·单源 CostLockPolarity；dd-domain 只读 chip 展示锁定侧）；② 目标域含牌库 →
        /// 数量恒 1（隐藏区不可逐张指定）。
        /// 2026-12-02 用户定案：dd-domain 从下拉改为只读展示——按实际解析逐 selector 克隆 Domain chip，
        /// 不再写 atom.domain、不再提供域换选；全取（count=0）也不再钉域（见 AllowsAllTarget）。
        /// 2026-12-13 结构重排（行为零漂移）：本方法只留行骨架（找行/有效域/隐蔽域·钉 1·代价禁整体档
        /// 归一 + 开放面判定），分区下沉——数量下拉=<see cref="BindTargetCountDropdown"/>（写回
        /// <see cref="OnTargetCountPicked"/>）、域 chip=<see cref="BindTargetDomainChips"/>、随机=
        /// <see cref="BindTargetRandomToggle"/>、选择方式=<see cref="BindTargetDeferDropdown"/>、全取/动态
        /// 联动=<see cref="SyncTargetCountDependents"/>（原局部函数 BindCountCore/SyncWholeDependents 转正）。</summary>
        private void BindAtomTargetRow(RectTransform host, AtomicEffectEntry atom, Action refresh,
            bool pinCountOne = false, bool costGate = false, bool allowDynamic = false)
        {
            var row = UiKit.FindDeep(host, "placeholder");
            if (row == null)
            {
                Debug.LogError("[EffectComposer] atom-card 缺 placeholder 行（目标数量/随机目标）——检查 EffectUI.prefab");
                return;
            }
            var cfg = AtomicEffectTable.GetByHashId(atom?.refId);
            var resolvedDomain = atom != null ? EffectDomainResolver.Resolve(cfg, atom) : null;
            bool hasDomain = resolvedDomain != null && !EffectDomainResolver.IsEmpty(resolvedDomain.Axis);
            row.gameObject.SetActive(hasDomain);
            if (!hasDomain) return;

            var domainAxis = resolvedDomain.Axis;
            bool hiddenDomain = EffectDomainResolver.AllHiddenZone(domainAxis);
            if (hiddenDomain) atom.rand = 1;
            if (pinCountOne) atom.count = 1;
            // 代价禁整体档（A2 定案 2026-11-05 · 2026-11-06 创作期补闸）：count=0 只允许单目标多选——
            // 与转换器 ConvertPayloadForDisplay 硬拒同口径，此前 UI 四档可选、保存后装载期才被剔。
            if (costGate && atom.count == 0)
            {
                Debug.LogWarning($"[EffectComposer] 代价原子 {cfg.EnumName}（{atom.refId}）不可开「全部」档"
                               + "（代价只允许单目标多选——A2 定案）——数量已收为 1");
                atom.count = 1;
            }

            // 「全部」档开放面（2026-12-02 用户定案：全取=全部列出的 Domain）：域含至少一个面积
            // selector（战场/手牌/墓地/除外区/元素池）且**不含牌库 selector** 即允许 1/2/3/全部；
            // 角色 selector 不阻断且纳入全取（旧「执行期剔角色实体」退役——不希望命中的旧卡
            // 由数据拆原子修正）；牌库 selector 直接阻断（整库全取超模，拆原子表达）。
            // 见 TargetAxisRules.AllowsAllTarget。指示物/关键词/一般效果同口径。
            var mounts = MountKindExtensions.ParseCsv(cfg.MountKinds);
            bool isKeywordRow = mounts.Contains(MountKind.Keyword);
            bool isCounterRow = !isKeywordRow && mounts.Contains(MountKind.Counter);
            bool grantRow = isKeywordRow || isCounterRow;
            // 动态数量开放面（2026-11-14）：主干原子（槽位 allowDynamic）+ 非召唤行
            //（召唤数量由 derivative 行的 value 输入承载——不是 target count 档）。无域行不显示本面板，无需行标拦全取。
            // 是否「主动效果」不在选项面拦——选中动态时若效果还是自动，自动切主动并提示
            //（动态数量必须发动时计费；结界宿主的宿主形状闸仍会拒绝）。
            bool summonRow = cfg.EnumName == nameof(AtomicEffectType.SummonToken);
            bool dynamicAllowed = allowDynamic && !summonRow
                                  && !IsAuraMode(_mode) // 光环载体入场即生效，无发动时计费
                                  && !hiddenDomain // 隐蔽域强制随机，不能手动选数量
                                  && !pinCountOne && !costGate;
            // 目标数量按名取 dd-num（行内现有多枚下拉：dd-num/dd-select——不再靠「首个下拉」隐式命中）
            var ddNumNode = UiKit.FindDeep(row, "dd-num");
            if (ddNumNode == null)
                Debug.LogError("[EffectComposer] placeholder 行缺 dd-num 下拉（目标数量不可编）——检查 EffectUI.prefab");

            // 数量域闸 + 档位表 + dd-num 绑定（数量域闸说明见 BindTargetCountDropdown）
            var ddCount = BindTargetCountDropdown(atom, cfg, host, ddNumNode, pinCountOne, costGate, dynamicAllowed, refresh);

            BindTargetDomainChips(row, cfg, atom, grantRow, costGate);

            var tg = BindTargetRandomToggle(row, atom, hiddenDomain, refresh);

            var ddDefer = BindTargetDeferDropdown(row, atom, hiddenDomain, refresh);
            if (tg != null && ddDefer != null)
                tg.onValueChanged.AddListener(on => ddDefer.interactable = !hiddenDomain && !on);

            // 「全部」档联动（P2-1）：count=0=域内全取——随机（全取无抽取语境）与结算期选择
            //（全取不弹选）双双禁用；切回 1/2/3 恢复。联动体=SyncTargetCountDependents（tg/ddDefer
            // 以参数传入）；dd-num 的档位联动经下拉第二监听挂接（首监听=BindTierDropdown 的写回，
            // 顺序保证同步于写后）。
            SyncTargetCountDependents(atom, tg, ddDefer, hiddenDomain); // 存量 count=0 初次绑定即生效
            if (ddCount != null) ddCount.onValueChanged.AddListener(_ => SyncTargetCountDependents(atom, tg, ddDefer, hiddenDomain));
        }
        /// <summary>每原子目标数量下拉（dd-num）——BindAtomTargetRow 的数量域闸段（2026-12-13 结构重排
        /// 抽出，行为零漂移）：按有效轴归一非法档位（全取/多选/动态）→ 刷新 des → 代价门消灭/牌库域
        /// 锁 1 → 产档位表并绑定。返回下拉（prefab 缺 dd-num=null）；档位写回见
        /// <see cref="OnTargetCountPicked"/>。</summary>
        private TMP_Dropdown BindTargetCountDropdown(AtomicEffectEntry atom, AtomicEffectConfig cfg, RectTransform host,
            RectTransform ddNumNode, bool pinCountOne, bool costGate, bool dynamicAllowed, Action refresh)
        {
            // 数量域闸（2026-11-07 定案；2026-12-02 全取=全部 Domain）：有效域=实例域→行域；
            // 全取只看是否含面积 selector 且不含牌库（AllowsAllTarget）；Self 域 2/3 收 1。
            // 全取不再钉域——count=0 的轴保留全部 selector，des/chip 与执行同口径。
            TMP_Dropdown ddCount = null;
            var countAxis = CountAxisOf(cfg, atom);
            bool allowsAll = TargetAxisRules.AllowsAllTarget(countAxis);
            bool allowsMulti = countAxis != null && countAxis.Selectors.Any(s =>
                s != null && s.Region != TargetRegion.Self
                && !TargetRegionRules.IsCharacter(s.Region)); // 角色域只 1（2026-11-07 定案）
            if (!allowsAll && atom.count == 0)
            {
                Debug.LogWarning($"[EffectComposer] 原子 {cfg.EnumName}（{atom.refId}）不可开「全部」档"
                               + "（全取需至少一个战场/手牌/墓地/除外区/元素池 selector，且不得含牌库 selector"
                               + "——2026-12-02 定案）：数量已收为 1");
                atom.count = 1;
            }
            if (!allowsMulti && (atom.count == 2 || atom.count == 3))
            {
                Debug.LogWarning($"[EffectComposer] 原子 {cfg.EnumName}（{atom.refId}）域仅 Self——目标数量已收为 1");
                atom.count = 1;
            }
            if (atom.count == AtomicEffectInstance.DynamicTargetCount && (!allowsMulti || !dynamicAllowed))
            {
                Debug.LogWarning($"[EffectComposer] 原子 {cfg.EnumName}（{atom.refId}）不可用动态数量"
                               + "（仅主动效果主干/非召唤/可多选域）——数量已收为 1");
                atom.count = 1;
            }
            // 2026-12-02：全取不再钉域（CountAxisOf/AtomParamLine 消费 resolver 全轴），
            // **不写回 atom.domain**；此处只随绑定刷新 des 显示（代价语境传 costGate 显示锁侧）。
            BindAtomDes(host, cfg, atom, costGate);
            // 代价门·消灭（2026-11-29 用户定案）：代价=消灭只能 1 个目标——单原子价 3 已是减免
            // 上限（CostDiscountCap），多目标（两具己方单位）换同样 3 点减免既无价差也无意义；
            // 载入的 count>1 旧数据在此归一（与显示/保存同口径）。
            bool devourCost = costGate && cfg != null
                && cfg.EnumName == nameof(AtomicEffectType.Devour);
            if (devourCost && atom.count != 1)
            {
                Debug.LogWarning($"[EffectComposer] 代价=消灭（{atom.refId}）只允许 1 个目标"
                               + "（单原子价 3=减免上限）——数量已收为 1");
                atom.count = 1;
            }
            // 代价门·牌库域（2026-11-30 用户定案）：目标域含牌库 → 数量恒 1——牌库是隐藏区
            // 不可逐张指定，多目标档无意义（如抽牌代价=对手抽 1 张）。载入 count>1 旧数据归一；
            // 判定按有效轴区域（CountAxisOf：实例域→行域），侧别收窄不改区域、与域归一顺序无关。
            bool deckCost = costGate && cfg != null
                && CountAxisOf(cfg, atom)?.Selectors.Any(s =>
                       s != null && TargetRegionRules.ZoneOf(s.Region) == Zone.Deck) == true;
            if (deckCost && atom.count != 1)
            {
                Debug.LogWarning($"[EffectComposer] 代价原子 {cfg.EnumName}（{atom.refId}）目标域含牌库"
                               + "（隐藏区不可逐张指定——2026-11-30 定案）——数量已收为 1");
                atom.count = 1;
            }
            int[] tiers = devourCost ? new[] { 1 } // 代价=消灭：目标数量恒 1（2026-11-29 定案）
                : deckCost ? new[] { 1 } // 代价=牌库域：目标数量恒 1（2026-11-30 定案）
                : costGate ? new[] { 1, 2, 3 } // 代价门恒 1/2/3（禁整体档——A2 定案，创作期即拦）
                : pinCountOne ? new[] { 1 }
                : allowsAll ? (dynamicAllowed ? new[] { 1, 2, 3, 0, AtomicEffectInstance.DynamicTargetCount } : CountTiers)
                : allowsMulti ? (dynamicAllowed ? new[] { 1, 2, 3, AtomicEffectInstance.DynamicTargetCount } : new[] { 1, 2, 3 })
                : new[] { 1 };
            ddCount = BindTierDropdown(ddNumNode, tiers, atom.count,
                v => OnTargetCountPicked(v, atom, cfg, host, costGate, tiers, ddCount, refresh),
                "目标数量：这个原子发动时选取几个目标——点选项看各档说明。"
                + "「动态」=发动时自由选目标数，费用按基准×实际目标数收（不享数量档减免，仅主动效果开放）。",
                labelOf: v => v == AtomicEffectInstance.DynamicTargetCount ? "动态"
                            : v == 0 ? "全部" : v.ToString(),
                optionDesc: v => v switch
                {
                    AtomicEffectInstance.DynamicTargetCount =>
                        "动态数量：发动时弹窗自由选 1~候选数个目标，选几个就收几份基础费（1:1，不享数量档减免）；仅主动效果（法术/主动技能）可用。",
                    0 => "域内全取：不弹窗，取全部列出的 Domain（面积域+角色；牌库域不可全取；费用 3 倍）。",
                    1 => "发动时弹窗由你选 1 个目标（基础价）。",
                    2 => "弹窗由你选 2 个目标（费用 1.5 倍）。",
                    _ => "弹窗由你选 3 个目标（费用 2 倍）。",
                });
            if (ddCount != null)
                ddCount.interactable = allowsMulti && !pinCountOne && !devourCost && !deckCost; // 可改=非 Self 域可多选；钉 1/锁域/代价消灭/代价牌库域=不可改
            return ddCount;
        }
        /// <summary>目标数量下拉写回（dd-num 档位 onValueChanged；2026-12-13 自 BindAtomTargetRow 抽出，
        /// 行为零漂移）：写 atom.count；动态档清随机/结算期并把效果切「主动」（宿主/引擎/光环钉档不可切
        /// 则拒绝并回 1）；全取档原地刷新 des；随后刷新摘要/计价。ddCount 以闭包传入——回调触发时
        /// 才取值（与原先捕获局部变量的时序一致）。</summary>
        private void OnTargetCountPicked(int v, AtomicEffectEntry atom, AtomicEffectConfig cfg, RectTransform host,
            bool costGate, int[] tiers, TMP_Dropdown ddCount, Action refresh)
        {
            atom.count = v;
            if (v == AtomicEffectInstance.DynamicTargetCount)
            {
                // 动态数量=声明期选目标再计费：随机/结算期选择均冲突（转换器同口径归一）
                atom.rand = 0;
                atom.defer = 0;
                // 动态数量只在主动效果成立（费用发动时现付）：非主动（自动/强制）选中即自动切主动
                if (_graph?.header != null
                    && _graph.header.ActivationType != (int)EffectActivationType.Voluntary)
                {
                    var actPin = EngineActivationPin(); // 引擎主干钉档：自动钉死的行不可切主动
                    if (IsAuraMode(_mode)
                        || (actPin != null && actPin.Value != EffectActivationType.Voluntary))
                    {
                        ShowToast("该效果不能改为主动（宿主/引擎/光环形态）——动态数量不可用（已保持 1 个目标）");
                        atom.count = 1;
                        if (ddCount != null)
                        {
                            ddCount.SetValueWithoutNotify(Mathf.Max(0, Array.IndexOf(tiers, 1)));
                            ddCount.RefreshShownValue();
                        }
                    }
                    else
                    {
                        _graph.header.ActivationType = (int)EffectActivationType.Voluntary;
                        _activationDropdown?.SetIndex(
                            ActivationIndex((int)EffectActivationType.Voluntary));
                        SyncActivationVisibility();
                        ShowToast("动态数量需发动时计费——已把效果发动方式切换为「主动」");
                    }
                    refresh?.Invoke();
                    return;
                }
            }
            // 2026-12-02：全取不再钉域/不再同步域下拉（chip 只读，轴不随 count 变）；
            // 数量档只影响计价/摘要与 des 的「全部」措辞。
            if (v == 0) BindAtomDes(host, cfg, atom, costGate);
            refresh?.Invoke(); // 数量影响计价/摘要——随改随刷
        }
        /// <summary>作用范围 dd-domain 只读展示（2026-12-02 用户定案，下拉选项→展示 chip）。解析单源=
        /// DomainDisplayOf（实例 domain→行 Domain、极性折叠、代价锁侧）；逐 selector 克隆预制体 Domain
        /// 子项，一段一枚，不可修改。空 Domain 行由 hasDomain 整行隐藏；光环行不产域（dd-domain 隐藏，
        /// 方向由 RuleAuraScope 承载）。</summary>
        private static void BindTargetDomainChips(RectTransform row, AtomicEffectConfig cfg, AtomicEffectEntry atom,
            bool grantRow, bool costGate)
        {
            var domNode = UiKit.FindDeep(row, "dd-domain");
            if (domNode == null)
                Debug.LogWarning("[EffectComposer] placeholder 行缺 dd-domain 展示容器（作用范围不可见）——检查 EffectUI.prefab");
            else
            {
                var domChips = DomainDisplayOf(cfg, atom, grantRow, costGate);
                domNode.gameObject.SetActive(domChips.Count > 0);
                if (domChips.Count > 0) RenderDomainChips(domNode, domChips);
            }
        }
        /// <summary>随机目标 Toggle（rand）：隐蔽域强制随机=锁定不可改（hiddenDomain 的 atom.rand=1 归一
        /// 在 BindAtomTargetRow 开头）；写回 atom.rand 后刷新摘要/计价。返回 Toggle（prefab 缺节点=null）。</summary>
        private static Toggle BindTargetRandomToggle(RectTransform row, AtomicEffectEntry atom, bool hiddenDomain, Action refresh)
        {
            var tgNode = UiKit.FindDeep(row, "rand");
            var tg = tgNode != null
                ? tgNode.GetComponent<Toggle>() ?? tgNode.GetComponentInChildren<Toggle>(true)
                : null;
            if (tg == null) Debug.LogError("[EffectComposer] placeholder 行缺 rand Toggle——随机目标不可编；检查 EffectUI.prefab");
            else
            {
                tg.SetIsOnWithoutNotify(atom.rand == 1);
                tg.onValueChanged.RemoveAllListeners();
                if (hiddenDomain) tg.interactable = false; // 隐蔽域：随机必须开启，不可修改
                else tg.onValueChanged.AddListener(on =>
                {
                    atom.rand = on ? 1 : 0; // 随机=正交标志——不弹窗从完整候选域抽取（潜行挡不住）
                    refresh?.Invoke();
                });
                UiKit.Described(tg,
                    "目标随机：开启后这个原子不再弹窗选目标，改为在其作用范围内随机抽取（潜行挡不住随机）。");
            }
            return tg;
        }
        /// <summary>目标选择方式下拉 dd-select（2026-10-20 用户定案）：预选=发动前声明期选（默认·可取消
        /// 撤销发动）/结算期=效果处理时选（必须选不可取消，类自动效果）。prefab 静态下拉（槽/奖励两模板
        /// placeholder 行各一枚；dd-num=目标数量是独立有效参数不可挪用）；与随机正交——随机开启=无弹选
        /// 语境，本下拉禁用。返回下拉（prefab 缺节点=null）。</summary>
        private static TMP_Dropdown BindTargetDeferDropdown(RectTransform row, AtomicEffectEntry atom, bool hiddenDomain,
            Action refresh)
        {
            TMP_Dropdown ddDefer = null;
            var deferNode = UiKit.FindDeep(row, "dd-select");
            if (deferNode == null)
                Debug.LogError("[EffectComposer] placeholder 行缺 dd-select 下拉（预选/结算期不可编）——检查 EffectUI.prefab");
            else
            {
                ddDefer = BindTierDropdown(deferNode, new[] { 0, 1 }, atom.defer,
                    v =>
                    {
                        atom.defer = v;
                        refresh?.Invoke();
                    },
                    "目标选择：预选=发动前先选好目标，选择时可取消=撤销本次发动（默认）；结算期=扣费后效果处理时才选，必须选不可取消。",
                    labelOf: v => v == 0 ? "预选" : "结算期",
                    optionDesc: v => v == 0
                        ? "预选（默认）：发动宣言前先选目标——发动区就位→选目标（可取消撤销）→连锁检测→扣费。"
                        : "结算期：效果处理时才选目标——类似自动效果必须选、不可取消（费已付卡已承诺）。");
                if (ddDefer != null) ddDefer.interactable = !hiddenDomain && atom.rand != 1;
            }
            return ddDefer;
        }
        /// <summary>「全部」/动态档联动（P2-1；2026-12-13 自 BindAtomTargetRow 局部函数转正，行为零漂移）：
        /// count=0=域内全取、动态=任意数量窗——随机（全取无抽取语境）与结算期选择（全取不弹选）双双
        /// 禁用并清零 rand/defer，切回 1/2/3 恢复。初次绑定调一次（存量 count=0 即生效），此后挂在
        /// dd-num 的第二监听（首监听=BindTierDropdown 的写回，顺序保证同步于写后）。</summary>
        private static void SyncTargetCountDependents(AtomicEffectEntry atom, Toggle tg, TMP_Dropdown ddDefer, bool hiddenDomain)
        {
            bool whole = atom.count == 0;
            bool dynamic = atom.count == AtomicEffectInstance.DynamicTargetCount;
            if ((whole || dynamic) && atom.rand == 1)
            {
                atom.rand = 0;
                if (tg != null) tg.SetIsOnWithoutNotify(false);
            }
            if (dynamic && atom.defer != 0)
            {
                atom.defer = 0;
                if (ddDefer != null)
                {
                    ddDefer.SetValueWithoutNotify(0);
                    ddDefer.RefreshShownValue();
                }
            }
            if (tg != null && !hiddenDomain) tg.interactable = !whole && !dynamic;
            if (ddDefer != null) ddDefer.interactable = !hiddenDomain && atom.rand != 1 && !whole && !dynamic;
        }
        /// <summary>每原子引用卡行（derivative）——按原子表「参数」列分流：
        /// CardRef（召唤衍生物）＝「选择卡牌」控件（点按开搜索+列表弹层，生物/结界模板
        /// ——2026-11-18 放宽），选中写卡 ID 进 str、已选显卡名缩略；
        /// CardRef 的变形/模拟（2026-10-30 定案·2026-11-08 落地）＝行隐藏——引用卡与发动时机
        /// 都在卡牌合成界面设置（本屏动态主干提示已注明），效果组合期不填；
        /// EffectRef（2026-11-06 附加诅咒/祝福载荷效果化）＝「选择载荷效果」控件（点按开效果库弹层
        /// ——只列主动效果且极性匹配引擎行的组合效果，资格单源 EffectEligibility.CursePayloadRejectReason），
        /// 选中写效果 id 进 str；
        /// CardName/Dimension（检索/强夺/窃取/筛选展示/预言两行——押注行 2026-11-02 同收紧类别档）
        /// ＝战斗期弹窗接管（本行隐藏；旧预置 str 保留兼容＝战斗弹窗默认值，不再在此输入）。
        /// 召唤衍生物：数量走 atom.value 输入——并列位任意正整数（2026-11-18 定案）；
        /// **奖励位（inRewardSlot，2026-11-20 定案）数量恒 1**——只读展示、不可改（要多个请放并列位），
        /// 模板仍只在卡组合界面设置。槽卡与奖励卡共用本行（MakeAtomCard 传 false / MakeRewardSlot 传 true）。</summary>
        private void BindAtomDerivativeRow(RectTransform host, AtomicEffectEntry atom, bool inRewardSlot = false)
        {
            var row = UiKit.FindDeep(host, "derivative");
            if (row == null)
            {
                Debug.LogError("[EffectComposer] atom-card 缺 derivative 行（引用卡ID/召唤数量）——检查 EffectUI.prefab");
                return;
            }
            bool isSummon = IsSummonTokenEntry(atom);
            var cfg = AtomicEffectTable.GetByHashId(atom?.refId);
            bool isCardRef = cfg != null && cfg.Param == AtomicParamKind.CardRef;
            bool isEffectRef = cfg != null && cfg.Param == AtomicParamKind.EffectRef;
            bool isDeclareStr = IsDeclarationStrEntry(atom);
            // 变形/模拟/召唤衍生物（2026-11-18）：引用卡在卡牌合成界面选择——本屏只保留召唤数量；
            // CardRef 行中召唤不再显示选卡控件（避免效果组合期指定召唤对象）。
            bool refInCardComposer = IsGrantMorphEntry(atom) || IsImitateEntry(atom) || isSummon;

            if (isCardRef && !refInCardComposer)
            {
                row.gameObject.SetActive(true);
                BindCardRefField(row, atom, isSummon);
            }
            else if (isSummon)
            {
                // 召唤数量=value——并列位任意正整数（2026-11-18 用户定案）；奖励位恒 1（2026-11-20 定案）；
                // 1/2/3 档是 target count，不混用。引用模板由卡组合界面「设置衍生物」选定，本屏不显示选卡控件。
                row.gameObject.SetActive(true);
                BindSummonQuantityField(row, atom, inRewardSlot);
            }
            else if (isEffectRef)
            {
                // 2026-11-10：诅咒/祝福载荷效果改由奖励槽「载荷效果」行承载（原子+效果双通道同区）；
                // 主原子卡的旧 EffectRef 输入行隐藏，避免两套入口。
                row.gameObject.SetActive(false);
            }
            else
            {
                // CardName/Dimension 行（2026-10-31 阶段C）：合成器停用输入——战斗结算期弹窗
                //（卡名文本窗/维度选择窗）；旧 str 只作默认值保留。非参数行照旧隐藏。
                row.gameObject.SetActive(false);
            }

            // 召唤数量改由 InputField 输入 value（任意正整数）；1/2/3 下拉是 target count，不用于召唤。
            var numNode = UiKit.FindDeep(row, "num");
            if (numNode != null) numNode.gameObject.SetActive(false);
            if (isCardRef && !isSummon) atom.value = 1; // 变形/模拟恒 1（原口径）
        }
        /// <summary>只读输入位点按接线（2026-11-08 修复）：InputField 节点已挂 TMP_InputField
        ///（Selectable 子类），Button 同为 Selectable——DisallowMultipleComponent 令
        /// AddComponent&lt;Button&gt; 被引擎拒收并返回 null（曾致「Can't add 'Button' to InputField」
        /// 后紧跟 NRE）。改挂 EventTrigger（普通 MonoBehaviour 无 Selectable 冲突）承载点按；
        /// interactable=false 不影响其触发（不走 Selectable 状态机）。重绑先清旧 PointerClick
        /// 条目（等价原 RemoveAllListeners）。</summary>
        private static void BindInputFieldTap(TMP_InputField field, Action onTap)
        {
            var trig = field.gameObject.GetComponent<EventTrigger>();
            if (trig == null) trig = field.gameObject.AddComponent<EventTrigger>();
            trig.triggers ??= new List<EventTrigger.Entry>();
            trig.triggers.RemoveAll(e => e != null && e.eventID == EventTriggerType.PointerClick);
            var entry = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
            entry.callback.AddListener(_ => onTap());
            trig.triggers.Add(entry);
        }
    }
}
