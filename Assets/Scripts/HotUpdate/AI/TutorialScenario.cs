using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute; // 体力规则扩展（StaminaRules——教学预设「已横置」单位改力竭，2026-12-25 横置改耗体）
using GameBoard;

namespace SynergyUI
{
    /// <summary>
    /// 教学预设场面（2026-10-06 教学直入定案）：教学不再从空场第 1 回合开始，直接站在
    /// 「教学目的的操作环节」——中期回合、双方生命/地牌/单位/手牌/牌库已就位的场面。
    /// 挂在 TutorialConfig.scenario（null=旧口径从第 1 回合正常开局，完全兼容）。
    /// 数据口径：id 引用即是卡组——同一 id 出现多次即多张（2026-10-17 用户定案：教学不再要求
    /// 每卡 1 张）；deck 列表序=剩余牌库序（牌库顶在前）；bank 数组下标=ManaType 枚举序
    /// [灰,红,蓝,绿]（白/黑 2026-10-28 P2 删、Any 彩 2026-12-25 删；配置里多余的尾位按 SeedSide 的 i&lt;6 循环
    /// 落到无枚举名的槽位，不进观测）。同 id 多张在摆场前经 UniquifyDeckCardIds 唯一化为衍生物式
    /// 实例 ID（首张裸 id、第 2 张起 `id#N`，按 P1→P2 牌库序分配）——units.card 写模板 id
    /// 逐条取实例；aiScript 要指名同 id 的某一只时写实例 ID（如 `C_xxx#2`）。
    /// </summary>
    [Serializable]
    public class TutorialScenario
    {
        /// <summary>起跳全局回合号（≥1；开局首个 TurnStartEvent 携带该值，回合数直接钉到 N）。</summary>
        public int startTurn = 1;

        /// <summary>起跳回合归属："P1"（缺省）/"P2"——该玩家直接站在自己起跳回合的主阶段。</summary>
        public string firstPlayer;

        /// <summary>玩家（P1）侧初始状态。</summary>
        public TutorialSideState player;

        /// <summary>机器人（P2）侧初始状态。</summary>
        public TutorialSideState ai;

        /// <summary>起跳回合是否归属 P1（firstPlayer 缺省/非法均按 P1）。</summary>
        public bool FirstIsPlayer1
            => !string.Equals(firstPlayer, "P2", StringComparison.OrdinalIgnoreCase);

    /// <summary>一侧的全部卡 id 并集（InitGame 组卡用）：手牌+地牌+单位+除外区（原墓地）+剩余牌库。
        /// 顺序无语义——注入器按 id 从牌库取卡分配，剩余牌库保持 deck 列表自身顺序。</summary>
        public static List<string> DeckIdsOf(TutorialSideState side)
        {
            var ids = new List<string>();
            if (side == null) return ids;
            ids.AddRange(side.hand ?? new List<string>());
            ids.AddRange((side.lands ?? new List<TutorialLandSpec>()).Select(l => l?.card).Where(c => c != null));
            ids.AddRange((side.units ?? new List<TutorialUnitSpec>()).Select(u => u?.card).Where(c => c != null));
            ids.AddRange(ExileIdsOf(side));
            ids.AddRange(side.deck ?? new List<string>());
            return ids;
        }

        /// <summary>预置「墓地区/除外区」卡 id 读取口（2026-12-25 墓地整链移除）：优先新键 <see cref="TutorialSideState.exile"/>，
        /// 为 null 才回落旧键 <see cref="TutorialSideState.grave"/>——现有配置 100 处 `"grave": []` 全空，不要求批量改配置。</summary>
        public static List<string> ExileIdsOf(TutorialSideState side)
            => side == null ? new List<string>() : (side.exile ?? side.grave ?? new List<string>());
    }

    /// <summary>教学预设场面·单侧初始状态（缺省值=引擎常规开局口径）。</summary>
    [Serializable]
    public class TutorialSideState
    {
        /// <summary>生命（同时写上限，ResetVitals 口径）。缺省 30=GameCore.InitialLife。</summary>
        public int life = 30;

