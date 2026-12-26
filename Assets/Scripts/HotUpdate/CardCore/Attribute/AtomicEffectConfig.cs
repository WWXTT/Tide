using System;
using System.Collections.Generic;

namespace CardCore.Attribute
{
    /// <summary>
    /// 原子效果属性配置
    /// 对应 #Attribute.xlsm 数据表的一行
    /// Luban生成后会替换为cfg命名空间下的类
    /// </summary>
    [Serializable]
    public class AtomicEffectConfig
    {
        /// <summary>效果行序号（装载序）</summary>
        public int Id;

        /// <summary>来源表类别（2026-10-30 五分表；装载期由来源文件写入——见 AtomicEffectTable.Category* 常量）。
        /// 与文件一一对应、非 MountKinds 派生：2026-10-31 代价槽改版起，合成器「一般效果」筛选
        ///（代价原子只收一般效果行）以本字段为判定源——改行归属=挪文件，装载自动跟随。</summary>
        public int TableCategory;

        /// <summary>表首列 ID（8-hex 描述哈希——2026-09-14 原子引用化的引用键；
        /// 空=行缺失该列，不可被 AtomRef 引用）。</summary>
        public string HashId;

        /// <summary>枚举名称（对应 AtomicEffectType）</summary>
        public string EnumName;

        /// <summary>中文显示名</summary>
        public string DisplayName;

        /// <summary>效果描述模板</summary>
        public string Description;

        /// <summary>费用构成（2026-10-04 位置数组定案：下标=ManaType 枚举序号 [灰,红,蓝,绿,白,黑]，
        /// 长度=枚举成员数，扩色自动加长；计价 = 各色份额 × Value（随值缩放）；null = 不计价行）。</summary>
        public ElementCost ManaList;

        /// <summary>主色（首个非零下标色；null/全零=Gray）——UI 圆点等单色消费口。</summary>
        public ManaType PrimaryColor => ManaList?.PrimaryColor ?? ManaType.Gray;

        /// <summary>费用合计基数（各色份额之和）——原 BaseCost 的标量消费者过渡用。</summary>
        public float TotalUnitCost => ManaList?.Total ?? 0f;

        // ---- 档位对账（2026-11-10 双轨定案；2026-11-29 用户定案：Tier 降级为检测列）：
        //      数据侧计价行全显式写 ManaList——价与色的唯一权威，计价/支付/展示全走它；
        //      以下 Tier/Color 仅溯源：验证器 P9-8 用它反推应得价（价差告警）与应得色（色差 Fail），
        //      2026-11-29 起数据全量写 ManaList，正常为 null。----
        /// <summary>档位名（AtomTierConfig 同名字段，d 值名：Dm1_5/Dm1_25/Dm1/Dm0_5/D0/Dp1/Dp1_5/Dp3）
        /// ——仅当表行仍写 Tier 时非空（现行口径正常为 null，见上方注释）。</summary>
        public string Tier;

        /// <summary>生成色（AtomColorRules.For 产出的 ManaType 枚举名 Gray/Red/Blue/Green；
        /// 同 Tier，纯溯源）。</summary>
        public string Color;

        /// <summary>费用乘数（不同目标范围对费用的影响）</summary>
        public float CostMultiplier;

        /// <summary>目标种类集（**B2 2026-11-05 硬切：TargetKinds 列已删**——本字段退役删除；
        /// 2026-11-30 2.5c kinds 退场：GetTargetKindList/entry.kinds 一并删除，候选唯一走 TargetAxis）。
        /// 实例级域=AtomicEffectEntry.domain（唯一口）。</summary>

        /// <summary>域内属性过滤（逗号分隔属性 token：Damaged/Tapped/Untapped/Stealth/Power&gt;N 等）。
        /// 目标域重做 P0 契约：**只留属性 token**——声明了新语法 Domain 的行禁用类别性 token
        ///（NoRole/NotRole/Player/Living/Field——TargetAxisRules.FilterConflicts 拒）。</summary>
        public string TargetFilter;

        /// <summary>目标域声明（目标域重做 P0·docs/目标域契约.md）：**新选择器语法是唯一合法形态**
        ///（domain := selector (";" selector)*；selector := region (":" category)*）——合法即产轴
        ///（converter→TargetAxis→TargetAxisResolver）。旧 EffectDomain 词表 token=迁移未完成（红）；
        /// 2026-11-30 2.5c 起 kinds 回落路径已删。空=无目标要求（无目标行）。</summary>
        public string Domain;

        // ---- 参照域三列（2026-11-08 目标选择重构 §2.1）：仅分段原子（活体炸弹/护甲）声明，其余行留空 ----
        /// <summary>参照域声明：复用 Domain 同一套选择器文法；与 Domain 各自独立产轴
        ///（converter→ReferenceAxis；entry.kinds 已随 2026-11-30 kinds 退场删除）。</summary>
        public string RefDomain;

