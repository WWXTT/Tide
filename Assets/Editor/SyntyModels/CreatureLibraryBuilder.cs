using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MonsterRig;
using UnityEditor;
using UnityEngine;

namespace SyntyModels
{
    /// <summary>
    /// 生物模型库的归一化工具（2026-12-09 人形验收批）：武器握点统一、非 URP 材质修复，外加数据层自检。
    /// 对象 = <see cref="SyntyLibrary.CreatureModelDirs"/>（人类 / 怪物）。
    ///
    /// 武器握点：带武器的模型在右手骨 Hand_R 下挂着一个 Weapon 实例。原导入管线按武器长短分别算握点
    /// （短柄贴柄尾 / 长柄握 60% 处 / 双头剑握中点），2026-12-09 用户定案全系列统一——相对 Hand_R 的本地位置
    /// <see cref="WeaponLocalPosition"/>、本地欧拉角 <see cref="WeaponLocalEuler"/>。
    ///
    /// 材质：包里 Materials/Alts 的 Built-in Standard 材质在 URP 下渲染成粉色。修法同结界建筑
    /// （BuildingLibraryBuilder）——变体渲染器的材质槽改指 URP Lit 副本（&lt;原名&gt;_URP.mat，目录
    /// BuildingLibraryBuilder.MaterialDir；已有则复用，同一材质全库只留一份副本）。只处理工程内 Assets/ 下的
    /// 材质；非活动渲染器上的空槽（Unity 默认材质）不渲染，不动，自检里只计数。
    ///
    /// 大体形怪物去武器（2026-12-09 用户定案：大体形的怪物去掉武器、攻击换成非剑类——攻击那一半在
    /// HumanoidBattleAnimBuilder / HumanoidUnitAnimator 的攻击池里）：名单 = HumanoidAnimTuning.BigMonsterNames，
    /// 这里把名单里模型右手骨下的 Weapon 整个删掉。去完武器 = 手上没武器 = 运行时认成「拳脚」。
    ///
    /// 换弓（2026-12-09 用户定案「攻击动作要和武器相符」：弓手 = 猎手 + 废土客）：名单 <see cref="BowAssignments"/>
    /// 里的模型删掉右手原武器，在左手骨 Hand_L 下挂弓。节点也叫 Weapon——运行时驱动与这里的工具都按
    /// HumanoidAnimTuning.WeaponNodeName 找武器、按节点下的网格名认种类（带 bow = 弓）；弓体是一个网格，
    /// 弦是它下面的一个子节点。弓的本地位姿 <see cref="BowLocalPosition"/> / <see cref="BowLocalEuler"/> 取自
    /// Synty 弓包的动画骨架（见字段注释），自检在持弓待机下读位姿（弓手攻击不播片段——2026-12-09 晚用户定案：
    /// 弓/法杖攻击都是原地转向目标、保持持握站立，攻击表现交给粒子效果）。弓的源模型与材质在
    /// Sources/BowCombat/AnimationBowCombat/（材质同上转 URP Lit 副本）。
    ///
    /// 整包入库（2026-12-09 Fantasy Rivals）：清单 <see cref="FantasyRivalsPlan"/> 驱动，把源角色 prefab 做成库内变体——
    /// 摘掉同 prefab 里别的角色的网格节点、按清单在右手挂武器、Animator 指到战斗控制器（见 <see cref="ImportPack"/>）。
    ///
    /// 卡面立绘是烘好的图，握点/去武器/换弓都不影响它；换过武器的模型要重出立绘（菜单 12/13 从隔离工程的输出目录拷入，
    /// 导入设置对齐库里生物立绘）。菜单 14 刷新模型名单 _manifest.txt（prefab+同名 png 齐全才进名单）。
    ///
    /// 菜单：1/2 武器握点（干跑/执行）→ 3/4 材质（干跑/执行）→ 5 自检 → 6/7 大体形怪物去武器（干跑/执行）
    /// → 8/9 换弓（干跑/执行）→ 10/11 Fantasy Rivals 整包入库（干跑/执行）→ 12/13 导入立绘（干跑/执行）
    /// → 14 刷新模型名单。各步骤幂等。
    /// </summary>
    public static class CreatureLibraryBuilder
    {
        /// <summary>近战武器挂点：右手骨名（全部带近战武器模型一致）。</summary>
        public const string HandBoneName = "Hand_R";
        /// <summary>弓挂点：左手骨名（Synty 弓包的动画就是左手持弓、右手拉弦）。</summary>
        public const string BowHandBoneName = "Hand_L";
        /// <summary>模型变体里嵌的武器节点名（右手近战武器、左手弓都叫它；运行时与编辑器共用一个常量）。</summary>
        public const string WeaponName = HumanoidAnimTuning.WeaponNodeName;
        /// <summary>Weapon 相对 Hand_R 的本地位置（米）——2026-12-09 用户定案，全系列统一。</summary>
        public static readonly Vector3 WeaponLocalPosition = new Vector3(0.0833f, 0.0241f, 0f);
        /// <summary>Weapon 相对 Hand_R 的本地欧拉角（度）——2026-12-09 用户定案，全系列统一。</summary>
        public static readonly Vector3 WeaponLocalEuler = new Vector3(0f, 85f, -95f);

        /// <summary>弓相对 Hand_L 的本地位置（米）。取法（2026-12-09 实测）：Synty 弓包每个片段 FBX 自带的动画骨架里，
        /// 左手下有个弓的挂点节点 Prop_L；在同一姿态下把它相对左手的世界位姿换算到库内模型左手骨的本地——
        /// 8 个姿态（持弓待机男女、搭箭、满弓、跃射、挥弓……）里位置完全一致。</summary>
        public static readonly Vector3 BowLocalPosition = new Vector3(-0.1152f, -0.0549f, 0.0167f);
        /// <summary>弓相对 Hand_L 的本地欧拉角（度）。同一组实测里旋转不是恒定的：Prop_L 在片段里有少量动画
        /// （拉弦时偏 8–11°、拿弓挥击时偏 30°），这里取满弓瞄准位的值。弓手攻击不播片段（2026-12-09 晚用户定案：
        /// 原地转向目标持握站立，攻击表现交给粒子），所以这个值只在持弓待机里生效——按它挂，待机时弓横提在身侧
        /// （离竖直约 84°），握把在左手掌心。要换持法改这里，重跑菜单 9。</summary>
        public static readonly Vector3 BowLocalEuler = new Vector3(0.62f, 262.90f, 297.48f);
        /// <summary>弓包无骨架弓模型的目录（每个 FBX 是同一类弓的几个变体网格 + 弦）。</summary>
        public const string BowSourceDir = SyntyLibrary.LibraryRoot + "/Sources/BowCombat/AnimationBowCombat";
        const string BowMaterialPath = BowSourceDir + "/Materials/BowCombat_Texture_01.mat";

        /// <summary>一把弓 = 弓体网格名 + 弦网格名（弦可以是空）。</summary>
        public struct BowAssignment
        {
            public string Model, Body, String;
            public BowAssignment(string model, string body, string bowString) { Model = model; Body = body; String = bowString; }
        }

        /// <summary>换弓名单（2026-12-09 用户定案：猎手 + 废土客）。每把用哪一类弓是按世界观配的：奇幻用长弓/反曲弓，
        /// 科幻与废土用复合弓。要换别的变体直接在变体的 Weapon 节点上换网格（网格名带 bow 就还认得出是弓）。</summary>
        public static readonly BowAssignment[] BowAssignments =
        {
            new BowAssignment("SM_Chr_Hunter_Female_01_DarkFantasy", "Wep_Longbow_01", "Wep_Longbow_String_01"),
            new BowAssignment("SM_Chr_Skeleton_Ranger_01", "Wep_Longbow_03", "Wep_Longbow_String_01"),
            new BowAssignment("SM_Chr_Hunter_Male_01", "Wep_RecurveBow_01", "Wep_RecurveBow_String_01"),
            new BowAssignment("SM_Chr_Junker_Male_01", "Wep_RecurveBow_06", "Wep_RecurveBow_String_01"),
            new BowAssignment("SM_Chr_Hunter_Female_01_SciFiSpace", "Wep_CompoundBow_01", "Wep_CompoundBow_String_01"),
            new BowAssignment("SM_Chr_Junker_Female_01", "Wep_CompoundBow_02", "Wep_CompoundBow_String_01"),
        };

