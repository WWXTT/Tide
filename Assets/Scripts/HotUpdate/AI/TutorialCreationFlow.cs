using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;

namespace SynergyUI
{
    /// <summary>
    /// 教学五·做卡与卡组（2026-10-06 初建纯逻辑走查 · 2026-10-17 随创作课取消休眠 · 2026-12-13 以 creation
    /// 重建为教学五）：引导玩家走一遍创作链——新建一个效果 → 新建一张含该效果的卡 → 保存一套含该卡的卡组。
    /// 本类=纯逻辑两层，表现层（聚光灯覆盖层、界面切换、判据轮询）在 CreationGuide：
    ///
    /// ① 宏检查点（差集检测）：效果/卡没有创建标记字段，「新建」=以开课快照的 id 基线做差集（内容哈希 id——
    ///    内容变即 id 变，重存旧内容不误判）。三个合成界面在保存成功后调 Notify*（无参薄挂钩；本课未开/
    ///    已完成时零行为）。从卡内「+新建效果」再存卡的流程里效果落库发生在卡保存时——NotifyCardsChanged
    ///    同轮差集可同时达成检查点①②，两种创作路径（效果库直存/卡内新建）统一覆盖。
    ///    数据源可整体注入（验证器用内存假源，不碰真实文件）。
    /// ② 步骤机（TutorialConfig.creationGuide 步骤表）：每段=一个合成界面，步骤=解说块（intro）在前 +
    ///    操作链（do 与其后的 intro）在后。intro 由表现层点「确定」推进（ConfirmIntro）；do 由表现层轮询
    ///    判据达成后推进（NotifyDoDone）。段末 intro 确认=进入下一段（OnStepChanged 带新段号）；最后一段的
    ///    段末确认=OnLessonFinished（表现层回主菜单）。
    ///    断点续课：guideStep 只记解说块内的步号——重进时落在解说块=接着读；落在操作链=从链首重来
    ///    （未保存的界面内状态已丢；链首起已满足的 do 步由表现层轮询自动跳过，如副本已在则跳过「复制」）。
    ///
    /// 旧「最后一课镜像局」链（StartFinalChallenge/FinalChallengeActive/ReportFinalChallengeResult/
    /// ClearSession）2026-10-19 随三课制整删；ResolveDefaultMirrorDeck 保留=TestStartFlow 测试卡组
    /// 缺卡时的回落链。
    /// </summary>
    public static class TutorialCreationFlow
    {
        /// <summary>默认卡组名（测试链回落用；6 色主体卡组由用户后续制作）。</summary>
        public const string DefaultDeckName = "主体卡组";

        /// <summary>镜像回退卡组名（2026-10-15 定案）：主体卡组待制作期间回落用 红·快攻
        ///（现阶段唯一全量 30 张主题卡组，红+灰双色经济）。此前主体卡组缺失直接随机镜像=
        /// 全卡池彩虹手牌——「卡组文件已改纯、对局仍五颜六色」的根因（文件与对局卡源脱节）。</summary>
        public const string MirrorFallbackDeckName = "红·快攻";

        /// <summary>宏检查点推进事件（参数=新检查点号 1/2/3；表现层按 Creation.step 轮询即可，本事件留作日志/验证口）。</summary>
        public static event Action<int> OnStepAdvanced;

        /// <summary>本课完成事件（三个检查点走完时触发一次）。</summary>
        public static event Action OnLessonCompleted;

        /// <summary>步骤机步进事件（参数=段号、段内步号）。表现层据此刷新气泡/聚光灯；段号变化=该进入新界面。</summary>
        public static event Action<int, int> OnStepChanged;

        /// <summary>步骤机收尾事件（最后一段的段末解说确认——表现层回主菜单）。</summary>
        public static event Action OnLessonFinished;

        // 数据源（验证器 UseVerificationSources 整体替换；默认接真实序列化器）
        private static Func<List<string>> _effectIdsSource = DefaultEffectIdsSource;
        private static Func<List<(string cardId, List<string> effectIds)>> _cardEntriesSource = DefaultCardEntriesSource;
        private static Func<List<DeckData>> _decksSource = DefaultDecksSource;