        /// <summary>生命上限（2026-10-20 祝福不回血根因修复）：声明 &gt;life=**带伤入场**（life/maxLife 分离）
        /// ——回复类原子的 Damaged 过滤只认 life&lt;max，纯 ResetVitals 恒满血会让治疗奖励零合法目标被拒
        ///（段七祝福+20 实测"效果无法执行: Heal"）。缺省 0=不分离（满血入场，现有配置零影响）。</summary>
        public int maxLife;

        /// <summary>已疲劳次数（缺省 0）。</summary>
        public int fatigue;

        /// <summary>地牌槽上限加值（2026-10-16 测试开局功能）：成长口径 LandCapBonus 直加——
        /// 自然曲线封顶外的增加走此口（入池闸/支付浓度/黑白生成钳随 GetLandCap 同步）。
        /// 缺省 0=现有教学配置零影响。</summary>
        public int landCapBonus;

        /// <summary>元素 bank（AvailableMana）[灰,红,蓝,绿,白,黑]，缺省全 0。</summary>
        public int[] bank;

        /// <summary>场上地牌（元素池）。</summary>
        public List<TutorialLandSpec> lands;

        /// <summary>场上单位。</summary>
        public List<TutorialUnitSpec> units;

        /// <summary>手牌卡 id 序。</summary>
        public List<string> hand;

        /// <summary>剩余牌库卡 id 序（牌库顶在前；不含手牌/场面上的卡）。</summary>
        public List<string> deck;

        /// <summary>除外区卡 id（2026-12-25 墓地整链移除：预置「墓地区」一律落 Zone.Exile）。</summary>
        public List<string> exile;

        /// <summary>旧键兼容（原「墓地卡 id」）：配置口径已改名 <see cref="exile"/>；本字段保留只为旧 JSON
        /// 可直接读入（全空），读取经 TutorialScenario.ExileIdsOf 回落，播种同样落除外区。</summary>
        public List<string> grave;
    }

    /// <summary>教学预设场面·地牌：指示物缺省按卡费用构成生成（AddCardToPool 口径）。</summary>
    [Serializable]
    public class TutorialLandSpec
    {
        public string card;

        /// <summary>是否已横置（本回合已产过元素）——地牌横置=资源机制，不受 2026-12-25 生物耗体规则影响。</summary>
        public bool tapped;

        /// <summary>已退役（2026-10-11 指示物删除）——保留字段兼容旧配置，读取忽略。</summary>
        public int tokens;

        /// <summary>锁定产色（"Red"/"Blue"/"Green"/"Gray"；空=缺省主色。2026-10-11：
        /// 原指示物颜色字段复用为锁色）。</summary>
        public string tokenType;

        /// <summary>已退役（2026-10-11：抉择卡按声明费用取色）——保留字段兼容旧配置，读取忽略。</summary>
        public int mode;
    }

    /// <summary>教学预设场面·单位：卡面原值入场（2026-10-17 考验真实白板卡定案：power/life 覆写口退役
    /// ——同属性生物共用一张真实卡，不再临时改数值）；x/z -1=按区域序列自动落格。</summary>
    [Serializable]
    public class TutorialUnitSpec
    {
        public string card;

        /// <summary>教学预设「已横置」=**力竭**（2026-12-25 横置改耗体：播种时把体力余额扣到 0——不可主动宣攻/
        /// 守卫/发动，受击仍反击；准备阶段照常恢复）。字段名保留兼容现有配置。</summary>
        public bool tapped;

        /// <summary>落位格 x（己方单位区列 1..7；-1=自动）。</summary>
        public int x = -1;

        /// <summary>落位格 z（P1 行 3/4、P2 行 2/1；-1=自动）。</summary>
        public int z = -1;

        /// <summary>开局携带的指示物（key=CounterRules 登记的 id，如 RushSickness；value=层数）。</summary>
        public List<TutorialCounterSpec> counters;

        /// <summary>预置规则光环（RuleAuraSystem 常量 id，如 "NoAttackAura"）：静默入场不走登场
        /// 效果，seeder 直接 RuleAuraSystem.Activate（载体=本卡）——预置仪典的正规等价路径。</summary>
        public string activateRuleAura;

