using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;

namespace CardCore.Network
{
    /// <summary>
    /// 引擎反问的网络实现（M1 协议）：TargetSelectionService.Current = 本实例时，
    /// 引擎的全部结算期交互（目标选择/抉择/弃牌…）转为 MsgSelectRequest 下发
    /// 到 Chooser 座位的客户端，await 客户端回传的 MsgSelectResponse。
    ///
    /// - 生命周期：requestId 自增关联 Dictionary&lt;int, UniTaskCompletionSource&gt;；
    ///   会话层收到 SelectResponse 后调 TryComplete 路由回引擎 await 点。
    /// - 发送通道：SendAsync 委托由宿主注入（M2 真服务器 = TCP 出队；M1 回环 = 同步内联）。
    /// - 超时：引擎侧 GraceSeconds 安全网原样生效（UI 任务 vs 引擎兜底竞速）——
    ///   网络环境下的超时代打策略即"引擎 AutoSelect 兜底"，M4 再做服务器侧主动代打。
    /// - 线程：M1/M2 定案服务器单逻辑线程驱动，无锁；跨线程化前须加同步（届时随 M2 收口）。
    /// - 越界/超量索引：不在本类校验——RequestAsync 的 MapIndices + ShapePicked 收口（去重截断；不可取消的
    ///   请求不足 MinCount 自动补齐——选择方无法借应答取消别人的发动）。
    /// - 文本反问（2026-10-31 阶段C）：同构第二条通道 MsgTextRequest/MsgTextResponse
    ///   （_pendingText；卡名宣言等开放集输入），超时/取消=null=效果不结算。
    /// </summary>
    public sealed class NetworkTargetSelector : ITargetSelectorEx
    {
        private int _nextRequestId;

        /// <summary>目标反问在途表：RequestId → (TCS, ChooserSeat)。ChooserSeat = 该谁来选（请求的 Chooser 的引擎座位），
        /// 供 <see cref="TryComplete(MsgSelectResponse, int, out string)"/> 做服务端座位校验。</summary>
        private readonly Dictionary<int, (UniTaskCompletionSource<List<int>> tcs, int chooserSeat)> _pending =
            new Dictionary<int, (UniTaskCompletionSource<List<int>>, int)>();

        /// <summary>文本反问在途表（2026-10-31 阶段C）：RequestId → (TCS, MaxLen, ChooserSeat)——
        /// MaxLen/ChooserSeat 随表携带，供 TryCompleteText 做服务端校验（观战应答回绝、长度超限/错座应答拒绝，
        /// 后两者按取消 null 收口——效果不结算）。</summary>
        private readonly Dictionary<int, (UniTaskCompletionSource<string> tcs, int maxLen, int chooserSeat)> _pendingText =
            new Dictionary<int, (UniTaskCompletionSource<string>, int, int)>();

        /// <summary>反问请求发送通道（宿主注入）。抛异常视为本轮反问失败——引擎兜底 AutoSelect。</summary>
        public Func<MsgSelectRequest, UniTask> SendAsync { get; set; }

        /// <summary>文本反问请求发送通道（宿主注入）。null=宿主未接线——回落 defaultValue（AI 口径）。</summary>
        public Func<MsgTextRequest, UniTask> SendTextAsync { get; set; }

        /// <summary>挂载到引擎（TargetSelectionService.Current = 本实例）。装/卸由宿主管理。</summary>
        public void Attach() => TargetSelectionService.Current = this;

        /// <summary>卸载（恢复 headless 自动选择路径）。</summary>
        public void Detach()
        {
            if (ReferenceEquals(TargetSelectionService.Current, this))
                TargetSelectionService.Current = null;
        }