        static string Guard()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "中止：编辑器在播放中";
            if (EditorApplication.isCompiling) return "中止：编辑器在编译";
            if (EditorApplication.isUpdating) return "中止：编辑器在导入/刷新资产";
            return null;
        }

        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string MaterialDir => BuildingLibraryBuilder.MaterialDir;

        static string UrpCopyPath(Material src) => MaterialDir + "/" + src.name + "_URP.mat";

        /// <summary>空材质槽：没指派材质时 Unity 回落内置 Default-Material（Standard 着色器，URP 下同样出不了图）。</summary>
        static bool IsEmptySlot(Material mat) => mat == null || mat.name == "Default-Material";

        static bool IsHandBone(string nodeName) => nodeName == HandBoneName || nodeName == BowHandBoneName;

        /// <summary>prefab 资产里挂在手骨下的 Weapon（右手近战武器或左手弓）；没有返回 null。</summary>
        static Transform FindWeapon(GameObject asset)
        {
            foreach (var t in asset.GetComponentsInChildren<Transform>(true))
                if (t.name == WeaponName && t.parent != null && IsHandBone(t.parent.name)) return t;
            return null;
        }

        /// <summary>资产里叫这个名的手骨（库内模型的骨架是同名的 Synty 标准骨架）。</summary>
        static Transform FindBone(GameObject asset, string boneName)
        {
            foreach (var t in asset.GetComponentsInChildren<Transform>(true))
                if (t.name == boneName) return t;
            return null;
        }

        /// <summary>渲染器节点链在 prefab 资产里是否全激活（资产的 activeInHierarchy 恒 false，须沿父链自己判）。</summary>
        static bool IsActiveInAsset(Transform t)
        {
            for (var node = t; node != null; node = node.parent)
                if (!node.gameObject.activeSelf) return false;
            return true;
        }

        // ---- 武器握点 -----------------------------------------------------------------------------------

        [MenuItem("Tools/Synty模型/生物模型/1 武器握点统一到 Hand_R（干跑）")]
        public static void MenuGripDryRun() => Debug.Log(FixWeaponGrip(false));

        [MenuItem("Tools/Synty模型/生物模型/2 武器握点统一到 Hand_R（执行）")]
        public static void MenuGripApply() => Debug.Log(FixWeaponGrip(true));

        /// <summary>把全部带近战武器模型的 Weapon 本地位姿写成定案值（走序列化对象，变体只增/改覆盖项）。
        /// 左手的弓不归这里管（位姿是另一套，见 <see cref="BowLocalPosition"/>，菜单 9 换弓时写）。
        /// 干跑只出报告：待改数、已达数，以及旧握点的归类（z 明显为正=原先握在长柄 60% 处，这些模型改后最值得抽查）。</summary>
        public static string FixWeaponGrip(bool apply)
        {
            string guard = Guard();
            if (guard != null) return guard;
            Quaternion rot = Quaternion.Euler(WeaponLocalEuler);
            int changed = 0, already = 0, unarmed = 0, bows = 0;
            var longGrip = new List<string>();
            var problems = new List<string>();
            foreach (var dir in SyntyLibrary.CreatureModelDirs())
            {
                string name = Path.GetFileName(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyLibrary.PrefabPathOf(dir));
                if (asset == null) { problems.Add(name + "：prefab 加载失败"); continue; }
                var weapon = FindWeapon(asset);
                if (weapon == null)
                {
                    // 大体形怪物不拿武器是定案（菜单 7），不算问题
                    if (SyntyLibrary.IsHumanRigged(asset) && !HumanoidAnimTuning.IsBigMonster(name))
                        problems.Add(name + "：带人形骨架但手骨下没有 " + WeaponName);
                    else unarmed++;
                    continue;
                }
                if (weapon.parent.name == BowHandBoneName) { bows++; continue; } // 弓在左手，不按右手握点改
                bool same = (weapon.localPosition - WeaponLocalPosition).magnitude < 1e-5f && Quaternion.Angle(weapon.localRotation, rot) < 0.01f;
                if (same) { already++; continue; }
                if (weapon.localPosition.z > 0.2f) longGrip.Add(name);
                if (!apply) { changed++; continue; }
                var so = new SerializedObject(weapon);
                so.FindProperty("m_LocalPosition").vector3Value = WeaponLocalPosition;
                so.FindProperty("m_LocalRotation").quaternionValue = rot;
                var hint = so.FindProperty("m_LocalEulerAnglesHint");
                if (hint != null) hint.vector3Value = WeaponLocalEuler; // Inspector 里显示定案角度
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(asset);
                changed++;
            }
            var sb = new StringBuilder();
            sb.Append("[生物武器握点] ").Append(apply ? "已改 " : "待改 ").Append(changed).Append("｜已达定案值 ").Append(already)
              .Append("｜无武器 ").Append(unarmed).Append("（大体形怪物 + 无人机形骨架）｜左手的弓 ").Append(bows).Append(" 个（不归这里管）｜目标：相对 ")
              .Append(HandBoneName).Append(" 位置 ")
              .Append(WeaponLocalPosition.ToString("F4")).Append(" 欧拉角 ").Append(WeaponLocalEuler.ToString("F1")).Append('\n');
            if (longGrip.Count > 0)
                sb.Append("  原先握在长柄 60% 处、改后落到武器原点的 ").Append(longGrip.Count).Append(" 个（抽查矛/杖/镰类）：")
                  .Append(string.Join("，", longGrip.ToArray())).Append('\n');
            foreach (var p in problems) sb.Append("  [注意] ").Append(p).Append('\n');
            return sb.ToString();
        }

        // ---- 材质 ---------------------------------------------------------------------------------------

        [MenuItem("Tools/Synty模型/生物模型/3 非 URP 材质转 URP Lit（干跑）")]
        public static void MenuMaterialDryRun() => Debug.Log(FixMaterials(false));

        [MenuItem("Tools/Synty模型/生物模型/4 非 URP 材质转 URP Lit（执行）")]
        public static void MenuMaterialApply() => Debug.Log(FixMaterials(true));

        sealed class MatUse
        {
            public Material Source;
            public string Problem;
            public readonly List<string> Models = new List<string>();
            public bool Reuse;
        }

