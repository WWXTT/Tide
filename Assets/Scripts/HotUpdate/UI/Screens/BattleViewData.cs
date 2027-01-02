using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Network;
using CardCore.Serialization;
using GameBoard;

namespace SynergyUI
{
    // ============================================================
    // 对战视图模型（2026-09-24 阶段四重做）：
    // 界面渲染的唯一输入——本地（GameCore 直连）与网络（MsgGameStateSync 快照）
    // 两种数据源各自构建本模型，渲染层不接触引擎对象与网络 DTO。
    // 运行态统一走 SerializableRuntimeCardState 口径（本地 FromCard 导出），
    // 静态信息（名/费用/箭头）按 CardId 查本地卡表——不依赖 Cards.json 静态关键词字段，
    // 另一会话的关键词迁移（keywords→effectIds）对本层无感。
    // ============================================================

    /// <summary>对战卡视图。</summary>
    public sealed class BattleCardView
    {
        public uint RuntimeId;
        public string CardId;
        [NonSerialized] public Card CoreCard;        // 本地模式引擎对象（交互回调用）；网络模式 null。
                                                     // 2026-11-11 演出统一 S2：剧本序列化（TideJson）跳过——
                                                     // 回放无引擎，实体引用不进 Film（Rid/CardId 足以重建表现）
        public SerializableRuntimeCardState Runtime; // 运行态（两种模式统一口径）

        // 静态信息（CardCatalog 查表填充；miss 时退化为 ID）
        public string Name;
        public string Illustration; // 立绘名（=生物模型目录名；战场 3D 按此优先解析，2026-10-13）
        public string CostText;
        public string SupertypeText;
        public int ArrowFlags; // 屏幕六向箭头位（对手侧已按 LinkAuraSystem 同规镜像）
        public int ArrowDirs; // 原始卡面箭头位（HexDirection，未镜像——战场 3D 六向三角消费，2026-10-14）
        public Cardtype Type;  // 卡类型（战场 3D 区分生物模型/建筑模型，2026-10-14；查表 miss 时=default 保持生物路径）
        public bool AttackAbility; // 卡面攻击资格（opt-in，2026-11-06）：无攻击能力的生物不显示【攻击】
        public bool GuardAbility;  // 卡面守卫资格（同上；保留给单位动作位图后续消费）
        public bool CanAttackNow;  // 战场 AC 图标（2026-11-20）：此刻可宣言攻击——主阶段激活+回合方+
                                    // 攻击者资格（CombatSystem.CanDeclareAttack 单源：攻资格/过载/禁攻令/
                                    // 横置/攻击力）+效果预算（§11）；目标侧/速度门/教学闸不在图标口径
        public bool IsGuarding;    // 战场 DC 图标（2026-11-20）：守卫资格在身（HasGuardAbility 含禁守令
                                    // 关闭；网络快照无光环信息=静态 GuardAbility 近似）
        public bool HasUsableActiveEffect; // 战场 FX 图标（2026-11-20）：有主动效果且此刻可用（任一主动
                                           // 效果过 EffectExecutor.CanActivate 单源预检——时点/横置代价/
                                           // 沉默/沉睡/过载/发动条件/费用/目标域；网络快照=近似口径）
        public bool HasAura;   // 有链接光环效果（聚合缓存 LinkAuras 非空——建筑光环环显隐，2026-10-14）
        public int? BasePower, BaseLife; // 印刷基础攻/血（卡表原值；2026-10-15 战场头顶属性配色：
                                         // 持平=白/低于=红/高于=绿；查表 miss=null 恒白）
        public int Armor;                // 护甲指示物层数（KeywordRules.ArmorCounter；2026-10-16
                                         // 战场头顶「(+x)」后缀显示，双模式统一从 Counters 快照取）
        public bool OwnerIsOpponent;     // 归属是否对方（观侧，2026-12-20 连锁链重做补记）：FromRuntime
                                         // 入参落档——链舞台来源标记（己方蓝/对方红带）按它染色；
                                         // 剧本序列化随 BattleCardView 走 TideJson，旧剧本缺字段=false

        // 派生显示
        public int X = -1, Z = -1;  // 棋盘格位（-1=未落格；地牌=同色组共享格，2026-10-14 按色叠格）
        public string LandTokensText;
        public bool IsDead;         // 战场尸体（标死未收）

        public bool IsTapped => Runtime != null && Runtime.IsTapped; // 仅地牌：地牌耗用态（生物横置已退役）
        /// <summary>生物力竭（2026-12-25 体力规则）：体力上限 >0 且余额 ≤0——不死亡不离场，仅不能耗体行动。</summary>
        public bool IsExhausted => Runtime != null && Runtime.MaxStamina > 0 && Runtime.Stamina <= 0;
        public bool IsFrozen => Runtime != null && Runtime.IsFrozen;
        public string StatsText => Runtime != null
            ? $"{Runtime.Power}/{Runtime.Life}" + (Runtime.MaxStamina > 0 ? $" 体{Runtime.Stamina}/{Runtime.MaxStamina}" : "") + (IsExhausted ? " 竭" : "") + (IsFrozen ? " 冻" : "") + (IsDead ? " †" : "")
            : "";
    }

    /// <summary>对战玩家视图（公开面；己方手牌挂在整局视图上）。</summary>
    public sealed class BattlePlayerView
    {
        public string Name = "";
        // 2026-12-25 定稿版墓地移除：GraveyardCount 字段退役，UI 侧只保留 ExileCount
        //（本地=Zone.Exile 实数、网络=PlayerState.ExileCount；PlayerState.GraveyardCount 墓碑恒 0 不读）
        public int Life, MaxHealth, DeckCount, HandCount, ExileCount, FatigueCount, LandCap;
        public string BankText = "—";
        public int[] WalletByColor = new int[ElementCost.Length]; // 临时钱包逐色余额（2026-10-14 上盘：
                                                                  // 地牌格「剩余」并入钱包该色、技能格黑白数字源）
        // 2026-12-25 定稿版：角色技能系统整链删除——Skill（英雄技能卡）/ HeroSkillEffectIndex 字段退役
        public bool IsAI;
        public int HeroAttack; // 角色攻击力=HeroAttackCounter 弹药层数（2026-10-10 角色参战收口：0=无攻击资格，3D HUD 消费）
        public int Armor;      // 角色护甲层数（ArmorCounter 指示物；2026-10-16 立柱生命「(+x)」后缀显示）
        public CounterEntryDTO[] Counters; // 角色层全量指示物（2026-10-17 角色状态展示补齐）：本地=Entity.EnumerateCounters
                                           // 投影、网络=PlayerState.Counters 回填（协议早已携带）；立柱摘要/悬停状态段消费
    }

