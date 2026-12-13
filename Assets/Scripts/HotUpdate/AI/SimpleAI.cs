using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.AI.NeuralEnv; // S3-2（2026-11-26 二期）：脚本 BC 拦截录制（ScriptBcRecorder；未启用=零开销）
using CardCore.Attribute;

namespace SynergyUI
{
    /// <summary>
    /// 通用脚本 AI（卡组无关，一期：动作耗尽）。策略模式（2026-09-21）：决策偏好经 AiStrategy 注入——
    /// 缺省 GeneralAiStrategy = 本类原通用行为；红快攻/绿慢速/蓝控制见 AiStrategy 派生。
    /// 每回合穷举可用动作并执行，直到无进展——费用花完、手牌打空、无可攻击单位、无可发动效果。
    /// 所有动作都走 GameActions / BattleController 既有入口；可行性由引擎校验（失败即静默跳过，卡留手不付费）。
    /// 清理对手场面作为通用目标偏好（非针对特定卡组）：攻击按解场收益决策（2026-11-01）——
    /// 单位价值=(攻+血)/2、攻击成本按 1 费，收益 &gt; 0 的换子无条件做；不赚再按策略倾向分化
    /// （红=打脸 / 绿=留守卫 / 蓝=看情况）。有害类原子的目标也优先对方单位
    /// （威胁降序——解场优先，2026-09-13 用户裁决）、有益类优先己方；无偏好回落引擎自动解析（targets=null）。
    /// 当前回合玩家即可驱动（AI 对 AI 验证用；BattleScreen 仍只对 P2 调用）。
    /// </summary>
    public sealed class SimpleAI : IAiTurnDriver
    {
        private const int MaxActionRounds = 64;   // 动作耗尽循环硬上限（保险，防效果自我循环）
        private const int MaxSettleAttempts = 32; // 排干栈重试上限（保险）

        /// <summary>人机对局最小动作间隔（毫秒）——表现层演完后的人为节拍下限，
        /// 保证出牌类瞬时动作（无长动画）也有可读节奏。只作用于注入了 PacingWait 的驱动。
        /// 2026-10-16 用户定案：AI 每个操作给 1 秒表演时间（400→1000）。</summary>
        private const int PacingMinimumMs = 1000;

        /// <summary>出牌舞台时长（毫秒，2026-10-16 用户定案）：声明成功后先亮
        /// （UI 层出左上角卡面+指向箭头）这么久再结算。只作用于注入了 PacingWait 的驱动。</summary>
        private const int CastStageMs = 1000;

        private readonly AiStrategy _strategy;

        /// <summary>当回合棋盘（阶段5 2026-11-15 审计 §2.1）：TakeTurnAsync 入口赋值——
        /// AI 出永久物时按策略 PickPlaceCell 钉格（默认首空格=原 first-free 同序）；
        /// 无棋盘（旧探针/部分无头局）=null 自然跳过钉格。</summary>
        private GameBoard.BoardState _board;

        /// <summary>注入策略（null=通用 GeneralAiStrategy，行为与策略化之前完全一致）。</summary>
        public SimpleAI(AiStrategy strategy = null) => _strategy = strategy ?? AiStrategy.General;

        /// <summary>注入策略只读口（2026-11-02 响应窗任务A）：BattleController/AiBattleDriver 开局
        /// 把驱动策略按玩家登记进 AiStrategyRegistry（响应窗按玩家查表决策）。</summary>
        public AiStrategy Strategy => _strategy;

        /// <summary>人机对局节奏（2026-10-14 用户定案）：非 null=电脑每个动作后等表现层把
        /// 当前这一件事演完（回调内部=等 BattleFieldView 视觉在途门归零）+ 最小间隔拍——
        /// 人类可逐步看清电脑操作。null=全速（AI-vs-AI/无头——完全不管渲染层）。
        /// 双人对局无 AI 不涉及。由 BattleScreen 在人类在场的分支注入。</summary>
        public Func<Cysharp.Threading.Tasks.UniTask> PacingWait { get; set; }

        /// <summary>出牌舞台开演回调（2026-10-16 人机节奏）：声明成功后、舞台等待前调用——
        /// UI 层亮出对手所出的卡（左上角卡面）与指向目标的箭头。参数=所出卡+声明期已选目标
        /// （targets 可能 null/空=无指向）。与 PacingWait 同批注入；null（无头/AI 互打）=无 UI 舞台。</summary>
        public Action<Card, List<Entity>> OnCastStaged;

        /// <summary>出牌舞台收幕回调：舞台等待结束（结算前）调用——UI 层隐藏卡面/箭头渐隐。</summary>
        public Action OnCastStageEnd;

        /// <summary>节奏等待：等门放行 + 最小动作间隔（未注入 PacingWait 时同步直通，
        /// 无头 TakeTurn 同步路径不受影响）。Delay 分流：Unity=UniTask.Delay（player loop 计时）；
        /// netstandard（TideServer deckstats 编译）无 Delay 成员——Task.Delay 等价，且该分支
        /// 仅在 PacingWait 非空（人类在场局）才可达，无头恒不走。</summary>
        private async Cysharp.Threading.Tasks.UniTask PaceAsync()
        {
            var wait = PacingWait;
            if (wait == null) return;
            await wait();
#if UNITY_EDITOR || UNITY_2020_1_OR_NEWER
            await Cysharp.Threading.Tasks.UniTask.Delay(PacingMinimumMs);
#else
            await System.Threading.Tasks.Task.Delay(PacingMinimumMs);
#endif
        }

        /// <summary>舞台保持原语：PresentationHold 拦住帧泵自动双 Pass（GameLoopController
        /// .ProcessPriority 无候选即抢先结算——裸等会被它下一帧排干），等视觉在途 + CastStageMs。
        /// 先 hold 再等：结算时序与旧同帧排干完全一致（触发式仍随排干一起落）。
        /// 未注入 PacingWait 同步直通；finally 保证终局/异常不漏还原。
        /// 2026-10-19 改引用计数口：结算事件会让逆结算回放导演也持有闸，bool 直写会互清。</summary>
        private async Cysharp.Threading.Tasks.UniTask StageHoldAsync(GameCore core)
        {
            var wait = PacingWait;
            if (wait == null) return;
            core.AcquirePresentationHold();
            try
            {
                await wait();
#if UNITY_EDITOR || UNITY_2020_1_OR_NEWER
                await Cysharp.Threading.Tasks.UniTask.Delay(CastStageMs);
#else
                await System.Threading.Tasks.Task.Delay(CastStageMs); // 同 PaceAsync：无头不可达
#endif
            }
            finally { core.ReleasePresentationHold(); }
        }

        /// <summary>出牌舞台总装（2026-10-16 用户定案）：声明成功 → UI 亮卡面/箭头（OnCastStaged）
        /// → hold+等待 CastStageMs → 收幕（OnCastStageEnd）→ 调用方再 SettleStack 结算。
        /// 无头/AI 互打（无 PacingWait）零舞台零等待，与旧同帧结算一致。</summary>
        private async Cysharp.Threading.Tasks.UniTask StageCastAsync(GameCore core, Card card, List<Entity> targets)
        {
            if (PacingWait == null) return;
            OnCastStaged?.Invoke(card, targets);
            try { await StageHoldAsync(core); }
            finally { OnCastStageEnd?.Invoke(); }
        }

        /// <summary>有害原子判定（G6 收口 2026-11-08 数据驱动化）：类型集 ∪ **参照族负极性**
        ///（ReferenceAxis≠null ∧ Polarity<0——分段原子中的直伤（活体炸弹/护盾猛击等）入此臂，
        /// 不再按枚举点名——参照族信号=表行 RefDomain 列，G0 落位）。</summary>
        private static bool IsHarmfulAtom(CardCore.AtomicEffectInstance atom)
            => atom != null && (HarmfulAtoms.Contains(atom.Type)
                || (atom.ReferenceAxis != null && atom.Polarity < 0f));

        /// <summary>有益原子判定（同上）：类型集 ∪ 参照族正极性（参照贴附增益——护甲类）。</summary>
        private static bool IsBeneficialAtom(CardCore.AtomicEffectInstance atom)
            => atom != null && (BeneficialAtoms.Contains(atom.Type)
                || (atom.ReferenceAxis != null && atom.Polarity > 0f));

