using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute; // 事件类（CounterChangedEvent 等）与本文件签名所用 Attribute 类型引用
                       //（破败仪典护甲转易损口 2026-12-03 退役——改版后口径见 KeywordRules.ApplyDamageLegacy 破败段）

namespace CardCore
{
    /// <summary>
    /// Entity扩展方法 - 为效果处理器提供必要的API
    /// </summary>
    public static class EntityEffectExtensions
    {
        #region 战斗属性

        // 【三轨制·光环读数咽喉（2026-09-09）】建筑光环（LinkAuraSystem live-query）的属性/关键词
        // 贡献并入以下读数——战斗（LayerEngine 基值也读此处）、伤害管线、SBA、AI 全部经此同源。
        // ⚠ 绕过本组方法直读 _power/_life/_maxLife 的新代码会让光环静默不可见。

        /// <summary>获取攻击力（含建筑光环加成）</summary>
        public static int GetPower(this Entity entity)
        {
            if (entity is Unit unit) return unit.BaseAttack;
            if (entity is Card card) return card._power + GameBoard.LinkAuraSystem.GetPowerBonus(card);
            // 固定角色没有攻击权限。
            if (entity is Player player) return Math.Max(0, player.GetCounterCount(Attribute.CounterRules.HeroAttackCounter));
            return 0;
        }
        /// <summary>轻击与固定攻击方式使用攻击权限。</summary>
        public static bool HasAttackAbility(this Card card)
            => card is CardWrapper w && w.GetData() is CardData d
               && d.Supertype == Cardtype.Creature && d.AttackAbility;

        /// <summary>援护与姿态使用防御权限，禁守令同时封锁两者。</summary>
        public static bool HasGuardAbility(this Card card)
            => card is CardWrapper w && w.GetData() is CardData d
               && d.Supertype == Cardtype.Creature && d.GuardAbility
               && !RuleAuraSystem.ScopeHits(RuleAuraComponents.NoGuardAura, card.GetController());

        /// <summary>获取生命值（含建筑光环加成；伤害扣 _life 原值，断链自动回落）</summary>
        public static int GetLife(this Entity entity)
        {
            if (entity is Player player) return player.Life;
            if (entity is Card card) return card._life + GameBoard.LinkAuraSystem.GetLifeBonus(card);
            return 0;
        }

        /// <summary>获取最大生命值（含建筑光环加成——生命光环上限与当前同加）</summary>
        public static int GetMaxLife(this Entity entity)
        {
            if (entity is Player player) return player.MaxHealth;
            if (entity is Card card)
                return (card._maxLife > 0 ? card._maxLife : card._life) + GameBoard.LinkAuraSystem.GetMaxLifeBonus(card);
            return 0;
        }

        /// <summary>获取当前生命值</summary>
        public static int GetCurrentLife(this Entity entity) => entity.GetLife();

        #endregion

        #region 战斗操作

        /// <summary>
        /// 受到伤害（关键词管线）：经 KeywordRules 结算——圣盾挡一次、护甲指示物逐点吸收、
        /// 坚韧指示物每层 −1（拦到即生效——层数减半）、剧毒致死、吸血（恢复自身）/系命（回复角色）。
        /// 事件链（DamageEvent/CombatDamageEvent/LifeChangeEvent/吸血系命）由管线统一按时序发布。
        /// </summary>
        public static void TakeDamage(this Entity entity, int amount, Entity source, bool isCombat = false)
        {
            Attribute.KeywordRules.ApplyDamage(source, entity, amount, isCombat);
        }

        /// <summary>关键词持有份数（不叠加定案后正常路径恒 0/1；List 保留兼容直加旧档）</summary>
        public static int GetKeywordCount(this Entity entity, string keyword)
        {
            return entity is Card card ? card._keywords.Count(k => k == keyword) : 0;
        }

