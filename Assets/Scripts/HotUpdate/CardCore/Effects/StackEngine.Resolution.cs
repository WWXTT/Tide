using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using CardCore.Attribute;
using CardCore.Attribute.Handlers;

namespace CardCore
{
    public partial class StackEngine
    {
        /// <summary>
        /// 玩家 Pass（让出优先权）。
        /// 双方连续 Pass 触发结算，结算可能 await UI（目标选择弹窗）。
        /// </summary>
        public async UniTask PlayerPass(Player player)
        {
            if (player != _priorityHolder) return;

            _consecutivePassCount++;
            GameActions.Crumb($"CF-pass by={player?.Name} count={_consecutivePassCount} begin={_consecutivePassCount >= 2}");

            EventManager.Instance.Publish(new PriorityPassEvent
            {
                PassingPlayer = player,
                BothPassed = _consecutivePassCount >= 2
            });

            if (_consecutivePassCount >= 2)
            {
                await BeginResolution();
                return;
            }

            _priorityHolder = player.Opponent;
            EventManager.Instance.Publish(new PriorityGainEvent
            {
                GainingPlayer = _priorityHolder
            });
        }

        /// <summary>
        /// 玩家选择发动速度效果。
        /// PlayerChooseEffect 的实现是从待发队列移除——若调用方（如 GameActions.ActivateEffect）
        /// 传入的是直构的 PendingEffect（从未入队），移除恒失败；此处先入队再选，统一走「出队→入栈」。
        /// 已在队中的调用不受影响（首次移除即成功）。
        /// </summary>
        public bool PlayerActivateVoluntary(PendingEffect effect)
        {
            if (effect == null || effect.ActivationType != EffectActivationType.Voluntary)
                return false;

            var chosen = _pendingQueue.PlayerChooseEffect(effect);
            if (chosen == null)
            {
                _pendingQueue.AddPendingEffect(effect);
                chosen = _pendingQueue.PlayerChooseEffect(effect);
                if (chosen == null) return false;
            }

            if (TryActivateEffect(chosen))
            {
                _consecutivePassCount = 0;
                return true;
            }

            // 速度计数拒绝时不丢弃，回插待发队列
            GameActions.Crumb($"CF-voluntary-requeue def={chosen.Effect?.Id} speed={chosen.ActivationSpeed} ctr={_speedCounter.DeclaredSpeed} active={chosen.Controller == _activePlayer}");
            _pendingQueue.AddPendingEffect(chosen);
            return false;
        }

        /// <summary>
        /// 获取可发动的速度效果列表（2026-10-18 定案：门槛=全严格大于；空栈首动免门槛——
        /// 主阶段空栈发动 0 速可选触发靠此豁免，stackEmpty 由本引擎真值传入）
        /// </summary>
        public List<PendingEffect> GetActivatableVoluntaryEffects(Player activator)
        {
            return _pendingQueue.GetVoluntaryEffects(_stack.Count == 0);
        }

        /// <summary>
        /// 开始结算
        /// </summary>
        private async UniTask BeginResolution()
        {
            // 取证面包屑默认关闭（CrumbEnabled 仅验证器置位）：栈对象描述串（LINQ Select + string.Join）
            // 只在开启时拼——每次结算开始的零分配（2026-12-13）。DescribeStackObject 纯读无副作用。
            if (GameActions.CrumbEnabled)
                GameActions.Crumb($"CF-res-begin stack={_stack.Count} items={string.Join(",", _stack.Select(DescribeStackObject))}");
            _speedCounter.BeginResolution();
            _speedCounter.SetProcessingSpeed(PeekStack()?.ProcessingSpeed ?? 0);
            _waitingForPlayer = false;

            // 真连锁判定（2026-11-04 连锁日志定案）：结算开始时栈上真实对象 ≥2 =有人跟了连锁。
            // 阶段窗伪对象不计——主阶段窗下出牌栈=[阶段窗,卡]，StackSize=2 但只是普通处理。
            int realCount = _stack.Count(it => !it.IsPhaseWindow);

            EventManager.Instance.Publish(new StackResolutionStartEvent
            {
                StackSize = _stack.Count,
                RealCount = realCount,
                TopItem = _stack.Count > 0 ? _stack.Peek() : null // LIFO 首结算项（2026-11-03 连锁日志「逆处理」行）
            });

            await ResolveStack(realCount);
        }

