using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：状态判据与英雄技能块（Tapped*/KeepSet/启动就绪/ScriptScore/HeroSkill）；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        /// <summary>元素池里**已横置**的地（按 Card 实例集合；池的横置状态记在 PooledCard 上，不在 Card 上）。</summary>
        private static HashSet<Card> TappedPoolCards(GameCore core, Player me)
        {
            var set = new HashSet<Card>();
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && pc.IsTapped && pc.SourceCard != null) set.Add(pc.SourceCard);
            return set;
        }

        /// <summary>自方地牌池里已横置的地张数（脚本判定「够不够祭」用）。</summary>
        private static int TappedLands(GameCore core, Player me)
            => core.ElementPool.GetPooledCards(me).Count(pc => pc != null && pc.IsTapped);

        /// <summary>自方场上是否还有小精灵（脚本 T5 的牺牲材料）。</summary>
        private static bool HasSpiritOnField(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Any(c => c != null && c.IsAlive && NameOf(c) == NameSpirit);

        /// <summary>**保留集合 = 「能不能进地」的唯一真源**（2026-12-01 用户口径「两种标记」）。
        /// 只覆盖脚本回合（自方第 1/2/3 次行动）；`null` = 不在脚本回合，交回旧规则。
        /// 语义：keep 之外的牌**全部可以直接铺成绿地**（绿预组没有不能当绿地的卡）。
        /// 各段需要几张按 `docs/绿预组策略执行.md` 的 key 阶梯：
        /// - T2/T1：2 小精灵 + 1 沃土（+1 归根留后手）
        /// - T4/T3：沃土 + 归根 + 2 小精灵（先手 T3 归根前只要 1 只——另一只本回合会打掉再由归根捞回）
        /// - T6/T5：沃土 + 归根 + 2 小精灵 + 1 阿格洛斯（阿格洛斯留给「池中」那一张，多册余牌可铺）
        /// 沃土优先保带「费用降低（绿）」指示物的那张（T1 叠出来的 −4）。</summary>
        private static HashSet<Card> BuildKeepSet(GameCore core, Player me)
            // v24（2026-12-01 P2）：函数体下沉 GreenPlan.BuildKeepSet（观测 g[107]、v25 起 g[109]/铺地折叠/keepLabels 共用单源），
            // 此处委托——分段口径（T2/T4/T5-T6 的 needS/B/R/A 与沃土折扣层排序）见 GreenPlan 注释，值不变。
            => GreenPlan.BuildKeepSet(core, me);

        /// <summary>2026-11-30 启动项牺牲就绪：T2 两只小精灵后献 2 小精灵（2 彩）；
        /// T4 沃土#2 生效（8 地）后献 8 地（8 彩）。按本回合手牌/池判定，不绑死牌序。</summary>
        private bool IsStartupSacrificeReady(GameCore core, Player me)
        {
            int t = TurnScale(core, me);
            if (t == 1 && Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-startup] key={StartupKeyReady(core, me)} cast={_t2SpiritsCast} field={SpiritsOnField(core, me)} bloom={HandCopies(core, me, NameBloom)} ret={HandCopies(core, me, NameReturn)}");
            if (t == 1)
            {
                // 先手 T1（2026-12-01 用户口径）：第 1 只小精灵上场后立刻牺牲（+1 彩）给第 2 只付费；
                // 沃土不在 T1 打，所以不要求手里有沃土。
                if (ReferenceEquals(core.Player1, me))
                    return _fixedStep >= 1 && !_t2Sacrificed && SpiritsOnField(core, me) >= 1;
                return _t2SpiritsCast && SpiritsOnField(core, me) >= 2
                       && HandCopies(core, me, NameBloom) > 0;
            }
            if (t == 3)
            {
                // 先手 T3（2026-12-01 用户口径，固定序 **沃土 → 小精灵 → 牺牲 → 归根**）：
                // 必须等小精灵步打完（`_fixedStep >= 2`）才允许牺牲，否则技能会抢在精灵前把 5 张地献光，
                // 归根 6 费就付不出来（实测 21 局死在「沃土→牺牲→小精灵」）。后手 T4 仍要 8 地。
                if (ReferenceEquals(core.Player1, me))
                    return _fixedStep >= 2 && !_t4Sacrificed && HandCopies(core, me, NameReturn) > 0;
                return _t4BloomCast && !_t4Sacrificed
                       && HandCopies(core, me, NameReturn) > 0
                       && PoolCount(core, me) >= 8;
            }
            return false;
        }

        /// <summary>2026-11-30 T2 启动项 key：**2 小精灵 + 1 沃土**——这三张在手就启动固定 T2；
        /// 归根不要求（归根是 T4 段的 key）。按本回合手牌判定，不绑死牌序。</summary>
        private static bool StartupKeyReady(GameCore core, Player me)
            => GreenPlan.StartupKeyReady(core, me); // v24：下沉 GreenPlan（OpenT2 option 前置同源）

        /// <summary>2026-12-01 用户口径（"池中阿格洛斯"）：**T6 不新增 key**——T2 开局 + T4 回收已经把
        /// T6 固定线要的牌留在手里：实测（seed 20261201，后手到 T6 的 13 局里 T4 线跑完的 7 局）
        /// **2 小精灵 7/7、归根 6/7**，剩下 1 张余牌 = 沃土 3/7、阿格洛斯 2/7、小精灵 1/7。
        /// 所以 T6 的成立条件只剩**池中有阿格洛斯**（它在池里当土地，等归根回收；2026-12-04 起
        /// 有归根在手时墓里的同名册同样算，见下方）。
        /// 旧的严 key（2 小精灵 + 2 沃土 + 2 归根 + 池中阿格洛斯）作废：T4 尾段只打 1 张沃土#3、
        /// 1 张归根，手里不可能再有第 2 张 → 严 key 永不成立 → `_t6KeyOk` 恒 false →
        /// T6 固定段与牺牲闸全关（阿格洛斯 0 的直接原因之一）。</summary>
        private static bool T6KeyReady(GameCore core, Player me)
            // 先手 T5 / 后手 T6 共用：池中有阿格洛斯即成立。
            // 2026-12-01 晚实测（已回退）：放宽成「手里有阿格洛斯 + 归根也算」→ 先手 T5 15→12、先手胜 28→24、
            // 绿胜 34→29，且手里那张根本没被铺进池（转化 0 局）——只会让固定线在弱局里空转。
            // 2026-12-04 用户口径：**有归根在手时墓里的阿格洛斯也算存在**（牺牲把池送墓、归根把墓回手），
            // 口径落在 GreenPlan.T6KeyReady（池 ∪ 墓），手牌仍不算。
            => GreenPlan.T6KeyReady(core, me);

        /// <summary>2026-12-01：`KeyTier` 已删除（死代码）——它按「T6 需要 2 沃土 + 2 归根」的老严 key
        /// 排序（2=T6/1=T4/0=T2），而 T6 现在只要求「池中阿格洛斯」，这段排序已无意义且从未被调用。</summary>

        /// <summary>2026-11-30 用户口径（取反）：固定步骤**需要牌集**里的牌不铺地、不献祭、不被权重出牌；
        /// 需要牌集之外的牌才是补集，自由使用。需要牌集按当前回合的固定段计算：
        /// T2（t=1）2 小精灵 + 1 沃土 + 1 归根；T4（t=3）1 沃土 + 1 归根；T6（t=5）2 沃土 + 2 归根。
        /// 只对**手牌**生效（池/场上的牌是固定步骤要献的材料，不在此列）；同名多册只保留前 need 张。</summary>
        private static bool IsKeyNeeded(GameCore core, Player me, Card card)
        {
            if (card == null) return false;
            string name = NameOf(card);
            if (name == null) return false;
            int t = TurnScale(core, me);
            // 2026-12-01「两种标记」单一真源：脚本回合直接查 `BuildKeepSet`（与「能不能进地」同一个集合），
            // 不再让 need 计数和铺地规则各算一遍。
            var keepSet = BuildKeepSet(core, me);
            if (keepSet != null) return keepSet.Contains(card);
            int needS, needB, needR;
            switch (t)
            {
                case 1: needS = 2; needB = 1; needR = 1; break; // T2：2 小精灵 + 1 沃土（1 归根留给 T4）
                // T4（后手）：献前小精灵可铺地；献后重复段的 2 只小精灵要留给沃土#3（否则 10 地少 2 块）
                case 3: needS = _t4LockSprites ? 2 : 0;
                    // 先手 T3（2026-12-01 用户口径）：**手里 ≥3 张沃土时留 2 张**——一张给本回合的沃土#3，
                    // 一张留到 T5 当 key；归根照旧留 1 张。尾段打完手里正好剩「沃土 + 归根」给 T5。
                    // 依据：T3 达成却 T5 失败的 50 局里 **48 局**的沃土被烧进地牌池（T5 起手 0 沃土）。
                    // 实测（两组 seed）：T3 线 65/65、68/68 不掉；T5 线 15→**28** / 16→**32**，绿胜 34→**38** / 32→**43**。
                    // 试过更激进的「2 精灵 + 2 沃土 + 1 归根 全保」：T3 线 65→**33**（铺不到 5 地 → 彩不够 → 归根打不出），
                    // 已回退——精灵不能保，它们是铺地主力。
                    needB = ReferenceEquals(core.Player1, me) && HandCopies(core, me, NameBloom) >= 3 ? 2 : 1;
                    needR = 1; break;
                case 5: needS = 2; needB = 1; needR = 1; break; // T6：没有新增 key，用 T4 回收留下的 2 小精灵 + 1 沃土 + 1 归根
                default: return false;
            }
            int need = name == NameSpirit ? needS : name == NameBloom ? needB : name == NameReturn ? needR : -1;
            if (need <= 0) return false;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            if (hand == null || !hand.Contains(card)) return false; // 池/场上的牌不是 key
            int before = 0;
            foreach (var c in hand)
            {
                if (ReferenceEquals(c, card)) break;
                if (NameOf(c) == name) before++;
            }
            return before < need;
        }

        private static int AgrosOnField(GameCore core, Player me)
            => GreenPlan.AgrosOnField(core, me); // v24：下沉 GreenPlan

        private static bool HasAffordableAgrosInHand(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .Any(c => c != null && NameOf(c) == NamePanther && GameActions.CanAffordCast(core, me, c, 0));

        /// <summary>自方场上小精灵张数（T3 轮转可祭多只，按张数算可补的费）。</summary>
        private static int SpiritsOnField(GameCore core, Player me)
            => GreenPlan.SpiritsOnField(core, me); // v24：下沉 GreenPlan

        /// <summary>T3 跳费轮转闸（2026-11-15 用户口径）：沃土在手且只差 1~4 点，并且
        /// 「池里有地可祭 + 手里有地可补回」（牺牲一块地 +1 彩、腾槽后补一块地 +1 绿，净 +1 费）；
        /// 或者场上还有小精灵可祭（+1 彩）。这样 T3 不必等 2 块横置地也能把沃土开出来。</summary>
        private static bool AnyBloomAffordable(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (Is(c, NameBloom) && GameActions.CanAffordCast(core, me, c, 0)) return true;
            return false;
        }

        private static bool T3RampSacrificeReady(GameCore core, Player me)
        {
            if (HandCopies(core, me, NameBloom) == 0) return false;
            // 手里只要**有一张**沃土付得出，就先打它，别为了另一张 6 费沃土去牺牲（2026-11-15 回归：
            // 两层减费把一张沃土压到 2 费时，旧闸被另一张 6 费沃土误触发，T3 反而没打出沃土）。
            if (AnyBloomAffordable(core, me)) return false;
            if (!BloomShort(core, me)) return false;                 // 沃土已付得出 → 不需要祭
            if (PoolCount(core, me) <= 0) return false;
            int need = ShortfallNeed(core, me);
            if (need <= 0 || need > 3) return false;                 // T3 最多祭 3 张
            // 每祭 1 张最多换回 1 点：横置/未横置地腾槽后靠手牌补 1，场上小精灵直接 +1。
            // 场上可能不止一只小精灵（T1+T3 各一只），必须按**张数**算，不能只算 1。
            int canGain = LandInHand(core, me) + SpiritsOnField(core, me);
            return need <= canGain && HasT3SacrificeMaterial(core, me);
        }

        /// <summary>T3 是否真有可祭材料（场上小精灵，或池里一张不是 沃土/归根/虚化/暗影豹 的地）。
        /// 防「闸通过但目标筛选为空」把英雄技能空放掉。</summary>
        private static bool HasT3SacrificeMaterial(GameCore core, Player me)
        {
            if (HasSpiritOnField(core, me)) return true;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                string n = pc?.SourceCard != null ? NameOf(pc.SourceCard) : null;
                if (n == null) continue;
                if (n == NameSpirit || n == NameBloom || n == NameReturn || n == NameVeil || n == NamePanther) continue;
                return true;
            }
            return false;
        }

        /// <summary>当前是自方第几个回合（全局回合 → 自方回合，先手 = 奇数全局回合）。</summary>
        private static int OwnTurnIndex(GameCore core)
            => core?.TurnEngine == null ? 0 : (core.TurnEngine.TurnNumber + 1) / 2;

        /// <summary>当前回合是否处于某个脚本线（且所需卡在手里）。</summary>
        private static bool InScriptTurn(GameCore core, Player me, out int scriptTurn)
        {
            scriptTurn = 0;
            if (core.TurnEngine == null || !ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            // T 编号是**全局回合刻度**，不是“自己的第 N 回合”：
            // 先手 T1/T3/T5/T7 = 全局 1/3/5/7，后手 = 全局 2/4/6/8（= 双方各自第 1/2/3/4 次行动）。
            // T5 = 先手全局第 5 回合 / 后手全局第 6 回合。
            int tScale = ReferenceEquals(core.Player1, me)
                ? core.TurnEngine.TurnNumber
                : core.TurnEngine.TurnNumber - 1;
            if (tScale == 3) { scriptTurn = 3; return true; }
            if (tScale == 5) { scriptTurn = 5; return true; }
            if (tScale >= 7) { scriptTurn = 7; return true; }
            return false;
        }


        /// <summary>暗影豹这一拍打不打得出去（操控地 + 临时彩 ≥ 12）——「缓一回合」的判据：
        /// 不 ready 就让虚化循环继续长地（每回合 +1~2），**不为了 T7 硬凑 12 费去祭 4 张**（省手牌）。</summary>
        private static bool PantherReady(GameCore core, Player me)
        {
            var pool = core.ElementPool.GetPool(me);
            int temp = pool?.TempElements != null ? pool.TempElements[ManaType.Any] : 0;
            return TotalLands(core, me) + temp >= PantherCost;
        }

        /// <summary>豹回收线（2026-11-15 用户口径）：T7（先手）/T8（后手）起、**手里没有豹**时，
        /// 回收优先拿豹（压过虚化）；若豹被当土地铺进元素池，牺牲优先祭它送墓，下一拍回收出豹。
        /// 用 >= 而不是 ==：T7 祭进墓的豹，要留到下一个自己回合的归根再捞（当回合牌序是「先出牌后牺牲」）。</summary>
        private static bool PantherSalvageActive(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || !ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return false;
            if (HandCopies(core, me, NamePanther) > 0) return false;
            int turn = core.TurnEngine.TurnNumber;
            return ReferenceEquals(core.Player1, me) ? turn >= 7 : turn >= 8;
        }

        /// <summary>元素池里是否有豹（被当土地铺掉）。</summary>
        private static bool HasPantherInPool(GameCore core, Player me)
            => GreenPlan.HasPantherInPool(core, me); // v24：下沉 GreenPlan
        /// <summary>脚本内的卡片优先级（数字越大越先打）。</summary>
        private static float ScriptScore(GameCore core, Player me, int scriptTurn, string name, bool firstCard, bool spiritOnField)
        {
            switch (scriptTurn)
            {
                case 3:
                    if (name == NameSpirit && firstCard) return 9900f;
                    // 工蜂母巢 1+3=4：必须等小精灵/牺牲/补地挤出 4 费后再出；否则只拍 1 费本体、
                    // 3 费召唤开不出来，下一拍就被红解掉（2026-11-16 实测）。
                    if (name == NameWorkerNest) return AvailableMana(core, me) >= 5 ? 9850f : 300f;
                    if (name == NameBloom) return 9800f;
                    if (name == NameReturn) return 9700f;      // 用户推导：T3 收尾是「回收」
                    break;
                case 5:
                    // T5 循环：小精灵必须先下场给沃土 −2，再打沃土；即使铺地后已不是首卡。
                    if (name == NameSpirit && !spiritOnField && HandCopies(core, me, NameBloom) > 0) return 9900f;
                    if (name == NameSpirit && firstCard) return 9900f;
                    // T5 循环的「回收」：墓地 ≥3 张才打（回收 3 才是纯收益）——不够的回合再打第二张
                    // 只是把 4 费扔掉（实测 T5 二次归根捞 1 张、把留给对手回合贴虚化的费烧光）。
                    if (name == NameReturn) return GyCount(core, me) >= 3 ? (spiritOnField ? 9850f : 9800f) : 150f;
                    // 2026-11-16：第一组三回合（T1/T3/T5）的第二次成长仍在 T5 优先于母巢；
                    // T7 起不再强制沃土，把费让给母巢+召唤。
                    if (name == NameBloom && core.TurnEngine != null
                        && TurnScale(core, me) <= 5 && HandCopies(core, me, NameBloom) > 0) return 9800f;
                    break;
                case 7:
                    if (name == NameSpirit && firstCard) return 9900f;
                    if (name == NameReturn) return 9800f;
                    if (name == NamePanther) return 9700f;
                    break;
            }
            return 0f;
        }

        /// <summary>绿预组全局硬闸：没有归根就不允许牺牲（固定序/评分逻辑都必须遵守）。</summary>
        /// <summary>2026-11-18 用户定案：T7+ 只献到「够打 归根 + 阿格洛斯」为止，
        /// 不再把地/小精灵全烧光（否则回收时手牌超上限、核心被除外）。</summary>
        public override int HeroSkillTargetCap(GameCore core, Player me)
            // v24（2026-12-01 P2）：张数规则下沉 GreenPlan.SacrificeCap（GreenOptionExecutor 共用单源）。
            // 2026-11-30 启动项：T2 只献 2 小精灵；T4 全献 8 地；先手 T1 只献 1 只；tScale≥7 按费用缺口算。
            => GreenPlan.SacrificeCap(core, me);

        /// <summary>牺牲技能的目标（2026-11-18 定案）：**池里的卡全献（含阿格洛斯），场上的阿格洛斯不献**。
        /// 池里的阿格洛斯献进墓地后由归根回收、当回合再打出；场上的阿格洛斯是站场单位，留着。
        /// 归根（无论手/池）不进牺牲名单。
        /// 2026-11-19 P0 重构：排除归根/场上阿格洛斯与「场上→池」排序抽到 HeroSkillTargetPolicy.OrderSacrifice
        ///（与 LAE prefix-k 行单源共用）；本方法只收集原始候选（场上全部+池两路）+策略层 cap，行为不变。</summary>
        public override List<Entity> HeroSkillTargets(GameCore core, Player me, int effectIndex)
        {
            var effects = HeroSkillSystem.SkillEffectsOf(HeroSkillSystem.ResolveSkillCard(core, me));
            if (effectIndex < 0 || effectIndex >= effects.Count || effects[effectIndex]?.Id != "FXGREEN08") return null;
            int tScale = TurnScale(core, me);
            // 2026-11-30：T2/T4 启动项也要显式给目标（旧 <5 直接 null 的口径作废）。
            // 原始候选：场上全部 + 池两路收（包装 + 区内实际卡，避免漏沃土拉的卡）——
            // 排除归根/场上阿格洛斯与「场上段→池段」排序单源在 HeroSkillTargetPolicy.OrderSacrifice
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
            var list = HeroSkillTargetPolicy.OrderSacrifice(core, me, raw);
            int cap = HeroSkillTargetCap(core, me);
            if (cap >= 0 && list.Count > cap) list = list.Take(cap).ToList();
            if (tScale == 1 && Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-targets] t=1 raw={raw.Count} list={list.Count} cap={cap}");
            return list;
        }

        public override bool AllowHeroSkillActivation(GameCore core, Player me)
            // 2026-11-30 用户口径：**固定步骤优先级最高**——T2/T4 启动项的牺牲不受「牺牲必跟归根」约束
            // （T2 是 2 小精灵→2 彩→沃土；T4 自己查归根）。启动后循环才要求归根在手。
            => !IsLoopDeck(core, me) || IsStartupSacrificeReady(core, me) || HandCopies(core, me, NameReturn) > 0;

        public override void OnHeroSkillActivated(GameCore core, Player me)
        {
            // 2026-11-30 启动项：T4 献完 8 地 → 允许 ForcePlayCard 进入归根步。
            if (TurnScale(core, me) == 1) { _t2Sacrificed = true; return; }
            if (TurnScale(core, me) == 3) { _t4Sacrificed = true; T4KeepAgros = false; _t4LockSprites = true; return; }
            if (IsLoopT5(core, me))
            {
                _loopT5Sacrificed = true; LoopT5PostSacrifice = true;
            }
            if (TurnScale(core, me) >= 5)
            {
                _loopSacrificeTurn = TurnScale(core, me);
                _loopSacrificedThisTurn = true;
                T7PostSacrifice = true;
            }
        }

        /// <summary>T5 固定牺牲：沃土之后、归根之前，必须直接发动英雄技能。</summary>
        public override bool ForceHeroSkill(GameCore core, Player me)
        {
            // A 方案实验：option 段内牺牲已由执行器完成，本回合不再强制插队（防双牺牲）。
            if (UseOptionExecutor && _optionApplied) return false;
            // 2026-12-02 R7：入口闸就绪时不得先横置技能（交给执行器献）；_optionTried 后放行保 fallback。
            if (UseOptionExecutor && !_optionTried)
            {
                EnsureTurnState(core, me);
                int ot = ReferenceEquals(core.Player1, me) ? core.TurnEngine.TurnNumber : core.TurnEngine.TurnNumber - 1;
                if (OptionGateReady(core, me, ot)) return false;
            }
            // 2026-11-30 启动项：T2 两只小精灵后 / T4 沃土#2 后，强制发动牺牲。
            if (IsStartupSacrificeReady(core, me)) return true;
            // 2026-11-30 启动后循环（T5 及之后）：先牺牲、后归根；张数由 HeroSkillTargetCap 管。
            if (TurnScale(core, me) >= 5 && !_loopSacrificedThisTurn
                && HandCopies(core, me, NameReturn) > 0
                && (SpiritsOnField(core, me) > 0 || PoolCount(core, me) > 0 || AgrosOnField(core, me) > 0))
            {
                // 2026-12-01 用户口径（T6 固定序「沃土 → 2 小精灵 → 牺牲 → 归根 → 阿格洛斯」）：
                // 固定段还没走完前两步就**不许发动技能**。SimpleAI 的 UseHeroSkill 直接问 ForceHeroSkill
                //（不经过 SkillBeforeCards），只在那里挡是挡不住的——实测 T6 第一个动作仍然是牺牲，
                // 牺牲把池吃空后小精灵付不出、步进卡死、归根/阿格洛斯永远打不出来。
                if (TurnScale(core, me) == 5 && T6KeyReady(core, me) && _t6Step < (ReferenceEquals(core.Player1, me) ? 1 : 2)) return false;
                // 2026-12-01 用户口径：T6 key = **池中有阿格洛斯**（旧严 key「2 精灵 + 2 沃土 + 2 归根」作废：
                // T6 起手只有 2~4 张，严 key 恒假 → 固定段与牺牲闸全关）；
                // 池里没有 → 不走固定 T6（交权重），避免把固定线绑死在固定起手/牌序上。
                if (TurnScale(core, me) == 5 && !_t6KeyOk) return false;
                // 2026-11-30 用户口径：T6 起「先成长，再牺牲」——手里有沃土且地没到 11 时，先打沃土。
                if (HandCopies(core, me, NameBloom) > 0 && TotalLands(core, me) < LandTarget
                    && AnyBloomAffordable(core, me)) return false;
                // 2026-11-30：不在这里置 _loopSacrificedThisTurn（避免 SkillBeforeCards 的 Force 先置位、
                // UseHeroSkill 里的 Want/Force 再看到已置位而拒绝发动）；成功时由 OnHeroSkillActivated 置位。
                return true;
            }
            return false;
        }

        /// <summary>回合状态必须在任何策略查询（ShouldHold/评分/技能）之前重置，不能等 ForcePlayCard。</summary>
        private void EnsureTurnState(GameCore core, Player me)
        {
            int turn = ReferenceEquals(core.Player1, me)
                ? core.TurnEngine.TurnNumber
                : core.TurnEngine.TurnNumber - 1;
            // 2026-12-01：模拟器在**同一个 GameCore 上原地重置**开新局，「换 core」不足以识别新局。
            // 改用原始回合号回退判定（全局回合号只会递增，重置必回 1）；否则上一局残留的 `_fixedStep`
            // 会让 T1 固定线整段跳过（实测 seed=20261368 零动作）。
            if (CoreTurn(core) < _lastRawTurn) { _fixedTurn = 0; _fixedStep = 0; _optionApplied = false; _optionTried = false; _payoffPending = false; _payoffFailLogged = false; _segT1Done = _segT2Done = _segT3Done = _segT4Done = false; }
            _lastRawTurn = CoreTurn(core);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-ets] turn={turn} fixedTurn={_fixedTurn} fixedStep={_fixedStep} same={_fixedTurn == turn}");
            if (turn < 1 || _fixedTurn == turn) return;
            _fixedTurn = turn; _fixedStep = 0;
            _optionApplied = false; _optionTried = false; _payoffPending = false; _payoffFailLogged = false;
            _loopT5Bloom = false; _loopT5Sacrificed = false; LoopT5PostSacrifice = false;
            if (_loopSacrificeTurn != turn)
            {
                _loopSacrificedThisTurn = false; _t7RefreshAgros = false; T7PostSacrifice = false;
            }
            _returnUsedThisTurn = false;
            _t2SpiritsCast = false; _t2Sacrificed = false; _t4BloomCast = false; _t4Sacrificed = false; _t4LockSprites = false; _t4LandCap = 8; T4KeepAgros = false; _t6KeyOk = false;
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
                // T6 key 回合开始锁存：先成长打掉一张沃土后不再重查，固定段不被自己的成长打断。
                _t6KeyOk = T6KeyReady(core, me);
                _t6Step = 0;
                var oppBoard = (core.ZoneManager.GetCards(me.Opponent, Zone.Battlefield) ?? new List<Card>())
                    .Where(c => c != null && c.IsAlive)
                    .Select(c => $"{NameOf(c)} {core.LayerEngine.CalculatePower(c)}/{core.LayerEngine.CalculateToughness(c)}"
                        + $" armor={c.GetEffectiveCounterCount(KeywordRules.ArmorCounter)}")
                    .ToList();
                Console.WriteLine($"[opp-state] game={_statGameSeq} turn={turn} [{string.Join(", ", oppBoard)}]");
                _t5AgrosCast = false;
                Console.WriteLine($"[green-key] game={_statGameSeq} turn=5 B={HandCopies(core, me, NameBloom) > 0} R={HandCopies(core, me, NameReturn) > 0} A={HandCopies(core, me, NamePanther) > 0} t3S={_t3SpiritCast} t3B={_t3BloomCast} t3BloomGrave={GyHasBloom(core, me)}");
                Console.WriteLine(KeyStateDump(core, me, _statGameSeq, 5));
            }
            if (turn == 6)
                Console.WriteLine($"[green-key] game={_statGameSeq} turn=6 t5Agros={_t5AgrosCast}");
            if (turn >= 7)
                Console.WriteLine(KeyStateDump(core, me, _statGameSeq, turn));
        }
    }
}
