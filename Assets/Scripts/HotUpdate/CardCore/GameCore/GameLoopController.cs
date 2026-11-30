using System;
using Cysharp.Threading.Tasks;

namespace CardCore
{
    /// <summary>
    /// 游戏主循环控制器
    /// 负责每帧更新逻辑：优先权处理、栈结算、触发器收集、阶段推进
    /// </summary>
    public class GameLoopController
    {
        private readonly TurnEngine _turnEngine;
        private readonly StackEngine _stackEngine;
        private readonly TriggerEngine _triggerEngine;
        private readonly StateBasedActions _sbaEngine;
        private readonly LayerEngine _layerEngine;
        private readonly CombatSystem _combatSystem;
        private readonly ContinuousEffectDurationTracker _durationTracker;
        private readonly ControlChangeLayer _controlChangeLayer;
        private readonly TextChangeLayer _textChangeLayer;

        public GameLoopController(
            TurnEngine turnEngine,
            StackEngine stackEngine,
            TriggerEngine triggerEngine,
            StateBasedActions sbaEngine,
            LayerEngine layerEngine,
            CombatSystem combatSystem,
            ContinuousEffectDurationTracker durationTracker,
            ControlChangeLayer controlChangeLayer,
            TextChangeLayer textChangeLayer)
        {
            _turnEngine = turnEngine ?? throw new ArgumentNullException(nameof(turnEngine));
            _stackEngine = stackEngine ?? throw new ArgumentNullException(nameof(stackEngine));
            _triggerEngine = triggerEngine ?? throw new ArgumentNullException(nameof(triggerEngine));
            _sbaEngine = sbaEngine ?? throw new ArgumentNullException(nameof(sbaEngine));
            _layerEngine = layerEngine ?? throw new ArgumentNullException(nameof(layerEngine));
            _combatSystem = combatSystem ?? throw new ArgumentNullException(nameof(combatSystem));
            _durationTracker = durationTracker ?? throw new ArgumentNullException(nameof(durationTracker));
            _controlChangeLayer = controlChangeLayer ?? throw new ArgumentNullException(nameof(controlChangeLayer));
            _textChangeLayer = textChangeLayer ?? throw new ArgumentNullException(nameof(textChangeLayer));
        }

        /// <summary>
        /// 主循环 Update
        /// </summary>
        public void Update()
        {
            // 0. 结算进行中（异步原子效果可能在 await UI）→ 本帧不再驱动，避免重入
            if (_stackEngine.IsResolving)
                return;

            // 1. 检查并处理过期的持续效果
            _durationTracker.CheckAndCleanExpired();

            // 2. 处理过期的临时控制
            _controlChangeLayer.ProcessExpiredTemporaryControls();

            // 3. 检查文本修改
            _textChangeLayer.CheckTextModifications();

            // 4. 战斗阶段处理
            // 战斗系统有自己的状态机，这里不做额外处理

            // 0b. 栈上有阶段窗=回合链路口（2026-11-03 帧泵自愈）：结算泵本应由动作链
            //     （EndTurn 续链/回合开始链）驱动，泵若孤儿化（async 链断/演出 hold 后无人
            //     接管/驱动竞态）窗口永久无人结算=整局冻结（实测木桩局对手回合冻死、主阶段
            //     窗冻死均此机制）。此处兜底：无泵在途即补发接管；有泵在途=正等人/AI 决策，
            //     不重复开泵（并发闸见 SettleResponseWindowAsync）。只认阶段窗——出牌/攻宣/
            //     触发窗各有同步驱动链在场（AI 出牌同帧 DrainStack、攻宣流程显式 await），
            //     补泵会抢在演出分期中段开窗问人，行为面收窄到已实测的冻结形态。
            if (!_stackEngine.IsEmpty)
            {
                var healCore = GameCore.Instance;
                if (healCore != null && !healCore.IsGameOver && !healCore.ResponsePumpInFlight
                    && HasPhaseWindowOnStack())
                    GameActions.ForgetSafeAsync(
                        GameActions.SettleResponseWindowAsync(healCore), "帧泵自愈响应窗", healCore).Forget();
            }

            // 5. 检查是否有可行动作（栈为空且处于可行动阶段）
            if (_stackEngine.IsEmpty && _turnEngine.CanActivateEffect())
            {
                // 6. 收集触发式并放入栈
                _triggerEngine.PutTriggersOnStack();

                // 7. 如果栈上有对象，处理优先权
                if (_stackEngine.StackSize > 0)
                {
                    ProcessPriority().Forget();
                }
                else
                {
                    // 8.（2026-09-24 回合推进口径收敛）**只做 End→Standby 折返**，且等回合末
                    //    异步链（手牌上限弃牌等反问）收口——旧"空栈即自由滑当前阶段"会把主要
                    //    阶段滑进结束（同进程双驱动时整局相位空转、每圈多抽一张牌）；
                    //    主→结束仅 IntentEndTurn。2026-11-18 增补 Standby→Main 补推进：
                    //    准备阶段窗（窗③）挂起时 TurnEngine.AdvanceFromStandby 迟延了推进，
                    //    排干后由此补口。必须走 AdvanceFromStandby（内含 _skipNextMain 消费），
                    //    不能走 CheckPhaseTransition（会漏跳过主要阶段档）。
                    var foldPhase = _turnEngine.CurrentPhase?.Phase;
                    if (foldPhase == PhaseType.End
                        && CardCore.TargetSelectionService.PendingRequests == 0)
                    {
                        _turnEngine.CheckPhaseTransition();
                    }
                    else if (foldPhase == PhaseType.Standby
                        && CardCore.TargetSelectionService.PendingRequests == 0)
                    {
                        // 迟延补推进：AdvanceFromStandby 自带 Standby+无窗守卫，多余调用幂等
                        _turnEngine.AdvanceFromStandby();
                    }
                    else if (foldPhase == PhaseType.Main
                        && _turnEngine.IsCurrentTurnLocked
                        && CardCore.TargetSelectionService.PendingRequests == 0)
                    {
                        // 操控回合锁自动结束（2026-11-30）：被锁回合无人驱动（玩家无法操作，
                        // GameActions 各意图闸全拒），帧泵代为自动结束——「主→结束仅 IntentEndTurn」
                        // 口径的唯一引擎例外（见 ⑧ 注）。走 GameActions.EndTurn 正链：窗①压窗
                        // 排干收口/联机 intent 上报同口；不可结束态（栈未空/非激活/结算中）被
                        // EndTurn 静默拒绝，本帧返回下帧重试，无需额外守卫。系统强制抉择未决
                        // （目标选择待答）时与上两支同守卫让路。
                        var lockCore = GameCore.Instance;
                        if (lockCore != null && !lockCore.IsGameOver)
                            GameActions.EndTurn(lockCore, _turnEngine.TurnPlayer);
                    }
                }
            }
        }

