using System;

namespace CardCore.Attribute
{
    /// <summary>
    /// <see cref="KeywordRules"/> 的伤害结算部分（partial；2026-12-13 结构重排，自 KeywordRules.cs
    /// 拆出，行为零漂移）：现行伤害主路径 = Legacy 管线。公开入口 <see cref="KeywordRules.ApplyDamage"/>
    /// （兼容 facade）仍在 KeywordRules.cs，经 LegacyDamageResolver 转入本文件的
    /// <see cref="ApplyDamageLegacy"/>。**段序以 ApplyDamageLegacy 方法体为准**（自上而下一步一段）；
    /// 带早退的步骤用返回值表达「本次结算到此返回 0」。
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
    public static partial class KeywordRules
    {
        /// <summary>报复关键词（Retaliate）反噬重入门：反噬造伤期间拦一切报复关键词触发——
        /// 等量反弹若再触发报复=无限互弹，置位封死（荆棘反噬不经此门，其生效减半天然收敛）。</summary>
        [ThreadStatic] private static bool _retaliateBounceGuard;

        /// <summary>
        /// Legacy 管线单次结算的上下文（值类型，栈上传递、零分配）：各步骤方法共用的一份可变状态。
        /// Source 入口后不改写；Target 只在替代引擎段可被改写；Amount 逐段被改写
        /// （替代/巨构钳/延时保护/暴击/防护层/易损），落血之后不再读取；
        /// Dealt 在落血段产生——之后各段的事件链/反噬统一按它结算。
        /// </summary>
        private struct DamageFlow
        {
            public Entity Source;   // 伤害来源（吸血/系命/反噬的施与方；可为 null——毒素发作等）
            public Entity Target;   // 承受者（替代件可改写：血偿转嫁）
            public int Amount;      // 当前伤害量
            public bool IsCombat;   // 战斗伤害路径
            public bool IsHeavy;     // 蓄力重击（2026-12-25 定稿版）：击穿建筑减伤
            public int OldLife;     // 角色受伤前生命（生命变化播报用）
            public int Dealt;       // 实际扣除量（2026-10-31 阶段B）：事件链/吸血/系命/报复/剧毒/返回值统一口径
        }

        /// <summary>蓄力重击作用域（2026-12-25 定稿版）：ChargeSystem 结算重型攻击期间置位——本次伤害
        /// 视为「蓄力重击」，击穿建筑固有减伤（Legacy 与 Chain 两路同读，线程静态；finally 复位）。</summary>
        [ThreadStatic] private static bool _heavyAttackScope;
        /// <summary>当前是否处于蓄力重击作用域（KeywordRules.ClampByBuildingReduction / 管线 BuildingClampModifier 读）。</summary>
        public static bool InHeavyAttackScope => _heavyAttackScope;
        public static void BeginHeavyAttack() => _heavyAttackScope = true;
        public static void EndHeavyAttack() => _heavyAttackScope = false;

        /// <summary>
        /// 统一伤害结算（Legacy 管线编排）：修正并施加伤害，返回实际造成的伤害量。
        /// 伤害事件链在落血后由本管线统一发布（见 <see cref="PublishDamageEvents"/>），调用方不再事后补发。
        /// （穿透档已删 2026-10-31：一切伤害照走防护层；绕过伤害的需求走 LifeDown 降上限。）
        /// dealt 口径（2026-10-31 阶段B）：实际扣除的生命/耐久——生命锁钳后、防护层与改写之后、
        /// 满血溢出概念之前；角色与单位同式，建筑=实际扣掉的耐久。DamageEvent/吸血/系命/报复/剧毒
        /// 与返回值统一按 dealt 结算，不再用钳前 amount（生命锁兜住时五者全按 0）。
        /// </summary>
        /// <remarks>2026-11-09 草案 Phase 1：原 ApplyDamage 实现整段平移改名，由 facade 经
        /// LegacyDamageResolver 转入。迁移红线（草案 §7.1）：内部自递归（守护改写/荆棘/报复）
        /// 必须直调本方法、不经 facade——否则旧卡会一半 Legacy、一半 Chain，行为不可预测。
        /// 2026-12-13 结构重排（行为零漂移）：原 487 行单体按段拆为下列步骤方法，共用一份
        /// <see cref="DamageFlow"/>，段序与早退点逐条保持。**递归是规则语义**——守护者承受/两次反噬
        /// 各走完整管线，嵌套调用的先后次序即事件时序，故不改写为循环：三处自递归调用点分别在
        /// <see cref="TryRedirectToGuardian"/>（递归①）、<see cref="ResolveRetaliationCounter"/>（递归②）、
        /// <see cref="ResolveRetaliate"/>（递归③）；收敛由规则自身保证（守护单跳 / 荆棘生效减半 /
        /// 报复重入门）。</remarks>
        public static int ApplyDamageLegacy(Entity source, Entity target, int amount, bool isCombat, bool guardRerouted = false,
            bool isHeavy = false)
        {
            if (amount <= 0 || target == null || !target.IsAlive) return 0;

            var flow = new DamageFlow { Source = source, Target = target, Amount = amount, IsCombat = isCombat, IsHeavy = isHeavy || _heavyAttackScope };

            // 取证（2026-10-17 反击丢失排查）：伤害管线入口快照（DealCombatDamage 之后、替代引擎之前）
            CardCore.GameActions.Crumb($"CF-apply src={(source as Card)?.ID ?? (source as Player)?.Name} tgt={(target as Card)?.ID ?? (target as Player)?.Name} amt={amount} combat={isCombat}");

            // 规则修改类效果（OCP）：伤害实例先经替代引擎取最终值（如伤害封顶），再走关键词管线。
            // 替代效果经 GameCore.ReplacementEngine 注册（状态无关、实时查询光环），本管线不点名任何具体系统。
            if (!ApplyReplacement(ref flow)) return 0;

            // 守护改写：替代路由之后、无实体/破败/巨构/延时保护/防护层之前（递归①）
            if (!guardRerouted && TryRedirectToGuardian(in flow, out int guardianDealt)) return guardianDealt;

            // 无实体 / 破败仪典：战斗伤害的全免与全转换——均提前出管线
            //（护甲/圣盾/坚韧不消耗，击杀/吸血/系命/报复/剧毒全链不触发）
            if (NullifyCombatByIncorporeal(in flow)) return 0;
            if (ConvertCombatToVulnerable(in flow)) return 0;

            ClampBySpellban(ref flow); // 巨构：伤害固定钳 1
            ClampByBuildingReduction(ref flow); // 建筑减伤（2026-12-25 定稿版）：常规生物即时普攻对建筑钳 1，蓄力重击击穿
            if (!ApplyDelayedProtection(ref flow)) return 0; // 延时保护：护盾层改写，全免出管线
            ApplyPreventionLayers(flow.Source, flow.Target, ref flow.Amount);
            if (flow.Amount <= 0) return 0;

            AmplifyByVulnerable(ref flow); // 易损指示物放大（生效后全移）

            LandDamage(ref flow); // 4. 落血——产出 flow.Dealt
            PublishDamageEvents(in flow); // DamageEvent → CombatDamageEvent → LifeChangeEvent

            ResolveLifestealAndLifelink(in flow); // 6. 吸血 / 系命
            ResolveRetaliationCounter(in flow); // 6.5 荆棘指示物（递归②）
            ResolveRetaliate(in flow); // 6.5b 报复关键词（递归③）
            InfectPathogen(in flow); // 6.6 病原体
            ResolveVenom(in flow); // 7. 剧毒

            return flow.Dealt;
        }

