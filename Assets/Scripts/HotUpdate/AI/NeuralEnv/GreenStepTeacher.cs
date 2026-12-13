using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>M3 单步教师的「下一步」档（2026-12-10）。None=无步可教（给 -1）；
    /// 其余 = setup 链上的一个图元：Bloom 沃土 / Lay 铺地（献前垫到地牌上限、归根后回铺）/
    /// Sacrifice 全献 / Return 归根 / Panther 直接出阿格洛斯 / Spirit 先出小精灵（−2 落阿格洛斯）。
    /// 引导档 GuideMode=4 按「教师下一步的档」收表（LegalActionEnumerator.ApplyGreenM3Guide），
    /// 所以档名同时是引导段的段名。</summary>
    public enum GreenM3Step { None = 0, Bloom, Lay, Sacrifice, Return, Panther, Spirit }

    /// <summary>P2 单步教师（2026-12-07，docs/绿预组策略执行.md §4.2；原《绿预组_P2_单步教师_20261207》，协议细节只在旧文，2026-12-13 并入，旧文全文在提交 `84f17de5`）：
    /// 把 P1 的「脚本代跑 M1/M2」换成**单步教师**——模型逐步执行，教师只给「路线下一步」的
    /// 动作表行下标（CE 标签），不代执行。基本半无教师、模型 RL。
    ///
    /// 设计要点（计划 §1）：
    /// · **只规划、不 Apply**：返回当前 legal.Actions 里的行下标；行匹配失败 → row=-1 +
    ///   why 诊断串，**不是**「判不能开」（路线 key 已由 P1 一次判过，这里不再判）。
    /// · **状态全部从 GameCore/GreenPlan 派生**，不另存阶段计数器——模型偏离时状态不在线上，
    ///   自然给 -1；不做第二次 key 判断。
    /// · M1/M2 步序**镜像执行器固定线**（GreenOptionExecutor.ExecuteM1Perfect / ApplyOpenT4
    ///   同序同目标）：选牌/锁色/献序/折扣落点全部复用执行器的 internal 选择器单源——
    ///   教师的「下一步」= 执行器在同局面会做的那个图元。
    /// · **严格匹配、绝不近似**（计划 §1.4/§5「教错比不教更糟」）：想要的动作在表里没有
    ///   精确行（例：献 1 只有「全献」宏提交行）→ -1，why 记原因。
    ///
    /// 路线覆盖：M1（刻度 1：先手 落1地→精灵→献1→精灵#2 / 后手 落2地→精灵×2→献2→沃土）+
    /// M2（刻度 3：先手 铺3→沃土→[精灵]→全献→归根→铺5→沃土#3 / 后手 铺6→沃土#2→全献→
    /// 归根→铺8→沃土#3）。
    ///
    /// **M3（2026-12-10 追加，两段课程 + 对照臂；入口 <see cref="TryNextM3"/>）**：刻度 ≥5 的
    /// 「垫地 → 沃土 → 垫地 → 献 → 归根 → 回铺 → 阿格洛斯 / 精灵 −2 → 阿格洛斯」逐步给 CE 标签。M1/M2 段
    /// （<see cref="TryNextRow"/>，2026-12-07 P2）自 P1 final 起无调用方、保留不动；M3 段与它并列、
    /// 各走各的窗口。M3 段的边界（用户 2026-12-09 口径「M3 不照抄脚本、硬抄会压模型上限」的回应）：
    /// 只教 setup 链到阿格洛斯落地为止，**落地后的打法一步不教**（场上已有阿格洛斯即无步）；
    /// 每一步都从局面派生并带可完成性闸，匹配不上给 -1（宁缺毋错）。
    ///
    /// 拾取/目标步（计划 §1.3，M1/M2 段）：精灵「专一」减费目标=沃土的 PlayCard 行自带 Targets（单步
    /// 直发行，不开闸）；献祭目标在 macro 表下是「全选提交行」（PickMode=1）——只在
    /// **自动补全集合 == 教师想要的集合**时才教（M2 全献满足；M1 献 1/献 2 不满足 → -1，
    /// 宁缺毋错）。TargetPickGate 挂起（step 模式）时走拾取分支：按教师集合选剩余候选行。
    /// 其它教师不认识的响应/拾取 → -1，模型自由选。</summary>
    public static class GreenStepTeacher
    {
        /// <summary>路线内判定（计划 §1.1：RouteActive ∧ 自己回合 ∧ 刻度∈{1,3} ∧ 线未走完）。
        /// driver 用它数 _teacherSteps（命中率的分母）。线走完的派生口径：
        /// M1 = 执行器端态 M1EndStateOk（先手 精灵站场+墓≥1 / 后手 沃土已结算）；
        /// M2 = 归根已打 ∧ 尾段完成——归根未打=中段恒在线；归根已打后看尾段（铺到 5/8
        /// ∧ 沃土#3 已无步可教：手里沃土付不出也垫不了折）。不用「本回合已打沃土」判
        /// （M2 同回合打两张沃土，判不出 #3 是否落地）。</summary>
        public static bool RouteStepWindow(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || me == null) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            int t = GreenPlan.TurnScale(core, me);
            if (t == 1) return !GreenOptionExecutor.M1EndStateOk(core, me);
            if (t == 3)
            {
                bool returnCast = ReferenceEquals(GreenPlan.ReturnCastPlayer, me)
                    && GreenPlan.ReturnCastTurn == core.TurnEngine.TurnNumber;
                if (!returnCast) return true; // 归根未打：线必在中段
                int target = ReferenceEquals(core.Player1, me) ? 5 : 8;
                if (GreenPlan.TotalLands(core, me) < target) return true; // 尾段铺地未完
                // 尾段铺完：沃土#3 还教得动（付得出全价 / 付不出有精灵垫折）= 线未走完
                int bloomHand = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom);
                int spiritHand = GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit);
                return bloomHand > 0 && (HasCastableBloom(core, me) || spiritHand > 0);
            }
            return false;
        }

        /// <summary>教师主入口（计划 §1.1 契约）：只在路线内返回 true 并给 row（legal.Actions
        /// 下标）；why=诊断串（行匹配失败的原因——不是「判不能开」）。</summary>
        public static bool TryNextRow(GameCore core, Player me, LegalActionEnumerator legal,
            out int row, out string why)
        {
            row = -1;
            why = null;
            if (core?.TurnEngine == null || me == null || legal == null) { why = "null"; return false; }
            if (!GreenPlan.RouteActive) { why = "route-off"; return false; }
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) { why = "opp-turn"; return false; }
            int t = GreenPlan.TurnScale(core, me);

            // 拾取步分支（计划 §1.3）：TargetPickGate 挂起时表=闸内候选行/提交行
            if (TargetPickGate.HasPending) return TryPickStepRow(core, me, legal, out row, out why);

            if (t == 1 && !GreenOptionExecutor.M1EndStateOk(core, me))
                return TryM1Row(core, me, legal, out row, out why);
            if (t == 3)
                return TryM2Row(core, me, legal, out row, out why);
            why = "window-closed"; // 刻度外 / 线已走完 / 已偏离
            return false;
        }

        // ===================================================== M1（刻度 1） =====

        /// <summary>M1 状态机（镜像 ExecuteM1FirstPlayer / ExecuteM1SecondPlayer）：
        /// 先手 落1地→精灵→献1→精灵#2；后手 落2地→精灵×2→献2→沃土。</summary>
        private static bool TryM1Row(GameCore core, Player me, LegalActionEnumerator legal,
            out int row, out string why)
        {
            bool first = ReferenceEquals(core.Player1, me);
            int lands = GreenPlan.TotalLands(core, me);
            int gy = GreenPlan.GyCount(core, me);
            int spirits = GreenPlan.SpiritsOnField(core, me);
            // 后手「已打出精灵」= 站场 + 墓地精灵（献掉的算已打出——计划 §1.2 口径）
            int playedSpirits = spirits + GreenPlan.GraveCopies(core, me, GreenPlan.NameSpirit);
            bool bloomCastThisTurn = ReferenceEquals(GreenPlan.BloomCastPlayer, me)
                && GreenPlan.BloomCastTurn == core.TurnEngine.TurnNumber;

            if (first)
            {
                if (lands < 1) return LandRow(core, me, legal, 1, M1Retain(core, me), null, out row, out why);
                if (gy == 0 && spirits == 0)
                    return CastRow(core, me, legal, GreenPlan.NameSpirit, GreenPlan.NameBloom, "m1:spirit1", out row, out why);
                // 献前守恒闸（执行器 M1P1:guard:spirit2 同款）：献 1 后精灵#2 付不起 → 不教这一步
                if (gy == 0 && spirits >= 1
                    && GreenOptionExecutor.AffordableAfterSacrifice(core, me, GreenPlan.NameSpirit, 1,
                        sacCands: GreenOptionExecutor.M1SacrificeCandidates(core, me)))
                    return SacrificeRow(core, me, legal, 1, "m1:sac1", out row, out why);
                if (gy >= 1 && spirits == 0)
                    return CastRow(core, me, legal, GreenPlan.NameSpirit, GreenPlan.NameBloom, "m1:spirit2", out row, out why);
            }
            else
            {
                if (lands < 2) return LandRow(core, me, legal, 2, M1Retain(core, me), null, out row, out why);
                if (playedSpirits < 2)
                    return CastRow(core, me, legal, GreenPlan.NameSpirit, GreenPlan.NameBloom, "m1:spirit", out row, out why);
                // 献前守恒闸（执行器 M1P2:guard:bloom 同款）：献 2 后沃土付不起 → 不教这一步
                if (gy == 0 && playedSpirits >= 2
                    && GreenOptionExecutor.AffordableAfterSacrifice(core, me, GreenPlan.NameBloom, 2,
                        sacCands: GreenOptionExecutor.M1SacrificeCandidates(core, me)))
                    return SacrificeRow(core, me, legal, 2, "m1:sac2", out row, out why);
                if (gy >= 1 && !bloomCastThisTurn)
                    return CastRow(core, me, legal, GreenPlan.NameBloom, null, "m1:bloom", out row, out why);
            }
            row = -1; why = "m1:no-step";
            return false;
        }

        // ===================================================== M2（刻度 3） =====

        /// <summary>M2 状态机（镜像 ApplyOpenT4）：
        /// 先手 铺3→沃土#2→[精灵(−2 给归根/沃土)]→全献→归根→铺5→沃土#3（付不出时精灵垫折再沃土）；
        /// 后手 铺6→沃土#2→全献→归根→铺8→沃土#3。</summary>
        private static bool TryM2Row(GameCore core, Player me, LegalActionEnumerator legal,
            out int row, out string why)
        {
            bool first = ReferenceEquals(core.Player1, me);
            int turn = core.TurnEngine.TurnNumber;
            int lands = GreenPlan.TotalLands(core, me);
            bool bloomCastThisTurn = ReferenceEquals(GreenPlan.BloomCastPlayer, me)
                && GreenPlan.BloomCastTurn == turn;
            bool sacCastThisTurn = GreenPlan.SacrificeCastTurn == turn;
            bool returnCastThisTurn = ReferenceEquals(GreenPlan.ReturnCastPlayer, me)
                && GreenPlan.ReturnCastTurn == turn;
            int bloomHand = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom);
            int spiritHand = GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit);
            int returnHand = GreenPlan.HandCopies(core, me, GreenPlan.NameReturn);

            if (first)
            {
                // 段1：铺到 3（keep 沃土3/归根2/精灵3，锁 6 绿账单）
                if (lands < 3 && !bloomCastThisTurn)
                    return LandRow(core, me, legal, 3, M2Retain(first ? 3 : 2, 2, 3), GreenBill(6), out row, out why);
                // 段2：沃土#2（无折扣目标——执行器 T4P1:bloom1 同款）
                if (!bloomCastThisTurn && bloomHand > 0)
                    return CastRow(core, me, legal, GreenPlan.NameBloom, null, "m2:bloom1", out row, out why);
                // 段3：精灵 −2（落点=归根优先，无归根给沃土——执行器同款条件步；**只教一只**：
                // 执行器 T3 只打 1 只（§10.2：精灵留手给 T5 的 −2 载体），用「场+墓精灵数
                // 回到 M1 基线 2」防重触发——M1 收尾恰为 2，打过本步=3）
                int spiritTotal = GreenPlan.SpiritsOnField(core, me)
                    + GreenPlan.GraveCopies(core, me, GreenPlan.NameSpirit);
                if (spiritHand > 0 && !sacCastThisTurn && spiritTotal <= 2)
                    return CastRow(core, me, legal, GreenPlan.NameSpirit,
                        returnHand > 0 ? GreenPlan.NameReturn : GreenPlan.NameBloom, "m2:spirit", out row, out why);
                // 段4：全献（guard=AffordableAfterSacrifice(归根, 全献, 精灵折)——执行器同款；
                // 闸不过=执行器会在此中止，教师同样不教这一步）
                if (!sacCastThisTurn
                    && GreenOptionExecutor.AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: true))
                    return SacrificeRow(core, me, legal, -1, "m2:sac", out row, out why);
                // 段5：归根
                if (!returnCastThisTurn && returnHand > 0)
                    return CastRow(core, me, legal, GreenPlan.NameReturn, null, "m2:return", out row, out why);
                // 段6：铺到 5（keep 沃土1/归根1/精灵2，锁 6 绿）
                if (returnCastThisTurn && lands < 5)
                    return LandRow(core, me, legal, 5, M2Retain(1, 1, 2), GreenBill(6), out row, out why);
                // 段7：沃土#3（全价付不出→精灵垫折，垫完再沃土——执行器回退分支同序）
                if (returnCastThisTurn && bloomHand > 0)
                {
                    if (HasCastableBloom(core, me))
                        return CastRow(core, me, legal, GreenPlan.NameBloom, null, "m2:bloom3", out row, out why);
                    if (spiritHand > 0)
                        return CastRow(core, me, legal, GreenPlan.NameSpirit, GreenPlan.NameBloom, "m2:gap-spirit", out row, out why);
                }
            }
            else
            {
                // 段1：铺到 6（keep 沃土2/归根1/精灵2，锁 6 绿）
                if (lands < 6 && !bloomCastThisTurn)
                    return LandRow(core, me, legal, 6, M2Retain(2, 1, 2), GreenBill(6), out row, out why);
                // 段2：沃土#2
                if (!bloomCastThisTurn && bloomHand > 0)
                    return CastRow(core, me, legal, GreenPlan.NameBloom, null, "m2:bloom2", out row, out why);
                // 段3：全献（guard 同先手——执行器 T4P2:guard:return 同款）
                if (!sacCastThisTurn
                    && GreenOptionExecutor.AffordableAfterSacrifice(core, me, GreenPlan.NameReturn, -1, spiritDiscount: true))
                    return SacrificeRow(core, me, legal, -1, "m2:sac", out row, out why);
                // 段4：归根
                if (!returnCastThisTurn && returnHand > 0)
                    return CastRow(core, me, legal, GreenPlan.NameReturn, null, "m2:return", out row, out why);
                // 段5：铺到 8（keep 沃土1/归根1/精灵2，锁 6 绿）
                if (returnCastThisTurn && lands < 8)
                    return LandRow(core, me, legal, 8, M2Retain(1, 1, 2), GreenBill(6), out row, out why);
                // 段6：沃土#3
                if (returnCastThisTurn && bloomHand > 0)
                    return CastRow(core, me, legal, GreenPlan.NameBloom, null, "m2:bloom3", out row, out why);
            }
            row = -1; why = "m2:no-step";
            return false;
        }

        // ===================================================== 图元 → 行 =====

        /// <summary>图元·铺地（LayLandsTo 单图元版）：选牌/锁色用执行器同源选择器；
        /// 非关键卡在折叠表下只有 macro 色行（Card=null/PickMode=3）——教师教「该色 macro 行」，
        /// 选哪张由引擎按同一优先级挑。无可烧（PickBurnCard=null）= 该图元尽力跳过（执行器
        /// LayLandsTo 同语义「不因未达目标判失败」）→ 回 no-step 交上层判线态。</summary>
        private static bool LandRow(GameCore core, Player me, LegalActionEnumerator legal,
            int target, Dictionary<string, int> retain, Dictionary<ManaType, int> coverBill,
            out int row, out string why)
        {
            row = -1;
            var pick = GreenOptionExecutor.PickBurnCard(core, me, retain, coverBill);
            if (pick == null) { why = "lay:no-pick"; return false; }
            // 2026-12-10 M2 课程修（对拍实测 21 次 lay:row-missing:color=Green）：macro 色行只折叠
            // **非 key** 牌；执行器 PickBurnCard 在 key 预算富余时会挑到 key（沃土/归根/阿格洛斯），
            // 表里没有对应 macro 行。这种 pick 换成引擎的 fold 挑牌（与 macro 行 Apply 同一函数）。
            if (GreenPlan.IsKeyForLandFold(core, me, pick, null))
            {
                pick = LegalActionEnumerator.PickLandFoldCard(core, me);
                if (pick == null) { why = "lay:key-only"; return false; }
            }
            var color = GreenOptionExecutor.PickLandColor(core, me, pick, coverBill);
            if (!color.HasValue) { why = "lay:no-color"; return false; }
            var want = new TideAction
            {
                Type = TideActionType.PlayLand,
                Card = null,                 // macro 铺地行（PickMode=3）：引擎按优先级挑牌
                ModeIndex = (int)color.Value,
                PickMode = 3,
            };
            row = LegalActionEnumerator.FindRowIndex(legal.Actions, want);
            if (row < 0)
            {
                // 兜底：折叠表在少数局面不出该色 macro 行 → 退到该卡的逐张铺地行（同卡同色）。
                var perCard = new TideAction
                {
                    Type = TideActionType.PlayLand,
                    Card = pick,
                    ModeIndex = (int)color.Value,
                    PickMode = 0,
                };
                row = LegalActionEnumerator.FindRowIndex(legal.Actions, perCard);
            }
            why = row >= 0 ? null : $"lay:row-missing:color={color.Value}";
            return row >= 0;
        }

        /// <summary>图元·按名打手牌（Cast 的选册口径：同名取「折扣层最多 ∧ CanAffordCast」那册）；
        /// discountTo=小精灵「专一」减费落点（取同名第一册——执行器 Cast 同口径）。
        /// 行=PlayCard(Card=选册, Targets=[折扣目标] 或 null)；表里没有精确行 → -1。</summary>
        private static bool CastRow(GameCore core, Player me, LegalActionEnumerator legal,
            string name, string discountTo, string where, out int row, out string why)
        {
            row = -1;
            var card = CastPick(core, me, name);
            if (card == null) { why = $"{where}:no-card"; return false; }
            List<Entity> targets = null;
            if (discountTo != null)
            {
                var disc = FirstHandCopy(core, me, discountTo);
                if (disc != null) targets = new List<Entity> { disc };
                // 目标卡不在手（已打出/被烧）：执行器 Cast 会带 null 目标硬打（引擎自选落点）——
                // 教师同样教无目标行；落点偏差由对拍暴露。
            }
            var want = new TideAction
            {
                Type = TideActionType.PlayCard,
                Card = card,
                ModeIndex = 0,
                Targets = targets,
            };
            row = LegalActionEnumerator.FindRowIndex(legal.Actions, want);
            why = row >= 0 ? null : $"{where}:row-missing";
            return row >= 0;
        }

        /// <summary>图元·牺牲（Sacrifice 的行匹配版）：教师想要的 = M1 时 **场上刚放下去的生物**
        /// （M1SacrificeCandidates 前 cap；cap=1/2），M2 全献 = OrderedSacrificeCandidates（cap=-1）。
        /// 表内 HeroSkill 行三种形态：
        /// ① Targets=显式集合 → 集合相等才收；
        /// ② macro 提交行（PickMode=1/Targets=null/PickPlan≠null）→ 自动补全=**全部**候选，
        ///    只在「想要的集合 == 计划候选集合」时收（M2 全献成立；M1 献 1/2 需要 step 行/pick 分支）；
        /// ③ 其它（空 default 行等）→ -1。绝不近似（计划 §1.4）。</summary>
        private static bool SacrificeRow(GameCore core, Player me, LegalActionEnumerator legal,
            int cap, string where, out int row, out string why)
        {
            row = -1;
            // M1 献 1/2：只能献场上刚放下去的生物；M2 全献：宽表（含池/元素区）。
            var desired = cap > 0
                ? GreenOptionExecutor.M1SacrificeCandidates(core, me)
                : GreenOptionExecutor.OrderedSacrificeCandidates(core, me);
            if (desired.Count == 0) { why = $"{where}:no-cands"; return false; }
            var wantSet = new HashSet<Entity>(cap < 0 ? desired : desired.Take(cap));

            for (int i = 0; i < legal.Actions.Count; i++)
            {
                var a = legal.Actions[i];
                if (a.Type != TideActionType.HeroSkill) continue;
                // ① 显式目标集合：逐元素同引用、个数一致（顺序无关）
                if (a.Targets != null && a.Targets.Count > 0)
                {
                    if (a.Targets.Count == wantSet.Count && a.Targets.All(wantSet.Contains))
                    { row = i; why = null; return true; }
                    continue;
                }
                // ② macro 提交行：自动补全集合 == 教师想要集合才收（全献档）
                if (a.PickMode == 1 && a.PickPlan != null)
                {
                    var auto = new HashSet<Entity>();
                    foreach (var s in a.PickPlan.Specs)
                    {
                        if (s.Kind == TargetPickPlan.SpecKind.Forced)
                        {
                            if (s.ForcedTargets != null) auto.UnionWith(s.ForcedTargets);
                            continue;
                        }
                        if (s.Candidates != null) auto.UnionWith(s.Candidates); // macro 自动补全=全选
                    }
                    if (auto.SetEquals(wantSet)) { row = i; why = null; return true; }
                    continue;
                }
            }
            why = cap < 0 ? $"{where}:macro-set-mismatch" : $"{where}:subset-unsupported(cap={cap})";
            return false;
        }

        /// <summary>拾取步分支（计划 §1.3；macro 缺省下牺牲提交行在同一步自动完成，本分支只在
        /// step 模式/多步计划开闸时到达）：当前 spec 是牺牲（Variable）→ 按教师集合选**剩余**
        /// desired 候选行；desired 已全部在手 → 提交行（已选集合须恰=desired）。其它计划 → -1。</summary>
        private static bool TryPickStepRow(GameCore core, Player me, LegalActionEnumerator legal,
            out int row, out string why)
        {
            row = -1;
            var plan = TargetPickGate.PendingPlan;
            int cur = TargetPickGate.CurrentSpecIndex;
            if (plan == null || cur < 0) { why = "gate:closed"; return false; }
            var spec = plan.Specs[cur];
            if (!spec.Variable) { why = "gate:non-variable"; return false; }

            // 教师想要的牺牲集合（刻度 1=献 1/2，只献场上刚放下去的生物；刻度 3=全献宽表）
            int t = GreenPlan.TurnScale(core, me);
            int cap;
            if (t == 1) cap = ReferenceEquals(core.Player1, me) ? 1 : 2;
            else if (t == 3) cap = -1;
            else { why = "gate:scale"; return false; }
            var desired = t == 1
                ? GreenOptionExecutor.M1SacrificeCandidates(core, me)
                : GreenOptionExecutor.OrderedSacrificeCandidates(core, me);
            var wantSet = new HashSet<Entity>(cap < 0 ? desired : desired.Take(cap));

            // 剩余 desired 里挑一个（CanonicalSoFar 提交时按候选序重排，先选哪个不影响结算序）
            for (int i = 0; i < legal.Actions.Count; i++)
            {
                var a = legal.Actions[i];
                if (a.PickMode != 2) continue;
                if (a.PicksRemaining == 0)
                {
                    // 提交行：已选集合恰=desired → 教提交
                    var sofar = a.Targets != null ? new HashSet<Entity>(a.Targets) : new HashSet<Entity>();
                    if (sofar.SetEquals(wantSet)) { row = i; why = null; return true; }
                    continue;
                }
                var cand = a.Targets != null && a.Targets.Count > 0 ? a.Targets[0] : null;
                if (cand != null && wantSet.Contains(cand) && !TargetPickGate.AlreadyPicked(cur, cand))
                { row = i; why = null; return true; }
            }
            why = "gate:no-row";
            return false;
        }

        // ===================================================== 选择器（执行器单源/同口径） =====

        /// <summary>M1 铺地保留预算（执行器 Retain/M1BurnBudget 同口径）：可烧预算 = 手牌册数 −
        /// 保留数（留 2 精灵 + 1 沃土）——retain 是「允许烧 N 张」不是「保留 N 张」
        /// （见执行器 LayLandsTo 头注 2026-12-07 复核口径）。</summary>
        private static Dictionary<string, int> M1Retain(GameCore core, Player me)
            => Retain((GreenPlan.NameBloom, Math.Max(0, GreenPlan.HandCopies(core, me, GreenPlan.NameBloom) - 1)),
                (GreenPlan.NameSpirit, Math.Max(0, GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit) - 2)));

        /// <summary>M2 铺地保留（执行器 Keep 同式 min(想要, 实际)；预算&gt;册数时行为等价于全可烧）：
        /// 键=卡名，值=可烧预算。</summary>
        private static Dictionary<string, int> M2Retain(int bloom, int ret, int spirit)
            => Retain((GreenPlan.NameBloom, bloom), (GreenPlan.NameReturn, ret), (GreenPlan.NameSpirit, spirit));

        private static Dictionary<string, int> Retain(params (string name, int budget)[] items)
        {
            var d = new Dictionary<string, int>();
            foreach (var it in items) d[it.name] = it.budget;
            return d;
        }

        /// <summary>单色账单（执行器 GreenBill 同式）：GreenBill(6)=6 绿。</summary>
        private static Dictionary<ManaType, int> GreenBill(int green)
            => new Dictionary<ManaType, int> { { ManaType.Green, green } };

        /// <summary>Cast 选册（执行器 Cast 同口径）：同名 + CanAffordCast + 折扣层最多（平局取先见）。</summary>
        private static Card CastPick(GameCore core, Player me, string name)
        {
            Card target = null;
            int bestLayers = -1;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                if (!GameActions.CanAffordCast(core, me, c, 0)) continue;
                int layers = c.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (layers > bestLayers) { bestLayers = layers; target = c; }
            }
            return target;
        }

        /// <summary>折扣落点（执行器 Cast 同口径）：同名第一册。</summary>
        private static Card FirstHandCopy(GameCore core, Player me, string name)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == name) return c;
            return null;
        }

        /// <summary>手里有没有当前付得起的沃土（执行器 HasCastableBloom 同式）。</summary>
        private static bool HasCastableBloom(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NameBloom
                    && GameActions.CanAffordCast(core, me, c, 0)) return true;
            return false;
        }

        // ===================================================== M3（刻度 ≥5，2026-12-10） =====

        /// <summary>M3 教师窗口：自己回合 ∧ 循环卡组 ∧ 刻度 ≥5 ∧ 未终局 ∧ **场上还没有阿格洛斯**（driver 数
        /// _teacherSteps 的分母；引导档 4 同此判）。只在模型座的**主阶段停靠**问——响应窗/弃牌/拾取步的行
        /// 不是 setup 链的图元，不计步、不给标签。阿格洛斯已落地 = 链走完，落地后的停靠不在窗口内：
        /// 否则它们全算「缺标签」，命中率被落地后的步数稀释（对拍实测落地局 17/19，缺的 2 步都是落地后的
        /// m3:done）。</summary>
        public static bool M3Window(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || me == null || core.IsGameOver) return false;
            if (!ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (!GreenPlan.IsLoopDeck(core, me)) return false;
            if (GreenPlan.AgrosOnField(core, me) > 0) return false;
            return GreenPlan.TurnScale(core, me) >= 5;
        }

        /// <summary>M3 状态机（**只规划、不 Apply**；状态全部从 GameCore 与驱动记的回合号派生，不另存阶段
        /// 计数器——模型偏离时状态不在线上，自然给 None）。序 = 方案表「沃土 → 铺地 → 献 → 归根 → 回铺 →
        /// 尾段」，判定次序（2026-12-10 对拍后重排，400 局同种子三臂数据见 .ztmp/m3x）：
        /// ⓪ 场上已有阿格洛斯 → None：落地后的打法一步不教。
        /// ① **尾段优先**（本回合归根已施）：回铺（池 &lt; 地牌上限且还有可烧的非 key 牌）→ 阿格洛斯付得出
        ///    直接教 → 付不出且手里有小精灵教「精灵」（专一 −2 落阿格洛斯，落点由驱动的模型座钩子定，见
        ///    <see cref="TideHeadlessDriver.ModelSeatTargetOrder"/>）。这一条同时覆盖方案表的「先手直接 /
        ///    后手先精灵」和脚本固定线自己的回退分支（阿格洛斯差 1~2 费时小精灵才是减费载体，付得出就先出）。
        ///    **必须排在沃土规则前面**：归根会把墓地里的沃土全捞回手，旧序在这里又去教沃土（池已空付不出
        ///    → 缺行 → 整回合空转；对拍实测后手 51 局栽在这一条）。
        /// ② 已献未归根：归根在手 → 归根；不在手（被献/被烧）→ None，链已断。
        /// ③ 开链前：归根不在手 / 阿格洛斯手·池·墓都没有 → None。
        /// ④ 垫地优先：池 &lt; 地牌上限且还有可烧的非 key 牌 → 先铺（脚本 T5 的实际序是先放地、再打沃土；
        ///    挑牌与引擎 Apply macro 铺地行同一个函数，每块地献掉都是 +1 彩）。
        /// ⑤ 沃土：本回合未打 ∧ 手里有**付得出**的一张 ∧ 池 &lt; 11（付不出的沃土当没有——脚本后手线同款
        ///    回退「沃土差费 → 先走牺牲」，不原地等费）。打完上限 +2，下一停靠回到 ④ 继续铺。
        ///    **④ 必须排在 ⑤ 前面**：keep 集只保 1 张沃土，先打沃土后手里那张就成了受保护的「唯一一张」，
        ///    再没牌可烧——献 9 张只有 9 彩、尾段差 1（对拍实测先手 16/83 局）；先铺则它当地进池，照样是
        ///    献候选（同局面脚本代打 97.6% 落地的序就是这个）。
        /// ⑥ 献：只教模型表达得了的「全献」（macro 表只有一条全选提交行）∧ <see cref="M3SacFeasible"/>。
        ///    全献走不完、手里还有一张付得出的沃土、而**献前补打它**能走完 → 回到沃土。脚本先手线是
        ///    「牺牲后补打沃土」；这里挪到献前是因为沃土全价 6 点，献前由地付、付费用掉的地献掉照样 +1 彩，
        ///    献后再打就得从彩里扣——留痕在 `[m3-teach]` 行的 gapbloom[...] >>[...]，落地率由对拍实测；
        ///    都不行 → None。</summary>
        /// <param name="skipBloom">true = 本局沃土行缺失（教师实测：牌合法但 LAE 的搜索目标展开出不了行），
        /// 跳过 ⑤/⑥ 的沃土分支继续规划；只由 <see cref="TryNextM3"/> 在 Bloom 行匹配失败时重规划用。</param>
        public static GreenM3Step PlanM3(GameCore core, Player me, out string why, out string detail,
            bool skipBloom = false)
        {
            why = null; detail = null;
            int turn = core.TurnEngine.TurnNumber;
            bool first = ReferenceEquals(core.Player1, me);
            int pool = GreenPlan.TotalLands(core, me);
            int cap = core.ElementPool.GetLandCap(me);
            int bloomHand = GreenPlan.HandCopies(core, me, GreenPlan.NameBloom);
            int returnHand = GreenPlan.HandCopies(core, me, GreenPlan.NameReturn);
            int spiritHand = GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit);
            int pantherHand = GreenPlan.HandCopies(core, me, GreenPlan.NamePanther);
            bool bloomCast = ReferenceEquals(GreenPlan.BloomCastPlayer, me)
                && GreenPlan.BloomCastTurn == turn;
            bool sacCast = GreenPlan.SacrificeCastTurn == turn;
            bool returnCast = GreenPlan.ReturnCastThisTurn(core, me);
            detail = $"p{(first ? 1 : 2)} t={GreenPlan.TurnScale(core, me)} pool={pool} cap={cap}"
                + $" hand=B{bloomHand}/R{returnHand}/S{spiritHand}/A{pantherHand}"
                + $" cast={(bloomCast ? 1 : 0)}{(sacCast ? 1 : 0)}{(returnCast ? 1 : 0)}";

            if (GreenPlan.AgrosOnField(core, me) > 0) { why = "m3:done"; return GreenM3Step.None; }

            // 铺不动 = 池到地牌上限 / 没有可烧的非 key 牌（与引擎 Apply macro 铺地行同一个挑牌函数）
            bool layPending = pool < cap && LegalActionEnumerator.PickLandFoldCard(core, me) != null;

            // ① 尾段优先（本回合归根已施）
            if (returnCast)
            {
                if (layPending) return GreenM3Step.Lay;
                if (pantherHand <= 0) { why = "m3:tail:no-panther"; return GreenM3Step.None; }
                if (CastPick(core, me, GreenPlan.NamePanther) != null) return GreenM3Step.Panther;
                if (spiritHand > 0 && CastPick(core, me, GreenPlan.NameSpirit) != null
                    && !PantherDiscounted(core, me) && TideHeadlessDriver.M3SeatOrderHookOn)
                    return GreenM3Step.Spirit;
                why = "m3:tail:unaffordable";   // 阿格洛斯还吃不起、又没有可用的减费载体
                return GreenM3Step.None;
            }

            // ② 已献未归根
            if (sacCast)
            {
                if (returnHand > 0) return GreenM3Step.Return;
                why = "m3:return:no-card";       // 献完了归根却不在手（被献/被烧）：链已断
                return GreenM3Step.None;
            }

            // ③ 开链前：key 不齐不教
            if (returnHand <= 0) { why = "m3:chain:no-return"; return GreenM3Step.None; }
            if (pantherHand <= 0 && GreenPlan.PoolCopies(core, me, GreenPlan.NamePanther) <= 0
                && GreenPlan.GraveCopies(core, me, GreenPlan.NamePanther) <= 0)
            { why = "m3:chain:no-panther"; return GreenM3Step.None; }

            // ④ 垫地优先：池 < 地牌上限且还有可烧的非 key 牌 → 先铺（脚本 T5 的实际序：先放地、再打沃土）。
            //    keep 集只保 1 张沃土：先打沃土后手里那张就成「唯一一张」被保护，再没牌可烧——献 9 张只有
            //    9 彩，尾段差 1（对拍实测先手 16/83 局）；先铺则它当地进池，照样是献候选。
            if (layPending) return GreenM3Step.Lay;

            // ⑤ 沃土（付得出的才算有）；打完上限 +2，下一停靠回到 ④ 继续铺
            bool bloomReady = bloomHand > 0 && CastPick(core, me, GreenPlan.NameBloom) != null;
            if (!skipBloom && !bloomCast && bloomReady && pool < GreenPlan.LandTarget)
                return GreenM3Step.Bloom;

            // ⑥ 献
            var cands = GreenOptionExecutor.OrderedSacrificeCandidates(core, me);
            if (cands.Count == 0) { why = "m3:sac:no-cands"; return GreenM3Step.None; }
            int sacCap = GreenPlan.SacrificeCap(core, me);
            if (sacCap >= 0 && sacCap < cands.Count)
            { why = "m3:sac:partial-unsupported"; return GreenM3Step.None; } // 要献的张数少于全部候选：macro 表表达不了
            string sacDetail;
            if (M3SacFeasible(core, me, false, out sacDetail)) { detail += " " + sacDetail; return GreenM3Step.Sacrifice; }
            string gapDetail;
            if (!skipBloom && bloomReady && M3SacFeasible(core, me, true, out gapDetail))
            {
                detail += $" gapbloom[{sacDetail}] >>[{gapDetail}]";
                return GreenM3Step.Bloom;        // 献前补打沃土（见方法注 ⑥）
            }
            why = "m3:sac:gate"; detail += " " + sacDetail; return GreenM3Step.None;
        }

        /// <summary>教师·献前全链路预估（保守口径：宁可不给标签，不教一条走不完的献）。按教师自己的后续序
        /// 预演「全献 → 归根 → 回铺 → [精灵 −2] → 阿格洛斯」：
        /// · 献：每张 +1 彩，持有钳 = 地牌上限（`wild1 = min(现有彩 + 献张数, 上限)`）；被献的未横置地不再产费；
        /// · 归根：取最低实付册；先由**剩下的未横置绿地**付，差额吃彩；
        /// · 回铺：归根把整墓地回手——可铺 = 当前手牌 + 墓地里的牌 + **这次要献掉的牌**（献后进墓地、
        ///   一样被捞回）里「可作地 ∧ 无绿折扣层」的牌（后手保 2 只小精灵不当土地，同 keep 集口径），
        ///   张数钳到地牌上限；新铺的地本回合可横置。只留终端：阿格洛斯一共留 1 张施放、归根留手里那 1 张
        ///   施放——铺在地里/躺在墓地里的归根、阿格洛斯被捞回手后，多出来的册同样能铺（2026-12-10 对拍：
        ///   首版按卡名整类排除，池里有 2 张归根地时预算少算 2 点，能走完的线被判死）；
        /// · 阿格洛斯：彩 + 剩余未横置地 + 回铺 ≥ 15 直接出；否则手里还有小精灵时 ≥ 14 即可
        ///   （精灵 1 费、−2 层 = 阿格洛斯绿费 3→1）。另查彩色缺口：红 2 / 绿 3（精灵路线绿 1）须由
        ///   未横置本色地 + 可铺同色牌 + 彩覆盖。
        /// <paramref name="bloom2"/> = true：按「献前先补打一张沃土」预估——地牌上限 +2、牌库拉 2 张地入池
        /// （多 2 张献候选、归根后多 2 张可铺）；沃土全价从未横置地付，付不完的差额保守从彩里扣；那 2 张
        /// 新地是否已横置不确定，不计入归根的绿费来源。
        /// 与执行器 <see cref="GreenOptionExecutor.PlanPayoffSacrifice"/> 的差别：那边的「可铺手牌」只数当前
        /// 手牌、不数献掉后会被归根捞回来的牌，且它的后续序里后手先下 2 只小精灵。两套在对拍里并排留痕
        /// （`[m3-teach]` 行 gate= / proj=），这里放不放行以对拍的实测端态为准。</summary>
        internal static bool M3SacFeasible(GameCore core, Player me, bool bloom2, out string detail)
        {
            var cands = GreenOptionExecutor.OrderedSacrificeCandidates(core, me);
            int n = cands.Count + (bloom2 ? 2 : 0);
            int gate = cands.Count > 0 ? GreenOptionExecutor.PlanPayoffSacrifice(core, me) : -1; // 只读留痕：执行器闸给的 s
            detail = $"n={n} gate={gate}";
            if (n == 0) return false;
            bool first = ReferenceEquals(core.Player1, me);
            int scale = GreenPlan.TurnScale(core, me);
            int cap = core.ElementPool.GetLandCap(me) + (bloom2 ? 2 : 0);
            int pool = GreenPlan.TotalLands(core, me) + (bloom2 ? 2 : 0);

            int untapped = 0, untappedGreen = 0, untappedRed = 0, sacLands = 0;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                if (pc == null) continue;
                bool isSac = cands.Any(c => ReferenceEquals(pc.SourceCard, c));
                if (isSac) sacLands++;
                else if (!pc.IsTapped)
                {
                    untapped++;
                    if (pc.LockedColor == ManaType.Green) untappedGreen++;
                    else if (pc.LockedColor == ManaType.Red) untappedRed++;
                }
            }
            if (bloom2) sacLands += 2;             // 沃土拉进池的 2 张地同样全献（pool 同步 +2，净地数不变）
            int wild = GreenOptionExecutor.WildcardWallet(core, me);
            if (bloom2)
            {
                int bloomCost = MinCost(core, me, GreenPlan.NameBloom);
                wild = Math.Max(0, wild - Math.Max(0, Math.Max(0, bloomCost) - untapped));
            }
            int wild1 = Math.Min(wild + n, cap);

            int retCost = MinCost(core, me, GreenPlan.NameReturn);
            if (retCost < 0) { detail += " no-return"; return false; }
            if (untapped + wild1 < retCost)
            { detail += $" short-return(untap={untapped} wild={wild1} need={retCost})"; return false; }
            int payGreen = Math.Min(untappedGreen, retCost);
            int wild2 = wild1 - (retCost - payGreen);
            int untapped2 = untapped - payGreen;
            int greenLeft = untappedGreen - payGreen;

            // 回铺可铺（手牌 + 归根将捞回的墓地牌）
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            var grave = core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>();
            int spiritHand = GreenPlan.HandCopies(core, me, GreenPlan.NameSpirit);
            int keptSpirits = !first && scale < 7 ? Math.Min(2, spiritHand) : 0; // 后手 keep 集：2 只小精灵留手
            int placeable = 0, coverRed = 0, coverGreen = 0;
            int returnKeep = 1;    // 手里留 1 张归根施放（多出的册可铺）
            int pantherKeep = 1;   // 阿格洛斯一共留 1 张当终端（手里的、铺在地里的、墓地里的一样算）
            void Tally(Card c, bool inHand)
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) return;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return;
                string nm = GreenPlan.NameOf(c);
                if (nm == GreenPlan.NamePanther && pantherKeep > 0) { pantherKeep--; return; }
                if (inHand && nm == GreenPlan.NameReturn && returnKeep > 0) { returnKeep--; return; }
                var choices = ElementPoolSystem.GetLandColorChoices(c);
                if (choices == null || choices.Count == 0) return;
                placeable++;
                if (choices.Contains(ManaType.Red)) coverRed++;
                if (choices.Contains(ManaType.Green)) coverGreen++;
            }
            int spiritSeen = 0;
            foreach (var c in hand)
            {
                if (GreenPlan.Is(c, GreenPlan.NameSpirit) && spiritSeen++ < keptSpirits) continue;
                Tally(c, true);
            }
            foreach (var c in grave) Tally(c, false);
            // 这次要献掉的牌：献后进墓地、归根一样捞回——首版漏了这一项（实测 place=3 → 预算 8/11，
            // 标准先手/后手线全被判死），加上才是「归根回手后能铺多少」。
            foreach (var e in cands) Tally(e as Card, false);
            if (bloom2) placeable += 2;           // 沃土拉进池的 2 张地，献后同样被归根捞回

            int lay = Math.Min(placeable, Math.Max(0, cap - (pool - sacLands)));
            int budget = wild2 + untapped2 + lay;
            int spiritFree = spiritHand - keptSpirits;
            bool direct = budget >= GreenPlan.PantherMinTotal;
            bool viaSpirit = !direct && spiritFree > 0 && budget - 1 >= GreenPlan.PantherMinTotal - 2;
            bool ok = direct || viaSpirit;
            if (ok)
            {
                int greenNeed = viaSpirit ? 1 : 3;
                int redShort = Math.Max(0, 2 - (untappedRed + Math.Min(coverRed, lay)));
                int greenShort = Math.Max(0, greenNeed - (greenLeft + Math.Min(coverGreen, lay)));
                if (wild2 < redShort + greenShort) { ok = false; detail += $" color-short(r{redShort}/g{greenShort} wild={wild2})"; }
            }
            detail += $" pool={pool} cap={cap} sac={n}/{sacLands} wild={wild}>{wild1}>{wild2} untap={untapped}>{untapped2}"
                + $" place={placeable} lay={lay} budget={budget} ok={(ok ? 1 : 0)}{(bloom2 ? " b2=1" : "")}";
            return ok;
        }

        /// <summary>M3 教师主入口：窗口内给「setup 链下一步」在当前动作表里的行下标（CE 标签）。
        /// respondStop=true 时在**响应窗表**里找同一图元的 RespondPlay 行（引导档收响应表用；CE 标签只在
        /// 主阶段停靠给）。想要的动作在表里没有精确行 → false、why 记原因（不是「判不能开」）。
        /// Bloom 行缺失（2026-12-10：牌合法、但 LAE 的搜索目标展开为空，见 .ztmp/m3x 的 fresh=0）→
        /// 跳过沃土分支重规划一次、继续教下一段；仍无步才 -1。</summary>
        public static bool TryNextM3(GameCore core, Player me, LegalActionEnumerator legal, bool respondStop,
            out GreenM3Step step, out int row, out string why, out string detail)
        {
            row = -1; why = null; detail = null;
            step = GreenM3Step.None;
            if (core?.TurnEngine == null || me == null || legal == null) { why = "null"; return false; }
            step = PlanM3(core, me, out why, out detail);
            if (step == GreenM3Step.None) return false;
            // 2026-12-10：沃土行缺失（牌合法、LAE 的搜索目标展开为空）→ 当「这一局没沃土」重规划，
            // 跳过 ⑤/⑥ 的沃土分支继续教下一段；仍无步 → -1（与改前一致，不教错）。
            if (step == GreenM3Step.Bloom)
            {
                if (M3CastRow(core, me, legal, GreenPlan.NameBloom, respondStop, "m3:bloom", out row, out why))
                    return true;
                string bloomWhy = why;
                step = PlanM3(core, me, out why, out detail, skipBloom: true);
                detail = (detail ?? "") + " skipbloom=1 bloomwhy=" + (bloomWhy ?? "-");
                if (step == GreenM3Step.None) return false;
            }
            switch (step)
            {
                case GreenM3Step.Bloom:
                    return M3CastRow(core, me, legal, GreenPlan.NameBloom, respondStop, "m3:bloom", out row, out why);
                case GreenM3Step.Lay:
                    if (respondStop) { why = "m3:lay:respond"; return false; }
                    return M3LandRow(core, me, legal, respondStop, out row, out why);
                case GreenM3Step.Sacrifice:
                    if (respondStop) { why = "m3:sac:respond"; return false; }
                    return SacrificeRow(core, me, legal, -1, "m3:sac", out row, out why);
                case GreenM3Step.Return:
                    return M3CastRow(core, me, legal, GreenPlan.NameReturn, respondStop, "m3:return", out row, out why);
                case GreenM3Step.Panther:
                    return M3CastRow(core, me, legal, GreenPlan.NamePanther, respondStop, "m3:panther", out row, out why);
                case GreenM3Step.Spirit:
                    if (respondStop) { why = "m3:spirit:respond"; return false; }
                    return M3SpiritRow(core, me, legal, out row, out why);
                default:
                    return false;
            }
        }

        /// <summary>图元·按名打手牌（M3 版）：<see cref="CastRow"/> 的选册口径（折扣层最多 ∧ 付得出），行 =
        /// PlayCard / RespondPlay（respondStop）+ 无目标。表的等价折叠可能只留了同名另一册的行——精确册
        /// 找不到时退到同名无目标行（同名同费同模式，对结算等价）；再没有 → -1。</summary>
        private static bool M3CastRow(GameCore core, Player me, LegalActionEnumerator legal, string name,
            bool respondStop, string where, out int row, out string why)
        {
            row = -1;
            var card = CastPick(core, me, name);
            if (card == null) { why = $"{where}:no-card"; return false; }
            var type = respondStop ? TideActionType.RespondPlay : TideActionType.PlayCard;
            row = FindPlayRow(legal, card, type, null);
            if (row < 0)
                for (int i = 0; i < legal.Actions.Count; i++)
                {
                    var a = legal.Actions[i];
                    if (a.Type != type || !GreenPlan.Is(a.Card, name)) continue;
                    if (a.Targets != null && a.Targets.Count > 0) continue;
                    row = i;
                    break;
                }
            if (row >= 0) { why = null; return true; }
            // 缺行诊断（对拍用，记进 why，不含空格）：枚举器出牌行的四道前置逐项留痕——
            // play=RuleHooks 限制 / gate=代价门槛 / dom=可出目标域 / aff=净费可付 / lay=绿折扣层 / pend=施放中；
            // 再按名列出手里每一册的同一组读数，以及「同一局面重新枚举一次」的原始表里该卡有几条出牌行
            //（fresh）——区分「行没生成」与「生成后被收表/摘除/折叠拿掉」。
            string diag;
            try
            {
                string reason;
                bool canPlay = RuleHooks.TryPlay(core, me, card, Zone.Hand, out reason);
                string gate = GameActions.GetPayloadGateReject(core, me, card);
                var handNow = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
                var sb = new System.Text.StringBuilder();
                int seq = 0;
                foreach (var c in handNow)
                {
                    if (c == null || !GreenPlan.Is(c, name)) continue;
                    bool pend = core.StackEngine != null && core.StackEngine.IsPendingCast(c);
                    sb.Append(seq++ == 0 ? "copies=" : ";").Append(GreenPlan.NameOf(c)).Append(':')
                      .Append(GameActions.CanAffordCast(core, me, c, 0) ? 'a' : '-')
                      .Append(RuleHooks.CanPlay(core, me, c, Zone.Hand) ? 'p' : '-')
                      .Append(GameActions.GetPayloadGateReject(core, me, c) == null ? 'g' : '-')
                      .Append(TargetDomainService.HasPlayableTargets(core, me, c, 0) ? 'd' : '-')
                      .Append(pend ? 'q' : 'r');
                }
                int fresh = -1;
                if (legal != null && ReferenceEquals(legal.GetType(), typeof(LegalActionEnumerator)))
                {
                    var re = new LegalActionEnumerator();
                    re.Enumerate(core, me);
                    fresh = 0;
                    foreach (var a in re.Actions)
                        if (a.Type == type && GreenPlan.Is(a.Card, name)) fresh++;
                    sb.Append(" freshRows=").Append(re.Actions.Count);
                }
                diag = $"play={(canPlay ? 1 : 0)}{(string.IsNullOrEmpty(reason) ? "" : "(" + reason.Replace(" ", "") + ")")}"
                    + $" gate={(gate == null ? "-" : gate.Replace(" ", ""))}"
                    + $" dom={(TargetDomainService.HasPlayableTargets(core, me, card, 0) ? 1 : 0)}"
                    + $" aff={(GameActions.CanAffordCast(core, me, card, 0) ? 1 : 0)}"
                    + $" lay={card.GetCounterCount(CounterRules.CostDownGreenCounter)}"
                    + $" fresh={fresh} {sb}";
            }
            catch (Exception e) { diag = "diag-err:" + e.GetType().Name; }
            why = $"{where}:row-missing[{diag}]";
            return false;
        }

        /// <summary>图元·M3 铺地：教「非 key 铺地 macro 行」。模型点的是**颜色行**（Card=null/PickMode=3），
        /// 烧哪张由引擎 Apply 时按 <see cref="LegalActionEnumerator.PickLandFoldCard"/> 挑——所以这里用同一个
        /// 函数取「引擎实际会烧的那张」，只在它的候选色里选锁色：
        /// 归根后的回铺按阿格洛斯最低实付账单补缺色（缺口最大的色优先）；献前的垫地随意（每块地献掉都是
        /// +1 彩）。该卡补不上任何缺色时取它自己的第一个候选色。行不存在就换下一个候选色，全没有 → -1。</summary>
        private static bool M3LandRow(GameCore core, Player me, LegalActionEnumerator legal, bool respondStop,
            out int row, out string why)
        {
            row = -1;
            if (respondStop) { why = "m3:lay:respond"; return false; }
            var pick = LegalActionEnumerator.PickLandFoldCard(core, me);
            if (pick == null) { why = "m3:lay:no-pick"; return false; }
            var colors = ElementPoolSystem.GetLandColorChoices(pick);
            if (colors == null || colors.Count == 0) { why = "m3:lay:no-color"; return false; }

            var ordered = new List<ManaType>(colors);
            if (GreenPlan.ReturnCastThisTurn(core, me))
            {
                var bill = MinCostBill(core, me, GreenPlan.NamePanther);
                ManaType? best = null;
                int bestGap = 0;
                foreach (var c in colors)
                {
                    int needC = bill != null && bill.TryGetValue(c, out var k) ? k : 0;
                    int gap = needC - GreenOptionExecutor.UntappedColorCount(core, me, c);
                    if (gap > bestGap) { bestGap = gap; best = c; }
                }
                if (best.HasValue)
                {
                    ordered.Remove(best.Value);
                    ordered.Insert(0, best.Value);
                }
            }
            var want = new TideAction { Type = TideActionType.PlayLand, Card = null, PickMode = 3, ModeIndex = -1 };
            foreach (var c in ordered)
            {
                want.ModeIndex = (int)c;
                int i = LegalActionEnumerator.FindRowIndex(legal.Actions, want);
                if (i >= 0) { row = i; why = null; return true; }
            }
            why = $"m3:lay:row-missing";
            return false;
        }

        /// <summary>图元·M3 尾段小精灵（−2 载体）。专一落点不在动作表里（结算期引擎自动选，落点由驱动装的
        /// 模型座钩子定）——优先教「带阿格洛斯目标」的行（表里有逐目标行时），没有就教无目标行；都不给
        /// 落到别的同名册以外的行。前提（<see cref="PlanM3"/> 已判）：钩子在岗、阿格洛斯还没吃过减费。</summary>
        private static bool M3SpiritRow(GameCore core, Player me, LegalActionEnumerator legal,
            out int row, out string why)
        {
            row = -1;
            var spirit = CastPick(core, me, GreenPlan.NameSpirit);
            if (spirit == null) { why = "m3:spirit:no-card"; return false; }
            var panther = MostDiscounted(core, me, GreenPlan.NamePanther);
            if (panther != null)
                row = FindPlayRow(legal, spirit, TideActionType.PlayCard, new List<Entity> { panther });
            if (row < 0) row = FindPlayRow(legal, spirit, TideActionType.PlayCard, null);
            why = row >= 0 ? null : "m3:spirit:row-missing";
            return row >= 0;
        }

        private static int FindPlayRow(LegalActionEnumerator legal, Card card, TideActionType type, List<Entity> targets)
            => LegalActionEnumerator.FindRowIndex(legal.Actions, new TideAction
            {
                Type = type, Card = card, ModeIndex = 0, Targets = targets,
            });

        /// <summary>诊断（对拍用，TIDE_M3_ROWS=1 时驱动在教师缺行处调用）：把动作表压成一行
        /// `下标:类型[/抉择档][/p拾取模式]:卡名[目标…]`——查「教师想要的行为什么不在模型看到的这张表里」。</summary>
        internal static string DescribeRows(LegalActionEnumerator legal)
        {
            if (legal?.Actions == null) return "-";
            var sb = new System.Text.StringBuilder(legal.Actions.Count * 24);
            for (int i = 0; i < legal.Actions.Count; i++)
            {
                var a = legal.Actions[i];
                if (i > 0) sb.Append(' ');
                sb.Append(i).Append(':').Append(a.Type);
                if (a.ModeIndex != 0) sb.Append('/').Append(a.ModeIndex);
                if (a.PickMode != 0) sb.Append("/p").Append(a.PickMode);
                sb.Append(':').Append(a.Card != null ? GreenPlan.NameOf(a.Card) : "-");
                if (a.Targets != null && a.Targets.Count > 0)
                    sb.Append('[').Append(string.Join(",", a.Targets.Take(4).Select(t =>
                        t is Card tc ? GreenPlan.NameOf(tc) : t is Player ? "hero" : t == null ? "?" : t.GetType().Name)))
                      .Append(a.Targets.Count > 4 ? ",…" : "").Append(']');
            }
            return sb.ToString();
        }

        /// <summary>手里指定卡名的最低实付（GetCardCost 已含绿费指示物层；同名多册取最便宜）；没有 → -1。</summary>
        private static int MinCost(GameCore core, Player me, string name)
        {
            int best = -1;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                int total = (int)Math.Round(GameActions.GetCardCost(c, 0)?.Total ?? 0f);
                if (best < 0 || total < best) best = total;
            }
            return best;
        }

        /// <summary>手里指定卡名最低实付册的逐色账单（归一化）；没有该卡 → null。</summary>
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

        /// <summary>手里折扣层最多的那一册阿格洛斯（不要求付得出）；没有 → null。</summary>
        private static Card MostDiscounted(GameCore core, Player me, string name)
        {
            Card best = null;
            int bestLayers = -1;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || GreenPlan.NameOf(c) != name) continue;
                int layers = c.GetCounterCount(CounterRules.CostDownGreenCounter);
                if (layers > bestLayers) { bestLayers = layers; best = c; }
            }
            return best;
        }

        /// <summary>手里的阿格洛斯是否已有任一册带绿折扣层（带过 = 减费载体已经用过，不再教第二只精灵：
        /// 阿格洛斯绿费只有 3，第二只精灵省下的 1 点刚好被它自己的 1 费抵掉）。</summary>
        private static bool PantherDiscounted(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && GreenPlan.NameOf(c) == GreenPlan.NamePanther
                    && c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return true;
            return false;
        }
    }
}
