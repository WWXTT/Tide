using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using CardCore.AI.NeuralEnv;
using CardCore.Editor.Tests;
using CardCore.Network;
using CardCore.Serialization;
using Cysharp.Threading.Tasks;
using SynergyUI;
using MemoryPack;
using UnityEngine;
using UnityEditor;

namespace CardCore.Editor
{
    /// <summary>
    /// 网络协议回环验证（M1）：进程内 SimpleAI vs SimpleAI 一局，验证协议三件套自洽——
    /// ① 事件投影（NetEventProjector）产出完整无损；② 快照（NetSnapshotBuilder）与活体对账；
    /// ③ intent 通道（NetworkIntentApplier）与直调 GameActions 等价；④ 反问回环（ITargetSelectorEx）；
    /// ⑤ 开局握手（NetMatchHandshake：卡组引用闭包校验——缺卡/唯一键超额/原子行摘要漂移/回显篡改拒绝；
    ///   同名卡重复=2026-10-11 构筑规则③合法，2026-10-26 对齐后须通过）；
    /// ⑥ 对局中客人断线判负（2026-12-13 补：NetRoom.OnDisconnect 传引擎座位——两种落座下都是断开方判负、
    ///   留守方胜；见 RunDisconnectSection）。
    /// 全部走真实序列化路径：MemoryPack DTO → NetworkSerializer 信封 → FrameCodec 4B 前缀帧 →
    /// 流式解码（半包/粘包切分）→ 反序列化 → 逐字段深度比较。
    /// 菜单：Tools/网络协议回环验证。
    /// </summary>
    public static class NetProtocolLoopbackVerifier
    {
        private static int _pass;
        private static int _fail;

        private static void Assert(bool condition, string message)
        {
            if (condition) { _pass++; }
            else { _fail++; Debug.LogError($"[NetVerify] FAIL: {message}"); }
        }

        private static void Section(string title)
            => Debug.Log($"[NetVerify] ══ {title} ══");

