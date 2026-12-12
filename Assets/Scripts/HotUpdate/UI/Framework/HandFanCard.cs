using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using CardCore;
using Tide.HotUpdate;

namespace SynergyUI
{
    /// <summary>
    /// 手牌扇区卡实例（2026-10-02 手牌扇形原型）：运行时 AddComponent 到 ACard 实例根上
    /// （同 CardOverlayCard 的挂载模式——prefab 本体不带脚本）。承担四件事：
    /// ① IPointerEnter/Exit 悬停上报，转发给所属 HandFanView 重排目标；
    /// ② 布局 tween 状态（当前值/目标值），由 HandFanView.Tick 统一推进；
    /// ③ btn 悬浮层（放置/使用+费用方格；2026-11-01 SpUse 退役——事件全走 Use 钮）：
    ///    2026-11-12 点选制改版——主人扇（OwnerSide）
    ///    费用栏（CostSquares）常驻，Use/Place 只在「本卡被点击选中」且条件达成时亮
    ///    （悬停不再显钮；条件评估走 FanInteractions 钩子；点选入口曾随 2026-11-15 全拖拽
    ///    改版退役、2026-11-20 回退恢复——按钮与拖拽双出牌入口并存）；指针从卡面移到按钮上
    ///    （子孙物体）不收悬停态——Exit 事件按射线落点是否本卡子孙判留；
    /// ④ 可发动边缘光（AHandCard/Glow + SynergyUI/HandCardGlow，2026-12-13 炉石式重做——替代
    ///    2026-10-15 雾光：雾光挂靠的 Flowing 节点自 2026-11-01 起已不在预制体内，整段静默失效）：
    ///    Glow 是预制体烘焙的加法光层（卡面之上、btn 之下；材质 SynergyUI_HandCardGlow 可调），
    ///    运行时换挂逐卡实例材质（_Seed 随机——火苗/呼吸逐卡错相）。亮边线/外晕/内缘光/呼吸/
    ///    金圈游光全在 shader 内 _Time 自驱，C# 只按可用性缓动 _Fade 淡入淡出、按武装写 _Armed。
    /// ⑤ 拖拽出牌（2026-11-15 全拖拽改版）：IBeginDrag/IDrag/IEndDrag 三接口——起手 12px 位移门
    ///    （防点选/点效果行误触），逻辑下沉 HandFanView（扇区状态机），落点裁决归宿主屏钩子
    ///    OnDragEnd（战场=发动/地牌长条=放地/边缘=取消，见 BattleScreen.HandleFanDragEnd）。
    /// ⑥ 离场演出（2026-12-13 炉石三段取前两段）：手牌主体渐消 → 卡型透明高光框在内容消失后
    ///    残留一下再消失（Frame_Creature 三角 / Frame_Enchantment 圆 / Frame_Spell 方——预制体
    ///    烘焙的三张 2D 透明框 CardFrame2D_*，各带独立 CanvasGroup）；第三段（框飞向战场/落地）不做。
    /// </summary>
    public sealed class HandFanCard : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler,
        IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        // ---- 拖拽起手门（2026-11-15）：位移 > 12px 才真起拖（平方比较免开方；UGUI 自带
        // dragThreshold 更小——10~12px 间只吞点击不误起拖，松手无行为=安全死区） ----
        private const float DragBeginSq = 12f * 12f;
        private Vector2 _dragPressPos;
        /// <summary>对账键（引擎卡实例运行时 id）。</summary>
        public uint RuntimeId;

        /// <summary>所属扇区（Create 时回填）。</summary>
        [System.NonSerialized] public HandFanView Fan;

        /// <summary>卡面渲染（Create 时回填）。</summary>
        [System.NonSerialized] public ACardView Face;

        /// <summary>发动按钮（btn/Use，prefab 用户摆位，Create 时接线）——SpUse 钮退役后唯一出牌口
        ///（2026-11-01 上卡）：文案随卡型 召唤/使用/发动。</summary>
        [System.NonSerialized] public Button UseButton;

        /// <summary>放置按钮（btn/Place——作为地牌放入元素池）。</summary>
        [System.NonSerialized] public Button PlaceButton;

        /// <summary>手牌费用方格（btn/CostSquares，2026-10-30 定档：卡费只在手牌展示——卡面无费用）。</summary>
        [System.NonSerialized] public CostSquaresView CostSquares;

        /// <summary>多主动法术当前选中效果行（2026-11-01 抉择上卡）：默认 0；点击卡面效果行切换
        ///（SelectEffectMode——Outline 选中边框+CostSquares 费用联动），「使用」按此模式直入施放
        ///（本地/网络的「选择要发动的效果」模式窗退役）。池复用换卡（对账键变更）归零。</summary>
        public int SelectedEffectMode;

