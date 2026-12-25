using System;
using System.Collections.Generic;
using System.Linq;

namespace CardCore.Attribute
{
    using CardCore;
    /// <summary>
    /// 指示物极性（定案）：正面=增益/资源，负面=减益/妨害。
    /// </summary>
    public enum CounterPolarity
    {
        /// <summary>正面（增益/资源类：护甲、+1/+1 等）</summary>
        Positive,
        /// <summary>负面（减益/妨害类：毒素、冻结、沉默、突袭紊乱、-1/-1 等）</summary>
        Negative,
        /// <summary>中性（极性0，2026-10-13 临摹定案：状态标记类——非增益非减益，
        /// 解减益 ClearNegative 不清；唯一读者 IsNegative 落非负面侧）</summary>
        Neutral,
    }

    /// <summary>
    /// 指示物分类（2026-10-08 终版定案；同日晚补裁决：换区口径按型翻转）——主轴，注册行必须显式选择：
    /// Resident 常驻=不随时间衰退，**换区清**（技能计数/耐久等消费型由各自事件消耗）；
    /// Decay 自然衰退=**层即剩余回合**，持有者回合结束 −1 层、归零即消失，**换区清**（战场减益不跟卡走）；
    /// Exception 生效自减=生效时自减消耗（护甲吸收/圣盾挡伤/复生替死/潜行失效/毒素发作减半/
    /// 角色攻击烧光/诅咒祝福抽到消层），**换区不清**（跨区存活——诅咒须活过牌库→手牌正依赖此档）；
    /// System 系统=引擎主干（BranchEngines）内部投放与消耗，不给玩家用（倒计时——换区清，
    /// 重入场经引擎兜底重挂）。
    /// 【Duration 轴已全灭（2026-10-08）】"持续时间"概念由层数全面取代；换区清与否由分类表达
    /// （Resident/Decay/System 清，Exception 不清），对应原子表 Tags 行为三型。
    /// </summary>
    public enum CounterClass
    {
        /// <summary>常驻：不随时间衰退；换区清（消费型由事件消耗：技能计数/耐久）</summary>
        Resident,
        /// <summary>自然衰退：层=剩余回合，持有者回合末 −1，归零消失，换区清</summary>
        Decay,
        /// <summary>生效自减：生效时自减消耗，换区不清（护甲/圣盾/复生/潜行/毒素/角色攻击/诅咒/祝福）</summary>
        Exception,
        /// <summary>系统：引擎主干内部驱动，不给玩家用（倒计时）；换区清（引擎重挂兜底）</summary>
        System,
    }

    /// <summary>属性指示物对应的字段类别（附加时即时回写、清除时反向回写）。
    /// 定案：攻/血指示物为**单向粒度**（增加/减少各一，单独成行方便后续取用，如分类净化/对消）；
    /// 每层效果固定（±1），计数恒正，方向由类别承载。</summary>
    public enum StatCounterKind
    {
        None,
        /// <summary>攻击力增加（每层 +1 攻，仅场上）</summary>
        PowerUp,
        /// <summary>攻击力减少（每层 −1 攻，仅场上）</summary>
        PowerDown,
        /// <summary>生命值增加（每层 +1 上限与当前，仅场上）</summary>
        LifeUp,
        /// <summary>生命值减少（每层 −1 上限，归零交 SBA，仅场上）</summary>
        LifeDown,
        /// <summary>费用增加（每层 +1 费，仅手牌生效，离手消失）</summary>
        CostUp,
        /// <summary>费用减少（每层 −1 费，仅手牌生效，离手消失）</summary>
        CostDown,
        /// <summary>+1/+1 属性增加（历史 id）</summary>
        PlusOnePlusOne,
        /// <summary>-1/-1 属性减少（历史 id，SBA 与 +1/+1 对消）</summary>
        MinusOneMinusOne,
    }

    /// <summary>
    /// 指示物层语义：一"层"在该指示物上意味着什么（Decay 类恒为 Clock——层即持续）：
    /// Strength=强度（每层一份效果：属性层每层 ±1、护甲每层吸收 1 点、毒素每层 1 点伤害基数）；
    /// Clock=时钟（层=剩余回合：冻结/易损/紊乱/沉睡/锁定）；
    /// Display=纯显示（层仅累计展示，效果与层数无关的门槛指示物：沉默/展示类）；
    /// Reading=读数（层本身就是数值：角色攻击力、技能发动计数）。
    /// </summary>
    public enum CounterLayerRole
    {
        /// <summary>强度：每层一份效果（可叠加生效）</summary>
        Strength,
        /// <summary>时钟：层=剩余回合（倒数消耗）</summary>
        Clock,
        /// <summary>显示：层仅累计展示，效果与层数无关</summary>
        Display,
        /// <summary>读数：层本身就是数值</summary>
        Reading,
    }

    /// <summary>
    /// 指示物消退驱动（机制轴；主分类见 CounterClass）：谁来推进消退/消耗——
    /// None=无自动消退（Resident 常驻）；TurnEndTickDown=持有者回合末逐层倒数（=Decay 类，
    /// ③块按此遍历）；External=外部系统驱动（例外例程、引擎主干、伤害管线吸收/装备消耗）；
    /// TurnEndRemove=持有者回合末整清（OnTurnEnd ②b 块）；OpponentTurnEndRemove=对手回合末整清
    ///（OnTurnEnd ②c 块，结算非回合方实体）。
    /// </summary>
    public enum CounterTickPolicy
    {
        /// <summary>无自动消退（常驻）</summary>
        None,
        /// <summary>持有者回合末逐层倒数（归零解除）</summary>
        TurnEndTickDown,
        /// <summary>外部系统驱动消退/消耗</summary>
        External,
        /// <summary>持有者回合末整清（2026-12-03 随临时护甲新增）：不逐层倒数，持有者回合结束全部移除
        ///（OnTurnEnd ②b 块）。临时护甲 2026-12-04 已迁 OpponentTurnEndRemove——**当前没有登记成员**，
        /// 档位与 ②b 块保留给以后「持有者自己回合末整清」的指示物。</summary>
        TurnEndRemove,
        /// <summary>对手回合末整清（2026-12-04 用户定案）：只在**对手**回合结束时全部移除，
        /// 持有者自己的回合末不动——临时护甲专用（生效消耗 + 对手回合末解除，双移除）。</summary>
        OpponentTurnEndRemove,
    }

    /// <summary>指示物规格：id → 极性 + 分类 + 层语义 + 消退驱动 + 重置拦截 + 属性回写类别。
    /// 注册行即行为全景（2026-10-08 终版：Duration 轴删除，持续=层）。</summary>
    public class CounterSpec
    {
        public string Id;
        public CounterPolarity Polarity;
        /// <summary>分类主轴（Resident/Decay/Exception/System）</summary>
        public CounterClass Class = CounterClass.Resident;
        /// <summary>层语义（Strength/Clock/Display/Reading；Decay 类恒 Clock）</summary>
        public CounterLayerRole LayerRole = CounterLayerRole.Display;
        /// <summary>消退驱动（None/TurnEndTickDown/External/TurnEndRemove/OpponentTurnEndRemove）</summary>
        public CounterTickPolicy TickPolicy = CounterTickPolicy.None;
        /// <summary>持有期间无法重置（Decay 类专属标记：冻结/沉睡；倒数统一在回合末③块）</summary>
        public bool BlocksUntap;
        /// <summary>播报显示名（消退播报用）</summary>
        public string DisplayName;
        /// <summary>属性回写类别（None=非属性指示物）</summary>
        public StatCounterKind StatKind = StatCounterKind.None;
    }

