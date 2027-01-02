using System;
using CardCore.Serialization;
using MemoryPack;

namespace CardCore.Network
{
    // ============================================================
    // 下行快照 DTO（M1 协议定版 2026-09-10，重写自早期草稿——旧 MsgPlayCard/
    // MsgActivateEffect 已被 IntentMessages 的 intent 集取代并删除，tags 留作保留位）。
    //
    // 隐藏信息口径（快照侧）：己方手牌传 RuntimeId、对方只传数量（CardHandInfo）；
    // 牌库只传数量；坟场/除外/战场/元素池/发动区/场地区全量公开。
    // 事件流侧的隐藏信息过滤发生在服务器出队时（M2），见 NetEventMessages 声明。
    // 详见根目录 网络协议.md。
    // ============================================================

    /// <summary>全量快照（服务器→客户端；重连/校验基点）。由 NetSnapshotBuilder.Build(core, viewerSeat) 构造。</summary>
    [MemoryPackable]
    public partial class MsgGameStateSync
    {
        [MemoryPackOrder(TagTable.MGSS_CurrentTurn)]
        public int CurrentTurn;

        [MemoryPackOrder(TagTable.MGSS_CurrentPhase)]
        public int CurrentPhase;

        [MemoryPackOrder(TagTable.MGSS_Players)]
        public PlayerState[] Players;

        [MemoryPackOrder(TagTable.MGSS_BattlefieldCards)]
        public SerializableRuntimeCardState[] BattlefieldCards; // 旧字段保留（tag 兼容）；V2 全量在 ZoneCards

        // MGSS_Stack（SerializableEffectDefinition[]）已删（2026-09-22 线上去文本：全量效果定义不上网，
        // 线上按 EffectId 引用；tag 留作保留位，DTO 一并退役）

        [MemoryPackOrder(TagTable.MGSS_ViewerSeat)]
        public int ViewerSeat;

        [MemoryPackOrder(TagTable.MGSS_ActiveSeat)]
        public int ActiveSeat;

        [MemoryPackOrder(TagTable.MGSS_PrioritySeat)]
        public int PrioritySeat;

        [MemoryPackOrder(TagTable.MGSS_ZoneCards)]
        public NetZoneCards[] ZoneCards;

        [MemoryPackOrder(TagTable.MGSS_Hands)]
        public CardHandInfo[] Hands;

        [MemoryPackOrder(TagTable.MGSS_StackV2)]
        public StackItemDTO[] StackV2;

        /// <summary>v23 声明门槛与当前处理速度。处理结束后均归零。</summary>
        [MemoryPackOrder(TagTable.MGSS_DeclaredSpeed)]
        public int DeclaredSpeed;
        [MemoryPackOrder(TagTable.MGSS_ProcessingSpeed)]
        public int ProcessingSpeed;

        /// <summary>结算中仍可等待玩家。ResolutionMode 仅表示效果无效窗，嵌套普通发动窗为 false。</summary>
        [MemoryPackOrder(TagTable.MGSS_IsResolving)]
        public bool IsResolving;
        [MemoryPackOrder(TagTable.MGSS_ResolutionMode)]
        public bool ResolutionMode;
        [MemoryPackOrder(TagTable.MGSS_WaitingForPlayer)]
        public bool WaitingForPlayer;

        /// <summary>已弹出尚未执行完的条目（外到内，外层暂停）。处理前询问的对象仍在 StackV2 栈顶。</summary>
        [MemoryPackOrder(TagTable.MGSS_ProcessingStack)]
        public StackItemDTO[] ProcessingStack;

        [MemoryPackOrder(TagTable.MGSS_RevealedZoneCards)]
        public NetZoneCards[] RevealedZoneCards; // 展示卡（信息轴 2026-10-02）：隐藏区中被展示的卡——恒全量下发（双方可见），空区省略

        /// <summary>本回合剩余可用秒数（协议 v14 2026-11-11 服务器权威计时）：回合方的决策倒计时源，
        /// 客户端按收到时刻本地掉表（上表毫秒级帧间不补发）；≥0=有效倒计时（0=已到点，服务器下一拍代打），
        /// 负数=无计时（未开局/终局）。</summary>
        [MemoryPackOrder(TagTable.MGSS_TurnSecondsLeft)]
        public int TurnSecondsLeft = -1;

