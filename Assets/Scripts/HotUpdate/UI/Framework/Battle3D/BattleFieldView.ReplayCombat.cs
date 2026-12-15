using System;
using System.Collections.Generic;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// BattleFieldView·战斗演出回放（CombatShotPlayer 侧）：攻击者飞临/转向、持握攻击弹体、逐笔命中、守卫飞赴挡位、
    /// 受击退让与 sin 半弧位移——只消费剧本 CombatShot 捕获好的数据，不查引擎。ref 版效果演出（伤害/回复/飞行/值浮字等）
    /// 留在 BattleFieldView.PlaybackFx.cs；单位受击选招 PlayUnitHit 亦在该文件。
    /// </summary>
    public sealed partial class BattleFieldView
    {
        // ======================================== 战斗演出回放（CombatShotPlayer） ========================================

        /// <summary>守卫挡位偏移（镜像 CombatChoreographer.GuardCoverOffset=0.7）：原目标格心向
        /// 攻击侧挪——与被保护者错开身位（L3-1 飞赴挡位落点）。</summary>
        private const float ReplayGuardCoverOffset = 0.7f;

        /// <summary>持握攻击命中后的缓冲下限（毫秒）：弹体飞行吃掉大半节拍时，受击至少露面这么久
        ///（编舞器同值，见 CombatChoreographer.RangedTailFloorMs——改一处须两处一起改）。</summary>
        private const int ReplayRangedTailFloorMs = 140;

        /// <summary>战斗落点（持握攻击弹体的终点与命中件地面点，2026-12-13）：单位 = 场上 wrapper（终点 = 胸口
        /// 注视高，同 ResolveFxTarget 的单位锚）；角色 = 立柱位（终点抬 1.1，同角色锚）。不在视图 = false——
        /// 调用方不回落别处（编舞器的本地实时局用；回放走 ResolveFxTarget 的 EffectTarget）。</summary>
        internal bool TryGetCombatImpactPoint(uint id, bool hero, int owner, out Vector3 ground, out Vector3 anchor)
        {
            ground = anchor = Vector3.zero;
            if (hero)
            {
                if (!_heroes.TryGetValue(owner, out var hv) || hv == null || hv.Root == null) return false;
                ground = hv.Root.position;
                anchor = ground + Vector3.up * 1.1f;
                return true;
            }
            if (!_units.TryGetValue(id, out var v) || v.Wrapper == null) return false;
            ground = v.Wrapper.position;
            anchor = ground + Vector3.up * v.LookHeight;
            return true;
        }

        /// <summary>持握攻击的弹体终点与命中件地面点（回放口径）：目标在视图 = 其命中锚与脚下（角色 = 立柱根）；
        /// 不在视图但剧本带目标格 = 该格格心（终点抬 0.8，同 PlayCombatShotAsync 的 tgtAnchor 回落）；
        /// 都没有 = false——弹体不放，回落定时命中（不回落到别处，免得莫名其妙多挨一发）。</summary>
        private static bool TryGetRangedTarget(EffectTarget et, CombatShot shot, out Vector3 to, out Vector3 ground)
        {
            to = ground = Vector3.zero;
            if (et != null)
            {
                to = et.ImpactAnchor;
                ground = et.Unit != null && et.Unit.Wrapper != null ? et.Unit.Wrapper.position : et.FloatParent.position;
                return true;
            }
            if (shot.TargetX < 0) return false;
            ground = CastingAnchor(shot.TargetX, shot.TargetZ);
            to = ground + Vector3.up * 0.8f;
            return true;
        }

        /// <summary>战斗演出回放（方案 §2.2 CombatShot；2026-11-13 阶段3 精度批）：攻击者飞向目标临格
        ///（sin 半弧）→攻击前扑→目标受击+逐笔伤害浮字（反击笔挂攻击者+受击退让；致死笔加强爆+大字；
        /// 受击按来向选招——主击来自攻击者、反击笔来自原目标，2026-12-13，倒地按同一来向）
        /// →幸存者飞回。持握攻击（弓/法杖，2026-12-09 晚用户定案）的攻击者不飞临、不出招：原地转向目标、
        /// 保持持握站立，攻击内容 = 弹体飞向目标 + 命中件（BattleRangedAttackFx，2026-12-13 接线）——飞到即
        /// 进入逐笔命中，命中节拍 = 飞行时长；打完恢复朝向。守卫飞赴挡位（Blocker+Original 格：现身→挡位→归位）；角色攻击者立柱前扑脉冲
        ///（L3-3）。死亡退场归 Death 指令（PreOps/Ops）。旧剧本缺字段容错（Blocker null/Lethal false/
        /// Original=-1 / AttackerTint=-1 → 退化 v1 行为 / 法杖按秘法弹）。占视觉门。
        /// 2026-12-13 结构重排（行为零漂移）：守卫赴挡=<see cref="TryPrepareGuardCover"/>、持握弹体=
        /// <see cref="FireRangedShotAsync"/>（返回命中提前量，未放弹体=-1）、逐笔命中=
        /// <see cref="PlayShotHits"/>；本方法只留飞行/转向、命中节拍与收尾归位，时序不变。</summary>
        public async UniTask PlayCombatShotAsync(CombatShot shot)
        {
            if (shot?.Attacker == null || shot.Target == null) return;
            var attEt = ResolveFxTarget(shot.Attacker);
            var tgtEt0 = ResolveFxTarget(shot.Target);
            if (tgtEt0 == null && shot.TargetX < 0) return;

            BeginVisual();
            try
            {
                // 守卫赴挡（L3-1）：拦截者飞向原目标格向攻击侧偏移的挡位（Aura 现身件），
                // 战后归位。守卫不在视图/旧剧本无载荷=静默跳过（退化为 v1 目标侧演出）。
                Vector3 guardHome = Vector3.zero, guardCover = Vector3.zero;
                Transform guardWrapper = TryPrepareGuardCover(shot, attEt, out guardHome, out guardCover);
                if (guardWrapper != null)
                {
                    await ArcMoveAsync(guardWrapper, guardWrapper.position, guardCover, 0.2f, 26f); // 2026-12-15：回放同去瞬移，守卫先飞到挡位
                    BattleVfxFx.TryPlaySummon(ManaType.Gray, guardCover + Vector3.up * SparkLift, 1f); // 现身汇聚（缺件静默）
                }
                // 赴挡后重解析目标锚（拦截者已在挡位——飞行临格按新位算）
                var tgtEt = ResolveFxTarget(shot.Target);
                Vector3 tgtAnchor = tgtEt?.ImpactAnchor
                    ?? (shot.TargetX >= 0 ? CastingAnchor(shot.TargetX, shot.TargetZ) + Vector3.up * 0.8f : Vector3.zero);

                var attUnit = attEt?.Unit;
                Transform wrapper = attUnit?.Wrapper;
                Vector3 home = wrapper != null ? wrapper.position : Vector3.zero;
                var attAnim = attUnit != null ? attUnit.Anim : null;
                // 持握攻击（弓/法杖，2026-12-09 晚用户定案，同编舞 CombatChoreographer）：不飞临、不出招——原地转向
                // 目标、保持持握站立，攻击内容 = 下面的弹体 + 命中件（BattleRangedAttackFx）。回放是快进演出：转向直接
                // 对准（不做匀速转）
                bool hold = attAnim != null && attAnim.HoldsWhenAttacking;
                bool turned = false;
                bool moved = false;
                if (wrapper != null && tgtEt != null && tgtEt.Unit != null && !hold)
                {
                    // 飞行段：目标格心向攻击侧回撤一格当临格（近似——回放不寻路）
                    Vector3 dir = home - tgtEt.Unit.Wrapper.position;
                    dir.y = 0f;
                    Vector3 dest = dir.sqrMagnitude > 0.01f
                        ? tgtEt.Unit.Wrapper.position + dir.normalized * 1.1f
                        : tgtEt.Unit.Wrapper.position;
                    await ArcMoveAsync(wrapper, home, dest, 0.9f, 13f);
                    moved = true;
                }
                if (hold && wrapper != null)
                {
                    // 模型转向目标：单位目标取其 wrapper 位置，角色目标取命中锚
                    bool unitTarget = tgtEt != null && tgtEt.Unit != null && tgtEt.Unit.Wrapper != null;
                    FaceWrapper(wrapper, unitTarget ? tgtEt.Unit.Wrapper.position : tgtAnchor, attUnit.ModelYaw);
                    turned = true;
                }
                attAnim?.Play(MonsterAction.Attack);
                if (attUnit == null && shot.Attacker.IsPlayer && shot.Attacker.Seat >= 0)
                    HeroImpactPulseAsync(shot.Attacker.Seat).Forget(); // 英雄攻方立柱前扑脉冲（L3-3）
                // 持握攻击（2026-12-13）：弹体从攻击者胸口前飞向目标，飞到即播命中件并进入逐笔命中——命中节拍 =
                // 飞行时长（不出招，没有接触帧可等）。弹药按攻击者主色认（AttackerTint 捕获时写入；旧剧本/联机剧本
                // 缺 = 灰）；弹体放不出来（落点取不到/弹药 None）回落下面的定时命中，缺件回落旧法术弹体。
                // 回放走墙钟（scaledTime=false），与 ArcMoveAsync 同为 realtime 驱动
                int impactMs = ImpactDelayMsOf(attAnim);
                bool ranged = false;
                if (hold && wrapper != null)
                {
                    int rangedMs = await FireRangedShotAsync(shot, attAnim, tgtEt);
                    if (rangedMs >= 0)
                    {
                        impactMs = rangedMs;
                        ranged = true;
                    }
                }
                if (!ranged)
                    await UniTask.Delay(impactMs); // 攻击起手到命中节拍（驱动自报，同编舞 ImpactDelayMsOf）
                // 逐笔命中：主击挂目标、反击笔挂攻击者（就地浮字+受击拍+退让；致死笔加强爆+大字）
                PlayShotHits(shot, wrapper, tgtAnchor, attEt, tgtEt);
                // 命中后缓冲：整拍仍 520ms（同编舞 AttackBeatMs 尾段）；持握攻击弹体飞得久（impactMs 接近或超过
                // 520）时只保底 ReplayRangedTailFloorMs——受击/浮字露面不被下一拍直接盖掉
                await UniTask.Delay(ranged ? Mathf.Max(520 - impactMs, ReplayRangedTailFloorMs) : 520 - impactMs);
                if (turned && wrapper != null) wrapper.rotation = Quaternion.identity; // 原地攻击的收尾：朝向恢复对敌默认（wrapper 恒零）
                if (moved) await ArcMoveAsync(wrapper, wrapper.position, home, 0.7f, 13f);
                if (guardWrapper != null) // 守卫归位（L3-1 尾段：挡完回原格）
                    await ArcMoveAsync(guardWrapper, guardWrapper.position, guardHome, 0.7f, 13f);
            }
            finally { EndVisual(); }
        }

        /// <summary>守卫赴挡准备（PlayCombatShotAsync 的 L3-1 段；2026-12-15 去瞬移）：计算原目标格向攻击侧
        /// 偏移的挡位并返回拦截者（由调用方 ArcMoveAsync 快速飞过去），随即起防御动作（同编舞守卫赴挡：
        /// <see cref="IUnitAnimator.Play"/>(Guard)；回放是快进演出，抬手段没走完就进逐笔命中，由受击片段
        /// 打断），战后由调用方归位到 guardHome。守卫不在视图/旧剧本无载荷=返回 null（静默跳过，退化为 v1 目标侧演出）。</summary>
        private Transform TryPrepareGuardCover(CombatShot shot, EffectTarget attEt, out Vector3 guardHome, out Vector3 guardCover)
        {
            guardHome = Vector3.zero;
            guardCover = Vector3.zero;
            Transform guardWrapper = null;
            if (shot.Blocker != null && shot.OriginalX >= 0)
            {
                var guardEt = ResolveFxTarget(shot.Blocker);
                var guardUnit = guardEt?.Unit;
                if (guardUnit != null && guardUnit.Wrapper != null && !guardUnit.Dead)
                {
                    Vector3 attackerPos = attEt?.ImpactAnchor
                        ?? (shot.Attacker.IsPlayer && shot.Attacker.Seat >= 0 && _heroes.TryGetValue(shot.Attacker.Seat, out var ahv) && ahv.Root != null
                            ? ahv.Root.position + Vector3.up * 1.1f
                            : Vector3.zero);
                    Vector3 origAnchor = CastingAnchor(shot.OriginalX, shot.OriginalZ);
                    Vector3 dir = attackerPos - origAnchor;
                    dir.y = 0f;
                    Vector3 cover = dir.sqrMagnitude > 0.01f
                        ? origAnchor + dir.normalized * ReplayGuardCoverOffset
                        : origAnchor;
                    guardWrapper = guardUnit.Wrapper;
                    guardHome = guardWrapper.position;
                    guardCover = cover;
                    guardUnit.Anim?.Play(MonsterAction.Guard); // 赴挡即起防御（同编舞守卫赴挡；没挂驱动的单位跳过）
                    Debug.Log($"[PlaybackFx] 守卫飞赴挡位：rid={shot.Blocker.Rid} → ({shot.OriginalX},{shot.OriginalZ}) 偏移 {ReplayGuardCoverOffset}");
                }
            }
            return guardWrapper;
        }

        /// <summary>持握攻击弹体（PlayCombatShotAsync 的持握段；2026-12-13 结构重排抽出，行为零漂移）：弹体
        /// 从攻击者胸口前飞向目标，飞到即播命中件。返回命中提前量（ms=飞行时长）；落点取不到/攻击者不在
        /// 视图 = -1（未放弹体，调用方回落定时命中）。</summary>
        private async UniTask<int> FireRangedShotAsync(CombatShot shot, IUnitAnimator attAnim, EffectTarget tgtEt)
        {
            Vector3 to, ground;
            if (TryGetRangedTarget(tgtEt, shot, out to, out ground)
                && _units.TryGetValue(shot.Attacker.Rid, out var shooter) && shooter.Wrapper != null)
            {
                BattleRangedAttackFx.Aim(shooter.Wrapper.position + Vector3.up * shooter.LookHeight, to,
                    out var fireFrom, out to);
                var tint = shot.AttackerTint >= 0 ? (ManaType)shot.AttackerTint : ManaType.Gray;
                var ammo = BattleRangedAttackFx.AmmoOf(attAnim, tint);
                bool fired = false;
                try { fired = await BattleRangedAttackFx.TryFireAsync(ammo, fireFrom, to, false, null); }
                catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                var color = BattleCastArrival.ManaColor(tint);
                if (!fired) await BattleEffectFx.PlayOrbAsync(fireFrom, to, color); // 缺件=立即返回直落爆点
                if (!BattleRangedAttackFx.TryPlayHit(ammo, ground)) BattleEffectFx.PlayImpact(to, color);
                return Mathf.RoundToInt(BattleRangedAttackFx.FlightSeconds(ammo, fireFrom, to) * 1000f);
            }
            return -1;
        }

        /// <summary>逐笔命中（PlayCombatShotAsync 的命中段；2026-12-13 结构重排抽出，行为零漂移）：主击挂
        /// 目标、反击笔挂攻击者（就地浮字+受击拍+退让）；致死笔加强爆+大字。受击按来向定向：反击笔来自原
        /// 目标、其余来自攻击者；致死笔紧跟着的死亡退场按同一来向选倒地片段。</summary>
        private void PlayShotHits(CombatShot shot, Transform wrapper, Vector3 tgtAnchor, EffectTarget attEt, EffectTarget tgtEt)
        {
            Vector3 hitFrom = wrapper != null ? wrapper.position : tgtAnchor;
            // 受击定向（2026-12-13）：这一笔的来向点——反击笔（守方打回攻击者）来自原目标，其余来自攻击者
            //（单位 = 当前 wrapper 位：近战已飞到临格；角色 = 立柱位）。致死笔紧跟着的死亡退场按同一来向选倒地片段
            Vector3? attackFrom = FxPointOf(attEt), counterFrom = FxPointOf(tgtEt);
            for (int i = 0; i < shot.Hits.Count; i++)
            {
                var hit = shot.Hits[i];
                var hitEt = ResolveFxTarget(hit.Target);
                if (hitEt == null) continue;
                if (hitEt.Unit != null && !hitEt.Unit.DeathExitStarted)
                {
                    PlayUnitHit(hitEt.Unit, hit.IsCounter ? counterFrom : attackFrom);
                    if (hitEt.Unit.Wrapper != null)
                        RecoilAsync(hitEt.Unit.Wrapper, hitFrom).Forget(); // 受击退让（L3-2：反击/溅射第三方同款）
                }
                else if (hitEt.Unit == null)
                    HeroImpactPulseAsync(hitEt.HeroOwner).Forget();
                if (hit.Lethal)
                {
                    // 致死特写（L3-4）：目标处加强爆（Area 大件 1.2s）+大字浮标
                    bool burst = false;
                    try { burst = BattleVfxFx.TryPlayArea(ManaType.Red, hitEt.ImpactAnchor, 1.3f); }
                    catch (Exception ex) { BattleVfxFx.NoteFailure(ex); }
                    FloatTextAsync(hitEt.FloatParent, hitEt.FloatHeight,
                        (hit.IsCounter ? "↩-" : "-") + hit.Amount, StatDownColor, ClashFontSize).Forget();
                    if (!burst)
                        BattleEffectFx.PlayImpact(hitEt.ImpactAnchor, BattleCastArrival.ManaColor(ManaType.Red));
                }
                else
                    FloatTextAsync(hitEt.FloatParent, hitEt.FloatHeight,
                        (hit.IsCounter ? "↩-" : "-") + hit.Amount, StatDownColor).Forget();
            }
        }

        /// <summary>wrapper 转向目标（只转竖轴；朝向归模型层——期望世界朝向减 ModelYaw，同 CombatChoreographer.Face2D：
        /// 模型烘焙前向 = 本地 +Z）。</summary>
        private static void FaceWrapper(Transform wrapper, Vector3 target, float modelYaw)
        {
            Vector3 dir = target - wrapper.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
                wrapper.rotation = Quaternion.Euler(0f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - modelYaw, 0f);
        }

        /// <summary>受击退让（L3-2·反击/溅射走位近似）：受击者沿攻击来向快速被推 0.35 格再弹回
        ///（180ms 往返，fire-and-forget 不占节拍）；wrapper 中途销毁自动中止。</summary>
        private static async UniTaskVoid RecoilAsync(Transform t, Vector3 attackFrom)
        {
            if (t == null) return;
            Vector3 home = t.position;
            Vector3 dir = home - attackFrom;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            Vector3 pushed = home + dir.normalized * 0.35f;
            const float half = 0.09f;
            float t0 = Time.realtimeSinceStartup;
            while (t != null)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / (half * 2f));
                // 去程快回程缓：k<0.5 推出、k>=0.5 弹回
                float bend = k < 0.5f ? k * 2f : (1f - k) * 2f;
                t.position = Vector3.Lerp(home, pushed, bend);
                if (k >= 1f) break;
                await UniTask.Yield();
            }
            if (t != null) t.position = home;
        }

        /// <summary>sin 半弧位移（编舞飞行同数学：拔起-掠行-落定；realtime 驱动——不受 Time.timeScale 影响）。</summary>
        private static async UniTask ArcMoveAsync(Transform t, Vector3 from, Vector3 to, float height, float speed)
        {
            if (t == null) return;
            float dist = Vector3.Distance(from, to);
            float dur = dist <= 0.05f ? 0.05f : dist / speed;
            float t0 = Time.realtimeSinceStartup;
            while (t != null)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - t0) / dur);
                t.position = Vector3.Lerp(from, to, k) + Vector3.up * (height * 4f * k * (1f - k));
                if (k >= 1f) break;
                await UniTask.Yield();
            }
        }
    }
}

