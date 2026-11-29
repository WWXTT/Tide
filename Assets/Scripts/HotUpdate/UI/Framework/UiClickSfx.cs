using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SfxId = Tide.HotUpdate.SfxId;

namespace SynergyUI
{
    /// <summary>
    /// UI 按钮点击音（2026-11-29 用户定案：**全部** UI 按钮点击都走点击音——通用 sfx_ui_click，
    /// 返回/取消族 sfx_ui_cancel，确定族与主界面选项 sfx_ui_confirm）。
    ///
    /// 实现要点：本组件挂在按钮同节点，用 <see cref="IPointerClickHandler"/>/<see cref="ISubmitHandler"/>
    /// **独立收点击**——不走 Button.onClick 监听，因此行池复用/重绑时的
    /// <c>onClick.RemoveAllListeners()</c> 不会把点击音一并清掉（旧 BindButton 直接挂 onClick 的缺陷）。
    ///
    /// 分型优先级：显式 Override（BindButton 解析后传入）＞ 按钮名分型（<see cref="UIScreen.ButtonSfxOrNull"/>）
    /// ＞ 屏默认（<see cref="UIScreen.DefaultButtonSfx"/>，主界面=确认音）＞ 通用点击。
    ///
    /// 挂载面（三路幂等补挂，保证「全部」）：
    /// ① 工厂：UiKit.Button / MiniButton / BindableButton；UIScreen.BindButton 解析后显式传入；
    /// ② 屏根：UIScreen.Mount 在 Build 后对 Root 下全部 Button 补挂（烘焙按钮全量覆盖，带屏默认音）；
    /// ③ 运行时扫补：<see cref="UiClickSfxAutoAttach"/>（UIManager 建在 Canvas 根）按
    ///    Selectable 登记表补挂运行时实例化的行/卡按钮。
    /// 音效池自带同类 0.1s 节流（AudioService），同帧多按钮不会叠爆。
    /// </summary>
    public sealed class UiClickSfx : MonoBehaviour, IPointerClickHandler, ISubmitHandler
    {
        private bool _hasOverride;
        private SfxId _overrideSfx;
        private SfxId _screenDefault = SfxId.UiClick;

        /// <summary>显式分型（BindButton 已解析的最终音——盖过名字/屏默认）。</summary>
        public void SetOverride(SfxId sfx)
        {
            _hasOverride = true;
            _overrideSfx = sfx;
        }

        /// <summary>屏默认音（主界面=UiConfirm；其余屏=UiClick）。名字分型优先于屏默认。</summary>
        public void SetScreenDefault(SfxId sfx) => _screenDefault = sfx;

        /// <summary>实际发声分型（测试/断言口）：显式 → 名字 → 屏默认。</summary>
        public SfxId ResolveSfx()
        {
            if (_hasOverride) return _overrideSfx;
            var byName = UIScreen.ButtonSfxOrNull(gameObject.name);
            return byName ?? _screenDefault;
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;
            Play();
        }

        // 键盘/手柄 submits（Button 自身的 ISubmitHandler 照常触发 onClick；本组件只负责音）
        public void OnSubmit(BaseEventData eventData) => Play();

        private void Play()
        {
            var selectable = GetComponent<Selectable>();
            if (selectable != null && !selectable.IsInteractable()) return;
            Tide.HotUpdate.AudioService.PlaySfx(ResolveSfx());
        }

        /// <summary>幂等挂载（工厂/屏根补挂/运行时扫补共用）：已挂则只更新分型，不重复加组件。</summary>
        public static UiClickSfx Attach(Button button, SfxId? explicitSfx = null, SfxId? screenDefault = null)
        {
            if (button == null) return null;
            var sfx = button.GetComponent<UiClickSfx>();
            if (sfx == null) sfx = button.gameObject.AddComponent<UiClickSfx>();
            if (explicitSfx.HasValue) sfx.SetOverride(explicitSfx.Value);
            else if (screenDefault.HasValue) sfx.SetScreenDefault(screenDefault.Value);
            return sfx;
        }

        /// <summary>屏根全量补挂（Build 后调用；含未激活节点——列表行模板/隐藏面板的按钮先挂好，
        /// 激活即有声）。返回本次扫到的按钮数（探针/断言口）。</summary>
        public static int AttachAll(Component root, SfxId? screenDefault = null)
        {
            if (root == null) return 0;
            var buttons = root.GetComponentsInChildren<Button>(true);
            foreach (var b in buttons) Attach(b, null, screenDefault);
            return buttons.Length;
        }
    }

    /// <summary>
    /// 运行时按钮扫补（2026-11-29：保证「全部」按钮——屏根 Build 后才实例化的列表行/卡面按钮
    /// 也要有点击音）。挂在 Canvas 根（UIManager 构造时创建），按 0.25s 节流遍历
    /// Selectable 登记表（AllSelectablesNoAlloc 零分配），给缺 <see cref="UiClickSfx"/> 的
    /// Button 补挂（按名分型；屏幕默认音由屏根补挂负责）。
    /// </summary>
    public sealed class UiClickSfxAutoAttach : MonoBehaviour
    {
        private const float ScanIntervalSec = 0.25f;
        private Selectable[] _buffer = new Selectable[32];
        private float _nextScanAt;

        private void Update()
        {
            if (Time.unscaledTime < _nextScanAt) return;
            _nextScanAt = Time.unscaledTime + ScanIntervalSec;

            int registered = Selectable.allSelectableCount;
            if (_buffer.Length < registered) _buffer = new Selectable[Mathf.Max(registered, 32)];
            int n = Selectable.AllSelectablesNoAlloc(_buffer);
            for (int i = 0; i < n; i++)
            {
                var s = _buffer[i];
                if (s == null || !(s is Button btn)) continue; // 同帧销毁（Unity null）/非按钮 Selectable 跳过
                if (btn.GetComponent<UiClickSfx>() == null) UiClickSfx.Attach(btn);
            }
        }
    }
}