        private string _chromeKey;            // 上次 SetHandChrome 绑定的对账键——变更=池复用换卡，选行复位
        private CardOverlayItem _chromeItem;  // 行费用联动数据源（SelectEffectMode 重刷 CostSquares 用）

        // ---- tween 状态（anchoredPosition / z 角 / 等比缩放） ----
        public Vector2 Pos;
        public float Rot;
        public float Scale = 1f;
        public Vector2 TargetPos;
        public float TargetRot;
        public float TargetScale = 1f;

        /// <summary>已到位（收敛判定）：扇区 Tick 据此跳过 transform 写入——单 Canvas 下
        /// 恒久微写入会每帧触发整批重排（2026-10-18 性能）；目标被 RebuildTargets/SetCards 改动后自然失效。</summary>
        public bool AtTarget =>
            (TargetPos - Pos).sqrMagnitude < 0.0001f
            && Mathf.Abs(TargetRot - Rot) < 0.05f
            && Mathf.Abs(TargetScale - Scale) < 0.0005f;

        /// <summary>刚取用（池空新建或首次出池）：首帧吸附目标，不从旧位置飞入。</summary>
        public bool Fresh;

        // ---- 抽卡飞入演出（2026-10-17）：新抽卡从卡堆屏幕位置弧线飞向扇位 ----
        // Flying 期间由扇区 Tick 驱动 TickFlight（不参与常规 exp 缓动）；终点每帧取
        // TargetPos——飞行中重排（邻卡让位/悬停抬升）仍准确落位。
        /// <summary>飞入中（对账删除/池回收时复位）。</summary>
        public bool Flying;
        public Vector2 FlyFrom;                        // 起点（挂载层坐标系）
        public float FlyT;                             // 进度 0..1
        private float _flyArcLift;                     // 贝塞尔控制点向屏幕中央的抬升量（带符号，扇区传入）
        private float _flyStartRot;                    // 起始倾角（朝起点一侧轻倾）
        private CanvasGroup _flyGroup;                 // 飞入淡入用（离堆浮现；池复用归位 1）
        private const float FlyDuration = 0.55f;       // 飞入时长（2026-10-17 用户实测 0.38s 太快看不见）
        private const float FlyStartScale = 0.5f;      // 起始缩放（到达即 TargetScale）

        // ---- 可发动边缘光（AHandCard/Glow + SynergyUI/HandCardGlow shader） ----
        private RectTransform _glowRoot;  // Glow 层（预制体烘焙：卡面之上、btn 之下的加法光层）
        private Material _glowMat;        // 逐卡实例（自预制体材质资产拷贝=可调参数单源；_Seed/_Fade/_Armed 逐卡写）
        private float _fade;              // 当前淡入值（0..1，TickGlow 线性缓动）
        private float _fadeTarget;        // 目标淡入值（SetPlayable 设置）
        private static bool _glowWarned;
        private const float GlowFadeRate = 4.5f; // 淡入淡出速率（1/s；≈0.22s 过渡）

        // ---- 离场演出（2026-12-13：放置/使用等结算移卡的对账瞬间起势，炉石三段取前两段） ----
        private RectTransform _frameCreature;     // 生物三角透明框（AHandCard/Frame_Creature，预制体烘焙）
        private RectTransform _frameEnchantment;  // 结界圆透明框（AHandCard/Frame_Enchantment）
        private RectTransform _frameSpell;        // 法术方透明框（AHandCard/Frame_Spell）
        private CanvasGroup _frameGroup;          // 本次离场所用透明框的独立透明度件（预制体烘焙，ignoreParentGroups）
        private bool _leaveFrameOnly;             // 只演框段（起势时卡处于隐藏：主体不回显）
        private float _leaveT;                    // 演出计时（秒）
        private CanvasGroup _cardGroup;           // 卡根 CanvasGroup（本类惰性自建——飞入淡入/离场主体渐消共用件，离场期独占 alpha；2026-11-12 ACardView 停建后兜底转正）
        private const float LeaveBodyFade = 0.22f;  // ① 手牌主体渐消时长
        private const float LeaveFrameIn = 0.08f;   // 透明框亮起时长（叠在渐消中的卡面上）
        private const float LeaveHold = 0.12f;      // ② 主体消失后透明框残留时长
        private const float LeaveFrameFade = 0.24f; // 透明框淡出时长

        /// <summary>离场演出中（HandFanView 退场列表驱动；位姿冻结在起势时的扇形位）。</summary>
        public bool Dissolving { get; private set; }