    /// <summary>对战整局视图。</summary>
    public sealed class BattleViewData
    {
        public int TurnNumber;
        public PhaseType Phase;
        public bool NotStarted;   // 对局未开始（2026-12-01 教学一掷币前无回合：本地=TurnPlayer 空——
                                  // 延迟起跳局的介绍/掷币/发牌演出期；网络快照恒 false——服务器起跳后才有快照）
        public bool MyTurn;       // 行动方=我（本地=P1 回合；网络=ActiveSeat==viewerSeat）
        public bool MyPriority;   // 优先权在我（网络响应窗口；本地=栈优先权持有者）
        public bool StackNotEmpty;
        public int StackTopOwnerSeat = -1; // 栈顶效果归属方（观察者相对 0=己方 1=对手；-1=空栈/网络快照未携带）。
                                          // 2026-10-26 扳机锚侧定案：半场光条亮**发动方**（对手触发的效果亮对手侧——
                                          // 人机 AI 同帧让过持有者恒翻己方，旧「可响应方」锚法恒误亮）；时间格角标与
                                          //「优先权在我」仍锚可响应方（MyPriority）。网络快照未携带恒 -1=回落旧口径
        public int ChainSpeed = -1; // 记速器当前值（2026-10-15 战场接线）：本地=StackEngine.SpeedCounter.CurrentSpeed；
                                    // 网络=快照 StackV2 各条目 ActivationSpeed 的最大值（2026-12-23 P1：客户端从栈推导——
                                    // 记速器=本连锁最高速度，RaiseTo 语义即 max；结算期条目出栈不回落，由
                                    // NetChainSpeedTracker 粘住峰值、栈空归 0，与引擎 Reset 生命周期同口径）。
                                    // -1=尚未拿到任何快照（战前）→战场占位「—」
        public bool ChainResolving; // 记速器结算中（连锁结算中禁止新的速度发动入栈）
        public int NetViewerSeat = -1; // 网络模式=快照 ViewerSeat（本地 -1）

        public BattlePlayerView Self = new BattlePlayerView();
        public BattlePlayerView Opp = new BattlePlayerView();

        public List<BattleCardView> SelfUnits = new List<BattleCardView>();
        public List<BattleCardView> OppUnits = new List<BattleCardView>();
        public List<BattleCardView> SelfLands = new List<BattleCardView>();
        public List<BattleCardView> OppLands = new List<BattleCardView>();
        // 阵亡残骸（2026-12-26 D7）：阵亡档案（Zone.Graveyard）中带原格且原格当前为空的记录——
        // 仅表现层驻留（不占格；活体/地牌占住原格时残骸让位）；点原格开阵亡 Information 亦读同一来源。
        public List<BattleCardView> DeadUnits = new List<BattleCardView>();
        public List<BattleCardView> SelfHand = new List<BattleCardView>(); // 己方手牌（正面）
        public List<string> StackLines = new List<string>();               // 栈条目摘要
        public List<BattleCardView> CastingCards = new List<BattleCardView>(); // 施放占格卡
        //（2026-10-15 发动格拆除：发动区占位卡 × 单位区空格立牌——整个 2×6 兼任发动区；
        // 旧 ActivationTexts 文本摘要随立牌呈现退役，写入点 lbl-activation 本就静默 null）

        public List<BattleCardView> ChainCards = new List<BattleCardView>(); // 连锁链卡牌施放项
        //（2026-10-19 chain UI 定案：栈上 IsCardCast 项，底→顶序——攻击/守卫/触发效果/SBA 不占
        // 链位；随栈实时伸缩（结算出栈即短），链舞台在结算期按「只增不删」口径消费；网络快照
        // 未承载恒空）

        public bool GameOver;
        public string GameOverTitle, GameOverText;

        public string PhaseText
        {
            get
            {
                if (NotStarted) return "对局尚未开始"; // 延迟起跳局演出期（2026-12-01）——无回合可显示
                string who = MyTurn ? "我方" : "对手";
                return $"回合 {TurnNumber} · {who}的{BattleView.PhaseZh(Phase)}阶段";
            }
        }
    }

    /// <summary>视图构建与格位/文案映射（本地与网络两入口）。</summary>
    public static class BattleView
    {
        // ---- 中文映射（展示串中文；PhaseZh/ManaZh 已收敛 CardCore 单源——2026-10-18 B1 日志中间层） ----
        private static readonly Dictionary<ManaType, string> ManaNames = new Dictionary<ManaType, string>
        {
            { ManaType.Gray, "灰" }, { ManaType.Red, "红" }, { ManaType.Blue, "蓝" },
            { ManaType.Green, "绿" }, // 「任意」已随 2026-12-25 定稿版彩元素移除删除（白/黑 2026-10-28 P2 已删）
        };

        public static string PhaseZh(PhaseType p) => CardCore.MatchLogRenderer.PhaseZh(p);
        public static string ManaZh(ManaType m) => ManaNames.TryGetValue(m, out var s) ? s : m.ToString();

        /// <summary>声明费用（位置数组）→ 中文（如「红2 灰1」；序数序=枚举序；空=0）。</summary>
        public static string CostTextOf(ElementCost cost)
        {
            if (cost == null || cost.IsZero) return "0";
            return string.Join(" ", cost.NonzeroColors()
                .Select(c => $"{ManaZh(c)}{cost[c]:0.#}"));
        }

        private static readonly Dictionary<Cardtype, string> SupertypeNames = new Dictionary<Cardtype, string>
        {
            { Cardtype.Creature, "生物" }, { Cardtype.Spell, "奇迹" }, { Cardtype.Enchantment, "建筑" },
            { Cardtype.Artifact, "装备" }, { Cardtype.Land, "地" },
        };

        public static string SupertypeZh(Cardtype t) => SupertypeNames.TryGetValue(t, out var s) ? s : t.ToString();

