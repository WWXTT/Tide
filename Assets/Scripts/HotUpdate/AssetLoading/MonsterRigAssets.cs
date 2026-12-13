using System;
using System.Collections.Generic;
using UnityEngine;

namespace Tide.HotUpdate
{
    /// <summary>
    /// 怪物模型库资源加载器（2026-12-09 换库：旧方块库 YGOMonstersRig 已移除，现行模型库 =
    /// Assets/Art/SyntyMonsters——带人形骨架的生物按世界观分两层：人类 Humanoid/&lt;世界观&gt;/&lt;模型名&gt;/、
    /// 非人类（怪物，2026-12-09 自 Humanoid 拆出）Monster/&lt;世界观&gt;/&lt;模型名&gt;/；结界建筑按世界观分
    /// Building/&lt;世界观&gt;/&lt;建筑名&gt;/（2026-12-09 增，
    /// 塔/基站类，见 BuildingNames），每个模型目录 = 同名 prefab + 同名 png 立绘；2026-10-18 打包换装：
    /// StreamingAssets 专包 → YooAsset MonsterRig 组）：
    /// 寻址约定不变（打包侧规则 YooCollectRules.RigModelAddress）——prefab=模型名、预览图=名#preview
    /// （多切片取 rect 面积最大者，2026-10-16 定案）、名单 TextAsset=#names（生物）/ #buildings（结界建筑）。
    /// 真机数据源=Yoo 热更包（TIDE_HYBRID_YOO 未定义时整档编译掉）；编辑器兜底 AssetDatabase 直读源目录
    /// （按模型名在库内定位，改模型即所见，免重打包——真机内容以包为准，发布前须重跑
    /// Tools/打包/YooAsset资源打包 对齐）。
    /// 失败不静默：真机生物名单空打 Error；调用方回落占位（MonsterModelResolver 占位胶囊/卡面占位图）。
    /// 建筑名单空不报错——结界没有建筑时回落三件模型，属正常态。
    /// 世界观（2026-12-10 增 <see cref="WorldOf"/>）：名单不带世界观，按名回查库内文件夹
    /// &lt;类别&gt;/&lt;世界观&gt;/&lt;模型名&gt;/ 的中间一层——只有编辑器做得到（源目录在场）；
    /// 真机无目录可查，一律 null。
    /// </summary>
    public static class MonsterRigAssets
    {
        private const string RigRootEditor = "Assets/Art/SyntyMonsters"; // 模型库根（名单生成器 YooPackBuilder 同源）
        private const string HumanoidRoot = RigRootEditor + "/Humanoid";     // 人类（人形骨架）：<世界观>/<模型名>/
        /// <summary>非人类但带人形骨架的怪物（2026-12-09 自 Humanoid 拆出，同走人形片段动画）：<世界观>/<模型名>/</summary>
        private const string MonsterRoot = RigRootEditor + "/Monster";
        private const string BuildingRoot = RigRootEditor + "/Building";     // 结界建筑：<世界观>/<建筑名>/
        /// <summary>按世界观分两层的生物类别根（人类 / 怪物）——名单扫描与按名定位都按它遍历。再增同构类别只加这里
        /// （同口径另见 YooPackBuilder.RefreshRigManifest 与编辑器工具 SyntyLibrary——改一处须几处一起改；
        /// 原平铺的 NonHumanoid/ 已随「非人形不单独作类别」于 2026-12-09 取消，这里不再扫平铺目录）。</summary>
        private static readonly string[] HumanRigRoots = { HumanoidRoot, MonsterRoot };
        /// <summary>生物名单地址（双源：editor 规则 RigModelAddress——改一处须两处一起改）</summary>
        public const string NamesAddress = "#names";
        /// <summary>结界建筑名单地址（双源：editor 规则 RigModelAddress / YooPackBuilder.RefreshBuildingManifest）</summary>
        public const string BuildingsAddress = "#buildings";
        /// <summary>预览图地址后缀（双源：editor 规则 RigModelAddress）</summary>
        public const string PreviewSuffix = "#preview";

#if TIDE_HYBRID_YOO
        private static readonly List<YooAsset.AssetHandle> _keepAlive = new List<YooAsset.AssetHandle>();
        private static readonly Dictionary<string, YooAsset.SubAssetsHandle> _previewHandles
            = new Dictionary<string, YooAsset.SubAssetsHandle>();
#endif