        /// <summary>蓄力锁格（2026-12-25 定稿版「蓄力预警」，协议 v22）：当前全部待结算蓄力——客户端据此
        /// 高亮预警（红环，锁格不锁人）。空数组=无蓄力。</summary>
        [MemoryPackOrder(TagTable.MGSS_ChargeLocks)]
        public NetChargeLock[] ChargeLocks;
        [MemoryPackOrder(TagTable.MGSS_DeathHistory)]
        public NetDeathRecord[] DeathHistory;
    }

    /// <summary>蓄力锁格条目（快照）：蓄力者、锁定格、承载的重型关键词（逗号分隔）。</summary>
    [MemoryPackable]
    public partial class NetChargeLock
    {
        [MemoryPackOrder(TagTable.NCL_Charger)]
        public NetEntityRef Charger;

        [MemoryPackOrder(TagTable.NCL_CellX)]
        public int CellX;

        [MemoryPackOrder(TagTable.NCL_CellZ)]
        public int CellZ;

        [MemoryPackOrder(TagTable.NCL_Keywords)]
        public string Keywords;

        // 绝对格编码 z * BoardMath.Width + x。两组援护引用按相同下标配对。
        [MemoryPackOrder(TagTable.NCL_FromX)]
        public int FromX;
        [MemoryPackOrder(TagTable.NCL_FromZ)]
        public int FromZ;
        [MemoryPackOrder(TagTable.NCL_HitCells)]
        public int[] HitCells;
        [MemoryPackOrder(TagTable.NCL_Protected)]
        public NetEntityRef[] Protected;
        [MemoryPackOrder(TagTable.NCL_Protectors)]
        public NetEntityRef[] Protectors;
    }

    /// <summary>双端公开的格历史，只含死亡时的印刷身份和公开信息。</summary>
    [MemoryPackable]
    public partial class NetDeathRecord
    {
        [MemoryPackOrder(TagTable.NetDeathRecord_Id)]
        public int Id;
        [MemoryPackOrder(TagTable.NetDeathRecord_X)]
        public int X;
        [MemoryPackOrder(TagTable.NetDeathRecord_Z)]
        public int Z;
        [MemoryPackOrder(TagTable.NetDeathRecord_CardId)]
        public string CardId;
        [MemoryPackOrder(TagTable.NetDeathRecord_OwnerSeat)]
        public int OwnerSeat;
        [MemoryPackOrder(TagTable.NetDeathRecord_Consumed)]
        public bool Consumed;
        [MemoryPackOrder(TagTable.NetDeathRecord_Creature)]
        public bool Creature;
    }

    /// <summary>玩家状态（公开面 + 己方私密面经 Hands 单独承载）。</summary>
    [MemoryPackable]
    public partial class PlayerState
    {
        [MemoryPackOrder(TagTable.PS_Name)]
        public string Name;

        [MemoryPackOrder(TagTable.PS_Life)]
        public int Life;

        [MemoryPackOrder(TagTable.PS_MaxHealth)]
        public int MaxHealth;

        [MemoryPackOrder(TagTable.PS_DeckCount)]
        public int DeckCount;

        [MemoryPackOrder(TagTable.PS_HandCount)]
        public int HandCount;

        // ---- M1 扩展 ----
        [MemoryPackOrder(TagTable.PS_Seat)]
        public int Seat;

        [MemoryPackOrder(TagTable.PS_IsAI)]
        public bool IsAI;

        [MemoryPackOrder(TagTable.PS_FatigueCount)]
        public int FatigueCount;

        [MemoryPackOrder(TagTable.PS_LandCap)]
        public int LandCap;

        /// <summary>bank 各色可用元素（跨回合保留，无上限）。</summary>
        [MemoryPackOrder(TagTable.PS_ElementBank)]
        public ManaEntryDTO[] ElementBank;

        // 代价抵消用量三字段已删（2026-09-14 抵消系统退役；MemoryPackOrder 为显式标签，其余字段序不漂移）