        // 英雄技能卡中文名映射已删（2026-10-07 卡牌化）：技能=构筑标记的真实建筑卡，
        // 名字/费用走 CardCatalog 正常解析（旧 HEROSKILL_* 合成 ID 随三色硬编码技能退役）。

        // ---- 箭头：卡面六向（HexDirection）→ 屏幕六向位 ----
        // 位序：NE=1 E=2 SE=4 SW=8 W=16 NW=32（我方视角=棋盘绝对方向）。
        // 对手侧镜像与 LinkAuraSystem.cs:253 同规（归属 1 的箭头取 Opposite）。
        public const int ArrowNE = 1, ArrowE = 2, ArrowSE = 4, ArrowSW = 8, ArrowW = 16, ArrowNW = 32;

        public static int ScreenArrowBits(HexDirection dirs, bool ownerIsOpponent)
        {
            var board = BoardMath.MapArrow(dirs & HexDirection.All);
            if (ownerIsOpponent) board = BoardMath.Opposite(board);
            switch (board)
            {
                case BoardDirection.NE: return ArrowNE;
                case BoardDirection.E: return ArrowE;
                case BoardDirection.SE: return ArrowSE;
                case BoardDirection.SW: return ArrowSW;
                case BoardDirection.W: return ArrowW;
                case BoardDirection.NW: return ArrowNW;
                default: return 0;
            }
        }

        /// <summary>运行态+静态信息合并构建卡视图。coreCard 本地引擎对象（网络传 null）。</summary>
        public static BattleCardView FromRuntime(SerializableRuntimeCardState s, Card coreCard, bool ownerIsOpponent)
        {
            var v = new BattleCardView
            {
                RuntimeId = s.RuntimeId,
                CardId = s.ID,
                CoreCard = coreCard,
                Runtime = s,
                OwnerIsOpponent = ownerIsOpponent, // 归属侧落档（2026-12-20 连锁链来源标记消费）
            };

            var data = CardCatalog.GetByInstanceId(s.ID);
            if (data != null)
            {
                v.Name = string.IsNullOrEmpty(data.CardName) ? data.ID : data.CardName;
                v.Illustration = data.Illustration;
                v.CostText = CostTextOf(data.Cost);
                v.SupertypeText = SupertypeZh(data.Supertype);
                v.ArrowFlags = ScreenArrowBits(data.ArrowDirections, ownerIsOpponent);
                v.ArrowDirs = (int)data.ArrowDirections;
                v.Type = data.Supertype;
                v.AttackAbility = data.AttackAbility;
                v.GuardAbility = data.GuardAbility;
                v.HasAura = data.LinkAuras != null && data.LinkAuras.Count > 0; // 加载侧已聚合（CardLoader.AggregateEffectAuras）
                v.BasePower = data.Power; // 印刷基础值（属性配色比较基准）
                v.BaseLife = data.Life;
                if (data.Supertype == Cardtype.Enchantment)
                    v.BaseLife = CardCompositionCost.TotalDurabilityOf(data); // 2026-10-17 恒耐久定案：头顶生命位=耐久，基准=派生总耐久
            }
            else
            {
                v.Name = s.ID; // 查表 miss（如临时卡/token）退化为 ID
            }

            // 2026-10-11 锁色定案：指示物余量→锁定产色（-1=非地牌）
            if (s.LockedColor >= 0)
                v.LandTokensText = $"锁:{ManaZh((ManaType)s.LockedColor)}";

            // 2026-10-16 修（建筑悬停无信息根因）：非生物卡不再按 Life<=0 误判为战场尸体——
            // 无生命单位（建筑/装备）_life 恒 0（耐久在指示物）、奇迹无生命字段，死亡由离场表达
            //（耐久归零 Smashed 直毁入除外区〔2026-12-25 墓地移除〕/奇迹结算即走），在场即活；data==null（token/临时卡）保守沿用旧口径。
            v.IsDead = data != null && data.Supertype != Cardtype.Creature ? false : s.Life <= 0;
            v.Armor = Math.Max(0, s.Counters?
                .FirstOrDefault(c => c.Key == CardCore.Attribute.KeywordRules.ArmorCounter)?.Value ?? 0);
            return v;
        }