        [MenuItem("Tools/网络协议回环验证")]
        public static void Run()
        {
            _pass = 0;
            _fail = 0;
            Debug.Log("[NetVerify] 开始：网络协议回环验证（M1）");

            // 网络事件流投影（2026-12-13 定案：单机局不走网络事件投影）：本验证器的整局段与各联机段都直接读
            // 投影缓冲（Events / ErrorCount / WasTruncated），整程显式开启；联机段内通道的 Enable/Disable
            // 与本处嵌套（计数），通道收口不会把投影关掉。跑完成对关闭，不留到编辑器里的单机局。
            NetEventProjector.Enable();
            try
            {
                var deck = AiBattleE2E.LoadStandardDeck();
                if (deck == null || deck.Count == 0)
                {
                    Debug.LogError("[NetVerify] 测试卡缺失（Cards.json 卡池为空——LoadStandardDeck=CardCatalog 全池），中止");
                    return;
                }

                RunFullGameSection(deck);
                RunIntentSection(deck);
                RunSelectorSection(deck);
                RunSelectorSeatGuardSection(deck); // 2026-12-13：目标应答座位校验（错座应答忽略）的回归用例
                RunTextSeatGuardSection(deck);     // 2026-12-13：文本反问观战/错座应答回绝的回归用例
                RunCostAnswerShapingSection(deck); // 2026-12-13：代价目标反问——对手不能借应答取消发动
                RunHandshakeSection();
                // 二期 B（v18 EventFeed）：人类座位/观战=FxOnly（演出白名单子集）——测试钩子已删，
                // 6/7 段断言改为白名单语义 + MatchLogFull 终局全量行；隐藏过滤函数覆盖改走直调取证。
                RunSocketSection();
                RunDisconnectSection(deck); // 2026-12-13：对局中客人断线判负（引擎座位口径）的回归用例
                RunNetFilmSection(); // 二期 C：FxOnly 流 → NetFilmSource 帧生产/行归帧/录制回填（数据层）
                RunPasswordSection();
                RunM3Section();
            }
            catch (Exception ex)
            {
                _fail++;
                Debug.LogError($"[NetVerify] 异常中止：{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            }
            finally
            {
                NetEventProjector.Disable();
            }

            Debug.Log($"[NetVerify] 完成：PASS {_pass} / FAIL {_fail}{(_fail == 0 ? " ✅" : " ❌")}");
        }

        // ============================================================
        // 第一段：整局事件流 + 快照（双 SimpleAI 驱动）
        // ============================================================

        private static void RunFullGameSection(List<CardData> deck)
        {
            Section("1. 整局事件流与快照");

            var core = GameCore.Instance;
            MsgGameStateSync midStackSnapshot = null;

            void OnStackAdd(StackAddEvent e)
            {
                // 中段采样：首个整卡施放上栈（双 Pass 结算前——栈非空快照的直接回归点）
                if (midStackSnapshot == null && e.AddedObject is EffectInstance inst && inst.IsCardCast)
                    midStackSnapshot = NetSnapshotBuilder.Build(core, 0);
            }

            EventManager.Instance.Subscribe<StackAddEvent>(OnStackAdd);
            try
            {
                var result = new AiBattleDriver().RunFullGame(deck, deck, 60);
                Assert(result.Completed, $"对局应自然结束（错误 {result.Errors.Count} 条：{string.Join(" | ", result.Errors.Take(3))}）");
                Assert(result.Errors.Count == 0, "对局过程零异常");
            }
            finally
            {
                EventManager.Instance.Unsubscribe<StackAddEvent>(OnStackAdd);
            }

            // ---- 1a. 投影完整性：与 MatchLogService（另一个 AnyPublished 消费者）必然同量 ----
            var events = NetEventProjector.Events;
            Assert(events.Count == MatchLogService.Entries.Count,
                $"投影量 {events.Count} == 日志量 {MatchLogService.Entries.Count}（AnyPublished 双消费者同量）");
            Assert(NetEventProjector.ErrorCount == 0, $"投影零异常（ErrorCount={NetEventProjector.ErrorCount}）");
            Assert(!NetEventProjector.WasTruncated, "未触顶缓冲上限");
            for (int i = 1; i < events.Count; i++)
            {
                if (events[i].EventId <= events[i - 1].EventId)
                {
                    Assert(false, $"EventId 应严格递增：[{i - 1}]={events[i - 1].EventId} → [{i}]={events[i].EventId}");
                    break;
                }
            }
            Assert(true, "EventId 严格递增（AnyPublished 恰一次保序）");
            if (events.Count == 0)
            {
                Assert(false, "事件流为空——对局未产生事件，后续段落无法验证");
                return;
            }
            Debug.Log($"[NetVerify] 事件总量 {events.Count}，类型 {events.Select(e => e.EventType).Distinct().Count()} 种");

            // ---- 1a-2. 线上去文本口径（2026-09-22）：执行摘要事件只传身份，拼好文本不进线格式 ----
            var summaryEvents = events.Where(e => e.EventType == nameof(CardCore.EffectExecutionSummaryEvent)).ToList();
            if (summaryEvents.Count == 0)
            {
                Assert(false, "整局无执行摘要事件——线上去文本口径未被覆盖（效果未发动？）");
            }
            else
            {
                foreach (var se in summaryEvents)
                {
                    var names = se.Params.Select(p => p.FieldName).ToHashSet();
                    if (names.Contains("Description") || names.Contains("Instance"))
                    {
                        Assert(false, $"执行摘要事件 {se.EventId} 携带 Description/Instance 参数（线上去文本回归）");
                        break;
                    }
                    if (!names.Contains("EffectId") || !names.Contains("Source") || !names.Contains("Controller"))
                    {
                        Assert(false, $"执行摘要事件 {se.EventId} 缺身份参数 EffectId/Source/Controller");
                        break;
                    }
                }
                Assert(true, $"执行摘要事件 ×{summaryEvents.Count}：只传 EffectId/Source/Controller，不传拼好文本");
            }

            // ---- 1b. 信封 + 帧无损：批次 64 与单条两口径，帧按三段切分（半包/粘包） ----
            var roundTripped = 0;
            for (int offset = 0; offset < events.Count; offset += 64)
            {
                var batch = new MsgNetEventBatch { Events = events.Skip(offset).Take(64).ToArray() };
                var decoded = RoundTripBatch(batch);
                AssertDeepEqual(batch.Events, decoded.Events, $"批次@{offset}");
                roundTripped += batch.Events.Length;
            }
            Assert(roundTripped == events.Count, $"批次口径覆盖全部事件（{roundTripped}/{events.Count}）");

            var single = new MsgNetEventBatch { Events = new[] { events[events.Count / 2] } };
            AssertDeepEqual(single.Events, RoundTripBatch(single).Events, "单条口径");

            // ---- 1b-2. v15 战报行流线格式（2026-11-11 C 案）：MsgNetLogBatch 信封+帧往返无损 ----
            var logBatch = new MsgNetLogBatch
            {
                Lines = new[]
                {
                    new NetLogLine { Kind = (byte)MatchLogLineKind.Turn, Flags = (byte)MatchLogLineFlags.TurnStart,
                        EventId = 11, Text = "—— 回合 1：A ——" },
                    new NetLogLine { Kind = (byte)MatchLogLineKind.Card, Flags = 0,
                        EventId = 12, Text = "A 使用 火苗" },
                },
            };
            var logRt = RoundTripLogBatch(logBatch);
            Assert(logRt.Lines != null && logRt.Lines.Length == 2
                && logRt.Lines[0].EventId == 11 && logRt.Lines[0].Kind == (byte)MatchLogLineKind.Turn
                && logRt.Lines[0].Flags == (byte)MatchLogLineFlags.TurnStart
                && logRt.Lines[1].Text == "A 使用 火苗",
                "战报行流 MsgNetLogBatch 信封+帧往返无损（Kind/Flags/EventId/Text）");

            // ---- 1c. 终局快照对账（双视角） ----
            VerifySnapshot(core, 0);
            VerifySnapshot(core, 1);

            // ---- 1d. 中段栈快照（现有粒度错误的直接回归：终局栈空测不到） ----
            if (midStackSnapshot != null)
            {
                var sampled = midStackSnapshot.StackV2;
                // 对局结束后栈已清空——只校验采样快照自身的结构完整性与信封无损
                Assert(sampled != null && sampled.Length >= 1, "中段快照含栈条目");
                var top = sampled[sampled.Length - 1];
                Assert(top.IsCardCast, "采样栈顶为整卡施放");
                Assert(top.Source != null && top.Source.RuntimeId != 0, "栈顶源卡引用有效");
                var rt = RoundTripSnapshot(midStackSnapshot);
                Assert(rt.StackV2.Length == sampled.Length
                    && rt.StackV2[rt.StackV2.Length - 1].Source?.RuntimeId == top.Source?.RuntimeId
                    && rt.StackV2[rt.StackV2.Length - 1].ModeIndex == top.ModeIndex,
                    "中段快照（含栈）信封往返无损");
                Debug.Log($"[NetVerify] 中段栈采样：栈深 {sampled.Length}，顶 mode={top.ModeIndex}");
            }
            else
            {
                Assert(false, "中段栈采样缺失（整局未出现整卡施放上栈？）");
            }
        }

        /// <summary>MsgNetEventBatch 全链路往返：DTO → 信封 → 帧（三段切分喂解码器）→ 解码 → 反序列化。</summary>
        private static MsgNetEventBatch RoundTripBatch(MsgNetEventBatch batch)
        {
            var wire = NetworkSerializer.SerializeMessage(NetworkMessageType.NetEventBatch, batch);
            var envelope = NetworkSerializer.DeserializeEnvelope(wire);
            var frame = FrameCodec.Frame(envelope);

            var decoder = new FrameCodec.FrameDecoder();
            decoder.Append(frame.Take(2).ToArray());          // 前缀内切一刀
            decoder.Append(frame.Skip(2).Take(frame.Length / 3).ToArray());
            decoder.Append(frame.Skip(2 + frame.Length / 3).ToArray());

            if (!decoder.TryDecode(out var decoded) || decoder.TryDecode(out _))
                throw new InvalidOperationException("帧解码失败或多余帧");
            return NetworkSerializer.DeserializePayload<MsgNetEventBatch>(decoded);
        }

        /// <summary>MsgNetLogBatch 全链路往返（v15 战报行流）：DTO → 信封 → 帧（三段切分）→ 解码。</summary>
        private static MsgNetLogBatch RoundTripLogBatch(MsgNetLogBatch batch)
        {
            var wire = NetworkSerializer.SerializeMessage(NetworkMessageType.NetLogBatch, batch);
            var envelope = NetworkSerializer.DeserializeEnvelope(wire);
            var frame = FrameCodec.Frame(envelope);
            var decoder = new FrameCodec.FrameDecoder();
            decoder.Append(frame.Take(2).ToArray());
            decoder.Append(frame.Skip(2).Take(frame.Length / 3).ToArray());
            decoder.Append(frame.Skip(2 + frame.Length / 3).ToArray());
            if (!decoder.TryDecode(out var decoded) || decoder.TryDecode(out _))
                throw new InvalidOperationException("战报行流帧解码失败或多余帧");
            return NetworkSerializer.DeserializePayload<MsgNetLogBatch>(decoded);
        }

        private static MsgGameStateSync RoundTripSnapshot(MsgGameStateSync snapshot)
        {
            var wire = NetworkSerializer.SerializeMessage(NetworkMessageType.GameStateSyncV2, snapshot);
            var envelope = NetworkSerializer.DeserializeEnvelope(wire);
            var frame = FrameCodec.Frame(envelope);
            var decoder = new FrameCodec.FrameDecoder();
            decoder.Append(frame);
            if (!decoder.TryDecode(out var decoded))
                throw new InvalidOperationException("快照帧解码失败");
            return NetworkSerializer.DeserializePayload<MsgGameStateSync>(decoded);
        }

        private static void AssertDeepEqual(NetEvent[] expected, NetEvent[] actual, string label)
        {
            if (expected.Length != actual.Length)
            {
                Assert(false, $"{label} 事件数不符：{expected.Length} vs {actual.Length}");
                return;
            }
            for (int i = 0; i < expected.Length; i++)
            {
                if (!EqualEvent(expected[i], actual[i]))
                {
                    Assert(false, $"{label}[{i}] 事件 {expected[i].EventType} 深度比较失败");
                    return;
                }
            }
            Assert(true, $"{label} 信封+帧往返无损（{expected.Length} 条）");
        }

        private static bool EqualEvent(NetEvent a, NetEvent b)
        {
            if (a.EventType != b.EventType || a.EventId != b.EventId || a.TurnNumber != b.TurnNumber
                || a.Params?.Length != b.Params?.Length) return false;
            if (a.Params == null) return true;
            for (int p = 0; p < a.Params.Length; p++)
            {
                var pa = a.Params[p];
                var pb = b.Params[p];
                if (pa.FieldName != pb.FieldName || pa.Kind != pb.Kind
                    || pa.IntValue != pb.IntValue || Math.Abs(pa.FloatValue - pb.FloatValue) > 1e-9
                    || pa.StringValue != pb.StringValue
                    || pa.EntityRefs?.Length != pb.EntityRefs?.Length) return false;
                if (pa.EntityRefs == null) continue;
                for (int r = 0; r < pa.EntityRefs.Length; r++)
                {
                    var ra = pa.EntityRefs[r];
                    var rb = pb.EntityRefs[r];
                    if (ra.RuntimeId != rb.RuntimeId || ra.Seat != rb.Seat
                        || ra.IsPlayer != rb.IsPlayer || ra.CardId != rb.CardId) return false;
                }
            }
            return true;
        }

        /// <summary>快照对账：PlayerState 与活体、区域卡与 FromCard 双向、隐藏信息口径、字节确定性。</summary>
        private static void VerifySnapshot(GameCore core, int viewerSeat)
        {
            var snapshot = NetSnapshotBuilder.Build(core, viewerSeat);

            // 对账一：PlayerState 各字段 == 活体
            foreach (var ps in snapshot.Players)
            {
                var player = ps.Seat == 0 ? core.Player1 : core.Player2;
                Assert(ps.Life == player.Life && ps.MaxHealth == player.MaxHealth
                    && ps.DeckCount == core.ZoneManager.GetCards(player, Zone.Deck).Count
                    && ps.HandCount == core.ZoneManager.GetCards(player, Zone.Hand).Count
                    && ps.FatigueCount == player.FatigueCount
                    && ps.GraveyardCount == core.ZoneManager.GetCards(player, Zone.Graveyard).Count
                    && ps.ExileCount == core.ZoneManager.GetCards(player, Zone.Exile).Count
                    && ps.LandCap == core.ElementPool.GetLandCap(player)
                    && ps.IsAI == player.IsAI,
                    $"P{ps.Seat} PlayerState 与活体一致（viewer={viewerSeat}）");

                // bank 逐色比对（快照只列 >0 条目）
                foreach (ManaType type in Enum.GetValues(typeof(ManaType)))
                {
                    int live = core.ElementPool.GetAvailableManaCount(type, player);
                    int sent = ps.ElementBank?.Where(e => e.ManaType == (int)type).Sum(e => e.Value) ?? 0;
                    if (live != sent) { Assert(false, $"P{ps.Seat} bank {type}：live={live} sent={sent}"); break; }
                }
            }

            // 对账二：区域卡与 FromCard 现算 DTO 全等（活体真值）
            foreach (var zoneCards in snapshot.ZoneCards)
            {
                var player = zoneCards.Seat == 0 ? core.Player1 : core.Player2;
                var live = core.ZoneManager.GetCards(player, (Zone)zoneCards.Zone);
                Assert(zoneCards.Cards.Length == live.Count,
                    $"区域 {zoneCards.Zone}(seat{zoneCards.Seat}) 卡数 {zoneCards.Cards.Length} == 活体 {live.Count}");
                for (int i = 0; i < live.Count; i++)
                {
                    var expected = SerializableRuntimeCardState.FromCard(live[i]);
                    // 元素池区（2026-09-30 地牌态修复；2026-10-11 锁色化）：地牌权威态在 PooledCard
                    // 包装——快照按包装覆盖锁色/横置态，参照 DTO 同步覆盖后再比对
                    if ((Zone)zoneCards.Zone == Zone.ElementPool)
                    {
                        var wrap = core.ElementPool.GetPooledCards(player)
                            ?.FirstOrDefault(pc => pc != null && pc.SourceCard == live[i]);
                        if (wrap != null)
                        {
                            expected.LockedColor = (int)wrap.LockedColor;
                            expected.IsTapped = wrap.IsTapped;
                        }
                    }
                    Assert(EqualCardState(zoneCards.Cards[i], expected),
                        $"区域 {zoneCards.Zone}[{i}] RuntimeId={live[i].RuntimeId} 卡状态与活体全等");
                }
            }

            // 对账三：隐藏信息口径（己方手牌可见、对方只见数量；牌库只数量）
            var myHand = snapshot.Hands.First(h => h.Seat == viewerSeat);
            var oppHand = snapshot.Hands.First(h => h.Seat != viewerSeat);
            var liveMine = core.ZoneManager.GetCards(viewerSeat == 0 ? core.Player1 : core.Player2, Zone.Hand);
            var liveOpp = core.ZoneManager.GetCards(viewerSeat == 0 ? core.Player2 : core.Player1, Zone.Hand);
            Assert(myHand.Count == liveMine.Count
                && myHand.OwnRuntimeIds != null
                && myHand.OwnRuntimeIds.OrderBy(x => x).SequenceEqual(liveMine.Select(c => c.RuntimeId).OrderBy(x => x)),
                $"viewer{viewerSeat} 见己方手牌 RuntimeId 全集");
            Assert(oppHand.Count == liveOpp.Count
                && (oppHand.OwnRuntimeIds == null || oppHand.OwnRuntimeIds.Length == 0),
                $"viewer{viewerSeat} 对对方手牌只见数量（{oppHand.Count}）");
            Assert(snapshot.ZoneCards.All(z => (Zone)z.Zone != Zone.Deck), "牌库不进 ZoneCards（只数量）");

            // 对账四：字节确定性（同状态连拍两次，MemoryPack 字节全等——Counters 排序回归）
            var again = NetSnapshotBuilder.Build(core, viewerSeat);
            var b1 = MemoryPackSerializer.Serialize(snapshot);
            var b2 = MemoryPackSerializer.Serialize(again);
            Assert(b1.SequenceEqual(b2), $"viewer{viewerSeat} 快照字节确定（{b1.Length}B）");

            // 对账五：往返无损
            var rt = RoundTripSnapshot(snapshot);
            Assert(rt.ViewerSeat == snapshot.ViewerSeat
                && rt.Players.Length == snapshot.Players.Length
                && rt.ZoneCards.Length == snapshot.ZoneCards.Length
                && rt.Hands.Length == snapshot.Hands.Length,
                $"viewer{viewerSeat} 快照信封往返结构无损");
        }

        private static bool EqualCardState(SerializableRuntimeCardState a, SerializableRuntimeCardState b)
        {
            if (a.ID != b.ID || a.RuntimeId != b.RuntimeId || a.Power != b.Power || a.Life != b.Life
                || a.MaxLife != b.MaxLife || a.IsTapped != b.IsTapped || a.IsFrozen != b.IsFrozen
                || a.ControllerSeat != b.ControllerSeat || a.Zone != b.Zone
                || !(a.Keywords ?? Array.Empty<string>()).SequenceEqual(b.Keywords ?? Array.Empty<string>()))
                return false;

            // CounterEntryDTO 是 class——SequenceEqual 比引用，必须逐值比较
            var ca = (a.Counters ?? Array.Empty<CounterEntryDTO>()).OrderBy(c => c.Key).ToArray();
            var cb = (b.Counters ?? Array.Empty<CounterEntryDTO>()).OrderBy(c => c.Key).ToArray();
            if (ca.Length != cb.Length) return false;
            for (int i = 0; i < ca.Length; i++)
                if (ca[i].Key != cb[i].Key || ca[i].Value != cb[i].Value) return false;
            return true;
        }

        // ============================================================
        // 第二段：intent 通道（整局经 NetworkIntentApplier 驱动，与直调等价的最小口径）
        // ============================================================

        private static void RunIntentSection(List<CardData> deck)
        {
            Section("2. intent 通道（枚举→映射→信封→分派）");

            var core = GameCore.Instance;
            GameOverEvent gameOver = null;
            void OnGameOver(GameOverEvent e) => gameOver = e;
            EventManager.Instance.Subscribe<GameOverEvent>(OnGameOver);
            try
            {
                core.InitGame(CardLoader.BuildDeck(deck, 1), CardLoader.BuildDeck(deck, 1));
                core.Player1.IsAI = true; // 结算期残余交互走自动选择（与 AI 局同口径）
                core.Player2.IsAI = true;
                // 引用卡ID 解析器（2026-10-13 临摹退役：原 MorphSystem.ResolveMorphTarget 迁 SummonToken）
                CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;

                var enumerator = new LegalActionEnumerator();
                var banned = new HashSet<string>();
                var coverage = new Dictionary<TideActionType, int>();
                int bannedTurnStamp = -1; // 拉黑按回合清（镜像 TideHeadlessDriver._bannedThisTurn）：
                                          // 同一动作下回合可能重新合法（费用攒够/场面变化）

                // 泛型保持具体声明类型：MemoryPack 按声明类型找 formatter（object 无注册）；
                // 空载荷 intent 用 byte[0] 占位（原生支持，applier 不读这些 payload）
                string lastIntentError = null; // 诊断（2026-11-05）：被拒动作的引擎理由（PlayLand×0 取证）
                bool ApplyIntent<T>(int seat, NetworkMessageType type, T payload) where T : class
                {
                    var wire = NetworkSerializer.SerializeMessage(type, payload);
                    var envelope = NetworkSerializer.DeserializeEnvelope(wire);
                    var ok = NetworkIntentApplier.Apply(core, seat, envelope, out var err);
                    lastIntentError = err;
                    return ok;
                }
                var emptyPayload = Array.Empty<byte>();

                for (int turn = 0; turn < 60 && gameOver == null; turn++)
                {
                    var me = core.TurnEngine.TurnPlayer;
                    int seat = ReferenceEquals(me, core.Player1) ? 0 : 1;

                    // Standby → Main：经 intent
                    if (core.TurnEngine.CurrentPhase?.Phase == PhaseType.Standby)
                        Assert(ApplyIntent(seat, NetworkMessageType.IntentSkipStandby, emptyPayload), $"IntentSkipStandby@T{turn}");

                    if (core.TurnEngine.CurrentPhase?.Phase != PhaseType.Main) continue;

                    if (bannedTurnStamp != core.TurnEngine.TurnNumber)
                    {
                        bannedTurnStamp = core.TurnEngine.TurnNumber;
                        banned.Clear();
                    }

                    // 周期诊断（Attack 覆盖回归定位用）：场面/手牌/地牌走势
                    if (turn % 10 == 0)
                        Debug.Log($"[NetVerify][intent] T{turn} seat{seat}"
                            + $" hand={core.ZoneManager.GetCards(me, Zone.Hand).Count}"
                            + $" bf0={core.ZoneManager.GetCards(core.Player1, Zone.Battlefield).Count}"
                            + $" bf1={core.ZoneManager.GetCards(core.Player2, Zone.Battlefield).Count}"
                            + $" lands0={core.ElementPool.GetPooledCards(core.Player1).Count}"
                            + $" lands1={core.ElementPool.GetPooledCards(core.Player2).Count}");

                    // 2026-10-11 现取现用：横置产元素 intent 已删——付费时服务器自动横置，无回合初产色职责

                    // 动作循环：枚举 → 选型 → 映射 intent → 分派（拒绝即本回合拉黑重枚举）。
                    // 步预算 40（2026-11-05 v11 充能动作化后上调 24→40）：当年任意手牌卡每卡一条
                    // Charge 行扩大动作面，24 步会被「禁用拉黑 + 充能接受」吃满饿死 PlayLand/EndTurn
                    //（2026-11-08 充能暂不开放后 Charge 行退场，预算余量更宽，40 保持不动）。
                    bool landPlayedThisTurn = false;
                    for (int step = 0; step < 40; step++)
                    {
                        enumerator.Enumerate(core, me);
                        enumerator.RemoveAll(banned);
                        if (enumerator.Count == 0) break;

                        // 选型（2026-09-23 修复 Attack×0 回归）：①优先覆盖未触碰类型
                        // ②非 EndTurn 且非 PlayLand ③PlayLand（每回合至多 1 张——地牌资格=只有
                        // 生物可作地牌，无节制铺地会把生物全部吞成地、战场常年空、攻击与
                        // 激活永远覆盖不到；引擎不限次数，驱动按 TCG 惯例配速）④EndTurn
                        //（TideAction 是结构体，不用 ??）
                        TideAction choice = default;
                        bool found = false;
                        foreach (var a in enumerator.Actions)
                            if (a.Type != TideActionType.EndTurn && a.Type != TideActionType.PlayLand
                                && !coverage.ContainsKey(a.Type)) { choice = a; found = true; break; }
                        if (!found)
                            foreach (var a in enumerator.Actions)
                                if (a.Type != TideActionType.EndTurn && a.Type != TideActionType.PlayLand) { choice = a; found = true; break; }
                        if (!found && !landPlayedThisTurn)
                            foreach (var a in enumerator.Actions)
                                if (a.Type == TideActionType.PlayLand) { choice = a; found = true; break; }
                        if (!found)
                            foreach (var a in enumerator.Actions)
                                if (a.Type == TideActionType.EndTurn) { choice = a; found = true; break; }
                        if (!found) break;

                        bool accepted;
                        switch (choice.Type)
                        {
                            case TideActionType.PlayCard:
                                accepted = ApplyIntent(seat, NetworkMessageType.IntentPlayCard, new MsgIntentPlayCard
                                {
                                    CardRuntimeId = choice.Card.RuntimeId,
                                    Targets = null,
                                    FromZone = (int)Zone.Hand,
                                    ModeIndex = choice.ModeIndex,
                                });
                                break;
                            case TideActionType.PlayLand:
                                // ModeIndex=-1=缺省主色（2026-10-11 锁色选择口径）：旧写法不传时默认 0=灰——
                                // 手牌无灰可锁卡即「所选颜色不在可锁产色内」恒拒（PlayLand×0 的根因）
                                accepted = ApplyIntent(seat, NetworkMessageType.IntentAddToElementPool,
                                    new MsgIntentAddToElementPool { CardRuntimeId = choice.Card.RuntimeId, ModeIndex = -1 });
                                break;
                            case TideActionType.Activate:
                                accepted = ApplyIntent(seat, NetworkMessageType.IntentActivateEffect, new MsgIntentActivateEffect
                                {
                                    SourceCardRuntimeId = choice.Card.RuntimeId,
                                    EffectId = choice.Effect?.Id,
                                    Targets = null,
                                });
                                break;
                            case TideActionType.Attack:
                                accepted = ApplyIntent(seat, NetworkMessageType.IntentDeclareAttack, new MsgIntentDeclareAttack
                                {
                                    Attacker = NetEntityMapper.FromCard(choice.Card),
                                    Target = NetEntityMapper.FromEntity(choice.Target),
                                });
                                break;
                            default:
                                accepted = ApplyIntent(seat, NetworkMessageType.IntentEndTurn, emptyPayload);
                                break;
                        }

                        if (accepted)
                        {
                            coverage[choice.Type] = coverage.GetValueOrDefault(choice.Type) + 1;
                            if (choice.Type == TideActionType.PlayLand) landPlayedThisTurn = true;
                            if (choice.Type == TideActionType.EndTurn) break;
                            GameActions.DrainStack(core); // 结算上栈的 cast（驱动侧职责，同 SimpleAI.SettleStack）
                        }
                        else
                        {
                            if (choice.Type == TideActionType.PlayLand)
                                Debug.Log($"[NetVerify][intent] PlayLand 被拒（取证）：{lastIntentError}（sig={choice.Signature}）");
                            banned.Add(choice.Signature);
                        }
                    }

                    // 步预算兜底（2026-11-05）：40 步耗尽仍未走到 EndTurn（充能行动面扩大后的饥饿保护）
                    // ——仍在己方主阶段则直接补发 EndTurn intent（与 default 分支同通道），保证回合必然流动。
                    if (gameOver == null
                        && core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main
                        && ReferenceEquals(me, core.TurnEngine.TurnPlayer))
                    {
                        if (ApplyIntent(seat, NetworkMessageType.IntentEndTurn, emptyPayload))
                            coverage[TideActionType.EndTurn] = coverage.GetValueOrDefault(TideActionType.EndTurn) + 1;
                    }

                    // End→Standby 折返（编辑器无帧泵的既定惯例，同 AiBattleDriver）
                    if (gameOver == null)
                        core.TurnEngine.CheckPhaseTransition();
                }

                // 2026-11-08 充能暂不开放（表侧 181 位清零）：全池无充能资格卡——Charge 行不再
                // 枚举，覆盖断言移出必现名单（线上分支保留，充能卡回归时断言复原即可）。
                foreach (var type in new[] { TideActionType.PlayCard, TideActionType.PlayLand, TideActionType.Attack, TideActionType.EndTurn })
                    Assert(coverage.GetValueOrDefault(type) >= 1, $"intent 覆盖 {type} × {coverage.GetValueOrDefault(type)} ≥ 1");
                Debug.Log($"[NetVerify] intent 覆盖：{string.Join(", ", coverage.Select(k => $"{k.Key}×{k.Value}"))}");

                // Concede：经 intent 认输
                if (gameOver == null)
                {
                    Assert(ApplyIntent(1, NetworkMessageType.IntentConcede, emptyPayload), "IntentConcede 被接受");
                    Assert(gameOver != null && gameOver.Reason == GameOverReason.Concede
                        && ReferenceEquals(gameOver.Winner, core.Player1),
                        "认输判定：胜者=P1、原因=Concede");
                }
            }
            finally
            {
                EventManager.Instance.Unsubscribe<GameOverEvent>(OnGameOver);
            }
        }

        // ============================================================
        // 第三段：反问回环（ITargetSelectorEx → MsgSelectRequest/Response 全链路同步回环）
        // ============================================================

        private static void RunSelectorSection(List<CardData> deck)
        {
            Section("3. 反问回环（选择协议）");

            var core = GameCore.Instance;
            core.InitGame(CardLoader.BuildDeck(deck, 1), CardLoader.BuildDeck(deck, 1));
            core.Player1.IsAI = false; // 关键：P1 非 AI + 选择器在位 → 走 ITargetSelectorEx 分支
            core.Player2.IsAI = true;

            var selector = new LoopbackTargetSelector();
            selector.Attach();
            try
            {
                // ---- 3a. 实体反问（RequestAsync 直测：候选=手牌实体） ----
                var hand = core.ZoneManager.GetCards(core.Player1, Zone.Hand);
                var chosen = TargetSelectionService.RequestAsync(new TargetSelectionRequest
                {
                    Candidates = hand.Cast<Entity>().ToList(),
                    MinCount = 1,
                    MaxCount = 2,
                    Chooser = core.Player1,
                    Title = "回环测试",
                    AllowCancel = false,
                }).GetAwaiter().GetResult();

                Assert(chosen.Count == 1 && chosen[0].RuntimeId == hand[0].RuntimeId,
                    "实体反问：模拟客户端选 [0] → 引擎拿到候选[0]（索引→实体映射经网络往返）");
                var last = selector.Seen.Last();
                Assert(last.Labels.Length == 0 && last.Candidates.Length == hand.Count
                    && last.Min == 1 && last.Max == 2 && last.ChooserSeat == 0,
                    "MsgSelectRequest 携带完整请求（实体反问 Labels 恒空——卡名客户端按 CardId 查表、Min/Max/座位）");
                Assert(last.Candidates[0].RuntimeId == hand[0].RuntimeId
                    && last.Candidates[0].CardId == hand[0].ID,
                    "候选实体引用双轨正确（RuntimeId+模板 CardId）");

                // ---- 3a-2. v20 区域分组（2026-11-15 共享规格 v0.2 §7.4）：连续段往返 + 下标翻译 ----
                // 盘面：战场 1 张（搬一张手牌上场）+ 余下手牌 → 引擎分组=「己方战场」「己方手牌」两段；
                // 消息候选按组序重排（战场先）；模拟客户端选消息[0] → 翻译后引擎拿到**原下标**的战场卡。
                selector.Seen.Clear();
                var staged = hand[1];
                core.ZoneManager.MoveCard(staged, core.Player1, Zone.Hand, Zone.Battlefield);
                var mixed = new List<Entity> { hand[0], staged }; // 引擎序：手牌在前、战场在后（交错组）
                var picked2 = TargetSelectionService.RequestAsync(new TargetSelectionRequest
                {
                    Candidates = mixed,
                    MinCount = 1,
                    MaxCount = 1,
                    Chooser = core.Player1,
                    Title = "分组回环",
                    AllowCancel = false,
                }).GetAwaiter().GetResult();
                var zgMsg = selector.Seen.Last();
                Assert(zgMsg.ZoneGroups != null && zgMsg.ZoneGroups.Length == 2
                    && zgMsg.ZoneGroups[0].Label == "己方战场" && zgMsg.ZoneGroups[0].Start == 0 && zgMsg.ZoneGroups[0].Count == 1
                    && zgMsg.ZoneGroups[1].Label == "己方手牌" && zgMsg.ZoneGroups[1].Start == 1 && zgMsg.ZoneGroups[1].Count == 1,
                    "v20：ZoneGroups 连续段往返一致（战场段[0,1)+手牌段[1,1)——Label/Start/Count 不损）");
                Assert(zgMsg.Candidates.Length == 2 && zgMsg.Candidates[0].RuntimeId == staged.RuntimeId,
                    "v20：消息候选按组序重排（战场卡居首——服务端 ApplyZoneGroups 投影）");
                Assert(picked2.Count == 1 && picked2[0].RuntimeId == staged.RuntimeId,
                    "v20：客户端选消息[0] → 翻译回引擎原下标 → 引擎拿到战场卡（Indices 指向原候选语义不变）");

                // ---- 3b. 手牌上限弃牌（真实引擎反问点：GameCore.OnTurnEnded → EnforceHandLimitAsync） ----
                // 2026-11-18 手牌上限改版：入手闸（满员改投除外区，见 ZoneContainer.Move/Add）后
                // 抽牌无法再超限——临时注册上限修改器抬高 +2 抽满，再撤除制造「上限缩水」超员，
                // 走同一真实反问点（改版后回合末选弃仅剩缩水兜底这一触发路径）。
                selector.Seen.Clear();
                int before = core.ZoneManager.GetCards(core.Player1, Zone.Hand).Count;
                int limit = RuleHooks.GetHandLimit(core.Player1);
                var limitBooster = new LoopbackHandLimitBooster(2);
                RuleHooks.RegisterHandLimitModifier(limitBooster);
                int over = limit + 2 - before;
                for (int i = 0; i < over; i++)
                    core.ZoneManager.DrawCard(core.Player1);
                RuleHooks.UnregisterHandLimitModifier(limitBooster);

                // 2026-09-24 回合推进口径：准备阶段由引擎自动推进入主（StartNewTurn 即 AdvanceFromStandby）
                // ——SkipElementPool 保留兼容但正常流程不再需要（调用时相位已是 Main，返回 false）
                Assert(core.TurnEngine.CurrentPhase?.Phase == PhaseType.Main,
                    "准备阶段已自动推进入主阶段（2026-09-24 口径）");
                Assert(GameActions.EndTurn(core, core.Player1), "结束 P1 回合（触发手牌上限弃牌反问）");
                // EnforceHandLimitAsync 为 fire-and-forget，但回环选择器同步完成 → 链路同步收敛
                int after = core.ZoneManager.GetCards(core.Player1, Zone.Hand).Count;
                Assert(after == limit, $"手牌上限弃牌：{limit + 2} → {after}（限 {limit}）");
                Assert(selector.Seen.Any(r => r.Title == $"回合结束，手牌超出{limit}张，请选择丢弃"), "弃牌反问走了 Ex 分支（真实引擎调用点·标题说明在选什么）");

                // ---- 3c. 卸载后恢复 headless 路径 ----
            }
            finally
            {
                selector.Detach();
            }

            Assert(TargetSelectionService.Current == null, "卸载后 Current 归空");
            var auto = TargetSelectionService.RequestAsync(new TargetSelectionRequest
            {
                Candidates = core.ZoneManager.GetCards(core.Player1, Zone.Hand).Cast<Entity>().ToList(),
                MinCount = 1,
                MaxCount = 1,
                Chooser = core.Player1, // 非 AI 但 Current==null → AutoSelect（headless 默认）
                AllowCancel = false,
            }).GetAwaiter().GetResult();
            Assert(auto.Count == 1, "headless 自动选择路径不受影响（未装 Ex 时走原分支）");
        }

        // ============================================================
        // 第三段附：目标反问座位校验（2026-12-13 用户定案）
        // 口径：效果目标由发动方自己选、代价目标由对手选——谁来选 = 请求的 Chooser；应答座位与之不符 = 错座应答，
        // 忽略（在途条目保留，等该答的座位作答；超时照旧回落引擎 AutoSelect）。直调 NetworkTargetSelector。
        // ============================================================

        private static void RunSelectorSeatGuardSection(List<CardData> deck)
        {
            Section("3b. 目标反问座位校验（错座应答忽略）");
            var core = GameCore.Instance;
            core.InitGame(CardLoader.BuildDeck(deck, 1), CardLoader.BuildDeck(deck, 1));

            // 两类请求各验一遍：效果目标 Chooser=发动方；代价目标 Chooser=对手
            for (int pass = 0; pass < 2; pass++)
            {
                string kind = pass == 0 ? "效果" : "代价";
                var chooser = pass == 0 ? core.Player1 : core.Player2;
                int chooserSeat = NetEntityMapper.SeatOf(chooser);
                int otherSeat = 1 - chooserSeat;
                var sent = new List<MsgSelectRequest>();
                var selector = new NetworkTargetSelector
                {
                    SendAsync = msg => { sent.Add(msg); return UniTask.CompletedTask; },
                };
                var request = new TargetSelectionRequest
                {
                    Chooser = chooser, IsCostTarget = pass == 1, Title = "座位校验", MinCount = 1, MaxCount = 1,
                };
                request.Candidates.Add(pass == 0 ? core.Player2 : core.Player1);
                var pending = selector.SelectAsync(request, new[] { "候选" }, 30f);

                Assert(sent.Count == 1 && selector.HasPending, $"{kind}目标：反问已下发且在途");
                int requestId = sent[0].RequestId;
                Assert(sent[0].ChooserSeat == chooserSeat,
                    $"{kind}目标：请求 ChooserSeat={sent[0].ChooserSeat}（应={chooserSeat}）");

                // 错座应答：不消费、带诊断、在途保留、await 点不动
                bool wrong = selector.TryComplete(new MsgSelectResponse { RequestId = requestId, Indices = new[] { 0 } },
                    otherSeat, out var reject);
                Assert(!wrong && !string.IsNullOrEmpty(reject) && selector.HasPending && pending.Status == UniTaskStatus.Pending,
                    $"{kind}目标：错座应答（座位 {otherSeat}）被忽略——consumed={wrong}，HasPending={selector.HasPending}，reject={reject ?? "<null>"}");

                // 未知 RequestId：不消费、无诊断（会话层按原口径回执）
                bool unknown = selector.TryComplete(new MsgSelectResponse { RequestId = requestId + 1000, Indices = new[] { 0 } },
                    chooserSeat, out var rejectUnknown);
                Assert(!unknown && string.IsNullOrEmpty(rejectUnknown) && selector.HasPending,
                    $"{kind}目标：未知 RequestId 不消费在途条目");

                // 本座应答：消费并唤醒 await 点
                bool own = selector.TryComplete(new MsgSelectResponse { RequestId = requestId, Indices = new[] { 0 } },
                    chooserSeat, out reject);
                Assert(own && string.IsNullOrEmpty(reject) && !selector.HasPending, $"{kind}目标：本座应答消费在途条目");
                Assert(pending.Status == UniTaskStatus.Succeeded, $"{kind}目标：本座应答后 SelectAsync 完成");
                var picked = pending.Status == UniTaskStatus.Succeeded ? pending.GetAwaiter().GetResult() : null;
                Assert(picked != null && picked.Count == 1 && picked[0] == 0,
                    $"{kind}目标：本座所选生效（结果={(picked == null ? "null" : string.Join(",", picked))}）");
            }
        }

        // ============================================================
        // 第三段附二：文本反问座位校验（2026-12-13 用户定案「拒观战应答」）
        // 口径：观战/未入座（座位<0）应答一律回绝且不消费在途条目——宣告座位仍可作答，超时照旧按取消；
        // 已入座的错座应答/超长仍按取消收口（既有口径不回退）。直调 NetworkTargetSelector。
        // ============================================================

        private static void RunTextSeatGuardSection(List<CardData> deck)
        {
            Section("3c. 文本反问座位校验（观战应答回绝）");
            var core = GameCore.Instance;
            core.InitGame(CardLoader.BuildDeck(deck, 1), CardLoader.BuildDeck(deck, 1));
            var chooser = core.Player1;
            int chooserSeat = NetEntityMapper.SeatOf(chooser);

            var sent = new List<MsgTextRequest>();
            var selector = new NetworkTargetSelector
            {
                SendTextAsync = msg => { sent.Add(msg); return UniTask.CompletedTask; },
            };
            var pending = selector.SelectTextAsync(chooser, "座位校验", "默认", 16, 30f);

            Assert(sent.Count == 1 && selector.HasPending, "文本反问：请求已下发且在途");
            int requestId = sent.Count > 0 ? sent[0].RequestId : -1;
            Assert(sent.Count > 0 && sent[0].ChooserSeat == chooserSeat,
                $"文本反问：请求 ChooserSeat={(sent.Count > 0 ? sent[0].ChooserSeat : -2)}（应={chooserSeat}）");

            // 观战应答（座位<0）：回绝、带诊断、在途保留、await 点不动
            bool spectator = selector.TryCompleteText(
                new MsgTextResponse { RequestId = requestId, Text = "观战代答" }, -1, out var reject);
            Assert(!spectator && !string.IsNullOrEmpty(reject) && selector.HasPending
                   && pending.Status == UniTaskStatus.Pending,
                $"文本反问：观战应答被回绝——consumed={spectator}，HasPending={selector.HasPending}，reject={reject ?? "<null>"}");

            // 未知 RequestId：不消费、无诊断（会话层按原口径回执）
            bool unknown = selector.TryCompleteText(
                new MsgTextResponse { RequestId = requestId + 1000, Text = "x" }, chooserSeat, out var rejectUnknown);
            Assert(!unknown && string.IsNullOrEmpty(rejectUnknown) && selector.HasPending,
                "文本反问：未知 RequestId 不消费在途条目");

            // 宣告座位应答：消费并唤醒 await 点
            bool own = selector.TryCompleteText(
                new MsgTextResponse { RequestId = requestId, Text = " 阿格洛斯 " }, chooserSeat, out reject);
            Assert(own && string.IsNullOrEmpty(reject) && !selector.HasPending, "文本反问：宣告座位应答消费在途条目");
            Assert(pending.Status == UniTaskStatus.Succeeded, "文本反问：宣告座位应答后 SelectTextAsync 完成");
            var text = pending.Status == UniTaskStatus.Succeeded ? pending.GetAwaiter().GetResult() : null;
            Assert(text == "阿格洛斯", $"文本反问：应答文本生效（去首尾空白；结果={text ?? "<null>"}）");

            // 既有口径保留：宣告座位自己的文本超长仍按取消收口（效果不结算）
            var sent2 = new List<MsgTextRequest>();
            var selector2 = new NetworkTargetSelector
            {
                SendTextAsync = msg => { sent2.Add(msg); return UniTask.CompletedTask; },
            };
            var pending2 = selector2.SelectTextAsync(chooser, "座位校验", "默认", 4, 30f);
            bool tooLong = false;
            if (sent2.Count > 0)
                tooLong = selector2.TryCompleteText(
                    new MsgTextResponse { RequestId = sent2[0].RequestId, Text = "超过四个字的宣言" }, chooserSeat, out var rejectTooLong);
            string tooLongResult = tooLong && pending2.Status == UniTaskStatus.Succeeded ? pending2.GetAwaiter().GetResult() : "<未完成>";
            Assert(tooLong && !selector2.HasPending && tooLongResult == null,
                $"文本反问：宣告座位自己的超长文本仍按取消收口（consumed={tooLong}，结果={tooLongResult ?? "null"}）");

            // 2026-12-13 用户定案「代价选取者不能取消效果发动」：已入座的错座应答同样回绝且不消费在途条目
            //（旧口径=按取消收口，对手一条应答即可作废别人的宣言）
            var sent3 = new List<MsgTextRequest>();
            var selector3 = new NetworkTargetSelector
            {
                SendTextAsync = msg => { sent3.Add(msg); return UniTask.CompletedTask; },
            };
            var pending3 = selector3.SelectTextAsync(chooser, "座位校验", "默认", 16, 30f);
            bool wrong = false;
            string rejectWrong = null;
            if (sent3.Count > 0)
                wrong = selector3.TryCompleteText(
                    new MsgTextResponse { RequestId = sent3[0].RequestId, Text = "对手代答" }, 1 - chooserSeat, out rejectWrong);
            Assert(!wrong && !string.IsNullOrEmpty(rejectWrong) && selector3.HasPending
                   && pending3.Status == UniTaskStatus.Pending,
                $"文本反问：错座（座位 {1 - chooserSeat}）应答被忽略——consumed={wrong}，HasPending={selector3.HasPending}，reject={rejectWrong ?? "<null>"}");
            bool ownAfter = sent3.Count > 0 && selector3.TryCompleteText(
                new MsgTextResponse { RequestId = sent3[0].RequestId, Text = "宣告" }, chooserSeat, out rejectWrong);
            string ownAfterResult = ownAfter && pending3.Status == UniTaskStatus.Succeeded ? pending3.GetAwaiter().GetResult() : "<未完成>";
            Assert(ownAfter && ownAfterResult == "宣告",
                $"文本反问：错座应答被忽略后宣告座位照常作答生效（consumed={ownAfter}，结果={ownAfterResult}）");
        }

        // ============================================================
        // 第三段附三：代价目标反问——对手的应答不能取消发动（2026-12-13 用户定案「代价选取者不能取消效果发动」）
        // 口径：代价目标由对手选、AllowCancel=false。空答/超时=引擎代选（既有）；越界下标与超量/重复下标经
        // TargetSelectionService.ShapePicked 整形（去重截断、不足 MinCount 从剩余候选补齐）——
        // 旧口径下「全是越界下标」映射为空 → CostSystem 判代价无有效目标 → 发动作废。
        // 走真实引擎入口 RequestAsync（Current=NetworkTargetSelector）验证，不只验选择器。
        // ============================================================

        private static void RunCostAnswerShapingSection(List<CardData> deck)
        {
            Section("3d. 代价目标应答整形（对手不能借应答取消发动）");
            var core = GameCore.Instance;
            core.InitGame(CardLoader.BuildDeck(deck, 1), CardLoader.BuildDeck(deck, 1));
            var hand = core.ZoneManager.GetCards(core.Player1, Zone.Hand);
            Assert(hand.Count >= 3, "代价整形夹具：先手手牌 ≥3（取 3 张搬上战场作代价候选）");
            if (hand.Count < 3) return;
            var units = new List<Card> { hand[0], hand[1], hand[2] };
            foreach (var u in units) core.ZoneManager.MoveCard(u, core.Player1, Zone.Hand, Zone.Battlefield);
            int payerSeat = NetEntityMapper.SeatOf(core.Player1);
            int chooserSeat = NetEntityMapper.SeatOf(core.Player2);

            var sent = new List<MsgSelectRequest>();
            var selector = new NetworkTargetSelector
            {
                SendAsync = msg => { sent.Add(msg); return UniTask.CompletedTask; },
            };
            selector.Attach();
            try
            {
                Assert(TargetSelectionService.Current == selector, "代价整形：网络选择器已挂到引擎");

                // 两类畸形应答各验一遍：①全越界下标（旧口径=发动作废）；②超量+重复下标（旧口径=代价落到 3 个单位）
                for (int pass = 0; pass < 2; pass++)
                {
                    string kind = pass == 0 ? "全越界下标" : "超量+重复下标";
                    sent.Clear();
                    var task = TargetSelectionService.RequestAsync(new TargetSelectionRequest
                    {
                        Candidates = units.Cast<Entity>().ToList(),
                        MinCount = 1,
                        MaxCount = 1,
                        Chooser = core.Player2, // 代价候选 >1：选择权=对手（2026-11-02 定案）
                        Title = "为对手指定代价目标",
                        IsCostTarget = true,
                        CostPayer = core.Player1,
                        AllowCancel = false,
                    });
                    Assert(sent.Count == 1 && !sent[0].AllowCancel && sent[0].ChooserSeat == chooserSeat
                           && sent[0].Candidates.Length == 3,
                        $"{kind}：代价目标反问下发（不可取消·ChooserSeat={sent[0].ChooserSeat}·候选 {sent[0].Candidates.Length}）");
                    Assert(task.Status == UniTaskStatus.Pending, $"{kind}：引擎停在反问点等应答");

                    var answer = pass == 0 ? new[] { 99, -1, 3 } : new[] { 0, 1, 1, 2 };
                    bool consumed = selector.TryComplete(new MsgSelectResponse { RequestId = sent[0].RequestId, Indices = answer },
                        chooserSeat, out var reject);
                    Assert(consumed && string.IsNullOrEmpty(reject), $"{kind}：对手应答被消费（consumed={consumed}，reject={reject ?? "<null>"}）");
                    Assert(task.Status == UniTaskStatus.Succeeded, $"{kind}：RequestAsync 在应答后完成");
                    var got = task.Status == UniTaskStatus.Succeeded ? task.GetAwaiter().GetResult() : null;
                    Assert(got != null && got.Count == 1 && got[0] != null && units.Contains(got[0]),
                        $"{kind}：整形后恰 1 个合法代价目标——发动未被取消（结果={(got == null ? "null" : got.Count + " 个")}）");
                }

                // 空应答：不可取消的请求照旧引擎代选（既有口径不回退）
                sent.Clear();
                var emptyTask = TargetSelectionService.RequestAsync(new TargetSelectionRequest
                {
                    Candidates = units.Cast<Entity>().ToList(),
                    MinCount = 1,
                    MaxCount = 1,
                    Chooser = core.Player2,
                    IsCostTarget = true,
                    CostPayer = core.Player1,
                    AllowCancel = false,
                });
                if (sent.Count > 0)
                    selector.TryComplete(new MsgSelectResponse { RequestId = sent[0].RequestId, Indices = new int[0] }, chooserSeat, out _);
                var emptyGot = emptyTask.Status == UniTaskStatus.Succeeded ? emptyTask.GetAwaiter().GetResult() : null;
                Assert(emptyGot != null && emptyGot.Count == 1 && ReferenceEquals(emptyGot[0], units[0]),
                    "空应答：不可取消的请求引擎代选首个候选（既有口径）");

                // 可取消的请求不补齐（调用方口径不变）：选 1 个、MinCount=2 的应答原样返回
                sent.Clear();
                var cancelable = TargetSelectionService.RequestAsync(new TargetSelectionRequest
                {
                    Candidates = units.Cast<Entity>().ToList(),
                    MinCount = 2,
                    MaxCount = 2,
                    Chooser = core.Player2,
                    AllowCancel = true,
                });
                if (sent.Count > 0)
                    selector.TryComplete(new MsgSelectResponse { RequestId = sent[0].RequestId, Indices = new[] { 1 } }, chooserSeat, out _);
                var cancelableGot = cancelable.Status == UniTaskStatus.Succeeded ? cancelable.GetAwaiter().GetResult() : null;
                Assert(cancelableGot != null && cancelableGot.Count == 1 && ReferenceEquals(cancelableGot[0], units[1]),
                    "可取消的请求：不足 MinCount 的应答原样返回（不补齐——整形只管不可取消的请求）");
            }
            finally
            {
                selector.Detach();
            }
        }

        // ============================================================
        // 第五段：开局握手（DeckSubmit/MatchManifest + 卡组引用闭包校验，2026-09-22）
        // 口径：只核对卡组引用闭包（不做全池对比）。2026-11-05 ID 冻结收口后三层各带指纹：
        // 卡/效果层 ContentSig + 原子行 AtomicRowsHash + 衍生物绑定 TokenSig——ID 命中不再蕴含内容一致。
        // ============================================================

        private static void RunHandshakeSection()
        {
            Section("5. 开局握手（卡组引用闭包校验）");

            // 真实用户数据路径（Cards.json/Effects.json/原子表）——握手校验的对象就是卡组引用
            var pool = CardCatalog.LoadAll();
            Assert(pool.Count > 0, "卡池非空（Cards.json 有卡——握手段落依赖真实用户数据）");
            if (pool.Count == 0) return;

            var deckIds = pool.Select(c => c.ID).ToArray();
            var totalRows = CardCore.Attribute.AtomicEffectTable.GetAll().Count();
            var digest = NetMatchHandshake.ComputeDeckDigest(deckIds);
            Assert(!string.IsNullOrEmpty(digest.AtomicRowsHash) && digest.AtomicRowCount > 0,
                "闭包原子行摘要非空（卡组确有原子引用）");
            Assert(digest.AtomicRowCount <= totalRows,
                $"摘要只覆盖卡组引用的行（{digest.AtomicRowCount} ≤ 全表 {totalRows}——非全量对比口径）");
            var digestAgain = NetMatchHandshake.ComputeDeckDigest(deckIds);
            Assert(digest.AtomicRowsHash == digestAgain.AtomicRowsHash,
                "摘要计算确定性（同数据两次计算全等）");

            // ---- 5a. 正例：真实卡池组卡组提交 → 服务器通过 + 线格式往返 + 双座位下发 + 客户端双向校验 ----
            var submit = new MsgDeckSubmit
            {
                DeckName = "回环验证卡组",
                CardIds = deckIds,
                Digest = digest,
            };
            Assert(NetMatchHandshake.ValidateDeckSubmit(submit, out _),
                $"正例卡组提交通过（{deckIds.Length} 张，含效果/原子引用闭环检查）");

            var decodedSubmit = RoundTripMessage(NetworkMessageType.DeckSubmit, submit);
            Assert(decodedSubmit.DeckName == submit.DeckName
                   && decodedSubmit.CardIds.SequenceEqual(submit.CardIds)
                   && decodedSubmit.Digest.AtomicRowsHash == digest.AtomicRowsHash,
                "DeckSubmit 信封+帧往返无损（卡组 ID 与闭包摘要）");

            foreach (var seat in new[] { 0, 1 })
            {
                var manifestMsg = NetMatchHandshake.BuildMatchManifest(seat, deckIds, deckIds.Length);
                var decodedManifest = RoundTripMessage(NetworkMessageType.MatchManifest, manifestMsg);
                Assert(NetMatchHandshake.VerifyMatchManifest(decodedManifest, deckIds, out var clientReason),
                    $"座位 {seat} 客户端对局清单双向校验通过{(clientReason != null ? "（" + clientReason + "）" : "")}");
            }

            // ---- 5b. 反例：缺卡拒绝（卡表无此 ID——原先会静默打成缺卡对局） ----
            var withGhost = new MsgDeckSubmit
            {
                DeckName = "缺卡卡组",
                CardIds = deckIds.Concat(new[] { "C_DEADBEEF" }).ToArray(),
                Digest = NetMatchHandshake.ComputeDeckDigest(deckIds.Concat(new[] { "C_DEADBEEF" }).ToArray()),
            };
            Assert(!NetMatchHandshake.ValidateDeckSubmit(withGhost, out var ghostReason)
                   && ghostReason.Contains("卡表缺失"),
                $"缺卡提交被拒（reason 含\"卡表缺失\"：{ghostReason}）");

            // ---- 5c. 正例：同名卡重复合法（2026-10-11 构筑规则③；旧「每张卡唯一」铁律废止）----
            // 2026-10-26 修复回归：预组副本类卡组（同名多册、构筑界全绿）此前在此被拒——
            // 联机与构筑口径断裂。现重复卡提交须通过；唯一键超额拦截见 ValidateDeckSubmit
            //（ComposerCatalog.DeckUniqueSlots，唯一门每卡组限 1 张；同名范围光环 2026-12-03 起
            //  改为警告制，服务器不再硬拦）。
            // 重复样本取首张无唯一键卡（带唯一键卡重复属 5c 反向语义，池序不稳）。
            string dupSample = null;
            foreach (var id in deckIds)
            {
                var c = SynergyUI.CardCatalog.GetById(id);
                if (c != null && CardCore.ComposerCatalog.DeckUniqueSlots(c).Count == 0) { dupSample = id; break; }
            }
            if (dupSample != null)
            {
                var withDup = new MsgDeckSubmit
                {
                    DeckName = "重复卡组",
                    CardIds = deckIds.Concat(new[] { dupSample }).ToArray(),
                    Digest = NetMatchHandshake.ComputeDeckDigest(deckIds.Concat(new[] { dupSample }).ToArray()),
                };
                string dupReason;
                bool dupOk = NetMatchHandshake.ValidateDeckSubmit(withDup, out dupReason);
                Assert(dupOk, $"同名重复卡组提交应通过（2026-10-11 构筑规则③对齐）：{dupReason}");
            }
            else
            {
                Assert(false, "卡池无任何不带唯一键的卡——5c 重复样本缺失");
            }

            // ---- 5d. 反例：闭包原子行摘要漂移 / 缺失 ----
            var driftSubmit = new MsgDeckSubmit
            {
                DeckName = "摘要漂移",
                CardIds = deckIds,
                Digest = new NetDeckDigest { AtomicRowsHash = "00000000", AtomicRowCount = digest.AtomicRowCount },
            };
            Assert(!NetMatchHandshake.ValidateDeckSubmit(driftSubmit, out var driftReason)
                   && driftReason.Contains("原子行摘要不一致"),
                $"原子行摘要漂移被拒（{driftReason}）");

            var noDigestSubmit = new MsgDeckSubmit { DeckName = "无摘要", CardIds = deckIds, Digest = null };
            Assert(!NetMatchHandshake.ValidateDeckSubmit(noDigestSubmit, out var noDigestReason)
                   && noDigestReason.Contains("未随提交携带"),
                $"缺摘要提交被拒（{noDigestReason}）");

            // ---- 5e. 反例：客户端侧——服务器摘要漂移 / 卡组回显不符 ----
            var tamperedManifest = NetMatchHandshake.BuildMatchManifest(0, deckIds, deckIds.Length);
            tamperedManifest.OwnDeckDigest = new NetDeckDigest
            {
                AtomicRowsHash = "FFFFFFFF",
                AtomicRowCount = digest.AtomicRowCount,
            };
            Assert(!NetMatchHandshake.VerifyMatchManifest(tamperedManifest, deckIds, out var clientDrift)
                   && clientDrift.Contains("原子行摘要不一致"),
                $"客户端拒绝摘要漂移的服务器（{clientDrift}）");

            var echoTampered = NetMatchHandshake.BuildMatchManifest(0,
                Enumerable.Reverse(deckIds).ToArray(), deckIds.Length);
            Assert(!NetMatchHandshake.VerifyMatchManifest(echoTampered, deckIds, out var echoReason)
                   && echoReason.Contains("回显"),
                $"客户端拒绝卡组回显不符（{echoReason}）");

            // ---- 5f. 反例：ContentSig（2026-11-05 ID 冻结收口·协议 v8）----
            // 漂移（同 ID 不同内容）——ID 命中不再蕴含内容一致，指纹段必须拦下
            var contentDrift = new MsgDeckSubmit
            {
                DeckName = "内容指纹漂移",
                CardIds = deckIds,
                Digest = new NetDeckDigest
                {
                    AtomicRowsHash = digest.AtomicRowsHash,
                    AtomicRowCount = digest.AtomicRowCount,
                    TokenSig = digest.TokenSig,
                    ContentSig = "00000000",
                },
            };
            Assert(!NetMatchHandshake.ValidateDeckSubmit(contentDrift, out var contentReason)
                   && contentReason.Contains("内容指纹不一致"),
                $"卡/效果内容指纹漂移被拒（{contentReason}）");

            // 旧客户端（协议 v7 及以前——Digest 无 ContentSig 段）
            var legacySubmit = new MsgDeckSubmit
            {
                DeckName = "旧版客户端",
                CardIds = deckIds,
                Digest = new NetDeckDigest
                {
                    AtomicRowsHash = digest.AtomicRowsHash,
                    AtomicRowCount = digest.AtomicRowCount,
                    TokenSig = digest.TokenSig,
                },
            };
            Assert(!NetMatchHandshake.ValidateDeckSubmit(legacySubmit, out var legacyReason)
                   && legacyReason.Contains("未随提交携带内容指纹摘要"),
                $"旧版客户端（无 ContentSig）被拒并点名升级（{legacyReason}）");

            // 客户端侧同口径：服务器缺 ContentSig / 指纹漂移
            var noSigManifest = NetMatchHandshake.BuildMatchManifest(0, deckIds, deckIds.Length);
            noSigManifest.OwnDeckDigest = new NetDeckDigest
            {
                AtomicRowsHash = digest.AtomicRowsHash,
                AtomicRowCount = digest.AtomicRowCount,
                TokenSig = digest.TokenSig,
            };
            Assert(!NetMatchHandshake.VerifyMatchManifest(noSigManifest, deckIds, out var noSigReason)
                   && noSigReason.Contains("未携带内容指纹摘要"),
                $"客户端拒绝无 ContentSig 的服务器（{noSigReason}）");
            var sigTampered = NetMatchHandshake.BuildMatchManifest(0, deckIds, deckIds.Length);
            sigTampered.OwnDeckDigest.ContentSig = "DEADBEEF";
            Assert(!NetMatchHandshake.VerifyMatchManifest(sigTampered, deckIds, out var sigReason)
                   && sigReason.Contains("内容指纹不一致"),
                $"客户端拒绝 ContentSig 漂移的服务器（{sigReason}）");

            // 构成断言：指纹段确实覆盖卡层（同 ID 改 ConfigHash → 摘要必须变）
            // hash 列由「Tools/重推导测试卡表费用与ID」回填——未回填时此处响亮红提示先跑回填
            var hashSample = pool.FirstOrDefault(c => !string.IsNullOrEmpty(c.ConfigHash));
            Assert(hashSample != null,
                "卡表 hash 指纹列已回填（存在 ConfigHash 非空卡——若红：先跑 Tools/重推导测试卡表费用与ID）");
            if (hashSample != null)
            {
                string original = hashSample.ConfigHash;
                hashSample.ConfigHash = "TESTDRIFT"; // 内存模拟「另一端同 ID 不同内容」
                var driftedDigest = NetMatchHandshake.ComputeDeckDigest(deckIds);
                // 漂移态下用改前摘要提交（= 旧客户端按旧内容算的指纹）——必须被指纹段拦下
                var sameIdDiffContent = new MsgDeckSubmit
                {
                    DeckName = "同ID不同内容",
                    CardIds = deckIds,
                    Digest = digest,
                };
                bool sidRejected = !NetMatchHandshake.ValidateDeckSubmit(sameIdDiffContent, out var sidReason);
                hashSample.ConfigHash = original; // 还原（目录缓存是共享态）
                Assert(sidRejected && sidReason.Contains("内容指纹不一致"),
                    $"两端同 ID 不同内容在握手期被拒（{sidReason}——ID 冻结后旧防线已拆，指纹段是唯一闸）");
                Assert(driftedDigest.ContentSig != digest.ContentSig
                       && driftedDigest.AtomicRowsHash == digest.AtomicRowsHash,
                    "同 ID 改 ConfigHash → ContentSig 变而原子行摘要不变（三层各管各段）");
            }

            // 协议版本闸（v8 起）：单源判定函数——接线点 NetRoom.OnMessage（服务器上行，
            // 对局/大厅共用）与 NetGameClient.Dispatch（客户端下行）/两处 AI 回环 Dispatch
            Assert(!NetworkProtocol.IsCompatible(0)                                     // legacy 草稿期
                   && !NetworkProtocol.IsCompatible((ushort)(NetworkProtocol.Version + 1)) // 未来版本
                   && NetworkProtocol.IsCompatible(NetworkProtocol.Version),
                $"协议版本闸判定（本端 v{NetworkProtocol.Version}，非本端一律拒）");
            Assert(NetworkProtocol.MismatchText(7).Contains("协议不兼容") && NetworkProtocol.MismatchText(7).Contains("升级"),
                "失配文案单源（含「协议不兼容」与「升级」——Error 帧与断连日志共用）");
        }

        // ============================================================
        // 第六段：真实 socket 会话（M2 冒烟，2026-09-23）：
        // 进程内起 NetSessionServer（真实 TCP）+ 双玩家客户端 + 观战客户端——
        // 房间分座/抢座拒绝 → DeckSubmit→MatchManifest 握手 → intent 拒绝 Error 帧 →
        // 脚本化整局（SkipStandby/出牌/放地/让行/EndTurn，回合上限后认输兜底）→
        // 隐藏过滤（玩家不见对方抽的牌）/观战全信息/快照往返 全链路断言。
        // ============================================================

        private static void RunSocketSection()
        {
            Section("6. 真实 socket 会话（M2 冒烟）");

            var pool = CardCatalog.LoadAll();
            Assert(pool.Count >= 2, $"卡池 ≥2 张（socket 段依赖真实用户数据，实际 {pool.Count}）");
            if (pool.Count < 2) return;

            var deckIds = pool.Select(c => c.ID).Distinct().Take(30).ToArray();
            var submit = new MsgDeckSubmit
            {
                DeckName = "socket冒烟",
                CardIds = deckIds,
                Digest = NetMatchHandshake.ComputeDeckDigest(deckIds),
            };

            var server = new NetSessionServer("verify", null);
            server.Start(0); // OS 分配空闲口
            try
            {
                var a = new SocketTestClient(); a.Connect(server.Port);
                var b = new SocketTestClient(); b.Connect(server.Port);
                var spec = new SocketTestClient(); spec.Connect(server.Port);

                // ---- 6a. 分座：A 指定 0 / 抢座反例 / B 指定 1 / 观战 ----
                a.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify", WantSeat = 0, Nickname = "A" });
                PumpAndReceive(server, 300, a);
                Assert(a.LastRoomState != null
                    && a.LastRoomState.Phase == (int)NetRoomPhase.Waiting
                    && a.LastRoomState.Players[0].Connected && a.LastRoomState.Players[0].Nickname == "A",
                    "A 分到椅子 0（RoomState=Waiting）");

                var rogue = new SocketTestClient(); rogue.Connect(server.Port);
                rogue.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify", WantSeat = 0, Nickname = "抢座" });
                PumpAndReceive(server, 300, rogue);
                Assert(rogue.Errors.Any(e => e.Context == "JoinRoom" && e.Reason.Contains("占用")),
                    "抢已占座位被拒（Error 帧 Context=JoinRoom）");
                rogue.Close();

                b.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify", WantSeat = 1, Nickname = "B" });
                spec.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify", AsSpectator = true, Nickname = "S" });
                PumpAndReceive(server, 300, a, b, spec);
                Assert(a.LastRoomState != null && a.LastRoomState.Phase == (int)NetRoomPhase.Waiting
                    && a.LastRoomState.Players[1].Connected && a.LastRoomState.SpectatorCount == 1,
                    "双玩家位满仍 Waiting（就绪层 2026-10-28：等准备+房主开局；观战 1 人）");

                // 就绪层（2026-10-28）：B 准备 → **泵至服务器落定（房主可观 GuestReady）** → A（房主椅0）开局。
                // 修复（2026-11-05）：旧写法 Ready/Start 背靠背发送——服务器按连接序先处理 A 队列里的
                // RoomStart（B 的 RoomReady 尚未处理、_ready[1] 仍 false）确定性被拒，房间永不进
                // DeckSubmit。真实客户端等看到 GuestReady 才点开局，驱动对齐该时序。
                b.Send(NetworkMessageType.RoomReady, new MsgRoomReady { Ready = true });
                for (int i = 0; i < 100 && a.LastRoomState?.GuestReady != true; i++)
                    PumpAndReceive(server, 30, a, b, spec);
                Assert(a.LastRoomState?.GuestReady == true, "房主可观 GuestReady（B 就绪已落定）");
                // 空载荷传 (object)null（镜像生产端 LobbyScreen/NetAiFiller）：BuildEnvelope 对 null 短路为
                // 空 byte[]——旧写法 new object() 令 Send<T=object> 走 MemoryPack 序列化，抛
                // 「System.Object is not registered」被 Send 的 try-catch 静默吞掉并置 Disconnected——
                // RoomStart 从未发出、A 哑死（socket 冒烟自就绪层上线以来的真凶，非时序问题）。
                a.Send(NetworkMessageType.RoomStart, (object)null);
                for (int i = 0; i < 100 && (a.LastRoomState == null || a.LastRoomState.Phase != (int)NetRoomPhase.DeckSubmit); i++)
                    PumpAndReceive(server, 30, a, b, spec);
                Assert(a.LastRoomState != null && a.LastRoomState.Phase == (int)NetRoomPhase.DeckSubmit,
                    $"客人准备+房主开局 → DeckSubmit（取证：phase={a.LastRoomState?.Phase} guestReady={a.LastRoomState?.GuestReady}"
                    + $" A收Error=[{string.Join("；", a.Errors.Select(e => e.Context + ":" + e.Reason))}]）");

                // ---- 6b. 握手（真实 socket 驱动 §11 消息流）----
                a.Send(NetworkMessageType.DeckSubmit, submit);
                b.Send(NetworkMessageType.DeckSubmit, submit);
                for (int i = 0; i < 100 && (a.Manifest == null || b.Manifest == null); i++)
                    PumpAndReceive(server, 30, a, b, spec);
                Assert(a.Manifest != null && b.Manifest != null, "双座位收到 MatchManifest");
                if (a.Manifest == null || b.Manifest == null) return;

                Assert(a.Manifest.OwnSeat + b.Manifest.OwnSeat == 1, "引擎座位互补（换先手映射）");
                int firstSeat = a.LastRoomState?.FirstSeatThisMatch ?? -1;
                Assert(firstSeat == 0 || firstSeat == 1, $"RoomState 广播本局先手椅位（{firstSeat}）");
                Assert(a.Manifest.OwnSeat == (firstSeat == 0 ? 0 : 1)
                    && b.Manifest.OwnSeat == (firstSeat == 0 ? 1 : 0),
                    "椅位→引擎座位映射与先手一致（A=椅0）");
                a.MyEngineSeat = a.Manifest.OwnSeat;
                b.MyEngineSeat = b.Manifest.OwnSeat;
                Assert(NetMatchHandshake.VerifyMatchManifest(a.Manifest, deckIds, out var reasonA),
                    $"A 客户端侧清单校验通过{(reasonA != null ? "（" + reasonA + "）" : "")}");
                Assert(NetMatchHandshake.VerifyMatchManifest(b.Manifest, deckIds, out _),
                    "B 客户端侧清单校验通过");

                // ---- 6c. 拒绝语义：必失败 intent → Error 帧回发（§5 M2 落地）----
                a.Send(NetworkMessageType.IntentPlayCard,
                    new MsgIntentPlayCard { CardRuntimeId = 999999, FromZone = (int)Zone.Hand });
                PumpAndReceive(server, 300, a, b, spec);
                Assert(a.Errors.Any(e => e.Context == "IntentPlayCard"),
                    "非法 intent 被 Error 帧拒绝（RuntimeId 不存在）");

                // ---- 6d. 整局脚本（双客户端 intent 驱动；回合上限后认输兜底）----
                // 2026-11-15 地牌改版校参：放地不再锁色（ModeIndex=-1）→ bot 放地成功率 100% →
                // 资源/出牌/结算量上升 → 局变长变真，90s wall-clock 跑不完 30 回合兜底（实证：
                // 禁放地=314 全绿/放地=249+6 超时红，M3 对拍全等排除逻辑回归）。超时 90→240s +
                // 认输兜底 30→22 回合，给「放地充分」的真实局长留余量。
                var sw = System.Diagnostics.Stopwatch.StartNew();
                bool conceded = false;
                while (sw.ElapsedMilliseconds < 240000)
                {
                    server.Pump();
                    a.Receive(5); b.Receive(5); spec.Receive(5);

                    // 二期 B：人类座位事件流=FxOnly 白名单（不含 GameOverEvent）——终局信号改房态
                    if (a.LastRoomState?.Phase == (int)NetRoomPhase.Finished) break;

                    var snap = a.LastSnapshot ?? b.LastSnapshot;
                    if (!conceded && snap != null && snap.CurrentTurn > 22)
                    {
                        conceded = true;
                        a.Send<object>(NetworkMessageType.IntentConcede, null);
                        continue;
                    }

                    ScriptClient(a);
                    ScriptClient(b);
                }

                for (int i = 0; i < 50; i++) // 终局冲刷
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10); spec.Receive(10);
                    if (a.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                        && b.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                        && spec.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                        && a.FullLines.Count > 0 && spec.FullLines.Count > 0) // 全量行到达才算冲刷完
                        break;
                }

                Assert(a.LastRoomState?.Phase == (int)NetRoomPhase.Finished, "整局到达终局（RoomState(Finished)——FxOnly 无 GameOverEvent）");
                Assert(a.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                    && b.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                    && spec.LastRoomState?.Phase == (int)NetRoomPhase.Finished,
                    "三方 RoomState(Finished)（正常终局/断线作废统一收口）");
                Assert(!a.Disconnected && !b.Disconnected && !spec.Disconnected, "全程无意外断线");

                // ---- 6e. 回合推进与快照 ----
                Assert(a.SnapshotsReceived >= 2 && b.SnapshotsReceived >= 2, "双客户端持续收到快照（稳定决策点取样）");
                int lastTurn = Math.Max(a.LastSnapshot?.CurrentTurn ?? 0, b.LastSnapshot?.CurrentTurn ?? 0);
                Assert(lastTurn >= 3, $"回合推进 ≥3（实际 {lastTurn}——SkipStandby/EndTurn/折返链路通）");

                // ---- 6f. FxOnly 语义（二期 B·v18）：白名单子集到达 + 零非白名单泄漏 ----
                Assert(a.Events.Count > 0 && spec.Events.Count > 0, "事件流到达（玩家+观战——FxOnly）");
                Assert(a.Events.Any(e => e.EventType == nameof(StackResolutionEndEvent))
                        && spec.Events.Any(e => e.EventType == nameof(StackResolutionEndEvent)),
                    "FxOnly 含帧切分事件（StackResolutionEnd——NetFilmSource 步帧依据）");
                int distinctTypes = a.Events.Select(e => e.EventType).Distinct().Count();
                Assert(distinctTypes >= 3,
                    $"FxOnly 类型多样性（{distinctTypes} 种 ≥3——帧切分+骨架+演出类必有）");
                Assert(a.Events.Concat(spec.Events).All(e => NetFxEventWhitelist.Allows(e.EventType)),
                    "FxOnly 零非白名单泄漏（抽牌/入墓/连锁询问等不出事件流）");
                Assert(!a.Events.Any(e => e.EventType == nameof(CardDrawEvent))
                    && !a.Events.Any(e => e.EventType == nameof(GameOverEvent)),
                    "抽牌/终局事件不进 FxOnly（行流/房态承担）");

                // 隐藏过滤函数覆盖（直调取证——FxOnly 不走座位过滤，Full 档位过滤逻辑在此保全）：
                // 取一条**对手**抽牌事件（己方抽牌本就可见），Filter(hidden) 后 DrawnCard 置 Null、
                // 无 hidden 保留；无对手抽牌（理论不可达）则跳过本条。
                var oppDraw = NetEventProjector.Events
                    .Where(e => e.EventType == nameof(CardDrawEvent) && SeatOfParam(e, "Player") == 1 - a.MyEngineSeat)
                    .FirstOrDefault();
                if (oppDraw != null)
                {
                    var hidden = NetEventSeatFilter.HiddenCardIds(GameCore.Instance, a.MyEngineSeat);
                    // 抽牌事件发生在对局中——该卡终局可能已离手（打出/入墓），不在当前 hidden 集；
                    // 注入该卡 RuntimeId 模拟「抽牌时刻在手」，验证过滤函数契约（hidden 命中 ⇒ 置 Null）。
                    var drawnRid = oppDraw.Params?.FirstOrDefault(p => p.FieldName == "DrawnCard")
                        ?.EntityRefs?[0]?.RuntimeId ?? 0;
                    if (drawnRid != 0 && !hidden.Contains(drawnRid)) hidden.Add(drawnRid);
                    var filtered = NetEventSeatFilter.Filter(oppDraw, hidden);
                    Assert(filtered != null && HiddenOrAbsent(filtered, "DrawnCard"),
                        "NetEventSeatFilter.Filter 置 Null DrawnCard（Full 档隐藏过滤函数行为保全）");
                    var raw = NetEventSeatFilter.Filter(oppDraw, null);
                    Assert(raw != null && !HiddenOrAbsent(raw, "DrawnCard"),
                        "无 hidden 集时 DrawnCard 保留（观战/己方口径）");
                }

                // ---- 6f-2. v15 战报行流（P3 后人类/观战的唯一行源；2026-11-11 C 案）----
                Assert(a.LogLines.Count > 0 && spec.LogLines.Count > 0, "战报行流到达（玩家+观战）");
                Assert(a.LogLines.Any(l => l.Text != null && l.Text.Contains("回合")),
                    "A 行流含回合骨架行（服务端 MatchLogRenderer 渲染）");
                Assert(a.LogLines.Any(l => (l.Flags & (byte)MatchLogLineFlags.GameOver) != 0),
                    "A 行流含 GameOver 旗标（终局收口单源）");

                // ---- 6f-3. v18 终局全量行（二期 B·MatchLogFull）：行数对齐 + R1/R2 替换差 + EventId 对齐 ----
                Assert(a.FullLines.Count > 0 && b.FullLines.Count > 0 && spec.FullLines.Count > 0,
                    $"MatchLogFull 到达三方（A×{a.FullLines.Count}/B×{b.FullLines.Count}/观战×{spec.FullLines.Count}）");
                Assert(a.FullLines.Count == a.LogLines.Count,
                    $"座位视角全量行数=遮蔽行数（{a.FullLines.Count} vs {a.LogLines.Count}——遮蔽只替换文本不减行）");
                int idAligned = 0;
                for (int i = 0; i < Math.Min(a.FullLines.Count, a.LogLines.Count); i++)
                    if (a.FullLines[i].EventId == a.LogLines[i].EventId) idAligned++;
                Assert(idAligned == Math.Min(a.FullLines.Count, a.LogLines.Count),
                    $"全量行与遮蔽行 EventId 逐行对齐（{idAligned}/{a.LogLines.Count}）");
                int textDiff = 0;
                for (int i = 0; i < Math.Min(a.FullLines.Count, a.LogLines.Count); i++)
                    if (a.FullLines[i].Text != a.LogLines[i].Text) textDiff++;
                // R1/R2 替换差 = 卡组/对局相关（本段 socket 标准卡组可能无可遮蔽行——文本差异的服务端
                // 真值对账在 TideServer V11.f；此处只取证不断言）
                Debug.Log($"[NetVerify] 全量↔遮蔽文本差异 {textDiff} 行（R1/R2 有则必达——0=本局无可遮蔽行）");
                Assert(spec.FullLines.Count == spec.LogLines.Count
                    && !spec.FullLines.Where((l, i) => i < spec.LogLines.Count && l.Text != spec.LogLines[i].Text).Any(),
                    "观战视角全量行=行流（-1 流本就无遮蔽——逐行同文）");

                var specSnap = spec.FirstSnapshot ?? spec.LastSnapshot;
                Assert(specSnap != null && specSnap.Hands.All(h => h.Count == 0
                    || (h.OwnRuntimeIds != null && h.OwnRuntimeIds.Length == h.Count)),
                    "观战快照双方手牌全展开（OwnRuntimeIds 满员）");
                Assert(specSnap != null && specSnap.ZoneCards.Count(z => (Zone)z.Zone == Zone.Hand) == 2,
                    "观战快照含双方手牌区（fullInfo）");
                var aLast = a.LastSnapshot;
                Assert(aLast != null
                    && (aLast.Hands.First(h => h.Seat == 1 - a.MyEngineSeat).OwnRuntimeIds?.Length ?? 0) == 0,
                    "玩家快照对方手牌只见数量");

                Debug.Log($"[NetVerify] socket 冒烟：事件 A×{a.Events.Count}/B×{b.Events.Count}/观战×{spec.Events.Count}，" +
                    $"快照 A×{a.SnapshotsReceived}/B×{b.SnapshotsReceived}，Error A×{a.Errors.Count}/B×{b.Errors.Count}，" +
                    $"终局回合 {lastTurn}（先手椅位 {firstSeat}）");

                // 二期 C 段 8 素材：FxOnly 事件流/行流/全量行/首快照（黑盒客户端实收数据）
                _fxEvents = a.Events.ToArray();
                _fxLines = a.LogLines.ToArray();
                _fxFull = a.FullLines.ToArray();
                _fxSnapshot = a.FirstSnapshot ?? a.LastSnapshot;

                a.Close(); b.Close(); spec.Close();
            }
            finally
            {
                server.Stop();
            }
        }