        /// <summary>有害类原子：目标偏好对方单位 &gt; 对方玩家（解场优先——2026-09-13 用户裁决，原削血优先反转）</summary>
        private static readonly HashSet<AtomicEffectType> HarmfulAtoms = new HashSet<AtomicEffectType>
        {
            // 伤害族（解场优先——穿透档已删 2026-10-31）
            AtomicEffectType.DealDamage, AtomicEffectType.DealCombatDamage, AtomicEffectType.LifeLoss,
            AtomicEffectType.DrainLife,
            // 参照族直伤不在此列（G6 收口 2026-11-08）：走 IsHarmfulAtom 的 ReferenceAxis×负极性
            // 数据臂——分段原子（活体炸弹/护盾猛击等）不再按枚举点名
            // 指示物妨害族（毒素：回合末持续毒伤；易损：受伤+1/层；剧毒已转关键词 GrantVenom）
            AtomicEffectType.GrantVenom, AtomicEffectType.AddToxin, AtomicEffectType.AddVulnerable,
            // 单向属性削弱（攻击力/生命值/费用增加四色——目标偏好对方；属性±1/+1 2026-11-02 删）
            AtomicEffectType.AddPowerDown, AtomicEffectType.AddLifeDown,
            AtomicEffectType.AddCostUpGray, AtomicEffectType.AddCostUpRed,
            AtomicEffectType.AddCostUpBlue, AtomicEffectType.AddCostUpGreen,
            AtomicEffectType.Weaken, AtomicEffectType.RushSickness,
            // 破坏/移除族
            AtomicEffectType.Exile, AtomicEffectType.DiscardCard, AtomicEffectType.MillCard,
            AtomicEffectType.BounceToTop, AtomicEffectType.BounceToBottom,
            AtomicEffectType.Smash, // 摧毁：打对方地牌（无生命值单位）
            AtomicEffectType.SealUnit, // 封印：对方单位封为对手地牌（解场；域=敌方带费生物，滤口已收窄）
            // 死亡原子族（牺牲目标己方友军，目标偏好对该原子无实际影响；湮灭已删 2026-10-13）
            AtomicEffectType.Sacrifice, AtomicEffectType.Devour,
            // 妨碍/压制族
            AtomicEffectType.Tap, AtomicEffectType.Freeze, AtomicEffectType.Silence,
            AtomicEffectType.Purify, AtomicEffectType.AddNullify,
            // 两层无效（2026-10-04 定案 → 12-02 重定：发动无效=发动已宣言、只跳过付费与结算 / 效果无效=扣费照付）
            AtomicEffectType.NegateEffect, AtomicEffectType.NegateActivation,
            // 夺取控制族
            AtomicEffectType.GainControl,
        };

        /// <summary>有益类原子：目标偏好己方单位 &gt; 己方玩家</summary>
        private static readonly HashSet<AtomicEffectType> BeneficialAtoms = new HashSet<AtomicEffectType>
        {
            // 治疗恢复族
            AtomicEffectType.Heal,
            AtomicEffectType.ReturnToHand, AtomicEffectType.SummonToken,
            AtomicEffectType.ReturnFromGraveyard, AtomicEffectType.RecoverToHand,
            // 资源族（2026-10-11：Mine 已删；2026-10-23：Photosynthesis 已换 GainAnyElement——
            // 后者 2026-11-09 亦删，彩元素产出归牺牲族）
            AtomicEffectType.Untap, AtomicEffectType.AddArmor, AtomicEffectType.AddTempArmor, // 临时护甲（2026-12-03）同护甲归有益
            // 参照族增益不在此列（G6 收口 2026-11-08）：走 IsBeneficialAtom 的 ReferenceAxis×正极性
            // 数据臂（参照贴附类——活体护甲等）
            // 强化族（GrantX 关键词与数值强化；单向属性增益——攻击力/生命值/±1/费用减少）
            AtomicEffectType.ModifyPower, AtomicEffectType.ModifyLife,
            // 设置系复活（2026-09-09 三轨制重建）——有益直改
            AtomicEffectType.SetPower, AtomicEffectType.SetLife, AtomicEffectType.SetCost,
            AtomicEffectType.AddPowerUp, AtomicEffectType.AddLifeUp,
            AtomicEffectType.AddCostDownGray, AtomicEffectType.AddCostDownRed,
            AtomicEffectType.AddCostDownBlue, AtomicEffectType.AddCostDownGreen,
            AtomicEffectType.Inspire,
            AtomicEffectType.GrantDoubleStrike,
            AtomicEffectType.GrantSpellShield,
            AtomicEffectType.GrantLifesteal,
            AtomicEffectType.GrantStealth, AtomicEffectType.GrantConcealed, AtomicEffectType.GrantTaunt,
            AtomicEffectType.GrantDivineShield, AtomicEffectType.GrantOverwhelm, AtomicEffectType.GrantToughness,
            AtomicEffectType.GrantRetaliation,
            AtomicEffectType.GrantFirstStrike,
            AtomicEffectType.GrantVigilance, AtomicEffectType.GrantRegeneration,
            AtomicEffectType.GrantReborn, AtomicEffectType.GrantIndestructible,
            AtomicEffectType.GrantLifelink,
            AtomicEffectType.DiscoverCard, AtomicEffectType.GrantGuardian,
            // 展开族
            AtomicEffectType.TakeExtraTurn,
        };

        /// <summary>同步入口（纯 AI 对局/无头：无人类响应者，全链同步完成）。</summary>
        public void TakeTurn(BattleController ctrl)
            => TakeTurnAsync(ctrl).GetAwaiter().GetResult();

