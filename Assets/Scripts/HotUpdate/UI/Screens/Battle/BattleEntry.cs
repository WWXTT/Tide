using System;
using System.Collections.Generic;
using CardCore;

namespace SynergyUI
{
    /// <summary>对战模式。</summary>
    public enum BattleMode
    {
        /// <summary>本地 vs 极简 AI（GameCore 直连）。</summary>
        LocalAI,
        /// <summary>教学固定局（2026-10-02）：双方卡组顺序=摸牌序列（锁牌库序）、机器人逐回合剧本演出
        /// （ScriptedAi）、响应窗口全让过——渲染/交互与本地 AI 局完全同轨。</summary>
        Tutorial,
        /// <summary>挑战模式（2026-10-06）：玩家自选卡组，电脑按难度 N 获得非对称优势——
        /// 地牌槽曲线上移 N（封顶 10+N；2026-10-15 基值 7→10，旧「7+N 触顶14」废止）、电脑起手 = 起手基值+N（基值现 7：2026-11-15 定案 6→7；InitGame 加成参数）。渲染/交互与本地 AI 局同轨。</summary>
        Challenge,
        /// <summary>网络对局（P2P，2026-10-21 复活）：房主=进程内 NetSessionServer 权威服务器，
        /// 本端（房主/客人同一路径）以 NetGameClient 客户端运行——快照/事件流驱动渲染、intent 上行。
        /// 入口方接线：LobbyScreen 收到 MatchManifest 后把同一条连接经 Client 字段移交战斗屏。</summary>
        Network,
        /// <summary>复盘回放（2026-11-11 演出统一 S2·方案 §2.6）：不建 BattleController/NetGameClient——
        /// BattleFilmStore 剧本整包投 BattlePlayhead（Replay 模式）；交互全关（无出牌/无结束回合）、
        /// 战报面板=时间轴（全量行预铺、点击跳转 SeekTo）、认输键改「退出复盘」。v1 入口=调试
        /// （Tools/验证/战斗回放）；大厅 btn-replay 接线属 S4。</summary>
        Replay,
    }

    /// <summary>
    /// 对战入口参数（UIManager.Show 无参构造——静态传参）。
    /// 2026-10-18 功能拆分随 BattleScreen 出文件；同日网络簇整删（Network 模式值与连接字段退役）；
    /// 2026-10-21 P2P 复活：Network 模式值与 Client/Nickname 连接字段回归（Host/Port 不再需要——
    /// 连接对象自持远端地址，房间建立由 LobbyScreen 负责）。
    /// </summary>
    public static class BattleEntry
    {
        public static BattleMode Mode = BattleMode.LocalAI;

        /// <summary>网络局客户端连接（一次性移交）：LobbyScreen 收到 MatchManifest 时写入，
        /// BattleScreen OnEnter 消费后接管生命周期（NetClientRuntime 同步改绑）——
        /// 同连接防「重连+重新进房」撞座位锁（DeckSubmit 起玩家位锁定）。null=非网络局。</summary>
        public static CardCore.Network.NetGameClient Client;

        /// <summary>本端昵称（网络局房间展示/战报口径；空=战斗屏按座位兜底）。</summary>
        public static string Nickname = "";

        /// <summary>网络局先手掷币演出参数（2026-10-28 开局流程改版·一次性消费，StartNetFan 读取）：
        /// NetCoinToss=true=掷币模式（照常 3D 演出，结果注入）；false=固定先后手（快进直出浮字）。
        /// NetPlayerFirst=服务器权威结果（FirstSeatThisMatch 对本端椅位）。</summary>
        public static bool NetCoinToss = true;
        public static bool NetPlayerFirst;

        /// <summary>网络局卡组已提前提交（S7a 2026-11-10 跳过战斗选卡组）：LobbyScreen 在
        /// DeckSubmit 相位用大厅 SelectedDeck 发完 DeckSubmit 后置 true 再移交——战斗屏
        /// 五段式跳过段四（不建 NetDeckPanel、不等待选卡），掷币照常，manifest 抵达即校验。
        /// 一次性消费（StartNetFan 读取）。本地/AI 路径恒 false 不受影响。</summary>
        public static bool NetDeckSubmitted;

        /// <summary>网络局双方卡组名（S7b 摘要窗 2026-11-10 改版·掷币段独立面板退役）：
        /// LobbyScreen 移交时随带（我方=大厅选中卡组名；对手=RoomState 座位快照 DeckName），
        /// BattleScreen 卡组摘要窗 self/opp-deck-row 行标题消费。
        /// 一次性消费（StartNetFan 读取置空防跨局残留）。</summary>
        public static string NetMyDeckName;
        public static string NetOpponentDeckName;

