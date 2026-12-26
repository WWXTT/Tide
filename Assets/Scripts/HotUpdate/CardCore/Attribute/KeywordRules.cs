using System;
using System.Collections.Generic;
using System.Linq;

namespace CardCore.Attribute
{
    /// <summary>
    /// 关键词战斗/伤害行为的唯一实现点。
    ///
    /// 【设计原则（2026-10-08 不叠加定案；2026-10-09 修订彻底不叠加·全轨取代）】关键词不叠加：
    /// 卡面（合成器/印刷）=文本效果，对战中赋予=附加状态（台账挂载，类似指示物形式）；
    /// 同关键词**无论轨别**新实例取代旧实例（值/次数刷新）——跨轨不并存、互不补充
    ///（附加份不补文本份、文本份不补附加份；双轨只承载存储/清除语义，不是两份可各自消耗的存量）。
    /// 参数化效果走原子（AddArmor 护甲 N 点指示物）。
    /// 【坚韧指示物化（2026-10-08 定案；2026-10-09 生效自减改版）】坚韧退出关键词族——表行 a8f7f476
    ///（GrantToughness 原子，原 GrantArmor 2026-10-08 更名）执行改挂 ToughnessCounter 层
    ///（GrantToughnessHandler）：每次受到的伤害每层 −1、实际拦到即生效——生效后层数减半（floor）、可叠加；
    /// 角色可持有（旧关键词形态 is Card 死线消解）；换区不清（生效自减档）、净化可清。
    ///
    /// 伤害结算管线（效果 TakeDamage 与战斗 CombatSystem 两条路径都经 ApplyDamage）自 2026-12-13 起
    /// 住分部文件 KeywordRules.Damage.cs——现行主路径 Legacy 实现（ApplyDamageLegacy）、段序、防护层
    /// 与退役记录都在那里。本文件=关键词 id 目录 + 轨别台账 + 入口 facade（ApplyDamage）+ 复生/法术护盾结算。
    /// </summary>
    public static partial class KeywordRules
    {
        /// <summary>护甲指示物名（AddArmor 原子写入，伤害先扣）</summary>
        public const string ArmorCounter = "Armor";

        /// <summary>临时护甲指示物名（AddTempArmor 原子写入，2026-12-03 新增）：与护甲同吸收口径
        ///（逐点吸收、每层 1 点、吸收即消耗），但在**对手回合结束全部移除**（2026-12-04 用户定案，
        /// TickPolicy=OpponentTurnEndRemove——CounterRules.OnTurnEnd ②c 块，结算非回合方实体；持有者
        /// 自己的回合末不动）；Exception 生效自减档（换区不清）。防护层序=先临时后永久。
        /// 禁疗令同拦（2026-12-03）：受影响方正量投放与护甲同收（EntityEffectExtensions.AddCounters 咽喉）。</summary>
        public const string TempArmorCounter = "TempArmor";

        /// <summary>
        /// 冻结指示物名（衰退类，2026-10-08 层即持续定案）：冻结 = 强制体力（一次性动作）
        /// + 负面指示物——层=剩余回合，持有者回合末 −1、归零解除；持有期间无法重置（BlocksUntap）。
        /// 不修改回合规则（回合开始体力恢复体力照常）。
        /// </summary>
        public const string FreezeCounter = "Freeze";

        /// <summary>
        /// 沉睡指示物名（2026-09-11 定案；2026-10-08 层即持续定案）：沉睡期间无法重置
        ///（BlocksUntap）、效果无效（拦触发式+主动，与无效/沉默合流为三口）；
        /// 层=剩余回合，持有者回合末 −1、归零解除（下回合开始自然恢复重置）。
        /// 效果/指示物分离原则：Sleep 原子（绿1 中性）只负责赋予指示物——持续规则由指示物自身承载。
        /// </summary>
        public const string SleepCounter = "Sleeping";

