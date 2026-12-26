using System;
using System.Collections.Generic;
using System.IO;
using CardCore;
using CardCore.Attribute;
using GameBoard;

namespace CardCore.AI.NeuralEnv
{
    /// <summary>
    /// 状态快照：把 GameCore 当前局面编码成「当前决策座次」视角的固定维度特征向量，
    /// 契约对齐 ygo-agent 的 cards_/global_ 表格（(实体数 × 特征维)，不是棋盘网格）。
    /// 纯读状态，不改任何核心。
    ///
    /// v3 契约（2026-10-14，tide_rl/docs/action_space_v3_contract.md，对账依据=仓库根
    /// AI训练准备_v3对账报告_2026-10-14.md）：
    ///
    /// 槽位分配（每玩家 78 槽，共 156 槽 + 尾块 37 = 193；容量=引擎真值精确对齐）：
    ///   [0..9]   战场 Battlefield (10 = BattlefieldCapacityPerPlayer，单位区 5+5；2026-12-04 原场地格复用)
    ///   [10..23] 元素池 ElementPool (14 = 地牌槽编码容量护栏——2026-10-15 规则硬顶退役后仅编码上限；按色叠格)
    ///   [24..35] 手牌 Hand (12 = 编码护栏；2026-12-25 起无手牌上限，第 13+ 张仍可打出只是来源槽不编码)
    ///   [36..65] 除外区溢出段 Exile overflow (30 = **v27 改义**：原墓地 Graveyard 槽——2026-12-25 墓地整链
    ///            移除、卡牌去向一律除外区；除外区第 9..38 张落此段，zoneKind=3；超出 38 张截断)
    ///   [66..68] 发动区 Activation (3，S3b 删发动区后恒零——布局不变免重训)
    ///   [69]     场地区 FieldZone (1，恒空墓碑——2026-12-25 角色技能系统删除，技能卡不再编码)
    ///   [70..77] 除外区主段 Exile (8 = v10 逐卡入册，区内时序 index0=最先放逐；zoneKind=9；第 9 张起进 [36..65])
    /// v9（2026-11-02 牌库双通道）：尾接己方牌库块 [156..185] 共 30 槽（仅决策座次方，无序集合
    /// 按内容哈希排序编码——见 WriteOwnDeck；对方牌库不进 cards_，走 g[50..57] 开局标签通道）。
    /// v21（2026-11-24 卡组分布与策略分界）：牌库块语义改「每种唯一卡一槽 + 卡特征 [157] 张数」
    ///（30 槽=唯一卡种类上限，总张数不再影响可见性）；己方牌库开局标签进 g[90..97]、
    /// 牌库唯一卡超 30 种的截断标记 g[98]。
    /// v10（2026-11-02 观测欠账四件套）：+牌库顶槽 [186]（光环命中才编码，防泄露下一抽）
    /// +对方牌库被展示卡块 [187..190]（RevealRules 信息轴）；对方手牌被展示卡豁免为全特征开图。
    /// 对方手牌是隐藏信息：只写 valid+controller（不开图），张数在 globals g[6]。
    ///
    /// 位置特征 [66][67]：单位格=落位钉子+first-free（槽序≠格序，必须显式编码；
    /// 摧压溅射=左右同排）；地牌格=按色固定（LandCellOfElement——格坐标即锁色）。
    /// board=null 时单位位置降级 -1（不炸）；地牌格是纯几何不需 board。
    /// 地牌横置态在 PooledCard 包装上（本版从包装读）；生物 2026-12-25 横置改耗体后卡特征 [6]=力竭
    ///（IsExhausted）、[7] canAttack 改读体力闸——见 WriteCardRow。
    /// </summary>
    public sealed partial class TideObservation
    {
        // ---- 维度常量（Python 侧只改这些，模型不动）----
        // v11（2026-11-05 充能系统动作化）：动作空间语义变更——Charge 行从「带充能效果的卡逐色
        // 一行（Color 承载选色）」改为「任意手牌卡每卡一行（免元素、选色移交引擎结算期反问，
        // AI 代取最大余量色）」；充能从主动效果入栈改为速度0系统动作。观测布局（槽位/特征数）不变，
        // 旧 v10 模型对充能行的语义不符作废（python LAYOUT_VERSION 同步升 11）。
        // v10（2026-11-02 观测欠账四件套）：卡槽 116→189——墓地区 4→30 全量（新死优先保留）、
        // 除外区逐卡 8 槽入册（连带修复 LAE 目标槽位断链：除外回收/深墓地卡 IndexOfCard 原恒 -1）、
        // 对方手牌被展示（Exposed）卡豁免为全特征开图、尾块 +牌库顶槽 1（TopDeckAsHandAura
        // 光环命中才编码——防泄露下一抽）+对方牌库被展示卡 4（RevealRules 信息轴接入）。
        // 每玩家槽 43→77、DeckBase 86→154。NCard/NGlobal 不变（zoneKind 值扩 7/8/9）。
        // 旧 v9 模型布局不符作废（python MAX_CARDS/LAYOUT_VERSION 同步升 10）。
        // v9（2026-11-02 牌库双通道）：卡槽 86→116（尾接己方牌库块 [86..115] 共 30 槽，仅决策
        // 座次方、按内容哈希排序编码防泄露洗牌顺序）+ 卡特征 115→116（尾加 [115] zoneKind——
        // 逐卡编码器无槽位位置嵌入，不加则牌库卡与手牌卡特征同形不可区分）+ globals 50→58
        //（尾加 g[50..57] 对方牌库开局标签：GameCore.OriginalDeckOf 快照，整局恒定）。
        // 旧 v8 模型布局不符作废（python MAX_CARDS/N_CARD_FEATURES/N_GLOBAL_FEATURES/LAYOUT_VERSION 同步升 9）。
        // v8（2026-11-02 LAE 多目标动作空间）：动作特征 8→11 维——追加 [8]target2Index/[9]target3Index/
        // [10]nTargets（多目标组合行次目标可见；逐原子 effCount 选 N 与 EmitCombinations 组合行可区分）。
        // 旧 v7 模型布局不符作废（python LAYOUT_VERSION 同步升 8、N_ACTION_FEATURES 8→11）。
        // v7（2026-10-29 对座镜像修订）：盘面坐标轴平移——双方六格行同列带 x1..x6、P2 改
        // 上下镜像像（槽位数/容量与 v6 一致，位置特征 posX/posZ 分布位移；python LAYOUT_VERSION 同步升 7）。
        // v6（2026-10-29 P11 盘面重塑）：战场槽 12→9（单位区 4+5）——每玩家 46→43 槽、
        // 后续区域槽位整体前移 3；位置特征归一化分母随 BoardLayout.Width 8→7。
        // 旧模型权重作废（python LAYOUT_VERSION 同步升 6）。
        // v5（2026-10-29）：删卡特征 [113]——NCard 116→115、N_GLOBAL 不变。
        // v12（2026-11-06 墓碑清理）：TideActionType 空洞移除连续重排——动作特征[1] type 数值漂移，
        // 旧模型作废（python LAYOUT_VERSION 同步升 12）。
        // v13（2026-11-08 目标选择重构步5）：动作特征 11→12 维——[11]referenceIndex（参照角色选位
        // 镜像，Reference Enumerate spec 进动作空间）；旧模型作废（python LAYOUT_VERSION 同步升 13）。
        // v14（2026-11-15 目标区域共享规格 v0.2 §6）：动作特征 12→14 维——[12]targetZoneRank
        //（首目标区域序，TargetZoneGrouping.ZoneRankOf 单源）/ [13]targetSideRank（归属，枚举者视角）；
        // 训练未开始、无兼容负担；旧 ONNX/fixture 作废（python LAYOUT_VERSION/N_ACTION_FEATURES 同步升 14）。
        // v15（2026-11-18 场地特殊化 §P7）：场地卡拆出战场单位槽——卡槽 189→191（尾部专用块
        // [189]=己方场地卡/[190]=对方场地卡，zoneKind=10）；**2026-12-03 场地概念移除后
        // [189]/[190] 保留为恒空槽（v25 起址迁 [191]/[192]，动作行/编码已删）**。
        // v16（2026-11-19 P-1 稳定 ID 派生下标 C 方案）：身份下标语义换血——卡身份池
        // 1024→16384（TideCardIndex 稳定派生）、EffectType 池 256→4096（CardIdentityService
        // 稳定派生）、「未登记=0」语义废弃（0 只表示 hash=0）。观测/动作特征**维度不变**
        //（卡 116/动作 14/globals 58），但下标取值分布与 embedding 表大小变化——旧
        // checkpoint/ONNX/fixture 全部作废；OnnxTidePolicy 按 pool size 拒旧模型（P-1 §0.4.3）。
        // v17（2026-11-19 P1 v0.3 移动/宣言）：动作特征 14→**17** 维——+[14]moveCellX/[15]moveCellZ
        ///（Interaction.MoveX/Z，-1=无）、[16]declaredNameIndex（宣言候选序号 0..15，-1=无）。
        // 2026-12-04（信念批次）：检索/强夺/窃取宣言恢复**每候选一行**——[16]=候选序号 0..15
        //（检索=己方牌库去重名、多行模型选；强夺/窃取=RevealedNameMemory 见过的对手该区名字中
        // 分数最高的一名、恒 0/1 行；不再用预组常见名。上限 16），候选空仍单行空宣言（[16]=-1）。
        // 维度不变、不升布局；移动行=目标×合法空格（MaxMoveRows=20，v25）。
        // UnsupportedForAi 对 MoveUnit 的裁剪已删除。旧 checkpoint/ONNX/fixture 全部作废（v0.3 原文的 v16 号已被 P-1 占用）。
        // v18（2026-11-19 P2 永久物落格）：动作特征 17→**18** 维——+[17]placementCell（己方
        // UnitCells 格下标，v25 起 0..9；-1=非落格行）。永久物（生物/结界）PlayCard/RespondPlay 行×空格
        // 逐格展开（MaxPlaceRows=10，v25 起），Apply 声明成功即 PinCard（镜像 SimpleAI.TryPinPlacement 时点）。
        // 旧 checkpoint/ONNX/fixture 全部作废。
        // v19（2026-11-20 绿套补盲，docs/AI绿套学习与观测补盲_修改计划.md）：globals 58→**70**
        //——尾加 g[58..69] 剩余可用元素块（己方四色/Any/总量 + 对方四色/Any/总量——「还差几点出
        // 大哥」「对手能不能响应」可算；牺牲/蛰伏的 +1 Any 收益首次可见）；卡特征 116→152
        //（原子参数块 AtomParamDim 6→9：+settleKind/branchParam/branchBudget/costTotal 四槽，
        // 删恒 0 的 Mana 两死维并修掉 dim=6/写 7 值的错位；分支身份进原子哈希）；同日晚批
        //死亡计数原子属性化（分支挂载退役）再补死亡计数维 [152]→卡特征 **153**。
        // 旧 checkpoint/ONNX/fixture 全部作废（v18 模型按 dims 拒载→回落 SimpleAI，重训后恢复）。
        // v20（2026-11-20 AI 召唤落位+团结观测，原《AI召唤落位与团结观测_修改计划》§3.3/§3.4/§5，已删 2026-12-13）：
        // 动作 18→**20**——[17]placementCell 扩义「召唤计划行=计划首格（含 Activate 行——类型闸
        // 修复，此前 9 个锚点行被 FoldEquivalentRows 误并）」；+[18]summonPlan（0=默认/1..9=锚点/-1）、
        // +[19]summonUnityHits（该计划落位后团结达标数 0..6/-1，PredictUnityHits 单源；拍板保留）。
        // 卡特征 153→**157**——+[153] 邻接己方生物数/6（团结口径=只数活生物，与
        // BoardState.AdjacentOccupantCount 同过滤）、+[154..156] 引擎奖励摘要
        // （CardIdentityService.EngineRewardOf：载荷数/首奖励原子类型/首奖励值——**不进身份哈希**）。
        // globals 70→**88**——+g[70..78] 己方 9 单位格占用码（0=空/1=己/2=敌，/2）、
        // +g[79..87] 各格 6 邻己方生物数/6（团结口径；SummonPlacementRules.AdjacentOwnCreatures 单源）。
        // 无棋盘（服务器/纯核心）各块写 0 不炸。Python LAYOUT_VERSION/N_CARD_FEATURES/
        // N_GLOBAL_FEATURES/N_ACTION_FEATURES 同步 20/157/88/20（副本随刷新）；旧 checkpoint/
        // ONNX/fixture 全部作废（按 dims 拒载回落 SimpleAI）。
        // v21（2026-11-24 观测·卡组分布与策略分界，docs/观测_卡组分布与策略分界_实施方案.md）：
        // 己方牌库块 [154..183] 语义换血——由「每张物理卡一槽」改「**每种唯一卡一槽 + 张数**」：
        // DeckSlots=30 仍是槽总数，但口径变**唯一卡种类上限**（总张数不再影响可见性——此前绿 60 张
        // 经 30 槽截断只编码出 2 种卡）；同内容副本合并为一组，组内张数写卡特征 [157] countInZone
        //（其它区恒 1）；唯一卡 >30 种按排序键截断并在 g[96] 标记（不静默）。
        // 卡特征 157→**158**（+[157] countInZone）；globals 88→**97**——+g[88..95] 己方牌库开局
        // 标签（DeckTagsOf(OriginalDeckOf(me))，与对方 g[50..57] 同函数同口径）+g[96] deckTruncated。
        // 动作特征 20 不变。旧 checkpoint/ONNX/fixture 全部作废（按 dims 拒载回落 SimpleAI）；
        // 同批（维度不变、身份换血）：生物攻/守资格按「带发动条件的主动效果」进内容身份——原子槽
        // [10]=攻击/[11]=守卫、结构哈希含其骨架、卡特征 [7] 可攻击粗判加攻资格闸（此前火灵·攻/守
        // 仅攻守资格不同、观测逐位相同——牌库块按特征行分组时会被并成一种卡，赤红只见 4 种）。
        // 死亡计数 [152] 同批改原始层数（2026-11-24：手牌累计无上限 + 计价改基价 +2 开启费——
        // 旧 /9 归一化与 ×4 计价口径随满值口径退役）。
        // Python LAYOUT_VERSION/N_CARD_FEATURES/N_GLOBAL_FEATURES 同步 21/158/100（v21 定稿 2026-11-24：
        // globals 97→100，+手牌上限三槽 g[97..99]——见 NGlobal 尾加注释）。
        // A6（2026-11-24 逐目标单选·同日，docs/回到一期训练目标.md 阶段 A6）：动作特征 **20 维不变、
        // 语义变更**——[8]/[9] 次目标维废止恒 -1（组合行退役）；[10] 由 nTargets 改 **PicksRemaining
        // 剩余待选数**（0=无目标/提交行、1=单步行/最后一步、N=纯固定计划剩余步数、-1=计划含可变
        // 数量 spec）。多目标效果改「每步选 1 个目标」（TargetPickGate 累积，提交按计划序拼全集）。
        // v22（2026-11-26 二期 S2a，docs/二期训练架构_实施计划.md（已删 2026-12-07） §4——时域/粒度修复）：动作特征
        // 20→**26**——+[20]pickMode（0=普通行/1=选项提交行〔macro：多步拾取计划的一次性完成行，
        // Targets=空、[10] 语义保持，TargetPickGate.OpenAndAutoComplete 按共享序选满提交〕/
        // 2=闸内选项步〔step 路径诊断〕；进 LAE.Signature 防误摘）+[21..24] 效果前 4 个原子的
        // AtomTypeIndex/4096 +[25] 原子数/16；同批 PlayLand 折叠键并来源卡身份（C8）。模式开关
        // reset 选项 picksMode=macro（默认）/step/both。卡特征 158/卡槽 191/globals 100 不变；
        // 动作编码器输入 276→282——旧 checkpoint/ONNX/fixture 全部作废（热启动走
        // merge_params_by_shape 并树，v21 动作编码器 kernel 变 reshaped）。
        // v24（2026-12-01 P2 结构段，docs/AI训练_P2_改代码单_2026-12.md（已删 2026-12-07））：globals 100→**108**
        //（+8 绿计划量 g[100..107]：相位 one-hot ×4 + 地差/归根缺口/阿格洛斯缺口/keep 集大小——判据
        // 与脚本同源走 GreenPlan 共享层）；动作特征 [8] 由「恒 -1 次目标维」改义为 **key 烧牌严重度**
        //（-1=非逐张铺地行/0=烧非 key/1=烧 keep 集 key/2=烧手里最后一张归根·阿格洛斯）；
        // [20]pickMode 扩 **3=铺地 macro 行**（绿座位非 key 铺地折叠，每色 ≤1 条、引擎按
        // GreenPlan.LandBurnPriority 挑牌）；GreenCycle=14 扩 [4]modeIndex 0..3（0=旧两步/1=OpenT2/
        // 2=OpenT4/3=Payoff，整段内部执行）。卡特征 160/卡槽 191/动作 26 维/14 类型不变；
        // 卡表/效果/规则零改动（环境冻结 E16）。旧 checkpoint/ONNX/fixture 全部作废。
        // v27（2026-12-25 定稿版，三项迁移——旧 checkpoint/ONNX/fixture 作废）：
        //   ① 槽 [36..65] 墓地改义**除外区溢出段**（zoneKind 3=除外溢出，与 9=除外主段同区；同卡只占一槽：
        //      除外区 index0..7→[70..77]，8..37→[36..65]）；Zone.Graveyard 不再编码；
        //   ② globals 死位置零：g[38..40]/g[42..44] 英雄技能三维（角色技能系统删除；**g[41]/g[45] 角色攻击
        //      弹药/5 保留**——角色参战未删）、g[99..101] 手牌上限三位（彻底取消手牌上限）、
        //      g[11]/g[12] 墓地计数（除外计数在 g[15]/g[16]）——维度全部保留，语义迁移仍须重训；
        //   ③ 卡特征 [6] 横置→**力竭**（IsExhausted；地牌仍读包装横置）、[7] canAttack 改读体力闸
        //      （CanSpendStamina(AttackStaminaCost)）；动作类型 HeroSkill=5 / DiscardChoice=13 退役为墓碑号位
        //      （枚举器不再产生，Python ACTION_TYPES 同步标注）。
        public const int LayoutVersion = 27;
        // v23 动作预测；v24 P2 globals→108；v25 战场 9→10（globals 110）；v26（2026-12-07）globals→115（+3 key 计数 + M1Done + M2KeyReady）
        public const int MaxCardsPerPlayer = 78; // v10：43→77（墓地 4→30、除外 8 入册）；v25：77→78（战场 9→10，后续区域槽位整体 +1）
        // v9 己方牌库块（尾接全局块，不走 ZoneLayout 每玩家偏移语义——专用 DeckBase+排序名次路径）：
        // v21 起槽=**唯一卡种类**上限（每种唯一卡一槽、[157] 写张数）——超过 30 种按排序键截断
        //（g[96]=1 标记）；v20 及以前=物理卡截断护栏（初始整组 30 恰满；衍生物入库超出不编码）。
        public const int DeckSlots = 30;
        public const int DeckBase = MaxCardsPerPlayer * 2;                    // v10：86→154；v25：154→156（每玩家 78）
        public const int DeckTopSlot = DeckBase + DeckSlots;                  // v25 [186]：牌库顶虚拟手牌（光环命中才编码）
        public const int OppDeckExposedSlots = 4;                             // v10：对方牌库被展示卡截断护栏
        public const int OppDeckExposedBase = DeckTopSlot + 1;                // v25 [187..190]
        // v15 场地专用块（尾部追加）已随 2026-12-03 场地概念移除：两个槽保留为**恒空保留槽**
        //（场地动作行/编码已删；v25 起址随战场 +1 前移到 191）。
        public const int ReservedBase = OppDeckExposedBase + OppDeckExposedSlots; // [191] 原场地块起址（v25：189→191）
        public const int ReservedSlots = 2;                                       // [191]/[192] 恒空
        public const int MaxCardsTotal = ReservedBase + ReservedSlots;            // 193（v25：每玩家 78×2 + 尾块 37）
        // 卡特征布局（内容身份三通路，[15..] 由 CardIdentityService 推导；槽位下标全部由
        // AtomIdSlots 派生——扩容只改 AtomIdSlots 一处，python N_CARD_FEATURES 同步）：
        //   [0..13]  状态特征（valid/controller/超类/力量/生命/费用/横置/关键词/指示物…实时值）
        //   [14]     LandTrait（v3 复用神佑死维：TapCreature 资格与威胁预测）
        //   [15..26] 原子精确内容哈希下标（跨效果按执行序展平，超出 12 个截断；参数敏感。
        //            容量依据 2026-10-16：正式卡满配 9 = 代价1 + 主动/自动组合各按2 + 关键词3，留3槽余量。
        //            v21：生物的 [10]=攻击资格原子 / [11]=守卫资格原子（战斗底盘——卡面声明的攻/守
        //            资格按「带发动条件的主动效果」入身份，CardIdentityService.ChassisAttackSlot/GuardSlot
        //            预留位，未声明=0），效果原子占 [0..9]；非生物两槽恒 0）
        //   [27]     组合结构哈希下标（时点/条件/代价/Steps 骨架 =「怎么组合」；v21 起含生物攻/守
        //            资格的合成效果骨架——攻击=主要阶段主动、守卫=响应拦截）
        //   [28]     关键词/tag/光环组合哈希下标
        //   [29..40] 原子 EffectType 下标（原子表内排名，参数无关；[10]/[11]=Attack/Guard 类型行，
        //            有攻击/守卫资格的生物各共享同一行）
        //   [41..148] 原子参数浮点块（12 槽 × CardIdentityService.AtomParamDim=9 维；v19 布局见其头注释：
        //            value(引擎门槛x)/settleKind/branchParam/branchBudget/kinds三槽/amp/costTotal）
        //   [149][150] 格坐标 x/Width、z/Height（未落格 = -1）
        //   [151] zoneKind；[152] 死亡计数原始层数（2026-11-20 原子属性化补 1 维；2026-11-24 手牌累计
        //            无上限、去 /9 归一化——旧满值口径退役；关/无=0）
        //   [157] countInZone（v21：该槽代表的同特征卡张数；己方牌库块=组内张数，其余区恒 1）
        // 精确哈希 = 冻结的查表身份；类型 + 参数 = 泛化通路。0 = 无该成分 / token / 未登记。
        public const int HashIdStart = 15;
        public const int AtomIdSlots = CardIdentityService.ChassisGuardSlot + 1; // =12。2026-10-16 6→12（正式卡满配9+余量3）；v21 经底盘预留槽派生（[10]攻击/[11]守卫），观测必覆盖到它们
        public const int StructureSlot = HashIdStart + AtomIdSlots;            // [27] 组合结构哈希
        public const int CompositionSlot = StructureSlot + 1;                  // [28] 关键词/tag/光环组合哈希
        public const int TypeIdStart = CompositionSlot + 1;                    // [29..40] 类型下标槽
        public const int ParamStart = TypeIdStart + AtomIdSlots;               // [41..] 参数块
        public const int PosXSlot = ParamStart + AtomIdSlots * CardIdentityService.AtomParamDim; // [113]
        public const int PosZSlot = PosXSlot + 1;                              // [114]
        // v9 区域种类 [151]：显式映射（不依 Zone 枚举序，防重排）——0=战场 1=元素池 2=手牌
        // 3=**除外区溢出段**（v27 改义，原墓地——除外区第 9 张起）4=发动区（恒零）5=场地区（恒空墓碑）
        // 6=己方牌库块；v10 扩 7=牌库顶虚拟手牌 8=对方牌库被展示 9=除外区主段；
        // v15 的 10=场地卡已随 2026-12-03 场地概念移除（值保留不复用；[191]/[192] 恒空）。
        // 对方隐藏手牌=2（WriteConcealedCard；被展示卡豁免为全特征，仍写 2=手牌）。
        // v19：[115]→[151]（参数块 6→9 维整体后移；语义不变）。
        public const int ZoneKindSlot = PosZSlot + 1;                          // [151]
        // 死亡计数维 [152]（2026-11-20 原子属性化补 1 维；2026-11-24 口径更新）：该卡
        // 2026-12-26：死亡计数开关清除——该维恒 0（槽位保留，布局不漂移）。旧：DeathTollCounter 原始层数（与 state 段毒素 [9] 同族——v21 起手牌累计
        // 无上限，旧 /9 归一化随满值口径退役）；死亡计数增幅=原子属性 deathToll（与 rand/defer
        // 同级），手牌累计、进战场冻结、离场清零——计数实时值此前完全不可见（模型只能从伤害反推）。
        public const int DeathTollSlot = ZoneKindSlot + 1;                     // [152]
        // 邻接维 [153]（v20 2026-11-20 计划 §3.4 团结观测）：战场卡所在格的 6 邻**己方生物数** /6
        //（团结口径——只数 IsAlive∧IsLivingUnit∧同 controller，结界/角色格/地牌格/敌方不计；
        // SummonPlacementRules.AdjacentOwnCreatures 与 BoardState.AdjacentOccupantCount 同过滤）。
        // 团结卡参数块 branchParam=x 已在，本维减 x=触发差可算；非战场卡=0。分母 6=六邻上限。
        public const int AdjacencySlot = DeathTollSlot + 1;                    // [153]
        // 引擎奖励摘要 [154..156]（v20 计划 §3.4，CardIdentityService.EngineRewardOf 只读——**不进
        // AtomHash/ContentId**，身份哈希仍 v19 口径）：[154] 奖励载荷数（branch.then 原子数+effectId
        // 计 1，钳 3）；[155] 首奖励原子 AtomTypeIndex（effectId 引用=0；无=0）；
        // [156] 首奖励原子 value（钳 99）。团结/引擎卡「达标后给什么」首次可见。
        public const int EngineRewardCountSlot = AdjacencySlot + 1;            // [154]
        public const int EngineRewardType0Slot = EngineRewardCountSlot + 1;    // [155]
        public const int EngineRewardValue0Slot = EngineRewardType0Slot + 1;   // [156]
        // 同区张数维 [157]（v21 2026-11-24 卡组分布与策略分界）：该槽代表的**特征行全同**卡张数——
        // 己方牌库块=该唯一卡组内张数（原始计数不归一化，钳 99，与费用 [5] 同族；v21 起牌库块
        // 每种唯一卡占一槽，张数在此读）；其余各区（手牌/战场/除外区/牌库顶/…）恒 1。
        // 不变量：valid=1 ⇔ countInZone≥1；空槽/对方隐藏手牌以外恒 0 的槽只有空槽。
        public const int CountSlot = EngineRewardValue0Slot + 1;               // [157]
        // 动作预测两维（v23 2026-11-29；CardPlayability 判定，FillPlayability 在 legal 枚举后回填）：
        // [158] unmetMask：1 费用不足 / 2 缺对应色 / 4 目标不合法 / 8 代价未满足 / 16 其他；0=可用
        // [159] fixableThisTurn：0/1（费用不足/缺色可由本回合放地补上）
        public const int UnmetMaskSlot = CountSlot + 1;                        // [158]
        public const int FixableSlot = UnmetMaskSlot + 1;                      // [159]
        public const int NCard = FixableSlot + 1; // v19：153；v20：157；v21：158；v23：160（+unmetMask/fixable）；python N_CARD_FEATURES 同步
        // globals v3（50 维，契约 §5——重排序+归一化+放逐计数+弹药维；v2 g[48] 冗余删除）：
        //   g[0..16] 双方生命/30、回合/40、相位、座次、各区计数（g[11]/g[12] 原墓地/30——v27 起恒 0；
        //   牌库/60、g[15]/g[16] 除外计数）；
        //   g[17..28] 临时钱包 12 维；g[29] 栈占用；g[30..31] 势能 Φ/30；g[32..33] 地牌上限/14；
        //   g[34]/g[35] 角色护甲/5（含后手开局 +5 补偿，2026-12-23 起）、g[36]/g[37] 角色临时护甲/5
        //   （2026-12-03 复活原黑白死位，现承载卡牌投放的临时护甲）；g[38..45] 原双方英雄技能块
        //   （P1 绝对序 [has,tapped,uses/10,弹药/5]——2026-12-25 角色技能系统删除后**前三维恒 0**，
        //   g[41]/g[45] 角色攻击弹药/5 保留）；
        //   g[46..48] 栈深度/16、栈顶来源/MaxCardsTotal、栈顶 effectIdentity/1024；g[49] 决策上下文。
        // v9 尾加 g[50..57]（对方牌库开局标签快照，DeckTagsOf——随卡组创建保留、整局恒定）。
        // v19 尾加 g[58..69] 剩余可用元素块（2026-11-20 绿套补盲；视角与 g[0]/g[1] 一致 me/opp）：
        //   g[58..61] 己方剩余可用元素 灰/红/蓝/绿（/10；=该色钱包余额+该色未横置地牌张数）
        //   g[62]     己方临时灰钱包（/10；牺牲/蛰伏入账——2026-12-23 D1 起由 Any 彩改读灰；2026-12-25 牺牲技能退役）
        //   g[63]     己方剩余可用总量（/20；GetRemainingElementTotal=四色+灰钱包+未横置地牌）
        //   g[64..67] 对方剩余可用元素（同四色，/10）；g[68] 对方临时灰（/10）；g[69] 对方总量（/20）
        //   ——「还差 2 点就能出 14 费大哥」「对手能不能响应/斩杀」可算；归一化上限参照
        //   充盈差值封顶 6/地牌上限 14 的既有量级。Python N_GLOBAL_FEATURES 同步 70。
        // v20 尾加（2026-11-20 计划 §3.4 召唤落位/团结观测，Python 同步 88；v25 扩 10 格+2）：
        //   g[70..79] 己方 10 单位格（UnitCells 下标序）占用码（0=空/1=己方/2=敌方，/2；无棋盘=0）
        //   g[80..89] 上述 10 格各自的 6 邻**己方生物数** /6（团结口径——只数活生物；
        //             空格邻接不可从卡特征导出，落格/召唤计划行（[17] 格下标）价值直读）
        // v21 尾加（2026-11-24 卡组分布与策略分界；Python 同步 97；v25 整块 +2 迁 g[90..98]）：
        //   g[90..97] 己方牌库开局标签（DeckTagsOf(OriginalDeckOf(me))——与对方 g[50..57] 同函数
        //             同口径、同为整局恒定的入局快照；「我是哪套」显式可见，此前只有对方有）
        //   g[98]    deckTruncated（己方牌库唯一卡种类 >30、牌库块被截断时=1；否则 0——不静默）
        // v21 定稿尾加（2026-11-24 回到一期训练目标 B0.3 拍板：globals 100；v25 +2 迁 g[99..101]）：
        //   g[99..101] 原手牌上限三位（己方上限 / 对方上限 / 己方超限待弃张数）——**v27 起退役恒 0**
        //            （2026-12-25 定稿版彻底取消手牌上限：RuleHooks.GetHandLimit / HandLimitDiscardGate /
        //            逐张弃停靠整链删除；槽位保留免重训）。
        // v26（2026-12-07 判别闸可读特征；Python 同步 115）：给状态不给答案——
        //   g[110] 小精灵手牌张数/4（钳 0..1）
        //   g[111] 沃土手牌张数/4
        //   g[112] 归根手牌张数/4
        //   g[113] M1Done（GreenPlan.M1Completed；本局 M1 已完成=1）
        //   g[114] M2KeyReady（沃土≥1 ∧ 归根≥1 在手；M2 的 key 部分）
        // 只作观测（模型仍自己判「能不能开」）；非绿循环卡组恒 0。
        public const int NGlobal = 115; // v19：58→70；v20：→88；v21：→97；v21 定稿：→100；v24：→108；v25：→110；v26（2026-12-07）：→115（+3 key 计数 + M1Done + M2KeyReady）
        public const int DeckTagStart = 50; // v9 g[50..57] = DeckTagsOf（对方牌库开局标签）
        public const int OwnDeckTagStart = 90; // v21 g[88..95]→v25 g[90..97] = DeckTagsOf（己方牌库开局标签）
        public const int DeckTruncatedSlot = OwnDeckTagStart + 8; // v21 g[96]→v25 g[98]：己方牌库唯一卡超 DeckSlots 种被截断=1
        // v21 定稿（2026-11-24 B0.3）手牌上限三槽——v27 起退役恒 0（见上方尾加注释）
        public const int HandLimitSelfSlot = DeckTruncatedSlot + 1;  // g[99]（v25 +2）
        public const int HandLimitOppSlot = DeckTruncatedSlot + 2;   // g[100]（v25 +2）
        public const int PendingDiscardSlot = DeckTruncatedSlot + 3; // g[101]（v25 +2）
        // v24（2026-12-01 P2）绿计划量八槽——判据全部走 GreenPlan 共享单源（与脚本同判据，
        // 不另写近似；可付总额=ElementPool.GetRemainingElementTotal）；v25 整块 +2 迁 g[102..109]：
        //   g[102..105] 计划相位 one-hot（GreenPlan.PlanPhase，刻度与脚本固定段 ForcePlayCard
        //               turn==1/3/5 激活逐值对齐）：0=T2（tScale1）/1=T4（tScale3）/2=T5-T6（tScale5）/
        //               3=自由段（其余刻度或非循环卡组——非绿恒此位）
        //   g[106] 地差 = (LandTarget 11 − 池地数)/11，钳 0..1（非循环卡组=0）
        //   g[107] 归根缺口 = (6 − GetRemainingElementTotal(me))/6，钳 0..1（非循环卡组=0）
        //   g[108] 阿格洛斯缺口 = (15 − 同上)/15，钳 0..1（非循环卡组=0）
        //   g[109] keep 集大小/5，钳 0..1（GreenPlan.BuildKeepSet；非固定段/非循环卡组=0）
        public const int PlanPhaseStart = PendingDiscardSlot + 1;    // g[102..105]（T2/T4/T5-T6/自由段；v25 +2）
        public const int LandGapSlot = PlanPhaseStart + 4;           // g[106]
        public const int ReturnGapSlot = LandGapSlot + 1;            // g[107]
        public const int PantherGapSlot = ReturnGapSlot + 1;         // g[108]
        public const int KeepSizeSlot = PantherGapSlot + 1;          // g[109]
        // v26（2026-12-07）判别闸可读特征五槽（给状态不给答案；非绿循环卡组恒 0）
        public const int HandSpiritSlot = KeepSizeSlot + 1;          // g[110]
        public const int HandBloomSlot = HandSpiritSlot + 1;         // g[111]
        public const int HandReturnSlot = HandBloomSlot + 1;         // g[112]
        public const int M1DoneSlot = HandReturnSlot + 1;            // g[113]
        public const int M2KeySlot = M1DoneSlot + 1;                 // g[114]
        // 动作特征槽（v8 8→11 维；v13 11→12；v14 12→14；v17 14→17=P1 v0.3 移动/宣言）：
        // [0]valid [1]type [2]sourceIndex [3]targetIndex [4]modeIndex
        // [5]actionCost [6]effectIdentity [7]targetKind + v8 多目标追加：
        // [8]key 烧牌严重度（v24 2026-12-01 P2 改义；旧 target2Index 随 A6 组合行退役恒 -1）：
        //   -1=非逐张铺地行（含 macro/非 PlayLand）/0=烧非 key/1=烧 keep 集 key/2=烧手里最后一张
        //   归根·阿格洛斯——Python 侧 key mask 三段退火按本值分档禁行
        //   [9]target3Index 恒 -1（次目标维废止）[10]nTargets（0..16 钳；P0 2026-11-19 由 0..8 提升为 0..16，prefix-k 行 k=9..16 可分）
        // + v13 参照追加：[11]referenceIndex（Reference 角色选位镜像槽位，-1=无/玩家参照）
        // + v14 目标区域追加：[12]targetZoneRank（-1=无目标；角色0→其他9，ZoneRankOf 单源）
        // [13]targetSideRank（-1=无目标；0=己方/1=对方，枚举者视角）——只编码首目标
        //（多目标经 target2/3 槽位+观测 zoneKind 分辨，与「只编码前 3 目标」同口径）。
        // + v17 P1 v0.3 追加：[14]moveCellX / [15]moveCellZ（Interaction.MoveX/Z，-1=无/非展开行）
        // [16]declaredNameIndex（宣言候选序号 0..15，同效果内可比；-1=非宣言行）。
        // + v18 P2 追加：[17]placementCell（永久物落格=己方 UnitCells 格下标 0..9〔v25〕；-1=非落格行）。
        // + v20（2026-11-20 计划 §3.3/§5）扩义+两维：[17] 兼**召唤计划行=计划首格**（含
        //   Activate/RespondActivate 行——类型闸修复）；+[18]summonPlan（0=默认/1..9=锚点/-1=非召唤）、
        //   +[19]summonUnityHits（该计划落位后团结达标数 0..6/-1——与 [5]actionCost 同层非观测泄露，
        //   2026-11-20 拍板保留）。
        // + v22（2026-11-26 二期 S2a）动作语义补盲三组：[20]pickMode（0=普通行/1=选项提交行〔macro，
        //   选中后 OpenAndAutoComplete 按共享序一次选满提交〕/2=闸内选项步〔诊断〕——多步拾取折叠
        //   为选项行 = 时域/粒度修复：链折叠后跨度 35→22 步、每局步数 40.4→28.4）、
        //   [21..24]=效果前 4 个原子的 AtomTypeIndex/4096（不足补 0；无效果行全 0——[6]effectIdentity
        //   是 1024 池标量，玩家自组卡组时近似随机数，原子类型让「这条行在做什么」对未见卡可读）、
        //   [25]=原子数/16（无效果=0）。
        public const int NAction = 26;

