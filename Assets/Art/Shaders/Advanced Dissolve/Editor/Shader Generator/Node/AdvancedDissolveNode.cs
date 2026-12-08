// Advanced Dissolve <https://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>

using System;
using System.IO;
using System.Linq;
using System.Reflection;

using UnityEngine;
using UnityEditor;
using UnityEditor.Graphing;
using UnityEditor.ShaderGraph;
using UnityEditor.ShaderGraph.Internal;


namespace AmazingAssets.AdvancedDissolve.Editor
{
    [Title("Amazing Assets", "Advanced Dissolve")]
    class AdvancedDissolveNode : AbstractMaterialNode, IGeneratesBodyCode, IGeneratesFunction, IMayRequireMeshUV, IMayRequirePosition, IMayRequireNormal
    {
        public override string documentationURL => About.documentationURL;


        const int InputSlotUserDefinedCutoutID = 0;
        const int InputSlotUserDefinedEdgeColorID = 1;
        const int OutputSlotID = 2;

        const string InputSlotUserDefinedCutoutName = "User Defined Cutout";
        const string InputSlotUserDefinedEdgeColorName = "User Defined Edge Color";
        const string OutputSlotName = "Out";

        [SerializeField] float m_UserDefinedCutout = 0f;
        [SerializeField] Vector4 m_UserDefinedEdgeColor = Vector4.zero;




        [ButtonControl(false, "GenerateButtonCallback")]
        int m_ButtonGenerate { get; set; }
        public UnityEngine.UIElements.Button buttonGenerate;


        private Shader m_AdvancedDissolveNodeTargetShader;
        [ObjectControl(false, "InitTargetShader", "")]
        public Shader AdvancedDissolveNodeTargetShader
        {
            get { return m_AdvancedDissolveNodeTargetShader; }
            set
            {
                if (m_AdvancedDissolveNodeTargetShader == value)
                    return;

                m_AdvancedDissolveNodeTargetShader = value;
            }
        }
        UnityEditor.UIElements.ObjectField targetShaderObjectField;



        public AdvancedDissolveNode()
        {
            name = "Advanced Dissolve";

            UpdateNodeAfterDeserialization();
        }
        public override void ValidateNode()
        {
            base.ValidateNode();
        }
        public sealed override void UpdateNodeAfterDeserialization()
        {
            AddSlot(new Vector1MaterialSlot(InputSlotUserDefinedCutoutID, InputSlotUserDefinedCutoutName, InputSlotUserDefinedCutoutName, SlotType.Input, m_UserDefinedCutout));
            AddSlot(new Vector4MaterialSlot(InputSlotUserDefinedEdgeColorID, InputSlotUserDefinedEdgeColorName, InputSlotUserDefinedEdgeColorName, SlotType.Input, m_UserDefinedEdgeColor));
            AddSlot(new Vector1MaterialSlot(OutputSlotID, OutputSlotName, OutputSlotName, SlotType.Output, 0, ShaderStageCapability.Fragment));

            RemoveSlotsNameNotMatching(new[] { InputSlotUserDefinedCutoutID, InputSlotUserDefinedEdgeColorID, OutputSlotID });
        }
        string GetFunctionName()
        {
            return $"{ShaderGenerator.methodName}_float";
        }
        public void GenerateNodeCode(ShaderStringBuilder sb, GenerationMode generationMode)
        {
            var userDefinedCutoutValue = GetSlotValue(InputSlotUserDefinedCutoutID, generationMode);
            var userDefinedEdgeColorValue = GetSlotValue(InputSlotUserDefinedEdgeColorID, generationMode);

            var outputName = GetVariableNameForSlot(OutputSlotID);

            sb.AppendLine(string.Format("float {0};", outputName));

            //float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Value
            sb.AppendLine("{0}({1}, {2}, {3}, {4}, {5}, {6}, {7}, {8}, {9});", 
                          GetFunctionName(), 
                          "IN.uv0.xy",
                          "IN.ObjectSpacePosition",
                          "IN.WorldSpacePosition",
                          "IN.AbsoluteWorldSpacePosition",
                          "IN.ObjectSpaceNormal",
                          "IN.WorldSpaceNormal",
                          "/*customCutoutAlphaSource*/" + userDefinedCutoutValue + "/*customCutoutAlphaSource*/",
                          "/*customEdgeColor*/" + userDefinedEdgeColorValue + "/*customEdgeColor*/",
                          outputName);
        }
        public void GenerateNodeFunction(FunctionRegistry registry, GenerationMode generationMode)
        {
            registry.ProvideFunction(GetFunctionName(), s =>
            {
                s.AppendLine($"void {GetFunctionName()}(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)");

                using (s.BlockScope())
                {
                    s.AddLine("Out = 0;");
                }
            });
        }
        public bool RequiresMeshUV(UVChannel channel, ShaderStageCapability stageCapability)
        {
            return channel == UVChannel.UV0;
        }

