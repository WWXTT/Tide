using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 战斗编舞器·演出序列：PerformAsync 按「死亡遮蔽 → 飞行赴位 → 攻击 → 反击 → 收尾」分段
    /// （各段住本文件，共用 CombatStage 在途状态），含幸存者归位、持握攻击弹体段（TailMs /
    /// FireRangedAsync）与连锁冻结门（ChainFrozen / DelayChainAware / WaitChainIdleAsync）。
    /// 类总览见 CombatChoreographer.cs。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        /// <summary>
        /// 一次演出的在途状态（PerformAsync 各段共用）：wrapper/驱动是开演快照——两场演出并行时
        /// 本演出的参战方可能已被另一场的死亡动画（fire-and-forget RetireUnit）销毁，故
        /// AttBody/TgtBody 在段间按需重估降级。
        /// </summary>
        private sealed class CombatStage
        {
            public CombatPlan Plan;
            public int Epoch;                       // 代际：Dispose/新一轮开局后在途演出自弃
            public int TargetOwner;                 // 守方座位（1 − 攻击方座位）
            public Transform AttW, TgtW;            // 参战 wrapper（角色=无 wrapper）
            public IUnitAnimator AttAnim, TgtAnim;  // 参战动作驱动
            public bool AttBody, TgtBody;           // 该侧场上实体在位（并行演出降级后为 false）
            public bool AttHold;                    // 攻击者持握（弓/法杖）：不飞临、原地转向放弹体
            public bool GuardCovered;               // 守卫赴挡已规划且守卫实体在位
            public Vector3 HomePos, BlkHomePos;     // 归位起点：攻击者原位 / 守卫者原位（挡位后归位）
        }

        /// <summary>
        /// 战斗演出序列：开演快照 → ① 死亡遮蔽 → ② 飞行赴位（<see cref="ApproachAsync"/>，守卫拦截局含
        /// <see cref="GuardCoverMoveAsync"/>）→ 对准目标（<see cref="FaceTargetAsync"/>）→ ③ 攻击
        /// （<see cref="StrikeAsync"/>）→ ④ 反击（<see cref="CounterAsync"/>）→ ⑤⑥⑦ 收尾
        /// （<see cref="FinishAsync"/>）。各段返回 false=中止（Dispose/代际失效/参战实体被销毁），提前
        /// return 走同一 finally 收场；异常同样落到 finally（不阻塞对账终态）。
        /// （2026-12-13 结构重排：原 238 行单体按段拆出，各段共用 <see cref="CombatStage"/>，行为零漂移。）
        /// </summary>
        private async UniTaskVoid PerformAsync(CombatPlan plan, int epoch)
        {
            _field.BeginVisual(); // 视觉在途门（2026-10-14 人机节奏）：演出期间人机局 AI 动作等待
            var st = new CombatStage { Plan = plan, Epoch = epoch };
            st.AttBody = !plan.HeroAttacker && _field.TryGetUnitBody(plan.AttackerId, out st.AttW, out st.AttAnim);
            st.TgtBody = !plan.HeroTarget && _field.TryGetUnitBody(plan.TargetId, out st.TgtW, out st.TgtAnim);
            // 持握攻击（弓/法杖，2026-12-09 晚用户定案）：攻击者不飞临目标——原地转向目标、保持持握站立、不出招，
            // 攻击内容 = 弹体飞向目标 + 命中件（③ 的 FireRangedAsync）。近战照旧：飞到接近格再打。
            st.AttHold = st.AttAnim != null && st.AttAnim.HoldsWhenAttacking;
            // 宣言期箭头交接：走位/挡位移动中逐帧跟踪（红=攻击→目标，蓝=守卫→攻击者）
            _arrowLive = true;
            TrackArrowsAsync(plan, st.AttW, st.TgtW, epoch).Forget();
            if (!st.AttBody && !st.TgtBody)
                Debug.Log("[CombatChoreo] 演出跳过：参战双方均无场上的单位实体（或已被回收）");
            try
            {
                st.TargetOwner = 1 - plan.AttackerOwner;
                st.HomePos = st.AttBody ? st.AttW.position : Vector3.zero;
                st.BlkHomePos = st.TgtBody ? st.TgtW.position : Vector3.zero; // 守卫者原位（挡位后归位）

                // ① 死亡遮蔽：引擎同步结算完才轮到演出——死者先"站着"，受击时刻再倒地碎裂
                if (plan.TargetDead && st.TgtBody && st.TgtAnim != null) { st.TgtAnim.Revive(); st.TgtAnim.Play(MonsterAction.Breath); }
                if (plan.AttackerDead && st.AttBody && st.AttAnim != null) { st.AttAnim.Revive(); st.AttAnim.Play(MonsterAction.Breath); }

                if (!await ApproachAsync(st)) return; // ② 飞行赴位（守卫拦截局=双方同飞，守卫先到）
                if (!await FaceTargetAsync(st)) return; // 对准目标（持握=原地转向；近战=闪切面向）
                if (!await StrikeAsync(st)) return; // ③ 攻击：前扑→命中
                if (!await CounterAsync(st)) return; // ④ 反击
                await FinishAsync(st); // ⑤⑥⑦ 死亡退场 / 幸存者归位 / 守卫者归位
            }
            catch (Exception ex)
            {
                Debug.LogError($"[CombatChoreo] 演出异常（不阻塞对账终态）：{ex}");
            }
            finally
            {
                _field.EndVisual(); // 视觉在途门：演出结束（含中止/异常路径）归零
                _field.ReleaseAllHeldStats(); // 数值节拍兜底：未逐个释放的冻结全量放行（单位终值滚动/角色柱直落）
                _arrowLive = false; // 箭头兜底收（正常路径命中已渐隐；中止路径即时藏）
                _arrow.Hide();
                _guardArrow.Hide();
                HideReticleIfSubject(plan.ReticleSubjectId); // 演出收场撤贴片——按宣言期主体对账（守卫不改写），并行演出不代拆
                if (!plan.HeroAttacker) _field.ClearCombatGaze(plan.AttackerId); // 注视兜底清（正常路径⑥⑦已清）
                if (!plan.HeroTarget) _field.ClearCombatGaze(plan.TargetId);
                if (!plan.HeroAttacker) _field.ReleaseUnit(plan.AttackerId);
                if (!plan.HeroTarget) _field.ReleaseUnit(plan.TargetId);
                _requestRefresh?.Invoke(); // 对账钉死终态
            }
        }

        /// <summary>② 飞行赴位（2026-10-21 定案：走动退役，移动方式唯一=快速飞行）：攻击者直线飞到
        /// 接近格（sin 半弧拔起-掠行-落定，不迈步保持呼吸）；守卫拦截局走 <see cref="GuardCoverMoveAsync"/>
        /// （守卫与攻击者同帧飞行、守卫高速先到、攻击者慢速后到）。持握攻击（弓/法杖）的攻击者不飞——<see cref="CombatStage.AttHold"/>。
        /// 飞完重估参战者存活。返回 false=中止（Dispose/代际失效/参战实体被销毁），调用方应放弃后续步骤。</summary>
        private async UniTask<bool> ApproachAsync(CombatStage st)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            // 攻击者终点：接近格格心（路径空=原地——已相邻）
            Vector3? attEnd = plan.Path != null && plan.Path.Count > 0
                ? (Vector3?)ToWorldAnchor(plan.Path[plan.Path.Count - 1]) // 战斗站位=接近格格心
                : null; // 原地（已相邻/路径空）
            st.GuardCovered = plan.Blocked && st.TgtBody && (plan.GuardVictimCell ?? GuardVictimCellOrDefault(plan)).HasValue;
            if (st.GuardCovered)
            {
                if (!await GuardCoverMoveAsync(st, attEnd)) return false;
            }
            else if (st.AttBody && attEnd.HasValue && !st.AttHold)
            {
                if (!await FlyAttackerAsync(st, attEnd.Value)) return false;
            }

            // 参战者存活重估（2026-10-17 并行演出共享单位修复）：AttBody/TgtBody 是开演快照——两场演出
            // 并行时，本演出的目标可能已被另一场的死亡动画（fire-and-forget RetireUnit）销毁 wrapper
            // ——假空即降级：跳过该侧表现（受击/反击/朝向），本方照常收尾
            st.AttBody = st.AttBody && attW != null;
            st.TgtBody = st.TgtBody && tgtW != null;
            return true;
        }

        /// <summary>攻击者飞向接近格（持握攻击不飞）。返回 false=飞行中止（Dispose/销毁），调用方放弃后续步骤。</summary>
        private async UniTask<bool> FlyAttackerAsync(CombatStage st, Vector3 to)
        {
            if (await FlyAsync(st.AttW, to, st.Epoch, modelYaw: BattleFieldView.FacingYawOf(st.Plan.AttackerOwner)))
                return true;
            Debug.Log($"[CombatChoreo] 演出中止@攻击者飞行：{st.Plan.Summary}");
            return false;
        }

        /// <summary>守卫赴挡段（2026-12-15 用户定案：取消瞬移，守卫与攻击者都快速飞向被攻击目标附近，
        /// 守卫先到、攻击者慢一点）：守卫从原位飞到挡位点，攻击者按既定接近格路径同帧起飞但更慢；守卫
        /// 到位先起防御片段（<see cref="IUnitAnimator.Play"/>(Guard)），攻击者至少晚 GuardCoverReadySeconds
        /// 到达，命中落在防御保持段。返回 false=中止，调用方放弃后续步骤。</summary>
        private async UniTask<bool> GuardCoverMoveAsync(CombatStage st, Vector3? attEnd)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            if (tgtW == null) return true; // 守卫目标已不在视图：无挡位演出可做
            Vector3 guardHome = tgtW.position;
            Vector3 attackerNow = attW != null ? attW.position : HeroPosOf(plan.AttackerOwner);
            var victim = plan.GuardVictimCell ?? GuardVictimCellOrDefault(plan)
                ?? CellOf(plan.TargetId) ?? BoardLayout.CharacterCell(1 - plan.AttackerOwner);
            Vector3 blkPoint = GuardCoverPoint(victim, attEnd ?? attackerNow);
            float guardDur = Mathf.Max(FlatDistance(guardHome, blkPoint) / GuardFlySpeed, 0.10f);
            bool moveAttacker = attEnd.HasValue && attW != null && !st.AttHold;
            float attackerDur = guardDur + GuardCoverReadySeconds;
            if (moveAttacker)
                attackerDur = Mathf.Max(FlatDistance(attW.position, attEnd.Value) / GuardAttackerSlowSpeed, attackerDur);

            st.TgtAnim?.Revive();
            st.TgtAnim?.Play(MonsterAction.Breath);
            // 两侧同帧起飞：守卫高速先到；攻击者显式时长=至少比守卫晚 GuardCoverReadySeconds
            var guardTask = FlyAsync(tgtW, blkPoint, st.Epoch,
                BattleFieldView.FacingYawOf(st.TargetOwner), guardDur);
            Cysharp.Threading.Tasks.UniTask<bool> attTask = default;
            if (moveAttacker)
                attTask = FlyAsync(attW, attEnd.Value, st.Epoch,
                    BattleFieldView.FacingYawOf(plan.AttackerOwner), attackerDur);

            if (!await guardTask)
            {
                Debug.Log($"[CombatChoreo] 演出中止@守卫赴挡：{plan.Summary}");
                return false;
            }
            st.TgtAnim?.Play(MonsterAction.Guard); // 守卫到位即起防御：抬手约 0.6s，攻击者至少晚 0.65s 到
            if (moveAttacker)
            {
                if (!await attTask)
                {
                    Debug.Log($"[CombatChoreo] 演出中止@攻击者赴挡：{plan.Summary}");
                    return false;
                }
            }
            else
            {
                // 攻击者已相邻/持握不出招：仍需等守卫防御抬手，命中不能抢在 Guard 之前
                await DelayChainAware(Mathf.RoundToInt(GuardCoverReadySeconds * 1000f));
            }
            if (Stopped(st.Epoch, attW, tgtW))
            {
                Debug.Log($"[CombatChoreo] 演出中止@挡位就位（disposed={_disposed} epochEq={st.Epoch == _epoch} attNull={attW == null} tgtNull={tgtW == null}）：{plan.Summary}");
                return false;
            }
            Face2D(tgtW, attW != null ? attW.position : HeroPosOf(plan.AttackerOwner),
                BattleFieldView.FacingYawOf(st.TargetOwner)); // 守卫者转面攻击者（挡位迎敌）
            return true;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        /// <summary>攻击者对准目标：持握=原地匀速转向（不闪切）；近战=闪切面向。目标单位已不在视图时
        /// 面向其角色立柱位。返回 false=转向中止（Dispose/销毁），调用方放弃后续步骤。</summary>
        private async UniTask<bool> FaceTargetAsync(CombatStage st)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            Vector3 tgtPos = st.TgtBody ? tgtW.position : HeroPosOf(st.TargetOwner);
            if (st.AttBody && attW != null)
            {
                if (st.AttHold)
                {
                    // 持握攻击：模型转向目标（匀速转过去，不闪切），站着打——转向中止（Dispose/销毁）同飞行中止处理
                    if (!await TurnAsync(attW, tgtPos, BattleFieldView.FacingYawOf(plan.AttackerOwner), st.Epoch))
                    {
                        Debug.Log($"[CombatChoreo] 演出中止@攻击者转向：{plan.Summary}");
                        return false;
                    }
                }
                else Face2D(attW, tgtPos, BattleFieldView.FacingYawOf(plan.AttackerOwner));
            }
            return true;
        }

        /// <summary>③ 攻击：前扑→命中（目标受击/角色立柱脉动/溅射第三方原地受击），再等攻击节拍尾。
        /// 返回 false=中止（Dispose/代际失效/参战实体被销毁），调用方应放弃后续步骤。</summary>
        private async UniTask<bool> StrikeAsync(CombatStage st)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            st.AttAnim?.Play(MonsterAction.Attack); // 持握（弓/法杖）不出招：保持站姿，攻击内容 = 下面的弹体
            int impactMs = BattleFieldView.ImpactDelayMsOf(st.AttAnim); // 出招片段的接触帧提前量；持握攻击放出弹体时换成飞行时长
            bool ranged = false;
            if (st.AttHold && st.AttBody && attW != null && (st.TgtBody || plan.HeroTarget))
            {
                // 持握攻击（2026-12-13）：弹体飞到即命中。目标单位已不在视图又不是角色目标 = 不放
                //（目标提前消失时该侧表现跳过，不回落立柱——见下方受击段同口径注释）
                var shot = await FireRangedAsync(st.AttAnim, plan.AttackerTint, plan.AttackerId,
                    unitTarget: st.TgtBody, tgtW, plan.TargetId, st.TargetOwner);
                ranged = shot.fired;
                impactMs = shot.impactMs;
            }
            if (!ranged)
                await DelayChainAware(impactMs); // 连锁冻结感知节拍（2026-10-17；近战与弹体放不出来的持握攻击都走这里）
            _arrowLive = false; // 命中节拍：目标箭头使命达成，跟踪器收尾渐隐
            if (Stopped(st.Epoch, attW, tgtW))
            {
                Debug.Log($"[CombatChoreo] 演出中止@命中节拍（disposed={_disposed} epochEq={st.Epoch == _epoch} attNull={attW == null} tgtNull={tgtW == null}）：{plan.Summary}");
                return false;
            }
            st.AttBody = st.AttBody && attW != null; // 节拍中途同样可能被并行演出销毁——再重估
            st.TgtBody = st.TgtBody && tgtW != null;
            // 受击定向（2026-12-13 用户定案）：按攻击者相对受击者的方位选受击片段——来向点 = 攻击者位（角色攻击=
            // 其立柱位；攻击者实体被并行演出销毁时同样回落立柱位，方向仍在攻击者那一侧）。倒地随即按同一来向选片段
            Vector3 hitFrom = st.AttBody && attW != null ? attW.position : HeroPosOf(plan.AttackerOwner);
            if (st.TgtBody && tgtW != null) st.TgtAnim?.PlayHitFrom(hitFrom);
            else if (plan.HeroTarget) _field.HeroImpactPulseAsync(st.TargetOwner).Forget();
            // 单位目标 wrapper 缺失（并行演出降级，见上）＝跳过该侧表现——不回落角色立柱
            // 脉冲（2026-10-18 修：被攻击单位提前消失时角色立柱会莫名"受击"一次）
            foreach (var id in plan.SplashIds)
            {
                if (_field.TryGetUnitBody(id, out _, out var fa)) fa?.PlayHitFrom(hitFrom);
                _field.ReleaseUnitStats(id); // 数值节拍：溅射方伤害随主命中落地
            }
            _field.ReleaseUnitStats(plan.TargetId); // 数值节拍：目标伤害此刻滚动显示
            _field.ReleaseAllHeroStats(); // 数值节拍（2026-10-20）：角色方伤害随主命中落地——角色目标与立柱脉冲同拍，溅射波及角色同拍覆盖；未冻结=幂等无操作
            await DelayChainAware(TailMs(impactMs, ranged)); // 连锁冻结感知节拍（2026-10-17）
            if (Stopped(st.Epoch, attW, tgtW))
            {
                Debug.Log($"[CombatChoreo] 演出中止@攻击节拍尾：{plan.Summary}");
                return false;
            }
            return true;
        }

        /// <summary>④ 反击（以实际反击伤害事件为准——守方横置则无）。2026-10-17 双向同时定案：
        /// 守方被打死也照播反击（临死反击）——旧 !TargetDead 条件是顺序结算口径残留，
        /// 它把攻击者的掉血冻到归位后兜底放行（"走回去才扣血"观感）。
        /// 返回 false=中止（Dispose/代际失效/参战实体被销毁），调用方应放弃后续步骤。</summary>
        private async UniTask<bool> CounterAsync(CombatStage st)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            if (!(plan.Counter && st.AttBody && st.TgtBody && attW != null && tgtW != null)) return true;

            // 持握反击（弓/法杖守方，2026-12-13）：同攻击方的持握攻击——原地匀速转向攻击者（不闪切）、
            // 不出招、放弹体；近战守方照旧闪切转向后出招
            bool counterHold = st.TgtAnim != null && st.TgtAnim.HoldsWhenAttacking;
            if (counterHold)
            {
                if (!await TurnAsync(tgtW, attW.position, BattleFieldView.FacingYawOf(st.TargetOwner), st.Epoch))
                {
                    Debug.Log($"[CombatChoreo] 演出中止@守方转向：{plan.Summary}");
                    return false;
                }
            }
            else Face2D(tgtW, attW.position, BattleFieldView.FacingYawOf(st.TargetOwner));
            st.TgtAnim?.Play(MonsterAction.Attack);
            int counterMs = BattleFieldView.ImpactDelayMsOf(st.TgtAnim);
            bool counterRanged = false;
            if (counterHold)
            {
                var shot = await FireRangedAsync(st.TgtAnim, plan.TargetTint, plan.TargetId,
                    unitTarget: true, attW, plan.AttackerId, plan.AttackerOwner);
                counterRanged = shot.fired;
                counterMs = shot.impactMs;
            }
            if (!counterRanged)
                await DelayChainAware(counterMs); // 连锁冻结感知节拍（2026-10-17）
            if (Stopped(st.Epoch, attW, tgtW))
            {
                Debug.Log($"[CombatChoreo] 演出中止@反击节拍：{plan.Summary}");
                return false;
            }
            // 受击定向：反击的来向点 = 守方位（守方是角色=其立柱位）
            st.AttAnim?.PlayHitFrom(st.TgtBody && tgtW != null ? tgtW.position : HeroPosOf(st.TargetOwner));
            _field.ReleaseUnitStats(plan.AttackerId); // 数值节拍：反击伤害此刻滚动显示
            await DelayChainAware(TailMs(counterMs, counterRanged)); // 连锁冻结感知节拍（2026-10-17）
            if (counterHold && tgtW != null && !plan.TargetDead)
            {
                // 持握反击打完：同⑥攻击方的收尾——朝向恢复对敌默认（wrapper 恒零）
                st.TgtAnim?.Play(MonsterAction.Breath);
                tgtW.rotation = Quaternion.identity;
            }
            return true;
        }

        /// <summary>⑤⑥⑦ 收尾段并行（2026-10-17 用户定案：表现者不是同一个单位就不排队——归位飞行
        /// 互不等待；同一单位的互斥由条件天然保证（死者不归位））。
        /// ⑤ 死亡=可忽略表演（同晚定案：纯装饰不占门不等待——逻辑早已入除外区〔2026-12-25 墓地移除〕，退场动画期间后续动作/
        /// 除外区相关效果照常；fire-and-forget 与一切并行）。
        /// ⑥ 幸存者飞行归位（2026-10-21 移动唯一=飞行；2026-10-15 晚裁定：横置不再停呼吸，归位恒播
        /// 呼吸，可行动性只看脚下光波）；回程解除对视（攻击已结束）。
        /// ⑦ 守卫者归位（挡位演出收尾）：幸存守卫者飞行返回自格（双飞赴挡的对称回收；横置不停
        /// 呼吸，同⑥）；回程同解除对视。</summary>
        private async UniTask FinishAsync(CombatStage st)
        {
            var plan = st.Plan;
            Transform attW = st.AttW, tgtW = st.TgtW;
            if (plan.TargetDead && st.TgtBody)
                _field.PlayDeathExitAsync(plan.TargetId, st.TargetOwner).Forget();
            if (plan.AttackerDead && st.AttBody)
                _field.PlayDeathExitAsync(plan.AttackerId, plan.AttackerOwner).Forget();

            var tails = new List<UniTask>();

            if (st.AttBody && !plan.AttackerDead && attW != null)
            {
                _field.ClearCombatGaze(plan.AttackerId);
                if (st.AttHold)
                {
                    // 原地攻击的没有归位飞行：收尾只把朝向恢复成对敌默认（同 ReturnAsync 末尾那句；wrapper 恒零）
                    st.AttAnim?.Play(MonsterAction.Breath);
                    attW.rotation = Quaternion.identity;
                }
                else tails.Add(ReturnAsync(attW, st.AttAnim, st.HomePos, st.Epoch,
                    BattleFieldView.FacingYawOf(plan.AttackerOwner), "攻击者归位", plan.Summary));
            }

            if (st.GuardCovered && st.TgtBody && !plan.TargetDead && tgtW != null)
            {
                _field.ClearCombatGaze(plan.TargetId);
                tails.Add(ReturnAsync(tgtW, st.TgtAnim, st.BlkHomePos, st.Epoch,
                    BattleFieldView.FacingYawOf(st.TargetOwner), "守卫者归位", plan.Summary));
            }
            if (tails.Count > 0)
                await UniTask.WhenAll(tails);
            Debug.Log($"[CombatChoreo] 战斗演出完成：{plan.Summary}");
        }

        /// <summary>演出中止判定：Dispose/代际失效 或 参战实体已被外部销毁（拆屏）。</summary>
        private bool Stopped(int epoch, Transform a, Transform b)
            => _disposed || epoch != _epoch || (a == null && b == null);

        /// <summary>幸存者飞行归位尾段（2026-10-17 收尾并行化拆出·2026-10-21 飞行改版）：直线
        /// 飞回原格→呼吸待机→wrapper 恒零。中止（Dispose/销毁）只放弃本段——并行收尾互不
        /// 牵连，finally 兜底统一收场。</summary>
        private async UniTask ReturnAsync(Transform wrapper, IUnitAnimator anim,
            Vector3 home, int epoch, float yaw, string label, string summary)
        {
            if (!await FlyAsync(wrapper, home, epoch, yaw))
            {
                Debug.Log($"[CombatChoreo] 演出中止@{label}：{summary}");
                return;
            }
            anim?.Play(MonsterAction.Breath);
            if (wrapper != null)
                wrapper.rotation = Quaternion.identity; // wrapper 恒零（2026-10-15 横置侧倾退役）
        }

        // ---- 持握攻击（弓/法杖，2026-12-13 接线）：弹体段与节拍 ----

        /// <summary>攻击节拍的命中后缓冲 = 整拍 AttackBeatMs 减去命中前已用的时间；持握攻击弹体飞得久
        ///（命中节拍接近/超过整拍）时只保底 RangedTailFloorMs——受击/数值露面不被下一段直接盖掉。
        /// 回放同口径（BattleFieldView.PlaybackFx.PlayCombatShotAsync）。</summary>
        private static int TailMs(int impactMs, bool ranged)
            => ranged ? Mathf.Max(AttackBeatMs - impactMs, RangedTailFloorMs) : AttackBeatMs - impactMs;

        /// <summary>持握攻击的弹体段：攻击者胸口前放弹体（BattleRangedAttackFx——弹药按武器种类 + 模型名 + tint 认）
        /// → 匀速飞到目标 → 弹体销毁、目标脚下播命中件；返回 (fired, 命中节拍毫秒 = 飞行时长)，调用方拿到返回
        /// 即结算受击/立柱脉冲/数值。随 Time.timeScale、连锁窗口期停帧（同 DelayChainAware）。
        /// 落点取不到（目标单位已不在视图且不是角色目标）= (false, 驱动自报提前量)——调用方走原定时命中，不回落到
        /// 角色立柱（2026-10-18 口径：单位目标提前消失时立柱不该莫名受击）。缺件/异常：弹体回落 BattleEffectFx 的
        /// MagicOrb、命中件回落 Impact（染 tint 色），节拍照按弹道算——命中节点绝不丢。</summary>
        private async UniTask<(bool fired, int impactMs)> FireRangedAsync(IUnitAnimator anim, ManaType tint,
            uint attackerId, bool unitTarget, Transform tgtW, uint targetId, int targetOwner)
        {
            int fallbackMs = BattleFieldView.ImpactDelayMsOf(anim);
            // ground/anchor 先置零再传 out：下面的 && 短路时（tgtW 已销）不会被赋值，而编译器的定值分析不认 bool 中间量
            Vector3 ground = Vector3.zero, anchor = Vector3.zero, chest;
            bool hasTarget = unitTarget
                ? tgtW != null && _field.TryGetCombatImpactPoint(targetId, false, targetOwner, out ground, out anchor)
                : _field.TryGetCombatImpactPoint(0, true, targetOwner, out ground, out anchor);
            if (!hasTarget || !_field.TryGetUnitLookPoint(attackerId, out chest)) return (false, fallbackMs);
            BattleRangedAttackFx.Aim(chest, anchor, out Vector3 from, out Vector3 to);
            var ammo = BattleRangedAttackFx.AmmoOf(anim, tint);
            bool fired = false;
            try { fired = await BattleRangedAttackFx.TryFireAsync(ammo, from, to, true, () => ChainFrozen); }
            catch (Exception ex) { Debug.LogWarning($"[CombatChoreo] 持握攻击弹体异常（回落 MagicOrb）：{ex.Message}"); }
            var color = BattleCastArrival.ManaColor(tint);
            if (!fired) await BattleEffectFx.PlayOrbAsync(from, to, color); // 缺件=立即返回直落爆点
            if (!BattleRangedAttackFx.TryPlayHit(ammo, ground)) BattleEffectFx.PlayImpact(to, color);
            return (true, Mathf.RoundToInt(BattleRangedAttackFx.FlightSeconds(ammo, from, to) * 1000f));
        }

        // ---- 连锁冻结门（2026-10-17 用户定案：连锁期间动画表现全部冻结，结算时恢复） ----
        // 连锁期间=响应窗口开着（StackEngine.WaitingForPlayer——等玩家/AI 决定守卫与响应）；
        // 窗口关闭进入结算/栈空=恢复。演出在窗口期停帧（走位不动、节拍不计时），
        // 防连续攻击时在途演出与交互窗口打架（六连击演出被打断不归位的乱象）。

        /// <summary>连锁窗口是否开着（演出冻结中）。</summary>
        private static bool ChainFrozen
            => CardCore.GameCore.Instance != null
               && CardCore.GameCore.Instance.StackEngine != null
               && CardCore.GameCore.Instance.StackEngine.WaitingForPlayer;

        /// <summary>冻结感知等待：连锁窗口期暂停计时（表现冻结），窗口关闭后续走剩余时长。</summary>
        private async UniTask DelayChainAware(int milliseconds)
        {
            float remain = milliseconds / 1000f;
            while (remain > 0f)
            {
                await UniTask.Yield();
                if (ChainFrozen) continue; // 冻结帧不计时（表现层停帧）
                remain -= UnityEngine.Time.deltaTime;
            }
        }

        /// <summary>连锁窗口期停帧等待（走位循环入口挂）：窗口关闭即返回。</summary>
        private async UniTask WaitChainIdleAsync()
        {
            while (ChainFrozen && !_disposed) await UniTask.Yield();
        }
    }
}