        // 会话态（纯内存，不落盘；落盘的只有 TutorialProgressManager.Creation）。
        // 域重载关闭环境（EnterPlayModeOptions=3）下静态量跨 Play 存活——ResetStatics 清，防旧会话复活。
        private static bool _sessionActive;
        private static int _stageIndex = -1;
        private static int _stepIndex = -1;
        private static TutorialProgressManager _sessionProgress;

        // 差集结果缓存：数据源=文件读（LoadAll），表现层逐帧轮询判据不得直读——只在开课/保存挂钩时重算。
        private static HashSet<string> _newEffectsCache = new HashSet<string>();
        private static HashSet<string> _qualifyingCardsCache = new HashSet<string>();

        /// <summary>教学五会话在役（BeginSession 起，完成/退出止）。false 时步骤机各口零行为。</summary>
        public static bool SessionActive => _sessionActive;

        /// <summary>当前段号（0 起=效果合成器 / 1=卡牌编辑器 / 2=卡组构筑；未开会话=-1）。</summary>
        public static int StageIndex => _sessionActive ? _stageIndex : -1;

        /// <summary>当前段内步号（0 起；未开会话=-1）。</summary>
        public static int StepIndex => _sessionActive ? _stepIndex : -1;

        /// <summary>步骤表（TutorialConfig5.json 条目 creation 的 creationGuide；配置缺失=null）。</summary>
        public static CreationGuideSpec GuideSpec
            => TutorialLibrary.Get(TutorialProgressManager.CreationLessonId)?.creationGuide;

        /// <summary>当前段规格（越界/空段=null）。</summary>
        public static CreationGuideStageSpec CurrentStage
            => StageAt(_stageIndex);

        /// <summary>当前步规格（未开会话=null）。</summary>
        public static CreationGuideStepSpec Current
        {
            get
            {
                var stage = CurrentStage;
                return stage != null && _stepIndex >= 0 && _stepIndex < stage.steps.Count ? stage.steps[_stepIndex] : null;
            }
        }

        /// <summary>基线外的新效果 id 集（检查点差集缓存；表现层判据 card.effectAttached 与 @slotAdd 形态判定用）。</summary>
        public static HashSet<string> NewEffectIds => _newEffectsCache;

        /// <summary>含新效果的新卡 id 集（检查点差集缓存；表现层判据 deck.hasNewCard 用）。</summary>
        public static HashSet<string> QualifyingCardIds => _qualifyingCardsCache;

        /// <summary>域重载关闭防跨 Play 残留（TutorialMaskController.ResetStatics 同口径）：清会话态与事件，
        /// 旧 Play 的订阅方（已销毁的覆盖层）不得被新 Play 的步进事件唤醒。</summary>
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            EndSession();
            OnStepAdvanced = null;
            OnLessonCompleted = null;
            OnStepChanged = null;
            OnLessonFinished = null;
            _newEffectsCache = new HashSet<string>();
            _qualifyingCardsCache = new HashSet<string>();
        }

        /// <summary>验证口：注入内存假源（任一传 null=该源恢复默认）。编辑器验证器用，
        /// 验证完传三 null 复位。</summary>
        public static void UseVerificationSources(
            Func<List<string>> effectIds,
            Func<List<(string cardId, List<string> effectIds)>> cardEntries,
            Func<List<DeckData>> decks)
        {
            _effectIdsSource = effectIds ?? DefaultEffectIdsSource;
            _cardEntriesSource = cardEntries ?? DefaultCardEntriesSource;
            _decksSource = decks ?? DefaultDecksSource;
        }

        private static List<string> DefaultEffectIdsSource()
            => EffectLibrarySerializer.LoadAll().Select(g => g.id).ToList();

        private static List<(string cardId, List<string> effectIds)> DefaultCardEntriesSource()
            => CardConfigSerializer.LoadAll().Select(cd => (
                   cd.ID,
                   (cd.Effects ?? new List<CardEffectData>())
                       .Where(fx => fx != null)
                       .Select(ContentHasher.HashEffectOf)
                       .ToList()))
               .ToList();

