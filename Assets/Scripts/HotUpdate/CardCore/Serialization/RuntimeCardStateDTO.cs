using System;
using System.Collections.Generic;
using System.Linq;
using MemoryPack;

namespace CardCore.Serialization
{
    [MemoryPackable]
    public partial class SerializableRuntimeCardState
    {
        [MemoryPackOrder(TagTable.RCS_ID)]
        public string ID;

        [MemoryPackOrder(TagTable.RCS_Power)]
        public int Power;

        [MemoryPackOrder(TagTable.RCS_Life)]
        public int Life;

        [MemoryPackOrder(TagTable.RCS_MaxLife)]
        public int MaxLife;

        /// <summary>体力余额/上限（2026-12-25 定稿版：取代生物横置）。协议 v22。</summary>
        [MemoryPackOrder(TagTable.RCS_Stamina)]
        public int Stamina;

        [MemoryPackOrder(TagTable.RCS_MaxStamina)]
        public int MaxStamina;

        /// <summary>印刷战斗能力开关。仅导出供观察，实际攻守资格仍须检查状态与光环。</summary>
        [MemoryPackOrder(TagTable.RCS_CombatAbility)]
        public bool CombatAbility;
        // 固定方式与当前姿态独立传输，死亡序号只指向尚可引用的一条记录。
        [MemoryPackOrder(TagTable.RCS_AttackStyle)]
        public int AttackStyle;
        [MemoryPackOrder(TagTable.RCS_DefenseStyle)]
        public int DefenseStyle;
        [MemoryPackOrder(TagTable.RCS_Stance)]
        public int Stance;
        [MemoryPackOrder(TagTable.RCS_DeathRecordId)]
        public int DeathRecordId;

        [MemoryPackOrder(TagTable.RCS_BaseCost)]
        public int BaseCost;

        [MemoryPackOrder(TagTable.RCS_CostModifier)]
        public int CostModifier;

        /// <summary>地牌耗用态（2026-12-25 定稿版：仅元素池地牌有效——本回合已为支付贡献过；
        /// 生物体力已移除， battlefield 卡恒 false；客户端按区解释）。</summary>
        [MemoryPackOrder(TagTable.RCS_IsTapped)]
        public bool IsTapped;

        [MemoryPackOrder(TagTable.RCS_IsNegated)]
        public bool IsNegated;

        [MemoryPackOrder(TagTable.RCS_IsNullified)]
        public bool IsNullified;

        [MemoryPackOrder(TagTable.RCS_Zone)]
        public int Zone;

        [MemoryPackOrder(TagTable.RCS_Keywords)]
        public string[] Keywords;

        [MemoryPackOrder(TagTable.RCS_Counters)]
        public CounterEntryDTO[] Counters;

        /// <summary>地牌锁定产色（2026-10-11 资源重做：指示物/耗竭字段退役）。
        /// -1=非地牌/未锁色；地牌权威态在 PooledCard 包装，入池即由快照侧覆盖（FromCard 恒写 -1）。</summary>
        [MemoryPackOrder(TagTable.RCS_LockedColor)]
        public int LockedColor = -1;

        /// <summary>建造已建额（2026-10-29 P7）——**恒空 legacy 字段**（2026-10-31 P12 建造退役：
        /// 卡实例 BuildPaid 已删，FromCard 恒写全零、ApplyToCard 不再回灌；保留字段防协议断裂，
        /// 费用降低进度经 Counters（CostDownGray/Red/Blue/Green）承载，CounterEntryDTO 已覆盖）。</summary>
        [MemoryPackOrder(TagTable.RCS_BuildPaid)]
        public float[] BuildPaid;

        /// <summary>延迟死亡标记（2026-10-29 阶段3b，DelayedDeathAura 改写光环）：本命已用一次延迟
        /// 改写——到点 TryKill 不再改写（防无限延迟）；换区/真实死亡由引擎清（OnZoneChanged/TryKill）。
        /// FromCard 从卡实例 _delayedDeath 导出；ApplyToCard 回灌（回放/对拍确定性——任务书 §4）。</summary>
        [MemoryPackOrder(TagTable.RCS_DelayedDeath)]
        public bool DelayedDeath;

        // ---- M1 网络快照扩展（2026-09-10）：单向导出字段，ApplyToCard 不回灌 ----
        // RuntimeId 只读（Entity 构造期分配）；ControllerSeat 经 SetController 走 Player 对象（DTO 无核心上下文）；
        // IsFrozen 是计算值（FreezeCounter>0），回灌须走指示物写入——三者均为快照展示/对账口径。

        [MemoryPackOrder(TagTable.RCS_RuntimeId)]
        public uint RuntimeId;

        [MemoryPackOrder(TagTable.RCS_ControllerSeat)]
        public int ControllerSeat;

        [MemoryPackOrder(TagTable.RCS_IsFrozen)]
        public bool IsFrozen;

