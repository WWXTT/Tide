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

            int[] indices = Array.Empty<int>();
            bool entityRouted = false;
            if (_regionSelector != null && req.Candidates != null && req.Candidates.Length > 0)
            {
                // 候选路由拆分（2026-12-20 与本地 SelectAsync 同口）：玩家候选=战场角色格点选
                //（角色不再伪装成卡面；引擎牌库折叠的区域格同为角色，「角色格即区域格」）；
                // 场上卡=所在格点选；其余（手牌/元素池/除外区等**压缩区域**）=文字行列表。混合请求同窗
                // 双入口，回传=协议候选下标（索引语义不动）。角色伪键基=RoleAimIdBase（uint.MaxValue）同口径。
                // 压缩区域判据（2026-12-20 补充）：客户端无活实体算不了区域，按服务端 ZoneGroups 组标签判
                //——「X战场」「X角色」=盘面格候选，其余组（元素池/手牌/除外区…）恒列表；无分组（旧协议）
                // 回落视图占格表（_units 只含战场单位，口径等价）。箭头起点=本端角色格（网络请求不带
                // PromptSource，效果来源格不可知）。
                bool[] boardCapable = null;
                if (req.ZoneGroups != null && req.ZoneGroups.Length > 0)
                {
                    boardCapable = new bool[options.Count];
                    foreach (var g in req.ZoneGroups)
                    {
                        if (g?.Label == null) continue;
                        bool onBoard = g.Label.EndsWith("战场", StringComparison.Ordinal)
                                       || g.Label.EndsWith("角色", StringComparison.Ordinal);
                        for (int k = 0; k < g.Count; k++)
                        {
                            int idx = g.Start + k;
                            if (idx >= 0 && idx < boardCapable.Length) boardCapable[idx] = onBoard;
                        }
                    }
                }
                var reticles = new (uint id, int x, int z)?[options.Count];
                for (int i = 0; i < options.Count && i < req.Candidates.Length; i++)
                {
                    var candidate = req.Candidates[i];
                    if (candidate == null) continue;
                    if (boardCapable != null && !boardCapable[i]) continue; // 压缩区域候选：列表
                    if (candidate.IsPlayer)
                    {
                        var roleCell = BoardLayout.CharacterCell(candidate.Seat == me ? 0 : 1);
                        reticles[i] = (uint.MaxValue - (uint)i, roleCell.x, roleCell.z);
                    }
                    else if (_field != null && _field.TryGetOnBoardCell(candidate.RuntimeId, out int x, out int z))
                        reticles[i] = (candidate.RuntimeId, x, z);
                }
                var aimOrigin = BoardLayout.CharacterCell(me); // 箭头自本端角色格拉出（效果来源格协议不携带）
                var picked = await _regionSelector.SelectEntityIndicesAsync(options, reticles,
                    Math.Max(1, Math.Min(req.Min, options.Count)),
                    Math.Min(Math.Max(req.Max, 1), options.Count), title, req.Hint, false,
                    req.TimeoutSeconds > 0f ? req.TimeoutSeconds : 60f, aimOrigin);
                indices = picked != null ? picked.ToArray() : Array.Empty<int>();
                entityRouted = true;
            }

            if (!entityRouted && req.Max > 1 && _regionSelector != null)
            {
                var picked = await _regionSelector.SelectIndicesAsync(
                    options, Math.Max(1, Math.Min(req.Min, options.Count)),
                    Math.Min(Math.Max(req.Max, 1), options.Count), title, "", false, 60f);
                indices = picked != null ? picked.ToArray() : Array.Empty<int>();
            }
            else if (!entityRouted)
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