        /// <summary>会话层收到 MsgSelectResponse 后调用：唤醒对应引擎 await 点。
        /// 座位校验（2026-12-13 用户定案：效果目标由发动方自己选、代价目标由对手选——**谁来选由请求的 Chooser 决定**）：
        /// 应答座位与请求的 ChooserSeat 都已知且不一致 = 错座应答（对手代选）——**忽略**：在途条目保留，该答的座位
        /// 仍可作答，超时照旧回落引擎 AutoSelect（合法列表自动取）。错误应答不得替别人做决定，也不得触发自动选。
        /// fromSeat&lt;0 = 宿主内部代答（无座位重载），不校验。
        /// 返回是否命中并消费在途条目；未消费时 reject 带可诊断文案（未知 RequestId = null，由会话层按原口径回执）。</summary>
        public bool TryComplete(MsgSelectResponse response, int fromSeat, out string reject)
        {
            reject = null;
            if (response == null) return false;
            if (!_pending.TryGetValue(response.RequestId, out var entry)) return false;
            if (fromSeat >= 0 && entry.chooserSeat >= 0 && fromSeat != entry.chooserSeat)
            {
                reject = $"错座应答已忽略：Request {response.RequestId} 应由座位 {entry.chooserSeat} 作答（来自座位 {fromSeat}）";
                return false; // 条目保留：等该答的座位
            }
            _pending.Remove(response.RequestId);
            var indices = response.Indices?.ToList() ?? new List<int>();
            entry.tcs.TrySetResult(indices);
            return true;
        }

        /// <summary>无座位信息的完成口（宿主内部代答/单测）：不校验座位。</summary>
        public bool TryComplete(MsgSelectResponse response) => TryComplete(response, -1, out _);

        /// <summary>会话层收到 MsgTextResponse 后调用（2026-10-31 阶段C）。
        /// 观战/未入座应答（fromSeat&lt;0）与**已入座的错座应答**：一律回绝且不消费在途条目（2026-12-13 用户定案
        /// 「拒观战应答」「代价选取者不能取消效果发动」）——该答的宣告座位仍可作答，超时照旧按取消；reject 带可诊断文案。
        /// 宣告座位自己的文本超长：按取消 null 收口（效果不结算、费用不退）——既有口径。
        /// 返回是否命中并消费在途条目；false 且 reject=null 表示迟到/未知 RequestId（会话层按原口径回执）。</summary>
        public bool TryCompleteText(MsgTextResponse response, int fromSeat, out string reject)
        {
            reject = null;
            if (response == null) return false;
            if (!_pendingText.TryGetValue(response.RequestId, out var entry)) return false;
            if (fromSeat < 0)
            {
                reject = $"观战/未入座连接不能应答文本反问（Request {response.RequestId}）";
                return false; // 条目保留：等宣告座位
            }
            if (entry.chooserSeat >= 0 && fromSeat != entry.chooserSeat)
            {
                // 错座应答（2026-12-13 用户定案「代价选取者不能取消效果发动」的同一口径：别人的应答既不能替答、
                // 也不能取消）——忽略，条目保留等宣告座位；超时照旧按取消（宣告座位自己的超时）。旧口径=按取消收口，
                // 对手一条应答即可作废别人的宣言。
                reject = $"错座应答已忽略：Request {response.RequestId} 应由座位 {entry.chooserSeat} 作答（来自座位 {fromSeat}）";
                return false;
            }
            _pendingText.Remove(response.RequestId);
            string text = response.Text?.Trim();
            if (text != null && entry.maxLen > 0 && text.Length > entry.maxLen)
                text = null; // 超长拒绝：按取消（长度合法性服务端校验）
            entry.tcs.TrySetResult(string.IsNullOrEmpty(text) ? null : text);
            return true;
        }

        /// <summary>是否有未决反问（M2 服务器快照静默检查：非静默点不取样——半完成结算不快照）。
        /// 与 _pending 全部访问同在逻辑线程（单逻辑线程定案），无锁。文本反问计入同一口径。</summary>
        public bool HasPending => _pending.Count > 0 || _pendingText.Count > 0;

        /// <summary>作废全部未决反问（M2 断线收口）：空索引集完成 → 引擎按空应答回落 AutoSelect，
        /// 防止断线连接的反问永远悬住泵。文本在途一并按取消 null 收口。返回作废条数。逻辑线程调用。</summary>
        public int AbortPending()
        {
            int count = _pending.Count + _pendingText.Count;
            var aborted = _pending.Values.Select(entry => entry.tcs).ToList();
            _pending.Clear();
            foreach (var tcs in aborted)
                tcs.TrySetResult(new List<int>());
            var abortedText = _pendingText.Values.ToList();
            _pendingText.Clear();
            foreach (var entry in abortedText)
                entry.tcs.TrySetResult(null);
            return count;
        }

