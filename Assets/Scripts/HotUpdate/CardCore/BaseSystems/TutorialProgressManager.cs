using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 教学进度管理器（2026-10-06 教学逻辑层）：首次登录在 persistentDataPath 建档（仿
    /// ElementUnlockManager 范式：惰性单例 + TideJson + 每次变更即写、缺档回落默认并落盘），
    /// 记录已完成教学关卡。UI 层（主菜单按钮显隐）后续只读本类，不再自持进度状态。
    /// 状态机（2026-10-19 定三课制 · 2026-11-09 加 basics_plus · 2026-11-11 重编号为四课制 ·
    /// 2026-12-13 扩为六课制·同日教学四建课入序 · 2026-12-15 新五课制：基础战斗 → 效果分类 → 条件分支 →
    /// 自研卡组 → 毕业连战；自动效果课移出序列）：
    /// 建档零进度 → 按 CourseOrder 逐课推进（basics 基础战斗 → effect_category 效果分类 →
    /// conditional_branching 条件分支 → creation 自研卡组〔2026-12-13 建，2026-12-15 由教学五提前到教学四〕→
    /// graduation 毕业连战〔教学五；Boss 战 2026-11-02 退役改预组三连战〕）→ CourseOrder 全部完成=教学整体完成
    ///（IsTutorialDone，主菜单教学按钮隐藏/联机入口外露——2026-10-25 本地对战按钮退役）。
    /// 无任何跳过/免教学路径——教学按钮纯进度路由。
    /// （旧「结业镜像局」环节 2026-10-19 随三课制整删：finalChallengeDone 字段/MarkFinalChallengeDone/
    ///   ShouldShowFinalChallenge 全链退役，旧档多余键反序列化自动忽略，天然兼容。）
    /// </summary>
    public sealed class TutorialProgressManager
    {
        /// <summary>基础教学关卡 id（与教学配置档 TutorialConfig1.json 条目、BattleEntry.TutorialId 缺省一致）。
        /// 2026-10-16 教学一改版：两段式基础教学回炉重造（介绍段+攻防段），重新进序列第一位；
        /// 旧长教学的「不进序列」口径随之退役。</summary>
        public const string BasicsId = "basics";

        /// <summary>第二课·效果分类关卡 id（2026-11-09 建·2026-11-11 升格教学二·2026-12-15
        /// 教学二重做为主动效果分类课）：basics 之后、conditional_branching 之前的脚本化教学局
        /// （TutorialConfig2.json 条目）——四段：①生物主动效果（扣费/体力/激励恢复体力后再次发动）
        /// ②奇迹速度（对手 2 速卡 → 寒冬连锁 → 冻结地导致支付失败）③奇迹抉择（教学奇迹·14
        /// 三模式）④总结（completeOnConfirm 收尾）。原关键词课（现归档夹具 10 段 / 16 关键词；
        /// 2026-12-26 删狩猎段，原 17 关键词）已归档至
        /// TideSim/Fixtures/TutorialConfigKeywordLegacy.json（不随 TutorialLibrary 装载，仅回归）。
        /// 进 CourseOrder 后已通关老档 IsTutorialDone 翻回 false（教学按钮重现/联机重新门禁）——
        /// 补完本课即恢复，设计使然。2026-12-15 进度标识由 basics_plus 改为 effect_category，旧档残留
        /// basics_plus 失效（需重上本课）。</summary>
        public const string EffectCategoryId = "effect_category";

        /// <summary>原教学四·自动效果关卡 id（2026-12-13 建·连接光环与全局光环）：脚本化教学局教两种不用发动的
        /// 自动效果——连接光环（箭头指着谁谁受益、没指着的不受益、来源离场即失效）与全局光环（合成界面写作
        /// 「范围光环」：改写规则的仪典 + 压低对面全体属性；同名全场只能有一个、载体离场即失效）
        /// （TutorialConfigAutoEffects.json 条目，教学卡在 TutorialData）。2026-12-13 建课前为六课制的预留
        /// 编号位；入 CourseOrder 后已通关老档 IsTutorialDone 翻回 false（教学按钮重现/联机重新门禁）——
        /// 补完本课即恢复，与 2026-11-09 加教学二同口径。2026-12-15 新五课制移出 CourseOrder（配置与
        /// 常量保留，不计入 IsTutorialDone，也不在主菜单进度按钮出现）。</summary>
        public const string AutoEffectsId = "auto_effects";

        /// <summary>第四课·自研卡组关卡 id（2026-12-13 建·2026-12-15 由第五课提前到第四课）：
        /// 聚光灯强引导带玩家走通三个合成界面
        ///（效果合成器 → 卡牌编辑器 → 卡组构筑），新建一个效果 → 新建一张含该效果的卡 → 保存一套含该卡的卡组。
        /// 无战斗剧本、不是 TutorialConfig 战斗条目——步骤表在 TutorialConfig4.json 的 creationGuide 字段，
        /// 走查机制=TutorialCreationFlow（差集检查点+步骤机）+ CreationGuide（聚光灯覆盖层）；
        /// 主菜单教学按钮对下一课=本 id 分流到 CreationGuide.Start（不经 StartTutorialBattle）。
        /// 旧取消版创作课 id「chuangzuo」（2026-10-17 退出序列）随本课建立作废：旧档 completed 残留惰性不认。</summary>
        public const string CreationLessonId = "creation";

        /// <summary>第三课·条件分支关卡 id（2026-10-19 建·2026-11-11 重编号教学二→教学三·2026-12-15
        /// 新五课制中位于效果分类之后，主标题改条件分支）：脚本化教学局教
        /// 主动效果——消灭/封被动类奇迹、倒计时、运势、拼点、死亡计数、元素充盈、团结、诅咒/祝福、
        /// 有限分支（金框提示）（TutorialConfig3.json 条目，教学卡在 TutorialData；光环/规则光环内容
        /// 已移出五课序列，本课配置不含）。进度/语音标识 2026-12-15 改为 conditional_branching——旧档
        /// completed 残留旧标识失效（需重上本课）。</summary>
        public const string ConditionalBranchingId = "conditional_branching";

        /// <summary>第五课·毕业连战关卡 id（2026-10-18 建·2026-11-02 改版为预组三连战
        /// GraduationGauntlet（Boss 战退役）·2026-11-11 重编号教学三→教学四·2026-12-13 随教学五插入与
        /// 教学四预留位再挪为教学六·2026-12-15 自动效果课移出五课序列后顺延为教学五，进度标识改为
        /// graduation）：走战场五段式开局
        ///（掷币+战场选卡组·BattleOpeningDirector），
        /// 三场全胜过课。2026-12-15 id 改为 graduation——旧档 completed 残留旧标识失效（需重上本课；
        /// 旧档残留的连战进行中键 2026-10-21 随判据退役，反序列化自动忽略）。</summary>
        // 2026-12-26：毕业连战 graduation 课程已移除（TutorialConfig5.json 删除、移出 CourseOrder）——常量留作墓碑，勿再引用。
    public const string GraduationId = "graduation";

        /// <summary>新手课程序列（2026-12-15 新五课制：基础战斗 → 效果分类 → 条件分支 → 自研卡组 → 毕业连战；
        /// 自动效果课由课序移出）：
        /// basics 基础战斗 → effect_category 效果分类 → conditional_branching 条件分支 →
        /// creation 自研卡组（2026-12-26：毕业连战 graduation 移除——四课完成即教学整体完成），
        /// 全部完成=教学整体完成（IsTutorialDone）。
        /// 旧取消版创作课 id「chuangzuo」（2026-10-17 取消，2026-12-13 以 creation 重建）：旧档 completed
        /// 残留惰性、currentTutorial=chuangzuo 序列外自动作废（NextTutorialId 现行口径）。</summary>
        public static readonly string[] CourseOrder =
            { BasicsId, EffectCategoryId, ConditionalBranchingId, CreationLessonId }; // 2026-12-26：毕业连战 graduation 移除（教学四完成即教学整体完成）

        private const string SAVE_FILE = "TutorialProgress.json";

        private static TutorialProgressManager _instance;

        /// <summary>运行时单例（真实存档路径；首次访问即建档——"首次登录创建教学进程"）。</summary>
        public static TutorialProgressManager Instance
            => _instance ??= new TutorialProgressManager(Path.Combine(TidePaths.PersistentDataPath, SAVE_FILE));

        private readonly string _savePath;
        private TutorialProgressData _data;

        /// <summary>进度变更事件（UI 按钮显隐/换文案的后续接线点）。</summary>
        public event Action OnProgressChanged;

        private TutorialProgressManager(string savePath)
        {
            _savePath = savePath;
            LoadOrCreate();
        }

        /// <summary>验证口：按指定存档路径构造独立实例（编辑器验证器用临时文件，
        /// 不碰真实存档；本类其余 API 均为实例方法，天然可注入）。</summary>
        public static TutorialProgressManager CreateForVerification(string savePath)
            => new TutorialProgressManager(savePath);

        /// <summary>云存档还原后重置单例（2026-10-23 云存档接入）：下次访问按新落盘数据重建。
        /// 旧实例的事件订阅随之失效——订阅方（主菜单等）须在 CloudSyncService.OnRestored 重订。</summary>
        public static void ResetForCloudRestore() => _instance = null;

        // ======================================== 查询 ========================================

        /// <summary>已完成的教学关卡 id 集。</summary>
        public IReadOnlyList<string> CompletedTutorials => _data.completedTutorials;

        /// <summary>进行中的教学关卡 id（null=未开始/已完成）。</summary>
        public string CurrentTutorial => _data.currentTutorial;

        /// <summary>新手课程序列（CourseOrder）是否全部完成（2026-12-15 起五课制：现役五课全部完成=教学整体完成；
        /// 换序/换标识后的旧档按序列首个未完成课续上）。</summary>
        public bool IsCourseCompleted
            => CourseOrder.All(id => _data.completedTutorials.Contains(id));

        /// <summary>教学整体完成（2026-12-15 起五课制：CourseOrder 全完成即完成——结业镜像局环节早已退役）——
        /// 主菜单解除门禁（教学按钮隐藏、联机入口外露）的判据。</summary>
        public bool IsTutorialDone => IsCourseCompleted;

        /// <summary>主菜单是否门禁（true=只显示教学按钮；教学未完成期间）。</summary>
        public bool ShouldGateMainMenu => !IsTutorialDone;

        /// <summary>教学四·自研卡组走查状态（2026-12-13 以 creation 重建；2026-12-15 由教学五提前到教学四；
        /// 曾为旧创作课 chuangzuo 的休眠机制）。
        /// null=未开课；差集判定「新建」的开课基线 + 宏检查点进度 + 解说段续课步。</summary>
        public CreationLessonData Creation => _data.creation;

        /// <summary>下一步要开的教学关卡 id（进行中优先 → 序列中第一个未完成 → 全完成=null）。
        /// null=新手课程已全部走完（CourseOrder 全完成=IsTutorialDone，主菜单教学按钮已隐藏）。
        /// 2026-10-17 教学一改版兼容：tianji 攻防段并入 basics 第二段移出 CourseOrder——旧档残留的
        /// currentTutorial=tianji（序列外）作废，按序列首门未完成课取。</summary>
        public string NextTutorialId
        {
            get
            {
                if (!string.IsNullOrEmpty(_data.currentTutorial)
                    && System.Array.IndexOf(CourseOrder, _data.currentTutorial) >= 0)
                    return _data.currentTutorial;
                return CourseOrder.FirstOrDefault(id => !_data.completedTutorials.Contains(id));
            }
        }

        // ======================================== 写入 ========================================

        /// <summary>教学关卡完成落档（幂等；清进行中标记——含序列外残留作废，2026-10-17）。</summary>
        public void MarkTutorialCompleted(string tutorialId)
        {
            var id = string.IsNullOrEmpty(tutorialId) ? BasicsId : tutorialId;
            if (!_data.completedTutorials.Contains(id))
                _data.completedTutorials.Add(id);
            if (_data.currentTutorial == id)
                _data.currentTutorial = null;
            else if (!string.IsNullOrEmpty(_data.currentTutorial)
                     && System.Array.IndexOf(CourseOrder, _data.currentTutorial) < 0)
                _data.currentTutorial = null; // tianji 等序列外残留：并入教学一后作废
            SaveAndNotify();
        }

        /// <summary>教学四走查状态写入（TutorialCreationFlow 专用：宏检查点推进/解说段续课步变化时整组替换落档）。</summary>
        public void WriteCreationState(CreationLessonData creation)
        {
            _data.creation = creation;
            SaveAndNotify();
        }

        /// <summary>进行中关卡占位（仅当前为空时写入——不抢占其他课的进行中标记）。</summary>
        public void SetCurrentTutorial(string tutorialId)
        {
            if (string.IsNullOrEmpty(tutorialId)
                || !string.IsNullOrEmpty(_data.currentTutorial))
                return;
            _data.currentTutorial = tutorialId;
            SaveAndNotify();
        }

        private void SaveAndNotify()
        {
            SaveState();
            TideLog.Info("[TutorialProgress] 进度更新："
                         + $"current={_data.currentTutorial ?? "—"} done={IsTutorialDone}");
            OnProgressChanged?.Invoke();
        }

        // ======================================== 存取 ========================================

        private void LoadOrCreate()
        {
            try
            {
                if (File.Exists(_savePath))
                {
                    var loaded = TideJson.FromJson<TutorialProgressData>(File.ReadAllText(_savePath));
                    if (loaded != null)
                    {
                        _data = loaded;
                        _data.completedTutorials ??= new List<string>();
                        return;
                    }
                    TideLog.Warn("[TutorialProgress] 存档不可解析，按缺档重建");
                }
            }
            catch (Exception ex)
            {
                TideLog.Error($"[TutorialProgress] 读档失败 - {ex.Message}（按缺档重建）");
            }

            // 首次登录建档（2026-10-18 定案：纯课程模型——无跳过询问，建档即零进度，
            // 首点教学=直进教学一；旧档 skipAskPending/skipChosen/skipped 多余键反序列化自动忽略）
            _data = new TutorialProgressData();
            SaveState();
            TideLog.Info($"[TutorialProgress] 首次登录建档：{_savePath}");
        }

        private void SaveState()
        {
            try
            {
                var directory = Path.GetDirectoryName(_savePath);
                if (!Directory.Exists(directory))
                    Directory.CreateDirectory(directory);
                File.WriteAllText(_savePath, TideJson.ToJson(_data, true));
            }
            catch (Exception ex)
            {
                TideLog.Error($"[TutorialProgress] 存档失败 - {ex.Message}");
            }
        }

        [Serializable]
        private class TutorialProgressData
        {
            public List<string> completedTutorials = new List<string>();
            public string currentTutorial;
            public CreationLessonData creation; // 教学四走查状态（null=未开课；旧档缺列兼容）
        }
    }

    /// <summary>教学四·自研卡组走查状态（2026-12-13 以 creation 重建·2026-12-15 由教学五提前到教学四；
    /// 旧创作课 chuangzuo 2026-10-17 取消后
    /// 休眠至今）：差集判定「新建」的开课基线 + 宏检查点进度（单调推进）+ 解说段续课步。
    /// 属主=TutorialProgressManager（单存档单源）；读写逻辑在 TutorialCreationFlow。</summary>
    [Serializable]
    public class CreationLessonData
    {
        /// <summary>宏检查点进度：0=未开始 1=效果已新建 2=含新效果的卡已新建 3=含新卡的卡组已保存（本课完成）。</summary>
        public int step;
        /// <summary>检查点①记档：新建效果 id（内容哈希）。</summary>
        public string effectId;
        /// <summary>检查点②记档：含新建效果的卡 id。</summary>
        public string cardId;
        /// <summary>检查点③记档：含新建卡的卡组名（留档对账用——旧「最后一课镜像局加载」消费方 2026-10-19 已删）。</summary>
        public string deckName;
        /// <summary>解说段续课步（2026-12-13）：当前界面内读到的步号（0 起，只记到首个操作步之前——
        /// 操作链重进从链首重来，见 TutorialCreationFlow.BeginSession）。换界面时归 0；旧档缺列=0。</summary>
        public int guideStep;
        /// <summary>开课时效果库 id 快照（新建=当前 − 基线）。</summary>
        public List<string> baselineEffects = new List<string>();
        /// <summary>开课时卡表 id 快照。</summary>
        public List<string> baselineCards = new List<string>();
    }
}
