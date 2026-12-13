using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CardCore.Serialization;
using MemoryPack;

namespace CardCore.Network
{
    /// <summary>事件字段投影形态（M1 协议定版 2026-09-10）。</summary>
    public enum NetParamKind : int
    {
        /// <summary>字段值为 null（显式表达，与空串/0 区分）。</summary>
        Null = 0,
        /// <summary>bool/sbyte..ulong/DateTime(Ticks)——数值放 IntValue。</summary>
        Int = 1,
        /// <summary>float/double——数值放 FloatValue。</summary>
        Float = 2,
        /// <summary>字符串——放 StringValue。</summary>
        String = 3,
        /// <summary>枚举——IntValue=数值、StringValue=枚举名（双表达便于客户端显示）。</summary>
        Enum = 4,
        /// <summary>单个实体（Card/Player）——EntityRefs[0]。</summary>
        Entity = 5,
        /// <summary>实体集合（List&lt;Card&gt;/List&lt;Entity&gt; 等）——EntityRefs[N]（含混合元素时整字段降级 Opaque）。</summary>
        EntityList = 6,
        /// <summary>嵌套事件引用（TriggerEvent.OriginalEvent 等）——IntValue=其 EventId。不递归投影（防环+避免重复：嵌套事件此前已单独投过）。</summary>
        EventRef = 7,
        /// <summary>不可结构化对象（Effect/EffectInstance/Context 等）——StringValue=ToString()，仅展示用途；客户端真身以快照为准。</summary>
        Opaque = 8,
    }

    /// <summary>事件字段投影（schema-less：FieldName 与事件 CLR 属性同名，新增字段对旧客户端透明）。</summary>
    [MemoryPackable]
    public partial class NetParam
    {
        [MemoryPackOrder(TagTable.NP_FieldName)]
        public string FieldName;

        [MemoryPackOrder(TagTable.NP_Kind)]
        public NetParamKind Kind;

        [MemoryPackOrder(TagTable.NP_IntValue)]
        public long IntValue;

        [MemoryPackOrder(TagTable.NP_FloatValue)]
        public double FloatValue;

        [MemoryPackOrder(TagTable.NP_StringValue)]
        public string StringValue;

        [MemoryPackOrder(TagTable.NP_EntityRefs)]
        public NetEntityRef[] EntityRefs;
    }

    /// <summary>通用事件信封：EventType=CLR 类型名（跨版本稳定）；EventId 取自 GameEventBase 自增。</summary>
    [MemoryPackable]
    public partial class NetEvent
    {
        [MemoryPackOrder(TagTable.NE_EventType)]
        public string EventType;

        [MemoryPackOrder(TagTable.NE_EventId)]
        public uint EventId;

        [MemoryPackOrder(TagTable.NE_TurnNumber)]
        public int TurnNumber;

        [MemoryPackOrder(TagTable.NE_Params)]
        public NetParam[] Params;
    }

    /// <summary>事件流批次（下行）。全信息内部流——按座位过滤发生在服务器出队时（M2），投影器本身不做隐藏信息裁剪。</summary>
    [MemoryPackable]
    public partial class MsgNetEventBatch
    {
        [MemoryPackOrder(TagTable.MNEB_Events)]
        public NetEvent[] Events;
    }

