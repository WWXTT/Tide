using CardCore;

namespace SynergyUI
{
    /// <summary>
    /// 教学讲解语音的目录映射（2026-12-14 定案）：语音从旧
    /// Assets/Data/TutorialData/TutorialAudio 迁到 Assets/Audio/Voice 后，按课程分 Teaching1..5
    ///（2026-12-15 新五课制）：教学一 basics = Teaching1、教学二 effect_category 效果分类 = Teaching2
    ///（语音文件名前缀 effect_category）、
    /// 教学三 conditional_branching 条件分支 = Teaching3、教学四 creation 自研卡组 = Teaching4、教学五 graduation 毕业连战 =
    /// Teaching5（auto_effects 自动效果已移出五课序，不再映射）。BattleTutorialDirector/CreationGuideOverlay 共用，避免把所有课程的
    /// 语音硬编码到同一目录。YooAsset Audio 组按文件名寻址，所以运行时 address 仍只是 audio 名
    /// （basics_01 等），这里的路径只用于编辑器直读回退。
    /// </summary>
    public static class TutorialAudioPaths
    {
        private const string Root = "Assets/Audio/Voice/";

        /// <summary>课程 id → 语音子目录（Teaching1..5；未知/空按教学一兜底）。</summary>
        public static string FolderOf(string tutorialId)
        {
            switch (tutorialId)
            {
                case TutorialProgressManager.BasicsId: return "Teaching1";
                case TutorialProgressManager.EffectCategoryId: return "Teaching2";
                case TutorialProgressManager.ConditionalBranchingId: return "Teaching3";
                case TutorialProgressManager.CreationLessonId: return "Teaching4";
                case TutorialProgressManager.GraduationId: return "Teaching5";
                default: return "Teaching1";
            }
        }

        /// <summary>编辑器直读路径（YooAsset 包内仍按 audio 文件名寻址）。</summary>
        public static string EditorPath(string tutorialId, string audio)
            => Root + FolderOf(tutorialId) + "/" + audio + ".mp3";
    }
}
