using System;
using System.Collections.Generic;
using CardCore;
using CardCore.Attribute;

namespace GameBoard
{
    /// <summary>
    /// 连接光环运行时（三轨制定案 2026-09-09）——live-query 直查 + 版本号脏缓存。
    ///
    /// 语义：带箭头生物 → 箭头指向的那一格的**当前占据者**享受其卡面 LinkAuras 声明
    /// （单向指向，无「相互连接/共享」概念；箭头不指向自己）。方向随玩家视角镜像：
    /// 布局归属 1（上半场）的箭头绝对方向取 Opposite（BoardMath.MapArrow/Opposite）。
    ///
    /// 失效口径（live-query 天然成立，无物化状态可失联）：
    /// - 来源须持续在场：离场/未落格自然无贡献（断链即失效）；
    /// - 失效只压载体（2026-11-09 用户定案，取代 2026-10-31「光环域整体退出压制」）：**光环载体
    ///   本身被失效（原缄默，id 仍 Nullify）时整条光环断供**——受益者随之失去该光环赋予的
    ///   属性/关键词/效果；清掉载体失效层即恢复。沉睡不压载体（分工：沉睡拦主动、失效拦自动）。
    /// - 受益者不可被干扰：光环不物化、不入 _keywords/_counters——净化/沉默/失效打在受益者
    ///   身上都不能影响光环（读数经 EntityEffectExtensions.GetPower/GetLife/HasKeyword 并入）。
    ///   唯一例外：绝缘体受益者整卡跳过「效果授予」条目（GetGrantedEffectAuras）。
    ///
    /// 接线（CombatSystem.AdjacentResolver 同惯例）：组合根 Attach(BoardState) 注入占用查询
    /// 并订阅失效事件；未注入（纯核心测试/headless 无棋盘）时 Enabled=false，全部查询 O(1) 早退=无光环。
    /// 计价按单回合指示物档（来源须持续在场的折价，见 CardCostService.ComputeLinkAuraBuckets）。
    ///
    /// 角色通道（2026-10-07 角色参战定案；2026-10-08 作用面含角色档）：**仅关键词**条目可投递角色
    /// ——箭头落格=本方角色格（BoardLayout.CharacterCell）时投递该角色；条目级作用面（scope 己/双/对方）
    /// 在条目声明 role 时同样投递对应侧角色。属性（攻/血）条目与未声明 role 的作用面条目钉死生物专用。
    /// 角色攻击力不走光环（HeroAttackCounter 弹药原子，见 CounterRules——角色攻击力增加原子表内
    /// 无连接位，不可作光环）。
    /// **2026-11-05 用户定案：关键词=生物专属，角色通道整体下线**——部分关键词效果并不适合角色，
    /// 逐条筛选的工期暂无；投递入口（BonusOf Player 分支/GetApplicableAuras(Player)）注释保留，
    /// 内部管线（ScopeHitRole/EnumerateApplicable 角色臂）休眠待将来筛出角色适配关键词后整链恢复。
    /// 「不可作为连接光环」位拉黑机制（守护/再生/绝缘体等）不受本次影响，照常生效。
    /// </summary>
    public static class LinkAuraSystem
    {
        // —— 组合根注入的占用查询（核心不绑棋盘：静态委托扩展点）——
        public static Func<Card, (int x, int z)?> TryGetCellOf { get; private set; }
        public static Func<int, int, Card> CardAt { get; private set; }
        public static Func<Card, int> OwnerIndexOf { get; private set; }
        /// <summary>玩家序号查询（2026-10-07 角色光环通道）：角色格=BoardLayout.CharacterCell(idx)，
        /// 关键词光环箭头指向角色格时投递给该角色。</summary>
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
            // 关键词值求和表 KeywordSums 已删（2026-10-08 坚韧指示物化）：唯一消费者是坚韧光环减伤，
            // 坚韧退出关键词/光环族后无值语义关键词条目——只剩 Boolean（HasAuraKeyword）与计数
            //（GetAuraKeywordCount，按箭头叠加）两种读数
            public readonly List<string> Keywords = new List<string>();
        }

        private static readonly HexDirection[] ArrowBits =
        {
            HexDirection.Up, HexDirection.UpperRight, HexDirection.LowerRight,
            HexDirection.Down, HexDirection.LowerLeft, HexDirection.UpperLeft,
        };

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

        /// <summary>光环关键词（Boolean 语义：光环期间视为持有，不参与 GetKeywordCount 重复叠加计数）。
        /// Entity 签名（2026-10-07）：角色经箭头指向角色格的关键词光环同样命中——
        /// **2026-11-05 角色通道下线：Player 入参恒 false**（BonusOf Player 分支已注释）。
        /// 2026-12-03 场地概念移除：不再有场地卡短路（关键词投递按普通生物/建筑口径）。</summary>
        public static bool HasAuraKeyword(Entity entity, string keyword)
        {
            var bonus = BonusOf(entity);
            return bonus != null && bonus.Keywords.Contains(keyword);
        }

