using System;
using System.Linq;

namespace CardCore
{
    /// <summary>
    /// 可装载范围（2026-09-11 定案；2026-10-05 两槽改版全量重排）。
    /// 原子表 MountKinds 列（CSV 多选，同 TargetKinds 惯例）。
    ///
    /// 2026-10-07 晚「可以→仅可」全面转换（语义由可并集白名单转为分类位）：
    /// - 删值 ActiveEffect（入效果栏）：主干资格改派生（ComposerCatalog.CanBeTrunkRow——
    ///   非规则光环∪非仅连接光环；引擎行走 EngineTrunk 位；系统/攻守行有资格但被库过滤隐藏）。
    /// - 删值 BranchReward（分支奖励）：奖励资格改派生（CanBeRewardRow=派生主干资格∩非引擎行，
    ///   预算/可逆转过滤照旧——84 行声明全删，行为等价）。
    /// - RandomMount（随机幅度）语义翻转为 NoRandom（不可随机）黑名单：
    ///   含 {value} 的原子默认可随机（数值随机滑条），标此位禁随机；无 {value} 模板天然无滑条。
    /// - 守护/坚韧曾收为仅连接光环——2026-10-08 双双退出：坚韧指示物化（ToughnessCounter）、
    ///   守护改配对制关键词（位 7 拉黑）；关键词行=印刷/效果栏授予与光环条目两条通道。
    /// 2026-10-31 墓碑清理：原「位 7 仅可作为连接光环」与「位 9 主动发动」两处历史空洞已删，
    /// 余位紧凑重排为 0..9；2026-11-29 追加位 10 NoCompose（不可组合——显式替代「无 Domain 即不可组合」
    /// 的懒判据）。表数据 MountKinds 列一律写中文名，数字轨仅验证器夹具兼容——
    /// 全仓无存量数字依赖（2026-10-31 已核 JSON/教程表）。
    /// 关键词默认可作连接光环（位 7 黑名单拉黑，名单在表）/ 位 3 可以作为连接光环=
    /// 一般效果行光环化源（属性增加/减少，属性条目表驱动来源）；
    /// 指示物与一般效果（未标位 3）不可（CanMountAsAura 统一判定）。
    /// </summary>
    public enum MountKind
    {
        /// <summary>关键词行（仅可）：卡面印刷+授予双通道，目标侧仅生物（表行 TargetFilter=NoRole 表达）；
        /// 授予形态入效果栏由派生主干资格承载，落槽域=行默认域（entry 不写 kinds/domain，2026-11-07 起）。
        /// 关键词**默认可作连接光环**（ComposerCatalog.CanMountAsAura），
        /// 黑名单走位 7（名单在表：守护/再生/绝缘体——与光环 live-query 持续语义冲突）。</summary>
        Keyword = 0,
        /// <summary>指示物行（2026-10-07 与关键词同型定案）：赋予形态落槽=行默认域按极性定侧
        ///（2026-11-08 与关键词同口径，{1..8}「任意卡」旧存储态退役；2026-12-02 起 dd-domain 只读、
        /// 不写 entry.domain）；
        /// 持续与计价由指示物规格（CounterSpec）承载，效果级持续档不生效。</summary>
        Counter = 1,
        /// <summary>不可随机（黑名单）：标此位的行禁数值随机；未标且描述含 {value} 的行默认可随机。</summary>
        NoRandom = 2,
        /// <summary>可以作为连接光环（一般效果行的**光环化源**标记，2026-10-07 深夜定案）：属性增加/
        /// 属性减少两行声明此位（自指示物类重分类）——光环模式属性条目的来源（RefreshAuraLibrary 表驱动）。
        /// 设置攻击力/设置生命值/设置费用=纯系统行不标；关键词行不声明此位（默认可，拉黑走位 7）。</summary>
        LinkAura = 3,
        /// <summary>系统内部用：声明该位的行**移出玩家合成器全部选择面**
        /// （效果合成器原子库/分类、卡合成器代价候选）——引擎执行/计价代表原子/装载照常运转。
        /// 首批：修改攻击力/修改生命值/修改费用（数值修改原语，系统侧计价与运行时消费）。</summary>
        SystemInternal = 4,
        /// <summary>引擎主干行：引擎行（倒计时/运势/拼抢/死亡计数/元素充盈/团结/附加诅咒/附加祝福）的填充资格位
        /// ——填入槽即自由分支（无 gate-row，直接引擎参数+奖励槽）；行为条件载体：
        /// 零锚价、零域、不入主序列执行、无处理器。与效果栏主干互斥由派生谓词保证（引擎行不作 Then 奖励）。</summary>
        EngineTrunk = 5,
        /// <summary>规则光环族：仪典行统一标记（仅可作为规则光环——光环模式库与形态识别 IsRuleAuraRow 读此位）；
        /// 走 steps 原子步（ModifyGameRule），不占连接位、无箭头。</summary>
        RuleAura = 6,
        /// <summary>不可作为连接光环（黑名单，2026-10-07 晚定案；名单随指示物化持续刷新）：
        /// 声明此位 = 永不可作光环条目（CanMountAsAura 一票否决）。名单在表不在代码——
        /// 现值：守护（配对制弹选目标）/再生/绝缘体。
    /// 潜行/圣盾（2026-10-08）、法术护盾（2026-10-09）已指示物化退出关键词族（复生 2026-12-26 已整链删除），
        /// 不再经本位拉黑；无实体（2026-11-02 指示物化）2026-12-03 更名巨构+新无实体双双关键词化
        /// 回关键词表（行未声明本位，同剧毒/绝缘体现行口径）；隐密无移除口=持续型，不拉黑（默认可）。</summary>
        NoLinkAura = 7,
        /// <summary>有限分支门槛行（2026-10-23 入表定案）：原子表门槛行的身份/挂载/预算位——
        /// 表行承载身份（GateId）、挂载（本位）、预算（Budget 列），目录与预算由表派生
        /// （ComposerCatalog.SituationGates / CostDerivationService.BuildGatePremium）；
        /// 判定谓词仍由 BranchConditionEvaluator 代码注册。挂本位的行不作主干/奖励
        /// （CanBeTrunkRow/CanBeRewardRow 排除），不挂处理器、不入主序列执行。</summary>
        SituationGate = 8,
        /// <summary>动态费用行（2026-10-24 定案）：费用在结算时按局内动态情况决定——现值临摹/变形赋予
        ///（补差=max(0, 变形后声明费总点−变形前声明费总点)，挂被变形卡的主动发动，MorphSystem.Surcharge）。
        /// 挂本位 = **不可作 Then 奖励**（CanBeRewardRow 排除——奖励入价锚定在构筑期，动态费用无法锚定）；
        /// 主干资格不受影响（主动/触发照旧；本位只约束奖励挂载，不改发动方式）。
        /// 2026-10-31 召唤衍生物曾入列；2026-11-18 退出（引用卡填入后费用即定，不再属动态费用）。
        /// 2026-11-20 兼任「直接引用专属」标记：模拟/变形自「系统」位摘除后，组合排除改挂本位——
        /// 效果合成器库整库隐藏（ComposerCatalog.IsDirectReferenceOnlyRow），不参与组合；
        /// 资格/装载/执行照旧（CanBeTrunkRow 保留、卡直接引用与卡组合界面绑定引用卡不变）。</summary>
        DynamicCost = 9,
        /// <summary>不可组合（2026-11-29 用户定案：把「是否存在 Domain」的懒判据换成显式位）：
        /// 标此位 = **不参与效果组合**——合成器原子库/代价候选/奖励资格全排除，`CanBeTrunkRow/
        /// CanBeRewardRow` 恒 false；引擎执行/装载/卡直接引用照旧（与 SystemInternal 的分工：
        /// SystemInternal=系统内部用、移出全部选择面；本位置=可执行但明确不许组合）。
        /// 2026-11-29 首批：系统七行（攻击/守卫/设置攻血费/宣判/展示）+ 牺牲/蛰伏 + 额外回合/
        /// 跳过回合×3；**召唤衍生物不挂本位**——作为普通无域原子可组合/可引用/可奖励，
        /// 仅因无目标参数不可作代价（2026-11-29 用户定案）。</summary>
        NoCompose = 10,
        /// <summary>仅并列位（2026-12-02 用户定案）：免疫类声明原子（效果的发动/执行不会被无效）——
        /// **只能作为并列槽 2**与主效果并排；合成器库只在并列形态、选中第二槽时列出；
        /// 不入分支主干/Then 奖励/光环（CanBeRewardRow/CanMountAsAura 排除）。</summary>
        ParallelOnly = 11,
        /// 2026-11-18 墓碑清理：NoWhole（不可全体，P2-1 2026-11-04）位退役——数量=全部档的
        /// 区分点改由**有无 Domain** 承担（无域行轴空恒收 1；有域行按域走 AllowsAllTarget），
        /// 表列与消费口（CardEffectConverter/EffectComposerScreen）已全删。
        /// （2026-11-29 补注：组合资格已改由位 10 NoCompose 承担——本段的「有无 Domain」只用于
        ///  数量档判定，不再作组合资格的分水岭。）
    }

