// 欧美风格化奇幻微缩手办着色器（URP + PICO Single-Pass Stereo）
// 对标《Clash Royale》《Warcraft》《Demeo》手涂桌游树脂手办质感：
//  - 兼容 WarTable/MiniLit 全部基础材质属性，支持无缝切换；
//  - 新增：自上而下明暗立体渐变（头肩亮、脚底压实）+ 风格化双色 Ramp 阴影 + 干扫棱角高光 + 清晰 Rim 轮廓光 + 受击闪白。
Shader "WarTable/StylizedMini"
{
    Properties
    {
        _BaseMap ("贴图", 2D) = "white" {}
        _BaseColor ("颜色", Color) = (1,1,1,1)
        [Toggle] _UseVertexColor ("使用顶点色", Float) = 0
        _ShadowColor ("暗部环境色（冷紫蓝）", Color) = (0.34, 0.37, 0.54, 1)
        _WarmLightTint ("亮部暖阳染色", Color) = (1.04, 1.00, 0.93, 1)
        _RampThreshold ("阴影切分阈值", Range(0.1, 0.9)) = 0.48
        _RampSmooth ("阴影过渡柔度", Range(0.02, 0.6)) = 0.22
        _Gloss ("手办清漆高光", Range(0, 1)) = 0.20
        _GlossSize ("高光锐度", Range(4, 128)) = 28
        _DryBrushColor ("干扫棱角高光色", Color) = (1.0, 0.96, 0.88, 1)
        _DryBrushStrength ("干扫高光强度", Range(0, 1)) = 0.18
        _GradLow ("脚底明暗倍率", Range(0.5, 1.0)) = 0.80
        _GradHigh ("头肩明暗倍率", Range(1.0, 1.4)) = 1.15
        _ModelHeight ("模型本地参考高度", Float) = 2.0
        _RimColor ("轮廓边缘光色", Color) = (0.95, 0.96, 1.0, 1)
        _RimPower ("边缘光锐度", Range(0.5, 8)) = 2.8
        _RimStrength ("边缘光强度", Range(0, 2)) = 0.32
        _Ambient ("环境补光", Range(0, 2)) = 0.52
        _Cutoff ("透明裁切", Range(0, 1)) = 0
        [HDR] _EmissionColor ("自发光", Color) = (0, 0, 0, 1)
        _EmissionMap ("自发光遮罩", 2D) = "white" {}
        _Flash ("受击闪白", Range(0, 1)) = 0
        _Alpha ("透明度", Range(0, 1)) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("剔除", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
        half4 _ToyGrade;
        half _ToyContrast;

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _ShadowColor, _WarmLightTint, _DryBrushColor, _RimColor, _EmissionColor;
            half _UseVertexColor, _RampThreshold, _RampSmooth, _Gloss, _GlossSize;
            half _DryBrushStrength, _GradLow, _GradHigh, _ModelHeight, _RimPower, _RimStrength, _Ambient;
            half _Cutoff, _Flash, _Alpha;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "StylizedForward"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                half4  color      : TEXCOORD3;
                half   localY     : TEXCOORD4;
                half   fog        : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.localY = v.positionOS.y;
                half4 vc = v.color;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                vc.rgb = SRGBToLinear(vc.rgb);
                #endif
                o.color = lerp(half4(1, 1, 1, 1), vc, _UseVertexColor);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor * i.color;
                half tc = _ToyContrast > 0 ? _ToyContrast : 1.05;
                tex.rgb = saturate((tex.rgb - 0.45) * tc + 0.45);
                if (_Cutoff > 0) clip(tex.a - _Cutoff);
                if (_Alpha < 0.99)
                {
                    uint2 bp = uint2(i.positionCS.xy) & 3u;
                    uint bx = bp.x ^ bp.y;
                    uint bd = ((bx & 1u) << 3) | ((bp.y & 1u) << 2) | (bx & 2u) | ((bp.y & 2u) >> 1);
                    clip(_Alpha - (bd + 0.5) * 0.0625);
                }

                float3 n = normalize(i.normalWS) * (facing > 0 ? 1.0 : -1.0);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));

                // 1. 风格化手涂 Ramp 阴影（暖阳亮面 + 柔和冷紫蓝暗面，杜绝脏黑）
                half ndl = dot(n, main.direction) * 0.5 + 0.5;
                half ramp = smoothstep(_RampThreshold - _RampSmooth * 0.5, _RampThreshold + _RampSmooth * 0.5, ndl);
                ramp *= lerp(0.32, 1.0, main.shadowAttenuation);
                half3 lightTone = lerp(_ShadowColor.rgb, _WarmLightTint.rgb, ramp);
                half3 col = tex.rgb * lightTone * main.color;

                // 2. 自上而下手办明暗渐变（头肩更亮、脚底沉稳）
                half gradK = saturate(i.localY / max(0.05, _ModelHeight));
                col *= lerp(_GradLow, _GradHigh, gradK);

                // 3. 柔和清漆高光 + 朝上棱角干扫（Dry-Brush 桌游手办涂装感）
                float3 h = normalize(main.direction + v);
                half spec = pow(saturate(dot(n, h)), _GlossSize) * _Gloss * (0.45 + 0.55 * ramp);
                half upBrush = pow(saturate(n.y), 2.5) * _DryBrushStrength * (0.5 + 0.5 * ramp);
                col += main.color * spec + _DryBrushColor.rgb * upBrush * tex.rgb;

                // 4. 环境球补光
                half4 g = _ToyGrade.w > 0 ? _ToyGrade : half4(1, 1, 1, 1);
                col += tex.rgb * SampleSH(n) * _Ambient * g.y;

                // 5. 清晰轮廓边缘光（在桌面和 MR 透视里让棋子剪影锐利跳脱）
                half fres = 1.0 - saturate(dot(n, v));
                half rimMask = pow(fres, _RimPower) * (0.45 + 0.55 * saturate(n.y * 0.5 + 0.5));
                col += _RimColor.rgb * rimMask * _RimStrength * g.x;

                // 全局饱和度/亮度微调
                half luma = dot(col, half3(0.3, 0.59, 0.11));
                col = max(0, lerp(luma.xxx, col, g.z)) * g.w;

                // 6. 自发光与受击闪白
                col += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                col = lerp(col, half3(1.0, 0.96, 0.88), _Flash);
                col = MixFog(col, i.fog);
                return half4(col, tex.a * _Alpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            float3 _LightDirection;
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; };
            V vert(A v)
            {
                V o; UNITY_SETUP_INSTANCE_ID(v);
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                float3 nw = TransformObjectToWorldNormal(v.normalOS);
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(ws, nw, _LightDirection));
                return o;
            }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct A { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v) { V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