        /// <summary>
        /// 结算栈（LIFO）
        /// 每个可反制的栈顶处理前仅向对方询问效果无效；新声明可继续连锁。
        /// 原子执行后排入自动效果并嵌套结算，暂停条目在执行记录中保留到恢复。
        /// 原子效果异步执行：交互效果可 await UI，期间 IsResolving=true 阻止主循环重入。
        /// </summary>
        private async UniTask ResolveStack(int realCountAtStart)
        {
            _isResolving = true;
            try
            {
                int guardResolve = 0;
                bool resolvedRealItems = false; // 本次结算是否含真实栈对象（2026-11-03 连锁日志——纯阶段窗排干不出「连锁结束」行）
                while (_stack.Count > 0)
                {
                    if (++guardResolve > 200) { GameActions.Crumb("resolve GUARD-200 break"); break; }
                    if (await ResolveTopAsync()) resolvedRealItems = true;
                }

                await FinishResolution(resolvedRealItems, realCountAtStart);
            }
            finally
            {
                _isResolving = false;
                CloseNestedWindow(); // 异常收口：结算窗不得跨结算残留（2026-12-23 P3）
                // 异常收口（2026-09-20）：ResolveStack 中途抛出时 FinishResolution 不会执行——
                // 记速器永久锁在「结算中」，后续一切速度发动（攻击宣言/cast）静默被拒（曾致
                // 验证器战斗段整体级联假失败）。正常路径 FinishResolution 已 Reset，此处为无操作。
                if (_speedCounter.IsResolving) _speedCounter.Reset();
            }
        }

        /// <summary>常规和插入条目共用：询问效果无效、执行一次、发布完成事件。
        /// 窗内追加声明时先让新栈顶处理；暂停的外层条目只留在执行记录里，不重复入栈或付费。</summary>
        private async UniTask<bool> ResolveTopAsync()
        {
            var top = _stack.Peek();
            _speedCounter.SetProcessingSpeed(top.ProcessingSpeed);
            var core = GameCore.Instance;
            if (IsNegatableForResolution(top) && GameActions.HasNegateEffectCandidate(core, top))
            {
                await GameActions.SettleNegateWindowAsync(core, top);
                if (!ReferenceEquals(PeekStack(), top)) return false;
            }
            _stack.Pop();
            if (!top.IsPhaseWindow) _chainRealResolvedCount++;
            _processingStack.Add(top);
            try
            {
                GameActions.Crumb($"resolve top {DescribeStackObject(top)}");
                if (top.IsSBA)
                {
                    core?.SBAEngine.ExecuteAll();
                    core?.CheckLifeGameOver();
                }
                else if (top.IsPhaseWindow) GameActions.Crumb("CF-phase-window-vanish");
                else if (top.IsGuardDeclaration) core?.CombatSystem?.ResolveGuardDeclaration(top);
                else if (top.IsAttackDeclaration) core?.CombatSystem?.ResolveAttackDeclaration(top);
                else if (top.IsCardCast) await GameActions.ResolveCardCastAsync(top);
                else await _executor.ExecuteAsync(top);
            }
            finally { _processingStack.RemoveAt(_processingStack.Count - 1); }

            EventManager.Instance.Publish(new StackResolutionEndEvent { StackSize = _stack.Count, ResolvedItem = top });
            return !top.IsPhaseWindow;
        }

