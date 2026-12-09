using System;
using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;
using CardCore.Network;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// 本地战报控制器（2026-10-18 BattleScreen 功能拆分第二块外迁——「对局日志=信息展现中间层」
    /// 北极星的第一块地基）：事件订阅白名单 + 时序整理（武装/挂起）+ 行入列渲染 + 面板开合动画。
    /// 纯 C# 类：Build 期 Bind 控件、StartNewGame 之前 Wire 订阅（时序红线——见 Wire 注释）、
    /// Updater 每帧 Tick、OnExit 时 Dispose 退订（EventManager 直订自管退订，不走 UIScreen 基类登记）。
    /// 行文本渲染单源=BattleEventText.ForLocal（本类只做订阅白名单+时序整理+入列）。
    /// </summary>
    public sealed class BattleLogController
    {
        private readonly List<Action> _unsubscribers = new List<Action>();

        private UiKit.Scroll _logList;
        private RectTransform _logLineTemplate;    // content 直属隐藏模板 lbl（战报行克隆源，样式归 prefab）
        private RectTransform _logListRect;        // log-list 高度动画目标（0↔700）
        private float _logListTarget;
        /// <summary>面板开↔收起实际切换通知（2026-11-11 btn-abstract 常驻改版）：手动 Toggle、
        /// 本地/联机连锁自动开合、联机开局复位同一单源发出——btn-abstract 卡组摘要行随日志
        /// 关闭/重开自动隐藏等消费方挂此事件。</summary>
        public event Action PanelToggled;
        private bool _autoOpened;                   // 连锁自动展开标记（2026-11-03：连锁结束只收自己开的——手动展开不关）
        private int _activeLineCount;               // 在役行数（池化口径：trim 按活动行计，池中 inactive 不算——childCount 含 inactive 不可用）
        private readonly Stack<TMP_Text> _linePool = new(); // 回收行池（2026-10-24 对象池定案：超限行回收复用不再 Destroy）
        private TMP_Text _seedLabel;                // 种子行（lbl-seed——BattleUI 烘焙，可缺）
        private UnityEngine.UI.Button _seedCopyBtn; // 复制钮（btn-copy-seed——点击=种子数字进剪贴板）
        private string _seedDigits = "";            // 当前展示种子（复制源）

        private const float LogListOpenHeight = 700f; // 展开定高（2026-10-16 晚改版：固定 0↔700，超出在面板内滚动）
        private const float LogListSpeed = 3500f; // px/s（700px≈0.2s 展开）

        // ==== 回放时间轴（2026-11-11 演出统一 S2·方案 §2.8：日志即进度条） ====
        // 进入 Replay：全量行一次预铺（池化行，**上限 TimelineMaxLines=1000——超出按步降采样**
        // （均匀抽行、末行必留），不走 Append 的 300 实时行回收——复盘「点任意一段跳转」前半局必须
        // 可达，300 截头曾致前半局不可点）；当前行高亮加粗、之前常态、之后暗淡；点击任意行=
        // onSeekFrame(FrameIndex) → BattlePlayhead.SeekTo 从该段首续播。行可点=克隆行补挂 Button
        //（非视觉组件+transition 关，不改版式不加节点）+ TMP 自身 raycastTarget；回放文本=
        // FullText ?? Text（本地同值/联机无遮蔽）。
        private const int TimelineMaxLines = 1000; // 时间轴铺行上限（方案 §2.8；超长局按步降采样——跳转粒度仍=帧）
        private readonly List<(TMP_Text label, int frameIndex, Color baseColor, FontStyle baseStyle)> _timeline = new();
        private bool _timelineMode; // 时间轴在铺（Append 入列即剥行点击——池化行复用防陈旧 Seek 监听）

        // ==== 回合跳转钮（2026-11-12 阶段2：时间轴按「第N回合」直达——与行点击两套入口并存） ====
        private readonly List<GameObject> _turnJumps = new();          // 回合跳转钮（随 ClearTimeline 销毁）
        private static readonly System.Text.RegularExpressions.Regex TurnNoRegex =
            new(@"回合\s*(\d+)", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static bool _turnJumpTplWarned; // 缺模板只警一次（防刷屏）

        /// <summary>展开面板（复盘入口——与连锁自动开合同口 SetLogTarget，走 PanelToggled 单源）。</summary>
        public void ShowTimeline()
        {
            _autoOpened = false; // 手动口径——连锁逻辑不替复盘收面板
            SetLogTarget(LogListOpenHeight);
        }

        /// <summary>铺时间轴（进入 Replay 一次调）：清现有行→预铺+行点击跳转；播放推进由
        /// SetTimelineCursor 高亮。onSeekFrame 收「该行归属帧号」（FrameIndex=-1 的帧前历史行=回开头 0）。
        /// 超过 TimelineMaxLines 按步降采样（均匀抽行+末行必留——被抽掉段的跳转由相邻保留行承载）。
        /// 回合跳转钮按全量行插入（2026-11-12 阶段2）——不受降采样影响，钮数=回合数。</summary>
        public void BeginTimeline(IReadOnlyList<BattleLogLine> lines, Action<int> onSeekFrame)
        {
            ClearTimeline();
            _timelineMode = true;
            if (lines == null || _logList?.Content == null || onSeekFrame == null) return;
            int count = lines.Count;
            int step = count > TimelineMaxLines ? (count + TimelineMaxLines - 1) / TimelineMaxLines : 1; // 均匀抽样步长
            int laid = 0;
            int turnNo = 0;
            for (int i = 0; i < count; i++)
            {
                var line = lines[i];
                if ((line.Flags & (byte)MatchLogLineFlags.TurnStart) != 0)
                {
                    var m = TurnNoRegex.Match(line.FullText ?? line.Text ?? "");
                    turnNo = m.Success && int.TryParse(m.Groups[1].Value, out var n) ? n : turnNo + 1;
                    LayTurnJump(line, turnNo, onSeekFrame); // 先插钮（保持"回合头之前"的行序）
                }
                if (i % step == 0)
                {
                    LayTimelineLine(line, i, count, onSeekFrame);
                    laid++;
                }
            }
            if (count > 0 && (count - 1) % step != 0) // 末行（终局行）必在盘——抽样没踩中时补铺
                LayTimelineLine(lines[count - 1], count - 1, count, onSeekFrame);
            if (_logListRect != null) _logList.ScrollToBottom();
            if (step > 1)
                Debug.Log($"[BattleLog] 时间轴降采样：{count} 行 → 抽样步长 {step}（铺 {laid + ((count - 1) % step != 0 ? 1 : 0)} 行，跳转粒度仍=帧）");
        }

        /// <summary>回合跳转钮（2026-11-12 阶段2）：克隆 content 下的隐藏模板 tpl-turn-jump，
        /// 文本「第N回合」，点击跳该回合首帧（=回合头行的 FrameIndex；-1 归 0）。
        /// 模板=预制体烘焙（Tools/烘焙/战斗回放控件），缺模板=Warning 一次并跳过，不崩。</summary>
        private void LayTurnJump(BattleLogLine line, int turnNo, Action<int> onSeekFrame)
        {
            if (_logList?.Content == null) return;
            var row = UiKit.CloneTemplateFrom(_logList.Content, "tpl-turn-jump", _logList.Content);
            if (row == null)
            {
                if (!_turnJumpTplWarned)
                {
                    _turnJumpTplWarned = true;
                    Debug.LogWarning("[BattleLog] log-list content 缺隐藏模板 tpl-turn-jump——回合跳转钮跳过（跑 Tools/烘焙/战斗回放控件）");
                }
                return;
            }
            row.SetAsLastSibling();
            var label = row.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = $"第{turnNo}回合";
            var btn = row.GetComponentInChildren<UnityEngine.UI.Button>(true);
            int frameIndex = line.FrameIndex < 0 ? 0 : line.FrameIndex;
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => onSeekFrame(frameIndex));
            }
            _turnJumps.Add(row.gameObject);
        }

        /// <summary>铺一行时间轴（克隆模板+样式+点击跳转；池化复用剥陈旧监听）。</summary>
        private void LayTimelineLine(BattleLogLine src, int index, int total, Action<int> onSeekFrame)
        {
            var (color, style) = StyleOf(src.Class);
            var label = TakeLine();
            if (label == null) return;
            _activeLineCount++;
            label.text = string.IsNullOrEmpty(src.FullText) ? src.Text : src.FullText; // 回放=无遮蔽版
            label.color = color;
            label.fontStyle = (FontStyles)style;
            label.raycastTarget = true; // TMP 自身作行点击射线目标（Button 无 graphic 也能收）
            int frameIndex = src.FrameIndex < 0 ? 0 : src.FrameIndex; // 帧前历史行（开局块）跳回开头
            var btn = label.GetComponent<UnityEngine.UI.Button>();
            if (btn == null)
            {
                btn = label.gameObject.AddComponent<UnityEngine.UI.Button>(); // 非视觉组件（铁律内许可）
                btn.transition = UnityEngine.UI.Selectable.Transition.None; // 零视觉侵扰
            }
            btn.onClick.RemoveAllListeners(); // 池化复用防陈旧监听
            btn.onClick.AddListener(() =>
            {
                Debug.Log($"[BattleLog] 时间轴点击：行 {index}/{total} → 帧 {frameIndex}");
                onSeekFrame(frameIndex);
            });
            _timeline.Add((label, frameIndex, color, style));
        }

        /// <summary>时间轴游标（播放器每帧调）：FrameIndex<=游标=已播（常态/当前行加粗）、之后暗淡；
        /// 自动静默滚动跟当前行。</summary>
        public void SetTimelineCursor(int frameIndex)
        {
            if (!_timelineMode || _timeline.Count == 0) return;
            int current = -1;
            for (int i = 0; i < _timeline.Count; i++)
            {
                var t = _timeline[i];
                bool played = t.frameIndex <= frameIndex; // 帧前历史行（0）恒已播
                var c = t.baseColor;
                c.a = played ? 1f : 0.4f; // 之后=暗淡
                t.label.color = c;
                t.label.fontStyle = (FontStyles)t.baseStyle;
                if (played) current = i;
            }
            if (current >= 0)
            {
                _timeline[current].label.fontStyle = FontStyles.Bold; // 当前行高亮（叠加原样式取 Bold）
                if (_timeline.Count > 1)
                    _logList.Rect.verticalNormalizedPosition =
                        Mathf.Clamp01(1f - current / (float)(_timeline.Count - 1)); // 滚动跟手
            }
        }

        /// <summary>清时间轴（退复盘/换剧本）：行全量回池+剥点击；回合跳转钮销毁；模式位归零
        ///（Append 恢复直入列）。</summary>
        private void ClearTimeline()
        {
            _timelineMode = false;
            for (int i = 0; i < _timeline.Count; i++)
            {
                var label = _timeline[i].label;
                if (label == null) continue; // 池中 fake-null（Content 重建随毁）
                var btn = label.GetComponent<UnityEngine.UI.Button>();
                if (btn != null) btn.onClick.RemoveAllListeners();
                label.gameObject.name = "lbl#pool";
                label.gameObject.SetActive(false);
                label.raycastTarget = true; // 模板默认态还原
                _activeLineCount--;
                _linePool.Push(label);
            }
            _timeline.Clear();
            for (int i = 0; i < _turnJumps.Count; i++) // 回合跳转钮（2026-11-12 阶段2）——克隆体不回池直接销毁
                if (_turnJumps[i] != null) UnityEngine.Object.Destroy(_turnJumps[i]);
            _turnJumps.Clear();
        }

        public BattleLogController(Func<Player, bool> isSelf)
        {
            // 观侧判（isSelf）已随二期 A 收编进 LocalFilmSource 行流——行文本/遮蔽口径由帧 Lines 携带；
            // 参数保留仅为屏侧构造契约稳定（p => p == P1），本类不再持状态。
        }

        /// <summary>控件绑定（Build 期一次）：滚动区+面板矩形；ClickSwallow 截断面板内点击冒泡
        ///（滚日志不误触 btn-log 收起）；初始收起（烘焙 700→开局不闪空面板）。</summary>
        public void Bind(UiKit.Scroll logList, RectTransform logListRect)
        {
            _logList = logList;
            _logListRect = logListRect;
            // 在役行数点账（池化配套）：跨 Mount 存留的旧活动行入账——trim/池化都以「活动行」为口径
            _activeLineCount = 0;
            if (_logList?.Content != null)
            {
                for (int i = 0; i < _logList.Content.childCount; i++)
                {
                    var ch = _logList.Content.GetChild(i);
                    if (ch.gameObject.activeSelf && ch.name == "lbl") _activeLineCount++;
                }
            }
            if (_logListRect != null)
            {
                _logListRect.gameObject.AddComponent<ClickSwallow>();
                _logListRect.sizeDelta = new Vector2(_logListRect.sizeDelta.x, 0f);
            }
        }

        /// <summary>种子行绑定（Build 期；节点由 BattleUI 烘焙在 log-list 面板内——lbl-seed 文本位 +
        /// btn-copy-seed 复制钮，排版随预制体；未烘焙 LogWarning 一次提示补位）。
        /// 2026-12-09 BattleUI 换肤：种子行已烘焙为面板底部常驻页脚 log-list/viewport/seed-row
        ///（lbl-seed + btn-copy-seed「复制」；带底色盖在滚动区之上、content 底部留白 56 让末行能滚到
        /// 它上方；放在滚动视口的遮罩内——面板收起（高度 0）时随视口裁掉，不挡 btn-log 的点击）。</summary>
        public void BindSeed(RectTransform scope)
        {
            if (scope == null) return;
            _seedLabel = UiKit.FindDeep(scope, "lbl-seed")?.GetComponent<TMP_Text>();
            _seedCopyBtn = UiKit.FindDeep(scope, "btn-copy-seed")?.GetComponent<UnityEngine.UI.Button>();
            if (_seedLabel == null || _seedCopyBtn == null)
            {
                Debug.LogWarning("[BattleLog] 日志种子行未烘焙（lbl-seed / btn-copy-seed）——随机种子展示待预制体补位");
                return;
            }
            _seedCopyBtn.onClick.RemoveAllListeners();
            _seedCopyBtn.onClick.AddListener(() =>
            {
                if (_seedDigits.Length > 0) GUIUtility.systemCopyBuffer = _seedDigits;
            });
        }

        /// <summary>种子展示刷新（2026-11-11 日志复现链）：本地=GameRng.Capture（StartNewGame 已钉）；
        /// 联机=RoomState.Seed（服务器开局定死回显）。值进复制源+文案。</summary>
        public void ShowSeed(int seed)
        {
            _seedDigits = seed.ToString();
            if (_seedLabel != null) _seedLabel.text = "随机种子：" + _seedDigits;
        }

        /// <summary>本地战报事件桥（二期 A·2026-11-11 LiveData 统一后收窄）：只订连锁自动开合——
        /// 行文本/时序整理（建局静默/自然抽挂起/阶段行放行）单源在 LocalFilmSource 的行流，
        /// 行经帧 Lines/轮外即时口入列（AppendLines）；接线时序红线不变（先于 StartNewGame）。</summary>
        public void Wire()
        {
            MatchLogService.Appended += OnAppended;
            _unsubscribers.Add(() => MatchLogService.Appended -= OnAppended);
        }

        private void OnAppended(MatchLogEntry entry)
        {
            AutoToggleForChain(entry?.Event); // 连锁自动开合（面板开合随事件即时——行入列归帧生产者）
        }

        /// <summary>连锁自动开合（2026-11-03 用户定案）：真连锁开始逆处理→展开、连锁结束→收起。
        /// 收口只针对本类自动开的展开——玩家手动展开在连锁期保持开（连锁结束不关）；手动 Toggle
        /// 即接管（解除自动标记）。纯阶段窗折返（主/结束阶段窗排干）不触发。
        /// 真连锁=结算开始时栈上真实对象 ≥2（2026-11-04 与战报行同判据 RealCount——单件窗口
        /// 是普通处理「开始处理」，不再自动弹面板）。</summary>
        private void AutoToggleForChain(IGameEvent e)
        {
            if (e is StackResolutionStartEvent s && s.TopItem != null && !s.TopItem.IsPhaseWindow
                && s.RealCount >= 2) // 单件窗口=普通处理，不开面板
            {
                if (_logListTarget <= 0f)
                {
                    SetLogTarget(LogListOpenHeight);
                    _autoOpened = true;
                }
            }
            else if (e is StackEmptyEvent se && se.HadRealItems)
            {
                if (_autoOpened)
                {
                    SetLogTarget(0f);
                    _autoOpened = false;
                }
            }
        }

        /// <summary>退订（OnExit 调用——Deactivate 内 FlushSubscriptions 与 OnExit 同步相邻无帧隙，语义等价）。</summary>
        public void Dispose()
        {
            foreach (var unsub in _unsubscribers) unsub();
            _unsubscribers.Clear();
        }

        // ==== 联机局入口（2026-11-11 C 案 v15 行流：服务端已完成渲染与时序整理，客户端纯入列） ====
        // 联机局无本地引擎→MatchLogService.Appended 无事件，Wire 不调用；行源=NetLogBatch
        //（服务端 MatchLogLineStream 产出——建局静默/自然抽挂起/阶段行放行/连锁旗标全在服务端单源）。

        /// <summary>联机局开局重置（StartNetFan 调，须先于行流到达）：连锁自动开合标记复位——
        /// 本类跨 Mount 存留，防上一局状态串进新局。</summary>
        public void ResetForNetMatch()
        {
            _autoOpened = false;
            SetLogTarget(0f); // 单源写入：上一局日志若开着，此处收起也走 PanelToggled（摘要行随之隐藏）
        }

        /// <summary>联机局连锁自动开合（旗标由服务端判定下发）：真连锁结算开始→展开、连锁结束→
        /// 收起（只收自动开的）。</summary>
        public void NetChainAutoToggle(bool chainStart, bool chainEnd)
        {
            if (chainStart)
            {
                if (_logListTarget <= 0f)
                {
                    SetLogTarget(LogListOpenHeight);
                    _autoOpened = true;
                }
            }
            else if (chainEnd && _autoOpened)
            {
                SetLogTarget(0f);
                _autoOpened = false;
            }
        }

        /// <summary>联机局行入口（v15 行流）：Kind→Class 走行流单源表，纯入列——零时序整理、
        /// 零渲染（服务端已定稿）。</summary>
        public void AppendServerLine(NetLogLine line)
        {
            if (line == null || string.IsNullOrEmpty(line.Text)) return;
            Append(line.Text, MatchLogLineStream.ClassOf(line.Kind));
        }

        // ==== 结算回放逐步放行（2026-10-19 逆结算步进定案；二期 A·LiveData 统一收口） ====
        // 旧 Hold/水位放行已退役：行由 LocalFilmSource 行流产出，随帧 Lines（播放器 AppendLines 口）
        // /轮外即时口/轮末尾行（收尾放出）入列——本类只管入列渲染与面板开合。

        /// <summary>帧行入列（二期 A·播放器 AppendLines 口）：本地实时逐帧放行——行文本/时序
        /// 已由帧生产者定稿，本口纯入列。Text=遮蔽版口径（本地局 FullText 同值）。</summary>
        public void AppendLines(IReadOnlyList<BattleLogLine> lines)
        {
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                if (l == null) continue;
                Append(l.Text, string.IsNullOrEmpty(l.Class) ? MatchLogLineStream.ClassOf(l.Kind) : l.Class);
            }
        }

        /// <summary>分类色/字形单源（Append 与时间轴 BeginTimeline 共用）。</summary>
        private static (Color color, FontStyle style) StyleOf(string cls) => cls switch
        {
            "log-line--turn" => (UiStyle.LogTurn, FontStyle.Bold),
            "log-line--phase" => (UiStyle.LogPhase, FontStyle.Normal),
            "log-line--combat" => (UiStyle.LogCombat, FontStyle.Normal),
            "log-line--effect" => (UiStyle.LogEffect, FontStyle.Normal), // 淡绿：效果发动/结算/指示物
            "log-line--card" => (UiStyle.LogCard, FontStyle.Normal),     // 灰：卡的打出/放置
            "log-line--system" => (UiStyle.LogSystem, FontStyle.Normal),
            _ => (UiStyle.LogBase, FontStyle.Normal),
        };

        /// <summary>外部行入口（终局呈现等非订阅路径）。</summary>
        public void Append(string text, string cls)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (_logList?.Content == null) return;

            // 2026-10-16 定案：战报行不再代码新建——克隆 content 直属隐藏模板 lbl（用户手调的
            // TMP 字体/字号/对齐/折行/CSF 全由 prefab 接管），代码只填文本与分类色。
            // 模板查找单源=EnsureLineTemplate（2026-11-11 P0 收口：与 TakeLine/BeginTimeline 共用）。
            if (!EnsureLineTemplate()) return;

            var (color, style) = StyleOf(cls);
            var label = TakeLine();
            if (label == null) return;
            _activeLineCount++;
            label.text = text;
            label.color = color;
            label.fontStyle = (FontStyles)style; // 枚举位同值（Normal/Bold）
            if (!_timelineMode)
            {
                // 池行可能带着时间轴期的 Button+监听复用（2026-11-11 S2）——非时间轴行剥监听防误跳转
                var stale = label.GetComponent<UnityEngine.UI.Button>();
                if (stale != null) stale.onClick.RemoveAllListeners();
            }

            while (_activeLineCount > MaxActiveLines) RecycleOldestLine();
            _logList.ScrollToBottom(); // 新增即滚底（2026-10-16 晚改版：行高由 VLG+CSF 自适应，见 prefab log-list content）
        }

        private const int MaxActiveLines = 300; // 在役行上限（同旧口径 300：超出回收最旧行——仅 Append 实时行路径；
                                                 // 时间轴铺行走独立 TimelineMaxLines（见 BeginTimeline——复盘须前半局可达）

        /// <summary>行模板惰性查找单源（2026-11-11 P0 修复：此前只在 Append 内做——回放全新屏
        /// 无任何 Append，BeginTimeline→TakeLine 直接解引用 null 模板炸 NRE）。Append/TakeLine 共用。</summary>
        private bool EnsureLineTemplate()
        {
            if (_logLineTemplate != null) return true;
            if (_logList?.Content == null) return false;
            for (int i = 0; i < _logList.Content.childCount; i++)
            {
                var ch = _logList.Content.GetChild(i);
                if (ch.name == "lbl" && !ch.gameObject.activeSelf)
                {
                    _logLineTemplate = (RectTransform)ch;
                    return true;
                }
            }
            Debug.LogWarning("[BattleLog] log-list content 缺隐藏模板 lbl，战报行丢弃");
            return false;
        }

        /// <summary>取一行（2026-10-24 对象池）：优先出池复用（回队尾+重激活），池空才克隆模板；
        /// 池中 fake-null（Content 重建随毁）逐个丢弃。复用行文本/色/字形由调用方全覆盖写。</summary>
        private TMP_Text TakeLine()
        {
            while (_linePool.Count > 0)
            {
                var pooled = _linePool.Pop();
                if (pooled == null) continue; // Unity fake-null：随 Content 销毁的僵尸丢弃
                var go = pooled.gameObject;
                go.name = "lbl"; // 回役复名（池化期名 lbl#pool——防模板扫描误中）
                go.transform.SetAsLastSibling(); // 池行保留旧层级位——VLG 按层级排版，复用必须回队尾
                go.SetActive(true);
                return pooled;
            }
            if (!EnsureLineTemplate()) return null; // 模板未就绪（P0：TakeLine 亦可能首达——回放屏无 Append）
            var lineGo = UnityEngine.Object.Instantiate(_logLineTemplate.gameObject, _logList.Content, false);
            lineGo.name = "lbl";
            lineGo.SetActive(true);
            return lineGo.GetComponent<TMP_Text>();
        }

        /// <summary>回收最旧活动行入池（改名 lbl#pool+熄活；模板/池行/非战报常驻行跳过；
        /// 无行可回收=计数漂移就地清零防死循环）。2026-11-11 btn-abstract 常驻 content（active
        /// 且层级在首）——回收只认名 lbl 的战报行，否则按钮会被改名熄活吃掉。时间轴行被回收时
        /// 联动剔除 _timeline 记账（游标/高亮不再指向死行）。</summary>
        private void RecycleOldestLine()
        {
            var content = _logList.Content;
            for (int i = 0; i < content.childCount; i++)
            {
                var ch = content.GetChild(i);
                if (!ch.gameObject.activeSelf || ch.name != "lbl") continue; // 模板/池行（inactive）+ 常驻非战报行（btn-abstract）
                ch.gameObject.name = "lbl#pool";
                ch.gameObject.SetActive(false);
                _activeLineCount--;
                var pooled = ch.GetComponent<TMP_Text>();
                _linePool.Push(pooled);
                for (int t = 0; t < _timeline.Count; t++) // 时间轴记账联动（命中即剔——label 引用同一 TMP）
                    if (ReferenceEquals(_timeline[t].label, pooled))
                    {
                        _timeline.RemoveAt(t);
                        break;
                    }
                return;
            }
            _activeLineCount = 0; // 实物与计数漂移（理论不可达）——校正退出
        }

        /// <summary>btn-log 切换面板高度目标（手动接管：解除连锁自动开合标记）。</summary>
        public void Toggle()
        {
            _autoOpened = false; // 手动操作即接管——连锁结束不再替用户收面板
            SetLogTarget(_logListTarget > 0f ? 0f : LogListOpenHeight);
            Debug.Log($"[BattleLog] btn-log 切换：目标高度 {_logListTarget:0}（展开={_logListTarget > 0f}）");
        }

        /// <summary>外部收板口（2026-12-01 教学非自由操作期 btn-log 隐藏联动——钮已藏面板不得独自
        /// 展开）：与 Toggle 不同，不碰连锁自动开合接管标记，纯收目标高度；已收=幂等静默。</summary>
        public void Close() => SetLogTarget(0f);

        /// <summary>目标高度单源写入（2026-11-11）：开↔收起实际切换时发 PanelToggled——
        /// 手动/本地连锁/联机连锁/开局复位全路径同口，btn-abstract 摘要行随日志关闭/重开自动隐藏。</summary>
        private void SetLogTarget(float target)
        {
            if (Mathf.Approximately(_logListTarget, target)) return;
            _logListTarget = target;
            PanelToggled?.Invoke();
        }

        /// <summary>面板高度动画（Updater 每帧）。</summary>
        public void Tick()
        {
            if (_logListRect == null) return;
            float h = Mathf.MoveTowards(_logListRect.sizeDelta.y, _logListTarget, Time.deltaTime * LogListSpeed);
            if (Mathf.Approximately(h, _logListRect.sizeDelta.y)) return;
            _logListRect.sizeDelta = new Vector2(_logListRect.sizeDelta.x, h);
            if (_logListTarget > 0f && h >= _logListTarget - 0.5f) _logList?.ScrollToBottom();
        }

        /// <summary>吞掉点击（IPointerClickHandler 实现即截断向父级 Button 冒泡——展开的日志面板内
        /// 点击/拖拽不得触发 btn-log 收起）。</summary>
        private sealed class ClickSwallow : MonoBehaviour, IPointerClickHandler
        {
            public void OnPointerClick(PointerEventData e) { }
        }
    }
}