        /// <summary>
        /// 治疗按实际缺血结算，单次溢出仅尝试增加一层生命上限。绝缘仍可正常回复缺血，
        /// 但不能获得生命指示物。禁疗和治疗转伤害先于上述处理。
        /// </summary>
        public static void Heal(this Entity entity, int amount, ManaType? effectTint = null)
        {
            // 禁疗令（2026-10-29 1b）：受光环影响一方的角色与单位不能回复生命——咽喉最前拦截
            //（先于反疗改写/溢出加层；治疗五入口全经此口，一处收口全覆盖）。
            var healSide = entity is Player healPlayer ? healPlayer : (entity as Card)?.GetController();
            if (healSide != null && RuleAuraSystem.ScopeHits(RuleAuraComponents.NoHealAura, healSide)) return;

            // 反疗改写（2026-10-09 暗牧仪典+反疗指示物，先于溢出加层判定）：治疗改写为等量伤害
            //——改写口/重入闸/光源归因见 RuleAuraComponents.TryRewriteHealAsDamage；
            // 治疗五入口（Heal 原子/吸血/吸取/再生双路）全经此咽喉，一处收口全覆盖。
            if (amount > 0 && RuleAuraComponents.TryRewriteHealAsDamage(entity, amount)) return;

            int lifeBefore = entity.GetLife(); // 事件收口（2026-11-13 A4）：HealEvent 单点发布——
            // 吸血/系命/再生/吸取/溢出五路全在此拿「实际回血量」，调用方不再各自补发（防同次回复双行）。

            if (entity is Player player)
            {
                int cap = player.MaxHealth;
                int raw = player.Life + amount;
                int over = raw - cap;
                if (over > 0 && player.AddCounters(Attribute.CounterRules.LifeUpCounter, 1) > 0)
                { // 层记录（换区清除型；角色无换区即常驻）
                    player.IncreaseMaxHealth(1);                                  // 层效果：上限+当前同加
                    player.Life = player.MaxHealth;                                // 实得=新上限，剩余溢出截断
                }
                else
                {
                    player.Life = System.Math.Min(raw, cap);
                }
            }
            else if (entity is Card card)
            {
                if (card._maxLife < card._life) card._maxLife = card._life; // 未初始化兜底：先对齐再判溢出
                int cap = card._maxLife;
                int raw = card._life + amount;
                int over = raw - cap;
                if (over > 0)
                {
                    Attribute.CounterRules.AddStatCounter(card, Attribute.CounterRules.LifeUpCounter, 1);
                    card._life = card._maxLife; // AddStatCounter 已 +1/+1，实得=新上限，剩余溢出截断
                }
                else
                {
                    card._life = System.Math.Min(raw, cap);
                }

                // SBA 窗口救回（2026-09-15）：战场标死卡（伤害致死未送墓）治疗回到有效生命 >0 → 撤销标死，
                // SBA 到点重查两类捕获（!IsAlive / toughness≤0）均不命中 → 不送墓、亡语不触发。
                // 清归因档防陈旧死因残留。
                // 连锁内 LIFO 的后置治疗救回先置伤害的标死单位，正是「到点重查」的规则语义。
                if (!card.IsAlive
                    && card._life + GameBoard.LinkAuraSystem.GetLifeBonus(card) > 0
                    && card.GetZone() == Zone.Battlefield)
                {
                    card.IsAlive = true;
                    card._pendingDeathCause = null;
                    card._pendingDeathSource = null;
                    GameActions.Crumb($"[HEAL] 救回成功 {card.ID} life={card._life}"); // 取证：救回路径是否命中
                }
                else if (!card.IsAlive)
                {
                    GameActions.Crumb($"[HEAL] 未救回 {card.ID} life={card._life} " +
                                      $"bonus={GameBoard.LinkAuraSystem.GetLifeBonus(card)} zone={card.GetZone()}");
                }
            }

            // HealEvent 单点收口（2026-11-13 A4 战报补全）：按**实际回血量**发布（Amount=实得、
            // Overfill=截断量）；实得 0（被拦）不发——零值行零浮字。此前仅 Heal 原子/吸取
            // 两处 handler 手动发布，吸血/系命（直接 stealer.Heal）/再生/溢出全漏（G4）。
            // effectTint（2026-11-13 战场美术 L4-1）：Heal 原子发布方传原子行费用基准主色——
            // 回复粒子吃效果色；其余调用方缺省 null=表现层回落绿。
            // 发布走 GameCore 路由口（与被删的 handler PublishEvent 同语义——触发器 OnRoutedEvent
            // 须能看见 HealEvent：奖励时点订阅在路由层，裸 EventManager 发布触发器不可见）。
            int healed = entity.GetLife() - lifeBefore;
            if (healed > 0)
            {
                var healedEvent = new HealEvent
                {
                    Target = entity,
                    Amount = healed,
                    Overfill = Math.Max(0, amount - healed),
                    Source = null,
                    EffectTint = effectTint,
                };
                if (GameCore.Instance != null) GameCore.Instance.PublishEvent(healedEvent);
                else EventManager.Instance.Publish(healedEvent);
            }
        }

        #endregion

        #region 横置状态（已删）
        // IsTapped / CanTap / Tap / Untap 已随 2026-12-25 定稿版体力规则删除——生物不再横置，
        // 行动许可与消耗统一走 StaminaRules（CanAct / CanSpendStamina / SpendStamina / RestoreStamina）；
        // 地牌（元素池 PooledCard）的横置/恢复是资源机制，仍在 PooledCard.IsTapped 上。
        #endregion

        #region 属性修改

        /// <summary>修改攻击力</summary>
        public static void ModifyPower(this Entity entity, int amount)
        {
            if (entity is Unit unit) unit.BaseAttack += amount;
            else if (entity is Card card) card._power += amount;
        }