        public void OnPointerEnter(PointerEventData eventData)
        {
            Fan?.NotifyHover(this, true);
            RefreshActionButtons();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // 指针移到本卡子孙（放置/发动按钮）上=仍是本卡悬停态：不收按钮、不退悬停布局
            var over = eventData.pointerCurrentRaycast.gameObject;
            if (over != null && over.transform.IsChildOf(transform)) return;
            // 主人扇按钮跟点选走（2026-11-12 点选制）：悬停退出不收钮——选中卡在不在指针下都保持亮；
            // 其余扇（对手卡背查阅等）维持悬停显隐旧口径
            if (Fan?.Hooks?.OwnerSide != true) HideActionButtons();
            Fan?.NotifyHover(this, false);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            Fan?.NotifyCardClicked(this); // 卡体点击（2026-11-03 Information）：转发扇→宿主 OnCardClick；未挂=无操作
        }

        // ---- 拖拽三接口（2026-11-15 全拖拽改版）：转发扇区状态机（HandFanView.Begin/Move/EndDrag） ----

        public void OnBeginDrag(PointerEventData eventData)
        {
            _dragPressPos = eventData.position; // 起手门基准（OnDrag 逐帧比对）
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (Fan == null) return;
            if (!Fan.Dragging)
            {
                if ((eventData.position - _dragPressPos).sqrMagnitude < DragBeginSq) return; // 12px 位移门
                Fan.BeginDrag(this, eventData.position);
            }
            if (Fan.DraggingCard == this) Fan.MoveDrag(eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (Fan == null || !Fan.Dragging || Fan.DraggingCard != this) return;
            // 分端操作逻辑（2026-11-15 用户实测③）：触摸=按住拖动、抬起即按区域确定/取消；
            // PC 鼠标=点击起拖后**保持选择态**（松开左键不结束）——屏侧循环里左键=确认、右键/ESC=取消。
            if (eventData.pointerId >= 0) // 触摸（UGUI 口径：鼠标恒 -1）
                Fan.EndDrag(eventData.position);
        }

        public void SetTarget(Vector2 pos, float rot, float scale)
        {
            TargetPos = pos;
            TargetRot = rot;
            TargetScale = scale;
        }

        /// <summary>当前值直接吸附目标（新建卡就地落位）。</summary>
        public void SnapToTarget()
        {
            Pos = TargetPos;
            Rot = TargetRot;
            Scale = TargetScale;
            ApplyTransform();
        }

        /// <summary>抽卡飞入起势（HandFanView.SetCards 新建卡且带起点时调用）：立即摆到起点
        ///（对账帧不闪在扇位），透明 0 淡入（像从卡堆里抽出），倾角朝起点一侧，缩放 0.5 起步，
        /// 渲染置顶（不被邻卡遮挡）。</summary>
        public void BeginFlyIn(Vector2 origin, float arcLift)
        {
            Flying = true;
            FlyFrom = origin;
            FlyT = 0f;
            _flyArcLift = arcLift;
            Fresh = false; // 飞入接管首帧行为（不再吸附）
            if (_flyGroup == null)
            {
                // 2026-11-15 根因修复：编辑器下原生组件缺失时 GetComponent 返回「假 null 死包装」
                //（ReferenceEquals 非空），?? 是 CLR 语义看不见它——AddComponent 从不执行，
                // 下一行 .alpha 即抛 MissingComponentException（木桩测试进场即炸）。改 Unity ==
                // 判空（同 BeginDissolve 口径）；打包后 GetComponent 返回真 null，两种写法等价。
                _flyGroup = GetComponent<CanvasGroup>();
                if (_flyGroup == null) _flyGroup = gameObject.AddComponent<CanvasGroup>();
            }
            _flyGroup.alpha = 0f;
            Pos = origin;
            _flyStartRot = Mathf.Sign(origin.x - TargetPos.x) * 10f;
            Rot = _flyStartRot;
            Scale = TargetScale * FlyStartScale;
            transform.SetAsLastSibling();
            ApplyTransform();
        }

        /// <summary>飞入推进（扇区 Tick 每帧调用）：二次贝塞尔 + easeInOutCubic（离堆慢起手/
        /// 入扇缓落——easeOut 前段全速实测太快看不见）；终点/终角/终缩放每帧取当前目标（重排
        /// 安全）；到达即交还常规 tween 并精确落位，兄弟序交还布局重建。</summary>
        public void TickFlight(float dt)
        {
            FlyT = Mathf.Clamp01(FlyT + dt / FlyDuration);
            float e = FlyT < 0.5f ? 4f * FlyT * FlyT * FlyT : 1f - Mathf.Pow(-2f * FlyT + 2f, 3f) / 2f; // easeInOutCubic
            Vector2 mid = (FlyFrom + TargetPos) * 0.5f + Vector2.up * _flyArcLift;
            float u = 1f - e;
            Pos = u * u * FlyFrom + 2f * u * e * mid + e * e * TargetPos;
            Rot = Mathf.Lerp(_flyStartRot, TargetRot, e);
            Scale = Mathf.Lerp(TargetScale * FlyStartScale, TargetScale, e);
            if (_flyGroup != null) _flyGroup.alpha = Mathf.Clamp01(e / 0.35f); // 前段淡入
            transform.SetAsLastSibling();
            ApplyTransform();
            if (FlyT >= 1f)
            {
                Flying = false;
                if (_flyGroup != null) _flyGroup.alpha = 1f;
                SnapToTarget();
                Fan?.OnFlyInDone(this); // 兄弟序/位姿交还正典布局
            }
        }

        /// <summary>飞入态复位（池回收/对账移除时调）：归还透明度，布局由对账重建。</summary>
        public void ResetFlyState()
        {
            Flying = false;
            if (_flyGroup != null) _flyGroup.alpha = 1f;
        }

        public void ApplyTransform()
        {
            var rt = (RectTransform)transform;
            rt.anchoredPosition = Pos;
            rt.localEulerAngles = new Vector3(0f, 0f, Rot);
            rt.localScale = new Vector3(Scale, Scale, 1f);
        }

        // ---- 按钮层（放置/发动） ----

        /// <summary>刷新按钮层显隐（悬停进入/点选变更/扇区对账后触发；无钩子=对手扇常态隐藏）。
        /// 2026-11-12 点选制：主人扇（OwnerSide）btn 层常开（费用栏 CostSquares 常驻），
        /// Use/Place 只在本卡被点选（Fan.SelectedCard）且钩子条件达成时亮——未选中/条件不达一律不亮；
        /// 其余扇维持旧口径（悬停+条件达成整层显隐）。SpUse 钮退役（2026-11-01）：
        /// 此处只剩放置/使用两钮。</summary>
        public void RefreshActionButtons()
        {
            EnsureChromeRefs();
            var hooks = Fan?.Hooks;
            if (hooks == null || Face == null)
            {
                HideActionButtons();
                return;
            }
            bool canUse, canPlace;
            if (hooks.OwnerSide)
            {
                Face.SetActionLayerVisible(true); // 费用栏常驻：btn 层（透明底板）恒开，显隐下沉到两钮
                bool selected = Fan.SelectedCard == this;
                canUse = selected && hooks.CanUse != null && hooks.CanUse(this);
                canPlace = selected && hooks.CanPlaceLand != null && hooks.CanPlaceLand(this);
            }
            else
            {
                canUse = hooks.CanUse != null && hooks.CanUse(this);
                canPlace = hooks.CanPlaceLand != null && hooks.CanPlaceLand(this);
                Face.SetActionLayerVisible(canUse || canPlace);
            }
            if (UseButton != null && UseButton.gameObject.activeSelf != canUse)
                UseButton.gameObject.SetActive(canUse);
            if (PlaceButton != null && PlaceButton.gameObject.activeSelf != canPlace)
                PlaceButton.gameObject.SetActive(canPlace);
        }

        /// <summary>btn 层件惰性解析兜底（2026-10-30）：Play 中域重载（Recompile-And-Continue）
        /// 会清空 NonSerialized 引用与运行时 onClick 监听、且不重跑 Create——旧卡实例字段全 null
        /// =费用方格不赋值/按钮全灭（现场：AHandCard CostSquares 空）。任一引用缺失时重解析+补
        /// 监听（监听随域重载同亡，不会叠加）；Create 正常接线过的实例短路。</summary>
        private void EnsureChromeRefs()
        {
            if (UseButton != null && PlaceButton != null && CostSquares != null) return;
            var useBtn = transform.Find("btn/Use")?.GetComponent<Button>();
            var placeBtn = transform.Find("btn/Place")?.GetComponent<Button>();
            var squares = (transform.Find("btn/NowCost/CostSquares") ?? transform.Find("btn/CostSquares"))
                ?.GetComponent<CostSquaresView>();
            if (UseButton == null && useBtn != null) { UseButton = useBtn; UiClickSfx.Attach(UseButton); UseButton.onClick.AddListener(OnUseClicked); }
            if (PlaceButton == null && placeBtn != null) { PlaceButton = placeBtn; UiClickSfx.Attach(PlaceButton); PlaceButton.onClick.AddListener(OnPlaceClicked); }
            if (CostSquares == null) CostSquares = squares;
        }

        /// <summary>收起按钮（出扇/复用/发起流程时）。主人扇（2026-11-12 点选制）只收
        /// Use/Place 两钮——btn 层保持开（CostSquares 费用栏常驻），费用数据由
        /// SetHandChrome→UpdateEffectCost 对账刷新；其余扇整层收（旧口径）。</summary>
        public void HideActionButtons()
        {
            if (Fan?.Hooks != null && Fan.Hooks.OwnerSide)
            {
                Face?.SetActionLayerVisible(true);
                if (UseButton != null && UseButton.gameObject.activeSelf)
                    UseButton.gameObject.SetActive(false);
                if (PlaceButton != null && PlaceButton.gameObject.activeSelf)
                    PlaceButton.gameObject.SetActive(false);
                return;
            }
            Face?.SetActionLayerVisible(false);
        }

        /// <summary>手牌卡按钮文案+费用方格（2026-10-30 定案；2026-11-01 抉择上卡+SpUse 退役）：
        /// 卡费只在手牌展示（btn/CostSquares，SetCards 对账时刷新；多主动法术=当前选中效果行费用）；
        /// 使用钮文案=召唤/使用/发动。
        /// 按钮显隐不在此处——RefreshActionButtons 按钩子逐钮评估。效果行接线（点击切选/边框）同拍完成。</summary>
        public void SetHandChrome(CardOverlayItem item)
        {
            if (item == null) return;
            EnsureChromeRefs(); // 域重载僵尸件自愈（字段 null=费用方格不赋值）
            EnsureFxRefs();     // 同上（特效层引用 null=边缘光不亮/透明框滞留）
            if (_chromeKey != item.Key)
            {
                SelectedEffectMode = 0;   // 池复用换卡：选行复位（默认第一模式行）
                _chromeKey = item.Key;
            }
            _chromeItem = item;
            UpdateUseLabel();
            WireEffectRows();
            UpdateEffectCost();
        }

        /// <summary>使用钮文案（2026-11-01 SpUse 退役·事件全走 Use）：按卡型 召唤/使用/发动。
        /// SetHandChrome 与切行共用。</summary>
        private void UpdateUseLabel()
        {
            if (_chromeItem == null) return;
            var type = _chromeItem.Supertype;
            string text = type == Cardtype.Creature ? "召唤"
                : type == Cardtype.Spell ? "使用" : "发动";
            SetButtonLabel(UseButton, text);
        }

        /// <summary>效果行接线（SetHandChrome 对账拍）：模式行点击=切换施放模式。
        /// ACardView.Apply 克隆/复用行对象，此处每拍 RemoveAllListeners 再挂
        ///（防对账叠加；prefab onClick 本空），行序=Item 平行表序。</summary>
        private void WireEffectRows()
        {
            var rows = Face != null ? Face.ActiveEffectRows : null;
            int modeCount = rows != null ? rows.Count : 0;
            int selMode = modeCount > 0 ? Mathf.Clamp(SelectedEffectMode, 0, modeCount - 1) : 0;
            for (int i = 0; i < modeCount; i++)
            {
                if (rows[i] == null) continue;
                int idx = i; // 闭包捕获
                WireRow(rows[i], () => SelectEffectMode(idx), i == selMode);
            }
        }

        private void WireRow(RectTransform row, UnityEngine.Events.UnityAction click, bool outlined)
        {
            var btn = row.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(click);
            }
            var outline = row.GetComponent<Outline>();
            if (outline != null) outline.enabled = outlined;
        }

