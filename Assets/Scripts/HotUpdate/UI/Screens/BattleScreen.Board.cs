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
    /// BattleScreen·棋盘输入：字段指针轮询、点格/点区/点角色格分发与单位动作弹层。
    /// 格面按钮对账住 BattleScreen.TileButtons.cs，单位效果发动住 .UnitEffects.cs，浮层（区域/信息/牌库预览）住 .Overlays.cs。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ======================================== 守卫窗口（2026-10-14：对手攻击时点守卫生物出箭头拦截） ========================================



        /// <summary>点【攻击】键/角色攻击（2026-10-16 与生物同款箭头选目标）：箭头自角色格拉出，
        /// 悬停对方单位/角色格（目标=角色回传 null→P2），点击确认→角色攻击宣言——引擎侧 Player
        /// 攻击者已全面支持（CanDeclareAttack 弹药同门、结算后烧光弹药）。
        /// 伪视图钉角色格、RuntimeId 保持 0（=编舞器 IdOf 的角色哨兵，与 AI 角色攻击宣言同口径）。</summary>
        private void OnClickSelfHero()
        {
            if (IsTargetSelecting()) return; // 目标选择期不开新选择（两语义裁定·见 OnClickHeroZone）
            if (!GateFanMyMain()) return;
            var core = Core;
            if (core == null || P1 == null) return;
            int ammo = P1.GetPower(); // Player 分支=HeroAttackCounter 弹药层数钳非负
            if (ammo <= 0) { _toast.Show("角色无弹药（攻击力 0）"); return; }
            if (_choreo == null) { _toast.Show("战场编舞未就绪，无法发起角色攻击"); return; }

            var cell = BoardLayout.CharacterCell(0);
            var heroView = new BattleCardView { Name = "角色", X = cell.x, Z = cell.z };
            _choreo.BeginTargeting(heroView, target =>
            {
                Entity captured = target != null && target.CoreCard != null ? (Entity)target.CoreCard : P2;
                string heroAttackReason = null; // 预置 null：captured 短路时 out 不赋值（CS0165）
                if (captured == null || !_ctrl.DeclareAttack(P1, P1, captured, out heroAttackReason))
                {
                    // 引擎真因（2026-11-03 失败提示细化）：潜行/隐密等目标侧原因对角色攻击同样生效
                    _toast.Show(heroAttackReason ?? "无法对该目标攻击");
                    RefreshField();
                    return;
                }
                _ctrl.SettleResponseWindow().Forget();
                RefreshField();
            });
        }
        // ======================================== 3D 棋盘指针（2026-10-13 悬停/点击统一入口） ========================================



        /// <summary>3D 棋盘指针轮询（UiKit.Updater.Tick）：每帧一次共享射线——
        /// 悬停路由（单位格=四段卡信息/特殊格与功能地块=hover-info 文本），左键点击路由
        /// （功能地块/特殊格 Information 查阅/角色格角色与技能详情/地牌信息）。
        /// UI 命中让路且不收钮（销毁按钮会吞掉 onClick，原口径）；单位模型 collider 已拆，
        /// 打格反查是既定通路。2026-11-23 图标改版：头顶能力图标常驻（BattleUnitAbilityIcons，
        /// 可用态开点击面；命中名 unit-act-* 前置路由=TryUnitActionIcon，位图=ReconcileTileButtons）。
        /// 2026-10-18 安卓滑动输入：鼠标/触摸统一走 BattlePointer（触摸点击=抬起裁决、
        /// 落点=手指原始点位；PC 口径零变化）。</summary>
        /// <remarks>2026-12-13 超长方法拆分：让路/闸门/射线各段拆为下方私有步骤方法，编排按原语句序调用（早退 return 闸改 bool 返回）。</remarks>
        private void PollFieldPointer()
        {
            BattlePointer.Sample(); // 鼠标/触摸统一采样（同帧幂等）——本屏与选择循环共源
            // 守卫窗口：暂时关闭己方手牌扇射线（按钮条件本就全灭；透明底板/悬停卡会盖住
            // 棋盘上的守卫格，导致 overUI 拦掉守卫点击）。窗口结束立即恢复。
            _selfFan?.SetRaycastsEnabled(!(_decision != null && _decision.GuardWindowOpen));
            _decision?.PollProbe(); // 取证心跳（2026-10-17 口径，2026-10-18 B3 收口进决策中枢；快照供数在装配处）

            if (TryPollPointerGiveWays()) return; // 牌库预览收口（恒 false）
            if (TryPollPointerOverlayGates()) return; // Information 让路+五段式开场闸（开场接管=true）
            if (TryPollPointerActionGates()) return; // 动作位图对账+编舞目标/选格/UI 三闸（让路=true）
            PollPointerBoardRay(); // 射线裁决+守卫窗/悬停/点击路由（收尾段）
        }
        /// <summary>牌库预览收口：真实目标选择触发时自动关闭渲染目标选择。恒返回 false
        ///（2026-12-14 起手牌拖拽让路整段删除，方法名保留调用序）。</summary>
        private bool TryPollPointerGiveWays()
        {
            // 牌库预览条让路（2026-10-26 定案：真实的目标选择触发时自动关闭渲染目标选择）：
            // 列表型（Region 选择）+棋盘型（守卫窗/选格/攻击选目标）任一在身即收
            if (_deckPreviewOwner >= 0 && ((_regionSelector != null && _regionSelector.IsOpen)
                || (_cellPicker != null && _cellPicker.Active)
                || (_choreo != null && _choreo.IsTargeting)
                || (_decision != null && _decision.GuardWindowOpen)))
                CloseDeckPreview();
            return false;
        }
        /// <summary>Information 让路与五段式开场闸：3D 接管态（守卫窗/选格/攻击箭头）Information 关闭让位
        ///（Region 选择在身不关）；开场段指针交开场导演、悬停层清空防残文案。返回 true=指针已被开场导演消费。
        /// 2026-12-13 超长方法拆分：原 PollFieldPointer 的「Information 让路+开场闸」段（块内 return 改 return true）。</summary>
        private bool TryPollPointerOverlayGates()
        {
            // Information 让路（2026-11-03 需求4）：3D 接管态（守卫窗/选格/攻击箭头）Information
            // 关闭让位；Region 选择在身不关——候选条收起（btn-hide）时允许查阅（需求6，与预览条口径相反）
            if (_infoCtl != null && _infoCtl.IsOpen && ((_cellPicker != null && _cellPicker.Active)
                || (_choreo != null && _choreo.IsTargeting)
                || (_decision != null && _decision.GuardWindowOpen)))
                CloseInformation();

            if (_opening != null && _opening.Active)
            {
                // 五段式开场闸（2026-10-19 掷币演出挪战场）：段一~四无 Core，游戏点击分支全拦——
                // 指针交开场导演（deckpick- 选卡组分发/其余点击=演出段快进），悬停层清空防残文案。
                _hoverProv.Clear();
                _opening.PollPointer();
                return true;
            }
            return false;
        }
        /// <summary>可用动作位图对账与三道让路闸：先 ReconcileTileButtons（3D 动作钮单源每帧对账），
        /// 再依次编舞目标选择/选格器/UI 命中三闸——命中任一即清悬停层并让路。返回 true=指针已被某闸消费。
        /// 2026-12-13 超长方法拆分：原 PollFieldPointer 的「动作位图+三闸」段（块内 return 改 return true）。</summary>
        private bool TryPollPointerActionGates()
        {
            ReconcileTileButtons(); // 可用动作位图每帧对账先行（3D 动作钮触发/内容/关闭单源；让路路径同样收钮）
            if (_choreo != null && _choreo.IsTargeting)
            {
                _hoverProv.Clear(); // 攻击目标选择中：悬停/点击由编舞器消费（寻路箭头跟随），本屏路由让路
                return true;
            }
            if (_cellPicker != null && _cellPicker.Active)
            {
                _hoverProv.Clear(); // 放地/出牌选格中：点击由选格器消费（箭头跟随+候选格高亮），本屏路由让路
                return true;
            }
            if (BattlePointer.OverUI) // UI 让路口径统一（2026-10-22 B2）：无参 IsPointerOverGameObject
                // 触摸下基本恒 false（不采手指位），与选择循环（BattlePointer）口径分裂——曾致触摸经
                // UGUI 区漏判为棋盘点击；OverUI 在本方法开头 Sample() 已刷新（鼠标/触摸同源）。
            {
                _hoverProv.Clear();
                return true;
            }
            return false;
        }
        /// <summary>射线裁决与路由（收尾段）：相机/视图缺失守卫 → 共享射线取格名 → 守卫窗归决策中枢
        ///（守卫图标前置路由）→ 悬停路由 + 左键确认点击路由 HandleFieldClick。
        /// 2026-12-13 超长方法拆分：原 PollFieldPointer 的「射线+路由」段（段内 return 保持原样）。</summary>
        private void PollPointerBoardRay()
        {
            var cam = BattleStageDirector.WorldCam;
            if (cam == null || _view == null)
            {
                _hoverProv.Clear();
                if (BattlePointer.ConfirmPressed) CloseRegion();
                return;
            }
            RaycastHit hit;
            // 裁决点（触摸=手指原始点位；确认帧=确认落点）——悬停与点击同射线
            var aim = BattlePointer.ConfirmPressed ? BattlePointer.ConfirmPoint : BattlePointer.AimPoint;
            bool hasHit = Physics.Raycast(cam.ScreenPointToRay(aim), out hit, 300f);
            var hitCollider = hasHit ? hit.collider : null;
            var hitName = hitCollider != null ? hitCollider.gameObject.name : "";
            // 守卫窗口：点守卫者/角色/攻击者全归决策中枢——候选单位的守卫图标点亮可点（守卫图标
            // =选守卫者，v4 §10.2 两段式随迁），攻击者/无动作格原口直进（悬停帧 btnKind 空照常路由）。
            // 2026-11-23 改版：图标=常驻（无「弹钮组/收钮」动作）——灰图标碰撞体关=点击穿透原路由
            if (_decision != null && _decision.GuardWindowOpen)
            {
                if (BattlePointer.ConfirmPressed && TryUnitActionIcon(hitName)) return; // 守卫图标前置路由（先于格点击）
                _decision.HandlePointer(hitName, cam);
                return;
            }
            _hoverProv.Handle(hitName);
            if (BattlePointer.ConfirmPressed) HandleFieldClick(hitName, hasHit ? hit.point : default);
        }
        // ---- 悬停路由 ----

        // ---- 悬停信息文案 ----

        /// <summary>阶段显示格文字（【己方主要阶段】式——BattleHudRow.SetPhase 喂文，8 字 2.6 号贴格宽）。</summary>
        private static string PhaseTileText(BattleViewData d)
            => PhaseTileText(d.Phase, d.MyTurn);
        /// <summary>阶段显示格文字（相位+行方直组——2026-10-26 事件序喂数：OnPhaseAnnounced 用事件载荷组字，
        /// 与对账版同源单口）。</summary>
        private static string PhaseTileText(PhaseType phase, bool myTurn)
            => $"【{(myTurn ? "己方" : "对手")}{BattleView.PhaseZh(phase)}阶段】";
        // 相位播报/牌库标记/赋予粒子四钩已随二期 A 数据化退役（2026-11-11）：投影器只构造
        // BattleFxOp（PhaseAnnounce/DeckMark/KeywordBurst/CounterBurst）经 LocalFilmSource.Present
        // 路由——轮内挂帧随播/轮外即时执行；执行侧=BattleFxOpExecutor（PlaybackFx ref 口同实现）。

        /// <summary>角色【发动】键高亮门禁：2026-12-25 定稿版删除角色技能系统后恒 false（发动键不再点亮）。</summary>
        private bool HeroHasActivatableSkill() => false;
        // ---- 悬停族转发桩（2026-10-18 拆分——单源在 BattleHoverInfoProvider，屏内调用点零改动） ----
        private static bool TryParseTile(string hitName, out int x, out int z)
            => BattleHoverInfoProvider.TryParseTile(hitName, out x, out z);
        private int ZoneCount(Player owner, Zone zone)
            => BattleHoverInfoProvider.ZoneCountOf(Core, owner, zone);
        private List<Card> ExposedDeckCards(Player owner)
            => BattleHoverInfoProvider.ExposedDeckCardsOf(Core, owner);
        // ---- 点击路由 ----

        /// <summary>左键点击路由（2026-11-23 改版：格前/弹窗/文字钮组三代入口退役——点头顶能力图标
        /// （常驻，可用态才开点击面）执行动作，处理器经 OnUnitActionButton 沿用既有入口；其余落点走
        /// 原信息展示语义）。功能地块/特殊格/地牌/施放图标路由不变。
        /// 2026-11-15 地牌 UI 回退：恢复 5 个六边形格（4 色地牌格 + Any），点地牌格开该格 Information。</summary>
        /// <remarks>2026-12-13 超长方法拆分：功能地块/命中格处理拆为下方私有步骤方法，编排按原语句序调用。</remarks>
        private void HandleFieldClick(string hitName, Vector3 hitPoint = default)
        {
            CloseDeckPreview(); // 旧牌库预览条随 2026-11-03 牌组进 Information 退役——留收口兜底（恒空转）

            // 目标请求的盘面候选（场上单位/角色格——RegionTargetSelector 路由拆分·2026-12-20；压缩区域
            // 候选（元素池/手牌/除外区等）仍走列表不经此）由棋盘点选接管：先于普通格路由消费点击，并经请求
            // 候选表校验被点格（TryPickBoardTarget 只认候选格——非法格无效不选中）；单目标点格即确认，
            // 多目标点格=切换选中、走「确定」；选择期其余棋盘点击一律吞掉，避免误触普通操作。箭头（效果
            // 来源→指针）与候选波由选择器自身逐帧绘制，不经本路由。放地/出牌选格走 BattleCellPicker，
            // 与本路由无关、行为不变。
            if (_regionSelector != null && _regionSelector.BoardSelectionActive)
            {
                if (TryParseTile(hitName, out int targetX, out int targetZ))
                    _regionSelector.TryPickBoardTarget(targetX, targetZ);
                return;
            }

            // 头顶能力图标命中前置（2026-11-23）：可用态才开点击面——命中即可用，执行动作
            if (TryUnitActionIcon(hitName)) return;

            if (TryHandleHudTileClick(hitName)) return; // 功能地块（结束回合格）——2026-12-13 超长方法拆分

            // 施放占格类型图标（2026-10-15 发动格拆除）：点击=该方发动区列卡（2026-12-15 起走 Information
            // 「发动中」查阅——原 Select 浏览面板删除；反制指向/查看入口，原发动格点击入口随格拆除迁移至此）
            var casting = _hoverProv.CastingCardAt(hitName);
            if (casting != null)
            {
                OpenInformationActivation(BoardLayout.OwnerOf(casting.X, casting.Z) == 0 ? P1 : P2);
                return;
            }

            int x, z;
            if (!TryParseTile(hitName, out x, out z)) { CloseRegion(); return; }

            HandleBoardCellClick(x, z); // 格按压反馈/特殊格/单位格/地牌格/收口——2026-12-13 超长方法拆分
        }
        /// <summary>功能地块点击（BattleHudRow 中线状态行：结束回合格可点；两时间/连锁速度格纯展示——
        /// 未认领名走 TryParseTile 失败分支收弹窗）。返回 true=点击已被结束回合格分支消费
        ///（块内各路径均以 return true 收口）。
        /// 2026-12-13 超长方法拆分：原 HandleFieldClick 的「hud-tile-end-turn 功能地块」段
        ///（块内 return 改 return true，缩进随新宿主规整）。</summary>
        private bool TryHandleHudTileClick(string hitName)
        {
            // 功能地块（BattleHudRow 中线状态行：结束回合格可点；两时间/连锁速度格纯展示——
            // 未认领名走 TryParseTile 失败分支收弹窗，无需另接点击）
            if (hitName == "hud-tile-end-turn")
            {
                Debug.Log("[HUD地块] 点击：结束回合");
                // 按压反馈同棋盘格（2026-11-12）：改名认领格走 PlayHud 直喂 Transform——
                // 纯视觉先于各闸（对手回合被拦也照压=点击有响应），不改路由不进结算链
                BattleTilePress.PlayHud(BattleHudRow.EndTurnTile);
                CloseRegion();
                if (IsTargetSelecting()) return true; // Region 抉择/反问在身：先完成选择再推进（非模态须自防重入）
                if (NetActive) { OnEndTurnFan().Forget(); return true; } // 网络局：视图闸在 NetEndTurn（Core 侧门不适用）
                // 仅己方回合可点（2026-10-14 定案）：对手回合就地提示，不再静默吞（引擎闸仍在 OnEndTurnFan 兜底）
                if (Core == null || _ctrl == null || _ctrl.TurnPlayer != P1)
                {
                    _toast.Show("对手回合进行中，暂不可结束回合");
                    return true;
                }
                OnEndTurnFan().Forget();
                return true;
            }
            return false;
        }
        /// <summary>命中棋盘格后的格内处理：整格按压反馈（纯视觉 fire-and-forget）→ 特殊格分流
        /// HandleZoneCellClick → 无动作单位格收面板 → 地牌格 Information/旧取证日志 → 收口 CloseRegion。
        /// 2026-12-13 超长方法拆分：原 HandleFieldClick 的「命中格处理」段（x/z 由编排方法解析后传入）。</summary>
        private void HandleBoardCellClick(int x, int z)
        {
            // 格子按压反馈（2026-11-11 木桩测试需求）：命中任意格（单位/地牌/特殊/角色/空格）
            // 整格按下-回弹、挂件随格同动——纯视觉 fire-and-forget，在 role 分发前触发，
            // 不改任何路由分支、不进结算链
            BattleTilePress.Play(_field, x, z);

            // 特殊格分流（两侧列 x0/x7 不承载单位/地牌——BoardLayout 保证）
            var role = BoardLayout.RoleOf(x, z);
            if (role != CellRole.Unit && role != CellRole.Land && role != CellRole.Edge)
            {
                HandleZoneCellClick(role, BoardLayout.OwnerOf(x, z));
                return;
            }

            // 单位格体（有动作的已在方法头弹窗返回；此处=无动作单位）=展示信息（悬停已出四段卡信息）
            var unit = (_view.SelfUnits ?? new List<BattleCardView>()).FirstOrDefault(c => c.X == x && c.Z == z && !c.IsDead);
            if (unit != null) { CloseRegion(); return; }

            // 地牌格（2026-11-03 Information 改版）：双方地牌格点击列出该格地牌（原=纯日志取证、
            // 对方地牌格无响应）；己方保留旧逐色日志。无地牌的空格照旧收面板。
            int landOwnerIdx = BoardLayout.OwnerOf(x, z);
            var landList = landOwnerIdx == 0 ? _view.SelfLands : _view.OppLands;
            var land = (landList ?? new List<BattleCardView>()).FirstOrDefault(c => c.X == x && c.Z == z);
            if (land != null)
            {
                if (landOwnerIdx == 0) OnClickMyLand(land); // 旧取证日志保留
                OpenInformationLands(landOwnerIdx, x, z);
                return;
            }
            // 阵亡档案（2026-12-26 D7）：无活体、无地牌的空格，若该格有双方阵亡记录 → 开 Information 阵亡格详情
            // （全卡面复用 ACard 模板）。优先级：有活体优先活体（上面的 unit 分支 return）→ 有地牌优先地牌 →
            // 本分支；阵亡卡不占格，活体可站上原格，站上后本分支不触发（残骸同时让位）。
            if (HasDeathViewsAt(x, z))
            {
                OpenInformationDeaths(x, z);
                return;
            }
            CloseRegion();
        }
        /// <summary>特殊格点击：除外/发动区/卡组/额外区→Information 查阅窗；角色格→技能详情+操作组。
        /// 2026-10-17 点击门槛（用户定案）：除外须有卡才开列表面（无卡=点击无反馈，信息走悬停）；
        /// 卡组是隐藏区，只有存在被展示的卡（RevealRules 信息轴）才开——列表只列被展示的卡。
        /// 额外区（2026-10-22 衍生物模板区·原技能格位）：有模板卡才开（同除外门槛）。
        /// 墓地格分支已随 2026-12-25 定稿版墓地区移除整删（CellRole.Graveyard 枚举位已删，(6,1)/(0,5) 为缺口）。
        /// 卡组有诅咒/祝福标记卡时优先开标记预览条（2026-10-26——复用目标选中栏，OpenDeckPreview）。</summary>
        private void HandleZoneCellClick(CellRole role, int ownerIdx)
        {
            var owner = ownerIdx == 0 ? P1 : P2;
            if (owner == null) return;
            switch (role)
            {
                case CellRole.Exile:
                    if (ZoneCount(owner, Zone.Exile) > 0) OpenInformation(Zone.Exile, owner);
                    break;
                // CellRole.Activation 已随发动格拆除（2026-10-15）退役：Region 发动区入口迁至
                // 点击施放类型图标（cast-{rid} 路由——见 HandleFieldClick）
                case CellRole.Deck:
                    // 2026-11-03 定案：牌组统一进 Information（全卡背+被展示卡正面含状态）
                    //——旧标记卡预览条（诅咒/祝福列表）与被展示卡浏览随之退役
                    if (ZoneCount(owner, Zone.Deck) > 0) OpenInformation(Zone.Deck, owner);
                    break;
                // CellRole.Skill 已随技能格撤销（2026-10-16）退役：技能发动入口=角色格【发动】键
                //（HandleFieldClick btnKind 路由——OnClickHeroZone 链路），介绍=角色格悬停。
                // CellRole.Extra 已随额外区格整删（2026-10-29 P11）：额外区无盘面入口
                //（Zone.Extra 本体保留——衍生物模板区，P9b 域）；万能格 Any 已于 2026-12-23 D1 整删（缺口）。
                case CellRole.Character: OnClickCharacterCell(owner); break;
            }
        }
        /// <summary>点角色格格体（2026-10-16 三键改版定案）：格体=展示信息语义（与单位格同款——
        /// 悬停出角色+技能介绍），攻击/守卫/发动技能拆到格前三键；旧【发动技能/角色攻击】
        /// 操作弹窗退役（OpenActionPopup/AddActionButton 一并拆除）。</summary>
        private void OnClickCharacterCell(Player owner)
        {
            CloseRegion();
            Debug.Log(owner == P1
                ? "[角色格] 我方角色格——操作走格前三键（悬停可看角色与技能介绍）"
                : "[角色格] 查看对方角色（悬停出信息）");
        }
        /// <summary>格前【攻击】键入口（2026-10-15 三键改版；原「点单位格直达」链路原样沿用）：
        /// 主阶段直达 3D 箭头选目标（横置/攻 0 门禁在 OnClickMyUnit 内 toast）；
        /// 建筑等非生物单位无攻击宣言。教学期门禁照旧。</summary>
        private void ShowUnitActions(BattleCardView card, int x, int z)
        {
            if (IsTargetSelecting()) return; // 选择期点击=目标语义（两语义裁定）
            if (!GateMyMain()) return;       // 非我方主阶段（GateMyMain 自带 toast）
            // 教学期前置提示（引擎闸仍兜底——闸一直都在，这里把拒绝原因提前到点击时可见）
            var step = TutorialGuide.Active ? TutorialGuide.Current : null;
            if (step != null)
            {
                // attacker 空=宽松步（2026-10-17 教学两段式：任意己方生物可攻击——与引擎闸 GateAttack 同口径）。
                // 2026-12-14：行内实例 id 带 #N（衍生物如 C_7EC71003#4），配置写模板 id——必须同时认模板 id，
                // 否则 UI 预检会把合法衍生物误判成“暂不可操作”（引擎 TutorialGuide.MatchesCard 已认模板）。
                if (step.type == "attack" && !string.IsNullOrEmpty(step.attacker)
                    && step.attacker != card.CardId && step.attacker != DataOf(card)?.ID)
                {
                    _toast.Show($"引导要求用 {TutorialGuide.NameOf(step.attacker)} 攻击（{card.Name} 暂不可操作）");
                    return;
                }
                if (step.type == "guard") { _toast.Show(step.hint ?? "生物保留待守卫"); return; }
                if (step.type == "end") { _toast.Show(step.hint ?? "引导要求结束回合"); return; }
            }
            if (!IsCreatureCard(card)) { _toast.Show("该单位无法攻击"); return; }
            Debug.Log($"[BattleScreen] 攻击键点击：{card.Name}（{x},{z}）→ 攻击目标选择");
            OnClickMyUnit(card);
        }
    }
}
