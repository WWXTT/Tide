// Advanced Dissolve <http://u3d.as/16cX>
// Copyright (c) Amazing Assets <https://amazing-assets.gitbook.io/amazing-assets>

Shader "Shader Graph\Advanced Dissolve/Metallic (Cutout) (Advanced Dissolve)"
{
Properties
{
//Advanced Dissolve Properties Start////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////

//Cutout
[HideInInspector]                                                   _AdvancedDissolveCutoutStandardClip("", Range(0,1)) = 0.5

[HideInInspector]											        _AdvancedDissolveCutoutStandardMap1("", 2D) = "white" { }
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap1Tiling("", Vector) = (1, 1, 1, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap1Offset("", Vector) = (0, 0, 0, 0)
[HideInInspector]					                                _AdvancedDissolveCutoutStandardMap1Scroll("", Vector) = (0, 0, 0, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap1Intensity("", Range(0, 1)) = 1
[HideInInspector][Enum(Red, 0, Green, 1, Blue, 2, Alpha, 3)]        _AdvancedDissolveCutoutStandardMap1Channel("", INT) = 3
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveCutoutStandardMap1Invert("", INT) = 0
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap2("", 2D) = "white" { }
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap2Tiling("", Vector) = (1, 1, 1, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap2Offset("", Vector) = (0, 0, 0, 0)
[HideInInspector]					                                _AdvancedDissolveCutoutStandardMap2Scroll("", Vector) = (0, 0, 0, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap2Intensity("", Range(0, 1)) = 1
[HideInInspector][Enum(Red, 0, Green, 1, Blue, 2, Alpha, 3)]        _AdvancedDissolveCutoutStandardMap2Channel("", INT) = 3
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveCutoutStandardMap2Invert("", INT) = 0
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap3("", 2D) = "white" { }
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap3Tiling("", Vector) = (1, 1, 1, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap3Offset("", Vector) = (0, 0, 0, 0)
[HideInInspector]					                                _AdvancedDissolveCutoutStandardMap3Scroll("", Vector) = (0, 0, 0, 0)
[HideInInspector]											        _AdvancedDissolveCutoutStandardMap3Intensity("", Range(0, 1)) = 1
[HideInInspector][Enum(Red, 0, Green, 1, Blue, 2, Alpha, 3)]        _AdvancedDissolveCutoutStandardMap3Channel("", INT) = 3
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveCutoutStandardMap3Invert("", INT) = 0

[HideInInspector][Enum(Multiply, 0, Add, 1)]				        _AdvancedDissolveCutoutStandardMapsBlendType("", Float) = 0
[HideInInspector][Enum(World, 0, Local, 1)]					        _AdvancedDissolveCutoutStandardMapsTriplanarMappingSpace("", Float) = 0	
[HideInInspector][Enum(Constant, 0, Camera Relative, 1)]            _AdvancedDissolveCutoutStandardMapsScreenSpaceUVScale("", Float) = 0
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveCutoutStandardBaseInvert("", INT) = 0

//Geometric
[HideInInspector][AdvancedDissolveToggleFloat]			    	    _AdvancedDissolveCutoutGeometricInvert("", Float) = 0
[HideInInspector]										    	    _AdvancedDissolveCutoutGeometricNoise("", Float) = 0.1	

[HideInInspector][Enum(X, 0, Y, 1, Z, 2)]                           _AdvancedDissolveCutoutGeometricXYZAxis("", Float) = 0
[HideInInspector][Enum(Linear, 0, Symmetrical, 1)]                  _AdvancedDissolveCutoutGeometricXYZStyle("", Float) = 0 
[HideInInspector][Enum(World, 0, Local, 1)]                         _AdvancedDissolveCutoutGeometricXYZSpace("", Float) = 0	 
[HideInInspector]											        _AdvancedDissolveCutoutGeometricXYZRollout("", Float) = 0
[HideInInspector]											        _AdvancedDissolveCutoutGeometricXYZPosition("", Vector) = (0, 0, 0, 0)

[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric1Position("", Vector) = (0,0,0,0)
[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric1Normal("", Vector) = (1,0,0,0)
[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric1Radius("", Float) = 1
[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric1Height("", Float) = 1

[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric2Position("", Vector) = (0,0,0,0)
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric2Normal("", Vector) = (1,0,0,0)
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric2Radius("", Float) = 1
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric2Height("", Float) = 1
 
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric3Position("", Vector) = (0,0,0,0)
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric3Normal("", Vector) = (1,0,0,0)
[HideInInspector]									    		    _AdvancedDissolveCutoutGeometric3Radius("", Float) = 1
[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric3Height("", Float) = 1

[HideInInspector]										    	    _AdvancedDissolveCutoutGeometric4Position("", Vector) = (0,0,0,0)
[HideInInspector]											        _AdvancedDissolveCutoutGeometric4Normal("", Vector) = (1,0,0,0)
[HideInInspector]											        _AdvancedDissolveCutoutGeometric4Radius("", Float) = 1
[HideInInspector]											        _AdvancedDissolveCutoutGeometric4Height("", Float) = 1

//Edge
[HideInInspector]										    	    _AdvancedDissolveEdgeBaseWidthStandard("", Range(0,1)) = 0.1 
[HideInInspector]										    	    _AdvancedDissolveEdgeBaseWidthGeometric("", Range(0,1)) = 0.1 
[HideInInspector][Enum(Solid, 0, Smooth, 1, Smoother, 2)]           _AdvancedDissolveEdgeBaseShape("", INT) = 0
[HideInInspector][AdvancedDissolveColorRGB]  				        _AdvancedDissolveEdgeBaseColor("", Color) = (0,1,0,1)
[HideInInspector]											        _AdvancedDissolveEdgeBaseColorTransparency("", Range(0, 1)) = 1
[HideInInspector][AdvancedDissolveExponental]                       _AdvancedDissolveEdgeBaseColorIntensity("", Vector) = (0, 0, 0, 0)		

[HideInInspector][AdvancedDissolveColorRGB]					        _AdvancedDissolveEdgeAdditionalColor("", color) = (1, 0, 0, 1)
[HideInInspector]											        _AdvancedDissolveEdgeAdditionalColorTransparency("", Range(0, 1)) = 1
[HideInInspector][AdvancedDissolveExponental]			            _AdvancedDissolveEdgeAdditionalColorIntensity("", Vector) = (0, 0, 0, 0)
[HideInInspector]								                    _AdvancedDissolveEdgeAdditionalColorMap("", 2D) = "white" { }
[HideInInspector]					                                _AdvancedDissolveEdgeAdditionalColorMapTiling("", Vector) = (1, 1, 1, 0)
[HideInInspector]					                                _AdvancedDissolveEdgeAdditionalColorMapOffset("", Vector) = (0, 0, 0, 0)
[HideInInspector]					                                _AdvancedDissolveEdgeAdditionalColorMapScroll("", Vector) = (0, 0, 0, 0)
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveEdgeAdditionalColorMapReverse("", FLOAT) = 0
[HideInInspector]											        _AdvancedDissolveEdgeAdditionalColorMapMipmap("", Range(0, 10)) = 1	
[HideInInspector]											        _AdvancedDissolveEdgeAdditionalColorPhaseOffset("", FLOAT) = 0
[HideInInspector]											        _AdvancedDissolveEdgeAdditionalColorAlphaOffset("", Range(-1, 1)) = 0	
[HideInInspector][AdvancedDissolveToggleFloat]				        _AdvancedDissolveEdgeAdditionalColorClipInterpolation("", Float) = 0


[HideInInspector]								                    _AdvancedDissolveEdgeUVDistortionMap("", 2D) = "black" { }
[HideInInspector]					                                _AdvancedDissolveEdgeUVDistortionMapTiling("", Vector) = (1, 1, 1, 0)
[HideInInspector]					                                _AdvancedDissolveEdgeUVDistortionMapOffset("", Vector) = (0, 0, 0, 0)
[HideInInspector]					                                _AdvancedDissolveEdgeUVDistortionMapScroll("", Vector) = (0, 0, 0, 0)
[HideInInspector]				                                    _AdvancedDissolveEdgeUVDistortionStrength("", Float) = 0

[HideInInspector][AdvancedDissolvePositiveFloat]			        _AdvancedDissolveEdgeGIMetaPassMultiplier("", Float) = 1

//Keywords
[HideInInspector][AdvancedDissolveKeywordState]                     _AdvancedDissolveKeywordState("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordCutoutStandardSource]      _AdvancedDissolveKeywordCutoutStandardSource("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordCutoutStandardMappingType] _AdvancedDissolveKeywordCutoutStandardSourceMapsMappingType("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordCutoutGeometricType]       _AdvancedDissolveKeywordCutoutGeometricType("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordCutoutGeometricCount]      _AdvancedDissolveKeywordCutoutGeometricCount("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordEdgeBaseSource]            _AdvancedDissolveKeywordEdgeBaseSource("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordEdgeAdditionalColorSource] _AdvancedDissolveKeywordEdgeAdditionalColorSource("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordEdgeUVDistortionSource]    _AdvancedDissolveKeywordEdgeUVDistortionSource("", INT) = 0
[HideInInspector][AdvancedDissolveKeywordGlobalControlID]           _AdvancedDissolveKeywordGlobalControlID("", INT) = 0

//BakedKeywords
[HideInInspector]                                                   _AdvancedDissolveBakedKeywords("", Vector) = (0,0,0,0)	

//Shader Graph
[HideInInspector]                                                   _AdvancedDissolveShaderGraphGUID("", float) = 0	

//Advanced Dissolve Properties End////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
_Color("Color", Color) = (0, 0, 0, 0)
_Cutout("Alpha Cutoff", Range(0, 1)) = 0.5
[NoScaleOffset]_MainTex("Albedo", 2D) = "white" {}
_AlbedoTiling("Tiling", Vector, 2) = (1, 1, 0, 0)
_Metallic("Metallic", Range(0, 1)) = 0.5
[NoScaleOffset]_MetallicGlossMap("Metallic Map", 2D) = "white" {}
_Glossiness("Smoothness", Range(0, 1)) = 0.5
[Normal][NoScaleOffset]_BumpMap("Normal Map", 2D) = "bump" {}
[NoScaleOffset]_DetailMask("Detail Mask", 2D) = "white" {}
_DetailTiling("Detail Tiling", Vector, 2) = (1, 1, 0, 0)
[NoScaleOffset]_DetailAlbedoMap("Detail Albedo x2", 2D) = "grey" {}
_DetailNormalMapScale("Scale", Float) = 1
[Normal][NoScaleOffset]_DetailNormalMap("Detail Normal Map", 2D) = "bump" {}
[HideInInspector]_QueueOffset("_QueueOffset", Float) = 0
[HideInInspector]_QueueControl("_QueueControl", Float) = -1
[HideInInspector][NoScaleOffset]unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
[HideInInspector][NoScaleOffset]unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
[HideInInspector][NoScaleOffset]unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}
}
SubShader
{
Tags
{
"RenderPipeline"="UniversalPipeline"
"RenderType"="Opaque"
"UniversalMaterialType" = "Lit"
"Queue"="AlphaTest"
"DisableBatching"="False"
"ShaderGraphShader"="true"
"ShaderGraphTargetId"="UniversalLitSubTarget"
}
Pass
{
    Name "ForwardLit"
    Tags
    {
        "LightMode" = "UniversalForward"
    }

// Render State
Cull Off
Blend One Zero
ZTest LEqual
ZWrite On
AlphaToMask On

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma target 4.5 _DEPTH_AS_INPUT_ATTACHMENT_MSAA
#pragma multi_compile_instancing
#pragma instancing_options renderinglayer
#pragma vertex vert
#pragma fragment frag

// Keywords
#pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
#pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
#pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
#pragma multi_compile _ LIGHTMAP_ON
#pragma multi_compile _ DYNAMICLIGHTMAP_ON
#pragma multi_compile _ DIRLIGHTMAP_COMBINED
#pragma multi_compile _ USE_LEGACY_LIGHTMAPS
#pragma multi_compile _ LIGHTMAP_BICUBIC_SAMPLING
#pragma multi_compile _ REFLECTION_PROBE_ROTATION
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
#pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
#pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
#pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
#pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
#pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
#pragma multi_compile _ SHADOWS_SHADOWMASK
#pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
#pragma multi_compile_fragment _ _LIGHT_LAYERS
#pragma multi_compile_fragment _ DEBUG_DISPLAY
#pragma multi_compile_fragment _ _LIGHT_COOKIES
#pragma multi_compile _ _CLUSTER_LIGHT_LOOP
#pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define ATTRIBUTES_NEED_TEXCOORD1
#define ATTRIBUTES_NEED_TEXCOORD2
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TANGENT_WS
#define VARYINGS_NEED_TEXCOORD0
#define VARYINGS_NEED_FOG_AND_VERTEX_LIGHT
#define VARYINGS_NEED_SHADOW_COORD
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_FORWARD
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
 float4 uv1 : TEXCOORD1;
 float4 uv2 : TEXCOORD2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 tangentWS;
 float4 texCoord0;
#if defined(LIGHTMAP_ON)
 float2 staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
 float2 dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
 float3 sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
 float4 probeOcclusion;
#endif
 float4 fogFactorAndVertexLight;
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
 float4 shadowCoord;
#endif
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 TangentSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
#if defined(LIGHTMAP_ON)
 float2 staticLightmapUV : INTERP0;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
 float2 dynamicLightmapUV : INTERP1;
#endif
#if !defined(LIGHTMAP_ON)
 float3 sh : INTERP2;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
 float4 probeOcclusion : INTERP3;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
 float4 shadowCoord : INTERP4;
#endif
 float4 tangentWS : INTERP5;
 float4 texCoord0 : INTERP6;
 float4 fogFactorAndVertexLight : INTERP7;
 float3 positionWS : INTERP8;
 float3 normalWS : INTERP9;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
#if defined(LIGHTMAP_ON)
output.staticLightmapUV = input.staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
output.dynamicLightmapUV = input.dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
output.sh = input.sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
output.probeOcclusion = input.probeOcclusion;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
output.shadowCoord = input.shadowCoord;
#endif
output.tangentWS.xyzw = input.tangentWS;
output.texCoord0.xyzw = input.texCoord0;
output.fogFactorAndVertexLight.xyzw = input.fogFactorAndVertexLight;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
#if defined(LIGHTMAP_ON)
output.staticLightmapUV = input.staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
output.dynamicLightmapUV = input.dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
output.sh = input.sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
output.probeOcclusion = input.probeOcclusion;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
output.shadowCoord = input.shadowCoord;
#endif
output.tangentWS = input.tangentWS.xyzw;
output.texCoord0 = input.texCoord0.xyzw;
output.fogFactorAndVertexLight = input.fogFactorAndVertexLight.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float4_float4(float4 A, float4 B, out float4 Out)
{
Out = A * B;
}

// unity-custom-func-begin
void LerpWhiteTo_float(float3 b, float t, out float3 _out){
half oneMinusT = 1 - t;
_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;
}
// unity-custom-func-end

void Unity_Multiply_float3_float3(float3 A, float3 B, out float3 Out)
{
Out = A * B;
}

void Unity_NormalStrength_float(float3 In, float Strength, out float3 Out)
{
    Out = float3(In.rg * Strength, lerp(1, In.b, saturate(Strength)));
}

void Unity_NormalBlend_float(float3 A, float3 B, out float3 Out)
{
    Out = SafeNormalize(float3(A.rg + B.rg, A.b * B.b));
}

void Unity_Multiply_float_float(float A, float B, out float Out)
{
Out = A * B;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float3 BaseColor;
float3 NormalTS;
float3 Emission;
float Metallic;
float Smoothness;
float Occlusion;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
float4 _Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4 = _Color;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float4 _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4;
Unity_Multiply_float4_float4(_Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4, _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4);
UnityTexture2D _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailAlbedoMap, sampler_DetailAlbedoMap, _DetailAlbedoMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2);
float4 _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.tex, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.samplerstate, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2) );
if (_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_R_4_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.r;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_G_5_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.g;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_B_6_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.b;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_A_7_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.a;
UnityTexture2D _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailMask, sampler_DetailMask, _DetailMask_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2);
float4 _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.tex, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.samplerstate, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2) );
if (_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_R_4_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.r;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_G_5_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.g;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_B_6_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.b;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.a;
float3 _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3;
LerpWhiteTo_float((_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.xyz), _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float, _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3);
float3 _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
Unity_Multiply_float3_float3((_Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4.xyz), _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3, _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3);
UnityTexture2D _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_BumpMap, sampler_BumpMap, _BumpMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2);
float4 _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.tex, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.samplerstate, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2) );
if (_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4);
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_R_4_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.r;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_G_5_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.g;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_B_6_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.b;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_A_7_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.a;
UnityTexture2D _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailNormalMap, sampler_DetailNormalMap, _DetailNormalMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2);
float4 _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.tex, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.samplerstate, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2) );
if (_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4);
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_R_4_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.r;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_G_5_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.g;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_B_6_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.b;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_A_7_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.a;
float _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float = _DetailNormalMapScale;
float3 _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3;
Unity_NormalStrength_float((_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.xyz), _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float, _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3);
float3 _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
Unity_NormalBlend_float((_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.xyz), _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3, _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3);
UnityTexture2D _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MetallicGlossMap, sampler_MetallicGlossMap, _MetallicGlossMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2);
float4 _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.tex, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.samplerstate, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2) );
if (_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_R_4_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.r;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_G_5_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.g;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_B_6_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.b;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.a;
float _Property_5a43ed32f9844383a3fc2e9c22de45a6_Out_0_Float = _Metallic;
float _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float;
Unity_Multiply_float_float(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_R_4_Float, _Property_5a43ed32f9844383a3fc2e9c22de45a6_Out_0_Float, _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float);
float _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float = _Glossiness;
float _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
Unity_Multiply_float_float(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float, _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float, _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float);
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.BaseColor = _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
surface.NormalTS = _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
surface.Emission = float3(0, 0, 0);
surface.Metallic = _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float;
surface.Smoothness = _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
surface.Occlusion = float(1);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.BaseColor, surface.Emission, surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale
    output.TangentSpaceNormal = float3(0.0f, 0.0f, 1.0f);


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/PBRForwardPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "GBuffer"
    Tags
    {
        "LightMode" = "UniversalGBuffer"
    }

// Render State
Cull Off
Blend One Zero
ZTest LEqual
ZWrite On

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 4.5
#pragma exclude_renderers gles3 glcore
#pragma multi_compile_instancing
#pragma instancing_options renderinglayer
#pragma vertex vert
#pragma fragment frag

// Keywords
#pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
#pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
#pragma multi_compile _ LIGHTMAP_ON
#pragma multi_compile _ DYNAMICLIGHTMAP_ON
#pragma multi_compile _ DIRLIGHTMAP_COMBINED
#pragma multi_compile _ USE_LEGACY_LIGHTMAPS
#pragma multi_compile _ LIGHTMAP_BICUBIC_SAMPLING
#pragma multi_compile _ REFLECTION_PROBE_ROTATION
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
#pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
#pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
#pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
#pragma multi_compile _ SHADOWS_SHADOWMASK
#pragma multi_compile _ _MIXED_LIGHTING_SUBTRACTIVE
#pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
#pragma multi_compile_fragment _ _RENDER_PASS_ENABLED
#pragma multi_compile_fragment _ DEBUG_DISPLAY
#pragma multi_compile _ _CLUSTER_LIGHT_LOOP
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define ATTRIBUTES_NEED_TEXCOORD1
#define ATTRIBUTES_NEED_TEXCOORD2
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TANGENT_WS
#define VARYINGS_NEED_TEXCOORD0
#define VARYINGS_NEED_FOG_AND_VERTEX_LIGHT
#define VARYINGS_NEED_SHADOW_COORD
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_GBUFFER
#define _FOG_FRAGMENT 1
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
 float4 uv1 : TEXCOORD1;
 float4 uv2 : TEXCOORD2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 tangentWS;
 float4 texCoord0;
#if defined(LIGHTMAP_ON)
 float2 staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
 float2 dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
 float3 sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
 float4 probeOcclusion;
#endif
 float4 fogFactorAndVertexLight;
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
 float4 shadowCoord;
#endif
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 TangentSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
#if defined(LIGHTMAP_ON)
 float2 staticLightmapUV : INTERP0;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
 float2 dynamicLightmapUV : INTERP1;
#endif
#if !defined(LIGHTMAP_ON)
 float3 sh : INTERP2;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
 float4 probeOcclusion : INTERP3;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
 float4 shadowCoord : INTERP4;
#endif
 float4 tangentWS : INTERP5;
 float4 texCoord0 : INTERP6;
 float4 fogFactorAndVertexLight : INTERP7;
 float3 positionWS : INTERP8;
 float3 normalWS : INTERP9;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
#if defined(LIGHTMAP_ON)
output.staticLightmapUV = input.staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
output.dynamicLightmapUV = input.dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
output.sh = input.sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
output.probeOcclusion = input.probeOcclusion;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
output.shadowCoord = input.shadowCoord;
#endif
output.tangentWS.xyzw = input.tangentWS;
output.texCoord0.xyzw = input.texCoord0;
output.fogFactorAndVertexLight.xyzw = input.fogFactorAndVertexLight;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
#if defined(LIGHTMAP_ON)
output.staticLightmapUV = input.staticLightmapUV;
#endif
#if defined(DYNAMICLIGHTMAP_ON)
output.dynamicLightmapUV = input.dynamicLightmapUV;
#endif
#if !defined(LIGHTMAP_ON)
output.sh = input.sh;
#endif
#if defined(USE_APV_PROBE_OCCLUSION)
output.probeOcclusion = input.probeOcclusion;
#endif
#if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
output.shadowCoord = input.shadowCoord;
#endif
output.tangentWS = input.tangentWS.xyzw;
output.texCoord0 = input.texCoord0.xyzw;
output.fogFactorAndVertexLight = input.fogFactorAndVertexLight.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float4_float4(float4 A, float4 B, out float4 Out)
{
Out = A * B;
}

// unity-custom-func-begin
void LerpWhiteTo_float(float3 b, float t, out float3 _out){
half oneMinusT = 1 - t;
_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;
}
// unity-custom-func-end

void Unity_Multiply_float3_float3(float3 A, float3 B, out float3 Out)
{
Out = A * B;
}

void Unity_NormalStrength_float(float3 In, float Strength, out float3 Out)
{
    Out = float3(In.rg * Strength, lerp(1, In.b, saturate(Strength)));
}

void Unity_NormalBlend_float(float3 A, float3 B, out float3 Out)
{
    Out = SafeNormalize(float3(A.rg + B.rg, A.b * B.b));
}

void Unity_Multiply_float_float(float A, float B, out float Out)
{
Out = A * B;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float3 BaseColor;
float3 NormalTS;
float3 Emission;
float Metallic;
float Smoothness;
float Occlusion;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
float4 _Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4 = _Color;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float4 _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4;
Unity_Multiply_float4_float4(_Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4, _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4);
UnityTexture2D _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailAlbedoMap, sampler_DetailAlbedoMap, _DetailAlbedoMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2);
float4 _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.tex, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.samplerstate, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2) );
if (_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_R_4_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.r;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_G_5_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.g;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_B_6_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.b;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_A_7_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.a;
UnityTexture2D _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailMask, sampler_DetailMask, _DetailMask_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2);
float4 _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.tex, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.samplerstate, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2) );
if (_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_R_4_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.r;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_G_5_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.g;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_B_6_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.b;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.a;
float3 _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3;
LerpWhiteTo_float((_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.xyz), _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float, _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3);
float3 _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
Unity_Multiply_float3_float3((_Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4.xyz), _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3, _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3);
UnityTexture2D _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_BumpMap, sampler_BumpMap, _BumpMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2);
float4 _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.tex, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.samplerstate, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2) );
if (_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4);
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_R_4_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.r;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_G_5_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.g;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_B_6_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.b;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_A_7_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.a;
UnityTexture2D _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailNormalMap, sampler_DetailNormalMap, _DetailNormalMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2);
float4 _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.tex, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.samplerstate, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2) );
if (_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4);
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_R_4_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.r;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_G_5_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.g;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_B_6_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.b;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_A_7_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.a;
float _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float = _DetailNormalMapScale;
float3 _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3;
Unity_NormalStrength_float((_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.xyz), _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float, _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3);
float3 _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
Unity_NormalBlend_float((_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.xyz), _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3, _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3);
UnityTexture2D _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MetallicGlossMap, sampler_MetallicGlossMap, _MetallicGlossMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2);
float4 _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.tex, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.samplerstate, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2) );
if (_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_R_4_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.r;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_G_5_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.g;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_B_6_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.b;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.a;
float _Property_5a43ed32f9844383a3fc2e9c22de45a6_Out_0_Float = _Metallic;
float _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float;
Unity_Multiply_float_float(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_R_4_Float, _Property_5a43ed32f9844383a3fc2e9c22de45a6_Out_0_Float, _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float);
float _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float = _Glossiness;
float _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
Unity_Multiply_float_float(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float, _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float, _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float);
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.BaseColor = _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
surface.NormalTS = _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
surface.Emission = float3(0, 0, 0);
surface.Metallic = _Multiply_daa0a62def004e22ab4ea8dc200966c9_Out_2_Float;
surface.Smoothness = _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
surface.Occlusion = float(1);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.BaseColor, surface.Emission, surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale
    output.TangentSpaceNormal = float3(0.0f, 0.0f, 1.0f);


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/PBRGBufferPass.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutputFormat.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "ShadowCaster"
    Tags
    {
        "LightMode" = "ShadowCaster"
    }

// Render State
Cull Off
ZTest LEqual
ZWrite On
ColorMask 0

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
#pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_SHADOWCASTER
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShadowCasterPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "MotionVectors"
    Tags
    {
        "LightMode" = "MotionVectors"
    }

// Render State
Cull Off
ZTest LEqual
ZWrite On
ColorMask RG

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 3.5
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
// PassKeywords: <None>
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TEXCOORD0
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_MOTION_VECTORS
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/MotionVectorPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "DepthOnly"
    Tags
    {
        "LightMode" = "DepthOnly"
    }

// Render State
Cull Off
ZTest LEqual
ZWrite On
ColorMask R

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
// PassKeywords: <None>
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_DEPTHONLY
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/DepthOnlyPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "DepthNormals"
    Tags
    {
        "LightMode" = "DepthNormals"
    }

// Render State
Cull Off
ZTest LEqual
ZWrite On

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
#pragma multi_compile _ _WRITE_SMOOTHNESS
#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define ATTRIBUTES_NEED_TEXCOORD1
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TANGENT_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_DEPTHNORMALS
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
 float4 uv1 : TEXCOORD1;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 tangentWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 TangentSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 tangentWS : INTERP0;
 float4 texCoord0 : INTERP1;
 float3 positionWS : INTERP2;
 float3 normalWS : INTERP3;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.tangentWS.xyzw = input.tangentWS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.tangentWS = input.tangentWS.xyzw;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float_float(float A, float B, out float Out)
{
Out = A * B;
}

void Unity_NormalStrength_float(float3 In, float Strength, out float3 Out)
{
    Out = float3(In.rg * Strength, lerp(1, In.b, saturate(Strength)));
}

void Unity_NormalBlend_float(float3 A, float3 B, out float3 Out)
{
    Out = SafeNormalize(float3(A.rg + B.rg, A.b * B.b));
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float Smoothness;
float3 NormalTS;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
UnityTexture2D _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MetallicGlossMap, sampler_MetallicGlossMap, _MetallicGlossMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_139a6620cc4d432387db56ea48a30754_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2);
float4 _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.tex, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.samplerstate, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_da978c144900420697b563b2da61024c_Out_3_Vector2) );
if (_Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4, _Property_e6e5d425f963466dbb073b5ebed88524_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_R_4_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.r;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_G_5_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.g;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_B_6_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.b;
float _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float = _SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_RGBA_0_Vector4.a;
float _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float = _Glossiness;
float _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
Unity_Multiply_float_float(_SampleTexture2D_08cb6b5fdd544d51b8980045ee2c3353_A_7_Float, _Property_4a309e00f2a0447e823f4ede6802e827_Out_0_Float, _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float);
UnityTexture2D _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_BumpMap, sampler_BumpMap, _BumpMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_7a4366114c4e4bcf85ca41714779cfe6_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2);
float4 _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.tex, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.samplerstate, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_3fbbd059d68a40698d8e3f0af48be787_Out_3_Vector2) );
if (_Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4, _Property_9120b0d7949f4988abd0796affa542a4_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4);
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_R_4_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.r;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_G_5_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.g;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_B_6_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.b;
float _SampleTexture2D_14a69f54c73442c59702d5eea9016460_A_7_Float = _SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.a;
UnityTexture2D _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailNormalMap, sampler_DetailNormalMap, _DetailNormalMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_a0f365b5b1ae40778312f7fb0f469fff_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2);
float4 _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.tex, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.samplerstate, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_18713259b8734932823bf35d518f24b8_Out_3_Vector2) );
if (_Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4, _Property_bd38e220fcf54391a1b907a1fbfdd6ed_Out_0_Texture2D.hdrDecode);
_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.rgb = UnpackNormal(_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4);
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_R_4_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.r;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_G_5_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.g;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_B_6_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.b;
float _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_A_7_Float = _SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.a;
float _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float = _DetailNormalMapScale;
float3 _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3;
Unity_NormalStrength_float((_SampleTexture2D_f3a387f9970c48d1beea89f9eae1564e_RGBA_0_Vector4.xyz), _Property_1c5f4766ff9242908aecb9a7e58b05f3_Out_0_Float, _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3);
float3 _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
Unity_NormalBlend_float((_SampleTexture2D_14a69f54c73442c59702d5eea9016460_RGBA_0_Vector4.xyz), _NormalStrength_a393d5a6fbc948b9b9ba7d4decd5f2e9_Out_2_Vector3, _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3);
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.Smoothness = _Multiply_1fb7857d38544464a128cbe8ade86a54_Out_2_Float;
surface.NormalTS = _NormalBlend_b19589c525c040a4b691de6ea369905f_Out_2_Vector3;
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale
    output.TangentSpaceNormal = float3(0.0f, 0.0f, 1.0f);


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/DepthNormalsOnlyPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "Meta"
    Tags
    {
        "LightMode" = "Meta"
    }

