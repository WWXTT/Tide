using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Cysharp.Threading.Tasks;

namespace SynergyUI
{
    /// <summary>
    /// 对战编排器（本地模式数据源）：负责组卡 / 初始化 GameCore、棋盘接线，以及驱动 AI 回合。
    /// 2026-09-16 战斗接入栈机器：攻击=速度0栈对象逐攻击开窗（引擎内闭环），
    /// 旧"UI 层补齐战斗结算链"（BeginCombat/ResolveCombat）退役；
    /// 响应窗口（发动弹窗）经 GameActions.SettleResponseWindowAsync 驱动，人类弹窗在 BattleScreen 注册。
    /// 2026-09-24 阶段四重做：开局改随机卡组（卡组选定属匹配阶段职责，测试期用
    /// StreamingAssets 卡池随机 30 张不重复；保留注入参数供匹配界面传入）；
    /// 暴露 Board 只读口供 HUD 渲染格位与箭头。
    /// </summary>
    public sealed class BattleController
    {
        private IAiTurnDriver _ai = new SimpleAI(); // 缺省动作耗尽启发；教学局注入 ScriptedAi（剧本驱动）

        // 教学固定局（2026-10-02）：机器人响应窗口全让过的静态接线前值（Shutdown 恢复防泄漏）
        private bool _passiveResponderOn;
        private Func<GameCore, Player, List<ResponseOption>, ResponseOption> _prevAiResponder;

        // 棋盘占用层（派生，单向读核心区域）：为碾压关键词提供邻接解析 + HUD 格位
        private GameBoard.BoardState _board;

        public GameCore Core => GameCore.Instance;
        public Player P1 => Core?.Player1;
        public Player P2 => Core?.Player2;
        public Player TurnPlayer => Core?.TurnEngine?.TurnPlayer;
        public bool IsPlayerTurn => TurnPlayer != null && TurnPlayer == P1;
        public GameBoard.BoardState Board => _board;

        /// <summary>测试期随机卡组张数（2026-10-11 卡组定案：30-60 张、可重复——随机局仍取
        /// 不重复 30 张=新规下的合法卡组；卡池不足 30 时自然少于 30，现状口径不变）。</summary>
        public const int RandomDeckSize = 30;

