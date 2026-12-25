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
    /// BattleScreen·联机会话：入场上行与下行缓存重放、摘要/快照落地、战报行流与抽象窗。
    /// 出牌住 BattleScreen.NetFan.cs，单位动作住 .NetActions.cs，响应请求住 .NetRespond.cs，房态/断线/收尾住 .NetRoom.cs。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ======================================== 网络模式（2026-10-21 P2P 复活） ========================================
        // 本屏无 BattleController/本地引擎（房主侧引擎也只归服务器泵——UI 一律客户端路径）：
        // 快照 → BuildNet → 投影器 ApplySnapshot（复用全套 3D 对账/信息栏/连锁链渲染）；
        // 交互收口 intent 上行（目标不预收——结算期 SelectRequest 反问回弹，服务器权威候选集）；
        // 反问 = Select 选项列表（实体候选按 CardId 查表渲染卡名）；
        // 表现 MVP = 战报轻日志+浮字级演出（伤害/治疗粒度的 3D 演出接 NetEvent 载荷属后续里程碑）。

        // ---- S7b 卡组摘要窗（2026-11-11 改版：btn-abstract 挪入 log-list content 常驻）----
        // btn-abstract 烘焙常驻日志 content 内（日志展开期间可点）点击=开/收 self/opp-deck-row
        // 两行（deck-row 嵌套实例，烘焙默认隐藏，现为 log-list 直属子级——在 viewport Mask 之外，
        // 面板收起不随高度动画消失，故日志关闭/重开一律自动隐藏：挂 BattleLogController.PanelToggled）。
        // 我方行=本地已提交卡组实时绑；对手行=manifest 9 桶直方图粗化（颜色行空），
        // 终局 MatchSummary 对手卡表揭晓后补全。
        private RectTransform _abstractSelfRow;
        private RectTransform _abstractOppRow;
        private bool _abstractOpen;
        private string _netMyDeckName = "", _netOppDeckName = ""; // BattleEntry 移交快照（行标题）
        private NetFilmSource _netSource; // 联机帧生产者（二期 C：事件/行/快照 → 帧投播放器，玩家座位兼录制）
        /// <summary>网络对局接入（LobbyScreen 移交的连接一次性消费）。观战（NetSpectator）同屏
        /// 走同一路径（viewerSeat=-1 不录制；交互被 MyTurn=false 天然关闭）。</summary>
        /// <remarks>2026-12-13 超长方法拆分：交互接线/帧源接线/事件订阅/五段式开局各拆为下方私有步骤方法，编排按原语句序调用。</remarks>
        private void StartNetFan()
        {
            _netClient = BattleEntry.Client;
            BattleEntry.Client = null;
            if (_netClient == null)
            {
                _toast.Show("网络对局连接缺失——返回主菜单");
                Manager.Back();
                return;
            }

            // 2026-12-13 超长方法拆分：四段步骤见下方私有方法（原语句与注释原样随迁，调用序=原语句序）。
            SetupNetInteractions(); // 反问选择器 + 手牌扇交互 + 联机战报开局复位
            SetupNetFilmSource(); // 联机帧生产者+播放器接线（二期 C；须先于五段式段——spectate 与行标题在此先读）
            SubscribeNetClientEvents(); // NetGameClient 下行事件订阅（订阅序=到达处理序）
            SetupNetStagedOpening(); // 网络五段式开局（S7b 行标题消费+摘要窗+提前提交转正+开场导演）
            // 2026-11-11 交接窗口补投：服务器「卡组到齐即开局」，manifest+首帧快照常在大厅已摘事件、
            // 本屏还没挂事件的过场里到达（事件订阅为空=静默丢弃，本屏此后永等不到开局数据）。
            // 末态缓存（NetGameClient.Last*）在此补投一次；随后等装台完成补刷 3D 字段
            //（首帧对账在棋盘未就绪时会被 Apply 自跳过，且服务器快照只在事件后才重发=不会自愈）。
            ReplayCachedDownlink();
            NetEnsureFieldAppliedAsync().Forget();

            Debug.Log($"[BattleScreen] 网络对局已接入（{_netClient.Remote}）——{(StagedOpeningActive() ? "五段式开局（掷币+选卡组）" : "等待首快照")}");
        }
        /// <summary>接入后交互接线：反问选择器（Select 选项列表，不挂 TargetSelectionService/ResponseWindowService）、
        /// 手牌扇交互（点选制 OwnerSide）、联机战报开局复位。
        /// 2026-12-13 超长方法拆分：原 StartNetFan 的「反问选择器+手牌扇+战报复位」段，语句原样随迁。</summary>
        private void SetupNetInteractions()
        {
            // 反问选择器（Select 选项列表）。不挂 TargetSelectionService/ResponseWindowService：
            // 网络局本端无引擎请求在途；房主侧更不得覆盖 NetRoom 已挂的 NetworkTargetSelector
            //（覆盖=引擎反问改走本地 Region 选择器→读全信息引擎→泄漏+流程错乱）。
            _regionSelector = _selectNode != null
                ? new RegionTargetSelector(_selectNode, BoardCellOf, p => false, RoleCellOf,
                    BuildSelectPrompt, _decision.OnSelectCancel, CloseInformation)
                : null;

            // 手牌扇交互（网络版：可发动性按视图近似评估，真校验交服务器 Error 反馈；
            // SpUse 钩子随 2026-11-01 上卡退役——特殊行可用性并入 CanUse；
            // 2026-11-12 点选制（OwnerSide）：点击选中才亮钮、费用栏常驻、扇外点击收扇）
            _selfFan?.SetInteractions(new FanInteractions
            {
                OwnerSide = true,
                CanUse = NetFanCanUse,
                CanPlaceLand = NetFanCanPlaceLand,
                OnUse = NetOnFanUse,
                OnPlaceLand = NetOnFanPlaceLand,
            });

            _log?.ResetForNetMatch(); // 联机战报开局复位（2026-11-11 C 案：时序态/连锁开合标记——须先于行流到达）
        }
        /// <summary>联机帧生产者+播放器接线（二期 C）：FxOnly 事件+行流+快照 → 帧投 BattlePlayhead，
        /// 玩家座位兼录制剧本（观战 NetSpectator 不录制）。须先于 SetupNetStagedOpening 调用——
        /// spectate 与 _netMyDeckName/_netOppDeckName 在此先行读取（行标题随后在五段式段被一次性消费清空）。
        /// 2026-12-13 超长方法拆分：原 StartNetFan 的「帧生产者+播放器接线」段。</summary>
        private void SetupNetFilmSource()
        {
            // 联机帧生产者+播放器接线（二期 C）：FxOnly 事件+行流+快照 → 帧投 BattlePlayhead（LiveData
            // 与本地实时同播放器/同舞台协议）；节拍取 BattlePacing 快列（回放同列，缺省 350ms/步）+ 联机
            // 积压阈值压缩追帧（缺省 >6）。玩家座位兼录制剧本（观战 NetSpectator 不录制）。
            bool spectate = BattleEntry.NetSpectator;
            _netSource = new NetFilmSource(_director, BattleView.BuildNet, NetApplyView, NetAppendLines,
                spectate ? "" : _netMyDeckName, spectate ? "" : _netOppDeckName, record: !spectate);
            _director.SetLiveSink(new NetStageSink(this));
            _director.SetLivePacing(true); // 联机节拍列：快列 + 零导拍 + 积压压缩（数值在 BattlePacing，低延迟）
        }
        /// <summary>NetGameClient 下行事件订阅（订阅次序保持原样=事件到达处理序）。
        /// 2026-12-13 超长方法拆分：原 StartNetFan 的「事件订阅」段。</summary>
        private void SubscribeNetClientEvents()
        {
            _netClient.OnSnapshot += NetOnSnapshot;
            _netClient.OnLogBatch += NetOnLogLines; // v15 C 案：服务端渲染行流（帧生产者归帧/空闲放出）
            _netClient.OnEventBatch += NetOnEvents; // 二期 B/C：FxOnly 演出事件（帧生产者切步帧）
            _netClient.OnLogFull += NetOnLogFull;   // 二期 B/C：终局全量行（FullText 回填+剧本重写）
            _netClient.OnSelectRequest += NetOnSelectRequest;
            _netClient.OnTextRequest += NetOnTextRequest;
            _netClient.OnRoomState += NetOnRoomState;
            _netClient.OnManifest += NetOnManifest;
            _netClient.OnMatchSummary += NetOnMatchSummary; // v11 终局摘要 → 对局记录
            _netClient.OnError += NetOnError;
            _netClient.OnDisconnected += NetOnDisconnected;
        }
        /// <summary>网络五段式开局段（2026-10-28 开局流程改版）：S7b 摘要窗行标题一次性消费、摘要窗接线、
        /// S7a 提前提交转正、开场导演启动（StagedOpeningActive 不满足则只做消费、等首快照）。
        /// 2026-12-13 超长方法拆分：原 StartNetFan 的「五段式开局」段。</summary>
        private void SetupNetStagedOpening()
        {
            // 网络五段式（2026-10-28 开局流程改版）：就绪开局（DeckSubmit 相位）即战场演出——
            // 地块/角色就位→掷币（服务器权威结果注入/固定模式快进）→网络选卡组面板（30s 服务器
            // 权威倒计时）→确认发 DeckSubmit 握手；对局开始=manifest 校验通过+首快照（既有链路）。
            _netMyDeckName = BattleEntry.NetMyDeckName ?? "";       // S7b 摘要窗行标题（一次性消费）
            _netOppDeckName = BattleEntry.NetOpponentDeckName ?? "";
            BattleEntry.NetMyDeckName = BattleEntry.NetOpponentDeckName = null;
            BattleEntry.NetSpectator = false; // 一次性消费（防跨局残留——观战者进入即复位）
            SetupAbstractWindow(); // 卡组摘要窗（btn-abstract 常驻——点开 self/opp-deck-row）
            if (StagedOpeningActive())
            {
                bool coinAnim = BattleEntry.NetCoinToss; // 一次性消费（防跨局残留，同 Client 口径）
                bool playerFirst = BattleEntry.NetPlayerFirst;
                // S7a：LobbyScreen 相位到达时已提前提交 DeckSubmit——消费标记+提交快照
                //（manifest 回显校验数据就地转正），段四整段跳过（不建 NetDeckPanel/不等待选卡）。
                bool deckSubmitted = BattleEntry.NetDeckSubmitted;
                BattleEntry.NetDeckSubmitted = false; // 一次性消费（防跨局残留）
                if (deckSubmitted && NetDeckSubmit.TakeLast(out var ids, out var tokenIds, out var bindings))
                {
                    _netSubmittedDeckIds = ids;
                    _netSubmittedTokenIds = tokenIds;
                    _netSubmittedTokenBindings = bindings;
                    BindAbstractSelfRow(ids); // S7b 摘要窗我方行（提前提交路径——ids 已在案）
                }
                _opening = new BattleOpeningDirector(() => _running, _field, graduation: false,
                    engage: null, overlayParent: Root,
                    network: true, netPlayerFirst: playerFirst, netCoinAnimation: coinAnim,
                    netEngage: NetEngageStaged,
                    netDeckSubmitted: deckSubmitted);
                _opening.RunAsync().Forget();
            }
        }
        /// <summary>交接窗口补投（2026-11-11）：把 NetGameClient 缓存的 RoomState/Manifest/首快照
        /// 按序喂给本屏已挂的处理器（顺序：房态→清单→快照；清单先到=摘要窗对手行与覆盖层就位）。
        /// 重复应用幂等（清单=回显校验+绑行，快照=全量对账）。</summary>
        private void ReplayCachedDownlink()
        {
            if (_netClient == null) return;
            var room = _netClient.LastRoomState;
            var manifest = _netClient.LastManifest;
            var snap = _netClient.LastSnapshot;
            if (room == null && manifest == null && snap == null) return;
            if (room != null) NetOnRoomState(room);
            if (manifest != null) NetOnManifest(manifest);
            if (snap != null) NetOnSnapshot(snap);
            TideLog.Info($"[BattleScreen] 交接窗口补投：房态={room != null} 清单={manifest != null} 首快照={snap != null}");
        }
        /// <summary>装台完成后的 3D 补刷（2026-11-11）：首帧快照常早于棋盘装台（Apply 自跳过），
        /// 服务器不会再自发快照——这里等 BattleBoardGrid 就绪后把当前视图对账一次。
        /// 幂等（Apply 是全量对账）；30s 等不到装台=放弃。</summary>
        private async UniTaskVoid NetEnsureFieldAppliedAsync()
        {
            float deadline = Time.realtimeSinceStartup + 30f;
            while (_running && Time.realtimeSinceStartup < deadline)
            {
                if (_view != null && BattleBoardGrid.Ready) break;
                await UniTask.Yield();
            }
            if (!_running || _view == null || !BattleBoardGrid.Ready) return;
            _projector.ApplySnapshot(_view);
            RefreshFansNet();
            Debug.Log("[BattleScreen] 网络首帧视图补刷完成（装台后·幂等对账）");
        }
        /// <summary>网络五段式段五（确认出战；S7a 后仅兜底路径可达——提前提交已跳过段四）：
        /// 发送逻辑已平移 NetDeckSubmit.SendRaw（两处共用单源），此处只留提交快照转正+提示。</summary>
        private void NetEngageStaged(string deckName, string[] cardIds, string skillCardId, int skillEffectIndex,
            string[] tokenCardIds, List<DeckTokenBinding> tokenBindings)
        {
            if (_netClient == null || cardIds == null || cardIds.Length == 0) return;
            if (!NetDeckSubmit.SendRaw(_netClient, deckName, cardIds, skillCardId, skillEffectIndex, tokenCardIds, tokenBindings))
                return;
            _netSubmittedDeckIds = cardIds;
            _netSubmittedTokenIds = tokenCardIds;
            _netSubmittedTokenBindings = tokenBindings;
            _netMyDeckName = string.IsNullOrEmpty(deckName) ? "随机预组" : deckName; // S7b 摘要窗行标题
            BindAbstractSelfRow(cardIds);
            _toast.Show("已确认卡组——等待对手与开局…");
        }
        // ======================================== S7b 卡组摘要窗（btn-abstract） ========================================

        /// <summary>摘要窗接线（网络局 StartNetFan / 回放局 StartReplayFan 均可调——2026-11-12
        /// 阶段2 去除「仅网络局」前提）：btn-abstract 点击=开/收 self/opp-deck-row
        ///（deck-row 嵌套实例，烘焙默认隐藏）。2026-11-11 按钮挪入
        /// log-list content 常驻：两行为 log-list 直属子级（Mask 外），日志面板开合（PanelToggled）
        /// 一律重置隐藏——关闭/重开都不复活摘要。</summary>
        private void SetupAbstractWindow()
        {
            var btnNode = UiKit.FindDeep(Root, "btn-abstract");
            var btn = btnNode != null ? btnNode.GetComponentInChildren<UnityEngine.UI.Button>(true) : null;
            if (btn == null)
            {
                Debug.LogError("[BattleScreen] 摘要窗缺节点：btn-abstract（检查 BattleUI.prefab）");
                return;
            }
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(ToggleAbstractWindow);
            _abstractSelfRow = UiKit.FindDeep(Root, "self-deck-row");
            _abstractOppRow = UiKit.FindDeep(Root, "opp-deck-row");
            _abstractOpen = false;
            if (_abstractSelfRow != null) _abstractSelfRow.gameObject.SetActive(false);
            if (_abstractOppRow != null) _abstractOppRow.gameObject.SetActive(false);
            _log.PanelToggled -= HideAbstractWindow; // 幂等订阅（防重入叠挂）
            _log.PanelToggled += HideAbstractWindow;
        }
        private void ToggleAbstractWindow()
        {
            _abstractOpen = !_abstractOpen;
            if (_abstractSelfRow != null) _abstractSelfRow.gameObject.SetActive(_abstractOpen);
            if (_abstractOppRow != null) _abstractOppRow.gameObject.SetActive(_abstractOpen);
        }
        /// <summary>日志关闭/重开自动隐藏双方卡组摘要（2026-11-11 btn-abstract 常驻改版：
        /// 摘要行为 log-list 直属子级、Mask 外，面板收起时不会随高度动画消失——开合切换一律归零）。</summary>
        private void HideAbstractWindow()
        {
            _abstractOpen = false;
            if (_abstractSelfRow != null) _abstractSelfRow.gameObject.SetActive(false);
            if (_abstractOppRow != null) _abstractOppRow.gameObject.SetActive(false);
        }
        /// <summary>摘要窗我方行绑定（S7a 提前提交路径与 NetEngageStaged 兜底路径共用）。</summary>
        private void BindAbstractSelfRow(string[] cardIds)
        {
            if (_abstractSelfRow == null) return;
            CostChartView.BindDeckRow(_abstractSelfRow,
                string.IsNullOrEmpty(_netMyDeckName) ? "我方卡组" : _netMyDeckName, cardIds);
        }
        /// <summary>回放摘要行绑定（2026-11-12 阶段2）：剧本头带卡表走 BindDeckRow，
        /// 旧剧本（null）只填名字+「剧本无卡表」，图表留空——不报错。</summary>
        private void BindAbstractRowsFromFilm(BattleFilm film)
        {
            var h = film?.Header;
            if (h == null) return;
            if (_abstractSelfRow != null)
                CostChartView.BindDeckRow(_abstractSelfRow,
                    (string.IsNullOrEmpty(h.SelfName) ? "我方卡组" : h.SelfName)
                    + (h.SelfCardIds == null ? "（剧本无卡表）" : ""),
                    h.SelfCardIds ?? Array.Empty<string>());
            if (_abstractOppRow != null)
                CostChartView.BindDeckRow(_abstractOppRow,
                    (string.IsNullOrEmpty(h.OppName) ? "对手卡组" : h.OppName)
                    + (h.OppCardIds == null ? "（剧本无卡表）" : ""),
                    h.OppCardIds ?? Array.Empty<string>());
        }
        /// <summary>开局清单到达（双方确认完毕）：校验回显→收口段四面板→对局开始（等首快照）。
        /// v11：对手自建内容（OpponentCards/Effects/Rows）装瞬态覆盖层——快照按 CardId 查表渲染
        /// 对手卡、终局导入对手卡组均有据（本地已有同 ID 跳过；对局结束 NetShutdown 统一清）。</summary>
        private void NetOnManifest(MsgMatchManifest manifest)
        {
            if (manifest == null) return;
            TransientNetContent.Install(manifest.OpponentCards, manifest.OpponentEffects, manifest.OpponentRows);
            // S7b 摘要窗对手行：manifest 9 桶直方图粗化成 4 档（颜色行置空——对手卡表终局才揭晓）
            if (_abstractOppRow != null)
                CostChartView.BindDeckRowHistogram(_abstractOppRow,
                    string.IsNullOrEmpty(_netOppDeckName) ? "对手卡组" : _netOppDeckName,
                    manifest.OpponentCostHistogram);
            if (_netSubmittedDeckIds != null
                && !NetMatchHandshake.VerifyMatchManifest(manifest, _netSubmittedDeckIds,
                    _netSubmittedTokenIds, _netSubmittedTokenBindings, out var reason))
            {
                TideLog.Error($"[BattleScreen] MatchManifest 校验失败：{reason}——退回主菜单");
                _toast.Show($"开局清单校验失败：{reason}");
                Manager.Back();
                return;
            }
            _opening?.NetDeckPanel?.ForceClose(); // 服务器代提/双方已齐——面板收口（不再本地提交）
            Debug.Log($"[BattleScreen] 网络开局清单校验通过（OwnSeat={manifest.OwnSeat}）——对局开始");
        }
        /// <summary>终局摘要到达（2026-11-09 协议 v11 对局记录）：落 EncounterRecord（对手完整卡组+
        /// 自建内容载荷+胜负+服务器渲染战报全文），随云存档同步；对手内容默认不进玩家库——
        /// 「导入对手卡组」在对局记录屏操作（OpponentDeckImporter）。</summary>
        private void NetOnMatchSummary(MsgMatchSummary summary)
        {
            if (summary == null) return;
            var record = new EncounterRecord
            {
                matchId = _netSource != null && !string.IsNullOrEmpty(_netSource.MatchId)
                    ? _netSource.MatchId // 二期 C：本局 id 与剧本共用（复盘入口按 id 命中 Films）
                    : summary.MatchId,  // 兜底（未收到首快照的理论路径——Append 自动生成）
                finishedAtUnix = summary.FinishedAtUnix > 0
                    ? summary.FinishedAtUnix : DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                opponentName = string.IsNullOrEmpty(summary.OpponentName) ? "对手" : summary.OpponentName,
                opponentOpenId = summary.OpponentOpenId ?? "",
                win = summary.Win,
                draw = summary.Draw, // 双杀平局（2026-12-23 P4）
                ownDeckName = summary.OwnDeckName ?? "",
                opponentDeckName = summary.OpponentDeckName ?? "",
                opponentCardIds = summary.OpponentCardIds ?? Array.Empty<string>(),
                opponentSkillCardId = summary.OpponentSkillCardId,
                opponentSkillEffectIndex = summary.OpponentSkillEffectIndex,
                opponentTokenCardIds = summary.OpponentTokenCardIds ?? Array.Empty<string>(),
                opponentTokenBindings = summary.OpponentTokenBindings,
                cards = summary.Cards,
                effects = summary.Effects,
                atomRows = summary.AtomRows,
                log = summary.Log,
            };
            EncounterStore.Append(record);
            // S7b 摘要窗对手行补全：终局对手完整卡表揭晓——颜色分布此时才有据（4 桶费用不变）
            if (_abstractOppRow != null)
                CostChartView.BindDeckRow(_abstractOppRow,
                    string.IsNullOrEmpty(record.opponentDeckName) ? "对手卡组" : record.opponentDeckName,
                    record.opponentCardIds);
            // S8 排位记账：只对 ranked 终局按卡组内容指纹 +1（改卡=指纹变=旧战绩不命中）；
            // 指纹=开局排位时 RankedMatchmaking 定格（普通局/无指纹不记）
            // 平局不记胜负（2026-12-23 P4：双杀=平局，排位表只记胜/负）
            if (summary.Ranked && !summary.Draw && !string.IsNullOrEmpty(RankedMatchmaking.Fingerprint))
            {
                DeckRatingStore.Record(RankedMatchmaking.Fingerprint, summary.Win);
                Debug.Log($"[BattleScreen] 排位战绩已记账（{(summary.Win ? "胜" : "负")}）：{RankedMatchmaking.Fingerprint}");
            }
            Debug.Log($"[BattleScreen] 对局记录已入账：vs {record.opponentName}（{record.opponentDeckName}）——{(record.draw ? "平局" : record.win ? "胜" : "负")}");
        }
        /// <summary>快照到达：交互数据即时更新（反问候选/计时），渲染投帧生产者
        ///（首帧定格视角；播放期暂存待空闲落地——二期 C）。</summary>
        private void NetOnSnapshot(MsgGameStateSync snap)
        {
            if (snap == null) return;
            _netSnapshot = snap;
            // v14 回合计时：服务器给「采样时剩余秒数」，本端按收到时刻本地掉表（补发只在决策点）
            _netTurnSecondsLeft = snap.TurnSecondsLeft;
            _netTurnClockAt = Time.realtimeSinceStartup;
            _netSource?.OnSnapshot(snap);
        }
        /// <summary>快照视图直刷（帧生产者空闲期口——投影器 ApplySnapshot 渲染扇出+双扇对账）。</summary>
        private void NetApplyView(BattleViewData view)
        {
            if (view == null) return;
            _projector.ApplySnapshot(view);
            RefreshFansNet();
        }
        /// <summary>FxOnly 事件批次 → 帧生产者（切步帧/映射演出指令）。</summary>
        private void NetOnEvents(NetEvent[] events) => _netSource?.OnEventBatch(events);
        /// <summary>终局全量行 → 帧生产者（FullText 回填 + 剧本重写）。</summary>
        private void NetOnLogFull(NetLogLine[] lines) => _netSource?.OnLogFull(lines);
        /// <summary>行入列（帧生产者放行口=帧 Lines/空闲期即时）：连锁开合旗标 + 纯入列 + 终局收口。</summary>
        private void NetAppendLines(IReadOnlyList<BattleLogLine> lines)
        {
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line == null || string.IsNullOrEmpty(line.Text)) continue;
                _log.NetChainAutoToggle(
                    (line.Flags & (byte)MatchLogLineFlags.ChainStart) != 0,
                    (line.Flags & (byte)MatchLogLineFlags.ChainEnd) != 0);
                _log.Append(line.Text, string.IsNullOrEmpty(line.Class)
                    ? MatchLogLineStream.ClassOf(line.Kind) : line.Class);
                if ((line.Flags & (byte)MatchLogLineFlags.GameOver) != 0 && !_gameEnded)
                {
                    _gameEnded = true;
                    if (_netSnapshot != null && _netSnapshot.ViewerSeat < 0)
                        MarkGameOverUi($"对局结束——{line.Text}"); // 观战：中立文案（无胜负归属）
                    else
                    {
                        bool win = line.Text.Contains("我方获胜"); // 行文本=本座观侧口径
                        MarkGameOverUi($"{(win ? "胜利" : "失败")}——{line.Text}");
                    }
                }
            }
        }
        /// <summary>可用时间格文案（2026-11-11 v14 服务器权威回合计时）：联机局按服务器剩余秒数
        /// 本地掉表成 m:ss；本地局（∞）/无快照/终局 = 占位。4Hz 由 BattleHudTicker 取用。</summary>
        private string NetTurnClockText()
        {
            if (!NetActive || _netSnapshot == null) return "∞";
            if (_netTurnSecondsLeft < 0) return "—";
            float elapsed = Time.realtimeSinceStartup - _netTurnClockAt;
            int left = Mathf.Max(0, Mathf.CeilToInt(_netTurnSecondsLeft - elapsed));
            return left >= 60 ? $"{left / 60}:{left % 60:00}" : $"{left}s";
        }
    }
}
