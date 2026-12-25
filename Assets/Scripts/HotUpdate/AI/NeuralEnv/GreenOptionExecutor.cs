using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 绿线 option 整段执行器（v24 2026-12-01 P2 结构段；2026-12-02 修复版，见
    /// docs/GreenOption执行器修复计划_2026-12.md（已删 2026-12-07））。
    ///
    /// GreenCycle=14 的 [4]modeIndex 0..3：0=旧两步（LegalActionEnumerator.ApplyGreenCycle 保留兼容）、
    /// 1=OpenT2、2=OpenT4、3=Payoff——脚本判时机、本类整段同步执行。
    ///
    /// 2026-12-02 第一轮修复（打牌直构正口 / 精灵显式减费 / 献前守恒闸 / Payoff 段形 / 段内保留集）：
    /// · 打牌改直构 TideAction 走 LegalActionEnumerator.Apply 正口（引擎终审），不再「重枚举行找目标」；
    /// · 小精灵减费显式带目标（镜像脚本减费落点规则——2026-12-09 起单源 GreenPlan.OrderCostDownTargets /
    ///   CostDownTargetScore：T1/T2/T4 尾给沃土、T4 归根前给归根、Payoff 给阿格洛斯）；
    /// · 牺牲前守恒闸：预演「牺牲后可用费 ≥ 归根/沃土折后价」，不满足在**献之前**中止（LastBroken=false）；
    /// · Payoff 段形对齐脚本 T5/T6 费基：沃土先行（差费继续）+ 后手 2 小精灵牺牲前下场；
    /// · LayLandsTo 段内保留集（本段后续图元还要用的牌不烧）；Sacrifice 成功后置 LastBroken=true。
    ///
    /// 2026-12-02 第二轮（G0 复核 200 局：失败 44/296=14.9%；同批对照 27/200 后确认为 option 臂、
    /// 不是纯脚本基线——纯脚本同构建实测 49/200=24.5%，见下）：
    /// · R1 守恒闸改「钱包 + 未横置地 − 被献的未横置地 + 每献 1 张 1 彩」，并支持预扣段内开销（debit）
    ///   ——旧式只看临时钱包（mana=1/pay=4），系统性低估；
    /// · R2 新增 CanStart(mode)：技能未横置 + key 齐 + 预扣沃土#2/精灵后仍付得起——入口可完成性；
    /// · R3 A 档入口闸单源（OptionGateReady）：闸就绪时脚本技能不横置（防 sac:norow），_optionTried 后放行；
    /// · R4 LAE option 行（mode2/3）加 CanStart：付不出的局不出行、模型不可选；
    /// · R5 端态断言 VerifyEndState：OpenT4 成功⇒归根在墓、Payoff 成功⇒阿格洛斯在战场，不符计数 EndStateFails。
    /// 修复后同构建 2×200 局：A 档 103/400=25.75%（脚本基线 49/200=24.5%，−5pp 门内）、
    /// option 失败 0/341、端态不符 0、M3|M2=61.5%（详见修复计划 §4）。
    ///
    /// 2026-12-05 分步编码（docs/绿预组策略执行.md §0 / §2；原《绿预组_分步编码实施计划》阶段 A，2026-12-13 并入，旧文全文在提交 `84f17de5`）：OpenT2 升级为 **M1 决策节点**——
    /// 模型只做二元选择（点 option / 不点），本类用 `ExecuteM1Perfect` 保证执行段零失败
    /// （入口 CanStart 即 M1ShouldStart、端态 M1EndStateOk 双闸）。M1 行只在 T1/T2 自己的回合 key 齐时出现
    /// （有引导/无引导同表），不再在 T3+ 误出（E20 缺陷 1 的行侧修复）。
    /// </summary>
    public static class GreenOptionExecutor
    {
        /// <summary>旧两步「牺牲→归根」（LAE.ApplyGreenCycle 处理）。2026-12-07 P1/P2：mode 0 行
        /// 已从枚举表删除（模型侧无绿宏入口）；常量与 Apply 分发保留作兼容（P1 宏教师直调
        /// mode 1/2、P2 单步教师走普通行，都不经此档）。</summary>
        public const int ModeGreenCycle = 0;
        /// <summary>M1（2026-12-05 分步编码）：模型只判「T1/T2 现在能不能开」，脚本完美执行启动段。
        /// 先手 T1=落 1 地→精灵→献 1→精灵#2；后手 T2=落 2 地→精灵×2→献 2→沃土。
        /// 2026-12-07 P1/P2：mode 1 行已从枚举表删除——P1 宏教师由驱动调 ExecuteM1Perfect 代跑；
        /// P2 单步教师（GreenStepTeacher）把本段拆成逐步行教给模型。</summary>
        public const int ModeOpenT2 = 1;
        /// <summary>落地 → 沃土#2 → 全献 → 归根 → 重铺 → 沃土#3。2026-12-07 P1/P2：mode 2 行已从
        /// 枚举表删除——P1 宏教师由驱动调 ApplyOpenT4 代跑；P2 单步教师逐步教（GreenStepTeacher）。</summary>
        public const int ModeOpenT4 = 2;
        public const int ModePayoff = 3;     // 沃土 → （后手 2 精灵）→ 献 → 归根 → 重铺 → 阿格洛斯
        /// <summary>B 阶段尾段 option（2026-12-04 用户目标）：Setup（沃土/献/归根）由模型自己做，
        /// 本档只做 CastPayoff = 重铺到 11 → 阿格洛斯（差费时补沃土/精灵）。用于把 T5 起手到大哥的
        /// 15 个手工动作压成「沃土 + 献&归根 + 尾段」3 个决策，同时保留"模型自己开链"。</summary>
        public const int ModePayoffCast = 4;
        /// <summary>M1 判别闸的「不开」档（2026-12-07）：零状态动作，只把 `GreenPlan.M1JudgeAnswered`
        /// 置位——本回合不再问，下一次枚举回全表。选中它本身不改任何局面（不是取消 M1 的铺地/献）。
        /// 与 mode 0..4 共用 GreenCycle，档位在动作特征 [4]。</summary>
        public const int ModeDeclineM1 = 5;
        /// <summary>M2 判别闸的「不开」档（2026-12-07）：零状态动作，只置 `GreenPlan.M2JudgeAnswered`；
        /// 本回合不再问 M2，下一次枚举回全表。与 M1 的 mode 5 同构。</summary>
        public const int ModeDeclineM2 = 6;

        /// <summary>最近一次失败图元（诊断只读：段名:图元:原因；成功后为 null）。</summary>
        public static string LastFail;

        /// <summary>最近一次 Apply 失败时是否已发生不可逆消耗（牺牲成功过）——
        /// true=Broken（局面已损），false=Aborted（献之前中止，可安全交还脚本接管）。</summary>
        public static bool LastBroken;

        /// <summary>M1 完美执行成功次数（2026-12-05 分步编码）：每次 `ExecuteM1Perfect` 返回 true 且
        /// 端态校验通过时自增。只增不清（跨局累计）——TideHeadlessDriver 用「本步前后差值」判
        /// 「M1 释放成功」并给 +2.0；训练 stats 的 M1 达成率同源。</summary>
        public static int M1SuccessSeq;

        /// <summary>执行器代打进行中的深度（2026-12-09）：<c>Cast</c> 的 Apply+DrainStack 期间 &gt;0。
        /// 只读标记——训练模型座的减费落点共享序钩子（TideHeadlessDriver.ModelSeatTargetOrder）据此
        /// **不接管**：执行器的小精灵自带指定落点，由 <c>Cast</c> 临时装的调用方级钩子
        ///（TargetSelectionService.ExplicitAutoOrder，2026-12-09）钉在那张卡上，M1/M2 教师段不归模型座钩子管。</summary>
        public static int CastDepth;

        public static bool Apply(GameCore core, Player me, int modeIndex)
        {
            LastFail = null;
            LastBroken = false;
            LastFailDetail = null; // 2026-12-06：成功步也会打印 detail（[opt] 行），不清会把上一段的失败账单带出来
            bool ok;
            switch (modeIndex)
            {
                case ModeOpenT2: ok = ExecuteM1Perfect(core, me); break; // 分步编码 M1：模型只决策，脚本完美执行
                case ModeDeclineM1:
                    // 判别闸的「不开」：零状态，只记已回答（本回合不再问；下一次枚举回全表）。
                    GreenPlan.M1JudgeAnswered = true;
                    ok = true;
                    break;
                case ModeDeclineM2:
                    // M2 判别闸的「不开」：同上（2026-12-07，用户口径 M1/M2 都打开）。
                    GreenPlan.M2JudgeAnswered = true;
                    ok = true;
                    break;
                case ModeOpenT4:
                    // 2026-12-07 判别闸：M2 行在窗口内无条件出现（key 不齐也出），这里先过
                    // CanStart——答「开」但不可启动时零改动拒绝（`m2:not-ready`），就是负样本。
                    if (!CanStart(core, me, ModeOpenT4)) { LastFail = "m2:not-ready"; ok = false; }
                    else ok = ApplyOpenT4(core, me);
                    break;
                case ModePayoff: ok = ApplyPayoff(core, me); break;
                case ModePayoffCast: ok = CastPayoff(core, me); break; // B 阶段：只做尾段
                default: return false; // mode 0 不走这里（LAE.Apply 分发前置分流）
            }
            if (ok) VerifyEndState(core, me, modeIndex); // G0 门③：返回成功但端态不符 = 0
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                Console.WriteLine($"[opt] mode={modeIndex} ok={ok} fail={LastFail ?? "-"} lay={LastLayStop ?? "-"}"
                    + (LastLayStop == "no-pick" ? $" nopick={LastNoPickDetail ?? "-"}" : "") // 2026-12-08：no-pick 逐闸拒绝明细（哪条闸把可烧牌挡掉）
                    + $" detail={LastFailDetail ?? "-"}");
            return ok;
        }

        /// <summary>端态不符计数（G0 门③证据）：Apply/CastPayoff 返回 true 但可观测端态不成立。</summary>
        public static int EndStateFails;

        private static void VerifyEndState(GameCore core, Player me, int modeIndex)
        {
            bool bad = false;
            if (modeIndex == ModeOpenT4)
                bad = !HasInZone(core, me, Zone.Graveyard, GreenPlan.NameReturn);   // 归根必须已结算
            else if (modeIndex == ModePayoff || modeIndex == ModePayoffCast)
                bad = !HasInZone(core, me, Zone.Battlefield, GreenPlan.NamePanther); // 阿格洛斯必须已入场
            if (bad)
            {
                EndStateFails++;
                Console.WriteLine($"[opt-endstate] mode={modeIndex} mismatch（返回成功但端态不成立）");
            }
        }

        private static bool HasInZone(GameCore core, Player me, Zone zone, string name)
        {
            foreach (var c in core.ZoneManager.GetCards(me, zone) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == name) return true;
            return false;
        }

        private static bool Fail(string where)
        {
            if (LastFail == null) LastFail = where + (LastBroken ? ":broken" : ""); // 内层细分优先，外层段名兜底
            return false;
        }

        // ===================================================== 段形（对齐脚本固定段） =====

        /// <summary>分步编码 M1（2026-12-05，docs/绿预组策略执行.md §0 / §2；原《绿预组_分步编码实施计划》阶段 A，2026-12-13 并入，旧文全文在提交 `84f17de5`）：
        /// 模型唯一的职责=在 T1/T2 判「现在能不能开」（option 行 vs EndTurn，二元）；
        /// 本方法负责把启动段**完美**执行完，失败路径全部挡在不可逆消耗之前。
        ///
        /// 先手 T1 形：落 1 地 → 精灵 → 献 1 → 精灵#2（沃土留手，T3 才付得起）；
        /// 后手 T2 形：落 2 地 → 精灵×2 → 献 2 → 沃土（6−4=2，献出的 2 彩付）。
        /// 精灵减费落点=沃土（GreenPlan.CostDownTargetScore 刻度 1 口径）。
        ///
        /// 前置复用 CanStart(ModeOpenT2)（= M1ShouldStart + 刻度 1 + 技能未横置）：
        /// 行存在 ⇒ 本方法必可执行；执行后过 M1EndStateOk 端态校验，成功才计入 M1SuccessSeq。
        /// 失败语义：献之前中止 = Aborted（LastBroken=false，局面可安全交还）；献之后失败 = Broken。</summary>
        public static bool ExecuteM1Perfect(GameCore core, Player me)
        {
            LastFail = null;
            LastBroken = false;
            if (!CanStart(core, me, ModeOpenT2))
                return Fail("m1:not-ready"); // 行/时机不符：零状态改动
            bool ok = ReferenceEquals(core.Player1, me)
                ? ExecuteM1FirstPlayer(core, me)
                : ExecuteM1SecondPlayer(core, me);
            if (!ok) return false;
            if (!M1EndStateOk(core, me))
            {
                EndStateFails++;
                Console.WriteLine("[opt-endstate] mode=1 mismatch（M1 返回成功但端态不成立）");
                return Fail("m1:endstate");
            }
            // 模型侧的献是 option 代跑的（不经过 loop.AfterActionApplied），这里补记引导口径需要的回合号。
            GreenPlan.SacrificeCastTurn = core.TurnEngine.TurnNumber;
            M1SuccessSeq++;
            // 2026-12-07 用户口径：M2 可开的前置 = 本局 M1 已完成（M2 的 CanStart/label 都读它）。
            GreenPlan.MarkM1Completed(core, me);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                Console.WriteLine($"[m1] ok p{(ReferenceEquals(core.Player1, me) ? 1 : 2)}"
                    + $" t={GreenPlan.TurnScale(core, me)} pool={GreenPlan.TotalLands(core, me)}"
                    + $" gy={GreenPlan.GyCount(core, me)}");
            return true;
        }

        /// <summary>M1 端态（2026-12-05）：先手 T1 段=精灵站场 + 献发生（墓地 ≥1）；
        /// 后手 T2 段=献发生 + 沃土已结算（沃土进墓）。「献发生」用墓地 ≥1 判——新局绿侧
        /// T1/T2 第一动作之前墓地恒空，牺牲是唯一的入墓来源（沃土进墓则额外要求）。</summary>
        public static bool M1EndStateOk(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || me == null) return false;
            if (GreenPlan.TurnScale(core, me) != 1) return false;
            if (GreenPlan.GyCount(core, me) < 1) return false;
            // 2026-12-08 用户口径：M1 端态只要求 M2 的 key（归根）仍在手；非 key 地不作要求——
            // 剩余牌本来就能当铺地，M2 的预铺由 M2 自己抽牌 + 剩余非 key 解决。
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) < 1) return false;
            if (ReferenceEquals(core.Player1, me))
                return GreenPlan.SpiritsOnField(core, me) >= 1; // 献 1 只后仍有一只站场（脚本 T1 收尾）
            return GreenPlan.GraveCopies(core, me, GreenPlan.NameBloom) >= 1; // 沃土已打出
        }

        /// <summary>先手 T1：落 1 地 → 精灵 → 献 1 → 精灵#2（沃土留手）。
        /// 献前守恒闸：献 1 张（+1 彩）后第 2 只精灵（1 费）必须付得起；付不起就在献之前中止。</summary>
        private static bool ExecuteM1FirstPlayer(GameCore core, Player me)
        {
            // 2026-12-07 修：retain 是**可烧预算**（不是保留数）——M1 必须留下本段要打的
            // 2 精灵 + 1 沃土，预算 = 手牌册数 − 保留数；旧调用把 BloomRetain（保留口径）当预算，
            // 手里只有 1 张沃土时会把唯一的沃土烧成地 → `M1P2:guard:bloom`。
            LayLandsTo(core, me, 1, Retain(
                (GreenPlan.NameBloom, M1BurnBudget(core, me, GreenPlan.NameBloom, 1)),
                (GreenPlan.NameSpirit, M1BurnBudget(core, me, GreenPlan.NameSpirit, 2)),
                (GreenPlan.NameReturn, M1BurnBudget(core, me, GreenPlan.NameReturn, 1)),
                (GreenPlan.NamePanther, M1BurnBudget(core, me, GreenPlan.NamePanther, 1))), keep: M1KeepSet(core, me));
            if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "M1P1:spirit1")) return Fail("M1P1:spirit1");
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameSpirit, 1,
                    sacCands: M1SacrificeCandidates(core, me))) return Fail("M1P1:guard:spirit2");
            if (!SacrificeM1(core, me, 1)) return Fail("M1P1:sac");
            // 入口 key 保证第 2 只精灵在手（StartupKeyReady=2 精灵）；不写“有才打”，否则半段也算成功。
            if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "M1P1:spirit2")) return Fail("M1P1:spirit2");
            return true;
        }

        /// <summary>后手 T2：落 2 地 → 精灵×2 → 献 2 → 沃土（6−4=2，2 彩付）。
        /// 献前守恒闸：献 2 张（+2 彩）后沃土必须付得起。两只精灵此刻已经打出，它们的折扣已经
        /// 落在沃土的指示物层里（GetCardCost 会套）——所以 `spiritDiscount` 必须 false，
        /// 否则会把「段内还要再打精灵」的 −2 重复算一次、闸恒假。已花的 2 费也已在
        /// `GetRemainingElementTotal` 里，不能再传 debit。</summary>
        private static bool ExecuteM1SecondPlayer(GameCore core, Player me)
        {
            // 同 M1P1：retain 是可烧预算，留 2 精灵 + 1 沃土（2026-12-07 修 guard:bloom）。
            LayLandsTo(core, me, 2, Retain(
                (GreenPlan.NameBloom, M1BurnBudget(core, me, GreenPlan.NameBloom, 1)),
                (GreenPlan.NameSpirit, M1BurnBudget(core, me, GreenPlan.NameSpirit, 2)),
                (GreenPlan.NameReturn, M1BurnBudget(core, me, GreenPlan.NameReturn, 1)),
                (GreenPlan.NamePanther, M1BurnBudget(core, me, GreenPlan.NamePanther, 1))), keep: M1KeepSet(core, me));
            if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "M1P2:spirit1")) return Fail("M1P2:spirit1");
            if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "M1P2:spirit2")) return Fail("M1P2:spirit2");
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameBloom, 2,
                    sacCands: M1SacrificeCandidates(core, me)))
                return Fail("M1P2:guard:bloom");
            // 2026-12-05 修复（E20 缺陷 2 的落地口）：旧补丁只改守恒闸、把 Sacrifice 整行弄丢，
            // 后手 T2 变成「献 0 张直接打沃土」——2 彩不存在，沃土必然 notfound。这里恢复真献。
            if (!SacrificeM1(core, me, 2)) return Fail("M1P2:sac");
            if (!Cast(core, me, GreenPlan.NameBloom, null, "M1P2:bloom")) return Fail("M1P2:bloom");
            // 2026-12-08 补漏（用户口径「漏了 key 牌操作步骤」）：沃土入场 +2 地牌上限、并从牌库拉 2 张进池——
            // 脚本 T2 在沃土之后**继续把地铺到新上限**（`ShouldLand` 每回合铺满），T4 起手池才到 6，
            // 沃土#2 的 6 费才付得出。旧实现停在「落 2 地」，T4 只剩池 4、手 4 张全 key → M2 恒
            // `lay-short(need=2,can=0)`（2k 探针 22 条首条里 10 条）。这里补铺到上限，5 张 key 按实例保护。
            LayLandsTo(core, me, core.ElementPool.GetLandCap(me), keep: M1KeepSet(core, me));
            return true;
        }

        /// <summary>OpenT4（脚本 turn==3 分支）：后手 T4 形=铺到 6→沃土#2→全献→归根→铺到 7→沃土#3；
        /// 先手 T3 形=沃土#2→精灵(−2 给归根)→全献→归根→铺到 5→精灵×2(−4 给沃土#3)→沃土#3。
        /// 全献前守恒闸：归根折后价必须付得起（R1）。</summary>
        private static bool ApplyOpenT4(GameCore core, Player me)
        {
            if (ReferenceEquals(core.Player1, me))
            {
                // 2026-12-05（M2）：T3 起手是池 1（T1 末 1 地），脚本线先铺 2 地到 3 再打沃土#2。
                // M2 结束要留 T5 的 key：1 沃土（第三册）+ 1 归根（第二册）+ 2 小精灵。
                // 所以铺地段必须按「本段还要打的 + 下回合要留的」保留，不能只保本段。
                LayLandsTo(core, me, 3, M2FirstLayRetain(core, me, true), GreenBill(6), keep: GreenPlan.BuildKeepSet(core, me), allowLastKeyBurn: true);
                if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom1")) return Fail("T4P1:bloom1");
                // 2026-12-09（对照脚本固定线 T3 step1 `Find(NameSpirit)`——小精灵**付得出才打，付不出跳过**）：
                // 旧实现「精灵在手但付不出」直接整段 Fail。p2 冒烟 49 次 M2 尝试里 7 次死在这里，全部发生在
                // 沃土#2 已打出之后（局面停在半截），随后的 4 次 `skill-tapped` 闸拒绝也是它的余波（宏失败后
                // 模型自己按了牺牲）。现在付不出就跳过精灵、照常走 献 → 归根；献前守恒闸按「精灵是否真打出来」
                // 决定给不给归根算 −2。跳过时清掉内层失败码并记 `spirit-skipped`，后面的失败照常报自己的码。
                bool t3SpiritCast = false;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0)
                {
                    string t3DiscTo = GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) > 0
                        ? GreenPlan.NameReturn : GreenPlan.NameBloom;
                    t3SpiritCast = Cast(core, me, GreenPlan.NameSpirit, t3DiscTo, "T4P1:spirit"); // false = 付不出/被拒 → 跳过（脚本同口径）
                    if (!t3SpiritCast)
                    {
                        // 留痕（TIDE_DEBUG_OPT=1）：跳过是修复后的新路径，要能在日志里看到它被走到过及原因。
                        if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                            Console.WriteLine($"[m2-skip] T4P1:spirit {LastFail} {LastFailDetail} -> skipped");
                        LastFail = null; LastFailDetail = "spirit-skipped";
                    }
                }
                if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: t3SpiritCast)) return Fail("T4P1:guard:return");
                if (!Sacrifice(core, me, -1)) return Fail("T4P1:sac");
                if (!Cast(core, me, GreenPlan.NameReturn, null, "T4P1:return")) return Fail("T4P1:return");
                // 2026-12-05（§10.2 同步）：T3 尾段**不再打 2 只回收精灵**——沃土#3 用 5 地 + 1 彩全价付，
                // 精灵留手给 T5。旧实现无条件打 2 精灵（−4），把 T5 的 −2 载体/余牌烧光。
                // 回退分支（手里没有第 3 只精灵 / 全价付不出）才打 2 精灵换 −4。
                LayLandsTo(core, me, 5, Retain((GreenPlan.NameBloom, M1BurnBudget(core, me, GreenPlan.NameBloom, 1)),
                    (GreenPlan.NameReturn, M1BurnBudget(core, me, GreenPlan.NameReturn, 1)),
                    (GreenPlan.NameSpirit, M1BurnBudget(core, me, GreenPlan.NameSpirit, 2))), GreenBill(6), keep: GreenPlan.BuildKeepSet(core, me));
                if (HasCastableBloom(core, me))
                {
                    if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom3")) return Fail("T4P1:bloom3");
                    return true; // 精灵留手（T5 的 −2 载体/余牌）
                }
                for (int i = 0; i < 2; i++)
                {
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 0) break;
                    if (!Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameBloom, "T4P1:spirit" + i)) break;
                }
                if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P1:bloom3")) return Fail("T4P1:bloom3");
                return true;
            }
            // 后手 T4：留 T6 的 1 归根 + 2 精灵；本段打沃土#2/#3。回铺 8 → 沃土#3 = 10 地。
            LayLandsTo(core, me, 6, M2FirstLayRetain(core, me, false), GreenBill(6), keep: GreenPlan.BuildKeepSet(core, me), allowLastKeyBurn: true);
            if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P2:bloom2")) return Fail("T4P2:bloom2");
            if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: true)) return Fail("T4P2:guard:return");
            if (!Sacrifice(core, me, -1)) return Fail("T4P2:sac");
            if (!Cast(core, me, GreenPlan.NameReturn, null, "T4P2:return")) return Fail("T4P2:return");
            // 2026-12-05（P2 T4）：回铺 **8** 地再沃土#3（+2 = 10 地）。旧值 7 是
            // §9「后手 T4 收尾 7/9 → 8/10」改前的残留：option 只交到 9 地，T6 起手少 1 池/1 费，
            // 10 地 + 4 彩的 14 < 15 直接变成 9 地 + 4 彩，P2 段 0/30 的成因之一。
            LayLandsTo(core, me, 8, Retain((GreenPlan.NameBloom, M1BurnBudget(core, me, GreenPlan.NameBloom, 1)),
                (GreenPlan.NameReturn, M1BurnBudget(core, me, GreenPlan.NameReturn, 1)),
                (GreenPlan.NameSpirit, M1BurnBudget(core, me, GreenPlan.NameSpirit, 2))), GreenBill(6), keep: GreenPlan.BuildKeepSet(core, me));
            if (!Cast(core, me, GreenPlan.NameBloom, null, "T4P2:bloom3")) return Fail("T4P2:bloom3");
            return true;
        }

        /// <summary>保留 min(想要, 手里实际)；LayLandsTo 的 retain 计数会被逐张扣减。</summary>
        private static int Keep(GameCore core, Player me, string name, int want)
            => Math.Min(want, GreenPlan.HandCopies(core, me, name));

        /// <summary>手里有没有当前付得起的沃土（T3 主分支：全价付沃土#3，不打精灵）。</summary>
        private static bool HasCastableBloom(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameBloom
                    && GameActions.CanAffordCast(core, me, c, 0)) return true;
            return false;
        }

        /// <summary>Payoff（2026-12-02 v16 拆两段式，用户拍板「Payoff 拆两段式」）：Setup（资源转换）+
        /// Cast（兑现点）两个入口——Setup 只做「沃土→(后手精灵×2)→献→(精灵减费载体)→归根」，
        /// Cast 只做「重铺到 11→阿格洛斯（付得起先出；付不出精灵 −2 再出）」。整段模式（LAE mode3）
        /// = 顺序调用两者；实验钩子（A 方案两段式）在 Setup 成功后交回权重重观测，
        /// 兑现点逐拍重试 CastPayoff 直到可付或回合结束（docs/GreenOption执行器修复计划_2026-12.md（已删 2026-12-07） §6.5 方向②）。</summary>
        private static bool ApplyPayoff(GameCore core, Player me)
            => ApplyPayoffSetup(core, me) && ApplyPayoffCast(core, me);

        /// <summary>Payoff·Setup 段（资源转换，不可逆起点=牺牲）。</summary>
        public static bool SetupPayoff(GameCore core, Player me)
        {
            LastFail = null; LastBroken = false; LastLayStop = null; LastNoPickDetail = null; LastFailDetail = null;
            return ApplyPayoffSetup(core, me);
        }

        /// <summary>Payoff·Setup 的「归根前」变体（G2-b 2026-12-03）：沃土→(后手精灵×2)→献→
        /// 精灵减费载体，做完即返回，**不打归根**——把 归根→重铺→阿格洛斯 整段交还模型。
        /// 前缀重放在 payoff 前置态调用本方法后交棒，模型拿到的局面就是「归根在手、彩已献出、
        /// 差 归根+阿格洛斯 两步」；与模式 0（整段 Payoff 由执行器代打）形成 G2-a/G2-b 两档。
        /// 失败语义同 SetupPayoff（LastFail 可读）；调用方计数并仍交棒，不在此吞掉局面差异。</summary>
        public static bool SetupPayoffBeforeReturn(GameCore core, Player me)
        {
            LastFail = null; LastBroken = false; LastLayStop = null; LastNoPickDetail = null; LastFailDetail = null;
            return ApplyPayoffSetup(core, me, stopBeforeReturn: true);
        }

        /// <summary>Payoff·Cast 段（兑现点，Setup 成功后调用；每拍可重试）。</summary>
        public static bool CastPayoff(GameCore core, Player me)
        {
            LastFail = null; LastFailDetail = null;
            bool ok = ApplyPayoffCast(core, me);
            if (ok) VerifyEndState(core, me, ModePayoff); // G0 门③（两段式同样验）
            return ok;
        }

        /// <summary>Payoff·Setup 段（资源转换，不可逆起点=牺牲）。
        /// 2026-12-07 修（缺陷清单 §2.1）：旧实现「沃土尽力打、失败继续」+ **全献**（`SacrificeCap`
        /// 在刻度 3/5 返回 -1），沃土没打出来/把池地献光后，尾段 11 地 + 阿格洛斯账单（实测
        /// `bill[Gray=10,Red=2]`）结构上不可能 → 每次都是献后 `:broken`（12-06 冒烟 3/12、11 broken）。
        /// 现在两处收严：
        /// ① 沃土在手就是**必成项**（付不出在献之前中止，Aborted 而非 Broken）；
        /// ② 献之前跑「全链路预估」（`PlanPayoffSacrifice`）——按「献 s 张之后的池地/万能彩/可铺手牌」
        ///    预估尾段账单能不能覆盖；先试老行为全献、不行再退到更少的献张数，没有可行 s 就不出行。</summary>
        private static bool ApplyPayoffSetup(GameCore core, Player me, bool stopBeforeReturn = false)
        {
            bool first = ReferenceEquals(core.Player1, me);
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0)
            {
                // 2026-12-07：沃土是必成项（旧「尽力」会带着「没沃土」的盘面去献 → 尾段必 broken）
                if (!Cast(core, me, GreenPlan.NameBloom, null, "Payoff:bloom"))
                    return Fail("Payoff:bloom");
            }
            if (!first)
            {
                for (int i = 0; i < 2; i++)
                {
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) <= 0) break;
                    var disc = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                        ? GreenPlan.NameBloom : GreenPlan.NameReturn;
                    if (!Cast(core, me, GreenPlan.NameSpirit, disc, "Payoff:spirit" + i)) break;
                }
            }
            // 献前全链路闸：先试老行为全献，不行再退到更少的献张数
            int sac = PlanPayoffSacrifice(core, me);
            if (sac < 0) return Fail("Payoff:gate:tail");
            if (sac > 0 && !Sacrifice(core, me, sac)) return Fail("Payoff:sac"); // s=0：不需要献（Sacrifice(0) 会判 sac:empty）
            if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0)
                Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NameReturn, "Payoff:spirit-pre"); // 尽力：付不出不影响
            if (stopBeforeReturn) return true; // G2-b：停在归根前，归根/重铺/阿格洛斯 归模型
            if (!Cast(core, me, GreenPlan.NameReturn, null, "Payoff:return")) return Fail("Payoff:return");
            return true;
        }

        /// <summary>献前全链路闸（2026-12-07，缺陷清单 §2.1）：mode3 的 Setup 在**献之前**按
        /// 「献 s 张之后」的预估盘面检查「归根 + 尾段（11 地/阿格洛斯彩色账单）」是否还付得出。
        /// 返回可行的献张数；-1 = 任何 s 都不可行（调用方在献前中止 = Aborted，不是 Broken）。
        ///
        /// 扫描顺序 = **从大到小**（先试老行为「全献」）：`SacrificeCap` 在刻度 3/5 返回 -1（全献），
        /// 旧线能成功的局正是「战场上有生物可献 → 万能彩多、池地不被吃掉」。先试全献可以原样保留
        /// 这些成功局；全献不成立时才退到更少的献张数（少献 = 多留池地、少拿彩）。
        ///
        /// 预估口径（保守偏严，宁可不出行）：
        /// · 池地：`TotalLands − 前 s 张候选里的池地`（`OrderSacrifice` 把战场段排前面，池段在后）；
        /// · 万能彩：`现有 Any + min(s, 地牌上限 − 现有 Any)`（与 `AffordableAfterSacrifice` 同钳）；
        /// · 可铺手牌：`CanPlaceAsLand` ∧ 非折扣卡 ∧ 非终端的阿格洛斯（留手）；
        /// · 总点：`最终地数 + 万能彩 ≥ 账单总点`；红/蓝/绿逐色：现存未横置本色 + 可铺牌能锁的色 + 彩；
        /// · 归根：再走一次 `AffordableAfterSacrifice(归 根, s)`（含精灵 −2 折扣）。
        ///
        /// **2026-12-10 M3 单步教师（GreenStepTeacher.TryNextM3）：internal——只读复用，不改口径。**
        /// 教师在「献」这一步照本办法预估；已知它的「可铺手牌」只数**当前手牌**，不数献掉后会被归根
        /// 捞回来的牌（保守偏严）——教师侧另有一套按教师自己的后续序（全献 → 归根 → 回铺 → 精灵 →
        /// 阿格洛斯）的预估（GreenStepTeacher.M3SacFeasible），两者在对拍脚本里并排留痕
        /// （`[m3-teach]` 行的 gate= / proj=），哪一套放行以实测端态为准，本办法自身不动
        /// （它是 mode 3 行的入口闸，动它会改游戏内动作空间）。</summary>
        internal static int PlanPayoffSacrifice(GameCore core, Player me)
        {
            var cands = OrderedSacrificeCandidates(core, me);
            if (cands.Count == 0) return -1;
            var bill = PantherBill(core, me);
            if (bill == null) return -1;
            int maxSac = GreenPlan.SacrificeCap(core, me);
            if (maxSac < 0 || maxSac > cands.Count) maxSac = cands.Count;

            int cap = core.ElementPool.GetLandCap(me);
            int wild0 = WildcardWallet(core, me);
            int pool0 = GreenPlan.TotalLands(core, me);
            var pooled = core.ElementPool.GetPooledCards(me);
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();

            var placeable = new List<Card>();
            foreach (var c in hand)
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (GreenPlan.NameOf(c) == GreenPlan.NamePanther) continue; // 终端留手
                placeable.Add(c);
            }
            int total = bill.Values.Sum();

            for (int s = maxSac; s >= 0; s--)
            {
                int sacLands = 0;
                var sacColor = new Dictionary<ManaType, int>();
                for (int i = 0; i < s; i++)
                {
                    var c = cands[i] as Card;
                    var pc = pooled.FirstOrDefault(p => p != null && ReferenceEquals(p.SourceCard, c));
                    if (pc == null) continue;
                    sacLands++;
                    if (!pc.IsTapped)
                        sacColor[pc.LockedColor] = (sacColor.TryGetValue(pc.LockedColor, out var v) ? v : 0) + 1;
                }
                int poolAfter = pool0 - sacLands;
                int wildAfter = wild0 + Math.Min(s, Math.Max(0, cap - wild0));
                int growMax = Math.Max(0, cap - poolAfter);
                int finalLands = poolAfter + Math.Min(placeable.Count, growMax);
                if (finalLands + wildAfter < total) continue;
                bool ok = true;
                foreach (var kv in bill)
                {
                    if (kv.Key == ManaType.Gray) continue;
                    int have = UntappedColorCount(core, me, kv.Key)
                               - (sacColor.TryGetValue(kv.Key, out var sv) ? sv : 0);
                    int cover = 0;
                    foreach (var c in placeable)
                        if (ElementPoolSystem.GetLandColorChoices(c).Contains(kv.Key)) cover++;
                    if (have + Math.Min(cover, growMax) + wildAfter < kv.Value) { ok = false; break; }
                }
                if (!ok) continue;
                if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, s, spiritDiscount: true)) continue;
                return s;
            }
            // 诊断（TIDE_DEBUG_OPT 的 [opt] 行 detail）：闸判死时给出预估盘面，便于定位
            LastFailDetail = $"gate pool={pool0} cap={cap} wild={wild0} placeable={placeable.Count}"
                + $" cands={cands.Count} maxSac={maxSac} bill={BillText(core, me, bill)}";
            return -1;
        }

        private static bool ApplyPayoffCast(GameCore core, Player me)
        {
            bool first = ReferenceEquals(core.Player1, me);
            // 保留集（2026-12-02 v19 修正，脚本口径）：先手 T5 精灵**全部可铺**（脚本 §10「先手 T5
            // 的精灵必须可铺」，retain 精灵会卡死供给）；后手 T6 保 2 精灵（站场/减费材料）。
            // 阿格洛斯保留 1 张（终端）。
            var retain = first
                ? Retain((GreenPlan.NamePanther, 1))
                : Retain((GreenPlan.NamePanther, 1), (GreenPlan.NameSpirit, 2));
            // 渐进资源循环（2026-12-02 v19，脚本 §5「沃土当抽牌/抬 cap」口径）：重铺→阿格洛斯？
            // 差费→打沃土（cap+2、牌库拉 2 张入池）→精灵 −2 给阿格洛斯→重铺→重试；
            // 无进展（沃土/精灵都打不出）或护栏 6 轮即止。
            int guard = 0;
            while (true)
            {
                // 2026-12-05 尾段修复：铺地按阿格洛斯的**彩色账单**配（灰10/红2/绿3），
                // 不再「前 3 块绿 + 其余主色」——旧法 11 地常是 8~9 块绿，灰/红不够，Panther 付不出
                // （50k 实测 761 次 Payoff:panther:notfound，全部 lay=reached）。
                var bill = PantherBill(core, me);
                LayLandsTo(core, me, GreenPlan.LandTarget, retain, bill, keep: GreenPlan.BuildKeepSet(core, me));
                if (Cast(core, me, GreenPlan.NamePanther, null, "Payoff:panther")) return true;
                bool progressed = false;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) > 0
                    && Cast(core, me, GreenPlan.NameBloom, null, "Payoff:gap-bloom")) progressed = true;
                if (GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0
                    && Cast(core, me, GreenPlan.NameSpirit, GreenPlan.NamePanther, "Payoff:gap-spirit")) progressed = true;
                if (!progressed || ++guard > 6)
                {
                    // 诊断（覆盖内层 gap 图元留下的账单）：尾段失败时看得到「账单 vs 池色」。
                    if (bill != null) LastFailDetail = "tail " + BillText(core, me, bill);
                    return Fail("Payoff:panther");
                }
            }
        }

        // ===================================================== 图元 =====

        /// <summary>图元·按名打手牌（2026-12-02 直构版）：按名+CanAffordCast 取第一张 →
        /// 直构 PlayCard 动作走 LegalActionEnumerator.Apply（引擎终审，无枚举行依赖）→ DrainStack。
        /// discountTo=小精灵减费落点名（仅小精灵带；目标卡在手才预选，同名取手牌里第一册——可叠层，
        /// 两只精灵的 −4 落同一张沃土；落点由方法内的调用方级钩子钉死，每只恰好 +2 层）。</summary>
        private static bool Cast(GameCore core, Player me, string name, string discountTo, string where)
        {
            // 同名多册取「折扣层最多」的那册（2026-12-02 v11 教训：折扣计数是按卡实例的——
            // 取错册 = 折扣白烧、6 费沃土付不出）
            Card target = null;
            int bestLayers = -1;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                if (!GameActions.CanAffordCast(core, me, c, 0)) continue;
                int layers = c.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (layers > bestLayers) { bestLayers = layers; target = c; }
            }
            if (target == null)
            {
                // 失败码按成因拆两档（2026-12-09 用户定案「应该拆」）：`:no-card` = 手里没有这张
                // （被前段铺地/献掉），`:unaffordable` = 手里有但每册 CanAffordCast 都不过。旧码
                // `:notfound` 把两者混在一起，读日志时分不清「被烧掉了」还是「费不够」——已废弃
                // （旧日志/旧文档里的 `*:notfound` 读数按当时口径理解）。只改诊断字符串，不改返回值/局面。
                Card any = null;
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    if (c != null && GreenPlan.NameOf(c) == name) { any = c; break; }
                if (any == null) { LastFailDetail = "no-card"; return Fail(where + ":no-card"); }
                // 诊断（2026-12-02）：逐色账单 vs 钱包/地牌构成——定位付不出的颜色缺口
                var cost = GameActions.GetCardCost(any, 0);
                if (cost != null)
                {
                    var bill = ElementPaymentValidator.NormalizeBill(cost);
                    var wal = core.ElementPool.GetPool(me).TempElements;
                    var untapped = new Dictionary<ManaType, int>();
                    foreach (var pc in core.ElementPool.GetPooledCards(me))
                        if (pc != null && !pc.IsTapped)
                            untapped[pc.LockedColor] = untapped.TryGetValue(pc.LockedColor, out var v) ? v + 1 : 1;
                    LastFailDetail = "bill[" + string.Join(",", bill.Select(kv => kv.Key + "=" + kv.Value))
                        + "] wallet[" + string.Join(",", wal.Where(kv => kv.Value > 0).Select(kv => kv.Key + "=" + kv.Value))
                        + "] lands[" + string.Join(",", untapped.Select(kv => kv.Key + "=" + kv.Value)) + "]";
                }
                return Fail(where + ":unaffordable");
            }
            List<Entity> targets = null;
            if (discountTo != null)
            {
                // 小精灵「专一：为一手牌 +2 层」可叠层（脚本 T2/T3 实测：两层的 −4 落同一张沃土）——
                // 不做 AlreadyDiscounted 跳过（v10 实测：跳过会让第二层丢失、沃土#3 6 费付不出）
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                {
                    if (c == null || GreenPlan.NameOf(c) != discountTo) continue;
                    targets = new List<Entity> { c };
                    break;
                }
            }
            var action = new TideAction
            {
                Type = TideActionType.PlayCard,
                Card = target,
                ModeIndex = 0,
                Targets = targets,
                SourceIndex = -1,
                TargetIndex = -1,
            };
            int beforeLayers = 0;
            Card discountCard = null;
            if (discountTo != null && targets != null && targets.Count > 0)
            {
                discountCard = targets[0] as Card;
                if (discountCard != null)
                    beforeLayers = discountCard.GetCounterCount(CounterRules.CostDownGreenCounter);
            }
            CastDepth++;
            // 落点钉死（2026-12-09 修「双减费」，用户定案直接修）：小精灵「专一：为一手牌 +2 层」是登场触发
            // 原子（FXGREEN09 的 branch.then），在下面一次性 DrainStack 里经 TargetSelectionService 自动路径选目标
            //——预选的 Targets 带不进那个目标窗。旧实现不接管这个自动选目标：落点跟 AiOrder（训练模型座 =
            // 对手策略闭包 ≈ 手牌原序）走、落到别的手牌上，指定卡没涨层再由本方法补 2 层 → 一只小精灵实际发出
            // 4 层（2 层落点不固定 + 2 层补在指定卡）。100k 训练留痕实证：先手 M1 641 局里 124 局那 2 层落在
            // 手里的另一只小精灵上（1 费 → 0 费），模型 T1 把它打出去、再带 2 层到沃土 → 0 费沃土（固定路线里
            // 不该存在的 0 费）。现在 Cast 的同步段内装调用方级排序钩子（ExplicitAutoOrder，最优先咨询）：
            // 该原子的候选序把指定卡排第一 → 引擎自选 = 指定卡，每只小精灵恰好 +2 层、没有多余落点。
            // 脚本座的固定线（GreenRampStrategy.FixedLines）同样走这里——它的 AiOrder 本来就按同一落点规则排，
            // 只有两者不一致的个别分支（如归根已打、手里同时有阿格洛斯与沃土）从「4 层」变成「指定卡 2 层」。
            Card pinned = discountCard;
            var savedOrder = TargetSelectionService.ExplicitAutoOrder;
            if (pinned != null)
                TargetSelectionService.ExplicitAutoOrder = req =>
                {
                    if (req == null || req.PromptAtom != AtomicEffectType.AddCostDownGreen || req.Candidates == null)
                        return null;
                    Entity hit = null;
                    foreach (var e in req.Candidates)
                        if (e != null && (ReferenceEquals(e, pinned) || e.Equals(pinned))) { hit = e; break; }
                    if (hit == null) return null; // 指定卡不在这次请求的候选里：不接管
                    var ordered = new List<Entity> { hit };
                    foreach (var e in req.Candidates)
                        if (!ReferenceEquals(e, hit)) ordered.Add(e);
                    return ordered;
                };
            try
            {
                if (!LegalActionEnumerator.Apply(core, me, action)) return Fail(where + ":cast");
                if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            }
            finally
            {
                CastDepth--;
                TargetSelectionService.ExplicitAutoOrder = savedOrder;
            }
            if (discountCard != null)
            {
                int afterLayers = discountCard.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (afterLayers <= beforeLayers)
                {
                    // 兜底：指定卡没涨层 = 引擎的加层原子没在这张卡上生效。仍补 2 层，保段内后续的守恒闸/打牌
                    // 不因缺这 2 层断在半截（献之后失败 = Broken）；留痕 [cast-disc-miss] 供对账（带 alive 读数）。
                    // 历史：2026-12-09 修复后 240 局实测 27 次，全部是尾段 `Payoff:gap-spirit` 指定归根回收回来的阿格洛斯——
                    // 回收卡带着死亡/牺牲时留下的 IsAlive=false，加层原子（StatCounterAtomHandlerBase）跳过它。
                    // 根因已于同日修在引擎（Zones.cs 进手牌复位 IsAlive），这一步现在只是保险：正常应为 0 次，
                    // [cast-disc-miss] 再出现即说明引擎加层又丢了层，要对账而不是靠它续命。
                    discountCard.AddCounters(CounterRules.CostDownGreenCounter, 2, target);
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                        Console.WriteLine($"[cast-disc-miss] {where} card={discountTo} layers {beforeLayers}->{afterLayers}"
                            + $" alive={(pinned != null && pinned.IsAlive ? 1 : 0)} -> 补 2 层");
                }
            }
            return true;
        }

        /// <summary>守恒闸（R1）：预演「按 cap 献完后」可用费是否 ≥ cardName 折后价——
        /// 不满足返回 false（调用方在**献之前**中止，LastBroken=false）。彩按每献 1 张 +1 估。
        /// 2026-12-07 P2 单步教师：internal——GreenStepTeacher 的献前守恒闸同源复用
        ///（闸不过=执行器会中止的步，教师同样不教）。
        ///
        /// 折后价口径（2026-12-05 修正）：`GameActions.GetCardCost` **已经**逐层套了
        /// 「费用降低（绿）」（CounterRules：每层绿费 −1，见 GameActions.Costs L101-108），
        /// 旧式再减 `2×层数` 是**重复折扣** → 闸系统性乐观（T4P1:bloom1:notfound / M1P2:bloom:notfound
        /// 的直接成因）。现在 need 直接用 GetCardCost.Total；同名多册取**最低实付**（与 Cast 取
        /// 折扣层最多那册同口径，避免「闸按 A 册算、Cast 打 B 册」）。spiritDiscount=段内**还要再打**
        /// 一只精灵时 −2（只用于入口预判；已打过精灵的段后闸必须传 false）。</summary>
        internal static bool AffordableAfterSacrifice(GameCore core, Player me, string cardName, int cap,
            bool spiritDiscount = false, int debit = 0, int extraMana = 0,
            List<Entity> sacCands = null)
        {
            Card card = null;
            int need = int.MaxValue;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != cardName) continue;
                var cc = GameActions.GetCardCost(c, 0);
                int total = (int)Math.Round(cc?.Total ?? 0f); // 已含绿费指示物折扣，不再二次扣
                if (total < need) { need = total; card = c; }
            }
            if (card == null) return false; // 没有这张牌：守恒闸不过；后续图元 Cast 会以 `:no-card` 报错（2026-12-09 起 notfound 已拆码）
            if (spiritDiscount && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0) need = Math.Max(0, need - 2);
            // 2026-12-07：M1 献 1/2 只献场上刚放下去的生物 → 由调用方传入 M1SacrificeCandidates；
            // 默认（M2/全献）仍用宽表。守卫的「献掉未横置地」与彩到账必须与实际献祭集合同源。
            var cands = sacCands ?? OrderedSacrificeCandidates(core, me);
            int sacCount = cands.Count;
            if (cap >= 0 && sacCount > cap) sacCount = cap;
            // 2026-12-02 修正（复核 200 局 24 次 T4P1:guard:return）：旧式用 GetTotalAvailableMana
            // （**只算临时钱包**，实测 mana=1 而 pay=4）→ 系统性低估未横置地，把本可完成的段判死。
            // 改为 GetRemainingElementTotal（钱包 + 未横置地，与出牌支付同口径），再扣掉「被献的未横置地」
            // （献掉即失去其可横置 1 点），每献 1 张 +1 彩。
            int untappedSacrificed = 0;
            var pooled = core.ElementPool.GetPooledCards(me);
            for (int i = 0; i < sacCount && i < cands.Count; i++)
            {
                var pc = pooled.FirstOrDefault(p => p != null && ReferenceEquals(p.SourceCard, cands[i]));
                if (pc != null && !pc.IsTapped) untappedSacrificed++;
            }
            // 2026-12-05：牺牲产出落临时钱包（2026-12-23 D1 起为临时灰，原为 Any 万能彩），持有钳 = 地牌上限（CreditTempWallet 单源）——
            // 一次献 6 张但 cap=5 时只到账 5（实测 T4P1 全献后 wallet[Any=5]，归根 6 差 1 → 献后 broken）。
            // 这里按钳预扣：credit = min(献张数, cap − 现有 Any)。
            int wildCap = Math.Max(0, core.ElementPool.GetLandCap(me) - WildcardWallet(core, me));
            int credit = Math.Min(sacCount, wildCap);
            int after = core.ElementPool.GetRemainingElementTotal(me) - untappedSacrificed + credit - debit
                + extraMana;
            return after >= Math.Max(0, need);
        }

        /// <summary>入口可完成性（2026-12-02 R6）：把「献前段内开销」（沃土#2/精灵）预扣后再走守恒闸。
        /// 用户口径：**option 行=可执行单元**——闸不过就不该出这一行，也不该让脚本技能先横置。
        /// 旧版入口只查 key/时机，付不出的局照进，献前一刻才 abort（200 局 24 次空进）。</summary>
        /// <summary>最近一次 CanStart 返回 false 的原因（诊断只读：2026-12-08 M2 探针用）。
        /// 2026-12-09 修复：**每次调用先清、每条返回 false 的路径都置值**。旧实现只在部分分支赋值，
        /// 其余分支返回 false 时沿用上一次调用的陈旧字符串——实测 100k 日志里 246 条 `[m2-gate]
        /// why=skill-tapped` 同时显示未横置，拒绝原因分布不可信。返回 true 时恒为 null。</summary>
        public static string LastCanStartWhy;
        public static bool CanStart(GameCore core, Player me, int modeIndex)
        {
            LastCanStartWhy = null; // 2026-12-09：调用即清，杜绝陈旧原因（见字段注释）
            // B 阶段尾段（2026-12-04）：Setup 已由模型完成 → 技能横置是**预期**，不能按 Setup 档的
            // 「技能已用=不接管」拒掉。判据=归根已打掉（不在手、在墓）+ 大哥已回手。
            // 不能用「池地 ≤2」判——模型习惯先手铺几块地再想起来，池一涨尾段行就消失了；
            // ApplyPayoffCast 自己会把地补齐到 11（LayLandsTo），不依赖当前池数。
            if (modeIndex == ModePayoffCast)
            {
                // Setup 完成的**精确**判据：归根从手牌打出过（GreenPlan.ReturnCastPlayer，驱动在
                // CardPlayEvent 置位/新局清零）。不能用「墓地有归根」——牺牲把池内副本送墓也会命中；
                // 也不能用池数/手牌数——模型习惯先铺几块地，池一涨就漏掉尾段。
                if (!ReferenceEquals(GreenPlan.ReturnCastPlayer, me)) { LastCanStartWhy = "return-not-cast"; return false; }
                if (GreenPlan.HandCopies(core, me, GreenPlan.NamePanther) <= 0) { LastCanStartWhy = "panther-not-in-hand"; return false; } // 大哥在手
                if (HasInZone(core, me, Zone.Battlefield, GreenPlan.NamePanther)) { LastCanStartWhy = "panther-on-field"; return false; } // 已落地
                // 2026-12-04 晚修（尾段空转）：ReturnCastPlayer 是**本局**标志（跨回合补铺），模型若
                // 在早期空放了一张归根，尾段行会在之后每个回合挂出来、每次 lay=no-pick 白丢一步
                // （实测 25/25 失败、`wallet[] lands[]` 全空）。要求「当前池 + 可铺地」够得到 11 才出行。
                int pool = GreenPlan.TotalLands(core, me);
                // 2026-12-05：彩色可付预检——11 地铺满 ≠ 付得出。阿格洛斯 15 费是灰10/红2/绿3，
                // 若池色 + 可铺地（+ 万能彩）覆盖不了账单，这一行根本不出（旧版只看张数，
                // 50k 实测 761 次点进去 panther:notfound〔旧码〕、空丢一回合）。
                var bill = PantherBill(core, me);
                if (bill == null) { LastCanStartWhy = "bill-null"; return false; } // 手里没有可读账单的阿格洛斯
                if (!CanCoverBillWithLands(core, me, bill, GreenPlan.LandTarget)) { LastCanStartWhy = "bill-cover"; return false; }
                if (pool >= GreenPlan.LandTarget) return true;
                int cap = core.ElementPool.GetLandCap(me);
                int placeable = 0;
                foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                {
                    if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                    if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) continue;
                    if (GreenPlan.NameOf(c) == GreenPlan.NamePanther
                        && GreenPlan.HandCopies(core, me, GreenPlan.NamePanther) <= 1) continue; // 留终端的最后一张
                    placeable++;
                }
                int reach = pool + Math.Min(placeable, Math.Max(0, cap - pool));
                if (reach >= GreenPlan.LandTarget) return true;
                LastCanStartWhy = $"lay-short(need={GreenPlan.LandTarget},reach={reach},pool={pool},placeable={placeable},cap={cap})";
                return false;
            }
            // 2026-12-02 R7：技能已被本回合用掉（脚本抢先献过）= 段已开始，option 不再接管——
            // 否则执行器的沃土#2/精灵会把脚本献出的彩吃掉，归根当场付不出（49/200 的 return:notfound 成因）。
            var skill = HeroSkillSystem.ResolveSkillCard(core, me);
            if (skill != null && skill.IsTapped()) { LastCanStartWhy = "skill-tapped"; return false; }
            bool first = ReferenceEquals(core.Player1, me);
            switch (modeIndex)
            {
                case ModeOpenT2:
                    // 分步编码 M1（2026-12-05）：入口判据全部下沉 GreenPlan.M1ShouldStart（刻度 1 +
                    // 自己回合 + key 齐 + 本回合未打沃土/未献），与 LAE 的 option 行条件同源。
                    bool m1Ready = GreenPlan.M1ShouldStart(core, me);
                    if (!m1Ready) LastCanStartWhy = "m1-window-or-key"; // 不在 M1 窗口或 key 不齐（判据单源在 GreenPlan）
                    return m1Ready;
                case ModeOpenT4:
                {
                    // 2026-12-07 用户口径：M2 可开的前置 = **M1 已完成**（仅 M1 完成 + M2 key 齐全
                    // 才算可开）。M1 未完成时 M2 行/label 一律 false；闸内答开会被 Apply 的
                    // CanStart 零改动拒绝（`m2:not-ready`）。
                    if (!GreenPlan.M1Completed(core, me)) { LastCanStartWhy = "m1-not-done"; return false; }
                    // 2026-12-05（M2）：本回合已经打过沃土就别再接管——宏的第一步是 Cast(bloom)，
                    // 模型先打沃土再点 option 会得到 T4P1:bloom1:notfound（实测 M2 早段全是这个）。
                    // 不接管不等于惩罚：沃土已打时模型继续按权重走，option 行消失避免白丢一步。
                    if (ReferenceEquals(GreenPlan.BloomCastPlayer, me)
                        && GreenPlan.BloomCastTurn == core.TurnEngine.TurnNumber) { LastCanStartWhy = "bloom-already"; return false; }
                    if (GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) <= 0
                        || GreenPlan.HandCopies(core, me, GreenPlan.NameReturn) <= 0) { LastCanStartWhy = "key-missing"; return false; }
                    // 2026-12-05（M2）：段内先铺地再打沃土#2——把预铺的 2 张地按「+1 费/张」计入
                    // 可付性；否则 T3 起手池 1 时 CanStart 恒 false，4096 闸永远不命中。
                    int startPool = GreenPlan.TotalLands(core, me);
                    int planTarget = first ? 3 : 6;
                    // 2026-12-08：沃土#2 最便宜一册的实付先算（GetCardCost 已套「费用降低（绿）」层，
                    // 旧式再减 2×层数是重复折扣）。**要铺几张地由「付不付得出这一册」决定，不由计划目标决定**：
                    // 先手 T3 的沃土常被两只精灵压到 2 费，池 1 再铺 1 张就够；旧闸按计划目标 3 地要 2 张，
                    // 把手牌只剩 key 的局判成 `lay-short(need=2,can=0)`（2k 探针 34 个 M2 回合里 26 个是这条）。
                    int bestBloomCost = int.MaxValue;
                    foreach (var bc in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    {
                        if (bc == null || GreenPlan.NameOf(bc) != GreenPlan.NameBloom) continue;
                        int cc = (int)Math.Round(GameActions.GetCardCost(bc, 0)?.Total ?? 0f);
                        if (cc < bestBloomCost) bestBloomCost = cc;
                    }
                    // 预铺张数 = min(计划目标, 沃土实付) − 当前池；计划目标（3/6）是上限，不是下限。
                    int preLay = bestBloomCost == int.MaxValue
                        ? 0
                        : Math.Max(0, Math.Min(planTarget, bestBloomCost) - startPool);
                    if (preLay > 0 && core.ElementPool.GetLandCap(me) < startPool + preLay) { LastCanStartWhy = $"land-cap(pool={startPool},pre={preLay},cap={core.ElementPool.GetLandCap(me)})"; return false; }
                    // 2026-12-08：预铺张数按**实际可烧**计（与 ApplyOpenT4 的 PickBurnCard 同口径：可铺地 ∧ 非待发
                    // ∧ 无绿折扣层 ∧ 非最后一张归根/阿格洛斯 ∧ 不在 keep 集 ∧ retain 预算未耗尽）。旧版把 preLay
                    // 全当可铺，gate 放行后 Apply 第一步就 no-pick → 沃土 notfound（63993 日志 166 次执行 164 次死在这里）。
                    if (preLay > 0)
                    {
                        int layable = CountLayableLands(core, me, M2FirstLayRetain(core, me, first), GreenPlan.BuildKeepSet(core, me), allowLastKeyBurn: true);
                        if (layable < preLay) { LastCanStartWhy = $"lay-short(need={preLay},can={layable})"; return false; }
                    }
                    // 2026-12-05（M2）：沃土#2 必须在**预铺之后**付得出——旧 CanStart 只查「献后归根」，
                    // 放进 34/45 次 T4P1:bloom1:notfound（池 3、沃土原价 6）。按最便宜的一册算。
                    int projectedMana = core.ElementPool.GetRemainingElementTotal(me) + preLay;
                    if (bestBloomCost == int.MaxValue || projectedMana < bestBloomCost) { LastCanStartWhy = $"bloom-cost(mana={projectedMana},need={bestBloomCost})"; return false; }
                    // 2026-12-06：M2 入口补**彩色**账单闸——沃土#2 是「6 绿」（或折扣后的绿），
                    // 旧闸只查总费/预铺，颜色不够也出行（50k：171 T4P2:bloom2:notfound +
                    // 102 T4P1:bloom1:notfound，点进去 Aborted 白丢一步）。复用尾段的同一套判据。
                    var bloomBill = MinCostBill(core, me, GreenPlan.NameBloom);
                    if (bloomBill == null) { LastCanStartWhy = "bill-null"; return false; }
                    if (!CanCoverBillWithLands(core, me, bloomBill, startPool + preLay)) { LastCanStartWhy = "bill-color"; return false; }
                    // 献后归根可付性（2026-12-09 重定，随执行器「双减费」修复一起）：按执行器段形的真实顺序预估
                    //（M2ReturnProjection）。旧式 AffordableAfterSacrifice 只数**此刻**已在场的献祭候选、还把被献的
                    // 未横置地当成「失去 1 费」——先手 T3 起手池 1 时估出「献后 1~3 费」，以前全靠双倍减费把归根
                    // 压到 0 费才过得了闸；价格诚实后 240 局里先手 35 个 M1 局有 22 个被 `sac-guard` 判死。
                    bool sacOk = M2ReturnProjection(core, me, first, startPool, bestBloomCost);
                    if (!sacOk) LastCanStartWhy = "sac-guard"; // 献后仍付不出归根（守恒闸）
                    return sacOk;
                }
                case ModePayoff:
                {
                    Card ret = null;
                    foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                        if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameReturn && GameActions.CanAffordCast(core, me, c, 0))
                        { ret = c; break; }
                    if (ret == null) { LastCanStartWhy = "return-not-affordable"; return false; }
                    if (!GreenPlan.HasPantherInPool(core, me) && !GreenPlan.HasPantherInGrave(core, me))
                    { LastCanStartWhy = "panther-not-in-pool-grave"; return false; }
                    int debit = BloomDebit(core, me);
                    if (!first)
                        debit += Math.Min(2, GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit)) * 1;
                    if (!AffordableAfterSacrifice(core, me, GreenPlan.NameReturn,
                        GreenPlan.SacrificeCap(core, me), spiritDiscount: true, debit: debit))
                    { LastCanStartWhy = "sac-guard"; return false; }
                    // 2026-12-07（缺陷清单 §2.1 的「行侧」）：行在 = 能执行——尾段账单覆盖不了的局
                    // 不挂 mode3 行（否则模型点进去也是 `Payoff:gate:tail` 空丢一步）。
                    // 判据与 ApplyPayoffSetup 的献前闸同源（PlanPayoffSacrifice）。
                    int plan = PlanPayoffSacrifice(core, me);
                    if (plan < 0) LastCanStartWhy = "payoff-plan"; // 献前闸判死（明细见 LastFailDetail）
                    return plan >= 0;
                }
                default:
                    LastCanStartWhy = $"mode-unknown({modeIndex})";
                    return false;
            }
        }

        /// <summary>段内沃土#2 的实付费（入口预扣用；无沃土在手=0）。GetCardCost 已含绿费指示物，
        /// 不再二次扣（2026-12-05 与 AffordableAfterSacrifice 同批修）。</summary>
        private static int BloomDebit(GameCore core, Player me)
        {
            Card bloom = null;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameBloom
                    && GameActions.CanAffordCast(core, me, c, 0)) { bloom = c; break; }
            if (bloom == null) return 0;
            int total = (int)Math.Round(GameActions.GetCardCost(bloom, 0)?.Total ?? 0f);
            return Math.Max(0, total);
        }

        /// <summary>最近一次 M2 入口守恒预估的明细（诊断只读；<see cref="CanStart(ModeOpenT4)"/> 每次调用重写，
        /// 供驱动的 `[m2-gate]` / `[m2-run]` 留痕带出）。</summary>
        public static string LastM2Proj;

        /// <summary>M2 入口守恒闸（2026-12-09 重定）：按 <see cref="ApplyOpenT4"/> 的真实段形预估「全献之后付不付得出归根」。
        /// 段形 = 铺到 3（先手）/ 6（后手）→ 沃土#2（地牌上限 +2、从牌库拉 2 张横置进池）→（先手，付得出才打）
        /// 小精灵 −2 给归根 → 全献 → 归根。献祭彩 = 每献 1 张 +1 彩，**与这张地之前横置过没有无关**（实测后手 T4：
        /// 6 块地付了沃土#2 之后全献，钱包到账 8 彩），持有钳 = 地牌上限。
        /// 预估：段前可用费 M0 = 钱包彩 + 未横置地 + 段内能铺的地（上限 = 计划池数 − 当前池，张数取
        /// <see cref="CountLayableLands"/>）；付掉沃土#2 →（先手且剩费 ≥1）付掉小精灵、归根算 −2；
        /// 献彩 = min(献祭时池地数 + 战场生物数, 沃土后的地牌上限)；通过 = 剩余费 + 献彩 ≥ 归根折后价。
        /// 旧式 <see cref="AffordableAfterSacrifice"/> 只数此刻已在场的献祭候选，且把被献的未横置地当成「失去 1 费」
        ///——先手 T3 起手池 1 时估出「献后 1~3 费」，全靠双倍减费把归根压到 0 费才过闸；价格诚实后
        /// （2026-12-09 修复后 240 局）先手 35 个 M1 局里 22 个被 `sac-guard` 判死（基线环境 15 个）。
        /// 闸只决定「开不开段」；段内献前另有 `T4P1/T4P2:guard:return` 按真实局面再守一次（不过 = 献之前中止）。</summary>
        private static bool M2ReturnProjection(GameCore core, Player me, bool first, int startPool, int bloomCost)
        {
            int untapped = 0;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && !pc.IsTapped) untapped++;
            int wallet = WildcardWallet(core, me);
            int cap0 = core.ElementPool.GetLandCap(me);
            int layable = CountLayableLands(core, me, M2FirstLayRetain(core, me, first),
                GreenPlan.BuildKeepSet(core, me), allowLastKeyBurn: true);
            int lay = Math.Max(0, Math.Min((first ? 3 : 6) - startPool, layable));
            int left = wallet + untapped + lay - bloomCost;
            int creatures = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                if (c != null) creatures++;
            int poolAtSac = startPool + lay + 2; // 沃土从牌库拉 2 张进池
            bool spiritCast = false;
            if (first && GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) > 0 && left >= 1)
            {
                spiritCast = true;
                left -= 1;
            }
            int credit = Math.Min(poolAtSac + creatures, Math.Max(0, cap0 + 2));
            int need = int.MaxValue;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != GreenPlan.NameReturn) continue;
                int cc = (int)Math.Round(GameActions.GetCardCost(c, 0)?.Total ?? 0f);
                if (cc < need) need = cc;
            }
            if (need == int.MaxValue) need = 0;
            if (spiritCast) need = Math.Max(0, need - 2);
            LastM2Proj = $"pool={startPool} untap={untapped} wild={wallet} cap={cap0} lay={lay} cre={creatures} bloom={bloomCost}"
                + $" spirit={(spiritCast ? 1 : 0)} sac={poolAtSac + creatures} credit={credit} need={need} left={left}";
            return left + credit >= need;
        }

        /// <summary>M2 首段铺地（沃土#2 之前那一次 LayLandsTo）的保留口径 = **脚本同源**（2026-12-08）：
        /// 只有 `GreenPlan.BuildKeepSet`（后手 T4：1 沃土 + 1 归根；先手 T3：1 精灵 + 1 沃土 + 1 归根），
        /// 其余全部可当绿地——与 `GreenRampStrategy.LandsAsFodder` 的 `!keep.Contains(card)` 完全一致。
        /// 旧实现多保了「2 沃土 / 2 精灵」（`M1BurnBudget` 预算），T4 手牌 4 张里 3 张被锁 →
        /// 最多只能铺 1 张、到不了 6，与脚本跑通的事实矛盾（用户 2026-12-08 指正）。</summary>
        private static Dictionary<string, int> M2FirstLayRetain(GameCore core, Player me, bool first) => null;

        /// <summary>M2 首段能实际铺出去的地牌张数（2026-12-08）：逐条镜像 `PickBurnCard` 的准入闸
        /// （可铺地 / 非待发 / 无绿折扣层 / 不在 keep 集 / retain 预算未耗尽；`allowLastKeyBurn` 时
        /// 连「最后一张归根·阿格洛斯」也放行——脚本 T4 就是这么烧的，牺牲+归根会把它捞回来），
        /// 供 `CanStart` 用真实值替代理论 `preLay`——闸放行而执行段 `no-pick` 的那批空进由此归零。</summary>
        private static int CountLayableLands(GameCore core, Player me, Dictionary<string, int> retain, HashSet<Card> keep,
            bool allowLastKeyBurn = false)
        {
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (!allowLastKeyBurn && GreenPlan.IsKeyForLandFold(core, me, c, null)) continue;
                if (keep != null && keep.Contains(c)) continue;
                string nm = GreenPlan.NameOf(c);
                if (retain != null && retain.TryGetValue(nm, out var left) && left <= 0) continue;
                n++;
            }
            return n;
        }

        /// <summary>图元·牺牲：候选收集镜像策略 HeroSkillTargets（战场全部 + 池两路收——OrderSacrifice
        /// 内部排除归根/场上阿格洛斯并做「场上段→池段」排序）→ cap 截断 → 牺牲技能行 →
        /// ActivateHeroSkill → DrainStack。cap=-1 全献；cap≥0 取排序前 cap 张。
        /// 成功后置 LastBroken=true（此后任何失败=Broken，钩子交还脚本但不指望无损）。</summary>
        private static bool Sacrifice(GameCore core, Player me, int cap)
            => SacrificeWith(core, me, cap, OrderedSacrificeCandidates(core, me));

        /// <summary>M1 献 1/2（2026-12-07 用户规则）：只能献**场上刚放下去的生物**（本回合打出的
        /// 小精灵）；元素池/元素区的地不是 M1 合法献祭目标。M2 全献仍走 OrderedSacrificeCandidates。</summary>
        private static bool SacrificeM1(GameCore core, Player me, int cap)
            => SacrificeWith(core, me, cap, M1SacrificeCandidates(core, me));

        private static bool SacrificeWith(GameCore core, Player me, int cap, List<Entity> list)
        {
            if (list.Count == 0) return Fail("sac:nocand");
            if (cap >= 0 && list.Count > cap) list = list.Take(cap).ToList();
            if (list.Count == 0) return Fail("sac:empty");
            var en = new LegalActionEnumerator();
            en.SuppressGreenSacrificeBeforeBloom = false; // 顺序闸只拦模型主表；执行器要 HeroSkill 行做 Setup
            en.Enumerate(core, me);
            var sacRow = LegalActionEnumerator.FindSacrificeRow(en.Actions);
            if (sacRow == null)
            {
                var sk = HeroSkillSystem.ResolveSkillCard(core, me);
                // 2026-12-02 R7：技能已被脚本 Want/Force 路径抢先发动（横置=本回合已用）——牺牲已发生，
                // 不判失败：按「已献」继续，由后续图元（归根/沃土#3 的可付性）把真正的断点报出来。
                if (sk != null && sk.IsTapped())
                {
                    LastBroken = true; // 不可逆消耗已发生
                    return true;
                }
                // 诊断（2026-12-02）：技能在但行不在=费用/相位不符，打出行动清单便于定位。
                Console.WriteLine($"[opt-sacnorow] skill={(sk == null ? "null" : (sk.IsTapped() ? "tapped" : "untapped"))}"
                    + $" inField={(sk != null && (core.ZoneManager.GetCards(me, Zone.FieldZone) ?? new List<Card>()).Contains(sk))}"
                    + $" actions={en.Actions.Count} cands={list.Count}"
                    + $" types={string.Join(",", en.Actions.GroupBy(a => a.Type).Select(g => g.Key + "x" + g.Count()))}");
                return Fail("sac:norow:" + en.Actions.Count);
            }
            if (!GameActions.ActivateHeroSkill(core, me, sacRow.Value.ModeIndex, list, null, null, out _))
                return Fail("sac:activate");
            if (!core.StackEngine.IsEmpty) GameActions.DrainStack(core, 32);
            LastBroken = true; // 此后失败=Broken（不可逆消耗已发生）
            return true;
        }

        /// <summary>牺牲候选（Sacrifice 原子的收集+排序单源）：战场全部 + 池 + 元素池区，OrderSacrifice 排序。
        /// 2026-12-07 P2 单步教师：internal——GreenStepTeacher 的献祭目标集合同源复用。</summary>
        internal static List<Entity> OrderedSacrificeCandidates(GameCore core, Player me)
        {
            var raw = new List<Entity>();
            var seen = new HashSet<Card>();
            foreach (var x in core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                if (x != null && seen.Add(x)) raw.Add(x);
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                var c = pc?.SourceCard;
                if (c != null && seen.Add(c)) raw.Add(c);
            }
            foreach (var c in core.ZoneManager.GetCards(me, Zone.ElementPool) ?? new List<Card>())
                if (c != null && seen.Add(c)) raw.Add(c);
            return raw.Count == 0 ? raw : HeroSkillTargetPolicy.OrderSacrifice(core, me, raw);
        }

        /// <summary>M1 献祭候选（2026-12-07 用户规则）：只允许**场上刚放下去的生物**（小精灵）；
        /// 元素池/元素区的地不是 M1 合法献祭目标。M1P1 献 1、M1P2 献 2；M2 全献仍用宽表。</summary>
        internal static List<Entity> M1SacrificeCandidates(GameCore core, Player me)
        {
            var raw = new List<Entity>();
            foreach (var x in core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                if (x != null && x.IsAlive && GreenPlan.NameOf(x) == GreenPlan.NameSpirit) raw.Add(x);
            return raw.Count == 0 ? raw : HeroSkillTargetPolicy.OrderSacrifice(core, me, raw);
        }

        /// <summary>沃土段内保留数（脚本 §10④ 口径）：手里 ≥3 张留 2（本段 1 张 + T5 的 1 张）、
        /// 否则留 1（只保本段要打的那张）——静态留 2 会在 2~3 张局把铺地全封死（实测 v6 先手 7→3）。</summary>
        private static int BloomRetain(GameCore core, Player me)
            => GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) >= 3 ? 2 : 1;

        /// <summary>M1 铺地可烧预算（2026-12-07 修 `M1P2:guard:bloom`）：`LayLandsTo` 的 retain
        /// 是**可烧张数**（`PickBurnCard` 在 retain[n]&lt;=0 时拒烧，每烧一张减一），不是保留数。
        /// M1 必须留下本段要打的 2 精灵 + 1 沃土，所以预算 = 手牌册数 − 保留数。
        /// 旧调用把 `BloomRetain`（保留口径 1/2）直接当预算传，手里只有 1 张沃土时会把它烧成地
        /// （`[lay-burn] name=沃土`），随后盾卫闸 `M1P2:guard:bloom`——2026-12-07 无导 200 局
        /// 9/115 次即此，复跑日志坐实。不改 M2/T4 的 retain（那里需要烧 key 卡换地数）。</summary>
        private static int M1BurnBudget(GameCore core, Player me, string name, int keep)
            => Math.Max(0, GreenPlan.HandCopies(core, me, name) - keep);

        /// <summary>M1 的卡实例保护集（2026-12-08 用户口径）：只保整条路线的 5 张 key——
        /// `GreenPlan.BuildKeepSet`（T1/T2：2 精灵 + 1 沃土 + 1 归根）+ 先手第 3 张精灵 / 后手第 2 张沃土。
        /// **非 key 地一律不保护**，全部可当铺地牌。</summary>
        private static HashSet<Card> M1KeepSet(GameCore core, Player me)
        {
            var keep = GreenPlan.BuildKeepSet(core, me) ?? new HashSet<Card>();
            bool first = ReferenceEquals(core.Player1, me);
            string extraName = first ? GreenPlan.NameSpirit : GreenPlan.NameBloom;
            var extra = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .FirstOrDefault(c => c != null && !keep.Contains(c) && GreenPlan.NameOf(c) == extraName);
            if (extra != null) keep.Add(extra);
            return keep;
        }

        /// <summary>段内保留集（R2）：name→手中保留册数；铺地烧牌时扣减计数。</summary>
        private static Dictionary<string, int> Retain(params (string name, int count)[] items)
        {
            var d = new Dictionary<string, int>();
            foreach (var it in items) d[it.name] = it.count;
            return d;
        }

        /// <summary>最近一次 LayLandsTo 停止原因（诊断只读）：reached/no-pick/cap/add-fail:色。</summary>
        public static string LastLayStop;

        /// <summary>图元·铺地到目标地数（2026-12-02 增段内保留集；2026-12-05 增彩色账单）：
        /// 尽力铺（CanAddLand 停/无可烧停/护栏 16 张），**不因未达目标判失败**——后续图元自身把关。
        /// 挑牌=折叠口径（CanPlaceAsLand ∧ 无「费用降低（绿）」指示物 ∧ !IsKeyForLandFold ∧ 不在保留集余量内）；
        /// 排序=LandBurnPriority，锁色=GreenPlan.LandColor。
        /// `coverBill`（2026-12-05）：下一张要打的牌的**逐色账单**——给定时改成「缺什么色铺什么色」：
        /// 挑牌优先能锁缺色的卡、锁色选缺口最大的色。用于尾段（阿格洛斯灰10/红2/绿3）与
        /// 沃土#2/#3（6 绿）——旧法只锁前 3 块绿、其余主色，11 地常常 8~9 块绿，灰/红付不出。
        ///
        /// **`retain` 的现行语义（2026-12-07 复核后保留）= 可烧预算**：`PickBurnCard` 在
        /// `retain[n] &lt;= 0` 时才拒烧、每烧一张减一，即「允许烧 retain 张」——与字面「保留 N 张」
        /// 相反。2026-12-07 曾按字面修成「保护 N 张」（`LayLandsTo` 先算 `手牌册数 − 保留数`），
        /// 4k 冒烟 A/B 实测**回归**：M2 成功率 80.5% → 7.1%（`T4P1:bloom1:notfound` 22/42，
        /// 铺地被保留集卡死、池到不了 3/6），已回退。原因：绿套的地牌池本来就靠 key 卡充当
        /// （19 沃土/19 精灵/11 归根/11 阿格洛斯），保护过头 = 没有费基。真正的缺陷是
        /// 「即将要打的那张被烧掉」（`T4P2:bloom2:notfound` 8/41），修法应是**只保护指定卡实例**，
        /// 不是按名字保护 N 张——见 docs/绿预组策略执行.md §2.3；原《绿预组_执行器验收_20261207》§3.1，2026-12-13 并入，旧文全文在提交 `84f17de5`。</summary>
        private static void LayLandsTo(GameCore core, Player me, int target, Dictionary<string, int> retain = null,
            Dictionary<ManaType, int> coverBill = null, HashSet<Card> keep = null, bool allowLastKeyBurn = false)
        {
            int guard = 0;
            while (GreenPlan.TotalLands(core, me) < target && core.ElementPool.CanAddLand(me) && guard++ < 16)
            {
                var pick = PickBurnCard(core, me, retain, coverBill, keep, allowLastKeyBurn);
                if (pick == null) { LastLayStop = "no-pick"; return; }
                string pickName = GreenPlan.NameOf(pick);
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                    Console.WriteLine($"[lay-burn] name={pickName} pool={GreenPlan.TotalLands(core, me)}/{target}"
                        + $" left={(retain != null && retain.TryGetValue(pickName, out var rq) ? rq : -1)}");
                if (retain != null && retain.TryGetValue(pickName, out var n)) retain[pickName] = n - 1;
                var color = PickLandColor(core, me, pick, coverBill);
                if (!GameActions.AddToElementPool(core, me, pick, color)) { LastLayStop = "add-fail:" + color; return; }
            }
            LastLayStop = GreenPlan.TotalLands(core, me) >= target ? "reached" : "cap";
        }

        /// <summary>最近一次 no-pick 的逐闸拒绝明细（诊断只读）。</summary>
        public static string LastNoPickDetail;

        /// <summary>最近一次 Cast 失败的明细（诊断只读）：`no-card`（手里没有）或付不出时的
        /// 逐色账单/钱包/地牌构成。失败码本身见 `LastFail`（2026-12-09 起 `:no-card` / `:unaffordable`）。</summary>
        public static string LastFailDetail;

        // ===================== 彩色账单（2026-12-05 尾段/M2 修复共用） =====================

        /// <summary>单色账单小工具（GreenBill(6) = 6 绿）。</summary>
        private static Dictionary<ManaType, int> GreenBill(int green)
            => new Dictionary<ManaType, int> { { ManaType.Green, green } };

        /// <summary>临时钱包里的临时**灰**数量（ManaType.Gray：牺牲每张 +1、蛰伏每层 +1，持有钳=地牌上限）。
        /// 2026-12-23 D1 前为万能彩 Any（可垫任何色）；现灰只能付灰费——绿套用它付绿/红费的路线实际不可达
        ///（方法名沿用，用户定案「卡组问题后面再说」）。
        /// 支付链里 Any 是万能货币（ElementPaymentValidator.ChainFor 末位垫付）。
        /// 2026-12-10 M3 单步教师：internal——GreenStepTeacher.M3SacFeasible 的献前预估同源读数。</summary>
        internal static int WildcardWallet(GameCore core, Player me)
        {
            var w = core.ElementPool.GetPool(me)?.TempElements;
            return w != null && w.TryGetValue(ManaType.Gray, out var n) ? n : 0;
        }

        /// <summary>该玩家**未横置**地牌的逐色张数（现取现用口径：已横置的地这回合不能再付）。
        /// 2026-12-10 M3 单步教师：internal——同上，献前预估同源读数。</summary>
        internal static int UntappedColorCount(GameCore core, Player me, ManaType color)
        {
            int n = 0;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && pc.LockedColor == color && !pc.IsTapped) n++;
            return n;
        }

        /// <summary>手里指定卡名的**最低实付**逐色账单（同名多册取折扣层最多那册，与 Cast 同口径）。
        /// 没有该卡/不可读 → null。用于铺地配色与入口可付预检（尾段阿格洛斯 / M2 沃土）。</summary>
        private static Dictionary<ManaType, int> MinCostBill(GameCore core, Player me, string name)
        {
            Card best = null;
            int bestTotal = int.MaxValue;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                var cost = GameActions.GetCardCost(c, 0);
                int total = (int)Math.Round(cost?.Total ?? 0f);
                if (total < bestTotal) { bestTotal = total; best = c; }
            }
            return best == null ? null : ElementPaymentValidator.NormalizeBill(GameActions.GetCardCost(best, 0));
        }

        /// <summary>阿格洛斯账单（尾段铺地/入口闸用；= MinCostBill 的具名包装）。</summary>
        private static Dictionary<ManaType, int> PantherBill(GameCore core, Player me)
            => MinCostBill(core, me, GreenPlan.NamePanther);

        /// <summary>铺地锁色（2026-12-05）：给了 coverBill 就选「该卡能锁、且缺口最大」的色；
        /// 否则回落 GreenPlan.LandColor（前 3 块绿、其余主色）。
        /// 2026-12-07 P2 单步教师：internal——GreenStepTeacher 的锁色图元同源复用。</summary>
        internal static ManaType? PickLandColor(GameCore core, Player me, Card card,
            Dictionary<ManaType, int> coverBill)
        {
            if (coverBill != null)
            {
                ManaType? best = null;
                int bestGap = 0;
                foreach (var c in ElementPoolSystem.GetLandColorChoices(card))
                {
                    int need = coverBill.TryGetValue(c, out var n) ? n : 0;
                    int gap = need - UntappedColorCount(core, me, c);
                    if (gap > bestGap) { bestGap = gap; best = c; }
                }
                if (best.HasValue) return best;
            }
            return GreenPlan.LandColor(core, me, card);
        }

        /// <summary>「当前池 + 可铺手牌 + 万能彩」能否覆盖下一张的彩色账单（尾段/M2 入口闸共用）。
        /// 口径（2026-12-05/06）：
        /// · 灰=通用费，红/蓝/绿/任意都能垫（ElementPaymentValidator.ChainFor）→ 只看**总点数**；
        /// · 红/蓝/绿=只吃本色或万能彩 → 缺额 ≤ 本色地 + 能锁该色的可铺牌 + 万能彩。
        /// 旧版只看张数，尾段 761 次点进去 panther:notfound（11 地 + 不足 4 彩，总点 15 不够）；
        /// M2 同理漏了「6 绿」（50k：171 T4P2:bloom2 + 102 T4P1:bloom1 空点）。
        /// `targetLands` = 这一手要铺到的地数（尾段 11 / M2 先手 3、后手 6）。
        /// 忽略「一张牌只能补一色」的耦合与万能彩共享——保守偏严，宁可不出行，不空丢一回合。</summary>
        private static bool CanCoverBillWithLands(GameCore core, Player me, Dictionary<ManaType, int> bill,
            int targetLands)
        {
            if (bill == null) return true;
            var placeable = new List<Card>();
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (GreenPlan.IsKeyForLandFold(core, me, c, null)) continue;
                placeable.Add(c);
            }
            int pool = GreenPlan.TotalLands(core, me);
            int slack = Math.Max(0, core.ElementPool.GetLandCap(me) - pool);
            int grow = Math.Min(Math.Min(slack, placeable.Count), Math.Max(0, targetLands - pool));
            int finalLands = pool + grow;
            int wild = WildcardWallet(core, me);
            int total = bill.Values.Sum();
            if (finalLands + wild < total) return false; // 总点数（灰可被任意色垫）
            foreach (var kv in bill)
            {
                if (kv.Key == ManaType.Gray) continue;
                int have = UntappedColorCount(core, me, kv.Key);
                int cover = 0;
                foreach (var c in placeable)
                    if (ElementPoolSystem.GetLandColorChoices(c).Contains(kv.Key)) cover++;
                if (have + Math.Min(cover, grow) + wild < kv.Value) return false;
            }
            return true;
        }

        /// <summary>账单/池色诊断文本（尾段失败时写 LastFailDetail）。</summary>
        private static string BillText(GameCore core, Player me, Dictionary<ManaType, int> bill)
        {
            string B(Dictionary<ManaType, int> d)
                => d == null ? "-" : string.Join(",", d.Where(kv => kv.Value > 0).Select(kv => kv.Key + "=" + kv.Value));
            return "bill[" + B(bill) + "] wild=" + WildcardWallet(core, me)
                + " lands[Green=" + UntappedColorCount(core, me, ManaType.Green)
                + ",Gray=" + UntappedColorCount(core, me, ManaType.Gray)
                + ",Red=" + UntappedColorCount(core, me, ManaType.Red)
                + ",Blue=" + UntappedColorCount(core, me, ManaType.Blue) + "]";
        }

        /// <summary>可烧卡挑选（2026-12-02 修正）：**不用回合级 keep 集**（脚本固定段的铺地口径是
        /// 「回收后保留集外全铺」，回合级 keep 比段内需要保守——2 沃土/多只精灵会被误保导致铺不满）；
        /// 保护=段内可烧余量（`retain`，实为「允许烧 N 张」的预算，见 LayLandsTo 头注）∪ 手里最后一张
        /// 归根/阿格洛斯（IsKeyForLandFold 空keep 口径）∪ 折扣卡永不当地。
        /// 排序=LandBurnPriority 降序；给了 coverBill 时**能补缺色的卡优先**。
        /// 2026-12-07 P2 单步教师：internal——GreenStepTeacher 的铺地图元同源复用
        /// （教师教的=执行器在同局面会烧的那张）。</summary>
        internal static Card PickBurnCard(GameCore core, Player me, Dictionary<string, int> retain,
            Dictionary<ManaType, int> coverBill = null, HashSet<Card> keep = null, bool allowLastKeyBurn = false)
        {
            Card best = null;
            float bestPri = float.MinValue;
            var rej = new System.Text.StringBuilder();
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                string nm = GreenPlan.NameOf(c) ?? "?";
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) { rej.Append(nm).Append(":place "); continue; }
                if (core.StackEngine != null && core.StackEngine.IsPendingCast(c)) { rej.Append(nm).Append(":pending "); continue; }
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) { rej.Append(nm).Append(":disc "); continue; } // 折扣卡永不当地（脚本同口径）
                if (!allowLastKeyBurn && GreenPlan.IsKeyForLandFold(core, me, c, null)) { rej.Append(nm).Append(":key "); continue; } // 最后一张归根/阿格洛斯不烧（M2 首段放行——脚本 T4 同口径）
                if (keep != null && keep.Contains(c)) { rej.Append(nm).Append(":keep "); continue; }
                if (retain != null && retain.TryGetValue(nm, out var n) && n <= 0) { rej.Append(nm).Append(":retain "); continue; }
                float pri = GreenPlan.LandBurnPriority(core, me, c);
                if (coverBill != null)
                {
                    // 能补「缺口色」的卡加权（同优先级内优先烧它）——尾段灰/红地就靠这些卡。
                    foreach (var col in ElementPoolSystem.GetLandColorChoices(c))
                    {
                        int need = coverBill.TryGetValue(col, out var want) ? want : 0;
                        if (need > UntappedColorCount(core, me, col)) { pri += 1_000_000f; break; }
                    }
                }
                if (pri > bestPri) { bestPri = pri; best = c; }
            }
            if (best == null) LastNoPickDetail = rej.ToString();
            return best;
        }
    }
}








