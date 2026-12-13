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
    /// 效果合成界面（2026-10-01 预制体化：静态层级来自 Assets/Art/Prefab/EffectUI.prefab，
    /// Build 深度按名绑定+闭包接线；槽位区/原子库/效果表/光环面板运行时重建。
    /// 交互/文案/校验语义与历史 UITK 版对齐（修订史见 tag uitk-ui-final 版头注释）；
        /// 2026-10-02 起 uGUI-native：排版按 25645c0^ 的 EffectComposer.uxml/Common.uss 历史稿还原，
        /// 左=编辑栏（模式条+槽位区）/ 右=展示区（原子库 / 效果表双模式）+ 筛选。
        /// 2026-10-05 设置盒/数值区 prefab 静态化（tpl-slot 模板克隆）；2026-10-09 设置盒拆除：
        /// 发动参数=activate-bar 静态组（发动速度组 2026-10-15 退役删除——恒 0 不可改，速度语义
        /// 移交法术提速份额/引擎光环），作用范围/目标数量/目标随机随逐原子目标制下沉每原子卡面行
        ///（header.TargetKinds 恒空——各原子按自身表域独立解析）；选择模式/持续档/落区收口不再手编。
        /// 2026-10-07 持续行预制体化：atom-card/reward-slot 烘焙 aura-duration 行（「持续时间」+三档下拉），
        /// 仅赋予类（关键词/指示物原子）显示；代码生成 dd-dur 与光环槽持续回合数行退役。
        /// 2026-10-07 光环条目迁入槽下作卡（aura-entry-card——克隆 atom-card，编辑走卡内 editor）；
        /// 条目列表区就地编辑与面板 aura-cost 费用预览退役（费用顶栏同源独占）。
        /// 2026-10-07 兜底构建全退（全屏统一）：缺节点只 LogError 不代码创建（槽/奖励区/条目卡/
        /// row 模板/描述条；guide-frame 自 2026-12-09 起为例外——提示描边改运行时动态添加，见 Save.cs GuideFrame）；
        /// 复合检索退役（BindDropdown 单名 TMP、BindableButton 单名、
        /// row 模板单名、FillRowParts 按名不按位、费用/计数不再父级回退）。
        /// 2026-10-08 右栏行定案不显示名字：FillRowParts 只填 meta 单列（name 节点绑定与 title 形参退役）。
    /// 2026-10-23 五分类定案：并列/自由分支/有限分支/连接光环/规则光环 五形态（ComposeMode 五值）——
    /// 分支两形态从并列槽级载荷升为独立形态（并列回归纯两原子）；有限分支门槛卡=克隆 aura-card 点选
    ///（dd-trunk 下拉路径退役删除）；产出条件不再提供新建入口（历史 settle=2 载入只读展示）；
    /// 光环拆连接（箭头+条目）/范围（仪典步）两面，aura 判定统一走 IsAuraMode。
    /// 2026-10-23 布局对齐卡组 v2（EffectUI.prefab 同批手术）：左900/右950、面板 Rounded8+1px 边框、
    /// 形态 chips 独立行（14号/间距8/标签「形态」）、右栏行模板化 44 高双行（费用26+名称14+标签12+
    /// 操作钮，次行描述小字）、顶栏费用=徽标+一行摘要（明细悬浮进描述条——desc-strip 单行滚动）、
    /// 空槽常驻「从右侧选原子填入」占位。
    /// 2026-10-05 两槽定案：形态只余 并列（两槽）/光环——自由分支·事件引擎、有限分支·产出条件
    /// 折叠进并列形态的槽级 atomic.branch 载荷（结算方式下拉+条件/引擎参数+Then 奖励槽）；
    /// 2026-10-09 并列/分支互斥：分支编辑区仅第一槽——任一分支已开则第二槽隐藏、第二槽有原子则分支区隐藏。
    /// 核心定案：槽位选中制（右侧点击=替换选中槽）；组合形态由 InferMode 推断防互串；
    /// 校验实时化（区域闪烁红框+保存禁用）；属性描述选中才出现（描述条）；
    /// 光环=箭头+条目随效果合成（挂卡并集，效果层只预选不计箭头费）；
    /// 代价栏已上移卡组合层（错边原子在卡编辑界面填装）。
    ///
    /// 文件布局（2026-12-13 结构重排，行为零漂移——按职责拆分部，各文件头部有职责说明）：
    /// 本文件=形态推断 + 编辑状态字段 + UI 引用 + 时机/数量档等查表｜.CostRules 代价/减费规则｜.RuleAuras 规则级光环｜
    /// .Build 构建与生命周期｜.Activation 发动方式｜.Slots 槽位列表｜.SlotTemplates 槽位卡模板｜.AtomRows 每原子行绑定｜
    /// .RefPickers 引用选择控件｜.EngineLock 引擎头锁｜.AtomEditor 槽内编辑操作｜.BranchTrunk 门槛/有限分支主干｜
    /// .RewardSlot 奖励槽｜.RewardRules 分支奖励规则｜.Aura 光环面板｜.CostText 费用与命名文案｜.LibraryActions 效果库操作｜
    /// .Library 右栏列表入口/装载｜.LibraryTable 右栏表｜.AuraLibrary 光环库｜.QuickAdd 快捷添加｜.Save 保存与校验｜.Graph 图数据转换。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 组合形态 ========================================

        /// <summary>组合形态（2026-10-23 五分类定案）：并列（两原子）/ 自由分支（引擎主干+Then 奖励）/
        /// 有限分支（普通原子+局面门槛+Then 奖励）/ 连接光环（箭头+条目）/ 规则光环（仪典步）。
        /// 前三类共享槽级 branch 载荷（settle=Engine/Gate/Outcome），后两类共享光环面板。</summary>
        public enum ComposeMode { Parallel, FreeBranch, LimitedBranch, LinkAura, RangeAura }
        /// <summary>光环双形态统一判定（连接∪范围）——本屏显隐与 CardComposerScreen 五处调用共用。</summary>
        public static bool IsAuraMode(ComposeMode mode)
            => mode == ComposeMode.LinkAura || mode == ComposeMode.RangeAura;
        /// <summary>右栏双模式：原子库（点击装配）/ 效果表（点击载入编辑）。</summary>
        private enum RightMode { Atoms, Effects }
        /// <summary>由数据推断组合形态（2026-10-23 五分类，先光环后分支）：
        /// ①箭头/增益·关键词条目→连接光环；②仪典步或属性降低条目（2026-10-30 入范围光环）→范围光环；
        /// ③首原子引擎主干行→自由分支（模拟/变形 2026-11-08 退役出组合——挂「系统」位整库隐藏，
        /// 引用卡绑定走卡牌组合界面）；
        /// ④首原子 Gate/历史 Outcome 载荷→有限分支（产出条件不再新建，载入只读保留）；
        /// ⑤非引擎行挂引擎载荷→并列单行只读（2026-10-26 定案：五分类前旧形状——现值=关键词获得
        /// 「自由分支·拼抢→奖励」三条；自由分支主干已收窄为引擎行，此形状入自由分支必报
        /// 「主干必须是引擎行」——改按并列单行展示不报错，载荷不拆（摘要照显奖励段，保存原样往返））；
        /// ⑥其余→并列。条目归属（2026-10-30）：负属性条目=范围光环数据、其余=连接光环——
        /// 单槽整组替换制下新数据不混合；混合旧档以连接内容优先。</summary>
        public static ComposeMode InferMode(EffectGraphData g)
        {
            if (g?.header == null) return ComposeMode.Parallel;
            bool hasFieldStat = g.header.LinkAuras != null && g.header.LinkAuras.Any(
                a => a != null && !string.IsNullOrEmpty(a.stat) && a.value < 0);
            bool hasLinkContent = g.header.ArrowDirections != 0
                || (g.header.LinkAuras != null && g.header.LinkAuras.Any(
                    a => a != null && (string.IsNullOrEmpty(a.stat) || a.value > 0)));
            if (hasLinkContent) return ComposeMode.LinkAura;
            if (HasRuleAuraStep(g) || hasFieldStat) return ComposeMode.RangeAura;
            var first = g.steps?.FirstOrDefault(s => s?.kind == 0 && s.atomic != null)?.atomic;
            if (first != null)
            {
                if (ComposerCatalog.IsEngineTrunkRow(AtomicEffectTable.GetByHashId(first.refId)))
                    return ComposeMode.FreeBranch;
                if (first.branch != null && (BranchSettleKind)first.branch.settle == BranchSettleKind.Engine)
                    return ComposeMode.Parallel; // 引擎载荷只配引擎主干行——非引擎行的旧载荷按并列单行展示
                // 2026-11-10：有限分支第一槽可 1~2 原子——门/奖励挂最后一个原子；任一真实
                // Gate/Outcome 载荷即判有限分支（不再只看首原子）。
                if (g.steps != null && g.steps.Any(s => s != null && s.kind == 0
                        && s.atomic?.branch != null && !BranchEntryRules.IsPhantom(s.atomic.branch)
                        && ((BranchSettleKind)s.atomic.branch.settle == BranchSettleKind.Gate
                            || (BranchSettleKind)s.atomic.branch.settle == BranchSettleKind.Outcome)))
                    return ComposeMode.LimitedBranch;
            }
            return ComposeMode.Parallel;
        }
        /// <summary>组合形态中文短名（2026-11-05：效果表行 tag 用——与模式条五形态同词表）。</summary>
        private static string ModeZhOf(ComposeMode mode)
        {
            switch (mode)
            {
                case ComposeMode.FreeBranch: return "自由分支";
                case ComposeMode.LimitedBranch: return "有限分支";
                case ComposeMode.LinkAura: return "连接光环";
                case ComposeMode.RangeAura: return "范围光环";
                default: return "并列";
            }
        }
        /// <summary>效果表行 tag（2026-11-05 定案）：组成原子所在原子表并集 + 组合方式（InferMode 同口径）。
        /// 不再显示组成简称/预设卡组名（出处仍在搜索语料与 Meta 里）；原子表侧行 tag 则直接显示所在表
        /// （AtomicEffectTable.CategoryZhOf）——Tags 的表色回填色名（植物/火…）只供色匹配，不上 tag。</summary>
        private static string EffectTableTag(EffectGraphData fx, List<AtomicEffectConfig> parts)
        {
            var tables = string.Join("·", parts.Select(c => AtomicEffectTable.CategoryZhOf(c.TableCategory)).Distinct());
            var mode = ModeZhOf(InferMode(fx));
            return string.IsNullOrEmpty(tables) ? mode : tables + "·" + mode;
        }
        // ---- 状态 ----
        // 新建默认发动方式=自动（2026-12-13 三值恢复：0=强制，新图显式写 1 与下拉首档一致）。
        private EffectGraphData _graph = NewDefaultGraph();

        private static EffectGraphData NewDefaultGraph()
        {
            var graph = new EffectGraphData("新效果");
            graph.header.ActivationType = (int)EffectActivationType.Automatic;
            return graph;
        }
        private ComposeMode _mode = ComposeMode.Parallel;
        private RightMode _rightMode = RightMode.Atoms;
        // 槽内卡片选中状态（2026-12-09 起无「展开」概念——卡头展开逻辑移除、可编辑项常显；代价栏已上移卡组合层）
        // 2026-10-05 两槽定案：原 GateTrunk/GateReward/FreeTrunk/FreeReward 并入 Parallel（主干槽）
        // 与 Reward（槽内 Then 奖励选中态——_selRewardSlot 标记当前编辑哪槽的奖励）
        // 2026-10-23 五分类：Gate=有限分支门槛卡选中态（右栏切 11 条门槛列表）；分支恒挂首主干
        private enum SelKind { None, Parallel, Reward, Gate }
        // 槽位选中：右侧点击=替换选中槽；默认原子1（首个槽）
        private SelKind _selSlot = SelKind.Parallel;
        private int _selSlotIndex = 0;
        // 奖励槽选中态（SelKind.Reward）：当前编辑哪槽的 Then 奖励（0/1——两槽）
        private int _selRewardSlot;
        /// <summary>并列槽位数（2026-10-05 两槽定案）。</summary>
        private const int ParallelSlotCount = 2;
        // 卡编辑会话（null=效果库模式——保存到效果库文件）
        private CardData _editingCard;
        private int _editingIndex = -1;
        // 从效果表载入的源效果 id（编辑换内容=换 id——保存后清旧档防重复；null=非效果表载入）
        private string _loadedFromLibraryId;
        // 预设效果只读载入源（2026-10-28 定案）：从效果表「预设卡组效果」段载入时记源 id——
        // 保存恒另存新条目（同内容拦存防跨表同 id 冗余）、源教学表不可覆盖不可删
        //（删除钮随 _loadedFromLibraryId=null 隐藏；首次成功保存后才转为常规库条目可改可删）
        private string _presetSourceId;
        // 预设载入快照（2026-10-28）：无文名内容哈希——DisplayName 载入后会被 OnSave 重渲
        //（老预设文案模板 vs 新渲染口径天然漂移），身份比对须剔除名字段防「未改也判改」
        private string _presetSnapshotHash;
        /// <summary>库效果编辑会话回跳标记（2026-11-06 通道补全）：从卡组合界面右栏「编辑」跳入时置位
        ///——库模式保存成功后自动 Back 回卡组合界面（ComposerSession 原设计承诺，此前过渡态只跳转不载入）。</summary>
        private bool _returnToCardComposer;
        /// <summary>预设内容指纹：header 克隆后清 DisplayName 再哈希——载入/保存两次同口径，
        /// 文案重渲漂移不参与「是否修改」判定。代价门哨兵分支（展示期合成物）在两侧同口径剔除
        ///（进屏合成/保存剥除后比对恒等——2026-11-08 效果级化配套）。</summary>
        private static string PresetContentHash(EffectGraphData g)
        {
            var header = JsonUtility.FromJson<CardEffectData>(JsonUtility.ToJson(g.header));
            header.DisplayName = "";
            var steps = g.steps != null
                ? JsonUtility.FromJson<ListStepWrap>(JsonUtility.ToJson(new ListStepWrap { items = g.steps })).items
                : new List<EffectStepData>();
            if (steps != null)
                foreach (var s in steps)
                    if (s?.kind == 0 && s.atomic?.branch != null && IsCostGate(s.atomic.branch))
                        s.atomic.branch = null;
            return ContentHasher.HashEffect(new EffectGraphData("") { header = header, steps = steps });
        }
        private TipPromptHost _tips; // TipPanel 提示弹窗宿主（2026-10-18 统一定案；惰性建——字段初始化器不能引用实例 Root）
        private TipPromptHost Tips => _tips ??= new TipPromptHost(() => Root);
        // ---- 校验区：不合规设置=GuideFrame 遮罩高亮框（shader 红边闪烁）+错误文本上描述条，保存按钮禁用 ----
        private sealed class ZoneEntry
        {
            public RectTransform Zone;
            public Func<string> Check; // null/空=合规；否则=错误提示文本
            public bool Invalid;
        }
        private readonly List<ZoneEntry> _slotZones = new List<ZoneEntry>();
        private Button _saveBtn;
        private bool _zoneErrShown; // 描述条当前展示的是校验错误（转合规时清一次——不误清控件描述）
        /// <summary>引导高亮框（单例）：guide-frame 节点（EffectUI 根下；2026-12-09 起不烘焙，首次取用时动态添加）；
        /// 提示时临时挂到目标区下拉伸填充，无违规回根下隐藏——闪烁由 SynergyUI/GuideFrame shader 自驱。</summary>
        private Image _guideFrame;
        // ---- 属性描述条：描述只在控件选中时出现——不常驻 ----
        private TMP_Text _descStrip;
        private RectTransform _descStripNode;
        // 光环箭头六按钮表（2026-10-06 arrow-picker 预制体化）：按钮简称 T/D/L/R=上/下/左/右，
        // 映射=棋盘六邻接方位名（持卡者视角）：Up=右上(R-T)、UpperRight=右(R)、LowerRight=右下(R-D)、
        // Down=左下(L-D)、LowerLeft=左(L)、UpperLeft=左上(L-T)；三角朝向已按方位烘焙在预制体内
        private static readonly (HexDirection dir, string node)[] ArrowButtons =
        {
            (HexDirection.Up, "R-T"), (HexDirection.UpperRight, "R"),
            (HexDirection.LowerRight, "R-D"), (HexDirection.Down, "L-D"),
            (HexDirection.LowerLeft, "L"), (HexDirection.UpperLeft, "L-T"),
        };
        // 连接箭头上限（2026-12-03 用户定案）：一个单位相邻生物最多 4 个——第 5 支自动顶掉最早选的一支。
        // _arrowSelectionOrder 记点击顺序（FIFO）；≤4 支，重建时按按钮表序恢复。
        private const int MaxLinkArrows = 4;
        private readonly List<HexDirection> _arrowSelectionOrder = new List<HexDirection>();
        // ---- UI 引用 ----
        private UiKit.Scroll _slotArea, _libraryList, _effectsList;
        // ---- 右栏两列表（2026-10-21 回收式虚拟化）：条目装配 + 行池复用 ----
        private UiKit.RecycledList _atomRows;     // list-library=原子表/光环条目库
        private UiKit.RecycledList _effectRows;   // list-effects=效果表
        private readonly List<TableRowData> _atomItems = new List<TableRowData>();
        private readonly List<TableRowData> _effectItems = new List<TableRowData>();
        /// <summary>右栏列表条目（原子行/光环行/效果行共用形态；IsHint=提示行）。
        /// 2026-10-24 改版：行尾操作钮退役——整行点击即装载；Meta 为单行小字（溢出省略，
        /// 悬浮整行经描述条看全文）。2026-11-06：行名称文本退役——效果无名字（只有卡有名字），
        /// row 模板 name 节点已删，首行只剩费用方格+标签(16 右对齐)。</summary>
        private sealed class TableRowData
        {
            public bool IsHint;
            public string Tag;
            public string Meta;
            public Color Dot;
            public ElementCost Costs;   // null=清空方格
            public Action OnClick;
            public float H;
        }
        private RectTransform _modeBar, _timingRow;
        private TMP_Text _nameLabel;
        private TMP_Text _costLabel; // 顶栏费用文本 lbl-effect-cost（2026-10-30 区域扩容改版：多行明细——构成/合计+实付/代价→净费分行直显；悬浮描述条留全文）
        private RectTransform _costBadgeNode; // 费用徽标 cost-badge（2026-10-26 改版：Circle32 合计徽标退役——公用 CostSquares 预制体实例逐色块展示；无费用隐藏）
        private CostSquaresView _costBadgeView;
        private Button _deleteBtn;            // 删除当前库效果（仅效果表载入态可用）
        private UInputField _filterName;
        private UiKit.Dropdown _timingDropdown, _activationDropdown;
        // 发动参数（2026-10-09 prefab 重排·activate-bar 静态组 way/timing——speed 组
        // 2026-10-15 随发动速度退役删除，BaseSpeed 恒 0 不可改；**take-effect 次数组 2026-10-29 P9
        // 次数档软删除役**——节点常驻 prefab 不动、整组隐藏）：节点常驻不随克隆重建——
        // 写入走当前 _graph.header（次数选项已删，值对齐只剩方式/时机下拉）
        private RectTransform _activateBar, _wayGroup;
        private RectTransform _limitGroup; // P9：仅剩「隐藏 take-effect 组」职责（次数下拉/参数行已删）
        // P5 主动效果代价行（2026-10-29 建 · 2026-10-30 用户定案整删）：activate-bar 第二行
        // 代码建组退役——效果级代价不再在此编辑（header.Costs 存量数据保留，顶栏净费段照显）
        private TMP_Text _tableToggleLabel;      // 合并表切换按钮的标签（原 btn-reload-atoms/btn-load-effects）
        private List<TriggerTiming> _timings;
        // 筛选状态（2026-10-13 分类下拉退役：dropdown-filter-type 节点已删，pool-filter 颜色行接管）：
        // 颜色=单选（选色即筛费用含该色的原子，默认「全部」；激活态=chip Outline 开关）。
        // 近似搜索（2026-10-13 多词AND+语料扩展）：
        // 原子库=名∪描述∪Tags∪MountKinds∪TargetKinds；效果表=名∪id∪组成简称∪摘要全文∪引用卡(ID·名·2026-10-26)；光环库=标题∪meta
        private UIColor _colorFilter = UIColor.All;
        private readonly Dictionary<UIColor, Button> _filterChips = new Dictionary<UIColor, Button>();
        private RectTransform _poolFilter; // 颜色行容器（chip-{Color} 预制体烘焙，Build 一次接线）
        // 发动方式（**2026-12-13 三值恢复**）：自动=条件满足开询问窗、控制者可拒绝；
        // 强制=条件满足自动发动、不可拒绝（存量旧「自动」语义）；主动=玩家手动发动。
        // EffectActivationType：0=强制 1=自动 2=主动——下拉显示序与枚举解耦。
        private static readonly (string label, int value)[] ActivationChoices =
        {
            ("自动", (int)EffectActivationType.Automatic),
            ("强制", (int)EffectActivationType.Mandatory),
            ("主动", (int)EffectActivationType.Voluntary),
        };
        /// <summary>ActivationType → 下拉显示序（未知/缺省落首档「自动」——新建效果默认档）。</summary>
        private static int ActivationIndex(int activationType)
        {
            for (int i = 0; i < ActivationChoices.Length; i++)
                if (ActivationChoices[i].value == activationType) return i;
            return 0;
        }
        // 触发时机中文：单一来源=AtomText.TimingZh 全量表（2026-10-09 时机前缀定案配套——
        // 描述开头前缀与本下拉共用一份）；下拉滤掉系统自用七值（不开放玩家选择：OnAtomicEffect*
        // 三段/OnSummon 召唤进场/OnPhase* 阶段开始结束，及 OnGameStart 游戏开始——2026-10-09
        // 同日收编系统自用）与主动三档（主动不设时机），另排除观察者/角色时点
        // （OnOtherCreatureDeath/OnRoleDeath——旧下拉本就未开放）。
        // 2026-11-14 档位制：OnTurnStart（回合开始）自本批起开放玩家挂载（一回合一次档）。
        private static readonly HashSet<TriggerTiming> SystemOnlyTimings = new HashSet<TriggerTiming>
        {
            TriggerTiming.OnAtomicEffectActivation,
            TriggerTiming.OnAtomicEffectStartApplying,
            TriggerTiming.OnAtomicEffectResolution,
            TriggerTiming.OnSummon,
            TriggerTiming.OnPhaseStart,
            TriggerTiming.OnPhaseEnd,
            TriggerTiming.OnGameStart,
            TriggerTiming.OnOtherCreatureDeath,
            TriggerTiming.OnRoleDeath,
        };
        private static readonly Dictionary<TriggerTiming, string> TimingZh =
            AtomText.TimingZh.Where(kv => !SystemOnlyTimings.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value);
        /// <summary>时机逐项一句话介绍（两段式描述——选中才显示；语义按 TriggerTiming 枚举文档）。</summary>
        private static string TimingDescZh(TriggerTiming t) => t switch
        {
            TriggerTiming.OnPlay => "登场时：这张卡通过发动区检验、进入战场的那一刻（被无效则不触发）。",
            TriggerTiming.OnDeath => "死亡时：这张卡死亡进墓地（亡语）。",
            TriggerTiming.OnDestroy => "被破坏时：这张卡因「破坏」死亡。",
            TriggerTiming.OnExile => "被除外时：这张卡被除外。",
            TriggerTiming.OnReturnFromGraveyard => "从墓地回到战场时（复活）。",
            TriggerTiming.OnLeaveBattlefield => "离场时：从战场去任何其他区域。",
            TriggerTiming.OnDraw => $"抽牌时：你抽到牌的那一刻（一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界每次扣 {CounterRules.AutoEffectDurabilityCost} 点耐久）。",
            TriggerTiming.OnStandbyPhase => "准备阶段：回合开始系统处理（自动抽牌/倒计时等）之后的第一个阶段——一回合一次，系数 1。",
            TriggerTiming.OnDealDamage => $"造成伤害时：这张卡每次造成伤害（一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界每次扣 {CounterRules.AutoEffectDurabilityCost} 点耐久）。",
            TriggerTiming.OnTakeDamage => $"受到伤害时：这张卡每次受到伤害（一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界每次扣 {CounterRules.AutoEffectDurabilityCost} 点耐久）。",
            TriggerTiming.OnTurnStart => "回合开始时：每回合的起点（早于准备阶段登记）——一回合一次，系数 1；与「准备阶段」同一回合窗口，先后不同。",
            TriggerTiming.OnTurnEnd => "回合结束时：每个回合结束的时点（一回合一次，系数 1）。",
            TriggerTiming.OnAttack => "攻击宣言时：这张卡宣言攻击（生物专属，一回合一次，系数 1）。",
            TriggerTiming.OnAttacked => "被攻击时：这张卡被指定为攻击目标（生物/结界双宿主，一回合一次，系数 1）。",
            TriggerTiming.OnBlockDeclare => "阻拦宣言时：阻拦被宣言（生物专属，一回合一次，系数 1）。",
            TriggerTiming.OnCardPlayed => "使用卡牌时：使用宣言的时点（付费前，含法术；一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界扣耐久）。",
            TriggerTiming.OnSpellCast => "施放法术时：有法术被使用（一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界扣耐久）。",
            TriggerTiming.OnTap => "横置时：这张卡被横置（生物专属，一回合一次，系数 1）。",
            TriggerTiming.OnUntap => "重置时：这张卡被重置（生物专属，一回合一次，系数 1）。",
            TriggerTiming.OnTargeted => "被指定为目标时：有效果以这张卡为目标（一回合多次——生物同批触发先入栈、批末横置（重置可再触发），结界扣耐久）。",
            TriggerTiming.OnOtherCreatureEnter => "其他生物进场时（这张卡自己进场不算）。",
            TriggerTiming.OnScry => "占卜时：任一玩家结算占卜（查看并排列牌库顶）的那一刻——双方占卜都触发。",
            TriggerTiming.OnCardCastSettled => "效果结算后：任一方施放的卡成功结算、且整条连锁结算完成的那一刻（双方施放都触发；被无效的施放不算）。",
            _ => null,
        };
        // 原子目标数量档（2026-10-09 逐原子目标制）：1/2/3/0——0=「全部」档回归
        //（域内全取、费用×3=TargetCountAll；BindAtomTargetRow 按行域过滤 0——全域仅限战场/手牌）。
        // 选择模式由 目标数×各原子自身域 推导（CardEffectConverter）——不再手选。
        // 发动速度档 2023-10-15 退役：activate-bar/speed 组删除，新组合 BaseSpeed 恒 0
        //（引擎 0 速语义完备见 SpeedSystem；速度>0 只剩法术提速份额与存量数据）
        // 2026-10-29 P9 作用次数下拉退役；2026-10-30 定案：效果无每回合生效次数上限，
        // 组合阶段不再有次数选项（take-effect 组隐藏）——2026-11-05 时机两档收敛（均 ×1），
        // 2026-11-09 再拆生物专属档（攻/守/横置 ×1.5）；周期多次的价值由结界耐久经济承担，
        // 生物专属多次由宿主自身行动承担，计价均不按次数加价。
        private static readonly int[] CountTiers = { 1, 2, 3, 0 };
        // 描述条文案（原子/奖励原子两处共用——面向新玩家白话口径，不谈名义值/锚点等内部概念）
        private const string ValueFieldDesc =
            "数值：效果的强度，比如伤害点数、抽牌张数。费用按这里填的数值计算；开了「数值随机」后，实际结算会在数值上下浮动。";
        private const string AmpSliderDesc =
            "数值随机：实际结算的数值会在填写的数值上下随机浮动，比例越大浮动越大。费用仍按填写的数值计算，不会因为随机而变贵。";
        /// <summary>固定战斗原子：攻击/守卫=生物卡默认携带——移出原子库不可组合。</summary>
        private static bool IsFixedBattleAtom(string enumName)
            => enumName == "Attack" || enumName == "Guard";
        /// <summary>锁定关键词行（移出原子库、不可组合、不展示）：攻击/守卫
        /// + 位 4 系统内部行（2026-10-04：修改攻击力/生命值/费用等——留给系统，不暴露给玩家组合）
        /// + 直接引用专属行（2026-11-20：动态费用位——模拟/变形自系统位摘除后由本口隐藏，卡直接引用照旧）
        /// + 位 10 不可组合行（2026-11-29：牺牲/蛰伏/额外回合/跳过回合/召唤衍生物等——显式禁组合）。
        /// 关键词行**不在此处统一隐藏**（2026-12-03）：效果槽资格由 `CanBeTrunkRow` 排除，
        /// 连接光环面的关键词条目走 `ComposerCatalog.AuraKeywordChoices()` 独立数据源——
        /// 保证「效果槽不列关键词、光环槽照常显示关键词」两条路径互不牵连。
        /// 引擎主干行（位 5，2026-10-05 回表）**不在锁定期**——玩家直接在原子库选，填槽即自由分支。</summary>
        private static bool IsLockedKeywordRow(AtomicEffectConfig r)
            => r != null && (IsFixedBattleAtom(r.EnumName)
                || ComposerCatalog.HasMountBit(r, MountKind.SystemInternal)
                || ComposerCatalog.HasMountBit(r, MountKind.NoCompose)
                || ComposerCatalog.IsDirectReferenceOnlyRow(r));
    }
}

