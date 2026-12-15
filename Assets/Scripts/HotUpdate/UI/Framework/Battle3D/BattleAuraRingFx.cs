using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 结界光环环（2026-12-14：从已删除的 BattleEnchant 三件套拆出独立件）：有链接光环的结界才挂，
    /// 环高/环径贴建筑包围盒（FitTo），绕 Y 缓转并上下浮动；不再包含圆锥/箭头/模型根职责。
    /// 预制体 BattleAuraRing.prefab 根挂本组件+环网格，只负责表现，不改规则。
    /// </summary>
    public sealed class BattleAuraRingFx : MonoBehaviour
    {
        public const string PrefabAddress = "BattleAuraRing";
        public const string PrefabPath = "Assets/Art/Prefab/BattleAuraRing.prefab";

        private static GameObject _cache;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _cache = null;

        /// <summary>光环环预制体；null=缺失（有光环的结界少一圈视觉，不影响功能）。</summary>
        public static GameObject LoadPrefab()
        {
            if (_cache != null) return _cache;
            _cache = HotUpdateAssets.Load<GameObject>(PrefabAddress, PrefabPath);
            if (_cache == null)
                Debug.LogWarning("[BattleAuraRingFx] BattleAuraRing.prefab 缺失（" + PrefabPath + "）——光环环不显示");
            return _cache;
        }

        private float _baseY;
        private bool _fitted;

        private void Awake()
        {
            _baseY = transform.localPosition.y;
        }

        /// <summary>贴合建筑包围盒（2026-12-14 从 BattleEnchantFx.FitTo 迁入）：环心=占地中心，
        /// 环高=建筑底部起 45%（下限 0.25），环径=占地对角+0.25 余量；只生效一次，须在 Awake 后调。</summary>
        public void FitTo(Bounds local)
        {
            if (_fitted || local.size == Vector3.zero) return;
            _fitted = true;
            _baseY = Mathf.Max(0.25f, local.min.y + local.size.y * 0.45f);
            var p = transform.localPosition;
            p.x = local.center.x;
            p.y = _baseY;
            p.z = local.center.z;
            transform.localPosition = p;
            float baseDiameter = 0f;
            var mf = GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var meshSize = Vector3.Scale(mf.sharedMesh.bounds.size, transform.lossyScale);
                baseDiameter = Mathf.Max(meshSize.x, meshSize.z);
            }
            if (baseDiameter <= 0.01f) return;
            float k = (Mathf.Max(local.size.x, local.size.z) * 1.4142f + 0.25f) / baseDiameter;
            var s = transform.localScale;
            s.x *= k;
            s.z *= k;
            transform.localScale = s;
        }

        private void Update()
        {
            float t = Time.time * (Mathf.PI * 2f / 2.6f); // 周期 2.6s
            var p = transform.localPosition;
            p.y = _baseY + 0.07f * Mathf.Sin(t);
            transform.localPosition = p;
            transform.Rotate(0f, 45f * Time.deltaTime, 0f, Space.Self);
        }
    }
}
