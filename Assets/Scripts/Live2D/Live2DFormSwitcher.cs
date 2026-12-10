/**
 * Live2D 变身换模（2026-12-09 主界面对话「AI是什么？→ 变成奶蛙大笑」）。
 *
 * 挂在本体立绘根节点上（catmodel，与 CubismCharacterDriver 同一个 GameObject）。
 * PlayLaugh(配音) 时把变身形态预制体（奶蛙）实例化到本体的父节点（Main Camera）下，本体隐藏；
 * 形态上的 CubismCharacterDriver 播完笑（回正后发 LaughFinished）再换回本体。
 *
 * 为什么单独一层、且放在 AOT 侧：
 *   对话面板关闭即销毁，面板里的配音音源活不过「笑的时候自动结束对话」——笑声必须由立绘自己
 *   （形态预制体里烘焙的音源节点）播；换模的时机又要跟着笑声走，所以与驱动同住 AOT 侧。
 *   热更侧经 Live2DTalkBridge.TransformForm 按类型全名反射调用（同驱动的桥接口径）。
 *
 * 摆位口径（2026-12-09 用户定案：不走包围盒拟合）：
 *   形态的位置/缩放在形态预制体根节点上定（奶蛙预制体根 = 主相机下的局部坐标），生成到主相机下即生效；
 *   本组件不改形态的 Transform，也不拿本体的位置去拟合。
 *
 * 动画不在本类里：形态怎么晃（角度Y -12~12 / 身体Y -3~10 按笑声节奏）是 CubismCharacterDriver
 * 的 PlayLaugh，和 Amy 的点头/摇头同一套参数写入。
 *
 * 命名约定：形态实例节点名 = FormNodeName（"model-form"），不叫 "model"——SceneModeDirector.EnsureMenuCat
 * 按 "model" + 驱动认领本体，同名会被当成「多余立绘」停用。
 */

using UnityEngine;

namespace Tide.Live2D
{
    /// <summary>
    /// 本体立绘 ↔ 变身形态的换模。只管「谁在场」与「何时换回」，动画交给形态上的 <see cref="CubismCharacterDriver"/>。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Live2DFormSwitcher : MonoBehaviour
    {
        /// <summary>形态实例的节点名（不叫 "model"，见文件头「命名约定」）。</summary>
        public const string FormNodeName = "model-form";

        [Header("变身形态")]
        /// <summary>
        /// 变身形态预制体（奶蛙）。根节点上要有 <see cref="CubismCharacterDriver"/>，且驱动的配音音源
        /// （_voiceSource）已指向预制体里烘焙的笑声源节点——笑声从那里播，对话面板销毁不影响它。
        /// </summary>
        [SerializeField]
        private GameObject _formPrefab;

        /// <summary>当前在场的形态实例（null = 本体在场）。</summary>
        private GameObject _form;

        /// <summary>本体正在自己停用自己（变身收尾）——此时 OnDisable 不算「被场景收起」，不清形态。</summary>
        private bool _hidingSelf;

        /// <summary>是否处于变身形态（形态实例在场）。</summary>
        public bool IsTransformed
        {
            get { return _form != null; }
        }

        /// <summary>变身形态的实例节点（null = 本体在场）。</summary>
        public GameObject FormInstance
        {
            get { return _form; }
        }

        /// <summary>
        /// 变身并笑（2026-12-09「AI是什么？」）：把形态实例化到本体所在的主相机下（位置/缩放取形态预制体根上
        /// 定好的）、本体隐藏，形态上的驱动播 clip 并按笑声节奏晃动；播完回正后自动换回本体。
        /// 形态预制体/驱动缺失、clip 为空、本体不在场（战斗/过渡中本体被收起）都返回 false，对话层照常走后续跳转。
        /// </summary>
        public bool PlayLaugh(AudioClip clip)
        {
            Revert(); // 重入保护：上一次还没收场就先换回本体

            if (_formPrefab == null || clip == null)
            {
                Debug.LogWarning("[Live2DForm] 变身形态预制体或配音缺失，变身演出跳过", this);
                return false;
            }

            if (!gameObject.activeInHierarchy)
            {
                return false;
            }

            var go = Object.Instantiate(_formPrefab, transform.parent, false);
            var driver = go.GetComponent<CubismCharacterDriver>();

            if (driver == null)
            {
                Debug.LogWarning("[Live2DForm] 变身形态预制体根上缺 CubismCharacterDriver：" + _formPrefab.name, this);
                Object.Destroy(go);
                return false;
            }

            go.name = FormNodeName;

            // 摆位（2026-12-09 用户定案）：位置在形态预制体根上定好，生成到主相机下即可——
            // 上面 Instantiate 到本体的父节点且不做世界坐标保持，预制体的局部位置/旋转/缩放已原样生效，这里不再改。
            // 只校一次晃动零点：驱动在 Awake 缓存它，若实例化时父节点还没就位会偏。
            driver.RebaseSwayOrigin();

            if (!driver.PlayLaugh(clip))
            {
                Object.Destroy(go);
                return false;
            }

            driver.LaughFinished += OnLaughFinished;
            _form = go;

            // 本体下场：驱动/点击触发随节点停用，笑声由形态自己的音源播。
            // SetActive(false) 会同步触发本组件 OnDisable——那一次是「自己藏自己」，不能当成被场景收起去清形态。
            _hidingSelf = true;
            try
            {
                gameObject.SetActive(false);
            }
            finally
            {
                _hidingSelf = false;
            }
            return true;
        }

        /// <summary>换回本体（笑声停、形态实例销毁）。本体在场时恢复显示；没在变身时为空操作。</summary>
        public void Revert()
        {
            Revert(true);
        }

        /// <summary>本体节点被停用（进/退战斗收起立绘、场景切换）时形态不能留在场上。
        /// 变身收尾时本体自己停用自己也会走到这里，那一次跳过（见 <see cref="_hidingSelf"/>）。</summary>
        private void OnDisable()
        {
            if (_hidingSelf)
            {
                return;
            }

            Revert(false); // 不在这里把本体设回激活：停用是场景导演的意图
        }

        private void OnDestroy()
        {
            Revert(false);
        }

        /// <summary>形态驱动报「笑播完并已回正」。</summary>
        private void OnLaughFinished()
        {
            Revert(true);
        }

        /// <summary>收场：停声、销毁形态实例；restoreSelf = 是否把本体设回激活。</summary>
        private void Revert(bool restoreSelf)
        {
            var go = _form;
            _form = null;

            if (go != null)
            {
                var driver = go.GetComponent<CubismCharacterDriver>();

                if (driver != null)
                {
                    driver.LaughFinished -= OnLaughFinished;
                    driver.StopLaugh();
                }

                Object.Destroy(go);
            }

            if (restoreSelf && !gameObject.activeSelf)
            {
                gameObject.SetActive(true);
            }
        }
    }
}
