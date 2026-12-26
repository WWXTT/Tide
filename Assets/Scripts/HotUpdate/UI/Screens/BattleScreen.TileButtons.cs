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
    /// BattleScreen·格面按钮对账与能力图标：单位格动作位/横置位的按钮重建、能力图标状态推送与点击分发。类总览见 BattleScreen.cs。
    /// </summary>
    public sealed partial class BattleScreen : UIScreen
    {
        // ---- 单位可用动作位图 + 头顶世界跟随 UI 动作按钮组（2026-10-26：格前/弹窗两代入口退役，位图单源喂按钮组；2026-12-14 UGUI 跟随+池化） ----

        private struct CellActions { public int X, Z; public bool Attack, Guard, Activate; }

        private readonly List<CellActions> _cellActions = new List<CellActions>();

        // 三键效果缓存（2026-10-18 性能）：UnitActivatedEffects/HeroHasActivatableSkill 每次跑完整效果
        // 定义转换（ConvertAll+LINQ），改事件级重算、帧间复用；SelfUnits 每次 RefreshField 重建，
        // 引用比对兜底 + RefreshField 尾置脏（StackEmpty 订阅兜住变形/临摹等改写效果的结算路径）
        private readonly Dictionary<BattleCardView, bool> _unitActivateFlags = new Dictionary<BattleCardView, bool>();

        private readonly Dictionary<BattleCardView, bool> _unitPendingFlags = new Dictionary<BattleCardView, bool>();

        private bool _activateFlagsDirty = true;

        private List<BattleCardView> _activateFlagsFor;

        private bool _heroActivateFlag;

        /// <summary>可用动作位图每帧对账（2026-10-26 头顶按钮改版：位图落 _cellActions 单源——
        /// 2026-11-23 改版：图标簇状态推送消费同一位图，点击弹出文字钮组退役；2026-12-14 按钮改 UGUI 跟随+池化）：编排四步——
        /// 抑制期（编舞选目标/放格选格/网络局/反问在身）清空位图+图标全部隐藏直接返回 →
        /// 三键效果缓存失配/脏时重算（EnsureActivateFlagCaches）→ 重建单位格位图
        ///（RebuildUnitCellActions）→ 追加角色格位图（AppendHeroCellAction）→ 推送头顶能力图标状态。
        /// 深判定（费用/横置代价/耐久/每回合一次）留引擎裁决，位图不预判，拒绝走点击 toast。
        /// 2026-12-13 超长方法拆分：位图点亮细规则随段移入辅助方法注释，行为不变。</summary>
        private void ReconcileTileButtons()
        {
            if (_view == null || !BattleBoardGrid.Ready
                || (_choreo != null && _choreo.IsTargeting)
                || (_cellPicker != null && _cellPicker.Active)
                || NetActive || IsTargetSelecting())
            {
                _cellActions.Clear();
                PushAbilityIconStates(); // 抑制期图标全部隐藏（位图清空=无可用项；点击面随隐藏关闭）
                return;
            }

            bool myMain = !_gameEnded && _view.MyTurn && _view.Phase == PhaseType.Main && !IsTargetSelecting();
            var units = _view.SelfUnits;
            EnsureActivateFlagCaches(units);
            RebuildUnitCellActions(units, myMain);
            AppendHeroCellAction(myMain);

            // 头顶能力图标状态推送（2026-11-23 改版：替文字钮组随行对账——位图单源喂常驻图标）
            PushAbilityIconStates();
        }
        /// <summary>三键效果缓存失配/脏时重算（机制口径见 _unitActivateFlags 字段注释）：单位=发动键
        /// 两源分记（2026-10-20 一步点击修订）——自身主动效果（发动即横置=每回合一发闸——点亮须未横置，
        /// 镜像攻击键，横置判定在对账现场取活值）**或待发主动奖励**（自由分支 tactivate=2 条件达成入队
        /// ——入队随引擎事件、发动无横置闸，点亮不吃横置）；角色=HeroHasActivatableSkill。
        /// 深判定（速度门）留引擎，亮了被拒走 toast。2026-12-13 超长方法拆分：原 ReconcileTileButtons
        /// 的「效果缓存重算」段。</summary>
        private void EnsureActivateFlagCaches(List<BattleCardView> units)
        {
            if (!ReferenceEquals(_activateFlagsFor, units) || _activateFlagsDirty)
            {
                _activateFlagsFor = units;
                _activateFlagsDirty = false;
                _unitActivateFlags.Clear();
                _unitPendingFlags.Clear();
                if (units != null)
                {
                    foreach (var c in units)
                    {
                        if (c == null || c.CoreCard == null) continue;
                        // 发动键点亮两源分记（2026-10-20 一步点击修订）：自身主动效果（发动即横置=
                        // 每回合一发闸——点亮须未横置，镜像攻击键，横置判定在对账现场取活值）**或
                        // 待发主动奖励**（自由分支 tactivate=2 条件达成入队——入队随引擎事件、发动
                        // 无横置闸，点亮不吃横置）。深判定（速度门）留引擎，亮了被拒走 toast
                        bool hasPending = PendingRewardsOf(c.CoreCard).Count > 0;
                        _unitActivateFlags[c] = UnitActivatedEffects(c).Count > 0;
                        _unitPendingFlags[c] = hasPending;
                    }
                }
                _heroActivateFlag = P1 != null && HeroHasActivatableSkill();
            }
        }
        /// <summary>清空位图并重建己方单位格条目：守卫窗口=守卫候选亮（窗口独占）；常态=己方单位格
        /// ——攻击=生物未横置攻&gt;0 且我方主阶段、发动=有主动效果且我方主阶段（横置/待发两源分记见
        /// EnsureActivateFlagCaches）、守卫=仅窗口内。2026-12-13 超长方法拆分：原 ReconcileTileButtons
        /// 的「单位格位图重建」段。</summary>
        private void RebuildUnitCellActions(List<BattleCardView> units, bool myMain)
        {
            _cellActions.Clear();
            if (units != null)
            {
                foreach (var c in units)
                {
                    if (c == null || c.IsDead || c.CoreCard == null || c.X < 0 || c.Z < 0) continue;
                    var e = new CellActions { X = c.X, Z = c.Z };
                    if (_decision != null && _decision.GuardWindowOpen)
                        e.Guard = _decision.GuardCandidates != null
                                  && _decision.GuardCandidates.Exists(o => o != null && ReferenceEquals(o.SourceCard, c.CoreCard));
                    else
                    {
                        e.Attack = myMain && IsCreatureCard(c) && c.AttackAbility && !c.IsExhausted
                                   && (c.Runtime == null || c.Runtime.Power > 0);
                        // 发动键：主动效果须未横置（引擎 ActivateEffect 横置闸的前置显示——一步点击
                        // 定案后发动即横置，亮死键=点两次案残留）；待发奖励不受横置影响
                        e.Activate = myMain && ((_unitActivateFlags.TryGetValue(c, out var hasDef) && hasDef && !c.IsExhausted)
                                                || (_unitPendingFlags.TryGetValue(c, out var hasPend) && hasPend));
                    }
                    _cellActions.Add(e);
                }
            }
        }
        /// <summary>追加角色格位图（2026-10-16）：攻击=有弹药且我方主阶段、发动=技能挂主动效果、
        /// 守卫=守卫窗口内且角色在候选（ReferenceEquals 匹配 SourcePlayer——引擎侧弹药门同源）。
        /// 2026-12-13 超长方法拆分：原 ReconcileTileButtons 的「角色格位图」段。</summary>
        private void AppendHeroCellAction(bool myMain)
        {
            // 角色格位图（2026-10-16）：Attack=弹药>0、Activate=技能挂主动效果、
            // Guard=守卫窗口内且角色在候选（ReferenceEquals 匹配 SourcePlayer——引擎侧弹药门同源）
            if (P1 != null)
            {
                var hc = BoardLayout.CharacterCell(0);
                var hero = new CellActions { X = hc.x, Z = hc.z };
                if (_decision != null && _decision.GuardWindowOpen)
                    hero.Guard = _decision.GuardCandidates != null
                                 && _decision.GuardCandidates.Exists(o => o != null && ReferenceEquals(o.SourcePlayer, P1));
                else
                {
                    hero.Attack = myMain && P1.GetPower() > 0;
                    hero.Activate = myMain && _heroActivateFlag;
                }
                _cellActions.Add(hero);
            }
        }

        /// <summary>头顶能力图标状态推送（2026-11-23 改版；2026-12-14 生物显示规则）：未横置生物仅
        /// 显示可用按钮（没有效果/当前不能发动=隐藏，横置=整簇隐藏）；非生物沿用旧「存在=能力在身」口径。
        /// 位图单源同旧钮组口径（主阶段/守卫窗/横置闸）。</summary>
        private void PushAbilityIconStates()
        {
            var units = _view != null ? _view.SelfUnits : null;
            if (units != null)
            {
                foreach (var c in units)
                {
                    if (c == null || c.CoreCard == null || c.IsDead || c.X < 0 || c.Z < 0) continue;
                    CellActionsOf(c.X, c.Z, out var a, out var g, out var act);
                    bool fxPresent = (_unitActivateFlags.TryGetValue(c, out var hasDef) && hasDef)
                                     || (_unitPendingFlags.TryGetValue(c, out var hasPend) && hasPend);
                    if (IsCreatureCard(c))
                    {
                        bool show = !c.IsExhausted;
                        _field.SetUnitIconStates(c.RuntimeId, show, a, show, act, show, g);
                    }
                    else
                    {
                        _field.SetUnitIconStates(c.RuntimeId,
                            c.AttackAbility, a, fxPresent, act, c.GuardAbility, g);
                    }
                }
            }
            if (P1 != null)
            {
                var hc = BoardLayout.CharacterCell(0);
                CellActionsOf(hc.x, hc.z, out var a, out var g, out var act);
                // 角色守卫图标：仅守卫窗口且角色在候选时出现（瞬态存在=点亮；其余时段无此图标）
                _field.SetHeroIconStates(true, a, _heroActivateFlag, act, g, g);
            }
        }

        /// <summary>位图格查询（无记录=全灭——守卫窗外/抑制期）。</summary>
        private void CellActionsOf(int x, int z, out bool attack, out bool guard, out bool activate)
        {
            attack = guard = activate = false;
            for (int i = 0; i < _cellActions.Count; i++)
                if (_cellActions[i].X == x && _cellActions[i].Z == z)
                {
                    attack = _cellActions[i].Attack;
                    guard = _cellActions[i].Guard;
                    activate = _cellActions[i].Activate;
                    return;
                }
        }

        /// <summary>头顶能力图标点击路由（2026-11-23 改版替文字钮组）：命中名 unit-act-{kind}-{rid|hero}
        /// → 位图复核（碰撞体只在可用态开=命中即可用，复核防一帧陈旧）→ OnUnitActionButton 既有处理器。
        /// 其余=false（调用方走原格点击路由；灰图标碰撞体关=射线穿透落到格面）。</summary>
        private bool TryUnitActionIcon(string hitName)
        {
            if (!BattleUnitAbilityIcons.TryParseHit(hitName, out var kind, out var rid, out var isHero)) return false;
            if (TutorialGuide.ActionPopupHold) return true; // 操作步弹窗未确认：吞掉图标点击，等【确定】后再操作
            if (NetActive) return false; // 网络局图标纯状态（碰撞体本就恒关——防御同旧钮组口径）
            if (isHero)
            {
                var hc = BoardLayout.CharacterCell(0);
                if (!CellBit(hc.x, hc.z, kind)) return false;
                OnUnitActionButton(kind, true, null, hc.x, hc.z);
                return true;
            }
            var unit = (_view.SelfUnits ?? new List<BattleCardView>())
                .FirstOrDefault(c => c != null && c.RuntimeId == rid && !c.IsDead);
            if (unit == null || unit.X < 0 || unit.Z < 0) return false;
            if (!CellBit(unit.X, unit.Z, kind)) return false;
            OnUnitActionButton(kind, false, unit, unit.X, unit.Z);
            return true;
        }

        /// <summary>位图位查询（图标点击复核）。</summary>
        private bool CellBit(int x, int z, BattleUnitAbilityIcons.Kind kind)
        {
            for (int i = 0; i < _cellActions.Count; i++)
                if (_cellActions[i].X == x && _cellActions[i].Z == z)
                    return kind == BattleUnitAbilityIcons.Kind.Attack ? _cellActions[i].Attack
                         : kind == BattleUnitAbilityIcons.Kind.Guard ? _cellActions[i].Guard
                         : _cellActions[i].Activate;
            return false;
        }

        /// <summary>图标动作分流（§10.2 口径随迁：处理器全沿用三键/弹窗/钮组时代的现有入口）：
        /// 攻击=单位 ShowUnitActions/角色 OnClickSelfHero；发动=单位主动效果/角色技能；
        /// 守卫=守卫窗口专属（PickGuarderAt=原点格选守卫者同口）。</summary>
        private void OnUnitActionButton(BattleUnitAbilityIcons.Kind kind, bool isHero, BattleCardView unit, int x, int z)
        {
            if (kind == BattleUnitAbilityIcons.Kind.Guard)
            {
                if (_decision != null && _decision.GuardWindowOpen) _decision.PickGuarderAt(x, z);
                else _toast.Show("守卫在对手攻击宣言后的守卫窗口内可用");
                return;
            }
            CloseRegion();
            if (isHero)
            {
                if (kind == BattleUnitAbilityIcons.Kind.Attack) OnClickSelfHero();
                else OnClickHeroZone();
                return;
            }
            if (unit == null) return; // 单位已离场（对账竞态）
            if (kind == BattleUnitAbilityIcons.Kind.Attack) ShowUnitActions(unit, x, z);
            else OnClickUnitEffectButton(unit).Forget();
        }
    }
}