// Render State
Cull Off

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma vertex vert
#pragma fragment frag

// Keywords
#pragma shader_feature _ EDITOR_VISUALIZATION
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define ATTRIBUTES_NEED_TEXCOORD1
#define ATTRIBUTES_NEED_TEXCOORD2
#define ATTRIBUTES_NEED_INSTANCEID
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define VARYINGS_NEED_TEXCOORD1
#define VARYINGS_NEED_TEXCOORD2
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_META
#define _FOG_FRAGMENT 1
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
 float4 uv1 : TEXCOORD1;
 float4 uv2 : TEXCOORD2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
 float4 texCoord1;
 float4 texCoord2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float4 texCoord1 : INTERP1;
 float4 texCoord2 : INTERP2;
 float3 positionWS : INTERP3;
 float3 normalWS : INTERP4;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.texCoord1.xyzw = input.texCoord1;
output.texCoord2.xyzw = input.texCoord2;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.texCoord1 = input.texCoord1.xyzw;
output.texCoord2 = input.texCoord2.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float4_float4(float4 A, float4 B, out float4 Out)
{
Out = A * B;
}

// unity-custom-func-begin
void LerpWhiteTo_float(float3 b, float t, out float3 _out){
half oneMinusT = 1 - t;
_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;
}
// unity-custom-func-end

