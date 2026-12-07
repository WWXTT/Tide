using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// Live2D 立绘点击入口（2026-12-08）：模型根节点的 3D 碰撞体作为对话开关。
    ///
    /// 为什么不用 OnMouseDown：本项目相机是 Untagged（<c>Camera.main</c> 为空，见
    /// <c>CubismCharacterDriver</c> 文件头），OnMouseDown 的相机解析不可靠；这里自己从
    /// 「能渲染模型所在层的相机」发 <see cref="Physics.Raycast"/>，只认本节点上的 Collider。
    ///
    /// UI 让位规则：射线只打 3D Collider，全屏背景图挡不住；但指针落在 Button/Slider/Toggle
    /// 等 <see cref="Selectable"/> 上时不触发（防点菜单按钮时同时把对话打开）。真正的开/关
    /// 由 <see cref="Live2DTalkBridge"/> 当前的 handler 决定——主菜单离屏会清掉 handler。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Live2DTalkTrigger : MonoBehaviour
    {
        private readonly List<RaycastResult> _uiHits = new List<RaycastResult>(8);

        private void Update()
        {
            if (!Live2DTalkBridge.HasClickHandler) return; // 主菜单不在（如战斗中）：不做射线
            if (!TryPointerDown(out var screenPos)) return;

            var cam = ResolveCamera();
            if (cam == null) return;

            var ray = cam.ScreenPointToRay(screenPos);
            // Collide：碰撞体是普通 Collider 还是 IsTrigger 都能点中（当前是 BoxCollider，非 Trigger）
            if (!Physics.Raycast(ray, out var hit, 1000f, ~0, QueryTriggerInteraction.Collide)) return;
            if (hit.collider == null || hit.collider.gameObject != gameObject) return;
            if (IsOverInteractiveUi(screenPos)) return;

            Live2DTalkBridge.RaiseClick();
        }

        /// <summary>鼠标左键按下或第一根手指按下（一次点击只取一个事件源，避免触屏双触发）。</summary>
        private static bool TryPointerDown(out Vector2 screenPos)
        {
            if (Input.touchCount > 0)
            {
                var touch = Input.GetTouch(0);
                if (touch.phase == TouchPhase.Began)
                {
                    screenPos = touch.position;
                    return true;
                }
                screenPos = default;
                return false;
            }

            if (Input.GetMouseButtonDown(0))
            {
                screenPos = Input.mousePosition;
                return true;
            }

            screenPos = default;
            return false;
        }

        /// <summary>找能渲染本模型所在层的相机（Untagged 相机不走 Camera.main；取深度最高的）。</summary>
        private Camera ResolveCamera()
        {
            int layerMask = 1 << gameObject.layer;
            Camera best = null;
            var cameras = Camera.allCameras;
            for (int i = 0; i < cameras.Length; i++)
            {
                var cam = cameras[i];
                if (cam == null || !cam.isActiveAndEnabled || cam.targetTexture != null) continue;
                if ((cam.cullingMask & layerMask) == 0) continue;
                if (best == null || cam.depth > best.depth) best = cam;
            }
            return best;
        }

        /// <summary>指针是否落在可交互 UI 上（Button/Slider/Toggle/InputField 等 Selectable）。
        /// 只让位给可交互控件，不让全屏背景图挡住点击。</summary>
        private bool IsOverInteractiveUi(Vector2 screenPos)
        {
            var es = EventSystem.current;
            if (es == null) return false;

            var data = new PointerEventData(es) { position = screenPos };
            _uiHits.Clear();
            es.RaycastAll(data, _uiHits);
            foreach (var hit in _uiHits)
            {
                if (hit.gameObject != null && hit.gameObject.GetComponentInParent<Selectable>() != null)
                    return true;
            }
            return false;
        }
    }
}
