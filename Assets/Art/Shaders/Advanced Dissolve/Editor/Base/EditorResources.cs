// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>

using System.IO;

using UnityEngine;
using UnityEditor;


namespace AmazingAssets.AdvancedDissolve.Editor
{
    internal static class EditorResources
    {
        const int fontSize = 11;

        #region Textures       
        static Texture2D iconAssetLogo;
        internal static Texture2D IconAssetLogo => LoadIconFromContainer(ref iconAssetLogo, "AssetLogo");
        static Texture iconError;
        internal static Texture IconError => LoadIconContent(ref iconError, "console.erroricon");
        static Texture iconWarning;
        internal static Texture IconWarning => LoadIconContent(ref iconWarning, "console.warnicon");
        static Texture iconHelp;
        internal static Texture IconHelp => LoadIconContent(ref iconHelp, "_Help@2x");
        static Texture iconGear;
        internal static Texture IconGear => LoadIconContent(ref iconGear, "_Popup@2x");

        #endregion


        #region GUIStyles
        static GUIStyle guiStyleReadMeTitle;
        internal static GUIStyle GUIStyleReadMeTitle
        {
            get
            {
                if (guiStyleReadMeTitle == null)
                {
                    guiStyleReadMeTitle = new GUIStyle(EditorStyles.boldLabel);
                    guiStyleReadMeTitle.alignment = TextAnchor.MiddleCenter;
                    guiStyleReadMeTitle.wordWrap = true;
                    guiStyleReadMeTitle.fontSize = 18;
                    guiStyleReadMeTitle.normal.textColor = UnityEditor.EditorGUIUtility.isProSkin ? Color.white : Color.black;
                }

                return guiStyleReadMeTitle;
            }
        }
        static GUIStyle guiStyleReadMeHeading;
        internal static GUIStyle GUIStyleReadMeHeading
        {
            get
            {
                if (guiStyleReadMeHeading == null)
                {
                    guiStyleReadMeHeading = new GUIStyle(EditorStyles.boldLabel);
                    guiStyleReadMeHeading.fontSize = 16;
                    guiStyleReadMeHeading.wordWrap = true;
                    guiStyleReadMeHeading.normal.textColor = UnityEditor.EditorGUIUtility.isProSkin ? Color.white : Color.black;
                    guiStyleReadMeHeading.hover.textColor = UnityEditor.EditorGUIUtility.isProSkin ? Color.white : Color.black;
                }

                return guiStyleReadMeHeading;
            }
        }
        static GUIStyle guiStyleReadMeLink;
        internal static GUIStyle GUIStyleReadMeLink
        {
            get
            {
                if (guiStyleReadMeLink == null)
                {
                    guiStyleReadMeLink = new GUIStyle(EditorStyles.label);
                    guiStyleReadMeLink.richText = true;
                    guiStyleReadMeLink.fontSize = 13;


                    guiStyleReadMeLink.normal.textColor = new Color(0x00 / 255f, 0x78 / 255f, 0xDA / 255f, 1f);
                    guiStyleReadMeLink.stretchWidth = false;
                }

                return guiStyleReadMeLink;
            }
        }
        static GUIStyle guiStyleReadMeRichTextLabel;
        internal static GUIStyle GUIStyleReadMeRichTextLabel
        {
            get
            {
                if (guiStyleReadMeRichTextLabel == null)
                {
                    guiStyleReadMeRichTextLabel = new GUIStyle(EditorStyles.wordWrappedLabel);
                    guiStyleReadMeRichTextLabel.richText = true;
                    guiStyleReadMeRichTextLabel.normal.textColor = UnityEditor.EditorGUIUtility.isProSkin ? Color.white : Color.black;
                }

                return guiStyleReadMeRichTextLabel;
            }
        }
        static GUIStyle guiStyleReadMePacakges;
        internal static GUIStyle GUIStyleReadMePacakges
        {
            get
            {
                if (guiStyleReadMePacakges == null)
                    guiStyleReadMePacakges = new GUIStyle("IN BigTitle");

                return guiStyleReadMePacakges;
            }
        }
        static GUIStyle guiStyleCenteredGreyMiniLabel;
        internal static GUIStyle GUIStyleCenteredGreyMiniLabel
        {
            get
            {
                if (guiStyleCenteredGreyMiniLabel == null)
                {
                    guiStyleCenteredGreyMiniLabel = new GUIStyle(EditorStyles.centeredGreyMiniLabel);

                    if (UnityEditor.EditorGUIUtility.isProSkin)
                        guiStyleCenteredGreyMiniLabel.normal.textColor = new Color(1, 1, 1, 0.6f);
                    else
                        guiStyleCenteredGreyMiniLabel.normal.textColor = new Color(0, 0, 0, 0.6f);

                    guiStyleCenteredGreyMiniLabel.richText = true;
                }

                return guiStyleCenteredGreyMiniLabel;
            }
        }
        #endregion


        static Texture LoadIconContent(ref Texture texture, string name)
        {
            if (texture == null)
                texture = UnityEditor.EditorGUIUtility.IconContent(name).image;

            return texture;
        }
        static Texture2D LoadIconFromContainer(ref Texture2D texture, string name)
        {
            if (texture == null)
                texture = IconContainerUtility.LoadIcon(name);

            return texture;
        }
        internal static Texture2D LoadIconFromProject(string path, string name)
        {
            string iconPath = Path.Combine(path, name);
            if (File.Exists(iconPath) == false)
                iconPath += ".png";

            byte[] bytes = File.ReadAllBytes(iconPath);
            Texture2D icon = new Texture2D(2, 2);
            icon.LoadImage(bytes);

            return icon;
        }
    }
}