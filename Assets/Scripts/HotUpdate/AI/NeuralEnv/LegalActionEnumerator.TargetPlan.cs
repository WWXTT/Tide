using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.Attribute;

namespace CardCore.AI.NeuralEnv
{
        // D4 拆分（2026-12-02）：指向性行构造与多步计划：BuildTargetedRow/TargetSet/计划发射；类本体、字段与枚举入口仍在 LegalActionEnumerator.cs。
    public sealed partial class LegalActionEnumerator
    {
        /// <summary>带目标组合的动作行构造（PlayCard/RespondPlay/Activate/RespondActivate）：
        /// 填 Target 兼容别名、槽位与目标类别特征。reference=参照角色选位镜像（步5 §3.5——
        /// Reference Enumerate spec 的选择结果带进动作行，特征 [11] 编码；null=无参照）。
        /// A6（2026-11-24）：PicksRemaining 单步行默认哨兵化（有目标=1/无目标=0）——
        /// 首步行/提交行由 AttachPickPlan / EnumeratePickSteps 显式覆盖。</summary>
        private TideAction BuildTargetedRow(TideActionType type, Card card, int modeIndex, int sourceSlot,
            List<Entity> targets, bool response = false, EffectDefinition effect = null, Entity reference = null)
        {
            var a = new TideAction
            {
                Type = type,
                Card = card,
                ModeIndex = modeIndex,
                Targets = targets,
                Effect = effect,
                SourceIndex = sourceSlot,
                ResponseContext = response,
                Reference = reference,
                ReferenceIndex = reference is Card rc ? TideObservation.IndexOfCard(_core, _me, rc) : -1,
            };
            a.PlacementCell = -1; // P2：落格行由展开层写格下标（struct 默认 0 须显式哨兵化）
            a.SummonPlan = -1;    // v20：召唤计划行由 EmitSummonPlanRows 写（哨兵化同理）
            a.SummonUnityHits = -1;
            a.PicksRemaining = targets != null && targets.Count > 0 ? 1 : 0; // A6：单步行默认
            if (targets != null && targets.Count > 0)
            {
                a.Target = targets[0];
                a.TargetIndex = targets[0] is Card tc ? TideObservation.IndexOfCard(_core, _me, tc) : -1;
                a.TargetKindCode = targets[0] is Card ? 1 : (ReferenceEquals(targets[0], _me) ? 3 : 2);
            }
            else
            {
                a.TargetIndex = -1;
                a.TargetKindCode = 0;
            }
            return a;
        }

        // ===================================================== 目标展开（镜像 SimpleAI.ChooseTargets 口径） =====================================================

        /// <summary>目标集合行（2026-11-15 目标选择对齐；**A6 2026-11-24 逐目标单选改版**）：
        /// Targets=预选目标集（null=引擎自动解析；单步行=计划序拼接含 Forced 占位；首步行=单候选）。
        /// Counts 随组合/子集/前缀行退役删除——动态数量的 Counts 由 TargetPickGate 提交时重建。</summary>
        private readonly struct TargetSet
        {
            public readonly List<Entity> Targets;
            /// <summary>A6 多步拾取计划（null=单步行/引擎自动——可直发 Apply）。</summary>
            public readonly TargetPickPlan Plan;
            /// <summary>v22 S2a：macro=选项提交行（Targets=null + Plan；EmitFromPlan 的
            /// macro/both 模式产，行构造层置 PickMode=1）。</summary>
            public readonly bool Macro;
            public TargetSet(List<Entity> targets) { Targets = targets; Plan = null; Macro = false; }
            public TargetSet(List<Entity> targets, TargetPickPlan plan, bool macro = false)
            { Targets = targets; Plan = plan; Macro = macro; }
        }