void Unity_Multiply_float3_float3(float3 A, float3 B, out float3 Out)
{
Out = A * B;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float3 BaseColor;
float3 Emission;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
float4 _Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4 = _Color;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float4 _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4;
Unity_Multiply_float4_float4(_Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4, _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4);
UnityTexture2D _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailAlbedoMap, sampler_DetailAlbedoMap, _DetailAlbedoMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2);
float4 _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.tex, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.samplerstate, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2) );
if (_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_R_4_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.r;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_G_5_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.g;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_B_6_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.b;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_A_7_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.a;
UnityTexture2D _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailMask, sampler_DetailMask, _DetailMask_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2);
float4 _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.tex, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.samplerstate, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2) );
if (_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_R_4_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.r;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_G_5_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.g;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_B_6_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.b;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.a;
float3 _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3;
LerpWhiteTo_float((_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.xyz), _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float, _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3);
float3 _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
Unity_Multiply_float3_float3((_Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4.xyz), _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3, _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3);
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.BaseColor = _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
surface.Emission = float3(0, 0, 0);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.BaseColor, surface.Emission, surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/LightingMetaPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "SceneSelectionPass"
    Tags
    {
        "LightMode" = "SceneSelectionPass"
    }

// Render State
Cull Off

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
// PassKeywords: <None>
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_DEPTHONLY
#define SCENESELECTIONPASS 1
#define ALPHA_CLIP_THRESHOLD 1
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/SelectionPickingPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "ScenePickingPass"
    Tags
    {
        "LightMode" = "Picking"
    }

// Render State
Cull Off

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma multi_compile_instancing
#pragma vertex vert
#pragma fragment frag

// Keywords
// PassKeywords: <None>
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_DEPTHONLY
#define SCENEPICKINGPASS 1
#define ALPHA_CLIP_THRESHOLD 1
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float4_float4(float4 A, float4 B, out float4 Out)
{
Out = A * B;
}

// unity-custom-func-begin
void LerpWhiteTo_float(float3 b, float t, out float3 _out){
half oneMinusT = 1 - t;
_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;
}
// unity-custom-func-end

void Unity_Multiply_float3_float3(float3 A, float3 B, out float3 Out)
{
Out = A * B;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float3 BaseColor;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
float4 _Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4 = _Color;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float4 _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4;
Unity_Multiply_float4_float4(_Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4, _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4);
UnityTexture2D _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailAlbedoMap, sampler_DetailAlbedoMap, _DetailAlbedoMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2);
float4 _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.tex, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.samplerstate, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2) );
if (_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_R_4_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.r;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_G_5_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.g;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_B_6_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.b;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_A_7_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.a;
UnityTexture2D _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailMask, sampler_DetailMask, _DetailMask_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2);
float4 _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.tex, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.samplerstate, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2) );
if (_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_R_4_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.r;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_G_5_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.g;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_B_6_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.b;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.a;
float3 _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3;
LerpWhiteTo_float((_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.xyz), _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float, _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3);
float3 _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
Unity_Multiply_float3_float3((_Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4.xyz), _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3, _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3);
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.BaseColor = _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.BaseColor, surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/SelectionPickingPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
Pass
{
    Name "Universal 2D"
    Tags
    {
        "LightMode" = "Universal2D"
    }

// Render State
Cull Off
Blend One Zero
ZTest LEqual
ZWrite On

// Debug
// <None>

// --------------------------------------------------
// Pass

HLSLPROGRAM

// Pragmas
#pragma target 2.0
#pragma vertex vert
#pragma fragment frag

// Keywords
// PassKeywords: <None>
// GraphKeywords: <None>

// Defines

#define _NORMALMAP 1
#define _NORMAL_DROPOFF_TS 1
#define ATTRIBUTES_NEED_NORMAL
#define ATTRIBUTES_NEED_TANGENT
#define ATTRIBUTES_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX_NORMAL_OUTPUT
#define FEATURES_GRAPH_VERTEX_TANGENT_OUTPUT
#define VARYINGS_NEED_POSITION_WS
#define VARYINGS_NEED_NORMAL_WS
#define VARYINGS_NEED_TEXCOORD0
#define FEATURES_GRAPH_VERTEX
/* WARNING: $splice Could not find named fragment 'PassInstancing' */
#define SHADERPASS SHADERPASS_2D
#define _ALPHATEST_ON 1


// custom interpolator pre-include
/* WARNING: $splice Could not find named fragment 'sgci_CustomInterpolatorPreInclude' */

// Includes
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

// --------------------------------------------------
// Structs and Packing

// custom interpolators pre packing
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPrePacking' */

struct Attributes
{
 float3 positionOS : POSITION;
 float3 normalOS : NORMAL;
 float4 tangentOS : TANGENT;
 float4 uv0 : TEXCOORD0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(ATTRIBUTES_NEED_INSTANCEID)
 uint instanceID : INSTANCEID_SEMANTIC;
#endif
};
struct Varyings
{
 float4 positionCS : SV_POSITION;
 float3 positionWS;
 float3 normalWS;
 float4 texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};
struct SurfaceDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 WorldSpaceNormal;
 float3 ObjectSpacePosition;
 float3 WorldSpacePosition;
 float3 AbsoluteWorldSpacePosition;
 float4 uv0;
};
struct VertexDescriptionInputs
{
 float3 ObjectSpaceNormal;
 float3 ObjectSpaceTangent;
 float3 ObjectSpacePosition;
};
struct PackedVaryings
{
 float4 positionCS : SV_POSITION;
 float4 texCoord0 : INTERP0;
 float3 positionWS : INTERP1;
 float3 normalWS : INTERP2;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
 uint instanceID : CUSTOM_INSTANCE_ID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
 uint stereoTargetEyeIndexAsBlendIdx0 : BLENDINDICES0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
 uint stereoTargetEyeIndexAsRTArrayIdx : SV_RenderTargetArrayIndex;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
 FRONT_FACE_TYPE cullFace : FRONT_FACE_SEMANTIC;
#endif
};

PackedVaryings PackVaryings (Varyings input)
{
PackedVaryings output;
ZERO_INITIALIZE(PackedVaryings, output);
output.positionCS = input.positionCS;
output.texCoord0.xyzw = input.texCoord0;
output.positionWS.xyz = input.positionWS;
output.normalWS.xyz = input.normalWS;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}

Varyings UnpackVaryings (PackedVaryings input)
{
Varyings output;
output.positionCS = input.positionCS;
output.texCoord0 = input.texCoord0.xyzw;
output.positionWS = input.positionWS.xyz;
output.normalWS = input.normalWS.xyz;
#if UNITY_ANY_INSTANCING_ENABLED || defined(VARYINGS_NEED_INSTANCEID)
output.instanceID = input.instanceID;
#endif
#if (defined(UNITY_STEREO_MULTIVIEW_ENABLED)) || (defined(UNITY_STEREO_INSTANCING_ENABLED) && (defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE)))
output.stereoTargetEyeIndexAsBlendIdx0 = input.stereoTargetEyeIndexAsBlendIdx0;
#endif
#if (defined(UNITY_STEREO_INSTANCING_ENABLED))
output.stereoTargetEyeIndexAsRTArrayIdx = input.stereoTargetEyeIndexAsRTArrayIdx;
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
output.cullFace = input.cullFace;
#endif
return output;
}


// --------------------------------------------------
// Graph

// Graph Properties


//Advanced Dissolve Keywords Start///////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////
#pragma shader_feature_local   _AD_STATE_ENABLED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_BASE_ALPHA				  _AD_CUTOUT_STANDARD_SOURCE_CUSTOM_MAP                     _AD_CUTOUT_STANDARD_SOURCE_TWO_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_THREE_CUSTOM_MAPS _AD_CUTOUT_STANDARD_SOURCE_USER_DEFINED
#pragma shader_feature_local _ _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_TRIPLANAR _AD_CUTOUT_STANDARD_SOURCE_MAPS_MAPPING_TYPE_SCREEN_SPACE
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_TYPE_XYZ						  _AD_CUTOUT_GEOMETRIC_TYPE_PLANE                           _AD_CUTOUT_GEOMETRIC_TYPE_SPHERE           _AD_CUTOUT_GEOMETRIC_TYPE_CUBE               _AD_CUTOUT_GEOMETRIC_TYPE_CAPSULE       _AD_CUTOUT_GEOMETRIC_TYPE_CONE_SMOOTH
#pragma shader_feature_local _ _AD_CUTOUT_GEOMETRIC_COUNT_TWO					      _AD_CUTOUT_GEOMETRIC_COUNT_THREE                          _AD_CUTOUT_GEOMETRIC_COUNT_FOUR
#pragma shader_feature_local _ _AD_EDGE_BASE_SOURCE_CUTOUT_STANDARD                   _AD_EDGE_BASE_SOURCE_CUTOUT_GEOMETRIC                     _AD_EDGE_BASE_SOURCE_ALL
#pragma shader_feature_local _ _AD_EDGE_ADDITIONAL_COLOR_BASE_COLOR                   _AD_EDGE_ADDITIONAL_COLOR_CUSTOM_MAP                      _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_MAP     _AD_EDGE_ADDITIONAL_COLOR_GRADIENT_COLOR     _AD_EDGE_ADDITIONAL_COLOR_USER_DEFINED
#pragma shader_feature_local _ _AD_GLOBAL_CONTROL_ID_ONE                              _AD_GLOBAL_CONTROL_ID_TWO                                 _AD_GLOBAL_CONTROL_ID_THREE                _AD_GLOBAL_CONTROL_ID_FOUR
//Advanced Dissolve Keywords End/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


#define ADVANCED_DISSOLVE_SHADER_GRAPH
#define ADVANCED_DISSOLVE_UNIVERSAL_RENDER_PIPELINE
#include "../cginc/Defines.cginc"
/////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////////


CBUFFER_START(UnityPerMaterial)
float4 _Color;
float _Cutout;
float4 _MainTex_TexelSize;
float2 _AlbedoTiling;
float _Metallic;
float4 _MetallicGlossMap_TexelSize;
float _Glossiness;
float4 _BumpMap_TexelSize;
float4 _DetailMask_TexelSize;
float2 _DetailTiling;
float4 _DetailAlbedoMap_TexelSize;
float _DetailNormalMapScale;
float4 _DetailNormalMap_TexelSize;
UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END


// Object and Global properties
SAMPLER(SamplerState_Linear_Repeat);
TEXTURE2D(_MainTex);
SAMPLER(sampler_MainTex);
TEXTURE2D(_MetallicGlossMap);
SAMPLER(sampler_MetallicGlossMap);
TEXTURE2D(_BumpMap);
SAMPLER(sampler_BumpMap);
TEXTURE2D(_DetailMask);
SAMPLER(sampler_DetailMask);
TEXTURE2D(_DetailAlbedoMap);
SAMPLER(sampler_DetailAlbedoMap);
TEXTURE2D(_DetailNormalMap);
SAMPLER(sampler_DetailNormalMap);

// Graph Includes
// GraphIncludes: <None>

// -- Property used by ScenePickingPass
#ifdef SCENEPICKINGPASS
float4 _SelectionID;
#endif

// -- Properties used by SceneSelectionPass
#ifdef SCENESELECTIONPASS
int _ObjectId;
int _PassValue;
#endif

// Graph Functions

void Unity_TilingAndOffset_float(float2 UV, float2 Tiling, float2 Offset, out float2 Out)
{
    Out = UV * Tiling + Offset;
}

void Unity_Multiply_float4_float4(float4 A, float4 B, out float4 Out)
{
Out = A * B;
}

// unity-custom-func-begin
void LerpWhiteTo_float(float3 b, float t, out float3 _out){
half oneMinusT = 1 - t;
_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;
}
// unity-custom-func-end

void Unity_Multiply_float3_float3(float3 A, float3 B, out float3 Out)
{
Out = A * B;
}

void AdvancedDissolveRenderer_float(float2 UV, float3 PositionOS, float3 PositionWS, float3 PositionWS_Absolut, float3 NormalOS, float3 NormalWS, float Custom_Cutout, float4 Custom_Color, out float Out)
{
Out = 0;
}

void Unity_Add_float(float A, float B, out float Out)
{
    Out = A + B;
}

// Custom interpolators pre vertex
/* WARNING: $splice Could not find named fragment 'CustomInterpolatorPreVertex' */

// Graph Vertex
struct VertexDescription
{
float3 Position;
float3 Normal;
float3 Tangent;
};

VertexDescription VertexDescriptionFunction(VertexDescriptionInputs IN)
{
VertexDescription description = (VertexDescription)0;
description.Position = IN.ObjectSpacePosition;
description.Normal = IN.ObjectSpaceNormal;
description.Tangent = IN.ObjectSpaceTangent;
return description;
}

// Custom interpolators, pre surface
#ifdef FEATURES_GRAPH_VERTEX
Varyings CustomInterpolatorPassThroughFunc(inout Varyings output, VertexDescription input)
{
return output;
}
#define CUSTOMINTERPOLATOR_VARYPASSTHROUGH_FUNC
#endif

// Graph Pixel
struct SurfaceDescription
{
float3 BaseColor;
float Alpha;
float AlphaClipThreshold;
};



//Advanced Dissolve
#include "../cginc/Core.cginc"


SurfaceDescription SurfaceDescriptionFunction(SurfaceDescriptionInputs IN)
{
SurfaceDescription surface = (SurfaceDescription)0;
float4 _Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4 = _Color;
UnityTexture2D _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_MainTex, sampler_MainTex, _MainTex_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_99f0e7fdf1fa442f99fc1499a93dee62_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2);
float4 _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.tex, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.samplerstate, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_1c385608a51d48e79fe602b6be109c09_Out_3_Vector2) );
if (_Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Property_cd87f479e89d4e5eb0759a5e69e06d73_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_672f3876748c4100994d418733456305_R_4_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.r;
float _SampleTexture2D_672f3876748c4100994d418733456305_G_5_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.g;
float _SampleTexture2D_672f3876748c4100994d418733456305_B_6_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.b;
float _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float = _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4.a;
float4 _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4;
Unity_Multiply_float4_float4(_Property_4e1128bf0e0e47ddbc76f01375e98cdd_Out_0_Vector4, _SampleTexture2D_672f3876748c4100994d418733456305_RGBA_0_Vector4, _Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4);
UnityTexture2D _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailAlbedoMap, sampler_DetailAlbedoMap, _DetailAlbedoMap_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2 = _DetailTiling;
float2 _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_0733227372e0459db0761a6b7c5789c5_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2);
float4 _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.tex, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.samplerstate, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_a20573f5cd484f1393e6dafe58cf2771_Out_3_Vector2) );
if (_Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4, _Property_8989c0284a1046d69bd798a916ddef61_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_R_4_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.r;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_G_5_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.g;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_B_6_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.b;
float _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_A_7_Float = _SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.a;
UnityTexture2D _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D = UnityBuildTexture2DStructInternal(_DetailMask, sampler_DetailMask, _DetailMask_TexelSize, float4(1, 1, 0, 0), float4(0, 0, 0, 0));
float2 _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2 = _AlbedoTiling;
float2 _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2;
Unity_TilingAndOffset_float(IN.uv0.xy, _Property_e60862a15bee495aa98a2c32e7082a19_Out_0_Vector2, float2 (0, 0), _TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2);
float4 _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = SAMPLE_TEXTURE2D(_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.tex, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.samplerstate, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.GetTransformedUV(_TilingAndOffset_e57b27aa684e420aa89271f42530f433_Out_3_Vector2) );
if (_Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode.x > 0)
_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4 = DecodeHDRSample(_SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4, _Property_7caac4574f344834b84b0bee767e2ee4_Out_0_Texture2D.hdrDecode);
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_R_4_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.r;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_G_5_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.g;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_B_6_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.b;
float _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float = _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_RGBA_0_Vector4.a;
float3 _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3;
LerpWhiteTo_float((_SampleTexture2D_864f40cb0cb74eff85fccb1a0066eb93_RGBA_0_Vector4.xyz), _SampleTexture2D_54fc1536ce0d487b94143e3a0ee447a8_A_7_Float, _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3);
float3 _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
Unity_Multiply_float3_float3((_Multiply_934ec43e5128405aafaccb1b6b7d3c0f_Out_2_Vector4.xyz), _LerpWhiteToCustomFunction_c04c9e26af0646fbbdf7a407d55aaa2c_out_2_Vector3, _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3);
float _Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float = _Cutout;
float _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float;
AdvancedDissolveRenderer_float(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float);
float _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;
Unity_Add_float(_Property_926ddd6aacc8433a9d75b38c6f2fc21e_Out_0_Float, _AdvancedDissolve_fdb2f1b9b406499ab23e90d5fce20345_Out_2_Float, _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float);
surface.BaseColor = _Multiply_eb45cfc72fa04bdc81210b4f561d9ab0_Out_2_Vector3;
surface.Alpha = _SampleTexture2D_672f3876748c4100994d418733456305_A_7_Float;
surface.AlphaClipThreshold = _Add_a76b0466580542a6b2afbb447ac438e9_Out_2_Float;


AdvancedDissolveShaderGraph(IN.uv0.xy, IN.ObjectSpacePosition, IN.WorldSpacePosition, IN.AbsoluteWorldSpacePosition, IN.ObjectSpaceNormal, IN.WorldSpaceNormal, float(0), float4 (0, 0, 0, 0), surface.BaseColor, surface.Alpha, surface.AlphaClipThreshold);


return surface;

}