        /// <summary>修改生命值</summary>
        public static void ModifyLife(this Entity entity, int amount)
        {
            if (entity is Player player) player.Life += amount;
            else if (entity is Card card) card._life += amount;
        }

        /// <summary>设置攻击力</summary>
        public static void SetPower(this Entity entity, int value)
        {
            if (entity is Unit unit) unit.BaseAttack = value;
            else if (entity is Card card) card._power = value;
        }

        /// <summary>设置生命值</summary>
        public static void SetLife(this Entity entity, int value)
        {
            if (entity is Player player) player.Life = value;
            else if (entity is Card card) card._life = value;
        }

        #endregion

        #region 区域与控制权

        /// <summary>获取当前区域</summary>
        public static Zone GetZone(this Entity entity)
        {
            if (entity is Card card) return card._zone;
            return Zone.None;
        }

        /// <summary>设置当前区域</summary>
        public static void SetZone(this Entity entity, Zone zone)
        {
            if (entity is Card card) card._zone = zone;
        }

        /// <summary>获取控制者</summary>
        public static Player GetController(this Entity entity)
        {
            if (entity is Card card) return card._controller;
            return null;
        }

        /// <summary>设置控制者</summary>
        public static void SetController(this Entity entity, Player controller)
        {
            if (entity is Card card) card._controller = controller;
        }

        /// <summary>获取拥有者</summary>
        public static Player GetOwner(this Entity entity)
        {
            if (entity is Card card) return card._owner ?? card._controller;
            return null;
        }

        /// <summary>设置拥有者</summary>
        public static void SetOwner(this Entity entity, Player owner)
        {
            if (entity is Card card) card._owner = owner;
        }

        #endregion

        // 效果标记（EffectTargetFlags/HasFlag/AddFlag/RemoveFlag）已删（2026-10-13）：
        // 早期目标免疫脚手架，全仓零逻辑消费（唯一触及=DTO 序列化往返常量）——
        // 目标不可选的现行口径=IsHiddenFromTargeting（潜行指示物+生效条件/隐密关键词）+
        // TargetResolver.ExcludeUnselectable 显示层。

        #region 关键词

        /// <summary>
        /// 添加关键词（兼容垫片：不带轨别=Temp——最接近现状的清除语义，换区/净化皆可清）。
        /// duration 形参保留签名兼容；三轨制定案后持续时间由台账轨别承载，不再走 DurationType
        /// （修复旧账：duration 形参自始被忽略，现由 KeywordLane 表达同类语义）。
        /// </summary>
        public static void AddKeyword(this Entity entity, string keyword, DurationType duration = DurationType.Permanent)
            => AddKeyword(entity, keyword, KeywordLane.Temp);

        /// <summary>
        /// 添加关键词（带轨别咽喉）：_keywords 唯一真身（Contains 去重、幂等）；
        /// 台账按关键词全轨唯一——不叠加定案（2026-10-08；2026-10-09 修订彻底不叠加）：
        /// 新实例取代旧实例（值/次数/来源/轨别刷新），**跨轨不并存、互不补充**
        /// （附加状态不补文本份、文本份不补附加份——取代制下双轨只承载存储/清除语义，
        /// 不是两份可各自消耗的存量）。
        /// </summary>
        public static void AddKeyword(this Entity entity, string keyword, KeywordLane lane, Entity source = null)
            => AddKeyword(entity, keyword, lane, source, 1, 1);

        /// <summary>参数化添加关键词（2026-10-07 值化 + 2026-10-08 不叠加 + 2026-10-09 全轨取代）：
        /// 实例值与生效次数入台账（Value≤0 兜底 1；Limit 1/2/3，-1=无限）；
        /// 同关键词**无论轨别**新实例取代旧实例（旧条目移除、新条目入账，不叠加）。
        /// 2026-12-03 场地概念移除：关键词授予不再有场地闸（印刷轨/效果轨同口径）。</summary>
        public static void AddKeyword(this Entity entity, string keyword, KeywordLane lane, Entity source, int value, int limit)
        {
            if (entity == null) return;
            if (!entity._keywords.Contains(keyword))
                entity._keywords.Add(keyword);
            for (int i = entity._keywordGrants.Count - 1; i >= 0; i--)
            {
                var g = entity._keywordGrants[i];
                if (g.Keyword == keyword)
                    entity._keywordGrants.RemoveAt(i); // 取代制（2026-10-09 全轨）：同关键词旧实例全移除，不限轨别
            }
            entity._keywordGrants.Add(new KeywordGrant
            {
                Keyword = keyword, Lane = lane, Source = source,
                Value = value <= 0 ? 1 : value, Limit = limit,
            });
        }