        // ============================================================
        // 本地模式构建（GameCore 直连；格位=BoardState 权威值）
        // ============================================================
        public static BattleViewData BuildLocal(GameCore core, BoardState board, Player self, Player opp)
        {
            var d = new BattleViewData
            {
                TurnNumber = core.TurnEngine.TurnNumber,
                Phase = core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Standby,
                NotStarted = core.StateManager != null
                             && core.StateManager.CurrentState == CardCore.GameState.NotStarted, // 延迟起跳局演出期（2026-12-01；
                             // 状态机单源——TurnPlayer 不可用：TurnEngine.Initialize 在 InitGame 即预置 P1）
                MyTurn = core.TurnEngine.TurnPlayer == self,
                MyPriority = core.StackEngine?.CurrentPriorityHolder == self,
                StackNotEmpty = core.StackEngine != null && core.StackEngine.StackSize > 0,
            };

            // 栈顶归属（2026-10-26 扳机锚侧定案）：EffectInstance.Controller——各入栈路径（速度发动/触发/挂起）
            // 均赋值；空栈/取不到保持 -1（消费侧回落旧持有方口径）
            var stackTop = core.StackEngine?.PeekStack();
            if (stackTop != null && stackTop.Controller != null)
                d.StackTopOwnerSeat = stackTop.Controller == self ? 0 : 1;

            // 记速器（2026-10-15 战场接线）：连锁速度格的实值源——当前连锁已发动的最高速度
            var speedCounter = core.StackEngine?.SpeedCounter;
            if (speedCounter != null)
            {
                d.ChainSpeed = speedCounter.CurrentSpeed;
                // 结算窗在途（2026-12-23 P3 效果无效=结算时连锁）时并非「禁止速度发动」——按可响应显示
                d.ChainResolving = speedCounter.IsResolving && !core.StackEngine.NestedWindowActive;
            }

            FillPlayerLocal(d.Self, core, self);
            FillPlayerLocal(d.Opp, core, opp);

            foreach (var card in new List<Card>(core.ZoneManager.GetCards(self, Zone.Battlefield)))
                d.SelfUnits.Add(UnitViewLocal(core, board, card, self, ownerIsOpponent: false));
            foreach (var card in new List<Card>(core.ZoneManager.GetCards(opp, Zone.Battlefield)))
                d.OppUnits.Add(UnitViewLocal(core, board, card, opp, ownerIsOpponent: true));

            FillLandsLocal(d.SelfLands, core, board, self, ownerIsOpponent: false);
            FillLandsLocal(d.OppLands, core, board, opp, ownerIsOpponent: true);
            FillDeadUnitsLocal(d, core, board, self, opp);

            // S3b：手牌扇剔除施放中的卡（IsPendingCast 单口——卡留手牌但不可见/不可用）
            var stackEngine = core.StackEngine;
            foreach (var card in new List<Card>(core.ZoneManager.GetCards(self, Zone.Hand)))
                if (stackEngine == null || !stackEngine.IsPendingCast(card))
                    d.SelfHand.Add(FromRuntime(SerializableRuntimeCardState.FromCard(card), card, false));

            // 施放卡（S3b 收口 2026-11-05 定案「栈没有实体」）：数据**仍从栈来**
            //（GetPendingCastCards），但**不落单位区格**——X/Z 恒 -1（悬浮语义，呈现走链 UI）。
            // 旧施放占格投影（BoardState.TryGetCastingCell）已退役。
            foreach (var p in new[] { self, opp })
            {
                var pending = core.StackEngine?.GetPendingCastCards(p) ?? new List<Card>();
                foreach (var card in pending)
                {
                    var v = FromRuntime(SerializableRuntimeCardState.FromCard(card), card, p == opp);
                    v.X = -1;
                    v.Z = -1;
                    d.CastingCards.Add(v);
                }
            }

            // 连锁链（2026-10-19 chain UI）：栈上卡牌施放项，底→顶——SnapshotStack 为顶→底故倒序入列；
            // 归属按施放者（EffectInstance.Controller）判观侧。
            // E1-1 响应绑定：链上每个条目带「响应了谁」读数（RespondedEntry 链即连锁链——
            // 反制跟谁发动就反制谁，链 UI 与引擎绑定同源）。
            var stackItems = core.StackEngine?.SnapshotStack();
            if (stackItems != null)
            {
                for (int i = stackItems.Count - 1; i >= 0; i--)
                {
                    var item = stackItems[i];
                    if (item == null || !item.IsCardCast || !(item.Source is Card chainCard)) continue;
                    var v = FromRuntime(SerializableRuntimeCardState.FromCard(chainCard),
                        chainCard, item.Controller == opp);
                    var responded = item.RespondedEntry;
                    string respondedName = null;
                    if (responded != null)
                        respondedName = responded.IsCardCast && responded.Source is Card rc
                            ? (rc as IHasName)?.CardName
                            : responded.Definition?.DisplayName;
                    if (!string.IsNullOrEmpty(respondedName))
                        v.Name = $"{v.Name} ← 响应：{respondedName}"; // 链展示：它跟在其后（反制对象）
                    d.ChainCards.Add(v);
                }
            }

            d.StackLines.Add(d.StackNotEmpty ? $"栈：{core.StackEngine.StackSize} 个对象" : "栈：空");
            // 响应对象行（E1-1 2026-11-04 定案：反制=响应绑定栈顶，无目标选择器）——
            // 响应窗直读：当前栈顶的「卡/效果名」，反制跟谁发动就反制谁。
            if (stackTop != null)
            {
                string topName = stackTop.IsCardCast && stackTop.Source is Card castCard
                    ? ((castCard as IHasName)?.CardName ?? "?")
                    : (!string.IsNullOrEmpty(stackTop.Definition?.DisplayName) ? stackTop.Definition.DisplayName : "?");
                d.StackLines.Add($"响应：{topName}");
            }
            return d;
        }

        private static void FillPlayerLocal(BattlePlayerView v, GameCore core, Player p)
        {
            v.Name = p?.Name ?? "?";
            v.Life = p.Life;
            v.MaxHealth = p.MaxHealth;
            v.IsAI = p.IsAI;
            v.DeckCount = Count(core, p, Zone.Deck);
            // S3b 手牌口径（五处同源）：HUD 手牌数=可用手牌（剔除施放中）——与手牌扇 SelfHand/
            // 网络 HandCount/观测 g[5]同口径（本地局曾含施放中卡致 HUD 比扇子多 1 张；手牌上限已随
            // 2026-12-25 定稿版整链删除，不再是口径之一）。
            v.HandCount = UsableHandCountLocal(core, p);
            v.ExileCount = Count(core, p, Zone.Exile); // 2026-12-25 墓地移除：弃牌/无效牌/结算完奇迹/死亡统一进 Exile
            v.FatigueCount = p.FatigueCount;
            v.LandCap = core.ElementPool.GetLandCap(p);
            v.BankText = BankTextLocal(core, p);
            foreach (ManaType m in Enum.GetValues(typeof(ManaType)))
                v.WalletByColor[(int)m] = core.ElementPool.GetAvailableManaCount(m, p);
            v.HeroAttack = p.GetPower(); // Player 分支=弹药层数钳非负（EntityEffectExtensions）
            v.Armor = Math.Max(0, p.GetCounterCount(CardCore.Attribute.KeywordRules.ArmorCounter));
            v.Counters = p.EnumerateCounters() // 角色层全量指示物（滤 0 层——展示口径与卡快照一致）
                .Select(kvp => new CounterEntryDTO { Key = kvp.Key, Value = kvp.Value }).ToArray();
            // 2026-12-25 定稿版：角色技能系统整链删除——不再解析技能卡/技能栏费用
        }

