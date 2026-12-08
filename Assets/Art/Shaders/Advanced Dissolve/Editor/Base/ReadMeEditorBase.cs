// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>

using System.IO;

using UnityEngine;
using UnityEditor;


namespace AmazingAssets.AdvancedDissolve.Editor
{
    internal class ReadMeEditorBase : UnityEditor.Editor
    {
        const float k_Space = 16f;


        protected override void OnHeaderGUI()
        {

        }
        public override void OnInspectorGUI()
        {
            var iconWidth = Mathf.Min(UnityEditor.EditorGUIUtility.currentViewWidth / 3f - 20f, 128f);

            GUILayout.Space(k_Space);
            using (new EditorGUIHelper.EditorGUILayoutBeginHorizontal())
            {
                Rect logoRect = EditorGUILayout.GetControlRect(GUILayout.Width(iconWidth), GUILayout.Height(iconWidth));
                if (GUI.Button(logoRect, EditorResources.IconAssetLogo))
                    EditorUtilities.PingObject(target);

                UnityEditor.EditorGUIUtility.AddCursorRect(logoRect, MouseCursor.Link);

                GUILayout.Space(k_Space);
                using (new EditorGUIHelper.EditorGUILayoutBeginVertical())
                {
                    GUILayout.FlexibleSpace();
                    EditorGUILayout.LabelField(About.name, EditorResources.GUIStyleReadMeTitle);
                    EditorGUILayout.LabelField("Installed version <b>" + About.version + "</b>", EditorResources.GUIStyleCenteredGreyMiniLabel);
                    GUILayout.FlexibleSpace();
                }
                GUILayout.FlexibleSpace();
            }

            Rect rc = GUILayoutUtility.GetLastRect();
            rc.yMin = rc.yMax + 15;
            rc.height = 1;
            rc.xMin -= 50;
            rc.xMax += 50;
            EditorGUI.DrawRect(rc, Color.gray);


            GUILayout.Space(k_Space * 0.5f);
            //Thank you
            {
                Rect reviewRect = EditorGUILayout.GetControlRect();
                GUILayout.Label($"Thank you for using <b>{About.name}</b>.\nIf you find this asset useful and enjoy it, please consider leaving a review and rating. Your feedback encourages us to continue supporting, updating, and improving it.", EditorResources.GUIStyleReadMeRichTextLabel);
                if (LinkLabel(new GUIContent("Leave review and rating")))
                    Application.OpenURL(About.storeURL);
            }

            GUILayout.Space(k_Space * 1.5f);
            //Example Scenes
            {
                DrawPackages();
            }

            GUILayout.Space(k_Space);
            //Documentation
            {
                GUILayout.Label("Documentation", EditorResources.GUIStyleReadMeHeading);

                if (LinkLabel(new GUIContent("Open online documentation")))
                    Application.OpenURL(About.documentationURL);
            }

            GUILayout.Space(k_Space);
            //Forum
            {
                GUILayout.Label("Forum", EditorResources.GUIStyleReadMeHeading);

                if (LinkLabel(new GUIContent("Get answers")))
                    Application.OpenURL(About.forumURL);
            }

            GUILayout.Space(k_Space);
            //Support
            {
                GUILayout.Label("Support and bug report", EditorResources.GUIStyleReadMeHeading);

                if (LinkLabel(new GUIContent("Submit a report")))
                    Application.OpenURL("mailto:" + About.supportEmail);
            }

            GUILayout.Space(k_Space);
            //Support
            {
                GUILayout.Label("More Assets", EditorResources.GUIStyleReadMeHeading);

                if (LinkLabel(new GUIContent("Open publisher page")))
                    Application.OpenURL(About.publisherPage);
            }
        }