    /// <summary>MountKinds CSV 解析/判定辅助（AtomicEffectTable 与装载校验共用）。</summary>
    public static class MountKindExtensions
    {
        /// <summary>成员中文名（2026-10-06 表列中文化定案：原子表开放给玩家，MountKinds 列写中文 CSV；
        /// 下标=枚举序，与枚举成员一一对应，**不得留空串/已删项占位**——新增成员尾部追加）。</summary>
        private static readonly string[] ZhNames =
        {
            "关键词",   // 0 Keyword
            "指示物",   // 1 Counter
            "不可随机", // 2 NoRandom（2026-10-07 自「随机幅度」翻转）
            "可以作为连接光环", // 3 LinkAura（2026-10-07 晚自「连接光环」改名——多通道之一）
            "系统",     // 4 SystemInternal
            "引擎主干", // 5 EngineTrunk
            "范围光环", // 6 RuleAura（2026-12-03 去场地化改名——原「场地光环/规则光环」；ParseCsv 兼容旧名）
            "不可作为连接光环", // 7 NoLinkAura（2026-10-07 晚：消耗型关键词黑名单）
            "有限分支", // 8 SituationGate（2026-10-23 入表——门槛行身份/挂载/预算位）
            "动态费用", // 9 DynamicCost（2026-10-24——不可作 Then 奖励；2026-11-20 兼任直接引用专属·组合库隐藏）
            "不可组合", // 10 NoCompose（2026-11-29——显式禁组合；替代「无 Domain = 不可组合」懒判据）
            "仅并列",   // 11 ParallelOnly（2026-12-02——免疫原子：只作并列槽 2）
        };

