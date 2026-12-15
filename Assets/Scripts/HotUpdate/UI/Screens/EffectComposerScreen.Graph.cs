using Cysharp.Threading.Tasks;
using CardCore;
using CardCore.Attribute;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UInputField = TMPro.TMP_InputField;

namespace SynergyUI
{
    /// <summary>
    /// EffectComposerScreen·图数据转换：卡效果↔编辑图、代价门视图合成与还原、载入图归一、
    /// 保存时回建卡效果、线性投影预览。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 卡编辑往返（深拷贝） ========================================

        /// <summary>卡内效果 → 编辑图（JsonUtility 往返深拷贝 + 载入归一化——两槽定案：
        /// 遗留 kind=1 门步骤折入槽级 branch 载荷，UI 恒载荷形态）。note=归一化提示（null=无变动）。</summary>
        private static EffectGraphData CardEffectToGraph(CardEffectData effect, out string note)
        {
            note = null;
            if (effect == null) return new EffectGraphData("新效果");
            var header = JsonUtility.FromJson<CardEffectData>(JsonUtility.ToJson(effect));
            // AnchorCost 回拷（2026-11-06 合计-0 修复·上游）：ElementCost.v 是 public readonly float[]——
            // JsonUtility 不序列化 readonly 字段，往返即丢（BuildCardEffect 同修）；钉死/非钉死都回拷
            if (effect.AnchorCost != null) header.AnchorCost = effect.AnchorCost.Clone();
            var steps = effect.Steps != null
                ? JsonUtility.FromJson<ListStepWrap>(JsonUtility.ToJson(new ListStepWrap { items = effect.Steps })).items
                : new List<EffectStepData>();
            var graph = new EffectGraphData(string.IsNullOrEmpty(effect.DisplayName) ? "新效果" : effect.DisplayName)
            {
                header = header,
                steps = steps ?? new List<EffectStepData>(),
            };
            // 2026-11-10：诅咒/祝福 legacy atom.str（效果 id）归一进 branch.effectId——新「载荷效果」行
            // 读 branch.effectId；保留 atom.str 供 converter 旧通道兜底。
            foreach (var s in graph.steps)
            {
                var a = s?.kind == 0 ? s.atomic : null;
                var b = a?.branch;
                if (b == null || b.settle != (int)BranchSettleKind.Engine) continue;
                var ek = (BranchEngineKind)b.engine;
                if (!ComposerCatalog.IsCursePayloadEngine(ek)) continue;
                if (string.IsNullOrEmpty(b.effectId) && !string.IsNullOrEmpty(a.str)) b.effectId = a.str;
            }
            note = NormalizeLoadedGraph(graph);
            return graph;
        }

        /// <summary>代价门·载入合成快照（JsonUtility 序列化的 then 列表）：null=本次未合成（手选
        /// 代价门/非卡编辑态）。内容与快照一致=存量代价行未改动——保存与槽区校验跳过 ≤3 上限闸
        ///（存量绕过UI代价可超上限——"以现有数据为准"，零漂移往返；新改动才强校验）。</summary>
        private string _costGateOriginalJson;

        /// <summary>代价门内容是否与载入合成快照一致（未改动的存量代价行）。</summary>
        private bool CostGateUnchanged(List<AtomicEffectEntry> then)
            => _costGateOriginalJson != null && then != null
               && JsonUtility.ToJson(new ListAtomWrap { items = then }) == _costGateOriginalJson;