        // ---- 关键词 id（与 GrantKeywordHandlerFactory.Specs 的运行时字符串同源） ----
        // 圣盾关键词 id "DivineShield" 已删（2026-10-08 指示物化）：改走 CounterRules.DivineShieldCounter
        //（GrantDivineShieldHandler 挂层；挡下口=ApplyPreventionLayers 第 1 层，每层挡一次消耗一层）
        // 毒刺（PoisonSting）/冰晶（IceCrystal）已删（2026-10-15 整体退役）：表行 2026-10-02 已先退
        //（改写走分支组合），遗留的印刷关键词路径（改写链臂/Grant 映射/两张试作卡）同批清除——
        // 战斗伤害改写链已清零——战斗法师（原舍身）2026-11-01 退役注释（常量退役注释见下方关键词 id 区；
        // ApplyDamage 散射块的退役记录见 KeywordRules.Damage.cs 文件尾；表行 c3112c0b 已删）；毒素/冻结
        // 指示物由各自施加原子独立保留。
        // 梦魇（Nightmare，战斗伤害改沉睡）已删（2026-10-13）：改写链行为+常量+Grant 映射整体退役
        //——表行 2026-10-02 已先退，沉睡指示物（Sleep 行 a62a2df1）独立保留。
        /// <summary>剧毒（2026-10-08 指示物转关键词定案，落定追加式）：受到其战斗伤害的生物被消灭
        ///（战斗伤害照常结算，实际落定 &gt;0 且目标为生物 → DeathRules.TryKill 消灭口径，不灭可拦；
        /// 对角色照常落血）。表行 20c06d52（原 Poison 原子行）改挂 GrantVenom。</summary>
        public const string Venom = "Venom";
        /// <summary>巨构（原无实体，2026-12-03 更名+关键词化回归；沿革：禁魔石→2026-10-31 关键词化
        /// →2026-11-02 指示物化→本日回归关键词。运行时 id 仍 Spellban、原子表行 6c38edaa ID 冻结沿用
        /// 随迁关键词表——同帷幕先例，更名只改中文文案）：持有者每次受到的伤害固定变为 1
        ///（战斗+非战斗同口；amount&gt;1 才触发；钳口=ApplyDamage 守护改写之后、延时保护/易损/
        /// 防护层之前）。关键词目录=GrantSpellban（GrantKeywordHandlerFactory.Specs）；2026-12-03
        /// 起效果层赋予通道已删（只走卡面本体/光环条目）。指示物
        /// SpellbanCounter 已同日退役（见 CounterRules 墓碑注释）。</summary>
        public const string Spellban = "Spellban";
        /// <summary>无实体（2026-12-03 新增，绿8 关键词表行 78d75f5e·GrantIncorporeal）：
        /// 持有者受到的**战斗伤害**为 0（效果伤害照常结算）。改写口=ApplyDamage 守护改写之后
        ///（先于巨构钳 1——战斗路径先清零，双持有按 0 收口）、延时保护/防护层之前；全免提前
        /// 出管线（击杀/吸血/系命/报复/剧毒全链不触发）。授予口=GrantIncorporeal（Specs）。</summary>
        public const string Incorporeal = "Incorporeal";
        /// <summary>绝缘体（2026-10-31，绿3 表行 764236ed）：持有单位不受指示物的效果影响——
        /// 2026-11-09 用户定案全量口径「能加，但效果无效」：①层照常落账（毒素/冻结/沉默/护甲/
        /// 圣盾/保护/失效/沉睡… UI 可见、铭刻同沾、事件报真实增量），效果判定走效果口径读数
        /// EntityEffectExtensions.GetEffectiveCounterCount（绝缘体单位=0）；②失效/沉睡=死层：
        /// 层照常落账并正常倒数，但不耗体、不拦恢复体力、不压自动/主动（SuppressRules.IsAutoSuppressed
        /// 对绝缘体恒 false，正反序一致——先失效后获绝缘同样作废）；③StatKind 属性类（攻/血/±1，
        /// 加时回写式）添加即清零=属性变化不发生（回写账目不漂移）；④System 指示物豁免；
        /// ⑤压制面限战场单位（手牌卡不拦费用指示物）；⑥生效判定=InsulatorRules.IsActive
        ///（只读本体关键词，不读压制读数——防 GetEffectiveCounterCount↔HasKeyword 递归）。</summary>
        public const string Insulator = "Insulator";
        /// <summary>病原体（2026-10-31 复活改版，绿5 表行「病原体」）：持有者**实际受到伤害**时
        /// 对伤害来源附加 1 层毒素指示物（CounterRules.ToxinCounter——来源回合末发作：
        /// 受到=层数的伤害后减半）。触发口=ApplyDamage 管线尾段（荆棘/报复关键词后、剧毒前——
        /// 实际落定才触发，完全挡住不触发；null 来源无从感染）。旧病原体（战斗伤害改写挂剧毒指示物）
        /// 2026-10-08 已退役，本位=全新语义复活（运行时 id 复用 Pathogen）。</summary>
        public const string Pathogen = "Pathogen";
        /// <summary>报复（2026-11-09 新增，红5 表行「报复」·GrantRetaliate）：持有者**实际受到伤害**
        ///（防护层后落定，同荆棘/病原体口径——完全挡住不触发）时，对伤害来源造成**等量**（=本次
        /// 实际落定量 dealt）的伤害。反噬走完整 ApplyDamage 管线（对方圣盾/护甲/坚韧照常拦截，
        /// 荆棘/病原体照常响应）；反噬期间重入门拦报复关键词——双方互带时每次原始伤害至多反弹
        /// 一次，封死等量互弹死循环（荆棘反噬仍可触发本关键词、荆棘侧生效减半天然收敛）。
        /// 自伤/null 来源/来源已死不触发（同荆棘门）；沉睡/失效期间 HasKeyword 读假=不触发。</summary>
        public const string Retaliate = "Retaliate";
        /// <summary>地牌特性（2026-09-13 英雄技能·培育）：持有者可耗 1 点体力产 1 元素（色随自身费用构成；
        /// 2026-12-25 定稿版：横置改耗体）。GameActions.TapCreatureForElement 是支付口（方法名沿用）。</summary>
        public const string LandTrait = "LandTrait";
        public const string Lifesteal = "Lifesteal";
        public const string Lifelink = "Lifelink";
        /// <summary>警戒（2026-12-25 定稿版改义）：普通攻击不消耗体力（攻而不倦）。旧「横置仍反击」作废
        ///（力竭仍反击已成通则）。</summary>
        public const string Vigilance = "Vigilance";
        /// <summary>突袭（2026-12-25 定稿版新增，红1，攻≥3）：登场回合可主动宣攻单位/建筑（角色仍待下回合）。
        /// CombatSystem 登场回合闸的例外关键词；Grant 原子行见 Phase 7 登记。</summary>
        public const string Rush = "Rush";
        /// <summary>强袭（2026-12-25 定稿版新增，红2，攻≥6）：登场回合可直攻含角色。</summary>
        public const string Assault = "Assault";
        /// <summary>重型蓄力系（2026-12-25 定稿版新增，红2，攻≥6，需蓄力 1 回合锁格预警发动）：
        /// 破建筑=对建筑击穿建筑减伤（全额伤害）；横扫=锁定格及六邻格；贯穿=锁定格直线方向。
        /// 行为口=ChargeSystem（主阶段耗体宣言→下回合己方准备阶段自动结算）。</summary>
        public const string Siege = "Siege";
        public const string Sweep = "Sweep";
        public const string Pierce = "Pierce";
        /// <summary>不可指定（2026-12-25 定稿版新增「高阶封锁」，蓝3，攻≥6）：不能被对手的效果指定——
        /// 只作用于效果候选（IsUntargetableByEffects），攻击不受限。</summary>
        public const string Untargetable = "Untargetable";
        /// <summary>重型装甲（**2026-12-26 三改**·用户定案：原「建筑减伤」关键词更名；「建筑」是卡的类型名）：
        /// **所有战场建筑固定拥有**（不占效果槽、不写入 `_keywords`、不设属性门槛、不在原子表另立 Grant 行）——
        /// 常规生物的即时普通攻击对其单次伤害钳制为 1；蓄力重击（破建筑）与效果伤害不受影响。
        /// 定价=建筑固定成本 `CardCompositionCost.BuildingArmorCost`（2.5 灰，+ 最低 1 耐久 0.5 灰 = 3 灰底盘用光）。</summary>
        public const string HeavyArmor = "HeavyArmor";
        // 潜行关键词 id "Stealth" 已删（2026-10-08 指示物化）：改走 CounterRules.StealthCounter
        //（GrantStealthHandler 挂层；指定口单源 IsHiddenFromTargeting；2026-11-02 改版后
        // 失效口=宣言攻击结算/守卫拦截/主动发动效果，实际受伤不消耗）
        /// <summary>隐密（2026-10-04，蓝5）：潜行的持续版——同不可被攻击/效果指定（指定口单源
        /// IsHiddenFromTargeting 同查），但不因宣言攻击/守卫/主动发动效果失效（失效口只消耗潜行层）、
        /// 也无「己方须另有未潜行友方单位」生效条件（2026-11-02 潜行改版后与潜行的两个差异点）。</summary>
        public const string Concealed = "Concealed";
        /// <summary>帷幕（原"嘲讽"，2026-09-13 更名定案）：只吸引**效果**目标（选择层收窄见
        /// TargetResolver.ApplyTauntRestriction）；不拦攻击——攻击侧目标强制由守卫拦截承担。
        /// 运行时 id 仍为 Taunt（更名只改中文文案，同辟邪→扰魔先例）。</summary>
        public const string Taunt = "Taunt";
        public const string FirstStrike = "FirstStrike";
        /// <summary>连击（2026-12-25 定稿版改义）：每回合可主动宣攻 2 次（CombatSystem.MaxAttacksPerTurn）。
        /// 旧「一次攻击两段伤害」作废。</summary>
        public const string DoubleStrike = "DoubleStrike";
        public const string Disarm = "Disarm";
        public const string Overwhelm = "Overwhelm";
        /// <summary>溅射（2026-11-01 新增，红3；2026-11-09 连锁改版）：战斗结算时，对对手随机单位
        /// 造成溢出的战斗伤害；溅射伤害再次溢出则连锁再溅（结算见 CombatSystem.ResolvePair）。</summary>
        public const string Splash = "Splash";
        // 复生关键词 id "Reborn" 已删（2026-10-08 指示物化）：改走 CounterRules.RebornCounter
        //（GrantRebornHandler 挂层；TryReborn 每层一次死亡替代，消耗 1 层）
        public const string Indestructible = "Indestructible";
        public const string Regeneration = "Regeneration";
        // 法术护盾关键词 id "SpellShield" 已删（2026-10-09 指示物化）：改走 CounterRules.SpellShieldCounter
        //（GrantSpellShieldHandler 挂层；ConsumeSpellShields 每层抵消一次对手效果，消耗 1 层）
        // 扰魔关键词 id "Untargetable" 已删（2026-10-13 整体退役：表行 09cb6c7b+Grant 映射+滤 token+
        // ExcludeUnselectable 检查同批删除——「不可被指名选取」语义由潜行/隐密承担）
        // 微缩/放大关键词 id 已删（2026-10-10 照抄炉石机制退役）：临时复制卡族仅余回响（普通效果 EchoCopy）
        // 回响关键词常量已删（2026-10-07 改普通效果 EchoCopy——宣言时点分支随之退役）
        /// <summary>守护（2026-11-05 简化定案）：固定保护己方角色——角色受伤改写为守护者承受（GuardianRules 实时查询；无限次直到守护者离场；单位受伤不改写）。</summary>
        public const string Guardian = "Guardian";