        private static BattleCardView UnitViewLocal(GameCore core, BoardState board, Card card, Player owner,
            bool ownerIsOpponent)
        {
            var view = FromRuntime(SerializableRuntimeCardState.FromCard(card), card, ownerIsOpponent);
            int x, z;
            if (board != null && board.TryGetCell(card, out x, out z)) { view.X = x; view.Z = z; }

            // 战场 AC/DC 能力图标（2026-11-20）：与 GameActions.DeclareAttack 同闸单源——主阶段激活
            //（CanCombatAction）+回合方+攻击者资格（CanDeclareAttack）+效果预算（§11 CanCommit）；
            // DC=守卫资格（HasGuardAbility 含禁守令）。目标侧资格/速度门/教学闸不入口径（瞬态/无目标）。
            view.CanAttackNow = core.TurnEngine.CanCombatAction()
                && core.TurnEngine.TurnPlayer == owner
                && core.CombatSystem.CanDeclareAttack(card, owner)
                && CardEffectBudget.Instance.CanCommit(card, out _);
            view.IsGuarding = card.HasGuardAbility();

            // FX 图标（2026-11-20 主动效果）：任一主动效果过引擎单源预检 CanActivate 即点亮
            //（SimpleAI.ActivateBattlefieldAbilities 同口径——activator=归属方、activePlayer=
            // 当前回合方，对手回合对手单位的主动效果同样可判）
            var executor = core.StackEngine?.GetExecutor();
            if (executor != null)
            {
                var phase = core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Main;
                var turnPlayer = core.TurnEngine.TurnPlayer;
                if (card is CardWrapper fxWrapper)
                {
                    var fxData = fxWrapper.GetData();
                    if (fxData != null && fxData.Effects != null && fxData.Effects.Count > 0)
                    {
                        foreach (var def in CardEffectConverter.ConvertAllCached(fxData))
                        {
                            if (def == null || !def.IsActivatedEffect) continue;
                            if (executor.CanActivate(def, card, owner, turnPlayer, phase,
                                core.TurnEngine.TurnNumber))
                            {
                                view.HasUsableActiveEffect = true;
                                break;
                            }
                        }
                    }
                }
            }
            return view;
        }

        private static void FillLandsLocal(List<BattleCardView> list, GameCore core, BoardState board,
            Player p, bool ownerIsOpponent)
        {
            var pooled = core.ElementPool.GetPooledCards(p);
            if (pooled == null) return;
            foreach (var land in pooled)
            {
                if (land?.SourceCard == null) continue;
                var view = FromRuntime(SerializableRuntimeCardState.FromCard(land.SourceCard), land.SourceCard, ownerIsOpponent);
                int x, z;
                if (board != null && board.TryGetCell(land.SourceCard, out x, out z))
                {
                    view.X = x;
                    view.Z = z; // 同色组共享格（2026-10-14 按色叠格；BoardState 权威）
                }

                // 池包装的锁色/横置态是权威（卡上无地牌字段）：覆写进 Runtime（显示与快照同源）
                view.Runtime.LockedColor = (int)land.LockedColor;
                view.Runtime.IsTapped = land.IsTapped;
                view.LandTokensText = $"锁:{ManaZh(land.LockedColor)}";

                list.Add(view);
            }
        }

        /// <summary>本地方阵亡残骸（D7）：双方阵亡档案中「有原格 + 原格当前为空」的记录——X/Z=原格、
        /// IsDead=true（建筑等无生命单位也强制标死=残骸）。活体/地牌占住原格时不入列（活体优先）。
        /// 复活离档后该卡自动从列表消失（回战场走正常单位对账）。</summary>
        private static void FillDeadUnitsLocal(BattleViewData d, GameCore core, BoardState board,
            Player self, Player opp)
        {
            if (core == null || board == null) return;
            foreach (var pair in new[] { (owner: self, opp: false), (owner: opp, opp: true) })
            {
                if (pair.owner == null) continue;
                var cards = core.ZoneManager.GetCards(pair.owner, Zone.Graveyard);
                if (cards == null) continue;
                foreach (var card in cards)
                {
                    if (card == null) continue;
                    if (!CardCore.Attribute.DeathArchive.TryGetDeathCell(card, out int x, out int z)) continue;
                    if (board.CardAt(x, z) != null) continue; // 原格被占：残骸让位（活体/地牌优先）
                    var view = FromRuntime(SerializableRuntimeCardState.FromCard(card), card, pair.opp);
                    view.X = x;
                    view.Z = z;
                    view.IsDead = true;
                    d.DeadUnits.Add(view);
                }
            }
        }

        private static int Count(GameCore core, Player p, Zone z)
            => core.ZoneManager.GetCards(p, z)?.Count ?? 0;

        /// <summary>可用手牌数（S3b 口径·五处同源之一）：剔除施放中的卡（IsPendingCast 单口）——
        /// 与 SelfHand 扇区过滤、NetSnapshotBuilder.UsableHand、观测 g[5]/g[6] 同式（手牌上限口径已随
        /// 2026-12-25 定稿版整链删除）。</summary>
        private static int UsableHandCountLocal(GameCore core, Player p)
        {
            var hand = core.ZoneManager.GetCards(p, Zone.Hand);
            if (hand == null) return 0;
            var stack = core.StackEngine;
            if (stack == null) return hand.Count;
            int n = 0;
            foreach (var c in hand)
                if (c != null && !stack.IsPendingCast(c)) n++;
            return n;
        }

        private static string BankTextLocal(GameCore core, Player p)
        {
            var parts = new List<string>();
            foreach (ManaType type in Enum.GetValues(typeof(ManaType)))
            {
                int n = core.ElementPool.GetAvailableManaCount(type, p);
                if (n > 0) parts.Add($"{ManaZh(type)}{n}");
            }
            return parts.Count > 0 ? string.Join(" ", parts) : "—";
        }