        /// <summary>卡组源（2026-10-22）：DeckCatalog 合并口——玩家存档 + 只读预组（红·快攻已在
        /// TutorialData 预组里，回退链照常命中）。</summary>
        private static List<DeckData> DefaultDecksSource()
            => DeckCatalog.LoadAll();

        // ======================================== 开课 / 宏检查点（差集检测） ========================================

        /// <summary>开课（CreationGuide.Start 的第一步）：快照基线、占进行中标记。
        /// 已完成/进行中调用为幂等（不重拍基线——差集口径必须锚定首次开课时点）。</summary>
        public static void BeginLesson(TutorialProgressManager progress = null)
        {
            var p = progress ?? TutorialProgressManager.Instance;
            if (p.CompletedTutorials.Contains(TutorialProgressManager.CreationLessonId)) return;
            if (p.Creation == null)
            {
                p.WriteCreationState(new CreationLessonData
                {
                    step = 0,
                    baselineEffects = _effectIdsSource(),
                    baselineCards = _cardEntriesSource().Select(e => e.cardId).ToList(),
                });
            }
            p.SetCurrentTutorial(TutorialProgressManager.CreationLessonId);
        }

        /// <summary>宏检查点（-1=未开课；0-3 见 CreationLessonData.step）。表现层判据 effect.saved /
        /// card.saved / deck.saved 轮询本口（不另发事件）。会话在役时会话绑定的进度实例优先
        ///（验证器可注入独立存档），否则读运行时单例。</summary>
        public static int CurrentStep(TutorialProgressManager progress = null)
        {
            var p = progress ?? (_sessionActive ? _sessionProgress : null) ?? TutorialProgressManager.Instance;
            return p?.Creation?.step ?? -1;
        }

        /// <summary>效果库保存成功后（合成界面效果库模式薄挂钩）：差集检测宏检查点。</summary>
        public static void NotifyEffectsChanged(TutorialProgressManager progress = null)
            => Evaluate(progress ?? TutorialProgressManager.Instance);

        /// <summary>卡表保存成功后：差集检测宏检查点（卡内新建效果在卡保存时落库——检查点①②可同轮达成）。</summary>
        public static void NotifyCardsChanged(TutorialProgressManager progress = null)
            => Evaluate(progress ?? TutorialProgressManager.Instance);

        /// <summary>卡组保存成功后：差集检测宏检查点③。</summary>
        public static void NotifyDecksChanged(TutorialProgressManager progress = null)
            => Evaluate(progress ?? TutorialProgressManager.Instance);

        private static void Evaluate(TutorialProgressManager p)
        {
            var c = p.Creation;
            if (c == null || c.step >= 3) return; // 未开课/已完成：零行为
            if (p.CompletedTutorials.Contains(TutorialProgressManager.CreationLessonId)) return;

            RefreshCaches(c);
            var newEffects = _newEffectsCache;
            bool changed = false;

            // 检查点①：效果库出现基线外的新效果
            if (c.step < 1 && newEffects.Count > 0)
            {
                c.step = 1;
                c.effectId = newEffects.First();
                changed = true;
                OnStepAdvanced?.Invoke(1);
            }

            // 检查点②：基线外的新卡，且其效果引用含新建效果（覆盖替换产生的新 id 同样算新建）
            if (c.step == 1 && newEffects.Count > 0)
            {
                var firstCardId = _qualifyingCardsCache.FirstOrDefault();
                if (firstCardId != null)
                {
                    c.step = 2;
                    c.cardId = firstCardId;
                    changed = true;
                    OnStepAdvanced?.Invoke(2);
                }
            }

            // 检查点③：任一已存卡组含合格新卡 → 本课完成
            if (c.step == 2 && _qualifyingCardsCache.Count > 0)
            {
                var qualifyingIds = _qualifyingCardsCache;
                var deck = _decksSource().FirstOrDefault(d =>
                    d?.cardIds != null && d.cardIds.Any(qualifyingIds.Contains));
                if (deck != null)
                {
                    c.step = 3;
                    c.deckName = deck.name;
                    changed = true;
                    OnStepAdvanced?.Invoke(3);
                }
            }

            if (!changed) return;
            p.WriteCreationState(c);
            if (c.step >= 3)
            {
                p.MarkTutorialCompleted(TutorialProgressManager.CreationLessonId);
                OnLessonCompleted?.Invoke();
            }
        }

