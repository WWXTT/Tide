using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Tide.HotUpdate;
using SfxId = Tide.HotUpdate.SfxId;

namespace SynergyUI
{
    /// <summary>
    /// 全局设置层（2026-12-09 用户定案：设置从主界面抽成全局按钮 + 独立预制体，可叠在任意界面上）。
    /// 层级来自 Assets/Art/Prefab/SettingUI.prefab（实例根名 <see cref="LayerRootName"/>，常驻画布根）：
    /// · btn-settings：右上角图标钮（56×56，仅图标），任何界面可见可点，点=开合设置面板——各屏须给
    ///   右上角预留位（设计台坐标 x≥1832、y≤88 区域不放内容；16:9 下图标钮占 x 1848–1904、y 16–72）；
    /// · panel-settings：设置面板（全屏遮罩 btn-settings-close 点外关闭 + 卡片 panel：音乐/音效滑条、
    ///   静音开关、账号区），默认收起；版式全在预制体，代码只按名绑定。
    ///
    /// 不进 <see cref="UIManager"/> 导航栈（不是 UIScreen——开关不改变当前界面）：由 UIManager 构造时
    /// 创建并持有，每次切屏置顶（屏根实例化会排到最后一个兄弟）并在切屏时收起面板。
    /// 根挂 SafeAreaFitter（Inset 模式＝对齐安全区）：固定设计台的屏在非 16:9 下居中留边，图标钮落在
    /// 安全区/留边的角上而不压屏内内容；拉伸屏（大厅/战场）与安全区同边，预留位正好对上。
    ///
    /// 账号区（slot-login/slot-logout/up-cloud/down-cloud）的接线与登录态显隐在 Tide.TapTap 侧
    /// （<see cref="TapBridge.Module"/> → OnSettingsBuilt），单机风味 Module=null 时整体隐藏账号区。
    /// </summary>
    public sealed class SettingsLayer
    {
        /// <summary>预制体名（Assets/Art/Prefab/ 下、不含扩展名；YooAsset 地址=同名）。</summary>
        public const string PrefabName = "SettingUI";

        /// <summary>实例根名（Canvas 根下按名可查）。</summary>
        public const string LayerRootName = "setting-ui";

        private readonly UIManager _manager;
        private RectTransform _panel;          // panel-settings（默认 inactive）
        private Slider _musicSlider;           // slider-music（0..1）
        private Slider _sfxSlider;             // slider-sfx（0..1）
        private TMP_Text _musicValueLabel;     // lbl-music-value（「60%」）
        private TMP_Text _sfxValueLabel;       // lbl-sfx-value（「80%」）
        private TMP_Text _muteLabel;           // btn-mute 的 label（静音开关文案）
        private Toggle _muteToggle;            // btn-mute（纯 Toggle，isOn↔AudioService.MuteOn 同步）
        private bool _tapBound;                // 账号区已向 Tide.TapTap 侧接线（首次切屏时一次）

        /// <summary>实例根（预制体缺失=-null，本层全部空转）。提示/确认框等要压在设置面板之上的弹层
        /// 以它为挂点（后插入的子节点排在面板之后）。</summary>
        public RectTransform Root { get; private set; }

        /// <summary>设置面板是否展开。</summary>
        public bool IsOpen => _panel != null && _panel.gameObject.activeSelf;

        /// <summary>面板开/关通知（静态——订阅方不持有本层实例）。open=true 在面板激活**之前**发出：
        /// 主菜单据此先收起站长对话（两者互斥）；false 在面板收起之后发出。</summary>
        public static event Action<bool> OpenStateChanged;

        /// <summary>由 UIManager 构造时调用：加载预制体、实例化到画布根并置顶、按名绑定。
        /// 预制体缺失只报错不抛——其余界面照常，设置入口缺席。</summary>
        internal SettingsLayer(UIManager manager, RectTransform parent)
        {
            _manager = manager;
            var prefab = HotUpdateAssets.Load<GameObject>(PrefabName, UiKit.PrefabPath(PrefabName));
            if (prefab == null)
            {
                Debug.LogError("[Settings] 预制体缺失：YooAsset[" + PrefabName + "] / "
                    + UiKit.PrefabPath(PrefabName) + "——全局设置入口不可用");
                return;
            }
            var instance = UnityEngine.Object.Instantiate(prefab, parent, false);
            instance.name = LayerRootName;
            Root = (RectTransform)instance.transform;
            Root.SetAsLastSibling();
            Bind();
            // 全部按钮点击音：图标钮/遮罩关闭钮/账号区钮按名分型（close=取消音，其余通用点击）
            UiClickSfx.AttachAll(Root, SfxId.UiClick);
        }

