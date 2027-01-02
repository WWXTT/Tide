using System;
using System.Collections.Generic;
using System.Linq;
using CardCore.Attribute;

namespace CardCore
{
    /// <summary>
    /// 目标区域（目标域重做 P0，2026-11-05 定案·docs/目标域契约.md）：22 token（2026-12-26 D7 复活原子
    /// 恢复墓地三 token：己方/对方/双方墓地）＝自己 + 3侧"角色" + 3侧×6区 + 3侧墓地。
    /// 2026-12-03 场地概念移除：场地三 token 已删。**无发动区**
    ///（E1-1/S3b：反制=响应绑定栈顶，不走目标域）。角色是**区域**（Player 实体），
    /// 不是类别；枚举不参与序列化；只许尾部追加、永不重排。
    /// 墓地 = 阵亡档案容器（死亡档案见 <see cref="Attribute.DeathArchive"/>；取件仍然走 Zone.Graveyard，
    /// 只有持原格的阵亡生物可被复活——由 Revivable 过滤器按原格是否为空收窄）。
    /// </summary>
    public enum TargetRegion
    {
        /// <summary>自己=源卡（特殊：不看类别——selector 无类别段）</summary>
        Self = 0,
        OwnBattlefield = 1,   // 己方战场
        EnemyBattlefield = 2, // 对方战场
        BothBattlefield = 3,  // 双方战场
        OwnHand = 4,           // 己方手牌
        EnemyHand = 5,         // 对方手牌
        BothHand = 6,          // 双方手牌
        OwnDeck = 7,           // 己方牌库
        EnemyDeck = 8,         // 对方牌库
        BothDeck = 9,          // 双方牌库
        // 己方/对方/双方墓地三 token 已于 2026-12-25 定稿版随墓地区移除删除（本枚举不序列化，后续位前移）
        OwnExile = 10,         // 己方除外区
        EnemyExile = 11,       // 对方除外区
        BothExile = 12,        // 双方除外区
        OwnElementPool = 13,   // 己方元素池
        EnemyElementPool = 14, // 对方元素池
        BothElementPool = 15,  // 双方元素池
        /// <summary>己方角色（Player 实体——区域 selector，不得带类别）</summary>
        OwnCharacter = 19,
        /// <summary>对方角色</summary>
        EnemyCharacter = 20,
        /// <summary>双方角色</summary>
        BothCharacter = 21,
        // 22..24 场地区域已随 2026-12-03 场地概念移除（不再有场地卡/场地区域词元）。
        // 2026-12-26 D7：墓地区域三 token 以新枚举位追加（旧 10..12 的墓地历史位已随 12-25 删除，不回收旧号）。
        /// <summary>己方阵亡档案（Zone.Graveyard——2026-12-26 D7 复活原子目标域）</summary>
        OwnGraveyard = 22,
        /// <summary>对方阵亡档案（Zone.Graveyard）</summary>
        EnemyGraveyard = 23,
        /// <summary>双方阵亡档案（Zone.Graveyard）</summary>
        BothGraveyard = 24,
    }

    /// <summary>区域侧别（角色/区域的分解维；四人局扩展位=Opposing 的席位解析，非新增侧别）。</summary>
    public enum RegionSide
    {
        Own = 0,
        Opposing = 1,
        Both = 2,
    }

    /// <summary>区域槽位类型：Zone=None 的消歧单源（自己/角色两义；场地已随 2026-12-03 移除）。</summary>
    public enum RegionSlot
    {
        Self = 0,      // 自己=源卡（特殊 selector）
        Zone = 1,      // 功能区取件（Zone+Side 消费）
        Character = 2, // 角色=Player 实体（无类别段）
    }

    /// <summary>
    /// TargetRegion 静态规则：中文 token 解析/格式化、Zone+Side 分解（候选取件与表列单源）。
    /// token=「侧别+区域基名」复合词；角色三 token Zone=None（取件特判 Player 实体）。
    /// </summary>
    public static class TargetRegionRules
    {
        private sealed class Row
        {
            public readonly TargetRegion Region;
            public readonly string Zh;
            public readonly Zone Zone;
            public readonly RegionSide Side;
            public readonly RegionSlot Slot;
            public Row(TargetRegion region, string zh, Zone zone, RegionSide side, RegionSlot slot = RegionSlot.Zone)
            { Region = region; Zh = zh; Zone = zone; Side = side; Slot = slot; }
        }

