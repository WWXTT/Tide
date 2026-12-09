using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace SyntyModels
{
    /// <summary>模型库里的类别 = 库根下的平级目录（2026-12-09 定型）。原有一个「非人形 NonHumanoid」类别，
    /// 2026-12-09 晚用户定案取消：样本太少（只有 2 个），不值得单独作一类维护——那 2 个模型已删，
    /// 以后再有无人机形骨架的模型也直接进 Humanoid / Monster（战场分流只看骨架不看目录）。</summary>
    public enum SyntyCategory
    {
        /// <summary>Humanoid/：人类（带人形骨架，走人形片段动画）。</summary>
        Human,
        /// <summary>Monster/：非人类但带人形骨架（外星人/不死/恶魔/机器人/怪兽/仙灵/妖怪…），同样走人形片段动画。
        /// 2026-12-09 用户定案自 Humanoid 拆出，与 Humanoid 平级、同构（&lt;世界观&gt;/&lt;模型名&gt;/）。</summary>
        Monster,
        /// <summary>Building/：结界建筑（塔/基站），没有动画。</summary>
        Building,
    }

    /// <summary>
    /// Synty 模型库（<see cref="LibraryRoot"/>）的目录口径——编辑器侧各工具共用的只读清单：
    ///   · Humanoid/&lt;世界观&gt;/&lt;模型名&gt;/    人类（带人形骨架）
    ///   · Monster/&lt;世界观&gt;/&lt;模型名&gt;/      非人类但带人形骨架（2026-12-09 自 Humanoid 拆出），同样走人形片段动画
    ///   · Building/&lt;世界观&gt;/&lt;建筑名&gt;/    结界建筑，没有动画
    /// 三类都在世界观下再分一层（没有平铺的类别——原 NonHumanoid/&lt;模型名&gt;/ 已随「非人形不单独作类别」取消）。
    /// 模型目录 = 同名 prefab 在场（生物另有同名 png 立绘；这里的清单只认 prefab——打包与运行时名单另要求
    /// prefab+png 齐全，见 YooPackBuilder / MonsterRigAssets）。下划线开头的目录（Building/_Materials）不算世界观。
    ///
    /// 运行时与打包侧的同口径枚举不引用本类（不同程序集 / 条件编译）：MonsterRigAssets.HumanRigRoots·Names()、
    /// YooPackBuilder.RefreshRigManifest——目录口径变了这几处一起改。
    /// </summary>
    public static class SyntyLibrary
    {
        public const string LibraryRoot = "Assets/Art/SyntyMonsters";
        public const string HumanRoot = LibraryRoot + "/Humanoid";
        public const string MonsterRoot = LibraryRoot + "/Monster";
        public const string BuildingRoot = LibraryRoot + "/Building";

        public static readonly SyntyCategory[] AllCategories =
        {
            SyntyCategory.Human, SyntyCategory.Monster, SyntyCategory.Building,
        };

        public static string RootOf(SyntyCategory category)
        {
            switch (category)
            {
                case SyntyCategory.Human: return HumanRoot;
                case SyntyCategory.Monster: return MonsterRoot;
                default: return BuildingRoot;
            }
        }

        /// <summary>下拉/报告用标签。</summary>
        public static string LabelOf(SyntyCategory category)
        {
            switch (category)
            {
                case SyntyCategory.Human: return "人类 Humanoid";
                case SyntyCategory.Monster: return "怪物 Monster";
                default: return "建筑 Building";
            }
        }

        /// <summary>category 下的全部模型目录；world 为空取全部世界观。Ordinal 排序 = 先世界观、再模型名。</summary>
        public static List<string> ModelDirs(SyntyCategory category, string world = null)
        {
            var list = new List<string>();
            string root = RootOf(category);
            if (!Directory.Exists(root)) return list;
            foreach (var worldDir in Directory.GetDirectories(root))
            {
                if (Path.GetFileName(worldDir).StartsWith("_", StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(world) && Path.GetFileName(worldDir) != world) continue;
                foreach (var dir in Directory.GetDirectories(worldDir))
                    if (IsModelDir(dir)) list.Add(Normalize(dir));
            }
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        /// <summary>全部生物模型目录（人类 + 怪物），不含建筑。</summary>
        public static List<string> CreatureModelDirs()
        {
            var list = new List<string>();
            foreach (var c in new[] { SyntyCategory.Human, SyntyCategory.Monster })
                list.AddRange(ModelDirs(c));
            return list;
        }

        /// <summary>category 下有模型的世界观名（Ordinal 排序）。</summary>
        public static List<string> Worlds(SyntyCategory category)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var dir in ModelDirs(category)) set.Add(WorldOf(dir));
            return new List<string>(set);
        }

        /// <summary>目录 → 类别（按路径前缀判；不在三类之下返回 false）。</summary>
        public static bool TryGetCategory(string modelDir, out SyntyCategory category)
        {
            string d = Normalize(modelDir);
            foreach (var c in AllCategories)
            {
                string root = RootOf(c) + "/";
                if (d.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { category = c; return true; }
            }
            category = SyntyCategory.Human;
            return false;
        }

        /// <summary>模型目录所在的世界观（上一层目录名）。</summary>
        public static string WorldOf(string modelDir)
            => Path.GetFileName(Path.GetDirectoryName(Normalize(modelDir)));

        /// <summary>模型目录里的同名 prefab 路径。</summary>
        public static string PrefabPathOf(string modelDir)
            => Normalize(modelDir) + "/" + Path.GetFileName(Normalize(modelDir)) + ".prefab";

        /// <summary>按模型名取库内 prefab 路径：只认生物模型目录里的同名 prefab（Sources/ 下的同名源 prefab 不算）。
        /// null = 库内没有。</summary>
        public static string FindCreaturePrefab(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return null;
            foreach (var dir in CreatureModelDirs())
                if (Path.GetFileName(dir) == modelName) return PrefabPathOf(dir);
            return null;
        }

        /// <summary>带人形骨架：根上的 Animator 有人形 Avatar + 控制器——判定同 BattleFieldView.CreateUnit 的分流
        /// （只认根上的 Animator；不看目录）。</summary>
        public static bool IsHumanRigged(GameObject prefab)
        {
            var an = prefab != null ? prefab.GetComponent<Animator>() : null;
            return an != null && an.avatar != null && an.avatar.isHuman && an.runtimeAnimatorController != null;
        }

        static string Normalize(string path) => path.Replace('\\', '/');

        static bool IsModelDir(string dir)
        {
            string n = Path.GetFileName(dir);
            return File.Exists(dir + "/" + n + ".prefab");
        }
    }
}