        /// <summary>代价门·展示期合成（2026-11-08 代价效果级化修订）：载入后把本效果代价行
        /// （header.Costs 首个有原子行）的 payloads 深拷贝合成为单主干原子的「支付代价」门分支
        ///（settle=Gate + CostGateId 哨兵）——InferMode 落有限分支按代价门渲染；保存时 OnSave
        /// 反向回写 header.Costs 并剥除哨兵（永不落盘，运行时零改）。卡编辑/库载入（含预设只读）
        /// 同链——每个效果各自合成自己的代价行；保留限制：单主干·无已有分支·非光环形态
        ///（其余形态代价不进本编辑器）。</summary>
        private void SynthesizeCostGateView()
        {
            var payloads = _graph?.header?.Costs?.FirstOrDefault(
                r => r != null && r.AllPayloads().Count > 0)?.AllPayloads();
            if (payloads == null || payloads.Count == 0) return;
            if (IsAuraMode(InferMode(_graph))) return;
            var steps = _graph.steps ?? new List<EffectStepData>();
            var trunks = steps.Where(s => s?.kind == 0 && s.atomic != null).ToList();
            // 2026-11-10：有限分支第一槽可 1~2 原子；代价门挂最后一个原子。
            if (trunks.Count < 1 || trunks.Count > 2) return;
            if (trunks.Any(t => t.atomic.branch != null)) return; // 已有分支（普通门）不承载代价
            var last = trunks[trunks.Count - 1].atomic;
            var copy = JsonUtility.FromJson<ListAtomWrap>(
                JsonUtility.ToJson(new ListAtomWrap { items = payloads })).items;
            last.branch = new BranchEntryData
            {
                settle = (int)BranchSettleKind.Gate,
                gateId = ComposerCatalog.CostGateId,
                then = copy ?? new List<AtomicEffectEntry>(),
            };
            // 未改动快照（保存/槽区校验的零漂移豁免依据）
            _costGateOriginalJson = JsonUtility.ToJson(
                new ListAtomWrap { items = last.branch.then });
        }

        [Serializable]
        private sealed class ListAtomWrap { public List<AtomicEffectEntry> items; }

        /// <summary>幽灵分支剥离（递归进 branch.then 奖励原子）——JsonUtility 深拷贝/落盘物化的
        /// settle=0 空对象清 null；真分支（settle∈{Gate,Outcome,Engine}）不动。</summary>
        private static void StripPhantomBranch(AtomicEffectEntry a)
        {
            if (a == null || a.branch == null) return;
            if (BranchEntryRules.IsPhantom(a.branch)) { a.branch = null; return; }
            if (a.branch.then != null)
                foreach (var r in a.branch.then) StripPhantomBranch(r);
        }

        /// <summary>载入归一化（2026-10-05 两槽定案）：①扁平 AtomicEffects（Steps 空）展开为槽位；
        /// ②遗留 kind=1 门步骤折入前一个 kind=0 原子的 branch 载荷——产出条件族（IsOutcomeCondition）
        /// → settle=2/outcomeId；非产出条件剔除；thenSteps→then；
        /// elseSteps 丢弃（条件不达成不发奖励）；落单门步剔除。③主干>2 截断保留前 2。
        /// ④幽灵分支剥离（2026-10-09）——JsonUtility 深拷贝/落盘物化的 settle=0 空分支对象统一清 null。
        /// （旧「⑤并列/分支互斥归一——并列两槽齐时拆槽级载荷」已随 2026-11-10「有限分支第一槽
        ///  可 1~2 原子」定案删除，见函数尾注；真分支（Gate/Outcome/Engine）载荷含 branch.then
        ///  奖励原子（如召唤衍生物）原样往返，不拆不改。）
        ///（2026-12-13 超长方法拆分：各步拆为紧随其后的私有辅助——ExpandFlatAtomicEffects、
        /// StripStepPhantomBranches、MigrateHeaderAuraScope、FoldLegacyGateSteps、TruncateOverflowTrunks。）
        /// header.AtomicEffects 恒清（扁平/奖励通道退役——防夹带）。返回提示文本（null=无变动）。</summary>
        private static string NormalizeLoadedGraph(EffectGraphData g)
        {
            var notes = new List<string>();
            var steps = g.steps ??= new List<EffectStepData>();

            ExpandFlatAtomicEffects(g, steps, notes);
            StripStepPhantomBranches(steps);
            MigrateHeaderAuraScope(g, notes);
            FoldLegacyGateSteps(steps, notes);
            TruncateOverflowTrunks(g, steps, notes);

            // 2026-11-10 用户定案：有限分支第一槽可 1~2 原子，门/奖励挂最后一个原子——
            // 两原子 + 分支是合法形态，不再执行"并列两槽拆分支"归一（旧口径已废）。
            return notes.Count > 0 ? string.Join("；", notes) : null;
        }

        /// <summary>①扁平 AtomicEffects（Steps 空）展开为槽位；header.AtomicEffects 恒清（扁平/奖励通道
        /// 退役——防夹带）。2026-12-13 超长方法拆分：原 NormalizeLoadedGraph 的「扁平原子展开」段。</summary>
        private static void ExpandFlatAtomicEffects(EffectGraphData g, List<EffectStepData> steps, List<string> notes)
        {
            if (steps.Count == 0 && g.header.AtomicEffects != null && g.header.AtomicEffects.Count > 0)
            {
                foreach (var a in g.header.AtomicEffects)
                    if (a != null) steps.Add(new EffectStepData { kind = 0, atomic = a });
                notes.Add("扁平原子已展开为槽位");
            }
            g.header.AtomicEffects = null;
        }