        public float[] Cards = new float[MaxCardsTotal * NCard];
        public float[] Globals = new float[NGlobal];

        private Player _me;
        // v23 动作预测：槽位→卡引用（仅 WriteCard 路径登记；牌库分组/隐藏卡不登记），
        // legal 枚举后由 FillPlayability 回填 [158]/[159]。
        private readonly Card[] _slotCards = new Card[MaxCardsTotal];

        /// <summary>从核心构建快照（me = 当前回合玩家；Main 决策点视角——无棋盘降级入口）。</summary>
        public static TideObservation Build(GameCore core)
            => Build(core, core?.TurnEngine?.TurnPlayer, false);

        /// <summary>从核心构建快照（v3 视角参数化）：seat = 当前决策座次——
        /// Main 决策点 = 回合玩家；响应窗口停靠 = 优先权持有方（可能是非回合玩家）。
        /// 隐藏信息（对方手牌）按该 seat 的对手计算；g[0..35] 语义全部相对 seat。
        /// responseContext：停靠类型（g[49]，0=己方 Main / 1=响应窗口）。
        /// board：棋盘占用层（v3 位置特征；null=单位格降级 -1，地牌格仍可编码——纯几何）。</summary>
        public static TideObservation Build(GameCore core, Player seat, bool responseContext = false,
            BoardState board = null)
        {
            var obs = new TideObservation();
            if (core == null || core.TurnEngine == null || seat == null)
                return obs;
            var opp = seat.Opponent;
            if (opp == null) return obs;
            obs._me = seat;

            obs.WritePlayer(core, seat, 0, concealHand: false, board);
            obs.WritePlayer(core, opp, MaxCardsPerPlayer, concealHand: true, board);
            obs.WriteOwnDeck(core, seat);        // v9：己方牌库块（仅决策座次方）
            obs.WriteDeckTop(core, seat);        // v10：牌库顶虚拟手牌槽（光环命中才编码——防泄露下一抽）
            obs.WriteOppDeckExposed(core, opp);  // v10：对方牌库被展示卡尾块（RevealRules 信息轴）
            // 2026-12-03 场地概念移除：[191]/[192] 保留槽恒空，不再写场地卡。
            obs.WriteGlobals(core, seat, opp, responseContext, board); // v20：格邻接块带板
            return obs;
        }

