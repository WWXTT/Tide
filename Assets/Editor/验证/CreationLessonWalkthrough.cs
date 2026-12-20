using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using CardCore;
using SynergyUI;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

namespace CardCore.Editor
{
    /// <summary>
    /// 教学四 Play 态走查驱动（2026-12-13 建）。CreationLessonVerifier 钉的是不依赖运行时界面的部分；本驱动在
    /// Play 态用真界面把整课走一遍，证据全在数据层（不靠截图）：
    /// ① 开课与续课：主菜单教学按钮开课 → 全屏解说步 → 点「确定」到步 1 → 点「退出教学」回主菜单（进度保留）→
    ///    再点教学按钮落在步 1；
    /// ② 逐步断言（每一步）：所在界面、覆盖层铺满屏幕、洞=目标外扩 12px（独立复算，与覆盖层同算法）、
    ///    压暗块数/拦射件/高亮框/确定钮的显隐符合步型、气泡在屏内且不压洞、步号条文案；
    /// ③ 拦截断言（射线取最上层命中）：解说步洞内命中=拦射件；操作步洞内能点到目标区；洞外取样点全部命中压暗
    ///    （全局层节点——右上角设置钮等——建在屏实例之外，单列不计）；气泡「确定」「退出教学」可达；
    /// ④ 操作步真点击（射线校验后派发 pointerClick）：原子库行→填槽；攻击/生命输入框；加槽钮；效果库行→填槽；
    ///    三次保存；预组「复制」→确认弹窗→副本载入；卡池搜索→「添加」；每步等判据达成后步进；
    /// ⑤ 产物：Effects.json / Cards.json / 卡组目录出现新效果 / 新卡 / 含新卡的卡组；存档 creation.step=3 且
    ///    creation 标记完成；开课前教学五未通关=下一课 graduation、教学按钮文案「基础教学五」，已通关=教学整体完成、
    ///    教学按钮隐藏。
    ///
    /// **会写真实数据**（效果库 / 卡表 / 卡组目录 / 教学存档）——跑前备份、跑完还原。
    /// 用法：进 Play 停在主菜单且下一课=creation → 菜单或 execute_code 调 <see cref="Start"/>，
    /// <see cref="Status"/> 读进度；报告落 Logs/CreationLessonWalk.txt。
    /// 屏幕坐标换算只覆盖「Overlay 画布 + 缩放=1」（其它模式拒绝启动，别拿错坐标下结论）；每步前等画布稳定
    ///（Settle）——后台 Play 帧率很高，按帧数等不够；走查期间 Game 视图被改尺寸会以「画布未稳定」中止。
    /// </summary>
    public static class CreationLessonWalkthrough
    {
        private const string ReportPath = "Logs/CreationLessonWalk.txt";
        private const float HolePad = 12f; // = CreationGuideOverlay.HolePad
        private const float FramePad = 6f; // = CreationGuideOverlay.FramePad
        private const float Eps = 1.01f;
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        // ======================================== 等待件 / 记分 ========================================

        private interface IWalkWait
        {
            bool Update(Walk w);
        }

        /// <summary>等 n 帧（EditorApplication.update 在 Play 态一帧内会 tick 多次——按 Time.frameCount 计）。</summary>
        private sealed class Frames : IWalkWait
        {
            private readonly int _n;
            private int _start = int.MinValue;

            public Frames(int n) { _n = n; }

            public bool Update(Walk w)
            {
                if (_start == int.MinValue) _start = Time.frameCount;
                return Time.frameCount - _start >= _n;
            }
        }

        /// <summary>等固定秒数（墙钟）——没有覆盖层可等的地方用（如结课后的主菜单）。</summary>
        private sealed class Seconds : IWalkWait
        {
            private readonly float _dur;
            private float _t0 = -1f;

            public Seconds(float dur) { _dur = dur; }

            public bool Update(Walk w)
            {
                if (_t0 < 0f) _t0 = Time.realtimeSinceStartup;
                return Time.realtimeSinceStartup - _t0 >= _dur;
            }
        }

        /// <summary>子流程（含跨帧等待的动作）入栈件。C# 迭代器不会自动展开嵌套枚举器——子流程的枚举器本身
        /// 不是 IWalkWait，直接强转会 InvalidCastException（2026-12-13 实测）；须由 Tick 压栈逐层推进。</summary>
        private sealed class Nested : IWalkWait
        {
            public readonly IEnumerator<IWalkWait> Inner;

            public Nested(IEnumerator<IWalkWait> inner) { Inner = inner; }

            public bool Update(Walk w) => true;
        }

        /// <summary>等画布稳定：屏幕尺寸回到启动时的值、覆盖层重新铺满屏幕，并保持 ≥80ms 且跨 ≥2 帧。
        /// 按帧数等不够——后台 Play 帧率很高，4 帧只有几十毫秒，布局 / 射线登记还没跟上；Game 视图被改尺寸时
        /// Screen 会瞬变，那几帧的射线换算全错。</summary>
        private sealed class Settle : IWalkWait
        {
            private float _t0 = -1f;
            private float _okSince = -1f;
            private int _okFrame = -1;

            public bool Update(Walk w)
            {
                if (_t0 < 0f) _t0 = Time.realtimeSinceStartup;
                bool ok = Screen.width == _w0 && Screen.height == _h0
                          && Near(ScreenRectOf(CurrentOverlay()), new Rect(0f, 0f, _w0, _h0));
                if (!ok)
                {
                    _okSince = -1f;
                    if (Time.realtimeSinceStartup - _t0 <= 6f) return false;
                    throw new WalkAbort("画布未稳定：屏幕 " + _w0 + "x" + _h0 + " → " + Screen.width + "x" + Screen.height
                                        + "｜" + NavState());
                }
                if (_okSince < 0f)
                {
                    _okSince = Time.realtimeSinceStartup;
                    _okFrame = Time.frameCount;
                }
                return Time.realtimeSinceStartup - _okSince >= 0.08f && Time.frameCount - _okFrame >= 2;
            }
        }

        /// <summary>等条件成立；超时抛 WalkAbort 中止走查（带上当前弹窗文案与 detail() 现场定位）。</summary>
        private sealed class Until : IWalkWait
        {
            private readonly Func<bool> _cond;
            private readonly float _timeout;
            private readonly string _what;
            private readonly Func<string> _detail;
            private float _t0 = -1f;

            public Until(Func<bool> cond, float timeout, string what, Func<string> detail = null)
            {
                _cond = cond;
                _timeout = timeout;
                _what = what;
                _detail = detail;
            }