        /// <summary>光环关键词覆盖数（2026-09-13 按箭头叠加定案）：N 条箭头（×每源声明条数）
        /// 覆盖同一单位 → N。纯计数读数（值求和口 GetAuraKeywordSum 已随 2026-10-08 坚韧指示物化删除
        /// ——值语义关键词已不存在）；Boolean 走 HasAuraKeyword。</summary>
        public static int GetAuraKeywordCount(Entity entity, string keyword)
        {
            var bonus = BonusOf(entity);
            if (bonus == null) return 0;
            int n = 0;
            foreach (var kw in bonus.Keywords)
                if (kw == keyword) n++;
            return n;
        }

        /// <summary>受益者（生物）当前命中的连接光环清单（悬停展示查询口，2026-10-15）：逐源逐条目
        ///（source, aura），与加成计算同判定链（EnumerateApplicable 单源）；只读、不入缓存。
        /// 空表=无光环影响；stat/keyword 双空条目由展示侧过滤。</summary>
        public static List<(Card source, LinkAuraData aura)> GetApplicableAuras(Card beneficiary)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            if (beneficiary == null || !Enabled) return result;
            var bCell = TryGetCellOf(beneficiary);
            if (!bCell.HasValue) return result;
            result.AddRange(EnumerateApplicable(beneficiary, bCell.Value, keywordsOnly: false));
            return result;
        }

        /// <summary>受益者当前命中的「效果授予」光环条目（2026-11-05 效果光环）：与 GetApplicableAuras
        /// 同判定链（EnumerateApplicable 单源），滤 effectRef 非空条目；**绝缘体受益者整卡跳过**
        ///（2026-11-05 拍板：失效/沉睡照发、仅绝缘体特判——绝缘体=不受施加的效果影响，效果授予视为施加；
        /// stat/keyword 条目不受此判，行为不变）。触发引擎事件命中时实时枚举（live-query：不物化注册，
        /// 断链/离场自动失效），悬停展示侧共用同一读数。</summary>
        public static List<(Card source, LinkAuraData aura)> GetGrantedEffectAuras(Card beneficiary)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            if (beneficiary == null || !Enabled) return result;
            if (beneficiary.HasKeyword(KeywordRules.Insulator)) return result;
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

        /// <summary>受益者（角色）当前命中的连接光环清单（2026-10-17 角色状态展示补齐）：与
        /// BonusOf 的 Player 通道同判定链（受益格=本方角色格、keywordsOnly），并滤掉 stat 条目
        /// ——属性光环钉死生物专用（Accumulate 同口径），角色只收关键词条目，展示侧不误导。
        /// **2026-11-05 角色通道下线（关键词=生物专属定案）：体已注释恒空表**——签名保留
        /// （BattleHoverInfoProvider 角色悬停展示零改动跟随），恢复=解开下方注释块。</summary>
        public static List<(Card source, LinkAuraData aura)> GetApplicableAuras(Player role)
        {
            var result = new List<(Card source, LinkAuraData aura)>();
            // —— 2026-11-05 关键词生物专属定案：角色投递通道注释下线（部分关键词不适合角色，
            //    无工期逐条筛选；管线休眠保留，恢复时解开本块并与 BonusOf Player 分支同步）——
            // if (role == null || !Enabled) return result;
            // int idx = PlayerIndexOf(role);
            // if (idx < 0) return result;
            // foreach (var (source, aura) in EnumerateApplicable(role, BoardLayout.CharacterCell(idx), keywordsOnly: true))
            //     if (aura != null && string.IsNullOrEmpty(aura.stat))
            //         result.Add((source, aura));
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

        /// <summary>source 卡面箭头几何是否命中 beneficiary（keywordsOnly=false：占据者同一=认格不认主；
        /// true：坐标即身份——角色格永无卡占据者，落格即命中本方角色格）。</summary>
        private static bool ArrowsGeoHit(Card source, (int x, int z) bCell, Entity beneficiary, bool keywordsOnly)
        {
            var data0 = (source as CardWrapper)?.GetData();
            var arrows = data0?.ArrowDirections ?? HexDirection.None;
            if (arrows == HexDirection.None) return false;
            var sCell = TryGetCellOf(source);
            if (!sCell.HasValue) return false;
            int owner = OwnerIndexOf(source);
            if (owner < 0) return false;

            foreach (var bit in ArrowBits)
            {
                if ((arrows & bit) == 0) continue;
                var abs = BoardMath.MapArrow(bit);
                if (owner == 1) abs = BoardMath.Opposite(abs);
                var (nx, nz) = BoardMath.Neighbor(sCell.Value.x, sCell.Value.z, abs);
                if (!BoardMath.InBounds(nx, nz)) continue;
                if (keywordsOnly
                    ? (nx == bCell.x && nz == bCell.z)
                    : ReferenceEquals(CardAt(nx, nz), beneficiary))
                    return true;
            }
            return false;
        }

        /// <summary>相邻箭头空间约束（2026-12-25 定稿版·建筑相邻箭头）：source 卡面箭头指向的**相邻格占据者**
        /// 是否包含 beneficiary（认格不认主，可跨中线）。消费口：TargetAxis.GetCandidates——
        /// 战场建筑（Enchantment）作为效果来源且声明了箭头时，其自动效果候选只保留箭头指向格的单位；
        /// 未声明箭头的建筑不受此约束（旧口径）；范围光环仪典（规则改写）不经候选域、保持全场。</summary>
        public static bool IsInArrowReach(Card source, Entity beneficiary)
        {
            if (!Enabled || source == null || beneficiary == null) return true;
            var bCell = beneficiary is Card bc ? TryGetCellOf(bc) : PlayerIndexOf(beneficiary as Player) is int pi && pi >= 0 ? BoardLayout.CharacterCell(pi) : ((int x, int z)?)null;
            if (!bCell.HasValue) return false;
            return ArrowsGeoHit(source, bCell.Value, beneficiary, false);
        }

        /// <summary>source 是否为「声明了箭头的战场建筑」——TargetAxis 候选域相邻箭头约束的启用条件。</summary>
        public static bool BuildingArrowConstraintApplies(Entity source)
            => source is Card c && c.GetZone() == Zone.Battlefield
               && CounterRules.UsesDurabilityEconomy(c);
            // 2026-12-26 三改（核对建议）：普通建筑（自动效果/连接光环）**无论是否声明箭头**都受相邻箭头限制——
            // 未声明箭头的建筑自动效果候选为空（旧「无箭头=不受约束、全场生效」口径作废）；范围光环仪典（规则改写）不经候选域、保持全场。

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

        /// <summary>受益者视角逐条枚举命中的光环条目（加成计算 AccumulateSources 与展示查询
        /// GetApplicableAuras 共用的单源判定链：源在场存活/非自身/条目作用面或箭头几何命中）。</summary>
        private static IEnumerable<(Card source, LinkAuraData aura)> EnumerateApplicable(
            Entity beneficiary, (int x, int z) bCell, bool keywordsOnly)
        {
            var core = GameCore.Instance;
            var zoneManager = core?.ZoneManager;
            if (zoneManager == null) yield break;
            foreach (var player in new[] { core.Player1, core.Player2 })
            {
                if (player == null) continue;

                // 范围光环源（2026-10-30 属性降低入范围光环）：FieldZone 的技能卡只投放
                // 条目级作用面（scope>0）条目——技能卡无格无箭头，箭头档不适用；
                // 双方各一份互不排斥、与战场光环源同链累加（双方可叠加）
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
                    // 2026-11-09 失效只压载体：来源被失效已在循环头 continue 断供（旧「光环域整体退出压制」已废）

                    // 条目级作用面（2026-10-08 actuating-range 定案）：scope==0 随卡面箭头几何（生物=占据者同一/
                    // 角色=落格即本方角色格）；作用面档（1=己方/2=双方/3=对方）按侧别命中。旧卡级方向档已由
                    // AggregateEffectAuras 迁移盖戳到条目，此处不再读 data.AuraScope。
                    // 角色通道（2026-10-09 裁定）：关键词光环**一律可作用角色**——不能用光环表达的行
                    //（守护/再生/绝缘体等）已由表「不可作为连接光环」位拉黑，通道不再设防；逐条目 role 声明
                    // 与 NoRole 硬闸（RoleChannelBlocked）整体退役；属性条目恒仅生物（2026-10-07 定案不变）。
                    // **2026-11-05 修订：上行"一律可作用角色"已被关键词生物专属定案推翻——角色投递入口
                    //（BonusOf Player 分支）已注释，下方 Player 臂成为休眠管线（无调用方到达）；位拉黑机制保留。**
                    var arrows = data.ArrowDirections;
                    bool geoComputed = false, geoHit = false; // 惰性：存在箭头档条目才算几何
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
                        if (arrows == HexDirection.None) continue;
                        if (!geoComputed) { geoHit = ArrowsGeoHit(source, bCell, beneficiary, keywordsOnly); geoComputed = true; }
                        if (geoHit)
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
                // 2026-09-13 按箭头叠加定案：关键词不去重——每条命中箭头×每条声明各计一次
                //（Boolean 查询 HasAuraKeyword 用 Contains；计数查询 GetAuraKeywordCount；
                // 值求和口已随 2026-10-08 坚韧指示物化删除——aura.value 对关键词条目不再有读数方）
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
