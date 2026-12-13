using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using CardCore.Network;
using CardCore.Serialization;
using GameBoard;
using Tide.HotUpdate;
    using Cysharp.Threading.Tasks;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// BattleScreen·手牌拖放（全拖拽改版）：起手资格、拖拽视觉、落点分类与落币/用牌/召唤分流。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ======================================== 手牌拖拽（2026-11-15 全拖拽改版·阶段H 视觉改版） ========================================
        // 卡不跟手（起手即隐藏）——引导改由 3D 攻击箭头（BattleAttackArrow，与生物攻击选目标同款）
        // + 可放置区域波标（BattleTileFx 波=候选期标志逐帧重应用，收口清波）承担。骨架照
        // BattleCellPicker.LoopAsync：每帧 HighlightCandidates + 箭头随指针 + 合法判定绿/黄。

        private readonly HandDragArrowView _dragArrow = new HandDragArrowView(); // 2D 箭头（阶段H 退役：拖拽路径不再调用，类与 prefab 节点保留）

        private readonly List<RaycastResult> _dragUiHits = new List<RaycastResult>();

        private BattleAttackArrow _dragArrow3D;     // 3D 拖拽箭头（BattleAttackArrow 同款虚线弧）

        private Vector3 _dragOrigin;                 // 箭头起点（起手时卡屏幕位投到地面）

        private readonly HashSet<int> _dragCandidateCells = new HashSet<int>(); // 本帧已点亮的可用候选格（松手清）

        private enum DragDropKind { Field, Land, Cancel }

        /// <summary>拖拽起手（HandFanView.BeginDrag→OnDragBegin 钩子，卡隐藏前一刻）：箭头起点=
        /// **己方角色格脚下**（用户 2026-11-15 定案；与生物攻击选目标同锚），不再从被拖卡的屏幕位起步；
        /// 棋盘根缺失时回落卡屏幕位地面投影。</summary>
        private void HandleFanDragBegin(HandFanCard fan, Vector2 screenPoint)
        {
            if (_dragArrow3D == null) _dragArrow3D = new BattleAttackArrow();
            if (BattleBoardGrid.Root != null)
            {
                var hero = BoardLayout.CharacterCell(0);
                _dragOrigin = BattleBoardGrid.WorldPositionOf(hero.x, hero.z) + Vector3.up * 0.03f;
                return;
            }
            var cam = BattleStageDirector.WorldCam;
            Vector3 origin = default;
            bool ok = cam != null && CombatChoreographer.MouseGroundPoint(cam, screenPoint, out origin);
            if (!ok && cam != null)
                CombatChoreographer.MouseGroundPoint(cam,
                    new Vector2(Screen.width * 0.5f, Screen.height * 0.18f), out origin);
            _dragOrigin = origin + Vector3.up * 0.03f;
        }

        /// <summary>拖拽可操作闸（2026-11-15 用户实测①，静默口径）：己方主阶段 ∨ 持有优先权
        /// （获得连锁=可响应）。对手回合未持有优先权时拖拽起手即取消、拖拽中途失权自动取消。</summary>
        private bool DragInteractionAllowed()
        {
            if (_gameEnded || _ctrl == null || Core == null || P1 == null) return false;
            if (FanGateQuiet()) return true; // 己方主阶段（静默版）
            return Core.StackEngine != null && Core.StackEngine.CurrentPriorityHolder == P1; // 持有优先权（连锁响应权）
        }

        /// <summary>拖拽起手/持续闸（2026-11-15 用户实测②）：时点可操作 ∧ 该卡当前至少有一条可行路径
        ///（能发动 或 能作地牌）；两条都不满足=不起箭头、拖拽自动取消（不出现箭头）。
        /// 能作地牌=ElementPoolSystem.CanPlaceAsLand（唯一判定口：三型/非衍生物/非临时复制/非抉择/非0费/
        /// 有可锁色 + 槽位余，2026-11-17 收口）+ 己方主阶段。</summary>
        private bool CanDragCard(HandFanCard fan)
        {
            if (!DragInteractionAllowed()) return false;
            var card = FanCardOf(fan);
            if (card == null) return false;
            if (CardUsableNow(card)) return true;
            bool ownMain = Core?.TurnEngine != null && Core.TurnEngine.TurnPlayer == P1
                && Core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main;
            return ownMain && card.GetZone() == Zone.Hand
                && ElementPoolSystem.CanPlaceAsLand(Core, card, P1);
        }

        /// <summary>卡当前可发动（拖拽起手闸用；比 FanCanUse 多查出牌限制/代价门槛/目标域）：
        /// 任一模式同时满足 RuleHooks.CanPlay / GetPayloadGateReject=null / HasPlayableTargets /
        /// CanAffordCast；永久物另需单位区空格。</summary>
        private bool CardUsableNow(Card card)
        {
            if (Core == null || P1 == null || card == null) return false;
            if (!RuleHooks.CanPlay(Core, P1, card, card.GetZone())) return false;
            var data = (card as CardWrapper)?.GetData();
            if (data == null) return false;
            if (data.Supertype == Cardtype.Spell)
            {
                bool hasCastingCell = false;
                foreach (var u in BoardLayout.UnitCells(0))
                    if (_ctrl?.Board != null && _ctrl.Board.CardAt(u.x, u.z) == null)
                    { hasCastingCell = true; break; }
                if (!hasCastingCell) return false; // 法术也要有发动占位格（BeginSpellCastAutoPlace 同口径）
            }
            else
            {
                // 2026-12-03 场地概念移除：永久物全部占单位区容量。
                if (Core.ZoneManager.GetCards(P1, Zone.Battlefield).Count >= BoardLayout.UnitCells(0).Count) return false;
            }
            int modes = Math.Max(1, CostDerivationService.GetModeCount(data));
            for (int i = 0; i < modes; i++)
            {
                if (!GameActions.CanAffordCast(Core, P1, card, i)) continue;
                if (GameActions.GetPayloadGateReject(Core, P1, card, i) != null) continue;
                if (!TargetDomainService.HasPlayableTargets(Core, P1, card, i)) continue;
                return true;
            }
            return false;
        }

        /// <summary>PC 拖拽选择态输入裁决（PollFieldPointer 拖拽分支逐帧调；2026-11-15 用户实测③）：
        /// PC=左键按下确认落点（走 HandleFanDragEnd 三分流）、右键/ESC 取消回手；触摸在轨时让位
        /// （触摸=抬起裁决，UGUI OnEndDrag 承担）。另查拖拽中途失权（回合切换）自动取消。</summary>
        private void PollDragConfirmOrCancel()
        {
            if (_selfFan == null || !_selfFan.Dragging) return;
            if (!CanDragCard(_selfFan.DraggingCard)) { CancelFanDrag(); return; } // 失权/卡不再可用——自动取消
            if (BattlePointer.TouchTracked) return; // 触摸在轨：抬起裁决（OnEndDrag），不走鼠标口
            if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape))
            {
                CancelFanDrag();
                return;
            }
            if (BattlePointer.ConfirmPressed) // 左键按下=确认（HandleFanDragEnd 自身首行吞同帧点击）
            {
                var fanCard = _selfFan.DraggingCard;
                if (fanCard != null) HandleFanDragEnd(fanCard, BattlePointer.AimPoint);
            }
        }

        /// <summary>取消拖拽（右键/ESC/失权）：收视觉+清态回手（不走向落点裁决）。</summary>
        private void CancelFanDrag()
        {
            HideDragVisual();
            _selfFan?.CancelDrag();
        }

        /// <summary>拖拽视觉逐帧（PollFieldPointer 拖拽让路分支调；阶段H=3D 箭头+波标）：
        /// 合法=ValidSkin 绿、非法=PlaceSkin 黄（与 BattleCellPicker 一致）。
        /// 波=悬停命中合法格点亮（单位空格=SetUnitGlow 蓝波；地牌色带=SetCellWave 元素色）；
        /// 法术不点候选格（自动落位，指针在战场即绿）；离开合法区清波。对账 ClearAll 会清波——
        /// 合法格每帧重应用（picker 同款）。</summary>
        private void UpdateDragVisual()
        {
            var fanCard = _selfFan != null && _selfFan.Dragging ? _selfFan.DraggingCard : null;
            if (fanCard == null) { HideDragVisual(); return; }
            var card = FanCardOf(fanCard);
            var data = card != null ? (card as CardWrapper)?.GetData() : null;

            var kind = ClassifyDragDrop(BattlePointer.AimPoint, out int cx, out int cz, out var landColor);

            bool canLand = card != null && card.GetZone() == Zone.Hand && Core?.ElementPool != null
                && ElementPoolSystem.CanPlaceAsLand(Core, card, P1)
                && Core.TurnEngine != null && Core.TurnEngine.TurnPlayer == P1
                && Core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main;
            bool canUse = CardUsableNow(card);
            var landChoices = canLand ? ElementPoolSystem.GetLandColorChoices(card) : new List<ManaType>();

            // 可用位置提示波（2026-11-15 用户定案）：不再只亮指针指向格——松手可落/可用的所有格
            // 同时铺提示波；先清上帧（BattleFieldView.Apply 的 ClearAll 也会清，逐帧重铺）。
            ClearDragCandidateWaves();
            if (canLand)
                foreach (var color in landChoices)
                {
                    var lc = BoardLayout.LandCellOfElement(0, color);
                    MarkDragCandidateWave(lc.x, lc.z, BattleTileFx.ElementColorOf((int)color));
                }
            if (canUse)
            {
                // 2026-12-03 场地概念移除：所有永久物都亮单位区空格。
                foreach (var u in BoardLayout.UnitCells(0))
                    if (_ctrl?.Board != null && _ctrl.Board.CardAt(u.x, u.z) == null)
                        MarkDragCandidateWave(u.x, u.z, null);
            }

            bool valid = false;
            if (kind == DragDropKind.Land)
                valid = canLand && landChoices.Contains(landColor);
            else if (kind == DragDropKind.Field)
            {
                if (data != null && data.Supertype == Cardtype.Spell)
                    valid = canUse; // 法术自动落位：指针在战场即合法
                else if (canUse && cx >= 0 && _ctrl?.Board != null)
                {
                    foreach (var u in BoardLayout.UnitCells(0))
                        if (u.x == cx && u.z == cz && _ctrl.Board.CardAt(cx, cz) == null)
                        { valid = true; break; }
                }
            }

            // 箭头：地平面跟随指针；合法绿 / 非法黄（PlaceSkin）；地面取不到=收箭头
            var cam = BattleStageDirector.WorldCam;
            if (cam != null && CombatChoreographer.MouseGroundPoint(cam, BattlePointer.AimPoint, out var visPt))
                _dragArrow3D.Show(_dragOrigin, visPt, valid
                    ? BattleAttackArrow.ValidSkin : BattleAttackArrow.PlaceSkin);
            else if (_dragArrow3D != null) _dragArrow3D.Hide();
        }

        /// <summary>拖拽视觉收口：收 3D 箭头+清本帧候选提示波（松手/取消路径；HideDragVisual 恒幂等）。</summary>
        private void HideDragVisual()
        {
            if (_dragArrow3D != null) _dragArrow3D.Hide();
            ClearDragCandidateWaves();
        }

        /// <summary>点亮一个可用候选格：地牌格=元素色波；单位空格=蓝波。</summary>
        private void MarkDragCandidateWave(int x, int z, Color? color)
        {
            if (x < 0 || z < 0) return;
            if (color.HasValue) BattleTileFx.SetCellWave(x, z, color.Value);
            else BattleTileFx.SetUnitGlow(x, z);
            _dragCandidateCells.Add(x * 100 + z);
        }

        /// <summary>熄本帧候选波（只清自己点亮的格；对账 ClearAll 也会清，逐帧重铺）。</summary>
        private void ClearDragCandidateWaves()
        {
            foreach (var key in _dragCandidateCells)
                BattleTileFx.ClearUnitGlow(key / 100, key % 100);
            _dragCandidateCells.Clear();
        }

        /// <summary>拖拽落点分类（逐帧箭头与抬手裁决共用，指针屏幕位口径）：3D 射线——己方
        /// 地牌行 tile=放地（格色）；其余 tile-*/hero-*/unit-*=战场（发动）；
        /// 未命中/Env 装饰/屏边 80px=取消。</summary>
        private DragDropKind ClassifyDragDrop(Vector2 sp, out int cx, out int cz, out ManaType landColor)
        {
            cx = -1; cz = -1; landColor = ManaType.Gray;
            if (sp.x < 80f || sp.y < 80f || sp.x > Screen.width - 80f || sp.y > Screen.height - 80f)
                return DragDropKind.Cancel; // 屏边 80px 取消带（定稿）
            var cam = BattleStageDirector.WorldCam;
            if (cam == null) return DragDropKind.Cancel;
            if (!Physics.Raycast(cam.ScreenPointToRay(sp), out var hit, 300f)) return DragDropKind.Cancel;
            var hn = hit.collider != null ? hit.collider.gameObject.name : "";
            if (hn.StartsWith("tile-", System.StringComparison.Ordinal)
                && BattleHoverInfoProvider.TryParseTile(hn, out cx, out cz))
            {
                if (BoardLayout.RoleOf(cx, cz) == CellRole.Land && BoardLayout.OwnerOf(cx, cz) == 0)
                {
                    var cells = BoardLayout.LandCells(0);
                    for (int i = 0; i < cells.Count && i < BoardLayout.LandCellElementOrder.Length; i++)
                        if (cells[i].x == cx && cells[i].z == cz) landColor = BoardLayout.LandCellElementOrder[i];
                    return DragDropKind.Land;
                }
                return DragDropKind.Field;
            }
            if (hn.StartsWith("hero-", System.StringComparison.Ordinal)
                || hn.StartsWith("unit-", System.StringComparison.Ordinal))
                return DragDropKind.Field;
            return DragDropKind.Cancel; // Env 装饰（side-tree/crypt/pit/flat-ground 等）
        }

        /// <summary>拖拽抬手（HandFanView.EndDrag→OnDragEnd 钩子）：吞同帧棋盘点击→落点三分
        ///（战场=发动/地牌长条=放地/边缘装饰=取消）；拒绝=toast 真因+回手（绝不静默吞）；
        /// 选择器在身=取消。联机局沿 NetOnFanUse/NetOnFanPlaceLand intent（落点语义不进协议）。</summary>
        private void HandleFanDragEnd(HandFanCard fan, Vector2 screenPoint)
        {
            BattlePointer.ConsumeConfirm(); // 抬手帧吞棋盘点击（防同帧 Confirm 弹 Information/动作钮——§4.4）
            HideDragVisual(); // 阶段H：收 3D 箭头+清波（[HandDrag] drop 日志口径保留）
            if (fan == null) return;
            if (_gameEnded || IsTargetSelecting()
                || (_cellPicker != null && _cellPicker.Active)
                || (_choreo != null && _choreo.IsTargeting))
            {
                _toast.Show("选择进行中——拖拽已取消");
                _selfFan.RestoreDragCard(fan, false);
                return;
            }
            if (FanCardOf(fan) == null) { _selfFan.RestoreDragCard(fan, false); return; } // 已离手（对账竞态）

            // UGUI 命中：本扇子树=取消保持收扇；其它 UGUI 面板（Region/Information/HUD）=取消回常态
            //（§4.3.2 表）；零 UGUI 命中才进 3D 分类。**拖拽卡自身子树不计**——卡跟手，指针处必命中
            // 自己的 touch-shield，若计入则任何落点都误判「落回手牌区」（2026-11-15 走查实证修复：
            // 生物拖到战场恒 cancel、结界未跟手时反而成功，根因即此）。
            var es = EventSystem.current;
            if (es != null && _selfFan.Layer != null)
            {
                var ped = new PointerEventData(es) { position = screenPoint };
                es.RaycastAll(ped, _dragUiHits);
                bool overFan = false, anyUi = false;
                for (int i = 0; i < _dragUiHits.Count; i++)
                {
                    var go = _dragUiHits[i].gameObject;
                    if (go == null) continue;
                    if (fan != null && go.transform.IsChildOf(fan.transform)) continue; // 拖拽卡自身=跟手伪命中
                    anyUi = true;
                    if (go.transform.IsChildOf(_selfFan.Layer)) { overFan = true; break; }
                }
                _dragUiHits.Clear();
                if (overFan) { _selfFan.RestoreDragCard(fan, true); return; }   // 落在手牌区自身：取消并保持收扇
                if (anyUi) { _selfFan.RestoreDragCard(fan, false); return; }    // 落在其它面板：取消
            }

            var kind = ClassifyDragDrop(screenPoint, out int cx, out int cz, out var landColor);
            Debug.Log($"[HandDrag] drop kind={kind} cell=({cx},{cz}) color={landColor} screen=({screenPoint.x:F0},{screenPoint.y:F0})");

            if (NetActive)
            {
                if (kind == DragDropKind.Land) NetOnFanPlaceLand(fan); // 网络局：intent 上行（锁色选择在 net 链内）
                else if (kind == DragDropKind.Field) NetOnFanUse(fan);
                else _selfFan.RestoreDragCard(fan, false);
                return;
            }
            if (!GateFanMyMain()) { _selfFan.RestoreDragCard(fan, false); return; } // 闸自带 toast
            var card = FanCardOf(fan);
            if (card == null) { _selfFan.RestoreDragCard(fan, false); return; }
            if (kind == DragDropKind.Cancel) { _selfFan.RestoreDragCard(fan, false); return; }
            if (kind == DragDropKind.Land) { DragPlaceLand(fan, card, landColor); return; }
            DragUseOnField(fan, card, cx >= 0 && cz >= 0 ? ((int x, int z)?)(cx, cz) : null);
        }

        /// <summary>拖拽放地（定稿）：锁色=拖到的地牌格颜色（灰红蓝绿）；卡有该色→LandFinal；
        /// 无该色→PickLandColorAsync 兜底（Region 列表）；不可作地牌→toast 回手。</summary>
        private void DragPlaceLand(HandFanCard fan, Card card, ManaType colorBand)
        {
            if (Core?.ElementPool == null || !ElementPoolSystem.CanPlaceAsLand(Core, card, P1))
            {
                _toast.Show("不可作为地牌放置（资格/0费/抉择/地牌上限）");
                _selfFan.RestoreDragCard(fan, false);
                return;
            }
            var choices = ElementPoolSystem.GetLandColorChoices(card);
            if (choices.Count == 0)
            {
                _toast.Show("该卡无可锁定产色（无费用元素/纯黑白不可作地牌）");
                _selfFan.RestoreDragCard(fan, false);
                return;
            }
            var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(card), card, false);
            _selfFan.RestoreDragCard(fan, false); // 卡先回手（成功路径随 LandFinal→RestoreFan 对账离场）
            if (choices.Contains(colorBand))
            {
                LandFinal(view, colorBand);
                return;
            }
            PickLandColorAsync(view, choices).Forget(); // 卡无该色：Region 选色兜底（可取消=放置作废）
        }

        /// <summary>拖拽到战场（发动）：法术=自动 first-free（无箭头·不取落点·声明期目标照旧）；
        /// 永久物=命中空单位格优先否则 first-free（定稿——不弹选格器）；多模式先 Region 选模式。</summary>
        private void DragUseOnField(HandFanCard fan, Card card, (int x, int z)? hitCell)
        {
            var data = (card as CardWrapper)?.GetData();
            if (data == null) { _selfFan.RestoreDragCard(fan, false); return; }
            var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(card), card, false);

            if (data.Supertype == Cardtype.Spell)
            {
                int mode = GetModeCount(view) >= 2
                    ? Mathf.Clamp(fan.SelectedEffectMode, 0, GetModeCount(view) - 1) : 0;
                if (Core == null || !Core.ElementPool.CanPayCostWithAutoTap(
                        GameActions.GetCardCost(card, mode), P1))
                {
                    _toast.Show("费用不足——该作用不可发动");
                    _selfFan.RestoreDragCard(fan, false);
                    return;
                }
                _selfFan.RestoreDragCard(fan, false);
                BeginSpellCastAutoPlace(view, card, mode);
                return;
            }
            if (CostDerivationService.GetModeCount(data) >= 2)
            {
                PromptModeThenDragSummon(fan, view, card, hitCell).Forget();
                return;
            }
            DragSummonFlow(fan, view, card, 0, hitCell);
        }

        /// <summary>多模式永久物拖拽：Region 选模式（选完才回手；取消=放置作废卡在手）→钉格召唤。</summary>
        private async UniTaskVoid PromptModeThenDragSummon(HandFanCard fan, BattleCardView view, Card card, (int x, int z)? hitCell)
        {
            var data = DataOf(view);
            var labels = FindChoiceLabels(data);
            int modeCount = Math.Max(2, CostDerivationService.GetModeCount(data));
            var options = new List<string>();
            for (int i = 0; i < modeCount; i++)
            {
                string name = i < labels.Count && !string.IsNullOrEmpty(labels[i]) ? labels[i] : $"模式 {i + 1}";
                options.Add($"{name}（费用 {CostText(LocalCostOf(view, i))}）");
            }
            _selfFan.RestoreDragCard(fan, false); // 选模式期卡回手（Region 面板展开扇可读）
            int? picked = await PickRegionOptionAsync("选择模式", options);
            if (picked == null) return;
            DragSummonFlow(fan, view, card, picked.Value, hitCell);
        }

        /// <summary>拖拽召唤（生物/结界）：必须命中**空单位格**才落位（用户 2026-11-15：未选中正确位置=取消，
        /// 不再自动 first-free）；费用/满区拒绝=toast+回手。</summary>
        private void DragSummonFlow(HandFanCard fan, BattleCardView view, Card card, int modeIndex, (int x, int z)? hitCell)
        {
            if (Core == null || !GameActions.CanAffordCast(Core, P1, card, modeIndex))
            {
                _toast.Show("费用不足——该分支不可发动");
                _selfFan.RestoreDragCard(fan, false);
                return;
            }
            var board = _ctrl?.Board;
            if (board == null) { _selfFan.RestoreDragCard(fan, false); return; }
            // 2026-12-03 场地概念移除：拖拽召唤统一要求空单位格。
            (int x, int z) cell = (-1, -1);
            if (hitCell.HasValue)
            {
                var hc = hitCell.Value;
                foreach (var u in BoardLayout.UnitCells(0))
                    if (u.x == hc.x && u.z == hc.z && board.CardAt(hc.x, hc.z) == null)
                    { cell = hc; break; }
            }
            if (cell.x < 0)
            {
                _toast.Show("请拖到空的单位格——未选中正确位置，已取消");
                _selfFan.RestoreDragCard(fan, false);
                return;
            }
            _choreo?.CancelTargeting();
            _pendingPins[card.RuntimeId] = cell;
            Debug.Log($"[HandDrag] drop field({cell.x},{cell.z})：{view.Name}（空单位格落位）");
            _selfFan.RestoreDragCard(fan, false);
            PlayCardFinal(view, null, modeIndex);
        }
    }
}
