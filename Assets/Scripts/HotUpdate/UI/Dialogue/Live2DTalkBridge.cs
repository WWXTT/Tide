using System;
using System.Reflection;
using Tide.HotUpdate;
using UnityEngine;

namespace SynergyUI.Dialogue
{
    /// <summary>
    /// 主界面对话 → Live2D 立绘的桥（2026-12-07）。为什么是反射：
    /// <c>Tide.Live2D.CubismCharacterDriver</c> 在 Assembly-CSharp（AOT 侧），
    /// 本目录在 Tide.HotUpdate（热更程序集）——Unity 规定 asmdef 程序集不能引用 Assembly-CSharp，
    /// 所以只能按类型全名找组件、缓存 MethodInfo 调用。只包五个公开口：Nod / ShakeHead /
    /// SetExpression(string) / SetMouthOpening(float) / SetVoiceSource(AudioSource)，
    /// 驱动自己的参数写入、口型 RMS 与物理照常。
    ///
    /// 变身演出（2026-12-09「AI是什么？→ 变成奶蛙大笑」）另包两口，走同一节点上的
    /// <c>Tide.Live2D.Live2DFormSwitcher</c>：<see cref="TransformForm"/>（换到变身形态并播配音，
    /// 形态按笑声节奏晃、播完自动换回本体）与 <see cref="RevertForm"/>（提前收场）。
    ///
    /// 找不到组件时全部静默 no-op（其它场景没有立绘，对话逻辑不该因它报错）；
    /// 每行对白只解析一次，失败后下次调用再扫一遍场景（立绘可能晚于主菜单创建）。
    /// </summary>
    public static class Live2DTalkBridge
    {
        private const string DriverTypeName = "Tide.Live2D.CubismCharacterDriver";
        private const string FormSwitcherTypeName = "Tide.Live2D.Live2DFormSwitcher"; // 变身换模组件（挂在本体立绘根上）

        private static Component _driver;
        private static MethodInfo _nod;
        private static MethodInfo _shakeHead;
        private static MethodInfo _setExpression; // bool SetExpression(string)
        private static MethodInfo _setMouth;      // void SetMouthOpening(float)
        private static MethodInfo _setVoiceSource; // void SetVoiceSource(AudioSource)

        private static Component _formSwitcher;
        private static MethodInfo _formLaugh;  // bool PlayLaugh(AudioClip)
        private static MethodInfo _formRevert; // void Revert()

        /// <summary>立绘碰撞体点击时调用的主菜单回调（null=不响应；主菜单离屏清空）。</summary>
        private static Action _clickHandler;

        /// <summary>场景里是否有可驱动的立绘（有则对话会带动作/口型）。</summary>
        public static bool Available => Resolve();

        /// <summary>
        /// 变身演出（2026-12-09「AI是什么？」）：立绘换到变身形态（奶蛙）并播放 voiceName 指定的配音
        /// （<see cref="AmyVoicePlayer.VoiceFolder"/> 下同名 mp3），形态按笑声节奏晃动，播完自动换回本体。
        /// 返回 false = 没能变身（立绘/换模组件/配音缺失，或本体不在场），对话层照常走后续跳转。
        /// </summary>
        public static bool TransformForm(string voiceName)
        {
            if (string.IsNullOrEmpty(voiceName) || !ResolveForm()) return false;

            var path = AmyVoicePlayer.VoiceFolder + voiceName + ".mp3";
            var clip = HotUpdateAssets.Load<AudioClip>(voiceName, path);
            if (clip == null)
            {
                Debug.Log($"[MainDialogue] 变身配音缺失（演出跳过）：{path}");
                return false;
            }

            return (bool)_formLaugh.Invoke(_formSwitcher, new object[] { clip });
        }

        /// <summary>提前收场变身演出（停笑声、换回本体）；没在变身时空操作。主菜单离屏时调用。</summary>
        public static void RevertForm()
        {
            if (ResolveForm()) _formRevert.Invoke(_formSwitcher, null);
        }

        /// <summary>点头（选完选项/确认时用）。</summary>
        public static void Nod()
        {
            if (Resolve() && _nod != null) _nod.Invoke(_driver, null);
        }

        /// <summary>摇头（拒绝/否定类台词用）。</summary>
        public static void ShakeHead()
        {
            if (Resolve() && _shakeHead != null) _shakeHead.Invoke(_driver, null);
        }

        /// <summary>按动作名触发：空/none=不动，nod=点头，shake=摇头（大小写不敏感）。</summary>
        public static void PlayGesture(string gesture)
        {
            if (string.IsNullOrEmpty(gesture)) return;
            var g = gesture.Trim().ToLowerInvariant();
            if (g == "nod") Nod();
            else if (g == "shake" || g == "shakehead" || g == "shake_head") ShakeHead();
        }

