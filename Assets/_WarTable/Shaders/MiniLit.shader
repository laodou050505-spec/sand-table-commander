// 《将军沙盘》彩绘微缩模型着色器（URP）
//  - 12-08 战锤写实微缩涂装（_GrimMini = 1）：墨洗暗部 + GGX 粗糙度分级 + 屏幕空间曲率棱边磨损（WarTableGrim.hlsl，零额外采样）
//  - 12-08 _STONE_DETAIL（只给两座主堡）：MR 1:1 放大模式近看补细石纹，多读一张 1024 灰度图；不开的材质零额外采样
//  - 12-09 _Fade（默认 0 = 不透明）：草丛里有己方兵时 BushVeil 用 MaterialPropertyBlock 把那丛灌木网点镂空成半透明（不排序、不加 Pass，深度预通道同步镂空）
//  - P2 贴图本身带手绘明暗，这里只加柔和的整体受光：半兰伯特 + 柔和过渡，暗部偏冷灰，不死黑
//  - 哑光清漆的弱高光（_Gloss）、边缘光、顶点色（合并网格用）、自发光
//  - _TeamColor：底座色圈等需要队伍色的部分用顶点色 a 通道做遮罩
Shader "WarTable/MiniLit"
{
    Properties
    {
        _BaseMap ("贴图", 2D) = "white" {}
        _BaseColor ("颜色", Color) = (1,1,1,1)
        [Toggle] _UseVertexColor ("使用顶点色", Float) = 0
        _ShadowColor ("暗部色", Color) = (0.42,0.44,0.52,1)
        _ShadeSoft ("明暗过渡", Range(0.05,1)) = 0.55
        _Gloss ("清漆高光", Range(0,1)) = 0.12
        _GlossSize ("高光锐度", Range(4,128)) = 24
        _Cutoff ("透明裁切（0 = 不裁）", Range(0,1)) = 0
        _Sheen ("绒布光泽", Range(0,1)) = 0
        _SheenColor ("绒布光泽色", Color) = (1,0.92,0.97,1)
        _RimColor ("边缘光", Color) = (1,0.95,0.86,1)
        _RimPower ("边缘光宽度", Range(0.5,8)) = 3
        _RimStrength ("边缘光强度", Range(0,2)) = 0.15
        _Ambient ("环境光", Range(0,2)) = 0.45
        [HDR] _EmissionColor ("自发光", Color) = (0,0,0,1)
        _EmissionMap ("自发光遮罩", 2D) = "white" {}
        _Flash ("受击闪白", Range(0,1)) = 0
        _WorldTint ("世界色调（门后世界整体染色，如黄昏城堡）", Color) = (1,1,1,1)
        _Desat ("写实重涂：压饱和（只在写实画风下生效）", Range(0,1)) = 0
        _Alpha ("透明度(配合 Fade)", Range(0,1)) = 1
        _Fade ("网点镂空（0 = 不透明；草丛透出己方兵）", Range(0,1)) = 0
        [Toggle(_STONE_DETAIL)] _StoneDetail ("石纹细节（只给主堡：放大模式近看）", Float) = 0
        [NoScaleOffset] _DetailMap ("石纹细节图（线性灰度，均值 0.5）", 2D) = "gray" {}
        _DetailScale ("石纹平铺（每个贴图 UV 单位多少格）", Float) = 8
        _DetailStrength ("石纹强度", Range(0,1)) = 0.5
        _HazeColor ("景深雾颜色", Color) = (1,0.93,0.9,1)
        _HazeStart ("景深雾起点(米)", Float) = 4
        _HazeEnd ("景深雾终点(米)", Float) = 16
        _HazeAmount ("景深雾强度", Range(0,1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("剔除", Float) = 2
        [IntRange] _StencilRef ("Stencil 值", Range(0,255)) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp ("Stencil 比较", Float) = 8
        [HideInInspector] _StencilReadMask ("Stencil ReadMask（门后世界 = 7：门洞 64|n 和玩具化覆盖 128|n 都通过）", Float) = 255
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
        TEXTURE2D(_DetailMap); SAMPLER(sampler_DetailMap);
        half4 _ToyGrade;       // 全局，不进材质 CBUFFER（x 边缘光 y 环境光 z 饱和度 w 亮度）
        half _ToyContrast;     // 全局贴图对比度（BoardLook）
        half _StylizedCartoon; // 全局欧美卡通微缩手办渲染开关（0=原版写实，1=欧美手涂卡通手办）
        half _DryBrushGlobal;  // 全局朝上棱角干扫高光强度
        #include "WarTableGrim.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _ShadowColor, _SheenColor, _RimColor, _EmissionColor, _HazeColor, _WorldTint;
            float _HazeStart, _HazeEnd, _HazeAmount, _DetailScale;
            half _StoneDetail, _DetailStrength, _Fade;
            half _Cutoff, _UseVertexColor, _ShadeSoft, _Gloss, _GlossSize, _Sheen, _RimPower, _RimStrength, _Ambient, _Flash, _Alpha, _Desat;
            half _Cull, _StencilRef, _StencilComp, _StencilReadMask;
        CBUFFER_END
        // 4×4 Bayer 网点阈值（屏幕像素）：clip(阈值 - _Fade) → 去掉 _Fade 比例的像素
        half WTBayer4(float2 px)
        {
            const half m[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            uint2 q = (uint2)px & 3u;
            return (m[q.y * 4u + q.x] + 0.5h) * (1.0h / 16.0h);
        }
        ENDHLSL

        Pass
        {
            Name "ToyForward"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]
            Stencil { Ref [_StencilRef] ReadMask [_StencilReadMask] Comp [_StencilComp] }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _STONE_DETAIL
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "WarTableFogOfWar.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; float3 normalWS : TEXCOORD2;
                half4 color : TEXCOORD3; half fog : TEXCOORD4; half localY : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_TRANSFER_INSTANCE_ID(v, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.localY = v.positionOS.y;
                half4 vc = v.color;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                vc.rgb = SRGBToLinear(vc.rgb);      // 顶点色按 sRGB 写入，线性空间里要先转换，否则粉彩发白
                #endif
                o.color = lerp(half4(1,1,1,1), vc, _UseVertexColor);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half4 tex = baseTex * _BaseColor * i.color;
                half gm = saturate(_GrimMini);
                // 写实重涂：原卡通高饱和件（树冠、屋顶、灌木、帐篷）按材质压饱和，再交给墨洗与侧光
                half texL = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));
                tex.rgb = lerp(tex.rgb, texL.xxx, _Desat * gm);
                // 贴图对比度（全局，BoardLook 设置）：彩绘模型的明暗笔触更清楚
                half tc = _ToyContrast > 0 ? _ToyContrast : 1;
                tex.rgb = saturate((tex.rgb - 0.42) * tc + 0.42);
                #if defined(_STONE_DETAIL)
                // 细石纹：贴图 UV × 倍数平铺（P2 主堡 UV 密度各处一致 ±10%；运行时合批不改 UV）。远处 mip 平均成 0.5 → 颜色不变，只在近看时出颗粒
                // 只落在石头上：按贴图原色的相对彩度 / 偏蓝程度排除金徽、红布（彩度高）与藏青旗布、石板尖顶（偏蓝）
                half bMx = max(baseTex.r, max(baseTex.g, baseTex.b));
                half bInv = 1.0h / max(bMx, 0.02h);
                half relC = (bMx - min(baseTex.r, min(baseTex.g, baseTex.b))) * bInv;
                half stoneW = (1.0h - smoothstep(0.22h, 0.40h, relC)) * (1.0h - smoothstep(0.04h, 0.12h, (baseTex.b - baseTex.r) * bInv));
                half sd = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, i.uv * _DetailScale).r;
                tex.rgb *= 1.0h + (sd - 0.5h) * 2.0h * _DetailStrength * stoneW;
                #endif
                #if defined(_ALPHATEST_ON)
                if (_Cutoff > 0) clip(tex.a - _Cutoff);
                #endif
                if (_Fade > 0.001h) clip(WTBayer4(i.positionCS.xy) - _Fade);
                float3 n = normalize(i.normalWS) * (facing > 0 ? 1 : -1);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlRaw = dot(n, main.direction);
                half wrap = saturate(ndlRaw * 0.5 + 0.5);
                half sc = saturate(_StylizedCartoon);
                // 欧美卡通手办模式：更利落明快的双色 Ramp，亮部偏暖阳，暗部偏清透冷紫蓝
                half softLit = smoothstep(0.5 - _ShadeSoft * 0.5, 0.5 + _ShadeSoft * 0.5, wrap);
                half toonLit = smoothstep(0.36, 0.62, wrap);
                // 写实微缩：近似兰伯特（轻微包裹），侧斜主光下背光面真正沉下去，投影更实
                half grimLit = saturate((ndlRaw + 0.1h) * 0.91h);
                half shadowFloor = lerp(lerp(0.2, 0.34, sc), 0.12h, gm);
                half lit = lerp(lerp(softLit, toonLit, sc), grimLit, gm) * lerp(shadowFloor, 1.0, main.shadowAttenuation);
                half3 shCol = lerp(_ShadowColor.rgb, max(_ShadowColor.rgb, half3(0.36, 0.41, 0.60)), sc * 0.72);
                shCol = lerp(shCol, _GrimWash.rgb, gm);                       // 暗部：墨洗炭灰褐，不再是糖果紫
                half3 warmHi = lerp(half3(1.0, 1.0, 1.0), half3(1.06, 1.01, 0.92), sc * (1.0h - gm));
                // 金属 / 粗糙度分级（按材质 _Gloss：黄铜铁件 ≈ 0.45+ 是金属，石木布 ≈ 0.15 哑光）
                half metal = smoothstep(0.36h, 0.66h, _Gloss) * gm;
                half rough = lerp(0.9h, 0.36h, saturate(_Gloss * 1.35h));
                half wash = lerp(1.0h, GrimWashAO(texL), gm);
                half3 alb = tex.rgb * (1.0h - metal * 0.45h);                  // 金属的漫反射本来就暗，亮的是高光
                half3 tint = lerp(shCol, warmHi, lit);
                half3 col = alb * tint * main.color * wash;

                // 欧美手办立体明暗渐变（头肩略提亮、脚底稳重）
                half miniGrad = lerp(0.90, 1.12, saturate(i.localY * 0.5 + 0.5));
                col *= lerp(1.0, miniGrad, sc * 0.75 * (1.0h - gm));

                // 高光：卡通 = 清漆 Blinn；写实 = GGX（粗糙度分级，非金属 F0 0.04，金属 F0 取固有色）
                half spec = 0;
                if (_Gloss > 0.001h)
                {
                    float3 h = normalize(main.direction + v);
                    spec = pow(saturate(dot(n, h)), _GlossSize) * _Gloss * (0.4 + 0.6 * main.shadowAttenuation);
                }
                half3 specCol = main.color * spec * (1.0h - gm);
                if (gm > 0.001h)
                {
                    half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), tex.rgb, metal);
                    specCol += main.color * f0 * GrimSpec(n, main.direction, v, rough) * saturate(ndlRaw) * main.shadowAttenuation * 0.4h * gm;
                }
                half dryK = _DryBrushGlobal > 0 ? _DryBrushGlobal : 0.20;
                half upDry = pow(saturate(n.y), 2.4) * dryK * sc * (0.45 + 0.55 * lit);
                col += specCol + half3(1.0, 0.96, 0.88) * upDry * tex.rgb;

                // 写实：屏幕空间曲率 → 凸棱干扫磨损（石料提亮一档、金属冷白），凹槽墨洗沉积
                if (gm > 0.001h)
                {
                    half curv = GrimCurvature(n, ddx(i.positionWS), ddy(i.positionWS));
                    half edge = saturate(curv) * _GrimEdgeWear * lerp(0.45h, 1.0h, metal) * gm;
                    half3 edgeCol = lerp(tex.rgb * 0.7h + 0.16h, half3(0.80h, 0.82h, 0.85h), metal);
                    col = col * (1.0h - saturate(-curv) * 0.45h * gm) + edgeCol * edge * (0.3h + 0.7h * lit) * main.color;
                }

                #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
                for (uint li = 0; li < count; li++)
                {
                    Light l = GetAdditionalLight(li, i.positionWS);
                    half d = saturate(dot(n, l.direction) * 0.5 + 0.5);
                    col += tex.rgb * l.color * d * l.distanceAttenuation;
                }
                #endif

                half4 g = _ToyGrade.w > 0 ? _ToyGrade : half4(1, 1, 1, 1);   // 全局画面调色（BoardLook）：x 边缘光 y 环境光 z 饱和度 w 亮度
                col += tex.rgb * SampleSH(n) * _Ambient * g.y * wash;

                half fres = 1.0 - saturate(dot(n, v));
                // 绒布：掠射角泛起柔光
                if (_Sheen > 0.001h) col += _SheenColor.rgb * pow(fres, 3.0) * _Sheen * 0.25;
                // 边缘光（卡通模式偏上半球轮廓光；写实模式收成冷灰细轮廓，只负责把剪影从客厅背景里分出来）
                half rimDir = lerp(1.0, 0.35 + 0.65 * saturate(n.y * 0.5 + 0.5), sc);
                half3 rimCol = lerp(_RimColor.rgb, half3(0.62h, 0.66h, 0.72h), gm);
                col += rimCol * pow(fres, _RimPower) * _RimStrength * g.x * rimDir;
                half luma = dot(col, half3(0.3, 0.59, 0.11));
                col = max(0, lerp(luma.xxx, col, g.z)) * g.w;
                // 自发光与受击暖金闪白
                col *= _WorldTint.rgb;                // 世界染色只压受光部分，自发光（窗灯、彩灯）不受影响
                if (max(_EmissionColor.r, max(_EmissionColor.g, _EmissionColor.b)) > 0.001h)
                    col += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                col = lerp(col, lerp(1.0.xxx, half3(1.0, 0.95, 0.82), sc), _Flash);
                // 景深雾：门后世界越远越朦胧（雪景球般的空气感）
                if (_HazeAmount > 0.001h)
                {
                    float dist = distance(GetCameraPositionWS(), i.positionWS);
                    col = lerp(col, _HazeColor.rgb, saturate((dist - _HazeStart) / max(_HazeEnd - _HazeStart, 0.01)) * _HazeAmount);
                }
                col = ApplyWarTableFogOfWar(col, i.positionWS, 0.0h);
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
            Stencil { Ref [_StencilRef] ReadMask [_StencilReadMask] Comp [_StencilComp] }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct A { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v) { V o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half4 frag(V i) : SV_Target { if (_Fade > 0.001h) clip(WTBayer4(i.positionCS.xy) - _Fade); return 0; }
            ENDHLSL
        }
    }
}