        /// <summary>关键词实例值（不叠加定案 2026-10-08；2026-10-09 全轨取代）：同关键词全轨仅一实例，
        /// 读当前实例 Value（多实例循环仅兜底旧档，非并存取 Max）；台账缺失（旧档/直改 _keywords）持有即 1。
        /// 运行时消费者已清零（坚韧 2026-10-08 指示物化、守护配对制无限次）——留作不叠加台账读数。</summary>
        public static int GetKeywordValue(this Entity entity, string keyword)
        {
            if (entity == null) return 0;
            if (!entity._keywords.Contains(keyword)) return 0;
            int best = 0;
            foreach (var g in entity._keywordGrants)
                if (g != null && g.Keyword == keyword && g.Value > best)
                    best = g.Value;
            return best > 0 ? best : 1;
        }

        /// <summary>关键词实例生效次数上限/回合（不叠加定案 2026-10-08；2026-10-09 全轨取代）：
        /// 读当前实例 Limit（-1=无限；多实例循环仅兜底旧档，非并存取 Max）；台账缺失兜底=持有即 1。
        /// 光环形态不设闸（恒无限）。</summary>
        public static int GetKeywordLimit(this Entity entity, string keyword)
        {
            if (entity == null) return 0;
            if (!entity._keywords.Contains(keyword)) return 0;
            int best = 0;
            foreach (var g in entity._keywordGrants)
            {
                if (g == null || g.Keyword != keyword) continue;
                if (g.Limit < 0) return -1;
                if (g.Limit > best) best = g.Limit;
            }
            return best > 0 ? best : 1;
        }

        /// <summary>
        /// 移除关键词（消耗型）：撤掉台账实例（2026-10-09 全轨取代制下同关键词仅剩单份，
        /// 倒序取最近授予兼容旧档多份）；消耗即整词撤除，**无跨轨回补**
        ///（文本份不补附加份、附加份不补文本份——再次生效须有新授予=全新实例，非存量接续）。
        /// </summary>
        public static void RemoveKeyword(this Entity entity, string keyword)
        {
            if (entity == null) return;
            for (int i = entity._keywordGrants.Count - 1; i >= 0; i--)
            {
                if (entity._keywordGrants[i].Keyword == keyword)
                {
                    entity._keywordGrants.RemoveAt(i);
                    break;
                }
            }
            bool stillHeld = false;
            foreach (var g in entity._keywordGrants)
                if (g.Keyword == keyword) { stillHeld = true; break; }
            if (!stillHeld)
                entity._keywords.RemoveAll(k => k == keyword);
        }

        /// <summary>印刷关键词按当前攻击或最大生命逐词校验，建筑自带重甲和绝缘。光环授予的关键词按实时范围读取。</summary>
        public static bool HasKeyword(this Entity entity, string keyword)
        {
            if (entity == null) return false;
            if (keyword == "DoubleStrike" || keyword == "Siege" || keyword == "Sweep" || keyword == "Pierce") return false;
            if (keyword == Attribute.KeywordRules.HeavyArmor) keyword = Attribute.KeywordRules.Spellban;
            if (entity is Card card)
            {
                if (keyword == Attribute.KeywordRules.Insulator) return Attribute.InsulatorRules.IsActive(card);
                if (keyword == Attribute.KeywordRules.Spellban && card.GetZone() == Zone.Battlefield
                    && Attribute.CounterRules.UsesDurabilityEconomy(card)) return true;
                if (Attribute.SuppressRules.IsAutoSuppressed(card)) return false;
                return (card._keywords.Contains(keyword) && Attribute.KeywordThreshold.MeetsCurrent(card, keyword))
                    || GameBoard.LinkAuraSystem.HasAuraKeyword(card, keyword);
            }
            return entity._keywords.Contains(keyword) && !Attribute.SuppressRules.IsAutoSuppressed(entity);
            // —— 2026-11-05 关键词生物专属定案：角色光环读数注释下线（LinkAuraSystem 角色投递
            //    入口同批注释；部分关键词不适合角色，无工期逐条筛选，恢复时两处同步解开）——
            // if (entity is Player player) return GameBoard.LinkAuraSystem.HasAuraKeyword(player, keyword);
        }

        #endregion

        #region 指示物

