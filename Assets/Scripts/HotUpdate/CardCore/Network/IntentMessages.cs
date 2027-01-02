using CardCore.Serialization;
using MemoryPack;

namespace CardCore.Network
{
    // ============================================================
    // 上行 intent（客户端 → 服务器）。M1 协议定版 2026-09-10。
    // 服务器权威结算：intent 经 NetworkIntentApplier 分派到 GameActions（同步 bool 契约，
    // 失败=false 无副作用），拒绝语义透传 Error 帧。
    // 详见根目录 网络协议.md。
    // ============================================================

    /// <summary>出牌三路合一：FromZone=Hand（主阶段出牌）/ Graveyard（墓地视手牌）。
    /// 服务器按"栈非空且请求者持优先权"分派 PlayCardInResponse（响应出牌，来源限手牌），
    /// 否则走 PlayCard（主阶段+回合玩家门禁）。ModeIndex=抉择模式（宣言即公开）。
    /// 永久物落格：v19 起携带 CellX/CellZ（声明期落格、服务端权威钉格并随快照回传实际格）；
    /// 2026-10-28 旧案「位置权威=客户端表现层、选格钉 NetCellPins」随之退役为快照无坐标时的
    /// fallback（详见 网络协议.md v19）。</summary>
    [MemoryPackable]
    public partial class MsgIntentDefense
    {
        // 只传 Unit 开启印刷姿态。同时指定预警来源和受击者即为预约援护。
        [MemoryPackOrder(TagTable.MsgIntentDefense_Unit)]
        public NetEntityRef Unit;
        [MemoryPackOrder(TagTable.MsgIntentDefense_Charger)]
        public NetEntityRef Charger;
        [MemoryPackOrder(TagTable.MsgIntentDefense_Victim)]
        public NetEntityRef Victim;
    }

    [MemoryPackable]
    public partial class MsgIntentPlayCard
    {
        [MemoryPackOrder(TagTable.MsgIntentPlayCard_CardRuntimeId)]
        public uint CardRuntimeId;

        [MemoryPackOrder(TagTable.MsgIntentPlayCard_Targets)]
        public NetEntityRef[] Targets;

        [MemoryPackOrder(TagTable.MsgIntentPlayCard_FromZone)]
        public int FromZone;

        [MemoryPackOrder(TagTable.MsgIntentPlayCard_ModeIndex)]
        public int ModeIndex;

        /// <summary>参照选位（步5 2026-11-08 协议 v10 §3.3）：声明期 Reference spec 选位显式携带
        ///（活体炸弹的参照生物）——与 Targets 分角色上送（不混平铺数组，按 SpecKey 对齐）。
        /// null/空=无参照。后加字段（旧客户端缺省反序列化为 null——版本闸 v10 拒旧端）。</summary>
        [MemoryPackOrder(TagTable.MsgIntentPlayCard_References)]
        public NetEntityRef[] References;

        /// <summary>声明期落格（2026-11-12 v19）：**绝对棋盘坐标**（客户端发送前已按 ViewerSeat
        /// 镜像换算）；-1=未指定（AI/旧逻辑/奇迹/场地卡）。仅永久物（生物/建筑）由客户端携带；
        /// 服务端校验（己方单位格+空格）后 PinCard 钉格，快照回传实际格。</summary>
        [MemoryPackOrder(TagTable.MsgIntentPlayCard_CellX)]
        public int CellX = -1;

        /// <summary>落格 Z（同 CellX；两者须成对携带/成对缺省）。</summary>
        [MemoryPackOrder(TagTable.MsgIntentPlayCard_CellZ)]
        public int CellZ = -1;
    }

    // MsgIntentTapForElement 已删（2026-10-11 现取现用：无手动体力意图）——原 101 空位已随
    // 2026-10-31 阶段D 全量重排闭合（AddToElementPool 顶入 101，后续连续无空号）。

    /// <summary>放地进元素池（主阶段，不限次数，各自地牌槽上限约束）。
    /// 2026-10-11 锁色定案：ModeIndex 复用为锁色选择（-1=缺省主色，否则=ManaType 枚举值）。</summary>
    [MemoryPackable]
    public partial class MsgIntentAddToElementPool
    {
        [MemoryPackOrder(TagTable.MsgIntentAddToElementPool_CardRuntimeId)]
        public uint CardRuntimeId;

        [MemoryPackOrder(TagTable.MsgIntentAddToElementPool_ModeIndex)]
        public int ModeIndex;
    }

    /// <summary>宣告攻击（炉石式主阶段随时攻击）。Target 可为玩家（座位号表达）或单位。</summary>
    [MemoryPackable]
    public partial class MsgIntentDeclareAttack
    {
        [MemoryPackOrder(TagTable.MsgIntentDeclareAttack_Attacker)]
        public NetEntityRef Attacker;