// --------------------------------------------------
// Build Graph Inputs
#ifdef HAVE_VFX_MODIFICATION
#define VFX_SRP_ATTRIBUTES Attributes
#define VFX_SRP_VARYINGS Varyings
#define VFX_SRP_SURFACE_INPUTS SurfaceDescriptionInputs
#endif
VertexDescriptionInputs BuildVertexDescriptionInputs(Attributes input)
{
    VertexDescriptionInputs output;
    ZERO_INITIALIZE(VertexDescriptionInputs, output);

    output.ObjectSpaceNormal =                          input.normalOS;
    output.ObjectSpaceTangent =                         input.tangentOS.xyz;
    output.ObjectSpacePosition =                        input.positionOS;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif

    return output;
}
SurfaceDescriptionInputs BuildSurfaceDescriptionInputs(Varyings input)
{
    SurfaceDescriptionInputs output;
    ZERO_INITIALIZE(SurfaceDescriptionInputs, output);

#ifdef HAVE_VFX_MODIFICATION
#if VFX_USE_GRAPH_VALUES
    uint instanceActiveIndex = asuint(UNITY_ACCESS_INSTANCED_PROP(PerInstance, _InstanceActiveIndex));
    /* WARNING: $splice Could not find named fragment 'VFXLoadGraphValues' */
#endif
    /* WARNING: $splice Could not find named fragment 'VFXSetFragInputs' */

#endif

    

    // must use interpolated tangent, bitangent and normal before they are normalized in the pixel shader.
    float3 unnormalizedNormalWS = input.normalWS;
    const float renormFactor = 1.0 / length(unnormalizedNormalWS);


    output.WorldSpaceNormal = renormFactor * input.normalWS.xyz;      // we want a unit length Normal Vector node in shader graph
    output.ObjectSpaceNormal = normalize(mul(output.WorldSpaceNormal, (float3x3) UNITY_MATRIX_M));           // transposed multiplication by inverse matrix to handle normal scale


    output.WorldSpacePosition = input.positionWS;
    output.ObjectSpacePosition = TransformWorldToObject(input.positionWS);
    output.AbsoluteWorldSpacePosition = GetAbsolutePositionWS(input.positionWS);

    #if UNITY_UV_STARTS_AT_TOP
    #else
    #endif


    output.uv0 = input.texCoord0;
#if UNITY_ANY_INSTANCING_ENABLED
#else // TODO: XR support for procedural instancing because in this case UNITY_ANY_INSTANCING_ENABLED is not defined and instanceID is incorrect.
#endif
#if defined(SHADER_STAGE_FRAGMENT) && defined(VARYINGS_NEED_CULLFACE)
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN output.FaceSign =                    IS_FRONT_VFACE(input.cullFace, true, false);
#else
#define BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN
#endif
#undef BUILD_SURFACE_DESCRIPTION_INPUTS_OUTPUT_FACESIGN

        return output;
}

// --------------------------------------------------
// Main

#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/Varyings.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/PBR2DPass.hlsl"

// --------------------------------------------------
// Visual Effect Vertex Invocations
#ifdef HAVE_VFX_MODIFICATION
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/VisualEffectVertex.hlsl"
#endif

ENDHLSL
}
}
CustomEditor "UnityEditor.ShaderGraph.GenericShaderGraphMaterialGUI"
//CustomEditorForRenderPipeline "UnityEditor.ShaderGraphLitGUI" "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset"
CustomEditorForRenderPipeline "AmazingAssets.AdvancedDissolve.Editor.ShaderGraph.ShaderGraphLitGUI" "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset"
FallBack "Hidden/Shader Graph/FallbackError"
}