        /// <summary>异步入口（UI 对局：战斗窗口可暂停等人类响应弹窗）。</summary>
        public async Cysharp.Threading.Tasks.UniTask TakeTurnAsync(BattleController ctrl)
        {
            var core = ctrl.Core;
            var me = ctrl.TurnPlayer;
            if (core == null || me == null || me != core.TurnEngine.TurnPlayer) return;
            _board = ctrl.Board; // 阶段5：本回合棋盘（可能为 null——无棋盘局跳过落格）

            // 操控回合锁短路（2026-11-30）：被操控回合木桩化——排干在途栈（双 Pass 自动拒绝
            // 连锁）后直接结束回合（镜像 PassiveDummyAi）。下述动作链全会被 GameActions 锁闸
            // 拒绝（RejectIfTurnLocked），短路避免逐动作空转；无头/AI 互打局不依赖帧泵自动结束。
            if (core.TurnEngine.IsCurrentTurnLocked)
            {
                GameActions.DrainStack(core, 64);
                if (!core.IsGameOver)
                    GameActions.EndTurn(core, me);
                return;
            }

            // AI 目标排序钩子（2026-11-01）：本回合的自动目标选择按策略排序
            //（解横置选最高攻 / 代价选低攻或已横置 / 加攻集中同一生物——红快攻专用；
            // 代价候选>1 的对手选择段先经 AiStrategy.DispatchOrder 按对手视角重排，2026-11-02）。
            // 不还原：AI 轮次串行，下一回合由下一个 AI 覆盖；人类 chooser 不走该分支。
            TargetSelectionService.AiOrder = req => AiStrategy.DispatchOrder(_strategy, core, req?.Chooser ?? me, req);

            // 0. 准备阶段：跳过产元素阶段进入主阶段
            GameActions.SkipElementPool(core, me);

            // 1. 资源准备：补地到槽上限（费用最高的生物优先——打不出的当地产元素）。
            //    2026-10-11 现取现用：无回合初横置步骤——付费时系统按账单自动横置。
            PlayLands(core, me);

            // 1.5 先手一波（2026-11-04 交替定案）：策略要求时，先用**现成单位**打一轮，再进入出牌循环。
            //   旧结构=「铺满→打」，对手一张 AOE/回应费就能把整回合的量一波清掉（一点伤害打不出）；
            //   打成「打—铺—打」后，对手的回应费只能吃掉第一波，后续铺场照样出手。
            //   门槛在策略侧（默认关）——只有战斗前置更划算的局面才开。
            if (!core.IsGameOver && _strategy.WantEarlyCombat(core, me))
            {
                await DoCombatAsync(core, me);
                if (core.IsGameOver) { SettleStack(core); return; }
            }

            // 2. 动作耗尽主循环：各类动作每轮各试一遍（非短路 |），任一成功即继续轮询；
            //    出口 = 无进展：费用花完 / 手牌打空 / 无可发动效果
            for (int i = 0; i < MaxActionRounds && !core.IsGameOver; i++)
            {
                // 2026-11-14 用户定案：6 费前**先补满地再出牌**（策略钩子；默认 false 行为不变）
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_LOOP") == "1")
                    Console.WriteLine($"[dbg-loop] T{core.TurnEngine.TurnNumber} round={i} pool={core.ElementPool.GetPooledCards(me).Count()} topUp={_strategy.WantsLandTopUp(core, me)}");
                if (_strategy.WantsLandTopUp(core, me)) PlayLands(core, me);
                // 出牌/技能源已 async 化（含出牌舞台等待）；`|` 非短路——每轮仍全试一遍再判进展
                //（墓地出牌臂已随 2026-10-30 归土改版整删——归土=回合末自动复活，无 AI 动作位）
                // 2026-11-01：绿套·成长期技能先于出牌（策略钩子 SkillBeforeCards）——1 费回春藤
                // 会把绿地花光，技能（绿 3）就发不动了。
                bool progress = DrainVoluntaryQueue(core)
                              | await ActivateBattlefieldAbilitiesAsync(core, me);
                progress |= _strategy.SkillBeforeCards(core, me)
                    ? (await UseHeroSkillAsync(core, me) | await PlayBestAffordableCardAsync(core, me))
                    : (await PlayBestAffordableCardAsync(core, me) | await UseHeroSkillAsync(core, me));
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_LOOP") == "1")
                    Console.WriteLine($"[dbg-loop] T{core.TurnEngine.TurnNumber} round={i} progress={progress} pool={core.ElementPool.GetPooledCards(me).Count()}");
                if (!progress) break;
                // 阶段2（2026-11-15 A0）：本轮上栈动作（待发自愿/场上主动）给人响应窗后再进下一轮
                await SettleAfterAiActionAsync(core, me);
                await PaceAsync(); // 人机节奏：本轮动作落地后等表现层演完再做下一个动作
            }

            // 2.5 充能已删除（2026-11-15 彻底删除充能机制）

            // 3. 战前排干栈：让本回合发动/触发的效果先落地（增益类才影响攻击结算）
            SettleStack(core);

            // 4. 战斗（2026-09-16 逐攻击开窗）：每次宣言→响应窗口（人类对手=发动弹窗）→结算→下一攻
            if (!core.IsGameOver)
                await DoCombatAsync(core, me);

            // 4.4 战后收尾（2026-11-30 红预组改版）：生物攻击完成后，策略要求时进入「收尾」循环
            //     ——红=补 0–2 块计划内新地后打出最后 5 点血偿。放在激励之前：避免激励把收尾
            //     要用的 1 红花掉。默认策略 WantsPostCombatFinisher=false，其余套牌零变化。
            //     循环最多 4 轮（够 2 块地 + 出牌）；铺地/出牌均走既有 PlayLands/出牌管线
            //     （ShouldLand/WantLand/ShouldHold 在收尾态由策略收窄到计划内动作）。
            if (!core.IsGameOver
                && _strategy.WantsPostCombatFinisher(core, me)
                && _strategy.BeginPostCombatFinisher(core, me))
            {
                try
                {
                    for (int round = 0; round < 4 && !core.IsGameOver; round++)
                    {
                        bool landProgress = false;
                        if (_strategy.WantsLandTopUp(core, me))
                        {
                            int before = core.ElementPool.GetPooledCards(me)?.Count ?? 0;
                            PlayLands(core, me);
                            int after = core.ElementPool.GetPooledCards(me)?.Count ?? 0;
                            landProgress = after > before;
                        }
                        bool cardProgress = await PlayBestAffordableCardAsync(core, me);
                        if (!landProgress && !cardProgress) break;
                        await SettleAfterAiActionAsync(core, me);
                        await PaceAsync();
                    }
                    SettleStack(core);
                }
                finally
                {
                    _strategy.EndPostCombatFinisher(core, me);
                }
            }

            // 4.5 战斗间再动（2026-09-21 激励时机修复 + 2026-11-01 技能优先）：
            //     先发动英雄技能（红=重整：解最高攻攻击者的横置，立刻再打一波），再补牌
            //     （激励/火灵等只有在攻击者横置后才有候选）；随后第二波攻击让解横置者再动一次。
            if (!core.IsGameOver)
            {
                bool actedAfterCombat = await UseHeroSkillAsync(core, me);
                // 2026-11-15（用户口径）：技能发动成功后**回到主循环**——绿套 T3/T5 是
                // 「牺牲 → 立刻补地 → 回收」，旧的「只补 3 张牌、不补地」会让回收永远差 1 费。
                if (actedAfterCombat)
                {
                    for (int round = 0; round < MaxActionRounds && !core.IsGameOver; round++)
                    {
                        if (_strategy.WantsLandTopUp(core, me)) PlayLands(core, me);
                        bool progress = DrainVoluntaryQueue(core) | await ActivateBattlefieldAbilitiesAsync(core, me);
                        progress |= _strategy.SkillBeforeCards(core, me)
                            ? (await UseHeroSkillAsync(core, me) | await PlayBestAffordableCardAsync(core, me))
                            : (await PlayBestAffordableCardAsync(core, me) | await UseHeroSkillAsync(core, me));
                        if (!progress) break;
                        await SettleAfterAiActionAsync(core, me); // 阶段2：同主循环（A0）
                        await PaceAsync();
                    }
                }
                if (actedAfterCombat)
                    await DoCombatAsync(core, me);
            }

            // 5. 收尾：排干栈（栈未空时 EndTurn 会被栈空守卫静默拒绝）→ 结束回合。
            //    游戏已结束则不再 EndTurn（避免"★ 游戏结束"之后又出现阶段推进）
            SettleStack(core);
            if (!core.IsGameOver)
            {
                var __bc = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                bool __ok = GameActions.EndTurn(core, me);
                ScriptBcRecorder.CommitEndTurn(__bc, me, __ok);
            }
        }

        // ======================================== 资源准备 ========================================

        /// <summary>
        /// 补地（定案策略）：只放"暂时打不出来"的生物（能付起的留手打出）——
        /// 付不起的里挑总费用最高的先放：作为地牌持续产元素（2026-10-11 锁色定案：不耗竭，
        /// 缺省锁主色）。全部付得起时不放（保护手里的关键词/高费随从上场面）。
        /// 地牌资格（正式三型，非衍生物/临时卡）由引擎权威校验，此处预检跳过无效尝试。
        /// </summary>
        private void PlayLands(GameCore core, Player me)
        {
            var lands = (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>())
                .Where(c => !core.StackEngine.IsPendingCast(c)) // S3b：剔施放中的卡
                .Where(c => ElementPoolSystem.CanPlaceAsLand(c)) // 2026-11-17 唯一判定口（非抉择/非0费/有产色）
                .ToList();
            // 打不出的卡按策略地牌优先级排序（红：血偿等直伤打不出去时直接当地占坑；
            // 默认=总费用降序——原口径；绿：WantLand 可主动把付得起的牌也铺下去凑色）。
            var unaffordable = lands
                                    .Where(c => !CanPlayCard(core, me, c, Zone.Hand)
                                                || _strategy.WantLand(core, me, c))
                                    .Where(c => _strategy.ShouldLand(core, me, c))
                                    .OrderByDescending(c => _strategy.LandPriority(core, me, c, TotalCost))
                                    .ToList();
            // 兜底：手牌有生物但全部付得起——不放（留手打出，最大化场面交互）
            if (unaffordable.Count == 0) return;
            foreach (var card in unaffordable)
            {
                // 各自地牌槽上限（2026-10-11：个人曲线；缺省锁色=主色份额最多色）
                if (Environment.GetEnvironmentVariable("TIDE_DEBUG_PLAY") == "1")
                    Console.WriteLine($"[dbg-land] T{core.TurnEngine.TurnNumber} {me.Name} pool={core.ElementPool.GetPooledCards(me).Count()} canAdd={core.ElementPool.CanAddLand(me)} hand={string.Join(",", (core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>()).Select(c => ((c as CardWrapper)?.GetData()?.CardName ?? c.ID) + ":" + _strategy.ShouldLand(core, me, c)))}");
                if (!core.ElementPool.CanAddLand(me)) break;
                // 2026-11-03：ShouldLand 允许按**当前地数**动态判定（红套「操控地≤3」奖励门）——
                // 快照列表是按放地前的地数筛的，前面每放一张都可能改变判定，故逐张重问。
                if (!_strategy.ShouldLand(core, me, card)) continue;
                // 2026-11-01 2 费空过修复：快照里打不出，但铺了前面的地之后已经付得起 → 留手打出，
                // 不再继续当地（例外：策略 WantLand 主动铺地，如绿套凑绿地）。
                if (CanPlayCard(core, me, card, Zone.Hand) && !_strategy.WantLand(core, me, card))
                    continue;
                var lc = _strategy.LandColorChoice(core, me, card);
                var __bc = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                bool __ok = GameActions.AddToElementPool(core, me, card, lc);
                ScriptBcRecorder.CommitPlayLand(__bc, me, card, lc, __ok);
            }
        }

        // ======================================== 动作耗尽循环的动作源 ========================================

        /// <summary>已提示过的「不支持原子」效果 Id（一次性告警去重——防每回合刷屏）。</summary>
        private static readonly HashSet<string> _unsupportedAtomLogged = new HashSet<string>();

        /// <summary>AI 无法正确执行的原子（2026-11-15 审计 §1.1；P1 2026-11-19 v0.3 更新）：
        /// MoveUnit 选格经 InteractionParams.MoveX/Z（PickMoveCell 策略口）随发动透传；
        /// 检索/强夺/窃取**2026-11-29 起不再猜名**——宣言默认空字符串（空转，相当于无奖励卡），
        /// 不在此闸；使用权重由空转训练结果自然形成，不另加代码惩罚。本闸当前无条目，
        /// 保留口子给未来新增交互原子（接线前照旧裁剪防白付）。</summary>
        private static bool UnsupportedForAi(EffectDefinition def)
        {
            return false;
        }

