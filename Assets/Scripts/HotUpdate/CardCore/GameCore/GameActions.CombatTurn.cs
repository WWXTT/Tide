using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 玩家可执行的操作 — 统一入口
    public static partial class GameActions
    {
        /// 主阶段：宣言攻击（2026-09-16 战斗接入栈机器定案：攻击=速度0栈对象，逐攻击开窗）。
        /// 资格（CanDeclareAttack+CanAttackTarget）→ StackEngine.PushAttackDeclaration
        /// （宣言期零支付，防守方获响应窗口——发动弹窗候选：守卫速度1/响应卡）→
        /// 双 Pass 结算（重检+体力支付→战斗三段，死亡处理走栈机器 SBA 轮）。
        /// 主阶段+回合方在此把守；速度门（0≥计数器）在 PushAttackDeclaration。
        /// </summary>
        public static bool DeclareAttack(GameCore core, Player player, Entity attacker, Entity target)
            => DeclareAttack(core, player, attacker, target, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：拒绝文案直读闸门（UI toast / 网络 Error 帧透传），
        /// 攻击者侧/目标侧资格经 CombatSystem.TryDeclareAttack/TryAttackTarget 单源透传。</summary>
        public static bool DeclareAttack(GameCore core, Player player, Entity attacker, Entity target, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false; // 暂停闸（2026-11-21 通用暂停系统）
            if (core == null || player == null) { reason = "内部错误：空参数"; return false; }
            if (!core.TurnEngine.CanCombatAction())
            {
                reason = core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main
                    ? $"攻击只能在你的主阶段（当前：{core.TurnEngine.CurrentPhase?.Phase}）"
                    : "当前不可宣言攻击（阶段非激活态/结算中）";
                return false;
            }
            if (core.TurnEngine.TurnPlayer != player) { reason = "现在不是你的回合"; return false; }
            if (RejectIfTurnLocked(core, player, out reason)) return false; // 操控回合锁闸（2026-11-30）

            // 教学引导闸（2026-10-06）：先于常规资格——引导步骤语义优先（错误目标/锁定生物在此拒绝）
            var guideReject = RuleHooks.TutorialAttackGate?.Invoke(player, attacker, target);
            if (guideReject != null)
            {
                reason = $"教学引导：{guideReject}";
                TideLog.Warn($"[GameActions] 攻击被教学引导拒绝：{guideReject}");
                return false;
            }

            var combat = core.CombatSystem;
            if (!combat.TryDeclareAttack(attacker, player, out reason)) return false;
            if (!combat.TryAttackTarget(attacker, target, player, out reason)) return false;

            // §11 过载闸（2026-11-09 裁定）：过载卡拒绝攻击宣言（按主动效果失效处理）
            if (attacker is Card atkBudget && !CardEffectBudget.Instance.CanCommit(atkBudget, out var atkOverload))
            {
                reason = atkOverload;
                Crumb($"CF-attack-reject src={atkBudget.ID} reason={atkOverload}");
                return false;
            }

            if (!core.StackEngine.PushAttackDeclaration(attacker, target, player))
            { reason = "攻击入栈被拒（速度门/栈结算中）"; return false; }
            // §11.3：攻击宣言成功后计数
            if (attacker is Card atkCommitted)
                CardEffectBudget.Instance.Commit(atkCommitted, CardEffectCommitKind.Attack, out _);
            // §11.2.1 OnTargeted 白名单（计入不压——嘲讽/隐密是静态防御性关键词）：被指定为攻击目标记 1 次
            if (target is Card tgtCard
                && (target.HasKeyword(Attribute.KeywordRules.Taunt) || target.HasKeyword(Attribute.KeywordRules.Concealed)))
                CardEffectBudget.CommitKeyword(tgtCard);
            RuleHooks.OnTutorialAttackDeclared?.Invoke(player, attacker, target);
            return true;
        }

        /// <summary>移动（2026-12-25 定稿版·基础动作）：主阶段回合方消耗 1 点体力将己方战场上生物移动到
        /// **相邻 1 格空位**（可进入敌方控制区域占据其部署空位）；
        /// 不消耗元素费用、不走效果栈（原「移动」原子退役）。合法性=GameBoard.MoveUnitRules 单源
        ///（TryMove 终检：相邻·单位格·空格·非原地）；体力闸=行动许可 ∧ 余额 ≥1；棋盘未装配（联机早期/
        /// 纯核心夹具）→ 拒绝「未装配棋盘」。</summary>
        public static bool MoveUnit(GameCore core, Player player, Card unit, int x, int z)
            => MoveUnit(core, player, unit, x, z, out _);

        public static bool MoveUnit(GameCore core, Player player, Card unit, int x, int z, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false;
            if (core == null || player == null || unit == null) { reason = "内部错误：空参数"; return false; }
            if (!core.TurnEngine.CanCombatAction())
            {
                reason = core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main
                    ? $"移动只能在你的主阶段（当前：{core.TurnEngine.CurrentPhase?.Phase}）"
                    : "当前不可移动（阶段非激活态/结算中）";
                return false;
            }
            if (core.TurnEngine.TurnPlayer != player) { reason = "现在不是你的回合"; return false; }
            if (RejectIfTurnLocked(core, player, out reason)) return false;
            if (!core.ZoneManager.IsCardInZone(unit, player, Zone.Battlefield) || unit.GetController() != player)
            { reason = "只能移动己方战场上的单位"; return false; }
            if (unit.GetMaxStamina() <= 0 || !unit.IsLivingUnit()) { reason = "仅生物可移动"; return false; }
            if (Effects.ChargeSystem.ActionLocked(unit)) { reason = "蓄力或防御姿态中不能移动"; return false; }
            if (!unit.CanAct()) { reason = unit.IsFrozen() ? "冻结中无法移动" : "沉睡/失效中无法移动"; return false; }
            if (unit.GetStamina() < StaminaRules.MoveCost) { reason = "力竭：体力不足"; return false; }
            if (GameBoard.MoveUnitRules.Current == null) { reason = "未装配棋盘"; return false; }
            if (Attribute.SuppressRules.IsOverloaded(unit)) { reason = "过载：本回合无法行动"; return false; }

            // 终检在 TryMove（相邻·单位格·空格·非原地）；成功后扣体（不动盘面即不扣）
            if (!GameBoard.MoveUnitRules.TryMove(unit, x, z))
            {
                reason = "目标格不合法（须相邻 1 格的空单位格）";
                return false;
            }
            unit.SpendStamina(StaminaRules.MoveCost, "移动");
            CardEffectBudget.Instance.Commit(unit, CardEffectCommitKind.Attack, out _); // 计入每卡 30 次过载保底
            core.PublishEvent(new KeywordAppliedEvent
            {
                Target = unit,
                Keyword = "移动",
                Detail = $"移动到 ({x},{z})",
                Source = unit,
            });
            return true;
        }
        private static bool DefenseWindow(GameCore core, Player player, Card card)
            => core != null && player != null && card != null && !RejectIfPaused(core, out _)
                && !RejectIfTurnLocked(core, player, out _) && core.TurnEngine.TurnPlayer == player
                && core.TurnEngine.CanCombatAction() && core.StackEngine.IsEmpty
                && core.ZoneManager.IsCardInZone(card, player, Zone.Battlefield) && card.GetController() == player;

        /// <summary>己方主要阶段免费开启印刷防御姿态，之后不得主动行动。</summary>
        public static bool TakeStance(GameCore core, Player player, Card card, out string reason)
        {
            if (!DefenseWindow(core, player, card) || !Effects.ChargeSystem.CanTakeStance(card))
            { reason = "当前不能开启防御姿态"; return false; }
            Effects.ChargeSystem.TakeStance(card);
            reason = null;
            return true;
        }

        /// <summary>对手预警期间指定一个被保护者，真正代受该份伤害时再扣体。</summary>
        public static bool ReserveAssist(GameCore core, Player player, Card protector, Card charger, Entity victim, out string reason)
        {
            var rec = Effects.ChargeSystem.Pending.FirstOrDefault(r => r.Charger == charger);
            if (!DefenseWindow(core, player, protector) || !Effects.ChargeSystem.CanReserve(rec, protector, victim))
            { reason = "无法为该预警预约援护"; return false; }
            rec.Assists.Add(victim, protector);
            reason = null;
            return true;
        }

        /// <summary>锁定邻格蓄力。</summary>
        public static bool DeclareCharge(GameCore core, Player player, Card charger, int x, int z)
            => DeclareCharge(core, player, charger, x, z, out _);

        public static bool DeclareCharge(GameCore core, Player player, Card charger, int x, int z, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false;
            if (core == null || player == null || charger == null) { reason = "内部错误：空参数"; return false; }
            if (!core.TurnEngine.CanCombatAction())
            {
                reason = core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main
                    ? $"蓄力只能在你的主阶段（当前：{core.TurnEngine.CurrentPhase?.Phase}）"
                    : "当前不可蓄力（阶段非激活态/结算中）";
                return false;
            }
            if (core.TurnEngine.TurnPlayer != player) { reason = "现在不是你的回合"; return false; }
            if (RejectIfTurnLocked(core, player, out reason)) return false;
            if (Attribute.SuppressRules.IsOverloaded(charger)) { reason = "过载：本回合无法行动"; return false; }
            return Effects.ChargeSystem.Declare(core, player, charger, x, z, out reason);
        }

        // ======================================== 回合控制 ========================================

        /// <summary>
        /// 结束回合（2026-11-01 阶段优先权窗改版；2026-11-18 End 相位窗口改版：双窗=①「结束阶段
        /// 开始」（本口）+②「主阶段开始」（GameCore.OnMainPhaseStartedWindow 订阅
        /// PhaseStartEvent(Main)，原「回合结束前」时点废弃））：
        /// 主阶段可结束态（相位 Active+栈空+非结算中）时**先真实推进 Main→End**（EndTurnWithEndWindow
        /// 延发结束收口），再压 0 速阶段窗伪对象在 End 相位内开「结束阶段开始」窗（窗口存活期间
        /// CurrentPhase==End），窗口排干（响应链/级联触发/SBA 轮一并收口）后 CompleteEndPhase 补发
        /// TurnEndEvent（结束阶段系统行为照旧），之后折返照旧走既有口（帧泵 GameLoopController/
        /// 驱动器 CheckPhaseTransition）——新回合主阶段开始时窗②自然开启。非可结束态（同帧双击/
        /// 连锁未清）走引擎静默拒绝路径（行为与旧版一致）。无候选时响应窗泵自动双 Pass——AI/无头局
        /// 全链同步收口不卡死；无响应者注册（编辑器验证）时窗口自动让路，EndTurn 返回时已推进到位
        ///（行为同旧版）。
        /// </summary>
        public static bool EndTurn(GameCore core, Player player)
            => EndTurn(core, player, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：拒绝文案直读闸门——UI 直显，替代旧
        ///「Region 是否开窗」启发式二分猜测。</summary>
        public static bool EndTurn(GameCore core, Player player, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false; // 暂停闸（2026-11-21 通用暂停系统）
            if (core == null || player == null) { reason = "内部错误：空参数"; return false; }
            if (core.TurnEngine.TurnPlayer != player) { reason = "现在不是你的回合"; return false; }

            // 教学引导闸（2026-10-06）：引导步骤未完成时钉住回合（必须先做引导动作）
            var guideReject = RuleHooks.TutorialEndTurnGate?.Invoke(player);
            if (guideReject != null)
            {
                reason = $"教学引导：{guideReject}";
                TideLog.Warn($"[GameActions] 结束回合被教学引导拒绝：{guideReject}");
                return false;
            }

            // 阶段窗①（2026-11-18 End 相位窗口改版）：可结束态**先真实推进 Main→End**
            //（EndTurnWithEndWindow 延发结束收口），窗开在 End 相位内——窗口存活期间
            // CurrentPhase==End（旧版窗开在 Main 内、排干后才推进，phase 观测恒 Main 已废弃）；
            // 排干后 CompleteEndPhase 补发 TurnEndEvent。跳过结束阶段档=进 End 即折返（相位
            // 已非 End）不开窗——跳过口径本就「该阶段系统行为一并跳过」，无窗更自洽。
            if (core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main
                && core.TurnEngine.CurrentPhase?.State == PhaseState.Active
                && core.StackEngine.IsEmpty
                && !core.StackEngine.IsResolving
                && core.TurnEngine.EndTurnWithEndWindow())
            {
                if (core.TurnEngine.CurrentPhase?.Phase == PhaseType.End
                    && core.StackEngine.PushPhaseWindow(core.TurnEngine.TurnPlayer, "结束阶段开始"))
                {
                    EndTurnWithPhaseWindowAsync(core, player).Forget(); // 排干→CompleteEndPhase→教学探针（续链内）
                }
                else
                {
                    if (core.TurnEngine.CurrentPhase?.Phase == PhaseType.End)
                        Crumb("CF-end-window-push-fail"); // 压窗失败异常态（进 End 事件链留了栈内容）：无窗直发收口
                    core.TurnEngine.CompleteEndPhase();   // 非 End（跳过档已折返）时幂等 no-op
                    RuleHooks.OnTutorialTurnEnded?.Invoke(player);
                }
                return true;
            }

            // 真发判定（2026-10-20 教学双推进修复）：TurnEngine 静默拒绝（阶段非 Main/栈未空——
            // 同帧双击、回合翻转前重入的典型态）时**不发教学探针**——否则 OnTutorialTurnEnded
            // 连发两次，连续 end 步一击双进（段七实测：换场/考验武装提前、必杀直伤提前落地）。
            if (!core.TurnEngine.EndTurn())
            {
                reason = core.StackEngine.IsEmpty
                    ? $"当前阶段不可结束回合（{core.TurnEngine.CurrentPhase?.Phase}/{core.TurnEngine.CurrentPhase?.State}）"
                    : "连锁尚未结算——暂时无法结束回合";
                TideLog.Warn("[GameActions] 结束回合被引擎拒绝（阶段已推进/连锁未结算）——不发教学探针");
                return false;
            }
            RuleHooks.OnTutorialTurnEnded?.Invoke(player);
            return true;
        }

        /// <summary>
        /// 阶段窗①「结束阶段开始」续链（2026-11-01 定案；2026-11-18 End 相位窗口改版：
        /// 真实推进已前置到开窗前——EndTurnWithEndWindow 推进 Main→End 并延发结束收口，
        /// 本续链只管窗①排干 + CompleteEndPhase 补发 TurnEndEvent/终局检查）。
        /// 任何一步异常（终局等）即止步，不重试不弹错——状态与旧版拒绝路径一致。
        /// </summary>
        private static async Cysharp.Threading.Tasks.UniTask EndTurnWithPhaseWindowAsync(GameCore core, Player player)
        {
            // 窗①排干：响应窗泵循环到栈空且无待发（含窗口内出牌的整条连锁与级联）
            await SettleResponseWindowAsync(core);
            if (core == null || core.IsGameOver || core.StackEngine == null) return;

            // 延发收口补发：TurnEndEvent（结束阶段系统行为链）+ 终局检查（真发才发教学探针，口径同旧版）
            core.TurnEngine.CompleteEndPhase();
            RuleHooks.OnTutorialTurnEnded?.Invoke(player);
        }

        // ======================================== 栈操作 ========================================

        /// <summary>
        /// 速度发动：玩家主动发动一个效果。
        /// 主动能力的发动代价（2026-09-08 定案；2026-10-15 深夜三类卡改版）：只有主动（Activate_*）=
        /// 发动代价 + 现付元素锚价 + 选定目标（元素费经 ElementCostPrepaid=false 由执行器结算路径扣除；
        /// CanActivate 预检可付性）；只能在自己的主要阶段以速度1使用（记速器须低于1，即栈空）。
        /// 触发式效果不走本入口的代价与付费。发动代价按宿主分域（2026-12-03 用户确认）：
        /// 建筑（战场/技能栏）= **拒发**（禁主动，只挂自动/光环）；生物 = 体力
        ///（恒体力，警戒不抵扣）；技能区奇迹（英雄技能载体）= 体力（每回合一次闸门）。
        /// </summary>
        public static bool ActivateEffect(GameCore core, Player player, EffectDefinition effect, Card source, int paidBoost = 0)
            => ActivateEffect(core, player, effect, source, paidBoost, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：既有 Crumb 取证分支同步升级为用户可读
        /// reason（Crumb 保留作验证器取证），闸序零变化。</summary>
        public static bool ActivateEffect(GameCore core, Player player, EffectDefinition effect, Card source, int paidBoost, out string reason)
            => ActivateEffect(core, player, effect, source, null, null, paidBoost, out reason);

        /// <summary>动态数量版（2026-11-14）：targets=声明期预选目标、dynamicCounts=每原子动态数量
        /// （下标=效果原子序）。计数先落到 effect 原子，CanActivate/结算扣费按 base×N；预选目标随
        /// PendingEffect 入栈（结算期有序消费，不再弹窗）。null=旧行为（结算期各自解析）。</summary>
        public static bool ActivateEffect(GameCore core, Player player, EffectDefinition effect, Card source,
            List<Entity> targets, IReadOnlyList<int> dynamicCounts, int paidBoost, out string reason)
            => ActivateEffect(core, player, effect, source, targets, dynamicCounts, paidBoost, null, out reason);

        /// <summary>交互参数版（2026-11-19 P1 v0.3）：interaction=声明期移动落格/宣言卡名——随
        /// PendingEffect 入栈（结算期 MoveUnitHandler/ProphecyHandlerUtil 消费）；null=旧行为。
        /// 2026-11-27：失败时补发 <see cref="EffectActivationRejectedEvent"/>，供战斗音效播“发动失败”；
        /// 条件/费用/时机不满足都算失败。事件只做表现，不改任何区域/光环判定。</summary>
        public static bool ActivateEffect(GameCore core, Player player, EffectDefinition effect, Card source,
            List<Entity> targets, IReadOnlyList<int> dynamicCounts, int paidBoost, InteractionParams interaction, out string reason)
            => ActivateEffect(core, player, effect, source, targets, dynamicCounts, paidBoost, interaction, null, out reason);

        /// <summary>带声明期参照的完整入口。网络选位与本地预选共用预检、预付、过载计数和失败事件。</summary>
        public static bool ActivateEffect(GameCore core, Player player, EffectDefinition effect, Card source,
            List<Entity> targets, IReadOnlyList<int> dynamicCounts, int paidBoost, InteractionParams interaction,
            List<Entity> references, out string reason)
        {
            bool ok = ActivateEffectCore(core, player, effect, source, targets, dynamicCounts, paidBoost, interaction, references, out reason);
            if (!ok && source != null && !string.IsNullOrEmpty(reason))
            {
                EventManager.Instance.Publish(new EffectActivationRejectedEvent
                {
                    Card = source,
                    Controller = player,
                    Reason = reason
                });
            }
            return ok;
        }

        private static bool ActivateEffectCore(GameCore core, Player player, EffectDefinition effect, Card source,
            List<Entity> targets, IReadOnlyList<int> dynamicCounts, int paidBoost, InteractionParams interaction,
            List<Entity> references, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false; // 暂停闸（2026-11-21 通用暂停系统）
            if (core == null || player == null || effect == null) { reason = "内部错误：空参数"; return false; }
            // 动态数量：预检/扣费/执行三处同表（ActivateEffect 入口统一落表，幂等）
            CostDerivationService.ApplyDynamicCounts(effect, dynamicCounts);
            if (core.TurnEngine.TurnPlayer != player)
            {
                reason = "只能在你的回合发动主动效果";
                Crumb($"CF-activate-reject def={effect.Id} reason=非回合方 by={player?.Name}");
                return false;
            }
            if (RejectIfTurnLocked(core, player, out reason))
            {
                Crumb($"CF-activate-reject def={effect.Id} reason=操控回合锁 by={player?.Name}"); // 操控回合锁闸（2026-11-30）
                return false;
            }
            if (core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main)
            {
                reason = $"效果发动只能在你的主阶段（当前：{core.TurnEngine.CurrentPhase?.Phase}）";
                Crumb($"CF-activate-reject def={effect.Id} reason=非主阶段({core.TurnEngine.CurrentPhase?.Phase})");
                return false;
            }

            // 禁发令硬闸 2026-11-06 改版退役（禁自动令不拦主动发动——自动效果闸在
            // TriggerEngine.FindMatchingEffects，触发式不经网络 intent，无对应硬闸）。

            // 教学引导闸（2026-10-23 元素合成步）：资源步期间拦截玩家侧主动效果发动——
            // 防把后续步骤要用的效果提前烧掉（体力后步骤软锁）；AI 侧与响应路径不经此口
            var guideReject = RuleHooks.TutorialActivateGate?.Invoke(player, source, effect);
            if (guideReject != null)
            {
                reason = $"教学引导：{guideReject}";
                Crumb($"CF-activate-reject def={effect.Id} reason=引导闸：{guideReject}");
                return false;
            }

            // 发动代价预检（仅主动；战场源卡，手牌施放不适用）：
            // 2026-12-25 定稿版体力规则：建筑=拒发；生物=体力 ≥ max(1, 格距)（按声明期目标算，无目标按 1）。
            int staminaCost = Attribute.StaminaRules.EffectStaminaCost(source, targets);
            if (effect.IsActivatedEffect && source != null
                && core.ZoneManager.IsCardInZone(source, source.GetController(), Zone.Battlefield))
            {
                if (!Attribute.CounterRules.CanPayActivationCost(source, staminaCost, out reason))
                {
                    Crumb($"CF-activate-reject def={effect.Id} reason={reason} src={source.ID}");
                    return false;
                }
            }

            var pending = PendingEffect.Create(
                effect,
                source,
                player,
                core.TurnEngine.TurnPlayer,
                core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby,
                paidBoost: paidBoost);
            // 动态数量（2026-11-14）：声明期预选目标随待发入栈（结算期有序消费，不再弹窗）
            if (targets != null && targets.Count > 0)
                pending.SelectedTargets = new List<Entity>(targets);
            if (references != null && references.Count > 0)
                pending.SelectedReferences = new List<Entity>(references);
            // 声明期交互参数（P1 2026-11-19 v0.3）：移动格/宣言名随待发入栈（null=无）
            if (interaction != null)
                pending.Interaction = interaction;

            // §11 过载闸（2026-11-09 裁定）：主动效果入栈前查源卡预算
            if (source != null && !CardEffectBudget.Instance.CanCommit(source, out var actOverload))
            {
                reason = actOverload;
                Crumb($"CF-activate-reject def={effect.Id} reason={actOverload} src={source.ID}");
                return false;
            }

            // 体力预付（2026-12-25 定稿版）：主动效果发动=声明期扣 1 点（min 单价，不退——与「发动无效
            // 扣费照付」同口径）；结算期按 max(1, 格距) 补差（EffectExecutor）。入栈被拒则退还。
            bool prepaidStamina = effect.IsActivatedEffect && source != null
                                   && core.ZoneManager.IsCardInZone(source, source.GetController(), Zone.Battlefield)
                                   && source.SpendStamina(1, "发动效果");
            pending.StaminaPaidAtDeclaration = prepaidStamina;

            var activated = core.StackEngine.PlayerActivateVoluntary(pending);
            if (!activated)
            {
                reason = $"发动入栈被拒（速度门/栈结算中，记速器 {core.StackEngine.SpeedCounter.DeclaredSpeed}）";
                Crumb($"CF-activate-reject def={effect.Id} reason=速度门或入栈失败 ctr={core.StackEngine.SpeedCounter.DeclaredSpeed} stack={core.StackEngine.StackSize}");
                if (prepaidStamina) source.RestoreStamina(1, "入栈被拒退还");
            }

            // §11.3：主动/自愿触发在成功入栈后计数（本次结算不受自己刚挂的过载影响）
            if (activated && source != null)
                CardEffectBudget.Instance.Commit(source,
                    effect.IsActivatedEffect ? CardEffectCommitKind.Active : CardEffectCommitKind.Triggered, out _);

            // 发动代价已在上文预付（体力 1 点；结算期补差）；建筑已在预检拒发（禁主动），不会到达支付。

            if (activated)
                RuleHooks.OnTutorialEffectActivated?.Invoke(player, source); // 教学探针（2026-10-23 activate 步完成信号）

            return activated;
        }

        /// <summary>
        /// 响应窗口内发动主动效果（2026-10-17 连锁门禁收敛定案）：与 ActivateEffect 同构，
        /// 差异=不设「回合方+主阶段」闸（那是非响应场景的时点语义，不是连锁条件——防守方凭
        /// 速度 &gt; 记速器在攻宣窗口连锁 2 速主动效果正是本口要放行的场景），改设栈上下文守卫
        /// （有对象可响应且不在结算中——泵上下文天然满足，防御性保留）。
        /// 速度门权威仍在 StackEngine.TryActivateEffect（回合方 ≥ / 非回合方严格大于）。
        /// 发动代价同口径：建筑拒发（禁主动）；生物/技能区奇迹=源体力；发动成功支付。
        /// </summary>
        public static bool ActivateEffectInResponse(GameCore core, Player player, EffectDefinition effect, Card source)
            => ActivateEffectInResponse(core, player, effect, source, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：Crumb 取证保留，同步升级 reason。</summary>
        public static bool ActivateEffectInResponse(GameCore core, Player player, EffectDefinition effect, Card source, out string reason)
            => ActivateEffectInResponse(core, player, effect, source, null, out reason);

        /// <summary>交互参数版（2026-11-19 P1 修复·反馈追补）：响应发动同样携带移动格/宣言名
        ///（LAE RespondActivate 行的 Interaction 原样入栈）；null=旧行为。</summary>
        public static bool ActivateEffectInResponse(GameCore core, Player player, EffectDefinition effect, Card source,
            InteractionParams interaction, out string reason)
        {
            reason = null;
            if (RejectIfPaused(core, out reason)) return false; // 暂停闸（2026-11-21 通用暂停系统）
            if (core == null || player == null || effect == null || source == null) { reason = "内部错误：空参数"; return false; }
            if (RejectIfTurnLocked(core, player, out reason))
            {
                Crumb($"CF-activate-reject def={effect.Id} reason=操控回合锁 by={player?.Name}"); // 操控回合锁闸（2026-11-30）
                return false;
            }
            if (core.StackEngine.IsEmpty || core.StackEngine.IsResolving)
            {
                reason = "响应窗口已关闭（栈空或结算中）";
                Crumb($"CF-activate-reject def={effect.Id} reason=响应窗口已关闭（栈空或结算中）");
                return false;
            }

            // 禁发令硬闸 2026-11-06 改版退役（禁自动令不拦主动发动，与 ActivateEffect 同口径）。

            if (effect.IsActivatedEffect)
            {
                if (!Attribute.CounterRules.CanPayActivationCost(source, out reason))
                {
                    Crumb($"CF-activate-reject def={effect.Id} reason={reason} src={source.ID}");
                    return false;
                }
            }

            var pending = PendingEffect.Create(
                effect,
                source,
                player,
                core.TurnEngine.TurnPlayer,
                core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby);
            if (interaction != null) pending.Interaction = interaction; // P1 修复：响应路径交互参随待发入栈

            // §11 过载闸：响应路径同口径（入栈前查源卡预算）
            if (!CardEffectBudget.Instance.CanCommit(source, out var respOverload))
            {
                reason = respOverload;
                Crumb($"CF-activate-reject def={effect.Id} reason={respOverload} src={source.ID}");
                return false;
            }

            // 体力预付（与 ActivateEffect 同口径；结算期按格距补差）——响应路径无预选目标按 1 预付；
            // 入栈被拒则退还
            bool prepaidStamina = effect.IsActivatedEffect && source is Card respCard
                                   && core.ZoneManager.IsCardInZone(respCard, respCard.GetController(), Zone.Battlefield)
                                   && respCard.SpendStamina(1, "发动效果");
            pending.StaminaPaidAtDeclaration = prepaidStamina;

            var activated = core.StackEngine.PlayerActivateVoluntary(pending);
            if (!activated)
            {
                reason = $"发动入栈被拒（速度门/栈结算中，记速器 {core.StackEngine.SpeedCounter.DeclaredSpeed}）";
                Crumb($"CF-activate-reject def={effect.Id} reason=速度门或入栈失败 ctr={core.StackEngine.SpeedCounter.DeclaredSpeed} stack={core.StackEngine.StackSize}");
                if (prepaidStamina && source is Card refundCard) refundCard.RestoreStamina(1, "入栈被拒退还");
                return false;
            }

            // §11.3：成功入栈后计数
            CardEffectBudget.Instance.Commit(source,
                effect.IsActivatedEffect ? CardEffectCommitKind.Active : CardEffectCommitKind.Triggered, out _);

            return true;
        }

        /// <summary>
        /// 玩家 Pass 优先权
        /// </summary>
        public static bool PassPriority(GameCore core, Player player)
        {
            if (core == null || player == null) return false;
            // 逐条处理窗由 RegisterNestedWindowPass 推进，禁止同步排栈再次启动结算。
            if (core.StackEngine.IsResolving || core.StackEngine.CurrentPriorityHolder != player) return false;

            // Pass 可能触发结算，结算含异步原子效果（await UI）。
            // 本入口返回校验结果，结算在后台推进（StackEngine.IsResolving 阻止主循环重入）。
            ForgetSafeAsync(core.StackEngine.PassPriority(player), "PassPriority 优先权让过", core).Forget();
            return true;
        }

        /// <summary>
        /// fire-and-forget 安全包装（2026-11-05 收口）：栈/响应窗结算泵后台推进的异常不再被
        /// UniTask.Forget 静默吞（否则以 UnobservedTaskException 形态漏出、对局日志无因可查）——
        /// 捕获后 TideLog.Error（带栈顶卡名/效果名定位来源）并继续。不改变结算顺序与控制流：
        /// 异步链在 catch 处截断，与裸 Forget 同语义，只是多一条错误日志。
        /// </summary>
        internal static async Cysharp.Threading.Tasks.UniTask ForgetSafeAsync(
            Cysharp.Threading.Tasks.UniTask task, string scope, GameCore core)
        {
            try { await task; }
            catch (Exception ex)
            {
                TideLog.Error($"[结算] {scope} 后台链异常（{DescribeStackTop(core)}）：{ex}");
            }
        }

        /// <summary>异常定位用：栈顶条目的卡名/效果名快照（栈空=标注空栈）。</summary>
        private static string DescribeStackTop(GameCore core)
        {
            var top = core?.StackEngine?.GetStackContents()?.LastOrDefault(e => e != null);
            if (top == null) return "栈空";
            var cardName = (top.Source as IHasName)?.CardName ?? (top.CastCard as IHasName)?.CardName;
            var effName = top.Definition?.DisplayName ?? top.Definition?.Id;
            return $"卡[{cardName ?? top.Source?.ToString() ?? "?"}] 效果[{effName ?? "?"}]";
        }

    }
}
