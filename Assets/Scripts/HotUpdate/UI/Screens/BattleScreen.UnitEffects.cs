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
    /// BattleScreen·单位效果发动：可发动效果/待领奖缓存、点击发动与异步结算。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        /// <summary>结算期召唤落位窗在途（2026-12-14）：同一时刻只开一个；嵌套触发=回落默认计划，
        /// 避免两个落位窗互相抢 CellPicker/Region。</summary>
        private bool _summonPlacementInFlight;

        /// <summary>单位可发动效果清单（三键高亮/点击单源）：引擎效果定义中时机=主动两档
        ///（Activate_Active/Activate_Instant——响应式 Activate_Response 归响应窗口不在此口）。
        /// CoreCard 缺（网络模式/异常数据）=空。</summary>
        private static List<EffectDefinition> UnitActivatedEffects(BattleCardView card)
        {
            if (card?.CoreCard == null) return new List<EffectDefinition>();
            // 建筑禁主动（2026-12-03 用户确认）：来源闸镜像——防御旧数据/运行时改写，不亮死按钮。
            if (CardCore.Attribute.CounterRules.UsesDurabilityEconomy(card.CoreCard))
                return new List<EffectDefinition>();
            return GameActions.GetCardEffectDefinitions(card.CoreCard)
                .Where(d => d != null
                    && (d.TriggerTiming == TriggerTiming.Activate_Active
                        || d.TriggerTiming == TriggerTiming.Activate_Instant))
                .ToList();
        }

        /// <summary>格前【发动效果】键点击（2026-10-15 三键改版：单位由参数直给，原头顶按钮路由退役）：
        /// 待发优先（2026-10-20 主动运势两段式：第一次点击=掷骰入待发，第二次点击=发动待发）——
        /// 有待发奖励时不再与主动效果混选：单个直达发动、多个只在待发里择一；无待发才走主动效果
        /// （掷骰后生物已横置，本回合再掷被 ActivateEffect 横置闸拒，(本回合0/1) 闭环）。
        /// 目标不在此弹——引擎结算期反问经 TargetSelectionService（Current=RegionTargetSelector）
        /// 弹 Region 选卡面板。门禁时点/优先权/费用/横置/耐久全在 GameActions.ActivateEffect 裁决，
        /// 拒绝 toast。</summary>
        private async UniTaskVoid OnClickUnitEffectButton(BattleCardView card)
        {
            if (card?.CoreCard == null) return;
            if (IsTargetSelecting()) return; // 选择期点击=目标语义（两语义裁定）
            if (!GateMyMain()) return;
            var defs = UnitActivatedEffects(card);
            var pendings = PendingRewardsOf(card.CoreCard); // 待发主动奖励（自由分支·2026-10-20）
            if (pendings.Count > 0)
            {
                if (pendings.Count == 1)
                {
                    ActivatePendingReward(pendings[0]);
                    return;
                }
                var popts = new List<string>(pendings.Count);
                foreach (var pe in pendings)
                    popts.Add((string.IsNullOrEmpty(pe.Effect?.DisplayName) ? "待发奖励" : pe.Effect.DisplayName)
                              + "（奖励待发）");
                int? pp = await PickRegionOptionAsync("选择待发奖励", popts);
                if (pp == null || pp.Value < 0 || pp.Value >= pendings.Count) return;
                ActivatePendingReward(pendings[pp.Value]);
                return;
            }
            if (defs.Count == 0) return;
            if (defs.Count == 1)
            {
                await ActivateUnitEffectAsync(card, defs[0]);
                return;
            }

            var options = new List<string>(defs.Count);
            for (int i = 0; i < defs.Count; i++)
                options.Add(string.IsNullOrEmpty(defs[i].DisplayName) ? $"主动效果 {i + 1}" : defs[i].DisplayName);
            int? picked = await PickRegionOptionAsync("选择效果", options);
            if (picked == null) return;
            if (picked.Value < 0 || picked.Value >= defs.Count) return;
            await ActivateUnitEffectAsync(card, defs[picked.Value]);
        }

        /// <summary>该卡的待发主动奖励（BRANCH_REWARD·自由分支 tactivate=2 条件达成入队）：
        /// 发动键点亮与点击分流共用。速度门深判定留引擎（PlayerActivateVoluntary 裁决）。</summary>
        private List<PendingEffect> PendingRewardsOf(Card card)
        {
            var list = new List<PendingEffect>();
            if (card == null || Core?.StackEngine == null || P1 == null) return list;
            var activatable = Core.StackEngine.GetActivatableVoluntaryEffects(P1);
            foreach (var pe in activatable)
                if (pe != null && ReferenceEquals(pe.Source, card)) list.Add(pe);
            return list;
        }

        /// <summary>发动待发主动奖励（2026-10-20 自由分支定案）：入栈后走响应窗泵（对手可连锁；
        /// 无候选自动双 Pass 结算——技能发动同款）。速度门被拒回插队列不丢。</summary>
        private void ActivatePendingReward(PendingEffect pe)
        {
            var name = pe?.Effect?.DisplayName ?? "待发奖励";
            Debug.Log($"[BattleScreen] 待发奖励发动：{name}");
            bool ok = Core != null && Core.StackEngine.PlayerActivateVoluntary(pe);
            if (!ok) _toast.Show("发动入栈被拒（速度门/结算中）"); // 2026-11-03 失败提示细化：待发奖励唯一拒绝口=速度门
            else _ctrl.SettleResponseWindow().Forget();
            RefreshField();
        }

        /// <summary>结算期召唤落位（2026-12-14 用户定案）：SummonTokenHandler.ExecuteAsync 在触发式/
        /// 奖励式召唤（无声明期计划）时回调——**等同手卡召唤生物的选格**：直接开 BattleCellPicker，
        /// 无入口菜单、不可取消/回退（右键/ESC=自动落位），战场满=直接进除外区（2026-12-25 墓地移除）。返回 SummonPlacementPlan；
        /// null=取消/无棋盘（引擎回落默认计划）。非己方控制者=null（对手/AI 召唤照默认）。</summary>
        private async UniTask<SummonPlacementPlan> PickSummonPlacementForEffectAsync(EffectExecutionContext context, int count)
        {
            if (context?.Controller == null || context.Controller != P1) return null;
            if (_summonPlacementInFlight) return null; // 嵌套触发：不叠窗，回落默认计划
            _summonPlacementInFlight = true;
            try
            {
                var source = context.Source as Card ?? context.CastCard;
                var plan = await PickSummonCellForEffectAsync(source, count);
                if (plan != null) return plan; // 玩家点了格，或满场=Grave 计划（直送除外区）
                var board = _ctrl?.Board;
                if (board == null) return null;
                var free = GameBoard.SummonPlacementRules.FreeCells(board, P1);
                if (free.Count == 0) return SummonPlacementPlan.Grave(); // 满场：触发式召唤也直进除外区（Grave=CardCore 命名沿用）
                return new SummonPlacementPlan
                {
                    Cells = GameBoard.SummonPlacementRules.BuildAnchorPlan(board, P1, free[0], count),
                }; // 不选/右键=自动落位（不可取消）
            }
            finally
            {
                _summonPlacementInFlight = false;
            }
        }

        /// <summary>发动单位主动效果（本地局）：入栈后无响应候选自动双 Pass（技能发动同款）；
        /// 生物横置/建筑耐久消耗随 RefreshField 对账刷新。
        /// 2026-11-14 动态数量：含动态原子的效果发动前先选目标（1..候选数，可取消=不发动），
        /// 选中数量随 ActivateEffect 落原子——结算扣费 base×N、执行按 N 消费预选。</summary>
        private async UniTask ActivateUnitEffectAsync(BattleCardView card, EffectDefinition def)
        {
            List<Entity> targets = null;
            List<int> dynamicCounts = null;
            InteractionParams summonInteraction = null;
            // 发动前选目标（2026-11-14 动态数量 / 2026-11-20 无域可声明原子 / v20 召唤落位）：
            // 与英雄技能同口径——动态数量（-3）与无域牺牲/蛰伏（-1）都必须在声明期收目标，
            // 否则结算拿到空目标 = 只扣费不生效；可取消=不发动（不扣费）。
            if (def != null && (CardCore.CostDerivationService.HasDynamicAtom(def)
                                || CardCore.Attribute.EffectHandlerRegistry.HasNoDomainDeclarable(def)
                                || GameActions.MainSummonCount(def) > 0))
            {
                var decl = await GameActions.CollectEffectDeclarationTargetsAsync(def, card.CoreCard, P1);
                if (decl == null || decl.Blocked)
                {
                    _toast.Show(decl != null ? decl.BlockReason : "已取消发动（目标选择取消）");
                    RefreshField();
                    return;
                }
                // v20 召唤落位（计划 §3.2）：效果含召唤原子（如战斗母巢主动召唤）→ 逐只点选
                ///（取消=不发动——0 事件/0 费；确认才带 Interaction 发动发事件）
                int summonCount = GameActions.MainSummonCount(def);
                if (summonCount > 0)
                {
                    var plan = await PickSummonPlacementAsync(card.CoreCard, summonCount);
                    if (plan == null) { _toast.Show("已取消发动（落位取消）"); RefreshField(); return; }
                    summonInteraction = new InteractionParams
                    {
                        SummonCells = plan.ToGrave ? null : plan.Cells,
                        SummonToExile = plan.ToGrave,
                    };
                }
                targets = decl.Targets;
                dynamicCounts = decl.DynamicCounts;
                CardCore.CostDerivationService.ApplyDynamicCounts(def, dynamicCounts);
            }
            Debug.Log($"[BattleScreen] 单位效果发动：{card.Name}（{card.CardId}）→ {def.DisplayName ?? def.Id}");
            // v20：interaction=召唤落位计划（随发动入栈，结算期 SummonTokenHandler 逐只按序消费）
            bool ok = GameActions.ActivateEffect(Core, P1, def, card.CoreCard, targets, dynamicCounts, 0, summonInteraction, out var activateReason);
            if (!ok) _toast.Show(activateReason ?? "无法发动（费用/横置/耐久/阶段门禁）"); // 引擎真因（2026-11-03 失败提示细化）
            else _ctrl.SettleResponseWindow().Forget();
            RefreshField();
        }
    }
}
