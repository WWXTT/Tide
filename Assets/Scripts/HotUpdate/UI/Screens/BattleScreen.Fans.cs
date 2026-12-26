using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using CardCore.AI;
using CardCore.Attribute;
using CardCore.Network;
using CardCore.Serialization;
using GameBoard;
using Tide.HotUpdate;
    using Cysharp.Threading.Tasks;
    using UnityEngine;
    using UnityEngine.EventSystems;
    using UnityEngine.UI;
    using TMPro;

namespace SynergyUI
{
    /// <summary>
    /// BattleScreen·出牌主流程：我方主操作闸、出牌收尾、奇迹宣言与自动落位、地牌选色与落定。
    /// 投影刷新住 BattleScreen.Projection.cs，可用性判定住 .FanGate.cs，手牌动作住 .FanActions.cs，
    /// 教学期按钮轮询住 .TutorialChrome.cs。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ======================================== 操作派发（本地直调 GameActions / 网络转 intent） ========================================

        private bool GateMyMain()
        {
            if (_gameEnded || _view == null) return false;
            if (BattlePauseBus.Paused) // 暂停短路（2026-11-21 通用暂停系统·计划 §5.1 输入层）
            {
                _toast.Show(string.IsNullOrEmpty(BattlePauseBus.Hint) ? "对局已暂停——点击【确定】继续" : BattlePauseBus.Hint);
                return false;
            }
            if (IsTargetSelecting()) return false; // Region 抉择/反问在身不开新交互（非模态面板须自防重入，静默）
            if (!_view.MyTurn || _view.Phase != PhaseType.Main)
            {
                // 静默 return 会让点击毫无反馈（联机反馈"使用糊"的主因之一）——给一句可读提示
                _toast.Show(!_view.MyTurn ? "对手回合，暂不可操作" : "当前不是主要阶段");
                return false;
            }
            return true;
        }
        private static bool IsCreatureCard(BattleCardView card)
        {
            return DataOf(card)?.Supertype == Cardtype.Creature;
        }
        private static int GetModeCount(BattleCardView card)
        {
            var data = DataOf(card);
            if (data == null) return 1;
            // P12 抉择默认化：奇迹模式数=非充能主动效果数（充能不进模式）——CostDerivationService 单源；
            // 永久物模式已随内嵌 Choice 退役恒 1（多模式生物/建筑不再存在）
            return CostDerivationService.GetModeCount(data);
        }
        /// <summary>卡的静态数据：本地=引擎对象直读；网络=CardId 查本地卡表（引擎对象缺失）。</summary>
        private static CardData DataOf(BattleCardView card)
        {
            if (card.CoreCard != null) return (card.CoreCard as CardWrapper)?.GetData();
            return string.IsNullOrEmpty(card.CardId) ? null : CardCatalog.GetByInstanceId(card.CardId);
        }
        /// <summary>永久物出牌费用读数（模式窗选项文案用；奇迹链已随 2026-11-01 抉择上卡改版退役）。</summary>
        private static ElementCost LocalCostOf(BattleCardView card, int modeIndex)
        {
            if (card.CoreCard == null) return null;
            return GameActions.GetCardCost(card.CoreCard, modeIndex);
        }
        private static string CostText(ElementCost cost)
            => cost == null || cost.IsZero ? "0" : BattleView.CostTextOf(cost);
        /// <summary>出牌终态：PlayCard+响应窗口泵（2026-10-18 网络簇整删——intent 上行分支随网络簇退役）。
        /// 2026-10-20 奇迹改版：奇迹经 SpellDeclarationFlow 进入（声明期预选目标+贴片预览+可取消撤销），
        /// 本口仍是终态单点（奇迹带 targets、生物/建筑 targets=null 照旧）。
        /// 返回声明成败——奇迹流的乐观 UI（藏卡+转正贴片）由调用方按 false 清理（拒绝无引擎事件，
        /// 扇区/贴片不会随后续对账自愈）。</summary>
        private bool PlayCardFinal(BattleCardView card, List<Entity> targets, int modeIndex,
            List<int> dynamicCounts = null, InteractionParams interaction = null)
        {
            var core = Core;
            if (core == null || P1 == null) return false;

            // 2026-10-16 定案（奇迹目标口径已被 2026-10-20 改案取代）：指向性奇迹目标统一在
            // 声明期收集（SpellDeclarationFlow→CollectSpellDeclarationTargetsAsync——可取消=撤销发动）；
            // defer 原子（效果处理时选）结算期反问（必须选）；牌库等隐藏区/区域自结算类效果
            // 不弹选直接结算（引擎 None 模式早退单源）。
            string reject = null;
            // 出牌来源区（2026-10-29 阶段3b 牌库顶当手牌）：牌库顶虚拟手牌打出走 fromZone=Deck
            //（TopDeckPlaySource/IPlaySource 授权）；其余路径恒手牌（墓地施放已随 2026-10-30 归土改版退役）。
            // v20（2026-11-20 计划 §3.2）：interaction=声明期召唤落位计划（PickSummonPlacementAsync
            // 写 SummonCells），随声明入栈、结算期 SummonTokenHandler 逐只按序落位；null=旧行为。
            bool ok = GameActions.PlayCard(core, P1, card.CoreCard, targets,
                card.CoreCard != null && card.CoreCard.GetZone() == Zone.Deck ? Zone.Deck : Zone.Hand,
                modeIndex, null, dynamicCounts, interaction, out reject);
            if (ok)
            {
                // 出牌选格钉提前到声明成功即转 BoardState（2026-10-15 发动格拆除）：施放类型图标=玩家所选格，
                // 入场经 AssignCells 钉优先原地转正——同钉单源（旧「入场事件补钉」机制随施放占格退役）
                if (_pendingPins.Remove(card.RuntimeId, out var pin))
                    _ctrl?.Board?.PinCard(card.CoreCard, pin.x, pin.z);
                _ctrl.SettleResponseWindow().Forget();
            }
            else
            {
                _pendingPins.Remove(card.RuntimeId); // 声明失败：选格单作废
                // 同名光环=提示类弹窗（2026-12-03 用户定案）：说明「场上光环生效时，带同ID光环的卡无法使用」，
                // 不再用通用 toast 一笔带过；其余精确拒因仍走 toast（费用/目标/代价，2026-09-26 口径）。
                if (reject == RuleAuraSystem.DuplicatePlayMessage)
                    ShowTipPromptAsync(reject, "知道了", null).Forget();
                else
                    _toast.Show($"无法打出（{reject ?? "费用/条件不满足"}）");
            }
            RefreshLocal();
            return ok;
        }
        // LandFlow（手牌直点放地的旧选色弹窗链）已随 2026-10-16 弹窗退役整删：放地现役入口=
        // OnFanPlaceLand 落格箭头（同格多候选色→PickLandColorAsync 走 Region 卡牌列表）。

