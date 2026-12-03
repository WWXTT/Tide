using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CardCore;
using CardCore.AI.NeuralEnv;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// S3-2 脚本 BC 录制器（二期 §5，2026-11-26）：把脚本臂（SimpleAI）的每次**已成功应用**的
    /// 引擎动作，对齐成 (obs, chosen_row) 对落盘——BC 的标签源（计划定案标签源 (a)：「给脚本做
    /// 按 LAE 行选动作的 actor」。绿 NN 教师不存在（§3.7 三次绿专精门 0 过），脚本 actor 是唯一
    /// 可行标签源；用户 2026-11-26「s3全面执行」指令下按 (a) 定案）。
    ///
    /// 架构（**拦截匹配**，不改脚本行为）：SimpleAI 的引擎调用点（PlayLands/PlayBestAffordableCard/
    /// UseHeroSkill/ActivateEffect/DoCombat/DrainVoluntary/EndTurn）在**调用前**调 BeginAction——
    /// 此刻枚举 LAE + 建 TideObservation（决策点前置状态，与驱动器 Main 停靠同式）；调用返回后
    /// CommitXxx(success)——成功才按 (Type, Card, ModeIndex, Targets/Effect/Pending) 匹配动作行，
    /// 写出 (obs, 全行特征, chosen)。引擎拒绝的尝试不落标签（只计 attempts），SimpleAI 行为零变化。
    ///
    /// 与 S3-0a 探针（ScriptActionProbe）分工：那边=事件层、全动作轻量 jsonl（S3-0 三数 +
    /// T4 + S3-0c 对账基准）；这边=调用点拦截、带 obs 的二进制流（BC shard 原料）。
    ///
    /// 输出（每局一段）：`bc_<gameId>.bin`（记录流）+ `bc_<gameId>.meta.json`（局元数据）。
    /// 记录（小端）：int32 chosen(-1=未匹配) / int32 nActions / int32 turn / int32 ot / int32 seat /
    /// int32 type / int32 mode / 16B cardId(ASCII 补零) / float32 cards(193×160〔v25〕) /
    /// float32 globals(100) / float32 行特征(nActions×26)。维度由 Python 侧
    /// tide_features 常量对账（MAX_CARDS=193/N_CARD_FEATURES=160/N_GLOBAL=110/N_ACTION=26，v25）。
    /// 覆盖说明（v1 限制）：只录 Main 相 SimpleAI 调用点；响应窗动作走 AiResponder/
    /// TryApplyAiResponse（D2c 链）不在拦截面——meta.responseSkipped 不计、绿套无响应卡，
    /// 记录于此供后续扩展判读。
    ///
    /// 启用口（缺省关=零开销）：环境变量 TIDE_PROBE_BC_DIR 或编辑器内静态赋值 OutputDir。
    /// </summary>
    public static class ScriptBcRecorder
    {
        /// <summary>BC 流输出目录。null/空=关闭（缺省，零开销）。环境变量 TIDE_PROBE_BC_DIR 优先。</summary>
        public static string OutputDir { get; set; }
            = Environment.GetEnvironmentVariable("TIDE_PROBE_BC_DIR");

        /// <summary>一次拦截的上下文（Begin→Commit 生命周期；SimpleAI 调用点持有透传）。</summary>
        public sealed class Pending
        {
            internal float[] ObsCards;      // 决策点前置观测 cards_（193×160 展开，v25）
            internal float[] ObsGlobals;    // 决策点前置观测 global_
            internal float[] RowFeatures;   // LAE 全表特征（512×26 展开——写出按合法前缀截）
            internal List<TideAction> Rows; // 动作行引用（匹配用）
            internal int ValidRows;         // 合法前缀长度（[0]valid 位的权威读法）
            internal Player Me;             // 决策座位
            internal int Turn;
        }

        private static int _gameId;
        private static BinaryWriter _bin;         // 本局记录流（BeginGame 开 / EndGame 收）
        private static bool _greenCycleTested;    // 2026-11-29：执行器验证每局只演一次
        private static int _forcedRow = -1;       // 2026-11-29 教师标定：本步强制落的行下标（复合行）
        private static int _suppressGenelTurn = -1; // 2026-11-29 教师标定：该回合的归根步不落标（复合行已含）
        private static int _steps, _unmatched, _attemptsFailed;
        private static int _p1Genel, _p2Genel;    // 双方卡组归根张数（绿侧判据，与探针同式）
        private static int? _seed;
        // G1（2026-12-02 §5A.2）：闸位标签——绿座位每个 T1/T3/T5 回合只落一次 option 行标签
        private static readonly int[] _gateTurn = { -1, -1 };

        /// <summary>驱动接线：一局开始（scriptVsScript 分支；OutputDir 未设=零操作）。</summary>
        public static void BeginGame(GameCore core, GameBoard.BoardState board, int? seed,
            List<CardData> deck1, List<CardData> deck2)
        {
            if (string.IsNullOrEmpty(OutputDir)) return;
            try
            {
                Directory.CreateDirectory(OutputDir);
                _gameId++;
                _seed = seed;
                _steps = _unmatched = _attemptsFailed = 0;
                _greenCycleTested = false;   // 2026-11-29：执行器验证「每局最多一次」，须按局复位
                _forcedRow = -1; _suppressGenelTurn = -1;
                _gateTurn[0] = _gateTurn[1] = -1;
                _p1Genel = deck1?.Count(cd => cd != null && cd.CardName == "归根") ?? 0;
                _p2Genel = deck2?.Count(cd => cd != null && cd.CardName == "归根") ?? 0;
                _bin = new BinaryWriter(new FileStream(Path.Combine(OutputDir, $"bc_{_gameId}.bin"),
                    FileMode.Create, FileAccess.Write, FileShare.Read));
            }
            catch (Exception ex)
            {
                TideLog.Error($"[ScriptBcRecorder] BeginGame 失败（录制停用）: {ex.Message}");
                try { _bin?.Dispose(); } catch { /* 录制收尾不抛 */ }
                _bin = null;
            }
        }

        /// <summary>驱动接线：一局结束（scriptVsScript finally；写局元数据并收流）。</summary>
        public static void EndGame(Player winner, string reason, int turns)
        {
            if (_bin == null) return;
            try
            {
                var meta = new StringBuilder(256);
                meta.Append("{\"game\":").Append(_gameId)
                    .Append(",\"seed\":").Append(_seed ?? 0)
                    .Append(",\"p1Genel\":").Append(_p1Genel)
                    .Append(",\"p2Genel\":").Append(_p2Genel)
                    .Append(",\"winner\":\"").Append(winner == null ? "" : (ReferenceEquals(winner, GameCore.Instance.Player1) ? "0" : "1"))
                    .Append("\",\"reason\":\"").Append(reason ?? "").Append('"')
                    .Append(",\"turns\":").Append(turns)
                    .Append(",\"steps\":").Append(_steps)
                    .Append(",\"unmatched\":").Append(_unmatched)
                    .Append(",\"attemptsFailed\":").Append(_attemptsFailed)
                    .Append(",\"responseWindowCovered\":false}"); // v1 限制：响应窗动作不在拦截面
                File.WriteAllText(Path.Combine(OutputDir, $"bc_{_gameId}.meta.json"), meta.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                TideLog.Error($"[ScriptBcRecorder] EndGame 元数据失败: {ex.Message}");
            }
            finally
            {
                try { _bin.Dispose(); } catch { /* 录制收尾不抛 */ }
                _bin = null;
            }
        }

        // ===================================================== 拦截口（SimpleAI 调用点） =====================================================

        /// <summary>动作前拦截：枚举 LAE + 构建决策点前置观测。未启用/无合法行 → null（调用点透传）。</summary>
        public static Pending BeginAction(GameCore core, Player me, GameBoard.BoardState board)
        {
            if (_bin == null || core == null || me == null) return null;
            try
            {
                var legal = new LegalActionEnumerator();
                legal.Enumerate(core, me);
                int valid = 0;
                var feats = legal.Features;
                int nf = TideObservation.NAction;
                while (valid < legal.Count && feats[valid * nf] > 0.5f) valid++;
                if (valid == 0) return null; // 冻结兜底态（唯一 EndTurn 行也是合法——valid 恒≥1；0=异常）

                // ---- 2026-11-29 一次性执行器验证（TIDE_GREENCYCLE_TEST=1；每局最多一次）----
                // 目的：证明 GreenCycle（牺牲→归根 复合）真的把两步都执行了。只写日志，正常产物不受影响。
                // 2026-11-29 改文件：TideLog 无 sink 时写 Console，而 batchmode 的 -logFile 只收 Debug.Log
                // ——实测 headless 日志里没有任何本段输出（只有 Debug.Log 的 [green-state]），
                // 因此改为直接写 <bc_raw>/greencycle_probe.log（与 bc_*.bin 同目录，见 ProbeLog）。
                if (!_greenCycleTested
                    && Environment.GetEnvironmentVariable("TIDE_GREENCYCLE_TEST") == "1")
                {
                    // 2026-11-29 二次修正：首版在**每局第一个决策点**就落 `_greenCycleTested=true`，
                    // 而 turn1 手里必然没有「归根+单位」→ 6 局全是 hasGc=False，等于没测。
                    // 现在只在**真的枚举出复合行**那一步执行并落标（每局最多一次）。
                    int gi = legal.Actions.FindIndex(x => x.Type == TideActionType.GreenCycle);
                    if (gi >= 0)
                    {
                        _greenCycleTested = true;
                        ProbeLog($"[GreenCycleProbe] rows={legal.Actions.Count} hasGc=True valid={valid} turn={core.TurnEngine.TurnNumber}");
                        int handBefore = CountGenel(core.ZoneManager.GetCards(me, Zone.Hand));
                        int poolBefore = CountGenel(core.ZoneManager.GetCards(me, Zone.ElementPool));
                        int gyBefore = core.ZoneManager.GetCards(me, Zone.Graveyard)?.Count ?? -1;
                        var gyNamesBefore = Names(core.ZoneManager.GetCards(me, Zone.Graveyard));
                        int sacRows = legal.Actions.FindAll(x => x.Type == TideActionType.HeroSkill).Count;
                        bool ok = LegalActionEnumerator.Apply(core, me, legal.Actions[gi]);
                        int handAfter = CountGenel(core.ZoneManager.GetCards(me, Zone.Hand));
                        int poolAfter = CountGenel(core.ZoneManager.GetCards(me, Zone.ElementPool));
                        int gyAfter = core.ZoneManager.GetCards(me, Zone.Graveyard)?.Count ?? -1;
                        var gyNamesAfter = Names(core.ZoneManager.GetCards(me, Zone.Graveyard));
                        ProbeLog($"[GreenCycleTest] ok={ok} sacRows={sacRows} " +
                            $"genelHand {handBefore}->{handAfter} genelPool {poolBefore}->{poolAfter} " +
                            $"grave {gyBefore}->{gyAfter} turn={core.TurnEngine.TurnNumber} " +
                            $"stackEmpty={core.StackEngine.IsEmpty}");
                        ProbeLog($"[GreenCycleSac] graveBefore=[{gyNamesBefore}] graveAfter=[{gyNamesAfter}]");
                        if (!ok)
                        {
                            // 2026-11-29 失败诊断：牺牲成功而归根失败时，看「归根行还在不在」与「谁的回合/什么阶段」
                            var en3 = new LegalActionEnumerator();
                            en3.Enumerate(core, me);
                            int genelRows = en3.Actions.FindAll(x =>
                                x.Type == TideActionType.PlayCard && x.Card != null &&
                                x.Card.ID == LegalActionEnumerator.GreenReturnCardId).Count;
                            int skillRows = en3.Actions.FindAll(x => x.Type == TideActionType.HeroSkill).Count;
                            float genelCost = -1f;
                            for (int k = 0; k < en3.Actions.Count; k++)
                                if (en3.Actions[k].Type == TideActionType.PlayCard && en3.Actions[k].Card != null &&
                                    en3.Actions[k].Card.ID == LegalActionEnumerator.GreenReturnCardId)
                                { genelCost = en3.Features[k * TideObservation.NAction + 5]; break; }
                            ProbeLog($"[GreenCycleFail] rowsAfter={en3.Actions.Count} genelRows={genelRows} " +
                                $"genelCost={genelCost} skillRows={skillRows} phase={core.TurnEngine.CurrentPhase?.Phase} " +
                                $"meIsTurnPlayer={ReferenceEquals(core.TurnEngine.TurnPlayer, me)} " +
                                $"stackEmpty={core.StackEngine.IsEmpty}");
                            // 2026-11-29 第二轮诊断：失败时到底剩哪些行、手里/池里是什么
                            var sb = new System.Text.StringBuilder();
                            foreach (var a3 in en3.Actions)
                                sb.Append((int)a3.Type).Append(':')
                                  .Append(a3.Card != null ? (ScriptActionProbe.CardNameOf(a3.Card) ?? a3.Card.ID) : "-")
                                  .Append(" | ");
                            var handNow = core.ZoneManager.GetCards(me, Zone.Hand);
                            var poolNow = core.ZoneManager.GetCards(me, Zone.ElementPool);
                            var handNames = string.Join("、", handNow.ConvertAll(c => ScriptActionProbe.CardNameOf(c) ?? "?"));
                            var poolNames = string.Join("、", poolNow.ConvertAll(c => ScriptActionProbe.CardNameOf(c) ?? "?"));
                            ProbeLog($"[GreenCycleFail2] rows=[{sb}] hand=[{handNames}] pool=[{poolNames}]");
                        }
                        if (ok) return null; // 已代为执行：本步不落标签（验证用，不污染采集口径）
                    }
                }
                var obs = TideObservation.Build(core, me, false, board);
                return new Pending
                {
                    ObsCards = obs.Cards,
                    ObsGlobals = obs.Globals,
                    RowFeatures = feats,
                    Rows = legal.Actions,
                    ValidRows = valid,
                    Me = me,
                    Turn = core.TurnEngine.TurnNumber,
                };
            }
            catch (Exception ex)
            {
                TideLog.Error($"[ScriptBcRecorder] BeginAction 失败（本步跳录）: {ex.Message}");
                return null;
            }
        }

        /// <summary>出牌（PlayBestAffordableCard / 战前法术）：成功才落标签。
        /// TIDE_KEY_PROBE=1 时把关键牌（归根/阿格洛斯/沃土/小精灵）的出牌记到 probe 日志（T5 线验收用）。</summary>
        public static void CommitPlayCard(Pending p, Player me, Card card, int mode,
            List<Entity> targets, bool success)
        {
            // 2026-11-29 教师标定：复合行（献 N + 归根）落标后，同回合的归根施放不再单独落标——
            // 复合行已包含这一步，否则模型会学到「献完再打一次归根」。
            if (_suppressGenelTurn >= 0 && p != null && p.Turn == _suppressGenelTurn
                && card != null && (ScriptActionProbe.CardNameOf(card) ?? "") == "归根")
            {
                _suppressGenelTurn = -1;
                return;
            }
            if (Environment.GetEnvironmentVariable("TIDE_KEY_PROBE") == "1" && card != null)
            {
                var nm = ScriptActionProbe.CardNameOf(card) ?? card.ID;
                if (nm == "归根" || nm == "系命者 阿格洛斯" || nm == "沃土" || nm == "小精灵")
                    ProbeLog($"[Key] g={_gameId} turn={(p != null ? p.Turn : -1)} seat={SeatOf(me)} " +
                             $"card={nm} ok={success}");
            }
            Commit(p, me, TideActionType.PlayCard, card, mode, targets, null, null, false, success);
        }

        /// <summary>放地（PlayLands）：colorChoice null=缺省主色（匹配任意同行）。</summary>
        public static void CommitPlayLand(Pending p, Player me, Card card, ManaType? colorChoice, bool success)
            => Commit(p, me, TideActionType.PlayLand, card, colorChoice.HasValue ? (int)colorChoice.Value : -1,
                null, null, null, false, success);

        /// <summary>攻击宣言（单位/角色）。</summary>
        public static void CommitAttack(Pending p, Player me, Card attackerCard, Entity target, bool success)
            => Commit(p, me, TideActionType.Attack, attackerCard, 0, null, null, target,
                attackerCard == null, success);

        /// <summary>英雄技能（UseHeroSkill）。TIDE_SAC_PROBE=1 时额外记录「献了几张、献了谁」。
        /// 2026-11-29 教师标定：牺牲成功且该步存在 K 与之相等的复合行（GreenCycle）→ **改标复合行**，
        /// 并把同回合紧随的归根步从录制里丢掉（复合行已包含归根，否则模型会学到「献完再打一次归根」）。</summary>
        public static void CommitHeroSkill(Pending p, Player me, int effectIndex,
            List<Entity> targets, bool success)
        {
            if (Environment.GetEnvironmentVariable("TIDE_SAC_PROBE") == "1")
                ProbeLog($"[HeroSkill] turn={(p != null ? p.Turn : -1)} idx={effectIndex} ok={success} " +
                         $"n={(targets != null ? targets.Count : 0)} " +
                         $"names=[{string.Join("、", (targets ?? new List<Entity>()).ConvertAll(t => t is Card c ? (ScriptActionProbe.CardNameOf(c) ?? c.ID) : "?"))}]");
            if (success && p != null)
            {
                int gc = FindGreenCycleRow(p, targets != null ? targets.Count : 0);
                if (gc >= 0)
                {
                    _forcedRow = gc;
                    _suppressGenelTurn = p.Turn;
                }
            }
            Commit(p, me, TideActionType.HeroSkill, null, effectIndex, targets, null, null, false, success);
        }

        /// <summary>找 PicksRemaining==n 的复合行（K 变体；-1=没有）。
        /// v24（2026-12-01 P2）：钉 <see cref="TideActionType.GreenCycle"/> 的 ModeIndex==0（旧两步——
        /// mode 1..3 的 option 行 PicksRemaining 恒 0，理论不撞号，显式钉住防未来档位扩展误并）。</summary>
        private static int FindGreenCycleRow(Pending p, int n)
        {
            if (n <= 0) return -1;
            for (int i = 0; i < p.ValidRows; i++)
            {
                var a = p.Rows[i];
                if (a.Type == TideActionType.GreenCycle && a.ModeIndex == 0 && a.PicksRemaining == n) return i;
            }
            return -1;
        }

        /// <summary>G1 闸位标签（2026-12-02 §5A.2）：绿座位在自有回合 T1/T3/T5，若该回合的 option 行
        /// （GreenCycle mode 1/2/3）在列，返回行下标并记账（每回合只落一次）。非绿座位/非闸位回合 →
        /// false（调用方按原口径匹配实际动作）。option 行前置已含可完成性（v24 CanStart），
        /// 因此「行在列」= 脚本这一回合确实可进段——标签与执行器同一判据，不另写近似。</summary>
        private static bool TryGateLabel(Pending p, Player me, out int row, out int mode)
        {
            row = -1;
            mode = 0;
            int seat = SeatOf(me);
            if (seat < 0 || seat > 1) return false;
            // 绿循环卡组判据：归根≥5（与 GreenPlan.IsLoopDeck 同口径；脚本局用卡组张数即可）
            bool green = seat == 0 ? _p1Genel >= 5 : _p2Genel >= 5;
            if (!green) return false;
            int own = OwnTurnOf(me, p.Turn);
            if (own != 1 && own != 3 && own != 5) return false;
            if (_gateTurn[seat] == own) return false; // 本回合已落过/已试过
            int m = own == 1 ? 1 : (own == 3 ? 2 : 3);
            for (int i = 0; i < p.ValidRows; i++)
            {
                var a = p.Rows[i];
                if (a.Type == TideActionType.GreenCycle && a.ModeIndex == m)
                {
                    _gateTurn[seat] = own;
                    row = i;
                    mode = m;
                    return true;
                }
            }
            // 本回合首个动作时还没有 option 行 → 不再在本回合后段补标（防把中途动作误当入口）
            _gateTurn[seat] = own;
            return false;
        }

        /// <summary>战场卡主动效果（ActivateBattlefieldAbilities）。</summary>
        public static void CommitActivate(Pending p, Player me, EffectDefinition def, Card source, bool success)
            => Commit(p, me, TideActionType.Activate, source, 0, null, def, null, false, success);

        /// <summary>自愿桶待发效果（DrainVoluntaryQueue）。</summary>
        public static void CommitVoluntary(Pending p, Player me, PendingEffect pending, bool success)
            => Commit(p, me, TideActionType.VoluntaryTrigger, null, 0, null, null, null, false, success, pending);

        /// <summary>结束回合（TakeTurnAsync 收尾）。</summary>
        public static void CommitEndTurn(Pending p, Player me, bool success)
            => Commit(p, me, TideActionType.EndTurn, null, 0, null, null, null, false, success);

        // ===================================================== 匹配与写出 =====================================================

        private static void Commit(Pending p, Player me, TideActionType type, Card card, int mode,
            List<Entity> targets, EffectDefinition effect, Entity target, bool heroAttacker,
            bool success, PendingEffect pending = null)
        {
            if (p == null || _bin == null) return;
            if (!success)
            {
                _attemptsFailed++; // 引擎拒绝的尝试不落标签（SimpleAI 会换动作重试）
                return;
            }
            try
            {
                int chosen = -1;
                int forcedType = -1;
                // 2026-11-29 教师标定：复合行（GreenCycle）标定命中时直接用该行下标落标，
                // 并把写出的类型改成行真实类型（14），否则 shard 里 type 仍是 HeroSkill(5)。
                if (_forcedRow >= 0 && _forcedRow < p.ValidRows)
                {
                    chosen = _forcedRow;
                    forcedType = (int)p.Rows[chosen].Type;
                }
                _forcedRow = -1;
                // G1（2026-12-02 §5A.2）：闸位标签——绿座位在 T1/T3/T5 本回合首个带 option 行的动作处，
                // 落标为该 option 行（mode 1=OpenT2 / 2=OpenT4 / 3=Payoff）；不做逐行克隆，每回合只一条。
                if (chosen < 0 && TryGateLabel(p, me, out int gateRow, out int gateMode))
                {
                    chosen = gateRow;
                    forcedType = (int)TideActionType.GreenCycle;
                    mode = gateMode; // 记录里 mode=1/2/3，Python 侧直接按 mode 过滤闸位样本
                }
                int landMacro = -1; // v24：非 key 铺地的 macro 行候选（PickMode=3、Card=null、按色）
                for (int i = 0; i < p.ValidRows && chosen < 0; i++)
                {
                    var a = p.Rows[i];
                    if (a.Type != type) continue;
                    switch (type)
                    {
                        case TideActionType.PlayCard:
                            if (!ReferenceEquals(a.Card, card) || a.ModeIndex != mode) continue;
                            if (!SeqEqual(a.Targets, targets)) continue;
                            break;
                        case TideActionType.PlayLand:
                            // v24 铺地折叠（绿座位）：脚本烧**非 key** 卡 → 该色 macro 行（脚本自己挑的卡
                            // 与引擎挑牌序可能不同，标签按「色」对齐——模型侧该动作的入口就是 macro 行）；
                            // 烧 **key** 卡 → 逐张行（原口径，优先级更高：两行同色时先命中逐张行）。
                            if (a.PickMode == 3 && a.Card == null)
                            {
                                if ((mode >= 0 && a.ModeIndex == mode) || mode < 0)
                                { if (landMacro < 0) landMacro = i; }
                                continue;
                            }
                            if (!ReferenceEquals(a.Card, card)) continue;
                            if (mode >= 0 && a.ModeIndex != mode) continue;
                            break;
                        case TideActionType.Attack:
                            if (heroAttacker != a.HeroAttacker) continue;
                            if (!heroAttacker && !ReferenceEquals(a.Card, card)) continue;
                            if (!ReferenceEquals(a.Target, target)) continue;
                            break;
                        case TideActionType.HeroSkill:
                            if (a.ModeIndex != mode || !SeqEqual(a.Targets, targets)) continue;
                            break;
                        case TideActionType.Activate:
                            if (!ReferenceEquals(a.Card, card) || !ReferenceEquals(a.Effect, effect)) continue;
                            break;
                        case TideActionType.VoluntaryTrigger:
                            if (!ReferenceEquals(a.Pending, pending)) continue;
                            break;
                        case TideActionType.EndTurn:
                            break;
                        default:
                            continue;
                    }
                    chosen = i;
                    break;
                }
                if (chosen < 0 && landMacro >= 0) chosen = landMacro; // v24：非 key 铺地落 macro 行标签
                if (chosen < 0) _unmatched++;

                int nf = TideObservation.NAction;
                _bin.Write(chosen);
                _bin.Write(p.ValidRows);
                _bin.Write(p.Turn);
                _bin.Write(OwnTurnOf(p.Me, p.Turn));
                _bin.Write(SeatOf(p.Me));
                _bin.Write(forcedType >= 0 ? forcedType : (int)type);
                _bin.Write(mode);
                WriteCardId(card);
                WriteFloats(p.ObsCards);
                WriteFloats(p.ObsGlobals);
                for (int i = 0; i < p.ValidRows; i++)
                    for (int j = 0; j < nf; j++)
                        _bin.Write(p.RowFeatures[i * nf + j]);
                _steps++;
            }
            catch (Exception ex)
            {
                TideLog.Error($"[ScriptBcRecorder] Commit 写出失败（忽略）: {ex.Message}");
            }
        }

        /// <summary>目标序列等价（null=无目标/引擎自解析——与空表视为同义：SimpleAI 传空表、
        /// 行侧 null 是同一语义的两个表达）。</summary>
        private static bool SeqEqual(List<Entity> a, List<Entity> b)
        {
            bool aEmpty = a == null || a.Count == 0;
            bool bEmpty = b == null || b.Count == 0;
            if (aEmpty || bEmpty) return aEmpty && bEmpty;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }

        private static void WriteCardId(Card card)
        {
            var id = card?.ID ?? "";
            var bytes = new byte[16];
            for (int i = 0; i < Math.Min(id.Length, 16); i++)
                bytes[i] = (byte)id[i];
            _bin.Write(bytes);
        }

        private static void WriteFloats(float[] arr)
        {
            if (arr == null) return;
            foreach (var f in arr) _bin.Write(f);
        }

        private static int SeatOf(Player p)
            => p != null && GameCore.Instance != null && ReferenceEquals(p, GameCore.Instance.Player1) ? 0 : 1;

        /// <summary>2026-11-29 执行器验证日志：写 &lt;OutputDir&gt;/greencycle_probe.log（与 bc_*.bin 同目录）。
        /// 为什么不走 TideLog：它在 headless 无 sink 时写 Console，而 batchmode 的 `-logFile` 只收
        /// Debug.Log——实测钩子输出在 `Logs/tide_headless_*.log` 里完全看不到。写文件最省事且可 grep。</summary>
        private static void ProbeLog(string line)
        {
            try
            {
                if (string.IsNullOrEmpty(OutputDir)) return;
                File.AppendAllText(Path.Combine(OutputDir, "greencycle_probe.log"),
                    line + "\n", Encoding.UTF8);
            }
            catch { /* 验证日志失败不影响采集 */ }
        }

        /// <summary>2026-11-29 执行器验证用：卡名列表（「牺牲了谁」取证）。</summary>
        private static string Names(List<Card> cards)
            => cards == null ? "" : string.Join("、", cards.ConvertAll(c => ScriptActionProbe.CardNameOf(c) ?? "?"));

        /// <summary>2026-11-29 执行器验证用：某区里「归根」张数（按 CardName 计，与探针同式）。</summary>
        private static int CountGenel(List<Card> cards)
        {
            if (cards == null) return -1;
            int n = 0;
            foreach (var c in cards)
                if (c != null && (ScriptActionProbe.CardNameOf(c) ?? "") == "归根") n++;
            return n;
        }

        private static int OwnTurnOf(Player p, int turn)
            => ReferenceEquals(p, GameCore.Instance.Player1) ? (turn + 1) / 2 : turn / 2;
    }
}