        /// <summary>
        /// 替代引擎段：伤害实例先经替代引擎取最终值（如伤害封顶）。替代效果经
        /// GameCore.ReplacementEngine 注册（状态无关、实时查询光环），本管线不点名任何具体系统。
        /// 2026-10-04：替代件可改写**承受者**（Target）——血偿仪典「己方回合角色受伤→对手承担」先例；
        /// 改写后整条管线（防护层/落血/事件链）按新承受者走，DamageEvent 发布也用新目标。
        /// 返回 false=替代后伤害归零（出管线）。</summary>
        private static bool ApplyReplacement(ref DamageFlow flow)
        {
            var routedEvent = new DamageEvent { Source = flow.Source, Target = flow.Target, Amount = flow.Amount };
            var engine = CardCore.GameCore.Instance?.ReplacementEngine;
            if (engine == null) return true;

            if (engine.CheckReplacements(routedEvent).GetFinalEvent() is DamageEvent final)
            {
                flow.Amount = final.Amount;
                if (final.Target != null && !ReferenceEquals(final.Target, flow.Target))
                    flow.Target = final.Target; // 替代件改写承受者（血偿转嫁）
            }
            return flow.Amount > 0;
        }

        /// <summary>
        /// 守护改写（2026-11-05 简化定案，替代 2026-10-08 配对制/更早箭头光环/扫场护角色形态）：
        /// 固定保护己方角色——角色受伤改写为该侧守护者承受（GuardianRules.FindGuardian 实时扫描
        /// 持有者——存活/在场/未被压制；无限次直到守护者死亡/离场，次数闸对守护作废；单位受伤
        /// 不改写）。单跳（guardRerouted 防链式改写）；替代路由之后、易损/防护层之前。
        /// 返回 true=已转由守护者承受（递归①：dealt=守护者那一次结算的返回值）。</summary>
        private static bool TryRedirectToGuardian(in DamageFlow flow, out int dealt)
        {
            dealt = 0;
            var guardian = GuardianRules.FindGuardian(flow.Target);
            if (guardian == null || ReferenceEquals(guardian, flow.Target)) return false;

            // §11.2.1 OnTargeted 白名单（计入不压——守护是静态规则，过载不拦改写；只计数）
            CardEffectBudget.CommitKeyword(guardian);
            if (CardCore.GameCore.Instance != null)
                CardCore.GameCore.Instance.PublishEvent(new KeywordAppliedEvent
                {
                    Target = flow.Target,
                    Keyword = Guardian,
                    Detail = $"守护改写：{EffectText.Name(flow.Target)} 受到的伤害转由 {EffectText.Name(guardian)} 承受",
                    Source = guardian,
                });
            // 递归①：守卫者承受时自身防护层照走（递归收口）——guardRerouted=true 单跳
            dealt = ApplyDamageLegacy(flow.Source, guardian, flow.Amount, flow.IsCombat, guardRerouted: true);
            return true;
        }

