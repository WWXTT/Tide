using System.Collections.Generic;
using CardCore;
using Tide.HotUpdate;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// 连锁链舞台（2026-12-20 重做：大师决斗式清晰信号——参考其「卡牌间有连接关系、每张牌有
    /// 明确链号、结算时强调当前链环、已结算退暗」的读法，适配 Tide 的 3D 六边形棋盘）。
    /// BattleUI.prefab 根级 "chain" 节点=链展示条（屏幕上部居中横条，CanvasGroup 全关射线——
    /// 不挡手牌/棋盘操作），其下 "link" 节点=隐藏共用链环模板：真实 ACard 嵌套卡面（face 内
    /// PrefabInstance）+链号徽章（num-badge/num）+来源方标记（src/lbl）+装饰连接件（tick）+
    /// 当前环辉光（glow·HandCardGlow 材质）；运行时只克隆该模板并填数据（UI 只绑定不生成）。
    /// 数据源=BattleViewData.ChainCards（栈上卡牌施放项，底→顶序；不改战斗规则）：
    /// 非结算期全量对账（施放失败/离栈的克隆即收）；结算期只增不删（快照 ChainCards 随出栈
    /// 变短，对账口径=保持到逆结算完成），当前步高亮/放大/辉光、已结算退暗；整轮完成由回放
    /// 导演（BattlePlayhead.FinishAsync）调 Dissolve 收束消散。仅卡牌施放占链位（攻击/守卫/
    /// 触发效果/SBA 不进链——2026-10-19 用户定案沿用）。
    /// 长链收缩：条宽（chain rect）装不下时整条等比缩小重排，不裁掉任何链卡；当前环在其上
    /// 再放大一档突出。进场=新链环自右侧短促滑入+链号徽章亮起（Tick 逐帧推进，见下方常量）。
    /// 音效：新链环上链播 SfxId.ChainLink（Audio.json→sfx_ef_Chain.wav，既有素材复用）。
    /// 动画驱动：本类非 MonoBehaviour，Tick 由 BattleScreen 帧节拍（AttachFrameTick）每帧调。
    /// </summary>
    public sealed class BattleChainStage
    {
        // ---- 观感常量（2026-12-20 重做定档；版式数值（节点尺寸/摆位）仍归 prefab，这里是动画口径） ----
        private const float EnterSeconds = 0.22f;   // 新链环滑入时长
        private const float DissolveSeconds = 0.35f; // 整轮收束消散时长
        private const float CurrentScale = 1.12f;   // 当前结算环放大档
        private const float ResolvedScale = 0.94f;  // 已结算环收缩档
        private const float PendingAlpha = 0.88f;   // 待结算（响应窗等待期）
        private const float ResolvingAlpha = 1f;    // 当前步
        private const float ResolvedAlpha = 0.35f;  // 已结算退暗
        private const float EnterFromOffsetX = 90f; // 滑入起点横向偏移（自链尾侧滑入）
        private const float GlowPulseHz = 2.4f;     // 当前环辉光呼吸频率

        private RectTransform _chainRect;   // chain 展示条（Bind 定位；缺节点=整链静默不显）
        private RectTransform _template;    // link 克隆模板（Bind 即隐藏，prefab 侧 active=0）
        private readonly List<ChainSlot> _slots = new List<ChainSlot>(); // 克隆池（跨刷新复用）
        private float _dissolveT = -1f;     // 消散进度（<0=不在消散；0..1 推进，1=清池）
        private uint _currentRid;           // 当前结算步链位（MarkResolving 写入；0=无当前环）
        private float _time;                // Tick 累计秒（辉光呼吸相位）

        /// <summary>单个链环克隆（真实 ACard 卡面 + 链号/来源/连接件）。</summary>
        private sealed class ChainSlot
        {
            public RectTransform Rect;       // link 克隆根
            public ACardView View;           // 真实卡面（Bind 一次）
            public CanvasGroup Group;        // 克隆级透明度（进场/退暗；非视觉组件补挂）
            public GameObject Glow;          // 当前环辉光节点（prefab 烘焙，默认隐藏）
            public TMP_Text NumText;         // 链号
            public Image SrcBand;            // 来源带底（按侧染色）
            public TMP_Text SrcText;         // 来源文案
            public RectTransform Tick;       // 链间连接件（末环隐藏）
            public Image GlowImage;          // 辉光 Image（缓存——呼吸调色每帧用）
            public uint RuntimeId;           // 所属卡 RuntimeId（0=空位不建）
            public int Number;               // 链号（1 基；随 Refresh 重排）
            public bool Resolved;            // 已结算（逆序推进置位，退暗收缩）
            public bool OwnerIsOpponent;     // 来源侧（BattleCardView.OwnerIsOpponent 单源）
            public float EnterT = 1f;        // 进场进度（0..1；新克隆置 0）
            public float StateAlpha = PendingAlpha; // 状态透明度（ApplyLooks 维护；消散按它乘衰减）
        }

        /// <summary>绑定 chain 节点（Build 期一次）：定位展示条、隐藏模板并解析模板子件。
        /// 缺节点/缺模板=静默禁用（战场无连锁显示，不报错）。</summary>
        public void Bind(RectTransform root)
        {
            if (root == null) return;
            var t = root.Find("chain");
            if (t == null)
            {
                Debug.Log("[ChainStage] BattleUI 缺 chain 节点——连锁链不显示");
                return;
            }
            _chainRect = (RectTransform)t;
            var link = _chainRect.Find("link");
            if (link == null)
            {
                Debug.Log("[ChainStage] chain 缺 link 模板——连锁链不显示");
                _chainRect = null;
                return;
            }
            _template = (RectTransform)link;
            _template.gameObject.SetActive(false); // 模板只作克隆源，不参与展示
            _chainRect.gameObject.SetActive(false);
        }

        /// <summary>对账（ApplyProjection 同频）：非结算期=全量对账（增删匹配 ChainCards）；结算期=
        /// 只增不删（已结算卡保持到整轮完成由 Dissolve 统一收）。新卡克隆进场（滑入+链号亮起+音效）。</summary>
        public void Refresh(BattleViewData d)
        {
            if (_chainRect == null || _template == null) return;
            bool resolving = d != null && d.ChainResolving;
            if (!resolving) _currentRid = 0; // 非结算期无「当前环」（响应窗=整链待结算态）
            var cards = d?.ChainCards;
            if (!resolving && (cards == null || cards.Count == 0))
            {
                Dissolve();
                return;
            }
            if (_dissolveT >= 0f) _dissolveT = -1f; // 新链环在消散动画期加入（嵌套连锁）——中断消散续链

            // 增/改：按 ChainCards 底→顶序对位（条内左→右=链底→链顶），链号=当前位次
            int alive = 0;
            bool added = false;
            if (cards != null)
            {
                foreach (var v in cards)
                {
                    if (v == null || v.RuntimeId == 0) continue;
                    var slot = SlotOf(v.RuntimeId);
                    if (slot == null)
                    {
                        slot = CreateSlot();
                        slot.RuntimeId = v.RuntimeId;
                        slot.OwnerIsOpponent = v.OwnerIsOpponent; // 来源侧（2026-12-20 重做：不再从卡面猜）
                        added = true;
                    }
                    slot.Number = ++alive;
                    slot.Rect.SetSiblingIndex(slot.Number); // 克隆序=链视觉序（模板恒占 0 位）
                    ApplyFace(slot, v);
                    ApplyMarkers(slot);
                }
            }
            if (!resolving) ApplyLooks(); // 结算期外观归 Mark* 口管理，勿覆写（全量对拍一次——循环内重复幂等但浪费）

            // 删：仅非结算期回收不在链上的克隆
            for (int i = _slots.Count - 1; i >= 0; i--)
            {
                if (resolving || ContainsRid(cards, _slots[i].RuntimeId)) continue;
                Object.Destroy(_slots[i].Rect.gameObject);
                _slots.RemoveAt(i);
            }
            RenumberAfterRemove();
            _chainRect.gameObject.SetActive(_slots.Count > 0);
            if (added) Tide.HotUpdate.AudioService.PlaySfx(SfxId.ChainLink); // 新链环上链（sfx_ef_Chain 复用）
        }

        /// <summary>当前步高亮（回放导演逐步调）：目标环放大+辉光满亮，其余未结算待结算态、已结算维持退暗。
        /// rid=0（攻击/效果等非卡步）不抢当前环——链上无人放大，待结算环保持原样。</summary>
        public void MarkResolving(uint rid)
        {
            _currentRid = rid;
            foreach (var s in _slots)
            {
                if (rid != 0 && s.RuntimeId == rid) s.Resolved = false;
            }
            ApplyLooks();
        }

        /// <summary>步结算完成退暗（回放导演逐步调——逆序逐环推进）。</summary>
        public void MarkResolved(uint rid)
        {
            if (rid == 0) return; // 非卡步（攻击/效果/SBA）无链位
            var s = SlotOf(rid);
            if (s == null) return;
            s.Resolved = true;
            ApplyLooks();
        }

        /// <summary>整轮结算完成：链收束消散（回放导演轮末调；看门狗/退屏/SeekTo 亦调）。
        /// 带动画（DissolveSeconds 内整体淡出+向中心收拢），Tick 推进到 1 清池；空链立即清。</summary>
        public void Dissolve()
        {
            _currentRid = 0;
            if (_slots.Count == 0)
            {
                if (_chainRect != null) _chainRect.gameObject.SetActive(false);
                return;
            }
            _dissolveT = 0f; // Tick 推进（消散中 Refresh 会中断续链——嵌套连锁不闪断）
        }

        /// <summary>逐帧动画推进（BattleScreen 帧节拍每帧调）：进场滑入/条带重排与收缩/当前环辉光
        /// 呼吸/消散收拢。无链时零开销。</summary>
        public void Tick()
        {
            if (_chainRect == null || (_slots.Count == 0 && _dissolveT < 0f)) return;
            _time += Time.unscaledDeltaTime;

            if (_dissolveT >= 0f)
            {
                _dissolveT += Time.unscaledDeltaTime / DissolveSeconds;
                float p = Mathf.Clamp01(_dissolveT);
                LayoutSlots(1f - 0.55f * p); // 收拢：条内间距向中心压缩
                float a = 1f - p;
                foreach (var s in _slots) s.Group.alpha = s.StateAlpha * a; // 整体淡出（按状态透明度衰减，不连乘）
                if (p >= 1f) ClearSlots();
                return;
            }

            bool anyEntering = false;
            foreach (var s in _slots)
            {
                if (s.EnterT < 1f)
                {
                    s.EnterT = Mathf.Min(1f, s.EnterT + Time.unscaledDeltaTime / EnterSeconds);
                    anyEntering = true;
                }
            }
            LayoutSlots(1f);
            ApplyLooks();
            if (anyEntering)
            {
                // 进场补间：透明随滑入淡入、链号徽章自暖色亮起回落到白（「滑入+链号亮起」定案）
                foreach (var s in _slots)
                {
                    if (s.EnterT >= 1f) continue;
                    float ease = 1f - Mathf.Pow(1f - s.EnterT, 3f);
                    s.Group.alpha = s.StateAlpha * ease;
                    if (s.NumText != null)
                        s.NumText.color = Color.Lerp(new Color(1f, 0.85f, 0.35f, 1f), Color.white, ease);
                }
            }
        }

        // ==================== 内部：克隆/布局/外观 ====================

        /// <summary>克隆模板建环（进场动画自 0 起；同名子件缺件=该装饰静默缺位不炸）。</summary>
        private ChainSlot CreateSlot()
        {
            var go = Object.Instantiate(_template.gameObject, _chainRect, false);
            go.name = "chain-link-" + (_slots.Count + 1);
            go.SetActive(true);
            var slot = new ChainSlot
            {
                Rect = (RectTransform)go.transform,
                View = go.AddComponent<ACardView>(),
                Group = go.AddComponent<CanvasGroup>(),
                Glow = go.transform.Find("glow")?.gameObject,
                NumText = go.transform.Find("num-badge/num")?.GetComponent<TMP_Text>(),
                SrcBand = go.transform.Find("src")?.GetComponent<Image>(),
                SrcText = go.transform.Find("src/lbl")?.GetComponent<TMP_Text>(),
                Tick = go.transform.Find("tick") as RectTransform,
                RuntimeId = 0,
                Number = _slots.Count + 1,
                EnterT = 0f,
            };
            slot.View.Bind(); // 真实 ACard 嵌套卡面（face/ACard PrefabInstance，Bind 按名解析）
            if (slot.Glow != null) slot.Glow.SetActive(false);
            if (slot.Glow != null) slot.GlowImage = slot.Glow.GetComponent<Image>();
            _slots.Add(slot);
            return slot;
        }

        /// <summary>填真实卡面：本地=引擎活卡快照（FromLiveCard）；网络/回放无引擎=视图快照
        ///（FromHand——名带「← 响应：X」后缀，链面照显，与响应绑定读法一致）。</summary>
        private static void ApplyFace(ChainSlot slot, BattleCardView v)
        {
            slot.View.Apply(v.CoreCard != null
                ? CardOverlayItem.FromLiveCard(v.CoreCard)
                : CardOverlayItem.FromHand(v), CardOverlayLayout.Full);
        }

        /// <summary>链号与来源标记填数：num=链号、src=己方蓝/对方红（来源带颜色归代码按侧染色，
        /// 版式归 prefab）。</summary>
        private static void ApplyMarkers(ChainSlot slot)
        {
            if (slot.NumText != null) slot.NumText.text = slot.Number.ToString();
            if (slot.SrcText != null) slot.SrcText.text = slot.OwnerIsOpponent ? "对方" : "己方";
            if (slot.SrcBand != null)
                slot.SrcBand.color = slot.OwnerIsOpponent
                    ? new Color(0.86f, 0.28f, 0.28f, 0.92f)   // 对方=红
                    : new Color(0.10f, 0.55f, 0.89f, 0.92f);  // 己方=蓝（决策中枢己方蓝口径）
        }

        /// <summary>条带布局：槽距=模板宽×收缩系数，整条以 chain 中心对称排布；长链装不下=整条
        /// 等比收缩（不裁链卡）；当前环放大一档、已结算收缩一档（缩放不动布局占位，视觉突出）。</summary>
        private void LayoutSlots(float dissolveK)
        {
            if (_slots.Count == 0) return;
            float slotW = _template.rect.width;
            if (slotW < 1f) slotW = 170f;
            float maxW = _chainRect.rect.width;
            float need = _slots.Count * slotW;
            float shrink = need > maxW && need > 1f ? maxW / need : 1f; // 长链整条收缩（单链 170 < 条宽 1500 永不触发）
            float spacing = slotW * shrink * dissolveK;
            float x0 = -( _slots.Count - 1 ) * spacing * 0.5f;
            for (int i = 0; i < _slots.Count; i++)
            {
                var s = _slots[i];
                float tx = x0 + i * spacing; // 槽中心=pivot 0.5，位置即中心，不再加半宽
                float enter = s.EnterT;
                float ease = 1f - Mathf.Pow(1f - enter, 3f); // easeOutCubic 滑入
                float sx = tx + (1f - ease) * EnterFromOffsetX; // 自链尾侧（右侧）滑入落位
                s.Rect.anchoredPosition = new Vector2(sx, 0f);
                float scale = shrink * dissolveK * BaseScaleOf(s);
                s.Rect.localScale = new Vector3(scale, scale, 1f);
                if (s.Tick != null) s.Tick.gameObject.SetActive(i < _slots.Count - 1); // 末环无下一环=藏连接件
            }
        }

        /// <summary>环基础缩放档：当前结算环放大、已结算收缩、待结算 1.0。</summary>
        private float BaseScaleOf(ChainSlot s)
        {
            if (_dissolveT >= 0f) return 1f;
            if (_currentRid != 0 && s.RuntimeId == _currentRid) return CurrentScale;
            if (s.Resolved) return ResolvedScale;
            return 1f;
        }

        /// <summary>透明度与辉光全量对拍：当前环满亮+辉光呼吸、待结算 0.88、已结算 0.35 退暗。</summary>
        private void ApplyLooks()
        {
            foreach (var s in _slots)
            {
                bool current = _currentRid != 0 && s.RuntimeId == _currentRid;
                float target = _dissolveT >= 0f ? s.StateAlpha
                    : current ? ResolvingAlpha
                    : s.Resolved ? ResolvedAlpha
                    : PendingAlpha;
                if (_dissolveT < 0f) { s.Group.alpha = target; s.StateAlpha = target; }
                if (s.Glow != null && s.Glow.activeSelf != current) s.Glow.SetActive(current);
                if (current && s.GlowImage != null)
                    s.GlowImage.color = new Color(1f, 1f, 1f, 0.72f + 0.28f * Mathf.Sin(_time * GlowPulseHz * Mathf.PI * 2f));
            }
        }

        /// <summary>非结算期删环后的链号重排（保持链号=当前位次，不出现跳号）。</summary>
        private void RenumberAfterRemove()
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].Number != i + 1)
                {
                    _slots[i].Number = i + 1;
                    if (_slots[i].NumText != null) _slots[i].NumText.text = _slots[i].Number.ToString();
                }
            }
        }

        /// <summary>清池（消散完成/防御收口）：销毁全部克隆、链条隐藏、消散态复位。</summary>
        private void ClearSlots()
        {
            foreach (var s in _slots) Object.Destroy(s.Rect.gameObject);
            _slots.Clear();
            _dissolveT = -1f;
            _currentRid = 0;
            if (_chainRect != null) _chainRect.gameObject.SetActive(false);
        }

        private ChainSlot SlotOf(uint rid)
        {
            foreach (var s in _slots) if (s.RuntimeId == rid) return s;
            return null;
        }

        private static bool ContainsRid(List<BattleCardView> cards, uint rid)
        {
            if (cards == null) return false;
            foreach (var v in cards) if (v != null && v.RuntimeId == rid) return true;
            return false;
        }
    }
}
