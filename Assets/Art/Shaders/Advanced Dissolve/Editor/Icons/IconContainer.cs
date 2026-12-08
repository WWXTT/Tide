// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>


using System;
using System.IO;
using System.Collections.Generic;

using UnityEngine;
using UnityEditor;


namespace AmazingAssets.AdvancedDissolve.Editor
{
    [Serializable]
    public class IconFileEntry
    {
        public string name;
        public byte[] data;
    }

    public class IconContainer : ScriptableObject
    {
        [HideInInspector]
        public List<IconFileEntry> files = new List<IconFileEntry>();
    }

    class IconContainerUtility
    {
        static IconContainer iconContainer;
        static Dictionary<string, Texture2D> cache = new Dictionary<string, Texture2D>();


        static public Texture2D LoadIcon(string iconName, FilterMode filterMode = FilterMode.Bilinear)
        {
            if (cache.TryGetValue(iconName, out var cached))
            {
                if(cached != null)
                    return cached;
            }


            if (iconContainer == null)
            {
                iconContainer = AssetDatabase.LoadAssetAtPath<IconContainer>(Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Editor", "Icons", "IconContainer.asset"));

                if (iconContainer == null)
                {
                    Utilities.Log(LogType.Warning, "Icons.asset doesn't exist.");
                    return null;
                }
            }


            foreach (var file in iconContainer.files)
            {
                if (file.name == iconName)
                {
                    Texture2D tex = new Texture2D(2, 2);
                    tex.LoadImage(file.data);
                    tex.name = file.name;
                    tex.filterMode = filterMode;

                    cache[iconName] = tex;
                    return tex;
                }
            }

            Utilities.Log(LogType.Warning, $"Cannot load '{iconName}' file from Icons.asset.");
            return null;
        }
    }
}