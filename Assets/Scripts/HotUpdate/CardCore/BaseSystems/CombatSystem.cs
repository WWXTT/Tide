using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>一份攻击伤害的绝对命中格、原受击者、实际承伤者及最终损失。</summary>
    public sealed class CombatHitEvent : GameEventBase
    {
        public Entity Source, Original, Recipient;
        public int CellX, CellZ, Multiplier, Dealt;
        public string Style;
    }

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

    /// <summary>轻击与远程共用攻击宣言。原目标决定费用与射线，援护只改承伤者。先算倍率、招架和防护，再根据实际伤害触发相邻反击。蓄力也共用 ResolveHit。</summary>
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

        // 角色可以被保护，没有攻击、援护或反击权限。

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

        /// <summary>轻击的最低体力需求。远程在确认目标后按距离结算。</summary>

        /// <summary>普攻体力单价：恒为 StaminaRules.AttackCost（警戒关键词已删除，旧 0 耗口径退役）。</summary>
        public static int AttackStaminaCost(Entity attacker)
            => StaminaRules.AttackCost;

        /// <summary>仅射线进入中间敌占格内部才会阻挡。目标、友军、无占位历史不参与。</summary>
        public static bool HasClearShot(Card source, Entity target)
        {
            var from = StaminaRules.CellOf(source);
            var to = StaminaRules.CellOf(target);
            var board = GameBoard.MoveUnitRules.Current;
            if (!from.HasValue || !to.HasValue || board == null) return false;
            var enemy = source.GetController()?.Opponent;
            for (int side = 0; side < 2; side++)
                foreach (var cell in GameBoard.BoardLayout.UnitCells(side))
                {
                    var occupant = board.CardAt(cell.x,cell.z);
                    if (occupant != null && occupant.IsAlive && occupant.GetController() == enemy
                        && GameBoard.BoardMath.EntersCell(from.Value, to.Value, cell)) return false;
                }
            var role = StaminaRules.CellOf(enemy);
            return !role.HasValue || !GameBoard.BoardMath.EntersCell(from.Value, to.Value, role.Value);
        }
        public bool CanDeclareAttack(Entity attacker, Player controller)
            => TryDeclareAttack(attacker, controller, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：与 CanDeclareAttack 同路径单源——
        /// 拒绝分支即写用户可读文案（UI toast / 网络 intent 拒绝直读），闸序零变化。</summary>
        public bool TryDeclareAttack(Entity attacker, Player controller, out string reason)
        {
            reason = null;
            if (attacker == null || controller == null) { reason = "攻击者无效"; return false; }
            if (!(attacker is Card)) { reason = "角色不能主动攻击"; return false; }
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
                if (Effects.ChargeSystem.ActionLocked(card)) { reason = "蓄力或防御姿态中无法攻击"; return false; }
            }

            // 禁攻令（2026-10-29）：受光环影响方不能宣言攻击——单位按控制者、角色按宣言方判命中
            if (RuleAuraSystem.ScopeHits(RuleAuraComponents.NoAttackAura,
                    attacker is Card atkCard ? atkCard.GetController() : controller))
            { reason = "禁攻令生效中——受影响方不能宣言攻击"; return false; }


            // 当前攻击力为零不能宣攻。
            if (GetPower(attacker) <= 0)
            { reason = "攻击力为 0"; return false; }

            return true;
        }

        /// <summary>按真实六边形距离检查轻击或远程的目标、阻挡与余额。</summary>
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

            // 角色和在场建筑都可以受到攻击。
            if (target is Card zc && targetController != null
                && _zoneManager != null
                && !_zoneManager.IsCardInZone(zc, targetController, Zone.Battlefield))
            { reason = "目标不在对方战场上"; return false; }

            // 前排直接相邻，跨侧与同侧使用同一格距。
            if (!(attacker is Card atk) || !atk.HasAttackAbility()) { reason = "仅有攻击权限的生物可以攻击"; return false; }
            if (requireAdjacent)
            {
                int d = StaminaRules.StepDistance(atk, target);
                if (d <= 0 && GameBoard.MoveUnitRules.Current != null) { reason = "攻击者或目标未落格"; return false; }
                if (d > 1 && (Effects.ChargeSystem.Style(atk) != AttackStyle.Ranged || !atk.CanSpendStamina(d)))
                { reason = "远程攻击需要远程方式和足够体力"; return false; }
                if (d > 1 && !HasClearShot(atk, target)) { reason = "射线受到敌方阻挡"; return false; }
            }

            // 潜行/隐密：不可被指定为攻击目标——判定单源 EntityEffectExtensions.IsHiddenFromTargeting
            //（2026-11-02 潜行改版：生效须己方场上另有未潜行友方单位/角色，全员隐藏时潜行不保护；
            // 隐密恒生效。史：2026-10-08 指示物化、10-19 Entity 级、绝缘体效果读数——均并入该单源）
            if (target.IsHiddenFromTargeting())
            { reason = "目标具有潜行/隐密——不可被指定为攻击目标"; return false; }

            // 突袭紊乱（负面指示物，持续一回合）：期间不准以玩家为目标——只能攻随从
            if (target is Player && KeywordRules.HasRushSickness(attacker))
            { reason = "突袭紊乱——本回合不能以角色为目标"; return false; }

            // 帷幕（原嘲讽，2026-09-13 更名定案）：**不拦攻击**——只吸引效果目标
            // （TargetResolver.ApplyTauntRestriction）；攻击侧的目标强制由守卫拦截承担。

            return true;
        }

        // ======================= 战斗三段结算（ResolveStack 分支消费，2026-09-16 定案） =======================

        /// <summary>即时援护响应只登记代受者，命中时再扣体。</summary>
        public void ResolveGuardDeclaration(EffectInstance guard)
        {
            var guarder = guard?.Source as Card;
            var attack = guard?.InterceptedAttack;
            if (attack == null || !attack.IsAttackDeclaration || attack.GuardBlocker != null
                || !CanAssist(guarder, attack.OriginalAttackTarget)) return;
            attack.GuardBlocker = guarder; // 多次拦截只记最后一位（最终目标）；战斗后据此补付体力

            EventManager.Instance.Publish(new BlockDeclarationEvent
            {
                Blocker = guarder,
                Attacker = attack.Source,
                BlockingPlayer = guard.Controller
            });

            RuleHooks.OnTutorialGuardResolved?.Invoke(guarder as Card, attack); // 教学探针：守卫步骤完成信号
        }

        /// <summary>只重检原目标。防御者失去资格时仍正常命中原目标。</summary>
        public void ResolveAttackDeclaration(EffectInstance attack)
        {
            var attacker = attack?.Source;
            var target = attack?.Targets != null && attack.Targets.Count > 0 ? attack.Targets[0] : null;
            // 取证面包屑默认关闭（CrumbEnabled 仅验证器置位）：GetPower 等实参只在开启时求值——
            // CalculatePower 仅读（带缓存，缓存何时填充不影响读数），跳过不改任何对局状态。
            if (GameActions.CrumbEnabled)
                GameActions.Crumb($"CF-attack-resolve atk={(attacker as Card)?.ID ?? (attacker as Player)?.Name} power={GetPower(attacker)} tgt={(target as Card)?.ID ?? (target as Player)?.Name} alive={attacker?.IsAlive} stamina={(attacker as Card)?.GetStamina()} stackLeft={GameCore.Instance?.StackEngine?.StackSize}");

            // ① 重检（此时已含守卫改写后的目标）
            if (!(attacker is Card atkCard) || !TryDeclareAttack(attacker, attack.Controller, out _)
                || !TryAttackTarget(attacker, target, attack.Controller, out _)
                || !atkCard.CanSpendStamina(Math.Max(1, attack.AttackDistance)))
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

            // ② 战斗结算 + 收尾（ResolveAttackResolution 公共结算体：潜行消耗→计次→ResolvePair→
            // 扣体力→角色弹药烧除→AttackResolvedEvent）
            ResolveAttackResolution(attacker, target, attack.OriginalAttackTarget ?? target,
                attack.Controller, attack.GuardBlocker, Math.Max(1, attack.AttackDistance));

            RuleHooks.OnTutorialAttackResolved?.Invoke(attacker, target); // 教学探针：守卫步骤漏守兜底（结算路径，目标=改写后）
        }

        /// <summary>攻击结算公共体（ResolveAttackDeclaration 调用）：
        /// 主动宣攻计次（AttacksThisTurn++）→ ResolvePair 战斗结算 → 体力支付（攻击者=AttackStaminaCost，
        /// 警戒 0；拦截守卫照付）→ 角色弹药烧除 → AttackResolvedEvent（战报/演出据此呈现）。
        /// declaredTarget=碾压溅射枢轴。
        /// 潜行：宣言攻击结算后消耗 1 层（2026-11-02 改版当日往返：受伤口删除定案不变，
        /// 攻击口经用户补充恢复，另新增守卫口——三失效口=攻击/守卫/主动发动效果）。</summary>
        private void ResolveAttackResolution(Entity attacker, Entity target, Entity declaredTarget,
            Player controller, Entity guardBlocker, int distance)
        {
            ((Card)attacker).SpendStamina(distance, distance > 1 ? "远程" : "轻击");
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
            if (attacker is Card counted)
                counted.AttacksThisTurn++;
            bool ranged = distance > 1;
            ResolvePair(attacker, target, declaredTarget, guardBlocker as Card, ranged);
            // 攻击结算完成（取消路径不发——取消不算"攻击后"；原霜蚀配套，现战报/演出消费）
            EventManager.Instance.Publish(new AttackResolvedEvent
            {
                Attacker = attacker,
                Target = target,
                AttackingPlayer = controller
            });
        }

        /// <summary>援护不改变射程、攻击对象或波及枢轴。每一份伤害最多代受一次。</summary>
        public static bool CanAssist(Card protector, Entity victim)
        {
            var side = victim is Card card ? card.GetController() : victim as Player;
            return protector != null && side != null && protector != victim && victim.IsAlive
                && protector.GetController() == side && protector.GetZone() == Zone.Battlefield
                && protector.HasGuardAbility() && protector.CanSpendStamina(1) && !Effects.ChargeSystem.ActionLocked(protector)
                && !SuppressRules.IsOverloaded(protector) && StaminaRules.AreAdjacent(protector, victim);
        }

        /// <summary>实际承伤者决定倍率。先招架，再交共用重甲和防护管线，反击只由正战损引出。</summary>
        internal static int ResolveHit(Card source, Entity original, Card protector, int power, string style)
        {
            var cell = StaminaRules.CellOf(original);
            bool assisted = CanAssist(protector, original) && protector.SpendStamina(1, "援护");
            Entity actual = assisted ? protector : original;
            if (assisted && protector.GetEffectiveCounterCount(CounterRules.StealthCounter) > 0)
                protector.AddCounters(CounterRules.StealthCounter, -1);
            bool heavy = style == "Siege";
            int multiplier = heavy && !actual.HasKeyword(KeywordRules.Spellban) ? 2 : 1;
            int amount = Math.Max(0, power) * multiplier;
            var defender = actual as Card;
            bool stance = !assisted && defender != null && defender.Stance != DefenseStyle.None
                && defender.HasGuardAbility() && defender.GetPower() > 1 && defender.CanSpendStamina(1);
            int defenderPower = stance ? defender.GetPower() : 0;
            bool counter = stance && defender.Stance == DefenseStyle.Counter && style != "Counter"
                && StaminaRules.AreAdjacent(source, defender) && !source.HasKeyword(KeywordRules.Disarm);
            if (stance && defender.Stance == DefenseStyle.Parry && defender.SpendStamina(1, "招架"))
                amount = Math.Max(0, amount - defenderPower);
            var request = new Damage.DamageRequest
            {
                Source = source, Target = actual, Kind = Damage.DamageKind.Combat,
                Amount = amount, IsHeavy = heavy
            };
            int dealt = amount > 0 ? Damage.DamageResolverRegistry.For(source, actual).Resolve(request).Dealt : 0;
            EventManager.Instance.Publish(new CombatHitEvent
            {
                Source = source, Original = original, Recipient = actual, Style = style,
                CellX = cell?.x ?? -1, CellZ = cell?.z ?? -1, Multiplier = multiplier, Dealt = dealt
            });
            // 致死命中也兑现本次已满足的反击资格，随后交给状态检查处理死亡。
            if (counter && dealt > 0 && defender.SpendCounterStamina())
                ResolveHit(defender, source, null, defenderPower, "Counter");
            return dealt;
        }

        private void ResolvePair(Entity attacker, Entity target, Entity declaredTarget, Card protector, bool ranged)
        {
            int attackerPower = GetPower(attacker);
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
            // 实伤、姿态和援护均在 ResolveHit 中处理。
            ResolveHit((Card)attacker, declaredTarget, protector, attackerPower, ranged ? "Ranged" : "Light");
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
