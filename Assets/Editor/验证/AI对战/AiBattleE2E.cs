using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CardCore;
using CardCore.AI;
using SynergyUI;
using UnityEngine;

namespace CardCore.Editor.Tests
{
    /// <summary>
    /// AI 自动对战端到端验证（Unity 测试框架入口，编辑器对战驱动与卡池加载共用设施）：
    /// 双 SimpleAI 打完整局，控制台播报全程，跑到出错或游戏结束。
    /// 同时验证表现层契约——播报器订阅与 BattleScreen（真实表现层）完全相同的事件集合，
    /// 若事件面不足以还原一局对局，这里就会暴露缺口。
    /// </summary>
    public static class AiBattleE2E
    {

        /// <summary>标准卡池（2026-09-21 数据层迁移）：Cards.json 全池。</summary>
        public static List<CardData> LoadStandardDeck()
            => CardCatalog.LoadAll().ToList();

        internal static string Name(Entity e) => MatchLogRenderer.Name(e);
    }

    /// <summary>一局自动对战的结果。</summary>
    public class BattleRunResult
    {
        public bool Completed;
        public bool TurnLimitReached;
        public Player Winner;
        public string Reason;
        public int TotalTurns;
        public readonly List<string> Errors = new List<string>();
        public int AnnouncedLines;
        /// <summary>对局日志导出路径（P2b：RunFullGame finally 落盘；null=无条目未导出）</summary>
        public string LogPath;
    }

    /// <summary>
    /// 控制台播报器（P2b 薄壳化）：不再逐事件订阅——订阅 MatchLogService.Appended，
    /// 每条事件经 MatchLogRenderer 渲染成行后 Debug.Log（原 20 个回调已迁入运行时渲染器，
    /// 表现层契约说明随迁至 MatchLogRenderer 类注释；LineCount 语义不变，多行块按 \n 计数）。
    /// 明细折叠（2026-11-17）：同一效果内重复影响行经 MatchLogDetailFold 聚合（与行流/导出同源），
    /// 被吸收行不播报，收口时聚合行一次性播出——控制台与导出战报口径一致。
    /// </summary>
    public sealed class ConsoleAnnouncer
    {
        private int _lines;
        private readonly MatchLogDetailFold _fold = new MatchLogDetailFold(null); // 控制台=中立实名口径
        private readonly List<MatchLogLine> _foldEmits = new List<MatchLogLine>(4);

        public int LineCount => _lines;

        public void Attach()
        {
            MatchLogService.EnsureStarted();
            MatchLogService.Appended += OnAppended;
        }

        public void Detach()
        {
            MatchLogService.Appended -= OnAppended;
            _fold.Reset();
        }

        private void OnAppended(MatchLogEntry entry)
        {
            var line = entry.FrozenText ?? MatchLogRenderer.Render(entry.Event);
            bool absorbed = _fold.Feed(entry.Event, new MatchLogRenderer.Line(line, null), entry.EventId, _foldEmits);
            for (int i = 0; i < _foldEmits.Count; i++)
            {
                _lines += _foldEmits[i].Text.Split('\n').Length;
                Debug.Log(_foldEmits[i].Text);
            }
            _foldEmits.Clear();
            if (absorbed || string.IsNullOrEmpty(line)) return;
            _lines += line.Split('\n').Length;
            Debug.Log(line);
        }
    }

    /// <summary>回合大脑选择：脚本启发式 SimpleAI / ONNX 神经网络策略（编辑器对战工具口径）。</summary>
    public enum AiBrain { Script /* 2026-12-26：Neural（模型大脑）已删，仅留脚本座 */ }

    /// <summary>
    /// 双 AI 自动对战驱动器：双方轮流打完整局，跑到出错或游戏结束（默认双 SimpleAI，
    /// 可按座位换 ONNX 神经网络大脑——见 RunFullGame 双大脑重载）。
    /// 所有范围/目标选择自动应答（双方 IsAI=true 走 TargetSelectionService 的自动路径）。
    /// 编辑器上下文无帧泵：SimpleAI 末尾的 EndTurn 只推进到结束阶段，此处补一次
    /// CheckPhaseTransition 完成 End→Standby 折返（同 CardPipelineVerifier.EndTurnPumped 惯例）。
    /// </summary>
    public sealed class AiBattleDriver
    {
        public BattleRunResult RunFullGame(List<CardData> deckSpec, int maxTurns = 100)
            => RunFullGame(deckSpec, deckSpec, maxTurns);