        /// <summary>某卡在 cards_ 中的槽位下标（controller 相对 me；未编码区/超出区域容量返回 -1）。</summary>
        public static int CardIndex(Player me, Player controller, Zone zone, int indexInZone)
        {
            int off = EncodedSlotOffset(zone, indexInZone);
            if (off < 0) return -1;
            return (ReferenceEquals(controller, me) ? 0 : MaxCardsPerPlayer) + off;
        }

        /// <summary>区内下标 → 每玩家槽位偏移（未编码区/超出编码容量返回 -1）。v27：除外区跨两段
        ///（主段 [70..77] 优先、溢出段 [36..65] 承接——见 <see cref="ExileSlotOffset"/>），其余区单段。</summary>
        private static int EncodedSlotOffset(Zone zone, int indexInZone)
        {
            if (zone == Zone.Exile) return ExileSlotOffset(indexInZone);
            if (!ZoneLayout(zone, out int off, out int cap) || indexInZone < 0 || indexInZone >= cap) return -1;
            return off;
        }

        /// <summary>卡实例 → cards_ 槽位下标：动作行目标/栈顶来源的反查——扫描双方全部已编码区
        ///（v9 起含己方牌库块、v10 起含除外区——v27 除外区跨主段+溢出段；未编码区如对方牌库/衍生物临时区返回 -1）。
        /// v21：牌库块=唯一卡分组槽——同组（特征行全同）任一张都映射到该组槽位（见 TryDeckSlot）。
        /// 仅枚举/观测辅助用，非热路径权威。</summary>
        public static int IndexOfCard(GameCore core, Player me, Card c)
        {
            if (core?.ZoneManager == null || me == null || c == null) return -1;
            int slot = TryZoneSlot(core.ZoneManager, me, c, 0);
            if (slot >= 0) return slot;
            slot = TryDeckSlot(core, me, c); // v9：己方牌库块（v21：组序对齐编码序）
            if (slot >= 0) return slot;
            var opp = me.Opponent;
            return opp != null ? TryZoneSlot(core.ZoneManager, opp, c, MaxCardsPerPlayer) : -1;
        }