        // 战斗法师关键词 id "BattleMage" 2026-11-01 退役注释（原舍身 2026-10-30 改版；表行 c3112c0b
        // 已删，Grant 映射/散射改写/战报播报同批注释）：
        // public const string BattleMage = "BattleMage";

        /// <summary>狩猎（2026-11-01 新增，绿3 表行 6eaa0d3f；2026-11-14 重做；2026-11-15 改目标）：
        /// 回合结束时，持有单位**不管体力态**（有体力闸已删——体力的也强行出击），**自动攻击防守方
        /// 生命值最少的目标**（生物与角色一起按当前生命取最低——同血角色优先，生物同血取战场序最左；
        /// 建筑等无生命耐久体不参与，CanAttackTarget 口径）；本次战斗击杀防守方任一单位（直杀/溅射/
        /// 碾压同认，击杀角色不算）则恢复体力自身（恢复体力）。攻击不吃体力代价（出击不改变自身体力态），
        /// 战斗计算/事件链与普通攻击同口径。
        /// 触发口=CombatSystem.ResolveHuntAttacks（GameCore.OnTurnEnded 系统区首位显式调，
        /// 同步结算无守卫响应窗口——同毒素回合末伤害先例，不入栈）。</summary>
        public const string Hunt = "Hunt";

