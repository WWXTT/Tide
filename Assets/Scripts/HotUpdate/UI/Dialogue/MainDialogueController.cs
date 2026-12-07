using System;
using System.Collections.Generic;
using System.Threading;
using CardCore;
using Cysharp.Threading.Tasks;
using Tide.HotUpdate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// 主界面 Amy 对话控制器（2026-12-07）：把 Assets/Configs/MainDialogue.json 的对话树
    /// 驱动到 MainUI.prefab 烘焙的 panel-dialogue 上——文本逐字显示、选项按行生成、
    /// 台词/选项触发 Live2D 动作与口型。**文本一句都不写在这里**，改台词只改配置。
    ///
    /// 帧驱动说明：打字机走 UniTask.Delay（每字 CharIntervalSeconds），不依赖 MonoBehaviour，
    /// 主菜单屏销毁时 Close() 取消；选项在打字完成后才显示（打字中点击正文=跳过）。
    ///
    /// 配音（2026-12-08）：行上有 voice 时由 <see cref="AmyVoicePlayer"/> 播 Assets/Audio/Voice/Amy/<voice>.mp3，
    /// 打字间隔按「配音时长 / 字数」推算，文字和语音一起收尾；口型由 CubismCharacterDriver 取音源 RMS
    /// 驱动（无配音的行仍用打字机假口型）。跳过/关闭会立刻停配音并把口型归零。
    ///
    /// 进度分支（2026-12-08）：选项带 progress 时按玩家教学进度/木桩 AI 战绩选目标行
    /// （「我应该做什么」的 4 个变体），见 <see cref="MatchesProgressCondition"/>。
    ///
    /// 选项上限 = 面板烘焙的按钮槽位数 <see cref="MaxChoices"/>（当前 4）；配置超出会截断并报错，
    /// 想加槽位就改 MainUI.prefab（加 btn-choice-N / lbl-choice-N）再把 MaxChoices 调大。
    /// </summary>
    public sealed class MainDialogueController
    {
        /// <summary>面板烘焙的选项按钮槽位数（btn-choice-0..3）。</summary>
        public const int MaxChoices = 4;

        /// <summary>无配音时的逐字间隔（秒）。中文 0.03s≈33 字/秒，长句约 2~3 秒读完。</summary>
        private const float CharIntervalSeconds = 0.03f;

        /// <summary>有配音时的逐字间隔下限/上限（秒）：按配音时长均摊，太短会闪、太长会拖。</summary>
        private const float MinVoiceCharIntervalSeconds = 0.02f;
        private const float MaxVoiceCharIntervalSeconds = 0.25f;

        /// <summary>本次启动是否已自动打过招呼（跨屏实例保留；只自动开一次，之后靠"对话"按钮）。</summary>
        private static bool _greetedThisLaunch;

        /// <summary>配置缓存（静态：主菜单反复进出不重复读盘；ReloadConfig 可强制重读）。</summary>
        private static MainDialogueTable _table;

        private readonly RectTransform _panel;
        private readonly TMP_Text _speaker;
        private readonly TMP_Text _body;
        private readonly Button _skipButton;
        private readonly Button[] _choiceButtons;
        private readonly TMP_Text[] _choiceLabels;

        /// <summary>当前这行实际显示的选项（≤MaxChoices；空行会自动补「（结束）」）。</summary>
        private readonly List<MainDialogueChoice> _visibleChoices = new List<MainDialogueChoice>(MaxChoices);

        /// <summary>本次对话框会话内已选过的 once 选项（key=来源行 id + 文案；Open 时清空）。</summary>
        private readonly HashSet<string> _usedChoices = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>当前显示的选项属于哪一行（choicesFrom 时=被沿用的提问行 id，用于记 once 状态）。</summary>
        private string _choiceOwnerId = "";

        /// <summary>id → 行（每次读配置重建）。</summary>
        private readonly Dictionary<string, MainDialogueLine> _lines =
            new Dictionary<string, MainDialogueLine>(StringComparer.Ordinal);

        /// <summary>配音播放器（由 MainMenuScreen 在 panel-dialogue 上挂；null=纯文字）。</summary>
        private readonly AmyVoicePlayer _voice;

        private MainDialogueLine _current;
        private CancellationTokenSource _typing;
        private bool _isTyping;
        private bool _hasVoice;
        private string _fullText = "";

        public MainDialogueController(RectTransform panel, TMP_Text speaker, TMP_Text body,
            Button skipButton, Button[] choiceButtons, TMP_Text[] choiceLabels, AmyVoicePlayer voice = null)
        {
            _panel = panel;
            _speaker = speaker;
            _body = body;
            _skipButton = skipButton;
            _choiceButtons = choiceButtons ?? Array.Empty<Button>();
            _choiceLabels = choiceLabels ?? Array.Empty<TMP_Text>();
            _voice = voice;

            if (_skipButton != null) _skipButton.onClick.AddListener(SkipTyping);
            for (int i = 0; i < _choiceButtons.Length; i++)
            {
                int index = i; // 闭包捕获
                if (_choiceButtons[i] != null) _choiceButtons[i].onClick.AddListener(() => OnChoice(index));
            }

            if (_panel != null) _panel.gameObject.SetActive(false); // 默认收起（预制体里也烘焙成 inactive）
        }

        /// <summary>对话框开/关通知（true=已打开）。主菜单用它把菜单列表收起/放回——对话是模态的，
        /// 面板铺在底部会盖住左侧菜单按钮，不收起菜单的话按钮点不到。</summary>
        public event Action<bool> OpenStateChanged;

        /// <summary>对话框是否打开。</summary>
        public bool IsOpen => _panel != null && _panel.gameObject.activeSelf;

        /// <summary>打开对话框并显示起始行（null=配置 entry；entry 空=第一行）。</summary>
        public void Open(string startId = null)
        {
            if (_panel == null) return;
            if (!EnsureTable()) return;

            string id = startId;
            if (string.IsNullOrEmpty(id))
                id = !string.IsNullOrEmpty(_table.entry) ? _table.entry
                    : (_table.lines.Length > 0 ? _table.lines[0].id : null);
            if (string.IsNullOrEmpty(id) || !_lines.TryGetValue(id, out var line))
            {
                Debug.LogWarning($"[MainDialogue] 起始行不存在：{id}（检查 {MainDialogueTable.ConfigRelativePath}）");
                return;
            }

            _usedChoices.Clear(); // 每次重新打开=新会话：once 选项重新出现
            _panel.gameObject.SetActive(true);
            _panel.SetAsLastSibling(); // 压在主菜单/设置之上（设置面板是更早的兄弟节点）
            OpenStateChanged?.Invoke(true);
            ShowLine(line);
        }

        /// <summary>关闭对话框（取消打字、归零口型、清选项）。</summary>
        public void Close()
        {
            bool wasOpen = IsOpen;
            CancelTyping();
            _isTyping = false;
            _hasVoice = false;
            _current = null;
            if (_voice != null) _voice.Stop();
            Live2DTalkBridge.SetMouth(0f);
            HideChoices();
            if (_panel != null) _panel.gameObject.SetActive(false);
            if (wasOpen) OpenStateChanged?.Invoke(false);
        }

        /// <summary>"对话"按钮：开着就关，关着就开。</summary>
        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        /// <summary>第一次进主菜单自动开一次（演示/引导用；不想要就删 MainMenuScreen.OnEnter 里的调用）。</summary>
        public void TryAutoGreet()
        {
            if (_greetedThisLaunch) return;
            _greetedThisLaunch = true;
            Open();
        }

        /// <summary>打字机跳过：把当前行一次性补全并显示选项（点击正文触发）。</summary>
        public void SkipTyping()
        {
            if (!_isTyping || _current == null) return;
            CancelTyping();
            _isTyping = false;
            _hasVoice = false;
            if (_voice != null) _voice.Stop(); // 跳过=连配音一起收，避免文字停了声音还在说
            if (_body != null) _body.text = _fullText;
            Live2DTalkBridge.SetMouth(0f);
            RefreshChoices();
        }

        /// <summary>配置热重载（编辑器/调试用；下次 Open 重新读盘）。</summary>
        public static void ReloadConfig()
        {
            _table = null;
            _greetedThisLaunch = false;
        }

        // ============================================================ 内部 ============================================================

        private void ShowLine(MainDialogueLine line)
        {
            if (line == null)
            {
                Close();
                return;
            }

            _current = line;
            _fullText = line.text ?? "";
            if (_speaker != null) _speaker.text = string.IsNullOrEmpty(line.speaker) ? "Amy" : line.speaker;
            if (_body != null) _body.text = "";

            // 台词级 Live2D 反应（无立绘场景全部 no-op）：先做动作/表情，再开始打字口型
            Live2DTalkBridge.PlayGesture(line.gesture);
            Live2DTalkBridge.SetExpression(line.expression);

            // 配音先起：有配音时按「配音时长 / 字数」均摊打字间隔，文字和声音一起收尾；
            // 缺配音则回落固定 0.03s + 打字机假口型（口型由驱动取音源 RMS 的那条路只在有配音时走）。
            float interval = CharIntervalSeconds;
            _hasVoice = false;
            if (_voice != null)
            {
                _voice.Stop(); // 上一行可能还在播（正常路径 ShowLine 前已 Stop，这里兜底）
                if (!string.IsNullOrEmpty(line.voice) && _voice.Play(line.voice))
                {
                    _hasVoice = true;
                    float length = _voice.ClipLength;
                    if (length > 0.05f)
                        interval = Mathf.Clamp(length / Mathf.Max(1, _fullText.Length),
                            MinVoiceCharIntervalSeconds, MaxVoiceCharIntervalSeconds);
                }
            }
            if (!_hasVoice) Live2DTalkBridge.SetMouth(0f);

            HideChoices();
            CancelTyping();
            _typing = new CancellationTokenSource();
            _isTyping = true;
            TypeAsync(_fullText, interval, _typing.Token).Forget();
        }

        /// <summary>逐字显示；完成（未被跳过）时补全全文并弹选项。
        /// 有配音时口型交给 CubismCharacterDriver 的 RMS 驱动，这里不再写假口型。</summary>
        private async UniTaskVoid TypeAsync(string text, float interval, System.Threading.CancellationToken ct)
        {
            try
            {
                for (int i = 1; i <= text.Length; i++)
                {
                    if (_body != null) _body.text = text.Substring(0, i);
                    // 无配音时才用打字机假口型（与字流不同拍的正弦，读起来像在说话而不是节拍器）
                    if (!_hasVoice)
                        Live2DTalkBridge.SetMouth(0.15f + 0.5f * Mathf.Abs(Mathf.Sin(i * 1.7f)));
                    await UniTask.Delay(TimeSpan.FromSeconds(interval), cancellationToken: ct);
                }
            }
            catch (OperationCanceledException)
            {
                // 跳过/关闭：由 SkipTyping/Close 负责收尾
            }
            finally
            {
                if (!ct.IsCancellationRequested && _current != null)
                {
                    if (_body != null) _body.text = text;
                    _isTyping = false;
                    if (!_hasVoice) Live2DTalkBridge.SetMouth(0f);
                    RefreshChoices();
                }
            }
        }

        private void OnChoice(int index)
        {
            if (_isTyping || index < 0 || index >= _visibleChoices.Count) return;

            var choice = _visibleChoices[index];
            if (choice.once) _usedChoices.Add(ChoiceKey(_choiceOwnerId, choice.label)); // 先记账，再跳转
            ExecuteAction(choice);
            Live2DTalkBridge.Nod(); // 选项确认反馈（等同对话层事件动作）

            string nextId = ResolveNext(choice);
            if (string.IsNullOrEmpty(nextId))
            {
                Close();
                return;
            }

            if (_lines.TryGetValue(nextId, out var next))
                ShowLine(next);
            else
            {
                Debug.LogWarning($"[MainDialogue] 选项指向不存在的行：{nextId}，关闭对话框");
                Close();
            }
        }

        /// <summary>按当前行刷新选项按钮（超出 MaxChoices 截断；无选项补「（结束）」）。
        /// choicesFrom 非空时改用来源行的选项（答完一条后把剩下的问题选项重新弹出来）；
        /// once/requires 在这里过滤，已选过的选项和登录态不满足的选项不出现。</summary>
        private void RefreshChoices()
        {
            _visibleChoices.Clear();

            string ownerId = _current?.id ?? "";
            var src = _current?.choices;
            if (_current != null && !string.IsNullOrEmpty(_current.choicesFrom)
                && _lines.TryGetValue(_current.choicesFrom, out var sourceLine))
            {
                ownerId = _current.choicesFrom;
                src = sourceLine.choices;
            }
            _choiceOwnerId = ownerId;

            if (src != null)
            {
                foreach (var c in src)
                {
                    if (c == null || string.IsNullOrEmpty(c.label)) continue;
                    if (!IsChoiceAvailable(ownerId, c)) continue;
                    _visibleChoices.Add(c);
                }
            }

            if (_visibleChoices.Count == 0)
                _visibleChoices.Add(new MainDialogueChoice { label = "（结束）", next = "" });

            if (_visibleChoices.Count > MaxChoices)
            {
                Debug.LogError($"[MainDialogue] 选项 {_visibleChoices.Count} 个，超过面板槽位 {MaxChoices}，"
                    + "已截断——加槽位请改 MainUI.prefab 的 btn-choice-N 并调大 MaxChoices");
                _visibleChoices.RemoveRange(MaxChoices, _visibleChoices.Count - MaxChoices);
            }

            for (int i = 0; i < _choiceButtons.Length; i++)
            {
                bool on = i < _visibleChoices.Count;
                if (_choiceButtons[i] != null) _choiceButtons[i].gameObject.SetActive(on);
                if (on && i < _choiceLabels.Length && _choiceLabels[i] != null)
                    _choiceLabels[i].text = _visibleChoices[i].label;
            }
        }

        private void HideChoices()
        {
            _visibleChoices.Clear();
            foreach (var b in _choiceButtons)
                if (b != null) b.gameObject.SetActive(false);
        }

        /// <summary>once/requires 过滤：登录态走 TapBridge（单机风味/未装模块=false）。</summary>
        private bool IsChoiceAvailable(string ownerId, MainDialogueChoice choice)
        {
            if (choice.once && _usedChoices.Contains(ChoiceKey(ownerId, choice.label))) return false;

            if (!string.IsNullOrEmpty(choice.requires))
            {
                var cond = choice.requires.Trim().ToLowerInvariant();
                bool loggedIn = TapBridge.IsLoggedIn;
                if (cond == "loggedout" && loggedIn) return false;
                if (cond == "loggedin" && !loggedIn) return false;
            }

            return true;
        }

        /// <summary>once 选项的会话内唯一键（同一行 + 同一文案）。</summary>
        private static string ChoiceKey(string ownerId, string label) => ownerId + "\u001F" + label;

        /// <summary>选项跳转目标：progress 非空时按顺序取第一个满足条件的分支，都不满足回落 next。</summary>
        private static string ResolveNext(MainDialogueChoice choice)
        {
            if (choice.progress != null)
            {
                foreach (var c in choice.progress)
                {
                    if (c == null || string.IsNullOrEmpty(c.next)) continue;
                    if (MatchesProgressCondition(c.when)) return c.next;
                }
            }
            return choice.next;
        }

        /// <summary>进度条件（2026-12-08「我应该做什么」）：
        /// tutorialEarly=未完成教学且未到毕业连战；tutorialLunzhuan=当前该打毕业连战；
        /// tutorialDone=四课全完成；neuralBeaten=四课完成且木桩 AI 档（DummyDifficulty=2）赢过。</summary>
        private static bool MatchesProgressCondition(string when)
        {
            switch ((when ?? "").Trim().ToLowerInvariant())
            {
                case "tutorialearly":
                    return !TutorialProgressManager.Instance.IsTutorialDone
                        && TutorialProgressManager.Instance.NextTutorialId != TutorialProgressManager.LunzhuanId;
                case "tutoriallunzhuan":
                    return TutorialProgressManager.Instance.NextTutorialId == TutorialProgressManager.LunzhuanId;
                case "tutorialdone":
                    return TutorialProgressManager.Instance.IsTutorialDone;
                case "neuralbeaten":
                    return TutorialProgressManager.Instance.IsTutorialDone
                        && ChallengeProgressManager.Instance.NeuralDummyBeaten;
                case "always":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>选项附带动作：目前只有 copy（复制 QQ 群号到系统剪贴板）。</summary>
        private static void ExecuteAction(MainDialogueChoice choice)
        {
            if (string.IsNullOrEmpty(choice.action)) return;
            switch (choice.action.Trim().ToLowerInvariant())
            {
                case "copy":
                    if (!string.IsNullOrEmpty(choice.actionValue))
                    {
                        GUIUtility.systemCopyBuffer = choice.actionValue;
                        Debug.Log($"[MainDialogue] 已复制到剪贴板：{choice.actionValue}");
                    }
                    break;
            }
        }

        private void CancelTyping()
        {
            if (_typing == null) return;
            _typing.Cancel();
            _typing.Dispose();
            _typing = null;
        }

        private bool EnsureTable()
        {
            if (_table != null) return true;

            var raw = TidePaths.ReadConfigText(MainDialogueTable.ConfigRelativePath);
            if (string.IsNullOrEmpty(raw))
            {
                Debug.LogWarning($"[MainDialogue] 读不到 {MainDialogueTable.ConfigRelativePath}（对话不显示）");
                return false;
            }

            try
            {
                _table = TideJson.FromJson<MainDialogueTable>(raw);
            }
            catch (Exception e)
            {
                Debug.LogError($"[MainDialogue] 解析失败：{e.Message}");
                _table = null;
                return false;
            }

            if (_table?.lines == null || _table.lines.Length == 0)
            {
                Debug.LogWarning("[MainDialogue] 配置里没有 lines");
                _table = null;
                return false;
            }

            _lines.Clear();
            foreach (var l in _table.lines)
            {
                if (l == null || string.IsNullOrEmpty(l.id)) continue;
                _lines[l.id] = l;
            }
            return _lines.Count > 0;
        }
    }
}
