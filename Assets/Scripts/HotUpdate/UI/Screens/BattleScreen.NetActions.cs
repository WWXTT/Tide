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
    /// BattleScreen·联机单位动作：点单位/选格、攻击、守卫、技能发动、结束回合/让过优先权。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        /// <summary>选格结果包装（AOT 约束：CellOption 是热更 struct——UniTask 泛型参禁热更
        /// struct，引用类型包装走已锚 &lt;object&gt; 共享形态；null=取消）。</summary>
        private sealed class NetCellPick
        {
            public BattleCellPicker.CellOption Opt;
        }

        /// <summary>选格异步包装（2026-10-28 网络放地/永久物选格共用：光圈候选+点格回调）。
        /// 取消=返回 null。</summary>
        private async UniTask<NetCellPick> PickCellAsync(
            Vector3 origin, List<BattleCellPicker.CellOption> options)
        {
            var tcs = new Cysharp.Threading.Tasks.UniTaskCompletionSource<NetCellPick>();
            _cellPicker.Begin(origin, options,
                opt => tcs.TrySetResult(new NetCellPick { Opt = opt }),
                () => tcs.TrySetResult(null));
            return await tcs.Task;
        }

        /// <summary>网络局点己方单位：响应窗口在身=守卫候选；我方主阶段=攻击宣言（Region 选目标——
        /// 3D 寻路箭头选择器依赖本地引擎路径，网络局列表选择）。</summary>
        private void NetUnitClick(BattleCardView card)
        {
            var d = _view;
            if (_gameEnded || d == null) return;
            if (d.StackNotEmpty && d.MyPriority)
            {
                NetGuardFlowAsync(card).Forget();
                return;
            }
            if (!d.MyTurn || d.Phase != PhaseType.Main)
            {
                _toast.Show(!d.MyTurn ? "对手回合，暂不可操作" : "当前不是主要阶段");
                return;
            }
            if (card.IsTapped) { _toast.Show("该单位已横置"); return; }
            if (card.CoreCard is Card netUnitCard && !netUnitCard.HasAttackAbility())
            { _toast.Show("该单位不具备攻击能力"); return; } // 无攻资格预检（2026-11-06 opt-in）：点击即提示，不进选目标
            if (card.Runtime != null && card.Runtime.Power <= 0) { _toast.Show("该单位攻击力为 0"); return; }
            NetAttackFlowAsync(card).Forget();
        }

        private async UniTaskVoid NetAttackFlowAsync(BattleCardView card)
        {
            var d = _view;
            var options = new List<string> { "对方角色" };
            var targets = new List<NetEntityRef>
            {
                new NetEntityRef { Seat = 1 - d.NetViewerSeat, IsPlayer = true },
            };
            foreach (var u in d.OppUnits)
            {
                if (u == null) continue;
                options.Add(u.Name);
                targets.Add(new NetEntityRef
                {
                    RuntimeId = u.RuntimeId,
                    CardId = u.CardId,
                    Seat = 1 - d.NetViewerSeat,
                    IsPlayer = false,
                });
            }
            int? picked = await PickRegionOptionAsync("选择攻击目标", options);
            if (picked == null) return;
            _netClient.Send(NetworkMessageType.IntentDeclareAttack, new MsgIntentDeclareAttack
            {
                Attacker = new NetEntityRef
                {
                    RuntimeId = card.RuntimeId,
                    CardId = card.CardId,
                    Seat = d.NetViewerSeat,
                    IsPlayer = false,
                },
                Target = targets[picked.Value],
            });
        }

        /// <summary>网络守卫：守卫对象=栈上的攻击宣言（StackObjectType==AttackDeclaration，Source=攻击者）。</summary>
        private async UniTaskVoid NetGuardFlowAsync(BattleCardView blocker)
        {
            if (blocker.IsTapped) { _toast.Show("该单位已横置（守卫须未横置）"); return; }
            var snap = _netSnapshot;
            if (snap == null) return;
            var options = new List<string>();
            var attackers = new List<NetEntityRef>();
            foreach (var item in snap.StackV2 ?? Array.Empty<StackItemDTO>())
            {
                if (item == null || item.StackObjectType != (int)StackObjectType.AttackDeclaration) continue;
                if (item.Source == null || item.Source.IsPlayer) continue;
                options.Add($"拦截 {BattleView.EntityTextOf(item.Source, snap.ViewerSeat)} 的攻击");
                attackers.Add(item.Source);
            }
            if (options.Count == 0) { _toast.Show("没有可守卫的攻击"); return; }
            int? picked = await PickRegionOptionAsync("选择要守卫的攻击", options);
            if (picked == null) return;
            _netClient.Send(NetworkMessageType.IntentDeclareBlock, new MsgIntentDeclareBlock
            {
                Blocker = new NetEntityRef
                {
                    RuntimeId = blocker.RuntimeId,
                    CardId = blocker.CardId,
                    Seat = snap.ViewerSeat,
                    IsPlayer = false,
                },
                Attacker = attackers[picked.Value],
            });
        }

        /// <summary>网络局英雄技能发动（角色格【发动】键）：多效果 Region 抉择 → intent（服务器横置闸校验）。</summary>
        private async UniTaskVoid NetActivateSkillAsync()
        {
            var d = _view;
            if (_gameEnded || d == null || !d.MyTurn || d.Phase != PhaseType.Main) return;
            var skill = d.Self?.Skill;
            if (skill == null) { _toast.Show("本局无英雄技能"); return; }
            if (skill.IsTapped) { _toast.Show("技能本回合已发动"); return; }

            // 主动效果计数（CardData 口径——与 HeroSkillSystem.SkillEffectsOf 同谓词）；
            // 转换后 def 同序对齐，供抉择文案显示各效果锚价（与引擎现付同源）
            var data = DataOf(skill);
            var defs = data != null ? CardEffectConverter.ConvertAll(data.Effects, data.ID) : null;
            int count = 0;
            var names = new List<string>();
            var fees = new List<string>();
            if (data?.Effects != null)
                foreach (var e in data.Effects)
                {
                    int timing = e?.TriggerTiming ?? -1;
                    if (timing != (int)TriggerTiming.Activate_Active
                        && timing != (int)TriggerTiming.Activate_Instant) continue;
                    string name = string.IsNullOrEmpty(e.DisplayName) ? $"效果 {count + 1}" : e.DisplayName;
                    var def = defs != null && count < defs.Count ? defs[count] : null;
                    names.Add(name);
                    fees.Add(def != null ? SkillFeeZh(def) : "付费");
                    count++;
                }
            if (count == 0) { _toast.Show("技能无可发动效果"); return; }

            int effectIndex = 0;
            if (count > 1)
            {
                var options = new List<string>();
                for (int i = 0; i < names.Count; i++)
                    options.Add($"{names[i]}（{fees[i]}·速度0）");
                int? picked = await PickRegionOptionAsync("选择要发动的效果", options);
                if (picked == null) return;
                effectIndex = picked.Value;
            }
            _netClient.Send(NetworkMessageType.IntentActivateHeroSkill,
                new MsgIntentActivateHeroSkill { EffectIndex = effectIndex });
        }

        /// <summary>网络局结束回合（hud 结束格）。</summary>
        private void NetEndTurn()
        {
            var d = _view;
            if (_gameEnded || d == null) return;
            if (!d.MyTurn) { _toast.Show("对手回合进行中，暂不可结束回合"); return; }
            _netClient.Send<object>(NetworkMessageType.IntentEndTurn, null);
        }

        /// <summary>网络局让行（btn-notchain：响应窗口/优先权在我时让过=PassPriority）。</summary>
        private void NetPassPriority()
            => _netClient.Send<object>(NetworkMessageType.IntentPassPriority, null);

        /// <summary>btn-notchain 分发（2026-10-21 网络复活）：网络局=让过 intent；本地局=决策中枢三义键。</summary>
        private void OnNotChainClick()
        {
            if (NetActive)
            {
                NetPassPriority();
                return;
            }
            _decision.OnNotChainClick();
        }
    }
}
