using System;
using System.Collections.Generic;

namespace CardCore
{
    /// <summary>声明期交互参数（2026-11-15 v0.3 移动/宣言规格；P1 2026-11-19 落地）：随发动入栈
    ///（GameActions.PlayCard/PlayCardInResponse/ActivateEffect/ActivateHeroSkill 的 trailing optional
    /// 参数 → PendingEffect/EffectInstance.Interaction → 执行上下文），结算期由 handler 消费
    ///（MoveUnitHandler 选格 / ProphecyHandlerUtil.AskCardNameAsync 卡名 / v20 SummonTokenHandler 落位计划）。
    /// null=无（行为与旧版完全一致，UI 桥/预置照旧）。</summary>
    public sealed class InteractionParams
    {
        /// <summary>宣言卡名（原始卡名，不含 "Name:" 前缀——编码由消费口按 handler 契约补）。</summary>
        public string DeclaredName;

        /// <summary>移动落格（-1=未指定）。</summary>
        public int MoveX = -1;

        /// <summary>移动落格（-1=未指定）。</summary>
        public int MoveZ = -1;

        /// <summary>是否携带有效落格。</summary>
        public bool HasMoveCell => MoveX >= 0 && MoveZ >= 0;

        /// <summary>召唤落位（声明期，2026-11-20 计划 §3.1）：按召唤顺序的己方单位格下标
        ///（BoardLayout.UnitCells 的 0..9〔v25〕）；null/空=无（触发式/奖励/旧路径走默认计划）。
        /// 消费：SummonTokenHandler 结算期逐只按序落位（竞态兜底=最近空格）；单源算法在
        /// CardCore/Board/SummonPlacementRules（默认计划/候选/团结预测）。</summary>
        public List<int> SummonCells;

        /// <summary>是否携带召唤落位计划。</summary>
        public bool HasSummonCells => SummonCells != null && SummonCells.Count > 0;

        /// <summary>召唤直接进墓地（2026-12-14 用户定案）：战场无空格时按规则「还尝试入场的生物
        /// 直接进入墓地」，或玩家在落位窗主动选「直接进墓地（不选格）」——不弹/跳过选格、
        /// 不取消召唤/发动，结算期把本次召唤的衍生物直接放墓地。与 SummonCells 互斥：true 时
        /// handler 忽略落位计划。</summary>
        public bool SummonToExile; // 原 SummonToGrave（2026-12-25 定稿版墓地移除：满场召唤直入除外区）

        /// <summary>宣言候选序号（动作特征 [16]，P1 v0.3）：DeclaredName 在该效果候选表的下标
        ///（0..15 钳位；-1=未设置）。由 LAE 展开时写入，仅随行特征消费（引擎不读）。</summary>
        public int DeclaredIndex = -1;

        /// <summary>预言类别（2026-12-04 二次定案；**不是特征维，不进 [16] 语义**）：
        /// 0=非预言行 / 1=Creature / 2=Spell / 3=Enchantment。由 LAE 按
        /// `ProphecyTypeMemory.Predict(对手)` **只展开一行**时写入；`[16]` 恒 0。
        /// 仅走协议做诊断/离线统计，Python 不再按它改选。</summary>
        public int ProphecyType;

        /// <summary>预言行分组（同一次 InteractionVariants 展开的行同组；0=非预言行）。
        /// 当前只产 1 行，保留分组字段供防御/未来多行扩展。</summary>
        public int ProphecyGroup;
    }

    /// <summary>声明期召唤落位选择结果（2026-12-14）：UI 落位窗返回——Cells=逐只落位下标
    ///（BoardLayout.UnitCells 己方序）；ToGrave=true=直接进墓地（战场已满的规则路径，或玩家在
    /// 落位窗里主动选「直接进墓地（不选格）」）。null=玩家取消（声明期=撤销发动；触发式=回落默认/自动）。</summary>
    public sealed class SummonPlacementPlan
    {
        public List<int> Cells;
        public bool ToGrave;

        /// <summary>战场已满：不选格，直接进墓地。</summary>
        public static SummonPlacementPlan Grave() => new SummonPlacementPlan { ToGrave = true };
    }