        // ============================================================
        // 网络模式构建（MsgGameStateSync 快照；格位=ZoneCards 列表序 first-free
        // 重建后**归一到观察者视角**（己方=P1 半场 z4/5/6、对手=P2 半场 z1/2/3）——
        // 服务器 BoardState 是绝对坐标，直接渲染会让 1 号座位观察者战场全空
        // （2026-09-30 修复；零协议改动）
        // ============================================================
        public static BattleViewData BuildNet(MsgGameStateSync snap)
        {
            int me = snap.ViewerSeat, them = 1 - me;
            // 记速器（2026-12-23 P1）：快照 StackV2 各条目 ActivationSpeed 取 max——记速器=本连锁最高速度
            //（StackEngine.RaiseTo 只在更高时抬升，等价于栈上条目速度的 max）；结算中条目逐个出栈、
            // 引擎记速器不回落（归 0 统一在 FinishResolution 栈排干时），故经 NetChainSpeedTracker 粘住
            // 「本连锁峰值」：栈空归 0，非空取 max(粘值, 当前栈 max)。零协议改动。
            int stackMax = 0;
            if (snap.StackV2 != null)
                foreach (var it in snap.StackV2)
                    if (it != null && it.ActivationSpeed > stackMax) stackMax = it.ActivationSpeed;
            int chainSpeed = NetChainSpeedTracker.Observe(snap.StackV2 == null || snap.StackV2.Length == 0, stackMax);
            var d = new BattleViewData
            {
                TurnNumber = snap.CurrentTurn,
                Phase = (PhaseType)snap.CurrentPhase,
                MyTurn = snap.ActiveSeat == me,
                MyPriority = snap.PrioritySeat == me,
                StackNotEmpty = snap.StackV2 != null && snap.StackV2.Length > 0,
                NetViewerSeat = me,
                ChainSpeed = chainSpeed, // 客户端从栈推导（见上）；MsgGameStateSync 仍无记速器字段
            };

            FillPlayerNet(d.Self, snap, me);
            FillPlayerNet(d.Opp, snap, them);

            FillUnitsNet(d.SelfUnits, snap, me, ownerIsOpponent: false, viewerSeat: me);
            FillUnitsNet(d.OppUnits, snap, them, ownerIsOpponent: true, viewerSeat: me);
            FillLandsNet(d.SelfLands, snap, me, ownerIsOpponent: false, viewerSeat: me);
            FillLandsNet(d.OppLands, snap, them, ownerIsOpponent: true, viewerSeat: me);
            FillHandNet(d.SelfHand, snap, me);
            FillDeadUnitsNet(d, snap, me);

            // 施放卡（S3b 收口 2026-11-05「栈没有实体」）：网络侧读 StackV2 施放条目源卡
            //（IsCardCast）——X/Z 恒 -1（悬浮语义，呈现走链 UI；旧单位区格投影已退役）
            foreach (var seat in new[] { me, them })
            {
                if (snap.StackV2 == null) break;
                bool isOpp = seat != me;
                foreach (var item in snap.StackV2)
                {
                    if (item == null || !item.IsCardCast) continue;
                    var s = FindCardState(snap, item.Source, seat);
                    if (s == null) continue;
                    var v = FromRuntime(s, null, isOpp);
                    v.X = -1;
                    v.Z = -1;
                    d.CastingCards.Add(v);
                }
            }

            if (snap.StackV2 != null)
            {
                foreach (var item in snap.StackV2)
                {
                    string src = EntityTextOf(item.Source, me);
                    string eff = string.IsNullOrEmpty(item.EffectId) ? "" : $"·{EffectShortName(item.EffectId)}";
                    d.StackLines.Add($"{src}{eff}{(item.IsCardCast ? "（施放）" : "")}");
                }
            }
            if (d.StackLines.Count == 0) d.StackLines.Add("栈：空");
            return d;
        }

        private static void FillPlayerNet(BattlePlayerView v, MsgGameStateSync snap, int seat)
        {
            var ps = snap.Players?.FirstOrDefault(p => p.Seat == seat);
            if (ps == null) return;
            v.Name = ps.Name;
            v.Life = ps.Life;
            v.MaxHealth = ps.MaxHealth;
            v.DeckCount = ps.DeckCount;
            v.HandCount = ps.HandCount;
            v.ExileCount = ps.ExileCount; // 2026-12-25 墓地移除：PlayerState.GraveyardCount 墓碑恒 0 不读
            v.FatigueCount = ps.FatigueCount;
            v.LandCap = ps.LandCap;
            v.IsAI = ps.IsAI;
            v.HeroAttack = Math.Max(0, ps.Counters?.FirstOrDefault(c => c.Key == CardCore.Attribute.CounterRules.HeroAttackCounter)?.Value ?? 0);
            v.Armor = Math.Max(0, ps.Counters?.FirstOrDefault(c => c.Key == CardCore.Attribute.KeywordRules.ArmorCounter)?.Value ?? 0);
            v.Counters = ps.Counters; // 角色层全量指示物（协议已携带，直接回填视图模型）
            v.BankText = ps.ElementBank == null || ps.ElementBank.Length == 0 ? "—"
                : string.Join(" ", ps.ElementBank
                    .Where(e => e.Value > 0)
                    .Select(e => $"{ManaZh((ManaType)e.ManaType)}{e.Value}"));
            foreach (var e in ps.ElementBank ?? Array.Empty<ManaEntryDTO>())
                if (e.ManaType >= 0 && e.ManaType < v.WalletByColor.Length)
                    v.WalletByColor[e.ManaType] = e.Value;

            // 2026-12-25 定稿版：角色技能系统整链删除——不再从 FieldZone 快照取技能卡
        }