        /// <summary>开局当前生命（0=满血）：用于吸血/系命/再生这类「已经受伤」的开局
        ///（2026-11-09 教学一·进阶）——入场后 SetLife 钳在 (0, 卡面最大生命) 区间。</summary>
        public int currentLife;
    }

    /// <summary>教学预设场面·指示物（key/层数；长档紊乱等层=剩余回合的计数指示物）。</summary>
    [Serializable]
    public class TutorialCounterSpec
    {
        public string key;
        public int value = 1;
    }

    /// <summary>
    /// 教学预设场面注入器（静默重建口径，2026-10-06）：在 InitGame(deferStart=true) 之后、
    /// StartGame 之前把场面写入核心——全部走 ZoneContainer.Add/Remove（不发区域事件、不清指示物，
    /// Zones「区域真源约定」认可的快照重建口径，禁用 Move）；战场单位补 RegisterCardTriggeredEffects
    /// （静默入场不接触发式）；地牌走 ElementPool.AddCardToPool 官方路径；单位显式落位走
    /// BoardState.PinCard 落位钉子（钉格优先、其余填空）。
    /// 时序契约：先 InitGame(双方全卡并集入牌库, lockDeckOrder, skipOpeningDraw, deferStart) →
    /// AttachBoard（棋盘在场才能钉格）→ 本 Apply → core.StartGame()。被 PrepareScenarioStart
    /// 跳过的推进量（地牌槽曲线/体力恢复）由本注入器显式预置（GlobalTurnIndex=startTurn）。
    /// </summary>
    public static class TutorialScenarioSeeder
    {
        /// <summary>把预设场面写入核心（StartGame 前调用；board=落位钉子宿主，null 时忽略显式落位）。
        /// 卡缺失/落位非法记 Warn 跳过，不炸局。
        /// deferTurnLedger（2026-12-01 教学一掷币前无回合定案）：true=不预置回合台账
        ///（GlobalTurnIndex/PersonalTurnIndex 保持 0——延迟期地牌上限=0，「投完硬币决定先后手之后
        /// 才开始回合」），起跳时 OnTurnStart 按 TurnNumber 自然抬升、终态与预置路径一致。
        /// 契约：defer 局场景不得预置地牌/入池元素（上限 0 会拒入池）——basics v5 从零教恒空场；
        /// ApplyRuntime 重铺路径对齐**当前**回合（引擎已 Running），恒不 defer。</summary>
        public static void Apply(GameCore core, TutorialScenario scenario, GameBoard.BoardState board = null,
            bool deferTurnLedger = false)
        {
            if (core == null || scenario == null) return;
            if (scenario.startTurn < 1) scenario.startTurn = 1;

            UniquifyDeckCardIds(core); // 同 id 多张 → 衍生物式实例 ID（SeedSide 取卡前定稿）
            SeedSide(core, core.Player1, scenario.player, scenario.startTurn, board, deferTurnLedger);
            SeedSide(core, core.Player2, scenario.ai, scenario.startTurn, board, deferTurnLedger);

            // 回合起跳预置在最后：StartGame→StartNewTurn 自增到 startTurn、跳准备阶段自动化落 Main
            var first = scenario.FirstIsPlayer1 ? core.Player1 : core.Player2;
            core.TurnEngine.PrepareScenarioStart(scenario.startTurn, first);
        }