        /// <summary>快照落格（2026-11-12 v19）：**绝对棋盘坐标**（服务端 BoardState 真值）；
        /// -1=非盘面卡/未落格。单向导出：FromCard 恒 -1，NetSnapshotBuilder 对
        /// Battlefield/ElementPool 区覆盖；ApplyToCard 不回灌（卡零坐标字段铁律不变）。</summary>
        [MemoryPackOrder(TagTable.RCS_CellX)]
        public int CellX = -1;

        /// <summary>落格 Z（同 CellX）。</summary>
        [MemoryPackOrder(TagTable.RCS_CellZ)]
        public int CellZ = -1;

        public static SerializableRuntimeCardState FromCard(Card card)
        {
            var dto = new SerializableRuntimeCardState
            {
                ID = card.ID,
                Power = card._power,
                Life = card._life,
                MaxLife = card._maxLife,
                Stamina = card._stamina,
                MaxStamina = card._maxStamina,
                CombatAbility = card is CardWrapper wrapper && wrapper.GetData() is CardData data
                                && data.Supertype == Cardtype.Creature && data.CombatAbility,
                BaseCost = card._baseCost,
                CostModifier = card._costModifier,
                IsTapped = false, // 生物横置已移除；地牌由 NetSnapshotBuilder 按 PooledCard 覆盖
                IsNegated = card._isNegated,
                IsNullified = card._isNullified,
                Zone = (int)card._zone,
                RuntimeId = card.RuntimeId,
                ControllerSeat = SeatOfController(card),
                IsFrozen = card.IsFrozen(),
                LockedColor = -1, // 地牌锁色权威态在 PooledCard 包装——快照侧 BuildZone 覆盖
                DelayedDeath = card._delayedDeath,
            };

            // 建造已建额 legacy（2026-10-31 P12）：恒写全零（卡实例 BuildPaid 已删；费用降低进度走 Counters）
            dto.BuildPaid = new float[ElementCost.Length];

            var printed = (card as CardWrapper)?.GetData();
            dto.AttackStyle = (int)(printed?.AttackStyle ?? CardCore.AttackStyle.None);
            dto.DefenseStyle = (int)(printed?.DefenseStyle ?? CardCore.DefenseStyle.None);
            dto.Stance = (int)card.Stance;
            dto.DeathRecordId = Attribute.DeathArchive.CurrentId(card);
            dto.Keywords = printed?.Supertype == Cardtype.Enchantment
                ? new[] { Attribute.KeywordRules.Spellban, Attribute.KeywordRules.Insulator }
                : card._keywords?.ToArray() ?? Array.Empty<string>();
            dto.Counters = card._counters?.Select(kvp => new CounterEntryDTO { Key = kvp.Key, Value = kvp.Value }).ToArray()
                           ?? Array.Empty<CounterEntryDTO>();

            return dto;
        }

        /// <summary>控制器座位（P1=0/P2=1/其他=-1）。快照对账口径；回灌走 SetController 不经 DTO。</summary>
        private static int SeatOfController(Card card)
        {
            var controller = card.GetController();
            var core = GameCore.Instance;
            if (controller == null || core == null) return -1;
            if (ReferenceEquals(controller, core.Player1)) return 0;
            if (ReferenceEquals(controller, core.Player2)) return 1;
            return -1;
        }

        public void ApplyToCard(Card card)
        {
            card.ID = ID;
            card._power = Power;
            card._life = Life;
            card._maxLife = MaxLife;
            card._stamina = Stamina;
            card._maxStamina = MaxStamina;
            card._baseCost = BaseCost;
            card._costModifier = CostModifier;
            card._isNegated = IsNegated;
            card._isNullified = IsNullified;
            // S3b 存档迁移（2026-11-04 删发动区）：旧档 Zone=8（Activation）读取侧迁 Hand——
            // 卡留手牌是现行模型；其他值原样（Extra=9 衍生物模板不动）。
            // DTO.Zone 是 int 字段（与 CardCore.Zone 枚举同名）——按 int 值比较（Activation=8）。
            card._zone = Zone == 8 ? CardCore.Zone.Hand : (CardCore.Zone)Zone;
            card._delayedDeath = DelayedDeath;

            if (Keywords != null)
            {
                card._keywords.Clear();
                foreach (var kw in Keywords)
                    card._keywords.Add(kw);
            }

            if (Counters != null)
            {
                card._counters.Clear();
                foreach (var c in Counters)
                    card._counters[c.Key] = c.Value;
            }

            // 建造已建额回灌已删（2026-10-31 P12：卡实例 BuildPaid 已删——legacy 字段不再读写，
            // 旧端载荷中非零值静默丢弃；费用降低进度经上方 Counters 回灌）
        }
    }

    [MemoryPackable]
    public partial class CounterEntryDTO
    {
        [MemoryPackOrder(TagTable.CounterEntryDTO_Key)]
        public string Key;

        [MemoryPackOrder(TagTable.CounterEntryDTO_Value)]
        public int Value;
    }

    [MemoryPackable]
    public partial class ManaEntryDTO
    {
        [MemoryPackOrder(TagTable.ManaEntryDTO_ManaType)]
        public int ManaType;

        [MemoryPackOrder(TagTable.ManaEntryDTO_Value)]
        public int Value;
    }
}
