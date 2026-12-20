using System;
using CardCore;
using GameBoard;

namespace SynergyUI
{
    /// <summary>
    /// 教学流程编排（2026-10-06 教学逻辑层，纯逻辑不建 UI）：主菜单教学按钮的进度路由 +
    /// 教学局的开局参数与结果上报。UI 层接线只调本类与
    /// TutorialProgressManager/TutorialCreationFlow，不自持流程状态。
    /// 流程（2026-12-15 新五课制）：教学按钮纯进度路由，无任何询问/跳过——按 CourseOrder 逐课推进
    ///（basics 基础战斗 → effect_category 效果分类 → conditional_branching 条件分支 →
    /// creation 自研卡组〔教学四，非战斗局，分流口在 CreationGuide.Start〕→ graduation 毕业连战〔教学五〕）。
    /// 自动效果课已移出课序。CourseOrder 全完成=教学整体完成
    /// （2026-10-25 起主菜单教学按钮隐藏，战斗入口=联机+木桩测试；本地对战按钮当日退役）。
    /// （旧「最后一课镜像局」环节 2026-10-19 随三课制整删——StartFinalChallenge/
    ///   FinalChallengeActive/裁决枚举全链退役；测试一律走 btn-teststart/TestStartFlow。）
    /// </summary>
    public static class TutorialFlow
    {
        /// <summary>
        /// 开教学战斗局：tutorialId 缺省取进行中关卡（否则序列首门未完成课）。scenario 条目由
        /// BattleScreen.StartTutorialGame 按 TutorialId 自动走预设场面直入。
        /// 教学四 creation（自研卡组）不是战斗局、不经本口——主菜单对它分流到 CreationGuide.Start
        ///（2026-10-17 旧创作课 chuangzuo 取消时的「走查分流删除」口径随 2026-12-13 教学四重建作废）。</summary>
        public static void StartTutorialBattle(string tutorialId = null)
        {
            var id = string.IsNullOrEmpty(tutorialId)
                ? TutorialProgressManager.Instance.NextTutorialId
                : tutorialId;
            if (string.IsNullOrEmpty(id))
            {
                // 课程已全部完成（IsTutorialDone，主菜单教学按钮已隐藏）——兜底回落 basics
                TideLog.Warn("[TutorialFlow] 新手课程已全部完成，无课可开——回落 basics（教学按钮应已隐藏）");
                id = TutorialProgressManager.BasicsId;
            }
            BattleEntry.Mode = BattleMode.Tutorial;
            BattleEntry.TutorialId = id;
            BattleEntry.StagedOpening = false; // 脚本化教学局（教学一至三）=立即启动（2026-10-19 防普通局五段开场旗标残留串模式）
        }

        /// <summary>第二段注入（midTransition，2026-10-16 教学一两段式·逻辑层单源）：ApplyRuntime
        /// 无视规则归一 skipScenario（田忌场面）。BattleScreen 的 reveal 消费共用本口
        /// （UI 侧随后自行对账刷新）。</summary>
        public static void ApplyMidTransitionScenario(GameCore core, TutorialConfig tutorial,
            GameBoard.BoardState board = null)
        {
            if (core == null || tutorial?.skipScenario == null) return;
            TutorialScenarioSeeder.ApplyRuntime(core, tutorial.skipScenario, board);
        }

        /// <summary>
        /// 对局终局上报（BattleScreen 胜负弹窗时调用）：教学局胜=关卡完成落档（负=进行中保留，
        /// 回菜单再点教学按钮重开）；挑战模式=按难度落战绩档（2026-10-06）。
        /// 其余对局（普通本地）忽略；例外：木桩 AI 档（DummyDifficulty=2）胜利落
        /// ChallengeProgressManager.NeuralDummyBeaten（2026-12-08 主界面 Amy 分支用）。
        /// 教学五毕业连战（2026-11-02 改版·2026-11-11 编为教学四·2026-12-13 挪为教学六·2026-12-15
        /// 自动效果课移出后顺延教学五）例外：连战进行中单场胜利不落档——过课判据=三场全胜，
        /// 记账与落档归终局弹窗链（BattleTutorialDirector.PromptGauntletOverAsync 调
        /// GraduationGauntlet.ReportWin，满 3 胜才 MarkTutorialCompleted）。
        /// </summary>
        public static void ReportBattleResult(BattleMode mode, bool playerWon)
        {
            // 木桩 AI 档（DummyDifficulty=2，训练后 NeuralAiDriver）胜利：落 ChallengeProgress 的
            // neuralDummyBeaten，供主界面 Amy「我应该做什么」最后一档用（2026-12-08）。
            if (playerWon && mode == BattleMode.LocalAI && BattleEntry.DummyTest
                && BattleEntry.DummyDifficulty == 2)
                ChallengeProgressManager.Instance.MarkNeuralDummyBeaten();

            if (mode == BattleMode.Tutorial)
            {
                if (BattleEntry.TutorialId == TutorialProgressManager.GraduationId
                    && GraduationGauntlet.Active)
                    return; // 连战单场胜负不落档（败局保胜场重试也在此拦截——落档只认三场全胜）
                if (playerWon)
                    TutorialProgressManager.Instance.MarkTutorialCompleted(BattleEntry.TutorialId);
                return;
            }
            if (mode == BattleMode.Challenge)
            {
                ChallengeProgressManager.Instance.RecordResult(BattleEntry.ChallengeDifficulty, playerWon);
            }
        }
    }
}