    /// <summary>AI/训练可用的宣言候选名单（2026-12-04 用户定案：只按「见过的对手展示名」）：
    /// SearchDeck（检索）→ 己方牌库去重名（己方信息天然全可读）；
    /// DeclareHand（强夺）/ DeclareDeck（窃取）→ **本局在该区域见过的对手卡名中取分数最高的一名**
    ///（RevealedNameMemory：展示事件 + 从该区打出的出牌事件；实例仍在该区=最高分，
    /// 已离开=只按最近一次见到的时序兜底）。不再使用预组常见名/公开区名——没见过的名字不猜。
    /// 候选空=该效果仍产出一行空宣言（保留 2026-11-29「可打这张牌、空转」口径）。
    /// 行语义仍只在 [16] declaredNameIndex（0 或 -1），不新增特征维。</summary>
    public static class DeclarationCandidates
    {
        /// <summary>候选上限（动作特征 [16] 0..15）。检索仍可多候选；强夺/窃取恒至多 1 名。</summary>
        public const int MaxCandidates = 16;

        /// <summary>该原子的宣言候选名（distinct 保序；空名跳过）。其他原子/无候选=空表。</summary>
        public static List<string> For(GameCore core, Player me, AtomicEffectInstance atom)
        {
            var result = new List<string>();
            if (core?.ZoneManager == null || atom == null || me == null) return result;
            switch (atom.Type)
            {
                case AtomicEffectType.SearchDeck: // 检索：己方牌库（己方信息，天然可读）
                    AddNames(result, new HashSet<string>(), core.ZoneManager.GetCards(me, Zone.Deck));
                    if (result.Count > MaxCandidates)
                        result.RemoveRange(MaxCandidates, result.Count - MaxCandidates);
                    return result;
                case AtomicEffectType.DeclareHand: // 强夺：对手手牌区见过的名字，取最高分
                {
                    var top = RevealedNameMemory.TopName(me.Opponent, Zone.Hand);
                    if (!string.IsNullOrEmpty(top)) result.Add(top);
                    return result;
                }
                case AtomicEffectType.DeclareDeck: // 窃取：对手牌库区见过的名字，取最高分
                {
                    var top = RevealedNameMemory.TopName(me.Opponent, Zone.Deck);
                    if (!string.IsNullOrEmpty(top)) result.Add(top);
                    return result;
                }
                default:
                    return result;
            }
        }

        private static void AddNames(List<string> result, HashSet<string> seen, IEnumerable<Card> cards)
        {
            if (cards == null) return;
            foreach (var c in cards)
            {
                var name = (c as IHasName)?.CardName;
                if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                result.Add(name);
            }
        }
    }

    /// <summary>
    /// v26（2026-12-04 用户定案）「见过的对手卡名」记忆：只记录对手在**隐藏区**（手牌/牌库）
    /// 被展示过、或从该区打出的卡名；供强夺/窃取按「该名字还在对应区域的分数」取最高一名。
    ///
    /// 记什么：RevealCardsEvent（展示原子/占卜/发现等统一口，RevealRules.Reveal 发布）+
    /// CardPlayEvent.FromZone（从手牌/牌库打出=该名字曾在该区）。同一 Card 实例多次见到
    /// 只记一次；名字按卡面 `CardName` 去重（同名不同效果在现有宣言规则里本就不可区分）。
    ///
    /// 分数：实例**仍在该区**=1.0（多张仍存活略加分）；全部离开=极小的时序兜底分
    ///（最近见到的优先），只为「有见过名字时仍能发动、收益少一点没关系」的兜底，不猜没见过的名。
    /// 跨局由 GameCore.InitGame 调 Reset 清空；每进程只订阅一次事件。
    /// </summary>
    public static class RevealedNameMemory
    {
        private sealed class SeenName
        {
            public readonly HashSet<Card> Instances = new HashSet<Card>();
            public int LastSeenTurn;
        }