        // ---- 唯一真相表（22 token = 自己 + 3侧角色 + 3侧×6区 + 3侧墓地（2026-12-26 D7 复活原子）；无发动区；
        //      2026-12-03 场地概念移除：场地三 token 已删）----
        private static readonly Row[] Rows =
        {
            new Row(TargetRegion.Self,             "自己",       Zone.None,         RegionSide.Own,     RegionSlot.Self), // 特殊：源卡，Zone/Side 不消费
            new Row(TargetRegion.OwnBattlefield,   "己方战场",   Zone.Battlefield,  RegionSide.Own),
            new Row(TargetRegion.EnemyBattlefield, "对方战场",   Zone.Battlefield,  RegionSide.Opposing),
            new Row(TargetRegion.BothBattlefield,  "双方战场",   Zone.Battlefield,  RegionSide.Both),
            new Row(TargetRegion.OwnHand,          "己方手牌",   Zone.Hand,         RegionSide.Own),
            new Row(TargetRegion.EnemyHand,        "对方手牌",   Zone.Hand,         RegionSide.Opposing),
            new Row(TargetRegion.BothHand,         "双方手牌",   Zone.Hand,         RegionSide.Both),
            new Row(TargetRegion.OwnDeck,          "己方牌库",   Zone.Deck,         RegionSide.Own),
            new Row(TargetRegion.EnemyDeck,        "对方牌库",   Zone.Deck,         RegionSide.Opposing),
            new Row(TargetRegion.BothDeck,         "双方牌库",   Zone.Deck,         RegionSide.Both),
            new Row(TargetRegion.OwnExile,         "己方除外区", Zone.Exile,        RegionSide.Own),
            new Row(TargetRegion.EnemyExile,       "对方除外区", Zone.Exile,        RegionSide.Opposing),
            new Row(TargetRegion.BothExile,        "双方除外区", Zone.Exile,        RegionSide.Both),
            new Row(TargetRegion.OwnElementPool,   "己方元素池", Zone.ElementPool,  RegionSide.Own),
            new Row(TargetRegion.EnemyElementPool, "对方元素池", Zone.ElementPool,  RegionSide.Opposing),
            new Row(TargetRegion.BothElementPool,  "双方元素池", Zone.ElementPool,  RegionSide.Both),
            new Row(TargetRegion.OwnCharacter,     "己方角色",   Zone.None,         RegionSide.Own,     RegionSlot.Character), // 角色=区域（Player 实体）
            new Row(TargetRegion.EnemyCharacter,   "对方角色",   Zone.None,         RegionSide.Opposing, RegionSlot.Character),
            new Row(TargetRegion.BothCharacter,    "双方角色",   Zone.None,         RegionSide.Both,    RegionSlot.Character),
            // 2026-12-26 D7：墓地区域 token 恢复（取件=Zone.Graveyard 阵亡档案；复活原子域=己方墓地:生物）
            new Row(TargetRegion.OwnGraveyard,     "己方墓地",   Zone.Graveyard,    RegionSide.Own),
            new Row(TargetRegion.EnemyGraveyard,   "对方墓地",   Zone.Graveyard,    RegionSide.Opposing),
            new Row(TargetRegion.BothGraveyard,    "双方墓地",   Zone.Graveyard,    RegionSide.Both),
        };

        private static readonly Dictionary<string, Row> ByZh = new Dictionary<string, Row>(StringComparer.Ordinal);
        private static readonly Dictionary<TargetRegion, Row> ByRegion = new Dictionary<TargetRegion, Row>();

        static TargetRegionRules()
        {
            foreach (var row in Rows)
            {
                ByZh[row.Zh] = row;
                ByRegion[row.Region] = row;
            }
        }

        /// <summary>token 数（词表规模——验证器断言口）。</summary>
        public static int Count => Rows.Length;

        /// <summary>中文 token 解析（trim 后精确匹配；空/未知返回 false，调用方告警不猜）。</summary>
        public static bool TryParse(string token, out TargetRegion region)
        {
            region = default(TargetRegion);
            var t = token?.Trim();
            if (string.IsNullOrEmpty(t)) return false;
            if (!ByZh.TryGetValue(t, out var row)) return false;
            region = row.Region;
            return true;
        }

        /// <summary>token 中文文本（越界枚举值回退枚举名）。与 TryParse 互逆。</summary>
        public static string ZhNameOf(TargetRegion region)
            => ByRegion.TryGetValue(region, out var row) ? row.Zh : region.ToString();