    /// <summary>
    /// 事件投影器：GameEvent → NetEvent（M1 协议下行事件流的产出端）。
    ///
    /// - 启用（2026-12-13 定案：单机局不走网络事件投影）：默认**关闭**，由消费者成对开关——
    ///   联机对局 `NetBattleChannel.StartMatch` → <see cref="Enable"/>、`TeardownMatch` →
    ///   <see cref="Disable"/>（计数可重入，回环验证器整程开启时二者可嵌套）。单机/教学/脚本 AI 对局/
    ///   无头训练没有任何消费者读事件流，不再逐事件做反射投影。
    /// - 挂载：Enable 时订阅 EventManager.AnyPublished（唯一全局收口，恰一次保序；先于 handler）。
    ///   `GameCore.Reset` 在已启用时调 <see cref="EnsureStarted"/> 续订（幂等）；缓冲清理
    ///   （<see cref="ClearAll"/>）不分单机联机照做。
    /// - 投影：反射公共属性（PropertyInfo 按类型缓存一次）拆成原语 + 实体引用
    ///   （Card→RuntimeId、Player→座位）。schema-less：新增事件/字段不是协议破坏性变更。
    /// - 性能：回合制事件量低（单局数千条、每条 ≤7 属性），联机局反射开销可忽略；
    ///   如后续 profile 超标可升级 compiled expression（留优化注记，勿过早做）。
    /// - 线程：AnyPublished 在发布线程同步触发（编辑器 TCP 桥在后台线程跑对局）——
    ///   追加与读取均 lock；ErrorCount 用 Interlocked。Enable/Disable 只在主线程成对调用。
    /// - 容错：单事件投影异常自兜（ErrorCount++），不中断对局——验证器断言 ErrorCount==0。
    /// </summary>
    public static class NetEventProjector
    {
        private const int MaxEvents = 50000;

        private static readonly object _gate = new object();
        private static readonly List<NetEvent> _events = new List<NetEvent>();
        private static bool _started;
        private static EventManager _subscribedBus; // 订阅时所在的事件总线实例（总线被重建时据此重订）
        private static int _enableRequests; // Enable/Disable 成对计数（联机通道、验证器可嵌套）
        private static bool _truncated;
        private static int _errorCount;

        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propCache =
            new ConcurrentDictionary<Type, PropertyInfo[]>();

        /// <summary>当前有消费者（Enable 尚未被成对的 Disable 抵消）——`GameCore.Reset` 据此决定是否续订。</summary>
        public static bool Enabled
        {
            get { lock (_gate) return _enableRequests > 0; }
        }

        /// <summary>开启投影（计数可重入）：联机对局开局 / 回环验证器整程调用，须与 <see cref="Disable"/> 成对。
        /// 顺手续订订阅（<see cref="EnsureStarted"/> 幂等）。</summary>
        public static void Enable()
        {
            lock (_gate) _enableRequests++;
            EnsureStarted();
        }

        /// <summary>关闭投影（与 <see cref="Enable"/> 成对）：计数归零即退订，此后的事件零投影成本。
        /// 缓冲不在此清——留给下一次 `GameCore.Reset` 的 <see cref="ClearAll"/>（通道收尾时下行泵仍可读完终局事件）。</summary>
        public static void Disable()
        {
            lock (_gate)
            {
                if (_enableRequests > 0) _enableRequests--;
                if (_enableRequests > 0 || !_started) return;
                _started = false;
                if (_subscribedBus != null) // 从当初订阅的那条总线上解订（总线可能已被重建）
                    _subscribedBus.AnyPublished -= OnAnyPublished;
                _subscribedBus = null;
            }
        }

        /// <summary>订阅投影（幂等）：<see cref="Enable"/> 与 `GameCore.Reset`（已启用时）调用。
        /// 总线换了实例就重订（2026-12-13，与 MatchLogService 同款）：关掉域重载后静态标记跨 Play 存活，
        /// 而 UIBootstrap 进 Play 时 `EventManager.ResetInstance` 重建总线——否则第二局联机起投影收不到任何事件。</summary>
        public static void EnsureStarted()
        {
            lock (_gate)
            {
                var bus = EventManager.Instance;
                if (_started && ReferenceEquals(_subscribedBus, bus)) return;
                if (_started && _subscribedBus != null)
                    _subscribedBus.AnyPublished -= OnAnyPublished; // 旧总线仍在被引用时解订，防双收
                _subscribedBus = bus;
                _started = true;
                bus.AnyPublished += OnAnyPublished;
            }
        }