        private static readonly Dictionary<Player, Dictionary<Zone, Dictionary<string, SeenName>>> _seen
            = new Dictionary<Player, Dictionary<Zone, Dictionary<string, SeenName>>>();
        private static EventManager _bus;
        private static bool _subscribed;

        /// <summary>跨局清空（GameCore.InitGame 调用）。</summary>
        public static void Reset()
        {
            _seen.Clear();
            EnsureSubscribed();
        }

        /// <summary>对手在指定隐藏区见过的名字中分数最高的一名；没有见过=null。</summary>
        public static string TopName(Player owner, Zone zone)
        {
            EnsureSubscribed();
            if (owner == null) return null;
            if (!_seen.TryGetValue(owner, out var byZone)) return null;
            if (!byZone.TryGetValue(zone, out var names) || names.Count == 0) return null;

            int turn = CurrentTurn();
            string best = null;
            float bestScore = -1f;
            int bestSeenTurn = int.MinValue;
            foreach (var kv in names)
            {
                var state = kv.Value;
                int alive = 0;
                foreach (var c in state.Instances)
                    if (c != null && c.GetZone() == zone) alive++;
                // 还在该区：必中优先；多张存活略加分（同名多张更值得宣言）。
                // 全离开：极小时序分，仅用于「有见过名字时仍让效果发动」的兜底。
                float score = alive > 0
                    ? 1.0f + Math.Min(alive, 9) * 0.01f
                    : 0.001f / (1 + Math.Max(0, turn - state.LastSeenTurn));
                bool better = score > bestScore + 1e-6f
                    || (Math.Abs(score - bestScore) <= 1e-6f
                        && (state.LastSeenTurn > bestSeenTurn
                            || (state.LastSeenTurn == bestSeenTurn
                                && (best == null || string.CompareOrdinal(kv.Key, best) < 0))));
                if (!better) continue;
                best = kv.Key;
                bestScore = score;
                bestSeenTurn = state.LastSeenTurn;
            }
            return best;
        }

        private static void EnsureSubscribed()
        {
            var em = EventManager.Instance;
            if (em == null) return; // 无事件总线（纯数据验证）——查询返回空表即可
            if (_subscribed && ReferenceEquals(_bus, em)) return;
            _bus = em;
            _subscribed = true;
            em.Subscribe<Attribute.RevealCardsEvent>(OnReveal);
            em.Subscribe<CardPlayEvent>(OnPlay);
        }

        private static void OnReveal(Attribute.RevealCardsEvent e)
        {
            if (e?.Cards == null) return;
            foreach (var card in e.Cards)
            {
                if (card == null) continue;
                var zone = card.GetZone();
                if (zone == Zone.Hand || zone == Zone.Deck) Note(e.Player, card, zone);
            }
        }

        private static void OnPlay(CardPlayEvent e)
        {
            if (e?.PlayedCard == null) return;
            if (e.FromZone != Zone.Hand && e.FromZone != Zone.Deck) return;
            Note(e.Player, e.PlayedCard, e.FromZone);
        }

        private static void Note(Player owner, Card card, Zone zone)
        {
            if (owner == null || card == null) return;
            var name = (card as IHasName)?.CardName;
            if (string.IsNullOrEmpty(name)) return;
            if (!_seen.TryGetValue(owner, out var byZone))
            {
                byZone = new Dictionary<Zone, Dictionary<string, SeenName>>();
                _seen[owner] = byZone;
            }
            if (!byZone.TryGetValue(zone, out var names))
            {
                names = new Dictionary<string, SeenName>(StringComparer.Ordinal);
                byZone[zone] = names;
            }
            if (!names.TryGetValue(name, out var state))
            {
                state = new SeenName();
                names[name] = state;
            }
            state.Instances.Add(card);
            state.LastSeenTurn = CurrentTurn();
        }

        private static int CurrentTurn() => GameCore.Instance?.TurnEngine?.TurnNumber ?? 0;
    }

