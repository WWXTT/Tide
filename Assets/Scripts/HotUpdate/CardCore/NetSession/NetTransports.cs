using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;

namespace CardCore.Network
{
    /// <summary>事件流订阅档位（二期 B·2026-11-11 协议 v18，替代旧 WantsEvents bool）：
    /// 人类座位/观战不再「全有或全无」——FxOnly 给出逐事件演出所需的白名单子集（伤害/死亡/
    /// 入场/属性/战斗/骨架），全量日志仍由行流+终局 MatchLogFull 承担。</summary>
    public enum EventFeed
    {
        /// <summary>不发事件流（快照+行流即可的最小端）。</summary>
        None = 0,
        /// <summary>演出白名单子集（白名单单源=NetFxEventWhitelist）：人类座位/观战。</summary>
        FxOnly = 1,
        /// <summary>全量事件（隐藏过滤后）：AI 填位客户端（NetClientBrain 观察现状不变）。</summary>
        Full = 2,
    }

    /// <summary>演出事件白名单（二期 B·方案 §3-B 表单源）：EventFeed.FxOnly 出队过滤用——
    /// 帧切分/伤害治疗/死亡入场/属性状态/战斗拼抢运势/效果视觉/回合骨架。漏类型=联机缺演出，
    /// 补表即回退（Full 一行兜底）；V11.f 回环段断言覆盖。</summary>
    public static class NetFxEventWhitelist
    {
        private static readonly HashSet<string> Names = new HashSet<string>
        {
            // 帧切分
            nameof(StackResolutionStartEvent), nameof(StackResolutionEndEvent), nameof(StackEmptyEvent),
            // 伤害/治疗
            nameof(AtomicDamageEvent), nameof(CombatDamageEvent), nameof(HealEvent), nameof(LifeChangeEvent),
            // 死亡/入场
            nameof(CardDestroyEvent), nameof(CardPutToBattlefieldEvent),
            // 属性/状态
            nameof(CounterChangedEvent), nameof(StatModifyEvent), nameof(StatSetEvent),
            nameof(KeywordEvent), nameof(FreezeEvent),
            // 战斗/拼抢/运势
            nameof(AttackDeclarationEvent), nameof(AttackResolvedEvent), nameof(BlockDeclarationEvent),
            nameof(ClashResolvedEvent), nameof(LuckRolledEvent),
            // 蓄力预警（2026-12-25 定稿版）：锁格红环/中断/结算演出（StaminaSpent/Restored 不进白名单——
            // 逐次耗体高频低信息，体力余额由快照 Stamina/MaxStamina 承载）
            nameof(Effects.ChargeDeclaredEvent), nameof(Effects.ChargeInterruptedEvent), nameof(Effects.ChargeResolvedEvent),
            // 效果视觉
            nameof(EffectFlightEvent), nameof(FatigueEvent), nameof(ElementPoolPayEvent),
            // 骨架
            nameof(TurnStartEvent), nameof(PhaseStartEvent),
        };

        /// <summary>事件类型是否在演出白名单内。</summary>
        public static bool Allows(string eventType) => !string.IsNullOrEmpty(eventType) && Names.Contains(eventType);
    }

    /// <summary>
    /// 会话层对一条成员连接的全部依赖（传输无关，2026-10-21 P2P 定案抽取）：
    /// 出站帧写（单写者=逻辑线程）+ 入站队列（IO 侧生产，逻辑线程 TryReceive 消费）
    /// + 房间侧状态（椅位/引擎座位/昵称/游标/脏标记——逻辑线程独占）。
    ///
    /// TCP 实现 = NetClientConnection（NetTcpHost 监听接受）；未来 Steam P2P 等第二传输
    /// 实现本口 + INetTransportHost 即可挂进同一会话层——线格式（FrameCodec）/房间状态机/
    /// 引擎接线零改动（「留 Steam 口子不搭中继」定案的落点）。
    /// </summary>
    public interface INetChannel
    {
        /// <summary>IO 线程发现断开（读 EOF/异常）或逻辑线程写失败时置位；由 Pump 轮询回收。</summary>
        bool IsDisconnected { get; }

