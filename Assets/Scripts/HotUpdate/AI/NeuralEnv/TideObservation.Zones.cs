using System;
using System.Collections.Generic;
using System.IO;
using CardCore;
using CardCore.Attribute;
using GameBoard;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：区域编码写入（WriteZone/牌库分组/牌库顶/被展示/逐卡行）；类本体、字段与枚举入口仍在 TideObservation.cs。
        // 2026-12-03 场地概念移除：场地卡专用槽写入已删，[191]/[192] 恒空（v25 起址前移）。
        // 2026-12-25 v27：墓地整链移除——除外区改由 WriteExile 跨段写入（主段 [70..77] + 溢出段 [36..65]
        // 原墓地槽），Zone.Graveyard 不再编码；卡特征 [6] 横置→力竭、[7] canAttack 改体力闸。
    public sealed partial class TideObservation
    {
        private void WriteZone(GameCore core, Player p, int baseSlot, Zone zone, int cap,
            bool conceal, BoardState board, int playerIdx)
        {
            var zm = core.ZoneManager;
            var layer = core.LayerEngine;
            var cards = zm.GetCards(p, zone);
            if (cards == null) return;

            // 2026-12-03 场地概念移除：战场槽直接按区列表序编码（不再剔场地）。
            // 元素池地牌：横置态与锁色在 PooledCard 包装上（v3 从包装读；生物 2026-12-25 起横置改体力，
            // 卡特征 [6] 读 IsExhausted，包装横置只对地牌有意义）
            Dictionary<Card, PooledCard> pooledOf = null;
            if (zone == Zone.ElementPool)
            {
                pooledOf = new Dictionary<Card, PooledCard>();
                var pooled = core.ElementPool.GetPooledCards(p);
                if (pooled != null)
                    foreach (var pc in pooled)
                        if (pc?.SourceCard != null) pooledOf[pc.SourceCard] = pc;
            }

            for (int i = 0; i < cap; i++)
            {
                int idx = i; // 区内时序（v27：墓地「新死优先」随墓地槽改义除外区溢出段删除）
                if (idx < 0 || idx >= cards.Count) continue; // 空槽保持全 0（valid=0）

                var c = cards[idx];
                // v10 展示豁免（RevealRules 信息轴）：对方手牌被展示（Exposed 指示物，换区清除）的卡
                // 对双方公开——全特征开图（玩家口径：UI 翻正面/网络快照同源下发）；未展示保持隐藏
                if (conceal && !RevealRules.IsExposed(c)) { WriteConcealedCard(baseSlot + i); continue; }

                float posX = -1f, posZ = -1f;
                bool tappedOverride = false;
                float adjOwn = 0f; // v20 团结观测 [153]：战场卡 6 邻己方**生物**数/6（非战场=0）
                if (zone == Zone.Battlefield && board != null && board.TryGetCell(c, out int x, out int z))
                {
                    posX = (float)x / BoardLayout.Width;
                    posZ = (float)z / BoardLayout.Height;
                    adjOwn = SummonPlacementRules.AdjacentOwnCreatures(board, x, z, c.GetController()) / 6f;
                }
                else if (zone == Zone.ElementPool && pooledOf != null)
                {
                    pooledOf.TryGetValue(c, out var pc);
                    tappedOverride = pc?.IsTapped ?? false;
                    var color = pc?.LockedColor ?? ManaType.Gray;
                    var (lx, lz) = BoardLayout.LandCellOfElement(playerIdx, color);
                    posX = (float)lx / BoardLayout.Width;
                    posZ = (float)lz / BoardLayout.Height;
                }

                WriteCard(layer, c, baseSlot + i, tappedOverride, posX, posZ, ZoneKindOf(zone), adjOwn);
            }
        }

        /// <summary>除外区写入（v27，2026-12-25 墓地整链移除）：区内时序 index0=最先放逐——
        /// 0..7 落主段 [70..77]（zoneKind 9），8..37 落溢出段 [36..65]（zoneKind 3，原墓地槽改义）；
        /// **同一张卡只占一槽**（主段优先），≥38 张截断不编码。posX/posZ=-1（不在棋盘）、无横置覆盖。
        /// 槽位映射单源 <see cref="ExileSlotOffset"/>（与 CardIndex/IndexOfCard 反查同享）。</summary>
        private void WriteExile(GameCore core, Player p, int baseSlot)
        {
            var cards = core.ZoneManager.GetCards(p, Zone.Exile);
            if (cards == null) return;
            var layer = core.LayerEngine;
            for (int i = 0; i < cards.Count; i++)
            {
                int off = ExileSlotOffset(i);
                if (off < 0) break; // 超出 38 张截断
                var c = cards[i];
                if (c == null) continue;
                WriteCard(layer, c, baseSlot + off, false, -1f, -1f, ExileZoneKindOf(i));
            }
        }

        // =====================================================

        /// <summary>己方牌库块 [DeckBase..]（v9 牌库双通道·己侧；v21 改「唯一卡 + 张数」分布编码）：
        /// 牌库完整卡表**无序集合**按内容哈希排序（SortDeckForEncoding 单源，位置无关——
        /// **不泄露洗牌顺序**）后分组（GroupDeckForEncoding 单源）：**每种唯一卡一槽**，写该组
        /// 代表卡全特征（身份/类型/参数三通路全吃；posX/posZ=-1、zoneKind=6），组内张数写
        /// 卡特征 [157] countInZone。30 槽=唯一卡**种类**上限——总张数不再影响可见性（绿 60 张
        /// 4 种=4 槽完整表达；v20 及以前每张物理卡一槽，30 槽截断后只剩 2 种）；剩余总张数照走 g[13]。
        /// 唯一卡 &gt;30 种：按排序键截断（只编码前 30 组），g[98] deckTruncated=1 标记不静默（v25 槽位 +2）。
        /// 对方牌库不进 cards_——走 g[50..57] 开局标签通道（真实玩家口径=开局展示的卡组标签）；
        /// 己方开局标签 v21 起在 g[88..95]、v25 起迁 g[90..97]（WriteGlobals）。</summary>
        private void WriteOwnDeck(GameCore core, Player seat)
        {
            var cards = core.ZoneManager.GetCards(seat, Zone.Deck);
            if (cards == null || cards.Count == 0) return;
            var groups = GroupDeckForEncoding(core, seat, cards, null, out _);
            int n = Math.Min(DeckSlots, groups.Count);
            for (int i = 0; i < n; i++)
                WriteCard(core.LayerEngine, groups[i].Rep, DeckBase + i, false, -1f, -1f, 6, 0f, groups[i].Count);
            Globals[DeckTruncatedSlot] = groups.Count > DeckSlots ? 1f : 0f;
        }

        /// <summary>牌库唯一卡组（v21）：Rep=组内排序首张（该组特征行由它写出）、Count=组内张数、
        /// Row=组特征行（合并判据，见 GroupDeckForEncoding）。</summary>
        private sealed class DeckGroup
        {
            public Card Rep;
            public int Count;
            public float[] Row;
        }

        /// <summary>己方牌库分组（v21 单源——WriteOwnDeck 写入与 TryDeckSlot 反查同享，保证「写进去的
        /// 槽」与「反查出的槽」逐组一致）：先按 SortDeckForEncoding 排序，再把**内容键
        ///（Structure→Composition 哈希）相同且编码特征行逐位相等**的卡合并为一组。
        /// 判据为何不是「只看内容键」：费用增减/指示物/赠予关键词等是逐卡实例态、在卡特征内公开
        ///（v9 起既有口径——「诅咒/祝福标记差异在卡特征内公开呈现」），只按内容键合并会把组内
        /// 副本的实例态差异吞成首张一份。收紧到「模型看到的一样」=特征行全同才合并，countInZone
        /// 即「呈现这一行的物理卡张数」。排序保证同内容键相邻，故合并只在同键段内查找
        ///（特征行相等必同内容键——[27][28] 由内容哈希派生——不会跨段漏并）。
        /// track 非 null 时 out trackGroup=它落入的组序（不在列表=-1）。
        /// 代价=整库逐卡算一遍特征行（≤牌库张数次 WriteCardRow；仅牌库块写入与牌库卡反查走这里）。</summary>
        private static List<DeckGroup> GroupDeckForEncoding(GameCore core, Player me, List<Card> cards,
            Card track, out int trackGroup)
        {
            var layer = core.LayerEngine;
            var groups = new List<DeckGroup>();
            var probe = new float[NCard]; // 逐卡特征行探针（每次先清零：下标类特征只写存在的槽）
            int runStart = 0;
            ulong runStructure = 0UL, runComposition = 0UL;
            bool hasRun = false;
            trackGroup = -1;
            foreach (var c in SortDeckForEncoding(cards))
            {
                if (c == null) continue;
                var data = c is CardWrapper w ? w.GetData() : null;
                ulong structure = data != null ? data.StructureContentHash : 0UL;
                ulong composition = data != null ? data.CompositionContentHash : 0UL;
                if (!hasRun || structure != runStructure || composition != runComposition)
                {
                    hasRun = true; // 新内容键段（排序保证同键相邻）——可合并组只在本段内
                    runStart = groups.Count;
                    runStructure = structure;
                    runComposition = composition;
                }
                Array.Clear(probe, 0, NCard);
                WriteCardRow(probe, 0, me, layer, c, false, -1f, -1f, 6, 0f, 1);
                int hit = -1;
                for (int i = runStart; i < groups.Count; i++)
                    if (RowEquals(groups[i].Row, probe)) { hit = i; break; }
                if (hit < 0)
                {
                    hit = groups.Count;
                    groups.Add(new DeckGroup { Rep = c, Row = (float[])probe.Clone() });
                }
                groups[hit].Count++;
                if (ReferenceEquals(c, track)) trackGroup = hit;
            }
            return groups;
        }

        /// <summary>两条卡特征行逐位相等（观测特征均为有限值，无 NaN）。</summary>
        private static bool RowEquals(float[] a, float[] b)
        {
            for (int i = 0; i < NCard; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>牌库顶虚拟手牌槽 [DeckTopSlot]（v10）：TopDeckAsHandAura 光环命中座次方且
        /// 牌库非空时编码 deck[0] 全特征（zoneKind=7）。**未命中恒空槽——绝不无件编码牌库顶
        ///（防泄露下一抽，验收硬断言）**。口径同源 BattleScreen.TopDeckVirtualCard（光环命中
        /// 己方+牌库非空；不可作地——LAE 只枚举出牌行；原「不计手牌上限/不可弃」随 2026-12-25
        /// 取消手牌上限失去意义）。</summary>
        private void WriteDeckTop(GameCore core, Player seat)
        {
            if (!RuleAuraSystem.ScopeHits(RuleAuraComponents.TopDeckAsHandAura, seat)) return;
            var deck = core.ZoneManager.GetCards(seat, Zone.Deck);
            if (deck == null || deck.Count == 0) return;
            WriteCard(core.LayerEngine, deck[0], DeckTopSlot, false, -1f, -1f, 7);
        }

        /// <summary>对方牌库被展示卡尾块 [OppDeckExposedBase..]（v10）：RevealRules.GetExposedCards
        /// 前 4 张全特征（zoneKind=8，区内序=玩家点卡组面板所见——面板即按此序列出，无额外位置泄露）。
        /// cap=4 截断护栏。己方牌库被展示卡不另设块：身份已在己方牌库多重集块内（无增量信息）。</summary>
        private void WriteOppDeckExposed(GameCore core, Player opp)
        {
            var exposed = RevealRules.GetExposedCards(core.ZoneManager, opp, Zone.Deck);
            int n = Math.Min(OppDeckExposedSlots, exposed.Count);
            for (int i = 0; i < n; i++)
                WriteCard(core.LayerEngine, exposed[i], OppDeckExposedBase + i, false, -1f, -1f, 8);
        }

        /// <summary>牌库编码序（单源）：StructureContentHash → CompositionContentHash → RuntimeId。
        /// 位置无关的确定性全序——编码槽序与区内序（洗牌序）解耦；WriteOwnDeck 写入与
        /// TryDeckSlot 反查同享此序。token/未装载卡哈希 0 排最前（确定即可，无语义）。
        /// v21：前两键=内容键，同键必相邻——分组合并只在同键段内进行；RuntimeId 只定段内次序
        ///（=组代表卡的选取），副本特征行全同时合并结果与段内次序无关。</summary>
        private static List<Card> SortDeckForEncoding(List<Card> cards)
        {
            var sorted = new List<Card>(cards);
            sorted.Sort(CompareDeckCards);
            return sorted;
        }

        private static int CompareDeckCards(Card a, Card b)
        {
            var da = a is CardWrapper wa ? wa.GetData() : null;
            var db = b is CardWrapper wb ? wb.GetData() : null;
            int cmp = (da != null ? da.StructureContentHash : 0UL)
                .CompareTo(db != null ? db.StructureContentHash : 0UL);
            if (cmp != 0) return cmp;
            cmp = (da != null ? da.CompositionContentHash : 0UL)
                .CompareTo(db != null ? db.CompositionContentHash : 0UL);
            if (cmp != 0) return cmp;
            return a.RuntimeId.CompareTo(b.RuntimeId);
        }

        /// <summary>区域 → zoneKind 下标值（[151]；显式映射不依 Zone 枚举序，防重排）。
        /// 己方牌库块=6 / 牌库顶=7 / 对方牌库被展示=8 由专用写入方法直传；
        /// 对方隐藏手牌=2 由 WriteConcealedCard 直传；除外区主段 9 / 溢出段 3（原墓地，v27 改义）
        /// 由 WriteExile 经 ExileZoneKindOf 直传；Zone.Graveyard 不再编码（3 不再由本口给出）。</summary>
        private static int ZoneKindOf(Zone zone)
        {
            switch (zone)
            {
                case Zone.Battlefield: return 0;
                case Zone.ElementPool: return 1;
                case Zone.Hand: return 2;
                case Zone.Activation: return 4;
                case Zone.FieldZone: return 5;
                case Zone.Exile: return 9; // v10；v27 起仅主段（WriteZone 不再收到 Exile，防御保留）
                default: return 0;
            }
        }

        /// <summary>牌库开局标签 8 维（v9 牌库双通道·对侧 g[50..57]；v21 起己方 g[88..95]、v25 起 g[90..97] 同函数同口径）：
        /// [0..3] 四色张数（灰/红/蓝/绿=ManaType 0..3 序；逐色多计 Cost[色]&gt;0——与
        /// CardSorter.HasCostColor 同口径，多色卡在构成色各计一次）、[4..6] 费用三档张数
        ///（档值=Clamp(Round(TotalCost),1,9)：0 费并入 1 档、&gt;9 并入 9+——与 DeckBuilder
        /// 费用曲线 BuildCostCurve 同口径；[4]=1-2 [5]=3-6 [6]=7-9）、[7] 卡组总数。
        /// 输入=GameCore.OriginalDeckOf（随卡组创建保留的入局卡表快照），故整局恒定——
        /// 不随抽牌/洗回变化（真实玩家口径=开局展示的标签，非剩余构成）。
        /// 原始计数不归一化（与 g[5..10] 手牌/战场计数同族）。null/空卡表返回全 0。</summary>
        public static float[] DeckTagsOf(IReadOnlyList<CardData> deck)
        {
            var tags = new float[8];
            if (deck == null) return tags;
            int total = 0;
            foreach (var d in deck)
            {
                if (d == null) continue;
                total++;
                var cost = d.Cost;
                if (cost != null)
                    for (int i = 0; i <= (int)ManaType.Green; i++)
                        if (cost[(ManaType)i] > 0f) tags[i]++;
                // 费用档=Clamp(Round(TotalCost),1,9)，Round 为 .5 取偶（Banker's）——
                // 与 DeckBuilder BuildCostCurve 的 Mathf.RoundToInt 逐值同款（正域手写，不引 UnityEngine）
                float v = d.TotalCost;
                int fl = (int)Math.Floor(v);
                float frac = v - fl;
                int rounded = frac > 0.5f ? fl + 1 : frac < 0.5f ? fl : (fl % 2 == 0 ? fl : fl + 1);
                int tier = Math.Max(1, Math.Min(9, rounded));
                if (tier <= 2) tags[4]++;
                else if (tier <= 6) tags[5]++;
                else tags[6]++;
            }
            tags[7] = total;
            return tags;
        }

        /// <summary>隐藏信息区（对方手牌）：只写存在性与归属，其余特征（含身份槽/位置）全 0 或 -1
        /// ——模型不开图（张数在 global_）。zoneKind=2（手牌，契约 §4 v9）。</summary>
        private void WriteConcealedCard(int slot)
        {
            int b = slot * NCard;
            Cards[b + 0] = 1f; // valid（这里有一张未知卡）
            Cards[b + 1] = 1f; // controller = 对方（该半区恒 opp）
            Cards[b + ZoneKindSlot] = 2f; // zoneKind=手牌
            Cards[b + PosXSlot] = -1f; // 未落格（手牌不在棋盘上）
            Cards[b + PosZSlot] = -1f;
            Cards[b + CountSlot] = 1f; // v21：一槽一卡（不变量 valid=1 ⇔ countInZone≥1）
        }

        /// <summary>写一张卡的全特征到观测槽（countInZone 缺省 1=一槽一卡；v21 己方牌库块由
        /// WriteOwnDeck 传组内张数）。实际写入在 WriteCardRow——静态、缓冲区无关，牌库分组
        ///（GroupDeckForEncoding）用同一函数复算特征行，写入与合并判据不会两套。</summary>
        private void WriteCard(LayerEngine layer, Card c, int slot, bool tappedOverride, float posX, float posZ,
            int zoneKind, float adjacencyOwn = 0f, int countInZone = 1)
        {
            if (c != null && slot >= 0 && slot < _slotCards.Length) _slotCards[slot] = c; // v23 动作预测回填用
            WriteCardRow(Cards, slot * NCard, _me, layer, c, tappedOverride, posX, posZ, zoneKind, adjacencyOwn,
                countInZone);
        }

        /// <summary>卡特征行写入（v21 自 WriteCard 抽出）：buf[b..b+NCard) = 卡 c 的全特征。
        /// **不清行**——调用方保证目标行已是零（新观测数组，或 GroupDeckForEncoding 的已清探针）；
        /// 下标类特征（原子哈希/类型/参数块）只写实际存在的槽。</summary>
        private static void WriteCardRow(float[] buf, int b, Player me, LayerEngine layer, Card c,
            bool tappedOverride, float posX, float posZ, int zoneKind, float adjacencyOwn, int countInZone)
        {
            int power = layer.CalculatePower(c);
            int life = layer.CalculateToughness(c);
            float cost = GameActions.GetCardCost(c).Total;

            buf[b + 0] = 1f; // valid
            buf[b + 1] = ReferenceEquals(c.GetController(), me) ? 0f : 1f; // controller
            buf[b + 2] = c is IHasSupertype s ? (int)s.Supertype : 0f;       // supertype
            buf[b + 3] = Clamp(power, -99f, 999f);                          // 结算力量
            buf[b + 4] = Clamp(life, -99f, 999f);                           // 结算防御/生命
            buf[b + 5] = Clamp(cost, 0f, 99f);                              // 声明费用和
            // [6] 力竭（v27，2026-12-25 横置改耗体）：生物体力余额归 0（IsExhausted：有上限且 ≤0）=1；
            // 地牌仍读 PooledCard 包装横置态（tappedOverride——资源机制不走体力）；非生物恒 0。
            buf[b + 6] = (c.IsExhausted() || tappedOverride) ? 1f : 0f;
            // [7] 可攻击粗判（v21：加攻资格闸——此前只看「未横置且力量>0」，守卫专用生物如火灵·守被误标
            // 为可攻击；口径同 CombatSystem.DeclareAttack 的 HasAttackAbility 资格闸）。
            // v27（2026-12-25 体力规则）：原「未横置」改读体力闸 CanSpendStamina(AttackStaminaCost)
            // = 行动许可（活/未冻结/未沉睡）∧ 体力 ≥ 普攻价（警戒 0——力竭仍可攻）；不含每回合宣攻次数/
            // 登场回合闸，仍是粗判（精确资格见 CombatSystem.CanDeclareAttack）。
            buf[b + 7] = (c.CanSpendStamina(CombatSystem.AttackStaminaCost(c)) && power > 0 && c.HasAttackAbility()) ? 1f : 0f;
            buf[b + 8] = KeywordRules.HasRushSickness(c) ? 1f : 0f;        // 召唤失调
            buf[b + 9] = c.GetCounterCount(CounterRules.ToxinCounter);   // 毒素层数
            buf[b + 10] = c.GetCounterCount(CounterRules.SilenceCounter) > 0 ? 1f : 0f;
            buf[b + 11] = c.GetCounterCount(CounterRules.CostUpCounter)
                          - (c.GetCounterCount(CounterRules.CostDownGrayCounter)   // 2026-10-31 P12 四色
                          + c.GetCounterCount(CounterRules.CostDownRedCounter)    // 费用降低指示物投放，逐色只减对应费
                          + c.GetCounterCount(CounterRules.CostDownBlueCounter)
                          + c.GetCounterCount(CounterRules.CostDownGreenCounter)); // 费用层净量（合计）
            buf[b + 12] = c.HasKeyword(KeywordRules.Taunt) ? 1f : 0f;
            buf[b + 13] = (c.GetCounterCount(CounterRules.StealthCounter) > 0 || c.HasKeyword(KeywordRules.Concealed)) ? 1f : 0f; // 潜行
            buf[b + 14] = c.HasKeyword(KeywordRules.LandTrait) ? 1f : 0f; // 地牌特性（v3：TapCreature 资格）
            // 内容身份（原子级拆散，CardIdentityService 与费用同管线推导），三通路：
            // 1) 精确哈希 [15..26] 原子 + [27] 结构 + [28] 组合——内容寻址查表，同单元跨卡共享行；
            // 2) 类型下标 [29..40]（参数无关，同 EffectType 共享行）；
            // 3) 参数块 [41..]（每原子 AtomParamDim 维浮点，线性投影读幅值）。
            var data = c is CardWrapper wrapper ? wrapper.GetData() : null;
            var atomHashes = data?.AtomContentHashes;
            for (int e = 0; e < AtomIdSlots && e < (atomHashes?.Length ?? 0); e++)
            {
                int idx = TideCardIndex.IndexOf(atomHashes[e]);
                // P-1 §0.4.4：写入值域断言（Release 零开销——Debug.Assert 按 DEBUG 条件编译剥除）
                System.Diagnostics.Debug.Assert(idx >= 0 && idx < TideCardIndex.Capacity, $"hash 下标越池 {idx}");
                buf[b + HashIdStart + e] = idx;
            }
            buf[b + StructureSlot] = TideCardIndex.IndexOf(data != null ? data.StructureContentHash : 0UL);
            buf[b + CompositionSlot] = TideCardIndex.IndexOf(data != null ? data.CompositionContentHash : 0UL);
            var typeIdx = data?.AtomTypeIndexes;
            for (int e = 0; e < AtomIdSlots && e < (typeIdx?.Length ?? 0); e++)
            {
                int t = typeIdx[e];
                System.Diagnostics.Debug.Assert(t >= 0 && t <= CardIdentityService.MaxTypeIndex, $"type 下标越池 {t}");
                buf[b + TypeIdStart + e] = t;
            }
            var atomParams = data?.AtomParams;
            int dim = CardIdentityService.AtomParamDim;
            int nParams = Math.Min(AtomIdSlots, (atomParams?.Length ?? 0) / dim);
            for (int e = 0; e < nParams; e++)
                for (int p = 0; p < dim; p++)
                    buf[b + ParamStart + e * dim + p] = atomParams[e * dim + p];
            buf[b + PosXSlot] = posX;
            buf[b + PosZSlot] = posZ;
            buf[b + ZoneKindSlot] = zoneKind; // v9 区域种类（契约 §4）
            // 死亡计数维（2026-12-26 开关清除）：恒写 0（旧：DeathTollCounter 原始层数，累计无上限、去 /9 归一化——
            // 指示物 state 口径；进战场冻结后保持读数，配原子 deathToll 哈希段可见增幅资格）
            buf[b + DeathTollSlot] = 0f; // 2026-12-26：死亡计数开关清除——该维恒 0（槽位保留，Observation 布局不漂移）
            // v20 团结观测 [153]：邻接己方生物数/6（战场卡由 WriteZoneCards 计入；其余区恒 0）
            buf[b + AdjacencySlot] = adjacencyOwn;
            // v20 引擎奖励摘要 [154..156]（EngineRewardOf 只读——不进身份哈希）：
            // 引擎分支卡「达标后给什么」首次可见（团结/倒计时/充盈通用）。
            CardIdentityService.EngineRewardOf(data, out int rwCount, out int rwType0, out float rwValue0);
            buf[b + EngineRewardCountSlot] = rwCount;
            buf[b + EngineRewardType0Slot] = rwType0;
            buf[b + EngineRewardValue0Slot] = rwValue0;
            // v21 同区张数 [157]：己方牌库块=该唯一卡组内张数（WriteOwnDeck 传入），其余区恒 1
            //（WriteConcealedCard 直写）；原始计数不归一化、钳 99（与费用 [5] 同族）。
            buf[b + CountSlot] = Clamp(countInZone, 0f, 99f);
        }

        /// <summary>v23 动作预测回填：legal 枚举完成后写每张已登记卡的 [158] unmetMask / [159] fixable。
        /// **写入范围（契约 §1）＝己方手牌（zoneKind=2）+ 己方战场（zoneKind=0）**；其余区
        ///（牌库块 6/除外主段 9 与溢出段 3〔原墓地〕/元素池 1/发动区 4/场地区 5 墓碑/牌库顶虚拟手牌 7）与对方卡一律写 0——
        /// 这些区没有「能不能打出」的语义，写 1/4 会污染 B/C 的标签与 Φ。
        /// 动作行归属用 legal.Actions 里出现的卡（目标合法性单源）。
        /// 必须在 BattleDecisionLoop.BuildStop 的 legal 枚举之后调用（obs 先建、legal 后枚举）。</summary>
        public void FillPlayability(GameCore core, Player me, LegalActionEnumerator legal)
        {
            var withRows = new HashSet<Card>();
            if (legal?.Actions != null)
                foreach (var a in legal.Actions)
                    if (a.Card != null) withRows.Add(a.Card);

            for (int slot = 0; slot < _slotCards.Length; slot++)
            {
                var c = _slotCards[slot];
                if (c == null) continue;
                int b = slot * NCard;
                int zoneKind = (int)Cards[b + ZoneKindSlot];
                bool inScope = zoneKind == 0 || zoneKind == 2; // 战场 / 手牌（契约 §1 写入范围）
                if (!inScope || me == null || !ReferenceEquals(c.GetController(), me))
                {
                    Cards[b + UnmetMaskSlot] = 0f;
                    Cards[b + FixableSlot] = 0f;
                    continue;
                }
                var (mask, fixable) = CardPlayability.Evaluate(core, me, c, withRows.Contains(c));
                Cards[b + UnmetMaskSlot] = mask;
                Cards[b + FixableSlot] = fixable ? 1f : 0f;
            }
        }
    }
}
