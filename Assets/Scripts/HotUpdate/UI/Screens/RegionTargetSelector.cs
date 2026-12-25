using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using CardCore;
using GameBoard;
using Tide.HotUpdate;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// Region 面板目标选择器（2026-10-15 用户定案，取代本地局 UiTargetSelector 列表弹窗）：
    /// BattleUI.prefab 的 Select 节点（ScrollRect 横滑）= 目标选择面——候选区按名绑定
    /// Select/viewport 或 Select/cards/viewport（2026-12-15 换肤后候选条挪入 cards 下，两代摆位兼容），
    /// 其 content 逐候选实例化 ACard 模板卡面（模板缺失时回落 ACard.prefab；实例隐藏 cost 费用行与
    /// btn 层；模板已无卡费方格）、label-num 写
    /// 「{选择提示全文}（x/y）」（2026-10-17 lbl-toast 退役并入：原 toast 面板挪入 Region 更名
    /// label-num——Image 底板+子节点 label(TMP)，开窗写选择目的/响应说明全文+计数同面板；
    /// 提示空回落标题——标题即"在为什么选目标"，如回合末弃牌的「回合结束，手牌超出7张，
    /// 请选择丢弃」，再空回落「目标数量」）、btn-select（确定）在 x 满足 min..max
    /// 后显示，点击即确认收口。
    /// 实现 ITargetSelectorEx：SelectAsync 拿 Candidates 实体渲染 ACard 全卡面（FromLiveCard），
    /// 非卡实体/纯选项回落最小卡面（仅卡名）；超时自持（Ex 契约）——到点取当前有效选择，
    /// 不足 min 则 AutoPick 前 min 个。2026-12-15 起区域浏览面板删除（区域查阅统一走 Information），
    /// Select 只承载目标选择/文本输入/下拉/预览——开窗只记/还原本节点活跃态，不再压文件浏览节点；
    /// IsOpen 供 BattleScreen 闭流防串台。
    /// 红瞄准面片（2026-10-16 晚定案·选中才上盘）：开窗不铺候选面片，选中/取消选中在候选
    /// 地块 Show/Hide 红瞄准（与卡面 Outline 选中高亮同拍·全尺寸单档）。单位/施放立牌经注入的
    /// boardCellOf（BattleScreen→BattleFieldView.TryGetOnBoardCell）定位；角色候选经
    /// roleCellOf（BattleScreen→BoardState.CharacterCell）定位角色格——选中角色地块同样出面片。
    /// 关窗单口清（ClearAll）。
    /// 候选扩散波（2026-11-01 用户定案）：开窗期对候选地块逐帧补点亮生物可行动同款扩散波
    ///（SetUnitGlow 己方蓝口径——对账 ClearAll 会清波故逐帧回补，同 BattleCellPicker 先例）；
    /// 关窗随面片一并逐格 ClearUnitGlow。候选提示=波、选中标记=红面片，两层各管各。
    /// 候选路由拆分（2026-12-20 用户定案）：战场候选（场上单位/施放立牌/角色——牌库折叠的区域格
    /// 同为角色实体，引擎口径「角色格即区域格」）走战场格点选（BoardSelectionActive，BattleScreen
    /// 在普通格路由前喂 TryPickBoardTarget，非候选格吞掉）；**压缩区域**（墓地/元素池/手牌/除外等
    /// 多卡叠一格的区域，宿主 BoardCellOf 按 Zone.Battlefield 闸——元素池地牌在 BoardState 也有格但
    /// 同色叠一格不可点选分辨）仍走 ACard 列表行，行为不变。
    /// 战场目标箭头（2026-12-20 补充定案）：盘面候选窗=召唤选格同款交互——箭头自**效果发出者**
    ///（PromptSource：场上单位=其格、角色=角色格、手牌施放=选择方角色格）拉向指针，悬停候选格变绿；
    /// **只有单个作用目标（MaxCount=1）点格即确认**；多目标点格=切换选中、点「确定」收口（选数交互
    /// 不变）；AllowCancel 请求右键/ESC=取消。放地/出牌选格（BattleCellPicker）、压缩区域单选多选、
    /// 不可见区域自动取——全部不在此径、行为不变。分段原子两段问选（护盾猛击：参照→受体）=两次独立
    /// 请求，横幅随各请求各弹一次。
    /// 混合请求=同一窗双入口（棋盘候选亮波+格点选，区域候选列卡面行），全程按原候选下标
    /// Toggle/回传（引擎 MapIndices 语义不变，联机协议候选索引不动）。角色不再伪装成 Hero 卡面
    ///——列表兜底行只写文字（无 Hero 型占位卡）。
    /// </summary>
    public sealed class RegionTargetSelector : ITargetSelectorEx
    {
        /// <summary>选择进行中（BattleScreen 浏览面板闭流判据）。2026-10-17 去静态定案：
        /// 改实例态随屏生灭——旧局退出时在途 Run 孤悬，静态残留会把新局点击路由闭死
        /// （重开即卡：手牌点不动、结束回合静默被拒——两次实测复现）。</summary>
        public bool IsOpen { get; private set; }

        /// <summary>本次开窗的墙钟（realtimeSinceStartup；0=关）。帧驱动看门狗判超时用
        ///（不依赖 UniTask.Delay——在途 await 链孤悬时面板自身的 60s 超时同样不会触发）。</summary>
        public float OpenSinceRealtime { get; private set; }

        /// <summary>牌库预览条进行中（2026-10-26 诅咒/祝福显示层）：选择态（IsOpen/_busy）之外
        /// 的只读探针——真实选择（Run）或外部 ClosePreview 收起。</summary>
        public bool PreviewOpen => _previewActive;

        /// <summary>候选条（viewport）被 btn-hide 收起中（2026-11-03 需求5/6）：收起期区域点击可开
        /// Information 查阅。仅选择进行中（IsOpen）有意义——非选择态由各开窗口自管显隐。</summary>
        public bool ViewportHidden => IsOpen && _viewport != null && !_viewport.gameObject.activeSelf;

        private readonly RectTransform _region;
        private readonly GameObject _labelNumNode; // label-num 面板本体（TMP 在子节点 label 上——显隐须控面板）
        private readonly TMP_Text _labelNum;
        private readonly Button _btnSelect;
        private readonly RectTransform _content;
        private readonly RectTransform _template; // 候选卡模板：content/ACard，缺失回落 ACard.prefab（2026-12-15）
        private readonly RectTransform _isolationTemplate; // 区域隔断模板（content/Isolation·2026-11-15 分组规格；缺失=null→不分组静默退化）
        private readonly RectTransform _viewport;
        private readonly ScrollRect _scroll; // 候选条 ScrollRect（viewport 在祖先上：cards 或 Select 根——2026-12-15）
        private readonly Func<Card, (int x, int z)?> _boardCellOf; // 实体→场上格（null=宿主未注入，无面片）
        private readonly Func<Player, bool> _isLocalPlayer;        // 角色→己方/对方判别（null=一律按对方侧文案）
        private readonly Func<Player, (int x, int z)?> _roleCellOf; // 角色→角色格（null=宿主未注入，选中无面片）
        // 提示并入 label-num（2026-10-17 lbl-toast 退役定案）：开窗=面板写「本次选择来干嘛」
        // （效果发动的选择=完整效果文，由 BattleScreen 注入 buildPrompt 渲染；纯选项路径=hint
        // 回落 title）+「（x/y）」计数；allowCancel（主动效果可「取消不发动」）回调宿主亮
        // 根级 btn-notchain「取消」（守卫/响应窗口同键共用，显隐归 BattleScreen）
        private readonly Func<TargetSelectionRequest, string> _buildPrompt;
        private readonly Action<bool> _onCancelAvailable;
        private readonly Action _onWindowNeedsSpace; // Select 窗被占用（选择/下拉/文本/预览/btn-hide 显示）——屏侧收 Information（2026-11-03 需求4/7）
        private readonly Button _btnHide;          // Select/btn-hide：候选条临时收起口（2026-11-03 需求5——藏 viewport 非关窗）
        private readonly TMP_Text _btnHideLabel;   // btn-hide 子 label 文案（隐藏↔显示）
        private readonly TMP_InputField _inputStr; // Select/label-str：卡名宣言输入（2026-11-03 信息轴）
        private readonly TMP_Dropdown _dropdown;   // Select/Dropdown：类别/颜色/费用/维度档宣言（2026-11-03 信息轴）

        private readonly List<int> _picked = new List<int>();
        private readonly List<Outline> _frames = new List<Outline>(); // 选中高亮=ACard 根烘焙 Outline 开关（2026-11-09 用户定案：退役代码创建的 sel-frame）
        private (uint id, int x, int z)?[] _reticles; // 本轮候选地块登记（选中才上盘；索引对齐候选；null=无实体/纯选项路径）
        private const uint RoleAimIdBase = uint.MaxValue; // 角色候选面片伪键基（角色无 RuntimeId；高位不与卡的低位顺序号冲突）
        private int _min, _max;
        private string _title;
        private string _prompt; // 选择/响应提示全文（Run 写入·RefreshLabel 与计数合并渲染）
        private bool _busy;
        private bool _boardSelectionActive;
        private readonly List<(int candidateIndex, int x, int z)> _boardCandidates = new List<(int, int, int)>();
        // ==== 战场目标箭头（2026-12-20 补充：盘面候选窗同召唤选格交互，BattleAttackArrow 独占实例） ====
        private readonly BattleAttackArrow _aimArrow = new BattleAttackArrow();
        private (int x, int z)? _aimOriginCell;    // 箭头起点格（效果发出者所在格；null=本窗无盘面候选不画）
        private Vector3 _aimOriginWorld;           // 起点世界锚（开窗算一次；BattleBoardGrid.WorldPositionOf）
        private bool _aimAllowCancel;              // 箭头期右键/ESC=取消（仅 AllowCancel 请求；强制选择误触不代选）
        private int _boardOpenFrame = -1;          // 开窗帧号（同帧的确认点击不当作选择——开启点击漏入防）
        private UniTaskCompletionSource<List<int>> _activeTcs; // 在途选择收口口（Cancel 用）
        private UniTaskCompletionSource<string> _activeTextTcs; // 在途文本输入窗收口口（ForceIdle 清算用）
        private UiKit.Modal _activeTextModal;                   // 在途文本输入窗本体（同上）

        // ==== 牌库标记预览态（2026-10-26 诅咒/祝福显示层）：复用选择条的非交互显示面 ====
        private bool _previewActive;                                  // 预览进行中（与 _busy 选择态互斥）
        private bool _previewRegionWasActive;                         // 进预览前 Region 节点活跃态（关时还原）

        /// <summary>外部收口在途选择（2026-10-16 响应窗口让过/守卫先定）：空表完成——
        /// Run 侧空表≠null 不触发超时代选，调用方按「未选」语义消费（响应窗=让过）。
        /// 未在途=无操作。</summary>
        public void Cancel() => _activeTcs?.TrySetResult(new List<int>());

        /// <summary>当前目标请求由战场格接管，BattleScreen 在普通格点击路由前消费输入。</summary>
        public bool BoardSelectionActive => _boardSelectionActive;

        /// <summary>切换战场候选格选择（点格即选——召唤选格同款）：**单目标请求（MaxCount=1）点格即确认
        /// 收口**（2026-12-20 用户定案：只有单个作用目标一点即定）；多目标请求点格=切换选中、由「确定」键
        /// 收口（选数交互不变——多选不自动确认，玩家可换选）。非候选格点击也由调用方吞掉，避免选择期间
        /// 触发其它棋盘操作。开窗同帧的点击不当作选择（开启点击若漏入棋盘路由会被当成首轮点选）。</summary>
        public bool TryPickBoardTarget(int x, int z)
        {
            if (!_boardSelectionActive) return false;
            if (Time.frameCount == _boardOpenFrame) return true;
            for (int i = 0; i < _boardCandidates.Count; i++)
            {
                var c = _boardCandidates[i];
                if (c.x != x || c.z != z) continue;
                int before = _picked.Count;
                Toggle(c.candidateIndex);
                RefreshLabel();
                if (_max == 1 && _picked.Count > before)
                    _activeTcs?.TrySetResult(Sorted()); // 单目标=点格即定（多目标不自动确认，走「确定」键）
                break;
            }
            return true;
        }

        /// <summary>实体候选选择入口（联机反问用；本地 SelectAsync 组装后直走核心）。labels 与
        /// reticles 按原候选下标对齐：reticles[x] 有值=战场候选（单位/施放立牌/角色格）走棋盘点选，
        /// 空=区域候选走 labels 文字行（网络路径无实体，最小卡面）。混合候选同窗双入口，
        /// 回传下标=原候选下标（协议语义不动）。aimOrigin=箭头起点格（效果发出者格；网络请求不带
        /// PromptSource，调用方按本端角色格给；null=回落本地己方角色格）。</summary>
        public async UniTask<List<int>> SelectEntityIndicesAsync(IReadOnlyList<string> labels,
            IReadOnlyList<(uint id, int x, int z)?> reticles, int min, int max,
            string title, string hint, bool allowCancel, float timeoutSeconds, (int x, int z)? aimOrigin = null)
        {
            if (labels == null || labels.Count == 0 || reticles == null
                || reticles.Count != labels.Count || max <= 0)
                return new List<int>();
            int n = labels.Count;
            var items = new List<CardOverlayItem>(n);
            bool anyBoard = false;
            for (int i = 0; i < n; i++)
            {
                if (reticles[i].HasValue) { anyBoard = true; items.Add(null); continue; }
                items.Add(new CardOverlayItem { Key = "L" + i, Name = labels[i] });
            }
            var entries = new List<PickEntry>(n);
            for (int i = 0; i < n; i++) entries.Add(new PickEntry { CandidateIndex = i, Item = items[i] });
            string prompt = string.IsNullOrWhiteSpace(hint) ? title : hint;
            if (!anyBoard)
                return await Run(entries, null, min, max, title, timeoutSeconds, prompt, allowCancel); // 纯区域候选=既有最小卡面路径
            var boardReticles = new (uint id, int x, int z)?[n]; // IReadOnlyList 无 Linq——手工定长拷贝
            for (int i = 0; i < n; i++) boardReticles[i] = reticles[i];
            return await RunEntitySelection(entries, boardReticles, n, min, max, title, prompt, allowCancel, timeoutSeconds,
                aimOrigin ?? BoardLayout.CharacterCell(0));
        }

        /// <summary>跨局强制收口（2026-10-17 卡死根因修复）：退出/进屏时清算在途状态——
        /// Cancel 只解 tcs，若 Run 的收尾链因屏体拆除而孤悬，busy 与静态 IsOpen 会残留：
        /// IsOpen=true 把新局点击路由闭死（一切按「选择期」拦截）、busy=true 让后续窗口
        /// 静默 AutoPick。此处不等收尾链，直接把三态钉回空闲（幂等，正常路径无操作）。
        /// 2026-12-20：盘面候选的红面片/候选波/目标箭头在此**先按登记逐项撤再置空**——收尾链孤悬时
        /// 没人再撤，直接置空 _reticles 会把面片与波漏在盘上。</summary>
        public void ForceIdle()
        {
            ClosePreview(); // 预览态一并钉回（2026-10-26）
            _activeTcs?.TrySetResult(new List<int>());
            _activeTcs = null;
            _activeTextTcs?.TrySetResult(null); // 在途文本输入窗一并按取消收口（2026-10-31 阶段C）
            _activeTextTcs = null;
            _activeTextModal?.Close();
            _activeTextModal = null;
            if (_inputStr != null && _inputStr.gameObject.activeSelf) _inputStr.gameObject.SetActive(false); // 窗口内输入/下拉态一并收（2026-11-03）
            if (_dropdown != null && _dropdown.gameObject.activeSelf) _dropdown.gameObject.SetActive(false);
            _busy = false;
            IsOpen = false;
            OpenSinceRealtime = 0f;
            HideBoardMarks(); // 红面片/候选波/箭头按登记撤（收尾链可能孤悬，不等它）
            _boardSelectionActive = false; // 战场格点选态一并钉回（2026-12-20 拆分：残留会吞掉全部棋盘点击）
            _boardCandidates.Clear();
        }

        /// <summary>屏体销毁时释放目标箭头网格/材质（BattleAttackArrow 独占实例；BattleScreen 退屏调，
        /// 同 BattleCellPicker.Dispose 先例）。在途选择先按 ForceIdle 钉回。</summary>
        public void Dispose()
        {
            ForceIdle();
            _aimArrow.Dispose();
        }

        public RegionTargetSelector(RectTransform region, Func<Card, (int x, int z)?> boardCellOf = null,
            Func<Player, bool> isLocalPlayer = null, Func<Player, (int x, int z)?> roleCellOf = null,
            Func<TargetSelectionRequest, string> buildPrompt = null, Action<bool> onCancelAvailable = null,
            Action onWindowNeedsSpace = null)
        {
            _region = region;
            var labelNum = region.Find("label-num") ?? UiKit.FindDeep(region, "label-num"); // 兼容直接子级/深层摆位（2026-11-03 曾挪入 viewport 下）
            _labelNumNode = labelNum?.gameObject;
            _labelNum = labelNum?.GetComponentInChildren<TMP_Text>();
            _btnSelect = region.Find("btn-select")?.GetComponent<Button>();
            // 候选条：2026-12-15 换肤把 viewport/content 挪到 Select/cards 下（旧摆位 Select/viewport 仍兼容）。
            var cardsNode = region.Find("cards") as RectTransform;
            _viewport = (region.Find("viewport") ?? (cardsNode != null ? cardsNode.Find("viewport") : null)) as RectTransform;
            _content = _viewport != null ? _viewport.Find("content") as RectTransform : null;
            // 候选条 ScrollRect：新摆位在 cards 上、旧摆位在 Select 根（两代各取自己的宿主）。
            bool underCards = _viewport != null && cardsNode != null && _viewport.IsChildOf(cardsNode);
            _scroll = underCards
                ? cardsNode.GetComponent<ScrollRect>()
                : (region.GetComponent<ScrollRect>() ?? (cardsNode != null ? cardsNode.GetComponent<ScrollRect>() : null));
            // 2026-12-15 换肤：候选条挪到 cards 后 Select 根的 ScrollRect 仍留着已删子节点的空引用——
            // 停用防拖动/复位空引用，候选滚动只走 _scroll（旧摆位根 ScrollRect 有引用则保留）。
            var rootScroll = region.GetComponent<ScrollRect>();
            if (rootScroll != null && (rootScroll.viewport == null || rootScroll.content == null))
                rootScroll.enabled = false;
            var templateNode = _content != null ? _content.Find("ACard") as RectTransform : null;
            if (templateNode == null)
            {
                // 模板节点缺失回落 ACard.prefab（与 BattleInformationPanel 同款）；UI 只绑定不生成。
                var prefab = HotUpdateAssets.Load<GameObject>("ACard", UiKit.PrefabPath("ACard"));
                templateNode = prefab != null ? prefab.transform as RectTransform : null;
            }
            _template = templateNode;
            _isolationTemplate = _content != null ? _content.Find("Isolation") as RectTransform : null; // 2026-11-15 分组隔断：只按名绑定，缺失不报错（平铺退化）
            var btnHide = region.Find("btn-hide");
            _btnHide = btnHide != null ? btnHide.GetComponent<Button>() : null;
            _btnHideLabel = btnHide != null ? btnHide.GetComponentInChildren<TMP_Text>(true) : null;
            if (_btnHide != null)
            {
                _btnHide.onClick.RemoveAllListeners();
                _btnHide.onClick.AddListener(OnBtnHideClicked);
                _btnHide.gameObject.SetActive(false); // 仅候选卡模式（Run）可见——预览/输入/下拉态由各开窗口自管
            }
            var labelStr = region.Find("label-str") ?? UiKit.FindDeep(region, "label-str");
            _inputStr = labelStr != null ? labelStr.GetComponentInChildren<TMP_InputField>(true) : null;
            // 2026-12-15 换肤：Dropdown 更名 label-kind（两代名字兼容）。
            var dropdownNode = region.Find("label-kind") ?? region.Find("Dropdown")
                ?? UiKit.FindDeep(region, "label-kind") ?? UiKit.FindDeep(region, "Dropdown");
            _dropdown = dropdownNode != null ? dropdownNode.GetComponentInChildren<TMP_Dropdown>(true) : null;
            // 当前 prefab 全子节点默认激活（旧 prefab 由烘焙默认关）：输入/下拉/确认均按开窗状态显式开关，
            // 构造时先钉回隐藏，防选择窗一开就带出输入框/下拉。
            if (_inputStr != null) _inputStr.gameObject.SetActive(false);
            if (_dropdown != null) _dropdown.gameObject.SetActive(false);
            if (_btnSelect != null) _btnSelect.gameObject.SetActive(false);
            _boardCellOf = boardCellOf;
            _isLocalPlayer = isLocalPlayer;
            _roleCellOf = roleCellOf;
            _buildPrompt = buildPrompt;
            _onCancelAvailable = onCancelAvailable;
            _onWindowNeedsSpace = onWindowNeedsSpace;
            if (_labelNum == null || _btnSelect == null || _viewport == null || _content == null || _template == null)
                Debug.LogError("[RegionTargetSelector] Select 缺节点（label-num/btn-select/viewport/cards 或 content/ACard）——目标选择将退化自动选");
            if (_inputStr == null || _dropdown == null)
                Debug.LogWarning("[RegionTargetSelector] Select 缺 label-str/label-kind（或 Dropdown）——卡名输入退回弹窗、维度反问退回卡列表");
        }

        /// <summary>btn-hide（2026-11-03 需求5/7）：收起=藏 viewport 让玩家观察场上信息（窗不关，
        /// label-num/计数随 viewport 一并藏）；再点显示=viewport 复原并让屏侧收 Information（同位互斥）。</summary>
        private void OnBtnHideClicked()
        {
            if (_viewport == null || !IsOpen) return; // 仅候选卡模式在身时有效（预览/输入态本按钮已藏）
            bool hide = _viewport.gameObject.activeSelf;
            _viewport.gameObject.SetActive(!hide);
            if (_labelNumNode != null) _labelNumNode.SetActive(!hide); // 提示/计数随候选条一并藏（2026-12-15 label-num 与 cards 平级）
            if (_btnHideLabel != null) _btnHideLabel.text = hide ? "显示" : "隐藏";
            if (!hide) _onWindowNeedsSpace?.Invoke(); // 切回显示：Select 需要完整窗位——Information 让位（需求7）
        }

        // ==================== ITargetSelectorEx（本地局主入口：实体候选 → ACard 卡面） ====================

        public async UniTask<List<int>> SelectAsync(TargetSelectionRequest request,
            IReadOnlyList<string> labels, float timeoutSeconds)
        {
            string prompt = _buildPrompt != null ? _buildPrompt(request) : request.Title;
            // 候选路由拆分（2026-12-20 用户定案）：战场候选（场上单位/施放立牌/角色格）整组切到
            // 战场格点选；墓地/手牌等区域卡牌仍走 ACard 列表行；混合请求=同窗双入口（下标保序）。
            if (request?.Candidates != null && request.Candidates.Count > 0 && labels != null
                && request.Candidates.Count == labels.Count)
            {
                int n = labels.Count;
                var items = new List<CardOverlayItem>(n);
                var reticles = new (uint id, int x, int z)?[n];
                bool anyBoard = false;
                for (int i = 0; i < n; i++)
                {
                    var e = request.Candidates[i];
                    if (e is Player player)
                    {
                        // 角色候选走战场角色格点选，不再伪装成 Hero 卡面（2026-12-20 拆分定案）；
                        // 牌库折叠的区域格同为角色实体（引擎「角色格即区域格」口径，CollapseDeckZoneCells）。
                        var rcell = _roleCellOf?.Invoke(player);
                        if (rcell.HasValue)
                        {
                            reticles[i] = (RoleAimIdBase - (uint)i, rcell.Value.x, rcell.Value.z);
                            anyBoard = true;
                            items.Add(null);
                            continue;
                        }
                        items.Add(new CardOverlayItem { Key = "L" + i, Name = (_isLocalPlayer != null && _isLocalPlayer(player) ? "【己方】" : "【对方】") + labels[i] }); // 未注入定位=文字行兜底（无 Hero 型占位卡）
                        continue;
                    }
                    var card = e as Card;
                    if (card != null && _boardCellOf?.Invoke(card) is { } cell)
                    {
                        reticles[i] = (card.RuntimeId, cell.x, cell.z);
                        anyBoard = true;
                        items.Add(null);
                        continue;
                    }
                    var it = card != null ? CardOverlayItem.FromLiveCard(card) : null;
                    // 墓地归属徽标（2026-11-02 洗回改版）：跨双方墓地的选择面按归属冠前缀（非墓地卡不动）
                    if (it != null) PrefixGraveyardBadge(card, it, request.Chooser);
                    items.Add(it ?? new CardOverlayItem { Key = "L" + i, Name = labels[i] });
                }
                var entries = BuildPickEntries(request, items); // Item=null 的战场候选不进列表行（下标保留）
                if (anyBoard)
                    return await RunEntitySelection(entries, reticles, n, request.MinCount,
                        request.MaxCount, request.Title, prompt, request.AllowCancel, timeoutSeconds,
                        ResolveAimOrigin(request.PromptSource, request.Chooser)); // 箭头自效果发出者格拉出
                return await Run(entries, null, request.MinCount, request.MaxCount, request.Title,
                    timeoutSeconds, prompt, request.AllowCancel);
            }

            // 实体信息缺失（候选/标签错位——理论不可达，兜底）：纯文字行最小卡面列表（无 Hero 占位卡）
            var fbItems = new List<CardOverlayItem>(labels.Count);
            for (int i = 0; i < labels.Count; i++)
                fbItems.Add(new CardOverlayItem { Key = "L" + i, Name = labels[i] });
            List<PickEntry> fbEntries;
            if (request != null) fbEntries = BuildPickEntries(request, fbItems);
            else
            {
                fbEntries = new List<PickEntry>(fbItems.Count);
                for (int i = 0; i < fbItems.Count; i++)
                    fbEntries.Add(new PickEntry { CandidateIndex = i, Item = fbItems[i] });
            }
            return await Run(fbEntries, null, request?.MinCount ?? 1, request?.MaxCount ?? 1,
                request?.Title, timeoutSeconds, prompt, request?.AllowCancel ?? false);
        }

        /// <summary>实体候选选择核心（2026-12-20 路由拆分）：战场候选（reticles 有值）走棋盘点选
        ///（BoardSelectionActive=true，BattleScreen 在普通格路由前喂 TryPickBoardTarget，非候选格吞掉）；
        /// 区域候选（entries 中 Item!=null 的下标）走既有 ACard 列表行（BuildCard 模板克隆）。
        /// 全战场候选=收起候选条（纯棋盘模式，视口隐藏）；混合=同窗双入口。全程按原候选下标
        /// Toggle/回传（引擎 MapIndices 语义不变）。2026-12-20 补充：盘面候选窗画**效果来源→指针**
        /// 目标箭头（aimOrigin 起点；召唤选格同款：悬停候选变绿、点格即选——单目标点格即定，多目标
        /// 切换选中走「确定」；AllowCancel 请求右键/ESC=取消空表）。超时/外部取消语义与 Run 一致
        ///（到点取当前有效选择，不足 min 代选前 min 个）。</summary>
        private async UniTask<List<int>> RunEntitySelection(List<PickEntry> entries,
            (uint id, int x, int z)?[] reticles, int candidateCount, int min, int max,
            string title, string prompt, bool allowCancel, float timeoutSeconds, (int x, int z)? aimOrigin)
        {
            bool usable = _region != null && _labelNum != null && _btnSelect != null
                && _viewport != null && candidateCount > 0 && max > 0;
            if (!usable || _busy) return AutoPick(candidateCount, min); // 缺节点/重入：退化自动选

            if (_previewActive) ClosePreview(); // 真实目标选择开窗——「渲染目标选择」自动让位（2026-10-26 用户定案）
            _onWindowNeedsSpace?.Invoke(); // Select 窗被选择占用——Information 让位（2026-11-03 需求4 同族）
            bool regionWasActive = _region.gameObject.activeSelf;
            bool anyBoard = false;
            int boardCount = 0;
            for (int i = 0; i < reticles.Length; i++) if (reticles[i].HasValue) { anyBoard = true; boardCount++; }
            int listRows = 0;
            for (int i = 0; i < entries.Count; i++)
                if (!entries[i].IsIsolation && entries[i].Item != null) listRows++;
            bool listMode = listRows > 0;
            if (!anyBoard || !aimOrigin.HasValue) aimOrigin = null; // 纯列表窗/无起点=不画箭头
            Debug.Log($"[RegionTarget] 实体选择窗开：候选{candidateCount}（上盘{boardCount}+列表{listRows}）"
                      + $"——路由拆分 2026-12-20（上盘=Zone.Battlefield 真值优先，压缩区域恒列表；效果来源箭头+点格即选）");

            _busy = true;
            _boardSelectionActive = anyBoard;
            _boardOpenFrame = Time.frameCount;
            IsOpen = true;
            OpenSinceRealtime = Time.realtimeSinceStartup;
            _min = min;
            _max = max;
            _title = string.IsNullOrWhiteSpace(title) ? null : title;
            _picked.Clear();
            // 目标箭头起点（效果发出者格→世界锚）与取消口径
            _aimOriginCell = aimOrigin;
            _aimOriginWorld = aimOrigin.HasValue
                ? BattleBoardGrid.WorldPositionOf(aimOrigin.Value.x, aimOrigin.Value.z) : Vector3.zero;
            _aimAllowCancel = allowCancel && anyBoard;
            // 提示=选择目的全文 + 按路由补操作指引（单目标点格即定 / 多目标切换选中+确定 / 双入口——玩家一眼知道怎么选）
            string head = string.IsNullOrWhiteSpace(prompt) ? (string.IsNullOrWhiteSpace(title) ? null : title) : prompt;
            _prompt = head == null ? null
                : anyBoard ? (listMode ? head + "\n点击战场上的目标，或从下方卡牌选择"
                                        : head + "\n点击战场上的目标" + (max > 1 ? "（点格切换选中，点「确定」结束）" : ""))
                : head;
            _boardCandidates.Clear();
            for (int i = 0; i < reticles.Length; i++)
                if (reticles[i].HasValue) _boardCandidates.Add((i, reticles[i].Value.x, reticles[i].Value.z));
            _reticles = CopyReticles(reticles, candidateCount);
            _frames.Clear();
            for (int i = 0; i < candidateCount; i++) _frames.Add(null); // 按候选下标预填（战场候选无框=Outline 由面片替）

            _labelNumNode.SetActive(true);
            _viewport.gameObject.SetActive(listMode); // 全战场候选=收起候选条（纯棋盘模式）
            if (_btnHide != null) _btnHide.gameObject.SetActive(listMode);
            _region.gameObject.SetActive(true);
            _btnSelect.gameObject.SetActive(false);
            _onCancelAvailable?.Invoke(allowCancel); // 主动效果可取消=宿主亮「取消」键
            if (_scroll != null && listMode)
                _scroll.horizontalNormalizedPosition = 0f; // 新一轮从最左起
            _btnSelect.onClick.RemoveAllListeners();

            ClearInstances();
            var tcs = new UniTaskCompletionSource<List<int>>();
            _activeTcs = tcs; // Cancel 外部收口挂点
            int isolationSeq = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.IsIsolation) BuildIsolation(e, isolationSeq++);
                else if (e.Item != null) BuildCard(e.CandidateIndex, e.Item, tcs); // 战场候选（Item=null）不建列表行
            }
            RefreshLabel();
            _btnSelect.onClick.AddListener(() =>
            {
                if (_picked.Count >= _min && _picked.Count <= _max) tcs.TrySetResult(Sorted());
            });

            // 超时自持（Ex 契约）：到点取当前有效选择，不足 min 则代选前 min 个
            float seconds = timeoutSeconds > 0f ? timeoutSeconds : 60f;
            var timeoutTask = UniTask.Delay(TimeSpan.FromSeconds(seconds))
                .ContinueWith(() => (List<int>)null);
            // 候选波逐帧补点亮（2026-11-01 口径沿用）：战场候选地块持续回补（对账 ClearAll 会清波）
            while (!tcs.Task.Status.IsCompleted() && !timeoutTask.Status.IsCompleted())
            {
                PaintAimArrow(); // 效果来源→指针目标箭头（悬停候选变绿；召唤选格同款）
                if (_aimAllowCancel && (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape)))
                {
                    Debug.Log("[RegionTarget] 战场目标选择取消（右键/ESC——AllowCancel 请求，空表=效果不发动）");
                    tcs.TrySetResult(new List<int>());
                    break;
                }
                PaintCandidateWaves();
                await UniTask.Yield();
            }
            var (win, uiResult, timeoutResult) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            List<int> result = win == 0 ? uiResult : null;
            if (result == null)
                result = _picked.Count >= _min && _picked.Count <= _max
                    ? Sorted() : AutoPick(candidateCount, _min);

            // 收尾：清实例+清面片+清候选波+目标箭头+棋盘点选态/Select 复位进入前活跃态
            _btnSelect.onClick.RemoveAllListeners();
            _btnSelect.gameObject.SetActive(false); // 确定键随窗收（面板常驻态下不外泄无监听的确定键）
            ClearInstances();
            _frames.Clear();
            HideBoardMarks(); // 红面片/候选波按登记逐项撤 + 箭头收（ClearAll 会连坐攻击链瞄准贴片——旧口径保留）
            _boardCandidates.Clear();
            _boardSelectionActive = false;
            _region.gameObject.SetActive(regionWasActive);
            if (_btnHide != null) _btnHide.gameObject.SetActive(false);
            _viewport.gameObject.SetActive(true); // 收起态不外泄——下次开窗/预览从显示态起
            IsOpen = false;
            OpenSinceRealtime = 0f;
            _busy = false;
            _activeTcs = null;
            _prompt = null;
            _onCancelAvailable?.Invoke(false);
            return result;
        }

        // ==================== 基接口（纯选项/网络兜底路径：仅卡名最小卡面） ====================

        /// <summary>墓地候选归属徽标：卡在任一侧墓地时给卡名冠【己方墓地】/【对方墓地】前缀
        ///（按 Chooser 判侧；非墓地卡不动）。牌库域折叠（CollapseDeckZoneCells）不在此径——
        /// 牌库卡在选择面前已折为角色区域格。</summary>
        private static void PrefixGraveyardBadge(Card card, CardOverlayItem it, Player chooser)
        {
            var core = GameCore.Instance;
            var zm = core?.ZoneManager;
            if (card == null || zm == null || it == null) return;
            if (zm.IsCardInZone(card, core.Player1, Zone.Graveyard))
                it.Name = (core.Player1 == chooser ? "【己方墓地】" : "【对方墓地】") + it.Name;
            else if (zm.IsCardInZone(card, core.Player2, Zone.Graveyard))
                it.Name = (core.Player2 == chooser ? "【己方墓地】" : "【对方墓地】") + it.Name;
        }

        public async UniTask<List<int>> SelectIndicesAsync(IReadOnlyList<string> labels,
            int min, int max, string title, string hint, bool allowCancel, float timeoutSeconds)
            => await SelectIndicesAsync(labels, min, max, title, hint, allowCancel, timeoutSeconds, null);

        /// <summary>带区域分组重载（2026-11-15 共享规格 v0.2 §7.3，协议 v20）：网络多选反问——
        /// 服务端下发的 (Label,Start,Count) 连续段按统一隔断规则插 Isolation（首端只右列/组间双列/
        /// 尾端只左列，与本地实体路径同款视觉）；条目仍是最小卡面（网络路径无实体）；单组/无组/
        /// 模板缺失=平铺（静默退化）；回传下标仍指向 labels 原下标。</summary>
        public async UniTask<List<int>> SelectIndicesAsync(IReadOnlyList<string> labels,
            int min, int max, string title, string hint, bool allowCancel, float timeoutSeconds,
            IReadOnlyList<(string label, int start, int count)> zoneGroups)
        {
            // 下拉识别（2026-11-03 用户定案）：单选纯选项且全部标签带白名单前缀（类别：/颜色：/费用：/维度：
            // ——与 ProphecyHandlerUtil 维度目录单源对应）→ 不列卡，改 Select/Dropdown 下拉+确认；
            // 其余（响应窗卡名/自由文案抉择）照旧卡列表。候选卡走 SelectAsync 不经此径。
            if (min == 1 && max == 1 && _dropdown != null && _labelNum != null && _labelNumNode != null
                && _viewport != null && _btnSelect != null && IsChoiceDropdown(labels))
                return await RunChoice(labels, title, hint, timeoutSeconds);
            var items = new List<CardOverlayItem>(labels.Count);
            for (int i = 0; i < labels.Count; i++)
                items.Add(new CardOverlayItem { Key = "L" + i, Name = labels[i] });
            // 纯选项路径（响应窗/抉择）：提示=hint 优先（调用方写明「在响应什么」），回落 title——
            // 同写 label-num（2026-10-17 并入）。无实体信息→不分组（全候选条目平铺，规格 §6.2）；
            // 有分组段（v20 网络）→ 按段插隔断（段内下标连续=服务端投影保证）。
            string prompt = string.IsNullOrWhiteSpace(hint) ? title : hint;
            var entries = new List<PickEntry>(items.Count);
            bool grouped = zoneGroups != null && zoneGroups.Count > 1 && _isolationTemplate != null;
            if (!grouped)
            {
                for (int i = 0; i < items.Count; i++)
                    entries.Add(new PickEntry { CandidateIndex = i, Item = items[i] });
            }
            else
            {
                entries.Add(new PickEntry { IsIsolation = true, RightLabel = zoneGroups[0].label }); // 首端：只留右列
                for (int gi = 0; gi < zoneGroups.Count; gi++)
                {
                    if (gi > 0) // 组间：左=前一段、右=后一段
                        entries.Add(new PickEntry { IsIsolation = true, LeftLabel = zoneGroups[gi - 1].label, RightLabel = zoneGroups[gi].label });
                    var seg = zoneGroups[gi];
                    for (int k = 0; k < seg.count; k++)
                    {
                        int idx = seg.start + k;
                        if (idx < 0 || idx >= items.Count) continue;
                        entries.Add(new PickEntry { CandidateIndex = idx, Item = items[idx] });
                    }
                }
                entries.Add(new PickEntry { IsIsolation = true, LeftLabel = zoneGroups[zoneGroups.Count - 1].label }); // 尾端：只留左列
            }
            return await Run(entries, null, min, max, title, timeoutSeconds, prompt, allowCancel); // 纯选项路径无实体→无面片
        }

        /// <summary>下拉识别白名单前缀（与 ProphecyHandlerUtil 维度目录单源注释对应）。</summary>
        private static readonly string[] ChoicePrefixes = { "类别：", "颜色：", "费用：", "维度：" };

        /// <summary>下拉识别：2..12 项且全部标签共同一白名单前缀（类别：/颜色：/费用：/维度：）。
        /// 响应窗标签=卡名、抉择标签=自由文案——不撞白名单；混前缀不放行（引擎两段式单档单请求，
        /// 收紧杜绝未来误撞）。</summary>
        private static bool IsChoiceDropdown(IReadOnlyList<string> labels)
        {
            if (labels == null || labels.Count < 2 || labels.Count > 12) return false;
            string common = null;
            foreach (var l in labels)
            {
                if (string.IsNullOrEmpty(l)) return false;
                string hit = null;
                foreach (var p in ChoicePrefixes)
                    if (l.StartsWith(p)) { hit = p; break; }
                if (hit == null) return false;
                if (common == null) common = hit;
                else if (common != hit) return false;
            }
            return true;
        }

        /// <summary>下拉单选（Select/Dropdown）：按引擎序 ClearOptions+重填（value=0=预设默认——
        /// 引擎侧已把预置排位 0），btn-select=确认；超时/AI 兜底取 0（与卡列表 AutoPick 对齐）。
        /// 占窗语义同 Run（_busy/IsOpen/看门狗/Cancel 口径）；无候选实例/面片/收起口。</summary>
        private async UniTask<List<int>> RunChoice(IReadOnlyList<string> labels, string title, string hint, float timeoutSeconds)
        {
            _onWindowNeedsSpace?.Invoke(); // Select 窗被下拉占用——Information 让位（需求4 同族）
            bool regionWasActive = _region.gameObject.activeSelf;
            if (_inputStr != null && _inputStr.gameObject.activeSelf) _inputStr.gameObject.SetActive(false);
            if (_btnHide != null) _btnHide.gameObject.SetActive(false); // 下拉模式无候选条可收起

            _region.gameObject.SetActive(true);
            _labelNumNode.SetActive(true);
            _viewport.gameObject.SetActive(true); // 候选条区域显隐归各开窗口（2026-12-15 label-num 与 cards 平级）
            _dropdown.gameObject.SetActive(true);
            _dropdown.ClearOptions();
            var opts = new List<string>(labels.Count);
            for (int i = 0; i < labels.Count; i++) opts.Add(labels[i]);
            _dropdown.AddOptions(opts);
            _dropdown.SetValueWithoutNotify(0);
            _dropdown.RefreshShownValue();
            string head = string.IsNullOrWhiteSpace(hint) ? title : hint;
            _labelNum.text = (string.IsNullOrWhiteSpace(head) ? "请选择" : head) + "——下拉选择后点「确认」";

            _busy = true; // 占窗互斥（Run 同款；引擎侧反问串行，重入兜底）
            IsOpen = true;
            OpenSinceRealtime = Time.realtimeSinceStartup;
            var tcs = new UniTaskCompletionSource<List<int>>();
            _activeTcs = tcs; // Cancel 外部收口挂点（空表→调用方按 0 兜底，与超时同义）
            _btnSelect.onClick.RemoveAllListeners();
            _btnSelect.onClick.AddListener(() => tcs.TrySetResult(new List<int> { _dropdown.value }));
            _btnSelect.gameObject.SetActive(true);

            float seconds = timeoutSeconds > 0f ? timeoutSeconds : 60f;
            var timeoutTask = UniTask.Delay(TimeSpan.FromSeconds(seconds))
                .ContinueWith(() => (List<int>)null);
            var (win, uiResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            List<int> result = win == 0 ? uiResult : null;
            if (result == null) result = new List<int> { 0 }; // 超时=默认档（AutoPick 取 0 对齐）

            _btnSelect.onClick.RemoveAllListeners();
            _activeTcs = null;
            _dropdown.gameObject.SetActive(false);
            _region.gameObject.SetActive(regionWasActive);
            IsOpen = false;
            OpenSinceRealtime = 0f;
            _busy = false;
            return result;
        }

        public async UniTask<int> SelectOneAsync(Player chooser, IReadOnlyList<string> options,
            string title, float timeoutSeconds)
        {
            var picked = await SelectIndicesAsync(options, 1, 1, title, "", false, timeoutSeconds);
            return picked != null && picked.Count > 0 ? picked[0] : 0;
        }

        // ==================== 文本反问（2026-10-31 阶段C：卡名宣言等开放集输入） ====================

        /// <summary>ITargetSelectorEx 文本口：Select 窗内 label-str 输入（2026-11-03 改版——prefab
        /// 缺节点或选择条在身时退回模态弹窗），中文输入法随 TMP_InputField 标准内容类型可用。
        /// 超时自持（Ex 契约）——到点按取消收口返回 null
        ///（TargetSelectionService 口径：取消/超时=效果不结算、费用不退）。</summary>
        public async UniTask<string> SelectTextAsync(Player chooser, string title, string defaultValue,
            int maxLen, float timeoutSeconds)
        {
            return await PromptTextAsync(title, defaultValue, maxLen, timeoutSeconds);
        }

        /// <summary>文本反问窗（网络客户端反问复用同一实现——BattleScreen.NetOnTextRequest）。
        /// 返回玩家输入（原样，收口在 RequestTextAsync/TryCompleteText）；null=取消/超时。
        /// 2026-11-03 Select 窗改版：label-str（TMP_InputField）窗口内输入+btn-select 确认（回车
        /// 同效）取代旧 UiKit.ModalBox 弹窗；prefab 缺 label-str 或选择条在身（_busy——窗面共享
        /// label-num/btn-select 不可并行）退回旧模态。在途态入 _activeText* 记账，ForceIdle
        /// 跨局清算一并收口。</summary>
        public async UniTask<string> PromptTextAsync(string title, string defaultValue, int maxLen, float timeoutSeconds)
        {
            if (_region == null) return null; // 无宿主（极端：屏已拆）：按取消收口
            if (_busy || _inputStr == null || _labelNumNode == null || _labelNum == null || _btnSelect == null
                || _viewport == null)
                return await PromptTextModalAsync(title, defaultValue, maxLen, timeoutSeconds); // 选择条共存口径保留——独立弹窗不抢窗面
            return await RunTextInputAsync(title, defaultValue, maxLen, timeoutSeconds);
        }

        /// <summary>窗口内文本输入（Select/label-str）：激活 Select 节点+label-num 写
        /// 提示；btn-select=确认（此路径无 _busy，btn-select 无在途监听可安全接管）；空输入确认=
        /// 取消（口径沿用：取消/超时=效果不结算、费用不退）。收尾全量还原。</summary>
        private async UniTask<string> RunTextInputAsync(string title, string defaultValue, int maxLen, float timeoutSeconds)
        {
            _onWindowNeedsSpace?.Invoke(); // Select 窗被文本输入占用——Information 让位（需求4 同族）
            bool regionWasActive = _region.gameObject.activeSelf;
            bool dropdownWas = _dropdown != null && _dropdown.gameObject.activeSelf;
            if (_dropdown != null) _dropdown.gameObject.SetActive(false);
            if (_btnHide != null) _btnHide.gameObject.SetActive(false); // 文本模式无候选条可收起

            _region.gameObject.SetActive(true);
            _labelNumNode.SetActive(true);
            _viewport.gameObject.SetActive(true); // 候选条区域显隐归各开窗口（2026-12-15 label-num 与 cards 平级）
            _inputStr.gameObject.SetActive(true);
            _inputStr.text = defaultValue ?? "";
            if (maxLen > 0) _inputStr.characterLimit = maxLen;
            _inputStr.interactable = true;
            string head = string.IsNullOrWhiteSpace(title) ? "请输入宣言的卡名" : title;
            _labelNum.text = head + "——输入后点「确认」或回车；留空/超时=本次不结算（费用不退）";

            var tcs = new UniTaskCompletionSource<string>();
            _activeTextTcs = tcs;
            void Confirm() => tcs.TrySetResult(_inputStr.text);
            _btnSelect.onClick.RemoveAllListeners(); // 无 _busy 在途监听（Run/RunChoice 收尾已清）——安全接管
            _btnSelect.onClick.AddListener(Confirm);
            _btnSelect.gameObject.SetActive(true);
            _inputStr.onSubmit.RemoveAllListeners();
            _inputStr.onSubmit.AddListener(_ => Confirm()); // 回车确认（onSubmit 仅回车触发，失焦不收口）
            _inputStr.ActivateInputField(); // 直接落焦——免一次点击（IME 随激活拉起）

            float seconds = timeoutSeconds > 0f ? timeoutSeconds : 120f;
            var timeoutTask = UniTask.Delay(TimeSpan.FromSeconds(seconds))
                .ContinueWith(() => (string)null);
            var (win, uiResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            _activeTextTcs = null;

            _inputStr.onSubmit.RemoveAllListeners();
            _inputStr.DeactivateInputField();
            _inputStr.gameObject.SetActive(false);
            _btnSelect.onClick.RemoveAllListeners();
            _btnSelect.gameObject.SetActive(false);
            if (dropdownWas && _dropdown != null) _dropdown.gameObject.SetActive(true);
            _region.gameObject.SetActive(regionWasActive);
            return win == 0 ? uiResult : null; // 超时=取消（TargetSelectionService 口径）
        }

        /// <summary>旧模态文本弹窗（2026-10-31 阶段C 原实现——2026-11-03 起为退化路径：prefab 缺
        /// label-str 或选择条在身时的兜底）。返回玩家输入；null=取消/超时。</summary>
        private async UniTask<string> PromptTextModalAsync(string title, string defaultValue, int maxLen, float timeoutSeconds)
        {
            var canvas = _region.GetComponentInParent<Canvas>();
            if (canvas == null) return null;
            var host = (RectTransform)canvas.transform; // 根画布：置顶兄弟序盖全场

            var modal = UiKit.ModalBox(host, string.IsNullOrWhiteSpace(title) ? "请输入" : title, width: 520f);
            UiKit.Size(UiKit.Label("hint", modal.Panel,
                "输入卡名后点「确认」；点「取消」或留空则本次效果不结算（已支付的费用不退）。",
                13, UiStyle.TextHint, wrap: true), fw: 1f);
            var input = UiKit.InputField("input", modal.Panel, "请输入卡名（支持中文输入法）",
                defaultValue ?? "", width: 480f);
            if (maxLen > 0) input.characterLimit = maxLen;

            var tcs = new UniTaskCompletionSource<string>();
            var bar = UiKit.Row("bar", modal.Panel, spacing: 10f);
            bar.GetComponent<HorizontalLayoutGroup>().childAlignment = TextAnchor.MiddleRight;
            UiKit.Button("btn-cancel", bar, "取消", () => tcs.TrySetResult(null));
            UiKit.Button("btn-ok", bar, "确认", () => tcs.TrySetResult(input.text),
                bg: UiStyle.BtnPrimary, fg: UiStyle.White);
            _activeTextTcs = tcs;
            _activeTextModal = modal;

            input.ActivateInputField(); // 直接落焦——免一次点击（IME 随激活拉起）

            float seconds = timeoutSeconds > 0f ? timeoutSeconds : 120f;
            var timeoutTask = UniTask.Delay(TimeSpan.FromSeconds(seconds))
                .ContinueWith(() => (string)null);
            var (win, uiResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            _activeTextTcs = null;
            _activeTextModal = null;
            modal.Close();
            return win == 0 ? uiResult : null; // 超时=取消（TargetSelectionService 口径）
        }

        // ==================== 区域分组与隔断（2026-11-15 规格·目标选择窗_区域分区与隔断） ====================

        /// <summary>呈现条目：候选卡或区域隔断。候选条目携带引擎候选下标（CandidateIndex）——
        /// 显示序与候选序解耦（分组重排只影响呈现），回传仍按候选下标升序，引擎侧
        /// TargetSelectionService.MapIndices 语义不变。</summary>
        private sealed class PickEntry
        {
            public bool IsIsolation;        // true=隔断（Isolation 模板实例，不参与选择/计数/面片/波）
            public int CandidateIndex = -1; // 引擎候选下标（隔断恒 -1）
            public CardOverlayItem Item;    // 候选卡面（隔断 null）
            public string LeftLabel;        // 隔断左列标签（null=隐藏该列——首端隔断）
            public string RightLabel;       // 隔断右列标签（null=隐藏该列——尾端隔断）
        }

        /// <summary>分组桶（呈现侧轻量投影）：引擎 TargetZoneGroup 的标签+下标（2026-11-15
        /// 共享规格 v0.2 §3——分组规则已上移 TargetZoneGrouping 单一源，本地不再实现判定）。</summary>
        private sealed class PickGroup
        {
            public string Label;   // 「归属字+区域字」标签（引擎侧拼好）
            public readonly List<int> Indices = new List<int>();
        }

        /// <summary>把候选组装成呈现条目（分组=引擎 request.ZoneGroups 同一源；Chooser 视角）：
        /// 单组或隔断模板缺失=平铺不插隔断（静默退化，规格 §7）；多组=首端隔断只写右列、
        /// 组间左右都写（左=前组/右=后组）、尾端只写左列。组序/标签由引擎排序携带；
        /// 组内保持引擎候选原序；null ZoneGroups（未计算/旧路径）=平铺（视觉同旧单组退化）。</summary>
        private List<PickEntry> BuildPickEntries(TargetSelectionRequest request, IReadOnlyList<CardOverlayItem> items)
        {
            var groups = new List<PickGroup>();
            foreach (var zg in request.ZoneGroups ?? new List<CardCore.TargetZoneGroup>())
            {
                if (zg?.Indices == null || zg.Indices.Count == 0) continue;
                groups.Add(new PickGroup { Label = zg.Label });
                foreach (var idx in zg.Indices) groups[groups.Count - 1].Indices.Add(idx);
            }

            var entries = new List<PickEntry>(items.Count);
            if (groups.Count <= 1 || _isolationTemplate == null)
            {
                for (int i = 0; i < items.Count; i++)
                    entries.Add(new PickEntry { CandidateIndex = i, Item = items[i] });
                return entries;
            }
            entries.Add(new PickEntry { IsIsolation = true, RightLabel = groups[0].Label }); // 首端：只留右列
            for (int gi = 0; gi < groups.Count; gi++)
            {
                if (gi > 0) // 组间：左=前一组、右=后一组
                    entries.Add(new PickEntry { IsIsolation = true, LeftLabel = groups[gi - 1].Label, RightLabel = groups[gi].Label });
                for (int k = 0; k < groups[gi].Indices.Count; k++)
                {
                    int idx = groups[gi].Indices[k];
                    entries.Add(new PickEntry { CandidateIndex = idx, Item = items[idx] });
                }
            }
            entries.Add(new PickEntry { IsIsolation = true, LeftLabel = groups[groups.Count - 1].Label }); // 尾端：只留左列
            return entries;
        }

        // ==================== 选择面装配与驱动 ====================

        private async UniTask<List<int>> Run(List<PickEntry> entries,
            IReadOnlyList<(uint id, int x, int z)?> reticles,
            int min, int max, string title, float timeoutSeconds,
            string prompt = null, bool allowCancel = false)
        {
            int candidateCount = 0; // 候选条目数（隔断不计——计数/兜底/面片登记全按它，规格 §5.3）
            for (int i = 0; i < entries.Count; i++) if (!entries[i].IsIsolation) candidateCount++;
            bool usable = _region != null && _labelNum != null && _btnSelect != null
                && _content != null && _template != null && candidateCount > 0 && max > 0;
            if (!usable || _busy) return AutoPick(candidateCount, min); // 缺节点/重入：退化自动选

            if (_previewActive) ClosePreview(); // 真实目标选择开窗——「渲染目标选择」自动让位（2026-10-26 用户定案）
            _onWindowNeedsSpace?.Invoke(); // Select 窗被选择占用——Information 让位（2026-11-03 需求4：连锁/响应同径）
            _busy = true;
            IsOpen = true;
            OpenSinceRealtime = Time.realtimeSinceStartup;
            _min = min;
            _max = max;
            _title = string.IsNullOrWhiteSpace(title) ? null : title;
            _picked.Clear();
            bool regionWasActive = _region.gameObject.activeSelf;

            _labelNumNode.SetActive(true); // 面板本体（TMP 在子节点上——须控面板而非文本节点）
            _viewport.gameObject.SetActive(true);
            if (_btnHide != null) // 收起口复位（2026-11-03 需求5）：开窗从显示态起，label 回「隐藏」
            {
                _btnHide.gameObject.SetActive(true);
                if (_btnHideLabel != null) _btnHideLabel.text = "隐藏";
            }
            _btnSelect.gameObject.SetActive(false);
            _region.gameObject.SetActive(true);
            _prompt = string.IsNullOrWhiteSpace(prompt) ? null : prompt;
            _onCancelAvailable?.Invoke(allowCancel); // 主动效果可取消=宿主亮「取消」键（提示已并入 label-num）
            if (_scroll != null)
                _scroll.horizontalNormalizedPosition = 0f; // 新一轮从最左起（ScrollRect 在 cards 或 Select 根——2026-12-15）
            _btnSelect.onClick.RemoveAllListeners();

            ClearInstances();
            _frames.Clear();
            for (int i = 0; i < candidateCount; i++) _frames.Add(null); // 按候选下标索引预填（2026-11-15 分组规格：
            // 显示序与候选下标解耦——BuildCard 按下标写入，隔断不占帧位）

            // 红瞄准面片（2026-10-16 晚定案·选中才上盘）：开窗只登记不上盘，选中/取消选中随 Toggle 对拍 Show/Hide
            _reticles = reticles != null ? CopyReticles(reticles, candidateCount) : null;
            if (_reticles != null)
            {
                int onBoard = 0;
                for (int i = 0; i < _reticles.Length; i++) if (_reticles[i].HasValue) onBoard++;
                Debug.Log($"[RegionTarget] 选择窗开：候选{candidateCount} 其中带地块{onBoard}——瞄准面片选中才上盘（现 {BattleTargetReticle.Count}），候选波逐帧补点亮（现 GlowOn={BattleTileFx.GlowOn}）");
            }

            var tcs = new UniTaskCompletionSource<List<int>>();
            _activeTcs = tcs; // Cancel 外部收口挂点（2026-10-16）
            int isolationSeq = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e.IsIsolation) BuildIsolation(e, isolationSeq++);
                else BuildCard(e.CandidateIndex, e.Item, tcs);
            }
            RefreshLabel();
            _btnSelect.onClick.AddListener(() =>
            {
                if (_picked.Count >= _min && _picked.Count <= _max) tcs.TrySetResult(Sorted());
            });

            // 超时自持（Ex 契约）：到点取当前有效选择，不足 min 则代选前 min 个
            float seconds = timeoutSeconds > 0f ? timeoutSeconds : 60f;
            var timeoutTask = UniTask.Delay(TimeSpan.FromSeconds(seconds))
                .ContinueWith(() => (List<int>)null);
            // 候选波逐帧补点亮（2026-11-01 用户定案：可选区域候选提示沿用生物可行动同款扩散波）：
            // 逐帧原因同 BattleCellPicker——对账 Apply 开头 BattleTileFx.ClearAll 会清波，须持续回补；
            // 候选等同己方蓝口径（SetUnitGlow 默认档），选中标记仍走红瞄准贴片两不冲突
            while (!tcs.Task.Status.IsCompleted() && !timeoutTask.Status.IsCompleted())
            {
                PaintCandidateWaves();
                await UniTask.Yield();
            }
            var (win, uiResult, timeoutResult) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            List<int> result = win == 0 ? uiResult : null;
            if (result == null)
                result = _picked.Count >= _min && _picked.Count <= _max
                    ? Sorted() : AutoPick(candidateCount, _min);

            // 收尾：清实例+清面片+清候选波+Select 复位进入前活跃态
            _btnSelect.onClick.RemoveAllListeners();
            ClearInstances();
            _frames.Clear();
            if (_reticles != null) // 按登记逐 id 撤（2026-10-18 改：ClearAll 会连坐攻击链瞄准贴片——
                for (int i = 0; i < _reticles.Length; i++) // 连锁响应开窗时 CombatChoreographer 的贴片不受本窗关合影响）
                    if (_reticles[i].HasValue)
                    {
                        BattleTargetReticle.Hide(_reticles[i].Value.id);
                        BattleTileFx.ClearUnitGlow(_reticles[i].Value.x, _reticles[i].Value.z); // 撤候选波（2026-11-01）——真可行动单位随下个对账自动复原
                    }
            _reticles = null;
            _region.gameObject.SetActive(regionWasActive);
            IsOpen = false;
            OpenSinceRealtime = 0f;
            _busy = false;
            _activeTcs = null;
            _prompt = null;
            _onCancelAvailable?.Invoke(false); // 关窗收取消键（仅本屏亮出的才收——2026-10-16 定案沿用）
            if (_btnHide != null) _btnHide.gameObject.SetActive(false); // 收起口随窗收（不外泄到浏览/预览态）
            _viewport.gameObject.SetActive(true); // 收起态不外泄——下次开窗/预览从显示态起
            return result;
        }

        // ==================== 牌库标记预览（2026-10-26 诅咒/祝福·复用选择条的非交互显示面） ====================

        /// <summary>开牌库预览条（宿主=BattleScreen.OpenDeckPreview）：label-num 写标题（无 (x/y)
        /// 计数）、viewport 列全卡面、btn-select 恒藏——非交互展示，即用户口径的「渲染目标选择」。
        /// 与真实选择互斥：_busy 选择在身时静默不开；重复开=先清旧再装配。Select
        /// 活跃态记忆还原与 Run 同款；真实选择 Run() 开窗时自动让位收起。</summary>
        public void ShowPreview(string title, IReadOnlyList<CardOverlayItem> items)
        {
            if (_region == null || _labelNum == null || _viewport == null || _content == null
                || _template == null || _btnSelect == null) return;
            if (_busy || items == null || items.Count == 0) return; // 真实选择在身/空表不开
            ClosePreview();
            _onWindowNeedsSpace?.Invoke(); // Select 窗被预览占用——Information 让位（2026-11-03 需求4 同族）

            _previewActive = true;
            _previewRegionWasActive = _region.gameObject.activeSelf;
            _labelNumNode.SetActive(true);
            _labelNum.text = string.IsNullOrWhiteSpace(title) ? "牌库 · 被标记的卡" : title;
            _viewport.gameObject.SetActive(true);
            _btnSelect.gameObject.SetActive(false); // 预览无确认语义——确定键恒藏
            if (_btnHide != null) _btnHide.gameObject.SetActive(false); // 预览非交互——收起口同藏
            _region.gameObject.SetActive(true);
            if (_scroll != null)
                _scroll.horizontalNormalizedPosition = 0f; // 与 Run 同拍从最左起
            ClearInstances();
            for (int i = 0; i < items.Count; i++) BuildPreviewCard(i, items[i]);
        }

        /// <summary>收预览条：清实例+还原 Select 活跃态。未开=无操作（幂等）。</summary>
        public void ClosePreview()
        {
            if (!_previewActive) return;
            _previewActive = false;
            ClearInstances();
            _region.gameObject.SetActive(_previewRegionWasActive);
        }

        /// <summary>预览卡面：BuildCard 去交互版——无选中框/无点击 Button（纯展示）。
        /// 2026-10-30：候选卡按 AHandCard 战场尺寸渲染（ApplyBattleFaceScale 单源）。</summary>
        private void BuildPreviewCard(int idx, CardOverlayItem item)
        {
            var rt = UnityEngine.Object.Instantiate(_template, _content, false);
            rt.gameObject.SetActive(true);
            rt.name = "preview-" + idx;
            HandFanView.ApplyBattleFaceScale(rt);
            var cost = rt.Find("cost");
            if (cost != null) cost.gameObject.SetActive(false);
            var btnLayer = rt.Find("btn");
            if (btnLayer != null) btnLayer.gameObject.SetActive(false);
            var face = rt.gameObject.AddComponent<ACardView>();
            face.Bind();
            face.Apply(item, CardOverlayLayout.Full);
        }

        /// <summary>实例化一张候选卡：去 cost 费用行/btn 层，ACardView 全卡面 + 根 Button 点击切换。
        /// 2026-10-30：按 AHandCard 战场尺寸渲染（ApplyBattleFaceScale 单源）。</summary>
        /// <summary>实例化一个区域隔断（2026-11-15 规格·Isolation 模板）：左右两列竖排标签写
        /// 邻组「归属×区域」名（null=隐藏该列——首端只留右列/尾端只留左列）。纯展示不可交互：
        /// 不挂 Button/ACardView/Outline、不进 _picked/_frames、根 Image 关 raycast（prefab 漏改
        /// 兜底）；排版（竖排/字号/宽100）全由预制体携带，代码只写 text 与 SetActive。</summary>
        private void BuildIsolation(PickEntry entry, int seq)
        {
            var rt = UnityEngine.Object.Instantiate(_isolationTemplate, _content, false);
            rt.gameObject.SetActive(true);
            rt.name = "isolation-" + seq;
            var img = rt.GetComponent<Image>();
            if (img != null) img.raycastTarget = false;
            BindIsolationColumn(rt.Find("Left"), entry.LeftLabel);
            BindIsolationColumn(rt.Find("Right"), entry.RightLabel);
        }

        /// <summary>隔断单列绑定：label=null 隐藏该列（端点隔断），否则写文本并显示；
        /// 预制体缺列节点=静默跳过（不生成替代 UI）。</summary>
        private static void BindIsolationColumn(Transform node, string label)
        {
            if (node == null) return;
            if (label == null) { node.gameObject.SetActive(false); return; }
            node.gameObject.SetActive(true);
            var t = node.GetComponentInChildren<TMP_Text>(true);
            if (t != null) t.text = label;
        }

        private void BuildCard(int idx, CardOverlayItem item, UniTaskCompletionSource<List<int>> tcs)
        {
            var rt = UnityEngine.Object.Instantiate(_template, _content, false);
            rt.gameObject.SetActive(true);
            rt.name = "pick-" + idx;
            HandFanView.ApplyBattleFaceScale(rt);
            var cost = rt.Find("cost");
            if (cost != null) cost.gameObject.SetActive(false);
            var btnLayer = rt.Find("btn");
            if (btnLayer != null) btnLayer.gameObject.SetActive(false);
            var rootImg = rt.GetComponent<Image>();
            if (rootImg != null) rootImg.raycastTarget = true; // 2026-11-03 角色候选点不到修复：ACard 根
            // Image 烘焙 raycastTarget=0，而角色占位卡类型块/行区全隐=整卡无射线命中（看得到点不到）；
            // 统一开根底图射线=全卡可点（普通卡无行为差异——子块命中与根命中同冒泡到根 Button）

            var face = rt.gameObject.AddComponent<ACardView>();
            face.Bind();
            face.Apply(item, CardOverlayLayout.Full);

            // 选中高亮（2026-11-09 用户定案）：退役代码创建的 sel-frame 外扩底图——改开关
            // ACard 根烘焙的 Outline（红描边，prefab 默认关）：未选恒关、选中亮（单选互斥同拍清）。
            // 模板缺 Outline 时高亮缺位不炸（null 占位，点击/瞄准面片照常）。
            var outline = rt.GetComponent<Outline>();
            if (outline != null) outline.enabled = false;
            _frames[idx] = outline; // 按候选下标写入（Run 预填 null 对齐——隔断不占帧位，规格 §6.1）

            var btn = rt.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() =>
            {
                Toggle(idx);
                RefreshLabel();
            });
        }

        private void Toggle(int idx)
        {
            if (_picked.Contains(idx))
            {
                _picked.Remove(idx);
                if (_frames[idx] != null) _frames[idx].enabled = false;
                SyncReticles();
                return;
            }
            // 已满额：取消**最早**选中的，再加入刚才点击的（2026-11-15 用户定案——省掉
            // “先取消再重选”的两次点击；单选档同样适用，等价于直接换选）。
            if (_max > 0 && _picked.Count >= _max)
            {
                int oldest = _picked[0];
                _picked.RemoveAt(0);
                if (_frames[oldest] != null) _frames[oldest].enabled = false;
            }
            _picked.Add(idx);
            if (_frames[idx] != null) _frames[idx].enabled = true;
            SyncReticles();
        }

        /// <summary>面片与 _picked 全量对拍（选中=上盘/取消=下盘；含单选互斥同帧生效——被清的也下盘）。</summary>
        private void SyncReticles()
        {
            if (_reticles == null) return;
            for (int i = 0; i < _reticles.Length; i++)
                if (_reticles[i].HasValue)
                {
                    var r = _reticles[i].Value;
                    if (_picked.Contains(i)) BattleTargetReticle.Show(r.id, r.x, r.z);
                    else BattleTargetReticle.Hide(r.id);
                }
        }

        /// <summary>候选地块扩散波补点亮（2026-11-01 开窗期逐帧·生物可行动同款）：_reticles 有值的
        /// 候选=场上单位格/角色格（单位经 boardCellOf、角色经 roleCellOf 注入定位）；纯选项路径
        ///（_reticles==null）无实体不画。</summary>
        private void PaintCandidateWaves()
        {
            if (_reticles == null) return;
            for (int i = 0; i < _reticles.Length; i++)
                if (_reticles[i].HasValue)
                    BattleTileFx.SetUnitGlow(_reticles[i].Value.x, _reticles[i].Value.z);
        }

        // ==================== 战场目标箭头（2026-12-20 补充：效果来源→指针，召唤选格同款交互） ====================

        /// <summary>关窗/强制收口的盘面标记清理：按 _reticles 登记逐 id 撤红面片、逐格熄候选波，再收目标箭头
        /// 并置空登记。逐 id 撤而非 ClearAll——后者会连坐攻击链瞄准贴片（2026-10-18 口径保留）。
        /// 幂等：RunEntitySelection 正常收尾与 ForceIdle 孤悬清算都走本口，重复调用无副作用。</summary>
        private void HideBoardMarks()
        {
            if (_reticles != null)
                for (int i = 0; i < _reticles.Length; i++)
                    if (_reticles[i].HasValue)
                    {
                        BattleTargetReticle.Hide(_reticles[i].Value.id);
                        BattleTileFx.ClearUnitGlow(_reticles[i].Value.x, _reticles[i].Value.z);
                    }
            _reticles = null;
            _aimArrow.Hide();
            _aimOriginCell = null;
            _aimAllowCancel = false;
        }

        /// <summary>格是否为本轮盘面候选（BattleScreen 路由与箭头悬停合法性同源判据）。</summary>
        private bool IsBoardCandidate(int x, int z)
        {
            for (int i = 0; i < _boardCandidates.Count; i++)
                if (_boardCandidates[i].x == x && _boardCandidates[i].z == z) return true;
            return false;
        }

        /// <summary>箭头起点格=效果发出者（PromptSource）所在格：角色→角色格（roleCellOf）、场上卡→
        /// 所在格（boardCellOf，宿主按 Zone.Battlefield 闸）；无格（手牌施放/未定位）回落**选择方**
        /// 角色格（法术从施放者拉出）；再缺（联机无角色格注入）回落本地己方角色格布局常量。</summary>
        private (int x, int z) ResolveAimOrigin(Entity source, Player chooser)
        {
            if (source is Player sp && _roleCellOf != null && _roleCellOf(sp) is { } spCell) return spCell;
            if (source is Card sc && _boardCellOf != null && _boardCellOf(sc) is { } scCell) return scCell;
            if (chooser != null && _roleCellOf != null && _roleCellOf(chooser) is { } chCell) return chCell;
            return BoardLayout.CharacterCell(0);
        }

        /// <summary>本帧瞄准表现：箭头自效果来源格拉向指针地面投影；指针所在格是候选=绿（可确认），
        /// 否则黄（放地/入场同皮肤，BattleCellPicker 口径）。指针压 UI 或触摸未进入滑动时隐藏
        ///（触摸无悬停——滑动探索期才显箭身）。格射线与编舞器/选格器同源（CombatChoreographer.RaycastCell）。</summary>
        private void PaintAimArrow()
        {
            if (!_aimOriginCell.HasValue || !_boardSelectionActive) return;
            if (!BattleBoardGrid.Ready) { _aimArrow.Hide(); return; }
            var cam = BattleStageDirector.WorldCam;
            if (cam == null) { _aimArrow.Hide(); return; }
            BattlePointer.Sample(); // 同帧幂等（BattleScreen 轮询已采则复用）
            bool touch = BattlePointer.TouchTracked;
            if (BattlePointer.OverUI || (touch && !BattlePointer.SlideActive)) { _aimArrow.Hide(); return; }
            var aim = BattlePointer.AimPoint;
            bool valid = CombatChoreographer.RaycastCell(cam, aim, out int x, out int z) && IsBoardCandidate(x, z);
            if (!CombatChoreographer.MouseGroundPoint(cam, aim, out Vector3 aimPt)) { _aimArrow.Hide(); return; }
            _aimArrow.Show(_aimOriginWorld, aimPt, valid ? BattleAttackArrow.ValidSkin : BattleAttackArrow.PlaceSkin);
        }

        /// <summary>按候选数定长拷贝（防外部数组复用跨窗串号；越界截断）。</summary>
        private static (uint id, int x, int z)?[] CopyReticles(IReadOnlyList<(uint id, int x, int z)?> src, int count)
        {
            var r = new (uint id, int x, int z)?[count];
            for (int i = 0; i < count && i < src.Count; i++) r[i] = src[i];
            return r;
        }

        private void RefreshLabel()
        {
            // 2026-10-17 提示并入：提示全文（效果文/响应说明）优先，空回落标题（如「回合结束，手牌超出
            // 7张，请选择丢弃」——标题即"在为什么选目标"），再空回落通用文案；计数（x/y）同面板尾随
            // 富文本（2026-11-30 着色定案）：提示可携带分支条件黄/奖励绿/代价红标签——写前确保 TMP 开富文本
            //（prefab 缺省不受控，UiKit.Label 关闭先例），关着会裸显 <color> 标签
            _labelNum.richText = true;
            string head = _prompt ?? (string.IsNullOrWhiteSpace(_title) ? "目标数量" : _title);
            _labelNum.text = $"{head}（{_picked.Count}/{_max}）";
            bool ready = _picked.Count >= _min && _picked.Count <= _max;
            if (_btnSelect.gameObject.activeSelf != ready) _btnSelect.gameObject.SetActive(ready);
        }

        private List<int> Sorted()
        {
            var r = new List<int>(_picked);
            r.Sort();
            return r;
        }

        private static List<int> AutoPick(int count, int min)
        {
            var r = new List<int>();
            for (int i = 0; i < min && i < count; i++) r.Add(i);
            return r;
        }

        /// <summary>清 content 下全部实例（烘焙在 content 内的 ACard/Isolation 模板本体保留；
        /// 2026-12-15 起 ACard 模板可回落 ACard.prefab 资产，此时 content 下清空）。</summary>
        private void ClearInstances()
        {
            for (int i = _content.childCount - 1; i >= 0; i--)
            {
                var t = _content.GetChild(i);
                if (ReferenceEquals(t, _template)) continue;
                if (_isolationTemplate != null && ReferenceEquals(t, _isolationTemplate)) continue;
                Destroy(t.gameObject);
            }
        }

        private static void Destroy(GameObject go)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
