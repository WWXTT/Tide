using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：弃牌选择/拾取步/交互变体/召唤交互行；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>P3（2026-11-19 §4.1 建）手牌上限弃牌行——**独立枚举口**（非主动作流）：
        /// 驱动（TideHeadlessDriver）在 HandLimitDiscardGate 挂起时停靠调用。A0（2026-11-24
        /// 回到一期训练目标·逐张弃）改为**每张手牌一行**（Targets=单卡、特征 [10]=1、[3]=该卡槽、
        /// [14..17]=-1）；原「over 张组合行 + MaxDiscardRows=24 截断 + 默认组兜底」随
        /// 「一次选完 over 张」旧语义废弃（over→剩余张数只剩引擎侧元数据，不再进枚举签名）。
        /// 恒至少一行（空手防御行：无目标，交引擎兜底弃第一张）。</summary>
        public static LegalActionEnumerator EnumerateDiscardChoices(GameCore core, Player me,
            IReadOnlyList<Card> hand)
        {
            var lae = new LegalActionEnumerator { _core = core, _me = me };
            var cards = new List<Card>();
            if (hand != null)
                foreach (var c in hand)
                    // 不滤 IsAlive：枚举不设这道多余的闸。旧注释「手牌卡 IsAlive=false 是常态」已废弃（2026-12-09）——
                    // 那只是死过 / 被献过又被回收回手的牌；同日引擎修复后卡进手牌一律复位 IsAlive=true（Zones.cs 进手牌复位）。
                    if (c != null) cards.Add(c);
            if (cards.Count == 0)
            {
                lae.Actions.Add(new TideAction { Type = TideActionType.DiscardChoice, SourceIndex = -1, TargetIndex = -1, PicksRemaining = 0 });
                return lae;
            }

            foreach (var c in cards)
            {
                lae.Actions.Add(new TideAction
                {
                    Type = TideActionType.DiscardChoice,
                    Targets = new List<Entity> { c },
                    SourceIndex = -1,
                    TargetIndex = TideObservation.IndexOfCard(core, me, c),
                    TargetKindCode = 1,
                    PicksRemaining = 1, // A6：每步弃 1 张（构造点不走 BuildTargetedRow，显式哨兵）
                });
            }
            // P7（2026-12-04 §16）：绿循环卡组的手牌上限弃牌加 keep 判据——非保留牌够张数时
            // 只露非保留行（沃土/最后一张归根·阿格洛斯/当前段 keep 集不会被随机弃掉）。
            // 必须在 BuildFeatures 之前（行序确定后一次性建特征，避免重建错位）。
            ApplyGreenDiscardKeep(lae.Actions, core, me, cards);
            lae.BuildFeatures();
            return lae;
        }

        /// <summary>A6（2026-11-24 逐目标单选）闸内拾取步行枚举——**独立枚举口**（镜像
        /// EnumerateDiscardChoices 的停靠生命周期）：驱动 BuildResult 在 TargetPickGate.HasPending
        /// 时调用。行集=当前 spec 的**剩余候选**（1 目标/行；[10]=计划含可变=-1 / 否则 Fixed 剩余
        /// 总数）+（Variable 且已选≥1 且定格后可付完成）**提交行**（Targets=规范化已选、[10]=0、
        /// [5]=当前选择实价 base×N）。不折叠/不摘除/无兜底行；闸内表恒非空（防御性强制提交行保底）。
        /// 交互参数/落格/召唤计划随 prototype（首步行已带——模型在首步行已选定变体）。</summary>
        public static LegalActionEnumerator EnumeratePickSteps(GameCore core, Player me)
        {
            var lae = new LegalActionEnumerator { _core = core, _me = me };
            var plan = TargetPickGate.PendingPlan;
            if (plan == null)
                return lae; // 防御：空表（调用方 AppendFallback 兜底——不应发生）
            var proto = TargetPickGate.Prototype;
            int cur = TargetPickGate.CurrentSpecIndex;
            if (cur < 0)
                return lae; // 防御：序列已收口（不应发生——驱动收口即清闸）
            var spec = plan.Specs[cur];
            var picked = TargetPickGate.Picked;
            int remaining = plan.FixedRemaining(picked);
            int curPicked = picked[cur] != null ? picked[cur].Count : 0;
            bool candidateAffordable = TargetPickGate.CompletionExists(core, me, plan, picked, cur, 1);
            int firstModel = plan.FirstModelSpecIndex();

            foreach (var c in spec.Candidates)
            {
                if (TargetPickGate.AlreadyPicked(cur, c)) continue;
                if (!candidateAffordable) break; // 可付性只看数量与候选个体无关——一次判定整体收口
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    new List<Entity> { c }, proto.ResponseContext, proto.Effect,
                    plan.FirstSpecIsReference && cur == firstModel ? c : proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.PicksRemaining = plan.HasVariable ? -1 : remaining; // 固定计划：剩余总数（末步=1）
                row.PickMode = 2; // v22 S2a：闸内选项步（step 路径诊断标记，特征 [20]）
                lae.Actions.Add(row);
            }
            if (spec.Variable && curPicked >= 1
                && TargetPickGate.CompletionExists(core, me, plan, picked, cur, 0))
            {
                var sofar = TargetPickGate.CanonicalSoFar();
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    sofar, proto.ResponseContext, proto.Effect, proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.DynamicCounts = TargetPickGate.BuildCountsForCurrent(); // [5] 实价 base×N 可见
                row.PicksRemaining = 0; // 提交行：本步不选目标，只提交当前选择
                row.PickMode = 2;       // v22 S2a：闸内选项步（提交行同属 step 路径）
                lae.Actions.Add(row);
            }
            if (lae.Actions.Count == 0)
            {
                // 防御：候选尽/全不可付而提交行缺位——强制提交当前选择（引擎终审）
                var sofar = TargetPickGate.CanonicalSoFar();
                var row = lae.BuildTargetedRow(proto.Type, proto.Card, proto.ModeIndex, proto.SourceIndex,
                    sofar, proto.ResponseContext, proto.Effect, proto.Reference);
                CopyProtoExtras(proto, ref row);
                row.DynamicCounts = TargetPickGate.BuildCountsForCurrent();
                row.PicksRemaining = 0;
                row.PickMode = 2; // v22 S2a：闸内选项步（防御强制提交行同标记）
                lae.Actions.Add(row);
            }
            lae.BuildFeatures();
            return lae;
        }

        /// <summary>prototype 随行字段拷贝（交互参数/落格/召唤计划/守卫/待发——首步行选定的变体）。
        /// TideAction 是 struct——row 必须 ref（按值改副本会被丢）。ReferenceIndex 不拷
        ///（BuildTargetedRow 已按本行 reference 现算）。</summary>
        private static void CopyProtoExtras(TideAction proto, ref TideAction row)
        {
            row.Interaction = proto.Interaction;
            row.PlacementCell = proto.PlacementCell;
            row.SummonPlan = proto.SummonPlan;
            row.SummonUnityHits = proto.SummonUnityHits;
            row.Pending = proto.Pending;
            row.AttackInstance = proto.AttackInstance;
            row.Guarder = proto.Guarder;
            // 信念批次（2026-12-04）：预言行分组/类别随原型拷贝（闸内拾取步行仍可被信念改选）
            row.ProphecyType = proto.ProphecyType;
            row.ProphecyGroup = proto.ProphecyGroup;
        }

        // ===================================================== P1（2026-11-19 v0.3）移动/宣言交互行 =====================================================

        /// <summary>含移动/宣言/预言原子的效果的交互参数展开（v0.3 §3.1/§4.2；信念批次 2026-12-04）：
        /// 返回 null=效果无这三类原子（行原样单行）；空表=不可用（无空格/多目标移动——
        /// 该效果不产生行，AI 不发动，不白付）；非空=逐参数一行。
        /// 移动=单目标 v1（targets 中恰 1 个己方战场单位；多目标/无目标不枚举，v0.3 §8），
        /// 行=目标×合法空格（MoveUnitRules 单源，≤MaxMoveRows）；
        /// 宣言（2026-12-04 用户定案）=**每候选一行**（检索=己方牌库去重名、多行；强夺/窃取=
        /// RevealedNameMemory 见过的对手该区名字中分数最高的一名、至多 1 行；[16]=候选序号 0..15）；
        /// 候选空仍产一行空宣言（可打牌、空转）。
        /// 预言类别=2026-12-04 二次定案：`ProphecyTypeMemory` 取对手展示/打出类别最高，
        /// **只产一行** Type:*（[16]=0）；行带 ProphecyType/Group 仅走协议/诊断。
        /// 移动/宣言并存时仍只展开移动格（现表无并存卡，防御路径）；预言与二者并存取笛卡尔。</summary>
        private static List<InteractionParams> InteractionVariants(GameCore core, Player me, Card card,
            EffectDefinition def, List<Entity> targets, out List<string> declaredNames, int prophecyGroup = 0)
        {
            declaredNames = null;
            AtomicEffectInstance moveAtom = null, declareAtom = null, prophecyAtom = null;
            if (def?.Effects != null)
                foreach (var a in def.Effects)
                {
                    if (a == null) continue;
                    if (a.Type == AtomicEffectType.MoveUnit && moveAtom == null) moveAtom = a;
                    if ((a.Type == AtomicEffectType.SearchDeck
                         || a.Type == AtomicEffectType.DeclareHand
                         || a.Type == AtomicEffectType.DeclareDeck)
                        && string.IsNullOrWhiteSpace(a.StringValue) && declareAtom == null) declareAtom = a;
                    // 预言类别（2026-12-04 二次定案）：ProphecyTypeMemory 选一行，编码仍用
                    // ProphecyHandlerUtil.TypeOptions 的 Type:* 三值；消费口 AskDimensionAsync 读 DeclaredName
                    if (a.Type == AtomicEffectType.ProphecyNextCard && prophecyAtom == null) prophecyAtom = a;
                }
            if (moveAtom == null && declareAtom == null && prophecyAtom == null) return null;

            // 2026-12-04 用户定案：预言类别改 C# 规则（ProphecyTypeMemory 取对手展示/打出类别最高分），
            // **只产一行** Type:*（不再三选一让模型挑）；[16]=0，ProphecyType/Group 仅走协议。
            // 与移动/宣言并存时在文末统一取笛卡尔（现表无并存卡，防御路径）。
            List<InteractionParams> prophecyVariants = null;
            List<string> prophecyNames = null;
            if (prophecyAtom != null)
            {
                int type = ProphecyTypeMemory.Predict(me.Opponent);
                string name = type switch
                {
                    1 => "Type:Spell",
                    2 => "Type:Enchantment",
                    _ => "Type:Creature",
                };
                prophecyNames = new List<string> { name };
                prophecyVariants = new List<InteractionParams>
                {
                    new InteractionParams
                    {
                        DeclaredName = name,
                        ProphecyType = type + 1,
                        ProphecyGroup = prophecyGroup,
                    },
                };
                if (moveAtom == null && declareAtom == null)
                {
                    declaredNames = prophecyNames;
                    return prophecyVariants;
                }
            }

            // 移动：单目标 v1——targets 恰 1 个己方战场单位才有落格可言
            List<(int x, int z)> cells = null;
            if (moveAtom != null)
            {
                Card unit = null;
                int units = 0;
                if (targets != null)
                    foreach (var t in targets)
                        if (t is Card c && c.IsAlive && c.GetZone() == Zone.Battlefield
                            && ReferenceEquals(c.GetController() ?? c.GetOwner(), me))
                        {
                            unit = c;
                            units++;
                        }
                if (units == 0)
                {
                    // 单目标免弹档（AutoTake）：行 Targets=null（引擎自动取首候选）——从 spec 计划
                    // 取该原子候选定落格单位（AutoTake=候选≤需求，need=1 时恰 1 个；行内 Targets
                    // 保持 null，结算期引擎自动解析出同一单位 + Interaction 落格）
                    var ctx = BuildTargetCtx(core, me, card);
                    var spec = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx)
                        .FirstOrDefault(s => ReferenceEquals(s.Atom, moveAtom));
                    if (spec?.Candidates != null)
                        foreach (var cand in spec.Candidates)
                            if (cand is Card c2 && c2.IsAlive && c2.GetZone() == Zone.Battlefield
                                && ReferenceEquals(c2.GetController() ?? c2.GetOwner(), me))
                            {
                                unit = c2;
                                units++;
                            }
                }
                if (units != 1)
                {
                    // 修复（2026-11-19 反馈）：多目标/无目标移动不展开落格（v0.3 §8）——但**宣言/预言
                    // 变体不受牵连**：无移动维继续走宣言/预言路径（此前整效果弃行=同卡宣言被移动拖死）；
                    // 纯移动效果维持不产生行（无格可指=不发动，不白付）。
                    if (declareAtom == null && prophecyAtom == null) return new List<InteractionParams>();
                    cells = null;
                }
                else
                {
                    cells = GameBoard.MoveUnitRules.LegalDestinations(unit);
                    if (cells.Count == 0) return new List<InteractionParams>(); // 无空格不发动
                    if (cells.Count > MaxMoveRows) cells = cells.Take(MaxMoveRows).ToList();
                }
            }

            // 2026-12-04 用户定案：宣言每候选一行——检索=己方牌库去重名（多行让模型选）；
            // 强夺/窃取=RevealedNameMemory 见过的对手该区名字中分数最高的一名（至多 1 行）。
            // [16]=候选序号（沿用既有 declaredNameIndex，不新增特征维）；候选空保留单行空宣言。
            var declareNames = declareAtom != null ? DeclarationCandidates.For(core, me, declareAtom) : null;
            if (declareNames != null && declareNames.Count > DeclarationCandidates.MaxCandidates)
                declareNames.RemoveRange(DeclarationCandidates.MaxCandidates,
                    declareNames.Count - DeclarationCandidates.MaxCandidates);

            var variants = new List<InteractionParams>();
            if (cells != null)
                foreach (var cell in cells)
                    variants.Add(new InteractionParams { MoveX = cell.x, MoveZ = cell.z });
            if (declareAtom != null && cells == null)
            {
                if (declareNames != null && declareNames.Count > 0)
                {
                    for (int i = 0; i < declareNames.Count; i++)
                        variants.Add(new InteractionParams { DeclaredName = declareNames[i], DeclaredIndex = i });
                    declaredNames = declareNames;
                }
                else
                {
                    // 候选空：保留「可打这张牌、空宣言=空转」旧口径（2026-11-29）。
                    variants.Add(new InteractionParams());
                }
            }

            // P3-4.2：预言类别与移动/宣言并存（现表无，防御）——笛卡尔（宣言名位给类别档）
            if (prophecyVariants != null)
            {
                var mixed = new List<InteractionParams>();
                if (variants.Count == 0) variants.Add(new InteractionParams());
                foreach (var v in variants)
                    foreach (var pv in prophecyVariants)
                        mixed.Add(new InteractionParams
                        {
                            DeclaredName = pv.DeclaredName,
                            MoveX = v.MoveX, MoveZ = v.MoveZ,
                            ProphecyType = pv.ProphecyType,
                            ProphecyGroup = pv.ProphecyGroup,
                        });
                declaredNames = prophecyNames;
                return mixed;
            }
            return variants;
        }

        /// <summary>（P2 2026-11-19 §3.1）永久物落格候选：BoardLayout.UnitCells(己方) 中**空格**的
        /// 格下标（0..9，≤MaxPlaceRows）。仅生物/结界（法术不占单位区格）。
        /// 棋盘未装配（无头/服务器）=几何全格（占用不可知——声明侧不裁，引擎首格兜底；
        /// Apply 侧无棋盘自然不 Pin）。返回 null=非落格行（法术，单行直发）。
        /// v20：空格判定改走单源 SummonPlacementRules.FreeCells（与召唤落位计划共用口径）。</summary>
        private static List<int> PlacementCellChoices(GameCore core, Player me, Card card)
        {
            if (card == null || card.IsSpellCard()) return null;
            var board = GameBoard.MoveUnitRules.Current;
            if (board == null)
            {
                // 无棋盘：几何全格（占用不可知——声明侧不裁，≤MaxPlaceRows）
                int ownerIdx = ReferenceEquals(core.Player1, me) ? 0 : 1;
                var geo = GameBoard.BoardLayout.UnitCells(ownerIdx);
                var all = new List<int>();
                for (int i = 0; i < geo.Count && all.Count < MaxPlaceRows; i++) all.Add(i);
                return all;
            }
            var free = GameBoard.SummonPlacementRules.FreeCells(board, me);
            if (free.Count > MaxPlaceRows) free = free.Take(MaxPlaceRows).ToList();
            return free;
        }

        /// <summary>主序列含召唤衍生物原子（v20 2026-11-20 计划 §3.3）：该动作的召唤带落位计划——
        /// 召唤是不可组合原子（MountKinds.NoCompose，2026-11-29 收紧；新合成器不与其他原子同槽，
        /// 历史数据兼容扫描）；计划行展开见 EmitSummonPlanRows，
        /// 结算期 SummonTokenHandler 消费 Interaction.SummonCells。</summary>
        private static bool HasMainSummon(EffectDefinition def)
            => def?.Effects != null
               && def.Effects.Any(a => a != null && a.Type == AtomicEffectType.SummonToken);

        /// <summary>（P1 v0.3 / P2 / v20 计划 §3.3）按目标集出行：无交互原子的效果单行直发；
        /// 含移动/宣言原子的效果逐交互参数一行（变体空集=不产生行）；**永久物（生物/结界）再乘
        /// 落格维一行一格**（PlacementCell=UnitCells 下标，特征 [17]；无空格=该行不产生——上层
        /// HasBattlefieldSpace 已闸满区）。
        /// v20 召唤落位计划行（2026-11-20 计划）：主序列含召唤原子的**法术出牌/主动发动**效果
        ///（非永久物出牌——永久物召唤以自身钉格为聚集核走默认计划）按「默认计划 1 行 + 每空格
        /// 锚点计划各 1 行」展开（合计 ≤MaxSummonRows=12；去重同序列留首；候选空=0 行=不发动）。
        /// 每行带 Interaction.SummonCells（结算期 SummonTokenHandler 逐只按序落位）、
        /// SummonPlan（0=默认/1..9=锚点，特征 [18]）、SummonUnityHits（PredictUnityHits，
        /// 特征 [19]）、PlacementCell=计划首格（特征 [17]——含 Activate 行，防 FoldEquivalentRows 误并）。
        /// 特征 [14]/[15]/[16]/[17]/[18]/[19] 由 BuildFeatures 读取。</summary>
        private void AddRowsWithInteraction(GameCore core, Player me, EffectDefinition def,
            TideActionType type, Card card, int modeIndex, int sourceSlot, List<Entity> targets,
            bool response = false, Entity reference = null, EffectDefinition effect = null,
            TargetPickPlan pickPlan = null, bool pickMacro = false)
        {
            var variants = InteractionVariants(core, me, card, def, targets, out var declaredNames,
                ++_prophecyGroupSeq);
            if (variants != null && variants.Count == 0) return; // 交互不可用（空格/候选空/多目标移动）

            // v20 召唤计划行：独立分流（不入 InteractionVariants——不污染宣言/移动/预言路径；
            // 召唤为不可组合原子（NoCompose，2026-11-29）——新组合器不与其它原子同槽，恒无宣言/移动变体）。
            // 永久物出牌仍走 P2 落格行（下方）。
            bool permanentPlay = (type == TideActionType.PlayCard || type == TideActionType.RespondPlay)
                                 && card != null && !card.IsSpellCard();
            if (HasMainSummon(def) && !permanentPlay)
            {
                EmitSummonPlanRows(core, me, def, type, card, modeIndex, sourceSlot, targets,
                    response, reference, effect, pickPlan, pickMacro);
                return;
            }

            // P2：落格维（仅 PlayCard/RespondPlay 的永久物行；Activate/技能不落格）
            List<int> placeCells = null;
            if ((type == TideActionType.PlayCard || type == TideActionType.RespondPlay)
                && (variants == null || variants.Count <= 1))
                placeCells = PlacementCellChoices(core, me, card);
            if (placeCells != null && placeCells.Count == 0) return; // 满区无空格（防御——上层已闸）

            void Emit(InteractionParams inter)
            {
                if (placeCells == null)
                {
                    var row0 = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                        reference);
                    row0.Interaction = inter;
                    if (inter != null)
                    {
                        row0.ProphecyType = inter.ProphecyType;
                        row0.ProphecyGroup = inter.ProphecyGroup;
                    }
                    if (inter != null && declaredNames != null)
                        inter.DeclaredIndex = Math.Min(declaredNames.IndexOf(inter.DeclaredName), 15);
                    AttachPickPlan(ref row0, pickPlan); // A6：多步计划随行（struct 须 ref——按值改副本会被丢）
                    if (pickMacro) row0.PickMode = 1;   // v22 S2a：选项提交行（Targets=null+Plan）
                    Actions.Add(row0);
                    return;
                }
                foreach (var ci in placeCells)
                {
                    var row = BuildTargetedRow(type, card, modeIndex, sourceSlot, targets, response, effect,
                        reference);
                    row.Interaction = inter;
                    if (inter != null)
                    {
                        row.ProphecyType = inter.ProphecyType;
                        row.ProphecyGroup = inter.ProphecyGroup;
                    }
                    if (inter != null && declaredNames != null)
                        inter.DeclaredIndex = Math.Min(declaredNames.IndexOf(inter.DeclaredName), 15);
                    row.PlacementCell = ci; // P2：格下标 0..9（特征 [17]；v25 战场 10 格）
                    AttachPickPlan(ref row, pickPlan); // A6：多步计划随行（含落格变体各自行）
                    if (pickMacro) row.PickMode = 1;   // v22 S2a：选项提交行（各落格变体各自一条）
                    Actions.Add(row);
                }
            }

            if (variants == null) Emit(null);
            else foreach (var v in variants) Emit(v);
        }

        /// <summary>A6（2026-11-24 逐目标单选）：首步行挂接多步计划——
        /// PicksRemaining=计划需选总数（≥2）；含可变数量 spec=-1（开放步数哨兵）。
        /// TideAction 是 struct——必须 ref 传入，否则改的是副本。</summary>
        private static void AttachPickPlan(ref TideAction row, TargetPickPlan plan)
        {
            if (plan == null) return;
            row.PickPlan = plan;
            row.PicksRemaining = plan.HasVariable ? -1 : plan.FixedTotal;
        }
    }
}