        private static string[] _names;
        private static string[] _buildingNames;
        private static readonly Dictionary<string, Sprite> _previewCache = new Dictionary<string, Sprite>();
#if UNITY_EDITOR
        /// <summary><see cref="WorldOf"/> 的按名缓存（含查无的 null，防逐名重扫目录）。编辑器专有——
        /// 真机没有源目录可查，WorldOf 恒 null 不走缓存。</summary>
        private static readonly Dictionary<string, string> WorldCache = new Dictionary<string, string>();
#endif

        /// <summary>关域重载（Enter Play Mode Options）时建筑名单重新扫：编辑器里两次播放之间可能刚加了建筑。
        /// 生物名单 _names 不在此列（原行为不动：内容与目录无关紧要时可沿用）。世界观缓存同批清空
        /// （2026-12-10）：两次播放之间模型可能挪了世界观文件夹，WorldOf 回查要吃到新位置。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetBuildingStatics()
        {
            _buildingNames = null;
#if UNITY_EDITOR
            WorldCache.Clear();
#endif
        }

        /// <summary>模型 prefab；null=未命中，调用方回落占位。</summary>
        public static GameObject LoadPrefab(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
#if TIDE_HYBRID_YOO
            try
            {
                if (YooAsset.YooAssets.TryGetPackage(HotUpdateAssets.DefaultPackageName, out var package))
                {
                    // 无效地址静默探测（2026-10-21 终根因：同名档拿卡名当地址——未命中属常态，
                    // 直接 LoadAssetAsync 会触发 Yoo 内部 LogError（真机仅噪音；编辑器离线包
                    // 虚拟句柄 WaitForAsyncComplete 直接炸断单位对账链——段零召唤物全没的根因）。
                    // IsLocationValid 前置=HotUpdateAssets.LoadViaYoo 同款口径）。
                    if (!package.IsLocationValid(name)) return null;
                    var handle = package.LoadAssetAsync<GameObject>(name);
                    handle.WaitForAsyncComplete();
                    if (handle.Status == YooAsset.EOperationStatus.Succeeded
                        && handle.AssetObject is GameObject viaYoo)
                    {
                        _keepAlive.Add(handle);
                        return viaYoo;
                    }
                    handle.Dispose();
                }
            }
            catch (Exception)
            {
                // 包未初始化（编辑器直启 Main），走兜底
            }
#endif
#if UNITY_EDITOR
            var dir = ModelDirEditor(name);
            return dir != null
                ? UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(dir + "/" + name + ".prefab")
                : null;
#else
            return null;
#endif
    }

#if UNITY_EDITOR
        /// <summary>编辑器兜底：按模型名定位模型目录——人类/怪物 &lt;类别&gt;/&lt;世界观&gt;/&lt;name&gt;、结界建筑
        /// Building/&lt;世界观&gt;/&lt;name&gt;（2026-12-09 增：立绘与 prefab 同这一条
        /// 定位，卡面立绘 CardArtLibrary.Load 与战场 LoadPrefab 都吃到建筑），以「同名 prefab 在场」为准；
        /// null=库内无此模型。只收裸名：卡名当模型名探测（MonsterModelResolver 同名档）是常态，带路径
        /// 分隔符的名字一律不落盘查找。</summary>
        private static string ModelDirEditor(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) return null;
            foreach (var root in HumanRigRoots)
            {
                if (!System.IO.Directory.Exists(root)) continue;
                foreach (var world in System.IO.Directory.GetDirectories(root))
                {
                    var dir = world + "/" + name;
                    if (System.IO.File.Exists(dir + "/" + name + ".prefab")) return dir;
                }
            }
            if (System.IO.Directory.Exists(BuildingRoot))
            {
                foreach (var world in System.IO.Directory.GetDirectories(BuildingRoot))
                {
                    var dir = world + "/" + name;
                    if (System.IO.File.Exists(dir + "/" + name + ".prefab")) return dir;
                }
            }
            return null;
        }