        /// <summary>每次切屏（UIManager.Activate 收尾）：收起面板 + 层置顶。账号区接线（Tide.TapTap 侧）
        /// 在首次切屏时才做——不提前到 UIManager 构造期：隐私同意路径下 TapModule.InitOnStartup 晚于
        /// 构造，账号服务的静态态此时才可信（口径同旧「主菜单 Build 期接线」）。</summary>
        internal void OnScreenActivated(UIScreen screen)
        {
            if (Root == null) return;
            if (IsOpen) Close();
            if (PrivacyConsentDialog.IsOpen) return; // 隐私同意弹窗在途：不抢到它上面
            Root.SetAsLastSibling();
            if (!_tapBound)
            {
                _tapBound = true;
                TapBridge.Module?.OnSettingsBuilt(this);
            }
        }

        /// <summary>展开设置面板（滑条/静音回填当前值）。</summary>
        public void Open()
        {
            if (_panel == null || IsOpen) return;
            RefreshValues();
            OpenStateChanged?.Invoke(true); // 先通知（主菜单收对话），再亮面板
            _panel.gameObject.SetActive(true);
            TapBridge.Module?.OnSettingsOpenChanged(this, true);
        }

        /// <summary>收起设置面板。</summary>
        public void Close()
        {
            if (_panel == null || !IsOpen) return;
            _panel.gameObject.SetActive(false);
            TapBridge.Module?.OnSettingsOpenChanged(this, false);
            OpenStateChanged?.Invoke(false);
        }

        /// <summary>图标钮：开 ↔ 关。</summary>
        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        /// <summary>云存档恢复完成（Tide.TapTap 侧调用，2026-12-09 设置全局化后的新口径）：收起面板；
        /// 当前在主菜单=原地重订教学事件并刷门槛；在其它界面=回主菜单——其余屏的内存数据已随
        /// GameDataReload 失效，回主菜单（各屏重进即重建读新数据）最稳，旧「仅主菜单内恢复」前提
        /// 随设置面板全局化不再成立。</summary>
        public void AfterCloudRestore()
        {
            Close();
            var menu = _manager != null ? _manager.Current as MainMenuScreen : null;
            if (menu != null) menu.RebindTutorialProgressEvents();
            else _manager.ResetTo<MainMenuScreen>();
        }

        /// <summary>当前界面是否为主菜单（Tide.TapTap 侧据此决定云存档事件订阅去留）。</summary>
        public bool IsMainMenuCurrent => _manager != null && _manager.Current is MainMenuScreen;

        // ======================================== 绑定 ========================================

        /// <summary>按名绑定（节点全部烘焙在 SettingUI.prefab）：btn-settings 图标钮 / panel-settings /
        /// btn-settings-close（全屏遮罩=点外关闭）/ slider-music / lbl-music-value / slider-sfx /
        /// lbl-sfx-value / btn-mute。滑条 onValueChanged → AudioService.SetBusVolume（实时生效 + 防抖
        /// 持久化）；静音=btn-mute Toggle（onValueChanged → SetMute，isOn 回填同步勾选态）。
        /// 账号区四钮由 Tide.TapTap 侧 CloudSaveMenuController 按名接线；单机风味整体隐藏。</summary>
        private void Bind()
        {
            var gearRt = UiKit.FindDeep(Root, "btn-settings");
            var gear = gearRt != null ? gearRt.GetComponentInChildren<Button>(true) : null;
            if (gear == null)
                Debug.LogError("[Settings] SettingUI.prefab 缺 btn-settings 图标钮——设置面板无入口");
            else
            {
                gear.onClick.RemoveAllListeners();
                gear.onClick.AddListener(() => { Debug.Log("[UI点击] btn-settings"); Toggle(); });
            }

            _panel = UiKit.FindDeep(Root, "panel-settings");
            if (_panel == null)
            {
                Debug.LogError("[Settings] SettingUI.prefab 缺 panel-settings——设置面板不可用");
                return;
            }
            _panel.gameObject.SetActive(false); // 默认收起

            var closeRt = UiKit.FindDeep(Root, "btn-settings-close");
            var close = closeRt != null ? closeRt.GetComponentInChildren<Button>(true) : null;
            if (close == null)
                Debug.LogError("[Settings] SettingUI.prefab 缺 btn-settings-close（点外关闭）——面板只能再点图标钮收起");
            else
            {
                close.onClick.RemoveAllListeners();
                close.onClick.AddListener(() => { Debug.Log("[UI点击] btn-settings-close"); Close(); });
            }
            BindPanelClickBlock();

            var muteRt = UiKit.FindDeep(Root, "btn-mute");
            _muteLabel = muteRt != null ? muteRt.GetComponentInChildren<TMP_Text>(true) : null;
            _muteToggle = muteRt != null ? muteRt.GetComponentInChildren<Toggle>(true) : null;
            if (_muteToggle != null)
            {
                _muteToggle.SetIsOnWithoutNotify(AudioService.MuteOn); // 初值不带通知（防绑定期误触发写盘）
                _muteToggle.onValueChanged.AddListener(on =>
                {
                    AudioService.SetMute(on); // Master 闸（§4.2 SetMute；防抖持久化）
                    RefreshMuteLabel();
                });
            }

            _musicSlider = BindVolumeSlider("slider-music", "lbl-music-value", AudioBus.Music);
            _sfxSlider = BindVolumeSlider("slider-sfx", "lbl-sfx-value", AudioBus.Sfx);

            // 账号区：接线在 Tide.TapTap 侧（TapModule.OnSettingsBuilt）；单机风味整体隐藏
            //（缺席即正确态——节点常驻烘焙后必须主动藏）
            bool hasTap = TapBridge.Module != null;
            foreach (var nodeName in new[] { "lbl-account", "slot-login", "slot-logout", "up-cloud", "down-cloud" })
            {
                var node = UiKit.FindDeep(Root, nodeName);
                if (node != null) node.gameObject.SetActive(hasTap);
            }
            RefreshMuteLabel();
        }