        /// <summary>己方牌库块反查（v9 起；v21 改分组语义）：牌库卡在 [DeckBase..] 的槽位 =
        /// 它所在唯一卡组的组序（与 WriteOwnDeck 同享 GroupDeckForEncoding 单源——同组任一张
        /// 映射同一槽；所在组超出 DeckSlots 种被截断或对方牌库卡恒 -1）。
        /// 快速路径：c 不在己方牌库列表即返回（对方卡/其它区卡的反查不必跑整库分组——
        /// IndexOfCard 对每个对方目标都会走到这里，分组要算整库特征行，不能无脑跑）。</summary>
        private static int TryDeckSlot(GameCore core, Player me, Card c)
        {
            var cards = core.ZoneManager.GetCards(me, Zone.Deck);
            if (cards == null) return -1;
            int at = cards.IndexOf(c);
            if (at < 0) return -1;
            GroupDeckForEncoding(core, me, cards, cards[at], out int group);
            return group >= 0 && group < DeckSlots ? DeckBase + group : -1;
        }

        // v27：Zone.Graveyard / Zone.Exile 不在本单段循环内——墓地恒空墓碑不编码；除外区跨两段
        //（主段 [70..77] + 溢出段 [36..65]，原墓地槽改义）由 WriteExile 写入，反查走 ExileSlotOffset。
        private static readonly Zone[] EncodedZones =
            { Zone.Battlefield, Zone.ElementPool, Zone.Hand, Zone.Activation, Zone.FieldZone };

