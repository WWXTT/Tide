using System;
using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;

namespace GameBoard
{
    /// <summary>建筑的局部光环按相邻格，全局光环按阵营。换格、入场和离场后重建受益集合。</summary>
    public static class LinkAuraSystem
    {
        // —— 组合根注入的占用查询（核心不绑棋盘：静态委托扩展点）——
        public static Func<Card, (int x, int z)?> TryGetCellOf { get; private set; }
        public static Func<int, int, Card> CardAt { get; private set; }
        public static Func<Card, int> OwnerIndexOf { get; private set; }
        /// <summary>每次换场或移动刷新局部六邻格与全局阵营投递。</summary>
        public static Func<Player, int> PlayerIndexOf { get; private set; }

        /// <summary>是否已注入棋盘（未注入 = 无光环，所有查询 O(1) 早退）</summary>
        public static bool Enabled => TryGetCellOf != null && CardAt != null && OwnerIndexOf != null && PlayerIndexOf != null;

        private static int _version; // 失效版本号（事件驱动 +1；缓存按版本号判脏）
        private static readonly Dictionary<Entity, CachedBonus> _cache = new Dictionary<Entity, CachedBonus>();
        private static readonly List<IDisposable> _subs = new List<IDisposable>();

        private sealed class CachedBonus
        {
            public int Version;
            public int Power;
            public int Life;
            // 关键词的有无与覆盖来源数量独立记录。
            public readonly List<string> Keywords = new List<string>();
        }


        /// <summary>
        /// 组合根接线（幂等）：注入占用三委托 + 订阅失效事件（占用/离场/无效增减均触发失效）。
        /// </summary>
        public static void Attach(BoardState board)
        {
            if (board == null || Enabled) return;

            (int x, int z)? CellOf(Card c)
            {
                return board.TryGetCell(c, out int x, out int z) ? (x, z) : default;
            }
            TryGetCellOf = CellOf;
            CardAt = board.CardAt;
            OwnerIndexOf = card =>
            {
                var controller = card?.GetController();
                return controller == null ? -1 : board.PlayerIndex(controller);
            };
            PlayerIndexOf = board.PlayerIndex;

            Hook<CardPutToBattlefieldEvent>();
            Hook<CardLeaveBattlefieldEvent>();
            Hook<CardZoneChangeEvent>();
            // Enter/Leave Activation 已随 S3b 删发动区退役——施放中卡不入区，光环缓存无需响应
            Hook<CardActivationFailedEvent>();
            Hook<TokenCreatedEvent>();
            Hook<CounterChangedEvent>(); // 无效指示物增减 = 光环压制状态变化

            InvalidateCache();
        }

        /// <summary>组合根拆线（对齐 AdjacentResolver 归零惯例）：委托清空 + 退订 + 缓存清空。</summary>
        public static void Detach()
        {
            TryGetCellOf = null;
            CardAt = null;
            OwnerIndexOf = null;
            PlayerIndexOf = null;
            foreach (var sub in _subs) sub.Dispose();
            _subs.Clear();
            _cache.Clear();
        }

        // ======================================== 查询 API（受益者单视角） ========================================
        // 属性三口（GetPowerBonus/GetLifeBonus/GetMaxLifeBonus）钉死 Card 签名——属性光环只对生物生效
        //（2026-10-07 定案：角色攻击力走 HeroAttackCounter 弹药原子，不走光环；生命光环同理不到角色）。
        // 关键词三口 Entity 签名——**2026-11-05 定案：关键词=生物专属，角色投递入口已注释下线**
        //（原 2026-10-07 角色格投递通道——部分关键词不适合角色，无工期逐条筛选，整链休眠保留）。

        /// <summary>攻击力光环加成（含减益，可为负；仅生物）</summary>
        public static int GetPowerBonus(Card card) => BonusOf(card)?.Power ?? 0;

        /// <summary>生命光环加成（上限与有效生命同加；可为负；仅生物）</summary>
        public static int GetLifeBonus(Card card) => BonusOf(card)?.Life ?? 0;

        /// <summary>最大生命光环加成（与 GetLifeBonus 同值——生命光环上限当前同加；仅生物）</summary>
        public static int GetMaxLifeBonus(Card card) => BonusOf(card)?.Life ?? 0;

        /// <summary>光环覆盖期间拥有该关键词。角色不接收生物关键词。</summary>
        public static bool HasAuraKeyword(Entity entity, string keyword)
        {
            var bonus = BonusOf(entity);
            return bonus != null && bonus.Keywords.Contains(keyword);
        }

