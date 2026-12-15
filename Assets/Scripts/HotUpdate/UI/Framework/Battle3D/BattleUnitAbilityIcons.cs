using System;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 单位头顶能力按钮簇（2026-11-23 用户定案；2026-12-14 改为 UGUI 世界跟随 + 对象池）：
    /// 攻/发动/守卫三按钮改由 BattleWorldUi 从烘焙 prefab WorldAbilityBar 取值，按单位/角色世界锚点
    /// 投影跟随，不再建 3D SpriteRenderer；仍然：
    /// · 未横置生物：仅显示当前可用按钮；没有效果/当前不能发动直接不显示（2026-12-14 取消灰态）、
    ///   横置=整簇隐藏；
    /// 点击走 UGUI Button，最终仍回调 BattleScreen.TryUnitActionIcon（hitName 仍 unit-act-{kind}-{id}），
    /// 与旧 3D 命中路由同一处理器。三状态推送口不变（BattleScreen / BattleFieldView）。
    /// </summary>
    public sealed class BattleUnitAbilityIcons
    {
        public enum Kind { Attack, Guard, Activate }

        /// <summary>点击路由名前缀（保留旧 3D 命中词形，BattleScreen.TryUnitActionIcon 同词表）。</summary>
        public const string NamePrefix = "unit-act-";

        /// <summary>点击路由名解析：unit-act-{kind}-{rid}（rid=数字 runtimeId 或 "hero" 哨兵）。</summary>
        public static bool TryParseHit(string hitName, out Kind kind, out uint runtimeId, out bool isHero)
        {
            kind = Kind.Attack;
            runtimeId = 0;
            isHero = false;
            if (string.IsNullOrEmpty(hitName) || !hitName.StartsWith(NamePrefix, StringComparison.Ordinal))
                return false;
            var parts = hitName.Substring(NamePrefix.Length).Split('-');
            if (parts.Length != 2) return false;
            switch (parts[0])
            {
                case "attack": kind = Kind.Attack; break;
                case "guard": kind = Kind.Guard; break;
                case "activate": kind = Kind.Activate; break;
                default: return false;
            }
            if (parts[1] == "hero") { isHero = true; return true; }
            return uint.TryParse(parts[1], out runtimeId);
        }

        private static string KindName(Kind kind)
        {
            switch (kind)
            {
                case Kind.Attack: return "attack";
                case Kind.Guard: return "guard";
                default: return "activate";
            }
        }

        private BattleWorldAbilityBar _bar;
        private bool _clickable;
        private bool _visible = true;
        private bool _aPresent, _aLit, _fPresent, _fLit, _dPresent, _dLit;

        /// <summary>是否已建（UI 层/预制体缺失降级=恒 false，调用方零成本直返）。</summary>
        public bool Built => _bar != null;

        /// <summary>建簇（惰性——首次状态推送或视图对账时调）：parent=单位 wrapper，localY=头顶锚高；
        /// idTag=命中名尾段（单位=runtimeId 数字串 / 角色="hero" 哨兵）；clickable=false=纯状态显示
        ///（非交互单位的按钮射线关闭；2026-12-14 起对手生物不建簇，仅保留此通用能力）。</summary>
        public void Ensure(Transform parent, float localY, string idTag, bool clickable)
        {
            if (_bar != null || parent == null) return;
            _clickable = clickable;
            _bar = BattleWorldUi.AcquireAbilityBar(
                () => parent != null ? (Vector3?)(parent.position + Vector3.up * localY) : null,
                clickable,
                kind => BattleWorldUi.RaiseUnitActionHit(NamePrefix + KindName(kind) + "-" + idTag));
            ApplyAll();
        }

        /// <summary>世界位建簇（角色柱用——柱体带非均匀缩放不宜做父，外挂 Map 总根钉世界位）。</summary>
        public void EnsureWorld(Vector3 worldPos, string idTag, bool clickable)
            => EnsureWorld(() => worldPos, idTag, clickable);

        /// <summary>世界锚供应器建簇（2026-12-14 角色隐藏/复活随锚点 null 自动收按钮）。</summary>
        public void EnsureWorld(Func<Vector3?> anchor, string idTag, bool clickable)
        {
            if (_bar != null) return;
            _clickable = clickable;
            _bar = BattleWorldUi.AcquireAbilityBar(anchor, clickable,
                kind => BattleWorldUi.RaiseUnitActionHit(NamePrefix + KindName(kind) + "-" + idTag));
            ApplyAll();
        }

        private void ApplyAll()
        {
            if (_bar == null) return;
            _bar.SetVisible(_visible);
            _bar.SetClickable(_clickable);
            _bar.SetStates(_aPresent, _aLit, _fPresent, _fLit, _dPresent, _dLit);
        }

        /// <summary>碰撞体总闸（clickable=false=非交互纯状态；按钮点击面关闭）。</summary>
        public void SetColliderClickable(bool clickable)
        {
            _clickable = clickable;
            _bar?.SetClickable(clickable);
        }

        /// <summary>状态推送（存在/可用六位——调用方每帧或对账喂）。</summary>
        public void SetStates(bool aPresent, bool aLit, bool fPresent, bool fLit, bool dPresent, bool dLit)
        {
            _aPresent = aPresent; _aLit = aLit;
            _fPresent = fPresent; _fLit = fLit;
            _dPresent = dPresent; _dLit = dLit;
            _bar?.SetStates(aPresent, aLit, fPresent, fLit, dPresent, dLit);
        }

        /// <summary>死亡随读数灭（SetStatsVisible 同拍）；复活由下一次状态推送复原。</summary>
        public void SetVisible(bool on)
        {
            _visible = on;
            _bar?.SetVisible(on);
        }

        /// <summary>归还 UI 对象池（字段 Dispose/Retire 口；对象由 BattleWorldUi 池持有）。</summary>
        public void Destroy()
        {
            if (_bar != null)
            {
                BattleWorldUi.ReleaseAbilityBar(_bar);
                _bar = null;
            }
        }
    }
}
