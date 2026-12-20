using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CardCore;
using SynergyUI;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace CardCore.Editor
{
    /// <summary>
    /// 教学四·自研卡组验证器（2026-12-13 建·2026-12-15 新五课制由教学五提前到教学四）。教学四是纯逻辑
    /// 步骤机 + 聚光灯覆盖层，没有对局可打，
    /// 这里在编辑态（不进 Play）把「不依赖运行时界面」的部分全部钉死：
    ///
    /// ① 课序与编号：CourseOrder = basics→effect_category→conditional_branching→creation→graduation
    ///    （2026-12-15 新五课制：基础战斗→效果分类→条件分支→自研卡组→毕业连战；auto_effects 移出序列）；
    ///    全新档逐课推进与整体完成判据；主菜单文案映射
    ///    <see cref="MainMenuScreen.TeachingLabelOf"/>；旧档兼容（旧 basics_plus 标识失效、进行中残留作废）；
    ///    旧取消版 chuangzuo 残留惰性；连战进行中残留）。
    /// ② 步骤表结构（TutorialConfig4.json）：三段界面顺序；步型/判据 id 合法（判据单源
    ///    <see cref="CreationGuideOverlay.ProbeIds"/>）；段末步必须是 intro；每段恰含自己的宏检查点判据且是
    ///    该段最后一个 do 步；判据前缀与所在界面一致；文案非空。
    /// ③ 目标节点解析：每个静态 target/fallback 按「a/b 作用域路径」在对应界面预制体资产里能解析到节点
    ///    （与运行时 CreationGuideOverlay.ResolveTarget 同算法）；聚光灯预制体 GuideSpotlight 的节点清单、
    ///    根组件、嵌套解说卡、无丢失脚本；三界面的描述条/toast 镜像源节点在位；教学五文案已改号。
    /// ④ 字形覆盖：PZD 是动态图集（源字体决定能显示什么，无回退字体；源字体没有的字运行时显示方框）——
    ///    步骤表全部文案 + 覆盖层固定文案，用同源字体建临时动态资产走运行时同款 TryAddCharacters 逐字查，
    ///    查完即销毁、不碰共享字体资产（characterLookupTable 只有渲染过的字、Font.HasCharacter 不可信，
    ///    都不作判据），缺字连同出处列出。
    /// ⑤ 状态机走查（内存假源 + 临时存档，不碰真实文件）：全新档走完三段全流程与步进事件序列；误用口不推进
    ///    （intro 不吃 NotifyDoDone、do 不吃 ConfirmIntro、会话结束后各口零行为）；宏检查点差集（新卡不含新效果
    ///    不推进 / 卡组不含新卡不推进 / 卡内新建效果一轮同达①②）；断点续课各落点；已完成/未开课不开会话。
    ///
    /// 不在本验证器范围（要 Play 态真界面）：聚光灯几何、点击拦截、界面切换、探针读屏内状态——走查证据见
    /// Play 态数据层走查日志（[CreationGuide] 步进 + 洞矩形断言）。
    ///
    /// 入口：菜单 验证/创作课（教学四）；<see cref="Run"/> 返回报告文本（全过=「全过」行）；
    /// 批处理：-executeMethod CardCore.Editor.CreationLessonVerifier.RunBatch（报告落 Logs/CreationLessonVerify.txt，
    /// 失败数 &gt; 0 时退出码 1）。
    /// </summary>
    public static class CreationLessonVerifier
    {
        private const string ReportPath = "Logs/CreationLessonVerify.txt";
        private const string EffectPrefab = "Assets/Art/Prefab/EffectUI.prefab";
        private const string CardPrefab = "Assets/Art/Prefab/CardUI.prefab";
        private const string DeckPrefab = "Assets/Art/Prefab/DeckUI.prefab";
        private const string OverlayPrefab = "Assets/Art/Prefab/GuideSpotlight.prefab";
        private const string TipPrefab = "Assets/Art/Prefab/TipPanel.prefab";

        private static int _pass, _fail;
        private static StringBuilder _log;

        private static void Assert(bool cond, string text)
        {
            if (cond) { _pass++; return; }
            _fail++;
            _log.AppendLine("[FAIL] " + text);
        }

        private static void Info(string line) => _log.AppendLine(line);

        // ======================================== 入口 ========================================

        [MenuItem("Tools/验证/创作课（教学四）")]
        public static void RunFromMenu()
        {
            Debug.Log(Run());
        }

        /// <summary>批处理入口：报告落盘 + 失败数 &gt; 0 时退出码 1（Unity -batchmode -quit -executeMethod）。</summary>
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
            var scenarios = new (string name, Action body)[]
            {
                ("① 课序与编号", () => S1CourseOrder()),
                ("② 步骤表结构", () => S2Config()),
                ("③ 目标节点解析", () => S3Targets()),
                ("④ 字形覆盖", () => S4Glyphs()),
                ("⑤ 状态机走查", () => S5Machine()),
            };
            TutorialLibrary.Reload(); // 直改 JSON 后免重启：验证前强制重读
            try
            {
                foreach (var (name, body) in scenarios)
                {
                    TutorialCreationFlow.EndSession();
                    try { body(); }
                    catch (Exception ex)
                    {
                        Assert(false, $"[{name}] 场景异常中断：{ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
            finally
            {
                TutorialCreationFlow.UseVerificationSources(null, null, null); // 假源复位
                TutorialCreationFlow.EndSession();
            }
            _log.AppendLine(_fail == 0
                ? $"==== CreationLessonVerifier 全过（{_pass} 项断言）===="
                : $"==== CreationLessonVerifier 失败 {_fail}/{_pass + _fail} 项 ====");
            string report = _log.ToString();
            try { System.IO.File.WriteAllText(ReportPath, report); } catch { }
            Debug.Log(report);
            return report;
        }

        // ======================================== ① 课序与编号 ========================================

        private static readonly string[] ExpectedOrder =
            { "basics", "effect_category", "conditional_branching", "creation", "graduation" };

        private static void S1CourseOrder()
        {
            var order = TutorialProgressManager.CourseOrder;
            Assert(order.SequenceEqual(ExpectedOrder),
                "CourseOrder = basics→effect_category→conditional_branching→creation→graduation（实际：" + string.Join(",", order) + "）");
            Assert(TutorialProgressManager.EffectCategoryId == "effect_category"
                   && TutorialProgressManager.ConditionalBranchingId == "conditional_branching"
                   && TutorialProgressManager.CreationLessonId == "creation"
                   && TutorialProgressManager.GraduationId == "graduation", "关卡 id：effect_category / conditional_branching / creation / graduation");
            Assert(!order.Contains(TutorialProgressManager.AutoEffectsId),
                "auto_effects 已移出五课序列（配置保留，不在 CourseOrder）");
            int cat = Array.IndexOf(order, TutorialProgressManager.EffectCategoryId);
            int act = Array.IndexOf(order, TutorialProgressManager.ConditionalBranchingId);
            int cre = Array.IndexOf(order, TutorialProgressManager.CreationLessonId);
            Assert(cat >= 0 && act == cat + 1 && cre == act + 1,
                "课序相邻：effect_category → conditional_branching → creation（2026-12-15 新五课制）");

            // 全新档逐课推进
            string path = TempSavePath();
            try
            {
                var p = TutorialProgressManager.CreateForVerification(path);
                Assert(p.Creation == null, "全新档：creation 未开课（null）");
                foreach (var id in ExpectedOrder)
                {
                    Assert(p.NextTutorialId == id && !p.IsTutorialDone, $"全新档下一课={id}，教学未整体完成");
                    p.MarkTutorialCompleted(id);
                }
                Assert(p.IsTutorialDone && p.NextTutorialId == null, "现役五课全完成=教学整体完成");
            }
            finally { SafeDelete(path); }

            // 主菜单文案映射（纯函数）
            var labels = new Dictionary<string, string>
            {
                { "basics", "基础教学一" }, { "effect_category", "基础教学二" }, { "conditional_branching", "基础教学三" },
                { "creation", "基础教学四" }, { "graduation", "基础教学五" },
            };
            foreach (var kv in labels)
                Assert(MainMenuScreen.TeachingLabelOf(kv.Key) == kv.Value, $"文案映射 {kv.Key} → {kv.Value}");
            Assert(MainMenuScreen.TeachingLabelOf(null) == "基础教学一"
                   && MainMenuScreen.TeachingLabelOf("不存在的课") == "基础教学一", "文案映射：空/未知 id 回落 基础教学一");

            // 旧档：basics_plus 旧关键词课标识不再算 effect_category 完成（需补教学二）；补齐后按新五课序推进
            path = TempSavePath();
            try
            {
                WriteSave(path, new List<string> { "basics", "basics_plus", "conditional_branching", "graduation" }, null);
                var p = TutorialProgressManager.CreateForVerification(path);
                Assert(!p.IsTutorialDone, "旧档（含旧 basics_plus 标识）：五课未齐，教学未完成");
                Assert(p.NextTutorialId == "effect_category"
                       && MainMenuScreen.TeachingLabelOf(p.NextTutorialId) == "基础教学二",
                       "旧 basics_plus 不算 effect_category 完成→下一课=effect_category（基础教学二）");
                p.MarkTutorialCompleted("effect_category");
                Assert(p.NextTutorialId == "creation" && !p.IsTutorialDone
                       && MainMenuScreen.TeachingLabelOf(p.NextTutorialId) == "基础教学四",
                       "补完教学二→下一课=creation（基础教学四）");
                p.MarkTutorialCompleted("creation");
                Assert(p.IsTutorialDone, "五课齐全即教学整体完成");
            }
            finally { SafeDelete(path); }

            // 旧取消版创作课 chuangzuo 残留：不认、序列外进行中标记作废
            path = TempSavePath();
            try
            {
                WriteSave(path, new List<string> { "chuangzuo" }, "chuangzuo");
                var p = TutorialProgressManager.CreateForVerification(path);
                Assert(!p.CompletedTutorials.Contains("creation") && !p.IsTutorialDone, "chuangzuo 残留不算教学四完成");
                Assert(p.NextTutorialId == "basics", "chuangzuo 序列外进行中标记作废→下一课=首门未完成 basics");
            }
            finally { SafeDelete(path); }

            // 连战进行中残留（教学四之前就进过连战的老档）：进行中优先，连战打完再回到教学四
            path = TempSavePath();
            try
            {
                WriteSave(path, new List<string> { "basics", "effect_category", "conditional_branching" }, "graduation");
                var p = TutorialProgressManager.CreateForVerification(path);
                Assert(p.NextTutorialId == "graduation", "进行中标记=连战：下一课仍是连战（进行中优先）");
                p.MarkTutorialCompleted("graduation");
                Assert(p.NextTutorialId == "creation" && !p.IsTutorialDone,
                    "连战打完→下一课=creation（教学四，按序列首门未完成）");
            }
            finally { SafeDelete(path); }
        }

        private static string TempSavePath()
            => Path.Combine(Path.GetTempPath(), "TideCreationVerify_" + Guid.NewGuid().ToString("N") + ".json");

        private static void WriteSave(string path, List<string> completed, string current)
        {
            string json = "{\"completedTutorials\":["
                          + string.Join(",", completed.Select(i => "\"" + i + "\""))
                          + "],\"currentTutorial\":" + (current == null ? "null" : "\"" + current + "\"") + "}";
            File.WriteAllText(path, json);
        }

        private static void SafeDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        // ======================================== ② 步骤表结构 ========================================

        private static readonly string[] ExpectedScreens = { "effect", "card", "deck" };

        private static void S2Config()
        {
            var entry = TutorialLibrary.Get(TutorialProgressManager.CreationLessonId);
            Assert(entry != null, "TutorialConfig4.json 条目 creation 可装载（TutorialLibrary 六档合并）");
            var guide = entry?.creationGuide;
            Assert(guide?.stages != null && guide.stages.Count == 3, "creationGuide.stages 恰三段");
            if (guide?.stages == null) return;

            var probes = new HashSet<string>(CreationGuideOverlay.ProbeIds);
            int totalSteps = 0;
            for (int s = 0; s < guide.stages.Count && s < 3; s++)
            {
                var stage = guide.stages[s];
                if (stage == null || stage.steps == null)
                {
                    Assert(false, $"段{s} 为空");
                    continue;
                }
                string tag = $"段{s}（{stage.screen}）";
                Assert(stage.screen == ExpectedScreens[s], $"{tag} screen={ExpectedScreens[s]}");
                Assert(!string.IsNullOrEmpty(stage.name), $"{tag} name 非空（步数标签用）");
                Assert(stage.steps.Count > 0 && stage.steps.All(x => x != null), $"{tag} 步骤非空且无空条目");
                if (stage.steps.Count == 0) continue;

                var types = stage.steps.Select(x => x.type).ToList();
                Assert(types.All(t => t == "intro" || t == "do"), $"{tag} 步型只允许 intro/do（实际：{string.Join(",", types)}）");
                Assert(types[types.Count - 1] == "intro", $"{tag} 段末步必须是 intro（转场/收尾）——do 步不能收段");
                Assert(types[0] == "intro", $"{tag} 段首步是 intro（开场解说）");
                Assert(types.Contains("do"), $"{tag} 至少一个操作步");

                string macro = stage.screen + ".saved";
                var doUntil = stage.steps.Where(x => x.type == "do").Select(x => x.until).ToList();
                Assert(doUntil.Count(u => u == macro) == 1, $"{tag} 恰含一个宏检查点判据 {macro}");
                Assert(doUntil.Count > 0 && doUntil[doUntil.Count - 1] == macro, $"{tag} 宏检查点是该段最后一个操作步");

                for (int i = 0; i < stage.steps.Count; i++)
                {
                    var step = stage.steps[i];
                    string at = $"{tag} 步{i}";
                    Assert(!string.IsNullOrWhiteSpace(step.text), $"{at} 文案非空");
                    if (step.type == "do")
                    {
                        Assert(!string.IsNullOrEmpty(step.until), $"{at} do 步必须带 until");
                        Assert(!string.IsNullOrEmpty(probes.Contains(step.until) ? step.until : null), $"{at} 判据 {step.until} 在 ProbeIds 单源内");
                        Assert(step.until.StartsWith(stage.screen + ".", StringComparison.Ordinal), $"{at} 判据前缀与所在界面一致（{step.until}）");
                    }
                    else
                    {
                        Assert(string.IsNullOrEmpty(step.until), $"{at} intro 步不带 until");
                    }
                    Assert(string.IsNullOrEmpty(step.fallback) || !string.IsNullOrEmpty(step.target), $"{at} fallback 须搭配 target");
                    Assert(step.target != "@slotAdd" || stage.screen == "card", $"{at} @slotAdd 只在卡牌编辑器段");
                    totalSteps++;
                }
                Info($"  {tag} {stage.name}：{stage.steps.Count} 步（do {doUntil.Count}）");
            }
            Info($"  步骤合计 {totalSteps}");
        }

        // ======================================== ③ 目标节点解析 ========================================

        private static readonly Dictionary<string, string> ScreenPrefabs = new Dictionary<string, string>
        {
            { "effect", EffectPrefab }, { "card", CardPrefab }, { "deck", DeckPrefab },
        };

        private static void S3Targets()
        {
            var guide = TutorialCreationFlow.GuideSpec;
            if (guide?.stages == null)
            {
                Assert(false, "步骤表缺失——③ 无法进行");
                return;
            }
            int checkedTargets = 0, dynamicTargets = 0;
            foreach (var stage in guide.stages)
            {
                if (stage?.steps == null) continue;
                string prefabPath;
                Assert(ScreenPrefabs.TryGetValue(stage.screen ?? "", out prefabPath), $"界面 {stage.screen} 有对应预制体");
                if (prefabPath == null) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert(prefab != null, $"预制体在位：{prefabPath}");
                if (prefab == null) continue;

                // 描述条/toast 镜像源（CreationGuideOverlay.Bind 按名取）
                string strip = stage.screen == "deck" ? "lbl-toast" : "lbl-prop-desc";
                Assert(FindInAsset(prefab.transform, new[] { strip }) != null, $"{stage.screen} 界面有镜像源节点 {strip}");

                foreach (var step in stage.steps)
                {
                    if (step == null) continue;
                    foreach (var target in new[] { step.target, step.fallback })
                    {
                        if (string.IsNullOrEmpty(target)) continue;
                        string at = $"{stage.screen}「{(target == step.target ? "target" : "fallback")}={target}」";
                        if (target.StartsWith("@", StringComparison.Ordinal))
                        {
                            dynamicTargets++;
                            if (target == "@slotAdd")
                            {
                                Assert(FindInAsset(prefab.transform, new[] { "add-slot", "addeffect" }) != null
                                       && FindInAsset(prefab.transform, new[] { "add-slot", "addpassives" }) != null,
                                    "@slotAdd 的两个落点在位：add-slot/addeffect、add-slot/addpassives");
                            }
                            else Assert(false, $"{at} 未知动态目标");
                            continue;
                        }
                        var node = FindInAsset(prefab.transform, target.Split('/'));
                        Assert(node != null, $"{at} 在 {Path.GetFileName(prefabPath)} 可解析");
                        checkedTargets++;
                    }
                }
            }
            Info($"  静态目标 {checkedTargets} 处全部按作用域路径解析；动态目标 {dynamicTargets} 处");

            CheckOverlayPrefab();
            CheckLessonSixCopy();
        }

        /// <summary>预制体资产内的作用域路径解析（与运行时 CreationGuideOverlay.ResolveTarget 同算法：
        /// 首段在根下深找，其后每段在上一段节点下深找）。</summary>
        private static Transform FindInAsset(Transform root, string[] segments)
        {
            Transform node = root;
            foreach (var seg in segments)
            {
                if (node == null) return null;
                Transform hit = null;
                foreach (var t in node.GetComponentsInChildren<Transform>(true))
                    if (t != node && t.name == seg) { hit = t; break; }
                node = hit;
            }
            return node;
        }

        private static void CheckOverlayPrefab()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OverlayPrefab);
            Assert(prefab != null, $"聚光灯预制体在位：{OverlayPrefab}");
            if (prefab == null) return;
            Assert(prefab.name == "GuideSpotlight" && prefab.transform.name == "GuideSpotlight", "预制体根名=文件名 GuideSpotlight");

            string[][] required =
            {
                new[] { "dim-top" }, new[] { "dim-bottom" }, new[] { "dim-left" }, new[] { "dim-right" },
                new[] { "hole-block" }, new[] { "frame" }, new[] { "bubble" },
                new[] { "bubble", "tip-panel" }, new[] { "bubble", "tip-panel", "msg" },
                new[] { "bubble", "tip-panel", "btn-ok" }, new[] { "bubble", "tip-panel", "btn-no" },
                new[] { "bubble", "lbl-feedback" }, new[] { "lbl-step" }, new[] { "btn-exit" }, new[] { "btn-exit", "label" },
            };
            foreach (var path in required)
            {
                var node = FindInAsset(prefab.transform, path);
                Assert(node != null, $"GuideSpotlight 节点在位：{string.Join("/", path)}");
                if (node != null && node != prefab.transform)
                    Assert(node.gameObject.layer == 5, $"GuideSpotlight {string.Join("/", path)} 在 UI 层");
            }

            var overlayType = typeof(CreationGuideOverlay);
            var comp = prefab.GetComponent(overlayType);
            Assert(comp != null, "GuideSpotlight 根带 CreationGuideOverlay 组件（类名=文件名才可序列化）");
            Assert(prefab.GetComponent<RectTransform>() != null, "GuideSpotlight 根是 RectTransform");

            // 嵌套解说卡 = TipPanel.prefab 的预制实例（换皮只改 TipPanel 一处全局生效）
            var tip = AssetDatabase.LoadAssetAtPath<GameObject>(TipPrefab);
            var panel = FindInAsset(prefab.transform, new[] { "bubble", "tip-panel" });
            Assert(tip != null && panel != null && PrefabUtility.GetCorrespondingObjectFromSource(panel.gameObject) == tip,
                "bubble/tip-panel 是 TipPanel.prefab 的嵌套预制实例");

            // 四块压暗与洞口拦射件必须拦射线（洞外点不动 / 解说步洞内不可点）；高亮框与文本不拦
            foreach (var name in new[] { "dim-top", "dim-bottom", "dim-left", "dim-right", "hole-block" })
            {
                var img = FindInAsset(prefab.transform, new[] { name })?.GetComponent<UnityEngine.UI.Image>();
                Assert(img != null && img.raycastTarget, $"{name} 是拦射线的 Image");
            }
            var frameImg = FindInAsset(prefab.transform, new[] { "frame" })?.GetComponent<UnityEngine.UI.Image>();
            Assert(frameImg != null && !frameImg.raycastTarget, "frame 高亮框不拦射线");
            foreach (var tr in prefab.GetComponentsInChildren<Transform>(true))
                Assert(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(tr.gameObject) == 0,
                    $"GuideSpotlight/{tr.name} 无丢失脚本");

            // 固定文案与字体
            var exitLabel = FindInAsset(prefab.transform, new[] { "btn-exit", "label" })?.GetComponent<TMP_Text>();
            Assert(exitLabel != null && exitLabel.text == "退出教学", "退出钮文案=退出教学");
            var font = UiKit.TmpFont;
            foreach (var path in new[] { new[] { "lbl-step" }, new[] { "bubble", "lbl-feedback" }, new[] { "btn-exit", "label" } })
            {
                var tmp = FindInAsset(prefab.transform, path)?.GetComponent<TMP_Text>();
                Assert(tmp != null && tmp.font == font, $"GuideSpotlight {string.Join("/", path)} 用全局 TMP 字体 PZD");
            }
            Assert(prefab.GetComponentInChildren<AudioSource>(true) != null, "GuideSpotlight 有配音音源节点");
        }

        /// <summary>教学五挪位的玩家可见文案（源码/配置静态核对）：连战规则弹窗与通关弹窗已改号。</summary>
        private static void CheckLessonSixCopy()
        {
            string local = ReadProjectFile("Assets/Scripts/HotUpdate/UI/Screens/BattleScreen.Local.cs");
            Assert(local != null && local.Contains("教学五·毕业连战") && local.Contains("用你在教学四做的卡组")
                   && !local.Contains("教学六·毕业连战"),
                "连战规则弹窗文案=教学五·毕业连战（用你在教学四做的卡组；无 教学六·毕业连战 旧值）");
            string director = ReadProjectFile("Assets/Scripts/HotUpdate/UI/Screens/Battle/BattleTutorialDirector.cs");
            // 改号核对收窄到连战通关弹窗所在的方法体（PromptGauntletOverAsync 是类末方法，签名起即方法体）
            int gauntlet = director != null ? director.IndexOf("PromptGauntletOverAsync(bool win)", StringComparison.Ordinal) : -1;
            string gauntletBody = gauntlet >= 0 ? director.Substring(gauntlet) : "";
            Assert(gauntlet >= 0 && gauntletBody.Contains("你已完成第五课的教学") && !gauntletBody.Contains("第六课"),
                "连战通关弹窗文案=你已完成第五课的教学（连战口方法体内无 第六课 旧值）");
            string config5 = ReadProjectFile("Assets/Configs/TutorialConfig5.json");
            Assert(config5 != null && config5.Contains("第五课·毕业连战") && config5.Contains("\"id\": \"graduation\""),
                "TutorialConfig5.json 说明字段=第五课·毕业连战，id=graduation（2026-12-15 由旧标识改来）");
        }

        private static string ReadProjectFile(string relativePath)
        {
            try
            {
                string full = Path.Combine(Directory.GetCurrentDirectory(), relativePath);
                return File.Exists(full) ? File.ReadAllText(full) : null;
            }
            catch { return null; }
        }

        // ======================================== ④ 字形覆盖 ========================================

        /// <summary>PZD 是动态图集，能显示什么由源字体决定：同源字体建临时动态资产，走运行时同款
        /// TryAddCharacters（源字体无此字=glyphIndex 为 0=运行时日志报缺字、上屏方框）。查完即销毁
        ///（TMP_FontAsset.OnDestroy 连图集与材质一起清），不碰共享字体资产。</summary>
        private static void S4Glyphs()
        {
            var font = UiKit.TmpFont;
            Assert(font != null && font.name == "PZD", "全局 TMP 字体 PZD 可加载");
            if (font == null) return;
            var source = font.sourceFontFile;
            Info($"  字体 {font.name}：图集模式={font.atlasPopulationMode}，回退字体 {(font.fallbackFontAssetTable?.Count ?? 0)} 项，"
                 + $"源字体={(source != null ? source.name : "null")}");
            Assert(source != null && font.atlasPopulationMode == AtlasPopulationMode.Dynamic,
                "PZD=动态图集且有源字体（换成静态图集或源字体丢失时，本项判据口径要跟着改）");
            if (source == null) return;

            // (出处, 文案)：出处给缺字定位用
            var texts = new List<(string where, string text)>();
            var guide = TutorialCreationFlow.GuideSpec;
            if (guide?.stages != null)
                for (int si = 0; si < guide.stages.Count; si++)
                {
                    var stage = guide.stages[si];
                    if (stage == null) continue;
                    texts.Add(($"段{si}界面名", stage.name ?? ""));
                    if (stage.steps == null) continue;
                    for (int pi = 0; pi < stage.steps.Count; pi++)
                    {
                        var step = stage.steps[pi];
                        if (step == null) continue;
                        texts.Add(($"段{si}步{pi}·{step.type}", step.text ?? ""));
                        texts.Add(($"段{si}步{pi}回落文案", step.fallbackText ?? ""));
                        texts.Add(($"段{si}步{pi}确定钮", step.okText ?? ""));
                    }
                }
            // 覆盖层运行时固定文案：确定钮默认字 / 退出教学钮 / 步号条「界面名 n/m」
            texts.Add(("确定钮", "确定"));
            texts.Add(("退出教学钮", "退出教学"));
            texts.Add(("步号条", "0123456789 /"));

            var probe = TMP_FontAsset.CreateFontAsset(source, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA,
                4096, 4096, AtlasPopulationMode.Dynamic, true);
            Assert(probe != null, "同源字体的临时动态字体资产可建（源字体可加载）");
            if (probe == null) return;

            // 全部文案并成唯一字符集一次查，再逐字查表复核。不能按条调 TryAddCharacters 读「缺字」返回值——
            // 它的坑：请求的字符全都已在字符表里（或全缺）时把整串原样当缺字返回，只有全新资产上第一次调可信。
            var allChars = new SortedDictionary<char, List<string>>();
            foreach (var (where, text) in texts)
            foreach (var variant in new[] { "主动", "自动" }) // {槽型} 占位的两种取值（花括号不上屏）
            {
                foreach (var c in (text ?? "").Replace("{槽型}", variant))
                {
                    if (char.IsWhiteSpace(c)) continue; // 空白由 TMP 自己处理，不查
                    if (!allChars.TryGetValue(c, out var owners)) allChars[c] = owners = new List<string>();
                    if (owners.Count < 4 && !owners.Contains(where)) owners.Add(where);
                }
            }

            var missing = new SortedDictionary<char, List<string>>();
            try
            {
                string set = new string(allChars.Keys.ToArray());
                probe.TryAddCharacters(set, out string reportedMissing);
                // TryAddCharacters 只加得进源字体有的字——加不进的仍不在表里
                foreach (var kv in allChars)
                    if (!probe.characterLookupTable.ContainsKey((uint)kv.Key)) missing[kv.Key] = kv.Value;
                Info($"  唯一字符 {set.Length} 个，TryAddCharacters 报缺 {reportedMissing?.Length ?? 0} 个，查表缺 {missing.Count} 个");
            }
            finally { UnityEngine.Object.DestroyImmediate(probe); }
            Assert(missing.Count == 0, "步骤表与覆盖层文案的字符源字体全都有（运行时同款 TryAddCharacters）——缺字："
                                       + (missing.Count == 0
                                           ? "无"
                                           : string.Join(" ", missing.Select(kv =>
                                               kv.Key + "(U+" + ((int)kv.Key).ToString("X4") + ")←" + string.Join("/", kv.Value)))));
            Info($"  核对文案 {texts.Count} 条，缺字 {missing.Count} 个");
        }

        // ======================================== ⑤ 状态机走查 ========================================

        /// <summary>内存假世界（效果库/卡表/卡组三源），经 UseVerificationSources 注入——不碰真实文件。</summary>
        private sealed class FakeWorld
        {
            public readonly List<string> Effects = new List<string> { "E_OLD_1", "E_OLD_2" };
            public readonly List<string> CardIds = new List<string> { "C_OLD_1" };
            public readonly List<string> CardEffects = new List<string> { "E_OLD_1" }; // 与 CardIds 同序
            public readonly List<DeckData> Decks = new List<DeckData>();

            public void Install()
            {
                var effects = Effects; var cardIds = CardIds; var cardEffects = CardEffects; var decks = Decks;
                TutorialCreationFlow.UseVerificationSources(
                    () => new List<string>(effects),
                    () => cardIds.Select((id, i) => (id, new List<string> { cardEffects[i] })).ToList(),
                    () => new List<DeckData>(decks));
            }

            public void AddCard(string id, string effectId)
            {
                CardIds.Add(id);
                CardEffects.Add(effectId);
            }
        }

        private static void S5Machine()
        {
            var world = new FakeWorld();
            world.Install();
            var guide = TutorialCreationFlow.GuideSpec;
            Assert(guide?.stages != null && guide.stages.Count == 3, "步骤表可取（TutorialCreationFlow.GuideSpec）");
            if (guide?.stages == null) return;

            // ---- 未开课：保存挂钩零行为 ----
            {
                string path = TempSavePath();
                try
                {
                    var p = TutorialProgressManager.CreateForVerification(path);
                    TutorialCreationFlow.NotifyEffectsChanged(p);
                    TutorialCreationFlow.NotifyCardsChanged(p);
                    TutorialCreationFlow.NotifyDecksChanged(p);
                    Assert(p.Creation == null && TutorialCreationFlow.CurrentStep(p) == -1, "未开课：三个保存挂钩零行为（不开课不建档）");
                    Assert(!TutorialCreationFlow.BeginSession(p), "未开课不开会话");
                }
                finally { SafeDelete(path); }
            }

            // ---- 全流程 ----
            string savePath = TempSavePath();
            TutorialProgressManager progress = null;
            var finished = 0;
            var trace = new List<string>();
            Action<int, int> onStep = (st, sp) => trace.Add(st + ":" + sp);
            Action onFinish = () => finished++;
            TutorialCreationFlow.OnStepChanged += onStep;
            TutorialCreationFlow.OnLessonFinished += onFinish;
            try
            {
                progress = TutorialProgressManager.CreateForVerification(savePath);
                // 能走到教学四的存档=前三课已完成（NextTutorialId 取序列里首个未完成课——不标的话下一课回到教学一）
                foreach (var id in new[] { "basics", "effect_category", "conditional_branching" }) progress.MarkTutorialCompleted(id);
                Assert(progress.NextTutorialId == "creation", "前三课完成、未开课：下一课=教学四");
                TutorialCreationFlow.BeginLesson(progress);
                var c = progress.Creation;
                Assert(c != null && c.step == 0, "开课建档：creation.step=0");
                Assert(c != null && c.baselineEffects.Count == 2 && c.baselineCards.Count == 1, "开课基线=开课时点的效果库/卡表快照");
                Assert(progress.CurrentTutorial == "creation", "开课占进行中标记（主菜单下一课=教学四）");

                Assert(TutorialCreationFlow.BeginSession(progress), "开步骤机会话");
                Assert(TutorialCreationFlow.StageIndex == 0 && TutorialCreationFlow.StepIndex == 0, "全新档落点=段0 步0");

                int expectedSteps = 0;
                for (int st = 0; st < guide.stages.Count; st++)
                {
                    var steps = guide.stages[st].steps;
                    for (int sp = 0; sp < steps.Count; sp++)
                    {
                        var step = steps[sp];
                        Assert(TutorialCreationFlow.StageIndex == st && TutorialCreationFlow.StepIndex == sp,
                            $"全流程落点 段{st} 步{sp}（{step.type} {step.until ?? "-"}）");
                        if (step.type == "intro")
                        {
                            TutorialCreationFlow.NotifyDoDone(step.until);
                            Assert(TutorialCreationFlow.StepIndex == sp, $"段{st} 步{sp}：intro 步不被 NotifyDoDone 推进");
                            TutorialCreationFlow.ConfirmIntro();
                        }
                        else
                        {
                            TutorialCreationFlow.ConfirmIntro();
                            Assert(TutorialCreationFlow.StepIndex == sp, $"段{st} 步{sp}：do 步不被 ConfirmIntro 推进");
                            CompleteMacro(step.until, world, progress);
                            TutorialCreationFlow.NotifyDoDone(step.until);
                        }
                        expectedSteps++;
                    }
                }
                // 走完：初始步不发步进事件（表现层进屏时直接 ShowStep），其后每步一次；最后一次段末确认只收尾、不发步进事件
                int expectedEvents = expectedSteps - 1;
                Assert(trace.Count == expectedEvents && trace[0] == "0:1"
                       && trace[trace.Count - 1] == "2:" + (guide.stages[2].steps.Count - 1),
                    $"步进事件序列完整（{trace.Count} 次：{string.Join(" ", trace.Take(6))} … {trace.LastOrDefault()}）");
                Assert(trace.Contains("1:0") && trace.Contains("2:0"), "换段事件带新段号与步 0（表现层据此换界面）");
                Assert(!TutorialCreationFlow.SessionActive && finished == 1, "整课收尾：会话结束 + 收尾事件恰一次");
                Assert(progress.Creation.step == 3 && progress.CompletedTutorials.Contains("creation"), "检查点③→creation 落档完成");
                Assert(progress.CurrentTutorial == null, "完成后进行中标记清除");
                Assert(!progress.IsTutorialDone && progress.NextTutorialId == "graduation",
                    "教学四完成后下一课=教学五（连战），教学整体未完成");
                progress.MarkTutorialCompleted("graduation");
                Assert(progress.IsTutorialDone && progress.NextTutorialId == null,
                    "教学五也完成后=教学整体完成（主菜单教学按钮隐藏）");
                Assert(progress.Creation.deckName == "我的卡组" && progress.Creation.cardId == "C_NEW_1" && progress.Creation.effectId == "E_NEW_1",
                    "检查点记档：效果/卡/卡组名");

                // 完成后：保存挂钩与会话口零行为
                TutorialCreationFlow.NotifyEffectsChanged(progress);
                Assert(progress.Creation.step == 3 && finished == 1, "完成后保存挂钩零行为（不重复完成）");
                Assert(!TutorialCreationFlow.BeginSession(progress), "已完成的课不再开会话");
                TutorialCreationFlow.ConfirmIntro();
                TutorialCreationFlow.NotifyDoDone("effect.saved");
                Assert(!TutorialCreationFlow.SessionActive && trace.Count == expectedEvents, "会话结束后 ConfirmIntro/NotifyDoDone 零行为");
            }
            finally
            {
                TutorialCreationFlow.OnStepChanged -= onStep;
                TutorialCreationFlow.OnLessonFinished -= onFinish;
                TutorialCreationFlow.EndSession();
                SafeDelete(savePath);
            }

            // ---- 宏检查点差集：不合格的新内容不推进 ----
            world = new FakeWorld();
            world.Install();
            savePath = TempSavePath();
            try
            {
                progress = TutorialProgressManager.CreateForVerification(savePath);
                TutorialCreationFlow.BeginLesson(progress);
                var c = progress.Creation;
                // 检查点①之前存一张「不含新效果的新卡」：②不越级（须先有①）
                world.AddCard("C_NO_NEW_EFFECT", "E_OLD_1");
                TutorialCreationFlow.NotifyCardsChanged(progress);
                Assert(c.step == 0, "没有新效果时，新卡不触发任何检查点（①须先行）");
                // 新卡引用基线内旧效果：即便①已达成也不算检查点②
                world.Effects.Add("E_NEW_1");
                TutorialCreationFlow.NotifyEffectsChanged(progress);
                Assert(c.step == 1 && c.effectId == "E_NEW_1", "检查点①：效果库出现基线外新效果");
                TutorialCreationFlow.NotifyCardsChanged(progress);
                Assert(c.step == 1, "检查点②不认「不含新效果的新卡」");
                // 卡组不含合格新卡：③不推进
                world.Decks.Add(new DeckData("旧卡卡组") { cardIds = new List<string> { "C_NO_NEW_EFFECT" } });
                TutorialCreationFlow.NotifyDecksChanged(progress);
                Assert(c.step == 1, "检查点③不认「不含合格新卡的卡组」");
                // 卡内新建效果路径：一次卡保存同轮达成 ②（新卡引用新效果）
                world.AddCard("C_NEW_1", "E_NEW_1");
                TutorialCreationFlow.NotifyCardsChanged(progress);
                Assert(c.step == 2 && c.cardId == "C_NEW_1", "检查点②：含新效果的新卡已存");
                world.Decks.Add(new DeckData("含新卡卡组") { cardIds = new List<string> { "C_NEW_1" } });
                TutorialCreationFlow.NotifyDecksChanged(progress);
                Assert(c.step == 3 && progress.CompletedTutorials.Contains("creation"), "检查点③：含新卡的卡组已存→完成");
            }
            finally { SafeDelete(savePath); }

            // ---- 一轮同达①②：卡内「新建效果」后存卡（效果随卡落库）----
            world = new FakeWorld();
            world.Install();
            savePath = TempSavePath();
            try
            {
                progress = TutorialProgressManager.CreateForVerification(savePath);
                TutorialCreationFlow.BeginLesson(progress);
                world.Effects.Add("E_NEW_1");
                world.AddCard("C_NEW_1", "E_NEW_1");
                TutorialCreationFlow.NotifyCardsChanged(progress);
                Assert(progress.Creation.step == 2, "卡内新建效果路径：一次卡保存同轮达成检查点①②");
            }
            finally { SafeDelete(savePath); }

            S5Resume(guide);
        }

        /// <summary>模拟表现层达成宏检查点判据：改假世界 + 走对应保存挂钩。</summary>
        private static void CompleteMacro(string until, FakeWorld world, TutorialProgressManager progress)
        {
            switch (until)
            {
                case "effect.saved":
                    world.Effects.Add("E_NEW_1");
                    TutorialCreationFlow.NotifyEffectsChanged(progress);
                    Assert(TutorialCreationFlow.CurrentStep(progress) == 1, "判据 effect.saved：检查点=1");
                    Assert(TutorialCreationFlow.NewEffectIds.Contains("E_NEW_1"), "判据缓存：新效果 id 集含 E_NEW_1");
                    break;
                case "card.saved":
                    world.AddCard("C_NEW_1", "E_NEW_1");
                    TutorialCreationFlow.NotifyCardsChanged(progress);
                    Assert(TutorialCreationFlow.CurrentStep(progress) == 2, "判据 card.saved：检查点=2");
                    Assert(TutorialCreationFlow.QualifyingCardIds.Contains("C_NEW_1"), "判据缓存：合格新卡集含 C_NEW_1");
                    break;
                case "deck.saved":
                    world.Decks.Add(new DeckData("我的卡组") { cardIds = new List<string> { "C_NEW_1" } });
                    TutorialCreationFlow.NotifyDecksChanged(progress);
                    Assert(TutorialCreationFlow.CurrentStep(progress) == 3, "判据 deck.saved：检查点=3");
                    break;
                default:
                    break; // 界面内状态判据（stats/slot/attach/copied/hasNewCard）不涉及宏检查点
            }
        }

        // ---- 断点续课 ----
        private static void S5Resume(CreationGuideSpec guide)
        {
            var world = new FakeWorld();
            world.Install();

            // R1：解说块中途退出→重进接着读
            string path = TempSavePath();
            try
            {
                var p = TutorialProgressManager.CreateForVerification(path);
                TutorialCreationFlow.BeginLesson(p);
                TutorialCreationFlow.BeginSession(p);
                int firstDo = TutorialCreationFlow.FirstDoIndexOf(guide.stages[0]);
                Assert(firstDo > 0, "段0 解说块非空（首个 do 步下标>0）");
                for (int i = 0; i < firstDo - 1; i++) TutorialCreationFlow.ConfirmIntro();
                Assert(TutorialCreationFlow.StepIndex == firstDo - 1 && p.Creation.guideStep == firstDo - 1,
                    $"R1 解说块内步号落档 guideStep={firstDo - 1}");
                TutorialCreationFlow.EndSession();
                Assert(TutorialCreationFlow.BeginSession(p) && TutorialCreationFlow.StageIndex == 0
                       && TutorialCreationFlow.StepIndex == firstDo - 1, "R1 重进=接着读（段0 同一步）");
            }
            finally { TutorialCreationFlow.EndSession(); SafeDelete(path); }

            // R2：走到操作链→重进从链首重来
            path = TempSavePath();
            try
            {
                var p = TutorialProgressManager.CreateForVerification(path);
                TutorialCreationFlow.BeginLesson(p);
                TutorialCreationFlow.BeginSession(p);
                int firstDo = TutorialCreationFlow.FirstDoIndexOf(guide.stages[0]);
                for (int i = 0; i < firstDo; i++) TutorialCreationFlow.ConfirmIntro();
                Assert(TutorialCreationFlow.StepIndex == firstDo && p.Creation.guideStep == firstDo,
                    "R2 进入操作链：guideStep 封顶记链首");
                // 链内走两步（模拟界面内状态已变——不落盘）
                TutorialCreationFlow.NotifyDoDone(guide.stages[0].steps[firstDo].until);
                TutorialCreationFlow.ConfirmIntro();
                Assert(TutorialCreationFlow.StepIndex == firstDo + 2 && p.Creation.guideStep == firstDo,
                    "R2 操作链内推进不改 guideStep（链内界面状态不落盘）");
                TutorialCreationFlow.EndSession();
                TutorialCreationFlow.BeginSession(p);
                Assert(TutorialCreationFlow.StageIndex == 0 && TutorialCreationFlow.StepIndex == firstDo,
                       "R2 重进=操作链链首（已满足的 do 步由表现层轮询自动跳过）");
            }
            finally { TutorialCreationFlow.EndSession(); SafeDelete(path); }

            // R3：按宏检查点落到对应界面
            for (int stage = 0; stage < 3; stage++)
            {
                path = TempSavePath();
                try
                {
                    var p = TutorialProgressManager.CreateForVerification(path);
                    TutorialCreationFlow.BeginLesson(p);
                    var data = p.Creation;
                    data.step = stage; // 存档已推进到第 stage 个检查点
                    p.WriteCreationState(data);
                    Assert(TutorialCreationFlow.BeginSession(p) && TutorialCreationFlow.StageIndex == stage && TutorialCreationFlow.StepIndex == 0,
                        $"R3 存档 step={stage} → 重进段{stage} 步0");
                }
                finally { TutorialCreationFlow.EndSession(); SafeDelete(path); }
            }

            // R4：guideStep 越界钳制
            path = TempSavePath();
            try
            {
                var p = TutorialProgressManager.CreateForVerification(path);
                TutorialCreationFlow.BeginLesson(p);
                var data = p.Creation;
                data.guideStep = 999;
                p.WriteCreationState(data);
                int firstDo = TutorialCreationFlow.FirstDoIndexOf(guide.stages[0]);
                TutorialCreationFlow.BeginSession(p);
                Assert(TutorialCreationFlow.StepIndex == firstDo, $"R4 guideStep 越界钳到首个操作步（{firstDo}）");
            }
            finally { TutorialCreationFlow.EndSession(); SafeDelete(path); }

            // R5：已完成存档不开会话（R1–R4 的用例各自清会话——本项断言 SessionActive=false 才说明是本例的结果）
            path = TempSavePath();
            try
            {
                var p = TutorialProgressManager.CreateForVerification(path);
                TutorialCreationFlow.BeginLesson(p);
                var data = p.Creation;
                data.step = 3;
                p.WriteCreationState(data);
                Assert(!TutorialCreationFlow.BeginSession(p) && !TutorialCreationFlow.SessionActive, "R5 已完成（step=3）不开会话");
            }
            finally { TutorialCreationFlow.EndSession(); SafeDelete(path); }
        }
    }
}
