// 《将军沙盘》彩绘与物理微缩模型着色器（URP + PICO Single-Pass Stereo）
//  - 战锤写实微缩模式（_GrimMini = 1）：
//    1) 支持真实 _BumpMap 切线法线贴图（_NORMALMAP），无贴图材质自动启用零带宽屏幕空间微凹凸（GrimMicroBump）；
//    2) 基于粗糙度分级（钢/青铜/铸铁 vs 石木布料）的真实 GGX 高光 + 能量守恒漫反射 + IBL 阴云战地环境反射（GrimEnvIBL）；
//    3) 墨洗暗槽沉积与克制曲率磨痕 + 片元级 ACES Filmic 色调映射（GrimTonemapACES，零额外 Pass 保 MR 透视）。
//  - 兼容：_Fade 4×4 Bayer 网点镂空、_STONE_DETAIL 主堡细石纹、_ALPHATEST_ON、_WorldTint 门后世界及 Stencil 掩码。
Shader "WarTable/MiniLit"
{
    Properties
    {
        _BaseMap ("贴图", 2D) = "white" {}
        _BaseColor ("颜色", Color) = (1,1,1,1)
        [Toggle(_NORMALMAP)] _UseNormalMap ("启用法线贴图", Float) = 0
        [NoScaleOffset] _BumpMap ("法线贴图", 2D) = "bump" {}
        _BumpScale ("法线强度", Range(0, 2)) = 1.0
        _MicroRelief ("无图微凹凸强度", Range(0, 1)) = 0.28
        [Toggle] _UseVertexColor ("使用顶点色", Float) = 0
        _ShadowColor ("暗部色", Color) = (0.42,0.44,0.52,1)
        _ShadeSoft ("明暗过渡", Range(0.05,1)) = 0.55
        _Gloss ("金属/高光权重", Range(0,1)) = 0.12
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
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
        TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);
        TEXTURE2D(_DetailMap); SAMPLER(sampler_DetailMap);
        half4 _ToyGrade;       // 全局，不进材质 CBUFFER（x 边缘光 y 环境光 z 饱和度 w 亮度）
        half _ToyContrast;     // 全局贴图对比度（BoardLook）
        half _StylizedCartoon; // 全局欧美卡通风格化手绘渲染开关（0=写实，1=欧美手涂卡通手办）
        half _DryBrushGlobal;  // 全局朝上棱角干扫高光强度
        #include "WarTableGrim.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor, _ShadowColor, _SheenColor, _RimColor, _EmissionColor, _HazeColor, _WorldTint;
            float _HazeStart, _HazeEnd, _HazeAmount, _DetailScale;
            half _StoneDetail, _DetailStrength, _Fade;
            half _BumpScale, _MicroRelief;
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
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local_fragment _STONE_DETAIL
            #pragma shader_feature_local_fragment _ _SIEGE_STONE _SIEGE_ROOF _SIEGE_WOOD
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "WarTableFogOfWar.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; float3 normalWS : TEXCOORD2;
                half4 color : TEXCOORD3; half fog : TEXCOORD4; half localY : TEXCOORD5;
                #if defined(_NORMALMAP)
                float4 tangentWS : TEXCOORD6;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_TRANSFER_INSTANCE_ID(v, o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                #if defined(_NORMALMAP)
                float3 tWS = TransformObjectToWorldDir(v.tangentOS.xyz, false);
                float tSign = v.tangentOS.w * GetOddNegativeScale();
                o.tangentWS = float4(tWS, tSign);
                #endif
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.localY = v.positionOS.y;
                half4 vc = v.color;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                vc.rgb = SRGBToLinear(vc.rgb);
                #endif
                o.color = lerp(half4(1,1,1,1), vc, _UseVertexColor);
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #if defined(_SIEGE_WOOD)
                // Orient walnut along the door boards and soften the grooves at distance.
                float plank = i.uv.x * 7;
                float edge = abs(frac(plank + .5) - .5);
                float aa = max(.015, fwidth(plank));
                float visible = 1 - smoothstep(.20, .65, aa);
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv.yx * float2(1, 1.8));
                float grain = frac(floor(plank) * .618 + .35);
                float groove = 1 - smoothstep(.018, .028 + aa, edge);
                float lip = 1 - smoothstep(.018, .045 + aa, abs(edge - .065));
                baseTex.rgb *= lerp(1, .84 + .34 * grain - .72 * groove + .19 * lip, visible);
                baseTex.rgb *= .73 + .27 * smoothstep(0,.23,i.uv.y);
                #elif defined(_SIEGE_ROOF)
                // Staggered overlapping courses. Reduce joint contrast as tiles approach a pixel.
                float2 tile = i.uv * float2(7, 5);
                float2 aa = max(fwidth(tile), .012);
                float visible = 1 - smoothstep(.22, .7, max(aa.x, aa.y));
                tile.x += .5 * fmod(floor(tile.y), 2);
                float2 f = frac(tile);
                float seed = frac(dot(floor(tile),float2(.618,.383)));
                float gap = 1 - smoothstep(.012,.03 + aa.x,min(f.x,1-f.x));
                float rim = 1 - smoothstep(.025,.062 + aa.y,f.y);
                float shade = smoothstep(.69,1,f.y);
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv * 2.7);
                baseTex.rgb *= lerp(1, 1.01 + .38 * (seed-.5) - .43*gap + .34*rim - .51*shade, visible);
                #else
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                #endif
                half4 tex = baseTex * _BaseColor * i.color;
                half gm = saturate(_GrimMini);
                half texL = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));
                tex.rgb = lerp(tex.rgb, texL.xxx, _Desat * gm);
                half tc = _ToyContrast > 0 ? _ToyContrast : 1;
                tex.rgb = saturate((tex.rgb - 0.42) * tc + 0.42);
                #if defined(_STONE_DETAIL)
                half bMx = max(baseTex.r, max(baseTex.g, baseTex.b));
                half bInv = 1.0h / max(bMx, 0.02h);
                half relC = (bMx - min(baseTex.r, min(baseTex.g, baseTex.b))) * bInv;
                half stoneW = (1.0h - smoothstep(0.22h, 0.40h, relC)) * (1.0h - smoothstep(0.04h, 0.12h, (baseTex.b - baseTex.r) * bInv));
                half sd = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, i.uv * _DetailScale).r;
                tex.rgb *= 1.0h + (sd - 0.5h) * 2.0h * _DetailStrength * stoneW;
                #endif
                #if defined(_SIEGE_STONE)
                // Board-relative foundations stay damp. Preserve the original stone normal map.
                float2 stainUV = i.uv * float2(.33, .53);
                half stain = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, stainUV).r;
                half grit = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, i.uv * 3.25).r;
                half damp = 1 - smoothstep(-.025, -.006, i.localY + .042 * (stain-.5) + .009 * (grit-.5));
                tex.rgb *= 1 + .48 * (grit-.5) + .68 * (stain-.5);
                tex.rgb *= lerp(half3(1,1,1), half3(.53,.66,.38), damp);
                #endif
                #if defined(_ALPHATEST_ON)
                if (_Cutoff > 0) clip(tex.a - _Cutoff);
                #endif
                if (_Fade > 0.001h) clip(WTBayer4(i.positionCS.xy) - _Fade);

                float3 nGeo = normalize(i.normalWS);
                if (facing < 0) nGeo = normalize(float3(-nGeo.x, abs(nGeo.y) * 0.75, -nGeo.z));
                float3 n = nGeo;
                half rawLuma = dot(baseTex.rgb, half3(0.299h, 0.587h, 0.114h));
                #if defined(_NORMALMAP)
                if (dot(i.tangentWS.xyz, i.tangentWS.xyz) > 1e-4 && _BumpScale > 0.001h)
                {
                    half3 tnorm = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                    float3 tWS = normalize(i.tangentWS.xyz - nGeo * dot(i.tangentWS.xyz, nGeo));
                    float3 bWS = cross(nGeo, tWS) * i.tangentWS.w;
                    n = normalize(tWS * tnorm.x + bWS * tnorm.y + nGeo * tnorm.z);
                }
                else if (gm > 0.001h)
                {
                    n = GrimMicroBump(nGeo, i.positionWS, rawLuma, _MicroRelief * gm);
                }
                #else
                if (gm > 0.001h)
                {
                    n = GrimMicroBump(nGeo, i.positionWS, rawLuma, _MicroRelief * gm);
                }
                #endif

                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half ndlRaw = dot(n, main.direction);
                half wrap = saturate(ndlRaw * 0.5 + 0.5);
                half sc = saturate(_StylizedCartoon);

                half softLit = smoothstep(0.5 - _ShadeSoft * 0.5, 0.5 + _ShadeSoft * 0.5, wrap);
                half toonLit = smoothstep(0.36, 0.62, wrap);
                half shadowFloor = lerp(0.2, 0.34, sc);
                half lit = lerp(softLit, toonLit, sc) * lerp(shadowFloor, 1.0, main.shadowAttenuation);

                half3 shCol = lerp(_ShadowColor.rgb, max(_ShadowColor.rgb, half3(0.36, 0.41, 0.60)), sc * 0.72);
                half3 warmHi = lerp(half3(1.0, 1.0, 1.0), half3(1.06, 1.01, 0.92), sc);

                // 物理金属/粗糙度分级：写实下按能量守恒分配漫反射与菲涅尔反射
                half metal = smoothstep(0.36h, 0.66h, _Gloss) * gm;
                half rough = lerp(0.88h, 0.34h, saturate(_Gloss * 1.35h));
                half wash = lerp(1.0h, GrimWashAO(texL), gm);
                half ndv = saturate(dot(n, v));
                half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), tex.rgb, metal);
                half3 F = GrimFresnelRoughness(ndv, f0, rough);
                half3 kD = lerp(1.0.xxx, (1.0.xxx - F) * (1.0h - metal * 0.62h), gm);
                half3 alb = tex.rgb * kD;
                half4 g = _ToyGrade.w > 0 ? _ToyGrade : half4(1, 1, 1, 1);
                half3 tint = lerp(shCol, warmHi, lit);
                half3 cartoonDiff = alb * tint * main.color * wash;
                // 写实模式物理分离直接暖日光与间接冷天光环境散射
                half directVis = saturate((ndlRaw + 0.06h) * 0.94h) * main.shadowAttenuation;
                half3 grimDiff = alb * (main.color * directVis + SampleSH(n) * _Ambient * g.y * 1.12h + _GrimWash.rgb * 0.20h) * wash;
                half3 col = lerp(cartoonDiff, grimDiff, gm);

                half miniGrad = lerp(0.90, 1.12, saturate(i.localY * 0.5 + 0.5));
                col *= lerp(1.0, miniGrad, sc * 0.75 * (1.0h - gm));

                // 高光与真实 IBL 环境反射
                half spec = 0;
                if (_Gloss > 0.001h && gm < .999h)
                {
                    float3 h = normalize(main.direction + v);
                    spec = pow(saturate(dot(n, h)), _GlossSize) * _Gloss * (0.4 + 0.6 * main.shadowAttenuation);
                }
                half3 specCol = main.color * spec * (1.0h - gm);
                UNITY_BRANCH
                if (gm > 0.001h && _Gloss > .08h)
                {
                    specCol += main.color * f0 * GrimSpec(n, main.direction, v, rough) * saturate(ndlRaw) * main.shadowAttenuation * 0.36h * gm;
                    float3 rVec = reflect(-v, n);
                    half envWeight = lerp(0.16h, 1.0h, metal) + smoothstep(0.55h, 0.15h, rough) * 0.25h;
                    specCol += GrimEnvIBL(rVec, rough) * F * saturate(envWeight) * wash * (0.45h + 0.55h * main.shadowAttenuation) * gm;
                }
                half dryK = _DryBrushGlobal > 0 ? _DryBrushGlobal : 0.20;
                half upDry = pow(saturate(n.y), 2.4) * dryK * sc * (1.0h - gm) * (0.45 + 0.55 * lit);
                col += specCol + half3(1.0, 0.96, 0.88) * upDry * tex.rgb;

                // 屏幕空间曲率：仅保留微弱真实边缘磨损与凹槽沉暗
                #if !defined(SHADER_API_MOBILE)
                if (gm > 0.001h && _GrimEdgeWear > 0.001h)
                {
                    half curv = GrimCurvature(nGeo, ddx(i.positionWS), ddy(i.positionWS));
                    half edge = saturate(curv) * _GrimEdgeWear * lerp(0.42h, 1.0h, metal) * gm;
                    half3 edgeCol = lerp(tex.rgb * 0.7h + 0.14h, half3(0.80h, 0.82h, 0.85h), metal);
                    col = col * (1.0h - saturate(-curv) * 0.35h * gm) + edgeCol * edge * (0.3h + 0.7h * directVis) * main.color;
                }
                #endif

                #if defined(_ADDITIONAL_LIGHTS)
                // 12-18：严格遵守 URP RenderingLayerMask（杜绝巨像/棋子库/边桌专用聚光灯串照沙盘导致西塔与石桥发白过曝）
                uint meshRenderingLayers = GetMeshRenderingLayer();
                uint count = GetAdditionalLightsCount();
                for (uint li = 0; li < count; li++)
                {
                    Light l = GetAdditionalLight(li, i.positionWS);
                    #ifdef _LIGHT_LAYERS
                    if (!IsMatchingLightLayer(l.layerMask, meshRenderingLayers)) continue;
                    #endif
                    half d = saturate(dot(n, l.direction));
                    col += tex.rgb * l.color * d * l.distanceAttenuation * l.shadowAttenuation;
                }
                #endif

                // 环境球已并入 grimDiff，仅保留在卡通分支中避免写实模式重复叠加
                col += alb * SampleSH(n) * _Ambient * g.y * wash * (1.0h - gm);

                half fres = 1.0 - saturate(dot(n, v));
                if (_Sheen > 0.001h) col += _SheenColor.rgb * pow(fres, 3.0) * _Sheen * 0.25;
                half rimDir = lerp(1.0, 0.35 + 0.65 * saturate(n.y * 0.5 + 0.5), sc);
                half3 rimCol = lerp(_RimColor.rgb, half3(0.62h, 0.70h, 0.80h), gm);
                col += rimCol * pow(fres, _RimPower) * _RimStrength * g.x * rimDir * lerp(1.0h, 0.42h, gm);

                half luma = dot(col, half3(0.3, 0.59, 0.11));
                col = max(0, lerp(luma.xxx, col, g.z)) * g.w;
                col *= _WorldTint.rgb;
                if (max(_EmissionColor.r, max(_EmissionColor.g, _EmissionColor.b)) > 0.001h)
                    col += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, i.uv).rgb * _EmissionColor.rgb;
                // A warm highlight keeps the metal and cloth relief legible during a hit.
                half3 hit = lerp(1.0.xxx, half3(1.0, 0.95, 0.82), sc);
                half3 litHit = col * half3(2.1h, 1.65h, 1.32h) + half3(.028h, .016h, .006h);
                col = lerp(col, lerp(hit, litHit, gm), _Flash);
                if (_HazeAmount > 0.001h)
                {
                    float dist = distance(GetCameraPositionWS(), i.positionWS);
                    col = lerp(col, _HazeColor.rgb, saturate((dist - _HazeStart) / max(_HazeEnd - _HazeStart, 0.01)) * _HazeAmount);
                }
                col = ApplyWarTableFogOfWar(col, i.positionWS, 0.0h);
                col = MixFog(col, i.fog);
                col = FieldGrade(GrimTonemapACES(col), 0.22h);
                return half4(StudyAir(col,i.positionWS), tex.a * _Alpha);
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
