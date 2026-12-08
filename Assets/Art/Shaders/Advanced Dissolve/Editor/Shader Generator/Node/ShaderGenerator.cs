// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System.Text.RegularExpressions;

using UnityEngine;
using UnityEditor;
using UnityEditor.Graphing;
using UnityEditor.ShaderGraph;
using UnityEditor.ShaderGraph.Serialization;


namespace AmazingAssets.AdvancedDissolve.Editor
{
    internal static class ShaderGenerator
    {
        public enum ConversionState { Success, Skip, Failed };


        internal const string nameSuffix = " (Advanced Dissolve)";
        internal const string methodName = "AdvancedDissolveRenderer";


        [MenuItem("CONTEXT/Amazing Assets/Advanced Dissolve/Recompile Example Scene Shaders", false, 3101)]
        public static void RecompileShaderExampleSceneShaders()
        {
            string examplesFolder = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Example Scenes");
            if (Directory.Exists(examplesFolder) == false)
                return;

            List<string> paths = new List<string>();

            string[] guids = AssetDatabase.FindAssets("t:shader", new string[] { examplesFolder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);

                if (Path.GetExtension(path).ToLowerInvariant() == ".shader")
                    paths.Add(path);
            }

            RecompileShaders(paths);
        }

        [MenuItem("Tools/插件/Amazing Assets/Advanced Dissolve/Recompile", false, 3102)]
        public static void RecompileShaderMenu()
        {
            List<string> paths = new List<string>();
            if (Selection.objects != null && Selection.objects.Length > 0)
            {
                foreach (var item in Selection.objects)
                {
                    string filePath = AssetDatabase.GetAssetPath(item);
                    if (Path.GetExtension(filePath).ToLowerInvariant() == ".shader")
                        paths.Add(filePath);
                }
            }


            //Check folders
            if (Selection.assetGUIDs != null && Selection.assetGUIDs.Length > 0)
            {
                foreach (var item in Selection.assetGUIDs)
                {
                    string folderPath = AssetDatabase.GUIDToAssetPath(item);
                    if (Directory.Exists(folderPath))
                    {
                        paths.AddRange(Directory.GetFiles(folderPath, "*.shader", SearchOption.AllDirectories));
                    }
                }
            }

            RecompileShaders(paths);

        }
        [MenuItem("Tools/插件/Amazing Assets/Advanced Dissolve/Recompile", true, 3102)]
        public static bool Validate_RecompileShaderMenu()
        {
            if (Selection.objects != null && Selection.objects.Length > 0)
            {
                foreach (var item in Selection.objects)
                {
                    string path = AssetDatabase.GetAssetPath(item);
                    if (File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() == ".shader")
                        return true;
                }
            }

            //Check selected folder
            if (Selection.assetGUIDs != null && Selection.assetGUIDs.Length > 0)
            {
                foreach (var item in Selection.assetGUIDs)
                {
                    string path = AssetDatabase.GUIDToAssetPath(item);
                    if (Directory.Exists(path))
                        return true;
                }
            }


            return false;
        }

        [MenuItem("Tools/插件/Amazing Assets/Advanced Dissolve/Restore Shader Graph", false, 3103)]
        public static void CopyShaderGraphMenu()
        {
            if (Selection.objects == null || Selection.objects.Length != 1)
                return;

            string shaderAssetPath = AssetDatabase.GetAssetPath(Selection.objects[0]);
            if (File.Exists(shaderAssetPath) == false || Path.GetExtension(shaderAssetPath).ToLowerInvariant() != ".shader")
                return;

            if (ReadSourceShaderGraph(shaderAssetPath, out string body) == false)
            {
                Log.Message(LogType.Warning, $"Cannot copy shader graph from the '{Path.GetFileNameWithoutExtension(shaderAssetPath)}'.");
                return;
            }
            else
            {
                string fileName = Path.GetFileNameWithoutExtension(shaderAssetPath);
                if (fileName.Contains(nameSuffix.Trim()))
                    fileName = fileName.Replace(nameSuffix.Trim(), string.Empty).Trim();


                var path = EditorUtility.SaveFilePanel("Restore Shader Graph", Path.GetDirectoryName(shaderAssetPath), fileName + ".shadergraph", "shadergraph");
                if (path.Length != 0)
                {
                    if (Path.GetExtension(path).ToLowerInvariant() != ".shadergraph")
                        path = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + ".shadergraph");

                    File.WriteAllText(path, body);

                    if (EditorUtilities.IsPathProjectRelative(path))
                    {
                        AssetDatabase.Refresh();

                        EditorUtilities.PingObject(path);
                    }
                }
            }
        }
        [MenuItem("Tools/插件/Amazing Assets/Advanced Dissolve/Restore Shader Graph", true, 3103)]
        public static bool Validate_CopyShaderGraphMenu()
        {
            if (Selection.objects != null && Selection.objects.Length == 1)
            {
                string path = AssetDatabase.GetAssetPath(Selection.objects[0]);
                if (File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() == ".shader")
                    return true;
            }

            return false;
        }

