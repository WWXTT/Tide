using System;
using System.Collections.Generic;
using Tide.HotUpdate; // ScreenMusic（2026-11-22 音效系统 B3：屏级音乐钩）
using UnityEngine;

namespace SynergyUI
{
    /// <summary>
    /// 运行时界面栈管理器（2026-10-01 预制体化定案）：根容器=bootstrap 自身 RectTransform
    /// （Canvas 根，无中间包装层）。每屏生命周期自治——进屏实例化自己的预制体
    /// （UIScreen.PrefabAssetPath，缺省屏纯代码构建），离屏销毁自己的实例
    /// （UIScreen.DestroyRoot）；不再 ClearRoot 清根（主菜单等内容不在运行时被连坐销毁）。
    ///
    /// 用法与语义不变：
    ///   manager.Show&lt;MainMenuScreen&gt;();   // 压栈进入新界面
    ///   manager.Back();                       // 返回上一界面
    ///   manager.Replace&lt;BattleScreen&gt;();  // 替换当前界面（不入历史）
    /// 界面实例按类型缓存复用（C# 实例与字段状态保留，层级每进屏重建）。
    ///
    /// 全局设置层（2026-12-09 用户定案：设置从主界面抽成全局按钮 + 独立预制体）：<see cref="Settings"/>
    /// =右上角图标钮 + 设置面板（SettingUI.prefab），不进导航栈——构造时创建并常驻画布根，
    /// 每次 Activate 后置顶并在切屏时收起（见 SettingsLayer.OnScreenActivated）。
    /// </summary>
    public sealed class UIManager
    {
        // 根容器：bootstrap 的 ScreenRoot（Canvas 下全屏层）。
        private readonly RectTransform _root;

        // 全局设置层（2026-12-09）：右上角图标钮 + 设置面板，任何界面可开合。
        private readonly SettingsLayer _settings;

        /// <summary>全局设置层（预制体缺失时 Root=null、各口空转）。</summary>
        public SettingsLayer Settings => _settings;

        // 导航历史栈，栈顶为当前界面。
        private readonly Stack<UIScreen> _stack = new Stack<UIScreen>();

        // 已实例化界面缓存（每种界面只 new 一次，复用实例；层级离屏销毁、进屏重建）。
        private readonly Dictionary<Type, UIScreen> _cache = new Dictionary<Type, UIScreen>();

        public UIManager(RectTransform root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            // 全部按钮点击音（2026-11-29 用户定案）：Canvas 根常驻扫补——屏根 Build 后才实例化的
            // 列表行/卡面按钮没有经过工厂/屏根补挂，由它按 Selectable 登记表周期补 UiClickSfx。
            if (_root.GetComponent<UiClickSfxAutoAttach>() == null)
                _root.gameObject.AddComponent<UiClickSfxAutoAttach>();
            // 全局设置层：根下旧内容刚被 bootstrap 清空，此处建层即位于屏实例之外、随每次切屏置顶
            _settings = new SettingsLayer(this, _root);
        }

        /// <summary>当前栈顶界面，无则返回 null。</summary>
        public UIScreen Current => _stack.Count > 0 ? _stack.Peek() : null;

        /// <summary>压栈进入新界面，隐藏（OnExit+销毁层级）当前界面。</summary>
        public T Show<T>() where T : UIScreen, new()
        {
            Debug.Log("[UINav] Show<" + typeof(T).Name + ">（depth " + _stack.Count + "→" + (_stack.Count + 1) + "）");
            DeactivateCurrent();
            var screen = GetOrCreate<T>();
            _stack.Push(screen);
            Activate(screen);
            return screen;
        }

        /// <summary>替换当前界面（弹出当前并压入新界面，历史深度不变）。</summary>
        public T Replace<T>() where T : UIScreen, new()
        {
            Debug.Log("[UINav] Replace<" + typeof(T).Name + "> 调用栈：\n" + Environment.StackTrace);
            if (_stack.Count > 0)
            {
                var top = _stack.Pop();
                Deactivate(top);
            }
            var screen = GetOrCreate<T>();
            _stack.Push(screen);
            Activate(screen);
            return screen;
        }

        /// <summary>清空整个导航栈并进入新界面（2026-11-09 登录迁移：登出/云恢复统一回启动页）。
        /// 逐层 Deactivate（退订+OnExit+销毁各自层级）后 Show——历史全弃，Back 不可回到被清界面。</summary>
        public T ResetTo<T>() where T : UIScreen, new()
        {
            Debug.Log("[UINav] ResetTo<" + typeof(T).Name + ">（depth " + _stack.Count + "→0）调用栈：\n" + Environment.StackTrace);
            while (_stack.Count > 0)
            {
                var top = _stack.Pop();
                Deactivate(top);
            }
            return Show<T>();
        }

        /// <summary>返回上一界面。若已在栈底则无操作。</summary>
        public void Back()
        {
            if (_stack.Count <= 1)
            {
                return;
            }
            // 2026-10-22 木桩取证常驻面包屑：静默换屏曾把战场屏弹回主菜单而无任何日志可查
            Debug.Log("[UINav] Back（弹 " + _stack.Peek().GetType().Name + "）调用栈：\n" + Environment.StackTrace);
            var top = _stack.Pop();
            Deactivate(top);
            Activate(_stack.Peek());
        }

        private void DeactivateCurrent()
        {
            if (_stack.Count > 0)
            {
                Deactivate(_stack.Peek());
            }
        }

        private void Activate(UIScreen screen)
        {
            screen.Mount(this, _root); // Bind → 建/实例化 Root → Build（绑定）→ OnEnter
            // 全局设置层：屏根实例化时排到了最后一个兄弟——收起在途面板并重新置顶（压在屏之上）
            _settings?.OnScreenActivated(screen);
            BattleStageDirector.OnScreenActivated(screen); // 舞台态：主菜单=黑洞 / 战场自装台 / 其它屏隐藏黑洞
            ScreenMusic.OnScreenActivated(screen); // 屏级音乐（2026-11-22 音效系统 B3）：Audio.json 场景表切曲，未配置屏=no-op
        }

        private void Deactivate(UIScreen screen)
        {
            screen.FlushSubscriptions();
            screen.OnExit();
            screen.DestroyRoot(); // 每屏只销毁自己的实例，不动根下其他内容
        }

        private T GetOrCreate<T>() where T : UIScreen, new()
        {
            var type = typeof(T);
            if (!_cache.TryGetValue(type, out var screen))
            {
                screen = new T();
                _cache[type] = screen;
            }
            return (T)screen;
        }
    }
}