        /// <summary>是否角色区域（selector 取件=Player 实体；不得带类别）。按 RegionSlot 判
        ///（Zone=None 两义：自己/角色——不再靠 Zone 推断）。</summary>
        public static bool IsCharacter(TargetRegion region)
            => ByRegion.TryGetValue(region, out var row) && row.Slot == RegionSlot.Character;

        /// <summary>区域 → 槽位类型（R1 消歧单源：Zone=None 的判断一律改读本口）。</summary>
        public static RegionSlot SlotOf(TargetRegion region)
            => ByRegion.TryGetValue(region, out var row) ? row.Slot : RegionSlot.Zone;

        /// <summary>区域 → 功能区（Self/角色 = None——不走区取件）。</summary>
        public static Zone ZoneOf(TargetRegion region)
            => ByRegion.TryGetValue(region, out var row) ? row.Zone : Zone.None;

        /// <summary>区域 → 侧别（Self 的返回值不消费）。</summary>
        public static RegionSide SideOf(TargetRegion region)
            => ByRegion.TryGetValue(region, out var row) ? row.Side : RegionSide.Own;

        /// <summary>CSV 解析（表行区域并集/验证器共用）：trim 逐 token TryParse，空段与坏 token
        /// 静默跳过、成功去重。</summary>
        public static List<TargetRegion> ParseCsv(string csv)
        {
            var result = new List<TargetRegion>();
            if (string.IsNullOrEmpty(csv)) return result;
            foreach (var token in csv.Split(','))
            {
                var t = token.Trim();
                if (t.Length == 0) continue;
                if (TryParse(t, out var r) && !result.Contains(r)) result.Add(r);
            }
            return result;
        }

        /// <summary>区域集规范文本（CSV 中文——报告用）。</summary>
        public static string ZhCsv(IEnumerable<TargetRegion> regions)
            => string.Join(",", (regions ?? new List<TargetRegion>()).Select(ZhNameOf));
    }

    /// <summary>
    /// 目标类别（目标域重做 P0）：4 token——卡=区域内全选（不按卡型滤）；**场地不是类别**
    ///（场地特殊化 2026-11-18：场地卡不命中任何类别位——含 Card 全选位，只经场地区域词元到达）；
    /// **无地牌类别**（地牌=元素池区域内的卡）；**无角色类别**（角色是区域 selector）。
    /// Flags：多类别并集；Card 位=该 selector 不按卡型过滤。
    /// </summary>
    [Flags]
    public enum TargetCategory : int
    {
        None = 0,
        Creature = 1 << 0,     // 生物（Supertype==Creature——含池内生物型地牌，按卡型判）
        Enchantment = 1 << 1,  // 结界（Supertype==Enchantment，不含已移除的场地卡）
        Spell = 1 << 2,        // 法术（Supertype==Spell）
        Card = 1 << 3,         // 卡=区域内全选（该位出现即不按卡型滤——仍不命中场地）
        All = Creature | Enchantment | Spell | Card,
    }

    /// <summary>TargetCategory 静态规则：中文 token ↔ Flags（4 token；表 Domain selector 类别段 CSV）。
    /// 2026-12-25 定稿版卡型更名：结界→**建筑**、法术→**奇迹**（枚举成员 Enchantment/Spell 不改——卡数据
    /// `"supertype":"Spell"`、`Type:Spell` 条件键已冻结；只改显示名）。**旧词仍可解析**（结界/法术→同类别，
    /// 存量卡数据「己方战场:结界」域串零迁移）；输出一律用新词。</summary>
    public static class TargetCategoryRules
    {
        private static readonly (TargetCategory Cat, string Zh)[] Rows =
        {
            (TargetCategory.Card,       "卡"),
            (TargetCategory.Creature,   "生物"),
            (TargetCategory.Enchantment,"建筑"),
            (TargetCategory.Spell,      "奇迹"),
        };

        /// <summary>旧词别名（2026-12-25 更名前的中文 token）：解析兼容、不进输出词表。</summary>
        private static readonly (TargetCategory Cat, string Zh)[] LegacyRows =
        {
            (TargetCategory.Enchantment, "结界"),
            (TargetCategory.Spell,       "法术"),
        };

        /// <summary>token 解析（trim 精确匹配；未知 false）。</summary>
        public static bool TryParse(string token, out TargetCategory category)
        {
            category = TargetCategory.None;
            var t = token?.Trim();
            if (string.IsNullOrEmpty(t)) return false;
            foreach (var row in Rows)
                if (row.Zh == t) { category = row.Cat; return true; }
            foreach (var row in LegacyRows)
                if (row.Zh == t) { category = row.Cat; return true; }
            return false;
        }