        [MemoryPackOrder(TagTable.MsgIntentDeclareAttack_Target)]
        public NetEntityRef Target;
    }

    /// <summary>宣告格挡（预留：引擎 CombatSystem.DeclareBlock 有 API 零调用，协议先行占位）。</summary>
    [MemoryPackable]
    public partial class MsgIntentDeclareBlock
    {
        [MemoryPackOrder(TagTable.MsgIntentDeclareBlock_Blocker)]
        public NetEntityRef Blocker;

        [MemoryPackOrder(TagTable.MsgIntentDeclareBlock_Attacker)]
        public NetEntityRef Attacker;
    }

    /// <summary>激活主动能力。EffectId = EffectDefinition.Id（稳定寻址键；
    /// 不是 EffectTag——那是 Description 的内容哈希指纹，仅序列化侧使用）。</summary>
    [MemoryPackable]
    public partial class MsgIntentActivateEffect
    {
        [MemoryPackOrder(TagTable.MsgIntentActivateEffect_SourceCardRuntimeId)]
        public uint SourceCardRuntimeId;

        [MemoryPackOrder(TagTable.MsgIntentActivateEffect_EffectId)]
        public string EffectId;

        [MemoryPackOrder(TagTable.MsgIntentActivateEffect_Targets)]
        public NetEntityRef[] Targets;

        /// <summary>保留线字段。单位主动效果不可自行提速，必须填 0。</summary>
        [MemoryPackOrder(TagTable.MsgIntentActivateEffect_PaidBoost)]
        public int PaidBoost;

        /// <summary>参照选位（步5 协议 v10 §3.3，同 MsgIntentPlayCard.References）。null/空=无参照。</summary>
        [MemoryPackOrder(TagTable.MsgIntentActivateEffect_References)]
        public NetEntityRef[] References;
    }

    // MsgIntentActivateHeroSkill 已随 2026-12-25 定稿版移除角色技能系统删除（协议 v22；号位 112 留空不复用）

    /// <summary>移动（2026-12-25 定稿版体力规则·基础动作，协议 v22）：主阶段消耗 1 点体力将己方战场生物
    /// 移动到相邻 1 格空位。合法性单源 GameActions.MoveUnit → MoveUnitRules.TryMove。</summary>
    [MemoryPackable]
    public partial class MsgIntentMoveUnit
    {
        [MemoryPackOrder(TagTable.MsgIntentMoveUnit_Unit)]
        public NetEntityRef Unit;

        [MemoryPackOrder(TagTable.MsgIntentMoveUnit_CellX)]
        public int CellX;

        [MemoryPackOrder(TagTable.MsgIntentMoveUnit_CellZ)]
        public int CellZ;
    }

    /// <summary>己方主阶段花一体锁定相邻格，固定重击、穿刺或横扫。由 ChargeSystem 判定并在下次己方准备结算。</summary>
    [MemoryPackable]
    public partial class MsgIntentDeclareCharge
    {
        [MemoryPackOrder(TagTable.MsgIntentDeclareCharge_Charger)]
        public NetEntityRef Charger;

        [MemoryPackOrder(TagTable.MsgIntentDeclareCharge_CellX)]
        public int CellX;

        [MemoryPackOrder(TagTable.MsgIntentDeclareCharge_CellZ)]
        public int CellZ;
    }

    // ============================================================
    // 反问请求（服务器 → 特定玩家）与应答（玩家 → 服务器）。
    // 覆盖 TargetSelectionService 全部反问通道（实体选择/单选/卡位选择，皆索引语义）。
    // PositionPicker 预留：同步委托 M1 保持缺省行为（详见协议文档"已知限制"）。
    // ============================================================

    /// <summary>反问请求：候选集已由引擎筛选，客户端回传选中索引（MsgSelectResponse.Indices）。
    /// 实体反问（Candidates 非空）Labels 恒空——卡名客户端按 CardId 查表渲染（2026-09-22 线上去文本）；
    /// Candidates 为空表示纯选项反问（RequestOneIndexAsync），此时 Labels 是语义载荷（选项文本）。</summary>
    [MemoryPackable]
    public partial class MsgSelectRequest
    {
        [MemoryPackOrder(TagTable.MSelR_RequestId)]
        public int RequestId;

        [MemoryPackOrder(TagTable.MSelR_ChooserSeat)]
        public int ChooserSeat;

        [MemoryPackOrder(TagTable.MSelR_Title)]
        public string Title;

        [MemoryPackOrder(TagTable.MSelR_Hint)]
        public string Hint;