    /// <summary>
    /// v26（2026-12-04 用户定案）预言类别记忆：不做模型 argmax，纯 C# 统计对手**展示过/打出过**的
    /// 卡类别（Creature/Spell/Enchantment），按「次数 + 最近见到」打分取最高，供
    /// `ProphecyNextCard` 只产出一行 `Type:*`（不再三选一让模型挑）。
    ///
    /// 记录来源：RevealCardsEvent（手牌/牌库展示）+ CardPlayEvent.FromZone==Hand（手牌打出）。
    /// 计分：score = 次数 + 0.5/(1+回合差)（最近见到的加权）；无任何观测 → 默认 Creature，
    /// 保证效果能发动（命中率不保证）。跨局由 GameCore.InitGame 调 Reset 清空。
    /// 名字/类别都按卡面公开信息，不读对手未公开手牌/牌库。
    /// </summary>
    public static class ProphecyTypeMemory
    {
        private sealed class TypeStat
        {
            public readonly int[] Counts = new int[3];
            public readonly int[] LastTurn = new int[3];
        }

        private static readonly Dictionary<Player, TypeStat> _stats = new Dictionary<Player, TypeStat>();
        private static EventManager _bus;
        private static bool _subscribed;

        /// <summary>跨局清空（GameCore.InitGame 调用）。</summary>
        public static void Reset()
        {
            _stats.Clear();
            EnsureSubscribed();
        }

        /// <summary>预测对手下一张手牌出牌的类别（0=Creature/1=Spell/2=Enchantment）。
        /// 无观测时返回 0（默认 Creature）——只保证预言行有合法类别可宣言。</summary>
        public static int Predict(Player opponent)
        {
            EnsureSubscribed();
            if (opponent == null || !_stats.TryGetValue(opponent, out var st)) return 0;
            int turn = CurrentTurn();
            int bestType = 0;
            float bestScore = -1f;
            int bestTurn = int.MinValue;
            for (int t = 0; t < 3; t++)
            {
                if (st.Counts[t] <= 0) continue;
                float score = st.Counts[t] + 0.5f / (1 + Math.Max(0, turn - st.LastTurn[t]));
                bool better = score > bestScore + 1e-6f
                    || (Math.Abs(score - bestScore) <= 1e-6f
                        && (st.LastTurn[t] > bestTurn
                            || (st.LastTurn[t] == bestTurn && t < bestType)));
                if (!better) continue;
                bestScore = score;
                bestTurn = st.LastTurn[t];
                bestType = t;
            }
            return bestType; // 无观测时保持 0
        }

        private static void EnsureSubscribed()
        {
            var em = EventManager.Instance;
            if (em == null) return;
            if (_subscribed && ReferenceEquals(_bus, em)) return;
            _bus = em;
            _subscribed = true;
            em.Subscribe<Attribute.RevealCardsEvent>(OnReveal);
            em.Subscribe<CardPlayEvent>(OnPlay);
        }

        private static void OnReveal(Attribute.RevealCardsEvent e)
        {
            if (e?.Cards == null) return;
            foreach (var card in e.Cards)
            {
                if (card == null) continue;
                var zone = card.GetZone();
                if (zone == Zone.Hand || zone == Zone.Deck) Note(e.Player, card);
            }
        }

        private static void OnPlay(CardPlayEvent e)
        {
            if (e?.PlayedCard == null || e.FromZone != Zone.Hand) return;
            Note(e.Player, e.PlayedCard);
        }

        private static void Note(Player owner, Card card)
        {
            if (owner == null || card == null) return;
            int type = TypeCode(card);
            if (type < 0) return;
            if (!_stats.TryGetValue(owner, out var st))
            {
                st = new TypeStat();
                _stats[owner] = st;
            }
            st.Counts[type]++;
            st.LastTurn[type] = CurrentTurn();
        }

        /// <summary>卡类别 → 0=Creature/1=Spell/2=Enchantment；其他（地/神器等）=-1 不参与。</summary>
        private static int TypeCode(Card card)
        {
            if (card is not IHasSupertype t) return -1;
            return t.Supertype switch
            {
                Cardtype.Creature => 0,
                Cardtype.Spell => 1,
                Cardtype.Enchantment => 2,
                _ => -1,
            };
        }

        private static int CurrentTurn() => GameCore.Instance?.TurnEngine?.TurnNumber ?? 0;
    }
}