        // ============================================================
        // 第六a段（2026-12-13）：对局中客人断线判负——引擎座位口径的回归用例
        // 背景：NetRoom.OnDisconnect 把「椅子号」传给 NetBattleChannel.EndByDisconnect，而后者按「引擎座位」
        // （Player1=0）找断开方；引擎座位=椅子号是否本局先手（StartMatch 映射），先手随先手方式/掷币变化——
        // 修复（改传 conn.MatchSeat）前，1 号椅先手的局里断线判负落在还连着的对家身上。本段两种落座各跑一局，
        // 两局里「客人椅子号 ≠ 客人引擎座位」都成立（修复前必判反）：
        //   ① 房主=椅0、客人=椅1，先手方式=2（椅 1 先手→客人=引擎座位 0）→ 客人断开，胜者=引擎座位 1（房主）；
        //   ② 房主=椅1、客人=椅0，先手方式=2（椅 1 先手→客人=引擎座位 1）→ 客人断开，胜者=引擎座位 0（房主）。
        // 先手方式按椅子号定（NetBattleChannel.BeginDeckPickPhase：1=椅 0 先手 2=椅 1 先手 0=掷币），不看房主身份——
        // v17 起房主可落任意椅，所以「房主坐椅 1 + 方式 1」其实是客人先手（椅子号=引擎座位，对旧写法无判别力）。
        // 夹具口径：房主进房必须自报 IsHost（v17 房主身份不跟座位走；未自报时服务器回落「椅 0 现占者」——
        // 用例②里坐椅 0 的是客人，不自报就会把客人当房主，房主发先手设置被拒）。
        // 判据：引擎终局事件（GameOverEvent 的 Winner/Loser 引擎座位 + Reason=Concede）、房间相位 Finished、
        // 留守方仍在线并看到断开座位离线。房主断开=解散整房（不判胜负），不在本段。
        // ============================================================
        private static void RunDisconnectSection(List<CardData> deck)
        {
            Section("6a. 对局中客人断线判负（引擎座位口径）");
            var deckIds = deck.Select(c => c.ID).Distinct().Take(30).ToArray();
            var submit = new MsgDeckSubmit
            {
                DeckName = "断线判负验证",
                CardIds = deckIds,
                Digest = NetMatchHandshake.ComputeDeckDigest(deckIds),
            };
            // { 房主椅, 客人椅, 先手方式（1=椅 0 先手 2=椅 1 先手）, 期望胜者引擎座位 }
            int[][] cases = { new[] { 0, 1, 2, 1 }, new[] { 1, 0, 2, 0 } };
            foreach (var c in cases)
            {
                int hostChair = c[0], guestChair = c[1], firstMove = c[2], expectWinnerSeat = c[3];
                string tag = $"断线判负〔房主椅{hostChair}/客人椅{guestChair}/先手方式{firstMove}〕";
                var server = new NetSessionServer("verify-disc", null);
                server.Start(0); // OS 分配空闲口
                SocketTestClient host = null, guest = null;
                int overCount = 0, winSeat = -1, loseSeat = -1;
                GameOverReason overReason = default;
                Action<GameOverEvent> onGameOver = e =>
                {
                    overCount++;
                    winSeat = NetEntityMapper.SeatOf(e.Winner);
                    loseSeat = NetEntityMapper.SeatOf(e.Loser);
                    overReason = e.Reason;
                };
                EventManager.Instance.Subscribe<GameOverEvent>(onGameOver);
                try
                {
                    host = new SocketTestClient(); host.Connect(server.Port);
                    guest = new SocketTestClient(); guest.Connect(server.Port);
                    host.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify-disc", WantSeat = hostChair, Nickname = "H", IsHost = true });
                    PumpAndReceive(server, 300, host);
                    guest.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "verify-disc", WantSeat = guestChair, Nickname = "G" });
                    host.Send(NetworkMessageType.RoomSettings, new MsgRoomSettings { FirstMoveMode = firstMove, ShuffleMode = 0, Seed = 1 });
                    PumpAndReceive(server, 300, host, guest);
                    var hostSeat = host.LastRoomState?.Players?.FirstOrDefault(p => p != null && p.Seat == hostChair);
                    var guestSeat = host.LastRoomState?.Players?.FirstOrDefault(p => p != null && p.Seat == guestChair);
                    Assert(hostSeat != null && guestSeat != null && hostSeat.IsHost && !guestSeat.IsHost,
                        $"{tag}：房主身份在房主椅 {hostChair}（进房自报，不回落椅 0）");
                    Assert(host.LastRoomState != null && host.LastRoomState.Phase == (int)NetRoomPhase.Waiting
                        && host.LastRoomState.FirstMoveMode == firstMove,
                        $"{tag}：房间 Waiting、先手方式已设为 {firstMove}");
                    guest.Send(NetworkMessageType.RoomReady, new MsgRoomReady { Ready = true });
                    for (int i = 0; i < 100 && host.LastRoomState?.GuestReady != true; i++)
                        PumpAndReceive(server, 30, host, guest);
                    Assert(host.LastRoomState?.GuestReady == true, $"{tag}：客人就绪落定");
                    // 空载荷传 (object)null（同 6a：new object() 会走 MemoryPack 序列化抛异常被静默吞掉）
                    host.Send<object>(NetworkMessageType.RoomStart, null);
                    for (int i = 0; i < 100 && (host.LastRoomState == null || host.LastRoomState.Phase != (int)NetRoomPhase.DeckSubmit); i++)
                        PumpAndReceive(server, 30, host, guest);
                    Assert(host.LastRoomState?.Phase == (int)NetRoomPhase.DeckSubmit, $"{tag}：进入选卡组相位");
                    if (host.LastRoomState?.Phase != (int)NetRoomPhase.DeckSubmit) continue;

                    host.Send(NetworkMessageType.DeckSubmit, submit);
                    guest.Send(NetworkMessageType.DeckSubmit, submit);
                    for (int i = 0; i < 100 && (host.Manifest == null || guest.Manifest == null || host.LastSnapshot == null); i++)
                        PumpAndReceive(server, 30, host, guest);
                    host.MyEngineSeat = host.Manifest?.OwnSeat ?? -1;
                    guest.MyEngineSeat = guest.Manifest?.OwnSeat ?? -1;
                    Assert(host.Manifest != null && guest.Manifest != null && host.LastSnapshot != null
                        && server.Room.Phase == NetRoomPhase.Playing,
                        $"{tag}：对局进行中（双方收到清单、房主已收首快照）");
                    if (host.Manifest == null || guest.Manifest == null || server.Room.Phase != NetRoomPhase.Playing) continue;

                    int guestEngineSeat = guest.MyEngineSeat;
                    int firstChair = firstMove == 1 ? 0 : 1; // 先手按椅子号定（方式 1=椅 0、2=椅 1）
                    Assert(guestEngineSeat == (guestChair == firstChair ? 0 : 1) && guestEngineSeat != guestChair,
                        $"{tag}：客人椅子号 {guestChair} ≠ 客人引擎座位 {guestEngineSeat}（本用例对「按椅子号找断开方」的旧写法有判别力）");
                    Assert(GameCore.Instance != null && GameCore.Instance.StateManager.CurrentState == GameState.Running,
                        $"{tag}：断开前引擎处于 Running");

                    guest.Close(); // 客人对局中断开
                    for (int i = 0; i < 200 && server.Room.Phase != NetRoomPhase.Finished; i++)
                        PumpAndReceive(server, 30, host);
                    Assert(server.Room.Phase == NetRoomPhase.Finished, $"{tag}：断开后房间收口到 Finished");
                    Assert(overCount == 1 && loseSeat == guestEngineSeat && winSeat == expectWinnerSeat
                        && overReason == GameOverReason.Concede,
                        $"{tag}：断开方（引擎座位 {guestEngineSeat}）判负、留守方（引擎座位 {expectWinnerSeat}）胜"
                        + $"（实际 终局事件×{overCount} 胜={winSeat} 负={loseSeat} reason={overReason}）");
                    var guestSeatInfo = host.LastRoomState?.Players?.FirstOrDefault(p => p != null && p.Seat == guestChair);
                    Assert(!host.Disconnected && host.LastRoomState != null
                        && host.LastRoomState.Phase == (int)NetRoomPhase.Finished
                        && (guestSeatInfo == null || !guestSeatInfo.Connected),
                        $"{tag}：留守方仍在线、房态 Finished、断开座位显示离线");
                }
                catch (Exception ex)
                {
                    Assert(false, $"{tag}：异常 {ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    EventManager.Instance.Unsubscribe<GameOverEvent>(onGameOver);
                    host?.Close();
                    guest?.Close();
                    server.Stop();
                }
            }
        }