    /// <summary>
    /// 指示物统一管理（2026-10-08 终版：四分类 + 层即持续 + 换区口径按型）。
    ///
    /// 【设计原则】
    /// - 时间行为只有四种：Decay 类=持有者回合末 −1 层（层=剩余回合，归零消失）；
    ///   TurnEndRemove 档（2026-12-03 随临时护甲新增）=持有者回合末**整清**（全部移除；临时护甲
    ///   2026-12-04 已迁下一档，当前无登记成员）；OpponentTurnEndRemove 档（2026-12-04 用户定案）=
    ///   **对手**回合末整清、持有者自己回合末不动（临时护甲专用）；其余=不降层。
    ///   Duration 概念已由层数全面取代（UntilEndOfTurn 整清/永久档/三轨永久层均已退役）。
    /// - 换区口径按型（2026-10-08 晚补裁决）：Resident/Decay/System **换区清**（战场减益与常驻层
    ///   不跟卡走；倒计时引擎重挂兜底）；Exception 生效自减**换区不清**（护甲/圣盾/复生/潜行/毒素/
    ///   坚韧/易损/角色攻击/诅咒/祝福跨区存活——诅咒活过牌库→手牌正依赖此档；
    ///   坚韧/易损 2026-10-09 自 Resident/Decay 迁入：生效=受伤拦减/放大——坚韧生效后减半 floor，
    ///   易损 2026-11-09 改全部移除）。
    /// - 清除口收敛为四：换区 ClearAll（清非 Exception）｜驱散 PurgeAll（除系统指示物外全清）｜
    ///   净化 ClearNegative（负面极性，除系统指示物外）｜Decay 自然归零。
    ///   ※ 术语按原子表行名：驱散=Purify→PurgeAll（全剥临时关键词与指示物）；净化=RemoveDebuffs→
    ///   ClearNegative（只剥负面）。本文件旧注释把 Purify 也叫「净化」，以原子表为准。
    /// - 系统指示物（CounterClass.System：倒计时/死亡计数/触发计数/过载）**不受净化与驱散影响**，
    ///   按各自定义的衰减方式自行清除（用户 2026-12-13 定案）：PurgeAll 自 2026-12-07 起豁免；
    ///   ClearNegative 自 2026-12-13 起豁免（此前负面极性的过载会被净化剥掉，违反其「不可净化」）。
    ///   换区清口径不变（过载例外：换区也不清，见 ClearCounters）。
    /// - 消耗型（Exception 全员 + Resident 的技能计数/耐久）由各自事件消耗（TickPolicy=External 标注归属）。
    /// - 重置拦截经 RuleHooks.IUntapBlockRule 接入（BlocksUntap 标记：冻结/沉睡持有期间无法重置），
    ///   其余指示物不改回合规则（回合开始横置重置照常）。
    /// - 新指示物 = 此处登记一条（OCP：不改引擎热点）；未登记 id 保守视为 正面/常驻换区清。
    /// </summary>
    public static class CounterRules
    {
        // ---- 指示物 id 常量（新指示物 = 一条常量 + 一条 spec）----
        /// <summary>毒素（生效自减类）：无持续时间、只有层数——持有者每回合结束受到=层数的伤害，
        /// 随后层数减半（向下取整，0.5→0）。**换区不清**、净化可清。施加口=AddToxinHandler/毒刺改写。</summary>
        public const string ToxinCounter = "Toxin";
        /// <summary>沉默：持有者不可发动主动效果（换区清）</summary>
        public const string SilenceCounter = "Silence";
        /// <summary>
        /// 失效（2026-09-09 定案蓝3；2026-10-19 规格定名「缄默」，2026-10-31 改名「失效」，
        /// 运行时 id 沿用 Nullify）：持有者的**自动效果**失效——拦全部触发式（含登场 OnPlay）
        /// + 拦本体关键词（HasKeyword 收口，先攻/剧毒/守护/再生等一概失效）。
        /// 【2026-10-31 改名定案：光环域整体退出】不再压光环——连接光环来源（LinkAuraSystem）/
        /// 规则光环载体（RuleAuraSystem）被失效照常生效，打在受益者身上同样不除光环（光环不物化）。
        /// 指示物能力（圣盾/坚韧/潜行/荆棘）不归此管——由净化/减益解除清除。
        /// 与沉默对称：沉默拦主动（CanActivate）、失效拦自动。换区清除。
        /// </summary>
        public const string NullifyCounter = "Nullify";
        /// <summary>
        /// 易损（2026-10-09 生效自减定案，同毒素档，表行 e83505b8/AddVulnerable）：无持续时间、只有层数——
        /// 每次受到伤害时每层使受到的伤害 +1，生效后层数全部移除（2026-11-09 改版：原为减半 floor）。
        /// 放大+移除口=KeywordRules.ApplyDamage 第 0 步；换区不清（生效自减档）、净化/解减益可清。
        /// </summary>
        public const string VulnerableCounter = "Vulnerable";
        /// <summary>
        /// 坚韧（2026-10-09 生效自减改版，表行 a8f7f476/GrantToughness）：每次受到伤害时每层使伤害 −1，
        /// 实际拦到伤害即生效——生效后层数减半（向下取整；易损的正面镜像——2026-11-09 起易损改全部
        /// 移除，镜像仅余拦减/放大向）；可叠加。
        /// Entity 级（角色可持有——旧关键词形态 is Card 死线随之消解）；换区不清（生效自减档）、净化可清。
        /// 施加口=GrantToughnessHandler；拦减+减半口=KeywordRules.ApplyPreventionLayers 第 4 层
        ///（ReduceByToughness；2026-12-03 临时护甲插入为第 2 层后坚韧顺延为第 4 层）。
        /// </summary>
        public const string ToughnessCounter = "Toughness";
        /// <summary>
        /// 荆棘（2026-10-16 新增，红1/层，表行/GrantRetaliation；2026-11-09 改名——原「报复」让名
        /// 给等量反噬的新关键词，运行时 id 仍 Retaliation，同嘲讽→帷幕先例）：持有者**实际受到伤害**
        /// （防护层后仍有剩余落定——完全挡住不触发）时，对伤害来源造成等于层数的
        /// 伤害（非战斗伤害，来源=持有者），生效后层数减半（向下取整）。自伤（来源=自身）不触发；
        /// 双方互带时先减半再反击=层数几何衰减，天然封死无限互弹。
        /// Entity 级；换区不清（生效自减档）、净化可清。施加口=GrantRetaliationHandler；
        /// 触发口=KeywordRules.ApplyDamage 管线尾段（吸血后、剧毒前）。
        /// </summary>
        public const string RetaliationCounter = "Retaliation";
        /// <summary>
        /// 圣盾（2026-10-08 指示物化，表行 c8624e6a/GrantDivineShield）：每层抵挡一次任意伤害
        ///（战斗+效果，吸收的是易损放大后的量）并消耗 1 层；可叠加（每层一份）。
        /// Entity 级（角色可持有）；一切伤害照挡（穿透档已删 2026-10-31）。
        /// 挡下口=ApplyPreventionLayers 第 1 层；换区不清（生效自减档）、净化可清。
        /// </summary>
        public const string DivineShieldCounter = "DivineShield";
        /// <summary>
        /// 复生（2026-10-08 指示物化，表行 94f6a32d/GrantReborn）：每层一次死亡替代——
        /// 不进墓不离场、生命变 1，消耗 1 层；湮灭不可救。Entity 级（2026-10-19 角色复生）：
        /// 角色归零宣判前消耗（StateBasedActions.ExecuteZeroLife 闸）——回 1 血、不发角色死亡事件。
        /// 横置平衡阀已退役（2026-10-19）——复生回场即可用，与「入场即可用」口径统一。
        /// 消耗口=KeywordRules.TryReborn（卡牌死亡路径送墓前 / 角色 SBA 宣判前调用）；
        /// 换区不清（生效自减档）、净化可清。
        /// </summary>
        public const string RebornCounter = "Reborn";
        /// <summary>
        /// 潜行（2026-10-08 指示物化，表行 2addfe0c/GrantStealth；2026-10-19 Entity 级——角色可持有）：
        /// 持有层数 &gt;0 且己方场上另有未潜行/未隐密友方实体（战场单位或角色）期间不可被攻击/效果
        /// 指定——判定单源 EntityEffectExtensions.IsHiddenFromTargeting（2026-11-02 改版：全员隐藏时
        /// 潜行整体失效）；宣言攻击结算/守卫拦截/主动发动效果各消耗 1 层（2026-11-02 改版——
        /// 实际受伤不消耗、触发式效果不消耗）；换区不清（生效自减档）、净化可清。
        /// 隐密（Concealed）仍是关键词——不消耗、无友方暴露条件，是潜行的持续版。
        /// </summary>
        public const string StealthCounter = "Stealth";
        /// <summary>
        /// 法术护盾（2026-10-09 指示物化，表行 7270df35/GrantSpellShield）：每层抵消一次对手
        /// 效果对自身的作用——该效果执行时被移出目标列表并消耗 1 层（候选/查询阶段不消耗）。
        /// 施加口=GrantSpellShieldHandler；消耗口=KeywordRules.ConsumeSpellShields
        ///（EffectHandlerRegistry.PrepareForExecution 前置过滤）；换区不清（生效自减档）、净化可清。
        /// </summary>
        public const string SpellShieldCounter = "SpellShield";
        /// <summary>耐久（2026-09-13 装备系统）：武器/效果装备的使用期限——反伤/主动攻击/转移/主动效果各 -1，
        /// 归零销毁入墓（Smash 同款直毁）。正面常驻（净化可削——对位手段）。</summary>
        public const string DurabilityCounter = "Durability";
        /// <summary>触发计数（2026-11-10 规格 §4；**2026-11-13 定案后退役**）：旧「每满 3 次触发扣整份
        /// 入场耐久 D」的累计层——2026-11-14 档位制起耐久按「每次触发扣表值」（2026-11-20 起
        /// =GameRules.AutoEffectDurabilityCost，默认 1；见 ConsumeTriggerDurability）直接扣，
        /// 本计数不再读写。保留注册只为旧存档/快照 Counters 兼容
        ///（Reading 层、UI 全隐藏、换区清）。</summary>
        public const string DurabilityTriggerCounter = "DurabilityTrigger";
        /// <summary>过载（2026-11-09 §11 裁定；2026-11-10 实现）：每卡效果预算（CardEffectBudget）
        /// 一回合累计 30 次发动/触发/高危关键词后挂载——主动/自动/自动触发型关键词失效、攻守拒绝宣言。
        /// System 类：不可净化/驱散（PurgeAll 2026-12-07、ClearNegative 2026-12-13 两口均豁免）、
        /// 不可换区清除（ClearCounters 例外），只在下回合开始移除；
        /// 不受绝缘体豁免（读取走裸计数）。</summary>
        public const string OverloadCounter = "Overload";
        /// <summary>
        /// 角色攻击（2026-10-07 角色参战定案·弹药原子，例外类）：层数=角色攻击力读数（GetPower(Player) 直读）。
        /// 角色攻击或反击结算后**全部移除**（RemoveHeroAttackAmmo）——攻击与反击共用同一份弹药，
        /// 弹药即闸门；持有期间常驻（计价档=与生物攻击力增加同价；角色不换区，
        /// 实际只经攻击/反击消耗与净化清除）。
        /// </summary>
        public const string HeroAttackCounter = "HeroAttack";
        /// <summary>攻击力增加指示物（每层 +1 攻，仅场上）</summary>
        public const string PowerUpCounter = "PowerUp";
        /// <summary>攻击力减少指示物（每层 −1 攻，仅场上）</summary>
        public const string PowerDownCounter = "PowerDown";
        /// <summary>生命值增加指示物（每层 +1 上限与当前，仅场上）</summary>
        public const string LifeUpCounter = "LifeUp";
        /// <summary>生命值减少指示物（每层 −1 上限，仅场上）</summary>
        public const string LifeDownCounter = "LifeDown";
        /// <summary>费用增加指示物（每层 +1 费，仅手牌，离手消失）</summary>
        public const string CostUpCounter = "CostUp";
        // legacy 恒灰档 CostDown 已删（2026-11-02 减费改造）：GetCardCost 不再读、无投放口
        //（2026-10-31 四色化后表原子退役）、无存量卡引用——四色档全面接棒。
        /// <summary>四色费用降低（2026-10-31 P12 充能定案）：灰/红/蓝/绿各一类，每层只减对应
        /// 颜色的费用（GetCardCost 逐色套层、逐色钳 0 不串色）；由「费用减少」指示物原子投放、
        /// 换区清除（Resident）。2026-11-15 充能机制已整链删除——本四色层保留，供卡效果投放。</summary>
        public const string CostDownGrayCounter = "CostDownGray";
        /// <summary>费用降低（红）——每层红费 −1。</summary>
        public const string CostDownRedCounter = "CostDownRed";
        /// <summary>费用降低（蓝）——每层蓝费 −1。</summary>
        public const string CostDownBlueCounter = "CostDownBlue";
        /// <summary>费用降低（绿）——每层绿费 −1。</summary>
        public const string CostDownGreenCounter = "CostDownGreen";
        /// <summary>四色费用增加（2026-10-31 通用费用增减四色化）：灰/红/蓝/绿各一类，每层只加
        /// 对应颜色的费用（GetCardCost 逐色套层，与四色减同口）；表原子 AddCostUpGray..Green 投放、
        /// 换区清除（Resident 同口径）。</summary>
        public const string CostUpGrayCounter = "CostUpGray";
        /// <summary>费用增加（红）——每层红费 +1。</summary>
        public const string CostUpRedCounter = "CostUpRed";
        /// <summary>费用增加（蓝）——每层蓝费 +1。</summary>
        public const string CostUpBlueCounter = "CostUpBlue";
        /// <summary>费用增加（绿）——每层绿费 +1。</summary>
        public const string CostUpGreenCounter = "CostUpGreen";
        /// <summary>技能发动计数（2026-09-22 升级=抉择式条件分支定案）：挂在技能卡上，每发动 +1；
        /// 升级门读它（此前已发动 ≥7 次 → 走升级档）。常驻——随技能卡存续，
        /// 换技能卡=新卡计数归零；净化可清（极端交互，接受）。</summary>
        public const string SkillUseCounter = "SkillUse";
        /// <summary>+1/+1（历史 id 保留；2026-10-08 永久档退役后与换区清层同语义）</summary>
        public const string PlusOneCounter = "+1/+1";
        /// <summary>-1/-1（历史 id，SBA 对消）</summary>
        public const string MinusOneCounter = "-1/-1";
        // ---- 三轨制·生物轨永久档已退役（2026-10-08 Duration 轴删除）：四永久 id 删除，
        //     生物赋属性一律落换区清层（跨区永久只剩魔法/设置轨直写）----