        /// <summary>设置卡片吞点击（2026-12-09 修复「点面板内部分 UI 触发关闭」）：预制体里 panel 是
        /// btn-settings-close（全屏「点背景关闭」按钮）的**子节点**——uGUI 事件分发不看中间节点的
        /// Raycast Target，命中后从命中对象逐级向上找第一个指针处理器；panel 自身没有处理器时，
        /// 面板底板/标题/行标签/数值文字/留白上的点击会冒泡到父级关闭按钮的 onClick。
        /// 给 panel 补挂 <see cref="UiClickSwallow"/> 截断冒泡（先例 BattleLogController.ClickSwallow）；
        /// 滑条/开关/按钮自带处理器，照常响应。依赖 panel 背景图开启 Raycast Target（留白处须命中
        /// panel 或其后代才走得到吞点击）——缺节点/关射线 LogError，不代改预制体。</summary>
        private void BindPanelClickBlock()
        {
            var card = UiKit.FindDeep(_panel, "panel");
            if (card == null)
            {
                Debug.LogError("[Settings] panel-settings 下缺 panel（设置卡片）——面板内非交互区域的点击会触发 "
                    + "btn-settings-close 关闭；检查 SettingUI.prefab");
                return;
            }
            var bg = card.GetComponent<Graphic>();
            if (bg == null || !bg.raycastTarget)
                Debug.LogError("[Settings] panel-settings/panel 背景图须开启 Raycast Target——否则留白处点击"
                    + "绕过吞点击直达 btn-settings-close；检查 SettingUI.prefab");
            if (card.GetComponent<UiClickSwallow>() == null) card.gameObject.AddComponent<UiClickSwallow>();
        }

        /// <summary>面板每次展开回填当前值（静音/两条音量——与持久化状态同源）。</summary>
        private void RefreshValues()
        {
            if (_muteToggle != null) _muteToggle.SetIsOnWithoutNotify(AudioService.MuteOn);
            if (_musicSlider != null)
            {
                var v = AudioService.GetBusVolume(AudioBus.Music);
                _musicSlider.SetValueWithoutNotify(v);
                if (_musicValueLabel != null) _musicValueLabel.text = Mathf.RoundToInt(v * 100f) + "%";
            }
            if (_sfxSlider != null)
            {
                var v = AudioService.GetBusVolume(AudioBus.Sfx);
                _sfxSlider.SetValueWithoutNotify(v);
                if (_sfxValueLabel != null) _sfxValueLabel.text = Mathf.RoundToInt(v * 100f) + "%";
            }
            RefreshMuteLabel();
        }

        private void RefreshMuteLabel()
        {
            if (_muteLabel != null) _muteLabel.text = AudioService.MuteOn ? "静音：开" : "静音：关";
        }

        /// <summary>单条音量滑条绑定：初值不带通知回填（防绑定期误触发写盘），拖动实时生效。</summary>
        private Slider BindVolumeSlider(string sliderName, string valueLabelName, AudioBus bus)
        {
            var sliderRt = UiKit.FindDeep(Root, sliderName);
            var slider = sliderRt != null ? sliderRt.GetComponentInChildren<Slider>(true) : null;
            if (slider == null)
            {
                Debug.LogError("[Settings] SettingUI.prefab 缺音量滑条 " + sliderName);
                return null;
            }
            var labelRt = UiKit.FindDeep(Root, valueLabelName);
            var label = labelRt != null ? labelRt.GetComponentInChildren<TMP_Text>(true) : null;
            if (bus == AudioBus.Music) _musicValueLabel = label; else _sfxValueLabel = label;

            slider.SetValueWithoutNotify(AudioService.GetBusVolume(bus));
            slider.onValueChanged.AddListener(nv =>
            {
                AudioService.SetBusVolume(bus, nv);
                if (label != null) label.text = Mathf.RoundToInt(nv * 100f) + "%";
            });
            return slider;
        }
    }
}
