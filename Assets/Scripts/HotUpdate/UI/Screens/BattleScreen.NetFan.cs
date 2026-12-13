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
    /// BattleScreen·联机出牌：手牌闸刷新与可用性、用牌/落币 intent 上行、选格暂存与扇面还原。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        /// <summary>网络局双扇对账：己方手牌正面（快照 OwnRuntimeIds）；对手=数量背面+展示卡翻正面。</summary>
        private void RefreshFansNet()
        {
            if (BattleRevealDirector.SuppressHandFan) return;
            var d = _view;
            if (d == null) return;

            var self = new List<HandFanCardData>();
            foreach (var card in d.SelfHand)
                self.Add(new HandFanCardData
                {
                    RuntimeId = card.RuntimeId,
                    Item = CardOverlayItem.FromHand(card),
                    FaceUp = true,
                });
            _selfFan?.SetCards(self);

            // 对手手牌：背面按数量（RuntimeId 隐藏——合成键）；被展示（Exposed）的经 RevealedZoneCards 翻正面
            var exposed = new List<SerializableRuntimeCardState>();
            if (_netSnapshot?.RevealedZoneCards != null)
                foreach (var z in _netSnapshot.RevealedZoneCards)
                    if (z != null && (Zone)z.Zone == Zone.Hand && z.Seat == 1 - d.NetViewerSeat)
                        exposed.AddRange(z.Cards ?? Array.Empty<SerializableRuntimeCardState>());
            var opp = new List<HandFanCardData>();
            int backs = Math.Max(0, d.Opp.HandCount - exposed.Count);
            for (int i = 0; i < backs; i++)
                opp.Add(new HandFanCardData { RuntimeId = 0x80000000u + (uint)i, Item = BlankBack(0), FaceUp = false });
            foreach (var s in exposed)
            {
                var v = BattleView.FromRuntime(s, null, ownerIsOpponent: true);
                opp.Add(new HandFanCardData { RuntimeId = s.RuntimeId, Item = CardOverlayItem.FromHand(v), FaceUp = true });
            }
            _oppFan?.SetCards(opp);

            // 可发动性精确化（2026-10-28 取代「主阶段全亮」近似）：逐卡费用可付/永久物空格
            //（放地上限在 NetFanCanPlaceLand）——置灰口径与本地一致（SetPlayable 同源）
            if (_selfFan != null)
                foreach (var card in d.SelfHand)
                {
                    bool castable = NetCardCastableNet(card);
                    _selfFan.SetPlayable(card.RuntimeId, castable, false);
                }
        }

        // ---- 网络局交互（intent 上行） ----

        private bool NetFanGate()
        {
            var d = _view;
            return !_gameEnded && d != null && d.MyTurn && d.Phase == PhaseType.Main && !IsTargetSelecting();
        }

        /// <summary>网络「使用」条件（2026-11-01 SpUse 退役·合并口径）：普通出牌=NetCardCastableNet。</summary>
        private bool NetFanCanUse(HandFanCard fan)
        {
            if (!NetFanGate()) return false;
            var card = NetHandViewOf(fan);
            if (card == null) return false;
            return NetCardCastableNet(card);
        }

        /// <summary>网络逐卡可发动（2026-10-28 可用性精确化，取代「主阶段全亮」近似）：
        /// 费用任一模式可付（快照每色可用量）+ 永久物另需单位区空格——同本地 CardCastableNow
        /// 口径；数据源=快照（WalletByColor/单位占用），服务器仍真校验（Error+toast 兜底）。
        /// 已知近似：法术锚价（SpellCastAnchor 绑引擎卡实例）未并入，法术显示偏亮由服务器拒兜底。</summary>
        private bool NetCardCastableNet(BattleCardView card)
        {
            var data = DataOf(card);
            if (data == null) return false;
            int modes = Math.Max(1, CostDerivationService.GetModeCount(data));
            bool ok = false;
            for (int i = 0; i < modes && !ok; i++)
                ok = NetCanAfford(data, i);
            if (!ok) return false;
            if (data.Supertype != Cardtype.Spell)
                return NetEmptyUnitCells().Count > 0; // 永久物=单位区空格（法术恒自动落位；2026-12-03 无场地豁免）
            return true;
        }

        /// <summary>网络可付判定：恒推导费用账单 vs 快照每色可用量（WalletByColor=
        /// GetAvailableManaCount：钱包+未横置地牌现取现用合计）。Any（万能货币）由付完
        /// 本色后的盈余垫付（链尾垫付同口径）。</summary>
        private bool NetCanAfford(CardData data, int modeIndex)
        {
            var d = _view;
            if (d == null) return false;
            var bill = ElementPaymentValidator.NormalizeBill(CardCostService.GetRuntimeCost(data, modeIndex));
            if (bill.Count == 0) return true;
            var avail = d.Self.WalletByColor;
            int surplus = 0;
            foreach (var kv in bill)
            {
                if (kv.Key == ManaType.Any) continue;
                int have = (int)kv.Key >= 0 && (int)kv.Key < avail.Length ? avail[(int)kv.Key] : 0;
                if (kv.Value > have) return false;
                surplus += have - kv.Value;
            }
            return !bill.TryGetValue(ManaType.Any, out var anyNeed) || anyNeed <= surplus;
        }

        private bool NetFanCanPlaceLand(HandFanCard fan)
        {
            if (!NetFanGate()) return false;
            var data = DataOf(NetHandViewOf(fan));
            if (data == null) return false;
            // 可作地牌（唯一判定口，静态口径）：三型/非抉择/非0费/有可锁色；
            // 被费用指示物减到 0 的运行态由服务器 TryAddToPool 终审兜底
            if (!ElementPoolSystem.CanPlaceAsLand(data)) return false;
            // 地牌池上限（快照 LandCap vs 我方已放地牌数——同本地 CanAddLand 口径）
            var d = _view;
            return (d?.SelfLands?.Count ?? 0) < (d?.Self.LandCap ?? 0);
        }

        /// <summary>可锁产色（GetLandColorChoices 网络侧口径——CardData 单源重载直转，锚价开格 2026-10-23）。</summary>
        private static List<ManaType> NetLandColorChoices(CardData data)
            => ElementPoolSystem.GetLandColorChoices(data);

        /// <summary>扇区卡 → 视图手牌卡（RuntimeId 对账；不在手=已过态返回 null）。</summary>
        private BattleCardView NetHandViewOf(HandFanCard fan)
        {
            if (fan == null) return null;
            foreach (var c in _view?.SelfHand ?? new List<BattleCardView>())
                if (c != null && c.RuntimeId == fan.RuntimeId) return c;
            return null;
        }

        /// <summary>网络「使用」点击（2026-11-01 上卡·SpUse 退役）：
        /// 多主动法术按卡面效果行选中模式（selectedMode 上行）。服务器终审一切。</summary>
        private void NetOnFanUse(HandFanCard fan)
        {
            var card = NetHandViewOf(fan);
            if (card == null || !NetFanGate())
            {
                // 2026-11-03 失败提示细化：非回合/非主阶段给可读反馈（与本地 GateFanMyMain 对称；
                // 目标选择期不弹——其自有选择 UX）
                if (card != null && !_gameEnded && _view != null && !IsTargetSelecting())
                    _toast.Show(!_view.MyTurn ? "对手回合，暂不可操作" : "当前不是主要阶段");
                return;
            }
            NetUseCardAsync(card, fan.SelectedEffectMode).Forget();
        }

        /// <summary>网络出牌：模式抉择（Region）→ 永久物（生物/结界）
        /// 棋盘选格（光圈候选，同本地交互——钉 NetCellPins 随快照生效）→ IntentPlayCard
        ///（目标 null=结算期反问回弹）。法术恒自动落位（B4 定案）；选格钉=客户端表现层权威
        ///（快照不承载坐标）。2026-11-01 抉择上卡：多主动法术不再弹
        /// 「选择要发动的效果」Region 窗——模式=卡面效果行直选（selectedMode，同本地口径）；
        /// 永久物多模式照旧弹窗。）</summary>
        private async UniTaskVoid NetUseCardAsync(BattleCardView card, int selectedMode = 0)
        {
            var data = DataOf(card);
            if (data == null) return;

            int modeIndex = 0;
            if (GetModeCount(card) >= 2)
            {
                if (data.Supertype == Cardtype.Spell)
                {
                    modeIndex = Mathf.Clamp(selectedMode, 0, CostDerivationService.GetModeCount(data) - 1);
                }
                else
                {
                    var labels = FindChoiceLabels(data);
                    int modeCount = Math.Max(2, CostDerivationService.GetModeCount(data)); // P12：非充能主动效果数
                    var options = new List<string>();
                    for (int i = 0; i < modeCount; i++)
                    {
                        string name = i < labels.Count && !string.IsNullOrEmpty(labels[i]) ? labels[i] : $"模式 {i + 1}";
                        options.Add(name);
                    }
                    int? picked = await PickRegionOptionAsync("选择模式", options);
                    if (picked == null) return; // 取消/缺 Region：本次不出牌
                    modeIndex = picked.Value;
                }
            }

            // 2026-12-03 场地概念移除：所有永久物（生物/结界）都走单位区选格，不再有场地卡固定落位。
            // 永久物（2026-10-28 用户反馈：结界/生物不再 first-free 自动落位）——棋盘选格后发
            if (data.Supertype != Cardtype.Spell && !await NetPickUnitCellAsync(card)) return;

            // v19 落格上行：选格结果（观察者坐标）→ 绝对坐标（ViewerSeat==1 镜像换算）随 intent 携带；
            // 服务端校验（己方单位格+空格）后 PinCard 权威钉格、快照回传实际格。法术恒 -1。
            int cellX = -1, cellZ = -1;
            if (_netPickX >= 0)
            {
                int viewerSeat = _view?.NetViewerSeat ?? _netSnapshot?.ViewerSeat ?? 0;
                int x = _netPickX, z = _netPickZ;
                if (viewerSeat == 1) (x, z) = BoardLayout.MirrorSeat(x, z); // 观察者→绝对
                cellX = x; cellZ = z;
            }
            _netPickX = _netPickZ = -1; // 消费即清（防下张法术误带）

            _netClient.Send(NetworkMessageType.IntentPlayCard, new MsgIntentPlayCard
            {
                CardRuntimeId = card.RuntimeId,
                FromZone = (int)Zone.Hand,
                ModeIndex = modeIndex,
                Targets = null, // 声明期目标不预收：结算期经 SelectRequest 反问（服务器候选集权威）
                CellX = cellX,
                CellZ = cellZ,
            });
        }

        /// <summary>网络局选格暂存（v19）：观察者坐标——NetUseCardAsync 换算绝对坐标随 intent 上行。
        /// 字段带出而非元组返回（AOT 口径：不引入 UniTask&lt;Nullable&lt;ValueTuple&gt;&gt; 新泛型组合）。</summary>
        private int _netPickX = -1, _netPickZ = -1;

        /// <summary>网络永久物选格（光圈候选=己方单位区空格，同本地 BeginUseCellPicking 交互）：
        /// 点格=记 _netPickX/_netPickZ（NetUseCardAsync 镜像换算绝对坐标随 intent 上行——v19 服务端
        /// 权威钉格）+ 写 NetCellPins 兜底（仅快照无坐标的 fallback 路径消费）；取消返回 false。
        /// 满区 toast 拦截。</summary>
        private async UniTask<bool> NetPickUnitCellAsync(BattleCardView card)
        {
            _netPickX = _netPickZ = -1;
            var options = NetEmptyUnitCells();
            if (options.Count == 0) { _toast.Show("单位区已满——无法打出"); return false; }

            _choreo?.CancelTargeting();
            _selfFan?.SetVisible(false);
            var origin = BoardLayout.CharacterCell(0);
            var picked = await PickCellAsync(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options);
            if (picked == null)
            {
                RestoreFanNet();
                return false;
            }
            _netPickX = picked.Opt.X;
            _netPickZ = picked.Opt.Z;
            NetCellPins.Pin(card.RuntimeId, _netPickX, _netPickZ); // 兜底：仅快照无坐标的旧路径消费
            RestoreFanNet();
            Debug.Log($"[HandPlay] 网络永久物选格：{card.Name} → 观察者格 ({_netPickX},{_netPickZ})（v19 随 intent 上行，服务端权威钉格）");
            return true;
        }

        /// <summary>网络局空格候选（己方单位区未被单位占用的格——视图坐标权威；
        /// 施放卡不占格——S3b 收口 2026-11-05 起 CastingCards 恒 X=-1 不参与占用）。</summary>
        private List<BattleCellPicker.CellOption> NetEmptyUnitCells()
        {
            var occupied = new HashSet<int>();
            foreach (var u in _view?.SelfUnits ?? new List<BattleCardView>())
                if (u != null && u.X >= 0) occupied.Add(u.X * 100 + u.Z);
            var options = new List<BattleCellPicker.CellOption>();
            foreach (var cell in BoardLayout.UnitCells(0))
                if (!occupied.Contains(cell.x * 100 + cell.z))
                    options.Add(new BattleCellPicker.CellOption { X = cell.x, Z = cell.z, ColorIndex = -1 });
            return options;
        }

        private void NetOnFanPlaceLand(HandFanCard fan)
        {
            var card = NetHandViewOf(fan);
            if (card == null || !NetFanGate()) return;
            // 可作地牌闸（2026-11-17 拖拽改版后本口是联机放地主入口）：不满足=不发 intent
            var data = DataOf(card);
            if (!ElementPoolSystem.CanPlaceAsLand(data))
            {
                _toast.Show("不可作为地牌放置（抉择/0费/无可锁产色）");
                return;
            }
            var d = _view;
            if ((d?.SelfLands?.Count ?? 0) >= (d?.Self.LandCap ?? 0))
            {
                _toast.Show("地牌槽已满");
                return;
            }
            NetPlaceLandAsync(card).Forget();
        }

        /// <summary>网络放地（2026-10-28 改版：棋盘选格取代 Region 弹窗——同本地交互）：
        /// 候选格=可锁色 → BoardLayout 固定元素格（与 FillLandsNet/AssignLandCells 同构映射）；
        /// 点格→单色直发 IntentAddToElementPool（ModeIndex=锁色）；同格多候选色=Region 列表消歧
        ///（本地同款）；取消恢复手牌扇。</summary>
        private async UniTaskVoid NetPlaceLandAsync(BattleCardView card)
        {
            var colors = NetLandColorChoices(DataOf(card));
            if (colors == null || colors.Count == 0) return;

            // 候选格（cell → 候选色集）：颜色→固定元素格映射（观察者视角己方 owner=0）
            var cellColors = new Dictionary<(int x, int z), List<ManaType>>();
            var options = new List<BattleCellPicker.CellOption>();
            foreach (var color in colors)
            {
                var cell = BoardLayout.LandCellOfElement(0, color);
                if (cell.x < 0) continue;
                if (!cellColors.TryGetValue((cell.x, cell.z), out var list))
                {
                    list = new List<ManaType>();
                    cellColors[(cell.x, cell.z)] = list;
                    options.Add(new BattleCellPicker.CellOption { X = cell.x, Z = cell.z, ColorIndex = (int)color });
                }
                list.Add(color);
            }
            if (options.Count == 0) { _toast.Show("地牌行无空位（颜色数超格）"); return; }

            _choreo?.CancelTargeting();
            _selfFan?.SetVisible(false);
            var origin = BoardLayout.CharacterCell(0);
            var picked = await PickCellAsync(BattleBoardGrid.WorldPositionOf(origin.x, origin.z), options);
            if (picked == null) { RestoreFanNet(); return; } // 取消
            RestoreFanNet();

            var candidates = cellColors[(picked.Opt.X, picked.Opt.Z)];
            if (candidates.Count == 1)
            {
                NetLandFinal(card, candidates[0]);
                return;
            }
            // 同格多候选色：Region 列表消歧（本地 PickLandColorAsync 同款）
            var labels = candidates.Select(c => $"锁定 {BattleView.ManaZh(c)} 产色").ToList();
            int? idx = await PickRegionOptionAsync("选择地牌产色", labels);
            if (idx == null) return;
            NetLandFinal(card, candidates[idx.Value]);
        }

        private void NetLandFinal(BattleCardView card, ManaType color)
        {
            Debug.Log($"[HandPlay] 网络放地：{card.Name} → 锁定 {BattleView.ManaZh(color)}（棋盘选格确认）");
            _netClient.Send(NetworkMessageType.IntentAddToElementPool, new MsgIntentAddToElementPool
            {
                CardRuntimeId = card.RuntimeId,
                ModeIndex = (int)color, // 2026-10-11 锁色定案：ModeIndex 复用为 ManaType 枚举值
            });
        }

        /// <summary>网络局手牌扇恢复（选格取消/确认后——同本地 RestoreFan 口径，走网络刷新链）。</summary>
        private void RestoreFanNet()
        {
            _selfFan?.SetVisible(true);
            RefreshFansNet();
        }
    }
}