        // ---- 奇迹发动声明流（2026-10-20 改案；2026-10-22 B4 反馈修订：恒自动落位→选目标（可取消）→连锁检测→扣费→效果） ----

        /// <summary>奇迹发动起手（2026-10-22 玩家反馈 B4 修订：手选发动位退役——奇迹发动位无战略
        /// 语义（施放占格临时），恒自动落位首空格，与无选格回落 PreviewCastingCell / 网络局服务器
        /// first-free 同口径；仅满区拦截。）：登记选格单（PlayCardFinal 声明成功即 PinCard——
        /// PlaceCasting 钉优先落同格）→SpellDeclarationFlow（贴片预览+声明期目标收集，可取消）。
        /// 教学闸预检前置（防落位后才被拒）。</summary>
        private void BeginSpellCastAutoPlace(BattleCardView view, Card card, int modeIndex)
        {
            var board = _ctrl?.Board;
            if (board == null) return;

            // 教学闸预检（同 SpellDeclarationFlow 口径——落位前先验）
            if (RuleHooks.TutorialPlayGate?.Invoke(P1, card) is string gateReject)
            {
                _toast.Show($"教学引导：{gateReject}");
                return;
            }

            (int x, int z) picked = (-1, -1);
            foreach (var cell in BoardLayout.UnitCells(0))
                if (board.CardAt(cell.x, cell.z) == null) { picked = (cell.x, cell.z); break; }
            if (picked.x < 0) { _toast.Show("单位区已满——无法发动（奇迹须先到发动区占位）"); return; }

            _choreo?.CancelTargeting();
            _pendingPins[card.RuntimeId] = picked;
            Debug.Log($"[HandPlay] 奇迹自动落位：{view.Name} → ({picked.x},{picked.z})（B4 免手选发动区）");
            _toast.Show("已自动落位发动区");
            SpellDeclarationFlow(view, modeIndex, pickedX: picked.x, pickedZ: picked.z).Forget();
        }
        /// <summary>奇迹发动声明流：发动位/模式/费用已过 → 教学闸预检 → 预览态（贴片预览——手牌路径=
        /// 玩家所选格，自动落位路径 first-free + 手牌扇藏卡=「卡已放发动区」观感）→ 声明期目标收集
        ///（逐原子问选，可取消）→ 取消=撤销发动（PlayCard 未调：使用宣言触发等声明副作用零，选格单一并
        /// 作废，回退绝对干净）→ 确认=预览贴片无缝转正 + PlayCardFinal（真声明：进发动区+上栈+PinCard
        /// 钉所选格）→ SettleResponseWindow（连锁检测=引擎现状；无连锁结算期扣费+粒子+效果表现）。
        /// 无交互原子（全取/随机/全 defer）：收集器同步完成空表——预览同帧转正零可见闪烁
        ///（UniTask 同步前缀保证）。2026-12-13 超长方法拆分：教学闸/召唤落位/确认转正拆为
        /// 私有辅助方法（落格预览三行留编排体内），await 次序与取消/异常清理路径不变。</summary>
        private async UniTaskVoid SpellDeclarationFlow(BattleCardView view, int modeIndex,
            int pickedX = -1, int pickedZ = -1)
        {
            var core = Core;
            var card = view?.CoreCard;
            if (core == null || P1 == null || card == null) return;

            // 教学闸预检（声明期先验——防选完目标才被引擎拒；PlayCard 内终审保留同口径）
            if (TutorialGateRejectsSpell(card)) return;

            // 落格：手牌路径=玩家所选格（选格单已登记）；无选格单自动 first-free 落位
            var (cellX, cellZ) = pickedX >= 0 ? (pickedX, pickedZ) : PreviewCastingCell();
            _field?.ShowCastingPreview(card, cellX, cellZ);
            _selfFan?.SetCardActive(card.RuntimeId, false);

            try
            {
                var decl = await GameActions.CollectSpellDeclarationTargetsAsync(card, P1, modeIndex);

                if (decl == null)
                {
                    // 玩家取消——撤销发动：拆预览+还原手牌扇+选格单作废（引擎零状态）
                    _field?.HideCastingPreview();
                    _selfFan?.SetCardActive(card.RuntimeId, true);
                    _pendingPins.Remove(card.RuntimeId);
                    RefreshLocal();
                    return;
                }

                if (await ResolveSummonInteractionAsync(card, modeIndex, decl)) return; // 召唤落位取消=撤销发动（清理已在召唤步骤按取消路径完成）

                ConfirmSpellDeclaration(view, card, modeIndex, decl, cellX, cellZ);
            }
            catch (Exception ex)
            {
                // 异常兜底=按取消清理（2026-10-20 实测教训：续体异常打断声明流会滞留预览/藏卡不还=UI 卡死）
                Debug.LogException(ex);
                _field?.HideCastingPreview();
                _selfFan?.SetCardActive(card.RuntimeId, true);
                _pendingPins.Remove(card.RuntimeId);
                RefreshLocal();
            }
        }
        /// <summary>教学闸预检（声明期先验——防选完目标才被引擎拒；PlayCard 内终审保留同口径）：
        /// 被拒=选位单作废（手选发动位路径）+提示。2026-12-13 超长方法拆分：原 SpellDeclarationFlow
        /// 的「教学闸预检」段。</summary>
        private bool TutorialGateRejectsSpell(Card card)
        {
            if (RuleHooks.TutorialPlayGate?.Invoke(P1, card) is string gateReject)
            {
                _pendingPins.Remove(card.RuntimeId); // 选位单作废（手选发动位路径）
                _toast.Show($"教学引导：{gateReject}");
                return true;
            }
            return false;
        }
        /// <summary>v20 召唤落位（2026-11-20 计划 §3.2；2026-12-14 满场直送，2026-12-25 墓地移除→除外区）：主序列含召唤原子 →
        /// 逐只点选落格（PickSummonPlacementAsync）；取消=撤销发动（同 decl==null 清理——0 事件/0 费）→
        /// 返回 true 由调用方中止；确认才把 Interaction 写入 decl（随声明入栈、结算期 SummonTokenHandler
        /// 逐只按序落位；战场已满=SummonToExile，不选格直接入除外区〔2026-12-25 墓地移除〕）。2026-12-13 超长方法拆分：原
        /// SpellDeclarationFlow 的「召唤落位」段。</summary>
        private async UniTask<bool> ResolveSummonInteractionAsync(Card card, int modeIndex,
            DeclarationTargets decl)
        {
            int summonCount = GameActions.SpellMainSummonCount(card, modeIndex);
            if (summonCount > 0)
            {
                var plan = await PickSummonPlacementAsync(card, summonCount);
                if (plan == null)
                {
                    _field?.HideCastingPreview();
                    _selfFan?.SetCardActive(card.RuntimeId, true);
                    _pendingPins.Remove(card.RuntimeId);
                    RefreshLocal();
                    return true;
                }
                decl.Interaction = new InteractionParams
                {
                    SummonCells = plan.ToGrave ? null : plan.Cells,
                    SummonToExile = plan.ToGrave,
                };
            }
            return false;
        }
        /// <summary>确认：预览贴片转正（选格单经 PlayCardFinal 声明成功 PinCard——PlaceCasting 钉
        /// 优先落同格）+ PlayCardFinal 真声明（进发动区+上栈+PinCard 钉所选格）；被引擎终审拒
        ///（如弃牌代价·手牌无目标）=镜像取消路径清理——转正件已进 _castings 正片表，HideCastingPreview
        /// 够不着，走 InterruptCasting 即清口（CardActivationFailedEvent 同款）；拒绝零引擎事件，
        /// 贴片/藏卡不会随后续对账自愈（2026-10-26 bug：失败后手牌空+发动标识滞留）。
        /// 2026-12-13 超长方法拆分：原 SpellDeclarationFlow 的「确认转正+声明」段。</summary>
        private void ConfirmSpellDeclaration(BattleCardView view, Card card, int modeIndex,
            DeclarationTargets decl, int cellX, int cellZ)
        {
            // 确认：预览贴片转正（选格单经 PlayCardFinal 声明成功 PinCard——PlaceCasting 钉优先落同格）
            _field?.PromoteCastingPreview(card, cellX, cellZ);
            if (!PlayCardFinal(view, decl.Targets, modeIndex, decl.DynamicCounts, decl.Interaction))
            {
                // 声明被引擎终审拒（如弃牌代价·手牌无目标）：镜像取消路径清理。转正件已进
                // _castings 正片表，HideCastingPreview 够不着——走 InterruptCasting 即清口
                // （CardActivationFailedEvent 同款）；拒绝零引擎事件，贴片/藏卡不会随后续
                // 对账自愈（2026-10-26 bug：失败后手牌空+发动标识滞留）。
                _field?.InterruptCasting(card.RuntimeId);
                _selfFan?.SetCardActive(card.RuntimeId, true);
                RefreshLocal();
            }
        }
        /// <summary>声明期贴片预览落格（无选格回落用——pickedX<0 时调用；手牌路径已改玩家手选发动位 2026-10-20）：
        /// 镜像 BoardState.PlaceCasting 奇迹档（first-free——UnitCells(0) 首个无占用格；
        /// 预览期无状态变更，引擎届时落同格）。满格 (-1,-1)=无贴片预览。</summary>
        private (int x, int z) PreviewCastingCell()
        {
            var board = _ctrl?.Board;
            if (board == null) return (-1, -1);
            foreach (var c in BoardLayout.UnitCells(0))
                if (board.CardAt(c.x, c.z) == null)
                    return (c.x, c.z);
            return (-1, -1);
        }
        /// <summary>放地锁产色（2026-10-16 弹窗退役：旧选色弹窗→Region 卡牌列表，min=1 强制选；
        /// 单色直落）。null=缺 Region 静默取消（本次放置作废）。</summary>
        private async UniTaskVoid PickLandColorAsync(BattleCardView view, List<ManaType> colors)
        {
            if (colors == null || colors.Count == 0) return;
            if (colors.Count == 1)
            {
                LandFinal(view, colors[0]);
                return;
            }
            var options = new List<string>(colors.Count);
            foreach (var c in colors) options.Add($"锁定 {BattleView.ManaZh(c)} 产色");
            int? picked = await PickRegionOptionAsync("选择地牌产色", options);
            if (picked == null) return;
            LandFinal(view, colors[picked.Value]);
        }
        /// <summary>放地终态：AddToElementPool(锁色)——拒绝原因引擎直读（2026-11-03 失败提示细化）。</summary>
        private void LandFinal(BattleCardView card, ManaType color)
        {
            string landReason = null; // 预置 null：Core 为空短路时 out 不赋值（CS0165）
            bool ok = Core != null && GameActions.AddToElementPool(Core, P1, card.CoreCard, color, out landReason);
            if (!ok) _toast.Show(landReason ?? "无法放入元素池（上限/资格）");
            RestoreFan(); // 放地即时对账（2026-10-14）：手牌扇收卡+地格「可用/上限」上盘——
                          // RefreshLocal 只刷 2D 信息栏，扇区/3D 摆位原要等下一事件才补（入池只发 ElementPoolAddEvent）
        }
        // ======================================== 手牌扇出牌接线（2026-10-14 放置/发动按钮 + 箭头选格） ========================================

        /// <summary>扇区卡 → 引擎手牌卡（RuntimeId 对账；不在手=已过态返回 null）。
        /// 牌库顶虚拟手牌（2026-10-29 阶段3b）：手牌对账落空再查牌库顶（RuntimeId 同键——
        /// 「只可打出」的出牌链由此找到卡实例）。</summary>
        private Card FanCardOf(HandFanCard fan)
        {
            if (fan == null || Core == null || P1 == null) return null;
            foreach (var c in Core.ZoneManager.GetCards(P1, Zone.Hand))
                if (c != null && c.RuntimeId == fan.RuntimeId) return c;
            var top = TopDeckVirtualCard();
            return top != null && top.RuntimeId == fan.RuntimeId ? top : null;
        }
    }
}