        /// <summary>清空缓冲（GameCore.Reset 调用；跨局不残留）。</summary>
        public static void ClearAll()
        {
            lock (_gate)
            {
                _events.Clear();
                _truncated = false;
            }
        }

        /// <summary>缓冲内当前事件数（锁内直读，不拷贝）。</summary>
        public static int Count
        {
            get { lock (_gate) return _events.Count; }
        }

        /// <summary>按游标切片拷贝（2026-12-13）：把缓冲下标 [cursor, min(upto, Count)) 追加进 buffer，
        /// 返回追加条数；不清理 buffer，调用方每次使用前自行 Clear。锁内一次完成，切片不会被并发追加打断。
        /// 上界 upto 由调用方在一段处理的开头取 <see cref="Count"/> 得到，保证同一拍的各成员看到同一份快照。
        /// 缓冲触顶（MaxEvents）后新事件顶掉最旧一条、整体下标前移，游标随之失准——与旧的全量拷贝口径相同。</summary>
        public static int CopySince(int cursor, int upto, List<NetEvent> buffer)
        {
            if (buffer == null) return 0;
            int added = 0;
            lock (_gate)
            {
                int end = Math.Min(upto, _events.Count);
                for (int i = Math.Max(0, cursor); i < end; i++)
                {
                    buffer.Add(_events[i]);
                    added++;
                }
            }
            return added;
        }

        /// <summary>缓冲全量快照——每次读取都拷贝整个列表（O(Count) 分配）。仅冷路径/验证器用；
        /// 每帧路径（FlushDownlink）走 <see cref="Count"/> + <see cref="CopySince"/> 按游标切片。</summary>
        public static IReadOnlyList<NetEvent> Events
        {
            get { lock (_gate) return _events.ToArray(); }
        }

        public static bool WasTruncated
        {
            get { lock (_gate) return _truncated; }
        }

        public static int ErrorCount => _errorCount;

        /// <summary>投影一个事件（公开静态：验证器/回放工具可单测投影规则）。</summary>
        public static NetEvent Project(IGameEvent e)
        {
            if (e == null) return null;
            // 缓存期一次性过滤 [NetProjectionIgnore] 属性（2026-09-22 线上去文本：
            // 服务器拼好的显示文本/重对象不进线格式，客户端按 ID 本地重渲染）
            var props = _propCache.GetOrAdd(e.GetType(),
                t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(p => p.GetCustomAttribute<NetProjectionIgnoreAttribute>() == null)
                    .ToArray());

            var parameters = new List<NetParam>(props.Length);
            foreach (var prop in props)
            {
                object value;
                try { value = prop.GetValue(e); }
                catch { value = null; }
                parameters.Add(ProjectValue(prop.Name, value));
            }

            return new NetEvent
            {
                EventType = e.GetType().Name,
                EventId = e.EventId,
                TurnNumber = GameCore.Instance?.TurnEngine?.TurnNumber ?? 0,
                Params = parameters.ToArray(),
            };
        }

        private static void OnAnyPublished(IEventData eventData)
        {
            if (!(eventData is IGameEvent e)) return;
            try
            {
                var projected = Project(e);
                if (projected == null) return;
                lock (_gate)
                {
                    if (_events.Count >= MaxEvents)
                    {
                        _events.RemoveAt(0);
                        _truncated = true;
                    }
                    _events.Add(projected);
                }
            }
            catch
            {
                // 单事件投影失败不中断对局；验证器断言 ErrorCount==0 以暴露回归
                System.Threading.Interlocked.Increment(ref _errorCount);
            }
        }

