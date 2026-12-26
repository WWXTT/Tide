using System;
using System.Collections.Generic;


namespace CardCore
{
    /// <summary>
    /// 游戏事件基接口
    /// 所有游戏事件都实现此接口
    /// 继承 IEventData 以兼容统一事件管理器
    /// </summary>
    public interface IGameEvent : IEventData
    {
        /// <summary>
        /// 事件发生时间
        /// </summary>
        DateTime Timestamp { get; }

        /// <summary>
        /// 事件唯一标识
        /// </summary>
        uint EventId { get; }
    }

    /// <summary>
    /// 游戏事件基类
    /// </summary>
    public abstract class GameEventBase : IGameEvent
    {
        private static uint _nextEventId = 0;

        public DateTime Timestamp { get; } = DateTime.Now;
        public uint EventId { get; } = ++_nextEventId;

        /// <summary>
        /// 对拍重置（M3，2026-09-23）：EventId 计数器归零，使同种子两局的事件流可逐值对拍。
        /// **仅供验证器在局边界调用**（与 Entity.ResetRuntimeIdCounterForVerification 配套）。
        /// </summary>
        public static void ResetEventIdCounterForVerification()
        {
            _nextEventId = 0;
        }
    }

    // ==================== 阶段事件 ====================

    /// <summary>
    /// 阶段开始事件
    /// </summary>
    public class PhaseStartEvent : GameEventBase
    {
        public PhaseType Phase { get; set; }
        public Player ActivePlayer { get; set; }
    }

    /// <summary>
    /// 阶段结束事件
    /// </summary>
    public class PhaseEndEvent : GameEventBase
    {
        public PhaseType Phase { get; set; }
        public Player ActivePlayer { get; set; }
    }

    /// <summary>
    /// 回合开始事件
    /// </summary>
    public class TurnStartEvent : GameEventBase
    {
        public Player TurnPlayer { get; set; }
        public int TurnNumber { get; set; }
    }

    /// <summary>
    /// 回合结束事件
    /// </summary>
    public class TurnEndEvent : GameEventBase
    {
        public Player TurnPlayer { get; set; }
        public int TurnNumber { get; set; }
    }

    // ==================== 卡牌相关事件 ====================