        /// <summary>CSV 解析 → Flags 并集（坏 token 静默跳过——调用方点名告警）。</summary>
        public static TargetCategory ParseCsv(string csv)
        {
            var cats = TargetCategory.None;
            if (string.IsNullOrEmpty(csv)) return cats;
            foreach (var token in csv.Split(','))
                if (TryParse(token, out var c)) cats |= c;
            return cats;
        }

        /// <summary>Flags 规范文本（按词表序展开 CSV；None="（缺类别）"——卡区域 selector 必带类别，此值即非法态）。</summary>
        public static string ZhOf(TargetCategory categories)
        {
            var parts = Rows.Where(r => categories.HasFlag(r.Cat)).Select(r => r.Zh).ToList();
            return parts.Count == 0 ? "（缺类别）" : string.Join(",", parts);
        }
    }

    /// <summary>
    /// 实体 → 卡型判定单源（目标域重做 P0）：只判卡型（生物/结界/法术）——
    /// 地牌双籍与角色位已随类别轴收敛删除（池内生物型地牌按卡型=生物可被 ":生物" 选中；
    /// 角色经区域 selector 取件，不经类别）。非三型卡=None（仅 ":卡" 可选）。
    /// </summary>
    public static class EntityCategoryRules
    {
        /// <summary>实体卡型（Player/非 Card=None——角色不经类别路径）。</summary>
        public static TargetCategory Of(Entity entity)
            => entity is Card card ? SupertypeCategoryOf(card) : TargetCategory.None;

        /// <summary>卡型（Supertype→Flags；正式三型之外=None，仅「卡」类别可选）。</summary>
        public static TargetCategory SupertypeCategoryOf(Card card)
        {
            if (!(card is IHasSupertype t)) return TargetCategory.None;
            switch (t.Supertype)
            {
                case Cardtype.Creature: return TargetCategory.Creature;
                case Cardtype.Enchantment: return TargetCategory.Enchantment;
                case Cardtype.Spell: return TargetCategory.Spell;
                default: return TargetCategory.None;
            }
        }

        /// <summary>类别命中（Card 位=全选；None 类别集恒 false）。</summary>
        public static bool Matches(Entity entity, TargetCategory categories)
        {
            if ((categories & TargetCategory.Card) != 0) return true;
            return (Of(entity) & categories) != 0;
        }

    }

    /// <summary>单个目标选择器：区域 + 类别并集（契约：selector := region (":" category ("," category)*)?）。
    /// 自己/角色 selector 恒 Card（无类别段——取件不看卡型）；卡区域 selector 必须带类别。</summary>
    public sealed class TargetSelector
    {
        public TargetRegion Region;
        public TargetCategory Categories = TargetCategory.Card;

        /// <summary>单个 selector 的规范域串（组合器 dd-domain 逐 chip 展示与 TargetAxis.Zh 同源）：
        /// 自己/角色无类别段；卡区域带类别（如「对方战场:生物」）。</summary>
        public string Zh => TargetRegionRules.ZhNameOf(Region)
            + (Region == TargetRegion.Self || TargetRegionRules.IsCharacter(Region)
                ? "" : ":" + TargetCategoryRules.ZhOf(Categories));
    }

    /// <summary>目标域声明值（目标域重做 P0）：selector 列表 + 残余属性过滤。</summary>
    public sealed class TargetAxis
    {
        /// <summary>selector 列表（";" 分隔；自己/区域 selector 可并存，各自独立取件）。</summary>
        public readonly List<TargetSelector> Selectors = new List<TargetSelector>();

        /// <summary>残余属性过滤（TargetFilter 中未被类别吸收的 token 原样保留——契约只留属性 token）。</summary>
        public string Filter = "";

        public string Zh => string.Join("；", Selectors.Select(s => s.Zh));
    }

    /// <summary>
    /// 域语法规则（目标域重做 P0·契约 docs/目标域契约.md）：
    /// domain := selector (";" selector)*；selector := region (":" category ("," category)*)?。
    /// 硬规则全拒（不猜不回落）：角色 selector 不得带类别；卡区域必须带类别；禁裸 X方；禁发动区；
    /// 声明新 Domain 的行 TargetFilter 禁类别性 token（NoRole/NotRole/Player/Living/Field——FilterConflicts）。
    /// 旧 EffectDomain 词表 token（无 ":"/";" 形态）天然解析失败=无轴（kinds 回落已随 2026-11-30
    /// kinds 退场删除——迁移未完成由全表守卫报红）。
    /// </summary>
    public static class TargetAxisRules
    {
        /// <summary>类别性 filter token（新 Domain 行禁用——类别语义由 Domain 承载，双写即冲突）。</summary>
        private static readonly string[] CategoryFilterTokens = { "NoRole", "NotRole", "Player", "Living", "Field" };