        /// <summary>切换选中效果行（模式行点击入口）：边框/费用/使用钮文案联动（费用=该模式现付费）。
        /// 纯 UI 态，不设回合/阶段闸（出牌闸在拖拽/使用链上）。
        /// 行点击=点选本卡（2026-11-12 点选制；2026-11-20 回退恢复——11-15 全拖拽改版当日曾退役）：
        /// 按钮随选中亮（条件达成时）；拖拽出牌按当前选中行直入。</summary>
        public void SelectEffectMode(int index)
        {
            Fan?.SetSelected(this);
            var rows = Face != null ? Face.ActiveEffectRows : null;
            int n = rows != null && rows.Count > 0 ? rows.Count
                : (_chromeItem?.ActiveEffectCosts?.Count ?? 0);
            if (n <= 1) return;
            SelectedEffectMode = Mathf.Clamp(index, 0, n - 1);
            WireEffectRows();
            UpdateUseLabel();
            UpdateEffectCost();
        }

        /// <summary>费用方格刷新（对账/切行共用）：多主动法术=选中行 ActiveEffectCosts（净费口径）；
        /// 单主动法术=该效果净费+代价组（2026-11-09 定案——法术卡面费构筑期不占、真账在锚价，
        /// 卡净费恒 0 无信息量）；生物/结界=卡净费 Costs（旧口径）。
        /// 代价组（Cost2，2026-11-03 双组改版）=选中行效果级代价
        ///（ActiveEffectPayloadCosts，2026-11-06 逐行化），无则回落卡级 PayloadCost
        /// ——恒随卡（与费用行选择无关），无代价自动隐藏 Cost2。</summary>
        private void UpdateEffectCost()
        {
            if (CostSquares == null || _chromeItem == null) return;
            ElementCost cost = _chromeItem.Costs;
            ElementCost pay = _chromeItem.PayloadCost;
            {
                var modeCosts = _chromeItem.ActiveEffectCosts;
                if (modeCosts != null && modeCosts.Count > 1)
                {
                    int m = Mathf.Clamp(SelectedEffectMode, 0, modeCosts.Count - 1);
                    cost = modeCosts[m];
                    var payCosts = _chromeItem.ActiveEffectPayloadCosts;
                    if (payCosts != null && m < payCosts.Count && payCosts[m] != null)
                        pay = payCosts[m]; // 该模式行带效果级代价——代价组随行
                }
                else if (_chromeItem.Supertype == Cardtype.Spell && _chromeItem.ActiveEffectCost != null)
                {
                    // 单主动法术（2026-11-09）：费用组=该效果净费（发动费−抵扣）、
                    // 代价组=该效果级代价——与行级方格同源口径
                    cost = _chromeItem.ActiveEffectCost;
                    if (_chromeItem.ActiveEffectPayloadCost != null)
                        pay = _chromeItem.ActiveEffectPayloadCost;
                }
            }
            // null=0费卡（CardOverlayItem 零费不落 Costs）→传全零显单块灰「0」占位（2026-11-03）
            CostSquares.SetCosts(cost ?? new ElementCost());
            CostSquares.SetPayloadCosts(pay); // 有代价才显示 Cost2
        }

