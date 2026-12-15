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
    /// BattleScreen·手牌可用性判定：落币/用牌静默闸、当前可施放性评估与闸是否已武装。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        /// <summary>GateFanMyMain 静默版（按钮/边缘光逐帧评估用——不弹 toast）。
        /// 暂停短路（2026-11-21 通用暂停系统）：暂停期按钮全熄（可读提示走 GateMyMain 口）。</summary>
        private bool FanGateQuiet()
        {
            if (BattlePauseBus.Paused) return false;
            if (TutorialGuide.ActionPopupHold) return false; // 操作步弹窗未确认：手牌按钮全熄（费用栏照旧）
            if (_gameEnded || _ctrl == null || Core == null || P1 == null) return false;
            var phase = Core.TurnEngine?.CurrentPhase;
            return _ctrl.TurnPlayer == P1 && phase != null && phase.Phase == PhaseType.Main;
        }

        /// <summary>「放置」按钮条件：可作地牌（ElementPoolSystem.CanPlaceAsLand 唯一判定口：正式三型/非衍生物/
        /// 非临时复制/非抉择/非0费/有可锁产色 + 地牌池有余位；2026-11-17 收口）。
        /// 牌库顶虚拟手牌（2026-10-29 阶段3b）「只可打出」——限手牌区，不放地。</summary>
        private bool FanCanPlaceLand(HandFanCard fan)
        {
            if (!FanGateQuiet()) return false;
            var card = FanCardOf(fan);
            if (card == null || card.GetZone() != Zone.Hand || Core?.ElementPool == null) return false;
            return ElementPoolSystem.CanPlaceAsLand(Core, card, P1);
        }

        /// <summary>「使用」按钮条件（2026-11-01 SpUse 退役·合并口径）：
        /// 普通出牌=任一模式 CanAffordCast（含声明承诺 pending——代价补偿黑/白不预计算垫本卡，
        /// 2026-10-16 恢复旧序）+永久物另需单位区空格（满场不可出）；
        /// 法术多主动（2026-11-01 抉择上卡）：使用钮按卡面效果行选中模式直入施放
        ///（选中行不可付时点击 toast 拒——亮钮条件仍是任一模式可付）。</summary>
        private bool FanCanUse(HandFanCard fan)
        {
            if (!FanGateQuiet()) return false;
            var card = FanCardOf(fan);
            if (card == null) return false;
            return CardCastableNow(card);
        }

        /// <summary>卡当前可发动（无主阶段闸——闸由调用方外置）；法术=可付即可，永久物另需空格。
        /// 2026-12-03 场地概念移除：永久物全部占单位区容量，不再有场地卡豁免。</summary>
        private bool CardCastableNow(Card card)
        {
            if (card == null || Core == null || P1 == null) return false;
            var data = (card as CardWrapper)?.GetData();
            if (data == null) return false;
            int modes = Math.Max(1, CostDerivationService.GetModeCount(data));
            bool ok = false;
            for (int i = 0; i < modes && !ok; i++)
                ok = GameActions.CanAffordCast(Core, P1, card, i);
            if (!ok) return false;
            if (data.Supertype != Cardtype.Spell)
                return Core.ZoneManager.GetCards(P1, Zone.Battlefield).Count < BoardLayout.UnitCells(0).Count;
            return true;
        }

        /// <summary>己方手牌可发动边缘光评估（随 RefreshFans 对账刷新；非主阶段全熄）。
        /// 2026-10-19 分支金圈：可付且卡上有限分支（Gate）条件已达成=金色光圈，
        /// 区别于常规「费用可用」绿（教学二·命运一抽定案）。</summary>
        private void EvaluateFanPlayability()
        {
            if (_selfFan == null || Core == null || P1 == null) return;
            bool gate = FanGateQuiet();
            foreach (var card in Core.ZoneManager.GetCards(P1, Zone.Hand))
            {
                bool castable = gate && CardCastableNow(card);
                _selfFan.SetPlayable(card.RuntimeId, castable, castable && GateArmedNow(card));
            }

            // 牌库顶虚拟手牌（2026-10-29 阶段3b）：发动边缘光随对账刷新（打出后顶牌换新即重评）
            var deckTop = TopDeckVirtualCard();
            if (deckTop != null)
            {
                bool castable = gate && CardCastableNow(deckTop);
                _selfFan.SetPlayable(deckTop.RuntimeId, castable, castable && GateArmedNow(deckTop));
            }

            // 费用常显/展开显示可用按钮（2026-12-14）：随对账同步重评全部手牌（不靠点选触发）。
            _selfFan.RefreshActionButtons();
        }

        /// <summary>卡上有限分支（settle=1 局面门）当前是否达成（金圈判据，2026-10-19 教学二）：
        /// 扫效果原子的槽级 Gate 载荷，逐门预评。2026-11-30 判定迁 BranchConditionEvaluator.
        /// IsGateArmedPreview 单源（Controller 由 P1 改读卡控制者——手牌卡等价；卡面文字着色已于
        /// 2026-11-30 二次定案改固定色，金圈是该判定唯一消费面）；无门/未知条件/不可评估恒 false
        /// （金圈口径收紧 null 不当达成）。</summary>
        private bool GateArmedNow(Card card)
        {
            var data = (card as CardWrapper)?.GetData();
            if (data?.Effects == null) return false;
            foreach (var fx in data.Effects)
            {
                if (fx?.Steps == null) continue;
                foreach (var step in fx.Steps)
                {
                    if (BranchConditionEvaluator.IsGateArmedPreview(card, step?.atomic?.branch) == true)
                        return true;
                }
            }
            return false;
        }
    }
}