        /// <summary>域串解析（新语法，**纯语法判定**——撞形不特判）。合法返回 selector 列表轴；
        /// 任何规则违反返回 false（axis=null）。旧 EffectDomain 词表的"X方角色"三 token 与新语法
        /// selector 撞形——按语法判即合法（候选语义与旧 Player 域等价，走新路径无行为差）；
        /// 其余旧 token（多 token CSV/裸区域）天然违反"卡区域必须带类别"被拒→调用方回落 legacy。
        /// 分号兼容全角"；"。</summary>
        public static bool TryParseDomain(string domain, out TargetAxis axis)
        {
            axis = null;
            if (string.IsNullOrEmpty(domain)) return false;
            var result = new TargetAxis();
            foreach (var rawSelector in domain.Split(';', '；'))
            {
                var text = rawSelector.Trim();
                if (text.Length == 0) return false; // 空段（";;" / 首尾分号）非法

                // ":" 分段（region : categories）——最多一个冒号
                var parts = text.Split(':');
                if (parts.Length > 2) return false;
                if (!TargetRegionRules.TryParse(parts[0], out var region)) return false; // 裸 X方/坏 token/发动区全在此拒
                if (TargetRegionRules.ZoneOf(region) == Zone.Activation) return false;  // 双保险（词表已无此区）

                var selector = new TargetSelector { Region = region };
                if (parts.Length == 2)
                {
                    // 带类别段：自己/角色 selector 不得带类别（契约规则 1）。
                    if (region == TargetRegion.Self || TargetRegionRules.IsCharacter(region)) return false;
                    var cats = TargetCategory.None;
                    foreach (var rawCat in parts[1].Split(','))
                    {
                        if (!TargetCategoryRules.TryParse(rawCat, out var c)) return false; // 坏类别 token
                        cats |= c;
                    }
                    if (cats == TargetCategory.None) return false; // ":,," 形态
                    selector.Categories = cats;
                }
                else
                {
                    // 无类别段：卡区域 selector 必须带类别（契约规则 2）——自己/角色例外。
                    if (region != TargetRegion.Self && !TargetRegionRules.IsCharacter(region)) return false;
                    selector.Categories = TargetCategory.Card;
                }
                result.Selectors.Add(selector);
            }
            if (result.Selectors.Count == 0) return false;
            axis = result;
            return true;
        }

        /// <summary>行级冲突检查（契约规则 5）：声明了新语法 Domain 的行，TargetFilter 含类别性 token = 冲突。
        /// （filter 串本身不区分新旧——只在新 Domain 行上判禁。）</summary>
        public static bool FilterConflicts(string filter)
        {
            if (string.IsNullOrEmpty(filter)) return false;
            foreach (var raw in filter.Split(','))
            {
                var t = raw.Trim();
                foreach (var banned in CategoryFilterTokens)
                    if (t == banned) return true;
            }
            return false;
        }


        /// <summary>双侧区域 → 己方单侧区域（同区；非双侧原样返回）。</summary>
        private static TargetRegion OwnOf(TargetRegion region)
        {
            foreach (var r in Enum.GetValues(typeof(TargetRegion)).Cast<TargetRegion>())
                if (TargetRegionRules.ZoneOf(r) == TargetRegionRules.ZoneOf(region)
                    && TargetRegionRules.SideOf(r) == RegionSide.Own)
                    return r;
            return region;
        }

        /// <summary>双侧区域 → 对方单侧区域（同区；非双侧原样返回）。</summary>
        private static TargetRegion EnemyOf(TargetRegion region)
        {
            foreach (var r in Enum.GetValues(typeof(TargetRegion)).Cast<TargetRegion>())
                if (TargetRegionRules.ZoneOf(r) == TargetRegionRules.ZoneOf(region)
                    && TargetRegionRules.SideOf(r) == RegionSide.Opposing)
                    return r;
            return region;
        }