        /// <summary>阵亡档案张数（2026-12-26 D7 复义：Zone.Graveyard 普通死亡档案实数；原 2026-12-25「墓碑恒 0」口径作废）。</summary>
        [MemoryPackOrder(TagTable.PS_GraveyardCount)]
        public int GraveyardCount;

        [MemoryPackOrder(TagTable.PS_ExileCount)]
        public int ExileCount;

        /// <summary>角色指示物（2026-10-10 角色参战遗留收口）：角色攻击弹药等 Player 层指示物——
        /// 卡上指示物走卡快照 Counters，此处补角色层（客户端无引擎不回灌，仅供视图模型）。
        /// 键排序后序列化（字节稳定，同卡侧 ToSortedCardState 口径）。</summary>
        [MemoryPackOrder(TagTable.PS_Counters)]
        public CounterEntryDTO[] Counters;
        // HeroSkillEffectIndex 已随 2026-12-25 定稿版移除角色技能系统删除（协议 v22）
    }

    /// <summary>栈条目：栈上是 EffectInstance（源卡+目标+modeIndex），不是效果定义。
    /// 奇迹效果的归因 Source=Player（GameActions 定案）——NetEntityRef 双轨天然覆盖。</summary>
    [MemoryPackable]
    public partial class StackItemDTO
    {
        [MemoryPackOrder(TagTable.SID_Source)]
        public NetEntityRef Source;

        [MemoryPackOrder(TagTable.SID_IsCardCast)]
        public bool IsCardCast;

        [MemoryPackOrder(TagTable.SID_EffectId)]
        public string EffectId;

        // SID_EffectDisplayName 已删（2026-09-22 线上去文本：显示名客户端按 EffectId 查 Effects.json；
        // tag 常量也已于 2026-10-10 墓碑清理实删，不占保留位）

        [MemoryPackOrder(TagTable.SID_ModeIndex)]
        public int ModeIndex;

        [MemoryPackOrder(TagTable.SID_Targets)]
        public NetEntityRef[] Targets;

        /// <summary>参照选位（步5 协议 v10 §3.3）：栈条目携带的 Reference spec 选位（EffectInstance.Refs）
        ///——与 Targets 分角色，回放/观测按 SpecKey 对齐。null/空=无参照。</summary>
        [MemoryPackOrder(TagTable.SID_References)]
        public NetEntityRef[] References;

        /// <summary>条目发动速度。自动与强制为 0，不传内部排序值。</summary>
        [MemoryPackOrder(TagTable.SID_ActivationSpeed)]
        public int ActivationSpeed;

        /// <summary>本条目的处理速度，独立于其他条目。</summary>
        [MemoryPackOrder(TagTable.SID_ProcessingSpeed)]
        public int ProcessingSpeed;

        /// <summary>条目控制者的绝对座位，无控制者为 -1。</summary>
        [MemoryPackOrder(TagTable.SID_ControllerSeat)]
        public int ControllerSeat;

        /// <summary>IStackObject.Type（StackObjectType 枚举 int）。</summary>
        [MemoryPackOrder(TagTable.SID_StackObjectType)]
        public int StackObjectType;
    }

    /// <summary>区域卡牌全量（公开区域）。Zone = Zone 枚举 int（枚举只追加不插值，见 Zones.cs）。</summary>
    [MemoryPackable]
    public partial class NetZoneCards
    {
        [MemoryPackOrder(TagTable.NZC_Seat)]
        public int Seat;

        [MemoryPackOrder(TagTable.NZC_Zone)]
        public int Zone;

        [MemoryPackOrder(TagTable.NZC_Cards)]
        public SerializableRuntimeCardState[] Cards;
    }

    /// <summary>手牌隐藏信息口径：Count 恒有；OwnRuntimeIds 仅填 viewer 自己的手牌（对方为空数组）。</summary>
    [MemoryPackable]
    public partial class CardHandInfo
    {
        [MemoryPackOrder(TagTable.CHI_Seat)]
        public int Seat;

        [MemoryPackOrder(TagTable.CHI_Count)]
        public int Count;

        [MemoryPackOrder(TagTable.CHI_OwnRuntimeIds)]
        public uint[] OwnRuntimeIds;
    }
}