        /// <summary>步骤原子/遗留门奖励原子的幽灵分支递归剥离（与效果库读档 EffectSlim.ToEntry 同口径——
        /// 此处收卡编辑深拷贝与夹带数据；branch.then 奖励原子顺带剥）。
        /// 2026-12-13 超长方法拆分：原 NormalizeLoadedGraph 的「幽灵分支剥离」段。</summary>
        private static void StripStepPhantomBranches(List<EffectStepData> steps)
        {
            // 幽灵分支剥离（2026-10-09）：与效果库读档 EffectSlim.ToEntry 同口径——此处收卡编辑深拷贝
            // 与夹带数据；步骤原子/遗留门奖励原子递归清（branch.then 奖励原子顺带剥）
            foreach (var s in steps)
            {
                if (s == null) continue;
                if (s.atomic != null) StripPhantomBranch(s.atomic);
                if (s.thenSteps != null) foreach (var r in s.thenSteps) if (r != null) StripPhantomBranch(r);
                if (s.elseSteps != null) foreach (var r in s.elseSteps) if (r != null) StripPhantomBranch(r);
            }
        }

        /// <summary>旧→新迁移（2026-10-08 条目级作用面）：效果级 AuraScope 盖戳到 scope==0 的条目，
        /// header 恒清零（作用面编辑在条目卡 actuating-range——保存侧不再写非零）。
        /// 2026-12-13 超长方法拆分：原 NormalizeLoadedGraph 的「AuraScope 迁移」段。</summary>
        private static void MigrateHeaderAuraScope(EffectGraphData g, List<string> notes)
        {
            // 旧→新迁移（2026-10-08 条目级作用面）：效果级 AuraScope 盖戳到 scope==0 的条目，
            // header 恒清零（作用面编辑在条目卡 actuating-range——保存侧不再写非零）
            if (g.header.AuraScope != 0)
            {
                int stamped = 0;
                foreach (var a in g.header.LinkAuras ?? new List<LinkAuraData>())
                    if (a != null && a.scope == 0) { a.scope = g.header.AuraScope; stamped++; }
                g.header.AuraScope = 0;
                if (stamped > 0) notes.Add($"光环作用面已迁至条目卡（{stamped} 条盖戳）");
            }
        }

        /// <summary>遗留 kind=1 门步骤折叠（同 converter FoldBranchSteps 口径）：产出条件归 Outcome；
        /// 非产出条件剔除并记数，无前置主干的门步与 else 奖励丢弃分别记 notes。
        /// 2026-12-13 超长方法拆分：原 NormalizeLoadedGraph 的「遗留门步骤折叠」段。</summary>
        private static void FoldLegacyGateSteps(List<EffectStepData> steps, List<string> notes)
        {
            // 遗留 kind=1 门步骤折叠（同 converter FoldBranchSteps 口径）：产出条件归 Outcome；
            // 非产出条件——剔除并记数
            var folded = new List<EffectStepData>();
            EffectStepData prev = null;
            int orphanGates = 0, droppedElse = 0, droppedForeign = 0;
            foreach (var s in steps)
            {
                if (s == null) continue;
                if (s.kind == 1)
                {
                    if (prev == null) { orphanGates++; continue; }
                    if (s.elseSteps != null && s.elseSteps.Count > 0) droppedElse++;
                    if (!ComposerCatalog.IsOutcomeCondition(s.conditionId)) { droppedForeign++; continue; }
                    var b = prev.atomic.branch ?? new BranchEntryData();
                    b.settle = (int)BranchSettleKind.Outcome;
                    b.outcomeId = s.conditionId;
                    b.condParam = s.conditionParam;
                    b.condStr = s.conditionStringParam;
                    b.then = s.thenSteps != null
                        ? new List<AtomicEffectEntry>(s.thenSteps) : new List<AtomicEffectEntry>();
                    prev.atomic.branch = b;
                    continue;
                }
                folded.Add(s);
                prev = s.kind == 0 && s.atomic != null ? s : null;
            }
            steps.Clear();
            steps.AddRange(folded);
            if (orphanGates > 0) notes.Add($"{orphanGates} 个无前置主干的门步骤已剔除");
            if (droppedElse > 0) notes.Add($"{droppedElse} 个分支的 else 奖励已丢弃（条件不达成不发奖励）");
            if (droppedForeign > 0) notes.Add($"{droppedForeign} 个非产出条件分支已剔除");
        }

