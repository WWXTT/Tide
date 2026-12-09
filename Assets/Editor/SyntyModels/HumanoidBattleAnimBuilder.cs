using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CardCore;
using MonsterRig;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace SyntyModels
{
    /// <summary>
    /// 人形战斗动画控制器生成器（2026-12-09，用户定案：人形用资源包动画、同义动作多备几组）。
    ///
    /// 输入 = Synty ANIMATION 包片段（只导了战斗要用的原地版 FBX，在
    /// Assets/Art/SyntyMonsters/Sources/{SwordCombat,GoblinLocomotion,BowCombat}/…）：
    ///   Sword Combat：        待机 1 / 待机小动作 3 / 攻击 10（重·轻连击 A/B/C、重挥、突刺、轻刺、跃击）/
    ///                        受击 8（反应·踉跄 × 前后左右）/ 死亡 4；
    ///   Goblin Locomotion：  待机 1 / 小动作 3 / 走·跑·冲刺（原地）；
    ///   Bow Combat：         受击 14 / 死亡 10（男女各一套，只分给对应性别的模型；弓专用攻击/待机不取）。
    ///
    /// 输出（一对产物，不手改）：
    ///   · <see cref="ControllerPath"/>：第 0 层平铺状态，无过渡，状态名 = {Kind}_{Family}_{Variant}[_Femn|_Masc]；
    ///   · <see cref="TablePath"/>：状态表——AnimatorController 是编辑器类型，运行时读不到状态，驱动器
    ///     HumanoidUnitAnimator 按表寻址（HumanoidAnimTable），倍速/起始偏移/循环/性别/套随表下发。
    ///
    /// 分组（状态名前缀，运行时约定）：Idle_*（循环待机）/ Fidget_*（一次性待机小动作）/ Attack_* / Hit_* /
    /// Death_*（一次性，播完定格）/ Walk_*（循环）。分套（第二段）= 姿态族：待机与小动作的起止姿态绑在
    /// 同一套上（实测：剑包小动作起止贴剑待机姿，哥布林小动作起止贴哥布林站立姿，两姿相差 80°+），
    /// 驱动器只让单位播自己待机那套的小动作；攻击/受击/死亡/走跑不分套，人人可播。
    ///
    /// 攻击状态：资源包攻击 FBX 自带 WindUp / Hit / FollowThrough 分段。取接触帧 = 蓄力段末 + 挥击段的一半
    /// （ContactHitShare），按 HumanoidAnimTuning.AttackTiming 算出「倍速 + 起始偏移」，让接触帧落在编舞器的
    /// 命中节拍上（长前摇只保留末段，不整段快进）：倍速烘进状态，起始偏移只随状态表下发、由驱动器起播时带入；
    /// 死亡状态按 HumanoidAnimTuning.DeathSpeed 提速。
    /// 循环标记：待机/走跑片段的 loopTime 按归类表置位（与包内标记一致时不动、不重导入）。
    ///
    /// 片段名以包内实际为准（包内起名并不规整：HeavyFlourish01 的片段名没有 01、HeavyCombo01C 的蓄力段
    /// 少一个下划线、个别 Bow 片段名与文件名不符）——主片段取与文件同名者，没有就取最长的一段。
    ///
    /// 菜单：0 干跑报告（Logs/HumanoidBattleAnimReport.txt）→ 1 重建控制器 + 状态表 → 2 挂到人形模型。
    /// 增减片段 = 把 FBX 拷进上述目录并在 <see cref="Rules"/> 加一条归类正则，重跑 1、2。
    /// </summary>
    public static class HumanoidBattleAnimBuilder
    {
        public const string ControllerPath = "Assets/Art/SyntyMonsters/Animation/BattleHumanoid.controller";
        /// <summary>状态表（Configs 组，地址=文件名；与 HumanoidAnimTable.ConfigRelativePath 同一文件——改一处须两处一起改）。</summary>
        public const string TablePath = "Assets/Configs/HumanoidBattleAnim.json";
        public const string LibraryRoot = "Assets/Art/SyntyMonsters";
        /// <summary>片段根：其下所有 FBX 都参与归类（未命中任何规则 = 不进控制器，报告点名）。</summary>
        public const string ClipRoot = LibraryRoot + "/Sources";
        /// <summary>接触帧在挥击段（Hit 分段）内的位置：0=挥击开始、0.5=挥到一半。</summary>
        public const float ContactHitShare = 0.5f;
        /// <summary>报告落工程根下 Logs/（按 Assets 上级定位，不依赖进程工作目录——批处理/命令行启动时工作目录不定）。</summary>
        static readonly string ProjectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string ReportPath => Path.Combine(ProjectRoot, "Logs", "HumanoidBattleAnimReport.txt");

        enum Kind { Idle, Fidget, Attack, Hit, Death, Walk }

        sealed class Entry
        {
            public string File, ClipName, StateName, Style, Family, Pack;
            public Kind Kind;
            public bool Loop;
            public AnimationClip Clip;
            public float Speed = 1f, CycleOffset;
            /// <summary>接触帧在片段内的秒数（蓄力段末 + 挥击段一半；仅攻击）——自检对拍用。</summary>
            public float Contact;
            public string Note = "";
            public float RealLength => Clip != null ? Clip.length * (1f - CycleOffset) / Speed : 0f;
        }

        sealed class Rule
        {
            public Regex Re;
            public Kind Kind;
            public string Family;
            public bool Loop;
            /// <summary>取最后一段捕获作 _Femn/_Masc 性别后缀。</summary>
            public bool StyleSuffix;
            public Func<Match, string> Variant;
        }

        /// <summary>片段归类表（按文件名不含扩展名匹配，命中第一条生效）。顺序 = 各组内状态编号顺序。</summary>
        static readonly Rule[] Rules =
        {
            // ---- Sword Combat（Sword 套）----
            new Rule { Re = new Regex(@"^A_Idle_Base_Sword$"),                    Kind = Kind.Idle,   Family = "Sword", Loop = true, Variant = m => "Base" },
            new Rule { Re = new Regex(@"^A_Idle_EnergeticStance01_Sword$"),       Kind = Kind.Fidget, Family = "Sword", Variant = m => "Energetic" },
            new Rule { Re = new Regex(@"^A_Idle_Flourish01_Sword$"),              Kind = Kind.Fidget, Family = "Sword", Variant = m => "Flourish" },
            // Menacing01：包内 loop 未勾、首尾差 3.4°、离基础待机 104°——是「摆出威吓架势」的一次性动作，不当循环待机
            new Rule { Re = new Regex(@"^A_Idle_Menacing01_Sword$"),             Kind = Kind.Fidget, Family = "Sword", Variant = m => "Menacing" },
            new Rule { Re = new Regex(@"^A_Attack_(.+)_Sword$"),                 Kind = Kind.Attack, Family = "Sword", Variant = m => m.Groups[1].Value },
            new Rule { Re = new Regex(@"^A_Hit_([BFLR])_(React|Stagger)_Sword$"), Kind = Kind.Hit,    Family = "Sword", Variant = m => m.Groups[2].Value + m.Groups[1].Value },
            new Rule { Re = new Regex(@"^A_Death_([BFLR])_01_Sword$"),           Kind = Kind.Death,  Family = "Sword", Variant = m => "Fall" + m.Groups[1].Value },
            // ---- Goblin Locomotion（Gbl 套：蹲姿，怪物体型用）----
            new Rule { Re = new Regex(@"^A_POLY_GBL_Idle_Standing_Neut$"),        Kind = Kind.Idle,   Family = "Gbl", Loop = true, Variant = m => "Standing" },
            new Rule { Re = new Regex(@"^A_POLY_GBL_Idle_Fidget_(.+)_Neut$"),     Kind = Kind.Fidget, Family = "Gbl", Variant = m => m.Groups[1].Value },
            new Rule { Re = new Regex(@"^A_POLY_GBL_(Walk|Run|Sprint)_F_Neut$"),  Kind = Kind.Walk,   Family = "Gbl", Loop = true, Variant = m => m.Groups[1].Value },
            // ---- Bow Combat（Bow 套：分性别受击/死亡）----
            new Rule { Re = new Regex(@"^A_POLY_BOW_Hit_(.+)_React_(Femn|Masc)$"), Kind = Kind.Hit,   Family = "Bow", StyleSuffix = true, Variant = m => m.Groups[1].Value.Replace("_", "") },
            new Rule { Re = new Regex(@"^A_POLY_BOW_Death_(.+)_(Femn|Masc)$"),      Kind = Kind.Death, Family = "Bow", StyleSuffix = true, Variant = m => m.Groups[1].Value.Replace("_", "") },
        };

        static readonly string[] PackOrder = { "SwordCombat", "GoblinLocomotion", "BowCombat" };
        /// <summary>状态表/控制器里的分组次序（待机→走跑→小动作→攻击→受击→死亡）。</summary>
        static readonly Kind[] KindOrder = { Kind.Idle, Kind.Walk, Kind.Fidget, Kind.Attack, Kind.Hit, Kind.Death };

        [MenuItem("Tools/Synty模型/人形战斗动画/0 干跑报告")]
        public static void MenuReport() => Debug.Log(Report(applyLoops: false));

        [MenuItem("Tools/Synty模型/人形战斗动画/1 重建战斗控制器和状态表")]
        public static void MenuBuild()
        {
            var entries = Collect(out var unmatched, out var problems);
            var sb = new StringBuilder();
            sb.Append(ApplyLoops(entries));
            sb.Append(BuildController(entries, unmatched, problems));
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Synty模型/人形战斗动画/2 控制器挂到人形模型")]
        public static void MenuAssign() => Debug.Log(AssignToPrefabs());

        [MenuItem("Tools/Synty模型/人形战斗动画/3 自检")]
        public static void MenuSelfCheck() => Debug.Log(SelfCheck());

        /// <summary>一键：补循环标记 → 重建控制器 + 状态表 → 挂到全部人形模型（MCP/命令行调用口）。</summary>
        public static string RebuildAll(bool assign = true)
        {
            var entries = Collect(out var unmatched, out var problems);
            var sb = new StringBuilder();
            sb.Append(ApplyLoops(entries));
            sb.Append(BuildController(entries, unmatched, problems));
            if (assign) sb.Append(AssignToPrefabs());
            var summary = sb.ToString();
            Debug.Log(summary);
            return summary;
        }

        // ------------------------------------------------------------------ 收集与归类

        /// <summary>扫片段根下全部 FBX，按文件名归类；攻击片段顺手取同 FBX 里的蓄力段/挥击段算倍速与起始偏移。</summary>
        static List<Entry> Collect(out List<string> unmatched, out List<string> problems)
        {
            unmatched = new List<string>();
            problems = new List<string>();
            var entries = new List<Entry>();
            var paths = AssetDatabase.FindAssets("t:Model", new[] { ClipRoot })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && p.Contains("/Animations/"))
                .OrderBy(p => p, StringComparer.Ordinal);
            foreach (var path in paths)
            {
                string file = Path.GetFileNameWithoutExtension(path);
                Rule rule = null; Match match = null;
                foreach (var r in Rules)
                {
                    var m = r.Re.Match(file);
                    if (m.Success) { rule = r; match = m; break; }
                }
                if (rule == null) { unmatched.Add(path); continue; }

                var clips = AssetDatabase.LoadAllAssetRepresentationsAtPath(path).OfType<AnimationClip>().ToList();
                // 主片段：与文件同名者；没有则最长的一段（攻击 FBX 的完整段最长，蓄力/挥击/收势都是它的子段）
                AnimationClip windUp = null, hitSeg = null;
                if (rule.Kind == Kind.Attack)
                {
                    windUp = clips.FirstOrDefault(c => c.name.IndexOf("WindUp", StringComparison.OrdinalIgnoreCase) >= 0);
                    hitSeg = clips.FirstOrDefault(c => c != windUp && c.name.IndexOf("Hit", StringComparison.OrdinalIgnoreCase) >= 0);
                }
                AnimationClip clip = clips.FirstOrDefault(c => c.name == file)
                    ?? clips.Where(c => c != windUp && c != hitSeg).OrderByDescending(c => c.length).FirstOrDefault();
                if (clip == null) { problems.Add("主片段缺失 " + path); continue; }
                if (!clip.humanMotion) { problems.Add("非 Humanoid 片段 " + path); continue; }

                string pack = "Other";
                foreach (var p in PackOrder) if (path.Contains("/Sources/" + p + "/")) pack = p;
                string style = rule.StyleSuffix ? match.Groups[match.Groups.Count - 1].Value : "";
                var e = new Entry
                {
                    File = path, ClipName = clip.name, Clip = clip, Kind = rule.Kind, Loop = rule.Loop,
                    Pack = pack, Family = rule.Family, Style = style,
                    StateName = rule.Kind + "_" + rule.Family + "_" + rule.Variant(match) + (style.Length > 0 ? "_" + style : ""),
                };
                if (rule.Kind == Kind.Attack)
                {
                    // 接触帧 = 蓄力段末 + 挥击段的一半；缺分段按 0 计（报告点名）
                    if (windUp == null) problems.Add("攻击片段缺蓄力段（按无蓄力处理）" + file);
                    float contact = (windUp != null ? windUp.length : 0f) + (hitSeg != null ? hitSeg.length * ContactHitShare : 0f);
                    e.Contact = contact;
                    HumanoidAnimTuning.AttackTiming(contact, clip.length, out e.Speed, out e.CycleOffset);
                    e.Note = "蓄力=" + (windUp != null ? windUp.length : 0f).ToString("F2") + "s 挥击=" + (hitSeg != null ? hitSeg.length : 0f).ToString("F2")
                           + "s speed=" + e.Speed.ToString("F2") + "x 起点=" + (e.CycleOffset * clip.length).ToString("F2") + "s";
                }
                else if (rule.Kind == Kind.Death)
                {
                    e.Speed = HumanoidAnimTuning.DeathSpeed(clip.length);
                    e.Note = "speed=" + e.Speed.ToString("F2") + "x";
                }
                entries.Add(e);
            }

            foreach (var g in entries.GroupBy(e => e.StateName).Where(g => g.Count() > 1)) problems.Add("状态名重复 " + g.Key);
            foreach (var g in entries.GroupBy(e => e.ClipName).Where(g => g.Count() > 1))
                problems.Add("片段名被多个文件共用 " + g.Key + "（状态表按片段名校验，时长不同即有一行失效）");
            return entries;
        }

        /// <summary>待机/走跑片段的循环标记按归类表置位（与包内标记一致时不动、不重导入）。</summary>
        static string ApplyLoops(List<Entry> entries)
        {
            var dirty = new Dictionary<string, ModelImporter>();
            foreach (var e in entries)
            {
                var mi = AssetImporter.GetAtPath(e.File) as ModelImporter;
                if (mi == null) continue;
                bool changed = false;
                foreach (var ca in mi.clipAnimations)
                {
                    if (ca.name != e.ClipName || ca.loopTime == e.Loop) continue;
                    ca.loopTime = e.Loop;
                    changed = true;
                }
                if (changed) dirty[e.File] = mi;
            }
            if (dirty.Count == 0) return "[HumanoidBattleAnim] 循环标记：与归类表一致，0 个 FBX 需要重导入\n";
            foreach (var kv in dirty)
            {
                kv.Value.SaveAndReimport();
                // 重导入后片段对象换了：重新取
                foreach (var e in entries)
                {
                    if (e.File != kv.Key) continue;
                    foreach (var o in AssetDatabase.LoadAllAssetRepresentationsAtPath(kv.Key))
                    {
                        var c = o as AnimationClip;
                        if (c != null && c.name == e.ClipName) e.Clip = c;
                    }
                }
            }
            return "[HumanoidBattleAnim] 循环标记：改写并重导入 " + dirty.Count + " 个 FBX\n";
        }

        // ------------------------------------------------------------------ 生成控制器 + 状态表

        static string BuildController(List<Entry> entries, List<string> unmatched, List<string> problems)
        {
            if (entries.Count == 0) return "[HumanoidBattleAnim] ABORT：没有可用的战斗片段\n";
            if (File.Exists(ControllerPath)) AssetDatabase.DeleteAsset(ControllerPath);
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            foreach (var s in sm.states) sm.RemoveState(s.state); // 去掉新建自带的空状态

            // 固定次序：分组（KindOrder）→ 状态名——控制器与状态表同序，重跑结果稳定
            var ordered = entries.OrderBy(e => Array.IndexOf(KindOrder, e.Kind)).ThenBy(e => e.StateName, StringComparer.Ordinal).ToList();
            AnimatorState firstIdle = null;
            var table = new HumanoidAnimTableRoot
            {
                controller = Path.GetFileNameWithoutExtension(ControllerPath),
                impactLead = HumanoidAnimTuning.ImpactLeadSeconds, // 编舞器按它等命中，与下面的倍速/偏移同批生成
                generatedNote = "HumanoidBattleAnimBuilder 生成，勿手改；增减片段改工具归类表后重跑",
            };
            var sb = new StringBuilder();
            sb.AppendLine("[HumanoidBattleAnim] 控制器 " + ControllerPath + "：");
            foreach (var group in ordered.GroupBy(e => e.Kind))
            {
                int row = Array.IndexOf(KindOrder, group.Key);
                sb.AppendLine("  " + group.Key + " ×" + group.Count());
                int col = 0;
                foreach (var e in group)
                {
                    // 状态机视图里按组排成一行（只是看着清楚，运行时不读坐标）
                    var st = sm.AddState(e.StateName, new Vector3(220f + 200f * col++, -80f - 90f * row));
                    st.motion = e.Clip;
                    st.speed = e.Speed;
                    // 起始偏移不烘进状态（保持 0）：驱动器起播时按表带入 CrossFade 的 normalizedTimeOffset，烘了会叠两遍
                    if (e.Kind == Kind.Idle && firstIdle == null) firstIdle = st;
                    table.states.Add(new HumanoidAnimStateRow
                    {
                        name = e.StateName, clip = e.Clip.name, family = e.Family, len = e.Clip.length,
                        speed = e.Speed, offset = e.CycleOffset, loop = e.Clip.isLooping, style = e.Style, pack = e.Pack,
                    });
                    sb.AppendLine("    " + e.StateName.PadRight(34) + " 片段=" + e.Clip.name.PadRight(40) + " len=" + e.Clip.length.ToString("F2")
                        + "s 实播=" + e.RealLength.ToString("F2") + "s loop=" + e.Clip.isLooping + (e.Note.Length > 0 ? "  " + e.Note : ""));
                }
            }
            sm.defaultState = firstIdle;
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssetIfDirty(ctrl); // 只存这一个（SaveAssets 会把并行会话的脏资产一并落盘）

            // 状态表（驱动器的运行时状态清单）——与控制器同批落盘
            Directory.CreateDirectory(Path.GetDirectoryName(TablePath));
            File.WriteAllText(TablePath, TideJson.ToJson(table, true), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(TablePath);
            sb.AppendLine("  状态表 " + TablePath + "：" + table.states.Count + " 行");
            if (unmatched.Count > 0)
            {
                sb.AppendLine("  未归类（不进控制器）" + unmatched.Count + " 个：");
                foreach (var u in unmatched) sb.AppendLine("    " + u);
            }
            foreach (var p in problems) sb.AppendLine("  [注意] " + p);
            WriteReport(sb.ToString());
            return sb.ToString();
        }

        static void WriteReport(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, text, new UTF8Encoding(false));
        }

        // ------------------------------------------------------------------ 自检

        /// <summary>自检（不改资产）：①表↔控制器一致 ②起始偏移实参口径 ③过渡时长口径
        /// ④接触帧对拍（提前量到时片内时间=接触帧）⑤驱动器状态机（攻击/受击→回待机、死亡定格、复活、
        /// 重复 Breath 不重启、头注视不累积、召唤起落）⑥走跑/暂停/小动作/攻击不连续重复/倒地只落一次
        /// ⑦分套与性别（女模型、怪物体型模型的池读数）⑧分流对账 / 命中提前量口径 / 非人形程序动画回归。
        /// 预览场景里对临时实例做编辑器内播放（Animator.Update 逐帧推进 + 驱动器 Step），全部是数据断言；
        /// 改节拍常量/片段后复验用。</summary>
        public static string SelfCheck()
        {
            var sb = new StringBuilder("[HumanoidBattleAnim] 自检（不改资产）\n");
            int fails = 0;
            void Check(bool ok, string line)
            {
                if (!ok) fails++;
                sb.Append(ok ? "  [PASS] " : "  [FAIL] ").Append(line).Append('\n');
            }

            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var table = File.Exists(TablePath) ? TideJson.FromJson<HumanoidAnimTableRoot>(File.ReadAllText(TablePath)) : null;
            if (ctrl == null || table == null || table.states.Count == 0)
                return "[HumanoidBattleAnim] ABORT：控制器或状态表缺失，先跑 1 重建战斗控制器和状态表\n";

            // ① 表 ↔ 控制器
            var states = new Dictionary<string, AnimatorState>();
            foreach (var cs in ctrl.layers[0].stateMachine.states) states[cs.state.name] = cs.state;
            int missing = 0, wrongClip = 0, wrongSpeed = 0, bakedOffset = 0;
            foreach (var row in table.states)
            {
                AnimatorState st;
                if (!states.TryGetValue(row.name, out st)) { missing++; continue; }
                var clip = st.motion as AnimationClip;
                if (clip == null || clip.name != row.clip || Mathf.Abs(clip.length - row.len) > 0.01f) wrongClip++;
                if (Mathf.Abs(st.speed - row.speed) > 1e-4f) wrongSpeed++;
                if (Mathf.Abs(st.cycleOffset) > 1e-6f) bakedOffset++;
            }
            Check(missing == 0 && states.Count == table.states.Count,
                "① 状态一一对应：表 " + table.states.Count + " 行 / 控制器 " + states.Count + " 个状态（表里有控制器没有 " + missing + "）");
            Check(table.controller == ctrl.name, "① 状态表 controller=" + table.controller + " ↔ 控制器 " + ctrl.name);
            Check(wrongClip == 0, "① 状态的片段名与时长和表一致（不符 " + wrongClip + "）");
            Check(wrongSpeed == 0, "① 状态倍速和表一致（不符 " + wrongSpeed + "）");
            Check(bakedOffset == 0, "① 起始偏移不烘进状态（由驱动器起播时带入，烘了会叠两遍；烘了 " + bakedOffset + " 个）");
            Check(Mathf.Abs(table.impactLead - HumanoidAnimTuning.ImpactLeadSeconds) < 1e-4f,
                "① 状态表命中提前量 " + table.impactLead.ToString("F2") + "s = 当前常量 " + HumanoidAnimTuning.ImpactLeadSeconds.ToString("F2")
                + "s（不等=改了常量没重跑 1）");
            foreach (var g in table.states.GroupBy(r => r.name.Split('_')[0]).OrderBy(g => g.Key, StringComparer.Ordinal))
                sb.Append("    ").Append(g.Key).Append(" ×").Append(g.Count()).Append('\n');

            // ②③④ 编辑器内播放： Animator.Play/CrossFade 的口径实测 + 接触帧对拍
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                const string sampleName = "SM_Chr_Chief_01_Black"; // 剑包站立待机套的男模型
                string samplePath = FindModelPath(sampleName) ?? FirstHumanoidPath();
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(samplePath), scene);
                var an = go.GetComponent<Animator>();
                an.applyRootMotion = false;
                an.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 预览场景没相机：不离屏剔除
                an.enabled = true;
                an.Rebind();
                Check(an.runtimeAnimatorController == ctrl, "样本 " + Path.GetFileNameWithoutExtension(samplePath) + " 的 Animator 挂着 " + ctrl.name);

                string fam = HumanoidUnitAnimator.InferIdleFamily(go.name);
                var baseIdle = table.states.FirstOrDefault(r => r.name.StartsWith("Idle_") && r.family == fam) ?? table.states.First(r => r.name.StartsWith("Idle_"));
                int idleHash = Animator.StringToHash(baseIdle.name);
                var probe = table.states.First(r => r.name.StartsWith("Attack_") && r.len > 0.4f && r.len < 1.2f && r.offset <= 0f);
                int probeHash = Animator.StringToHash(probe.name);

                // ② 起始偏移实参口径（隔离探针 2026-12-09 实测，这里在库内真模型上复验）：
                //    归一化版 CrossFade 第 4 参=片段归一化偏移（循环/非循环都是）；FixedTime 版=状态秒（片段秒÷倍速）
                an.Play(probeHash, 0, 0.2f); an.Update(0f); an.Update(0f);
                float ntPlay = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                Check(Mathf.Abs(ntPlay - 0.2f) < 0.03f, "② Play(非循环片段, 0.2) 起播=" + ntPlay.ToString("F3") + "（归一化，期望 0.200）");
                an.Play(idleHash, 0, 0.37f); an.Update(0f); an.Update(0f);
                float ntLoop = an.GetCurrentAnimatorStateInfo(0).normalizedTime % 1f;
                Check(Mathf.Abs(ntLoop - 0.37f) < 0.03f, "② Play(循环待机, 0.37) 起播相位=" + ntLoop.ToString("F3") + "（归一化相位）");
                an.Play(idleHash, 0, 0f); an.Update(0f);
                an.CrossFade(probeHash, 0.05f, 0, 0.3f); an.Update(0f);
                var nxt = an.GetNextAnimatorStateInfo(0);
                Check(nxt.shortNameHash == probeHash && Mathf.Abs(nxt.normalizedTime - 0.3f) < 0.03f,
                    "② CrossFade(非循环, 第 4 参=0.3) 目标态起播=" + nxt.normalizedTime.ToString("F3") + "（归一化，期望 0.300）");
                an.Play(idleHash, 0, 0f); an.Update(0f);
                float offStateSec = 0.3f * probe.len / probe.speed;
                an.CrossFadeInFixedTime(probeHash, 0.08f, 0, offStateSec); an.Update(0f);
                nxt = an.GetNextAnimatorStateInfo(0);
                Check(nxt.shortNameHash == probeHash && Mathf.Abs(nxt.normalizedTime - 0.3f) < 0.03f,
                    "② CrossFadeInFixedTime(非循环, 第 4 参=0.3×片长÷倍速=" + offStateSec.ToString("F3") + "s) 目标态起播=" + nxt.normalizedTime.ToString("F3")
                    + "（期望 0.300）——驱动器 OffsetArg 的前提");

                // ③ 过渡时长：FixedTime 版即秒（归一化版以出发态时长为基准，出发态随情境变，驱动器不用）
                const float dtF = 1f / 240f;
                an.Play(idleHash, 0, 0f); an.Update(0f);
                an.CrossFadeInFixedTime(probeHash, 0.08f, 0, 0f); an.Update(0f);
                int frames = 0;
                while (an.IsInTransition(0) && frames < 600) { an.Update(dtF); frames++; }
                float fadeSec = frames * dtF;
                Check(Mathf.Abs(fadeSec - 0.08f) <= dtF * 2.5f,
                    "③ CrossFadeInFixedTime 过渡 0.08s 实测 " + fadeSec.ToString("F3") + "s（待机→攻击，倍速 " + probe.speed.ToString("F2") + "）");
                an.Play(probeHash, 0, 0f); an.Update(0f);
                an.CrossFadeInFixedTime(idleHash, 0.25f, 0, 0f); an.Update(0f);
                frames = 0;
                while (an.IsInTransition(0) && frames < 600) { an.Update(dtF); frames++; }
                fadeSec = frames * dtF;
                Check(Mathf.Abs(fadeSec - 0.25f) <= dtF * 2.5f, "③ CrossFadeInFixedTime 过渡 0.25s 实测 " + fadeSec.ToString("F3") + "s（攻击→待机）");

                // ④ 接触帧对拍：按驱动器口径起播，推进一个命中提前量，片内时间应=接触帧
                var entries = Collect(out _, out _);
                float maxErr = 0f; string worst = ""; int tested = 0;
                foreach (var e in entries.Where(x => x.Kind == Kind.Attack))
                {
                    var row = table.states.FirstOrDefault(r => r.name == e.StateName);
                    if (row == null) continue;
                    an.Play(idleHash, 0, 0f); an.Update(0f);
                    an.CrossFadeInFixedTime(Animator.StringToHash(row.name), 0.08f, 0, row.offset * row.len / row.speed);
                    an.Update(0f);
                    int n = Mathf.RoundToInt(table.impactLead / dtF);
                    for (int i = 0; i < n; i++) an.Update(dtF);
                    var cur = an.GetCurrentAnimatorStateInfo(0);
                    if (cur.shortNameHash != Animator.StringToHash(row.name)) { maxErr = 99f; worst = row.name + "（提前量到时还没进入攻击态）"; continue; }
                    float err = Mathf.Abs(cur.normalizedTime * row.len - e.Contact);
                    tested++;
                    if (err > maxErr) { maxErr = err; worst = row.name; }
                }
                Check(tested > 0 && maxErr <= 0.02f + dtF * 2.2f,
                    "④ 接触帧对拍：提前量 " + table.impactLead.ToString("F2") + "s 到时，" + tested + " 个攻击片段的片内时间=接触帧（最大误差 "
                    + maxErr.ToString("F3") + "s @ " + worst + "）");

                // ⑤ 驱动器状态机
                const float dt = 1f / 60f;
                var drv = go.AddComponent<HumanoidUnitAnimator>();
                drv.Play(MonsterAction.Breath); // 编辑模式不跑 OnEnable：经 Play 触发就绪
                sb.Append("    样本读数 ").Append(drv.DebugSummary).Append('\n');
                Check(Mathf.Abs(drv.ImpactLeadSeconds - table.impactLead) < 1e-4f, "⑤ 驱动器自报命中提前量 " + drv.ImpactLeadSeconds.ToString("F2") + "s");
                bool atIdle()
                {
                    var c = an.GetCurrentAnimatorStateInfo(0);
                    return c.shortNameHash == idleHash && !an.IsInTransition(0);
                }
                void Advance(int n)
                {
                    for (int i = 0; i < n; i++) { an.Update(dt); drv.Step(dt); }
                }
                Func<float> backToIdle = () =>
                {
                    int guard = 0;
                    float tBack = -1f;
                    while (tBack < 0f && guard++ < 900) { Advance(1); if (atIdle()) tBack = guard * dt; }
                    return tBack;
                };
                foreach (var act in new[] { MonsterAction.Attack, MonsterAction.Hit })
                {
                    drv.Play(act);
                    string stateName = drv.CurrentStateName;
                    var row = table.states.FirstOrDefault(r => r.name == stateName);
                    if (row == null) { Check(false, "⑤ " + act + " 后当前状态 " + stateName + " 不在状态表"); continue; }
                    float real = row.len * (1f - row.offset) / row.speed;
                    float tBack = backToIdle();
                    Check(stateName.StartsWith(act == MonsterAction.Attack ? "Attack_" : "Hit_", StringComparison.Ordinal)
                          && tBack >= real - 0.02f && tBack <= real + 0.26f + 0.1f,
                        "⑤ " + act + " → " + stateName + "（实播 " + real.ToString("F2") + "s + 回待机过渡 0.25s），实测 " + tBack.ToString("F2") + "s 回到待机");
                }
                drv.Play(MonsterAction.FallDown);
                string deathName = drv.CurrentStateName;
                float hold = drv.DeathHoldSeconds;
                Advance(Mathf.CeilToInt((hold + 0.6f) / dt));
                var dc = an.GetCurrentAnimatorStateInfo(0);
                Check(drv.Fallen && deathName.StartsWith("Death_", StringComparison.Ordinal)
                          && dc.shortNameHash == Animator.StringToHash(deathName) && dc.normalizedTime >= 1f,
                    "⑤ FallDown → " + deathName + "：驻留 " + hold.ToString("F2") + "s 后仍定格在片尾（没循环、没回待机）");
                drv.Revive();
                Advance(Mathf.CeilToInt(0.6f / dt));
                Check(!drv.Fallen && atIdle(), "⑤ Revive → 回待机");
                float nt0 = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                drv.Play(MonsterAction.Breath); drv.Play(MonsterAction.Breath);
                Check(Mathf.Abs(an.GetCurrentAnimatorStateInfo(0).normalizedTime - nt0) < 1e-4f && atIdle(), "⑤ 重复 Play(Breath) 不重启待机循环");

                // 头注视：先暂停动画（speed=0）冻结片段自身的头部运动，剩下的变化只可能来自注视
                drv.Play(MonsterAction.Pause);
                Advance(2);
                var head = an.GetBoneTransform(HumanBodyBones.Head);
                if (head == null) Check(false, "⑤ 取不到头骨（HumanBodyBones.Head）");
                else
                {
                    Quaternion q0 = head.localRotation;
                    Vector3 target = go.transform.TransformPoint(new Vector3(3f, 1.5f, 2f)); // 右前方
                    drv.SetLookTarget(() => target);
                    Advance(90); Quaternion qA = head.localRotation;
                    Advance(90); Quaternion qB = head.localRotation;
                    Check(Quaternion.Angle(q0, qA) > 3f, "⑤ 头注视：目标在右前方，头骨转开 " + Quaternion.Angle(q0, qA).ToString("F1") + "°");
                    Check(Quaternion.Angle(qA, qB) < 0.5f, "⑤ 头注视不逐帧累积（再过 1.5s 偏转变化 " + Quaternion.Angle(qA, qB).ToString("F2") + "°）");
                    drv.SetLookTarget(null);
                    Advance(90);
                    Check(Quaternion.Angle(q0, head.localRotation) < 1.5f, "⑤ 撤销目标后头回正（残余 " + Quaternion.Angle(q0, head.localRotation).ToString("F2") + "°）");
                }
                drv.Play(MonsterAction.Breath);

                Vector3 restPos = go.transform.localPosition, restScale = go.transform.localScale;
                drv.PlaySummonPop();
                Advance(8);
                bool lifted = go.transform.localPosition.y > restPos.y + 0.1f || go.transform.localScale.x < restScale.x * 0.9f;
                Advance(70);
                bool landed = (go.transform.localPosition - restPos).magnitude < 1e-3f && (go.transform.localScale - restScale).magnitude < 1e-3f;
                Check(lifted && landed, "⑤ 召唤起落：起跳后 1.3s 回到原位原尺度");

                // ⑥ 走跑 / 暂停 / 小动作 / 攻击不连续重复 / 倒地只落一次
                drv.Play(MonsterAction.Walk);
                Advance(30);
                Check(drv.CurrentStateName.StartsWith("Walk_", StringComparison.Ordinal) && drv.CurrentAction == MonsterAction.Walk
                          && an.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(drv.CurrentStateName),
                    "⑥ Walk → " + drv.CurrentStateName);
                drv.Play(MonsterAction.Breath);
                Advance(45);
                Check(atIdle(), "⑥ 走跑后 Play(Breath) 回待机");
                drv.Play(MonsterAction.Pause);
                Advance(2);
                float ntP = an.GetCurrentAnimatorStateInfo(0).normalizedTime;
                Advance(30);
                Check(drv.CurrentAction == MonsterAction.Pause && Mathf.Abs(an.GetCurrentAnimatorStateInfo(0).normalizedTime - ntP) < 1e-4f,
                    "⑥ Pause 冻结（1.5s 内待机相位不变）");
                drv.Play(MonsterAction.Breath);
                Advance(30);
                Check(drv.CurrentAction == MonsterAction.Breath && an.GetCurrentAnimatorStateInfo(0).normalizedTime > ntP && atIdle(), "⑥ Pause 后 Play(Breath) 恢复");
                // 小动作：把计时器拨到已到期，接下来应插入本单位待机同套的小动作，播完回待机
                typeof(HumanoidUnitAnimator).GetField("_nextFidget", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(drv, Time.time - 1f);
                Advance(3);
                string fid = drv.CurrentStateName;
                var fidRow = table.states.FirstOrDefault(r => r.name == fid);
                Check(fidRow != null && fid.StartsWith("Fidget_" + baseIdle.family + "_", StringComparison.Ordinal),
                    "⑥ 小动作到期 → " + fid + "（待机同套 " + baseIdle.family + "）");
                float fidReal = fidRow != null ? fidRow.len * (1f - fidRow.offset) / fidRow.speed : 99f;
                float fBack = backToIdle();
                Check(fBack >= fidReal - 0.02f && fBack <= fidReal + 0.3f + 0.15f,
                    "⑥ 小动作 " + fid + "（实播 " + fidReal.ToString("F2") + "s + 回待机过渡 0.3s），实测 " + fBack.ToString("F2") + "s 回到待机");
                string prevAttack = ""; bool repeated = false, notIdle = false, badKind = false;
                var seen = new HashSet<string>();
                for (int i = 0; i < 12; i++)
                {
                    if (!atIdle()) notIdle = true;
                    drv.Play(MonsterAction.Attack);
                    string a = drv.CurrentStateName;
                    var aRow = table.states.FirstOrDefault(r => r.name == a);
                    if (aRow == null || !a.StartsWith("Attack_", StringComparison.Ordinal)) { badKind = true; break; }
                    if (a == prevAttack) repeated = true;
                    prevAttack = a;
                    seen.Add(a);
                    Advance(Mathf.CeilToInt((aRow.len * (1f - aRow.offset) / aRow.speed + 0.45f) / dt));
                }
                Check(!badKind && !repeated && !notIdle, "⑥ 攻击连打 12 次：每次都是攻击态、不与上一招相同、打完先回待机（用到 " + seen.Count + " 招）");
                drv.Play(MonsterAction.FallDown);
                string d1 = drv.CurrentStateName;
                Advance(20);
                drv.Play(MonsterAction.FallDown);
                Check(drv.Fallen && drv.CurrentStateName == d1 && an.GetCurrentAnimatorStateInfo(0).shortNameHash == Animator.StringToHash(d1),
                    "⑥ 倒地中重复 FallDown 不换片段（" + d1 + "）");
                drv.Revive();
                Advance(45);

                // ⑦ 分套与性别：女模型 / 怪物体型模型按名推断后的池读数
                foreach (var pair in new[]
                {
                    Tuple.Create("SM_Chr_Witch_Female_01", "Femn", "Sword", "Idle_Sword_Base"),
                    Tuple.Create("SM_Chr_Ghoul_01", "Masc", "Gbl", "Idle_Gbl_Standing"),
                })
                {
                    string pp = FindModelPath(pair.Item1);
                    if (pp == null) { Check(false, "⑦ 样本模型缺失 " + pair.Item1); continue; }
                    var g2 = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(pp), scene);
                    var d2 = g2.AddComponent<HumanoidUnitAnimator>();
                    d2.Play(MonsterAction.Breath);
                    sb.Append("    样本读数 ").Append(d2.DebugSummary).Append('\n');
                    Check(d2.Style == pair.Item2 && d2.IdleFamily == pair.Item3 && d2.CurrentStateName == pair.Item4
                              && d2.DebugSummary.Contains("/攻击10/受击15/死亡9/走跑3"),
                        "⑦ " + pair.Item1 + " → " + d2.Style + "/" + d2.IdleFamily + "，当前 " + d2.CurrentStateName);
                }

                // ⑧ 分流对账 / 命中提前量口径 / 非人形程序动画回归
                //   分流条件同 BattleFieldView.CreateUnit：根 Animator 带人形 Avatar + 控制器 → 片段动画，其余 → 程序动画
                int humanWithCtrl = 0, humanAvatar = 0, other = 0;
                foreach (var g in AssetDatabase.FindAssets("t:prefab", new[] { LibraryRoot }))
                {
                    var p = AssetDatabase.GUIDToAssetPath(g);
                    string fn = Path.GetFileNameWithoutExtension(p);
                    if (Path.GetFileName(Path.GetDirectoryName(p)) != fn) continue; // 只看模型目录里的同名 prefab
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<Animator>();
                    bool isHumanoid = a != null && a.avatar != null && a.avatar.isHuman;
                    if (!isHumanoid) { other++; continue; }
                    humanAvatar++;
                    if (a.runtimeAnimatorController != null) humanWithCtrl++;
                }
                int humanoidDirs = Directory.GetDirectories(LibraryRoot + "/Humanoid")
                    .Sum(w => Directory.GetDirectories(w).Count(d => File.Exists(Path.Combine(d, Path.GetFileName(d) + ".prefab"))));
                Check(humanAvatar == humanWithCtrl && humanWithCtrl >= humanoidDirs,
                    "⑧ 分流：带人形 Avatar 的模型 " + humanAvatar + " 个全部挂了控制器走片段动画（实测 " + humanWithCtrl
                    + "：人形目录 " + humanoidDirs + " + 非人形目录里带人形骨架的 " + (humanWithCtrl - humanoidDirs) + "），其余 " + other
                    + " 个走程序动画（没挂控制器的 " + (humanAvatar - humanWithCtrl) + "，先跑 2）");

                var impactMi = typeof(SynergyUI.BattleFieldView).GetMethod("ImpactDelayMsOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                int msNone = impactMi != null ? (int)impactMi.Invoke(null, new object[] { null }) : -1;
                int msHuman = impactMi != null ? (int)impactMi.Invoke(null, new object[] { drv }) : -1;
                int msRigExpected = Mathf.RoundToInt(RigMotionTuning.ImpactLeadSeconds * 1000f); // MonsterRigAnimator.ImpactLeadSeconds 即此常量
                Check(impactMi != null && msNone == msRigExpected && Mathf.Abs(msHuman - Mathf.RoundToInt(table.impactLead * 1000f)) == 0,
                    "⑧ 命中提前量口径：无驱动/表现缺失 " + msNone + "ms、程序动画 " + msRigExpected + "ms（原 180ms 不变）、人形 " + msHuman
                    + "ms（=状态表 " + table.impactLead.ToString("F2") + "s）");

                // 非人形回归样本：非人形目录里根 Animator 无人形 Avatar 的第一个（Hologram_Dragon / Fancy_Bot 这类）
                string nhRoot = LibraryRoot + "/NonHumanoid";
                string nhPath = Directory.Exists(nhRoot)
                    ? Directory.GetDirectories(nhRoot)
                        .Select(d => Path.Combine(d, Path.GetFileName(d) + ".prefab").Replace('\\', '/'))
                        .Where(File.Exists)
                        .FirstOrDefault(p =>
                        {
                            var a = AssetDatabase.LoadAssetAtPath<GameObject>(p).GetComponent<Animator>();
                            return a == null || a.avatar == null || !a.avatar.isHuman;
                        })
                    : null;
                if (nhPath == null) Check(false, "⑧ 非人形模型缺失（" + nhRoot + "）");
                else
                {
                    var ng = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(nhPath), scene);
                    var nr = ng.AddComponent<MonsterRigAnimator>();
                    nr.SetCatalogName(Path.GetFileNameWithoutExtension(nhPath));
                    nr.EditorTick(0f, 1f / 60f); // 编辑模式不跑 OnEnable：懒构建程序动画驱动
                    bool built = nr.Built;
                    nr.Play(MonsterAction.Attack);
                    for (int i = 0; i < 60; i++) nr.EditorTick(i * dt, dt);
                    nr.Play(MonsterAction.Hit);
                    nr.PlaySummonPop();
                    for (int i = 0; i < 90; i++) nr.EditorTick(1f + i * dt, dt);
                    nr.Play(MonsterAction.FallDown);
                    bool fell = nr.CurrentAction == MonsterAction.FallDown;
                    nr.Revive();
                    for (int i = 0; i < 60; i++) nr.EditorTick(3f + i * dt, dt);
                    sb.Append("    非人形读数 ").Append(nr.DebugSummary).Append('\n');
                    Check(built && fell && nr.CurrentAction != MonsterAction.FallDown
                              && Mathf.Abs(nr.ImpactLeadSeconds - RigMotionTuning.ImpactLeadSeconds) < 1e-6f
                              && Mathf.Abs(nr.DeathHoldSeconds - RigMotionTuning.DeathRestSeconds) < 1e-6f,
                        "⑧ 非人形程序动画回归（" + Path.GetFileNameWithoutExtension(nhPath) + "）：驱动构建=" + built + " 倒地=" + fell + " 复活复位=" + (nr.CurrentAction != MonsterAction.FallDown)
                        + " 命中 " + Mathf.RoundToInt(nr.ImpactLeadSeconds * 1000f) + "ms 死亡驻留 " + nr.DeathHoldSeconds.ToString("F2") + "s");
                }
            }
            catch (Exception ex)
            {
                fails++;
                sb.Append("  [FAIL] 自检异常 ").Append(ex).Append('\n');
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene); }

            sb.Insert("[HumanoidBattleAnim] 自检（不改资产）\n".Length, fails == 0 ? "  结论：全部通过\n" : "  结论：" + fails + " 项未通过\n");
            WriteReport(sb.ToString());
            return sb.ToString();
        }

        static string FindModelPath(string modelName)
        {
            foreach (var g in AssetDatabase.FindAssets(modelName + " t:prefab", new[] { LibraryRoot + "/Humanoid" }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (Path.GetFileNameWithoutExtension(p) == modelName) return p;
            }
            return null;
        }

        static string FirstHumanoidPath()
        {
            var g = AssetDatabase.FindAssets("t:prefab", new[] { LibraryRoot + "/Humanoid" });
            return g.Length > 0 ? AssetDatabase.GUIDToAssetPath(g[0]) : null;
        }

        // ------------------------------------------------------------------ 挂到人形模型

        /// <summary>把控制器写到模型库里「根 Animator 带人形 Avatar」的模型上：走序列化对象改两个属性
        /// （m_Controller / m_ApplyRootMotion），变体 prefab 只增覆盖项、不重存整份（diff 最小）。
        /// 挂不挂看骨架不看目录（判定同 BattleFieldView.CreateUnit：只认根上的 Animator）——非人形目录里的
        /// SM_Chr_Helper_Bot_01 带人形骨架，照挂；其余非人形/无人形 Avatar 的不动（走程序动画）。
        /// 幂等：已挂且已关根运动的跳过。</summary>
        public static string AssignToPrefabs()
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ctrl == null) return "[HumanoidBattleAnim] ABORT：控制器不存在，先跑 1 重建战斗控制器\n";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int assigned = 0, already = 0, nonHuman = 0, failed = 0;
            // 模型目录：人形逐世界观一层、非人形平铺一层
            var modelDirs = new List<string>();
            foreach (var worldDir in Directory.GetDirectories(LibraryRoot + "/Humanoid"))
                modelDirs.AddRange(Directory.GetDirectories(worldDir));
            modelDirs.AddRange(Directory.GetDirectories(LibraryRoot + "/NonHumanoid"));
            foreach (var modelDir in modelDirs)
            {
                string name = Path.GetFileName(modelDir);
                string path = modelDir.Replace('\\', '/') + "/" + name + ".prefab";
                if (!File.Exists(path)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var an = asset != null ? asset.GetComponent<Animator>() : null; // 只认根上的（CreateUnit 同口径）
                if (an == null || an.avatar == null || !an.avatar.isHuman) { nonHuman++; continue; }
                if (an.runtimeAnimatorController == ctrl && !an.applyRootMotion) { already++; continue; }
                var so = new SerializedObject(an);
                so.FindProperty("m_Controller").objectReferenceValue = ctrl;
                so.FindProperty("m_ApplyRootMotion").boolValue = false; // 片段全是原地版
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(asset);
                if (an.runtimeAnimatorController == ctrl && !an.applyRootMotion) assigned++;
                else failed++;
            }
            // 只存自己改过的资产（SaveAssets 会把并行会话的脏资产一并落盘）
            return "[HumanoidBattleAnim] 控制器挂到人形模型：新挂 " + assigned + "｜已是 " + already + "｜非人形跳过 " + nonHuman
                   + "｜失败 " + failed + "｜" + sw.ElapsedMilliseconds + " ms\n";
        }

        /// <summary>干跑报告（不改任何资产）：归类结果 + 循环标记差异。</summary>
        public static string Report(bool applyLoops)
        {
            var entries = Collect(out var unmatched, out var problems);
            var ordered = entries.OrderBy(e => Array.IndexOf(KindOrder, e.Kind)).ThenBy(e => e.StateName, StringComparer.Ordinal);
            var sb = new StringBuilder("[HumanoidBattleAnim] 干跑报告（不落盘）\n");
            foreach (var group in ordered.GroupBy(e => e.Kind))
            {
                sb.AppendLine("  " + group.Key + " ×" + group.Count());
                foreach (var e in group) sb.AppendLine("    " + e.StateName.PadRight(34) + " 片段=" + e.Clip.name.PadRight(40) + " loop=" + (e.Clip.isLooping ? 1 : 0) + "→" + (e.Loop ? 1 : 0)
                    + " len=" + e.Clip.length.ToString("F2") + "s" + (e.Note.Length > 0 ? "  " + e.Note : ""));
            }
            if (unmatched.Count > 0) { sb.AppendLine("  未归类 " + unmatched.Count + " 个"); foreach (var u in unmatched) sb.AppendLine("    " + u); }
            foreach (var p in problems) sb.AppendLine("  [注意] " + p);
            WriteReport(sb.ToString());
            return sb.ToString();
        }
    }
}
