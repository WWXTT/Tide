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
    /// 战斗编舞器·任务② 捕获段：订阅引擎战斗事件，在攻击宣言时 hold 参战双方、缓冲伤害事件，
    /// 栈清空后装配演出计划开演（AssembleAndPerform 住 .Plan）。含回放驱动口（ReplayDriven /
    /// PerformCapturedNow / CaptureShot）与捕获清理 ClearCapture。类总览见 CombatChoreographer.cs。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ======================================== 任务②：战斗事件捕获 → 演出 ========================================

        private void OnAttackDeclared(AttackDeclarationEvent e)
        {
            ClearCapture(); // 上一捕获收尾（已交接开演的捕获属常态——并行演出，见 ClearCapture 释放守卫）
            _capturing = true;
            _captureSerial++;
            _attackerEntity = e.Attacker;
            _targetEntity = e.Target;
            _attackerId = IdOf(e.Attacker);
            _targetId = IdOf(e.Target);
            _heroAttacker = _attackerId == 0;
            _heroTarget = _targetId == 0;
            _declaredTargetId = _targetId; // 宣言期原目标：贴片主体（守卫改写 _targetId 不覆盖此值）
            var self = _selfPlayer?.Invoke();
            _attackingIsSelf = self != null && ReferenceEquals(e.AttackingPlayer, self);

            // 宣言即 hold：先于一切战斗状态变化（横置/伤害/死亡）锁定对账写入
            if (!_heroAttacker) _field.HoldUnit(_attackerId);
            if (!_heroTarget) _field.HoldUnit(_targetId);
            // 数值节拍（2026-10-15 定案）：攻击结算同帧改血——展示等命中时刻。宣言即冻结
            // 全部单位头顶数值（溅射/第三方受害同批伤害一起盖住），命中/反击节拍逐个释放，
            // 演出收尾与取消路径全量兜底（ClearCapture/finally）
            _field.HoldAllUnitStats();

            // 攻击目标箭头（2026-10-15 用户定案：攻击=红）：宣言即显（含对手/AI 攻击——此前只有
            // 我方选择期有箭头，对手攻击全盲）；守卫拦截时红箭仍指宣言期意图目标、另补蓝箭（2026-12-15 用户定案）；
            // 演出走位期 TrackArrowsAsync 逐帧跟踪、命中节拍渐隐
            if (CombatPosOf(_attackerId, _heroAttacker, _attackingIsSelf ? 0 : 1, out var declFrom)
                && CombatPosOf(_targetId, _heroTarget, _attackingIsSelf ? 1 : 0, out var declTo))
                _arrow.Show(declFrom, declTo, BattleAttackArrow.AttackSkin);
            else
                Debug.Log("[CombatChoreo] 宣言箭头未放置：参战方位姿缺失（wrapper/视图格均无）——对手回合箭头投诉取证用");
            // 战斗注视（2026-10-15 头跟随）：攻守双方对视——攻击者看攻击对象（守卫拦截时
            // _targetId 已改写为拦截者，供应器动态解析即自动转看拦截者）；守方看攻击者
            if (!_heroAttacker) SetGaze(_attackerId, () => CombatGazeOf(true));
            if (!_heroTarget) SetGaze(_targetId, () => CombatGazeOf(false));
            ShowReticleAtTarget(); // 瞄准贴片钉在受击者脚下（含对手/AI 攻击）——守卫拦截不转移（守卫者飞抵原目标格附近）
            Debug.Log($"[CombatChoreo] 攻击宣言捕获：{NameOf(e.Attacker)} → {NameOf(e.Target)}"
                      + $"（{(_attackingIsSelf ? "我方" : "对方")}发起，hold 位姿对账）");
        }

        /// <summary>守卫拦截事件：记原目标格（首次拦截时）、把目标改写为守卫者、补蓝箭；红箭头保持
        /// 宣言期意图目标不转移（2026-12-15 用户定案：箭头指向=意图表现，守卫不改攻击者箭头）。</summary>
        private void OnBlockDeclared(BlockDeclarationEvent e)
        {
            if (!_capturing)
            {
                // 取证（2026-10-21 教学一考验守卫表现）：守卫拦截到达时攻击捕获已不在（被后续宣言
                // ClearCapture 洗掉或已开演交接）——本次拦截无挡枪演出，逻辑照常结算。出现即节奏失序。
                Debug.LogWarning("[CombatChoreo] 守卫拦截到达时无在途攻击捕获——本次拦截无挡枪演出（捕获被洗/已交接）");
                return;
            }
            // 原目标格速记（改写前取，仅首次拦截记录——多次拦截共用最初目标做挡位参照）：
            // 角色目标=防守方角色格
            if (!_blocked)
            {
                int defOwner = _attackingIsSelf ? 1 : 0;
                _originalTargetCell = _heroTarget
                    ? BoardLayout.CharacterCell(defOwner)
                    : CellOf(_targetId);
                _blocked = true;
            }
            RetargetToBlocker(e.Blocker);

            // 守卫拦截双箭：蓝=守卫者→攻击者；红箭头保持宣言期意图目标（不改成守卫者）
            if (CombatPosOf(_attackerId, _heroAttacker, _attackingIsSelf ? 0 : 1, out var gFrom)
                && CombatPosOf(_targetId, _heroTarget, _attackingIsSelf ? 1 : 0, out var gTo))
            {
                if (CombatPosOf(_declaredTargetId, _declaredTargetId == 0, _attackingIsSelf ? 1 : 0, out var intentTo))
                    _arrow.Show(gFrom, intentTo, BattleAttackArrow.AttackSkin);
                _guardArrow.Show(gTo, gFrom, BattleAttackArrow.GuardSkin);
            }
            Debug.Log($"[CombatChoreo] 守卫拦截：目标改写为 {NameOf(e.Blocker)}"
                      + $"（挡位=赴原目标({_originalTargetCell?.x},{_originalTargetCell?.z})格；红箭保持原意图目标）");
        }

        /// <summary>守卫拦截：目标改写为守卫者（hold/战斗注视随之换人）——原目标（含前序拦截者）解除
        /// hold 与对视，拦截者上场即 hold 并与攻击者对视。</summary>
        private void RetargetToBlocker(Entity blocker)
        {
            if (!_heroTarget)
            {
                _field.ReleaseUnit(_targetId);
                _field.ClearCombatGaze(_targetId); // 原目标（含前序拦截者）解除对视回待机
                _gazePinned.Remove(_targetId);
            }
            _targetEntity = blocker;
            _targetId = IdOf(blocker);
            _heroTarget = _targetId == 0;
            if (!_heroTarget)
            {
                _field.HoldUnit(_targetId);
                SetGaze(_targetId, () => CombatGazeOf(false)); // 拦截者上场即与攻击者对视
            }
        }

        private void OnAttackResolved(AttackResolvedEvent e)
        {
            // 攻击已结算（伤害已发）：此后参战单位离场=SBA 预期死亡——hold 交演出（漩涡吸走），
            // 不再走"响应窗内被移走即释放"的守卫
            if (_capturing && ReferenceEquals(e.Attacker, _attackerEntity)) _resolved = true;
        }

        private void OnCombatDamage(CombatDamageEvent e)
        {
            if (_capturing) _damages.Add(e);
        }

        private void OnCombatCancelled(CombatCancelledEvent e)
        {
            if (!_capturing || !ReferenceEquals(e.Attacker, _attackerEntity)) return;
            Debug.Log("[CombatChoreo] 攻击取消（重检失败）——释放 hold");
            ClearCapture();
        }

        private void OnCardZoneChanged(CardZoneChangeEvent e)
        {
            // 响应窗内参战单位被移走（宣攻尚未结算）：释放其 hold 防幽灵卡位；
            // 结算后（_resolved）的离场是预期死亡，归死亡演出管
            if (!_capturing || _resolved || e.OldZone != Zone.Battlefield) return;
            uint id = IdOf(e.Card);
            if ((!_heroAttacker && id == _attackerId) || (!_heroTarget && id == _targetId))
            {
                _field.ReleaseUnit(id);
                Debug.Log($"[CombatChoreo] 参战单位 {NameOf(e.Card)} 响应窗内离场——释放 hold");
            }
        }

        private void OnTurnStart(TurnStartEvent _)
        {
            CancelTargeting(); // 回合切换：遗留的目标选择失效
        }

        private void OnStackEmpty(StackEmptyEvent _)
        {
            if (!_capturing) return;
            if (ReplayDriven) return; // 回放导演在场（2026-10-19 逆结算步进）：捕获位保留——攻击步开演归它驱动（PerformCapturedNow 消费）
            _capturing = false;
            AssembleAndPerform();
        }

        /// <summary>回放驱动模式（2026-10-19 逆结算步进定案·战斗严格按结算序）：置位=StackEmpty
        /// 不自动开演，战斗演出改由 BattlePlayhead 在回放到攻击步时调 PerformCapturedNow
        /// 驱动（效果步逐个演完、轮到攻击步才播战斗）。未置位=旧行为（栈空即演）。</summary>
        public bool ReplayDriven { get; set; }

        /// <summary>回放驱动口（2026-10-19）：回放到攻击步时由导演调——把已捕获的战斗按演出计划
        /// 开演（占用视觉门，导演随后等 WaitVisualsIdle）。无捕获=空操作。</summary>
        public void PerformCapturedNow(CombatShot expected = null)
        {
            if (!_capturing) return;
            // 2026-12-15 防迟到开演偷走下一场：帧携带捕获代次；当前捕获已换成别的攻击时，
            // 这个迟到的旧帧开演请求必须空转（否则新攻击的守卫事件会落在 capture=false 上）。
            if (expected != null && expected.CaptureSerial != _captureSerial) return;
            _capturing = false;
            AssembleAndPerform();
        }

        /// <summary>战斗演出数据捕获（2026-11-11 演出统一 S2·方案 §2.2 CombatShot）：攻击步出栈时
        /// LocalFilmSource 调——把当前捕获态（攻击者/目标/伤害缓冲）转成可录制数据挂帧；不消费捕获
        /// （开演仍归 PerformCapturedNow）。无捕获返回 null；守卫拦截下 Target 已被改写为守卫者
        /// ——Blocker/Original 格/Lethal（2026-11-13 阶段3）随 shot 携带，回放据此还原守卫赴挡与致死特写。
        /// AttackerTint（2026-12-13）= 攻击者来源卡费用主色：回放持握攻击（弓/法杖）的法杖元素按它认——
        /// 回放期没有引擎实体可查，必须在捕获时取好带进剧本。</summary>
        public CombatShot CaptureShot(Func<Player, int> seatOf)
        {
            if (!_capturing) return null;
            var shot = new CombatShot
            {
                Attacker = FxRef.Of(_attackerEntity, seatOf),
                Target = FxRef.Of(_targetEntity, seatOf),
                AttackerTint = (int)BattleFieldView.DominantCostMana(_attackerEntity),
                CaptureSerial = _captureSerial,
            };
            // 目标格（回放飞行参照）：角色目标=防守方角色格；单位目标=当前视图格
            if (_heroTarget)
            {
                var hc = BoardLayout.CharacterCell(_attackingIsSelf ? 1 : 0);
                shot.TargetX = hc.x;
                shot.TargetZ = hc.z;
            }
            else
            {
                var cell = CellOf(_targetId);
                if (cell.HasValue) { shot.TargetX = cell.Value.x; shot.TargetZ = cell.Value.z; }
            }
            AppendShotHits(shot, seatOf);
            AppendShotGuardPayload(shot);
            return shot;
        }

        /// <summary>命中缓冲：攻击者的笔=主击；其余（守方反击/溅射第三方）标 IsCounter；
        /// Lethal（2026-11-13 阶段3·L3-4）：捕获时按受击者剩余生命判定（出栈时伤害已落定）。</summary>
        private void AppendShotHits(CombatShot shot, Func<Player, int> seatOf)
        {
            foreach (var d in _damages)
                shot.Hits.Add(new CombatHit
                {
                    Target = FxRef.Of(d.Defender, seatOf),
                    Amount = d.Damage,
                    IsCounter = !ReferenceEquals(d.Attacker, _attackerEntity),
                    Lethal = d.Defender != null && d.Defender.GetLife() <= 0,
                });
        }

        /// <summary>守卫拦截载荷（2026-11-13 阶段3·L3-1）：Target 已改写为拦截者（=Blocker 同人），
        /// Original 格=最初目标格——回放按「守卫赴挡：原目标格向攻击侧偏移挡位→战后归位」还原。</summary>
        private void AppendShotGuardPayload(CombatShot shot)
        {
            if (!(_blocked && _originalTargetCell.HasValue)) return;
            shot.Blocker = shot.Target;
            shot.OriginalX = _originalTargetCell.Value.x;
            shot.OriginalZ = _originalTargetCell.Value.z;
        }

        private void ClearCapture()
        {
            ClearGazePins(); // 战斗注视全清（取消/Dispose/新宣言防漏）
            _field.ReleaseAllHeldStats(); // 数值节拍兜底：取消路径（攻击未演出）放行冻结（OnAttackDeclared 随后重冻）
            _arrowLive = false;
            _arrow.Hide();
            _guardArrow.Hide();
            HideReticle(); // 取消/Dispose/新宣言吞并：贴片撤（新宣言随后 OnAttackDeclared 重钉）
            // hold 释放守卫（2026-10-18 并行演出修复）：仅捕获未交接（_capturing——取消/新宣言吞并
            // 尚未开演的捕获）时释放；栈空交接后（_capturing=false）hold 归在途演出的 finally 管，
            // 此处释放会偷走第二场的持有 → 其死亡目标被 RemoveStale 提前销毁（模型命中前消失）
            if (_capturing)
            {
                if (!_heroAttacker && _attackerId != 0) _field.ReleaseUnit(_attackerId);
                if (!_heroTarget && _targetId != 0) _field.ReleaseUnit(_targetId);
            }
            _capturing = false;
            _resolved = false;
            _blocked = false;
            _originalTargetCell = null;
            _attackerEntity = _targetEntity = null;
            _attackerId = _targetId = 0;
            _declaredTargetId = 0;
            _damages.Clear();
        }
    }
}
