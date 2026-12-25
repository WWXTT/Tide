using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using SynergyUI;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 无头驱动器的单步决策快照：当前决策座次的观测 + 合法动作表。
    /// （TideObservation.Build + LegalActionEnumerator.Enumerate/EnumerateResponses 的一次组合封装。）
    /// </summary>
    public sealed class TideStepResult
    {
        public TideObservation Obs;         // 状态快照（cards_/global_，决策座次视角）
        public LegalActionEnumerator Legal; // 合法动作表（含 Features 张量，Actions.Count × NAction）
        public float Reward;                // 本步奖励（终局 ±1 或 λ·ΔΦ 塑形）
        public bool Done;                   // 对局是否结束
        public Player Winner;               // 终局胜者（未结束为 null）
        public string Reason;               // 终局原因（未结束为 null）
        public int Turn;                    // 当前全局回合数
        public int ModelSeat;               // 模型座次（0=P1 先手 / 1=P2）；自对弈为 -1
        /// <summary>本停靠点决策座次（0=P1 / 1=P2；Main=回合玩家，响应窗口=优先权持有方）。
        /// 协议 info.decisionSeat / info.toPlay 数据源（v2，2026-09-30 契约第 5 节）；终局为 -1。</summary>
        public int DecisionSeat;
        /// <summary>本停靠点是否响应窗口（true=EnumerateResponses 的动作表：Guard/RespondPlay/…/PassPriority）。</summary>
        public bool ResponseStop;
        /// <summary>L1/L2 循环收口在本步触发（协议 info.loopPruned——L3 训练剪枝外显口，
        /// 2026-11-18 循环治理 §5.4；仅收口那一步为 true）。</summary>
        public bool LoopPruned;
        /// <summary>收口种类（协议 info.loopReason："cycle"/"stall"/"budget"，未触发 ""——
        /// stats 分开计 loop_events 与 loop_budget 的依据）。</summary>
        public string LoopReason;
        /// <summary>本回合已用动作数（含本步；收口步=触发时计数。协议 info.turnActions——
        /// max_turn_actions 指标数据源）。</summary>
        public int TurnActions;
        // ---- 2026-11-23 模型行为仪表（B4 用户口径：「牺牲 + 回收」与 14 费大哥落地）----
        /// <summary>本局模型侧「牺牲」发动次数（Apply 成功才计）。</summary>
        public int ModelSacrifices;
        /// <summary>本局模型侧「归根」打出次数（Apply 成功才计）。</summary>
        public int ModelRecalls;
        /// <summary>本局是否走通「先牺牲 → 后归根」链（1=走通，0=未走通）。</summary>
        public int ModelChain;
        /// <summary>本局模型侧「系命者 阿格洛斯」（14 费）落地次数。</summary>
        public int ModelAgros;
        /// <summary>首次落地时的全局回合号（0=从未落地）。绿：先手 T5 / 后手 T6。</summary>
        public int ModelAgrosTurnMin;
        /// <summary>G2-a 前缀读数（2026-12-02）：本局前缀在「Payoff 可完成态」交棒（1）或
        /// 未搭出前置态、按上限兜底交棒（0）。与 ModelPrefixTimeout 互斥。</summary>
        public int ModelPrefixed;
        /// <summary>G2-a 前缀读数：本局前缀跑满上限仍未到 Payoff 前置态（1=超时兜底）。</summary>
        public int ModelPrefixTimeout;
        /// <summary>G2-b 前缀读数（2026-12-03）：prefixMode=1 时交棒前「归根前段」Setup 失败局数
        /// （1=Setup 失败，交棒仍成立；只诊断，不改判）。模式 0 恒 0。</summary>
        public int ModelPrefixSetupFail;
        /// <summary>M1–M3 全代打前缀读数（2026-12-10）：prefixMode=4 交棒时模型座场上已有存活
        /// 阿格洛斯（1=脚本已把 M1→M3 整线打完并落地后交棒；0=到代打上限仍未落地才交棒，或本局没交棒）。
        /// 前缀里脚本代打落地的阿格洛斯照常进 ModelAgros/ModelAgrosTurnMin（那是换区钩子的计数，不分
        /// 谁驱动——冒烟实测交棒全局回合 8 / 首落地回合 6）；本位单独回答「交棒那一刻在不在场」。
        /// 其它 prefixMode 恒 0。</summary>
        public int ModelPrefixAgros;
        /// <summary>G2-T5 前缀读数（2026-12-04）：prefixMode=3 交棒时的绿 key 位掩码
        /// （1=归根在手 / 2=阿格洛斯在手 / 4=阿格洛斯在池或墓 / 8=小精灵在手 / 16=沃土在手）；
        /// 0=非 mode 3 或未交棒。Python 侧据此「手牌不对换种子」。</summary>
        public int ModelGreenKeys;
        /// <summary>G2-T5：交棒时的全局回合号（0=未交棒）。</summary>
        public int ModelPrefixTurn;
        /// <summary>G2-T5 探针（2026-12-04）：T5 时点 payoff 是否已可完成（1=是；mode 3 交棒/
        /// 全脚本局 T5 快照两处写）。用来区分「模型要补最后一步」还是「要从头搭整条链」。</summary>
        public int ModelGreenPayoff;
        /// <summary>分步编码 M1（2026-12-05）：本局模型「点中 M1 option 且引擎接受」的次数（0/1）。
        /// 口径=Apply 成功（不是「选中了行」）——训练 stats 的 M1 识别率分子。</summary>
        public int ModelM1Picks;
        /// <summary>分步编码 M1：本局 M1 完美执行成功次数（0/1；ExecuteM1Perfect 端态校验通过）。
        /// 训练 stats 的 M1 达成率同源（m1_done / green_games）。</summary>
        public int ModelM1Done;
        /// <summary>分步编码 M1：本局**无引导局**（greenGuide=0）里模型点中 M1 option / 端态成功次数（各 0/1）。
        /// 用来把「引导架着走」与「模型自己识别」分开——验收口径看无导那一列。</summary>
        public int ModelM1UnguidedPicks;
        public int ModelM1UnguidedDone;
        /// <summary>分步编码 M1 奖惩（2026-12-07）：本局「M1 窗口开着却没点」（1=放弃 M1，0=没有窗口/点了）。
        /// 与 ModelM1Picks 互补：pick+miss+abort 在绿色局里对每个窗口恰有一个为 1。</summary>
        public int ModelM1Miss;
        /// <summary>分步编码 M1 奖惩：本局点了 M1 但执行器失败（Rejected；1=中止）。默认不罚
        /// （当前是执行器献前闸缺陷，不是模型判断错）。</summary>
        public int ModelM1Abort;

        /// <summary>无引导局（greenGuide=0）的 miss / abort 同口径计数。</summary>
        public int ModelM1UnguidedMiss;
        public int ModelM1UnguidedAbort;
        /// <summary>M1 判别闸（2026-12-07）：本局模型答「开」/「不开」/ 问时 key 是否齐（各 0/1）。
        /// 训练 stats 由三者组合出判别混淆矩阵（key 齐答不开 / key 不齐答开 = 误判）。</summary>
        public int ModelM1JudgeYes;
        public int ModelM1JudgeNo;
        public int ModelM1JudgeKeyReady;
        /// <summary>M2 判别闸（2026-12-07）：本局答开/答不开/label（CanStart(ModeOpenT4)）各 0/1。</summary>
        public int ModelM2JudgeYes;
        public int ModelM2JudgeNo;
        public int ModelM2JudgeKeyReady;
        /// <summary>P1 路线宏教师（2026-12-07）：本局路线 key 一次判结果（1=RouteActive，0=否；
        /// 协议 info.routeActive；不参与奖励，只作读数/分组）。</summary>
        public int RouteActive;
        /// <summary>P1 路线宏教师：本局 M1 宏执行成功（0/1；info.routeM1）。</summary>
        public int RouteM1;
        /// <summary>P1 路线宏教师：本局 M2 宏执行成功（0/1；info.routeM2）。</summary>
        public int RouteM2;
        // ---- P2 单步教师（2026-12-07，docs/绿预组策略执行.md §4.2；原《绿预组_P2_单步教师_20261207》§2.2/§2.3，协议细节只在旧文，2026-12-13 并入，旧文全文在提交 `84f17de5`）----
        // 2026-12-10：这套协议原样复用给 **M3 单步教师**（TIDE_M3_TEACHER=1；标签源 GreenStepTeacher.TryNextM3，
        // 见 BuildResult）。P2 的 M1/M2 段自 P1 final 起无调用方，字段语义按现行（M3）口径读：
        /// <summary>下一个 obs 决策点的教师行下标（legal.Actions 内；-1=无教师——窗口外/链已完成/
        /// 行不匹配，宁可 -1 不教错）。与 keepLabels 同口径：info 描述**下一**停靠点；
        /// Python rollout 据此给该步 CE 标签（teacher_bc_coef，只进 loss 不进 reward）。</summary>
        public int TeacherRow;
        /// <summary>本局 M3 窗口内（刻度 ≥5、模型座主阶段）的模型决策步数（教师命中率分母；info.teacherSteps）。</summary>
        public int TeacherSteps;
        /// <summary>本局教师行命中数（teacherRow≥0；info.teacherHits）。</summary>
        public int TeacherHits;
        /// <summary>塑形诊断（2026-12-04）：本步出手前/后 Φ、行为项（λ 缩放前）；非塑形步为 0。</summary>
        public float ModelPhiBefore;
        public float ModelPhiAfter;
        public float ModelBehavior;
        /// <summary>塑形诊断：本步动作类型名（TideActionType.ToString()）。</summary>
        public string ModelActionType;
        // ---- 2026-11-23 追加：绿成长 / 红法术线（用户口径：招牌操作是否真的学到）----
        /// <summary>绿「沃土」成功打出次数（PlayCard，地落不计）——地成长指标。</summary>
        public int ModelGrow;
        /// <summary>全局 T1 首次决策时的地数（-1=未记录）。</summary>
        public int ModelLandT1;
        /// <summary>全局 T3（≥3 回合）首次决策时的地数（-1=未记录）。</summary>
        public int ModelLandT3;
        /// <summary>红「血偿」成功打出次数。</summary>
        public int ModelBlood;
        /// <summary>红「活体炸弹」成功打出次数。</summary>
        public int ModelBomb;
        /// <summary>是否有过「同回合血偿+炸弹都打出」的斩杀尝试（1=有）。</summary>
        public int ModelCombo;
        // ---- 2026-11-23 考察项：攻击目标是否理解「打已横置单位不吃反击」----
        /// <summary>模型攻击「已横置且无警戒」单位次数（不吃反击 = 安全伤害）。</summary>
        public int ModelAtkSafe;
        /// <summary>模型攻击「未横置 / 有警戒」单位次数（会吃反击伤害）。</summary>
        public int ModelAtkRisky;
        /// <summary>模型攻击角色（打脸）次数。</summary>
        public int ModelAtkFace;
        /// <summary>攻击宣言事件全量（排查用）</summary>
        public int ModelAtkAny;
        // ---- S3-3 遗留：链进度只读仪表（协议 info.chainBits/chainDone；无奖励）----
        /// <summary>decider 座位的链里程碑闩位（bit0..3；本步结算后的值——终局步=全量）。</summary>
        public int ChainBits;
        /// <summary>decider 座位是否到达链终点里程碑（bit3：绿=大哥落地 / 红=combo / 蓝=潮痕碑召唤）——
        /// aux 第三标签「本局是否到达目标态」的数据源。</summary>
        public bool ChainDone;
        // ---- 动作预测 S4（v23 2026-11-29 晚）：mask 事件奖励累计（协议 info.mMaskSum；只读读数）----
        /// <summary>本局累计的 mask 事件奖励（解锁 +w / 打出 +w，各乘 λ_mask；λ_mask=0 时恒 0）。
        /// 用于 stats.mask_reward_sum / 占比体检——「囤牌」与「解锁空转」的观测口。</summary>
        public float MaskRewardSum;
        // ---- K1 时限奖励（2026-11-29）：本局命中 T5 目录的时限奖励累计（协议 info.mHeroBonus）----
        /// <summary>本局累计的时限奖励（全局回合刻度 ≤5 全款 / 6 半价；λ=0 时恒 0）。</summary>
        public float HeroRewardSum;
        // ---- v24（2026-12-01 P2）keep-set 辅助头标签（协议 info.keepLabels；只作标签不进奖励）----
        /// <summary>decider 手牌槽的 keep/dump 标签（与 obs cards_ 槽位对齐；GreenPlan.BuildKeepSet 单源）：
        /// 1=keep / 0=dump / -1=非手牌槽；decider 非绿循环卡组时 null（协议序列化为空表）。
        /// 消费方：tide_rl keep-set 辅助头 BCE（coef keep_aux_coef，只进 loss）；标签免费=脚本判据直读。</summary>
        public int[] KeepLabels;

        // ---- 信念批次（2026-12-04 隐藏信息闭环）信念头标签（只作标签，不进观测/奖励）----
        /// <summary>对手当前手牌卡名稳定桶（TideNameIndex 0..1023，去重升序）。信念头
        /// belief_hand 的 multi-label 目标；只经 info.belief 回传 Python，不进 obs。</summary>
        public int[] OppHandNameIdx;
        /// <summary>对手当前牌库卡名稳定桶（同上去重升序）——belief_deck 目标。</summary>
        public int[] OppDeckNameIdx;
        /// <summary>本步内最后一张从手牌打出的卡由哪座打出（0=P1/1=P2/-1=本步无出牌）——
        /// 与 LastPlayType 一起回传，Python 前向扫描得到「对手下一张打出的类别」标签。</summary>
        public int LastPlaySeat;
        /// <summary>本步最后一张从手牌打出的卡类别（0=非三类/1=Creature/2=Spell/3=Enchantment/
        /// -1=本步无出牌）——信念头 belief_type 的标签源（Python 侧取「下一条对手出牌」）。</summary>
        public int LastPlayType;
        /// <summary>当前动作表逐行预言类别（0=非预言/1=Creature/2=Spell/3=Enchantment；长度=合法动作数）。
        /// 只走协议（info.belief.prophecyType），不是动作特征维；供训练/评估侧「预言取信念 argmax」改选。</summary>
        public int[] ProphecyType;
        /// <summary>当前动作表逐行预言行分组（0=非预言；同一次展开的 3 行同组）。</summary>
        public int[] ProphecyGroup;
    }

    /// <summary>
    /// 无头对局驱动器：把「模型在环」的决策循环收敛成 reset/step 两步接口。
    /// 复用 AiBattleDriver.RunFullGame 的无头初始化骨架（InitGame + 双方 IsAI + 棋盘接线），
    /// 但把决策点替换为「读动作 → GameActions 调用 → 快照 Φ 做差算塑形奖励」。
    ///
    /// **2026-11-27 S1（逐步驱动共享重构）**：决策点循环本体（动作应用分支 / AdvanceToDecision /
    /// 响应窗停靠 TryResolveResponseWindow / D2d 停靠泵 / L1-L3 循环收口 / 停靠四路枚举）已逐行
    /// 迁入 <see cref="BattleDecisionLoop"/>（只搬不改——同种子对拍逐位一致，见
    /// 原《逐步驱动共享_重构计划》，已删 2026-12-13）；本驱动保留训练侧职责：游戏装配（ResetCore）、
    /// 奖励（λ·ΔΦ 塑形 / S3-3 链势能 / 终局 ±1）、B4 行为仪表、S3-1 开手交棒、S3-3 链闩位、
    /// 全脚本局（RunScriptGameToEnd）、协议 info 组装。对外 reset/step 协议（请求字段与 info
    /// 键集合）逐字不变。
    ///
    /// 时序（每回合，决策循环口径见 BattleDecisionLoop 类注）：
    ///   回合开始（StartNewTurn 自动过 Standby → Main）
    ///   → 模型选动作 → 应用 → 响应窗口（v2）→ 阶段推进折返 → 下一决策点。
    ///
    /// 奖励（actor-centric 自对弈，reward 恒归属「刚行动的那一方」= 本步决策座次）：
    ///   终局 ±1 主导；非终局每步 λ·(Φ_after − Φ_before)，Φ = 己方战场价值 − 对方战场价值
    ///   （λ 默认 0.005；Φ 2026-11-23 起含手牌〔A4 2026-11-24 单价：手牌 3/张固定、地 2/块、
    ///   横置净 +1〕，囤牌收益由手牌 7 上限封顶——塑形累计须 ≪ 终局 ±1，否则学拖局；
    ///   旧 2026-09-22「剔除手牌」口径已废弃，回滚点=Step 两处 includeHand）。
    ///   λ=0 显式下发 = 关闭塑形（非终局恒 0 纯终局 ±1 基线，2026-11-02 起可关）。
    ///   响应步计入 λ·ΔΦ 塑形（弧长变长——λ 维持观察，必要时再调，契约风险节）。
    ///
    /// 文档化简化（v1 沿袭）：地牌横置由驱动回合初自动完成（LandTapPolicy 混付感知），不建模。
    /// </summary>
    public sealed class TideHeadlessDriver
    {
        // 塑形系数（2026-09-22 定案 0.05→0.005：λ=0.05 时双方各自整局塑形累计 ≈ +3.1，
        // 是终局 ±1 的 3 倍，自对弈收敛到拖局刷塑形；reset 协议可按局覆盖——
        // TideHeadlessServer.HandleReset 的 shapingSet=1 显式下发，含 0=关闭塑形）
        private float _shapingLambda = 0.005f;

        // 动作预测 S4（v23 2026-11-29，docs/动作预测_实施计划.md §4；**2026-11-29 晚用户改口径**）：
        // mask 事件奖励——**不是势能**。两类只增不减的事件，各按「卡的无底盘内容全价」计：
        //   ① 解锁：己方手牌一张卡本局首次从「不可用」变成「可用」 → +w；
        //   ② 打出：己方从手牌打出/施放一张卡（含响应施放） → +w；放地不算（PlayLand 不发 CardPlayEvent）。
        // 「一直留着」不加不减。**有意改变最优策略**（压囤牌、推 tempo）——不再声称 telescoping。
        // 解锁按卡实例在本局只付一次（防横置/重置反复刷）；打出一张一付（每次施放各计）。
        // 默认 0=关闭；reset 协议 maskShapingSet=1 时按局覆盖（含 0）；回滚点=λ 置 0。
        private float _maskShapingLambda = 0f;
        /// <summary>每座次本局事件分值累计（w 单位，只增）——步内 Δ 即该步奖励（λ×Δ）。</summary>
        private readonly float[] _maskScore = new float[2];
        /// <summary>手牌卡上一次的 unmetMask（-1/缺省=本局首次见到，不算「解锁」）。</summary>
        private readonly Dictionary<Card, int> _maskPrevUnmet = new Dictionary<Card, int>();
        /// <summary>本局已付过「解锁」事件的卡实例（每卡一次）。</summary>
        private readonly HashSet<Card> _maskUnlocked = new HashSet<Card>();
        /// <summary>本步行动方座次（Step 开头写；BuildResult 消费后置 -1）——事件只记行动方，</summary>
        private int _maskActorSeat = -1;
        private float _maskScoreAtStepStart;
        private float _maskRewardSum; // 本局事件奖励累计（读数：stats.mask_reward_sum）

        // ---- K1 时限奖励：链④阿格洛斯**真正入场**时按回合付款 ----
        // 款 = λ_hero × w(卡) × 折扣；折扣按 T5/T6 付款：
        // 先手 T5 / 后手 T6 全款；再晚一回合（先手 T6 / 后手 T7）半价；更晚 0。
        // 链进度本身没有时间维度，只靠链奖励模型会把大哥留到 T8~T20；本项把「T5」直接写进奖励。
        // 默认 0=关；reset 协议 heroDeadlineSet=1 时按局覆盖。
        public const int HeroDeadlineTurn = 5;   // 付款阈值：先手 T5 = 回合号 5；后手 T6 折算为 5
        private float _heroDeadlineLambda = 0f;
        private readonly float[] _heroBonus = new float[2];
        /// <summary>2026-12-07 用户口径：时限奖励（K1）**只保留 M3 阿格洛斯首次落地**，
        /// 后续再落地不付（其他删除）。每座次一赔，新局清零。</summary>
        private readonly bool[] _heroDeadlinePaid = new bool[2];
        private float _heroBonusAtStepStart;
        private float _heroRewardSum; // 本局时限奖励累计（读数：stats.hero_reward_sum）

        // ==== 决策点循环（2026-11-27 S1 抽取到 BattleDecisionLoop；原 L1/L2/L3 收口常量与
        // 停靠/摘除/指纹状态全部随迁，数值不动——观测/动作布局（v22）与超参零改动）====
        private readonly BattleDecisionLoop _loop = new BattleDecisionLoop();

        // ---- 2026-11-23 模型行为仪表（B4 用户口径）：卡 ID 精确计数，Apply 成功才计 ----
        // 与 Python 侧 action_usage_stats 的「选中了某行」口径互补：那边回答「采样有没有覆盖」，
        // 这边回答「真的落地没有」。每局 ResetCore 清零，随 info 回传（协议 mSac/mRec/mChain/…）。
        private const string IdGreenSacrifice = "C_AC7FC01F"; // 绿英雄技能「牺牲」
        private const string IdGreenRecall = "C_D1A00009";    // 绿「归根」（牌库 11 张，8 费）
        private const string IdGreenAgros = "C_B0EF3C08";     // 绿「系命者 阿格洛斯」（14 费）
        private int _mSac, _mRec, _mAgros, _mAgrosTurnMin, _mChain;
        // G2-a（2026-12-02）：前缀读数——payoff 前置态交棒 / 上限兜底 二选一
        private int _mPrefixed, _mPrefixTimeout, _mPrefixSetupFail;
        private int _mPrefixAgros;               // 2026-12-10 全代打（mode 4）：交棒时阿格洛斯是否已在场
        private int _mGreenKeys, _mPrefixTurn;   // G2-T5（2026-12-04）：mode 3 交棒 key 掩码 / 回合
        private int _mGreenPayoff;              // G2-T5 探针：T5 时点 payoff 是否已可完成（1=是）
        // 分步编码 M1（2026-12-05）：本局模型点中 M1 option / M1 端态成功的次数（各 0/1）。
        // 每局清零；BuildResult 回传 info.m1Pick / info.m1Done（训练 stats 的 M1 识别/达成率）。
        // 另记**无引导局**（greenGuide=0）同口径计数——验收看「模型自己识别」而不只是被引导架着走。
        private int _m1Picks, _m1Done, _m1UnguidedPicks, _m1UnguidedDone;
        // 分步编码 M1 奖惩（2026-12-07 用户口径「二元判断的正确/错误都要有信号」）：
        // pick/done 只记「点了且成功」；miss=窗口开着却没点（本局放弃 M1），abort=点了但执行器中止。
        // 每局各 0/1；info 回传 m1Miss/m1Abort（+无导 m1UnMiss/m1UnAbort），训练 stats 出对应局数。
        private int _m1Miss, _m1Abort, _m1UnguidedMiss, _m1UnguidedAbort;
        // M1 判别闸（2026-12-07）：本局是否问过（yes/no 任一）/ 答开 / 答不开 / 问时 key 是否齐。
        // 由 driver 的 m1-judge 段按「动作前 key 齐否」判对错（标签=GreenPlan.StartupKeyReady）。
        private int _m1JudgeYes, _m1JudgeNo, _m1JudgeKeyReady;
        // M2 判别闸（2026-12-07 用户口径「M1 M2 都打开」）：答开/答不开/label（CanStart(ModeOpenT4)）。
        private int _m2JudgeYes, _m2JudgeNo, _m2JudgeKeyReady;
        // ---- P1 路线宏教师 / P2 单步教师（2026-12-07）：路线状态（每局 ResetCore 清零）----
        /// <summary>P1 一次判是否已做（首个 M1Window 停靠点做一次，之后不再重复、不在 M2 重判）。</summary>
        private bool _routeEvaluated;
        /// <summary>P1：本局 M1 宏执行状态（0=未执行/失败，1=成功；每局至多一次）。</summary>
        private int _routeM1;
        /// <summary>P1：本局 M2 宏执行状态（0=未执行/失败，1=成功；每局至多一次）。</summary>
        private int _routeM2;
        /// <summary>M2 入口闸诊断已打印的回合号（2026-12-08）：同一回合只打第一条——
        /// 旧版每个决策点重打，M2 段献完后全是 `skill-tapped`，把首条真因（bloom-cost/key-missing）刷没了。</summary>
        private int _m2GateLoggedTurn = -1;
        // ---- P2 单步教师（2026-12-07，docs/绿预组策略执行.md §4.2；原《绿预组_P2_单步教师_20261207》§2.2，协议细节只在旧文，2026-12-13 并入，旧文全文在提交 `84f17de5`）----
        /// <summary>本局「路线内」模型决策步数（RouteActive ∧ 模型座 ∧ M1/M2 窗口内）——
        /// teacher 命中率的分母；info.teacherSteps 回传。</summary>
        private int _teacherSteps;
        /// <summary>本局教师行命中数（teacherRow≥0）——命中率的分子；info.teacherHits 回传。</summary>
        private int _teacherHits;

        // ---- M3 单步教师（2026-12-10，两段课程 + 对照臂）----
        /// <summary>M3 教师 CE 标签开关：环境变量 `TIDE_M3_TEACHER=1`（进程级，默认关 = teacherRow 恒 -1、
        /// 零行为差）。开 = 模型座刻度 ≥5 的主阶段停靠给「setup 链下一步」的行下标（见 BuildResult）；
        /// 标签只进 loss（Python `--teacher-bc-coef`），不进 reward、不代执行。评估/探针/脚本座不设。</summary>
        private static readonly bool _m3Teacher =
            Environment.GetEnvironmentVariable("TIDE_M3_TEACHER") == "1";

        // ---- M2 单步教师（2026-12-10，M1 宏 + M2 模型）----
        /// <summary>M2 教师 CE 标签开关：环境变量 `TIDE_M2_TEACHER=1`（进程级，默认关 = teacherRow 恒 -1）。
        /// 开 = 模型座刻度 3 的主阶段停靠给 `GreenStepTeacher.TryNextRow`（M2 段）的行下标；与
        /// `TIDE_ROUTE_M2_MACRO=0` 配套——M1 仍由路线宏代跑，M2 交给模型。标签只进 loss（CE），不进 reward。</summary>
        private static readonly bool _m2Teacher =
            Environment.GetEnvironmentVariable("TIDE_M2_TEACHER") == "1";

        /// <summary>路线宏是否代跑 M2：环境变量 `TIDE_ROUTE_M2_MACRO=0` 关（默认开 = 旧行为零差）。
        /// 关 = M1 仍宏、M2 窗口留给模型（M2 课程）。</summary>
        private static readonly bool M2Macro =
            Environment.GetEnvironmentVariable("TIDE_ROUTE_M2_MACRO") != "0";

        /// <summary>M3 课程·模型座减费落点钩子的作用域开关（环境变量 `TIDE_M3_SEAT_ORDER=1`，默认关）。
        /// 开 = <see cref="ModelSeatTargetOrder"/> 在刻度 ≥5 的循环卡组局不再要求路线激活（RouteActive）。
        /// 来由：路线激活的一次判只在「刻度 1 的模型停靠点」做，前缀重放（greenPrefixMode=3，脚本打到刻度 5
        /// 才交棒）的局里它恒 false，钩子不接管 → 模型自己放小精灵时 −2 落回对手策略闭包（打红 = 手牌原序），
        /// 教师尾段「精灵 −2 → 阿格洛斯」的标签就落不到阿格洛斯上。教师臂与对照臂要设成一样
        /// （它改的是环境不是标签：两臂环境不同就分不清「教」和「落点变了」）。</summary>
        internal static readonly bool M3SeatOrder =
            Environment.GetEnvironmentVariable("TIDE_M3_SEAT_ORDER") == "1";

        /// <summary>本局模型座是否装了减费落点钩子（ResetCore 每局写；vs 模式且 TIDE_SEAT_ORDER≠0 才装）。
        /// GreenStepTeacher 尾段「精灵」步的前置——钩子不在岗就不教那一步（教了 −2 也落不到阿格洛斯上）。</summary>
        internal static bool M3SeatOrderHookOn;
        /// <summary>M1 窗口是否已被回答（点过/放弃过）——防「点了但献前中止、窗口仍在」时
        /// 下一步再记一次 miss。窗口本身每局只会出现在刻度 1 的首决策。</summary>
        private bool _m1WindowAnswered;
        /// <summary>M1 中间奖励（2026-12-05，docs/绿预组策略执行.md §4.2；原《绿预组_分步编码实施计划》，2026-12-13 并入，旧文全文在提交 `84f17de5`）：识别正确 +1.0 /
        /// 释放成功 +2.0。只加在模型真正选中 M1 option 的那一步（脚本前缀/执行器代跑不给模型记分）。
        /// 量级说明：λ 塑形步奖励约 0.05 量级，M1 一次 3.0 是刻意的「决策点显著化」；若训练出现
        /// 价值头被 M1 尖峰带崩（VF 爆炸/EpRet 长期偏离终局 ±1），先降这两个常数，不要改执行器。</summary>
        private const float M1IdentifyReward = 1.0f;
        private const float M1ReleaseReward = 2.0f;
        /// <summary>M1 奖励缩放（2026-12-06）：`TIDE_M1_REWARD_SCALE` 环境变量（默认 1）。
        /// 热启动已学会 M1 后设 0——50k 实测 M1 率涨到 70.5%/无导 62.9%，但绿格胜率没动，
        /// +3 的里程碑奖励把优化目标带偏；关掉后让终局 ±1 重新主导。计数照常记（m1Pick/m1Done）。</summary>
        private static readonly float M1RewardScale = ReadFloatEnv("TIDE_M1_REWARD_SCALE", 1f);
        /// <summary>M1 漏判惩罚（2026-12-07）：M1 窗口开着（key 齐 + 刻度 1 + 池=0）而模型选了别的
        /// 动作（铺地/结束回合/其它）时扣分。窗口只在刻度 1 的首决策出现，且任何非 M1 动作都会
        /// 让池≠0 或回合结束 → 窗口**永久**消失，所以「没点」= 本局放弃 M1。
        /// 环境变量 `TIDE_M1_MISS_PENALTY`，默认 0（旧行为零差）。**不乘** `M1_REWARD_SCALE`：
        /// 正/负两套口径分开调（奖励退火时惩罚仍可留）。量级参考：识别奖励 1.0、塑形步 ~0.05。
        /// 口径边界（2026-12-07 用户确认）：这是「要不要开」的惩罚；「能不能开」由
        /// `GreenPlan.M1ShouldStart` 预判、行只在能开时出现——当前没有「不该开却开」的负类。</summary>
        private static readonly float M1MissPenalty = ReadFloatEnv("TIDE_M1_MISS_PENALTY", 0f);
        /// <summary>M1 中止惩罚（2026-12-07）：点了 M1 但执行器返回失败（Rejected）时扣分。
        /// 默认 0——2026-12-07 实测 9/115 次中止是执行器献前闸缺陷（`M1P2:guard:bloom`，
        /// 且中止前已铺 2 地/打 2 精灵），不是模型判断错；修好闸之前不要开。
        /// 环境变量 `TIDE_M1_ABORT_PENALTY`。</summary>
        private static readonly float M1AbortPenalty = ReadFloatEnv("TIDE_M1_ABORT_PENALTY", 0f);
        /// <summary>M1 判别闸的判对奖励 / 判错惩罚（2026-12-07，`TIDE_M1_JUDGE_REWARD` /
        /// `TIDE_M1_JUDGE_PENALTY`，默认 1）。只在 `GreenPlan.M1JudgeGate=1` 时生效：
        /// 动作前 key 齐（`StartupKeyReady`）答「开」= 对，答「不开」= 错；key 不齐反之。
        /// 与「执行成功 +1/+2」分开：判对只管判断，执行器中止（guard 缺陷）不罚模型。
        /// 量级参考见 M1IdentifyReward（1.0 是刻意把判断显著化，塑形步 ~0.05）。</summary>
        private static readonly float M1JudgeReward = ReadFloatEnv("TIDE_M1_JUDGE_REWARD", 1f);
        private static readonly float M1JudgePenalty = ReadFloatEnv("TIDE_M1_JUDGE_PENALTY", 1f);
        /// <summary>M1 判错的双向分档（2026-12-07 用户口径：按类加权）。默认回落到单档
        /// `M1JudgePenalty`（=旧行为零差）。M1 可开率 ~74%（多数类）→「错开」（can 却答开）
        /// 重罚，压「常数开」；「错不开」按基础值。`TIDE_M1_JUDGE_WRONG_YES_PENALTY` /
        /// `_WRONG_NO_PENALTY`。</summary>
        private static readonly float M1JudgeWrongYesPenalty =
            ReadFloatEnv("TIDE_M1_JUDGE_WRONG_YES_PENALTY", M1JudgePenalty);
        private static readonly float M1JudgeWrongNoPenalty =
            ReadFloatEnv("TIDE_M1_JUDGE_WRONG_NO_PENALTY", M1JudgePenalty);
        /// <summary>M2 判别闸的判对奖励 / 判错惩罚（2026-12-07 用户口径「M1 M2 都打开」）：
        /// `TIDE_M2_JUDGE_REWARD` / `TIDE_M2_JUDGE_PENALTY`，默认 1。label =
        /// `CanStart(ModeOpenT4)` ∧ M1 已完成（动作前）；闸开时生效。</summary>
        private static readonly float M2JudgeReward = ReadFloatEnv("TIDE_M2_JUDGE_REWARD", 1f);
        private static readonly float M2JudgePenalty = ReadFloatEnv("TIDE_M2_JUDGE_PENALTY", 1f);
        /// <summary>M2 判错的双向分档（默认回落单档）：M2 可开率 ~34%（少数类）→「错不开」
        /// 重罚，压「常数不开」；「错开」也按类加权（防策略翻到「常数开」）。
        /// `TIDE_M2_JUDGE_WRONG_YES_PENALTY` / `_WRONG_NO_PENALTY`。</summary>
        private static readonly float M2JudgeWrongYesPenalty =
            ReadFloatEnv("TIDE_M2_JUDGE_WRONG_YES_PENALTY", M2JudgePenalty);
        private static readonly float M2JudgeWrongNoPenalty =
            ReadFloatEnv("TIDE_M2_JUDGE_WRONG_NO_PENALTY", M2JudgePenalty);
        private static float ReadFloatEnv(string name, float dflt)
        {
            var raw = Environment.GetEnvironmentVariable(name);
            return float.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : dflt;
        }
        private float _mPhiBefore, _mPhiAfter, _mBehavior; // 塑形诊断（最近一步）
        private bool _mGreenT5Captured;         // 全脚本局：T5 快照是否已采
        private bool _mSacSeen;
        // 2026-12-01：2026-11-23 的「战斗伤害 0.5 修正」记账已随修正一起删除——Φ 侧角色生命 0.6/点、
        // 生物属性 0.5/点已是唯一权威价，不再另设战斗伤害修正（详见 Step 奖励段与
        // docs/计价与塑形_统一口径 §2.2）。
        // 2026-12-01 行为项（用户定案）：**行为 +1**，与「横置地 +1」同族，和卡计价无关——
        // ② 英雄技能成功发动 +1/次（凭空用一张法术，速度 0 而非速度 2）。
        // 2026-12-07 用户口径：**衍生物召唤不再单列 +1**——效果各有各的赚点（衍生物按内容价进 Φ），
        // 不可能把每种效果都定价列出；本行为项只保留「英雄技能成功 +1」。
        private int _bonusSkillStep;
        // 2026-11-23 考察项：模型侧攻击目标分类（safe=打已横置且无警戒的单位→不吃反击；
        // risky=未横置或有警戒→吃反击；face=打角色）
        private int _mAtkSafe, _mAtkRisky, _mAtkFace;
        /// <summary>攻击宣言事件全量计数（排查用：0=事件没发/没订阅上；&gt;0 但另三项=0 → 归属判定问题）。</summary>
        private int _mAtkAny;

        // ---- 信念批次（2026-12-04 隐藏信息闭环）：本步最后一张手牌出牌的座次/类别 ----
        // Step 开头复位；CardPlayEvent（OnChainCardPlay）首段写入。BuildResult 组 info.belief 回传。
        private int _lastPlaySeat = -1;
        private int _lastPlayType = -1;

        // ---- 2026-11-23 追加（用户口径：红/绿的「招牌操作」是否真的学到）----
        // 绿：成长 = 沃土打出（PlayCard，不是地落）+ 全局 T1/T3 的地数快照；
        // 红：血偿 + 活体炸弹 各打了多少张 + 是否有"同回合两法术都打"的斩杀尝试。
        private const string IdGreenGrow = "C_A92F5E99";   // 绿「沃土」（6 费，铺地成长）
        private const string IdRedBlood = "C_E105FABA";   // 红「血偿」（3 费，直伤 5）
        private const string IdRedBomb = "C_5705F9FE";    // 红「活体炸弹」（0 费，参照攻伤害）
        private int _mGrow, _mLandT1, _mLandT3;
        private int _mBlood, _mBomb, _mCombo;
        private int _mSpellTurn = -1;      // 本轮记录的血偿/炸弹所属回合
        private bool _mBloodThisTurn, _mBombThisTurn;

        // ---- 链进度闩位（S3-3；2026-11-28 曾删链奖励，2026-11-29 P0 恢复为可配 λ）----
        // 三预组各自的 4 段里程碑闩位（按座位独立计数；事件层更新，含脚本开手/对手回合）。
        // 只进不出（单调）；绿=池地≥3/施放归根/重铺/阿格洛斯落地；红=池地≥3/血偿/炸弹/双法术；
        // 蓝=池地≥2/深潭碑/潮起/潮痕碑衍生物（2026-11-30 潮汐更名潮起，里程碑语义不变）。info.chainBits/chainDone 仍供 stats 与 aux 第三标签。
        private readonly int[] _chainBits = new int[2];       // 每座位里程碑闩位 bit0..3
        /// <summary>链进度势能奖励系数（P0 2026-11-29 恢复）：r += λ_chain·ΔΦ_chain，
        /// Φ_chain=Σ 已闩位权重（bit0 1 / bit1 1/2 / bit2 1/4 / bit3 1/8，再 /4）——per 座次，
        /// 只增不减（γ=1 下 telescoping，只改入账位置）。0=关（闩位计数照常，info 仪表免费）。</summary>
        private float _chainLambda = 0f;
        // 2026-11-29 用户定案：同一卡/动作本局首次被引擎拒绝不扣分（允许「先出牌、再反推缺哪块地」
        // 的探索）；重复尝试同一无效动作才扣 NoProgressPenalty，防确定性策略无限重试。
        private readonly HashSet<string> _freeRejectionKeys = new HashSet<string>();
        private readonly string[] _seatTheme = { "", "" };    // 每座位卡组主题（green/red/blue/""）
        private readonly int[] _redSpellTurn = { -1, -1 };    // 红链：本回合已打出的法术记账
        private readonly bool[] _redBlood = new bool[2];
        private readonly bool[] _redBomb = new bool[2];

        // 核心引用（与 loop 共享同一实例：loop 持决策循环态，本侧持仪表/交棒/链记账所需的镜像）
        private GameCore _core;
        private GameBoard.BoardState _board;

        // vs 脚本对手位：_modelPlayer != null 时，非模型回合由 loop 内对手 SimpleAI 整回合自动打
        // （策略每局按 Reset 注入重建——主题评估用 AutoMatch，缺省 General；2026-11-27 S1 起
        // 对手实例随决策循环下放 BattleDecisionLoop，经 BeginGame 注入）
        private Player _modelPlayer;
        private BattleController _aiCtrl;

        // 全脚本局（opponent="script"，2026-11-22 归因取证）：双座各自 SimpleAI（AutoMatch(己方卡组)），
        // 座位↔实例绑定（_scriptAi1=P1 / _scriptAi2=P2）；仅 scriptVsScript 模式使用
        private SimpleAI _scriptAi1;
        private SimpleAI _scriptAi2;

        // 全脚本局回合上限：镜像 AiDuelRunner.DuelConfig.MaxTurns 默认 200——脚本局偶发不终结
        // （资源互耗）时的收口保险；到顶 = MaxTurns 无胜者（Python 记平局）
        private const int ScriptMaxTurns = 200;

        // 全脚本局单局墙钟上限（A1，2026-11-22 红绿归因计划）：回合粒度检查——单局即使每回合
        // 都在推进也不得超过此时长（绿镜像 ~0.25s/回合 × 200 回合 ≈ 50s，180s 只作病态局保险：
        // 回合越来越慢/单回合内卡长循环时强制收口）。到顶 = GameTimeout 无胜者（Python 记平局，
        // reasons 落 "GameTimeout"）；Python 侧 EnvTimeout（默认 240s）才是真挂死兜底（杀 Unity 重启）。
        // 已实证：smoke 4 局完局 + --game-timeout 2 强制触发 EnvTimeout 重启续跑链（2026-11-22 主仓）。
        private const float ScriptGameTimeoutSec = 180f;

        public bool IsGameOver => _loop.IsGameOver;
        public Player Winner => _loop.Winner;

        /// <summary>按局覆盖塑形系数 λ（reset 协议透传）。显式调用即生效——
        /// 0 = 关闭塑形：非终局奖励恒 0、无进展动作不扣分，只留终局 ±1（λ=0 基线消融，
        /// 2026-11-02 修复：旧口径仅 lambda&gt;0 生效，λ=0 根本发不下去、塑形永远关不掉）；
        /// 不调用保持默认 0.005（旧客户端兼容口径）。</summary>
        public void SetShapingLambda(float lambda)
        {
            _shapingLambda = lambda;
        }

        /// <summary>按局覆盖链进度奖励系数（P0 2026-11-29；reset 协议透传）。0=关奖励
        ///（闩位计数照常）；P0 判定跑用 0.1（历史初值 0.02 只占回报 ~2%，太弱是首要嫌疑）；
        /// 不调用保持 0（旧行为零差）。</summary>
        /// <summary>链进度奖励（2026-11-29 P0；**2026-12-07 用户定案禁用**）。仍保留 setter 接口
        /// （reset 协议/CLI 仍可能传 chainRewardLambda），但强制归零：链奖励永不生效；
        /// `chainBits` 闩位仍只作读数/aux 标签（不进奖励）。</summary>
        public void SetChainLambda(float lambda) => _chainLambda = 0f;

        /// <summary>K1 时限奖励系数：阿格洛斯真正落地按全局回合刻度付款——
        /// ≤5 全款（T5：先手全局5/后手全局6）、6 半价、≥7 零；款=λ×w(卡)×折扣。0=关（默认）；不调用保持 0。</summary>
        public void SetHeroDeadlineLambda(float lambda) => _heroDeadlineLambda = lambda;

        /// <summary>P0 引导档（2026-12-04 §16）：0=关 / 1=T5 窗口沃土首步 / 2=沃土+铺地+献+归根四段 /
        /// 3=只教 M1/M2 / 4=M3 完整档（2026-12-10：按 M3 单步教师的「下一步」收表，四段 + 尾段，
        /// 见 LegalActionEnumerator.ApplyGreenM3Guide）/ 5=M2+M3 完整档（刻度 3 按 M2 教师、≥5 按 M3 教师）。
        /// reset 协议 greenGuide 下发（每局都发，含 0）；训练侧按 global_step 退火，评估/脚本局恒 0。
        /// 只影响主表露出的行集（LegalActionEnumerator.ApplyGreenBloomGuide），不改判据/不改脚本。</summary>
        public void SetGreenGuideMode(int mode)
        {
            GreenPlan.GuideMode = Math.Max(0, mode);
            if (mode != 0 && Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[green-guide-set] mode={mode}");
        }

        /// <summary>动作预测 S4（v23 2026-11-29 晚用户口径）：按局覆盖 mask 事件奖励系数 λ。
        /// 0 = 关闭（默认）；不调用保持 0（旧客户端/旧脚本零行为差）。</summary>
        public void SetMaskShapingLambda(float lambda)
        {
            _maskShapingLambda = lambda;
        }

        /// <summary>模型座次（0=P1 先手 / 1=P2）；自对弈为 -1。协议 info.modelSeat 用。</summary>
        public int ModelSeat
            => _modelPlayer == null || _core == null ? -1
             : (ReferenceEquals(_modelPlayer, _core.Player1) ? 0 : 1);

        /// <summary>当前决策座次（0=P1 / 1=P2；未初始化/终局 -1）。</summary>
        public int DecisionSeat => SeatOf(_loop.Decider);

        public TideHeadlessDriver()
        {
            // 决策循环钩子（2026-11-27 S1 抽取后 driver 侧外挂，时位与原内联调用逐位一致）：
            // B4 行为仪表——动作引擎应用成功后、推进前即时计（原 Step 内联 TrackModelBehavior）。
            _loop.AfterActionApplied = TrackModelBehavior;
            // 订阅终局（全局事件总线；Dispose 反订阅，避免跨局泄漏）
            EventManager.Instance.Subscribe<GameOverEvent>(OnGameOver);
            // 2026-12-01：战斗伤害记账订阅已随「0.5 修正」删除（Φ 自身即权威价，不再另设修正）。
            // 2026-12-01 行为项：召唤衍生物 / 英雄技能成功各 +1（用户定案「行为 +1」，非卡计价）
            EventManager.Instance.Subscribe<HeroSkillActivatedEvent>(OnBonusHeroSkill);
            // 2026-11-23 考察项（用户口径）：与**已横置**单位战斗时不吃反击伤害
            //（规则出处 `CardPipelineVerifier.Combat.cs` 8c：「普通横置不反击」；
            //  警戒 Vigilance 例外——已横置仍反击，故仍算 risky）。
            // 这一项反映模型是否理解「先横置、再打」——安全伤害 vs 挨反伤。
            EventManager.Instance.Subscribe<AttackDeclarationEvent>(OnAttackDeclared);
            // S3-3（2026-11-26 二期 §5）：链进度里程碑闩位——事件层按座位记账（含脚本回合；
            // λ=0 时闩位照常，info.chainBits 免费仪表）。
            EventManager.Instance.Subscribe<CardPlayEvent>(OnChainCardPlay);
            EventManager.Instance.Subscribe<CardPlayEvent>(OnMaskCardPlay); // 动作预测 S4：打出事件计分
            EventManager.Instance.Subscribe<ElementPoolAddEvent>(OnChainPoolAdd);
            EventManager.Instance.Subscribe<CardZoneChangeEvent>(OnChainZoneChange);
        }

        /// <summary>2026-11-23：攻击宣言记账（**先记全量**再分流，便于排查"事件到底有没有发"）。
        /// safe = 目标已横置且无警戒（不吃反击）；risky = 未横置/有警戒（吃反击）；face = 打角色。
        /// 归属判定用 `Attacker.GetController()`（比 AttackingPlayer 引用更稳，2026-11-23 实测后者恒 0）。</summary>
        private void OnAttackDeclared(AttackDeclarationEvent e)
        {
            if (e == null) return;
            _mAtkAny++;                       // 全量计数：0 = 事件没发/没订阅上
            if (_debugB4)
                Console.WriteLine($"[B4-atk] target={(e.Target is Card c0 ? c0.ID : (e.Target is Player pl ? "P:" + pl.Name : "?"))} "
                    + $"atk={(e.Attacker as Card)?.ID ?? "?"} ctrl={(e.AttackingPlayer != null ? e.AttackingPlayer.Name : "null")} "
                    + $"mine={(e.Attacker is Card ac && _modelPlayer != null && ReferenceEquals(ac.GetController(), _modelPlayer))}");
            bool mine = e.Attacker is Card ac2
                        && _modelPlayer != null && ReferenceEquals(ac2.GetController(), _modelPlayer);
            if (!mine)
            {
                // 兼容：Attacker 非卡（角色直攻）时退回 AttackingPlayer 判定
                if (!(e.AttackingPlayer != null && ReferenceEquals(e.AttackingPlayer, _modelPlayer))) return;
            }
            if (e.Target is Card tc)
            {
                bool tapped = tc.IsTapped();
                bool vigilant = tc.HasKeyword(CardCore.Attribute.KeywordRules.Vigilance);
                if (tapped && !vigilant) _mAtkSafe++;
                else _mAtkRisky++;
            }
            else if (e.Target is Player) _mAtkFace++;
        }

        /// <summary>2026-12-01 行为项②：英雄技能**成功发动** = +1/次（凭空用一张法术，速度 0 而非速度 2；
        /// 与技能主动效果无关）。事件只在真正发动成功时发（`HeroSkillSystem.ActivateAsync` 尾部）。</summary>
        private void OnBonusHeroSkill(HeroSkillActivatedEvent e)
        {
            if (e?.Player == null) return;
            if (ReferenceEquals(e.Player, _loop?.Decider)) _bonusSkillStep++;
        }

        /// <summary>初始化一局（自对弈：双方座位都由模型驱动）。返回首个决策点观测。
        /// rngSeed（2026-11-22 评估协议 v2）：非 null 重播双随机流，缺省不重播。
        /// skillCardId1/2（2026-11-22 阶段 D2a）：显式英雄技能卡（主题卡组正牌技能——与
        /// TideSim/挑战/联机同源 DeckData.skillCardId）；null = AutoPickSkillCard 旧径。</summary>
        public TideStepResult Reset(List<CardData> deck1, List<CardData> deck2, int? rngSeed = null,
            string skillCardId1 = null, string skillCardId2 = null,
            int skillEffectIndex1 = 0, int skillEffectIndex2 = 0)
            => ResetCore(deck1, deck2, null, rngSeed: rngSeed,
                skillCardId1: skillCardId1, skillCardId2: skillCardId2,
                skillEffectIndex1: skillEffectIndex1, skillEffectIndex2: skillEffectIndex2);

        /// <summary>
        /// 初始化一局 vs 脚本对手：modelIsP1 指定模型座次，另一座位整回合由 SimpleAI 自动打
        /// （opponentStrategy 注入决策偏好——主题评估传 AiStrategy.AutoMatch(对手卡组)，缺省通用）。
        /// obs/合法动作/reward 恒为模型视角（Python 只见模型决策点）；
        /// 响应窗口（D2c 2026-11-22，取代旧「双侧自动让过」）：模型座候选>0 停靠问模型、
        /// 脚本座走策略响应（PickFor）。D2d（2026-11-22 对手回合响应停靠）：脚本回合异步链
        /// （TakeTurnAsync 不阻塞），链内响应窗对模型座同样停靠（AiAsyncResponder→TCS，
        /// Step 续跑）——ΔΦ 弧长与 D2c 前口径差异 = 双方回合内的连锁步；
        /// 非终局塑形的 ΔΦ 口径为「模型行动 + 对手整回合响应」的弧长，终局 ±1 仍按模型胜负。
        /// rngSeed（2026-11-22 评估协议 v2）：非 null → 经 InitGame 同种子重播双随机流
        /// （GameRng 效果随机 + ZoneContainer 洗牌）——同种子同卡组同座次 = 逐局可精确重播，
        /// 配对评估（两检查点打同一批对局）的前提；缺省 null 沿用旧行为不重播。
        /// skillCardId1/2（2026-11-22 阶段 D2a）：显式技能卡（正牌主题技能），null = AutoPick 旧径。
        /// </summary>
        public TideStepResult Reset(List<CardData> deck1, List<CardData> deck2, bool modelIsP1,
            AiStrategy opponentStrategy = null, int? rngSeed = null,
            string skillCardId1 = null, string skillCardId2 = null, int greenPrefix = 0,
            int greenPrefixMode = 0, int skillEffectIndex1 = 0, int skillEffectIndex2 = 0)
            => ResetCore(deck1, deck2, modelIsP1, opponentStrategy, rngSeed: rngSeed,
                skillCardId1: skillCardId1, skillCardId2: skillCardId2,
                greenPrefix: greenPrefix, greenPrefixMode: greenPrefixMode,
                skillEffectIndex1: skillEffectIndex1, skillEffectIndex2: skillEffectIndex2);

        /// <summary>
        /// 初始化一局全脚本对局（协议 opponent="script"，2026-11-22 「绿打红 0%」归因取证）：
        /// 双方整回合由各自 SimpleAI(AutoMatch(己方卡组)) 自动打到终局——reset 请求即跑完整局，
        /// 返回恒为终态（done=true；reward=0 占位，胜负由 Python 按 info.winner×info.modelSeat 判，
        /// 不发 step）。modelSideIsP1 只决定 info.modelSeat 回显（modelTheme 卡组侧座次——胜率统计
        /// 口径同 vs 模式，可与 0/96 模型矩阵同表对比）。
        /// 环境语义与 vs 模式逐项对齐（归因实验的立身之本）：卡组装载/InitGame/后手护甲补偿/棋盘接线
        /// 同 ResetCore；手牌上限弃牌双座自动代选（无模型座停靠）。
        /// **阶段 D 修复（2026-11-22）后与 vs 模式的语义差异**：D2c 起 vs 模式脚本座同样经
        /// AiStrategyRegistry+AiResponder 走策略响应（同一装配，见 ResetCore vs 分支）——脚本局与
        /// vs 局的响应口径已收敛；剩余差异 = 脚本局无模型座（整局脚本驱动、弃牌自动代选），
        /// vs 局模型座停靠决策；技能卡两模式均可显式传正牌主题技能。
        /// 棋盘绑定（D1）两种模式已统一：_aiCtrl.BindBoard(_board)。
        /// rngSeed 同 vs 模式 Reset（2026-11-22 评估协议 v2）：非 null 重播双随机流，脚本局同样可钉。
        /// </summary>
        public TideStepResult ResetScriptGame(List<CardData> deck1, List<CardData> deck2, bool modelSideIsP1,
            int? rngSeed = null, string skillCardId1 = null, string skillCardId2 = null,
            int skillEffectIndex1 = 0, int skillEffectIndex2 = 0)
            => ResetCore(deck1, deck2, modelSideIsP1, null, scriptVsScript: true, rngSeed: rngSeed,
                skillCardId1: skillCardId1, skillCardId2: skillCardId2,
                skillEffectIndex1: skillEffectIndex1, skillEffectIndex2: skillEffectIndex2);

        private TideStepResult ResetCore(List<CardData> deck1, List<CardData> deck2, bool? modelIsP1,
            AiStrategy opponentStrategy = null, bool scriptVsScript = false, int? rngSeed = null,
            string skillCardId1 = null, string skillCardId2 = null, int greenPrefix = 0,
            int greenPrefixMode = 0, int skillEffectIndex1 = 0, int skillEffectIndex2 = 0)
        {
            // 变形目标形态解析器：组合根注入（镜像 AiBattleDriver / BattleController）
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;

            // D2d（2026-11-22）：上局残留的停靠链清引用——悬挂的 TCS 不完成（不在旧核心状态上
            // 续跑，链随本驱动引用断开交 GC）；泵在途标记防御性复位（internal set 同程序集可写，
            // 旧泵 finally 永不回=false 会令新局相位窗泵全部让路）。
            // 2026-11-27 S1：随决策循环迁 BattleDecisionLoop.DetachParkedChains（位置不变——InitGame 前防御位）。
            _loop.DetachParkedChains();

            _core = GameCore.Instance;
            // RL 环境（2026-10-07 卡牌化口径）：双方 deck 挑一张合格法术充当技能——
            // **阶段 D2a（2026-11-22）**：显式 skillCardId 优先（主题卡组正牌技能，与
            // TideSim DeckSim/挑战/联机同源 DeckData.skillCardId）；null 才 AutoPick（卡组内最低锚价法术——
            // 随机 30/掺卡等无构筑配置卡组的旧径）。此前 headless 恒 AutoPick，主题局技能
            // 与 TideSim 分叉（绿·牺牲→卡组内最便宜法术），是「脚本绿在 headless 被削」的
            // 首要嫌疑（红绿0胜归因计划 D2a/§3 阶段 D）。
            // rngSeed（2026-11-22 评估协议 v2）：透传 InitGame 重播双随机流（效果+洗牌），
            // null = 不重播（训练热路径旧行为）
            string skill1 = skillCardId1;
            string skill2 = skillCardId2;
            int skillEffect1 = skillEffectIndex1;
            int skillEffect2 = skillEffectIndex2;
            if (skill1 == null) skill1 = HeroSkillSystem.AutoPickSkillCard(deck1, out skillEffect1);
            if (skill2 == null) skill2 = HeroSkillSystem.AutoPickSkillCard(deck2, out skillEffect2);
            _core.InitGame(CardLoader.BuildDeck(deck1, 1), CardLoader.BuildDeck(deck2, 1),
                rngSeed: rngSeed,
                skillCardId1: skill1, skillCardId2: skill2,
                skillEffectIndex1: skillEffect1, skillEffectIndex2: skillEffect2);
            // 规则对齐（2026-11-20，AI训练说明 §4.6；2026-12-03 改版：护甲→临时护甲；**2026-12-23 D2 回迁：
            // 后手补偿改回 +SecondPlayerArmorBonus 层永久护甲 ArmorCounter**——10 层临时护甲让先手 T1 攻击恒零推进）：
            // 后手（P2）开局 +SecondPlayerArmorBonus 层护甲——与 AiDuelRunner（TideSim/窗口批量）/联机/本地对局同口径。
            // 此前 headless 缺失导致训练分布 ≠ 实战，
            // 且六格 P1 虚高（脚本 P2 少甲）/P2 虚低（模型 P2 少甲）——补偿改版后同口径续保。
            if (GameCore.SecondPlayerArmorBonus > 0)
                _core.Player2.AddCounters(CardCore.Attribute.KeywordRules.ArmorCounter,
                    GameCore.SecondPlayerArmorBonus, _core.Player2);
            _core.Player1.IsAI = true; // 目标/范围选择自动应答（不弹窗，异步同步完成）
            _core.Player2.IsAI = true;
            _modelPlayer = modelIsP1.HasValue ? (modelIsP1.Value ? _core.Player1 : _core.Player2) : null;
            _aiCtrl = modelIsP1.HasValue ? new BattleController() : null;
            SimpleAI simpleAI = null; // vs 模式脚本对手（每局按注入策略重建；2026-11-27 S1 随决策循环经 BeginGame 注入 loop）
            if (modelIsP1.HasValue)
            {
                simpleAI = new SimpleAI(opponentStrategy); // vs 模式：每局按注入策略重建（自对弈不用）
                // 阶段 D2c（2026-11-22 模型侧响应停靠）：vs 模式脚本座响应接线——镜像 AiDuelRunner/
                // D2b 脚本局：AiStrategyRegistry.Bind(脚本玩家) + ResponseWindowService.AiResponder=PickFor。
                // 两处消费：① 决策循环响应窗口的脚本座（GameActions.TryApplyAiResponse 单轮决策+应用）；
                // ② 脚本回合内引擎响应窗泵——脚本座策略响应，与 TideSim 同源。模型座不绑定——
                // PickFor 查不到返回 null，回落 DefaultAiRespond 守卫启发（模型的响应决策权不被同步口代行）。
                // 每局 Clear 重绑（Player 每局新建，不清会跨局累积泄漏）；Dispose 还原全局 responder。
                AiStrategyRegistry.Clear();
                AiStrategyRegistry.Bind(ReferenceEquals(_modelPlayer, _core.Player1) ? _core.Player2 : _core.Player1,
                    simpleAI.Strategy); // SimpleAI 构造口单源（null 回落 General）
                ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;
                // D2d（2026-11-22 对手回合响应停靠）：注册引擎异步响应口——脚本回合（链在途且回合方
                // =脚本）的模型座停靠问模型（loop.OnEngineAsyncResponse 内分流：其余语境返回完成态的
                // 同步决策 DecideAiResponse=未注册原路，零漂移）。未注册该口的模式（自对弈/脚本局）
                // 泵走旧同步链，逐位不变。
                ResponseWindowService.AiAsyncResponder = _loop.OnEngineAsyncResponse;
                // 2026-12-09（用户定案 A）：模型座的小精灵减费落点按「先给归根、归根用过才给阿格洛斯」排
                //（见 ModelSeatTargetOrder；作用域 = 路线局刻度 ≥5，其余照旧）。不接管时模型座的这类请求走的是
                // AiOrder 里**对手策略**的闭包（它由脚本座在自己回合开头装上、不卸载）：打红 = 手牌原序，
                // 折扣被手牌最前那张吸走。
                // 全局静态钩子：Dispose 清，自对弈/脚本局不装。
                // 开关 `TIDE_SEAT_ORDER`（2026-12-09，默认开；`=0` 不装）：对照评估/复现修复前的环境用——
                // 不装 = 模型座的自动选目标照旧被 AiOrder（对手策略闭包）代排。进程级环境变量，只影响
                // 训练/评估驱动。
                TargetSelectionService.AiOrderOverride =
                    Environment.GetEnvironmentVariable("TIDE_SEAT_ORDER") == "0" ? null : ModelSeatTargetOrder;
                M3SeatOrderHookOn = TargetSelectionService.AiOrderOverride != null; // 2026-12-10：教师尾段「精灵」步的前置读数
            }
            else
            {
                // 自对弈不注册（模型两座都走本驱动的响应循环）；残留回调清零防上局 vs 局串入
                ResponseWindowService.AiAsyncResponder = null;
                TargetSelectionService.AiOrderOverride = null;
                M3SeatOrderHookOn = false;
            }

            // 棋盘占用层（派生，单向读核心）：为碾压关键词注入邻接解析 + 连接光环接线（核心不绑棋盘，宿主接线）
            _board?.Dispose();
            GameBoard.LinkAuraSystem.Detach(); // 上局接线归零（静态扩展点惯例）
            _board = new GameBoard.BoardState(_core, _core.Player1, _core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            // v20（2026-11-20 计划 §2.4 装配缺口修复）：MoveUnitRules 接线——与 AiDuelRunner/
            // BattleController 同口。此前训练环境读不到 MoveUnitRules.Current → 召唤聚集回落
            // first-free、P2 永久物落格退化几何全格不筛占用、移动行恒空——本 Attach 后
            // 召唤落位计划/永久物钉格/移动行在训练中真正生效。
            GameBoard.MoveUnitRules.Attach(_board);
            CombatSystem.AdjacentResolver = _board.FlankNeighbors; // 碾压=左右同排生物（2026-10-04 语义修订）
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole; // 碾压攻角色=角色格左右邻格（2026-10-16 改版）
            BranchEngines.UnityAdjacentCountOf = _board.AdjacentOccupantCount; // 团结=六邻单位数（2026-10-20 效果序位换轴）
            GameBoard.LinkAuraSystem.Attach(_board); // 连接光环（三轨制）：箭头指向格占据者享受 linkAuras
            // 阶段 D1（2026-11-22 红绿0胜归因计划）：脚本侧 BattleController 绑定同一棋盘——
            // 镜像 AiDuelRunner.AttachBoard 的 ctrl?.BindBoard。此前 Board=null，SimpleAI 的
            // TryPinPlacement 直接跳过（出永久物不钉格，策略落格/未来聚集布局失效）。
            // vs 模式与脚本局统一绑定：模型自身落格走动作空间+MoveUnitRules，不经此口，零影响。
            _aiCtrl?.BindBoard(_board);

            // 2026-11-23 行为仪表：每局清零（B4「牺牲+回收」/ 14 费大哥落地计数）
            _mSac = _mRec = _mAgros = _mAgrosTurnMin = _mChain = 0;
            _m1Picks = _m1Done = _m1UnguidedPicks = _m1UnguidedDone = 0;   // 分步编码 M1：本局模型侧 M1 识别/释放计数
            _m1Miss = _m1Abort = _m1UnguidedMiss = _m1UnguidedAbort = 0;     // 2026-12-07：漏判/中止（二元判断的另一半）
            _m1WindowAnswered = false;                                       // 2026-12-07：窗口每局只答一次
            _m1JudgeYes = _m1JudgeNo = _m1JudgeKeyReady = 0;                  // 2026-12-07：判别闸（开/不开/标签）
            GreenPlan.M1JudgeAnswered = false;                                // 2026-12-07：新局重新问「能不能开」
            _m2JudgeYes = _m2JudgeNo = _m2JudgeKeyReady = 0;                  // 2026-12-07：M2 判别闸
            GreenPlan.M2JudgeAnswered = false;                                // 2026-12-07：新局重新问「能不能开 M2」
            GreenPlan.ResetM1Completed();                                     // 2026-12-07：M2 前置「M1 已完成」新局清零
            // P1 路线宏教师（2026-12-07）：新局清零——一次判闩、M1/M2 宏执行状态
            GreenPlan.ResetRoute();
            _routeEvaluated = false;
            _routeM1 = 0;
            _routeM2 = 0;
            _m2GateLoggedTurn = -1;                                           // 2026-12-08：新局重置闸诊断回合
            // P2 单步教师（2026-12-07）：路线内步数/教师命中数每局清零（计划 §2.2 重置口径）
            _teacherSteps = 0;
            _teacherHits = 0;
            _mPrefixed = _mPrefixTimeout = _mPrefixSetupFail = 0;
            _mPrefixAgros = 0;                                           // 2026-12-10：全代打交棒读数新局清零
            _mGreenKeys = _mPrefixTurn = 0;
            _mGreenPayoff = 0; _mGreenT5Captured = false;
            GreenPlan.ReturnCastPlayer = null; // B 阶段尾段判据：新局清零（防上一局残留）
            GreenPlan.ReturnCastTurn = 0;      // 2026-12-05：引导第二段「本回合是否已归根」同批清零
            GreenPlan.SacrificeCastTurn = 0;   // 2026-12-05：引导「献完再铺」判据同批清零
            GreenPlan.BloomCastPlayer = null;  // P0 引导判据（本回合是否已打沃土）：新局清零
            GreenPlan.BloomCastTurn = 0;
            _mPhiBefore = _mPhiAfter = _mBehavior = 0f;
            _mSacSeen = false;
            // 动作预测 S4：mask 事件奖励每局清零（分值/上次 mask/已付解锁/本步行动方）
            _maskScore[0] = _maskScore[1] = 0f;
            _maskPrevUnmet.Clear();
            _maskUnlocked.Clear();
            _maskActorSeat = -1;
            _maskScoreAtStepStart = 0f;
            _maskRewardSum = 0f;
            // K1 时限奖励每局清零
            _heroBonus[0] = _heroBonus[1] = 0f;
            _heroDeadlinePaid[0] = _heroDeadlinePaid[1] = false; // 2026-12-07：时限奖励只付首次落地
            _heroBonusAtStepStart = 0f;
            _heroRewardSum = 0f;
            // 2026-11-23 追加：红/绿招牌操作（成长 / 法术斩杀线）每局清零
            _mGrow = _mBlood = _mBomb = _mCombo = 0;
            _mLandT1 = _mLandT3 = -1;
            _mSpellTurn = -1;
            _mBloodThisTurn = _mBombThisTurn = false;
            // 2026-11-23 考察项：攻击目标分类（safe/risky/face）每局清零
            _mAtkSafe = _mAtkRisky = _mAtkFace = _mAtkAny = 0;
            // 信念批次：信念头「本步出牌」标签每局清零（BuildResult 回传）
            _lastPlaySeat = _lastPlayType = -1;
            // S3-3（2026-11-26 二期）：链进度闩位/主题每局清零重识别（deck1=P1 / deck2=P2）
            _chainBits[0] = _chainBits[1] = 0;
            _seatTheme[0] = DetectTheme(deck1);
            _seatTheme[1] = DetectTheme(deck2);
            _redSpellTurn[0] = _redSpellTurn[1] = -1;
            _redBlood[0] = _redBlood[1] = _redBomb[0] = _redBomb[1] = false;
            _freeRejectionKeys.Clear(); // 2026-11-29：每局重置「首次拒绝免罚」键集
            // P3（2026-11-19 §4.1 建·A0 2026-11-24 逐张弃）：模型座手牌上限弃牌改停靠决策
            //（DiscardChoice 行=每张手牌一行，引擎有界循环逐张推进）——
            // 自对弈（_modelPlayer=null）双座皆模型；vs 模式仅模型座。
            HandLimitDiscardGate.Reset();
            HandLimitDiscardGate.Bind(p => _modelPlayer == null
                || ReferenceEquals(p, _modelPlayer));

            // 决策循环每局装配（2026-11-27 S1）：停靠链/循环治理状态归零 + 本局引用注入
            //（原 ResetCore 内联的终局/停靠/摘除/L1-L2 状态复位全部在 loop.BeginGame——
            // 须在任何 Advance/Apply/BuildStop 之前；scriptVsScript 的终态与枚举同样依赖 loop）。
            _loop.BeginGame(_core, _board, _modelPlayer, _aiCtrl, simpleAI);
            TraceBegin(modelIsP1, scriptVsScript); // 2026-12-07 P1 探针：局边界（默认关）

            // G2-a（2026-12-02，docs/AI训练_实施规划 §5A.3 ①）：绿座位前缀重放——脚本替模型
            // 打到「Payoff 可完成态」（CanStart 与执行器/LAE 同一前置）再交棒；prefix=0=旧行为。
            // 用「状态条件」而非固定 k 回合：脚本 T4 gating 67%，固定回合会把段切一半。
            // 只开绿×红（规划 §5A.3 风险条：其他格照常自然起局，不做全局切档）。
            // 例外（2026-12-10）：prefixMode=4（M1–M3 全代打）对**所有对手主题**开——它不是 G2 的
            // 课程前缀，是「固定成果」口径本身（游戏内 RouteProxyAiDriver 对任何对手都代打），两边须一致。
            bool routeProxy = greenPrefixMode == 4;
            if (!scriptVsScript && greenPrefix > 0 && _modelPlayer != null && simpleAI != null
                && _seatTheme[SeatOf(_modelPlayer)] == "green"
                && (routeProxy || _seatTheme[1 - SeatOf(_modelPlayer)] == "red"))
                RunGreenPrefix(deck1, deck2, simpleAI, greenPrefix, greenPrefixMode);

            if (scriptVsScript)
            {
                // 全脚本局（2026-11-22 归因取证）：双方 SimpleAI(AutoMatch(己方卡组))；无模型座停靠
                // ——手牌上限弃牌双座自动代选（否则 EnforceHandLimitAsync 挂起死等永不来的 step）；
                // _modelPlayer 保留（info.modelSeat 回显 modelTheme 侧座次），但决策全部由脚本接管。
                // 阶段 D2b（2026-11-22）：镜像 AiDuelRunner 的响应接线——AiStrategyRegistry.Bind +
                // ResponseWindowService.AiResponder=PickFor。此前响应窗 AiResponder=null → 引擎回落
                // 内置守卫启发（DefaultAiRespond），脚本侧**没有策略响应**（RespondPlay/归根回收等
                // 反制类决策全缺）——TideSim 基线是有策略响应的口径，这是脚本局语义分叉的主嫌之一。
                // D2c（2026-11-22）起 vs 模式在 ResetCore vs 分支同样装配（模型座停靠+脚本座 PickFor），
                // 本 finally 清零后由 vs 局 reset 重新装配——两种模式同一响应口径。
                var s1 = AiStrategy.AutoMatch(deck1);
                var s2 = AiStrategy.AutoMatch(deck2);
                _scriptAi1 = new SimpleAI(s1);
                _scriptAi2 = new SimpleAI(s2);
                AiStrategyRegistry.Bind(_core.Player1, s1);
                AiStrategyRegistry.Bind(_core.Player2, s2);
                ResponseWindowService.AiResponder = AiStrategyRegistry.PickFor;
                HandLimitDiscardGate.Bind(p => false);
                // S3-0a/0b（2026-11-26 二期 §5）：脚本局引擎侧动作行探针——启用（TIDE_PROBE_ACTIONS /
                // 编辑器静态赋值）才落流；未启用=零开销零行为。未启用时内联读取属性避免目录扫描。
                if (!string.IsNullOrEmpty(ScriptActionProbe.ActionsLogPath))
                    ScriptActionProbe.BeginGame(_core, deck1, deck2, rngSeed, "script");
                // S3-2（2026-11-26 二期 §5）：脚本 BC 录制（拦截匹配，见 ScriptBcRecorder 头注）——
                // 同一 scriptVsScript 驱动环，OutputDir 未设=零开销
                if (!string.IsNullOrEmpty(ScriptBcRecorder.OutputDir))
                    ScriptBcRecorder.BeginGame(_core, _board, rngSeed, deck1, deck2);
                try
                {
                    RunScriptGameToEnd();
                }
                finally
                {
                    // 镜像 AiDuelRunner.Run 的 finally：注册表/响应器归零，防串入后续局
                    //（vs 局 reset 自带重装配，见上方 vs 分支；D2d 异步口一并清）
                    AiStrategyRegistry.Clear();
                    ResponseWindowService.AiResponder = null;
                    ResponseWindowService.AiAsyncResponder = null;
                    ScriptActionProbe.EndGame(_loop.Winner, _loop.Reason); // S3-0a：流收尾（未启用=零操作）
                    ScriptBcRecorder.EndGame(_loop.Winner, _loop.Reason,
                        _core?.TurnEngine?.TurnNumber ?? 0);      // S3-2：BC 流收尾（未启用=零操作）
                    TraceEnd();                                   // 2026-12-07 P1 探针：脚本局终态行（默认关）
                }
                return BuildResult(0f);
            }

            _loop.AdvanceToDecision();
            return BuildResult(0f);
        }

        /// <summary>执行一步：应用动作下标 → 结算/响应窗口 → 推进 → 算奖励 → 返回下一决策点。
        /// 2026-11-27 S1：决策点循环（动作应用分支 / 推进 / 响应窗停靠 / L1-L3 收口 / 停靠枚举）
        /// 已抽 BattleDecisionLoop.Apply/BuildStop（逐行迁移零改动）；本方法只保留训练侧职责——
        /// 奖励（λ·ΔΦ / S3-3 链势能 / 终局 ±1）与协议组装。状态码↔原早退路径逐位对应：
        /// Rejected=引擎拒绝摘除（扣分），OutOfBounds/StallDraw/GateOpen/GatePending=原 BuildResult(0f)。</summary>
        public TideStepResult Step(int actionIndex)
        {
            if (_loop.IsGameOver) return BuildResult(0f); // 已终局：无动作可执行

            var me = _loop.Decider ?? _core.TurnEngine.TurnPlayer; // 本步决策座次（Main=回合玩家 / 响应=优先权方）
            // 2026-11-23 成长指标：本步动手前的 T1/T3 地数快照（红/绿招牌操作分析用）
            SnapshotGrowth(me);
            TraceTurn(); // 2026-12-07 P1 探针：模型方回合边界轨迹（默认关）
            // 2026-12-01：战斗伤害「0.5 修正」记账整段删除——Φ 的角色生命 0.6/点、生物属性 0.5/点
            // 就是唯一权威价（docs/计价与塑形_统一口径 §2.2；旧修正在此会二次扣减并错归因）。
            // 2026-12-01 行为项：每步清零（本步内的召唤/技能成功由事件处理器累加）
            _bonusSkillStep = 0;
            // 信念批次：本步出牌信念标签清零（OnChainCardPlay 在本步内写入最后一张）
            _lastPlaySeat = _lastPlayType = -1;
            // 2026-11-23 用户定案（塑形口径 v2）：势能改为 **含手牌**——与定价体系对齐
            //（手牌每张固定 3 费、地牌每块 2 费、横置产元素 +1——抽牌/墓地回收各 +3/张，
            //  权重=FieldValueReward A4 2026-11-24 定案值，旧「一张卡≈2费」口径已废弃）。
            // 旧 2026-09-22「剔除手牌」是为抑制"摸牌白拿奖励"，但那条已由 λ 0.05→0.005 与
            // 「横置=产出元素」新口径取代；若再出现拖局刷塑形，回滚点=此处改回 false。
            // λ=0 基线跳过计算（非终局奖励恒 0，势能白算）
            // 2026-12-01 红预组专用：红座位角色生命 0.6 → 2.0/点（该座位 Φ 双方生命同权），
            // 其余座位仍 0.6——见 FieldValueReward.RedAggroLifeWeight。
            // 2026-12-04 用户定案：绿座位地价不再特殊（v24 的 3.0 退役）——与全局同为 2.0/块，
            // 铺地净 −3+2=−1，横置产元素 +1 才补回。见 FieldValueReward.GreenSeatLandWeight。
            // 2026-12-06：绿座位另加「地牌上限」Φ 项（GreenSeatLandCapWeight，默认 0.5/点）。
            int meSeatForLife = SeatOf(me);
            float lifeWeight = (meSeatForLife is >= 0 and <= 1 && _seatTheme[meSeatForLife] == "red")
                ? FieldValueReward.RedAggroLifeWeight
                : FieldValueReward.LifeWeight;
            float landWeight = (meSeatForLife is >= 0 and <= 1 && _seatTheme[meSeatForLife] == "green")
                ? FieldValueReward.GreenSeatLandWeight
                : FieldValueReward.LandTokenWeight;

            // 2026-12-06（用户口径：早盘杠杆加给沃土）：绿座位把「地牌上限」计入 Φ——
            // 上限只由沃土 +2/张抬，等价于给沃土一个状态型奖励（非固定奖金）。其它座位 0=旧行为零差。
            float landCapWeight = (meSeatForLife is >= 0 and <= 1 && _seatTheme[meSeatForLife] == "green")
                ? FieldValueReward.GreenSeatLandCapWeight
                : 0f;
            float before = _shapingLambda > 0f
                ? FieldValueReward.ComputePotential(_core, me, includeHand: true, lifeWeight: lifeWeight, landWeight: landWeight, landCapWeight: landCapWeight)
                : 0f;
            // P0（2026-11-29 恢复）：链进度势能基线——本步动手前 decider 的闩位（独立于 λ·ΔΦ）
            int chainBefore = SeatOf(me) is >= 0 and <= 1 ? _chainBits[SeatOf(me)] : 0;

            // 动作预测 S4（v23 2026-11-29 晚用户口径）：事件奖励——本步行动方登记 + 起始分值快照。
            // 分值在本步内由两类事件累加：①从手牌打出（OnMaskCardPlay，事件即时）；
            // ②解锁（BuildResult 在新停靠点上扫手牌 mask 0 跃迁）。收尾在 BuildResult 里
            // 按 λ×(score_now − score_at_step_start) 记奖励——只增不减。
            int maskActorSeat = SeatOf(me);
            _maskActorSeat = maskActorSeat is 0 or 1 ? maskActorSeat : -1;
            _maskScoreAtStepStart = _maskActorSeat >= 0 ? _maskScore[_maskActorSeat] : 0f;
            _heroBonusAtStepStart = _maskActorSeat >= 0 ? _heroBonus[_maskActorSeat] : 0f;
            // 分步编码 M1（2026-12-05）：执行器在这步内若跑通 M1，M1SuccessSeq 会自增——
            // 记下基线，本步末用差值判「释放成功」。
            int m1SeqBefore = GreenOptionExecutor.M1SuccessSeq;
            // 2026-12-07：M1 窗口快照——本步动作**前**窗口是否开着（= 模型这一步在回答
            // 「要不要开」）。只有刻度 1 首决策可能为真；响应停靠/对手回合恒 false
            // （M1ShouldStart 要求 TurnPlayer==me 且池=0）。
            bool m1WindowOpen = GreenPlan.M1ShouldStart(_core, me);
            // 2026-12-07 判别闸快照（`TIDE_M1_JUDGE_GATE=1` 时）：本步是否要模型回答「能不能开」。
            // 闸开时窗口内**无条件**问（key 不齐也问）；m1GateKeyReady = 标签（动作前 key 齐否）。
            bool m1GateOpen = GreenPlan.M1JudgeWanted(_core, me);
            bool m1GateKeyReady = m1GateOpen && GreenPlan.StartupKeyReady(_core, me);
            // 2026-12-07 M2 判别闸（用户口径 M1/M2 都打开）：label = 动作前 CanStart(ModeOpenT4)
            // （含 key=沃土+归根、预铺/彩色账单/可付）；窗口 = 刻度 3 首决策。
            bool m2GateOpen = GreenPlan.M2JudgeWanted(_core, me);
            bool m2GateReady = m2GateOpen
                && GreenOptionExecutor.CanStart(_core, me, GreenOptionExecutor.ModeOpenT4);

            // 决策循环单源：应用→推进→L1 指纹（loop 内；B4 仪表经 AfterActionApplied 钩子在
            // 推进前即时计——与原 Step 内联位逐位一致，回合号口径不变）
            var outcome = _loop.Apply(actionIndex);
            if (_loop.IsGameOver) TraceEnd(); // 2026-12-07 P1 探针：终局行（默认关）

            // 2026-12-04 P0 诊断：绿 T5 窗口逐步动作留痕（动作类型/卡名 + 池/cap/手）——
            // 用来回答「引导铺到 10 之后模型到底选了啥、为什么没在 T5 献+归根」。
            // 2026-12-08（用户口径：看 M1/M2 成功后的 M3 打了什么）：条件放宽到刻度 ≥3，
            // 即 M2 之后的整个 M3 段都留痕（仍只在 TIDE_DEBUG_GREEN=1 时输出）。
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1"
                && _core?.TurnEngine != null && _loop.Decider != null
                && SeatOf(_loop.Decider) is >= 0 and <= 1 && _seatTheme[SeatOf(_loop.Decider)] == "green"
                && GreenPlan.TurnScale(_core, _loop.Decider) >= 3)
            {
                var la = _loop.LastAction;
                Console.WriteLine($"[green-act] t={GreenPlan.TurnScale(_core, _loop.Decider)} pool={GreenPlan.TotalLands(_core, _loop.Decider)}"
                    + $" cap={_core.ElementPool.GetLandCap(_loop.Decider)}"
                    + $" hand={(_core.ZoneManager.GetCards(_loop.Decider, Zone.Hand)?.Count ?? 0)}"
                    + $" act={la.Type}:{GreenPlan.NameOf(la.Card) ?? "-"} mode={la.ModeIndex} tg={la.Targets?.Count ?? 0} -> {outcome.Status}");
            }

            // 奖励：终局 ±1 主导（不再叠加塑形，避免 Φ 在终局无界）；λ=0 基线非终局恒 0
            //（纯终局口径——塑形与无进展扣分全部关闭）；否则势能塑形 λ·ΔΦ
            float reward;
            if (outcome.Status == LoopStepStatus.Rejected)
            {
                // 引擎拒绝（枚举/引擎口径漂移）：**本局同一卡/动作首次免罚**（2026-11-29 用户定案——
                // 允许「先尝试出牌、被拒后再反推缺哪块地」的探索）；重复尝试同一无效动作才扣
                // NoProgressPenalty（防确定性策略无限重试）。λ=0 基线恒 0。
                string key = RejectionKey(_loop.LastAction);
                reward = _shapingLambda > 0f && !_freeRejectionKeys.Add(key)
                    ? -BattleDecisionLoop.NoProgressPenalty : 0f;
            }
            else if (outcome.Status != LoopStepStatus.Advanced)
            {
                reward = 0f; // 越界/停滞判和/拾取开闸/闸内余步：原 Step 早退 BuildResult(0f)
            }
            else if (_loop.IsGameOver)
            {
                reward = ReferenceEquals(_loop.Winner, me) ? 1f : -1f;
            }
            else if (_shapingLambda <= 0f)
            {
                reward = 0f;
            }
            else
            {
                float after = FieldValueReward.ComputePotential(_core, me, includeHand: true, lifeWeight: lifeWeight, landWeight: landWeight, landCapWeight: landCapWeight); // v2 同口径（绿座位地价 2.0=全局；2026-12-06 加绿座位上限项）
                // 2026-12-01（「以塑形为唯一权威」收口）：删除 2026-11-23 的「战斗伤害 0.5 修正」——
                // Φ 已按角色生命 0.6/点、生物属性 0.5/点计价，再叠加修正会把打脸压到 0.1/点、
                // 打对方生物压到 0/点（自对弈 _modelPlayer=null 时还会把「打到我方」错记到对手侧）。
                // 与 docs/计价与塑形_统一口径 §2.2 一致（文档 2026-11-29 已登记删除，本次代码落地）。
                // 行为项（2026-12-01 用户定案）：召唤衍生物 +1/只、技能成功 +1/次——与横置地 +1 同族，
                // 同为 λ 缩放的结构性行为收益（不是势能差，登记为「有意改策略」的例外，见计价 §2.3）。
                float behavioral = _bonusSkillStep;
                // 行为项（2026-12-03 B 口径）：**攻击/守卫/横置产费的 −1 行为价已删**——横置改由
                // Φ 状态价 −0.5 承担（FieldValueReward.CardDynamicValue）；攻击/守卫的 +0.5 行为奖励
                // 同批删除，于是普通攻击净 −0.5 仍由「横置 −0.5」给出（12-01 的底价保留）。
                // 只保留「成功发动 +0.5」：主动效果发动成功的行为奖励（是否横置由效果自身决定，
                // 若发动横置则 Φ 再 −0.5，净 0）。
                switch (_loop.LastAction.Type)
                {
                    case TideActionType.Activate:
                    case TideActionType.RespondActivate:
                    case TideActionType.VoluntaryTrigger:
                        behavioral += 0.5f;
                        break;
                    // 2026-12-04 用户定案（取代同日 0.1×卡价方案）：**法术使用奖励按可选效果数分档**——
                    // 法术底盘奖励含「发动速度」（对手回合也能发动），对人类强、对模型无意义；
                    // 计算手牌消耗（3/张）时给法术单独补，减轻「手牌 −3 + 费用」的净惩罚。
                    // 分档（用户口径）：无抉择 +2；2 个可选效果 +1；3 个及以上 +0
                    //（模型能从多效果里挑当前最优，收益已自补，不再额外给）。
                    // 注：旧 `kind==2` 抉择字段 2026-10-31 P12 起废弃，现「多效果法术」= 卡上多条 effect。
                    case TideActionType.PlayCard:
                    case TideActionType.RespondPlay:
                        if (_loop.LastAction.Card is CardWrapper cw
                            && cw.GetData() != null && cw.GetData().Supertype == Cardtype.Spell)
                        {
                            int modes = cw.GetData().Effects?.Count ?? 0;
                            behavioral += modes <= 1 ? 2f : (modes == 2 ? 1f : 0f);
                        }
                        break;
                }
                reward = _shapingLambda * (after - before + behavioral);
                _mPhiBefore = before; _mPhiAfter = after; _mBehavior = behavioral;
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_PHI") == "1")
                    UnityEngine.Debug.Log($"[phi] seat={SeatOf(me)} act={_loop.LastAction.Type} before={before:F2} after={after:F2} d={after - before:F2} beh={behavioral:F3} reward={reward:F4}");
            }

            // 分步编码 M1（2026-12-05）：模型选中 M1 option 且引擎接受 → 识别正确 +1.0；
            // 同一步内 ExecuteM1Perfect 端态校验通过（M1SuccessSeq 增量）→ 释放成功 +2.0。
            // 识别口径用「Advanced」（引擎接受）。**失败（Rejected）与「没点」的信号在下一段**
            // （2026-12-07 补的 miss/abort）——旧注释「Rejected 不加分也不扣分」已被该段取代。
            var m1Action = _loop.LastAction;
            bool m1Picked = outcome.Status == LoopStepStatus.Advanced
                && m1Action.Type == TideActionType.GreenCycle
                && m1Action.ModeIndex == GreenOptionExecutor.ModeOpenT2;
            if (m1Picked)
            {
                // 判别闸开时，+1 识别奖励由下一段的 m1-judge 给（判对才给）；这里只给释放 +2。
                if (!GreenPlan.M1JudgeGate) reward += M1IdentifyReward * M1RewardScale;
                _m1Picks++;
                // 无引导局（greenGuide=0）单独计数：验收口径看这一列（引导局只证明会点，不证明会认）
                bool m1Unguided = GreenPlan.GuideMode == 0;
                if (m1Unguided) _m1UnguidedPicks++;
                int m1Delta = GreenOptionExecutor.M1SuccessSeq - m1SeqBefore;
                if (m1Delta > 0)
                {
                    reward += M1ReleaseReward * m1Delta * M1RewardScale; // 单步最多 1 次（M1 一局只有一个窗口）
                    _m1Done += m1Delta;
                    if (m1Unguided) _m1UnguidedDone += m1Delta;
                }
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m1-reward] turn={_core.TurnEngine.TurnNumber}"
                        + $" seat={SeatOf(me)} guide={GreenPlan.GuideMode} picked=1 done={m1Delta} total={reward:F2}");
            }
            // M1 判别闸（2026-12-07 用户口径「辅助只减操作负担、不减判断」）：模型回答「能不能开」，
            // 标签 = **动作前** key 是否齐（`StartupKeyReady`，不是执行成功——执行中止是执行器缺陷）。
            //   对：key 齐答开（+M1JudgeReward，执行成不成由执行器另算）/ key 不齐答不开（+M1JudgeReward）；
            //   错：key 不齐答开（−M1JudgeWrongYesPenalty；执行器 `m1:not-ready` 零改动拒绝）/
            //       key 齐答不开（−M1JudgeWrongNoPenalty；选不开后回全表，仍可正常铺地/出牌）。
            if (m1GateOpen)
            {
                GreenPlan.M1JudgeAnswered = true; // 每局只问一次（选开被拒也不再问）
                _m1JudgeKeyReady = m1GateKeyReady ? 1 : 0;
                bool m1GateYes = m1Action.Type == TideActionType.GreenCycle
                    && m1Action.ModeIndex == GreenOptionExecutor.ModeOpenT2;
                bool m1GateNo = m1Action.Type == TideActionType.GreenCycle
                    && m1Action.ModeIndex == GreenOptionExecutor.ModeDeclineM1;
                if (m1GateYes)
                {
                    _m1JudgeYes = 1;
                    if (m1GateKeyReady) reward += M1JudgeReward;
                    else reward -= M1JudgeWrongYesPenalty;
                    // key 齐的「开」被拒 = 执行器缺陷（guard），不是模型判断错：只记 abort，不罚。
                    if (m1GateKeyReady && !m1Picked)
                    {
                        _m1Abort++;
                        if (GreenPlan.GuideMode == 0) _m1UnguidedAbort++;
                    }
                }
                else if (m1GateNo)
                {
                    _m1JudgeNo = 1;
                    if (m1GateKeyReady) reward -= M1JudgeWrongNoPenalty;
                    else reward += M1JudgeReward;
                }
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m1-judge-gate] turn={_core.TurnEngine.TurnNumber}"
                        + $" seat={SeatOf(me)} key={(m1GateKeyReady ? 1 : 0)}"
                        + $" yes={(m1GateYes ? 1 : 0)} no={(m1GateNo ? 1 : 0)}"
                        + $" total={reward:F2}");
            }
            // M2 判别闸（2026-12-07 用户口径「M1 M2 都打开」）：标签 = 动作前 CanStart(ModeOpenT4)。
            // 对：可启动答开（+M2JudgeReward）/ 不可启动答不开（+）；错：不可启动答开（−，执行器
            // `m2:not-ready` 零改动拒绝）/ 可启动答不开（−，回全表）。
            if (m2GateOpen)
            {
                GreenPlan.M2JudgeAnswered = true;
                _m2JudgeKeyReady = m2GateReady ? 1 : 0;
                bool m2GateYes = m1Action.Type == TideActionType.GreenCycle
                    && m1Action.ModeIndex == GreenOptionExecutor.ModeOpenT4;
                bool m2GateNo = m1Action.Type == TideActionType.GreenCycle
                    && m1Action.ModeIndex == GreenOptionExecutor.ModeDeclineM2;
                if (m2GateYes)
                {
                    _m2JudgeYes = 1;
                    if (m2GateReady) reward += M2JudgeReward;
                    else reward -= M2JudgeWrongYesPenalty;
                }
                else if (m2GateNo)
                {
                    _m2JudgeNo = 1;
                    if (m2GateReady) reward -= M2JudgeWrongNoPenalty;
                    else reward += M2JudgeReward;
                }
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m2-judge-gate] turn={_core.TurnEngine.TurnNumber}"
                        + $" seat={SeatOf(me)} ready={(m2GateReady ? 1 : 0)}"
                        + $" yes={(m2GateYes ? 1 : 0)} no={(m2GateNo ? 1 : 0)}"
                        + $" total={reward:F2}");
            }
            // 旧路径的漏判/中止（判别闸**关**时）：二元判断只由「点/不点」隐含表达，
            // 这里补「没点 = 放弃 M1」的惩罚与中止计数。闸开时由上面的 m1-judge 段接管。
            if (!GreenPlan.M1JudgeGate && m1WindowOpen && !_m1WindowAnswered)
            {
                bool m1Attempted = m1Action.Type == TideActionType.GreenCycle
                    && m1Action.ModeIndex == GreenOptionExecutor.ModeOpenT2;
                bool m1Unguided2 = GreenPlan.GuideMode == 0;
                if (m1Picked)
                {
                    _m1WindowAnswered = true; // 成功路径：奖励已在上面计
                }
                else if (m1Attempted)
                {
                    _m1WindowAnswered = true;
                    _m1Abort++;
                    if (m1Unguided2) _m1UnguidedAbort++;
                    reward -= M1AbortPenalty;
                }
                else if (!GreenPlan.M1ShouldStart(_core, me))
                {
                    // 窗口已关（铺地使池≠0 / 结束回合 / 终局）：这一步就是「放弃 M1」的判定。
                    // 若窗口还在（0 费动作没关窗）不计，下一步继续问。
                    _m1WindowAnswered = true;
                    _m1Miss++;
                    if (m1Unguided2) _m1UnguidedMiss++;
                    reward -= M1MissPenalty;
                }
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m1-judge] turn={_core.TurnEngine.TurnNumber}"
                        + $" seat={SeatOf(me)} guide={GreenPlan.GuideMode}"
                        + $" window=1 picked={(m1Picked ? 1 : 0)} attempted={(m1Attempted ? 1 : 0)}"
                        + $" miss={_m1Miss} abort={_m1Abort} total={reward:F2}");
            }

            // P0（2026-11-29 恢复 S3-3 链进度势能）：λ_chain·ΔΦ_chain，per 座次、只增不减；
            // 与 λ·ΔΦ 塑形/终局 ±1 并列相加，互不改写。λ_chain=0 时整段跳过。
            if (_chainLambda != 0f)
            {
                int seatMe = SeatOf(me);
                if (seatMe is >= 0 and <= 1)
                    reward += _chainLambda * ((_chainBits[seatMe] & 1) - (chainBefore & 1)
                                              + ((_chainBits[seatMe] & 2) - (chainBefore & 2)) / 2f
                                              + ((_chainBits[seatMe] & 4) - (chainBefore & 4)) / 4f
                                              + ((_chainBits[seatMe] & 8) - (chainBefore & 8)) / 8f) / 4f;
            }

            return BuildResult(reward);
        }

        /// <summary>闩位（bit0..3；幂等——重复达成不重复计）。</summary>
        private void LatchChain(int seat, int bit)
        {
            if (seat is < 0 or > 1) return;
            _chainBits[seat] |= 1 << bit;
        }

        // ==================== 动作预测 S4（v23 2026-11-29 晚用户口径）：mask 事件奖励 ====================

        /// <summary>从手牌打出/施放一张卡 → 行动方 +w（含响应施放；只看 FromZone=Hand；放地不算）。
        /// 只记本步行动方（_maskActorSeat）——脚本对手的出牌不给模型记分。</summary>
        private void OnMaskCardPlay(CardPlayEvent e)
        {
            if (_maskShapingLambda <= 0f || e == null) return;
            if (e.FromZone != Zone.Hand) return;
            int seat = SeatOf(e.Player);
            if (seat < 0 || seat != _maskActorSeat) return;
            _maskScore[seat] += MaskCardValue(e.PlayedCard);
        }

        /// <summary>手牌「不可用 → 可用」跃迁 → 行动方 +w（每卡本局一次，防横置/重置反复刷）。
        /// mask 判定复用 CardPlayability + 本停靠点合法行集（与观测 [158] 同源）。</summary>
        private void ScanMaskUnlocks(GameCore core, Player me, LegalActionEnumerator legal)
        {
            int seat = SeatOf(me);
            if (seat < 0) return;
            HashSet<Card> withRows = null;
            if (legal?.Actions != null)
            {
                withRows = new HashSet<Card>();
                foreach (var a in legal.Actions)
                    if (a.Card != null) withRows.Add(a.Card);
            }
            var hand = core.ZoneManager.GetCards(me, Zone.Hand);
            var seen = new HashSet<Card>();
            if (hand != null)
            {
                foreach (var c in hand)
                {
                    if (c == null) continue;
                    seen.Add(c);
                    var (mask, _) = CardPlayability.Evaluate(core, me, c, withRows != null && withRows.Contains(c));
                    int prev = _maskPrevUnmet.TryGetValue(c, out int p) ? p : -1;
                    if (prev > 0 && mask == 0 && _maskUnlocked.Add(c))
                        _maskScore[seat] += MaskCardValue(c);
                    _maskPrevUnmet[c] = mask;
                }
            }
            // 离手卡清出上次 mask（latch 保留：回手不再付第二次解锁）
            if (_maskPrevUnmet.Count > 0)
            {
                var stale = new List<Card>();
                foreach (var kv in _maskPrevUnmet)
                    if (!seen.Contains(kv.Key)) stale.Add(kv.Key);
                foreach (var c in stale) _maskPrevUnmet.Remove(c);
            }
        }

        /// <summary>事件计价权重 = 该卡无底盘内容全价（与 Φ 同源）。</summary>
        private static float MaskCardValue(Card c)
        {
            var data = (c as CardWrapper)?.GetData();
            return data == null ? 0f : CardCostService.ContentPriceOf(data);
        }

        /// <summary>卡名包含匹配（卡面全名如「系命者 阿格洛斯」——子串口径）。</summary>
        private static bool NameHas(Card c, string frag)
            => c != null && (ScriptActionProbe.CardNameOf(c) ?? "").Contains(frag);

        /// <summary>信念批次：卡 → 类别码（0=非三类/1=Creature/2=Spell/3=Enchantment）。
        /// 与 ProphecyTypeMemory/Type:* 的三类编码对齐（只作标签/统计，不进动作特征）。</summary>
        private static int CardTypeCode(Card c)
        {
            if (c is not IHasSupertype t) return 0;
            return t.Supertype switch
            {
                Cardtype.Creature => 1,
                Cardtype.Spell => 2,
                Cardtype.Enchantment => 3,
                _ => 0,
            };
        }

        /// <summary>S3-3 里程碑①：池地闩位（绿/红=3 地、蓝=2 地——蓝套 T2 起放 2 地的曲线口径，
        /// BlueControlStrategy 头注）。</summary>
        private void OnChainPoolAdd(ElementPoolAddEvent e)
        {
            if (_writerProbeNoop()) return;
            int seat = SeatOf(e?.Player);
            string theme = seat is < 0 or > 1 ? "" : _seatTheme[seat];
            if (string.IsNullOrEmpty(theme)) return;
            int lands = LandCountOf(e.Player);
            if (theme == "blue" ? lands >= 2 : lands >= 3) LatchChain(seat, 0);
            // 绿②→③ 重铺：归根施放闩位已立后再放地（G5 replant 的势能化——去窗口化单调闩）
            if (theme == "green" && (_chainBits[seat] & 2) != 0) LatchChain(seat, 2);
        }

        /// <summary>模型座自动选目标的排序（2026-12-09 用户定案 A：模型座的小精灵减费落点按
        /// 「先给归根、归根用过才给阿格洛斯」排——用户原话「没把减费减到要用的卡上」）。只接管一族请求：
        /// 小精灵「专一：为一手牌 +2 层绿色费用减少指示物」的落点（引擎 ResolveRewardTargetsAsync →
        /// TargetSelectionService 自动路径，PromptAtom=AddCostDownGreen）。
        /// **作用域（2026-12-09 收窄，用户口径「修复只针对 key 牌固定路线，不扩散到全局」）**：只在
        /// 路线局（<see cref="GreenPlan.RouteActive"/>）且刻度 ≥5（= M3，没有教师的段）接管；其余返回 null、
        /// 照旧走 AiOrder——与改前环境逐位相同。改前连刻度 1/3 和非路线局也接管，而共享序里带脚本开局档
        ///（刻度 1 强制给沃土、先手刻度 3 归根前给归根，<see cref="GreenPlan.CostDownForcedName"/>）：那是脚本
        /// 固定序的开局规则，不是用户给模型座定的口径，且非路线局/先手 T1 的模型自己打小精灵时把 +2 送上
        /// 沃土，叠出 0 费沃土（100k 留痕：非路线局占刻度 1 接管量的 96%）。
        /// **作用域补充（2026-12-10，`TIDE_M3_SEAT_ORDER=1`，见 <see cref="M3SeatOrder"/>）**：开关开时，刻度 ≥5
        /// 不再要求路线激活——前缀重放（greenPrefixMode=3）的局一次判从未做过、RouteActive 恒 false，
        /// 而那正是 M3 单步教师的主训练分布（S1：前缀 3 · 绿×红）。开关不开 = 作用域与 12-09 收窄后逐位相同。
        /// 排序 = <see cref="GreenPlan.OrderCostDownTargets"/>（与脚本座同一个函数，returnFirst=true）：
        /// 剔小精灵、同分按层数/费用；归根本回合还没打时「先给归根」，归根已打 → 阿格洛斯（用户原话
        /// 「先给归根、归根用过才给阿格洛斯」；脚本座维持「手里有沃土先给沃土」，为脚本 T5 固定序设计，
        /// 见 GreenPlan.OrderCostDownTargets 注释）；绿费已经是 0 的卡不再吃减费（GreenPlan.SeatCostDownScore）。
        /// 「本回合归根已打」读驱动自己记的 <see cref="GreenPlan.ReturnCastThisTurn"/>（脚本策略的静态标记
        /// 只属于脚本座，不能拿来判模型座）。
        /// 不接管（返回 null = 照旧走 AiOrder）的情况：非路线局（`TIDE_M3_SEAT_ORDER=1` 时仅刻度 <5）；刻度 &lt;5；
        /// 非模型座的请求；非该原子；候选不足 2；
        /// 候选不全是模型座手牌；模型座不执绿循环套；模型座已绑策略（G2 前缀重放期按脚本口径走）；
        /// 执行器正在代打（<see cref="GreenOptionExecutor.CastDepth"/> &gt;0：那里的小精灵由执行器自己的
        /// 调用方级钩子钉在指定落点，见 GreenOptionExecutor.Cast）。</summary>
        private List<Entity> ModelSeatTargetOrder(TargetSelectionRequest req)
        {
            var me = _modelPlayer;
            var core = _core;
            if (me == null || core == null || req == null) return null;
            if (!ReferenceEquals(req.Chooser, me)) return null;
            if (req.PromptAtom != AtomicEffectType.AddCostDownGreen) return null;
            var list = req.Candidates;
            if (list == null || list.Count < 2) return null;
            if (AiStrategyRegistry.TryGet(me, out _)) return null;
            if (GreenOptionExecutor.CastDepth > 0) return null;
            if (!GreenPlan.RouteActive && GreenPlan.TurnScale(core, me) < 5) return null;
            // 2026-12-10 M3 课程（TIDE_M3_SEAT_ORDER=1）：刻度 ≥5 不再要求路线激活——前缀重放（greenPrefixMode=3）
            // 的局里 RouteActive 恒 false（一次判只在刻度 1 的模型停靠点做），不放开的话教师尾段「精灵 −2 →
            // 阿格洛斯」落不到阿格洛斯上。开关不开 = 下一行照旧，行为与改前逐位相同。
            if (!GreenPlan.RouteActive && !M3SeatOrder) return null;
            if (!GreenPlan.IsLoopDeck(core, me)) return null;
            var hand = new HashSet<Entity>(core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>());
            foreach (var e in list)
                if (e == null || !hand.Contains(e)) return null;
            bool returnUsed = GreenPlan.ReturnCastThisTurn(core, me);
            bool both = GreenRampStrategy.CanCastReturnAndBloom(core, me);
            var ordered = GreenPlan.OrderCostDownTargets(core, me, list, returnUsed,
                GreenPlan.ScriptTurnScale(core, me), both, returnFirst: true);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1" && ordered != null && ordered.Count > 0)
                Console.WriteLine($"[seat-order] t={GreenPlan.TurnScale(core, me)} p{(ReferenceEquals(core.Player1, me) ? 1 : 2)}"
                    + $" used={(returnUsed ? 1 : 0)} both={(both ? 1 : 0)} rule=retfirst"
                    + $" pick={GreenPlan.NameOf(ordered[0] as Card)}"
                    // palive = 被选中的那张卡 IsAlive（2026-12-09）：加层原子（StatCounterAtomHandlerBase）会跳过
                    // IsAlive=false 的卡。修引擎前归根从墓地回收回来的卡带着死亡/牺牲时留下的 false，减费落在它上面
                    // 会被引擎静默丢弃（实测七成）；同日 Zones.cs「进手牌复位」修复后手牌卡恒为 true，palive 应恒为 1，
                    // 留着当回归探针——再出现 palive=0 即引擎标记又脏了。
                    + $" palive={(ordered[0] is Card pickCard && pickCard.IsAlive ? 1 : 0)}"
                    + $" order={string.Join(",", ordered.OfType<Card>().Select(GreenPlan.NameOf))}");
            return ordered;
        }

        /// <summary>S3-3 里程碑：出牌类（归根/阿格洛斯/血偿/炸弹/深潭碑/潮起；红 combo 同回合双法术）。</summary>
        private void OnChainCardPlay(CardPlayEvent e)
        {
            if (_writerProbeNoop()) return;
            // 信念批次（2026-12-04）：信念头 belief_type 标签——记录本步最后一张**从手牌打出**的卡
            // 及其类别（非手牌来源如复制/衍生物不计；土地走 PlayLand、不发本事件）。
            if (e?.PlayedCard != null && e.FromZone == Zone.Hand)
            {
                _lastPlaySeat = SeatOf(e.Player);
                _lastPlayType = CardTypeCode(e.PlayedCard);
            }
            int seat = SeatOf(e?.Player);
            string theme = seat is < 0 or > 1 ? "" : _seatTheme[seat];
            if (string.IsNullOrEmpty(theme)) return;
            var card = e.PlayedCard;
            if (theme == "green")
            {
                // 2026-11-29 用户定案：链④「阿格洛斯落地」只认**真正入场**（OnChainZoneChange 的
                // Battlefield 跃迁）——宣言不算：被反制/未结算/当土地打出都不该算链通。
                if (NameHas(card, "归根"))
                {
                    LatchChain(seat, 1);
                    // 2026-12-04 B 阶段：归根从手牌打出 = Setup 完成 → 尾段 option（重铺+大哥）可出。
                    // 不用「墓地有归根」判——牺牲把池里的归根副本送墓也会命中，尾段会提前到 pre-return 状态。
                    // 2026-12-05：同批记回合号——引导第二段要判「本回合是否已归根」（Player 是本局标志）。
                    if (e.FromZone == Zone.Hand)
                    {
                        GreenPlan.ReturnCastPlayer = e.Player;
                        GreenPlan.ReturnCastTurn = _core.TurnEngine.TurnNumber;
                        // 诊断（2026-12-09，TIDE_DEBUG_GREEN=1）：归根打出瞬间的折后价 / 绿折扣层数 / 万能彩 / 未横置地
                        // ——核对「小精灵减费有没有落到归根上、归根吃掉多少彩」（尾段阿格洛斯付不出的成因排查）。只打印。
                        if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1" && card != null)
                        {
                            int untapped = 0;
                            foreach (var pc in _core.ElementPool.GetPooledCards(e.Player))
                                if (pc != null && !pc.IsTapped) untapped++;
                            var wal = _core.ElementPool.GetPool(e.Player)?.TempElements;
                            int wild = wal != null && wal.TryGetValue(ManaType.Gray, out var wn) ? wn : 0; // 2026-12-23 D1：牺牲改发临时灰
                            Console.WriteLine($"[green-return] seat={seat} model={(ReferenceEquals(e.Player, _modelPlayer) ? 1 : 0)}"
                                + $" t={GreenPlan.TurnScale(_core, e.Player)} layers={EntityEffectExtensions.GetCounterCount(card, CardCore.Attribute.CounterRules.CostDownGreenCounter)}"
                                + $" cost={GameActions.GetCardCost(card, 0)?.Total} wild={wild} untapped={untapped} pool={GreenPlan.TotalLands(_core, e.Player)}");
                        }
                    }
                }
                // P0 引导（2026-12-04 §16）：记录本回合是否已打沃土——同回合第二张不再被强制（费要留给归根）。
                else if (NameHas(card, "沃土") && e.FromZone == Zone.Hand)
                {
                    GreenPlan.BloomCastPlayer = e.Player;
                    GreenPlan.BloomCastTurn = _core.TurnEngine.TurnNumber;
                }
            }
            else if (theme == "red")
            {
                if (NameHas(card, "血偿") || NameHas(card, "活体炸弹"))
                {
                    int turn = _core.TurnEngine.TurnNumber;
                    if (turn != _redSpellTurn[seat])
                    {
                        _redSpellTurn[seat] = turn;
                        _redBlood[seat] = _redBomb[seat] = false;
                    }
                    if (NameHas(card, "血偿")) _redBlood[seat] = true;
                    else _redBomb[seat] = true;
                    if (_redBlood[seat] && _redBomb[seat]) LatchChain(seat, 3); // 同回合双法术=斩杀尝试
                }
            }
            else if (theme == "blue")
            {
                if (NameHas(card, "深潭碑")) LatchChain(seat, 1);
                else if (NameHas(card, "潮起")) LatchChain(seat, 2);
            }
        }

        /// <summary>入场类链里程碑：蓝链④潮痕碑衍生物、绿链④阿格洛斯——**真正进入战场**才计
        ///（2026-11-29 用户定案：宣言/被反制/当土地打出都不算）。</summary>
        private void OnChainZoneChange(CardZoneChangeEvent e)
        {
            if (_writerProbeNoop()) return;
            if (e?.Card == null || e.NewZone != Zone.Battlefield) return;
            int seat = SeatOf(e.Controller);
            string theme = seat is < 0 or > 1 ? "" : _seatTheme[seat];
            if (theme == "blue" && NameHas(e.Card, "潮痕碑")) LatchChain(seat, 3);
            else if (theme == "green" && NameHas(e.Card, "阿格洛斯"))
            {
                LatchChain(seat, 3);
                // 行为仪表（B4）同步改为「真正落地」：旧口径在 PlayCard 宣言时计，会把被反制/
                // 未结算的施放也算成召唤（且当土地打出的假阳性此前另靠 asCard 判）。
                if (_modelPlayer == null || seat == SeatOf(_modelPlayer))
                {
                    _mAgros++;
                    int t = _core.TurnEngine.TurnNumber;   // 全局回合号（仪表口径；T5 刻度换算见下）
                    if (_mAgrosTurnMin == 0 || t < _mAgrosTurnMin) _mAgrosTurnMin = t;
                }
                // K1 时限奖励（2026-12-07 用户口径：**只保留首次落地**，后续不再付）：
                // 按全局回合刻度——≤5 全款 / 6 半价 / ≥7 零。
                if (_heroDeadlineLambda > 0f && !_heroDeadlinePaid[seat])
                {
                    // 全局回合刻度：先手 = TurnNumber，后手 = TurnNumber-1（T5 = 先手全局5 / 后手全局6）。
                    int tGlobal = _core.TurnEngine.TurnNumber;
                    int tScale = seat == 0 ? tGlobal : tGlobal - 1;
                    float decay = tScale <= HeroDeadlineTurn ? 1f
                                : (tScale == HeroDeadlineTurn + 1 ? 0.5f : 0f);
                    if (decay > 0f)
                    {
                        _heroBonus[seat] += _heroDeadlineLambda * MaskCardValue(e.Card) * decay;
                        _heroDeadlinePaid[seat] = true; // 只有首次落地付（后续落地 0）
                    }
                }
            }
        }

        /// <summary>链事件空守卫：核心未初始化或局未开始时忽略（ResetCore 早段的事件火花）。</summary>
        private bool _writerProbeNoop() => _core == null;

        /// <summary>卡组主题识别（S3-3）：三预组各认一张签名卡；其余卡组=空串（无链奖励）。</summary>
        private static string DetectTheme(List<CardData> deck)
        {
            if (deck == null) return "";
            foreach (var cd in deck)
            {
                var n = cd?.CardName;
                if (string.IsNullOrEmpty(n)) continue;
                if (n.Contains("归根")) return "green";
                if (n.Contains("深潭碑")) return "blue";
                if (n.Contains("血偿")) return "red";
            }
            return "";
        }

        /// <summary>释放：反订阅终局、撤销棋盘接线（静态扩展点归零）。</summary>
        public void Dispose()
        {
            HandLimitDiscardGate.Reset(); // P3 §4.1：解绑+清挂起
            HandLimitDiscardGate.Bind(null);
            TargetPickGate.Reset(); // A6：释放弃残留拾取序列
            // D2c/D2d（2026-11-22）：vs 模式响应接线还原（镜像 AiDuelRunner.Run finally）——
            // 注册表/AiResponder/AiAsyncResponder 是全局静态，不还原会串入同进程后续局
            AiStrategyRegistry.Clear();
            ResponseWindowService.AiResponder = null;
            ResponseWindowService.AiAsyncResponder = null;
            TargetSelectionService.AiOrderOverride = null; // 2026-12-09：模型座减费共享序钩子同批还原
            M3SeatOrderHookOn = false;                     // 2026-12-10：钩子已卸，教师尾段「精灵」步不再放行
            EventManager.Instance.Unsubscribe<GameOverEvent>(OnGameOver);
            // 2026-12-01：CombatDamageEvent 订阅随「0.5 修正」删除（无记账口）
            EventManager.Instance.Unsubscribe<HeroSkillActivatedEvent>(OnBonusHeroSkill); // 行为项②
            // S3-3：链进度闩位订阅随驱动器生命周期反订阅（防跨局/跨进程泄漏）
            EventManager.Instance.Unsubscribe<CardPlayEvent>(OnChainCardPlay);
            EventManager.Instance.Unsubscribe<CardPlayEvent>(OnMaskCardPlay);
            EventManager.Instance.Unsubscribe<ElementPoolAddEvent>(OnChainPoolAdd);
            EventManager.Instance.Unsubscribe<CardZoneChangeEvent>(OnChainZoneChange);
            ScriptActionProbe.UnsubscribeAll(); // S3-0a 探针（进程级一次性订阅）随 Dispose 归零
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
            BranchEngines.UnityAdjacentCountOf = null; // 团结邻接注入同步归零
            GameBoard.LinkAuraSystem.Detach(); // 连接光环接线同步归零
            GameBoard.MoveUnitRules.Detach(); // v20：与 Attach 成对清理（静态不清理会指向过期占用层）
            _board?.Dispose();
            _board = null;
        }

        // ===================================================== 内部 =====================================================

        private void OnGameOver(GameOverEvent e)
        {
            // 终局三态 + 两门清理（弃牌门 CompleteDefault / 拾取闸 Reset）随决策循环在 loop 侧收口
            //（2026-11-27 S1 迁入 BattleDecisionLoop.MarkGameOver——原 OnGameOver 前半逐位一致）
            _loop.MarkGameOver(e.Winner, e.Reason.ToString());
        }

        private int SeatOf(Player p)
            => p == null || _core == null ? -1 : (ReferenceEquals(p, _core.Player1) ? 0 : 1);

        /// <summary>「首次拒绝免罚」键（2026-11-29）：动作类型 + 卡 ID；无卡=`-`。
        /// TideAction 是值类型（struct），默认值 Type=0/Card=null 得到 "0:-"，不参与判空。
        /// 同一键本局只免一次，重复无效动作照扣。</summary>
        private static string RejectionKey(TideAction a)
            => $"{a.Type}:{a.Card?.ID ?? "-"}";

        /// <summary>地数（地牌池张数）——成长指标口径：池里每张=一线永久产出。</summary>
        private int LandCountOf(Player p)
            => _core?.ElementPool?.GetPooledCards(p)?.Count ?? 0;

        /// <summary>2026-11-23：回合边界快照地数（全局 T1 首次决策 = T1 地数；T3 同理）。
        /// 在 Step 入口调（Apply 之前），保证记的是"本步动手前"的盘面。</summary>
        private void SnapshotGrowth(Player me)
        {
            if (me == null) return;
            int t = _core.TurnEngine.TurnNumber;
            if (_mLandT1 < 0) _mLandT1 = LandCountOf(me);
            if (t >= 3 && _mLandT3 < 0) _mLandT3 = LandCountOf(me);
        }

        // ===================== 2026-12-07 P1 早盘生存探针（TIDE_TRACE_EVAL=1） =====================
        /// <summary>早盘生存诊断探针（docs/绿预组策略执行.md §5；原《绿预组_执行器缺陷清单_20261207》§3.1 证据要求，2026-12-13 并入，旧文全文在提交 `84f17de5`）：
        /// 环境变量 TIDE_TRACE_EVAL=1 时，每个**模型方回合边界**打一行机器可读轨迹
        /// （双方生命/池地/场上生物/手牌/墓地），终局再打一行 [trace-end]（胜负/局长/终态）。
        /// 用途：200 局 green|red 评估直接用轨迹回答
        /// 假设 A（防守不足：T3 场上生物数、死亡时生命）与
        /// 假设 B（节奏太慢：T3 池地数、前 3 回合铺地数）。
        /// 默认关（不设变量 = 零输出、零行为改动）；行序按局边界 begin/t…/end 可切分。</summary>
        private static bool TraceOn =>
            Environment.GetEnvironmentVariable("TIDE_TRACE_EVAL") == "1";

        private int _traceTurn = -1;
        private bool _traceEnded;

        private void TraceBegin(bool? modelIsP1, bool scriptVsScript)
        {
            _traceTurn = -1;
            _traceEnded = false;
            if (!TraceOn) return;
            Console.WriteLine($"[trace-begin] modelSeat={(modelIsP1.HasValue ? (modelIsP1.Value ? 0 : 1) : -1)}"
                + $" script={scriptVsScript} theme={_seatTheme[0]}|{_seatTheme[1]}");
        }

        /// <summary>模型方回合边界调用（Step 入口）：回合号变化才打，避免响应窗重复行。</summary>
        private void TraceTurn()
        {
            if (!TraceOn || _modelPlayer == null || _core?.TurnEngine == null) return;
            int t = _core.TurnEngine.TurnNumber;
            if (t == _traceTurn) return;
            _traceTurn = t;
            TraceState("t");
        }

        private void TraceState(string tag)
        {
            var p = _modelPlayer;
            var o = p?.Opponent;
            if (p == null || o == null) return;
            Console.WriteLine($"[trace-{tag}] t={_core.TurnEngine.TurnNumber} seat={SeatOf(p)}"
                + $" myLife={p.GetLife()} oppLife={o.GetLife()}"
                + $" myLand={GreenPlan.TotalLands(_core, p)} oppLand={GreenPlan.TotalLands(_core, o)}"
                + $" myCre={CountCreatures(p)} oppCre={CountCreatures(o)}"
                + $" myHand={HandCountOf(p)} oppHand={HandCountOf(o)}"
                + $" myGy={GreenPlan.GyCount(_core, p)} oppGy={GreenPlan.GyCount(_core, o)}");
        }

        /// <summary>终局行（每局一次）：胜负按 Winner 座次（-1=平/未定）、局长=全局回合号。</summary>
        private void TraceEnd()
        {
            if (!TraceOn || _traceEnded || _core?.TurnEngine == null) return;
            _traceEnded = true;
            var p = _modelPlayer;
            if (p == null) return;
            var o = p.Opponent;
            int winnerSeat = _loop.Winner == null ? -1 : SeatOf(_loop.Winner);
            Console.WriteLine($"[trace-end] winner={winnerSeat} turns={_core.TurnEngine.TurnNumber}"
                + $" seat={SeatOf(p)} myLife={p.GetLife()} oppLife={o.GetLife()}"
                + $" myLand={GreenPlan.TotalLands(_core, p)} oppLand={GreenPlan.TotalLands(_core, o)}"
                + $" myCre={CountCreatures(p)} oppCre={CountCreatures(o)}"
                + $" myGy={GreenPlan.GyCount(_core, p)} oppGy={GreenPlan.GyCount(_core, o)}");
        }

        /// <summary>场上生物数（探针口径）：战场区攻+血 &gt; 0 的卡（结界/装备不计）。</summary>
        private int CountCreatures(Player p)
        {
            int n = 0;
            foreach (var c in _core.ZoneManager.GetCards(p, Zone.Battlefield) ?? new List<Card>())
                if (c != null && c.GetPower() + c.GetLife() > 0) n++;
            return n;
        }

        private int HandCountOf(Player p)
            => _core.ZoneManager.GetCards(p, Zone.Hand)?.Count ?? 0;

        // 调试开关（TIDE_DEBUG_B4=1）：逐条打印被仪表看到的动作（校验卡 ID/回合/座次口径）
        private static readonly bool _debugB4 =
            Environment.GetEnvironmentVariable("TIDE_DEBUG_B4") == "1";

        /// <summary>2026-11-23 行为仪表：记录一次「模型侧已成功应用」的动作（loop 的
        /// AfterActionApplied 钩子调——应用成功后、推进前，与原 Step 内联位时序一致）。
        /// 只认卡 ID，不认费用档——避免被减费/同名歧义干扰（如 蓝·蛰伏 与 绿·牺牲 同为无域原子技能）。</summary>
        private void TrackModelBehavior(TideAction a)
        {
            var id = a.Card?.ID;
            if (string.IsNullOrEmpty(id)) return;
            if (_debugB4)
                Console.WriteLine($"[B4] turn={_core.TurnEngine.TurnNumber} type={a.Type} id={id} "
                    + $"name={(a.Card as IHasName)?.CardName} seat={SeatOf(_modelPlayer)}");
            // 口径关键（更新 2026-11-29 晚，用户定案）：
            //  · 绿「阿格洛斯」不再在这里计——改由 OnChainZoneChange 的**真正入场**计（宣言不算）；
            //  · 其余仍按「动作来源是出牌」判：绿套地牌池是用卡做的，「归根/沃土 当土地打出」走
            //    PlayLand（实测 turn=2 就把 14 费卡当地落场），asCard 判可挡掉地落假阳性。
            bool asCard = a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay;
            if (id == IdGreenSacrifice)
            {
                _mSac++;
                _mSacSeen = true;
                // 2026-12-05：引导用——记录本回合已献过（献完归根后的铺地段才允许继续铺；
                // 也防止同回合铺回后再次被牺牲引导拉去献第二遍）。
                GreenPlan.SacrificeCastTurn = _core.TurnEngine.TurnNumber;
            }
            else if (id == IdGreenRecall)
            {
                if (!asCard) return;           // 归根当地落不算「回收」
                _mRec++;
                if (_mSacSeen) _mChain = 1;    // 先牺牲 → 后归根 = 走通回收链
            }
            else if (id == IdGreenAgros)
            {
                // 2026-11-29 用户定案：召唤计数改由 OnChainZoneChange（真正入场）计——
                // 此处不再计（宣言即计会把被反制/未结算的施放算成召唤）。
                return;
            }
            // ---- 2026-11-23 追加：绿成长 / 红法术线 ----
            else if (id == IdGreenGrow)
            {
                if (asCard) _mGrow++;          // 沃土「打出来」= 成长（地落不算）
            }
            else if (id == IdRedBlood || id == IdRedBomb)
            {
                if (!asCard) return;
                int t = _core.TurnEngine.TurnNumber;
                if (t != _mSpellTurn) { _mSpellTurn = t; _mBloodThisTurn = _mBombThisTurn = false; }
                if (id == IdRedBlood) { _mBlood++; _mBloodThisTurn = true; }
                else { _mBomb++; _mBombThisTurn = true; }
                if (_mBloodThisTurn && _mBombThisTurn) _mCombo = 1; // 同回合两法术 = 斩杀尝试
            }
        }

        /// <summary>G2 前缀重放（2026-12-02 G2-a；2026-12-03 增 G2-b 档）：模型座=绿时，
        /// 脚本先替它打到「Payoff 前可完成态」（`GreenOptionExecutor.CanStart(ModePayoff)` 与
        /// 执行器/LAE 同一前置）再交棒；maxTurns 是兜底上限（脚本没搭出前置态就不无限拖）。
        /// prefixMode：0=交棒后模型选整段 Payoff option（G2-a：模型只做入口选择 + 收尾）；
        /// 1=交棒前先跑 Setup 的「归根前」段（沃土/精灵/献/精灵减费），模型自己打
        /// 归根→重铺→阿格洛斯（G2-b：把归根这一张牌交给模型，不再由 option 代打）；
        /// 2=T4 相位起手交棒（G2-c：脚本打完 T1–T3，模型学 T4→兑现，补早盘决策样本）；
        /// 3=刻度 5 定点交棒（G2-T5，见下）；
        /// 4=M1–M3 全代打（2026-12-10 用户定案）：脚本整线打到**阿格洛斯落地后的下一个自己回合**
        /// 才交棒（M3 当回合没落地就接着打尾段；最晚自己第 7 回合交棒），判据单源
        /// <see cref="GreenPlan.RouteProxyDrives"/>——与游戏内 RouteProxyAiDriver 同一条规则。
        /// mode 4 对全部对手主题生效（见调用处），maxTurns 仍是兜底上限（须 ≥7 才轮不到它；
        /// 传 3 = 只代打自己前三个回合的变体）。交棒时阿格洛斯是否已在场记 ModelPrefixAgros。
        /// 前缀期两座都走 SimpleAI（同脚本局口径）：模型座临时绑定策略供响应窗用，异步停靠口断开
        /// （防模型座在脚本回合挂起）；手牌上限弃牌改自动代选。结束后恢复 vs 模式接线。
        /// 协议：reset 新增 greenPrefix / greenPrefixMode（缺省 0 = 旧行为零差）。</summary>
        /// <summary>G2-T5（2026-12-04）：绿 key 位掩码——1=归根在手 / 2=阿格洛斯在手 /
        /// 4=阿格洛斯在元素池或墓地 / 8=小精灵在手 / 16=沃土在手 / 32=池地 ≥6（交棒局面质量闸）。
        /// 只回传诊断，不参与判输赢；Python 侧按掩码决定该种子是否可用（手牌/局面不对 → 换种子重开）。
        /// 32（2026-12-04 晚加）：T5 交棒必须带得动「沃土 6 费」——池 3~5 的局沃土根本付不出，
        /// 引导/顺序闸都无从谈起（实测 `[green-guide-norow] pool=3 hand=[沃土×2,…]`）。</summary>
        private static int GreenKeyMask(GameCore core, Player me)
        {
            bool InZone(Zone z, string name)
            {
                var cards = core.ZoneManager.GetCards(me, z);
                if (cards == null) return false;
                foreach (var c in cards)
                    if (GreenPlan.Is(c, name)) return true;
                return false;
            }
            int m = 0;
            if (InZone(Zone.Hand, GreenPlan.NameReturn)) m |= 1;
            if (InZone(Zone.Hand, GreenPlan.NamePanther)) m |= 2;
            if (InZone(Zone.ElementPool, GreenPlan.NamePanther)
                || InZone(Zone.Graveyard, GreenPlan.NamePanther)) m |= 4;
            if (InZone(Zone.Hand, GreenPlan.NameSpirit)) m |= 8;
            if (InZone(Zone.Hand, GreenPlan.NameBloom)) m |= 16;
            // 32（2026-12-04 晚）：交棒局面质量闸——阈值 **池地 ≥6**（= 沃土 6 费付得出）。
            // 首版写 ≥8，实测 447 次交棒只有 27% 命中 → 113 组合仅 8%，reset 过滤靠 12 次重试+兜底，
            // 采样里大半是死局。≥6 才是「这场能开链」的准确条件（池 7 + 沃土 2 = 9，铺到 11 可行）。
            if (GreenPlan.TotalLands(core, me) >= 6) m |= 32;
            // 64（2026-12-04 晚）：阿格洛斯「在手/池/墓任一」——尾段要能摸到它；
            // 2/4 两个旧位分辨不了「在手 vs 在池」，课程过滤用本合并位。
            if (InZone(Zone.Hand, GreenPlan.NamePanther)
                || InZone(Zone.ElementPool, GreenPlan.NamePanther)
                || InZone(Zone.Graveyard, GreenPlan.NamePanther)) m |= 64;
            // 4096（2026-12-05）：M2 交接质量闸——OpenT4 宏可启动（沃土 + 归根在手、献后付得起、
            // 本回合沃土未打）。M2（mode 2，先手 T3 / 后手 T4）交棒时用它筛掉「宏第一步就 notfound」
            // 的局；M3（mode 3）的 465/1601 不含本意。
            if (GreenOptionExecutor.CanStart(core, me, GreenOptionExecutor.ModeOpenT4)) m |= 4096;
            // 2026-12-04 深夜：cap≥11 的「线完成」位（2048）已撤——脚本实测（seed 20261205 固定 key）
            // 证明先手正常交棒态就是 cap 9（两张沃土），且脚本从该状态能走通 T5（沃土→献10→归根→大哥）。
            // 「前两段完成」不能从 cap 判，改为看 T5 手牌/池（掩码 1/16/32/64 已是其可观测结果）。
            return m;
        }

        private void RunGreenPrefix(List<CardData> deck1, List<CardData> deck2, SimpleAI opponentAi,
            int maxTurns, int prefixMode = 0)
        {
            var modelDeck = ReferenceEquals(_modelPlayer, _core.Player1) ? deck1 : deck2;
            var modelAi = new SimpleAI(AiStrategy.AutoMatch(modelDeck));
            AiStrategyRegistry.Bind(_modelPlayer, modelAi.Strategy);
            // 2026-12-04 晚：交棒前置条件（T1/T3 或 T2/T4 是否按线完成）的读取口——前缀脚本实例。
            var modelStrat = modelAi.Strategy as GreenRampStrategy;
            var prevAsync = ResponseWindowService.AiAsyncResponder;
            ResponseWindowService.AiAsyncResponder = null; // 前缀期不让模型座停靠
            HandLimitDiscardGate.Reset();
            HandLimitDiscardGate.Bind(p => false);          // 前缀期弃牌自动代选
            int played = 0;
            bool handedOver = false;
            var wall = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                while (!_loop.IsGameOver && played < Math.Max(1, maxTurns)
                       && wall.Elapsed.TotalSeconds < ScriptGameTimeoutSec)
                {
                    var p = _core.TurnEngine.TurnPlayer;
                    bool mine = ReferenceEquals(p, _modelPlayer);
                    // 交棒：轮到模型座且 ①Payoff 已可完成（G2-a 的「差最后一击」）
                    // 或 ②prefixMode=2 且已进入 T4 相位（G2-c：脚本打完 T1–T3，模型学 T4→兑现）
                    bool payoffReady = GreenOptionExecutor.CanStart(_core, _modelPlayer, GreenOptionExecutor.ModePayoff);
                    bool t4Ready = prefixMode == 2
                        && GreenPlan.PlanPhase(_core, _modelPlayer) == GreenPlan.PhaseT4;
                    // G2-T5（2026-12-04 用户口径）：mode 3 = 定点交棒到绿的第 5 刻度回合
                    // （先手全局 T5 / 后手 T6，GreenPlan.PhaseT5T6）；不再提前吃 payoff 条件
                    // （mode 0 才吃）。交棒时 key 是否齐走 info.greenKeys 回传，Python 侧
                    // 「手牌不对就直接换种子」重采样——C# 不在此处判输赢。
                    bool t5Ready = prefixMode == 3
                        && GreenPlan.PlanPhase(_core, _modelPlayer) == GreenPlan.PhaseT5T6;
                    // mode 4（2026-12-10 全代打）：交不交棒**只**看共享判据 GreenPlan.RouteProxyDrives
                    //（脚本打到阿格洛斯落地后的下一个自己回合 / 最晚自己第 7 回合）。不吃 payoffReady：
                    // 首版写成 `proxyDone || payoffReady || t4Ready`，实测 226 次交棒里 25 次是 payoffReady
                    // 在自己第 4~6 回合开头提前交的（M3 当回合没落地、下一回合开头整段 Payoff 可启动），
                    // 那是 G2-a 的口径，不是全代打。
                    bool proxyDone = prefixMode == 4
                        && !GreenPlan.RouteProxyDrives(_core, _modelPlayer);
                    bool ready = prefixMode == 3 ? t5Ready
                        : prefixMode == 4 ? proxyDone
                        : (payoffReady || t4Ready);
                    if (mine && ready)
                    {
                        // G2-b（prefixMode=1）：先把 沃土→精灵→献→精灵减费 做掉，停在归根前交棒。
                        // 献=发动英雄技能 → 本回合 CanStart 立即为假，LAE 不再产出 Payoff/OpenT4
                        // option 行（「段已开始，option 不再接管」），模型只能自己打 归根→重铺→阿格洛斯。
                        // 失败只计数（局面已在段中，交棒仍按现状继续），不在这里吞成不交棒。
                        if (payoffReady && prefixMode == 1
                            && !GreenOptionExecutor.SetupPayoffBeforeReturn(_core, _modelPlayer))
                            _mPrefixSetupFail++;
                        // 2026-12-05：掩码/交棒回合/ payoff 对**所有 prefixMode** 计算。
                        // 旧实现只在 mode 3 里算 → M2（mode 2）交棒时 mGreenKeys 恒 0，
                        // Python 侧 128/512/4096 的 M2 闸永远不命中，reset 只能走 12 次兜底。
                        _mGreenKeys = GreenKeyMask(_core, _modelPlayer);
                        // 2026-12-04 晚（用户口径）：掩码必须包含「前两段已按线完成」——
                        // 128=先手 T1 / 256=先手 T3 / 512=后手 T2 / 1024=后手 T4。
                        // 只看 T5 手牌会放进「T3 没打完（只有 2 张沃土、cap 9）」的局，
                        // 这种局结构上到不了 11（实测通过局 payoff-ready 仅 3/22）。
                        if (modelStrat != null)
                        {
                            // 2026-12-05：段完成位改**持久位**（旧读法：_t1SpiritCast/_t3SpiritCast/_t3BloomCast
                            // 从未赋值，_t2SpiritsCast/_t4BloomCast 每回合被清 → 128/256/512/1024 恒 0，
                            // key 过滤名存实亡）。同时按**脚本收尾态**校验地数：
                            // 先手 T3 完成 ⇒ 地 ≥7（回铺 5 + 沃土#3 的 2）；后手 T4 完成 ⇒ 地 ≥10（回铺 8 + 2）。
                            int lands = GreenPlan.TotalLands(_core, _modelPlayer);
                            if (modelStrat.SegT1Done) _mGreenKeys |= 128;
                            if (modelStrat.SegT3Done && lands >= 7) _mGreenKeys |= 256;
                            if (modelStrat.SegT2Done) _mGreenKeys |= 512;
                            if (modelStrat.SegT4Done && lands >= 10) _mGreenKeys |= 1024;
                        }
                        _mPrefixTurn = _core.TurnEngine.TurnNumber;
                        _mGreenPayoff = payoffReady ? 1 : 0;
                        // 2026-12-10 全代打（mode 4）：交棒时阿格洛斯已在模型座场上 = 脚本已把整线打完
                        if (prefixMode == 4 && GreenPlan.AgrosOnField(_core, _modelPlayer) > 0)
                            _mPrefixAgros = 1;
                        if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                        {
                            // 2026-12-04 前置条件核对（用户要求实跑）：把交棒局面的原始事实打全——
                            // 手牌卡名 / 池地 / cap / 可用费 / 刻度 / 座位 / payoff 可完成。
                            // 用来验证 mask 留下的局是否真的满足「能开链」，而不只是位掩码自证。
                            var hand = _core.ZoneManager.GetCards(_modelPlayer, Zone.Hand) ?? new List<Card>();
                            var names = string.Join(",", hand.Where(c => c != null).Select(GreenPlan.NameOf));
                            Console.WriteLine($"[green-mask] m={_mGreenKeys}"
                                + $" pool={GreenPlan.TotalLands(_core, _modelPlayer)}"
                                + $" cap={_core.ElementPool.GetLandCap(_modelPlayer)}"
                                + $" mana={_core.ElementPool.GetTotalAvailableMana(_modelPlayer)}"
                                + $" turn={_core.TurnEngine.TurnNumber}"
                                + $" seat={(ReferenceEquals(_core.Player1, _modelPlayer) ? 0 : 1)}"
                                + $" payoff={(_mGreenPayoff == 1 ? 1 : 0)}"
                                + $" mode={prefixMode}"
                                + $" hand=[{names}]");
                        }
                        handedOver = true;
                        break;
                    }
                    var ai = mine ? modelAi : opponentAi;
                    ai.TakeTurn(_aiCtrl);
                    if (!_loop.IsGameOver) _core.TurnEngine.CheckPhaseTransition();
                    if (mine) played++;
                    // 残留栈/待发效果排干（同脚本局防御）
                    for (int i = 0; i < BattleDecisionLoop.ResponseWindowGuard && !_loop.IsGameOver; i++)
                    {
                        var engine = _core.StackEngine;
                        if (engine.IsEmpty && !engine.HasPendingEffects) break;
                        if (engine.IsEmpty) { engine.ProcessPendingEffects(); continue; }
                        var holder = engine.CurrentPriorityHolder;
                        if (holder == null || !GameActions.PassPriority(_core, holder)) break;
                    }
                }
            }
            finally
            {
                // 恢复 vs 模式：模型座解除绑定（PickFor 返回 null → 默认守卫），对手重新绑定
                AiStrategyRegistry.Clear();
                AiStrategyRegistry.Bind(
                    ReferenceEquals(_modelPlayer, _core.Player1) ? _core.Player2 : _core.Player1,
                    opponentAi.Strategy);
                ResponseWindowService.AiAsyncResponder = prevAsync;
                HandLimitDiscardGate.Reset();
                HandLimitDiscardGate.Bind(p => _modelPlayer == null || ReferenceEquals(p, _modelPlayer));
                // G2 读数：payoff 前置态交棒 vs 上限兜底（互斥，单局只记一次）；
                // G2-b 另记 Setup 失败（交棒仍成立，只标「交棒前段没跑完」）
                if (handedOver) _mPrefixed++; else _mPrefixTimeout++;
            }
        }

        /// <summary>
        /// 全脚本局主循环（2026-11-22 归因取证，opponent="script"）：镜像 AiDuelRunner.Run 的
        /// 回合推进（回合玩家 SimpleAI 整回合 TakeTurn → End→Standby 补泵），环境细节对齐
        /// 本驱动的 vs 模式（棋盘接线 D1 已统一；响应接线 D2b/D2c 已统一——窗口由 TakeTurn
        /// 内部的响应窗泵就近收口，见下方残留排干注释）。
        /// 异常按 SimpleAIError 收口（无胜者=平局，不炸训练服务）；回合上限到顶未终结 =
        /// MaxTurns 收口（无胜者=平局）；单局墙钟超 ScriptGameTimeoutSec = GameTimeout 收口
        /// （无胜者=平局，A1 2026-11-22——绿镜像慢局/病态局不再无限占时）。
        /// 2026-11-27 S1：终局三态读写改经 _loop（ForceTerminal/IsGameOver——原直接字段写逐位一致）。
        /// </summary>
        private void RunScriptGameToEnd()
        {
            var wall = System.Diagnostics.Stopwatch.StartNew();
            for (int t = 0; t < ScriptMaxTurns && !_loop.IsGameOver; t++)
            {
                if (wall.Elapsed.TotalSeconds > ScriptGameTimeoutSec)
                {
                    _loop.ForceTerminal(null, "GameTimeout");
                    return;
                }
                var p = _core.TurnEngine.TurnPlayer;
                // G2-T5 探针（2026-12-04 用户口径）：全脚本局在绿方 T5 出手前采一次快照——
                // key 掩码 + payoff 是否已可完成；用于回答「固定 key 起手下脚本胜率」与模型瓶颈。
                if (!_mGreenT5Captured)
                {
                    var greenP = _seatTheme[0] == "green" ? _core.Player1
                        : (_seatTheme[1] == "green" ? _core.Player2 : null);
                    if (greenP != null && GreenPlan.TurnScale(_core, greenP) == 5)
                    {
                        _mGreenKeys = GreenKeyMask(_core, greenP);
                        _mGreenPayoff = GreenOptionExecutor.CanStart(_core, greenP, GreenOptionExecutor.ModePayoff) ? 1 : 0;
                        _mGreenT5Captured = true;
                    }
                }
                var ai = ReferenceEquals(p, _core.Player1) ? _scriptAi1 : _scriptAi2;
                try
                {
                    ai.TakeTurn(_aiCtrl);
                    if (!_loop.IsGameOver)
                        _core.TurnEngine.CheckPhaseTransition();
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[TideHeadless] 全脚本局 SimpleAI 回合异常: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
                    _loop.ForceTerminal(null, "SimpleAIError");
                    return;
                }
                // 回合残留栈/待发效果：排干（**D2b 后仅防御性**——TakeTurn 内部的响应窗泵已由
                // AiResponder=PickFor 走策略决策，正常回合此循环零命中；仅当栈异常外溢时防卡死）
                for (int i = 0; i < BattleDecisionLoop.ResponseWindowGuard && !_loop.IsGameOver; i++)
                {
                    var engine = _core.StackEngine;
                    if (engine.IsEmpty && !engine.HasPendingEffects) break;
                    if (engine.IsEmpty)
                    {
                        engine.ProcessPendingEffects();
                        continue;
                    }
                    var holder = engine.CurrentPriorityHolder;
                    if (holder == null || !GameActions.PassPriority(_core, holder)) break;
                }
            }
            if (!_loop.IsGameOver)
            {
                _loop.ForceTerminal(null, "MaxTurns");
            }
        }

        /// <summary>P1 路线宏教师（2026-12-07，计划 §1.2.3）：TIDE_ROUTE_TEACHER=1 且 RouteActive 时，
        /// 在模型座的 M1（刻度1）/M2（刻度3 ∧ M1Completed）窗口由驱动直接调执行器整段代跑。
        /// · 宏**不是模型动作**：不给 M1/M2 识别/释放奖励、不增 _m1Picks；M1SuccessSeq/M1Completed
        ///   由执行器照常置位（M2 前置读它）。
        /// · 成功后 `_loop.AdvanceToDecision()`（与 RunGreenPrefix 收尾同式；执行器内已 DrainStack），
        ///   外层 BuildStop 重拍宏后局面；宏最多连跑 2 次（M1、M2 各一，刻度不同天然串行）。
        /// · 失败=零状态（mode1 献前 guard / mode2 CanStart 前置都在不可逆消耗前中止）：
        ///   该局 routeM1/routeM2 记 0，不重试、模型继续自由打（计划 §3）。
        /// · 自对弈（_modelPlayer=null）不代跑：宏只服务 vs 模式的模型座（P1 启动器口径）。
        /// · 宏之后模型在同一回合的动作不受限制（路线宏收口已于 2026-12-09 按用户定案整体删除，见 GreenPlan.ResetRoute 处说明）。</summary>
        private bool TryRouteMacroAuto()
        {
            if (Environment.GetEnvironmentVariable("TIDE_ROUTE_TEACHER") != "1") return false;
            if (!GreenPlan.RouteActive) return false;
            var me = _loop.Decider;
            if (me == null || !ReferenceEquals(me, _modelPlayer)) return false;
            int t = GreenPlan.TurnScale(_core, me);
            if (t == 1 && _routeM1 == 0
                && GreenOptionExecutor.CanStart(_core, me, GreenOptionExecutor.ModeOpenT2))
            {
                if (GreenOptionExecutor.Apply(_core, me, GreenOptionExecutor.ModeOpenT2))
                {
                    _routeM1 = 1;
                    _loop.AdvanceToDecision();
                    return true;
                }
                return false;
            }
            if (t == 3 && M2Macro && _routeM2 == 0
                && GreenPlan.M1Completed(_core, me))
            {
                if (GreenOptionExecutor.CanStart(_core, me, GreenOptionExecutor.ModeOpenT4))
                {
                    if (GreenOptionExecutor.Apply(_core, me, GreenOptionExecutor.ModeOpenT4))
                    {
                        // 留痕（TIDE_DEBUG_OPT=1）：这次 M2 入口预估的明细（2026-12-09 守恒闸重定后的对账读数）
                        if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1")
                            Console.WriteLine($"[m2-run] p{(ReferenceEquals(_core.Player1, me) ? 1 : 2)} proj={GreenOptionExecutor.LastM2Proj}");
                        _routeM2 = 1;
                        _loop.AdvanceToDecision();
                        return true;
                    }
                    return false;
                }
                // 2026-12-08：同一回合只打第一条——旧版每个决策点重打，M2 段献完技能横置后
                // 全是 `skill-tapped`（63993 日志 1030/1230 条），首条真因被刷没。带 turn/tapped/sacTurn，
                // 「上一回合没恢复」与「本回合已经献过」一眼可分。
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_OPT") == "1"
                    && _m2GateLoggedTurn != _core.TurnEngine.TurnNumber)
                {
                    _m2GateLoggedTurn = _core.TurnEngine.TurnNumber;
                    var sk = HeroSkillSystem.ResolveSkillCard(_core, me);
                    Console.WriteLine($"[m2-gate] t={_core.TurnEngine.TurnNumber}"
                        + $" why={GreenOptionExecutor.LastCanStartWhy}"
                        + $" tapped={(sk != null && sk.IsTapped() ? 1 : 0)}"
                        + $" sacTurn={GreenPlan.SacrificeCastTurn} routeM2={_routeM2}"
                        + (GreenOptionExecutor.LastCanStartWhy == "sac-guard" ? $" proj={GreenOptionExecutor.LastM2Proj}" : ""));
                }
            }
            return false;
        }

        private TideStepResult BuildResult(float reward)
        {
            // P1 路线宏教师（2026-12-07，docs/绿预组策略执行.md §4.1；原《绿预组_P1_路线宏教师_20261207》§1.2/§0.3，2026-12-13 并入，旧文全文在提交 `84f17de5`）：
            // 一次判 + 宏自动执行都挂在**停靠点构建处**（模型行动前）。M1 窗口（池=0/刻度1/自己回合）
            // 的任何模型动作（铺地/结束回合）都会关窗，宏必须赶在模型第一步之前代跑——计划 §1.2.2
            // 写「Step 入口」，但 Step 是模型动作的应用口，赶不上 M1 窗口的首个停靠，故一次判落位
            // 在此；「每局只算一次、不在 M2 重判」语义不变（_routeEvaluated 闩）。
            if (!_routeEvaluated && GreenPlan.M1Window(_core, _loop.Decider))
            {
                _routeEvaluated = true;
                GreenPlan.RouteActive = GreenPlan.RouteKeyReady(_core, _loop.Decider);
            }
            // 宏代跑期间挂起 mask 事件记账（宏不是模型动作，打出分不归模型那一步——计划 §1.2.3
            // 「不给模型 M1/M2 奖励/记分」）；下方 closing 在恢复 _maskActorSeat 后照常结算本步。
            int savedMaskActor = _maskActorSeat;
            _maskActorSeat = -1;
            while (TryRouteMacroAuto()) { }
            _maskActorSeat = savedMaskActor;

            // 停靠观测/动作表/L1-L3 外显/回合计数：loop.BuildStop 单源（四路枚举 + 回合切换复位，
            // 2026-11-27 S1 迁入 BattleDecisionLoop——本方法只组装训练协议 info 键，集合不变）。
            var stop = _loop.BuildStop();

            // P2 单步教师（2026-12-07，docs/绿预组策略执行.md §4.2；原《绿预组_P2_单步教师_20261207》§2.2，协议细节只在旧文，2026-12-13 并入，旧文全文在提交 `84f17de5`）：
            // TIDE_ROUTE_TEACHER=2 且路线激活、下一停靠点是模型座、M1/M2 窗口内 → 给「路线
            // 下一步」的 legal.Actions 行下标（CE 标签）。与 keepLabels 同口径：info 描述
            // **下一个** obs 的决策点（首个 reset 的 info 也带——第一个 obs 的标签）。
            // 路线外/线走完/行不匹配 → -1（宁可 -1 不教错）；_teacherSteps=路线内模型决策步
            // （命中率分母）、_teacherHits=teacherRow≥0（分子）。
            // 一次判补跑（闩保证幂等）：上方用 _loop.Decider 判，BuildStop 后的停靠方才是
            // info 描述的决策方（reset 首个 obs 由此覆盖）。
            if (!_routeEvaluated && stop.Decider != null && GreenPlan.M1Window(_core, stop.Decider))
            {
                _routeEvaluated = true;
                GreenPlan.RouteActive = GreenPlan.RouteKeyReady(_core, stop.Decider);
            }
            int teacherRow = -1;
            // 2026-12-10 M2 单步教师（M1 宏 + M2 模型）：TIDE_M2_TEACHER=1 且下一停靠点是模型座主阶段、
            // 刻度 3、路线未走完（GreenStepTeacher.RouteStepWindow）→ 给 M2 段的下一步行号（TryNextRow，
            // 逐段镜像 ApplyOpenT4：铺到 3/6 → 沃土#2 → 精灵 → 全献 → 归根 → 回铺 → 沃土#3）。
            // 与 M3 块互斥（刻度 3 vs ≥5）；标签只进 CE，不代执行。
            if (_m2Teacher && stop.Decider != null && ReferenceEquals(stop.Decider, _modelPlayer)
                && !stop.ResponseStop && !TargetPickGate.HasPending
                && GreenPlan.TurnScale(_core, stop.Decider) == 3
                && GreenPlan.RouteActive   // 2026-12-10：非路线局不计分母（TryNextRow 会 route-off，那是无教学局不是 miss）
                && GreenStepTeacher.RouteStepWindow(_core, stop.Decider))
            {
                _teacherSteps++;
                bool hasM2 = GreenStepTeacher.TryNextRow(_core, stop.Decider, stop.Legal,
                    out teacherRow, out string whyM2);
                if (hasM2 && teacherRow >= 0) _teacherHits++;
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m2-teach] seat={SeatOf(stop.Decider)} row={teacherRow}"
                        + $" hit={(hasM2 && teacherRow >= 0 ? 1 : 0)} why={whyM2 ?? "-"} rows={stop.Legal.Actions.Count}");
            }
            // 2026-12-10 M3 单步教师（两段课程 + 对照臂）：TIDE_M3_TEACHER=1 且下一停靠点是**模型座的主阶段**
            // 决策、刻度 ≥5、循环卡组（GreenStepTeacher.M3Window）→ 给「setup 链下一步」的行下标
            // （GreenStepTeacher.TryNextM3：垫地 → 沃土 → 垫地 → 献 → 归根 → 回铺 → 阿格洛斯 / 精灵）。
            // 传入的是 BuildStop 之后的最终表（引导档收表、摘除、兜底都已生效）——行下标与模型看到的是同一张表。
            // · _teacherSteps = 窗口内的主阶段模型决策步（命中率分母；响应窗/弃牌/拾取步不计）；
            // · _teacherHits = teacherRow ≥0 的步（分子）。无步/行不匹配 = -1，宁缺毋错。
            // 2026-12-07 P1 final 的说明仍然成立：P2 的 M1/M2 单步教师（TryNextRow）无调用方；这里只接 M3 段。
            if (_m3Teacher && stop.Decider != null && ReferenceEquals(stop.Decider, _modelPlayer)
                && !stop.ResponseStop && !TargetPickGate.HasPending && GreenStepTeacher.M3Window(_core, stop.Decider))
            {
                _teacherSteps++;
                GreenM3Step step;
                string why, detail;
                bool has = GreenStepTeacher.TryNextM3(_core, stop.Decider, stop.Legal, false,
                    out step, out teacherRow, out why, out detail);
                if (has && teacherRow >= 0) _teacherHits++;
                // 留痕（TIDE_DEBUG_GREEN=1）：逐停教师的档/行/原因 + 局面读数——对拍脚本（教师行 vs 执行器端态、
                // 命中率、各档分布）的数据源。只打印，不改选择。
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                    Console.WriteLine($"[m3-teach] seat={SeatOf(stop.Decider)} step={step} row={teacherRow} hit={(has && teacherRow >= 0 ? 1 : 0)}"
                        + $" why={why ?? "-"} rows={stop.Legal.Actions.Count} {detail ?? "-"}");
                // 教师缺行时把模型看到的这张表逐行打出来（TIDE_M3_ROWS=1；对拍排查「想要的行不在表里」）
                if (!(has && teacherRow >= 0) && Environment.GetEnvironmentVariable("TIDE_M3_ROWS") == "1")
                    Console.WriteLine("[m3-rows] " + GreenStepTeacher.DescribeRows(stop.Legal));
            }

            // 动作预测 S4（2026-11-29 晚用户口径）：事件奖励收尾——
            //   ① 新停靠点=本步行动方自己的决策点 → 扫手牌 mask 0 跃迁（解锁 +w，每卡本局一次）；
            //   ② 无论新停靠点是谁，把本步行动方的分值增量按 λ 记入本步奖励（打出事件已在 Apply 内入账）。
            // 只增不减：留着不加不减；不再有任何「扣回」项。
            int actorSeat = _maskActorSeat;
            if (actorSeat is 0 or 1)
            {
                if (_maskShapingLambda > 0f)
                {
                    if (stop.Decider != null && SeatOf(stop.Decider) == actorSeat)
                        ScanMaskUnlocks(_core, stop.Decider, stop.Legal);
                    float maskDelta = _maskScore[actorSeat] - _maskScoreAtStepStart;
                    if (maskDelta > 0f)
                    {
                        float add = _maskShapingLambda * maskDelta;
                        reward += add;
                        _maskRewardSum += add; // 读数：stats.mask_reward_sum（只读，不参与判据）
                    }
                }
                // K1（2026-11-29）：时限奖励——阿格洛斯真正落地按回合付款（款在事件里算好），
                // 本步结清行动方这一段的增量；只增不减。
                if (_heroDeadlineLambda > 0f)
                {
                    float heroDelta = _heroBonus[actorSeat] - _heroBonusAtStepStart;
                    if (heroDelta > 0f)
                    {
                        reward += heroDelta;
                        _heroRewardSum += heroDelta; // 读数：stats.hero_reward_sum
                    }
                }
                _maskActorSeat = -1; // 单步消费
            }

            return new TideStepResult
            {
                Obs = stop.Obs,
                Legal = stop.Legal,
                Reward = reward,
                Done = _loop.IsGameOver,
                Winner = _loop.Winner,
                Reason = _loop.Reason,
                Turn = _core.TurnEngine.TurnNumber,
                ModelSeat = ModelSeat,
                DecisionSeat = _loop.IsGameOver ? -1 : SeatOf(stop.Decider),
                ResponseStop = stop.ResponseStop,
                LoopPruned = stop.LoopPruned,   // L3-A：收口那一步 true（协议 info.loopPruned）
                LoopReason = stop.LoopReason,  // 协议 info.loopReason（cycle/stall/budget/""）
                TurnActions = stop.TurnActions, // 协议 info.turnActions（本回合已用步数）
                // 2026-11-23 行为仪表（B4 用户口径）：模型侧「牺牲 + 回收」与 14 费大哥落地计数，
                // 每局累计、ResetCore 清零；协议 info.mSac/mRec/mChain/mAgros/mAgrosTurn。
                ModelSacrifices = _mSac,
                ModelRecalls = _mRec,
                ModelChain = _mChain,
                ModelAgros = _mAgros,
                ModelAgrosTurnMin = _mAgrosTurnMin,
                // G2-a（2026-12-02）：前缀是否在 payoff 前置态交棒（1）或兜底超时（1）——互斥
                ModelPrefixed = _mPrefixed,
                ModelPrefixTimeout = _mPrefixTimeout,
                // G2-b（2026-12-03）：交棒前 Setup（归根前段）失败局数——只诊断，不改判
                ModelPrefixSetupFail = _mPrefixSetupFail,
                // 2026-12-10 全代打（mode 4）：交棒时阿格洛斯已在场（1）/ 未落地才交棒（0）
                ModelPrefixAgros = _mPrefixAgros,
                // G2-T5（2026-12-04）：mode 3 交棒 key 掩码 / 交棒回合（0=未交棒）
                ModelGreenKeys = _mGreenKeys,
                ModelPrefixTurn = _mPrefixTurn,
                ModelGreenPayoff = _mGreenPayoff,
                // 分步编码 M1（2026-12-05）：本局模型侧 M1 识别 / 释放成功计数（各 0/1）
                ModelM1Picks = _m1Picks,
                ModelM1Done = _m1Done,
                ModelM1UnguidedPicks = _m1UnguidedPicks,
                ModelM1UnguidedDone = _m1UnguidedDone,
                // 分步编码 M1 奖惩（2026-12-07）：窗口开着没点（miss）/ 点了但执行器中止（abort）各 0/1
                ModelM1Miss = _m1Miss,
                ModelM1Abort = _m1Abort,
                ModelM1UnguidedMiss = _m1UnguidedMiss,
                ModelM1UnguidedAbort = _m1UnguidedAbort,
                // 2026-12-07 判别闸：答开/答不开/标签（key 齐否）
                ModelM1JudgeYes = _m1JudgeYes,
                ModelM1JudgeNo = _m1JudgeNo,
                ModelM1JudgeKeyReady = _m1JudgeKeyReady,
                // 2026-12-07 M2 判别闸：答开/答不开/label（CanStart(ModeOpenT4)）
                ModelM2JudgeYes = _m2JudgeYes,
                ModelM2JudgeNo = _m2JudgeNo,
                ModelM2JudgeKeyReady = _m2JudgeKeyReady,
                // P1 路线宏教师（2026-12-07）：一次判结果 + M1/M2 宏执行状态（info.routeActive/routeM1/routeM2）
                RouteActive = GreenPlan.RouteActive ? 1 : 0,
                RouteM1 = _routeM1,
                RouteM2 = _routeM2,
                // P2 单步教师（2026-12-07）：下一停靠点的教师行下标（-1=无）+ 本局路线内步数/命中数
                TeacherRow = teacherRow,
                TeacherSteps = _teacherSteps,
                TeacherHits = _teacherHits,
                ModelPhiBefore = _mPhiBefore,
                ModelPhiAfter = _mPhiAfter,
                ModelBehavior = _mBehavior,
                ModelActionType = _loop.LastAction.Type.ToString(),
                // 2026-11-23 追加：绿成长（沃土打出 / T1·T3 地数）+ 红法术线（血偿/炸弹/同回合斩杀尝试）
                ModelGrow = _mGrow,
                ModelLandT1 = _mLandT1,
                ModelLandT3 = _mLandT3,
                ModelBlood = _mBlood,
                ModelBomb = _mBomb,
                ModelCombo = _mCombo,
                ModelAtkSafe = _mAtkSafe,
                ModelAtkRisky = _mAtkRisky,
                ModelAtkFace = _mAtkFace,
                ModelAtkAny = _mAtkAny,
                // S3-3 遗留：decider 链闩位（只读仪表；终局步=全量）
                ChainBits = SeatOf(stop.Decider) is >= 0 and <= 1 ? _chainBits[SeatOf(stop.Decider)] : 0,
                ChainDone = SeatOf(stop.Decider) is >= 0 and <= 1 && (_chainBits[SeatOf(stop.Decider)] & 8) != 0,
                // 动作预测 S4（v23 晚）：本局 mask 事件奖励累计（协议 info.mMaskSum；只读读数）
                MaskRewardSum = _maskRewardSum,
                // K1（2026-11-29）：本局时限奖励累计（协议 info.mHeroBonus；只读读数）
                HeroRewardSum = _heroRewardSum,
                // v24（2026-12-01 P2）：keep-set 标签（decider 手牌槽对齐 obs cards_；非绿循环卡组=null）
                KeepLabels = BuildKeepLabels(stop.Decider),
                // 信念批次（2026-12-04 隐藏信息闭环）：信念头标签——decider 对手的隐藏手牌/牌库卡名桶，
                // 本步出牌座次/类别，以及当前动作表逐行预言类别/分组。只进 info（不进入 obs/奖励）。
                OppHandNameIdx = BuildOppNameIndices(stop.Decider, Zone.Hand),
                OppDeckNameIdx = BuildOppNameIndices(stop.Decider, Zone.Deck),
                LastPlaySeat = _lastPlaySeat,
                LastPlayType = _lastPlayType,
                ProphecyType = BuildRowInts(stop.Legal, a => a.ProphecyType),
                ProphecyGroup = BuildRowInts(stop.Legal, a => a.ProphecyGroup),
            };
        }

        /// <summary>信念批次：decider 的对手在指定区的卡名稳定桶（去重升序）；无 decider/区=空表。</summary>
        private int[] BuildOppNameIndices(Player decider, Zone zone)
        {
            if (decider == null || _core?.ZoneManager == null) return Array.Empty<int>();
            var opp = decider.Opponent;
            var cards = opp == null ? null : _core.ZoneManager.GetCards(opp, zone);
            if (cards == null) return Array.Empty<int>();
            var set = new SortedSet<int>();
            foreach (var c in cards)
            {
                var name = (c as IHasName)?.CardName;
                if (!string.IsNullOrEmpty(name)) set.Add(TideNameIndex.Of(name));
            }
            return set.ToArray();
        }

        /// <summary>信念批次：动作表逐行整数（长度=合法动作数；无动作=空表）。</summary>
        private static int[] BuildRowInts(LegalActionEnumerator legal, Func<TideAction, int> pick)
        {
            if (legal?.Actions == null) return Array.Empty<int>();
            var arr = new int[legal.Actions.Count];
            for (int i = 0; i < arr.Length; i++) arr[i] = pick(legal.Actions[i]);
            return arr;
        }

        /// <summary>v24（2026-12-01 P2）：decider 手牌槽的 keep/dump 标签（keep-set 辅助头 BCE 的标签源）。
        /// 与 obs cards_ 槽位对齐（TideObservation.CardIndex 单源）；GreenPlan.BuildKeepSet 单源——
        /// keep=null（非固定段）时手牌全 0（dump）；decider 非绿循环卡组返回 null（协议空表）。</summary>
        private int[] BuildKeepLabels(Player decider)
        {
            if (decider == null || _core == null || !GreenPlan.IsLoopDeck(_core, decider)) return null;
            var keep = GreenPlan.BuildKeepSet(_core, decider);
            var labels = new int[TideObservation.MaxCardsTotal];
            for (int i = 0; i < labels.Length; i++) labels[i] = -1;
            var hand = _core.ZoneManager.GetCards(decider, Zone.Hand) ?? new List<Card>();
            for (int i = 0; i < hand.Count; i++)
            {
                var c = hand[i];
                if (c == null) continue;
                int slot = TideObservation.CardIndex(decider, decider, Zone.Hand, i);
                if (slot < 0 || slot >= labels.Length) continue;
                labels[slot] = keep != null && keep.Contains(c) ? 1 : 0;
            }
            return labels;
        }
    }
}
