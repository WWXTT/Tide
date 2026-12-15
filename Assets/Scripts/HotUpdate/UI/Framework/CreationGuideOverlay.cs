using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Tide.HotUpdate;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// 教学五聚光灯覆盖层（2026-12-13 建；预制体 Assets/Art/Prefab/GuideSpotlight.prefab，根名 guide-overlay；
    /// 协调与界面切换在 <see cref="CreationGuide"/>）。
    /// 层级全烘焙、按名绑定，运行时只做几何贴合（与 EffectComposerScreen.FocusGuideFrame 的拉伸同一类做法，
    /// 不拼装 UI）：
    /// · 四块压暗（dim-top/bottom/left/right，拦射线）围出一个洞=当前步目标——洞外点不动；
    ///    无目标的解说步=整屏压暗（后面的界面全部点不动，只留气泡的「确定」和「退出教学」）；
    /// · 解说步（intro）洞口盖一块透明拦射件（hole-block）：只看不许点，点「确定」推进；
    /// · 操作步（do）洞内可操作，每帧轮询判据（Probe 单源）达成才推进；
    /// · 目标不可见时走回落目标并切成不压暗不拦截（如保存钮在校验通过前是隐藏的）；
    /// · 气泡（bubble：嵌套 TipPanel 解说卡 + lbl-feedback）自动摆在洞的上/下/左右；
    /// · lbl-feedback 镜像界面的描述条/toast 文案（原描述条被压暗盖住——拒绝原因、悬浮讲解都从这里看）。
    /// 覆盖层挂在界面根末位（盖住界面全部烘焙节点）；界面自己的 TipPanel 确认弹窗在其后实例化，
    /// 仍居其上可点。
    /// </summary>
    public sealed class CreationGuideOverlay : MonoBehaviour
    {
        private const float HolePad = 12f;      // 洞比目标大一圈（px）
        private const float FramePad = 6f;      // 高亮框外扩（描边只有内半段可渲染——外扩补偿，同 EffectComposer 口径）
        private const float BubbleGap = 16f;    // 气泡与洞的间距
        private const float ScreenMargin = 24f; // 气泡离屏幕边缘
        private const int ResolveRetryFrames = 30; // 目标暂未解析到时的重试间隔（帧）

        private RectTransform _rt;
        private RectTransform _screenRoot;
        private UIScreen _screen;
        private bool _playerEffectActive = true; // 玩家新效果的主动形态（卡牌编辑器段：@slotAdd 与 {槽型} 用）

        private readonly RectTransform[] _dims = new RectTransform[4]; // top / bottom / left / right
        private RectTransform _holeBlock;
        private RectTransform _frame;
        private RectTransform _bubble;
        private TMP_Text _msg;
        private TMP_Text _feedback;
        private TMP_Text _stepLabel;
        private Button _ok;
        private TMP_Text _okLabel;
        private GameObject _buttonRow;
        private AudioSource _voice;
        private TMP_Text _stripSource; // 界面描述条/toast 文本（镜像源）

        private readonly Vector3[] _corners = new Vector3[4];
        private int _shownStep = -1;
        private string _targetKey;      // 已解析的目标标识（path 或 fallback path）
        private RectTransform _targetNode;
        private int _resolveCooldown;   // 解析失败后的重试倒计时（帧）
        private bool _inFallback;
        private string _stripBase;      // 本步开始时描述条的文本（旧提示不重放）
        private string _feedbackShown;
        private bool _bubbleDirty = true;

        /// <summary>挂载：加载预制体、实例化到界面根末位、绑定节点、显示当前步。失败返回 null（已报错）。</summary>
        public static CreationGuideOverlay Mount(RectTransform screenRoot, string screenId, UIScreen screen)
        {
            if (screenRoot == null) return null;
            var prefab = HotUpdateAssets.Load<GameObject>(CreationGuide.OverlayPrefabName,
                UiKit.PrefabPath(CreationGuide.OverlayPrefabName));
            if (prefab == null)
            {
                Debug.LogError($"[CreationGuide] 预制体缺失：{UiKit.PrefabPath(CreationGuide.OverlayPrefabName)}");
                return null;
            }
            var go = UnityEngine.Object.Instantiate(prefab, screenRoot, false);
            go.name = "guide-overlay"; // 实例名去掉 (Clone) 后缀，保持按名断言口径
            var rt = (RectTransform)go.transform;
            rt.SetAsLastSibling(); // 界面根末位：盖住界面全部烘焙节点
            var overlay = go.GetComponent<CreationGuideOverlay>() ?? go.AddComponent<CreationGuideOverlay>();
            if (!overlay.Bind(screenRoot, screenId, screen))
            {
                UnityEngine.Object.Destroy(go);
                return null;
            }
            overlay.ShowStep();
            return overlay;
        }

        /// <summary>按名绑定预制体节点（缺节点报错不静默——与 UIScreen 深度按名绑定约定一致）。</summary>
        private bool Bind(RectTransform screenRoot, string screenId, UIScreen screen)
        {
            _rt = (RectTransform)transform;
            _screenRoot = screenRoot;
            _screen = screen;

            _dims[0] = FindNode("dim-top");
            _dims[1] = FindNode("dim-bottom");
            _dims[2] = FindNode("dim-left");
            _dims[3] = FindNode("dim-right");
            _holeBlock = FindNode("hole-block");
            _frame = FindNode("frame");
            _bubble = FindNode("bubble");
            var panel = UiKit.FindDeep(_rt, "tip-panel");
            _msg = panel != null ? UiKit.FindDeep(panel, "msg")?.GetComponent<TMP_Text>() : null;
            var okNode = panel != null ? UiKit.FindDeep(panel, "btn-ok") : null;
            _ok = okNode != null ? okNode.GetComponentInChildren<Button>(true) : null;
            _okLabel = _ok != null ? _ok.GetComponentInChildren<TMP_Text>(true) : null;
            _buttonRow = _ok != null ? _ok.transform.parent.gameObject : null;
            var noNode = panel != null ? UiKit.FindDeep(panel, "btn-no") : null;
            if (noNode != null) noNode.gameObject.SetActive(false); // 本层恒单键形态（确定）
            _feedback = _bubble != null ? UiKit.FindDeep(_bubble, "lbl-feedback")?.GetComponent<TMP_Text>() : null;
            var stepNode = UiKit.FindDeep(_rt, "lbl-step");
            _stepLabel = stepNode != null ? stepNode.GetComponent<TMP_Text>() : null;
            var exitNode = UiKit.FindDeep(_rt, "btn-exit");
            var exit = exitNode != null ? exitNode.GetComponentInChildren<Button>(true) : null;
            _voice = GetComponentInChildren<AudioSource>(true);

            bool ok = _dims[0] != null && _dims[1] != null && _dims[2] != null && _dims[3] != null
                      && _holeBlock != null && _frame != null && _bubble != null
                      && _msg != null && _ok != null && _okLabel != null && _buttonRow != null
                      && _feedback != null && _stepLabel != null && exit != null;
            if (!ok)
            {
                Debug.LogError("[CreationGuide] GuideSpotlight.prefab 节点不全（dim-*/hole-block/frame/bubble/"
                               + "tip-panel(msg,btn-ok,btn-no)/lbl-feedback/lbl-step/btn-exit）——教学五覆盖层不可用");
                return false;
            }

            // 高亮框材质：预制体未指定（仍是默认 UI 材质）时显式挂 GuideFrame 描边材质（shader 自驱闪烁）
            var frameImage = _frame.GetComponent<Image>();
            if (frameImage != null && frameImage.material == frameImage.defaultMaterial)
                frameImage.material = UiKit.GuideFrameMaterial();

            UiClickSfx.Attach(_ok, SfxId.UiConfirm); // 确定钮=确认音（与 TipPanel 口径一致）
            _ok.onClick.AddListener(OnOkClicked);
            UiClickSfx.Attach(exit, SfxId.UiCancel); // 退出教学=取消族
            exit.onClick.AddListener(OnExitClicked);

            if (_voice != null)
            {
                // 配音随 Voice 总线；不随暂停静音（解说卡口径，同 BattleTutorialDirector）
                _voice.playOnAwake = false;
                _voice.ignoreListenerPause = true;
                _voice.outputAudioMixerGroup = AudioService.VoiceGroup;
            }

            // 描述条镜像源：效果合成器/卡牌编辑器=desc-strip 的 lbl-prop-desc；卡组构筑=lbl-toast
            _stripSource = UiKit.FindDeep(screenRoot, screenId == "deck" ? "lbl-toast" : "lbl-prop-desc")
                ?.GetComponent<TMP_Text>();
            if (_stripSource == null)
                Debug.LogError($"[CreationGuide] 界面 {screenId} 缺描述条/toast 文本节点——气泡反馈镜像不可用");

            // 玩家新效果的主动/自动形态（卡牌编辑器段用）：与 CardComposerScreen.IsActiveEffect 同口径。
            // 库是文件读——只在挂载时判一次。
            _playerEffectActive = DetectPlayerEffectActive();
            return true;
        }

        private RectTransform FindNode(string name)
        {
            var node = UiKit.FindDeep(_rt, name);
            if (node == null) Debug.LogError($"[CreationGuide] GuideSpotlight.prefab 缺节点：{name}");
            return node;
        }

        /// <summary>玩家新效果是否主动形态：取首条基线外新效果的库图，按卡牌编辑器挂载闸的判据判
        ///（时机 ∈ 主动档）。查不到（库刚写盘/图缺头）按主动——生物两种槽都能挂，默认走主动槽。</summary>
        private static bool DetectPlayerEffectActive()
        {
            foreach (var id in TutorialCreationFlow.NewEffectIds)
            {
                var graph = EffectLibrarySerializer.LoadAll().FirstOrDefault(g => g != null && g.id == id);
                if (graph?.header != null) return CardComposerScreen.IsActiveEffect(graph.header);
            }
            return true;
        }

        // ======================================== 步骤呈现 ========================================

        /// <summary>显示步骤机当前步（挂载后/步进后调）：文案、确定钮、步数标签、反馈清空、配音。</summary>
        public void ShowStep()
        {
            var step = TutorialCreationFlow.Current;
            var stage = TutorialCreationFlow.CurrentStage;
            if (step == null || stage == null) return;

            int index = TutorialCreationFlow.StepIndex;
            _shownStep = index;
            _targetNode = null;
            _targetKey = null;
            _resolveCooldown = 0;
            _inFallback = false;

            _msg.text = FillTokens(step.text);
            bool isIntro = step.type == "intro";
            _buttonRow.SetActive(isIntro); // 操作步无确定钮——做到才前进
            if (isIntro) _okLabel.text = string.IsNullOrEmpty(step.okText) ? "确定" : step.okText;
            _stepLabel.text = $"{stage.name} {index + 1}/{stage.steps.Count}";

            _feedbackShown = null;
            _feedback.text = "";
            _feedback.gameObject.SetActive(false);
            _stripBase = StripText(); // 本步开始时描述条已有的内容不重放
            _bubbleDirty = true;

            Debug.Log($"[CreationGuide] 步骤 {stage.name} {index + 1}/{stage.steps.Count}"
                       + $" type={step.type} target={step.target ?? "全屏"} until={step.until ?? "-"}");
            PlayVoice(step.audio);
            Relayout();
        }

        /// <summary>文案占位：{槽型}=玩家新效果的槽类型中文（主动/自动）。</summary>
        private string FillTokens(string text)
            => string.IsNullOrEmpty(text) ? text : text.Replace("{槽型}", _playerEffectActive ? "主动" : "自动");

        private void OnOkClicked()
        {
            StopVoice();
            TutorialCreationFlow.ConfirmIntro(); // 段末确认会在本调用内换界面（本覆盖层随之销毁）——其后不再碰 this
        }

        private void OnExitClicked()
        {
            StopVoice();
            CreationGuide.ExitToMenu();
        }

        private void OnDestroy()
        {
            CreationGuide.NotifyOverlayDestroyed(this);
        }

        private void LateUpdate()
        {
            if (_shownStep < 0 || !TutorialCreationFlow.SessionActive) return;
            Relayout();
            MirrorStrip();
            PollProbe();
        }

        // ======================================== 聚光灯几何 ========================================

        /// <summary>按当前步贴合洞/高亮框/气泡（每帧——列表滚动、布局变化、目标显隐都跟得上）。</summary>
        private void Relayout()
        {
            var step = TutorialCreationFlow.Current;
            if (step == null || _rt == null) return;

            RectTransform target = null;
            bool inFallback = false;
            if (!string.IsNullOrEmpty(step.target))
            {
                target = ResolveTarget(step.target);
                if (target == null || !target.gameObject.activeInHierarchy)
                {
                    // 目标不可见（如保存钮在校验通过前隐藏）：走回落目标，回落期间不压暗不拦截
                    target = null;
                    if (!string.IsNullOrEmpty(step.fallback))
                    {
                        target = ResolveTarget(step.fallback);
                        inFallback = target != null && target.gameObject.activeInHierarchy;
                    }
                }
            }
            if (inFallback != _inFallback)
            {
                _inFallback = inFallback;
                _msg.text = inFallback && !string.IsNullOrEmpty(step.fallbackText)
                    ? FillTokens(step.fallbackText)
                    : FillTokens(step.text);
                _bubbleDirty = true;
            }

            bool hasTarget = !string.IsNullOrEmpty(step.target);
            bool hasHole = target != null;
            Rect hole = hasHole ? ComputeHole(target) : Rect.zero;
            if (hasHole && (hole.width <= 1f || hole.height <= 1f))
            {
                hasHole = false; // 目标被裁剪殆尽（滚出视口等）：按无洞处理，不露出半截洞
            }
            // 拦截：有洞=洞外拦；无目标=全屏拦（只看解说，后面界面点不动）；回落期不拦。
            // 指定了目标却解析不到/被裁没=不压暗不拦截——故障放行，不把玩家锁死在黑屏里
            //（无目标步 hasHole 恒 false：拦截条件必须单列，不能写成 hasHole 的派生）。
            bool block = !hasTarget || hasHole;
            bool fullDim = !hasTarget;
            bool intro = step.type == "intro";

            PlaceDims(hole, block && !inFallback, fullDim);
            SetActive(_holeBlock, block && !inFallback && hasHole && intro); // 解说步洞内只看不许点（全屏压暗本身已拦满屏）
            SetActive(_frame, hasHole);
            if (hasHole) SetAnchors(_holeBlock, hole.xMin, hole.yMin, hole.xMax, hole.yMax);
            if (hasHole)
            {
                // 高亮框钳在屏内：目标贴屏幕边时外扩的半边会画到屏外——描边只剩内半段可渲染，
                // 整条边随之看不见（右栏目标实测右侧描边丢失）
                var frameRect = Intersect(Rect.MinMaxRect(hole.xMin - FramePad, hole.yMin - FramePad,
                    hole.xMax + FramePad, hole.yMax + FramePad), _rt.rect);
                SetAnchors(_frame, frameRect.xMin, frameRect.yMin, frameRect.xMax, frameRect.yMax);
            }
            PlaceBubble(hasHole ? hole : (Rect?)null);
        }

        /// <summary>解析目标：@ 开头=动态目标；否则「a/b」作用域路径（a 在界面根下深找，b 在 a 下深找……
        /// 同名节点并存时用路径限定）。按目标标识缓存——深找是全树扫描，不每帧做；解析不到隔帧重试
        ///（多半是动态节点尚未建出）。</summary>
        private RectTransform ResolveTarget(string target)
        {
            if (_targetNode != null && _targetKey == target) return _targetNode;
            if (_resolveCooldown > 0)
            {
                _resolveCooldown--;
                return null;
            }
            RectTransform node;
            if (target.StartsWith("@", StringComparison.Ordinal)) node = ResolveDynamic(target);
            else
            {
                node = _screenRoot;
                foreach (var seg in target.Split('/'))
                {
                    node = node != null ? UiKit.FindDeep(node, seg) : null;
                    if (node == null) break;
                }
            }
            if (node == null)
            {
                _resolveCooldown = ResolveRetryFrames;
                return null;
            }
            _targetNode = node;
            _targetKey = target;
            return node;
        }

        /// <summary>动态目标单源：@slotAdd=按玩家新效果的主动/自动形态取「添加主动/自动效果」钮。</summary>
        private RectTransform ResolveDynamic(string token)
        {
            if (token != "@slotAdd") return null;
            var row = UiKit.FindDeep(_screenRoot, "add-slot");
            return row != null ? UiKit.FindDeep(row, _playerEffectActive ? "addeffect" : "addpassives") : null;
        }

        /// <summary>目标矩形（覆盖层本地坐标）：世界四角转本地 → 与滚动视口/遮罩祖先求交（不露出被裁掉的
        /// 内容）→ 外扩 pad → 钳在覆盖层内。</summary>
        private Rect ComputeHole(RectTransform target)
        {
            var rect = LocalRectOf(target);
            // 目标自身是滚动区：洞取视口矩形（content 超出视口的部分被裁掉，不该露出）
            var scroll = target.GetComponent<ScrollRect>();
            if (scroll != null && scroll.viewport != null) rect = Intersect(rect, LocalRectOf(scroll.viewport));
            // 遮罩祖先求交（RectMask2D / Mask 都按其矩形裁剪），到界面根为止
            for (var t = target.parent as RectTransform; t != null; t = t.parent as RectTransform)
            {
                if (t.GetComponent<RectMask2D>() != null || t.GetComponent<Mask>() != null)
                    rect = Intersect(rect, LocalRectOf(t));
                if (t == _screenRoot) break;
            }
            rect = Intersect(rect, _rt.rect);
            rect.xMin -= HolePad; rect.xMax += HolePad; rect.yMin -= HolePad; rect.yMax += HolePad;
            return Intersect(rect, _rt.rect);
        }

        private Rect LocalRectOf(RectTransform tr)
        {
            tr.GetWorldCorners(_corners);
            Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
            foreach (var c in _corners)
            {
                var p = _rt.InverseTransformPoint(c);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect Intersect(Rect a, Rect b)
            => Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
                Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        /// <summary>四块压暗围洞：上/下通栏，左右夹在洞的上下沿之间。不拦截=全隐；全屏压暗=只留上块铺满。</summary>
        private void PlaceDims(Rect hole, bool block, bool fullDim)
        {
            Rect area = _rt.rect;
            if (!block)
            {
                for (int i = 0; i < 4; i++) SetActive(_dims[i], false);
                return;
            }
            if (fullDim)
            {
                for (int i = 1; i < 4; i++) SetActive(_dims[i], false);
                SetActive(_dims[0], true);
                SetAnchors(_dims[0], area.xMin, area.yMin, area.xMax, area.yMax);
                return;
            }
            for (int i = 0; i < 4; i++) SetActive(_dims[i], true);
            SetAnchors(_dims[0], area.xMin, hole.yMax, area.xMax, area.yMax); // top
            SetAnchors(_dims[1], area.xMin, area.yMin, area.xMax, hole.yMin); // bottom
            SetAnchors(_dims[2], area.xMin, hole.yMin, hole.xMin, hole.yMax); // left
            SetAnchors(_dims[3], hole.xMax, hole.yMin, area.xMax, hole.yMax); // right
        }

        /// <summary>气泡摆位：有洞=洞的上方或下方（挑空间大的一侧），都放不下=洞的左右（挑空间大的一侧），
        /// 再放不下=退屏顶居中；无洞=屏幕居中。X 方向钳在屏内。</summary>
        private void PlaceBubble(Rect? holeNullable)
        {
            if (_bubble == null) return;
            if (_bubbleDirty)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(_bubble); // 文案/反馈变了：当场量出新高度
                _bubbleDirty = false;
            }
            Vector2 size = _bubble.rect.size;
            Rect area = _rt.rect;
            float left = area.xMin + ScreenMargin, right = area.xMax - ScreenMargin;
            float bottom = area.yMin + ScreenMargin, top = area.yMax - ScreenMargin;
            Vector2 center = area.center;

            if (holeNullable.HasValue)
            {
                Rect hole = holeNullable.Value;
                float halfW = size.x * 0.5f, halfH = size.y * 0.5f;
                float cx = Mathf.Clamp(hole.center.x, left + halfW, Mathf.Max(left + halfW, right - halfW));
                float cy = Mathf.Clamp(hole.center.y, bottom + halfH, Mathf.Max(bottom + halfH, top - halfH));
                float roomAbove = top - (hole.yMax + BubbleGap);
                float roomBelow = (hole.yMin - BubbleGap) - bottom;
                float roomLeft = (hole.xMin - BubbleGap) - left;
                float roomRight = right - (hole.xMax + BubbleGap);
                bool aboveFits = roomAbove >= size.y, belowFits = roomBelow >= size.y;
                bool leftFits = roomLeft >= size.x, rightFits = roomRight >= size.x;

                if (aboveFits && (!belowFits || roomAbove >= roomBelow))
                    center = new Vector2(cx, hole.yMax + BubbleGap + halfH);
                else if (belowFits)
                    center = new Vector2(cx, hole.yMin - BubbleGap - halfH);
                else if (leftFits && (!rightFits || roomLeft >= roomRight))
                    center = new Vector2(hole.xMin - BubbleGap - halfW, cy);
                else if (rightFits)
                    center = new Vector2(hole.xMax + BubbleGap + halfW, cy);
                else
                    center = new Vector2(0f, top - halfH); // 四周都放不下（洞几乎占满屏）：退屏顶居中
            }
            // 气泡锚=覆盖层中心：anchoredPosition 即相对中心偏移
            _bubble.anchoredPosition = center - area.center;
        }

        /// <summary>节点锚点直写（覆盖层本地坐标→归一化），偏移归零。</summary>
        private void SetAnchors(RectTransform node, float xMin, float yMin, float xMax, float yMax)
        {
            Rect area = _rt.rect;
            float w = Mathf.Max(1f, area.width), h = Mathf.Max(1f, area.height);
            node.anchorMin = new Vector2((xMin - area.xMin) / w, (yMin - area.yMin) / h);
            node.anchorMax = new Vector2((xMax - area.xMin) / w, (yMax - area.yMin) / h);
            node.offsetMin = Vector2.zero;
            node.offsetMax = Vector2.zero;
        }

        private static void SetActive(RectTransform node, bool active)
        {
            if (node != null && node.gameObject.activeSelf != active) node.gameObject.SetActive(active);
        }

        // ======================================== 反馈镜像 / 判据轮询 ========================================

        private string StripText()
            => _stripSource != null && _stripSource.gameObject.activeInHierarchy ? _stripSource.text ?? "" : "";

        /// <summary>镜像界面描述条/toast：文本相对本步基线变了才上气泡（压暗后原描述条被盖住——
        /// 挂载被拒的原因、悬浮讲解都从这里看）。</summary>
        private void MirrorStrip()
        {
            string current = StripText();
            if (current == _feedbackShown) return;
            _feedbackShown = current;
            bool show = !string.IsNullOrEmpty(current) && current != _stripBase;
            if (!show && !_feedback.gameObject.activeSelf) return;
            _feedback.text = show ? current : "";
            _feedback.gameObject.SetActive(show);
            _bubbleDirty = true;
        }

        /// <summary>当前步是操作步且判据已达成 → 推进（含「重进操作链时已满足的步自动跳过」）。</summary>
        private void PollProbe()
        {
            var step = TutorialCreationFlow.Current;
            if (step == null || step.type != "do" || string.IsNullOrEmpty(step.until)) return;
            if (Probe(step.until)) TutorialCreationFlow.NotifyDoDone(step.until);
        }

        /// <summary>判据 id 全集（验证器校验配置只引用本表——与 Probe 的 case 一一对应）。</summary>
        public static readonly string[] ProbeIds =
        {
            "effect.atomFilled", "effect.saved",
            "card.statsFilled", "card.slotAdded", "card.effectAttached", "card.saved",
            "deck.copied", "deck.hasNewCard", "deck.saved",
        };

        /// <summary>操作步判据单源（配置 until 的合法取值）。宏检查点三判据读 TutorialCreationFlow.CurrentStep
        ///（保存挂钩差集检测推进，不逐帧读文件）；界面内状态走各屏的 internal 只读探针（Guide* 前缀）。</summary>
        private bool Probe(string until)
        {
            switch (until)
            {
                case "effect.atomFilled":
                {
                    var s = _screen as EffectComposerScreen;
                    return s != null && s.GuideTrunkAtomCount > 0;
                }
                case "effect.saved":
                    return TutorialCreationFlow.CurrentStep() >= 1;
                case "card.statsFilled":
                {
                    var s = _screen as CardComposerScreen;
                    return s != null && s.GuideStatsFilled();
                }
                case "card.slotAdded":
                {
                    var s = _screen as CardComposerScreen;
                    return s != null && s.GuideHasEmptySlot(_playerEffectActive);
                }
                case "card.effectAttached":
                {
                    var s = _screen as CardComposerScreen;
                    return s != null && s.GuideHasAnyEffect(TutorialCreationFlow.NewEffectIds);
                }
                case "card.saved":
                    return TutorialCreationFlow.CurrentStep() >= 2;
                case "deck.copied":
                {
                    var s = _screen as DeckBuilderScreen;
                    return s != null && s.GuidePlayerDeckLoaded();
                }
                case "deck.hasNewCard":
                {
                    var s = _screen as DeckBuilderScreen;
                    return s != null && s.GuideDeckHasAnyCard(TutorialCreationFlow.QualifyingCardIds);
                }
                case "deck.saved":
                    return TutorialCreationFlow.CurrentStep() >= 3;
                default:
                    return false; // 未知判据 id：验证器已拦，运行时不推进
            }
        }

        // ======================================== 配音（可选） ========================================

        /// <summary>步骤配音（audio 空=纯文字）：热更包 AudioClip，地址=文件名+路径双试；文件缺失记日志静默。</summary>
        private void PlayVoice(string audio)
        {
            StopVoice();
            if (string.IsNullOrEmpty(audio) || _voice == null) return;
            var clip = HotUpdateAssets.Load<AudioClip>(audio, TutorialAudioPaths.EditorPath(BattleEntry.TutorialId, audio));
            if (clip == null)
            {
                Debug.Log($"[CreationGuide] 教学语音未找到（文字照常）：{audio}");
                return;
            }
            _voice.clip = clip;
            _voice.Play();
        }

        private void StopVoice()
        {
            if (_voice != null && _voice.isPlaying) _voice.Stop();
        }
    }
}