        /// <summary>
        /// 无实体（2026-12-03 新增关键词，绿8 表行 78d75f5e）：受到的**战斗伤害**固定为 0
        ///（效果伤害照常）。位于巨构钳 1 之前（战斗路径先清零，双持有按 0 收口）、守护改写
        /// 之后（守护者承受的原额不经本口——落到守护者头上时按守护者自己的关键词判定）。
        /// 全免提前出管线：击杀/吸血/系命/报复/剧毒全链不触发（同全免护盾口径）。
        /// 返回 true=已全免（出管线）。</summary>
        private static bool NullifyCombatByIncorporeal(in DamageFlow flow)
        {
            if (!flow.IsCombat || flow.Amount <= 0 || !flow.Target.HasKeyword(Incorporeal)) return false;

            EventManager.Instance.Publish(new KeywordAppliedEvent
            { Target = flow.Target, Keyword = Incorporeal, Detail = "无实体：受到的战斗伤害为 0", Source = flow.Source });
            return true;
        }

        /// <summary>
        /// 破败仪典（2026-11-09 新增；2026-12-03 改版：护甲转易损退役，改为战斗伤害转易损）：
        /// 受光环影响一方的单位与角色**受到的战斗伤害**全转换为等量易损指示物（不落生命损失）。
        /// 位置=无实体之后（无实体先清零→已为 0 不转换）、巨构钳 1 之前（转换提前出管线，钳 1
        /// 不再沾战斗路径）；守护改写之后——守护者承受的原额按守护者自己侧的光环判定（同无实体口径）。
        /// 全转换提前出管线：护甲/圣盾/坚韧不消耗、易损层不放大不消耗，击杀/吸血/系命/报复/剧毒
        /// 全链不触发（同无实体/全免口径）；效果伤害照常结算（照吃易损放大+生效后全移）。
        /// 转换投放走 AddCounters 递归咽喉（铭刻 +1 照沾；绝缘体不拦易损层；带自动效果建筑闸照拦）。
        /// 返回 true=已全转换（出管线）。</summary>
        private static bool ConvertCombatToVulnerable(in DamageFlow flow)
        {
            if (!flow.IsCombat || flow.Amount <= 0) return false;

            var decaySide = flow.Target is Player decayPlayer ? decayPlayer
                : (flow.Target as Card)?.GetController() ?? (flow.Target as Card)?.GetOwner();
            if (decaySide == null || !RuleAuraSystem.ScopeHits(RuleAuraComponents.ArmorDecay, decaySide)) return false;

            int decayConverted = flow.Target.AddCounters(CounterRules.VulnerableCounter, flow.Amount, flow.Source);
            if (decayConverted > 0)
                EventManager.Instance.Publish(new CounterChangedEvent
                {
                    Target = flow.Target,
                    CounterType = CounterRules.VulnerableCounter,
                    Amount = decayConverted,
                    Source = flow.Source,
                });
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = flow.Target,
                Keyword = RuleAuraComponents.ArmorDecay,
                Detail = $"破败光环：{EffectText.Name(flow.Target)} 受到的战斗伤害 {flow.Amount} 点全转换为等量易损（不落生命损失）",
                Source = RuleAuraSystem.CarrierOf(RuleAuraComponents.ArmorDecay),
            });
            return true;
        }

        /// <summary>
        /// 巨构（原无实体，2026-12-03 更名+关键词化回归；沿革：禁魔石→2026-10-31 关键词化→
        /// 2026-11-02 指示物化→本日回归关键词，表行 6c38edaa ID 冻结随迁关键词表）：
        /// 持有期间每次受到的伤害固定变为 1——战斗+非战斗同口。守护改写**之后**生效：伤害真正落到
        /// 持有者头上才钳 1（守护者承受的仍是原额，不沾持有者减免）；替代引擎之后（伤害封顶类替代件
        /// 先算，本口后钳）。关键词全轨取代不叠加；沉睡/失效期间 HasKeyword 读假=不生效。
        /// 钳后照走延时保护/暴击翻倍/防护层/易损放大/落血（易损在防护层后放大剩余量，可把 1 抬回——
        /// 层效果照计；护甲/圣盾照常吸收钳后余量。改写类与旧禁魔石归零同口径，非防护层）。</summary>
        private static void ClampBySpellban(ref DamageFlow flow)
        {
            if (flow.Amount <= 1 || !flow.Target.HasKeyword(Spellban)) return;

            flow.Amount = 1;
            EventManager.Instance.Publish(new KeywordAppliedEvent
            { Target = flow.Target, Keyword = Spellban, Detail = "巨构：受到的伤害固定为 1", Source = flow.Source });
        }

        /// <summary>
        /// 延时保护（2026-10-30 指示物化，GrantProtection 原子族——读护盾指示物层改写）：
        /// 守护改写之后、暴击翻倍/防护层之前——HalveShield=ceil(amount/2)、NullShield=0（全免提前出管线：
        /// 击杀/吸血/系命/报复/剧毒全链不触发）。
        /// LifeFloor（生命锁）不在此口——落血位钳（LandDamage 与 LifeLossHandler 同口）。
        /// 返回 false=已全免（出管线）。</summary>
        private static bool ApplyDelayedProtection(ref DamageFlow flow)
        {
            flow.Amount = ProtectionRules.ModifyDamage(flow.Target, flow.Amount);
            return flow.Amount > 0;
        }

        /// <summary>
        /// 0.5 易损指示物（2026-10-09 生效自减定案；2026-11-09 双改版：①生效后全部移除，不再减半
        ///     ②移防护层**之后**——完全挡住（圣盾/护甲/坚韧/免疫盾全免）不放大、不消耗层；
        ///    部分吸收 → 剩余量 +层数放大（圣盾/护甲吸收的是放大**前**的量——护甲先吸再放大，
        ///    与移位前终值相等；全挡是唯一行为差异点）。
        ///    破败仪典的「生效后全移」覆盖口随全移改版退役；2026-12-03 光环改版为战斗伤害转易损
        ///    （转换在管线头部提前出，不进本易损放大步——只有效果伤害与未受光环方的战斗伤害会吃到放大）。
        ///    调用前提：防护层之后仍有剩余伤害（amount&gt;0 才进本段）。</summary>
        private static void AmplifyByVulnerable(ref DamageFlow flow)
        {
            int vulnerable = flow.Target.GetEffectiveCounterCount(CounterRules.VulnerableCounter);
            if (vulnerable <= 0) return;

            flow.Amount += vulnerable;
            int vulnUsed = flow.Target.AddCounters(CounterRules.VulnerableCounter, -vulnerable);
            // 全移除补 CounterChangedEvent（2026-11-13 A2：易损生效后全移——层变化此前无结构化事件）
            if (vulnUsed != 0)
                EventManager.Instance.Publish(new CounterChangedEvent
                {
                    Target = flow.Target,
                    CounterType = CounterRules.VulnerableCounter,
                    Amount = vulnUsed,
                    AfterNote = $"放大 +{vulnerable} 后全移",
                });
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = flow.Target,
                Keyword = CounterRules.VulnerableCounter,
                Detail = $"易损放大 +{vulnerable} 点（生效后全部移除）",
                Source = flow.Source
            });
        }

        /// <summary>
        /// 4. 落血：产出 flow.Dealt（实际扣除量）与 flow.OldLife（角色受伤前生命，播报用）。
        /// Card 到 0 标记死亡；Player 直接扣。
        /// 死亡决策走决策表（当前无护盾拦 DamageLethal；复生/落墓由 SBA 泵自发连锁处理）。
        /// 死亡归因（2026-09-07）：伤害来源随尸体留档，SBA 送墓时经 TryKill 上 CardDestroyEvent。
        /// 三轨制（2026-09-09）：归零判定按**有效生命**（_life + 连接光环加成）——
        /// 生命光环垫着的单位要先吃穿光环加成才死；断链回落由 SBA 收尾。
        /// （毒刺/冰晶关键词改写已随 2026-10-15 整体退役删除；梦魇 2026-10-13、病原体 2026-10-08 先后退役；
        ///  战斗法师散射改写 2026-11-01 退役——退役记录见文件尾；剧毒=落定追加式消灭，见管线尾部。）
        /// </summary>
        private static void LandDamage(ref DamageFlow flow)
        {
            flow.OldLife = (flow.Target as Player)?.Life ?? 0;
            flow.Dealt = 0;
            if (flow.Target is Card card)
            {
                if (card.IsNonLivingUnit()) LoseDurabilityByDamage(ref flow, card);
                else LoseLifeOfCard(ref flow, card);
            }
            else if (flow.Target is Player player)
            {
                LoseLifeOfPlayer(ref flow, player);
            }
        }

        /// <summary>
        /// 无生命单位（战场建筑，2026-10-02 定案）：伤害不落血——受击按伤害**全额**扣耐久
        ///（2026-10-16 撤「有效伤害钳 1」：战斗/奇迹伤害同口径，与替代/防护层串行：
        /// 完全挡住=不受击；2026-12-25 定稿版起「全额」指经建筑减伤钳 1 之后的量——蓄力重击/效果伤害不经钳）；
        /// 归零直送除外区在 LoseDurability 内收口（Smashed 直毁，
        /// 不经死亡决策表；超扣按剩余钳 0）。dealt=耐久层实际扣掉量（2026-10-31 阶段B）。
        ///（场地受伤固定 1 耐久特判已删——2026-12-03「场地不再单独特殊加巨构效果」定案：
        ///  场地与普通无生命单位同口径**全额**扣耐久；要减伤走卡面印刷巨构/无实体关键词
        ///（印刷轨 Printed 不经场地关键词闸，场地特殊化闸只拦 Temp/Setting/光环投递）。）
        /// </summary>
        private static void LoseDurabilityByDamage(ref DamageFlow flow, Card card)
        {
            int durBefore = card.GetCounterCount(CounterRules.DurabilityCounter);
            CounterRules.LoseDurability(CardCore.GameCore.Instance, card, flow.Amount,
                flow.IsCombat ? "战斗伤害" : "效果伤害");
            flow.Dealt = Math.Max(0, durBefore - card.GetCounterCount(CounterRules.DurabilityCounter));
        }

        /// <summary>
        /// 建筑减伤（2026-12-25 定稿版：所有战场建筑固有免费内置特性，DamagePipeline 400 层 Amplify——
        /// Legacy 同位段=巨构钳之后、延时保护/暴击之前）：**常规生物的即时普通攻击**对建筑造成的单次伤害
        /// 钳制为 1；**蓄力重击**（破建筑关键词，IsHeavy）击穿此钳制造成全额伤害；奇迹与效果伤害
        ///（非战斗路径）不受影响，照常全额扣耐久。无生命单位=耐久经济体（UsesDurabilityEconomy）。
        /// </summary>
        private static void ClampByBuildingReduction(ref DamageFlow flow)
        {
            if (!flow.IsCombat || flow.IsHeavy || flow.Amount <= 1) return;
            if (!(flow.Target is Card building) || !building.HasKeyword(HeavyArmor)) return; // 固定建筑关键词「重型装甲」
            if (!(flow.Source is Card src) || !src.IsLivingUnit()) return; // 只钳「常规生物」普攻——角色攻击/ retaliates 不在此
            flow.Amount = 1;
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = building,
                Keyword = HeavyArmor,
                Detail = "重型装甲：常规生物普通攻击对建筑单次伤害钳制为 1",
                Source = flow.Source,
            });
        }

        /// <summary>
        /// 单位落血：扣生命 → 生命锁（2026-10-29 阶段3b Floor 档）同口钳——生命不低于 1
        ///（钳后致死判定自然不过；只钳生命，不拦消灭/摧毁——非落血路径）→ dealt=实际扣除量
        /// → 按有效生命（_life + 连接光环加成）判归零，归零标死（死因 DamageLethal、来源留档）。
        /// 护盾×DamageLethal 拦截分支已删（2026-10-13）：矩阵自神佑删除后不含
        /// DamageLethal 列，IsShielded 恒 false——死分支清除；未来若重开该列须恢复此判定。
        /// </summary>
        private static void LoseLifeOfCard(ref DamageFlow flow, Card card)
        {
            int cardLifeBefore = card._life;
            card._life -= flow.Amount;
            int cardLocked = ProtectionRules.ClampLife(card, card._life);
            if (cardLocked != card._life)
            {
                card._life = cardLocked;
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = card,
                    Keyword = "延时保护",
                    Detail = $"生命锁：{EffectText.Name(card)} 生命值锁定不低于 1",
                    Source = flow.Source
                });
            }
            flow.Dealt = Math.Max(0, cardLifeBefore - card._life);
            int auraLife = GameBoard.LinkAuraSystem.GetLifeBonus(card);
            if (card._life + auraLife <= 0)
            {
                card._life = 0;
                card._pendingDeathCause = DeathCause.DamageLethal;
                card._pendingDeathSource = flow.Source;
                card.IsAlive = false;
            }
        }

        /// <summary>
        /// 角色落血：扣生命 → 生命锁（2026-10-29 阶段3b Floor 档）：落血后生命不低于 1（战斗/效果两路同口；
        /// LifeLoss 流失在 LifeLossHandler 同口钳）——只钳生命，不拦消灭/摧毁（非落血路径）。
        /// dealt=实际扣除量。
        /// </summary>
        private static void LoseLifeOfPlayer(ref DamageFlow flow, Player player)
        {
            player.Life -= flow.Amount;
            int locked = ProtectionRules.ClampLife(player, player.Life);
            if (locked != player.Life)
            {
                player.Life = locked;
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = player,
                    Keyword = "延时保护",
                    Detail = $"生命锁：{EffectText.Name(player)} 生命值锁定不低于 1",
                    Source = flow.Source
                });
            }
            flow.Dealt = Math.Max(0, flow.OldLife - player.Life);
        }

        /// <summary>
        /// 结算后发布伤害事件链（实际值；替代已在管线前消费）。
        /// 时序定案：DamageEvent（触发器时点，OnDealDamage/OnTakeDamage 此刻可见）
        /// → CombatDamageEvent（战斗路径表现）→ LifeChangeEvent（角色生命变化）
        /// → 吸血/系命（伤害的后果最后结算——观察伤害事件的触发器不应看到回复已发生）。
        /// 统一由本管线发布，调用方不再事后补发（战斗/效果两条路径同口径）。
        /// dealt 口径（2026-10-31 阶段B）：两事件均报实际扣除量——生命锁兜住/耐久见底时为 0。
        /// </summary>
        private static void PublishDamageEvents(in DamageFlow flow)
        {
            var damageEvent = new DamageEvent { Source = flow.Source, Target = flow.Target, Amount = flow.Dealt };
            if (GameCore.Instance != null)
                GameCore.Instance.PublishEventRouted(damageEvent, replacementsApplied: true);
            else
                EventManager.Instance.Publish(damageEvent);

            if (flow.IsCombat)
            {
                EventManager.Instance.Publish(new CombatDamageEvent
                {
                    Attacker = flow.Source,
                    Defender = flow.Target,
                    Damage = flow.Dealt
                });
            }
            if (flow.Target is Player hurt)
            {
                EventManager.Instance.Publish(new LifeChangeEvent
                {
                    Player = hurt,
                    OldLife = flow.OldLife,
                    NewLife = hurt.Life,
                    Source = flow.Source
                });
            }
        }

        /// <summary>
        /// 6. 吸血（恢复随从自身）/ 系命（回复角色）——伤害事件的后果，按实际造成的伤害结算
        ///（2026-10-31 阶段B dealt 口径：生命锁兜住时实际扣除 0 → 不回复也不播报）
        ///（§11 高危关键词：过载不触发，各关键词独立计数）。
        /// 触发门：dealt&gt;0 且来源存活。</summary>
        private static void ResolveLifestealAndLifelink(in DamageFlow flow)
        {
            if (flow.Dealt <= 0 || flow.Source == null || !flow.Source.IsAlive) return;

            if (flow.Source.HasKeyword(Lifesteal) && flow.Source is Card stealer && CardEffectBudget.KeywordAllowed(stealer))
            {
                stealer.Heal(flow.Dealt);
                CardEffectBudget.CommitKeyword(stealer);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = stealer,
                    Keyword = Lifesteal,
                    Detail = $"吸血回复 {flow.Dealt} 生命",
                    Source = flow.Target
                });
            }
            if (flow.Source.HasKeyword(Lifelink) && flow.Source.GetController() is Player owner && CardEffectBudget.KeywordAllowed(flow.Source))
            {
                int ownerLifeBefore = owner.Life;
                owner.Life += flow.Dealt;
                CardEffectBudget.CommitKeyword(flow.Source);
                // 系命补 LifeChangeEvent（2026-11-13 A5）：Player.Life 裸属性直写不发事件——
                // 战报「生命 x→y」行 + 血条刷新此前全漏（G4/G5）。
                if (owner.Life != ownerLifeBefore)
                    EventManager.Instance.Publish(new LifeChangeEvent
                    {
                        Player = owner,
                        OldLife = ownerLifeBefore,
                        NewLife = owner.Life,
                        Source = flow.Source,
                        Cause = LifeChangeCause.Lifelink,
                    });
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = owner,
                    Keyword = Lifelink,
                    Detail = $"系命回复 {flow.Dealt} 生命",
                    Source = flow.Source
                });
            }
        }

        /// <summary>
        /// 6.5 荆棘指示物（2026-10-16 新增，红1/层；2026-11-09 改名——原「报复」让名给新关键词）：
        ///     持有者**实际受到伤害**（防护层后仍有剩余落定——圣盾/护甲/坚韧完全挡住不触发；
        ///     与潜行受伤失效同口径）时，对伤害来源造成等于层数的伤害（非战斗伤害、来源=持有者
        ///     ——可被来源侧守护/圣盾/护甲/坚韧正常拦截），生效后层数减半（floor）。
        ///     **先减半再反击**：双方互带荆棘时层数几何衰减，天然封死无限互弹；自伤（来源=自身）
        ///     不触发——反噬对象须为外部伤害来源；毒素等 null 来源无从反噬（同吸血/系命门）。
        ///     持有者被本次伤害打死仍触发（伤害已落定为唯一门——濒死反咬一口）。
        ///     2026-10-31 阶段B dealt 口径：实际扣除 0（生命锁兜住）不触发。
        ///     反噬走完整管线=递归②（来源=持有者、承受者=原来源、非战斗伤害）。
        /// </summary>
        private static void ResolveRetaliationCounter(in DamageFlow flow)
        {
            if (flow.Dealt <= 0 || flow.Source == null || !flow.Source.IsAlive
                || ReferenceEquals(flow.Source, flow.Target)) return;

            int retaliation = flow.Target.GetEffectiveCounterCount(CounterRules.RetaliationCounter);
            if (retaliation <= 0) return;

            int retaliateHalved = retaliation / 2;
            int thornRemoved = flow.Target.AddCounters(CounterRules.RetaliationCounter, -(retaliation - retaliateHalved));
            // 荆棘层变化补 CounterChangedEvent（2026-11-13 A2：消耗型层数此前无结构化事件——浮字/卡面零感知）
            if (thornRemoved != 0)
                EventManager.Instance.Publish(new CounterChangedEvent
                {
                    Target = flow.Target,
                    CounterType = CounterRules.RetaliationCounter,
                    Amount = thornRemoved,
                    AfterNote = $"反噬生效；余 {retaliateHalved} 层",
                });
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = flow.Target,
                Keyword = CounterRules.RetaliationCounter,
                Detail = $"荆棘反噬：{EffectText.Name(flow.Target)} 对 {EffectText.Name(flow.Source)} 造成 {retaliation} 点伤害（生效减半，余 {retaliateHalved} 层）",
                Source = flow.Target
            });
            // 递归②：反噬伤害补 AtomicDamageEvent（2026-11-13 A3）：复用现成效果伤害演出/联机白名单
            //（G3：反噬此前只发管线观测 DamageEvent——无渲染分支，战报里这次伤害凭空消失）。
            int thornDealt = ApplyDamageLegacy(flow.Target, flow.Source, retaliation, isCombat: false);
            if (thornDealt > 0)
                EventManager.Instance.Publish(new AtomicDamageEvent
                {
                    Source = flow.Target,
                    Target = flow.Source,
                    Damage = thornDealt,
                    IsCombatDamage = false,
                });
        }

        /// <summary>
        /// 6.5b 报复关键词（2026-11-09 新增，红5 表行「报复」·GrantRetaliate）：持有者**实际
        ///     受到伤害**（同荆棘口径——防护层后落定，完全挡住不触发；dealt=0 不触发）时，对
        ///     伤害来源造成**等量**（=dealt）的伤害（非战斗伤害、来源=持有者——对方圣盾/护甲/
        ///     坚韧照常拦截，其荆棘/病原体照常响应）。反噬期间重入门拦一切报复关键词触发——
        ///     双方互带时每次原始伤害至多反弹一次，封死等量互弹死循环；荆棘反噬（非本段造伤）
        ///     照常触发受害侧报复关键词，荆棘侧生效减半天然收敛整链。自伤（来源=自身）不触发、
        ///     null 来源无从反噬、来源已死不反噬（同荆棘门）；持有者被本次伤害打死仍触发
        ///     （濒死反咬）；沉睡/失效期间 HasKeyword 读假=不触发（本体关键词统一压制口）。
        ///     反噬走完整管线=递归③（_retaliateBounceGuard 在 try/finally 内置位/复位）。
        /// </summary>
        private static void ResolveRetaliate(in DamageFlow flow)
        {
            if (flow.Dealt <= 0 || flow.Source == null || !flow.Source.IsAlive
                || ReferenceEquals(flow.Source, flow.Target)
                || _retaliateBounceGuard || !flow.Target.HasKeyword(Retaliate)
                || !CardEffectBudget.KeywordAllowed(flow.Target)) return;

            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = flow.Target,
                Keyword = Retaliate,
                Detail = $"报复反噬：{EffectText.Name(flow.Target)} 对 {EffectText.Name(flow.Source)} 造成 {flow.Dealt} 点伤害（等量）",
                Source = flow.Target
            });
            CardEffectBudget.CommitKeyword(flow.Target);
            _retaliateBounceGuard = true;
            int bounceDealt;
            try { bounceDealt = ApplyDamageLegacy(flow.Target, flow.Source, flow.Dealt, isCombat: false); }
            finally { _retaliateBounceGuard = false; }
            // 递归③：报复反噬伤害补 AtomicDamageEvent（2026-11-13 A3，与荆棘同口径）
            if (bounceDealt > 0)
                EventManager.Instance.Publish(new AtomicDamageEvent
                {
                    Source = flow.Target,
                    Target = flow.Source,
                    Damage = bounceDealt,
                    IsCombatDamage = false,
                });
        }

        /// <summary>
        /// 6.6 病原体（2026-10-31 复活改版，绿5 关键词）：持有者**实际受到伤害**（同荆棘/报复口径
        ///     ——圣盾/护甲/坚韧完全挡住不触发；dealt=0 不触发）时，对伤害来源附加 1 层毒素
        ///     指示物（ToxinCounter——来源回合末发作掉血+减半，见 CounterRules.ProcessToxinException）。
        ///     附加不出伤害、无递归链；与荆棘/报复关键词同持有时：反噬造伤可再触发受害侧病原体（正常
        ///     交叉感染）。null 来源（毒素发作等）无从感染；来源已死不感染（同吸血/系命门）；
        ///     自伤照染（来源=自身——字面口径，附加计数无递归风险）。持有者被本次伤害打死仍触发
        ///     （濒死感染，同报复门）；沉睡/失效期间 HasKeyword 读假=不触发（本体关键词统一压制口）。
        ///     绝缘体来源：毒素层照常落账、发作走效果口径读数（2026-10-31 绝缘体裁定自动覆盖）。
        /// </summary>
        private static void InfectPathogen(in DamageFlow flow)
        {
            if (flow.Dealt <= 0 || flow.Source == null || !flow.Source.IsAlive
                || !flow.Target.HasKeyword(Pathogen) || !CardEffectBudget.KeywordAllowed(flow.Target)) return;

            int pathogenDelta = flow.Source.AddCounters(CounterRules.ToxinCounter, 1, flow.Target);
            CardEffectBudget.CommitKeyword(flow.Target);
            EventManager.Instance.Publish(new CounterChangedEvent
            {
                Target = flow.Source,
                CounterType = CounterRules.ToxinCounter,
                Amount = pathogenDelta,
                Source = flow.Target,
            });
            EventManager.Instance.Publish(new KeywordAppliedEvent
            {
                Target = flow.Source,
                Keyword = Pathogen,
                Detail = $"病原体：{EffectText.Name(flow.Target)} 受到伤害，{EffectText.Name(flow.Source)} 感染 {pathogenDelta} 层毒素",
                Source = flow.Target
            });
        }

        /// <summary>
        /// 7. 剧毒（2026-10-08 指示物转关键词·落定追加式）：受到其战斗伤害的**生物**被消灭——
        ///    伤害照常结算（圣盾/护甲/坚韧正常吸收，实际落定才触发；改写式 return 0 早已出管线；
        ///    2026-10-31 阶段B dealt 口径：生命锁兜住=未实际落定，不触发）；对角色照常落血不消灭
        ///（Deathtouch 口径）；无生命单位走耐久不是生物。
        ///    消灭走 TryKill 消灭口径（不灭经 DeathRules 裁决拦截）；伤害本身已致死的不再重复。
        /// </summary>
        private static void ResolveVenom(in DamageFlow flow)
        {
            if (flow.IsCombat && flow.Dealt > 0 && flow.Source != null && flow.Source.IsAlive
                && flow.Target is Card venomTarget && venomTarget.IsAlive && !venomTarget.IsNonLivingUnit()
                && flow.Source.HasKeyword(Venom) && CardEffectBudget.KeywordAllowed(flow.Source))
            {
                DeathRules.TryKill(venomTarget, DeathCause.DestroyEffect, flow.Source,
                    CardCore.GameCore.Instance?.ZoneManager);
                CardEffectBudget.CommitKeyword(flow.Source);
            }
        }

        /// <summary>
        /// 防护层：圣盾指示物（每层挡一次任意伤害，消耗 1 层）→ 临时护甲指示物（逐点吸收，先于
        /// 永久护甲）→ 护甲指示物（逐点吸收）→ 坚韧指示物（每层 −1，实际拦到即生效——生效后
        /// 层数减半 floor）。
        /// amount 按 ref 递减；归零即全部挡下。（穿透档已删 2026-10-31——一切伤害照走本层。）
        /// 2026-12-13 结构重排（行为零漂移）：四层各自成方法，本方法只排层序；层号即各处注释
        /// 引用的「ApplyPreventionLayers 第 N 层」（CounterRules / IndicatorHandler / LinkAuraSystem /
        /// DamagePipeline）。前三层返回 true=已全挡（amount 置 0），不再进后续层。
        /// </summary>
        private static void ApplyPreventionLayers(Entity source, Entity target, ref int amount)
        {
            if (BlockByDivineShield(source, target, ref amount)) return; // 第 1 层·圣盾
            if (AbsorbByTempArmor(source, target, ref amount)) return; // 第 2 层·临时护甲
            if (AbsorbByArmor(source, target, ref amount)) return; // 第 3 层·护甲
            ReduceByToughness(source, target, ref amount); // 第 4 层·坚韧
            if (amount <= 0) amount = 0;
        }

        /// <summary>第 1 层·圣盾指示物（2026-10-08 指示物化）：每层挡下一次任意伤害（战斗+效果），消耗 1 层
        /// （Entity 级——角色可持有）；多层并存=逐层各挡一次。返回 true=已全挡（amount 置 0）。</summary>
        private static bool BlockByDivineShield(Entity source, Entity target, ref int amount)
        {
            int shieldLayers = target.GetEffectiveCounterCount(CounterRules.DivineShieldCounter);
            if (shieldLayers <= 0) return false;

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
            return true;
        }

        /// <summary>第 2 层·临时护甲指示物（2026-12-03 新增）：与护甲同吸收口径（逐点、每层 1 点、吸收即消耗），
        /// 先于永久护甲吸收（易逝资源先花——对手回合末整清，留着也是过期）；
        /// 吸收口与投放口（AddTempArmorHandler；后手补偿 2026-12-23 起改回永久护甲、不再注入本指示物）同读 TempArmorCounter。
        /// 返回 true=已全挡（amount 置 0）。</summary>
        private static bool AbsorbByTempArmor(Entity source, Entity target, ref int amount)
        {
            int tempArmor = target.GetEffectiveCounterCount(TempArmorCounter);
            if (tempArmor <= 0) return false;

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
                return true;
            }
            return false;
        }

        /// <summary>第 3 层·护甲指示物：逐点吸收（AddArmor 原子写入的 counter 池）。
        /// 2026-10-17 放开为 Entity 级（对齐圣盾/坚韧两层——文档口径"角色可持有"本就如此，
        /// 旧 is Card 过滤=实现漂移；对局准备流程"后手角色护甲"依赖本口吸收）。
        /// 返回 true=已全挡（amount 置 0）。</summary>
        private static bool AbsorbByArmor(Entity source, Entity target, ref int amount)
        {
            int armor = target.GetEffectiveCounterCount(ArmorCounter);
            if (armor <= 0) return false;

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
                return true;
            }
            return false;
        }

        /// <summary>第 4 层·坚韧指示物（2026-10-09 生效自减改版）：每层使本次受到的伤害 −1，实际拦到伤害即生效
        /// ——生效后层数减半（floor；易损的正面镜像——2026-11-09 起易损改全部移除，镜像仅余
        /// 拦减/放大向，消耗口径已分家）；可叠加；Entity 级——角色读数同走此口。
        /// 圣盾/护甲全挡提前 return（坚韧未触及→不减半）。
        /// 施加口=GrantToughnessHandler（GrantToughness 原子，表行 a8f7f476）；换区不清、净化可清。</summary>
        private static void ReduceByToughness(Entity source, Entity target, ref int amount)
        {
            int toughness = target.GetEffectiveCounterCount(CounterRules.ToughnessCounter);
            if (toughness <= 0) return;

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

        // ==================== 退役记录（不参与结算） ====================
        // ==== 战斗法师散射改写 2026-11-01 退役（整段停用；表行 c3112c0b/枚举位/授予映射/常量同批）====
        // 原位置：易损放大之后、落血之前（管线中段）。原口径：战斗伤害改写在**防护层之后、落血之前**——
        // 只有"将要成功造成的伤害"才改写（圣盾/护甲/坚韧完全挡住不触发；部分吸收后仍有剩余→剩余改写，
        // 不再落血）；持有者造成战斗伤害时原目标免受，改为对随机目标（对方存活战场单位+对方角色，逐发
        // 独立抽取重取候选——中途死亡出局、对手全灭即余发空转；随机绕过潜行/不经帷幕收窄——与组合层
        // RandomTarget 绕选择口径一致）造成 1 点**效果伤害**、重复发动次数=自身攻击力（GetPower 含光环
        // 成分，散射时活读）。散射=非战斗路径递归（不再触发战斗法师；被无实体钳 1——单发本就 1 点=无感/
        // 走易损与防护层）；改写只对活体/角色的原目标生效——无生命单位（建筑）受击走耐久管线跳过改写
        //（攻击建筑不被散射化为无效）；持有者沉睡/被「失效」（原缄默，2026-10-31 改名）压制时不改写
        //（战斗伤害照常结算——原 FindVictim 活性校验内联；2026-10-31 沉睡并入统一压制口 SuppressRules）。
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
    }
}