        /// <summary>逐原子排入新触发的自动效果，按 LIFO 处理到插入前的深度。
        /// 中断点保存在外层调用栈，恢复时同时还原外层的处理速度。</summary>
        internal async UniTask ResolveInsertedTriggersAsync()
        {
            var core = GameCore.Instance;
            if (core == null) return;
            int savedProcessing = _speedCounter.ProcessingSpeed;
            try
            {
                for (int guard = 0; guard < 64 && _pendingQueue.HasAutoEffects; guard++)
                {
                    int baseCount = _stack.Count;
                    ProcessTriggeredEffects();
                    if (_stack.Count <= baseCount) return;
                    GameActions.Crumb($"CF-insert size={_stack.Count - baseCount} base={baseCount}");
                    while (_stack.Count > baseCount)
                    {
                        if (++guard > 256) { GameActions.Crumb("CF-insert GUARD break"); break; }
                        await ResolveTopAsync();
                        if (core.IsGameOver) return;
                    }
                }
            }
            finally { _speedCounter.SetProcessingSpeed(savedProcessing); }
        }

        internal static bool IsNegatableForResolution(EffectInstance e)
            => e != null && !e.IsSBA && !e.IsPhaseWindow && !e.IsAttackDeclaration && !e.IsGuardDeclaration
               && (e.IsCardCast || (e.Definition != null && !Attribute.InsulatorRules.IsActive(e.Source)))
               && !e.IsActivationNegated && !e.IsEffectNegated;

        /// <summary>链尾触发批直接进入处理，仅逐条询问效果无效。
        /// 状态检查直接执行，死亡、施放结清等新事件产生的条目继续排入，直至稳定。</summary>
        private async UniTask FinishResolution(bool resolvedRealItems, int realCountAtStart)
        {
            _speedCounter.Reset();
            _waitingForPlayer = false;

            EventManager.Instance.Publish(new StackEmptyEvent
            {
                LastPriorityHolder = _priorityHolder,
                HadRealItems = resolvedRealItems, // 2026-11-03 连锁日志：纯阶段窗排干不出「连锁结束」行
                WasChain = realCountAtStart >= 2 || _chainRealResolvedCount >= 2 // 2026-12-26 三改：含结算期间插入/窗内新入栈的真实条目（旧·只按开始处理时的条目数 → 嵌套链误判）
            });

            for (int guard = 0; guard < 16; guard++)
            {
                // 终局搁浅（保持旧定案）：判负后不再开触发式/SBA 新一轮——否则判负同批入队的
                // 亡语会上栈结算（HasAutoEffects 分支先于下方 IsGameOver 检查 return，顺序敏感）
                var coreEarly = GameCore.Instance;
                if (coreEarly != null && coreEarly.IsGameOver) return;

                if (_pendingQueue.HasAutoEffects)
                {
                    ProcessTriggeredEffects();
                    if (_stack.Count > 0)
                    {
                        // 自动与强制均不开普通发动窗，沿用双让过驱动的结算流程。
                        _priorityHolder = _activePlayer;
                        _consecutivePassCount = 0;
                        await PlayerPass(_priorityHolder);
                        await PlayerPass(_priorityHolder);
                        return;
                    }
                }

                var core = GameCore.Instance;
                if (core == null) break;

                // 关键状态检查不开放响应窗口，先处理死亡再检查终局。
                bool sbaCritical = core.SBAEngine.HasCriticalPendingAfterCheck();
                GameActions.Crumb($"[SBA] check crit={sbaCritical} stack={_stack.Count}");
                if (sbaCritical)
                {
                    core.SBAEngine.ClearCriticalPending();
                    core.SBAEngine.ExecuteAll();
                    core.CheckLifeGameOver();
                    if (core.IsGameOver) return;
                    continue;
                }

                core.SBAEngine.ExecuteAll();   // 无关键 SBA：记账型照旧自发执行（ZoneChange 事件补发等）
                core.CheckLifeGameOver();      // 兜底（关键判负已走 SBA 轮；幂等）
                if (core.IsGameOver) return;

                if (!_pendingQueue.HasAutoEffects)
                {
                    // 效果结算后 flush（2026-11-06 判据七·充盈改造）：连锁终点稳定点统一补发——
                    // 充盈奖励（直发）与 CardCastSettledEvent 观察族触发可能产生新待发/关键 SBA，
                    // continue 再走一轮（guard 16 兜底）；无待补发才算真稳定。
                    if (BranchEngines.HasPendingCastSettles)
                    {
                        GameActions.Crumb("[CastSettled] flush at chain end");
                        BranchEngines.FlushCardCastSettled();
                        continue;
                    }
                    _chainRealResolvedCount = 0; // 连锁真正稳定收口（WasChain 计数清零，下一链重新计）
                    break; // 稳定：无新动作、无新触发
                }
            }
        }