        private static void SetButtonLabel(Button button, string text)
        {
            if (button == null) return;
            var lbl = button.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null) lbl.text = text;
        }

        /// <summary>按钮点击（Button.onClick 接线）：主人扇保持点选态（2026-11-12——被拒可原地
        /// 重试；出牌/选格流程由宿主隐藏手牌扇=SetVisible(false) 清选），其余扇先收按钮再交宿主接管。</summary>
        public void OnUseClicked()
        {
            if (Fan?.Hooks?.OwnerSide != true) HideActionButtons();
            Fan?.Hooks?.OnUse?.Invoke(this);
        }

        public void OnPlaceClicked()
        {
            if (Fan?.Hooks?.OwnerSide != true) HideActionButtons();
            Fan?.Hooks?.OnPlaceLand?.Invoke(this);
        }

        // ---- 特效层接线 / 可发动边缘光 ----

        /// <summary>特效层接线（HandFanView.Create 时调用一次）：按名绑定预制体烘焙的特效节点——
        /// Glow（可发动边缘光）/ Frame_Creature·Frame_Enchantment·Frame_Spell（离场卡型透明框）。
        /// 节点在预制体内默认全关，显示分别由 SetPlayable / BeginDissolve 独占开关；缺节点=该
        /// 特效缺省（边缘光首次启用时警告一次，透明框静默无框）。</summary>
        public void WireFx()
        {
            _glowRoot = transform.Find("Glow") as RectTransform;
            _frameCreature = transform.Find("Frame_Creature") as RectTransform;
            _frameEnchantment = transform.Find("Frame_Enchantment") as RectTransform;
            _frameSpell = transform.Find("Frame_Spell") as RectTransform;
        }

        /// <summary>特效层件重解析（SetHandChrome 对账拍自愈，2026-12-13）：Play 中域重载
        /// （Recompile-And-Continue）会清空 NonSerialized 引用——存量卡实例的 Glow/Frame_*
        /// 引用全 null＝边缘光永不亮、离场后透明框滞留、主体停在半透明。两件首引用皆缺（未接线/
        /// 已重载）即重跑 WireFx；非离场中的卡顺手收掉可能滞留的透明框、主体透明度归位。</summary>
        private void EnsureFxRefs()
        {
            if (_glowRoot != null || _frameCreature != null) return;
            WireFx();
            if (Dissolving) return;
            HideFrames();
            var group = GetComponent<CanvasGroup>();
            if (group != null)
            {
                group.alpha = 1f;
                group.blocksRaycasts = true;
            }
        }

        /// <summary>可发动边缘光开关（宿主屏对账后逐卡设置）：开启=首次惰性装配并淡入，关闭=淡出
        ///（TickGlow 在 fade 归零时收尾关层——池复用/对账中转都友好退场）。gateArmed（2026-10-19
        /// 教学二·分支金圈）：卡上有限分支条件已达成时光圈换金色（材质 _ArmedColor）并叠沿边框
        /// 游走的高光（炉石金圈），区别于常规「费用可用」绿（材质 _Color）；池复用/重评每次覆写，
        /// 无脏态。</summary>
        public void SetPlayable(bool playable, bool gateArmed = false)
        {
            _fadeTarget = playable ? 1f : 0f;
            if (playable) EnsureGlowFx();
            if (_glowMat != null) _glowMat.SetFloat("_Armed", gateArmed ? 1f : 0f);
            if (playable && _glowRoot != null && !_glowRoot.gameObject.activeSelf)
                _glowRoot.gameObject.SetActive(true);
        }

        /// <summary>淡入淡出推进（扇区 Tick 统一调用）：火苗窜动/呼吸/游光全在 shader 内 _Time
        /// 自驱，此处只按 dt 线性缓动 _Fade（GlowFadeRate≈0.22s 过渡）；淡出归零后关层省一张 quad。</summary>
        public void TickGlow(float dt)
        {
            if (_glowRoot == null || _glowMat == null) return;
            if (Mathf.Abs(_fade - _fadeTarget) > 0.004f)
            {
                _fade = Mathf.MoveTowards(_fade, _fadeTarget, dt * GlowFadeRate);
                _glowMat.SetFloat("_Fade", _fade);
            }
            else if (_fadeTarget == 0f && _glowRoot.gameObject.activeSelf)
                _glowRoot.gameObject.SetActive(false);
        }

        /// <summary>边缘光装配（首次启用惰性执行一次）：Glow 节点换挂逐卡实例材质——源=预制体上
        /// 烘焙的材质资产（Assets/Art/Materials/SynergyUI_HandCardGlow，可调参数单源）；节点未挂
        /// 材质时回落按地址加载 shader 新建（无噪声贴图=火苗退化为均匀外晕）。几何按预制体实值
        /// 写入（见 ApplyFaceGeometry）。shader 缺失（未导入/未随包收录）整段降级为无边缘光并警告一次。</summary>
        private void EnsureGlowFx()
        {
            if (_glowRoot == null || _glowMat != null) return;
            var img = _glowRoot.GetComponent<Image>();
            var src = img != null && img.material != Graphic.defaultGraphicMaterial ? img.material : null;
            var shader = src != null ? src.shader : null;
            if (shader == null)
            {
                // 2026-10-18 真机修复口径沿用：Shader.Find 只搜玩家包本体，美术 shader 只在 art 包里
                //（玩家日志实锤找不到）——走 HotUpdateAssets（编辑器 AssetDatabase → 真机 bundle）
                shader = HotUpdateAssets.Load<Shader>("HandCardGlow", "Assets/Art/Shaders/HandCardGlow.shader");
            }
            if (shader == null)
            {
                if (!_glowWarned)
                {
                    _glowWarned = true;
                    Debug.LogWarning("[HandFan] SynergyUI/HandCardGlow shader 未找到"
                        + "（Assets/Art/Shaders/HandCardGlow.shader 未导入/未随包收录）——可发动边缘光缺省");
                }
                _glowRoot = null; // 后续路径全部静默跳过
                return;
            }

            _glowMat = src != null ? new Material(src) : new Material(shader);
            ApplyFaceGeometry(_glowMat, _glowRoot);
            _glowMat.SetFloat("_Seed", UnityEngine.Random.value * 97f); // 逐卡呼吸错相+噪声域错开
            _glowMat.SetFloat("_Fade", _fade);
            img.material = _glowMat;
        }

        /// <summary>卡面几何写入光层材质：卡面真值=嵌套 ACard 实例（缺=卡根）的 rect×本级缩放
        ///（2026-10-30：嵌套 ACard 带 0.6 缩放——须取「卡根系内视觉尺寸」，否则按 360×648 原尺寸
        /// 铺画布=卡四周大片溢出）；_QuadSize=光层自身画布在卡根系内的尺寸（预制体摆位实值，
        /// 用户改节点尺寸/缩放即改外扩边距；画布比卡面还小=异常摆位，回落外扩 30px）。</summary>
        private void ApplyFaceGeometry(Material mat, RectTransform layer)
        {
            var face = transform.Find("ACard") as RectTransform ?? (RectTransform)transform;
            Vector2 faceSize = Vector2.Scale(face.rect.size, face.localScale);
            if (faceSize.x < 1f || faceSize.y < 1f) faceSize = ((RectTransform)transform).rect.size;
            Vector2 quad = Vector2.Scale(layer.rect.size, layer.localScale);
            if (quad.x < faceSize.x || quad.y < faceSize.y) quad = faceSize + new Vector2(60f, 60f);
            mat.SetVector("_CardHalf", new Vector4(faceSize.x * 0.5f, faceSize.y * 0.5f, 0f, 0f));
            mat.SetVector("_QuadSize", new Vector4(quad.x, quad.y, 0f, 0f));
        }

        // ---- 离场演出（2026-12-13 炉石三段取前两段） ----

        /// <summary>离场演出起势（HandFanView 对账移除时调用＝引擎开始结算移卡的瞬间；确认使用/选格
        /// 阶段不经过对账移除，天然不触发）。按钮/边缘光同拍收起（悬停中的卡离场不残留交互件）、
        /// 指针射线关闭、渲染置顶（邻卡合拢期透明框盖在其上）。起势时卡处于隐藏（法术声明期藏卡/
        /// 拖拽期藏卡后直接离场）＝复现后只演框段——主体不回闪（旧版演出跑在隐藏对象上=完全不可见）。
        /// 卡型透明框节点缺失（预制体未烘焙/非三型卡）＝只演主体渐消。</summary>
        public void BeginDissolve()
        {
            if (Dissolving) return;
            Dissolving = true;
            _leaveT = 0f;
            Fresh = false;
            Flying = false;
            HideActionButtons();
            SetPlayable(false); // 边缘光目标转淡出（TickGlow 由退场驱动链继续推）
            _cardGroup = GetComponent<CanvasGroup>(); // 飞入淡入可能已建（共用件）；未建=自建（2026-11-12 ACardView 停建后转正路径）
            if (_cardGroup == null) _cardGroup = gameObject.AddComponent<CanvasGroup>();
            _cardGroup.blocksRaycasts = false; // 退场卡不再接指针
            _leaveFrameOnly = !gameObject.activeSelf;
            if (!gameObject.activeSelf) gameObject.SetActive(true); // 隐藏卡复现
            _cardGroup.alpha = _leaveFrameOnly ? 0f : 1f;
            _frameGroup = _chromeItem != null ? FrameOf(_chromeItem.Supertype) : null;
            if (_frameGroup != null)
            {
                _frameGroup.alpha = 0f;
                _frameGroup.gameObject.SetActive(true);
            }
            transform.SetAsLastSibling();
        }

        /// <summary>离场推进（HandFanView.Tick 退场列表驱动）：① 主体在 LeaveBodyFade 内渐消；透明框
        /// 在 LeaveFrameIn 内亮起，主体消失后残留 LeaveHold，再用 LeaveFrameFade 淡出。返回 true＝
        /// 演完可回池（无框卡=主体渐消完即回池）。</summary>
        public bool TickDissolve(float dt)
        {
            _leaveT += dt;
            // ① 手牌主体渐消（SmoothStep 自带钳位：过点后归零即停写）
            if (!_leaveFrameOnly && _cardGroup != null && _cardGroup.alpha > 0f)
                _cardGroup.alpha = 1f - Mathf.SmoothStep(0f, 1f, _leaveT / LeaveBodyFade);
            // ② 卡型透明高光框：亮起 → 残留 → 淡出
            if (_frameGroup == null) return _leaveT >= LeaveBodyFade;
            float fadeFrom = (_leaveFrameOnly ? 0f : LeaveBodyFade) + LeaveHold; // 淡出起点
            float a = Mathf.Clamp01(_leaveT / LeaveFrameIn);
            if (_leaveT > fadeFrom) a *= 1f - Mathf.SmoothStep(0f, 1f, (_leaveT - fadeFrom) / LeaveFrameFade);
            _frameGroup.alpha = a;
            return _leaveT >= fadeFrom + LeaveFrameFade;
        }

        /// <summary>离场态复位（播完回池/中途回手两种出口都过这里）：主体 alpha/射线归位+透明框收起。</summary>
        public void ResetDissolve()
        {
            Dissolving = false;
            _leaveT = 0f;
            _leaveFrameOnly = false;
            HideFrames();
            _frameGroup = null;
            if (_cardGroup != null)
            {
                _cardGroup.alpha = 1f;
                _cardGroup.blocksRaycasts = true;
            }
        }

        /// <summary>卡型→透明高光框的独立透明度件（生物=三角 / 结界=圆 / 法术=方；其余卡型无框）。
        /// 框节点的 CanvasGroup 随预制体烘焙且 ignoreParentGroups——不受卡根 CanvasGroup 主体渐消
        /// 牵连；缺节点/缺组件=null 不报错。</summary>
        private CanvasGroup FrameOf(Cardtype type)
        {
            RectTransform rt = type == Cardtype.Creature ? _frameCreature
                : type == Cardtype.Enchantment ? _frameEnchantment
                : type == Cardtype.Spell ? _frameSpell : null;
            return rt != null ? rt.GetComponent<CanvasGroup>() : null;
        }

        /// <summary>三个透明框全部收起（节点关+透明度归零）。</summary>
        private void HideFrames()
        {
            HideFrame(_frameCreature);
            HideFrame(_frameEnchantment);
            HideFrame(_frameSpell);
        }

        private static void HideFrame(RectTransform frame)
        {
            if (frame == null) return;
            var cg = frame.GetComponent<CanvasGroup>();
            if (cg != null) cg.alpha = 0f;
            if (frame.gameObject.activeSelf) frame.gameObject.SetActive(false);
        }

    }
}
