using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：状态判据块（Tapped*/KeepSet/启动就绪/ScriptScore）；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
        // 2026-12-25 定稿版：英雄技能块（HeroSkillTargetCap/HeroSkillTargets/AllowHeroSkillActivation/
        // OnHeroSkillActivated/ForceHeroSkill 五个 override + 启动献就绪 IsStartupSacrificeReady）已随角色
        // 技能系统整链删除——见 GreenRampStrategy.cs 类头注。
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

        // IsStartupSacrificeReady（2026-11-30 启动项牺牲就绪：T2 献 2 小精灵 / T4 沃土#2 后献 8 地）已随
        // 2026-12-25 英雄技能退役删除——它只服务 WantHeroSkill/ForceHeroSkill/AllowHeroSkillActivation。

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
            // 2026-12-04 用户口径：**有归根在手时墓里的阿格洛斯也算存在**（历史策略假设；2026-12-30 基线下牺牲直接除外、不可回收），
            // 口径落在 GreenPlan.T6KeyReady（池 ∪ 墓），手牌仍不算。
            => GreenPlan.T6KeyReady(core, me);

        /// <summary>2026-12-01：`KeyTier` 已删除（死代码）——它按「T6 需要 2 沃土 + 2 归根」的老严 key
        /// 排序（2=T6/1=T4/0=T2），而 T6 现在只要求「池中阿格洛斯」，这段排序已无意义且从未被调用。</summary>

        /// <summary>2026-11-30 用户口径（取反）：固定步骤**需要牌集**里的牌不铺地、不献祭、不被权重出牌；
        /// 需要牌集之外的牌才是补集，自由使用。需要牌集按当前回合的固定段计算：
        /// T2（t=1）2 小精灵 + 1 沃土 + 1 归根；T4（t=3）1 沃土 + 1 归根；T6（t=5）2 沃土 + 2 归根。
        /// 只对**手牌**生效（池/场上的牌是固定步骤要献的材料，不在此列）；同名多册只保留前 need 张。
        /// 实例方法（2026-12-13 修绿镜像共用）：读本座进度位 `_t4LockSprites`。</summary>
        private bool IsKeyNeeded(GameCore core, Player me, Card card)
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

        /// <summary>T3 是否需要靠牺牲补费才打得出沃土。实例方法（2026-12-13 修绿镜像共用）：
        /// 经 LandInHand → LandsAsFodder 读本座进度位。</summary>
        private bool T3RampSacrificeReady(GameCore core, Player me)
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
        /// 防「闸通过但目标筛选为空」把献祭效果空放掉（T3RampSacrificeReady 的材料判据；2026-12-25 起
        /// 英雄技能「牺牲」已退役，本判据随 T3RampSacrificeReady 保留，当前无放行路径）。</summary>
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

        /// <summary>当前回合是否处于某个脚本线（且所需卡在手里）。
        /// 2026-12-09：刻度判定下沉 <see cref="GreenPlan.ScriptTurnScale"/>（减费落点共享序要读同一份），此处只转发。</summary>
        private static bool InScriptTurn(GameCore core, Player me, out int scriptTurn)
        {
            scriptTurn = GreenPlan.ScriptTurnScale(core, me);
            return scriptTurn != 0;
        }


        /// <summary>暗影豹这一拍打不打得出去（操控地 + 临时元素 ≥ 12）——「缓一回合」的判据：
        /// 2026-12-23 D1：牺牲改发临时**灰**（彩退役）——灰不能垫 3 红费，本判据只算总量；
        /// 豹线实际付不出红费，预组待用户重排（「卡组问题后面再说」）。
        /// 不 ready 就让虚化循环继续长地（每回合 +1~2），**不为了 T7 硬凑 12 费去祭 4 张**（省手牌）。</summary>
        private static bool PantherReady(GameCore core, Player me)
        {
            var pool = core.ElementPool.GetPool(me);
            int temp = pool?.TempElements != null ? pool.TempElements[ManaType.Gray] : 0;
            return TotalLands(core, me) + temp >= PantherCost;
        }

        /// <summary>豹回收线（2026-11-15 用户口径）：T7（先手）/T8（后手）起、**手里没有豹**时，
        /// 回收优先拿豹（压过虚化）；若豹被当土地铺进元素池，原回收策略已失效，牺牲直接除外。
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
                    // T5 循环的「回收」：除外区（原墓地）≥3 张才打（回收 3 才是纯收益）——不够的回合再打第二张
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

        // 牺牲技能块（HeroSkillTargetCap / HeroSkillTargets / AllowHeroSkillActivation / OnHeroSkillActivated /
        // ForceHeroSkill）已随 2026-12-25 定稿版移除角色技能系统删除：
        //   · 献祭张数规则仍在 GreenPlan.SacrificeCap、候选排序单源仍在 TargetOrderPolicy.OrderSacrifice
        //    （LAE 无域原子行 / 执行器候选 / 引擎代选共用），策略侧不再有技能入口；
        //   · OnHeroSkillActivated 原置位的 _t2Sacrificed/_t4Sacrificed/_loopT5Sacrificed/LoopT5PostSacrifice/
        //    _loopSacrificeTurn/_loopSacrificedThisTurn/T7PostSacrifice 自此无写入方（见 GreenRampStrategy.cs 头注）。
        // EnsureTurnState（回合状态复位）已随唯一调用方 WantHeroSkill 退役删除——ForcePlayCard 开头的
        // 新局/回合切换分支（FixedLines）本就是同一套复位逻辑的权威副本，行为不变。
    }
}
