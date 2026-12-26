using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using Tide.HotUpdate;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// 教学导演（2026-10-18 BattleScreen 功能拆分第六块外迁·最后一块）：教学局开局装配
    /// （StartGame=卡组/剧本 AI/引导链/守卫应答器）、介绍段配音卡片（TipPanel+语音）、
    /// 引导步推进消费（reveal 显隐指令/过场交回合）、教学横幅（toast 底层·HookBanner 订阅
    /// TutorialGuide.OnStepAdvanced）、终局分发（Retry/Complete 弹窗+重开序列）。
    /// 纯 C# 类——全部依赖经 ctor Func/Action 注入（CombatChoreographer 先例）；静态事件
    /// 订阅自管生命周期（UnhookBanner=OnExit 首段退订——僵尸订阅教训 2026-10-17）。
    /// </summary>
    internal sealed class BattleTutorialDirector
    {
        private readonly Func<RectTransform> _root;
        private readonly Func<GameCore> _core;
        private readonly Func<BattleController> _ctrl;
        private readonly Func<BattleFieldView> _field;
        private readonly BattleToastHub _toast;
        private readonly Func<string, string, string, UniTask<bool?>> _showTip;
        private readonly Action _back;
        private readonly Action _refreshField;
        private readonly Action _refreshFans;
        private readonly Action _endTurnFan;
        private readonly Func<bool> _gameEnded;
        private readonly Action<bool> _setGameEnded;
        private readonly Action _armFanFlyIn; // 抽牌飞入武装（2026-12-01 延迟起跳局：发牌先于 GameStartEvent——
                                              // 见 DealOpeningAsync 注释）；null=未注入（普通路径不需要）
        private readonly Action _restartBattleMusic; // 失败重开庭内重播战斗曲（2026-12-14 修 BGM 缺失）；null=未注入

        private RectTransform Root => _root();
        private GameCore Core => _core();
        private BattleController Ctrl => _ctrl();
        private BattleFieldView Field => _field();

        // ---- 段落账（2026-10-19 教学二多段化：midTransition 依次换场） ----
        // 段号 0=scenario 首段；1=skipScenario（首个换场步）；n≥2=phaseScenarios[n-2]。
        // _phaseStarts[n]=第 n 段的引导步号（常驻重置按钮按段回退的落点）。
        private int _phaseIndex;
        private readonly List<int> _phaseStarts = new List<int> { 0 };

        /// <summary>延迟起跳在途（2026-12-01 教学一掷币前无回合定案）：StartGame 挂账未消费——
        /// 引擎停在 NotStarted（无回合/无 GameStartEvent），dealOpening 发牌演出收口后经
        /// TryBeginDeferredStart 补跳（BattleController.BeginDeferredScenarioStart）。StartGame 开头
        /// 复位防跨局残留；段 0 重置路径（引擎已 Running、挂账已空）二次触发=幂等空转。</summary>
        private bool _deferredStart;

        /// <summary>holdStandby 确认序列在途（2026-12-14）：解说卡【确定】与顶部横幅都可确认，
        /// 双击/两路同帧点击只允许跑一次「补抽→推进主阶段」——否则重复抽牌。</summary>
        private bool _resumingStandby;

        /// <summary>脚本化续接（2026-10-19）：终局发生但引导链上仍有换场步（当前步起向后任一
        /// reveal=midTransition）——上段考验的预设击杀（教学二段二最后一发），由换场步异步续接
        /// （终局撤销+重铺下一段）；BattleScreen.OnGameOverFan 据此跳过终局弹窗与过课落档。
        /// 尾段击杀（后续无换场步）=真正的课程终局，正常弹窗落档。</summary>
        public bool IsScriptedContinuation
        {
            get
            {
                if (!TutorialGuide.Active) return false;
                var steps = TutorialGuide.Steps;
                for (int i = TutorialGuide.StepIndex; i < steps.Count; i++)
                    if (steps[i] != null && steps[i].reveal == "midTransition")
                        return true;
                return false;
            }
        }
        private bool GameEnded => _gameEnded();

        private GameObject _introPanel; // TipPanel 实例（2026-10-17：改用预制体，见 ShowIntroPanel）
        private GameObject _tipPanelPrefab; // 惰性加载（Assets/Art/Prefab/TipPanel.prefab：msg=文案、btn-ok=确定）
        private AudioSource _voiceSource;
        private int _voiceSerial; // 连续换段防错播（加载完成时本段可能已被点走）
        private bool _guideHooked;

        /// <summary>在役导演实例（2026-10-20 双换场修复）：HookBanner 夺位。旧实例（屏 Replace/
        /// OnExit 中断等僵尸订阅）各自持有**独立的段账**（_phaseIndex 落后）——收到同一
        /// OnStepAdvanced 会用旧账重放换场（实测段六b 双「新考验开始」+同场面重铺）。非在役实例
        /// 收到事件即自拆订阅；在役卸钩时清位。</summary>
        private static BattleTutorialDirector _activeDirector;

        public BattleTutorialDirector(Func<RectTransform> root, Func<GameCore> core,
            Func<BattleController> ctrl, Func<BattleFieldView> field, BattleToastHub toast,
            Func<string, string, string, UniTask<bool?>> showTip, Action back,
            Action refreshField, Action refreshFans, Action endTurnFan,
            Func<bool> gameEnded, Action<bool> setGameEnded, Action replayOpening = null,
            Func<bool> presentationBusy = null, Action armFanFlyIn = null, Action restartBattleMusic = null)
        {
            _root = root;
            _core = core;
            _ctrl = ctrl;
            _field = field;
            _toast = toast;
            _showTip = showTip;
            _back = back;
            _refreshField = refreshField;
            _refreshFans = refreshFans;
            _endTurnFan = endTurnFan;
            _gameEnded = gameEnded;
            _setGameEnded = setGameEnded;
            _replayOpening = replayOpening;
            _presentationBusy = presentationBusy;
            _armFanFlyIn = armFanFlyIn;
            _restartBattleMusic = restartBattleMusic;
        }

        /// <summary>表现在途探针（2026-10-20 运势段被截修复）：回放导演 Busy——步间停顿/
        /// 末步等待期视觉门瞬空，导演在途才是权威判据（其延迟演出队列非空必伴随 Busy）。
        /// null=未注入（防御：只等视觉门）。</summary>
        private readonly Func<bool> _presentationBusy;

        /// <summary>第二课（主动效果）重开战场（2026-10-19 掷币演出挪战场）：Manager.Replace&lt;BattleScreen&gt;——
        /// 弹栈重入战屏，五段式开场整体重放（重掷硬币+重选卡组=「换卡组新局」教学语义保持；
        /// 旧口径 Back 回对局准备屏随 PreMatchScreen 整删退役）。null=未注入（防御：回落 Back）。</summary>
        private readonly Action _replayOpening;

        /// <summary>静态引导订阅退订（OnExit 首段——僵尸订阅教训：OnExit 中途异常截断会让
        /// OnStepAdvanced 摄着旧实例跨局复活）。</summary>
        public void UnhookBanner()
        {
            if (_guideHooked)
            {
                TutorialGuide.OnStepAdvanced -= OnGuideStepAdvanced;
                CardCore.EventManager.Instance.Unsubscribe<CardCore.TurnEndEvent>(OnTrialTurnEndArm);
                CardCore.EventManager.Instance.Unsubscribe<CardCore.Attribute.HealEvent>(OnBlessingHealAutoAdvance);
                _guideHooked = false;
            }
            if (_activeDirector == this) _activeDirector = null;
        }

        /// <summary>终局教学分发（OnGameOverFan 转发——Retry/Complete 弹窗与重开序列）。</summary>
        public void PromptBattleOver(bool win)
        {
            if (BattleEntry.Mode != BattleMode.Tutorial) return;
            // 教学五毕业连战（2026-11-02 改版·2026-11-11 编为教学四·2026-12-13 挪为教学六·2026-12-15 顺延教学五）：胜场记账+场间/再战/通关弹窗链全归连战口
            if (BattleEntry.TutorialId == TutorialProgressManager.GraduationId)
            {
                PromptGauntletOverAsync(win).Forget();
                return;
            }
            if (!win)
                PromptTutorialRetryAsync().Forget(); // 教学一/二/三败局：考验原地重开（终局撤销+重铺）
            else if (BattleEntry.TutorialId == TutorialProgressManager.BasicsId)
                PromptTutorialCompleteAsync().Forget(); // 教学第一阶段（basics）通关：结算弹窗，确定回主菜单
            else if (BattleEntry.TutorialId == TutorialProgressManager.EffectCategoryId)
                PromptTutorialCompleteAsync("你已完成第二课的教学").Forget(); // 效果分类课通关（2026-12-15 重做为主动效果分类课；原关键词课归档）：落档在 ReportBattleResult win 路径已统一处理
            else if (BattleEntry.TutorialId == TutorialProgressManager.ConditionalBranchingId)
                PromptTutorialCompleteAsync("你已完成第三课的教学").Forget(); // 第三课（条件分支/conditional_branching，2026-12-15 顺延）通关：同 basics 结算口径
        }

        /// <summary>连续讲解型多段课（效果分类课 effect_category；2026-12-13 起自原关键词课推广）——
        /// 换场无「考验」语义（toast 用「下一段」），败局重开按段回退不整课重铺。</summary>
        private static bool ContinuousLesson(string tutorialId)
            => tutorialId == TutorialProgressManager.EffectCategoryId;

        /// <summary>引导/守卫提示接线（教学步骤事件驱动，幂等——重入只补绑防重复订阅）。
        /// 2026-10-16 用户定案：横幅提示合并 lbl-toast——guide-banner 节点退役（找到即隐藏
        /// 不再写入），文案改写 toast 底层（UpdatePromptBanner→_toast.SetBase）。
        /// 2026-10-16 教学一两段式：intro 讲解步=点击横幅推进（面板代码兜底挂 Button，不改 prefab）；
        /// reveal 演出指令在此消费（midTransition=第二段注入，分区渐进显示后续接）。</summary>
        public void HookBanner()
        {
            if (_guideHooked) return;
            var legacy = UiKit.FindDeep(Root, "guide-banner") as RectTransform;
            if (legacy != null) legacy.gameObject.SetActive(false); // 旧横幅退役隐藏（防 prefab 默认 active 残影）
            _activeDirector = this; // 在役夺位（2026-10-20 双换场修复）：旧实例收到同一 OnStepAdvanced 会用各自落后的段账重放换场
            TutorialGuide.OnStepAdvanced -= OnGuideStepAdvanced; // 先减后加（2026-10-17）：同实例残留订阅幂等去重
            TutorialGuide.OnStepAdvanced += OnGuideStepAdvanced;
            CardCore.EventManager.Instance.Subscribe<CardCore.TurnEndEvent>(OnTrialTurnEndArm); // 考验必杀武装点（2026-10-20 定案）
            CardCore.EventManager.Instance.Subscribe<CardCore.Attribute.HealEvent>(OnBlessingHealAutoAdvance); // 段七祝福回血自动交回合（2026-10-21）
            _toast.AttachIntroClick(OnToastIntroClicked); // intro 讲解步=点击横幅推进（2026-10-16 教学一两段式；hub 内幂等单次）
            _guideHooked = true;
        }

        /// <summary>考验必杀武装（2026-10-20 用户设计："玩家操作完结束回合，下一个回合对手的直伤"）：
        /// P1 结束回合时已处于末段（后续无段）且当前引导步=击杀等待（luckuse，考验解说已读完、
        /// 玩家已拿到并打完考验回合）→ 武装 ScriptedAi，其下个回合开场直伤致死=考验失败重挑。
        /// 换场/重铺时刻不武装（RunMidTransition 一律先解除）——旧"末段换场即武装"在换场落
        /// end 点击（回合翻转前）时武装，AI 紧接的回合会在玩家拿到考验回合前就把人打死。</summary>
        private void OnTrialTurnEndArm(CardCore.TurnEndEvent e)
        {
            if (_activeDirector != null && _activeDirector != this) return;
            if (e?.TurnPlayer == null || Core == null || e.TurnPlayer != Core.Player1) return;
            if (_scriptedAi == null || TutorialGuide.Current == null
                || TutorialGuide.Current.type != "luckuse") return; // 考验等待步在位=已拿到考验回合
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (PhaseScenarioOf(tutorial, _phaseIndex + 1) != null) return; // 非末段
            _scriptedAi.TrialPressureArmed = true;
            Debug.Log("[BattleScreen] 考验回合结束未击杀——必杀直伤已武装（下个对手回合开场结算）");
        }

        /// <summary>段七祝福自动交回合闩锁（2026-10-21 当晚修幽灵二次交回合）：**静态按回合号去重**。
        /// 当晚日志实证：自动交回合异步在数回合后（玩家考验回合内）再次触发 _endTurnFan——把考验
        /// 回合提前结束，引发连环换场重铺/AI 多抽牌/牌库计数错乱。改为闩锁记「已自动交回合的
        /// 回合号」（静态=僵尸导演实例同号一并去重），执行前再核同回合+段七+end 步+轮到玩家。</summary>
        private static int _blessingAutoEndFiredTurn = -1;

        /// <summary>段七祝福回血自动交回合（2026-10-21）：祝福结算（准备抽牌→CurseSystem 发作→回复）
        /// 发生在玩家回血回合的开始，此后引导步 end#2 全闸只等玩家手点结束回合——改为回血表现
        /// 播完后自动交回合进入最终考验（换场/AI 考验回合/玩家考验回合首抽与手点完全同路径）。
        /// 触发口径：段七在账+当前步=end+治疗目标=P1+实效量>0；按回合号一次性（重置重入段七=
        /// 新祝福回合号，天然可再触发）。</summary>
        private void OnBlessingHealAutoAdvance(CardCore.Attribute.HealEvent e)
        {
            if (_activeDirector != null && _activeDirector != this) return;
            if (Core == null) return;
            if (BattleEntry.TutorialId != TutorialProgressManager.ConditionalBranchingId) return; // conditional_branching 段七专属（2026-11-09：effect_category 段5 系命回血同型事件不可误触发）
            if (_phaseIndex != 7) return; // 段七（诅5红+祝5绿）在账
            if (e?.Target != Core.Player1 || e.Amount - e.Overfill <= 0) return;
            if (!TutorialGuide.Active || TutorialGuide.Current == null
                || TutorialGuide.Current.type != "end") return;
            int turn = Core.TurnEngine.TurnNumber;
            if (_blessingAutoEndFiredTurn == turn) return; // 同回合已触发（含僵尸实例同帧竞争）
            _blessingAutoEndFiredTurn = turn;
            AutoEndTurnAfterHealFxAsync(turn).Forget();
        }

        /// <summary>等祝福回血表现播完再自动交回合：先等演出真正接管视觉门（回放抑制期
        /// op 随帧延迟播出——门瞬空≠演完；短超时兜底防演出被吞死等），再等门归零+
        /// 回放导演收尾（ConsumeMidTransitionAsync 同款口径）。**幽灵拦截（当晚实测）**：等待期
        /// 跨过回合边界（首次交回合已完成/进入后续回合）、步骤已非段七 end 步、或已非玩家回合
        /// ——一律放弃，绝不二次交回合。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid AutoEndTurnAfterHealFxAsync(int turnNo)
        {
            await Cysharp.Threading.Tasks.UniTask.Yield();
            int guard = 0;
            while (Field != null && !Field.VisualsBusy && guard++ < 120)
                await Cysharp.Threading.Tasks.UniTask.Yield();
            if (Field != null) await Field.WaitVisualsIdleAsync();
            if (_presentationBusy != null)
                while (_presentationBusy()) await Cysharp.Threading.Tasks.UniTask.Yield();
            if (Core == null || Ctrl == null || Ctrl.TurnPlayer != Core.Player1) return;
            if (Core.TurnEngine.TurnNumber != turnNo) return; // 迟发幽灵：已是后续回合——放弃
            if (_phaseIndex != 7 || !TutorialGuide.Active || TutorialGuide.Current == null
                || TutorialGuide.Current.type != "end") return;
            Debug.Log("[BattleScreen] 祝福回血表现播完——自动交回合进入最终考验");
            _endTurnFan();
        }

        private void OnGuideStepAdvanced(int stepIndex)
        {
            if (_activeDirector != null && _activeDirector != this)
            {
                UnhookBanner(); // 僵尸实例自拆（2026-10-20 双换场修复：实测段六b 双「新考验开始」=滞后段账的旧实例重铺）
                return;
            }
            if (Root == null) return; // 僵尸订阅自防（2026-10-17）：本工程 EnterPlayModeOptions=3 禁域重载——
            // 停止 Play 不走框架 OnExit 退订，静态事件摄着旧实例跨 Play 复活；UI 已销毁（Root 假空）即不再响应
            RefreshBanner();
            // 换场步（2026-10-19 多段化）：midTransition=换场续接。**栈空→同步执行**（intro 确认推进/
            // EndTurn 栈内推进时栈必空——重铺落在回合翻转前，AI 从新牌库抽牌=牌库对比门的前提）；
            // **栈忙→异步等结算**（play 步在宣言即推进、击杀/结算在后——必须等打完再重铺）。
            if (stepIndex >= 0 && stepIndex < TutorialGuide.Steps.Count
                && TutorialGuide.Steps[stepIndex] != null
                && TutorialGuide.Steps[stepIndex].reveal == "midTransition")
            {
                if (Core != null && Core.StackEngine != null
                    && (!Core.StackEngine.IsEmpty || Core.StackEngine.IsResolving))
                    ConsumeMidTransitionAsync(stepIndex).Forget();
                else
                    RunMidTransition(stepIndex);
                return;
            }
            ConsumeReveal(stepIndex);
            // 介绍段卡片（2026-10-17 配音改版）：intro 步一律走模态卡片（带 audio 播语音，无 audio=文字卡片）；
            // 其余步骤（操作教学/引导完成）一律收卡片回落横幅。
            var step = TutorialGuide.Current;
            // 延迟起跳兜底（2026-12-01）：非 intro 步（element/play 等操作步）到达而挂账未消费
            //（配置漂移：dealOpening 步被删/跳过）——NotStarted 态操作步会被 GameActions 状态闸
            // 拒绝=教学卡死，此处强制补跳。intro 步的正规触发点在 ShowIntroPanelAfterCombatAsync
            //（dealOpening 演出收口后），midTransition 分支已提前 return 不经过此口。
            if (step != null && step.type != "intro") TryBeginDeferredStart();
            if (step != null && step.type == "intro")
            {
                // intro 解说卡一律等前段表现收口再弹（2026-10-20 运势段被截修复，原 aiGuard/
                // waitTurnStart 两特判通用化）：步进点常落在结算/回放在途（luckuse 末击轮询、
                // aiGuard 结算探针、waitTurnStart 回合事件、deathtoll 计满…）——弹早了会把
                // 未播完的演出（掷骰浮字/伤害/回放步间节拍）盖进下一段解说。
                ShowIntroPanelAfterCombatAsync(step, stepIndex).Forget();
            }
            else
            {
                CloseIntroPanel();
                // 操作步弹窗（2026-12-14）：放地/召唤/攻击/守卫/结束步先弹讲解卡；确认只解锁操作、
                // 不推进步骤，由后续真实操作探针推进（弹窗期间 TutorialGuide 的操作闸关闭）。
                if (step != null && step.actionPopup)
                    ShowIntroPanel(step, advanceOnConfirm: false, actionPopup: true);
                // 操作步配音（2026-10-23 v5 全程配音定案）：非 intro 步带 audio 同样播音——
                // 步进即起声（元素合成/召唤/攻击/守卫解说随操作落点播）；**victory 步例外**
                //（2026-10-24）：进入=自由挑战开始，胜利解说须等真赢（见下方完成时播放）
                else if (step != null && !string.IsNullOrEmpty(step.audio) && step.type != "victory")
                    PlayTutorialVoiceAsync(step.audio).Forget();
            }

            // 胜利步配音在完成时播（2026-10-24）：引导全部完成（步进号=步数，末步=victory 带
            // audio）=玩家真赢——此刻与通关弹窗（PromptBattleOver→Complete 弹窗）同拍起声
            if (stepIndex >= TutorialGuide.Steps.Count && TutorialGuide.Steps.Count > 0)
            {
                var doneStep = TutorialGuide.Steps[TutorialGuide.Steps.Count - 1];
                if (doneStep != null && doneStep.type == "victory" && !string.IsNullOrEmpty(doneStep.audio))
                    PlayTutorialVoiceAsync(doneStep.audio).Forget();
                // completeOnConfirm 收尾步（2026-11-09 basics_plus → 2026-12-15 effect_category）：确认即整课完成——落档+结算弹窗
                //（无需打到终局；胜利落档口 ReportBattleResult 不经过，此处显式 MarkTutorialCompleted）。
                if (doneStep != null && doneStep.completeOnConfirm)
                {
                    TutorialProgressManager.Instance.MarkTutorialCompleted(BattleEntry.TutorialId);
                    PromptTutorialCompleteAsync(CompleteTitleOf()).Forget();
                }
            }

            // 教学表现层（2026-11-21 遮罩/高亮/暂停计划 §6）：非 intro 步=步进即挂遮罩/高亮
            //（暂停若配了也在此挂）；intro 步=清上部残留、等解说卡摆出时再挂（解说摆出来→暂停
            // 同拍，卡在遮罩之上不受糊——ShowIntroPanel 应用点）；引导完成=全清。
            // 旧档无三块=空操作零变化（ApplyStep 内判空）。
            if (step == null)
                TutorialFocusController.Clear();
            else if (step.type != "intro")
                TutorialFocusController.ApplyStep(Root, step);
            else
                TutorialFocusController.ApplyStep(Root, null); // 只清视觉：pause 等卡出来再挂

            // 考验开局（2026-10-17）：过场卡（basics_12·aiTurnOnConfirm）确定即把回合交给对手——
            // 援军全清重铺后=对手进攻回合（OnEndTurnFan 现成序列：EndTurn→等翻 P2→驱动剧本 AI）。
            // 先武装下一准备阶段挂起（basics_18 的 holdStandbyNoDraw），防 AI 结束回合后直接滑进主阶段。
            ArmStandbyHoldIfNeeded(stepIndex);
            if (stepIndex > 0 && stepIndex <= TutorialGuide.Steps.Count
                && TutorialGuide.Steps[stepIndex - 1] != null
                && TutorialGuide.Steps[stepIndex - 1].aiTurnOnConfirm)
                _endTurnFan();
        }

        /// <summary>准备阶段挂起预武装（2026-12-14 basics_18）：当前步或下一步带 holdStandby 时，
        /// 在对手结束回合/下个回合开始前置 TurnEngine.HoldStandbyAdvance——AI 回合结束后的
        /// 准备阶段自动化照跑（重置+抽牌），但停在 Standby 等解说卡确认，不会直接滑进主阶段。
        /// basics_08 的起手 holdStandby 走 TryBeginDeferredStart 自己再置一次（幂等）。</summary>
        private void ArmStandbyHoldIfNeeded(int stepIndex)
        {
            if (Core?.TurnEngine == null || TutorialGuide.Steps == null) return;
            bool arm = false;
            if (stepIndex >= 0 && stepIndex < TutorialGuide.Steps.Count)
            {
                var cur = TutorialGuide.Steps[stepIndex];
                arm |= cur != null && cur.holdStandby;
            }
            if (stepIndex + 1 >= 0 && stepIndex + 1 < TutorialGuide.Steps.Count)
            {
                var next = TutorialGuide.Steps[stepIndex + 1];
                arm |= next != null && next.holdStandby;
            }
            if (arm) Core.TurnEngine.HoldStandbyAdvance = true;
        }

        /// <summary>引导链收尾（completeOnConfirm）结算弹窗标题：新五课序中带该收尾步的现役课=effect_category
        ///（教学二·效果分类）。auto_effects 自动效果已移出五课序。</summary>
        private string CompleteTitleOf()
            => "你已完成第二课的教学";

        /// <summary>换场续接（2026-10-19 教学二多段化）·异步壳：等一帧+栈收口（play 步在宣言即推进，
        /// 击杀/结算在其后——重铺必须等全部结算落地）+ 表现播毕（人机节奏同口），随后走同步换场核心。
        /// 2026-10-20 排演定版：**不再按 StepIndex 放弃**——旧守卫在玩家于等待期确认 intro 卡时静默
        /// 放弃换场，段账漏进账导致后续换场全部铺错段（段五中途重铺/段七滞后重铺把祝福蒸发）；
        /// 现由换场核心的「步序推导段号+陈旧跳过+重入守卫」自治（晚到的旧换场自然跳过或幂等）。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid ConsumeMidTransitionAsync(int stepIndex)
        {
            await Cysharp.Threading.Tasks.UniTask.Yield();
            int guard = 0;
            while (Core != null && Core.StackEngine != null
                   && (!Core.StackEngine.IsEmpty || Core.StackEngine.IsResolving)
                   && guard++ < 600)
                await Cysharp.Threading.Tasks.UniTask.Yield();
            if (Field != null) await Field.WaitVisualsIdleAsync();
            if (_presentationBusy != null) // 回放导演在途（步间停顿门瞬空）——重铺会拆掉残余演出，等收尾
                while (_presentationBusy()) await Cysharp.Threading.Tasks.UniTask.Yield();
            RunMidTransition(stepIndex);
        }

        /// <summary>换场核心（同步）：终局撤销（脚本化续接——上段把对手打死的局，恢复运行才能重铺，
        /// 败局重开 ResumeFromEnded 同款）→ ApplyRuntime 重铺目标段场面+落段账（_phaseIndex/_phaseStarts）
        /// → 段首解说卡换场后弹出（含 basics 的 aiTurnOnConfirm 确认交回合链）。
        /// JumpTo 分段回退重入时：段账已就位（目标段=当前账段）只重弹卡不重铺不进账。
        /// 段号=步序推导（2026-10-20 排演定版）：第 N 个换场步=第 N 段，与配置一一对应——
        /// 不受异步竞态/重复触发/账本漂移影响，账不符时以步序为准回写自愈。</summary>
        private void RunMidTransition(int stepIndex)
        {
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            // 段号按步序推导（换场步#1=段1 skipScenario…#8=段8 考验）——自愈曾发生的漏进账漂移
            int seq = 0;
            for (int i = 0; i <= stepIndex && i < TutorialGuide.Steps.Count; i++)
                if (TutorialGuide.Steps[i] != null && TutorialGuide.Steps[i].reveal == "midTransition")
                    seq++;
            int targetPhase = Math.Max(1, seq);
            if (targetPhase < _phaseIndex) return; // 陈旧异步尾：更后的段已应用——跳过（防回退重铺）
            var target = PhaseScenarioOf(tutorial, targetPhase);
            if (target == null || Core == null || _ctrl == null)
            {
                Debug.LogWarning("[BattleScreen] midTransition 换场目标场面缺失（phaseScenarios 配置不足）——跳过");
                return;
            }

            // 必杀武装改挂玩家考验回合结束（2026-10-20 用户设计定案"操作完结束回合，下一回合对手直伤"）：
            // 换场/重铺一律先**解除**（防段切换/重试残留误杀）——真正的武装点在 OnTrialTurnEndArm
            //（P1 结束回合且已处于末段、当前步=击杀等待 luckuse 时）。旧口径"末段换场即武装"会在
            // 换场落点击时（回合翻转前）武装，AI 紧接回合开场直伤=玩家还没拿到考验回合就被打死。
            if (_scriptedAi != null)
                _scriptedAi.TrialPressureArmed = false;
            // 分段回退重入（TryResetTrial→JumpTo）：目标段已在账上=本步刚重铺过，只补段首卡
            if (_phaseStarts.Count > targetPhase && _phaseStarts[targetPhase] == stepIndex
                && _phaseIndex == targetPhase)
            {
                ShowIntroPanel(TutorialGuide.Steps[stepIndex]);
                return;
            }
            if (GameEnded && Core.StateManager != null)
            {
                if (!Core.StateManager.ResumeFromEnded())
                {
                    Debug.LogWarning("[BattleScreen] 换场续接失败：终局撤销被拒（非 Ended？）——保持终局画面");
                    return;
                }
                _setGameEnded(false);
            }
            TutorialScenarioSeeder.ApplyRuntime(Core, target, Ctrl.Board);
            _phaseIndex = targetPhase;
            while (_phaseStarts.Count <= targetPhase) _phaseStarts.Add(stepIndex);
            _phaseStarts[targetPhase] = stepIndex;
            InTrialSegment = true; // 换场后均为考验段（常驻重置按钮分流口径）
            BattleRevealDirector.End(); // 介绍段演出全恢复（考验段=完整呈现）
            Ctrl.Board?.Resync();
            _refreshField();
            _refreshFans();
            // 过渡 toast 按课分流（效果分类课 effect_category）：连续讲解型课程
            //（效果分类课/自动效果课）无「考验」语义
            _toast.Show(ContinuousLesson(BattleEntry.TutorialId) ? "下一段" : "新考验开始！");
            if (TutorialGuide.Steps[stepIndex] != null)
                ShowIntroPanel(TutorialGuide.Steps[stepIndex]); // 段首解说卡在换场后弹出
        }

        /// <summary>段号→场面（0=scenario 首段；1=skipScenario 段二；n≥2=phaseScenarios[n-2]）。</summary>
        private TutorialScenario PhaseScenarioOf(TutorialConfig tutorial, int phase)
        {
            if (tutorial == null) return null;
            if (phase == 0) return tutorial.scenario;
            if (phase == 1) return tutorial.skipScenario;
            var list = tutorial.phaseScenarios;
            int i = phase - 2;
            return list != null && i >= 0 && i < list.Count ? list[i] : null;
        }

        /// <summary>表现收口后再弹解说卡（intro 通用路径·2026-10-20 运势段被截修复）：先让一帧令
        /// 演出接管（结算探针推进时编舞器尚未 BeginVisual），再等视觉门归零+回放导演收尾
        ///（步间停顿/末步等待期门瞬空——导演 Busy 是权威在途判据）；期间步骤又被推进
        ///（不应发生）则放弃本次弹卡。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid ShowIntroPanelAfterCombatAsync(
            TutorialGuideStepSpec step, int stepIndex)
        {
            await Cysharp.Threading.Tasks.UniTask.Yield();
            if (TutorialGuide.StepIndex != stepIndex) return;
            while ((Field != null && Field.VisualsBusy)
                   || (_presentationBusy != null && _presentationBusy()))
                await Cysharp.Threading.Tasks.UniTask.Yield();
            if (TutorialGuide.StepIndex != stepIndex) return;
            // 掷币演出（2026-11-23 验收定案）：coinToss 步解说卡**弹出前**先播——文本时序=投币
            // 演出完了才讲对应步；旧「开局先掷」早于全部讲解=演出无上下文，已废。
            if (step.coinToss)
            {
                await PlayCoinTossAsync();
                if (TutorialGuide.StepIndex != stepIndex) return; // 演出期间步骤被推进（横幅点击）=放弃本次弹卡
            }
            // 起手发牌（2026-11-23 验收定案）：dealOpening 步——解说卡弹出前把起手实抽出来
            //（双方各 GameCore.OpeningHandSize 张〔2026-12-25 定稿版=5，单源常量不写死〕；AI 静默同铺），
            // 播完才弹卡讲「各抽起手张数/准备阶段再抽 GameCore.DrawPerTurn 张」——解说文案本身在
            // TutorialConfig 配置（不在代码），改常量须同步改配置文案。
            if (step.dealOpening)
            {
                await DealOpeningAsync();
                if (TutorialGuide.StepIndex != stepIndex) return; // 发牌期间步骤被推进=放弃本次弹卡
                // 延迟起跳补跳（2026-12-01 掷币前无回合定案；2026-12-14 修正落点）：只在发牌收口后
                // 起跳——旧版把此调用放在 if 外，第一张 intro 卡弹出前就起跳（进场景即进回合并弹准备
                // 阶段假暂停窗）；holdStandby 步（basics_08）起跳后停在准备阶段，等解说卡确认再抽牌进主。
                TryBeginDeferredStart(step.holdStandby);
            }
            // basics_18 准备阶段解说（holdStandbyNoDraw）：对手回合可能还在收尾——先等回合真正翻到
            // 我方（准备阶段已挂起），再弹重置状态讲解，避免把“你的回合”卡弹在对手回合/主阶段。
            if (step.holdStandbyNoDraw && Core?.TurnEngine != null)
            {
                while (TutorialGuide.StepIndex == stepIndex
                       && Core.TurnEngine.TurnPlayer == Core.Player2)
                    await Cysharp.Threading.Tasks.UniTask.Yield();
                if (TutorialGuide.StepIndex != stepIndex) return;
            }
            ShowIntroPanel(step);
        }

        /// <summary>起手发牌序列（dealOpening 步专用，2026-11-23 验收定案）：scenario 手牌清空、
        /// deck 序=摸牌序（锁牌库序不洗）——玩家 GameCore.OpeningHandSize 张（2026-12-25 定稿版=5）
        /// 一张一张实抽（引擎 DrawCard→DrawFlyIn 表现，每张等表现收口），AI 静默同铺；准备阶段的
        /// 准备阶段抽牌（首回合 = DrawPerTurnForTurn(1) = 2）不在此发——basics_08 解说卡确认后由 ResumeStandbyAfterHoldAsync 补抽。
        /// 空库防线：scenario.deck 须 ≥ 起手 + 准备抽 + 对局期抽牌 + 备用（TutorialConfig 文案同步）。</summary>
        private async Cysharp.Threading.Tasks.UniTask DealOpeningAsync()
        {
            // 抽牌飞入武装前移（2026-12-01 延迟起跳局）：正常路径 GameStartEvent（起跳时）置
            // _fanFlyArmed=true 后抽牌才飞（BattleScreen.ArmDrawFlyInSeat 门）——延迟局发牌发生在
            // GameStartEvent **之前**，不手动武装则起手飞入演出全被吞（v5 验收表现回退）。
            _armFanFlyIn?.Invoke();
            var core = Core;
            if (core?.ZoneManager == null || core.Player1 == null || core.Player2 == null) return;
            int opening = GameCore.OpeningHandSize;
            for (int i = 0; i < opening; i++)
            {
                core.ZoneManager.DrawCard(core.Player1);
                if (Field != null) await Field.WaitVisualsIdleAsync(); // 一张一张：上一张飞入收口再抽下一张
            }
            for (int i = 0; i < opening; i++)
                core.ZoneManager.DrawCard(core.Player2); // AI 手牌不可见=静默同铺（「双方各抽起手张数」）
            if (Field != null) await Field.WaitVisualsIdleAsync();
            Debug.Log($"[Tutorial] 起手发牌完成：双方各 {opening} 张（准备阶段抽 {GameCore.DrawPerTurnForTurn(core.TurnEngine?.TurnNumber ?? 1)} 张待解说确认）");
        }

        /// <summary>教学掷币演出（coinToss 步专用，2026-11-23 验收定案）：BattleCoinToss 与五段式段三
        /// 同款（rest=中线正中格 CenterTile/板心兜底；2026-12-14 链速格迁 x4 后硬币仍落正中 x3），结果钉蓝=我方先手（教学剧本按 P1 先手编排；后手 +5 永久护甲
        /// 补偿仍归 GameCore.SecondPlayerArmorBonus 单源〔2026-12-23 D2 回迁：10 层临时护甲改版退役〕，
        /// scenario firstPlayer=P1）。**无快进**
        ///（skipRequested 恒 false——教学不需要点击快进功能）。纯演出——不触碰引擎先后手。</summary>
        private async Cysharp.Threading.Tasks.UniTask PlayCoinTossAsync()
        {
            var tile = BattleHudRow.CenterTile;
            var rest = tile != null ? tile.position
                : BattleBoardGrid.Root != null
                    ? BattleBoardGrid.Root.TransformPoint(BattleBoardGrid.LocalBounds().center)
                    : Vector3.zero;
            bool playerFirst = await BattleCoinToss.PlayAsync(rest, () => false, true); // 教学不设快进（2026-11-23 验收定案：点击快进功能不需要）
            Debug.Log("[Tutorial] 掷币演出落定 playerFirst=" + playerFirst + "（钉蓝=我方先手）");
        }

        /// <summary>新步骤成为当前步时的演出指令消费（2026-10-17 语音联动地块显隐定案）：
        /// midTransition=换场步（已上移 OnGuideStepAdvanced 异步续接）；board/zone:*/hand/units=
        /// 独占显示语音描述的区块（BattleRevealDirector.Solo——讲哪个亮哪个）。多令牌（2026-10-19
        /// 教学二段一）：逗号分隔逐个消费（units,hand=生物出场+手牌就位；all=棋盘全亮）。
        /// 解闸类 token（zone:role 建柱/units 出场/hand 亮手牌）随后触发对应对账刷新。</summary>
        private void ConsumeReveal(int stepIndex)
        {
            if (stepIndex < 0 || stepIndex >= TutorialGuide.Steps.Count) return;
            var step = TutorialGuide.Steps[stepIndex];
            if (step == null || string.IsNullOrEmpty(step.reveal)) return;
            foreach (var raw in step.reveal.Split(','))
            {
                var token = raw.Trim();
                if (token.Length == 0) continue;
                BattleRevealDirector.Solo(token);
                // 解闸/藏柱类 token 须随后对账：zone:role/heroes 解柱闸建柱（对手柱建后隐藏），all=操作
                // 预告段解除双方柱隐藏，RefreshField 让柱当场显隐（2026-10-18；2026-11-09 己方柱
                // 同口——独占段 activation/right/mid/p1-land 藏柱也靠这次对账消费；
                // 2026-11-21 heroes=basics_02 确定后角色浮现，只解柱闸不 Solo 藏格；lands=地牌行
                // 浮现须对账重建图标/计数/glow）；
                // hand 解手牌闸填手牌；units 解单位闸（RefreshField 建单位=生物出场）；
                // props（卡组堆/漩涡）/board（裸格子）即刻生效不依赖对账
                if (token == "zone:role" || token == "heroes" || token == "all" || token == "units"
                    || token == "lands"
                    || token == "zone:activation" || token == "zone:right" || token == "zone:mid"
                    || token == "zone:p1-land") _refreshField();
                else if (token == "hand") _refreshFans();
            }
        }

        /// <summary>第二段注入（midTransition）：TutorialFlow.ApplyMidTransitionScenario 逻辑层单源
        /// （清双方场面/手牌/牌库/地牌、生命 20/20 重置（2026-10-17 晚改值）、凭空铺教学生物）；
        /// 本侧只做 UI 对账（Resync/双刷）与提示。</summary>
        private void ApplyMidTransition()
        {
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (tutorial?.skipScenario == null || Core == null || _ctrl == null)
            {
                Debug.LogWarning("[BattleScreen] midTransition 注入条件不满足（skipScenario/核心未就绪）——跳过");
                return;
            }
            TutorialFlow.ApplyMidTransitionScenario(Core, tutorial, Ctrl.Board);
            InTrialSegment = true; // midTransition=考验段开始（2026-10-19 常驻重置按钮分流口径）
            BattleRevealDirector.End(); // 介绍段演出全恢复（第二段=田忌场面完整呈现）
            Ctrl.Board?.Resync();
            _refreshField();
            _refreshFans();
            _toast.Show("双方援军登场！");
        }

        /// <summary>intro 讲解步推进口：横幅被点击且当前步为 intro 才推进（其余步骤误点无害）。
        /// holdStandby 步（basics_08 起手 / basics_18 后续准备）必须走确认序列（该补抽才补抽→推进
        /// 主阶段），不能直接 Notify——否则引擎留在准备阶段、挂起永不清=教学卡死。</summary>
        private void OnToastIntroClicked()
        {
            if (!TutorialGuide.Active || TutorialGuide.Current?.type != "intro") return;
            if (TutorialGuide.Current.holdStandby)
            {
                ResumeStandbyAfterHoldAsync(TutorialGuide.StepIndex).Forget();
                return;
            }
            TutorialGuide.NotifyIntroConfirmed();
        }

        /// <summary>介绍/操作步卡片（2026-10-17；2026-12-14 扩 actionPopup）：TipPanel 预制体（msg=大字
        /// 文案；btn-ok=「确定」、btn-no 隐藏）+播放配音。advanceOnConfirm=false 时确定只收卡/解锁操作，
        /// 不推进步骤（放地/召唤等待真实操作）；actionPopup=true 同时压 TutorialGuide 操作闸防提前推进。
        /// 弃全屏模态遮罩——黑屏拦射线导致盘面悬停全不可用；TipPanel 只占自身矩形，
        /// 期间玩家可自由悬停棋盘查看点位信息（引导闸在逻辑层锁操作，不靠遮罩）。
        /// 语音文件缺失静默继续（文字照常显示，点确定推进）。</summary>
        private void ShowIntroPanel(TutorialGuideStepSpec step, bool advanceOnConfirm = true, bool actionPopup = false)
        {
            CloseIntroPanel();
            int stepIndex = TutorialGuide.StepIndex; // holdStandby 确认后核对步骤（异步收口防重复推进）
            // 教学表现层（2026-11-21 遮罩/高亮/暂停计划 §6）：解说摆出来→遮罩/高亮/暂停同拍挂
            //（intro 步的唯一应用点——步进期只清残窗）；配音随暂停继续播（ignoreListenerPause）。
            TutorialFocusController.ApplyStep(Root, step);
            if (_tipPanelPrefab == null)
                _tipPanelPrefab = HotUpdateAssets.Load<GameObject>("TipPanel", UiKit.PrefabPath("TipPanel"));
            if (_tipPanelPrefab == null)
            {
                Debug.LogWarning("[BattleScreen] TipPanel.prefab 加载失败——文案回落横幅（点横幅仍可推进）");
                PlayTutorialVoiceAsync(step.audio).Forget();
                return;
            }
            var panel = UnityEngine.Object.Instantiate(_tipPanelPrefab, Root, false);
            panel.name = "tip-panel";
            // 弹窗在 mask 下面（2026-11-23 用户定案，Hierarchy 列表序）：遮罩图由 TutorialMaskController
            // 代码创建且此刻已是末位兄弟（BattleUI 层级最下面·盖全部烘焙 UI），本面板 SetAsLastSibling
            // 排到遮罩之后=视觉在遮罩之上——解说文案/确定钮不被糊、可读可点（intro 步先 ApplyStep
            // 挂遮罩再走到这里，次序天然成立）。
            panel.transform.SetAsLastSibling();
            PositionTipPanelDynamic(panel.transform as RectTransform); // 动态摆位：不盖开洞展示目标
            var rt = panel.transform as RectTransform;
            var msgTmp = UiKit.FindDeep(rt, "msg")?.GetComponent<TMP_Text>();
            if (msgTmp != null) msgTmp.text = step.hint;
            var btn = UiKit.FindDeep(rt, "btn-ok");
            var button = btn != null ? btn.GetComponent<Button>() : null;
            if (button != null)
            {
                var lbl = button.GetComponentInChildren<TMP_Text>(true);
                if (lbl != null) lbl.text = "确定"; // 预制体改双按钮后 label 运行时赋文（2026-10-17）
                button.onClick.AddListener(() =>
                {
                    BattlePauseBus.ResumeByConfirm(); // 教学暂停恢复（2026-11-21）：确定=恢复口之一（未暂停=no-op）
                    if (step.holdStandby)
                    {
                        // 准备阶段解说确认（2026-12-14）：先收卡→补抽 GameCore.DrawPerTurn 张（准备阶段回合抽）→
                        // 等飞入表现收口→解除挂起并推进主阶段→再推进到下一步（basics_12）。
                        ResumeStandbyAfterHoldAsync(stepIndex).Forget();
                        return;
                    }
                    CloseIntroPanel();
                    if (advanceOnConfirm) TutorialGuide.NotifyIntroConfirmed();
                    else _refreshFans(); // 操作步弹窗确认：解锁手牌/场地按钮显示
                });
            }
            var noBtn = UiKit.FindDeep(rt, "btn-no");
            if (noBtn != null) noBtn.gameObject.SetActive(false); // 介绍段单键形态：只留确定
            _introPanel = panel;
            // 操作步弹窗：面板在位时不放行放地/出牌（TutorialGuide 操作闸）；确认/关闭即解锁，
            // 步骤仍停在本步，等真实操作探针推进。
            if (actionPopup && button != null)
            {
                TutorialGuide.SetActionPopupHold(true);
                _refreshFans(); // 弹窗一摆出即熄手牌按钮（费用栏保留）
            }
            PlayTutorialVoiceAsync(step.audio).Forget();
        }

        /// <summary>准备阶段解说确认（holdStandby 步，2026-12-14）：收卡→起手/后续两种口径——
        /// basics_08 起跳跳过准备自动化时补抽 GameCore.DrawPerTurnForTurn(TurnNumber) 张（首张 FirstDrawOfTurn=true 同 RunStandbyAutomation）；
        /// basics_18（holdStandbyNoDraw）自动化已抽，确认只等表现收口→解除挂起并
        /// AdvanceFromStandby 进主阶段→推进下一步。抽牌与阶段推进都发生在解说卡关闭之后，
        /// 玩家能看见「准备阶段抽牌→进入主要阶段」或重置后的状态。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid ResumeStandbyAfterHoldAsync(int stepIndex)
        {
            if (_resumingStandby) return; // 双入口防重入（卡【确定】+顶部横幅）
            _resumingStandby = true;
            CloseIntroPanel();
            var core = Core;
            bool noDraw = stepIndex >= 0 && stepIndex < TutorialGuide.Steps.Count
                          && TutorialGuide.Steps[stepIndex] != null
                          && TutorialGuide.Steps[stepIndex].holdStandbyNoDraw;
            if (core?.TurnEngine != null)
            {
                if (core.TurnEngine.CurrentPhase?.Phase == PhaseType.Standby)
                {
                    // 起手第一阶段：起跳跳过了准备自动化，确认时补抽 DrawPerTurnForTurn(全局回合号) 张；basics_18 的后续回合
                    // 自动化已抽过（holdStandbyNoDraw），这里只等表现收口后放行，绝不重复抽。
                    if (!noDraw)
                    {
                        int perTurn = Math.Max(0, GameCore.DrawPerTurnForTurn(core.TurnEngine.TurnNumber)); // 2026-12-26：自然增长期间 2 / 之后 1
                        for (int i = 0; i < perTurn; i++)
                            core.ZoneManager.DrawCard(core.TurnEngine.TurnPlayer, firstDrawOfTurn: i == 0);
                    }
                    if (Field != null) await Field.WaitVisualsIdleAsync();
                    core.TurnEngine.HoldStandbyAdvance = false;
                    core.TurnEngine.AdvanceFromStandby();
                }
                else
                {
                    core.TurnEngine.HoldStandbyAdvance = false; // 非 Standby（配置漂移）：只清挂起，防泄漏
                }
            }
            if (TutorialGuide.StepIndex != stepIndex)
            {
                _resumingStandby = false; // 等表现期间步骤被推进（重置/跳步）=不重复推进
                return;
            }
            TutorialGuide.NotifyIntroConfirmed();
            _resumingStandby = false;
        }

        /// <summary>解说卡动态摆位（2026-11-23 验收：避免盖住遮罩开洞展示的目标）——遮罩窗在
        /// 下半屏=卡上移到 75% 高度、上半屏=卡降到 25%、无窗=预制体默认居中。锚=居中（预制体
        /// 口径），anchoredPosition.y 按 Root 高度换算，X 不动。</summary>
        private void PositionTipPanelDynamic(RectTransform rt)
        {
            if (rt == null) return;
            var root = Root as RectTransform;
            if (root == null) return;
            float targetNorm = 0.5f; // 默认=预制体居中位
            var win = TutorialMaskController.WindowPx;
            if (TutorialMaskController.Active && win.height > 0f)
            {
                float winCenterNorm = (win.yMin + win.height * 0.5f) / Mathf.Max(1f, Screen.height);
                targetNorm = winCenterNorm < 0.5f ? 0.75f : 0.25f; // 目标在下=卡放上、目标在上=卡放下
            }
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x,
                (targetNorm - 0.5f) * root.rect.height);
        }

        public void CloseIntroPanel()
        {
            TutorialGuide.SetActionPopupHold(false); // 弹窗关闭/换步即解锁操作步
            StopTutorialVoice();
            if (_introPanel != null)
            {
                UnityEngine.Object.Destroy(_introPanel);
                _introPanel = null;
            }
        }

        /// <summary>配音播放：热更包 AudioClip（TutorialData 组，地址=文件名+路径双试；
        /// 2026-10-18 数据迁出 StreamingAssets，UnityWebRequest 旧通道退役）。
        /// 文件缺失记日志静默——不阻塞文字卡片流程。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid PlayTutorialVoiceAsync(string audio)
        {
            if (string.IsNullOrEmpty(audio)) return;
            int serial = ++_voiceSerial;
            await Cysharp.Threading.Tasks.UniTask.Yield();
            try
            {
                if (serial != _voiceSerial) return; // 段已切换：丢弃本次加载
                var clip = Tide.HotUpdate.HotUpdateAssets.Load<AudioClip>(
                    audio, TutorialAudioPaths.EditorPath(BattleEntry.TutorialId, audio));
                if (clip == null)
                {
                    Debug.Log($"[BattleScreen] 教学语音未找到（文字照常）：{audio}");
                    return;
                }
                if (_voiceSource == null)
                {
                    var go = new GameObject("tutorial-voice");
                    go.transform.SetParent(Root, false);
                    _voiceSource = go.AddComponent<AudioSource>();
                    _voiceSource.playOnAwake = false;
                    // 暂停豁免（2026-11-21 通用暂停系统）：BattlePauseBus 暂停期 AudioListener.pause
                    // 停全音频——解说配音是暂停期正在消费的内容（解说摆出来→暂停→点确定），须继续播。
                    _voiceSource.ignoreListenerPause = true;
                    // Voice 总线路由（2026-11-22 音效系统 B1 计划 §2.3）：配音随 Master、不单列滑条；
                    // 混音器缺失（Audio 组未装）=组引用 null 等同直连，两条路径都不阻塞配音。
                    _voiceSource.outputAudioMixerGroup = Tide.HotUpdate.AudioService.VoiceGroup;
                }
                _voiceSource.clip = clip;
                _voiceSource.Play();
            }
            catch (Exception e)
            {
                Debug.Log($"[BattleScreen] 教学语音播放失败（文字照常）：{e.Message}");
            }
        }

        private void StopTutorialVoice()
        {
            _voiceSerial++;
            if (_voiceSource != null && _voiceSource.isPlaying) _voiceSource.Stop();
        }

        /// <summary>toast 底层横幅文案：overrideText（守卫提示等）优先；否则教学文案（2026-11-09 删减定案）：
        /// intro 点击推进步只显「第x/n步 点击确认继续」（完整讲解在解说卡+配音，横幅只留推进提示）；
        /// 其余操作/等待步不出教学文案——error-tip 回归临时错误提示原用途。无内容=清底层。
        /// 顶层临时提示（选择/响应窗）在位时遮住底层，关窗清空自动回落。</summary>
        public void RefreshBanner(string overrideText = null)
        {
            string text = overrideText;
            if (text == null && TutorialGuide.Active && TutorialGuide.Current != null
                && TutorialGuide.Current.type == "intro")
                text = $"【教学 第{TutorialGuide.StepIndex + 1}/{TutorialGuide.Steps.Count}步】点击确认继续";
            _toast.SetBase(text);
        }

        /// <summary>教学固定局开局（2026-10-02）：TutorialConfig 指定双方卡组顺序（=摸牌序列，锁牌库序）
        /// 与机器人逐回合剧本（ScriptedAi 按条演出），rngSeed=复现钉子（非 0 钉同局、0/缺省每局新抽）；机器人响应窗口全让过
        /// （EnablePassiveAiResponder——永不反制玩家）。返回 false=配置缺失回落普通局。
        /// 预设场面（2026-10-06 教学直入）：scenario 非 null=组卡取双方场面并集、
        /// 不走起手/摸牌序列断言，TutorialScenarioSeeder 直入起跳回合。
        /// 2026-11-02 教学三连战改版：真实对局注入分支（entry deck 注入/镜像/锁牌库/rngSeed 钉子）
        /// 随 boss 战退役整删——graduation 不再走本口（BattleScreen.EngageLocalBattle 分流为普通
        /// AI 对手开局），教学一二均为 scenario 直入（basics 另有 skipIntro 两段式跳段）。</summary>
        public bool StartGame(BattleController ctrl)
        {
            _deferredStart = false; // 跨局残留复位（延迟标志只在本局 StartGame 的 scenario 分支置位）
            _resumingStandby = false; // 准备阶段确认在途跨局复位（上局退出时若未走完）
            if (Core?.TurnEngine != null) Core.TurnEngine.HoldStandbyAdvance = false; // 准备阶段挂起跨局复位
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (tutorial == null)
            {
                _toast.Show($"教学配置缺失：{BattleEntry.TutorialId}（回落本地 AI 局）");
                return false;
            }

            // 对局种子（2026-10-20 定案）：一局一枚、双方共用（GameRng+ZoneContainer 同籽）、换局重抽。
            // 配置 rngSeed 非 0=复现钉子（把日志种子号回填配置即重放同局）；0/缺省=每局新抽记日志留档。
            int matchSeed = tutorial.rngSeed != 0 ? tutorial.rngSeed : System.Guid.NewGuid().GetHashCode();
            Debug.Log($"[Tutorial] 对局种子 rngSeed={matchSeed}{(tutorial.rngSeed != 0 ? "（配置钉子·复现局）" : "（本局新抽）")}");

            // 跳过介绍（2026-10-16 教学一两段式）：skipScenario 直入第二段（田忌场面）+guideSkip 链；
            // 机器人剧本偏移 1（2026-10-17 第三版：田忌剧本在 aiScript turn2-5——直入时 AI 第 1 回合对 turn2）。
            // 条目不支持跳过（skipScenario/guideSkip 缺失）=回落完整链。
            bool skipIntro = BattleEntry.SkipIntro;
            BattleEntry.SkipIntro = false; // 一次性消费防跨局残留
            if (skipIntro && tutorial.skipScenario != null && tutorial.guideSkip != null
                && tutorial.guideSkip.Count > 0)
            {
                var playerCards = TutorialLibrary.BuildDeck(TutorialScenario.DeckIdsOf(tutorial.skipScenario.player));
                var aiCards = TutorialLibrary.BuildDeck(TutorialScenario.DeckIdsOf(tutorial.skipScenario.ai));
                ctrl.StartNewGame(playerCards, aiCards, MakePacedScriptedAi(tutorial, turnOffset: 1),
                    rngSeed: matchSeed, scenario: tutorial.skipScenario);
                ctrl.EnablePassiveAiResponder();
                TutorialGuide.Begin(tutorial, tutorial.guideSkip);
                InTrialSegment = true; // 跳介绍直入考验段（2026-10-19 常驻重置按钮分流口径）
                _phaseIndex = 1;
                _phaseStarts.Clear();
                _phaseStarts.AddRange(new[] { 0, 0 }); // guideSkip 步 0=考验段首（非换场步，重置走直铺路径）
                return true;
            }

            if (tutorial.scenario != null)
            {
                var playerCards = TutorialLibrary.BuildDeck(TutorialScenario.DeckIdsOf(tutorial.scenario.player));
                var aiCards = TutorialLibrary.BuildDeck(TutorialScenario.DeckIdsOf(tutorial.scenario.ai));
                // 延迟起跳判定（2026-12-01 掷币前无回合定案）：引导链含 dealOpening 步（coinToss/
                // dealOpening 四档配置仅 basics 独有——教学二/三/四与 guideSkip 链天然不延迟）且
                // 起跳回合为人类（firstPlayer=P1——NotStarted 态无 AI kickoff，P2 延迟局无人驱动会冻结；
                // 掷币演出钉蓝=我方先手叙事，P2 配置本身自相矛盾，此口拦下并回退立即起跳）。
                bool deferStart = HasDealOpeningStep(tutorial)
                                  && !string.Equals(tutorial.scenario.firstPlayer, "P2", StringComparison.OrdinalIgnoreCase);
                if (deferStart)
                {
                    _deferredStart = true;
                    // 3D 阶段格占位（跨局残留防线）：延迟期无相位事件喂格——上局残留的「结束阶段」
                    // 会在后续阶段播报时露馅；盖成短占位（SetPhase 拒空串，占位走播报队列，
                    // 介绍段全藏期间播完落字，起跳时被正式播报顶替）。
                    BattleHudRow.SetPhase("待开局", false);
                    Debug.Log("[Tutorial] 延迟起跳局：掷币/发牌演出期间引擎 NotStarted（StartGame 挂账）");
                }
                else if (string.Equals(tutorial.scenario.firstPlayer, "P2", StringComparison.OrdinalIgnoreCase)
                         && HasDealOpeningStep(tutorial))
                {
                    Debug.LogWarning("[Tutorial] dealOpening 局 firstPlayer=P2 与掷币钉蓝叙事矛盾——回退立即起跳（NotStarted 态无 AI kickoff）");
                }
                // 2026-10-20 元素充盈判据五：主线剧本 AI 同样走节奏装配（动作间等演出+玩家弹选收口
                //——段六对手回合六连召唤依次弹选依赖此等待；其余段 AI 回合仅 end 零感知）。
                MakePacedScriptedAi(tutorial);
                ctrl.StartNewGame(playerCards, aiCards, _scriptedAi,
                    rngSeed: matchSeed, scenario: tutorial.scenario,
                    secondArmorBonus: tutorial.secondArmorBonus >= 0
                        ? tutorial.secondArmorBonus
                        : GameCore.SecondPlayerArmorBonus, // 后手护甲补偿（2026-12-14 可按课覆盖：教学一文本删护甲讲解=0）
                    deferScenarioStart: deferStart);
                ctrl.EnablePassiveAiResponder();
                // 语音联动显隐（2026-10-19 建；2026-11-21 时序修复）：guide 以 intro 开头=介绍段
                // 模式——**先于 Begin 上闸**：Begin 内发射 OnStepAdvanced(0) 会立刻消费首步 reveal
                //（basics_01=scene 全藏），闸未上时 Solo 早退=指令被吞、开局全摆好（实测暴露）。
                bool introMode = tutorial.guide != null && tutorial.guide.Count > 0
                                 && tutorial.guide[0] != null && tutorial.guide[0].type == "intro";
                if (introMode)
                    BattleRevealDirector.BeginIntroReveal();
                TutorialGuide.Begin(tutorial); // 暂停引导（2026-10-06）：guide 为空时内部不激活
                InTrialSegment = false;
                _phaseIndex = 0;
                _phaseStarts.Clear();
                _phaseStarts.Add(0);
                return true;
            }
            // 旧第三分支（scenario==null 真实对局注入：entry deck/镜像/锁牌库）=graduation 专属，
            // 2026-11-02 连战改版随 boss 战退役整删（graduation 在 BattleScreen.EngageLocalBattle
            // 分流，不经本口）；basics/advanced 均有 scenario 恒走上方直入分支。
            return false; // 配置无预设场面也无跳段=不可开课（回落普通局由调用方处理）
        }

        /// <summary>guide 链是否含 dealOpening 步（2026-12-01 延迟起跳判定）——四档配置中
        /// coinToss/dealOpening 仅 basics（教学一 v5 从零教）独有；教学二/三/四起手牌由 scenario
        /// hand 直配、无开局演出叙事，不延迟。</summary>
        private static bool HasDealOpeningStep(TutorialConfig tutorial)
        {
            var guide = tutorial?.guide;
            if (guide == null) return false;
            foreach (var s in guide)
                if (s != null && s.dealOpening) return true;
            return false;
        }

        /// <summary>延迟起跳补跳（2026-12-01 掷币前无回合定案）：消费 BattleController 挂账的
        /// StartGame 尾段（起跳回合+后手护甲补偿+首铺 Resync）。幂等——非延迟局/已起跳=空转；
        /// 两处触发：正规=ShowIntroPanelAfterCombatAsync 的 dealOpening 发牌收口后、兜底=
        /// OnGuideStepAdvanced 非 intro 步（配置漂移防操作步卡死在 NotStarted）。
        /// 2026-12-14 起不再压「教学·准备阶段」询问窗（旧版停住回合开始的假暂停窗已退役）；
        /// holdStandby=true（basics_08 起手）=起跳后停在准备阶段（TurnEngine.HoldStandbyAdvance），
        /// 解说卡确认时由 ResumeStandbyAfterHoldAsync 补抽 GameCore.DrawPerTurnForTurn(TurnNumber) 张再推进主阶段；basics_18 的后续准备
        /// 由 ArmStandbyHoldIfNeeded 提前武装、holdStandbyNoDraw 跳过补抽。</summary>
        private void TryBeginDeferredStart(bool holdStandby = false)
        {
            if (!_deferredStart) return;
            _deferredStart = false;
            var ctrl = Ctrl;
            if (holdStandby && Core?.TurnEngine != null)
                Core.TurnEngine.HoldStandbyAdvance = true; // 起跳即挂住准备阶段（StartNewTurn 末尾的推进被拦）
            if (ctrl == null || !ctrl.BeginDeferredScenarioStart())
            {
                if (Core?.TurnEngine != null) Core.TurnEngine.HoldStandbyAdvance = false; // 防挂起泄漏
                return;
            }
            _refreshFans(); // 顶栏 lbl-phase 翻新（「对局尚未开始」→「回合 1 · 我方」）
            Debug.Log("[Tutorial] 延迟起跳完成——引擎进入回合 1（GameStartEvent 此刻发布）"
                      + (holdStandby ? "；准备阶段挂起等解说确认" : ""));
        }

        // 教学局 AI 响应器（2026-10-17 剧本·守卫演示）——2026-11-02 随教学三连战改版退役：
        // 唯一接线点=StartGame 旧第三分支（scenario==null 真实对局注入，graduation 专属），boss 战
        // 退役后零到达整删；_tutorialResponder/UninstallResponder 链同批拆除（aiGuard 步标记保留
        // ——TutorialGuide 推进语义仍在用，教学一守卫演示步）。教学一二的 AI 响应=scenario 直入
        // 分支的 EnablePassiveAiResponder（全让过）。

        /// <summary>教学脚本 AI 装配（2026-10-17 表现同步定案）：注入 PacingWait——剧本动作间等
        /// 视觉在途门归零（战斗演出走位/节拍/死亡/归位全播完才宣言下一动作）。缺省注入时
        /// ScriptedAi 全速（守卫确认结算后立刻下一击，把刚开始的动画冻在连锁窗口里）。</summary>
        /// <summary>当前教学局的剧本 AI 实例（考验压力武装持有者；普通局/回落局=null）。</summary>
        private ScriptedAi _scriptedAi;

        private ScriptedAi MakePacedScriptedAi(TutorialConfig tutorial, int turnOffset = 0)
        {
            _scriptedAi = new ScriptedAi(tutorial, turnOffset)
            {
                PacingWait = async () =>
                {
                    if (Field != null) await Field.WaitVisualsIdleAsync();
                    // 栈收口+稳定拍（2026-10-20 充盈六连连锁修复）：①上一动作的施放/奖励结算没走完
                    //（弹选清账后续排）不得宣言下一动作——否则幼兽施放叠上未空栈=速度0连锁（实测
                    // rid=86/87 以"步2/步3"多项目一次结算、幼兽在场累积）；②奖励 Forget 直发链到达
                    // 弹选登记要几帧——视觉门归零瞬间查 PendingRequests 会扑空。连续 2 帧全闲才放行。
                    int stable = 0;
                    while (stable < 2)
                    {
                        await UniTask.Yield();
                        var core = Core;
                        bool stackBusy = core?.StackEngine != null
                                         && (!core.StackEngine.IsEmpty || core.StackEngine.IsResolving);
                        // 回放导演在途也须等（2026-10-21 教学一考验守卫表现修复）：步间停顿期视觉门瞬空
                        // ——上一场「守卫宣言+攻击宣言」回放未收口就宣言下一击，新宣言 OnAttackDeclared
                        // 的 ClearCapture 会洗掉已捕获的守卫拦截，攻击步开演拿的是新宣言的未守卫捕获
                        //（原目标受击假象），晚到的 BlockDeclarationEvent 因捕获已交接被静默丢弃。
                        // 普通局 MakePacedAi 的 WaitIdleAsync 同口径（2026-10-19），教学剧本 AI 此前漏配。
                        if (stackBusy || TargetSelectionService.PendingRequests > 0
                            || (Field != null && Field.VisualsBusy)
                            || (_presentationBusy != null && _presentationBusy()))
                            stable = 0;
                        else stable++;
                    }
                },
            };
            return _scriptedAi;
        }

        /// <summary>介绍段配音卡片是否在屏（常驻重置按钮门控：卡片在屏=非自由操作期）。</summary>
        public bool IntroPanelOpen => _introPanel != null;

        /// <summary>考验段进行中（basics 两段式：midTransition/跳介绍后=true；重置目标据此分流）。
        /// 单段课程（advanced 等 scenario 直入）恒 false——重置即回场面首步。</summary>
        public bool InTrialSegment { get; private set; }

        /// <summary>常驻考验重置（2026-10-19 用户定案：教学一败局重置升级为随时可点的重置按钮——
        /// 自由操作期+表现播毕由 BattleScreen 逐帧门控，此处只做二次防御与目标分流）：
        /// **分段回退**（2026-10-19 多段化）——回到当前段开始：段 0=scenario 重铺+引导回首步+
        /// 介绍段演出复位；段 n≥1=该段场面重铺+引导跳段首步（midTransition 步首=异步换场重入
        /// ——重铺/进账/段首卡/aiTurnOnConfirm 交回合链全部复用正片路径；非换场步首=直铺重置）。
        /// 重铺即重建全新牌库（重置前本回合已抽的牌不在新库里），无需抽牌补偿。</summary>
        public void TryResetTrial()
        {
            if (IntroPanelOpen || (Field != null && Field.VisualsBusy)) return; // 门控双保险
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (tutorial == null || Core == null || _ctrl == null) return;
            if (_phaseIndex == 0)
            {
                if (tutorial.scenario == null) return;
                TutorialScenarioSeeder.ApplyRuntime(Core, tutorial.scenario, Ctrl.Board);
                // 段零落点（2026-10-19 用户定案：不回介绍段开头）：重铺后直跳本段首个自由操作步
                //（fieldclear）——介绍三卡不重播、演出全恢复；无该步型（未配置）才回首步。
                int freeStep = IndexOfSegmentFieldClear();
                if (freeStep >= 0)
                {
                    TutorialGuide.JumpTo(freeStep);
                    BattleRevealDirector.End();
                }
                else
                {
                    TutorialGuide.Begin(tutorial); // 引导回首步（步0 intro 卡随 Begin 事件弹出）
                    if (TutorialGuide.Active && TutorialGuide.Current?.type == "intro")
                        BattleRevealDirector.BeginIntroReveal(); // 介绍段演出复位（StartGame 同款次序）
                }
                Ctrl.Board?.Resync();
                _refreshField();
                _refreshFans();
                _toast.Show("已重置到考验开始");
                return;
            }
            int target = _phaseIndex;
            if (_phaseStarts.Count <= target) return;
            int startStep = _phaseStarts[target];
            var startSpec = startStep >= 0 && startStep < TutorialGuide.Steps.Count
                ? TutorialGuide.Steps[startStep] : null;
            if (startSpec != null && startSpec.reveal == "midTransition")
            {
                // 段首=换场步：退段账后 JumpTo 重入——异步换场重铺/进账/段首卡全走正片路径
                // （basics：段首卡带 aiTurnOnConfirm，确定后自动交回合=考验开局对手先攻）
                JumpToSegmentStart(target, tutorial, compensateDraw: true);
                _toast.Show("已重置到考验开始");
                return;
            }
            var scenario = PhaseScenarioOf(tutorial, target);
            if (scenario == null) return;
            TutorialScenarioSeeder.ApplyRuntime(Core, scenario, Ctrl.Board);
            TutorialGuide.JumpTo(startStep); // 段首非换场步（skipIntro 直入型）：直铺+跳段首
            BattleRevealDirector.End();
            Ctrl.Board?.Resync();
            _refreshField();
            _refreshFans();
            if (BattleEntry.TutorialId == TutorialProgressManager.BasicsId)
                _endTurnFan(); // basics skipIntro 型考验段开局=对手先攻（原败局重开同款）
            _toast.Show("已重置到考验开始");
        }

        /// <summary>T 键测试跳段（2026-10-21 用户要求·临时调试口）：直接跳到最终考验段——目标=
        /// 引导链最后一个 reveal=midTransition 换场步（教学二=步 28→段 8 考验；basics=唯一换场步
        /// →段二考验）。走 TryResetTrial 换场步首分支同款路径：退段账后 JumpTo 重入，正片换场
        /// 全流程（终局撤销+重铺+段账+段首卡）由 RunMidTransition 步序推导自治；教学二末段补账
        ///（清本回合统计+首抽口径补抽牌库顶命运牌——跳段无回合翻转，准备抽牌须手动补）同款。
        /// 门控在 BattleScreen 侧（玩家主阶段+栈空+表现播毕，比重置按钮更严），此处只做双保险。</summary>
        public void JumpToFinalTrial()
        {
            if (IntroPanelOpen || (Field != null && Field.VisualsBusy)) return; // 门控双保险
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (tutorial == null || Core == null || _ctrl == null) return;
            int trialStep = -1, targetPhase = 0;
            for (int i = 0; i < TutorialGuide.Steps.Count; i++)
            {
                var s = TutorialGuide.Steps[i];
                if (s == null || s.reveal != "midTransition") continue;
                trialStep = i;
                targetPhase++; // 换场步序号=段号（与 RunMidTransition 步序推导同口径）
            }
            if (trialStep < 0 || PhaseScenarioOf(tutorial, targetPhase) == null) return; // 无换场步/无对应场面（graduation 真实对局课）
            _phaseIndex = targetPhase - 1; // 退段账到目标段之下——JumpTo 重入走正片换场（不触发「重入只补卡」短路）
            if (_phaseStarts.Count > targetPhase)
                _phaseStarts.RemoveRange(targetPhase, _phaseStarts.Count - targetPhase);
            TutorialGuide.JumpTo(trialStep);
            // 教学二末段补账（同 TryResetTrial）：跳段落点仍在原回合（段首卡无 aiTurnOnConfirm 不交
            // 回合）——本回合已无准备抽牌，清本回合统计+按首抽口径补抽牌库顶（命运一抽，金圈随
            // CardDrawEvent 补刷）。其余课走 aiTurnOnConfirm 交回合链自带回合翻转+自然首抽，不补。
            if (BattleEntry.TutorialId == TutorialProgressManager.ConditionalBranchingId
                && PhaseScenarioOf(tutorial, targetPhase + 1) == null)
            {
                MatchStatsService.Instance?.ClearTurnScope();
                Core.ZoneManager.DrawCard(Core.Player1, firstDrawOfTurn: true);
            }
            Debug.Log($"[TutorialJump] T 键跳段：步 {trialStep}→段 {targetPhase}（最终考验）");
        }

        /// <summary>分段回退重入核心（TryResetTrial 与败局弹窗共用，2026-10-21 用户定案「败局重开=
        /// 右上重置同款路径」）：退段账后 JumpTo 段首换场步——重铺/进账/段首卡全走正片路径。
        /// compensateDraw=教学二末段**回合中段**重置的补账（清本回合统计+按首抽口径补抽牌库顶命运牌
        /// ——本回合已无准备抽牌；旧口径下 CardsPlayed 残留会让首卡门恒假，新口径（2026-11-29
        /// FirstEffectThisTurn 读 EffectsStarted）同理：清回合层+补抽后金圈需 CardDrawEvent 补刷）；
        /// 败局重开不补：回合将翻转（死亡在 AI 回合→驱动其收尾，玩家新考验回合自然准备抽牌
        /// =命运之牌）——再补即双抽。</summary>
        private void JumpToSegmentStart(int target, TutorialConfig tutorial, bool compensateDraw)
        {
            int startStep = _phaseStarts[target];
            _phaseIndex = target - 1;
            if (_phaseStarts.Count > target)
                _phaseStarts.RemoveRange(target, _phaseStarts.Count - target);
            TutorialGuide.JumpTo(startStep);
            if (compensateDraw && BattleEntry.TutorialId == TutorialProgressManager.ConditionalBranchingId
                && PhaseScenarioOf(tutorial, target + 1) == null)
            {
                MatchStatsService.Instance?.ClearTurnScope();
                Core.ZoneManager.DrawCard(Core.Player1, firstDrawOfTurn: true);
            }
        }

        /// <summary>段零范围内首个 fieldclear 步序（段边界=首个 reveal=midTransition 换场步；
        /// 找不到返回 -1）。段零重置落点用（2026-10-19 用户定案：重置回自由操作开始）。</summary>
        private static int IndexOfSegmentFieldClear()
        {
            var steps = TutorialGuide.Steps;
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                if (s == null) continue;
                if (i > 0 && s.reveal == "midTransition") break; // 首个换场步=段零边界
                if (s.type == "fieldclear") return i;
            }
            return -1;
        }

        /// <summary>教学败局「重新进行」询问（2026-10-17）：确认=终局撤销（Ended→Running，教学专用口）
        /// +ApplyMidTransition 单源重铺（双方全清、援军登场、生命 20/20 重置（2026-10-17 晚改值））+**对手先攻直接驱动 AI**
        /// （用户定案：对手不进横置状态就没机会逐个击杀，重开必须对手先——对手回合死=AI 驱动早已
        /// IsGameOver 退场，直接 RunAiTurnAsync 续跑；玩家回合死=EndTurn 翻到对手再驱动，同 midTransition 口径）。
        /// 弹窗=TipPanel（2026-10-17 提示弹窗定案：非对局中目标选择不用 Region）；取消/拆屏=保留
        /// 失败文案等返回主菜单（终局键直回）。</summary>
        private async Cysharp.Threading.Tasks.UniTaskVoid PromptTutorialRetryAsync()
        {
            var tutorial = TutorialLibrary.Get(BattleEntry.TutorialId);
            if (tutorial?.skipScenario == null || Core == null || _ctrl == null) return; // 无考验段的教学不适用
            var picked = await _showTip("考验失败——重新进行？", "重新进行", "返回主菜单");
            if (picked != true || !GameEnded) return; // 取消/拆屏回落；期间已被其他流程处理则不动
            if (!Core.StateManager.ResumeFromEnded())
            {
                Debug.LogWarning("[BattleScreen] 教学重开失败：终局状态撤销被拒（非 Ended？）");
                return;
            }
            _setGameEnded(false);
            // 终局 OnGameOver 已 PlayOutro 淡出并清空当前曲：失败重开必须复位桥的终局/激昂闩并重播战斗曲，
            // 否则重进考验后 BGM 永久缺失（2026-12-14 用户反馈）。
            _restartBattleMusic?.Invoke();
            // 教学二败局重开（2026-10-21 用户定案「绑右上重置同款」）：旧 ApplyMidTransition 会把
            // 场面铺回早期考验段。死亡时刻通常在 AI 考验回合（必杀直伤）——重铺后驱动 AI 收完回合，
            // 玩家新考验回合自然准备抽牌=命运之牌（不手动补抽，否则双抽）；己方回合死才交回合。
            if ((BattleEntry.TutorialId == TutorialProgressManager.ConditionalBranchingId
                 || ContinuousLesson(BattleEntry.TutorialId)) // 多段课同款分段回退（效果分类课 effect_category）
                && _phaseIndex > 0 && _phaseStarts.Count > _phaseIndex
                && TutorialGuide.Steps.Count > _phaseStarts[_phaseIndex]
                && TutorialGuide.Steps[_phaseStarts[_phaseIndex]] != null
                && TutorialGuide.Steps[_phaseStarts[_phaseIndex]].reveal == "midTransition")
            {
                JumpToSegmentStart(_phaseIndex, tutorial, compensateDraw: false);
                var aiSide = Ctrl != null ? Ctrl.P2 : null;
                if (aiSide != null && Ctrl.TurnPlayer == aiSide)
                    await Ctrl.RunAiTurnAsync();
                else
                    _endTurnFan();
                return;
            }
            ApplyMidTransition(); // 全清重铺：援军登场+生命重置+UI 对账（toast 同源）
            var p2 = Ctrl != null ? Ctrl.P2 : null;
            if (p2 != null && Ctrl.TurnPlayer == p2)
                await Ctrl.RunAiTurnAsync(); // 对手回合败（打脸致死常态）：驱动早已退场，直接续跑剧本
            else
                _endTurnFan(); // 玩家回合败（疲劳等）：结束回合→翻到对手→驱动（midTransition 同款序列）
        }

        /// <summary>教学第一阶段（basics）通关结算（2026-10-17）：TipPanel 单键弹窗「你已完成第一阶段
        /// 的教学」，确定=回主菜单（Manager.Back，终局口径同认输键直回）。拆屏/缺预制体=null：留在
        /// 终局画面（返回主菜单键仍可用，不自动退）。title 可覆写（2026-10-19 时主动效果课曾为第二课；
        /// 2026-11-11 重编号为教学三；2026-12-15 改回教学二、进度标识 advanced→conditional_branching）。</summary>
        private async UniTaskVoid PromptTutorialCompleteAsync(string title = "你已完成第一阶段的教学")
        {
            if (await _showTip(title, "确定", null) == true)
                _back();
        }

        /// <summary>教学五毕业连战终局（2026-11-02 改版：Boss 战退役——胜场记账+弹窗链；2026-11-11 编为教学四，
        /// 2026-12-13 挪为教学六·2026-12-15 顺延教学五）：
        /// 胜=GraduationGauntlet.ReportWin——满 3 场=MarkTutorialCompleted 过课+通关弹窗（确定回主菜单，
        /// CourseOrder 全完成=教学按钮隐藏/联机外露）；未满=场间弹窗（继续挑战=Replace 重入战屏重放开场：
        /// 重掷币+沿用已选卡组、对手=预组序列下一场）。败=**胜场保留**（用户定案）——「再战当前
        /// 对手」（同卡组同预组重掷币：Wins/Picked 均不变）或返回。取消/拆屏=留在终局画面
        ///（「返回主菜单」键直回，连战态由下次主菜单入口 Begin 作废）。
        /// 隐藏镜像局（2026-11-02 用户需求）已于 2026-11-11 按用户要求整链删除——三战全胜
        /// 直接进通关弹窗，不再有「镜像对决」加时赛（GraduationGauntlet 镜像成员同批退役）。
        /// ReportBattleResult 已对连战拦截——过课落档只发生在本口。</summary>
        private async UniTaskVoid PromptGauntletOverAsync(bool win)
        {
            if (win)
            {
                if (GraduationGauntlet.ReportWin())
                {
                    TutorialProgressManager.Instance.MarkTutorialCompleted(TutorialProgressManager.GraduationId);
                    GraduationGauntlet.End(); // 连战收口（完成态不再进任何分支）
                    if (await _showTip("你已完成第五课的教学——毕业连战三战全胜！", "确定", null) == true)
                        _back(); // 战场→主菜单
                    return;
                }
                int next = GraduationGauntlet.Wins + 1;
                var picked = await _showTip(
                    $"第 {GraduationGauntlet.Wins} 胜！下一场（第 {next} 场）对手：{GraduationGauntlet.OpponentName}·预组",
                    "继续挑战", "返回主菜单");
                if (picked != true || !GameEnded) return; // 取消/拆屏回落（终局画面「返回主菜单」键仍可用）
                if (_replayOpening != null) _replayOpening(); // 重开战场=五段开场重放（重掷币+沿用卡组）
                else _back(); // 防御兜底（注入缺位=退主菜单重进）
                return;
            }
            var retry = await _showTip(
                $"连战失败（当前 {GraduationGauntlet.Wins} 胜）——胜场保留，重整旗鼓再战 {GraduationGauntlet.OpponentName}？",
                "再战当前对手", "返回主菜单");
            if (retry != true || !GameEnded) return; // 取消/拆屏回落
            if (_replayOpening != null) _replayOpening(); // 同对手再战（Wins/Picked 不变=段四跳过+同预组）
            else _back(); // 防御兜底（注入缺位=退主菜单重进）
        }
    }
}