        /// <summary>
        /// 组双方卡组并初始化对局。myDeck/aiDeck 缺省时从本地卡池随机抽取
        /// （随机局仍不重复、每卡 1 张——新规下的合法卡组）；P2 由极简 AI 操作。
        /// 教学局参数（2026-10-02）：aiDriver 注入 ScriptedAi（剧本驱动）；lockDeckOrder 锁牌库顺序
        /// （卡组列表序=摸牌序列，起手=前 OpeningHandSize 张〔现 7：2026-11-15 定案 6→7〕）；rngSeed 钉效果随机——三者合成完全确定的教学局。
        /// 预设场面（2026-10-06 教学直入）：scenario 非 null=双方卡组（并集）先全部入牌库、跳起手抽取、
        /// 不自动开局，TutorialScenarioSeeder 静默注入场面后再 StartGame——玩家直接站在起跳回合主阶段。
        /// 挑战模式（2026-10-06）：aiLandCapBonus/aiExtraOpeningDraws 直通 InitGame（P2 曲线上移+起手加抽）。
        /// 对局准备流程（2026-10-17）：playerFirst=硬币先手（null=现状 P1 先）；secondTempArmorBonus&gt;0=
        /// StartGame 后给后手角色加临时护甲指示物（2026-12-03 改版：原 5 层永久护甲→10 层临时护甲，
        /// 对手回合结束自动整清〔2026-12-04 起，原为后手自己回合结束〕；InitGame 开头 Reset 清角色指示物——注入必须在 StartGame 后）。
        /// myTokenBindings/aiTokenBindings（P9b 2026-10-29）：卡组期衍生物槽绑定随装载盖到
        /// 双方卡实例（教程/镜像/随机预组无绑定=固定绑定走原子 str）。
        /// deferScenarioStart（2026-12-01 教学一掷币前无回合定案）：true=scenario 注入完成后**不起跳**——
        /// 引擎停在 NotStarted（TurnPlayer/TurnNumber 空、GameStartEvent 未发），场面/棋盘/订阅照常就绪，
        /// 调用方在演出收口后经 BeginDeferredScenarioStart() 补跳（StartGame+临时护甲+Resync 尾段原样执行）。
        /// 契约：仅限起跳回合为人类（scenario.firstPlayer=P1）的教学演出局——NotStarted 态无 AI kickoff
        /// （TurnPlayer=null 时 BattleScreen 的先手驱动不触发），P2 起跳的延迟局无人驱动会冻结。
        /// </summary>
        public void StartNewGame(List<CardData> myDeck = null, List<CardData> aiDeck = null,
            IAiTurnDriver aiDriver = null, bool lockDeckOrder = false, int? rngSeed = null,
            TutorialScenario scenario = null, int aiLandCapBonus = 0, int aiExtraOpeningDraws = 0,
            string mySkillCardId = null, string aiSkillCardId = null,
            bool? playerFirst = null, int secondTempArmorBonus = 0,
            List<DeckTokenBinding> myTokenBindings = null, List<DeckTokenBinding> aiTokenBindings = null,
            bool deferScenarioStart = false,
            int mySkillEffectIndex = 0, int aiSkillEffectIndex = 0)
        {
            var catalog = CardCatalog.LoadAll();
            // 变形目标形态解析器：组合根注入（CardCore 不依赖 UI 层）
            CardCore.Attribute.Handlers.SummonTokenHandler.ResolveTemplate = CardCatalog.GetById;

            // 延迟起跳挂账清零（2026-12-01）：新局重置——上一局悬空未消费的补跳账不得泄入本局
            //（延迟局中途退屏再进普通局/非延迟教学局，残账若不清会被误补跳）。
            _pendingScenarioStart = null;
            _pendingSecondTempArmor = 0;

            // 对局种子钉子（2026-11-11 日志复现链）：未显式钉（null）→ 本局新抽并沿用——随机分布
            // 与旧「不钉用环境流」等价，但本地全路径统一进 GameRng 检查点（日志种子行可展示/可复制）。
            var seed = rngSeed ?? System.Guid.NewGuid().GetHashCode();

            bool myRandom = myDeck == null, aiRandom = aiDeck == null;
            if (myDeck == null) myDeck = RandomDeckFrom(catalog);
            if (aiDeck == null) aiDeck = RandomDeckFrom(catalog);
            if (aiDriver != null) _ai = aiDriver;

            // 英雄技能标记（2026-10-07 卡牌化）：显式卡组未带标记=无技能；
            // 随机兜底卡组自动挑一张合格结界（与挑战 AI/RL 环境同口径）
            string mySkill = mySkillCardId;
            string aiSkill = aiSkillCardId;
            int mySkillEffect = mySkillEffectIndex;
            int aiSkillEffect = aiSkillEffectIndex;
            if (mySkill == null && myRandom)
                mySkill = HeroSkillSystem.AutoPickSkillCard(myDeck, out mySkillEffect);
            if (aiSkill == null && aiRandom)
                aiSkill = HeroSkillSystem.AutoPickSkillCard(aiDeck, out aiSkillEffect);

            if (scenario != null)
            {
                GameCore.Instance.InitGame(myDeck, aiDeck, rngSeed: seed, lockDeckOrder: true,
                    skipOpeningDraw: true, deferStart: true,
                    skillCardId1: mySkill, skillCardId2: aiSkill,
                    skillEffectIndex1: mySkillEffect, skillEffectIndex2: aiSkillEffect,
                    tokenBindings1: myTokenBindings, tokenBindings2: aiTokenBindings,
                    ai2: true);
                // 标记 P2 为 AI：目标选择器对 AI 跳过弹窗、即时自动选择。
                if (GameCore.Instance.Player2 != null)
                    GameCore.Instance.Player2.IsAI = true;
                WireAiResponseStrategy();
                AttachBoard(); // 棋盘先于注入：单位显式落位（PinCard 钉子）需要 BoardState 在场
                // deferTurnLedger=deferScenarioStart（2026-12-01 同批）：延迟期不预置回合台账——
                // 地牌上限等回合派生量随「投完硬币后起跳」才出现（延迟期上限=0），起跳时自然抬 1。
                TutorialScenarioSeeder.Apply(GameCore.Instance, scenario, _board, deferScenarioStart);
                if (deferScenarioStart)
                {
                    // 延迟起跳（2026-12-01 教学一掷币前无回合）：尾段（StartGame+临时护甲+Resync）挂账，
                    // 教学导演演出收口后经 BeginDeferredScenarioStart 补跳——期间引擎 NotStarted。
                    _pendingScenarioStart = scenario;
                    _pendingSecondTempArmor = secondTempArmorBonus;
                    return;
                }
                FinishScenarioStart(scenario, secondTempArmorBonus);
                return;
            }

            // 硬币先手（对局准备流程）：穿进 InitGame 的自动 StartGame（Player2 先手=AI 起跳）
            var first = playerFirst == false ? GameCore.Instance.Player2 : null;
            GameCore.Instance.InitGame(myDeck, aiDeck, rngSeed: seed, lockDeckOrder: lockDeckOrder,
                p2LandCapBonus: aiLandCapBonus, p2ExtraOpeningDraws: aiExtraOpeningDraws,
                skillCardId1: mySkill, skillCardId2: aiSkill, startingPlayer: first,
                skillEffectIndex1: mySkillEffect, skillEffectIndex2: aiSkillEffect,
                tokenBindings1: myTokenBindings, tokenBindings2: aiTokenBindings,
                ai2: true);
            // 标记 P2 为 AI：目标选择器对 AI 跳过弹窗、即时自动选择。
            if (GameCore.Instance.Player2 != null)
                GameCore.Instance.Player2.IsAI = true;
            WireAiResponseStrategy();
            // 后手角色临时护甲补偿（2026-12-03 改版：原 +N 永久护甲→+N 临时护甲，对手回合结束自动整清〔2026-12-04 起〕；
            // StartGame 已随 InitGame 跑完——Reset 清指示物的窗口已过）
            if (secondTempArmorBonus > 0)
            {
                var core = GameCore.Instance;
                var second = first == core.Player2 ? core.Player1 : core.Player2;
                second.AddCounters(CardCore.Attribute.KeywordRules.TempArmorCounter, secondTempArmorBonus, second);
                TideLog.Info($"[Battle] 后手 {second.Name} 开局临时护甲 +{secondTempArmorBonus}（硬币补偿，对手回合结束移除）");
            }
            AttachBoard();
        }