        /// <summary>栈上是否有阶段窗伪对象（帧泵自愈的补发判据——见 Update 0b 注记；
        /// 2026-11-18 提升为 StackEngine 公有单源，本口转调）。</summary>
        private bool HasPhaseWindowOnStack()
            => _stackEngine != null && _stackEngine.HasPhaseWindowOnStack();

        /// <summary>
        /// 处理优先权。
        /// 自动 Pass 可能触发结算，而结算含异步原子效果（await UI）→ 本方法异步。
        /// 2026-09-16：旧 HasAvailableAction 桩（手牌含效果卡即等待——假阳性干等）替换为
        /// 响应窗口收集口（GameActions.CollectAvailableResponses：速度门+费用+代价双过滤）——
        /// 有真实候选 → 等待决策（UI/AI 泵驱动）；0 候选 → 自动 Pass（跳过弹窗口径）。
        /// </summary>
        public async UniTask ProcessPriority()
        {
            if (_stackEngine.IsEmpty)
                return;

            Player currentHolder = _stackEngine.CurrentPriorityHolder;
            bool hasAction = currentHolder != null
                && GameActions.CollectAvailableResponses(GameCore.Instance, currentHolder).Count > 0;

            if (hasAction)
                return; // 等待决策（响应窗口泵/弹窗）

            // 没有可用候选，Pass优先权
            if (currentHolder != null)
                await _stackEngine.PassPriority(currentHolder);
        }

        /// <summary>
        /// 结算栈。
        /// 替代效果（Replacement）已在事件发布路径 GameCore.PublishEvent 处统一拦截，
        /// 不在此处重复检查。
        /// ⚠ 零调用预留路径：现行活路径中 SBA 是速度1栈对象、经双 Pass 在
        /// StackEngine.ResolveStack 的 IsSBA 分支结算（见 FinishResolution/PushStateAction）；
        /// 本方法若将来接线需补 IsSBA 消费分支，且每步直调 CheckAndExecute 的语义已过时。
        /// </summary>
        public async UniTask ResolveStack()
        {
            while (_stackEngine.StackSize > 0)
            {
                var top = _stackEngine.Peek();
                await _stackEngine.ResolveTop();

                if (top == null)
                    break;

                // 状态动作检查
                _sbaEngine.CheckAndExecute();

                // 收集触发式并放入栈
                _triggerEngine.PutTriggersOnStack();
            }

            // 栈清空后，检查状态稳定性
            _sbaEngine.ExecuteAll();
        }
    }
}