        /// <summary>展示：被展示的卡持续暴露——双方可点击对应区域查看（网络快照/事件流不隐藏），
        /// 可作筛选条件（TargetFilter "Exposed"）与「本回合不可使用/送墓/换费用减免」类设计的挂点。
        /// 换区清除（用户定案：离开被展示时所在区域即失效）。</summary>
        public const string ExposedCounter = "Exposed";

        // ---- 系统指示物（2026-10-08 定案：引擎主干行用到的指示物归系统，不设玩家可组合的指示物表行
        //      ——投放/触发/消耗全部由引擎（BranchEngines/CurseSystem）内部驱动。诅咒/祝福后经
        //      2026-10-08 晚补裁决移入 Exception 生效自减（换区不清——跨区存活是机制必需），系统类=倒计时/死亡计数）----
        /// <summary>倒计时：引擎主干·倒计时的计数层——控制者准备阶段 −1，归零触发奖励并重置。
        /// 仅由引擎投放（BranchEngines.ArmCountdownOnEnter——真实入场与静默播种共用），无玩家表行；
        /// 换区清（引擎重挂兜底）。</summary>
        public const string CountdownCounter = "Countdown";
        /// <summary>死亡计数（2026-11-20 原子属性化；2026-11-24 口径更新）：**手牌中**携带 deathToll
        /// 原子的卡，每次双方生物死亡 +1（**无满值**——旧满 6/满 9 口径退役）；计数是该卡 {value}
        /// 原子的执行期增幅（EffectHandlerRegistry.DeathTollBonusOf，无门槛触发）；进战场**冻结**
        /// （手牌→战场换区保留），离场清零。
        /// 仅由引擎投放（BranchEngines.OnCreatureDestroyed），无玩家表行。</summary>
        public const string DeathTollCounter = "DeathToll";
        /// <summary>诅咒（2026-10-08 引擎主干化；生效自减类）：由引擎主干·附加诅咒施放时投放到对手牌库的卡上——
        /// 跨区存活（须活过牌库→手牌的换区清除），对手抽到该卡时 CurseSystem 自动执行诅咒分支效果
        /// 并消层（一次性）。无玩家表行。</summary>
        public const string CurseCounter = "Curse";
        /// <summary>祝福（2026-10-08；生效自减类）：同诅咒，作用面=自己牌库——由引擎主干·附加祝福投放，
        /// 抽到该卡时执行祝福分支效果并消层（一次性）。无玩家表行。</summary>
        public const string BlessingCounter = "Blessing";
        /// <summary>锁定（衰退类）：层数=剩余回合，
        /// 持有者回合结束 −1（手牌区与场上同样倒数——持有者侧结算域含手牌）；
        /// 持有期间无法使用——打出/响应出牌同门封锁（LockedCardRestriction），
        /// 但可作为地牌放置（CanServeAsLand 2026-11-02 起放行）。归零解锁。</summary>
        public const string LockCounter = "Lock";

        /// <summary>保护三档（2026-10-30 指示物化定案，GrantProtection 原子 3 行族挂载；衰退类）：
        /// 层=持续到自己第 N 个回合结束（挂上即生效——持有期间不分回合侧；1 层=只在自己回合生效，
        /// 2 层=自己+对手+再自己），**持有者回合结束 −1 归零消失**，换区清；Entity 级（角色可持有）。
        /// 施加口=GrantProtectionHandler（目标=己方单位含角色——全体档已删 2026-10-30：指示物
        /// 只作用于挂载单位）；改写口=ProtectionRules.ModifyDamage（KeywordRules.ApplyDamage）
        /// 与 ClampLife（落血三路）。</summary>
        public const string HalveShieldCounter = "HalveShield"; // 减半：持有期间受到的伤害减半（向上取整 3→2）
        public const string NullShieldCounter = "NullShield";   // 全免：持有期间受到的伤害变为 0
        public const string LifeFloorCounter = "LifeFloor";     // 生命锁：持有期间生命值不会低于 1
        // 无实体指示物 SpellbanCounter 已删（2026-12-03 关键词化回归·「巨构/无实体改关键词」定案）：
        // 原语义（持有期间每次受到的伤害固定变为 1，衰退层=持续回合）整体迁 KeywordRules.Spellban
        // 关键词（巨构，GrantKeywordHandlerFactory.Specs 目录映射；2026-12-03 起效果层通道已删，
        // 只剩卡面本体/光环条目，全轨取代不叠加——不再有层/回合倒数）；
        // 钳口位置不变（KeywordRules.ApplyDamage 守护改写之后）。墓碑保留防旧档引用复活。
        /// <summary>
        /// 反疗（2026-10-09，黑2，表行 6b9c4b90/GrantDepravity；原名堕落·仅角色，同日用户改名放开）：
        /// 任意有生命单位（生物+角色，双方）可持——该目标下一次受到的治疗改写为等量伤害并消耗 1 层
        ///（改写口=EntityEffectExtensions.Heal 咽喉，伤害光源=施加方 GetCounterSource）。
        /// 生效自减档（换区不清）；多层=逐次各拦一次治疗；满血可选性=TargetFilterSystem.Damaged
        /// 豁免口。净化可清（生物侧 ClearNegative 负面极性；角色无净化通道——只能被消耗）。
        /// </summary>
        public const string DepravityCounter = "Depravity";
        /// <summary>
        /// 重放（2026-11-02 改版：对玩家指示物，蓝5，表行 93648aa7/GrantReplay）：挂**玩家**（双方角色）——
        /// 该玩家使用的下一张法术/主动效果结算后自动消耗 1 层并再执行一轮（效果行+代价行——
        ///「包括效果和代价」，元素费用不重复；重放轮不再消耗层——「重放不触发重放」；
        /// 消耗口=EffectExecutor.ExecuteAsync 结算段·先闸后付——代价可付闸
        /// CostPayability.AllPayableForReplay 溢出制不过=重复无效且**层保留**等下一张）。
        /// 生效自减档、**无回合限制**（不倒数——层跨回合存续直至消耗；换区不清口径对角色无副作用）。
        /// 旧单位挂载口径（2026-10-09 白4）已随改版退役。
        /// </summary>
        public const string ReplayCounter = "Replay";
        /// <summary>
        /// 临时（2026-10-10 回响临时指示物化，白2，表行 GrantTemporary）：复制卡的「临时」标记——
        /// 持有者回合结束时该卡**不在战场则从游戏中移除**（消失，不进墓）。2026-10-12 生效自减改稿：
        /// 在战场**不生效也不倒数**（旧「衰退−1层转正」路径退役——挂标卡在场持续保有遗忘，
        /// 一旦离场即于回合末出局，永不转为可入元素池的真卡）。Exception 档换区不清——标记须跟卡
        /// 进墓地/牌库，回合末检查才可及（复制体沉墓/洗回牌库同样到期出局）；回合末例程=OnTurnEnd ②块
        /// （不进 ③通用倒数——避免双扣）。施加口=TempCopyRules.CreateTemporaryCopy（回响复制体恒 1 层）
        /// + GrantTemporaryHandler（白2/层）。
        /// </summary>
        public const string TempCounter = "Temp";
        /// <summary>
        /// 变形（2026-10-13 临摹/变形赋予定案，中性 Resident）：临摹（自身复制场上生物/结界）与
        /// 变形赋予（目标变成引用卡）的状态标记——层恒 1，复制面=身份/属性/关键词/文本效果
        ///（跳过其规则光环步）；变为结界形态自动非横置（结界无横置态）。
        /// 解除即还原原形态（**纯回滚不刷新**——快照含横置态/生命/耐久，不发入场事件、不做人场刷新）：
        /// 换区清（ClearAll）与净化全清（PurgeAll）两口驱动，钩子=ClearCounters→MorphSystem.RestoreIfMorphed；
        /// 解减益（ClearNegative）不清中性。发动补价（差额恒蓝）读快照前后声明费。
        /// </summary>
        public const string MorphStateCounter = "Morph";