        /// <summary>目录 = 可用模型（&lt;目录名&gt;.prefab + &lt;目录名&gt;.png 齐全，同打包器
        /// YooPackBuilder.RefreshRigManifest 口径）时登记目录名。</summary>
        private static void AddModelNameIfComplete(List<string> list, string dir)
        {
            var n = System.IO.Path.GetFileName(dir);
            if (System.IO.File.Exists(dir + "/" + n + ".prefab") && System.IO.File.Exists(dir + "/" + n + ".png"))
                list.Add(n);
        }
#endif

        /// <summary>模型所在世界观（库目录 &lt;类别&gt;/&lt;世界观&gt;/&lt;模型名&gt;/ 的中间一层目录名，如 Fantasy；
        /// 结界建筑同构 Building/&lt;世界观&gt;/&lt;建筑名&gt;/）。2026-12-10 增：卡牌组合界面左栏「风格」筛选
        /// （field-art-style）的数据源——选项跟着库内现有文件夹走，不在代码里写死。
        /// 编辑器=直扫源目录按名定位，口径同 <see cref="ModelDirEditor"/>（只认裸名；以同名 prefab 在场为准，
        /// 不要求立绘 png；人类/怪物/建筑三根都查；下划线开头的世界观目录不算，同 SyntyLibrary）——
        /// 模型挪了文件夹，下次进播放即跟着变（缓存随 <see cref="ResetBuildingStatics"/> 清空）。
        /// 真机查不到：名单 #names/#buildings 是平铺名、不带世界观——返回 null，调用方按「无风格信息」处理
        /// （风格筛选在真机无选项、整行隐藏；要真机可用须让名单带上世界观）。
        /// null=库内无此模型 / 非编辑器平台。</summary>
        public static string WorldOf(string name)
        {
#if UNITY_EDITOR
            if (string.IsNullOrEmpty(name) || name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) return null;
            if (WorldCache.TryGetValue(name, out var cached)) return cached;
            string world = null;
            foreach (var root in new[] { HumanoidRoot, MonsterRoot, BuildingRoot })
            {
                if (!System.IO.Directory.Exists(root)) continue;
                foreach (var worldDir in System.IO.Directory.GetDirectories(root))
                {
                    if (System.IO.Path.GetFileName(worldDir).StartsWith("_", StringComparison.Ordinal)) continue;
                    if (!System.IO.File.Exists(worldDir + "/" + name + "/" + name + ".prefab")) continue;
                    world = System.IO.Path.GetFileName(worldDir);
                    break;
                }
                if (world != null) break;
            }
            WorldCache[name] = world;
            return world;
#else
            return null;
#endif
        }

    /// <summary>预览图子精灵（Multiple 模式）：取 rect 面积最大者。2026-10-16 定案（用户：
        /// 「下有 _0/_1 类似情况一律显示 _0」）：多切片表的其余切片是自动切片碎片（8×8 级），
        /// "首个 Sprite"依赖 API 未定义的返回序不可靠；且 17 张多切片表中 GreenPhantomKing/Tyhone/
        /// WingsOfWickedFlame 的 _0 本身是碎片、真图在 _1/_2，按面积取恰好=其余 14 表的 _0 与这 3 表的真图。
        /// null=未命中。结果按名缓存（含失败，防逐卡重试）。</summary>
        public static Sprite LoadPreviewSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_previewCache.TryGetValue(name, out var cached)) return cached;
            Sprite best = null;