        /// <summary>
        /// 添加指示物（Entity 级：角色/卡牌同构）。amount 可为负（攻/血/费指示物带符号）。
        /// source = 施加方（指示物来源定案：正量登记，净量归零丢弃；GetCounterSource 查询）。
        /// 返回实际落账增量（铭刻 +1 含在内；属性类被绝缘体清零=0；负量移除返回负值）——调用方
        /// CounterChangedEvent 一律发此返回值（2026-10-31 实际增量子单源定案：战报/浮字/卡面
        /// 三层读数不漂移）。
        /// 回合时钟重载已删（2026-10-08 死路径清理）：限时持续由 CounterSpec 的
        /// Duration/TickPolicy 声明驱动，不再随施加传 turns。
        /// </summary>
        public static int AddCounters(this Entity entity, string counterType, int amount, Entity source = null,
            Attribute.CounterGrantKind kind = Attribute.CounterGrantKind.Effect)
        {
            if (entity == null) return 0;

            if (amount > 0)
            {
                var side = entity is Player p ? p : (entity as Card)?.GetController() ?? (entity as Card)?.GetOwner();
                var spec = Attribute.CounterRules.Find(counterType);
                // 绝缘在写入前拒绝游戏指示物，过载、遗忘等系统状态始终可写。
                if (kind != Attribute.CounterGrantKind.Init && spec?.Class != Attribute.CounterClass.System && Attribute.InsulatorRules.IsActive(entity)) return 0;

                // 禁疗令扩版（2026-11-06；2026-12-03 再扩：临时护甲同收）：受光环影响一方的角色与
                // 单位不能添加护甲（含临时护甲）——与「不能回复生命」（Heal 咽喉）同光环同侧收口；
                // 护甲/临时护甲正量投放全经此咽喉（护甲原子/临时护甲原子/活体护甲同收），负量移除
                // 不拦（伤害吸收照常）；被拦投放不进铭刻 +1。
                if ((counterType == Attribute.KeywordRules.ArmorCounter
                     || counterType == Attribute.KeywordRules.TempArmorCounter)
                    && side != null
                    && RuleAuraSystem.ScopeHits(RuleAuraComponents.NoHealAura, side))
                    return 0;

                // 铭刻（2026-10-31）：只作用于**场上单位**（战场卡——生物+建筑）：受光环影响一方的
                // 场上单位被添加指示物时层数+1；角色/手牌/牌库的指示物不受影响。排在绝缘体压制闸
                // 之后——被清零的投放（沉睡/缄默/属性类）不进铭刻 +1，其余照常；系统指示物不加深
                //（特殊裁定终稿：系统指示物不受影响——倒计时/死亡计数等引擎主干层不沾）。
                if (entity is Card unit && unit.GetZone() == Zone.Battlefield && side != null
                    && (spec == null || spec.Class != Attribute.CounterClass.System)
                    && RuleAuraSystem.ScopeHits(RuleAuraComponents.InscriptionAura, side))
                    amount += 1;
            }

            if (!entity._counters.ContainsKey(counterType))
                entity._counters[counterType] = 0;
            entity._counters[counterType] += amount;

            // 来源登记（与计数同生命周期：正量记施加方，净量归零丢弃）
            if (amount > 0 && source != null)
                entity._counterSources[counterType] = source;
            else if (entity._counters[counterType] <= 0)
                entity._counterSources.Remove(counterType);

            // 在写入状态的当刻打断，不能因同一条效果内随即解冻或唤醒而保留预警。
            if (amount > 0 && entity is Card && (counterType == Attribute.KeywordRules.FreezeCounter
                || counterType == Attribute.KeywordRules.SleepCounter || counterType == Attribute.CounterRules.NullifyCounter))
                Effects.ChargeSystem.ValidatePending(GameCore.Instance);
            return amount;
        }

        /// <summary>查询指示物施加方（最后施加的来源；无来源/未登记返回 null）</summary>
        public static Entity GetCounterSource(this Entity entity, string counterType)
            => entity != null && entity._counterSources.TryGetValue(counterType, out var src) ? src : null;

        /// <summary>获取指示物数量（净量；带符号指示物可为负）</summary>
        public static int GetCounterCount(this Entity entity, string counterType)
        {
            if (entity != null && entity._counters.TryGetValue(counterType, out var count))
                return count;
            return 0;
        }

        /// <summary>绝缘只屏蔽游戏指示物读数。系统状态仍按真实层数读取。</summary>
        public static int GetEffectiveCounterCount(this Entity entity, string counterType)
        {
            int raw = entity.GetCounterCount(counterType);
            if (raw <= 0) return 0;
            if (entity is Card card
                && card.GetZone() == Zone.Battlefield
                && card.HasKeyword(Attribute.KeywordRules.Insulator))
            {
                var spec = Attribute.CounterRules.Find(counterType);
                if (spec == null || spec.Class != Attribute.CounterClass.System) return 0;
            }
            return raw;
        }

