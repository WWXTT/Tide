using System;
using System.Collections.Generic;
using CardCore;
using Tide.HotUpdate;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// 主界面 Amy 对话控制器（2026-12-07 起；2026-12-08 文字显示改版）：把 Assets/Configs/MainDialogue.json
    /// 的对话树驱动到 panel-dialogue 预制体（Assets/Art/Prefab/panel-dialogue.prefab——点击立绘后由
    /// MainMenuScreen 实例化、关闭即销毁）烘焙的节点上——文字整段一次性显示（2026-12-08 用户定案：不做
    /// 逐字打字机，也不需要跳过按钮），选项随行立即弹出；台词/选项触发 Live2D 动作与口型。
    /// **文本一句都不写在这里**，改台词只改配置。
    ///
    /// 配音（2026-12-08）：行上有 voice 时由 <see cref="AmyVoicePlayer"/> 播 Assets/Audio/Voice/Amy/<voice>.mp3，
    /// 口型由 CubismCharacterDriver 取音源 RMS 驱动；文字不再等配音，配音播完/关闭时归零口型。
    ///
    /// 进度分支（2026-12-08）：选项带 progress 时按玩家教学进度/木桩 AI 战绩选目标行
    /// （「我应该做什么」的 4 个变体），见 <see cref="MatchesProgressCondition"/>；
    /// 分支可写 nexts 数组轮转多条回复（「全部通过」两条轮流用），见 <see cref="ResolveNext"/>。
    ///
    /// 变身演出（2026-12-09「AI是什么？」）：选项 action=transform 时，立绘换成变身形态（奶蛙）并播
    /// actionValue 指定的配音，形态按笑声节奏晃动；配音由立绘自己播，所以对话可以先关（next 留空 =
    /// 点完即自动结束对话），笑完由 AOT 侧自动换回本体，见 <see cref="Live2DTalkBridge.TransformForm"/>。
    ///
    /// 分支回退（2026-12-14 用户定案，对应 docs/Amy台词.md）：选项带 once 的问过一次就从列表消失，
    /// 答案行继续弹同一列表里剩下的选项；这一层除「结束」类选项（next 为空，如「没事了」「叽里咕噜的
    /// 说啥呢」）外都问完时，自动回到**父级提问分支**的剩余选项；树顶也问完才补「（结束）」。
    /// 回退靠 <see cref="_frames"/> 栈（见 <see cref="RefreshChoices"/>），选项里的 choicesFrom 仍可显式
    /// 指定沿用哪一行，省略时由栈自动回退。
    ///
    /// 选项上限 = 面板烘焙的按钮槽位数 <see cref="MaxChoices"/>（当前 4）；配置超出会截断并报错，
    /// 想加槽位就改 panel-dialogue.prefab（加 btn-choice-N / lbl-choice-N）再把 MaxChoices 调大。
    /// </summary>
    public sealed class MainDialogueController
    {
        /// <summary>面板烘焙的选项按钮槽位数（btn-choice-0..3）。</summary>
        public const int MaxChoices = 4;

        /// <summary>配置缓存（静态：主菜单反复进出不重复读盘；ReloadConfig 可强制重读）。</summary>
        private static MainDialogueTable _table;

        private readonly RectTransform _panel;
        private readonly TMP_Text _speaker;
        private readonly TMP_Text _body;
        private readonly Button[] _choiceButtons;
        private readonly TMP_Text[] _choiceLabels;

        /// <summary>当前这行实际显示的选项（≤MaxChoices；空行会自动补「（结束）」）。</summary>
        private readonly List<MainDialogueChoice> _visibleChoices = new List<MainDialogueChoice>(MaxChoices);

        /// <summary>本次对话框会话内已选过的 once 选项（key=来源行 id + 文案；Open 时清空）。</summary>
        private readonly HashSet<string> _usedChoices = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>打开中的提问层（根→当前的顺序，只收还有「非结束」分支没问的提问行 id）。
        /// 答案行按它逐级回退：本层问完就弹回上一层的剩余选项（2026-12-14 分支回退）。</summary>
        private readonly List<string> _frames = new List<string>(MaxChoices);

        /// <summary>当前显示的选项属于哪一行（choicesFrom 或父级回退时=被沿用的提问行 id，用于记 once 状态）。</summary>
        private string _choiceOwnerId = "";

        /// <summary>id → 行（每次读配置重建）。</summary>
        private readonly Dictionary<string, MainDialogueLine> _lines =
            new Dictionary<string, MainDialogueLine>(StringComparer.Ordinal);

        /// <summary>配音播放器（烘焙在 panel-dialogue 预制体上；null=纯文字）。</summary>
        private readonly AmyVoicePlayer _voice;

        private MainDialogueLine _current;

        public MainDialogueController(RectTransform panel, TMP_Text speaker, TMP_Text body,
            Button[] choiceButtons, TMP_Text[] choiceLabels, AmyVoicePlayer voice = null)
        {
            _panel = panel;
            _speaker = speaker;
            _body = body;
            _choiceButtons = choiceButtons ?? Array.Empty<Button>();
            _choiceLabels = choiceLabels ?? Array.Empty<TMP_Text>();
            _voice = voice;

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
            _frames.Clear();      // 回退栈同样从根重开
            _panel.gameObject.SetActive(true);
            _panel.SetAsLastSibling(); // 压在主菜单/全局设置层之上（对话面板是 UI 根下的晚期兄弟节点；开设置时会先关对话）
            OpenStateChanged?.Invoke(true);
            ShowLine(line);
        }

        /// <summary>关闭对话框（停配音、归零口型、清选项）。</summary>
        public void Close()
        {
            bool wasOpen = IsOpen;
            _current = null;
            _frames.Clear();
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

        /// <summary>配置热重载（编辑器/调试用；下次 Open 重新读盘）。</summary>
        public static void ReloadConfig()
        {
            _table = null;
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
            if (_speaker != null) _speaker.text = string.IsNullOrEmpty(line.speaker) ? "Amy" : line.speaker;

            // 台词级 Live2D 反应（无立绘场景全部 no-op）：先做动作/表情
            Live2DTalkBridge.PlayGesture(line.gesture);
            Live2DTalkBridge.SetExpression(line.expression);

            // 配音起播：文字不等配音（整段立即显示），口型交给 CubismCharacterDriver 取音源 RMS；
            // 无配音的行口型保持 0（打字机假口型已随逐字显示一起退役）。
            if (_voice != null)
            {
                _voice.Stop(); // 上一行可能还在播（正常路径 ShowLine 前已 Stop，这里兜底）
                if (string.IsNullOrEmpty(line.voice) || !_voice.Play(line.voice))
                    Live2DTalkBridge.SetMouth(0f);
            }
            else Live2DTalkBridge.SetMouth(0f);

            // 文字整段一次性显示（2026-12-08 用户定案），选项立即弹出
            if (_body != null) _body.text = line.text ?? "";
            RefreshChoices();
        }

        private void OnChoice(int index)
        {
            if (index < 0 || index >= _visibleChoices.Count) return;

            var choice = _visibleChoices[index];
            if (choice.once) _usedChoices.Add(ChoiceKey(_choiceOwnerId, choice.label)); // 先记账，再跳转

            // 选项确认反馈（等同对话层事件动作）。transform 选项成立时立绘已被变身形态接管
            // （本体停用、笑声在形态上播），不再对本体点头。
            if (!ExecuteAction(choice)) Live2DTalkBridge.Nod();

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

        /// <summary>
        /// 刷新选项（2026-12-14 分支回退）：
        /// ① 本行（或 choicesFrom 指向的提问行）还有可选项 → 显示；这一层还有「非结束」分支就压栈；
        /// ② 答案行（没有自己的选项）或本行选项已问完 → 从栈顶往下找第一个还有「非结束」分支的提问层，
        ///    把它的剩余选项弹出来（中间问完的层直接收掉）；
        /// ③ 树顶也没有分支 → 补一个「（结束）」。
        /// 「结束」类选项 = 没有 progress 分支且 next 为空（点击即关闭），不参与"还有分支"计数：
        /// 只剩它时算问完、回到父级；玩家自己点它才是结束整段对话。
        /// </summary>
        private void RefreshChoices()
        {
            if (_current == null)
            {
                HideChoices();
                return;
            }

            // ① 本行自己的选项（含 once/requires 过滤）。带 choicesFrom 的答案行只在来源提问行
            // 还有分支时借用它的选项；来源问完了就交给下面的逐级回退（否则会只剩结束按钮）。
            if (TryResolveChoices(_current, out string ownerId, out var src))
            {
                bool ownsChoices = _current.choices != null && _current.choices.Length > 0;
                var available = CollectAvailable(ownerId, src);
                if (available.Count > 0 && (ownsChoices || HasOpenBranches(ownerId, src)))
                {
                    if (HasOpenBranches(ownerId, src)) PushFrame(ownerId);
                    RenderChoices(ownerId, available);
                    return;
                }
            }

            // ② 答案行 / 本行已问完：逐级回退到父级提问分支
            while (_frames.Count > 0)
            {
                string topId = _frames[_frames.Count - 1];
                if (_lines.TryGetValue(topId, out var topLine)
                    && TryResolveChoices(topLine, out string topOwner, out var topSrc)
                    && HasOpenBranches(topOwner, topSrc))
                {
                    RenderChoices(topOwner, CollectAvailable(topOwner, topSrc));
                    return;
                }
                _frames.RemoveAt(_frames.Count - 1); // 这一层问完了，收掉
            }

            // ③ 树顶也没有剩下的分支
            RenderChoices("", new List<MainDialogueChoice>(1)
            {
                new MainDialogueChoice { label = "（结束）", next = "" }
            });
        }

        /// <summary>本行要显示的选项来源：本行有 choices 就用本行的（ownerId=本行 id）；否则 choicesFrom 非空
        /// 且指向有选项的行时沿用那一行（ownerId=被沿用的提问行 id）。返回 false = 本行没有选项（答案行）。</summary>
        private bool TryResolveChoices(MainDialogueLine line, out string ownerId, out MainDialogueChoice[] src)
        {
            ownerId = line != null ? line.id : "";
            src = line != null ? line.choices : null;
            if (src != null && src.Length > 0) return true;

            if (line != null && !string.IsNullOrEmpty(line.choicesFrom)
                && _lines.TryGetValue(line.choicesFrom, out var from) && from.choices != null && from.choices.Length > 0)
            {
                ownerId = from.id;
                src = from.choices;
            }
            return src != null && src.Length > 0;
        }

        /// <summary>按 once/requires 过滤出这一层的可选项（保持配置顺序；空文案跳过）。</summary>
        private List<MainDialogueChoice> CollectAvailable(string ownerId, MainDialogueChoice[] src)
        {
            var list = new List<MainDialogueChoice>(src != null ? src.Length : 0);
            if (src == null) return list;
            foreach (var c in src)
            {
                if (c == null || string.IsNullOrEmpty(c.label)) continue;
                if (!IsChoiceAvailable(ownerId, c)) continue;
                list.Add(c);
            }
            return list;
        }

        /// <summary>这一层还有没问过的「真分支」（非结束类）→ true；只剩 next 为空的结束项时算问完。</summary>
        private bool HasOpenBranches(string ownerId, MainDialogueChoice[] src)
        {
            if (src == null) return false;
            foreach (var c in src)
            {
                if (c == null || string.IsNullOrEmpty(c.label)) continue;
                if (IsEndingChoice(c)) continue;
                if (IsChoiceAvailable(ownerId, c)) return true;
            }
            return false;
        }

        /// <summary>结束类选项：没有 progress 分支且 next 为空 → 点击即关闭对话框
        /// （「没事了。」「叽里咕噜的说啥呢」「复制QQ群号」）。它不算"还有分支"，问完其它选项就回父级。</summary>
        private static bool IsEndingChoice(MainDialogueChoice c)
            => (c.progress == null || c.progress.Length == 0) && string.IsNullOrEmpty(c.next);

        /// <summary>把一提问层压进回退栈；同一行重复出现时把栈截到它，避免同一层叠多份。</summary>
        private void PushFrame(string ownerId)
        {
            if (string.IsNullOrEmpty(ownerId)) return;
            int at = _frames.IndexOf(ownerId);
            if (at >= 0)
            {
                if (at < _frames.Count - 1) _frames.RemoveRange(at + 1, _frames.Count - at - 1);
                return;
            }
            _frames.Add(ownerId);
        }

        /// <summary>把选项写进面板槽位（超出 MaxChoices 截断并报错）。</summary>
        private void RenderChoices(string ownerId, List<MainDialogueChoice> available)
        {
            _choiceOwnerId = ownerId;
            _visibleChoices.Clear();
            _visibleChoices.AddRange(available);

            if (_visibleChoices.Count > MaxChoices)
            {
                Debug.LogError($"[MainDialogue] 选项 {_visibleChoices.Count} 个，超过面板槽位 {MaxChoices}，"
                    + "已截断——加槽位请改 panel-dialogue.prefab 的 btn-choice-N 并调大 MaxChoices");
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

        /// <summary>进度分支轮转计数（key=nexts 数组拼接串）：静态跨面板实例累计——面板关闭即销毁，
        /// 实例字段每次重开清零会让轮转永远停在第一条，所以挂静态；重启游戏自然清零。</summary>
        private static readonly Dictionary<string, int> _rotateCounters =
            new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>选项跳转目标：progress 非空时按顺序取第一个满足条件的分支，都不满足回落 next；
        /// 分支写 nexts 数组时轮转取用（第 n 次命中取 [n % 长度]，跨对话开关累计）。</summary>
        private static string ResolveNext(MainDialogueChoice choice)
        {
            if (choice.progress != null)
            {
                foreach (var c in choice.progress)
                {
                    if (c == null) continue;
                    if (c.nexts != null && c.nexts.Length > 0)
                    {
                        if (!MatchesProgressCondition(c.when)) continue;
                        return NextRotating(c.nexts);
                    }
                    if (string.IsNullOrEmpty(c.next)) continue;
                    if (MatchesProgressCondition(c.when)) return c.next;
                }
            }
            return choice.next;
        }

        /// <summary>从轮转数组取第 count 个 id（count 按数组内容为键自增，用完回卷）。</summary>
        private static string NextRotating(string[] nexts)
        {
            string key = string.Join("|", nexts);
            _rotateCounters.TryGetValue(key, out int n);
            _rotateCounters[key] = n + 1;
            return nexts[n % nexts.Length];
        }

        /// <summary>进度条件（2026-12-08「我应该做什么」；2026-12-15 新五课制后口径不变——教学四自研卡组归 tutorialEarly）：
        /// tutorialEarly=未完成教学且未到毕业连战；tutorialGraduation=当前该打毕业连战（教学五）；
        /// tutorialDone=课程全部完成；neuralBeaten=课程全完成且木桩 AI 档（DummyDifficulty=2）赢过。</summary>
        private static bool MatchesProgressCondition(string when)
        {
            switch ((when ?? "").Trim().ToLowerInvariant())
            {
                case "tutorialearly":
                    return !TutorialProgressManager.Instance.IsTutorialDone
                        && TutorialProgressManager.Instance.NextTutorialId != TutorialProgressManager.GraduationId;
                case "tutorialgraduation":
                    return TutorialProgressManager.Instance.NextTutorialId == TutorialProgressManager.GraduationId;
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

        /// <summary>
        /// 选项附带动作。返回 true = 该动作接管了立绘（transform 成立：本体已换成变身形态），
        /// 调用方不再对本体做点头反馈。动作名大小写不敏感：
        /// copy = 把 actionValue 写入系统剪贴板；transform = 换到变身形态（奶蛙）并播 actionValue 指定的配音，
        /// 播完自动换回本体（2026-12-09「AI是什么？」）。配音/形态缺失时 transform 返回 false，对话照常走 next。
        /// </summary>
        private static bool ExecuteAction(MainDialogueChoice choice)
        {
            if (string.IsNullOrEmpty(choice.action)) return false;
            switch (choice.action.Trim().ToLowerInvariant())
            {
                case "copy":
                    if (!string.IsNullOrEmpty(choice.actionValue))
                    {
                        GUIUtility.systemCopyBuffer = choice.actionValue;
                        Debug.Log($"[MainDialogue] 已复制到剪贴板：{choice.actionValue}");
                    }
                    break;
                case "transform":
                    return Live2DTalkBridge.TransformForm(choice.actionValue);
            }
            return false;
        }

        private bool EnsureTable()
        {
            // _table 是静态缓存（跨面板实例存活：主菜单反复进出不重复读盘），但 _lines 是实例字段——
            // panel-dialogue 关闭即销毁、每次重开都是新 controller，所以静态表命中时仍要给本实例重建索引，
            // 否则第二次 Open 查不到任何行（2026-12-08 修：起始行不存在：root）。
            if (_table != null && _lines.Count > 0) return true;

            string raw = null;
            if (_table == null)
            {
                raw = TidePaths.ReadConfigText(MainDialogueTable.ConfigRelativePath);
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