        /// <summary>观战移交（二期 C·2026-11-11）：观战者对局开始（Playing 相位）时 LobbyScreen 移交
        /// 战场——跳过五段式（无掷币/选卡组）、不录制剧本（帧生产者 record=false）、交互被
        /// MyTurn=false 天然关闭。一次性消费（StartNetFan 读取置 false 防跨局残留）。</summary>
        public static bool NetSpectator;

        /// <summary>教学局关卡 id（TutorialLibrary 条目；缺省 "basics" 基础教学）。
        /// 入口方接线：BattleEntry.Mode = BattleMode.Tutorial 后 Show&lt;BattleScreen&gt;。</summary>
        public static string TutorialId = "basics";

        /// <summary>跳过教学第一大段（2026-10-16 教学一两段式）：true=basics 等支持跳过的条目
        /// 改走 skipScenario 直入+guideSkip 引导链（第一大段介绍不播）。一次性消费防跨局残留。
        /// 注入方=MainMenuScreen（重进未完课且 introDone 时的选择弹窗）。</summary>
        public static bool SkipIntro;

        /// <summary>测试镜像局卡组（TestStartFlow 专用；2026-10-19 结业镜像局退役）：非空=双方
        /// 同用这份卡组开局（AI 操纵其镜像）。一次性消费防跨局残留（StartLocalFan 开局即置空）。</summary>
        public static List<CardData> MirrorDeck;

        /// <summary>测试镜像局技能标记卡 ID：与 MirrorDeck 成对一次性消费——双方同用（镜像口径）；
        /// null=镜像局无技能。</summary>
        public static string MirrorSkillCardId;
        /// <summary>测试镜像局技能预选效果序号（与 MirrorSkillCardId 成对一次性消费；0=首条）。</summary>
        public static int MirrorSkillEffectIndex;

        /// <summary>测试开局预设（2026-10-16）：非空=镜像局改走教学注入管线（InitGame 跳起手 +
        /// TutorialScenarioSeeder 静默铺场 + StartGame 起跳回合，StartNewGame scenario 分支）。
        /// 一次性消费防跨局残留（StartLocalFan 开局即置空）。注入方=TestStartFlow。</summary>
        public static TutorialScenario Scenario;

        /// <summary>挑战模式难度（2026-10-06，1..9 单值联动）：电脑地牌槽曲线上移 N（封顶 10+N；2026-10-15 基值 7→10）、电脑起手 = 起手基值+N（基值现 7：2026-11-15 定案 6→7）。
        /// 与 TutorialId 同口径：注入方设值后保持到终局（ReportBattleResult 读取落档），
        /// 每次进挑战模式都会重设，无跨局残留问题。</summary>
        public static int ChallengeDifficulty = 1;

        /// <summary>挑战模式玩家卡组（2026-10-06）：null=随机卡组（RandomDeckFrom 兜底）。
        /// 一次性消费防跨局残留（StartLocalFan 开局即置空）。</summary>
        public static List<CardData> ChallengeDeck;

        /// <summary>挑战模式玩家技能标记卡 ID（2026-10-07 卡牌化）：与 ChallengeDeck 成对
        /// 一次性消费；null=无技能。AI 侧随机卡组在 StartLocalFan 自动挑合格结界。</summary>
        public static string ChallengeSkillCardId;
        /// <summary>挑战模式玩家技能预选效果序号（与 ChallengeSkillCardId 成对一次性消费）。</summary>
        public static int ChallengeSkillEffectIndex;

        /// <summary>挑战模式玩家卡组的衍生物槽绑定（P9b 2026-10-29）：与 ChallengeDeck 成对
        /// 一次性消费（StartLocalFan 开局即置空）；null/空=无绑定（固定绑定走原子 str）。</summary>
        public static List<DeckTokenBinding> ChallengeTokenBindings;

        // 对局准备流程五字段（MatchDeck/MatchSkillCardId/AiDeck/AiSkillCardId/FirstPlayerIsPlayer）
        // 已随 2026-10-19 掷币演出挪战场整删：掷币+选卡组改在战场五段式开局内发生（BattleOpeningDirector），
        // 结果经 EngageStagedBattle 直喂 EngageLocalBattle 参数——不再经静态入口传递。