        private static void FillUnitsNet(List<BattleCardView> list, MsgGameStateSync snap, int seat,
            bool ownerIsOpponent, int viewerSeat)
        {
            // v19 快照坐标优先（2026-11-12 落格坐标权威化）：服务端 BoardState 真值随快照下发
            //（**绝对坐标**）——有坐标一律直采并按观察者镜像（ViewerSeat==1 翻转、观战 -1 保持
            // 绝对口径）。根治房主读 NetCellPins 钉格 / 对手按 first-free 重建的双方分裂。
            var units = ZoneCardsNet(snap, seat, Zone.Battlefield);
            bool hasCells = units.Any(u => u != null && u.CellX >= 0);
            if (hasCells)
            {
                foreach (var s in units)
                {
                    var view = FromRuntime(s, null, ownerIsOpponent);
                    if (s.CellX >= 0)
                    {
                        int x = s.CellX, z = s.CellZ;
                        if (viewerSeat == 1) (x, z) = BoardLayout.MirrorSeat(x, z); // 绝对→观察者
                        view.X = x;
                        view.Z = z;
                    }
                    FillAbilityFlagsNet(view, s, seat, snap); // AC/DC 近似（见方法注）
                    list.Add(view); // 个别未落格卡（容量外）X/Z 保持 -1（悬浮语义）
                }
                return;
            }

            // ---- 旧快照 fallback（无 CellX/CellZ：v19 前快照/无棋盘环境测试口）----
            // 列表序 i → **观察者视角**格位：己方恒 P1 半场（z3/4）、对手恒 P2 半场（z1/2）。
            // 服务器 BoardState.Resync 是绝对坐标（seat1 己方=z1/2）——若直接填绝对坐标，
            // 1 号座位观察者的整片战场（双方单位+地牌）都落不进渲染行、恒空白（2026-09-30 修复）。
            // 列表序与服务器 AssignCells first-free 逐格对应，观察者侧仅做半场归一。
            // 2026-10-28 网络选格：己方单位先落 NetCellPins 钉格（出牌选格时写入——本端选格兜底），
            // 其余按格序 first-free 避开已占钉格。
            var cells = BoardLayout.UnitCells(ownerIsOpponent ? 1 : 0);
            var used = new HashSet<int>();
            int CellKey(int x, int z) => x * 100 + z;
            if (!ownerIsOpponent)
            {
                // 钉格持久（同 BoardState._pinnedCells 语义：卡在场上每次重建优先回钉格）；
                // 离场卡（快照战场区无此 RuntimeId）钉子随之修剪
                NetCellPins.PruneTo(units);
                for (int i = 0; i < units.Length; i++)
                {
                    if (units[i] != null && NetCellPins.TryGet(units[i].RuntimeId, out var pin)
                        && cells.Any(c => c.x == pin.x && c.z == pin.z))
                        used.Add(CellKey(pin.x, pin.z));
                }
            }
            int next = 0;
            for (int i = 0; i < units.Length; i++)
            {
                var view = FromRuntime(units[i], null, ownerIsOpponent);
                // 2026-12-03 场地概念移除：所有战场卡走单位区钉格/first-free，不再有场地卡固定落位。
                if (!ownerIsOpponent && NetCellPins.TryGet(units[i].RuntimeId, out var pinned)
                    && cells.Any(c => c.x == pinned.x && c.z == pinned.z))
                {
                    view.X = pinned.x;
                    view.Z = pinned.z;
                }
                else
                {
                    while (next < cells.Count && used.Contains(CellKey(cells[next].x, cells[next].z))) next++;
                    if (next < cells.Count)
                    {
                        view.X = cells[next].x;
                        view.Z = cells[next].z;
                        used.Add(CellKey(cells[next].x, cells[next].z));
                        next++;
                    }
                }
                FillAbilityFlagsNet(view, units[i], seat, snap); // AC/DC 近似（见方法注）
                list.Add(view);
            }
        }

        /// <summary>网络局 AC/DC/FX 近似填充（2026-11-20）：快照无引擎对象/光环/预算——AC=静态攻资格+
        /// 未横置+攻击力>0、FX=卡表带主动效果+未横置，均限「轮到该方主阶段」；DC=静态守卫资格
        ///（过载/禁攻令/禁守令/沉默/沉睡不感知=近似口径，本地局走 UnitViewLocal 引擎单源真值）。</summary>
        private static void FillAbilityFlagsNet(BattleCardView view, SerializableRuntimeCardState s,
            int ownerSeat, MsgGameStateSync snap)
        {
            bool ownerMain = snap.ActiveSeat == ownerSeat && (PhaseType)snap.CurrentPhase == PhaseType.Main;
            view.CanAttackNow = view.AttackAbility && s.Stamina > 0 && s.Power > 0 && ownerMain; // 2026-12-25 体力规则：力竭不可宣攻
            view.IsGuarding = view.GuardAbility;
            view.HasUsableActiveEffect = HasActiveEffectData(s.ID) && s.Stamina > 0 && ownerMain;
        }

        /// <summary>卡表是否带主动效果（网络 FX 图标近似用；本地走引擎单源预检）。</summary>
        private static bool HasActiveEffectData(string cardId)
        {
            var data = CardCatalog.GetByInstanceId(cardId);
            if (data == null || data.Effects == null || data.Effects.Count == 0) return false;
            foreach (var def in CardEffectConverter.ConvertAllCached(data))
                if (def != null && def.IsActivatedEffect) return true;
            return false;
        }

        private static void FillLandsNet(List<BattleCardView> list, MsgGameStateSync snap, int seat,
            bool ownerIsOpponent, int viewerSeat)
        {
            // v19 快照坐标优先（同 FillUnitsNet）：服务端地牌固定色格真值随快照下发（绝对坐标）
            //——直采并按观察者镜像；无坐标（旧快照）走锁色→固定元素格映射（与服务器
            // AssignLandCells 同构，红蓝绿——2026-12-23 D1 灰不可锁地，同色全部同格）。锁色权威在 Runtime.LockedColor
            //（快照侧 BuildZone 覆写）；两径皆未命中不落格。
            var lands = ZoneCardsNet(snap, seat, Zone.ElementPool);
            int owner = ownerIsOpponent ? 1 : 0;
            foreach (var s in lands)
            {
                var view = FromRuntime(s, null, ownerIsOpponent);
                if (s.CellX >= 0)
                {
                    int x = s.CellX, z = s.CellZ;
                    if (viewerSeat == 1) (x, z) = BoardLayout.MirrorSeat(x, z); // 绝对→观察者
                    view.X = x;
                    view.Z = z;
                }
                else if (s.LockedColor >= 0)
                {
                    var cell = BoardLayout.LandCellOfElement(owner, (ManaType)s.LockedColor);
                    if (cell.x >= 0) { view.X = cell.x; view.Z = cell.z; }
                }
                list.Add(view);
            }
        }

        private static void FillHandNet(List<BattleCardView> list, MsgGameStateSync snap, int seat)
        {
            var handCards = ZoneCardsNet(snap, seat, Zone.Hand);
            if (handCards.Length == 0) return;
            var own = snap.Hands?.FirstOrDefault(h => h.Seat == seat)?.OwnRuntimeIds;
            if (own == null) return;
            var byId = handCards.ToDictionary(c => c.RuntimeId);
            foreach (var rid in own)
                if (byId.TryGetValue(rid, out var s))
                    list.Add(FromRuntime(s, null, false));
        }

