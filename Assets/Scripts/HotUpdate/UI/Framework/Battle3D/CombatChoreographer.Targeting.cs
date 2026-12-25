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
    /// 战斗编舞器·任务①：3D 目标选择（寻路箭头）。类总览见 CombatChoreographer.cs。
    /// 点单位直接进入（无操作弹层）：3D 箭头以生物为起点随鼠标动态拉长（悬停合法目标箭头变绿），
    /// 左键点目标=吸附目标格冻结渐隐并回传目标给宣言链路；右键/ESC/点空地取消。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ======================================== 任务①：3D 目标选择（寻路箭头） ========================================

        /// <summary>进入攻击目标选择：箭头以生物为起点随鼠标动态拉长，悬停合法目标变绿；
        /// 确认回调回传目标视图（null=对方角色）；取消不回调。</summary>
        public void BeginTargeting(BattleCardView attacker, Action<BattleCardView> onPicked)
        {
            if (_disposed || attacker == null || onPicked == null) return;
            CancelTargeting();
            _picker = attacker;
            _onPicked = onPicked;
            Debug.Log($"[CombatChoreo] 目标选择开始：{attacker.Name}（{attacker.X},{attacker.Z}）"
                      + "——箭头随鼠标，悬停合法目标变绿，左键确认，右键/ESC 取消；触摸=长按滑动（箭头终点=手指点位），抬起确定");
            TargetingLoopAsync(_epoch).Forget();
        }

        public void CancelTargeting()
        {
            if (_picker == null) return;
            _picker = null;
            _onPicked = null;
            _arrow.Hide();
            HideReticle(); // 悬停期贴片随选择取消撤（宣言后的贴片归捕获/演出链管）
            ClearCandidateWaves(); // 候选红波随选择收（2026-11-03 波=选择期候选标志）
        }

        /// <summary>目标选择逐帧循环（epoch=代际，Dispose/新一轮开局后自弃）。每帧：取消键 → 候选红波回补 →
        /// 采样指针并解析目标 → 本帧瞄准表现（<see cref="PaintAim"/>）→ 确认/取消裁决。</summary>
        private async UniTaskVoid TargetingLoopAsync(int epoch)
        {
            // 首帧吞点击（2026-10-14 单位直点进攻击）：开启箭头的点击落在棋盘上，同帧确认触发恒真——
            // 不吞则首轮即按「光标压在自格=非法」自取消
            bool openingFrame = true;
            while (!_disposed && epoch == _epoch && _picker != null)
            {
                if (!BattleBoardGrid.Ready) { CancelTargeting(); return; }
                if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
                {
                    Debug.Log("[CombatChoreo] 目标选择取消（右键/ESC）");
                    CancelTargeting();
                    return;
                }

                var cam = BattleStageDirector.WorldCam;
                if (cam == null) { _arrow.Hide(); await UniTask.Yield(); continue; }

                PaintCandidateWaves(); // 候选红波逐帧回补（2026-11-03 波=选择期候选标志；对账 ClearAll 会清）

                // 鼠标/触摸统一（2026-10-18 安卓滑动输入·BattlePointer）：裁决/箭头终点=指针
                // 落点（触摸不偏置——手指盖住箭头时合法变绿经箭身可观察）；确认=左键按下/触摸抬起
                BattlePointer.Sample();
                bool touch = BattlePointer.TouchTracked;
                bool overUI = BattlePointer.OverUI;
                var aim = BattlePointer.ConfirmPressed ? BattlePointer.ConfirmPoint : BattlePointer.AimPoint;
                bool hasCell = RaycastCell(cam, aim, out int x, out int z);
                BattleCardView target = null; // 先声明再传 out：&& 短路时下方使用点不受未赋值限制
                bool hero = false;
                bool valid = !overUI && hasCell && TryResolveTarget(x, z, out target, out hero);

                PaintAim(cam, aim, touch, valid, target, hero, x, z);

                if (!openingFrame && BattlePointer.ConfirmPressed && !overUI)
                {
                    if (valid)
                    {
                        // 同 BattleCellPicker（2026-11-11）：ConfirmTargetAsync 同步退 IsTargeting 后
                        // 宿主路由同帧复活——消费确认防同一次攻击确认点击漏进棋盘路由
                        BattlePointer.ConsumeConfirm();
                        await ConfirmTargetAsync(x, z);
                        return;
                    }
                    if (!BattlePointer.ConfirmWasSlide)
                    {
                        BattlePointer.ConsumeConfirm(); // 点击取消=已消费裁决（同上）
                        Debug.Log("[CombatChoreo] 目标选择取消（点击无效格）");
                        CancelTargeting();
                        return;
                    }
                    Debug.Log("[CombatChoreo] 滑动收在非法目标——只收滑动，选择继续（触摸探索口径）");
                }
                openingFrame = false;
                await UniTask.Yield();
            }
        }

        /// <summary>目标选择的本帧瞄准表现：箭头以生物为起点随指针动态拉长（终点=指针地面投影）；攻击=红，
        /// 悬停/滑动悬停合法目标变绿+脚下瞄准贴片（2026-10-18；触摸无悬停——未滑动时全隐藏）。</summary>
        private void PaintAim(Camera cam, Vector2 aim, bool touch, bool valid, BattleCardView target, bool hero, int x, int z)
        {
            if ((!touch || BattlePointer.SlideActive)
                && MouseGroundPoint(cam, aim, out Vector3 aimPt))
            {
                _arrow.Show(AttackerPos(), aimPt, valid
                    ? BattleAttackArrow.ValidSkin : BattleAttackArrow.AttackSkin);
                if (valid)
                {
                    if (hero) ShowReticleAt(0u, x, z); // 角色格=悬停格本身
                    else ShowReticleAt(target.RuntimeId, target.X, target.Z);
                }
                else HideReticle();
            }
            else
            {
                _arrow.Hide();
                HideReticle();
            }
        }

        /// <summary>确认目标：箭头吸附目标格冻结渐隐，回传目标给宣言链路；接近路径现算供演出走位。</summary>
        private async UniTask ConfirmTargetAsync(int x, int z)
        {
            TryResolveTarget(x, z, out var target, out bool hero);
            var path = PathTo(x, z);
            var attacker = _picker;
            var cb = _onPicked;
            var from = AttackerPos();
            _pickedPath = path;
            _pathAttackerId = attacker.RuntimeId;
            _pathTargetId = hero ? 0 : target.RuntimeId;

            _picker = null; // 先退出选择态（IsTargeting 即刻为 false），再交还控制权
            _onPicked = null;
            ClearCandidateWaves(); // 候选红波随选择收（2026-11-03 波=选择期候选标志）

            _arrow.Show(from, BattleBoardGrid.WorldPositionOf(x, z), BattleAttackArrow.ValidSkin); // 吸附目标格（选对了=绿）再冻结渐隐
            await _arrow.FadeOutAsync(0.35f);
            string endText = path != null && path.Count > 0
                ? $"({path[path.Count - 1].x},{path[path.Count - 1].z})" : "原地";
            Debug.Log($"[CombatChoreo] 目标确认：{attacker.Name} → {(hero ? "对方角色" : target.Name)}"
                      + $"（攻击者{attacker.RuntimeId % 10000}）飞行终点[{endText}]");
            cb?.Invoke(hero ? null : target);
        }

        private Vector3 AttackerPos()
        {
            if (_field != null && _field.TryGetUnitBody(_picker.RuntimeId, out var wrapper, out _))
                return wrapper.position;
            return BattleBoardGrid.WorldPositionOf(_picker.X, _picker.Z) + new Vector3(0f, 0.05f, 0f);
        }

        /// <summary>悬停格 → 接近路径（目标=该格单位或角色格；占用集=视图数据）。</summary>
        private List<(int x, int z)> PathTo(int x, int z)
        {
            var d = _view?.Invoke();
            if (d == null || _picker == null) return null;
            var blocked = BattlePathfinder.BlockedSetOf(d, _picker.RuntimeId);
            return BattlePathfinder.FindApproach(_picker.X, _picker.Z, x, z, blocked);
        }

        /// <summary>格 → 合法攻击目标：对方未死单位 或 对方角色格（本地视角 CharacterCell(1)）。</summary>
        private bool TryResolveTarget(int x, int z, out BattleCardView unit, out bool hero)
        {
            unit = null;
            hero = false;
            var d = _view?.Invoke();
            if (d == null) return false;
            var heroCell = BoardLayout.CharacterCell(1);
            if (heroCell.x == x && heroCell.z == z) { hero = true; return true; }
            unit = (d.OppUnits ?? new List<BattleCardView>())
                .FirstOrDefault(c => c.X == x && c.Z == z && !c.IsDead);
            return unit != null;
        }

        /// <summary>攻击候选红波逐帧回补（2026-11-03 波=选择期候选标志）：候选集与 TryResolveTarget
        /// 同源（对方未死单位格 ∪ 对方角色格），红=与攻击箭头同语言。逐帧因对账 ClearAll 会清
        ///（RegionTargetSelector.PaintCandidateWaves 同款）；退出（取消/确认）ClearCandidateWaves 显式收。</summary>
        private void PaintCandidateWaves()
        {
            var d = _view?.Invoke();
            if (d == null) return;
            _waveCells.Clear();
            var heroCell = BoardLayout.CharacterCell(1);
            _waveCells.Add((heroCell.x, heroCell.z));
            foreach (var c in d.OppUnits ?? new List<BattleCardView>())
                if (c != null && !c.IsDead && c.X >= 0 && c.Z >= 0)
                    _waveCells.Add((c.X, c.Z));
            foreach (var cell in _waveCells)
                BattleTileFx.SetUnitGlow(cell.x, cell.z, opponent: true);
        }

        /// <summary>退出目标选择时逐格熄候选红波（对账 ClearAll 后无人回补即复原常态；显式清防残留）。</summary>
        private void ClearCandidateWaves()
        {
            foreach (var cell in _waveCells)
                BattleTileFx.ClearUnitGlow(cell.x, cell.z);
            _waveCells.Clear();
        }

        /// <summary>tile-{x}-{z} 格射线（与 BattleCellPicker/BattleScreen.HandleFieldClick 同口径；点=裁决落点）。
        /// 逐帧调用：格名解析走 <see cref="BattleBoardGrid.TryParseTileName"/>（零分配，不走 Split——2026-12-13）。
        /// 2026-12-20 公开：RegionTargetSelector 战场目标箭头（效果来源→指针，悬停候选判合法）复用同一射线口径，不另写一份。</summary>
        public static bool RaycastCell(Camera cam, Vector2 screenPoint, out int x, out int z)
        {
            x = z = -1;
            RaycastHit hit;
            if (!Physics.Raycast(cam.ScreenPointToRay(screenPoint), out hit, 300f)) return false;
            if (hit.collider == null) return false;
            return BattleBoardGrid.TryParseTileName(hit.collider.gameObject.name, out x, out z)
                   && BoardMath.InBounds(x, z);
        }

        /// <summary>指针 → 棋盘地平面（y=0）世界点：箭头终点随指针动态拉长的投影源
        /// （不依赖 tile 命中——指到棋盘外也拉得出）。BattleScreen 守卫箭头共用此投影。</summary>
        public static bool MouseGroundPoint(Camera cam, Vector2 screenPoint, out Vector3 point)
        {
            point = Vector3.zero;
            var ray = cam.ScreenPointToRay(screenPoint);
            var plane = new Plane(Vector3.up, Vector3.zero);
            if (!plane.Raycast(ray, out float enter) || enter <= 0f || enter > 300f) return false;
            point = ray.GetPoint(enter);
            return true;
        }
    }
}