        // ---- 一次性关键词概念已彻底删除（2026-09-08 定案：错误设计）----
        // 关键词都是持续性特征，无「一次性生效后消失/重新入场刷新」的说法：
        // · 冲锋/突袭：改由卡的登场效果表达（OnPlay+激励自己恢复体力，突袭另自上紊乱指示物
        //   作代价减费——见 CostDerivationService 的 Self 紊乱对冲）；
        // · 「生效后移除」型（圣盾/复生/潜行/法术护盾）：2026-10-08 起指示物化（法术护盾 10-09 收官）——
        //   每层一份、事件消耗 1 层（CounterRules 四常量），关键词族不再有消耗型成员。

        /// <summary>
        /// 突袭紊乱指示物名（衰退类，2026-10-08 层即持续定案）：持有期间不能以玩家为目标
        /// （攻击与效果发动同口径）；层=剩余回合，持有者回合末 −1、归零解除。
        /// 来源：突袭的登场效果自上（代价减费），或紊乱原子直接施加给敌方（长档=多层数，
        /// 长档紊乱 id 已并入本 id——教学 15 层即 15 回合）。
        /// </summary>
        public const string RushSicknessCounter = "RushSickness";
        // 长档紊乱 id "RushSicknessSustained" 已删（2026-10-08 层即持续统一：同一机制不同量，并入 RushSickness）

