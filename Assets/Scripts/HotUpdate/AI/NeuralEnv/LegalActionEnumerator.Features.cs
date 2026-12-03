using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：召唤计划行 + BuildFeatures 动作特征 + 费用/模式辅助；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>召唤计划行总数上限（计划 §3.3：默认 1 + 锚点 ≤10（v25 战场 10 格）+ 去重余量）。</summary>
        private const int MaxSummonRows = 12;

        /// <summary>召唤计划行展开（v20 计划 §3.3）：默认计划 1 行（SummonCells=null=结算期
        /// DefaultCell）+ 每空格锚点计划 1 行（BuildAnchorPlan 确定性填充）。行特征：
        /// [17]=计划首格（默认行=-1）、[18]=SummonPlan、[19]=SummonUnityHits；Signature 含
        /// plan/cells（防折叠误并）。无空格=0 行（不发动）。count 取召唤原子 value（Max(1,·)）。 </summary>
        private void EmitSummonPlanRows(GameCore core, Player me, EffectDefinition def,
            TideActionType type, Card card, int modeIndex, int sourceSlot, List<Entity> targets,
            bool response, Entity reference, EffectDefinition effect, TargetPickPlan pickPlan,
            bool pickMacro = false)
        {
            var board = GameBoard.MoveUnitRules.Current;
            var free = GameBoard.SummonPlacementRules.FreeCells(board, me);
            if (free.Count == 0) return; // 计划 §3.3：候选空=0 行=不发动

            var summonAtom = def.Effects.First(a => a.Type == AtomicEffectType.SummonToken);
            int count = Math.Max(1, summonAtom.Value);
            var battlefield = core.ZoneManager.GetCards(me, Zone.Battlefield);
            // 计划格衍生物模板的团结门槛（模板自带团结卡时预测含新格自身）
            int tplThreshold = 0;
            if (!string.IsNullOrEmpty(summonAtom.StringValue))
            {
                var tpl = Attribute.Handlers.SummonTokenHandler.ResolveTemplate?.Invoke(summonAtom.StringValue);
                if (tpl != null) tplThreshold = GameBoard.SummonPlacementRules.UnityThresholdOf(
                    new CardWrapper(tpl) { ID = summonAtom.StringValue });
            }

            int emittedRows = 0;
            void AddRow(List<int> cells, int planId)
            {
                var row = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                    reference);
                AttachPickPlan(ref row, pickPlan); // A6：多步计划随行（各落位计划行共用同一计划；struct 须 ref）
                if (pickMacro) row.PickMode = 1;   // v22 S2a：选项提交行（默认/各锚点计划各一条）
                if (cells != null)
                {
                    row.Interaction = new InteractionParams { SummonCells = new List<int>(cells) };
                    row.PlacementCell = cells[0];
                }
                row.SummonPlan = planId; // 0=默认 / 1..10=锚点（锚点 UnitCells 下标+1；v25 战场 10 格）
                // 默认行 [19]=-1（未估——2026-11-20 验收定案）：默认计划=结算期引擎自适应
                //（母巢 2×3 块/贪心逐格现算），声明期格序未定、预测必低估（只算现有团结卡不含
                // 新衍生物）——置 -1 不造假信号；锚点行才给真实预测（站位选择的学习信号）。
                row.SummonUnityHits = cells != null
                    ? GameBoard.SummonPlacementRules.PredictUnityHits(board, me, battlefield, cells, tplThreshold)
                    : -1;
                Actions.Add(row);
                emittedRows++;
            }

            AddRow(null, 0); // 默认计划行（无 SummonCells → 结算期 DefaultCell）
            var emitted = new HashSet<string> { "-" }; // 序列去重（默认行哨兵）
            foreach (var anchor in free)
            {
                if (emittedRows >= MaxSummonRows) break; // 上限兜底（默认 1 + 锚点 ≤10 + 余量）
                var plan = GameBoard.SummonPlacementRules.BuildAnchorPlan(board, me, anchor, count);
                if (plan == null || plan.Count == 0) continue;
                string key = string.Join(".", plan);
                if (!emitted.Add(key)) continue; // 相同序列只留首
                AddRow(plan, anchor + 1);
            }
        }

        // A6（2026-11-24 逐目标单选）：NewCounts / DynamicCountAffordable / EmitCombinations 随
        // 组合/子集/前缀行退役删除——Counts 由 TargetPickGate.BuildCounts 提交时重建；
        // 可付性粗检移 TargetPickGate.CompletionExists（存在性口径）；组合枚举不再需要
        //（等价对拍 verifier 自带局部工具）。

        // ===================================================== 特征构造 =====================================================

        private void BuildFeatures()
        {
            int n = Actions.Count;
            if (_core == null || _me == null)
            {
                // 无枚举上下文（不应发生）——按全 0 特征兜底，维度保持正确
                Features = new float[n * TideObservation.NAction];
                return;
            }
            Features = new float[n * TideObservation.NAction];
            for (int k = 0; k < n; k++)
            {
                var a = Actions[k];
                int b = k * TideObservation.NAction;
                Features[b + 0] = 1f;                                        // valid
                Features[b + 1] = (int)a.Type;                               // type 0..12（2026-11-06 重排后连续无洞）
                Features[b + 2] = a.SourceIndex;                             // cards_ 槽下标（-1=无）
                Features[b + 3] = a.TargetIndex;                             // cards_ 槽下标（-1=无/玩家目标）
                Features[b + 4] = a.ModeIndex;                               // 抉择模式 / HeroSkill=skillId
                Features[b + 5] = ActionCost(a);                             // 费用总和（含 Activate/Voluntary/HeroSkill）
                Features[b + 6] = a.Effect != null                           // 效果定义哈希注册下标 / 1024
                    ? TideCardIndex.IndexOfEffectDefinition(a.Effect) / 1024f
                    : 0f;
                Features[b + 7] = a.TargetKindCode;                          // 0 无/1 卡/2 对方玩家/3 己方玩家
                // A6（2026-11-24 逐目标单选）：组合行退役——[9] 次目标维废止恒 -1；[8] v24（2026-12-01 P2）
                // 改义为 key 烧牌严重度（GreenPlan.KeyBurnSeverity，枚举时缓存于 a.KeyBurn）：
                // 2=烧手里最后一张归根/阿格洛斯 / 1=烧 keep 集 key / 0=非 key / -1=非逐张铺地行（含 macro）。
                // [10]=PicksRemaining 剩余待选数（含本步）：0=无目标/提交行、1=单步行/最后一步、
                // N=纯固定计划剩余步数（≤16 钳）、**-1=计划含可变数量 spec（开放步数哨兵）**。
                bool expanded = a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                    || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate
                    || a.Type == TideActionType.HeroSkill // 2026-11-15：英雄技能也按目标集展开
                    || a.Type == TideActionType.GreenCycle // 2026-11-29：复合行 [10]=献几张（K 变体区分）
                    || a.Type == TideActionType.DiscardChoice; // P3 2026-11-19：弃牌行 [10]=1（逐张）
                Features[b + 8] = a.Type == TideActionType.PlayLand && a.PickMode != 3 ? a.KeyBurn : -1;
                Features[b + 9] = -1;
                Features[b + 10] = expanded
                    ? Math.Max(-1, Math.Min(a.PicksRemaining, 16)) // -1 哨兵原样；N 钳 16（防特征尖峰）
                    : (a.TargetKindCode > 0 ? 1 : 0);              // Attack/Guard 单目标=1，无目标=0
                // v13 参照槽位（步5 2026-11-08 参照 Enumerate 进动作空间）：Reference 角色选位镜像——
                // AI 枚举了参照（活体炸弹的己方生物参照），特征必须可分（否则策略看不到选了哪个参照）。
                // -1=无参照/玩家参照（与 TargetIndex 同口径）。
                Features[b + 11] = expanded ? a.ReferenceIndex : -1;
                // v14 目标区域（2026-11-15 共享规格 v0.2 §6）：首目标的区域序/归属——判定走
                // TargetZoneGrouping 公开单源（枚举者视角=me），LAE 不另写规则；无目标=-1。
                // 多目标只编码首目标（与 target2/3 截断同口径，其余经观测 zoneKind 可分辨）。
                var firstTarget = a.Targets != null && a.Targets.Count > 0 ? a.Targets[0] : a.Target;
                Features[b + 12] = firstTarget is Card tc1
                    ? TargetZoneGrouping.ZoneRankOf(tc1.GetZone())
                    : firstTarget != null ? 0 : -1; // Player 候选=角色组（rank0）
                Features[b + 13] = firstTarget != null ? TargetZoneGrouping.SideRankOf(firstTarget, _me) : -1;
                // P1（2026-11-19 v0.3）移动/宣言参数维：[14]/[15]=Interaction.MoveX/Z（-1=无/非展开行），
                // [16]=宣言候选序号（同效果候选表内 0..15；-1=非宣言行）。移动行=目标×合法空格、
                // 宣言行=候选名逐行——非法格/空候选不产生行（Apply 前已过滤）。
                Features[b + 14] = expanded && a.Interaction != null ? a.Interaction.MoveX : -1;
                Features[b + 15] = expanded && a.Interaction != null ? a.Interaction.MoveZ : -1;
                Features[b + 16] = expanded && a.Interaction != null ? a.Interaction.DeclaredIndex : -1;
                // P2（2026-11-19 §3.1）落格维：永久物 PlayCard/RespondPlay 行=UnitCells(己方) 格下标
                ///（v25 起 0..9；-1=非落格行）。声明成功即 Pin（TryPinPlacementCell），入场 Resync 钉优先生效。
                // v20（计划 §3.3）闸修复+扩义：召唤计划行（含 Activate/RespondActivate——战斗母巢
                /// 主动召唤）也写「计划首格」——此前类型闸漏 Activate 致锚点行 [17] 恒 -1，
                /// 被 FoldEquivalentRows 误并成 1 行（AI 看不到站位选择）。
                Features[b + 17] = (a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                                    || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate)
                    ? a.PlacementCell
                    : -1;
                // v20 召唤计划维（计划 §5，NAction 18→20）：[18]=计划 id（0=默认/1..10=锚点〔v25〕/-1=非召唤）；
                // [19]=该计划落位后团结达标数（0..6/-1=默认行未估/非召唤）——站位计划与团结收益
                // 直接关联（拍板保留）。**类型闸必加**（2026-11-20 验收修复）：Attack/Guard/PlayLand/
                // TapCreature/EndTurn/DiscardChoice 等构造点不走 BuildTargetedRow，struct 默认 0
                // 会被误读为「默认召唤计划」——与 [17] 同款类型闸 + BuildTargetedRow 哨兵 -1 双保险。
                bool summonRow = a.SummonPlan >= 0
                    && (a.Type == TideActionType.PlayCard || a.Type == TideActionType.RespondPlay
                        || a.Type == TideActionType.Activate || a.Type == TideActionType.RespondActivate);
                Features[b + 18] = summonRow ? a.SummonPlan : -1;
                Features[b + 19] = summonRow ? a.SummonUnityHits : -1;
                // v22（2026-11-26 二期 S2a）动作语义补盲，NAction 20→26：
                // [20]=pickMode（0=普通行〔struct 默认〕/1=选项提交行〔macro：多步计划一次性完成〕/
                //   2=闸内选项步〔step 诊断〕）——选项行 Targets=空、[10] 语义保持；[20] 已进
                //   Signature 与折叠键（特征行含 [20] 自然入键），选项行不会与普通行误并。
                // [21..24]=该效果（a.Effect，与 [6]effectIdentity 同域——Activate/RespondActivate/
                //   VoluntaryTrigger/HeroSkill 行携带；PlayCard 行 Effect=null 恒 0，效果原子经
                //   卡身份通路可见）前 4 个原子的 AtomTypeIndex/4096（不足补 0；无效果行全 0）。
                //   动机：[6] 是 1024 池标量，玩家自组卡组时近似随机数——原子类型让「这条行在
                //   做什么」对未见卡可读（计划 §4 S2-3）。
                // [25]=原子数/16（钳 16；无效果=0）。
                Features[b + 20] = a.PickMode;
                var atoms = a.Effect?.Effects;
                if (atoms != null)
                {
                    for (int ai = 0; ai < 4; ai++)
                        Features[b + 21 + ai] = ai < atoms.Count && atoms[ai] != null
                            ? CardIdentityService.AtomTypeIndex(atoms[ai].Type.ToString()) / 4096f
                            : 0f;
                    Features[b + 25] = Math.Min(atoms.Count, 16) / 16f;
                }
            }
        }

        private static float ActionCost(TideAction a)
        {
            switch (a.Type)
            {
                case TideActionType.PlayCard:
                case TideActionType.RespondPlay:
                    return GameActions.GetCardCost(a.Card, a.ModeIndex, a.DynamicCounts).Total; // 动态数量：base×N 同表
                case TideActionType.Activate:
                case TideActionType.RespondActivate:
                case TideActionType.VoluntaryTrigger:
                case TideActionType.HeroSkill: // 技能发动费（2026-11-01 锚价现付定案）：与主动效果同价源现推
                    // 2026-11-15：动态数量行按本次所选 N 现推（base×N），与 Apply 的实际扣费同表
                    return CostDerivationService.DeriveElementCosts(a.Effect, 0, a.DynamicCounts).Total; // 效果费现推（主动/自愿桶发动时现付——L1 现推口径）
                default:
                    return 0f;
            }
        }

        // ===================================================== 辅助谓词（SimpleAI 同源口径） =====================================================

        private static int ModeCount(Card c)
        {
            if (!(c is CardWrapper w)) return 1;
            // 法术模式数（CostDerivationService 单源——P12 充能排除已随 2026-11-05 充能系统动作化改版失效）
            return Math.Max(1, CostDerivationService.GetModeCount(w.GetData()));
        }

        private static bool IsSpell(Card c)
            => c is IHasSupertype s && s.Supertype == Cardtype.Spell;

        // 费用可付性：GameActions.CanAfford（含 pending 声明承诺 + 统一混付口径）——消除动作掩码/引擎门槛分叉。

        private static List<EffectDefinition> GetEffectDefinitions(Card card)
        {
            if (!(card is CardWrapper wrapper)) return new List<EffectDefinition>();
            var data = wrapper.GetData();
            if (data?.Effects == null || data.Effects.Count == 0) return new List<EffectDefinition>();
            return CardEffectConverter.ConvertAll(data.Effects, data.ID);
        }

        // ---- 目标展开的 SimpleAI 镜像（ChooseTargets/FirstDomainEffect/DomainOfMode/BuildTargetCtx 同源） ----

        /// <summary>第一个带组合域的非主动效果定义（施放即结算才会随出牌自动跑）；
        /// None 模式（区域自结算类）跳过——不为其选目标。
        /// 法术（2026-10-15 改版）：效果全为主动、施放时抉择其一——modeIndex=效果序号，
        /// 目标展开按所选那条（其余效果本局不发动）。
        /// v8（2026-11-02）：None 过滤对逐原子口径（PerAtomTargets）豁免——选择参数在原子上
        ///（atom.domain/count——kinds 已 2026-11-30 退场），header None 不代表无交互原子。</summary>
        private static EffectDefinition FirstDomainEffect(Card card, int modeIndex)
        {
            var defs = GetEffectDefinitions(card);
            if (card.IsSpellCard())
            {
                // P12：modeIndex 索引非充能可施放列表（充能不算法术模式——与引擎
                // SpellCastAnchor/ResolveSpellEffects 同序；旧按全量 defs 取模式会错位到充能行）
                var castable = GameActions.GetCastableEffectDefinitions(card);
                if (castable.Count == 0) return null;
                var spellDef = castable[Math.Clamp(modeIndex, 0, castable.Count - 1)];
                if (spellDef == null) return null;
                if (spellDef.SelectionMode == SelectionMode.None && !spellDef.PerAtomTargets) return null;
                // 2026-11-30 2.5a：域判空=原子轴并集（TargetDomain 读取退役）
                return !EffectDomainResolver.IsEmpty(EffectDomainResolver.UnionAxisOf(spellDef)) ? spellDef : null;
            }
            foreach (var def in defs)
            {
                if (def.IsActivatedEffect) continue;
                if (def.SelectionMode == SelectionMode.None && !def.PerAtomTargets) continue;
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

        /// <summary>目标解析上下文（镜像引擎来源归因：法术效果来源=角色、场上卡效果来源=该卡）。
        /// sourceOverride：英雄技能=技能卡本体（与声明期收集 CollectEffectDeclarationTargetsAsync /
        /// 结算 PendingEffect.Source 同源——技能卡是法术卡，但效果来源不是角色）。</summary>
        private static EffectExecutionContext BuildTargetCtx(GameCore core, Player me, Card card,
            Entity sourceOverride = null)
        {
            return new EffectExecutionContext
            {
                Source = sourceOverride ?? (card.IsSpellCard() ? (Entity)me : card),
                Controller = me,
                ZoneManager = core.ZoneManager,
                ElementPool = core.ElementPool,
                ModeIndex = 0,
            };
        }
    }
}