        private static readonly Dictionary<string, CounterSpec> _registry =
            new Dictionary<string, CounterSpec>();

        static CounterRules()
        {
            // ---- 生效自减（Exception：生效时自减消耗，**换区不清**——2026-10-08 晚补裁决统一口径）----
            // 护甲：伤害管线逐点吸收（每层 1 点）
            Register(new CounterSpec { Id = KeywordRules.ArmorCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "护甲" });
            // 临时护甲（2026-12-03 新增，AddTempArmor 原子投放；后手补偿 2026-12-23 D2 起改回永久护甲、不再用本指示物）：与护甲同吸收口径（每层 1 点、
            // 先于永久护甲——ApplyPreventionLayers 第 2 层）。**2026-12-04 改版**：移除时机改为
            // 「生效消耗 + 对手回合末整清」（OpponentTurnEndRemove，OnTurnEnd ②c）——不再在持有者自己
            // 回合末自然解除；小精灵等护甲投放也走临时护甲。Exception 换区不清、净化/解减益可清（正极性）
            Register(new CounterSpec { Id = KeywordRules.TempArmorCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.OpponentTurnEndRemove, DisplayName = "临时护甲" });
            // 圣盾/复生/潜行（2026-10-08 指示物化，生效自减类）：每层一份效果、由各自事件消耗 1 层
            //（圣盾挡伤/复生替死/潜行失效口各 −1；External），换区不清、净化可清
            Register(new CounterSpec { Id = DivineShieldCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "圣盾" });
            Register(new CounterSpec { Id = RebornCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "复生" });
            Register(new CounterSpec { Id = StealthCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "潜行" });
            // 法术护盾（2026-10-09 指示物化，生效自减类收官）：每层抵消一次对手效果的作用
            //（消耗口=ConsumeSpellShields 效果执行前置过滤）；关键词族消耗型成员就此清零
            Register(new CounterSpec { Id = SpellShieldCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "法术护盾" });
            // 坚韧（2026-10-09 生效自减改版，自 Resident 迁入）：受伤每层 −1——实际拦到伤害即生效，
            // 生效后层数减半（floor）；拦减口=KeywordRules.ApplyPreventionLayers 第 4 层；换区不清、净化可清
            Register(new CounterSpec { Id = ToughnessCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "坚韧" });
            // 荆棘（2026-10-16 新增，红1/层；2026-11-09 改名，原「报复」）：受伤反噬——实际受到伤害时
            // 对来源造成=层数的伤害，先减半再反击（互带几何衰减防互弹）；触发口=KeywordRules.ApplyDamage 管线尾段
            Register(new CounterSpec { Id = RetaliationCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "荆棘" });
            // 毒素：层=伤害基数——持有者每回合末受到=层数的伤害，随后层数减半（floor）。
            // 例程在 OnTurnEnd ①（ProcessToxinException）；换区不清、净化可清
            Register(new CounterSpec { Id = ToxinCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "毒素" });
            // 易损（2026-10-09 生效自减改版，自 Decay 迁入；2026-11-09 双改版：①全部移除 ②移防护层后）：
            // 受伤每层 +1 → 生效后层数全部移除；无回合末倒数；放大+移除口=KeywordRules.ApplyDamage
            // 防护层后（完全挡住不放大不消耗——圣盾/护甲/坚韧先吸收，剩余量才放大）；换区不清、净化/解减益可清
            Register(new CounterSpec { Id = VulnerableCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "易损" });
            // 角色攻击：弹药读数，攻击/反击结算后全烧（RemoveHeroAttackAmmo）
            Register(new CounterSpec { Id = HeroAttackCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Reading, TickPolicy = CounterTickPolicy.External, DisplayName = "角色攻击" });
            // 诅咒/祝福（生效自减·引擎投放——无玩家表行；抽到触发一次性消层；换区不清是跨区存活必需）
            Register(new CounterSpec { Id = CurseCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.External, DisplayName = "诅咒" });
            Register(new CounterSpec { Id = BlessingCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.External, DisplayName = "祝福" });
            // 反疗（2026-10-09，黑2，原名堕落·仅角色，同日放开为任意有生命单位）：
            // 下一次受到的治疗改写为等量伤害并消耗 1 层（改写口=EntityEffectExtensions.Heal 咽喉）；
            // 换区不清、生物侧净化可清（角色无净化通道）
            Register(new CounterSpec { Id = DepravityCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "反疗" });
            // 重放（2026-11-02 改版，蓝5）：挂玩家（双方角色）——其使用的法术/主动效果结算后
            // 消耗 1 层并再执行一轮（含代价行；重放不触发重放；消耗口=EffectExecutor.ExecuteAsync）；
            // 生效自减档无回合限制（不倒数，层跨回合存续直至消耗）
            Register(new CounterSpec { Id = ReplayCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "重放" });
            // 临时（2026-10-10 回响临时指示物化，白2）：持有者回合末不在战场→从游戏中移除；
            // 2026-10-12 生效自减改稿——在战场不生效也不倒数（旧 Clock 场上倒数/转正退役，
            // 同档对齐圣盾/复生等「生效才消耗」形状）；Exception 换区不清——
            // 标记跟卡跨区（沉墓/洗牌库的复制体同样到期出局）；负面极性——净化/解减益可清
            //（净化救临时卡=统一指示物的交互点）
            Register(new CounterSpec { Id = TempCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Exception, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "临时" });
            // 过载（2026-11-09 §11 裁定）：每卡 30 次预算挂载的系统冻结指示物——不可净化/换区清
            //（ClearCounters 开例外），下回合开始由 CardEffectBudget.OnNewTurn 移除
            Register(new CounterSpec { Id = OverloadCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.System, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.External, DisplayName = "过载" });

            // ---- 常驻（Resident：不随时间衰退，换区清；消费型标 External 注明归属）----
            //（坚韧 2026-10-09 迁入 Exception 生效自减——受伤拦减后层数减半，见上区块）
            Register(new CounterSpec { Id = PlusOneCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "+1/+1", StatKind = StatCounterKind.PlusOnePlusOne });
            Register(new CounterSpec { Id = MinusOneCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "-1/-1", StatKind = StatCounterKind.MinusOneMinusOne });
            Register(new CounterSpec { Id = SilenceCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.None, DisplayName = "沉默" });
            Register(new CounterSpec { Id = NullifyCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.None, DisplayName = "失效" });
            // 耐久（2026-09-13 装备系统）：常驻层——使用消耗（EquipRules.LoseDurability），归零销毁
            Register(new CounterSpec { Id = DurabilityCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.External, DisplayName = "耐久" });
            Register(new CounterSpec { Id = PowerUpCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "攻击力增加", StatKind = StatCounterKind.PowerUp });
            Register(new CounterSpec { Id = PowerDownCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "攻击力减少", StatKind = StatCounterKind.PowerDown });
            Register(new CounterSpec { Id = LifeUpCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "生命值增加", StatKind = StatCounterKind.LifeUp });
            Register(new CounterSpec { Id = LifeDownCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "生命值减少", StatKind = StatCounterKind.LifeDown });
            // 费用层定案：层带颜色（将来按色增减各色分量），P1 恒作用于灰色分量——
            // 出牌链唯一口径 GameActions.GetCardCost 在此套层（预检/付费/pending 三处同源）；
            // 进发动区不清（发动区豁免），结算离开发动区与离手时清除。
            Register(new CounterSpec { Id = CostUpCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用增加", StatKind = StatCounterKind.CostUp });
            // 四色费用降低（2026-10-31 P12 充能投放；legacy 恒灰档 CostDown 已于 2026-11-02 删除）：
            // Positive/Resident/换区清，StatKind 共用 CostDown——_costModifier 只是历史聚合读数，主路径读各色计数器
            Register(new CounterSpec { Id = CostDownGrayCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用降低（灰）", StatKind = StatCounterKind.CostDown });
            Register(new CounterSpec { Id = CostDownRedCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用降低（红）", StatKind = StatCounterKind.CostDown });
            Register(new CounterSpec { Id = CostDownBlueCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用降低（蓝）", StatKind = StatCounterKind.CostDown });
            Register(new CounterSpec { Id = CostDownGreenCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用降低（绿）", StatKind = StatCounterKind.CostDown });
            // 四色费用增加（2026-10-31 通用费用增减四色化）：同 CostUp 档位（Negative/Resident/换区清），
            // StatKind 共用 CostUp——_costModifier 只是历史聚合读数，主路径读各色计数器（对称四色减口径）
            Register(new CounterSpec { Id = CostUpGrayCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用增加（灰）", StatKind = StatCounterKind.CostUp });
            Register(new CounterSpec { Id = CostUpRedCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用增加（红）", StatKind = StatCounterKind.CostUp });
            Register(new CounterSpec { Id = CostUpBlueCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用增加（蓝）", StatKind = StatCounterKind.CostUp });
            Register(new CounterSpec { Id = CostUpGreenCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Strength, TickPolicy = CounterTickPolicy.None, DisplayName = "费用增加（绿）", StatKind = StatCounterKind.CostUp });
            // 技能发动计数（2026-09-22）：常驻（随技能卡存续；换技能卡=新卡归零）
            Register(new CounterSpec { Id = SkillUseCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Reading, TickPolicy = CounterTickPolicy.None, DisplayName = "技能发动计数" });
            // 展示：负面（信息暴露/使用限制挂点）；换区清（离开当前区域即失效）
            Register(new CounterSpec { Id = ExposedCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.None, DisplayName = "展示" });
            // 变形（2026-10-13 临摹定案）：中性状态标记（极性0）——层恒 1，Resident 换区清；
            // 解除（换区/净化）即还原原形态（钩子在 ClearCounters）；解减益不清中性
            Register(new CounterSpec { Id = MorphStateCounter, Polarity = CounterPolarity.Neutral, Class = CounterClass.Resident, LayerRole = CounterLayerRole.Display, TickPolicy = CounterTickPolicy.None, DisplayName = "变形" });

            // ---- 自然衰退（Decay：层=剩余回合，持有者回合末 −1 归零消失，**换区清**——战场减益不跟卡走）----
            // 冻结：持有期间无法重置（BlocksUntap）；层=持续回合（叠加=延长，2026-10-08 层即持续定案）
            Register(new CounterSpec { Id = KeywordRules.FreezeCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, BlocksUntap = true, DisplayName = "冻结" });
            // 突袭紊乱（长档已并入：同一机制不同量——层=回合数，教学长档 15 层即 15 回合）
            Register(new CounterSpec { Id = KeywordRules.RushSicknessCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, DisplayName = "突袭紊乱" });
            // 沉睡：持有期间无法重置+效果无效；层=持续回合，倒数在回合末（2026-10-08 从回合开始挪回合末——
            // 层归零后下回合开始自然恢复重置）
            Register(new CounterSpec { Id = KeywordRules.SleepCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, BlocksUntap = true, DisplayName = "沉睡" });
            //（易损 2026-10-09 迁入 Exception 生效自减——受伤放大后层数全部移除，见上区块）
            // 锁定：层=剩余回合，手牌区同样倒数（锁定原子只锁手牌——被锁卡无法打出故不换区，与换区清无冲突）
            Register(new CounterSpec { Id = LockCounter, Polarity = CounterPolarity.Negative, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, DisplayName = "锁定" });
            // 保护三档（2026-10-30 指示物化）：层=持续到自己第 N 个回合结束；Entity 级（角色可持有——
            // ③块倒数域随之通用化到 Entity；现有 Decay 指示物从不挂角色，扩域零行为变化）
            Register(new CounterSpec { Id = HalveShieldCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, DisplayName = "减半护盾" });
            Register(new CounterSpec { Id = NullShieldCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, DisplayName = "全免护盾" });
            Register(new CounterSpec { Id = LifeFloorCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.Decay, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.TurnEndTickDown, DisplayName = "生命锁" });
            //（无实体 SpellbanCounter 注册已删——2026-12-03 关键词化回归巨构，见常量区墓碑注释）

            // ---- 系统（System：引擎主干投放/消耗，不给玩家用；换区清——引擎重挂/重计兜底）----
            Register(new CounterSpec { Id = CountdownCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.System, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.External, DisplayName = "倒计时" });
            // 死亡计数（2026-11-20 原子属性化）：手牌累计层——无满值（2026-11-24 取消），进战场冻结
            //（手牌→战场保留），离场清零；{value} 原子增幅消费
            Register(new CounterSpec { Id = DeathTollCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.System, LayerRole = CounterLayerRole.Clock, TickPolicy = CounterTickPolicy.External, DisplayName = "死亡计数" });
            // 触发计数（2026-11-10 时机系数规格 §4）：结界被动触发累计层，Reading=全 UI 隐藏
            //（不入可见面）、换区清、随卡快照进网络同步——见 DurabilityTriggerCounter 头注
            Register(new CounterSpec { Id = DurabilityTriggerCounter, Polarity = CounterPolarity.Positive, Class = CounterClass.System, LayerRole = CounterLayerRole.Reading, TickPolicy = CounterTickPolicy.External, DisplayName = "触发计数" });

            // ---- 剧毒指示物已退役（2026-10-08 转关键词 Venom：消灭受到其战斗伤害的生物，
            //     施加口 GrantVenom/落定点 KeywordRules.ApplyDamage 尾部）----
        }

        /// <summary>登记指示物规格（新指示物=新登记，OCP）。</summary>
        public static void Register(CounterSpec spec)
        {
            if (spec == null || string.IsNullOrEmpty(spec.Id)) return;
            _registry[spec.Id] = spec;
        }

        // ==================== 耐久公共路径（2026-10-02 结界实装定案） ====================

        /// <summary>是否耐久经济体（2026-10-10 三类卡=发数经济定案）：结界（战场或技能栏）的
        /// 一切发动以耐久为次数池——主动已禁（2026-10-15 起结界不发动主动）；场上非光环被动触发
        /// =每次扣 <see cref="AutoEffectDurabilityCost"/>（表值，默认 1）；
        /// 生物维持横置经济（KeywordRules.ShouldTap），法术一次性（施放即发动）。
        /// 归零语义分域：战场=销毁入墓（本方法）、技能栏=休眠待回充（HeroSkillSystem.RechargeSkill）。</summary>
        public static bool UsesDurabilityEconomy(Card card)
            => card is IHasSupertype st && st.Supertype == Cardtype.Enchantment;

        /// <summary>
        /// 耐久消耗公共路径：结界与装备一套耐久语义（-N 层并播报；归零 → 直送墓 +
        /// CardDestroyEvent(Smashed)——「无生命直毁」惯例，不经死亡决策表）。
        /// 原实现自 EquipRules.LoseDurability 迁入（装备侧调用点转发至此）。
        /// 无耐久层（cur ≤ 0，如持续型装备）不消耗。
        /// 归零分域（2026-10-10 技能耐久池定案）：技能栏（FieldZone）归零**不销毁**——地板 0 休眠，
        /// 回合开始 +1 回充（封顶初始耐久）；销毁语义只属战场无生命单位。
        /// </summary>
        public static void LoseDurability(CardCore.GameCore core, Card durable, int amount, string reason)
        {
            if (core?.ZoneManager == null || durable == null || amount <= 0) return;
            int cur = durable.GetCounterCount(DurabilityCounter);
            if (cur <= 0) return;

            durable.AddCounters(DurabilityCounter, -Math.Min(amount, cur));
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = durable,
                Keyword = DurabilityCounter,
                Detail = $"耐久 -{amount}（{reason}；剩余 {Math.Max(0, cur - amount)}）",
            });

            if (durable.GetCounterCount(DurabilityCounter) <= 0)
            {
                if (durable.GetZone() == Zone.FieldZone)
                {
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = durable,
                        Keyword = DurabilityCounter,
                        Detail = "耐久归零——技能休眠（不销毁，回合开始回充 +1）",
                    });
                    return;
                }
                var owner = durable.GetOwner() ?? durable.GetController();
                // 事件序定案（2026-10-20 用户：先死亡后移墓）：摧毁事件先发（此刻卡仍在场），
                // 移区随后发离场——旧序（先移后发）日志离场先于死亡。
                EventManager.Instance.Publish(new CardDestroyEvent
                {
                    DestroyedCard = durable,
                    Reason = DestroyReason.Smashed, // 耐久耗尽=摧毁口径（无生命直毁）
                    FromZone = durable.GetZone(), // 2026-11-04 日志口径：移区前定格（战报延迟渲染）
                });
                if (owner != null)
                {
                    var from = durable.GetZone();
                    if (from != Zone.Graveyard)
                        core.ZoneManager.MoveCard(durable, owner, from, Zone.Graveyard);
                }
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = durable,
                    Keyword = DurabilityCounter,
                    Detail = "耐久归零——销毁入墓",
                });
            }
        }

        /// <summary>查规格；未登记保守视为 正面/常驻（换区清——与既有行为一致）。</summary>
        public static CounterSpec Find(string id)
            => _registry.TryGetValue(id, out var spec) ? spec
               : new CounterSpec { Id = id, Polarity = CounterPolarity.Positive, DisplayName = id };

        /// <summary>
        /// 结界自动效果发动的耐久成本**单口**（2026-11-14 档位制定案「结界用耐久买次数」；
        /// 2026-11-20 简化为一个固定整数）：每次触发扣 <see cref="AutoEffectDurabilityCost"/> 点耐久
        /// （表值 ValueSystemConfig GameRules.AutoEffectDurabilityCost，默认 1——时机系数 f 只保留在
        /// **生物挂载价**（原价×f）与展示侧，不进耐久）。
        /// 覆盖普通被动触发（StackEngine 入栈口）与引擎奖励直发（BranchEngines.FireRewards）。
        /// 一回合多次（Multi）档：结界用耐久买次数（D 点耐久 = 再触发 ⌊D/成本⌋ 次）；
        /// 生物宿主 2026-12-03 起也可挂该档，但自动效果触发批末横置——横置期间不再触发
        ///（重置后可续发，不是每回合 1 次）。
        /// 生物宿主不扣（频率已在挂载价 ×f 里付），受伤扣耐久 1:1 不经本口。
        /// 旧「每 3 次触发扣整份入场耐久 D」「每次 −f 浮点累计」「固定每次 −1」三版均已退役
        /// （−1 自 2026-11-20 起改为表值，默认 1）。
        /// </summary>
        public static void ConsumeTriggerDurability(CardCore.GameCore core, Card enchant, string reason)
        {
            if (core?.ZoneManager == null || enchant == null) return;
            if (enchant is CardWrapper w && (w.GetData() == null || w.GetData().Durability <= 0)) return; // 非耐久体不扣
            LoseDurability(core, enchant, AutoEffectDurabilityCost, reason);
        }

        /// <summary>结界自动效果每次触发的固定耐久成本（2026-11-20 定案）：读 ValueSystemConfig
        /// GameRules.AutoEffectDurabilityCost（默认 1；≤0 兜底 1——耐久扣减必须有正量）。
        /// **单一数值口**：不随时机档位/宿主/一回合触发次数变化；被动触发与引擎奖励都经
        /// <see cref="ConsumeTriggerDurability"/> 同口消费；受伤扣耐久（伤害 1:1）不走本值。
        /// 消费方含 UI 文案（合成器时机说明）——改表即同步显示。</summary>
        public static int AutoEffectDurabilityCost
            => Math.Max(1, ValueSystemConfigManager.Instance.GetOrCreateConfig().GameRulesConfig.AutoEffectDurabilityCost);

        /// <summary>主动效果发动代价预检（2026-12-03 用户确认「结界仍禁主动」）：
        /// 结界=拒发；生物/技能区法术=未横置。返回 false 时 reason 为可读原因。</summary>
        public static bool CanPayActivationCost(Card source, out string reason)
        {
            reason = null;
            if (source == null) { reason = "内部错误：无发动源"; return false; }
            if (UsesDurabilityEconomy(source))
            { reason = "结界不能主动发动效果（只挂自动/光环）"; return false; }
            if (source.IsTapped()) { reason = "该卡已横置（本回合已发动过）"; return false; }
            return true;
        }

        /// <summary>支付主动效果发动代价（2026-12-03）：生物/技能区法术横置；结界已在预检拒绝。</summary>
        public static void PayActivationCost(CardCore.GameCore core, Card source)
        {
            if (source == null) return;
            if (UsesDurabilityEconomy(source)) return; // 防御：结界禁主动，不应到达
            if (KeywordRules.ShouldTap(source)) source.Tap();
        }

        /// <summary>加层口统一层数解析（2026-10-31 晚定案）：系统指示物（Class=System，
        /// 引擎主干内部驱动，如倒计时）恒 1 层不叠加；其余指示物一次发动按 value 给层
        ///（≤0 或未填兜底 1 层——叠加为默认行为，表文案已回 {value}层口径）。</summary>
        public static int ResolveLayers(string counterId, int value)
            => Find(counterId).Class == CounterClass.System ? 1 : Math.Max(1, value);

        public static bool IsNegative(string id) => Find(id).Polarity == CounterPolarity.Negative;

        // ==================== 四色费用降低工具口（2026-10-31 P12 充能定案） ====================

        /// <summary>颜色 → 对应费用降低指示物 id（灰/红/蓝/绿四色；Any 与越界返回 null——
        /// 万能货币不是颜色，不可充能/不可减费）。</summary>
        public static string CostDownCounterFor(ManaType color)
        {
            switch (color)
            {
                case ManaType.Gray: return CostDownGrayCounter;
                case ManaType.Red: return CostDownRedCounter;
                case ManaType.Blue: return CostDownBlueCounter;
                case ManaType.Green: return CostDownGreenCounter;
                default: return null;
            }
        }

        /// <summary>是否四色费用降低指示物（legacy 恒灰档 CostDown 已删——2026-11-02）。</summary>
        public static bool IsCostDownCounter(string id)
            => id == CostDownGrayCounter || id == CostDownRedCounter
            || id == CostDownBlueCounter || id == CostDownGreenCounter;

        /// <summary>四色费用降低指示物 → 颜色；非本族返回 null。</summary>
        public static ManaType? CostDownColorOf(string id)
        {
            if (id == CostDownGrayCounter) return ManaType.Gray;
            if (id == CostDownRedCounter) return ManaType.Red;
            if (id == CostDownBlueCounter) return ManaType.Blue;
            if (id == CostDownGreenCounter) return ManaType.Green;
            return null;
        }

        // ==================== 属性指示物（加时回写 / 清时反写） ====================

        /// <summary>
        /// 附加属性指示物并即时回写字段。攻/血为单向粒度（计数恒正、方向由类别承载——
        /// 正值走增加类、负值走减少类由调用方路由）；费用保持带符号净量。
        /// 加时即写、清除（换区/净化）时反向回写——数值=字段+指示物，战斗直读字段的路径零改动。
        /// source = 施加方（指示物来源定案）：随计数登记，削减类归零标死时作为死亡来源归因。
        /// </summary>
        public static void AddStatCounter(Card card, string id, int amount, Entity source = null,
            ManaType? effectTint = null)
        {
            if (card == null || amount == 0) return;
            var spec = Find(id);
            if (spec.StatKind == StatCounterKind.None) return;
            // 实际增量单源（2026-10-31）：计数层（铭刻 +1/绝缘体无效）、统计回写、事件三层
            // 同读 AddCounters 返回值——无效添加层不落、统计不回写、事件报 0 不出战报行，
            // 保持「数值=字段+指示物」不漂移。
            int actual = card.AddCounters(id, amount, source);
            if (actual == 0) return;
            // 回写前后属性定格（2026-11-04 战报定案）：指示物行只说「获得 N 层攻击力增加」
            // 不说变化后属性——战报延迟渲染不能现查，回写前旧值在此捕获。
            int oldPower = card.GetPower();
            int oldLife = card.GetLife();
            ApplyStatDelta(card, spec.StatKind, actual, source);
            string afterNote = null;
            switch (spec.StatKind)
            {
                case StatCounterKind.PowerUp:
                case StatCounterKind.PowerDown:
                    afterNote = $"攻击 {oldPower}→{card.GetPower()}";
                    break;
                case StatCounterKind.LifeUp:
                case StatCounterKind.LifeDown:
                    afterNote = $"生命 {oldLife}→{card.GetLife()}";
                    break;
                case StatCounterKind.PlusOnePlusOne:
                case StatCounterKind.MinusOneMinusOne:
                    afterNote = $"攻击 {oldPower}→{card.GetPower()}、生命 {oldLife}→{card.GetLife()}";
                    break;
            }
            EventManager.Instance.Publish(new CounterChangedEvent
            {
                Target = card,
                CounterType = id,
                Amount = actual,
                Source = source,
                // 赋予粒子（2026-11-01）：属性族 handler 传原子行基准主色；非赋予调用方（设置轨直写等）
                // 恒 null——表现层以非 null 识别「这是一次赋予」
                EffectTint = effectTint,
                AfterNote = afterNote,
            });
        }

        /// <summary>属性增量回写（每层效果固定 ±1；n=层数恒正。削减类归零标死，送墓交 SBA——来源=施加方）。
        /// internal（2026-09-09 三轨制）：设置轨（魔法卡=永久直改）复用此直写实现——不挂计数层。</summary>
        internal static void ApplyStatDelta(Card card, StatCounterKind kind, int n, Entity source = null)
        {
            switch (kind)
            {
                case StatCounterKind.PowerUp:
                    card._power += n;
                    break;
                case StatCounterKind.PowerDown:
                    card._power -= n;
                    break;
                case StatCounterKind.LifeUp:
                    card._maxLife += n;
                    card._life += n;
                    break;
                case StatCounterKind.LifeDown:
                    card._maxLife -= n;
                    if (card._maxLife < 0) card._maxLife = 0;
                    if (card._life > card._maxLife) card._life = card._maxLife;
                    if (card._life + GameBoard.LinkAuraSystem.GetLifeBonus(card) <= 0) // 有效生命归零（含光环）
                    {
                        // 削减归零标死（送墓交 SBA）——死亡来源=减益施加方（指示物来源定案）
                        card._pendingDeathSource = source;
                        card.IsAlive = false;
                    }
                    break;
                case StatCounterKind.CostUp:
                    card._costModifier += n;
                    break;
                case StatCounterKind.CostDown:
                    card._costModifier -= n;
                    break;
                case StatCounterKind.PlusOnePlusOne:
                    card._power += n;
                    card._maxLife += n;
                    card._life += n;
                    break;
                case StatCounterKind.MinusOneMinusOne:
                    card._power -= n;
                    card._maxLife -= n;
                    if (card._maxLife < 0) card._maxLife = 0;
                    if (card._life > card._maxLife) card._life = card._maxLife;
                    if (card._life + GameBoard.LinkAuraSystem.GetLifeBonus(card) <= 0) // 有效生命归零（含光环）
                    {
                        card._pendingDeathSource = source; // 同 LifeDown：减益施加方归因
                        card.IsAlive = false;
                    }
                    break;
            }
        }

        /// <summary>按当前计数反向回写属性指示物（不清计数——按规格 StatKind 驱动）。</summary>
        private static void RevertStat(Card card, string id, StatCounterKind kind)
        {
            int n = card.GetCounterCount(id);
            if (n == 0) return;
            switch (kind)
            {
                case StatCounterKind.PowerUp:
                    card._power -= n;
                    break;
                case StatCounterKind.PowerDown:
                    card._power += n;
                    break;
                case StatCounterKind.LifeUp:
                    card._maxLife -= n;
                    if (card._life > card._maxLife) card._life = card._maxLife;
                    break;
                case StatCounterKind.LifeDown:
                    card._maxLife += n;
                    break;
                case StatCounterKind.CostUp:
                    card._costModifier -= n;
                    break;
                case StatCounterKind.CostDown:
                    card._costModifier += n;
                    break;
                case StatCounterKind.PlusOnePlusOne:
                    card._power -= n;
                    card._maxLife -= n;
                    if (card._life > card._maxLife) card._life = card._maxLife;
                    break;
                case StatCounterKind.MinusOneMinusOne:
                    card._power += n;
                    card._maxLife += n;
                    break;
            }
        }

        // ==================== 清除口（四口定案：换区 / 净化 / 解减益 / 衰退自然归零） ====================

        /// <summary>
        /// 换区清除（ZoneContainer.Move 调用；发动区豁免由调用方保证）：清**非 Exception** 类
        ///（Resident 常驻 / Decay 衰减 / System 倒计时——属性层先反向回写；战场减益不跟卡走）；
        /// **Exception 生效自减不清**（护甲/圣盾/复生/潜行/毒素/坚韧/易损/角色攻击/诅咒/祝福跨区存活
        /// ——诅咒活过牌库→手牌正依赖此档；坚韧/易损 2026-10-09 迁入，消耗在伤害管线内——坚韧减半、
        /// 易损 2026-11-09 改全部移除）。
        /// </summary>
        public static void ClearAll(Card card) => ClearCounters(card, purgeAll: false);

        /// <summary>换区清除（2026-11-10 死亡计数改版）：带 from/to 的换区口径——
        /// **手牌→战场**保留死亡计数增幅（DeathTollCounter），其余换区照常清；
        /// 战场→任何区仍清（“从战场离开才清”）。无 from/to 的 ClearAll 用于净化/重置，全清。</summary>
        public static void ClearAll(Card card, Zone from, Zone to)
            => ClearCounters(card, purgeAll: false, from, to);

        /// <summary>
        /// 清除核心（分类驱动）：purgeAll=false 为换区口径（保留 Exception）；
        /// purgeAll=true 为驱散口径（除系统指示物外全清——效果级移除是跨区类的唯一强清口；
        /// 系统指示物不受驱散影响，2026-12-07 起豁免）。
        /// 被清的属性层先反向回写。
        /// </summary>
        private static void ClearCounters(Card card, bool purgeAll, Zone? from = null, Zone? to = null)
        {
            if (card == null || card._counters.Count == 0) return;

            var removed = new List<string>();
            var removedLayers = new List<int>();
            foreach (var kv in card._counters)
            {
                if (kv.Key == OverloadCounter)
                    continue; // 过载=系统冻结（§11.4）：换区/净化/驱散都不清，只由 CardEffectBudget.OnNewTurn 移除
                // 2026-11-10 死亡计数改版：手牌→战场保留计数增幅（从战场离开才清，见 ClearAll 重载）。
                if (!purgeAll && kv.Key == DeathTollCounter
                    && from == Zone.Hand && to == Zone.Battlefield)
                    continue;
                var spec = Find(kv.Key);
                if (!purgeAll && spec.Class == CounterClass.Exception)
                    continue; // 生效自减类跨区存活
                if (purgeAll && spec.Class == CounterClass.System)
                    continue; // 系统指示物不受驱散影响（2026-12-07 实现；口径见类注释「系统指示物」条）：
                              // 按各自定义的衰减方式自行清除。仅驱散口径豁免——换区清（purgeAll=false）照常清 System。
                RevertStat(card, kv.Key, spec.StatKind);
                removed.Add(kv.Key);
                removedLayers.Add(kv.Value);
            }

            if (removed.Count == 0) return;

            // 变形指示物解除（2026-10-13 临摹定案）：还原原形态（纯回滚不刷新）——
            // ClearAll（换区）/PurgeAll（净化）两口统一在此驱动；先还原再发计数事件
            if (removed.Contains(MorphStateCounter))
                MorphSystem.RestoreIfMorphed(card);

            // 净化逐类播报（2026-11-13 A1）：purgeAll=净化口径逐类发 CounterChangedEvent（Amount=负层数）
            //——此前只发 "*"（渲染空行），一次清空多个数值零播报（G1）；换区清（purgeAll=false）不发
            //（离场行已表达，3.5 豁免规则 2）。"*" 仍发——HUD 复位靠它。
            if (purgeAll)
                for (int i = 0; i < removed.Count; i++)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = card,
                        CounterType = removed[i],
                        Amount = -Math.Abs(removedLayers[i]),
                        Source = null,
                        AfterNote = "净化",
                    });

            foreach (var id in removed)
            {
                card._counters.Remove(id);
            }
            EventManager.Instance.Publish(new CounterChangedEvent
            {
                Target = card,
                CounterType = "*",
                Amount = 0,
                Source = null,
            });
        }

        /// <summary>
        /// 驱散口径（原子 Purify；历史注释称「净化」）：卡=清除全部非系统指示物（属性先反向回写，含 Decay 与
        /// Exception；系统指示物不受驱散影响——用户 2026-12-13 定案，2026-12-07 起实现。效果级移除是跨区类的
        /// 唯一强清口，这正是统一指示物的交互点）；角色=无属性回写直接全清（不分系统类——当前无落在角色上的
        /// 系统指示物，Purify 表行域=生物）。与清空关键词配套，由 PurifyHandler 调用。
        /// </summary>
        public static void PurgeAll(Entity entity)
        {
            if (entity is Card card) ClearCounters(card, purgeAll: true);
            else if (entity != null)
            {
                // Player：无属性回写，直接清计数（毒素/护甲可指向玩家）；
                // 净化逐类播报（2026-11-13 A1，与 Card 口径一致）——"*" 仍发供 HUD 复位。
                foreach (var kv in entity._counters)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = entity,
                        CounterType = kv.Key,
                        Amount = -Math.Abs(kv.Value),
                        Source = null,
                        AfterNote = "净化",
                    });
                entity._counters.Clear();
                EventManager.Instance.Publish(new CounterChangedEvent
                {
                    Target = entity,
                    CounterType = "*",
                    Amount = 0,
                    Source = null,
                });
            }
        }

        /// <summary>
        /// 烧除角色攻击弹药（2026-10-07 角色参战定案，例外类）：角色攻击或反击结算后调用——
        /// 全量移除角色攻击指示物（攻击与反击共用同一份弹药，烧完即止，弹药即闸门）。
        /// 读数为 0 时无操作（无弹药不反击、不烧）。
        /// </summary>
        public static void RemoveHeroAttackAmmo(Player player)
        {
            if (player == null) return;
            int amount = player.GetCounterCount(HeroAttackCounter);
            if (amount <= 0) return;
            player.RemoveCounters(HeroAttackCounter, amount);
            EventManager.Instance.Publish(new CounterChangedEvent
            {
                Target = player,
                CounterType = HeroAttackCounter,
                Amount = -amount,
                Source = null,
            });
        }

        // ==================== 回合结束处理 ====================

        /// <summary>
        /// 回合结束处理（由 GameCore.OnTurnEnd 调用）。①②②b③ 只结算**持有者侧**（回合方玩家+战场+手牌卡；
        /// 对手实体上的指示物等对手自己回合末）；②c 例外——结算**非回合方**（otherPlayer）实体：
        /// ① 毒素例外例程（每回合末受到=层数的伤害，随后层数减半 floor）；
        /// ② 临时指示物例程（2026-10-10 回响临时指示物化；2026-10-12 生效自减改稿）：全区域扫描——
        ///    不在战场的挂标卡从游戏中移除（消失，不进墓）；**在战场不生效也不倒数**（层保留——
        ///    旧场上衰退/转正路径退役）；
        /// ②b 回合末整清族（2026-12-03 随临时护甲新增）：TickPolicy=TurnEndRemove 的指示物
        ///    持有者回合结束**全部移除**（不逐层倒数；临时护甲 2026-12-04 已迁 ②c，当前无登记成员）；
        /// ②c 对手回合末整清族（2026-12-04 用户定案）：TickPolicy=OpponentTurnEndRemove 的指示物
        ///    在**对手**回合结束时从非回合方实体上全部移除，持有者自己回合末不动（临时护甲）；
        ///    otherPlayer 为 null（两参调用）时本块跳过；
        /// ③ 衰退族逐层倒数（Class=Decay：层=剩余回合，持有者回合末 −1，归零解除——冻结/紊乱/
        ///    沉睡/锁定（易损 2026-10-09 迁生效自减档，已退出倒数））。
        /// </summary>
        public static void OnTurnEnd(Player turnPlayer, ZoneManager zoneManager, Player otherPlayer = null)
        {
            if (turnPlayer == null) return;

            // 回合末指示物变化汇总（2026-11-04 用户定案）：三段例程的层变化逐条收集，
            // 末尾一次性 TurnEndCounterSummaryEvent 播出（此前逐项 KeywordAppliedEvent
            // 全在渲染白名单外=战报零播报）。
            var turnEndParts = new List<string>();

            // ── ① 毒素例外例程（持有者侧） ──
            foreach (var entity in AllEntities(turnPlayer, zoneManager))
            {
                ProcessToxinException(entity, turnEndParts);
            }

            // ── ② 临时指示物例程（2026-10-10 回响临时指示物化；2026-10-12 生效自减改稿）：
            //    持有者全区域扫描——不在战场的挂标卡从游戏中移除（消失，不进墓、不触发死亡）；
            //    在战场的**不生效也不倒数**（生效自减形状——层保留，旧「衰退−1 层转正」退役；
            //    不走 ③通用倒数——TempCounter 登记 External，避免双扣） ──
            foreach (var card in AllZoneCards(turnPlayer, zoneManager))
            {
                if (card.GetCounterCount(TempCounter) <= 0) continue;
                if (card.GetZone() == Zone.Battlefield) continue;
                var owner = card.GetOwner() ?? card.GetController();
                var from = card.GetZone();
                if (owner != null) zoneManager?.GetZoneContainer(owner)?.Remove(card, from);
                else card._zone = Zone.None;
                EventManager.Instance.Publish(new CardMoveEvent
                {
                    MovedCard = card,
                    From = from,
                    To = Zone.None,
                    Controller = owner,
                });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = card,
                    Keyword = TempCounter,
                    Detail = "临时到期——不在战场，从游戏中移除",
                });
                turnEndParts.Add($"{EffectText.Name(card)} 临时到期——移出游戏");
            }

            // ── ②b 回合末整清族（2026-12-03 随临时护甲新增）：TickPolicy=TurnEndRemove——
            //    持有者回合结束全部移除。临时护甲 2026-12-04 已迁 ②c（OpponentTurnEndRemove），
            //    本族当前无登记成员（removeIds 为空即空转），档位保留。
            //    Entity 级持有者侧结算域（AllEntities 含回合玩家——角色与战场单位都清）；
            //    不走 ③通用倒数（整清 ≠ 逐层减半），TempCounter 登记 External 避免双扣同理 ──
            var removeIds = _registry.Values
                .Where(s => s.TickPolicy == CounterTickPolicy.TurnEndRemove)
                .Select(s => (s.Id, s.DisplayName))
                .ToList();
            foreach (var entity in AllEntities(turnPlayer, zoneManager))
            {
                foreach (var (id, displayName) in removeIds)
                    RemoveCounterAtTurnEnd(entity, id, displayName, turnEndParts);
            }

            // ── ②c 对手回合末整清族（2026-12-04 用户定案）：TickPolicy=OpponentTurnEndRemove——
            //    在**对手**回合结束时清除（持有者自己的回合末不动）：临时护甲 = 生效消耗（伤害管线
            //    −absorbed）+ 对手回合末解除，双移除。结算域 = 非回合方玩家（otherPlayer）实体 ──
            var oppRemoveIds = _registry.Values
                .Where(s => s.TickPolicy == CounterTickPolicy.OpponentTurnEndRemove)
                .Select(s => (s.Id, s.DisplayName))
                .ToList();
            if (otherPlayer != null && oppRemoveIds.Count > 0)
            {
                foreach (var entity in AllEntities(otherPlayer, zoneManager))
                {
                    foreach (var (id, displayName) in oppRemoveIds)
                        RemoveCounterAtTurnEnd(entity, id, displayName, turnEndParts, "对手回合结束");
                }
            }

            // ── ③ 衰退族逐层倒数（spec 驱动）：TickPolicy=TurnEndTickDown（=Decay 类），
            //    层=剩余回合，持有者回合结束 −1，归零解除（新同类指示物=登记即用）。
            //    2026-10-30 倒数域通用化到 Entity（保护三档可挂角色；现有 Decay 指示物不挂角色，
            //    AllEntities 本就含回合玩家——扩域零行为变化） ──
            var tickDownIds = _registry.Values
                .Where(s => s.TickPolicy == CounterTickPolicy.TurnEndTickDown)
                .Select(s => (s.Id, s.DisplayName))
                .ToList();
            foreach (var entity in AllEntities(turnPlayer, zoneManager))
            {
                foreach (var (id, displayName) in tickDownIds)
                    TickLayeredCounter(entity, id, displayName, turnEndParts);
            }

            // ── 汇总播报（空表不出行——渲染层同判） ──
            if (turnEndParts.Count > 0)
                EventManager.Instance.Publish(new TurnEndCounterSummaryEvent
                {
                    TurnPlayer = turnPlayer,
                    Parts = turnEndParts,
                });
        }

        /// <summary>
        /// 毒素例外例程（2026-10-08 定案：无持续时间、只有层数）——持有者每回合结束受到
        /// 等于层数的伤害（null 来源——毒素自身不是伤害来源实体，吸血/系命无从触发），
        /// 随后层数减半（向下取整：1 层余 0、3 层余 1）。伤害过程中的叠层不影响
        /// 本次基数（先快照再结算）。
        /// </summary>
        private static void ProcessToxinException(Entity entity, List<string> turnEndParts = null)
        {
            // 效果口径读数（2026-10-31 绝缘体裁定）：毒素层对绝缘体单位不生效——不造伤、
            // 不减半（未生效），账面层保留（「不拦指示物添加」）
            int layers = entity.GetEffectiveCounterCount(ToxinCounter);
            if (layers <= 0 || !entity.IsAlive) return;
            KeywordRules.ApplyDamage(null, entity, layers, false);
            int halved = layers / 2; // 向下取整（0.5 → 0）
            entity.AddCounters(ToxinCounter, -(layers - halved));
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = entity,
                Keyword = ToxinCounter,
                Detail = $"毒素发作（{layers} 层，受到 {layers} 点伤害，余 {halved} 层）",
            });
            // 层变化入回合末汇总（2026-11-04）：伤害本身由生命行呈现，这里只记层数
            turnEndParts?.Add($"{EffectText.Name(entity)} 毒素 {layers}→{halved}");
        }

        /// <summary>回合末整清指示物通用移除（②b：TickPolicy=TurnEndRemove——持有者回合结束全部移除并播报；
        /// ②c：TickPolicy=OpponentTurnEndRemove——对手回合结束移除非回合方实体上的层，reason 入播报文案；
        /// 2026-12-03 随临时护甲新增，镜像 TickLayeredCounter 口径；Entity 级——角色/战场单位都清）。</summary>
        private static void RemoveCounterAtTurnEnd(Entity entity, string counterId, string displayName,
            List<string> turnEndParts = null, string reason = "持有者回合结束")
        {
            int layers = entity.GetCounterCount(counterId);
            if (layers <= 0) return;
            entity.AddCounters(counterId, -layers);
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = entity,
                Keyword = counterId,
                Detail = $"{displayName}解除（{reason}，全部移除 {layers} 层）",
            });
            // 层变化入回合末汇总（2026-11-04 口径）：与 TickLayeredCounter 同息——此处才对战报可见
            turnEndParts?.Add($"{EffectText.Name(entity)} {displayName} {layers}→0（{reason}）");
        }

