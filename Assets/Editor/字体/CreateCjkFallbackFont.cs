using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace Tide.EditorTools
{
    /// <summary>
    /// 中文兜底字体生成（2026-12-14）。
    ///
    /// 背景：主字体 PZD 来自 `庞门正道标题体.ttf`，它的 cmap 只有 5563 个码点——`txt.txt` 字符表里就有
    /// 135 个字它没有（耦/叽/噜/帷…），重新生成 PZD 也补不出来（TMP 只能从源字体取字形）。
    /// 本工具用 Noto Sans SC（SIL OFL，可商用）生成一张只烘焙「PZD 缺字」的静态 TMP 字体资产，
    /// 挂到 PZD 的 Fallback Font Assets 上：正常字仍走标题体，缺字自动回退到 Noto。
    ///
    /// 字符集 = `txt.txt` ∪ `Assets/Configs/**/*.json` ∪ `Assets/Data/**/*.json` 里 PZD 不认识的字符
    /// （配置文本是真正会上屏的台词/卡名/关键词；改了字表或配置就重跑一次菜单）。
    /// 「PZD 认识哪些字」直接读主字体资产序列化里的 `m_Unicode`（字形码点表）——不用
    /// `TMP_FontAsset.HasCharacter`，因为那张表面向运行时、会把回退字体也算进来，重建时会越删越少。
    ///
    /// 用法：菜单 Tools/字体/重建中文兜底字体（PZD Fallback）。
    /// 输出：`Assets/Plugins/TextMesh Pro/Resources/Fonts & Materials/PZD Fallback.asset`（图集/材质做子资产），
    /// 并把该资产写进 PZD 的 `fallbackFontAssetTable`（幂等）。换字体只改下面常量，不动游戏代码。
    /// </summary>
    public static class CreateCjkFallbackFont
    {
        private const string MenuPath = "Tools/字体/重建中文兜底字体（PZD Fallback）";

        /// <summary>兜底源字体（Editor 目录，不进包；仅烘焙时用）。</summary>
        private const string SourceFontPath = "Assets/Editor/Fonts/NotoSansSC-Regular.otf";

        /// <summary>主字体（缺字检测与挂回退的目标）。</summary>
        private const string MainFontPath = "Assets/Plugins/TextMesh Pro/Resources/Fonts & Materials/PZD.asset";

        /// <summary>字符表（PZD 生成时用的同一份）。</summary>
        private const string CharListPath = "Assets/Plugins/TextMesh Pro/Fonts/txt.txt";

        /// <summary>会进 UI 的配置数据目录（扫 JSON 原文里的字符）。</summary>
        private static readonly string[] ConfigDirs = { "Assets/Configs", "Assets/Data" };

        /// <summary>输出目录/文件名（放在 PZD 同目录，Resources 下随包走）。</summary>
        private const string OutputDir = "Assets/Plugins/TextMesh Pro/Resources/Fonts & Materials";
        private const string OutputName = "PZD Fallback";

        /// <summary>采样字号/图集：64 号 + 1024 图集够装 200 来个缺字（资产约 2MB）；
        /// 字号调到 78 时图集要 2048 才装得下（资产约 8MB）。</summary>
        private const int SamplingPointSize = 64;
        private const int AtlasPadding = 4;
        private const int AtlasSize = 1024;

        private static readonly Regex UnicodePattern = new Regex(@"m_Unicode:\s*(\d+)", RegexOptions.Compiled);

        [MenuItem(MenuPath)]
        public static void Build()
        {
            var sourceFont = AssetDatabase.LoadAssetAtPath<Font>(SourceFontPath);
            if (sourceFont == null)
            {
                Debug.LogError($"[CjkFallback] 找不到兜底源字体：{SourceFontPath}（确认它已导入为 Font 资产）");
                return;
            }

            var mainFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(MainFontPath);
            if (mainFont == null)
            {
                Debug.LogError($"[CjkFallback] 找不到主字体：{MainFontPath}");
                return;
            }

            HashSet<uint> covered = LoadCoveredUnicodes(MainFontPath);
            string chars = CollectMissingCharacters(covered, out int totalChars);
            if (chars.Length == 0)
            {
                Debug.Log("[CjkFallback] 字符表/配置里没有主字体缺的字，不需要兜底资产");
                return;
            }

            string outputPath = $"{OutputDir}/{OutputName}.asset";
            AssetDatabase.DeleteAsset(outputPath); // 重建：旧图集/材质一起删，避免残留

            var fontAsset = TMP_FontAsset.CreateFontAsset(
                sourceFont, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA,
                AtlasSize, AtlasSize, AtlasPopulationMode.Dynamic, true);
            if (fontAsset == null)
            {
                Debug.LogError("[CjkFallback] CreateFontAsset 失败（源字体不可用？）");
                return;
            }

            fontAsset.name = OutputName;
            if (!fontAsset.TryAddCharacters(chars, out string missing))
                Debug.LogError($"[CjkFallback] 兜底字体缺这些字（Noto 也没有，需换字体或改文案）：{missing}");

            // 冻成静态：运行时不再从源字体补字（源字体在 Editor 目录，不进包）。
            fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;

            fontAsset.atlasTexture.name = OutputName + " Atlas";
            if (fontAsset.material != null) fontAsset.material.name = OutputName + " Material";

            AssetDatabase.CreateAsset(fontAsset, outputPath);
            AssetDatabase.AddObjectToAsset(fontAsset.atlasTexture, fontAsset);
            if (fontAsset.material != null) AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);

            var saved = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(outputPath);
            AttachFallback(mainFont, saved);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            int baked = saved != null && saved.characterTable != null ? saved.characterTable.Count : 0;
            int pages = saved != null && saved.atlasTextures != null ? saved.atlasTextures.Length : 0;
            Debug.Log($"[CjkFallback] 完成：候选 {totalChars} 字，主字体缺 {chars.Length} 字，"
                + $"已烘焙 {baked} 个字形，图集 {AtlasSize}x{AtlasSize} x{pages} -> {outputPath}");
        }

        /// <summary>读主字体资产序列化里的字形码点（只算 PZD 自己有的，不含回退字体）。</summary>
        private static HashSet<uint> LoadCoveredUnicodes(string path)
        {
            var set = new HashSet<uint>();
            string text = File.ReadAllText(path, Encoding.UTF8);
            foreach (Match m in UnicodePattern.Matches(text))
            {
                if (uint.TryParse(m.Groups[1].Value, out uint cp)) set.Add(cp);
            }
            return set;
        }

        /// <summary>候选字符里主字体没有的（去重、去换行；按 字表→配置 的顺序）。</summary>
        private static string CollectMissingCharacters(HashSet<uint> covered, out int totalChars)
        {
            var seen = new HashSet<char>();
            var sb = new StringBuilder();
            int total = 0;

            Action<string> take = text =>
            {
                if (string.IsNullOrEmpty(text)) return;
                foreach (char ch in text)
                {
                    if (ch == '\r' || ch == '\n' || ch == '\uFEFF') continue;
                    if (!seen.Add(ch)) continue;
                    total++;
                    if (!covered.Contains(ch)) sb.Append(ch);
                }
            };

            take(File.ReadAllText(CharListPath, Encoding.UTF8));
            foreach (string dir in ConfigDirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
                    take(File.ReadAllText(file, Encoding.UTF8)); // 只取字符，不做 JSON 解析
            }
            totalChars = total;
            return sb.ToString();
        }

        /// <summary>把兜底资产挂到主字体的回退表（幂等，顺带清掉历史空引用）。</summary>
        private static void AttachFallback(TMP_FontAsset mainFont, TMP_FontAsset fallback)
        {
            if (fallback == null) return;

            if (mainFont.fallbackFontAssetTable == null)
                mainFont.fallbackFontAssetTable = new List<TMP_FontAsset>();

            var list = mainFont.fallbackFontAssetTable;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == null) list.RemoveAt(i);
                else if (list[i] == fallback)
                {
                    Debug.Log("[CjkFallback] 主字体回退表里已有该兜底字体，不重复添加");
                    EditorUtility.SetDirty(mainFont);
                    return;
                }
            }

            list.Add(fallback);
            EditorUtility.SetDirty(mainFont);
            Debug.Log($"[CjkFallback] 已把 {fallback.name} 挂到 {mainFont.name} 的 Fallback Font Assets");
        }
    }
}