        /// <summary>主干>2 截断（两槽定案：截断显示前 2 + 告警）——仅并列形态；光环图（箭头/条目/规则
        /// 光环步）不占两槽，规则仪典原子可多行，不截断。
        /// 2026-12-13 超长方法拆分：原 NormalizeLoadedGraph 的「主干截断」段。</summary>
        private static void TruncateOverflowTrunks(EffectGraphData g, List<EffectStepData> steps, List<string> notes)
        {
            // 主干>2 截断（两槽定案：截断显示前 2 + 告警）——仅并列形态；
            // 光环图（箭头/条目/规则光环步）不占两槽，规则仪典原子可多行，不截断
            bool auraGraph = g.header.ArrowDirections != 0
                || (g.header.LinkAuras != null && g.header.LinkAuras.Count > 0)
                || HasRuleAuraStep(g);
            int trunks = steps.Count(s => s?.kind == 0);
            if (!auraGraph && trunks > ParallelSlotCount)
            {
                var kept = new List<EffectStepData>();
                int seen = 0;
                foreach (var s in steps)
                {
                    if (s?.kind == 0)
                    {
                        if (seen >= ParallelSlotCount) continue;
                        seen++;
                    }
                    kept.Add(s);
                }
                steps.Clear();
                steps.AddRange(kept);
                notes.Add($"主干超两槽——已截断保留前 {ParallelSlotCount}（丢弃 {trunks - ParallelSlotCount} 个）");
            }
        }

        /// <summary>编辑图 → 卡内效果（编排字段全量拷贝）。两槽定案：保存只写 kind=0（含 branch 载荷）
        /// /kind=2 步骤；AtomicEffects=ProjectLinear 扁平投影（converter Steps 非空走 Steps——投影为兜底）。
        /// 光环字段只在光环形态存续——其余形态防夹带清空。</summary>
        private CardEffectData BuildCardEffect()
        {
            var effect = JsonUtility.FromJson<CardEffectData>(JsonUtility.ToJson(_graph.header));
            // AnchorCost 回拷（2026-11-06 合计-0 修复）：ElementCost.v 是 public readonly float[]——
            // JsonUtility 不序列化 readonly 字段，往返即丢（钉死标记 AnchorCostPinned 是 int 存活）→
            // 转换器按「钉死+空值=0费」直出 0（顶栏合计 0/徽标费用组空的根因）。钉死/非钉死两态都回拷。
            if (_graph.header != null && _graph.header.AnchorCost != null)
                effect.AnchorCost = _graph.header.AnchorCost.Clone();
            effect.DisplayName = _graph.name;
            // 防御：UI 恒载荷形态（载入已归一化）——此处仍滤掉任何残留 kind=1 门步骤与空步
            var saved = (_graph.steps ?? new List<EffectStepData>())
                .Where(s => s != null && s.kind != 1).ToList();
            // 形态防御（2026-10-23 五分类）：并列=纯两原子（分支载荷一律拆）；连接光环=steps 恒空
            //（条目在 LinkAuras）；规则光环=只留仪典步（条目/杂步属其他形态）
            if (_mode == ComposeMode.Parallel)
                foreach (var s in saved)
                    if (s?.kind == 0 && s.atomic != null
                        && !(s.atomic.branch != null
                             && (BranchSettleKind)s.atomic.branch.settle == BranchSettleKind.Engine
                             && (BranchEngineKind)s.atomic.branch.engine == BranchEngineKind.DeathToll))
                        s.atomic.branch = null; // 2026-11-10：DeathToll 增幅标记挂在效果原子上，并列保存不得剥除
            else if (_mode == ComposeMode.LinkAura)
                saved.RemoveAll(s => s.kind == 0);
            else if (_mode == ComposeMode.RangeAura)
                saved.RemoveAll(s => s.kind == 0
                    && !IsRitualStepRow(AtomicEffectTable.GetByHashId(s.atomic?.refId)));
            // 动态数量仅主动效果（2026-11-14）：非主动保存前收 1（与转换器装载归一/UI 切换同口径，
            // 防直改/旧数据把动态数量带进卡价）——须在 Steps 深拷贝落库**之前**改 saved。
            if (effect.ActivationType != (int)EffectActivationType.Voluntary)
                foreach (var s in saved)
                    if (s?.kind == 0 && s.atomic != null
                        && s.atomic.count == AtomicEffectInstance.DynamicTargetCount)
                        s.atomic.count = 1;
            effect.Steps = saved.Count > 0
                ? JsonUtility.FromJson<ListStepWrap>(JsonUtility.ToJson(new ListStepWrap { items = saved })).items
                : null;
            // 扁平投影（converter 双通道兼容——Steps 非空走 Steps）
            effect.AtomicEffects = ProjectLinear(saved);
            // 逐原子目标制（2026-10-09；2026-11-30 2.5b TargetKinds 字段删除——无残留可清）
            // 目标数量档 1/2/3（全部档 2026-10-09 退役，AOE 另出专用原子行）：存量 0/-1 归一未声明
            //（converter 回落 1）——效果级值此后仅作未声明原子的回落，编辑口在每原子卡面行
            if (effect.TargetCount == 0 || effect.TargetCount == -1
                || effect.TargetCount == AtomicEffectInstance.DynamicTargetCount) effect.TargetCount = -2;
            // 持续行退役（2026-10-09 指示物层化定案）：UI 不再编辑持续档——哨兵清空回落 Once 锚（1.0×）
            effect.Duration = -1;
            effect.DurationValue = 0;
            if (!IsAuraMode(_mode))
            {
                effect.ArrowDirections = 0;
                effect.LinkAuras = null;
            }
            else if (_mode == ComposeMode.RangeAura || HasRuleAuraStep(_graph))
            {
                effect.ArrowDirections = 0; // 规则光环/规则级光环不占连接位（UI 已关箭头——写盘一致）
            }
            return effect;
        }