        /// <summary>参照侧属性过滤（2026-11-08 护盾猛击参照化）：逗号分隔属性 token
        ///（Armored/Damaged/…，同 TargetFilter 词表）——挂在参照轴上随候选解析生效。
        /// RefDomain 表结构、RefFilter 表状态：护盾猛击「具有护甲的己方单位」=两者合取。</summary>
        public string RefFilter;

        /// <summary>参照收集时机：Cast=声明期选（取消参照=撤销发动）；Resolve=结算期问；
        /// Auto=不弹窗自动取。string 存枚举名（表列直通；装载校验口=AtomicEffectTable.BuildConfig）。</summary>
        public string RefPick;

        /// <summary>参照候选为空是否空转（当前行为=true）。bool 列——xlsm 回导可能变 0/1 或
        /// "true"/"false"，Newtonsoft 绑定 bool 天然兼容三态。缺省 true。</summary>
        public bool RefRequired = true;

        /// <summary>极性（2026-09-10 定案）：-1=对对手释放**有害**（伤害/削弱类——原注释误写「有益」，
        /// 2026-12-01 修正；效果栏自然语义=有害锁对方，代价栏按受益方反面锁己方）；+1=对己方释放有益（治疗/增益类）；
        /// 0=中性。表级列（EffectType 固有语义，实例不可覆盖）。配合轴侧别（EffectDomainResolver.AxisSide——
        /// 原 TargetKind 域侧别已随 2026-11-30 kinds 退场删除）做错边折价（CostDerivation）。</summary>
        public float Polarity;

        /// <summary>可装载范围（2026-09-11 定案；2026-10-06 中文化）：CSV MountKind **中文名**
        ///（入效果栏/关键词/指示物/分支奖励/随机幅度/连接光环/系统/引擎主干/规则光环，
        /// 解析双轨兼容序号）。空 = 未声明兜底不限。显性化装载位，
        /// 取代用 TargetKinds 反推主动/关键词/指示物的隐式口径。</summary>
        public string MountKinds;

        /// <summary>默认触发时机（仅对触发式效果有效）</summary>
        public string DefaultTriggerTiming;

        /// <summary>默认发动条件（逗号分隔）</summary>
        public string DefaultConditions;

        // Stackable（是否可叠加）字段已删（2026-10-31 指示物定案）：指示物默认恒可叠加，
        // 无非叠加档、零读者——叠加不再作为效果文本/配置面描述。

        /// <summary>结算优先级（0-100，值越高越先结算）</summary>
        public int Priority;

        /// <summary>效果标签（逗号分隔；2026-10-06 中文化——产出族词表：伤害产出族/宣言产出族/
        /// 预言产出族/诅咒产出族；2026-12-26 五改起关键词行另须写唯一档位标签「1档/2档/3档」，
        /// 由 KeywordThreshold 解析为属性点预算；表色由加载器追加中文色名）</summary>
        public string Tags;

        /// <summary>门槛语义 id（2026-10-23 有限分支入表）：仅 MountKinds 含「有限分支」位的门槛行有意义
        ///（如 LifeBelowOpp）——目录（ComposerCatalog.SituationGates）与预算（BuildGatePremium）的派生源；
        /// 判定谓词仍由 BranchConditionEvaluator 代码注册。其余行 null。</summary>
        public string GateId;

        /// <summary>门槛奖励锚价上限（2026-10-23 有限分支入表）：门槛行 Then 奖励的放置上限（灰）；
        /// 其余行 0（无门槛语义）。</summary>
        public int Budget;

        /// <summary>可选触发时机（逗号分隔的 TriggerTiming 枚举名，空表示无触发配置）</summary>
        public string AvailableTriggerTimings;

        /// <summary>关联效果枚举名（逗号分隔，常搭配出现的效果）</summary>
        public string RelatedEffects;

        /// <summary>设计备注</summary>
        public string Notes;

        /// <summary>特殊声明（2026-10-31 阶段B 表「特殊」列）：文案没说、但引擎实际这么做的规则
        ///（中文短句）——纯展示层追加（AtomText.RenderCore 单点，合成器效果描述/卡面 tooltip 共用），
        /// 不改 DisplayName 模板、不改行 ID。**2026-11-05 起 ID 冻结**，可随意改模板：ID 不再随文本漂移，
        /// 文本哈希退为 TextHash 列只做查重/漂移检测（见 Config/atom_id_ledger.py）。</summary>
        public string Special;