        private static int TryZoneSlot(ZoneManager zm, Player p, Card c, int baseSlot)
        {
            foreach (var zone in EncodedZones)
            {
                var cards = zm.GetCards(p, zone);
                if (cards == null) continue;
                int idx;
                if (zone == Zone.Battlefield)
                {
                    // 2026-12-03 场地概念移除：战场槽序=区列表序（不再剔场地）。
                    idx = -1;
                    int unitIdx = 0;
                    foreach (var card in cards)
                    {
                        if (ReferenceEquals(card, c)) { idx = unitIdx; break; }
                        if (card != null) unitIdx++;
                    }
                }
                else idx = cards.IndexOf(c);
                if (idx >= 0)
                {
                    int off = EncodedSlotOffset(zone, idx);
                    if (off >= 0) return baseSlot + off;
                }
            }
            // v27：除外区跨段反查（主段 [70..77] / 溢出段 [36..65]——同卡只占一槽）
            var exile = zm.GetCards(p, Zone.Exile);
            if (exile != null)
            {
                int ex = exile.IndexOf(c);
                if (ex >= 0)
                {
                    int off = ExileSlotOffset(ex);
                    if (off >= 0) return baseSlot + off;
                }
            }
            return -1;
        }

        /// <summary>区域 → (槽位基址, 容量)（未编码区返回 false）。v6 对齐引擎容量（P11 盘面重塑）；
        /// v25（2026-12-04 战场 9→10·原场地格复用）：战场 10=BattlefieldCapacityPerPlayer（单位区 5+5）、
        /// 元素池 14=地牌槽编码容量护栏（2026-10-15 规则硬顶退役后
        /// 仅编码上限，超出部分照常参与规则只是不可编码）、手牌 12=编码护栏
        ///（2026-12-25 起无手牌上限；第 13+ 张动作仍可执行，只是来源槽不可编码——防串区）、
        /// 墓地 **v27 起不编码**（墓碑恒空；原 [36..65] 槽改义除外区溢出段，见 ExileSlotOffset）、
        /// 发动区 3（恒零）、场地区 1（恒空墓碑）、
        /// 除外 38（v10 入册 8 → v27 跨两段：主段 [70..77] + 溢出段 [36..65]；区内时序 index0=最先放逐）。
        /// 容量变更须先改契约文档再改这里。</summary>
        public static bool ZoneLayout(Zone zone, out int offset, out int cap)
        {
            switch (zone)
            {
                case Zone.Battlefield: offset = 0; cap = 10; return true;  // v25：9→10（原场地格复用）
                case Zone.ElementPool: offset = 10; cap = 14; return true; // v25：9→10
                case Zone.Hand: offset = 24; cap = 12; return true;        // v25：23→24
                case Zone.Graveyard: offset = -1; cap = 0; return false;   // v27：墓地不再编码（[36..65] 改义除外区溢出段）
                case Zone.Activation: offset = 66; cap = 3; return true;   // v25：65→66（S3b 删发动区：槽保留恒零——布局不变免重训）
                case Zone.FieldZone: offset = 69; cap = 1; return true;    // v25：68→69（2026-12-25 起恒空墓碑）
                case Zone.Exile: offset = 70; cap = 8; return true;        // v25：69→70；v27：主段 8 + 溢出段 30（ExileSlotOffset）——本口只报主段
                default: offset = -1; cap = 0; return false;
            }
        }