        [Serializable]
        private sealed class ListStepWrap { public List<EffectStepData> items; }

        /// <summary>只读预览 def（2026-11-10 R4 阶段3）：BuildCardEffect 克隆 → 剥代价门哨兵并把
        /// payloads 合成**临时** Costs（镜像 OnSave 回写——净费/代价组预览=保存落库后的真实账单），
        /// → ConvertOne。全程只动克隆对象，不写回 _graph.header.Costs / steps（落盘是 OnSave 的职责）。
        /// 代价门空（未填）时 Costs 同步清空——预览与保存形态一致。</summary>
        private EffectDefinition PreviewEffectWithCosts()
        {
            var effect = BuildCardEffect();
            if (effect == null) return null;
            foreach (var s in effect.Steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic?.branch == null || !IsCostGate(s.atomic.branch)) continue;
                if (s.atomic.branch.then != null && s.atomic.branch.then.Count > 0)
                {
                    var originalRow = effect.Costs != null && effect.Costs.Count > 0 ? effect.Costs[0] : null;
                    var row = originalRow != null // 克隆保留 CostType/ManaType 等字段只换 payloads（同 OnSave）
                        ? JsonUtility.FromJson<CostEntry>(JsonUtility.ToJson(originalRow))
                        : new CostEntry { CostType = (int)CostType.Payload, Value = 1 };
                    row.payloads = s.atomic.branch.then;
                    row.payload = null;
                    effect.Costs = new List<CostEntry> { row };
                }
                else effect.Costs = null;
                s.atomic.branch = null; // 哨兵剥除——预览不携带视图合成态
                break;
            }
            return CardEffectConverter.ConvertOne(effect, "COMPOSER_COST_PREVIEW");
        }

        /// <summary>扁平投影：kind=0 原子 + 其槽级 branch.then 奖励 + 遗留 kind=1 门奖励。</summary>
        private static List<AtomicEffectEntry> ProjectLinear(List<EffectStepData> steps)
        {
            var flat = new List<AtomicEffectEntry>();
            if (steps == null) return flat;
            foreach (var step in steps)
            {
                if (step == null) continue;
                if (step.kind == 0 && step.atomic != null)
                {
                    flat.Add(step.atomic);
                    if (step.atomic.branch?.then != null) flat.AddRange(step.atomic.branch.then);
                }
                else if (step.kind == 1 && step.thenSteps != null) flat.AddRange(step.thenSteps);
            }
            return flat;
        }
    }
}
