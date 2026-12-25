using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CardCore;
using CardCore.AI;
using CardCore.AI.NeuralEnv;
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
    public enum AiBrain { Script, Neural }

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
            => RunFullGame(deck1, deck2, maxTurns, AiBrain.Script, AiBrain.Script, null);

        /// <summary>
        /// 双卡组 + 双大脑 + 双策略对战：brain 为 Neural 的座位整回合由 ONNX 策略驱动（NeuralAI，
        /// 时序镜像训练 driver，非 SimpleAI 时序）；Script 座位由注入的 AiStrategy 分化决策偏好
        /// （null=通用 GeneralAiStrategy，行为与策略化之前一致）。policy 由调用方提供并管理生命周期；
        /// 双 Neural 共用同一 policy —— 单 rstate 链贯穿全局，与训练自对弈同口径。
        /// 指定了 Neural 但 policy 为 null 时该座位回落 SimpleAI 并记错误。
        /// 技能/衍生物（2026-11-04 补齐）：skillCardId1/2 = 双方英雄技能标记（真实入口
        /// BattleController.StartNewGame 口径——木桩/联机按卡组 DeckData.skillCardId 传入，
        /// null=无技能；此前工具恒不传，双方无技能卡，红快攻 40:0 横扫蓝控制，与木桩
        /// 结果完全相反）；tokenBindings1/2 = 卡组期衍生物槽绑定（P9b——不传则带槽卡
        /// 效果只能回落原子 str 固定绑定）。补齐后与木桩的残余差异只剩开场演出/掷币/
        /// 节奏（本工具 P1 恒先手、P2 恒后手临时护甲——2026-12-03 改版口径）。
        /// </summary>
        public BattleRunResult RunFullGame(List<CardData> deck1, List<CardData> deck2, int maxTurns,
            AiBrain brain1, AiBrain brain2, CardCore.AI.NeuralEnv.IBattlePolicy policy,
            AiStrategy strategy1 = null, AiStrategy strategy2 = null,
            string skillCardId1 = null, string skillCardId2 = null,
            List<DeckTokenBinding> tokenBindings1 = null, List<DeckTokenBinding> tokenBindings2 = null,
            int? seed = null, bool detail = false)
        {
            // 2026-11-04 单局/批量一致性：双方都是脚本时，单局与批量统一走共享 AiDuelRunner
            //（与无头 TideSim 同一份执行器）——技能/衍生物/策略/seed/补泵/收尾全同口径。
            if (brain1 == AiBrain.Script && brain2 == AiBrain.Script && policy == null)
                return RunScriptedGame(deck1, deck2, maxTurns, strategy1, strategy2,
                    skillCardId1, skillCardId2, tokenBindings1, tokenBindings2, seed, detail);

            var result = new BattleRunResult();
            var announcer = new ConsoleAnnouncer();
            var gameOver = false;
            GameBoard.BoardState board = null;

            void OnGameOver(GameOverEvent e)
            {
                gameOver = true;
                result.Completed = true;
                result.Winner = e.Winner;
                result.Reason = e.Reason.ToString();
                result.TotalTurns = e.TotalTurns;
            }

            EventManager.Instance.Subscribe<GameOverEvent>(OnGameOver);
            announcer.Attach();
            // 隐蔽信息可见（2026-11-04 用户定案）：AI 对战的开局块允许展示双方牌库与起手全量
            //（真实对战默认关——日志/导出不得含隐蔽区信息）；finally 恢复原值防串局。
            bool prevHidden = MatchLogRenderer.AllowHiddenInfo;
            MatchLogRenderer.AllowHiddenInfo = true;
            try
            {
                if (deck1 == null || deck1.Count == 0 || deck2 == null || deck2.Count == 0)
                {
                    result.Errors.Add("卡组为空（玩家 1 或玩家 2 的卡组无卡，检查 JSON）");
                    return result;
                }

                var core = GameCore.Instance;
                var ctrl = new BattleController();
                var ai1 = new SimpleAI(strategy1); // 策略注入（null=通用）；Neural 座位忽略 Script 大脑
                var ai2 = new SimpleAI(strategy2);
                // Neural 座位共用一个 NeuralAI 实例（TakeTurn 无跨回合状态；rstate 在 policy
                // 内单链贯穿双方决策点，镜像训练自对弈口径）。policy 缺失回落 SimpleAI。
                bool wantNeural = brain1 == AiBrain.Neural || brain2 == AiBrain.Neural;
                var neural = wantNeural && policy != null ? new NeuralAI(policy) : null;
                if (wantNeural && neural == null)
                    result.Errors.Add("指定了 Neural 大脑但未提供 ONNX 策略，该座位回落 SimpleAI");
                // 召唤衍生物模板解析器（2026-09-21 修复：此前只验证器自注入，对战路径 SummonToken
                // 静默空转——"打召唤法术只付费无衍生物"）：接 CardCatalog
                //（2026-10-13 临摹退役：原变形解析器 MorphSystem.ResolveMorphTarget 已并入本口）
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;
                core.InitGame(deck1, deck2, 1,
                    rngSeed: seed,
                    skillCardId1: skillCardId1, skillCardId2: skillCardId2,
                    tokenBindings1: tokenBindings1, tokenBindings2: tokenBindings2,
                    ai1: true, ai2: true);
                // 后手护甲（2026-11-01 补齐：工具此前直接 InitGame，绕过了 BattleController/NetRoom 的
                // 后手补偿注入——战报里 P2 无护甲、被直接扣血；2026-12-23 D2 回迁：+5 永久护甲，
                // 2026-12-03~12-22 的「10 临时护甲」改版退役）。P1 恒先手，P2 后手。
                if (GameCore.SecondPlayerArmorBonus > 0)
                    core.Player2.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter,
                        GameCore.SecondPlayerArmorBonus, core.Player2);
                core.Player1.IsAI = true; // 选择全自动
                core.Player2.IsAI = true;

                // AI 响应策略装配（2026-11-02 响应窗任务A）：双座策略按玩家登记 + AiResponder 查表
                //（Neural 座位走 ONNX 大脑整回合驱动，不登记脚本策略防串线）；finally 整局解绑
                if (neural == null || brain1 != AiBrain.Neural)
                    AiStrategyRegistry.Bind(core.Player1, ai1.Strategy);
                if (neural == null || brain2 != AiBrain.Neural)
                    AiStrategyRegistry.Bind(core.Player2, ai2.Strategy);
                ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;

                // 棋盘占用层（派生，单向读核心）：为碾压关键词注入邻接解析（核心不绑棋盘，宿主接线）
                board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                    GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
                board.EnableAutoResync();
                CombatSystem.AdjacentResolver = board.FlankNeighbors; // 碾压=左右同排生物（2026-10-04 语义修订）
                GameBoard.LinkAuraSystem.Attach(board); // 连接光环（三轨制）——与碾压邻接同惯例接线

                neural?.ResetEpisode(); // 新对局 GRU rstate 归零（镜像训练 env 复位口径）

                for (int turn = 0; turn < maxTurns && !gameOver; turn++)
                {
                    try
                    {
                        // 座位大脑分派：Neural 座位策略整回合，其余按座位取各自的 SimpleAI（策略已注入）
                        var isP1Turn = ReferenceEquals(core.TurnEngine.TurnPlayer, core.Player1);
                        if (neural != null && (isP1Turn ? brain1 : brain2) == AiBrain.Neural)
                            neural.TakeTurn(ctrl);
                        else
                            (isP1Turn ? ai1 : ai2).TakeTurn(ctrl);
                        if (!gameOver)
                            core.TurnEngine.CheckPhaseTransition(); // 补 End→Standby 折返；游戏已结束则不开新回合
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"回合 {core.TurnEngine.TurnNumber}（{AiBattleE2E.Name(core.TurnEngine.TurnPlayer)}）：{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                        break;
                    }
                }

                if (!gameOver && result.Errors.Count == 0)
                {
                    result.TurnLimitReached = true;
                    result.TotalTurns = core.TurnEngine.TurnNumber;
                }

                return result;
            }
            finally
            {
                MatchLogRenderer.AllowHiddenInfo = prevHidden;
                announcer.Detach();
                EventManager.Instance.Unsubscribe<GameOverEvent>(OnGameOver);
                AiStrategyRegistry.Clear(); // 响应策略整局解绑（2026-11-02 响应窗任务A）——恢复内置守卫启发
                ResponseWindowService.AiResponder = null;
                ResponseWindowService.AiAsyncResponder = null; // S2（2026-11-27）：NeuralAI 的神经座内联响应接线随局清零（防串入后续局）
                CombatSystem.AdjacentResolver = null; // 撤销本局的棋盘接线（静态扩展点归零）
                GameBoard.LinkAuraSystem.Detach();    // 连接光环接线同步归零
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = null; // 召唤模板接线同步归零
                board?.Dispose();
                result.AnnouncedLines = announcer.LineCount;
                // P2b：对局日志按需导出（内存缓冲 → markdown 战报落盘）
                result.LogPath = MatchLogService.ExportMarkdown(
                    $"Logs/MatchLog_{DateTime.Now:yyyyMMdd_HHmmss}.md");
                Debug.Log($"[对局] 战报：{(result.Completed ? $"游戏结束（胜者 {AiBattleE2E.Name(result.Winner)}，{result.Reason}，{result.TotalTurns} 回合）" : result.TurnLimitReached ? $"到达回合上限 {maxTurns}" : "异常中止")}；播报 {result.AnnouncedLines} 行；错误 {result.Errors.Count} 条；日志 {(result.LogPath != null ? result.LogPath : "无条目未导出")}");
            }
        }
        /// <summary>脚本座位的单局：统一转交共享 AiDuelRunner（与无头 TideSim 同一执行器）。
        /// 单局与批量只差调用次数；同一 seed 必须得到同一局。</summary>
        private BattleRunResult RunScriptedGame(List<CardData> deck1, List<CardData> deck2, int maxTurns,
            AiStrategy strategy1, AiStrategy strategy2,
            string skillCardId1, string skillCardId2,
            List<DeckTokenBinding> tokenBindings1, List<DeckTokenBinding> tokenBindings2, int? seed, bool detail)
        {
            var result = new BattleRunResult();
            var announcer = new ConsoleAnnouncer();
            announcer.Attach();
            var cfg = new DuelConfig
            {
                Deck1 = deck1,
                Deck2 = deck2,
                SkillCardId1 = skillCardId1,
                SkillCardId2 = skillCardId2,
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
                          $"技能 {skillCardId1 ?? "无"}/{skillCardId2 ?? "无"}；" +
                          $"结果={(result.Completed ? $"胜者 {AiBattleE2E.Name(result.Winner)}（{result.Reason}，{result.TotalTurns} 回合）" : result.TurnLimitReached ? $"回合上限 {maxTurns}" : "异常中止")}；" +
                          $"播报 {result.AnnouncedLines} 行；错误 {result.Errors.Count} 条；" +
                          $"日志 {(result.LogPath != null ? result.LogPath : "无条目未导出")}");
            }
            return result;
        }
    }
}