        // 延迟起跳挂账（2026-12-01 教学一掷币前无回合）：deferScenarioStart 局的尾段参数——
        // BeginDeferredScenarioStart 消费即清空（幂等：段 0 重置路径复用 Core 时二次调用空转）。
        private TutorialScenario _pendingScenarioStart;
        private int _pendingSecondTempArmor;

        /// <summary>scenario 局起跳尾段（2026-12-01 自 StartNewGame 抽出，行为零变）：
        /// StartGame（TurnEngine 已预置起跳回合 → StartNewTurn 落到 startTurn/Main）
        /// + 后手临时护甲补偿（须在 StartGame 后——Reset 清指示物窗口已过）+ 首铺 Resync 兜底。
        /// deferScenarioStart=true 时延迟到 BeginDeferredScenarioStart 才执行。</summary>
        private void FinishScenarioStart(TutorialScenario scenario, int secondTempArmorBonus)
        {
            GameCore.Instance.StartGame();
            // 后手临时护甲补偿（2026-11-23 验收修复：场景路径此前整链漏发——置于 StartGame 后同普通局
            // 口径=Reset 清指示物窗口已过；2026-12-03 改版：5 层永久护甲→10 层临时护甲）
            if (secondTempArmorBonus > 0)
            {
                var second = scenario.firstPlayer == "P1" ? GameCore.Instance.Player2 : GameCore.Instance.Player1;
                second?.AddCounters(CardCore.Attribute.KeywordRules.TempArmorCounter, secondTempArmorBonus, second);
                TideLog.Info($"[Battle] 后手 {second?.Name} 开局临时护甲 +{secondTempArmorBonus}（硬币补偿·教学场景路径，对手回合结束移除）");
            }
            _board?.Resync(); // 首铺落位兜底（2026-10-19 实测根因）：SeedSide 未钉格/越区单位按序填空
                              // ——重置与换场路径均显式 Resync（生物正常出场），本路径漏调致教学直入局
                              // 单位恒 X=-1 不渲染（对账 敌3 新建0）；无待落位单位时零成本。
        }

