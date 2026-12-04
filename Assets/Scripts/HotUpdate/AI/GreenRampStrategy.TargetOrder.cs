using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：目标候选排序（OrderTargetCandidates）；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        // ======================================== 目标排序 ========================================

        public override List<Entity> OrderTargetCandidates(GameCore core, Player me, TargetSelectionRequest req)
        {
            var list = req?.Candidates;
            if (list == null || list.Count <= 1) return list;
            var atom = req.PromptAtom;

            // 技能「牺牲」（任意数量）：救援模式=只祭池中的核心组件；补费模式=按差额截断
            // （排序后的列表长度就是 AI 要祭的张数——TargetSelection 任意档取排序全部候选）。
            if (atom == AtomicEffectType.Sacrifice)
            {
                // 2026-11-15 共享规格 v0.2 §4：「地/池材料」判定收窄到**己方元素池组**
                //（CandidatesInZone 走 TargetZoneGrouping 单一源——横置的战场生物不再可能被当成地；
                // 小精灵按名挑是脚本材料语义，保持不动）。
                var poolSet = new HashSet<Entity>(CandidatesInZone(req, 0, 2));
                // T7+ 新循环：祭全部池地 + 非阿格洛斯战场单位；
                // 只有 1 只阿格洛斯且手里没有第二只时，连它一起祭，归根后重召刷新。
                if (TurnScale(core, me) >= 7)
                {
                    // 刷新模式：全选候选（含场上阿格洛斯）；
                    // 非刷新模式（手里有第二张阿格洛斯）：保留旧阿格洛斯，只祭其它卡。
                    var sac = list.Where(e => e is Card c && c.IsAlive).ToList();
                    // req.Candidates 在 T7 有时只给 4 张（不含池地）；把元素池地牌补进牺牲目标。
                    foreach (var pc in core.ElementPool.GetPooledCards(me))
                        if (pc?.SourceCard != null && pc.SourceCard.IsAlive && !sac.Contains(pc.SourceCard))
                            sac.Add(pc.SourceCard);
                    // 阿格洛斯默认不祭；刷新模式只祭「攻+血」最低的 1 只场上阿格洛斯。
                    sac.RemoveAll(e => e is Card c && NameOf(c) == NamePanther);
                    if (_t7RefreshAgros)
                    {
                        var lowest = list.Where(e => e is Card c && c.IsAlive
                                && NameOf(c) == NamePanther
                                && c.GetZone() == Zone.Battlefield)
                            .OrderBy(e => e is Card c2
                                ? core.LayerEngine.CalculatePower(c2) + core.LayerEngine.CalculateToughness(c2)
                                : int.MaxValue)
                            .FirstOrDefault();
                        if (lowest != null) sac.Add(lowest);
                    }
                    // 2026-11-30：不在这里置 _loopSacrificedThisTurn（避免 SkillBeforeCards 的 Force 先置位、
                // UseHeroSkill 里的 Want/Force 再看到已置位而拒绝发动）；成功时由 OnHeroSkillActivated 置位。
                    return sac;
                }
                // 固定脚本 T5（2026-11-15 用户口径）：**场上小精灵 + 一块非绿色地** 一起祭。
                // 小精灵进墓给归根当回收料，同时 +1 彩；非绿地（池里的灰地）换成彩并腾出 1 个地槽，
                // 下一步补绿地后 沃土 才付得出（只祭小精灵时 T5 会差 1 点绿，沃土永远打不出来）。
                // 候选里没有小精灵就返回空表（本次不选目标，绝不退回「按分数挑」把地/手牌烧掉）。
                if (InScriptTurn(core, me, out int scriptSac) && scriptSac == 5)
                {
                    // 2026-11-16 全取循环（数字已按 2026-11-18 口径刷新）：T5 不是只祭 1 张，
                    // 而是**全部池地 + 全部小精灵**一起祭——8 地补到 11 地（两次沃土各 +3）后，
                    // 池 11 张一次献满 → 11 彩；牺牲 2 费由沃土后余费付。
                    // 用户口径：T5 牺牲 = 全部元素池地牌 + 场上小精灵（最多 1 只）。
                    // 小精灵可能已被解掉：有就 9 张，没有就 8 张；不影响后续 11 地/11 费豹。
                    var sac = list.Where(e => e is Card c && c.IsAlive && poolSet.Contains(e)).ToList();
                    var spirit = list.FirstOrDefault(e => e is Card c && c.IsAlive
                        && NameOf(c) == NameSpirit && ReferenceEquals(c.GetController(), me));
                    if (spirit != null) sac.Add(spirit);
                    if (IsLoopT5(core, me)) _loopT5Sacrificed = true;
                    return sac;
                }
                // 脚本 T3（2026-11-15 用户口径：T3 跳费）：祭 **够用就好** 的 1~3 张地，
                // 优先已横置地（色已花掉），其次未横置地（祭 1 补 1 = 净 +1 费），最后才轮到小精灵。
                // 旧实现固定凑 3 张，且无条件先烧 2 张地上小精灵——把 T5 的循环材料烧光（用户战报抓到）。
                if (InScriptTurn(core, me, out int t3sac) && t3sac == 3)
                {
                    if (Environment.GetEnvironmentVariable("TIDE_DEBUG_SAC") == "1")
                        Console.WriteLine($"[dbg-sac] T3 candidates={list.Count} cards={list.Count(e => e is Card)} tapped={list.Count(e => e is Card c0 && c0.IsTapped())} names={string.Join(",", list.OfType<Card>().Select(c1 => (NameOf(c1) ?? c1.ID) + (c1.IsTapped() ? "*" : "")))}");
                    // 张数 = 沃土/回收还差几点（最多 3）：差 1 点只祭 1 张，绝不多烧。
                    int t3Take = Math.Clamp(ShortfallNeed(core, me), 1, 3);
                    var tappedSet = TappedPoolCards(core, me);
                    var spirits = list.Where(e => e is Card cs && cs.IsAlive && NameOf(cs) == NameSpirit).ToList();
                    // 绝不动：沃土（成长引擎）/归根（回收口，留在手里）/暗影豹 / 虚化（对手回合响应窗）。
                    var tapped = list.Where(e => poolSet.Contains(e) && e is Card c && tappedSet.Contains(c)
                            && NameOf(c) != NameSpirit && NameOf(c) != NameBloom
                            && NameOf(c) != NameReturn
                            && NameOf(c) != NamePanther && NameOf(c) != NameVeil)
                        .OrderByDescending(e => e is Card c2 ? SacrificeScore(core, me, c2) : 0f)
                        .ToList();
                    var anyPool = list.Where(e => poolSet.Contains(e) && e is Card cp && NameOf(cp) != NameSpirit
                            && NameOf(cp) != NameBloom && NameOf(cp) != NameReturn
                            && NameOf(cp) != NameVeil && NameOf(cp) != NamePanther)
                        .OrderByDescending(e => e is Card cp2 ? SacrificeScore(core, me, cp2) : 0f)
                        .ToList();
                    var picks3 = new List<Entity>();
                    foreach (var tl in tapped)
                    {
                        if (picks3.Count >= t3Take) break;
                        picks3.Add(tl);
                    }
                    // 横置地不够：用未横置地补齐（腾槽后 PlayLands 会从手牌补回来，净 +1 费）。
                    foreach (var ap in anyPool)
                    {
                        if (picks3.Count >= t3Take) break;
                        if (!picks3.Contains(ap)) picks3.Add(ap);
                    }
                    // 地还不够（例如池里已空）：才把小精灵当第 3 档材料。
                    foreach (var sp in spirits)
                    {
                        if (picks3.Count >= t3Take) break;
                        if (!picks3.Contains(sp)) picks3.Add(sp);
                    }
                    if (picks3.Count > 0) return picks3;
                    // T3 脚本找不到合规材料（池里只剩要留的牌）→ 本次不祭；
                    // 绝不能回落到底下的通用挑选，否则会把 虚化/归根 当废料烧掉。
                    return new List<Entity>();
                }
                var stuck = CoreStuckInPool(core, me);
                if (stuck.Count > 0)
                {
                    // 2026-11-15 规格收窄：救援材料同样限定在己方元素池组内
                    var rescue = list.Where(e => poolSet.Contains(e) && e is Card c && stuck.Contains(c)).ToList();
                    if (rescue.Count > 0) return rescue;
                }
                var ordered = list.OrderByDescending(e => e is Card c ? SacrificeScore(core, me, c) : 0f).ToList();
                // 张数走「操作表」（2026-11-15 用户口径）：按缺口 need 决定牺牲几张、并补几块地；
                // 只有为暗影豹/荒原猎兽的红费攒彩时才取彩缺口。
                int need;
                if (PantherTempNeed(core, me) > 0)
                {
                    need = PantherTempNeed(core, me);
                }
                else
                {
                    int deficit = ShortfallNeed(core, me);
                    need = ManaOps(deficit, LandInHand(core, me) > 0, HandCopies(core, me, NameReturn) > 0).sac;
                }
                need = Math.Max(1, Math.Min(need, ordered.Count));
                return ordered.Take(need).ToList();
            }

            // 弃牌（回合末手牌上限）：按「保留价值」升序——先丢最没用的，核心组件/归根最后丢。
            // （2026-11-14：此前默认排序会先把抹除丢掉，中期 AOE 直接断手）
            if (atom == AtomicEffectType.DiscardCard)
                return list.OrderBy(e => e is Card c ? DiscardKeepScore(NameOf(c)) : 0f).ToList();

            // 回收（归根）：核心组件 > 小精灵 > 成长 > 其他
            if (atom == AtomicEffectType.RecoverToHand)
                return list.OrderByDescending(e => e is Card c ? RecoverScore(core, me, c) : 0f)
                           .ThenByDescending(e => e is Card c2 ? core.LayerEngine.CalculatePower(c2) : 0)
                           .ToList();

            // 抹除（枯竭·全取）：对方元素池地牌全抹，目标顺序无所谓（只影响日志）
            if (atom == AtomicEffectType.Erase)
                return list.OrderByDescending(e => e is Card c
                        ? (ReferenceEquals(c.GetController(), me.Opponent)
                            ? 1000f + core.LayerEngine.CalculatePower(c)
                            : -1000f)
                        : 0f)
                    .ToList();

            // 护甲/临时护甲：己方加成（小精灵登场）→ 角色优先（角色死了就输）；
            // **代价侧**（沃土「敌方 +6 甲」）反过来——别贴敌方角色（角色甲吃的是我们的斩杀线），
            // 优先贴最弱的敌方单位（小精灵这类杂兵）。临时护甲（2026-12-03）同口径同排序。
            if (atom == AtomicEffectType.AddArmor || atom == AtomicEffectType.AddTempArmor)
            {
                if (req.IsCostTarget)
                    return list.OrderBy(e => e is Card c ? core.LayerEngine.CalculatePower(c) : 100000f).ToList();
                return list.OrderByDescending(e => e is Player).ToList();
            }

            // 巨构（原无实体 2026-12-03 更名）/ 虚化：保命配件——**只能贴自己**（角色优先，其次己方单位）。
            // 注意原子域写的是「己方战场:生物; 双方角色」，候选里会带对手角色，必须先筛己方，
            // 否则 AI 会把虚化贴到对手脸上（2026-11-15 用户战报抓到的错误目标）。
            if (atom == AtomicEffectType.GrantSpellban || atom == AtomicEffectType.ProtectionHalve)
            {
                var own = list.Where(e => e is Player pl
                        ? ReferenceEquals(pl, me)
                        : e is Card c && ReferenceEquals(c.GetController(), me))
                    .ToList();
                if (own.Count == 0) return list;              // 兜底：实在没有己方候选才退回原表
                return own.OrderByDescending(e => e is Player).ToList();
            }

            // 系命 / 狩猎（荒原猎兽登场赋予）：**贴己方最能打的生物**（通常就是它自己）——
            // 之前落到默认的「对方威胁优先」，把系命贴给了对手，攻击自然一点血都吸不到（2026-11-15）。
            if (atom == AtomicEffectType.GrantLifelink || atom == AtomicEffectType.GrantHunt)
            {
                var ownUnits = list.Where(e => e is Card c && c.IsAlive
                        && ReferenceEquals(c.GetController(), me))
                    .ToList();
                if (ownUnits.Count == 0) return list;
                // 2026-11-16 用户口径：系命优先贴**属性最高**的己方生物（攻+血总和，同分看攻击）。
                return ownUnits
                    .OrderByDescending(e => e is Card c2
                        ? core.LayerEngine.CalculatePower(c2) + core.LayerEngine.CalculateToughness(c2) : 0)
                    .ThenByDescending(e => e is Card c3 ? core.LayerEngine.CalculatePower(c3) : 0)
                    .ToList();
            }

            // 减费落点（2026-11-15 用户口径）：**能「回收 + 成长」一起开 → 先给回收**（归根 4→2，
            // 两者合计 2+6=8）；只能开一张 → 给成长；**允许两层 −2 叠在同一张沃土上**
            // （用户 T3 线：T1 和 T3 的小精灵都给沃土 → 6−4 = 2，先出沃土再牺牲 2 横置地、保留小精灵）。
            if (atom == AtomicEffectType.AddCostDownGreen)
            {
                // T1/T3 两层 -2 强制都落在沃土，且优先已经带一层的那张（6→4→2）。
                // 例外（2026-12-01 用户口径·先手 T3 固定序「沃土 → 小精灵 → 牺牲 → 归根」）：
                // 归根还没打时，小精灵的 −2 **必须落到归根**（6→4）——否则献完 5 地只有 5 彩，归根永远放不出来。
                if (IsLoopDeck(core, me) && (TurnScale(core, me) == 1 || TurnScale(core, me) == 3))
                {
                    bool preferReturn = TurnScale(core, me) == 3
                        && ReferenceEquals(core.Player1, me)
                        && !_returnUsedThisTurn;
                    var want = preferReturn
                        ? list.Where(e => e is Card cr && NameOf(cr) == NameReturn).ToList()
                        : new List<Entity>();
                    if (want.Count == 0)
                        want = list.Where(e => e is Card cb && NameOf(cb) == NameBloom).ToList();
                    if (want.Count > 0)
                        return want
                            .OrderByDescending(e => e is Card c2 ? c2.GetCounterCount(CounterRules.CostDownGreenCounter) : 0)
                            .ThenByDescending(e => e is Card c3 ? GameActions.GetCardCost(c3, 0).Total : 0f)
                            .ToList();
                }
                bool both = CanCastReturnAndBloom(core, me);
                // 2026-12-05 用户口径：小精灵的减费不给小精灵——有非精灵候选就先把精灵排除；
                // 手里只剩精灵（极端）才回退到原列表，避免专一原子无目标空转。
                var nonSpirit = list.Where(e => e is Card cc && NameOf(cc) != NameSpirit).ToList();
                if (nonSpirit.Count > 0) list = nonSpirit;
                var ordered = list
                    .OrderByDescending(e => e is Card c2 ? CostDownTargetScore(NameOf(c2), core, me, both) : 0f)
                    // 用户推导（2026-11-15 T3）：**两层 −2 要落在同一张沃土上**（6→2）——
                    // 所以同名候选里优先挑「已经带了一层折扣」的那张。
                    .ThenByDescending(e => e is Card c3 ? c3.GetCounterCount(CounterRules.CostDownGreenCounter) : 0)
                    .ThenByDescending(e => e is Card c4 ? GameActions.GetCardCost(c4, 0).Total : 0f)
                    .ToList();
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[dbg-disc] turn={TurnScale(core, me)} p{(ReferenceEquals(core.Player1, me) ? 1 : 2)}"
                        + $" pick={NameOf(ordered.FirstOrDefault() as Card)}"
                        + $" order={string.Join(",", ordered.OfType<Card>().Select(NameOf))}");
                return ordered;
            }

            // 默认：对方威胁优先
            return list.OrderByDescending(e => e is Card c && c.IsAlive && ReferenceEquals(c.GetController(), me.Opponent)
                    ? core.LayerEngine.CalculatePower(c)
                    : 0f)
                .ToList();
        }
    }
}