            public bool Update(Walk w)
            {
                if (_cond()) return true;
                if (_t0 < 0f) _t0 = Time.realtimeSinceStartup;
                if (Time.realtimeSinceStartup - _t0 <= _timeout) return false;
                throw new WalkAbort("等待超时（" + _timeout.ToString("0") + "s）：" + _what
                                    + (_detail != null ? "｜现场 " + _detail() : "") + ActiveTips());
            }
        }

        private sealed class WalkAbort : Exception
        {
            public WalkAbort(string message) : base(message) { }
        }

        private sealed class Walk
        {
            public readonly List<string> Log = new List<string>();
            public int Pass;
            public int Fail;

            public void Ok(string what) { Pass++; Log.Add("[PASS] " + what); }
            public void Bad(string what) { Fail++; Log.Add("[FAIL] " + what); }
            public void Note(string s) { Log.Add("[INFO] " + s); }
            public void Check(bool cond, string what)
            {
                if (cond) Ok(what);
                else Bad(what);
            }
        }

        // ======================================== 入口 / 推进 ========================================

        private static readonly Stack<IEnumerator<IWalkWait>> _stack = new Stack<IEnumerator<IWalkWait>>();
        private static IWalkWait _pending;
        private static Walk _walk;
        private static string _headline = "（未跑）";
        private static bool _ticking;
        private static int _w0, _h0; // 启动时的屏幕尺寸（Settle 的稳定性基准）

        [MenuItem("Tools/验证/创作课（教学四）Play走查")]
        public static void RunFromMenu()
        {
            Debug.Log(Start());
        }

        /// <summary>启动走查（须在 Play 态、停在主菜单、下一课=creation）。返回启动结果说明。</summary>
        public static string Start()
        {
            if (_stack.Count > 0) return "走查已在进行——用 Status() 读进度";
            string pre = Preflight();
            if (pre != null) return "走查未启动：" + pre;
            _walk = new Walk();
            _headline = "走查进行中";
            _pending = null;
            _stack.Clear();
            _stack.Push(Run(_walk));
            if (!_ticking)
            {
                EditorApplication.update += Tick;
                _ticking = true;
            }
            return "走查已启动（约 1 分钟）——CreationLessonWalkthrough.Status() 读进度";
        }

        /// <summary>进度（最近 14 行 + 汇总行）。</summary>
        public static string Status()
        {
            var lines = new List<string>();
            if (_walk != null) lines.AddRange(_walk.Log.Skip(Math.Max(0, _walk.Log.Count - 14)));
            else lines.Add("（未跑）");
            lines.Add(_headline);
            return string.Join("\n", lines);
        }

        /// <summary>中止进行中的走查（不计为通过）。</summary>
        public static string Stop()
        {
            if (_stack.Count == 0) return "没有进行中的走查";
            Finish("人工中止");
            return _headline;
        }

