// 《将军沙盘》地形：模型地台的植绒草皮 / 干草 / 土路 / 岩石 / 河床
//  - 顶点色是混合权重：r 干草  g 土路  b 岩石  a 河床沙石（都为 0 时是青草）
//  - 贴图用物体空间 xz 平铺（沙盘整体移动 / 缩放时纹理跟着走）；岩石用三向投影，陡坡不拉伸
//  - 没有贴图时用颜色 + 程序噪声兜底
//  - 12-08 战锤写实微缩地台（_GrimMini = 1）：恢复高频砂砾颗粒（不再压成丝绒草坪）、墨洗凹缝、
//    泥路车辙低洼处湿泥反光、河床沿岸潮湿压暗；暗部换墨洗炭灰褐。全部 ALU，不加采样
Shader "WarTable/TerrainSplat"
{
    Properties
    {
        _GrassTex ("青草", 2D) = "white" {}
        _DryTex ("干草", 2D) = "white" {}
        _DirtTex ("土路", 2D) = "white" {}
        _RockTex ("岩石", 2D) = "white" {}
        _SandTex ("河床", 2D) = "white" {}
        _GrassColor ("青草色", Color) = (0.42,0.52,0.18,1)
        _GrassColor2 ("青草色 2（噪声混入）", Color) = (0.62,0.62,0.22,1)
        _DryColor ("干草色", Color) = (0.78,0.66,0.32,1)
        _DirtColor ("土路色", Color) = (0.50,0.38,0.25,1)
        _RockColor ("岩石色", Color) = (0.55,0.54,0.52,1)
        _SandColor ("河床色", Color) = (0.62,0.56,0.44,1)
        _Tile ("贴图平铺（每米重复次数）", Float) = 6
        _RockTile ("岩石平铺", Float) = 9
        _NoiseScale ("色块噪声尺度", Float) = 18
        _NoiseAmount ("色块噪声强度", Range(0,1)) = 0.55
        _ShadowColor ("暗部色", Color) = (0.40,0.43,0.52,1)
        _ShadeSoft ("明暗过渡", Range(0.05,1)) = 0.6
        _Ambient ("环境光", Range(0,2)) = 0.5
        _BlendSharp ("混合边缘锐度", Range(1,16)) = 5
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "WarTableFogOfWar.hlsl"
        TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
        TEXTURE2D(_DryTex); TEXTURE2D(_DirtTex); TEXTURE2D(_RockTex); TEXTURE2D(_SandTex);
        half _StylizedCartoon; // 全局欧美卡通风格化手绘地形开关
        // 12-09 烘焙光影（BoardLightMap，全局）：R = 太阳可见度，G = 环境遮蔽；rect 把地面本地 xz（米）换成 uv
        TEXTURE2D(_WTBoardLight); SAMPLER(sampler_WTBoardLight);
        float4 _WTBoardLightRect; half _WTBoardLightOn;
        #include "WarTableGrim.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _GrassColor, _GrassColor2, _DryColor, _DirtColor, _RockColor, _SandColor, _ShadowColor;
            float _Tile, _RockTile, _NoiseScale, _NoiseAmount, _ShadeSoft, _Ambient, _BlendSharp;
        CBUFFER_END

        float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
        float vnoise(float2 p)
        {
            float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
            return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
        }
        float fbm(float2 p) { return vnoise(p) * 0.55 + vnoise(p * 2.13 + 7.1) * 0.3 + vnoise(p * 4.7 + 3.3) * 0.15; }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V
            {
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2; float3 normalOS : TEXCOORD3; half4 w : TEXCOORD4; half fog : TEXCOORD5;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            V vert(A v)
            {
                V o = (V)0;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz; o.normalOS = v.normalOS;
                o.w = v.color;
                o.fog = ComputeFogFactor(p.positionCS.z);   // 11-16 沉浸模式：远处的大地淡进地平线（没开雾时系数恒为 1，不影响桌面沙盘）
                return o;
            }

            half3 tri(TEXTURE2D_PARAM(t, s), float3 p, float3 n, float k)
            {
                float3 b = pow(abs(n), 4); b /= (b.x + b.y + b.z);
                return SAMPLE_TEXTURE2D(t, s, p.zy * k).rgb * b.x + SAMPLE_TEXTURE2D(t, s, p.xz * k).rgb * b.y + SAMPLE_TEXTURE2D(t, s, p.xy * k).rgb * b.z;
            }

            half4 frag(V i) : SV_Target
            {
                float2 uv = i.positionOS.xz * _Tile;
                half sc = saturate(_StylizedCartoon);
                half gm = saturate(_GrimMini);
                // 按风格切换单/双层程序噪声，砍掉 80%+ 无效 fbm ALU 计算
                float n1 = vnoise(i.positionOS.xz * _NoiseScale);
                float n2 = sc < 0.95 ? vnoise(i.positionOS.xz * _NoiseScale * 3.7 + 11.0) : n1;
                // 欧美卡通模式：减弱高频碎噪，保留丝绒平涂草坪质感与清晰暖米大方石板砖路
                half detailN = lerp(0.85 + 0.3 * n2, 0.96 + 0.08 * n1, sc);
                // 写实：高频砂砾颗粒（像素级以下自动淡出，VR 里不闪）
                half grit = 1.0h;
                if (gm > 0.001h)
                {
                    float2 gp = uv * 9.3;
                    half aa = saturate(1.6h - length(fwidth(gp)) * 1.4h);
                    grit = lerp(1.0h, 0.86h + 0.28h * vnoise(gp), aa * gm);
                }

                // 先计算五层权重并做阈值裁剪，仅采样当前像素实际可见的地表纹理
                half4 w = i.w;
                half jit = (n2 - 0.5) * 0.5 * (1.0 - sc) + (n1 - 0.5) * 0.14 * sc;
                w = saturate(w + w * jit * 1.5);
                w = pow(w, 1.0 / max(1, _BlendSharp * 0.25));
                half g = saturate(1 - (w.r + w.g + w.b + w.a));
                half invSum = rcp(g + w.r + w.g + w.b + w.a + 1e-4);

                half3 alb = 0;
                half wet = 0;
                if (g > 0.005h)
                {
                    half3 grass = lerp(_GrassColor.rgb, _GrassColor2.rgb, saturate((n1 - 0.35) * 2.2) * _NoiseAmount) * detailN;
                    half3 gTex = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, uv * lerp(1.0, 0.88, sc)).rgb;
                    grass *= lerp(gTex, pow(max(0.01h, gTex), 0.88h), sc * 0.65h);
                    alb += grass * g;
                }
                if (w.r > 0.005h)
                {
                    half3 dTex = SAMPLE_TEXTURE2D(_DryTex, sampler_GrassTex, uv * lerp(1.13, 0.94, sc)).rgb;
                    half3 dry = _DryColor.rgb * detailN * lerp(dTex, pow(max(0.01h, dTex), 0.88h), sc * 0.60h);
                    alb += dry * w.r;
                }
                if (w.g > 0.005h)
                {
                    half3 roadTex = SAMPLE_TEXTURE2D(_DirtTex, sampler_GrassTex, uv * lerp(0.9, 1.85, sc)).rgb;
                    half3 dirt = _DirtColor.rgb * lerp(0.88 + 0.25 * n2, 0.97 + 0.06 * n1, sc) * roadTex;
                    // 写实：车辙与低洼处（贴图暗部）是积水湿泥——更暗、带一点水光
                    half rl = dot(roadTex, half3(0.3h, 0.59h, 0.11h));
                    half rut = (1.0h - smoothstep(0.16h, 0.42h, rl)) * gm;
                    dirt *= 1.0h - rut * 0.35h;
                    wet += rut * w.g;
                    alb += dirt * w.g;
                }
                if (w.b > 0.005h)
                {
                    float3 nOS = normalize(i.normalOS);
                    half3 rTex = abs(nOS.y) < 0.84
                        ? tri(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), i.positionOS, nOS, _RockTile)
                        : SAMPLE_TEXTURE2D(_RockTex, sampler_GrassTex, i.positionOS.xz * _RockTile).rgb;
                    half3 rock = _RockColor.rgb * lerp(0.8 + 0.4 * n1, 0.92 + 0.16 * n1, sc) * rTex;
                    alb += rock * w.b;
                }
                if (w.a > 0.005h)
                {
                    half3 sand = _SandColor.rgb * detailN * SAMPLE_TEXTURE2D(_SandTex, sampler_GrassTex, uv * 1.25).rgb;
                    // 写实：河床沿岸潮湿深色带
                    sand *= 1.0h - 0.3h * gm;
                    wet += 0.65h * gm * w.a;
                    alb += sand * w.a;
                }
                alb *= invSum;
                wet *= invSum;
                // 写实：墨洗——贴图暗部（砂砾缝、草根、车辙）沉下去；高频颗粒
                if (gm > 0.001h)
                {
                    half al = dot(alb, half3(0.3h, 0.59h, 0.11h));
                    alb = lerp(alb, al.xxx, 0.3h * gm);                    // 地台整体压饱和：灰橄榄枯苔、深褐泥，不要芥末黄 / 橙红土
                    alb *= lerp(1.0h, lerp(0.66h, 1.0h, smoothstep(0.03h, 0.26h, al)), _GrimWashDepth * gm) * grit;
                }

                float3 nrm = normalize(i.normalWS);
                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // 烘焙光影：太阳项取实时 / 烘焙阴影里更暗的那个（实时范围内两者重合不会叠黑，范围外靠烘焙）；AO 压环境光与一点直射
                half2 baked = half2(1.0h, 1.0h);
                if (_WTBoardLightOn > 0.5h)
                    baked = SAMPLE_TEXTURE2D(_WTBoardLight, sampler_WTBoardLight, (i.positionOS.xz - _WTBoardLightRect.xy) * _WTBoardLightRect.zw).rg;
                main.shadowAttenuation = min(main.shadowAttenuation, baked.r);
                half ndlRaw = dot(nrm, main.direction);
                half wrap = saturate(ndlRaw * 0.5 + 0.5);
                half cartoonLit = smoothstep(0.5 - _ShadeSoft * 0.5, 0.5 + _ShadeSoft * 0.5, wrap);
                half grimLit = saturate((ndlRaw + 0.18h) * 0.85h);
                half lit = lerp(cartoonLit, grimLit, gm) * lerp(lerp(0.18h, 0.16h, gm), 1.0, main.shadowAttenuation);
                half3 shCol = lerp(lerp(_ShadowColor.rgb, half3(0.32, 0.43, 0.68), sc * 0.85), _GrimWash.rgb, gm);
                half3 warmHi = lerp(lerp(1.0.xxx, half3(1.10, 1.03, 0.88), sc), 1.0.xxx, gm);
                half3 col = alb * lerp(shCol, warmHi, lit) * main.color;
                // 岩脊与坡顶淡雅干扫高光，让立体地形与石板边缘更具手绘层次
                col += alb * pow(saturate(nrm.y), 3.0) * (w.b * 0.24 + w.g * 0.06 + 0.04) * sc * lit;
                // 写实：湿泥 / 潮湿河岸在侧斜主光下的一点水光
                if (wet > 0.01h)
                {
                    float3 vdir = normalize(GetWorldSpaceViewDir(i.positionWS));
                    col += main.color * GrimSpec(nrm, main.direction, vdir, 0.3h) * 0.03h * wet * saturate(ndlRaw) * main.shadowAttenuation;
                }
                col *= lerp(1.0h, baked.g, 0.45h);
                col += alb * SampleSH(nrm) * lerp(_Ambient, _Ambient * 0.85, sc) * baked.g;
                col = ApplyWarTableFogOfWar(col, i.positionWS, 1.0h);
                col = MixFog(col, i.fog);
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float3 _LightDirection;
            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct V { float4 positionCS : SV_POSITION; };
            V vert(A v)
            {
                V o; float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(ws, TransformObjectToWorldNormal(v.normalOS), _LightDirection));
                return o;
            }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A v) { V o = (V)0; o.positionCS = TransformObjectToHClip(v.positionOS.xyz); return o; }
            half4 frag(V i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
