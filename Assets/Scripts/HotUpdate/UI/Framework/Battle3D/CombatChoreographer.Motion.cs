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
    /// 战斗编舞器·飞行与几何：快速直线飞行（sin 半弧）、原地转向（持握攻击用）、面向工具，
    /// 以及参战方取位（CombatPosOf / HeroPosOf / ToWorldAnchor / GuardCoverPoint）。
    /// 类总览见 CombatChoreographer.cs。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        /// <summary>参战方当前位置：单位=场上的 wrapper（缺失回落格心），角色=立柱位。
        /// 供宣言期静态箭头取点（演出期跟踪直接读 wrapper.position）。</summary>
        private bool CombatPosOf(uint id, bool hero, int owner, out Vector3 pos)
        {
            if (hero || id == 0) { pos = HeroPosOf(owner); return true; }
            if (_field != null && _field.TryGetUnitBody(id, out var w, out _) && w != null)
            {
                pos = w.position;
                return true;
            }
            var cell = CellOf(id);
            if (cell.HasValue && BattleBoardGrid.Ready)
            {
                pos = BattleBoardGrid.WorldPositionOf(cell.Value.x, cell.Value.z);
                return true;
            }
            pos = default;
            return false;
        }

        // ======================================== 飞行 ========================================

        /// <summary>快速直线飞行（2026-12-15 加 durationOverride：守卫赴挡用显式时长控先后）：起点→终点
        /// sin 半弧（拔起-掠行-落定，弧高 FlyArcHeight）；模型前向朝飞行方向（wrapper 转向=
        /// 世界朝向−modelYaw 补偿——朝向常驻模型层，2026-10-15）；动作不迈步（保持呼吸）。
        /// durationOverride&gt;0=按该时长飞（守卫/攻击者同帧起飞时用来保证守卫先到）。
        /// 返回 false=中止（Dispose/销毁），调用方应放弃后续步骤。</summary>
        private async UniTask<bool> FlyAsync(Transform wrapper, Vector3 to, int epoch, float modelYaw = 0f, float durationOverride = -1f)
        {
            Vector3 start = wrapper.position;
            Vector3 flat = to - start;
            flat.y = 0f;
            float dist = flat.magnitude;
            if (dist < 0.05f)
            {
                wrapper.position = to;
                return true;
            }

            float flown = 0f; // 累计计时（2026-10-17 连锁冻结）：冻结帧不计飞行时长
            float duration = durationOverride > 0f
                ? Mathf.Max(durationOverride, 0.02f)
                : Mathf.Max(dist / FlySpeed, 0.08f); // 普通飞行默认固定速度；守卫赴挡由调用方传显式时长
            float yaw = wrapper.rotation.eulerAngles.y;
            float targetYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg - modelYaw; // 前向 +Z（2026-10-15 定案）：世界朝向=Atan2，wrapper 补 modelYaw
            while (true)
            {
                if (wrapper == null || _disposed || epoch != _epoch) return false;
                await WaitChainIdleAsync(); // 连锁窗口期停帧（2026-10-17 表现冻结定案）：窗口关闭续飞
                if (wrapper == null || _disposed || epoch != _epoch) return false;
                float t = Mathf.Min(flown / duration, 1f);
                Vector3 pos = Vector3.Lerp(start, to, t);
                pos.y += Mathf.Sin(Mathf.PI * t) * FlyArcHeight;
                yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, 460f * Time.deltaTime);
                wrapper.position = pos;
                wrapper.rotation = Quaternion.Euler(0f, yaw, 0f);
                if (t >= 1f) break;
                await UniTask.Yield();
                if (!ChainFrozen) flown += Time.deltaTime; // 冻结帧不计飞行时长
            }
            wrapper.position = to;
            return true;
        }

        private static void Face2D(Transform wrapper, Vector3 target, float modelYaw = 0f)
        {
            Vector3 dir = target - wrapper.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
                wrapper.rotation = Quaternion.Euler(0f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - modelYaw, 0f); // 前向 +Z（2026-10-15 用户定案）：世界朝向=Atan2，wrapper 补 modelYaw
        }

        /// <summary>原地转向（持握攻击用，2026-12-09 晚用户定案：弓/法杖攻击者转向目标站着不出招，攻击内容 = 粒子；
        /// 攻击方与持握反击的守方两处用——转完才放弹体）：
        /// wrapper 绕竖轴匀速转到面向目标，不位移；角速度同 FlyAsync 的转向（460°/s），连锁窗口期同样停帧。
        /// 返回 false=中止（Dispose/销毁），调用方应放弃后续步骤。</summary>
        private async UniTask<bool> TurnAsync(Transform wrapper, Vector3 target, float modelYaw, int epoch)
        {
            const float turnSpeed = 460f; // 与 FlyAsync 的转向同速（改一处须两处一起改）
            Vector3 dir = target - wrapper.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f)
            {
                float yaw = wrapper.rotation.eulerAngles.y;
                float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - modelYaw; // 前向 +Z：世界朝向=Atan2，wrapper 补 modelYaw
                while (Mathf.Abs(Mathf.DeltaAngle(yaw, targetYaw)) > 0.5f)
                {
                    if (wrapper == null || _disposed || epoch != _epoch) return false;
                    await WaitChainIdleAsync(); // 连锁窗口期停帧：窗口关闭接着转
                    if (wrapper == null || _disposed || epoch != _epoch) return false;
                    yaw = Mathf.MoveTowardsAngle(yaw, targetYaw, turnSpeed * Time.deltaTime);
                    wrapper.rotation = Quaternion.Euler(0f, yaw, 0f);
                    await UniTask.Yield();
                }
            }
            Face2D(wrapper, target, modelYaw); // 收尾对准（不足半度的零头）
            return true;
        }

        private Vector3 HeroPosOf(int owner)
        {
            if (_field != null && _field.TryGetHeroRoot(owner, out var root) && root != null)
                return root.position;
            var cell = BoardLayout.CharacterCell(owner);
            return BattleBoardGrid.WorldPositionOf(cell.x, cell.z);
        }

        private static Vector3 ToWorldAnchor((int x, int z) c)
            => BattleBoardGrid.WorldPositionOf(c.x, c.z) + new Vector3(0f, 0.05f, 0f);

        /// <summary>守卫挡位终点（2026-10-21 飞行改版；2026-12-15 去瞬移）：原目标格心向攻击者
        /// 终点方向偏移 GuardCoverOffset——挡在被保护者身前，与其模型错开不重合。
        /// 2026-10-30 定案：挡位点再向盘心（=屏幕中心投影）提 GuardCoverCenterPull——两边
        /// 守卫赴挡对称收拢居中。攻击者无飞段（已相邻/路径空）=取其当前位定偏移向。</summary>
        private static Vector3 GuardCoverPoint((int x, int z) victim, Vector3 attFinal)
        {
            Vector3 cover = ToWorldAnchor(victim);
            Vector3 dir = attFinal - cover;
            dir.y = 0f;
            if (dir.sqrMagnitude > 1e-4f) cover += dir.normalized * GuardCoverOffset;
            if (BattleBoardGrid.Ready)
            {
                var toCenter = BattleBoardGrid.Root.position + BattleBoardGrid.LocalBounds().center - cover;
                toCenter.y = 0f;
                if (toCenter.sqrMagnitude > 1e-4f) cover += toCenter.normalized * GuardCoverCenterPull;
            }
            return cover;
        }
    }
}