        private static string Preflight()
        {
            if (!EditorApplication.isPlaying) return "需要先进入 Play 并停在主菜单";
            var mgr = UIBootstrap.ActiveManager;
            if (!(mgr?.Current is MainMenuScreen))
                return "需要停在主菜单（当前屏=" + (mgr?.Current == null ? "无" : mgr.Current.GetType().Name) + "）";
            var root = mgr.Current.Root;
            var canvas = root != null ? root.GetComponentInParent<Canvas>() : null;
            if (canvas == null || canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                return "画布不是 ScreenSpaceOverlay——本驱动的屏幕坐标换算不覆盖其它模式";
            _w0 = Screen.width;
            _h0 = Screen.height;
            if (!Near(ScreenRectOf(root), new Rect(0f, 0f, _w0, _h0)))
                return "主界面根矩形 " + F(ScreenRectOf(root)) + " ≠ 屏幕 " + _w0 + "x" + _h0 + "（画布缩放≠1）——本驱动的屏幕坐标换算只覆盖缩放=1";
            var p = TutorialProgressManager.Instance;
            if (p.NextTutorialId != TutorialProgressManager.CreationLessonId)
                return "下一课不是教学四（NextTutorialId=" + p.NextTutorialId + "）——存档需为「前三课已完成（basics/effect_category/conditional_branching）、creation 未完成」";
            if (TutorialCreationFlow.SessionActive) return "教学四会话已在役——先退出教学";
            return null;
        }

        private static void Tick()
        {
            if (_stack.Count == 0)
            {
                EditorApplication.update -= Tick;
                _ticking = false;
                return;
            }
            try
            {
                if (!EditorApplication.isPlaying)
                {
                    Finish("Play 模式已退出——走查中断");
                    return;
                }
                if (_pending != null)
                {
                    if (!_pending.Update(_walk)) return;
                    _pending = null;
                }
                for (int guard = 0; guard < 500; guard++)
                {
                    var top = _stack.Peek();
                    if (!top.MoveNext())
                    {
                        _stack.Pop();
                        if (_stack.Count == 0)
                        {
                            Finish(null);
                            return;
                        }
                        continue;
                    }
                    _pending = top.Current;
                    if (_pending is Nested sub)
                    {
                        _pending = null;
                        _stack.Push(sub.Inner);
                        continue;
                    }
                    if (_pending != null && !_pending.Update(_walk)) return;
                    _pending = null;
                }
                Finish("单帧推进 500 次后仍有零等待项——走查逻辑有环");
            }
            catch (WalkAbort ex)
            {
                _walk.Bad(ex.Message);
                Finish("走查中止：" + ex.Message);
            }
            catch (Exception ex)
            {
                _walk.Bad("驱动异常：" + ex.GetType().Name + ": " + ex.Message + StackLines(ex, 10));
                Finish("走查异常中止");
            }
        }

        private static void Finish(string error)
        {
            _stack.Clear();
            _pending = null;
            EditorApplication.update -= Tick;
            _ticking = false;
            if (_walk == null) return;
            if (error != null) _walk.Note(error);
            _headline = _walk.Fail == 0 && error == null
                ? $"CreationLessonWalkthrough 全过（{_walk.Pass} 项断言）"
                : $"CreationLessonWalkthrough 未通过（失败 {_walk.Fail} / {_walk.Pass + _walk.Fail} 项）";
            var sb = new StringBuilder();
            sb.Append("==== 教学四 Play 走查 ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(" ====\n");
            foreach (var l in _walk.Log) sb.Append(l).Append('\n');
            sb.Append(_headline).Append('\n');
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
                File.WriteAllText(ReportPath, sb.ToString());
            }
            catch
            {
                // 报告落盘失败不影响结论（Console 仍有全文）
            }
            Debug.Log(sb.ToString());
        }

        // ======================================== 走查主体 ========================================

        private static IEnumerator<IWalkWait> Run(Walk w)
        {
            var mgr = UIBootstrap.ActiveManager;
            var p = TutorialProgressManager.Instance;
            bool gauntletDoneBefore = p.CompletedTutorials.Contains(TutorialProgressManager.GraduationId); // 结课预期按开课前的存档分叉

            // ======== A. 开课 / 全屏解说步 ========
            w.Note("A. 主菜单教学按钮开课");
            // 主菜单进场过渡期间按钮还没进射线（实测进 Play 后约 20 秒内点不到）——等到真能点到再发
            yield return new Until(() => mgr.Current is MainMenuScreen && Reachable(FindDeep(mgr.Current.Root, "btn-teaching")),
                30, "主菜单教学按钮可点（进场过渡结束）", NavState);
            ClickNode(FindDeep(mgr.Current.Root, "btn-teaching"), w, "A1 点击主菜单教学按钮", true);
            yield return new Settle();
            w.Check(mgr.Current is EffectComposerScreen && TutorialCreationFlow.SessionActive
                    && TutorialCreationFlow.StageIndex == 0 && TutorialCreationFlow.StepIndex == 0, "A2 开课落到效果合成器 段0 步0（" + NavState() + "）");
            if (!TutorialCreationFlow.SessionActive) throw new WalkAbort("开课失败——会话未开：" + NavState());
            w.Check(NavDepth() == 2, "A2b 导航栈深度=2（主菜单留在栈底——「返回」/「退出教学」才弹得回去；实测深度 " + NavDepth() + "）");
            w.Check(p.Creation != null && p.Creation.step == 0,
                "A3 开课建档 creation.step=0（基线=" + (p.Creation?.baselineEffects?.Count ?? -1) + " 效果 / "
                + (p.Creation?.baselineCards?.Count ?? -1) + " 卡）");
            VerifyStep(w, "A 段0步0·全屏解说");
            w.Check(p.Creation != null && p.Creation.guideStep == 0, "A4 首次落点 guideStep=0");

            // ======== B. 退出教学 → 重进续课 ========
            w.Note("B. 退出教学 → 重进续课");
            ClickNode(FindDeep(CurrentOverlay(), "btn-ok"), w, "B1 全屏解说步点「确定」", true);
            yield return new Settle();
            w.Check(TutorialCreationFlow.StageIndex == 0 && TutorialCreationFlow.StepIndex == 1, "B2 确定后到段0 步1");
            VerifyStep(w, "B 段0步1·重进前");
            ClickNode(FindDeep(CurrentOverlay(), "btn-exit"), w, "B3 点「退出教学」", true);
            yield return new Until(() => !TutorialCreationFlow.SessionActive && !CreationGuide.Active && mgr.Current is MainMenuScreen,
                8, "B4 退出教学后回主菜单", NavState);
            w.Check(!TutorialCreationFlow.SessionActive && !CreationGuide.Active && mgr.Current is MainMenuScreen,
                "B4 退出教学：会话结束、回主菜单（" + NavState() + "）");
            w.Check(p.Creation != null && p.Creation.step == 0 && p.Creation.guideStep == 1, "B5 退出后进度保留：step=0 guideStep=1");
            yield return new Until(() => mgr.Current is MainMenuScreen && Reachable(FindDeep(mgr.Current.Root, "btn-teaching")),
                15, "退出后主菜单教学按钮再次可点", NavState);
            ClickNode(FindDeep(mgr.Current.Root, "btn-teaching"), w, "B6 再点主菜单教学按钮", true);
            yield return new Settle();
            if (!TutorialCreationFlow.SessionActive) throw new WalkAbort("重进开课失败——会话未开：" + NavState());
            w.Check(TutorialCreationFlow.SessionActive && TutorialCreationFlow.StageIndex == 0 && TutorialCreationFlow.StepIndex == 1,
                "B7 重进落在段0 步1（接着读）（" + NavState() + "）");

            // ======== C. 逐步走查 ========
            w.Note("C. 逐步走查（步号 界面 n/m 步型｜几何/显隐/拦截断言）");
            int visited = 2; // 段0步0 在 A 段验过；段0步1 在 B 段（重进前 + 重进后）验过
            int lastSi = 0, lastPi = 1; // B7 落点（步骤机现状）
            while (TutorialCreationFlow.SessionActive && visited < 80)
            {
                int si = TutorialCreationFlow.StageIndex, pi = TutorialCreationFlow.StepIndex;
                var step = TutorialCreationFlow.Current;
                var stage = TutorialCreationFlow.CurrentStage;
                if (step == null || stage == null)
                {
                    w.Bad($"段{si}步{pi}：步骤机当前步为空");
                    break;
                }
                string tag = $"段{si}步{pi}·{stage.name} {pi + 1}/{stage.steps.Count}·{step.type}";
                yield return new Settle(); // 界面切换 / 行铺设 / 布局稳定
                if (si != lastSi || pi != lastPi) visited++;
                lastSi = si;
                lastPi = pi;
                VerifyStep(w, tag);
                if (pi == 0)
                    w.Check(NavDepth() == 2, tag + "｜段首：导航栈深度仍=2（段间 Replace 不动深度；实测 " + NavDepth() + "）");
                if (TutorialCreationFlow.StageIndex != si || TutorialCreationFlow.StepIndex != pi || !TutorialCreationFlow.SessionActive)
                {
                    w.Note(tag + "：判据进屏即成立，自动跳过");
                    continue;
                }

                if (step.type == "intro")
                {
                    ClickNode(FindDeep(CurrentOverlay(), "btn-ok"), w, tag + "｜点「确定」", true);
                }
                else
                {
                    switch (step.until)
                    {
                        case "effect.atomFilled":
                            DoFillAtom(w, tag);
                            yield return new Until(() => IntOf(UIBootstrap.ActiveManager.Current, "GuideTrunkAtomCount") > 0, 5,
                                tag + "｜判据 effect.atomFilled（原子落槽）");
                            yield return new Until(() => IsActive(FindDeep(UIBootstrap.ActiveManager.Current.Root, "btn-save")), 4,
                                tag + "｜点「回复生命」后保存钮出现");
                            w.Ok(tag + "｜点「回复生命」后效果合规——保存钮出现");
                            break;
                        case "card.statsFilled":
                            DoFillStats(w, tag);
                            break;
                        case "card.slotAdded":
                            DoAddSlot(w, tag);
                            break;
                        case "card.effectAttached":
                            DoAttachEffect(w, tag);
                            break;
                        case "effect.saved":
                        case "card.saved":
                        case "deck.saved":
                            DoSave(w, tag, stage.screen);
                            break;
                        case "deck.copied":
                            yield return new Nested(DoCopyDeck(w, tag));
                            break;
                        case "deck.hasNewCard":
                            yield return new Nested(DoAddCardToDeck(w, tag));
                            break;
                        default:
                            w.Bad(tag + "：未知判据 " + step.until);
                            break;
                    }
                }

                yield return new Until(
                    () => TutorialCreationFlow.StageIndex != si || TutorialCreationFlow.StepIndex != pi || !TutorialCreationFlow.SessionActive,
                    10, tag + "｜判据 " + (step.until ?? "确定") + " 达成后步进");
                if (step.type == "do") CheckArtifacts(w, step.until);
            }
            w.Check(!TutorialCreationFlow.SessionActive, "C0 整课走完（会话已收尾）");
            int totalSteps = TutorialCreationFlow.GuideSpec?.stages?.Sum(s => s.steps?.Count ?? 0) ?? 0;
            w.Check(visited == totalSteps, "C0 步骤覆盖 " + visited + "/" + totalSteps + "（每步都验过几何与拦截）");

            // ======== D. 结课 ========
            w.Note("D. 结课");
            yield return new Until(() => !TutorialCreationFlow.SessionActive && !CreationGuide.Active && mgr.Current is MainMenuScreen,
                8, "结课回主菜单", NavState);
            yield return new Seconds(0.3f); // 主菜单没有覆盖层——不能用 Settle；给主菜单重进一点时间
            w.Check(!TutorialCreationFlow.SessionActive && !CreationGuide.Active && mgr.Current is MainMenuScreen,
                "D1 结课回主菜单、会话结束（" + NavState() + "）");
            w.Check(NavDepth() == 1, "D1b 结课后导航栈深度=1（教学四进屏压的那一层已弹出；实测 " + NavDepth() + "）");
            var c = p.Creation;
            w.Check(c != null && c.step == 3 && p.CompletedTutorials.Contains(TutorialProgressManager.CreationLessonId),
                "D2 存档：creation.step=3 且 creation 标记完成");
            var teaching = FindDeep(mgr.Current.Root, "btn-teaching");
            var label = teaching != null ? FindDeep(teaching, "label")?.GetComponent<TMP_Text>() : null;
            if (gauntletDoneBefore)
            {
                // 旧档（连战已完成）补完教学四=教学整体完成：教学按钮隐藏、无下一课
                w.Check(p.CurrentTutorial == null && p.IsTutorialDone && p.NextTutorialId == null,
                    "D3 开课前教学五已通关：教学四完成=教学整体完成（NextTutorialId=null）");
                w.Check(teaching != null && !teaching.gameObject.activeSelf, "D4 教学整体完成：主菜单教学按钮隐藏");
            }
            else
            {
                w.Check(p.CurrentTutorial == null && p.NextTutorialId == TutorialProgressManager.GraduationId && !p.IsTutorialDone,
                    "D3 下一课=教学五（graduation），教学整体未完成");
                w.Check(teaching != null && teaching.gameObject.activeSelf && label != null && label.text == "基础教学五",
                    "D4 主菜单教学按钮显示且文案=基础教学五（实际=" + (label == null ? "（缺节点）" : label.text) + "）");
            }
            if (c != null)
                w.Note("产物：效果 " + c.effectId + "「" + NewEffectName() + "」｜卡 " + c.cardId + "「" + NewCardName() + "」｜卡组「"
                       + c.deckName + "」");
        }

        // ======================================== 逐步断言 ========================================

        /// <summary>当前步的几何 / 显隐 / 拦截断言。洞矩形由四块压暗反推，期望值按 CreationGuideOverlay.ComputeHole
        /// 同算法独立复算（滚动视口 / 遮罩祖先求交 → 钳屏 → 外扩）。</summary>
        private static void VerifyStep(Walk w, string tag)
        {
            var mgr = UIBootstrap.ActiveManager;
            var cur = mgr.Current;
            var stage = TutorialCreationFlow.CurrentStage;
            var step = TutorialCreationFlow.Current;
            if (stage == null || step == null)
            {
                w.Bad(tag + "｜步骤机当前步为空（" + NavState() + "）");
                return;
            }
            int si = TutorialCreationFlow.StageIndex, pi = TutorialCreationFlow.StepIndex;
            Type expect = stage.screen == "effect" ? typeof(EffectComposerScreen)
                : stage.screen == "card" ? typeof(CardComposerScreen) : typeof(DeckBuilderScreen);
            w.Check(cur != null && cur.GetType() == expect, tag + "｜所在界面=" + expect.Name);
            var root = cur != null ? cur.Root : null;
            var overlay = root != null ? FindDeep(root, "guide-overlay") as RectTransform : null;
            if (overlay == null)
            {
                w.Bad(tag + "｜界面根下没有聚光灯覆盖层");
                return;
            }
            // 覆盖层之后界面自己还会往根下挂节点（效果合成器懒建的红框、确认弹窗等）——它们本就该在覆盖层之上，
            // 不算违规；「洞外全部拦住」由下面的射线取样断言把关。这里只留痕，方便事后核对谁在覆盖层之上
            var later = new StringBuilder();
            for (int i = overlay.GetSiblingIndex() + 1; i < root.childCount; i++)
            {
                var s = root.GetChild(i);
                later.Append(s.name).Append(s.gameObject.activeSelf ? "" : "[off]").Append(' ');
            }
            if (later.Length > 0) w.Note(tag + "｜覆盖层之上界面自己挂的根下节点：" + later);

            var overlayComp = overlay.GetComponent<CreationGuideOverlay>();
            string[] dimNames = { "dim-top", "dim-bottom", "dim-left", "dim-right" };
            var dims = new RectTransform[4];
            for (int i = 0; i < 4; i++) dims[i] = FindDeep(overlay, dimNames[i]) as RectTransform;
            var holeBlock = FindDeep(overlay, "hole-block") as RectTransform;
            var frame = FindDeep(overlay, "frame") as RectTransform;
            var bubble = FindDeep(overlay, "bubble") as RectTransform;
            var ok = FindDeep(overlay, "btn-ok") as RectTransform;
            var exit = FindDeep(overlay, "btn-exit") as RectTransform;
            var label = FindDeep(overlay, "lbl-step")?.GetComponent<TMP_Text>();

            bool intro = step.type == "intro";
            bool hasTarget = !string.IsNullOrEmpty(step.target);
            RectTransform target = !hasTarget ? null
                : step.target.StartsWith("@", StringComparison.Ordinal)
                    ? MemberOf(overlayComp, "_targetNode") as RectTransform
                    : ResolveByPath(root, step.target);
            bool fallback = MemberOf(overlayComp, "_inFallback") is bool fb && fb;
            Rect area = ScreenRectOf(overlay);
            w.Check(Near(area, new Rect(0, 0, Screen.width, Screen.height)), tag + "｜覆盖层铺满屏幕 " + F(area));

            int n = 0;
            foreach (var d in dims) if (IsActive(d)) n++;
            Rect? spot = n == 4
                ? Rect.MinMaxRect(ScreenRectOf(dims[2]).xMax, ScreenRectOf(dims[1]).yMax, ScreenRectOf(dims[3]).xMin, ScreenRectOf(dims[0]).yMin)
                : n == 1 ? (Rect?)ScreenRectOf(dims[0]) : null;
            Rect full = ScreenRectOf(dims[0]);
            w.Note(tag + "｜屏幕 " + Screen.width + "x" + Screen.height + "｜目标=" + (step.target ?? "全屏") + (target != null ? "→" + target.name : "")
                   + " 压暗块=" + n + (spot.HasValue ? " 洞=" + F(spot.Value) : "") + " 气泡=" + F(ScreenRectOf(bubble))
                   + (fallback ? "（回落）" : ""));

            bool spotlighted = hasTarget && target != null && target.gameObject.activeInHierarchy && !fallback;
            if (!hasTarget)
            {
                w.Check(n == 1 && Near(full, area), tag + "｜无目标解说步=整屏压暗（单块铺满，后面界面点不动）");
                w.Check(!IsActive(holeBlock) && !IsActive(frame), tag + "｜无目标步：拦射件与高亮框隐藏");
                Rect b = ScreenRectOf(bubble);
                w.Check(Mathf.Abs(b.center.x - area.center.x) < Eps && Mathf.Abs(b.center.y - area.center.y) < Eps,
                    tag + "｜气泡屏幕居中 " + F(b));
            }
            else if (spotlighted)
            {
                Rect expectHole = ExpectedHole(target, root, area);
                w.Check(n == 4 && spot.HasValue && Near(spot.Value, expectHole),
                    tag + "｜洞=目标外扩 " + HolePad + "px 期望 " + F(expectHole) + " 实际 " + (spot.HasValue ? F(spot.Value) : "压暗块=" + n));
                Rect fr = ScreenRectOf(frame);
                Rect expectFrame = Intersect(Expand(spot ?? Rect.zero, FramePad), area);
                w.Check(IsActive(frame) && Near(fr, expectFrame) && Inside(fr, area),
                    tag + "｜高亮框=洞外扩 " + FramePad + "px 且钳在屏内 " + F(fr));
                w.Check(IsActive(holeBlock) == intro, tag + "｜拦射件" + (intro ? "盖住洞（只看不许点）" : "关闭（洞内可操作）"));
                Rect b = ScreenRectOf(bubble);
                w.Check(Inside(b, area), tag + "｜气泡整块在屏内 " + F(b));
                w.Check(spot.HasValue && !b.Overlaps(Shrink(spot.Value, 0.5f)), tag + "｜气泡不压洞");

                // 洞内射线
                Vector2 center = ScreenRectOf(target).center;
                var top = TopHit(center, out string topName);
                if (intro)
                    w.Check(top != null && top.name == "hole-block", tag + "｜解说步：洞内点击被拦射件截住（最上层=" + topName + "）");
                else
                    w.Check(top != null && top.name != "hole-block" && !IsDim(top, overlay),
                        tag + "｜操作步：洞内能命中目标区（最上层=" + topName + "）");
            }
            else
            {
                w.Check(n == 0, tag + "｜回落 / 目标不可见：不压暗不拦截（压暗块=" + n + "）");
                w.Check(!IsActive(holeBlock), tag + "｜回落期拦射件关闭");
            }

            w.Check(ok != null && ok.gameObject.activeInHierarchy == intro, tag + "｜确定钮" + (intro ? "显示" : "隐藏（做到才前进）"));
            w.Check(label != null && label.text == $"{stage.name} {pi + 1}/{stage.steps.Count}",
                tag + "｜步号条=\"" + (label == null ? "（缺节点）" : label.text) + "\"");

            // 洞外取样：凡不在洞 / 气泡 / 退出钮 / 步号条上的点，最上层命中必须是压暗块
            if (n > 0)
            {
                Rect free = spotlighted ? Expand(spot.Value, 2f) : new Rect(float.MaxValue, float.MaxValue, 0, 0);
                Rect bubbleRect = Expand(ScreenRectOf(bubble), 2f);
                Rect exitRect = Expand(ScreenRectOf(exit), 4f);
                Rect labelRect = Expand(ScreenRectOf(FindDeep(overlay, "lbl-step") as RectTransform), 4f);
                int samples = 0, leaks = 0, globalLayer = 0;
                string first = "";
                for (float x = area.xMin + 60; x < area.xMax; x += 120)
                    for (float y = area.yMin + 60; y < area.yMax; y += 120)
                    {
                        Vector2 sp = new Vector2(x, y);
                        if (free.Contains(sp) || bubbleRect.Contains(sp) || exitRect.Contains(sp) || labelRect.Contains(sp)) continue;
                        var hit = TopHit(sp, out string hitName);
                        // 全局层节点（右上角设置钮等， UIManager.Settings——建在屏实例之外、随切屏置顶）不归聚光灯管辖：单列不计漏点
                        if (hit != null && !hit.transform.IsChildOf(root))
                        {
                            globalLayer++;
                            continue;
                        }
                        samples++;
                        if (IsDim(hit, overlay)) continue;
                        leaks++;
                        if (first.Length == 0) first = "首漏点(" + x.ToString("F0") + "," + y.ToString("F0") + ")→" + hitName;
                    }
                w.Check(samples > 0 && leaks == 0, tag + "｜洞外取样 " + samples + " 点全部命中压暗（漏点 " + leaks
                                                           + (first.Length > 0 ? " " + first : "")
                                                           + (globalLayer > 0 ? "；另 " + globalLayer + " 点落在全局层不计" : "") + "）");
            }

            // 气泡确定 / 退出教学：任何时候射线可达
            ClickNode(exit, w, tag + "｜「退出教学」钮射线可达（不派发）", true, 0.5f, false);
            if (intro)
                w.Check(IsActive(ok) && Reachable(ok), tag + "｜「确定」钮射线可达");
        }

        private static bool Reachable(RectTransform node)
        {
            var top = TopHit(ScreenRectOf(node).center, out _);
            if (top == null) return false;
            var handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(top);
            return handler != null && handler.transform.IsChildOf(node);
        }

        // ======================================== 操作步动作 ========================================

        /// <summary>原子库点「为{target}回复{value}点生命」行——默认参数即合规可保存的效果。</summary>
        private static bool DoFillAtom(Walk w, string tag)
        {
            var content = ResolveByPath(UIBootstrap.ActiveManager.Current.Root, "right/list-library/content");
            RectTransform row = null;
            for (int i = 0; content != null && i < content.childCount; i++)
            {
                var r = content.GetChild(i) as RectTransform;
                if (r == null || !r.gameObject.activeInHierarchy || r.GetComponent<Button>() == null) continue;
                var desc = FindDeep(r, "desc")?.GetComponent<TMP_Text>();
                if (desc != null && desc.text.StartsWith("为{target}回复", StringComparison.Ordinal))
                {
                    row = r;
                    break;
                }
            }
            return ClickNode(row, w, tag + "｜点原子库行「回复生命」", true, 0.3f);
        }

        /// <summary>攻击 / 生命各点一下再录成 2 / 3（TMP_InputField.text 赋值走 onValueChanged——与 BindIntInput 的监听同链）。</summary>
        private static void DoFillStats(Walk w, string tag)
        {
            var screen = UIBootstrap.ActiveManager.Current as CardComposerScreen;
            w.Check(!(Call(screen, "GuideStatsFilled") as bool? ?? true), tag + "｜默认 0/0 时判据 card.statsFilled 不成立（步不会被瞬间跳过）");
            if (screen == null)
            {
                w.Bad(tag + "｜当前界面不是卡牌编辑器——身材输入步无法操作");
                return;
            }
            var attr = ResolveByPath(screen.Root, "CardPreView/fields/attribute");
            var attack = FindDeep(attr, "attack")?.GetComponent<TMP_InputField>();
            var life = FindDeep(attr, "life")?.GetComponent<TMP_InputField>();
            if (attack == null || life == null)
            {
                w.Bad(tag + "｜找不到攻击 / 生命输入框");
                return;
            }
            ClickNode(attack.transform as RectTransform, w, tag + "｜点攻击输入框", true);
            attack.text = "2";
            ClickNode(life.transform as RectTransform, w, tag + "｜点生命输入框", true);
            life.text = "3";
            w.Check(Call(screen, "GuideStatsFilled") as bool? ?? false, tag + "｜填 2 / 3 后判据 card.statsFilled 成立");
        }

        /// <summary>@slotAdd：点覆盖层解析到的加槽钮（覆盖层按玩家效果的主动 / 自动形态取 addeffect / addpassives）。</summary>
        private static void DoAddSlot(Walk w, string tag)
        {
            var overlay = CurrentOverlay();
            var target = MemberOf(overlay.GetComponent<CreationGuideOverlay>(), "_targetNode") as RectTransform;
            w.Check(target != null && (target.name == "addeffect" || target.name == "addpassives"),
                tag + "｜@slotAdd 解析到「" + (target == null ? "空" : target.name) + "」（主动=addeffect / 自动=addpassives）");
            ClickNode(target, w, tag + "｜点「添加效果」钮", true);
        }

        /// <summary>效果库里点新效果那一行（按名字精确匹配；点行左侧 20% 避开行尾「编辑」钮）。</summary>
        private static void DoAttachEffect(Walk w, string tag)
        {
            string name = NewEffectName();
            if (name == null)
            {
                w.Bad(tag + "｜查不到新效果名（TutorialCreationFlow.NewEffectIds 为空或库里查无）");
                return;
            }
            var panel = FindDeep(UIBootstrap.ActiveManager.Current.Root, "right-panel");
            RectTransform row = null;
            if (panel != null)
                foreach (var t in panel.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (!t.gameObject.activeInHierarchy || t.name != "name" || t.text != name) continue;
                    var r = t.transform.parent as RectTransform;
                    if (r != null && r.GetComponent<Button>() != null)
                    {
                        row = r;
                        break;
                    }
                }
            ClickNode(row, w, tag + "｜点效果库行「" + name + "」", true, 0.2f);
        }

        private static void DoSave(Walk w, string tag, string screen)
        {
            string path = screen == "card" ? "form-panel/btn-save" : screen == "deck" ? "deck-panel/btn-save" : "btn-save";
            ClickNode(ResolveByPath(UIBootstrap.ActiveManager.Current.Root, path), w, tag + "｜点「保存」", true);
        }

        /// <summary>预组「复制」→ 确认弹窗「复制」→ 副本落盘并载入。</summary>
        private static IEnumerator<IWalkWait> DoCopyDeck(Walk w, string tag)
        {
            var screen = UIBootstrap.ActiveManager.Current as DeckBuilderScreen;
            w.Check(!(Call(screen, "GuidePlayerDeckLoaded") as bool? ?? true), tag + "｜未复制时判据 deck.copied 不成立");
            ClickNode(FindDeep(FindDeep(UIBootstrap.ActiveManager.Current.Root, "list-decks"), "btn-copy"), w, tag + "｜点预组的「复制」", true);
            yield return new Until(() => FindTip("复制预组") != null, 6, tag + "｜复制确认弹窗出现");
            yield return new Settle(); // 弹窗图形登记进射线（等它真渲染过）
            ClickNode(FindDeep(FindTip("复制预组"), "btn-ok"), w, tag + "｜确认弹窗点「复制」（界面弹窗须盖在聚光灯之上可点）", true);
            yield return new Until(() => Call(screen, "GuidePlayerDeckLoaded") as bool? ?? false, 8, tag + "｜判据 deck.copied 成立（副本已落盘并载入）");
        }

        /// <summary>卡池搜索框录新卡名 → 点该行「添加」。</summary>
        private static IEnumerator<IWalkWait> DoAddCardToDeck(Walk w, string tag)
        {
            var screen = UIBootstrap.ActiveManager.Current as DeckBuilderScreen;
            var ids = TutorialCreationFlow.QualifyingCardIds;
            w.Check(!(Call(screen, "GuideDeckHasAnyCard", ids) as bool? ?? true), tag + "｜添加前判据 deck.hasNewCard 不成立");
            string name = NewCardName();
            var root = UIBootstrap.ActiveManager.Current.Root;
            var search = FindDeep(FindDeep(root, "catalog-panel"), "field-search")?.GetComponent<TMP_InputField>();
            if (search == null || name == null)
            {
                w.Bad(tag + "｜找不到卡池搜索框或新卡名（name=" + name + "）");
                yield break;
            }
            ClickNode(search.transform as RectTransform, w, tag + "｜点卡池搜索框", true);
            search.text = name;
            yield return new Until(() => CatalogRowOf(name) != null, 6, tag + "｜搜索「" + name + "」后卡池出现该卡行");
            yield return new Settle(); // 列表重铺
            RectTransform add = null;
            var row = CatalogRowOf(name);
            if (row != null) add = FindDeep(row, "btn-add") as RectTransform;
            ClickNode(add, w, tag + "｜点新卡「" + name + "」行的「添加」", true);
            yield return new Until(() => Call(screen, "GuideDeckHasAnyCard", ids) as bool? ?? false, 8, tag + "｜判据 deck.hasNewCard 成立");
        }

        private static void CheckArtifacts(Walk w, string until)
        {
            var c = TutorialProgressManager.Instance.Creation;
            switch (until)
            {
                case "effect.saved":
                    w.Check(c != null && c.effectId != null && TutorialCreationFlow.CurrentStep() >= 1
                            && ReadCardData("Effects.json")?.Contains(c.effectId) == true,
                        "产物①：Effects.json 含新效果 " + c?.effectId + "（宏检查点=1）");
                    break;
                case "card.saved":
                    w.Check(c != null && c.cardId != null && TutorialCreationFlow.CurrentStep() >= 2
                            && ReadCardData("Cards.json")?.Contains(c.cardId) == true,
                        "产物②：Cards.json 含新卡 " + c?.cardId + "（宏检查点=2）");
                    break;
                case "deck.saved":
                    string deckText = c != null && c.deckName != null ? ReadCardData(DeckFileOf(c.deckName)) : null;
                    w.Check(c != null && c.deckName != null && TutorialCreationFlow.CurrentStep() >= 3 && c.cardId != null
                            && deckText != null && deckText.Contains(c.cardId),
                        "产物③：卡组「" + c?.deckName + "」已落盘且含新卡（宏检查点=3）");
                    break;
            }
        }

        // ======================================== 点击 / 射线 ========================================

        /// <summary>在 node 矩形内（横向 fx 比例处、纵向居中）发一次指针点击：射线取最上层命中，校验其点击处理者
        /// 属于 node（exactHandler=true 还要求处理者就是 node 本身——防点进行内的子钮），校验通过才派发 pointerClick。
        /// dispatch=false 只校验可达性不派发。</summary>
        private static bool ClickNode(RectTransform node, Walk w, string what, bool exactHandler, float fx = 0.5f, bool dispatch = true)
        {
            if (node == null || !node.gameObject.activeInHierarchy)
            {
                if (dispatch) w.Bad(what + "——节点缺失或不可见");
                return false;
            }
            Rect r = ScreenRectOf(node);
            if (r.width < 1f || r.height < 1f)
            {
                if (dispatch) w.Bad(what + "——节点矩形为空 " + F(r));
                return false;
            }
            Vector2 sp = new Vector2(Mathf.Lerp(r.xMin, r.xMax, fx), r.center.y);
            var top = TopHit(sp, out string topName);
            var handler = top != null ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) : null;
            bool okHit = handler != null && (exactHandler ? handler.gameObject == node.gameObject : handler.transform.IsChildOf(node));
            if (!dispatch)
            {
                w.Check(okHit, what + "（点击点 " + sp.x.ToString("F0") + "," + sp.y.ToString("F0") + " 最上层=" + topName
                                + " 处理者=" + (handler == null ? "无" : handler.name) + "）");
                return okHit;
            }
            if (okHit)
            {
                var ed = new PointerEventData(EventSystem.current) { position = sp, button = PointerEventData.InputButton.Left };
                ExecuteEvents.Execute(handler, ed, (IPointerClickHandler h, BaseEventData d) => h.OnPointerClick((PointerEventData)d));
            }
            w.Check(okHit, what + "（点击点 " + sp.x.ToString("F0") + "," + sp.y.ToString("F0") + " 最上层=" + topName
                            + " 处理者=" + (handler == null ? "无" : handler.name) + "）");
            return okHit;
        }

