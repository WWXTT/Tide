using System.Collections.Generic;
using CardCore;
using GameBoard;
using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 六边形地格上的连接箭头（2026-12-14 用户定案）：BattleEnchant.prefab 删除后，连接箭头不再挂在
    /// 结界/生物模型上，统一用「正三角面片」预制体钉在所在地格上（生物与结界同一套）。箭头本身是 3D
    /// 面片、不是 UI，所以不走 UI 跟随；六向三角形由 BattleTileArrows.prefab 烘死（等边三角，
    /// 箭头尖沿世界 +Z 起点），按卡面 HexDirection 逐位映射 BoardDirection，对手归属取 Opposite。
    /// 组件挂在 BattleTileArrows.prefab 根，只做方向亮灭，不生成节点/不换图。
    /// </summary>
    public sealed class BattleTileArrowSet : MonoBehaviour
    {
        public const string PrefabAddress = "BattleTileArrows";
        public const string PrefabPath = "Assets/Art/Prefab/BattleTileArrows.prefab";

        private static GameObject _cache;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _cache = null; // Enter Play Mode Options 关域重载时防跨 Play 残留

        /// <summary>箭头预制体；null=缺失（缺失时无箭头，不回落怪兽模型）。</summary>
        public static GameObject LoadPrefab()
        {
            if (_cache != null) return _cache;
            _cache = HotUpdateAssets.Load<GameObject>(PrefabAddress, PrefabPath);
            if (_cache == null)
                Debug.LogWarning("[BattleTileArrowSet] BattleTileArrows.prefab 缺失（" + PrefabPath + "）——地格连接箭头不显示");
            return _cache;
        }

        private static readonly string[] ArrowNames = { "NE", "E", "SE", "SW", "W", "NW" };
        // CardCore.HexDirection 六单值（枚举位）——MapArrow 入参须单值（switch 语义，组合落 default）
        private static readonly HexDirection[] HexSingles =
        {
            HexDirection.Up, HexDirection.UpperRight, HexDirection.LowerRight,
            HexDirection.Down, HexDirection.LowerLeft, HexDirection.UpperLeft,
        };

        /// <summary>结界/生物连接箭头对账：卡面箭头位 → 棋盘绝对方向（对手侧 Opposite）后逐位亮灭。
        /// ownerIsOpponent=对手归属（绝对方向镜像，同 ScreenArrowBits 口径）。</summary>
        public void Apply(HexDirection dirs, bool ownerIsOpponent)
        {
            var lit = new HashSet<BoardDirection>();
            foreach (var single in HexSingles)
            {
                if ((dirs & single) == 0) continue;
                var board = BoardMath.MapArrow(single);
                if (ownerIsOpponent) board = BoardMath.Opposite(board);
                lit.Add(board);
            }
            foreach (var name in ArrowNames)
            {
                var child = transform.Find("arrow-" + name);
                if (child == null) continue;
                BoardDirection dir;
                if (!System.Enum.TryParse(name, out dir)) continue;
                child.gameObject.SetActive(lit.Contains(dir));
            }
        }
    }
}
