using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>P2 单步教师（2026-12-07，docs/绿预组_P2_单步教师_20261207.md）：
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
    /// 归根→铺8→沃土#3）。M3 不覆盖——M2 尾段（最后一朵沃土）落地即 -1（计划 §5）。
    ///
    /// 拾取/目标步（计划 §1.3）：精灵「专一」减费目标=沃土的 PlayCard 行自带 Targets（单步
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
    }
}