        // ============================================================
        // 第六c段（二期 C·2026-11-11）：联机帧生产数据层——FxOnly 事件流 + 行流 + 快照
        // → NetFilmSource 帧切割/演出映射/行归帧/录制封卷/MatchLogFull 回填，全程真数据。
        // ============================================================

        private static NetEvent[] _fxEvents;
        private static NetLogLine[] _fxLines, _fxFull;
        private static MsgGameStateSync _fxSnapshot;

        private static void RunNetFilmSection()
        {
            Section("6c. 联机帧生产（NetFilmSource：切帧/映射/行归帧/录制回填）");
            if (_fxEvents == null || _fxEvents.Length == 0 || _fxLines == null || _fxLines.Length == 0)
            {
                Assert(false, "素材缺失（段 6 未产 FxOnly 流——前置段失败？）");
                return;
            }
            int mySeat2 = _fxSnapshot?.ViewerSeat ?? 0;
            Assert(mySeat2 == 0 || mySeat2 == 1, $"首快照带观看座位（{mySeat2}）");

            // 帧生产单测（播放器=null：帧只进剧本不驱动播放循环——同步时钟下「等下一帧」会自旋
            // 卡死编辑器主线程；播放循环本身由回放验证器 C/D 段覆盖）。
            int applied = 0, emitted = 0;
            var source = new NetFilmSource(null,
                snap => snap == null ? null : BattleView.BuildNet(snap),
                _ => applied++,
                lines => emitted += lines.Count,
                "我方", "对手", record: true);

            source.OnSnapshot(_fxSnapshot); // 首快照：视角定格+建剧本+帧 #0
            source.OnEventBatch(_fxEvents); // 整局 FxOnly 流（帧切割+映射——帧进剧本）
            source.OnLogLines(_fxLines);    // 整局行流（无播放器=空闲，即时放出路径）
            source.OnMatchFinished();       // 封卷落盘（未归帧行按 EventId 归帧）

            // 帧切割：步帧数=StackResolutionEnd 数；LastEventId 严格递增；末态无积压行
            int stepEnds = _fxEvents.Count(e => e.EventType == nameof(StackResolutionEndEvent));
            Assert(source.Film != null && source.Film.Frames.Count == stepEnds + 1,
                $"步帧数==StackResolutionEnd+1（{source.Film?.Frames.Count ?? 0} vs {stepEnds}+1——帧 #0 开局 View）");
            bool mono = true;
            for (int i = 1; i < source.Film.Frames.Count; i++)
                if (source.Film.Frames[i].LastEventId <= source.Film.Frames[i - 1].LastEventId) { mono = false; break; }
            Assert(mono, "帧 LastEventId 严格递增（帧序=事件序）");
            Assert(source.Film.Frames[0].Kind == BattleFrameKind.View && source.Film.Frames[0].View != null,
                "帧 #0=开局 View（首快照）");
            source.Tick();
            Assert(emitted >= _fxLines.Length - CountFramedLines(source.Film),
                $"全量行都有着落（帧内 {CountFramedLines(source.Film)} + 放出 {emitted} >= 行流 {_fxLines.Length}）");

            // 演出映射：帧内 op 总数>0（FxOnly→op 映射在链——真局必有伤害/指示物/入场类指令）
            int opCount = 0, preCount = 0, combatShots = 0;
            foreach (var f in source.Film.Frames)
            {
                opCount += f.Ops.Count;
                preCount += f.PreOps.Count;
                if (f.Combat != null) combatShots++;
            }
            Assert(opCount > 0, $"帧内演出指令 {opCount} 条（>0——映射在链；PreOps×{preCount}）");
            Assert(emitted > 0 || CountFramedLines(source.Film) > 0, "行有出路（放出/归帧）");

            // 录制封卷：剧本可读回 + MatchLogFull 回填 FullText（有差异行的局全量必达）
            var id = source.MatchId;
            Assert(!string.IsNullOrEmpty(id) && BattleFilmStore.Has(id), $"剧本已落盘（{id}）");
            int before = CountFullTexts(source.Film);
            source.OnLogFull(_fxFull);
            int after = CountFullTexts(source.Film);
            Assert(after >= before && BattleFilmStore.Has(id), "MatchLogFull 回填后剧本重写（FullText 增量落盘）");
            var reloaded = BattleFilmStore.Load(id);
            Assert(reloaded != null && reloaded.Frames.Count == source.Film.Frames.Count,
                "回填版读回帧数一致");
            Assert(CountFullTexts(reloaded) == after,
                $"读回 FullText 行数==回填后内存值（{CountFullTexts(reloaded)} vs {after}）");
            int serverDiff = 0;
            var byId = new Dictionary<uint, string>();
            foreach (var l in _fxFull) if (l != null && !byId.ContainsKey(l.EventId)) byId[l.EventId] = l.Text;
            foreach (var l in _fxLines) if (byId.TryGetValue(l.EventId, out var t) && t != l.Text) serverDiff++;
            if (serverDiff > 0)
                Assert(after > before || after > 0,
                    $"服务端存在 R1/R2 差异行 {serverDiff}——回填后 FullText 非零（{after}）");
            BattleFilmStore.Delete(id);

            Debug.Log($"[NetVerify] 6c：{source.Film.Frames.Count} 帧 / op×{opCount}(pre×{preCount}) / Combat×{combatShots}"
                      + $" / 行放出{emitted}+帧内{CountFramedLines(source.Film)}"
                      + $" / FullText {before}→{after}（服务端差异行 {serverDiff}）");
        }

