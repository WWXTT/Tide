using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MonsterRig;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace SyntyModels
{
    /// <summary>
    /// 模型陈列与动画预览（2026-12-09；接替旧方块库的 Tools/YGO模型/5 动画预览——那套随 YGOMonstersRig 退役）：
    /// 把模型库（目录口径见 <see cref="SyntyLibrary"/>）里选中的类别/世界观**一次性**铺进当前场景，动作按钮统一驱动
    /// 全部实例。建筑没有动画，只陈列。
    ///
    /// 实例结构照搬战场（BattleFieldView.CreateUnit）：holder[位姿] → 模型副本[驱动]——holder 承载排布落点与用户拖动，
    /// 根反应（攻击前扑）只改模型根的相对位姿，两者不打架。「复活」「召唤冒出」对人形实例不做动作（2026-12-09 用户定案：
    /// 战场用粒子演出；复活=立即回待机）。
    /// 带翅膀/尾巴的人形实例另有附属程序动画
    /// （<see cref="AppendageSway"/>：自动运行、不参与动作变换）；大体形怪物不拿武器、攻击只播大型生物攻击包的
    /// 手/脚攻击（巨兽套，<see cref="HumanoidAnimTuning.BigMonsterNames"/>）。驱动分流同 CreateUnit：根 Animator 带人形 Avatar +
    /// 控制器 → <see cref="HumanoidUnitAnimator"/>（资源包片段）；其余不挂驱动、只静态陈列（非人形程序动画 2026-12-13 退役）；
    /// 建筑不挂驱动。副本不连 prefab——驱动组件、Animator 属性只落在实例上，不会被「应用」写回资产；调资产请开 prefab 本身。
    ///
    /// 编辑模式驱动：Animator 在 edit mode 不自己播放，每帧由 <see cref="OnEditorUpdate"/> 先 Animator.Update 再 Step 驱动
    /// （与 HumanoidBattleAnimBuilder.SelfCheck 同一套推进口径）。
    /// 「指定状态」直接在 Animator 上播状态表里的某一个（性别专属状态只给对应性别的实例），此时驱动不介入——
    /// 一次性片段播完停在末帧，便于逐个检查全部状态。
    ///
    /// 预览对象挂在专用根下（DontSave：不会存进场景；脚本增删场景对象也不把场景点脏）。「清空」/关窗/进播放模式/
    /// 宿主场景被关掉时销毁。验收口径=数据层（菜单 模型陈列/自检：<see cref="SelfCheck"/>），窗口仅供人眼调参。
    /// </summary>
    public class ModelShowcaseWindow : EditorWindow
    {
        const string MenuRoot = "Tools/Synty模型/模型陈列/";
        const string RootName = "SyntyPreviewRoot_勿存场景";

        /// <summary>排布默认值（米）：生物按站姿身宽留列距（绑定姿势双臂平举最宽 3.5 米，但实例一落地就播待机、
        /// 手臂放下）；建筑按占地兜底上限（BuildingLibraryBuilder.MaxFootprint = 3.53）留列距。</summary>
        const int CreaturePerRow = 20;
        const float CreaturePitch = 3f;
        const float CreatureRowPitch = 4f;
        const int BuildingPerRow = 14;
        const float BuildingPitch = 4f;
        const float BuildingRowPitch = 6f;

        /// <summary>名牌（TMP 世界文字）：36 号字的大写高约 2.6 米，整体缩放按「最长名字不超过列距」算，封顶 LabelMaxScale。</summary>
        const float LabelFontSize = 36f;
        const float LabelMaxScale = 0.2f;
        const float LabelWidthShare = 0.92f;
        const float LabelGap = 0.15f;
        static readonly Color LabelColor = new Color(1f, 0.92f, 0.35f);

        static readonly string[] CategoryLabels =
        {
            "生物全部（人类+怪物）", "人类 Humanoid", "怪物 Monster", "建筑 Building",
        };

        enum LookMode { None = 0, Camera = 1, Nearest = 2 }

        sealed class Entry
        {
            public string Name, PrefabPath, World;
            public SyntyCategory Category;
            public GameObject Holder;        // 承载位姿（=战场的 wrapper）：排布落点 + 用户拖动
            public GameObject Model;         // 模型副本（holder 的子节点，驱动挂它的根上）
            public Animator Animator;        // 人形片段动画实例；建筑与没挂驱动的模型为 null
            public HumanoidUnitAnimator Driver;
            /// <summary>「指定状态」手动播放中：驱动不 Step（不回待机、不插小动作），只推进 Animator。</summary>
            public bool Manual;
            /// <summary>左前臂骨骼与它的绑定位姿（Animator 求值前）——自检用：播待机后手臂应离开平举。</summary>
            public Transform ArmBone;
            public Quaternion BindArm;
            public bool HasBindArm;
            public string Kind => Driver != null ? "人形片段" : "无动画";
        }

        readonly List<Entry> _entries = new List<Entry>();
        Transform _root;
        bool _play = true;
        float _timeScale = 1f;
        int _categoryIndex;      // 0=生物全部，1..=CategoryLabels 序
        int _worldIndex;         // 0=全部世界观，1..=SelectedWorlds 序
        int _perRow = CreaturePerRow;
        float _pitch = CreaturePitch;
        float _rowPitch = CreatureRowPitch;
        Vector3 _rootPos = Vector3.zero;
        bool _labels = true;
        LookMode _lookMode = LookMode.None;
        int _stateIndex;
        string _find = "";
        int _rows;
        double _lastT;
        float _t;
        string _status = "选类别/世界观 → 排布";
        string[] _stateLabels = new string[0];
        List<HumanoidAnimStateRow> _states = new List<HumanoidAnimStateRow>();

        [MenuItem(MenuRoot + "打开陈列与动画预览")]
        public static void Open()
        {
            var w = GetWindow<ModelShowcaseWindow>("模型陈列");
            w.minSize = new Vector2(380f, 600f);
            w.Show();
        }

        [MenuItem(MenuRoot + "自检")]
        public static void MenuSelfCheck() => Debug.Log(SelfCheck());

        void OnEnable()
        {
            _lastT = EditorApplication.timeSinceStartup;
            EditorApplication.update += OnEditorUpdate;
            ReloadStates();
        }

        void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            DestroyPreview();
        }

        // ------------------------------------------------------------------ 每帧推进

        void OnEditorUpdate()
        {
            // 进播放模式/宿主场景被关：DontSave 对象不随场景销毁，这里主动收
            if (EditorApplication.isPlayingOrWillChangePlaymode) { if (_root != null) DestroyPreview("进播放模式：预览对象已清"); return; }
            if (_root != null && (!_root.gameObject.scene.IsValid() || !_root.gameObject.scene.isLoaded))
            { DestroyPreview("宿主场景已关闭：预览对象已清"); return; }
            if (_root == null && _entries.Count > 0) { _entries.Clear(); _status = "预览对象已被删除（可在 Hierarchy 里删根节点）"; }

            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Min(0.1f, (float)(now - _lastT));
            _lastT = now;
            if (!_play || _entries.Count == 0) return;
            float step = dt * _timeScale;
            _t += step;
            for (int i = 0; i < _entries.Count; i++) Tick(_entries[i], _t, step);
            SceneView.RepaintAll();
        }

        /// <summary>推进一帧（界面每帧调；自检直接调）。人形：Animator.Update 之后才 Step——注视是在 Animator
        /// 求值出的姿态上叠加的，顺序不能反。</summary>
        static void Tick(Entry e, float t, float dt)
        {
            if (e.Holder == null) return;
            if (e.Animator != null)
            {
                e.Animator.Update(dt);
                if (!e.Manual && e.Driver != null) e.Driver.Step(dt);
            }
        }

        // ------------------------------------------------------------------ 界面

        void OnGUI()
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                _play = EditorGUILayout.Toggle("播放", _play);
                _timeScale = EditorGUILayout.Slider("时间倍率", _timeScale, 0f, 3f);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("排布（一次性铺进当前场景）", EditorStyles.boldLabel);
            int cat = EditorGUILayout.Popup("类别", _categoryIndex, CategoryLabels);
            if (cat != _categoryIndex) { _categoryIndex = cat; _worldIndex = 0; ApplyLayoutDefaults(); }
            var worlds = SelectedWorlds();
            using (new EditorGUI.DisabledScope(worlds.Count == 0))
            {
                int w = EditorGUILayout.Popup("世界观", Mathf.Clamp(_worldIndex, 0, worlds.Count), WorldLabels(worlds));
                if (w != _worldIndex) _worldIndex = w;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                _perRow = EditorGUILayout.IntField("每行", _perRow);
                _pitch = EditorGUILayout.FloatField("列距", _pitch);
                _rowPitch = EditorGUILayout.FloatField("行距", _rowPitch);
            }
            _rootPos = EditorGUILayout.Vector3Field("落点", _rootPos);
            _labels = EditorGUILayout.Toggle("头顶显示模型名", _labels);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("排布")) LayoutAll(true);
                if (GUILayout.Button("框住阵列")) FrameLayout();
                if (GUILayout.Button("清空")) ClearAll();
            }
            if (!string.IsNullOrEmpty(_status)) EditorGUILayout.HelpBox(_status, MessageType.None);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("动作（统一驱动全部可动实例）", EditorStyles.boldLabel);
            int movable = _entries.Count(IsMovable);
            using (new EditorGUI.DisabledScope(movable == 0))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("呼吸")) PlayAll(MonsterAction.Breath);
                    if (GUILayout.Button("行走")) PlayAll(MonsterAction.Walk);
                    if (GUILayout.Button("暂停")) PlayAll(MonsterAction.Pause);
                }
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("攻击")) PlayAll(MonsterAction.Attack);
                    if (GUILayout.Button("防御")) PlayAll(MonsterAction.Guard);
                    if (GUILayout.Button("受击")) PlayAll(MonsterAction.Hit);
                    if (GUILayout.Button("倒地")) PlayAll(MonsterAction.FallDown);
                    if (GUILayout.Button("复活")) PlayAll(null);
                    if (GUILayout.Button("召唤冒出")) PlayAllSummonPop();
                }
                // 定向受击（2026-12-13）：方位相对每个模型**自己的**朝向（陈列里模型都朝 +Z = 镜头这一侧，左手在画面右边）；
                // 挨完再点「倒地」= 死亡片段沿用同一来向
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("定向受击·正面")) PlayAllHitFrom(Vector3.forward);
                    if (GUILayout.Button("·背后")) PlayAllHitFrom(Vector3.back);
                    if (GUILayout.Button("·左手侧(画面右)")) PlayAllHitFrom(Vector3.left);
                    if (GUILayout.Button("·右手侧(画面左)")) PlayAllHitFrom(Vector3.right);
                }
            }
            if (movable == 0 && _entries.Count > 0)
                EditorGUILayout.HelpBox("建筑没有动画——只陈列，看体型/占地/朝向/材质即可。", MessageType.Info);
            else if (_entries.Any(e => e.Driver != null))
                EditorGUILayout.HelpBox("人形实例：「复活」= 立即回待机，「召唤冒出」不做动作（战场用粒子演出），「防御」= 守卫赴挡的格挡片段（抬手 → 保持 → 收手；点完接着点「受击」= 命中打断）。", MessageType.Info);

            DrawStateSection();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("注视目标", EditorStyles.boldLabel);
            var look = (LookMode)GUILayout.Toolbar((int)_lookMode, new[] { "无", "镜头", "最近邻" });
            if (look != _lookMode) { _lookMode = look; ApplyLookMode(); }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("定位（模型名，支持片段）", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _find = EditorGUILayout.TextField(_find);
                if (GUILayout.Button("选中并框住", GUILayout.Width(92))) Locate();
            }
            DrawSelection();
        }

        void DrawStateSection()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("指定状态（逐个检查状态表；只驱动人形片段实例）", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (_stateLabels.Length == 0) EditorGUILayout.LabelField("状态表为空（先跑 人形战斗动画/1 重建）");
                else
                {
                    int sel = EditorGUILayout.Popup(_stateIndex, _stateLabels);
                    if (sel != _stateIndex) _stateIndex = sel;
                }
                if (GUILayout.Button("重读状态表", GUILayout.Width(88))) ReloadStates();
            }
            bool humanoid = _entries.Any(e => e.Driver != null);
            using (new EditorGUI.DisabledScope(!humanoid || _states.Count == 0))
            {
                if (GUILayout.Button("播放选中状态（播完停末帧；「呼吸」交还驱动）"))
                    PlayState(_states[Mathf.Clamp(_stateIndex, 0, _states.Count - 1)]);
            }
            if (!humanoid && _entries.Count > 0) EditorGUILayout.HelpBox("当前阵列里没有人形片段实例。", MessageType.Info);
        }

        void DrawSelection()
        {
            var sel = Selection.activeGameObject;
            Entry picked = sel != null
                ? _entries.FirstOrDefault(e => e.Holder != null
                    && (sel.transform == e.Holder.transform || sel.transform.IsChildOf(e.Holder.transform)))
                : null;
            if (picked == null) return;
            EditorGUILayout.LabelField("选中：" + picked.Name, EditorStyles.boldLabel);
            EditorGUILayout.LabelField("    " + SyntyLibrary.LabelOf(picked.Category) + " / " + picked.World + " / " + picked.Kind);
            EditorGUILayout.LabelField("    " + Readout(picked));
        }

        static string[] WorldLabels(List<string> worlds)
        {
            var labels = new string[worlds.Count + 1];
            labels[0] = "全部世界观";
            for (int i = 0; i < worlds.Count; i++) labels[i + 1] = worlds[i];
            return labels;
        }

        static bool IsMovable(Entry e) => e.Holder != null && e.Driver != null;

        /// <summary>当前状态读数。指定状态期间驱动不知情（CurrentStateName 停在待机名），改读 Animator 实际所在状态。</summary>
        string Readout(Entry e)
        {
            if (e.Holder == null) return "实例已销毁";
            if (e.Driver != null && e.Animator != null)
            {
                if (e.Manual)
                {
                    // 过渡中读目标态（起播的头 0.1s 当前态还是出发态）
                    var cur = e.Animator.IsInTransition(0) ? e.Animator.GetNextAnimatorStateInfo(0) : e.Animator.GetCurrentAnimatorStateInfo(0);
                    var row = _states.FirstOrDefault(r => Animator.StringToHash(r.name) == cur.shortNameHash);
                    return "指定状态 " + (row != null ? row.name : "hash=" + cur.shortNameHash) + "，片内归一化时间 "
                           + cur.normalizedTime.ToString("F2") + "（一次性片段 ≥1 = 停末帧）";
                }
                return e.Driver.DebugSummary;
            }
            return "无动画";
        }

        // ------------------------------------------------------------------ 选择

        /// <summary>下拉选中的世界观名；null=全部。</summary>
        string SelectedWorld()
        {
            var worlds = SelectedWorlds();
            return _worldIndex > 0 && _worldIndex <= worlds.Count ? worlds[_worldIndex - 1] : null;
        }

        /// <summary>当前类别下有模型的世界观（生物全部 = 三类并集）。</summary>
        List<string> SelectedWorlds()
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            if (_categoryIndex > 0)
            {
                foreach (var w in SyntyLibrary.Worlds(SelectedCategory)) set.Add(w);
            }
            else
            {
                foreach (var c in new[] { SyntyCategory.Human, SyntyCategory.Monster })
                    foreach (var w in SyntyLibrary.Worlds(c)) set.Add(w);
            }
            return new List<string>(set);
        }

        SyntyCategory SelectedCategory => (SyntyCategory)(_categoryIndex - 1); // 仅 _categoryIndex > 0 时有效

        List<string> SelectedDirs()
        {
            string world = SelectedWorld();
            if (_categoryIndex > 0) return SyntyLibrary.ModelDirs(SelectedCategory, world);
            var all = new List<string>();
            foreach (var c in new[] { SyntyCategory.Human, SyntyCategory.Monster })
                all.AddRange(SyntyLibrary.ModelDirs(c, world));
            return all;
        }

        void ApplyLayoutDefaults()
        {
            bool building = _categoryIndex == Array.IndexOf(CategoryLabels, "建筑 Building");
            _perRow = building ? BuildingPerRow : CreaturePerRow;
            _pitch = building ? BuildingPitch : CreaturePitch;
            _rowPitch = building ? BuildingRowPitch : CreatureRowPitch;
        }

        static string GroupKeyOf(string dir)
        {
            SyntyCategory c;
            return (SyntyLibrary.TryGetCategory(dir, out c) ? SyntyLibrary.LabelOf(c) : "?") + "/" + SyntyLibrary.WorldOf(dir);
        }

        // ------------------------------------------------------------------ 排布 / 清空

        static string GuardText()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "中止：编辑器在播放中";
            if (EditorApplication.isCompiling) return "中止：编辑器在编译";
            var scene = SceneManager.GetActiveScene();
            return scene.IsValid() && scene.isLoaded ? null : "中止：没有已加载的活动场景";
        }

        /// <summary>一次性排布：清掉旧陈列，把选中的模型按「类别/世界观」分段铺进当前场景。
        /// frame=true 时把 Scene 视口镜头移到阵列前（自检传 false，不动用户的镜头）。</summary>
        void LayoutAll(bool frame)
        {
            string guard = GuardText();
            if (guard != null) { _status = guard; return; }
            var dirs = SelectedDirs();
            if (dirs.Count == 0) { _status = "这个类别/世界观下没有模型（目录里没有同名 prefab）"; return; }
            DestroyPreview();
            _t = 0f;
            EnsureRoot();
            _perRow = Mathf.Max(1, _perRow);
            _pitch = Mathf.Max(0.5f, _pitch);
            _rowPitch = Mathf.Max(0.5f, _rowPitch);
            int made = 0, missing = 0, humanoid = 0, still = 0, row = 0;
            var problems = new List<string>();
            var labels = new List<TextMeshPro>();
            int i = 0;
            while (i < dirs.Count)
            {
                // 同类别同世界观连排一段，每段从新的一排开始（段内折行）
                string group = GroupKeyOf(dirs[i]);
                int j = i;
                while (j < dirs.Count && GroupKeyOf(dirs[j]) == group) j++;
                for (int k = i; k < j; k++)
                {
                    TextMeshPro label;
                    Entry e = Spawn(dirs[k], row + (k - i) / _perRow, (k - i) % _perRow, _labels, out label, problems);
                    if (e == null) { missing++; continue; }
                    if (label != null) labels.Add(label);
                    made++;
                    if (e.Driver != null) humanoid++;
                    else still++;
                }
                row += (j - i + _perRow - 1) / _perRow;
                i = j;
            }
            _rows = row;
            FitLabels(labels, _pitch);
            ApplyLookMode();
            _status = "排布 " + made + " 个：" + humanoid + " 个走人形片段 / " + still + " 个无动画，"
                      + row + " 排；prefab 缺失 " + missing + (problems.Count > 0 ? "\n" + string.Join("\n", problems.ToArray()) : "");
            if (frame) FrameLayout();
        }

        void EnsureRoot()
        {
            if (_root != null) return;
            var rootGo = new GameObject(RootName);
            rootGo.transform.position = _rootPos;
            rootGo.hideFlags = HideFlags.DontSave; // 子节点随根不入存盘
            _root = rootGo.transform;
        }

        /// <summary>实例化一个模型并挂驱动。label（可为 null）= 名牌；prefab 加载失败时返回 null 并记 problems。</summary>
        Entry Spawn(string dir, int row, int col, bool withLabel, out TextMeshPro label, List<string> problems)
        {
            label = null;
            string name = Path.GetFileName(dir);
            string prefabPath = SyntyLibrary.PrefabPathOf(dir);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) { problems.Add(name + "：prefab 加载失败"); return null; }

            var holder = new GameObject(name);
            holder.transform.SetParent(_root, false);
            holder.hideFlags = HideFlags.DontSave;
            // 居中成列：镜头在 +Z 侧朝 −Z 看，屏幕右方 = 世界 −X，所以列号越大 x 越小（名字顺序 = 从左到右）
            holder.transform.localPosition = new Vector3((_perRow - 1) * 0.5f * _pitch - col * _pitch, 0f, row * _rowPitch);

            // 不动副本的本地变换：建筑变体的根上烘着归一化（底面落原点 + 统一缩放），Instantiate(prefab, parent) 原样保留
            var go = UnityEngine.Object.Instantiate(prefab, holder.transform);
            go.name = name; // 去 (Clone)：驱动按名推断性别/待机套
            SyntyCategory category;
            var e = new Entry
            {
                Name = name, PrefabPath = prefabPath, World = SyntyLibrary.WorldOf(dir), Holder = holder, Model = go,
                Category = SyntyLibrary.TryGetCategory(dir, out category) ? category : SyntyCategory.Human,
            };
            if (category == SyntyCategory.Building)
            {
                // 建筑没有动画：不挂驱动，只陈列
            }
            else if (SyntyLibrary.IsHumanRigged(prefab))
            {
                var an = go.GetComponent<Animator>();
                // 绑定姿势读数（求值前）：按 Avatar 的人形骨名在层级里找左前臂——此时还没 Rebind，GetBoneTransform 取不到
                string armName = HumanBoneName(an.avatar, HumanBodyBones.LeftLowerArm);
                var arm = armName != null ? go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == armName) : null;
                if (arm != null) { e.ArmBone = arm; e.BindArm = arm.localRotation; e.HasBindArm = true; }
                an.enabled = true;
                an.Rebind(); // 编辑模式没经过 OnEnable：先绑定骨骼，Animator.Play/Update 才可用
                var drv = go.AddComponent<HumanoidUnitAnimator>();
                drv.Play(MonsterAction.Breath); // 编辑模式不跑 OnEnable：经 Play 触发就绪 + 起播待机（随机相位）
                an.Update(0f);                 // 立刻求值一帧，不停在绑定姿势
                e.Animator = an;
                e.Driver = drv;
            }
            else
            {
                // 无人机形骨架：不挂驱动、只静态陈列（非人形程序动画 2026-12-13 退役）
            }
            if (withLabel) label = CreateLabel(holder, name, TopOf(holder) - holder.transform.position.y + LabelGap);
            _entries.Add(e);
            return e;
        }

        /// <summary>Avatar 里某个人形骨对应的骨骼节点名；没有该骨返回 null。</summary>
        static string HumanBoneName(Avatar avatar, HumanBodyBones bone)
        {
            if (avatar == null || !avatar.isHuman) return null;
            foreach (var h in avatar.humanDescription.human)
                if (h.humanName == bone.ToString()) return h.boneName;
            return null;
        }

        /// <summary>holder 下看得见的网格顶高（世界系；粒子不算）——名牌落点。</summary>
        static float TopOf(GameObject holder)
        {
            float top = float.NaN;
            foreach (var r in holder.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                var b = r.bounds;
                if (float.IsNaN(b.size.x) || float.IsInfinity(b.size.x) || b.size.sqrMagnitude < 1e-10f) continue;
                top = float.IsNaN(top) ? b.max.y : Mathf.Max(top, b.max.y);
            }
            return float.IsNaN(top) ? holder.transform.position.y + 2f : top;
        }

        /// <summary>名牌：TMP 世界文字正面朝 −Z、沿 +X 阅读；阵列面向 +Z、镜头在 +Z 侧朝 −Z 看——绕 Y 转 180°
        /// 才正对镜头且不镜像（实测：转 180° 后首字符落在观看者左侧）。</summary>
        static TextMeshPro CreateLabel(GameObject holder, string text, float localTop)
        {
            var go = new GameObject("label");
            go.transform.SetParent(holder.transform, false);
            go.transform.localPosition = new Vector3(0f, localTop, 0f);
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            go.hideFlags = HideFlags.DontSave | HideFlags.NotEditable; // 可看、随 holder 走，但不可选中/编辑
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = text;
            tmp.fontSize = LabelFontSize;
            tmp.alignment = TextAlignmentOptions.Bottom; // 水平居中、底边贴落点
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.color = LabelColor;
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.shadowCastingMode = ShadowCastingMode.Off;
            return tmp;
        }

        /// <summary>名牌统一缩放：让最长的一个名字占到列距的 LabelWidthShare，封顶 LabelMaxScale（短名字的阵列字号更大）。</summary>
        static void FitLabels(List<TextMeshPro> labels, float pitch)
        {
            if (labels.Count == 0) return;
            float widest = 0f;
            foreach (var l in labels)
            {
                if (l == null) continue;
                l.ForceMeshUpdate(true, true);
                widest = Mathf.Max(widest, l.preferredWidth);
            }
            float scale = widest > 0f ? Mathf.Min(LabelMaxScale, LabelWidthShare * pitch / widest) : LabelMaxScale;
            foreach (var l in labels) if (l != null) l.transform.localScale = Vector3.one * scale;
        }

        /// <summary>Scene 视口框住阵列：取景范围按排布几何算（不看渲染包围盒——个别模型渲染器飘在原点外几十米，
        /// 用包围盒会把镜头拉飞）。镜头放到 +Z 侧朝 −Z 略俯视 = 正对模型正面。</summary>
        void FrameLayout()
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null || _root == null) return;
            float w = Mathf.Max(1f, _perRow * _pitch), d = Mathf.Max(1f, _rows * _rowPitch);
            var b = new Bounds(_root.position + new Vector3(0f, 1.5f, d * 0.5f), new Vector3(w, 4f, d + _rowPitch));
            view.Frame(b, true); // 定取景大小与视点
            view.LookAt(b.center, Quaternion.Euler(14f, 180f, 0f), view.size, view.orthographic, true); // 只定朝向
        }

        void ClearAll()
        {
            string guard = GuardText();
            if (guard != null) { _status = guard; return; }
            DestroyPreview("已清空");
        }

        void DestroyPreview(string status = null)
        {
            // 先断开实例引用再销毁根：OnDisable（把骨骼写回 rest）逐个跑，不依赖 _entries 的次序
            _entries.Clear();
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root.gameObject);
            _root = null;
            if (status != null) _status = status;
        }

        // ------------------------------------------------------------------ 动作

        /// <summary>统一驱动（与旧预览窗的动作按钮同义）。action=null = 复活。任何驱动动作都结束「指定状态」。</summary>
        void PlayAll(MonsterAction? action)
        {
            foreach (var e in _entries)
            {
                if (!IsMovable(e)) continue;
                e.Manual = false;
                if (action == null) e.Driver.Revive();
                else e.Driver.Play(action.Value);
            }
        }

        void PlayAllSummonPop()
        {
            foreach (var e in _entries)
            {
                if (!IsMovable(e)) continue;
                e.Driver.PlaySummonPop();
            }
        }

        /// <summary>定向受击（2026-12-13 用户定案：按攻击者相对受击者的方位播不同方向的受击）：localFrom = 来向相对各实例
        /// 自身朝向的方向，来向点 = 该方向两米处（世界坐标，驱动自己换算到本地）。紧接着的「倒地」沿用这一来向
        ///（来向记忆 HumanoidAnimTuning.DeathBlowMemorySeconds 内有效）。</summary>
        void PlayAllHitFrom(Vector3 localFrom)
        {
            foreach (var e in _entries)
            {
                if (!IsMovable(e)) continue;
                e.Manual = false;
                e.Driver.PlayHitFrom(e.Driver.transform.TransformPoint(localFrom * 2f + Vector3.up * 0.5f));
            }
        }

        /// <summary>状态表里的一个状态播到全部人形片段实例上（性别专属状态只给对应性别的实例；其余实例回待机）。
        /// 起始偏移换算同驱动器 OffsetArg（FixedTime 版实参 = 片段归一化偏移 × 片长 ÷ 倍速）。</summary>
        void PlayState(HumanoidAnimStateRow row)
        {
            if (row == null || string.IsNullOrEmpty(row.name)) return;
            int hash = Animator.StringToHash(row.name);
            float speed = row.speed > 0f ? row.speed : 1f;
            float offset = Mathf.Clamp01(row.offset) * (row.len > 0f ? row.len / speed : 0f);
            int hit = 0;
            foreach (var e in _entries)
            {
                if (e.Driver == null || e.Animator == null) continue;
                e.Manual = true;
                e.Driver.Revive(); // 先复位：清掉倒地/暂停/一次性动作并回待机（倒地中 Play(Breath) 不生效）
                e.Animator.speed = 1f;
                if (string.IsNullOrEmpty(row.style) || row.style == e.Driver.Style)
                {
                    e.Animator.CrossFadeInFixedTime(hash, 0.1f, 0, offset);
                    hit++;
                }
            }
            _status = "指定状态 " + row.name + "：" + hit + "/" + _entries.Count(x => x.Driver != null)
                      + " 个人形实例在播（性别不符的回待机）";
        }

        void ApplyLookMode()
        {
            foreach (var e in _entries)
            {
                Entry self = e;
                switch (_lookMode)
                {
                    case LookMode.Camera:
                        SetLook(e, () =>
                        {
                            var view = SceneView.lastActiveSceneView;
                            return view != null ? view.camera.transform.position : (Vector3?)null;
                        });
                        break;
                    case LookMode.Nearest:
                        SetLook(e, () =>
                        {
                            if (self.Holder == null) return null;
                            Vector3? best = null;
                            float bestSqr = float.MaxValue;
                            foreach (var o in _entries)
                            {
                                if (o == self || o.Holder == null) continue;
                                float sqr = (o.Holder.transform.position - self.Holder.transform.position).sqrMagnitude;
                                if (sqr < bestSqr) { bestSqr = sqr; best = o.Holder.transform.position + Vector3.up * 1.5f; }
                            }
                            return best;
                        });
                        break;
                    default:
                        SetLook(e, null);
                        break;
                }
            }
        }

        static void SetLook(Entry e, Func<Vector3?> supplier)
        {
            if (!IsMovable(e)) return;
            e.Driver.SetLookTarget(supplier);
        }

        void Locate()
        {
            string key = (_find ?? "").Trim();
            if (key.Length == 0) return;
            Entry hit = _entries.FirstOrDefault(e => e.Holder != null && string.Equals(e.Name, key, StringComparison.OrdinalIgnoreCase))
                       ?? _entries.FirstOrDefault(e => e.Holder != null && e.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
            if (hit == null) { _status = "阵列里没有名字含「" + key + "」的实例（先排布）"; return; }
            Selection.activeGameObject = hit.Holder;
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(hit.PrefabPath)); // Project 窗口里点到资产
            if (SceneView.lastActiveSceneView != null) SceneView.lastActiveSceneView.FrameSelected();
            _status = "已定位：" + hit.Name + "（" + SyntyLibrary.LabelOf(hit.Category) + " / " + hit.World + "）";
        }

        void ReloadStates()
        {
            HumanoidAnimTable.Reload();
            _states = HumanoidAnimTable.States.ToList();
            _stateLabels = _states.Select(r => r.name + "（" + r.len.ToString("F2") + "s ×" + (r.speed > 0f ? r.speed : 1f).ToString("F2")
                                                + (string.IsNullOrEmpty(r.style) ? "" : " 仅" + r.style) + "）").ToArray();
            _stateIndex = Mathf.Clamp(_stateIndex, 0, Mathf.Max(0, _stateLabels.Length - 1));
        }

        // ------------------------------------------------------------------ 读数 / 自检

        /// <summary>逐实例读数（MCP/命令行对账用）：模型名、类别/世界观、驱动、当前状态与动作。</summary>
        public string Report()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("实例 ").Append(_entries.Count).Append("，根=").Append(_root != null ? _root.name : "无").Append('\n');
            foreach (var e in _entries)
                sb.Append(e.Name).Append('\t').Append(SyntyLibrary.LabelOf(e.Category)).Append('/').Append(e.World)
                  .Append('\t').Append(e.Kind).Append('\t').Append(Readout(e)).Append('\n');
            return sb.ToString();
        }

        /// <summary>程序化入口（MCP/命令行对账用）：打开窗口并立即排布。categoryIndex 同界面下拉（0=生物全部，
        /// 1..=类别序），worldIndex 0=全部世界观。返回窗口实例。</summary>
        public static ModelShowcaseWindow ShowAndLayout(int categoryIndex, int worldIndex = 0)
        {
            var w = GetWindow<ModelShowcaseWindow>("模型陈列");
            w.minSize = new Vector2(380f, 600f);
            w.Show();
            w._categoryIndex = Mathf.Clamp(categoryIndex, 0, CategoryLabels.Length - 1);
            w._worldIndex = Mathf.Max(0, worldIndex);
            w.ApplyLayoutDefaults();
            w.LayoutAll(true);
            return w;
        }

        /// <summary>数据层自检（不截图、不依赖人眼）：在当前场景里真排布、真推进，断言——
        /// ① 生物全部：实例数 = 目录数；驱动分流数 = 按骨架判定数；落点成行列无重位；专用根 DontSave；名牌朝向与缩放
        /// ② 人形实例播待机后离开绑定姿势、停在 Idle_ 态；holder 位姿不被驱动改写
        /// ③ 攻击 → Attack_ 态，播完回待机（弓/法杖 = 持握站立，2026-12-09 晚用户定案：不进 Attack_ 态、停在待机）；受击 → Hit_ 态；倒地 → Death_ 态定格；复活 → 一帧后已在待机（不做复活动作）；
        ///    防御 → Guard_ 态、到编舞命中时点前仍在防御态、受击打断后回待机（2026-12-13 守卫赴挡改播防御片段）；
        ///    召唤冒出 → 人形模型根位姿 1s 内不变（不做动作）；翅膀/尾巴 → 带这类部件的实例全部识别到、待机时都在动；
        ///    定向受击/倒地 → 四个来向各打一遍，受击与紧跟的倒地都只出该来向的片段（2026-12-13）
        /// ④ 指定状态：人形实例的 Animator 落在指定状态上，推进 2s 仍停在该状态（驱动不介入）
        /// ⑤ 注视：看右前/左前两种目标，头骨朝向差 &gt; 3°
        /// ⑥ 建筑：实例数 = 目录数、无驱动、变体根变换（烘好的归一化）原样保留
        /// ⑦ 清场：专用根与实例全部销毁，场景脏/净状态与自检前一致。返回报告（[PASS]/[FAIL] 逐条）。</summary>
        public static string SelfCheck()
        {
            const string head = "[模型陈列自检]\n";
            string guard = GuardText();
            if (guard != null) return head + "  " + guard + "\n";
            var sb = new System.Text.StringBuilder(head);
            int fails = 0;
            Action<bool, string> check = (ok, line) =>
            {
                if (!ok) fails++;
                sb.Append(ok ? "  [PASS] " : "  [FAIL] ").Append(line).Append('\n');
            };

            var scene = SceneManager.GetActiveScene();
            bool wasDirty = scene.isDirty;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var w = CreateInstance<ModelShowcaseWindow>(); // 不 Show：只借它的排布/驱动逻辑
            const float dt = 1f / 60f;
            Action<int, List<Entry>> advance = (n, subset) =>
            {
                for (int i = 0; i < n; i++)
                {
                    w._t += dt;
                    foreach (var e in subset) Tick(e, w._t, dt);
                }
            };
            Func<Entry, bool> atIdle = e => !e.Animator.IsInTransition(0)
                && e.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(e.Driver.CurrentStateName)
                && e.Driver.CurrentStateName.StartsWith("Idle_", StringComparison.Ordinal);
            Func<Entry, int, bool> atState = (e, hash) => (e.Animator.IsInTransition(0)
                ? e.Animator.GetNextAnimatorStateInfo(0) : e.Animator.GetCurrentAnimatorStateInfo(0)).shortNameHash == hash;
            try
            {
                // ① 生物全部
                var creatureDirs = SyntyLibrary.CreatureModelDirs();
                w._categoryIndex = 0;
                w.ApplyLayoutDefaults();
                w.LayoutAll(false);
                var humans = w._entries.Where(x => x.Driver != null).ToList();
                int expectHuman = creatureDirs.Count(d => SyntyLibrary.IsHumanRigged(AssetDatabase.LoadAssetAtPath<GameObject>(SyntyLibrary.PrefabPathOf(d))));
                check(creatureDirs.Count > 0 && w._entries.Count == creatureDirs.Count,
                    "① 生物全部：实例 " + w._entries.Count + " = 目录 " + creatureDirs.Count + "，" + w._rows + " 排");
                check(humans.Count == expectHuman,
                    "① 驱动分流：人形片段 " + humans.Count + "（按骨架判定 " + expectHuman + "）；其余 " + (w._entries.Count - humans.Count) + " 个不挂驱动（同 CreateUnit 口径）");
                var cells = new HashSet<long>();
                bool gridOk = true, holderIntact = true;
                var holderPose = new Dictionary<Entry, Vector3>();
                foreach (var e in w._entries)
                {
                    Vector3 p = e.Holder.transform.localPosition;
                    holderPose[e] = p;
                    // 居中成列：x = (每行−1)/2×列距 − 列号×列距 → x/列距 − (每行−1)/2 = −列号（整数；每行偶数时偏移半格）
                    float cx = p.x / w._pitch - (w._perRow - 1) * 0.5f;
                    if (Mathf.Abs(cx - Mathf.Round(cx)) > 1e-3f || Mathf.Abs(p.y) > 1e-5f
                        || Mathf.Abs(p.z / w._rowPitch - Mathf.Round(p.z / w._rowPitch)) > 1e-3f) gridOk = false;
                    if (!cells.Add(Mathf.RoundToInt(cx) * 100000L + Mathf.RoundToInt(p.z / w._rowPitch))) gridOk = false;
                }
                check(gridOk && w._root != null && (w._root.gameObject.hideFlags & HideFlags.DontSave) != 0,
                    "① 落点成行列、无重位，专用根 " + (w._root != null ? w._root.name + "（DontSave）" : "缺失"));
                var allLabels = w._root != null ? w._root.GetComponentsInChildren<TextMeshPro>(true) : new TextMeshPro[0];
                float widest = allLabels.Length > 0 ? allLabels.Max(l => l.preferredWidth * l.transform.localScale.x) : 0f;
                check(allLabels.Length == w._entries.Count && allLabels.All(l => l.text.Length > 0 && Mathf.Abs(l.transform.localEulerAngles.y - 180f) < 0.01f && l.transform.localScale.x > 0f)
                          && widest <= LabelWidthShare * w._pitch + 1e-3f,
                    "① 名牌 " + allLabels.Length + " 个：文字已填、朝向 +Z 阵列、最宽 " + widest.ToString("F2") + " 米 ≤ 列距×" + LabelWidthShare);

                // ② 待机
                advance(20, w._entries); // 0.33s：待机过渡 0.25s 走完
                int leftBind = 0, armed = 0, atIdleCount = 0; string notIdle = "";
                foreach (var e in humans)
                {
                    if (!e.HasBindArm || e.ArmBone == null) continue;
                    armed++;
                    if (Quaternion.Angle(e.BindArm, e.ArmBone.localRotation) > 3f) leftBind++;
                    if (atIdle(e)) atIdleCount++;
                    else if (notIdle.Length == 0) notIdle = e.Name + "→" + e.Driver.CurrentStateName;
                }
                check(armed == humans.Count && leftBind == armed && atIdleCount == humans.Count,
                    "② 人形实例 " + humans.Count + " 个播待机：离开绑定姿势 " + leftBind + "，停在 Idle_ 态 " + atIdleCount
                    + (notIdle.Length > 0 ? "（例：" + notIdle + "）" : ""));

                // ③ 一次性动作
                w.PlayAll(MonsterAction.Attack);
                advance(3, w._entries);
                // 持握攻击（弓/法杖，2026-12-09 晚用户定案：攻击不播片段、原地持握站立，攻击表现交给粒子）：这批不进 Attack_ 态
                var holders = humans.Where(e => e.Driver.HoldsWhenAttacking).ToList();
                var strikers = humans.Where(e => !e.Driver.HoldsWhenAttacking).ToList();
                int attacking = strikers.Count(e => e.Driver.CurrentStateName.StartsWith("Attack_", StringComparison.Ordinal) && atState(e, Animator.StringToHash(e.Driver.CurrentStateName)));
                int holding = holders.Count(atIdle);
                int frames = 0;
                while (frames < 240 && !humans.All(atIdle)) { advance(1, w._entries); frames++; }
                check(attacking == strikers.Count && holding == holders.Count && humans.All(atIdle),
                    "③ 攻击：" + attacking + "/" + strikers.Count + " 个进入 Attack_ 态，" + (frames * dt).ToString("F2") + "s 后全部回到待机；持握站立（弓/法杖）"
                    + holding + "/" + holders.Count + " 个停在待机");
                w.PlayAll(MonsterAction.Hit);
                advance(3, w._entries);
                int hitting = humans.Count(e => e.Driver.CurrentStateName.StartsWith("Hit_", StringComparison.Ordinal) && atState(e, Animator.StringToHash(e.Driver.CurrentStateName)));
                frames = 0;
                while (frames < 120 && !humans.All(atIdle)) { advance(1, w._entries); frames++; }
                check(hitting == humans.Count && humans.All(atIdle),
                    "③ 受击：" + hitting + "/" + humans.Count + " 个进入 Hit_ 态，" + (frames * dt).ToString("F2") + "s 后全部回到待机");
                // 防御（2026-12-13 守卫赴挡改播防御片段）：进 Guard_ 态；编舞的命中时点（赴挡就位窗口 0.9s + 命中提前量 0.25s）
                // 之前仍在防御态；随后受击打断、回待机。保持段罩不罩得住命中时点由生成工具自检 ⑪ 按片段实测把关
                w.PlayAll(MonsterAction.Guard);
                advance(3, w._entries);
                int guarding = humans.Count(e => e.Driver.CurrentStateName.StartsWith("Guard_", StringComparison.Ordinal) && atState(e, Animator.StringToHash(e.Driver.CurrentStateName)));
                advance(Mathf.Max(0, Mathf.CeilToInt(1.1f / dt)) - 3, w._entries);
                int stillGuarding = humans.Count(e => e.Driver.CurrentStateName.StartsWith("Guard_", StringComparison.Ordinal) && atState(e, Animator.StringToHash(e.Driver.CurrentStateName)));
                w.PlayAll(MonsterAction.Hit);
                advance(3, w._entries);
                int guardHit = humans.Count(e => e.Driver.CurrentStateName.StartsWith("Hit_", StringComparison.Ordinal) && atState(e, Animator.StringToHash(e.Driver.CurrentStateName)));
                frames = 0;
                while (frames < 120 && !humans.All(atIdle)) { advance(1, w._entries); frames++; }
                check(guarding == humans.Count && stillGuarding == humans.Count && guardHit == humans.Count && humans.All(atIdle),
                    "③ 防御：" + guarding + "/" + humans.Count + " 个进入 Guard_ 态，推进到 1.1s（编舞命中时点之前）仍在防御态 " + stillGuarding
                    + "，随后受击 " + guardHit + " 个进入 Hit_ 态打断防御，" + (frames * dt).ToString("F2") + "s 后全部回到待机");
                w.PlayAll(MonsterAction.FallDown);
                advance(100, w._entries); // 1.67s：死亡实播 ≤ 1.1s（HumanoidAnimTuning.DeathClipSeconds）
                int dead = humans.Count(e => e.Driver.Fallen && e.Driver.CurrentStateName.StartsWith("Death_", StringComparison.Ordinal)
                    && e.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(e.Driver.CurrentStateName)
                    && e.Animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f);
                check(dead == humans.Count, "③ 倒地：" + dead + "/" + humans.Count + " 个停在 Death_ 态片尾（没循环、没回待机）");
                // 复活不做动作（2026-12-09 用户定案）：Animator.Play 立切，一帧求值后就该停在待机，没有过渡
                w.PlayAll(null);
                advance(1, w._entries);
                check(humans.All(e => !e.Driver.Fallen) && humans.All(atIdle),
                    "③ 复活：全部" + humans.Count + " 个一帧后即解除倒地并停在待机（不做复活动作：无过渡）");

                // 定向受击/倒地（2026-12-13）：来向相对各实例自身朝向——四个方位各打 3 遍，受击与紧跟的倒地都只出该来向的片段
                var hitDirs = new[]
                {
                    Tuple.Create(Vector3.forward, HitSide.Front, "正面"), Tuple.Create(Vector3.right, HitSide.Right, "右手侧"),
                    Tuple.Create(Vector3.back, HitSide.Back, "背后"), Tuple.Create(Vector3.left, HitSide.Left, "左手侧"),
                };
                int dirWrong = 0, dirPlays = 0; string dirBad = "";
                foreach (var d in hitDirs)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        foreach (var e in humans)
                        {
                            e.Driver.PlayHitFrom(e.Driver.transform.TransformPoint(d.Item1 * 2f + Vector3.up * 0.5f));
                            string hitFrom = e.Driver.CurrentStateName;
                            e.Driver.Play(MonsterAction.FallDown); // 倒地沿用这一击的来向
                            dirPlays++;
                            if (!hitFrom.StartsWith("Hit_", StringComparison.Ordinal) || HumanoidAnimTuning.BlowSideOf(hitFrom) != d.Item2
                                || HumanoidAnimTuning.BlowSideOf(e.Driver.CurrentStateName) != d.Item2)
                            {
                                dirWrong++;
                                if (dirBad.Length == 0) dirBad = "（例：" + e.Name + " 从" + d.Item3 + "挨打 → 受击 " + hitFrom + "、倒地 " + e.Driver.CurrentStateName + "）";
                            }
                            e.Driver.Revive();
                        }
                    }
                }
                advance(2, w._entries);
                check(dirPlays == humans.Count * 12 && dirWrong == 0 && humans.All(e => !e.Driver.Fallen) && humans.All(atIdle),
                    "③ 定向受击/倒地：四个方位各打 3 遍，" + humans.Count + " 个人形实例的受击与紧跟的倒地共 " + dirPlays + " 次全部出该来向的片段（错选 "
                    + dirWrong + "）" + dirBad + "；之后复活全部回待机");

                // 召唤冒出：人形不做动作（2026-12-09 用户定案，战场用粒子演出）——1s 内模型根的相对位姿不得变化
                var restPos = humans.ToDictionary(e => e, e => e.Model.transform.localPosition);
                var restScale = humans.ToDictionary(e => e, e => e.Model.transform.localScale);
                w.PlayAllSummonPop();
                advance(60, w._entries);
                int moved = humans.Count(e => (e.Model.transform.localPosition - restPos[e]).magnitude > 1e-5f
                    || (e.Model.transform.localScale - restScale[e]).magnitude > 1e-5f);
                check(humans.Count > 0 && moved == 0,
                    "③ 召唤冒出：人形 " + humans.Count + " 个不做动作（1s 内模型根位置/缩放有变化的 " + moved + " 个）");

                // 翅膀/尾巴的附属程序动画（2026-12-09 用户定案：自动运行、不参与动作变换）：带这类部件的实例全部识别到、待机时都在动
                var appEntries = w._entries.Where(x => x.Driver != null && x.Driver.Appendage != null).ToList();
                var appNames = appEntries.Select(x => x.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
                var expectApp = new[]
                {
                    "SM_Chr_Cat_01", "SM_Chr_Demon_01_DarkFantasy", "SM_Chr_Demon_01_HorrorMansion", "SM_Chr_Fairy_01", "SM_Chr_Gargoyle_01",
                    "SM_Chr_Kaiju_01", "SM_Chr_Kaiju_02", "SM_Chr_Kaiju_03", "SM_Chr_Kaiju_04", "SM_Chr_MurderKitten_01",
                }.OrderBy(n => n, StringComparer.Ordinal).ToList();
                var appRot = appEntries.ToDictionary(x => x, x => x.Driver.Appendage.Pieces.Select(p => p.Node.localRotation).ToList());
                advance(60, w._entries);
                int appMoving = appEntries.Count(x =>
                {
                    var ps = x.Driver.Appendage.Pieces;
                    for (int i = 0; i < ps.Count; i++) if (Quaternion.Angle(appRot[x][i], ps[i].Node.localRotation) > 0.05f) return true;
                    return false;
                });
                int appMismatch = appNames.Except(expectApp).Count() + expectApp.Except(appNames).Count();
                check(appMismatch == 0 && appMoving == appEntries.Count,
                    "③ 翅膀/尾巴程序动画：识别到 " + appEntries.Count + " 个实例（与名单不符 " + appMismatch + "），待机 1s 内在动 " + appMoving + "/" + appEntries.Count
                    + (appEntries.Count > 0 ? "，例：" + appEntries[0].Name + " → " + appEntries[0].Driver.AppendageSummary : ""));

                // ④ 指定状态
                var row = w._states.FirstOrDefault(r => r.name.StartsWith("Attack_", StringComparison.Ordinal) && string.IsNullOrEmpty(r.style));
                if (row == null) check(false, "④ 状态表里没有不分性别的攻击状态");
                else
                {
                    int hash = Animator.StringToHash(row.name);
                    w.PlayState(row);
                    advance(2, w._entries);
                    int onState = humans.Count(e => e.Manual && atState(e, hash));
                    advance(120, w._entries);
                    int held = humans.Count(e => atState(e, hash));
                    check(onState == humans.Count && held == humans.Count,
                        "④ 指定状态 " + row.name + "：" + onState + "/" + humans.Count + " 个起播，推进 2s 后 " + held + " 个仍停在该状态");
                }
                w.PlayAll(MonsterAction.Breath);
                advance(30, w._entries);
                check(humans.All(e => !e.Manual) && humans.All(atIdle), "④ 「呼吸」交还驱动：全部回待机");

                // ⑤ 注视（抽样 1/4：右前 vs 左前，头骨朝向差）
                var lookSample = humans.Where((x, i) => i % 4 == 0).ToList();
                Action<Vector3> lookAll = offset =>
                {
                    foreach (var e in lookSample)
                    {
                        Vector3 target = e.Holder.transform.TransformPoint(offset);
                        e.Driver.SetLookTarget(() => target);
                    }
                };
                lookAll(new Vector3(3f, 1.5f, 2f));
                advance(90, lookSample);
                var poseRight = lookSample.Select(e => e.Animator.GetBoneTransform(HumanBodyBones.Head).localRotation).ToList();
                lookAll(new Vector3(-3f, 1.5f, 2f));
                advance(90, lookSample);
                int turned = 0; float minSwing = 999f;
                for (int i = 0; i < lookSample.Count; i++)
                {
                    var headBone = lookSample[i].Animator.GetBoneTransform(HumanBodyBones.Head);
                    float swing = Quaternion.Angle(poseRight[i], headBone.localRotation);
                    if (swing > 3f) turned++;
                    if (swing < minSwing) minSwing = swing;
                }
                check(lookSample.Count > 0 && turned == lookSample.Count,
                    "⑤ 注视：" + lookSample.Count + " 个抽样，看右前/左前两种目标头骨朝向差 > 3° 的 " + turned + " 个（最小差 " + minSwing.ToString("F1") + "°）");
                foreach (var e in lookSample) e.Driver.SetLookTarget(null);
                advance(60, lookSample);
                holderIntact = w._entries.All(e => (e.Holder.transform.localPosition - holderPose[e]).sqrMagnitude < 1e-10f);
                check(holderIntact, "② 推进全程 holder 位姿不被驱动改写（驱动只碰模型根，同战场 wrapper 口径）");

                // ⑥ 建筑
                var buildingDirs = SyntyLibrary.ModelDirs(SyntyCategory.Building);
                w._categoryIndex = Array.IndexOf(CategoryLabels, "建筑 Building");
                w.ApplyLayoutDefaults();
                w.LayoutAll(false);
                int keepTrs = 0;
                foreach (var e in w._entries)
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(e.PrefabPath);
                    var t = e.Model.transform;
                    if ((t.localPosition - asset.transform.localPosition).sqrMagnitude < 1e-10f
                        && (t.localScale - asset.transform.localScale).sqrMagnitude < 1e-10f
                        && Quaternion.Angle(t.localRotation, asset.transform.localRotation) < 0.01f) keepTrs++;
                }
                check(buildingDirs.Count > 0 && w._entries.Count == buildingDirs.Count && w._pitch == BuildingPitch,
                    "⑥ 建筑：实例 " + w._entries.Count + " = 目录 " + buildingDirs.Count + "，列距 " + w._pitch + "，" + w._rows + " 排");
                check(keepTrs == w._entries.Count && w._entries.All(e => e.Driver == null && e.Animator == null),
                    "⑥ 建筑无驱动；变体根变换（烘好的归一化）原样保留 " + keepTrs + "/" + w._entries.Count);
            }
            catch (Exception ex)
            {
                fails++;
                sb.Append("  [FAIL] 自检异常 ").Append(ex).Append('\n');
            }
            finally
            {
                w.DestroyPreview();
                try { w.Close(); } // OnDisable → DestroyPreview（真实关窗路径）
                catch (Exception) { UnityEngine.Object.DestroyImmediate(w); }
            }

            // ⑦ 清场
            check(w._root == null && w._entries.Count == 0 && !scene.GetRootGameObjects().Any(g => g.name == RootName)
                      && scene.isDirty == wasDirty,
                "⑦ 清场：专用根与实例全部销毁，场景脏/净状态与自检前一致（" + (wasDirty ? "已修改" : "未修改") + "）");
            sb.Insert(head.Length, fails == 0 ? "  结论：全部通过\n" : "  结论：" + fails + " 项未通过\n");
            sb.Append("  耗时 ").Append(sw.ElapsedMilliseconds).Append(" ms");
            return sb.ToString();
        }
    }
}
