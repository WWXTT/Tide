// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>
 
using UnityEngine;
using UnityEditor;

namespace AmazingAssets.AdvancedDissolve.Editor
{
    internal class ReadMe : ScriptableObject
    {
    }

    [CustomEditor(typeof(ReadMe))]
    [InitializeOnLoad]
    internal class ReadMeEditor : ReadMeEditorBase
    {
    }
}