    /// <summary>
    /// 卡牌创建事件
    /// </summary>
    public class CardCreateEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Player Controller { get; set; }
    }

    /// <summary>
    /// 抽卡事件
    /// </summary>
    public class CardDrawEvent : GameEventBase
    {
        public Player Player { get; set; }
        public Card DrawnCard { get; set; }
        public int DrawCount { get; set; } // 一次抽多张
        public bool FirstDrawOfTurn { get; set; } // 本回合首次抽卡
    }

    /// <summary>
    /// 卡牌加入手牌事件（ZoneContainer 层统一发布）。
    /// IsDraw = 抽牌路径（回合抽牌/抽牌原子，由 ZoneManagerExtensions.DrawCard 置位），
    /// 供「非抽牌形式入手」类计数区分来源。
    /// </summary>
    public class CardEnterHandEvent : GameEventBase
    {
        public Player Player { get; set; }
        public Card Card { get; set; }
        public Zone FromZone { get; set; }
        public bool IsDraw { get; set; }
    }

    /// <summary>跳过准备阶段事件：回合玩家本回合的准备阶段自动化被拦截跳过（ITurnStartInterceptor 扩展点）。</summary>
    public class StandbySkippedEvent : GameEventBase
    {
        public Player Player { get; set; }
        public int TurnNumber { get; set; }
    }

    /// <summary>
    /// 准备阶段重置明细（2026-10-26 战报可见性定案）：回合开始自动化（GameCore.OnTurnStarted）的
    /// 重置账目——地牌/单位解横置数、技能解横置、地牌槽上限推进。发布时点=自动化完成后、回合抽牌前；
    /// 跳过自动化路径（StandbySkippedEvent）不发本事件。
    /// 战报〔准备阶段〕行由本事件承载：引擎发布序=自动化先于 PhaseStartEvent（2026-09-24 回合推进
    /// 口径，保持不动——ResourceLedger 开行/触发承接都钉在现序上），行序语义在 MatchLogRenderer
    /// 唯一映射层收口——重置账目与抽牌呈现为准备阶段内容。
    /// </summary>
    public class StandbyResetEvent : GameEventBase
    {
        public Player Player { get; set; }
        /// <summary>解横置的地牌张数（元素池——恢复可用支付容量）。</summary>
        public int UntappedLands { get; set; }
        /// <summary>解体力的战场单位数（恢复可攻击/行动）。</summary>
        public int UntappedUnits { get; set; }
        // SkillReset 已删（2026-12-25 定稿版移除角色技能系统——技能卡重置账目随 HeroSkillSystem 整链退役）
        /// <summary>本回合地牌槽上限（推进后值）。</summary>
        public int LandCap { get; set; }
        /// <summary>上限是否较上回合推进（封顶后恒 false——推进才入账）。</summary>
        public bool LandCapAdvanced { get; set; }
    }

    /// <summary>
    /// 回合结束指示物变化汇总（2026-11-04 用户定案「像回合开始那样一次性报出」）：
    /// 回合末例程（CounterRules.OnTurnEnd——毒素发作减半/临时到期移除/衰退族逐层倒数）此前逐项
    /// 发 KeywordAppliedEvent 且都在渲染白名单外=战报零播报。本事件把该回合末全部指示物层变化
    /// 聚合成一行，parts 由引擎预拼（中立名，含卡名/角色实名——观侧替换在渲染层做），
    /// 空表不出行。范式对标 StandbyResetEvent（回合开始重置账目行）。
    /// </summary>
    public class TurnEndCounterSummaryEvent : GameEventBase
    {
        public Player TurnPlayer { get; set; }
        /// <summary>逐条变化（「卡名 冻结 2→1（余 1 回合）」式）；空=本回合末无指示物变化。</summary>
        public List<string> Parts = new List<string>();
    }

    /// <summary>
    /// 使用卡牌事件（使用宣言时点，付费前——OnCardPlayed/OnSpellCast 锚点）
    /// </summary>
    public class CardPlayEvent : GameEventBase
    {
        public Player Player { get; set; }
        public Card PlayedCard { get; set; }
        public PlayLocation Location { get; set; } // 场上/手牌使用
        public ManaType ChosenManaType { get; set; } // 多色卡选择
        /// <summary>使用来源区：手牌打出（Zone.Hand）或隐蔽区域经 IPlaySource（如墓地视手牌 Zone.Graveyard）</summary>
        public Zone FromZone { get; set; }
        /// <summary>抉择模式索引（2026-09-07 定案）：宣言即公开所选模式——响应窗口/预言验证/播报可见</summary>
        public int ModeIndex { get; set; }
        /// <summary>响应窗出牌标记（2026-11-03 连锁表现改日志定案）：非回合方在响应窗口打出的卡
        /// 置 true——日志行渲染为「连锁了」（区别于主阶段「使用」）。</summary>
        public bool IsResponseCast { get; set; }
    }

    /// <summary>
    /// 使用卡牌结算后事件（2026-11-06 充盈改造·判据七）：施放成功结算、且整条连锁结算完成的
    /// 稳定点补发——OnCardCastSettled 锚点。与 CardPlayEvent（使用宣言时点、付费前）分工：
    /// 本事件在连锁终点逐条补发，每个成功结算的施放各一发；发动无效/效果无效早退不补发。
    /// </summary>
    public class CardCastSettledEvent : GameEventBase
    {
        public Player Caster { get; set; }
        public Card PlayedCard { get; set; }
        /// <summary>抉择模式索引（宣言时已公开）</summary>
        public int ModeIndex { get; set; }
    }

    /// <summary>
    /// 卡牌移动事件
    /// </summary>
    public class CardMoveEvent : GameEventBase
    {
        public Card MovedCard { get; set; }
        public Zone From { get; set; }
        public Zone To { get; set; }
        public Player Controller { get; set; }
    }

    /// <summary>
    /// 区域变更事件
    /// </summary>
    public class CardZoneChangeEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Zone OldZone { get; set; }
        public Zone NewZone { get; set; }
        public Player Controller { get; set; }
    }

    /// <summary>
    /// 销毁事件
    /// </summary>
    public class CardDestroyEvent : GameEventBase
    {
        public Card DestroyedCard { get; set; }
        /// <summary>完整死因（决策表原值）：Reason 是粗分类（归零族→Combat），Cause 保留细分
        /// （DamageLethal/LifeLoss/LifePayment/Poison/…）——未来死因相关触发/统计用。</summary>
        public CardCore.Attribute.DeathCause Cause { get; set; }
        public DestroyReason Reason { get; set; }
        /// <summary>销毁时所在区（2026-11-04 日志口径修正）：战报渲染是**延迟**的（导出/订阅时才转文本，
        /// 此刻卡已在墓地），仅凭 GetZone() 分不清「场上的建筑」与「元素池里的地牌」——由发布点在移区
        /// **之前**定格。null=旧发布点未记录（渲染侧按卡型兜底：无生命=建筑、其余=地牌）。</summary>
        public Zone? FromZone { get; set; }
        /// <summary>是否由代价（CostType.Payload）结算触发（2026-11-04）：代价与效果同一执行口，
        /// 战报须能标出「这张卡是你为发牌付的代价，不是对手打死的」——由付费步上下文下发。</summary>
        public bool IsCost { get; set; }
        public Entity Source { get; set; }
        /// <summary>效果基础色（2026-10-20 定案：消灭/摧毁族弹体按所用效果的基础色）：
        /// 发布方填原子行费用基准主色；null=无基准（表现层回落来源卡费用主色）。</summary>
        public ManaType? EffectTint { get; set; }
    }

    /// <summary>
    /// 代价支付事件（2026-11-04 战报口径）：代价栏 Payload 原子执行前发布——战报据此出一行
    /// 「〔代价〕X 支付：…」，把「为发牌付的代价」与「对手的效果」在文本上分开
    /// （此前两者同走执行口：玩家只看到结果——对手莫名获得护甲、自己的卡莫名被摧毁）。
    /// 纯叙事事件，不参与任何规则判定、不被触发引擎消费。
    /// </summary>
    public class CostPaidEvent : GameEventBase
    {
        public Player Player { get; set; }
        public Entity Source { get; set; }
        /// <summary>代价原子描述（handler 模板；无目标语义的模板原文）。</summary>
        public string Description { get; set; }
    }

    /// <summary>
    /// 角色死亡事件（2026-09-15 角色亡语定案）：ZeroLife SBA 到点重查仍死时发布——
    /// 角色亡语（OnRoleDeath）的触发载体。此时尚未判负：终局交给亡语宣告
    ///（默认亡语=宣告对手获得胜利，宣判即终局）；亡语被全拦时由 CheckLifeGameOver 兜底判负。
    /// </summary>
    public class RoleDeathEvent : GameEventBase
    {
        /// <summary>死亡的角色（亡语注册源）</summary>
        public Player Player { get; set; }
        /// <summary>死因来源（击杀者，可空——角色无死因留档，尽力归因）</summary>
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 流放事件
    /// </summary>
    public class CardBanishEvent : GameEventBase
    {
        public Card BanishedCard { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 进场来源（时点接线定案）：EnterSource 区分的是"过没过发动区三关"
    /// （①双方可见宣言→②反制窗口→③未被反制结算代价）
    /// </summary>
    public enum EnterSource
    {
        /// <summary>未指定（由发布点按 FromZone 派生兜底）</summary>
        None = 0,
        /// <summary>经发动区打出（PlayCard/PlayCardInResponse 结算入场）</summary>
        CastPlayed = 1,
        /// <summary>效果直入（牌组检索等，不走发动区）</summary>
        SummonedByEffect = 2,
        /// <summary>从墓地复活回到战场</summary>
        Revived = 3,
        /// <summary>衍生物生成（另发 TokenCreatedEvent）</summary>
        TokenSpawned = 4,
        /// <summary>控制权变更场内迁移（不占容量、不重跑入场关键词）</summary>
        ControlChange = 5,
    }

    /// <summary>
    /// 入场事件（已在战场容器——OnSummon 任意来源 / OnPlay=登场 仅 CastPlayed /
    /// OnOtherCreatureEnter / OnReturnFromGraveyard 锚点，payload 区分见 TriggerPayloadFilter）
    /// </summary>
    public class CardPutToBattlefieldEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Player Controller { get; set; }
        public bool Tapped { get; set; } // 墓碑载荷：生物横置已移除（2026-12-25 定稿版），恒 false
        /// <summary>来源区（发动区=打出结算、墓地=复活、None=token 新生）</summary>
        public Zone FromZone { get; set; }
        /// <summary>进场来源（区分手牌打出/效果召唤/复活/token/控制权变更）</summary>
        public EnterSource Source { get; set; }
    }

    /// <summary>
    /// 离场事件
    /// </summary>
    public class CardLeaveBattlefieldEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Player Controller { get; set; }
        public Zone Destination { get; set; }
    }

    // ==================== 发动区事件（已随 S3b 2026-11-04 删发动区退役） ====================
    // CardEnterActivationEvent / CardLeaveActivationEvent 定义已删（S3b 收口 2026-11-05）：
    // 卡施放中留来源区、不再进出发动区——订阅口迁 StackAdd（栈条目）/ CardActivationFailedEvent
    //（失败）/ StackResolutionEnd（结算完成）。

    /// <summary>
    /// 入场失败事件（发动通过但要进战场时己方战场已满 → 失败入墓）
    /// </summary>
    public class CardActivationFailedEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Player Controller { get; set; }
        public Zone FromZone { get; set; } // 尝试入场的来源区
        public string Reason { get; set; }
    }

    /// <summary>
    /// 主动效果发动被拒事件（2026-11-27）：条件/费用/时机不满足，玩家实际点了发动但引擎拒绝。
    /// 只供表现层（战斗音效 EffectFail）使用；不参与区域/光环判定，避免和 CardActivationFailed 混淆。
    /// </summary>
    public class EffectActivationRejectedEvent : GameEventBase
    {
        public Card Card { get; set; }
        public Player Controller { get; set; }
        public string Reason { get; set; }
    }

    // ==================== 信息族事件（宣言/预言） ====================

    /// <summary>
    /// 宣言结算事件（即时验证）：Hit + 揭示面（全手牌/样本/牌库顶；私密确认时 RevealedCards 为 null）。
    /// </summary>
    public class DeclareResolvedEvent : GameEventBase
    {
        public string Declaration { get; set; } // "维度:值" 编码
        public bool Hit { get; set; }
        public Player Controller { get; set; }  // 宣言者
        public List<Card> RevealedCards { get; set; }
        public bool Sampled { get; set; }       // true = 样本揭示（非全量）
    }

    /// <summary>
    /// 预言已登记事件（隐藏押注）：不含宣言内容——对手只知道"预言已立"。
    /// </summary>
    public class ProphecyRegisteredEvent : GameEventBase
    {
        public Player Declarer { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 预言验证事件（延迟验证时刻公开）：验证时机 = 对手下回合首张出牌；整回合未出牌 = 未命中。
    /// </summary>
    public class ProphecyResolvedEvent : GameEventBase
    {
        public Player Declarer { get; set; }
        public string Declaration { get; set; } // 验证时刻公开押注
        public bool Hit { get; set; }
        public Entity VerifiedCard { get; set; } // 命中/未命中所针对的卡（到期未验证为 null）
    }

    // ==================== 战斗事件 ====================

    /// <summary>
    /// 战斗阶段开始事件
    /// </summary>
    public class CombatPhaseStartEvent : GameEventBase
    {
        public Player AttackingPlayer { get; set; }
        public Player DefendingPlayer { get; set; }
    }

    /// <summary>
    /// 战斗阶段结束事件
    /// </summary>
    public class CombatPhaseEndEvent : GameEventBase
    {
        public Player AttackingPlayer { get; set; }
        public Player DefendingPlayer { get; set; }
    }

    /// <summary>
    /// 攻击宣言事件
    /// </summary>
    public class AttackDeclarationEvent : GameEventBase
    {
        public Entity Attacker { get; set; }
        public Entity Target { get; set; }
        public Player AttackingPlayer { get; set; }
    }

    /// <summary>
    /// 拼抢结算事件（2026-10-20 表现接入；2026-11-18 改版·手牌暗舍弃比费用）：拼抢引擎每次攻击宣言
    /// 评估**必发**——成败两态都发。旧口径只有成功侧 KeywordAppliedEvent（失败零事件），表现层无从
    /// 得知比拼结果；本事件补齐观察口：差值浮字+成败粒子（BattleFieldView.PlayClashResolvedAsync）消费，
    /// 日志族不受影响。字段名沿用旧抽样版（协议/回放兼容）：Reveal=舍弃卡，Power=舍弃费用。
    /// </summary>
    public class ClashResolvedEvent : GameEventBase
    {
        public Card EngineCard { get; set; }   // 拼抢引擎卡（攻击方场上）
        public Player AttackingPlayer { get; set; }
        public Card MyReveal { get; set; }     // 攻击方舍弃的卡（null=拒绝/空手=费用0；已落墓）
        public Card TheirReveal { get; set; }  // 对手舍弃的卡（null=同上）
        public int MyPower { get; set; }       // 攻击方舍弃费用（ClashCostOf 口径，抉择卡取最高分支）
        public int TheirPower { get; set; }    // 对手舍弃费用
        public int Threshold { get; set; }     // Then 锚价推导门槛
        public bool Success { get; set; }      // 差额（封顶6）≥ 门槛
    }

    /// <summary>
    /// 运势掷骰事件（2026-10-20 表现接入·一步点击定案）：主动（结算期 ApplyActiveLuckTrunkAsync）
    /// 与自动（OnRoutedEvent 按声明时机）两路掷骰**必发**——成败两态都发。表现层浮字消费
    /// 「投掷结果 d1+d2，效果通过/不通过」（BattleFieldView.PlayLuckRollAsync）；战报行另有
    /// KeywordApplied("运势") 播报（MatchLogRenderer 白名单）。
    /// </summary>
    public class LuckRolledEvent : GameEventBase
    {
        public Card EngineCard { get; set; }   // 掷骰引擎卡（来源单位）
        public Player Controller { get; set; } // 掷骰方
        public int D1 { get; set; }            // 骰一（1-6）
        public int D2 { get; set; }            // 骰二（1-6）
        public int Threshold { get; set; }     // 门槛 x（双骰各 ≥x）
        public bool Success { get; set; }      // d1 ≥ x 且 d2 ≥ x
    }

    /// <summary>
    /// 攻击取消事件（宣言后重检失败）：
    /// 宣言时点触发的效果抢先体力/消灭了攻击者（体力代价支付不出），或目标丢失——
    /// 宣言回滚（不支付、不计数、不入队），上层应让玩家重新确认攻击目标。
    /// </summary>
    public class CombatCancelledEvent : GameEventBase
    {
        public Entity Attacker { get; set; }
        public Entity OriginalTarget { get; set; }
        public Player AttackingPlayer { get; set; }
    }

    /// <summary>
    /// 攻击结算完成事件（2026-10-07 引入，原霜蚀光环配套）：一次攻击完整结算后发布
    ///（含先攻/连击/碾压全程；取消路径不发——取消不算"攻击后"）。
    /// 消费方：战报（MatchLogRenderer）与战斗演出（CombatChoreographer）。
    /// </summary>
    public class AttackResolvedEvent : GameEventBase
    {
        public Entity Attacker { get; set; }
        public Entity Target { get; set; }
        public Player AttackingPlayer { get; set; }
    }

    /// <summary>
    /// 阻拦宣言事件
    /// </summary>
    public class BlockDeclarationEvent : GameEventBase
    {
        public Entity Blocker { get; set; }
        public Entity Attacker { get; set; }
        public Player BlockingPlayer { get; set; }
    }

    /// <summary>
    /// 伤害事件
    /// </summary>
    public class DamageEvent : GameEventBase
    {
        public Entity Source { get; set; }
        public Entity Target { get; set; }
        public int Amount { get; set; }
    }

    /// <summary>
    /// 战斗伤害事件
    /// </summary>
    public class CombatDamageEvent : GameEventBase
    {
        public Entity Attacker { get; set; }
        public Entity Defender { get; set; }
        public int Damage { get; set; }
    }

    /// <summary>
    /// 生命值变更事件
    /// </summary>
    public class LifeChangeEvent : GameEventBase
    {
        public Player Player { get; set; }
        public int OldLife { get; set; }
        public int NewLife { get; set; }
        public Entity Source { get; set; }
        /// <summary>变更来源分类（2026-11-13 战场数值表现统一）：供表现层去重——伤害/回复/
        /// 疲劳路径各自已有专属演出与浮字，LifeChange 只承载血条刷新，不再重复出值浮字。
        /// 默认 None=未标注（旧发布点），表现层视同 Damage 口径。</summary>
        public LifeChangeCause Cause { get; set; }
    }

    /// <summary>生命变更来源（2026-11-13）：None=未标注；Damage/Heal/Fatigue=管线事件链伴随；
    /// LifeLoss=流失；Lifelink=系命；Modify/Set=属性修改/设置（StatModify/StatSet 同源）；
    /// Lock=生命锁钳制。（原 Reborn=复生回 1 已随 2026-12-26 复生机制删除退役。）</summary>
    public enum LifeChangeCause
    {
        None = 0,
        Damage,
        Heal,
        Fatigue,
        LifeLoss,
        Lifelink,
        Modify,
        Set,
        Lock,
    }

    /// <summary>
    /// 生命流失事件
    /// </summary>
    public class LifeLossEvent : GameEventBase
    {
        public Player Player { get; set; }
        public int Amount { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 生命回复事件
    /// </summary>
    public class LifeGainEvent : GameEventBase
    {
        public Player Player { get; set; }
        public int Amount { get; set; }
        public Entity Source { get; set; }
    }

    // ==================== 效果事件 ====================

    /// <summary>
    /// 效果发动事件
    /// </summary>
    public class EffectActivatedEvent : GameEventBase
    {
        public Effect ActivatedEffect { get; set; }
        public Player Activator { get; set; }
        public System.Collections.Generic.List<Entity> Targets { get; set; }
    }

    /// <summary>
    /// 效果结算事件
    /// </summary>
    public class EffectResolveEvent : GameEventBase
    {
        public Effect ResolvedEffect { get; set; }
        public EffectResolutionContext Context { get; set; }
    }

    /// <summary>效果飞行表现事件（2026-10-20 用户定案：**发动无效才什么都不播；效果无效或
    /// 效果对目标不适用（如不灭拦消灭）不影响效果发动的表演**）——效果已发动（费已付）但
    /// 目标上无结算结果（无伤害/死亡事件）时，由引擎补发本事件驱动弹体飞行+到达表现。
    /// 发布口：①ResolveCardCastAsync 效果无效分支（逐预选目标）；②消灭/摧毁被不灭等拦截
    ///（TryKill=false 逐目标）。正常结算路径不发（伤害/消灭事件自带飞行表现）。</summary>
    public class EffectFlightEvent : GameEventBase
    {
        /// <summary>施法者（弹体色回落口径与奇迹位抓拍用）。</summary>
        public Entity Source { get; set; }
        /// <summary>施放宿主卡（日志/溯源）。</summary>
        public Card CastCard { get; set; }
        public Entity Target { get; set; }
        /// <summary>效果基础色（发布方填原子行基准主色；null=表现层回落）。</summary>
        public ManaType? Tint { get; set; }
        /// <summary>不适用/无效原因（日志行文案，发布方填：效果无效 / 目标不灭——效果不适用 等）。</summary>
        public string Note { get; set; }
    }

    /// <summary>
    /// 栈空事件
    /// </summary>
    public class StackEmptyEvent : GameEventBase
    {
        public Player LastPriorityHolder { get; set; }
        /// <summary>本次结算是否含真实栈对象（2026-11-03 连锁日志行「连锁结束」）：
        /// 纯阶段窗排干（主/结束阶段窗折返）为 false——不出行防刷屏。</summary>
        public bool HadRealItems { get; set; }
        /// <summary>本窗口结算开始时栈上真实对象 ≥2（2026-11-04 连锁日志定案：无人跟连锁的
        /// 单件窗口是普通处理不是连锁——「连锁开始逆处理/连锁结束」两行只在真连锁窗口出，
        /// 单件窗口首行改「开始处理」且收尾不出行）。结算中触发的新效果走后续窗口各自判定。</summary>
        public bool WasChain { get; set; }
    }

    /// <summary>
    /// 效果作用次数记账变化事件（2026-10-13 手牌卡面 (x/y) 显示口径）：
    /// Record/Refund 各记账点发布；EffectId=null 表示整账重置（新回合/新对局）——
    /// 订阅方据此重查本回合已作用次数（数据层只读查询口 EffectExecutor.GetTurnUsageOf）。
    /// </summary>
    public class EffectUsageChangedEvent : GameEventBase
    {
        public string EffectId { get; set; }
        public Entity Source { get; set; }
    }

    // ==================== 状态事件 ====================

    /// <summary>
    /// 状态变更事件
    /// </summary>
    public class StateChangeEvent : GameEventBase
    {
        public StateChangeType Type { get; set; }
        public Entity Target { get; set; }
        public object OldValue { get; set; }
        public object NewValue { get; set; }
    }

    /// <summary>
    /// 体力消耗事件（2026-12-25 定稿版：取代生物横置——原 TapEvent 改义）。移动/普攻/守卫/主动/自动效果
    /// 耗体时发布；Amount=本次消耗、Remaining=余额；Reason=用途文案。触发时点 OnTap 映射到本事件。
    /// </summary>
    public class StaminaSpentEvent : GameEventBase
    {
        public Entity TappedEntity { get; set; } // 字段名沿用（事件流消费方零改动）：=消耗体力的实体
        public int Amount { get; set; }
        public int Remaining { get; set; }
        public string Reason { get; set; }
        public bool IsUntapping { get; set; } // 墓碑字段（恒 false）——原 TapEvent 载荷兼容
    }

    /// <summary>
    /// 体力恢复事件（2026-12-25 定稿版：原 UntapEvent 改义）。IsTurnStartReset=true=己方准备阶段
    /// 全体生物恢复满额（GameCore.RunStandbyAutomation——战报不出逐单位行，由 StandbyResetEvent 汇总承载）；
    /// false=效果驱动的恢复（激励原子等，照常出行）。触发时点 OnUntap 映射到本事件。
    /// </summary>
    public class StaminaRestoredEvent : GameEventBase
    {
        public Entity UntappedEntity { get; set; } // 字段名沿用：=恢复体力的实体
        public int Amount { get; set; }
        public int Current { get; set; }
        public bool IsTurnStartReset { get; set; }
    }

    /// <summary>
    /// 控制权变更事件
    /// </summary>
    public class ControlChangeEvent : GameEventBase
    {
        public Entity ChangedEntity { get; set; }
        public Player OldController { get; set; }
        public Player NewController { get; set; }
        public Effect Source { get; set; }
    }

    // ==================== 替代事件 ====================

    /// <summary>
    /// 替代事件
    /// </summary>
    public class ReplacementEvent : GameEventBase
    {
        public IGameEvent OriginalEvent { get; set; }
        public Effect ReplacementEffect { get; set; }
        public System.Collections.Generic.List<ReplacementApplication> AppliedReplacements { get; set; }
    }

    // ==================== 游戏开始事件 ====================

    /// <summary>
    /// 游戏开始事件
    /// </summary>
    public class GameStartEvent : GameEventBase
    {
        public Player FirstPlayer { get; set; }
        public Player SecondPlayer { get; set; }
    }

    // ==================== 游戏结束事件 ====================

    /// <summary>
    /// 游戏结束事件
    /// </summary>
    public class GameOverEvent : GameEventBase
    {
        /// <summary>胜者；null=平局（2026-12-23 P4：GameOverReason.Draw，Loser 亦 null）。</summary>
        public Player Winner { get; set; }
        public Player Loser { get; set; }
        public GameOverReason Reason { get; set; }
        public int TotalTurns { get; set; }

        /// <summary>平局（2026-12-23 P4）：胜者缺位即平局——消费方据此分流终局呈现/记账，不得把 null 当「我方负」。</summary>
        public bool IsDraw => Winner == null;
    }

    // ==================== 触发事件 ====================

    /// <summary>
    /// 触发式能力事件
    /// </summary>
    public class TriggerEvent : GameEventBase
    {
        public TriggeredAbility TriggeredAbility { get; set; }
        public IGameEvent OriginalEvent { get; set; } // 触发此能力的事件
        public Entity TriggerSource { get; set; }
    }

    // ==================== 栈事件 ====================

    /// <summary>
    /// 栈添加事件
    /// </summary>
    public class StackAddEvent : GameEventBase
    {
        public IStackObject AddedObject { get; set; }
        public Player AddingPlayer { get; set; }
    }

    /// <summary>
    /// 连锁询问事件（2026-11-03 连锁卡牌表现退役改日志定案）：响应窗口泵对优先权持有方
    /// 开问（收集到真实候选、进入决策口）时发布——日志行「xx询问连锁」。
    /// 0 候选的自动 Pass 不询问、不发本事件。
    /// </summary>
    public class ChainInquiryEvent : GameEventBase
    {
        public Player Holder { get; set; }
    }

    /// <summary>
    /// 连锁应答事件：询问后选择了响应并成功应用——日志行「xx连锁了xx」。
    /// 仅无既有内容行的响应种类发布；响应出牌走 CardPlayEvent.IsResponseCast、
    /// 守卫/效果发动各有专属行，不重复发。
    /// </summary>
    public class ChainRespondedEvent : GameEventBase
    {
        public Player Responder { get; set; }
        /// <summary>响应内容描述（引擎侧拼好：卡名带【】、效果名带「」，渲染端直接拼称谓）</summary>
        public string Description { get; set; }
    }

    /// <summary>
    /// 连锁拒绝事件：询问后让过（让过按钮/倒计时归零/AI 不作主/声明期取消）时发布——
    /// 日志行「xx拒绝了连锁」。未被询问的自动 Pass 不发。
    /// </summary>
    public class ChainDeclinedEvent : GameEventBase
    {
        public Player Decliner { get; set; }
    }

    /// <summary>
    /// 栈结算开始事件
    /// </summary>
    public class StackResolutionStartEvent : GameEventBase
    {
        public int StackSize { get; set; }
        /// <summary>结算开始时栈上**真实对象**数（阶段窗伪对象不计——2026-11-04 连锁日志定案：
        /// ≥2=有人跟了连锁=真连锁，行文用「连锁开始逆处理」；单件窗口是普通处理=「开始处理」。
        /// StackSize 原始计数含阶段窗不可作判据：主阶段窗下出牌栈=[阶段窗,卡]，StackSize=2 而非连锁）。</summary>
        public int RealCount { get; set; }
        /// <summary>结算起始栈顶（LIFO 首个结算项——2026-11-03 连锁日志行「连锁开始逆处理：xx」）；
        /// 纯阶段窗栈（顶=阶段窗伪对象）渲染端不出行。</summary>
        public EffectInstance TopItem { get; set; }
    }

    /// <summary>
    /// 栈结算完成事件（每弹一个栈对象结算完发布一次）
    /// </summary>
    public class StackResolutionEndEvent : GameEventBase
    {
        public int StackSize { get; set; }
        /// <summary>刚结算完的栈对象（2026-10-19 逆结算步进表现定案）：表现层据步快照映射
        /// 连锁链高亮/步标签（卡牌施放项携带 Source 卡）与战斗演出驱动位（攻击步开演）。
        /// 日志渲染不消费（MatchLogRenderer 未映射=空行），无头/验证零影响。</summary>
        public EffectInstance ResolvedItem { get; set; }
    }

    /// <summary>
    /// 优先权传递事件
    /// </summary>
    public class PriorityPassEvent : GameEventBase
    {
        public Player PassingPlayer { get; set; }
        public bool BothPassed { get; set; } // 双方连续Pass
    }

    /// <summary>
    /// 优先权获得事件
    /// </summary>
    public class PriorityGainEvent : GameEventBase
    {
        public Player GainingPlayer { get; set; }
    }

    // ==================== 关键词事件 ====================

    /// <summary>
    /// 关键词变更事件
    /// </summary>
    public class KeywordChangeEvent : GameEventBase
    {
        public Entity Target { get; set; }
        public string KeywordId { get; set; }
        public bool Added { get; set; }
        public Entity Source { get; set; }
    }

    /// <summary>
    /// 关键词生效事件：规则关键词产生实际作用的统一观察点
    /// （圣盾抵挡、护甲吸收、坚韧减免、剧毒致死、吸血/系命回复、守卫转移、
    ///   潜行失效、警戒体力反击、法术护盾挡效果等；复生回场 2026-12-26 已删）。
    /// 由 KeywordRules / CombatSystem / GameCore 的关键词结算点发布，
    /// 表现层（战报播报/UI 特效）据此呈现"关键词为什么改变了这次结算"。
    /// </summary>
    public class KeywordAppliedEvent : GameEventBase
    {
        /// <summary>生效对象（受方：被抵挡/被转移/回复者等）</summary>
        public Entity Target { get; set; }

        /// <summary>关键词 id（KeywordRules 常量；护甲指示物等机制用机制名）</summary>
        public string Keyword { get; set; }

        /// <summary>生效描述（自含中文短语，如"圣盾抵挡 4 点伤害"）</summary>
        public string Detail { get; set; }

        /// <summary>交互对方（伤害来源/攻击者等），可空</summary>
        public Entity Source { get; set; }
    }

    // ==================== 衍生物事件 ====================

    /// <summary>
    /// 衍生物创建事件（SummonToken 原子发布；落战场时与 CardPutToBattlefieldEvent(Source=TokenSpawned) 成对）
    /// </summary>
    public class TokenCreatedEvent : GameEventBase
    {
        public string TokenTemplateId { get; set; }
        public Player Controller { get; set; }
        public Entity Source { get; set; }
        public bool Tapped { get; set; }
        /// <summary>生成的 token 实例（ID = 模板ID#序号，对局中临时赋值）</summary>
        public Card Card { get; set; }
        /// <summary>落区（战场/手牌/牌组）</summary>
        public Zone DropZone { get; set; }
    }

}