        /// <summary>网络方阵亡残骸（D7）：快照 ZoneCards(Graveyard) 中 CellX/CellZ≥0 的记录（服务端已写
        /// 阵亡绝对原格）；按观察者镜像；原格被本快照内活体/地牌占用时让位（活体优先）。</summary>
        private static void FillDeadUnitsNet(BattleViewData d, MsgGameStateSync snap, int me)
        {
            var occupied = new HashSet<int>();
            foreach (var u in d.SelfUnits) if (u != null && u.X >= 0 && u.Z >= 0) occupied.Add(u.X * 100 + u.Z);
            foreach (var u in d.OppUnits) if (u != null && u.X >= 0 && u.Z >= 0) occupied.Add(u.X * 100 + u.Z);
            foreach (var l in d.SelfLands) if (l != null && l.X >= 0 && l.Z >= 0) occupied.Add(l.X * 100 + l.Z);
            foreach (var l in d.OppLands) if (l != null && l.X >= 0 && l.Z >= 0) occupied.Add(l.X * 100 + l.Z);
            foreach (var seat in new[] { me, 1 - me })
            {
                bool ownerOpp = seat != me;
                foreach (var s in ZoneCardsNet(snap, seat, Zone.Graveyard))
                {
                    if (s == null || s.CellX < 0 || s.CellZ < 0) continue;
                    int x = s.CellX, z = s.CellZ;
                    if (me == 1) (x, z) = BoardLayout.MirrorSeat(x, z); // 已算成观察者视角时 me 为观察者座位
                    if (occupied.Contains(x * 100 + z)) continue;
                    var view = FromRuntime(s, null, ownerOpp);
                    view.X = x;
                    view.Z = z;
                    view.IsDead = true;
                    d.DeadUnits.Add(view);
                }
            }
        }

        private static SerializableRuntimeCardState[] ZoneCardsNet(MsgGameStateSync snap, int seat, Zone zone)
            => snap.ZoneCards?.FirstOrDefault(z => z.Seat == seat && (Zone)z.Zone == zone)?.Cards
               ?? new SerializableRuntimeCardState[0];

        /// <summary>StackV2 条目源引用 → 该座位的卡运行态（施放卡留来源区=手牌——从手牌区快照找；
        /// S3b A 切源：网络侧施放占格数据源）。找不到=null（跳过）。</summary>
        private static SerializableRuntimeCardState FindCardState(MsgGameStateSync snap, NetEntityRef src, int seat)
        {
            if (src == null || src.IsPlayer) return null;
            foreach (var zone in new[] { Zone.Hand, Zone.Battlefield, Zone.Exile, Zone.Deck }) // 2026-12-25 墓地移除：Graveyard→Exile
                foreach (var s in ZoneCardsNet(snap, seat, zone))
                    if (s != null && s.RuntimeId == src.RuntimeId) return s;
            return null;
        }

        /// <summary>网络栈/事件里的实体引用 → 短文本（玩家按座位、卡按 CardId 查表名）。</summary>
        public static string EntityTextOf(NetEntityRef r, int viewerSeat)
        {
            if (r == null) return "?";
            if (r.IsPlayer)
                return r.Seat == viewerSeat ? "我方" : "对手";
            var data = string.IsNullOrEmpty(r.CardId) ? null : CardCatalog.GetByInstanceId(r.CardId);
            string name = data != null && !string.IsNullOrEmpty(data.CardName) ? data.CardName : (r.CardId ?? "?");
            return $"{name}#{r.RuntimeId % 10000}";
        }

        /// <summary>效果短名：按 EffectId 查本地效果库显示名（2026-11-05 ID 冻结收口接线——
        /// 此前只截 ID 前 8 位）；查无（含 EFF_ 内嵌遗留口径）回落截断。
        /// 2026-11-11 C 案下沉转发：实现单源=MatchLogRenderer（CardCore，服务端行流 R2 共用）。</summary>
        public static string EffectShortName(string effectId) => CardCore.MatchLogRenderer.EffectShortName(effectId);
    }

    /// <summary>
    /// 网络局选格钉（2026-10-28 放地/永久物出牌选格；**v19 2026-11-12 降级为兜底**）：位置权威
    /// 已随协议 v19 收归服务端（intent 带格钉格+快照回传绝对坐标）；本表仅在 FillUnitsNet 的
    /// 「快照无坐标」fallback 路径消费（v19 前快照/无棋盘环境），正常路径不读——防房主端钉子
    /// 覆盖服务端权威格。写入侧 NetPickUnitCellAsync 照旧登记（出牌选格兜底）。卡离场随快照修剪；
    /// 跨局残留由 BattleScreen.OnEnter（网络局）ClearAll 收口（RuntimeId 每局重起，防串号）。
    /// </summary>
    public static class NetCellPins
    {
        private static readonly Dictionary<uint, (int x, int z)> Pins = new Dictionary<uint, (int x, int z)>();

        public static void Pin(uint runtimeId, int x, int z)
        {
            if (runtimeId == 0) return;
            Pins[runtimeId] = (x, z);
        }

        public static bool TryGet(uint runtimeId, out (int x, int z) cell)
            => Pins.TryGetValue(runtimeId, out cell);

        /// <summary>修剪到当前战场快照（离场卡钉子清除）。</summary>
        public static void PruneTo(SerializableRuntimeCardState[] onBoard)
        {
            if (Pins.Count == 0) return;
            var alive = new HashSet<uint>();
            if (onBoard != null)
                foreach (var s in onBoard)
                    if (s != null) alive.Add(s.RuntimeId);
            if (alive.Count == 0) { Pins.Clear(); return; }
            var dead = Pins.Keys.Where(k => !alive.Contains(k)).ToList();
            foreach (var k in dead) Pins.Remove(k);
        }

        public static void ClearAll() => Pins.Clear();
    }

    /// <summary>
    /// 网络局记速器峰值粘滞（2026-12-23 P1）：快照不带记速器，客户端按 StackV2 条目
    /// ActivationSpeed 取 max 推导；但结算中条目逐个出栈、引擎记速器**不回落**（归 0 统一在
    /// FinishResolution 栈排干时），所以按「栈空归 0、非空取 max(粘值, 当前栈 max)」粘住本连锁峰值——
    /// 与 StackEngine.SpeedCounter.Reset 的生命周期同口径。跨局残留由 BattleScreen.OnEnter
    /// （网络/回放局）ClearAll 收口（与 NetCellPins 同位）。
    /// </summary>
    public static class NetChainSpeedTracker
    {
        private static int _peak;

        /// <summary>stackEmpty=快照栈空（归 0）；否则返回 max(粘值, stackMax)。</summary>
        public static int Observe(bool stackEmpty, int stackMax)
        {
            if (stackEmpty) { _peak = 0; return 0; }
            if (stackMax > _peak) _peak = stackMax;
            return _peak;
        }

        public static void ClearAll() => _peak = 0;
    }
}
