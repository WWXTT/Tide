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
    /// EffectComposerScreen·快捷添加：原子/组合快捷入槽、槽位条目推断、并列替换与关键词头应用。类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        /// <summary>点击库行 = 替换左侧选中槽（2026-10-23 五分类路由）；选中槽不合适该原子时 toast 提示。
        /// 错边原子（单侧锁行）不入**效果区/主干槽**——2026-11-03 双侧域定案后单侧行也不可作代价，直接拦；
        /// **奖励槽不查错边**（2026-11-29 用户定案：奖励=减费执行效果，效果方向由原子自身域/极性决定）。
        /// 光环双形态/门槛选中态不走本口（条目/仪典/门槛行各有专属 OnClick）。</summary>
        private void QuickAdd(LibPayload payload)
        {
            // 表级错边原子（域锁错侧——如 弃牌/送墓 锁己方域）：效果区禁错边；奖励槽放行
            if (payload.IsWrongSideOnly && _selSlot != SelKind.Reward)
            {
                ShowToast("错边原子（单侧锁行）不可入效果区——请换双侧行");
                return;
            }

            switch (_mode)
            {
                case ComposeMode.Parallel:
                    if (!ParallelCanDrop(payload)) { ShowToast("该原子不可作并列主干（引擎行请切自由分支/范围光环不入效果栏）"); break; }
                    if (payload.IsKeywordAtom) ApplyKeywordHeader();
                        ReplaceParallel(InferredTrunkEntry(payload));
                        RefreshLibrary(keepScroll: true); // 全局唯一（隐藏口径）：落位原子从库中隐藏——库随落位刷新（保位）
                    break;
                case ComposeMode.FreeBranch:
                    if (_selSlot == SelKind.Reward)
                    {
                        var fb = BranchOfSlot(0);
                        if (fb == null) { ShowToast("主干未定——先到右侧选引擎主干行"); break; }
                        // 2026-11-10：前 6 引擎=单原子（原子费×时机系数 ≤6）；附加诅咒/祝福=原子 +
                        // 主动·并列效果引用双通道（原子照常落槽）。
                        if (!RewardCanDrop(payload, fb))
                        {
                            ShowToast(ComposerCatalog.IsCursePayloadEngine((BranchEngineKind)fb.engine)
                                ? "载荷原子不合资格（非错边、可作奖励的原子）"
                                : "奖励原子不合资格（前 6 引擎：单个原子，原子费×时机系数 ≤6）");
                            break;
                        }
                        if (payload.IsKeywordAtom) ApplyKeywordHeader();
                        DropBranchReward(payload, 0);
                    }
                    else
                    {
                        if (!payload.IsEngineTrunk) { ShowToast("自由分支主干=引擎行（倒计时/拼抢/运势…）——其余原子请切并列/有限分支"); break; }
                        ReplaceBranchTrunk(InferredTrunkEntry(payload), keepBranch: false); // 引擎行自动挂 Engine 载荷
                    }
                    RefreshLibrary(keepScroll: true);
                    break;
                case ComposeMode.LimitedBranch:
                    if (_selSlot == SelKind.Gate) break; // 门槛列表分流——行点击走 ApplySituationGate
                    if (_selSlot == SelKind.Reward)
                    {
                        var lb = BranchOfSlot(0);
                        if (lb == null) { ShowToast("先选门槛——奖励挂在门槛下（点门槛卡到右栏选择）"); break; }
                        if (!RewardCanDrop(payload, lb))
                        {
                            ShowToast(IsCostGate(lb)
                                ? "代价槽只收一般效果行·双侧域·与效果同色·有计价色的原子（减免 ≤3）"
                                : "选中块=奖励——挂载位不合或超出门槛预算");
                            break;
                        }
                        if (payload.IsKeywordAtom) ApplyKeywordHeader();
                        DropBranchReward(payload, 0);
                    }
                    else
                    {
                        if (payload.IsEngineTrunk) { ShowToast("引擎行是自由分支主干——请切「自由分支」形态"); break; }
                        if (!ParallelCanDrop(payload)) { ShowToast("该原子不可作主干（范围光环/门槛行不入效果栏）"); break; }
                        if (payload.IsKeywordAtom) ApplyKeywordHeader();
                        // 2026-11-10：第一槽 1~2 原子；按当前选中槽落子（0/1），门/奖励迁到最后原子
                        ReplaceLimitedTrunk(EntryForEffectSlot(payload), _selSlotIndex, keepBranch: true);
                    }
                    RefreshLibrary(keepScroll: true);
                    break;
            }
        }

        /// <summary>库行 → 效果槽条目：指示物类为赋予形态；关键词类自 2026-12-03 起不再入效果槽
        ///（库行隐藏，本分支仅旧档兼容），其余原样；跳过三阶段行（2026-10-29 阶段3a）
        /// 按 EnumName 查 SkipTurnIds 写相位档 str。</summary>
        private static AtomicEffectEntry EntryForEffectSlot(LibPayload payload)
        {
            var entry = payload.Entry();
            // 跳过三阶段行：str=相位档（End/Standby/Main）——SkipTurnHandler 消费；
            // 整回合行不在字典，str 保持空=Whole 档
            if (payload.Type == AtomicEffectType.SkipTurn
                && payload.Cfg != null
                && SkipTurnIds.TryGetValue(payload.Cfg.DisplayName, out var skipMode))
                entry.str = skipMode;
            // 延时保护行（2026-10-30 改版）：str=Mode 档——GrantProtectionHandler 消费
            //（表行不带 str，与 SkipTurn/RuleAura 同法；手写 Effects.json 须显式写 str；
            // 全体档 Mode|All 已删——指示物只作用于挂载单位）
            if (payload.Type == AtomicEffectType.GrantProtection
                && payload.Cfg != null
                && ProtectionIds.TryGetValue(payload.Cfg.DisplayName, out var protection))
                entry.str = protection;
            if (!payload.IsKeywordAtom && !payload.IsCounterAtom) return entry;
            // 关键词/指示物（2026-11-07 关键词特判·2026-11-08 指示物对齐同口径）：entry.domain/
            // 落槽不写域——行默认域按极性定侧（关键词=己方战场:生物；指示物 p≠0 收窄单侧）；
            // x个/全域由 atom.count 承载（0=全域）；dd-domain 为只读 chip（2026-12-02 起不写 atom.domain）。
            // 印刷通道（卡牌组合界面直加的本体关键词）不走本入口，免疫驱散。
            entry.domain = null;
            if (!payload.IsKeywordAtom) return entry; // 指示物：持续由 CounterSpec 承载，无关键词 id
            // 关键词 id 与 CardLoader.LoadKeywords 同源：TryGetKeywordId 映射，否则枚举名去 Grant 前缀
            var enumName = payload.Cfg.EnumName;
            var kid = enumName;
            if (Enum.TryParse<AtomicEffectType>(enumName, out var gt))
            {
                if (!CardCore.Attribute.Handlers.GrantKeywordHandlerFactory.TryGetKeywordId(gt, out var mapped))
                    mapped = enumName.StartsWith("Grant") ? enumName.Substring("Grant".Length) : enumName;
                kid = mapped;
            }
            entry.str = kid;
            return entry;
        }

        /// <summary>主干落槽（2026-10-05 晚间定案）：引擎主干行→自动建引擎载荷（settle=3；派生门槛引擎
        /// 门槛=Then 锚价推导、参数恒 0，倒计时 0=按奖励推导费换算，运势/附加诅咒·祝福按区间下限）；
        /// 通常原子→无分支（有限分支默认无门槛——条件由槽内门槛卡手选）。关键词形态沿用。</summary>
        private static AtomicEffectEntry InferredTrunkEntry(LibPayload payload)
        {
            var entry = EntryForEffectSlot(payload);
            var engineKind = ComposerCatalog.EngineKindOf(payload.Type);
            if (engineKind != BranchEngineKind.None)
            {
                int param;
                if (ComposerCatalog.IsDerivedThresholdEngine(engineKind) || engineKind == BranchEngineKind.Countdown)
                    param = 0; // 派生门槛（拼抢/死亡计数/元素充盈）参数=死数据；倒计时 0=自动换算
                else
                {
                    ComposerCatalog.EngineParamRange(engineKind, out var mn, out var mx);
                    param = Mathf.Clamp(1, mn, mx); // 运势点数线/附加诅咒·祝福张数：区间下限起
                }
                entry.branch = new BranchEntryData
                {
                    settle = (int)BranchSettleKind.Engine,
                    engine = (int)engineKind,
                    engineParam = param,
                };
            }
            return entry;
        }

        /// <summary>替换选中并列槽（2026-10-05 操作规范定案：库点击只替换选中位置）：
        /// 空槽=追加、满槽=原地换原子/整步——落位后选中停在原槽，**不自动前进**（往下填=手点下一槽）。</summary>
        private void ReplaceParallel(AtomicEffectEntry entry)
        {
            _graph.steps ??= new List<EffectStepData>();
            int s = Mathf.Clamp(_selSlotIndex, 0, ParallelSlotCount - 1);
            bool wasEmpty = s >= _graph.steps.Count;
            if (wasEmpty)
                _graph.steps.Add(new EffectStepData { kind = 0, atomic = entry });
            else if (_graph.steps[s].kind == 0)
                _graph.steps[s].atomic = entry;
            else
                _graph.steps[s] = new EffectStepData { kind = 0, atomic = entry }; // 只读步（抉择等）整步替换
            _selSlotIndex = s; // 不自动前进——要填下一槽先手点该槽（规范：右侧点击只替换左侧选中位）
            RefreshSlots();
        }

        /// <summary>关键词授予惯例（2026-11-07 特判）——2026-12-03 起效果层关键词通道已删，
        /// 本口仅旧档兼容；新数据不会再有关键词行落槽。</summary>
        private void ApplyKeywordHeader()
        {
            _graph.header.SelectionMode = (int)CardCore.SelectionMode.Single;
            _graph.header.Duration = (int)DurationType.UntilEndOfTurn;
            _graph.header.RandomTarget = 0; // 赋予目标由弹窗选一——不做随机
        }
    }
}
