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
    /// BattleScreen·联机响应请求：服务器下发的选择请求与文本请求的应答。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ---- 网络局反问（SelectRequest → Region 选项列表 → SelectResponse） ----

        private void NetOnSelectRequest(MsgSelectRequest req)
        {
            if (req == null || !NetActive) return;
            NetSelectAsync(req).Forget();
        }

        private async UniTaskVoid NetSelectAsync(MsgSelectRequest req)
        {
            int me = _view?.NetViewerSeat ?? _netSnapshot?.ViewerSeat ?? 0;
            List<string> options;
            if (req.Candidates != null && req.Candidates.Length > 0)
            {
                // 实体反问：候选按 CardId 查表渲染卡名（Labels 恒空——线上去文本口径）
                options = new List<string>(req.Candidates.Length);
                foreach (var r in req.Candidates)
                    options.Add(BattleView.EntityTextOf(r, me));
            }
            else
            {
                options = req.Labels?.ToList() ?? new List<string>();
            }

            string title = string.IsNullOrWhiteSpace(req.Title) ? "请选择" : req.Title;
            if (options.Count == 0)
            {
                // 空候选（无目标可用等）：直接空应答（引擎 AutoSelect 兜底同口径）
                _netClient.Send(NetworkMessageType.SelectResponse, new MsgSelectResponse
                {
                    RequestId = req.RequestId,
                    Indices = Array.Empty<int>(),
                });
                return;
            }

            int[] indices;
            if (req.Max > 1 && _regionSelector != null)
            {
                var picked = await _regionSelector.SelectIndicesAsync(
                    options, Math.Max(1, Math.Min(req.Min, options.Count)),
                    Math.Min(Math.Max(req.Max, 1), options.Count), title, "", false, 60f);
                indices = picked != null ? picked.ToArray() : Array.Empty<int>();
            }
            else
            {
                int? picked = await PickRegionOptionAsync(title, options);
                indices = picked == null ? Array.Empty<int>() : new[] { picked.Value };
            }
            if (!NetActive) return; // 断线后不再应答
            _netClient.Send(NetworkMessageType.SelectResponse, new MsgSelectResponse
            {
                RequestId = req.RequestId,
                Indices = indices,
            });
        }

        // ---- 网络局文本反问（2026-10-31 阶段C：TextRequest → 模态输入窗 → TextResponse）----

        private void NetOnTextRequest(MsgTextRequest req)
        {
            if (req == null || !NetActive) return;
            NetTextAsync(req).Forget();
        }

        private async UniTaskVoid NetTextAsync(MsgTextRequest req)
        {
            // 本地局同款模态输入窗（RegionTargetSelector.PromptTextAsync——中文输入法随 TMP）；
            // null=取消（Text=null 应答），服务器侧再按长度/座位校验收口
            string text = _regionSelector != null
                ? await _regionSelector.PromptTextAsync(
                    req.Title, req.Default, req.MaxLen, req.TimeoutSeconds > 0f ? req.TimeoutSeconds : 120f)
                : null;
            if (!NetActive) return; // 断线后不再应答
            _netClient.Send(NetworkMessageType.TextResponse, new MsgTextResponse
            {
                RequestId = req.RequestId,
                Text = text,
            });
        }
    }
}