        /// <summary>出牌目标展开（PlayCard/RespondPlay 共用）：FirstDomainEffect 找带组合域的施放即结算效果，
        /// 按其 SelectionMode 展开；无目标效果返回 [null]（单行，引擎自动解析）。</summary>
        private static List<TargetSet> ExpandCardTargets(GameCore core, Player me, Card card, int modeIndex)
        {
            var result = new List<TargetSet>();
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null)
            {
                result.Add(default); // 无需选目标 → 引擎自动
                return result;
            }
            ExpandDefinitionTargets(core, me, card, def, modeIndex, result);
            // A6：动态数量可付性预滤随 Counts 退役——改为 EmitFromPlan 内的可付完成存在性检查
            //（TargetPickGate.CompletionExists）；全不可付时上方已兜底默认行
            if (result.Count == 0) result.Add(default);
            return result;
        }

        /// <summary>按效果定义的目标模式展开（**A6 2026-11-24 逐目标单选改版**；v8/2026-11-15 的
        /// 组合/子集/前缀行口径已退役）：两口径（PerAtomTargets 逐原子 / header 域共享）都先构建
        /// <see cref="TargetPickPlan"/>（CollectSpecPlan / SelectionMode 单源），再由
        /// <see cref="EmitFromPlan"/> 按计划出行——剩余恰 1 步=旧行形逐候选一行；多步/含可变=
        /// 首步行（逐候选 1 目标/行，驱动开 TargetPickGate 累积）；纯 Forced/全自动=单行占位。</summary>
        private static void ExpandDefinitionTargets(GameCore core, Player me, Card card, EffectDefinition def,
            int modeIndex, List<TargetSet> sink, Entity sourceOverride = null)
        {
            var plan = def.PerAtomTargets
                ? BuildPerAtomPlan(core, me, card, def, sourceOverride)
                : BuildHeaderPlan(core, me, card, def, modeIndex, sourceOverride);
            EmitFromPlan(core, me, plan, sink);
            if (sink.Count == 0) sink.Add(default); // 全自动/无域/全不可付 → 单行 null（引擎自解析）
        }