        public void OnTurnStart(Player newTurnPlayer)
        {
            _activePlayer = newTurnPlayer;
            _priorityHolder = newTurnPlayer;
            _consecutivePassCount = 0;
            _waitingForPlayer = false;
        }

        public void Clear()
        {
            _stack.Clear();
            _chainRealResolvedCount = 0;
            _speedCounter.Reset();
            _pendingQueue.Clear();
            _waitingForPlayer = false;
            _consecutivePassCount = 0;
            _nestedWindowActive = false; // 结算窗随栈清一并关（2026-12-23 P3）
            _resolutionMode = false;
            _resolutionTarget = null;
        }

        /// <summary>CF 取证：栈对象一行描述（类型+身份，自顶向下）。</summary>
        private static string DescribeStackObject(EffectInstance o)
            => o == null ? "null"
             : o.IsAttackDeclaration ? $"ATK:{(o.Source as Card)?.ID ?? o.Source?.ToString()}"
             : o.IsGuardDeclaration ? $"GRD:{(o.Source as Card)?.ID ?? o.Source?.ToString()}"
             : o.IsCardCast ? $"CAST:{(o.Source as Card)?.ID}"
             : o.IsSBA ? "SBA"
             : o.IsPhaseWindow ? "PHASE-WIN"
             : $"{o.Definition?.Id ?? "?"}";

        public List<EffectInstance> GetStackContents()
        {
            return _stack.Reverse().ToList();
        }

        public UniTask PassPriority(Player player)
        {
            return PlayerPass(player);
        }

        public async UniTask ResolveTop()
        {
            if (_stack.Count > 0)
            {
                _isResolving = true;
                try
                {
                    var top = _stack.Pop();
                    // SBA 伪对象：与 ResolveStack 同一消费口径（到点重查）；攻击/守卫宣言走战斗结算；
                    // 整卡施放对象走 cast 结算
                    if (top.IsSBA)
                    {
                        var sbaCore = GameCore.Instance;
                        if (sbaCore != null)
                        {
                            sbaCore.SBAEngine.ExecuteAll();
                            sbaCore.CheckLifeGameOver();
                        }
                    }
                    else if (top.IsGuardDeclaration)
                        GameCore.Instance?.CombatSystem?.ResolveGuardDeclaration(top);
                    else if (top.IsAttackDeclaration)
                        GameCore.Instance?.CombatSystem?.ResolveAttackDeclaration(top);
                    else if (top.IsCardCast)
                        await GameActions.ResolveCardCastAsync(top);
                    else
                        await _executor.ExecuteAsync(top);
                    // 2026-09-13 定案：记速器=本连锁最高速度，逐个结算不递减——栈排干时归 0
                    if (_stack.Count == 0)
                        _speedCounter.Reset();
                }
                finally
                {
                    _isResolving = false;
                }
            }
        }

        public EffectInstance Peek()
        {
            return _stack.Count > 0 ? _stack.Peek() : null;
        }

        /// <summary>栈上是否还有 SBA 伪对象（2026-11-05：SBA 救回窗口判定——GetStackContents 会滤掉
        /// 伪对象，不能用来判窗口；这里直查原始栈）。</summary>
        public bool HasPendingSba()
        {
            foreach (var o in _stack)
                if (o != null && o.IsSBA) return true;
            return false;
        }

        /// <summary>
        /// 重定向栈顶效果的目标（RedirectTarget 原子效果使用）。
        /// 栈顶无对象时返回 false。
        /// </summary>
        public bool RetargetTopStackObject(List<Entity> newTargets)
        {
            if (_stack.Count == 0 || newTargets == null) return false;
            _stack.Peek().Targets = new List<Entity>(newTargets);
            return true;
        }

        public EffectExecutor GetExecutor() => _executor;
    }
}