        // ---- v27 除外区跨段映射（2026-12-25 墓地整链移除：[36..65] 原墓地槽改义除外区溢出段）----
        /// <summary>除外区主段基址/容量（[70..77]，zoneKind=9；index0=最先放逐）。</summary>
        public const int ExileMainOffset = 70;
        public const int ExileMainSlots = 8;
        /// <summary>除外区溢出段基址/容量（[36..65]，zoneKind=3——v27 前为墓地；承接除外区第 9..38 张）。</summary>
        public const int ExileOverflowOffset = 36;
        public const int ExileOverflowSlots = 30;

        /// <summary>除外区区内下标 → 每玩家槽位偏移：0..7→主段 [70..77]，8..37→溢出段 [36..65]，
        /// ≥38 或负数 → -1（截断不编码）。同一张卡只占一槽；写入（WriteExile）与反查
        ///（CardIndex/IndexOfCard）共用本单源。</summary>
        public static int ExileSlotOffset(int indexInZone)
        {
            if (indexInZone < 0) return -1;
            if (indexInZone < ExileMainSlots) return ExileMainOffset + indexInZone;
            int k = indexInZone - ExileMainSlots;
            return k < ExileOverflowSlots ? ExileOverflowOffset + k : -1;
        }

        /// <summary>除外区区内下标 → zoneKind：主段 9 / 溢出段 3（v27 改义，原墓地）。</summary>
        public static int ExileZoneKindOf(int indexInZone) => indexInZone < ExileMainSlots ? 9 : 3;

