using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
        // D4 拆分（2026-12-02）：连锁与除外区/手牌状态探针 + KeyStateDump/小工具；类本体、字段与枚举入口仍在 GreenRampStrategy.cs。
        // 2026-12-25 定稿版：墓地整链移除——本文件原读 Zone.Graveyard 的探针（HasUsefulGrave/CoreInGraveyard/
        // GyHasBloom/KeyStateDump）全部改读 Zone.Exile（弃牌/死亡/结算完的法术进除外区，归根=除外区回手）；
        // 方法名沿用 Grave/Gy 前缀，避免调用方大面积改名。
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        /// <summary>弃牌时的保留分（越低越先丢）。2026-11-30 用户口径：**T4 起手里第一优先保留 1 张归根**
        /// ——有归根=有回收/循环，阿格洛斯/地/小精灵都能捞回来；其次核心件。</summary>
        private static float DiscardKeepScore(string name)
        {
            if (name == null) return 0f;
            if (name == NameReturn) return 1300f;   // 第一优先：1 张归根
            if (CoreNames.Contains(name)) return 1000f;
            if (RampNames.Contains(name)) return 600f;
            if (name == NameSpirit) return 100f;
            return 50f;
        }
        /// <summary>除外区里有值得用归根捞回来的牌（核心/归根/成长/小精灵）。2026-12-25 起读除外区。</summary>
        private static bool HasUsefulGrave(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Exile) ?? new List<Card>())
            {
                if (c == null) continue;
                string n = NameOf(c);
                if (n == null) continue;
                if (CoreNames.Contains(n) || n == NameReturn || RampNames.Contains(n) || n == NameSpirit) return true;
            }
            return false;
        }
        /// <summary>ShouldHold 的静态可用版（ShortfallNeed 里不能用实例方法递归调用）。
        /// 2026-11-15 用户给的阶段标准：**T3/T4 只做成长，T5/T6 虚化+成长，T7/T8 出暗影豹**——
        /// 所以 9 地之前手里还有成长/虚化时，回收先留手（别把 T4 的费花在「小精灵+回收」上）。</summary>
        private static bool ShouldHoldStatic(GameCore core, Player me, Card card)
        {
            string name = NameOf(card);
            if (name == null) return false;
            if (name == NameReturn)
            {
                if (ReturnHeldEarly(core, me)) return true;                     // 成长/虚化还没落地 → 回收留手
                return GyCount(core, me) < 2 || !HasUsefulGrave(core, me);      // 除外区≥2 且有货才捞
            }
            // 虚化（2026-11-15 修）：**自己回合永远留手**（指示物回合末清一层 → 打了等于白给），
            // 只在对手回合的响应窗打。这一条必须放在「手里有回收就不攒」之前——否则手里有归根时
            // 虚化会被当成可打牌白扔在自己回合（实测 T5 自回合支付 绿×4 贴了个空）。
            if (name == NameVeil && core.TurnEngine != null
                && ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return true;
            // 2026-11-15 用户定案：真正要留的 key 只有「回收」。手里有回收 → 其它都不攒；
            // 没有回收时枯竭等目标（全取，有地就打）、暗影豹等地/钱到位（下位替代）。
            if (HandCopies(core, me, NameReturn) > 0) return false;
            if (name == NameVeil) return true;
            if (EraseNames.Contains(name)) return OpponentLands(core, me) == 0;
            // 小精灵（2026-11-15 用户定案）：**永远不攒**——每回合只要手里有，第一张就打它（首卡 −2 交出去）。
            if (name == NameSpirit) return false;
            // 沃土就差 1~4 点、手里能补出来 → **别的牌先别花这笔费**（先凑成长；虚化/回收都往后放）。
            // 这是用户口径「手里有这两张卡就该 100% 达成」的关键：不中途把费花在虚化/回收上。
            if ((name == NameVeil || name == NameReturn) && BloomShort(core, me)) return true;
            if (name == NamePanther)
                return HandCopies(core, me, name) <= 1 && TotalLands(core, me) < 11;
            return false;
        }

        /// <summary>9 地之前、手里还有成长/虚化可打 → 回收留手（把折扣和费让给成长线）。
        /// 2026-11-15 用户口径：T3/T4 只做成长（回收留手），**T5 起要先用回收开场**（回收+牺牲+补地
        /// 把 8 费凑出来，再沃土+虚化），所以门槛只卡到 5 地。</summary>
        private static bool ReturnHeldEarly(GameCore core, Player me)
            => TotalLands(core, me) < 5
               && (HandCopies(core, me, NameBloom) > 0 || HandCopies(core, me, NameVeil) > 0);

        /// <summary>「操作表」（2026-11-15 用户口径）：按当前费缺口返回（牺牲张数, 需要补地张数）。
        /// · 缺口 ≤1：小精灵首卡 −2 已经覆盖，不用祭；
        /// · 缺口 2：牺牲 1 张（优先小精灵/已横置地）；
        /// · 缺口 3~4 且有可用地：牺牲 2 + 落 1 地；
        /// · 缺口 3~4 且没有可用地（有回收）：牺牲 4 + 落 3 地（靠回收把手牌补回来）。
        /// 用户口径：费够时穿插回收是纯收益，只有「回收+牺牲」后仍召唤不出生物才降级。</summary>
        private static (int sac, int lands) ManaOps(int need, bool spareLand, bool hasReturn)
        {
            if (need <= 1) return (0, 0);
            if (need == 2) return (1, 0);
            if (need <= 4 && spareLand) return (2, 1);
            if (need <= 4 && hasReturn) return (4, 3);
            return (Math.Min(Math.Max(need, 1), 4), Math.Max(0, need - 2));
        }

        /// <summary>手里那张沃土这一回合「差 1~4 点就能打」——牺牲只服务它。</summary>
        private static bool BloomShort(GameCore core, Player me)
        {
            return ShortBy(core, me, NameBloom, 4);
        }

        /// <summary>「回收 + 牺牲 + 生物」整链能不能打（用户口径：费够时穿插回收是纯收益）。
        /// 实例方法（2026-12-13 修绿镜像共用）：经 ChainReach 读本座进度位。</summary>
        private bool CanChainReturnBeast(GameCore core, Player me)
        {
            if (HandCopies(core, me, NameReturn) == 0) return false;
            if (!HasBeastInHand(core, me)) return false;
            int reach = ChainReach(core, me);
            return reach >= 9;      // 小精灵1 + 归根4 + 生物8，扣掉 −2 层 + 牺牲彩 ≈ 9
        }

        /// <summary>「小精灵 + 牺牲 + 生物」链能不能打（没有回收时的降级线）。
        /// 实例方法（2026-12-13 修绿镜像共用）：经 ChainReach 读本座进度位。</summary>
        private bool CanChainBeast(GameCore core, Player me)
        {
            if (!HasBeastInHand(core, me)) return false;
            return ChainReach(core, me) >= 7;
        }

        /// <summary>可达费 = 未横置地 + 可祭张数 + 最多补 2 块地。
        /// 实例方法（2026-12-13 修绿镜像共用）：经 LandInHand → LandsAsFodder 读本座进度位。</summary>
        private int ChainReach(GameCore core, Player me)
            => AvailableMana(core, me) + FodderCount(core, me) + Math.Min(LandInHand(core, me), 2);

        private static bool HasBeastInHand(GameCore core, Player me)
            => HandCopies(core, me, NameBeast) > 0 || HandCopies(core, me, NamePanther) > 0;

        /// <summary>本局是否已经召唤过生物（荒原猎兽/暗影豹在场）——首次召唤后回到成长线。</summary>
        private static bool HasSummonedBeast(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Any(c => c != null && c.IsAlive
                          && (NameOf(c) == NameBeast || NameOf(c) == NamePanther));

        /// <summary>手里的可召唤生物（荒原猎兽/暗影豹）这一回合差 1~3 点就能打。</summary>
        private static bool BeastShort(GameCore core, Player me)
            => ShortBy(core, me, NameBeast, 3) || ShortBy(core, me, NamePanther, 3);

        /// <summary>指定名字的手牌当前是否「差 1..maxNeed 点就能打」。</summary>
        private static bool ShortBy(GameCore core, Player me, string want, int maxNeed)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null || NameOf(c) != want) continue;
                if (GameActions.CanAffordCast(core, me, c, 0)) continue;
                int total = (int)Math.Ceiling(GameActions.GetCardCost(c, 0).Total - 1e-4f);
                int need = total - AvailableMana(core, me);
                if (need > 0 && need <= maxNeed) return true;
            }
            return false;
        }

        // ======================================== 局面读数 ========================================

        /// <summary>对手元素池地牌数（枯竭·全取的目标面）。</summary>
        private static int OpponentLands(GameCore core, Player me)
            => core.ElementPool.GetPooledCards(me.Opponent).Count();

        /// <summary>地牌池里躺着的关键件（被成长随机拉进去的核心组件 / 虚化）——祭掉救回手。</summary>
        private static List<Card> CoreStuckInPool(GameCore core, Player me)
        {
            var result = new List<Card>();
            foreach (var pc in core.ElementPool.GetPooledCards(me))
            {
                if (pc?.SourceCard == null) continue;
                string name = NameOf(pc.SourceCard);
                if (name != null && (CoreNames.Contains(name) || name == NameVeil)) result.Add(pc.SourceCard);
            }
            return result;
        }

        /// <summary>除外区里的核心件张数（方法名沿用；2026-12-25 起读除外区）。</summary>
        private static int CoreInGraveyard(GameCore core, Player me)
        {
            int n = 0;
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Exile) ?? new List<Card>())
                if (c != null && CoreNames.Contains(NameOf(c) ?? "")) n++;
            return n;
        }

        private static bool HasUnaffordableHandCard(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
            {
                if (c == null) continue;
                int total = (int)Math.Ceiling(GameActions.GetCardCost(c, 0).Total - 1e-4f);
                if (total > 0 && !GameActions.CanAffordCast(core, me, c, 0)) return true;
            }
            return false;
        }

        /// <summary>本回合是否还没发动过效果（2026-11-29：原「本回合首张出牌」口径 → 「本回合第一个效果」，
        /// 与 FirstEffectThisTurn 门同源 MatchStatsService.EffectsStarted——门=计数==1（含自己），故预判=计数==0）。</summary>
        private static bool IsFirstEffectThisTurn(GameCore core, Player me)
        {
            var stats = MatchStatsService.Instance;
            if (stats == null) return false;
            return stats.GetStat(me, MatchStatsService.EffectsStarted, StatScope.ThisTurn) == 0;
        }

        private static int CardsPlayedThisTurn(GameCore core, Player me)
        {
            var stats = MatchStatsService.Instance;
            return stats == null ? 0 : stats.GetStat(me, MatchStatsService.CardsPlayed, StatScope.ThisTurn);
        }

        /// <summary>全取循环卡组识别：牌库/手牌/除外区里的“归根”总数 ≥5。</summary>
        private static bool IsLoopDeck(GameCore core, Player me)
            => GreenPlan.IsLoopDeck(core, me); // v24：下沉 GreenPlan

        /// <summary>手里是否有沃土还没带满 2 层「费用降低（绿）」（2026-11-16 T5 小精灵首卡的
        /// 启用条件：7 地费线要靠新 −2 层把沃土 6→4；没有沃土在手/都带满层 → 用不上）。</summary>
        private static bool HandBloomNeedsLayers(GameCore core, Player me)
        {
            foreach (var c in core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                if (c != null && NameOf(c) == NameBloom
                    && c.GetCounterCount(CounterRules.CostDownGreenCounter) < 2) return true;
            return false;
        }

        /// <summary>全局回合刻度（T 编号）：先手 = TurnNumber，后手 = TurnNumber-1。
        /// T5 = 刻度 5：**先手全局第 5 回合 / 后手全局第 6 回合**（各自第 3 次行动）。
        /// v24：真源=GreenPlan.TurnScale。</summary>
        private static int TurnScale(GameCore core, Player me)
            => GreenPlan.TurnScale(core, me);

        /// <summary>T5 全取循环：先手 T5 / 后手 T6 且是循环卡组。</summary>
        private static bool IsLoopT5(GameCore core, Player me)
            => TurnScale(core, me) == 5 && IsLoopDeck(core, me);

        private static int GyCount(GameCore core, Player me)
            => GreenPlan.GyCount(core, me); // v24：下沉 GreenPlan

        /// <summary>全取循环识别：牌库/手牌/除外区里的“归根”总数 ≥5（本卡组 10 张；旧卡组 0）。</summary>
        private static int TotalReturnCopies(GameCore core, Player me)
            => GreenPlan.TotalReturnCopies(core, me); // v24：下沉 GreenPlan

        /// <summary>除外区里是否有沃土（T5 归根必须优先把沃土捞回来；2026-12-25 起读除外区）。</summary>
        private static bool GyHasBloom(GameCore core, Player me)
            => (core.ZoneManager.GetCards(me, Zone.Exile) ?? new List<Card>())
                .Any(c => c != null && NameOf(c) == NameBloom);

        /// <summary>阶段A诊断（2026-11-16 §4.2）：固定回合全量状态——手牌/场上/除外区/元素池(横置*)/可用费/阿格洛斯位置。
        /// 纯日志、不改任何行为；排查口径 §0.4（状态优先于日志）。诊断期结束可整段删除。</summary>
        private static string KeyStateDump(GameCore core, Player me, int game, int turn)
        {
            string Group(IEnumerable<Card> cs)
                => string.Join(",", (cs ?? new List<Card>()).Where(c => c != null)
                    .GroupBy(NameOf).Select(g => (g.Key ?? "?") + "×" + g.Count()));
            string agros;
            if (HandCopies(core, me, NamePanther) > 0) agros = "hand";
            else if (AgrosOnField(core, me) > 0) agros = "field";
            else if (core.ElementPool.GetPooledCards(me).Any(pc => pc?.SourceCard != null && NameOf(pc.SourceCard) == NamePanther)) agros = "pool";
            else if ((core.ZoneManager.GetCards(me, Zone.Exile) ?? new List<Card>()).Any(c => c != null && NameOf(c) == NamePanther)) agros = "gy"; // gy=除外区（键名沿用）
            else agros = "deck";
            var poolCards = string.Join(",", core.ElementPool.GetPooledCards(me)
                .Where(pc => pc?.SourceCard != null)
                .Select(pc => (NameOf(pc.SourceCard) ?? "?") + (pc.IsTapped ? "*" : "")));
            string HandDisc() => string.Join(",", (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .Where(c => c != null && (NameOf(c) == NameBloom || NameOf(c) == NameReturn))
                .Select(c => (NameOf(c) == NameBloom ? "B" : "R") + c.GetCounterCount(CounterRules.CostDownGreenCounter)));
            return $"[green-state] game={game} turn={turn} hand=[{Group(core.ZoneManager.GetCards(me, Zone.Hand))}] " +
                   $"field=[{Group(core.ZoneManager.GetCards(me, Zone.Battlefield))}] gy=[{Group(core.ZoneManager.GetCards(me, Zone.Exile))}] " +
                   $"pool={TotalLands(core, me)}/{core.ElementPool.GetLandCap(me)}(绿{CountLands(core, me, ManaType.Green)},横{TappedLands(core, me)})[{poolCards}] " +
                   $"mana={AvailableMana(core, me)} agros={agros} disc=[{HandDisc()}]";
        }

        // ======================================== 小工具 ========================================

        // v24（2026-12-01 P2）：以下小工具真源=GreenPlan（观测/LAE/option 执行器共用），此处委托。
        private static string NameOf(Card card) => GreenPlan.NameOf(card);

        private static bool Is(Card card, string name) => GreenPlan.Is(card, name);

        private static int HandCopies(GameCore core, Player me, string name)
            => GreenPlan.HandCopies(core, me, name);

        private static int CountLands(GameCore core, Player me, ManaType color)
            => GreenPlan.CountLands(core, me, color);

        private static int TotalLands(GameCore core, Player me)
            => GreenPlan.TotalLands(core, me);

        /// <summary>2026-11-16 仅守卫生物配对：己方最低属性守 → 对手最高属性攻，依次一一对应。
        /// 返回“这只攻击者对应的守卫”；不在配对表（对面攻击者多于守卫）返回 null。</summary>
        private static Card GuardAssignmentFor(GameCore core, Player me, Card attacker)
        {
            if (core?.ZoneManager == null || me == null || attacker == null) return null;
            int Stat(Card c)
            {
                if (c == null) return 0;
                return core.LayerEngine.CalculatePower(c) + core.LayerEngine.CalculateToughness(c);
            }
            bool IsGuardOnly(Card c)
            {
                if (!(c is CardWrapper w)) return false;
                var d = w.GetData();
                return d != null && d.Supertype == Cardtype.Creature && d.GuardAbility && !d.AttackAbility;
            }
            var guards = (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Where(c => c != null && c.IsAlive && c.CanSpendStamina(StaminaRules.GuardCost) && IsGuardOnly(c)) // 守卫体力闸（原 !IsTapped，2026-12-25 改）
                .OrderBy(Stat).ThenBy(c => c.ID, StringComparer.Ordinal)
                .ToList();
            if (guards.Count == 0) return null;
            var enemies = (core.ZoneManager.GetCards(me.Opponent, Zone.Battlefield) ?? new List<Card>())
                .Where(c => c != null && c.IsAlive && c.IsLivingUnit() && core.LayerEngine.CalculatePower(c) > 0)
                .OrderByDescending(Stat)
                .ThenByDescending(c => core.LayerEngine.CalculatePower(c))
                .ThenBy(c => c.ID, StringComparer.Ordinal)
                .ToList();
            int idx = enemies.FindIndex(c => ReferenceEquals(c, attacker));
            return idx >= 0 && idx < guards.Count ? guards[idx] : null;
        }

        /// <summary>2026-11-16 T7 固定序：场上有母巢、召唤费只差 1~2 点，且池里有足够横置地可祭。</summary>
        /// 典型：10 地 → 母巢本体 1 后剩 9，召唤 10，差 1；祭一块横置地 +1 彩正好补上。</summary>
        private static bool NestActivationShort(GameCore core, Player me, out int shortBy)
        {
            shortBy = 0;
            if (core?.TurnEngine == null || TurnScale(core, me) < 7) return false;
            var units = (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Where(c => c != null && c.IsAlive && c.IsLivingUnit()).ToList();
            bool battle = units.Any(c => NameOf(c) == NameBattleNest);
            bool lifelink = units.Any(c => NameOf(c) == NameLifelinkNest);
            bool worker = units.Any(c => NameOf(c) == NameWorkerNest);
            if (!battle && !lifelink && !worker) return false;
            int need = battle ? 5 : worker ? 2 : 3;
            if (!HasSummonRoom(core, me, need)) return false;
            int activation = battle ? 10 : worker ? 4 : 6;
            shortBy = activation - AvailableMana(core, me);
            return shortBy > 0 && shortBy <= TappedLands(core, me);
        }

        /// <summary>母巢已在场时，还能不能容下 need 个衍生物（单位区 10 格〔v25〕；母巢本体已在当前生物数里）。</summary>
        private static bool HasSummonRoom(GameCore core, Player me, int need)
        {
            int idx = ReferenceEquals(me, core?.Player1) ? 0 : 1;
            int cap = GameBoard.BoardLayout.UnitCells(idx).Count;
            int units = (core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>())
                .Count(c => c != null && c.IsAlive && c.IsLivingUnit());
            return cap - units >= need;
        }
    }
}