        [MemoryPackOrder(TagTable.MSelR_AllowCancel)]
        public bool AllowCancel;

        [MemoryPackOrder(TagTable.MSelR_TimeoutSeconds)]
        public float TimeoutSeconds;

        [MemoryPackOrder(TagTable.MSelR_Min)]
        public int Min;

        [MemoryPackOrder(TagTable.MSelR_Max)]
        public int Max;

        [MemoryPackOrder(TagTable.MSelR_Labels)]
        public string[] Labels;

        [MemoryPackOrder(TagTable.MSelR_Candidates)]
        public NetEntityRef[] Candidates;

        /// <summary>spec 计划关联键（步5 协议 v10 §3.3）：atom:{i}/spec:{j}/role:{r} 或
        /// effect/spec:{j}/role:target——客户端 UI/日志/回放按它对齐本次反问问的是参照还是受体，
        /// 不靠 requestId 之外的弹窗顺序。null=非 spec 计划路径（代价/弃牌等既有反问）。</summary>
        [MemoryPackOrder(TagTable.MSelR_SpecKey)]
        public string SpecKey;

        /// <summary>候选区域分组（2026-11-15 共享规格 v0.2 §7，协议 v20）：服务端把引擎
        /// TargetZoneGrouping 分组投影成 (Label, Start, Count) 段下发——客户端无活实体算不了
        /// 区域，须由服务端携带；null/空=不分组（旧行为）。Indices 语义不变（仍指 Candidates
        /// 原下标）。</summary>
        [MemoryPackOrder(TagTable.MSelR_ZoneGroups)]
        public MsgSelectZoneGroup[] ZoneGroups;
    }

    /// <summary>候选区域分组段（v20）：Label=「己方战场」等；Start/Count=Candidates 的
    /// 连续下标段（TargetZoneGroup.Indices 升序连续——引擎分组按插入序构建）。</summary>
    [MemoryPackable]
    public partial class MsgSelectZoneGroup
    {
        [MemoryPackOrder(TagTable.MSG_Label)]
        public string Label;

        [MemoryPackOrder(TagTable.MSG_Start)]
        public int Start;

        [MemoryPackOrder(TagTable.MSG_Count)]
        public int Count;
    }

    /// <summary>反问应答：Indices 指向 MsgSelectRequest.Labels/Candidates 的下标。
    /// 越界/超量由引擎侧既有 AutoSelect 兜底（TargetSelectionService 安全网）。</summary>
    [MemoryPackable]
    public partial class MsgSelectResponse
    {
        [MemoryPackOrder(TagTable.MSelP_RequestId)]
        public int RequestId;

        [MemoryPackOrder(TagTable.MSelP_Indices)]
        public int[] Indices;
    }

    /// <summary>文本反问请求（2026-10-31 阶段C，下行 127）：卡名宣言等开放集输入——
    /// 定向下发 ChooserSeat 座位连接（预言类隐秘宣言不出现在 Title/Default 明文之外，
    /// 请求本体即只有宣告方可见；观战连接不收反问、经快照全信息观战）。
    /// Default=旧构筑期预置值（输入窗默认回填，玩家清空=取消）；MaxLen=长度上限。</summary>
    [MemoryPackable]
    public partial class MsgTextRequest
    {
        [MemoryPackOrder(TagTable.MTxtR_RequestId)]
        public int RequestId;

        [MemoryPackOrder(TagTable.MTxtR_ChooserSeat)]
        public int ChooserSeat;

        [MemoryPackOrder(TagTable.MTxtR_Title)]
        public string Title;

        [MemoryPackOrder(TagTable.MTxtR_Default)]
        public string Default;

        [MemoryPackOrder(TagTable.MTxtR_MaxLen)]
        public int MaxLen;

        [MemoryPackOrder(TagTable.MTxtR_TimeoutSeconds)]
        public float TimeoutSeconds;
    }

    /// <summary>文本反问应答（上行 115）：Text=null/空=取消（效果不结算、费用不退）。
    /// 服务端校验长度（超限拒绝按取消收口）与编码合法性（handler 侧 ProphecyDimension 口径）。</summary>
    [MemoryPackable]
    public partial class MsgTextResponse
    {
        [MemoryPackOrder(TagTable.MTxtP_RequestId)]
        public int RequestId;

        [MemoryPackOrder(TagTable.MTxtP_Text)]
        public string Text;
    }

    // 注意：MsgIntentSkipStandby / MsgIntentPassPriority / MsgIntentEndTurn / MsgIntentConcede
    // 无载荷——空 Payload 即语义，不设 DTO 类（NetworkIntentApplier 直接分派）。
}