        // =====================================================

        private void WritePlayer(GameCore core, Player p, int baseSlot, bool concealHand, BoardState board)
        {
            // 布局归属（LandCellOfElement 的 player 下标）：Player1=下半场 0
            int playerIdx = ReferenceEquals(p, core.Player1) ? 0 : 1;

            foreach (var zone in EncodedZones)
            {
                if (!ZoneLayout(zone, out int off, out int cap)) continue;
                bool conceal = concealHand && zone == Zone.Hand;
                WriteZone(core, p, baseSlot + off, zone, cap, conceal, board, playerIdx);
            }
            WriteExile(core, p, baseSlot); // v27：除外区跨主段+溢出段（不在 EncodedZones 单段循环内）
        }

    }

    /// <summary>
    /// 内容身份 → 稳定下标（P-1 2026-11-19 C 方案，原《AI动作空间补全_修改计划》§0.4，已删 2026-12-13）：
    /// index = 1 + SplitMix64(hash) % (N_CARD_POOL - 1)；hash 0 → 0。**纯函数派生**——
    /// 与池/生成顺序/manifest 无关，main/train 跨进程同号；未登记 hash 不再返回 0（直接落稳定桶），
    /// 0 只表示 hash=0（无该成分/token）。派生原语单源在 CardIdentityService（SplitMix64/
    /// Fnv1a64/StableIndex——Python tide_features 同式对拍）。
    /// 键仍是 ulong 内容哈希（CardIdentityService：原子哈希/组合结构哈希/关键词+tag+光环组合哈希，
    /// 2026-11-05 ID 冻结收口后直接锚定冻结 ID）。拆散到原子级：同原子（如 造成伤害4）跨卡共享
    /// 同一行。容量 16384 与 Python N_CARD_POOL 对齐（碰撞 ≈ 1.7 个/239 身份，见 §0.4.5——
    /// 碰撞=共享 embedding 行可接受，报告出 CollisionReport；不做按插入序探测）。
    /// 动作 effectIdentity：FNV1a64(def.Id)+盐 → StableIndex(1024)（与卡身份哈希族隔离）。
    /// 旧「追加式登记簿 + card_identity_manifest.json 持久化」已废弃（2026-11-19）——
    /// manifest 文件仅存档，不参与训练/导出；旧 1024/256 模型作废（当前 LayoutVersion 拒载，
    /// v16 起另按 cardPool/typePool 尺寸校验）。
    /// </summary>
    public static class TideCardIndex
    {
        /// <summary>卡身份池（P-1：1024→16384；Python N_CARD_POOL 同步。embedding 表随池扩 ~16×）。</summary>
        public const int Capacity = 16384;

