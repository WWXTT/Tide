// 效果发动·卡牌本体高亮（2026-12-13 用户定案：效果发动参考游戏王——卡牌本体高亮、放大 5%、上浮；
// 透明卡框 BattleActivateGlass 从卡的边框出发放大上浮，像棱镜一样折射卡本体的发光）。
//
// 叠在卡背面上的发光覆盖片：共用同一张「卡面圆角矩形有向距离场」的三种光形——贴边柔边线（_Line）/
// 由边向内衰减的亮化（_Fill）/由边向外衰减的溢光（_Outer）；_Prism 控制边线散出多少光谱色
// （卡面高亮材质基本用恒定冷白）。网格=内置 Quad（Pose 同 UnitCardPlate 的 Euler(90,0,0) 平贴朝上），
// uv 即卡面平面坐标；_Margin=四边外扩量（卡宽为单位）——溢光要画到卡面之外，Quad 须比卡大一圈，
// C# 建件时按同名属性放大（UnitCardPlate.EnsureGlow）。
// **排在几何队列（Geometry+50）**：与不透明物同批画完，赶在 URP 拷贝 Opaque Texture 之前——
// 透明卡框的玻璃折射采样到的就是「发着光的卡本体」；HDR 亮度同时交给后处理 Bloom。
// 比卡背（Geometry 2000）晚、又不写深度：不透明物按由近到远排序，靠队列而不是距离保证压在卡背之上。
// additive（Blend One One）：黑=不显示，淡入淡出只调亮度。
// 逐实例参数（透明度/强度/色相偏移）由 C# 经 MPB 写 _Alpha/_Intensity/_HueOffset。
Shader "Tide/BattleActivateGlow"
{
    Properties
    {
        _GlowColor ("Glow Color", Color) = (0.82, 0.95, 1, 1)
        _Prism ("Prism Amount", Range(0, 1)) = 1
        _WhiteCore ("Line White Core", Range(0, 1)) = 0.55
        _Aspect ("Card Aspect (H/W)", Float) = 1.488
        _Margin ("Outer Margin (card widths)", Range(0, 0.5)) = 0.14
        _Corner ("Corner Radius (card widths)", Range(0, 0.5)) = 0.07
        _Line ("Border Line Gain", Range(0, 4)) = 1.6
        _LineWidth ("Border Line Width", Range(0.005, 0.2)) = 0.028
        _Fill ("Inner Fill Gain", Range(0, 4)) = 0
        _FillRange ("Inner Fill Range", Range(0.02, 0.6)) = 0.24
        _Outer ("Outer Spill Gain", Range(0, 4)) = 0.5
        _OuterRange ("Outer Spill Range", Range(0.02, 0.6)) = 0.18
        _HueStart ("Spectrum Hue Start", Range(0, 1)) = 0.45
        _HueSpan ("Spectrum Hue Span", Range(0, 1)) = 0.5
        _Drift ("Hue Drift", Range(0, 1)) = 0.06
        _Alpha ("Alpha", Range(0, 1)) = 1
        _Intensity ("Intensity", Range(0, 8)) = 1.5
        _HueOffset ("Hue Offset", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry+50" // 几何队列：赶在 URP 拷贝 Opaque Texture 之前（透明卡框的玻璃折射要采到它），且晚于卡背（2000）
            "IgnoreProjector" = "True"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "ActivateCardGlow"

            Blend One One // additive
            ZWrite Off
            Cull Off     // 平贴朝上；双面免绕序坑

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlowColor;
                half _Prism;
                half _WhiteCore;
                half _Aspect;
                half _Margin;
                half _Corner;
                half _Line;
                half _LineWidth;
                half _Fill;
                half _FillRange;
                half _Outer;
                half _OuterRange;
                half _HueStart;
                half _HueSpan;
                half _Drift;
                half _Alpha;
                half _Intensity;
                half _HueOffset;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                return OUT;
            }

            // HSV→RGB（自含小函数并改名：本件只含 Core.hlsl，不带 Lighting.hlsl 的 Color.hlsl——
            // 将来若引入库头文件也不会与库里的 HsvToRgb 撞名）
            half3 ActivateHsvToRgb(half3 c)
            {
                half3 rgb = saturate(abs(frac(c.x + half3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
                return c.z * lerp(half3(1, 1, 1), rgb, c.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // uv(0..1) → 卡宽为单位的平面坐标 p：原点=卡心；Quad 比“卡面”大一圈，故先除回卡面尺寸
                float span = 1.0 + 2.0 * _Margin;
                float2 p = (IN.uv - 0.5) * float2(span, span * _Aspect);

                // 圆角矩形有向距离：卡内为负、卡外为正（半宽 0.5、半高 Aspect/2，单位=卡宽）
                float2 b = float2(0.5, 0.5 * _Aspect) - _Corner;
                float2 q = abs(p) - b;
                float sd = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - _Corner;

                // 三种光形：贴边柔边线 / 由边向内衰减的亮化 / 由边向外衰减的溢光
                float borderGlow = exp(-sd * sd / (_LineWidth * _LineWidth));
                float fill = exp(-max(-sd, 0.0) / _FillRange);
                float outer = exp(-max(sd, 0.0) / _OuterRange);
                float shape = _Line * borderGlow + _Fill * fill + _Outer * outer;

                // 棱镜色散：色相沿卡面横向铺开（左→右走一段光谱）并随时间缓慢漂移；线心留白、
                // 线翼散出光谱——白光过棱镜的样子
                float t = frac(saturate(p.x + 0.5) * 0.85 + saturate(p.y / _Aspect + 0.5) * 0.15
                               + _HueOffset + _Time.y * _Drift);
                half3 spectrum = ActivateHsvToRgb(half3(frac(_HueStart + t * _HueSpan), 0.7, 1.0));
                half3 prism = lerp(spectrum, _GlowColor.rgb, _WhiteCore * saturate(borderGlow));
                half3 col = lerp(_GlowColor.rgb, prism, _Prism);

                half a = saturate(shape) * _Alpha * _Intensity;
                return half4(col * a, a);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
