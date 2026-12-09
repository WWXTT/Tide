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
        /// 伤害管线（效果 TakeDamage 与战斗 CombatSystem 两条路径都经 ApplyDamage）：
        /// 替代引擎（光环层）→ 圣盾指示物（每层挡一次任意伤害，消耗 1 层）→
        /// 临时护甲指示物（2026-12-03 新增：逐点吸收，先于永久护甲——易逝资源先花；
        /// 2026-12-04 起对手回合末全部移除）→ 护甲指示物（逐点吸收）→ 坚韧指示物（每层 −1，生效后层数减半）→ 落血；
        /// 吸血（恢复随从自身）/系命（回复角色）→ 荆棘指示物（2026-10-16 新增、2026-11-09 改名
        /// 原「报复」：受伤落定后对来源反噬=层数的伤害、生效后减半——先减半再反击，互带几何衰减防互弹）
        /// → 报复关键词（2026-11-09 新增：受伤落定后对来源反噬等量伤害——反噬期间重入门拦截，
        /// 互带时每次原始伤害至多反弹一次）
        /// → 病原体关键词（2026-10-31 复活改版：受伤落定后对来源附加 1 层毒素）。
        /// 【穿透伤害已删（2026-10-31 定案）】「绕过防护」的生态位由既有的生命值上限降低
        ///（LifeDown——非伤害路径直降上限，天然不经防护层）承担，伤害族不再分穿透档。
    /// 【剧毒 Venom】2026-10-08 指示物转关键词（落定追加式）：受到其战斗伤害的生物在结算后被消灭
    ///（见管线尾部 TryKill 消灭口径；对角色照常落血）。
    /// 事件链统一在管线尾部按时序发布：DamageEvent（触发器）→ CombatDamageEvent（战斗）→
    /// LifeChangeEvent（角色）→ 吸血/系命（伤害的后果）。
    /// 生命流失（LifeLoss 类）不经此管线——圣盾/护甲不挡流失。
    /// </summary>
    public static class KeywordRules
    {
        /// <summary>报复关键词（Retaliate）反噬重入门：反噬造伤期间拦一切报复关键词触发——
        /// 等量反弹若再触发报复=无限互弹，置位封死（荆棘反噬不经此门，其生效减半天然收敛）。</summary>
        [ThreadStatic] private static bool _retaliateBounceGuard;

        /// <summary>护甲指示物名（AddArmor 原子写入，伤害先扣）</summary>
        public const string ArmorCounter = "Armor";

        /// <summary>临时护甲指示物名（AddTempArmor 原子写入，2026-12-03 新增）：与护甲同吸收口径
        ///（逐点吸收、每层 1 点、吸收即消耗），但在**对手回合结束全部移除**（2026-12-04 用户定案，
        /// TickPolicy=OpponentTurnEndRemove——CounterRules.OnTurnEnd ②c 块，结算非回合方实体；持有者
        /// 自己的回合末不动）；Exception 生效自减档（换区不清）。防护层序=先临时后永久。
        /// 禁疗令同拦（2026-12-03）：受影响方正量投放与护甲同收（EntityEffectExtensions.AddCounters 咽喉）。</summary>
        public const string TempArmorCounter = "TempArmor";

        /// <summary>
        /// 冻结指示物名（衰退类，2026-10-08 层即持续定案）：冻结 = 强制横置（一次性动作）
        /// + 负面指示物——层=剩余回合，持有者回合末 −1、归零解除；持有期间无法重置（BlocksUntap）。
        /// 不修改回合规则（回合开始横置重置照常）。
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
        // 战斗伤害改写链已清零——战斗法师（原舍身）2026-11-01 退役注释（常量与 ApplyDamage 散射块见下文
        // 注释段；表行 c3112c0b 已删）；毒素/冻结指示物由各自施加原子独立保留。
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
        /// 层照常落账并正常倒数，但不横置、不拦重置、不压自动/主动（SuppressRules.IsAutoSuppressed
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
        /// <summary>地牌特性（2026-09-13 英雄技能·培育）：持有者可横置产 1 元素（色随自身费用构成）。
        /// GameActions.TapCreatureForElement 是横置口。</summary>
        public const string LandTrait = "LandTrait";
        public const string Lifesteal = "Lifesteal";
        public const string Lifelink = "Lifelink";
        public const string Vigilance = "Vigilance";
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
        public const string DoubleStrike = "DoubleStrike";
        public const string Disarm = "Disarm";
        public const string Overwhelm = "Overwhelm";
        /// <summary>溅射（2026-11-01 新增，红3；2026-11-09 连锁改版）：战斗结算时，对对手随机单位
        /// 造成溢出的战斗伤害；溅射伤害再次溢出则连锁再溅（结算见 CombatSystem.ResolvePair）。</summary>
        public const string Splash = "Splash";
        /// <summary>暴击（2026-11-09 新增，红5 表行「暴击」879fe2c2）：持有者造成的**战斗伤害**翻倍——
        /// 改写口=ApplyDamage 延时保护之后、防护层之前（圣盾/护甲/坚韧吸收的是翻倍后的量；
        /// 效果伤害不吃暴击；反击/碾压溅射同为战斗伤害，各发独立翻倍）。</summary>
        public const string Crit = "Crit";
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
        /// 回合结束时，持有单位**不管横置态**（未横置闸已删——横置的也强行出击），**自动攻击防守方
        /// 生命值最少的目标**（生物与角色一起按当前生命取最低——同血角色优先，生物同血取战场序最左；
        /// 结界等无生命耐久体不参与，CanAttackTarget 口径）；本次战斗击杀防守方任一单位（直杀/溅射/
        /// 碾压同认，击杀角色不算）则重置自身（解除横置）。攻击不吃横置代价（出击不改变自身横置态），
        /// 战斗计算/事件链与普通攻击同口径。
        /// 触发口=CombatSystem.ResolveHuntAttacks（GameCore.OnTurnEnded 系统区首位显式调，
        /// 同步结算无守卫响应窗口——同毒素回合末伤害先例，不入栈）。</summary>
        public const string Hunt = "Hunt";

        // ---- 一次性关键词概念已彻底删除（2026-09-08 定案：错误设计）----
        // 关键词都是持续性特征，无「一次性生效后消失/重新入场刷新」的说法：
        // · 冲锋/突袭：改由卡的登场效果表达（OnPlay+激励自己解除横置，突袭另自上紊乱指示物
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
        /// 外部调用面恒 false。结算口径与段序见 ApplyDamageLegacy。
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

        /// <summary>
        /// 统一伤害结算：修正并施加伤害，返回实际造成的伤害量。
        /// 只改状态不发事件——DamageEvent/CombatDamageEvent 等由调用方按路径发布。
        /// （穿透档已删 2026-10-31：一切伤害照走防护层；绕过伤害的需求走 LifeDown 降上限。）
        /// dealt 口径（2026-10-31 阶段B）：实际扣除的生命/耐久——生命锁钳后、防护层与改写之后、
        /// 满血溢出概念之前；角色与单位同式，结界=实际扣掉的耐久。DamageEvent/吸血/系命/报复/剧毒
        /// 与返回值统一按 dealt 结算，不再用钳前 amount（生命锁兜住时五者全按 0）。
        /// </summary>
        /// <remarks>2026-11-09 草案 Phase 1：原 ApplyDamage 实现整段平移改名，由 facade 经
        /// LegacyDamageResolver 转入。迁移红线（草案 §7.1）：内部自递归（守护改写/荆棘/报复）
        /// 必须直调本方法、不经 facade——否则旧卡会一半 Legacy、一半 Chain，行为不可预测。</remarks>
        public static int ApplyDamageLegacy(Entity source, Entity target, int amount, bool isCombat, bool guardRerouted = false)
        {
            if (amount <= 0 || target == null || !target.IsAlive) return 0;

            // 取证（2026-10-17 反击丢失排查）：伤害管线入口快照（DealCombatDamage 之后、替代引擎之前）
            CardCore.GameActions.Crumb($"CF-apply src={(source as Card)?.ID ?? (source as Player)?.Name} tgt={(target as Card)?.ID ?? (target as Player)?.Name} amt={amount} combat={isCombat}");

            // 规则修改类效果（OCP）：伤害实例先经替代引擎取最终值（如伤害封顶），再走关键词管线。
            // 替代效果经 GameCore.ReplacementEngine 注册（状态无关、实时查询光环），本管线不点名任何具体系统。
            // 2026-10-04：替代件可改写**承受者**（Target）——血偿仪典「己方回合角色受伤→对手承担」先例；
            // 改写后整条管线（防护层/落血/事件链）按新承受者走，DamageEvent 发布也用新目标。
            var routedEvent = new DamageEvent { Source = source, Target = target, Amount = amount };
            var engine = CardCore.GameCore.Instance?.ReplacementEngine;
            if (engine != null)
            {
                if (engine.CheckReplacements(routedEvent).GetFinalEvent() is DamageEvent final)
                {
                    amount = final.Amount;
                    if (final.Target != null && !ReferenceEquals(final.Target, target))
                        target = final.Target; // 替代件改写承受者（血偿转嫁）
                }
                if (amount <= 0) return 0;
            }

            // 守护改写（2026-11-05 简化定案，替代 2026-10-08 配对制/更早箭头光环/扫场护角色形态）：
            // 固定保护己方角色——角色受伤改写为该侧守护者承受（GuardianRules.FindGuardian 实时扫描
            // 持有者——存活/在场/未被压制；无限次直到守护者死亡/离场，次数闸对守护作废；单位受伤
            // 不改写）。单跳（guardRerouted 防链式改写）；替代路由之后、易损/防护层之前；
            // 守卫者承受时自身防护层照走（递归收口）。
            if (!guardRerouted)
            {
                var guardian = GuardianRules.FindGuardian(target);
                if (guardian != null && !ReferenceEquals(guardian, target))
                {
                    // §11.2.1 OnTargeted 白名单（计入不压——守护是静态规则，过载不拦改写；只计数）
                    CardEffectBudget.CommitKeyword(guardian);
                    if (CardCore.GameCore.Instance != null)
                        CardCore.GameCore.Instance.PublishEvent(new KeywordAppliedEvent
                        {
                            Target = target,
                            Keyword = Guardian,
                            Detail = $"守护改写：{EffectText.Name(target)} 受到的伤害转由 {EffectText.Name(guardian)} 承受",
                            Source = guardian,
                        });
                    return ApplyDamageLegacy(source, guardian, amount, isCombat, guardRerouted: true);
                }
            }

            // 无实体（2026-12-03 新增关键词，绿8 表行 78d75f5e）：受到的**战斗伤害**固定为 0
            //（效果伤害照常）。位于巨构钳 1 之前（战斗路径先清零，双持有按 0 收口）、守护改写
            // 之后（守护者承受的原额不经本口——落到守护者头上时按守护者自己的关键词判定）。
            // 全免提前出管线：击杀/吸血/系命/报复/剧毒全链不触发（同全免护盾口径）。
            if (isCombat && amount > 0 && target.HasKeyword(Incorporeal))
            {
                EventManager.Instance.Publish(new KeywordAppliedEvent
                { Target = target, Keyword = Incorporeal, Detail = "无实体：受到的战斗伤害为 0", Source = source });
                return 0;
            }

            // 破败仪典（2026-11-09 新增；2026-12-03 改版：护甲转易损退役，改为战斗伤害转易损）：
            // 受光环影响一方的单位与角色**受到的战斗伤害**全转换为等量易损指示物（不落生命损失）。
            // 位置=无实体之后（无实体先清零→已为 0 不转换）、巨构钳 1 之前（转换提前出管线，钳 1
            // 不再沾战斗路径）；守护改写之后——守护者承受的原额按守护者自己侧的光环判定（同无实体口径）。
            // 全转换提前出管线：护甲/圣盾/坚韧不消耗、易损层不放大不消耗，击杀/吸血/系命/报复/剧毒
            // 全链不触发（同无实体/全免口径）；效果伤害照常结算（照吃易损放大+生效后全移）。
            // 转换投放走 AddCounters 递归咽喉（铭刻 +1 照沾；绝缘体不拦易损层；带自动效果结界闸照拦）。
            if (isCombat && amount > 0)
            {
                var decaySide = target is Player decayPlayer ? decayPlayer
                    : (target as Card)?.GetController() ?? (target as Card)?.GetOwner();
                if (decaySide != null && RuleAuraSystem.ScopeHits(RuleAuraComponents.ArmorDecay, decaySide))
                {
                    int decayConverted = target.AddCounters(CounterRules.VulnerableCounter, amount, source);
                    if (decayConverted > 0)
                        EventManager.Instance.Publish(new CounterChangedEvent
                        {
                            Target = target,
                            CounterType = CounterRules.VulnerableCounter,
                            Amount = decayConverted,
                            Source = source,
                        });
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = target,
                        Keyword = RuleAuraComponents.ArmorDecay,
                        Detail = $"破败光环：{EffectText.Name(target)} 受到的战斗伤害 {amount} 点全转换为等量易损（不落生命损失）",
                        Source = RuleAuraSystem.CarrierOf(RuleAuraComponents.ArmorDecay),
                    });
                    return 0;
                }
            }

            // 巨构（原无实体，2026-12-03 更名+关键词化回归；沿革：禁魔石→2026-10-31 关键词化→
            // 2026-11-02 指示物化→本日回归关键词，表行 6c38edaa ID 冻结随迁关键词表）：
            // 持有期间每次受到的伤害固定变为 1——战斗+非战斗同口。守护改写**之后**生效：伤害真正落到
            // 持有者头上才钳 1（守护者承受的仍是原额，不沾持有者减免）；替代引擎之后（伤害封顶类替代件
            // 先算，本口后钳）。关键词全轨取代不叠加；沉睡/失效期间 HasKeyword 读假=不生效。
            // 钳后照走延时保护/暴击翻倍/防护层/易损放大/落血（易损在防护层后放大剩余量，可把 1 抬回——
            // 层效果照计；护甲/圣盾照常吸收钳后余量。改写类与旧禁魔石归零同口径，非防护层）。
            if (amount > 1 && target.HasKeyword(Spellban))
            {
                amount = 1;
                EventManager.Instance.Publish(new KeywordAppliedEvent
                { Target = target, Keyword = Spellban, Detail = "巨构：受到的伤害固定为 1", Source = source });
            }

            // 延时保护（2026-10-30 指示物化，GrantProtection 原子族——读护盾指示物层改写）：
            // 守护改写之后、暴击翻倍/防护层之前——HalveShield=ceil(amount/2)、NullShield=0（全免提前出管线：
            // 击杀/吸血/系命/报复/剧毒全链不触发）。
            // LifeFloor（生命锁）不在此口——落血位钳（本方法 Player 分支与 LifeLossHandler 同口）。
            amount = ProtectionRules.ModifyDamage(target, amount);
            if (amount <= 0) return 0;

            // 0. 暴击（2026-11-09 新增，红5 表行「暴击」879fe2c2）：来源造成的**战斗伤害**翻倍——
            //    延时保护之后、防护层之前（圣盾/护甲/坚韧吸收的是翻倍后的量；效果伤害不吃暴击；
            //    反击/碾压溅射同为战斗伤害，各发独立翻倍）。本口接 2026-11-09 易损移位后空出的
            //    数值修正臂（防护层前）。§11 高危关键词：过载不触发（结算后计）。
            if (isCombat && source != null && source.HasKeyword(Crit) && CardEffectBudget.KeywordAllowed(source))
            {
                amount *= 2;
                CardEffectBudget.CommitKeyword(source);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = source,
                    Keyword = Crit,
                    Detail = $"暴击：战斗伤害翻倍 → {amount} 点",
                    Source = source
                });
            }

            ApplyPreventionLayers(source, target, ref amount);
            if (amount <= 0) return 0;

            // 0.5 易损指示物（2026-10-09 生效自减定案；2026-11-09 双改版：①生效后全部移除，不再减半
            //     ②移防护层**之后**——完全挡住（圣盾/护甲/坚韧/免疫盾全免）不放大、不消耗层；
            //    部分吸收 → 剩余量 +层数放大（圣盾/护甲吸收的是放大**前**的量——护甲先吸再放大，
            //    与移位前终值相等；全挡是唯一行为差异点）。
            //    破败仪典的「生效后全移」覆盖口随全移改版退役；2026-12-03 光环改版为战斗伤害转易损
            //    （转换在管线头部提前出，不进本易损放大步——只有效果伤害与未受光环方的战斗伤害会吃到放大）。
            int vulnerable = target.GetEffectiveCounterCount(CounterRules.VulnerableCounter);
            if (vulnerable > 0)
            {
                amount += vulnerable;
                int vulnUsed = target.AddCounters(CounterRules.VulnerableCounter, -vulnerable);
                // 全移除补 CounterChangedEvent（2026-11-13 A2：易损生效后全移——层变化此前无结构化事件）
                if (vulnUsed != 0)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = target,
                        CounterType = CounterRules.VulnerableCounter,
                        Amount = vulnUsed,
                        AfterNote = $"放大 +{vulnerable} 后全移",
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = CounterRules.VulnerableCounter,
                    Detail = $"易损放大 +{vulnerable} 点（生效后全部移除）",
                    Source = source
                });
            }

            //（毒刺/冰晶关键词改写已随 2026-10-15 整体退役删除；梦魇 2026-10-13、病原体 2026-10-08 先后退役；
            //  剧毒=落定追加式消灭，见管线尾部。）
            // ==== 战斗法师散射改写 2026-11-01 退役注释（整段停用；表行 c3112c0b/枚举位/授予映射/常量同批）====
            // 原口径：战斗伤害改写在**防护层之后、落血之前**——只有"将要成功造成的伤害"才改写
            //（圣盾/护甲/坚韧完全挡住不触发；部分吸收后仍有剩余→剩余改写，不再落血）；持有者造成战斗
            // 伤害时原目标免受，改为对随机目标（对方存活战场单位+对方角色，逐发独立抽取重取候选——
            // 中途死亡出局、对手全灭即余发空转；随机绕过潜行/不经帷幕收窄——与组合层 RandomTarget
            // 绕选择口径一致）造成 1 点**效果伤害**、重复发动次数=自身攻击力（GetPower 含光环成分，散射时活读）。
            // 散射=非战斗路径递归（不再触发战斗法师；被无实体钳 1——单发本就 1 点=无感/走易损与防护层）；
            // 改写只对活体/角色的原目标生效——无生命单位（结界）受击走耐久管线跳过改写（攻击结界不被散射化为无效）；
            // 持有者沉睡/被「失效」（原缄默，2026-10-31 改名）压制时不改写（战斗伤害照常结算——
            // 原 FindVictim 活性校验内联；2026-10-31 沉睡并入统一压制口 SuppressRules）。
            // if (isCombat && source != null && source.IsAlive
            //     && !(target is Card rwCard && rwCard.IsNonLivingUnit())
            //     && source is Card mageCard
            //     && mageCard.HasKeyword(BattleMage)
            //     && !SuppressRules.IsAutoSuppressed(mageCard)) // 沉睡/失效=自动效果压制口（2026-10-31 并口）
            // {
            //     var foe = mageCard.GetController()?.Opponent;
            //     int hits = Math.Max(0, mageCard.GetPower());
            //     var zm = CardCore.GameCore.Instance?.ZoneManager;
            //     int scattered = 0;
            //     for (int i = 0; i < hits; i++)
            //     {
            //         var pool = new List<Entity>();
            //         if (foe != null)
            //         {
            //             if (zm != null)
            //                 foreach (var c in zm.GetCards(foe, Zone.Battlefield))
            //                     if (c != null && c.IsAlive) pool.Add(c);
            //             if (foe.IsAlive) pool.Add(foe);
            //         }
            //         if (pool.Count == 0) break;
            //         ApplyDamage(mageCard, pool[GameRng.Next(0, pool.Count)], 1, isCombat: false);
            //         scattered++;
            //     }
            //     EventManager.Instance.Publish(new KeywordAppliedEvent
            //     {
            //         Target = mageCard,
            //         Keyword = BattleMage,
            //         Detail = $"战斗法师：{EffectText.Name(mageCard)} 的战斗伤害化作 {scattered} 道魔法弹（原目标免受 {amount} 点）",
            //         Source = mageCard,
            //     });
            //     return 0;
            // }

            // 4. 落血（Card 到 0 标记死亡；Player 直接扣）。
            //    死亡决策走决策表（当前无护盾拦 DamageLethal；复生/落墓由 SBA 泵自发连锁处理）。
            //    死亡归因（2026-09-07）：伤害来源随尸体留档，SBA 送墓时经 TryKill 上 CardDestroyEvent。
            //    三轨制（2026-09-09）：归零判定按**有效生命**（_life + 连接光环加成）——
            //    生命光环垫着的单位要先吃穿光环加成才死；断链回落由 SBA 收尾。
            int oldLife = (target as Player)?.Life ?? 0; // 生命变化播报用
            int dealt = 0; // 实际扣除量（2026-10-31 阶段B）：事件链/吸血/系命/报复/剧毒/返回值统一口径
            if (target is Card card)
            {
                // 无生命单位（战场结界，2026-10-02 定案）：伤害不落血——受击按伤害**全额**扣耐久
                //（2026-10-16 撤「有效伤害钳 1」：战斗/法术伤害同口径，与替代/防护层串行：
                // 完全挡住=不受击）；归零直送墓在 LoseDurability 内收口（Smashed 直毁，
                // 不经死亡决策表；超扣按剩余钳 0）。dealt=耐久层实际扣掉量（2026-10-31 阶段B）。
                if (card.IsNonLivingUnit())
                {
                    int durBefore = card.GetCounterCount(CounterRules.DurabilityCounter);
                    //（场地受伤固定 1 耐久特判已删——2026-12-03「场地不再单独特殊加巨构效果」定案：
                    //  场地与普通无生命单位同口径**全额**扣耐久；要减伤走卡面印刷巨构/无实体关键词
                    //（印刷轨 Printed 不经场地关键词闸，场地特殊化闸只拦 Temp/Setting/光环投递）。）
                    CounterRules.LoseDurability(CardCore.GameCore.Instance, card, amount,
                        isCombat ? "战斗伤害" : "效果伤害");
                    dealt = Math.Max(0, durBefore - card.GetCounterCount(CounterRules.DurabilityCounter));
                }
                else
                {
                    int cardLifeBefore = card._life;
                    card._life -= amount;
                    // 生命锁（2026-10-29 阶段3b Floor 档）：单位落血同口钳——生命不低于 1
                    //（钳后致死判定自然不过；只钳生命，不拦消灭/摧毁——非落血路径）
                    int cardLocked = ProtectionRules.ClampLife(card, card._life);
                    if (cardLocked != card._life)
                    {
                        card._life = cardLocked;
                        EventManager.Instance.Publish(new KeywordAppliedEvent
                        {
                            Target = card,
                            Keyword = "延时保护",
                            Detail = $"生命锁：{EffectText.Name(card)} 生命值锁定不低于 1",
                            Source = source
                        });
                    }
                    dealt = Math.Max(0, cardLifeBefore - card._life);
                    int auraLife = GameBoard.LinkAuraSystem.GetLifeBonus(card);
                    if (card._life + auraLife <= 0)
                    {
                        card._life = 0;
                        // 护盾×DamageLethal 拦截分支已删（2026-10-13）：矩阵自神佑删除后不含
                        // DamageLethal 列，IsShielded 恒 false——死分支清除；未来若重开该列须恢复此判定。
                        card._pendingDeathCause = DeathCause.DamageLethal;
                        card._pendingDeathSource = source;
                        card.IsAlive = false;
                    }
                }
            }
            else if (target is Player player)
            {
                player.Life -= amount;
                // 生命锁（2026-10-29 阶段3b Floor 档）：落血后生命不低于 1（战斗/效果两路同口；
                // LifeLoss 流失在 LifeLossHandler 同口钳）——只钳生命，不拦消灭/摧毁（非落血路径）。
                int locked = ProtectionRules.ClampLife(player, player.Life);
                if (locked != player.Life)
                {
                    player.Life = locked;
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = player,
                        Keyword = "延时保护",
                        Detail = $"生命锁：{EffectText.Name(player)} 生命值锁定不低于 1",
                        Source = source
                    });
                }
                dealt = Math.Max(0, oldLife - player.Life);
            }

            // 潜行受伤失效口已删（2026-11-02 改版）：实际受到伤害不再消耗潜行层——失效口=
            // 宣言攻击结算 / 守卫拦截 / 主动发动效果三处（触发式效果豁免；见 CombatSystem 的
            // ResolveAttackResolution / ResolveGuardDeclaration 与 EffectExecutionEngine.ExecuteAsync）。
            // 史：2026-10-04 弱化定案引入受伤口（实际落定口径、逐份撤），2026-11-02 用户改版退役。
            // 隐密（Concealed）本就不因受伤失效——定价理由（蓝5 vs 蓝1）不变。

            // 结算后发布伤害事件链（实际值；替代已在管线前消费）。
            // 时序定案：DamageEvent（触发器时点，OnDealDamage/OnTakeDamage 此刻可见）
            // → CombatDamageEvent（战斗路径表现）→ LifeChangeEvent（角色生命变化）
            // → 吸血/系命（伤害的后果最后结算——观察伤害事件的触发器不应看到回复已发生）。
            // 统一由本方法发布，调用方不再事后补发（战斗/效果两条路径同口径）。
            // dealt 口径（2026-10-31 阶段B）：两事件均报实际扣除量——生命锁兜住/耐久见底时为 0。
            var damageEvent = new DamageEvent { Source = source, Target = target, Amount = dealt };
            if (GameCore.Instance != null)
                GameCore.Instance.PublishEventRouted(damageEvent, replacementsApplied: true);
            else
                EventManager.Instance.Publish(damageEvent);

            if (isCombat)
            {
                EventManager.Instance.Publish(new CombatDamageEvent
                {
                    Attacker = source,
                    Defender = target,
                    Damage = dealt
                });
            }
            if (target is Player hurt)
            {
                EventManager.Instance.Publish(new LifeChangeEvent
                {
                    Player = hurt,
                    OldLife = oldLife,
                    NewLife = hurt.Life,
                    Source = source
                });
            }

            // 6. 吸血（恢复随从自身）/ 系命（回复角色）——伤害事件的后果，按实际造成的伤害结算
            //（2026-10-31 阶段B dealt 口径：生命锁兜住时实际扣除 0 → 不回复也不播报）
            //（§11 高危关键词：过载不触发，各关键词独立计数）
            if (dealt > 0 && source != null && source.IsAlive)
            {
                if (source.HasKeyword(Lifesteal) && source is Card stealer && CardEffectBudget.KeywordAllowed(stealer))
                {
                    stealer.Heal(dealt);
                    CardEffectBudget.CommitKeyword(stealer);
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = stealer,
                        Keyword = Lifesteal,
                        Detail = $"吸血回复 {dealt} 生命",
                        Source = target
                    });
                }
                if (source.HasKeyword(Lifelink) && source.GetController() is Player owner && CardEffectBudget.KeywordAllowed(source))
                {
                    int ownerLifeBefore = owner.Life;
                    owner.Life += dealt;
                    CardEffectBudget.CommitKeyword(source);
                    // 系命补 LifeChangeEvent（2026-11-13 A5）：Player.Life 裸属性直写不发事件——
                    // 战报「生命 x→y」行 + 血条刷新此前全漏（G4/G5）。
                    if (owner.Life != ownerLifeBefore)
                        EventManager.Instance.Publish(new LifeChangeEvent
                        {
                            Player = owner,
                            OldLife = ownerLifeBefore,
                            NewLife = owner.Life,
                            Source = source,
                            Cause = LifeChangeCause.Lifelink,
                        });
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = owner,
                        Keyword = Lifelink,
                        Detail = $"系命回复 {dealt} 生命",
                        Source = source
                    });
                }
            }

            // 6.5 荆棘指示物（2026-10-16 新增，红1/层；2026-11-09 改名——原「报复」让名给新关键词）：
            //     持有者**实际受到伤害**（防护层后仍有剩余落定——圣盾/护甲/坚韧完全挡住不触发；
            //     与潜行受伤失效同口径）时，对伤害来源造成等于层数的伤害（非战斗伤害、来源=持有者
            //     ——可被来源侧守护/圣盾/护甲/坚韧正常拦截），生效后层数减半（floor）。
            //     **先减半再反击**：双方互带荆棘时层数几何衰减，天然封死无限互弹；自伤（来源=自身）
            //     不触发——反噬对象须为外部伤害来源；毒素等 null 来源无从反噬（同吸血/系命门）。
            //     持有者被本次伤害打死仍触发（伤害已落定为唯一门——濒死反咬一口）。
            //     2026-10-31 阶段B dealt 口径：实际扣除 0（生命锁兜住）不触发。
            if (dealt > 0 && source != null && source.IsAlive && !ReferenceEquals(source, target))
            {
                int retaliation = target.GetEffectiveCounterCount(CounterRules.RetaliationCounter);
                if (retaliation > 0)
                {
                    int retaliateHalved = retaliation / 2;
                    int thornRemoved = target.AddCounters(CounterRules.RetaliationCounter, -(retaliation - retaliateHalved));
                    // 荆棘层变化补 CounterChangedEvent（2026-11-13 A2：消耗型层数此前无结构化事件——浮字/卡面零感知）
                    if (thornRemoved != 0)
                        EventManager.Instance.Publish(new CounterChangedEvent
                        {
                            Target = target,
                            CounterType = CounterRules.RetaliationCounter,
                            Amount = thornRemoved,
                            AfterNote = $"反噬生效；余 {retaliateHalved} 层",
                        });
                    EventManager.Instance.Publish(new KeywordAppliedEvent
                    {
                        Target = target,
                        Keyword = CounterRules.RetaliationCounter,
                        Detail = $"荆棘反噬：{EffectText.Name(target)} 对 {EffectText.Name(source)} 造成 {retaliation} 点伤害（生效减半，余 {retaliateHalved} 层）",
                        Source = target
                    });
                    // 反噬伤害补 AtomicDamageEvent（2026-11-13 A3）：复用现成效果伤害演出/联机白名单
                    //（G3：反噬此前只发管线观测 DamageEvent——无渲染分支，战报里这次伤害凭空消失）。
                    int thornDealt = ApplyDamageLegacy(target, source, retaliation, isCombat: false);
                    if (thornDealt > 0)
                        EventManager.Instance.Publish(new AtomicDamageEvent
                        {
                            Source = target,
                            Target = source,
                            Damage = thornDealt,
                            IsCombatDamage = false,
                        });
                }
            }

            // 6.5b 报复关键词（2026-11-09 新增，红5 表行「报复」·GrantRetaliate）：持有者**实际
            //     受到伤害**（同荆棘口径——防护层后落定，完全挡住不触发；dealt=0 不触发）时，对
            //     伤害来源造成**等量**（=dealt）的伤害（非战斗伤害、来源=持有者——对方圣盾/护甲/
            //     坚韧照常拦截，其荆棘/病原体照常响应）。反噬期间重入门拦一切报复关键词触发——
            //     双方互带时每次原始伤害至多反弹一次，封死等量互弹死循环；荆棘反噬（非本段造伤）
            //     照常触发受害侧报复关键词，荆棘侧生效减半天然收敛整链。自伤（来源=自身）不触发、
            //     null 来源无从反噬、来源已死不反噬（同荆棘门）；持有者被本次伤害打死仍触发
            //     （濒死反咬）；沉睡/失效期间 HasKeyword 读假=不触发（本体关键词统一压制口）。
            if (dealt > 0 && source != null && source.IsAlive && !ReferenceEquals(source, target)
                && !_retaliateBounceGuard && target.HasKeyword(Retaliate) && CardEffectBudget.KeywordAllowed(target))
            {
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = Retaliate,
                    Detail = $"报复反噬：{EffectText.Name(target)} 对 {EffectText.Name(source)} 造成 {dealt} 点伤害（等量）",
                    Source = target
                });
                CardEffectBudget.CommitKeyword(target);
                _retaliateBounceGuard = true;
                int bounceDealt;
                try { bounceDealt = ApplyDamageLegacy(target, source, dealt, isCombat: false); }
                finally { _retaliateBounceGuard = false; }
                // 报复反噬伤害补 AtomicDamageEvent（2026-11-13 A3，与荆棘同口径）
                if (bounceDealt > 0)
                    EventManager.Instance.Publish(new AtomicDamageEvent
                    {
                        Source = target,
                        Target = source,
                        Damage = bounceDealt,
                        IsCombatDamage = false,
                    });
            }

            // 6.6 病原体（2026-10-31 复活改版，绿5 关键词）：持有者**实际受到伤害**（同荆棘/报复口径
            //     ——圣盾/护甲/坚韧完全挡住不触发；dealt=0 不触发）时，对伤害来源附加 1 层毒素
            //     指示物（ToxinCounter——来源回合末发作掉血+减半，见 CounterRules.ProcessToxinException）。
            //     附加不出伤害、无递归链；与荆棘/报复关键词同持有时：反噬造伤可再触发受害侧病原体（正常
            //     交叉感染）。null 来源（毒素发作等）无从感染；来源已死不感染（同吸血/系命门）；
            //     自伤照染（来源=自身——字面口径，附加计数无递归风险）。持有者被本次伤害打死仍触发
            //     （濒死感染，同报复门）；沉睡/失效期间 HasKeyword 读假=不触发（本体关键词统一压制口）。
            //     绝缘体来源：毒素层照常落账、发作走效果口径读数（2026-10-31 绝缘体裁定自动覆盖）。
            if (dealt > 0 && source != null && source.IsAlive && target.HasKeyword(Pathogen)
                && CardEffectBudget.KeywordAllowed(target))
            {
                int pathogenDelta = source.AddCounters(CounterRules.ToxinCounter, 1, target);
                CardEffectBudget.CommitKeyword(target);
                EventManager.Instance.Publish(new CounterChangedEvent
                {
                    Target = source,
                    CounterType = CounterRules.ToxinCounter,
                    Amount = pathogenDelta,
                    Source = target,
                });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = source,
                    Keyword = Pathogen,
                    Detail = $"病原体：{EffectText.Name(target)} 受到伤害，{EffectText.Name(source)} 感染 {pathogenDelta} 层毒素",
                    Source = target
                });
            }

            // 7. 剧毒（2026-10-08 指示物转关键词·落定追加式）：受到其战斗伤害的**生物**被消灭——
            //    伤害照常结算（圣盾/护甲/坚韧正常吸收，实际落定才触发；改写式 return 0 早已出管线；
            //    2026-10-31 阶段B dealt 口径：生命锁兜住=未实际落定，不触发）；对角色照常落血不消灭
            //（Deathtouch 口径）；无生命单位走耐久不是生物。
            //    消灭走 TryKill 消灭口径（不灭经 DeathRules 裁决拦截）；伤害本身已致死的不再重复。
            if (isCombat && dealt > 0 && source != null && source.IsAlive
                && target is Card venomTarget && venomTarget.IsAlive && !venomTarget.IsNonLivingUnit()
                && source.HasKeyword(Venom) && CardEffectBudget.KeywordAllowed(source))
            {
                DeathRules.TryKill(venomTarget, DeathCause.DestroyEffect, source,
                    CardCore.GameCore.Instance?.ZoneManager);
                CardEffectBudget.CommitKeyword(source);
            }

            return dealt;
        }

        // 改写施加共用口（ApplyRewriteCounter）与战斗改写审计文案（CombatRewriteDetail）已删
        //（2026-10-15 毒刺/冰晶整体退役——仅有的两个 case 随关键词清除；改写链仅余舍身
        //（2026-10-16 关键词化），其转投逻辑内联在 ApplyDamage 改写块）。

        /// <summary>
        /// 防护层：圣盾指示物（每层挡一次任意伤害，消耗 1 层）→ 护甲指示物（逐点吸收）→
        /// 坚韧指示物（每层 −1，实际拦到即生效——生效后层数减半 floor）。
        /// amount 按 ref 递减；归零即全部挡下。（穿透档已删 2026-10-31——一切伤害照走本层。）
        /// </summary>
        private static void ApplyPreventionLayers(Entity source, Entity target, ref int amount)
        {
            // 1. 圣盾指示物（2026-10-08 指示物化）：每层挡下一次任意伤害（战斗+效果），消耗 1 层
            //    （Entity 级——角色可持有）；多层并存=逐层各挡一次。
            int shieldLayers = target.GetEffectiveCounterCount(CounterRules.DivineShieldCounter);
            if (shieldLayers > 0)
            {
                int shieldUsed = target.AddCounters(CounterRules.DivineShieldCounter, -1);
                // 消耗补 CounterChangedEvent（2026-11-13 A2：层数消耗此前只在 KeywordAppliedEvent.Detail——无结构化事件，浮字/卡面零感知）
                if (shieldUsed != 0)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = target,
                        CounterType = CounterRules.DivineShieldCounter,
                        Amount = shieldUsed,
                        AfterNote = $"抵挡 {amount} 点；余 {shieldLayers - 1} 层",
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = CounterRules.DivineShieldCounter,
                    Detail = $"圣盾抵挡 {amount} 点伤害（消耗 1 层，余 {shieldLayers - 1} 层）",
                    Source = source
                });
                amount = 0;
                return;
            }

            // 2. 临时护甲指示物（2026-12-03 新增）：与护甲同吸收口径（逐点、每层 1 点、吸收即消耗），
            //    先于永久护甲吸收（易逝资源先花——对手回合末整清，留着也是过期）；
            //    吸收口与投放口（AddTempArmorHandler/后手补偿注入）同读 TempArmorCounter。
            int tempArmor = target.GetEffectiveCounterCount(TempArmorCounter);
            if (tempArmor > 0)
            {
                int tempAbsorbed = Math.Min(tempArmor, amount);
                int tempArmorUsed = target.AddCounters(TempArmorCounter, -tempAbsorbed);
                amount -= tempAbsorbed;
                // 消耗补 CounterChangedEvent（2026-11-13 A2，与护甲同口径）
                if (tempArmorUsed != 0)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = target,
                        CounterType = TempArmorCounter,
                        Amount = tempArmorUsed,
                        AfterNote = $"吸收 {tempAbsorbed} 点；余 {tempArmor - tempAbsorbed} 层",
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = TempArmorCounter,
                    Detail = $"临时护甲指示物吸收 {tempAbsorbed} 点",
                    Source = source
                });
                if (amount <= 0)
                {
                    amount = 0;
                    return;
                }
            }

            // 3. 护甲指示物：逐点吸收（AddArmor 原子写入的 counter 池）。
            //    2026-10-17 放开为 Entity 级（对齐圣盾/坚韧两层——文档口径"角色可持有"本就如此，
            //    旧 is Card 过滤=实现漂移；对局准备流程"后手角色护甲"依赖本口吸收）。
            int armor = target.GetEffectiveCounterCount(ArmorCounter);
            if (armor > 0)
            {
                int absorbed = Math.Min(armor, amount);
                int armorUsed = target.AddCounters(ArmorCounter, -absorbed);
                amount -= absorbed;
                // 消耗补 CounterChangedEvent（2026-11-13 A2，与圣盾同口径）
                if (armorUsed != 0)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = target,
                        CounterType = ArmorCounter,
                        Amount = armorUsed,
                        AfterNote = $"吸收 {absorbed} 点；余 {armor - absorbed} 层",
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = ArmorCounter,
                    Detail = $"护甲指示物吸收 {absorbed} 点",
                    Source = source
                });
                if (amount <= 0)
                {
                    amount = 0;
                    return;
                }
            }

            // 4. 坚韧指示物（2026-10-09 生效自减改版）：每层使本次受到的伤害 −1，实际拦到伤害即生效
            //    ——生效后层数减半（floor；易损的正面镜像——2026-11-09 起易损改全部移除，镜像仅余
            //    拦减/放大向，消耗口径已分家）；可叠加；Entity 级——角色读数同走此口。
            //    圣盾/护甲全挡提前 return（坚韧未触及→不减半）。
            //    施加口=GrantToughnessHandler（GrantToughness 原子，表行 a8f7f476）；换区不清、净化可清。
            int toughness = target.GetEffectiveCounterCount(CounterRules.ToughnessCounter);
            if (toughness > 0)
            {
                amount = Math.Max(0, amount - toughness);
                int toughHalved = toughness / 2;
                int toughUsed = target.AddCounters(CounterRules.ToughnessCounter, -(toughness - toughHalved));
                // 消耗补 CounterChangedEvent（2026-11-13 A2，与圣盾/护甲同口径）
                if (toughUsed != 0)
                    EventManager.Instance.Publish(new CounterChangedEvent
                    {
                        Target = target,
                        CounterType = CounterRules.ToughnessCounter,
                        Amount = toughUsed,
                        AfterNote = $"减免 {toughness} 点；余 {toughHalved} 层",
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = CounterRules.ToughnessCounter,
                    Detail = $"坚韧减免 {toughness} 点（生效减半，余 {toughHalved} 层）",
                    Source = source
                });
            }
            if (amount <= 0) amount = 0;
        }

        /// <summary>
        /// 是否应横置该实体：攻击/发动代价恒横置。
        /// 【2026-09-10 警戒重定义】警戒不再是「代替横置扣除」（攻击照常横置）——
        /// 新语义为「横置也能造成战斗伤害」（反击资格判定见 CombatSystem.ResolvePair：
        /// 横置目标持警戒仍可反击）。被动无额度、无消耗。
        /// </summary>
        public static bool ShouldTap(Entity entity)
        {
            if (entity == null) return false;
            return true; // 横置是固定代价（旧警戒抵扣已随重定义删除）
        }

        /// <summary>
        /// 复生结算（死亡替代定案；2026-10-08 指示物化）：死亡时的送墓效果被替代——不进墓地、不离场，
        /// 生命值变成 1，消耗 1 层复生指示物（多层=多次死亡替代）。
        /// Entity 级（2026-10-19 角色复生）：卡牌由死亡路径（SBA 零防御 / 摧毁效果）送墓前调用；
        /// 角色由 SBA ExecuteZeroLife 宣判前消耗——归零回 1 血、不发 RoleDeathEvent。
        /// 复生横置平衡阀已退役（2026-10-19）：与「入场即可用」口径统一，回场即可用。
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
