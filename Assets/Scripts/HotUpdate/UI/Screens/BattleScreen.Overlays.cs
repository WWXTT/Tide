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
    /// BattleScreen·浮层：区域选择面板、信息面板（含地牌页）与牌库预览的开关与刷新。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        private RegionTargetSelector _regionSelector; // 结算期反问选择器（null=自动代选）

        private BattleRegionPanel _regionPanelCtl;    // Region 浏览面板（2026-10-18 拆分·Battle/BattleRegionPanel.cs）

        private BattleInformationPanel _infoCtl;      // Information 区域卡查阅窗（2026-11-03·Battle/BattleInformationPanel.cs）

        private int _deckPreviewOwner = -1;           // 牌库预览条开着的属主（-1=关·2026-10-26 诅咒/祝福标记预览）

        // ---- Region 面板守卫转发（2026-10-18 拆分——本体在 BattleRegionPanel；选择面占用期间
        //      不开关面板=窗口蒸发教训 2026-10-15，守卫留在屏侧因 _regionSelector 是决策流中枢） ----
        private void OpenRegion(RegionKind kind, Player owner)
        {
            if (_regionSelector != null && _regionSelector.IsOpen) return; // 目标选择进行中：Region 被选择面占用
            CloseDeckPreview(); // 预览条与浏览面板互斥（2026-10-26）
            CloseInformation(); // Select 浏览与 Information 同位互斥（2026-11-03）
            _regionPanelCtl?.Open(kind, owner);
        }

        private void CloseRegion()
        {
            if (_regionSelector != null && _regionSelector.IsOpen) return; // 选择进行中（弃牌等反问占用选择面）
            CloseDeckPreview(); // 2026-10-26：预览条随浏览面板同收（棋盘点击路径已在 HandleFieldClick 头收过，此处兜其他调用口）
            _regionPanelCtl?.Close();
        }

        private void RefreshRegion()
        {
            if (_regionSelector != null && _regionSelector.IsOpen) return;
            _regionPanelCtl?.Refresh();
            _infoCtl?.Refresh(); // Information 同步对账（2026-11-03：查看期间区域变动重列）
        }

        // ---- Information 区域查阅窗（2026-11-03 战场UI改版：墓地/除外/有地牌的元素格列卡）----

        /// <summary>区域点击开 Information 的闸：选择面在身且候选条未收起（btn-hide）时不开——
        /// 收起期=玩家正在观察场面，允许查阅（需求6）；3D 接管态点击到不了这里（PollFieldPointer 让路）。</summary>
        private bool InformationAllowed()
            => !(_regionSelector != null && _regionSelector.IsOpen && !_regionSelector.ViewportHidden);

        private void OpenInformation(Zone zone, Player owner)
        {
            if (!InformationAllowed()) return;
            CloseRegion(); // Select 浏览面板与 Information 同位——先收（选择在身时本就开不了浏览）
            _infoCtl?.OpenZone(zone, owner, owner != P1);
        }

        private void OpenInformationLands(int ownerIdx, int x, int z)
        {
            if (!InformationAllowed()) return;
            CloseRegion();
            _infoCtl?.OpenLands(ownerIdx, x, z, ownerIdx != 0);
        }

        /// <summary>Select 占窗（选择/文本/下拉/预览/btn-hide 切回显示）让位回调收口（需求4/7）。</summary>
        private void CloseInformation() => _infoCtl?.Close();

        private List<BattleCardView> LandsOfOwnerIdx(int ownerIdx)
            => ownerIdx == 0 ? _view?.SelfLands : _view?.OppLands;

        // 主动横置地牌（2026-11-15）已按用户要求回退：删除 GateTapLand/TapLandFinal/OnLandQuadClick/
        // GenerateFromLand/FirstUntappedLandAt 两入口；地牌只在付费时由系统自动横置。

        // 长条底板 OnStripClick 随 5 六边形 UI 回退一并删除；点地牌格走 HandleZoneCellClick→OpenInformationLands。

        // FirstUntappedLandAt/【生成】按钮链（2026-11-15 主动产色）已按用户要求回退删除。

        // ---- 牌库标记预览（2026-10-26 诅咒/祝福显示层补充——效果描述不提，纯可见性增强） ----

        private List<Card> MarkedDeckCards(Player owner)
            => BattleHoverInfoProvider.MarkedDeckCardsOf(Core, owner);

        /// <summary>牌库标记常驻氛围对账（ApplyProjection 链）：牌库中存在诅咒/祝福标记卡=对应
        /// 氛围件常亮。幂等全量——事件丢拍自愈，与 SetDeckCount 同生命周期节拍。</summary>
        private void ReconcileDeckMarks()
        {
            if (Core == null) return;
            for (int owner = 0; owner <= 1; owner++)
            {
                var p = owner == 0 ? P1 : P2;
                if (p == null) continue;
                bool curse = false, bless = false;
                var cards = Core.ZoneManager.GetCards(p, Zone.Deck);
                if (cards != null)
                    foreach (var c in cards)
                    {
                        if (c == null) continue;
                        if (!curse && c.GetCounterCount(CounterRules.CurseCounter) > 0) curse = true;
                        else if (!bless && c.GetCounterCount(CounterRules.BlessingCounter) > 0) bless = true;
                    }
                BattleZoneProps.SetDeckMarks(owner, curse, bless);
            }
        }

        /// <summary>打开牌库标记预览条（复用目标选中栏的非交互显示面）：列出该牌库被诅咒/祝福
        /// 标记的卡（ACardView 全卡面+指示物芯片）。空库/无选择器静默不开。</summary>
        private void OpenDeckPreview(int ownerIdx)
        {
            if (_regionSelector != null && BuildDeckPreview(ownerIdx, out var title, out var items))
            {
                _deckPreviewOwner = ownerIdx;
                _regionSelector.ShowPreview(title, items);
            }
        }

        private void CloseDeckPreview()
        {
            if (_deckPreviewOwner < 0) return;
            _deckPreviewOwner = -1;
            _regionSelector?.ClosePreview();
        }

        /// <summary>预览内容装配（标题+卡面）：诅咒在前祝福在后；false=该库无标记卡。</summary>
        private bool BuildDeckPreview(int ownerIdx, out string title, out List<CardOverlayItem> items)
        {
            title = null;
            items = null;
            var owner = ownerIdx == 0 ? P1 : P2;
            var marked = MarkedDeckCards(owner);
            if (owner == null || marked.Count == 0) return false;
            int curse = marked.Count(c => c.GetCounterCount(CounterRules.CurseCounter) > 0);
            items = marked.Select(CardOverlayItem.FromLiveCard).ToList();
            title = $"{(ownerIdx == 0 ? "己方" : "对方")}牌库 · 诅咒 {curse} · 祝福 {marked.Count - curse}";
            return true;
        }
    }
}