        /// <summary>极性收窄（2026-11-06 用户定案：非场地效果一律按极性定作用侧——行域「双方」
        /// 只是双极性的并集声明，只有场地（仪典/范围光环，不经本产轴路径）可同时作用于双方）：
        /// p&lt;0（有害）→ 对方侧 / p&gt;0（有益）→ 己方侧。仅改写 **Both 侧别** selector——
        /// 区域经 OwnOf/EnemyOf、角色直接 OwnCharacter/EnemyCharacter（角色 Zone=None，
        /// OwnOf 会误命中 Self）；单侧/自己 selector 原样（行已显式声明侧别）。
        /// 带极性判定阈值统一为 p != 0（2026-11-30 域解析单一化——旧 ±0.5 死区删除，表数据恒
        /// -1/0/1 行为不变）；本口对**所有**受体轴无条件执行（极性单侧不变量：显式 kinds 只能
        /// 收窄、不得恢复双方——调用纪律=解析单源 EffectDomainResolver，勿再各自判「kinds 显式
        /// 则跳过」）。p=0 或轴空原样返回；收窄结果恒非空（Both selector 必有单侧对应 token）。</summary>
        public static TargetAxis NarrowByPolarity(TargetAxis axis, float polarity)
        {
            if (axis == null) return axis;
            float p = polarity < 0f ? -1f : polarity > 0f ? 1f : 0f;
            if (p == 0f) return axis;
            var result = new TargetAxis { Filter = axis.Filter };
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                if (TargetRegionRules.SideOf(s.Region) != RegionSide.Both || s.Region == TargetRegion.Self)
                { result.Selectors.Add(s); continue; } // 自己/单侧原样
                result.Selectors.Add(new TargetSelector
                {
                    Region = TargetRegionRules.IsCharacter(s.Region)
                        ? (p > 0 ? TargetRegion.OwnCharacter : TargetRegion.EnemyCharacter)
                        : (p > 0 ? OwnOf(s.Region) : EnemyOf(s.Region)),
                    Categories = s.Categories,
                });
            }
            return result;
        }

        /// <summary>费用增减指示物八行（2026-11-07 定案）：域=双方手牌整池，极性解析后取单侧手牌；
        /// 该侧手牌下允许「x 张 / 全部」目标（全域=单域全取）。</summary>
        public static bool IsCostIndicator(AtomicEffectType type)
            => type == AtomicEffectType.AddCostUpGray
            || type == AtomicEffectType.AddCostUpRed
            || type == AtomicEffectType.AddCostUpBlue
            || type == AtomicEffectType.AddCostUpGreen
            || type == AtomicEffectType.AddCostDownGray
            || type == AtomicEffectType.AddCostDownRed
            || type == AtomicEffectType.AddCostDownBlue
            || type == AtomicEffectType.AddCostDownGreen;

        /// <summary>全取开放区域（2026-11-29 用户定案）：战场/手牌/除外区/元素池（墓地 2026-12-26 D7
        /// 恢复为档案容器，不开放「全取」——复活目标恒为单目标由行模板/数量档锁定）——
        /// 这些区域初始可为 0、对局推进才慢慢积累（如「回收除外区全部」、蓝预组「冻结全部地牌」）；
        /// 牌库是完整牌库、整库全取超模（2026-12-02 起牌库 selector **阻断**全取——含牌库的域请拆原子）；
        /// 角色/场地每侧至多 1 个，2026-12-02 起纳入全取（「全取=全部列出的 Domain」）。
        /// 消费方：AllowsAllTarget（唯一开放面判定）。</summary>
        public static bool IsAllTargetZone(Zone zone)
            => zone == Zone.Battlefield || zone == Zone.Hand
               || zone == Zone.Exile || zone == Zone.ElementPool;

        /// <summary>全域（count=0）合法域（2026-12-02 用户定案：**全取=全部列出的 Domain**，
        /// 推翻 2026-11-29「全取单域化」）：解析轴原样保留全部 selector，执行期逐 selector 全取——
        /// 不再钉到第一个域、不再剔除角色/场地实体。
        /// 开放面：①至少一个面积 selector（战场/手牌/除外区/元素池）——纯角色/场地/墓地/Self 无
        /// 面积目标，仍收 1；②**不得含牌库 selector**——整库全取超模且隐藏区不可逐张指定，
        /// 含牌库的混合域请拆原子（牌库 selector 直接判否，不再「不阻断但执行剔除」）。
        /// 角色/场地/Self selector 不阻断且参与全取；未知区域保守拒绝。
        /// 例：双方战场:生物 + 双方战场:结界 + 双方角色 → 可全取（三域全取，角色也命中）；
        /// 双方牌库:卡 → 不可全取；双方除外区:卡 / 双方元素池:卡 → 可全取。</summary>
        public static bool AllowsAllTarget(TargetAxis axis)
        {
            if (axis == null || axis.Selectors.Count == 0) return false;
            bool anyArea = false;
            foreach (var s in axis.Selectors)
            {
                if (s == null) return false;
                if (s.Region == TargetRegion.Self) continue;              // 自己：不阻断，按声明参与
                if (TargetRegionRules.IsCharacter(s.Region)) continue;    // 角色：不阻断，纳入全取（2026-12-02）
                var zone = TargetRegionRules.ZoneOf(s.Region);
                if (zone == Zone.Deck) return false;                      // 牌库：阻断全取（拆原子）
                if (!IsAllTargetZone(zone)) return false;                 // 未知区域：保守禁全取
                anyArea = true;
            }
            return anyArea;
        }

