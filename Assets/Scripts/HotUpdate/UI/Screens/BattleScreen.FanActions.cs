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
    /// BattleScreen·手牌动作：落币、用牌、召唤落位窗、移动落点选择与点地牌/单位。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        /// <summary>选格/出牌流程收尾：恢复手牌扇+全量对账（按钮条件/边缘光随刷新重评估）。</summary>
        private void RestoreFan()
        {
            _selfFan?.SetVisible(true);
            RefreshFans();
            RefreshField();
        }

        /// <summary>「放置」点击（2026-10-14 定案）：藏手牌→放地箭头（候选=卡可锁色的落格：
        /// 已有色=色组现格、新色=BoardState 落格预览；高亮按元素色）→确认入池（LandFinal 同源）；
        /// 同格多候选新色=弹现选色窗消歧；取消（右键/ESC/无效格）恢复手牌。</summary>
        private void OnFanPlaceLand(HandFanCard fan)
        {
            if (NetActive) { NetOnFanPlaceLand(fan); return; } // 网络局：锁色选择+intent 上行
            if (!GateFanMyMain()) return;
            var card = FanCardOf(fan);
            if (card == null) return;
            if (Core?.ElementPool == null || !ElementPoolSystem.CanPlaceAsLand(Core, card, P1))
                return;

            var choices = ElementPoolSystem.GetLandColorChoices(card);
            if (choices.Count == 0) { _toast.Show("该卡无可锁定产色（无费用元素/纯黑白不可作地牌）"); return; }

            var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(card), card, false);
            var board = _ctrl?.Board;
            if (board == null) return;

            // 候选格（cell → 候选色集）：确定性预览——与入池后 AssignLandCells 落格一致
            var cellColors = new Dictionary<(int x, int z), List<ManaType>>();
            var options = new List<BattleCellPicker.CellOption>();
            foreach (var color in choices)
            {
                var cell = ExistingLandCellOf(color) ?? board.PreviewLandCell(P1, color);
                if (cell == null) continue;
                if (!cellColors.TryGetValue(cell.Value, out var list))
                {
                    list = new List<ManaType>();
                    cellColors[cell.Value] = list;
                    options.Add(new BattleCellPicker.CellOption { X = cell.Value.x, Z = cell.Value.z, ColorIndex = (int)color });
                }
                list.Add(color);
            }
            if (options.Count == 0) { _toast.Show("地牌行无空位（颜色数超格）"); return; }

            _choreo?.CancelTargeting();
            _selfFan?.SetVisible(false);
            var hero = BoardLayout.CharacterCell(0);
            _cellPicker.Begin(BattleBoardGrid.WorldPositionOf(hero.x, hero.z), options, opt =>
            {
                RestoreFan();
                var colors = cellColors[(opt.X, opt.Z)];
                if (colors.Count == 1)
                {
                    LandFinal(view, colors[0]);
                    return;
                }
                PickLandColorAsync(view, colors).Forget(); // 同格多候选新色：Region 卡牌列表消歧（2026-10-16 弹窗退役）
            }, RestoreFan);
        }

        /// <summary>色 → 现有地牌色组落格（BoardState 反查；无该色组=null）。</summary>
        private (int x, int z)? ExistingLandCellOf(ManaType color)
        {
            var board = _ctrl?.Board;
            if (board == null || Core?.ElementPool == null) return null;
            foreach (var pc in Core.ElementPool.GetPooledCards(P1))
                if (pc?.SourceCard != null && pc.LockedColor == color && board.TryGetCell(pc.SourceCard, out int x, out int z))
                    return (x, z);
            return null;
        }

        /// <summary>「使用」点击（2026-10-14 定案；2026-11-01 抉择上卡·SpUse 退役）：
        /// 奇迹按卡面效果行选中模式直入声明流（模式窗退役）、永久物=模式窗（多模式）→选格、
        /// 生物=直入召唤。</summary>
        private void OnFanUse(HandFanCard fan)
        {
            if (NetActive) { NetOnFanUse(fan); return; } // 网络局：intent 上行（目标结算期反问）
            if (!GateFanMyMain()) return;
            var card = FanCardOf(fan);
            if (card == null) return;
            var data = (card as CardWrapper)?.GetData();
            if (data == null) return;
            var view = BattleView.FromRuntime(SerializableRuntimeCardState.FromCard(card), card, false);

            if (data.Supertype == Cardtype.Spell)
            {
                // 2026-11-01 抉择上卡改版：多主动=卡面效果行直选（HandFanCard.SelectedEffectMode，
                // 默认第一行），不再弹「选择要发动的效果」；单主动恒 0 同链。
                // 费用预检保持（防选完位置目标才被引擎拒），奇迹恒自动落位（B4）。
                int mode = GetModeCount(view) >= 2
                    ? Mathf.Clamp(fan.SelectedEffectMode, 0, GetModeCount(view) - 1)
                    : 0;
                if (Core == null || !Core.ElementPool.CanPayCostWithAutoTap(
                        GameActions.GetCardCost(card, mode), P1))
                {
                    _toast.Show("费用不足——该作用不可发动");
                    return;
                }
                BeginSpellCastAutoPlace(view, card, mode);
                return;
            }
            if (CostDerivationService.GetModeCount(data) >= 2)
            {
                PromptModeThenPickCell(view, card).Forget();
                return;
            }
            SummonFlow(view, card, 0);
        }

        /// <summary>召唤出牌（验费→选格→PlayCardFinal）。
        /// 按 CanAffordCast 全口径验费（含声明承诺）。</summary>
        private void SummonFlow(BattleCardView view, Card card, int modeIndex)
        {
            if (Core == null || !GameActions.CanAffordCast(Core, P1, card, modeIndex))
            {
                _toast.Show("费用不足——该分支不可发动");
                return;
            }
            BeginUseCellPicking(view, card, modeIndex);
        }

        /// <summary>模式窗变体（永久物出牌）：选完模式进入召唤出牌（恒普通召唤）→选格——文案口径同模式窗旧链，
        /// 验费用 CanAffordCast 全口径（含声明承诺；代价补偿不预计算——2026-10-16 恢复旧序）。
        /// 2026-10-16 弹窗退役：选项=Region 面板卡牌列表。</summary>
        private async UniTaskVoid PromptModeThenPickCell(BattleCardView view, Card card)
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
            int? picked = await PickRegionOptionAsync("选择模式", options);
            if (picked == null) return;
            int idx = picked.Value;
            SummonFlow(view, card, idx);
        }

        /// <summary>永久物出牌选格：候选=己方单位区空格（占用=BoardState 现值，含施放占格卡）；
        /// 箭头自角色格拉出（原发动格锚随发动格拆除退役，2026-10-15）。
        /// 确认→登记选格单（PlayCardFinal 声明成功即转 BoardState 钉——施放类型图标与入场转正同钉单源）
        /// →PlayCardFinal（需目标的卡在链内弹目标窗）。取消恢复手牌。</summary>
        private void BeginUseCellPicking(BattleCardView view, Card card, int modeIndex)
        {
            var board = _ctrl?.Board;
            if (board == null) return;

            // 2026-12-03 场地概念移除：不再有场地卡直落场地格分支；所有永久物都走单位区选格。
            var options = new List<BattleCellPicker.CellOption>();
            foreach (var cell in BoardLayout.UnitCells(0))
                if (board.CardAt(cell.x, cell.z) == null)
                    options.Add(new BattleCellPicker.CellOption { X = cell.x, Z = cell.z, ColorIndex = -1 });
            if (options.Count == 0) { _toast.Show("单位区已满——无法打出"); return; }

            _choreo?.CancelTargeting();
            _selfFan?.SetVisible(false);
            var origin = BoardLayout.CharacterCell(0);
            _cellPicker.Begin(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options, opt =>
            {
                RestoreFan();
                _pendingPins[card.RuntimeId] = (opt.X, opt.Z);
                Debug.Log($"[HandPlay] 永久物出牌选格：{view.Name} → ({opt.X},{opt.Z})（声明成功即钉）");
                PlayCardFinal(view, null, modeIndex);
            }, RestoreFan);
        }

        /// <summary>移动原子选格（2026-10-31 场面轴3c MoveUnit）：CellSelectionService 反问桥实现——
        /// 与永久物出牌选格同交互（BattleCellPicker 箭头+候选空格），箭头自待移动单位当前格拉出
        ///（未落格回落角色格）。返回候选表索引（-1=取消）；候选/合法性由 MoveUnitRules 单源筛得。</summary>
        private async UniTask<int> PickMoveDestinationAsync(Card unit, IReadOnlyList<(int x, int z)> cells, string title)
        {
            var options = new List<BattleCellPicker.CellOption>();
            foreach (var c in cells)
                options.Add(new BattleCellPicker.CellOption { X = c.x, Z = c.z, ColorIndex = -1 });

            _choreo?.CancelTargeting();
            _selfFan?.SetVisible(false);
            var origin = BoardLayout.CharacterCell(0);
            if (unit != null && _ctrl?.Board != null && _ctrl.Board.TryGetCell(unit, out int ux, out int uz))
                origin = (ux, uz);
            if (!string.IsNullOrEmpty(title)) _toast.Show(title);

            var done = new UniTaskCompletionSource<int>();
            _cellPicker.Begin(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options, opt =>
            {
                RestoreFan();
                int idx = -1;
                for (int i = 0; i < cells.Count; i++)
                    if (cells[i].x == opt.X && cells[i].z == opt.Z) { idx = i; break; }
                done.TrySetResult(idx);
            }, () => { RestoreFan(); done.TrySetResult(-1); });
            return await done.Task;
        }

        /// <summary>召唤落位多选窗（v20 2026-11-20 计划 §3.2，拍板 §10-3 四语义；2026-12-14 满场直送；
        /// 2026-12-25 定稿版墓地移除→落点改除外区）：
        /// 预检（无棋盘=null 默认计划路径不弹窗；**无空格=Grave 计划**〔CardCore 命名沿用，语义=直进除外区〕——
        /// 按规则直进除外区、不取消召唤/发动；空格不足按可选格数确认，剩余结算期自动补位）→ 入口 Region 三选（逐只点选 /
        /// 自动填充 / **直接进除外区**——2026-12-14 用户定案：不选格、衍生物不占场；取消=null）→
        /// 逐只点选循环（见 PickSummonCellsManuallyAsync）。返回
        /// SummonPlacementPlan（Cells 或 ToGrave=直送除外区）；null=声明期取消（触发式/效果处理中不会返回 null：
        /// 不选/超时=自动落位，不可回退取消——2026-12-14 用户定案）。
        /// 候选/占用=SummonPlacementRules.FreeCells 单源。「窗内常驻按钮条」留 prefab 烘焙后续
        ///（计划 §9 本批不建新 UI——Region 三选 + 右键回退已覆盖 取消/回退/自动填充/直送除外区/确认 五语义，
        /// 交互原语全部复用既有件）。2026-12-13 超长方法拆分：逐只点选循环拆为
        /// PickSummonCellsManuallyAsync，行为不变。</summary>
        private async UniTask<SummonPlacementPlan> PickSummonPlacementAsync(Card source, int count)
        {
            var board = _ctrl?.Board;
            if (board == null) return null; // 无棋盘（纯核心/降级）=默认计划路径不弹窗
            var free = GameBoard.SummonPlacementRules.FreeCells(board, P1);
            if (free.Count == 0)
            {
                // 战场已满（2026-12-14 用户定案；2026-12-25 墓地移除→除外区）：规则=还尝试入场的生物
                // 直接进除外区——不选格、不取消召唤/发动。声明期与触发式共用本口，结算期 SummonToExile 入除外区。
                _toast.Show("战场已满——召唤衍生物直接进入除外区");
                return SummonPlacementPlan.Grave();
            }
            if (free.Count < count)
                _toast.Show($"空格不足（{free.Count}/{count}）——按可选格数确认，剩余只结算期自动补位");
            var layout = BoardLayout.UnitCells(board.PlayerIndex(P1));

            // 入口三选（2026-11-20 拍板 §10-3 + 2026-12-14 直送选项；2026-12-25 落点改除外区）：0=逐只点选 / 1=自动填充 /
            // 2=直接进除外区（不选格——衍生物不占场，按规则/玩家选择落除外区）/ null=取消（声明期）
            int? mode = await PickRegionOptionAsync("召唤落位", new List<string>
            {
                "逐只点选（右键可回退上一只）",
                $"自动填充（按聚集规则落 {Math.Min(count, free.Count)} 只）",
                "直接进除外区（不选格，衍生物不占场）",
            });
            if (mode == null) return null; // 声明期=撤销发动
            if (mode.Value == 2) return SummonPlacementPlan.Grave(); // 2026-12-14：玩家选择直接进除外区（Grave 计划=CardCore 命名沿用）
            if (mode.Value == 1)
            {
                var auto = GameBoard.SummonPlacementRules.BuildAnchorPlan(board, P1, free[0], count);
                return new SummonPlacementPlan { Cells = auto }; // 确定性填充（首空格为锚）——与 LAE 锚点计划同源
            }

            // 逐只点选：循环选满（右键/ESC=回退上一只，首只取消=整窗取消）——语义见 PickSummonCellsManuallyAsync
            var cells = await PickSummonCellsManuallyAsync(source, board, layout, free, count);
            return cells == null ? null : new SummonPlacementPlan { Cells = cells };
        }
        /// <summary>效果处理中的召唤落位（2026-12-14 用户定案）：等同从手卡召唤生物的选格交互——
        /// **直接开 BattleCellPicker 点空格**（无入口菜单、无「逐只点选/自动填充/直送除外区」选项），
        /// **不可取消/回退**：右键/ESC=自动落位（返回 null，调用方回落 BuildAnchorPlan），不中止
        /// 效果结算。战场已满=不弹窗直接进除外区（Grave 计划）。多只=逐只点选（中途右键=剩余全部自动）。
        /// 与声明期 PickSummonPlacementAsync 的分工：声明期可取消发动，本口不可取消。</summary>
        private async UniTask<SummonPlacementPlan> PickSummonCellForEffectAsync(Card source, int count)
        {
            var board = _ctrl?.Board;
            if (board == null) return null;
            var free = GameBoard.SummonPlacementRules.FreeCells(board, P1);
            if (free.Count == 0)
            {
                _toast.Show("战场已满——召唤衍生物直接进入除外区");
                return SummonPlacementPlan.Grave();
            }
            var layout = BoardLayout.UnitCells(board.PlayerIndex(P1));
            var picked = new List<int>();
            int need = Math.Min(count, free.Count);
            while (picked.Count < need)
            {
                var options = new List<BattleCellPicker.CellOption>();
                foreach (var idx in free)
                    if (!picked.Contains(idx))
                        options.Add(new BattleCellPicker.CellOption
                            { X = layout[idx].x, Z = layout[idx].z, ColorIndex = -1 });
                if (options.Count == 0) break; // 防御（need 已钳）

                _toast.Show($"召唤落位：第 {picked.Count + 1}/{need} 只——点空格确认；右键/ESC=自动落位（不可取消）");
                var origin = BoardLayout.CharacterCell(0);
                if (source != null && board.TryGetCell(source, out int sx, out int sz)) origin = (sx, sz);
                var done = new UniTaskCompletionSource<int>();
                _choreo?.CancelTargeting();
                _selfFan?.SetVisible(false);
                _cellPicker.Begin(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options, opt =>
                {
                    RestoreFan();
                    int hit = -1;
                    for (int i = 0; i < layout.Count; i++)
                        if (layout[i].x == opt.X && layout[i].z == opt.Z) { hit = i; break; }
                    done.TrySetResult(hit);
                }, () => { RestoreFan(); done.TrySetResult(-1); });

                int cellIdx = await done.Task;
                if (cellIdx < 0) return null; // 不选/右键=自动落位（效果已进入结算，不可取消）
                picked.Add(cellIdx);
            }
            return new SummonPlacementPlan { Cells = picked };
        }

        /// <summary>召唤落位·逐只点选循环（声明期；复用 PickMoveDestinationAsync 的 TCS 模式）：BattleCellPicker
        /// 逐只续开；右键/ESC=**回退上一只**（首只=取消整窗返回 null）；选满/空格用尽自动确认=确认。
        /// 返回 UnitCells(己方) 下标序列（null=取消）。触发式/效果处理中的落位走
        /// PickSummonCellForEffectAsync（直接选格、不可取消）。
        /// 2026-12-13 超长方法拆分：原 PickSummonPlacementAsync 的「逐只点选循环」段。</summary>
        private async UniTask<List<int>> PickSummonCellsManuallyAsync(Card source, BoardState board,
            IReadOnlyList<(int x, int z)> layout, List<int> free, int count)
        {
            var picked = new List<int>();
            int need = Math.Min(count, free.Count);
            while (picked.Count < need)
            {
                int made = picked.Count;
                var origin = BoardLayout.CharacterCell(0);
                if (source != null && board.TryGetCell(source, out int sx, out int sz)) origin = (sx, sz);
                var options = new List<BattleCellPicker.CellOption>();
                foreach (var idx in free)
                    if (!picked.Contains(idx))
                        options.Add(new BattleCellPicker.CellOption
                            { X = layout[idx].x, Z = layout[idx].z, ColorIndex = -1 });
                if (options.Count == 0) break; // 防御（need 已钳）

                _toast.Show($"召唤落位：第 {made + 1}/{need} 只——点空格确认；右键/ESC=回退上一只（首只=取消）");
                var done = new UniTaskCompletionSource<int>();
                _choreo?.CancelTargeting();
                _selfFan?.SetVisible(false);
                _cellPicker.Begin(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options, opt =>
                {
                    RestoreFan();
                    int hit = -1;
                    for (int i = 0; i < layout.Count; i++)
                        if (layout[i].x == opt.X && layout[i].z == opt.Z) { hit = i; break; }
                    done.TrySetResult(hit);
                }, () => { RestoreFan(); done.TrySetResult(-1); });

                int cellIdx = await done.Task;
                if (cellIdx < 0)
                {
                    if (picked.Count > 0)
                    {
                        picked.RemoveAt(picked.Count - 1);
                        _toast.Show($"已回退上一只（现 {picked.Count}/{need}）——继续选格");
                        continue;
                    }
                    return null; // 首只取消=撤销发动
                }
                picked.Add(cellIdx);
            }
            return picked;
        }

        /// <summary>点我方地牌（2026-10-11 现取现用 → 2026-10-14 按色叠格）：全自动结算口径不变——
        /// 付费时系统按账单自动横置（强制系统动作，无速度交互）。2026-10-16 lbl-toast 定案：
        /// 地牌格介绍属场面信息=hover-info 单源（LandCellInfo 悬停即有，含逐色可用/上限与地牌上限行），
        /// 点击不再写 toast（旧汇总提示会覆盖选择/响应提示位——牛头不对马嘴），留日志取证。</summary>
        private void OnClickMyLand(BattleCardView card)
        {
            if (card == null) return;
            var toks = new List<string>();
            var pv = _view?.Self;
            foreach (var g in (_view?.SelfLands ?? new List<BattleCardView>())
                     .Where(c => c.X == card.X && c.Z == card.Z && c.Runtime != null)
                     .GroupBy(c => c.Runtime.LockedColor))
            {
                int untapped = g.Count(c => !c.IsTapped);
                int wallet = pv != null && g.Key >= 0 && g.Key < pv.WalletByColor.Length ? pv.WalletByColor[g.Key] : 0;
                string color = g.Key >= 0 ? BattleView.ManaZh((ManaType)g.Key) : "?";
                toks.Add($"{color}{untapped + wallet}/{g.Count()}");
            }
            Debug.Log($"[地牌格] {card.Name} 点击：{(toks.Count > 0 ? string.Join("  ", toks) : "暂无地牌")}"
                      + "（逐色可用/上限详情=悬停地牌格 hover-info）");
        }

        /// <summary>点我方单位：3D 寻路箭头选攻击目标（2026-10-13 攻击宣言改版）→ 攻击宣言。
        /// 悬停对方单位/角色格实时画寻路路径（BFS 最短路），点目标=路径固定并回传目标；
        /// 确认后下游宣言链路不变（本地 DeclareAttack+结算 / 网络 intent）。
        /// 取代旧 ShowPickOverlay 列表弹窗（overlay 节点缺失时空转的依赖一并解除）。</summary>
        private void OnClickMyUnit(BattleCardView card)
        {
            if (NetActive) { NetUnitClick(card); return; } // 网络局：守卫/攻击 intent（列表选目标）
            if (!GateMyMain()) return;
            if (card.IsExhausted) { _toast.Show("该单位力竭（体力不足）"); return; }
            if (card.CoreCard is Card unitCard && !unitCard.HasAttackAbility())
            { _toast.Show("该单位不具备攻击能力"); return; } // 无攻资格预检（2026-11-06 opt-in）：点击即提示，不进选目标
            if (card.Runtime != null && card.Runtime.Power <= 0) { _toast.Show("该单位攻击力为 0"); return; }
            if (card.X < 0 || card.Z < 0 || _choreo == null)
            {
                _toast.Show("单位位置未知，无法攻击");
                return;
            }

            _choreo.BeginTargeting(card, target =>
            {
                Entity captured = target != null && target.CoreCard != null ? (Entity)target.CoreCard : P2;
                string attackReason = null; // 预置 null：captured 短路时 out 不赋值（CS0165）
                if (captured == null || !_ctrl.DeclareAttack(P1, card.CoreCard, captured, out attackReason))
                {
                    // 引擎真因（2026-11-03 失败提示细化；教学闸文案在 reason 链首位——旧 AttackFailReason 复算退役）
                    _toast.Show(attackReason ?? "无法对该目标攻击");
                    RefreshLocal();
                    return;
                }
                _ctrl.SettleResponseWindow().Forget();
                RefreshLocal();
            });
        }
    }
}