        /// <summary>实体反问：完整请求（含 Candidates 引用）下发，await 客户端索引集。
        /// timeoutSeconds = 有效决策窗口（2026-09-24 竞速归属修订）——**超时竞速在本类内部自持并自清理**：
        /// 外层 RequestAsync 曾用 WhenAny 抛弃本方法的 await，grace 胜出后 _pending 条目残留 →
        /// HasPending 卡真 → 服务器快照取样/End 折返整局冻结（客户端表现为"选了没反应、手牌不刷新"）。
        /// 超时返回 null（外层 AutoSelect 兜底）；迟到应答命中已移除条目会得"未知 RequestId"回执（可诊断、无副作用）。</summary>
        public async UniTask<List<int>> SelectAsync(TargetSelectionRequest request, IReadOnlyList<string> labels,
            float timeoutSeconds)
        {
            if (request == null || labels == null) return null;

            var msg = new MsgSelectRequest
            {
                RequestId = ++_nextRequestId,
                ChooserSeat = NetEntityMapper.SeatOf(request.Chooser),
                Title = request.Title,
                Hint = request.Hint,
                AllowCancel = request.AllowCancel,
                TimeoutSeconds = timeoutSeconds, // 有效窗口直传：客户端倒计时=服务器兜底前 1.5s（GraceSeconds）
                Min = request.MinCount,
                Max = request.MaxCount,
                // 2026-09-22 线上去文本：实体反问不传 Labels（卡名客户端按 CardId 查表，应答索引指向
                // Candidates 下标不变）；纯选项反问（Candidates 空，如抉择模式）保留 Labels 作语义载荷
                Labels = request.Candidates.Count > 0 ? Array.Empty<string>() : labels.ToArray(),
                Candidates = request.Candidates.Select(NetEntityMapper.FromEntity).ToArray(),
                // 步5 协议 v10 §3.3：spec 计划关联键显式上送（参照/受体对齐，不靠弹窗顺序）
                SpecKey = request.SpecKey,
            };

            // v20 区域分组（2026-11-15 共享规格 v0.2 §7.2）：共享静态投影（回环验证器同源消费）。
            int[] perm = ApplyZoneGroups(msg, request);

            var tcs = new UniTaskCompletionSource<List<int>>();
            _pending[msg.RequestId] = (tcs, msg.ChooserSeat);

            if (SendAsync == null)
            {
                _pending.Remove(msg.RequestId);
                return null; // 无发送通道：走引擎兜底（等同未注册）
            }

            try
            {
                await SendAsync(msg);
            }
            catch
            {
                _pending.Remove(msg.RequestId);
                return null; // 发送失败：引擎兜底
            }

            // 自超时竞速（+1.5s 宽限对齐外层本地路径）：无论哪边胜出都清 _pending 条目
            var timeoutTask = TideDelay.After(TimeSpan.FromSeconds(timeoutSeconds + GraceSeconds))
                .ContinueWith(() => (List<int>)null);
            var (winIndex, uiResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            _pending.Remove(msg.RequestId);
            return TranslatePicked(winIndex == 0 ? uiResult : null, perm);
        }

        /// <summary>v20 分组投影（2026-11-15 共享规格 v0.2 §7.2——公开静态：回环验证器同源消费）：
        /// 把引擎 TargetZoneGrouping 分组投影成消息侧**连续段**（Label,Start,Count）。引擎候选序
        /// 不重排（规格 §2.5）、组内下标不保证连续（跨域候选可交错）——消息候选按组序重排使段连续
        ///（已连续时=恒等序，字节零差）。改写 msg.Candidates/ZoneGroups；返回 perm
        ///（perm[消息下标]=引擎原下标；无分组=null 恒等）。</summary>
        public static int[] ApplyZoneGroups(MsgSelectRequest msg, TargetSelectionRequest request)
        {
            var groups = request?.ZoneGroups;
            if (msg == null || request?.Candidates == null || request.Candidates.Count == 0
                || groups == null || groups.Count == 0)
                return null;

            var order = new List<int>(request.Candidates.Count);
            var segs = new List<MsgSelectZoneGroup>(groups.Count);
            foreach (var g in groups)
            {
                if (g?.Indices == null || g.Indices.Count == 0) continue;
                int start = order.Count;
                foreach (var i in g.Indices)
                    if (i >= 0 && i < request.Candidates.Count && !order.Contains(i)) order.Add(i);
                if (order.Count > start)
                    segs.Add(new MsgSelectZoneGroup { Label = g.Label, Start = start, Count = order.Count - start });
            }
            if (segs.Count == 0) return null;
            // 兜底：分组未覆盖的候选（不应发生——防御）按原相对序垫尾
            if (order.Count < request.Candidates.Count)
                for (int i = 0; i < request.Candidates.Count; i++)
                    if (!order.Contains(i)) order.Add(i);
            var perm = order.ToArray();
            msg.Candidates = perm.Select(i => NetEntityMapper.FromEntity(request.Candidates[i])).ToArray();
            msg.ZoneGroups = segs.ToArray();
            return perm;
        }

        /// <summary>应答下标翻译（v20 §7.2 配套）：消息下标 → 引擎原下标（perm=null 恒等直通）。</summary>
        public static List<int> TranslatePicked(List<int> picked, int[] perm)
        {
            if (picked == null || perm == null || perm.Length == 0 || picked.Count == 0) return picked;
            var back = new List<int>(picked.Count);
            foreach (var mi in picked)
                if (mi >= 0 && mi < perm.Length) back.Add(perm[mi]);
            return back;
        }

        /// <summary>纯选项反问（抉择/mode）：Candidates 空、min=max=1；负索引=取消/超时（引擎兜底 0）。</summary>
        public async UniTask<int> SelectOneAsync(Player chooser, IReadOnlyList<string> options, string title,
            float timeoutSeconds)
        {
            var request = new TargetSelectionRequest
            {
                Candidates = new List<Entity>(),
                MinCount = 1,
                MaxCount = 1,
                Chooser = chooser,
                Title = title,
                AllowCancel = false,
            };

            var indices = await SelectAsync(request, options, timeoutSeconds);
            if (indices != null && indices.Count > 0)
            {
                int idx = indices[0];
                return idx >= 0 && idx < options.Count ? idx : -1;
            }
            return -1;
        }

        /// <summary>文本反问（2026-10-31 阶段C）：MsgTextRequest 定向下发 ChooserSeat，await 文本应答。
        /// 超时自持自清理（同 SelectAsync 竞速归属）；无发送通道/发送失败 → defaultValue（AI 口径兜底，
        /// 效果照结算——比取消温和，防宿主未接线卡死泵）。null=取消（效果不结算、费用不退）。</summary>
        public async UniTask<string> SelectTextAsync(Player chooser, string title, string defaultValue,
            int maxLen, float timeoutSeconds)
        {
            var msg = new MsgTextRequest
            {
                RequestId = ++_nextRequestId,
                ChooserSeat = NetEntityMapper.SeatOf(chooser),
                Title = title,
                Default = defaultValue,
                MaxLen = maxLen > 0 ? maxLen : 32,
                TimeoutSeconds = timeoutSeconds,
            };

            var tcs = new UniTaskCompletionSource<string>();
            _pendingText[msg.RequestId] = (tcs, msg.MaxLen, msg.ChooserSeat);

            if (SendTextAsync == null)
            {
                _pendingText.Remove(msg.RequestId);
                return defaultValue; // 未接线：AI 口径兜底
            }

            try
            {
                await SendTextAsync(msg);
            }
            catch
            {
                _pendingText.Remove(msg.RequestId);
                return defaultValue; // 发送失败：兜底（非取消——网络层故障不罚玩家）
            }

            var timeoutTask = TideDelay.After(TimeSpan.FromSeconds(timeoutSeconds + GraceSeconds))
                .ContinueWith(() => (string)null);
            var (winIndex, uiResult, _) = await UniTask.WhenAny(tcs.Task, timeoutTask);
            _pendingText.Remove(msg.RequestId);
            return winIndex == 0 ? uiResult : null;
        }

        /// <summary>超时宽限（对齐 TargetSelectionService.GraceSeconds——客户端倒计时先于此到期）。</summary>
        private const float GraceSeconds = 1.5f;

        /// <summary>基接口成员：Ex 消费方不使用（RequestAsync 已分流到 SelectAsync）。</summary>
        public UniTask<List<int>> SelectIndicesAsync(IReadOnlyList<string> labels,
            int min, int max, string title, string hint, bool allowCancel, float timeoutSeconds)
            => throw new NotSupportedException(
                "NetworkTargetSelector 只经 ITargetSelectorEx 消费（RequestAsync 分流）；基接口路径不应到达");
    }
}
