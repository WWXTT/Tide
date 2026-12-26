using System;
using System.Collections.Generic;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 原子效果类型（英文枚举作为 key）
    /// 实际顺序：代码中先实现一个原子效果，然后在表中记录该效果，填写基准费用和颜色
    /// 表行三分类（EffectTier）：Atom=可编辑参数的原子效果 / Keyword=授关键词 / Counter=附指示物
    /// 位序约定（2026-10-30 墓碑清理收拢定案）：枚举 int 不进任何存储/线格式——原子按 refId
    /// 字符串引用（2026-09-14 彻底引用化），退役成员**直接删除**不留墓碑洞；新成员习惯尾部追加。
    /// </summary>
    public enum AtomicEffectType
    {
        // ============ 伤害与治疗 ============
        DealDamage,
        DealCombatDamage,
        LifeLoss,
        Heal,
        DrainLife,
        // 穿透伤害（PierceDamage）已删（2026-10-31 定案）：「绕过防护」生态位由 LifeDown
        // 生命上限降低（非伤害路径）承担——伤害族不再分穿透档，枚举位随惯例直接移除。

        // ============ 卡牌移动 ============
        DrawCard,
        DiscardCard,
        MillCard,
        ReturnToHand,
        Exile,
        ShuffleIntoDeck,
        SearchDeck,
        BounceToTop,
        BounceToBottom,

        // ============ 状态变更 ============
        Tap,
        Untap,
        ModifyPower,
        ModifyLife,
        SetPower,
        SetLife,
        SetCost,
        Freeze,
        /// <summary>蛰伏（2026-11-18 蓝技能改版，原子行 EnumName=蛰伏）：横置所选己方元素池地牌——
        /// 此体力**不产生元素**（非支付体力）；每张地叠一层蛰伏，自己的下个准备阶段解体力时
        /// 逐层兑现 1 点临时灰元素（AddMana Gray 落临时钱包，本回合可用；2026-12-23 D1 前为彩）。执行=DormancyHandler。</summary>
        Dormancy,
        Purify,
        Weaken,
        Inspire,
        /// <summary>摧毁（无生命直毁——2026-10-09 起可被不灭拦，见 SmashHandler）。</summary>
        Smash,

        // ============ 控制相关 ============
        GainControl,
        /// <summary>效果无效（2026-10-04 两层无效定案，承接旧 NegateActivation 标记实现；**2026-12-23 P3：结算时连锁**——
        /// 只能在结算窗〔对方效果即将结算前〕打出，与发动无效只差入栈时机、后果一致）：
        /// 发动照常、效果不结算——施放=扣费不返还入墓；主动=扣费+体力不恢复体力；触发式=计入发动次数；
        /// 强制桶受管制（效果跳过）。</summary>
        NegateEffect,
        Silence,
        RedirectTarget,
        // 刺探（ScryCards）2026-10-08 并入占卜（LookAtTopCards 实例域锁 {8} 承接对手侧）——
        // handler 与枚举位已删（2026-10-30 枚举收拢）。

        // ============ 保护相关（关键词） ============
        GrantDoubleStrike,
        // 扰魔（GrantCannotBeTargeted）2026-10-13 整体退役（表行/Grant 映射/关键词/滤 token 同批）——
        // 枚举位已随 2026-10-30 枚举收拢删除。
        GrantSpellShield,

        // ============ 特殊效果 ============
        Morph,

        // ============ 反规则效果（规则轴——ModifyGameRule 走规则光环投放；OverrideRestriction 2026-10-31 墓碑清理实删） ============
        ModifyGameRule,

        // ============ 移动补充 ============
        ReturnFromGraveyard, // 墓碑：苏生 2026-12-25 定稿版随墓地区移除删除（handler/表行/注册同批退役）
        /// <summary>回收（2026-12-26 三改·用户定案：从除外区回收**只能回卡组**、费用 3 绿、**只能按 value 取**（value 张；≥99=全部）——
        /// 原「回手牌」语义退役，枚举名 RecoverToHand → RecoverToDeck）。</summary>
        RecoverToDeck,
        LookAtTopCards,

        // ============ 状态补充 ============
        ChangeOwner,
        ModifyCost,

        // ============ 保护补充（关键词） ============
        // 毒刺（GrantPoisonSting）2026-10-15 退役（表行 2026-10-02 先退，改写走分支组合；
        // 毒素指示物由施加原子独立保留）——枚举位已随 2026-10-30 枚举收拢删除。
        GrantLifesteal,
        GrantStealth,
        GrantTaunt,
        GrantDivineShield,
        GrantOverwhelm,
        /// <summary>溅射（2026-11-01 新增，红3；2026-11-09 连锁改版）：战斗结算时，对对手随机单位
        /// 造成溢出的战斗伤害；溅射伤害再次溢出则连锁再溅（结算见 CombatSystem.ResolvePair）。</summary>
        GrantSplash,
        /// <summary>坚韧（2026-10-08 指示物化；同日更名——原 GrantArmor 与护甲 AddArmor 命名倒挂纠正；
        /// 2026-10-09 生效自减改版）：对目标附加 {value} 层坚韧指示物（ToughnessCounter）——
        /// 每次受到的伤害每层 −1，实际拦到即生效，生效后层数减半（floor）。</summary>
        GrantToughness,
        GrantFirstStrike,
        GrantDisarm,
        // 额外元素（AdditionalEnergy）2026-10-11 资源重做退役（凭空产元素违背费用规则；
        // handler 同批已删，接替=GainAnyElement）——枚举位已随 2026-10-30 枚举收拢删除。
        GrantVigilance,
        GrantRegeneration,
        // GrantGrowth（成长）已删（2026-10-08 机制删除 + 全量底层改造不留墓碑）

        // ============ 控制补充 ============
        TakeExtraTurn,
        SkipTurn,

        // ============ 信息族（宣言/预言——有限域押注，产出命中与否） ============
        // 2026-10-30 族改版：枚举名承袭旧槽位、语义以 handler 为准——DeclareHand=强夺
        //（宣言卡名夺对手手牌）、DeclareDeckTop=预言（隐秘类别押注·对手下回合首张
        // 同类卡发动无效）；箭头宣言（DeclareArrow）2026-10-30 退役——表行+handler+枚举位同批删除。
        // 2026-10-31 新增 DeclareDeck=窃取（宣言卡名夺对手牌库）——与强夺同构、源区换牌库。
        DeclareHand,
        DeclareDeck,
        DeclareDeckTop,
        ProphecyNextCard,

        // ============ 关键词补充 + 指示物原子 ============
        GrantReborn,
        GrantIndestructible,
        GrantLifelink,
        AddArmor,
        /// <summary>临时护甲（2026-12-03 新增，绿0.25/层）：为目标添加 {value} 层临时护甲指示物
        ///（KeywordRules.TempArmorCounter）——与护甲同吸收口径（逐点吸收、每层 1 点、先于永久护甲），
        /// 但对手回合结束全部移除（2026-12-04 用户定案——CounterRules.OnTurnEnd ②c 整清，持有者自己
        /// 回合末不动）。Entity 级（角色可持有）。
        /// 后手开局补偿 2026-12-03~12-22 曾用本指示物（10 层），2026-12-23 D2 起改回 +5 永久护甲。
        /// 禁疗令同收（2026-12-03：AddCounters 咽喉
        /// 与护甲同拦正量投放——受影响方加不上）。AddArmor 原子注释同口径。</summary>
        AddTempArmor,
        AddToxin,
        RushSickness,
        AddVulnerable,
        AddPowerUp,
        AddPowerDown,
        AddLifeUp,
        AddLifeDown,
        // AddPlusOne/AddMinusOne（属性增加/减少 ±1/±1 计数层）2026-11-02 退役——用户定案
        //「只能分开加减」：表行（8bc5b925/9864d6df）+handler+枚举位同批删除；攻/血单轴行承接种类。
        // 计数器表示 CounterRules.PlusOne/MinusOneCounter 保留（Weaken/Inspire 留白行引用）。
        // AddCostUp/AddCostDown（通用费用增减指示物）2026-10-31 四色化退役——表行随批换 8 行
        //（AddCostUpGray..Green / AddCostDownGray..Green），枚举位直接删（int 不进存储）。

        // ============ 死亡原子（DeathRules 死因已有，补原子层；牺牲 2026-10-09 转直送非死亡——见 SacrificeHandler） ============
        Sacrifice,
        /// <summary>消灭（2026-10-09 吞噬机制移除改名：表行 EnumName=消灭，EffectType 沿用本位；
        /// 纯消灭无回复——DestroyEffect 死因，见 DevourHandler）。</summary>
        Devour,
        // 湮灭原子（Annihilate）2026-10-13 退役（引擎层 DeathCause.Annihilate 仍活；表行无引用）——
        // 枚举位已随 2026-10-30 枚举收拢删除。

        // ============ 反制原子（使用时点/响应窗口——指向发动区；2026-10-04 两层无效定案） ============
        /// <summary>发动无效（原打落 KnockDown 承接改名，枚举位不变；**2026-12-23 P3：发动时连锁**——普通发动窗打出）：
        /// 无效化**发动**，后果与效果无效一致=**发动方扣费且无效**：施放=扣费照付、入墓；主动=扣费+体力不恢复体力、不结算；
        /// 触发式=不结算；发动次数照记（首效门不退还）。强制桶不受管制（不可标记）。表行「发动无效」。
        /// 旧 2026-12-02「不付费、送墓中止」口径废止。</summary>
        NegateActivation,

        // ============ 衍生物生成（原 PutToBattlefield 枚举位已收编至此） ============
        SummonToken,

        // 采掘（Mine）2026-10-11 资源重做退役（表行 4fd4c954 同批删除，接替者=光合作用→GainAnyElement）——
        // 枚举位已随 2026-10-30 枚举收拢删除（原「资源族」段位）。

        // ============ 妨害族（三轨制同期新增） ============
        /// <summary>无效指示物（蓝3）：目标非主动能力无法发动（拦触发式+光环；换区清除）。</summary>
        AddNullify,

        // ============ 战斗底盘（2026-09-10 攻击/守卫效果化；2026-12-14 生物固有：两项合占 1 点底盘） ============
        /// <summary>攻击：速度0主动效果（2026-09-16；结算期体力支付）。附带以可用状态参战（结算按可用状态，结算完恢复体力）。
        /// 2026-12-14 起生物固有（装载端恒 true）。战斗流程由 CombatSystem 消费，不走常规原子执行。</summary>
        Attack,
        /// <summary>守卫：速度1响应拦截（2026-09-16）——友方被指为攻击目标时体力自身、转移目标；结算按体力（单向受伤）。
        /// 2026-12-14 起生物固有（装载端恒 true）。</summary>
        Guard,

        // ============ 状态原子（2026-09-11 沉睡改造） ============
        /// <summary>沉睡（绿1 中性）：赋予目标沉睡指示物——沉睡期间无法重置、效果无效
        ///（本原子 Value 未显式兜底 1 层）。
        /// 效果/指示物分离定案：效果=赋予指示物，指示物本身承载持续规则。</summary>
        Sleep,
        // 微缩/放大（GrantMiniature/GrantMagnify）2026-10-10 照抄炉石机制退役：表行/Specs/
        // TempCopyRules.OnCardPlayed/宿主校验同批移除；回响仍走 EchoCopy（临时卡机制保留）。
        /// <summary>回响（2026-10-07 关键词→普通效果改版，蓝1；2026-10-22 改版：复制源=所选目标卡——
        /// 双方战场选一，不再恒以自己为目标）：将所选卡的临时复制加入手牌——完全复制
        ///（属性/费用/效果不变），复制带效果栏（连锁天然保留），回合结束移除兜底。
        /// 时点=结算期（旧宣言时点关键词形态退役——发动无效=无复制；无候选/空过=无复制）。</summary>
        EchoCopy,
        /// <summary>发现（2026-09-11，蓝2）：从牌库中随机展示 {value} 张牌（默认 3），从中选一张加入手牌。
        /// 炉石发现池=全收藏，本项目卡池难以估计——收窄为牌库内。未选中的牌留在牌库原位。
        /// 结算期选择走 TargetSelectionService（AI/无头自动选首张）。</summary>
        DiscoverCard,
        /// <summary>守护（2026-11-05 简化定案；表行 MountKinds=关键词,不可作为连接光环）：
        /// 固定保护己方角色——角色受到的伤害改写为自己受到等量伤害（改写在 KeywordRules.ApplyDamage
        /// 咽喉，单跳不链式 guardRerouted）。无弹选/配对表：关键词在场即生效（GuardianRules 实时
        /// 查询），无限次直到守护者死亡/离场——墓地复活即恢复保护；单位受伤不改写。</summary>
        GrantGuardian,
        // 战斗法师（GrantBattleMage，原舍身）2026-11-01 退役注释：表行 c3112c0b（关键词表）已删，
        // 授予映射（GrantKeywordHandlers.Specs）/关键词常量（KeywordRules.BattleMage）/ApplyDamage
        // 散射改写/战报播报（MatchLogRenderer）同批注释——无存量卡引用，恢复=全处去注释+表行回补。
        // 原文（2026-10-30 改版——弹选转投退役，改随机散射；表行 MountKinds=关键词,不可作为连接光环）：
        // 自己造成的战斗伤害改写为对随机目标（对方存活单位+对方角色，逐发独立抽取——GameRng 种子流）
        // 造成 1 点**效果伤害**，重复发动次数=自身攻击力（GetPower 含光环成分）。非战斗路径：无实体钳 1
        //（单发本就 1 点=无感，原禁魔石清零口已随 2026-10-31 改版退役）/
        // 走易损与防护层/不触发战斗反击链/不递归改写；原目标免受。改写在 KeywordRules.ApplyDamage 咽喉
        //（防护层后落血前——完全挡住不触发，有剩余才散射）；持有者被「失效」（原缄默）压制时不改写（战斗伤害照常）。
        // 无状态关键词——无配对表/无入场钩子（原 MartyrdomRules 整套随改版退役）。
        // GrantBattleMage,
        // 固有全域原子（SweepDamage/SweepHeal）已随 2026-10-05 墓碑清理实删——
        // 全域语义由组合期 TargetKinds+全取档表达（2026-09-21 退役定案，此番连墓碑一并清除）。
        // 摒弃（Abandon）2026-10-09 并入牺牲退役；冰晶（GrantIceCrystal）/梦魇（GrantNightmare）
        // 分别 2026-10-15/13 印刷关键词路径退役——三者枚举位已随 2026-10-30 枚举收拢删除。
        /// <summary>巨构（原无实体；沿革：禁魔石→2026-10-31 关键词化→2026-11-02 指示物化→
        /// 2026-12-03 回归关键词，表行 6c38edaa ID 冻结随迁关键词表、运行时 id 仍 Spellban）：
        /// 为目标赋予巨构关键词（关键词目录 GrantSpellban；2026-12-03 起效果层通道已删，
        /// 仅卡面本体/光环条目）——持有期间每次受到的伤害
        /// 固定变为 1（战斗+非战斗同口；钳口=KeywordRules.ApplyDamage 守护改写之后、
        /// 延时保护/易损/防护层之前）。</summary>
        GrantSpellban,
        /// <summary>无实体（2026-12-03 新增，绿8 关键词表行 78d75f5e）：为目标赋予无实体关键词
        ///（关键词目录 GrantIncorporeal；2026-12-03 起仅卡面本体/光环条目）——持有者受到的**战斗伤害**为 0（效果伤害照常；
        /// 改写口=ApplyDamage 守护改写之后、巨构钳 1 之前；全免提前出管线）。</summary>
        GrantIncorporeal,

        // 自由分支主干原子（BranchEngine*，7 枚举）已随 2026-10-05 两槽定案实删——
        // 引擎条件不再是原子（槽级 BranchPayload.EngineKind 载荷声明），表内 6 行主干行同步删除。
        // 枚举中段墓碑（SweepDamage/SweepHeal）同批实删——效果库空置期整体破弃存储形状，无存量 int 依赖。

        /// <summary>宣告胜利（2026-09-15，终局原子）：效果控制者的对手获得游戏胜利——
        /// 亡语「对手获得胜利」等终局效果载体。</summary>
        DeclareVictory,

        /// <summary>展示：为目标（隐藏区卡：己/对方手牌·牌库）挂「展示」指示物——持续暴露、双方可查看，
        /// 换区即失效。可作筛选条件（TargetFilter "Exposed"）与后续费用减免挂点。</summary>
        RevealCard,
        /// <summary>附加诅咒：为对手的卡挂「诅咒」指示物（Exception 生效自减档——换区不清）并登记载荷
        /// （str=Effects.json 条目 id，SummonToken 模板同款引用先例）；对手抽到该卡时 CurseSystem
        /// 自动执行载荷分支效果并消层（一次性）。
        /// 2026-10-08 表行退役（指示物档删除——自由分支·引擎主干行 EngineCurseOnDraw 接棒，CurseCounter
        /// 随之归系统指示物）；handler 保留代码侧，无表行不生效（手写数据兼容，AdditionalEnergy 同款先例）。</summary>
        AddCurse,
        /// <summary>锁定（蓝）：为一张手牌挂「锁定」指示物×{value}回合——
        /// 持有期间该牌无法使用（打出/响应出牌同门）；持有者回合结束层数−1
        /// （手牌区与场上同样倒数，CounterRules 持有者侧结算域），归零解锁。</summary>
        LockCard,
        /// <summary>隐密（2026-10-04，蓝5——潜行的持续版）：不可被攻击/效果指定，且**不因
        /// 发动效果或受到伤害失效**（潜行蓝1 两个失效口都豁免）。</summary>
        GrantConcealed,
        // 赋予主干（BranchEngineGrant）已随 2026-10-05 两槽定案解体实删——
        // 无条件赋予=无分支槽原子（关键词∪指示物）+效果级持续档计价（Grant 梯沿用）。

        // ---- 引擎主干行（2026-10-05 晚间回表定案：玩家直接在原子表选引擎，填槽即自由分支）----
        // 各行为"条件载体"而非效果：零锚价（ManaList=null）、零域、MountKinds=引擎主干（EngineTrunk）；
        // 不入主序列执行（ExecuteFlatAsync/枚举口按 Branch.Settle==Engine 跳过）、无处理器（白名单登记）；
        // 引擎条件与参数存槽级 BranchPayload（Settle=Engine），行本身只作填充入口与身份锚。
        // 2026-10-08 附加诅咒/附加祝福入列（八行）——引擎用到的指示物（诅咒/倒计时/祝福）归系统，
        // 不设玩家可组合的指示物表行。
        /// <summary>引擎主干·倒计时：入场挂层，控制者准备阶段计数-1，归零触发奖励并重置（延迟即付费）。</summary>
        EngineCountdown,
        /// <summary>引擎主干·运势：掷 2d6，双骰都≥x（=分支费用）触发奖励。</summary>
        EngineLuckRoll,
        /// <summary>引擎主干·拼抢（2026-11-18 改版）：攻击宣言时双方各从手牌暗选舍弃一张卡（可拒绝=费用0），
        /// 同时公示后比费用——己方费用−对手费用 ≥ 门槛（=奖励锚价，封顶6；抉择卡取最高分支费用）触发奖励。</summary>
        EngineClash,
        /// <summary>引擎主干·死亡计数（2026-11-10 退役出自由分支；枚举保留仅作旧号兼容，
        /// 新形态=效果原子 amplification 标记）。</summary>
        EngineDeathToll,
        /// <summary>引擎主干·元素充盈：己方元素池上限与对手的差≥x（门槛=Then 锚价推导）触发奖励。</summary>
        EngineManaSurplus,
        // 手牌序位（EngineNthHandCard）2026-10-19 效果序位改案退役——表行 83c150f2 改挂团结
        //（EngineUnity）；枚举位已随 2026-10-30 枚举收拢删除。

        /// <summary>角色攻击力增加（2026-10-07 角色参战定案，弹药原子）：给己方角色附加 {value} 层
        /// 角色攻击指示物（HeroAttackCounter）——角色攻击力读数=层数；**攻击或反击结算后全部移除**
        ///（攻击与反击共用同一份弹药，烧完即止——弹药即闸门，无专用次数计数器）。
        /// 一般效果原子（可挂主动/被动/奖励任意时机，"回合开始"只是示例挂载）；不走光环。</summary>
        AddHeroAttack,

        /// <summary>引擎主干·附加诅咒（2026-10-08 自由分支化）：此卡施放结算时给对手牌库随机 x 张卡
        /// 各挂 1 层「诅咒」指示物并登记 Then 载荷（CurseSystem）——对手抽到该卡时执行诅咒分支效果
        /// 并消层（一次性；触发与引擎卡此后去向无关）。x∈[1,3]=附加张数；延迟与不确定性即代价
        /// （Then 预算不设上限）。</summary>
        EngineCurseOnDraw,
        /// <summary>引擎主干·附加祝福（2026-10-08）：同附加诅咒，作用面=自己牌库、指示物=「祝福」——
        /// 抽到该卡时执行祝福分支效果并消层（一次性）。</summary>
        EngineBlessingOnDraw,

        /// <summary>剧毒（2026-10-08 指示物转关键词·落定追加式）：获得剧毒——受到其战斗伤害的
        /// 生物被消灭（战斗伤害照常结算、实际落定 &gt;0 触发；对角色照常落血；不灭可拦）。
        /// 表行 20c06d52（原 Poison 原子行）改挂本枚举。</summary>
        GrantVenom,

        /// <summary>永久攻血四轴（2026-11-02 拆分定案——原 AddPermanentPlusOne/MinusOne 双属性
        /// ±{value}/±{value} 整行退役，拆单轴四行各费 1）：单轴 ±{value} **直写字段**（复用
        /// CounterRules.ApplyStatDelta 的 PowerUp/Down、LifeUp/Down 直写分支，不挂计数层）——
        /// 本局游戏永久、跨区保留、净化不清（视同本体），与来源无关；血减同指示物口径
        /// （上限削至 0 止、有效生命归零标死交 SBA，死亡来源=施加方）。</summary>
        AddPermanentPowerUp,
        AddPermanentPowerDown,
        AddPermanentLifeUp,
        AddPermanentLifeDown,

        /// <summary>反疗（2026-10-09，黑2，表行 6b9c4b90；原名堕落·仅角色，同日用户改名放开）：
        /// 对任意有生命单位（生物+角色，双方）附加 {value} 层反疗指示物
        ///（DepravityCounter，Exception 生效自减——换区不清）——该目标下一次受到的
        /// 治疗改写为等量伤害并消耗 1 层（改写口=EntityEffectExtensions.Heal 咽喉，光源=施加方）。</summary>
        GrantDepravity,

        /// <summary>成长（2026-10-11 资源重做：灵气复苏 ×2 翻倍改 +1，绿3；2026-10-15 封顶退役）：
        /// 效果控制者地牌上限 +1（各自池、可无限重复——ElementPool.LandCapBonus，GetLandCap 单点生效：
        /// 地牌张数/支付浓度/出牌费用门槛/黑白钳同随）；并从自己牌库随机将一张带元素费用的卡
        /// 横置加入元素池（2026-11-01 修订：不限绿费、不指定锁色——缺省主色，详见
        /// IncreaseLandCapHandler）。无目标原子。</summary>
        IncreaseLandCap,

        /// <summary>重放（2026-11-02 改版：对玩家指示物，蓝5，表行 93648aa7）：对{target}（仅玩家）
        /// 附加 {value} 层重放指示物（ReplayCounter，Exception 生效自减——无回合限制）——该玩家
        /// 使用的下一张奇迹/主动效果结算后自动消耗 1 层并**再执行一轮**（效果行+代价行——
        ///「包括效果和代价」；重放轮不再消耗层——「重放不触发重放」；消耗口=
        /// EffectExecutor.ExecuteAsync 结算段，元素费/记账/结算事件只走一次）。</summary>
        GrantReplay,

        /// <summary>临时指示物（2026-10-10 回响临时指示物化，白2，表行 GrantTemporary）：对任意卡
        ///（单位四类+手牌+墓地，双方）附加 {value} 层临时指示物（TempCounter，Exception 换区不清
        /// +生效自减——2026-10-12 改稿）——持有者回合结束时该卡**不在战场则从游戏中移除**（消失，不进墓）；
        /// **在战场不生效也不倒数**（层保留，转正退役）。回响复制体恒带 1 层
        ///（施加口=TempCopyRules.CreateTemporaryCopy，不走本 handler）。</summary>
        GrantTemporary,

        /// <summary>抹除（2026-10-10，白5，表行 fbe5ad81）：将目标（场上生物/建筑/地牌，双方——
        /// 表域六类 + filter NotRole 剔除角色）**从本局游戏中除去**——同遗忘到期移除口径：
        /// 不走换区（不进墓/不进除外区）、不触发死亡时点（OnDeath/亡语/击杀统计全哑）、
        /// 不灭/复生无从拦截（非死亡路径）。地牌先出池（余量写回）再消失。
        /// 消费口=EraseHandler。</summary>
        Erase,

        // 光合作用（GrantPhotosynthesis）2026-10-23 退役：表行 42e883b2「元素合成」改挂 GainAnyElement
        //（生成彩元素，非关键词族；旧语义=回合开始获得 {value} 个临时绿色元素）——
        // handler 与枚举位已随 2026-10-30 枚举收拢删除。

        /// <summary>变形赋予（2026-10-13 临摹/变形赋予定案，表行价 0·同临摹后付）：
        /// 将效果目标（场上生物/建筑，双方）变成**引用卡**——StringValue=真实卡 ID（生物或建筑，
        /// 经 SummonTokenHandler.ResolveTemplate 解析——与召唤衍生物共用「引用卡ID」解析器与
        /// 合成器输入框；数量恒 1）。复制面与临摹一致：连身份一起复制（卡名/ID/类别/攻血费/
        /// 印刷关键词）+ 以其文本效果取代自身（跳过其规则光环步），附加 1 层变形指示物
        ///（MorphStateCounter，中性 Resident）——换区/净化解除即纯回滚原形态；
        /// 变为建筑形态自动非力竭+初始化耐久；变为生物形态发动主动效果时按变形前后费差以灰色元素补差（任意颜色可垫付；D1 起彩退役）
        ///（建筑形态禁主动，2026-12-03 用户确认；并入灰档——六色支付链皆可垫付）。
        /// 消费口=GrantMorphHandler（MorphSystem.ApplyForm）。</summary>
        GrantMorph,

        /// <summary>减益解除（2026-10-13 新增，白2=净化−1，表行）：移除{target}全部**负面**指示物
        ///（CounterRules.ClearNegative 极性口径；正面/中性指示物保留——与驱散全清的分野；
        /// 系统指示物不清，2026-12-13——如负面极性的过载），
        /// 体力状态不在此恢复。消费口=RemoveDebuffsHandler（EntityEffectExtensions.RemoveAllDebuffs）。</summary>
        RemoveDebuffs,

         /// <summary>荆棘（2026-10-16 新增，红1/层，表行；2026-11-09 改名——原「报复」让名给
        /// 等量反噬的新关键词，运行时 id/表行 ID 不变）：对目标附加 {value} 层荆棘指示物
        ///（RetaliationCounter，Exception 生效自减——换区不清）——持有者实际受到伤害时对
        /// 伤害来源造成等于层数的伤害（非战斗伤害，来源=持有者），生效后层数减半（floor）。
        /// 触发口=KeywordRules.ApplyDamage 管线尾段（吸血后、剧毒前）。</summary>
        GrantRetaliation,

        /// <summary>引擎主干·团结（2026-10-20 效果序位换轴·第6种改空间轴）：与此卡相邻的单位数
        ///（生物/建筑占格各 1、角色格恒 1、非空地牌格 1；施放占位卡不计）达到 x 时触发奖励——
        /// 评估口=己方出牌施放结算完成后（元素充盈同拍），每次达标都触发。x∈[1,6] 手填参数
        ///（EngineParamRange）；观察面=己方场上引擎卡（手牌无格不观察）；邻接计数经注入委托
        ///（核心不绑棋盘）。</summary>
        EngineUnity,

        /// <summary>有限分支门槛行（2026-10-23 入表定案）：仅作原子表门槛行的**身份枚举**
        ///（EffectType="SituationGate"，11 行共享）——表行承载身份（GateId）/挂载（MountKind 位 8
        /// 有限分支）/预算（Budget 列），目录与预算由表派生（ComposerCatalog.SituationGates /
        /// CostDerivationService.BuildGatePremium）；判定谓词仍由 BranchConditionEvaluator 代码注册。
        /// 不挂处理器、不参与主序列执行（ExecuteEffect 对未注册 handler=Warn+跳过）；
        /// CanBeTrunkRow/CanBeRewardRow 排除——门槛行不得作主干/奖励。</summary>
        SituationGate,

        // 元素合成（GainAnyElement）2026-11-09 整链删除（原子行 6d711f7a/教学条目 F660BB7F 同批退役）：
        // 教学二改挂牺牲（84136d36 送墓产彩）后零消费者——彩元素产出归牺牲/效果授予族，
        // 不再单列「生成彩元素」资源原子。handler/注册/AI 白名单/验证器色表同批清。

        // 除外回收（RecoverFromExile，表行 0afb06ce）2026-12-26 三改删除："从除外区回收只能回卡组、3 绿、按 value 取"
        // ——与「回收」（RecoverToDeck / c03ef9fe）语义合一，整行/handler/Bootstrap/ATO 色表同批退役（枚举位不复用）。

        /// <summary>筛选展示（2026-10-29 阶段3c 信息轴，蓝3——表行「筛选展示」）：按宣言维度
        ///（StringValue="维度:值"，ProphecyDimension 编码——Type/Color/CostParity/CostExact/
        /// Name 全量可用）展示{target}手牌中所有命中的牌——命中者挂「展示」指示物
        ///（ExposedCounter，换区清）并按张发布 RevealCardsEvent（RevealCard 同款口径，二值不叠层）；
        /// 读心「展示某式神全部专属牌」类按维度圈定全集的载体。str 空/非法 → 空转并告警。</summary>
        RevealByDimension,

        /// <summary>延时保护（2026-10-30 指示物化定案，3 行族——减半灰3/免疫灰6/生命锁灰5·单体）：
        /// 对目标附加保护指示物（HalveShield/NullShield/LifeFloor——
        /// Decay 类，层=持续到自己第 N 个回合结束，持有者回合末 −1 归零，换区清；Entity 级
        /// 角色可持有；2026-10-31 指示物定案：每次发动恒加一层，叠加=延长）。str="Mode"
        ///（目标=己方单位含角色——表行不带 str，合成器
        /// ProtectionIds 按 EnumName 写入；手写 Effects.json 须显式写 str）。
        /// 全体档 Mode|All 已删（2026-10-30：指示物只作用于挂载单位——旧 str 多余段忽略按单体降级）。
        /// 改写口=KeywordRules.ApplyDamage（守护改写之后、易损/护盾/护甲/坚韧之前）
        /// 与落血三路（Floor 钳 1）。</summary>
        GrantProtection,

        /// <summary>墓碑：移动原子（表行 c69e2b96）已于 2026-12-25 定稿版退役——移动改为**基础动作**
        ///（`GameActions.MoveUnit`：消耗 1 点体力向相邻 1 格空位移动，不消耗元素费用、不走效果栈；
        /// 合法性=GameBoard.MoveUnitRules 单源）。handler/表行/注册已删，枚举位保留防旧档引用错位。</summary>
        MoveUnit,

        /// <summary>活体炸弹（2026-10-31 新增原名「迸发」；2026-11-04 双段目标改版，红3 表行 80daf3b6·参照族）：
        /// 第一段弹选{target}=**己方生物**参照（表域=己方单位+NoRole 滤角色），结算期反问选择一个
        /// **对方单位**（含对方角色；候选=1 自动取、AI/无头取首）承受等同参照**当前攻击力**的效果
        /// 伤害（非战斗伤害——走 TakeDamage 关键词管线，护甲/坚韧/圣盾照常吸收）。
        /// 无己方生物/参照攻≤0/受害者域空=空转。伤害产出族——可挂「消灭目标时」产出条件。</summary>
        BurstDamage,

        /// <summary>活体护甲（2026-10-31 新增；2026-11-04 双段目标改版，绿3 表行 10c6345b·参照族）：
        /// 第一段弹选{target}=**己方生物**参照（表域=己方单位+NoRole 滤角色），结算期反问选择一个
        /// **己方单位**（含己方角色——角色可受甲；候选=1 自动取、AI/无头取首）获得护甲
        ///（ArmorCounter 层数=每层吸收 1 点伤害、生效自减），层数=参照**当前生命**。
        /// str="SelfUnit" 档已退役。无己方生物/参照生命≤0/落点域空=空转。</summary>
        LivingArmor,

        /// <summary>绝缘体（2026-10-31 新增，绿3 表行「绝缘体」764236ed·关键词表）：持有单位不受
        /// 指示物的效果影响——2026-11-09 用户定案全量口径「能加，但效果无效」：全部指示物层照常
        /// 落账，效果判定走效果口径读数（GetEffectiveCounterCount；绝缘体单位=0）；失效/沉睡
        /// 两个压制源=死层（层照常落账并正常倒数，但不耗体、不拦恢复体力、不压自动/主动——判定在
        /// SuppressRules.IsAutoSuppressed，见 InsulatorRules）；StatKind 属性类（回写式）仍在
        /// AddCounters 咽喉清零；负量（移除）不拦；系统指示物（CounterClass.System——引擎主干
        /// 内部驱动，如耐久）豁免。表行 MountKinds=关键词,不可作为连接光环（免疫洞防线，同巨构/守护）。</summary>
        GrantInsulator,

        /// ============ 四色费用指示物（2026-10-31：通用费用增加/减少拆四色，增减各 4 行共 8 行表行） ============
        /// 每层 ±1 对应色净费分量（GetCardCost 逐色套层钳 0，不串色）；仅手牌生效，换区清除
        ///（Resident）；计数器 id=CostUpGray..Green / CostDownGray..Green（减费唯一投放口）。
        /// _costModifier 只是 StatKind 聚合读数（主路径读各色计数器，同 P12 四色减口径）。
        AddCostUpGray,
        AddCostUpRed,
        AddCostUpBlue,
        AddCostUpGreen,
        AddCostDownGray,
        AddCostDownRed,
        AddCostDownBlue,
        AddCostDownGreen,

        // ============ 阶段D·EffectType 唯一化（2026-10-31）：每行一型，行固定参数从枚举名派生 ============
        // 原四组共享 EffectType 的行族（SkipTurn×4 / GrantProtection×3 / SituationGate×11 /
        // ModifyGameRule×29）逐行拆独立枚举；str 只保留给真正的实例参数（CardRef/CardName/Dimension）。
        // 枚举 int 不进存储（refId 引用惯例不变）；旧共享成员（SkipTurn 除外——整回合行沿用）在
        // 表 EffectType 列翻新后成为无行死名，可按墓碑惯例删除。
        // 过渡兼容（表列未翻新期间）：handler/计价/识别口对旧共享类型保留 str 回落，行翻新即自动走类型派生。

        /// <summary>跳过回合·整回合档——沿用原名（str 空=Whole，历史行为不变）。</summary>
        SkipTurnEnd,
        /// <summary>跳过回合·只跳结束阶段（进入即折返下一回合，不发 TurnEndEvent）。</summary>
        SkipTurnStandby,
        /// <summary>跳过回合·只跳准备阶段自动化（抽牌/重置/地牌推进——与 ITurnStartInterceptor 同口）。</summary>
        SkipTurnMain,

        /// <summary>延时保护·减半（HalveShield——伤害减半取整向上；原 GrantProtection str=Halve 行）。</summary>
        ProtectionHalve,
        /// <summary>延时保护·免疫（NullShield——伤害归 0；原 str=Null 行）。</summary>
        ProtectionNull,
        /// <summary>延时保护·生命锁（LifeFloor——落血后生命不低于 1；原 str=Floor 行）。</summary>
        ProtectionLifeFloor,

        /// ============ 有限分支门槛行（原 SituationGate 11 行共享——身份改从类型派生，
        /// GateId 列保留作显示/兼容；判定谓词仍由 BranchConditionEvaluator 按 GateId 注册） ============
        GateFirstDrawOfTurn,   // 唯一（Unique；2026-11-29 由「命运一抽」改版：判定恒真、每卡组限 1 张；
                               // 旧档 gateId DrawnInStandbyThisTurn 由评估器兜底为原条件）
        GateLifeBelow,         // 生命值低于对手（LifeBelowOpp）
        GateLifeAbove,         // 生命值高于对手（LifeAboveOpp）
        GateDeckBelow,         // 卡组剩余低于对手（DeckBelowOpp）
        GateDeckAbove,         // 卡组剩余高于对手（DeckAboveOpp）
        GateCreatureBelow,     // 场上生物低于对手（CreaturesBelowOpp）
        GateCreatureAbove,     // 场上生物高于对手（CreaturesAboveOpp）
        GateFirstCardOfTurn,   // 本回合的第一个效果（FirstEffectThisTurn；2026-11-29 由
                               // 「本回合使用的第一张卡」改口径：主动+自动都算，按效果发动计数）
        GateLandsAtLeast7,     // 操控地数量≥7（LandsGe7）
        GateLandsAtMost3,      // 操控地数量≤3（LandsLe3——2026-11-03 红套火灵奖励门）
        GateHandEmpty,         // 手牌数量为0（HandEmpty）
        GateLifeAtMost7,       // 生命值≤7（LifeLe7）

        /// ============ 范围光环行（原 ModifyGameRule 29 行共享——类型→规则 id 静态映射
        /// 见 RuleAuraComponents；禁指示物令（NoCounterAura）2026-10-31 用户定案整链删除，
        /// 不设型。枚举名与规则短名/中文行名对应见映射处注释） ============
        AuraTriPhase,          // 三相仪典（ElementConversion）
        AuraSharedPain,        // 苦痛仪典（BloodPact）
        AuraOverflowLife,      // 丰盈仪典（HealOverflow）
        AuraDamageClamp,       // 离散仪典（DamageCap）
        // 窥渊仪典（AuraPeekLock/LockRevealed）2026-11-02 整链删除
        AuraGraveRevive,       // 墓碑：归土仪典 2026-12-25 定稿版随墓地区移除删除
        // 疾风仪典（AuraSpeed/CastSpeedUp）2026-10-31 整链删除
        // 纳川仪典（AuraHandLimit/HandLimitNoFatigue，手牌上限+己方蓝色地牌数）2026-12-15 整链删除——
        // 原子表行 0df10778/常量/枚举位/类型映射/修改链注册/合成器映射/训练卡「训练·纳川水门」同批退役
        // 毒蚀仪典（AuraToxin/CombatToxin）与霜蚀仪典（AuraFreeze/CombatFreeze）
        // 2026-11-02 随负面仪典族整链删除
        // 眠蚀仪典（AuraSleep/CombatSleep）2026-10-31 整链删除
        AuraBleed,             // 放血仪典（HealInversion）
        AuraNoAttack,          // 禁攻令（NoAttackAura）
        AuraNoGuard,           // 禁守令（NoGuardAura）
        AuraNoActivate,        // 禁自动令（NoActivateAura——2026-11-06 改版，原禁发令：拦主动→拦自动）
        AuraNoLand,            // 禁地令（NoLandAura）
        AuraNoHeal,            // 禁疗令（NoHealAura）
        // 禁寻令（AuraNoSearch/NoSearchAura）2026-11-02 整链删除
        AuraNoSpell,           // 禁魔令（NoSpellAura）
        AuraNoSummon,          // 禁召令（NoCreatureAura）
        AuraNoDraw,            // 禁抽令（NoDrawAura）
        AuraNoLowCost,         // 禁低费令（NoLowCostAura）
        AuraNoHighCost,        // 禁高费令（NoHighCostAura）
        // 占卜加成（AuraScryBonus/ScryBonusAura）2026-11-02 整链删除
        AuraRevealPunish,      // 灵视（RevealedPunishAura）
        AuraDelayedDeath,      // 延迟死亡（DelayedDeathAura）
        AuraTopDeckAsHand,     // 牌库顶当手牌（TopDeckAsHandAura）
        AuraInscription,       // 铭刻（InscriptionAura）

        /// <summary>病原体（2026-10-31 复活改版，绿5 表行「病原体」·关键词表）：授予「病原体」
        /// 关键词——持有者受到实际伤害（防护层后落定——完全挡住不触发）时，对伤害来源附加
        /// 1 层毒素指示物（ToxinCounter：来源回合末受到=层数的伤害、随后减半）。
        /// 触发口=KeywordRules.ApplyDamage 管线尾段（报复后、剧毒前）。旧病原体
        /// （2026-10-08 退役·战斗伤害改写挂剧毒指示物）为不同语义，运行时 id 复用 Pathogen。
        /// 关键词目录映射（GrantKeywordHandlerFactory.Specs）——效果层通道已删（2026-12-03），
        /// 仅卡面本体/光环条目使用。</summary>
        GrantPathogen,

        /// <summary>狩猎（2026-11-01 新增，绿3 表行「狩猎」6eaa0d3f·关键词表；2026-11-14 重做；
        /// 2026-11-15 改目标）：授予「狩猎」关键词——回合结束时，持有单位**不管体力态**（有体力闸已删）
        /// 强行**自动攻击防守方生命值最少的目标**（生物与角色一起按当前生命取最低——同血角色优先，
        /// 生物同血取战场序最左；建筑等无生命耐久体不参与）；本次战斗击杀防守方任一单位（直杀/
        /// 溅射/碾压同认，击杀角色不算）则恢复体力自身（恢复体力，发 UntapEvent）。
        /// 攻击不吃体力代价（出击不改变自身体力态——恢复体力只经击杀奖励口）；战斗计算与事件链
        /// 与普通攻击同口径（潜行消耗/ResolvePair 关键词管线/AttackResolvedEvent 照常）；
        /// 回合末同步结算、无守卫响应窗口。
        /// 触发口=CombatSystem.ResolveHuntAttacks（GameCore.OnTurnEnded 系统区首位显式调）。
        /// 关键词目录映射（GrantKeywordHandlerFactory.Specs）——效果层通道已删（2026-12-03），
        /// 仅卡面本体/光环条目使用。</summary>
        GrantHunt,

        /// <summary>护盾猛击（2026-11-02 新增；2026-11-03 单目标改版，红3 表行 247c2ae1·参照族；
        /// 2026-12-03 临时护甲并入）：移除参照（RefFilter=Armored，含临时护甲）全部护甲**与临时护甲**
        ///（Armor/TempArmor 账面层数——负量移除不受绝缘体拦截，2026-10-31 特殊裁定口径），对弹选的
        /// {target}（表域=对方单位，含对方角色）造成**移除总层数**等量的效果伤害（非战斗伤害——
        /// TakeDamage 关键词管线照常，护甲/坚韧/圣盾照常吸收）。参照双甲皆无或目标无效=空转
        ///（不移除不出伤）。LastOutcome.RecordDamage 记账——可挂「消灭目标时」产出条件。</summary>
        ShieldSlam,

        /// <summary>耐久增加（2026-11-03 新增，灰0.5/层 表行「耐久增加」·指示物表；2026-11-14 归灰）：对无生命单位
        ///（表域=双方无生命单位——建筑/装备）附加 {value} 层耐久指示物（CounterRules.DurabilityCounter，
        /// Resident 常驻类——受击/被动触发消耗、归零送墓；加层即时扩池）。一次发动按 value 给层
        ///（≤0/未填=1，ResolveLayers 单源）；铭刻光环照沾 +1（非 System 类，绝缘体清零闸不拦——
        /// 耐久非沉睡/缄默/StatKind）。计价=基础费用×层=0.5灰/点（2026-11-14 基础属性归灰——
        /// 与建筑身材耐久轴 0.5灰/点 同口径；2026-11-03 蓝口径作废）。</summary>
        AddDurabilityUp,

        /// <summary>封印（2026-11-03 新增，蓝3 表行「封印」·一般效果表）：弹选的{target}
        ///（表域=对方单位+NoRole+Landable 过滤——敌方场上生物且带元素费用，0费单位无主色
        /// 可锁不可指）离场，作为地牌加入**目标持有侧**（=对手）的地牌池：AddCardToPool 权威闸
        /// +缺省锁色=主色即份额最多色（GetLandColorChoices 降序首位=「最高费用」色，开对应色
        /// 地牌格）；上限满/禁地令（对手侧）/资格拒=空转不动盘面。非死亡离场：不发摧毁/死亡
        /// 事件，指示物随换区清除；入池未横置（对手下回合周期即可产色）。区域移动
        /// Battlefield→ElementPool 走 ZoneManager，入池事件 PublishPoolAdd。</summary>
        SealUnit,

        /// <summary>攻守互换（2026-11-09 新增，蓝2 表行 b5998037「攻守互换」·一般效果表）：
        /// 将{target}（表域=双方战场:生物，极性 0 中性）的攻击力与生命值上限**两值互换**——
        /// 走系统的设置属性路径（Set 族口径：SetPower 直写本体 + _maxLife 直写，本局永久、
        /// 跨区保留、净化不清）。读数走系统读数（GetPower/GetMaxLife 含连接光环——交换当前值
        /// 后光环照常叠加，SetPowerHandler 同款口径）；当前生命保持不动、超出新上限钳至新上限
        ///（LifeDown 同款钳口——只压不抬），有效生命（含光环）归零标死交 SBA、死亡来源=施加方。
        /// 消费口=SwapPowerLifeHandler。</summary>
        SwapPowerLife,

        /// <summary>破败仪典（2026-11-09 新增；2026-12-03 改版，范围光环族——RuleAuraComponents.ArmorDecay）：
        /// 受光环影响一方的单位与角色**受到的战斗伤害**全转换为等量易损指示物（不落生命损失）。
        /// 改写口=KeywordRules.ApplyDamageLegacy 无实体口之后、巨构钳 1 之前（原护甲转易损口=
        /// AddCounters 咽喉，随本改版退役——护甲投放恢复照常落账）。全转换提前出管线：防护层
        /// 不消耗、击杀/吸血/系命/报复/剧毒全链不触发；效果伤害照常（照吃易损放大+生效后全移）。
        /// 表行 EffectType 仍=ModifyGameRule（未翻新过渡态），str=规则短名兜底投放。</summary>
        AuraArmorDecay,

        /// <summary>暴击（2026-11-09 新增，红5 表行「暴击」879fe2c2·关键词表）：授予「暴击」
        /// 关键词——持有者造成的**战斗伤害**翻倍。改写口=KeywordRules.ApplyDamage 延时保护之后、
        /// 防护层之前（圣盾/护甲/坚韧吸收的是翻倍后的量；效果伤害不吃暴击；反击/碾压溅射同为
        /// 战斗伤害，各发独立翻倍；巨构钳 1 在前——钳后余量照翻，易损放大在其后）。
        /// 关键词目录映射（GrantKeywordHandlerFactory.Specs）——效果层通道已删（2026-12-03），
        /// 仅卡面本体/光环条目使用。</summary>
        GrantCrit, // 墓碑（2026-12-26 暴击关键词移除：表行 879fe2c2 / 关键词 Crit / GrantCrit 处理器注册全部删除；枚举位保留）

        /// <summary>报复（2026-11-09 新增，红5 表行「报复」·关键词表）：授予「报复」关键词——
        /// 持有者受到实际伤害（防护层后落定，同荆棘口径——完全挡住不触发）时，对伤害来源造成
        /// **等量**（=本次实际落定量）的伤害。反噬走完整 ApplyDamage 管线（对方圣盾/护甲/坚韧
        /// 照常拦截，荆棘/病原体照常响应）；反噬期间重入门拦报复关键词——双方互带时每次原始
        /// 伤害至多反弹一次，封死等量互弹死循环。触发口=KeywordRules.ApplyDamage 管线尾段
        ///（荆棘段后、病原体前）。GrantKeywordHandler 通用路径（GrantKeywordHandlerFactory.Specs
        /// 登记）。</summary>
        GrantRetaliate,

        // ---- 并列免疫（2026-12-02 用户定案，蓝1；**仅并列位**——与主效果并列声明，不是按卡/关键词）----
        /// <summary>效果的发动不会被无效（2026-12-02，蓝1；仅并列槽 2）：本效果（整条组合）的**发动**
        /// 不能被「发动无效」标记。声明式原子、无结算行为；免疫判定=栈条目旗标
        /// EffectInstance.ImmuneToActivationNegate（PushCardCast / FromPendingEffect 从原子组合派生）。</summary>
        NegateActivationImmune,
        /// <summary>效果的执行不会被无效（2026-12-02，蓝1；仅并列槽 2）：本效果（整条组合）的**执行**
        /// 不能被「效果无效」标记。声明式原子、无结算行为；判定同上。</summary>
        NegateEffectImmune,

        // ---- 关键词 Grant（2026-12-25 定稿版「关键词属性门槛 1/3/6 与低费有色重定价」新增六行）----
        /// <summary>突袭（红1，3 档攻≥3，表行 795ca174）：登场回合即可主动宣攻单位与建筑（角色仍待下回合）——
        /// CombatSystem 登场回合闸的例外关键词。</summary>
        GrantRush,
        /// <summary>不可指定（蓝3，6 档攻≥6，表行 0224187d；「高阶封锁」）：不能被对手的效果指定——
        /// TargetResolver.ExcludeUnselectable 经 IsUntargetableByEffects 剔除；攻击不受限。</summary>
        GrantUntargetable,
        /// <summary>强袭（红2，6 档攻≥6，表行 7bb7e796）：登场回合即可主动宣攻含角色。</summary>
        GrantAssault,
        /// <summary>破建筑（红2，6 档攻≥6，表行 56a67952；重型蓄力）：需蓄力 1 回合锁格预警发动——
        /// 至下回合己方准备阶段对锁定格结算重型攻击，对建筑击穿建筑减伤（全额伤害）。行为口=ChargeSystem。</summary>
        GrantSiege,
        /// <summary>横扫（红2，6 档攻≥6，表行 352693d1；重型蓄力）：锁定格及其六邻格全部受击。</summary>
        GrantSweep,
        /// <summary>贯穿（红2，6 档攻≥6，表行 0b6cef4c；重型蓄力）：锁定格及其正后方同直线格全部受击。</summary>
        GrantPierce,
    }

    /// <summary>
    /// 单步原子效果的产出结果，供 per-target 条件分支（OutcomeGate）评估。
    /// 以「单个目标」为粒度：每对一个目标执行原子前调用 Reset()，结算时由 handler 写入。
    /// </summary>
    public class EffectOutcome
    {
        /// <summary>受伤/治疗前的生命快照（供 Overkill / Overheal 计算）</summary>
        public int TargetLifeBefore;

        /// <summary>本步实际造成的总伤害</summary>
        public int DamageDealt;

        /// <summary>本步受影响的目标</summary>
        public List<Entity> AffectedTargets = new List<Entity>();

        /// <summary>本步因伤害/归零而死的目标</summary>
        public List<Entity> KilledTargets = new List<Entity>();

        /// <summary>本步实际回复量</summary>
        public int HealApplied;

        /// <summary>治疗溢出量 = 申请治疗 − 实际回复，下限 0</summary>
        public int OverhealAmount;

        /// <summary>受影响目标中是否存在存活者</summary>
        public bool AnySurvived;

        /// <summary>信息族：宣言/预言是否命中（宣言族即时写入；预言族由 ProphecySystem 在验证时刻另行结算）</summary>
        public bool DeclareHit;

        /// <summary>信息族：本步的宣言原文（"维度:值"编码，见 ProphecyDimension）——延迟验证的押注凭据</summary>
        public string Declaration;

        /// <summary>信息族：隐藏押注（2026-11-02 预言隐秘性定案）：宣言族（强夺/窃取）=false 即时公开；
        /// 预言族=true——描述/战报不回显 Declaration 原文，验证时刻由 ProphecyResolvedEvent 公开。</summary>
        public bool HiddenDeclaration;

        /// <summary>改写族（2026-09-22 拦截式改写门）：本步伤害被改写为指示物（伤害未发生）——
        /// 下游门（如 DmgKillsTarget）据此/凭空产出自然判否；AffectedTargets 照记（指示物已施加）。</summary>
        public bool Rewritten;

        /// <summary>本步是否有目标死亡</summary>
        public bool AnyKilled => KilledTargets.Count > 0;

        public void Reset()
        {
            TargetLifeBefore = 0;
            DamageDealt = 0;
            HealApplied = 0;
            OverhealAmount = 0;
            AnySurvived = false;
            DeclareHit = false;
            Declaration = null;
            HiddenDeclaration = false;
            Rewritten = false;
            AffectedTargets.Clear();
            KilledTargets.Clear();
        }

        /// <summary>记录一次伤害结算（调用前由 handler 快照 lifeBefore，造成伤害后再调用）。</summary>
        public void RecordDamage(Entity target, int lifeBefore, int dmg)
        {
            if (target == null) return;
            TargetLifeBefore = lifeBefore;
            DamageDealt += dmg;
            AffectedTargets.Add(target);
            if (!target.IsAlive) KilledTargets.Add(target);
            else AnySurvived = true;
        }

        /// <summary>记录一次治疗结算（调用前由 handler 快照 lifeBefore，传入申请治疗量）。</summary>
        public void RecordHeal(Entity target, int lifeBefore, int requested)
        {
            if (target == null) return;
            TargetLifeBefore = lifeBefore;
            int applied = target.GetLife() - lifeBefore;
            if (applied < 0) applied = 0;
            HealApplied += applied;
            int overheal = requested - applied;
            if (overheal > 0) OverhealAmount += overheal;
            AffectedTargets.Add(target);
        }
    }

    /// <summary>
    /// 效果执行上下文
    /// </summary>
    public class EffectExecutionContext
    {
        /// <summary>效果来源实体</summary>
        public Entity Source { get; set; }

        /// <summary>效果控制者</summary>
        public Player Controller { get; set; }

        /// <summary>目标列表</summary>
        public List<Entity> Targets { get; set; } = new List<Entity>();

        /// <summary>主要目标</summary>
        public Entity PrimaryTarget => Targets.Count > 0 ? Targets[0] : null;

        /// <summary>参照单位表（2026-11-08 目标选择重构：参照=分段原子的数值基准锚，非受体）：
        /// 与 Targets 严格分储——参照候选不做可指性过滤（帷幕/守护/edict）、不触发 OnTargeted
        /// 等被指定事件。v1 单槽 key="ref"（Ref 便捷口）；将来可具名多槽（"ref2"…）。</summary>
        public Dictionary<string, Entity> Refs { get; } = new Dictionary<string, Entity>();

        /// <summary>主参照（Refs["ref"] 便捷口；null=本次执行无参照）。</summary>
        public Entity Ref => Refs.TryGetValue("ref", out var e) ? e : null;

        /// <summary>参照在**发动时**（代价执行前）的攻击力快照（-1=未取）。
        /// 2026-11-13 定案：参照在发动时取，发动后参照丢失（被代价消灭/离场）**不影响本次结算**——
        /// 数值回落本快照，而不是按已亡实体的活值/空转处理。</summary>
        public int RefPowerSnapshot = -1;

        /// <summary>参照在发动时的生命快照（-1=未取；活体护甲用）。</summary>
        public int RefLifeSnapshot = -1;

        /// <summary>取/刷新参照快照（只在参照存活时写——死亡实体不覆盖既有快照）。
        /// 时点：效果发动（代价执行前）由 EffectExecutionEngine 调用一次。</summary>
        public void CaptureRefSnapshot()
        {
            var r = Ref;
            if (r == null || !r.IsAlive) return;
            RefPowerSnapshot = Math.Max(0, EntityEffectExtensions.GetPower(r));
            RefLifeSnapshot = Math.Max(0, EntityEffectExtensions.GetLife(r));
        }

        /// <summary>本次执行已批准的 spec 计划键（目标选择重构铁律守卫 §1.1）：引擎按 spec 计划
        /// 调用 handler 前写入；handler 作用域内发起的选择请求 SpecKey 不在集合中 →
        /// TideLog.Error 点名（先叫后清零，不拦截行为）。</summary>
        public HashSet<string> ApprovedSpecKeys { get; } = new HashSet<string>();

        /// <summary>受体已由 spec 计划解析封口（步3 换轨）：true 时 ExecuteEffectAsync 对空 Targets
        /// **不再**回落 ResolveTargetsInteractiveAsync——分段原子受体域空=空转，防 kinds 旧口径
        /// 兜底误解析出参照候选。执行器逐原子写置（非分段原子恒 false）。</summary>
        public bool TargetsResolvedBySpec;

        /// <summary>触发事件</summary>
        public IGameEvent TriggeringEvent { get; set; }

        /// <summary>预评标志（2026-10-21 金圈时序）：金圈/扇区预评（尚未宣言出牌）置 true——
        /// FirstEffectThisTurn/HandEmpty 按「这张打出后」口径评估（前者读效果发动计数、后者读手牌数）；结算期上下文不置。</summary>
        public bool SimulatedPreview;

        /// <summary>区域管理器</summary>
        public ZoneManager ZoneManager { get; set; }

        /// <summary>抉择模式索引（来自 EffectInstance.ModeIndex；执行引擎遇 Choice 步骤按此分派）</summary>
        public int ModeIndex;

        /// <summary>声明期交互参数（2026-11-19 P1 v0.3）：移动落格/宣言卡名——随 EffectInstance 入栈，
        /// 执行引擎写入此处，MoveUnitHandler/ProphecyHandlerUtil 消费。null=无（旧行为）。</summary>
        public InteractionParams Interaction;

        //（充能色字段已随 2026-11-05 充能系统动作化改版删除：充能不再是卡上效果，
        //  颜色在充能宣言结算期反问后直接落层，不经执行上下文透传。）

        // ---- 组合层编排属性（2026-09-10 重构 P1：自 EffectDefinition 复制进上下文，参照 ModeIndex 先例；
        //      2026-09-14 收缩：DurationValue 删除——持续档收缩后回合数走指示物自减，效果级不再携带）----
        /// <summary>持续（效果级唯一真相；原子 handler 从此读，不再读 effect.Duration）。</summary>
        public DurationType Duration;
        /// <summary>生效次数档（2026-10-07 深夜：随执行下发——Grant 关键词把它传进台账 Limit，
        /// 0=未声明→按 1；-1=无限。主构造口 EffectExecutionEngine 复制；旁路上下文缺省 0）。</summary>
        public int TriggerLimitPerTurn;
        /// <summary>SummonToken 落区（战场/手牌/牌库）。</summary>
        public Zone SummonDropZone;

        /// <summary>元素池系统</summary>
        public ElementPoolSystem ElementPool { get; set; }

        /// <summary>代价结算标记（2026-11-04 日志口径）：true=本次原子执行属代价（CostType.Payload）
        /// 而非效果本体——战报据此把「代价摧毁/代价消灭」与对手效果区分开。仅
        /// CostCompensationService.ExecutePayloadAtomAsync 置位。</summary>
        public bool IsCostPayload;

        /// <summary>施放中的宿主卡（2026-09-22 定案）：出牌结算链路上的卡实例——
        /// 魔法卡效果 Source=角色（来源归因定案），状态门（如「本回合第一张抽到的卡」）
        /// 需要卡身份时先读本字段、退回 Source as Card。仅 GameActions 施放路径填充。</summary>
        public Card CastCard { get; set; }

        /// <summary>正在结算的效果定义（P9b 2026-10-29）：EffectExecutor.ExecuteAsync 填——
        /// 引用卡槽（临摹/变形）按 (来源卡ID, 效果序号) 解析卡组期绑定时，用它对位宿主卡
        /// CardData.Effects 的下标（转换器保序保 Id）。旁路上下文（预检/描述）可为 null，
        /// 消费方（SummonTokenHandler.ResolveBoundTemplateId）判空回落。</summary>
        public EffectDefinition ResolvingEffect { get; set; }

        /// <summary>响应绑定（E1-1 2026-11-04 定案）：本上下文所属条目入栈时绑定的**当时栈顶**
        ///（EffectInstance.RespondedEntry 透传）。反制原子执行时读它打标——跟谁发动就反制谁，
        /// 无目标选择器；null=空栈发动（无响应对象，反制 no-op）。cast 结算（ResolveSpellEffectsAsync）
        /// 与效果执行（EffectExecutor）构造上下文时传入。</summary>
        public EffectInstance RespondedEntry { get; set; }

        /// <summary>上一步原子效果的产出结果（per-target，由分支步骤读取）</summary>
        public EffectOutcome LastOutcome { get; set; } = new EffectOutcome();

        /// <summary>
        /// 获取效果数值修正后的值
        /// </summary>
        public int GetValueAfterModifiers(int baseValue)
        {
            return baseValue;
        }

        /// <summary>结算期数值求值单口（步6 §4.2，2026-11-08；修正链内含化同日定案）：ValueExpr 空 →
        /// 常量名义值；非空 → 解析 ref.power|ref.life|ref.cost（读 context.Ref 活值，参照缺失=0 空转
        /// 口径），取值钳非负。**修正链（GetValueAfterModifiers）在本口内、amp 掷之前**——执行顺序
        /// 钉死（§4.2）：解析 bindings（Refs）→ 求值 → 修正链 → 按幅度掷（amp）→ 逐目标结算。
        /// 调用方不得再包 GetValueAfterModifiers/再掷（双用=链二次生效）。链当前恒等——常量路径
        /// 与 GetRolledValue 同源同掷（零漂移）；链实现后参照族经本口自动纳链，handler 无需再改。
        /// 计价/构筑/描述不读本口（恒 Value 名义值）。</summary>
        public int ResolveValue(AtomicEffectInstance atom)
        {
            if (atom == null) return 0;
            int v;
            if (string.IsNullOrEmpty(atom.ValueExpr))
            {
                v = atom.Value; // 常量名义值（不先掷——修正链在掷前，§4.2 钉死）
            }
            else
            {
                var reference = Ref;
                // 参照丢失（被代价消灭/离场）不空转：回落发动时快照（2026-11-13 定案）。
                bool refLive = reference != null && reference.IsAlive;
                switch (atom.ValueExpr)
                {
                    case "ref.power":
                        v = refLive ? EntityEffectExtensions.GetPower(reference)
                                    : (RefPowerSnapshot >= 0 ? RefPowerSnapshot : 0);
                        break;
                    case "ref.life":
                        v = refLive ? EntityEffectExtensions.GetLife(reference)
                                    : (RefLifeSnapshot >= 0 ? RefLifeSnapshot : 0);
                        break;
                    case "ref.cost":
                        if (reference == null) return 0; // 费用参照离场无快照口径（v1 未用）
                        v = reference is Card rc ? (int)GameActions.GetCardCost(rc, 0).Total : 0;
                        break;
                    default:
                        TideLog.Warn($"[ResolveValue] 动态值表达式 '{atom.ValueExpr}' 超白名单（v1 仅 ref.power|ref.life|ref.cost）——按 0 空转");
                        return 0;
                }
                v = Math.Max(0, v);
            }
            v = GetValueAfterModifiers(v); // 增伤/减伤修正链（当前恒等——链实现即生效，序在 amp 掷前）
            return atom.RandomAmplitude > 0f ? GameRng.RollValue(v) : v;
        }
    }
}
