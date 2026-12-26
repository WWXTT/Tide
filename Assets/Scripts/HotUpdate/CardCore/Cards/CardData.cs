using System;
using System.Collections.Generic;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 卡牌数据类 - 可序列化的卡牌实体
    /// 通过实现多个接口来组合不同的卡牌属性
    /// </summary>
    [Serializable]
    public class CardData : ITideSerializationCallback
    {
        /// <summary>
        /// 卡牌唯一标识ID（基于内容Hash生成）
        /// </summary>
        [TideSerialized]
        private string _id;
        public string ID
        {
            get => _id;
            set => _id = value;
        }

        /// <summary>
        /// 卡表内容指纹透传（= CardConfigEntry.hash，2026-11-05 ID 冻结配套）——
        /// 联机握手摘要（NetDeckDigest.ContentSig）用：冻结后同 ID 可载不同内容，指纹列补上
        /// 「ID 命中 ≠ 内容一致」的核对缺口。不参与身份/费用/存档；旧档缺列 = null（重推回填）。
        /// </summary>
        public string ConfigHash { get; set; }

        /// <summary>
        /// 卡牌类型
        /// </summary>
        [TideSerialized]
        private Cardtype _supertype;
        public Cardtype Supertype
        {
            get => _supertype;
            set => _supertype = value;
        }

        /// <summary>
        /// 卡牌名称
        /// </summary>
        [TideSerialized]
        private string _cardName;
        public string CardName
        {
            get => _cardName;
            set => _cardName = value;
        }

        /// <summary>
        /// 立绘路径
        /// </summary>
        [TideSerialized]
        private string _illustration;
        public string Illustration
        {
            get => _illustration;
            set => _illustration = value;
        }

        /// <summary>
        /// 生命值（可选）
        /// </summary>
        [TideSerialized]
        private int? _life;
        public int? Life
        {
            get => _life;
            set => _life = value;
        }

        /// <summary>
        /// 攻击力（可选）
        /// </summary>
        [TideSerialized]
        private int? _power;
        public int? Power
        {
            get => _power;
            set => _power = value;
        }

        /// <summary>
        /// 体力（2026-12-25 定稿版新增基础属性，与攻击力/生命值并列）：生物卡面下限 1，非生物不填。
        /// 唤醒：移动/普攻/守卫各耗 1 点、主动/自动效果按 max(1, 六边形格距) 耗体，己方准备阶段恢复满额。
        /// 计价（2026-12-26 二改）：属性按各自单价推导——攻 0.5 灰/点、血 0.5 灰/点、体力 1 灰/点（暂定）；
/// 3 灰底盘先扣攻守底盘 1 + 效果槽后为免费属性额度（白板 = 2 灰）：超额 = max(0, 攻×0.5 + 血×0.5 + 体×体力单价 − 2)（CardCostService.ComputeStatValue）。
        /// </summary>
        [TideSerialized]
        private int? _stamina;
        public int? Stamina
        {
            get => _stamina;
            set => _stamina = value;
        }

        /// <summary>
        /// 费用（2026-10-04 位置数组定案：ElementCost，下标=ManaType 枚举序号
        /// [灰,红,蓝,绿,任意]（2026-10-28 P2 席位收缩后 5 位）；
        /// 落盘 _costJson = 位置数组 JSON，如 "[0,3,0,0,0]"）。
        /// 2026-10-22 恒推导定案：本字段降级为**显示缓存**——运行时支付价恒经 CardCostService 推导
        ///（GetRuntimeCost），装载时由 EnsureCost 刷新为推导值（抉择卡=最大模式费）；
        /// 编辑器对存档值与推导不一致仅告警，不参与运行时。
        /// </summary>
        [TideSerialized]
        private string _costJson;
        public ElementCost Cost { get; set; } = new ElementCost();

        // 非抉择卡整卡推导费缓存（2026-10-22 恒推导定案）：CardCostService.GetRuntimeCost 写入/读取
        //（AI 枚举等高频口记忆化，ResetCache 失效）；抉择卡走 ModeCostCache，本缓存不用。
        [NonSerialized]
        internal ElementCost DerivedCostCache;

        // 抉择（Choice）per-mode 费用缓存（2026-09-07 定案）：构筑/装载期由 CardCostService.DeriveModeCosts
        // 推导写入（发动时只读取不重推导）；Cost 显示缓存=最大模式费（地牌锁色/UI/排序消费面口径）。
        [NonSerialized]
        internal List<ElementCost> ModeCostCache;

        // 地牌锁色候选缓存（2026-10-23 锚价开格定案）：ElementPoolSystem.GetLandColorChoices 写入/读取
        //（放地按钮逐帧评估+AI 枚举高频口记忆化，ResetCache 失效——随费用/效果数据同口径）。
        [NonSerialized]
        internal List<ManaType> LandColorChoicesCache;

        // 效果定义只读缓存（2026-12-13）：CardEffectConverter.ConvertAllCached 写入/读取——只读消费面
        //（AI 原子扫描、计价、UI 预检）共享同一份转换结果。ResetCache 失效；变形在运行期整体换 Effects
        // 列表引用而不发通知，故条目另按列表实例比对。使用/失效约定见 ConvertAllCached 注释。
        [NonSerialized]
        internal EffectDefsCacheEntry EffectDefsCache;

        // 缓存代数（2026-12-13）：ResetCache 每次 +1。效果定义缓存条目记下转换时的代数——后台线程在
        // 编辑器就地改效果的同时完成转换时，ResetCache 清掉的条目可能被这个迟到的写回覆盖；就地编辑不改
        // 列表实例，靠代数兜住。
        [NonSerialized]
        internal int CacheVersion;

        /// <summary>测试/夹具专用四色可锁候选（2026-11-15 回退版）：非空时 GetLandColorChoices 直接返回
        /// 该集合——仅供「测试开局·地牌充满」素材卡在灰/红/蓝/绿四格各锁 10 张；**不产多色**，
        /// 入池仍由 colorChoice/放置格锁定单一色。正常卡表不得填。
        /// 不参与 HashCard（ID 冻结），参与 SealCard（功能身份：可锁四色 ≠ 同身材白板，防查重误报）。</summary>
        public List<ManaType> TestLandColors;

        // 内容身份（2026-09-09 定案，CardIdentityService 与 EnsureCost 同管线推导）：拆散到原子级——
        // 原子哈希数组（跨效果按执行序展平）+ 组合结构哈希 + 关键词/tag/光环组合哈希，全部混入
        // 原子表指纹。观测侧（TideObservation [15..22]）据此查 embedding，同原子跨卡共享行。
        // 参数数值通路（同日）：EffectType 下标数组（跨参数共享嵌入行）+ 参数浮点块
        // （每原子 CardIdentityService.AtomParamDim 维，与哈希同序），见观测 [23..]。
        // 属性不进身份（obs 实时特征已有，不重复）。
        // 不随 ResetCache 失效：身份只依赖效果数据与原子表，与费用缓存失效口径无关。
        [NonSerialized]
        internal ulong[] _atomContentHashes;
        [NonSerialized]
        internal ulong _structureContentHash;
        [NonSerialized]
        internal ulong _compositionContentHash;
        [NonSerialized]
        internal int[] _atomTypeIndexes;   // 与 _atomContentHashes 同序（执行序展平）；0 = 无/未入表
        [NonSerialized]
        internal float[] _atomParams;      // 同序参数块（每原子 AtomParamDim 维，全部原子不截断）

        public ulong[] AtomContentHashes => _atomContentHashes;
        public ulong StructureContentHash => _structureContentHash;
        public ulong CompositionContentHash => _compositionContentHash;
        public int[] AtomTypeIndexes => _atomTypeIndexes;
        public float[] AtomParams => _atomParams;

        internal void SetIdentity(ulong[] atomHashes, ulong structureHash, ulong compositionHash,
            int[] atomTypeIndexes, float[] atomParams)
        {
            _atomContentHashes = atomHashes;
            _structureContentHash = structureHash;
            _compositionContentHash = compositionHash;
            _atomTypeIndexes = atomTypeIndexes;
            _atomParams = atomParams;
        }

        /// <summary>
        /// 效果列表
        /// </summary>
        [TideSerialized]
        private List<CardEffectData> _effects;
        public List<CardEffectData> Effects
        {
            get => _effects ??= new List<CardEffectData>();
            set => _effects = value;
        }

        //（卡级代价栏 2026-11-08 代价效果级化整删：PayloadCosts/PayloadCost 垫片/AllCostRowPayloads——
        //  代价唯一真身=CardEffectData.Costs 效果级行。三张卡表卡级存量 0 条，教学/训练 17 条已全在
        //  效果级，无数据迁移。收集/计价/门槛单源 CardCostService 只读效果级行。）


        /// <summary>
        /// 创建时间（用于时间戳）
        /// </summary>
        [TideSerialized]
        private long _creationTicks;
        public DateTime CreationTime
        {
            get => new DateTime(_creationTicks);
            set => _creationTicks = value.Ticks;
        }

        /// <summary>
        /// 卡牌标签（用于存储额外属性，如Durability等）
        /// </summary>
        [TideSerialized]
        private List<string> _tags;
        public List<string> Tags
        {
            get => _tags ??= new List<string>();
            set => _tags = value;
        }

        /// <summary>衍生物模板卡（2026-10-22 额外区配套；tag「衍生物」单源判定——卡池面过滤
        /// CardCatalog.IsTokenCard 同口径）：InitGame 开局从卡组摘出落 Zone.Extra 额外区
        ///（不进牌库不会被抽到），SummonToken 按模板 id 另行实例化。</summary>
        public bool IsTokenTemplate => Tags != null && Tags.Contains("衍生物");

        /// <summary>
        /// 关键词列表（如冲锋、飞行、圣盾等自身被动效果）
        /// </summary>
        [TideSerialized]
        private List<string> _keywords;
        public List<string> Keywords
        {
            get => _keywords ??= new List<string>();
            set => _keywords = value;
        }

        /// <summary>连接箭头方向（连接光环/指向用），Flags 组合。</summary>
        [TideSerialized]
        private HexDirection _arrowDirections = HexDirection.None;
        public HexDirection ArrowDirections
        {
            get => _arrowDirections;
            set => _arrowDirections = value;
        }

        /// <summary>光环方向档（2026-10-07 连接光环方向化）：0=箭头模式（未选方向，走箭头几何）；
        /// 1=己方 / 2=双方 / 3=对方（受光环面=该侧全体生物，不经箭头——选方向即不设箭头）。
        /// 并集自各效果（多效果取末个非零）；计价=按 4 箭头、作用双方减半=2 箭头档（CardCostService）。</summary>
        [TideSerialized]
        private int _auraScope;
        public int AuraScope
        {
            get => _auraScope;
            set => _auraScope = value;
        }

        /// <summary>
        /// 连接光环声明（三轨制定案 2026-09-09）：箭头指向格的当前占据者享受的持续效果——
        /// 属性修正（stat="Power"|"Life" + value）或关键词（keyword=id），与 stat 二选一。
        /// 光环=live-query（LinkAuraSystem 实时计算）：断链/来源离场/来源被无效即失效；
        /// 受益者身上的净化/沉默/无效不能干扰光环（只有「无效」作用于来源能压制）。
        /// 计价按单回合指示物档（来源须持续在场的折价）。
        /// </summary>
        [TideSerialized]
        private List<LinkAuraData> _linkAuras;
        public List<LinkAuraData> LinkAuras
        {
            get => _linkAuras ?? (_linkAuras = new List<LinkAuraData>());
            set => _linkAuras = value;
        }

        // ---- 战斗底盘（2026-09-10 攻/守效果化；2026-12-14 固有化）----
        // 攻/守 = 生物**固有**的两系统动作资格：装载端按卡型强制 true（CardLoader），
        // 组合界面不再提供开关（basicability ac/dc 已退役）。字段保留 = 序列化兼容 +
        // 引擎资格闸（EntityEffectExtensions）仍按标志判定，非生物恒 false。
        // 计价（2026-12-26 五改最终口径）：攻能/守能各 0.75 灰按项计入身材（CardCompositionCost.AbilityUnitCost），
        // 生物最低基准 攻能0.75+守能0.75+1体1灰+1血0.5灰=3 灰；槽位费已退役，不再占结构项。
        // 资格见 EntityEffectExtensions / CombatSystem / EffectExecutionEngine。
        [TideSerialized]
        private bool _attackAbility;
        /// <summary>攻击资格：速度0主动效果（结算期体力支付）。2026-12-14 起生物固有（装载端强制 true），
        /// 非生物恒 false；保留 setter 供只读夹具/验算还原。</summary>
        public bool AttackAbility { get => _attackAbility; set => _attackAbility = value; }

        [TideSerialized]
        private bool _guardAbility;
        /// <summary>守卫资格：速度1响应拦截。2026-12-14 起生物固有（装载端强制 true），非生物恒 false。</summary>
        public bool GuardAbility { get => _guardAbility; set => _guardAbility = value; }

        // ===== 装备系统（2026-09-13 第二十一批：万智神器×炉石武器——箭头佩带+驱动）=====
        [TideSerialized]
        private bool _isWeapon;
        /// <summary>武器标记：佩带者=控制者角色（非箭头格）——角色获得 Power 攻击力、
        /// 可主动攻击（1/回合）、被攻击反伤；主动攻击与反伤各 -1 耐久。</summary>
        public bool IsWeapon { get => _isWeapon; set => _isWeapon = value; }

        [TideSerialized]
        private int _durability;
        /// <summary>初始耐久（0=无耐久档——持续型装备）；归零=销毁入墓。</summary>
        public int Durability { get => _durability; set => _durability = value; }

        // 场地卡标记已移除（2026-12-03「不再需要场地这一概念」）：旧 isField 字段/落位/顶替/
        // 场地格/场地区域/AI 场地专用槽整链退役。范围光环改由生物/建筑卡直接承载，不再需要
        // 「场地」这层卡型包装。

        /// <summary>奇迹发动速度加成（2026-10-15 卡型默认分配定案）：免费额度剩余全投提速——
        /// 缺省 2（OnNewCard/ApplyKindToCard/CardLoader 存量迁移三处落），玩家可下调换抵价；
        /// 有效值钳制到剩余（KindSpeedBonusOf 单源），运行时与全部效果 BaseSpeed **加和**
        ///（GameActions.GetCardEffectDefinitions）并计入整卡施放速度门（SpeedCalculator.GetCardCastSpeed）。
        /// 建筑速度不落本字段（建筑禁主动，2026-12-03 用户确认）；生物/地牌恒 0。</summary>
        [TideSerialized]
        private int _speedBonus;
        public int SpeedBonus { get => _speedBonus; set => _speedBonus = value; }

        // SurplusToDurability 已删（2026-10-15 拆分定案）：建筑二选一退役——
        // 免费点今折免费耐久底抵卡价（2026-11-04 碑族0费改版：CardCompositionCost.FreeDurabilityBaseOf，
        // 旧「速1+其余入耐久」的 DurabilityBonusOf/EnchantSpeedBonusOf 均退役）。

        /// <summary>
        /// 总费用计算
        /// </summary>
        [NonSerialized]
        private float _totalCost = -1;
        public float TotalCost
        {
            get
            {
                if (_totalCost < 0)
                    _totalCost = Cost?.Total ?? 0f;
                return _totalCost;
            }
        }

        /// <summary>
        /// 是否有主动效果
        /// </summary>
        [NonSerialized]
        private bool? _hasActiveEffect;
        public bool HasActiveEffect
        {
            get
            {
                if (!_hasActiveEffect.HasValue)
                {
                    foreach (var effect in Effects)
                    {
                        if (effect.TriggerTiming == (int)TriggerTiming.Activate_Active ||
                            effect.TriggerTiming == (int)TriggerTiming.Activate_Instant)
                        {
                            _hasActiveEffect = true;
                            return true;
                        }
                    }
                    _hasActiveEffect = false;
                }
                return _hasActiveEffect.Value;
            }
        }

        /// <summary>
        /// 是否有战斗属性
        /// </summary>
        public bool HasCombatStats => Life.HasValue || Power.HasValue;

        /// <summary>
        /// 序列化前处理
        /// </summary>
        public void OnBeforeSerialize()
        {
            // 将 Cost 序列化为 JSON
            _costJson = CostToJson();
        }

        /// <summary>
        /// 反序列化后处理
        /// </summary>
        public void OnAfterDeserialize()
        {
            // 从 JSON 反序列化 Cost
            Cost = JsonFromCost(_costJson);
        }

        /// <summary>
        /// 根据卡牌类型计算Hash作为ID
        /// </summary>
        public string CalculateID()
        {
            string content = TideJson.ToJson(this);
            uint hash = MurmurHash3.Hash32(content);
            return hash.ToString("X8");
        }

        /// <summary>
        /// 费用位置数组序列化（"[0,3,0,0,0]"——下标=ManaType 枚举序号，长度=枚举成员数）
        /// </summary>
        private string CostToJson()
        {
            return TideJson.ToJson(Cost?.v ?? new float[0], true);
        }

        /// <summary>
        /// 从位置数组 JSON 反序列化费用（短数组补零、长数组截断；解析失败=空费用）
        /// </summary>
        private ElementCost JsonFromCost(string json)
        {
            if (string.IsNullOrEmpty(json)) return new ElementCost();
            try
            {
                var arr = TideJson.FromJson<float[]>(json);
                return new ElementCost(arr);
            }
            catch
            {
                return new ElementCost(); // 解析失败返回空费用
            }
        }

        /// <summary>
        /// 重置缓存（费用/标志缓存 + 效果定义只读缓存；卡组合成器、效果编辑器的编辑路径与 EnsureCost 调）
        /// </summary>
        public void ResetCache()
        {
            _totalCost = -1;
            _hasActiveEffect = null;
            DerivedCostCache = null; // 整卡推导费随内容/配置失效（下次 GetRuntimeCost/EnsureCost 重推导）
            ModeCostCache = null; // 抉择 per-mode 费用随配置失效（下次构筑期重推导）
            LandColorChoicesCache = null; // 地牌锁色候选随费用/效果数据失效（2026-10-23 锚价开格）
            EffectDefsCache = null; // 效果定义只读缓存随效果数据失效（2026-12-13）
            CacheVersion++; // 缓存代数前移：迟到的转换结果不得再命中
        }

        /// <summary>浅拷贝（2026-12-13 变形隔离）：字段值原样带过来，集合字段（效果/光环/关键词/标签等）与原件
        /// 共享引用。供 <see cref="CardWrapper.GetWritableData"/> 做写时复制——调用方只替换自己要改的槽位
        /// （整列表赋值），不得就地改共享集合。</summary>
        internal CardData ShallowClone() => (CardData)MemberwiseClone();

        /// <summary>效果层光环聚合（2026-09-23 定案：箭头/光环随效果合成，卡面=聚合缓存）——
        /// 把各效果携带的 ArrowDirections/LinkAuras 并集入卡面（多光环取并集）。
        /// recompute=false 与卡面已有值并集（装载期：兼容旧卡面直书数据）；
        /// true 以效果声明为准重算（编辑期：移除效果后箭头同步回收）。
        /// 2026-10-08 条目级作用面：范围随 LinkAuraData.scope 走（每条目独立）；
        /// 旧数据效果级 fx.AuraScope 迁移盖戳到 scope==0 的条目（此后卡级 _auraScope 不再权威，
        /// 运行时/计价只读条目）。须在 CardCostService.EnsureCost 前调用（光环费/作用面累乘进计价）。</summary>
        public void AggregateEffectAuras(bool recompute)
        {
            if (recompute)
            {
                _arrowDirections = HexDirection.None;
                _linkAuras = new List<LinkAuraData>();
                _auraScope = 0;
            }
            if (_effects == null) return;
            foreach (var fx in _effects)
            {
                if (fx == null) continue;
                if (fx.ArrowDirections != 0)
                    _arrowDirections |= (HexDirection)fx.ArrowDirections;
                if (fx.AuraScope != 0 && fx.LinkAuras != null)
                {
                    // 旧→新迁移（2026-10-08）：效果级方向档盖戳到未声明条目；新合成器恒写 0 不触发
                    foreach (var aura in fx.LinkAuras)
                        if (aura != null && aura.scope == 0) aura.scope = fx.AuraScope;
                }
                if (fx.LinkAuras == null) continue;
                foreach (var aura in fx.LinkAuras)
                {
                    if (aura == null || (string.IsNullOrEmpty(aura.stat) && string.IsNullOrEmpty(aura.keyword)
                                         && string.IsNullOrEmpty(aura.effectRef))) continue;
                    LinkAuras.Add(aura);
                }
            }
        }

        // CostEntry/CostEntryList 私有序列化类已随 2026-10-04 费用位置数组化退役
        //（_costJson 现为裸 float 位置数组，无包装结构）。
    }

    /// <summary>
    /// 原子效果条目（2026-09-14 彻底引用化定案）——**原子 = 表行引用 + 增量**，全链唯一表示：
    /// refId 指向原子表行（原子表五分文件首列 8-hex）；枚举名/默认域/Filter/极性/
    /// MountKinds 一律装载时经 AtomicEffectTable.GetByHashId(refId) 从行解析（消费方自行查表）。
    /// 增量仅四项：value（唯一数值，模板含 {value} 才有语义）/ str（字符串参数：token 模板、
    /// 关键词 id、宣言卡名）/ amp（数值随机幅度 0..1）。
    /// 旧 EffectType/ID/RandomAmplitude/TargetKinds/ManaList 字段已删——历史事故根源是
    /// 全字段内嵌与存储层引用的双轨转换，本定案消灭双轨。
    /// 构造请用 AtomRefs.New(AtomicEffectType, ...)（枚举→行 ID 反查工厂）。
    /// </summary>
    [Serializable]
    public class AtomicEffectEntry
    {
        public string refId;          // 原子表行 ID（首列 8-hex）——唯一身份
        public int value = 1;         // 唯一可编辑数值（名义值：计价/描述/UI 读它，结算读掷值）
        public string str;            // 字符串参数（token 模板 ID、关键词 id、宣言卡名）
        public float amp;             // 数值随机幅度 0..1（0=off；span=round(|value|×amp)）
        public string domain;         // 域声明（选择器语法，2026-11-30 2.5b 起**唯一域口**——kinds 字段已退场）：
                                      // null=未声明走表行 Domain 按极性折叠；非空=实例级覆盖（converter 第一优先级）
        public int count = -2;        // 每原子目标数量（2026-10-09：档 1/2/3；-2=未声明回落效果级 TargetCount；
                                      // -3=动态数量[2026-11-14：发动时选 1..候选数，费用=基础×N 不享档位]）
        public int rand = -1;         // 每原子目标随机（2026-10-09：1=随机抽不弹窗/0=弹窗；-1=未声明回落效果级 RandomTarget）
        public int defer;             // 每原子目标选择方式（2026-10-20：0=发动前预选=默认/1=效果处理时选——结算期必须选不可取消）
        public BranchEntryData branch; // 槽级分支载荷（2026-10-05 两槽定案）：null=无分支
        public int valueMax;          // 数值静态上界（步6 §4.1，2026-11-08）：作者声明——校验器/分布告警用，
                                      // **不参与计价**（定价恒按 value 名义值）；0=未声明（按值省略不写键）
        public string valueExpr;      // 结算期动态值表达式（步6 §4.1）：v1 白名单 ref.power|ref.life|ref.cost
                                      //（读 context.Ref 活值）；空=旧路径 value±amp 掷值（GetRolledValue）
    }

    /// <summary>
    /// 槽级分支载荷条目（2026-10-05 两槽定案）：条件在主干中 + then 奖励——
    /// settle=1 有限分支（gateId 局面状态门，效果结算时评估一次，任意原子可挂；
    /// 达标→奖励，不达标→不奖不惩——2026-10-09 定案）；
    /// settle=2 自由分支·产出条件（outcomeId 读主干 per-target 产出，如 DmgKillsTarget）；
    /// settle=3 自由分支·事件引擎（engine，参数 engineParam）。
    /// then=条件达成后强制结算的奖励原子（有目标域则结算前依次弹选）。JsonUtility 可序列化。
    /// </summary>
    [Serializable]
    public class BranchEntryData
    {
        public int settle;             // BranchSettleKind 枚举值
        public string gateId;          // settle==1：局面条件 id（局面条件无参数）
        public string outcomeId;       // settle==2：产出条件 id
        public int condParam;          // settle==2：条件参数（产出条件通用）
        public string condStr;         // settle==2：条件字符串参数
        public int engine;             // settle==3：BranchEngineKind 枚举值
        public int engineParam;        // 引擎参数 x（倒计时 0=按 then 推导费自动换算）
        public int tactivate = -1;     // 奖励发动方式（2026-10-20 定案：奖励按自身发动方式发射——
                                       // -1=未声明随主干·向后兼容；1=自动；2=主动（条件达成入待发队列走响应窗））
        public string effectId;        // 奖励效果引用（2026-11-07 分支奖励效果化）：效果库组合效果条目 id
                                       // ——三 settle 通用（附加诅咒/祝福仍走主干原子 str 旧通道）；
                                       // 与 then 原子列并存（先效果后原子），双通道至少其一非空
        public List<AtomicEffectEntry> then; // 奖励原子列表
    }

    /// <summary>
    /// 原子引用工厂（2026-09-14 引用化配套）：枚举 → 表行 ID 反查构造 AtomicEffectEntry。
    /// GetByType 反查（同枚举多行取末行——与 ResolveRowId 运行时口径一致）。
    /// 表未装载/行缺 HashId 时返回 refId=null 的条目（装载校验会点名告警）。
    /// </summary>
    public static class AtomRefs
    {
        public static AtomicEffectEntry New(AtomicEffectType type, int value = 1,
            string domain = null, string str = null, float amp = 0f)
        {
            return new AtomicEffectEntry
            {
                refId = Attribute.AtomicEffectTable.GetByType(type)?.HashId,
                value = value,
                domain = domain,
                str = str,
                amp = amp,
            };
        }
    }

    // ManaAmountEntry 已删除（2026-10-04 费用位置数组化）：原子表 ManaList 与卡 costList
    // 统一为 ElementCost/float 位置数组，{manaType, amount} 对列表形态全链退役。
    //（CostAttrTarget 枚举已随 2026-11-08 代价效果级化整删——卡级指向行退役，
    //  代价唯一形态=CardEffectData.Costs 效果级行，所在效果即目标。）

    /// <summary>
    /// 代价条目 —— 效果级代价行（CardEffectData.Costs）的费用配置。
    /// 定案（2026-09-11）：一条代价=一张纯线性组装图的原子序列。
    /// 2026-10-16 组装效果代价：逐原子执行/计价/补偿（可黑白混合）；
    /// payload 保留为旧档单原子读入口（装载折入 payloads）。
    /// 2026-11-08 代价效果级化：卡级行整删——代价只挂效果（所在效果即目标）。
    /// </summary>
    [Serializable]
    public class CostEntry
    {
        public int CostType;           // CostType 枚举值
        public int Value;              // 代价数值
        public int ManaType;           // 元素消耗的 ManaType
        public int TurnDuration;       // 沉睡回合数

        /// <summary>legacy 单原子代价（2026-09-11~10-16）：新写走 payloads；读侧经 AllPayloads 折入。</summary>
        public AtomicEffectEntry payload;

        /// <summary>组装效果代价（2026-10-16）：线性原子序列（整条仍占 1 个代价槽）。</summary>
        public List<AtomicEffectEntry> payloads;

        /// <summary>统一原子访问口：payloads 非空取之；否则折入 legacy 单条（null 容错）。</summary>
        public List<AtomicEffectEntry> AllPayloads()
        {
            if (payloads != null && payloads.Count > 0) return payloads;
            if (payload != null && !string.IsNullOrEmpty(payload.refId)) return new List<AtomicEffectEntry> { payload };
            return new List<AtomicEffectEntry>();
        }
    }

    /// <summary>
    /// 发动条件条目
    /// </summary>
    [Serializable]
    public class ActivationConditionData
    {
        public int Type;               // ConditionType 枚举值
        public int Value;
        public int Value2;
        public string StringValue;
        public bool Negate;
    }

    /// <summary>
    /// 抉择模式条目 —— EffectStepData.kind==2（Choice）的一个选发分支。
    /// JsonUtility 不支持嵌套泛型集合（List&lt;List&lt;T&gt;&gt; 会静默丢字段），
    /// 故用包装类承载每个模式的子步骤序列（原子+紧邻分支；不可再嵌 Choice）。
    /// 费用定案（2026-09-07）：各模式构筑期独立推导存储；发动时先选模式再定费用。
    /// </summary>
    [Serializable]
    public class EffectChoiceData
    {
        public string label;                      // 模式显示名（仅 UI 展示，不参与哈希）
        public List<EffectStepData> steps;        // 该模式的子步骤序列
    }

    /// <summary>
    /// 效果步骤条目 —— 把效果序列扩展为「原子效果」「条件分支」「抉择」三种步骤。
    /// 由效果合成界面（UI）编排，JsonUtility 可序列化（判别字段 + 有界一层 then/else）。
    ///
    /// 执行：EffectExecutor.ExecuteAsync 读 Steps 做 per-target 遍历（EffectsExecutionEngine
    /// 的 ExecuteStepsAsync）；分支必须紧邻其原子之后，评估读 LastOutcome。
    /// 预言族条件（ProphecyHit/Miss）被引擎拦截为延迟验证，由 ProphecySystem 在
    /// 对手下回合首张出牌时结算 then/else。Steps 为空时退化为扁平 AtomicEffects。
    ///
    /// 抉择（kind==2）：≥2 个选发模式，发动声明期选定 ModeIndex（随 cast 上栈），
    /// 结算只执行所选模式；各模式费用独立推导（CostDerivation per-mode）。
    /// </summary>
    [Serializable]
    public class EffectStepData
    {
        public int kind;                              // 0=原子效果, 1=条件分支, 2=抉择
        public AtomicEffectEntry atomic;              // kind==0 时有效
        public ActivationConditionData condition;     // kind==1 时有效（保留：发动前条件，旧字段）
        public List<AtomicEffectEntry> thenSteps;     // kind==1：条件成立时执行
        public List<AtomicEffectEntry> elseSteps;     // kind==1：否则执行

        // kind==1 的产出条件（OutcomeGate）：id 由代码侧 BranchConditionEvaluator 识别
        //（原 BranchConfig 目录层已于 2026-10-22 删除，本字段直接写评估器 switch 的条件 id）。
        // 替代借用 condition/ConditionType（后者保留给发动前条件）。
        public string conditionId;                    // 条件 id，如 "DmgKillsTarget"
        public int conditionParam;                    // 数值参数（如门槛）
        public string conditionStringParam;           // 字符串参数（如预言类型）

        // kind==2：选发模式列表（≥2）。**2026-10-31 P12 起废弃**：抉择=奇迹多主动效果施放时择一，
        // 内嵌分支不再生成/读取（converter 告警跳过）——字段仅存档兼容（防序列化断裂），勿写新数据。
        public List<EffectChoiceData> choices;
    }

    /// <summary>
    /// 连接光环声明条目（三轨制定案 2026-09-09）：箭头指向格的占据者享受的持续效果。
    /// stat（"Power"|"Life"）+value、keyword、effectRef 三选一；三者全空 = 无效条目（加载时忽略）。
    /// 光环轨 live-query（LinkAuraSystem），断链/离场/来源被无效即失效。
    /// </summary>
    [Serializable]
    public class LinkAuraData
    {
        /// <summary>属性名："Power"/"Life"/"Both"（攻生同值 ±1/±1；空 = 关键词/效果条目）</summary>
        public string stat;
        /// <summary>数值幅度（stat 条目的 ±修正量；关键词条目现无值语义读数——
        /// 坚韧值化已随 2026-10-08 指示物化退役，字段留存兼容旧数据）</summary>
        public int value;
        /// <summary>关键词 id（与 stat 二选一；光环期间 HasKeyword=true，不进 _keywords）</summary>
        public string keyword;
        /// <summary>效果库引用（2026-11-05 效果光环定案）：引用效果库组合效果 id——覆盖期间受益者
        /// 视为持有该触发效果（触发引擎实时枚举合成条目，Source=受益者）；与 stat/keyword 三选一。
        /// 资格过滤（非主动∧生物臂可挂（一回合一次/稀有；一回合多次不可授予）∧非Voluntary∧
        /// 无代价∧非引擎主干）见装载校验与组合器单源。</summary>
        public string effectRef;
        /// <summary>条目级作用范围（2026-10-08 actuating-range 定案）：0=连接方向（随卡面箭头几何）；
        /// 1=己方/2=双方/3=对方（作用面档，不经箭头）。旧数据 0=未声明——效果级 header.AuraScope
        /// 由 AggregateEffectAuras 迁移盖戳。</summary>
        public int scope;
        // 逐条目「是否包含角色」已退役（2026-10-09 裁定）：关键词光环一律可作用角色——不能用光环
        // 表达的行（守护/再生/绝缘体等）由表「不可作为连接光环」位拉黑；属性条目仍恒仅生物。
    }

    /// <summary>
    /// 卡牌效果数据 —— 描述卡牌的一个完整效果
    /// 包含触发时点、条件、代价、以及有序的原子效果列表
    /// 转换后成为一个 EffectDefinition
    /// </summary>
    [Serializable]
    public class CardEffectData
    {
        public string Id;
        public string DisplayName;
        public string Description;
        public int TriggerTiming;      // TriggerTiming 枚举值
        public int ActivationType;     // 0=强制, 1=自动, 2=主动
        public int BaseSpeed;
        public bool IsOptional;
        public int Duration;           // 整体效果的 DurationType（2026-09-10 重构激活：持续唯一真相在效果级；-1=迁移哨兵=未声明）
        // ---- 组合层编排属性（2026-09-10 重构 P1：自原子层上移；2026-09-14 收缩：DurationValue 删除——
        //      持续档收缩后 ForTurns(1/2)≡专档同义词，回合数走指示物自减，效果级不再携带）----
        /// <summary>ForTurns 持续回合数 N（2026-10-06 复挂：光环持续回合数编辑还原——仅 Duration=ForTurns
        /// 时有意义，0 视为 1；2026-09-14 曾收缩删除，光环类持续效果按回合到期需要 N 可编）。</summary>
        public int DurationValue;
        public int SummonDropZone;    // SummonToken 落区（Zone 枚举：战场/手牌/牌库三档）
        public int SelectionMode = -1; // SelectionMode 枚举值（-1=None 无目标哨兵；0-5=六值定案 2026-09-16）
        public int TargetCount = -2;   // >0=恰好 N 个；0=全部；**-1=任意（2026-09-14 并入 DynamicTargetCount：玩家自选数量——原子计 0 费；不关联地牌资格 2026-09-21）**；-2=未声明回落表级
        public int RandomTarget;       // 目标随机（0/1）：绕过选择从完整候选域按种子抽取——与"选多少"（SelectionMode）正交
        // 效果级作用范围（2026-10-04 相同目标定案）：并列原子作用域交集内的统一选择——效果内
        // 全部原子共享同一份选中目标；null=未声明→回落原子域交集推导（存量兼容）。
        // 历史字段·无运行时/计价消费方（2026-10-30 定案：效果不再有每回合生效次数上限）。
        // 保留只为存档/内容哈希稳定；2026-11-13 起引擎奖励也无每回合次数上限（频率由建筑耐久/
        // 生物触发耗体/挂载价付费）。
        public int TriggerLimitPerTurn;
        // 动态分支引擎头字段（EngineKind/EngineParam）已随 2026-10-05 两槽定案载荷化退役——
        // 引擎条件挂槽级原子 branch 载荷（BranchEntryData.engine/engineParam）。

        // 光环上移效果层（2026-09-23 定案）：光环形态效果自带连接箭头+光环条目——
        // 效果挂到卡上时并集入卡面（多光环取并集，CardData.AggregateEffectAuras）；
        // 卡编辑界面不再编辑箭头（组合只发生在效果合成界面第四形态，任意会话可用）。
        // 运行时/计价照旧读卡面聚合值（CardLoader 装载聚合，LinkAuraSystem 零改动）。
        // AuraScope（2026-10-07 方向档）：选方向=不设箭头——效果层选方向时 ArrowDirections 已清零。
        public int ArrowDirections;          // HexDirection Flags（int 序列化——JsonUtility 枚举同 int）
        public List<LinkAuraData> LinkAuras; // 光环条目（stat+value / keyword 二选一；非光环效果恒 null）
        public int AuraScope;                // 光环方向档（0=箭头模式；1=己方/2=双方/3=对方——2026-10-07）

        // 效果锚价缓存（2026-09-23 定案；2026-10-02 口径修正；2026-10-04 位置数组化）：合成期实时推导
        // 随效果落盘（Effects.json cost 列=位置数组）、装载期逐效果还原于此——**参考快照，运行时无消费者**：
        // 显示/预检/扣款一律实时重推导（CostDerivationService.DeriveElementCosts 同链），
        /// 本列的意义是构筑资料与 Effects.json 的人类可读性。派生数据：不入内容哈希，
        // 原子表调价后即陈旧（重算不换 id——运行时不受影响，快照下次保存时刷新）。
        public ElementCost AnchorCost;

        /// <summary>锚价钉死标志（2026-10-20）：1=AnchorCost 列为权威锚价——显示/预检/扣款直读
        /// 不再实时推导（手作教学行用，如附加诅咒/祝福 0 费施放）；缺省 0=快照仅参考（历史口径）。</summary>
        public int AnchorCostPinned;

        public List<ActivationConditionData> ActivationConditions;
        public List<ActivationConditionData> TriggerConditions;
        public List<AtomicEffectEntry> AtomicEffects;
        public List<CostEntry> Costs;
        public List<string> Tags;

        // 可选：分支化的效果步骤（含 then/else）。为空时退化为扁平 AtomicEffects（向后兼容）。
        // 执行引擎按 Steps 遍历（见 EffectStepData 注释）。
        public List<EffectStepData> Steps;
    }

    /// <summary>
    /// 卡牌数据包装器 - 用于将CardData包装为可运行时使用的卡牌
    /// </summary>
    public class CardWrapper : Card,
        IHasSupertype,
        IHasName,
        IHasIllustration,
        IHasLife,
        IHasPower,
        IHasStamina,
        IHasCost,
        IHasEffects,
        IHasRuntimeEffects,
        IHasKeywords,
        CardDataWrapper
    {
        // 卡表数据。卡组里的每份副本默认都包着卡表里的同一个 CardData（CardLoader.BuildDeck 不克隆）；
        // 需要改写它的运行时路径（变形）先经 GetWritableData 换成本卡专属副本，故非 readonly。
        private CardData _data;
        private bool _ownsData; // 已持有专属副本（写时复制后恒真）
        private List<IEffect> _runtimeEffects;

        // IHasSupertype
        Cardtype IHasSupertype.Supertype { get; set ; }

        // IHasName
        string IHasName.CardName { get; set; }

        // IHasIllustration
        string IHasIllustration.Illustration { get; set; }

        // IHasLife
        int IHasLife.Life { get; set; }

        // IHasPower
        int IHasPower.Power { get; set; }

        // IHasStamina（卡面印刷体力；运行时余额在 _stamina）
        int IHasStamina.Stamina { get; set; }

        // IHasCost
        ElementCost IHasCost.Cost { get; set; }

        // IHasEffects
        List<Effect_table> IHasEffects.Effects { get; set; }

        // IHasRuntimeEffects
        List<IEffect> IHasRuntimeEffects.RuntimeEffects
        {
            get => _runtimeEffects;
            set => _runtimeEffects = value;
        }

        // IHasKeywords - 直接使用 Card._keywords，与 EntityEffectExtensions 统一
        List<string> IHasKeywords.Keywords
        {
            get => _keywords;
            set
            {
                _keywords.Clear();
                if (value != null)
                    _keywords.AddRange(value);
            }
        }

        void IHasKeywords.AddKeyword(string keywordId)
        {
            // 经扩展咽喉入账（轨别=Temp 兜底；台账同步——原直加绕过台账会被清除口径漏计）
            EntityEffectExtensions.AddKeyword(this, keywordId, KeywordLane.Temp);
        }

        void IHasKeywords.RemoveKeyword(string keywordId)
        {
            EntityEffectExtensions.RemoveKeyword(this, keywordId);
        }

        bool IHasKeywords.HasKeyword(string keywordId)
        {
            return _keywords.Contains(keywordId);
        }

        /// <summary>
        /// 从 CardData 创建 CardWrapper
        /// </summary>
        public CardWrapper(CardData data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));

            ID = data.ID;

            // 设置接口属性
            (this as IHasSupertype).Supertype = data.Supertype;
            (this as IHasName).CardName = data.CardName;
            (this as IHasIllustration).Illustration = data.Illustration;

            // 设置可选属性
            if (data.Life.HasValue)
                (this as IHasLife).Life = data.Life.Value;
            else
                (this as IHasLife).Life = 0;

            if (data.Power.HasValue)
                (this as IHasPower).Power = data.Power.Value;
            else
                (this as IHasPower).Power = 0;
            (this as IHasStamina).Stamina = data.Supertype == Cardtype.Creature ? Math.Max(1, data.Stamina ?? 1) : 0;

            // 设置费用（前先走统一计价口：EnsureCost 刷新推导费显示缓存——直构（验证器/合成卡）与
            // 装载路径同管线；运行时支付价经 CardCostService.GetRuntimeCost 恒推导，不读本字段）
            CardCostService.EnsureCost(data);
            (this as IHasCost).Cost = data.Cost;

            // 同步内部战斗字段 — EntityEffectExtensions/handler 全部读 _power/_life/_maxLife/_baseCost，
            // 仅设接口属性会导致加载的生物血量恒为默认 1
            _power = data.Power ?? 0;
            _life = data.Life ?? 1;
            _maxLife = _life;
            // 体力（2026-12-25 定稿版）：生物卡面下限 1（旧档未填=1，满足下限；计价同口径计入属性池）；
            // 非生物恒 0——奇迹/建筑/地牌不走体力行动
            int stamina = data.Supertype == Cardtype.Creature ? Math.Max(1, data.Stamina ?? 1) : 0;
            _stamina = stamina;
            _maxStamina = stamina;
            _baseCost = ComputeBaseCost(data.Cost);

            // 设置效果列表（Editor路径使用 Effect_table，运行时由 CardEffectConverter 转换）
            (this as IHasEffects).Effects = new List<Effect_table>();

            // 初始化运行时效果列表（由 CardEffectConverter 在 PlayCard 时填充）
            _runtimeEffects = new List<IEffect>();

            // 注入关键词到 Card._keywords（与 EntityEffectExtensions 统一）——
            // 轨别=Printed（卡面本体：净化/换区都不清，三轨制定案）。
            // 不叠加定案（2026-10-08）：卡面重复同名=单份（Contains 去重，台账同轨唯一）
            foreach (var kw in data.Keywords)
            {
                if (string.IsNullOrEmpty(kw) || _keywords.Contains(kw)) continue;
                _keywords.Add(kw);
                _keywordGrants.Add(new KeywordGrant { Keyword = kw, Lane = KeywordLane.Printed });
            }
        }

        /// <summary>
        /// 获取原始数据
        /// </summary>
        public CardData GetData() => _data;

        /// <summary>本卡专属的可写数据（写时复制，2026-12-13 用户定案「变形只应是场上这个单位，而不是全部的这张卡」）。
        /// 卡组里的每份副本都包着卡表里的同一个 CardData——直接改它的效果/光环，同卡其它副本、卡组编辑器和
        /// 后面的对局都会跟着变。首次调用浅拷一份专属副本（引用字段随行：费用缓存等读数与改写前一致），
        /// 此后本卡的 GetData 读写的就是这份副本。</summary>
        internal CardData GetWritableData()
        {
            if (!_ownsData)
            {
                _data = _data.ShallowClone();
                _ownsData = true;
            }
            return _data;
        }

        // 建造已建额已删（2026-10-31 P12 改版——预付账本整体退役，进度改挂
        // 四色费用降低指示物 CostDownGray/Red/Blue/Green（Resident 换区清，ClearAll 统一口；
        // 快照经 CounterEntryDTO 可见）。实例级诉求（同名副本/跨玩家隔离）由指示物天然满足。）

        // 衍生物槽绑定（P9b 2026-10-29，卡组期绑定 → 卡实例）：效果序号（CardData.Effects
        // 下标）→ 模板卡 ID，由卡组装载器写入（DeckTokenSupport.Apply——本地 GameCore.InitGame
        // 与联机 NetRoom.StartMatch 同口）；同名副本共享同一绑定（逐实例都盖）。
        // 与 BuildPaid 同层=玩家/卡组资产不进卡数据序列化；[NonSerialized] 字段+属性形态。
        // 解析口 SummonTokenHandler.ResolveBoundTemplateId：实例绑定 → 回落原子 str（旧数据
        // 固定绑定）→ 都无 Error 空转。绑定所属卡 ID 随盖登记——变形/复制后 GetData() 换源，
        // ID 对不上即视为无绑定（回落 str），防「A 卡绑定套到变形后 B 卡效果序号上」的错配。
        [NonSerialized]
        private Dictionary<int, string> _tokenBindings;
        [NonSerialized]
        private string _tokenBindingsCardId;

        /// <summary>本实例的槽绑定表（效果序号→模板卡 ID；惰性建，只读判空用 HasTokenBindings）。</summary>
        public Dictionary<int, string> TokenBindings => _tokenBindings ??= new Dictionary<int, string>();

        /// <summary>绑定所属卡 ID（盖章时登记；GetData().ID 与之不符=绑定失效回落 str）。</summary>
        public string TokenBindingsCardId
        {
            get => _tokenBindingsCardId;
            set => _tokenBindingsCardId = value;
        }

        /// <summary>是否有可用实例绑定（有序号表且所属卡 ID 已登记非空）。</summary>
        public bool HasTokenBindings
            => _tokenBindings != null && _tokenBindings.Count > 0 && !string.IsNullOrEmpty(_tokenBindingsCardId);

        /// <summary>费用合计（int 截断）作为内部 _baseCost（用于 GetCost/ModifyCost 原语）</summary>
        private static int ComputeBaseCost(ElementCost cost)
        {
            return (int)(cost?.Total ?? 0f);
        }
    }

    /// <summary>
    /// 预定义的卡牌模板
    /// </summary>
    [Serializable]
    public class CardTemplate
    {
        [TideSerialized]
        private Cardtype _supertype;
        public Cardtype Supertype
        {
            get => _supertype;
            set => _supertype = value;
        }

        [TideSerialized]
        private string _cardName;
        public string CardName
        {
            get => _cardName;
            set => _cardName = value;
        }

        [TideSerialized]
        private string _illustration;
        public string Illustration
        {
            get => _illustration;
            set => _illustration = value;
        }

        [TideSerialized]
        private int? _defaultLife;
        public int? DefaultLife
        {
            get => _defaultLife;
            set => _defaultLife = value;
        }

        [TideSerialized]
        private int? _defaultPower;
        public int? DefaultPower
        {
            get => _defaultPower;
            set => _defaultPower = value;
        }

        [TideSerialized]
        private List<CardEffectData> _defaultEffects;
        public List<CardEffectData> DefaultEffects
        {
            get => _defaultEffects ??= new List<CardEffectData>();
            set => _defaultEffects = value;
        }

        /// <summary>
        /// 创建基础卡牌数据
        /// </summary>
        public CardData CreateCardData()
        {
            // 资格位（2026-11-06 opt-in）不带出：模板类无资格字段，衍生物按裸口径从严=无攻无守无充能。
            return new CardData
            {
                Supertype = Supertype,
                CardName = CardName,
                Illustration = Illustration,
                Life = DefaultLife,
                Power = DefaultPower,
                Effects = new List<CardEffectData>(DefaultEffects),
                Cost = new ElementCost()
            };
        }
    }
}