        /// <summary>运行时归一注入（2026-10-16 教学一两段式·第二段「援军登场」）：对局进行中把局面
        /// 无视规则地重置成 scenario 口径——双方战场/地牌/手牌/牌库/墓地/除外全清（抹除原子同款
        /// 消失口径：容器直删+地牌出池+战场离场事件+CardMoveEvent To=None，不走死亡/换区结算）、
        /// 临时钱包清零、生命/疲劳按 scenario 重置；然后凭空造卡（CardCatalog 教学表→CardLoader）
        /// 入牌库，按 Apply 同款 SeedSide 静默铺场。回合不重置（对局继续，地牌曲线 GlobalTurnIndex
        /// 对齐当前全局回合）；技能卡（FieldZone）不动。调用方随后全量对账（Resync/RefreshField/RefreshFans）。</summary>
        public static void ApplyRuntime(GameCore core, TutorialScenario scenario, GameBoard.BoardState board = null)
        {
            if (core == null || scenario == null) return;

            ClearSide(core, core.Player1);
            ClearSide(core, core.Player2);

            // 凭空造卡：scenario 全部卡 id → CardData → Card 实例静默入牌库（SeedSide 从牌库取卡铺场）
            SpawnToDeck(core, core.Player1, scenario.player);
            SpawnToDeck(core, core.Player2, scenario.ai);

            UniquifyDeckCardIds(core); // 同 id 多张 → 衍生物式实例 ID（SeedSide 取卡前定稿）
            SeedSide(core, core.Player1, scenario.player, core.TurnEngine.TurnNumber, board);
            SeedSide(core, core.Player2, scenario.ai, core.TurnEngine.TurnNumber, board);
        }

        /// <summary>回合台账预置（2026-12-01 自 SeedSide 抽出单源——延迟起跳局起跳点复用）：
        /// 地牌槽曲线对齐（跳过的准备阶段本该推进 GlobalTurnIndex——预置后 AddCardToPool 的
        /// 上限校验〔2026-10-15 全局口径 CapAt(GlobalTurnIndex)〕才能按起跳回合放行对应张数，双方同步值）
        /// + 个人回合台账（纯观测，不参与上限）：起跳前已开始的回合数（P1 先手交替）
        /// P1=ceil((t-1)/2)、P2=floor((t-1)/2)。写入用 max 语义（OnTurnStart 同款）——重复调用幂等。
        /// 调用时机：立即起跳局=SeedSide 内（注入时）；延迟局=起跳点（BattleController 补跳口）。</summary>
        public static void SeedTurnLedger(GameCore core, int startTurn)
        {
            if (core == null) return;
            foreach (var owner in new[] { core.Player1, core.Player2 })
            {
                if (owner == null) continue;
                var pool = core.ElementPool.GetPool(owner);
                if (startTurn > pool.GlobalTurnIndex) pool.GlobalTurnIndex = startTurn;
                int personal = owner == core.Player1 ? (startTurn - 1 + 1) / 2 : (startTurn - 1) / 2;
                if (personal > pool.PersonalTurnIndex) pool.PersonalTurnIndex = personal;
            }
        }

        /// <summary>同 id 多张唯一化（2026-10-17 用户定案"相同 ID 直接用衍生物 ID"，先例
        /// SummonTokenHandler 实例 ID）：牌库内同一 id 出现多次时，第 2 张起实例 ID 改写为
        /// `id#N`——实例 ID 全局唯一，aiScript 可精确引用每一只（无需运行时挑选），也避免
        /// TextChangeLayer 同 ID 互覆。序按「P1 牌库序 → P2 牌库序」分配（牌库序=配置
        /// DeckIdsOf 序，确定性可写进配置）；首张保留裸 id。必须在 SeedSide 取卡前调用。</summary>
        private static void UniquifyDeckCardIds(GameCore core)
        {
            var seen = new Dictionary<string, int>();
            foreach (var owner in new[] { core.Player1, core.Player2 })
            {
                foreach (var card in core.ZoneManager.GetCards(owner, Zone.Deck) ?? new List<Card>())
                {
                    if (card == null || string.IsNullOrEmpty(card.ID)) continue;
                    seen.TryGetValue(card.ID, out int n);
                    n++;
                    seen[card.ID] = n;
                    if (n >= 2) card.ID = $"{card.ID}#{n}";
                }
            }
        }