#if TIDE_HYBRID_YOO
            try
            {
                if (YooAsset.YooAssets.TryGetPackage(HotUpdateAssets.DefaultPackageName, out var package))
                {
                    // 无效地址静默探测（同 LoadPrefab：预览地址未命中属常态，勿触发 Yoo LogError）
                    if (!package.IsLocationValid(name + PreviewSuffix)) { _previewCache[name] = null; return null; }
                    var handle = package.LoadSubAssetsAsync<Sprite>(name + PreviewSuffix);
                    handle.WaitForAsyncComplete();
                    if (handle.Status == YooAsset.EOperationStatus.Succeeded)
                    {
                        _previewHandles[name] = handle; // 句柄保活（子资产生命周期=进程）
                        long bestArea = -1;
                        foreach (var s in handle.GetSubAssetObjects<Sprite>())
                        {
                            var area = (long)s.rect.width * (long)s.rect.height;
                            if (area <= bestArea) continue;
                            bestArea = area;
                            best = s;
                        }
                    }
                    else
                        handle.Dispose();
                }
            }
            catch (Exception)
            {
                // 包未初始化（编辑器直启 Main），走兜底
            }
#endif
#if UNITY_EDITOR
            if (best == null)
            {
                long bestArea = -1;
                var dir = ModelDirEditor(name);
                if (dir == null) { _previewCache[name] = null; return null; }
                foreach (var asset in UnityEditor.AssetDatabase.LoadAllAssetsAtPath(dir + "/" + name + ".png"))
                    if (asset is Sprite sprite)
                    {
                        var area = (long)sprite.rect.width * (long)sprite.rect.height;
                        if (area > bestArea) { bestArea = area; best = sprite; }
                    }
            }