        bool LinkLabel(GUIContent label, params GUILayoutOption[] options)
        {
            var position = GUILayoutUtility.GetRect(label, EditorResources.GUIStyleReadMeLink, options);

            Handles.BeginGUI();
            Handles.color = EditorResources.GUIStyleReadMeLink.normal.textColor;
            Handles.DrawLine(new Vector3(position.xMin, position.yMax), new Vector3(position.xMax, position.yMax));
            Handles.color = Color.white;
            Handles.EndGUI();

            UnityEditor.EditorGUIUtility.AddCursorRect(position, MouseCursor.Link);

            return GUI.Button(position, label, EditorResources.GUIStyleReadMeLink);
        }
        void DrawPackages()
        {
            EditorGUILayout.LabelField($"Packages", EditorResources.GUIStyleReadMeHeading);
            GUILayout.Space(2);

            int labelWidth = 160;
            int buttonWidth = 110;

            using (new EditorGUIHelper.EditorGUILayoutBeginVertical(EditorResources.GUIStyleReadMePacakges))
            {
                using (new EditorGUIHelper.EditorGUILayoutBeginHorizontal())
                {
                    EditorGUILayout.LabelField("Tutorial Scenes", GUILayout.Width(labelWidth));

                    if (GUILayout.Button("Import", GUILayout.Width(buttonWidth)))
                    {
                        ImportTutorialScenesPackage();
                    }

                    GUILayout.FlexibleSpace();
                }

                using (new EditorGUIHelper.EditorGUILayoutBeginHorizontal())
                {
                    EditorGUILayout.LabelField("Demo Scenes", GUILayout.Width(labelWidth));

                    if (GUILayout.Button("Download", GUILayout.Width(buttonWidth)))
                    {
                        string downloadURL = string.Empty;
                        switch (Utilities.GetCurrentRenderPipeline())
                        {
                            case Utilities.Enum.RenderPipeline.BuiltIn:
                                downloadURL = "https://drive.usercontent.google.com/download?id=1gESO6bRsYvZ7PoHZrUndFlB-Pmn-5wUj&export=download";
                                break;

                            case Utilities.Enum.RenderPipeline.Universal:
                                downloadURL = "https://drive.usercontent.google.com/download?id=1WFqTjzLB8pXtZqiyx8p3lohgh-jbnNgI&export=download";
                                break;

                            case Utilities.Enum.RenderPipeline.HighDefinition:
                                downloadURL = "https://drive.usercontent.google.com/download?id=1qp2MSWprVftvNxUJJ4eVX08KIWhDm_R6&export=download";
                                break;

                            default:
                                break;
                        }

                        if(string.IsNullOrEmpty(downloadURL) == false)
                            Application.OpenURL(downloadURL);
                    }

                    GUILayout.FlexibleSpace();
                }

                using (new EditorGUIHelper.EditorGUILayoutBeginHorizontal())
                {
                    EditorGUILayout.LabelField("TextMesh Pro Shaders", GUILayout.Width(labelWidth));

                    if (GUILayout.Button("Import", GUILayout.Width(buttonWidth)))
                    {
                        inportTextMeshProShaders();
                    }

                    GUILayout.FlexibleSpace();
                }
            }
        }

        static void ImportTutorialScenesPackage()
        {
            string packagePath = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Packages", "Tutorial Scenes.unitypackage");

            if (File.Exists(packagePath))
            {
                string packageUISystem = "com.unity.ugui";

                bool uiSystemPackageIsInstalled = EditorUtilities.IsPackageInstalled(packageUISystem);


                if (uiSystemPackageIsInstalled)
                {
                    UnityEditor.AssetDatabase.ImportPackage(packagePath, true);
                }
                else
                {
                    string message = "Required packages are missing:\n\n";
                    if (uiSystemPackageIsInstalled == false)
                        message += $"{packageUISystem}\n";

                    int state = UnityEditor.EditorUtility.DisplayDialogComplex("Import Example Scenes", message, "Import missing packages and example scene files", "Import only example scenes", "Cancel");
                    switch (state)
                    {
                        case 0:
                            {
                                if (uiSystemPackageIsInstalled == false)
                                    EditorUtilities.InstallPackageFromPackageManager(packageUISystem);

                                UnityEditor.AssetDatabase.ImportPackage(packagePath, true);
                            }
                            break;

                        case 1:
                            {
                                UnityEditor.AssetDatabase.ImportPackage(packagePath, true);
                            }
                            break;

                        default:
                            break;
                    }
                }
            }
            else
                Utilities.Log(LogType.Warning, $"{packagePath} is missing.");
        }
        static void inportTextMeshProShaders()
        {
            string packagePath = Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "Packages", "TextMeshPro.unitypackage");

            if (File.Exists(packagePath))
                UnityEditor.AssetDatabase.ImportPackage(packagePath, true);
            else
                Utilities.Log(LogType.Warning, $"{packagePath} is missing.");
        }
    }


    class ReadMePostprocessor : AssetPostprocessor
    {
        static readonly uint k_Version = 0;
        public override uint GetVersion() { return k_Version; }

        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths, bool didDomainReload)
        {
            string assetName = EditorUtilities.RemoveWhiteSpace(About.name);
            foreach (string str in importedAssets)
            {
                if (str.Contains($"AmazingAssets.{assetName}.Editor") ||
                    str.Contains($"AmazingAssets.{assetName}Editor"))
                {
                    EditorApplication.delayCall += () =>
                    {
                        EditorUtilities.PingObject(Path.Combine(EditorUtilities.GetThisAssetProjectPath(), "ReadMe.asset"));
                    };
                }
            }
        }
    }

}