        /// <summary>一侧局面归零（抹除原子消失口径：不发死亡事件、不走换区清理——指示物随卡实例
        /// 一起废弃；战场单位补 CardLeaveBattlefieldEvent + CardMoveEvent To=None 供视图/守卫链收口）。</summary>
        private static void ClearSide(GameCore core, Player owner)
        {
            if (core == null || owner == null) return;
            var container = core.ZoneManager?.GetZoneContainer(owner);
            if (container == null) return;

            foreach (var zone in new[] { Zone.Battlefield, Zone.ElementPool, Zone.Hand, Zone.Deck, Zone.Exile })
            {
                var cards = core.ZoneManager.GetCards(owner, zone) ?? new List<Card>(); // GetCards=副本，遍历安全
                foreach (var card in cards)
                {
                    if (card == null) continue;
                    if (zone == Zone.ElementPool)
                        core.ElementPool.RemoveCardFromPool(card, owner); // 余量写回卡+清池内记录（官方出池口）
                    container.Remove(card, zone);
                    if (zone == Zone.Battlefield)
                    {
                        card.IsAlive = false;
                        core.PublishEvent(new CardLeaveBattlefieldEvent
                        {
                            Card = card,
                            Controller = owner,
                            Destination = Zone.None,
                        });
                    }
                    core.PublishEvent(new CardMoveEvent
                    {
                        MovedCard = card,
                        From = zone,
                        To = Zone.None,
                        Controller = owner,
                    });
                }
            }

            // 临时钱包清零（回合末清空同款——归一口径不留余额；枚举全遍历四色——Any 彩 2026-12-25 已删）
            var pool = core.ElementPool.GetPool(owner);
            if (pool != null)
                foreach (ManaType t in System.Enum.GetValues(typeof(ManaType)))
                    pool.TempElements[t] = 0;
        }

        /// <summary>凭空造卡入牌库：教学表按 id 取 CardData（缺失 Warn 跳过），CardLoader.BuildDeck
        /// 造 Card 实例（同 InitGame 口径），静默 Add 到牌库底（SeedSide 随后按 id 取出分配）。</summary>
        private static void SpawnToDeck(GameCore core, Player owner, TutorialSideState side)
        {
            var container = core.ZoneManager.GetZoneContainer(owner);
            foreach (var id in TutorialScenario.DeckIdsOf(side))
            {
                if (string.IsNullOrEmpty(id)) continue;
                var data = CardCatalog.GetById(id);
                if (data == null)
                {
                    TideLog.Warn($"[TutorialScenarioSeeder] 运行时造卡失败（卡表无此 id）：{id}（跳过）");
                    continue;
                }
                var cards = CardLoader.BuildDeck(new List<CardData> { data }, 1);
                foreach (var card in cards ?? new List<Card>())
                {
                    card.SetController(owner);
                    container.Add(card, Zone.Deck);
                }
            }
        }