        static void RecompileShaders(List<string> paths)
        {
            if (paths == null || paths.Count == 0)
                return;

            paths = paths.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Replace('\\', '/')).Distinct().OrderBy(s => s).ToList();
            if (paths.Count == 0)
                return;


            List<string> statisticsSuccess = new List<string>();
            List<string> statisticsSkipped = new List<string>();
            List<string> statisticsFailure = new List<string>();

            for (int i = 0; i < paths.Count; i++)
            {
                string shaderPath = paths[i];

                EditorUtility.DisplayProgressBar("Hold On", paths[i], (float)i / paths.Count);

                switch (Recompile(shaderPath))
                {
                    case ConversionState.Success: statisticsSuccess.Add(shaderPath); break;
                    case ConversionState.Skip: statisticsSkipped.Add(shaderPath); break;
                    case ConversionState.Failed: statisticsFailure.Add(shaderPath); break;

                    default:
                        break;
                }
            }

            EditorUtilities.DeleteTempDirectory();

            EditorUtility.ClearProgressBar();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();


            #region Statistics     
            string str = $"Updated: {statisticsSuccess.Count}\n";
            str += $"Failed: {statisticsFailure.Count}\n";
            str += $"Skipped: {statisticsSkipped.Count}\n\n";


            if (statisticsSuccess.Count > 0)
            {
                str += "Successfully Updated:\n";
                foreach (var item in statisticsSuccess)
                {
                    str += item + "\n";
                }
                str += "\n";
            }
            if (statisticsFailure.Count > 0)
            {
                str += "Failed:\n";
                foreach (var item in statisticsFailure)
                {
                    str += item + "\n";
                }
                str += "\n";
            }
            if (statisticsSkipped.Count > 0)
            {
                str += "Skipped:\n";
                foreach (var item in statisticsSkipped)
                {
                    str += item + "\n";
                }
            }