        /// <summary>双卡组对战（双 SimpleAI）：玩家 1 用 deck1、玩家 2 用 deck2（各 BuildDeck copiesPerCard=1）。</summary>
        public BattleRunResult RunFullGame(List<CardData> deck1, List<CardData> deck2, int maxTurns = 100)
            => RunFullGame(deck1, deck2, maxTurns, null, null);

        /// <summary>
        /// <summary>
        /// 双卡组 + 双策略对战（脚本座 SimpleAI）：注入 AiStrategy 分化决策偏好（null=通用 GeneralAiStrategy）。
        /// tokenBindings1/2 = 卡组期衍生物槽绑定（P9b）。2026-12-26：ONNX 模型大脑（NeuralAI/AiBrain.Neural/IBattlePolicy/
        /// skillCardId 技能标记——技能系统已删）全部移除，双座位一律脚本。
        /// </summary>
        public BattleRunResult RunFullGame(List<CardData> deck1, List<CardData> deck2, int maxTurns,
            AiStrategy strategy1 = null, AiStrategy strategy2 = null,

            List<DeckTokenBinding> tokenBindings1 = null, List<DeckTokenBinding> tokenBindings2 = null,
            int? seed = null, bool detail = false)
        {
            // 2026-12-26：ONNX 模型大脑（NeuralAI / AiBrain.Neural / IBattlePolicy 座）已删除——
            // 双座位一律走脚本对局执行器（AiDuelRunner 同源；原单局/批量一致性口径保留）。
            return RunScriptedGame(deck1, deck2, maxTurns, strategy1, strategy2,
                tokenBindings1, tokenBindings2, seed, detail);
        }
        private BattleRunResult RunScriptedGame(List<CardData> deck1, List<CardData> deck2, int maxTurns,
            AiStrategy strategy1, AiStrategy strategy2,

            List<DeckTokenBinding> tokenBindings1, List<DeckTokenBinding> tokenBindings2, int? seed, bool detail)
        {
            var result = new BattleRunResult();
            var announcer = new ConsoleAnnouncer();
            announcer.Attach();
            var cfg = new DuelConfig
            {
                Deck1 = deck1,
                Deck2 = deck2,


                TokenBindings1 = tokenBindings1,
                TokenBindings2 = tokenBindings2,
                Strategy1 = strategy1 ?? AiStrategy.General,
                Strategy2 = strategy2 ?? AiStrategy.General,
                Seed = seed ?? Environment.TickCount,
                MaxTurns = maxTurns,
                Detail = detail,
                Label1 = "P1",
                Label2 = "P2",
            };
            try
            {
                var d = AiDuelRunner.Run(cfg);
                result.Completed = d.Completed;
                result.TurnLimitReached = d.TurnLimitReached;
                result.Winner = d.Winner;
                result.Reason = d.Reason;
                result.TotalTurns = d.TotalTurns;
                result.Errors.AddRange(d.Errors);
            }
            finally
            {
                announcer.Detach();
                result.AnnouncedLines = announcer.LineCount;
                result.LogPath = MatchLogService.ExportMarkdown(
                    $"Logs/MatchLog_{DateTime.Now:yyyyMMdd_HHmmss}.md");
                Debug.Log($"[对局] seed={cfg.Seed} 策略 P1={cfg.Strategy1.Key} P2={cfg.Strategy2.Key}；" +
                          $"结果={(result.Completed ? $"胜者 {AiBattleE2E.Name(result.Winner)}（{result.Reason}，{result.TotalTurns} 回合）" : result.TurnLimitReached ? $"回合上限 {maxTurns}" : "异常中止")}；" +
                          $"播报 {result.AnnouncedLines} 行；错误 {result.Errors.Count} 条；" +
                          $"日志 {(result.LogPath != null ? result.LogPath : "无条目未导出")}");
            }
            return result;
        }
    }
}
