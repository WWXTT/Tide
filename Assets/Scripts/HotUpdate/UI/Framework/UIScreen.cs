using System;
using System.Collections.Generic;
using CardCore;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UButton = UnityEngine.UI.Button;
using UInputField = TMPro.TMP_InputField;
using SfxId = Tide.HotUpdate.SfxId; // UI 点击音分型（2026-11-27 第一版音效入库；AudioService 用全限定名免 using 冲突）

namespace SynergyUI
{
    /// <summary>
    /// 所有运行时界面的抽象基类（2026-10-01 预制体化定案）：
    /// 屏幕层级来自 Assets/Art/Prefab/ 下的预制体——子类 override PrefabName 声明来源
    /// （文件名，不含扩展名；YooAsset 地址同名、兜底路径由 UiKit.PrefabPath 派生，
    /// 2026-10-03 收敛为单一声明点），Mount 时框架实例化预制体为 Root
    /// （实例根重命名为 RootName，保持按名断言口径），
    /// Build 只做"深度按名绑定 + 闭包接线"，不再构建静态层级。未声明预制体的屏
    /// （PrefabName=null）保持旧式纯代码构建：Build 首行自建 Root。
    ///
    /// 生命周期：Activate = Bind（注入管理器与挂载父节点）→ CreateRoot（实例化预制体/
    /// null）→ Build（绑定+接线）→ OnEnter（数据填充/启动逻辑）；Deactivate =
    /// FlushSubscriptions（自动退订）→ OnExit（逻辑清理）→ DestroyRoot（只销毁本屏实例，
    /// 不清根）。实例缓存复用，再进屏时重新实例化+绑定。
    ///
    /// 绑定约定：预制体已剃掉中间包装层——绑定一律用深度按名查找（Find/FindUnder，对层级
    /// 结构免疫），不做路径查找；缺节点 LogError 暴露断线，不静默吞。
    ///
    /// 事件绑定底座不变：Subscribe&lt;T&gt; 订阅 EventManager 广播事件，离屏框架自动退订。
    /// </summary>
    public abstract class UIScreen
    {
        /// <summary>本界面根节点（预制体屏=实例根；纯代码屏=Build 里用 UiKit.Screen 创建）。</summary>
        public RectTransform Root { get; protected set; }

        /// <summary>挂载父节点（bootstrap 的 Canvas 根），实例化/构建时使用。</summary>
        protected RectTransform Parent { get; private set; }

        /// <summary>所属界面管理器，用于导航（Show/Back/Replace）。</summary>
        protected UIManager Manager { get; private set; }

        /// <summary>本屏预制体名（Assets/Art/Prefab/ 下、不含扩展名）；null=无预制体（纯代码构建）。
        /// 唯一声明点——YooAsset 地址=同名（AddressByFileName），编辑器兜底路径由其派生。</summary>
        protected virtual string PrefabName => null;

        protected string PrefabAddress => PrefabName;

        protected string PrefabAssetPath => PrefabName == null ? null : UiKit.PrefabPath(PrefabName);

        /// <summary>屏根名（预制体实例根的重命名/纯代码屏的根节点名，沿用旧口径便于按名断言）。</summary>
        protected virtual string RootName => "screen";

        // 记录本界面的所有事件退订动作，OnExit 时统一执行。
        private readonly List<Action> _unsubscribers = new List<Action>();

        /// <summary>由 UIManager 在装配时调用，注入运行时依赖。</summary>
        internal void Bind(UIManager manager, RectTransform parent)
        {
            Manager = manager;
            Parent = parent;
        }

        /// <summary>
        /// 订阅 EventManager 广播事件，并登记退订动作。
        /// 界面切走时框架自动退订，子类无需手动管理。
        /// </summary>
        protected void Subscribe<T>(Action<T> handler) where T : IEventData
        {
            EventManager.Instance.Subscribe(handler);
            _unsubscribers.Add(() => EventManager.Instance.Unsubscribe(handler));
        }

        /// <summary>
        /// 构建本界面（每次进屏调用）。预制体屏=绑定既有节点+闭包接线（Root 已由框架
        /// 实例化好）；纯代码屏=首行自建 Root（Root = UiKit.Screen(RootName, Parent)）再构建。
        /// </summary>
        protected abstract void Build();

        /// <summary>框架内部：装配入口——注入依赖 → 建/实例化 Root → Build → OnEnter。</summary>
        internal void Mount(UIManager manager, RectTransform parent)
        {
            Bind(manager, parent);
            CreateRoot();
            Build();
            // 全部按钮点击音（2026-11-29 用户定案）：Build 后屏根全量补挂 UiClickSfx——烘焙按钮/
            // Build 内克隆的按钮一并覆盖；屏默认音随 <see cref="DefaultButtonSfx"/> 写入（主界面=确认）。
            // 运行时实例化的行/卡按钮由 UIManager 根上的 UiClickSfxAutoAttach 周期扫补。
            UiClickSfx.AttachAll(Root, DefaultButtonSfx);
            // 异形屏安全区避让（2026-10-21）：Build 后挂屏根（prefab 屏/回落空根/纯代码屏
            // 三路径的 Root 此刻均已就位）——TipPanel 等屏内弹层随屏根同缩，无需各自处理。
            if (Root != null && Root.GetComponent<SafeAreaFitter>() == null)
                Root.gameObject.AddComponent<SafeAreaFitter>();
            // Phase A（2026-10-23）：Stage 屏显示留边画框 / Inset 屏（战场 3D 透出）隐藏 backdrop
            UIBootstrap.SyncBackdropFor(Root);
            OnEnter();
        }