        /// <summary>是否处于突袭紊乱（负面指示物存在期间不能以玩家为目标；持有者回合末逐层倒数）。
        /// 效果口径读数（2026-10-31 绝缘体裁定）：紊乱层对绝缘体单位不生效。</summary>
        public static bool HasRushSickness(Entity entity)
            => entity is Card c && c.GetEffectiveCounterCount(RushSicknessCounter) > 0;

        // ==================== 关键词轨别台账（三轨制定案 2026-09-09） ====================

        // 净化豁免名单（PurgeProtectedKeywords）已随 2026-10-13 神佑删除退役——
        // 名单唯一成员神佑（净化抗性，2026-09-09 定案）不复存在，净化无豁免词。

        /// <summary>
        /// 换区清关键词（与 CounterRules.ClearAll 同口）：移除 Temp 轨授予。
        /// 由 ZoneContainer.OnCardMoved 调用（同受发动区豁免约束），且须在变形解除
        ///（RestoreIfMorphed——2026-10-13 起由 ClearAll 清变形指示物驱动）之后执行
        /// （否则变形快照恢复会把已清的临时层复活）。
        /// </summary>
        public static void ClearZoneKeywords(Entity entity)
            => RemoveGrants(entity, g => g.Lane == KeywordLane.Temp);

        /// <summary>
        /// 净化清关键词（净化语义重定义 2026-09-09：净化=变回生物原有状态）：
        /// 保留 Printed（卡面本体）与 Setting（设置类视同本体——设置后即「原本属性效果」）；
        /// 清除 Temp / Status 轨（GrantedPermanent 车道已删 2026-10-08，运行时无写入者；
        /// 豁免名单已随 2026-10-13 神佑删除退役）。
        /// 与 CounterRules.PurgeAll（指示物全清）配套，由 PurifyHandler 调用。
        /// </summary>
        public static void PurifyKeywords(Entity entity)
            => RemoveGrants(entity, g => g.Lane != KeywordLane.Printed
                                      && g.Lane != KeywordLane.Setting);