        /// <summary>
        /// 隐藏判定（不可被攻击/效果指定的统一口径；2026-11-02 潜行改版单源）：
        /// 隐密关键词（持续版，恒生效）；或持有潜行层**且生效条件满足**——持有方场上须另有
        /// 「未潜行且未隐密」的友方实体（战场单位或角色），全员隐藏时潜行整体失效
        ///（总得有人暴露——表行 2addfe0c 文案口径）。消费口：CombatSystem.CanAttackTarget /
        /// TargetResolver.ExcludeUnselectable（EffectHandlerRegistry 弹窗域六处汇于此）/
        /// BattleScreen 攻击失败文案复算。其他实体的隐藏按直读口径（不走本方法——潜行条件互查会递归）。
        /// </summary>
        public static bool IsHiddenFromTargeting(this Entity entity)
        {
            if (entity == null) return false;
            if (entity.HasKeyword(Attribute.KeywordRules.Concealed)) return true;
            if (entity.GetEffectiveCounterCount(Attribute.CounterRules.StealthCounter) <= 0) return false;

            // 生效条件：己方（持有方）场上须有其他未潜行/未隐密实体——战场单位或角色
            var controller = entity is Player p ? p : (entity as Card)?.GetController();
            if (controller == null) return true; // 无控制者可判（异常态）：按持有即生效回落
            var zoneManager = GameCore.Instance.ZoneManager;
            if (zoneManager == null) return true; // 无局可查（早于 InitGame 的夹具态）：同上回落
            foreach (var c in zoneManager.GetCards(controller, Zone.Battlefield))
                if (!ReferenceEquals(c, entity)
                    && !(c.GetEffectiveCounterCount(Attribute.CounterRules.StealthCounter) > 0
                         || c.HasKeyword(Attribute.KeywordRules.Concealed)))
                    return true;
            // 角色也是「友方单位」的一例（2026-11-02 用户定案）；持有者即角色时不自查
            return !(entity is Player)
                && !(controller.GetEffectiveCounterCount(Attribute.CounterRules.StealthCounter) > 0
                     || controller.HasKeyword(Attribute.KeywordRules.Concealed));
        }

        // 不可指定（Untargetable）已于 2026-12-26 随关键词表删行清除（IsUntargetableByEffects 同批删除）。

        /// <summary>移除指示物（计数下限 0）</summary>
        public static void RemoveCounters(this Entity entity, string counterType, int amount)
        {
            if (entity != null && entity._counters.TryGetValue(counterType, out var count))
            {
                entity._counters[counterType] = Math.Max(0, count - amount);
            }
        }

        #endregion

        #region 特殊状态

        /// <summary>
        /// 冻结（2026-09-13 定案；2026-10-08 层即持续；**2026-12-25 定稿版改版**）：放置冻结指示物——
        /// 层=持续回合数，持有者回合末 −1、归零解除（叠加=延长）；持有期间**无法消耗体力行动**
        ///（StaminaRules.CanAct）并打断蓄力；不再体力（生物体力已移除）。
        /// layers：指示物层数=回合数（Value 掷值，缺省 1）。
        /// source = 施加方。
        /// </summary>
        public static void Freeze(this Entity entity, int layers = 1, Entity source = null)
        {
            if (entity is Card card)
            {
                card.AddCounters(Attribute.KeywordRules.FreezeCounter, System.Math.Max(1, layers), source);
                // 蓄力打断（2026-12-25 定稿版）：冻结中的蓄力者蓄力中断
                Effects.ChargeSystem.Interrupt(GameCore.Instance, card, "蓄力者被冻结");
            }
        }

        /// <summary>是否冻结（冻结指示物 &gt; 0；效果口径读数——绝缘体单位冻结层不生效）</summary>
        public static bool IsFrozen(this Entity entity)
        {
            return entity is Card card && card.GetEffectiveCounterCount(Attribute.KeywordRules.FreezeCounter) > 0;
        }

        /// <summary>移除所有减益：清空全部负面指示物（CounterRules 极性口径；体力不在此恢复）。
        /// 系统指示物不清（2026-12-13：系统指示物不受净化与驱散影响，如负面极性的过载）。
        /// 旧 Silenced/Weakened 减益关键词死行已删（2026-10-08）——负面状态统一走指示物（沉默=SilenceCounter）。</summary>
        public static void RemoveAllDebuffs(this Entity entity)
        {
            if (entity is Card card)
            {
                Attribute.CounterRules.ClearNegative(card);
            }
        }

        #endregion

        #region 复制与转化

        /// <summary>创建副本</summary>
        public static Entity CreateCopy(this Entity entity)
        {
            if (entity is Card card)
            {
                // TODO: 实现卡牌复制逻辑
                return null;
            }
            return null;
        }

        /// <summary>无效化</summary>
        public static void Negate(this Entity entity)
        {
            if (entity is Card card) card._isNegated = true;
        }

        /// <summary>无效化卡牌</summary>
        public static void Nullify(this Entity entity)
        {
            if (entity is Card card) card._isNullified = true;
        }

        /// <summary>修改费用</summary>
        public static void ModifyCost(this Entity entity, int amount)
        {
            if (entity is Card card) card._costModifier += amount;
        }

        /// <summary>获取费用</summary>
        public static int GetCost(this Entity entity)
        {
            if (entity is Card card) return card._baseCost + card._costModifier;
            return 0;
        }

