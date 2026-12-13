using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CardCore
{
    /// <summary>对局日志条目：保留事件对象引用（渲染延迟到导出/订阅时，避免每事件字符串化）。
    /// FrozenText：必须在事件时点定格的条目（开局块读实时牌库/手牌）——入缓冲时即渲染并冻结，
    /// 保证控制台即时行与终局导出战报完全一致。</summary>
    public class MatchLogEntry
    {
        public uint EventId;
        public int TurnNumber;
        public string EventType;
        public IGameEvent Event;
        public DateTime Time;
        public string FrozenText;
    }

    /// <summary>
    /// 对局日志服务（P2b 定案）：内存结构化缓冲 + 按需导出 markdown。
    ///
    /// - 挂载：订阅 EventManager.AnyPublished（唯一全局收口，可见 100% 事件各恰一次——
    ///   路由事件只经一次 PublishDynamic，直发事件经 Publish）；GameCore.Reset 清缓冲。
    /// - 回合旁注：发布时读 GameCore.TurnEngine.TurnNumber（无核心时 0）。
    /// - 渲染：MatchLogRenderer 按 CLR 类型分派"事件→人话"；条目存原始事件引用，
    ///   渲染行仅在导出或 Appended 订阅者（如 Editor 播报器）需要时产生。
    ///   例外=开局块（读实时牌库/手牌）：入缓冲时冻结（FrozenText），否则终局导出会把
    ///   「开局」读成终局状态，与即时控制台不一致。
    /// - 缓冲上限 5 万条，超限截头并置标志（防超长对局内存膨胀）。
    /// </summary>
    public static class MatchLogService
    {
        private const int MaxEntries = 50000;
        private const int TrimBatch = 4096; // 分批截头（2026-10-18 性能）：逐条 RemoveAt(0) 是 O(n)/事件，超限后改为一次裁一批均摊 O(1)

        private static readonly List<MatchLogEntry> _entries = new List<MatchLogEntry>();
        private static bool _started;
        private static EventManager _subscribedBus; // 订阅时所在的事件总线实例（EnsureStarted 据此判断总线是否被重建）
        private static bool _truncated;

        /// <summary>每条事件入缓冲时触发（Editor 播报器/UI 即时行输出用；无订阅者零成本）</summary>
        public static event Action<MatchLogEntry> Appended;

        /// <summary>开始记录（幂等；GameCore.Reset / 编辑器入口调用）。
        /// 总线换了实例就重订（2026-12-13）：关掉域重载后本类的静态标记跨 Play 存活，而 UIBootstrap 进 Play 时
        /// <c>EventManager.ResetInstance</c> 重建总线——旧订阅随旧实例消失，只看 <c>_started</c> 会让第二局起整局零战报。
        /// 开着域重载时每次进 Play 都是全新静态，走到的是原路径。</summary>
        public static void EnsureStarted()
        {
            var bus = EventManager.Instance;
            if (_started && ReferenceEquals(_subscribedBus, bus)) return;
            if (_started && _subscribedBus != null)
                _subscribedBus.AnyPublished -= OnAnyPublished; // 旧总线仍在被引用时解订，防双收
            _subscribedBus = bus;
            _started = true;
            bus.AnyPublished += OnAnyPublished;
        }

        /// <summary>清空缓冲（GameCore.Reset 调用；跨局不残留）</summary>
        public static void ClearAll()
        {
            _entries.Clear();
            _truncated = false;
        }

        public static IReadOnlyList<MatchLogEntry> Entries => _entries;

        public static bool WasTruncated => _truncated;

        private static void OnAnyPublished(IEventData eventData)
        {
            if (!(eventData is IGameEvent e)) return;

            // 死亡→离场序由引擎侧正本清源（2026-10-20 用户定案：TryKill/摧毁口先发死亡事件再移区）
            // ——日志层零干预，按事件序直录。
            AppendEntry(new MatchLogEntry
            {
                EventId = e.EventId,
                TurnNumber = GameCore.Instance?.TurnEngine?.TurnNumber ?? 0,
                EventType = e.GetType().Name,
                Event = e,
                Time = e.Timestamp
            });
        }

        /// <summary>入缓冲（截头 + 追加 + Appended 通知）。</summary>
        private static void AppendEntry(MatchLogEntry entry)
        {
            // 开局块的牌库/手牌是"事件时点"状态；导出发生在终局，延迟渲染会读成终局状态。
            // 这里在入缓冲当下冻结，控制台（Appended）与导出共用同一行，避免两套工具互相打脸。
            if (entry.Event is GameStartEvent)
                entry.FrozenText = MatchLogRenderer.Render(entry.Event);

            if (_entries.Count >= MaxEntries)
            {
                _entries.RemoveRange(0, TrimBatch); // 截头留序（有序 List 语义/导出遍历不变）；早丢 ≤一批，标志位同旧
                _truncated = true;
            }
            _entries.Add(entry);

            Appended?.Invoke(entry);
        }

        // ======================================== 导出 ========================================

        /// <summary>
        /// 导出 markdown 战报：头部（时间/双方/回合数）+ 按回合分节的人话行 + 事件类型统计附录。
        /// 返回写入路径（目录不存在则创建）；无条目返回 null。
        /// </summary>
        public static string ExportMarkdown(string path)
        {
            var text = ExportMarkdownText();
            if (text == null) return null;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
        }

        /// <summary>导出 markdown 战报为字符串（2026-11-09 协议 v11 对局记录：网络局战报由
        /// 房主侧引擎事件流渲染——客人端无本地引擎，终局摘要携带全文，双端对局记录同源）。
        /// 无条目返回 null。</summary>
        public static string ExportMarkdownText()
        {
            if (_entries.Count == 0) return null;

            var sb = new StringBuilder();
            var core = GameCore.Instance;

            sb.AppendLine("# 对局战报");
            sb.AppendLine();
            sb.AppendLine($"- 导出时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            if (core != null)
            {
                var p1 = core.Player1;
                var p2 = core.Player2;
                if (p1 != null && p2 != null)
                    sb.AppendLine($"- 对局双方：{MatchLogRenderer.Name(p1)} vs {MatchLogRenderer.Name(p2)}");
                sb.AppendLine($"- 总回合数：{core.TurnEngine?.TurnNumber ?? 0}");
            }
            sb.AppendLine($"- 事件条数：{_entries.Count}{(_truncated ? "（已达缓冲上限，早期记录被截断）" : "")}");
            sb.AppendLine();

            int? currentTurn = null;
            var fold = new MatchLogDetailFold(null); // 明细折叠（2026-11-17）：导出=中立实名口径（isSelf=null）
            var foldEmits = new List<MatchLogLine>(4);
            foreach (var entry in _entries)
            {
                if (entry.TurnNumber != currentTurn)
                {
                    currentTurn = entry.TurnNumber;
                    sb.AppendLine($"## ════ 回合 {entry.TurnNumber} ════");
                }

                var line = entry.FrozenText ?? MatchLogRenderer.Render(entry.Event);
                // 同一效果内重复影响行聚合（规则定义见 MatchLogDetailFold 类注释）：
                // 可折叠行被吸收不出，收口边界先冲聚合行再出边界行；单例逐字不变。
                bool absorbed = fold.Feed(entry.Event, new MatchLogRenderer.Line(line, null), entry.EventId, foldEmits);
                for (int i = 0; i < foldEmits.Count; i++) sb.AppendLine(foldEmits[i].Text);
                foldEmits.Clear();
                if (absorbed || string.IsNullOrEmpty(line))
                    continue;
                sb.AppendLine(line);
            }
            fold.Flush(foldEmits); // 终局兜底冲账（无 GameOver 事件的异常终局防丢行）
            for (int i = 0; i < foldEmits.Count; i++) sb.AppendLine(foldEmits[i].Text);

            // 附录：事件类型统计（含无人话行的事件，保完整可观察性）
            sb.AppendLine();
            sb.AppendLine("## 附录：事件类型统计");
            foreach (var g in _entries.GroupBy(e => e.EventType).OrderByDescending(g => g.Count()))
                sb.AppendLine($"- {g.Key} × {g.Count()}");

            return sb.ToString();
        }
    }
}
