using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace SyntyModels
{
    /// <summary>
    /// 结界建筑库生成器（2026-12-09，用户定案：结界与生物同做法——从资源包构建单元里取塔/基站类建筑，
    /// 要模型和立绘）。
    ///
    /// 产物（勿手改名单；单个建筑的比例/朝向可在变体上手工微调，运行时不覆写根变换）：
    ///   · <see cref="BuildingRoot"/>/&lt;世界观&gt;/&lt;建筑名&gt;/&lt;建筑名&gt;.prefab —— 源 prefab 的**变体**：
    ///     根变换烘入归一化（底面中心落到原点、统一高度 <see cref="TargetHeight"/>、水平占地不超过
    ///     <see cref="MaxFootprint"/>），碰撞体/粒子/灯光/LOD/动画等移除（战场点选射线要穿到格面；
    ///     粒子灯光会让包围盒与立绘口径不一致），URP 下不出图的材质换成 <see cref="MaterialDir"/> 里的
    ///     URP Lit 副本（见 <see cref="UrpProblem"/>）；
    ///   · 同目录同名 png —— 立绘（隔离工程按卡面 barrier 圆形窗口出的透明图，导入设置对齐生物立绘）；
    ///   · <see cref="ManifestPath"/> —— 建筑名单（#buildings 数据源；与 MonsterRigAssets.BuildingNames /
    ///     YooCollectRules.RigModelAddress / YooPackBuilder.RefreshBuildingManifest 同源——改一处须几处一起改）。
    ///
    /// 输入 = 暂存计划（.ztmp/synty_enchant/import，2026-12-09 一次性产出；入库后库自洽，不依赖该目录）：
    ///   buildings.txt  建筑 | 世界观 | 类目 | 包 | 源 prefab GUID | 立绘绝对路径 | 源空间包围盒 min/max | 源名
    ///                  | 立绘取景时不可见的渲染器名（;分隔，可空——入库时在变体上禁用）
    ///                  （包围盒 = 源 prefab 根落在原点时的**世界**包围盒，只含看得见的网格渲染器）
    ///   sources.txt    源文件绝对路径 | 入库路径（Sources/&lt;包短名&gt;/&lt;包内相对路径&gt;，连原 .meta 一起拷，
    ///                  GUID 不变；包里已有同 GUID 的资产——含 Assets/Packages 里整包导入的 Sci-Fi Space /
    ///                  Polygon Generic——直接引用，不重复拷）。
    ///
    /// 菜单：0 干跑报告 → 1 导入（源文件→变体→立绘→名单）→ 2 只重建变体 → 3 自检 → 4 量生物参照（只读，统一大小的参照读数）。
    /// 各步骤幂等；变体/立绘步骤支持分段（start/count），供编辑器外按小批调用（单次调用有超时）。
    /// </summary>
    public static class BuildingLibraryBuilder
    {
        public const string LibraryRoot = "Assets/Art/SyntyMonsters";
        /// <summary>结界建筑库根：Building/&lt;世界观&gt;/&lt;建筑名&gt;/（与 Humanoid / NonHumanoid 平级，同在 MonsterRig 组内）。</summary>
        public const string BuildingRoot = LibraryRoot + "/Building";
        /// <summary>建筑名单（双源：MonsterRigAssets.BuildingsAddress——改一处须两处一起改）。</summary>
        public const string ManifestPath = LibraryRoot + "/_buildings.txt";
        /// <summary>转成 URP Lit 的材质副本（本工程自有的派生资产；下划线开头的目录不算世界观）。</summary>
        public const string MaterialDir = BuildingRoot + "/_Materials";
        /// <summary>统一高度（米）。2026-12-09 用户定案「结界统一大小，以目前最大的生物为对照，缩放到近似的大小」：
        /// 参照 = 生物库最大者 SM_Chr_Kaiju_02（按包围盒体积）的身高 2.46。量法见 <see cref="MeasureCreatureReference"/>
        ///（2026-12-09 实测 151 个模型：身高最小 1.09 / 中位 1.95 / 最大 2.77；全息龙 rig 渲染器飘在原点外 45 米，剔除）。
        /// 生物库换了模型后重跑该菜单，按新读数改这里。</summary>
        public const float TargetHeight = 2.46f;
        /// <summary>占地兜底上限（米）= 同一参照生物的包围盒最大边 3.53。只有极扁的建筑（高/宽 &lt; 0.7）按统一高度放大后
        /// 会超过它，才被压低；其余建筑高度一律到位。调小可减少宽建筑压到相邻地格（地格间距 1.905）。</summary>
        public const float MaxFootprint = 3.53f;
        /// <summary>计划目录（工程根下，已进 .gitignore）。</summary>
        public const string PlanDir = ".ztmp/synty_enchant/import";
        /// <summary>立绘导入设置模板：与生物立绘逐项对齐（textureType / spriteMode / mip / alpha / npot / maxTextureSize…）。</summary>
        public const string PortraitTemplatePath = LibraryRoot + "/Humanoid/Norse/SM_Chr_Chief_01_Black/SM_Chr_Chief_01_Black.png";

        static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static readonly Regex GuidLine = new Regex("^guid: ([0-9a-f]{32})", RegexOptions.Multiline);
        /// <summary>URP 会画的 pass（LightMode 标签，标签值大小写不统一须忽略大小写比）。</summary>
        static readonly HashSet<string> UrpLightModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly", "Universal2D", "UniversalGBuffer",
            "DepthOnly", "DepthNormals", "DepthNormalsOnly", "MotionVectors",
        };
        /// <summary>Built-in 管线的前向 pass（LightMode 标签）——URP 不认；出现即说明这是 Built-in 光照着色器。</summary>
        static readonly HashSet<string> BuiltinForwardModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ForwardBase", "ForwardAdd", "Deferred", "Vertex", "VertexLMRGBM", "VertexLM", "PrePassBase", "PrePassFinal",
        };

        sealed class Plan
        {
            public string Id, World, Kind, Pack, BaseGuid, Portrait, SourceName;
            /// <summary>看得见的网格在源 prefab 根落于原点时的世界包围盒（隔离工程实测，整张透明的面片不计）。</summary>
            public Bounds Local;
            /// <summary>立绘取景时判为不可见的渲染器名（如充电站上方那块透明全息片）——入库时在变体上禁用，
            /// 让战场包围盒（头顶数值/光环环）与立绘口径一致。</summary>
            public string[] Hidden = new string[0];
            public string Dir => BuildingRoot + "/" + World + "/" + Id;
            public string PrefabPath => Dir + "/" + Id + ".prefab";
            public string PngPath => Dir + "/" + Id + ".png";
        }

        static string Guard()
        {
            if (EditorApplication.isPlaying) return "中止：编辑器在播放中";
            if (EditorApplication.isCompiling) return "中止：编辑器在编译";
            if (EditorApplication.isUpdating) return "中止：编辑器在导入/刷新资产";
            return null;
        }

        static List<Plan> LoadPlan()
        {
            var list = new List<Plan>();
            foreach (var line in File.ReadAllLines(Path.Combine(ProjectRoot, PlanDir, "buildings.txt")))
            {
                if (line.Length == 0) continue;
                var f = line.Split('\t');
                if (f.Length < 13) throw new InvalidDataException("buildings.txt 列数不对（须 13–14 列）：" + line);
                var min = new Vector3(float.Parse(f[6], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[7], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[8], System.Globalization.CultureInfo.InvariantCulture));
                var max = new Vector3(float.Parse(f[9], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[10], System.Globalization.CultureInfo.InvariantCulture), float.Parse(f[11], System.Globalization.CultureInfo.InvariantCulture));
                var p = new Plan
                {
                    Id = f[0], World = f[1], Kind = f[2], Pack = f[3], BaseGuid = f[4], Portrait = f[5], SourceName = f[12],
                    Local = new Bounds { min = min, max = max },
                };
                if (f.Length >= 14)
                    p.Hidden = f[13].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (p.Local.size.x <= 0f || p.Local.size.y <= 0f || p.Local.size.z <= 0f)
                    throw new InvalidDataException("包围盒退化：" + p.Id);
                list.Add(p);
            }
            return list;
        }

        /// <summary>库内全部建筑名（目录名.prefab + 同名 png 齐全；Ordinal 排序——与 YooPackBuilder / MonsterRigAssets 同口径）。</summary>
        public static List<string> ListBuildings()
        {
            var names = new List<string>();
            if (!Directory.Exists(BuildingRoot)) return names;
            foreach (var world in Directory.GetDirectories(BuildingRoot))
            {
                if (Path.GetFileName(world).StartsWith("_", StringComparison.Ordinal)) continue; // _Materials 之类的非世界观目录
                foreach (var dir in Directory.GetDirectories(world))
                {
                    var n = Path.GetFileName(dir);
                    if (File.Exists(dir + "/" + n + ".prefab") && File.Exists(dir + "/" + n + ".png"))
                        names.Add(n);
                }
            }
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        // ---- ① 源文件 -----------------------------------------------------------------------------------

        /// <summary>把计划里的源文件拷进 Sources/（连原 .meta，GUID 不变）。GUID 已在工程里的直接跳过。
        /// 幂等：已拷过的再跑不重复。</summary>
        public static string ImportSources(bool dryRun)
        {
            var g = Guard();
            if (g != null) return g;
            int copied = 0, present = 0;
            long bytes = 0;
            var problems = new List<string>();
            foreach (var line in File.ReadAllLines(Path.Combine(ProjectRoot, PlanDir, "sources.txt")))
            {
                if (line.Length == 0) continue;
                var f = line.Split('\t');
                string src = f[0], dst = f[1];
                if (!dst.StartsWith(LibraryRoot + "/Sources/", StringComparison.Ordinal))
                {
                    problems.Add("入库路径不在 Sources 下：" + dst);
                    continue;
                }
                if (!File.Exists(src) || !File.Exists(src + ".meta"))
                {
                    problems.Add("源文件或 .meta 缺失：" + src);
                    continue;
                }
                var m = GuidLine.Match(File.ReadAllText(src + ".meta"));
                if (!m.Success)
                {
                    problems.Add("源 .meta 没有 guid：" + src);
                    continue;
                }
                string guid = m.Groups[1].Value;
                string existing = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.IsNullOrEmpty(existing))
                {
                    present++;
                    string existingAbs = Path.Combine(ProjectRoot, existing);
                    if (File.Exists(existingAbs) && new FileInfo(existingAbs).Length != new FileInfo(src).Length)
                        problems.Add("GUID " + guid + " 工程内已有但字节数不同（按工程内为准，未覆盖）：" + existing);
                    continue;
                }
                if (File.Exists(dst))
                {
                    problems.Add("目标已在但 GUID 不同（未覆盖）：" + dst);
                    continue;
                }
                bytes += new FileInfo(src).Length;
                if (dryRun)
                {
                    copied++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(ProjectRoot, dst)));
                File.Copy(src, Path.Combine(ProjectRoot, dst), false);
                File.Copy(src + ".meta", Path.Combine(ProjectRoot, dst) + ".meta", false);
                copied++;
            }
            if (!dryRun && copied > 0)
                AssetDatabase.Refresh();
            return "[结界建筑源文件] " + (dryRun ? "干跑 " : "") + "新拷 " + copied + " 件 "
                   + (bytes / 1024f / 1024f).ToString("F1") + " MB，工程内已有（同 GUID 引用）" + present + " 件，问题 "
                   + problems.Count + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "");
        }

        // ---- ② 材质：URP 下能不能出图 -------------------------------------------------------------------

        /// <summary>着色器在 URP 下能不能出图：null=能；否则返回不能的原因。
        /// 判据：① 至少一个 subshader 的管线标签为空或 UniversalPipeline；② pass 满足其一——有 URP 认的 LightMode
        ///（UrpLightModes），或「有无标签的 pass（= SRPDefaultUnlit）且全着色器没有 Built-in 前向 pass」。
        /// 无标签的 pass 不能单独作数：Built-in 表面着色器常带一个无标签的抓屏 pass（如包里的晶体），只认它会误判。
        /// Built-in 的 Standard / 表面着色器只有 ForwardBase 等 pass → 判不能（URP 下渲染成洋红）。</summary>
        public static string UrpProblem(Shader sh)
        {
            if (sh == null) return "着色器缺失";
            if (sh.name == "Hidden/InternalErrorShader") return "着色器不在工程里";
            if (sh.subshaderCount == 0 || sh.passCount == 0) return "没有 pass";
            bool urpSubshader = false, urpPass = false, untagged = false, builtinForward = false;
            var none = default(ShaderTagId);
            var rpTag = new ShaderTagId("RenderPipeline");
            var lmTag = new ShaderTagId("LightMode");
            for (int s = 0; s < sh.subshaderCount; s++)
            {
                var rp = sh.FindSubshaderTagValue(s, rpTag);
                if (rp == none || rp.name == "UniversalPipeline") urpSubshader = true;
            }
            for (int p = 0; p < sh.passCount; p++)
            {
                var lm = sh.FindPassTagValue(p, lmTag);
                if (lm == none) untagged = true;
                else if (UrpLightModes.Contains(lm.name)) urpPass = true;
                else if (BuiltinForwardModes.Contains(lm.name)) builtinForward = true;
            }
            if (!urpSubshader) return "只有其它管线的 subshader（" + sh.name + "）";
            return urpPass || (untagged && !builtinForward) ? null : "没有 URP 可用的 pass（" + sh.name + " 是 Built-in 管线着色器）";
        }

        static Shader LitShader => Shader.Find("Universal Render Pipeline/Lit");

        static bool CopyTex(Material src, Material dst, string srcName, string dstName)
        {
            if (!src.HasProperty(srcName)) return false;
            var t = src.GetTexture(srcName);
            dst.SetTexture(dstName, t);
            dst.SetTextureScale(dstName, src.GetTextureScale(srcName));
            dst.SetTextureOffset(dstName, src.GetTextureOffset(srcName));
            return t != null;
        }

        static float GetFloat(Material m, string name, float fallback)
            => m.HasProperty(name) ? m.GetFloat(name) : fallback;

        static Color GetColor(Material m, string name, Color fallback)
            => m.HasProperty(name) ? m.GetColor(name) : fallback;

        /// <summary>半透明（URP Lit 的 Surface=Transparent；alphaClip=true 同时开 alpha 裁切）。</summary>
        static void SetTransparent(Material m, bool alphaClip, float cutoff = 0.5f)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (alphaClip)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", cutoff);
                m.EnableKeyword("_ALPHATEST_ON");
            }
        }

        /// <summary>通用搬运（Built-in Standard → URP Lit，同 Unity 官方 Render Pipeline Converter 的 StandardUpgrader）：
        /// _MainTex→_BaseMap、_Color→_BaseColor、_Glossiness(×_GlossMapScale)→_Smoothness、金属度/法线/遮蔽/自发光贴图原样；
        /// _Mode 1=alpha 裁切、2/3=半透明。没有这些属性的着色器按同名属性能取到多少搬多少。</summary>
        static void FromStandard(Material src, Material lit)
        {
            CopyTex(src, lit, "_BaseMap", "_BaseMap");
            CopyTex(src, lit, "_MainTex", "_BaseMap");
            lit.SetColor("_BaseColor", GetColor(src, "_BaseColor", GetColor(src, "_Color", Color.white)));
            float smooth = GetFloat(src, "_Smoothness", GetFloat(src, "_Glossiness", 0.5f));
            if (CopyTex(src, lit, "_MetallicGlossMap", "_MetallicGlossMap"))
            {
                lit.EnableKeyword("_METALLICSPECGLOSSMAP");
                smooth *= GetFloat(src, "_GlossMapScale", 1f);
            }
            lit.SetFloat("_Smoothness", smooth);
            lit.SetFloat("_Metallic", GetFloat(src, "_Metallic", 0f));
            if (CopyTex(src, lit, "_BumpMap", "_BumpMap"))
            {
                lit.SetFloat("_BumpScale", GetFloat(src, "_BumpScale", 1f));
                lit.EnableKeyword("_NORMALMAP");
            }
            if (CopyTex(src, lit, "_OcclusionMap", "_OcclusionMap"))
                lit.SetFloat("_OcclusionStrength", GetFloat(src, "_OcclusionStrength", 1f));
            var emission = GetColor(src, "_EmissionColor", Color.black);
            bool emissionMap = CopyTex(src, lit, "_EmissionMap", "_EmissionMap");
            lit.SetColor("_EmissionColor", emission);
            if (emissionMap || emission.maxColorComponent > 0.05f) lit.EnableKeyword("_EMISSION");
            float mode = GetFloat(src, "_Mode", 0f);
            if (mode >= 2f) SetTransparent(lit, false);
            else if (mode >= 1f) SetTransparent(lit, true, GetFloat(src, "_Cutoff", 0.5f));
        }

        /// <summary>近似配方（包里的晶体是 Built-in 表面着色器：深浅色渐变+折射+不透明度衰减，URP 下不出图）——
        /// 取浅色当固有色、不透明度抬到看得清的档、同色自发光，做成半透明晶体。观感可直接调生成的材质资产。</summary>
        static void FromCrystalShader(Material src, Material lit)
        {
            var shallow = GetColor(src, "_ShalowColor1", Color.clear);
            var c = shallow.maxColorComponent > 0.01f ? shallow : GetColor(src, "_DeepColor", Color.cyan);
            c.a = Mathf.Clamp(GetFloat(src, "_Opacity", 0.3f) + 0.35f, 0.2f, 0.95f);
            lit.SetColor("_BaseColor", c);
            lit.SetFloat("_Smoothness", GetFloat(src, "_Smoothness", 0.5f));
            lit.SetFloat("_Metallic", 0f);
            var e = c;
            e.a = 1f;
            lit.SetColor("_EmissionColor", e * 0.6f);
            lit.EnableKeyword("_EMISSION");
            SetTransparent(lit, false);
        }

        /// <summary>把 URP 下不出图的材质换成 <see cref="MaterialDir"/>/&lt;原名&gt;_URP.mat；已存在则复用（rebuild=true 时
        /// 原地重写属性——保住 GUID，别的变体上的引用不断）。返回该用的材质（不用换 = 原件）。</summary>
        static Material ConvertMaterial(Material src, bool rebuild, string problem, List<string> notes)
        {
            var lit = LitShader;
            if (lit == null)
            {
                notes.Add("找不到 Universal Render Pipeline/Lit——未转换 " + src.name);
                return src;
            }
            string path = MaterialDir + "/" + src.name + "_URP.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null && !rebuild) return existing;
            var m = new Material(lit) { name = src.name + "_URP" };
            bool crystal = src.shader != null && src.shader.name == "SyntyStudios/CrystalShader";
            if (crystal) FromCrystalShader(src, m);
            else FromStandard(src, m);
            if (existing != null)
            {
                existing.shader = lit;
                existing.CopyPropertiesFromMaterial(m);
                existing.renderQueue = m.renderQueue;
                existing.SetOverrideTag("RenderType", m.GetTag("RenderType", false, ""));
                EditorUtility.SetDirty(existing);
                notes.Add("材质转 URP Lit（重写）：" + src.name + "（" + problem + "）→ " + path);
                return existing;
            }
            Directory.CreateDirectory(Path.Combine(ProjectRoot, MaterialDir));
            AssetDatabase.CreateAsset(m, path);
            notes.Add("材质转 URP Lit：" + src.name + "（" + problem + "）→ " + path + (crystal ? "（晶体近似配方）" : ""));
            return m;
        }

        // ---- ③ 变体 -------------------------------------------------------------------------------------

        static bool Strippable(Component c)
        {
            return c is Collider || c is Rigidbody || c is ParticleSystem || c is ParticleSystemRenderer
                   || c is TrailRenderer || c is Light || c is LODGroup || c is Animator || c is Animation || c is AudioSource;
        }

        /// <summary>t 的子树（含自身）里是否只有名单内的渲染器（没有别的可见件）——是才能整节点停用。</summary>
        static bool HiddenOnly(Transform t, string[] hidden)
        {
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
                if (System.Array.IndexOf(hidden, r.name) < 0) return false;
            return true;
        }

        /// <summary>逐个建筑建变体：根变换烘归一化 + 移除非外观件 + 材质转 URP。rebuild=false 时已存在且基底正确的跳过。
        /// start/count 分段处理计划里的第 start 个起 count 个（单次调用有超时时分批用）。</summary>
        public static string BuildVariants(bool dryRun, bool rebuild, int start = 0, int count = int.MaxValue)
        {
            var g = Guard();
            if (g != null) return g;
            var plans = LoadPlan();
            int end = Math.Min(plans.Count, start + Math.Max(0, count));
            int made = 0, kept = 0;
            var problems = new List<string>();
            var notes = new List<string>();
            var scene = EditorSceneManager.NewPreviewScene(); // 隔离场景：不往打开的场景里放东西，不弄脏场景
            try
            {
                for (int pi = Math.Min(start, plans.Count); pi < end; pi++)
                {
                    var p = plans[pi];
                    string basePath = AssetDatabase.GUIDToAssetPath(p.BaseGuid);
                    if (string.IsNullOrEmpty(basePath))
                    {
                        problems.Add(p.Id + "：源 prefab 不在工程里（GUID " + p.BaseGuid + "）——先跑 1 导入的源文件步骤");
                        continue;
                    }
                    if (!rebuild && File.Exists(Path.Combine(ProjectRoot, p.PrefabPath)))
                    {
                        var old = AssetDatabase.LoadAssetAtPath<GameObject>(p.PrefabPath);
                        var src = old != null ? PrefabUtility.GetCorrespondingObjectFromSource(old.transform) : null;
                        string srcGuid = string.Empty;
                        if (src != null) AssetDatabase.TryGetGUIDAndLocalFileIdentifier(src, out srcGuid, out long _);
                        if (old != null && srcGuid == p.BaseGuid)
                        {
                            kept++;
                            continue;
                        }
                        problems.Add(p.Id + "：已有变体但基底不是计划的源 prefab（" + srcGuid + "），未动");
                        continue;
                    }
                    if (dryRun)
                    {
                        made++;
                        continue;
                    }
                    var baseAsset = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
                    if (baseAsset == null)
                    {
                        problems.Add(p.Id + "：源 prefab 加载失败 " + basePath);
                        continue;
                    }
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(baseAsset, scene);
                    try
                    {
                        inst.name = p.Id;
                        var rt = inst.transform;
                        Vector3 baseScale = rt.localScale;
                        if ((baseScale - Vector3.one).magnitude > 1e-4f || rt.localRotation != Quaternion.identity)
                            notes.Add(p.Id + "：源根变换非单位（scale " + baseScale.ToString("F3") + " rot " + rt.localEulerAngles.ToString("F1") + "）");
                        var b = p.Local;
                        // 统一大小：高度对齐最大生物；占地超过兜底上限（极扁的才触发）才改成按占地缩
                        float s = Mathf.Min(TargetHeight / b.size.y, MaxFootprint / Mathf.Max(b.size.x, b.size.z));
                        // 计划包围盒 = 源根落于原点时的世界包围盒 → 根缩放 s 倍后，把底面中心 c 挪到原点：position = −s·c
                        //（根旋转不动：q = R(B⊙p) 缩放后仍是 q 的 s 倍）
                        Vector3 c = new Vector3(b.center.x, b.min.y, b.center.z);
                        rt.localScale = baseScale * s;
                        rt.position = -c * s;
                        // 丢脚本的组件（包里带的演示脚本不在本工程）：逐个 GameObject 清掉，免得变体带 Missing Script
                        foreach (var tr in inst.GetComponentsInChildren<Transform>(true))
                            while (tr.GetComponents<Component>().Any(x => x == null))
                                GameObjectUtility.RemoveMonoBehavioursWithMissingScript(tr.gameObject);
                        int stripped = 0;
                        foreach (var comp in inst.GetComponentsInChildren<Component>(true))
                        {
                            if (comp == null || !Strippable(comp)) continue;
                            UnityEngine.Object.DestroyImmediate(comp);
                            stripped++;
                        }
                        int swapped = 0;
                        int hiddenCount = 0;
                        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                        {
                            if (System.Array.IndexOf(p.Hidden, r.name) >= 0)
                            {
                                // 立绘取景时不可见的面片：整节点停用，战场包围盒（头顶数值/光环环）才与立绘口径一致。
                                // 只关 Renderer.enabled 不够——运行时按 GetComponentsInChildren<Renderer> 量包围盒，
                                // 关着的渲染器照样报自己的网格包围盒，头顶数值会被顶高。节点下还有别的渲染器时才退回只关渲染器
                                if (r.transform != inst.transform && HiddenOnly(r.transform, p.Hidden)) r.gameObject.SetActive(false);
                                else r.enabled = false;
                                hiddenCount++;
                            }
                            var mats = r.sharedMaterials;
                            bool changed = false;
                            for (int i = 0; i < mats.Length; i++)
                            {
                                var m = mats[i];
                                if (m == null) continue;
                                string problem = UrpProblem(m.shader);
                                if (problem == null) continue;
                                mats[i] = ConvertMaterial(m, rebuild, problem, notes);
                                changed = true;
                                swapped++;
                            }
                            if (changed) r.sharedMaterials = mats;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(ProjectRoot, p.PrefabPath)));
                        PrefabUtility.SaveAsPrefabAsset(inst, p.PrefabPath);
                        made++;
                        notes.Add(p.Id + "：scale " + s.ToString("F4") + " → 高 " + (b.size.y * s).ToString("F2")
                                  + " 占地 " + (Mathf.Max(b.size.x, b.size.z) * s).ToString("F2") + "，移除非外观件 " + stripped
                                  + "，换材质 " + swapped + (hiddenCount > 0 ? "，禁用不可见面片 " + hiddenCount : ""));
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(inst);
                    }
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return "[结界建筑变体] " + (dryRun ? "干跑 " : "") + "第 " + start + "–" + (end - 1) + " 个：新建 " + made + "，已有跳过 " + kept
                   + "，问题 " + problems.Count + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "")
                   + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
        }

        // ---- ④ 立绘 -------------------------------------------------------------------------------------

        /// <summary>立绘导入设置与生物立绘逐项一致（模板 = PortraitTemplatePath）。
        /// sprite 网格类型/挤出/轴心等只在 TextureImporterSettings 上，整份从模板抄；压缩与平台上限在导入器上另抄。</summary>
        static void CopyPortraitSettings(TextureImporter from, TextureImporter to)
        {
            var s = new TextureImporterSettings();
            from.ReadTextureSettings(s);
            to.SetTextureSettings(s);
            to.maxTextureSize = from.maxTextureSize;
            to.textureCompression = from.textureCompression;
            to.alphaSource = from.alphaSource;
        }

        static bool SamePortraitSettings(TextureImporter a, TextureImporter b)
        {
            if (a == null || b == null) return false;
            var sa = new TextureImporterSettings();
            var sbc = new TextureImporterSettings();
            a.ReadTextureSettings(sa);
            b.ReadTextureSettings(sbc);
            return sa.textureType == sbc.textureType && sa.spriteMode == sbc.spriteMode && sa.spriteMeshType == sbc.spriteMeshType
                   && sa.spriteExtrude == sbc.spriteExtrude && sa.alphaIsTransparency == sbc.alphaIsTransparency
                   && sa.mipmapEnabled == sbc.mipmapEnabled && sa.sRGBTexture == sbc.sRGBTexture && sa.readable == sbc.readable
                   && sa.npotScale == sbc.npotScale && a.maxTextureSize == b.maxTextureSize && a.textureCompression == b.textureCompression;
        }

        /// <summary>拷立绘并对齐导入设置；overwrite=false 时已在库里的只对齐设置。start/count 分段（同 BuildVariants）。</summary>
        public static string ImportPortraits(bool dryRun, bool overwrite, int start = 0, int count = int.MaxValue)
        {
            var g = Guard();
            if (g != null) return g;
            var template = AssetImporter.GetAtPath(PortraitTemplatePath) as TextureImporter;
            if (template == null) return "中止：立绘导入模板缺失 " + PortraitTemplatePath;
            var plans = LoadPlan();
            int end = Math.Min(plans.Count, start + Math.Max(0, count));
            int copied = 0, aligned = 0;
            var problems = new List<string>();
            for (int pi = Math.Min(start, plans.Count); pi < end; pi++)
            {
                var p = plans[pi];
                string dstAbs = Path.Combine(ProjectRoot, p.PngPath);
                bool exists = File.Exists(dstAbs);
                if (exists && !overwrite)
                {
                    var cur = AssetImporter.GetAtPath(p.PngPath) as TextureImporter;
                    if (cur != null && !SamePortraitSettings(cur, template))
                    {
                        if (!dryRun)
                        {
                            CopyPortraitSettings(template, cur);
                            cur.SaveAndReimport();
                        }
                        aligned++;
                    }
                    if (cur == null) problems.Add(p.Id + "：立绘文件已在但未导入（" + p.PngPath + "）");
                    continue;
                }
                if (!File.Exists(p.Portrait))
                {
                    problems.Add(p.Id + "：立绘缺失 " + p.Portrait);
                    continue;
                }
                if (dryRun)
                {
                    copied++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dstAbs));
                File.Copy(p.Portrait, dstAbs, true);
                AssetDatabase.ImportAsset(p.PngPath);
                var imp = AssetImporter.GetAtPath(p.PngPath) as TextureImporter;
                if (imp == null)
                {
                    problems.Add(p.Id + "：立绘导入后拿不到 TextureImporter");
                    continue;
                }
                CopyPortraitSettings(template, imp);
                imp.SaveAndReimport();
                copied++;
            }
            return "[结界建筑立绘] " + (dryRun ? "干跑 " : "") + "第 " + start + "–" + (end - 1) + " 个：新拷 " + copied + "，导入设置对齐 " + aligned
                   + "，问题 " + problems.Count + (problems.Count > 0 ? "\n" + string.Join("\n", problems) : "");
        }

        // ---- ⑤ 名单 -------------------------------------------------------------------------------------

        public static string WriteManifest()
        {
            var g = Guard();
            if (g != null) return g;
            var names = ListBuildings();
            if (names.Count == 0) return "中止：Building/ 下没有完整建筑目录（prefab+同名png），不写空名单";
            File.WriteAllText(Path.Combine(ProjectRoot, ManifestPath), string.Join("\n", names) + "\n");
            AssetDatabase.ImportAsset(ManifestPath);
            return "[结界建筑名单] " + names.Count + " 个 → " + ManifestPath;
        }

        public static string ImportAll(bool dryRun, bool rebuildVariants, bool overwritePortraits)
        {
            var sb = new StringBuilder();
            sb.AppendLine(ImportSources(dryRun));
            sb.AppendLine(BuildVariants(dryRun, rebuildVariants));
            sb.AppendLine(ImportPortraits(dryRun, overwritePortraits));
            if (!dryRun)
                sb.AppendLine(WriteManifest());
            return sb.ToString();
        }

        // ---- 自检 ---------------------------------------------------------------------------------------

        /// <summary>渲染包围盒（实例须在已加载的场景里）：口径与战场运行时一致——节点链上全激活的网格渲染器都算，
        /// 不看 Renderer.enabled（关着的渲染器在运行时照样报自己的网格包围盒，会把头顶数值顶高——所以「不可见面片」
        /// 在变体上是整节点停用，不是只关渲染器）。粒子不算。</summary>
        static bool MeshBounds(GameObject root, out Bounds b)
        {
            b = new Bounds();
            bool has = false;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                bool on = true;
                for (var t = r.transform; t != null; t = t.parent)
                    if (!t.gameObject.activeSelf) { on = false; break; }
                if (!on) continue;
                var rb = r.bounds;
                if (rb.size.sqrMagnitude < 1e-10f) continue;
                if (has) b.Encapsulate(rb);
                else { b = rb; has = true; }
            }
            return has;
        }

        /// <summary>组件序列化数据里直接引用到的资产路径（材质/网格等；场景内对象引用不算）。
        /// prefab 血缘字段（m_CorrespondingSourceObject 指向基底里的对应对象）不算内容引用——展开它等于把基底
        /// 整份依赖（含已移除碰撞体引用的凸包）又捞回来。</summary>
        static void CollectAssetRefs(UnityEngine.Object obj, HashSet<string> paths)
        {
            var so = new SerializedObject(obj);
            var p = so.GetIterator();
            while (p.Next(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (p.propertyPath == "m_CorrespondingSourceObject" || p.propertyPath == "m_PrefabInstance" || p.propertyPath == "m_PrefabAsset") continue;
                var o = p.objectReferenceValue;
                if (o == null) continue;
                string ap = AssetDatabase.GetAssetPath(o);
                if (!string.IsNullOrEmpty(ap)) paths.Add(ap);
            }
        }

        /// <summary>数据层自检（不截图）：① 目录完整+全库名字唯一 ② 名单与目录一致、不混进生物名单
        /// ③ 变体关系与根名 ④ 归一化（计划数学校验 + 预览场景实测包围盒）⑤ 无碰撞体/粒子/灯光、无丢脚本、
        /// 材质在 URP 下可渲染 ⑥ 立绘导入设置与生物立绘一致 ⑦ 变体留存组件的依赖无缺失 ⑧ Sources 下 prefab+同名 png 成对的计数。
        /// verbose=true 时每个建筑附一行实测读数。</summary>
        public static string SelfCheck(bool verbose = false)
        {
            var g = Guard();
            if (g != null) return g;
            var sb = new StringBuilder();
            var fail = new List<string>();
            var info = new List<string>();
            Action<bool, string> check = (ok, msg) => { if (!ok) fail.Add(msg); };

            // ① 目录
            var creatureNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sub in new[] { "Humanoid", "NonHumanoid" })
            {
                string root = LibraryRoot + "/" + sub;
                if (!Directory.Exists(root)) continue;
                if (sub == "Humanoid")
                    foreach (var world in Directory.GetDirectories(root))
                        foreach (var dir in Directory.GetDirectories(world))
                            creatureNames.Add(Path.GetFileName(dir));
                else
                    foreach (var dir in Directory.GetDirectories(root))
                        creatureNames.Add(Path.GetFileName(dir));
            }
            var incomplete = new List<string>();
            var dup = new List<string>();
            var allDirs = new List<string>();
            if (Directory.Exists(BuildingRoot))
                foreach (var world in Directory.GetDirectories(BuildingRoot))
                {
                    if (Path.GetFileName(world).StartsWith("_", StringComparison.Ordinal)) continue;
                    foreach (var dir in Directory.GetDirectories(world))
                    {
                        var n = Path.GetFileName(dir);
                        allDirs.Add(n);
                        bool prefab = File.Exists(dir + "/" + n + ".prefab"), png = File.Exists(dir + "/" + n + ".png");
                        if (!prefab || !png) incomplete.Add(n + (prefab ? "" : "(缺prefab)") + (png ? "" : "(缺png)"));
                        if (creatureNames.Contains(n)) dup.Add(n);
                    }
                }
            var names = ListBuildings();
            check(names.Count > 0, "① 建筑目录为空");
            check(incomplete.Count == 0, "① 残缺目录：" + string.Join(",", incomplete));
            check(dup.Count == 0, "① 与生物库重名：" + string.Join(",", dup));
            check(allDirs.Count == allDirs.Distinct().Count(), "① 建筑名跨世界观重复（地址=裸名必须唯一）");

            // ② 名单
            var manifest = File.Exists(Path.Combine(ProjectRoot, ManifestPath))
                ? File.ReadAllLines(Path.Combine(ProjectRoot, ManifestPath)).Where(x => x.Trim().Length > 0).ToList()
                : new List<string>();
            check(manifest.SequenceEqual(names), "② _buildings.txt 与目录不一致（名单 " + manifest.Count + " / 目录 " + names.Count + "）");
            string creatureManifest = LibraryRoot + "/_manifest.txt";
            var leak = File.Exists(Path.Combine(ProjectRoot, creatureManifest))
                ? File.ReadAllLines(Path.Combine(ProjectRoot, creatureManifest)).Count(x => names.Contains(x.Trim()))
                : 0;
            check(leak == 0, "② 生物名单 _manifest.txt 混入建筑 " + leak + " 个");

            // ⑧ Sources 下 prefab+同名 png 成对：会被 CollectRigComplete 当模型收录并占裸名地址
            int paired = 0;
            var pairedClash = new List<string>();
            string sourcesRoot = Path.Combine(ProjectRoot, LibraryRoot, "Sources");
            if (Directory.Exists(sourcesRoot))
                foreach (var pf in Directory.GetFiles(sourcesRoot, "*.prefab", SearchOption.AllDirectories))
                {
                    if (!File.Exists(Path.ChangeExtension(pf, ".png"))) continue;
                    paired++;
                    var stem = Path.GetFileNameWithoutExtension(pf);
                    if (names.Contains(stem) || creatureNames.Contains(stem)) pairedClash.Add(stem);
                }
            check(pairedClash.Count == 0, "⑧ Sources 下成对 prefab+png 与库内模型撞名：" + string.Join(",", pairedClash));
            info.Add("Sources 下 prefab+同名 png 成对 " + paired + " 组（会被当模型收录）");

            // 逐建筑
            var planById = new Dictionary<string, Plan>();
            foreach (var p in LoadPlan()) planById[p.Id] = p;
            var template = AssetImporter.GetAtPath(PortraitTemplatePath) as TextureImporter;
            int variantOk = 0, mathOk = 0, normOk = 0, stripOk = 0, matOk = 0, pngOk = 0, depOk = 0, baseOutside = 0;
            int uniformOk = 0;                    // 高度到位（≥ TargetHeight 的 98%）的建筑数
            var capped = new List<string>();      // 没到位的：被占地上限压低的
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var n in names)
                {
                    string prefabPath = null;
                    foreach (var world in Directory.GetDirectories(BuildingRoot))
                        if (File.Exists(world + "/" + n + "/" + n + ".prefab")) prefabPath = world + "/" + n + "/" + n + ".prefab";
                    if (prefabPath == null) { check(false, n + "：prefab 找不到"); continue; }
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                    if (asset == null) { check(false, n + "：prefab 加载失败"); continue; }
                    bool isVariant = PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Variant;
                    if (isVariant) variantOk++;
                    check(isVariant, n + "：不是 prefab 变体");

                    // ④a 计划数学校验：变体根变换把「计划包围盒」映射成 底面贴地 / 底面中心在原点 / 不超上限
                    GameObject root = null;
                    List<string> missingDeps = null;
                    try
                    {
                        root = PrefabUtility.LoadPrefabContents(prefabPath);
                        check(root.name == n, n + "：根名 " + root.name + " ≠ 目录名");
                        string line = null;
                        Plan plan;
                        if (planById.TryGetValue(n, out plan))
                        {
                            var baseTr = PrefabUtility.GetCorrespondingObjectFromSource(root.transform) as Transform;
                            var rt = root.transform;
                            var k = new Vector3(baseTr != null && baseTr.localScale.x != 0f ? rt.localScale.x / baseTr.localScale.x : 0f,
                                                baseTr != null && baseTr.localScale.y != 0f ? rt.localScale.y / baseTr.localScale.y : 0f,
                                                baseTr != null && baseTr.localScale.z != 0f ? rt.localScale.z / baseTr.localScale.z : 0f);
                            var b = plan.Local;
                            var min = Vector3.Scale(k, b.min) + rt.localPosition;
                            var max = Vector3.Scale(k, b.max) + rt.localPosition;
                            var ctr = (min + max) * 0.5f;
                            bool math = Mathf.Abs(min.y) <= 0.02f && Mathf.Abs(ctr.x) <= 0.03f && Mathf.Abs(ctr.z) <= 0.03f
                                        && (max - min).y <= TargetHeight * 1.02f && Mathf.Max((max - min).x, (max - min).z) <= MaxFootprint * 1.03f
                                        && Mathf.Abs(k.x - k.y) <= 1e-3f && Mathf.Abs(k.x - k.z) <= 1e-3f;
                            if (math) mathOk++;
                            check(math, n + "：归一化（计划校验）不达标 min=" + min.ToString("F3") + " size=" + (max - min).ToString("F3"));
                            line = n + " | k " + k.x.ToString("F4") + " | 计划 高 " + (max - min).y.ToString("F2") + " 占地 "
                                   + Mathf.Max((max - min).x, (max - min).z).ToString("F2");
                        }
                        else check(false, n + "：不在计划里（buildings.txt）——无法校验归一化");

                        int bad = root.GetComponentsInChildren<Component>(true).Count(c => c != null && Strippable(c));
                        int missing = 0;
                        foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                            missing += tr.GetComponents<Component>().Count(c => c == null);
                        if (bad == 0 && missing == 0) stripOk++;
                        check(bad == 0 && missing == 0, n + "：残留非外观件 " + bad + " / 丢脚本 " + missing);

                        int badMat = 0;
                        var reasons = new List<string>();
                        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                        {
                            foreach (var m in r.sharedMaterials)
                            {
                                if (m == null) { badMat++; reasons.Add("材质缺失"); continue; }
                                var why = UrpProblem(m.shader);
                                if (why == null) continue;
                                badMat++;
                                if (!reasons.Contains(why)) reasons.Add(why);
                            }
                        }
                        if (badMat == 0) matOk++;
                        check(badMat == 0, n + "：URP 下不出图的材质 " + badMat + "（" + string.Join("；", reasons) + "）");

                        // ⑦ 依赖：变体里**留下的**组件引用到的资产（连同它们的下游：贴图/着色器）必须都在工程里。
                        //    整份依赖表里加载不了的，若只被已移除的组件用到（如碰撞体引用包脚本存的凸包网格——
                        //    包脚本不在本工程），不算
                        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var c in root.GetComponentsInChildren<Component>(true))
                            if (c != null) CollectAssetRefs(c, needed);
                        var direct = new List<string>(needed);
                        foreach (var d in direct)
                        {
                            // 变体内部的互相引用（父子/同件节点）解析出来的就是变体自己的路径——展开它等于把
                            // 基底整份依赖（含已移除碰撞体引用的凸包）又捞回来，跳过
                            if (string.Equals(d, prefabPath, StringComparison.OrdinalIgnoreCase)) { needed.Remove(d); continue; }
                            foreach (var dd in AssetDatabase.GetDependencies(d, true))
                                needed.Add(dd);
                        }
                        missingDeps = new List<string>();
                        foreach (var d in needed)
                            if (!d.StartsWith("Library/", StringComparison.OrdinalIgnoreCase) && AssetDatabase.LoadMainAssetAtPath(d) == null)
                                missingDeps.Add(d);
                    }
                    finally
                    {
                        if (root != null) PrefabUtility.UnloadPrefabContents(root);
                    }
                    if (missingDeps != null && missingDeps.Count == 0) depOk++;
                    check(missingDeps != null && missingDeps.Count == 0, n + "：依赖缺失 " + (missingDeps == null ? "?" : string.Join(",", missingDeps)));

                    // ④b 预览场景实测：变体实例化后，看得见的网格包围盒
                    GameObject inst = null;
                    try
                    {
                        inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                        Bounds mb;
                        if (MeshBounds(inst, out mb))
                        {
                            bool norm = Mathf.Abs(mb.min.y) <= 0.03f && Mathf.Abs(mb.center.x) <= 0.05f && Mathf.Abs(mb.center.z) <= 0.05f
                                        && mb.size.y <= TargetHeight * 1.02f && Mathf.Max(mb.size.x, mb.size.z) <= MaxFootprint * 1.03f;
                            if (norm) normOk++;
                            check(norm, n + "：归一化（实测包围盒）不达标 min=" + mb.min.ToString("F3") + " size=" + mb.size.ToString("F3"));
                            // 统一高度读数：到位（≥ 目标 98%）记数，没到位的点名（应只有被占地上限压低的极扁建筑）
                            if (mb.size.y >= TargetHeight * 0.98f) uniformOk++;
                            else capped.Add(n + " 高 " + mb.size.y.ToString("F2") + " 占地 " + Mathf.Max(mb.size.x, mb.size.z).ToString("F2"));
                            if (verbose) info.Add(n + " | 实测 min.y " + mb.min.y.ToString("F3") + " 高 " + mb.size.y.ToString("F2") + " 占地 "
                                                  + Mathf.Max(mb.size.x, mb.size.z).ToString("F2") + " 中心 (" + mb.center.x.ToString("F2") + "," + mb.center.z.ToString("F2") + ")");
                        }
                        else check(false, n + "：实例化后没有可见网格渲染器");
                    }
                    finally
                    {
                        if (inst != null) UnityEngine.Object.DestroyImmediate(inst);
                    }

                    // 基底落在 Sources/ 之外（整包导入的 Assets/Packages，本机资产、不进版本库）——只计数汇报
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(asset.transform);
                    string basePath = src != null ? AssetDatabase.GetAssetPath(src) : null;
                    if (!string.IsNullOrEmpty(basePath) && !basePath.StartsWith(LibraryRoot + "/Sources/", StringComparison.Ordinal)) baseOutside++;

                    string pngPath = Path.ChangeExtension(prefabPath, ".png");
                    var imp = AssetImporter.GetAtPath(pngPath) as TextureImporter;
                    var t2 = AssetDatabase.LoadAssetAtPath<Texture2D>(pngPath);
                    bool png = SamePortraitSettings(imp, template) && t2 != null && t2.width == 1024 && t2.height == 1024;
                    if (png) pngOk++;
                    check(png, n + "：立绘缺失或导入设置与生物立绘不一致");
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            check(variantOk == names.Count, "③ 全部是变体：" + variantOk + "/" + names.Count);
            check(mathOk == names.Count, "④ 归一化（计划校验）：" + mathOk + "/" + names.Count);
            check(normOk == names.Count, "④ 归一化（实测包围盒：底面贴地·底面中心在原点·高≤" + TargetHeight + "·占地≤" + MaxFootprint + "）：" + normOk + "/" + names.Count);
            info.Insert(1, "统一高度 " + TargetHeight + " 到位：" + uniformOk + "/" + names.Count
                        + (capped.Count > 0 ? "；被占地上限压低 " + capped.Count + " 个：" + string.Join("，", capped.ToArray()) : ""));
            check(stripOk == names.Count, "⑤ 无碰撞体/粒子/灯光/LOD、无丢脚本：" + stripOk + "/" + names.Count);
            check(matOk == names.Count, "⑤ 材质齐全且 URP 下可渲染：" + matOk + "/" + names.Count);
            check(depOk == names.Count, "⑦ 变体留存组件的依赖无缺失：" + depOk + "/" + names.Count);
            check(pngOk == names.Count, "⑥ 立绘 1024² 且导入设置与生物立绘一致：" + pngOk + "/" + names.Count);
            info.Insert(0, "基底在 Sources/ 之外（整包导入的 Assets/Packages，本机资产）：" + baseOutside + "/" + names.Count);

            sb.AppendLine("[结界建筑库自检] 建筑 " + names.Count + " 个，失败 " + fail.Count);
            foreach (var f in fail) sb.AppendLine("  ✗ " + f);
            foreach (var i in info) sb.AppendLine("  · " + i);
            return sb.ToString();
        }

        /// <summary>量生物库当参照（只读）：逐个实例化量渲染包围盒，报体积最大者的身高与占地、身高分布。
        /// 剔除有渲染器中心离原点超过 20 米的模型（全息龙 rig 的渲染器飘在原点外 45 米，量出的包围盒不是它的体型）。
        /// <see cref="TargetHeight"/> / <see cref="MaxFootprint"/> 的来历；生物库换模型后重跑，按新读数改常量。
        /// 注意量的是绑定姿势的包围盒（双臂平举），横向读数比游戏里站姿宽。</summary>
        public static string MeasureCreatureReference()
        {
            var g = Guard();
            if (g != null) return g;
            var rows = new List<Tuple<string, string, Vector3>>(); // 世界观, 名字, size
            var skipped = new List<string>();
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                Action<string, string> visit = (path, world) =>
                {
                    var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (asset == null) return;
                    var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset, scene);
                    try
                    {
                        Bounds b = new Bounds();
                        bool has = false, far = false;
                        foreach (var r in inst.GetComponentsInChildren<Renderer>())
                        {
                            var wb = r.bounds;
                            if (wb.size.sqrMagnitude < 1e-10f || float.IsNaN(wb.size.x)) continue;
                            if (wb.center.magnitude > 20f) far = true;
                            if (has) b.Encapsulate(wb); else { b = wb; has = true; }
                        }
                        if (far || !has) skipped.Add(Path.GetFileNameWithoutExtension(path) + (far ? "（渲染器离原点超 20 米）" : "（无渲染器）"));
                        else rows.Add(Tuple.Create(world, Path.GetFileNameWithoutExtension(path), b.size));
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst); }
                };
                foreach (var w in Directory.GetDirectories(LibraryRoot + "/Humanoid"))
                    foreach (var d in Directory.GetDirectories(w))
                    {
                        var n = Path.GetFileName(d);
                        if (File.Exists(d + "/" + n + ".prefab")) visit(d + "/" + n + ".prefab", Path.GetFileName(w));
                    }
                foreach (var d in Directory.GetDirectories(LibraryRoot + "/NonHumanoid"))
                {
                    var n = Path.GetFileName(d);
                    if (File.Exists(d + "/" + n + ".prefab")) visit(d + "/" + n + ".prefab", "NonHumanoid");
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
            var sb = new StringBuilder();
            sb.AppendLine("[生物参照实测] 模型 " + rows.Count + " 个，剔除 " + skipped.Count + " 个：" + string.Join("，", skipped.ToArray()));
            if (rows.Count == 0) return sb.ToString();
            var byVolume = new List<Tuple<string, string, Vector3>>(rows);
            byVolume.Sort((a, b2) => (b2.Item3.x * b2.Item3.y * b2.Item3.z).CompareTo(a.Item3.x * a.Item3.y * a.Item3.z));
            var top = byVolume[0];
            sb.AppendLine("  体积最大：" + top.Item2 + "（" + top.Item1 + "）身高 " + top.Item3.y.ToString("F2") + "，占地 " + Mathf.Max(top.Item3.x, top.Item3.z).ToString("F2")
                          + "（X " + top.Item3.x.ToString("F2") + " × Z " + top.Item3.z.ToString("F2") + "）→ TargetHeight / MaxFootprint 照这两个数填");
            var heights = rows.ConvertAll(r => r.Item3.y);
            heights.Sort();
            sb.AppendLine("  身高：最小 " + heights[0].ToString("F2") + "，中位 " + heights[heights.Count / 2].ToString("F2") + "，P90 "
                          + heights[(int)(heights.Count * 0.9)].ToString("F2") + "，最大 " + heights[heights.Count - 1].ToString("F2"));
            var byHeight = new List<Tuple<string, string, Vector3>>(rows);
            byHeight.Sort((a, b2) => b2.Item3.y.CompareTo(a.Item3.y));
            var tall = new List<string>();
            for (int i = 0; i < Mathf.Min(4, byHeight.Count); i++) tall.Add(byHeight[i].Item2 + " " + byHeight[i].Item3.y.ToString("F2"));
            sb.AppendLine("  身高前 4：" + string.Join("，", tall.ToArray()));
            sb.AppendLine("  现行常量：TargetHeight " + TargetHeight + "，MaxFootprint " + MaxFootprint);
            return sb.ToString();
        }

        [MenuItem("Tools/Synty模型/结界建筑/0 干跑报告")]
        public static void MenuReport() => Debug.Log(ImportAll(true, false, false) + "\n" + SelfCheck());

        [MenuItem("Tools/Synty模型/结界建筑/1 导入建筑库（源→变体→立绘→名单）")]
        public static void MenuImport() => Debug.Log(ImportAll(false, false, false));

        [MenuItem("Tools/Synty模型/结界建筑/2 只重建变体")]
        public static void MenuRebuildVariants() => Debug.Log(BuildVariants(false, true));

        [MenuItem("Tools/Synty模型/结界建筑/3 自检")]
        public static void MenuSelfCheck() => Debug.Log(SelfCheck());

        [MenuItem("Tools/Synty模型/结界建筑/4 量生物参照（只读）")]
        public static void MenuMeasureCreatures() => Debug.Log(MeasureCreatureReference());
    }
}