        /// <summary>差集重算并写缓存（开课/保存挂钩时调——数据源是文件读，不做逐帧）。</summary>
        private static void RefreshCaches(CreationLessonData c)
        {
            _newEffectsCache = NewEffectsOf(c);
            _qualifyingCardsCache = QualifyingCards(c, _newEffectsCache)
                .Select(e => e.cardId).ToHashSet();
        }

        private static HashSet<string> NewEffectsOf(CreationLessonData c)
            => _effectIdsSource()
                .Where(id => !string.IsNullOrEmpty(id) && !c.baselineEffects.Contains(id))
                .ToHashSet();

        private static List<(string cardId, List<string> effectIds)> QualifyingCards(
            CreationLessonData c, HashSet<string> newEffects)
            => _cardEntriesSource().Where(e =>
                   !string.IsNullOrEmpty(e.cardId)
                   && !c.baselineCards.Contains(e.cardId)
                   && e.effectIds != null && e.effectIds.Any(newEffects.Contains))
               .ToList();

        // ======================================== 步骤机（会话） ========================================

        /// <summary>开步骤机会话（CreationGuide.Start 调，紧随 BeginLesson）：按存档落点定位段与步。
        /// 返回 false=不可开（未开课/已完成/步骤表缺失或该段为空）——调用方回落不开课。</summary>
        public static bool BeginSession(TutorialProgressManager progress = null)
        {
            var p = progress ?? TutorialProgressManager.Instance;
            var c = p.Creation;
            var guide = GuideSpec;
            if (c == null || c.step >= 3 || guide?.stages == null || guide.stages.Count == 0) return false;

            int stage = Math.Max(0, Math.Min(c.step, guide.stages.Count - 1));
            if (StageAt(stage) == null) return false; // 配置缺陷：该段无有效步骤

            _sessionProgress = p;
            _stageIndex = stage;
            _stepIndex = ResumeIndexOf(guide.stages[stage], c.guideStep);
            _sessionActive = true;
            RefreshCaches(c); // 判据差集缓存：续课时存档已推进而缓存可能为空
            return true;
        }

        /// <summary>结束会话（退出教学/收尾/覆盖层销毁）。进行中标记与存档进度保留——下次开课按存档续。</summary>
        public static void EndSession()
        {
            _sessionActive = false;
            _stageIndex = -1;
            _stepIndex = -1;
            _sessionProgress = null;
        }

        /// <summary>解说步确认（表现层「确定」钮）：当前步为 intro 才推进；段末确认=进入下一段或整课收尾。</summary>
        public static void ConfirmIntro()
        {
            if (!_sessionActive) return;
            var stage = CurrentStage;
            var step = Current;
            if (stage == null || step == null || step.type != "intro") return;

            int next = _stepIndex + 1;
            if (next < stage.steps.Count)
            {
                SetStep(next);
                return;
            }

            // 段末确认：进下一段（段号变化=表现层换界面），最后一段=收尾事件
            var stages = GuideSpec?.stages;
            if (stages != null && _stageIndex + 1 < stages.Count)
            {
                int nextStage = _stageIndex + 1;
                if (StageAt(nextStage) == null)
                {
                    UnityEngine.Debug.LogError("[CreationGuide] 教学五步骤表：下一段无有效步骤——停在当前段末（检查 TutorialConfig5.json）");
                    return;
                }
                _stageIndex = nextStage;
                SetStep(0);
                return;
            }
            EndSession();
            OnLessonFinished?.Invoke();
        }