        /// <summary>行域收窄变体枚举（2026-11-06 旧 dd-domain 选项源；2026-11-07 极性单选定案后
        /// 合成器改逐 selector 直接收窄，2026-12-02 起 dd-domain 为只读 chip 展示，本方法
        /// **当前无调用**——保留避免动公共面，勿再用于组合器：它产 己方/对方/双方 三变体，
        /// 正是已退役的旧口径。</summary>
        public static List<string> SideVariantsOf(TargetAxis axis, int maxVariants = 12)
        {
            var result = new List<string>();
            if (axis == null) return result;
            foreach (var s in axis.Selectors)
            {
                if (s == null) continue;
                if (s.Region == TargetRegion.Self || TargetRegionRules.IsCharacter(s.Region))
                {
                    AddVariant(TargetRegionRules.ZhNameOf(s.Region));
                    continue;
                }
                // 侧别变体：双方区域 → 己方/对方/双方（双方=原值）；单侧区域原样
                var side = TargetRegionRules.SideOf(s.Region);
                var regions = side == RegionSide.Both
                    ? new[] { OwnOf(s.Region), EnemyOf(s.Region), s.Region }
                    : new[] { s.Region };
                // 类别变体：多值 → 拆单类别 + 原组合；单值原样
                var cats = SplitCategoryFlags(s.Categories).ToList();
                var catVariants = cats.Count > 1
                    ? cats.Select(TargetCategoryRules.ZhOf)
                        .Concat(new[] { TargetCategoryRules.ZhOf(s.Categories) }).ToList()
                    : new List<string> { TargetCategoryRules.ZhOf(s.Categories) };
                foreach (var region in regions)
                    foreach (var cat in catVariants)
                        AddVariant(TargetRegionRules.ZhNameOf(region) + ":" + cat);
            }
            return result;

            void AddVariant(string domain)
            {
                if (result.Count >= maxVariants || result.Contains(domain)) return;
                if (TryParseDomain(domain, out _)) result.Add(domain);
            }
        }