        private static GameObject TopHit(Vector2 sp, out string topName)
        {
            var es = EventSystem.current;
            var ed = new PointerEventData(es) { position = sp, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            es.RaycastAll(ed, hits);
            var top = hits.Count > 0 ? hits[0].gameObject : null;
            topName = top != null ? top.name : "（无命中）";
            return top;
        }

        private static bool IsDim(GameObject go, RectTransform overlay)
            => go != null && go.transform.IsChildOf(overlay) && go.name.StartsWith("dim-", StringComparison.Ordinal);

        /// <summary>界面自己的提示弹窗（不在聚光灯覆盖层内）：msg 含指定文本的激活弹窗根。弹窗实例名固定为
        /// tip-prompt（TipPromptHost.ShowAsync 命名，挂在屏根下、建在覆盖层之后）——按名字找，别一路走到屏根
        /// （屏根下深找 btn-ok 会先命中聚光灯气泡里那个）。</summary>
        private static RectTransform FindTip(string contains)
        {
            RectTransform overlay = CurrentOverlay();
            foreach (var t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude))
            {
                if (t.name != "msg" || !t.text.Contains(contains)) continue;
                if (overlay != null && t.transform.IsChildOf(overlay)) continue;
                for (var node = t.transform; node != null; node = node.parent)
                    if (node.name == "tip-prompt")
                        return node as RectTransform;
            }
            return null;
        }