        /// <summary>实例级字符串参数声明（2026-10-31 阶段B 表「参数」列）：本行实例需要什么 str。
        /// None=不需要；CardRef=引用卡 ID（装载期须在卡库解析到该卡）；EffectRef=引用效果库条目 id
        ///（2026-11-06 附加诅咒/祝福载荷效果化：附加诅咒→极性 −1 效果、附加祝福→极性 +1 效果，
        /// 须为主动效果——资格单源 EffectEligibility.CursePayloadRejectReason）；CardName=宣言卡名；
        /// Dimension=「维度:值」编码。装载校验口=CardLoader.ValidateAtomParams（空 str 报错点名行名，
        /// 不再静默空转/退回默认档）。</summary>
        public AtomicParamKind Param;

        /// <summary>
        /// 获取关联效果类型列表
        /// </summary>
        public List<string> GetRelatedEffectList()
        {
            if (string.IsNullOrEmpty(RelatedEffects)) return new List<string>();
            var list = new List<string>();
            foreach (var s in RelatedEffects.Split(','))
            {
                var trimmed = s.Trim();
                if (!string.IsNullOrEmpty(trimmed)) list.Add(trimmed);
            }
            return list;
        }

        /// <summary>
        /// 获取标签列表
        /// </summary>
        public List<string> GetTagList()
        {
            if (string.IsNullOrEmpty(Tags)) return new List<string>();
            var list = new List<string>();
            foreach (var s in Tags.Split(','))
            {
                var trimmed = s.Trim();
                if (!string.IsNullOrEmpty(trimmed)) list.Add(trimmed);
            }
            return list;
        }

        /// <summary>
        /// 获取可选触发时机列表
        /// </summary>
        public List<string> GetAvailableTriggerTimingList()
        {
            if (string.IsNullOrEmpty(AvailableTriggerTimings)) return new List<string>();
            var list = new List<string>();
            foreach (var s in AvailableTriggerTimings.Split(','))
            {
                var trimmed = s.Trim();
                if (!string.IsNullOrEmpty(trimmed)) list.Add(trimmed);
            }
            return list;
        }


        /// <summary>行模板是否写目标名词占位（{target}）——模板决定「这个原子有没有可指名的目标」。</summary>
        public bool HasTargetNoun
            => !string.IsNullOrEmpty(Description)
               && Description.IndexOf("{target}", StringComparison.Ordinal) >= 0;

        /// <summary>「域内单目标」行（2026-11-15 用户定案）：**声明了目标域（Domain）但模板不含 {target}**
        /// ——默认从目标域中取 1 个目标（目标由域隐含，不写名词占位）；目标数量档恒 1、不开「动态」档，
        /// 计价不吃数量档（防「数量档 × value」重复收费，如「弃掉{value}张手牌」）。
        /// **无 Domain 且无 {target} 的行不属此类**——沿用代码内既有默认目标（抽牌/检索等 handler 自结算）。
        /// 消费口三处同判（单源）：CardEffectConverter（装载收口 count=1）/
        /// CostDerivation.QuantityFactor（数量档恒 1）/ EffectComposerScreen.Slots（合成器 pinCountOne）。</summary>
        public bool IsSingleTargetRow => !string.IsNullOrEmpty(Domain) && !HasTargetNoun;


    }

    /// <summary>原子行实例级字符串参数声明（2026-10-31 阶段B 表「参数」列）：
    /// None=不需要 str；CardRef=引用卡 ID；EffectRef=引用效果库条目 id（2026-11-06 附加诅咒/祝福
    /// 载荷效果化——装载期按 EffectsLibrary 解析+资格过滤）；CardName=宣言卡名；Dimension=维度:值 编码。
    /// 缺省（表内不写键）= None。</summary>
    public enum AtomicParamKind
    {
        None,
        CardRef,
        EffectRef,
        CardName,
        Dimension,
    }

    #region 属性枚举定义

    // EffectTargetType / EffectTargetScope 已删除（2026-09-10 目标域模型）：
    // 取代者 = 域声明 Domain→TargetAxis 轴（Effects/TargetAxis.cs）+ 组合层 SelectionMode
    //（原二取代者 TargetKind 序号集已随 2026-11-30 kinds 退场二次退役）。
    // 旧→新迁移映射见 Config/m1_schema_migration.py 与 Config/target_kinds_review.csv。

    // 效果持续时间类型 EffectDurationType 已删除：
    // 与运行时 DurationType（Enums/Zones.cs）合并为单一真相源，
    // 消除 CardEffectConverter 曾以 int 强转跨枚举导致的错位映射
    // （旧表侧 Permanent=4 会被误转为运行时 WhileCondition=4）。
    // 旧 JSON 里的表侧枚举名经 AtomicEffectTable.ParseDurationType 别名归一。

    // EffectTier 三分类枚举已删除（2026-09-10：零消费——关键词认 Grant 前缀、指示物认 CounterRules spec、合成编辑性不看档）。

    #endregion
}