        /// <summary>战场五段式开局（2026-10-19 掷币演出挪战场定案）：true=掷硬币+选卡组在战场 3D 内
        /// 发生（1 地块就位→2 角色就位→3 硬币先后手→4 战场选卡组→5 开始回合一），卡组/硬币结果由
        /// BattleOpeningDirector 段五喂给 EngageLocalBattle；false=立即启动（教学一二/挑战/测试镜像路径）。
        /// 持久旗标（非一次性·ChallengeDifficulty 同口径）：每个对局入口显式置位——普通对战与教学三
        /// （graduation）=true，教学一二/挑战/测试入口=false，防跨局残留串模式；教学三败局重挑 Replace
        /// 重入沿用现值（重掷硬币+重选卡组=换卡组新局的教学语义保持）。</summary>
        public static bool StagedOpening;

        // ===== 木桩测试（2026-10-22；2026-10-23 面板预制体化+选卡组弹窗）：进入战场先不开始——
        // 两步弹窗（2026-11-20 改序：先定卡组与对手，再定先后手）——①选卡组弹窗（dummy-deck.prefab：
        // 双方卡组+对手难度）→②选项面板（dummy-options.prefab：先后手/洗牌/元素池/种子），两步确认
        // 后才走五段式开场（导演段四跳过——卡组已定，掷币落定直接开战）；对手难度三档
        //（2026-10-24：0=木桩 ScriptedAi 全让过+被动响应 / 1=脚本 预组主题策略打法，行为归驱动
        // 自身 / 2=AI 正式对手），双方卡组在开局前第一步选定（木桩/脚本侧限三套主题预组）。持久旗标
        // 同 StagedOpening 口径：每个对局入口显式置位防串模式；难度与三选项由 BattleScreen
        //（StartDummyOpeningAsync 两步弹窗）写入、EngageLocalBattle 木桩分支消费。=====

        /// <summary>木桩测试局总开关：true=本地木桩测试（LocalAI+StagedOpening 由入口一并置位）。
        /// BattleScreen.StartLocalFan staged 分支据此先弹选项面板再开场；EngageLocalBattle 据此
        /// 走木桩分支（难度三档见 DummyDifficulty）。</summary>
        public static bool DummyTest;

        /// <summary>木桩局先后手：null=掷硬币决定（段三照常）；true/false=固定我方先/后手
        /// （BattleOpeningDirector 跳过掷币段——面板「固定先后」选项）。</summary>
        public static bool? DummyPlayerFirst;

        /// <summary>木桩局卡组洗牌：true=开局洗牌（常规）；false=锁牌库序（卡组文件序抽牌，可复现）。
        /// 充满元素池路径由 DummyTestFlow 注入前自洗（场景管线恒锁序），两侧独立同开关。</summary>
        public static bool DummyShuffle = true;

        /// <summary>木桩局元素池充满（2026-11-15 改版；2026-12-23 D1 缩三色）：true=双方各 30 锁色地牌（红蓝绿各 10——
        /// 灰不可锁地，黑白临时元素预置已退役——SeedBank 全零）+起跳回合 10（TestStartFlow 预设按所选卡组版）；
        /// false=常规开局。</summary>
        public static bool DummyFullPool;

        /// <summary>木桩局对手难度（2026-11-15 用户定案）：0=木桩（PassiveDummyAi 纯空过——
        /// 不动作/不产色/自动拒绝连锁/引擎自动弃牌）、1=脚本（预组主题策略：MakePacedAi+AutoMatch
        /// 按对方预组 Theme 映射红快攻/蓝控制/绿慢速）、2=AI（训练后 NeuralAiDriver——tide_policy.onnx，
        /// 模型缺失响亮回落 SimpleAI；2026-12-10 起外面包 RouteProxyAiDriver：AI 卡组为绿循环卡组时
        /// 先由脚本代打 M1→M3 到阿格洛斯落地再交模型，判据 GreenPlan.RouteProxyDrives）。
        /// 仅木桩分支消费（2026-11-20 改序：StartDummyOpeningAsync
        /// 选卡组弹窗确认时写入、EngageLocalBattle 木桩分支消费——旧「段四弹窗写入」口径退役），
        /// 其他模式不读无需入口清。</summary>
        public static int DummyDifficulty;

        /// <summary>木桩局随机种子钉子（2026-11-11 日志复现链）：DummyOptionsPanel「input-seed」
        /// 确认值（0=每局新抽——BattleController.StartNewGame 统一抽定）。一次性消费
        ///（EngageLocalBattle 木桩分支读取后置零）。</summary>
        public static int DummySeed;

        /// <summary>复盘剧本 id（2026-11-11 演出统一 S2）：Replay 模式一次性消费——StartReplayFan
        /// 读 BattleFilmStore.Load 后即置空（防跨局残留）。空/缺本=复盘入口退回（toast+Back）。</summary>
        public static string ReplayFilmId;
    }
}
