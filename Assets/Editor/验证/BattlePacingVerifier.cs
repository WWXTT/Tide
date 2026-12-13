using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using CardCore;
using Cysharp.Threading.Tasks;
using SynergyUI;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor
{
    /// <summary>
    /// 播放时间配置表验证器（2026-12-13 建，随 <see cref="BattlePacing"/> 落地）。
    ///
    /// 覆盖面（真表 + 真播放器 <see cref="BattlePlayhead"/>，时钟注入——不进 Play、不依赖 PlayerLoop）：
    /// ① 表覆盖：BattleFxKind 每个成员（DeathHold 除外）都有一行、行名 = 成员名、单指令帧查到的就是本行的值（哨兵逐一验证）。
    /// ② 查表规则：攻击步取 Attack；非攻击步取计入指令里最大的一行，一条都没有才取 Empty；live 不计 OutOfBand、
    ///    回放计；DeathHold 不参与；负值按 0。
    /// ③ 全局倍率：乘在全部节拍上（帧后 / 导拍 / 链消散），0 = 不停，负值按 0，1 = 原值。
    /// ④ 与旧逻辑逐位等价：把表设回建表前的原值后，随机帧序列 × 本地实时 / 联机 / 回放三种模式的
    ///    「播放器每次请求等待的毫秒序列」与旧模型（建表前播放器内写死常量的那版算法）完全相同
    ///    ——证明建表当刻播放行为零变化。**不锚缺省值**：④ 自己把表设回旧值，日后调表缺省不会让本验证器变红。
    /// ⑤ 热调生效：播放器在途（挂在等输入）时改表，后续帧立即按新值等；联机列 / 积压阈值同样读表。
    /// ⑥ 固定的线 / 并行（BattlePacing 线 / 并行小表 + BattleFrame.Step）：缺省全在线上（全串行=现状）；逐项切并行
    ///    只影响自己的步类型；攻击 / 守卫宣言、未知步、非步帧恒线上。真播放器上验走法：线上的步先汇合再演、
    ///    演完停一拍；并行的步只启动不停；汇合确实拦得住后面的线上的步（挂门验）；队列排干（等输入）与轮末
    ///    都先汇合；回放模式同；反例=全线上时每帧都等都停。
    ///
    /// 入口：菜单 验证/播放时间配置表；<see cref="Run"/> 返回报告文本（全过=「全过」行）；
    /// 批处理：-executeMethod CardCore.Editor.BattlePacingVerifier.RunBatch（报告落 Logs/BattlePacingVerify.txt，
    /// 失败数 &gt; 0 时退出码 1）。全程改过的表值在 finally 里按反射快照恢复。
    /// </summary>
    public static class BattlePacingVerifier
    {
        private const string ReportPath = "Logs/BattlePacingVerify.txt";
        private const int Seed = 20261213;

        private static int _pass, _fail;
        private static StringBuilder _log;

        private static void Assert(bool cond, string text)
        {
            if (cond) { _pass++; return; }
            _fail++;
            _log.AppendLine("[FAIL] " + text);
        }

        private static void Info(string line) => _log.AppendLine(line);
        private static void Section(string title) => _log.AppendLine($"──── {title} ────");

        // ======================================== 入口 ========================================

        [MenuItem("Tools/验证/播放时间配置表")]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        /// <summary>批处理入口：报告落盘 + 失败数 > 0 时退出码 1（Unity -batchmode -quit -executeMethod）。</summary>
        public static void RunBatch()
        {
            Run();
            if (Application.isBatchMode) EditorApplication.Exit(_fail == 0 ? 0 : 1);
        }

        public static string Run()
        {
            _pass = 0;
            _fail = 0;
            _log = new StringBuilder();
            var saved = new Snapshot();
            Info("运行前全表（当前缺省）——");
            foreach (var line in BattlePacing.Describe().Split('\n'))
                if (!string.IsNullOrWhiteSpace(line)) Info("  " + line.TrimEnd('\r'));
            try
            {
                var scenarios = new (string name, Action body)[]
                {
                    ("① 表覆盖", () => S1Coverage()),
                    ("② 查表规则", () => S2Rules()),
                    ("③ 全局倍率", () => S3Scale()),
                    ("④ 与旧逻辑逐位等价", () => S4OldEquivalence()),
                    ("⑤ 热调生效", () => S5HotTune()),
                    ("⑥ 固定的线 / 并行", () => S6Tracks()),
                };
                foreach (var (name, body) in scenarios)
                {
                    ResetTable(live: 900, fast: 350);
                    try { body(); }
                    catch (Exception ex)
                    {
                        Assert(false, $"[{name}] 场景异常中断：{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
            finally
            {
                saved.Restore();
            }
            _log.AppendLine(_fail == 0
                ? $"==== BattlePacingVerifier 全过（{_pass} 项断言）===="
                : $"==== BattlePacingVerifier 失败 {_fail}/{_pass + _fail} 项 ====");
            string report = _log.ToString();
            try { System.IO.File.WriteAllText(ReportPath, report); } catch { }
            Debug.Log(report);
            return report;
        }

        // ======================================== 表读写夹具 ========================================

        /// <summary>表快照（反射逐字段装箱拷贝——加行不用改这里）；Restore 按字段名写回。</summary>
        private sealed class Snapshot
        {
            private readonly Dictionary<string, object> _values = new Dictionary<string, object>();

            public Snapshot()
            {
                foreach (var f in TableFields())
                    _values[f.Name] = f.GetValue(null); // 装箱即拷贝（Beat 是结构体）
            }

            public void Restore()
            {
                foreach (var f in TableFields())
                    if (_values.TryGetValue(f.Name, out var v)) f.SetValue(null, v);
            }
        }

        private static IEnumerable<FieldInfo> TableFields()
            => typeof(BattlePacing).GetFields(BindingFlags.Public | BindingFlags.Static);

        private static FieldInfo RowField(string name)
            => typeof(BattlePacing).GetField(name, BindingFlags.Public | BindingFlags.Static);

        /// <summary>写一行（行名 = BattleFxKind 成员名 / "Empty" / "Attack"）。行不存在=无操作（缺行由 ① 的覆盖断言报）。</summary>
        private static void SetRow(string name, int live, int fast)
        {
            var f = RowField(name);
            if (f != null && f.FieldType == typeof(BattlePacing.Beat)) f.SetValue(null, new BattlePacing.Beat(live, fast));
        }

        /// <summary>全表复位到给定节拍（全局项=建表前原值；倍率 1）。</summary>
        private static void ResetTable(int live, int fast)
        {
            BattlePacing.Scale = 1f;
            BattlePacing.LeadMs = 600;
            BattlePacing.NetLeadMs = 0;
            BattlePacing.NetBacklogSkip = 6;
            BattlePacing.DissolveLingerMs = 350;
            SetRow("Empty", live, fast);
            SetRow("Attack", live, fast);
            foreach (BattleFxKind kind in Enum.GetValues(typeof(BattleFxKind)))
                if (kind != BattleFxKind.DeathHold) SetRow(kind.ToString(), live, fast);
            ResetTracks();
        }

        private static readonly string[] TrackFields =
            { "PhaseWindow", "CardCast", "ActivatedAbility", "StateAction", "PhaseTriggered", "Triggered", "Other" };

        private static void SetTrack(string field, BattlePacing.Track track)
        {
            var f = typeof(BattlePacing).GetField(field, BindingFlags.Public | BindingFlags.Static);
            if (f != null) f.SetValue(null, track);
        }

        /// <summary>线 / 并行小表复位：全部线上（= 全串行，建此小表之前的播放）。</summary>
        private static void ResetTracks()
        {
            foreach (var name in TrackFields) SetTrack(name, BattlePacing.Track.Spine);
        }

        private static BattleFrame Fx(params BattleFxKind[] kinds)
        {
            var f = new BattleFrame { Kind = BattleFrameKind.Step, Label = "fx" };
            foreach (var k in kinds) f.Ops.Add(new BattleFxOp { Kind = k });
            return f;
        }

        private static string Join(List<int> xs) => string.Join(",", xs);

        // ======================================== ① 表覆盖 ========================================

        private static void S1Coverage()
        {
            Section("① 表覆盖");
            var kinds = (BattleFxKind[])Enum.GetValues(typeof(BattleFxKind));
            Info($"BattleFxKind 成员 {kinds.Length} 个；除 DeathHold 外逐项一行");
            Assert(RowField("DeathHold") == null, "BattlePacing 不应有 DeathHold 行（预持票不是演出）");
            foreach (var k in kinds)
            {
                BattlePacing.Beat row;
                bool has = BattlePacing.TryRowOf(k, out row);
                if (k == BattleFxKind.DeathHold)
                {
                    Assert(!has, "DeathHold 不应有表行");
                    continue;
                }
                Assert(has, $"演出指令 {k} 应有表行");
                Assert(RowField(k.ToString()) != null, $"表行字段名应 = 指令名（{k}）");
            }

            // 哨兵：每次只改一行，单指令帧查到的必须是本行的值（证明映射到正确的那一行、两列各走各的）
            foreach (var k in kinds)
            {
                if (k == BattleFxKind.DeathHold) continue;
                SetRow("Empty", 7, 9);
                SetRow("Attack", 7, 9);
                foreach (var other in kinds)
                    if (other != BattleFxKind.DeathHold) SetRow(other.ToString(), 7, 9);
                int i = (int)k;
                SetRow(k.ToString(), 1000 + i, 2000 + i);
                Assert(BattlePacing.BeatMsOf(Fx(k), false, true) == 1000 + i, $"{k} 单指令帧·本地实时列应查到本行");
                Assert(BattlePacing.BeatMsOf(Fx(k), true, false) == 2000 + i, $"{k} 单指令帧·快列应查到本行");
                Assert(BattlePacing.BeatMsOf(Fx(k), true, true) == 2000 + i, $"{k} 单指令帧·联机（快列+live）应查到本行");
            }

            // 帧级两行
            SetRow("Empty", 7, 9);
            SetRow("Attack", 7, 9);
            foreach (var other in kinds)
                if (other != BattleFxKind.DeathHold) SetRow(other.ToString(), 7, 9);
            SetRow("Attack", 1300, 2300);
            var attack = Fx(BattleFxKind.Damage);
            attack.IsAttack = true;
            Assert(BattlePacing.BeatMsOf(attack, false, true) == 1300, "攻击步应查到 Attack 行（本地实时列）");
            Assert(BattlePacing.BeatMsOf(attack, true, false) == 2300, "攻击步应查到 Attack 行（快列）");
            SetRow("Attack", 7, 9);
            SetRow("Empty", 1400, 2400);
            Assert(BattlePacing.BeatMsOf(new BattleFrame(), false, true) == 1400, "无演出步应查到 Empty 行（本地实时列）");
            Assert(BattlePacing.BeatMsOf(new BattleFrame(), true, false) == 2400, "无演出步应查到 Empty 行（快列）");
        }

        // ======================================== ② 查表规则 ========================================

        private static void S2Rules()
        {
            Section("② 查表规则");
            var empty = new BattleFrame { Kind = BattleFrameKind.Step, Label = "状态动作" };
            Assert(BattlePacing.BeatMsOf(empty, false, true) == 900, "空步帧缺省 900");
            var end = new BattleFrame { Kind = BattleFrameKind.End, Label = "终局" };
            Assert(BattlePacing.BeatMsOf(end, true, false) == 350, "End 帧无演出 = Empty 行（快列）");

            SetRow("Damage", 1200, 400);
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.Damage), false, true) == 1200, "单指令帧取该行（本地实时列）");
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.Damage), true, false) == 400, "单指令帧取该行（快列）");

            // 多指令取最大：PreOps 与 Ops 合并比；两列各自取最大（列不同赢家可以不同）
            SetRow("Heal", 300, 900);
            var mixed = new BattleFrame { Kind = BattleFrameKind.Step };
            mixed.PreOps.Add(new BattleFxOp { Kind = BattleFxKind.Heal });
            mixed.Ops.Add(new BattleFxOp { Kind = BattleFxKind.Damage });
            Assert(BattlePacing.BeatMsOf(mixed, false, true) == 1200, "多指令取最大（本地实时列：Damage 1200 > Heal 300）");
            Assert(BattlePacing.BeatMsOf(mixed, true, false) == 900, "多指令取最大（快列：Heal 900 > Damage 400）");

            // 行比 Empty 短：Empty 不兜底
            SetRow("CounterFloat", 200, 100);
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.CounterFloat), false, true) == 200, "行比 Empty 短时取该行（Empty 不兜底）");
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.CounterFloat), true, false) == 100, "行比 Empty 短时取该行（快列）");
            Assert(BattlePacing.BeatMsOf(empty, false, true) == 900, "无演出步仍取 Empty 行");

            // 攻击步恒取 Attack 行（带别的指令也是）
            SetRow("Attack", 700, 250);
            var attack = Fx(BattleFxKind.Damage, BattleFxKind.CounterFloat);
            attack.IsAttack = true;
            Assert(BattlePacing.BeatMsOf(attack, false, true) == 700, "攻击步恒取 Attack 行（不看帧内指令）");
            Assert(BattlePacing.BeatMsOf(attack, true, false) == 250, "攻击步恒取 Attack 行（快列）");
            SetRow("Attack", 900, 350);

            // OutOfBand：live 不计（LiveStageSink 不重播它）、回放计
            var band = new BattleFrame();
            band.Ops.Add(new BattleFxOp { Kind = BattleFxKind.ValueFloat, OutOfBand = true });
            band.Ops.Add(new BattleFxOp { Kind = BattleFxKind.CounterFloat });
            Assert(BattlePacing.BeatMsOf(band, false, true) == 200, "live 不计 OutOfBand（只剩 CounterFloat 200）");
            Assert(BattlePacing.BeatMsOf(band, true, false) == 350, "回放计入 OutOfBand（ValueFloat 350 > CounterFloat 100）");
            var bandOnly = new BattleFrame();
            bandOnly.Ops.Add(new BattleFxOp { Kind = BattleFxKind.ValueFloat, OutOfBand = true });
            Assert(BattlePacing.BeatMsOf(bandOnly, false, true) == 900, "live 下只有 OutOfBand = 无演出步（Empty）");
            Assert(BattlePacing.BeatMsOf(bandOnly, true, false) == 350, "回放下 OutOfBand 照常计入");

            // DeathHold 不参与：只有它 = 无演出步；与 Death 同帧由 Death 行决定
            SetRow("Death", 1500, 500);
            var hold = new BattleFrame();
            hold.PreOps.Add(new BattleFxOp { Kind = BattleFxKind.DeathHold });
            Assert(BattlePacing.BeatMsOf(hold, false, true) == 900, "只有 DeathHold = 无演出步（Empty）");
            hold.Ops.Add(new BattleFxOp { Kind = BattleFxKind.Death });
            Assert(BattlePacing.BeatMsOf(hold, false, true) == 1500, "DeathHold + Death 由 Death 行决定");

            // 负值按 0
            SetRow("Clash", -5, -7);
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.Clash), false, true) == 0, "行值为负按 0（本地实时列）");
            Assert(BattlePacing.BeatMsOf(Fx(BattleFxKind.Clash), true, false) == 0, "行值为负按 0（快列）");
        }

        // ======================================== ③ 全局倍率 ========================================

        private static void S3Scale()
        {
            Section("③ 全局倍率");
            var dmg = Fx(BattleFxKind.Damage);
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 900 && BattlePacing.BeatMsOf(dmg, true, false) == 350,
                "倍率 1 = 原值");
            BattlePacing.Scale = 0.5f;
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 450, "倍率 0.5：本地实时列 900→450");
            Assert(BattlePacing.BeatMsOf(dmg, true, false) == 175, "倍率 0.5：快列 350→175");
            Assert(BattlePacing.ScaleMs(BattlePacing.LeadMs) == 300, "倍率 0.5：导拍 600→300");
            Assert(BattlePacing.ScaleMs(BattlePacing.DissolveLingerMs) == 175, "倍率 0.5：链消散 350→175");
            BattlePacing.Scale = 0f;
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 0 && BattlePacing.ScaleMs(BattlePacing.LeadMs) == 0,
                "倍率 0 = 不停（只等演出收束）");
            BattlePacing.Scale = -1f;
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 0, "倍率为负按 0");
            BattlePacing.Scale = 2f;
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 1800, "倍率 2：900→1800");
            BattlePacing.Scale = 1.3333f;
            Assert(BattlePacing.BeatMsOf(dmg, false, true) == 1200, "倍率非整数：四舍五入到毫秒（900×1.3333=1199.97→1200）");
        }

        // ======================================== ④ 与旧逻辑逐位等价 ========================================

        /// <summary>舞台桩：只记执行过的指令。「挂一次门」给测试往播放队列里预填帧的窗口——
        /// 真播放器在 RunFrameAsync 的等视觉处挂起，开门前不消费下一帧。</summary>
        private sealed class Sink : IBattleStageSink
        {
            public readonly List<BattleFxOp> Executed = new List<BattleFxOp>();
            public bool HoldOnce;
            private UniTaskCompletionSource _gate;

            public void ApplyView(BattleViewData view) { }
            public UniTask ExecuteFxAsync(BattleFxOp op) { if (op != null) Executed.Add(op); return UniTask.CompletedTask; }
            public void AppendLines(IReadOnlyList<BattleLogLine> lines) { }
            public void AdvanceTimeline(int frameIndex) { }
            public UniTask PlayCombatAsync(CombatShot shot) => UniTask.CompletedTask;
            public UniTask WaitVisualsIdleAsync()
            {
                if (!HoldOnce) return UniTask.CompletedTask;
                HoldOnce = false;
                _gate = new UniTaskCompletionSource();
                return _gate.Task;
            }
            public void OpenGate() => _gate?.TrySetResult();
        }

        /// <summary>注入时钟：每次等待记下毫秒。<b>首次等待（LiveData 导拍）挂起到 <see cref="ReleaseLead"/></b>——
        /// 真播放器在 Activate 里先启动循环、之后才把首帧入队；真局里靠导拍本身错开，注入时钟若同步完成，
        /// 循环会先看到空队列。挂起首次等待 = 给测试把帧全部预填进队列的窗口。ReleaseLead 之后的等待一律
        /// 同步完成；等输入（yield）挂起到测试放行。</summary>
        private sealed class Clock
        {
            public readonly List<int> Delays = new List<int>();
            public readonly List<UniTaskCompletionSource> Yields = new List<UniTaskCompletionSource>();
            public Action<int> OnDelay;
            private UniTaskCompletionSource _held;
            private bool _released;

            public UniTask Delay(int ms)
            {
                Delays.Add(ms);
                if (OnDelay != null) OnDelay(ms); // 请求等待的时点回调（与舞台轨迹排同一条时间线用）
                if (_released) return UniTask.CompletedTask;
                _released = true;
                _held = new UniTaskCompletionSource();
                return _held.Task;
            }

            public UniTask Yield()
            {
                var t = new UniTaskCompletionSource();
                Yields.Add(t);
                return t.Task;
            }

            /// <summary>放行被挂起的首次等待，并标记此后所有等待同步完成（无导拍可放行时也必须调——
            /// 否则随后的第一次帧后节拍会被当成「首次等待」挂起）。</summary>
            public void ReleaseLead()
            {
                _released = true;
                _held?.TrySetResult();
            }
        }

        private static (BattlePlayhead playhead, Clock clock) NewHarness()
        {
            var clock = new Clock();
            var playhead = new BattlePlayhead(() => null, () => null, () => null, () => null, () => null, null,
                clock.Delay, clock.Yield);
            return (playhead, clock);
        }

        /// <summary>跑一段 LiveData 会话（本地实时 / 联机）：首帧入队 → 预填其余帧 → 轮末 → 逐级放行 → 余帧同步播完收尾。
        /// 返回播放器请求过的每次等待（毫秒）。首帧入队后循环挂在三处之一：本地实时=导拍；联机无导拍=等输入
        ///（循环先于首帧入队看到空队列，真局里是 NextFrame 等一帧）；之后首帧走到等视觉门再挂一次。</summary>
        private static List<int> RunLive(bool net, BattleFrame[] frames)
        {
            var (playhead, clock) = NewHarness();
            if (net) playhead.SetLivePacing(true);
            var sink = new Sink { HoldOnce = true };
            playhead.SetLiveSink(sink);
            playhead.BeginRound();
            playhead.Enqueue(frames[0]);
            for (int i = 1; i < frames.Length; i++) playhead.Enqueue(frames[i]);
            playhead.NotifyRoundEmpty();
            clock.ReleaseLead();                       // 有导拍：放行导拍 → 首帧走到等视觉门
            int pending = clock.Yields.Count;          // 无导拍：放行等输入 → 首帧走到等视觉门
            for (int i = 0; i < pending; i++) clock.Yields[i].TrySetResult();
            sink.OpenGate();                           // 放行首帧 → 余帧同步播完 → 收尾（链消散延迟）
            Assert(clock.Yields.Count == pending, $"首帧之后不应再进入等输入（yield 共 {clock.Yields.Count} 次，预期 ≤{pending}）");
            Assert(!playhead.Busy, "播完应已收尾（Busy=false）");
            Assert(sink.Executed.Count == TotalOps(frames), $"舞台应执行全部演出指令（期望 {TotalOps(frames)}，实际 {sink.Executed.Count}）");
            return clock.Delays;
        }

        /// <summary>跑一段回放会话（整包投帧，同步播到底）。</summary>
        private static List<int> RunReplay(BattleFrame[] frames)
        {
            var (playhead, clock) = NewHarness();
            clock.ReleaseLead(); // 回放无导拍：等待一律同步完成
            var film = new BattleFilm { Header = new BattleFilmHeader { MatchId = "pacing-verify" } };
            film.Frames.AddRange(frames);
            playhead.Load(film, new Sink());
            Assert(!playhead.Busy && playhead.ReplayFinished, "回放应播完并收卷（Busy=false / ReplayFinished=true）");
            Assert(clock.Yields.Count == 0, "回放不应等输入");
            return clock.Delays;
        }

        private static int TotalOps(BattleFrame[] frames)
            => frames.Sum(f => f.PreOps.Count + f.Ops.Count);

        /// <summary>旧模型（2026-12-13 前播放器内写死常量的那版算法，按原代码逐句改写）：返回每次等待的毫秒序列。
        /// 本地实时：导拍 600 → 每帧 900 → 链消散 350。联机：无导拍 → 每帧 350，但本帧之后还排着 &gt;6 帧时不加节拍
        ///（旧 SetLivePacing(350, 6, 0)）→ 链消散 350。回放：每帧 350 → 链消散 350。</summary>
        private static List<int> OldModel(bool replay, bool net, int frameCount)
        {
            var d = new List<int>();
            if (!replay && !net) d.Add(600);
            for (int i = 0; i < frameCount; i++)
            {
                int beat = replay || net ? 350 : 900;
                if (net && frameCount - i - 1 > 6) beat = 0;
                if (beat > 0) d.Add(beat);
            }
            d.Add(350);
            return d;
        }

        private static void S4OldEquivalence()
        {
            Section("④ 与旧逻辑逐位等价（表设回建表前原值）");
            var rng = new System.Random(Seed);
            var all = (BattleFxKind[])Enum.GetValues(typeof(BattleFxKind));
            int scripts = 6, totalFrames = 0;
            int failBefore = _fail;
            for (int s = 0; s < scripts; s++)
            {
                int n = rng.Next(3, 10);
                var frames = new BattleFrame[n];
                for (int i = 0; i < n; i++)
                {
                    var f = new BattleFrame { Kind = BattleFrameKind.Step, Label = "s" + s };
                    f.IsAttack = rng.Next(100) < 20;
                    int ops = rng.Next(0, 4);
                    for (int o = 0; o < ops; o++)
                        f.Ops.Add(new BattleFxOp { Kind = all[rng.Next(all.Length)], OutOfBand = rng.Next(100) < 30 });
                    if (rng.Next(100) < 15) f.PreOps.Add(new BattleFxOp { Kind = BattleFxKind.DeathHold });
                    frames[i] = f;
                }
                totalFrames += n;
                var local = RunLive(false, frames);
                Assert(local.SequenceEqual(OldModel(false, false, n)), $"本地实时 等待序列应与旧模型相同（{n} 帧）：{Join(local)}");
                var net = RunLive(true, frames);
                Assert(net.SequenceEqual(OldModel(false, true, n)), $"联机 等待序列应与旧模型相同（{n} 帧）：{Join(net)}");
                var replay = RunReplay(frames);
                Assert(replay.SequenceEqual(OldModel(true, false, n)), $"回放 等待序列应与旧模型相同（{n} 帧）：{Join(replay)}");
            }
            if (_fail == failBefore)
                Info($"随机帧序列 {scripts} 段 / 共 {totalFrames} 帧 × 三种模式，等待序列全部与旧模型逐位相同");
            // 积压压缩边界：正好 7 帧排队时首帧（其后 6 帧）不压缩、其后 7 帧才压缩
            var seven = Enumerable.Range(0, 8).Select(_ => new BattleFrame()).ToArray();
            var net8 = RunLive(true, seven);
            Assert(net8.SequenceEqual(new[] { 350, 350, 350, 350, 350, 350, 350, 350 }), $"联机 8 帧：首帧其后 7 帧>6 压缩、次帧起其后 6 帧不压缩：{Join(net8)}");
            var local8 = RunLive(false, seven);
            Assert(local8.Count == 10 && local8[0] == 600 && local8[9] == 350,
                $"本地实时不压缩积压（8 帧：导拍 600 + 8 拍 900 + 链消散 350 共 10 次）：{Join(local8)}");
        }

        // ======================================== ⑤ 热调生效 ========================================

        private static void S5HotTune()
        {
            Section("⑤ 热调生效");
            // 在途改表：首帧（伤害步）按旧值等过；挂在等输入时改表 → 后续帧立即按新值
            var (playhead, clock) = NewHarness();
            playhead.SetLiveSink(new Sink());
            playhead.BeginRound();
            playhead.Enqueue(Fx(BattleFxKind.Damage));
            clock.ReleaseLead(); // 放行导拍 → 首帧按旧表等待 → 队列空、轮未完 → 挂在等输入
            Assert(clock.Delays.SequenceEqual(new[] { 600, 900 }), $"首帧按旧表等待（导拍 600 + 伤害步 900）：{Join(clock.Delays)}");
            Assert(clock.Yields.Count == 1 && playhead.Busy, "首帧后队列空、轮未完 → 挂在等输入");

            SetRow("Damage", 1400, 700);
            SetRow("Empty", 0, 0);
            SetRow("Attack", 500, 250);
            BattlePacing.Scale = 0.5f;
            var attack = new BattleFrame { Kind = BattleFrameKind.Step, IsAttack = true };
            playhead.Enqueue(attack);
            playhead.Enqueue(new BattleFrame { Kind = BattleFrameKind.Step, Label = "阶段窗口" });
            playhead.Enqueue(Fx(BattleFxKind.Damage));
            playhead.NotifyRoundEmpty();
            clock.Yields[0].TrySetResult();
            Assert(clock.Delays.SequenceEqual(new[] { 600, 900, 250, 700, 175 }),
                $"改表后后续帧按新值×倍率（攻击 500→250 / 无演出 0 不等 / 伤害 1400→700 / 链消散 350→175）：{Join(clock.Delays)}");
            Assert(!playhead.Busy, "播完收尾");
            // 反例（断言可证伪）：播放器若没读表、仍用写死的旧值，上一条得到的会是这个序列
            Assert(!clock.Delays.SequenceEqual(new[] { 600, 900, 900, 900, 350 }),
                $"反例：不读表的播放器会得到 600,900,900,900,350——实际序列必须与它不同：{Join(clock.Delays)}");
            SetRow("Damage", 1400, 700);
            BattlePacing.NetBacklogSkip = 2;
            BattlePacing.NetLeadMs = 200;
            var (net, netClock) = NewHarness();
            net.SetLivePacing(true);
            var sink = new Sink { HoldOnce = true };
            net.SetLiveSink(sink);
            net.BeginRound();
            var frames = Enumerable.Range(0, 5).Select(_ => Fx(BattleFxKind.Damage)).ToArray();
            net.Enqueue(frames[0]);
            for (int i = 1; i < frames.Length; i++) net.Enqueue(frames[i]);
            net.NotifyRoundEmpty();
            netClock.ReleaseLead();
            sink.OpenGate();
            Assert(netClock.Yields.Count == 0 && !net.Busy, "联机会话应播完收尾");
            Assert(netClock.Delays.SequenceEqual(new[] { 100, 350, 350, 350, 175 }),
                $"联机：导拍 200→100 / 其后 >2 帧的帧压缩不加节拍 / 快列伤害 700×0.5=350 / 链消散 175：{Join(netClock.Delays)}");
        }

        // ======================================== ⑥ 固定的线 / 并行 ========================================

        /// <summary>带轨迹的舞台桩：记下每次演出指令 / 等视觉门的先后，与节拍请求排同一条时间线；
        /// 第 n 次等视觉门（0 起）的返回由测试给——挂住不放 = 模拟「在途演出还没演完」。</summary>
        private sealed class TraceSink : IBattleStageSink
        {
            public readonly List<string> Trace = new List<string>();
            public Func<int, UniTask> OnWait;
            private int _waits;

            public void ApplyView(BattleViewData view) { Trace.Add("view"); }
            public UniTask ExecuteFxAsync(BattleFxOp op) { if (op != null) Trace.Add("fx:" + op.Kind); return UniTask.CompletedTask; }
            public void AppendLines(IReadOnlyList<BattleLogLine> lines) { }
            public void AdvanceTimeline(int frameIndex) { }
            public UniTask PlayCombatAsync(CombatShot shot) => UniTask.CompletedTask;
            public UniTask WaitVisualsIdleAsync()
            {
                int n = _waits++;
                Trace.Add("wait" + n);
                return OnWait != null ? OnWait(n) : UniTask.CompletedTask;
            }
        }

        private static BattleFrame StepFrame(BattleStepKind step, uint rid, params BattleFxKind[] ops)
        {
            var f = new BattleFrame { Kind = BattleFrameKind.Step, Step = step, CardRid = rid, Label = step.ToString() };
            foreach (var k in ops) f.Ops.Add(new BattleFxOp { Kind = k });
            return f;
        }

        /// <summary>LocalFilmSource.StepKindOf（私有静态）反射调用。</summary>
        private static BattleStepKind KindOf(object item)
        {
            var m = typeof(LocalFilmSource).GetMethod("StepKindOf", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(m != null, "LocalFilmSource 应有 StepKindOf（栈对象 → 步类型）");
            return m == null ? BattleStepKind.Unknown : (BattleStepKind)m.Invoke(null, new[] { item });
        }

        private const string TrackFull =
            "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,fx:ValueFloat,wait1,wait2,beat900,fx:ValueFloat,wait3,beat350";

        private static void S6Tracks()
        {
            Section("⑥ 固定的线 / 并行");
            // ---- 建帧侧映射（LocalFilmSource.StepKindOf，私有静态——反射调）：出栈的栈对象 → 步类型 ----
            Assert(KindOf(new EffectInstance { IsPhaseWindow = true }) == BattleStepKind.PhaseWindow, "阶段窗伪对象 → PhaseWindow");
            Assert(KindOf(new EffectInstance { IsAttackDeclaration = true }) == BattleStepKind.AttackDeclaration, "攻击宣言 → AttackDeclaration");
            Assert(KindOf(new EffectInstance { IsGuardDeclaration = true }) == BattleStepKind.GuardDeclaration, "守卫宣言 → GuardDeclaration");
            Assert(KindOf(new EffectInstance { IsSBA = true }) == BattleStepKind.StateAction, "状态动作 → StateAction");
            Assert(KindOf(new EffectInstance { IsCardCast = true }) == BattleStepKind.CardCast, "整卡施放 → CardCast");
            Assert(KindOf(new EffectInstance { TriggeringEvent = new PhaseStartEvent { Phase = PhaseType.Standby } }) == BattleStepKind.PhaseTriggered,
                "准备阶段触发的效果 → PhaseTriggered");
            Assert(KindOf(new EffectInstance { TriggeringEvent = new TurnStartEvent() }) == BattleStepKind.PhaseTriggered,
                "回合开始触发的效果 → PhaseTriggered");
            Assert(KindOf(new EffectInstance { Definition = new EffectDefinition(), TriggeringEvent = new CardPutToBattlefieldEvent() }) == BattleStepKind.Triggered,
                "入场触发的效果 → Triggered");
            Assert(KindOf(new EffectInstance { Definition = new EffectDefinition { TriggerTiming = TriggerTiming.Activate_Active } }) == BattleStepKind.ActivatedAbility,
                "起动式异能 → ActivatedAbility");
            Assert(KindOf(new EffectInstance()) == BattleStepKind.Other && KindOf(null) == BattleStepKind.Other, "其它栈对象 / null → Other");

            // ---- 查表：缺省全线上；逐项切并行只影响自己的步类型；攻击 / 守卫宣言、未知步、非步帧恒线上 ----
            var kinds = new[] { BattleStepKind.PhaseWindow, BattleStepKind.CardCast, BattleStepKind.ActivatedAbility,
                BattleStepKind.StateAction, BattleStepKind.PhaseTriggered, BattleStepKind.Triggered, BattleStepKind.Other };
            Assert(kinds.Length == TrackFields.Length, "线 / 并行小表的行数应与可配置的步类型数一致");
            foreach (var k in kinds)
                Assert(BattlePacing.IsSpine(StepFrame(k, 0)), $"缺省：步类型 {k} 应在线上（全串行=现状）");
            Assert(BattlePacing.IsSpine(new BattleFrame { Kind = BattleFrameKind.View })
                && BattlePacing.IsSpine(new BattleFrame { Kind = BattleFrameKind.End }),
                "非步帧（View / End）恒按线上处理");
            for (int i = 0; i < kinds.Length; i++)
            {
                ResetTracks();
                SetTrack(TrackFields[i], BattlePacing.Track.Parallel);
                for (int j = 0; j < kinds.Length; j++)
                    Assert(BattlePacing.IsSpine(StepFrame(kinds[j], 0)) == (i != j),
                        $"只把 {TrackFields[i]} 切并行：{kinds[j]} 应{(i == j ? "并行" : "仍在线上")}");
            }
            foreach (var k in new[] { BattleStepKind.AttackDeclaration, BattleStepKind.GuardDeclaration, BattleStepKind.Unknown })
                Assert(BattlePacing.IsSpine(StepFrame(k, 0)), $"全部切并行后 {k} 仍应在线上（攻击 / 守卫宣言恒线上；未知按线上）");

            // ---- 真播放器：出牌(线上) → 效果×2(并行) → 阶段窗(线上) → 效果(并行，轮末) ----
            var frames = new[]
            {
                StepFrame(BattleStepKind.CardCast, 11, BattleFxKind.Damage),
                StepFrame(BattleStepKind.Triggered, 0, BattleFxKind.ValueFloat),
                StepFrame(BattleStepKind.Triggered, 12, BattleFxKind.ValueFloat),
                StepFrame(BattleStepKind.PhaseWindow, 0),
                StepFrame(BattleStepKind.Triggered, 0, BattleFxKind.ValueFloat),
            };

            // 反例 / 基线：全线上（现状）= 每帧都等自己的演出、每帧停一拍
            ResetTracks();
            string serial = RunTrace(false, frames, null).Trace;
            Assert(serial == "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,wait1,beat900,fx:ValueFloat,wait2,beat900,wait3,beat900,fx:ValueFloat,wait4,beat900,beat350",
                $"全线上（现状）每帧都等都停：{serial}");

            SetTrack("Triggered", BattlePacing.Track.Parallel);
            var live = RunTrace(false, frames, null);
            Assert(live.Trace == TrackFull,
                $"并行走法（线上的步：汇合→演出→等自己的演出→节拍；并行的步：只启动不停）：{live.Trace}");
            Assert(!live.Busy, "播完收尾（Busy=false）");
            Assert(live.Trace != serial, "反例：切并行后的轨迹必须与全线上不同");

            // 回放模式（快列）同一走法
            var replay = RunTrace(true, frames, null);
            Assert(replay.Trace == "fx:Damage,wait0,beat350,fx:ValueFloat,fx:ValueFloat,wait1,wait2,beat350,fx:ValueFloat,wait3,beat350",
                $"回放模式并行走法（快列 350、无导拍）：{replay.Trace}");

            // 汇合拦得住：阶段窗前的汇合（wait1）挂住不放 = 并行效果步的演出没演完 → 阶段窗不得启动，会话不收尾
            var held = RunTrace(false, frames, 1);
            Assert(held.Trace == "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,fx:ValueFloat,wait1",
                $"汇合挂住期间线上的步不得启动：{held.Trace}");
            Assert(held.Busy, "汇合挂住期间会话不收尾（Busy=true）");
            held.Gate.TrySetResult();
            Assert(held.Trace == TrackFull && !held.Busy, $"放行后接着播完：{held.Trace}");

            // 轮末汇合：最后一个并行步的演出没演完 → 不收尾；演完才收尾
            var tail = new[] { frames[0], frames[1] };
            var endHeld = RunTrace(false, tail, 1);
            Assert(endHeld.Trace == "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,wait1" && endHeld.Busy,
                $"轮末：先汇合再收尾：{endHeld.Trace}");
            endHeld.Gate.TrySetResult();
            Assert(endHeld.Trace == "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,wait1,beat350" && !endHeld.Busy,
                $"轮末汇合放行后收尾（链消散 350）：{endHeld.Trace}");

            // 队列排干、轮未完（等输入）：先汇合再等输入；新帧到达后照常续播
            var idle = RunTraceWaitInput(frames);
            Assert(idle.Trace == "beat600,fx:Damage,wait0,beat900,fx:ValueFloat,fx:ValueFloat,wait1,wait2,beat900,fx:ValueFloat,wait3",
                $"等输入前先汇合（队列排干时最后一个并行步的演出已等完）：{idle.Trace}");
            Assert(idle.Busy, "等输入期间会话在途（Busy=true）");
            idle.FinishRound();
            Assert(idle.Trace == TrackFull && !idle.Busy, $"轮末通知后续播收尾：{idle.Trace}");
        }

        /// <summary>跑一段带轨迹的会话：预填全部帧后放行，同步播到底并返回轨迹（挂门版返回时停在挂点）。</summary>
        private static TraceRun RunTrace(bool replay, BattleFrame[] frames, int? holdWait)
        {
            var (playhead, clock) = NewHarness();
            var sink = new TraceSink();
            clock.OnDelay = ms => sink.Trace.Add("beat" + ms);
            var gate = new UniTaskCompletionSource[] { null };
            if (holdWait.HasValue)
                sink.OnWait = n =>
                {
                    if (n != holdWait.Value) return UniTask.CompletedTask;
                    gate[0] = new UniTaskCompletionSource();
                    return gate[0].Task;
                };
            if (replay)
            {
                clock.ReleaseLead();
                var film = new BattleFilm { Header = new BattleFilmHeader { MatchId = "pacing-trace" } };
                film.Frames.AddRange(frames);
                playhead.Load(film, sink);
            }
            else
            {
                playhead.SetLiveSink(sink);
                playhead.BeginRound();
                foreach (var f in frames) playhead.Enqueue(f);
                playhead.NotifyRoundEmpty();
                clock.ReleaseLead();
            }
            return new TraceRun(playhead, clock, sink, gate[0]);
        }

        /// <summary>等输入版：帧预填后不放轮末通知——播到队列排干停在等输入；FinishRound 再通知轮末续播到底。</summary>
        private static TraceRun RunTraceWaitInput(BattleFrame[] frames)
        {
            var (playhead, clock) = NewHarness();
            var sink = new TraceSink();
            clock.OnDelay = ms => sink.Trace.Add("beat" + ms);
            playhead.SetLiveSink(sink);
            playhead.BeginRound();
            foreach (var f in frames) playhead.Enqueue(f);
            clock.ReleaseLead();
            return new TraceRun(playhead, clock, sink, null);
        }

        private sealed class TraceRun
        {
            private readonly BattlePlayhead _playhead;
            private readonly Clock _clock;
            private readonly TraceSink _sink;
            public readonly UniTaskCompletionSource Gate;

            public TraceRun(BattlePlayhead playhead, Clock clock, TraceSink sink, UniTaskCompletionSource gate)
            {
                _playhead = playhead;
                _clock = clock;
                _sink = sink;
                Gate = gate;
            }

            public string Trace => string.Join(",", _sink.Trace);
            public bool Busy => _playhead.Busy;

            /// <summary>轮末通知 + 放行等输入 → 续播到底。</summary>
            public void FinishRound()
            {
                _playhead.NotifyRoundEmpty();
                for (int i = 0; i < _clock.Yields.Count; i++) _clock.Yields[i].TrySetResult();
            }
        }
    }
}
