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
    /// BattleScreen·联机房态：行流日志、房态/断线/错误回调、拒牌返回与收尾下线。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ---- 网络局战报行流（2026-11-11 C 案 v15；二期 C 帧化）：服务端 MatchLogRenderer 逐视角
        // 渲染好的最终行——经帧生产者归帧（播放期随帧放行/空闲期即时入列），连锁开合按服务端
        // 旗标、终局收口按 GameOver 旗标（双保险：RoomState Finished / MatchSummary；断线兜底）。

        private void NetOnLogLines(NetLogLine[] lines) => _netSource?.OnLogLines(lines);

        private void NetOnRoomState(MsgRoomState room)
        {
            if (room == null) return;
            if (room.Seed != 0) _log.ShowSeed(room.Seed); // v13：开局定死的实际种子——日志种子行（展示/复制复现）
            // 选卡组相位：服务器权威倒计时整秒校准转发（面板本地走字+此处校准）
            if (room.Phase == (int)NetRoomPhase.DeckSubmit)
                _opening?.NetDeckPanel?.OnServerSeconds(room.DeckPickSecondsLeft);
            // 终局三信号之一：房态 Finished（帧生产者封卷剧本——幂等）。中性文案（2026-11-21 v0.4 §5.4）：
            // 客人端区分不了"对手断线/房主解散"——统一"连接已断开"，胜负归属走 MatchSummary 口径。
            if (room.Phase == (int)NetRoomPhase.Finished)
            {
                _netSource?.OnMatchFinished();
                if (!_gameEnded)
                {
                    _gameEnded = true;
                    MarkGameOverUi("连接已断开——对局已结束（返回主菜单）");
                }
            }
        }

        private void NetOnDisconnected()
        {
            _netSource?.OnMatchFinished(); // 断线=终局信号（剧本保遮蔽版落盘——全量行不再到达）
            if (_gameEnded) return;
            _gameEnded = true;
            // 中性文案（2026-11-21 计划 v0.4 §5.4）：客人端判定不了是"自己断"还是"房主没了"
            // ——不写"对手掉线/重连中"，断开就结束、返回主菜单
            MarkGameOverUi("连接已断开——对局已结束");
        }

        /// <summary>服务器拒绝（2026-11-11 静默死局修复）：DeckSubmit 被拒=本局**永远开不了**
        /// （服务器在等该座位交卡组，而 S7a 已提前提交、五段式跳过选卡面板 → 没有重交入口），
        /// 旧口径只弹一条 toast，停在空战场「双方无手牌、无法推进」且无任何报错。
        /// 收口：明示原因 + 退回大厅重来（本盘连接/服务器出屏 NetShutdown 统一拆除）。
        /// 其余上下文（非法 intent 等）保持原口径：仅 toast。</summary>
        private void NetOnError(MsgError e)
        {
            if (e == null) return;
            // 回合计时（v14）：超时代打属规则内事件，不按「被拒」措辞弹（会被误读成操作违法）
            if (e.Context == "TurnTimeout")
            {
                _toast.Show(e.Reason ?? "回合超时——服务器已代为处理");
                return;
            }
            // 同名光环（2026-12-03 用户定案）：服务器拒绝原因=对局同名闸统一文案——弹窗说明，
            // 与本地 PlayCardFinal 同口径；其余非法 intent 仍走 toast。
            if (!string.IsNullOrEmpty(e.Reason) && e.Reason.Contains(RuleAuraSystem.DuplicatePlayMessage))
            {
                ShowTipPromptAsync(RuleAuraSystem.DuplicatePlayMessage, "知道了", null).Forget();
                return;
            }
            _toast.Show($"被拒（{e.Context}）：{e.Reason}");
            if (e.Context != "DeckSubmit" || _gameEnded) return;
            _gameEnded = true;
            TideLog.Error($"[BattleScreen] 卡组提交被拒（{e.Reason}）——本局无法开局，退回大厅");
            RejectDeckAndBackAsync(e.Reason).Forget();
        }

        private async UniTaskVoid RejectDeckAndBackAsync(string reason)
        {
            _toast.Show($"卡组提交被拒——本局无法开局：{reason}");
            await UniTask.Delay(2500); // 让提示可读再退出（toast 随屏销毁）
            if (!_gameEnded) return;
            Manager.Back();
        }

        /// <summary>网络局收口（OnExit）：拆连接；房主侧会话服务器一并停机（重开=回房间屏重建）；
        /// 瞬态内容覆盖层清空（v11——对手自建内容出索引，默认不显示铁律）。</summary>
        private void NetShutdown()
        {
            _netSource?.OnMatchFinished(); // 剧本封卷兜底（幂等——行流旗标/房态已触发则跳过）
            _netSource = null;
            if (_netClient != null)
            {
                _netClient.OnSnapshot -= NetOnSnapshot;
                _netClient.OnLogBatch -= NetOnLogLines; // v15 C 案：行流退订
                _netClient.OnEventBatch -= NetOnEvents; // 二期 C：FxOnly 事件退订
                _netClient.OnLogFull -= NetOnLogFull;   // 二期 C：全量行退订
                _netClient.OnSelectRequest -= NetOnSelectRequest;
                _netClient.OnTextRequest -= NetOnTextRequest;
                _netClient.OnRoomState -= NetOnRoomState;
                _netClient.OnManifest -= NetOnManifest;
                _netClient.OnMatchSummary -= NetOnMatchSummary;
                _netClient.OnError -= NetOnError; // 2026-11-11 补漏：九订八退残留（此前靠 Close 兜底）
                _netClient.OnDisconnected -= NetOnDisconnected;
                NetClientRuntime.Unbind(_netClient);
                _netClient.Close();
                _netClient = null;
            }
            NetSessionServer.Current?.Stop(); // 房主侧：非 host 为 no-op（Stop 内 Teardown 也清覆盖层）
            TransientNetContent.Clear(); // 纯客人侧兜底（房主已在 TeardownMatch 清过——幂等）
            _netSnapshot = null;
        }
    }
}