        /// <summary>补跳延迟起跳的教学局（2026-12-01 教学一掷币前无回合定案）：消费 StartNewGame
        /// 挂账的尾段（StartGame+临时护甲+Resync）+ 回合台账对齐（延迟期 SeedSide 未预置——地牌上限等
        /// 回合派生量随起跳才出现；起跳的跳过闸拦掉 RunStandbyAutomation、ElementPool.OnTurnStart
        /// 不跑，须在此显式对齐〔SeedTurnLedger 单源、max 语义幂等〕）。幂等——挂账为空=已起跳/
        /// 未延迟，直接空转（段 0 重置复用 Core 的路径安全）。返回 true=本次执行了起跳。
        /// 2026-12-14 起不再压「教学·准备阶段」询问窗（standbyInquiry 参数与压窗链整链退役）——
        /// 本口只负责起跳；准备阶段是否挂起由调用方（教学 holdStandby）经 TurnEngine.HoldStandbyAdvance
        /// 控制，默认起跳后按 SkipNextTurnFor 直接推进到主阶段。</summary>
        public bool BeginDeferredScenarioStart()
        {
            if (_pendingScenarioStart == null) return false;
            var scenario = _pendingScenarioStart;
            int armor = _pendingSecondTempArmor;
            _pendingScenarioStart = null;
            _pendingSecondTempArmor = 0;
            FinishScenarioStart(scenario, armor);
            TutorialScenarioSeeder.SeedTurnLedger(GameCore.Instance, scenario.startTurn);
            return true;
        }

        /// <summary>随机卡组：卡池洗牌取前 N 张不重复（Guid 序——非对拍用途，无需钉种子）。
        /// 教学专用卡与衍生物模板卡不进普通随机局/联机测试局（CardCatalog.IsTeachingCard/IsTokenCard
        /// 统一口径，2026-10-06 隔离；2026-10-14 补token过滤——IsTokenCard 文档口径本就含随机组卡，
        /// 此前漏滤致 4 张衍生物模板混入随机卡组）——教学局按 id 组卡（TutorialLibrary.BuildDeck），不经本过滤。
        /// 构筑限量键（唯一门仍每卡组 1 张；同名光环 2026-12-03 起改为警告制，随机组卡仍按
        /// SlotCapacity=1 避重——不是玩家侧硬禁忌）——随机组卡同口径（DeckUniqueSlots/SlotCapacity 单源）。
        /// 专一门卡**整族排除**（2026-11-30 用户定案）：专一=围绕构筑的纯度机制（卡组只能由一种卡带专一、
        /// 且不含其他分支效果——2026-12-13 起不纯的卡组专一无效），随机单遍填充保纯逻辑绕且收益低
        ///——留给玩家自组。</summary>
        public static List<CardData> RandomDeckFrom(List<CardData> catalog)
        {
            var keyCounts = new Dictionary<string, int>();
            var deck = new List<CardData>(RandomDeckSize);
            foreach (var c in catalog.Where(c => !CardCatalog.IsTeachingCard(c) && !CardCatalog.IsTokenCard(c)
                                                 && !CardCatalog.IsTrainingCard(c) // 训练池（2026-11-03 分家）：不进随机局
                                                 && ComposerCatalog.CountDevotionGateBranches(c) == 0) // 专一卡不进随机局（2026-11-30）
                       .OrderBy(_ => Guid.NewGuid()))
            {
                var slots = ComposerCatalog.DeckUniqueSlots(c);
                // 容量按「添加后」规模投影（与构筑添加口同口径）：单遍填充即可保证
                // 任意前缀满足 持有数 ≤ 规模÷10，终态自然合法
                bool over = false;
                foreach (var u in slots)
                {
                    keyCounts.TryGetValue(u.Key, out var n);
                    if (n + 1 > ComposerCatalog.SlotCapacity(u.Key, deck.Count + 1)) { over = true; break; }
                }
                if (over) continue;
                foreach (var u in slots)
                    keyCounts[u.Key] = keyCounts.TryGetValue(u.Key, out var n) ? n + 1 : 1;
                deck.Add(c);
                if (deck.Count == RandomDeckSize) break;
            }
            return deck;
        }