        /// <summary>设置基础费用</summary>
        public static void SetCost(this Entity entity, int value)
        {
            if (entity is Card card) card._baseCost = value;
        }

        #endregion

        #region 玩家扩展

        /// <summary>增加额外回合</summary>
        public static void AddExtraTurn(this Player player)
        {
            GameCore.Instance?.TurnEngine?.GrantExtraTurn(player);
        }

        /// <summary>跳过下一回合</summary>
        public static void SkipNextTurn(this Player player)
        {
            GameCore.Instance?.TurnEngine?.SkipNextTurnFor(player);
        }

        #endregion
    }

    /// <summary>
    /// Card扩展字段 - 为Card类添加效果处理所需的私有字段
    /// </summary>
    public partial class Card
    {
        // 战斗属性
        internal int _power = 0;
        internal int _life = 1;
        internal int _maxLife = 1;
        /// <summary>体力（2026-12-25 定稿版：取代生物横置驱动一切行动——移动/普攻/守卫各 1 点，
        /// 主动/自动效果 max(1, 六边形格距)；己方准备阶段恢复至 _maxStamina）。生物卡面下限 1；
        /// 非生物（奇迹/建筑/地牌）恒 0。进网络快照（SerializableRuntimeCardState.Stamina/MaxStamina）。</summary>
        /// <summary>当前开启的姿态。与印刷卡允许选择的防御方式分开。</summary>
        public DefenseStyle Stance { get; internal set; }
        internal int _stamina = 0;
        internal int _maxStamina = 0;
        internal int _baseCost = 0;
        internal int _costModifier = 0;

        // 状态（_isTapped 已随 2026-12-25 定稿版体力规则删除）
        internal bool _isNegated = false;
        internal bool _isNullified = false;
        internal Zone _zone = Zone.None;
        internal Player _controller;
        internal Player _owner;

        // 宣言确认手牌的"已展示"标记：翻开过即公开，未展示卡不可被宣言确认重复指定；
        // 回到手牌（任何来源）即重置为未展示。
        internal bool _isRevealed = false;

        // 出牌两阶段（2026-10-04 定案）：带代价的卡声明期先算代价——预选代价目标暂存于此，
        // cast 结算付费步经 CostContext.PreselectedCostTargets 消费（响应窗口内不重选；消费后清空）。
        // 代价无目标时 PlayCard 直接拒发（卡的发动无效）。运行时瞬态，不序列化。
        // 2026-10-16 组装效果代价：按 payload 原子序逐原子存候选（无域原子位=null）。
        internal List<List<Entity>> _pendingCostTargets = null;

        // 声明来源区（2026-10-04 本轮定案）：cast 结算期「代价无有效目标→发动失败回退」需要原路退回
        //（手牌路径回手牌；墓地视手牌路径回墓地，不白赚挪区）。声明时写入，回退消费后清空。运行时瞬态，不序列化。
        internal Zone _pendingCastFromZone = Zone.None;

        // 死亡归因留档（2026-09-07 定案）：伤害/流失路径只标死不送墓（落墓由 SBA 泵处理），
        // 死因与死亡来源随尸体留存，SBA/即时路径送墓时经 TryKill 消费并清档。
        // DamageLethal→伤害来源；LifeLoss→效果来源；null=减益/状态动作（无来源）。
        internal Attribute.DeathCause? _pendingDeathCause = null;
        internal Entity _pendingDeathSource = null;

        // 延迟死亡标记（2026-10-29 阶段3b，DelayedDeathAura 改写光环）：本命已用一次延迟改写——
        // 到点 TryKill 不再改写（防无限延迟）；换区/真实死亡清（DeathRules.OnZoneChanged/TryKill）。
        // 进网络快照（SerializableRuntimeCardState.DelayedDeath——回放/对拍确定性）。
        internal bool _delayedDeath = false;

        /// <summary>是否已被宣言确认翻开（已展示；入手时重置）</summary>
        public bool IsRevealed => _isRevealed;

        // 关键词和指示物。
        // _keywords 与 _counters 均已上移至 Entity 基类（角色=普通生物单位的
        // 世界观定案：Player 同构持有；剧毒/毒素指示物可指向玩家）。
        // List 而非 HashSet：重复叠加允许（历史例：双坚韧——2026-10-08 指示物化后坚韧走指示物叠加，
        // 关键词份数叠加留给消耗型计数），
        // 普通授予路径的「唯一性」由 AddKeyword 的 Contains 检查保证。

        // ===== 战斗状态（关键词行为；核心规则字段，非棋盘坐标） =====

        // 入场即有行动权限，实际行动受体力和状态限制。

        /// <summary>本回合已攻击次数台账（纯统计：2026-09-10 体力即上限定案后非发动门槛，
        /// CardPipelineVerifier 激励再攻锚消费此计数；己方回合开始清零）</summary>
        public int AttacksThisTurn { get; set; } = 0;