        /// <summary>
        /// 入场刷新（2026-09-09 定案；2026-10-08 不叠加改单份）：**真实入场**时对 Printed 轨做
        /// 卡面差集补齐——卡面（CardData.Keywords）有而该实例 Printed 轨没有的关键词补回一份
        ///（卡面重复同名=单份，不叠加）；**指示物化印刷项**（圣盾/复生/潜行/法术护盾——2026-10-08/09）
        /// 不走台账，层数=0 时补 1 层对应指示物（生效自减档换区不清——未消耗层跨区保留，>0 不补防重复；
        /// 消耗归零后经真实入场恢复卡面份）。
        ///
        /// 挂载红线：只挂在 TryMoveToBattlefield / TryAddToBattlefield 统一出口（真换区才算入场）——
        /// · 复生（TryReborn）是死亡替代原地留场，不经出口 → 消耗掉的复生层不会自我补回（无无限复生）；
        /// · 控制权变更（ChangeControl）走容器直移 + 补发 CardPutToBattlefieldEvent——
        ///   ⚠ 因此**绝不能**把刷新挂到 CardPutToBattlefieldEvent 事件上（偷取不刷新消耗项）。
        ///
        /// 差集安全性：Printed 轨已无消耗型移除（法术护盾 2026-10-09 指示物化后清零）；
        /// 圣盾/复生/潜行/法术护盾走指示物差集（层数>0 判断）；净化保留本体、无任何效果可剥
        /// Printed——差集补回的必然只是被消耗项。
        /// </summary>
        public static void RefreshPrintedKeywordsOnEntry(Card card)
        {
            if (card == null) return;
            var face = (card as CardWrapper)?.GetData()?.Keywords;
            if (face == null || face.Count == 0) return;

            foreach (var kw in face.Distinct())
            {
                if (string.IsNullOrEmpty(kw)) continue;

                // 指示物化印刷项（2026-10-08 圣盾/复生/潜行；10-09 法术护盾）：补 1 层指示物
                //（Distinct 单份；消耗后层数=0 才需补）
                if (kw == CounterRules.DivineShieldCounter
                    || kw == CounterRules.RebornCounter
                    || kw == CounterRules.StealthCounter
                    || kw == CounterRules.SpellShieldCounter)
                {
                    if (card.GetCounterCount(kw) > 0) continue;
                    int actualDelta = card.AddCounters(kw, 1);
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = card,
                        CounterType = kw,
                        Amount = actualDelta,
                        Source = null,
                    });
                    continue;
                }

                bool printedHeld = false;
                foreach (var g in card._keywordGrants)
                    if (g.Keyword == kw && g.Lane == KeywordLane.Printed) { printedHeld = true; break; }