        public NeededCoordinateSpace RequiresPosition(ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return NeededCoordinateSpace.Object | NeededCoordinateSpace.World | NeededCoordinateSpace.AbsoluteWorld;
        }

        public NeededCoordinateSpace RequiresNormal(ShaderStageCapability stageCapability = ShaderStageCapability.All)
        {
            return NeededCoordinateSpace.Object | NeededCoordinateSpace.World;
        }

        public void InitTargetShader(UnityEditor.UIElements.ObjectField m_PropertyInfo)
        {
            targetShaderObjectField = m_PropertyInfo;
            targetShaderObjectField.SetEnabled(false);

            TargetShaderUpdate();
        }
        void TargetShaderUpdate()
        {
            string targetShaderAssetPath = ShaderGenerator.GetGeneratedShaderPath(GetThisShaderGraphAssetPath());
            if (File.Exists(targetShaderAssetPath) == false)
                AdvancedDissolveNodeTargetShader = null;
            else
                AdvancedDissolveNodeTargetShader = AssetDatabase.LoadAssetAtPath<Shader>(targetShaderAssetPath);

            targetShaderObjectField.value = AdvancedDissolveNodeTargetShader;
            targetShaderObjectField.tooltip = AdvancedDissolveNodeTargetShader == null ? string.Empty : Path.GetFileNameWithoutExtension(targetShaderAssetPath);

            targetShaderObjectField.MarkDirtyRepaint();


            this.Dirty(ModificationScope.Node);
        }

        public void GenerateButtonCallback()
        {
            if (owner.isSubGraph)
                EditorUtility.DisplayDialog("Error", "Advanced Dissolve shader cannot be generated from the sub-graph.", "Ok");
            else
            {
                //Make sure correct target shader is selected
                TargetShaderUpdate();

                //Save graph before generating 
                SaveCurrentGraph(this.owner.assetGuid);

                //Generate
                ShaderGenerator.Generate(GetThisShaderGraphAssetPath(), AdvancedDissolveNodeTargetShader, false);

                //Update target shader
                TargetShaderUpdate();
            }
        }

        public void SaveCurrentGraph(string targetGuid)
        {
            var assemblies = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies();

            var windowType = assemblies
                .Select(a => a.GetType("UnityEditor.ShaderGraph.Drawing.MaterialGraphEditWindow"))
                .FirstOrDefault(t => t != null);

            if (windowType != null)
            {
                var windows = Resources.FindObjectsOfTypeAll(windowType);

                foreach (var window in windows)
                {
                    var guidField = windowType.GetField("m_Selected", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (guidField == null)
                        continue;

                    var guidValue = guidField.GetValue(window) as string;
                    if (string.IsNullOrEmpty(guidValue))
                        continue;

                    if (guidValue == targetGuid)
                    {
                        var method = windowType.GetMethod("SaveAsset", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        if (method != null)
                        {
                            method.Invoke(window, null);
                            return;
                        }
                    }
                }
            }

            Debug.LogWarning("Shader Graph is not saved.");
        }
        string GetThisShaderGraphAssetPath()
        {
            return AssetDatabase.GUIDToAssetPath(this.owner.assetGuid);
        }

        
    }
}