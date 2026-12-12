// 可发动手牌卡的边缘光（2026-12-13 炉石式重做）。前一版「雾光」（SynergyUI/FogEdgeGlow）挂靠的
// Flowing 节点自 2026-11-01 起已不在 AHandCard 预制体内，整段静默失效——本次随节点重烘焙一并换 shader。
// 骨架沿用 uGUI 约束（_MainTex 硬约束 / UnityUI 裁剪 / ZTest 接 uGUI）。
// 视觉（炉石可出牌绿光）= 圆角矩形卡缘上的加法光，四层叠加：
//   ① 亮边线：紧贴卡缘外侧的细亮线（SDF + fwidth 抗锯齿，卡面缩放/CanvasScaler 免疫）+ 线周小辉光；
//   ② 外晕：自卡缘向外指数衰减，外扩距离随「向上平流的噪声」伸缩=火苗长短不一地窜动；
//   ③ 内缘光：卡缘内侧压在卡框上的一圈薄光（本层画在卡面之上、btn 之下——卡框跟着亮）；
//   ④ 呼吸：逐卡 _Seed 错相的缓慢明暗。武装态（_Armed=1，分支金圈）基色换 _ArmedColor，并叠
//      「沿边框绕行的亮头+拖尾」（炉石金圈高光）。
// 动画全在 shader 内 _Time 自驱；C# 只缓动 _Fade 淡入淡出、按可用性/武装写 _Armed。
// 几何（均为手牌根本地 px，C# 绑定时按预制体实值写入）：_CardHalf=卡面半尺寸、_QuadSize=光层画布
// 尺寸；到画布边前 9px 起归零（光晕不被矩形切口截断）。噪声=Assets/Art/UI/HandCardFxNoise.png
// （R 软团 / B 细粒，Repeat 平铺）。零变体（无 multi_compile/shader_feature）——art 包 shader 变体剥离口径。
Shader "SynergyUI/HandCardGlow"
{
    Properties
    {
        // uGUI 硬约束：CanvasRenderer 克隆 UI 材质时按 _MainTex 找贴图——缺此属性即报
        // "doesn't have a texture property '_MainTex'"；纯 shader 绘制用默认白图即可（乘法无害）。
        _MainTex ("Sprite Texture", 2D) = "white" {}
        _NoiseTex ("Fx Noise (R=soft, B=grain, repeat)", 2D) = "gray" {}
        _Color ("Glow Color", Color) = (0.35, 1.0, 0.45, 1)
        _ArmedColor ("Armed Glow Color", Color) = (1.0, 0.76, 0.22, 1)
        _Armed ("Armed (1=gold + swirl)", Range(0, 1)) = 0
        _CardHalf ("Card Half Size (px)", Vector) = (108, 194.4, 0, 0)
        _QuadSize ("Quad Size (px)", Vector) = (276, 448.8, 0, 0)
        _CornerRadius ("Corner Radius (px)", Float) = 18
        _Falloff ("Outer Falloff (px)", Float) = 9
        _OuterStrength ("Outer Strength", Float) = 0.85
        _RimOffset ("Rim Offset (px)", Float) = 1.5
        _RimWidth ("Rim Width (px)", Float) = 2.4
        _InnerWidth ("Inner Rim Width (px)", Float) = 7
        _InnerStrength ("Inner Rim Strength", Float) = 0.45
        _FlameScale ("Flame Noise Period (px)", Float) = 110
        _FlameAmount ("Flame Amount", Range(0, 1)) = 0.7
        _FlameSpeed ("Flame Rise Speed (px/s)", Float) = 26
        _PulseSpeed ("Pulse Speed (rad/s)", Float) = 2.6
        _PulseAmount ("Pulse Amount", Range(0, 1)) = 0.35
        _SwirlSpeed ("Swirl Speed (rad/s)", Float) = 2.4
        _SwirlSharpness ("Swirl Sharpness", Float) = 14
        _Intensity ("Intensity", Float) = 1.3
        _Seed ("Seed", Float) = 0
        _Fade ("Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "IgnoreProjector"="True" "RenderType"="Transparent" "PreviewType"="Plane" "CanUseSpriteAtlas"="True" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha One // 加法混合：光叠亮底下的画面/卡框

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            fixed4 _Color, _ArmedColor;
            float4 _CardHalf, _QuadSize;
            float _Armed, _CornerRadius, _Falloff, _OuterStrength, _RimOffset, _RimWidth, _InnerWidth, _InnerStrength;
            float _FlameScale, _FlameAmount, _FlameSpeed, _PulseSpeed, _PulseAmount, _SwirlSpeed, _SwirlSharpness;
            float _Intensity, _Seed, _Fade;
            sampler2D _MainTex;
            sampler2D _NoiseTex;
            float4 _ClipRect;

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 localPos : TEXCOORD1;    // 画布本地 px（原点=画布中心=卡面中心）
                float4 worldPosition : TEXCOORD2;
            };

            v2f vert(appdata_t v)
            {
                v2f o;
                o.worldPosition = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                o.localPos = (v.texcoord - 0.5) * _QuadSize.xy;
                o.color = v.color;
                return o;
            }

            // 圆角矩形有符号距离（p 相对中心；b=半尺寸；r=圆角）
            float sdRoundRect(float2 p, float2 b, float r)
            {
                float2 q = abs(p) - b + r;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.localPos;
                float d = sdRoundRect(p, _CardHalf.xy, _CornerRadius);
                float aa = fwidth(d) + 1e-4;         // SDF 一屏幕像素对应的本地 px

                // 噪声：R=软团（火苗） B=细粒（闪烁），整体向上平流（采样 y 随时间减=图样上移）
                float t = _Time.y;
                float2 np = float2(p.x, p.y - t * _FlameSpeed) / _FlameScale + _Seed * float2(0.37, 0.61);
                float n = saturate(tex2D(_NoiseTex, np).r * 0.7
                                 + tex2D(_NoiseTex, np * 2.3 + float2(t * 0.07, -t * 0.11)).b * 0.3);

                // ② 外晕：只画在卡缘外侧（卡面内部归零——exp(-max(d,0)) 在 d<0 恒为 1，不掩会糊亮整张卡），
                //    向外指数衰减，外扩距离随噪声伸缩；到画布边前归零（按各轴「超出卡缘的距离」算窗，
                //    不是按离卡心距离——后者会把离卡心 > 边距 的卡缘外侧整段抹掉）
                float reach = _Falloff * lerp(1.0, 0.45 + 1.1 * n, _FlameAmount);
                float outer = exp(-max(d, 0.0) / reach) * smoothstep(-aa, aa, d);
                float2 margin = max(0.5 * _QuadSize.xy - _CardHalf.xy, 1.0);
                float2 beyond = abs(p) - _CardHalf.xy;
                float2 edgeFade = 1.0 - smoothstep(margin - 9.0, margin - 2.0, beyond);
                outer *= edgeFade.x * edgeFade.y;

                // ① 亮边线：以 d=_RimOffset 为心的细带 + 线周小辉光
                float rimD = abs(d - _RimOffset) - _RimWidth * 0.5;
                float rim = 1.0 - smoothstep(0.0, aa * 1.5, rimD);
                float rimSoft = exp(-max(rimD, 0.0) / 3.0);

                // ③ 内缘光：卡缘内侧 [-_InnerWidth, 0] 的一圈薄光（略随噪声断续）
                float inner = smoothstep(-_InnerWidth, -aa, d) * (1.0 - smoothstep(-aa, aa, d));
                inner *= lerp(1.0, 0.6 + 0.8 * n, _FlameAmount * 0.5);

                // ④ 武装态游光：按卡面宽高归一的周角；亮头=锐峰，一侧拖尾=钝峰（1e-5 防圆心 atan2(0,0)）
                float ang = atan2(p.y / max(_CardHalf.y, 1.0), p.x / max(_CardHalf.x, 1.0) + 1e-5)
                          - t * _SwirlSpeed + _Seed;
                float sw = 0.5 + 0.5 * cos(ang);
                float sharp = lerp(_SwirlSharpness * 0.35, _SwirlSharpness, step(0.0, sin(ang)));
                float swirl = pow(sw, sharp) * _Armed;

                // 呼吸：[1 - _PulseAmount, 1]
                float pulse = 1.0 - _PulseAmount * 0.5 * (1.0 - sin(t * _PulseSpeed + _Seed * 1.3));

                float E = (outer * _OuterStrength + rim * (1.0 + rimSoft) + inner * _InnerStrength)
                        * (1.0 + swirl * 1.2);
                float3 base = lerp(_Color.rgb, _ArmedColor.rgb, _Armed);
                float core = saturate(rim * 0.6 + swirl * 0.5);    // 白热核：边线/游光亮头偏白
                float3 rgb = lerp(base, float3(1.0, 1.0, 1.0), core * 0.7);

                fixed4 tex = tex2D(_MainTex, i.uv); // 默认白图——颜色全由参数驱动
                fixed4 col;
                col.rgb = rgb * _Intensity * i.color.rgb * tex.rgb;
                col.a = saturate(E * pulse * _Fade * _Color.a * i.color.a * tex.a);

                clip(UnityGet2DClipping(i.worldPosition.xy, _ClipRect) - 0.001);
                return col;
            }
            ENDCG
        }
    }
}
