// 欧美写实与微缩手办兵种双态着色器（URP + PICO Single-Pass Stereo）
//  - 战锤写实物理模式（_GrimMini = 1）：
//    1) 全面剥离卡通黑描边与顶部白漆干扫，改用共享 GrimMicroBump（零额外贴图内存立体浮现甲片铆钉与衣褶）；
//    2) 基于 _MatMask 分区（钢 / 黄铜 / 皮肤 / 皮木 / 布）的能量守恒 PBR + 真实阴云战地 IBL 环境反射（GrimEnvIBL）；
//    3) 真实接地渐变、极克制轮廓光与片元级 ACES Filmic 色调映射，兼顾近距离 1:1 写实冲击力与 PICO 72Hz 帧率。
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
        _WorldTint ("世界色调（状态染色：潜行/破甲/定身）", Color) = (1, 1, 1, 1)
        _MetalBoost ("金属甲片高光增强", Range(0, 1.5)) = 0.65
        _MicroRelief ("微浮雕凹凸增强", Range(0, 1)) = 0.35
        _OutlineHint ("暗边描线压实", Range(0, 0.5)) = 0.14
        _Flash ("受击闪白", Range(0, 1)) = 0
        _Alpha ("透明度", Range(0, 1)) = 1
        _Desat ("写实重涂：压饱和（只在写实画风下生效）", Range(0, 1)) = 0
        [ToggleUI] _MatMask ("贴图 Alpha = 材质分区遮罩", Float) = 0
        [ToggleUI] _ClothMask ("贴图 Alpha 只用于布料染色（不改金属判定；现成皮肤用）", Float) = 0
        _ClothTint ("布料染色（专属皮肤；A = 强度，0 = 不染）", Color) = (1, 1, 1, 0)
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
        #include "WarTableGrim.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _ShadowColor, _WarmLightTint, _DryBrushColor, _RimColor, _EmissionColor, _WorldTint, _ClothTint;
            half _UseVertexColor, _RampThreshold, _RampSmooth, _Gloss, _GlossSize;
            half _DryBrushStrength, _GradLow, _GradHigh, _ModelHeight, _RimPower, _RimStrength, _Ambient;
            half _MetalBoost, _MicroRelief, _OutlineHint;
            half _Cutoff, _Flash, _Alpha, _Cull, _Desat, _MatMask, _ClothMask;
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
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "WarTableFogOfWar.hlsl"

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
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half gm = saturate(_GrimMini);
                half4 rawTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half4 tex = rawTex * _BaseColor * i.color;
                half useMask = step(0.5h, _MatMask);
                tex.a = lerp(tex.a, _BaseColor.a * i.color.a, useMask);
                half preL = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));
                // 专属皮肤：只染布料分区（遮罩 A ≥ 0.75），保留原贴图明暗；默认强度 0 = 完全不变
                // 12-16：现成皮肤只开 _ClothMask（布料分区可染色，钢区仍按色度判定、保持贴图画好的暗钢）
                half clothW = max(useMask, step(0.5h, _ClothMask)) * smoothstep(0.72h, 0.8h, rawTex.a) * _ClothTint.a;
                half tintL = max(dot(_ClothTint.rgb, half3(0.299h, 0.587h, 0.114h)), 0.05h);
                tex.rgb = lerp(tex.rgb, saturate(_ClothTint.rgb * (preL / tintL)), clothW);
                preL = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));
                tex.rgb = lerp(tex.rgb, preL.xxx, _Desat * gm);
                half tc = _ToyContrast > 0 ? _ToyContrast : 1.05;
                tex.rgb = saturate((tex.rgb - 0.45) * tc + 0.45);
                #if defined(_ALPHATEST_ON)
                if (_Cutoff > 0) clip(tex.a - _Cutoff);
                #endif

                float3 nGeo = normalize(i.normalWS) * (facing > 0 ? 1.0 : -1.0);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));

                // 0. 共用零带宽屏幕空间微浮雕法线扰动
                half texLuma = dot(rawTex.rgb, half3(0.299h, 0.587h, 0.114h));
                float3 n = GrimMicroBump(nGeo, i.positionWS, texLuma, _MicroRelief * lerp(1.0h, 0.72h, gm));

                // 区分金属（银钢、金饰、青铜）与非金属（皮肤/皮甲/布料）
                half maxC = max(tex.r, max(tex.g, tex.b));
                half minC = min(tex.r, min(tex.g, tex.b));
                half chroma = maxC - minC;
                half silverMask = (1.0 - smoothstep(0.06h, 0.20h, chroma)) * smoothstep(0.24h, 0.52h, texLuma);
                half goldMask = smoothstep(0.18h, 0.45h, chroma) * smoothstep(0.42h, 0.68h, tex.r) * smoothstep(0.28h, 0.55h, tex.g) * (1.0 - smoothstep(0.26h, 0.42h, tex.b));
                half metalMask = saturate(max(silverMask, goldMask) * _MetalBoost);
                half mA = rawTex.a;
                half steelW = 1.0h - smoothstep(0.08h, 0.18h, mA);
                half brassW = saturate(1.0h - abs(mA - 0.25h) * 8.0h);
                half rust = smoothstep(0.07h, 0.18h, chroma) * step(tex.b + 0.02h, tex.r) * steelW;
                half maskMetal = saturate(steelW * (1.0h - 0.55h * rust) + brassW);
                half nonMetalRough = mA < 0.75h ? lerp(0.58h, 0.68h, saturate((mA - 0.5h) * 4.0h)) : lerp(0.68h, 0.90h, saturate((mA - 0.75h) * 4.0h));
                goldMask = lerp(goldMask, brassW / max(maskMetal, 0.001h), useMask);
                metalMask = lerp(metalMask, maskMetal * saturate(0.28h + 0.62h * _MetalBoost), useMask);

                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));

                // 1. 主光受光（卡通保留阶梯明暗；写实物理分离直接暖日光与间接冷蓝天光）
                half ndlRaw = dot(n, main.direction);
                half ndl = ndlRaw * 0.5 + 0.5;
                half ramp = smoothstep(_RampThreshold - _RampSmooth * 0.5, _RampThreshold + _RampSmooth * 0.5, ndl) * lerp(0.32h, 1.0, main.shadowAttenuation);
                half3 metalShadow = _ShadowColor.rgb * half3(0.76, 0.80, 0.92);
                half3 shTint = lerp(_ShadowColor.rgb, metalShadow, metalMask * 0.7);
                half3 lightTone = lerp(shTint, _WarmLightTint.rgb, ramp);
                half wash = lerp(1.0h, GrimWashAO(texLuma), gm);

                half rough = lerp(lerp(0.86h, nonMetalRough, useMask), lerp(lerp(0.28h, 0.40h, goldMask), lerp(0.34h, 0.44h, goldMask) + rust * 0.32h, useMask), metalMask);
                half3 steelF0 = lerp(tex.rgb, half3(0.86h, 0.88h, 0.92h), 0.58h);
                half3 bronzeF0 = tex.rgb * half3(1.05h, 0.88h, 0.62h);
                half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), lerp(steelF0, bronzeF0, goldMask), metalMask);
                half ndv = saturate(dot(n, v));
                half3 F = GrimFresnelRoughness(ndv, f0, rough);
                half3 kD = lerp(1.0.xxx, (1.0.xxx - F) * (1.0h - metalMask * lerp(0.55h, 0.42h, useMask)), gm);
                half3 alb = tex.rgb * kD;
                half4 g = _ToyGrade.w > 0 ? _ToyGrade : half4(1, 1, 1, 1);
                half3 cartoonDiff = alb * lightTone * main.color * wash;
                half directVis = saturate((ndlRaw + 0.08h) * 0.92h) * main.shadowAttenuation;
                half3 grimDiff = alb * (main.color * directVis + SampleSH(n) * _Ambient * g.y * 1.22h + _GrimWash.rgb * lerp(0.22h, 0.14h, metalMask)) * wash;
                half3 col = lerp(cartoonDiff, grimDiff, gm);

                // 2. 写实自然接地渐变（取代生硬手办黑脚渐变）
                half gradK = saturate(i.localY / max(0.05, _ModelHeight));
                col *= lerp(lerp(_GradLow, _GradHigh, gradK), lerp(0.84h, 1.0h, smoothstep(0.0h, 0.72h, gradK)), gm);

                // 3. 高光与真实阴云战地 IBL 环境反射
                float3 h = normalize(main.direction + v);
                half ndh = saturate(dot(n, h));
                half baseSpec = _Gloss > 0.001h ? pow(ndh, _GlossSize) * _Gloss : 0;
                half metalSpec = pow(ndh, max(16.0h, _GlossSize * 1.45h)) * (0.28h + 0.42h * metalMask) * metalMask;
                half3 specTint = lerp(main.color, lerp(main.color, tex.rgb * 1.35h, 0.55h), metalMask);
                half specVal = (baseSpec + metalSpec) * (0.45h + 0.55h * ramp);
                half3 specCol = specTint * specVal * (1.0h - gm);
                float3 rVec = reflect(-v, n);
                half3 envRefl = 0;
                if (gm < 0.999h)
                {
                    half skyRef = smoothstep(-0.15h, 0.85h, rVec.y) * metalMask;
                    half3 skyEnvCol = lerp(half3(0.72, 0.84, 0.98), half3(1.0, 0.88, 0.62), goldMask);
                    envRefl += skyEnvCol * skyRef * tex.rgb * 0.42h * (1.0h - gm);
                }
                if (gm > 0.001h)
                {
                    specCol += main.color * f0 * GrimSpec(n, main.direction, v, rough) * saturate(ndlRaw) * main.shadowAttenuation * 0.38h * gm;
                    half envWeight = lerp(0.14h, 1.0h, metalMask);
                    envRefl += GrimEnvIBL(rVec, rough) * F * envWeight * wash * (0.45h + 0.55h * main.shadowAttenuation) * gm;
                }
                col += specCol + envRefl;

                // 卡通模式下保留干扫白边；写实模式下关闭假白漆，改由极微曲率凹槽压暗与边缘磨损接管
                half upBrush = pow(saturate(n.y), 2.5) * _DryBrushStrength * (0.5 + 0.5 * ramp) * (1.0h - gm);
                col += _DryBrushColor.rgb * upBrush * tex.rgb;

                #if !defined(SHADER_API_MOBILE)
                if (gm > 0.001h && _GrimEdgeWear > 0.001h)
                {
                    float3 dPdx = ddx(i.positionWS);
                    float3 dPdy = ddy(i.positionWS);
                    half curv = GrimCurvature(nGeo, dPdx, dPdy);
                    half edge = saturate(curv) * _GrimEdgeWear * lerp(0.35h, 1.0h, metalMask) * gm;
                    half3 edgeCol = lerp(tex.rgb * 0.65h + 0.14h, half3(0.84h, 0.86h, 0.90h), metalMask);
                    col = col * (1.0h - saturate(-curv) * 0.38h * gm) + edgeCol * edge * (0.3h + 0.7h * directVis) * main.color;
                }
                #endif

                // 4. 环境球补光（已并入 grimDiff，仅保留在卡通分支避免写实重复叠加）
                col += alb * SampleSH(n) * _Ambient * g.y * wash * (1.0h - gm);

                // 5. 卡通模式下保留微描边与较强轮廓光；写实模式关闭黑描边并将轮廓光大幅收敛
                half fres = 1.0 - saturate(dot(nGeo, v));
                col *= 1.0 - smoothstep(0.68h, 0.96h, fres) * _OutlineHint * (1.0 - metalMask * 0.5h) * (1.0h - gm);
                half rimMask = pow(fres, _RimPower) * (0.45 + 0.55 * saturate(n.y * 0.5 + 0.5));
                half3 rimCol = lerp(_RimColor.rgb, half3(0.62h, 0.70h, 0.80h), gm);
                col += rimCol * rimMask * (_RimStrength * lerp(1.0h, 0.28h, gm) + 0.08h * metalMask * lerp(1.0h, 0.42h, gm)) * g.x;

                half luma = dot(col, half3(0.3, 0.59, 0.11));
                col = max(0, lerp(luma.xxx, col, g.z)) * g.w;

                // 6. 状态世界染色 + 自发光 + 受击闪白 + 战雾 + ACES
                col *= _WorldTint.rgb;
                if (max(_EmissionColor.r, max(_EmissionColor.g, _EmissionColor.b)) > 0.001h)
                    col += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                col = lerp(col, half3(1.0, 0.95, 0.82), _Flash);
                col = ApplyWarTableFogOfWar(col, i.positionWS, 0.0h);
                col = MixFog(col, i.fog);
                col = GrimTonemapACES(col);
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