        private static void SeedSide(GameCore core, Player owner, TutorialSideState side,
            int startTurn, GameBoard.BoardState board, bool deferTurnLedger = false)
        {
            var pool = core.ElementPool.GetPool(owner);
            if (!deferTurnLedger)
                SeedTurnLedger(core, startTurn);
            // deferTurnLedger=true（延迟起跳局）：两本台账保持 0——**起跳点**由调用方补调
            // SeedTurnLedger 对齐（PrepareScenarioStart 的跳过闸把 RunStandbyAutomation 整段跳过，
            // ElementPool.OnTurnStart 不跑——起跳不会自然推进，预置必须存在、只是时机挪到起跳）。

            if (side == null) return;

            // 地牌槽上限加值（2026-10-16 测试开局功能）：成长同口径直加——
            // 先于地牌入池应用，AddCardToPool 的上限校验按加值后的 GetLandCap 放行
            if (side.landCapBonus > 0)
                pool.LandCapBonus += side.landCapBonus;

            // 生命播种（2026-10-20 受伤态支持）：声明 maxLife>life=带伤入场（life/maxLife 分离）——
            // 回复类原子的 Damaged 过滤只认 life<max（段七祝福+20 根因）；未声明=满血（原口径）
            int seedLife = side.life > 0 ? side.life : GameCore.InitialLife;
            if (side.maxLife > seedLife)
            {
                owner.ResetVitals(side.maxLife);
                owner.Life = seedLife;
            }
            else
            {
                owner.ResetVitals(seedLife);
            }
            owner.FatigueCount = side.fatigue > 0 ? side.fatigue : 0;

            if (side.bank != null)
            {
                // 2026-10-11 现取现用：bank 字段预置临时钱包（效果授予元素——回合末清空）
                for (int i = 0; i < side.bank.Length && i < 6; i++)
                    pool.TempElements[(ManaType)i] = side.bank[i];
            }

            var container = core.ZoneManager.GetZoneContainer(owner);

            // 除外区（原「墓地」——2026-12-25 墓地整链移除，预置一律落 Zone.Exile）→ 手牌（顺序=配置序）
            MoveByIds(core, container, owner, TutorialScenario.ExileIdsOf(side), Zone.Exile, "除外区");
            MoveByIds(core, container, owner, side.hand, Zone.Hand, "手牌");

            // 单位（配置序入场；显式落位经 BoardState 落位钉子——钉格优先、其余按列表序填空）
            foreach (var unit in side.units ?? new List<TutorialUnitSpec>())
            {
                if (unit == null || string.IsNullOrEmpty(unit.card)) continue;
                var card = TakeFromDeck(core, container, owner, unit.card);
                if (card == null)
                {
                    TideLog.Warn($"[TutorialScenarioSeeder] {owner?.Name} 单位卡不在牌库：{unit.card}（跳过）");
                    continue;
                }
                card.SetController(owner);
                container.Add(card, Zone.Battlefield);
                // 印刷关键词补齐（2026-10-19 实测根因）：静默播种不走 TryMoveToBattlefield 统一出口，
                // 卡面关键词的差集补齐/指示物化补层（潜行 1 层等）从不发生——教学二潜行者可被效果
                // 指名、不朽卫士无「不灭」。官方入场口同款显式补调；无卡面关键词零开销直返。
                CardCore.Attribute.KeywordRules.RefreshPrintedKeywordsOnEntry(card);
                // 守护（2026-11-05 简化定案）：固定保护己方角色、关键词在场即生效——静默播种
                // 无需任何补调（旧配对制的弹选补调已随配对表退役）。
                // 教学预设「已横置」=力竭：体力余额扣到 0（Card.Tap 已随 2026-12-25 横置改耗体删除）。
                // SpendStamina 走官方口（发 StaminaSpentEvent，OnTap 时点钩子可见）；刚播种单位 IsAlive=true
                // 且无冻结，CanAct 必过；体力上限 0 的卡（非生物）不可力竭，调用无效果。
                if (unit.tapped) card.SpendStamina(card.GetStamina(), "教学预设力竭");
                // 带伤开局（2026-11-09 教学一·进阶）：currentLife 钳在 (0, 卡面最大生命)——
                // 满血/越界不写（卡面原值口径不变）；须在关键词补齐后（光环改最大生命的情形取活值）。
                if (unit.currentLife > 0 && unit.currentLife < card.GetMaxLife())
                    card.SetLife(unit.currentLife);
                GameActions.RegisterCardTriggeredEffects(core, card, owner); // 静默入场不接触发式，显式补
                foreach (var counter in unit.counters ?? new List<TutorialCounterSpec>())
                {
                    if (counter == null || string.IsNullOrEmpty(counter.key) || counter.value == 0) continue;
                    card.AddCounters(counter.key, counter.value, owner);
                }
                // 倒计时入场挂层（2026-11-08）：静默播种不走入场统一出口，OnEnterBattlefield 不触发
                // ——官方入场口同款显式补调（同 RefreshPrintedKeywordsOnEntry 先例）。不补则计数 0
                // 起步，首个准备阶段 tick 误走「沉睡解除补发」兜底（重挂满值+立即发奖）。
                // 预置 counters 已给 Countdown 的场景（自由分支场景①②⑪）本口跳过，行为不变。
                BranchEngines.ArmCountdownOnEnter(card);
                if (!string.IsNullOrEmpty(unit.activateRuleAura))
                    RuleAuraSystem.Activate(unit.activateRuleAura, card, owner); // 预置仪典：静默入场不走登场效果，直接投放
                if (board != null && (unit.x >= 0 || unit.z >= 0))
                {
                    if (IsUnitCell(owner, unit.x, unit.z))
                        board.PinCard(card, unit.x, unit.z);
                    else
                        TideLog.Warn($"[TutorialScenarioSeeder] {owner?.Name} 单位 {unit.card} 落位 ({unit.x},{unit.z}) 不在己方单位区——按自动落位");
                }
            }

            // 地牌（官方入池路径：资格/各自上限；锁色随 tokenType 覆写、横置态随后覆写——
            // 2026-10-11 锁色定案：无指示物，tokenType=锁定产色、tokens 字段退役忽略）
            foreach (var land in side.lands ?? new List<TutorialLandSpec>())
            {
                if (land == null || string.IsNullOrEmpty(land.card)) continue;
                var card = TakeFromDeck(core, container, owner, land.card);
                if (card == null)
                {
                    TideLog.Warn($"[TutorialScenarioSeeder] {owner?.Name} 地牌卡不在牌库：{land.card}（跳过）");
                    continue;
                }
                card.SetController(owner);
                ManaType? lockColor = string.IsNullOrEmpty(land.tokenType)
                    ? (ManaType?)null
                    : ParseMana(land.tokenType);
                if (!core.ElementPool.AddCardToPool(card, owner, lockColor))
                {
                    TideLog.Warn($"[TutorialScenarioSeeder] {land.card} 入元素池被拒（上限/资格）——退回牌库底");
                    container.Add(card, Zone.Deck);
                    continue;
                }
                container.Add(card, Zone.ElementPool);
                core.ElementPool.PublishPoolAdd(card, owner);
                var pooled = pool.PooledCards.FirstOrDefault(pc => pc.SourceCard == card);
                if (pooled != null)
                    pooled.IsTapped = land.tapped;
            }
        }