                if (printedHeld) continue;
                card.AddKeyword(kw, KeywordLane.Printed); // 差集补齐单份（取代制口径内全轨唯一——若现挂 Setting/Temp 份即被此 Printed 份取代）
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = card,
                    Keyword = kw,
                    Detail = "入场刷新：补回卡面本体关键词（消耗项随真实入场恢复）"
                });
            }
        }

        /// <summary>
        /// 台账移除核心：按谓词撤掉授予条目，随后同步 _keywords——
        /// 某关键词的授予条目被清空后（无任何轨再持有）才移除其本体占用。
        /// 注意：无台账条目的关键词（重连还原/直加）不在清除面内——保守视同本体。
        /// </summary>
        private static void RemoveGrants(Entity entity, Func<KeywordGrant, bool> predicate)
        {
            if (entity == null || entity._keywordGrants.Count == 0) return;
            var affected = entity._keywordGrants.Where(predicate).Select(g => g.Keyword).Distinct().ToList();
            if (affected.Count == 0) return;
            entity._keywordGrants.RemoveAll(g => predicate(g));
            foreach (var kw in affected)
            {
                // 不叠加定案（2026-10-09 全轨取代）：条目清空即移除本体占用
                //（全轨唯一下无「其余轨仍在」；此兜底检查仅服务旧档多份残留）
                if (entity._keywordGrants.All(g => g.Keyword != kw))
                    entity._keywords.RemoveAll(k => k == kw);
            }
        }

        // ==================== 生效次数闸已退役（2026-10-08 坚韧指示物化） ====================
        // 唯一消费者是坚韧关键词减伤；坚韧改挂 ToughnessCounter 层后（消耗语义 2026-10-09 起为
        // 生效自减——拦减后层数减半，非「天然无限次」），
        // 台账 Limit/值求和/每回合次数闸整链删除（Guardian 2026-10-08 配对制已先行作废其记账）。

        /// <summary>
        /// 统一伤害结算入口（兼容 facade，2026-11-09《伤害管线与循环链接口草案》Phase 1：
        /// 抽接口、不换实现）：只经 DamageResolverRegistry 选解析器并转交，默认恒
        /// LegacyDamageResolver → ApplyDamageLegacy（原实现整段平移，行为零漂移）；
        /// Chain 路径（DamagePipeline/Aftermath/DamageChain）由后续阶段经 Registry
        /// opt-in 接入——facade 不写规则、不写关键词分支。guardRerouted=true 是旧守护
        /// 递归专用语义（Chain 路径将由 RedirectPolicy 承担），只有 Legacy 有，直接短路；
        /// 外部调用面恒 false。结算口径与段序见 ApplyDamageLegacy（KeywordRules.Damage.cs）。
        /// </summary>
        public static int ApplyDamage(Entity source, Entity target, int amount, bool isCombat, bool guardRerouted = false)
        {
            if (guardRerouted)
                return ApplyDamageLegacy(source, target, amount, isCombat, guardRerouted: true);

            var request = new CardCore.Damage.DamageRequest
            {
                Source = source,
                Target = target,
                Amount = amount,
                Kind = isCombat ? CardCore.Damage.DamageKind.Combat : CardCore.Damage.DamageKind.Effect,
                Tags = CardCore.Damage.DamageTags.None,
            };
            return CardCore.Damage.DamageResolverRegistry.For(source, target).Resolve(request).Dealt;
        }

        // 改写施加共用口（ApplyRewriteCounter）与战斗改写审计文案（CombatRewriteDetail）已删
        //（2026-10-15 毒刺/冰晶整体退役——仅有的两个 case 随关键词清除；改写链当时仅余的舍身
        //（2026-10-16 关键词化，2026-10-30 改版为战斗法师）亦于 2026-11-01 整段退役，散射块退役记录见
        // KeywordRules.Damage.cs 文件尾——伤害改写链现已无成员）。

        // ShouldTap 已删（2026-12-25 定稿版体力规则：生物不再横置——攻击/发动代价=体力，
        // 见 StaminaRules / CombatSystem.AttackStaminaCost）

        /// <summary>
        /// 复生结算（死亡替代定案；2026-10-08 指示物化）：死亡时的离场效果被替代——不进除外区、不离场，
        /// 生命值变成 1，消耗 1 层复生指示物（多层=多次死亡替代）。
        /// Entity 级（2026-10-19 角色复生）：卡牌由死亡路径（SBA 零防御 / 摧毁效果）送墓前调用；
        /// 角色由 SBA ExecuteZeroLife 宣判前消耗——归零回 1 血、不发 RoleDeathEvent。
        /// 复生体力平衡阀已退役（2026-10-19）：与「入场即可用」口径统一，回场即可用。
        /// </summary>
        public static bool TryReborn(Entity entity)
        {
            int layers = entity?.GetEffectiveCounterCount(CounterRules.RebornCounter) ?? 0;
            if (layers <= 0) return false;

            entity.AddCounters(CounterRules.RebornCounter, -1);
            if (entity is Card card)
            {
                card._life = 1;
                if (card._maxLife < 1) card._maxLife = 1;
                card.IsAlive = true;
            }
            else if (entity is Player role)
            {
                int oldLife = role.Life;
                role.Life = 1;
                if (role.MaxHealth < 1) role.IncreaseMaxHealth(1 - role.MaxHealth); // 上限地板，镜像生物 maxLife
                // Player.Life 是裸属性无事件——手动播报驱动生命柱/UI 刷新（与 ApplyDamage 落血口径一致）
                EventManager.Instance.Publish(new LifeChangeEvent
                {
                    Player = role,
                    OldLife = oldLife,
                    NewLife = role.Life
                });
            }
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = entity,
                Keyword = CounterRules.RebornCounter,
                Detail = $"复生：死亡替代——生命变 1 留场（不进墓；余 {layers - 1} 层）"
            });
            return true;
        }

        /// <summary>
        /// 法术护盾结算（2026-10-09 指示物化，表行 7270df35）：目标列表中带护盾的对手随从——
        /// 该效果对其无效（移出目标）并消耗 1 层法术护盾指示物（多层=多次抵消）。
        /// 在效果执行前置过滤（候选/查询阶段不消耗——只在真正执行时挡）。
        /// </summary>
        public static void ConsumeSpellShields(List<Entity> targets, Entity source)
        {
            if (targets == null || targets.Count == 0) return;
            var sourceController = source?.GetController();

            for (int i = targets.Count - 1; i >= 0; i--)
            {
                if (!(targets[i] is Card shielded)) continue;
                var targetController = shielded.GetController();
                if (sourceController == null || targetController == null || sourceController == targetController)
                    continue;
                int layers = shielded.GetEffectiveCounterCount(CounterRules.SpellShieldCounter);
                if (layers <= 0) continue;

                shielded.AddCounters(CounterRules.SpellShieldCounter, -1);
                targets.RemoveAt(i);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = shielded,
                    Keyword = CounterRules.SpellShieldCounter,
                    Detail = $"法术护盾使效果对其无效（消耗 1 层，余 {layers - 1} 层）",
                    Source = source
                });
            }
        }
    }
}
