// 效果发动·透明卡框的玻璃折射（2026-12-13 用户定案：效果发动参考游戏王——透明卡框从卡的边框出发、
// 放大 20%、上浮更高，像棱镜一样折射卡本体的发光）。与手牌消散那边的 2D 版「透明边框（伪高光）」
// 区分：本件=真 3D 的框，有厚度，真玻璃折射。
//
// 真 3D：网格=沿卡边框扫掠的半椭圆截面玻璃轨（有厚度、法线连续，BattleFieldView.ActivateFx 程序生成）。
// 真折射：视线进入玻璃（refract，eta=1/IOR）在体内走 _Thickness 后的出射点投回屏幕，采样身后的
// 不透明画面（_CameraOpaqueTexture——需 URP 资产开 Opaque Texture）；R/G/B 各用一套折射率
// （_Dispersion）= 棱镜色散。卡牌本体的高亮覆盖片（BattleActivateGlow）排在几何队列，已在 Opaque
// Texture 里——卡框折射到的就是发着光的卡本体。
// 真高光：法线 × 主光方向的 Blinn-Phong 高光（无主光回落 _FallbackLightDir）；边缘=菲涅耳 +
// 沿边框铺开的光谱色（棱镜反光）。
// 透明混合（SrcAlpha/OneMinusSrcAlpha）：卡框把身后画面换成折射后的样子。
// 逐实例参数（淡入淡出/脉动/色相偏移）由 C# 经 MPB 写 _Alpha/_Intensity/_HueOffset；
// _HasSceneColor=0（Opaque Texture 未开）时折射退成染色玻璃，不出黑块。
//
// **单 pass，先背后正靠两个材质（2026-12-13 像素普查实证）**：本管线（URP17 fork）对不带 LightMode 的
// 多 pass shader 只画第一个 pass——最初「背面 pass + 正面 pass」的写法实测只出背面细边（正面 14871 像素
// 整片不画）。现为单 pass，剔除模式/面增益做成材质属性（_Cull/_FaceGain）：C# 把同一份三角形铺成两个
// 子网格，配两个材质——BattleActivateGlass_Back_Mat（Cull Front=只画背面，_FaceGain 0.45 压暗，队列
// Transparent+58）在前、BattleActivateGlass_Mat（Cull Back=只画正面，队列 Transparent+60）在后：
// 穿过玻璃看到的远侧壁先画、被近侧表面半透明盖住=实心玻璃观感。
Shader "Tide/BattleActivateGlass"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull (Front = back faces, Back = front faces)", Float) = 2
        _FaceGain ("Face Gain", Range(0, 1)) = 1
        _TintColor ("Glass Tint", Color) = (0.86, 0.95, 1, 1)
        _ThroughAlpha ("Through Alpha", Range(0, 1)) = 0.85
        _IOR ("Index of Refraction", Range(1.01, 2.5)) = 1.5
        _Dispersion ("Dispersion", Range(0, 0.3)) = 0.06
        _Thickness ("Optical Thickness (world)", Range(0.001, 0.5)) = 0.05
        _F0 ("Fresnel F0", Range(0, 0.2)) = 0.04
        _FresnelPow ("Rim Power", Range(0.5, 8)) = 3
        _FresnelGain ("Rim Gain", Range(0, 8)) = 2.2
        _Saturation ("Spectrum Saturation", Range(0, 1)) = 0.65
        _SpecPow ("Specular Power", Range(8, 1024)) = 180
        _SpecGain ("Specular Gain", Range(0, 16)) = 3
        _HueStart ("Spectrum Hue Start", Range(0, 1)) = 0.45
        _HueSpan ("Spectrum Hue Span", Range(0, 1)) = 0.5
        _Drift ("Hue Drift", Range(0, 1)) = 0.05
        _HasSceneColor ("Scene Color Available", Range(0, 1)) = 1
        _FallbackLightDir ("Fallback Light Dir (world)", Vector) = (0.3, 0.85, -0.45)
        _Alpha ("Alpha", Range(0, 1)) = 1
        _Intensity ("Intensity", Range(0, 8)) = 1
        _HueOffset ("Hue Offset", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+60" // 正面材质缺省队列；背面材质在资产里改到 Transparent+58（先画），且晚于地格描边环（+50）
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half _FaceGain;
            half4 _TintColor;
            half _ThroughAlpha;
            half _IOR;
            half _Dispersion;
            half _Thickness;
            half _F0;
            half _FresnelPow;
            half _FresnelGain;
            half _Saturation;
            half _SpecPow;
            half _SpecGain;
            half _HueStart;
            half _HueSpan;
            half _Drift;
            half _HasSceneColor;
            float4 _FallbackLightDir;
            half _Alpha;
            half _Intensity;
            half _HueOffset;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0; // x=沿边框周向 0..1（光谱铺开用），y=截面位置
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD1;
            float3 normalWS : TEXCOORD2;
            float2 uv : TEXCOORD0;
        };

        Varyings vert(Attributes IN)
        {
            Varyings OUT;
            OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
            OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
            OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
            OUT.uv = IN.uv;
            return OUT;
        }

        // HSV→RGB 用 SRP 核心库的 HsvToRgb（Color.hlsl，经 Lighting.hlsl 带入——勿再自定义同名函数）

        // 折射采样（单通道）：入射视线在玻璃内走 _Thickness 后的出射点投回屏幕，采样身后的不透明画面，
        // 取**本通道自己**的颜色——R/G/B 各用一套折射率调三次=分色散（2026-12-13 修：旧版三通道都取 .r）。
        // 屏幕 UV 口径（2026-12-13 整屏 dump 实证）：锚点=片元自身像素经库函数 GetNormalizedScreenSpaceUV
        //（采样相机贴图的标准入口，平台/渲染目标的翻转由它处理），出射点只叠加「裁剪空间 NDC 差 × 0.5」——
        // 该差值只由视口变换决定，与 RT/屏幕无关。**不可**把 NDC 换算成 0..1 后直接过 TransformNormalizedScreenUV：
        // 那一步是给「片元像素坐标」用的（含按平台的一次 y 翻转），套在 NDC 上=上下镜像采样（实测两口径
        // 38 万像素不同：近端卡框采到远端色块）。
        half RefractChannel(float2 anchorUv, float2 ndcEntry, float3 posWS, float3 incident, float3 N, half ior, int channel)
        {
            float3 dir = refract(incident, N, rcp(ior));
            float4 cs = TransformWorldToHClip(posWS + dir * _Thickness);
            float2 uv = anchorUv + (cs.xy / cs.w - ndcEntry) * 0.5;
            float3 scene = SampleSceneColor(uv);
            return channel == 0 ? scene.r : (channel == 1 ? scene.g : scene.b);
        }

        half4 Shade(Varyings IN)
        {
            float3 incident = GetWorldSpaceNormalizeViewDir(IN.positionWS); // 相机→片元的视线传播方向
            float3 N = normalize(IN.normalWS);
            if (dot(N, incident) > 0.0) N = -N; // 法线翻向观察侧（背面材质画的是远侧壁，法线背对相机）
            float3 V = -incident;

            // 折射 + 分色散：R/G/B 各一套折射率——棱镜把身后的光散成彩虹边
            float2 anchorUv = GetNormalizedScreenSpaceUV(IN.positionCS);
            float4 csEntry = TransformWorldToHClip(IN.positionWS);
            float2 ndcEntry = csEntry.xy / csEntry.w;
            half3 through;
            through.r = RefractChannel(anchorUv, ndcEntry, IN.positionWS, incident, N, _IOR * (1.0 - _Dispersion), 0);
            through.g = RefractChannel(anchorUv, ndcEntry, IN.positionWS, incident, N, _IOR, 1);
            through.b = RefractChannel(anchorUv, ndcEntry, IN.positionWS, incident, N, _IOR * (1.0 + _Dispersion), 2);
            through = lerp(_TintColor.rgb, through, _HasSceneColor);

            // 菲涅耳 + 沿边框铺开的光谱边缘（棱镜反光）
            half ndv = saturate(dot(N, V));
            half fresnel = _F0 + (1.0 - _F0) * pow(1.0 - ndv, 5.0);
            half rim = pow(1.0 - ndv, _FresnelPow) * _FresnelGain * _Intensity;
            float hue = frac(_HueStart + IN.uv.x * _HueSpan + _HueOffset + _Time.y * _Drift);
            half3 spectrum = HsvToRgb(half3(hue, _Saturation, 1.0));

            // 真高光：主光方向 × 法线（场景无主光=回落方向）
            Light mainLight = GetMainLight();
            float3 L = dot(mainLight.color, mainLight.color) > 1e-6
                ? mainLight.direction
                : normalize(_FallbackLightDir.xyz);
            half spec = pow(saturate(dot(N, normalize(L + V))), _SpecPow) * _SpecGain * _Intensity;

            half3 col = through * (1.0 - fresnel) + spectrum * rim + mainLight.color * spec;
            half alpha = saturate(lerp(_ThroughAlpha, 1.0, rim + spec));
            return half4(col, alpha * _Alpha * _FaceGain);
        }
        ENDHLSL

        Pass
        {
            Name "ActivateGlass"

            Cull [_Cull]
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag(Varyings IN) : SV_Target { return Shade(IN); }
            ENDHLSL
        }
    }

    Fallback Off
}