        private static int CountFramedLines(BattleFilm film)
        {
            int n = 0;
            foreach (var f in film.Frames) n += f.Lines.Count;
            return n;
        }

        private static int CountFullTexts(BattleFilm film)
        {
            int n = 0;
            foreach (var f in film.Frames)
                foreach (var l in f.Lines)
                    if (!string.IsNullOrEmpty(l.FullText)) n++;
            return n;
        }

        // ============================================================
        // 第六b段（S5 2026-11-10）：房间密码 + 进房上报卡组名——
        // 密码房错误密码 JoinRoom 被拒（Error 帧）；正确密码入座成功；
        // JoinRoom.DeckName 随 RoomState 座位快照带出（座位卡展示口径）。
        // ============================================================

        private static void RunPasswordSection()
        {
            Section("6b. 房间密码 + 进房上报卡组名（S5）");

            var server = new NetSessionServer("pw-verify", null, password: "测试密码123");
            server.Start(0); // OS 分配空闲口
            try
            {
                // 错误密码 → JoinRoom 被拒
                var wrong = new SocketTestClient(); wrong.Connect(server.Port);
                wrong.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom
                    { RoomId = "pw-verify", WantSeat = -1, Nickname = "错的", Password = "wrong" });
                PumpAndReceive(server, 300, wrong);
                Assert(wrong.Errors.Any(e => e.Context == "JoinRoom" && e.Reason.Contains("密码")),
                    "密码房错误密码 JoinRoom 被拒（Error.Context=JoinRoom 且 Reason 含「密码」）");
                wrong.Close();

                // 正确密码 → 入座成功 + DeckName 随座位快照带出
                var ok = new SocketTestClient(); ok.Connect(server.Port);
                ok.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom
                {
                    RoomId = "pw-verify", WantSeat = 0, Nickname = "房主",
                    Password = "测试密码123", DeckName = "红快攻",
                });
                PumpAndReceive(server, 300, ok);
                Assert(ok.LastRoomState != null
                    && ok.LastRoomState.Phase == (int)NetRoomPhase.Waiting
                    && ok.LastRoomState.Players[0].Connected
                    && ok.LastRoomState.Players[0].Nickname == "房主",
                    "密码房正确密码 JoinRoom 入座成功（RoomState=Waiting）");
                Assert(ok.LastRoomState != null && ok.LastRoomState.Players[0].DeckName == "红快攻",
                    "JoinRoom 上报的 DeckName 随 RoomState 座位快照带出");
                Assert(ok.Errors.Count == 0, "正确密码路径零 Error 帧");
                ok.Close();
            }
            finally
            {
                server.Stop();
            }
        }

        /// <summary>窗口内循环泵 + 客户端收下行（覆盖"字节还在路上"的时序窗口——
        /// 单拍泵会赶在读线程入队前空转，断言随机失败）。</summary>
        private static void PumpAndReceive(NetSessionServer server, int totalMs, params SocketTestClient[] clients)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(totalMs);
            while (DateTime.UtcNow < deadline)
            {
                server.Pump();
                foreach (var c in clients)
                    c.Receive(10);
            }
        }

        /// <summary>
        /// 脚本客户端决策（黑盒：只依据自己收到的快照/反问）：
        /// 反问优先应答 → 栈上让行（PrioritySeat+StackV2）→ Standby 跳过 → Main 尝试出牌/放地后 EndTurn。
        /// 非法尝试被服务器拒绝即收 Error 帧——拒绝面本身是验证点，脚本只保证回合必然流动。
        /// </summary>
        private static void ScriptClient(SocketTestClient c)
        {
            if (c.PendingSelects.Count > 0)
            {
                var req = c.PendingSelects[0];
                c.PendingSelects.RemoveAt(0);
                int poolCount = req.Candidates != null && req.Candidates.Length > 0
                    ? req.Candidates.Length
                    : (req.Labels?.Length ?? 0);
                int count = Math.Max(1, Math.Min(req.Min, poolCount));
                c.Send(NetworkMessageType.SelectResponse, new MsgSelectResponse
                {
                    RequestId = req.RequestId,
                    Indices = Enumerable.Range(0, count).ToArray(),
                });
                return;
            }

            var snap = c.LastSnapshot;
            if (snap == null) return;

            // 栈上有对象且优先权在我 → 让行（响应窗口放行；要响应的客户端走 PlayCardInResponse
            // 同一消息位）。**须在 ActiveSeat 闸之前**（2026-11-15 地牌改版实证修复）：响应窗口期
            // 优先权常在非活跃方（对手回合的响应权），若被 ActiveSeat 拦住=双方互等卡死——
            // 旧口径放地被拒→出牌付不起→栈恒空踩不到；放地修好后出牌上栈即踩中（6d 超时红族）。
            if (snap.PrioritySeat == c.MyEngineSeat && snap.StackV2 != null && snap.StackV2.Length > 0)
            {
                c.Send<object>(NetworkMessageType.IntentPassPriority, null);
                return;
            }

            if (snap.ActiveSeat != c.MyEngineSeat) return;

            var phase = (PhaseType)snap.CurrentPhase;
            if (phase == PhaseType.Standby)
            {
                c.Send<object>(NetworkMessageType.IntentSkipStandby, null);
                return;
            }
            if (phase == PhaseType.Main)
            {
                if (c.LastActedTurn < snap.CurrentTurn)
                {
                    c.LastActedTurn = snap.CurrentTurn;
                    var handIds = snap.Hands.FirstOrDefault(h => h.Seat == c.MyEngineSeat)?.OwnRuntimeIds;
                    if (handIds != null && handIds.Length > 0)
                    {
                        c.Send(NetworkMessageType.IntentPlayCard, new MsgIntentPlayCard
                        {
                            CardRuntimeId = handIds[0],
                            FromZone = (int)Zone.Hand,
                            ModeIndex = 0,
                        });
                        c.Send(NetworkMessageType.IntentAddToElementPool,
                            new MsgIntentAddToElementPool { CardRuntimeId = handIds[handIds.Length - 1], ModeIndex = -1 });
                    }
                    return; // 本帧动作上栈，等快照同步后再 EndTurn
                }
                c.Send<object>(NetworkMessageType.IntentEndTurn, null);
            }
        }

        /// <summary>取事件实体字段的座位（仅玩家引用有座位；其余 null）。</summary>
        private static int? SeatOfParam(NetEvent e, string fieldName)
        {
            var p = e.Params?.FirstOrDefault(x => x.FieldName == fieldName);
            if (p == null || p.Kind != NetParamKind.Entity || p.EntityRefs == null || p.EntityRefs.Length == 0)
                return null;
            var r = p.EntityRefs[0];
            return r != null && r.IsPlayer ? r.Seat : (int?)null;
        }

        /// <summary>字段被隐藏过滤（整体丢弃）或被置 Null（字段在、值隐）。</summary>
        private static bool HiddenOrAbsent(NetEvent e, string fieldName)
        {
            var p = e.Params?.FirstOrDefault(x => x.FieldName == fieldName);
            if (p == null) return true;
            return p.Kind == NetParamKind.Null;
        }

        /// <summary>
        /// socket 测试客户端（黑盒）：真实 TCP + FrameCodec，收到的下行按类型分派到公开字段。
        /// 只用于验证器——正式客户端 UI 消费侧是 M3 范畴。可选挂 NetClientBrain（M3 对拍），
        /// 下行自动喂入大脑。
        /// </summary>
        private sealed class SocketTestClient : IBrainChannel
        {
            private readonly TcpClient _tcp = new TcpClient();
            private NetworkStream _stream;
            private readonly FrameCodec.FrameDecoder _decoder = new FrameCodec.FrameDecoder();
            private readonly byte[] _buf = new byte[16 * 1024];

            public NetClientBrain Brain;

            public int MyEngineSeat = -1;
            public int LastActedTurn;
            public bool Disconnected;
            public MsgRoomState LastRoomState;
            public MsgMatchManifest Manifest;
            public MsgGameStateSync LastSnapshot;
            public MsgGameStateSync FirstSnapshot;
            public int SnapshotsReceived;
            public readonly List<NetEvent> Events = new List<NetEvent>();
            public readonly List<NetLogLine> LogLines = new List<NetLogLine>(); // v15 战报行流（2026-11-11 C 案）
            public readonly List<NetLogLine> FullLines = new List<NetLogLine>(); // v18 终局全量行（二期 B·MatchLogFull）
            public readonly List<MsgSelectRequest> PendingSelects = new List<MsgSelectRequest>();
            public readonly List<MsgError> Errors = new List<MsgError>();

            public void Connect(int port)
            {
                _tcp.Connect("127.0.0.1", port);
                _stream = _tcp.GetStream();
            }

            public void Send<T>(NetworkMessageType type, T payload) where T : class
            {
                if (Disconnected || _stream == null) return;
                try
                {
                    var frame = FrameCodec.Frame(NetworkSerializer.BuildEnvelope(type, payload));
                    _stream.Write(frame, 0, frame.Length);
                    _stream.Flush();
                }
                catch (Exception) { Disconnected = true; }
            }

            /// <summary>收一段时间（有数据续期），解码分派全部下行。</summary>
            public void Receive(int timeoutMs)
            {
                if (Disconnected || _stream == null) return;
                var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                while (DateTime.UtcNow < deadline)
                {
                    if (!_stream.DataAvailable) { Thread.Sleep(2); continue; }
                    int n;
                    try { n = _stream.Read(_buf, 0, _buf.Length); }
                    catch (Exception) { Disconnected = true; return; }
                    if (n <= 0) { Disconnected = true; return; }
                    _decoder.Append(_buf, 0, n);
                    while (_decoder.TryDecode(out var msg))
                        Dispatch(msg);
                    deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                }
            }

            private void Dispatch(NetworkMessage msg)
            {
                switch (msg.Type)
                {
                    case NetworkMessageType.RoomState:
                        LastRoomState = NetworkSerializer.DeserializePayload<MsgRoomState>(msg);
                        if (Brain != null) Brain.RoomState = LastRoomState;
                        break;
                    case NetworkMessageType.MatchManifest:
                        Manifest = NetworkSerializer.DeserializePayload<MsgMatchManifest>(msg);
                        if (Brain != null) Brain.MyEngineSeat = Manifest.OwnSeat;
                        break;
                    case NetworkMessageType.GameStateSyncV2:
                        LastSnapshot = NetworkSerializer.DeserializePayload<MsgGameStateSync>(msg);
                        if (FirstSnapshot == null) FirstSnapshot = LastSnapshot;
                        SnapshotsReceived++;
                        Brain?.OnSnapshot(LastSnapshot);
                        break;
                    case NetworkMessageType.NetEventBatch:
                        var batch = NetworkSerializer.DeserializePayload<MsgNetEventBatch>(msg);
                        if (batch?.Events != null) Events.AddRange(batch.Events);
                        break;
                    case NetworkMessageType.NetLogBatch: // v15 战报行流（服务端渲染好的最终行）
                        var log = NetworkSerializer.DeserializePayload<MsgNetLogBatch>(msg);
                        if (log?.Lines != null) LogLines.AddRange(log.Lines);
                        break;
                    case NetworkMessageType.MatchLogFull: // v18 终局全量行（二期 B——分批到达）
                        var full = NetworkSerializer.DeserializePayload<MsgNetLogBatch>(msg);
                        if (full?.Lines != null) FullLines.AddRange(full.Lines);
                        break;
                    case NetworkMessageType.SelectRequest:
                        var request = NetworkSerializer.DeserializePayload<MsgSelectRequest>(msg);
                        PendingSelects.Add(request);
                        Brain?.PendingSelects.Add(request);
                        break;
                    case NetworkMessageType.Error:
                        var error = NetworkSerializer.DeserializePayload<MsgError>(msg);
                        Errors.Add(error);
                        if (Brain != null) Brain.ErrorsSeen++;
                        break;
                }
            }

            public void Close()
            {
                Disconnected = true;
                try { _tcp.Close(); } catch (Exception) { }
            }
        }

        // ============================================================
        // 第七段：M3 对拍（2026-09-23）——双 headless 客户端（NetClientBrain）经真实 TCP
        // 打完整局；同种子两局：服务器事件流逐值相等 + 终局快照字节相等（"本地直连"口径=
        // 同种子重复局：同一大脑+同一服务器栈，传输不扰动即等价）；换种子第三局：流必须不同
        // （种子敏感性，防假对拍）。对拍前置：Entity.RuntimeId / GameEventBase.EventId 计数器
        // 局边界归零（否则跨局自增漂移无法逐值比）+ NetEntityDirectory 缓存清空。
        // ============================================================

        private sealed class M3RunRecord
        {
            public NetEvent[] Events;
            public byte[] SnapshotSeat0;
            public byte[] SnapshotSeat1;
            public int FinalTurn;
            public int FirstSeat;
            public bool ReachedGameOver;
            public bool ClientDisconnected;
            public int SnapshotCount;
        }

        private static void RunM3Section()
        {
            Section("7. M3 对拍（同种子双整局一致 + 种子敏感）");

            var pool = CardCatalog.LoadAll();
            Assert(pool.Count >= 2, $"卡池 ≥2（M3 段依赖真实用户数据，实际 {pool.Count}）");
            if (pool.Count < 2) return;

            var deckIds = pool.Select(c => c.ID).Distinct().Take(30).ToArray();
            var submit = new MsgDeckSubmit
            {
                DeckName = "m3对拍",
                CardIds = deckIds,
                Digest = NetMatchHandshake.ComputeDeckDigest(deckIds),
            };

            var run1 = RunM3NetworkGame(777, submit);
            var run2 = RunM3NetworkGame(777, submit);
            var run3 = RunM3NetworkGame(888, submit);

            // ---- 整局性 ----
            Assert(run1.ReachedGameOver && run2.ReachedGameOver && run3.ReachedGameOver,
                "三局都到达终局（GameOverEvent 到达客户端）");
            Assert(!run1.ClientDisconnected && !run2.ClientDisconnected && !run3.ClientDisconnected,
                "三局全程无意外断线");
            Assert(run1.SnapshotCount > 10 && run2.SnapshotCount > 10, "客户端持续收到快照（锁步驱动）");

            // ---- 同种子对拍：事件流逐值相等 ----
            Assert(run1.Events.Length == run2.Events.Length && run1.Events.Length > 0,
                $"同种子两局事件总量相等且非空（{run1.Events.Length} vs {run2.Events.Length}）");
            int mismatchAt = -1;
            for (int i = 0; i < Math.Min(run1.Events.Length, run2.Events.Length); i++)
            {
                if (!EqualEvent(run1.Events[i], run2.Events[i])) { mismatchAt = i; break; }
            }
            Assert(mismatchAt < 0,
                $"同种子两局事件流逐值相等（首个差异 @{mismatchAt}：{run1.Events[Math.Max(0, mismatchAt)]?.EventType}）");
            Assert(run1.SnapshotSeat0.SequenceEqual(run2.SnapshotSeat0)
                && run1.SnapshotSeat1.SequenceEqual(run2.SnapshotSeat1),
                "同种子两局终局快照字节相等（双视角）");
            Assert(run1.FinalTurn == run2.FinalTurn && run1.FirstSeat == run2.FirstSeat,
                $"同种子两局终局回合/先手一致（{run1.FinalTurn}/{run1.FirstSeat} vs {run2.FinalTurn}/{run2.FirstSeat}）");

            // ---- 种子敏感性：换种子流必须不同 ----
            bool seedDiverged = run1.Events.Length != run3.Events.Length
                || !Enumerable.Range(0, Math.Min(run1.Events.Length, run3.Events.Length))
                    .All(i => EqualEvent(run1.Events[i], run3.Events[i]));
            Assert(seedDiverged, "换种子事件流不同（种子真实参与洗牌/先手——防假对拍）");

            Debug.Log($"[NetVerify] M3 对拍：seed777 双局 {run1.Events.Length} 事件全等" +
                $"（终局回合 {run1.FinalTurn}，先手椅位 {run1.FirstSeat}，快照 {run1.SnapshotSeat0.Length}B）；" +
                $"seed888 局 {run3.Events.Length} 事件（已发散）");
        }

        /// <summary>跑一局种子钉死的网络整局（双 brain 客户端 + 真实 TCP），采集服务器侧对拍记录。</summary>
        private static M3RunRecord RunM3NetworkGame(int seed, MsgDeckSubmit submit)
        {
            // 对拍前置：身份计数器归零（两局各自从 1 起）+ 解析缓存清空（防旧 RuntimeId 串号）
            Entity.ResetRuntimeIdCounterForVerification();
            GameEventBase.ResetEventIdCounterForVerification();
            NetEntityDirectory.Clear();

            var record = new M3RunRecord();
            var server = new NetSessionServer("m3", null, seed);
            server.Start(0);
            try
            {
                var a = new SocketTestClient { Brain = new NetClientBrain() };
                var b = new SocketTestClient { Brain = new NetClientBrain() };
                a.Connect(server.Port);
                b.Connect(server.Port);

                // 进房（就绪层 2026-10-28）：双方就座 → 泵至落定 → B 准备 → 泵至 GuestReady → A 开局。
                // 修复（2026-11-05）：旧写法四消息背靠背发送，服务器按连接序先处理 A 队列里的
                // RoomStart（B 未就座/未准备）确定性被拒——三局全从未开局（120s×3 空转即旧 4 红根因）。
                a.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "m3", WantSeat = 0, Nickname = "A" });
                b.Send(NetworkMessageType.JoinRoom, new MsgJoinRoom { RoomId = "m3", WantSeat = 1, Nickname = "B" });
                for (int i = 0; i < 100 && !(a.LastRoomState?.Players != null && a.LastRoomState.Players.Length == 2
                     && a.LastRoomState.Players[0].Connected && a.LastRoomState.Players[1].Connected); i++)
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10);
                }
                b.Send(NetworkMessageType.RoomReady, new MsgRoomReady { Ready = true });
                for (int i = 0; i < 100 && a.LastRoomState?.GuestReady != true; i++)
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10);
                }
                a.Send(NetworkMessageType.RoomStart, (object)null); // 空载荷=null（new object() 会炸 MemoryPack——见 6a 注）
                for (int i = 0; i < 200 && !(a.LastRoomState?.Phase == (int)NetRoomPhase.DeckSubmit
                    && b.LastRoomState?.Phase == (int)NetRoomPhase.DeckSubmit); i++)
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10);
                }

                a.Send(NetworkMessageType.DeckSubmit, submit);
                b.Send(NetworkMessageType.DeckSubmit, submit);
                for (int i = 0; i < 300 && (a.Manifest == null || b.Manifest == null); i++)
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10);
                }

                // 锁步整局：每 tick 服务器泵 → 客户端收 → 大脑决策（修订锁步——行动是下行序列的纯函数）
                // 二期 B：人类座位事件流=FxOnly（无 GameOverEvent）——终局信号改房态 Finished。
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 120000)
                {
                    server.Pump();
                    a.Receive(5); b.Receive(5);
                    if (a.LastRoomState?.Phase == (int)NetRoomPhase.Finished) break;
                    a.Brain.Think(a, turnConcedeCap: 40);
                    b.Brain.Think(b, turnConcedeCap: 40);
                }

                // 终局冲刷（事件/快照/RoomState 收尾）
                for (int i = 0; i < 60; i++)
                {
                    server.Pump();
                    a.Receive(10); b.Receive(10);
                    if (a.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                        && b.LastRoomState?.Phase == (int)NetRoomPhase.Finished
                        && a.FullLines.Count > 0) // 全量行到达才算冲刷完
                        break;
                }

                record.ReachedGameOver = a.LastRoomState?.Phase == (int)NetRoomPhase.Finished;
                record.ClientDisconnected = a.Disconnected || b.Disconnected;
                record.FinalTurn = a.LastSnapshot?.CurrentTurn ?? -1;
                record.FirstSeat = a.LastRoomState?.FirstSeatThisMatch ?? -1;
                record.SnapshotCount = a.SnapshotsReceived;

                // 服务器侧采集（终局冲刷后、下一局重置前）：本局事件流 + 双视角终局快照字节
                record.Events = NetEventProjector.Events.ToArray();
                var core = GameCore.Instance;
                record.SnapshotSeat0 = MemoryPackSerializer.Serialize(NetSnapshotBuilder.Build(core, 0));
                record.SnapshotSeat1 = MemoryPackSerializer.Serialize(NetSnapshotBuilder.Build(core, 1));

                a.Close(); b.Close();
            }
            finally
            {
                server.Stop();
            }
            return record;
        }

        /// <summary>单消息全链路往返：DTO → 信封 → 帧 → 解码 → 反序列化（握手段专用）。</summary>
        private static T RoundTripMessage<T>(NetworkMessageType type, T msg) where T : class
        {
            var wire = NetworkSerializer.SerializeMessage(type, msg);
            var envelope = NetworkSerializer.DeserializeEnvelope(wire);
            var frame = FrameCodec.Frame(envelope);
            var decoder = new FrameCodec.FrameDecoder();
            decoder.Append(frame);
            if (!decoder.TryDecode(out var decoded))
                throw new InvalidOperationException("握手帧解码失败");
            return NetworkSerializer.DeserializePayload<T>(decoded);
        }

        /// <summary>3b 临时手牌上限修改器（+N）：注册后抽满、撤除后制造「上限缩水」超员
        /// （2026-11-18 改版：入手闸生效后抽牌本身已无法把手牌抽超上限）。</summary>
        private sealed class LoopbackHandLimitBooster : IHandLimitModifier
        {
            private readonly int _bonus;

            public LoopbackHandLimitBooster(int bonus) { _bonus = bonus; }

            public int Modify(Player player, int currentLimit) => currentLimit + _bonus;
        }

        /// <summary>
        /// 回环选择器：SelectAsync 内 MsgSelectRequest → 信封 → 帧 → 解码（去程），
        /// 模拟客户端选索引，MsgSelectResponse → 信封 → 帧 → 解码（回程）——全同步。
        /// </summary>
        private sealed class LoopbackTargetSelector : ITargetSelectorEx
        {
            public readonly List<MsgSelectRequest> Seen = new List<MsgSelectRequest>();

            public void Attach() => TargetSelectionService.Current = this;

            public void Detach()
            {
                if (ReferenceEquals(TargetSelectionService.Current, this))
                    TargetSelectionService.Current = null;
            }

            public UniTask<List<int>> SelectAsync(TargetSelectionRequest request, IReadOnlyList<string> labels,
                float timeoutSeconds)
            {
                var msg = new MsgSelectRequest
                {
                    RequestId = Seen.Count + 1,
                    ChooserSeat = NetEntityMapper.SeatOf(request.Chooser),
                    Title = request.Title,
                    Hint = request.Hint,
                    AllowCancel = request.AllowCancel,
                    TimeoutSeconds = request.TimeoutSeconds,
                    Min = request.MinCount,
                    Max = request.MaxCount,
                    // 与 NetworkTargetSelector 同口径（2026-09-22 线上去文本）：实体反问不传 Labels
                    Labels = request.Candidates.Count > 0 ? Array.Empty<string>() : labels.ToArray(),
                    Candidates = request.Candidates.Select(NetEntityMapper.FromEntity).ToArray(),
                };
                // v20（2026-11-15 规格 §7）：与 NetworkTargetSelector 同源投影（连续段+重排），
                // 回传下标同样经 TranslatePicked 翻译回引擎序——fake 与真身行为零漂移。
                var perm = NetworkTargetSelector.ApplyZoneGroups(msg, request);

                // 去程：请求经完整协议栈到达"客户端"
                var wire = NetworkSerializer.SerializeMessage(NetworkMessageType.SelectRequest, msg);
                var decodedRequest = NetworkSerializer.DeserializePayload<MsgSelectRequest>(
                    NetworkSerializer.DeserializeEnvelope(wire));
                Seen.Add(decodedRequest);

                // 模拟客户端：选前 Min 个索引（AutoSelect 同款策略）——
                // 实体反问 Labels 为空，候选数以 Candidates 为准（卡名客户端按 CardId 查表渲染）
                int pool = decodedRequest.Candidates.Length > 0 ? decodedRequest.Candidates.Length : decodedRequest.Labels.Length;
                int count = Math.Max(1, Math.Min(decodedRequest.Min, pool));
                var indices = Enumerable.Range(0, count).ToArray();

                // 回程：应答经完整协议栈返回"服务器"
                var resp = new MsgSelectResponse { RequestId = decodedRequest.RequestId, Indices = indices };
                var respWire = NetworkSerializer.SerializeMessage(NetworkMessageType.SelectResponse, resp);
                var decodedResponse = NetworkSerializer.DeserializePayload<MsgSelectResponse>(
                    NetworkSerializer.DeserializeEnvelope(respWire));

                return UniTask.FromResult(
                    NetworkTargetSelector.TranslatePicked(decodedResponse.Indices.ToList(), perm));
            }

            public UniTask<int> SelectOneAsync(Player chooser, IReadOnlyList<string> options, string title,
                float timeoutSeconds)
                => UniTask.FromResult(0);

            /// <summary>文本反问（2026-10-31 阶段C）：走完整协议栈往返（去程 TextRequest 帧 →
            /// 模拟客户端回默认值 → 回程 TextResponse 帧），与 SelectAsync 同款回环口径。</summary>
            public UniTask<string> SelectTextAsync(Player chooser, string title, string defaultValue,
                int maxLen, float timeoutSeconds)
            {
                var msg = new MsgTextRequest
                {
                    RequestId = Seen.Count + 1000, // 与 Select 序列错开（Seen 只记选择请求）
                    ChooserSeat = NetEntityMapper.SeatOf(chooser),
                    Title = title,
                    Default = defaultValue,
                    MaxLen = maxLen,
                    TimeoutSeconds = timeoutSeconds,
                };
                var wire = NetworkSerializer.SerializeMessage(NetworkMessageType.TextRequest, msg);
                var decoded = NetworkSerializer.DeserializePayload<MsgTextRequest>(
                    NetworkSerializer.DeserializeEnvelope(wire));
                var resp = new MsgTextResponse
                {
                    RequestId = decoded.RequestId,
                    Text = string.IsNullOrWhiteSpace(decoded.Default) ? null : decoded.Default.Trim(),
                };
                var respWire = NetworkSerializer.SerializeMessage(NetworkMessageType.TextResponse, resp);
                var decodedResp = NetworkSerializer.DeserializePayload<MsgTextResponse>(
                    NetworkSerializer.DeserializeEnvelope(respWire));
                return UniTask.FromResult(decodedResp.Text);
            }

            public UniTask<List<int>> SelectIndicesAsync(IReadOnlyList<string> labels,
                int min, int max, string title, string hint, bool allowCancel, float timeoutSeconds)
                => throw new NotSupportedException("回环选择器只经 Ex 路径消费");
        }
    }
}
