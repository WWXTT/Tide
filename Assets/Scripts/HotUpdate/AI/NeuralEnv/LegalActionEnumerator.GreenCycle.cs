using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：绿线复合动作引导收表（P0 四段 / M1 / M2 / M3）；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
        // 2026-12-25 定稿版：英雄技能「牺牲」退役——原牺牲臂（第三段裸牺牲引导 / GreenCycleCandidates /
        // PickGreenSacrifice / FindSacrificeRow / GreenCycleAffordable / ApplyGreenCycle 旧两步）整段删除，
        // 文内「牺牲步」相关分支一律不可达（表里没有 HeroSkill 行）。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>P0 引导（2026-12-04 §16，**早期课程、可退火**）：T5 窗口把「沃土 → 铺到 11」摆到模型面前。
        /// 背景：随机初策略在「不打沃土不许献」+「T5 沃土不当土地烧」双闸下只能空过（20k 实测 1/36 胜）；
        /// 沃土本身是「手牌 −3 / 费 −6 / 地 +4」的净负动作，靠稀疏的 T5 兑现回报很难被探索到。
        /// 判据全在 GreenPlan.BloomGuideWanted / BloomLayGuideWanted（单源：刻度 5 ∧ 池 &lt; 11）。
        /// 沃土行不存在（付不出/被弃）→ 不引导，原表交回（绝不造空表）。
        /// **不留 EndTurn**（2026-12-04 晚修）：引导期表里只剩「沃土/铺地 + EndTurn」时，随机初策略
        /// 会有一半概率直接结束 T5 回合（upd2 实测 100 局 sac=0、94 负、均 2.6 步/局）。引导段的行恒可执行
        /// （付不出沃土 / 无可铺地牌时该段整体不生效 → 回全表），故不留兜底安全。
        /// 训练侧按 global_step 退火到 0（--green-guide-steps）。</summary>
        public static void ApplyGreenBloomGuide(GameCore core, Player me, LegalActionEnumerator legal)
        {
            if (legal == null) return;
            // 2026-12-10 M3 完整档（GuideMode=4）：不走向下 1/2/3 档的段判据，改按 M3 单步教师的
            // 「下一步」收表（四段 + 尾段，见 ApplyGreenM3Guide）。1/2/3 档的行为逐位不变。
            if (GreenPlan.GuideMode == 4) { ApplyGreenM3Guide(core, me, legal, responseStop: false); return; }
            // 2026-12-10 M2+M3 档（GuideMode=5）：刻度 3 走 M2 单步教师、刻度 ≥5 走 M3；其余刻度不收表。
            if (GreenPlan.GuideMode == 5)
            {
                int gs = GreenPlan.TurnScale(core, me);
                if (gs == 3) ApplyGreenM2Guide(core, me, legal, responseStop: false);
                else if (gs >= 5) ApplyGreenM3Guide(core, me, legal, responseStop: false);
                return;
            }
            // 2026-12-07 M1 判别闸（用户口径「辅助只减操作负担、不减判断」）：窗口内只留
            // [开 M1, 不开] 两行，强制模型回答「能不能开」。闸开时不再走下面旧的 M1 引导收表
            // （那是「开 / 结束回合」，否不可逆，且 key 条件由脚本预判）。
            if (GreenPlan.M1JudgeGate && GreenPlan.M1Window(core, me) && !GreenPlan.M1JudgeAnswered)
            {
                var gate = new List<TideAction>();
                foreach (var a in legal.Actions)
                    if (a.Type == TideActionType.GreenCycle
                        && (a.ModeIndex == GreenOptionExecutor.ModeOpenT2
                            || a.ModeIndex == GreenOptionExecutor.ModeDeclineM1))
                        gate.Add(a);
                if (gate.Count >= 2)
                {
                    legal.Actions.Clear();
                    legal.Actions.AddRange(gate);
                    legal.RebuildFeatures();
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        Console.WriteLine($"[green-guide-m1gate] t={GreenPlan.TurnScale(core, me)}"
                            + $" key={(GreenPlan.M1ShouldStart(core, me) ? 1 : 0)} rows={legal.Actions.Count}");
                    return;
                }
            }
            // 2026-12-07 M2 判别闸（用户口径 M1/M2 都打开）：刻度 3 窗口内只留 [开 M2, 不开]，
            // 强制模型回答「能不能开 M2」；旧 M2 引导收表在闸开时停用。
            if (GreenPlan.M2JudgeGate && GreenPlan.M2Window(core, me) && !GreenPlan.M2JudgeAnswered)
            {
                var gate2 = new List<TideAction>();
                foreach (var a in legal.Actions)
                    if (a.Type == TideActionType.GreenCycle
                        && (a.ModeIndex == GreenOptionExecutor.ModeOpenT4
                            || a.ModeIndex == GreenOptionExecutor.ModeDeclineM2))
                        gate2.Add(a);
                if (gate2.Count >= 2)
                {
                    legal.Actions.Clear();
                    legal.Actions.AddRange(gate2);
                    legal.RebuildFeatures();
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        Console.WriteLine($"[green-guide-m2gate] t={GreenPlan.TurnScale(core, me)}"
                            + $" ready={(GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4) ? 1 : 0)}"
                            + $" rows={legal.Actions.Count}");
                    return;
                }
            }
            // M1 段（2026-12-05）：刻度 1 把 OpenT2 宏摆到模型面前——只留 option + EndTurn。
            // 先手 T1（1 地→精灵→献 1→精灵#2）与后手 T2（2 地→精灵×2→献 2→沃土）共用该 option。
            if (!GreenPlan.M1JudgeGate && GreenPlan.M1GuideWanted(core, me))
            {
                var m1 = new List<TideAction>();
                bool hasM1 = false;
                foreach (var a in legal.Actions)
                {
                    if (a.Type == TideActionType.GreenCycle
                        && a.ModeIndex == GreenOptionExecutor.ModeOpenT2)
                    {
                        m1.Add(a);
                        hasM1 = true;
                    }
                    else if (a.Type == TideActionType.EndTurn)
                    {
                        m1.Add(a);
                    }
                }
                if (hasM1)
                {
                    legal.Actions.Clear();
                    legal.Actions.AddRange(m1);
                    legal.RebuildFeatures();
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        Console.WriteLine($"[green-guide-opent2] t={GreenPlan.TurnScale(core, me)}"
                            + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}"
                            + $" rows={legal.Actions.Count}");
                    return;
                }
            }
            // M2 段（2026-12-05）：刻度 3 把 OpenT4 宏摆到模型面前——只留 option + EndTurn，
            // 模型学「点 option」而不是逐张走 T3/T4；option 内部整段执行（铺地/沃土/精灵/献/归根/沃土#3）。
            if (!GreenPlan.M2JudgeGate && GreenPlan.OpenT4GuideWanted(core, me))
            {
                var opt = new List<TideAction>();
                bool hasOption = false;
                foreach (var a in legal.Actions)
                {
                    if (a.Type == TideActionType.GreenCycle
                        && a.ModeIndex == GreenOptionExecutor.ModeOpenT4)
                    {
                        opt.Add(a);
                        hasOption = true;
                    }
                    else if (a.Type == TideActionType.EndTurn)
                    {
                        opt.Add(a);
                    }
                }
                if (hasOption)
                {
                    legal.Actions.Clear();
                    legal.Actions.AddRange(opt);
                    legal.RebuildFeatures();
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        Console.WriteLine($"[green-guide-opent4] t={GreenPlan.TurnScale(core, me)}"
                            + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}"
                            + $" rows={legal.Actions.Count}");
                    return;
                }
            }
            // 第三段（2026-12-05：池够献、归根在手 → 只露裸牺牲行）已随 2026-12-25 英雄技能退役删除——
            // 牺牲行=HeroSkill 行，枚举器不再产生；判据 GreenPlan.SacrificeGuideWanted 同批删除。
            // 第四段（2026-12-05）：裸牺牲后池已清空、本回合还没归根 → 只露归根行（动作对的第二半）。
            // 主表与**响应停靠**共用（响应窗里行类型是 RespondPlay）；见 ApplyGreenReturnGuide。
            if (ApplyGreenReturnGuide(core, me, legal)) return;
            // 第二段（GuideMode≥2）：沃土已打、池 < 11、cap 有余量 → 只露铺地行（垫到 11）。
            if (GreenPlan.BloomLayGuideWanted(core, me))
            {
                // 2026-12-05 修：铺地段只用**非最后一张 key** 的铺地行。原先把所有 PlayLand 行都露出来，
                // 手里只剩 key 时（T5 实测 pool=10 hand=[归根]）会把唯一一张归根/阿格洛斯当土地铺掉，
                // 献掉的池牌再也回不来 → T5 必空。这里用 IsKeyForLandFold(keep=null) 的「最后一张」口径：
                // 当前段完整 keep 集是给模型自己决策用的，铺地引导若照它保沃土/2 精灵，后手回收后会剩不下
                // 足够的地（P2 需要铺 10 张），反而走不到 11。最后一张归根/阿格洛斯仍受保护。
                // 2026-12-05（P2 T6）：后手还要保**最后一只小精灵**——T6 的 10 地 + 4 彩 = 14 < 15，
                // 全靠精灵 −2 落到阿格洛斯/归根；铺地段把它铺掉就直接断掉这一档。
                bool first = ReferenceEquals(core.Player1, me);
                var lands = new List<TideAction>();
                foreach (var a in legal.Actions)
                {
                    bool key = a.Card != null && GreenPlan.IsKeyForLandFold(core, me, a.Card, null);
                    bool lastSpirit = !first && a.Card != null
                        && GreenPlan.NameOf(a.Card) == GreenPlan.NameSpirit
                        && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 1;
                    if (a.Type == TideActionType.PlayLand && !key && !lastSpirit) lands.Add(a);
                }
                if (lands.Count > 0)
                {
                    legal.Actions.Clear();
                    legal.Actions.AddRange(lands);
                    legal.RebuildFeatures();
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        Console.WriteLine($"[green-guide-lay] t={GreenPlan.TurnScale(core, me)}"
                            + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}"
                            + $" rows={legal.Actions.Count}");
                }
                return;
            }
            if (!GreenPlan.BloomGuideWanted(core, me)) return;
            var bloom = new List<TideAction>();
            foreach (var a in legal.Actions)
                if (a.Type == TideActionType.PlayCard && GreenPlan.Is(a.Card, GreenPlan.NameBloom)) bloom.Add(a);
            if (bloom.Count == 0)
            {
                // 2026-12-04 诊断：沃土在手但**没有可付的 PlayCard 行**（付不出/域空/被闸）——
                // 这是「引导没生效」的另一条路径，必须留痕（否则看起来像引导从未触发）。
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                {
                    var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
                    var names = string.Join(",", hand.Where(c => c != null).Select(GreenPlan.NameOf));
                    var types = string.Join(",", legal.Actions.Take(8).Select(a => a.Type.ToString()));
                    Console.WriteLine($"[green-guide-norow] t={GreenPlan.TurnScale(core, me)}"
                        + $" pool={GreenPlan.TotalLands(core, me)} hand=[{names}] rows={legal.Actions.Count}"
                        + $" first=[{types}]");
                }
                return; // 没有可付的沃土行：不引导
            }
            legal.Actions.Clear();
            legal.Actions.AddRange(bloom);
            legal.RebuildFeatures(); // 行集变了，特征张量必须同批重建（错位=直接毁训练）
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[green-guide] t={GreenPlan.TurnScale(core, me)} pool={GreenPlan.TotalLands(core, me)}"
                    + $" rows={legal.Actions.Count} bloom={bloom.Count}");
        }

        /// <summary>P0 引导·第四段（2026-12-05）：裸牺牲后（池 0、本回合还没归根）只露归根行。
        /// 主表（PlayCard）与**响应停靠**（RespondPlay）共用——2026-12-05 实测部分局裸牺牲后
        /// 先进 response 停靠，模型会 RespondPlay 沃土把归根跳掉；响应窗也必须收成归根。
        /// 返回是否替换了行集；false=没生效/没有归根行，保持原表。</summary>
        public static bool ApplyGreenReturnGuide(GameCore core, Player me, LegalActionEnumerator legal,
            bool responseStop = false)
        {
            if (legal == null) return false;
            // 2026-12-10：GuideMode=4（M3 完整档）的响应表收表走 ApplyGreenM3Guide——教师下一步是「归根」时
            // 只露归根的 RespondPlay 行（与下面第四段同目的：别在响应窗把归根跳掉）；其余步不收。
            if (GreenPlan.GuideMode == 4)
                return responseStop && ApplyGreenM3Guide(core, me, legal, responseStop: true);
            if (!GreenPlan.ReturnGuideWanted(core, me)) return false;
            var rets = new List<TideAction>();
            foreach (var a in legal.Actions)
                if ((a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay)
                    && a.Card != null && GreenPlan.Is(a.Card, GreenPlan.NameReturn))
                    rets.Add(a);
            if (rets.Count == 0) return false;
            legal.Actions.Clear();
            legal.Actions.AddRange(rets);
            legal.RebuildFeatures();
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[green-guide-return] t={GreenPlan.TurnScale(core, me)}"
                    + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}"
                    + $" resp={(responseStop ? 1 : 0)} rows={legal.Actions.Count}");
            return true;
        }

        /// <summary>M3 完整引导档（GuideMode=4，2026-12-10 两段课程）：**按 M3 单步教师的「下一步」收表**。
        /// 刻度 ≥5 的模型主表（以及教师下一步=归根时的响应表）只露「教师此刻所在的那一段」的行：
        /// 沃土行 / 非 key 铺地行 / 归根行 / 尾段 阿格洛斯行 或 小精灵行（牺牲步 2026-12-25 退役——
        /// 教师对该步恒给 row=-1，见 GreenStepTeacher.TryNextM3）。
        /// 与 1/2/3 档的差别：那几档按各自的段判据收表（判据与教师可能不一致，例：池够 11 就只露牺牲行，
        /// 哪怕这条献下去尾段付不出——该例是退役前的历史口径）；这一档收的永远是教师放行的那一步所在的段——教师给不出步
        /// （局面已偏离 / 闸不过 / 行匹配不上）就**不收表**，原表交回。于是：
        /// · 绝不造空表（教师行本身就在留下的行里；下方 Count==0 只是防御）；
        /// · 收表后 BuildResult 再在最终表上问一次教师，CE 标签与模型看到的表恒是同一张；
        /// · 不留 EndTurn（沿用 12-04 的口径：随机初策略见表里有 EndTurn 会有一半概率直接结束这一回合；
        ///   引导段的行恒可执行，真被引擎拒掉会进摘除表、表空时 AppendFallback 补 EndTurn，不会死锁）。
        /// 主表入口 ApplyGreenBloomGuide、响应表入口 ApplyGreenReturnGuide（仅归根步）。返回是否替换了行集。</summary>
        public static bool ApplyGreenM3Guide(GameCore core, Player me, LegalActionEnumerator legal,
            bool responseStop = false)
        {
            if (legal == null || legal.Actions.Count == 0) return false;
            if (!GreenStepTeacher.M3Window(core, me)) return false;
            bool dbg = Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1";
            GreenM3Step step;
            int row;
            string why, detail;
            if (!GreenStepTeacher.TryNextM3(core, me, legal, responseStop, out step, out row, out why, out detail)
                || row < 0)
            {
                if (dbg)
                    Console.WriteLine($"[green-guide-m3] seg=none resp={(responseStop ? 1 : 0)} why={why ?? "-"} {detail ?? "-"}");
                return false; // 教师无步 / 行不匹配：不收表
            }
            // 2026-12-10 口径：响应窗只在教师下一步是「归根」时收表——沃土/阿格洛斯的 RespondPlay 行
            // 不是 setup 链的图元，收了会逼模型在响应窗里打它们（12-05 实测「RespondPlay 沃土把归根跳掉」）；
            // 其余步原表交回。
            if (responseStop && step != GreenM3Step.Return) return false;
            var playType = responseStop ? TideActionType.RespondPlay : TideActionType.PlayCard;
            bool first = ReferenceEquals(core.Player1, me);
            var kept = new List<TideAction>();
            foreach (var a in legal.Actions)
            {
                bool hit;
                switch (step)
                {
                    case GreenM3Step.Bloom: hit = a.Type == playType && GreenPlan.Is(a.Card, GreenPlan.NameBloom); break;
                    case GreenM3Step.Return: hit = a.Type == playType && GreenPlan.Is(a.Card, GreenPlan.NameReturn); break;
                    case GreenM3Step.Panther: hit = a.Type == playType && GreenPlan.Is(a.Card, GreenPlan.NamePanther); break;
                    case GreenM3Step.Spirit: hit = a.Type == playType && GreenPlan.Is(a.Card, GreenPlan.NameSpirit); break;
                    case GreenM3Step.Sacrifice: hit = false; break; // 2026-12-25 退役：表里没有 HeroSkill 行（教师对本步恒 -1，实际到不了这里）
                    case GreenM3Step.Lay:
                        // 非 key 铺地行：macro 色行（Card=null）+ 逐张行里的非「最后一张归根/阿格洛斯」；
                        // 后手保最后一只小精灵（同第二段旧口径：T6 的 −2 载体）
                        hit = a.Type == TideActionType.PlayLand
                             && (a.Card == null
                                 || (!GreenPlan.IsKeyForLandFold(core, me, a.Card, null)
                                     && !(!first && GreenPlan.NameOf(a.Card) == GreenPlan.NameSpirit
                                          && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 1)));
                        break;
                    default: hit = false; break;
                }
                if (hit) kept.Add(a);
            }
            if (kept.Count == 0) return false; // 防御：绝不造空表
            int orig = legal.Actions.Count;
            legal.Actions.Clear();
            legal.Actions.AddRange(kept);
            legal.RebuildFeatures(); // 行集变了，特征张量必须同批重建（错位=直接毁训练）
            if (dbg)
                Console.WriteLine($"[green-guide-m3] seg={step} rows={kept.Count}/{orig} resp={(responseStop ? 1 : 0)}"
                    + $" t={GreenPlan.TurnScale(core, me)} pool={GreenPlan.TotalLands(core, me)}"
                    + $" cap={core.ElementPool.GetLandCap(me)} {detail ?? "-"}");
            return true;
        }

        /// <summary>M2 引导档（GuideMode=5，2026-12-10）：刻度 3 的模型主表按 M2 单步教师的「下一步」收表——
        /// 沃土 / 非 key 铺地 / 归根 / 小精灵（−2 载体）那一类行（牺牲行 2026-12-25 退役）；教师无步/行不匹配就不收表。
        /// 与 M3 档同一思路；M2 的献是全献 macro 行（教师只教集合匹配的提交行）。</summary>
        public static bool ApplyGreenM2Guide(GameCore core, Player me, LegalActionEnumerator legal,
            bool responseStop = false)
        {
            if (legal == null || legal.Actions.Count == 0 || responseStop) return false;
            if (!GreenStepTeacher.RouteStepWindow(core, me)) return false;
            bool dbg = Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1";
            if (!GreenStepTeacher.TryNextRow(core, me, legal, out int row, out string why) || row < 0)
            {
                if (dbg) Console.WriteLine($"[green-guide-m2] seg=none why={why ?? "-"} rows={legal.Actions.Count}");
                return false;
            }
            var want = legal.Actions[row];
            bool first = ReferenceEquals(core.Player1, me);
            var kept = new List<TideAction>();
            foreach (var a in legal.Actions)
            {
                bool hit;
                // want 取自 legal.Actions：表里没有 HeroSkill 行（2026-12-25 退役），原「牺牲行同类全留」分支删除。
                if (want.Type == TideActionType.PlayLand)
                    hit = a.Type == TideActionType.PlayLand
                          && (a.Card == null
                              || (!GreenPlan.IsKeyForLandFold(core, me, a.Card, null)
                                  && !(!first && GreenPlan.NameOf(a.Card) == GreenPlan.NameSpirit
                                       && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 1)));
                else if (want.Type == TideActionType.PlayCard && want.Card != null)
                    hit = a.Type == TideActionType.PlayCard && GreenPlan.Is(a.Card, GreenPlan.NameOf(want.Card));
                else hit = false;
                if (hit) kept.Add(a);
            }
            if (kept.Count == 0) return false;
            int orig = legal.Actions.Count;
            legal.Actions.Clear();
            legal.Actions.AddRange(kept);
            legal.RebuildFeatures();
            if (dbg)
                Console.WriteLine($"[green-guide-m2] row={row} rows={kept.Count}/{orig} t={GreenPlan.TurnScale(core, me)}"
                    + $" pool={GreenPlan.TotalLands(core, me)} cap={core.ElementPool.GetLandCap(me)}");
            return true;
        }

        // P7（2026-12-04 §16）手牌上限弃牌的 keep 过滤 ApplyGreenDiscardKeep 已于 2026-12-25 定稿版
        // 随「彻底取消手牌上限」删除（GreenPlan.BuildKeepSet / IsHandKeepForDiscard 随之无消费方）。

        /// <summary>绿「归根」卡 ID（与 TideHeadlessDriver.IdGreenRecall / ScriptActionProbe.GenelCardId 同源）。</summary>
        public const string GreenReturnCardId = "C_D1A00009";

        // ---- 2026-12-25 退役（英雄技能「牺牲」整链删除，引擎无牺牲入口）----
        // 已删成员（全文见 git 历史）：GreenPayoffCardId / GreenSpiritCardName 两个常量（仅牺牲候选收集读）、
        // GreenCycleCandidates（牺牲候选=池卡+场上小精灵，OrderSacrifice 排序）、PickGreenSacrifice（K=1 目标）、
        // FindSacrificeRow（找「牺牲」HeroSkill 行；原 internal 供 GreenOptionExecutor 复用——其牺牲图元
        // 现已恒 false）、GreenCycleAffordable（归根费+牺牲技能费可付性）、ApplyGreenCycle（mode 0 旧两步
        // 「牺牲→归根」：ActivateHeroSkill → DrainStack → 重枚举 → 归根行 Apply）。
        // mode 0 行自 2026-12-07 起不再枚举，Apply 对该档直接返回 false。
    }
}