        /// <summary>操作步判据达成（表现层轮询到当前 do 步的 until 成立时调）：只认当前 do 步自己的判据，
        /// 推进到下一步。段末步必须是 intro（验证器把守）——越界不推进并报错。</summary>
        public static void NotifyDoDone(string until)
        {
            if (!_sessionActive || string.IsNullOrEmpty(until)) return;
            var stage = CurrentStage;
            var step = Current;
            if (stage == null || step == null || step.type != "do" || step.until != until) return;

            int next = _stepIndex + 1;
            if (next >= stage.steps.Count)
            {
                UnityEngine.Debug.LogError("[CreationGuide] 教学五步骤表：段末步是操作步（应为 intro 转场步）——检查 TutorialConfig5.json");
                return;
            }
            SetStep(next);
        }

        private static void SetStep(int index)
        {
            _stepIndex = index;
            PersistGuideStep();
            OnStepChanged?.Invoke(_stageIndex, _stepIndex);
        }

        /// <summary>续课步落档：只记解说块内的步号——操作链内一律记链首（链内界面状态不落盘，重进从链首重来）。</summary>
        private static void PersistGuideStep()
        {
            var p = _sessionProgress;
            var c = p?.Creation;
            var stage = CurrentStage;
            if (c == null || stage == null) return;
            int firstDo = FirstDoIndexOf(stage);
            int store = _stepIndex;
            if (firstDo >= 0 && store > firstDo) store = firstDo;
            if (c.guideStep == store) return;
            c.guideStep = store;
            p.WriteCreationState(c);
        }

        /// <summary>段内首个操作步下标（无 do 步=-1）。</summary>
        public static int FirstDoIndexOf(CreationGuideStageSpec stage)
        {
            var steps = stage?.steps;
            if (steps == null) return -1;
            for (int i = 0; i < steps.Count; i++)
                if (steps[i] != null && steps[i].type == "do") return i;
            return -1;
        }

        /// <summary>重进落点：解说块内按存档步号接着读（封顶到首个操作步）；无操作步封顶到末步。</summary>
        public static int ResumeIndexOf(CreationGuideStageSpec stage, int guideStep)
        {
            int count = stage?.steps?.Count ?? 0;
            if (count == 0) return 0;
            int firstDo = FirstDoIndexOf(stage);
            int cap = firstDo < 0 ? count - 1 : firstDo;
            return Math.Max(0, Math.Min(guideStep, cap));
        }

        private static CreationGuideStageSpec StageAt(int index)
        {
            var stages = GuideSpec?.stages;
            if (stages == null || index < 0 || index >= stages.Count) return null;
            var stage = stages[index];
            return stage != null && stage.steps != null && stage.steps.Count > 0 ? stage : null;
        }

        // ======================================== 默认镜像卡组（测试链回落） ========================================

        /// <summary>默认卡组镜像解析链（2026-10-15 定案，2026-10-19 起唯一消费方=TestStartFlow
        /// 测试卡组缺卡回落）：主体卡组（待制作）→ 红·快攻（镜像回退卡组）→ 随机镜像（最后兜底）。
        /// 双方同用一份卡组（保住「镜像」语义）；发牌走 InitGame 正常洗牌抽卡。</summary>
        public static List<CardData> ResolveDefaultMirrorDeck()
        {
            var decks = _decksSource();
            foreach (var name in new[] { DefaultDeckName, MirrorFallbackDeckName })
            {
                var deckData = decks.FirstOrDefault(d => d != null && d.name == name);
                if (deckData?.cardIds == null)
                {
                    TideLog.Warn($"[TutorialCreation] 镜像卡组 {name} 不存在——继续回落");
                    continue;
                }
                var cards = TutorialLibrary.BuildDeck(deckData.cardIds);
                if (cards.Count >= GameCore.OpeningHandSize) return cards;
                TideLog.Warn($"[TutorialCreation] 镜像卡组 {name} 张数不足（{cards.Count}）——继续回落");
            }
            TideLog.Warn("[TutorialCreation] 主体卡组/红·快攻 均不可用——回落随机镜像（三套预组随机其一，仅保镜像语义）");
            return BattleController.RandomDeck();
        }
    }
}