        /// <summary>逐个生物变体：渲染器材质槽里 URP 下不出图的工程内材质 → 改指 URP Lit 副本（同结界建筑的
        /// ConvertMaterial：Building/&lt;原名&gt;_URP.mat 已有则复用，没有则按 Standard→URP Lit 新建）。
        /// 只写材质槽的覆盖项，不重存整份变体。</summary>
        public static string FixMaterials(bool apply)
        {
            string guard = Guard();
            if (guard != null) return guard;
            var uses = new SortedDictionary<string, MatUse>(StringComparer.Ordinal); // 原材质名 → 用它的模型
            var notes = new List<string>();
            int touchedModels = 0, cleanModels = 0, swappedSlots = 0, defaultSlots = 0;
            foreach (var dir in SyntyLibrary.CreatureModelDirs())
            {
                string name = Path.GetFileName(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyLibrary.PrefabPathOf(dir));
                if (asset == null) { notes.Add(name + "：prefab 加载失败"); continue; }
                bool touched = false;
                foreach (var r in asset.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    if (mats.Length == 0) continue;
                    var slots = new Dictionary<int, MatUse>();
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var mat = mats[i];
                        if (IsEmptySlot(mat)) { if (!IsActiveInAsset(r.transform)) defaultSlots++; continue; }
                        string matPath = AssetDatabase.GetAssetPath(mat);
                        if (string.IsNullOrEmpty(matPath) || !matPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) continue; // 内置默认材质等
                        string problem = BuildingLibraryBuilder.UrpProblem(mat.shader);
                        if (problem == null) continue;
                        MatUse use;
                        if (!uses.TryGetValue(mat.name, out use))
                        {
                            use = new MatUse { Source = mat, Problem = problem, Reuse = File.Exists(Path.Combine(ProjectRoot, UrpCopyPath(mat))) };
                            uses[mat.name] = use;
                        }
                        if (!use.Models.Contains(name)) use.Models.Add(name);
                        slots[i] = use;
                    }
                    if (slots.Count == 0) continue;
                    touched = true;
                    if (!apply) continue;
                    var so = new SerializedObject(r);
                    var arr = so.FindProperty("m_Materials"); // 渲染器序列化名（下划线）
                    if (arr == null || !arr.isArray) { notes.Add(name + "：" + r.name + " 读不到 m_Materials，未换材质"); continue; }
                    foreach (var kv in slots)
                    {
                        var urp = BuildingLibraryBuilder.ConvertMaterial(kv.Value.Source, false, kv.Value.Problem, notes);
                        if (urp == null || urp == kv.Value.Source) continue; // 没换成（找不到 URP Lit），notes 已记
                        arr.GetArrayElementAtIndex(kv.Key).objectReferenceValue = urp;
                        swappedSlots++;
                    }
                    so.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(asset);
                }
                if (touched) touchedModels++; else cleanModels++;
            }
            var sb = new StringBuilder();
            sb.Append("[生物材质转 URP] ").Append(apply ? "已处理 " : "待处理 ").Append(touchedModels).Append(" 个模型｜本来就干净 ")
              .Append(cleanModels).Append(" 个｜").Append(apply ? "改写材质槽 " + swappedSlots : "").Append('\n');
            foreach (var kv in uses)
            {
                var u = kv.Value;
                sb.Append("  ").Append(u.Source.name).Append("（").Append(u.Source.shader.name).Append("）→ ")
                  .Append(Path.GetFileName(MaterialDir)).Append('/').Append(u.Source.name).Append("_URP.mat ")
                  .Append(u.Reuse ? "复用已有" : (apply ? "新建" : "将新建")).Append("｜").Append(u.Models.Count).Append(" 个模型")
                  .Append(u.Models.Count <= 6 ? "：" + string.Join("，", u.Models.ToArray()) : "").Append('\n');
            }
            sb.Append("  非活动渲染器上的默认材质槽（不渲染，未动）：").Append(defaultSlots).Append('\n');
            foreach (var n in notes) sb.Append("  [注意] ").Append(n).Append('\n');
            return sb.ToString();
        }

        // ---- 大体形怪物去武器 --------------------------------------------------------------------------

        [MenuItem("Tools/Synty模型/生物模型/6 大体形怪物去武器（干跑）")]
        public static void MenuStripDryRun() => Debug.Log(StripBigMonsterWeapons(false));

        [MenuItem("Tools/Synty模型/生物模型/7 大体形怪物去武器（执行）")]
        public static void MenuStripApply() => Debug.Log(StripBigMonsterWeapons(true));

        static string DescribeWeapon(Transform weapon)
        {
            var src = PrefabUtility.GetCorrespondingObjectFromSource(weapon.gameObject);
            return src != null ? src.name : weapon.name;
        }

        /// <summary>把 <see cref="HumanoidAnimTuning.BigMonsterNames"/> 里模型右手骨下的 Weapon 整个删掉（2026-12-09
        /// 用户定案：大体形的怪物不拿武器）。走 PrefabUtility.LoadPrefabContents 隔离编辑 + SaveAsPrefabAsset 存回
        /// （2026-12-09 实测的两个坑：变体里的武器是嵌套实例，对 AssetDatabase 直接加载出来的实例对象
        /// DestroyImmediate 只改内存不落盘；UnloadPrefabContents 只释放内存、不写资产——6000.5 文档原话
        /// 「The Prefab Asset itself is not affected by this call」）。幂等。卡面立绘是烘好的图，不受影响。</summary>
        public static string StripBigMonsterWeapons(bool apply)
        {
            string guard = Guard();
            if (guard != null) return guard;
            int stripped = 0, already = 0;
            var names = new List<string>();
            var problems = new List<string>();
            foreach (var modelName in HumanoidAnimTuning.BigMonsterNames)
            {
                var dir = SyntyLibrary.CreatureModelDirs().FirstOrDefault(d => Path.GetFileName(d) == modelName);
                if (dir == null) { problems.Add("名单里的模型不在库里：" + modelName); continue; }
                string prefabPath = SyntyLibrary.PrefabPathOf(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (asset == null) { problems.Add(modelName + "：prefab 加载失败"); continue; }
                var weapon = FindWeapon(asset);
                if (weapon == null) { already++; continue; }
                string what = DescribeWeapon(weapon);
                if (apply)
                {
                    var root = PrefabUtility.LoadPrefabContents(prefabPath);
                    try
                    {
                        var inner = FindWeapon(root);
                        if (inner != null) UnityEngine.Object.DestroyImmediate(inner.gameObject);
                        ClearAnimatorWarning(root);
                        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(root); }
                }
                stripped++;
                names.Add(modelName + "（" + what + "）");
            }
            // 存回后 Unity 仍会把 Animator 的绑定告警文本当覆盖项写进变体（隔离场景里清掉也会在保存时现算回来）：
            // 撤掉这一项，库里别的模型都没有
            int cleaned = apply ? RemoveAnimatorWarningOverrides(HumanoidAnimTuning.BigMonsterNames) : 0;
            var sb = new StringBuilder();
            sb.Append("[大体形怪物去武器] ").Append(apply ? "已删 " : "待删 ").Append(stripped).Append("｜本来就没有 ").Append(already)
              .Append("｜名单 ").Append(HumanoidAnimTuning.BigMonsterNames.Length).Append("｜撤掉 Animator 告警覆盖项 ").Append(cleaned).Append('\n');
            foreach (var n in names) sb.Append("  ").Append(n).Append('\n');
            foreach (var p in problems) sb.Append("  [注意] ").Append(p).Append('\n');
            return sb.ToString();
        }

        /// <summary>隔离编辑存回前清掉 Animator 的绑定告警缓存：隔离场景里 Unity 会现算出一段「某些片段的通用曲线被
        /// 人形 Avatar 接管」的告警文本。有 Toes/Jaw 这类片段曲线的骨架在保存时还会把它写回来——那部分在存回后
        /// 整表撤掉（见 <see cref="RemoveAnimatorWarningOverrides"/>）。</summary>
        static void ClearAnimatorWarning(GameObject root)
        {
            var animator = root.GetComponent<Animator>();
            if (animator == null) return;
            var so = new SerializedObject(animator);
            var msg = so.FindProperty("m_WarningMessage");
            if (msg != null && !string.IsNullOrEmpty(msg.stringValue)) { msg.stringValue = ""; so.ApplyModifiedPropertiesWithoutUndo(); }
        }

        /// <summary>从名单里模型的变体上撤掉 Animator 的 m_WarningMessage 覆盖项（整份重存 prefab 的副作用：
        /// Unity 把「某些片段的通用曲线被人形 Avatar 接管」的告警文本序列化成覆盖项）。按变体的覆盖清单整表重写，
        /// 只去掉这一项；没有这一项的不动。返回处理掉的模型数。</summary>
        static int RemoveAnimatorWarningOverrides(string[] modelNames)
        {
            int cleaned = 0;
            foreach (var modelName in modelNames)
            {
                var dir = SyntyLibrary.CreatureModelDirs().FirstOrDefault(d => Path.GetFileName(d) == modelName);
                if (dir == null) continue;
                string prefabPath = SyntyLibrary.PrefabPathOf(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (asset == null) continue;
                var mods = PrefabUtility.GetPropertyModifications(asset.transform);
                if (mods == null || mods.Length == 0) continue;
                var kept = mods.Where(m => m.propertyPath != "m_WarningMessage").ToArray();
                if (kept.Length == mods.Length) continue;
                PrefabUtility.SetPropertyModifications(asset.transform, kept);
                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssetIfDirty(asset);
                cleaned++;
            }
            return cleaned;
        }

        // ---- 换弓 ---------------------------------------------------------------------------------------

        [MenuItem("Tools/Synty模型/生物模型/8 换弓（干跑）")]
        public static void MenuBowDryRun() => Debug.Log(AssignBows(false));

        [MenuItem("Tools/Synty模型/生物模型/9 换弓（执行）")]
        public static void MenuBowApply() => Debug.Log(AssignBows(true));

        /// <summary>无骨架弓的三个 FBX（长弓 / 反曲弓 / 复合弓，各自几个变体网格 + 弦都在里面）。</summary>
        static readonly string[] BowSourceFiles = { "Wep_LongBow_01_Unrigged.fbx", "Wep_RecurveBow_01_Unrigged.fbx", "Wep_CompoundBow_01_Unrigged.fbx" };

        static Mesh FindSourceMesh(string meshName)
        {
            foreach (var f in BowSourceFiles)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(BowSourceDir + "/Models/Bows/Unrigged/" + f);
                if (src == null) continue;
                foreach (var mf in src.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null && mf.sharedMesh.name == meshName) return mf.sharedMesh;
            }
            return null;
        }

        /// <summary>把 <see cref="BowAssignments"/> 里的模型换成弓：删掉手骨下已有的 Weapon，在 <see cref="BowHandBoneName"/>
        /// 下建 Weapon（弓体）+ WeaponString（弦）两个节点，位姿 = <see cref="BowLocalPosition"/> / <see cref="BowLocalEuler"/>，
        /// 材质 = 弓包贴图的 URP Lit 副本（同结界建筑/生物材质的转法，Building/&lt;原名&gt;_URP.mat）。走
        /// PrefabUtility.LoadPrefabContents 隔离编辑 + SaveAsPrefabAsset 存回（原因同去武器）。幂等：已经是这把弓
        /// 且位姿到位的不动。</summary>
        public static string AssignBows(bool apply)
        {
            string guard = Guard();
            if (guard != null) return guard;
            var notes = new List<string>();
            var problems = new List<string>();
            var sb = new StringBuilder();
            Material mat = null;
            var src = AssetDatabase.LoadAssetAtPath<Material>(BowMaterialPath);
            if (src == null) problems.Add("弓包材质缺失 " + BowMaterialPath);
            else
            {
                string problem = BuildingLibraryBuilder.UrpProblem(src.shader);
                if (problem == null) mat = src;
                else if (apply) mat = BuildingLibraryBuilder.ConvertMaterial(src, false, problem, notes);
                sb.Append("弓材质：").Append(src.name).Append("（").Append(src.shader.name).Append("）")
                  .Append(problem == null ? "本来就能在 URP 下出图" : " → " + UrpCopyPath(src)
                      + (File.Exists(Path.Combine(ProjectRoot, UrpCopyPath(src))) ? "（复用已有）" : apply ? "（新建）" : "（将新建）")).Append('\n');
            }
            Quaternion rot = Quaternion.Euler(BowLocalEuler);
            int changed = 0, same = 0;
            foreach (var a in BowAssignments)
            {
                var dir = SyntyLibrary.CreatureModelDirs().FirstOrDefault(d => Path.GetFileName(d) == a.Model);
                if (dir == null) { problems.Add("换弓名单里的模型不在库里：" + a.Model); continue; }
                string prefabPath = SyntyLibrary.PrefabPathOf(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (asset == null) { problems.Add(a.Model + "：prefab 加载失败"); continue; }
                // 只认挂在手骨下的 Weapon（模型里别的同名节点不算）
                var weapons = asset.GetComponentsInChildren<Transform>(true)
                    .Where(t => t.name == WeaponName && t.parent != null && IsHandBone(t.parent.name)).ToList();
                var cur = weapons.Count == 1 && weapons[0].parent.name == BowHandBoneName ? weapons[0] : null;
                string curMesh = null;
                if (cur != null) { var mf = cur.GetComponent<MeshFilter>(); curMesh = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : "（无网格）"; }
                bool done = cur != null && curMesh == a.Body
                    && (cur.localPosition - BowLocalPosition).magnitude < 1e-5f && Quaternion.Angle(cur.localRotation, rot) < 0.01f;
                if (done) { same++; continue; }
                if (!apply)
                {
                    sb.Append("  ").Append(a.Model.PadRight(40)).Append(weapons.Count == 0 ? "无武器" : string.Join("，", weapons.Select(w => w.parent.name + "：" + DescribeWeapon(w)).ToArray()))
                      .Append(" → 左手弓 ").Append(a.Body).Append(string.IsNullOrEmpty(a.String) ? "" : " + " + a.String).Append('\n');
                    continue;
                }
                var body = FindSourceMesh(a.Body);
                var str = string.IsNullOrEmpty(a.String) ? null : FindSourceMesh(a.String);
                if (body == null || mat == null)
                {
                    problems.Add(a.Model + "：弓体网格 " + a.Body + (body == null ? " 缺失" : "") + (str == null && !string.IsNullOrEmpty(a.String) ? "／弦网格 " + a.String + " 缺失" : "")
                                 + (mat == null ? "／材质未就绪" : "") + "——未处理");
                    continue;
                }
                var root = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var handL = FindBone(root, BowHandBoneName);
                    if (handL == null) { problems.Add(a.Model + "：骨架里没有 " + BowHandBoneName + "——未处理"); continue; }
                    // 先点名列出再删：删掉一个武器会连带删它的子节点，边遍历边删会摸到已销毁的对象
                    var olds = root.GetComponentsInChildren<Transform>(true)
                        .Where(t => t.name == WeaponName && t.parent != null && IsHandBone(t.parent.name)).ToList();
                    foreach (var t in olds) if (t != null) UnityEngine.Object.DestroyImmediate(t.gameObject);
                    var w = new GameObject(WeaponName);
                    w.transform.SetParent(handL, false);
                    w.transform.localPosition = BowLocalPosition;
                    w.transform.localRotation = rot;
                    w.transform.localScale = Vector3.one;
                    w.AddComponent<MeshFilter>().sharedMesh = body;
                    w.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    if (str != null)
                    {
                        var s = new GameObject(WeaponName + "String");
                        s.transform.SetParent(w.transform, false);
                        s.AddComponent<MeshFilter>().sharedMesh = str;
                        s.AddComponent<MeshRenderer>().sharedMaterial = mat;
                    }
                    ClearAnimatorWarning(root);
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
                changed++;
            }
            int cleaned = apply ? RemoveAnimatorWarningOverrides(BowAssignments.Select(a => a.Model).ToArray()) : 0;
            sb.Insert(0, "[换弓] " + (apply ? "已换 " : "待换 ") + changed + "｜已经是这把弓且位姿到位 " + same + "｜名单 " + BowAssignments.Length
                      + "｜撤掉 Animator 告警覆盖项 " + cleaned + "\n");
            foreach (var n in notes) sb.Append("  ").Append(n).Append('\n');
            foreach (var p in problems) sb.Append("  [注意] ").Append(p).Append('\n');
            return sb.ToString();
        }

        // ---- 整包入库（Fantasy Rivals）----------------------------------------------------------------------------------------------

        /// <summary>Fantasy Rivals 源目录（unitypackage 子集，编辑器内导入，GUID 与原包一致）。</summary>
        public const string RivalsSourceDir = SyntyLibrary.LibraryRoot + "/Sources/FantasyRivals/PolygonFantasyRivals";
        /// <summary>Fantasy Rivals 在库里的世界观（Humanoid/ 与 Monster/ 下原有的 Fantasy 目录）。</summary>
        public const string RivalsWorld = "Fantasy";

        static string RivalsCharacterPath(string id) => RivalsSourceDir + "/Prefabs/Characters/" + id + ".prefab";
        static string RivalsWeaponPath(string weapon) => RivalsSourceDir + "/Prefabs/Weapons/" + weapon + ".prefab";

        /// <summary>整包入库清单的一行。</summary>
        public struct PlanEntry
        {
            /// <summary>库内模型名（= 目录名 = prefab 名 = 立绘名），与源角色 prefab 同名。</summary>
            public string Id;
            /// <summary>true → Humanoid/（人类）；false → Monster/（非人类的角色）。</summary>
            public bool Human;
            /// <summary>右手武器 prefab 名（源目录 Prefabs/Weapons/ 下）；空 = 不拿武器（大体形怪物）。</summary>
            public string Weapon;
            public PlanEntry(string id, bool human, string weapon) { Id = id; Human = human; Weapon = weapon; }
            /// <summary>落库的类别根目录（Humanoid 或 Monster）。</summary>
            public string CategoryRoot => Human ? SyntyLibrary.HumanRoot : SyntyLibrary.MonsterRoot;
        }

        /// <summary>Fantasy Rivals 入库清单（2026-12-09 用户定案「20 个全加」）。人类 7 个进 Humanoid/Fantasy/，
        /// 其余 13 个进 Monster/Fantasy/。武器照源包一一对应（SM_Wep_&lt;角色名&gt;_01）；BigRig 骨架的 9 个怪物是
        /// 大体形（HumanoidAnimTuning.BigMonsterNames），不拿武器——同一副骨架的 BR_Dwarf、BR_Slayer 是人形角色，照常拿。
        /// SM_Chrr_AncientQueen_01 是包里的原名（多一个 r），照抄不改。拿杖的四个在 HumanoidAnimTuning.WeaponKindOverrides
        /// 里点名（武器网格名看不出种类）。</summary>
        public static readonly PlanEntry[] FantasyRivalsPlan =
        {
            // —— 人类 Humanoid/Fantasy/ ——
            new PlanEntry("SM_Chr_AncientWarrior_01", true, "SM_Wep_AncientWarrior_01"),
            new PlanEntry("SM_Chr_BR_Dwarf_01", true, "SM_Wep_Dwarf_01"),
            new PlanEntry("SM_Chr_BR_Slayer_01", true, "SM_Wep_Slayer_01"),
            new PlanEntry("SM_Chr_DarkElf_01", true, "SM_Wep_DarkElf_01"),
            new PlanEntry("SM_Chr_ForestWitch_01", true, "SM_Wep_ForestWitch_01"),
            new PlanEntry("SM_Chr_Mystic_01", true, "SM_Wep_Mystic_01"),
            new PlanEntry("SM_Chrr_AncientQueen_01", true, "SM_Wep_AncientQueen_01"),
            // —— 怪物 Monster/Fantasy/（带武器 4 + 大体形去武器 9）——
            new PlanEntry("SM_Chr_EvilGod_01", false, "SM_Wep_EvilGod_01"),
            new PlanEntry("SM_Chr_SpiritDemon_01", false, "SM_Wep_SpiritDemon_01"),
            new PlanEntry("SM_Chr_ForestGuardian_01", false, "SM_Wep_ForestGuardian_01"),
            new PlanEntry("SM_Chr_Medusa_01", false, "SM_Wep_Medusa_01"),
            new PlanEntry("SM_Chr_BR_BarbarianGiant_01", false, ""),
            new PlanEntry("SM_Chr_BR_BigOrk_01", false, ""),
            new PlanEntry("SM_Chr_BR_ElementalGolem_01", false, ""),
            new PlanEntry("SM_Chr_BR_FortGolem_01", false, ""),
            new PlanEntry("SM_Chr_BR_MechanicalGolem_01", false, ""),
            new PlanEntry("SM_Chr_BR_MutantGuy_01", false, ""),
            new PlanEntry("SM_Chr_BR_PigButcher_01", false, ""),
            new PlanEntry("SM_Chr_BR_RedDemon_01", false, ""),
            new PlanEntry("SM_Chr_BR_Troll_01", false, ""),
        };

        [MenuItem("Tools/Synty模型/生物模型/10 Fantasy Rivals 整包入库（干跑）")]
        public static void MenuPackDryRun() => Debug.Log(ImportPack(FantasyRivalsPlan, false, true));

        [MenuItem("Tools/Synty模型/生物模型/11 Fantasy Rivals 整包入库（执行）")]
        public static void MenuPackApply() => Debug.Log(ImportPack(FantasyRivalsPlan, false, false));

        /// <summary>按清单把源角色 prefab 做成库内变体（隔离预览场景里搭，不碰打开的场景；存法同结界建筑——
        /// InstantiatePrefab 后 SaveAsPrefabAsset，得到的是源 prefab 的变体）：
        ///   ① 摘掉别的角色的网格节点——这个包是「整套共用骨架」：每个角色 prefab 都带全组 10～11 个角色的蒙皮网格，
        ///      只激活自己那个。变体里把这些停用的根级网格节点摘掉，实例上就只有自己的网格（少 8～10 个停用的蒙皮渲染器）。
        ///      注意这不是为了包体：2026-12-09 实测（同一个矮人模型），自包含打包时不摘 10.37 MB、摘了 9.17 MB；但正式打包的
        ///      布局（YooAsset：模型目录一个包 + 每个依赖资产一个共享包，LZ4）下合计 19,928,845 对 19,927,516 字节，只差
        ///      1.3 KB——别的角色的网格在共享包里只存一份，摘不摘对总量没影响。库里原有的各批（科幻、奇幻王国等同样是
        ///      整套共用骨架）是原样留着的，没有包体上的浪费，也不回头改：停用的节点不出图，运行时按激活的渲染器量
        ///      包围盒也看不到它们；
        ///   ② 骨架上带的包内道具（巨魔的头盔之类嵌套实例）一并摘掉；
        ///   ③ 清单里有武器的，在右手骨 Hand_R 下挂武器 prefab 的嵌套实例，节点名 Weapon，位姿 = 全系列统一的
        ///      <see cref="WeaponLocalPosition"/> / <see cref="WeaponLocalEuler"/>（这个包的手骨朝向与库内已验收的同骨架
        ///      模型逐项相同；武器原点在柄上、长轴 +Y，同 Synty 其它包）；清单里没武器的不挂；
        ///   ④ Animator 指到战斗控制器、关根运动（同库内其它模型）。
        /// 幂等：库里已有、且基底就是这个源 prefab 的跳过；rebuild=true 才重做（存回原路径，GUID 不变）。
        /// 立绘不在这一步（菜单 12/13），名单不在这一步（菜单 14）。</summary>
        public static string ImportPack(PlanEntry[] plan, bool rebuild, bool dryRun)
        {
            string guard = Guard();
            if (guard != null) return guard;
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(HumanoidBattleAnimBuilder.ControllerPath);
            if (controller == null) return "中止：战斗控制器缺失 " + HumanoidBattleAnimBuilder.ControllerPath;
            int made = 0, kept = 0;
            var problems = new List<string>();
            var notes = new List<string>();
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var p in plan)
                {
                    string srcPath = RivalsCharacterPath(p.Id);
                    string destPath = p.CategoryRoot + "/" + RivalsWorld + "/" + p.Id + "/" + p.Id + ".prefab";
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
                    if (src == null) { problems.Add(p.Id + "：源角色 prefab 不在工程里 " + srcPath); continue; }
                    var wep = string.IsNullOrEmpty(p.Weapon) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(RivalsWeaponPath(p.Weapon));
                    if (!string.IsNullOrEmpty(p.Weapon) && wep == null)
                    {
                        problems.Add(p.Id + "：源武器 prefab 不在工程里 " + RivalsWeaponPath(p.Weapon));
                        continue;
                    }
                    string srcGuid; long srcLocal;
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(src, out srcGuid, out srcLocal);
                    if (!rebuild && File.Exists(Path.Combine(ProjectRoot, destPath)))
                    {
                        var old = AssetDatabase.LoadAssetAtPath<GameObject>(destPath);
                        var baseGo = old != null ? PrefabUtility.GetCorrespondingObjectFromSource(old.transform) : null;
                        string baseGuid = string.Empty;
                        if (baseGo != null) AssetDatabase.TryGetGUIDAndLocalFileIdentifier(baseGo, out baseGuid, out srcLocal);
                        if (old != null && baseGuid == srcGuid) { kept++; continue; }
                        problems.Add(p.Id + "：库里已有同名模型但基底不是这个源 prefab（" + baseGuid + "），未动");
                        continue;
                    }
                    if (dryRun) { made++; continue; }
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(src, scene);
                    try
                    {
                        inst.name = p.Id;
                        // ① 别的角色：根下停用的网格节点
                        var drop = new List<GameObject>();
                        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                            if (t.parent == inst.transform && !t.gameObject.activeSelf && t.GetComponent<Renderer>() != null) drop.Add(t.gameObject);
                        foreach (var g in drop) UnityEngine.Object.DestroyImmediate(g);
                        // ② 骨架上带的包内道具（嵌套实例）
                        var props = new List<GameObject>();
                        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                            if (t != inst.transform && PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) props.Add(t.gameObject);
                        foreach (var g in props)
                        {
                            notes.Add(p.Id + "：摘掉源里带的包内道具 " + g.name);
                            UnityEngine.Object.DestroyImmediate(g);
                        }
                        // ③ 武器：挂在 Avatar 映射的右手上（这个包有的角色骨架里不止一个 Hand_R——漂浮手臂的骨架里也有）
                        string weaponNote = "无武器";
                        if (wep != null)
                        {
                            var an0 = inst.GetComponent<Animator>();
                            var hand = an0 != null ? an0.GetBoneTransform(HumanBodyBones.RightHand) : null;
                            if (hand == null) hand = FindBone(inst, HandBoneName);
                            if (hand == null) problems.Add(p.Id + "：骨架里没有右手骨——这个模型没挂武器");
                            else
                            {
                                var w = (GameObject)PrefabUtility.InstantiatePrefab(wep, scene);
                                w.name = WeaponName;
                                w.transform.SetParent(hand, false);
                                w.transform.localPosition = WeaponLocalPosition;
                                w.transform.localRotation = Quaternion.Euler(WeaponLocalEuler);
                                w.transform.localScale = Vector3.one;
                                foreach (var c in w.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                                weaponNote = "右手 " + p.Weapon;
                            }
                        }
                        // ④ Animator
                        var an = inst.GetComponent<Animator>();
                        if (an != null) { an.runtimeAnimatorController = controller; an.applyRootMotion = false; }
                        else problems.Add(p.Id + "：根上没有 Animator");
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(ProjectRoot, destPath)));
                        PrefabUtility.SaveAsPrefabAsset(inst, destPath);
                        made++;
                        notes.Add(p.Id + " → " + destPath + "｜摘掉别的角色网格 " + drop.Count + "｜包内道具 " + props.Count + "｜" + weaponNote);
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst); }
                }
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
            int cleaned = !dryRun && made > 0 ? RemoveAnimatorWarningOverrides(plan.Select(x => x.Id).ToArray()) : 0;
            return "[整包入库] " + (dryRun ? "干跑 " : "") + (rebuild ? "重建 " : "") + "清单 " + plan.Length + "：新建 " + made + "，已有跳过 " + kept
                   + "，撤掉 Animator 告警覆盖项 " + cleaned + "，问题 " + problems.Count + (notes.Count > 0 ? "\n" + string.Join("\n", notes.ToArray()) : "")
                   + (problems.Count > 0 ? "\n" + string.Join("\n", problems.ToArray()) : "");
        }

        // ---- 立绘导入 ------------------------------------------------------------------------------------

        /// <summary>立绘批的输出目录（隔离工程 .ztmp/poly_anim_audit/batch_probe 的 Out/，不在 Assets 下；
        /// 立绘管线在隔离工程里跑，不动主工程）。</summary>
        public const string PortraitSourceDir = ".ztmp/poly_anim_audit/batch_probe/Out";

        /// <summary>这一批要出新立绘的模型：Fantasy Rivals 整包 + 换弓的 6 个（立绘是烘好的图，旧图上还是原武器）。</summary>
        public static string[] PortraitBatch =>
            FantasyRivalsPlan.Select(p => p.Id).Concat(BowAssignments.Select(a => a.Model)).ToArray();

        [MenuItem("Tools/Synty模型/生物模型/12 导入立绘（干跑）")]
        public static void MenuPortraitDryRun() => Debug.Log(ImportPortraits(PortraitBatch, true, false));

        [MenuItem("Tools/Synty模型/生物模型/13 导入立绘（执行，覆盖）")]
        public static void MenuPortraitApply() => Debug.Log(ImportPortraits(PortraitBatch, false, true));

        /// <summary>把 <see cref="PortraitSourceDir"/>/&lt;模型名&gt;.png 拷进各自的模型目录，导入设置对齐库里生物立绘
        /// （模板与抄法同结界建筑：BuildingLibraryBuilder.PortraitTemplatePath / CopyPortraitSettings）。
        /// overwrite=false 时库里已有的只对齐设置、不覆盖图。</summary>
        public static string ImportPortraits(string[] names, bool dryRun, bool overwrite)
        {
            string guard = Guard();
            if (guard != null) return guard;
            var template = AssetImporter.GetAtPath(BuildingLibraryBuilder.PortraitTemplatePath) as TextureImporter;
            if (template == null) return "中止：立绘导入模板缺失 " + BuildingLibraryBuilder.PortraitTemplatePath;
            var dirs = SyntyLibrary.CreatureModelDirs();
            int copied = 0, aligned = 0, missingSrc = 0;
            var problems = new List<string>();
            foreach (var name in names)
            {
                string dir = dirs.FirstOrDefault(d => Path.GetFileName(d) == name);
                if (dir == null) { problems.Add(name + "：库里没有这个模型目录（先入库）"); continue; }
                string dstRel = dir + "/" + name + ".png";
                string src = Path.Combine(ProjectRoot, PortraitSourceDir, name + ".png");
                bool exists = File.Exists(Path.Combine(ProjectRoot, dstRel));
                if (exists && !overwrite)
                {
                    var cur = AssetImporter.GetAtPath(dstRel) as TextureImporter;
                    if (cur != null && !BuildingLibraryBuilder.SamePortraitSettings(cur, template))
                    {
                        if (!dryRun) { BuildingLibraryBuilder.CopyPortraitSettings(template, cur); cur.SaveAndReimport(); }
                        aligned++;
                    }
                    if (cur == null) problems.Add(name + "：立绘文件已在但未导入（" + dstRel + "）");
                    continue;
                }
                if (!File.Exists(src)) { missingSrc++; problems.Add(name + "：输出目录里没有立绘 " + src); continue; }
                if (dryRun) { copied++; continue; }
                File.Copy(src, Path.Combine(ProjectRoot, dstRel), true);
                AssetDatabase.ImportAsset(dstRel);
                var imp = AssetImporter.GetAtPath(dstRel) as TextureImporter;
                if (imp == null) { problems.Add(name + "：立绘导入后拿不到 TextureImporter"); continue; }
                BuildingLibraryBuilder.CopyPortraitSettings(template, imp);
                imp.SaveAndReimport();
                copied++;
            }
            return "[生物立绘导入] " + (dryRun ? "干跑 " : "") + "名单 " + names.Length + "：拷入 " + copied + "，导入设置对齐 " + aligned
                   + "，源图缺失 " + missingSrc + "，问题 " + problems.Count + (problems.Count > 0 ? "\n" + string.Join("\n", problems.ToArray()) : "");
        }

        // ---- 模型名单 ------------------------------------------------------------------------------------

        [MenuItem("Tools/Synty模型/生物模型/14 刷新模型名单")]
        public static void MenuRefreshManifest() => Debug.Log(RefreshModelManifest());

        /// <summary>刷新模型名单 _manifest.txt（#names 数据源）。名单工具是 YooPackBuilder.RefreshRigManifest（私有；
        /// 类型在 Tide.HotUpdateTools 下、整套套着 TIDE_HYBRID_YOO 宏——这里按类型名反射找，不在本文件引它的命名空间），
        /// 「prefab+同名 png 齐全」的收录口径只留一份。</summary>
        public static string RefreshModelManifest()
        {
            string guard = Guard();
            if (guard != null) return guard;
            const string typeName = "Tide.HotUpdateTools.YooPackBuilder";
            Type type = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(typeName);
                if (type != null) break;
            }
            if (type == null) return "中止：找不到 " + typeName + "（TIDE_HYBRID_YOO 宏关着？），没写名单";
            var method = type.GetMethod("RefreshRigManifest", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (method == null) return "中止：找不到 " + typeName + ".RefreshRigManifest（改名了？）";
            var names = method.Invoke(null, null) as List<string>;
            if (names == null || names.Count == 0) return "中止：名单为空（" + typeName + ".RefreshRigManifest 没返回名单），没写";
            return "[模型名单] " + names.Count + " 个 → _manifest.txt";
        }

        // ---- 自检 ---------------------------------------------------------------------------------------

        /// <summary>数据层自检（不截图）：① 武器：近战武器都在 Hand_R 下且本地位姿 = 定案值；弓都在 Hand_L 下、网格名
        /// 带 bow、本地位姿 = 定案值，并在持弓待机下量位姿读数（弓手攻击不播片段，弓只在待机里出现；硬判握把在左手）
        /// ② 材质：活动渲染器的材质槽非空且在 URP 下可渲染（逐模型；非活动渲染器
        /// 上的默认材质只计数）③ 大体形怪物（HumanoidAnimTuning.BigMonsterNames）都不拿武器、名单里的模型都在库里；
        /// 换弓名单里的模型都拿着弓。另出一张武器种类读数（拳脚/剑/弓/法杖——运行时驱动按它分攻击池，认法同
        /// HumanoidUnitAnimator.DetectWeaponKind）。
        /// ④ 整包入库清单（<see cref="FantasyRivalsPlan"/>）：每个模型都在清单指定的类别下、是源角色 prefab 的变体、
        /// 手上的武器与清单一致、立绘在场；这一批的变体里不留停用的根级网格节点（入库时摘掉别的角色）。
        /// 带人形骨架却没有武器的其它模型不判失败、单列成「待定」——握点统一管不到它，要不要补挂武器是口径问题。</summary>
        public static string SelfCheck()
        {
            string guard = Guard();
            if (guard != null) return guard;
            var sb = new StringBuilder("[生物模型库自检]\n");
            var fail = new List<string>();
            var pending = new List<string>();
            Quaternion rot = Quaternion.Euler(WeaponLocalEuler), bowRot = Quaternion.Euler(BowLocalEuler);
            int weapons = 0, gripOk = 0, unarmed = 0, bigUnarmed = 0, bigListed = 0, models = 0, clean = 0, defaultSlots = 0, defaultActive = 0, bows = 0, bowOk = 0;
            var kinds = new Dictionary<WeaponKind, int>();
            foreach (WeaponKind k in Enum.GetValues(typeof(WeaponKind))) kinds[k] = 0;
            var kindNames = new Dictionary<WeaponKind, List<string>>();
            foreach (WeaponKind k in Enum.GetValues(typeof(WeaponKind))) kindNames[k] = new List<string>();
            var bowModels = new List<string>();
            foreach (var dir in SyntyLibrary.CreatureModelDirs())
            {
                string name = Path.GetFileName(dir);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyLibrary.PrefabPathOf(dir));
                if (asset == null) { fail.Add(name + "：prefab 加载失败"); continue; }
                models++;
                bool big = HumanoidAnimTuning.IsBigMonster(name);
                if (big) bigListed++;
                var weapon = FindWeapon(asset);
                bool isBow = weapon != null && weapon.parent.name == BowHandBoneName;
                string meshName;
                WeaponKind kind = HumanoidUnitAnimator.DetectWeaponKind(asset, out meshName);
                kinds[kind]++;
                if (kind != WeaponKind.Sword) kindNames[kind].Add(name + (meshName.Length > 0 ? "(" + meshName + ")" : ""));
                if (weapon == null)
                {
                    if (big) bigUnarmed++; // 定案：大体形怪物不拿武器
                    else if (SyntyLibrary.IsHumanRigged(asset)) // 握点统一管不到它：单列待定，不计入失败
                        pending.Add(name + "：带人形骨架但手骨下没有 " + WeaponName + "（要不要补挂武器待定）");
                    else unarmed++;
                }
                else if (isBow)
                {
                    bows++;
                    bowModels.Add(name);
                    if (kind != WeaponKind.Bow)
                        fail.Add(name + "：左手挂的是弓，但网格名 " + meshName + " 认不出弓——运行时会按「" + HumanoidAnimTuning.KindLabel(kind) + "」分攻击池");
                    float posErr = (weapon.localPosition - BowLocalPosition).magnitude, rotErr = Quaternion.Angle(weapon.localRotation, bowRot);
                    if (posErr < 1e-5f && rotErr < 0.01f) bowOk++;
                    else fail.Add(name + "：弓位姿 位置误差 " + posErr.ToString("F4") + " 旋转误差 " + rotErr.ToString("F2") + "°");
                    var mf = weapon.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) fail.Add(name + "：弓节点 " + WeaponName + " 没有网格");
                }
                else
                {
                    if (big) fail.Add(name + "：大体形怪物不该拿武器（" + DescribeWeapon(weapon) + "，跑菜单 7 去武器）");
                    weapons++;
                    float posErr = (weapon.localPosition - WeaponLocalPosition).magnitude, rotErr = Quaternion.Angle(weapon.localRotation, rot);
                    if (posErr < 1e-5f && rotErr < 0.01f) gripOk++;
                    else fail.Add(name + "：武器握点 位置误差 " + posErr.ToString("F4") + " 旋转误差 " + rotErr.ToString("F2") + "°");
                }
                bool modelClean = true;
                foreach (var r in asset.GetComponentsInChildren<Renderer>(true))
                {
                    bool active = IsActiveInAsset(r.transform);
                    foreach (var mat in r.sharedMaterials)
                    {
                        if (IsEmptySlot(mat))
                        {
                            if (active) { defaultActive++; fail.Add(name + "：活动渲染器 " + r.name + " 有空材质槽"); }
                            else defaultSlots++;
                            continue;
                        }
                        if (BuildingLibraryBuilder.UrpProblem(mat.shader) != null)
                        {
                            fail.Add(name + "：活动渲染器 " + r.name + " 的材质 " + mat.name + " 在 URP 下不出图（" + mat.shader.name + "）");
                            if (active) modelClean = false;
                        }
                    }
                }
                if (modelClean) clean++;
            }
            if (bigListed != HumanoidAnimTuning.BigMonsterNames.Length)
                fail.Add("大体形怪物名单里有 " + (HumanoidAnimTuning.BigMonsterNames.Length - bigListed) + " 个不在生物库里（名单在 HumanoidAnimTuning.BigMonsterNames）");
            foreach (var a in BowAssignments)
                if (!bowModels.Contains(a.Model)) fail.Add(a.Model + "：换弓名单里有它，但手上没有弓（跑菜单 9）");

            // 整包入库清单：每个模型都在清单指定的类别下、是源角色 prefab 的变体、按清单拿/不拿武器、立绘在场
            int planned = 0;
            var noPortrait = new List<string>();
            foreach (var p in FantasyRivalsPlan)
            {
                string prefabPath = p.CategoryRoot + "/" + RivalsWorld + "/" + p.Id + "/" + p.Id + ".prefab";
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (asset == null) { fail.Add(p.Id + "：清单里有它，但不在库里 " + prefabPath + "（跑菜单 11）"); continue; }
                planned++;
                // 这一批的入库口径：别的角色的网格节点摘干净（库里原有各批是原样留着的——同一 prefab 里别的角色停用不出图，
                // 那是既有状态，不在这里判；本批入库时摘掉，实例上少 8～10 个停用的蒙皮渲染器）
                foreach (var t in asset.GetComponentsInChildren<Transform>(true))
                    if (t.parent == asset.transform && !t.gameObject.activeSelf && t.GetComponent<Renderer>() != null)
                        fail.Add(p.Id + "：根下留着停用的网格节点 " + t.name + "（入库时没摘干净，重跑菜单 11）");
                var src = PrefabUtility.GetCorrespondingObjectFromSource(asset.transform);
                if (src == null || src.name != p.Id) fail.Add(p.Id + "：不是源角色 prefab 的变体（基底 " + (src != null ? src.name : "无") + "）");
                var weapon = FindWeapon(asset);
                if (string.IsNullOrEmpty(p.Weapon))
                {
                    if (weapon != null) fail.Add(p.Id + "：清单里不拿武器，手上却有 " + DescribeWeapon(weapon));
                }
                else if (weapon == null) fail.Add(p.Id + "：清单里有武器 " + p.Weapon + "，手上没有");
                else
                {
                    var mf = weapon.GetComponent<MeshFilter>();
                    string mesh = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : "";
                    if (mesh != p.Weapon) fail.Add(p.Id + "：手上的武器是 " + (mesh.Length > 0 ? mesh : "（无网格）") + "，清单是 " + p.Weapon);
                }
                if (!File.Exists(Path.Combine(ProjectRoot, prefabPath.Substring(0, prefabPath.Length - ".prefab".Length) + ".png")))
                    noPortrait.Add(p.Id + "：立绘缺失（prefab+同名 png 齐全才进模型名单；跑菜单 13）");
            }

            // 弓的位姿读数（持弓待机下，Animator 真播放）：弓手攻击不播片段（2026-12-09 晚用户定案），弓只在待机位姿里出现，
            // 没有「弓面朝前、弓身竖直」这类可断言的语义——这里量三项读数备查（弓身离竖直 / 弓面·前向 / 握把离左手），
            // 硬判只有「握把在左手里」。位姿常量取自动画骨架（BowLocalEuler 的注释）。
            if (bowModels.Count > 0)
            {
                var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
                try
                {
                    var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(HumanoidBattleAnimBuilder.ControllerPath);
                    float minTilt = 999f, maxTilt = 0f, minFacing = 1f, maxFacing = -1f, worstGrip = 0f;
                    string worstName = "";
                    foreach (var modelName in bowModels)
                    {
                        string idleState = "Idle_" + HumanoidAnimTuning.BowFamily + "_Base_" + HumanoidUnitAnimator.InferStyle(modelName);
                        var idle = ctrl != null ? ctrl.layers[0].stateMachine.states.FirstOrDefault(s => s.state.name == idleState).state : null;
                        var idleClip = idle != null ? idle.motion as AnimationClip : null;
                        if (idleClip == null) { fail.Add(modelName + "：控制器里没有持弓待机 " + idleState + "（先跑 Tools/Synty模型/人形战斗动画/1）"); continue; }
                        var dir = SyntyLibrary.CreatureModelDirs().FirstOrDefault(d => Path.GetFileName(d) == modelName);
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(SyntyLibrary.PrefabPathOf(dir)), scene);
                        var an = go.GetComponent<Animator>();
                        an.applyRootMotion = false;
                        an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        an.enabled = true;
                        an.Rebind();
                        an.Play(Animator.StringToHash(idleState), 0, 0.4f); // 待机循环的 40% 相位
                        an.Update(0f); an.Update(0f); an.Update(0f);
                        var w = FindWeapon(go);
                        var handL = an.GetBoneTransform(HumanBodyBones.LeftHand);
                        if (w == null || handL == null) { fail.Add(modelName + "：实例上取不到弓或左手骨"); UnityEngine.Object.DestroyImmediate(go); continue; }
                        float tilt = Vector3.Angle(w.up, Vector3.up);
                        float facing = Vector3.Dot(w.forward, go.transform.forward);
                        float grip = Vector3.Distance(w.position, handL.position) + Mathf.Abs(Vector3.Dot(handL.position - w.position, w.up));
                        if (grip > 0.3f) fail.Add(modelName + "：持弓待机下握把离左手 " + grip.ToString("F2") + "m（上限 0.30）");
                        minTilt = Mathf.Min(minTilt, tilt); maxTilt = Mathf.Max(maxTilt, tilt);
                        minFacing = Mathf.Min(minFacing, facing); maxFacing = Mathf.Max(maxFacing, facing);
                        if (grip > worstGrip) { worstGrip = grip; worstName = modelName; }
                        UnityEngine.Object.DestroyImmediate(go);
                    }
                    sb.Append("弓位姿读数（持弓待机，").Append(bowModels.Count).Append(" 把）：弓身离竖直 ").Append(minTilt.ToString("F1")).Append("–").Append(maxTilt.ToString("F1"))
                      .Append("°、弓面·前向 ").Append(minFacing.ToString("F2")).Append("–").Append(maxFacing.ToString("F2")).Append("、握把离左手最大 ")
                      .Append(worstGrip.ToString("F3")).Append("m（上限 0.30）@ ").Append(worstName).Append('\n');
                }
                finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }
            }

            sb.Append("模型 ").Append(models).Append("｜近战武器 ").Append(weapons).Append(" 个，握点达定案值 ").Append(gripOk)
              .Append("｜弓 ").Append(bows).Append(" 把，位姿达定案值 ").Append(bowOk)
              .Append("｜无武器 ").Append(unarmed + bigUnarmed + pending.Count).Append("（大体形怪物 ").Append(bigUnarmed).Append("/").Append(HumanoidAnimTuning.BigMonsterNames.Length)
              .Append("，无人机形骨架 ").Append(unarmed).Append("，带人形骨架 ").Append(pending.Count).Append("）")
              .Append("｜整包清单在库 ").Append(planned).Append('/').Append(FantasyRivalsPlan.Length)
              .Append("｜武器种类 拳脚 ").Append(kinds[WeaponKind.Fist]).Append(" / 剑 ").Append(kinds[WeaponKind.Sword]).Append(" / 弓 ").Append(kinds[WeaponKind.Bow])
              .Append(" / 法杖 ").Append(kinds[WeaponKind.Staff])
              .Append("｜活动渲染器材质在 URP 下全部可渲染的模型 ").Append(clean).Append('/').Append(models)
              .Append("｜非活动渲染器默认材质槽 ").Append(defaultSlots).Append('\n');
            // 拳脚与法杖点名（剑是多数，只计数；弓在上面逐把复核了）
            foreach (var k in new[] { WeaponKind.Fist, WeaponKind.Staff })
                sb.Append("  ").Append(HumanoidAnimTuning.KindLabel(k)).Append(" ").Append(kindNames[k].Count).Append(" 个：")
                  .Append(string.Join("，", kindNames[k].ToArray())).Append('\n');
            sb.Append(fail.Count == 0 ? "  结论：全部通过\n" : "  结论：" + fail.Count + " 项未通过\n");
            foreach (var f in fail) sb.Append("  ✗ ").Append(f).Append('\n');
            foreach (var p in pending) sb.Append("  · 待定 ").Append(p).Append('\n');
            foreach (var p in noPortrait) sb.Append("  · 缺立绘 ").Append(p).Append('\n');
            return sb.ToString();
        }

        [MenuItem("Tools/Synty模型/生物模型/5 自检")]
        public static void MenuSelfCheck() => Debug.Log(SelfCheck());
    }
}
