using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：留牌/弃牌/铺地判定（ShouldHold/ShouldLand/燃料地）；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        /// <summary>攒牌闸（用户口径「关键牌抽到留一张在手里」）：
        /// 枯竭——对手元素池没有地时留手（全取不需要挑类型，有地就打）；
        /// 暗影豹——地/钱没到位（&lt;见 PantherMinTotal）先留手，别当费牌打掉；
        /// 归根——墓地没有核心组件、且墓地不足 2 张时留手。</summary>
        public override bool ShouldHold(GameCore core, Player me, Card card)
        {
            // 2026-12-01 用户口径（先手 T3 收尾态 = 7 地 / 2 手 / **场 2 小精灵**）：
            // 场上已经站了 2 只之后，手里的小精灵不再下场（多下的那只会把收尾从 2 手压成 1 手）。
            if (TurnScale(core, me) == 3 && ReferenceEquals(core.Player1, me)
                && NameOf(card) == NameSpirit && SpiritsOnField(core, me) >= 2) return true;
            // 2026-11-30 取反：固定步骤需要牌集里的牌必须留到固定序，不走权重。
            if (IsKeyNeeded(core, me, card)) return true;
            // 2026-11-18 用户定案：T5 牺牲后（含 T7+）——先铺完非 key 牌再打归根（顺序：牺牲 → 铺非 key → 回收）
            if ((LoopT5PostSacrifice || T7PostSacrifice) && (card as IHasName)?.CardName == NameReturn)
            {
                var handNow = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
                bool nonKeyLeft = handNow.Any(hc => hc != null && (hc as IHasName)?.CardName != NameReturn && (hc as IHasName)?.CardName != NamePanther);
                if (nonKeyLeft) return true;   // 手里还有非 key 牌 → 先不打归根
            }
            // 2026-11-18 用户定案：T5 牺牲后固定序收尾——**不再打小精灵/沃土**（只铺地），
            // 让 归根 → 牺牲 → 归根 → 阿格洛斯 成为最后动作，手里只留 1 张 key（归根/阿格洛斯）。
            if (LoopT5PostSacrifice && ((card as IHasName)?.CardName == NameSpirit || (card as IHasName)?.CardName == NameBloom)) return true;
            // T1 固定只打一张小精灵；第二张留到 T3。
            if (TurnScale(core, me) == 1 && NameOf(card) == NameSpirit && _fixedStep >= 1)
                return true;
            // 归根：每回合最多一张，且必须等牺牲完成后再打。
            if (NameOf(card) == NameReturn)
            {
                if (TurnScale(core, me) >= 7 && _loopSacrificedThisTurn && !_returnUsedThisTurn)
                    return false; // T7 牺牲后必须把这张归根打出去
                if (_returnUsedThisTurn) return true;
                // 2026-11-30 用户口径：**先牺牲、再归根是固定动作对，不能拆**；没牺牲前归根留手，
                // 避免「先归根、再纯牺牲」——纯牺牲一定亏（彩/地/小精灵白送，没有回收）。
                if (TurnScale(core, me) >= 5 && !_loopSacrificedThisTurn) return true;
            }
            // 脚本回合（T3 收尾回收 / T5 循环）：回收必须能落地，不能被动「墓地不足 2 张」的攒牌闸拦住。
            // 但 T5 循环（2026-11-15）多一条：**同一回合的第二张归根不打**——墓地只剩 1 张时打回收
            // 等于白扔 4 费，把留给对手回合贴虚化的钱花光（实测 T5 第二次归根只捞 1 张）。
            if (InScriptTurn(core, me, out int scriptTurn) && NameOf(card) == NameReturn)
            {
                // T5 固定序：只要墓地里有沃土，第一张归根就允许打（哪怕墓地<3 张）——
                // 否则新卡组把 虚化/豹 换掉后墓地常常只有 2 张，归根被攒住、T5 沃土出不来。
                if (scriptTurn == 5 && GyHasBloom(core, me)) return false;
                if (scriptTurn == 5 || scriptTurn == 7) return GyCount(core, me) < 3;
                return false;
            }
            // T7 暗影豹：费一够就打出去——旧的「地 <11 先留手」会正好卡在「牺牲+补地后
            // 够 12 费」这一拍上，豹被攒在手里直到回合结束（2026-11-15 探针实测 hold=True）。
            if (scriptTurn == 7 && NameOf(card) == NamePanther) return false;
            // T7 起（用户口径：T7 才是留费开虚化的回合）：手里有虚化时，**留 3 费**给下一拍对手回合，
            // 非终端牌如果会花掉这 3 费就留手；暗影豹/荒原猎兽仍可打（它们是终端，不为虚化让路）。
            if (TurnScale(core, me) >= 7
                && ReferenceEquals(core.TurnEngine.TurnPlayer, me)
                && HandCopies(core, me, NameVeil) > 0
                && NameOf(card) != NameVeil
                && NameOf(card) != NamePanther && NameOf(card) != NameBeast)
            {
                int cost = (int)Math.Ceiling(GameActions.GetCardCost(card, 0).Total - 1e-4f);
                if (AvailableMana(core, me) - cost < VeilMana) return true;
            }
            return ShouldHoldStatic(core, me, card);
        }

        // ======================================== 地牌 ========================================

        /// <summary>铺地口径（2026-11-15 用户口径「轮转」）：铺到 12 地为止，手牌是地牌的主要来源——
        /// 牺牲把横置地打进墓地 → 手牌补新地 → 归根再把墓地那批捞回手（卡不消耗，只是换区）。
        /// 不当土地：归根（回收口）与核心件（枯竭/虚化/暗影豹）；小精灵/沃土只在**多册**时拿一张去铺，
        /// 保证手里始终留一张能打（小精灵=首卡连招，沃土=成长引擎）。</summary>
        public override bool ShouldLand(GameCore core, Player me, Card card)
            => LandsAsFodder(core, me, card, NameOf(card));

        /// <summary>顶地数（2026-11-15）：主循环每轮都尝试把手牌铺到 12 地——牺牲腾出槽位后立刻补回来，
        /// 这是「一张地出两份费」轮转的前提。</summary>
        public override bool WantsLandTopUp(GameCore core, Player me)
            => TotalLands(core, me) < LandTarget;
        public override bool WantLand(GameCore core, Player me, Card card)
            => LandsAsFodder(core, me, card, NameOf(card));

        /// <summary>这张牌能不能当土地打（ShouldLand/WantLand/LandInHand 共用单口径）：
        /// 12 地封顶；核心件（枯竭/虚化/暗影豹）与虚化永不当土地；带了「费用降低（绿）」指示物的牌也不当；
        /// 小精灵/沃土/归根 各留一张，多册才铺——**手里实在没有别的可铺的牌**时允许拿归根兜底
        /// （14 张、还能被自己回收），否则地数会卡在 1~2 不动，成长永远开不出来。</summary>
        private static bool LandsAsFodder(GameCore core, Player me, Card card, string name)
        {
            if (name == null) return false;
            // ===== 2026-12-01「两种标记」：脚本回合（自方第 1/2/3 次行动）的唯一判定源 =====
            // keep 集之外**全部可当绿地**（绿预组没有不能当绿地的卡）。T1/T2、T3/T4、T5/T6 全部走这里；
            // 只有 T7+（脚本线之后）才落回下面的旧规则串。
            var keep = BuildKeepSet(core, me);
            if (keep != null)
            {
                // 带「费用降低（绿）」的牌永远是 key（T1 叠出来的 −4 要留到 T3），先于一切规则保留
                if (card != null && card.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return false;
                if (TurnScale(core, me) == 3 && TotalLands(core, me) >= _t4LandCap) return false;
                if (TurnScale(core, me) >= 5 && TotalLands(core, me) >= LandTarget) return false;
                return !keep.Contains(card);
            }
            // 2026-12-01 用户口径（T4 收尾 = 4 手 + 9 地 + 2 墓，且 T4 必须是两次沃土）：
            // 归根后先封 7 地（等沃土#3 的 +2 变成 9 地）；沃土#3 打完后封 9 地，不再多铺（多铺会顶掉第 4 张手牌）。
            if (TurnScale(core, me) == 3)
            {
                if (TotalLands(core, me) >= _t4LandCap) return false;
            }
            // 带「费用降低（绿）」指示物的牌**先于一切规则**不当土地（2026-11-16 §4.4 阶段A实证）：
            // 循环卡组保留数分支原先提前 return 绕过了下方两处同名保护，T1 小精灵的 −2 折扣沃土
            // 在 T3 被铺进元素池 → 手里沃土全价 6 付不起 → T3 固定序断链（dbg-land 实证折扣卡 True 可铺）。
            if (card != null && card.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return false;
            // 地牌极限 = 11 起步 + 沃土抽牌，上限 16；到顶后不再铺地/成长。
            if (TotalLands(core, me) >= LandMidCap) return false;
            // 2026-11-30 启动项：T2 先铺 2 地；T4 再铺 2 地到 6（沃土/归根/小精灵不当土地）。
            if (IsLoopDeck(core, me))
            {
                int t = TurnScale(core, me);
                int target = t == 1 ? 2 : t == 3 ? (T4KeepAgros ? 10 : 6) : -1;
                if (target > 0 && TotalLands(core, me) < target)
                {
                    // 2026-11-30 用户口径：固定步骤需要的牌**取反**——需要牌集内的牌不铺地/不献祭；
                    // 其余牌（补集）自由。需要牌集按当前回合的固定段算，不再做数量/优先级补丁。
                    if (IsKeyNeeded(core, me, card)) return false;
                    // T4 回收后留 1 张阿格洛斯给 T5（多出来的才可以铺地）。
                    if (t == 3 && T4KeepAgros && name == NamePanther
                        && HandCopies(core, me, NamePanther) <= 1) return false;
                    return true;
                }
            }
            // 2026-12-01 修正（用户口径「回收后放地要能筛选 key」）：T5 起阿格洛斯**多册可以铺地**——
            // 只留 1 张当终端，多出来的同名册是「余牌」，可以当土地换费。
            // 旧规则一刀切「T5 起阿格洛斯永不当土地」，实测害了三局 key 齐却做不完的局：
            // 沃土把 3~4 张阿格洛斯拉进池、归根又原样捞回手，手里全是阿格洛斯，可铺地牌只剩 8~9 张
            // → 到不了 11 地（11 地 + 4 彩 = 15 才够费）。改成「多册才铺」后与 T4 的 T4KeepAgros 同口径。
            if (TurnScale(core, me) >= 5 && name == NamePanther)
            {
                // 多册：余牌可铺（只留 1 张当终端）。
                // 2026-12-01 晚实测（已回退）：「单张也铺进池、等牺牲后归根捞回」这条路跑不通——
                // PlayLands 的 unaffordable 快照根本不含它，转化 0 局；只放宽 key 闸反而让固定线在弱局空转。
                return HandCopies(core, me, NamePanther) > 1;
            }
            // 启动后（tScale ≥5）：手牌铺地停在 11（LandTarget）；沃土抽牌拉进池的可以继续涨到 16。
            if (TurnScale(core, me) >= 5 && TotalLands(core, me) >= LandTarget) return false;
            // 2026-11-30：T4 回收后留 1 张阿格洛斯在手里给 T5（不铺成地；铺成地会被 T5 的牺牲送墓，
            // 反而要再等一张归根才能捞回）。
            if (T4KeepAgros && TurnScale(core, me) == 3 && name == NamePanther) return false;
            // §4.3 阶段B（2026-11-16）：T1 第一块地优先「非 key 未知地=阿格洛斯」——单张也铺：
            // 池中阿格洛斯仍算可用（§4.5 三位置口径），牺牲/归根随时回收；占着手牌位反而在 T5
            // 少一块可铺余册（7 地费线缺 1 的成因之一）。没有阿格洛斯时不空过：余册兜底（落到下方
            // 保留数规则，仍不烧 T3 key 的小精灵/沃土首册）。
            if (IsLoopDeck(core, me) && TurnScale(core, me) == 1 && TotalLands(core, me) < 1)
            {
                if (name == NamePanther) return true;
                if (HandCopies(core, me, NamePanther) > 0) return false;
            }
            // 2026-11-18 用户定案：T5 牺牲后（含 T7+）——**先把手里的非 key 牌全部铺进地牌池，再归根回收**
            if ((LoopT5PostSacrifice || T7PostSacrifice) && name != NameReturn && name != NamePanther) return true;

            // 每阶段 key 需要几张：超出需要数量的同名卡才是余牌，可铺地。
            if (IsLoopDeck(core, me) && (name == NameSpirit || name == NameBloom
                || name == NameReturn || name == NamePanther))
            {
                int n = TurnScale(core, me);
                int need;
                if (n <= 1) need = name == NameSpirit ? 2 : name == NameBloom ? 2 : name == NameReturn ? 1 : 0;
                else if (n == 3) need = name == NameSpirit ? 1 : name == NameBloom ? 2 : name == NameReturn ? 1 : 0;
                // T5 小精灵不是 key：优先当第二块地补到 8 费；阿格洛斯牺牲后留 1 张召唤。
                // 2026-12-01 实测（实验 K 已回退）：先手 T5 留 1 张精灵当减费载体 → 线 13→8、胜 18→15。
                // 原因=T5 的费账没有余量（11 地 + 4 彩 = 15），少烧 1 张 = 少 1 地 = 少 1 费，直接杀死线。
                else if (n == 5) need = name == NameSpirit
                    ? 0
                    : name == NameBloom ? 1 : name == NameReturn ? 1
                    : name == NamePanther ? (LoopT5PostSacrifice ? 1 : 0) : 1;
                else need = name == NameSpirit ? 0 : name == NameBloom ? 0 : name == NameReturn ? 1 : 1;
                return HandCopies(core, me, name) > need;
            }
            // T1 固定只铺 1 张“未知”（阿格洛斯），不能把 key 小精灵/沃土铺掉，也不能铺到上限。
            if (TurnScale(core, me) == 1)
            {
                if (name != NamePanther) return false;
                if (TotalLands(core, me) >= 1) return false;
            }
            // T5 之前 key = 小精灵×2 / 沃土×2 / 归根×1，不能当地铺掉；
            // T5 之后 key 变成 归根 + 阿格洛斯。
            if (TurnScale(core, me) < 5)
            {
                // 按数量保留：2 小精灵 / 2 沃土 / 1 归根 是 key；多出来的才算余牌。
                if (name == NameSpirit) return HandCopies(core, me, NameSpirit) > 2;
                if (name == NameBloom) return HandCopies(core, me, NameBloom) > 2;
                if (name == NameReturn) return HandCopies(core, me, NameReturn) > 1;
            }
            // 带「费用降低（绿）」的沃土绝不当土地——T1 的 −2 必须留到 T3 叠第二层（6→2）。
            if (card != null && card.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return false;
            // T1 固定铺小精灵，不铺封印——否则 T5 手牌只剩 1 张未知。
            if (IsLoopDeck(core, me) && core.TurnEngine != null
                && TurnScale(core, me) == 1 && name == NameSeal) return false;
            // 阿格洛斯 T1~T4 可当“未知”铺地（启动段需要）；T5 起是终端，不再当土地（T4 回收后留手）。
            if (name == NamePanther && core.TurnEngine != null
                && TurnScale(core, me) >= 5) return false;
            // 2026-11-16 全取循环：key 只剩一张归根，其余卡全部可以当地填池到上限
            //（此前 沃土/小精灵 被 T3/T5 保护，导致 T5 0 地、整套卡死）。
            if (TotalReturnCopies(core, me) >= 5)
            {
                // T5 牺牲后：11 张可当地牌全部铺下去（含沃土/小精灵），只留 1 张归根做 key。
                if (LoopT5PostSacrifice)
                {
                    // T5 之后 key = 1 张归根 + 1 张阿格洛斯；多出来的同名卡按数量保留，余牌可以铺地。
                    if (name == NameReturn) return HandCopies(core, me, NameReturn) > 1;
                    if (name == NamePanther) return HandCopies(core, me, NamePanther) > 1;
                    return true;
                }
                // T7+ 牺牲后：铺到上限 16，保留 1 张枯木守卫做循环件。
                if (T7PostSacrifice)
                {
                    if (name == NameReturn || name == NamePanther) return false;
                    if (name == NameWitheredGuard) return HandCopies(core, me, NameWitheredGuard) > 1;
                    return true;
                }
                if (name == NameReturn) return HandCopies(core, me, NameReturn) > 1;
                // 沃土绝不当土地：T3/T5 各一张是固定成长/循环材料。
                if (name == NameBloom) return false;
                // T3 之前留一张小精灵给沃土 −2；T5 循环不需要再下小精灵，两张都可以铺成地。
                if (name == NameSpirit && !IsLoopT5(core, me))
                    return HandCopies(core, me, NameSpirit) > 1;
                return true;
            }
            if (TotalLands(core, me) >= LandMidCap) return false;
            // 带「费用降低（绿）」指示物的牌**先于一切规则**保护——那是 T1/T3 小精灵叠出来的
            // 两层 −2（沃土 6→2 的唯一来源），铺成地等于把连招的核心烧掉（2026-11-15 实测：
            // T1 折扣过的那张沃土被 T3 的开局落地吃掉，导致 T3 沃土永远只能 4 费）。
            if (card != null && card.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return false;
            // 脚本回合（T3/T5/T7）：**归根与沃土都不当土地**——它们分别负责回收和成长，铺成地线就断了。
            // 例外（用户 T3 推导）：手里有 ≥2 张归根时，可以拿一张铺地（另一张留着打回收）。
            if (InScriptTurn(core, me, out int st))
            {
                // **T3 优先铺满 3 地**（2026-11-16 用户口径）：T3 地 <3 时，除 沃土/虚化 外都可垫地；
                // 小精灵留 1 只打首卡，多册才铺；归根/暗影豹单张也垫（先把 3 地铺满再谈 T5/T7）。
                if (st == 3 && TotalLands(core, me) < 3)
                {
                    // 母巢=新胜点，T3 垫地也不许烧；沃土/虚化同样保护。
                    if (name == NameBloom || name == NameVeil
                        || name == NameBattleNest || name == NameLifelinkNest || name == NameWorkerNest
                        || name == NameRecycle || name == NameSeal) return false;
                    if (name == NameSpirit) return HandCopies(core, me, NameSpirit) >= 2;
                    return true;
                }
                // **T5/T7 的沃土是成长目标，永不当土地**：T5 归根把沃土捞回手后，PlayLands 先把它
                // 铺进元素池，T5 就永远打不出沃土。T3 例外——T3 允许把多册的 6 费沃土铺地凑 3 地，
                // 只要带减费指示物的那张仍被上面的保护闸挡住（T3 跳费的旧口径）。
                if (st >= 5 && name == NameBloom) return false;
                // T5 循环（2026-11-15 用户口径）：手里**各留一张**小精灵 / 归根 / 虚化——
                // 它们是下一回合「小精灵 → 牺牲 → 回收」的循环材料，铺成地等于把循环断掉。
                // 注意判定用「手牌张数」而不是「手牌+墓地+地池」：池里/墓地里的归根救不了本回合要打的这张
                //（旧口径 ReturnAvailable≥2 会把手里唯一一张归根铺掉，T5 回收永远打不出来）。
                if (name == NameReturn) return HandCopies(core, me, NameReturn) >= 2;
                // T5 固定序（2026-11-15 用户口径）：小精灵（首卡）→ 祭小精灵+灰地 → 归根（捞回 沃土+小精灵×2）
                // → **两只小精灵都当土地补绿** → 沃土。手里有沃土且还差费时，小精灵（包括最后一张）
                // 也铺地；这是 T5 把 8 块地全变成绿、凑出沃土 6 费的唯一来源。
                if (name == NameSpirit)
                {
                    if (st == 5 && HandCopies(core, me, NameBloom) > 0 && BloomShort(core, me)) return true;
                    return HandCopies(core, me, NameSpirit) >= 2;
                }
                // 虚化：**永远留一张在手里**给对手回合的响应窗（T3 也不能铺掉最后一张——
                // 旧口径 T3 允许当补地材料，实测把唯一的虚化铺进池后 T4 就贴不出无实体了）；多册才铺。
                if (name == NameVeil) return HandCopies(core, me, NameVeil) >= 2;
            }
            // 2026-11-15 晚（豹减速线配套）：**豹不再当土地铺**——T3 旧口径允许拿豹凑 3 地，
            // 实测把豹烧进元素池后再也回不来（池不满就不祭、归根只捞墓地），直接废掉唯一胜点。
            // 现在小精灵 20 张，T3 有足够铺地材料，豹一律留手。
            if (CoreNames.Contains(name)) return false;  // 核心件（含虚化）不当土地
            // 带了「费用降低（绿）」指示物的牌绝不当土地铺——那是小精灵首卡给的折扣，
            // 铺成地=把 2 层折扣直接吞掉（2026-11-15 用户抓到的 T3 连招打空）。
            if (card != null && card.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) return false;
            // 2026-11-15 用户口径：**6 地之前每回合都要用手牌把地铺到上限**（运转的地基），
            // 但要给 T3 线留牌：小精灵/沃土各留一张（只有多册、或者手里真没别的可铺时才拿去铺）。
            if (TotalLands(core, me) < EarlyFill)
            {
                if (name == NameSpirit || name == NameBloom)
                    return HandCopies(core, me, name) > 1 || !OtherLandFodderExists(core, me, card);
                return true;
            }
            int copies = HandCopies(core, me, name);
            if (name == NameSpirit || name == NameBloom || name == NameReturn)
            {
                if (copies > 1) return true;
                return !OtherLandFodderExists(core, me, card);   // 兜底：没别的可铺就只能铺它（否则地数卡死）
            }
            return true;
        }

        /// <summary>手里除了这张之外，还有没有别的可当土地的牌（兜底判定用）。</summary>
        private static bool OtherLandFodderExists(GameCore core, Player me, Card exclude)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || ReferenceEquals(c, exclude)) continue;
                string n = NameOf(c);
                if (n == null) continue;
                if (CoreNames.Contains(n)) continue;
                if (c.GetCounterCount(CounterRules.CostDownGreenCounter) > 0) continue;
                if (n == NameSpirit || n == NameBloom || n == NameReturn)
                {
                    if (HandCopies(core, me, n) > 1) return true;
                }
                else return true;
            }
            return false;
        }

        /// <summary>手里还能当土地打的张数（轮转补费时 PlayLands 立刻能用上的额度）。</summary>
        private static int LandInHand(GameCore core, Player me)
        {
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && LandsAsFodder(core, me, c, NameOf(c))) n++;
            return n;
        }

        /// <summary>铺地优先级：先铺富余的成长件（沃土最多、其次萌芽），再铺小精灵，核心件垫底。
        /// v24（2026-12-01 P2）：函数体下沉 GreenPlan.LandBurnPriority（LAE 铺地 macro 行挑牌共用单源；
        /// 本实现本就不读 totalCost 参数）。</summary>
        public override float LandPriority(GameCore core, Player me, Card card, Func<Card, float> totalCost)
            => GreenPlan.LandBurnPriority(core, me, card);
        /// <summary>绿地起步（成长/小精灵都要绿），够 3 块后补灰。
        /// v24：函数体下沉 GreenPlan.LandColor。</summary>
        public override ManaType? LandColorChoice(GameCore core, Player me, Card card)
            => GreenPlan.LandColor(core, me, card);
    }
}
