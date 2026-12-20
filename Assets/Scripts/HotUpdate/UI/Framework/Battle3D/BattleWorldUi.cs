using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SynergyUI
{
    /// <summary>世界跟随读数图标类型（2026-12-14）：复用 ACard 的 StatPlate 三态底图。</summary>
    public enum BattleStatKind
    {
        Attack,
        Life,
        Barrier,
    }

    /// <summary>对象池里的世界跟随读数（角色生命=文本标签；生物攻血/结界耐久=ACard 风格图标徽章，
    /// 2026-12-14）。界面件来自烘焙 prefab WorldStatLabel / WorldStatBadge，代码只取件/改文字/换
    /// 徽章底图/投影；不运行时拼 UI 节点。</summary>
    public sealed class BattleWorldStatLabel
    {
        internal RectTransform Rect;
        internal TMP_Text Text;
        internal GameObject Root;
        internal Image Plate;           // 徽章底图（生物攻血/结界耐久；角色文本标签=null）
        internal bool IsBadge;
        internal Func<Vector3?> Anchor;
        internal Vector2 Offset;
        internal bool RequestedVisible = true;

        /// <summary>兼容旧 TMP 调用口（TutorialTargetResolver 等）；UI 标签自身不参与 3D 遮罩取景。</summary>
        public TMP_Text TextComponent => Text;

        public void SetText(string value)
        {
            if (Text != null) Text.text = value ?? "";
        }

        public void SetVisible(bool visible)
        {
            RequestedVisible = visible;
            if (!visible && Root != null) Root.SetActive(false);
        }
    }

    /// <summary>对象池里的世界跟随三功能按钮（攻击/发动效果/守卫，2026-12-14）：UGUI 按钮、
    /// 固定在单位/角色头顶投影位；2026-12-14 定案：不再灰显，未横置但不可用直接不显示。
    /// 剩余可见按钮由 prefab 的 HorizontalLayoutGroup 居中排布。prefab 携带图片与按钮节点。</summary>
    public sealed class BattleWorldAbilityBar
    {
        internal RectTransform Rect;
        internal GameObject Root;
        internal readonly GameObject[] Slots = new GameObject[3];
        internal readonly Image[] Icons = new Image[3];
        internal readonly Button[] Buttons = new Button[3];
        internal readonly bool[] Present = new bool[3];
        internal readonly bool[] Lit = new bool[3];
        internal Func<Vector3?> Anchor;
        internal Vector2 Offset;
        internal Action<BattleUnitAbilityIcons.Kind> OnClick;
        internal bool Clickable;
        internal bool RequestedVisible = true;

        internal void Dispatch(BattleUnitAbilityIcons.Kind kind) => OnClick?.Invoke(kind);

        public void SetVisible(bool visible)
        {
            RequestedVisible = visible;
            if (!visible && Root != null) Root.SetActive(false);
        }

        public void SetClickable(bool clickable)
        {
            Clickable = clickable;
            ApplyLitToRaycast();
        }

        public void SetStates(bool aPresent, bool aLit, bool fPresent, bool fLit, bool dPresent, bool dLit)
        {
            ApplySlot(0, aPresent, aLit);
            ApplySlot(1, fPresent, fLit);
            ApplySlot(2, dPresent, dLit);
            ApplyLitToRaycast();
        }

        private void ApplySlot(int i, bool present, bool lit)
        {
            Present[i] = present;
            Lit[i] = lit;
            var slot = Slots[i];
            if (slot == null) return;
            bool show = present && lit; // 2026-12-14：不可用直接隐藏（取消灰色态）
            if (slot.activeSelf != show) slot.SetActive(show);
            if (!show) return;
            var icon = Icons[i];
            if (icon != null) icon.color = Color.white;
        }

        private void ApplyLitToRaycast()
        {
            // 不可用/隐藏按钮关闭射线：点击穿透到战场原路由（3D 格选/目标选择不受 UI 挡）。
            for (int i = 0; i < 3; i++)
            {
                bool on = Clickable && Present[i] && Lit[i];
                var icon = Icons[i];
                var btn = Buttons[i];
                if (icon != null) icon.raycastTarget = on;
                if (btn != null && btn.interactable != on) btn.interactable = on;
            }
        }
    }

    /// <summary>
    /// 战场世界跟随 UI（2026-12-14）：把原先平铺/头顶的 3D 显示（角色 HP、生物攻血、结界耐久、
    /// 攻/发动/守卫三按钮）改成 BattleUI 内的 uGUI 跟随层。所有标签与按钮走对象池：
    /// 单位/角色离场归还，复用不 Destroy/Instantiate；每帧把世界锚点投到对应层局部坐标。
    /// 2026-12-15 分层：属性读数在 world-ui-layer，功能按钮在独立的 world-action-layer
    ///（BattleUI 根下紧跟 world-ui-layer 的兄弟层，烘焙保证绘制在属性值上方；缺层回落旧层兼容）。
    /// 世界锚点由 BattleFieldView 提供（单位 wrapper / 角色柱 / 头顶高度），界面件只读。
    /// 2026-12-14 追加：生物攻血/结界耐久改用 WorldStatBadge（StatPlate_* 底图 + 数字），
    /// 角色生命仍用 WorldStatLabel（长文本）。两类共用 _statActive 投影队列、各回各的池。
    /// 2026-12-14：WorldStatBadge 外框由 56 缩到 28（数字字号不变），避免攻/血/耐久徽章相互重叠。
    /// </summary>
    public static class BattleWorldUi
    {
        private static RectTransform _layer;
        private static RectTransform _actionLayer; // 功能按钮专用层（world-action-layer；缺层回落 _layer）
        private static GameObject _labelPrefab, _badgePrefab, _barPrefab;
        private static Sprite _plateAttack, _plateLife, _plateBarrier;

        private static readonly Stack<BattleWorldStatLabel> _statPool = new Stack<BattleWorldStatLabel>();
        private static readonly Stack<BattleWorldStatLabel> _badgePool = new Stack<BattleWorldStatLabel>();
        private static readonly List<BattleWorldStatLabel> _statActive = new List<BattleWorldStatLabel>();
        private static readonly Stack<BattleWorldAbilityBar> _barPool = new Stack<BattleWorldAbilityBar>();
        private static readonly List<BattleWorldAbilityBar> _barActive = new List<BattleWorldAbilityBar>();

        /// <summary>UGUI 按钮命中回调（BattleScreen 挂 TryUnitActionIcon；空=无路由）。</summary>
        public static Action<string> OnUnitActionHit;

        public static void Install(Transform root)
        {
            Uninstall();
            if (root == null) return;
            _layer = root.Find("world-ui-layer") as RectTransform;
            if (_layer == null) _layer = UiKit.FindDeep(root as RectTransform, "world-ui-layer");
            if (_layer == null)
            {
                Debug.LogWarning("[BattleWorldUi] BattleUI 缺 world-ui-layer（烘焙层）——世界跟随 UI 停用");
                return;
            }
            _actionLayer = root.Find("world-action-layer") as RectTransform;
            if (_actionLayer == null) _actionLayer = UiKit.FindDeep(root as RectTransform, "world-action-layer");
            if (_actionLayer == null)
            {
                _actionLayer = _layer; // 旧 prefab 兼容：按钮与属性同层（不保证按钮在上）
                Debug.LogWarning("[BattleWorldUi] BattleUI 缺 world-action-layer（烘焙层）——功能按钮回退到 world-ui-layer");
            }
            _labelPrefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>("WorldStatLabel", UiKit.PrefabPath("WorldStatLabel"));
            _badgePrefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>("WorldStatBadge", UiKit.PrefabPath("WorldStatBadge"));
            _barPrefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>("WorldAbilityBar", UiKit.PrefabPath("WorldAbilityBar"));
            _plateAttack = Tide.HotUpdate.HotUpdateAssets.Load<Sprite>("StatPlate_atk", "Assets/Art/UI/StatPlate_atk.png", false);
            _plateLife = Tide.HotUpdate.HotUpdateAssets.Load<Sprite>("StatPlate_life", "Assets/Art/UI/StatPlate_life.png", false);
            _plateBarrier = Tide.HotUpdate.HotUpdateAssets.Load<Sprite>("StatPlate_barrier", "Assets/Art/UI/StatPlate_barrier.png", false);
            if (_labelPrefab == null || _badgePrefab == null || _barPrefab == null
                || _plateAttack == null || _plateLife == null || _plateBarrier == null)
                Debug.LogWarning("[BattleWorldUi] WorldStatLabel/WorldStatBadge/WorldAbilityBar 或 StatPlate 资源缺失——对应跟随 UI 降级");
        }

        public static void Uninstall()
        {
            foreach (var s in _statActive) if (s?.Root != null) Destroy(s.Root);
            foreach (var s in _statPool) if (s?.Root != null) Destroy(s.Root);
            foreach (var s in _badgePool) if (s?.Root != null) Destroy(s.Root);
            foreach (var b in _barActive) if (b?.Root != null) Destroy(b.Root);
            foreach (var b in _barPool) if (b?.Root != null) Destroy(b.Root);
            _statActive.Clear(); _statPool.Clear(); _badgePool.Clear();
            _barActive.Clear(); _barPool.Clear();
            _layer = null; _actionLayer = null;
            _labelPrefab = null; _badgePrefab = null; _barPrefab = null;
            _plateAttack = null; _plateLife = null; _plateBarrier = null;
        }

        public static void Tick()
        {
            if (_layer == null) return;
            var cam = BattleStageDirector.WorldCam;
            if (cam == null) return;
            for (int i = 0; i < _statActive.Count; i++)
            {
                var s = _statActive[i];
                if (s == null || s.Root == null) continue;
                Vector3? world = s.RequestedVisible && s.Anchor != null ? s.Anchor() : null;
                if (!world.HasValue || !WorldToLayer(_layer, cam, world.Value, out var local))
                {
                    if (s.Root.activeSelf) s.Root.SetActive(false);
                    continue;
                }
                if (!s.Root.activeSelf) s.Root.SetActive(true);
                s.Rect.anchoredPosition = local + s.Offset;
            }
            for (int i = 0; i < _barActive.Count; i++)
            {
                var b = _barActive[i];
                if (b == null || b.Root == null) continue;
                Vector3? world = b.RequestedVisible && b.Anchor != null ? b.Anchor() : null;
                if (!world.HasValue || !WorldToLayer(_actionLayer ?? _layer, cam, world.Value, out var local))
                {
                    if (b.Root.activeSelf) b.Root.SetActive(false);
                    continue;
                }
                if (!b.Root.activeSelf) b.Root.SetActive(true);
                b.Rect.anchoredPosition = local + b.Offset;
            }
        }

        private static bool WorldToLayer(RectTransform targetLayer, Camera cam, Vector3 world, out Vector2 local)
        {
            local = default;
            if (targetLayer == null) return false;
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f || sp.x < 0f || sp.x > Screen.width || sp.y < 0f || sp.y > Screen.height) return false;
            var canvas = targetLayer.GetComponentInParent<Canvas>();
            var uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            return RectTransformUtility.ScreenPointToLocalPointInRectangle(targetLayer, (Vector2)sp, uiCam, out local);
        }

        /// <summary>角色生命等长文本标签（WorldStatLabel 池；文本型，无徽章底图）。</summary>
        public static BattleWorldStatLabel AcquireStat(Func<Vector3?> anchor, Vector2 offset = default)
        {
            if (_layer == null || _labelPrefab == null) return null;
            BattleWorldStatLabel s;
            if (_statPool.Count > 0)
            {
                s = _statPool.Pop();
                s.Anchor = anchor;
                s.Offset = offset;
                s.RequestedVisible = true;
                s.IsBadge = false;
                s.Plate = null;
                s.Root.SetActive(false);
                _statActive.Add(s);
                return s;
            }
            var go = UnityEngine.Object.Instantiate(_labelPrefab, _layer, false);
            s = new BattleWorldStatLabel
            {
                Root = go,
                Rect = go.transform as RectTransform,
                Text = go.GetComponentInChildren<TMP_Text>(true),
                Anchor = anchor,
                Offset = offset,
                IsBadge = false,
            };
            if (s.Rect != null) s.Rect.anchoredPosition = Vector2.zero;
            go.SetActive(false);
            _statActive.Add(s);
            return s;
        }

        /// <summary>生物攻血/结界耐久徽章（WorldStatBadge 池；ACard 的 StatPlate_* 底图 + 数字）。
        /// 徽章 prefab 缺失时降级到文本标签，保证数字仍显示（图标缺失只丢视觉）。</summary>
        public static BattleWorldStatLabel AcquireBadge(BattleStatKind kind, Func<Vector3?> anchor, Vector2 offset = default)
        {
            if (_layer == null) return null;
            if (_badgePrefab == null) return AcquireStat(anchor, offset);
            BattleWorldStatLabel s;
            if (_badgePool.Count > 0)
            {
                s = _badgePool.Pop();
                s.Anchor = anchor;
                s.Offset = offset;
                s.RequestedVisible = true;
                s.IsBadge = true;
                var reusedPlate = PlateOf(kind);
                if (s.Plate != null && reusedPlate != null) s.Plate.sprite = reusedPlate;
                s.Root.SetActive(false);
                _statActive.Add(s);
                return s;
            }
            var go = UnityEngine.Object.Instantiate(_badgePrefab, _layer, false);
            s = new BattleWorldStatLabel
            {
                Root = go,
                Rect = go.transform as RectTransform,
                Text = go.GetComponentInChildren<TMP_Text>(true),
                Plate = go.GetComponent<Image>(),
                Anchor = anchor,
                Offset = offset,
                IsBadge = true,
            };
            if (s.Plate != null)
            {
                var plate = PlateOf(kind);
                if (plate != null) s.Plate.sprite = plate;
            }
            if (s.Rect != null) s.Rect.anchoredPosition = Vector2.zero;
            go.SetActive(false);
            _statActive.Add(s);
            return s;
        }

        private static Sprite PlateOf(BattleStatKind kind)
        {
            switch (kind)
            {
                case BattleStatKind.Life: return _plateLife;
                case BattleStatKind.Barrier: return _plateBarrier;
                default: return _plateAttack;
            }
        }

        public static void ReleaseStat(BattleWorldStatLabel s)
        {
            if (s == null || _layer == null) return;
            _statActive.Remove(s);
            if (s.Root != null) s.Root.SetActive(false);
            s.Anchor = null;
            if (s.IsBadge) _badgePool.Push(s);
            else _statPool.Push(s);
        }

        public static BattleWorldAbilityBar AcquireAbilityBar(Func<Vector3?> anchor, bool clickable,
            Action<BattleUnitAbilityIcons.Kind> onClick)
        {
            var barLayer = _actionLayer ?? _layer;
            if (barLayer == null || _barPrefab == null) return null;
            BattleWorldAbilityBar b;
            if (_barPool.Count > 0)
            {
                b = _barPool.Pop();
                b.Anchor = anchor;
                b.Offset = default;
                b.Clickable = clickable;
                b.OnClick = onClick;
                b.RequestedVisible = true;
                b.Root.SetActive(false);
                b.SetStates(false, false, false, false, false, false);
                _barActive.Add(b);
                return b;
            }
            var go = UnityEngine.Object.Instantiate(_barPrefab, barLayer, false);
            b = new BattleWorldAbilityBar
            {
                Root = go,
                Rect = go.transform as RectTransform,
                Anchor = anchor,
                Offset = default,
                Clickable = clickable,
                OnClick = onClick,
            };
            var names = new[] { "attack", "activate", "guard" };
            for (int i = 0; i < 3; i++)
            {
                var t = b.Rect != null ? b.Rect.Find(names[i]) : null;
                b.Slots[i] = t != null ? t.gameObject : null;
                b.Icons[i] = t != null ? t.GetComponent<Image>() : null;
                b.Buttons[i] = t != null ? t.GetComponent<Button>() : null;
                if (b.Buttons[i] != null)
                {
                    // 2026-12-14 修复：Kind 枚举序为 Attack/Guard/Activate，而 prefab 槽序为
                    // attack/activate/guard——不能按 i 强转枚举（否则 guard 按钮会派发 Activate，
                    // 守卫窗点“守卫”被 CellBit 拒绝，自动守卫确认永远进不去）。按槽名显式映射。
                    var kind = names[i] == "attack" ? BattleUnitAbilityIcons.Kind.Attack
                        : names[i] == "activate" ? BattleUnitAbilityIcons.Kind.Activate
                        : BattleUnitAbilityIcons.Kind.Guard;
                    b.Buttons[i].onClick.AddListener(() => b.Dispatch(kind));
                }
            }
            b.SetStates(false, false, false, false, false, false);
            go.SetActive(false);
            _barActive.Add(b);
            return b;
        }

        public static void ReleaseAbilityBar(BattleWorldAbilityBar b)
        {
            if (b == null || _layer == null) return;
            _barActive.Remove(b);
            if (b.Root != null) b.Root.SetActive(false);
            b.Anchor = null;
            b.OnClick = null;
            _barPool.Push(b);
        }

        public static void RaiseUnitActionHit(string hit)
        {
            if (!string.IsNullOrEmpty(hit)) OnUnitActionHit?.Invoke(hit);
        }

        private static void Destroy(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(go);
            else UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
