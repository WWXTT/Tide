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
    /// EffectComposerScreen·保存与校验：引导高亮框、奖励费、区域校验与保存流程（OnSave）、提示与小工具。
    /// 图数据转换（卡效果↔编辑图等）住 EffectComposerScreen.Graph.cs；类总览见 EffectComposerScreen.cs。
    /// </summary>
    public sealed partial class EffectComposerScreen : UIScreen
    {
        // ======================================== 校验区（不合规=区域闪烁红框+提示，保存禁用） ========================================

        /// <summary>注册一个校验区（Zone=区域元素；Check 返回 null=合规，否则=错误提示文本）。</summary>
        private ZoneEntry MakeZone(RectTransform zone, Func<string> check)
            => new ZoneEntry { Zone = zone, Check = check };
        /// <summary>引导高亮框外扩边距（px）——框比区域大一圈，视觉上"框住"目标
        ///（描边只有内半段可渲染——外半段无片元，pad 一并补偿）。</summary>
        private const float ZoneFramePad = 6f;
        /// <summary>取引导高亮框（单例）。提示描边**不烘焙**（2026-12-09 用户定案：预制体里的 guide-frame 已删——
        /// 它是纯覆盖件、没有可调版式，运行时动态添加，是「UI 只绑定不生成」的登记例外）：缺节点时在 EffectUI 根下
        /// 建 guide-frame（Image + SynergyUI/GuideFrame 材质，默认隐藏）；预制体若仍烘焙同名节点则优先复用。
        /// 材质共享，shader v2 自推导几何不接收 C# 尺寸。</summary>
        private Image GuideFrame()
        {
            if (_guideFrame != null) return _guideFrame;
            var node = UiKit.FindDeep(Root, "guide-frame");
            var img = node != null ? node.GetComponent<Image>() : null;
            if (img == null)
            {
                var rt = UiKit.Node("guide-frame", Root);
                rt.gameObject.layer = Root.gameObject.layer;
                img = rt.gameObject.AddComponent<Image>();
                rt.gameObject.SetActive(false); // 提示时才由 FocusGuideFrame 激活
            }
            // Graphic.material 未指定时取值回落默认 UI 材质（判 null 恒不成立——以前靠预制体烘焙好材质才没暴露，
            // 2026-12-09 改动态添加后实测挂的是 Default UI Material）：以「仍是默认材质」判未指定，显式挂描边材质
            if (img.material == img.defaultMaterial)
                img.material = UiKit.GuideFrameMaterial();
            img.raycastTarget = false;
            img.enabled = true; // 防御：prefab 烘焙/历史状态可能禁用组件——每次取用强制可见
            img.color = UiStyle.ErrorRed; // shader 顶点色相乘（shader 缺失回退材质时=静态红块）
            _guideFrame = img;
            return img;
        }
        /// <summary>高亮框聚焦某区：临时挂到该区下、锚点拉伸外扩 pad（矩形由变换系统实时跟随父级）；
        /// ignoreLayout 防布局流排、SetAsLastSibling 顶层。</summary>
        private void FocusGuideFrame(RectTransform zone)
        {
            var img = GuideFrame();
            if (img == null) return;
            var rt = (RectTransform)img.transform;
            if (rt.parent != zone) rt.SetParent(zone, false);
            (rt.GetComponent<LayoutElement>() ?? rt.gameObject.AddComponent<LayoutElement>()).ignoreLayout = true;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-ZoneFramePad, -ZoneFramePad);
            rt.offsetMax = new Vector2(ZoneFramePad, ZoneFramePad);
            rt.SetAsLastSibling();
            rt.gameObject.SetActive(true);
        }
        /// <summary>高亮框回家（EffectUI 根下末位）并隐藏——无违规/槽区重建前调用，
        /// 防止挂在即将销毁的区下随之消失。</summary>
        private void ResetGuideFrame()
        {
            if (_guideFrame == null) return;
            var rt = (RectTransform)_guideFrame.transform;
            rt.SetParent(Root, false);
            rt.SetAsLastSibling();
            rt.gameObject.SetActive(false);
        }
        /// <summary>奖励原子推导费（校验/预算行共用口径）。</summary>
        private static float RewardCost(AtomicEffectEntry entry)
        {
            var inst = CardEffectConverter.ConvertAtomForUI(entry);
            return inst != null
                ? CostDerivationService.RewardDerivedCost(new List<AtomicEffectInstance> { inst }) : 0f;
        }
        /// <summary>统一校验收口（2026-10-05 改版：区内红字 zone-error 删除）：违规区域 GuideFrame 遮罩高亮
        /// + 错误文本上描述条 lbl-prop-desc（多区违规以「；」相连；转合规只清一次——不误清控件功能描述）；
        /// 存在任何违规 → 保存按钮禁用。返回 true=全部合规。</summary>
        private bool ValidateZones()
        {
            // 第一遍：跑 Check 判定（数据驱动——与矩形无关）
            RectTransform focus = null; // 单框焦点：首个违规区（全部错误文本见描述条）
            var errs = new List<string>();
            foreach (var z in _slotZones)
            {
                if (z?.Zone == null) continue;
                string err = null;
                try { err = z.Check?.Invoke(); } catch { /* 校验异常按合规处理——不阻塞编辑 */ }
                z.Invalid = !string.IsNullOrEmpty(err);
                if (z.Invalid) { errs.Add(err); focus ??= z.Zone; }
            }

            //（充能形态校验已随 2026-11-05 充能系统动作化改版删除——充能不再是卡上效果。）

            // 宿主时机档位闸（2026-12-03）：生物=全部触发时机（触发横置）、建筑=非生物动作族、
            // 奇迹=仅登场；一回合多次=生物横置/建筑耐久——违规=保存禁用
            //（卡编辑模式兜载入旧数据/直改 JSON；效果库模式无宿主不查）。
            // 2026-12-26 关键词系统改版：只有建筑可挂光环——生物/奇迹均禁连接/全局光环。
            string timingTierErr = HostTimingTierError();
            if (timingTierErr != null) errs.Add(timingTierErr);

            // 宿主×光环形态闸（2026-12-26：只有建筑可挂光环）——载入旧数据/切宿主兜底
            string hostAuraErr = HostAuraShapeError();
            if (hostAuraErr != null) errs.Add(hostAuraErr);

            // 高亮框：违规→临时挂到首个违规区下拉伸填充；全合规→回 EffectUI 根下隐藏
            if (focus != null) FocusGuideFrame(focus);
            else ResetGuideFrame();

            bool any = errs.Count > 0;
            if (any)
            {
                _zoneErrShown = true;
                SetDescStrip(string.Join("；", errs));
            }
            else if (_zoneErrShown)
            {
                _zoneErrShown = false;
                SetDescStrip("");
            }
            // 保存显隐（2026-10-24 改版）：按钮在左栏组合侧——校验全合规才出现（出现即可点；
            // 空组合本就被「效果为空/主干为空」红框拦下，天然涵盖"必要填充完成"口径）
            if (_saveBtn != null) _saveBtn.gameObject.SetActive(!any);
            return !any;
        }
        // ======================================== 保存 ========================================

        /// <summary>保存入口：校验 → 落效果名/剔光环空条目 → 代价门反向回写（<see cref="TryWriteBackCostGate"/>，
        /// 冲突即回滚中止）→ 卡编辑模式写回（<see cref="SaveToEditingCard"/>）或效果库落库
        ///（<see cref="SaveToEffectLibrary"/>）。2026-12-13 结构重排（行为零漂移）：原单体按阶段拆分。</summary>
        private void OnSave()
        {
            // 校验兜底：违规时保存按钮已禁用——此处防御性复查
            if (!ValidateZones()) { ShowToast("存在不合规设置——红框区域按提示调整后再保存"); return; }

            // 效果名=顶栏预览同源串（CurrentDisplayName 单源化）；只读展示，保存时落账
            _graph.name = CurrentDisplayName();
            _graph.header.DisplayName = _graph.name;
            if (IsAuraMode(_mode))
            {
                // 空条目剔除（stat/keyword/effectRef 三空=无效——与装载期过滤同口径）
                _graph.header.LinkAuras?.RemoveAll(a =>
                    a == null || (string.IsNullOrEmpty(a.stat) && string.IsNullOrEmpty(a.keyword)
                                  && string.IsNullOrEmpty(a.effectRef)));
            }

            // 代价门反向回写（2026-11-08 代价效果级化）：哨兵分支不落 Steps——then 原样回写本效果
            // header.Costs（克隆原行保留 CostType/ManaType 等字段只换 payloads；删光代价原子=清空）。
            // 卡编辑/库模式同链：卡路径经 BuildCardEffect header 往返挂回效果；库路径经 EffectSlim
            // costs 落库（payloads 多原子承载）。数据层闸=EffectCostConflictOf 逐效果口径，
            // 存量未改动（与合成快照一致）豁免、新改动强校验，违规回滚禁存。
            if (!TryWriteBackCostGate()) return; // 代价冲突已回滚——中止保存

            // 卡编辑模式：写回卡牌并返回（不落效果库文件）
            if (_editingCard != null)
            {
                SaveToEditingCard();
                return;
            }

            SaveToEffectLibrary(); // 效果库模式：预设只读拦存 → 落库 → 清旧档/另存闭链/回跳（说明见该方法）
        }
        /// <summary>代价门反向回写（OnSave 的代价段；2026-12-13 结构重排抽出，行为零漂移）：返回 false=
        /// 新改动强校验不过、已回滚（效果状态与代价门视图复原，提示已弹），调用方中止保存；true=无代价门
        /// 或已回写合规。</summary>
        private bool TryWriteBackCostGate()
        {
            List<AtomicEffectEntry> costPayloads = null;
            EffectStepData costStep = null;
            BranchEntryData costBranch = null;
            foreach (var s in _graph.steps ?? new List<EffectStepData>())
            {
                if (s?.kind != 0 || s.atomic?.branch == null || !IsCostGate(s.atomic.branch)) continue;
                costStep = s;
                costBranch = s.atomic.branch;
                costPayloads = costBranch.then;
                s.atomic.branch = null; // 剥除——代价门永不进 Steps
                break;
            }
            if (costPayloads != null)
            {
                var originalCosts = _graph.header.Costs;
                if (costPayloads.Count > 0)
                {
                    var originalRow = originalCosts != null && originalCosts.Count > 0 ? originalCosts[0] : null;
                    var row = originalRow != null // 克隆回滚源——不动原行对象
                        ? JsonUtility.FromJson<CostEntry>(JsonUtility.ToJson(originalRow))
                        : new CostEntry { CostType = (int)CostType.Payload, Value = 1 };
                    row.payloads = costPayloads;
                    row.payload = null; // 新写恒 payloads（legacy 单原子口退役）
                    _graph.header.Costs = new List<CostEntry> { row };
                }
                else _graph.header.Costs = null;
                if (!CostGateUnchanged(costPayloads))
                {
                    var costConflict = EffectCostConflictOf(_graph.header);
                    if (costConflict != null)
                    {
                        _graph.header.Costs = originalCosts; // 回滚——保持进入本屏时的效果状态
                        costStep.atomic.branch = costBranch; // 代价门视图恢复
                        ShowToast(costConflict);
                    return false; // 代价冲突——回滚后中止保存
                    }
                }
            }
            return true;
        }
        /// <summary>卡编辑模式写回（OnSave 的卡编辑段）：效果写回卡牌并返回，不落效果库文件。</summary>
        private void SaveToEditingCard()
        {
            _editingCard.Effects ??= new List<CardEffectData>();
            var effect = BuildCardEffect();
            if (_editingIndex >= 0 && _editingIndex < _editingCard.Effects.Count)
                _editingCard.Effects[_editingIndex] = effect;
            else
                _editingCard.Effects.Add(effect);
            // 光环上移效果层：效果携带的箭头/条目并集入卡面（重算式聚合），计价缓存随之失效
            _editingCard.AggregateEffectAuras(true);
            _editingCard.ResetCache();
            _editingCard = null;
            _editingIndex = -1;
            Manager.Back();
        }
        /// <summary>效果库模式落库（OnSave 的库段；2026-12-13 结构重排抽出，行为零漂移）：预设只读拦存 →
        /// 落库 → 清旧档（<see cref="ReplaceLegacyEffect"/>）→ 另存闭链/保存提示/回跳。</summary>
        private void SaveToEffectLibrary()
        {
            // 效果库模式：清旧档只认「从效果表载入」的源 id（编辑换内容=换 id，旧档被新版替代）。
            // 2026-10-09 修复：此前保存后把 _graph.id 回填为源 id——下一次原位改组别的效果再保存
            // 会把上一条独立库效果误删（1点伤害↔1点穿透互相覆盖根因）。删毕即闭链，不再重新武装。
            // 2026-10-16 强制删除机制：旧版仍被卡引用时弹窗二选一——「保留旧版」新旧共存（引用卡
            // 不受影响）/「删除旧版」引用卡断链（同删效果口径）。
            // 预设效果只读载入（2026-10-28 定案）：与载入快照同内容（无文名指纹）→拦存，
            // 防把预设原样拷进主表造语义重复条目；内容有变=新 id 自然落主表为独立新效果
            bool fromPreset = !string.IsNullOrEmpty(_presetSourceId);
            if (fromPreset && PresetContentHash(_graph) == _presetSnapshotHash)
            {
                ShowToast("内容未修改——预设效果只读；调整内容后再保存会另存为新效果");
                return;
            }

            var path = EffectLibrarySerializer.Save(_graph); // Save 内计算/回填 graph.id
            string replacedId = ReplaceLegacyEffect();
            if (path != null) TutorialCreationFlow.NotifyEffectsChanged(); // 教学四走查检查点检测（未开课零行为）
            if (fromPreset && path != null)
            {
                // 首次另存成功：预设只读态闭链——已落玩家库的新条目转为常规库条目（后续可改可删）
                _loadedFromLibraryId = _graph.id;
                _presetSourceId = null;
                _presetSnapshotHash = null;
                ShowToast($"已另存为新效果：{_graph.name}（{_graph.id}）——原预设不变");
                if (_rightMode == RightMode.Effects) RefreshEffectsList();
                UpdateDeleteState();
                if (_returnToCardComposer) // 卡组合「编辑」跳入：保存成功即回跳（新条目已在玩家库可引用）
                {
                    _returnToCardComposer = false;
                    Manager.Back();
                }
                return;
            }
            ShowToast(path == null ? "保存失败"
                : replacedId != null ? $"已保存：{_graph.name}（{_graph.id}）——旧版 {replacedId} 已被替代"
                : $"已保存：{_graph.name}（{_graph.id}）");
            if (_rightMode == RightMode.Effects) RefreshEffectsList();
            UpdateDeleteState(); // 清旧档闭链后 _loadedFromLibraryId 可能为 null——删除按钮同步回落禁用
            if (path != null && _returnToCardComposer)
            {
                _returnToCardComposer = false;
                Manager.Back(); // 卡组合「编辑」跳入：保存成功即回跳
            }
        }
        /// <summary>清旧档（OnSave 库段）：只认「从效果表载入」的源 id（编辑换内容=换 id，旧版被新版替代）；
        /// 返回被替代的旧版 id（无旧档、或旧版去留交给弹窗=null）。</summary>
        private string ReplaceLegacyEffect()
        {
            string replacedId = null;
            if (!string.IsNullOrEmpty(_loadedFromLibraryId) && _loadedFromLibraryId != _graph.id)
            {
                replacedId = _loadedFromLibraryId;
                var refs = ReferenceAudit.CardsReferencingEffect(replacedId);
                if (refs.Count > 0)
                {
                    // 2026-10-18 弹窗统一：TipPanel 二选一，fire-and-forget——保存流程不被弹窗阻塞
                    //（同旧 ConfirmBox 回调时序：此处立即闭链继续保存，旧版去留弹窗后置处理）。
                    HandleReplacedLegacyAsync(replacedId, refs).Forget();
                    _loadedFromLibraryId = null; // 闭链；旧版去留交给弹窗（本保存提示走共存口径）
                    replacedId = null;
                }
                else
                {
                    EffectLibrarySerializer.DeleteById(replacedId);
                    _loadedFromLibraryId = null;
                }
            }
            return replacedId;
        }

        // ======================================== 小工具 ========================================

        private static Color DotColor(UIColor color)
        {
            return color switch
            {
                UIColor.Red => UiStyle.DotRed,
                UIColor.Blue => UiStyle.DotBlue,
                UIColor.Green => UiStyle.DotGreen,
                _ => UiStyle.DotGray, // Gray/All（白/黑已随 2026-10-29 P4 色序清尾删除）
            };
        }
        private void ShowToast(string message)
        {
            _descStripNode.GetComponentInChildren<TMP_Text>().text = message;
        }
        /// <summary>清空容器（先摘父再 Destroy，防 Destroy 延迟导致的同帧占位）；
        /// 不激活的隐藏模板保留（tpl-* 前缀，或名为 row 的不激活模板——动态行的克隆源，
        /// 2026-10-03 模板约定；代码建的行恒为激活态，不误伤）。</summary>
        private static void ClearChildren(RectTransform container)
        {
            for (int i = container.childCount - 1; i >= 0; i--)
            {
                var child = container.GetChild(i);
                if (!child.gameObject.activeSelf
                    && (child.name.StartsWith("tpl-") || child.name == "row")) continue;
                child.SetParent(null);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }
        private static void ClearContent(RectTransform content) => ClearChildren(content);
        // ======================================== 库行负载（表行 ↔ 落槽资格的唯一桥） ========================================

        /// <summary>
        /// 原子库行负载：表行 + 枚举。落槽资格全部经此判（MountKinds 位）——
        /// 点击（QuickAdd）消费，保证口径唯一。
        /// </summary>
        public sealed class LibPayload
        {
            public readonly AtomicEffectType Type;
            public readonly AtomicEffectConfig Cfg;
            public LibPayload(AtomicEffectType type, AtomicEffectConfig cfg) { Type = type; Cfg = cfg; }

            /// <summary>预览默认值（新原子 Value=1）。</summary>
            public int PreviewValue => 1;

            // 2026-10-05 两槽定案：IsEngineTrunk/CanBeGateTrunk/CanBeGrantReward 已随
            // ComposerCatalog 旧 API（IsEngineTrunk/CanBeGateTrunk）与 Grant 引擎删除——
            // 引擎主干不再是原子（表内引擎行已删），主干/奖励资格只看挂载位。
            // 2026-10-05 晚间回表定案：引擎主干行回表（位 5）——填槽即自由分支。

            private HashSet<MountKind> Mounts => MountKindExtensions.ParseCsv(Cfg?.MountKinds ?? "");

            /// <summary>关键词类原子（位 0 Keyword）——2026-12-03 起效果层禁挂（库行隐藏、
            /// CanBeTrunkRow=false）；保留识别供旧档读回与光环库复用，不再有「赋予形态落槽」。</summary>
            public bool IsKeywordAtom => Cfg != null && Mounts.Contains(MountKind.Keyword);

            /// <summary>指示物类原子（位 1 Counter，2026-10-07 与关键词同型）：落槽=赋予形态
            ///（kinds/domain 不写=行默认域按极性定侧；持续由 CounterSpec 承载，无关键词 id/头部惯例）。</summary>
            public bool IsCounterAtom => Cfg != null && Mounts.Contains(MountKind.Counter);

            /// <summary>引擎主干行（位 5）：填入槽即自由分支（引擎参数+奖励槽直出）；
            /// 仅进第一槽（2026-10-09 互斥——分支与第二槽不可兼得）；零锚价零域，不参与主序列执行。</summary>
            public bool IsEngineTrunk => Mounts.Contains(MountKind.EngineTrunk);

            /// <summary>仅并列位（2026-12-02 免疫原子，位 11）：只能作并列槽 2——库只在并列形态
            /// 选中第二槽时列出；其它形态/第一槽一律不列（按效果组合，不是按卡）。</summary>
            public bool IsParallelOnly => Mounts.Contains(MountKind.ParallelOnly);

            /// <summary>主干槽可落（2026-10-07 位 0 删除后派生，单一来源=ComposerCatalog.CanBeTrunkRow）：
            /// 非规则光环即可（守护/坚韧已先后退出可挂面——配对制/指示物化）；引擎行经位 5 走主干槽，
            /// 系统/攻守行与直接引用专属行（动态费用·模拟/变形，2026-11-20）有资格但被库过滤
            /// （IsLockedKeywordRow）隐藏。</summary>
            public bool CanBeTrunk => ComposerCatalog.CanBeTrunkRow(Cfg);

            /// <summary>槽内 Then 奖励资格（2026-10-07 位 3 删除后派生=CanBeRewardRow）：
            /// 派生主干资格 ∩ 非引擎行（预算/颜色过滤在调用点；**2026-11-29 用户定案：奖励不查错边**——
            /// 奖励=减费执行效果，效果方向由原子自身域/极性决定，错边只限制主干/代价槽）。</summary>
            public bool CanBeBranchReward => ComposerCatalog.CanBeRewardRow(Cfg);

            /// <summary>错边原子（内容契约：只能进代价栏；**仅主干槽/代价槽判定用，奖励不查**）——
            /// p≠0 且表级域锁错侧，或 p=0 单侧域锁。
            /// 与 CardEffectConverter 代价校验同口径（2026-10-28 P1：WrongSide 删除——侧别判定内联，
            /// 行为等价；代价栏合法载体=p<0 锁己方，其余形态 UI 处置归 P4）。</summary>
            public bool IsWrongSideOnly
            {
                get
                {
                    if (Cfg == null) return false;
                    float p = UnityEngine.Mathf.Clamp(Cfg.Polarity, -1f, 1f);
                    int side = CardCore.TargetAxisRules.TryParseDomain(Cfg.Domain, out var wAxis)
                        ? CardCore.EffectDomainResolver.AxisSide(wAxis) : 0; // 2.5b：行域轴侧别
                    if (p > 0f) return side == 1;   // 有益锁对方（对对手有益）
                    if (p < 0f) return side == -1;  // 有害锁己方（自伤——代价合法载体）
                    return side != 0;               // 零极性单侧锁
                }
            }

            /// <summary>落槽生成的新原子条目（引用型：refId=表行ID，value=1）。</summary>
            public AtomicEffectEntry Entry()
                => new AtomicEffectEntry { refId = Cfg?.HashId, value = 1 };
        }
    }
}
