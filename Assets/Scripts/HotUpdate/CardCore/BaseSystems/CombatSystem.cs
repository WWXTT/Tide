using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 战斗阶段状态
    /// </summary>
    public enum CombatPhase
    {
        /// <summary>非战斗阶段</summary>
        None,
        /// <summary>选择攻击者</summary>
        SelectAttacker,
        /// <summary>攻击宣言</summary>
        DeclareAttack,
        /// <summary>选择阻挡者</summary>
        SelectBlocker,
        /// <summary>阻挡宣言</summary>
        DeclareBlock,
        /// <summary>伤害计算</summary>
        DamageCalculation,
        /// <summary>伤害结算</summary>
        DamageDealing,
        /// <summary>战斗结束</summary>
        EndCombat
    }

    /// <summary>
    /// 战斗参与者
    /// </summary>
    public class CombatParticipant
    {
        public Entity Entity { get; set; }
        public Player Controller { get; set; }
        public bool IsAttacking { get; set; }
        public bool IsBlocking { get; set; }
        public Entity BlockedTarget { get; set; }
        public Entity BlockedBy { get; set; }
        public int AssignedDamage { get; set; }

        /// <summary>直接指定模型下宣言的攻击目标（随从或玩家）。阻挡流程的 BlockedBy 优先于此。</summary>
        public Entity DeclaredTarget { get; set; }
    }

    /// <summary>
    /// 战斗系统（2026-09-16 战斗接入栈机器定案重写）：
    /// 攻击=速度0栈对象（逐攻击开窗）、守卫=速度1响应——战斗三段在栈结算分支执行：
    /// ① 攻击目标变更（守卫结算改写攻击目标）② 战斗结算（ResolvePair）③ 死亡处理
    /// （由栈机器 SBA 轮统一接管——战斗死亡与效果致死同口径，救场窗口自然覆盖）。
    /// 旧批次模型（会话/阻挡阶段/ExecuteDamage 批结算/EndCombat 直执泵）全部退役。
        /// 体力在**战斗结算完成后**支付（2026-10-15 定案：双方以可用状态完成战斗——战斗期间
        /// 攻击者照常输出、拦截守卫照常反击，战斗结束后攻击者与守卫才体力；确定进入战斗才支付，
        /// 到点重查，宣言期零支付）。
    ///
    /// 战斗为双向结算（定案）：随从互殴双方同时互致伤害；角色（玩家）被攻击同样有反伤——
    /// 反伤力=角色攻击指示物层数（2026-10-07 弹药定案，武器系统退役；见类内"角色参战"块注释）。
    ///
    /// 关键词行为（定案；2026-09-16 攻/守效果化修订）：
    /// - 可用性统一走体力：入场即可用（2026-10-17 取消体力入场）；冲锋的登场解体力成为空操作、
    ///   突袭残留紊乱指示物一回合（期间不能以玩家为目标）；攻击/拦截/主动均以有体力为资格，
    ///   体力即上限——激励恢复体力即可再动
        /// - 攻击 = 速度0主动效果（2026-11-06 opt-in：卡面声明才有攻资格，无资格不能攻；标准速度门 0≥计数器——连锁中不可宣）；
        ///   守卫 = 速度1响应拦截（2026-11-06 opt-in：卡面声明才有守资格，无资格不能拦）：响应窗口内入栈，结算期改写攻击
        ///   目标并登记 GuardBlocker——守卫以可用状态参战照常反击，体力随攻击结算在战斗完成后支付
        /// - 警戒：力竭（自身先前动作所致）的防守者也能造成战斗伤害（见 ResolvePair）
    /// - 帷幕（原嘲讽，2026-09-13 更名）：不拦攻击（只吸引效果目标）；攻击侧目标强制由守卫拦截承担
    /// - 潜行（2026-10-08 指示物化）：不可被指定为攻击/效果目标（判定单源 IsHiddenFromTargeting，
    ///   生效须己方场上另有未潜行友方单位/角色——2026-11-02 改版，全员隐藏时不保护）；
    ///   宣言攻击结算/守卫拦截/主动发动效果各消耗 1 层（实际受伤不消耗——2026-11-02 改版）
    /// - 先攻/连击：先攻步先行结算（死者不反击）；连击两步均结算
    /// - 缴械：攻击结算时被攻击的目标无法反击（对角色目标同样生效——压制角色反伤）
        /// - 碾压（2026-11-09 溅射域改版）：战斗伤害结算时对**宣言原目标**及其左右邻格占用者各造成
    ///   一次相同的战斗伤害——占用者不限类别：生物/建筑（耐久体，全额扣耐久）/角色（邻格=角色格时
    ///   直伤角色）照打；守卫拦截只拦住原目标的主战斗伤害（目标改写为守卫者），战斗仍发生在
    ///   原被攻击者那一格，溅射域恒取原目标邻格（受拦截不受影响）；攻角色时原目标=角色（Player），
    ///   溅射域=角色格左右邻格（RoleAdjacentResolver 注入，7×7 布局下角色居侧列端头各仅一格在盘）；
    ///   地牌行与单位区不同排，E/W 邻格天然不含地牌
    /// - 剧毒/吸血/系命/圣盾/护甲/坚韧：伤害经 KeywordRules.ApplyDamage 统一结算
    /// </summary>
    public class CombatSystem
    {
        /// <summary>
        /// 邻接解析扩展点（碾压）：目标随从 → 其左右同排（E/W）邻格占用者。
        /// 默认 null = 碾压只打主目标；棋盘层接线时注入 BoardState 邻接查询
        /// （保持核心 ↔ 棋盘单向依赖：核心定义扩展点，表现层注入实现）。
        /// 2026-11-09 溅射域改版：占用者不限类别——生物/建筑照返，邻格为角色格时返该方
        /// Player（占用实体统一走 Entity）——旧「只返生物」口径退役。
        /// </summary>
        public static Func<Card, IEnumerable<Entity>> AdjacentResolver;

        /// <summary>
        /// 角色邻接解析扩展点（碾压攻角色）：防守方角色 → 角色格左右（E/W）邻格占用者
        ///（生物/建筑）。默认 null = 攻角色无溅射；棋盘层接线注入 BoardState.FlankNeighborsOfRole
        ///（与 AdjacentResolver 同惯例成对设置/清空——BattleController / NetRoom / TideHeadlessDriver）。
        /// </summary>
        public static Func<Player, IEnumerable<Entity>> RoleAdjacentResolver;

        // ======================= 角色参战（2026-10-07 弹药定案，武器系统退役） =======================
        // 战斗为双向结算：角色（玩家）被攻击同样有反伤——反伤力=GetPower(player)
        //（=HeroAttackCounter 层数，EntityEffectExtensions.GetPower Player 分支）。
        // 攻击与反击结算后烧除全部弹药（CounterRules.RemoveHeroAttackAmmo）：攻击与反击共用
        // 同一份弹药，烧完即止——弹药即闸门（主动攻击一回合一发、同回合后续受击反伤归 0），
        // 无专用次数计数器。旧武器扩展点（PlayerCounterattackPower/OnPlayerCounterattackResolved）
        // 已随武器系统退役删除。

        private ZoneManager _zoneManager;
        private LayerEngine _layerEngine;

        public CombatSystem(ZoneManager zoneManager)
        {
            _zoneManager = zoneManager;
        }

        /// <summary>
        /// 注入层引擎：战斗伤害与攻击资格按 LayerEngine 计算的当前力量结算，
        /// 使连续/静态 P/T 效果（光环、增益）在战斗中生效。
        /// </summary>
        public void AttachLayerEngine(LayerEngine layerEngine)
        {
            _layerEngine = layerEngine;
        }

        /// <summary>攻击闸（2026-12-25 定稿版·体力规则）：相邻 1 格 + 体力 ≥1（警戒 0）+ 每回合最多主动宣攻 1 次
        ///（连击 2 次；AttacksThisTurn 升硬闸）+ 登场回合不可主动宣攻（突袭例外）。旧「体力即上限」口径作废。</summary>

        /// <summary>普攻体力单价：警戒=0（攻而不倦——原「体力仍反击」改义），其余 1。</summary>
        public static int AttackStaminaCost(Entity attacker)
            => attacker is Card c && c.HasKeyword(KeywordRules.Vigilance) ? 0 : StaminaRules.AttackCost;

        /// <summary>每回合主动宣攻上限：连击 2（2026-12-25 定稿版改义：原「一次攻击两段伤害」作废），其余 1。</summary>
        public static int MaxAttacksPerTurn(Entity attacker)
            => attacker is Card c && c.HasKeyword(KeywordRules.DoubleStrike) ? StaminaRules.AttacksPerTurn * 2 : StaminaRules.AttacksPerTurn;

        /// <summary>检查是否可以攻击（攻击者侧资格；2026-09-16 战斗接入栈机器：会话/阶段/
        /// 记速器依赖全退役）。速度约束由 StackEngine.PushAttackDeclaration 的标准速度门承担
        /// （攻击=速度0：回合方 ≥ 计数器，即计数器为 0 才可宣——旧手写"计数器>0 拒绝"守卫
        /// 与该规则重复，已删，规则本身零变化）。主阶段+回合方校验在 GameActions 层。</summary>
        public bool CanDeclareAttack(Entity attacker, Player controller)
            => TryDeclareAttack(attacker, controller, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：与 CanDeclareAttack 同路径单源——
        /// 拒绝分支即写用户可读文案（UI toast / 网络 intent 拒绝直读），闸序零变化。</summary>
        public bool TryDeclareAttack(Entity attacker, Player controller, out string reason)
        {
            reason = null;
            if (attacker == null || controller == null) { reason = "攻击者无效"; return false; }

            // 检查是否在战场
            if (attacker is Card card)
            {
                if (_zoneManager != null && !_zoneManager.IsCardInZone(card, controller, Zone.Battlefield))
                { reason = "该单位不在战场上"; return false; }

                // 攻击资格（2026-12-14 起生物固有；夹具/降级卡可造 false）：无资格卡不能宣言攻击
                if (!card.HasAttackAbility())
                { reason = "该单位不具备攻击能力"; return false; }

                // §11 过载（2026-11-10）：过载卡拒绝攻击宣言（按主动效果失效）——单源预检，
                // UI/LAE/SimpleAI/GameActions.DeclareAttack 全经此读到同一拒绝口径
                if (Attribute.SuppressRules.IsOverloaded(card))
                { reason = "过载：本回合主动/自动效果已失效"; return false; }

                // 体力闸（2026-12-25 定稿版）：普攻消耗体力（警戒 0）；力竭/冻结/沉睡不可宣攻
                int staminaCost = AttackStaminaCost(card);
                if (!card.CanSpendStamina(staminaCost))
                { reason = card.IsExhausted() ? "力竭：体力不足" : "冻结/沉睡：无法行动"; return false; }

                // 每回合主动宣攻次数闸（连击 2 次）
                if (card.AttacksThisTurn >= MaxAttacksPerTurn(card))
                { reason = card.HasKeyword(KeywordRules.DoubleStrike) ? "本回合已宣攻 2 次（连击）" : "本回合已主动宣攻"; return false; }

                // 登场回合不可主动宣攻（可立即守卫）——突袭例外（登场可打）
                var turnEngine = GameCore.Instance?.TurnEngine;
                if (turnEngine != null && card.EnteredTurn == turnEngine.TurnNumber
                    && !card.HasKeyword(KeywordRules.Rush) && !card.HasKeyword(KeywordRules.Assault))
                { reason = "登场回合不可主动宣攻"; return false; }
            }

            // 禁攻令（2026-10-29）：受光环影响方不能宣言攻击——单位按控制者、角色按宣言方判命中
            if (RuleAuraSystem.ScopeHits(RuleAuraComponents.NoAttackAura,
                    attacker is Card atkCard ? atkCard.GetController() : controller))
            { reason = "禁攻令生效中——受影响方不能宣言攻击"; return false; }


            // 检查是否有攻击力（按层引擎计算的当前力量）。角色同门（2026-10-07 弹药定案）：
            // 角色攻击力=HeroAttackCounter 层数——读数 0 即无攻击资格；攻击/反击结算后烧除全部弹药
            //（弹药即闸门——烧完读数归 0，本回合不可再宣，无需专用次数计数器）。
            if (GetPower(attacker) <= 0)
            { reason = "攻击力为 0"; return false; }

            return true;
        }

        /// <summary>检查攻击者能否指定该目标（目标侧资格：相邻 1 格/突袭紊乱限制/潜行；帷幕不拦攻击）。
        /// 突袭定案：生效即消耗（恢复体力），负面=紊乱指示物（一回合内不能以玩家为目标，攻击与效果同口径）。
        /// 2026-12-25 定稿版：常规交互锁相邻 1 格（含跨中线镜像配对格）；requireAdjacent=false 供狩猎等
        /// 范围型强制攻击复用目标侧过滤。
        /// 2026-09-16：防守方=攻击方对手（会话字段退役，参数化）。</summary>
        public bool CanAttackTarget(Entity attacker, Entity target, Player attackingPlayer)
            => TryAttackTarget(attacker, target, attackingPlayer, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：与 CanAttackTarget 同路径单源。</summary>
        public bool TryAttackTarget(Entity attacker, Entity target, Player attackingPlayer, out string reason,
            bool requireAdjacent = true)
        {
            reason = null;
            if (target == null || !target.IsAlive || target == attacker)
            { reason = "目标无效（已死亡或离场）"; return false; }

            // 只能攻击防守方（对方随从或对方玩家）
            var targetController = target is Card tc ? tc.GetController() : target as Player;
            if (attackingPlayer == null || targetController != attackingPlayer.Opponent)
            { reason = "只能攻击对方的单位或角色"; return false; }

            // 2026-10-02 三类卡型定案：卡牌攻击目标=防守方**战场上**的卡（活体生物全额落血；
            // 无生命建筑经耐久管线按伤害全额扣耐久，反击力=0 天然单向）或防守方角色。
            // 非战场卡（FieldZone 英雄技能卡等）不是合法攻击目标。
            if (target is Card zc && targetController != null
                && _zoneManager != null
                && !_zoneManager.IsCardInZone(zc, targetController, Zone.Battlefield))
            { reason = "目标不在对方战场上"; return false; }

            // 相邻 1 格（2026-12-25 定稿版）：双方近中线行镜像配对格视为相邻（中线透明）；
            // 无棋盘注入（纯引擎夹具）时 StepDistance=-1 不设限
            if (requireAdjacent && attacker is Card atk)
            {
                int d = StaminaRules.StepDistance(atk, target);
                if (d > 1)
                { reason = "只能攻击相邻 1 格的目标"; return false; }
            }

            // 潜行/隐密：不可被指定为攻击目标——判定单源 EntityEffectExtensions.IsHiddenFromTargeting
            //（2026-11-02 潜行改版：生效须己方场上另有未潜行友方单位/角色，全员隐藏时潜行不保护；
            // 隐密恒生效。史：2026-10-08 指示物化、10-19 Entity 级、绝缘体效果读数——均并入该单源）
            if (target.IsHiddenFromTargeting())
            { reason = "目标具有潜行/隐密——不可被指定为攻击目标"; return false; }

            // 突袭紊乱（负面指示物，持续一回合）：期间不准以玩家为目标——只能攻随从
            if (target is Player && KeywordRules.HasRushSickness(attacker))
            { reason = "突袭紊乱——本回合不能以角色为目标"; return false; }

            // 突袭（2026-12-25 定稿版，红1）：登场回合可打单位/建筑——**角色仍待下回合**；强袭（红2）无此限
            if (target is Player && attacker is Card rushCard && rushCard.HasKeyword(KeywordRules.Rush)
                && !rushCard.HasKeyword(KeywordRules.Assault)
                && GameCore.Instance?.TurnEngine != null
                && rushCard.EnteredTurn == GameCore.Instance.TurnEngine.TurnNumber)
            { reason = "突袭：登场回合不能以角色为目标（强袭可）"; return false; }

            // 帷幕（原嘲讽，2026-09-13 更名定案）：**不拦攻击**——只吸引效果目标
            // （TargetResolver.ApplyTauntRestriction）；攻击侧的目标强制由守卫拦截承担。

            return true;
        }

        // ======================= 战斗三段结算（ResolveStack 分支消费，2026-09-16 定案） =======================

        /// <summary>
        /// 守卫拦截结算（速度1响应，LIFO 先于被拦截的攻击结算）：
        /// 重检（存活/体力 ≥1——支付不出即落空，宣言期零支付天然不回滚）→
        /// **攻击目标变更**（战斗三段第①段）：改写被拦截攻击宣言对象的目标为守卫者、
        /// 登记 GuardBlocker。守卫**不在此支付体力**（沿 2026-10-15 时序）：战斗期间以可用状态参战
        /// 照常反击，体力由攻击结算在战斗完成后统一支付（攻击落空=守卫未参战不支付）。
        /// 潜行：拦截成立后消耗 1 层（2026-11-02 改版新增口，落空不消耗）。
        /// 原阻挡阶段（SelectBlocker/DeclareBlock）退役。
        /// </summary>
        public void ResolveGuardDeclaration(EffectInstance guard)
        {
            var guarder = guard?.Source;
            var attack = guard?.InterceptedAttack;
            if (guarder == null || attack == null || !attack.IsAttackDeclaration) return;

            // 重检：窗口内被冻结/力竭/死亡 → 拦截落空（不支付不回滚）
            if (!guarder.IsAlive || (guarder is Card gCard2 && !gCard2.CanSpendStamina(StaminaRules.GuardCost)))
            {
                return;
            }

            // 重检（2026-10-29 禁守令）：卡牌守卫者失守卫能力 / 角色守卫者被禁守光环覆盖 → 拦截落空
            if (guarder is Card gCard && !gCard.HasGuardAbility())
                return;
            if (guarder is Player gp && RuleAuraSystem.ScopeHits(RuleAuraComponents.NoGuardAura, gp))
                return;

            // 潜行：守卫拦截成立后消耗 1 层（2026-11-02 改版新增口——与宣言攻击/主动发动效果同为
            // 主动参战行为；重检落空的拦截不消耗；Entity 级——角色守卫同样消耗；效果口径读数——
            // 绝缘体单位不消耗。多层守卫拦截后若仍持层，攻击结算重检 CanAttackTarget 会落空——规则推论）
            if (guarder.GetEffectiveCounterCount(Attribute.CounterRules.StealthCounter) > 0)
            {
                guarder.AddCounters(Attribute.CounterRules.StealthCounter, -1);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = guarder,
                    Keyword = Attribute.CounterRules.StealthCounter,
                    Detail = "守卫拦截后潜行失效（消耗 1 层）",
                    Source = guarder
                });
            }

            // 攻击目标变更：改写攻击宣言对象的目标（攻击结算时按改写后目标走 CanAttackTarget 重检）
            attack.Targets[0] = guarder;
            attack.GuardBlocker = guarder; // 多次拦截只记最后一位（最终目标）；战斗后据此补付体力

            EventManager.Instance.Publish(new BlockDeclarationEvent
            {
                Blocker = guarder,
                Attacker = attack.Source,
                BlockingPlayer = guard.Controller
            });

            RuleHooks.OnTutorialGuardResolved?.Invoke(guarder as Card, attack); // 教学探针：守卫步骤完成信号
        }

        /// <summary>
        /// 攻击宣言结算（战斗三段第①②段；第③段死亡处理由栈机器 SBA 轮统一接管——
        /// 战斗死亡与效果致死同口径，救场窗口自然覆盖，旧 EndCombat 直执泵退役）：
        /// ① 重检：窗口内状态可能已变（冻结/力竭/死亡/目标丢失）→ 落空
        ///    （CombatCancelledEvent；宣言期零支付，天然不回滚）。
        /// ② 战斗结算：ResolvePair——双方以可用状态完成战斗（2026-10-15 定案：攻击者与
        ///    拦截守卫照常输出/反击）；结算完成后支付双方体力（2026-12-25 定稿版：
        ///    攻击者 1（警戒 0）+ GuardBlocker 守卫 1——完成战斗才扣）。
        /// </summary>
        public void ResolveAttackDeclaration(EffectInstance attack)
        {
            var attacker = attack?.Source;
            var target = attack?.Targets != null && attack.Targets.Count > 0 ? attack.Targets[0] : null;
            // 取证面包屑默认关闭（CrumbEnabled 仅验证器置位）：GetPower 等实参只在开启时求值——
            // CalculatePower 仅读（带缓存，缓存何时填充不影响读数），跳过不改任何对局状态。
            if (GameActions.CrumbEnabled)
                GameActions.Crumb($"CF-attack-resolve atk={(attacker as Card)?.ID ?? (attacker as Player)?.Name} power={GetPower(attacker)} tgt={(target as Card)?.ID ?? (target as Player)?.Name} alive={attacker?.IsAlive} stamina={(attacker as Card)?.GetStamina()} stackLeft={GameCore.Instance?.StackEngine?.StackSize}");

            // ① 重检（此时已含守卫改写后的目标）
            if (attacker == null || !attacker.IsAlive
                || (attacker is Card atkCard && (atkCard.AttacksThisTurn >= MaxAttacksPerTurn(atkCard)
                                                 || !atkCard.CanSpendStamina(AttackStaminaCost(atkCard))))
                || target == null || !target.IsAlive
                // 2026-12-26 三改（核对建议）：守卫改写目标后——**原攻击合法性按原受击目标检查**（攻击者不必邻接守卫）；
                // 守卫者自身仍做非格距的合法性检查（存活/归属/潜行等）。旧「按守卫者重检相邻 → 邻目标而远攻者的守卫取消整场战斗」作废。
                || !(attack.GuardBlocker != null
                    ? CanAttackTarget(attacker, attack.OriginalAttackTarget ?? target, attack.Controller)
                      && TryAttackTarget(attacker, target, attack.Controller, out _, requireAdjacent: false)
                    : CanAttackTarget(attacker, target, attack.Controller)))
            {
                GameActions.Crumb($"CF-attack-cancel atk={(attacker as Card)?.ID ?? (attacker as Player)?.Name} reason=重检失败(存活/体力/次数/目标)");
                EventManager.Instance.Publish(new CombatCancelledEvent
                {
                    Attacker = attacker,
                    OriginalTarget = target,
                    AttackingPlayer = attack.Controller
                });
                RuleHooks.OnTutorialAttackResolved?.Invoke(attacker, target); // 教学探针：守卫步骤漏守兜底（取消路径）
                return;
            }

            // ② 战斗结算 + 收尾（2026-11-01 抽公共结算体 ResolveAttackResolution：
            // 狩猎回合末攻击复用同一管线——payTap=false 不吃体力代价）
            ResolveAttackResolution(attacker, target, attack.OriginalAttackTarget ?? target,
                attack.Controller, payStamina: true, guardBlocker: attack.GuardBlocker);

            RuleHooks.OnTutorialAttackResolved?.Invoke(attacker, target); // 教学探针：守卫步骤漏守兜底（结算路径，目标=改写后）
        }

        /// <summary>攻击结算公共体（ResolveAttackDeclaration 与狩猎回合末攻击共用）：
        /// 主动宣攻计次（payStamina=true）→ ResolvePair 战斗结算 → 体力支付（payStamina=false=狩猎：
        /// 强制攻击不吃体力、不计次，打完仍可行动；拦截守卫照付）→ 角色弹药烧除 → AttackResolvedEvent
        ///（战报/演出据此呈现）。declaredTarget=碾压溅射枢轴。
        /// 潜行：宣言攻击结算后消耗 1 层（2026-11-02 改版当日往返：受伤口删除定案不变，
        /// 攻击口经用户补充恢复，另新增守卫口——三失效口=攻击/守卫/主动发动效果）。</summary>
        private void ResolveAttackResolution(Entity attacker, Entity target, Entity declaredTarget,
            Player controller, bool payStamina, Entity guardBlocker)
        {
            // 潜行：攻击结算后消耗 1 层（取消/落空的攻击不计数；2026-10-19 Entity 级——角色宣言
            // 攻击后同样消耗；效果口径读数——绝缘体单位不消耗）
            if (attacker.GetEffectiveCounterCount(Attribute.CounterRules.StealthCounter) > 0)
            {
                attacker.AddCounters(Attribute.CounterRules.StealthCounter, -1);
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = attacker,
                    Keyword = Attribute.CounterRules.StealthCounter,
                    Detail = "攻击后潜行失效（消耗 1 层）",
                    Source = attacker
                });
            }
            if (payStamina && attacker is Card counted)
                counted.AttacksThisTurn++;

            // 战斗结算（2026-10-15 定案：双方以可用状态完成战斗——此时攻击者有体力、拦截守卫
            // 有体力，反击资格按 ResolvePair 口径自然成立——守卫照常反击）
            ResolvePair(attacker, target, declaredTarget);

            // 战斗完成 → 支付体力（2026-12-25 定稿版：确定进入战斗且已完成才扣；警戒 0）。
            // 拦截守卫同批补付 1 点（GuardBlocker=最终拦截者，前序被改写者未参战不付；死者照付无观察面）
            if (payStamina && attacker is Card atkPayer)
                atkPayer.SpendStamina(AttackStaminaCost(atkPayer), "普通攻击");
            if (guardBlocker is Card guardPayer)
                guardPayer.SpendStamina(StaminaRules.GuardCost, "守卫拦截");

            // 角色主动攻击结算完成 → 烧除全部攻击弹药（2026-10-07 弹药定案：与反击共用同一份；
            // 重检落空/取消路径不走此处——宣言被无效化弹药保留）
            if (attacker is Player heroAttacker)
                CounterRules.RemoveHeroAttackAmmo(heroAttacker);

            // 攻击结算完成（取消路径不发——取消不算"攻击后"；原霜蚀配套，现战报/演出消费）
            EventManager.Instance.Publish(new AttackResolvedEvent
            {
                Attacker = attacker,
                Target = target,
                AttackingPlayer = controller
            });
        }

        // ======================= 狩猎（2026-11-01 新增关键词，绿3） =======================

        /// <summary>
        /// 狩猎回合末攻击（GameCore.OnTurnEnded 系统区首位显式调——时序保证：直到回合结束的
        /// 力量加成仍在、Temp 轨授予的狩猎尚未清、击杀对手由随后的 CheckGameOver 兜住）：
        /// 回合方战场上持有狩猎的单位（2026-11-14 重做：**不再要求有体力**——体力的也强行出击），
        /// 各自**自动攻击防守方生命值最少的目标**（2026-11-15 用户定案：目标选择取代旧「随机」——
        /// 生物与角色**一起**按当前生命升序取最低；同血角色优先，生物同血取战场序最左；建筑/装备等
        /// 无生命耐久体不参与）；本次战斗击杀防守方任一单位（直杀/溅射/碾压战果同认，击杀角色不算）
        /// 则恢复自身全部体力（发 StaminaRestoredEvent——战报「恢复体力」行；2026-12-25 定稿版体力规则）。
        /// 与普通攻击宣言的差异（定案）：①无守卫响应窗口——TurnEndEvent 内同步结算
        /// （同毒素回合末伤害先例，不入栈，回合折返不被打断）；②攻击不吃体力代价
        /// （payTap=false，出击不改变自身体力态——恢复体力只经击杀奖励口）；③战斗计算与事件链
        /// 与普通攻击完全同口径（重检→潜行消耗→ResolvePair 关键词管线→AttackResolvedEvent
        /// ——触发/战报照常）。
        /// 攻击者资格（2026-11-14 重做）：**不走 CanDeclareAttack**、不查体力态——即无攻资格的墙
        /// 被培育喂出攻击力后也能在回合末强行出击；0 攻仍不打（纯自杀）。
        /// 目标池=防守方角色∪防守方战场卡，CanAttackTarget 单源过滤（潜行/隐密/紊乱限角色域
        /// 同口径），无合法目标=空转不播报。**选择序**：合法生物与角色一起按当前生命升序取首位
        /// （同血角色优先，生物同血取战场序最左；耐久体不参与）；目标池先快照后逐猎结算（前一只
        /// 猎物的战果——反杀/溅射杀人——经 CanAttackTarget 重检自然剔除死者，下一只猎手重新按剩余
        /// 目标的当前生命取最低）。
        /// </summary>
        /// <summary>狩猎同生命时的次级排序：护甲/圣盾/法盾/减半/全免层数越少越优先。</summary>
        private static int DefenseLayerCount(Entity e)
        {
            if (e == null) return int.MaxValue;
            return e.GetEffectiveCounterCount(KeywordRules.ArmorCounter)
                 + e.GetEffectiveCounterCount(CounterRules.DivineShieldCounter)
                 + e.GetEffectiveCounterCount(CounterRules.SpellShieldCounter)
                 + e.GetEffectiveCounterCount(CounterRules.HalveShieldCounter)
                 + e.GetEffectiveCounterCount(CounterRules.NullShieldCounter);
        }

        public void ResolveHuntAttacks(Player turnPlayer)
        {
            if (turnPlayer == null) return;
            var defender = turnPlayer.Opponent;
            if (defender == null) return;

            // 2026-11-18 用户定案：**狩猎也能打建筑**——候选池收对方战场上的全部牌（生物 + 建筑），
            // 择敌按「生命」比较：生物=当前生命，建筑=当前耐久。
            // 2026-12-01 修正：把**防守方角色**也放进候选池（原实现只有战场卡 → 对方空场时狩猎整段空转，
            // 与函数头「目标池=角色∪战场卡」的口径不符；阿格洛斯因此每回合白丢一次 12 伤 + 12 系命）。
            var pool = new List<Entity> { defender };
            foreach (var c in _zoneManager.GetCards(defender, Zone.Battlefield))
                if (c != null && c.IsAlive) pool.Add(c);

            // 角色按当前生命参与比较（旧实现里非卡一律返回 0，等于角色永远最优先、永远不打生物）
            int HealthOf(Entity t) => t is Player p ? p.Life
                : t is Card c && c.IsLivingUnit() ? c.GetLife()
                : (t is Card e ? e.GetCounterCount(Attribute.CounterRules.DurabilityCounter) : 0);

            foreach (var hunter in _zoneManager.GetCards(turnPlayer, Zone.Battlefield).ToList())
            {
                if (hunter == null || !hunter.IsAlive) continue;
                if (!hunter.HasKeyword(KeywordRules.Hunt)) continue;
                if (GetPower(hunter) <= 0) continue;
                if (!CardCore.CardEffectBudget.KeywordAllowed(hunter)) continue;

                var candidates = pool.Where(t => CanAttackTarget(hunter, t, turnPlayer)).ToList();
                if (candidates.Count == 0) continue;
                Entity target = candidates
                    .Where(t => t is Player || (t is Card c
                                && (c.IsLivingUnit() || c.GetCounterCount(Attribute.CounterRules.DurabilityCounter) > 0)))
                    .OrderBy(HealthOf)
                    .ThenBy(DefenseLayerCount)
                    .FirstOrDefault();
                if (target == null) continue;
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_HUNT") == "1")
                    Console.WriteLine($"[dbg-hunt] {hunter.ID} -> {(target as Player)?.Name ?? (target as Card)?.ID} (pool={pool.Count})");
                if (GameActions.CrumbEnabled) // 取证面包屑默认关闭：GetPower 仅开启时求值（纯读，见 ResolveAttackDeclaration）
                    GameActions.Crumb($"CF-hunt atk={hunter.ID} power={GetPower(hunter)}"
                                      + $" tgt={(target as Card)?.ID ?? (target as Player)?.Name}");
                // 击杀奖励（2026-12-25 定稿版体力规则：狩猎「若击杀对方单位，则重置自身」→ 恢复全部体力）——
                // 快照进攻前防守方在场单位（生物/建筑；击杀角色不算），结算后任一离场/死亡即视为击杀成功；
                // 直杀/溅射/碾压战果同认。恢复发 StaminaRestoredEvent（战报「恢复体力」行）。
                var defenderUnitsBefore = _zoneManager.GetCards(defender, Zone.Battlefield)
                    .Where(c => c != null && c.IsAlive).ToList();
                ResolveAttackResolution(hunter, target, target, turnPlayer, payStamina: false, guardBlocker: null);
                CardCore.CardEffectBudget.CommitKeyword(hunter);
                bool huntKilledUnit = defenderUnitsBefore.Any(c => !c.IsAlive || c.GetZone() != Zone.Battlefield);
                if (huntKilledUnit && hunter.IsAlive && hunter.GetMaxStamina() > 0
                    && hunter.GetStamina() < hunter.GetMaxStamina())
                    hunter.RestoreToFull(isTurnStartReset: false);
            }
        }

        /// <summary>结算一次攻击配对（含先攻/碾压；剧毒吸血圣盾护甲坚韧在 KeywordRules 内）。
        /// 连击 2026-12-25 定稿版改义为「每回合可主动宣攻 2 次」，不再是两段伤害。
        /// declaredTarget=宣言原目标（碾压溅射枢轴——守卫拦截改写 target 后战斗仍发生在原被攻击者那格）。</summary>
        private void ResolvePair(Entity attacker, Entity target, Entity declaredTarget)
        {
            int attackerPower = GetPower(attacker);
            // 溅射（2026-11-01）：主目标伤害前的生命快照，用于算溢出
            int splashLifeSnapshot = target is Card splashTargetCard ? splashTargetCard.GetLife() : 0;
            // 碾压（2026-11-09 用户定案）：邻格域必须在伤害结算**前**物化——建筑主目标被直毁会
            // 同步移墓（CounterRules.LoseDurability），伤害后再 AdjacentResolver(pivot) 取不到格，
            // 邻格整段落空。此处一次性快照左右邻格（此时 pivot 仍在场），结算后直接用快照。
            var overwhelmPivot = declaredTarget ?? target; // 枢轴=宣言原目标（无拦截时与 target 同一）
            List<Entity> flankSnapshot = null;
            Player flankSide = null;
            if (overwhelmPivot is Player rolePivot)
            {
                if (RoleAdjacentResolver != null)
                {
                    flankSnapshot = RoleAdjacentResolver(rolePivot).ToList();
                    flankSide = rolePivot;
                }
            }
            else if (overwhelmPivot is Card pivotCard && AdjacentResolver != null)
            {
                flankSnapshot = AdjacentResolver(pivotCard).ToList();
                flankSide = pivotCard.GetController();
            }
            // 双向结算：随从目标按层引擎力量反击；角色（玩家）目标反伤直读 GetPower
            //（2026-10-07 弹药定案：反伤力=HeroAttackCounter 层数，武器扩展点已退役）
            int targetPower = target is Card ? GetPower(target)
                            : target is Player defender ? GetPower(defender)
                            : 0;

            bool attackerFirst = attacker.HasKeyword(KeywordRules.FirstStrike);
            bool targetFirst = target.HasKeyword(KeywordRules.FirstStrike);

            // 缴械（定案）：攻击结算时，被攻击的目标无法反击（先攻步/普通步的目标伤害均不结算；
            // 对角色目标同样生效——角色反伤也被缴械压制）。目标无反击力量时不播报。
            bool disarmed = attacker.HasKeyword(KeywordRules.Disarm);
            if (disarmed && targetPower > 0)
            {
                EventManager.Instance.Publish(new KeywordAppliedEvent
                {
                    Target = target,
                    Keyword = KeywordRules.Disarm,
                    Detail = "缴械：目标无法反击",
                    Source = attacker
                });
            }

            // 反击资格（2026-12-25 定稿版）：力竭/冻结/沉睡的生物仍照常受击反击（体力闸只管主动行动）——
            // 受击常规反击保留；角色反伤照常。反击资格只看存活与力量。
            bool targetCanCounter = true;

            // 取证（2026-10-17 守卫无反击排查）：配对结算入口全变量快照——区分 0 力/力竭/资格否三条路径
            //（2026-12-13：面包屑默认关闭，整串只在 CrumbEnabled 时拼；实参均为上方已算好的局部变量/纯读）
            if (GameActions.CrumbEnabled)
                GameActions.Crumb($"CF-pair atk={(attacker as Card)?.ID ?? (attacker as Player)?.Name} atkP={attackerPower}"
                                  + $" tgt={(target as Card)?.ID ?? (target as Player)?.Name} tgtP={targetPower}"
                                  + $" tgtAlive={target.IsAlive} counter={targetCanCounter} disarm={disarmed}");

            // ---- 先攻步 ----
            if (attackerFirst)
                DealCombatDamage(attacker, target, attackerPower);
            if (targetFirst && !disarmed && targetCanCounter)
            {
                DealCombatDamage(target, attacker, targetPower);
                // 角色先攻反伤同烧弹药（2026-10-07：攻击与反击共用同一份，任一反伤步结算后烧光）
                if (targetPower > 0 && target is Player counterFirst)
                    CounterRules.RemoveHeroAttackAmmo(counterFirst);
            }

            // ---- 普通步（2026-10-17 双向同时定案：反击资格按攻击伤害
            //      落下前的存活快照判定——1/1 拦 8/8 被打死也照样输出 1 点反击，先落伤害不再吞反击） ----
            bool counterEligible = !disarmed && targetCanCounter && target != attacker
                                   && target.IsAlive && !targetFirst;
            if (attacker.IsAlive && !attackerFirst)
                DealCombatDamage(attacker, target, attackerPower);
            if (counterEligible)
            {
                DealCombatDamage(target, attacker, targetPower);
                // 角色（玩家）反伤结算完成 → 烧除全部攻击弹药（2026-10-07 弹药定案：烧完即止，
                // 同回合后续受击反伤力归 0；力量为 0 时无反伤不烧）。攻击已锁力量，
                // 被圣盾/护甲抵挡不退还。
                if (targetPower > 0 && target is Player counterattacking)
                    CounterRules.RemoveHeroAttackAmmo(counterattacking);
            }

            // ---- 碾压（2026-11-09 溢溅域改版，表行锚=红3）：对**宣言原目标**以及其左右邻格占用者
            //      造成与主目标相同的战斗伤害（attackerPower，已锁力量）——占用者不限类别：生物/
            //      建筑（耐久体，ApplyDamage 扣耐久——2026-12-03 起建筑同口径**全额扣耐久**
            //      （场地固定 1 特判已随巨构关键词化定案删除）/角色（邻格=防守方角色格时直伤角色）照打；
            //      守卫拦截只拦住原目标的主战斗伤害（战斗发生在原被攻击者那一格），溅射域恒取
            //      原目标邻格、受拦截不受影响。
            //      2026-11-10 草案 Phase 5 传播边化 + 同日回正：链路由（ChainOptIn 显式接线）时
            //      走显式边事件（FollowUpEvent+Visited 每目标每链一次）；**默认 Legacy**——
            //      原内联段整段保留（默认切换须显式批准，测试全绿不构成授权）----
            if (attacker.IsAlive && attacker.HasKeyword(KeywordRules.Overwhelm)
                && CardCore.CardEffectBudget.KeywordAllowed(attacker)) // §11 高危：过载碾压不触发
            {
                if (CardCore.Damage.DamageResolverRegistry.IsChainRouted(attacker, target))
                {
                    CardCore.Damage.ChainDamageResolver.Instance.RunOverwhelmEdge(
                        attacker, overwhelmPivot, flankSnapshot, flankSide, attackerPower);
                }
                else if (flankSnapshot != null)
                {
                    foreach (var adjacent in flankSnapshot)
                    {
                        if (adjacent == null || adjacent == attacker || adjacent == overwhelmPivot || !adjacent.IsAlive)
                            continue; // 枢轴自身经正常步结算，不重复吃溅射；攻击者不误伤
                        if (adjacent is Card adjCard)
                        {
                            if (adjCard.GetController() != flankSide)
                                continue; // 只打原目标同侧（防守方）占用者（生物/建筑同门）
                            DealCombatDamage(attacker, adjCard, attackerPower);
                        }
                        else if (adjacent is Player adjRole && adjRole == flankSide)
                        {
                            // 邻格=防守方角色格：溅射直伤角色（对方角色格不与防守方单位区同行，几何不可达，判同侧兜底）
                            DealCombatDamage(attacker, adjRole, attackerPower);
                        }
                    }
                }
                CardCore.CardEffectBudget.CommitKeyword(attacker); // §11.3：结算后计（每次攻击触发=1）
            }

            // ---- 溅射（2026-11-01 新增，红3；2026-11-09 连锁改版）：战斗结算时，对对手随机单位
            //      造成溢出的战斗伤害；溅射伤害再次溢出则连锁再溅。每跳溢出量=溅射量−受害者
            //      溅前生命快照（与主目标同口径），量只减不增、已溅者不复选——链必然收敛。
            //      2026-11-10 传播边化 + 同日回正：链路由时 splashed 局部集合由 ChainContext.Visited
            //      承接；默认 Legacy——原内联段整段保留 ----
            if (attacker.IsAlive && attacker.HasKeyword(KeywordRules.Splash) && target is Card splashHit
                && CardCore.CardEffectBudget.KeywordAllowed(attacker)) // §11 高危：过载溅射不触发
            {
                if (CardCore.Damage.DamageResolverRegistry.IsChainRouted(attacker, target))
                {
                    CardCore.Damage.ChainDamageResolver.Instance.RunSplashEdge(
                        attacker, splashHit, attackerPower, splashLifeSnapshot);
                }
                else
                {
                    int overflow = attackerPower - splashLifeSnapshot;
                    var splashed = new HashSet<Card> { splashHit }; // 已吃溅射者（含被护盾挡下幸存的）不再复选
                    while (overflow > 0 && attacker.IsAlive)
                    {
                        var splashOwner = splashHit.GetController();
                        var pool = new List<Card>();
                        var defenderField = GameCore.Instance?.ZoneManager?.GetCards(splashOwner, Zone.Battlefield);
                        if (defenderField != null)
                            foreach (var c in defenderField)
                                if (c != null && c.IsAlive && !splashed.Contains(c) && c != attacker && c.IsLivingUnit())
                                    pool.Add(c);
                        if (pool.Count == 0) break;
                        var victim = pool[GameRng.Next(0, pool.Count)];
                        splashed.Add(victim);
                        int victimLife = victim.GetLife(); // 溅前生命快照，用于算下一跳溢出
                        DealCombatDamage(attacker, victim, overflow);
                        overflow -= victimLife;
                    }
                }
                CardCore.CardEffectBudget.CommitKeyword(attacker); // §11.3：结算后计（整条溢出链=1 次触发）
            }

            // 风怒关键词已删除（2026-09-03 原子表整体修正）——攻击后不再重置自己
        }

        /// <summary>获取实体的攻击力</summary>
        private int GetPower(Entity entity)
        {
            if (_layerEngine != null)
                return _layerEngine.CalculatePower(entity);
            if (entity is IHasPower hasPower)
                return hasPower.Power;
            return 0;
        }

        /// <summary>
        /// 造成战斗伤害（对实体/玩家统一）：经 KeywordRules 关键词管线结算
        /// （圣盾/护甲指示物/坚韧/吸血/系命）。事件链（DamageEvent/CombatDamageEvent/
        /// LifeChangeEvent/吸血系命）由 ApplyDamage 按统一时序发布，此处不补发。
        /// </summary>
        private void DealCombatDamage(Entity source, Entity target, int amount)
        {
            if (amount <= 0 || target == null || !target.IsAlive) return;

            // 取证（2026-10-17 反击丢失排查）：伤害进关键词管线前的入口快照
            GameActions.Crumb($"CF-dmg src={(source as Card)?.ID ?? (source as Player)?.Name} tgt={(target as Card)?.ID ?? (target as Player)?.Name} amt={amount}");

            KeywordRules.ApplyDamage(source, target, amount, true);

            // 毒刺/冰晶改写与毒素语义（层=伤害、回合末减半）已上移（梦魇已删 2026-10-13）
            // KeywordRules.ApplyDamage 战斗伤害改写口与 CounterRules.OnTurnEnd——此处不再附加处理。
        }

        // EndCombat/CancelCombat/阻挡阶段（SelectBlocker/DeclareBlock/EndBlockDeclaration/
        // EndAttackDeclaration/ExecuteDamage 批结算）已随 2026-09-16 战斗接入栈机器退役：
        // 攻击=速度0栈对象逐攻击开窗，死亡处理由栈机器 SBA 轮统一接管（见 ResolveAttackDeclaration）。
    }
}
