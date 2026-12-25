using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;
using CardCore.AI.NeuralEnv; // 2026-12-01 解场对齐：目标序按键 = 场塑形值

namespace CardCore.AI
{
    /// <summary>
    /// 蓝套（2026-11-30 v4「5 地/5 费硬门槛 + 纯充盈保命」定案；卡组 潮起×12 / 深潭碑×8 / 潮落×6 / 寒冬×4，
    /// 2026-11-30 改名潮汐→潮起、乱锋→潮落，潮落=抽1＋本回合首个效果→双方墓地各2张洗回）：
    /// **纯充盈压制套**——卡组无生物、无任何控制对方生物的手段，唯一解场=深潭碑→潮痕碑的 2 点充盈伤害。
    /// · 地线 5（BlueLandStop/BlueLandTarget=5）：只有潮落(净费2)/寒冬(净费3) 可作地；寒冬余牌（手牌同名 ≥2）
    ///   可作地吃 1 留 1，单张不作地；
    /// · **5 费硬门槛**：可用费（未横置地+钱包）&lt;5 一律不打寒冬——4 费打了付 3 剩 1，冻地后差 1&lt;2 不触发
    ///   （蓝充盈场景⑧负证）；≥5 打寒冬付 3 剩 ≥2，冻地后对面只剩钱包（通常 0）→ 充盈立即触发（场景⑦正证）；
    /// · 充盈判据=第三版「己方释放法术后·仅法术」（BranchEngines.FlushCardCastSettled /
    ///   EvaluateManaSurplusEngines，2026-11-18 定稿）：剩余元素差（未横置地+钱包，封顶 6）**≥** x
    ///   （Then 锚价推导，深潭碑 x=2）即触发；同回合可多次；
    /// · 深潭碑触发召唤潮痕碑衍生物（4 耐久，本体不在卡组，只经召唤出现）=主保命/削场轴：
    ///   潮痕碑 2 伤优先解场（OrderDamageTargets 攻击力降序，没单位才打脸）；碑耐久每次触发扣固定表值
    ///   （ValueSystemConfig GameRules.AutoEffectDurabilityCost，默认 1）；
    /// · 蛰伏（英雄技能，2026-11-18 替换隐匿）：各自第一个自己的回合固定「落满+蛰伏」；之后只在
    ///   「本回合达不成充盈」且「手里没有可打的寒冬（HasPlayableWinter）」时蛰伏攒费——横置全部未横置地
    ///   （不产元素），下个自己的准备阶段回本等量临时灰元素〔2026-12-23 D1 前为彩〕；旧「4 地+寒冬→蛰伏 8 费」「潮起优先」两闸删除；
    /// · T1/T2 类固定序判定统一走 IsFirstOwnTurn（自己的第一个回合）——蓝在 P2 时全局第 2 回合同样走固定序；
    /// · 2026-11-30 v4 死代码清理：弹回/紊乱/冻结响应/沉默/易伤/减半/重放/信息轴/回响复制等控制轴评分、
    ///   响应窗（PickResponse）与目标排序分支全删——本卡组已无对应原子来源；
    ///   保留潮痕碑 2 伤解场排序（DealDamage/Dormancy）与潮落洗碑选牌（ShuffleIntoDeck）。
    /// </summary>
    public sealed class BlueControlStrategy : AiStrategy
    {
        public override string Key => "blue";
        public override string DisplayName => "蓝控制";

        // ==================== 基础运转（2026-11-30 v4） ====================
        // 纯充盈节奏：各自第一个自己的回合=落满（每回合上限不变：全局 T1 最多 1 块、之后最多 2 块）+蛰伏；
        // 之后铺到 5 地 → 5 费线打寒冬（付 3 剩 2＋冻对面全部地=立即充盈）；达不成充盈时潮起/潮落过牌喂养。
        private readonly int[] _landTurnStamp = { -1, -1 };
        private readonly int[] _landCountAtTurnStart = { 0, 0 };

        /// <summary>蓝地停手线（2026-11-30 v4：4→5——5 费硬门槛要 5 地稳定凑）。</summary>
        private const int BlueLandStop = 5;