        /// <summary>类别 Flags → 词表序单值枚举（SideVariantsOf 拆类别用）。</summary>
        private static IEnumerable<TargetCategory> SplitCategoryFlags(TargetCategory categories)
        {
            if ((categories & TargetCategory.Card) != 0) yield return TargetCategory.Card;
            if ((categories & TargetCategory.Creature) != 0) yield return TargetCategory.Creature;
            if ((categories & TargetCategory.Enchantment) != 0) yield return TargetCategory.Enchantment;
            if ((categories & TargetCategory.Spell) != 0) yield return TargetCategory.Spell;
        }
    }

    /// <summary>
    /// 目标域候选解析（目标域重做 P0）：逐 selector 取件——自己=源卡（须在场存活）、
    /// 角色=Player 实体（按侧别）、卡区域=区卡（战场滤死亡——与 CreaturesOf/NonLivingOf 同口径）
    /// → 类别过滤（Card 位=全选）→ 突袭紊乱剔角色 → 属性过滤（TargetResolver.ParseFilters 同链）。
    /// 消费口：EffectHandlerRegistry.ResolveCandidates(axis)——axis=null 回落旧 kinds/Domain 口径。
    /// </summary>
    public static class TargetAxisResolver
    {
        /// <summary>真实消费计数（运行时证据口）：GetCandidates 每次被调用 ++。</summary>
        public static int LiveResolutions;

        /// <summary>域轴 → 候选实体集。</summary>
        public static List<Entity> GetCandidates(TargetAxis axis, EffectExecutionContext context)
        {
            LiveResolutions++;
            var result = new List<Entity>();
            if (axis == null || context == null || context.Controller == null || context.ZoneManager == null)
                return result;

            foreach (var selector in axis.Selectors)
            {
                if (selector == null) continue;
                if (selector.Region == TargetRegion.Self)
                {
                    if (context.Source != null && context.Source.IsAlive && context.Source is Card self)
                        result.Add(self);
                    continue;
                }
                if (TargetRegionRules.IsCharacter(selector.Region))
                {
                    result.AddRange(SidesOf(selector.Region, context.Controller).Where(p => p != null));
                    continue;
                }
                var zone = TargetRegionRules.ZoneOf(selector.Region);
                // 施放中的卡不得成为任何手牌域目标（含自己的代价）——单口同口径：
                // TargetFilterSystem.GetZoneCards（旧 kinds 路径）同款剔除（IsPendingCast 单口）。
                // 语义：施放中的卡在规则上已不在手牌（相当于已上链），不可被任何手牌域目标指到
                //——否则「弃牌代价可以弃掉自己」＝零代价发动。
                // 空引用防御：训练/无头无 GameCore 实例时放行（不剔除）。
                var pendingCastStack = zone == Zone.Hand ? GameCore.Instance?.StackEngine : null;
                foreach (var side in SidesOf(selector.Region, context.Controller))
                {
                    if (side == null) continue;
                    foreach (var card in context.ZoneManager.GetCards(side, zone))
                    {
                        // 战场标死未离场的卡照常入候选（2026-11-05 用户定案，与旧 kinds 路径
                        // TargetFilterSystem.CreaturesOf 同口径：救回机制——治疗解标死——需要
                        // 死亡窗口内的卡仍可被选中；出手可行性归速度门，不归候选域）。
                        if (pendingCastStack != null && pendingCastStack.IsPendingCast(card)) continue;
                        result.Add(card);
                    }
                }
            }
            result = result.Distinct().ToList();
            // 仅过滤战场实体，手牌、牌库等无格区域保持其自身合法域。
            result.RemoveAll(e => !Attribute.StaminaRules.InEffectRange(context, e));

            // 类别过滤（契约 §1：类别只作用于卡区域 selector 的取件）——角色实体不经类别；
            // 源卡仅当 axis **含 Self selector** 时豁免（Self=源卡不看类别——无 Self selector 的域
            // 不得把源卡放行，否则「己方战场:结界」会漏进源生物）。
            if (axis.Selectors.Any(s => s.Region != TargetRegion.Self
                                        && !TargetRegionRules.IsCharacter(s.Region)
                                        && (s.Categories & TargetCategory.Card) == 0))
            {
                bool selfInAxis = axis.Selectors.Any(s => s.Region == TargetRegion.Self);
                result.RemoveAll(e =>
                {
                    if (e is Player) return false;                                  // 角色不经类别
                    if (selfInAxis && ReferenceEquals(e, context.Source)) return false; // 仅 Self 域豁免源卡
                    return !axis.Selectors.Any(s =>
                        s.Region != TargetRegion.Self && !TargetRegionRules.IsCharacter(s.Region)
                        && EntityCategoryRules.Matches(e, s.Categories));
                });
            }

            // 突袭紊乱：不可指角色（旧 GetCandidates 域层末端同口径）
            if (CardCore.Attribute.KeywordRules.HasRushSickness(context.Source))
                result.RemoveAll(e => e is Player);

            // 属性过滤（残余 Filter——旧路径同链同序）
            var resolver = new TargetResolver(context.ZoneManager);
            var filters = resolver.ParseFilters(axis.Filter);
            if (filters.Count > 0)
                result = resolver.ApplyFilters(result, filters, context);
            return result;
        }

        /// <summary>区域 → 座位集（侧别展开；Both=己方+全部对立座位；角色区域同式取 Player）。</summary>
        public static IEnumerable<Player> SidesOf(TargetRegion region, Player controller)
        {
            var side = TargetRegionRules.SideOf(region);
            if (side == RegionSide.Own || side == RegionSide.Both) yield return controller;
            if (side == RegionSide.Opposing || side == RegionSide.Both)
                foreach (var opp in OpponentsOf(controller)) yield return opp;
        }

        /// <summary>对立座位解析（**四人局扩展缝**：当前双人局=唯一对手）。</summary>
        private static IEnumerable<Player> OpponentsOf(Player controller)
        {
            var opp = controller?.Opponent;
            if (opp != null) yield return opp;
        }
    }
}