            Log.Message(statisticsFailure.Count > 0 ? LogType.Error : (statisticsSuccess.Count == 0 ? LogType.Warning : LogType.Log), str);
            #endregion

        }
        static ConversionState Recompile(string shaderAssetPath)
        {
            if (File.Exists(shaderAssetPath) == false || Path.GetExtension(shaderAssetPath).ToLowerInvariant() != ".shader")
                return ConversionState.Skip;


            //Get source Shader Graph
            string shaderGraphBody;

            string shaderAssetName = Path.GetFileNameWithoutExtension(shaderAssetPath);
            int lastIndexOfPrefix = shaderAssetName.LastIndexOf(nameSuffix);
            if (lastIndexOfPrefix > 0)
            {
                string sourceShaderGraphAssetName = shaderAssetName.Substring(0, lastIndexOfPrefix);
                string sourceShaderGraphAssetPath = Path.Combine(Path.GetDirectoryName(shaderAssetPath), sourceShaderGraphAssetName + ".shadergraph");

                if (File.Exists(sourceShaderGraphAssetPath))
                {
                    //Recompile target shader
                    Generate(sourceShaderGraphAssetPath, null, false);

                    return ConversionState.Success;
                }
            }
            
            
            //If source Shader Graph doesn't exist, read it from compiled shader
            if (ReadSourceShaderGraph(shaderAssetPath, out shaderGraphBody) == false)
                return ConversionState.Skip;


            //Set target shader
            Shader shader = (Shader)AssetDatabase.LoadAssetAtPath(shaderAssetPath, typeof(Shader));

            string shaderName = GetShaderName(shader);
            if (string.IsNullOrEmpty(shaderName))
                return ConversionState.Failed;

            //Update m_Path field inside Shader Graph asset
            string m_Path = EditorUtilities.NormalizePath(Path.GetDirectoryName(shaderName));
            shaderGraphBody = Regex.Replace(shaderGraphBody, @"""m_Path"":\s*""[^""]*""", _ => $@"""m_Path"": ""{m_Path}""");


            //Generate .shadergraph file
            string tempFolder = EditorUtilities.GetAssetTempFolder();
            if (Directory.Exists(tempFolder) == false)
                Directory.CreateDirectory(tempFolder);

            string shaderGraphFilePath = Path.Combine(tempFolder, "Temp.shadergraph");
            File.WriteAllText(shaderGraphFilePath, shaderGraphBody);

            AssetDatabase.Refresh();

            Shader shaderGraph = (Shader)AssetDatabase.LoadAssetAtPath(shaderGraphFilePath, typeof(Shader));
            if (shaderGraph == null || ShaderUtil.ShaderHasError(shaderGraph))
                return ConversionState.Failed;


            //Recompile target shader
            Generate(shaderGraphFilePath, shader, true);


            return ConversionState.Success;
        }
        internal static string Generate(string shaderGraphAssetPath, Shader targetShader, bool keepShaderName)
        {
            string shaderGraphHLSLCode = GetShaderGraphHLSLCode(shaderGraphAssetPath);
            if (string.IsNullOrEmpty(shaderGraphHLSLCode))
            {
                Log.Message(LogType.Error, "Cannot generate Advanced Dissolve shader. HLSL code is empty.");
                return string.Empty;
            }


            List<string> newShaderFile = shaderGraphHLSLCode.Split(new[] { "\n" }, StringSplitOptions.None).ToList();
            if (IsShaderGraphSuitable(newShaderFile) == false)
                return string.Empty;

            if (ChangeShaderName(newShaderFile, keepShaderName ? targetShader : null) == false)
            {
                Log.Message(LogType.Error, "Cannot generate Advanced Dissolve shader. Problem with shader renaming.\n", null);
                return string.Empty;
            }

            //Add marker
            newShaderFile.InsertRange(0, new string[] { $"// {About.name} <{About.storeURL}>",
                                                        "// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>",
                                                        ""});


            newShaderFile = IntegrateAdvancedDissolveRenderer(newShaderFile);

            newShaderFile.Add(SaveSourceShaderGraph(shaderGraphAssetPath));

            //Save shader            
            return CreateShaderAssetFile(newShaderFile, shaderGraphAssetPath, targetShader);
        }

        public static List<string> IntegrateAdvancedDissolveRenderer(List<string> hlslCode)
        {
            List<string> newShaderFile = new List<string>(hlslCode);

            AddProperties(ref newShaderFile);

            AddShaderCode(newShaderFile);

            AddCustomEditor(newShaderFile);

            return newShaderFile;
        }

        static bool ChangeShaderName(List<string> newShaderFile, Shader targetShader)
        {
            //Shader "name"         <-- find this line and set new shader name
            //{
            //      Properties
            //      {
            //  ...
            //  ...
            //  ...
            //      } 


            string targetShaderName = targetShader == null ? string.Empty : targetShader.name;

            for (int i = 0; i < newShaderFile.Count; i++)
            {
                if (newShaderFile[i].Trim().StartsWith("Shader"))
                {
                    if (string.IsNullOrEmpty(targetShaderName))
                        newShaderFile[i] = newShaderFile[i].Insert(newShaderFile[i].LastIndexOf("\""), nameSuffix);
                    else
                        newShaderFile[i] = $"Shader \"{targetShaderName}\"";

                    return true;
                }
            }

            return false;
        }
        static string GetShaderName(Shader shader)
        {
            if (shader == null)
                return string.Empty;

            if (ShaderUtil.ShaderHasError(shader))
            {
                string shaderAssetPath = AssetDatabase.GetAssetPath(shader);

                string[] lines = File.ReadAllLines(shaderAssetPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].TrimStart().StartsWith("Shader"))
                    {
                        int first = lines[i].IndexOf('"');
                        int last = lines[i].LastIndexOf('"');

                        return lines[i].Substring(first + 1, last - first - 1);
                    }
                }

                return string.Empty;
            }
            else
            {
                return shader.name;
            }
        }
        static void AddProperties(ref List<string> newShaderFile)
        {
            string propertiesFilePath = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Editor", "Shader Generator", "Templates", "Properties.txt");
            string[] properties = File.ReadAllLines(propertiesFilePath);


            if (properties.Length > 0)
            {
                for (int i = 0; i < newShaderFile.Count; i++)
                {
                    if (newShaderFile[i].Trim() == "Properties")
                    {
                        while (newShaderFile[i].Trim() != "{")
                            i++;

                        newShaderFile.InsertRange(i + 1, properties);

                        break;
                    }
                }
            }
        }

        static bool AddShaderCode(List<string> newShaderFile)
        {

            // SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)   <-- find this line ID and add Dissolve keywords above it
            //{
            //    SurfaceDescription surface = (SurfaceDescription)0;
            //  ...
            //  ...
            //  ... AdvancedDissolveRenderer_XXXXXXXX({0}, {1}, {2});                       <-- find this line, extract {0} parameter and then disalbe this line
            //  ...
            //  ...
            //  return surface;                                                             <-- find this line ID and add Dissolve core methods above it
            //}    



            string pathToDefinesCGINC = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Shaders", "cginc", "Defines.cginc");
            string pathToCoreCGINC = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Shaders", "cginc", "Core.cginc");
            string pathToShaderKeywordsFile = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Editor", "Shader Generator", "Templates", "Keywords.txt");

            pathToDefinesCGINC = "#include \"" + pathToDefinesCGINC.Replace(Path.DirectorySeparatorChar, '/') + "\"";
            pathToCoreCGINC = "#include \"" + pathToCoreCGINC.Replace(Path.DirectorySeparatorChar, '/') + "\"";

            List<string> keywordsFile = File.ReadAllLines(pathToShaderKeywordsFile).ToList();
            keywordsFile.RemoveAll(x => x.Contains("_AD_EDGE_UV_DISTORTION_SOURCE_CUSTOM_MAP"));

            List<string> defines = new List<string>();
            defines.Add(System.Environment.NewLine);
            defines.AddRange(keywordsFile);

            defines.Add(System.Environment.NewLine);
            defines.Add("#define ADVANCED_DISSOLVE_SHADER_GRAPH");

            switch (EditorUtilities.GetCurrentRenderPipeline())
            {
                case EditorUtilities.RenderPipeline.BuiltIn:
                    defines.Add("#define ADVANCED_DISSOLVE_BUILTIN_RENDER_PIPELINE");
                    break;
                case EditorUtilities.RenderPipeline.Universal:
                    defines.Add("#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE");
                    break;
                case EditorUtilities.RenderPipeline.HighDefinition:
                    defines.Add("#define ADVANCED_DISSOLVE_HIGH_DEFINITION_RENDER_PIPELINE");
                    break;

                default:
                    return false;
            }

            defines.Add(pathToDefinesCGINC);
            defines.Add("/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////");
            defines.Add(System.Environment.NewLine);

            List<string> coreData = new List<string>();
            coreData.Add(System.Environment.NewLine);
            coreData.Add("//Advanced Dissolve");
            coreData.Add(pathToCoreCGINC);
            coreData.Add(System.Environment.NewLine);


            bool definesAdded = false;
            bool coreDataAdded = false;
            bool codeAdded = false;
            string customCutoutAlpha = "1";
            string customEdgeColor = "1";

            string surfaceAlbedo = string.Empty;
            bool useEmission = false;


            for (int i = 0; i < newShaderFile.Count; i++)
            {
                //Detect current shader pass
                string shaderPassName = GetShaderPassFromString(newShaderFile[i]);
                bool isMetaPass = shaderPassName.ToLowerInvariant().Contains("meta");

                //Add keywords
                if (newShaderFile[i].Contains("CBUFFER_START(UnityPerMaterial)"))
                {
                    newShaderFile.InsertRange(i, defines);
                    i += defines.Count;

                    //Define meta pass
                    if (isMetaPass)
                    {
                        newShaderFile.Insert(i - 4, "#define ADVANCED_DISSOLVE_META_PASS");

                        i += 1;
                    }

                    definesAdded = true;
                }


                //Add core data
                if (newShaderFile[i].Contains("SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)"))
                {
                    GetSurfaceProperties(newShaderFile, i, out surfaceAlbedo, out useEmission);


                    newShaderFile.InsertRange(i, coreData);
                    i += coreData.Count;

                    coreDataAdded = true;
                }

                
                //Find Custom Cutout Alpha & Custom Edge Color
                if (newShaderFile[i].Contains(methodName))
                {
                    if (newShaderFile[i].Contains("void ") == false &&
                        newShaderFile[i].Contains(";") &&
                        newShaderFile[i].Contains(")") &&
                        newShaderFile[i].Contains("(") &&
                        newShaderFile[i].Contains(","))
                    {
                        //AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, /*customCutoutAlphaSource*/half(0)/*customCutoutAlphaSource*/, /*customEdgeColor*/half4 (0, 0, 0, 0)/*customEdgeColor*/, _AdvancedDissolve_084937de6428488da5ecafa571935772_Out_2_Float);
                        //                                                                                                                                                                                 ↑                                                ↑              
                        //                                                                                                                                                                                 |                                                |               
                        //                                                                                                                                                                                 |                                                |               
                        //index1 - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - |                                                |
                        //                                                                                                                                                                                                                                  |               
                        //index2 - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - - -

                        customCutoutAlpha = ExtractBetween(newShaderFile[i], "/*customCutoutAlphaSource*/");
                        customEdgeColor = ExtractBetween(newShaderFile[i], "/*customEdgeColor*/");

                        newShaderFile[i] = newShaderFile[i].Replace("/*customCutoutAlphaSource*/", string.Empty).Replace("/*customEdgeColor*/", string.Empty);
                    }
                }

                //Add core method
                if (newShaderFile[i].Contains("return surface;"))
                {
                    newShaderFile[i] = string.Empty;

                    List<string> code = new List<string>();
                    code.Add(System.Environment.NewLine);

                    code.Add(GetShaderCode(customCutoutAlpha, customEdgeColor, surfaceAlbedo, useEmission));

                    code.Add(System.Environment.NewLine);
                    code.Add("return surface;");


                    newShaderFile.InsertRange(i, code);
                    i += code.Count;

                    codeAdded = true;
                }
            }


            //Make sure shader always has '_ALPHATEST_ON' keyword
            for (int i = 0; i < newShaderFile.Count; i++)
            {
                if (newShaderFile[i].Contains("#pragma") && newShaderFile[i].Contains("shader_feature"))
                {
                    if (newShaderFile[i].Contains("_BUILTIN_AlphaClip"))
                        newShaderFile[i] = "#define _BUILTIN_AlphaClip 1";

                    if (newShaderFile[i].Contains("_BUILTIN_ALPHATEST_ON"))
                        newShaderFile[i] = "#define _BUILTIN_ALPHATEST_ON 1";

                    if (newShaderFile[i].Contains("_ALPHATEST_ON"))
                        newShaderFile[i] = "#define _ALPHATEST_ON 1";
                }
            }


            return definesAdded && coreDataAdded && codeAdded ? true : false;
        }
        static void AddCustomEditor(List<string> newShaderFile)
        {
            //Find defult "CustomEditor" and replace it
            //Loop of 10 iterations is enough to find "CustomEditor"

            int customEditroLineID = -1;

            for (int i = newShaderFile.Count - 1; i >= newShaderFile.Count - 10; i -= 1)
            {
                if (newShaderFile[i].Contains("CustomEditorForRenderPipeline"))
                {
                    customEditroLineID = i;
                    break;
                }
            }

            if (customEditroLineID != -1)
            {
                string newCustomEditor = GetCustomEditorName(newShaderFile[customEditroLineID]);

                //Comment old editor
                newShaderFile[customEditroLineID] = "//" + newShaderFile[customEditroLineID];

                //Add new editor
                newShaderFile.Insert(customEditroLineID + 1, newCustomEditor);
            }


            //No "CustomEditor" detected
            else
            {
                //Find the end of a shader file
                for (int i = newShaderFile.Count - 1; i >= newShaderFile.Count - 10; i -= 1)
                {
                    if (newShaderFile[i].Trim() == "}")
                    {
                        newShaderFile.Insert(i, string.Format("    CustomEditor \"AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.{0}\"", GetCustomEditorName(string.Empty)));
                        break;
                    }
                }
            }
        }
        static string GetCustomEditorName(string defaultCustomEditor)
        {
            switch (EditorUtilities.GetCurrentRenderPipeline())
            {
                case EditorUtilities.RenderPipeline.BuiltIn:
                    {
                        if (defaultCustomEditor.Contains("UnityEditor.Rendering.BuiltIn.ShaderGraph."))
                            return defaultCustomEditor.Replace("UnityEditor.Rendering.BuiltIn.ShaderGraph.", "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.");
                    }
                    break;

                case EditorUtilities.RenderPipeline.Universal:
                    {
                        if (defaultCustomEditor.Contains("ShaderGraphUnlitGUI"))
                            return "CustomEditorForRenderPipeline \"AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphUnlitGUI\" \"UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset\"";
                        else if (defaultCustomEditor.Contains("ShaderGraphLitGUI"))
                            return "CustomEditorForRenderPipeline \"AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphLitGUI\" \"UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset\"";
                    }
                    break;

                case EditorUtilities.RenderPipeline.HighDefinition:
                    {
                        if (defaultCustomEditor.Contains("Rendering.HighDefinition.HDUnlitGUI"))
                            return defaultCustomEditor.Replace("Rendering.HighDefinition.HDUnlitGUI", "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphGUI");

                        if (defaultCustomEditor.Contains("Rendering.HighDefinition.DecalShaderGraphGUI"))
                            return defaultCustomEditor.Replace("Rendering.HighDefinition.DecalShaderGraphGUI", "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphGUI");

                        if (defaultCustomEditor.Contains("Rendering.HighDefinition.LightingShaderGraphGUI"))
                            return defaultCustomEditor.Replace("Rendering.HighDefinition.LightingShaderGraphGUI", "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphGUI");

                        if (defaultCustomEditor.Contains("Rendering.HighDefinition.LitShaderGraphGUI"))
                            return defaultCustomEditor.Replace("Rendering.HighDefinition.LitShaderGraphGUI", "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphGUI");
                    }
                    break;

                default: break;

            }


            Debug.LogError("Undefined custom material editor.\n");

            return string.Empty;

        }


        static bool IsShaderGraphSuitable(List<string> newShaderFile)
        {
            if (newShaderFile == null || newShaderFile.Count < 10)
                return false;


            GUIContent[] unsupportedShaderGraphTargets = new GUIContent[]
            {
                new GUIContent("BuiltInCanvasSubTarget", "Canvas"),

                new GUIContent("UniversalSpriteUnlitSubTarget", "Sprite"),
                new GUIContent("UniversalSpriteLitSubTarget", "Sprite"),
                new GUIContent("UniversalSpriteCustomLitSubTarget", "Sprite"),
                new GUIContent("UniversalDecalSubTarget", "Decal"),
                new GUIContent("UniversalFullscreenSubTarget", "Fullscreen"),
                new GUIContent("UniversalSixWaySubTarget", "Six-way Smoke Lit"),
                new GUIContent("UniversalCanvasSubTarget", "Canvas"),

                new GUIContent("HDSixWaySubTarget", "Six-way Smoke Lit"),
                new GUIContent("DecalSubTarget", "Decal"),
                new GUIContent("FogVolumeSubTarget", "Fog Volume"),
                new GUIContent("HDFullscreenSubTarget", "Fullscreen"),
                new GUIContent("HDCanvasSubTarget", "Canvas"),
                new GUIContent("WaterSubTarget", "Water"),
                new GUIContent("WaterDecalSubTarget", "Water Decal")
            };

            GUIContent[] unsupportedShaderPass = new GUIContent[]
            {
                new GUIContent("Default", "UI"),

                new GUIContent("SpriteLit", "Sprite"),
                new GUIContent("SpriteUnlit", "Sprite"),
                new GUIContent("SpriteNormal", "Sprite"),
                new GUIContent("SpriteForward", "Sprite"),
                new GUIContent("DBufferProjector", "Decal"),
                new GUIContent("DecalScreenSpaceProjector", "Decal"),
                new GUIContent("DecalGBufferProjector", "Decal"),
                new GUIContent("DBufferMesh", "Decal"),
                new GUIContent("DecalScreenSpaceMesh", "Decal"),
                new GUIContent("DecalGBufferMesh", "Decal"),

                new GUIContent("PBRSkycubemap", "Physically Based Sky"),
                new GUIContent("PBRSky", "Physically Based Sky")
            };


            foreach (var line in newShaderFile)
            {
                if (line.Trim().StartsWith("//"))
                    continue;


                if (GetShaderGraphTargetId(line, out string shaderGraphTargetId))
                {
                    for (int i = 0; i < unsupportedShaderGraphTargets.Length; i++)
                    {
                        if (shaderGraphTargetId == unsupportedShaderGraphTargets[i].text)
                        {
                            Log.Message(LogType.Error, $"{unsupportedShaderGraphTargets[i].tooltip} shader is not supported.");
                            return false;
                        }
                    }
                }

                if (GetShaderPass(line, out string shaderPass))
                {
                    for (int i = 0; i < unsupportedShaderPass.Length; i++)
                    {
                        if (shaderPass == unsupportedShaderPass[i].text)
                        {
                            Log.Message(LogType.Error, $"{unsupportedShaderPass[i].tooltip} shader is not supported.");
                            return false;
                        }
                    }
                }

                if (line.Contains("#pragma ") && line.Contains("hull "))
                {
                    Log.Message(LogType.Error, "Tessellation shader is not supported.");
                    return false;
                }
            }

            return true;
        }
        static bool GetShaderPass(string line, out string passName)
        {
            //Name "ShadowCaster"

            line = line.Trim();
            if (line.StartsWith("Name") && line.EndsWith("\""))
            {
                line = line.Replace("Name", string.Empty).Replace("\"", string.Empty).Replace(" ", string.Empty).Trim();
                if (string.IsNullOrEmpty(line) == false)
                {
                    passName = line;
                    return true;
                }
            }

            passName = string.Empty;
            return false;
        }
        static string GetShaderPassFromString(string line)
        {
            //Name "Depth Only"              <------ example


            if (string.IsNullOrEmpty(line) || line.Contains("Name \"") == false)
                return string.Empty;

            //Remove "Name", ", space
            line = line.Replace("Name", string.Empty).Replace("\"", string.Empty).Replace(" ", string.Empty).Trim();

            return line;
        }
        static void GetSurfaceProperties(List<string> newShaderFile, int startIndex, out string albedo, out bool emission)
        {
            albedo = string.Empty;
            emission = false;


            for (int i = startIndex; i < newShaderFile.Count; i++)
            {
                if (newShaderFile[i].Contains("surface.Albedo = "))
                    albedo = "Albedo";

                if (newShaderFile[i].Contains("surface.BaseColor = "))
                    albedo = "BaseColor";

                if (newShaderFile[i].Contains("surface.Color = "))
                    albedo = "Color";

                if (newShaderFile[i].Contains("surface.Emission = "))
                    emission = true;

                if (newShaderFile[i].Contains("return surface;"))
                    return;
            }

            Debug.LogError("Uknown Surface Properties");
        }
        static string GetShaderCode(string customCutoutAlpha, string customEdgeColor, string albedo, bool useEmission)
        {
            string code = "AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, " + customCutoutAlpha + ", " + customEdgeColor;

            code += string.Format(", {0}{1}surface.Alpha, surface.AlphaClipThreshold);",
                                                                                        string.IsNullOrEmpty(albedo) ? string.Empty : ("surface." + albedo + ", "),
                                                                                        useEmission ? ("surface.Emission, ") : string.Empty);


            return code;
        }
        static bool GetShaderGraphTargetId(string line, out string shaderGraphTarget)
        {
            //"ShaderGraphTargetId"="HDSixWaySubTarget"

            line = line.Trim();
            if (line.StartsWith("\"") && line.Contains("ShaderGraphTargetId") && line.Contains("="))
            {
                line = line.Replace("ShaderGraphTargetId", string.Empty).Replace("=", string.Empty).Replace("\"", string.Empty).Trim();
                if (string.IsNullOrEmpty(line) == false)
                {
                    shaderGraphTarget = line;
                    return true;
                }
            }

            shaderGraphTarget = string.Empty;
            return false;
        }

        static string GetShaderGraphHLSLCode(string shaderGraphAssetPath)
        {
            AssetImporter importer = AssetImporter.GetAtPath(shaderGraphAssetPath);
            string assetName = Path.GetFileNameWithoutExtension(importer.assetPath);


            var textGraph = File.ReadAllText(importer.assetPath, Encoding.UTF8);
            var graphObject = ScriptableObject.CreateInstance<GraphObject>();
            graphObject.hideFlags = HideFlags.HideAndDontSave;
            bool isSubGraph;
            var extension = Path.GetExtension(importer.assetPath).Replace(".", "");
            switch (extension)
            {
                case ShaderGraphImporter.Extension:
                    isSubGraph = false;
                    break;
                case ShaderGraphImporter.LegacyExtension:
                    isSubGraph = false;
                    break;
                case ShaderSubGraphImporter.Extension:
                    isSubGraph = true;
                    break;
                default:
                    throw new Exception($"Invalid file extension {extension}");
            }
            var assetGuid = AssetDatabase.AssetPathToGUID(importer.assetPath);
            graphObject.graph = new GraphData
            {
                assetGuid = assetGuid,
                isSubGraph = isSubGraph,
                messageManager = null
            };
            MultiJson.Deserialize(graphObject.graph, textGraph);
            graphObject.graph.OnEnable();
            graphObject.graph.ValidateGraph();

            var generator = new Generator(graphObject.graph, null, GenerationMode.ForReals, assetName, null);

            return generator.generatedShader;
        }
        static string CreateShaderAssetFile(List<string> newShaderFile, string shaderGraphAssetPath, Shader targetShader)
        {
            string savePath = targetShader == null ? GetGeneratedShaderPath(shaderGraphAssetPath) : AssetDatabase.GetAssetPath(targetShader);

            string[] normalized = newShaderFile.Select(s => s.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine)).ToArray();

            File.WriteAllLines(savePath, normalized);

            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

            UnityEditor.EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath(savePath, typeof(Shader)));


            return savePath;
        }
        internal static string GetGeneratedShaderPath(string shaderGraphAssetPath)
        {
            return Path.Combine(Path.GetDirectoryName(shaderGraphAssetPath), Path.GetFileNameWithoutExtension(shaderGraphAssetPath) + $"{nameSuffix}.shader");
        }
        static string SaveSourceShaderGraph(string shaderGraphAssetPath)
        {
            string body = Environment.NewLine;
            body += "/*ShaderGraphBody_Begin";
            body += Environment.NewLine;
            body += File.ReadAllText(shaderGraphAssetPath);
            body += Environment.NewLine;
            body += "ShaderGraphBody_End*/";

            return body;
        }
        static bool ReadSourceShaderGraph(string shaderAssetPath, out string body)
        {
            body = string.Empty;

            string text = File.ReadAllText(shaderAssetPath);

            Match match = Regex.Match(
                text,
                @"ShaderGraphBody_Begin\s*(\{.*?\})\s*ShaderGraphBody_End",
                RegexOptions.Singleline);

            if (match.Success)
            {
                body = match.Groups[1].Value;

                return string.IsNullOrEmpty(body) ? false : true;
            }


            return false;
        }

        static string ExtractBetween(string input, string marker)
        {
            int first = input.IndexOf(marker);

            if (first == -1)
                return string.Empty;

            first += marker.Length;

            int second = input.IndexOf(marker, first);

            if (second == -1)
                return string.Empty;

            return input.Substring(first, second - first);
        }
    }
}