        /// <summary>进房后的椅子位（0/1 玩家位；-1 观战；-2 未进房——首条消息必须是 JoinRoom）。</summary>
        int ChairSeat { get; set; }

        /// <summary>本局引擎座位（换先手后与 ChairSeat 可能不同；快照视角/intent 座位用它）。观战=-1。</summary>
        int MatchSeat { get; set; }

        /// <summary>进房昵称（RoomState 广播用）。</summary>
        string Nickname { get; set; }

        /// <summary>进房方自报 TapTap openId（2026-11-09 协议 v11：随终局摘要回传对手做对局记录；
        /// 局域网/AI 为空）。</summary>
        string OpenId { get; set; }

        /// <summary>AI 填位标记（2026-11-09 协议 v11：AI 局不下发终局摘要——对手内容=本机预组，无记录价值）。</summary>
        bool IsAi { get; set; }

        /// <summary>房主标记（v17 2026-11-11 通道拆分）：随 JoinRoom 自报，服务器只认首个声明者。
        /// 房主=本进程宿主（P2P 不可转移）：开局权/模式配置权恒在此连接，退出=解散整房。</summary>
        bool IsHost { get; set; }

        /// <summary>事件流出队游标（NetEventProjector 全局列表下标，房间按局重置）。</summary>
        int EventCursor { get; set; }

        /// <summary>战报行流出队游标（2026-11-11 C 案 v15：房间行流历史下标，房间按局重置）。</summary>
        int LogCursor { get; set; }

        /// <summary>事件流订阅档位（二期 B·2026-11-11 协议 v18，替代旧 WantsEvents bool）：
        /// AI 填位=Full（NetClientBrain 观察靠事件，现状不变）；人类座位/观战=FxOnly（演出白名单
        /// 事件子集——逐事件 3D 演出的数据前提，日志由行流承担）；None=不发。</summary>
        EventFeed EventFeed { get; set; }

        /// <summary>静默点快照脏标记（本 tick 有事件/intent 且转入静默时置位，发完清零）。</summary>
        bool SnapshotDirty { get; set; }

        /// <summary>出站：封帧直写（仅逻辑线程调用）。失败置断线标记，不抛。</summary>
        void Send(NetworkMessage message);

        /// <summary>出站便捷口：信封化 + 直写（仅逻辑线程）。</summary>
        void SendPayload<T>(NetworkMessageType type, T payload) where T : class;

        /// <summary>逻辑线程收件：取空返回 false。</summary>
        bool TryReceive(out NetworkMessage message);

        /// <summary>关闭连接（逻辑线程调用）。</summary>
        void Close();
    }

    /// <summary>
    /// 房主侧监听宿主抽象（2026-10-21 P2P）：生命周期事件（新连接/断开）不在 IO 线程回调——
    /// 全部经 Poll() 在逻辑线程发现（单逻辑线程纪律）。TCP 实现 = NetTcpHost。
    /// </summary>
    public interface INetTransportHost
    {
        /// <summary>实际绑定端口（Start(port=0) 时由 OS 分配）。</summary>
        int Port { get; }

        /// <summary>开始监听。port=0 由 OS 分配空闲口。</summary>
        void Start(int port);

        /// <summary>停止监听并关闭全部连接。</summary>
        void Stop();

        /// <summary>
        /// 逻辑线程泵：吸收新连接、剔除断开连接。返回本 tick 剔除的断开连接列表
        ///（调用方处理房间侧作废）。
        /// </summary>
        List<INetChannel> Poll();

        /// <summary>当前活跃连接快照（逻辑线程调用）。</summary>
        IReadOnlyList<INetChannel> Connections { get; }
    }
}