        /// <summary>换表情（名字来自 model3.json 的 Expressions；空 = 不改）。</summary>
        public static void SetExpression(string expression)
        {
            if (string.IsNullOrEmpty(expression)) return;
            if (Resolve() && _setExpression != null) _setExpression.Invoke(_driver, new object[] { expression });
        }

        /// <summary>口型开合 0..1（对话层直接写目标值；无配音的行写 0，停声/播完由调用方归零）。</summary>
        public static void SetMouth(float opening)
        {
            if (Resolve() && _setMouth != null) _setMouth.Invoke(_driver, new object[] { Mathf.Clamp01(opening) });
        }

        /// <summary>把配音音源交给立绘驱动（之后口型按该源 RMS 自动走）；立绘不在场返回 false。</summary>
        public static bool BindVoice(AudioSource source)
        {
            if (source == null || !Resolve() || _setVoiceSource == null) return false;
            _setVoiceSource.Invoke(_driver, new object[] { source });
            return true;
        }

        /// <summary>把主菜单的开/关回调接到立绘碰撞体上（2026-12-08）：触发组件挂在驱动所在节点，
        /// 幂等（重复 Build 复用同一个组件，只替换回调）。立绘/3D Collider 不在场返回 false。</summary>
        public static bool AttachClick(Action onClick)
        {
            _clickHandler = onClick;
            if (!Resolve()) return false;

            var go = _driver.gameObject;
            if (go.GetComponent<Collider>() == null)
            {
                Debug.LogWarning("[Live2D] 立绘节点没有 3D Collider——对话点击入口不可用"
                    + "（给模型根节点加 BoxCollider，见 docs/主界面对话与Live2D交互_2026-12.md §4）");
                return false;
            }

            if (go.GetComponent<Live2DTalkTrigger>() == null)
                go.AddComponent<Live2DTalkTrigger>();
            return true;
        }

        /// <summary>清掉点击回调（主菜单离屏）：触发组件留在场景节点上，下次 AttachClick 复用。</summary>
        public static void DetachClick() => _clickHandler = null;

        /// <summary>触发组件点击时回调（无 handler=空操作）。</summary>
        internal static void RaiseClick() => _clickHandler?.Invoke();

        /// <summary>当前是否有主菜单挂的点击回调（触发组件在无回调时直接跳过射线，如战斗中）。</summary>
        internal static bool HasClickHandler => _clickHandler != null;

        /// <summary>场景切换后清掉缓存（避免持有已销毁组件）。</summary>
        public static void Invalidate()
        {
            _driver = null;
            _clickHandler = null;
            _nod = _shakeHead = _setExpression = _setMouth = _setVoiceSource = null;
            _formSwitcher = null;
            _formLaugh = _formRevert = null;
        }

        /// <summary>
        /// 找本体立绘根上的变身换模组件（只认已解析到的驱动所在节点——换模组件烘焙在本体预制体上，
        /// 形态实例上没有）。解析失败后下次调用再找（立绘可能晚于主菜单出现）。
        /// </summary>
        private static bool ResolveForm()
        {
            if (_formSwitcher != null) return true; // Unity 的 == 重载：被销毁的组件视为 null
            _formSwitcher = null;

            if (!Resolve()) return false;

            foreach (var mb in _driver.GetComponents<Component>())
            {
                if (mb == null || mb.GetType().FullName != FormSwitcherTypeName) continue;
                _formSwitcher = mb;
                _formLaugh = mb.GetType().GetMethod("PlayLaugh", new[] { typeof(AudioClip) });
                _formRevert = mb.GetType().GetMethod("Revert", Type.EmptyTypes);
                return true;
            }

            return false;
        }

        private static bool Resolve()
        {
            if (_driver != null) return true; // Unity 的 == 重载：被销毁的组件视为 null
            _driver = null;
            foreach (var mb in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(
                         FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (mb == null) continue;
                var t = mb.GetType();
                if (t.FullName != DriverTypeName) continue;
                _driver = mb;
                _nod = t.GetMethod("Nod", Type.EmptyTypes);
                _shakeHead = t.GetMethod("ShakeHead", Type.EmptyTypes);
                _setExpression = t.GetMethod("SetExpression", new[] { typeof(string) });
                _setMouth = t.GetMethod("SetMouthOpening", new[] { typeof(float) });
                _setVoiceSource = t.GetMethod("SetVoiceSource", new[] { typeof(AudioSource) });
                // 2026-12-09 起场上可能同时有两个驱动（本体 + 变身形态，变身期间本体停用）：
                // 优先认领激活在场的那个；都不在场（如战斗中）时沿用先找到的那个。
                if (mb.gameObject.activeInHierarchy) return true;
            }
            return _driver != null;
        }
    }
}