        private static string ActiveTips()
        {
            var sb = new StringBuilder();
            RectTransform overlay = CurrentOverlay();
            foreach (var t in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Exclude))
            {
                if (t.name != "msg") continue;
                if (overlay != null && t.transform.IsChildOf(overlay)) continue;
                sb.Append("｜弹窗：").Append(t.text.Replace("\n", " "));
            }
            return sb.ToString();
        }

        /// <summary>导航现场（等待超时定位用）：当前屏 / 会话 / 步骤机落点。</summary>
        private static string NavState()
        {
            var mgr = UIBootstrap.ActiveManager;
            var cur = mgr != null ? mgr.Current : null;
            return "cur=" + (cur == null ? "null" : cur.GetType().Name)
                   + " session=" + TutorialCreationFlow.SessionActive + " guide=" + CreationGuide.Active
                   + " 段" + TutorialCreationFlow.StageIndex + "步" + TutorialCreationFlow.StepIndex;
        }

        // ======================================== 几何 ========================================

        private static readonly Vector3[] _corners = new Vector3[4];

        /// <summary>屏幕矩形（Overlay 画布：世界角点即屏幕点）。</summary>
        private static Rect ScreenRectOf(RectTransform t)
        {
            if (t == null) return Rect.zero;
            t.GetWorldCorners(_corners);
            Vector2 a = _corners[0];
            Vector2 b = _corners[2];
            return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
        }