        /// <summary>随机卡组（2026-10-22 三套预组时代）：三套主题卡组整体迁教学后，玩家卡池
        /// （LoadPlayPool）为空——RandomDeckFrom 会组出 0 张。优先从只读预组随机抽一套整组
        ///（含卡组自带的技能标记，30 张恒可用）；预组缺失才回落旧「全池随机」。消费方：挑战电脑
        /// 兜底、木桩双方随机、创作课镜像兜底。</summary>
        public static List<CardData> RandomDeck()
        {
            string _;
            return RandomDeck(out _);
        }

        /// <summary>同上并回传预组自带英雄技能（预组缺失回落随机时为 null）。
        /// P9b：预组经 DeckTokenSupport.BuildCardList 组卡——衍生物区模板随组入局落额外区
        /// （预组为固定绑定，无绑定条目）。</summary>
        public static List<CardData> RandomDeck(out string skillCardId)
        {
            return RandomDeck(out skillCardId, out _);
        }

        /// <summary>同上并同时回传预组技能预选效果序号（随机预组/随机兜底同口径）。</summary>
        public static List<CardData> RandomDeck(out string skillCardId, out int skillEffectIndex)
        {
            skillCardId = null;
            skillEffectIndex = 0;
            var presets = DeckCatalog.LoadPresets();
            if (presets.Count > 0)
            {
                int idx = (int)((uint)Guid.NewGuid().GetHashCode() % (uint)presets.Count);
                var preset = presets[idx];
                var deck = DeckTokenSupport.BuildCardList(preset);
                if (deck.Count > 0)
                {
                    skillCardId = preset.skillCardId;
                    skillEffectIndex = preset.skillEffectIndex;
                    return deck;
                }
            }
            return RandomDeckFrom(CardCatalog.LoadAll());
        }

        /// <summary>棋盘占用层接线：注入碾压 AdjacentResolver/RoleAdjacentResolver + 连接光环 LinkAuraSystem（核心不绑棋盘，由宿主组装）。</summary>
        private void AttachBoard()
        {
            DetachBoard();
            var core = GameCore.Instance;
            if (core?.Player1 == null || core.Player2 == null) return;
            _board = new GameBoard.BoardState(core, core.Player1, core.Player2,
                GameBoard.HalfFieldData.Flat(), GameBoard.HalfFieldData.Flat());
            _board.EnableAutoResync();
            CombatSystem.AdjacentResolver = _board.FlankNeighbors; // 碾压=左右同排生物（2026-10-04 语义修订）
            CombatSystem.RoleAdjacentResolver = _board.FlankNeighborsOfRole; // 碾压攻角色=角色格左右邻格（2026-10-16 改版）
            BranchEngines.UnityAdjacentCountOf = _board.AdjacentOccupantCount; // 团结=六邻单位数（2026-10-20 效果序位换轴）
            GameBoard.LinkAuraSystem.Attach(_board); // 连接光环（三轨制）：箭头指向格占据者享受 linkAuras
            GameBoard.MoveUnitRules.Attach(_board); // 移动原子（2026-10-31 场面轴3c）：合法性/落位单源——未装配局移动恒空转
        }

        /// <summary>
        /// 棋盘接线归零（退出对局时调用，对齐 NetRoom.TeardownMatch 惯例）：
        /// 静态扩展点不清理会指向已过期的占用层——同进程后续开验证器/headless 局时
        /// 碾压/光环会按旧棋盘结算（BattlefieldVerifier S5 生命周期断言锁定此口径）。
        /// </summary>
        public void Shutdown()
        {
            DetachBoard();
            // AI 响应策略解绑（2026-11-02 响应窗任务A）：Player 每局新建，清空防跨局累积
            CardCore.AI.AiStrategyRegistry.Clear();
            // S2（2026-11-27 逐步驱动共享）：神经座内联响应接线（NeuralAI 注册的 AiAsyncResponder）
            // 随战斗结束还原——全局静态不清理会串入后续脚本局
            ResponseWindowService.AiAsyncResponder = null;
            // 教学态静态接线还原（AiResponder 是全局委托——不还原会泄漏到后续普通局：机器人永不让守卫）
            if (_passiveResponderOn)
            {
                _passiveResponderOn = false;
                ResponseWindowService.AiResponder = _prevAiResponder;
                _prevAiResponder = null;
            }
        }