#endif
            _previewCache[name] = best;
            return best;
        }

        /// <summary>可选模型名（=prefab 名=源目录名，Ordinal 排序）。打包侧只收 prefab+预览图齐全的目录，
        /// 名单即全部可选。返回的数组为共享实例，调用方勿改写。</summary>
        public static string[] Names()
        {
            if (_names != null) return _names;
            var list = new List<string>();
#if TIDE_HYBRID_YOO
            try
            {
                if (YooAsset.YooAssets.TryGetPackage(HotUpdateAssets.DefaultPackageName, out var package))
                {
                    // 无效地址静默探测（同 LoadPrefab：包内无 #names 时只报自家友好 Error，勿叠 Yoo LogError）
                    if (package.IsLocationValid(NamesAddress))
                    {
                        var handle = package.LoadAssetAsync<TextAsset>(NamesAddress);
                        handle.WaitForAsyncComplete();
                        if (handle.Status == YooAsset.EOperationStatus.Succeeded && handle.AssetObject is TextAsset ta)
                        {
                            _keepAlive.Add(handle);
                            foreach (var line in ta.text.Split('\n'))
                            {
                                var n = line.Trim();
                                if (n.Length > 0) list.Add(n);
                            }
                        }
                        else
                        {
                            handle.Dispose();
                        }
                    }
                    if (list.Count == 0)
                        Debug.LogError("[MonsterRigAssets] 包内名单缺失（地址 " + NamesAddress + "）——重跑 Tools/打包/YooAsset资源打包");
                }
            }
            catch (Exception)
            {
                // 包未初始化（编辑器直启 Main），走兜底
            }
#endif
#if UNITY_EDITOR
            if (list.Count == 0)
            {
                // 兜底直扫源目录（同打包器口径：prefab+同名png 齐全才算）：人类/怪物逐世界观一层
                foreach (var root in HumanRigRoots)
                {
                    if (!System.IO.Directory.Exists(root)) continue;
                    foreach (var world in System.IO.Directory.GetDirectories(root))
                        foreach (var dir in System.IO.Directory.GetDirectories(world))
                            AddModelNameIfComplete(list, dir);
                }
            }
#endif
            list.Sort(StringComparer.Ordinal);
            _names = list.ToArray();
            if (_names.Length == 0)
                Debug.LogError("[MonsterRigAssets] 怪兽模型名单为空（模型库缺失或未打包）");
            return _names;
        }

        /// <summary>结界建筑名（=prefab 名=目录名，Ordinal 排序）。与生物名单 <see cref="Names"/> 是两张表：
        /// 生物的稳定哈希兜底（MonsterModelResolver ③）不能落到建筑上，结界也不参与生物哈希。真机读
        /// <see cref="BuildingsAddress"/>；编辑器兜底直扫 Building/&lt;世界观&gt;/&lt;建筑名&gt;/（prefab+同名png
        /// 齐全，同打包器 YooPackBuilder.RefreshBuildingManifest 口径）。返回的数组为共享实例，调用方勿改写；
        /// 库空/包里没有名单 = 空数组，不报错（结界回落三件模型的圆锥本体，属正常态）。</summary>
        public static string[] BuildingNames()
        {
            if (_buildingNames != null) return _buildingNames;
            var list = new List<string>();
#if TIDE_HYBRID_YOO
            try
            {
                if (YooAsset.YooAssets.TryGetPackage(HotUpdateAssets.DefaultPackageName, out var package)
                    && package.IsLocationValid(BuildingsAddress))
                {
                    var handle = package.LoadAssetAsync<TextAsset>(BuildingsAddress);
                    handle.WaitForAsyncComplete();
                    if (handle.Status == YooAsset.EOperationStatus.Succeeded && handle.AssetObject is TextAsset ta)
                    {
                        _keepAlive.Add(handle);
                        foreach (var line in ta.text.Split('\n'))
                        {
                            var n = line.Trim();
                            if (n.Length > 0) list.Add(n);
                        }
                    }
                    else
                    {
                        handle.Dispose();
                    }
                }
            }
            catch (Exception)
            {
                // 包未初始化（编辑器直启 Main），走兜底
            }
#endif
#if UNITY_EDITOR
            if (list.Count == 0 && System.IO.Directory.Exists(BuildingRoot))
                foreach (var world in System.IO.Directory.GetDirectories(BuildingRoot))
                    foreach (var dir in System.IO.Directory.GetDirectories(world))
                        AddModelNameIfComplete(list, dir);
#endif
            list.Sort(StringComparer.Ordinal);
            _buildingNames = list.ToArray();
            return _buildingNames;
        }

        /// <summary>结界建筑 prefab（按建筑名，名单见 <see cref="BuildingNames"/>；只认建筑——结界卡的立绘名
        /// 指到生物/Title/空一律不命中）；null=库内无此建筑，调用方走 <see cref="LoadFallbackBuildingPrefab"/>。</summary>
        public static GameObject LoadBuildingPrefab(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var names = BuildingNames();
            return System.Array.IndexOf(names, name) >= 0 ? LoadPrefab(name) : null;
        }

        /// <summary>结界兜底建筑（2026-12-13 用户定案「结界不再用临时模型」）：立绘名未命中建筑库
        ///（Title/空/生物名/已删建筑）时按 <paramref name="key"/> 的稳定哈希（FNV-1a，同生物
        /// MonsterModelResolver ③ 的做法）在建筑名单里取一栋——同一张卡恒得同一栋，不同卡尽量分散。
        /// 建筑库为空=null（只有这时调用方才维持三件模型的圆锥本体）。</summary>
        public static GameObject LoadFallbackBuildingPrefab(string key)
        {
            var names = BuildingNames();
            if (names.Length == 0) return null;
            string k = key ?? "";
            uint h = 2166136261u;
            for (int i = 0; i < k.Length; i++) { h ^= (uint)k[i]; h *= 16777619u; }
            return LoadPrefab(names[(int)(h % (uint)names.Length)]);
        }
    }
}
