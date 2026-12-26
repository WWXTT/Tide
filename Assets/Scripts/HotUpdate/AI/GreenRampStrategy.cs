using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI
{
    /// <summary>
    /// 翠绿 AI（口径基准=docs/绿预组策略执行.md，2026-11-30）：
    /// **2026-12-26 第 1 组（最新）：归根（C_60D27A90）/回收 卡、回收/洗回原子及对应教学数据已整链删除。**
    /// 本策略保留供绿套重做，所有 NameReturn/NameRecycle 判据均指向墓碑哨兵、不再命中任何现行卡；
    /// 以下原「牺牲→归根」口径仅作历史说明，现行执行会回落普通权重出牌。
    /// **2026-12-25 定稿版：角色技能系统已整链移除**——本策略原以英雄技能「牺牲」（0 费、每回合一次、
    /// 每献 1 张 +1 临时灰）为循环引擎（献池地 → 归根回手 → 重铺 → 阿格洛斯）。技能退役后卡组内**没有任何
    /// 牺牲手段**（「牺牲」C_AC7FC01F 仍在教学卡表，但不在翠绿预组 cardIds 里），因此：
    ///   · WantHeroSkill / SkillBeforeCards 及 Judgments 里的 Force/Allow/OnActivated/HeroSkillTargets/
    ///     HeroSkillTargetCap 六个 override 同批删除；SimpleAI 不再有技能动作源；
    ///   · 固定线（FixedLines）里的「献」步由 `_t2Sacrificed/_t4Sacrificed/_loopSacrificedThisTurn` 等
    ///     进度位放行——这些位原由 OnHeroSkillActivated 置位，现**无写入方（恒 false）**，固定线走到
    ///     「献」步即 return null 回落权重出牌；「献后」分支（归根/回铺/阿格洛斯固定序）不可达。
    ///     线路与进度位原样保留，等牺牲以何种形态回归（卡组/规则侧决定）后重接，不在本次改动里猜。
    ///   · 归根（RecoverToHand）2026-12-25 起从**除外区**回手（弃牌/死亡/结算完的法术全部进除外区），
    ///     本策略/ GreenPlan / 执行器里原读 Zone.Graveyard 的判据同批改读 Zone.Exile，方法名沿用。
    /// **启动项固定 + 启动后权重**（T 编号 = 全局回合刻度：先手 = TurnNumber，后手 = TurnNumber-1；
    /// T2/T4 = 后手全局 2/4 = 各自第 1/2 次行动；先手对应全局 1/3）：
    ///   · T2（tScale 1）：落 2 地 → 小精灵×2（各 −2 沃土）→ 牺牲 2 小精灵（2 彩）→ 沃土（6−4=2，2 彩付）
    ///     → 地 4；只献小精灵，不献地。
    ///   · T4（tScale 3）：落 2 地 → 沃土#2（6 费）→ 全献 8 地（8 彩）→ 归根（6，余 2 彩）→ 回收 12。
    ///     T4 手牌 3 未知必须是 2 地 + 1 沃土；否则不走固定 T4，转权重。
    ///   · 启动后：按权重 + 费用范围，不固定步骤；地牌目标 11 起步；沃土=成长+抽牌（6/2 费，+2 地，
    ///     拉 2 张进池；没 key 就继续打沃土把牌库塞进地池）。
    ///   · T5 及之后：旧循环形状保留（牺牲 → 归根 → 重铺 → 阿格洛斯），张数/目标按费用与权重。
    /// 绑定硬规则：没有归根不牺牲（最终发动入口执行）；归根每回合 ≤1 张且在牺牲后。
    /// 卡组（60，翠绿.json）：小精灵×19 / 沃土×19 / 归根×11 / 系命者·阿格洛斯×11；
    /// 预组不再带 skillCardId（2026-12-25 删；上三条线是技能退役前的历史口径，保留作重接时的规格）。
    /// 地牌上限 16（11 起步 + 沃土抽牌继续涨）。
    /// </summary>
    public sealed partial class GreenRampStrategy : AiStrategy
    {
        // v24（2026-12-01 P2）：卡名常量与纯状态判据下沉到 GreenPlan 共享单源（观测 g[100..107]、v25 起 g[102..109] /
        // LAE 铺地折叠与 option 行 / driver keepLabels 与本策略共用同一份）；此处改为引用，值不变。
        private const string NameSpirit = GreenPlan.NameSpirit;
        private const string NameSprout = GreenPlan.NameSprout;
        private const string NameBloom = GreenPlan.NameBloom;
        private const string NameReturn = GreenPlan.NameReturn;
        private const string NameRecycle = GreenPlan.NameRecycle;
        private const string NameSeal = GreenPlan.NameSeal;
        private const string NameWitheredGuard = GreenPlan.NameWitheredGuard;
        private const string NameEraseLand = GreenPlan.NameEraseLand;
        private const string NamePanther = GreenPlan.NamePanther;
        private const string NameVeil = GreenPlan.NameVeil;
        private const string NameBeast = GreenPlan.NameBeast;
        private const string NameBattleNest = GreenPlan.NameBattleNest;
        private const string NameLifelinkNest = GreenPlan.NameLifelinkNest;
        private const string NameWorkerNest = GreenPlan.NameWorkerNest;

    // 2026-11-16 固定序状态：T3 只下 1 只小精灵 + 1 张沃土；T5 只打 1 张沃土再牺牲。
    // 2026-12-25：下列 *Sacrificed* / LoopT5PostSacrifice / T7PostSacrifice / _loopSacrificeTurn 等
    // 「已献」进度位的唯一写入方 OnHeroSkillActivated 已随英雄技能删除——现在恒 false、按回合复位照旧；
    // 读它们的「献后」分支（FixedLines 的归根/回铺/阿格洛斯固定序、LandDiscard 的献后放开铺地）
    // 不可达。保留只为牺牲回归后重接；重接时必须重新核对这些位的置位时点。
    // 进度状态全部是实例字段（2026-12-13 用户定案修绿镜像共用）：主题策略每次取用都是独立实例
        // （AiStrategy.GreenRamp 取用口），镜像局两座各持一份。下面标「曾为 static」的 6 个字段此前跨实例
        // 共享——镜像局/先后局互相串状态。仅 _statGameSeq（进程级局序号）与 UseOptionExecutor（实验开关）
        // 仍为 static。
    private int _loopT3Turn = -1;
    private bool _loopT3Spirit;
    private int _loopT5Turn = -1;
    private bool _loopT5Bloom;
    private bool _loopT5Sacrificed;
    private bool LoopT5PostSacrifice; // T5 牺牲后：允许把沃土/小精灵也铺成地，只留 1 张归根（曾为 static，2026-12-13 改实例；2026-12-25 起无写入方）
    private bool _loopSacrificedThisTurn;
    private int _loopSacrificeTurn = -1; // 2026-12-25 起无写入方
    private bool _t7RefreshAgros;
    private bool T7PostSacrifice; // T7+ 牺牲后：允许铺地/留一张守卫（曾为 static，2026-12-13 改实例；2026-12-25 起无写入方）
        private bool _t5AgrosCast;
        private bool _t1SpiritCast;
        private bool _t3SpiritCast;
        private bool _t3BloomCast;
        // 2026-12-05：**持久段完成位**（跨回合保留，只在开新局清）——交棒掩码 128/256/512/1024 读它。
        // 旧实现读 `_t1SpiritCast/_t3SpiritCast/_t3BloomCast`：前两个从未赋值、且 `_t2SpiritsCast/_t4BloomCast`
        // 每回合开始时被重置 → 128/256/512/1024 四个位在交棒时恒 0，key 过滤名存实亡。
        private bool _segT1Done, _segT2Done, _segT3Done, _segT4Done;
    // 2026-11-30 启动项状态：T2 两只小精灵 / T4 沃土#2 / T4 8 地已献
    private bool _t2SpiritsCast;
    private bool _t2Sacrificed; // 2026-12-25 起无写入方（原由 OnHeroSkillActivated 置位）
    private bool _t4BloomCast;
    private bool _t4Sacrificed; // 2026-12-25 起无写入方（同上）
        private bool _t4LockSprites; // T4 献完 8 地后：2 小精灵锁在手牌，不铺地/不被权重打出（曾为 static，2026-12-13 改实例）
        private int _t4LandCap = 8;  // T4 地数封顶：归根后 8（等沃土#3 的 +2 凑到 10），沃土#3 结算后 10
                                    // 2026-12-04 试：7→8（后手 T6 要 11 池才够 15 费，9 地收尾时 T6 只有 10 池）
        private bool _t6KeyOk; // T6 key 在回合开始锁存（成长打掉一张沃土后不再重查）
        private int _t6Step;   // T6 固定步：0 沃土，1 小精灵×2，2 牺牲闸，3 归根，4 阿格洛斯
        private bool T4KeepAgros; // T4 回收后留 1 张阿格洛斯给 T5（曾为 static，与 T7PostSacrifice 同模式；2026-12-13 改实例）
        private bool _returnUsedThisTurn; // 本回合归根已打：减费落点共享序（GreenPlan.OrderCostDownTargets，经 OrderTargetCandidates 入参传入）据此切落点（曾为 static，2026-12-13 改实例）
        private int _lastRawTurn = 1; // 上一拍看到的原始回合号：新局回退到 1 时用来重置固定步
        private static int CoreTurn(GameCore core) => core?.TurnEngine?.TurnNumber ?? 0;
        private static int _statGameSeq; // 进程级局序号（统计行 game=N）：保持 static。镜像局两座各见到自己的 turn=1、各自 +1——后手座行号顺延（2026-12-13 修镜像共用后才有后手的行）

        // ===== 2026-12-04 晚：交棒前置条件（用户口径「T1/T3 已正常完成」）的只读出口 =====
        // 前缀脚本的固定段是否真的走完——掩码不能只看「T5 手里有 key」，还要看前两段是否按线完成。
        /// <summary>先手 T1 线（落 1 地 → 小精灵×2 → 牺牲 1 只）已完成：两只精灵都打出（持久位）。</summary>
        public bool SegT1Done => _segT1Done;
        /// <summary>先手 T3 线（沃土#2 → 精灵 → 献 → 归根 → 铺 5 地 → 沃土#3）已完成：沃土#3 打出（持久位）。
        /// 2026-12-04 晚起尾段不打精灵（沃土#3 全价 6 = 5 地 + 1 彩）；无第 3 只精灵时才用 2 精灵 −4 回退。</summary>
        public bool SegT3Done => _segT3Done;
        /// <summary>后手 T2 线（落 2 地 → 精灵×2 → 献 2 只 → 沃土）已完成：沃土打出（持久位）。</summary>
        public bool SegT2Done => _segT2Done;
        /// <summary>后手 T4 线（沃土#2 → 献 8 地 → 归根 → 重铺 8 → 沃土#3）已完成：沃土#3 打出（持久位）。</summary>
        public bool SegT4Done => _segT4Done;
        // 固定计划执行步（ForcePlayCard）：T1/T3/T5 按序插队，计划外交给原评分。
        private int _fixedTurn = -1;
        private int _fixedStep;

        // A 方案上限实验（2026-12-02）：true=脚本照常判固定段时机，闸过即整段改走
        // GreenOptionExecutor mode 1/2/3（默认 false=纯脚本，行为零变化）。
        public static bool UseOptionExecutor;
        private bool _optionApplied; // 本回合 option 已**成功**（封本回合脚本固定步与牺牲插入）
    private bool _optionTried;   // 本回合 option 已**尝试过**（成败都不重试——原防技能横置后二次进段报 norow）
        private bool _payoffPending; // v16 两段式：Payoff Setup 已成功，兑现点（CastPayoff）逐拍重试中
        private bool _payoffFailLogged; // 兑现点首拍失败已记日志（防逐拍刷屏）

        /// <summary>核心组件（全取抹除 + 虚化 + 暗影豹 + 两张母巢）——不当土地烧掉。
        /// v24 起真源=GreenPlan.CoreNames（2026-11-15 修 bug 史实：荒原猎兽此前不在核心件里
        /// → 会被 PlayLands 当土地铺掉，手牌里永远留不住）。</summary>
        private static readonly HashSet<string> CoreNames = GreenPlan.CoreNames;

        private static readonly HashSet<string> EraseNames = new HashSet<string> { NameEraseLand };

        /// <summary>成长引擎：前期能打就打。</summary>
        private static readonly HashSet<string> RampNames = new HashSet<string> { NameSprout, NameBloom };

        /// <summary>地牌门槛（门=操控地数量≥9；9 地后减费/护甲门开启，也是**虚化 9 费保命线**）。</summary>
        private const int GateLands = 9;
        /// <summary>阿格洛斯总费 15（灰10+红2+绿3；2 小精灵减绿后 12）。v24 起真源=GreenPlan。</summary>
        private const int PantherMinTotal = GreenPlan.PantherMinTotal;
        /// <summary>地牌目标：**11 地起步**（2026-11-30 用户口径；旧 20 作废）。之后靠沃土抽牌可继续涨，
        /// 上限 LandMidCap=16。v24 起真源=GreenPlan。</summary>
        private const int LandTarget = GreenPlan.LandTarget;
        /// <summary>早期补地窗口（2026-11-14 定案）：6 费之前除了成长，也允许拿手牌补地。</summary>
        private const int EarlyLandDump = 6;
        /// <summary>手牌铺地上限（2026-11-15 用户口径「轮转」）：牺牲会腾出地牌槽，腾出后要立刻用**手牌**
        /// 补一块回来（一张地出两份费）；这套牌一路铺到 12 地才停手牌铺地，之后全靠成长。
        /// 12 之后手牌只用来打成长/回收，不再当土地烧。</summary>
        private const int LandMidCap = GreenPlan.LandMidCap; // 11 起步 + 沃土抽牌继续涨；上限 16（v24 真源=GreenPlan）
        /// <summary>6 地之前**每回合必须用手牌把地铺满**（2026-11-15 用户口径：这是运转的地基；
        /// 地数不够 3 块以上，沃土 6 费根本开不出来）。</summary>
        private const int EarlyFill = 6;

    public override string Key => "green";
    public override string DisplayName => "绿慢速";

    // ======================================== 技能：牺牲（已退役 2026-12-25） ========================================
    // WantHeroSkill / SkillBeforeCards 两个 override 已随角色技能系统删除（原「牺牲=任意数量己方单位/地牌
    // 送墓、每张 +1 临时灰」的三种时机：救核心/轮转补费/槽满腾位——现无技能动作源，见类头注）。

        /// <summary>攻击目标（2026-11-15 用户口径）：**系命单位只打「护甲吃不满」的目标**——
        /// 否则伤害全被护甲吃掉，一点血都吸不到。优先打脸（角色没护甲时），其次挑护甲 &lt; 攻击力的生物。</summary>
        public override Entity PickAttackTarget(GameCore core, Player me, Card unit, Player opp)
        {
            if (unit == null || opp == null) return base.PickAttackTarget(core, me, unit, opp);
            // 阿格洛斯走通用解场：能解的生物优先，不再用旧的“系命优先打脸”覆盖。
            if (NameOf(unit) == NamePanther) return base.PickAttackTarget(core, me, unit, opp);
            var combat = core.CombatSystem;
            if (unit.HasKeyword(KeywordRules.Lifelink))
            {
                int power = core.LayerEngine.CalculatePower(unit);
                int oppArmor = opp.GetEffectiveCounterCount(KeywordRules.ArmorCounter)
                               + opp.GetEffectiveCounterCount(KeywordRules.TempArmorCounter); // 2026-12-03：临时护甲同吸收，一并计入
                if (oppArmor < power && combat.CanAttackTarget(unit, opp, me)) return opp;
                Entity best = null;
                int bestHeal = 0;
                foreach (var c in core.ZoneManager.GetCards(opp, Zone.Battlefield) ?? new List<Card>())
                {
                    if (c == null || !c.IsAlive || !c.IsLivingUnit()) continue;
                    if (!combat.CanAttackTarget(unit, c, me)) continue;
                    int armor = c.GetEffectiveCounterCount(KeywordRules.ArmorCounter)
                                + c.GetEffectiveCounterCount(KeywordRules.TempArmorCounter); // 2026-12-03：同上
                    int heal = Math.Max(0, power - armor);
                    if (heal > bestHeal) { bestHeal = heal; best = c; }
                }
                if (best != null) return best;
            }
            return base.PickAttackTarget(core, me, unit, opp);
        }

        /// <summary>场上能力/自愿桶发动闸（2026-11-15 用户口径）：母巢主动召唤有单位区余量才发动。
        /// 原「牺牲只在脚本回合允许发动」的分支（isSacrifice × 刻度 × 归根在手）随 2026-12-25 英雄技能
        /// 退役删除——「牺牲」不再是场上主动/自愿桶来源，卡组内无此效果。</summary>
        public override bool AllowVoluntaryActivation(GameCore core, Player me, Card source, string effectName)
        {
            // 2026-11-16：母巢主动召唤——有剩余费就出母巢，但**召唤数量会把己方生物挤满单位区时不发动**
            //（母巢本体已占场；溢出判定=当前己方生物数 + 召唤数 > 单位区格数〔v25 起 10〕）。
            string nestName = source != null ? NameOf(source) : null;
            if (nestName == NameBattleNest) return HasSummonRoom(core, me, 5);
            if (nestName == NameLifelinkNest) return HasSummonRoom(core, me, 3);
            if (nestName == NameWorkerNest) return HasSummonRoom(core, me, 2);
            return true;
        }

        // SkillBeforeCards override 已随角色技能系统删除（原口径：救核心/固定牺牲先于出牌）。

        /// <summary>响应窗（2026-11-15 用户口径）：**虚化必须在对手回合打出**。
        /// 指示物是「自己回合结束清一层」——自己回合上等于白给（撑不到对手回合）。
        /// 所以只在对面的回合、且有响应候选（手牌里的虚化）时出手；目标=己方角色。</summary>
        public override ResponseOption PickResponse(GameCore core, Player me, List<ResponseOption> options)
        {
            if (options == null || options.Count == 0) return null;
            if (core.TurnEngine == null || ReferenceEquals(core.TurnEngine.TurnPlayer, me)) return null; // 只打对手回合
            var opp = me?.Opponent;
            if (opp == null) return null;

            // 2026-11-16 用户口径：仅守卫生物（攻=false、守=true）按属性配对盯防——
            // 己方最低属性 → 对手最高属性，依次一一对应；对应单位攻击时由该守卫拦截，
            // 哪怕这一下会死。非对应单位不拦，剩余攻击打角色。
            var attackSource = options.FirstOrDefault(o =>
                o != null && o.Kind == ResponseOption.ResponseKind.GuardAbility)?.AttackInstance?.Source as Card;
            if (attackSource != null)
            {
                var assigned = GuardAssignmentFor(core, me, attackSource);
                if (assigned != null)
                {
                    var guardOpt = options.FirstOrDefault(o =>
                        o != null && o.Kind == ResponseOption.ResponseKind.GuardAbility
                        && ReferenceEquals(o.SourceCard, assigned));
                    if (guardOpt != null && assigned.IsAlive && assigned.CanSpendStamina(StaminaRules.GuardCost)) return guardOpt; // 守卫体力闸（原 !IsTapped，2026-12-25 改）
                }
            }

            ResponseOption pick = null;
            foreach (var o in options)
            {
                if (o == null || o.Kind != ResponseOption.ResponseKind.HandCard || o.SourceCard == null) continue;
                if (NameOf(o.SourceCard) != NameVeil) continue;
                pick = o;                       // 虚化在手 → 就在这个窗口上给自己
                break;
            }
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-green] resp turn={core.TurnEngine.TurnNumber} untapped={TotalLands(core, me) - TappedLands(core, me)} total={TotalLands(core, me)} opts={options.Count} halveOpt={pick != null} handHalve={HandCopies(core, me, NameVeil)}");
            if (pick == null) return null;

            // 结算期目标反问按本策略排序（己方角色优先，故队友/小精灵不会被误选）
            TargetSelectionService.AiOrder = req => AiStrategy.DispatchOrder(this, core, req?.Chooser ?? me, req);
            return pick;
        }

        // ======================================== 出牌优先级 ========================================

        // ======================================== 固定回合脚本（2026-11-15 用户口径） ========================================
        // 用户给的三条线是**固定操作序列**（启发式会把小精灵/归根当牺牲材料烧掉），
        // 所以「有对应卡时走脚本，没有则回落启发式」：
        //   T3：小精灵 → 沃土（卡齐才走）
        //   T5：小精灵（首卡，−2 给归根）→ 牺牲小精灵（+1 彩）→ 归根（4−2=2，捞回 3 张）→ 落地 1
        //   T7：小精灵 → 牺牲 4 → 落 4 → 暗影豹（卡齐才走）
        // 脚本只改「分数」（牺牲目标选择已随 2026-12-25 英雄技能退役），动作仍由引擎逐个执行，
        // 因此不会与费用/目标域校验冲突。
        // 2026-11-15 补（T5 循环落地）：脚本回合内 小精灵/归根/虚化 各留一张在手里（多册才铺地），
        // 归根一回合只打一张且除外区（原墓地）≥3 才打（否则白扔 4 费、把对手回合贴虚化的钱烧光）。

    }
}