        /// <summary>记录入场回合，供事件和条件查询，不限制登场行动。</summary>
        public int EnteredTurn { get; set; } = -1;

        // IsTemporary 已删（2026-10-10 回响临时指示物化）：临时卡=持 1 层 CounterRules.TempCounter
        //（临时指示物）——回合末例程/地牌资格守卫一律读指示物（GetCounterCount(TempCounter) > 0）。

        /// <summary>衍生物标记（2026-10-03 地牌资格定案）：SummonToken 生成的实例不作地牌
        ///（CanServeAsLand 拒绝——衍生物=真实生物卡实例，CardWrapper 判定拦不住，需显式标记）。
        /// 运行时标记不入序列化（身份/观测/计价全走真实卡数据——快照无需区分）。</summary>
        public bool IsToken { get; set; } = false;

        // ===== 地牌状态三件套已删（2026-10-11 资源重做：指示物/耗竭/回手余量随锁色定案退役）——
        // 地牌权威态只在 ElementPool.PooledCard（LockedColor+IsTapped），卡上无持久字段 =====
    }
}

namespace CardCore.Attribute
{
    /// <summary>指示物投放档（2026-10-31 沉睡/免疫时序定案）：显式命名投放性质——压制闸豁免
    /// 只认本枚举传参，禁止藏在 AddCounters 咽喉里认瞬态标记的静默特判。
    /// Effect=效果/关键词常规投放（过全部压制闸）。</summary>
    public enum CounterGrantKind
    {
        /// <summary>常规投放（默认档）：过全部获得闸</summary>
        Effect,
        /// <summary>引擎初始化（2026-12-03 场地概念移除后只保留「带自动效果建筑」闸）：入场耐久等
        /// 引擎主干驱动——不属「赋予」，不过建筑效果闸/禁疗令等（EquipRules.OnEnterBattlefield /
        /// MorphSystem 初始化走此档）。</summary>
        Init,
    }

    /// <summary>绝缘仅在战场生效。建筑固有，生物按印刷门槛或光环授予判定。</summary>
    public static class InsulatorRules
    {
        // 直接读取印刷状态，避免 SuppressRules → HasKeyword → SuppressRules 递归。
        public static bool IsActive(Entity entity)
            => entity is Card card && card.GetZone() == Zone.Battlefield
               && (CounterRules.UsesDurabilityEconomy(card)
                   || (card._keywords.Contains(KeywordRules.Insulator) && KeywordThreshold.MeetsCurrent(card, KeywordRules.Insulator))
                   || GameBoard.LinkAuraSystem.HasAuraKeyword(card, KeywordRules.Insulator));
    }

    /// <summary>失效、沉睡和系统过载独立判定。绝缘不豁免过载。</summary>
    public static class SuppressRules
    {
        /// <summary>主动效果是否被压（沉默&gt;0 或 沉睡&gt;0）——镜像 CanActivate 闸
        ///（沉默只拦主动不进自动口；沉睡两口都压）</summary>
        public static bool IsActiveSuppressed(int silence, int sleep)
            => silence > 0 || sleep > 0;

        /// <summary>自动效果/本体关键词是否被压（沉睡&gt;0 或 失效&gt;0）——计数原语</summary>
        public static bool IsAutoSuppressed(int nullify, int sleep)
            => nullify > 0 || sleep > 0;

        /// <summary>是否被自动效果压制（沉睡&gt;0 或 失效&gt;0；绝缘体在场时恒 false——
        /// 两者对该单位是死层，2026-11-09 定案）。
        /// 【2026-11-10 语义修复】过载**不在本口**：本读数被 HasKeyword 全局读与
        /// GuardianRules.FindGuardian 等静态关键词消费——过载只压「自动触发/主动/高危关键词/
        /// 攻守宣言」（§11.5 四压制口），不能经此泄漏成「压所有关键词」。触发队列口
        /// （TriggerEngine.FindMatchingEffects / StackEngine.ProcessTriggeredEffects）
        /// 另行显式查 IsOverloaded。</summary>
        public static bool IsAutoSuppressed(Entity entity)
            => entity != null
               && !InsulatorRules.IsActive(entity)
               && IsAutoSuppressed(entity.GetCounterCount(CounterRules.NullifyCounter),
                   entity.GetCounterCount(KeywordRules.SleepCounter));

        /// <summary>过载读数（§11.4）：只读 Overload 指示物裸计数——不受绝缘体影响、
        /// 不吃层效果（系统冻结豁免）。过载期间主动/自动效果与自动触发型关键词失效；
        /// 静态关键词（守护/警戒/先攻等）与指示物不压（§11.5）。</summary>
        public static bool IsOverloaded(Entity entity)
            => entity != null && entity.GetCounterCount(CounterRules.OverloadCounter) > 0;
    }
}