        /// <summary>蓝地目标线（2026-11-30 v4：4→5，与停手线同值——WantLand/LandPriority 消费）。</summary>
        private const int BlueLandTarget = 5;

        private int LandsThisTurn(GameCore core, Player me)
        {
            int seat = ReferenceEquals(me, core.Player1) ? 0 : 1;
            int turn = core.TurnEngine.TurnNumber;
            if (_landTurnStamp[seat] != turn)
            {
                _landTurnStamp[seat] = turn;
                _landCountAtTurnStart[seat] = core.ElementPool.GetPooledCards(me)?.Count ?? 0;
            }
            return (core.ElementPool.GetPooledCards(me)?.Count ?? 0) - _landCountAtTurnStart[seat];
        }

        /// <summary>自己第几回合（1 起）：P1 在全局 1/3/5…，P2 在 2/4/6…。</summary>
        private static int OwnTurnIndex(GameCore core, Player me)
        {
            int t = core.TurnEngine.TurnNumber;
            return ReferenceEquals(me, core.Player1) ? (t + 1) / 2 : t / 2;
        }

        /// <summary>自己的第一个回合（T1/T2 固定序判据，2026-11-30 v4 起统一口径）：
        /// P2 的全局第 2 回合也算——固定序随座位，不再按全局回合号。</summary>
        private static bool IsFirstOwnTurn(GameCore core, Player me)
            => OwnTurnIndex(core, me) <= 1;

        /// <summary>卡是否=自己元素池里未横置的地（蛰伏目标过滤——已横置的再蛰伏无收益）。</summary>
        private static bool IsUntappedPoolLand(GameCore core, Player me, Card c)
        {
            if (c == null || c.GetZone() != Zone.ElementPool) return false;
            if (!ReferenceEquals(c.GetOwner() ?? c.GetController(), me)) return false;
            var pooled = core.ElementPool.GetPooledCards(me)
                .FirstOrDefault(pc => pc != null && pc.SourceCard == c);
            return pooled != null && !pooled.IsTapped;
        }

        /// <summary>充盈 2 伤当前能不能触发：己方剩余元素 − 对方剩余元素 ≥ 门槛（默认 2）。</summary>
        private static bool CanOverflowTrigger(GameCore core, Player me)
        {
            int x = BranchEngines.MaxManaSurplusThreshold(me);
            if (x <= 0) x = 2;
            int mine = core.ElementPool?.GetRemainingElementTotal(me) ?? 0;
            int theirs = core.ElementPool?.GetRemainingElementTotal(me?.Opponent) ?? 0;
            return mine - theirs >= x;
        }

        /// <summary>元素池里未横置地数（可用费的地面项；验证器直调用）。</summary>
        public static int UntappedLands(GameCore core, Player p)
            => core?.ElementPool?.GetPooledCards(p)?.Count(pc => pc != null && !pc.IsTapped) ?? 0;

        /// <summary>寒冬净费（账单取整——「弃 1 张手牌」代价抵扣后的应付量；验证器直调用）。</summary>
        public static int WinterCost(Card winter)
        {
            var bill = GameActions.GetCardCost(winter, 0);
            return bill == null ? int.MaxValue : (int)Math.Ceiling(bill.Total - 1e-4f);
        }

        /// <summary>5 费立即充盈判定（2026-11-30 v4 硬门槛单源）：可用费（未横置地+钱包）≥5，
        /// 且付寒冬净费后「己方剩余 − 对方钱包」≥ 门槛 x。冻地后对面只剩钱包
        /// （GetTotalAvailableMana=纯钱包——冻结只动地牌不动钱包）；封顶 6 与引擎判据同式。
        /// 可用费 &lt;5 返回 false：4 费打了付 3 剩 1、冻地后差 1&lt;2 不触发（蓝充盈场景⑧负证），
        /// 策略层不放行半吊子动作。4 地+1 临时也算 5 费（认总费，不认地主数）。</summary>
        public static bool WinterTriggersOverflow(GameCore core, Player me, Card winter)
        {
            int x = BranchEngines.MaxManaSurplusThreshold(me);
            if (x <= 0 || winter == null) return false;
            int mine = core.ElementPool?.GetRemainingElementTotal(me) ?? 0;
            int cost = WinterCost(winter);
            if (mine < 5 || mine - cost < x) return false;   // 5 费硬门槛 + 付后至少留 x
            int oppWallet = core.ElementPool?.GetTotalAvailableMana(me?.Opponent) ?? 0;
            return Math.Min(mine - cost - oppWallet, 6) >= x;
        }

