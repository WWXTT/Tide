using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.Serialization;
using GameBoard;
using Tide.HotUpdate;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// Information 区域卡查阅窗（2026-11-03 战场UI改版；2026-12-15 Select 浏览面板删除后统一承接
    /// 全部区域查阅——除外/牌组/手牌、地牌格与发动中栈源；2026-12-26 D7 恢复「阵亡格」入口——
    /// 点有阵亡记录的空格列该格双方阵亡记录全卡面（复用 ACard 模板/ACardView；不运行时拼 UI））：BattleUI.prefab 的 Information 节点
    /// （btn-hide + viewport/content/ACard 模板——用户烘焙，与 Select 同位同尺寸）。点除外/
    /// 有地牌的元素格列出该区域卡（非交互全卡面，BattleFaceScale 战场尺寸）：
    /// - btn-hide=整窗关闭（区别于 Select 的 btn-hide 收 viewport 不关窗）；
    /// - 与 Select 的互斥由屏侧收口（BattleScreen）：Select 被选择/文本/下拉/预览占用或
    ///   btn-hide 切回显示时关本窗（onWindowNeedsSpace）；选择面开着且 viewport 未收起时
    ///   区域点击不开本窗；3D 接管态（守卫/选格/攻击箭头）本窗让位。
    /// 实例池化：查看期间赶上 AI 回合 Refresh 重拉不整池销毁重建。
    /// </summary>
    internal sealed class BattleInformationPanel
    {
        private readonly Func<GameCore> _core;                     // 区域卡重拉（除外/牌组/手牌）
        private readonly Func<int, List<BattleCardView>> _landsOf; // ownerIdx→该方场上地牌（地牌格查阅）
        private readonly Func<int, int, List<BattleCardView>> _deathsAt; // (x,z)→该格阵亡残骸视图（D7 阵亡格查阅；本地/网络同源=_view.DeadUnits）
        private readonly List<ACardView> _pool = new List<ACardView>();

        // 主动产色（2026-11-15 地牌主动横置）：Func 现取——教学/联机/时点态在窗开着时也会变
        private readonly Func<bool> _canGenerateLand; // 显隐闸（本地局+非教学等；时点不置灰，点错由屏侧 toast 解释）
        private readonly Action<int, int> _generateLand; // (x,z)→屏侧 GenerateFromLand（引擎口在屏侧）

        private RectTransform _node;
        private Button _btnHide;
        private Button _btnGenerate; // Information/btn-generate：地牌格窗内【生成】（2026-11-15 烘焙节点）
        private RectTransform _content;
        private RectTransform _template;
        private TMP_Text _labelTitle; // Information/label-title：区域名+张数（2026-11-03 用户补建）
        private GameObject _cardPrefab; // 模板缺失时的 ACard.prefab 直载回落

        // 当前展示来源（Refresh 对账重拉用；两来源互斥）
        private Zone? _zone;
        private Player _zoneOwner;
        private int _landOwnerIdx = -1, _landX, _landZ;
        private Player _activationOwner; // 发动中（栈上待结算条目的源卡）
        private bool _activationActive;
        private bool _deathsActive;      // 阵亡格查阅（2026-12-26 D7）：_deathX/_deathZ 为被点原格
        private int _deathX = -1, _deathZ = -1;
        private bool _ownerIsOpp;

        public bool IsOpen => _node != null && _node.gameObject.activeSelf;

        public BattleInformationPanel(Func<GameCore> core, Func<int, List<BattleCardView>> landsOf,
            Func<bool> canGenerateLand = null, Action<int, int> generateLand = null,
            Func<int, int, List<BattleCardView>> deathsAt = null)
        {
            _core = core;
            _landsOf = landsOf;
            _canGenerateLand = canGenerateLand;
            _generateLand = generateLand;
            _deathsAt = deathsAt;
        }

        /// <summary>装配（prefab 用户节点：btn-hide/viewport/content/ACard 模板）。默认隐藏。</summary>
        public void Build(RectTransform node)
        {
            _node = node;
            if (_node == null) return;
            _btnHide = _node.Find("btn-hide")?.GetComponent<Button>();
            _content = _node.Find("viewport/content") as RectTransform;
            _template = _node.Find("viewport/content/ACard") as RectTransform;
            if (_btnHide != null)
            {
                _btnHide.onClick.RemoveAllListeners();
                _btnHide.onClick.AddListener(Close);
                var lbl = _btnHide.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.text = "关闭"; // 文案回写防烘焙漂移（BindBattleButton 同惯例）
            }
            if (_template != null) _template.gameObject.SetActive(false); // 只做克隆源，不参与展示
            var titleNode = _node.Find("label-title");
            _labelTitle = titleNode != null ? titleNode.GetComponentInChildren<TMP_Text>(true) : null;
            _btnGenerate = _node.Find("btn-generate")?.GetComponent<Button>(); // 【生成】（2026-11-15 主动产色）
            if (_btnGenerate != null)
            {
                _btnGenerate.onClick.RemoveAllListeners();
                _btnGenerate.onClick.AddListener(OnGenerateClicked);
                var lbl = _btnGenerate.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.text = "生成"; // 文案回写防烘焙漂移（btn-hide 同惯例）
                _btnGenerate.gameObject.SetActive(false); // 默认隐藏（RefreshGenerateButton 按来源现算）
            }
            if (_btnHide == null || _content == null)
                Debug.LogError("[Information] prefab 缺节点（btn-hide/viewport/content）——区域查阅窗不可用");
            if (_labelTitle == null)
                Debug.LogWarning("[Information] 缺 label-title——区域名/张数不显示（prefab 2026-11-03 补建节点）");
            if (_btnGenerate == null)
                Debug.LogWarning("[Information] 缺 btn-generate——地牌格主动产色按钮不显示（prefab 2026-11-15 烘焙节点）");
            _node.gameObject.SetActive(false);
        }

        /// <summary>开区域（除外/牌组/手牌）。重复开=按最新来源重列。</summary>
        public void OpenZone(Zone zone, Player owner, bool ownerIsOpp)
        {
            if (_node == null || _content == null) return;
            _zone = zone; _zoneOwner = owner; _ownerIsOpp = ownerIsOpp; _landOwnerIdx = -1;
            _activationActive = false; _activationOwner = null;
            _deathsActive = false; _deathX = _deathZ = -1;
            _node.gameObject.SetActive(true);
            ResetScroll();
            Refresh();
            RefreshGenerateButton();
        }

        /// <summary>开地牌格（ownerIdx 方 x,z 格上的全部地牌）。</summary>
        public void OpenLands(int ownerIdx, int x, int z, bool ownerIsOpp)
        {
            if (_node == null || _content == null) return;
            _zone = null; _zoneOwner = null; _landOwnerIdx = ownerIdx; _landX = x; _landZ = z; _ownerIsOpp = ownerIsOpp;
            _activationActive = false; _activationOwner = null;
            _deathsActive = false; _deathX = _deathZ = -1;
            _node.gameObject.SetActive(true);
            ResetScroll();
            Refresh();
            RefreshGenerateButton();
        }

        /// <summary>开「发动中」（2026-12-15 Select 浏览面板删除后迁移）：列出该方栈上待结算条目的源卡。</summary>
        public void OpenActivation(Player owner, bool ownerIsOpp)
        {
            if (_node == null || _content == null || owner == null) return;
            _zone = null; _zoneOwner = null; _landOwnerIdx = -1;
            _activationOwner = owner; _activationActive = true; _ownerIsOpp = ownerIsOpp;
            _deathsActive = false; _deathX = _deathZ = -1;
            _node.gameObject.SetActive(true);
            ResetScroll();
            Refresh();
            RefreshGenerateButton();
        }

        /// <summary>开阵亡格（2026-12-26 D7）：列该原格双方阵亡记录的全卡面（BattleViewData.DeadUnits 同源；
        /// 原格被活体/地牌占用时点击走活体/地牌优先级，不会进本入口）。刷新对账随屏侧 Refresh 重拉（复活/抹除即消失）。</summary>
        public void OpenDeaths(int x, int z)
        {
            if (_node == null || _content == null) return;
            _zone = null; _zoneOwner = null; _landOwnerIdx = -1;
            _activationActive = false; _activationOwner = null;
            _deathsActive = true; _deathX = x; _deathZ = z;
            _node.gameObject.SetActive(true);
            ResetScroll();
            Refresh();
            RefreshGenerateButton();
        }

        /// <summary>关窗（btn-hide 同口）。来源记账一并清。</summary>
        public void Close()
        {
            if (_node == null || !_node.gameObject.activeSelf) return;
            _node.gameObject.SetActive(false);
            _zone = null; _zoneOwner = null; _landOwnerIdx = -1;
            _activationActive = false; _activationOwner = null;
            _deathsActive = false; _deathX = _deathZ = -1;
            RefreshGenerateButton(); // _node 已关=IsOpen false 必隐藏（显式置隐防下次开残留）
        }

        /// <summary>按来源重拉重列（屏侧 RefreshInformation 联动——查看期间区域变动对账；未开零开销）。
        /// 正背面规则（2026-11-03 定案）：除外/己方手牌=正面；牌组（双方）与对方手牌=隐藏区，
        /// 卡背展示——被展示卡（RevealRules.Exposed）翻正面含状态（指示物芯片随 ACardView 全卡面）。</summary>
        public void Refresh()
        {
            if (!IsOpen || _content == null) return;
            var items = new List<(CardOverlayItem item, bool faceUp)>();
            string what;
            if (_activationActive)
            {
                // 发动中=栈上待结算条目的源卡（原 Select 区域浏览面板的「发动中」分支，
                // 2026-12-15 迁入 Information；引擎 StackEngine.GetEngagedCards 单源不变）。
                var core = _core != null ? _core() : null;
                var engaged = core != null && core.StackEngine != null
                    ? core.StackEngine.GetEngagedCards(_activationOwner) : null;
                what = (_ownerIsOpp ? "对方" : "己方") + "发动中";
                foreach (var c in engaged ?? new List<Card>())
                {
                    if (c == null) continue;
                    var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(c), c, _ownerIsOpp);
                    items.Add((CardOverlayItem.FromHand(view), true));
                }
            }
            else if (_zone.HasValue)
            {
                List<Card> cards = null;
                if (_core != null)
                {
                    try { cards = _core()?.ZoneManager?.GetCards(_zoneOwner, _zone.Value); }
                    catch (KeyNotFoundException) { cards = null; } // 区未初始化=空（ProphecyHandlerUtil 同口径）
                }
                bool hidden = _zone.Value == Zone.Deck || (_zone.Value == Zone.Hand && _ownerIsOpp);
                HashSet<Card> exposed = null;
                if (hidden)
                {
                    var core = _core != null ? _core() : null;
                    if (core != null)
                        exposed = new HashSet<Card>(RevealRules.GetExposedCards(core.ZoneManager, _zoneOwner, _zone.Value));
                }
                what = (_ownerIsOpp ? "对方" : "己方") + ZoneZh(_zone.Value);
                foreach (var c in cards ?? new List<Card>())
                {
                    if (c == null) continue;
                    var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(c), c, _ownerIsOpp);
                    items.Add((CardOverlayItem.FromHand(view), exposed == null || exposed.Contains(c)));
                }
            }
            else if (_landOwnerIdx >= 0 && _landsOf != null)
            {
                var lands = _landsOf(_landOwnerIdx) ?? new List<BattleCardView>();
                what = LandCellTitle();
                foreach (var l in lands.Where(c => c.X == _landX && c.Z == _landZ && c.Runtime != null))
                    items.Add((CardOverlayItem.FromHand(l), true));
            }
            else if (_deathsActive)
            {
                // 阵亡格（2026-12-26 D7）：该格双方阵亡记录全卡面（DeadUnits 已滤「原格为空」）——
                // 与场视图残骸同源；复活/抹除后不在此列，Refresh 对账自动更新。
                what = $"阵亡格({_deathX},{_deathZ})";
                var deadList = _deathsAt != null ? _deathsAt(_deathX, _deathZ) : null;
                if (deadList == null && _core != null)
                {
                    // 兜底（未注入视图提供者）：直接从 Core 阵亡档案按格重拉
                    deadList = new List<BattleCardView>();
                    var core = _core();
                    foreach (var c in DeathArchive.RecordsAt(core, _deathX, _deathZ))
                    {
                        if (c == null) continue;
                        bool opp = !ReferenceEquals(c.GetOwner() ?? c.GetController(), core?.Player1);
                        deadList.Add(BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(c), c, opp));
                    }
                }
                foreach (var d in deadList ?? new List<BattleCardView>())
                    if (d != null) items.Add((CardOverlayItem.FromHand(d), true));
            }
            else return;
            Fill(items);
            if (_labelTitle != null) _labelTitle.text = $"{what} · {items.Count} 张"; // 标题=区域名+当前张数（Refresh 随对账更新）
            Debug.Log($"[Information] {what} 列卡 {items.Count} 张");
            RefreshGenerateButton();
        }

        /// <summary>【生成】显隐单源（2026-11-15 主动产色）：窗开 + 屏侧闸过 + 来源=己方地牌格。
        /// 只按来源/局种显隐，不按时点（优先权/阶段翻转频繁，置灰会滞后）——点错由屏侧 toast 解释。</summary>
        private void RefreshGenerateButton()
        {
            if (_btnGenerate == null) return;
            bool show = IsOpen && _canGenerateLand != null && _canGenerateLand()
                        && !_zone.HasValue && !_activationActive && !_deathsActive && _landOwnerIdx == 0;
            if (_btnGenerate.gameObject.activeSelf != show) _btnGenerate.gameObject.SetActive(show);
        }

        /// <summary>【生成】点击：转发屏侧 GenerateFromLand(x,z)（闸/引擎调用/toast 全在屏侧）。</summary>
        private void OnGenerateClicked()
        {
            if (!IsOpen || _zone.HasValue || _landOwnerIdx != 0) return;
            _generateLand?.Invoke(_landX, _landZ);
        }

        private static string ZoneZh(Zone zone)
            => zone == Zone.Exile ? "除外区" // Zone.Graveyard 墓碑位（2026-12-25 墓地移除）不再有卡落入，不设分支
            : zone == Zone.Deck ? "牌组"
            : zone == Zone.Hand ? "手牌"
            : zone.ToString();

        /// <summary>地牌格标题（2026-11-03 定案口径）：「对/己方元素池 X色地牌格」——元素按
        /// BoardLayout 固定格序（LandCellElementOrder）从坐标反查；查不到回落旧坐标式。</summary>
        private string LandCellTitle()
        {
            string who = _ownerIsOpp ? "对方" : "己方";
            var cells = BoardLayout.LandCells(_landOwnerIdx);
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].x == _landX && cells[i].z == _landZ)
                    return $"{who}元素池 {BattleView.ManaZh(BoardLayout.LandCellElementOrder[i])}色地牌格";
            return $"{who}地牌格({_landX},{_landZ})";
        }

        private void ResetScroll()
        {
            if (_node != null && _node.GetComponent<ScrollRect>() is { } scroll)
                scroll.horizontalNormalizedPosition = 0f; // 开窗从最左起（Refresh 不复位——查看中不拽回滚动）
        }

        /// <summary>列卡（池化）：模板/ACard.prefab 克隆 + ACardView 全卡面；背面卡 SetFaceUp(false)
        /// 卡背盖面（ACardBack 整卡实例）；多余件沉底隐藏。</summary>
        private void Fill(List<(CardOverlayItem item, bool faceUp)> items)
        {
            Transform src = _template;
            if (src == null)
            {
                if (_cardPrefab == null)
                    _cardPrefab = HotUpdateAssets.Load<GameObject>("ACard", UiKit.PrefabPath("ACard"));
                if (_cardPrefab == null)
                {
                    Debug.LogError("[Information] ACard 模板与 prefab 双缺——无法列卡");
                    return;
                }
                src = _cardPrefab.transform;
            }
            while (_pool.Count < items.Count)
            {
                var rt = UnityEngine.Object.Instantiate(src, _content, false) as RectTransform;
                rt.gameObject.SetActive(false);
                rt.name = "info-card-" + _pool.Count;
                var cost = rt.Find("cost");
                if (cost != null) cost.gameObject.SetActive(false);
                var btnLayer = rt.Find("btn");
                if (btnLayer != null) btnLayer.gameObject.SetActive(false);
                HandFanView.ApplyBattleFaceScale(rt);
                var cv = rt.gameObject.AddComponent<ACardView>();
                cv.Bind();
                _pool.Add(cv);
            }
            for (int i = 0; i < _pool.Count; i++)
            {
                bool on = i < items.Count;
                if (on)
                {
                    _pool[i].Apply(items[i].item, CardOverlayLayout.Full);
                    _pool[i].SetFaceUp(items[i].faceUp); // 隐藏区卡背盖面；被展示卡正面（含指示物状态）
                    _pool[i].transform.SetSiblingIndex(i); // 活跃件按列表序排前（多余池件沉底，布局忽略 inactive）
                }
                if (_pool[i].gameObject.activeSelf != on) _pool[i].gameObject.SetActive(on);
            }
        }
    }
}