        /// <summary>不支持原子的裁剪取证（§0.2.6 所有裁剪留日志）：每效果 Id 一次 TideLog 级告警；
        /// TIDE_DEBUG_AI=1 时逐次 Console 明细（与 TIDE_DEBUG_PLAY 同款探针口径）。
        /// source 现仅「move-nocell/move-multitarget」等移动放弃；宣言空串不报（2026-11-29：默认空宣言=空转，
        /// 不另加惩罚，使用权重由训练结果自然形成）。</summary>
        private static void LogUnsupportedSkip(EffectDefinition def, string source)
        {
            if (def == null) return;
            string key = def.Id ?? def.DisplayName ?? "?";
            if (_unsupportedAtomLogged.Add(key))
                TideLog.Warn($"[AI] 跳过 AI 无法执行的效果（移动无空格/多目标等，防白付代价）：{source} {def.DisplayName}（{key}）——见 docs/AI与脚本执行修复_修改计划.md §1 / v0.3");
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_AI") == "1")
                Console.WriteLine($"[dbg-ai] skip unsupported effect={key} src={source}");
        }

        /// <summary>声明期交互参数构造（P1 2026-11-19 v0.3；v20 +召唤落位）：含移动/召唤原子的
        /// 效果在发动前由策略择格（PickMoveCell）/择落位计划（PickSummonPlacement——默认 null=默认计划），
        /// 随 GameActions.* 透传到结算期 handler。
        /// **2026-11-29 用户定案**：检索/强夺/窃取的**宣言默认空字符串**——AI 不再猜卡名/择名；
        /// 空宣言=效果空转（相当于无奖励的卡），使用权重由空转训练结果自然形成，不另加代码惩罚。
        /// 返回 false=不发动（无合法空格/策略放弃——不白付代价）。
        /// targets=已选目标（移动单目标 v1：取首个己方战场单位；多目标不发动，v0.3 §8）。</summary>
        private bool TryBuildInteraction(GameCore core, Player me, Card source, EffectDefinition def,
            List<Entity> targets, out InteractionParams interaction)
        {
            interaction = null;
            AtomicEffectInstance moveAtom = null, summonAtom = null;
            if (def?.Effects != null)
                foreach (var a in def.Effects)
                {
                    if (a == null) continue;
                    if (a.Type == AtomicEffectType.MoveUnit && moveAtom == null) moveAtom = a;
                    if (a.Type == AtomicEffectType.SummonToken && summonAtom == null) summonAtom = a;
                }
            if (moveAtom == null && summonAtom == null) return true; // 无交互原子（含宣言：默认空宣言，交给 handler 空转）

            // v20 召唤落位（2026-11-20 计划 §3.3）：策略择计划——默认返回 null=默认计划
            ///（结算期 SummonPlacementRules.DefaultCell 旧行为，600 局镜像基线不破）；锚点计划与
            /// LAE EmitSummonPlanRows 同源（FreeCells/BuildAnchorPlan 单源）。
            if (summonAtom != null)
            {
                var board = GameBoard.MoveUnitRules.Current;
                var free = GameBoard.SummonPlacementRules.FreeCells(board, me);
                if (free.Count > 0)
                {
                    int count = Math.Max(1, summonAtom.Value);
                    var plans = new List<List<int>> { null }; // 首项恒 null=默认计划
                    foreach (var anchor in free)
                    {
                        var plan = GameBoard.SummonPlacementRules.BuildAnchorPlan(board, me, anchor, count);
                        if (plan != null && plan.Count > 0) plans.Add(plan);
                    }
                    var picked = _strategy.PickSummonPlacement(core, me, source, def, count, plans);
                    if (picked != null && picked.Count > 0)
                    {
                        interaction ??= new InteractionParams();
                        interaction.SummonCells = picked;
                    }
                }
            }

            if (moveAtom != null)
            {
                Card unit = null;
                int ownUnits = 0;
                if (targets != null)
                    foreach (var t in targets)
                        if (t is Card c && c.IsAlive && c.GetZone() == Zone.Battlefield
                            && ReferenceEquals(c.GetController() ?? c.GetOwner(), me))
                        {
                            unit = c;
                            ownUnits++;
                        }
                // v0.3 §8：移动 v1 只支持单目标；多目标不发动（与 LAE InteractionVariants 的 units!=1 同口径）
                if (ownUnits > 1)
                {
                    LogUnsupportedSkip(def, "move-multitarget");
                    return false;
                }
                if (unit == null && def != null)
                {
                    // 单目标免弹档（AutoTake）：targets 空——从 spec 计划取该原子候选（候选≤需求，
                    // need=1 时恰 1 个；结算期引擎自动解析出同一单位 + Interaction 落格）
                    var spec = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, BuildTargetCtx(core, me, source))
                        .FirstOrDefault(s => ReferenceEquals(s.Atom, moveAtom));
                    if (spec?.Candidates != null)
                        foreach (var cand in spec.Candidates)
                            if (cand is Card c2 && c2.IsAlive && c2.GetZone() == Zone.Battlefield
                                && ReferenceEquals(c2.GetController() ?? c2.GetOwner(), me))
                            {
                                unit = c2;
                                ownUnits++;
                            }
                }
                if (ownUnits > 1)
                {
                    LogUnsupportedSkip(def, "move-multitarget");
                    return false;
                }
                var cells = unit != null ? GameBoard.MoveUnitRules.LegalDestinations(unit) : null;
                if (cells == null || cells.Count == 0)
                {
                    LogUnsupportedSkip(def, "move-nocell"); // 无合法空格/无单位目标：不发动（v0.3 §3.2）
                    return false;
                }
                var (x, z) = _strategy.PickMoveCell(core, me, unit, cells);
                if (x < 0 || z < 0)
                {
                    LogUnsupportedSkip(def, "move-pick-null");
                    return false;
                }
                interaction = interaction ?? new InteractionParams();
                interaction.MoveX = x;
                interaction.MoveZ = z;
            }
            return true;
        }