        /// <summary>寒冬当前可打 = 场上有充盈结界（深潭碑）+ 满足 5 费立即触发。
        /// 4 费不打（留手等第 5 块地/蛰伏攒临时费）。</summary>
        public static bool WinterPlayable(GameCore core, Player me, Card winter)
            => winter != null
               && HasOwnOverflowEnchantment(core, me)
               && WinterTriggersOverflow(core, me, winter);

        /// <summary>手里有没有「可打的寒冬」（不是单纯有这张牌）：4 费握寒冬不可打也算没有——
        /// 蛰伏判定按此口径，否则 4 费会空过。</summary>
        public static bool HasPlayableWinter(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .Any(c => c != null && CardNameOf(c) == "寒冬"
                          && !core.StackEngine.IsPendingCast(c)
                          && WinterPlayable(core, me, c));

        private static string CardNameOf(Card c) => (c as IHasName)?.CardName ?? c?.ID;

        /// <summary>己方场上是否已有碑（充盈结界）：优先按卡名识别（深潭碑/潮痕碑），
        /// 原子判定兜底——`HasBranchAtom` 对"分支引擎"行不一定命中，曾导致每回合 1 碑的闸失效。</summary>
        private static bool HasOwnOverflowEnchantment(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Any(c => c != null && c.IsAlive && !c.IsLivingUnit()
                          && (CardNameOf(c) == "深潭碑" || CardNameOf(c) == "潮痕碑"
                              || HasBranchAtom(c, AtomicEffectType.EngineManaSurplus)));

        /// <summary>铺地节奏（2026-11-30 v4）：停手线 5（BlueLandStop）；每回合上限不变
        /// （2026-11-18 三段式：全局 T1 最多 1 块、T2 起最多 2 块）；潮起/深潭碑净 0 费作不了地
        /// （全局规则，策略无需按名挡）；可作地的只有潮落(2)/寒冬(3)——寒冬余牌（手牌同名 ≥2）
        /// 吃 1 留 1，单张不作地（它是 5 费硬门槛的启动件，当肥料吃光就永远打不出）。</summary>
        public override bool ShouldLand(GameCore core, Player me, Card card)
        {
            if ((core.ElementPool.GetPooledCards(me)?.Count ?? 0) >= BlueLandStop) return false;

            int cap = core.TurnEngine.TurnNumber <= 1 ? 1 : 2;
            if (LandsThisTurn(core, me) >= cap) return false;

            string name = CardNameOf(card);
            if (name == "寒冬")
            {
                int copies = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                    .Count(c => c != null && CardNameOf(c) == name && !core.StackEngine.IsPendingCast(c));
                if (copies < 2) return false;                     // 至少留 1 张；余牌才作地
            }
            return base.ShouldLand(core, me, card);
        }

        /// <summary>固定操作（2026-11-30 v4 四级序）：
        /// ① **5 费立即寒冬**（没碑先落碑）——必须先于潮落：潮落花 2 费会把 5 费线打断成「付完 0」，
        ///    丢失「付 3 剩 2＋冻地=立即充盈」（保命优先；潮落当年失去首效回收窗，2026-11-30 定案）；
        /// ② 潮落首效回收：墓地（任一方）有卡时抢首张（回收窗要求它是本回合首个结算的效果；
        ///    4 费/5 费无寒冬可打时照吃回收窗）；
        /// ③ 5 地、达不成充盈、手里无寒冬 → 潮起过牌找寒冬；
        /// ④ 潮起：任何碑（永久或临时复制）先落地，再打潮起；
        /// ⑤ 没潮起：只清临时复制碑（回合末移除），永久碑留在手里不当废牌打。</summary>
        public override Card ForcePlayCard(GameCore core, Player me)
        {
            if (core?.TurnEngine == null || !ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return null;
            // 自己的第一个回合：固定序=落满+蛰伏，不强制出牌。
            if (IsFirstOwnTurn(core, me)) return null;
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            bool steleOnBoard = HasOwnOverflowEnchantment(core, me);
            bool IsStele(Card c) => c != null && (CardNameOf(c) == "深潭碑" || CardNameOf(c) == "潮痕碑");
            bool IsTemp(Card c) => c != null && c.GetCounterCount(CounterRules.TempCounter) > 0;
            bool playable(GameCore g, Card c) => c != null && !g.StackEngine.IsPendingCast(c);

            // ① 5 费立即寒冬
            var winter = hand.FirstOrDefault(c => c != null && CardNameOf(c) == "寒冬" && playable(core, c));
            if (winter != null && WinterPlayable(core, me, winter))
            {
                if (!steleOnBoard)
                {
                    var stele = hand.FirstOrDefault(c => IsStele(c) && playable(core, c));
                    if (stele != null) return stele;
                }
                return winter;
            }

            // ② 潮落首效回收
            bool anyGraveCard = (core.ZoneManager.GetCards(me, Zone.Graveyard)?.Count ?? 0) > 0
                             || (core.ZoneManager.GetCards(me.Opponent, Zone.Graveyard)?.Count ?? 0) > 0;
            if (anyGraveCard)
            {
                var chaoluo = hand.FirstOrDefault(c => c != null && CardNameOf(c) == "潮落" && playable(core, c));
                if (chaoluo != null) return chaoluo;
            }

            // ③ 潮起过牌找寒冬
            if ((core.ElementPool.GetPooledCards(me)?.Count ?? 0) >= BlueLandStop && !CanOverflowTrigger(core, me)
                && !hand.Any(c => c != null && CardNameOf(c) == "寒冬"))
            {
                var drawTide = hand.FirstOrDefault(c => c != null && CardNameOf(c) == "潮起" && playable(core, c));
                if (drawTide != null) return drawTide;
            }

            // ④ 潮起（碑先落地）
            var chaoshi = hand.FirstOrDefault(c => c != null && CardNameOf(c) == "潮起" && playable(core, c));
            if (chaoshi != null)
            {
                var anyStele = hand.FirstOrDefault(c => IsStele(c) && playable(core, c));
                if (anyStele != null) return anyStele;
                return chaoshi;
            }

            // ⑤ 只清临时复制碑
            var tempStele = hand.FirstOrDefault(c => IsStele(c) && IsTemp(c) && playable(core, c));
            return tempStele;
        }

        public override float CardPlayScore(GameCore core, Player me, Card card,
            Func<Card, bool> containsHarmfulAtom, Func<Card, float> totalCost)
        {
            // 蓝套 2026-11-30 v4：只保留充盈轴——寒冬（5 费立即 2200）> 潮起/潮落过牌（有碑 1800）
            // > 深潭碑（没碑 1500 先铺、有碑 −600 别叠）。控制轴/保护/重放/信息轴/回响复制评分随
            // 死代码清理删除（本卡组无对应原子来源）；寒冬不再吃「对面有战场单位」加分
            //（它冻的是地，不是生物）。
            float score = 0f;
            bool steleOnBoard = HasOwnOverflowEnchantment(core, me);
            string name = CardNameOf(card);
            int hand = core.ZoneManager.GetCards(me, Zone.Hand)?.Count ?? 0;

            if (name == "寒冬")
            {
                if (WinterPlayable(core, me, card)) score += 2200f;   // 5 费立即，压过潮起 1800
                // 4 费以下不加高分：ShouldHold 扣住留手；余牌作地由 ShouldLand/LandPriority 管。
            }
            else if (IsOverflow(card))                                // 深潭碑（潮痕碑=召唤体；临时复制碑照此轴）
            {
                score += steleOnBoard ? -600f : 1500f;
            }
            else if (HasBranchAtom(card, AtomicEffectType.DrawCard))   // 潮起/潮落
            {
                score += steleOnBoard ? 1800f : 200f;
                if (hand <= 4) score += 120f;
            }

            if (HasBranchAtom(card, AtomicEffectType.ShuffleIntoDeck)
                && CountGraveMonuments(core, me) > 0) score += 300f;  // 潮落回收碑的额外价值

            score += totalCost(card); // 与默认同向：大费先出（资源花光）
            return score;
        }

        /// <summary>卡的主序列/分支里是否含指定原子（含 Then 分支）。</summary>
        private static bool HasBranchAtom(Card card, AtomicEffectType type)
        {
            foreach (var atom in ModeAtoms(card, 0))
            {
                if (atom == null) continue;
                if (atom.Type == type) return true;
                if (atom.Branch?.Then == null) continue;
                foreach (var t in atom.Branch.Then)
                    if (t != null && t.Type == type) return true;
            }
            return false;
        }

        private static bool IsOverflow(Card card)
        {
            foreach (var atom in ModeAtoms(card, 0))
                if (atom != null && atom.Type == AtomicEffectType.EngineManaSurplus) return true;
            return false;
        }

        /// <summary>己方墓地里的碑数量——潮落洗回价值（碑阵续航靠「洗回→再抽→再下」）。</summary>
        private static int CountGraveMonuments(GameCore core, Player me)
        {
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>())
                if (HasBranchAtom(c, AtomicEffectType.EngineManaSurplus)) n++;
            return n;
        }

        /// <summary>潮痕碑 2 伤的目标（2026-11-18 用户定案）：**优先解场**——对方场上单位按攻击力
        /// 从高到低（结界也是合法攻击目标，攻击力 0 排生物后）；对方没单位时才打**对方角色**（500 分）。
        /// 2026-11-30 v4 并列裁决补丁：「造成伤害」原子域=**双方**战场生物/结界+双方角色（原子表
        /// a4b823fc，kinds=[2,4]）——候选池含自家牌；旧排序对「自家牌/对方角色」同为 0 分、
        /// OrderByDescending 稳定序保留候选原序——**对方战场全空**（蓝蓝镜像常形）时自家碑排最前
        /// 会被自动选定=潮痕碑打自家碑。现对方角色显式压在自家牌前、自家牌/其他恒 0 垫底：
        /// 有对方牌先解对方牌（A/B 实证主序=打碎对方碑，正确），没对方牌打对方脸，绝不打自家。</summary>
        private static List<Entity> OrderDamageTargets(GameCore core, Player me, List<Entity> list)
        {
            var opp = me?.Opponent;
            var ordered = list.OrderByDescending(e =>
            {
                if (e is Card c && c.IsAlive && c.GetZone() == Zone.Battlefield && ReferenceEquals(c.GetController(), opp))
                    // 2026-12-01 解场对齐：按场塑形值降序（内容价含结构/K/E/状态），不再只看攻击力
                    return 1000f + (c.IsLivingUnit() ? FieldValueReward.CardDynamicValue(core, c) : 0f);
                if (e is Player p && ReferenceEquals(p, opp)) return 500; // 对方角色：没牌可解才打脸
                return 0; // 己方牌/其他垫底（双方域的静默自伤陷阱，2026-11-30 实证后封）
            }).ToList();
            return ordered;
        }

        // ==================== 铺地（2026-11-02 打断玩法必要脚手架） ====================

        /// <summary>蓝控制主动铺蓝地：instant（21~25）声明费为 0 → CanPlayCard 跳过可付性检查，
        /// 永远「看似可打」而进不了普通铺地漏斗——没蓝地它们就是死卡（手里付不起、也变不成地）。
        /// 蓝地不足目标时，把可锁蓝的卡主动当地铺（WantLand），锁色恒取蓝。</summary>
        public override bool WantLand(GameCore core, Player me, Card card)
        {
            var choices = ElementPoolSystem.GetLandColorChoices(card);
            return choices != null && choices.Contains(ManaType.Blue)
                   && CountLands(core, me, ManaType.Blue) < BlueLandTarget;
        }

        /// <summary>地牌锁色：能锁蓝恒锁蓝（引擎费灰由灰地承担，蓝地专供寒冬/潮落的蓝色费用）。</summary>
        public override ManaType? LandColorChoice(GameCore core, Player me, Card card)
        {
            var choices = ElementPoolSystem.GetLandColorChoices(card);
            return choices != null && choices.Contains(ManaType.Blue) ? ManaType.Blue : null;
        }

        /// <summary>铺地优先级（2026-11-30 v4）：可锁蓝且蓝地未到目标 → 10000 置顶；
        /// 余牌寒冬作地 3000（低于潮落/蓝地补足——吃 1 留 1 的「余」张，ShouldLand 已保证同名 ≥2）。
        /// 旧「冻结类控制 key 20000」随控制轴删除（IsControlKey 已删）。</summary>
        public override float LandPriority(GameCore core, Player me, Card card, Func<Card, float> totalCost)
        {
            if (CardNameOf(card) == "寒冬") return 3000f;
            var choices = ElementPoolSystem.GetLandColorChoices(card);
            if (choices != null && choices.Contains(ManaType.Blue)
                && CountLands(core, me, ManaType.Blue) < BlueLandTarget)
                return 10000f;
            return base.LandPriority(core, me, card, totalCost);
        }

        private static int CountLands(GameCore core, Player me, ManaType color)
        {
            int n = 0;
            foreach (var pc in core.ElementPool.GetPooledCards(me))
                if (pc != null && pc.LockedColor == color) n++;
            return n;
        }

        /// <summary>留手闸（2026-11-30 v4 简化）：自己的第一个回合全部留手（固定序=落满+蛰伏）；
        /// 寒冬只认「5 费立即充盈」（WinterPlayable）——4 费留手等第 5 块地/蛰伏攒临时费。
        /// 旧「踩档带」留费公式、冻结响应留手、保护/重放/洗回牌库闸整段删除：本卡组只剩
        /// 潮落(2)/寒冬(3) 两张非 0 费牌、无 instant 控制件，不再为对手回合响应留费。</summary>
        public override bool ShouldHold(GameCore core, Player me, Card card)
        {
            if (IsFirstOwnTurn(core, me)) return true;

            string name = CardNameOf(card);
            if (name == "寒冬")
                return !WinterPlayable(core, me, card);   // 5 费立即才放行；4 费留手

            if (HasBranchAtom(card, AtomicEffectType.ShuffleIntoDeck)) return false;       // 潮落：拿到就用
            if (CardHasAtom(core, card, AtomicEffectType.EngineManaSurplus)) return false; // 深潭碑：照常铺
            return false; // 潮起 0 费；本卡组其余无牌
        }

        /// <summary>技能发动顺序：出牌优先（默认）——蛰伏在落满后、动作耗尽时发动。</summary>

        /// <summary>蓝套英雄技能「蛰伏」（2026-11-30 v4 条件）：各自第一个自己的回合固定发动（落满后）；
        /// 之后只在「本回合达不成充盈」且「手里没有可打的寒冬」时蛰伏攒费——横置全部未横置地
        /// （不产元素），下个自己的准备阶段回本等量临时灰元素〔2026-12-23 D1 前为彩〕。达得到充盈=照常运转不蛰伏；
        /// 有可打寒冬=先打寒冬不蛰伏；没有未横置地=白发动直接否。
        /// 「没有寒冬」按「没有**可打的**寒冬」实现（HasPlayableWinter）：4 费握寒冬不可打也算没有，
        /// 允许蛰伏攒费——按字面「有寒冬就不蛰伏」会在 4 费空过。
        /// 旧「4 地+寒冬→蛰伏 8 费」（2026-11-18）与「潮起优先」闸随 5 费硬门槛口径删除。</summary>
        public override bool WantHeroSkill(GameCore core, Player me)
        {
            if (!base.WantHeroSkill(core, me)) return false;
            if (IsFirstOwnTurn(core, me))
                return core.ElementPool.GetPooledCards(me).Any(pc => pc != null && !pc.IsTapped);
            if (CanOverflowTrigger(core, me)) return false;      // 本回合达得到充盈：不蛰伏
            if (HasPlayableWinter(core, me)) return false;       // 有可打寒冬：先打寒冬，不蛰伏
            return core.ElementPool.GetPooledCards(me).Any(pc => pc != null && !pc.IsTapped);
        }

        /// <summary>法术目标预选（2026-11-30 v4）：只保潮落洗回——优先把**阵亡的碑**洗回牌库
        ///（碑=引擎，抽回来才能续循环），其次才洗寒冬/潮落/潮起这类消耗品（名单=当前卡名，
        /// 旧「回潮」退役）。旧「弹回 ReturnToHand」分支随控制件出组删除。</summary>
        public override List<Entity> PickSpellTargets(GameCore core, Player me, Card card, int modeIndex)
        {
            if (HasBranchAtom(card, AtomicEffectType.ShuffleIntoDeck))
            {
                var grave = core.ZoneManager.GetCards(me, Zone.Graveyard) ?? new List<Card>();
                var picks = new List<Entity>();
                foreach (var name in new[] { "寒冬", "潮落", "潮痕碑", "深潭碑", "潮起" })
                {
                    var c = grave.FirstOrDefault(x => x is IHasName n && n.CardName == name && !picks.Contains(x));
                    if (c != null) picks.Add(c);
                }
                foreach (var c in grave)
                {
                    if (picks.Count >= 2) break;
                    if (!picks.Contains(c)) picks.Add(c);
                }
                return picks;
            }
            return null;
        }

        /// <summary>响应出牌/效果结算期目标排序（2026-11-30 v4 只保两轴）：
        /// 潮痕碑 2 伤=优先解场（DealDamage→OrderDamageTargets）；蛰伏=截断到己方未横置地牌
        ///（已横置的再蛰伏无收益，handler 也会跳过）。弹回/冻结/紊乱/回响复制/生命类分支随
        /// 控制件出组删除（本卡组已无对应原子来源）。</summary>
        public override List<Entity> OrderTargetCandidates(GameCore core, Player me, TargetSelectionRequest req)
        {
            var list = req?.Candidates;
            if (list == null || list.Count <= 1) return list;

            if (req.PromptAtom == AtomicEffectType.DealDamage)
                return OrderDamageTargets(core, me, list);

            if (req.PromptAtom == AtomicEffectType.Dormancy)
                return list.OfType<Card>()
                    .Where(c => IsUntappedPoolLand(core, me, c))
                    .Cast<Entity>()
                    .ToList();

            return list;
        }

        /// <summary>手牌卡指定抉择模式（modeIndex=响应候选携带位）的主序列原子列表。
        /// 不筛激活形态——本卡组效果全是主动效果行，CardHasAtom 的 IsActivatedEffect 过滤不适用。</summary>
        private static List<AtomicEffectInstance> ModeAtoms(Card card, int modeIndex)
        {
            var result = new List<AtomicEffectInstance>();
            var defs = GameActions.GetCastableEffectDefinitions(card);
            if (defs == null || modeIndex < 0 || modeIndex >= defs.Count) return result;
            var def = defs[modeIndex];
            if (def == null) return result;
            foreach (var atom in CardEffectConverter.EnumerateMainSequenceAtoms(def.Steps, 0))
                if (atom != null) result.Add(atom);
            if (def.Steps == null || def.Steps.Count == 0)
                foreach (var atom in def.Effects)
                    if (atom != null) result.Add(atom);
            return result;
        }

        /// <summary>卡的施放费合计（取整——与 WinterCost 同口径；modeIndex=抉择模式位）。</summary>
        private static int TotalCostOf(GameCore core, Card card, int modeIndex)
        {
            var bill = GameActions.GetCardCost(card, modeIndex);
            return bill == null ? 0 : (int)Math.Ceiling(bill.Total - 1e-4f);
        }
    }
}