        /// <summary>动作 effectIdentity 池（P-1 不变；特征 [6] 仍 / 1024）。</summary>
        public const int EffectIdentityPool = 1024;

        /// <summary>已登记身份数——**legacy 恒 0**：稳定派生无登记簿（旧日志口径作废，
        /// 调用方改打 pool sizes；见 NeuralAiDriver/TideHeadlessServer 2026-11-19 日志）。</summary>
        public static int Count => 0;

        /// <summary>绑定清单文件并载入既有分配——**legacy no-op**（P-1 已废弃 manifest 分配；
        /// 旧调用点保留签名编译通过，返回 0=无载入）。文件仅存档不参与训练/导出。</summary>
        public static int ConfigureManifest(string path) => 0;

        /// <summary>登记卡池——**legacy no-op**（P-1：下标纯派生无需登记；身份推导
        /// （CardIdentityService.EnsureIdentity）由装载管线 CardCostService.EnsureCost 承担）。</summary>
        public static int Register(IEnumerable<CardData> pool) => 0;

        /// <summary>内容哈希 → 稳定下标（0 = hash 0/无成分）。</summary>
        public static int IndexOf(ulong hash)
            => CardIdentityService.StableIndex(hash, Capacity);

        /// <summary>哈希 → 下标——legacy 别名（P-1 派生无「登记」语义，恒等于 IndexOf）。</summary>
        public static int IndexOfOrRegister(ulong hash)
            => IndexOf(hash);

        /// <summary>效果定义 → 身份下标（动作特征 [6] / globals g[48] 的 effectIdentity）：
        /// 键 = EffectDefinition.Id（转换自卡表的内容哈希稳定键）的 FNV-1a 64 + 效果空间盐
        /// ——与 CardIdentityService 的卡身份哈希族隔离（64 位空间 + 盐，碰撞概率可忽略；
        /// 即撞也只共用行不崩）。P-1：盐化哈希 → StableIndex(1024) 纯派生，同一效果定义
        /// 跨进程同号（embedding 不稀释）。空 Id（动态授予的效果）= 0。</summary>
        public static int IndexOfEffectDefinition(EffectDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.Id)) return 0;
            ulong h = 0x9E3779B97F4A7C15UL; // 效果定义空间盐（区别于卡身份哈希族）
            foreach (var ch in def.Id)
            {
                h ^= ch;
                h *= 1099511628211UL;
            }
            return CardIdentityService.StableIndex(h, EffectIdentityPool);
        }
    }

    /// <summary>
    /// 信念批次（2026-12-04 隐藏信息闭环）卡名稳定下标：信念头「对手手牌/牌库卡名概率」的输出词表。
    ///
    /// 为什么按卡名而不是卡身份哈希：宣言/强夺/窃取消费的是**卡名**（ProphecyDimension.Name），
    /// 同名不同版（攻/守火灵等）对宣言是同一答案；卡名数远小于身份数，1024 桶足够。
    /// 派生式与 P-1 稳定下标同族（FNV1a64 逐 UTF-16 码元 + SplitMix64），Python
    /// tide_features.name_index 只用于离线把候选名映射回桶（训练标签直接由 C# 下发，
    /// 不需要 Python 复算）。**不是观测/动作特征维，不进布局**。
    /// </summary>
    public static class TideNameIndex
    {
        public const int Capacity = 1024;

        /// <summary>卡名 → 稳定桶 0..Capacity-1（空名=0=无）。</summary>
        public static int Of(string name)
            => CardIdentityService.StableIndex(CardIdentityService.Fnv1a64(name), Capacity);
    }
}
