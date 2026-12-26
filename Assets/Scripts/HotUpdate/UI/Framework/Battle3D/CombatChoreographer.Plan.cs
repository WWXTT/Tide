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
    /// 战斗编舞器·演出计划装配：把捕获态（攻击者/目标/伤害缓冲/守卫改写/路径交接）装成
    /// CombatPlan（CombatPlan 数据类也在此），路径按「守卫挡位 → picker 交接 → 现算」三级择一。
    /// 类总览见 CombatChoreographer.cs；演出序列本身住 .Perform。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ======================================== 演出计划与序列 ========================================

        private sealed class CombatPlan
        {
            public uint AttackerId, TargetId;
            public bool HeroAttacker, HeroTarget;
            public int AttackerOwner = -1;
            public List<(int x, int z)> Path;
            public bool Counter, AttackerDead, TargetDead, AttackerTapped;
            public readonly List<uint> SplashIds = new List<uint>();
            public string AttackerName = "?", TargetName = "?";
            public string Summary => $"{AttackerName}→{TargetName}";

            // 守卫拦截挡位（2026-10-15 改版；2026-12-15 取消瞬移）：守卫者飞赴挡位、打完飞回归位
            public bool Blocked;                        // 本次攻击被守卫拦截（Target=守卫者）
            public bool TargetTapped;                   // 守卫者横置（战斗后支付——仅演出日志记录，2026-10-15 不再停呼吸）
            public bool GuardCover;                     // 守卫赴挡已规划（false=规划失败回落：攻击者单方飞守卫临格）
            public (int x, int z)? GuardVictimCell;     // 挡位参照格=宣言期原目标格（挡位点=其格心向攻击侧偏移）
            public uint ReticleSubjectId;               // 瞄准贴片主体=宣言期原目标（0=角色格；守卫改写不覆盖——收尾对账用）
            // 持握攻击（弓/法杖，2026-12-13）弹药选型用：攻击者 / 守方（反击时）的来源卡费用主色——法杖元素按它认。
            // 装配时从捕获态取好：演出期不能再读 _attackerEntity/_targetEntity（并行演出下新宣言会 ClearCapture 清掉它们）
            public ManaType AttackerTint = ManaType.Gray, TargetTint = ManaType.Gray;
        }

        /// <summary>装配演出计划并开演（栈空 / 回放驱动口调）：计划=捕获态快照 + 溅射名单 + 路径三级择一。</summary>
        private void AssembleAndPerform()
        {
            var plan = BuildPlan();
            CollectSplashVictims(plan);
            ResolvePlanPath(plan);

            Debug.Log($"[CombatChoreo] 演出计划：{plan.Summary} 飞行[{(plan.Path != null ? plan.Path.Count.ToString() : "无")}]格"
                      + (plan.Blocked ? (plan.GuardCover ? " 守卫赴挡" : " 守卫规划失败回落") : "")
                      + $" 反击={plan.Counter} 攻死={plan.AttackerDead} 守死={plan.TargetDead} 溅射={plan.SplashIds.Count}"
                      + $" 攻横置={plan.AttackerTapped} 守横置={plan.TargetTapped}");
            PerformAsync(plan, _epoch).Forget();
        }

        /// <summary>演出计划=捕获态快照。AttackerTint/TargetTint（持握攻击的弹药选型——法杖元素，与缺件回落
        /// 染色）在装配时从捕获态取好：演出期不能再读 _attackerEntity/_targetEntity（并行演出下新宣言会
        /// ClearCapture 清掉它们）。</summary>
        private CombatPlan BuildPlan()
        {
            return new CombatPlan
            {
                AttackerId = _attackerId,
                TargetId = _targetId,
                HeroAttacker = _heroAttacker,
                HeroTarget = _heroTarget,
                AttackerOwner = _attackingIsSelf ? 0 : 1,
                AttackerDead = _attackerEntity is Card ac && !ac.IsAlive,
                TargetDead = _targetEntity is Card tc && !tc.IsAlive,
                AttackerTapped = _attackerEntity is Card acEx && CardCore.Attribute.StaminaRules.IsExhausted(acEx), // 2026-12-25 体力规则：力竭（原横置）
                TargetTapped = _targetEntity is Card tcEx && CardCore.Attribute.StaminaRules.IsExhausted(tcEx),
                Blocked = _blocked,
                ReticleSubjectId = _declaredTargetId,
                AttackerTint = BattleFieldView.DominantCostMana(_attackerEntity),
                TargetTint = BattleFieldView.DominantCostMana(_targetEntity),
                Counter = _damages.Any(d => ReferenceEquals(d.Attacker, _targetEntity)
                                            && ReferenceEquals(d.Defender, _attackerEntity)),
                AttackerName = NameOf(_attackerEntity),
                TargetName = NameOf(_targetEntity),
            };
        }

        /// <summary>溅射/第三方受害：伤害事件里非主对（攻→守、守→攻）的防守方。</summary>
        private void CollectSplashVictims(CombatPlan plan)
        {
            foreach (var d in _damages)
            {
                bool mainHit = ReferenceEquals(d.Attacker, _attackerEntity) && ReferenceEquals(d.Defender, _targetEntity);
                bool counterHit = ReferenceEquals(d.Attacker, _targetEntity) && ReferenceEquals(d.Defender, _attackerEntity);
                if (mainHit || counterHit || !(d.Defender is Card dc)) continue;
                uint id = dc.RuntimeId;
                if (id != plan.AttackerId && id != plan.TargetId && !plan.SplashIds.Contains(id))
                    plan.SplashIds.Add(id);
            }
        }

        /// <summary>路径三级择一：守卫拦截=守卫者赴原目标格挡位（2026-10-15）优先；picker 交接次之（寻路固定）；
        /// 否则现算（AI/未拦截场景）。</summary>
        private void ResolvePlanPath(CombatPlan plan)
        {
            if (plan.HeroAttacker)
            {
                plan.Path = null; // 角色攻击：原地，目标侧受击（裁定②）
            }
            else if (plan.Blocked && TryPlanGuardApproach(plan))
            {
                // plan.Path/GuardCover/GuardVictimCell 已由守卫分支填（守卫赴原始目标格附近挡位）
            }
            else if (_pickedPath != null && _pathAttackerId == plan.AttackerId && _pathTargetId == plan.TargetId)
            {
                plan.Path = _pickedPath;
                _pickedPath = null;
            }
            else
            {
                var from = CellOf(plan.AttackerId);
                var to = plan.HeroTarget
                    ? BoardLayout.CharacterCell(1 - plan.AttackerOwner)
                    : CellOf(plan.TargetId);
                plan.Path = from.HasValue && to.HasValue && BattleBoardGrid.Ready
                    ? BattlePathfinder.FindApproach(from.Value.x, from.Value.z, to.Value.x, to.Value.z,
                        BattlePathfinder.BlockedSetOf(_view?.Invoke(), plan.AttackerId))
                    : null;
            }
        }

        /// <summary>守卫挡位规划（2026-10-15 挡位定案；2026-12-15 去瞬移）：攻击者飞行
        /// 终点=原目标格的空闲邻格（FindApproach 末格）；守卫者飞向挡位点（GuardVictimCell 格心向攻击侧
        /// 偏移，见 GuardCoverPoint）。视图数据/参战格缺失=失败（调用方回落：攻击者单方飞到守卫者临
        /// 格开打，守卫原地挨打）。</summary>
        private bool TryPlanGuardApproach(CombatPlan plan)
        {
            var victim = _originalTargetCell ?? GuardVictimCellOrDefault(plan);
            if (!victim.HasValue) return false;
            _originalTargetCell = victim;
            var d = _view?.Invoke();
            if (d == null || !BattleBoardGrid.Ready) return false;
            var fromAtt = CellOf(plan.AttackerId);
            if (!fromAtt.HasValue) return false;

            plan.Path = BattlePathfinder.FindApproach(fromAtt.Value.x, fromAtt.Value.z, victim.Value.x, victim.Value.z,
                BattlePathfinder.BlockedSetOf(d, plan.AttackerId));
            plan.GuardVictimCell = victim.Value;
            plan.GuardCover = true;
            string attEnd = plan.Path != null && plan.Path.Count > 0
                ? $"({plan.Path[plan.Path.Count - 1].x},{plan.Path[plan.Path.Count - 1].z})" : "原地";
            Debug.Log($"[CombatChoreo] 守卫挡位：攻击者飞往{attEnd} 守卫者飞向({victim.Value.x},{victim.Value.z})原目标格附近挡位");
            return true;
        }

        /// <summary>守卫挡位参照格兜底（2026-12-15）：拦截事件没记原目标格时，用宣言期原目标
        /// （_declaredTargetId，0=角色）反推——避免守卫分支因缺参照格整体跳过（表现为守卫原地死、无演出）。</summary>
        private (int x, int z)? GuardVictimCellOrDefault(CombatPlan plan)
        {
            if (plan.GuardVictimCell.HasValue) return plan.GuardVictimCell;
            if (_declaredTargetId == 0)
                return BoardLayout.CharacterCell(1 - plan.AttackerOwner);
            return CellOf(_declaredTargetId);
        }
    }
}