        /// <summary>单字段投影：按运行时类型分派（装箱 object 先拆箱再判定）。</summary>
        private static NetParam ProjectValue(string fieldName, object value)
        {
            var param = new NetParam { FieldName = fieldName, Kind = NetParamKind.Null };

            if (value == null) return param; // Null：显式表达，字段在

            // 引用类型先判（string 是 IEnumerable<char>，必须在集合判定之前）
            if (value is string s)
            {
                param.Kind = NetParamKind.String;
                param.StringValue = s;
                return param;
            }
            if (value is Player player)
            {
                param.Kind = NetParamKind.Entity;
                param.EntityRefs = new[] { NetEntityMapper.FromPlayer(player) };
                return param;
            }
            if (value is Card card)
            {
                param.Kind = NetParamKind.Entity;
                param.EntityRefs = new[] { NetEntityMapper.FromCard(card) };
                return param;
            }
            if (value is Entity entity) // 非 Card/Player 的实体兜底（当前无第三种，防演化踩空）
            {
                param.Kind = NetParamKind.Opaque;
                param.StringValue = entity.ToString();
                return param;
            }
            if (value is IGameEvent inner)
            {
                param.Kind = NetParamKind.EventRef;
                param.IntValue = inner.EventId;
                return param;
            }

            // 值类型与枚举
            var type = value.GetType();
            if (type.IsEnum)
            {
                param.Kind = NetParamKind.Enum;
                param.IntValue = Convert.ToInt64(value);
                param.StringValue = Enum.GetName(type, value);
                return param;
            }
            if (value is bool b) { param.Kind = NetParamKind.Int; param.IntValue = b ? 1 : 0; return param; }
            if (value is DateTime time) { param.Kind = NetParamKind.Int; param.IntValue = time.Ticks; return param; }
            if (value is int i) { param.Kind = NetParamKind.Int; param.IntValue = i; return param; }
            if (value is long l) { param.Kind = NetParamKind.Int; param.IntValue = l; return param; }
            if (value is short sh) { param.Kind = NetParamKind.Int; param.IntValue = sh; return param; }
            if (value is byte by) { param.Kind = NetParamKind.Int; param.IntValue = by; return param; }
            if (value is sbyte sb) { param.Kind = NetParamKind.Int; param.IntValue = sb; return param; }
            if (value is ushort us) { param.Kind = NetParamKind.Int; param.IntValue = us; return param; }
            if (value is uint ui) { param.Kind = NetParamKind.Int; param.IntValue = ui; return param; }
            if (value is ulong ul) { param.Kind = NetParamKind.Int; param.IntValue = unchecked((long)ul); return param; }
            if (value is float f) { param.Kind = NetParamKind.Float; param.FloatValue = f; return param; }
            if (value is double d) { param.Kind = NetParamKind.Float; param.FloatValue = d; return param; }
            if (value is decimal dec) { param.Kind = NetParamKind.Float; param.FloatValue = (double)dec; return param; }

            // 集合：全元素皆实体（含 null 元素跳过）→ EntityList；混合元素 → 整字段降级 Opaque
            if (value is System.Collections.IEnumerable enumerable)
            {
                var refs = new List<NetEntityRef>();
                var mixed = false;
                foreach (var item in enumerable)
                {
                    if (item == null) { refs.Add(NetEntityMapper.None); continue; }
                    if (item is Card itemCard) { refs.Add(NetEntityMapper.FromCard(itemCard)); continue; }
                    if (item is Player itemPlayer) { refs.Add(NetEntityMapper.FromPlayer(itemPlayer)); continue; }
                    mixed = true;
                    break;
                }
                if (!mixed)
                {
                    param.Kind = NetParamKind.EntityList;
                    param.EntityRefs = refs.ToArray();
                    return param;
                }
                param.Kind = NetParamKind.Opaque;
                param.StringValue = value.ToString();
                return param;
            }

            // 兜底：Effect/EffectInstance/EffectResolutionContext 等——仅展示用途（损失已在协议文档声明）
            param.Kind = NetParamKind.Opaque;
            param.StringValue = value.ToString();
            return param;
        }
    }
}
