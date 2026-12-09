using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
    /// <summary>
    /// 绿预组计划判据共享层（v24 2026-12-01 P2 结构段，docs/AI训练_P2_改代码单_2026-12.md（已删 2026-12-07） §1.1）。
    ///
    /// 从 GreenRampStrategy **原样提取**的纯状态判据单源——观测写入器（TideObservation g[100..107]）、
    /// LAE（铺地折叠 keep 判定 / option 行前置）、TideHeadlessDriver（keepLabels）、GreenOptionExecutor
    /// 与策略本体共用同一份，消除「脚本一套、模型一套」的口径漂移（P0 诊断断点②「承诺相位不可见」的修复面）。
    ///
    /// 约束：
    /// · 全部函数**只读 GameCore**、不持有跨回合状态（策略的状态机字段 `_fixedStep`/`_t6Step` 等不搬）；
    /// · 改这里的判定 = 同批改脚本行为 + 模型观测，交付前必须过脚本镜像 A/B 零漂移；
    /// · 资源口径与脚本同源：可付总额走 `ElementPool.GetRemainingElementTotal`（不另写近似）。
    /// </summary>
    public static class GreenPlan
    {
        /// <summary>B 阶段尾段判据（2026-12-04）：**该玩家**归根从手牌打出后置位（Setup 完成），新局清零。
        /// 尾段 option 用它代替「墓地里有归根」——后者会被牺牲送进墓地的池内归根副本误命中，
        /// 把尾段提前到 pre-return 状态（pool 7/hand 3）导致重铺无牌、必失败。
        /// 存 Player 引用而不是 bool：绿镜像里对手的归根不能点亮模型侧的尾段。</summary>
        public static Player ReturnCastPlayer;

        /// <summary>该玩家从手牌打出归根的回合号（0=本局未打；2026-12-05 加）。
        /// ReturnCastPlayer 是**本局**标志（跨回合补铺要用），无法区分「本回合已归根」和
        /// 「上一回合的归根」；P0 引导第二段要判后者，故单独记回合号（新局清零）。</summary>
        public static int ReturnCastTurn;

        /// <summary>该玩家本回合发动过牺牲的回合号（0=本局未发动；2026-12-05 加）。
        /// 引导用：区分「献完归根后的铺地」与「没献就先归根（pre-return）」——后者不强制铺地。
        /// 只在模型侧动作应用成功后写（TrackModelBehavior）；新局清零。</summary>
        public static int SacrificeCastTurn;

        /// <summary>P0 引导（2026-12-04）：绿 T5 窗口「先打沃土」的引导档（0=关 / 1=沃土首步）。
        /// reset 协议 greenGuide 下发，训练侧按 global_step 退火（train 的 --green-guide-steps）：
        /// 早期强制把「沃土」摆到模型面前（随机初策略在「不打沃土不许献 + 沃土不可当土地烧」
        /// 双闸下只能空过，20k 实测 1/36 胜），退火后回全表由策略自己决定。
        /// 只作用于 LegalActionEnumerator.Enumerate 的模型主表；脚本/评估不下发=0（零行为差）。</summary>
        public static int GuideMode;

        /// <summary>M1 判别闸（2026-12-07 用户口径「辅助只减操作负担，不减判断」）：
        /// 开 = 在 M1 窗口（刻度 1 首决策、自己回合、池=0）**无条件**把「开 M1 / 不开」两个选项
        /// 摆到模型面前，「能不能开」由模型判断：key 不齐却选开 = 错（执行器 `m1:not-ready`
        /// 零改动拒绝），key 齐却选不开 = 错；两个方向都进奖惩。关 = 旧行为（LAE 只在 key 齐时
        /// 出 M1 行，模型只判「要不要点」，可行性由脚本预判——这不是判别闸）。
        /// 环境变量 `TIDE_M1_JUDGE_GATE`，**默认开**（`=0` 关）。开闸后「行在 = 一定能执行」
        /// 不再成立：key 不齐时 M1 行也会出现，选中会被 CanStart 拒掉（零状态改动）。</summary>
        public static readonly bool M1JudgeGate =
            Environment.GetEnvironmentVariable("TIDE_M1_JUDGE_GATE") != "0";

        /// <summary>本局 M1 判别闸是否已被回答（选「开」或「不开」都算；新局清零）——
        /// 防「选开被零改动拒绝」后下一步再问一遍（每局只问一次）。</summary>
        public static bool M1JudgeAnswered;

        /// <summary>M2 判别闸（2026-12-07 用户口径「M1 M2 都打开」）：与 M1 同构——
        /// 刻度 3（先手 T3 / 后手 T4）首决策无条件摆 [开 M2 / 不开]；label =
        /// `GreenOptionExecutor.CanStart(ModeOpenT4)` ∧ **本局 M1 已完成**（2026-12-07 用户定案：
        /// 仅 M1 完成 + M2 key 齐全才算可开；M1 未完成时答开 = 错，执行器 `m2:not-ready` 零改动拒绝）。
        /// 环境变量 `TIDE_M2_JUDGE_GATE`，**默认开**（`=0` 关）。</summary>
        public static readonly bool M2JudgeGate =
            Environment.GetEnvironmentVariable("TIDE_M2_JUDGE_GATE") != "0";

        /// <summary>本局 M2 判别闸是否已被回答（新局清零；每局只问一次）。</summary>
        public static bool M2JudgeAnswered;

        /// <summary>M1 是否已完成（2026-12-07 用户口径：M2 可开的前置）。按玩家分记——
        /// `ExecuteM1Perfect` 成功时置位；新局清零。M2 的 `CanStart` 与判别闸 label 都读它。</summary>
        public static bool M1DoneP1, M1DoneP2;
        public static bool M1Completed(GameCore core, Player me)
            => me != null && (ReferenceEquals(core?.Player1, me) ? M1DoneP1 : M1DoneP2);
        public static void MarkM1Completed(GameCore core, Player me)
        {
            if (me == null) return;
            if (ReferenceEquals(core?.Player1, me)) M1DoneP1 = true;
            else M1DoneP2 = true;
        }
        public static void ResetM1Completed() => M1DoneP1 = M1DoneP2 = false;

        /// <summary>P1 路线宏教师：整条 M1→M2 路线 key（2026-12-07 用户定案）。
        /// 刻度1/自己回合/池0/未打沃土/未献/循环卡组 + 整条路线 5 张 key：
        /// 先手 3 精灵 + 1 沃土 + 1 归根；后手 2 精灵 + 2 沃土 + 1 归根。</summary>
        public static bool RouteKeyReady(GameCore core, Player me)
        {
            if (!M1Window(core, me)) return false;               // 刻度1/自己回合/池0/未打沃土/未献/循环卡组
            bool first = ReferenceEquals(core.Player1, me);
            int needSpirit = first ? 3 : 2;                      // 先手 T3 还要 1 只小精灵
            int needBloom = first ? 1 : 2;                       // 后手 T4 还要第 2 张沃土
            return HandCopies(core, me, NameSpirit) >= needSpirit
                && HandCopies(core, me, NameBloom) >= needBloom
                && HandCopies(core, me, NameReturn) >= 1;
        }

        /// <summary>P1 路线宏教师：路线是否激活（一次判断后整局生效）。</summary>
        public static bool RouteActive;
        /// <summary>新局清路线状态（2026-12-09 同批清 <see cref="RouteMacroTurn"/> 与
        /// <see cref="RouteMacroBloomCount"/>）。</summary>
        public static void ResetRoute()
        {
            RouteActive = false;
            RouteMacroTurn = 0;
            RouteMacroBloomCount = 0;
        }

        /// <summary>路线宏收口开关（2026-12-09 用户定案「应该收口：沃土达成就完成了核心要求」）。
        /// 环境变量 `TIDE_ROUTE_CLOSE`，**默认关**（未设 = 旧行为零差；`=1` 开）。开着时路线宏整段成功、
        /// 且该窗口计划的沃土都由宏打出后，该回合模型主阶段表只剩 EndTurn（见 <see cref="RouteCloseWanted"/>）。
        /// 与 `TIDE_ROUTE_TEACHER` 一样只存在于训练/评估驱动；游戏内 NeuralAI 不置 RouteActive，恒不触发。</summary>
        public static readonly bool RouteClose =
            Environment.GetEnvironmentVariable("TIDE_ROUTE_CLOSE") == "1";

        /// <summary>路线宏（M1/M2）最近一次成功执行时的全局回合号（0=本局没有宏成功过；新局清零）。
        /// 只由驱动 `TideHeadlessDriver.TryRouteMacroAuto` 在宏成功时置位——与 <see cref="BloomCastTurn"/>
        /// 同类，是驱动持有的跨回合状态，不是只读判据。</summary>
        public static int RouteMacroTurn;

        /// <summary>最近一次成功的路线宏里**宏自己**打出的沃土张数（新局清零）。只由驱动
        /// `TideHeadlessDriver.TryRouteMacroAuto` 在宏成功时抄自 `GreenOptionExecutor.SegmentBloomCasts`。
        /// 按窗口计划：后手 M1（刻度 1）1 张、M2（刻度 3）2 张、先手 T1 的 M1 0 张（沃土留给 M2）。</summary>
        public static int RouteMacroBloomCount;

        /// <summary>路线宏收口判据（2026-12-09，单源）：路线局 ∧ **本回合有路线宏整段成功过** ∧ 该窗口
        /// 计划的沃土张数已由**宏**打出（<see cref="RouteMacroBloomCount"/>：刻度 3 要 ≥2、刻度 1 要 ≥1）∧ 自己回合。
        /// 为真时 <c>LegalActionEnumerator.ApplyGreenRouteClose</c> 把模型主阶段表收成只剩 EndTurn。
        /// 动机（2026-12-08 留痕实证）：M2 宏之后模型在同一回合的自由动作（把留存的精灵打掉、把
        /// 阿格洛斯/沃土地折叠掉）会把 M3 的入口状态打偏；宏已把该回合的核心动作（沃土）做完。
        /// 边界：先手 T1 的 M1 不打沃土（计划 0 张）→ 永不收口；M2 闸没过（本回合没有宏成功）→ 不触发；
        /// **模型自己在同一回合打的沃土不计入**（2026-12-09 修归属：旧实现按「该玩家本回合从手牌打出过
        /// 几张沃土」判，先手 T1 模型自己打出一张沃土就会被误当成窗口完成而收口——100k 留痕 117 局）；
        /// M3（刻度 ≥5）恒不触发——T5 的「沃土 → 献 → 归根」必须同回合连打。</summary>
        public static bool RouteCloseWanted(GameCore core, Player me)
        {
            if (!RouteClose || !RouteActive) return false;
            if (RouteMacroTurn <= 0 || core?.TurnEngine == null || me == null) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (RouteMacroTurn != core.TurnEngine.TurnNumber) return false;
            int t = TurnScale(core, me);
            if (t != 1 && t != 3) return false;
            // 按窗口计划张数判（2026-12-09 用户口径「有时候一回合要打两张沃土，不能在第一张沃土就要求
            // 收口」）：M2（刻度 3）= 沃土#2 → 献 → 归根 → 铺 → 沃土#3 两张；后手 M1（刻度 1）一张；
            // 先手 T1 的 M1 零张。宏是一次同步调用、两张沃土之间没有模型停靠点，这条闸今天是冗余保险
            //——留着是为了宏将来被拆段 / 出现半段成功路径时也不会提前收口。
            int need = t == 3 ? 2 : 1;
            return RouteMacroBloomCount >= need;
        }

        /// <summary>P0 引导判据用：本局**该玩家**从手牌打出沃土的回合号（0=未打）。
        /// 只判「本回合是否已打」——同回合第二张沃土不该再被强制（6 费要留给归根）。
        /// 路线宏收口**不读**这两个字段（2026-12-09 起改读 <see cref="RouteMacroBloomCount"/>：它们分不清
        /// 沃土是宏打的还是模型自己打的）。</summary>
        public static Player BloomCastPlayer;
        public static int BloomCastTurn;

        // ===== 小精灵「专一」减费落点共享序（2026-12-09 原样迁自 GreenRampStrategy） =====

        /// <summary>该玩家本回合是否已从手牌打出归根（读驱动维护的 <see cref="ReturnCastPlayer"/>/
        /// <see cref="ReturnCastTurn"/>）。训练模型座的减费落点用它代替脚本策略的静态标记
        /// <c>_returnUsedThisTurn</c>（2026-12-09）。</summary>
        public static bool ReturnCastThisTurn(GameCore core, Player me)
            => core?.TurnEngine != null && ReferenceEquals(ReturnCastPlayer, me)
               && ReturnCastTurn == core.TurnEngine.TurnNumber;

        /// <summary>脚本回合刻度（2026-12-09 自 GreenRampStrategy.InScriptTurn 下沉，真源在此）：
        /// 自己回合且刻度 ∈ {3, 5, ≥7} 时返回 3/5/7，其余（非自己回合 / 刻度 1、2、4、6 / 无回合引擎）= 0。
        /// T 编号是**全局回合刻度**，不是「自己的第 N 回合」：先手 T3/T5/T7 = 全局 3/5/7，
        /// 后手 = 全局 4/6/8（= 双方各自第 2/3/4 次行动）。</summary>
        public static int ScriptTurnScale(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || !ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return 0;
            int tScale = TurnScale(core, me);
            if (tScale == 3) return 3;
            if (tScale == 5) return 5;
            if (tScale >= 7) return 7;
            return 0;
        }

        /// <summary>刻度 1/3 强制落点档的目标卡名（2026-12-09 自 GreenRampStrategy.OrderTargetCandidates 下沉）：
        /// T1/T2（刻度 1）两层 −2 都落在沃土；T3/T4（刻度 3）——先手在归根打出前给归根（2026-12-01 用户口径·
        /// 先手 T3 固定序「沃土 → 小精灵 → 牺牲 → 归根」：−2 必须落到归根 6→4，否则献完 5 地只有 5 彩、
        /// 归根永远放不出来），归根已打给沃土#3；后手 T4 给沃土。
        /// 返回 null = 本档不适用（非循环套 / 候选里没有该卡）→ 调用方走评分档。
        /// 只对**脚本座**生效：训练模型座自 2026-12-09 收窄作用域后只在路线局刻度 ≥5 调用排序
        ///（TideHeadlessDriver.ModelSeatTargetOrder），刻度 1/3 不接管、照旧走 AiOrder。</summary>
        public static string CostDownForcedName(GameCore core, Player me, List<Entity> list, bool returnUsedThisTurn)
        {
            if (list == null || !IsLoopDeck(core, me)) return null;
            int scale = TurnScale(core, me);
            if (scale != 1 && scale != 3) return null;
            bool preferReturn = scale == 3 && ReferenceEquals(core.Player1, me) && !returnUsedThisTurn;
            if (preferReturn && list.Any(e => e is Card cr && NameOf(cr) == NameReturn)) return NameReturn;
            return list.Any(e => e is Card cb && NameOf(cb) == NameBloom) ? NameBloom : null;
        }

        /// <summary>小精灵「专一：为一手牌添加 2 层绿色费用减少指示物」的落点排序——**脚本座与训练模型座
        /// 共享序单源**（2026-12-09 用户定案 A：模型座的自动选目标接上脚本排序；规则原样迁自
        /// GreenRampStrategy.OrderTargetCandidates 的 AddCostDownGreen 分支，脚本行为逐位不变）。
        /// 调用方：脚本座 = GreenRampStrategy（所有刻度）；训练模型座 = 驱动 ModelSeatTargetOrder，
        /// **只在路线局刻度 ≥5**（2026-12-09 收窄：M3 才是用户要修的段，刻度 1/3 与非路线局不接管）。
        /// · 强制档（<see cref="CostDownForcedName"/> 非空）：只在该同名卡里挑「已带层数最多 → 费用最高」
        ///   的那张（2026-11-15 用户推导：两层 −2 要落在同一张沃土上，6→2）。模型座不在刻度 1/3 调用，
        ///   本档实际只对脚本座生效。
        /// · 评分档：先剔小精灵（2026-12-05 用户口径：减费不给小精灵——1 费卡吃 −2 溢出；手里只剩精灵才
        ///   回退原列表，避免专一原子空转），按 <see cref="CostDownTargetScore"/> 降序 → 层数降序 → 费用降序。
        /// 状态由调用方给（本类只读 GameCore、不持有策略状态机）：returnUsedThisTurn=本回合归根已打
        /// （脚本=策略静态标记；模型座=<see cref="ReturnCastThisTurn"/>）；scriptTurn=<see cref="ScriptTurnScale"/>；
        /// bothCastable=本回合能否「归根 + 沃土」一起开。
        /// returnFirst（2026-12-09 用户定案 A，训练模型座传 true / 脚本座 false）= 刻度 ≥5 且归根本回合还没打时
        /// **先给归根**、不给沃土。只有这一处两座不同：脚本座维持「手里有沃土先给沃土」（为脚本 T5 固定序
        /// 「先沃土后归根」设计）；模型不走那条序——改前基线 88 个 M3 回合里，模型放完小精灵同回合打出沃土的
        /// 只有 17%、打出归根的 50%，照搬脚本规则会把一半以上的减费落在当回合不用的沃土上。
        /// 模型座另加一条（2026-12-09）：**绿费已经是 0 的卡不再吃减费**（强制档只挑同名里绿费未清的册，
        /// 评分档把绿费已清的卡压到 0.5 分，见 <see cref="SeatCostDownScore"/>）——每层绿费 −1（阿格洛斯 3 绿、
        /// 归根 / 沃土 6 绿），减到 0 之后再叠只是浪费，让给下一个还要绿费的卡。</summary>
        public static List<Entity> OrderCostDownTargets(GameCore core, Player me, List<Entity> list,
            bool returnUsedThisTurn, int scriptTurn, bool bothCastable, bool returnFirst = false)
        {
            if (list == null) return null;
            string forced = CostDownForcedName(core, me, list, returnUsedThisTurn);
            if (forced != null)
            {
                var forcedCards = list.Where(e => e is Card c0 && NameOf(c0) == forced).ToList();
                // 模型座追加（2026-12-09）：绿费已经是 0 的那几册不再吃减费——同名里只挑还有绿费可减的；
                // 一册都没有时落到下面的评分档，把减费让给还要绿费的卡。
                if (returnFirst)
                    forcedCards = forcedCards.Where(e => GreenCostRemaining(e as Card) > 0f).ToList();
                if (forcedCards.Count > 0)
                    return forcedCards
                        .OrderByDescending(e => e is Card c1 ? c1.GetCounterCount(CounterRules.CostDownGreenCounter) : 0)
                        .ThenByDescending(e => e is Card c2 ? GameActions.GetCardCost(c2, 0).Total : 0f)
                        .ToList();
            }
            var nonSpirit = list.Where(e => e is Card cc && NameOf(cc) != NameSpirit).ToList();
            if (nonSpirit.Count > 0) list = nonSpirit;
            if (returnFirst)
                return list
                    .OrderByDescending(e => e is Card c6 ? SeatCostDownScore(c6, core, me, bothCastable, returnUsedThisTurn, scriptTurn) : 0f)
                    .ThenByDescending(e => e is Card c7 ? c7.GetCounterCount(CounterRules.CostDownGreenCounter) : 0)
                    .ThenByDescending(e => e is Card c8 ? GameActions.GetCardCost(c8, 0).Total : 0f)
                    .ToList();
            return list
                .OrderByDescending(e => e is Card c3 ? CostDownTargetScore(NameOf(c3), core, me, bothCastable, returnUsedThisTurn, scriptTurn, returnFirst) : 0f)
                .ThenByDescending(e => e is Card c4 ? c4.GetCounterCount(CounterRules.CostDownGreenCounter) : 0)
                .ThenByDescending(e => e is Card c5 ? GameActions.GetCardCost(c5, 0).Total : 0f)
                .ToList();
        }

        /// <summary>这张卡还剩多少绿费要付（折后账单的绿分量；= 0 表示绿减费对它已经没有用）。</summary>
        public static float GreenCostRemaining(Card card)
        {
            if (card == null) return 0f;
            var bill = ElementPaymentValidator.NormalizeBill(GameActions.GetCardCost(card, 0));
            return bill != null && bill.TryGetValue(ManaType.Green, out int g) ? g : 0f;
        }

        /// <summary>模型座评分档（returnFirst=true，2026-12-09）：名字分照 <see cref="CostDownTargetScore"/>，
        /// 但**绿费已经是 0 的卡统一压到 0.5**——排在所有还要绿费的候选之后、小精灵（−1）之前。
        /// 动机：同名并列规则是脚本同款「层数多的优先」。归根优先落地后的冒烟（第 3 轮，训练段 425 次）里，
        /// 21% 的减费落在绿费已经减完的卡上（后段 M3 37%），其中 88 次里 87 次手里还有别的卡要绿费。
        /// 这一条把那部分让给下一个还要绿费的卡（另一册归根 → 阿格洛斯 → 沃土）。脚本座不走这里。</summary>
        private static float SeatCostDownScore(Card card, GameCore core, Player me, bool bothCastable,
            bool returnUsedThisTurn, int scriptTurn)
        {
            float s = CostDownTargetScore(NameOf(card), core, me, bothCastable, returnUsedThisTurn, scriptTurn, returnFirst: true);
            if (s < 0f) return s;
            return GreenCostRemaining(card) > 0f ? s : 0.5f;
        }

        /// <summary>减费落点评分（分高者先选；2026-12-09 自 GreenRampStrategy.CostDownTargetScore 两段重载原样下沉）。
        /// 参数含义见 <see cref="OrderCostDownTargets"/>。</summary>
        public static float CostDownTargetScore(string name, GameCore core, Player me, bool bothCastable,
            bool returnUsedThisTurn, int scriptTurn, bool returnFirst = false)
        {
            if (name == null) return 0f;
            // 2026-12-05 用户口径（使用限制）：**小精灵的减费不给小精灵**——同类白烧（1 费卡吃 −2 溢出），
            // 且 T4 回收后按权重打出的精灵把 −2 落到归根上，T6 的 10 地局才能「全献 → 归根 4 → 放 10 地 = 16 ≥ 15」。
            // 降到最低分而非直接排除：手里只剩精灵时仍能选，避免专一原子空转。
            if (name == NameSpirit) return -1f;
            // 脚本回合（2026-11-15 T5 循环）：折扣要落在「本回合真要打的那张」——
            // T3 给沃土（成长引擎），T5/T7 给归根（回收 4→2 是循环的启动费）。
            // 旧口径在 T5 会把折扣给沃土（6→4），归根仍是 4 费，回收永远差费打不出来。
            // T1/T3 循环：两层 -2 都必须落在沃土（6→2），不能给归根。
            // 2026-12-01 用户口径：T4 固定段的减费目标**固定给归根**（回收是启动费的关键；
            // 小精灵在 T4 放下去后，−2 一律落到手里的归根上，不给沃土）。
            if (IsLoopDeck(core, me) && TurnScale(core, me) == 3)
            {
                // 先手 T3 分两段：归根还没打 → −2 给归根；归根打完（回收后排段）→ −2 给沃土#3。
                bool returnDone = returnUsedThisTurn;
                if (ReferenceEquals(core.Player1, me) ? !returnDone : true)
                {
                    if (name == NameReturn) return 130f;
                    if (name == NameBloom) return 60f;
                }
                else
                {
                    if (name == NameBloom) return 130f;
                    if (name == NameReturn) return 60f;
                }
            }
            if (IsLoopDeck(core, me) && TurnScale(core, me) == 1)
            {
                if (name == NameBloom) return 130f;
                if (name == NameReturn) return 60f;
            }
            if (scriptTurn >= 5)
            {
                // 2026-12-01（先手 T5 费算术）：归根本回合**已经打过** → 这张 −2 必须落到阿格洛斯（15→13）。
                // 旧口径「沃土在手→给沃土；沃土不在→给归根」在 T5 会把 −2 扔给已经被 ShouldHold 留手的归根，
                // 折扣白烧（实测 seed 20261222：−2 落在手里的归根上，阿格洛斯仍是 15 费）。
                // 归根已用 = 本回合不会再打第二张，此时阿格洛斯是唯一消费点。
                if (returnUsedThisTurn && name == NamePanther
                    && HandCopies(core, me, NamePanther) > 0) return 140f;
                // T5 固定序（脚本座）：沃土在手里 → 折扣给沃土（6→4，腾出 4 费给归根）；
                // 沃土在墓地、要靠归根捞 → 折扣给归根（4→2，先让回收转起来）。
                // 模型座差异（2026-12-09，returnFirst=true，用户原话「先给归根、归根用过才给阿格洛斯」）：
                // 不看手里有没有沃土，一律走「给归根」那一档（归根 130 / 沃土 60；归根已打则阿格洛斯 140
                // 在上）；手里没有归根时沃土只有 60，落到下面的阿格洛斯档（≥6 地 120）。
                bool bloomInHand = !returnFirst && HandCopies(core, me, NameBloom) > 0;
                if (bloomInHand)
                {
                    if (name == NameBloom) return 130f;
                    if (name == NameReturn) return 60f;
                }
                else
                {
                    if (name == NameReturn) return 130f;
                    if (name == NameBloom) return 60f;
                }
            }
            // 7 地之后手里有阿格洛斯/荒原猎兽 → 折扣优先给终端（阿格洛斯 15→13 正好是「9 地 + 牺牲3 + 补1地」
            // 能凑到的数）；否则走成长/回收的旧口径。
            if (name == NamePanther && HandCopies(core, me, NamePanther) > 0
                && TotalLands(core, me) >= 6) return 120f;
            if (name == NameBeast && HandCopies(core, me, NameBeast) > 0
                && TotalLands(core, me) >= 6) return 110f;
            // 旧口径兜底（2026-11-15）：能「回收 + 成长」同回合开 → **先给回收**（归根 4→2，两者合计 2+6=8）；
            // 只能开一张 → 给成长（沃土 6→4，先把引擎点起来）；其它手牌兜底。
            if (bothCastable)
            {
                if (name == NameReturn) return 100f;
                if (name == NameBloom) return 80f;
                return 10f;
            }
            if (name == NameBloom) return 100f;
            if (name == NameReturn) return 70f;
            return 10f;
        }

        // ===== 卡名常量（与 GreenRampStrategy 同值；策略侧改为引用这里） =====

        public const string NameSpirit = "小精灵";   // 2/2；1 绿；登场己方角色 +4 临时护甲（FXGREEN09 value=4）；专一（恒触发）→ 手牌 −2 绿
        public const string NameSprout = "萌芽";     // 成长 1 + 首卡减费（历史卡名，现卡组无）
        public const string NameBloom = "沃土";      // 6 绿；地牌上限 +2 + 从牌库拉 2 张带元素费用的卡入池（锁绿）
        public const string NameReturn = "归根";     // 推导 6 绿；墓地全部回手（D1A00020；target=全域 count=0）
        public const string NameRecycle = "回收";    // 全墓地回手（历史卡名）
        public const string NameSeal = "封印";       // 历史卡名（现卡组无）
        public const string NameWitheredGuard = "枯木守卫"; // 历史卡名（现卡组无）
        public const string NameEraseLand = "枯竭";  // 历史卡名（现卡组无）
        public const string NamePanther = "系命者 阿格洛斯"; // 12/8；推导费 15（灰10红2绿3）；系命+狩猎
        public const string NameVeil = "虚化";       // 3 费保命件（钳伤害到 1，响应窗贴自己）
        public const string NameBeast = "荒原猎兽";  // 5/5 攻击 系命+狩猎
        public const string NameBattleNest = "战斗母巢";   // 召唤 5 个 1/1 攻击守卫（团结4）
        public const string NameLifelinkNest = "系命母巢"; // 召唤 3 个 1/1 攻击守卫（团结3：回合末赋予系命）
        public const string NameWorkerNest = "工蜂母巢";   // 召唤 2 个 3/1 攻击

        /// <summary>核心组件（全取抹除 + 虚化 + 暗影豹 + 两张母巢）——不当土地烧掉。</summary>
        public static readonly HashSet<string> CoreNames = new HashSet<string>
        {
            NameEraseLand, NameVeil, NamePanther, NameBeast, NameBattleNest, NameLifelinkNest, NameWorkerNest,
            NameReturn, NameRecycle, NameSeal,
        };

        // ===== 数值常量（与策略同值） =====

        /// <summary>地牌目标：11 地起步（之后靠沃土抽牌继续涨，上限 LandMidCap=16）。</summary>
        public const int LandTarget = 11;
        /// <summary>地牌上限（11 起步 + 沃土抽牌继续涨；封顶 16）。</summary>
        public const int LandMidCap = 16;
        /// <summary>阿格洛斯总费 15（灰10+红2+绿3；2 小精灵减绿后 13）。</summary>
        public const int PantherMinTotal = 15;
        /// <summary>归根推导费 6 绿（v24 观测 g[105] 归根缺口的基准）。</summary>
        public const int ReturnBaseCost = 6;

        // ===== 基础工具（原样提取自 GreenRampStrategy） =====

        public static string NameOf(Card card) => (card as CardWrapper)?.GetData()?.CardName;

        public static bool Is(Card card, string name) => card != null && NameOf(card) == name;

        public static int HandCopies(GameCore core, Player me, string name)
        {
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (Is(c, name)) n++;
            return n;
        }

        /// <summary>全局回合刻度（T 编号）：先手 = TurnNumber，后手 = TurnNumber-1。
        /// T5 = 刻度 5：先手全局第 5 回合 / 后手全局第 6 回合（各自第 3 次行动）。</summary>
        public static int TurnScale(GameCore core, Player me)
            => core?.TurnEngine == null ? 0
                : ReferenceEquals(core.Player1, me)
                    ? core.TurnEngine.TurnNumber
                    : core.TurnEngine.TurnNumber - 1;

        /// <summary>全取循环卡组识别：牌库/手牌/墓地里的「归根」总数 ≥5（本卡组 11 张；旧卡组 0）。</summary>
        public static bool IsLoopDeck(GameCore core, Player me)
            => TotalReturnCopies(core, me) >= 5;

        /// <summary>归根总册数（牌库/手牌/墓地）。</summary>
        public static int TotalReturnCopies(GameCore core, Player me)
        {
            int n = 0;
            foreach (Zone z in new[] { Zone.Deck, Zone.Hand, Zone.Graveyard })
                foreach (var c in core.ZoneManager.GetCards(me, z) ?? new List<Card>())
                    if (c != null && NameOf(c) == NameReturn) n++;
            return n;
        }

        /// <summary>当前元素池地牌数（=可用地数上限的分子）。</summary>
        public static int TotalLands(GameCore core, Player me)
            => core.ElementPool.GetPooledCards(me).Count();

        /// <summary>当前元素池地牌数（TotalLands 同义，策略侧历史名）。</summary>
        public static int PoolCount(GameCore core, Player me)
            => core.ElementPool.GetPooledCards(me).Count();

        public static int GyCount(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>()).Count;

        public static int CountLands(GameCore core, Player me, ManaType color)
            => core.ElementPool.GetPooledCards(me).Count(pc => pc != null && pc.LockedColor == color);

        /// <summary>元素池里是否有阿格洛斯（被当土地铺掉，等归根回收）。</summary>
        public static bool HasPantherInPool(GameCore core, Player me)
        {
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && NameOf(pc.SourceCard) == NamePanther) return true;
            return false;
        }

        /// <summary>墓地里是否有阿格洛斯（v24 Payoff option 前置「池/墓有阿格洛斯」的墓侧）。</summary>
        public static bool HasPantherInGrave(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>())
                .Any(c => c != null && NameOf(c) == NamePanther);

        /// <summary>元素池里同名卡张数（2026-12-04「池/墓也算存在」判据的池侧）。</summary>
        public static int PoolCopies(GameCore core, Player me, string name)
        {
            int n = 0;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && NameOf(pc.SourceCard) == name) n++;
            return n;
        }

        /// <summary>墓地里同名卡张数（同上，墓侧）。</summary>
        public static int GraveCopies(GameCore core, Player me, string name)
            => (core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>())
                .Count(c => c != null && NameOf(c) == name);

        /// <summary>回收在手：己方手牌里有归根（本组唯一的「墓→手」入口）。</summary>
        public static bool ReturnInHand(GameCore core, Player me)
            => HandCopies(core, me, NameReturn) > 0;

        /// <summary>key 牌的「手外可用张数」（2026-12-04 用户口径）：**有回收在手时，元素池/墓地里的
        /// 同名 key 记作仍存在**——牺牲把元素池送墓、归根把墓地整批回手，池里那份只是绕了一圈，不算丢。
        /// 本条只对**终端**阿格洛斯生效：沃土/小精灵/归根必须从手牌打出，池里那份在本回合的固定序里
        /// 捞不回来（归根排在它们之后），仍按手牌计数。</summary>
        public static int KeyCopiesOutsideHand(GameCore core, Player me, string name)
        {
            if (name != NamePanther) return 0;
            if (!ReturnInHand(core, me)) return 0;
            return PoolCopies(core, me, name) + GraveCopies(core, me, name);
        }

        /// <summary>自方场上小精灵张数。</summary>
        public static int SpiritsOnField(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Count(c => c != null && c.IsAlive && NameOf(c) == NameSpirit);

        /// <summary>自方场上阿格洛斯张数。</summary>
        public static int AgrosOnField(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Count(c => c != null && c.IsAlive && NameOf(c) == NamePanther);

        // ===== keep 集 / 启动判据（原样提取） =====

        /// <summary>keep 集（「能不能进地」的唯一真源，原样提取自策略）：
        /// - T2/T1：2 小精灵 + 1 沃土 + 1 归根（留给 T4）
        /// - T4/T3：沃土 + 归根 + 2 小精灵（先手 T3 归根前只要 1 只；后手 T4 献前精灵可铺）
        /// - T6/T5：沃土 + 归根 + 2 小精灵（先手 T5 小精灵可铺）+ 1 阿格洛斯
        /// 其余回合（tScale ∉{1,3,5}）返回 null（无 keep 集）。
        /// 沃土优先保带「费用降低（绿）」指示物的那张。
        /// 2026-12-04：阿格洛斯那一档改为 `needA − KeyCopiesOutsideHand`——有归根在手时池/墓里的阿格洛斯
        /// 也算存在，手里的册子可以铺地（先手 T5 第 8 块地）。</summary>
        public static HashSet<Card> BuildKeepSet(GameCore core, Player me)
        {
            int t = TurnScale(core, me);
            bool first = ReferenceEquals(core.Player1, me);
            bool postReturn = GyCount(core, me) <= 1;
            int needS, needB, needR, needA;
            switch (t)
            {
                // T1/T2：2 精灵 + 沃土，归根留到下一段
                case 1: needS = 2; needB = 1; needR = 1; needA = 0; break;
                case 3:
                    needR = 1; needA = 0;
                    if (first)
                    {
                        // 先手 T3：归根前只要 1 精灵 + 1 沃土；归根后保 2 精灵 + 2 沃土
                        needS = postReturn ? 2 : 1;
                        needB = postReturn ? 2 : 1;
                    }
                    else
                    {
                        // 后手 T4：归根前精灵可铺（6 地要靠它们垫），归根后再保 2 精灵 + 1 沃土
                        needS = postReturn ? 2 : 0;
                        needB = 1;
                    }
                    break;
                case 5:
                    // 先手 T5：小精灵可铺（11 地的组成部分，T5 费余量为零）；后手 T6：要 2 只站场/减费。
                    needS = first ? 0 : 2;
                    needB = 1; needR = 1; needA = 1; break;
                default: return null;
            }
            var hand = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .Where(c => c != null).ToList();
            var keep = new HashSet<Card>();
            // 2026-12-04 用户口径：**有归根在手时，池/墓里的阿格洛斯记作仍存在**（KeyCopiesOutsideHand 单源），
            // 手里的同名册因此不必再留——放它去铺地（先手 T5 的第 8 块地就是靠这张铺出来的；
            // 池里那份被「牺牲 → 归根」捞回，费账不变）。needA 只减阿格洛斯，沃土/小精灵/归根仍按手牌计。
            int handNeedA = Math.Max(0, needA - KeyCopiesOutsideHand(core, me, NamePanther));
            foreach (var c in hand.Where(c => NameOf(c) == NameBloom)
                         .OrderByDescending(c => c.GetCounterCount(CounterRules.CostDownGreenCounter))
                         .Take(needB))
                keep.Add(c);
            foreach (var c in hand.Where(c => NameOf(c) == NameSpirit && !keep.Contains(c)).Take(needS))
                keep.Add(c);
            foreach (var c in hand.Where(c => NameOf(c) == NameReturn && !keep.Contains(c)).Take(needR))
                keep.Add(c);
            foreach (var c in hand.Where(c => NameOf(c) == NamePanther && !keep.Contains(c)).Take(handNeedA))
                keep.Add(c);
            return keep;
        }

        /// <summary>T2 启动项 key：2 小精灵 + 1 沃土在手（OpenT2 option 前置同源）。</summary>
        public static bool StartupKeyReady(GameCore core, Player me)
            => HandCopies(core, me, NameSpirit) >= 2
               && HandCopies(core, me, NameBloom) >= 1;

        /// <summary>M1 判别窗口（2026-12-07，判别闸开时用）：刻度 1 首决策、自己回合、池=0、
        /// 本回合未打沃土/未献——即「M1 可以开」的**时点**，不含 key 条件。
        /// 闸开时 key 不齐也要问，模型答「能」才有负样本（见 <see cref="M1JudgeGate"/>）。</summary>
        public static bool M1Window(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 1) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (TotalLands(core, me) != 0) return false;
            if (ReferenceEquals(BloomCastPlayer, me)
                && BloomCastTurn == core.TurnEngine.TurnNumber) return false;
            if (SacrificeCastTurn == core.TurnEngine.TurnNumber) return false;
            return true;
        }

        /// <summary>判别闸是否该问：闸开 + 没问过 + 在 M1 窗口。</summary>
        public static bool M1JudgeWanted(GameCore core, Player me)
            => M1JudgeGate && !M1JudgeAnswered && M1Window(core, me);

        /// <summary>M2 判别窗口（2026-12-07）：刻度 3（先手 T3 / 后手 T4）首决策、自己回合、
        /// 本回合未打沃土/未献。label 由 `GreenOptionExecutor.CanStart(ModeOpenT4)` 给——
        /// 窗口本身不含 key/可付性，key 不齐也问（负样本）。</summary>
        public static bool M2Window(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 3) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (ReferenceEquals(BloomCastPlayer, me)
                && BloomCastTurn == core.TurnEngine.TurnNumber) return false;
            if (SacrificeCastTurn == core.TurnEngine.TurnNumber) return false;
            return true;
        }

        /// <summary>M2 判别闸是否该问：闸开 + 没问过 + 在 M2 窗口。</summary>
        public static bool M2JudgeWanted(GameCore core, Player me)
            => M2JudgeGate && !M2JudgeAnswered && M2Window(core, me);

        /// <summary>分步编码 M1 决策节点（2026-12-05）：模型学"识别启动时刻"，不涉及执行细节。
        /// 返回 true = 现在由脚本 `GreenOptionExecutor.ExecuteM1Perfect` 完美执行 T1/T2 启动段
        /// （先手：落 1 地→精灵→献 1→精灵#2；后手：落 2 地→精灵×2→献 2→沃土）。
        ///
        /// 判据 = <see cref="M1Window"/> ∧ 起手 key 齐（2 精灵 + 沃土在手）。这是**旧路径**
        /// （判别闸关）的「行是否出现」条件；闸开时行在窗口内恒出现，key 只作**标签**
        /// （正确=key 齐时答开 / key 不齐时答不开），由 driver 的 m1-judge 段判对错。
        ///
        /// 「池必须为空」是执行段的结构前提（2026-12-05 晚补）：脚本启动线先由执行器铺
        /// 1~2 张**绿**地（LandColor 前 3 块锁绿）再下精灵；模型若先手铺过一张非绿地，
        /// 地牌槽（T1 cap 1 / T2 cap 2）被占掉，脚本再铺也凑不出 2 块绿 → 第二只精灵付不出。
        /// 旧路径「行在 = 选了一定可执行（CanStart 同源）」；闸开路径**故意不保证**——
        /// key 不齐时选中会被 CanStart 零改动拒绝（这就是负样本）。</summary>
        public static bool M1ShouldStart(GameCore core, Player me)
            => M1Window(core, me) && StartupKeyReady(core, me);

        /// <summary>T6 key：阿格洛斯在元素池里（Payoff option 的池侧材料判据同源）。
        /// 2026-12-04 用户口径：**有归根在手时，墓里的阿格洛斯也算存在**（归根把墓地整批回手）；
        /// 手牌那份仍不算——2026-12-01 实测「手里有阿格洛斯 + 归根」放宽会让固定线在弱局里空转，已回退。</summary>
        public static bool T6KeyReady(GameCore core, Player me)
            => HasPantherInPool(core, me)
               || (ReturnInHand(core, me) && HasPantherInGrave(core, me));

        /// <summary>牺牲技能张数上限（原样提取自策略 HeroSkillTargetCap）：
        /// tScale≤1 先手 1/后手 2；tScale==3 或 <7 全献（-1）；tScale≥7 按「归根+阿格洛斯费用缺口」算。</summary>
        public static int SacrificeCap(GameCore core, Player me)
        {
            int tScale = TurnScale(core, me);
            if (tScale <= 1) return ReferenceEquals(core.Player1, me) ? 1 : 2;
            if (tScale == 3) return -1;
            if (tScale < 7) return -1;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            int need = 0;
            foreach (var name in new[] { NameReturn, NamePanther })
            {
                var c = hand.FirstOrDefault(x => x != null && (x as IHasName)?.CardName == name);
                if (c != null) need += (int)Math.Ceiling(GameActions.GetCardCost(c, 0).Total);
            }
            if (need <= 0) return 1;
            int have = core.ElementPool.GetTotalAvailableMana(me);
            int shortfall = Math.Max(0, need - have);
            return Math.Max(1, shortfall);
        }

        /// <summary>铺地烧牌优先级（原样提取自策略 LandPriority——数字大先烧）：
        /// 先烧富余的成长件（沃土最多、其次萌芽），再烧小精灵；核心件按脚本口径值最高但
        /// 从不通过 keep/折叠闸（这里只作**非 key 候选内部**的排序）。</summary>
        public static float LandBurnPriority(GameCore core, Player me, Card card)
        {
            string name = NameOf(card);
            if (name == null) return 0f;
            if (CoreNames.Contains(name)) return 3000f;
            int copies = HandCopies(core, me, name);
            if (name == NameBloom) return 2200f + copies;
            if (name == NameSprout) return 1800f + copies;
            if (name == NameSpirit) return 1600f + copies;
            return 500f + copies;
        }

        /// <summary>铺地锁色（原样提取自策略 LandColorChoice）：阿格洛斯/枯木守卫当「未知地」必须锁绿；
        /// 绿地够 3 块后补灰（null=缺省主色）。</summary>
        public static ManaType? LandColor(GameCore core, Player me, Card card)
        {
            if (NameOf(card) == NameWitheredGuard || NameOf(card) == NamePanther)
                return ManaType.Green;
            return CountLands(core, me, ManaType.Green) < 3 ? ManaType.Green : (ManaType?)null;
        }

        // ===== v24 新判据（观测 g[100..107]、v25 起 g[102..109] / 铺地折叠 / key 严重度） =====

        public const int PhaseT2 = 0;      // g[100]（v25：g[102]）：tScale==1（先手全局 1 / 后手全局 2）
        public const int PhaseT4 = 1;      // g[101]（v25：g[103]）：tScale==3
        public const int PhaseT5T6 = 2;    // g[102]（v25：g[104]）：tScale==5（先手 T5 / 后手 T6 兑现窗）
        public const int PhaseFree = 3;    // g[103]（v25：g[105]）：自由段

        /// <summary>计划相位（v24 观测 g[100..103] one-hot，v25 起 g[102..105]）：刻度与脚本固定段激活逐值对齐
        /// （策略 ForcePlayCard 的 turn==1/3/5 三个固定分支）；非循环卡组恒自由段。</summary>
        public static int PlanPhase(GameCore core, Player me)
        {
            if (!IsLoopDeck(core, me)) return PhaseFree;
            switch (TurnScale(core, me))
            {
                case 1: return PhaseT2;
                case 3: return PhaseT4;
                case 5: return PhaseT5T6;
                default: return PhaseFree;
            }
        }

        /// <summary>折叠意义下的 key（v24 铺地折叠）：当前段 keep 集内的卡，或手里**最后一张**归根/阿格洛斯——
        /// 这些卡保留逐张铺地行（「烧不烧、烧哪一张 key」由模型决定）；macro 行挑牌永远排除它们。</summary>
        public static bool IsKeyForLandFold(GameCore core, Player me, Card card, HashSet<Card> keep)
        {
            if (card == null) return false;
            if (keep != null && keep.Contains(card)) return true;
            string name = NameOf(card);
            if (name != NameReturn && name != NamePanther) return false;
            return HandCopies(core, me, name) <= 1;
        }

        /// <summary>key 烧牌严重度（动作特征 [8]，v24）：
        /// 2 = 烧手里**最后一张**归根/阿格洛斯（P1 最小 key mask 的保护对象，退火最先解禁的对象）；
        /// 1 = 烧当前段 keep 集内的 key；0 = 非 key；非逐张铺地行（含 macro）由 BuildFeatures 写 -1。
        /// Python 侧三段退火按本值分档禁行（0-50k 禁 ==2；50k-100k 禁 ≥1；之后线性放开）。</summary>
        public static int KeyBurnSeverity(GameCore core, Player me, Card card, HashSet<Card> keep)
        {
            if (card == null) return 0;
            string name = NameOf(card);
            if ((name == NameReturn || name == NamePanther) && HandCopies(core, me, name) <= 1) return 2;
            return keep != null && keep.Contains(card) ? 1 : 0;
        }

        // ===== P0 引导 / P7 弃牌保留（2026-12-04 晚，§16 问题清单） =====

        /// <summary>P0 引导判据（2026-12-04）：绿 T5 窗口是否该把「沃土」摆到模型面前。
        /// 只在**刻度 5 的第一动作**生效（先手全局 T5 / 后手全局 T6），且同时满足：
        /// 循环卡组、地 &lt; 11、手里有沃土、本回合还没打过沃土（同回合第二张不强制——6 费要留给归根）。
        /// 附：本判据只决定「引导期把沃土首步露出来」，退火（GuideMode=0）后回到全表。
        /// 2026-12-06：GuideMode=3（只教 M1/M2）时**不**做 T5 引导——M3 交给模型自己学。</summary>
        public static bool BloomGuideWanted(GameCore core, Player me)
        {
            if (GuideMode != 1 && GuideMode != 2) return false;
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 5) return false;
            bool dbg = Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1";
            if (TotalLands(core, me) >= LandTarget)
            {
                if (dbg) Console.WriteLine($"[green-guide-skip] lands={TotalLands(core, me)}>=11");
                return false;
            }
            int bloom = HandCopies(core, me, NameBloom);
            if (bloom <= 0)
            {
                if (dbg)
                {
                    var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
                    var names = string.Join(",", hand.Where(c => c != null).Select(NameOf));
                    Console.WriteLine($"[green-guide-skip] no-bloom t={TurnScale(core, me)} hand=[{names}]");
                }
                return false;
            }
            if (ReferenceEquals(BloomCastPlayer, me) && BloomCastTurn == core.TurnEngine.TurnNumber)
            {
                if (dbg) Console.WriteLine($"[green-guide-skip] bloom-cast-this-turn bloom={bloom}");
                return false;
            }
            return true;
        }

        /// <summary>P0 引导·第二段（2026-12-04 晚，GuideMode≥2）：沃土已打、池地 &lt; 11、cap 还有余量
        /// → 这一段只该**铺地**（把池从 9 垫到 11；10 池先献 = 2L−6 = 14 &lt; 15）。
        /// 只在刻度 5 生效；与 BloomGuideWanted 互斥（后者要求「本回合还没打沃土」）。
        /// 2026-12-05：覆盖「合并行（牺牲+归根）已打」的回收后铺地段——P2 T6 没有沃土，
        /// 只靠 bloomCast 判会让后手回收后完全没人引导铺地。
        /// 另修两处：裸牺牲后池 0 且没归根时不许强制铺地（否则把最后一张归根铺成地）；
        /// 先归根没献（池 &gt; 0）也不强制铺地（P6 已知形态，交给塑形，不在这里放大）。</summary>
        public static bool BloomLayGuideWanted(GameCore core, Player me)
        {
            // 2026-12-06：只在 GuideMode=2（全程引导）生效；GuideMode=3 = 只教 M1/M2，T5 不引导。
            if (GuideMode != 2) return false;
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 5) return false;
            if (TotalLands(core, me) >= LandTarget) return false;
            int turn = core.TurnEngine.TurnNumber;
            bool bloomCast = ReferenceEquals(BloomCastPlayer, me) && BloomCastTurn == turn;
            bool returnCast = ReferenceEquals(ReturnCastPlayer, me) && ReturnCastTurn == turn;
            bool sacCast = SacrificeCastTurn == turn;
            if (!bloomCast && !returnCast) return false;              // 还没开链：不引导
            if (returnCast && !sacCast) return false;                 // pre-return：不强制铺地
            // 2026-12-05 修（T5 裸牺牲后把归根当土地铺掉）：池已清空且本回合还没归根时，
            // 这一段的「只露铺地行」会把手里唯一一张归根铺进地牌池（实测 24/44 次裸牺牲后照铺归根，
            // 献掉的 11 张再也回不来，T5 必空）→ 先回全表，让「牺牲 → 归根」这对动作能成立。
            if (TotalLands(core, me) == 0 && !returnCast) return false;
            return core.ElementPool.GetLandCap(me) > TotalLands(core, me);
        }

        /// <summary>P0 引导·第三段（2026-12-05）：T5 窗口先强制「牺牲」这一动作。
        /// 理由：牺牲（HeroSkill）与合并行同时可出时，策略会把动作对拆开——先献后铺地/先归根后献都必空
        /// （§16 P6；旧日志 24/44 裸牺牲后把归根铺成地）。**不露合并行**——合并行在池 10 被引擎
        /// Rejected（§19.2 断点②：献了但归根没在一次 Apply 内结算），裸牺牲 + 下一次决策的归根行才可靠。
        /// 判据：刻度 5 ∧ 归根在手 ∧ 本回合还没归根 ∧ 池地够献（先手 11 / 后手 10）。
        /// 本段只在牺牲行存在时生效；不在表里（无材料/被闸）→ 回全表。</summary>
        public static bool SacrificeGuideWanted(GameCore core, Player me)
        {
            // 2026-12-06：只在 GuideMode=2 生效；GuideMode=3（只教 M1/M2）时 T5 献祭不引导。
            if (GuideMode != 2) return false;
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 5) return false;
            if (!ReturnInHand(core, me)) return false;
            if (ReferenceEquals(ReturnCastPlayer, me)
                && ReturnCastTurn == core.TurnEngine.TurnNumber) return false;
            if (SacrificeCastTurn == core.TurnEngine.TurnNumber) return false; // 本回合已献过：不再引导第二次
            int need = ReferenceEquals(core.Player1, me) ? 11 : 10;
            return TotalLands(core, me) >= need;
        }

        /// <summary>P0 引导·M1 段（2026-12-05）：刻度 1（先手 T1 / 后手 T2）把 M1 option 摆到模型面前。
        /// M1 的固定线（先手：1 地→精灵→献 1→精灵#2；后手：2 地→精灵×2→献 2→沃土）由
        /// `GreenOptionExecutor.ExecuteM1Perfect` 整段执行；模型只决定「点不点」。
        /// 判据与 M1 option 行同源（`M1ShouldStart`）——引导期只收表，不改行是否存在。</summary>
        public static bool M1GuideWanted(GameCore core, Player me)
        {
            if (GuideMode < 2) return false;
            return M1ShouldStart(core, me);
        }

        /// <summary>P0 引导·M2 段（2026-12-05）：刻度 3（先手 T3 / 后手 T4）把 OpenT4 宏摆到模型面前。
        /// M3 段靠四段引导把操作压到 5~6 步；M2 段同理——T3/T4 的整段（铺到 3/6 → 沃土#2 → 精灵 →
        /// 献 → 归根 → 回铺 → 沃土#3）由 OpenT4 一个 option 代跑，模型只决定「点不点」。
        /// 判据：刻度 3 ∧ 自己回合 ∧ 本回合未打沃土/未献（宏的第一步/献都还没发生）。
        /// 只负责判「该不该收表」；option 行是否存在由 LegalActionEnumerator 查（CanStart 同源）。</summary>
        public static bool OpenT4GuideWanted(GameCore core, Player me)
        {
            if (GuideMode < 2) return false;
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            if (TurnScale(core, me) != 3) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (ReferenceEquals(BloomCastPlayer, me)
                && BloomCastTurn == core.TurnEngine.TurnNumber) return false;
            if (SacrificeCastTurn == core.TurnEngine.TurnNumber) return false;
            return true;
        }

        /// <summary>P0 引导·第四段（2026-12-05）：裸牺牲后（池已清空）、本回合还没归根 → 只露归根行。
        /// 这是「牺牲 + 归根」动作对的第二半；池 0 时没有别的正收益动作，强制归根把献掉的池牌整批捞回。
        /// 归根已打 / 付不出 → 本段不生效、回全表。</summary>
        public static bool ReturnGuideWanted(GameCore core, Player me)
        {
            // 2026-12-06：GuideMode=2 全段引导；GuideMode=3（只教 M1/M2）只保留**刻度 3 的补归根**
            // （M2 的 OpenT4 段中献完但归根失败时的兜底），T5 的归根不引导（M3 交模型）。
            if (GuideMode != 2
                && !(GuideMode == 3 && core?.TurnEngine != null && TurnScale(core, me) == 3))
                return false;
            if (core?.TurnEngine == null || me == null) return false;
            if (!IsLoopDeck(core, me)) return false;
            // 2026-12-05：刻度 3 也要（M2 的 OpenT4 在段中献完但归根失败时，靠这段把归根补上）；
            // 刻度 5 是原 M3 的四段之一。
            int ts = TurnScale(core, me);
            if (ts != 3 && ts != 5) return false;
            // 2026-12-05：只在**自己回合**引导——响应窗可能在对手回合停下（池 0/归根在手），
            // 那时强制打归根是错的动作（不是「牺牲后回收」的语义）。
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (TotalLands(core, me) != 0) return false;
            if (!ReturnInHand(core, me)) return false;
            return !(ReferenceEquals(ReturnCastPlayer, me)
                     && ReturnCastTurn == core.TurnEngine.TurnNumber);
        }

        /// <summary>P7（2026-12-04）：手牌上限弃牌的「保留」判据（与 keep 集单源）。
        /// 手牌超上限时优先弃非保留牌；保留 = 当前段 keep 集 ∪ 任意沃土（地牌上限 +2 的唯一来源）
        /// ∪ 手里最后一张归根/阿格洛斯。非「永不可弃」——非保留牌不够张数时仍会露出保留行兜底。</summary>
        public static bool IsHandKeepForDiscard(GameCore core, Player me, Card card, HashSet<Card> keep)
        {
            if (card == null) return false;
            if (keep != null && keep.Contains(card)) return true;
            string name = NameOf(card);
            if (name == NameBloom) return true;
            if (name == NameReturn || name == NamePanther) return HandCopies(core, me, name) <= 1;
            return false;
        }
    }
}