        /// <summary>参照角色选位（步5 §3.5）：效果 spec 计划首个 Enumerate spec 为 Reference 时，
        /// 行内 Targets 首个选位即参照（v1 单参照）——镜像进 TideAction.Reference/ReferenceIndex
        /// 供特征 [11] 编码（AI 枚举了参照，特征里必须看得到，否则等于没学）。
        /// null=非参照先行卡（普通目标行）。</summary>
        private static Entity ReferencePickOf(GameCore core, Player me, Card card, int modeIndex, List<Entity> targets)
        {
            if (targets == null || targets.Count == 0) return null;
            var def = FirstDomainEffect(card, modeIndex);
            if (def == null || !def.PerAtomTargets) return null;
            var ctx = BuildTargetCtx(core, me, card);
            var plan = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx);
            var first = plan.FirstOrDefault(s => s.AiMode == CardCore.Attribute.AiPickMode.Enumerate);
            return first != null && first.Role == CardCore.Attribute.TargetSpecRole.Reference
                ? targets[0] : null;
        }

        /// <summary>逐原子拾取计划构建（A6 2026-11-24 逐目标单选；v8/步5/2026-11-15/P0 历史口径收敛）：
        /// 按 CollectSpecPlan 规格**仅取 AiMode=Enumerate 的 spec**，逐 spec 分档——
        /// 任意数量（-1）/动态数量（-3）= <see cref="TargetPickPlan.SpecKind.Variable"/>（prefix 原子
        /// 候选过 HeroSkillTargetPolicy 共享序——「祭几张」型自由拾取）；AutoTake∧effCount&lt;=1=跳过
        /// （引擎自动取，无占位）；AutoTake= Forced（前 N 候选占位）；选一= Fixed(1)；选 N= Fixed(k)
        ///（k&gt;候选数=丢弃该 spec——旧组合枚举无组合口径）。计划序=specs 收集序
        ///（=引擎预选队列消费序，提交行 Targets 顺序单源）。无模型 spec 返回 null。</summary>
        private static TargetPickPlan BuildPerAtomPlan(GameCore core, Player me, Card card, EffectDefinition def,
            Entity sourceOverride)
        {
            var ctx = BuildTargetCtx(core, me, card, sourceOverride);
            var specs = CardCore.Attribute.EffectHandlerRegistry.CollectSpecPlan(def, ctx)
                .Where(s => s.AiMode == CardCore.Attribute.AiPickMode.Enumerate)
                .ToList();
            if (specs.Count == 0) return null;

            var plan = new TargetPickPlan
            {
                AtomCount = def.Effects?.Count ?? 0,
                Def = def,
                FirstSpecIsReference = specs[0].Role == CardCore.Attribute.TargetSpecRole.Reference,
                Key = $"{card?.ID ?? "-"}/{def?.Id ?? "-"}",
            };
            foreach (var spec in specs)
            {
                var cands = spec.Candidates ?? new List<Entity>();
                bool dynamic = spec.EffCount == AtomicEffectInstance.DynamicTargetCount;
                if (spec.EffCount == -1 || dynamic)
                {
                    // P0（2026-11-19 无域原子目标）：牺牲/蛰伏候选过共享 policy 序（排除归根/场上
                    // 阿格洛斯、蛰伏滤未横置池地）——顺序单源 CardCore.AI.HeroSkillTargetPolicy
                    //（A6 起由 prefix-k 收窄行改自由拾取，提交时按该序规范化=旧前缀行序兼容）。
                    List<Entity> ordered = cands;
                    if (NoDomainTargetScopes.IsPrefixAtom(spec.Atom, def))
                        ordered = spec.Atom.Type == AtomicEffectType.Sacrifice
                            ? HeroSkillTargetPolicy.OrderSacrifice(core, me, cands)
                            : HeroSkillTargetPolicy.OrderDormancy(core, me, cands);
                    if (ordered.Count == 0) continue; // 空 Variable=丢弃（旧子集行 0 行口径）
                    plan.Specs.Add(new TargetPickPlan.Spec
                    {
                        Kind = TargetPickPlan.SpecKind.Variable,
                        Candidates = ordered,
                        AtomIndex = dynamic ? spec.AtomIndex : -1,
                        Dynamic = dynamic, // -3：提交行重建 Counts（base×N 计价）
                    });
                    plan.HasVariable = true;
                    plan.HasDynamic |= dynamic;
                }
                else if (spec.AutoTake && spec.EffCount <= 1)
                {
                    continue; // 单目标免弹档：不预选、无占位（引擎自动取）
                }
                else if (spec.AutoTake)
                {
                    var forced = new List<Entity>(); // 候选≤需求的选 N 档：占位=前 N 候选（与引擎 AutoTake 同取值）
                    for (int i = 0; i < cands.Count && i < spec.EffCount; i++) forced.Add(cands[i]);
                    if (forced.Count == 0) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    {
                        Kind = TargetPickPlan.SpecKind.Forced,
                        Candidates = cands,
                        ForcedTargets = forced,
                    });
                }
                else if (spec.EffCount <= 1)
                {
                    if (cands.Count == 0) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    { Kind = TargetPickPlan.SpecKind.Fixed, K = 1, Candidates = cands });
                }
                else
                {
                    // 选 N：候选≤需求已由 AutoTake 吸收（ShouldAutoTake）；k>候选数=丢弃（旧口径无组合）
                    if (spec.EffCount > cands.Count) continue;
                    plan.Specs.Add(new TargetPickPlan.Spec
                    { Kind = TargetPickPlan.SpecKind.Fixed, K = spec.EffCount, Candidates = cands });
                }
            }
            foreach (var s in plan.Specs)
                if (s.Kind == TargetPickPlan.SpecKind.Fixed) plan.FixedTotal += s.K;
            return plan.Specs.Count > 0 ? plan : null;
        }

        /// <summary>header 域共享口径计划构建（A6 2026-11-24；旧 SelectionMode 分支收敛）：
        /// 无域/None/随机 → null（单行交引擎）；Whole/WholeUnion 与全取兜底（need≤0 或 ≥候选）=
        /// Forced 全取；选一 = Fixed(1)；任意数量（-1）= Variable（非动态——目标集即选择结果，
        /// 无 base×N 计价）；Multiple/MultipleUnion = Fixed(k)。
        /// 候选 = ResolveCandidates（与引擎 ResolveCompositionTargetsAsync / SimpleAI.ChooseTargets 同源）。</summary>
        private static TargetPickPlan BuildHeaderPlan(GameCore core, Player me, Card card, EffectDefinition def,
            int modeIndex, Entity sourceOverride)
        {
            var domain = DomainOfMode(def, modeIndex);
            if (domain == null || EffectDomainResolver.IsEmpty(domain) || def.SelectionMode == SelectionMode.None) return null;
            var ctx = BuildTargetCtx(core, me, card, sourceOverride);
            var candidates = CardCore.Attribute.EffectHandlerRegistry.ResolveCandidates(domain, def.TargetFilter, ctx);
            if (candidates == null || candidates.Count == 0) return null;

            var plan = new TargetPickPlan { Def = def, Key = $"{card?.ID ?? "-"}/{def?.Id ?? "-"}" };
            void AddForced()
            {
                plan.Specs.Add(new TargetPickPlan.Spec
                {
                    Kind = TargetPickPlan.SpecKind.Forced,
                    Candidates = candidates,
                    ForcedTargets = new List<Entity>(candidates), // 全取占位（不弹选择）
                });
            }
            if (def.SelectionMode == SelectionMode.Whole || def.SelectionMode == SelectionMode.WholeUnion)
            {
                AddForced();
                return plan;
            }
            if (def.RandomTarget) return null; // 随机自动抽取：单行交引擎
            if (SelectionModeRules.IsPickOne(def.SelectionMode))
            {
                plan.Specs.Add(new TargetPickPlan.Spec
                { Kind = TargetPickPlan.SpecKind.Fixed, K = 1, Candidates = candidates });
                plan.FixedTotal = 1;
                return plan;
            }
            if (def.TargetCount == -1)
            {
                // 任意数量（2026-11-15 对齐人类「任意数量」窗）→ 可变拾取（非动态）
                plan.Specs.Add(new TargetPickPlan.Spec
                { Kind = TargetPickPlan.SpecKind.Variable, Candidates = candidates });
                plan.HasVariable = true;
                return plan;
            }
            int need = def.TargetCount;
            if (need <= 0 || need >= candidates.Count)
            {
                AddForced(); // 未声明/超出候选 → 全取兜底
                return plan;
            }
            plan.Specs.Add(new TargetPickPlan.Spec
            { Kind = TargetPickPlan.SpecKind.Fixed, K = need, Candidates = candidates });
            plan.FixedTotal = need;
            return plan;
        }

        /// <summary>按计划出行（A6 2026-11-24 逐目标单选）：
        /// ① 纯 Forced（引擎代选占位/全取）→ 单行 Targets=占位拼接（旧全取行口径）；
        /// ② 剩余恰 1 步且无可变 → 旧行形：逐候选一行，Targets=计划序拼接（Forced 占位在位）；
        /// ③ 多步/含可变 → **首步行**：首个模型 spec 逐候选（1 目标/行）+ 计划引用（驱动开闸累积）；
        /// 动态可付完成存在性预检（全不可付 → 0 行 → 调用方兜底默认行，旧 RemoveAll 空→default 口径）。</summary>
        private static void EmitFromPlan(GameCore core, Player me, TargetPickPlan plan, List<TargetSet> sink)
        {
            if (plan == null || plan.Specs.Count == 0) return;
            if (plan.FixedTotal == 0 && !plan.HasVariable)
            {
                sink.Add(new TargetSet(CanonicalForced(plan)));
                return;
            }
            if (plan.FixedTotal == 1 && !plan.HasVariable)
            {
                for (int i = 0; i < plan.Specs.Count; i++)
                {
                    var s = plan.Specs[i];
                    if (s.Kind != TargetPickPlan.SpecKind.Fixed) continue;
                    foreach (var c in s.Candidates)
                        sink.Add(new TargetSet(SpliceSingle(plan, i, c)));
                }
                return;
            }
            int first = plan.FirstModelSpecIndex();
            if (first < 0) return; // 防御（纯 Forced 已在 ① 收口）
            var fs = plan.Specs[first];
            var empty = new List<List<Entity>>();
            foreach (var s in plan.Specs) empty.Add(new List<Entity>());
            if (!TargetPickGate.CompletionExists(core, me, plan, empty, first, 1))
                return; // 全不可付 → 默认行（引擎自动）
            // v22 S2a（时域/粒度修复，docs/二期训练架构_实施计划.md（已删 2026-12-07） §4）：多步计划按 PicksMode 出行——
            //   macro（默认）：只产 **1 条选项提交行**（Targets=null、[10] 语义保持、[20]=1；选中后
            //     OpenAndAutoComplete 按共享序一次选满提交——「祭 11 张」12 个决策步折叠为 1 步；
            //     链折叠后跨度 35→22、每局步数 40.4→28.4）；
            //   step：A6 现状（首步行逐候选 1 目标/行）；both：并存（诊断用，摊薄 logits）。
            bool emitSteps = PicksMode != "macro";
            bool emitMacro = PicksMode != "step";
            if (emitMacro)
            {
                // 2026-11-29 04:3x（用户口径回退）：**不做 K∈{1,2,全部} 档位**——「献几张」不是模型
                // 要学的东西；可变数量档仍出**一条**全选行（macro 的 Variable 自动补全=全选）。
                // 复合行（GreenCycle）另行收紧候选集合（只收资源，不收战力）。
                sink.Add(new TargetSet(null, plan, macro: true));
            }
            if (emitSteps)
                foreach (var c in fs.Candidates)
                    sink.Add(new TargetSet(new List<Entity> { c }, plan));
        }

        /// <summary>计划序拼接（单步行 Targets）：specIndex 位替换为 [c]，其余 Forced 占位在位
        ///（= 旧笛卡尔行序——同目标集同结算的行形兼容）。</summary>
        private static List<Entity> SpliceSingle(TargetPickPlan plan, int specIndex, Entity c)
        {
            var list = new List<Entity>();
            for (int i = 0; i < plan.Specs.Count; i++)
            {
                if (i == specIndex) { list.Add(c); continue; }
                var s = plan.Specs[i];
                if (s.Kind == TargetPickPlan.SpecKind.Forced && s.ForcedTargets != null)
                    list.AddRange(s.ForcedTargets);
            }
            return list;
        }

        /// <summary>纯 Forced 计划的占位拼接（全取行 Targets）。</summary>
        private static List<Entity> CanonicalForced(TargetPickPlan plan)
        {
            var list = new List<Entity>();
            foreach (var s in plan.Specs)
                if (s.Kind == TargetPickPlan.SpecKind.Forced && s.ForcedTargets != null)
                    list.AddRange(s.ForcedTargets);
            return list;
        }

        // A6（2026-11-24 逐目标单选）：MergeCartesian / AddSubsetRows / AddPrefixRows / EmitCombinations
        // 随组合/子集/前缀行退役删除——多 spec 不再笛卡尔串接（改 TargetPickPlan 计划序逐 spec 拾取），
        // 任意/动态/prefix 数量改「逐候选拾取 + 提交行」（TargetPickGate），Counts 由闸提交时重建。
    }
}
