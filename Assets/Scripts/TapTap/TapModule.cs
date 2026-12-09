using CloudSaveMenu = CloudSave.CloudSaveMenuController;

namespace SynergyUI.Online
{
    /// <summary>
    /// TapTap 模块（Tide.TapTap 程序集对 TapBridge 挂载缝的实现，2026-10-24 预编译隔离）：
    /// 主菜单挂件（登录徽章/云存档入口）与联机屏 TapTap 段的总分发。
    /// 由 HotUpdateEntry.Start 经 TapBridge.InstallFromLoadedAssemblies 反射实例化——
    /// 本类型须保持无参构造 + 完整类型名 SynergyUI.Online.TapModule（TapBridge 按名扫描）。
    /// 本地单机风味整个程序集不编译不打包，本类缺席即一切 TapTap 功能缺席。
    /// </summary>
    public sealed class TapModule : Tide.HotUpdate.ITapModule
    {
        private readonly CloudSaveMenu _cloudMenu = new CloudSaveMenu();

        /// <summary>启动装配：云存档链路（SDK Init→静默登录→启动同步旁路；编辑器/PC 空转只留日志）。</summary>
        public void InitOnStartup() => CloudSave.TapCloudSaveBootstrap.Init();

        /// <summary>登录态（主界面对话选项条件用）：云存档侧或联机侧任一已登录即算登录
        /// ——与 CloudSaveMenuController 的判定同口径（两套账号服务并存期）。</summary>
        public bool IsLoggedIn => CloudSave.TapAccountService.LoggedIn || TapAccountService.IsLoggedIn;

        /// <summary>设置层建层挂件（2026-12-09 设置全局化：登录/云存档/退出登录的账号区随设置面板
        /// 迁入全局设置层 SettingUI.prefab——slot-login/slot-logout/up-cloud/down-cloud 四钮烘焙在
        /// 该预制体，CloudSaveMenuController 按名绑定；原 OnMainMenuBuilt(MainMenuScreen) 随迁退役）。</summary>
        public void OnSettingsBuilt(SettingsLayer settings)
        {
            _cloudMenu.Build(settings);
        }

        public void OnMainMenuEnter(MainMenuScreen menu)
        {
            TapAccountService.Warmup();            // 静默续登（有缓存账号无感登录；不支持平台 no-op）
            _cloudMenu.OnEnter(menu);
        }

        public void OnMainMenuExit(MainMenuScreen menu) => _cloudMenu.OnExit(menu);

        /// <summary>设置面板开/关（任何界面）：转 CloudSaveMenuController 同步云存档事件订阅与账号区刷新。</summary>
        public void OnSettingsOpenChanged(SettingsLayer settings, bool open) => _cloudMenu.OnOpenChanged(settings, open);

        public Tide.HotUpdate.ITapLobbySection CreateLobbySection(LobbyScreen screen)
            => new TapLobbySection(screen);
    }
}