        /// <summary>层=剩余回合计数的衰退指示物通用倒数（持有者回合结束 −1，归零解除并播报；
        /// Entity 级——2026-10-30 保护三档可挂角色，Card 参数随③块扩域通用化）。</summary>
        private static void TickLayeredCounter(Entity entity, string counterId, string displayName,
            List<string> turnEndParts = null)
        {
            int layers = entity.GetCounterCount(counterId);
            if (layers <= 0) return;
            entity.AddCounters(counterId, -1);
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = entity,
                Keyword = counterId,
                Detail = layers - 1 > 0
                    ? $"{displayName}倒数（持有者回合结束，余 {layers - 1} 回合）"
                    : $"{displayName}解除（持有者回合结束，层数归零）",
            });
            // 层变化入回合末汇总（2026-11-04）：与上方 KeywordAppliedEvent 同息（该事件在渲染
            // 白名单外），此处才真正对战报可见
            turnEndParts?.Add(layers - 1 > 0
                ? $"{EffectText.Name(entity)} {displayName} {layers}→{layers - 1}（余 {layers - 1} 回合）"
                : $"{EffectText.Name(entity)} {displayName} {layers}→0（归零解除）");
        }

        /// <summary>临时例程结算域（2026-10-10）：持有者手牌/战场/墓地/牌库/技能栏/除外区快照——
        /// 临时标记（TempCounter）换区不清、须扫全区域，从游戏中移除检查才可及沉墓/洗牌库的卡。
        /// 发动区豁免（回合末不在结算路径）；除外区纳入（2026-10-10 定案：临时移除=从游戏中直接
        /// 消失的独立出去手段、非区域转换——除外区挂标卡同样到期消失）；元素池不扫（表域未含）。
        /// ToList 物化快照：结算中移卡（容器列表变更）会炸惰性遍历。</summary>
        private static IEnumerable<Card> AllZoneCards(Player turnPlayer, ZoneManager zoneManager)
        {
            var snapshot = new List<Card>();
            if (zoneManager == null) return snapshot;
            foreach (var zone in new[] { Zone.Hand, Zone.Battlefield, Zone.Graveyard, Zone.Deck, Zone.FieldZone, Zone.Exile })
            {
                foreach (var card in zoneManager.GetCards(turnPlayer, zone).ToList())
                    if (card != null) snapshot.Add(card);
            }
            return snapshot;
        }

        /// <summary>回合方玩家 + 回合方战场/手牌卡（持有者侧结算域：指示物只在持有者回合末
        /// 发作/倒数——对手侧实体等对手回合末，此域不含对手；手牌区纳入=锁定/沉睡在手牌
        /// 「像在场上一样」倒数）。ToList 物化快照：结算中移卡（容器列表变更）会炸惰性遍历。</summary>
        private static IEnumerable<Entity> AllEntities(Player turnPlayer, ZoneManager zoneManager)
        {
            var snapshot = new List<Entity> { turnPlayer };
            if (zoneManager != null)
            {
                foreach (var card in zoneManager.GetCards(turnPlayer, Zone.Battlefield).ToList())
                    if (card != null) snapshot.Add(card);
                foreach (var card in zoneManager.GetCards(turnPlayer, Zone.Hand).ToList())
                    if (card != null) snapshot.Add(card);
            }
            return snapshot;
        }

        /// <summary>清空目标全部负面指示物（解减益类效果的统一口径；横置状态不在此恢复）。
        /// 系统指示物不清（用户 2026-12-13 定案：系统指示物不受净化与驱散影响，按各自定义的衰减方式自行清除）
        /// ——过载是负面极性 + System 类，只由 CardEffectBudget.OnNewTurn 移除；2026-12-13 前本口会把它一并剥掉。</summary>
        public static void ClearNegative(Card card)
        {
            if (card == null) return;
            var negatives = card._counters
                .Where(kv => kv.Value > 0 && IsNegative(kv.Key)
                             && Find(kv.Key).Class != CounterClass.System)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var id in negatives)
                card.AddCounters(id, -card.GetCounterCount(id));
        }
    }

    /// <summary>
    /// 重置拦截（2026-09-13 定案；2026-10-08 终版改 BlocksUntap 标记驱动）：持有 BlocksUntap
    /// 指示物的卡持有期间**无法重置**。拦而不扣——衰退族倒数统一在 OnTurnEnd
    ///（持有者回合末 −1 层）；层归零后下回合开始 BlocksUntap 自然为 false，走正常重置。
    /// 2026-11-02 冻结回退指示物版：冻结恢复 BlocksUntap（持有期间无法重置）。
    /// 登记于 GameCore.Reset（组合根例外，幂等）——重置循环经 RuleHooks 只认接口；
    /// 新增同类指示物=CounterSpec 勾 BlocksUntap，本规则零改动。
    /// </summary>
    public sealed class SleepFreezeUntapBlockRule : IUntapBlockRule
    {
        public static readonly SleepFreezeUntapBlockRule Instance = new SleepFreezeUntapBlockRule();

        private SleepFreezeUntapBlockRule() { }

        public bool BlocksUntap(Card card)
            => card != null
               // 效果口径读数（2026-10-31 绝缘体裁定）：冻结/沉睡层对绝缘体单位不挡重置
               //（2026-11-09 用户定案：沉睡与失效同为死层——层照常落账并正常倒数，只是零效果；
               // 冻结本就走效果口径，两者经同一口天然一致）
               && card._counters.Any(kv => card.GetEffectiveCounterCount(kv.Key) > 0
                                           && CounterRules.Find(kv.Key).BlocksUntap);

        public void OnUntapBlocked(GameCore core, Card card)
        {
            // 拦而不扣：保持横置；倒数在 CounterRules.OnTurnEnd（持有者回合末）
        }
    }
}
