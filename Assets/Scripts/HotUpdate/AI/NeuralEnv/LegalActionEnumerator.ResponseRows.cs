using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：响应窗行枚举：自愿桶/横置产素/绿环/守卫/响应出牌；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
        // 2026-12-25 定稿版：英雄技能行枚举（EnumerateHeroSkill）及其专用的「沃土先于牺牲」顺序闸
        //（HasPrefixAtom/IsGreenSacrificeOrderBlocked/T5SacrificePool/AnyBloomCastable/CountLandFoldEligible）
        // 已随角色技能系统整链删除——TideActionType.HeroSkill=5 保留为墓碑号位，枚举器不再产生该行。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>战场单位列表：2026-12-03 场地概念移除后不再剔场地——按原序，
        /// 枚举器循环下标与观测战场槽 [0..9]（v25 战场 10 槽）的单位序编码对齐（CardIndex(zoneIndex)=单位序号）。</summary>
        private static List<Card> BattlefieldUnits(ZoneManager zm, Player p)
        {
            var cards = zm.GetCards(p, Zone.Battlefield);
            var units = new List<Card>(cards.Count);
            foreach (var c in cards)
                if (c != null) units.Add(c);
            return units;
        }

        /// <summary>自愿桶待发效果行（v2）：栈机器待发队列中可发动的自愿效果（触发式可选项——
        /// 「响应期自愿触发」决策点）。主动不在此（走 EnumerateActivate 的卡面扫描口径）。
        /// Apply → StackEngine.PlayerActivateVoluntary（速度门在栈机器内）。</summary>
        private void EnumerateVoluntaryTriggers(GameCore core, Player me)
        {
            foreach (var pe in core.StackEngine.GetActivatableVoluntaryEffects(me))
            {
                if (pe?.Effect == null) continue;
                if (pe.Effect.IsActivatedEffect) continue;
                if (UnsupportedForAi(pe.Effect)) continue; // 未来交互原子闸（镜像 SimpleAI；P1 后现无条目）
                Actions.Add(BuildVoluntaryAction(core, me, pe));
            }
        }

        /// <summary>生物产元素行（v3 契约 §1 TapCreature=11）：带地牌特性(LandTrait)且可耗体的生物，
        /// 耗 1 体力产 1 元素进临时钱包（2026-12-25 定稿版横置改耗体；产色自动=费用首色，无分支——只决策"哪只/何时"）。
        /// 资格镜像 GameActions.TapCreatureForElement 守卫：CanSpendStamina(StaminaRules.AttackCost)=行动许可 ∧ 体力 ≥1
        ///（含 IsAlive；教学闸在 RL 为 null 不检）。</summary>
        private void EnumerateTapCreatures(GameCore core, Player me, ZoneManager zm)
        {
            var bf = BattlefieldUnits(zm, me); // v15 拆场地：i 与观测战场单位槽序对齐
            for (int i = 0; i < bf.Count; i++)
            {
                var c = bf[i];
                if (!c.IsAlive || !c.CanSpendStamina(StaminaRules.AttackCost)) continue; // 体力闸（原 IsTapped，2026-12-25 改）
                if (!c.HasKeyword(Attribute.KeywordRules.LandTrait)) continue;
                if (!ReferenceEquals(c.GetController(), me)) continue;
                Actions.Add(new TideAction
                {
                    Type = TideActionType.TapCreature,
                    Card = c,
                    SourceIndex = TideObservation.CardIndex(me, me, Zone.Battlefield, i),
                    TargetIndex = -1,
                });
            }
        }

        // ===================================================== 绿线复合动作（2026-11-29；v24 扩 option 档） =====================================================
        /// <summary>v24（2026-12-01 P2）option 档 modeIndex 1..4——<see cref="GreenOptionExecutor"/>：
        /// OpenT2/OpenT4/Payoff 整段内部执行，把 20 步承诺降到 3–5 个入口决策（规划 §5.1）。
        ///
        /// **2026-12-07 P1 路线宏教师（用户定案，P1/P2 共同）**：不再枚举 mode 0（旧两步合并）、
        /// mode 1（OpenT2/M1）、mode 2（OpenT4/M2）及其判别闸「不开」行（mode 5/6，闸已停用、
        /// 开行删除后不再有意义）——M1/M2 的执行移到驱动侧宏教师（P1：TryRouteMacroAuto 整段代跑；
        /// P2：单步教师另出方案）。**保留 mode 3**（Payoff，与 `TIDE_GREEN_NO_FULLPAYOFF` 同闸）
        /// **与 mode 4**（尾段重铺+阿格洛斯）。脚本/对手侧不受影响：GreenRampStrategy 固定线
        /// 直接调执行器，不看 LAE 行；模型侧没有绿宏行可点（M3 自由段不受影响）。
        /// 行 Card=null/SourceIndex=-1/PickMode=2（复合标记），档位在 [4]modeIndex（Signature 含
        /// ModeIndex，互不误并）；插最前防 EnforceActionCap 截断。</summary>
        private void EnumerateGreenCycle(GameCore core, Player me)
        {
            // ===== v24 option 档（mode 3..4）：倒序插入，最终表头顺序 = [mode3, mode4] =====
            var options = new List<TideAction>();
            // Payoff（mode 3）：池/除外区有阿格洛斯 ∧ 归根在手 ∧ 归根**按卡可付**（CanAffordCast）。
            // 2026-12-25：三段 option 的入口 CanStart 自英雄技能退役后恒 false（sac:retired），本行实际不再出现。
            // 2026-12-01 ⑬ 场景实证修正：「可付」不能用归根 PlayCard 行在列判——枚举点除外区可为空
            //（牺牲还没发生），归根=全域回收、无目标可指 → 行不在列 → option 永不出现（死锁：
            // 不点 option 就没牺牲、没牺牲归根行就不在）。旧 mode0 两步不受此影响（牺牲后重枚举；
            // 2026-12-07 起 mode0 已删，此注保留作 mode3 判据的来由）。
            Card payoffReturn = null;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameReturn) { payoffReturn = c; break; }
            // 2026-12-04 B 阶段诊断开关：TIDE_GREEN_NO_FULLPAYOFF=1 时不出整段 Payoff（mode3）——
            // 迫使模型自己做 Setup（沃土/献/归根），只保留 mode4 尾段（mode0 合并行 2026-12-07 已删）。
            // 用途：验证「模型自己开链 + 尾段执行器」的 B 形态；默认关（不设变量=旧行为）。
            bool allowFullPayoff = Environment.GetEnvironmentVariable("TIDE_GREEN_NO_FULLPAYOFF") != "1";
            if (allowFullPayoff && payoffReturn != null
                && GameActions.CanAffordCast(core, me, payoffReturn, 0)
                && (GreenPlan.HasPantherInPool(core, me) || GreenPlan.HasPantherInGrave(core, me))
                && HasGreenSacrificeMaterial(core, me)
                && GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoff))
            {
                options.Add(new TideAction
                {
                    Type = TideActionType.GreenCycle,
                    Card = null, SourceIndex = -1, TargetIndex = -1,
                    ModeIndex = GreenOptionExecutor.ModePayoff, PicksRemaining = 0, PickMode = 2,
                });
            }
            // B 阶段尾段（2026-12-04 用户目标）：Setup（沃土/献/归根）已由模型完成 → 只出
            // 「重铺 11 + 大哥」一条 option，把 T5 起手到大哥的 15 个手工动作压成 3 个决策
            // （沃土 + 献&归根 + 尾段），同时保留"模型自己开链"。与 mode 3 互斥：
            // 归根已打掉（不在手）+ 大哥回手 + 池已清空（CanStart 同判）。
            // 2026-12-10 M3 单步教师课程诊断开关：TIDE_GREEN_NO_TAILPAYOFF=1 时不出尾段（mode4）——
            // 与 TIDE_GREEN_NO_FULLPAYOFF 同族（进程级环境变量，默认不设=旧行为）。教师要把
            // 「回铺 → 阿格洛斯 / 精灵 −2 → 阿格洛斯」逐步教给模型；尾段 option 还在表里的话，
            // 模型一点它，「出阿格洛斯」那一步又由执行器代打，CE 标签永远落不到那一行上。
            // 只影响模型主表的行集；脚本/游戏内默认不设、照旧出行。
            bool allowTailPayoff = Environment.GetEnvironmentVariable("TIDE_GREEN_NO_TAILPAYOFF") != "1";
            if (allowTailPayoff && GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModePayoffCast))
            {
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                    Console.WriteLine($"[opt-row] mode4 t={GreenPlan.TurnScale(core, me)}"
                        + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}"
                        + $" hand={(core.ZoneManager.GetCards(me, Zone.Hand)?.Count ?? 0)}");
                options.Add(new TideAction
                {
                    Type = TideActionType.GreenCycle,
                    Card = null, SourceIndex = -1, TargetIndex = -1,
                    ModeIndex = GreenOptionExecutor.ModePayoffCast, PicksRemaining = 0, PickMode = 2,
                });
            }
            for (int i = options.Count - 1; i >= 0; i--) Actions.Insert(0, options[i]);

            // 2026-12-07 P1 路线宏教师：mode 0（旧两步「牺牲→归根」合并行）整段删除——
            // 模型侧不再有绿宏入口（mode 1/2 同批删除），脚本侧走执行器直调不受影响。
        }

        /// <summary>v24（2026-12-01 P2）：有无绿牺牲材料（Payoff 前置——镜像 GreenOptionExecutor.Sacrifice
        /// 的候选收集：战场任意单位 / 池卡 / 元素池区卡 任一存在即可，OrderSacrifice 内部再排除归根/场上阿格洛斯）。</summary>
        private static bool HasGreenSacrificeMaterial(GameCore core, Player me)
        {
            if ((core.ZoneManager.GetCards(me, Zone.Battlefield)?.Count ?? 0) > 0) return true;
            if (core.ElementPool.GetPooledCards(me).Any(pc => pc?.SourceCard != null)) return true;
            if ((core.ZoneManager.GetCards(me, Zone.ElementPool)?.Count ?? 0) > 0) return true;
            return false;
        }

        // ===================================================== 响应窗口枚举辅助 =====================================================

        private static TideAction BuildGuardAction(GameCore core, Player me, ResponseOption opt)
        {
            var attackTarget = opt.AttackInstance.Targets != null && opt.AttackInstance.Targets.Count > 0
                ? opt.AttackInstance.Targets[0]
                : null;
            return new TideAction
            {
                Type = TideActionType.Guard,
                Card = opt.SourceCard,
                Guarder = opt.SourceCard != null ? (Entity)opt.SourceCard : (Entity)opt.SourcePlayer,
                Target = attackTarget,
                Targets = attackTarget != null ? new List<Entity> { attackTarget } : null,
                AttackInstance = opt.AttackInstance,
                SourceIndex = TideObservation.IndexOfCard(core, me, opt.SourceCard),
                TargetIndex = attackTarget is Card tc ? TideObservation.IndexOfCard(core, me, tc) : -1,
                TargetKindCode = attackTarget is Player ? 2 : (attackTarget is Card ? 1 : 0),
                ResponseContext = true,
            };
        }

        private static TideAction BuildVoluntaryAction(GameCore core, Player me, PendingEffect pe)
        {
            var srcCard = pe.Source as Card;
            return new TideAction
            {
                Type = TideActionType.VoluntaryTrigger,
                Card = srcCard,
                Effect = pe.Effect,
                Pending = pe,
                SourceIndex = srcCard != null ? TideObservation.IndexOfCard(core, me, srcCard) : -1,
                TargetIndex = -1, // 触发式目标由定义解析，不展开
                ResponseContext = true,
            };
        }

        /// <summary>响应出牌行（v2）：手牌卡在响应窗口打出（发动无效/效果无效等反制）。
        /// 预检镜像 GameActions.PlayCardInResponse/PushCardCast：速度门（2026-11-01 统一口径：
        /// 速≥1 且 速≥记速器——同速可接；响应窗口恒非空栈，空栈首动豁免不触发）
        /// + RuleHooks + 战场容量 + 费用（含 pending 承诺）+ 目标域；目标逐张展开。</summary>
        private void EnumerateRespondPlay(GameCore core, Player me)
        {
            var engine = core.StackEngine;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (core.StackEngine != null) hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList(); // S3b
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                if (!RuleHooks.CanPlay(core, me, c, Zone.Hand)) continue;
                if (GameActions.GetPayloadGateReject(core, me, c) != null) continue; // 代价门槛镜像（①可支付②无目标③按色地牌——2026-10-31 代价地牌统一定案）
                int castSpeed = SpeedCalculator.GetCardCastSpeed(c);
                if (castSpeed < 1 || castSpeed < engine.SpeedCounter.DeclaredSpeed) continue; // 同速可接（镜像 PushCardCast/CollectAvailableResponses）
                if (!IsSpell(c) && !core.ZoneManager.HasBattlefieldSpace(me)) continue; // 2026-12-03 场地概念移除：永久物统一占容量

                int modes = ModeCount(c);
                var castDefs = GameActions.GetCastableEffectDefinitions(c);
                for (int m = 0; m < modes; m++)
                {
                    if (!GameActions.CanAffordCast(core, me, c, m)) continue;
                    if (!TargetDomainService.HasPlayableTargets(core, me, c, m)) continue;
                    if (m < castDefs.Count && UnsupportedForAi(castDefs[m])) continue; // 2026-11-15 审计 §1：镜像 EnumeratePlayCard 闸

                    int src = TideObservation.CardIndex(me, me, Zone.Hand, i);
                    foreach (var set in ExpandCardTargets(core, me, c, m))
                        AddRowsWithInteraction(core, me, m < castDefs.Count ? castDefs[m] : null,
                            TideActionType.RespondPlay, c, m, src, set.Targets, response: true,
                            reference: ReferencePickOf(core, me, c, m, set.Targets),
                            pickPlan: set.Plan, pickMacro: set.Macro); // P1 v0.3 展开 + A6 多步计划随行；v22 S2a macro 选项行
                }
            }
        }
    }
}