        /// <summary>成员中文名（越界回退枚举名）。</summary>
        public static string ZhNameOf(MountKind kind)
        {
            int i = (int)kind;
            return i >= 0 && i < ZhNames.Length ? ZhNames[i] : kind.ToString();
        }

        /// <summary>枚举集 → 中文 CSV（升序去重，兜底字面量/展示用；持久哈希口径仍走数字）。</summary>
        public static string ZhCsv(System.Collections.Generic.IEnumerable<MountKind> kinds)
            => kinds == null ? "" : string.Join(",",
                kinds.Distinct().OrderBy(k => k).Select(ZhNameOf));

        /// <summary>解析 CSV（双轨：中文优先，序号数字回退——表数据为中文，数字轨供
        /// 验证器夹具/过渡数据兼容）。"关键词,可以作为连接光环" 或 "0,3" → {Keyword, LinkAura}；
        /// 空串=空集=普通行（无特殊位，主干/奖励资格走派生），消费方自行兜底。</summary>
        public static System.Collections.Generic.HashSet<MountKind> ParseCsv(string csv)
        {
            var set = new System.Collections.Generic.HashSet<MountKind>();
            if (string.IsNullOrEmpty(csv)) return set;
            foreach (var tok in csv.Split(','))
            {
                var t = tok.Trim();
                if (t.Length == 0) continue;
                if (t == "规则光环" || t == "场地光环") { set.Add(MountKind.RuleAura); continue; } // 旧名兼容（2026-12-03 去场地化前的表数据/夹具）
                int zh = System.Array.IndexOf(ZhNames, t);
                if (zh >= 0 && Enum.IsDefined(typeof(MountKind), zh))
                {
                    set.Add((MountKind)zh);
                    continue;
                }
                if (int.TryParse(t, out int v) && Enum.IsDefined(typeof(MountKind), v))
                    set.Add((MountKind)v);
            }
            return set;
        }
    }
}