        /// <summary>外部棋盘接管口（2026-11-12 AI 复盘录制）：AiDuelRunner 自建棋盘后经此把
        /// BoardState 挂到本控制器——BattleProjector.CaptureSnapshot 读 ctrl.Board 取单位/地牌格位，
        /// 不接棋盘时格位恒 X/Z=-1（回放棋盘空一片）。只赋 _board：不建层、不接静态解析器
        ///（那些建层方 AttachBoard 已做）；棋盘生命周期仍归建层方（录制器不调本口时行为零变化）。</summary>
        public void BindBoard(GameBoard.BoardState board) => _board = board;

        /// <summary>
        /// AI 响应策略装配（2026-11-02 响应窗任务A）：AiResponder 装配为按玩家查表
        /// （AiStrategyRegistry.PickFor → strategy.PickResponse；查不到/不作主=null → GameActions
        /// 调用侧回落内置守卫启发 DefaultAiRespond）；P2 驱动为 SimpleAI 时把注入策略
        /// （BattleScreen.MakePacedAi 等开局装配口的策略）按玩家登记。P2 驱动为全代打复合驱动器
        /// RouteProxyAiDriver 时走它的开局登记口（2026-12-10：循环卡组才登记脚本策略，交棒给模型时
        /// 由驱动器自己解绑——与脚本代打期间/交棒后两种座的口径各自一致）。
        /// 教学局装配的被动/剧本响应器在调用顺序上后装（StartNewGame 之后），会整体覆盖本口——教学行为不受影响；
        /// 解绑归 Shutdown（AiStrategyRegistry.Clear）。
        /// </summary>
        private void WireAiResponseStrategy()
        {
            ResponseWindowService.AiResponder = CardCore.AI.AiStrategyRegistry.PickFor;
            if (_ai is SimpleAI simple) // SimpleAI=SynergyUI 命名空间（本类同域）
                CardCore.AI.AiStrategyRegistry.Bind(GameCore.Instance.Player2, simple.Strategy);
            else if (_ai is RouteProxyAiDriver proxy) // 2026-12-10 M1–M3 全代打复合驱动器
                proxy.BeginGame(GameCore.Instance, GameCore.Instance.Player2);
        }

        /// <summary>教学局开关：机器人响应窗口全让过（永不反制/拦截玩家操作——教学必需）。
        /// AiResponder 返回 null 会回落内置守卫启发，故走 PassOption 哨兵；Shutdown 恢复前值。</summary>
        public void EnablePassiveAiResponder()
        {
            if (_passiveResponderOn) return;
            _passiveResponderOn = true;
            _prevAiResponder = ResponseWindowService.AiResponder;
            ResponseWindowService.AiResponder = (core, holder, options) => ResponseWindowService.PassOption;
        }

        private void DetachBoard()
        {
            _board?.Dispose();
            _board = null;
            CombatSystem.AdjacentResolver = null;
            CombatSystem.RoleAdjacentResolver = null;
            BranchEngines.UnityAdjacentCountOf = null; // 团结邻接注入随棋盘归零（静态委托防跨局指向过期占用层）
            GameBoard.LinkAuraSystem.Detach();
            GameBoard.MoveUnitRules.Detach();
        }

        // ======================================== 攻击与响应窗口（2026-09-16 逐攻击开窗） ========================================

        /// <summary>玩家声明一次攻击（速度0上栈开响应窗口）——窗口/结算由调用方接 SettleResponseWindowAsync。</summary>
        public bool DeclareAttack(Player attacker, Entity attackerUnit, Entity target)
            => DeclareAttack(attacker, attackerUnit, target, out _);

        /// <summary>带原因版（2026-11-03 失败提示细化）：失败时 UI 直显引擎拒绝文案。</summary>
        public bool DeclareAttack(Player attacker, Entity attackerUnit, Entity target, out string reason)
        {
            return GameActions.DeclareAttack(Core, attacker, attackerUnit, target, out reason);
        }

        /// <summary>响应窗口泵（人类候选→弹窗由 HumanResponder 承担；AI→守卫启发；无候选→自动双 Pass）。</summary>
        public UniTask SettleResponseWindow()
            => GameActions.SettleResponseWindowAsync(Core);

        // ======================================== AI 回合 ========================================

        /// <summary>把 P2 的整个回合交给极简脚本 AI 执行（异步：战斗窗口处可暂停等人类响应弹窗）。</summary>
        public async UniTask RunAiTurnAsync()
        {
            await _ai.TakeTurnAsync(this);
        }
    }
}