        /// <summary>统计覆盖该单位的关键词光环来源。</summary>
        public static int GetAuraKeywordCount(Entity entity, string keyword)
        {
            var bonus = BonusOf(entity);
            if (bonus == null) return 0;
            int n = 0;
            foreach (var kw in bonus.Keywords)
                if (kw == keyword) n++;
            return n;
        }

        /// <summary>按受益者查询当前生效的局部及全局光环。</summary>
        public static List<(Card source, LinkAuraData aura)> GetApplicableAuras(Card beneficiary)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            if (beneficiary == null || !Enabled) return result;
            var bCell = TryGetCellOf(beneficiary);
            if (!bCell.HasValue) return result;
            result.AddRange(EnumerateApplicable(beneficiary, bCell.Value, keywordsOnly: false));
            return result;
        }

        /// <summary>只列出授予自动效果的光环，受益者实时取得效果，离开覆盖范围即失去。</summary>
        public static List<(Card source, LinkAuraData aura)> GetGrantedEffectAuras(Card beneficiary)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            if (beneficiary == null || !Enabled) return result;
            var bCell = TryGetCellOf(beneficiary);
            if (!bCell.HasValue) return result;
            foreach (var (source, aura) in EnumerateApplicable(beneficiary, bCell.Value, keywordsOnly: false))
                if (aura != null && !string.IsNullOrEmpty(aura.effectRef))
                    result.Add((source, aura));
            return result;
        }

        /// <summary>场上是否存在携带 effectRef 条目的光环源（触发引擎逐事件枚举的早退口；
        /// 只扫源卡条目声明不做几何/受益者判定，源不在场/已死不算）。</summary>
        public static bool AnyEffectGrantSources()
        {
            if (!Enabled) return false;
            var core = GameCore.Instance;
            var zoneManager = core?.ZoneManager;
            if (zoneManager == null) return false;
            foreach (var player in new[] { core.Player1, core.Player2 })
            {
                if (player == null) continue;
                var fieldZone = zoneManager.GetCards(player, Zone.FieldZone);
                for (int i = 0; i < fieldZone.Count; i++)
                    if (HasEffectRef(fieldZone[i])) return true;
                var battlefield = zoneManager.GetCards(player, Zone.Battlefield);
                for (int i = 0; i < battlefield.Count; i++)
                    if (HasEffectRef(battlefield[i])) return true;
            }
            return false;
        }

        private static bool HasEffectRef(Card source)
        {
            if (source == null || !source.IsAlive) return false;
            var auras = (source as CardWrapper)?.GetData()?.LinkAuras;
            if (auras == null) return false;
            foreach (var a in auras)
                if (a != null && !string.IsNullOrEmpty(a.effectRef)) return true;
            return false;
        }

        /// <summary>角色不接受生物关键词，保留悬停查询接口。</summary>
        public static List<(Card source, LinkAuraData aura)> GetApplicableAuras(Player role)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            return result;
        }

        // 值求和口 GetAuraKeywordSum 已删（2026-10-08 坚韧指示物化）：唯一消费者是
        // KeywordRules.ApplyPreventionLayers 的坚韧光环份额——坚韧改挂 ToughnessCounter 指示物，
        // 不再经关键词光环投递（表行 a8f7f476 MountKinds=指示物，CanMountAsAura 位 1 硬拒）。

        // 守护光环源查询（GetGuardianAuraSources）已随 2026-10-08 配对制改版退役——
        // 守护退出连接光环族（表行 MountKinds 位 7 拉黑），改写走 GuardianRules（KeywordRules.ApplyDamage）。

        /// <summary>方向档命中·生物（2026-10-07）：beneficiary 一侧是否在 source 光环方向内
        ///（1=己方：源控制者一侧；2=双方；3=对方：源控制者的对手一侧）。</summary>
        private static bool ScopeHit(Card source, Card beneficiary, int scope)
        {
            if (scope < 1 || scope > 3) return false;
            var sc = source.GetController();
            var bc = beneficiary.GetController();
            if (sc == null || bc == null) return false;
            if (scope == 2) return true;
            return scope == 1 ? ReferenceEquals(sc, bc) : !ReferenceEquals(sc, bc);
        }

        /// <summary>方向档命中·角色（2026-10-08 含角色定案；**2026-11-05 角色通道下线——休眠保留**）：
        /// 作用面档条目声明 role 时按侧别投递（1=源控制者本人的角色/2=双方角色/3=对手角色）。</summary>
        private static bool ScopeHitRole(Card source, Player role, int scope)
        {
            if (scope < 1 || scope > 3) return false;
            var sc = source.GetController();
            if (sc == null || role == null) return false;
            if (scope == 2) return true;
            return scope == 1 ? ReferenceEquals(sc, role) : ReferenceEquals(sc.Opponent, role);
        }


        /// <summary>
        /// 手动失效（事件已自动覆盖常规路径；直改区域列表/手动 Resync 的测试场景调用）。
        /// 生命加成回落的受益者：兜底裁剪溢出治疗（原始生命不保留超出**原始上限**的部分——上限与当前
        /// 带同一个加成，「有效当前 ≤ 有效上限」恒等于「原始当前 ≤ 原始上限」，裁剪线与加成无关）并泵一次
        /// SBA（负加成可把有效生命压到 0——ZeroToughnessChecker 经层引擎基值含光环，会收尸）。
        /// </summary>
        public static void InvalidateCache()
        {
            // 生命回落兜底只对生物受益者有意义（角色路径 Life 恒 0——属性光环不投递角色）
            var before = new List<(Card card, int lifeBonus)>(_cache.Count);
            foreach (var kv in _cache)
                if (kv.Key is Card c) before.Add((c, kv.Value.Life));

            _version++;
            _cache.Clear();
            CardCore.Effects.ChargeSystem.ValidatePending(GameCore.Instance);
            if (before.Count == 0) return;
            bool anyLifeDrop = false;
            foreach (var (card, oldLifeBonus) in before)
            {
                if (card == null || !card.IsAlive) continue;
                int now = GetLifeBonus(card); // 重算（新鲜值）
                if (now >= oldLifeBonus) continue;
                anyLifeDrop = true;
                // 断链回落：溢出治疗部分不保留（原始当前 ≤ 原始上限）。
                // 2026-12-13 修复：旧写法按「原始上限 + 加成」裁原始生命——加成为负时多裁一次（已在场且被
                // 读过的满血受益者带 −2 读 0/0、再受 1 点伤害即死，光环离场后生命也回不来）。治疗口本就把
                // 原始生命钳在原始上限，这里只做兜底；负加成把有效生命压到 0 的死亡由下方 SBA 收尸，
                // 不靠把原始生命裁到 0。
                int rawCap = card._maxLife > 0 ? card._maxLife : card._life; // 未初始化兜底同 GetMaxLife
                if (card._life > rawCap) card._life = rawCap;
            }
            if (anyLifeDrop)
                GameCore.Instance?.SBAEngine?.CheckAndExecute();
        }

        // ======================================== 内部：live-query 计算 ========================================

        private static CachedBonus BonusOf(Entity beneficiary)
        {
            if (beneficiary == null || !Enabled) return null;
            if (_cache.TryGetValue(beneficiary, out var cached) && cached.Version == _version)
                return cached;

            var bonus = new CachedBonus { Version = _version };
            if (beneficiary is Card card)
            {
                var bCell = TryGetCellOf(card);
                if (bCell.HasValue)
                    AccumulateSources(beneficiary, bCell.Value, bonus, keywordsOnly: false);
            }
            // —— 2026-11-05 关键词生物专属定案：角色通道注释下线（原 2026-10-07 定案——受益格=本方
            //    角色格 BoardLayout.CharacterCell、只收关键词条目；部分关键词不适合角色，无工期逐条筛选）。
            //    Player 入参落入空缓存（HasAuraKeyword/GetAuraKeywordCount 对角色恒 false/0）；
            //    恢复=解开本块并与 GetApplicableAuras(Player) 体同步——
            // else if (beneficiary is Player role)
            // {
            //     int idx = PlayerIndexOf(role);
            //     if (idx >= 0)
            //         AccumulateSources(role, BoardLayout.CharacterCell(idx), bonus, keywordsOnly: true);
            // }

            _cache[beneficiary] = bonus; // 负缓存也入表（无光环卡读一次后 O(1)）
            return bonus;
        }

        private static void AccumulateSources(Entity beneficiary, (int x, int z) bCell, CachedBonus bonus, bool keywordsOnly)
        {
            foreach (var (_, aura) in EnumerateApplicable(beneficiary, bCell, keywordsOnly))
                Accumulate(bonus, aura, keywordsOnly);
        }

        /// <summary>按受益者和来源所属阵营过滤。局部范围检查真实距离一，全局按范围码。</summary>
        private static IEnumerable<(Card source, LinkAuraData aura)> EnumerateApplicable(
            Entity beneficiary, (int x, int z) bCell, bool keywordsOnly)
        {
            var core = GameCore.Instance;
            var zoneManager = core?.ZoneManager;
            if (zoneManager == null) yield break;
            foreach (var player in new[] { core.Player1, core.Player2 })
            {
                if (player == null) continue;

                // 历史场地区只有全局作用域。
                var fieldZone = zoneManager.GetCards(player, Zone.FieldZone);
                for (int i = 0; i < fieldZone.Count; i++)
                {
                    var source = fieldZone[i];
                    if (source == null || !source.IsAlive || ReferenceEquals(source, beneficiary)) continue;
                    // 2026-11-09 失效只压载体：载体被失效（Nullify）→ 整条光环断供
                    if (source.GetCounterCount(CounterRules.NullifyCounter) > 0) continue;
                    var dataF = (source as CardWrapper)?.GetData();
                    if (dataF?.LinkAuras == null || dataF.LinkAuras.Count == 0) continue;
                    foreach (var aura in dataF.LinkAuras)
                    {
                        if (aura == null || aura.scope <= 0) continue;
                        if (keywordsOnly)
                        {
                            if (beneficiary is Player pr && ScopeHitRole(source, pr, aura.scope))
                                yield return (source, aura);
                        }
                        else if (beneficiary is Card bCardF && ScopeHit(source, bCardF, aura.scope))
                            yield return (source, aura);
                    }
                }

                var battlefield = zoneManager.GetCards(player, Zone.Battlefield);
                for (int i = 0; i < battlefield.Count; i++)
                {
                    var source = battlefield[i];
                    if (source == null || !source.IsAlive || ReferenceEquals(source, beneficiary)) continue;
                    // 2026-11-09 失效只压载体：载体被失效（Nullify）→ 整条光环断供
                    if (source.GetCounterCount(CounterRules.NullifyCounter) > 0) continue;

                    var data = (source as CardWrapper)?.GetData();
                    if (data?.LinkAuras == null || data.LinkAuras.Count == 0) continue;
                if (data.Supertype != Cardtype.Enchantment) continue;
                    foreach (var aura in data.LinkAuras)
                    {
                        if (aura == null) continue;
                        if (aura.scope > 0)
                        {
                            if (keywordsOnly)
                            {
                                if (beneficiary is Player pr && ScopeHitRole(source, pr, aura.scope))
                                    yield return (source, aura);
                            }
                            else if (beneficiary is Card bCard && ScopeHit(source, bCard, aura.scope))
                                yield return (source, aura);
                            continue;
                        }
                    // 局部光环按真实邻接。增益及授予限友方，负属性仅影响敌方。
                    if (aura.scope != 0 || !(beneficiary is Card recipient)
                        || !StaminaRules.AreAdjacent(source, recipient)) continue;
                    bool ally = source.GetController() == recipient.GetController();
                    if (ally == (aura.value < 0)) continue;
                    yield return (source, aura);
                    }
                }
            }
        }

        private static void Accumulate(CachedBonus bonus, LinkAuraData aura, bool keywordsOnly)
        {
            if (aura == null) return;
            if (!string.IsNullOrEmpty(aura.stat))
            {
                if (keywordsOnly) return; // 属性光环只对生物生效（2026-10-07 定案：角色攻击力走弹药原子）
                if (aura.stat.Equals("Power", StringComparison.OrdinalIgnoreCase)) bonus.Power += aura.value;
                else if (aura.stat.Equals("Life", StringComparison.OrdinalIgnoreCase)) bonus.Life += aura.value;
                else if (aura.stat.Equals("Both", StringComparison.OrdinalIgnoreCase))
                {
                    // 属性光环（2026-10-07 深夜六类）：攻生同值修正——「属性增加/减少」源行天然 ±1/±1
                    bonus.Power += aura.value;
                    bonus.Life += aura.value;
                }
            }
            else if (!string.IsNullOrEmpty(aura.keyword))
            {
                // 同名关键词按来源累计覆盖数量。
                bonus.Keywords.Add(aura.keyword);
            }
        }

        private static void Hook<T>() where T : class, IGameEvent
        {
            Action<T> handler = _ => InvalidateCache();
            EventManager.Instance.Subscribe(handler);
            _subs.Add(new Subscription<T>(handler));
        }

        /// <summary>延迟 Unsubscribe 的小包装（对齐 BoardState.Subscription 惯例）</summary>
        private sealed class Subscription<T> : IDisposable where T : class, IGameEvent
        {
            private readonly Action<T> _handler;
            public Subscription(Action<T> handler) => _handler = handler;
            public void Dispose() => EventManager.Instance.Unsubscribe(_handler);
        }
    }
}