        /// <summary>按 id 序列从牌库取卡静默放入目标区（缺失 id 记 Warn 跳过）。</summary>
        private static void MoveByIds(GameCore core, ZoneContainer container, Player owner,
            List<string> ids, Zone target, string label)
        {
            foreach (var id in ids ?? new List<string>())
            {
                var card = TakeFromDeck(core, container, owner, id);
                if (card == null)
                {
                    TideLog.Warn($"[TutorialScenarioSeeder] {owner?.Name} {label}卡不在牌库：{id}（跳过）");
                    continue;
                }
                container.Add(card, target);
            }
        }

        /// <summary>从牌库取一张卡（模板 id 引用：命中裸 id 或其衍生物实例 `id#N`——同 id 多张经
        /// UniquifyDeckCardIds 唯一化后，逐条引用同一模板 id 依次取到不同实例；找不到返回 null）。</summary>
        private static Card TakeFromDeck(GameCore core, ZoneContainer container, Player owner, string cardId)
        {
            var card = (core.ZoneManager.GetCards(owner, Zone.Deck) ?? new List<Card>())
                .FirstOrDefault(c => c.ID == cardId
                    || (c.ID != null && c.ID.StartsWith(cardId + "#", StringComparison.Ordinal)));
            if (card != null)
            {
                container.Remove(card, Zone.Deck);
                return card;
            }

            // 2026-11-18：衍生物模板开局被 InitGame 摘到 Extra 额外区——场景显式写在 units 的
            // 衍生物卡（如蓝充盈的潮痕碑）从 Extra 取，不再因不在牌库而静默跳过。
            var extra = (core.ZoneManager.GetCards(owner, Zone.Extra) ?? new List<Card>())
                .FirstOrDefault(c => c.ID == cardId
                    || (c.ID != null && c.ID.StartsWith(cardId + "#", StringComparison.Ordinal)));
            if (extra != null)
                container.Remove(extra, Zone.Extra);
            return extra;
        }

        /// <summary>显式落位格是否在该玩家的单位区格集内（P1 行 1/2、P2 行 4/5；2026-10-29 P11
        /// 盘面重塑后口径——近中线行 4 格、近己方行 5 格，配置钉随盘形同步改）。</summary>
        private static bool IsUnitCell(Player owner, int x, int z)
        {
            var cells = BoardLayout.UnitCells(owner == GameCore.Instance.Player1 ? 0 : 1);
            foreach (var c in cells)
                if (c.x == x && c.z == z)
                    return true;
            return false;
        }

        private static ManaType ParseMana(string tokenType)
        {
            return Enum.TryParse<ManaType>(tokenType, true, out var type) ? type : ManaType.Gray;
        }
    }
}
