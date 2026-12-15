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
    /// 战斗编舞器·瞄准贴片与目标箭头跟踪：攻击瞄准贴片（只挂攻击）的上盘/撤下，以及演出期
    /// 攻击红箭/守卫蓝箭的逐帧跟踪（TrackArrowsAsync）。类总览见 CombatChoreographer.cs。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ======================================== 攻击瞄准贴片（2026-10-18 晚） ========================================

        /// <summary>瞄准贴片钉到宣言期目标脚下（单位格或防守方角色格；视图格缺失静默跳过）。</summary>
        private void ShowReticleAtTarget()
        {
            if (_heroTarget)
            {
                var hc = BoardLayout.CharacterCell(_attackingIsSelf ? 1 : 0);
                ShowReticleAt(0u, hc.x, hc.z);
            }
            else
            {
                var cell = CellOf(_targetId);
                if (cell.HasValue) ShowReticleAt(_targetId, cell.Value.x, cell.Value.z);
            }
        }

        /// <summary>贴片上盘/挪位（主体=单位 RuntimeId 或 0=角色格；同主体幂等）。</summary>
        private void ShowReticleAt(uint subjectId, int x, int z)
        {
            if (_reticleUp && _reticleSubjectId == subjectId) return;
            BattleTargetReticle.Hide(ReticleId); // 同键早退不挪位——换主体先下盘再钉新格
            BattleTargetReticle.Show(ReticleId, x, z);
            _reticleUp = true;
            _reticleSubjectId = subjectId;
        }

        /// <summary>撤贴片（未上盘=无操作）。</summary>
        private void HideReticle()
        {
            if (!_reticleUp) return;
            BattleTargetReticle.Hide(ReticleId);
            _reticleUp = false;
        }

        /// <summary>只撤还钉在指定主体上的贴片——并行演出各自收场互不代拆（主体 0=角色格口径）。</summary>
        private void HideReticleIfSubject(uint subjectId)
        {
            if (_reticleUp && _reticleSubjectId == subjectId) HideReticle();
        }

        // ======================================== 战斗目标箭头（2026-10-15 攻击红/守卫蓝） ========================================

        /// <summary>演出期箭头逐帧跟踪（2026-12-15 用户定案：红箭=宣言意图，不随守卫改写）：红箭恒指
        /// 宣言期原目标（_declaredTargetId，守卫拦截也不改指守卫者）、蓝箭（守卫拦截局）恒指
        /// 当前守卫者→攻击者；_arrowLive=false（命中节拍/中止/清理）退出并渐隐，Dispose/代际失效只藏
        /// （实例随 Dispose 销毁，渐隐无意义）。宣言→栈清空等待期箭头为静态（参战者被 hold 不动）。</summary>
        private async UniTaskVoid TrackArrowsAsync(CombatPlan plan, Transform attW, Transform tgtW, int epoch)
        {
            while (_arrowLive && !_disposed && epoch == _epoch)
            {
                Vector3 from = attW != null ? attW.position : HeroPosOf(plan.AttackerOwner);
                // 红箭指向宣言期意图目标；守卫拦截改写 plan.Target 后也不能跟着转向守卫者
                if (!CombatPosOf(_declaredTargetId, _declaredTargetId == 0, 1 - plan.AttackerOwner, out var intentTo))
                    intentTo = _originalTargetCell.HasValue
                        ? ToWorldAnchor(_originalTargetCell.Value)
                        : (tgtW != null ? tgtW.position : HeroPosOf(1 - plan.AttackerOwner));
                _arrow.Show(from, intentTo, BattleAttackArrow.AttackSkin);
                if (plan.Blocked)
                {
                    // 蓝箭=当前守卫者→攻击者（守卫者位置随赴挡移动追踪）
                    Vector3 guardPos = tgtW != null ? tgtW.position : HeroPosOf(1 - plan.AttackerOwner);
                    _guardArrow.Show(guardPos, from, BattleAttackArrow.GuardSkin);
                }
                await UniTask.Yield();
            }
            if (!_arrowLive)
            {
                _arrow.FadeOutAsync(0.35f).Forget();
                _guardArrow.FadeOutAsync(0.35f).Forget();
            }
            else
            {
                _arrow.Hide();
                _guardArrow.Hide();
            }
        }
    }
}
