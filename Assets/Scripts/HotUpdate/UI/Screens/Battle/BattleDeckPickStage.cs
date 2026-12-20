using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using GameBoard;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SynergyUI
{
    /// <summary>
    /// 开场段四·战场内卡组选择（2026-10-19 掷币演出挪战场定案）：候选卡组以卡堆形式摆在我方
    /// 单位区 z2 行空格（开局无单位无遮挡），点击卡堆选取——普通模式双选两轮（先我方红环、
    /// 再对方 AI 蓝环，语义与旧 PreMatch 双列表一致）；教学三连战变体=单轮选我方（2026-11-02
    /// 改版：无倒计时无镜像——对手=预组序列段五自取，后续场沿用已选卡组跳过本阶段）。
    ///
    /// **常驻件全部预制体化**（2026-12-13 用户定案：常驻界面件烘进原预制体，代码只按名取用）：根、
    /// 提示签、红/蓝两枚色环、卡堆模板都烘在 BattleMode.prefab/Opening/deckpick-root 下——色环颜色在
    /// 各自材质里（BattlePickRing_Self=红 / BattlePickRing_Ai=蓝），名签/提示签的字号对齐颜色在预制体里
    ///（朝向组件运行时补挂：prefab 保持零热更脚本引用）；每个候选卡组=实例化共用卡堆模板 tpl-deckpick
    /// 一份并改名 deckpick-{i}。旧口径「根/卡堆/色环/名签全由代码现拼」退役。
    ///
    /// 卡堆网格与双材质仍复用卡组格正主（BattleZoneProps 共享 mesh/材质——卡背顶面+条纹侧面，运行时装入
    /// 模板实例）；恒有「随机卡组」兜底堆（deckName=null，与旧缺省随机行同语义）。
    /// 点击路由：开场指针闸（BattleScreen.PollFieldPointer）按名前缀 deckpick- 转发到本类，
    /// 不进游戏点击分支；选择完成=卡堆逐个飞向卡组格并入（纯装饰收尾）。
    /// 纯表现件：发生在引擎开局前，不触 DeckSerializer/BuildDeck（数据组装归 BattleOpeningDirector）。
    /// </summary>
    public sealed class BattleDeckPickStage : IDisposable
    {
        /// <summary>候选条目：display=堆顶名签文案，deckName=null 表示「随机卡组」。</summary>
        public readonly struct Entry
        {
            public readonly string Display;
            public readonly string DeckName;
            public Entry(string display, string deckName) { Display = display; DeckName = deckName; }
        }

        private const int RowZ = 2;          // 摆放行：P1 单位区近中线行（BoardLayout 单位行；P11 后 4 格 x1..x4）
        private const float StackLiftY = 0.02f;
        private const float RingY = 0.012f;  // 色环贴格面（菲涅尔 0.004/图标 0.008 之上）
        private const float LabelBaseY = 0.55f; // 名签离堆底的基准高度（另加堆高=纵向缩放）
        private const float PromptY = 2.6f;  // 提示签离棋盘中心的高度

        // 烘焙节点名（BattleMode.prefab/Opening/deckpick-root 下）
        private const string RootNodeName = "deckpick-root";
        private const string PromptNodeName = "prompt";
        private const string RingSelfNodeName = "pick-ring-self"; // 为我方选=红（材质 BattlePickRing_Self）
        private const string RingAiNodeName = "pick-ring-ai";     // 为对方选=蓝（材质 BattlePickRing_Ai）
        private const string PileTemplateNodeName = "tpl-deckpick";
        private const string PileLabelNodeName = "label";         // 卡堆模板自带的名签

        private static readonly Color HoverNameColor = new Color(1f, 0.9f, 0.4f);

        private readonly bool _graduation;
        private readonly List<Entry> _entries;
        private readonly List<Transform> _piles = new List<Transform>();
        private readonly List<TMPro.TextMeshPro> _labels = new List<TMPro.TextMeshPro>();

        private Transform _root;             // deckpick-root（烘焙：Mount 激活、Dispose 收起）
        private Transform _ringSelf;         // 红环（烘焙，默认隐藏）
        private Transform _ringAi;           // 蓝环（烘焙，默认隐藏）
        private Transform _ring;             // 当前相位在用的色环（随所指堆移动）
        private TMPro.TextMeshPro _prompt;   // 顶部提示签（烘焙节点；board 上方 billboard）
        private bool _pickingSelf;           // true=轮到我方（红环），false=轮到对方 AI（蓝环）
        private bool _done;
        private int _hoverIdx = -1;

        public BattleDeckPickStage(bool graduation, List<Entry> entries)
        {
            _graduation = graduation;
            _entries = entries ?? new List<Entry>();
        }

        /// <summary>就绪可交互（开场指针闸据此转发；Mount 前/完成后恒 false）。</summary>
        public bool Active => !_done && _root != null;

        /// <summary>建堆（BattleBoardGrid 就绪后调；依赖缺失/烘焙件缺失降级=零堆——PickAsync 直接随机兜底完成）。</summary>
        public void Mount()
        {
            if (!BattleBoardGrid.Ready || _entries.Count == 0) return;
            var opening = BattleStageDirector.OpeningRoot;
            _root = opening != null ? opening.Find(RootNodeName) : null;
            var tpl = _root != null ? _root.Find(PileTemplateNodeName) : null;
            if (_root == null || tpl == null)
            {
                Debug.LogError($"[BattleDeckPick] 战场预制体缺开场件 {BattleStageDirector.OpeningName}/{RootNodeName}"
                    + $"（或卡堆模板 {PileTemplateNodeName}）——检查 BattleMode.prefab；跳过选择，双方随机卡组");
                _root = null;
                return;
            }
            _root.gameObject.SetActive(true);
            _ringSelf = _root.Find(RingSelfNodeName);
            _ringAi = _root.Find(RingAiNodeName);
            _ring = _ringSelf;

            // 摆堆格集=BoardLayout 单源（P11 后近中线行缩 4 格 x1..x4——除外格让位，不再写死列带）
            var rowCells = BoardLayout.UnitCells(0).Where(c => c.z == RowZ).ToList();
            int count = Mathf.Min(_entries.Count, rowCells.Count);
            for (int i = 0; i < count; i++)
            {
                var entry = _entries[i];
                var cell = BattleBoardGrid.WorldPositionOf(rowCells[i].x, rowCells[i].z);
                // 候选卡堆=实例化共用卡堆模板（烘焙件带网格/渲染/碰撞三件，空置待填）
                var pile = Object.Instantiate(tpl.gameObject, _root, false);
                pile.name = "deckpick-" + i;
                pile.SetActive(true);
                pile.transform.position = cell + Vector3.up * StackLiftY;
                pile.transform.rotation = Quaternion.identity;

                Mesh stackMesh;
                Material side, top;
                if (BattleZoneProps.TryGetStackAssets(out stackMesh, out side, out top))
                {
                    pile.GetComponent<MeshFilter>().sharedMesh = stackMesh;
                    pile.GetComponent<MeshRenderer>().sharedMaterials = new[] { side, top };
                    pile.GetComponent<MeshCollider>().sharedMesh = stackMesh; // 点击路由：开场闸按名 deckpick-{i} 分发
                }
                // 共享资产缺失=模板三件保持空置（无网格不渲染、无碰撞），与旧口径「无堆」同观感

                // 视觉厚度：真实卡组按张数（8..30 钳制），随机堆=15 张观感
                int cards = entry.DeckName != null ? CountOf(entry.DeckName) : 15;
                pile.transform.localScale = new Vector3(1f, Mathf.Clamp(cards, 8, 30) * 0.02f, 1f);

                // 名签=模板自带的烘焙文字节点（字号/对齐/颜色由预制体携带）；朝向组件运行时补挂
                var label = BattleFieldView.BindWorldLabel(pile.transform.Find(PileLabelNodeName));
                if (label != null)
                {
                    label.transform.localPosition = new Vector3(0f, LabelBaseY + pile.transform.localScale.y, 0f);
                    label.text = entry.Display;
                }
                _piles.Add(pile.transform);
                _labels.Add(label);
            }

            var center = BattleBoardGrid.Root.TransformPoint(BattleBoardGrid.LocalBounds().center);
            _prompt = BattleFieldView.BindWorldLabel(_root.Find(PromptNodeName));
            if (_prompt != null) _prompt.transform.position = center + Vector3.up * PromptY;
        }

        /// <summary>选卡组主循环：双选两轮（普通）/ 单轮（教学三连战——只选我方，选完即成）。
        /// 返回 (我方卡组名, 对方卡组名)——null=随机兜底。收尾飞堆并入卡组格（纯装饰）。</summary>
        public async UniTask<(string myName, string aiName)> PickAsync(Func<bool> dead)
        {
            _pickingSelf = true;
            SetPrompt(_graduation ? "毕业连战·选定你的卡组（点击卡堆）——将依次挑战三套预组" : "为我方选择卡组（点击卡堆）");

            if (_piles.Count == 0)
            {
                // 依赖缺失/零候选降级：直接随机兜底（StartNewGame null 卡组同语义）
                Debug.LogWarning("[BattleDeckPick] 无候选卡堆——跳过选择，双方随机卡组");
                return (null, null);
            }

            while (!dead() && !_done)
                await UniTask.Yield();
            if (_prompt != null) _prompt.text = "";
            if (dead()) return (_myName, _aiName); // 拆屏：直接返回（调用方随屏销毁不再 Engage）

            await FlyToDeckAsync(dead);
            return (_myName, _aiName);
        }

        private string _myName, _aiName;

        /// <summary>开场指针闸转发：hitName=deckpick-{i} 悬停高亮；clicked=当前轮选取提交。</summary>
        public void HandlePointer(string hitName, bool clicked)
        {
            if (!Active) return;
            int idx = -1;
            if (hitName != null && hitName.StartsWith("deckpick-", StringComparison.Ordinal)
                && int.TryParse(hitName.Substring(9), out var v) && v >= 0 && v < _piles.Count)
                idx = v;

            if (idx != _hoverIdx)
            {
                if (_hoverIdx >= 0 && _hoverIdx < _labels.Count && _labels[_hoverIdx] != null)
                    _labels[_hoverIdx].color = Color.white;
                _hoverIdx = idx;
                if (idx >= 0)
                {
                    if (_labels[idx] != null) _labels[idx].color = HoverNameColor;
                    if (_ring != null)
                    {
                        _ring.gameObject.SetActive(true);
                        _ring.position = _piles[idx].position - Vector3.up * StackLiftY + Vector3.up * RingY;
                    }
                }
                else if (_ring != null) _ring.gameObject.SetActive(false);
            }
            if (clicked && idx >= 0) Commit(_entries[idx].DeckName);
        }

        /// <summary>提交当前轮选择：普通模式两轮（先我方后对方），教学三连战=单轮选完即成
        ///（对手=预组序列，段五自取——不再镜像）。</summary>
        private void Commit(string deckName)
        {
            if (_done) return;
            if (_pickingSelf)
            {
                _myName = deckName;
                Debug.Log("[BattleDeckPick] 我方卡组=" + (deckName ?? "随机卡组"));
                if (_graduation)
                {
                    Complete();
                    return;
                }
                _pickingSelf = false;
                SwitchRing(_ringAi);
                SetPrompt("为对方 AI 选择卡组（点击卡堆）");
                return;
            }
            _aiName = deckName;
            Debug.Log("[BattleDeckPick] 对方卡组=" + (deckName ?? "随机卡组"));
            Complete();
        }

        /// <summary>换相位色环（我方选完→为对方选）：红环换蓝环——两枚都是烘焙件，颜色在各自材质里。
        /// 红环正显示在所指堆上时蓝环原位接替（观感=原地换色），否则保持隐藏。</summary>
        private void SwitchRing(Transform to)
        {
            bool showing = _ring != null && _ring.gameObject.activeSelf;
            Vector3 pos = showing ? _ring.position : Vector3.zero;
            if (_ring != null) _ring.gameObject.SetActive(false);
            if (to != null) _ring = to;
            if (showing && _ring != null)
            {
                _ring.gameObject.SetActive(true);
                _ring.position = pos;
            }
        }

        private void Complete()
        {
            _done = true;
            if (_ring != null) _ring.gameObject.SetActive(false);
            SetPrompt(_graduation
                ? $"已选 {_myName ?? "随机卡组"}——首战 {GraduationGauntlet.OpponentName}！"
                : $"我方 {_myName ?? "随机卡组"} · 对方 {_aiName ?? "随机卡组"}——开战！");
        }

        // ======================================== 内部 ========================================

        /// <summary>卡组张数（视觉厚度用；读档失败按 30）。衍生物模板不计（额外区配套——
        /// 厚度按牌库正卡数，绿·慢速 32 条显示 30）。</summary>
        private static int CountOf(string deckName)
        {
            var data = DeckCatalog.Load(deckName); // 玩家存档 / 只读预组（2026-10-22）
            if (data?.cardIds == null) return 30;
            return data.cardIds.Count(id => CardCatalog.GetById(id)?.IsTokenTemplate != true);
        }

        private void SetPrompt(string text)
        {
            if (_prompt != null) _prompt.text = text;
        }

        /// <summary>收尾飞堆：候选堆逐个飞向卡组格并入（scale→0.05 渐隐观感），纯装饰不阻塞数据。</summary>
        private async UniTask FlyToDeckAsync(Func<bool> dead)
        {
            var deckCell = BattleBoardGrid.WorldPositionOf(BoardLayout.P1DeckX, BoardLayout.P1DeckZ);
            for (int i = 0; i < _piles.Count; i++)
            {
                var pile = _piles[i];
                if (pile == null) continue;
                float t0 = Time.realtimeSinceStartup;
                var from = pile.position;
                var fromScale = pile.localScale;
                while (!dead() && pile != null && Time.realtimeSinceStartup - t0 < 0.3f)
                {
                    float k = (Time.realtimeSinceStartup - t0) / 0.3f;
                    float e = 1f - (1f - k) * (1f - k);
                    pile.position = Vector3.Lerp(from, deckCell, e);
                    pile.localScale = Vector3.Lerp(fromScale, Vector3.one * 0.05f, e);
                    await UniTask.Yield();
                }
                if (pile != null) Object.Destroy(pile.gameObject);
            }
            _piles.Clear();
        }

        /// <summary>收场：在途选择立即失效（PickAsync 轮询 dead/_done 双保险）；卡堆实例销毁，
        /// 烘焙件（根/色环/模板）只收起不销毁——随战场根每场重建。</summary>
        public void Dispose()
        {
            _done = true;
            foreach (var pile in _piles)
                if (pile != null) Object.Destroy(pile.gameObject);
            _piles.Clear();
            if (_ringSelf != null) _ringSelf.gameObject.SetActive(false);
            if (_ringAi != null) _ringAi.gameObject.SetActive(false);
            if (_root != null) _root.gameObject.SetActive(false);
            _ring = null;
            _root = null;
        }
    }
}