        /// <summary>英雄技能（2026-10-07 卡牌化：技能=构筑标记的结界卡）：在场/未横置/未沉默/
        /// 费用可付由 HeroSkillSystem.ActivateAsync 统一守卫（含 lazy 回填）——此处只做策略筛选。
        /// 2026-10-16 async 化：await 替代同步阻塞；技能非出牌——舞台仅 hold 1 秒节奏，无卡面/箭头。</summary>
        private async Cysharp.Threading.Tasks.UniTask<bool> UseHeroSkillAsync(GameCore core, Player me)
        {
            bool want = _strategy.WantHeroSkill(core, me);
            bool force = _strategy.ForceHeroSkill(core, me);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-skill] T{core.TurnEngine?.TurnNumber} want={want} force={force}");
            if (!want && !force) return false;
            bool allow = _strategy.AllowHeroSkillActivation(core, me);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-skill] T{core.TurnEngine?.TurnNumber} allow={allow}");
            if (!allow) return false;

            // 阶段4（2026-11-15 审计 §2.4）：技能效果恒 0（2026-11-29 起技能恰好 1 效果、不能抉择）；
            // 阶段1闸（§1.2）改按**所选效果**判：含 AI 无法执行的原子（选格/无预置卡名）→ 不发动。
            var skillCard2 = HeroSkillSystem.ResolveSkillCard(core, me);
            var skillEffects = HeroSkillSystem.SkillEffectsOf(skillCard2);
            int effectIndex = skillEffects.Count > 1 ? _strategy.PickHeroSkillEffect(core, me, skillEffects) : 0;
            if (effectIndex < 0 || effectIndex >= skillEffects.Count) effectIndex = 0;
            if (skillEffects.Count > 0 && UnsupportedForAi(skillEffects[effectIndex]))
            {
                LogUnsupportedSkip(skillEffects[effectIndex], $"skill#{effectIndex}");
                return false;
            }

            // 2026-11-18 用户定案：技能目标由**策略**提供（绿套「牺牲」自管选牌）；SimpleAI 只做基础调用。
            List<Entity> heroTargets = _strategy.HeroSkillTargets(core, me, effectIndex);
            // P1 v0.3：技能含移动/宣言原子时构造交互参数（现役技能无此类原子，通道统一）
            InteractionParams skillInter = null;
            if (skillEffects.Count > 0
                && !TryBuildInteraction(core, me, skillCard2, skillEffects[effectIndex], heroTargets, out skillInter))
                return false;
            var __bcSkill = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
            string skillFail = null;
            var ok = heroTargets != null || skillInter != null
                ? GameActions.ActivateHeroSkill(core, me, effectIndex, heroTargets, null, skillInter, out skillFail)
                : await GameActions.ActivateHeroSkill(core, me, effectIndex);
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_GREEN") == "1")
                Console.WriteLine($"[dbg-skill] T{core.TurnEngine?.TurnNumber} targets={heroTargets?.Count} ok={ok} reason={skillFail}");
            ScriptBcRecorder.CommitHeroSkill(__bcSkill, me, effectIndex, heroTargets, ok); // S3-2（未启用=null 直通）
            if (ok)
            {
                _strategy.OnHeroSkillActivated(core, me);
                await StageHoldAsync(core);
                await SettleAfterAiActionAsync(core, me); // 阶段2（2026-11-15 A0）：人类在场=开响应窗再结算
            }
            return ok;
        }

        /// <summary>发动引擎已入队的可选待发效果（触发式可选项，"把能发动的都发动"）。
        /// 控制器过滤（2026-10-20；2026-12-13 起收集口本身也按控制者过滤）。
        /// **自动档不在此**：自动=询问可拒绝，AI 的「发不发动」走响应窗口/AiStrategy
        ///（CollectAvailableResponses → VoluntaryEffect 兜底），不在主阶段越过询问窗手动发动。</summary>
        private bool DrainVoluntaryQueue(GameCore core)
        {
            bool any = false;
            var me = core.StackEngine.CurrentPriorityHolder;
            // 快照遍历：发动（出队入栈）本身会改动待发队列
            var pending = new List<PendingEffect>(core.StackEngine.GetActivatableVoluntaryEffects(me));
            foreach (var effect in pending)
            {
                if (effect.Controller != me) continue; // 只发动自己队列里的待发
                // 阶段1闸（2026-11-15 审计 §1.1）：AI 无法执行的原子不发动（防白付代价）
                if (UnsupportedForAi(effect.Effect)) { LogUnsupportedSkip(effect.Effect, "voluntary"); continue; }
                // 策略闸（2026-11-15）：自愿队列也必须经策略同意（绿套用它把「牺牲」锁进脚本）
                if (!_strategy.AllowVoluntaryActivation(core, me, effect.Source as Card, null))
                    continue;
                // P1 v0.3：含移动/宣言原子的待发效果构造交互参数后随队入栈（候选空=跳过）
                if (!TryBuildInteraction(core, me, effect.Source as Card, effect.Effect, effect.SelectedTargets, out var inter)) continue;
                if (inter != null) effect.Interaction = inter;
                var __bcVol = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                bool __okVol = core.StackEngine.PlayerActivateVoluntary(effect);
                ScriptBcRecorder.CommitVoluntary(__bcVol, me, effect, __okVol);
                if (__okVol)
                    any = true;
            }
            return any;
        }

        /// <summary>枚举场上卡的主动能力并逐个发动（CanActivate 预检 + 引擎权威校验）。
        /// 阶段2（2026-11-15 审计 A0）async 化：每次发动后走 SettleAfterAiActionAsync——
        /// 人类在场=开响应窗，无头=同步排干（行为同旧）。</summary>
        private async Cysharp.Threading.Tasks.UniTask<bool> ActivateBattlefieldAbilitiesAsync(GameCore core, Player me)
        {
            bool any = false;
            var battlefield = new List<Card>(core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>());
            var executor = core.StackEngine.GetExecutor();
            var phase = core.TurnEngine.CurrentPhase?.Phase ?? PhaseType.Main;
            foreach (var source in battlefield)
            {
                foreach (var def in GetEffectDefinitions(source))
                {
                    if (!def.IsActivatedEffect) continue; // 只管主动；触发式由引擎事件驱动
                    if (UnsupportedForAi(def)) { LogUnsupportedSkip(def, "activate"); continue; } // 阶段1闸（2026-11-15 审计 §1.1）：防白付代价
                    if (CardCore.Attribute.SuppressRules.IsOverloaded(source)) continue; // §11 预检：过载卡主动失效
                    if (!_strategy.AllowVoluntaryActivation(core, me, source, def.DisplayName)) continue; // 策略闸
                    if (!executor.CanActivate(def, source, me, me, phase, core.TurnEngine.TurnNumber)) continue;
                    // P1 v0.3：含移动/宣言原子的效果先构造交互参数（候选空=跳过该能力）
                    if (!TryBuildInteraction(core, me, source, def, null, out var interaction)) continue;
                    var __bcAct = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                    if (GameActions.ActivateEffect(core, me, def, source, null, null, 0, interaction, out _))
                    {
                        ScriptBcRecorder.CommitActivate(__bcAct, me, def, source, true);
                        any = true;
                        await SettleAfterAiActionAsync(core, me); // 阶段2：给人响应窗
                        if (core.IsGameOver) return any;
                    }
                    else
                    {
                        ScriptBcRecorder.CommitActivate(__bcAct, me, def, source, false);
                    }
                }
            }
            return any;
        }

        /// <summary>出一张最优的牌：优先级经策略 CardPlayScore（通用=有害原子优先 → 总费用降序——大费先出，资源花光）。
        /// 抉择卡先选模式（ChooseMode——机器版「满足才能使用」），全模式不可用换下一张。
        /// 出牌即上栈（使用时点）：舞台亮 CastStageMs（卡面+指向箭头）→ 排干——cast 结算付费后
        /// bank 已更新，下一轮预检不失真。</summary>
        private async Cysharp.Threading.Tasks.UniTask<bool> PlayBestAffordableCardAsync(GameCore core, Player me)
        {
            var hand = core.ZoneManager.GetCards(me, Zone.Hand) ?? new List<Card>();
            // S3b：剔施放中的卡（不可二次声明/不可弃）
            hand = hand.Where(c => !core.StackEngine.IsPendingCast(c)).ToList();
            // 诊断探针（2026-11-15，TIDE_DEBUG_PLAY=1）：逐张手牌打印「可打/留手/评分」，
            // 用来定位「手里有牌却整回合不出」的卡点。
            if (Environment.GetEnvironmentVariable("TIDE_DEBUG_PLAY") == "1")
            {
                foreach (var dc in hand)
                {
                    string dn = (dc as CardWrapper)?.GetData()?.CardName ?? dc.ID;
                    Console.WriteLine($"[dbg-play] T{core.TurnEngine.TurnNumber} {me.Name} {dn} canPlay={CanPlayCard(core, me, dc, Zone.Hand)}"
                        + $" hold={_strategy.ShouldHold(core, me, dc)}"
                        + $" score={_strategy.CardPlayScore(core, me, dc, ContainsHarmfulAtom, TotalCost):F0}"
                        + $" cost={TotalCost(dc):F0} real={GameActions.GetCardCost(dc, 0).Total:F1} mana={core.ElementPool.GetTotalAvailableMana(me)}");
                }
            }
            var ordered = hand
                .Where(c => CanPlayCard(core, me, c, Zone.Hand))
                .Where(c => !_strategy.ShouldHold(core, me, c)) // 攒牌闸（2026-10-31 红快攻斩杀线）：刻意留手
                .OrderByDescending(c => _strategy.CardPlayScore(core, me, c, ContainsHarmfulAtom, TotalCost))
                .ToList();

            // 2026-11-16 固定计划优先：策略指定下一张，直接插到队首（跳过留手闸/评分）。
            var forced = _strategy.ForcePlayCard(core, me);
            if (forced != null && hand.Contains(forced) && CanPlayCard(core, me, forced, Zone.Hand))
            {
                ordered.Remove(forced);
                ordered.Insert(0, forced);
            }
            foreach (var card in ordered)
            {
                int mode = ChooseMode(core, me, card);
                if (mode < 0) continue; // 抉择卡全模式不可发动 → 换下一张
                // 阶段1闸（2026-11-15 审计 §1.1/§1.2）：所选模式含 AI 无法执行的原子
                //（MoveUnit 选格 / 无预置卡名宣言）→ 不打出（引擎契约：不付费、卡留手）。
                var modeDefs = GameActions.GetCastableEffectDefinitions(card);
                var chosenDef = modeDefs != null && modeDefs.Count > 0 ? modeDefs[Math.Clamp(mode, 0, modeDefs.Count - 1)] : null;
                if (UnsupportedForAi(chosenDef)) { LogUnsupportedSkip(chosenDef, "play"); continue; }
                // 策略钉目标（2026-11-04 用户定案）：血偿只打 >4 血、连击只贴 ≥4 攻的可攻击单位——
                // 通用择优够不到这些口径。null=不接管（回落通用），空表=本次不满足就不打。
                var pinned = _strategy.PickSpellTargets(core, me, card, mode);
                if (pinned != null && pinned.Count == 0) continue;
                // 失败静默重试下一张（引擎契约：不付费、卡留手）
                var targets = pinned ?? ChooseTargets(core, me, card, mode);
                // P1（2026-11-19 v0.3）：含移动/宣言原子的效果先构造交互参数（无空格/候选空=不打出）
                if (!TryBuildInteraction(core, me, card, chosenDef, targets, out var interaction)) continue;
                var __bcPlay = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                if (GameActions.PlayCard(core, me, card, targets, Zone.Hand, mode, null, null, interaction, out _))
                {
                    ScriptBcRecorder.CommitPlayCard(__bcPlay, me, card, mode, targets, true);
                    TryPinPlacement(core, me, card); // 阶段5：永久物钉格（声明成功即 Pin，与人类 PlayCardFinal 同时点）
                    await StageCastAsync(core, card, targets); // 出牌舞台：亮 1 秒（卡面+箭头）再结算
                    // 阶段2（2026-11-15 A0）：cast 已上栈——人类在场走响应窗泵（可反制），无头双 Pass 排干
                    await SettleAfterAiActionAsync(core, me);
                    return true;
                }
                ScriptBcRecorder.CommitPlayCard(__bcPlay, me, card, mode, targets, false);
            }
            return false;
        }

        // 墓地出牌（TryGraveyardPlayAsync）已随 2026-10-30 归土改版整删——归土=回合末自动复活，无出牌动作位。

        /// <summary>AI 落格（阶段5 2026-11-15 审计 §2.1）：只对永久物（生物/结界——法术不占
        /// 单位区格）；声明成功后即 PinCard（与人类 PlayCardFinal 的钉格同时点，入场 Resync 钉优先
        /// 生效）。无棋盘/无空格跳过；策略默认取首空格=与引擎 first-free 同序（默认行为不变）。</summary>
        private void TryPinPlacement(GameCore core, Player me, Card card)
        {
            if (_board == null || card == null || card.IsSpellCard()) return;
            int ownerIdx = ReferenceEquals(me, core.Player1) ? 0 : 1;
            var cells = new List<(int x, int z)>();
            foreach (var c in GameBoard.BoardLayout.UnitCells(ownerIdx))
                if (_board.CardAt(c.x, c.z) == null) cells.Add((c.x, c.z));
            if (cells.Count == 0) return;
            var pick = _strategy.PickPlaceCell(core, me, card, cells);
            if (cells.Contains(pick)) _board.PinCard(card, pick.x, pick.z);
        }

        // ======================================== 出牌辅助 ========================================

        /// <summary>出牌预检（引擎无公开 CanPlay，自行组合规则钩子 + 支付力 + 组合域目标预检）。
        /// 抉择卡按「任一模式可付」判（声明值=最大模式费，单值预检会漏掉便宜模式；
        /// 目标逐模式判定在 ChooseMode/ModeHasValidTarget）。非抉择卡接
        /// TargetDomainService.HasPlayableTargets（与引擎 PlayCard/CanActivate 同口径——
        /// 组合域候选空不可发动，2026-09-10 目标域模型）。</summary>
        private static bool CanPlayCard(GameCore core, Player me, Card card, Zone fromZone)
        {
            if (!RuleHooks.CanPlay(core, me, card, fromZone)) return false;
            if (card is CardWrapper modal && CostDerivationService.GetModeCount(modal.GetData()) >= 2)
            {
                int modes = CostDerivationService.GetModeCount(modal.GetData());
                for (int i = 0; i < modes; i++)
                    if (GameActions.CanAffordCast(core, me, card, i)) return true;
                return false;
            }
            if (!TargetDomainService.HasPlayableTargets(core, me, card, 0)) return false;
            // 2026-11-04 修复（TideSim 抓出）：法术的 CardData.Cost 是**推导缓存**（主动效果锚价不进这里，
            // 通常是 0），实际施放价只在 GameActions.GetCardCost 才带锚价。旧口用 hc.Cost.IsZero 跳过
            // 支付力检查，导致 3 费法术在 2 地时被当成「能打」——既不进 PlayLands 的「打不出→当地」列表，
            // 尝试施放又必然失败，红套会永远卡在 2 地、3 费线全废。这里改用真实费用判定。
            var castCost = GameActions.GetCardCost(card, 0);
            if (castCost != null && !castCost.IsZero
                && !GameActions.CanAffordCast(core, me, card, 0)) return false;
            return true;
        }

        /// <summary>
        /// 抉择模式选择（机器版「满足才能使用」定案）：逐模式条件过滤（费用可付 + 目标可得），
        /// 再按策略 ModeScore 打分（通用=有害原子优先 → 大费先出）。
        /// 返回 -1 = 全模式不可发动。非抉择卡恒 0。
        /// </summary>
        private int ChooseMode(GameCore core, Player me, Card card)
        {
            if (!(card is CardWrapper wrapper)) return 0;
            int modeCount = CostDerivationService.GetModeCount(wrapper.GetData());
            if (modeCount <= 1) return 0;

            int best = -1;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < modeCount; i++)
            {
                var cost = GameActions.GetCardCost(card, i);
                if (!GameActions.CanAffordCast(core, me, card, i)) continue;
                if (!ModeHasValidTarget(core, me, card, i)) continue;

                var atomic = FirstTargetingAtomic(card, i, out _);
                bool harmful = IsHarmfulAtom(atomic);
                float total = cost.Total;

                float score = _strategy.ModeScore(harmful, total);
                if (best < 0 || score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>该模式是否有可选目标（组合域口径：def 预计算域交集 + 组合 filter；域空恒真）。</summary>
        private static bool ModeHasValidTarget(GameCore core, Player me, Card card, int modeIndex)
        {
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null) return true; // 无目标效果（域空）

            var domain = DomainOfMode(def, modeIndex);
            var candidates = CardCore.Attribute.EffectHandlerRegistry.ResolveCandidates(domain, def.TargetFilter, BuildTargetCtx(core, me, card));
            return candidates.Count > 0;
        }

        /// <summary>
        /// 通用目标选择（2026-09-10 组合域口径）：候选集 = def 预计算域 + 组合 filter（与引擎
        /// ResolveCompositionTargetsAsync 同源）；按 SelectionMode 六值三维出目标（2026-09-16）——
        /// 全取档全取、选一/选多按数量 + 有害/有益偏好经策略择优（域={Self} 的选一=取源卡自身）。
        /// 无偏好返回 null 交引擎自动解析。
        /// v8（2026-11-02 原子口径统一）：逐原子口径（PerAtomTargets）按 CollectAtomTargetSpecs 单源
        /// 规格逐条预选——数量=每原子 effCount（>1 压过选一模式，预选填满 quota，不再依赖引擎
        /// 欠额补足插队），排序偏好按各原子有害/有益逐条择优，返回序=原子执行序（预选队列有序消费）。
        /// </summary>
        private List<Entity> ChooseTargets(GameCore core, Player me, Card card, int modeIndex = 0)
        {
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null) return null; // 无需选目标 → 引擎自动

            var ctx = BuildTargetCtx(core, me, card);

            if (def.PerAtomTargets)
            {
                // 步5（2026-11-08）：切 spec 计划单源——同域共享组只预选**一次**（与人类单窗/
                // 执行器组内 memo 同口径）；分段受体 Auto spec 不预选（结算期引擎/AiOrder 代选）。
                var picked = new List<Entity>();
                foreach (var spec in CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx))
                {
                    if (spec.AiMode != CardCore.Attribute.AiPickMode.Enumerate) continue; // 受体 Auto：不进预选
                    if (spec.AutoTake) continue; // 引擎自动取——不预选
                    if (spec.EffCount == -1)
                    {
                        // 自由数量（牺牲/蛰伏）：**脚本必须显式给目标**——不丢给引擎代选，也不"全选"。
                        // 2026-11-29 数据修复（61D64777 count 1→-1）后：候选过策略排序，返回列表的
                        // **长度就是本次要献的张数**（GreenRampStrategy：T3 按缺口 1~3 / T5 全部池地+小精灵 /
                        // T7 全部池地+非阿格洛斯单位）；空表=策略本次不献。
                        // 旧实现 `AddRange(spec.Candidates)` 是"原始候选全选"——会把归根/阿格洛斯一起烧掉、
                        // 且绕开策略取舍，已废弃（用户 2026-11-29：三方必须一致，只有表现层可以不同）。
                        if (spec.Atom != null && (spec.Atom.Type == AtomicEffectType.Sacrifice
                                                  || spec.Atom.Type == AtomicEffectType.Dormancy))
                        {
                            // 候选先过**共享策略**（与 LAE/模型同一份 HeroSkillTargetPolicy）：
                            // 牺牲排除归根 + 场上阿格洛斯；蛰伏只留池里未横置地。
                            // 不先过滤的话，策略拿到的原始候选会包含全池卡 → 实测把 12~21 张（含归根/
                            // 阿格洛斯）一起烧掉（2026-11-29 数据修复后首轮冒烟）。
                            var cands = spec.Atom.Type == AtomicEffectType.Sacrifice
                                ? HeroSkillTargetPolicy.OrderSacrifice(core, me, spec.Candidates)
                                : HeroSkillTargetPolicy.OrderDormancy(core, me, spec.Candidates);
                            var req = new TargetSelectionRequest
                            {
                                Candidates = cands,
                                Chooser = me,
                                MinCount = 0,
                                MaxCount = cands != null ? cands.Count : 0,
                                PromptAtom = spec.Atom.Type,
                            };
                            var curated = AiStrategy.DispatchOrder(_strategy, core, me, req);
                            if (curated != null && curated.Count > 0) picked.AddRange(curated);
                        }
                        continue;
                    }
                    IEnumerable<Entity> specOrdered;
                    if (IsHarmfulAtom(spec.Atom))
                        specOrdered = _strategy.OrderHarmfulTargets(core, me, spec.Candidates);
                    else if (IsBeneficialAtom(spec.Atom))
                        specOrdered = _strategy.OrderBeneficialTargets(core, me, spec.Candidates);
                    else
                        specOrdered = spec.Candidates; // 无偏好：保持引擎序（等价自动解析）
                    picked.AddRange(specOrdered.Take(Math.Max(1, spec.EffCount)));
                }
                return picked.Count > 0 ? picked : null;
            }

            var domain = DomainOfMode(def, modeIndex);
            var candidates = CardCore.Attribute.EffectHandlerRegistry.ResolveCandidates(domain, def.TargetFilter, ctx);
            if (candidates.Count == 0) return null;

            switch (def.SelectionMode)
            {
                // 全取档（Whole/WholeUnion，2026-09-16 六值迁移）：全域全取
                case SelectionMode.Whole:
                case SelectionMode.WholeUnion:
                    return candidates.ToList();
            }

            // 选一/选多（含域={Self} 的 Single——候选=[源卡]，通用路径 Take 即源卡自身）：
            // AI 机器选择——数量按 def.TargetCount（未声明回落 1），偏好按首个带域原子
            //（None 已在 FirstDomainEffect 跳过，不会走到这里；RandomTarget 不影响 AI 代替选取口径）
            int need = SelectionModeRules.IsPickOne(def.SelectionMode) ? 1
                : (def.TargetCount > 0 ? def.TargetCount : 1);
            var atomic = FirstTargetingAtomic(card, modeIndex, out _); // 仅作有害/有益偏好参考
            IEnumerable<Entity> ordered;
            if (IsHarmfulAtom(atomic))
            {
                // 有害：目标偏好经策略（通用=对方存活单位威胁降序 > 对方玩家 > 己方垫底——解场优先）
                ordered = _strategy.OrderHarmfulTargets(core, me, candidates);
            }
            else if (atomic != null && BeneficialAtoms.Contains(atomic.Type))
            {
                // 有益：目标偏好经策略（通用=己方单位 > 己方玩家）
                ordered = _strategy.OrderBeneficialTargets(core, me, candidates);
            }
            else
            {
                ordered = candidates; // 无偏好：保持引擎序（等价自动解析）
            }
            return ordered.Take(need).ToList();
        }

        /// <summary>目标解析上下文（镜像引擎来源归因 2026-09-09 定案：法术效果来源=角色、
        /// 场上卡效果来源=该卡——三轨判轨与目标过滤都按 Source 取义，模拟必须与真实执行同轨）。</summary>
        private static EffectExecutionContext BuildTargetCtx(GameCore core, Player me, Card card)
        {
            return new EffectExecutionContext
            {
                Source = card.IsSpellCard() ? (Entity)me : card,
                Controller = me,
                ZoneManager = core.ZoneManager,
                ElementPool = core.ElementPool,
                ModeIndex = 0,
            };
        }

        /// <summary>第一个带组合域的非主动效果定义（域 = TargetDomain / ChoiceDomains[mode]
        /// 预计算交集——目标域模型口径，取代旧「首个带域原子」编译级近似）。
        /// None 模式（区域自结算类）跳过——AI 不为其选目标（2026-09-11）。
        /// v8（2026-11-02）：None 过滤对逐原子口径（PerAtomTargets）豁免——选择参数在原子上，
        /// header None 不代表无交互原子（与 LAE.FirstDomainEffect 同口径）。
        /// 法术分支（2026-11-02 逐原子验收补齐）：法术施放效果按 P12 全是主动档
        ///（GetCastableEffectDefinitions 口径），旧「跳过一切主动」使法术恒 null 走引擎
        /// 自动选首（无策略偏好）——镜像 LAE：IsSpellCard → castable[modeIndex]。</summary>
        private static EffectDefinition FirstDomainEffect(Card card, int modeIndex)
        {
            if (CardExtensions.IsSpellCard(card))
            {
                // P12：modeIndex 索引非充能可施放列表（充能不算法术模式——与引擎
                // SpellCastAnchor/ResolveSpellEffects 同序，ChooseMode 同源）
                var castable = GameActions.GetCastableEffectDefinitions(card);
                if (castable.Count == 0) return null;
                var spellDef = castable[Math.Clamp(modeIndex, 0, castable.Count - 1)];
                if (spellDef == null) return null;
                if (spellDef.SelectionMode == SelectionMode.None && !spellDef.PerAtomTargets) return null;
                // 2026-11-30 2.5a：域判空=原子轴并集（TargetDomain 读取退役）
                return !EffectDomainResolver.IsEmpty(EffectDomainResolver.UnionAxisOf(spellDef)) ? spellDef : null;
            }
            foreach (var def in GetEffectDefinitions(card))
            {
                if (def.IsActivatedEffect) continue; // 施放即结算的才会随出牌自动跑
                if (def.SelectionMode == SelectionMode.None && !def.PerAtomTargets) continue; // 区域自结算：不选目标
                var domain = DomainOfMode(def, modeIndex);
                if (domain != null && !EffectDomainResolver.IsEmpty(domain)) return def;
            }
            return null;
        }

        /// <summary>def 的组合域（ChoiceDomains 已随 2026-10-31 P12 抉择退役恒 null——
        /// 2026-11-30 2.5a：域=原子轴并集，TargetDomain 读取退役）。</summary>
        private static TargetAxis DomainOfMode(EffectDefinition def, int modeIndex)
        {
            return EffectDomainResolver.UnionAxisOf(def);
        }

        /// <summary>该卡第一个带域原子（仅作有害/有益目标偏好的参考；域/数量/模式判定已由
        /// FirstDomainEffect 的组合域口径承担）。modeIndex：抉择卡按所选模式扫描（主序列+
        /// 所选 choice 内原子，跳过分支奖励）。
        /// 无表行 fallback 原子（BounceToTop/Bottom 等读心预言先例）：converter 已把实例域
        ///（条目声明 ?? 表级默认）解析进 atomic.Axis——实例带域同样参与偏好判定，
        /// 否则这类原子目标偏好失效回落引擎序（候选首位常=自己，观测到自指空放）。</summary>
        private static AtomicEffectInstance FirstTargetingAtomic(Card card, int modeIndex, out AtomicEffectConfig cfg)
        {
            cfg = null;
            foreach (var def in GetEffectDefinitions(card))
            {
                if (def.IsActivatedEffect) continue; // 施放即结算的才会随出牌自动跑

                if (def.Steps != null && def.Steps.Count > 0)
                {
                    foreach (var atomic in CardEffectConverter.EnumerateMainSequenceAtoms(def.Steps, modeIndex))
                    {
                        var c = AtomicEffectTable.GetByType(atomic.Type);
                        if (HasTargetDomain(atomic, c))
                        {
                            cfg = c;
                            return atomic;
                        }
                    }
                    continue;
                }

                foreach (var atomic in def.Effects)
                {
                    var c = AtomicEffectTable.GetByType(atomic.Type);
                    if (HasTargetDomain(atomic, c))
                    {
                        cfg = c;
                        return atomic;
                    }
                }
            }
            return null;
        }

        /// <summary>原子是否带目标域：表行域非空，或无表行但实例域非空（fallback 原子）。</summary>
        private static bool HasTargetDomain(AtomicEffectInstance atomic, AtomicEffectConfig cfg)
            => (cfg != null && CardCore.TargetAxisRules.TryParseDomain(cfg.Domain, out var hAxis)
                && !EffectDomainResolver.IsEmpty(hAxis)) // 2.5b：行域轴判空
            || !EffectDomainResolver.IsEmpty(atomic?.Axis); // 2.5a：实例域判空改轴

        /// <summary>卡效果转译（CardData → EffectDefinition 列表）；非 CardWrapper 或无效果返回空。</summary>
        private static List<EffectDefinition> GetEffectDefinitions(Card card)
        {
            if (!(card is CardWrapper wrapper)) return new List<EffectDefinition>();
            var data = wrapper.GetData();
            if (data?.Effects == null || data.Effects.Count == 0) return new List<EffectDefinition>();
            return CardEffectConverter.ConvertAll(data.Effects, data.ID);
        }

        /// <summary>是否含非主动的有害原子（出牌优先级依据）。Steps/抉择卡扫主序列与全部模式。</summary>
        private static bool ContainsHarmfulAtom(Card card)
        {
            foreach (var def in GetEffectDefinitions(card))
            {
                if (def.IsActivatedEffect) continue;
                foreach (var atomic in def.Effects)
                    if (HarmfulAtoms.Contains(atomic.Type)) return true;
                if (def.Steps == null) continue;
                foreach (var step in def.Steps)
                {
                    if (step == null) continue;
                    if (step.Kind == RuntimeStepKind.Atomic && step.Atomic != null
                        && HarmfulAtoms.Contains(step.Atomic.Type)) return true;
                    // Choice 步骤扫描已随 2026-10-31 P12 抉择退役删除（converter 不再生成）
                }
            }
            return false;
        }

        /// <summary>总费用（排序键）：抉择卡取最大模式费（保持「大费先出」直觉）。</summary>
        private static float TotalCost(Card card)
        {
            if (card is CardWrapper modal && CostDerivationService.HasChoiceEffect(modal.GetData()))
            {
                float max = 0f;
                int modes = CostDerivationService.GetModeCount(modal.GetData());
                for (int i = 0; i < modes; i++)
                {
                    float total = GameActions.GetCardCost(card, i).Total;
                    if (total > max) max = total;
                }
                return max;
            }
            return card is IHasCost hc && hc.Cost != null ? hc.Cost.Total : 0f;
        }

        // ======================================== 战斗（2026-09-16 逐攻击开窗） ========================================

        /// <summary>逐攻击开窗：每个可攻击单位按策略选目标宣言（解场收益优先，见 AiStrategy.PickAttackTarget；
        /// 速度0上栈）→ 响应窗口（SettleResponseWindowAsync：对方人类=发动弹窗/AI=守卫启发/无头=自动双 Pass）
        /// → 结算 → 下一攻。攻击资格由引擎权威判定（横置/零攻/无攻资格卡）。</summary>
        private async Cysharp.Threading.Tasks.UniTask DoCombatAsync(GameCore core, Player me)
        {
            var opp = me.Opponent;
            if (opp == null) return;
            // 本回合整段跳过战斗（2026-12-04 红先手 T1：先铺场、不进攻）——策略闸，默认 true 零变化。
            // 三条调用路径（先手一波 / 主战斗 / 战后技能二波）都经本口，故只在这一处收口。
            if (!_strategy.WantCombat(core, me)) return;
            var battlefield = new List<Card>(core.ZoneManager.GetCards(me, Zone.Battlefield) ?? new List<Card>());
            // 攻击顺序（2026-11-01 解场定案）：按单位价值「(攻+血)/2」升序——便宜单位先动，
            // 正收益换子优先由它吃下（少亏身材），贵单位留给打脸/斩杀；小单位先撞守卫也能让
            // 拦截者先横置（守卫拦截后横置，后续攻击不再被同一守卫拦）。
            battlefield.Sort((a, b) => AttackOrderValue(core, a).CompareTo(AttackOrderValue(core, b)));
            foreach (var unit in battlefield)
            {
                if (core.IsGameOver) return;
                if (CardCore.Attribute.SuppressRules.IsOverloaded(unit)) continue; // §11 预检：过载卡拒绝攻击宣言
                if (!core.CombatSystem.CanDeclareAttack(unit, me)) continue;
                var target = _strategy.PickAttackTarget(core, me, unit, opp); // 攻击决策经策略
                if (target == null) continue;
                // 攻击前一拍（2026-11-04 用户定案）：连击/血偿跟这一击一起用（只是操作顺序）——
                // 先按要求把牌打出去并结算，再宣言攻击（打不动/无牌则原样继续）。
                var preTargets = new List<Entity>();
                var preCard = _strategy.PickAttackTimeSpell(core, me, unit, target, preTargets);
                if (preCard != null)
                {
                    var __bcPre = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                    bool __okPre = GameActions.PlayCard(core, me, preCard, preTargets, Zone.Hand, 0);
                    ScriptBcRecorder.CommitPlayCard(__bcPre, me, preCard, 0, preTargets, __okPre);
                    if (__okPre)
                    {
                        SettleStack(core);
                        if (core.IsGameOver) return;
                        // 血偿可能把原定目标打掉 → 重新择目标（重选不到就跳过这一攻）
                        target = _strategy.PickAttackTarget(core, me, unit, opp);
                        if (target == null) continue;
                    }
                }
                var __bcAtk = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                bool __okAtk = GameActions.DeclareAttack(core, me, unit, target);
                ScriptBcRecorder.CommitAttack(__bcAtk, me, unit, target, __okAtk);
                if (!__okAtk) continue;
                await GameActions.SettleResponseWindowAsync(core); // 窗口+结算（含级联触发/SBA 轮）
                await PaceAsync(); // 人机节奏：等本次攻击演出（走位/交击/死亡漩涡）演完再宣言下一攻
            }

            // 角色攻击（2026-10-10 角色参战遗留收口）：弹药>0 即宣言——攻击力=HeroAttackCounter 层数，
            // 结算后引擎烧光弹药（CombatSystem）；目标走角色专用启发式（PickAttackTarget 收 Card 不通用）。
            if (!core.IsGameOver && core.CombatSystem.CanDeclareAttack(me, me))
            {
                var heroTarget = PickHeroAttackTarget(core, me, opp);
                if (heroTarget != null)
                {
                    var __bcHero = ScriptBcRecorder.BeginAction(core, me, _board); // S3-2 拦截（未启用=null）
                    bool __okHero = GameActions.DeclareAttack(core, me, me, heroTarget);
                    ScriptBcRecorder.CommitAttack(__bcHero, me, null, heroTarget, __okHero); // 角色攻：卡=null→行侧 HeroAttacker
                    if (__okHero)
                    {
                        await GameActions.SettleResponseWindowAsync(core);
                        await PaceAsync(); // 人机节奏：角色攻击演出同样等演完
                    }
                }
            }
        }

        /// <summary>攻击顺序估值（升序用）：与 AiStrategy.UnitValue 同口径（不除 2，比较等价）——
        /// 便宜单位先出手，先吃正收益换子（2026-11-01）。</summary>
        private static float AttackOrderValue(GameCore core, Card unit)
            => core.LayerEngine.CalculatePower(unit) + unit.GetLife();

        /// <summary>角色攻击目标（镜像 PickAttackTarget 清场口径，弹药一次烧光的简化版）：
        /// 致死打脸 ＞ 弹药打得死的最高威胁随从（打不死不白送）＞ 打脸兜底。</summary>
        private Entity PickHeroAttackTarget(GameCore core, Player me, Player opp)
        {
            var combat = core.CombatSystem;
            int power = me.GetPower(); // Player 分支=弹药层数钳非负
            if (power >= opp.Life && combat.CanAttackTarget(me, opp, me)) return opp;

            var oppField = core.ZoneManager.GetCards(opp, Zone.Battlefield) ?? new List<Card>();
            Card pick = null;
            int pickThreat = int.MinValue;
            foreach (var enemy in oppField)
            {
                if (!enemy.IsAlive || !combat.CanAttackTarget(me, enemy, me)) continue;
                if (power < enemy.GetLife()) continue; // 打不死——不白送弹药，交还打脸
                int threat = core.LayerEngine.CalculatePower(enemy);
                if (pick == null || threat > pickThreat)
                {
                    pick = enemy;
                    pickThreat = threat;
                }
            }
            if (pick != null) return pick;
            return combat.CanAttackTarget(me, opp, me) ? (Entity)opp : null;
        }

        // 攻击目标决策已上移 AiStrategy.PickAttackTarget（2026-09-21 策略模式；
        // 力量口径同前——LayerEngine 实时值，权威结算仍在引擎）。

        // ======================================== 收尾 ========================================

        /// <summary>AI 动作后的结算（2026-11-15 审计 A0）：人类对手在场时走响应窗泵——人类可响应 AI 的
        /// 出牌/场上主动/英雄技能（与攻击窗同权，修复「AI 排干栈跳过人类」的规则不对称）；无头/AI-vs-AI
        /// 仍走 DrainStack（同步、零行为变化——TakeTurn 同步路径不引入 await 死锁）。
        /// 泵因并发让路/异常未收口时兜底排干；别的泵在途时不抢排（ResponsePumpInFlight 闸）。</summary>
        private async Cysharp.Threading.Tasks.UniTask SettleAfterAiActionAsync(GameCore core, Player me)
        {
            if (core == null) return;
            bool humanOpponent = me?.Opponent != null && !me.Opponent.IsAI
                                 && ResponseWindowService.HumanResponder != null;
            if (!humanOpponent || core.IsGameOver) { SettleStack(core); return; }

            await GameActions.SettleResponseWindowAsync(core);
            if (!core.ResponsePumpInFlight && !core.IsGameOver
                && (!core.StackEngine.IsEmpty || core.StackEngine.HasPendingEffects))
                SettleStack(core);
        }

        /// <summary>排干栈：双 Pass 触发结算（AI 自动目标为同步路径，通常即时排干）。带重试上限保险。
        /// 引擎统一实现见 GameActions.DrainStack（验证器/UI 快进与 AI 共用）。</summary>
        private static void SettleStack(GameCore core)
        {
            GameActions.DrainStack(core, MaxSettleAttempts);
        }
    }
}