        /// <summary>声明了预制体的屏：加载并实例化为 Root；失败回落空屏根（Build 绑定报缺节点，不 NRE）。</summary>
        private void CreateRoot()
        {
            if (PrefabAssetPath == null) return; // 纯代码屏：Build 首行自建 Root

            var prefab = Tide.HotUpdate.HotUpdateAssets.Load<GameObject>(PrefabAddress, PrefabAssetPath);
            if (prefab == null)
            {
                Debug.LogError($"[{GetType().Name}] 预制体缺失：YooAsset[{PrefabAddress}] / {PrefabAssetPath}，回落空屏根");
                Root = UiKit.Screen(RootName, Parent);
                return;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, Parent, false);
            instance.name = RootName; // 实例根统一重命名为屏根名（保持按名断言/查找口径）
            Root = (RectTransform)instance.transform;
            Root.SetAsLastSibling();
            // 不 Stretch：保留预制体原始锚点（固定 1920×1080 设计台=Stage / 拉伸=Inset），
            // SafeAreaFitter 按原始锚点判定模式并接管安全区适配（2026-10-23 Phase A）。
        }

        // ================= 预制体绑定助手（深度按名，对剃层免疫） =================

        /// <summary>在 Root 下深度按名查找节点（含未激活节点）；找不到 LogError 并返回 null。</summary>
        protected RectTransform Find(string name) => FindUnder(Root, name);

        /// <summary>在指定范围内深度按名查找节点（含未激活节点）；找不到 LogError 并返回 null。</summary>
        protected RectTransform FindUnder(RectTransform scope, string name)
        {
            var hit = UiKit.FindDeep(scope, name);
            if (hit == null)
                Debug.LogError($"[{GetType().Name}] 预制体缺节点：{name}（检查 {PrefabAssetPath ?? RootName}）");
            return hit;
        }

        /// <summary>在 Root 下深度按名查找节点；找不到静默返回 null（可选节点用——
        /// 2026-10-07 兜底退役后，可选≠缺失可补建：缺失即缺失，由调用方自行决定是否提示）。</summary>
        protected RectTransform FindOptional(string name) => UiKit.FindDeep(Root, name);

        /// <summary>深度查找 TMP 文本（文本在节点自身或其子级均可——兼容徽标/chip 的"节点+子label"烘焙结构）。</summary>
        protected TMP_Text FindText(string name)
        {
            var rt = Find(name);
            return rt != null ? rt.GetComponentInChildren<TMP_Text>(true) : null;
        }

        /// <summary>深度查找按钮并接线点击（按钮可挂在节点自身或其子级）。
        /// 点击音（2026-11-27 第一版；2026-11-29 全量收口）：音由按钮上的
        /// <see cref="UiClickSfx"/> 组件独立收点击（不走 onClick 监听——重绑 RemoveAllListeners
        /// 不会清掉音效），本口只把解析好的最终分型写入组件：显式 sfx 参数优先，其次按钮名分型
        /// <see cref="ButtonSfxOrNull"/>，再回落屏默认 <see cref="DefaultButtonSfx"/>（主界面=确认音）。
        /// 声音只挂本接线层一处——UIManager.Back 等导航口不再播，避免与按钮音叠加。</summary>
        protected UButton BindButton(string name, Action onClick, SfxId? sfx = null) =>
            BindButtonUnder(Root, name, onClick, sfx);

        /// <summary>在指定范围内深度按名查找按钮并接线（2026-12-10 增：同名节点并存时限定范围——
        /// <see cref="BindButton(string, Action, SfxId?)"/> 在 Root 下按层级序深扫，先命中的若是同名
        /// 非按钮节点就报「节点无 Button 组件」且绑不上；先例=CardUI 类型三钮 type/biology 与卡面
        /// ACard 实例内部的同名立绘块）。查找/接线/点击音口径与 BindButton 完全一致，只是查找根换成
        /// <paramref name="scope"/>（null=查无，同样报缺节点）。</summary>
        protected UButton BindButtonUnder(RectTransform scope, string name, Action onClick, SfxId? sfx = null)
        {
            var rt = FindUnder(scope, name);
            var btn = rt != null ? rt.GetComponentInChildren<UButton>(true) : null;
            if (btn == null)
            {
                if (rt != null) Debug.LogError($"[{GetType().Name}] 节点无 Button 组件：{name}");
                return null;
            }
            var sfxId = sfx ?? ButtonSfxOrNull(name) ?? DefaultButtonSfx;
            UiClickSfx.Attach(btn, sfxId);
            btn.onClick.AddListener(() => { Debug.Log($"[UI点击] {name}"); onClick?.Invoke(); });
            return btn;
        }