        /// <summary>独立复算洞矩形（CreationGuideOverlay.ComputeHole 同算法）。</summary>
        private static Rect ExpectedHole(RectTransform target, RectTransform screenRoot, Rect area)
        {
            Rect rect = ScreenRectOf(target);
            var scroll = target.GetComponent<ScrollRect>();
            if (scroll != null && scroll.viewport != null) rect = Intersect(rect, ScreenRectOf(scroll.viewport));
            for (var t = target.parent as RectTransform; t != null; t = t.parent as RectTransform)
            {
                if (t.GetComponent<RectMask2D>() != null || t.GetComponent<Mask>() != null) rect = Intersect(rect, ScreenRectOf(t));
                if (t == screenRoot) break;
            }
            return Intersect(Expand(Intersect(rect, area), HolePad), area);
        }

        private static Rect Expand(Rect r, float pad) => Rect.MinMaxRect(r.xMin - pad, r.yMin - pad, r.xMax + pad, r.yMax + pad);
        private static Rect Shrink(Rect r, float pad) => Rect.MinMaxRect(r.xMin + pad, r.yMin + pad, r.xMax - pad, r.yMax - pad);

        private static Rect Intersect(Rect a, Rect b)
            => Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin), Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        private static bool Inside(Rect inner, Rect outer)
            => inner.xMin >= outer.xMin - Eps && inner.yMin >= outer.yMin - Eps && inner.xMax <= outer.xMax + Eps && inner.yMax <= outer.yMax + Eps;

        private static bool Near(Rect a, Rect b)
            => Mathf.Abs(a.xMin - b.xMin) < Eps && Mathf.Abs(a.yMin - b.yMin) < Eps
               && Mathf.Abs(a.xMax - b.xMax) < Eps && Mathf.Abs(a.yMax - b.yMax) < Eps;

        private static string F(Rect r)
            => "(" + r.xMin.ToString("F0") + "," + r.yMin.ToString("F0") + ")-(" + r.xMax.ToString("F0") + "," + r.yMax.ToString("F0") + ")";

        // ======================================== 取节点 / 反射 / 数据 ========================================

        private static RectTransform CurrentOverlay()
            => FindDeep(UIBootstrap.ActiveManager.Current.Root, "guide-overlay") as RectTransform;

        /// <summary>UIManager 导航栈深度（私有 _stack 反射）：教学四在役时恒为 2（主菜单→当前合成界面）。</summary>
        private static int NavDepth()
            => (MemberOf(UIBootstrap.ActiveManager, "_stack") as IEnumerable<UIScreen>)?.Count() ?? -1;

        private static RectTransform FindDeep(RectTransform root, string name)
            => root != null ? UiKit.FindDeep(root, name) as RectTransform : null;

        private static RectTransform ResolveByPath(RectTransform root, string path)
        {
            RectTransform node = root;
            foreach (var seg in path.Split('/'))
            {
                node = node != null ? FindDeep(node, seg) : null;
                if (node == null) break;
            }
            return node;
        }

        private static bool IsActive(RectTransform t) => t != null && t.gameObject.activeSelf;

        /// <summary>私有 / 内部字段或属性（覆盖层的解析目标与回落标记）。</summary>
        private static object MemberOf(object o, string name)
        {
            if (o == null) return null;
            var type = o.GetType();
            var f = type.GetField(name, Flags);
            if (f != null) return f.GetValue(o);
            var p = type.GetProperty(name, Flags);
            return p != null ? p.GetValue(o, null) : null;
        }

        private static int IntOf(object o, string name)
        {
            var v = MemberOf(o, name);
            return v is int i ? i : -1;
        }

        /// <summary>界面 internal 只读探针（Guide* 前缀；CreationGuideOverlay.Probe 的同一批口）。</summary>
        private static object Call(object o, string method, params object[] args)
        {
            if (o == null) return null;
            var m = o.GetType().GetMethod(method, Flags);
            if (m == null) return null;
            try
            {
                return m.Invoke(o, args);
            }
            catch (System.Reflection.TargetInvocationException)
            {
                return null;
            }
        }

        /// <summary>卡池里名字精确等于 name 的可见行（row-card）。</summary>
        private static RectTransform CatalogRowOf(string name)
        {
            var content = ResolveByPath(UIBootstrap.ActiveManager.Current.Root, "catalog-panel/list-catalog/Content");
            if (content == null) return null;
            foreach (var t in content.GetComponentsInChildren<TMP_Text>(true))
            {
                if (!t.gameObject.activeInHierarchy || t.name != "name" || t.text != name) continue;
                var row = t.transform.parent as RectTransform;
                if (row != null && row.name == "row-card") return row;
            }
            return null;
        }

        /// <summary>异常栈前 n 行（报告里据此分辨是驱动还是游戏代码抛的）。</summary>
        private static string StackLines(Exception ex, int n)
        {
            if (string.IsNullOrEmpty(ex.StackTrace)) return "";
            var lines = ex.StackTrace.Split('\n');
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length && i < n; i++) sb.Append("\n        ").Append(lines[i].Trim());
            return sb.ToString();
        }

        private static string NewEffectName()
        {
            foreach (var g in EffectLibrarySerializer.LoadAll())
                if (g != null && TutorialCreationFlow.NewEffectIds.Contains(g.id)) return g.name;
            return null;
        }

        private static string NewCardName()
        {
            var id = TutorialProgressManager.Instance.Creation?.cardId;
            var card = string.IsNullOrEmpty(id) ? null : CardCatalog.GetById(id);
            return card != null ? card.CardName : null;
        }

        private static string ReadCardData(string fileName)
        {
            try
            {
                string path = CardDataPaths.FileIn(fileName);
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>含指定卡组名的落盘文件名（DeckSerializer 的卡组目录）。</summary>
        private static string DeckFileOf(string deckName)
        {
            try
            {
                var invalid = Path.GetInvalidFileNameChars();
                string stem = new string(deckName.Where(ch => !invalid.Contains(ch)).ToArray());
                return Directory.GetFiles(CardDataPaths.CardDir, stem + "*.json")
                    .Select(Path.GetFileName)
                    .OrderBy(n => n.Length)
                    .FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }
    }
}
