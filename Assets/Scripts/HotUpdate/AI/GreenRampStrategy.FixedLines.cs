using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：固定线执行 ForcePlayCard（T2/T4/T5）与出牌评分 CardPlayScore；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
        // 2026-12-25 定稿版：英雄技能「牺牲」已随角色技能系统退役——下列固定线里的「献」步
        //（`if (!_t2Sacrificed) return null;` 等）所读的「已献」进度位自此**无写入方（恒 false）**，
        // 线走到献步即回落权重出牌，「献后」的归根/回铺/阿格洛斯固定序不可达。线路原样保留待重接。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        /// <summary>A 方案入口闸（2026-12-02 单源）：脚本判固定段时机 + 执行器可完成性（CanStart）。
        /// 原由 ForcePlayCard 进段与 Want/ForceHeroSkill「先别抢技能」共用；技能侧调用方已随 2026-12-25
        /// 角色技能系统退役删除，现只剩 ForcePlayCard 一处。执行器 M1/M2/Payoff 段都含献图元、
        /// CanStart 自 2026-12-25 起恒 false（sac:retired），本闸实际不再放行。</summary>
        private bool OptionGateReady(GameCore core, Player me, int turn)
        {
            if (turn != 1 && turn != 3 && turn != 5) return false;
            bool first = ReferenceEquals(core.Player1, me);
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            Card Find(string n) => hand.FirstOrDefault(c => c != null && NameOf(c) == n
                && GameActions.CanAffordCast(core, me, c, 0));
            if (turn == 1) return StartupKeyReady(core, me);
            if (turn == 3)
            {
                // LAE mode2 前置：沃土+归根在手；后手另加可再铺 ≥2 地（地余量≥2 ∧ 非key可烧卡≥2）。
                bool t4Key = HandCopies(core, me, NameBloom) > 0 && HandCopies(core, me, NameReturn) > 0;
                bool slack = first || (core.ElementPool.GetLandCap(me) - TotalLands(core, me) >= 2
                                       && CountLandFoldEligible(core, me) >= 2);
                // 时机闸（脚本同判）：后手池≥6 且沃土可付；先手沃土可付。
                bool timing = Find(NameBloom) != null && (first || PoolCount(core, me) >= 6);
                return t4Key && slack && timing
                    && NeuralEnv.GreenOptionExecutor.CanStart(core, me, NeuralEnv.GreenOptionExecutor.ModeOpenT4);
            }
            // turn == 5（Payoff）
            if (!_t6KeyOk) _t6KeyOk = T6KeyReady(core, me);
            bool hasBloom = HandCopies(core, me, NameBloom) > 0
                            || core.ElementPool.GetLandCap(me) >= GreenPlan.LandTarget;
            Card ret = null;
            foreach (var c in hand) if (c != null && NameOf(c) == NameReturn) { ret = c; break; }
            bool material = (core.ZoneManager.GetCards(me, Zone.Battlefield)?.Count ?? 0) > 0
                || core.ElementPool.GetPooledCards(me).Any(pc => pc?.SourceCard != null)
                || (core.ZoneManager.GetCards(me, Zone.ElementPool)?.Count ?? 0) > 0;
            return _t6KeyOk && hasBloom && ret != null && GameActions.CanAffordCast(core, me, ret, 0) && material
                && NeuralEnv.GreenOptionExecutor.CanStart(core, me, NeuralEnv.GreenOptionExecutor.ModePayoff);
        }

        /// <summary>2026-11-16 固定计划：T1 小精灵；T3 小精灵→沃土；T5 沃土→（牺牲后）归根。
        /// 计划内的牌按顺序强制打出；计划外/盈余费回落 CardPlayScore。</summary>
        public override Card ForcePlayCard(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || !IsLoopDeck(core, me)) return null;
            int turn = ReferenceEquals(core.Player1, me)
                ? core.TurnEngine.TurnNumber
                : core.TurnEngine.TurnNumber - 1;
            if (turn < 1) return null;
            // 2026-12-01：新局判定——用原始回合号回退（重置必回 1）清固定步（EnsureTurnState 的同款逻辑，
            // 该方法已随 WantHeroSkill 退役删除，这里是唯一副本）。
            if (CoreTurn(core) < _lastRawTurn) { _fixedTurn = 0; _fixedStep = 0; _optionApplied = false; _optionTried = false; _payoffPending = false; _payoffFailLogged = false; _segT1Done = _segT2Done = _segT3Done = _segT4Done = false; }
            _lastRawTurn = CoreTurn(core);
            if (_fixedTurn != turn)
            {
                _fixedTurn = turn; _fixedStep = 0;
                _optionApplied = false; _optionTried = false; _payoffPending = false; _payoffFailLogged = false;
                _loopT5Bloom = false; _loopT5Sacrificed = false; LoopT5PostSacrifice = false;
                if (_loopSacrificeTurn != turn)
                {
                    _loopSacrificedThisTurn = false; _t7RefreshAgros = false; T7PostSacrifice = false;
                }
                _returnUsedThisTurn = false;
                _t2SpiritsCast = false; _t2Sacrificed = false; _t4BloomCast = false; _t4Sacrificed = false; _t4LockSprites = false; _t4LandCap = 8; T4KeepAgros = false; _t6KeyOk = false; _t6Step = 0;
                if (turn >= 7)
                    Console.WriteLine(KeyStateDump(core, me, _statGameSeq, turn));
                if (turn == 1)
                {
                    _statGameSeq++;
                    Console.WriteLine($"[green-key] game={_statGameSeq} turn=1 S={HandCopies(core, me, NameSpirit) > 0}");
                    Console.WriteLine(KeyStateDump(core, me, _statGameSeq, 1));
                }
                if (turn == 3)
                {
                    Console.WriteLine($"[green-key] game={_statGameSeq} turn=3 S={HandCopies(core, me, NameSpirit) > 0} B={HandCopies(core, me, NameBloom) > 0} R={HandCopies(core, me, NameReturn) > 0} t1S={_t1SpiritCast}");
                    Console.WriteLine(KeyStateDump(core, me, _statGameSeq, 3));
                }
                if (turn == 5)
                {
                    _t5AgrosCast = false;
                    Console.WriteLine($"[green-key] game={_statGameSeq} turn=5 B={HandCopies(core, me, NameBloom) > 0} R={HandCopies(core, me, NameReturn) > 0} A={HandCopies(core, me, NamePanther) > 0} t3S={_t3SpiritCast} t3B={_t3BloomCast} t3BloomGrave={GyHasBloom(core, me)}");
                    Console.WriteLine(KeyStateDump(core, me, _statGameSeq, 5));
                }
                if (turn == 6)
                    Console.WriteLine($"[green-key] game={_statGameSeq} turn=6 t5Agros={_t5AgrosCast}");
            }
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            Card Find(string n) => hand.FirstOrDefault(c => c != null && NameOf(c) == n
                && GameActions.CanAffordCast(core, me, c, 0));

            // A 方案上限实验（2026-12-02）：UseOptionExecutor=true 时，脚本照常判固定段时机
            //（沿用各段入口闸：T1=StartupKeyReady、T3=先手有沃土可付 / 后手池≥6 且沃土可付、
            // T5=T6KeyReady），闸一过即整段改走 GreenOptionExecutor mode 1/2/3，
            // 本回合脚本固定步与牺牲插入全部封掉（_optionApplied）。

            // v16 两段式（用户拍板「Payoff 拆两段式」）：turn==5 先走 Setup（资源转换），
            // 成功后置 _payoffPending 交回权重重观测；兑现点（CastPayoff）每拍重试——
            // 权重路径铺地/打精灵抬供给，直到阿格洛斯可付或回合结束。
            if (UseOptionExecutor && turn == 5 && _payoffPending)
            {
                if (NeuralEnv.GreenOptionExecutor.CastPayoff(core, me))
                {
                    _payoffPending = false;
                    _optionApplied = true; // 兑现完成，封本回合脚本固定段与技能
                    Console.WriteLine($"[green-opt] game={_statGameSeq} turn=5 p{(ReferenceEquals(core.Player1, me) ? 1 : 2)} mode=3-cast ok=True");
                    return null;
                }
                if (!_payoffFailLogged)
                {
                    _payoffFailLogged = true;
                    Console.WriteLine($"[green-opt] game={_statGameSeq} turn=5 p{(ReferenceEquals(core.Player1, me) ? 1 : 2)} mode=3-cast pending " +
                                      $"fail={NeuralEnv.GreenOptionExecutor.LastFail ?? "-"}（首拍不可付，等权重铺地/攒费后逐拍重试）");
                }
                return null; // 兑现点等待：牺牲/归根已由 Setup 完成，脚本固定段不接管
            }

            if (UseOptionExecutor && !_optionTried && (turn == 1 || turn == 3 || turn == 5))
            {
                bool first = ReferenceEquals(core.Player1, me);
                // 2026-12-02：入口闸单源（时机 + 执行器可完成性）。
                bool gate = OptionGateReady(core, me, turn);
                if (gate)
                {
                    _optionTried = true;
                    int mode = turn == 1 ? 1 : turn == 3 ? 2 : 3;
                    bool ok;
                    if (turn == 5)
                    {
                        // 两段式：Setup 后**同一拍立即 Cast**（v16 教训：SimpleAI 在 ForcePlayCard
                        // 返回 null 且无进展时直接收手，本回合不会再调进来——pending 重试永不触发）；
                        // Cast 若不可付，置 _payoffPending 兜底（后续若还有拍则逐拍重试）
                        ok = NeuralEnv.GreenOptionExecutor.SetupPayoff(core, me);
                        if (ok)
                        {
                            if (NeuralEnv.GreenOptionExecutor.CastPayoff(core, me))
                            {
                                _optionApplied = true;
                                Console.WriteLine($"[green-opt] game={_statGameSeq} turn=5 p{(first ? 1 : 2)} mode=3 ok=True（Setup+Cast 同拍完成）");
                                return null;
                            }
                            _payoffPending = false;
                            // 兑现点不可付 → **不 return**，落回脚本 T5/T6 线（此时线上牺牲/归根步
                            // 因缺旗标自然空转）+ 权重路径接管：供给增长后按 9990 分出阿格洛斯
                            //（v17 教训：pending 阻断脚本会让后手 -2；v15 的接管正是胜率来源）
                            Console.WriteLine($"[green-opt] game={_statGameSeq} turn=5 p{(first ? 1 : 2)} mode=3-cast pending " +
                                              $"fail={NeuralEnv.GreenOptionExecutor.LastFail ?? "-"}（Setup 完成，兑现交脚本/权重接管）");
                        }
                    }
                    else
                    {
                        ok = NeuralEnv.GreenOptionExecutor.Apply(core, me, mode);
                    }
                    // 2026-12-02 修复（P3 失败语义）：只有**整段成功**才封本回合脚本固定步；
                    // 失败（无论 Aborted 献前中止 / Broken 献后损局）都不封——脚本 step 机照常接管，
                    // 避免实验期「全献后失败 + 脚本被封锁」的自杀局（docs/GreenOption执行器修复计划_2026-12.md（已删 2026-12-07） §R5）。
                    _optionApplied = ok;
                    string dump = "";
                    if (!ok)
                    {
                        var h = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                            .Where(c => c != null).GroupBy(NameOf)
                            .Select(g => g.Key + "×" + g.Count() + "(" + g.Sum(x => x.GetCounterCount(CardCore.Attribute.CounterRules.CostDownGreenCounter)) + "层)");
                        dump = $" broken={NeuralEnv.GreenOptionExecutor.LastBroken}"
                             + $" mana={core.ElementPool.GetTotalAvailableMana(me)}"
                             + $" pay={core.ElementPool.GetRemainingElementTotal(me)}"
                             + $" pool={PoolCount(core, me)}/{core.ElementPool.GetLandCap(me)}"
                             + $" lay={NeuralEnv.GreenOptionExecutor.LastLayStop ?? "-"}:{NeuralEnv.GreenOptionExecutor.LastNoPickDetail ?? "-"}"
                             + $" det={NeuralEnv.GreenOptionExecutor.LastFailDetail ?? "-"} exile={GyCount(core, me)} hand=[{string.Join(",", h)}]";
                    }
                    Console.WriteLine($"[green-opt] game={_statGameSeq} turn={turn} p{(first ? 1 : 2)} " +
                                      $"mode={mode}{(turn == 5 ? "-setup" : "")} ok={ok} fail={NeuralEnv.GreenOptionExecutor.LastFail ?? "-"}{dump}");
                    if (ok) return null; // 整段已执行，余牌交权重；失败落回脚本原逻辑接管
                }
                // 闸未过 → 落回脚本原逻辑照常等待/权重（时机判断不变）
            }

            if (turn == 1)
            {
                // key 只在本回合**第一步**检查（三张在手就启动）；一旦启动，手牌打出去后不再重查，
                // 否则打完第 1 只小精灵、手里只剩 1 张时 key 变 false，第 2 只永远不出。
                if (_fixedStep == 0 && !StartupKeyReady(core, me)) return null;
                if (ReferenceEquals(core.Player1, me))
                {
                    // 先手 T1（2026-12-01 用户口径）：**只用 2 小精灵，不打沃土**——
                    // 落 1 地（池上限 1）→ 小精灵 → 牺牲（+1 彩）→ 小精灵#2（彩付）；两张精灵的 −4 留在沃土上给 T3。
                    // T1 只有 1 费，2 精灵(2) + 沃土(2) = 4 付不起，所以沃土留手。
                    if (_fixedStep == 0)
                    {
                        var s0 = Find(NameSpirit);
                        if (s0 != null) { _fixedStep = 1; _t1SpiritCast = true; return s0; }
                        return null;
                    }
                    if (_fixedStep == 1)
                    {
                        // 献步：原由 ForceHeroSkill 插入牺牲后置 _t2Sacrificed 放行；2026-12-25 英雄技能退役后
                        // 该位无写入方，T1 线在此止步（回落权重），下两步不可达。
                        if (!_t2Sacrificed) return null;
                        _fixedStep = 2;
                    }
                    if (_fixedStep == 2)
                    {
                        var s1 = Find(NameSpirit);
                        _fixedStep = 3;
                        if (s1 != null) { _segT1Done = true; return s1; }   // T1 线完成：2 精灵 + 牺牲
                    }
                    return null;
                }
                // T2 启动（后手）：小精灵×2 → 沃土（两只小精灵之后的「献 2」原由 ForceHeroSkill 插入；
                // 2026-12-25 英雄技能退役后 _t2Sacrificed 无写入方，沃土步不可达，线在两只精灵后止步）
                if (_fixedStep <= 1)
                {
                    var s = Find(NameSpirit);
                    if (s != null)
                    {
                        if (_fixedStep == 1) _t2SpiritsCast = true;
                        _fixedStep++;
                        return s;
                    }
                }
                if (_fixedStep >= 2 && _t2Sacrificed)
                {
                    var b = Find(NameBloom);
                    if (b != null) { _fixedStep = 3; _segT2Done = true; return b; }   // T2 线完成：4 地
                }
                return null;
            }
            if (turn == 3)
            {
                if (ReferenceEquals(core.Player1, me))
                {
                    // 2026-12-01 用户口径（先手 T3，全段）；2026-12-04 晚改尾段（不打精灵）：
                    // **沃土#2(−4 → 2 费) → 小精灵(1 费，−2 给归根) → 牺牲(5 池地 + 这只精灵 → 彩钳 5)
                    // → 归根(6−2=4，剩 1 彩) → 回铺 5 地 → 沃土#3(全价 6 = 5 地 + 1 彩)**。
                    // 无第 3 只精灵的局：归根全价 6 吃光 5 彩 → 2 只回收精灵 −4 → 沃土#3 2 费（回退分支）。
                    // 先手 T3 池只有 3（1 + 2 落地），后手 T4 线的「池 ≥ 6 才开沃土#2」闸在这里不适用。
                    if (_fixedStep == 0)
                    {
                        var b0 = Find(NameBloom);
                        if (b0 != null) { _fixedStep = 1; _t4BloomCast = true; _t3BloomCast = true; return b0; }
                        return null;
                    }
                    if (_fixedStep == 1)
                    {
                        var s1 = Find(NameSpirit);
                        _fixedStep = 2;
                        if (s1 != null) { _t3SpiritCast = true; return s1; }
                    }
                    if (_fixedStep == 2)
                    {
                        // 献步（同 T1：2026-12-25 起无写入方，T3 先手线在此止步）。
                        if (!_t4Sacrificed) return null;
                        _fixedStep = 3;
                    }
                    if (_fixedStep == 3)
                    {
                        var r1 = Find(NameReturn);
                        _fixedStep = 4;
                        if (r1 != null) { _returnUsedThisTurn = true; return r1; }
                    }
                    if (_fixedStep == 4)
                    {
                        // 只打印「归根已结算」的样本（除外区清空才算回收完成），避免拿到结算前的旧手牌。
                        if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1"
                            && (core.ZoneManager.GetCards(me, Zone.Exile)?.Count ?? 0) <= 1)
                            Console.WriteLine("[dbg-t3rec] exile=" + (core.ZoneManager.GetCards(me, Zone.Exile)?.Count ?? 0)
                                + " hand=" + (core.ZoneManager.GetCards(me, Zone.Hand)?.Count ?? 0)
                                + " pool=" + PoolCount(core, me) + "/" + core.ElementPool.GetLandCap(me)
                                + " L=" + TotalLands(core, me)
                                + " | " + string.Join("|", (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>()).Where(x => x != null).Select(NameOf)));
                        // 2026-12-01 用户口径：回收后 10 张手牌按「两种标记」筛 5 张保留、其余 5 张全铺成绿地——
                        // 这个判定统一在 `LandsAsFodder` 的「两种标记」段（`BuildKeepSet`），PlayLands 直接照办，
                        // 不再在这里调用引擎动作。
                        if (TotalLands(core, me) < 5) return null;   // 回收后先把地铺满 5（沃土#2 后的上限）
                        _fixedStep = 5;
                    }
                    if (_fixedStep == 5)
                    {
                        // 2026-12-04 晚（用户口径，覆盖 2026-12-01 的「必打 2 精灵」）：
                        // **沃土#3 全价付得出时就不打精灵**——回铺 5 地后可用 = 5 地 + 1 彩 = 6，
                        // 刚好等于沃土#3 的 6 费（这在 T3 小精灵已给归根 −2、归根 4 费剩 1 彩时成立）。
                        // 精灵留手 = T5 的 −2 载体/余牌，手牌从 2 张变 4 张；代价是 T3 收尾场上 0 单位。
                        // 只有归根吃光全部彩（手里没有 T3 精灵的局：归根 6 费、彩 0）时，才靠这 2 只精灵的
                        // −4 把沃土#3 压到 2 费——旧口径（65 局里 19 局属于这种）作为**回退分支**保留。
                        var b5 = Find(NameBloom);   // Find 自带 CanAffordCast（全价）
                        if (b5 != null) { _fixedStep = 6; }
                        else if (SpiritsOnField(core, me) >= 2) { _fixedStep = 6; }
                        else
                        {
                            var s5 = Find(NameSpirit);
                            if (s5 != null) return s5;
                            if (HandCopies(core, me, NameSpirit) > 0) return null;
                            _fixedStep = 6;
                        }
                    }
                    if (_fixedStep == 6)
                    {
                        var b6 = Find(NameBloom);                    // 沃土#3：全价 6（5 地 + 1 彩）或精灵 −4 后 2 费（回退分支）；+2 地 → 7 地
                        _fixedStep = 7;
                        if (b6 != null) { _segT3Done = true; return b6; }   // T3 线完成：7 地（5 回铺 + 沃土#3 的 2）
                    }
                    return null;
                }
                // 后手 T4：落 2 地（ShouldLand 铺）→ 沃土#2 → 全献 8 地（原 ForceHeroSkill；2026-12-25 起不可达）→ 归根
                if (_fixedStep == 0)
                {
                    // 地还没铺到 6 或沃土不在手：不推进 step，下一轮再看（不要永久放弃；
                    // 加权出牌仍可在同一回合继续铺地/打别的牌）。
                    if (PoolCount(core, me) >= 6)
                    {
                        var b = Find(NameBloom);
                        if (b != null) { _fixedStep = 1; _t4BloomCast = true; return b; }
                    }
                    return null;
                }
                if (_fixedStep == 1 && _t4Sacrificed)
                {
                    var r = Find(NameReturn);
                    if (r != null) { _returnUsedThisTurn = true; _fixedStep = 2; return r; }
                    _fixedStep = 2;
                }
                // 2026-12-01 用户口径（修 T4 手牌 4→2 漂移）：**2 小精灵留手**（T6 的材料），
                // T4 不再为了沃土#3 的 −4 把精灵打上场（打上场即离手，且 1/1 站不住，实测 T6 起手只剩 2 张）。
                // 沃土#3 改按 6 费硬付，只在**正好铺到 7 地**时打：7 + 2 = 9 地、手 4（2 小精灵 + 归根 + 1 张）；
                // 已经过了 7 地就不再成长（多打一张会把第 4 张手牌顶掉，实测变成地 10 / 手 3）。
                // 即交接计划 §1 的 T4 收尾 15 = 4 手 + 9 地 + 2 墓（墓 = 归根 + 沃土#3，或 归根 + 沃土#2）。
                if (_fixedStep == 2)
                {
                    // 用户口径（2026-12-01）：T4 必须有**两次沃土**——沃土#2（→8 地、献 8）与沃土#3（→10 地）。
                    // 所以归根后先只铺 8 地（LandsAsFodder 那边封 8），这里一到 8 就打沃土#3；8 + 2 = 10 地。
                    // 2026-12-04 试：7/9 → 8/10（后手 T6 的费账 = 2L−6，要 15 需 L=11；9 地收尾时 T6 只有 10 池）。
                    if (TotalLands(core, me) < 8) return null;
                    var b = Find(NameBloom);
                    // 用户口径（2026-12-01）：回收上来的小精灵**允许在 T4 放下去**（减费目标固定给归根），
                    // 所以不再「沃土#3 后收手」；只封地数（_t4LandCap = 10），地不再多铺。
                    _fixedStep = 4; _t4LandCap = 10;
                    if (b != null) { _segT4Done = true; return b; }   // T4 线完成：10 地（8 回铺 + 沃土#3 的 2）
                }
                return null;
            }
            if (turn == 5)
            {
                // 2026-12-01 用户口径（固定序）：**沃土 → 2 小精灵 → 牺牲 → 归根 → 阿格洛斯**。
                // 需要牌集由 IsKeyNeeded 保护，这里直接消费自己的牌。
                // T6 key 锁存（2026-12-01）：回合刚开始、还没出过牌时在这里锁存一次，已锁存则不重算
                //（原 EnsureTurnState 的回合开始锁存已随 WantHeroSkill 退役删除，这里是唯一锁存点；
                // 「不重算」的来由：牺牲会把池里的阿格洛斯清空，重算会误关——献机制退役后暂不触发）。
                if (!_t6KeyOk) _t6KeyOk = T6KeyReady(core, me);
                if (!_t6KeyOk) return null;
                if (ReferenceEquals(core.Player1, me))
                {
                    // 2026-12-01 用户口径（先手 T5，对应后手 T6）：**沃土 → 牺牲 → 归根 → 小精灵(−2 给阿格洛斯) → 阿格洛斯**。
                    // 7 地 + 1 抽到地 = 8 → 沃土 +2 = 10 → 全献 → 归根 6（剩 4 彩）→ 小精灵 1 费（阿格洛斯 15→13）
                    // → 铺回 10 地 → 阿格洛斯 13 = 10 费 + 4 彩 − 1。
                    if (_t6Step == 0)
                    {
                        var b0 = Find(NameBloom);
                        if (b0 != null) { _t6Step = 1; return b0; }
                        _t6Step = 1;                                  // 沃土差费/不在手 → 先走牺牲拿彩（实测差费时 return null 会让整回合空转）
                    }
                    if (_t6Step == 1)
                    {
                        // 献步：2026-12-25 起无写入方，先手 T5 线在沃土后止步（回落权重）。
                        if (!_loopSacrificedThisTurn) return null;
                        _t6Step = 2;
                    }
                    if (_t6Step == 2)
                    {
                        // 牺牲后补打沃土（彩付）——先手 T5 池只有 5~7 时沃土靠彩更容易出。
                        var b2 = Find(NameBloom);
                        if (b2 != null) { _t6Step = 3; return b2; }
                        _t6Step = 3;
                    }
                    if (_t6Step == 3)
                    {
                        var r2 = Find(NameReturn);
                        if (r2 != null) { _t6Step = 4; return r2; }
                        if (HandCopies(core, me, NameReturn) > 0) return null;
                        _t6Step = 4;
                    }
                    if (_t6Step == 4)
                    {
                        // 2026-12-01（先手 T5 费算术，用户「筛选 key 反而降达成率」的成因）：
                        // T5 回收后再铺地，池上限只有 **11**、彩通常剩 **4** → 11+4 = 15，正好等于阿格洛斯全价。
                        // 这一步先打小精灵会把 11 地打成 10 地（1 费），15 立刻变 14 → 阿格洛斯当场变成付不出。
                        // 所以**阿格洛斯已经付得起就先出阿格洛斯**；小精灵只在它差 1~2 费时才是减费载体。
                        var aNow = Find(NamePanther);
                        if (aNow != null) { _t6Step = 6; return aNow; }
                        var s3 = Find(NameSpirit);                    // 差费时的减费载体：一只就够（阿格洛斯只吃一层 −2）
                        if (s3 != null) { _t6Step = 5; return s3; }
                        _t6Step = 5;
                    }
                    if (_t6Step >= 5)
                    {
                        var a4 = Find(NamePanther);
                        if (a4 != null) { _t6Step = 6; return a4; }
                        return null;                                  // 阿格洛斯在手但差费 → 铺地/减费等权重
                    }
                    return null;
                }
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[dbg-t6] step={_t6Step} spirits={SpiritsOnField(core, me)} handS={HandCopies(core, me, NameSpirit)}"
                        + $" handB={HandCopies(core, me, NameBloom)} handR={HandCopies(core, me, NameReturn)} handA={HandCopies(core, me, NamePanther)}"
                        + $" sac={_loopSacrificedThisTurn} pool={PoolCount(core, me)} mana={core.ElementPool.GetTotalAvailableMana(me)}");
                // 步进规则：**手里没有这张牌 → 同一次调用内继续下一步**（否则一次「空返回」就把回合交给权重，
                // 权重又被 IsKeyNeeded 全扣住，整回合一个动作都没有）；**手里有但付不出 → 原地等**攒费。
                if (_t6Step == 0)
                {
                    var b = Find(NameBloom);
                    if (b != null) { _t6Step = 1; return b; }
                    if (HandCopies(core, me, NameBloom) > 0) return null;
                    _t6Step = 1;
                }
                if (_t6Step == 1)
                {
                    if (SpiritsOnField(core, me) < 2)
                    {
                        var s = Find(NameSpirit);
                        if (s != null) return s;
                        if (HandCopies(core, me, NameSpirit) > 0) return null;
                    }
                    _t6Step = 2;
                }
                if (_t6Step == 2)
                {
                    // 献步：2026-12-25 起无写入方，后手 T6 线在 2 小精灵后止步（回落权重）。
                    if (!_loopSacrificedThisTurn) return null;
                    _t6Step = 3;
                }
                if (_t6Step == 3)
                {
                    var r = Find(NameReturn);
                    if (r != null) { _t6Step = 4; return r; }
                    if (HandCopies(core, me, NameReturn) > 0) return null;
                    _t6Step = 4;
                }
                if (_t6Step >= 4)
                {
                    var a = Find(NamePanther);
                    if (a != null) { _t6Step = 5; return a; }
                    return null;                                  // 阿格洛斯在手但差费 → 铺地/减费等权重
                }
                return null;
            }
            if (turn == -5) // 旧 T5 固定线退役（2026-11-30；启动后权重）
            {
                // 2026-11-16 用户拍板：T5 前置小精灵首卡（若在手且沃土还差减费层）——
                // T5 手牌余册通常只够铺到 7 地（第 8 块地不存在），1 费缺口由 −2 折扣补上
                // （沃土 6→4，7−1−4=2 恰付牺牲 2 费）；8 地局同样省 1 费，无副作用。
                if (_fixedStep == 0)
                {
                    if (HandCopies(core, me, NameSpirit) > 0 && HandBloomNeedsLayers(core, me))
                    {
                        var s0 = Find(NameSpirit);
                        if (s0 != null) { _fixedStep = 1; return s0; }
                    }
                    _fixedStep = 1; // 小精灵不在手/用不上 → 直接进沃土步，不卡步
                }
                if (_fixedStep == 1)
                {
                    var b = Find(NameBloom);
                    if (b != null) { _fixedStep = 2; _loopT5Bloom = true; return b; }
                }
                if (_fixedStep == 2 && _loopT5Sacrificed)
                {
                    var r = Find(NameReturn);
                    if (r != null) { _returnUsedThisTurn = true; _fixedStep = 3; return r; }
                }
                // 归根后：暗影豹最优先 → 枯木守卫 → 都没有才让原评分继续沃土。
                if (_fixedStep == 3)
                {
                    var p = Find(NamePanther);
                    if (p != null) { _t5AgrosCast = true; _fixedStep = 4; return p; }
                }
                if (_fixedStep == 4)
                {
                    var g = Find(NameWitheredGuard);
                    if (g != null) { _fixedStep = 5; return g; }
                }
                return null;
            }
            if (turn >= 9999) // 旧 T7 固定线退役（2026-11-30；启动后权重）
            {
                // T7+：阿格洛斯 → 牺牲 → 归根 → 阿格洛斯（刷新）→ 枯木守卫。
                if (_fixedStep == 0)
                {
                    var a = Find(NamePanther);
                    if (a != null) { _fixedStep = 1; return a; }
                    // 场/手都没有阿格洛斯：继续沃土成长，从牌库找阿格洛斯。
                    if (AgrosOnField(core, me) < 2 && HandCopies(core, me, NamePanther) == 0
                        && TotalLands(core, me) < LandMidCap)
                    {
                        var b = Find(NameBloom);
                        if (b != null) return b; // 不推进 step，找到阿格洛斯后下一拍仍从这里出
                    }
                    _fixedStep = 1;
                }
                if (_fixedStep == 1 && _loopSacrificedThisTurn)
                {
                    var r = Find(NameReturn);
                    if (r != null) { _returnUsedThisTurn = true; _fixedStep = 2; return r; }
                    _fixedStep = 2;
                }
                if (_fixedStep == 2 && _loopSacrificedThisTurn)
                {
                    var a = Find(NamePanther);
                    if (a != null) { _fixedStep = 3; return a; }
                    _fixedStep = 3;
                }
                if (_fixedStep == 3 && _loopSacrificedThisTurn)
                {
                    var g = Find(NameWitheredGuard);
                    if (g != null) { _fixedStep = 4; return g; }
                    _fixedStep = 4;
                }
                return null;
            }
            return null;
        }

        /// <summary>A 方案实验（2026-12-02）：镜像 LAE.CountLandFoldEligible（private）——非 key 可作地卡
        /// 张数（CanPlaceAsLand ∧ 无费用降低（绿）指示物 ∧ !IsKeyForLandFold），mode2 后手前置的「≥2 地」计数。</summary>
        private static int CountLandFoldEligible(GameCore core, Player me)
        {
            var keep = GreenPlan.BuildKeepSet(core, me);
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || !ElementPoolSystem.CanPlaceAsLand(c)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (GreenPlan.IsKeyForLandFold(core, me, c, keep)) continue;
                n++;
            }
            return n;
        }

        public override float CardPlayScore(GameCore core, Player me, Card card,
            Func<Card, bool> containsHarmfulAtom, Func<Card, float> totalCost)
        {
            string name = NameOf(card);
            if (name == null) return totalCost(card);
            // 2026-11-30 取反：固定步骤需要牌集里的牌不被权重出牌，只由 ForcePlayCard 按固定序消费。
            if (IsKeyNeeded(core, me, card)) return 0f;

            // T5 标记：只要沃土进入候选/被评分，就认为本回合的沃土环节已经开始（原供技能闸判「沃土后
            // 才许献」；2026-12-25 英雄技能退役后只作状态读数）。
            if (IsLoopT5(core, me) && name == NameBloom) _loopT5Bloom = true;

            // 归根每回合只允许一张。
            if (name == NameReturn && _returnUsedThisTurn) return 0f;

            // T1 固定只打一张小精灵；第二张留给 T3 的「小精灵 → 沃土」。
            if (TurnScale(core, me) == 1 && name == NameSpirit && _fixedStep >= 1) return 0f;

            // T7+：大生物/守卫优先；地到 16 后沃土不再成长。
            if (TurnScale(core, me) >= 7)
            {
                if (name == NamePanther) return 9990f;
                if (name == NameWitheredGuard)
                {
                    // 手里还有阿格洛斯但暂时差费：先铺地/留费，不要把费花在守卫上。
                    var agros = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                        .FirstOrDefault(c => c != null && NameOf(c) == NamePanther);
                    if (agros != null && !GameActions.CanAffordCast(core, me, agros, 0)) return 0f;
                    return 6000f;
                }
                if (name == NameBloom)
                {
                    if (TotalLands(core, me) >= LandMidCap) return 0f;
                    // T7+ 场/手都没有阿格洛斯：沃土最高优先，靠成长从牌库找阿格洛斯。
                    if (AgrosOnField(core, me) < 2 && HandCopies(core, me, NamePanther) == 0)
                        return 9000f;
                }
            }

            // T5 循环结束后的自由阶段：封印/暗影豹付得出时，沃土让位，不要继续无脑跳费。
            if (IsLoopT5(core, me) && _loopT5Sacrificed && name == NameBloom)
            {
                // 只要手里有暗影豹/枯木守卫，沃土就让位——先铺地攒费，再按 豹 > 守卫 出。
                bool keyInHand = HandCopies(core, me, NamePanther) > 0
                    || HandCopies(core, me, NameWitheredGuard) > 0;
                if (keyInHand) return 2500f;
            }

            // 固定计划由 ForcePlayCard 插队执行；这里只负责计划外的盈余出牌（原评分逻辑）。
            if (InScriptTurn(core, me, out int scriptTurn))
            {
                // T7 暗影豹：**费一够立刻落地**（高于一切）——循环/补地都是为它服务，
                // 见底的费被下一张归根/沃土吃掉就永远出不来（2026-11-15 实测：12 地仍 0 次施放）。
                if (scriptTurn == 7 && name == NamePanther && GameActions.CanAffordCast(core, me, card, 0))
                    return 9990f;
                bool first = IsFirstEffectThisTurn(core, me);
                bool spiritOnField = HasSpiritOnField(core, me);
                float s = ScriptScore(core, me, scriptTurn, name, first, spiritOnField);
                if (s > 0f) return s;
            }

            if (RampNames.Contains(name))
            {
                // 成长是引擎（2026-11-15 用户定案：中期目标=先凑 9 费出虚化保命）：
                // 9 地之前成长最高优先（尽快到 9 费）；9 地后让位给虚化/枯竭/暗影豹。
                int lands = TotalLands(core, me);
                bool holdsKey = HandCopies(core, me, NamePanther) > 0;
                float ramp;
                if (lands < EarlyLandDump) ramp = 5600f;                       // 起步：先铺地
                else if (lands < GateLands) ramp = 5400f;                      // 冲 9 费（虚化门槛）
                else if (holdsKey && lands < 11) ramp = 3000f;                 // 手里有暗影豹：冲 11 费
                else ramp = 2200f;                                             // 中期：让位给保命/清场
                if (lands >= LandTarget) ramp = 1200f;                          // 20 地后收手
                // 首卡/减费链：本回合还没出牌的萌芽/沃土最赚。
                // 【口径已过时 2026-11-30】小精灵减费门槛改「专一」（GateId=Devotion，预组卡组是纯的——奖励无条件
                // 触发；2026-12-13 起不纯的卡组专一无效，预组不受影响）——
                // 「首卡门」不再存在，减费不再依赖出牌次序；本行 +800 的首卡偏好保留为顺序习惯，评分未跟调。
                if (IsFirstEffectThisTurn(core, me)) ramp += 800f;
                return ramp;
            }

            if (name == NameSpirit)
            {
                // 小精灵（2026-11-15 用户定案：**每回合只要有就必须是第一张牌**，从头到尾不变）——
                // 首卡全额优先（8000），把 −2 层减费交出去；不是首卡时只是普通 1 费 4 甲填线。
                // 价值口径（2026-11-16）：第一只 = 1/1 + 4 甲（2026-12-06 核对：FXGREEN09 value=4，
                // 旧注释误写 2 甲）+ 减 2 费；第二只只值 2。评分是历史启发式，未随护甲数重算。
                // 【口径已过时 2026-11-30】小精灵门槛改「专一」（Devotion，预组卡组为纯=真；2026-12-13 起不纯的
                // 卡组专一无效）——每只登场都给
                // −2 层减费，非首卡 2000 分低估；首/非首评分保留未跟调（固定序 T1/T3 实际仍首卡出，影响小）。
                // 2026-11-30：小精灵不再是首卡门；启动后让位给阿格洛斯（权重下调，避免 1 费填线抢终端）。
                return IsFirstEffectThisTurn(core, me) ? 1500f : 800f;
            }

            if (EraseNames.Contains(name))
            {
                // 2026-11-15 枯竭改为**全取**：对手元素池有几块抹几块——池里有地就打，
                // 不再按「对手哪类最多」挑目标（凋零/溃散退组后那套多选逻辑一并删除）。
                return OpponentLands(core, me) > 0 ? 6200f : 200f;
            }

            if (name == NameReturn)
            {
                // 2026-11-30 用户口径：T5 起先牺牲再归根，不能拆；没牺牲前归根不打（0 分闸）。
                // 2026-12-25：英雄技能退役后 _loopSacrificedThisTurn 无写入方——本闸在刻度 ≥5 恒 0 分，
                // 即权重路径在 T5+ 不再主动打归根（固定线的归根步同样不可达）；待牺牲回归后一并重接。
                if (TurnScale(core, me) >= 5 && !_loopSacrificedThisTurn) return 0f;
                // 归根=轮转的回收口（2026-11-15 用户口径）：**只要费够，穿插回收是纯收益**——
                // 「回收 + 牺牲 + 生物」能整链打出来时，回收排到最前（6500），让这一手既捞牌又凑费。
                if (CanChainReturnBeast(core, me)) return 6500f;
                int gy = GyCount(core, me); // GyCount：2026-12-25 起读除外区（归根=除外区全部回手）
                // 全取归根（净 5 绿）：除外区 ≥5 张就是循环收益峰值，优先于普通铺场。
                if (gy >= 5) return 7600f;
                int coreGy = CoreInGraveyard(core, me);
                if (coreGy > 0) return 3400f;
                if (gy >= 2) return 2400f;
                return 300f;
            }

            if (name == NamePanther)
            {
                // 2026-11-30：阿格洛斯 15（2 小精灵减绿后 12）；付得出就最高优先（T5 目标）。
                if (GameActions.CanAffordCast(core, me, card, 0)) return 9990f;
                int lands = TotalLands(core, me);
                if (lands >= LandTarget) return 7000f;
                return lands >= GateLands ? 3400f : 1600f;
            }

            return totalCost(card);
        }
    }
}