        /// <summary>屏级默认点击音（2026-11-29 用户定案）：主界面选项=确认音（UiConfirm），
        /// 其余屏=通用点击（UiClick）。按钮名分型（取消/确认族）优先于本默认；烘焙按钮经
        /// UIScreen.Mount 屏根全量补挂时写入同名组件。</summary>
        protected virtual SfxId DefaultButtonSfx => SfxId.UiClick;

        /// <summary>按钮名 → 点击音分型（纯静态函数，数据层可断言）：名字命中取消族=UiCancel、
        /// 确认族=UiConfirm、其余=null（由调用方回落到屏默认/通用点击）。英文关键词
        /// ToLowerInvariant 后子串匹配，中文直接匹配——与"深度按名绑定"约定同源（存量按钮形如
        /// btn-back / btn-room-start / btn-cancel / btn-ok / btn-no）。
        /// 不入两族的名字一律降级为通用点击音（不会无声）。</summary>
        public static SfxId? ButtonSfxOrNull(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var n = name.ToLowerInvariant();
            if (n.Contains("cancel") || n.Contains("back") || n.Contains("close") || n.Contains("quit")
                || n.Contains("exit") || n.Contains("btn-no")
                || name.Contains("取消") || name.Contains("返回") || name.Contains("关闭") || name.Contains("退出"))
                return SfxId.UiCancel;
            if (n.Contains("confirm") || n.Contains("ok") || n.Contains("start") || n.Contains("ready")
                || n.Contains("save") || n.Contains("apply") || n.Contains("accept") || n.Contains("btn-yes")
                || name.Contains("确定") || name.Contains("确认") || name.Contains("开始")
                || name.Contains("保存") || name.Contains("应用"))
                return SfxId.UiConfirm;
            return null;
        }

        /// <summary>按钮名 → 点击音分型（兜底口：未知名字=通用点击音）。</summary>
        public static SfxId ButtonSfx(string name) => ButtonSfxOrNull(name) ?? SfxId.UiClick;

        /// <summary>深度查找 TMP 输入框；找不到 LogError 并返回 null。</summary>
        protected UInputField FindInput(string name)
        {
            var rt = Find(name);
            return rt != null ? rt.GetComponentInChildren<UInputField>(true) : null;
        }

        /// <summary>深度查找滚动区并解出 content（ScrollRect.content 未连时回落按名找 content 节点）。</summary>
        protected UiKit.Scroll FindScroll(string name)
        {
            var rt = Find(name);
            var sr = rt != null ? rt.GetComponent<ScrollRect>() : null;
            if (sr == null)
            {
                if (rt != null) Debug.LogError($"[{GetType().Name}] 节点无 ScrollRect：{name}");
                return null;
            }
            var content = sr.content != null
                ? sr.content
                : UiKit.FindDeep(rt, "content");
            if (content == null)
                Debug.LogError($"[{GetType().Name}] 滚动区缺 content：{name}");
            return new UiKit.Scroll { Rect = sr, Content = content };
        }

        /// <summary>绑定预制体烘焙的 TMP 下拉（2026-10-07 单名精确绑定·兜底退役）：节点名=下拉名，
        /// TMP_Dropdown 挂节点自身或其子级；缺节点/缺组件 LogError 返回 null——
        /// 旧式自绘头部按钮与代码补建路径退役。</summary>
        protected UiKit.Dropdown BindDropdown(string name,
            System.Collections.Generic.IEnumerable<string> options, int index,
            Action<int, string> onChanged = null)
        {
            var rt = Find(name);
            var tmp = rt != null ? rt.GetComponentInChildren<TMP_Dropdown>(true) : null;
            if (tmp == null)
            {
                if (rt != null) Debug.LogError($"[{GetType().Name}] 节点无 TMP_Dropdown：{name}");
                return null;
            }
            return new UiKit.Dropdown(tmp, options, index, onChanged);
        }

        // ================= 生命周期 =================

        /// <summary>界面进入：Build 完成后调用——填充数据、启动逻辑、订阅之外的初始化。</summary>
        public virtual void OnEnter() { }

        /// <summary>界面离开时调用：框架已自动退订事件，子类可在此释放额外资源。</summary>
        public virtual void OnExit() { }

        /// <summary>框架内部：执行所有登记的事件退订。OnExit 之前调用。</summary>
        internal void FlushSubscriptions()
        {
            foreach (var unsub in _unsubscribers)
            {
                unsub();
            }
            _unsubscribers.Clear();
        }

        /// <summary>销毁本界面层级（只销毁自己的实例，不动根下其他内容；C# 实例保留在 UIManager 缓存）。</summary>
        public void DestroyRoot()
        {
            if (Root != null)
            {
                UnityEngine.Object.Destroy(Root.gameObject);
                Root = null;
            }
        }
    }
}