/*ShaderGraphBody_Begin
{
    "m_SGVersion": 3,
    "m_Type": "UnityEditor.ShaderGraph.GraphData",
    "m_ObjectId": "fcc50ae14245408997f94aab8f55145e",
    "m_Properties": [
        {
            "m_Id": "5908dc1523a14923b0960175a88ff2d2"
        },
        {
            "m_Id": "c4095a94f856442ba10db86cd44995fb"
        },
        {
            "m_Id": "1f655d14fd484f38b017f687e8ca2dae"
        },
        {
            "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
        },
        {
            "m_Id": "01c3a42b7c6945848d87c85296339fd0"
        },
        {
            "m_Id": "c012d9c9e977462b982e9b4ce0674f41"
        },
        {
            "m_Id": "16c19538fdc247db8f4166bc25752efb"
        },
        {
            "m_Id": "717f7000258d4822990d5d485f384c8d"
        },
        {
            "m_Id": "96cbdc24f79044bc984f80e76270eb7b"
        },
        {
            "m_Id": "3cfc96f3feb048ca8db6c1f20a392850"
        },
        {
            "m_Id": "f4182a5f16c04f769d1df3525c8db22a"
        },
        {
            "m_Id": "a85479dd1dd0406d999da0a779f53351"
        },
        {
            "m_Id": "26946b5b868e4e5a8203a78ac66b5caa"
        }
    ],
    "m_Keywords": [],
    "m_Dropdowns": [],
    "m_CategoryData": [
        {
            "m_Id": "8f28ce8d2ac041f4ab27ede223593c01"
        }
    ],
    "m_Nodes": [
        {
            "m_Id": "3206640acf7e41979fcebdd445711cec"
        },
        {
            "m_Id": "74901fd25eed46a08baf0b26f82af374"
        },
        {
            "m_Id": "46f6ede5896045cdab1628c0cf608c0a"
        },
        {
            "m_Id": "279e153e2d32478c822a69748dd32614"
        },
        {
            "m_Id": "3eea148f6e27474a8b212a95b0563ac5"
        },
        {
            "m_Id": "d0d78ea4eb36476da69382930fd6e20a"
        },
        {
            "m_Id": "4b876f5718ff4e93920ae8ed7375ef24"
        },
        {
            "m_Id": "23b69a1cff324761be153fcca6ef2190"
        },
        {
            "m_Id": "dedc84cd452e4be9bd5de4f8ae270474"
        },
        {
            "m_Id": "4e1128bf0e0e47ddbc76f01375e98cdd"
        },
        {
            "m_Id": "cd87f479e89d4e5eb0759a5e69e06d73"
        },
        {
            "m_Id": "672f3876748c4100994d418733456305"
        },
        {
            "m_Id": "934ec43e5128405aafaccb1b6b7d3c0f"
        },
        {
            "m_Id": "8989c0284a1046d69bd798a916ddef61"
        },
        {
            "m_Id": "864f40cb0cb74eff85fccb1a0066eb93"
        },
        {
            "m_Id": "c04c9e26af0646fbbdf7a407d55aaa2c"
        },
        {
            "m_Id": "7caac4574f344834b84b0bee767e2ee4"
        },
        {
            "m_Id": "54fc1536ce0d487b94143e3a0ee447a8"
        },
        {
            "m_Id": "eb45cfc72fa04bdc81210b4f561d9ab0"
        },
        {
            "m_Id": "a393d5a6fbc948b9b9ba7d4decd5f2e9"
        },
        {
            "m_Id": "9120b0d7949f4988abd0796affa542a4"
        },
        {
            "m_Id": "14a69f54c73442c59702d5eea9016460"
        },
        {
            "m_Id": "bd38e220fcf54391a1b907a1fbfdd6ed"
        },
        {
            "m_Id": "f3a387f9970c48d1beea89f9eae1564e"
        },
        {
            "m_Id": "1c5f4766ff9242908aecb9a7e58b05f3"
        },
        {
            "m_Id": "8eae7a41da7444599953d2a87b2791fa"
        },
        {
            "m_Id": "b19589c525c040a4b691de6ea369905f"
        },
        {
            "m_Id": "1c385608a51d48e79fe602b6be109c09"
        },
        {
            "m_Id": "99f0e7fdf1fa442f99fc1499a93dee62"
        },
        {
            "m_Id": "e57b27aa684e420aa89271f42530f433"
        },
        {
            "m_Id": "e60862a15bee495aa98a2c32e7082a19"
        },
        {
            "m_Id": "3fbbd059d68a40698d8e3f0af48be787"
        },
        {
            "m_Id": "7a4366114c4e4bcf85ca41714779cfe6"
        },
        {
            "m_Id": "18713259b8734932823bf35d518f24b8"
        },
        {
            "m_Id": "a0f365b5b1ae40778312f7fb0f469fff"
        },
        {
            "m_Id": "a20573f5cd484f1393e6dafe58cf2771"
        },
        {
            "m_Id": "0733227372e0459db0761a6b7c5789c5"
        },
        {
            "m_Id": "8bc6fd2ff8ee42c8bed72e021c9d2c3a"
        },
        {
            "m_Id": "18ef383dca134427b820b9c8694f11c5"
        },
        {
            "m_Id": "926ddd6aacc8433a9d75b38c6f2fc21e"
        },
        {
            "m_Id": "a76b0466580542a6b2afbb447ac438e9"
        },
        {
            "m_Id": "139a6620cc4d432387db56ea48a30754"
        },
        {
            "m_Id": "daa0a62def004e22ab4ea8dc200966c9"
        },
        {
            "m_Id": "1fb7857d38544464a128cbe8ade86a54"
        },
        {
            "m_Id": "08cb6b5fdd544d51b8980045ee2c3353"
        },
        {
            "m_Id": "da978c144900420697b563b2da61024c"
        },
        {
            "m_Id": "5a43ed32f9844383a3fc2e9c22de45a6"
        },
        {
            "m_Id": "4a309e00f2a0447e823f4ede6802e827"
        },
        {
            "m_Id": "e6e5d425f963466dbb073b5ebed88524"
        },
        {
            "m_Id": "fdb2f1b9b406499ab23e90d5fce20345"
        }
    ],
    "m_GroupDatas": [
        {
            "m_Id": "280c3ccd602a41dd9ed3fed5f10bffe5"
        }
    ],
    "m_StickyNoteDatas": [],
    "m_Edges": [
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "0733227372e0459db0761a6b7c5789c5"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "a20573f5cd484f1393e6dafe58cf2771"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "08cb6b5fdd544d51b8980045ee2c3353"
                },
                "m_SlotId": 4
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "daa0a62def004e22ab4ea8dc200966c9"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "08cb6b5fdd544d51b8980045ee2c3353"
                },
                "m_SlotId": 7
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "1fb7857d38544464a128cbe8ade86a54"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "139a6620cc4d432387db56ea48a30754"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "da978c144900420697b563b2da61024c"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "14a69f54c73442c59702d5eea9016460"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "8eae7a41da7444599953d2a87b2791fa"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "14a69f54c73442c59702d5eea9016460"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "b19589c525c040a4b691de6ea369905f"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "18713259b8734932823bf35d518f24b8"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "f3a387f9970c48d1beea89f9eae1564e"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "1c385608a51d48e79fe602b6be109c09"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "672f3876748c4100994d418733456305"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "1c5f4766ff9242908aecb9a7e58b05f3"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "a393d5a6fbc948b9b9ba7d4decd5f2e9"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "1fb7857d38544464a128cbe8ade86a54"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "4b876f5718ff4e93920ae8ed7375ef24"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "3fbbd059d68a40698d8e3f0af48be787"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "14a69f54c73442c59702d5eea9016460"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "4a309e00f2a0447e823f4ede6802e827"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "1fb7857d38544464a128cbe8ade86a54"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "4e1128bf0e0e47ddbc76f01375e98cdd"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "934ec43e5128405aafaccb1b6b7d3c0f"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "54fc1536ce0d487b94143e3a0ee447a8"
                },
                "m_SlotId": 7
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "8eae7a41da7444599953d2a87b2791fa"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "54fc1536ce0d487b94143e3a0ee447a8"
                },
                "m_SlotId": 7
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "c04c9e26af0646fbbdf7a407d55aaa2c"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "5a43ed32f9844383a3fc2e9c22de45a6"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "daa0a62def004e22ab4ea8dc200966c9"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "672f3876748c4100994d418733456305"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "934ec43e5128405aafaccb1b6b7d3c0f"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "672f3876748c4100994d418733456305"
                },
                "m_SlotId": 7
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "8bc6fd2ff8ee42c8bed72e021c9d2c3a"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "7a4366114c4e4bcf85ca41714779cfe6"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "3fbbd059d68a40698d8e3f0af48be787"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "7caac4574f344834b84b0bee767e2ee4"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "54fc1536ce0d487b94143e3a0ee447a8"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "864f40cb0cb74eff85fccb1a0066eb93"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "c04c9e26af0646fbbdf7a407d55aaa2c"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "8989c0284a1046d69bd798a916ddef61"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "864f40cb0cb74eff85fccb1a0066eb93"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "9120b0d7949f4988abd0796affa542a4"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "14a69f54c73442c59702d5eea9016460"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "926ddd6aacc8433a9d75b38c6f2fc21e"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "a76b0466580542a6b2afbb447ac438e9"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "934ec43e5128405aafaccb1b6b7d3c0f"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "eb45cfc72fa04bdc81210b4f561d9ab0"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "99f0e7fdf1fa442f99fc1499a93dee62"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "1c385608a51d48e79fe602b6be109c09"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "a0f365b5b1ae40778312f7fb0f469fff"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "18713259b8734932823bf35d518f24b8"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "a20573f5cd484f1393e6dafe58cf2771"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "864f40cb0cb74eff85fccb1a0066eb93"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "a393d5a6fbc948b9b9ba7d4decd5f2e9"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "b19589c525c040a4b691de6ea369905f"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "a76b0466580542a6b2afbb447ac438e9"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "18ef383dca134427b820b9c8694f11c5"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "b19589c525c040a4b691de6ea369905f"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "3eea148f6e27474a8b212a95b0563ac5"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "b19589c525c040a4b691de6ea369905f"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "8eae7a41da7444599953d2a87b2791fa"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "bd38e220fcf54391a1b907a1fbfdd6ed"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "f3a387f9970c48d1beea89f9eae1564e"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "c04c9e26af0646fbbdf7a407d55aaa2c"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "eb45cfc72fa04bdc81210b4f561d9ab0"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "cd87f479e89d4e5eb0759a5e69e06d73"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "672f3876748c4100994d418733456305"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "da978c144900420697b563b2da61024c"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "08cb6b5fdd544d51b8980045ee2c3353"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "daa0a62def004e22ab4ea8dc200966c9"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "d0d78ea4eb36476da69382930fd6e20a"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "e57b27aa684e420aa89271f42530f433"
                },
                "m_SlotId": 3
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "54fc1536ce0d487b94143e3a0ee447a8"
                },
                "m_SlotId": 2
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "e60862a15bee495aa98a2c32e7082a19"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "e57b27aa684e420aa89271f42530f433"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "e6e5d425f963466dbb073b5ebed88524"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "08cb6b5fdd544d51b8980045ee2c3353"
                },
                "m_SlotId": 1
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "eb45cfc72fa04bdc81210b4f561d9ab0"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "279e153e2d32478c822a69748dd32614"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "f3a387f9970c48d1beea89f9eae1564e"
                },
                "m_SlotId": 0
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "a393d5a6fbc948b9b9ba7d4decd5f2e9"
                },
                "m_SlotId": 0
            }
        },
        {
            "m_OutputSlot": {
                "m_Node": {
                    "m_Id": "fdb2f1b9b406499ab23e90d5fce20345"
                },
                "m_SlotId": 2
            },
            "m_InputSlot": {
                "m_Node": {
                    "m_Id": "a76b0466580542a6b2afbb447ac438e9"
                },
                "m_SlotId": 1
            }
        }
    ],
    "m_VertexContext": {
        "m_Position": {
            "x": 366.5455017089844,
            "y": -384.87274169921875
        },
        "m_Blocks": [
            {
                "m_Id": "3206640acf7e41979fcebdd445711cec"
            },
            {
                "m_Id": "74901fd25eed46a08baf0b26f82af374"
            },
            {
                "m_Id": "46f6ede5896045cdab1628c0cf608c0a"
            }
        ]
    },
    "m_FragmentContext": {
        "m_Position": {
            "x": 366.5455017089844,
            "y": -117.81822204589844
        },
        "m_Blocks": [
            {
                "m_Id": "8bc6fd2ff8ee42c8bed72e021c9d2c3a"
            },
            {
                "m_Id": "279e153e2d32478c822a69748dd32614"
            },
            {
                "m_Id": "3eea148f6e27474a8b212a95b0563ac5"
            },
            {
                "m_Id": "d0d78ea4eb36476da69382930fd6e20a"
            },
            {
                "m_Id": "4b876f5718ff4e93920ae8ed7375ef24"
            },
            {
                "m_Id": "23b69a1cff324761be153fcca6ef2190"
            },
            {
                "m_Id": "dedc84cd452e4be9bd5de4f8ae270474"
            },
            {
                "m_Id": "18ef383dca134427b820b9c8694f11c5"
            }
        ]
    },
    "m_PreviewData": {
        "serializedMesh": {
            "m_SerializedMesh": "{\"mesh\":{\"instanceID\":0}}",
            "m_Guid": ""
        },
        "preventRotation": false
    },
    "m_Path": "Shader Graph\\Advanced Dissolve",
    "m_DeprecateSubgraph": false,
    "m_DeprecateSubgraphMessage": "",
    "m_GraphPrecision": 0,
    "m_CustomPragmas": [],
    "m_CustomDefines": [],
    "m_CustomIncludes": [],
    "m_PreviewMode": 2,
    "m_OutputNode": {
        "m_Id": ""
    },
    "m_SubDatas": [],
    "m_ActiveTargets": [
        {
            "m_Id": "b1e59b03e3a04c8aa4238b5fedf4e4e2"
        }
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "0129e8e9a81543c492219a6fbd0a3ec8",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "01bdc3fb928a4af0a870ab616b8899fb",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
    "m_ObjectId": "01c3a42b7c6945848d87c85296339fd0",
    "m_Guid": {
        "m_GuidSerialized": "abb692bb-eb7b-430c-9f8e-eeec033d4837"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Metallic",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_Metallic",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": 0.5,
    "m_FloatType": 1,
    "m_LiteralFloatMode": false,
    "m_RangeValues": {
        "x": 0.0,
        "y": 1.0
    },
    "m_SliderType": 0,
    "m_SliderPower": 3.0,
    "m_EnumType": 0,
    "m_CSharpEnumString": "",
    "m_EnumNames": [
        "Default"
    ],
    "m_EnumValues": [
        0
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "0334deca70164edea9537d5be26335b3",
    "m_Id": 1,
    "m_DisplayName": "Strength",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Strength",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 1.0,
    "m_DefaultValue": 1.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "034a7c4015434ba196e66c8ac51fa5f0",
    "m_Id": 0,
    "m_DisplayName": "Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "061831592a784d32a7a8637264338fcc",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "0733227372e0459db0761a6b7c5789c5",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2501.236328125,
            "y": 238.2545623779297,
            "width": 138.763671875,
            "height": 34.03635025024414
        }
    },
    "m_Slots": [
        {
            "m_Id": "9865b81419df4d08bba64239a202b892"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "3cfc96f3feb048ca8db6c1f20a392850"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "08cb6b5fdd544d51b8980045ee2c3353",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -738.3273315429688,
            "y": 38.40003204345703,
            "width": 185.01820373535156,
            "height": 250.4727325439453
        }
    },
    "m_Slots": [
        {
            "m_Id": "7581bfa2247248da841c0f6b11a40c96"
        },
        {
            "m_Id": "2d682e654d5548d78453cabb097c1543"
        },
        {
            "m_Id": "e0bc672584164fc0ba73dfe8f0d5f1e0"
        },
        {
            "m_Id": "780b727380f14e62b6f1ee098942009c"
        },
        {
            "m_Id": "26b74da290084dfebd7e6a215b3dd7bd"
        },
        {
            "m_Id": "3ce1f3d6e1eb4436a0ebe8c8fe82f7b7"
        },
        {
            "m_Id": "d867a7ed13e94927ac9ec1baec55bdfd"
        },
        {
            "m_Id": "2b8dbfba44494a5f85dc377911cc9423"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 0,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "0c01cef677404c0f9750247aef4b033d",
    "m_Id": 0,
    "m_DisplayName": "Alpha Cutoff",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "1182d245b84749408696ce102f78e164",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "133bc3f0317145ba8be7ace586291e4a",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "139a6620cc4d432387db56ea48a30754",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1097.8909912109375,
            "y": 179.7818603515625,
            "width": 106.4727783203125,
            "height": 34.03636169433594
        }
    },
    "m_Slots": [
        {
            "m_Id": "645c14c3c31546da9e0dd9b95f2f6c7d"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "13c4204ab48a4a99aa59d160cb949b04",
    "m_Id": 0,
    "m_DisplayName": "Detail Normal Map",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "14a69f54c73442c59702d5eea9016460",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2454.109130859375,
            "y": 1206.9818115234375,
            "width": 185.01832580566406,
            "height": 250.4727783203125
        }
    },
    "m_Slots": [
        {
            "m_Id": "bff853d8ad6d44b7a73d7cf996c68fce"
        },
        {
            "m_Id": "88d0e673e117455686397f969fad65ee"
        },
        {
            "m_Id": "2f195017319246688fdbe604ca9a9af3"
        },
        {
            "m_Id": "d0c82985d44c4f9194472c678773597d"
        },
        {
            "m_Id": "7173b0f5aa9e4584b4a186fd2babe918"
        },
        {
            "m_Id": "749071510c2e4d11a739694b7743c187"
        },
        {
            "m_Id": "f9884f8fa80e4c87976656f058254e11"
        },
        {
            "m_Id": "9107ee24ab164549a42115673a6ad6f9"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 1,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "154c456c8e94489c838426a189c06f33",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
    "m_ObjectId": "16c19538fdc247db8f4166bc25752efb",
    "m_Guid": {
        "m_GuidSerialized": "4f279bc0-1b85-4e5d-bdf5-d28f847ae419"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Smoothness",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Vector1_16c19538fdc247db8f4166bc25752efb",
    "m_OverrideReferenceName": "_Glossiness",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": 0.5,
    "m_FloatType": 1,
    "m_LiteralFloatMode": false,
    "m_RangeValues": {
        "x": 0.0,
        "y": 1.0
    },
    "m_SliderType": 0,
    "m_SliderPower": 3.0,
    "m_EnumType": 0,
    "m_CSharpEnumString": "",
    "m_EnumNames": [
        "Default"
    ],
    "m_EnumValues": [
        0
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "18713259b8734932823bf35d518f24b8",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2427.05419921875,
            "y": 1634.6181640625,
            "width": 157.963623046875,
            "height": 141.3818359375
        }
    },
    "m_Slots": [
        {
            "m_Id": "68c3d9ab835a464ebb441f7483d6dbd7"
        },
        {
            "m_Id": "9837b200a1f640a7a9149214d6f15b00"
        },
        {
            "m_Id": "5e2f2f3a786f469c9d28939a8886a464"
        },
        {
            "m_Id": "8e03ede0eae54633863ca7cbaee44b8f"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "18b719c9a1b948d2af4207bccde3cd54",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "18ef383dca134427b820b9c8694f11c5",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.AlphaClipThreshold",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "a22bc0db4dba4da8b965ce6aed4828a3"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.AlphaClipThreshold"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.NormalMaterialSlot",
    "m_ObjectId": "190efa21ee224da1b494ff79f075ca72",
    "m_Id": 0,
    "m_DisplayName": "Normal",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Normal",
    "m_StageCapability": 1,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_Space": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "1a428c46a9584b24adbf01359315aab9",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 2.0,
        "e01": 2.0,
        "e02": 2.0,
        "e03": 2.0,
        "e10": 2.0,
        "e11": 2.0,
        "e12": 2.0,
        "e13": 2.0,
        "e20": 2.0,
        "e21": 2.0,
        "e22": 2.0,
        "e23": 2.0,
        "e30": 2.0,
        "e31": 2.0,
        "e32": 2.0,
        "e33": 2.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "1c385608a51d48e79fe602b6be109c09",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2239.418212890625,
            "y": -494.83636474609375,
            "width": 157.09083557128906,
            "height": 142.25454711914063
        }
    },
    "m_Slots": [
        {
            "m_Id": "a2348806fb52478280b1ed7fff5cdcbc"
        },
        {
            "m_Id": "55b799c0fb7a44d1af4b2c41907b8f12"
        },
        {
            "m_Id": "2639c90a80684139bf3beb05cafb5681"
        },
        {
            "m_Id": "45b61e7c65f441c091eaae6b57b0fdc0"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "1c5f4766ff9242908aecb9a7e58b05f3",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1951.4178466796875,
            "y": 1611.9271240234375,
            "width": 104.727294921875,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "ed2a9110887341bdbf2c99bca04209bf"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "a85479dd1dd0406d999da0a779f53351"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "1d404394498048cf9d1579513169a23f",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 2.0,
        "e01": 2.0,
        "e02": 2.0,
        "e03": 2.0,
        "e10": 2.0,
        "e11": 2.0,
        "e12": 2.0,
        "e13": 2.0,
        "e20": 2.0,
        "e21": 2.0,
        "e22": 2.0,
        "e23": 2.0,
        "e30": 2.0,
        "e31": 2.0,
        "e32": 2.0,
        "e33": 2.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "1f61cbb4e0ae49e5be101e212e4cd4c7",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "1f655d14fd484f38b017f687e8ca2dae",
    "m_Guid": {
        "m_GuidSerialized": "ca82dd77-d1ca-40ee-9db3-893f9d71c7f5"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Albedo",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Texture2D_1f655d14fd484f38b017f687e8ca2dae",
    "m_OverrideReferenceName": "_MainTex",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 2,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.MultiplyNode",
    "m_ObjectId": "1fb7857d38544464a128cbe8ade86a54",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Multiply",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -392.7273254394531,
            "y": 179.7818603515625,
            "width": 128.29090881347656,
            "height": 117.81819152832031
        }
    },
    "m_Slots": [
        {
            "m_Id": "54f529c8defd4deda2359c45cde6eb1b"
        },
        {
            "m_Id": "1a428c46a9584b24adbf01359315aab9"
        },
        {
            "m_Id": "7654f902615545da904d599b6af80ff8"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "23b69a1cff324761be153fcca6ef2190",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.Emission",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "a8a511750f8843e0ad09adbf7ba66301"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.Emission"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "23fde6a601584f9d89385268d8c3ea3b",
    "m_Id": 0,
    "m_DisplayName": "Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "2639c90a80684139bf3beb05cafb5681",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "26946b5b868e4e5a8203a78ac66b5caa",
    "m_Guid": {
        "m_GuidSerialized": "62526160-4c54-45e0-a4f4-e1e89b4abe28"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Detail Normal Map",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_DetailNormalMap",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 3
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "26b74da290084dfebd7e6a215b3dd7bd",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "279e153e2d32478c822a69748dd32614",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.BaseColor",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "ba10ba64bad64d849098e53c4a8c91fa"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.BaseColor"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.GroupData",
    "m_ObjectId": "280c3ccd602a41dd9ed3fed5f10bffe5",
    "m_Title": "LerpWhiteTo",
    "m_Position": {
        "x": -1808.290771484375,
        "y": 152.72723388671875
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "295a749ca48948978ec83f0a5a9e335f",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "2afe351aaa59493981fbcecf8cda4bce",
    "m_Id": 2,
    "m_DisplayName": "T",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "T",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "2b122c5948544e818670fcc55c0b7022",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "2b8dbfba44494a5f85dc377911cc9423",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "2d682e654d5548d78453cabb097c1543",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "2e75e4be55d74089827c8bb8405219bf",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "2f195017319246688fdbe604ca9a9af3",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "31820e524664461aba2c9b42d44325f9",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "3187ce845b114d6b99adc530a813c69e",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "3206640acf7e41979fcebdd445711cec",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "VertexDescription.Position",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "e6df3fbe08db433eb419b8d6dbea7012"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "VertexDescription.Position"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "362e11986dfc4e5f9ad04a9033c3f1ae",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "37743b28e59b4b0d8fe5cd66492e4fc7",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "3ce1f3d6e1eb4436a0ebe8c8fe82f7b7",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 0
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector2ShaderProperty",
    "m_ObjectId": "3cfc96f3feb048ca8db6c1f20a392850",
    "m_Guid": {
        "m_GuidSerialized": "fba4633d-a995-4de3-9c0e-977fba1a82f1"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Detail Tiling",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_DetailTiling",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "x": 1.0,
        "y": 1.0,
        "z": 0.0,
        "w": 0.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "3d369380b5a24a279692af32832d9077",
    "m_Id": 0,
    "m_DisplayName": "Metallic",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Metallic",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "3d4d6f5940f145a6a01c0bf959a4fd9a",
    "m_Id": 0,
    "m_DisplayName": "In",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "In",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "3e17c0bc6fa24690b363d164675d5879",
    "m_Id": 0,
    "m_DisplayName": "Smoothness",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "3eea148f6e27474a8b212a95b0563ac5",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.NormalTS",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "4eaa0df4404641fb9286ed014ec647b7"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.NormalTS"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "3fbbd059d68a40698d8e3f0af48be787",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2655.708984375,
            "y": 1305.5997314453125,
            "width": 157.963623046875,
            "height": 141.3818359375
        }
    },
    "m_Slots": [
        {
            "m_Id": "52691bf3bafb443484f39046e92fdb2b"
        },
        {
            "m_Id": "58ce2884e0534692a2cf3e7b23471b95"
        },
        {
            "m_Id": "133bc3f0317145ba8be7ace586291e4a"
        },
        {
            "m_Id": "1182d245b84749408696ce102f78e164"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "45b61e7c65f441c091eaae6b57b0fdc0",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "46cc78548e974049bb1ce4aaec8fde4b",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "46f6ede5896045cdab1628c0cf608c0a",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "VertexDescription.Tangent",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "c40b5c3d8e7f46b4901ecd7ab88eaa61"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "VertexDescription.Tangent"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "4a309e00f2a0447e823f4ede6802e827",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -553.3091430664063,
            "y": 294.98187255859375,
            "width": 142.25454711914063,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "3e17c0bc6fa24690b363d164675d5879"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "16c19538fdc247db8f4166bc25752efb"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "4b876f5718ff4e93920ae8ed7375ef24",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.Smoothness",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "bad6d6a8deaf4fb39c1de0e57c57cc44"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.Smoothness"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "4e1128bf0e0e47ddbc76f01375e98cdd",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1976.7271728515625,
            "y": -690.3272705078125,
            "width": 107.345458984375,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "800f24ad763d4668916ea5d8e8a0da16"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "5908dc1523a14923b0960175a88ff2d2"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "4e58e8c010bb49c4bf012a7c4915ddbd",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 2.0,
        "e01": 2.0,
        "e02": 2.0,
        "e03": 2.0,
        "e10": 2.0,
        "e11": 2.0,
        "e12": 2.0,
        "e13": 2.0,
        "e20": 2.0,
        "e21": 2.0,
        "e22": 2.0,
        "e23": 2.0,
        "e30": 2.0,
        "e31": 2.0,
        "e32": 2.0,
        "e33": 2.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "4e5add46f2114a3cab477c0528c20394",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.NormalMaterialSlot",
    "m_ObjectId": "4eaa0df4404641fb9286ed014ec647b7",
    "m_Id": 0,
    "m_DisplayName": "Normal (Tangent Space)",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "NormalTS",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_Space": 3
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "518927d276d246b9b7daa2dc7eafb40b",
    "m_Id": 2,
    "m_DisplayName": "_out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "_out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "51d4a8fa0f1245bcbf80e18688a4246c",
    "m_Id": 0,
    "m_DisplayName": "User Defined Cutout",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "User Defined Cutout",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "52691bf3bafb443484f39046e92fdb2b",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "532764600b7d46a296fd2b9bf61656b3",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "54f529c8defd4deda2359c45cde6eb1b",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "54fc1536ce0d487b94143e3a0ee447a8",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": false,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2068.363525390625,
            "y": 342.9817810058594,
            "width": 157.9635009765625,
            "height": 178.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "5fe8f368cd634c43b724a20ae79a5142"
        },
        {
            "m_Id": "76f541f27bbd480cb1d575ed16bc11f0"
        },
        {
            "m_Id": "b478f80e59724c6a922da996be65957d"
        },
        {
            "m_Id": "74f2f83cf1134b969ff12eabef30f883"
        },
        {
            "m_Id": "ebcfe1ddc49e4ee589d78cc03730610d"
        },
        {
            "m_Id": "e76656c26542441799edc3f6cf0ae093"
        },
        {
            "m_Id": "673ecb40ab024833b4270dd0cea9851e"
        },
        {
            "m_Id": "362e11986dfc4e5f9ad04a9033c3f1ae"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 0,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "55b799c0fb7a44d1af4b2c41907b8f12",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "5616aed919ab4851ac7ac1f712c258ca",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "568642fdbfa84f0baff9fd071682b067",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "58ce2884e0534692a2cf3e7b23471b95",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 3,
    "m_Type": "UnityEditor.ShaderGraph.Internal.ColorShaderProperty",
    "m_ObjectId": "5908dc1523a14923b0960175a88ff2d2",
    "m_Guid": {
        "m_GuidSerialized": "36482abe-9599-46e8-b768-e83ba08dde8f"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Color",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Color_5908dc1523a14923b0960175a88ff2d2",
    "m_OverrideReferenceName": "_Color",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "r": 0.0,
        "g": 0.0,
        "b": 0.0,
        "a": 0.0
    },
    "isMainColor": false,
    "m_ColorMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "5a43ed32f9844383a3fc2e9c22de45a6",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -531.4910888671875,
            "y": 78.54548645019531,
            "width": 116.94547271728516,
            "height": 34.03636169433594
        }
    },
    "m_Slots": [
        {
            "m_Id": "7c13b1a36e034d43b0a9e2988297bc11"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "01c3a42b7c6945848d87c85296339fd0"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "5b122aef2eec4c6bb65bcbbabdfa3db9",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "5b52cdaa54474d78a8474bbac1755fe1",
    "m_Id": 0,
    "m_DisplayName": "Metallic Map",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "5e2f2f3a786f469c9d28939a8886a464",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "5e6141fd579143adbcd3854d1a6930cd",
    "m_Id": 0,
    "m_DisplayName": "Albedo",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "5fe8f368cd634c43b724a20ae79a5142",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "62ff3c1c04f9479ebe300fe6eea3cad3",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "63c7d55866cd47efa2b722d3e97eb821",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "645c14c3c31546da9e0dd9b95f2f6c7d",
    "m_Id": 0,
    "m_DisplayName": "Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "66e33c197d56421d97ca48d00b4ce0cd",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "672f3876748c4100994d418733456305",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2054.39990234375,
            "y": -603.0545043945313,
            "width": 184.1453857421875,
            "height": 251.34542846679688
        }
    },
    "m_Slots": [
        {
            "m_Id": "62ff3c1c04f9479ebe300fe6eea3cad3"
        },
        {
            "m_Id": "1f61cbb4e0ae49e5be101e212e4cd4c7"
        },
        {
            "m_Id": "d5b5dc9082de495c950c32bc093e3670"
        },
        {
            "m_Id": "ecba58ab83f740a2ad2920a2a51cd82c"
        },
        {
            "m_Id": "a992d79ed95e42e1b7a9c9e001d1c2b5"
        },
        {
            "m_Id": "b1e8080c378a41c9a7d081327978ea95"
        },
        {
            "m_Id": "d4955e5c281744d095d63699c8ce1d3a"
        },
        {
            "m_Id": "31820e524664461aba2c9b42d44325f9"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 0,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "673ecb40ab024833b4270dd0cea9851e",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "68c3d9ab835a464ebb441f7483d6dbd7",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "68f916026c564d779ffcc06dc17c29ea",
    "m_Id": 0,
    "m_DisplayName": "Ambient Occlusion",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Occlusion",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 1.0,
    "m_DefaultValue": 1.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "6a51d79d04e4422a851cb6910124ffe4",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "6b6071c13a5f47b6bd519e9621fd2a25",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 3
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "70672b55b8fc49b1ac2ea066f83cfe2d",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "7173b0f5aa9e4584b4a186fd2babe918",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "717f7000258d4822990d5d485f384c8d",
    "m_Guid": {
        "m_GuidSerialized": "b3df8381-89bc-4182-8590-a49df1a002cc"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Normal Map",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Texture2D_717f7000258d4822990d5d485f384c8d",
    "m_OverrideReferenceName": "_BumpMap",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 3
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "73120a94600e456f8a7255d0f662509d",
    "m_Id": 0,
    "m_DisplayName": "Alpha",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Alpha",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 1.0,
    "m_DefaultValue": 1.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "74901fd25eed46a08baf0b26f82af374",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "VertexDescription.Normal",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "190efa21ee224da1b494ff79f075ca72"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "VertexDescription.Normal"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "749071510c2e4d11a739694b7743c187",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 3
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "74f2f83cf1134b969ff12eabef30f883",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "7581bfa2247248da841c0f6b11a40c96",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "7654f902615545da904d599b6af80ff8",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "76f541f27bbd480cb1d575ed16bc11f0",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "780b727380f14e62b6f1ee098942009c",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "799c2a46d9fe4dac89b2196bc5103ced",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "7a4366114c4e4bcf85ca41714779cfe6",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2335.41796875,
            "y": 1268.072509765625,
            "width": 106.47264862060547,
            "height": 34.036373138427734
        }
    },
    "m_Slots": [
        {
            "m_Id": "034a7c4015434ba196e66c8ac51fa5f0"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "7c13b1a36e034d43b0a9e2988297bc11",
    "m_Id": 0,
    "m_DisplayName": "Metallic",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "7caac4574f344834b84b0bee767e2ee4",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2260.363525390625,
            "y": 383.9999694824219,
            "width": 145.745361328125,
            "height": 34.03635025024414
        }
    },
    "m_Slots": [
        {
            "m_Id": "d1d92ef6d21d464b8a10dd5e80117401"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "96cbdc24f79044bc984f80e76270eb7b"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "800f24ad763d4668916ea5d8e8a0da16",
    "m_Id": 0,
    "m_DisplayName": "Color",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "83bb9a8af910412482cab7080eb75c39",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "864f40cb0cb74eff85fccb1a0066eb93",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": false,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2091.92724609375,
            "y": 92.50904846191406,
            "width": 181.5272216796875,
            "height": 178.03634643554688
        }
    },
    "m_Slots": [
        {
            "m_Id": "dceb9969d69f43b1b7776bab52afc34b"
        },
        {
            "m_Id": "a2438943d61740a19ffe200be4e56c7c"
        },
        {
            "m_Id": "061831592a784d32a7a8637264338fcc"
        },
        {
            "m_Id": "799c2a46d9fe4dac89b2196bc5103ced"
        },
        {
            "m_Id": "906beac2f7f44f5d8fe9f29069fae792"
        },
        {
            "m_Id": "ea4268fe895c488eb3d60ea8e5aa3212"
        },
        {
            "m_Id": "295a749ca48948978ec83f0a5a9e335f"
        },
        {
            "m_Id": "532764600b7d46a296fd2b9bf61656b3"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 0,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "88d0e673e117455686397f969fad65ee",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "8989c0284a1046d69bd798a916ddef61",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2341.52734375,
            "y": 130.03639221191406,
            "width": 170.181884765625,
            "height": 34.0363655090332
        }
    },
    "m_Slots": [
        {
            "m_Id": "bdfea42a26d241aca284d65dffd060fd"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "f4182a5f16c04f769d1df3525c8db22a"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "8bc6fd2ff8ee42c8bed72e021c9d2c3a",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.Alpha",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 370.03643798828125,
            "y": -124.79995727539063,
            "width": 199.85452270507813,
            "height": 41.0181770324707
        }
    },
    "m_Slots": [
        {
            "m_Id": "73120a94600e456f8a7255d0f662509d"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.Alpha"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "8e03ede0eae54633863ca7cbaee44b8f",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.InverseLerpNode",
    "m_ObjectId": "8eae7a41da7444599953d2a87b2791fa",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Inverse Lerp",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1390.2542724609375,
            "y": 1199.9998779296875,
            "width": 207.70899963378906,
            "height": 325.52734375
        }
    },
    "m_Slots": [
        {
            "m_Id": "154c456c8e94489c838426a189c06f33"
        },
        {
            "m_Id": "fc28d414bb4b42f790d0fe7d46b86ddb"
        },
        {
            "m_Id": "2afe351aaa59493981fbcecf8cda4bce"
        },
        {
            "m_Id": "5616aed919ab4851ac7ac1f712c258ca"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.CategoryData",
    "m_ObjectId": "8f28ce8d2ac041f4ab27ede223593c01",
    "m_Name": "",
    "m_ChildObjectList": [
        {
            "m_Id": "5908dc1523a14923b0960175a88ff2d2"
        },
        {
            "m_Id": "c4095a94f856442ba10db86cd44995fb"
        },
        {
            "m_Id": "1f655d14fd484f38b017f687e8ca2dae"
        },
        {
            "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
        },
        {
            "m_Id": "01c3a42b7c6945848d87c85296339fd0"
        },
        {
            "m_Id": "c012d9c9e977462b982e9b4ce0674f41"
        },
        {
            "m_Id": "16c19538fdc247db8f4166bc25752efb"
        },
        {
            "m_Id": "717f7000258d4822990d5d485f384c8d"
        },
        {
            "m_Id": "96cbdc24f79044bc984f80e76270eb7b"
        },
        {
            "m_Id": "3cfc96f3feb048ca8db6c1f20a392850"
        },
        {
            "m_Id": "f4182a5f16c04f769d1df3525c8db22a"
        },
        {
            "m_Id": "a85479dd1dd0406d999da0a779f53351"
        },
        {
            "m_Id": "26946b5b868e4e5a8203a78ac66b5caa"
        }
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "906beac2f7f44f5d8fe9f29069fae792",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SamplerStateMaterialSlot",
    "m_ObjectId": "9107ee24ab164549a42115673a6ad6f9",
    "m_Id": 3,
    "m_DisplayName": "Sampler",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Sampler",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "9120b0d7949f4988abd0796affa542a4",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2655.708984375,
            "y": 1245.3818359375,
            "width": 148.363525390625,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "f94e28fb6ca64cdc9c3ca86c0c6861d0"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "717f7000258d4822990d5d485f384c8d"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "926ddd6aacc8433a9d75b38c6f2fc21e",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 40.14556884765625,
            "y": 796.7999877929688,
            "width": 142.25454711914063,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "0c01cef677404c0f9750247aef4b033d"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "c4095a94f856442ba10db86cd44995fb"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "92ee83da6e3d4703a10c708b7146656e",
    "m_Id": 0,
    "m_DisplayName": "b",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "b",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.MultiplyNode",
    "m_ObjectId": "934ec43e5128405aafaccb1b6b7d3c0f",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Multiply",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1849.3089599609375,
            "y": -690.3272705078125,
            "width": 130.9090576171875,
            "height": 117.81817626953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "2e75e4be55d74089827c8bb8405219bf"
        },
        {
            "m_Id": "4e58e8c010bb49c4bf012a7c4915ddbd"
        },
        {
            "m_Id": "edf6e1e1aaad458a90fecb30933be4fc"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "95e479a2f1b44da3a3dfbfdd29599da5",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "9642e7710f2f4e0c9bc608a697d669ee",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "96cbdc24f79044bc984f80e76270eb7b",
    "m_Guid": {
        "m_GuidSerialized": "417423f3-c16a-4f03-8e24-dce0d78b32a8"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Detail Mask",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_DetailMask",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "97d6b4c3df8d4465a0fa0e57a38874ed",
    "m_Id": 1,
    "m_DisplayName": "User Defined Edge Color",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "User Defined Edge Color",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "97e2cc4241314971b2b876daef184657",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "9837b200a1f640a7a9149214d6f15b00",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "9865b81419df4d08bba64239a202b892",
    "m_Id": 0,
    "m_DisplayName": "Detail Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "98899f388b774555939df277e8c68a3c",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "99f0e7fdf1fa442f99fc1499a93dee62",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2418.3271484375,
            "y": -431.12725830078125,
            "width": 106.47265625,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "a6bdad0654d54e338d06b4c5aa906734"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "9b47e59c50814f158e95c165760441b7",
    "m_Id": 3,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "a0f365b5b1ae40778312f7fb0f469fff",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2639.126953125,
            "y": 1701.8179931640625,
            "width": 138.763671875,
            "height": 34.0362548828125
        }
    },
    "m_Slots": [
        {
            "m_Id": "bd3400bd76cd48f1add0ddc7eec7a3ad"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "3cfc96f3feb048ca8db6c1f20a392850"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "a20573f5cd484f1393e6dafe58cf2771",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2289.16357421875,
            "y": 171.05458068847656,
            "width": 157.09083557128906,
            "height": 142.25453186035156
        }
    },
    "m_Slots": [
        {
            "m_Id": "9642e7710f2f4e0c9bc608a697d669ee"
        },
        {
            "m_Id": "95e479a2f1b44da3a3dfbfdd29599da5"
        },
        {
            "m_Id": "70672b55b8fc49b1ac2ea066f83cfe2d"
        },
        {
            "m_Id": "6a51d79d04e4422a851cb6910124ffe4"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "a22bc0db4dba4da8b965ce6aed4828a3",
    "m_Id": 0,
    "m_DisplayName": "Alpha Clip Threshold",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "AlphaClipThreshold",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.5,
    "m_DefaultValue": 0.5,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "a2348806fb52478280b1ed7fff5cdcbc",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "a2438943d61740a19ffe200be4e56c7c",
    "m_Id": 4,
    "m_DisplayName": "R",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "R",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.NormalStrengthNode",
    "m_ObjectId": "a393d5a6fbc948b9b9ba7d4decd5f2e9",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Normal Strength",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1804.7996826171875,
            "y": 1525.52734375,
            "width": 168.4364013671875,
            "height": 117.818115234375
        }
    },
    "m_Slots": [
        {
            "m_Id": "3d4d6f5940f145a6a01c0bf959a4fd9a"
        },
        {
            "m_Id": "0334deca70164edea9537d5be26335b3"
        },
        {
            "m_Id": "c98d068eac7f4a4da2ebfef819c69fbe"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "a6bdad0654d54e338d06b4c5aa906734",
    "m_Id": 0,
    "m_DisplayName": "Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.AddNode",
    "m_ObjectId": "a76b0466580542a6b2afbb447ac438e9",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Add",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 212.9455108642578,
            "y": 796.7999877929688,
            "width": 128.2908935546875,
            "height": 117.81817626953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "c61e02f46fd84977a3ef3b54051ac7ea"
        },
        {
            "m_Id": "37743b28e59b4b0d8fe5cd66492e4fc7"
        },
        {
            "m_Id": "5b122aef2eec4c6bb65bcbbabdfa3db9"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
    "m_ObjectId": "a85479dd1dd0406d999da0a779f53351",
    "m_Guid": {
        "m_GuidSerialized": "da93c321-82e2-4403-a5f3-cee091a3a753"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Scale",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Vector1_a85479dd1dd0406d999da0a779f53351",
    "m_OverrideReferenceName": "_DetailNormalMapScale",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": 1.0,
    "m_FloatType": 0,
    "m_LiteralFloatMode": false,
    "m_RangeValues": {
        "x": 0.0,
        "y": 1.0
    },
    "m_SliderType": 0,
    "m_SliderPower": 3.0,
    "m_EnumType": 0,
    "m_CSharpEnumString": "",
    "m_EnumNames": [
        "Default"
    ],
    "m_EnumValues": [
        0
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.ColorRGBMaterialSlot",
    "m_ObjectId": "a8a511750f8843e0ad09adbf7ba66301",
    "m_Id": 0,
    "m_DisplayName": "Emission",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Emission",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_ColorMode": 1,
    "m_DefaultColor": {
        "r": 0.0,
        "g": 0.0,
        "b": 0.0,
        "a": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "a992d79ed95e42e1b7a9c9e001d1c2b5",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.NormalBlendNode",
    "m_ObjectId": "b19589c525c040a4b691de6ea369905f",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Normal Blend",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1611.9271240234375,
            "y": 1305.5997314453125,
            "width": 144.8726806640625,
            "height": 152.727294921875
        }
    },
    "m_Slots": [
        {
            "m_Id": "4e5add46f2114a3cab477c0528c20394"
        },
        {
            "m_Id": "e85656abf0ce45b09d4d45fbfc2cd008"
        },
        {
            "m_Id": "66e33c197d56421d97ca48d00b4ce0cd"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_BlendMode": 0
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget",
    "m_ObjectId": "b1e59b03e3a04c8aa4238b5fedf4e4e2",
    "m_Datas": [],
    "m_ActiveSubTarget": {
        "m_Id": "b2c92fd0f90f4542a86053d430c3b3b3"
    },
    "m_AllowMaterialOverride": false,
    "m_SurfaceType": 0,
    "m_ZTestMode": 4,
    "m_ZWriteControl": 0,
    "m_AlphaMode": 0,
    "m_RenderFace": 0,
    "m_AlphaClip": true,
    "m_CastShadows": true,
    "m_ReceiveShadows": true,
    "m_DisableTint": false,
    "m_Sort3DAs2DCompatible": false,
    "m_AdditionalMotionVectorMode": 0,
    "m_AlembicMotionVectors": false,
    "m_SupportsLODCrossFade": false,
    "m_CustomEditorGUI": "",
    "m_SupportVFX": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "b1e8080c378a41c9a7d081327978ea95",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 0
}

{
    "m_SGVersion": 2,
    "m_Type": "UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget",
    "m_ObjectId": "b2c92fd0f90f4542a86053d430c3b3b3",
    "m_WorkflowMode": 1,
    "m_NormalDropOffSpace": 0,
    "m_ClearCoat": false,
    "m_BlendModePreserveSpecular": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "b3dc826270444fe9ae384ce504729bda",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "b478f80e59724c6a922da996be65957d",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector2ShaderProperty",
    "m_ObjectId": "b4ec2ffeacd8443290511bbc0684b6fd",
    "m_Guid": {
        "m_GuidSerialized": "f75d8e60-c72e-4ad7-999c-adbbc87b62ac"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Tiling",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Vector2_b4ec2ffeacd8443290511bbc0684b6fd",
    "m_OverrideReferenceName": "_AlbedoTiling",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "x": 1.0,
        "y": 1.0,
        "z": 0.0,
        "w": 0.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.ColorRGBMaterialSlot",
    "m_ObjectId": "ba10ba64bad64d849098e53c4a8c91fa",
    "m_Id": 0,
    "m_DisplayName": "Base Color",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "BaseColor",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.5,
        "y": 0.5,
        "z": 0.5
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_ColorMode": 0,
    "m_DefaultColor": {
        "r": 0.5,
        "g": 0.5,
        "b": 0.5,
        "a": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "bad6d6a8deaf4fb39c1de0e57c57cc44",
    "m_Id": 0,
    "m_DisplayName": "Smoothness",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Smoothness",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.5,
    "m_DefaultValue": 0.5,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "bd3400bd76cd48f1add0ddc7eec7a3ad",
    "m_Id": 0,
    "m_DisplayName": "Detail Tiling",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "bd38e220fcf54391a1b907a1fbfdd6ed",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2464.581787109375,
            "y": 1564.7999267578125,
            "width": 180.654541015625,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "13c4204ab48a4a99aa59d160cb949b04"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "26946b5b868e4e5a8203a78ac66b5caa"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "bdfea42a26d241aca284d65dffd060fd",
    "m_Id": 0,
    "m_DisplayName": "Detail Albedo x2",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "bff853d8ad6d44b7a73d7cf996c68fce",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "c012d9c9e977462b982e9b4ce0674f41",
    "m_Guid": {
        "m_GuidSerialized": "1f1c3538-a7f9-464f-87b7-c446739555f7"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Metallic Map",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_MetallicGlossMap",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 0
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.CustomFunctionNode",
    "m_ObjectId": "c04c9e26af0646fbbdf7a407d55aaa2c",
    "m_Group": {
        "m_Id": "280c3ccd602a41dd9ed3fed5f10bffe5"
    },
    "m_Name": "LerpWhiteTo (Custom Function)",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1783.8544921875,
            "y": 210.32728576660156,
            "width": 140.5091552734375,
            "height": 117.81817626953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "92ee83da6e3d4703a10c708b7146656e"
        },
        {
            "m_Id": "f17a7f8c89864c94876be6aa3a919b8b"
        },
        {
            "m_Id": "518927d276d246b9b7daa2dc7eafb40b"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SourceType": 1,
    "m_FunctionName": "LerpWhiteTo",
    "m_FunctionSource": "",
    "m_FunctionSourceUsePragmas": true,
    "m_FunctionBody": "half oneMinusT = 1 - t;\n_out = half3(oneMinusT, oneMinusT, oneMinusT) + b * t;"
}

{
    "m_SGVersion": 1,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
    "m_ObjectId": "c4095a94f856442ba10db86cd44995fb",
    "m_Guid": {
        "m_GuidSerialized": "e9b81697-b223-4298-a625-518b18e86358"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Alpha Cutoff",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "Vector1_c4095a94f856442ba10db86cd44995fb",
    "m_OverrideReferenceName": "_Cutout",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": 0.5,
    "m_FloatType": 1,
    "m_LiteralFloatMode": false,
    "m_RangeValues": {
        "x": 0.0,
        "y": 1.0
    },
    "m_SliderType": 0,
    "m_SliderPower": 3.0,
    "m_EnumType": 0,
    "m_CSharpEnumString": "",
    "m_EnumNames": [
        "Default"
    ],
    "m_EnumValues": [
        0
    ]
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TangentMaterialSlot",
    "m_ObjectId": "c40b5c3d8e7f46b4901ecd7ab88eaa61",
    "m_Id": 0,
    "m_DisplayName": "Tangent",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tangent",
    "m_StageCapability": 1,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_Space": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "c4e77c57e63347488e9ce476d801033f",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "c61e02f46fd84977a3ef3b54051ac7ea",
    "m_Id": 0,
    "m_DisplayName": "A",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "c98d068eac7f4a4da2ebfef819c69fbe",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "cd87f479e89d4e5eb0759a5e69e06d73",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2239.418212890625,
            "y": -564.654541015625,
            "width": 122.181884765625,
            "height": 34.036376953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "5e6141fd579143adbcd3854d1a6930cd"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "1f655d14fd484f38b017f687e8ca2dae"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "d0c82985d44c4f9194472c678773597d",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "d0d78ea4eb36476da69382930fd6e20a",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.Metallic",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "3d369380b5a24a279692af32832d9077"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.Metallic"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "d1d92ef6d21d464b8a10dd5e80117401",
    "m_Id": 0,
    "m_DisplayName": "Detail Mask",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "d4955e5c281744d095d63699c8ce1d3a",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "d5b5dc9082de495c950c32bc093e3670",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "d867a7ed13e94927ac9ec1baec55bdfd",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "da978c144900420697b563b2da61024c",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -918.9818725585938,
            "y": 116.0727310180664,
            "width": 157.96363830566406,
            "height": 141.38180541992188
        }
    },
    "m_Slots": [
        {
            "m_Id": "f72585a7c3fc4865acf577dc0c55baf1"
        },
        {
            "m_Id": "ecbd4134967445a4a390267de880253c"
        },
        {
            "m_Id": "e27c7c7f9fa14226a558cd8221f6620c"
        },
        {
            "m_Id": "97e2cc4241314971b2b876daef184657"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.MultiplyNode",
    "m_ObjectId": "daa0a62def004e22ab4ea8dc200966c9",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Multiply",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -392.7273254394531,
            "y": 12.218212127685547,
            "width": 128.29090881347656,
            "height": 117.81818389892578
        }
    },
    "m_Slots": [
        {
            "m_Id": "83bb9a8af910412482cab7080eb75c39"
        },
        {
            "m_Id": "efc20093468b4bc5bdd312ef5f9a7be3"
        },
        {
            "m_Id": "46cc78548e974049bb1ce4aaec8fde4b"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector4MaterialSlot",
    "m_ObjectId": "dceb9969d69f43b1b7776bab52afc34b",
    "m_Id": 0,
    "m_DisplayName": "RGBA",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "RGBA",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.BlockNode",
    "m_ObjectId": "dedc84cd452e4be9bd5de4f8ae270474",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "SurfaceDescription.Occlusion",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": 0.0,
            "y": 0.0,
            "width": 0.0,
            "height": 0.0
        }
    },
    "m_Slots": [
        {
            "m_Id": "68f916026c564d779ffcc06dc17c29ea"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_SerializedDescriptor": "SurfaceDescription.Occlusion"
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "e0bc672584164fc0ba73dfe8f0d5f1e0",
    "m_Id": 5,
    "m_DisplayName": "G",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "G",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "e27c7c7f9fa14226a558cd8221f6620c",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.TilingAndOffsetNode",
    "m_ObjectId": "e57b27aa684e420aa89271f42530f433",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Tiling And Offset",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2260.363525390625,
            "y": 450.32720947265625,
            "width": 157.09083557128906,
            "height": 142.2545166015625
        }
    },
    "m_Slots": [
        {
            "m_Id": "c4e77c57e63347488e9ce476d801033f"
        },
        {
            "m_Id": "98899f388b774555939df277e8c68a3c"
        },
        {
            "m_Id": "e711e21cae8a4052b99985f70b1d04f9"
        },
        {
            "m_Id": "9b47e59c50814f158e95c165760441b7"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "e60862a15bee495aa98a2c32e7082a19",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2439.272705078125,
            "y": 514.036376953125,
            "width": 106.47265625,
            "height": 34.03631591796875
        }
    },
    "m_Slots": [
        {
            "m_Id": "23fde6a601584f9d89385268d8c3ea3b"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "b4ec2ffeacd8443290511bbc0684b6fd"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PositionMaterialSlot",
    "m_ObjectId": "e6df3fbe08db433eb419b8d6dbea7012",
    "m_Id": 0,
    "m_DisplayName": "Position",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Position",
    "m_StageCapability": 1,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0
    },
    "m_Labels": [],
    "m_Space": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.PropertyNode",
    "m_ObjectId": "e6e5d425f963466dbb073b5ebed88524",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Property",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -918.9818725585938,
            "y": 71.56367492675781,
            "width": 150.9818115234375,
            "height": 34.03636932373047
        }
    },
    "m_Slots": [
        {
            "m_Id": "5b52cdaa54474d78a8474bbac1755fe1"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_Property": {
        "m_Id": "c012d9c9e977462b982e9b4ce0674f41"
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "e711e21cae8a4052b99985f70b1d04f9",
    "m_Id": 2,
    "m_DisplayName": "Offset",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Offset",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "e76656c26542441799edc3f6cf0ae093",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector3MaterialSlot",
    "m_ObjectId": "e85656abf0ce45b09d4d45fbfc2cd008",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DInputMaterialSlot",
    "m_ObjectId": "ea4268fe895c488eb3d60ea8e5aa3212",
    "m_Id": 1,
    "m_DisplayName": "Texture",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Texture",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false,
    "m_Texture": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "m_DefaultType": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.MultiplyNode",
    "m_ObjectId": "eb45cfc72fa04bdc81210b4f561d9ab0",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Multiply",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -1417.30908203125,
            "y": -154.47271728515625,
            "width": 130.9090576171875,
            "height": 117.81817626953125
        }
    },
    "m_Slots": [
        {
            "m_Id": "b3dc826270444fe9ae384ce504729bda"
        },
        {
            "m_Id": "1d404394498048cf9d1579513169a23f"
        },
        {
            "m_Id": "3187ce845b114d6b99adc530a813c69e"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "ebcfe1ddc49e4ee589d78cc03730610d",
    "m_Id": 7,
    "m_DisplayName": "A",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "A",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "eca239fb6fb44de9831c5e92d6b5320f",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "ecba58ab83f740a2ad2920a2a51cd82c",
    "m_Id": 6,
    "m_DisplayName": "B",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 2,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector2MaterialSlot",
    "m_ObjectId": "ecbd4134967445a4a390267de880253c",
    "m_Id": 1,
    "m_DisplayName": "Tiling",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Tiling",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0
    },
    "m_DefaultValue": {
        "x": 1.0,
        "y": 1.0
    },
    "m_Labels": []
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "ed2a9110887341bdbf2c99bca04209bf",
    "m_Id": 0,
    "m_DisplayName": "Scale",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "edf6e1e1aaad458a90fecb30933be4fc",
    "m_Id": 2,
    "m_DisplayName": "Out",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 0.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 0.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 0.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 0.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicValueMaterialSlot",
    "m_ObjectId": "efc20093468b4bc5bdd312ef5f9a7be3",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "e00": 2.0,
        "e01": 2.0,
        "e02": 2.0,
        "e03": 2.0,
        "e10": 2.0,
        "e11": 2.0,
        "e12": 2.0,
        "e13": 2.0,
        "e20": 2.0,
        "e21": 2.0,
        "e22": 2.0,
        "e23": 2.0,
        "e30": 2.0,
        "e31": 2.0,
        "e32": 2.0,
        "e33": 2.0
    },
    "m_DefaultValue": {
        "e00": 1.0,
        "e01": 0.0,
        "e02": 0.0,
        "e03": 0.0,
        "e10": 0.0,
        "e11": 1.0,
        "e12": 0.0,
        "e13": 0.0,
        "e20": 0.0,
        "e21": 0.0,
        "e22": 1.0,
        "e23": 0.0,
        "e30": 0.0,
        "e31": 0.0,
        "e32": 0.0,
        "e33": 1.0
    }
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Vector1MaterialSlot",
    "m_ObjectId": "f17a7f8c89864c94876be6aa3a919b8b",
    "m_Id": 1,
    "m_DisplayName": "t",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "t",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": 0.0,
    "m_DefaultValue": 0.0,
    "m_Labels": [],
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.SampleTexture2DNode",
    "m_ObjectId": "f3a387f9970c48d1beea89f9eae1564e",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Sample Texture 2D",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -2234.181640625,
            "y": 1525.52734375,
            "width": 185.01832580566406,
            "height": 250.47265625
        }
    },
    "m_Slots": [
        {
            "m_Id": "01bdc3fb928a4af0a870ab616b8899fb"
        },
        {
            "m_Id": "2b122c5948544e818670fcc55c0b7022"
        },
        {
            "m_Id": "0129e8e9a81543c492219a6fbd0a3ec8"
        },
        {
            "m_Id": "568642fdbfa84f0baff9fd071682b067"
        },
        {
            "m_Id": "18b719c9a1b948d2af4207bccde3cd54"
        },
        {
            "m_Id": "6b6071c13a5f47b6bd519e9621fd2a25"
        },
        {
            "m_Id": "f9fa053926f14d8db5ffa8527c0c5f4c"
        },
        {
            "m_Id": "63c7d55866cd47efa2b722d3e97eb821"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": false,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_TextureType": 1,
    "m_NormalMapSpace": 0,
    "m_EnableGlobalMipBias": true,
    "m_MipSamplingMode": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty",
    "m_ObjectId": "f4182a5f16c04f769d1df3525c8db22a",
    "m_Guid": {
        "m_GuidSerialized": "02918dd1-b04c-4ed3-9a52-02e1fcb70f2c"
    },
    "promotedFromAssetID": "",
    "promotedFromCategoryName": "",
    "promotedOrdering": -1,
    "m_Name": "Detail Albedo x2",
    "m_DefaultRefNameVersion": 0,
    "m_RefNameGeneratedByDisplayName": "",
    "m_DefaultReferenceName": "",
    "m_OverrideReferenceName": "_DetailAlbedoMap",
    "m_GeneratePropertyBlock": true,
    "m_UseCustomSlotLabel": false,
    "m_CustomSlotLabel": "",
    "m_DismissedVersion": 0,
    "m_Precision": 0,
    "overrideHLSLDeclaration": false,
    "hlslDeclarationOverride": 0,
    "hideConnector": false,
    "m_Hidden": false,
    "m_PerRendererData": false,
    "m_customAttributes": [],
    "m_Value": {
        "m_SerializedTexture": "",
        "m_Guid": ""
    },
    "isMainTexture": false,
    "useTilingAndOffset": false,
    "useTexelSize": true,
    "isHDR": false,
    "m_Modifiable": true,
    "m_DefaultType": 2
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "f72585a7c3fc4865acf577dc0c55baf1",
    "m_Id": 0,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.Texture2DMaterialSlot",
    "m_ObjectId": "f94e28fb6ca64cdc9c3ca86c0c6861d0",
    "m_Id": 0,
    "m_DisplayName": "Normal Map",
    "m_SlotType": 1,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "Out",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_BareResource": false
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "f9884f8fa80e4c87976656f058254e11",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.UVMaterialSlot",
    "m_ObjectId": "f9fa053926f14d8db5ffa8527c0c5f4c",
    "m_Id": 2,
    "m_DisplayName": "UV",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "UV",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 0.0,
        "y": 0.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0
    },
    "m_Labels": [],
    "m_Channel": 0
}

{
    "m_SGVersion": 0,
    "m_Type": "UnityEditor.ShaderGraph.DynamicVectorMaterialSlot",
    "m_ObjectId": "fc28d414bb4b42f790d0fe7d46b86ddb",
    "m_Id": 1,
    "m_DisplayName": "B",
    "m_SlotType": 0,
    "m_Hidden": false,
    "m_HideConnector": false,
    "m_ShaderOutputName": "B",
    "m_StageCapability": 3,
    "m_CustomBinding": "",
    "m_Value": {
        "x": 1.0,
        "y": 1.0,
        "z": 1.0,
        "w": 1.0
    },
    "m_DefaultValue": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    },
    "m_LiteralMode": false
}

{
    "m_SGVersion": 0,
    "m_Type": "AmazingAssets.AdvancedDissolve.Editor.AdvancedDissolveNode",
    "m_ObjectId": "fdb2f1b9b406499ab23e90d5fce20345",
    "m_Group": {
        "m_Id": ""
    },
    "m_Name": "Advanced Dissolve",
    "m_DrawState": {
        "m_Expanded": true,
        "m_Position": {
            "serializedVersion": "2",
            "x": -133.5272674560547,
            "y": 948.654541015625,
            "width": 315.9272766113281,
            "height": 164.945556640625
        }
    },
    "m_Slots": [
        {
            "m_Id": "51d4a8fa0f1245bcbf80e18688a4246c"
        },
        {
            "m_Id": "97d6b4c3df8d4465a0fa0e57a38874ed"
        },
        {
            "m_Id": "eca239fb6fb44de9831c5e92d6b5320f"
        }
    ],
    "synonyms": [],
    "m_Precision": 0,
    "m_PreviewExpanded": true,
    "m_DismissedVersion": 0,
    "m_PreviewMode": 0,
    "m_CustomColors": {
        "m_SerializableColors": []
    },
    "m_UserDefinedCutout": 0.0,
    "m_UserDefinedEdgeColor": {
        "x": 0.0,
        "y": 0.0,
        "z": 0.0,
        "w": 0.0
    }
}


ShaderGraphBody_End*/
