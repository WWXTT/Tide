using System;
using System.Collections.Generic;
using System.Linq;
using CardCore;
using Cysharp.Threading.Tasks;
using GameBoard;
using MonsterRig;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 战斗编舞器·战斗注视（头跟随）与通用工具：注视点解析/下发/清 pin，实体取名、格位查询。
    /// 类总览见 CombatChoreographer.cs。
    /// </summary>
    public sealed partial class CombatChoreographer : IDisposable
    {
        // ======================================== 战斗注视（2026-10-15 头跟随） ========================================

        /// <summary>战斗注视点：asAttacker=看当前攻击对象（守卫拦截后 _targetId 已是拦截者——
        /// 供应器动态解析即自动转看拦截者）；否则=看攻击者。角色目标/攻击者=立柱位；
        /// 单位已离场返回 null（回落待机注视）。捕获清零后（id=0）恒 null，闭包持有安全。</summary>
        private Vector3? CombatGazeOf(bool asAttacker)
        {
            uint id = asAttacker ? _targetId : _attackerId;
            bool hero = asAttacker ? _heroTarget : _heroAttacker;
            if (hero)
            {
                int attOwner = _attackingIsSelf ? 0 : 1;
                return HeroPosOf(asAttacker ? 1 - attOwner : attOwner);
            }
            return _field.TryGetUnitLookPoint(id, out var p) ? p : (Vector3?)null;
        }

        private void SetGaze(uint id, Func<Vector3?> resolver)
        {
            _field.SetCombatGaze(id, resolver);
            if (id != 0 && !_gazePinned.Contains(id)) _gazePinned.Add(id);
        }

        private void ClearGazePins()
        {
            for (int i = 0; i < _gazePinned.Count; i++) _field.ClearCombatGaze(_gazePinned[i]);
            _gazePinned.Clear();
        }

        // ======================================== 工具 ========================================

        private static uint IdOf(Entity e) => e is Card c ? c.RuntimeId : 0u;

        private static string NameOf(Entity e) => e is Card c ? c.ToString() : "角色";

        private (int x, int z)? CellOf(uint id)
        {
            var d = _view?.Invoke();
            if (d == null || id == 0) return null;
            foreach (var c in d.SelfUnits) if (c.RuntimeId == id) return (c.X, c.Z);
            foreach (var c in d.OppUnits) if (c.RuntimeId == id) return (c.X, c.Z);
            return null;
        }
    }
}
