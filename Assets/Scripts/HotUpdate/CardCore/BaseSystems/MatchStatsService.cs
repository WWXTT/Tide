using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>计数作用域：本回合（每个 TurnStart 清零）/ 本局（对局期间累计）</summary>
    public enum StatScope
    {
        ThisTurn,
        ThisGame
    }

    /// <summary>
    /// 对局史计数服务（P2a 定案）——对局行为的全局累计，供共用查询：
    /// ① 卡牌效果条件（ConditionType.Custom，StringValue=statId）② AI 决策。
    ///
    /// 形态仿 ResourceLedger：实例子系统（组合根注册 + Reset 清数据 + 幂等重挂订阅），
    /// 构造即订阅（一次性挂载）。
    /// </summary>
    public class MatchStatsService
    {
        /// <summary>查询便捷口（条件求值/AI 用；组合根注册后可用）</summary>
        public static MatchStatsService Instance => GameCore.Instance?.MatchStats;

        private readonly Dictionary<Player, Dictionary<string, int>> _game =
            new Dictionary<Player, Dictionary<string, int>>();
        private readonly Dictionary<Player, Dictionary<string, int>> _turn =
            new Dictionary<Player, Dictionary<string, int>>();
        /// <summary>本回合「第一张抽到的卡」实例集（2026-09-22 旧状态门 DrawnInStandbyThisTurn 用；
        /// FirstDrawOfTurn==true 只有回合开始自然抽牌一个置位点——效果抽牌不进集）。TurnStart 清零。</summary>
        private readonly Dictionary<Player, HashSet<Card>> _standbyDrawn =
            new Dictionary<Player, HashSet<Card>>();
        private bool _subscribed;

        public MatchStatsService()
        {
            EnsureSubscribed();
        }

        // ======================================== stat 词汇表 ========================================

        public const string LifePaid = "LifePaid";                       // 通过代价支付生命值
        public const string HealOverflow = "HealOverflow";               // 角色治疗溢出
        public const string CardsRevealed = "CardsRevealed";             // 展示对手手牌张数（展示者视角）
        public const string MilledSelf = "MilledSelf";                   // 自己卡组送墓张数
        public const string NonDrawCardsGained = "NonDrawCardsGained";   // 非抽牌形式加入手牌张数
        public const string StandbySkipped = "StandbySkipped";           // 跳过自己准备阶段次数
        public const string CreaturesDied = "CreaturesDied";             // 己方随从死亡次数
        public const string CardsPlayed = "CardsPlayed";                 // 使用卡牌次数（使用宣言）
        public const string EffectsStarted = "EffectsStarted";           // 已发动的效果数（主动+自动；
                                                                         // 2026-11-29「本回合的第一个效果」门读它）
        public const string SpellsCast = "SpellsCast";                   // 施放法术次数
        public const string DamageDealt = "DamageDealt";                 // 造成伤害量（点）
        public const string DamageTaken = "DamageTaken";                 // 受到伤害量（点）
        public const string ElementsSpent = "ElementsSpent";             // 支付元素总量

        private void EnsureSubscribed()
        {
            if (_subscribed) return;
            _subscribed = true;

            var em = EventManager.Instance;
            em.Subscribe<TurnEndEvent>(OnTurnEndedClear);

            // —— 累计口径 ——
            em.Subscribe<LifePaymentCostEvent>(e => Add(e?.Player, LifePaid, e?.Amount ?? 0));
            em.Subscribe<HealEvent>(e =>
            {
                if (e?.Target is Player player && e.Overfill > 0)
                    Add(player, HealOverflow, e.Overfill);
            });
            em.Subscribe<RevealCardsEvent>(e => CountReveal(e?.Player, e?.Cards, e?.Source));
            em.Subscribe<CardMillEvent>(e => Add(e?.Player, MilledSelf, 1));
            em.Subscribe<MillDeckCostEvent>(e => Add(e?.Player, MilledSelf, e?.Cards?.Count ?? 0));
            em.Subscribe<CardEnterHandEvent>(e =>
            {
                if (e?.Player != null && e.Card != null && !e.IsDraw)
                    Add(e.Player, NonDrawCardsGained, 1);
            });
            em.Subscribe<StandbySkippedEvent>(e => Add(e?.Player, StandbySkipped, 1));

            // —— 扩展词汇（供卡条件/AI） ——
            em.Subscribe<CardDestroyEvent>(e =>
            {
                if (e?.DestroyedCard is IHasSupertype st && st.Supertype == Cardtype.Creature)
                    Add(OwnerOf(e.DestroyedCard), CreaturesDied, 1);
            });
            em.Subscribe<CardPlayEvent>(e =>
            {
                if (e?.Player == null) return;
                Add(e.Player, CardsPlayed, 1);
                if (e.PlayedCard is IHasSupertype st && st.Supertype == Cardtype.Spell)
                    Add(e.Player, SpellsCast, 1);
            });
            em.Subscribe<DamageEvent>(e =>
            {
                if (e == null) return;
                Add(ControllerOf(e.Source), DamageDealt, Math.Max(0, e.Amount));
                Add(ControllerOf(e.Target), DamageTaken, Math.Max(0, e.Amount));
            });
            em.Subscribe<ElementPoolPayEvent>(e =>
            {
                if (e?.Player == null || e.PaidCost == null) return;
                Add(e.Player, ElementsSpent, (int)e.PaidCost.Values.Sum(v => Math.Max(0f, v)));
            });

            // —— 本回合第一张抽到的卡（实例集，2026-09-22 状态门用） ——
            em.Subscribe<CardDrawEvent>(e =>
            {
                if (e?.Player == null || e.DrawnCard == null || !e.FirstDrawOfTurn) return;
                if (!_standbyDrawn.TryGetValue(e.Player, out var set))
                {
                    set = new HashSet<Card>();
                    _standbyDrawn[e.Player] = set;
                }
                set.Add(e.DrawnCard);
            });
        }

        /// <summary>展示对手手牌（展示者视角，与 RevealAccumTracker 口径一致）</summary>
        private void CountReveal(Player revealedOwner, List<Card> cards, Entity source)
        {
            var revealer = source?.GetController();
            if (revealer == null || revealedOwner == null || revealedOwner != revealer.Opponent) return;
            Add(revealer, CardsRevealed, cards?.Count ?? 0);
        }

        private static Player OwnerOf(Card card) => card?.GetOwner() ?? card?.GetController();

        private static Player ControllerOf(Entity entity)
        {
            switch (entity)
            {
                case null: return null;
                case Card card: return card.GetController();
                case Player player: return player;
                default: return entity.GetController();
            }
        }

        // ======================================== 查询与维护 ========================================

        /// <summary>查询某玩家某 stat（scope 默认本局；未知 statId 恒 0）</summary>
        public int GetStat(Player player, string statId, StatScope scope = StatScope.ThisGame)
        {
            if (player == null || string.IsNullOrEmpty(statId)) return 0;
            var dict = scope == StatScope.ThisTurn ? _turn : _game;
            return dict.TryGetValue(player, out var stats) && stats.TryGetValue(statId, out var v) ? v : 0;
        }

        /// <summary>全部 stat 快照（调试/验证/日志用）</summary>
        public Dictionary<string, int> GetSnapshot(Player player, StatScope scope = StatScope.ThisGame)
        {
            var dict = scope == StatScope.ThisTurn ? _turn : _game;
            return dict.TryGetValue(player, out var stats)
                ? new Dictionary<string, int>(stats)
                : new Dictionary<string, int>();
        }

        /// <summary>该卡是否为本回合第一张抽到的（2026-09-22 状态门 DrawnInStandbyThisTurn；
        /// 效果抽牌不算——只有 FirstDrawOfTurn 自然抽牌入集）。**2026-11-29 起无门消费**（命运一抽→
        /// 唯一 改恒真判定），保留实例集供后续条件/日志复用。</summary>
        public bool WasDrawnInStandbyThisTurn(Player player, Card card)
            => player != null && card != null
               && _standbyDrawn.TryGetValue(player, out var set) && set.Contains(card);

        /// <summary>记一次效果发动（2026-11-29「本回合的第一个效果」门的数据源）：
        /// **主动与自动都算**（法术/激活/响应/事件触发各一次），一个 EffectInstance 恰好一次——
        /// 由 <c>EffectExecutor.ExecuteAsync</c> 在结算入口记，早于该效果自身的门判定（故门读到 1=自己
        /// 就是本回合第一个）。被发动无效（NegateActivation）的也记：发动本身已经发生。</summary>
        public void RecordEffectStarted(Player player) => Add(player, EffectsStarted, 1);

        /// <summary>清空（GameCore.Reset 调用；幂等重挂订阅防 ClearAll 后静默漏挂）</summary>
        public void ClearAll()
        {
            _game.Clear();
            _turn.Clear();
            _standbyDrawn.Clear();
            // EventManager.ClearAll 会清光订阅且当前无人调用；若未来接入，幂等旗标在此复位保证重挂
            //（订阅本身一次性挂载）
        }

        /// <summary>清本回合层（_turn+_standbyDrawn，OnTurnEndedClear 同口径）——教学「重置考验」用：
        /// 重铺后回合不推进，残留统计会让 FirstEffectThisTurn 门（读 EffectsStarted）与首卡类奖励继续
        /// 按重铺前的计数判定；_game 全局累计不动。</summary>
        public void ClearTurnScope()
        {
            _turn.Clear();
            _standbyDrawn.Clear();
        }

        // ======================================== 内部 ========================================

        private void Add(Player player, string statId, int amount)
        {
            if (player == null || amount <= 0) return;
            Bump(_game, player, statId, amount);
            Bump(_turn, player, statId, amount);
        }

        private static void Bump(Dictionary<Player, Dictionary<string, int>> dict, Player player, string statId, int amount)
        {
            if (!dict.TryGetValue(player, out var stats))
            {
                stats = new Dictionary<string, int>();
                dict[player] = stats;
            }
            stats.TryGetValue(statId, out var v);
            stats[statId] = v + amount;
        }

        /// <summary>本回合层清零（全局回合口径：双方共享同一个"当前回合"）——
        /// 2026-10-19 订阅序修复：清零挂 TurnEnd（原 TurnStart）。GameCore 的 TurnStart 订阅
        /// （其内做回合准备抽牌）先于本服务注册（MatchStats 在 GameCore 构造后段创建）——原次序
        /// 同一事件分派内"先抽牌登记 _standbyDrawn、后清零"，刚登记即被清，DrawnInStandbyThisTurn
        /// 恒假（命运之牌是首个 settle=1 实卡——2026-11-11 重编号后曾属教学三，2026-12-15 新五课制中为
        /// 第三课·条件分支（id=conditional_branching）；此前从未暴露）；挂 TurnEnd 语义等价
        /// （回合层统计只在回合进行中消费）且对订阅先后序天然免疫。</summary>
        private void OnTurnEndedClear(TurnEndEvent e)
        {
            _turn.Clear();
            _standbyDrawn.Clear();
        }
    }
}
