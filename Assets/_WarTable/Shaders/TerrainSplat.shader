// 《将军沙盘》地形：模型地台的植绒草皮 / 干草 / 土路 / 岩石 / 河床
//  - 顶点色是混合权重：r 干草  g 土路  b 岩石  a 河床沙石（都为 0 时是青草）
//  - 贴图用物体空间 xz 平铺（沙盘整体移动 / 缩放时纹理跟着走）；岩石用三向投影，陡坡不拉伸
//  - 没有贴图时用颜色 + 程序噪声兜底
//  - 写实微缩地台（_GrimMini = 1）：5 层无缝切线法线贴图（按权重裁剪按需采样）、基于物理粗糙度的哑光植绒/干爽土路（修复旧版湿泥高光白斑）、
//    强化烘焙接触阴影与片元 ACES Filmic 色调映射，兼顾 PICO 72Hz 性能与 MR 透视兼容。
Shader "WarTable/TerrainSplat"
{
    Properties
    {
        [HideInInspector] _Expedition ("Chapter, siege, approach, boss", Vector) = (0,0,0,0)
        [HideInInspector] _SurfaceEra ("时代", Float) = 0
        [HideInInspector] _TableSurface ("Table", 2D) = "white" {}
        [HideInInspector] _SurfaceCull ("Cull", Float) = 2
        [HideInInspector] _ScanGround ("Scanned field", Float) = 0
        [HideInInspector] _TrackColor ("Continuous track", 2D) = "white" {}
        [HideInInspector] _TrackSurface ("Track normal XY, roughness", 2D) = "gray" {}
        _GrassTex ("青草", 2D) = "white" {}
        _DryTex ("干草", 2D) = "white" {}
        _DirtTex ("土路", 2D) = "white" {}
        _RockTex ("岩石", 2D) = "white" {}
        _SandTex ("河床", 2D) = "white" {}
        [Normal] _GrassNorm ("青草法线", 2D) = "bump" {}
        [Normal] _DryNorm ("干草法线", 2D) = "bump" {}
        [Normal] _DirtNorm ("土路法线", 2D) = "bump" {}
        [Normal] _RockNorm ("岩石法线", 2D) = "bump" {}
        [Normal] _SandNorm ("河床法线", 2D) = "bump" {}
        _NormalStrength ("法线凹凸强度", Range(0, 2)) = 1.0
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
        TEXTURE2D(_TableSurface); SAMPLER(sampler_TableSurface);
        float4 _TableSurface_TexelSize;
        TEXTURE2D(_TrackColor); SAMPLER(sampler_TrackColor);
        TEXTURE2D(_TrackSurface);
        TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
        TEXTURE2D(_DryTex); TEXTURE2D(_DirtTex); TEXTURE2D(_RockTex); TEXTURE2D(_SandTex);
        TEXTURE2D(_GrassNorm); SAMPLER(sampler_GrassNorm);
        TEXTURE2D(_DryNorm); TEXTURE2D(_DirtNorm); TEXTURE2D(_RockNorm); TEXTURE2D(_SandNorm);
        half _StylizedCartoon; // 全局欧美卡通风格化手绘地形开关
        half _WTImmersive;     // 亲临 1:1 放大状态全局开关：启用高密纯 ALU 碎石草地微观细节防止近看发糊
        // 12-09 烘焙光影（BoardLightMap，全局）：R = 太阳可见度，G = 环境遮蔽；rect 把地面本地 xz（米）换成 uv
        TEXTURE2D(_WTBoardLight); SAMPLER(sampler_WTBoardLight);
        TEXTURE2D(_WTFieldSurface); SAMPLER(sampler_WTFieldSurface);
        half _WTFieldSurfaceOn;
        TEXTURE2D(_WTRainGround);
        half _WTRainOn;
        float4 _WTBoardLightRect; half _WTBoardLightOn;
        #include "WarTableGrim.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float _SurfaceEra;
            float _ScanGround;
            float4 _Expedition;
            half4 _GrassColor, _GrassColor2, _DryColor, _DirtColor, _RockColor, _SandColor, _ShadowColor;
            float _Tile, _RockTile, _NoiseScale, _NoiseAmount, _ShadeSoft, _Ambient, _BlendSharp, _NormalStrength;
        CBUFFER_END

        float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
        float vnoise(float2 p)
        {
            float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
            return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Cull [_SurfaceCull]
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_local _ WT_SURFACE_CAPTURE WT_SURFACE_TABLE

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float3 route : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V
            {
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1;
                float3 positionOS : TEXCOORD2; float3 normalOS : TEXCOORD3; half4 w : TEXCOORD4; half fog : TEXCOORD5; float3 route : TEXCOORD6;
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
                #if defined(WT_SURFACE_CAPTURE)
                    float2 clip = (v.positionOS.xz - _WTBoardLightRect.xy) * _WTBoardLightRect.zw * 2 - 1;
                    #if UNITY_UV_STARTS_AT_TOP
                        clip.y = -clip.y;
                    #endif
                    o.positionCS = float4(clip, .5, 1);
                #endif
                o.route = v.route;
                o.w = v.color;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half3 tri(TEXTURE2D_PARAM(t, s), float3 p, float3 n, float k)
            {
                float3 b = pow(abs(n), 4); b /= max(b.x + b.y + b.z, 1e-4);
                return SAMPLE_TEXTURE2D(t, s, p.zy * k).rgb * b.x + SAMPLE_TEXTURE2D(t, s, p.xz * k).rgb * b.y + SAMPLE_TEXTURE2D(t, s, p.xy * k).rgb * b.z;
            }

            // Board-local coordinates in centimetres. Keep the scan continuous around
            // bends and through the gate, including when the cached mesh is displayed.
            float approachBend(float z, float offset)
            {
                float bend = offset + _Expedition.z * sin(z * .086) * 3.7;
                return bend * lerp(1.0, smoothstep(3, 25, abs(z + 10.5)), _Expedition.y);
            }

            float trackHalfWidth() { return 5.3 + .65 * _Expedition.y + .5 * _Expedition.w; }
            float dirtScale(half stylized) { return lerp(.9, 1.85, stylized); }

            #if defined(WT_SURFACE_TABLE)
            // Recover scan grain without applying the material blend and lighting
            // again. The cached alpha carries the dirt weight through road bends.
            half scanGrain(TEXTURE2D_PARAM(tex, samp), float2 uv, float2 dx, float2 dy)
            {
                const half3 luma = half3(.25h,.62h,.13h);
                half fine = dot(SAMPLE_TEXTURE2D_GRAD(tex, samp, uv, dx, dy).rgb, luma);
                half local = dot(SAMPLE_TEXTURE2D_GRAD(tex, samp, uv, dx*3, dy*3).rgb, luma);
                return clamp((fine-local) / (.02h+local), -.38h, .55h);
            }
            #endif

            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.positionOS.xz * _Tile;
                half sc = saturate(_StylizedCartoon);
                half gm = saturate(_GrimMini);
                float2 boardUV = (i.positionOS.xz - _WTBoardLightRect.xy) * _WTBoardLightRect.zw;
                #if defined(WT_SURFACE_TABLE)
                    half4 cached = SAMPLE_TEXTURE2D_BIAS(_TableSurface, sampler_TableSurface, boardUV, _ScanGround * -.55);
                    half3 surface = cached.rgb;
                    float2 p = i.positionOS.xz;
                    float2 dx = ddx(p), dy = ddy(p);
                    float pitch = min(length(dx), length(dy)) * _WTBoardLightRect.z * _TableSurface_TexelSize.z;
                    half close = 1 - smoothstep(.70, 1.75, pitch);
                    if (_ScanGround > .5)
                    {
                        float2 yard = p * 100;
                        float2 trackUV = .5 + float2((yard.x - approachBend(yard.y, 0)) / (2 * trackHalfWidth()), yard.y / 114);
                        if (_Expedition.x < .5) trackUV = i.route.xy;
                        float2 trackDx = ddx(trackUV), trackDy = ddy(trackUV);
                        UNITY_BRANCH
                        if (close > .001h)
                        {
                            const float grass = 100.0 / 12.6, dirt = 100.0 / 5.6;
                            half textureGrain = scanGrain(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), p*grass, dx*grass, dy*grass);
                            half soilGrain = scanGrain(TEXTURE2D_ARGS(_DirtTex, sampler_GrassTex), p*dirt + float2(.67,.14), dx*dirt, dy*dirt);
                            half grain = lerp(textureGrain, soilGrain, cached.a);
                            half track = (1 - smoothstep(.27, .49, abs(trackUV.x-.5))) * (1 - smoothstep(.41, .49, abs(trackUV.y-.5)));
                            if (_Expedition.x < .5) track *= saturate(i.route.z);
                            UNITY_BRANCH
                            if (track > .001h)
                                grain += track * cached.a * scanGrain(TEXTURE2D_ARGS(_TrackColor, sampler_TrackColor), trackUV, trackDx, trackDy);
                            surface *= 1 + close * clamp(grain * 1.35h, -.48h, .65h);
                        }
                        return half4(surface, 1);
                    }
                    // The later chapters use the regular dirt material. Recover
                    // its grain only where the baked road is visible up close.
                    float2 uvDx = dx * _Tile, uvDy = dy * _Tile;
                    half road = _Expedition.x > 1.5 ? smoothstep(.04h, .62h, cached.a) : 0;
                    UNITY_BRANCH
                    if (road * close > .001h)
                    {
                        float scale = dirtScale(sc);
                        half grain = scanGrain(TEXTURE2D_ARGS(_DirtTex, sampler_GrassTex),
                            uv * scale, uvDx * scale, uvDy * scale);
                        surface *= 1 + road * close * clamp(grain, -.34h, .46h);
                    }
                    float footprint = max(length(uvDx), length(uvDy));
                    half nearDetail = (1 - road) * (1 - smoothstep(.002, .006, footprint));
                    UNITY_BRANCH
                    if (nearDetail > .001h)
                    {
                        half3 detail = SAMPLE_TEXTURE2D_GRAD(_GrassTex, sampler_GrassTex,
                            uv * 1.75, uvDx * 1.75, uvDy * 1.75).rgb;
                        half grain = dot(detail, half3(.25h,.62h,.13h));
                        surface *= 1 + nearDetail * clamp((grain - .15h) * .77h, -.10h, .12h);
                    }
                    return half4(surface, 1);
                #else
                // R/G: 不平铺的植被分布与碎土，B: 树根遮蔽，A: 随距离自动过滤的碎石颗粒。
                half4 soil;
                if (_WTFieldSurfaceOn > 0.5h)
                    soil = SAMPLE_TEXTURE2D(_WTFieldSurface, sampler_WTFieldSurface, boardUV);
                else
                    soil = half4(vnoise(i.positionOS.xz * _NoiseScale), vnoise(i.positionOS.xz * _NoiseScale * 3.7 + 11), 0, 0.5h);
                float n1 = soil.r, n2 = soil.g;
                half undergrowth = _SurfaceEra < 0.5 ? soil.b * gm : 0.0h;
                half detailN = lerp(0.82 + 0.36 * n2, 0.96 + 0.08 * n1, sc);
                half grit = 1.0h + gm * (soil.a - 0.5h) * 0.31h;
                if (_WTImmersive > 0.5h && gm > 0.001h)
                {
                    float2 gp2 = uv * 42.0;
                    float2 gp3 = uv * 118.0;
                    half aa2 = saturate(1.6h - length(fwidth(gp2)) * 1.35h);
                    half aa3 = saturate(1.6h - length(fwidth(gp3)) * 1.35h);
                    grit *= lerp(1.0h, 0.88h + 0.24h * vnoise(gp2), aa2 * gm)
                          * lerp(1.0h, 0.92h + 0.16h * vnoise(gp3), aa3 * gm);
                }

                // 五层权重混合与阈值裁剪，仅采样实际可见层
                half4 w = i.w;
                // Expedition columns march from the near camp. Preserve river, cliffs and field margins.
                half rut = 0, rutSlope = 0, apron = 0, field = 0;
                float2 trackUV = 0;
                half scan = 0;
                if (_Expedition.x > 0.5)
                {
                    float2 p = i.positionOS.xz * 100.0;
                    field = (1 - smoothstep(39, 46, abs(p.x))) * (1 - smoothstep(47, 56, abs(p.y)));
                    float bend = approachBend(p.y, (n1 - .5) * 2.8 * (1 - _ScanGround));
                    float track = abs(p.x - bend);
                    float fray = (n2 - 0.5) * 2.3 + (n1 - 0.5) * 1.7;
                    float width = 2.6 + 1.5 * _Expedition.y + _Expedition.w;
                    half path = 1 - smoothstep(width - 1.8, width + 1.8, track + fray);
                    float groove = track - (1.34 + 0.23 * (n2 - 0.5));
                    float footprint = fwidth(track);
                    float profile = saturate(abs(groove) / (0.48 + footprint));
                    rut = (1 - smoothstep(0.12, 1, profile)) * field * (1 - w.a);
                    // 车辙两侧法线朝沟底，远处按投影尺寸淡出。
                    rutSlope = -sign((p.x - bend) * groove) * profile * rut * saturate(1 - footprint) * gm;
                    float spur = abs(abs(p.x) - 0.79 * (abs(p.y) - 16.0) - fray);
                    half crossing = (1 - smoothstep(0.15, 2.9, spur)) * smoothstep(17, 33, abs(p.y));
                    apron = _Expedition.y * (1 - smoothstep(22, 28, abs(p.x))) * (1 - smoothstep(2, 7, abs(p.y + 10.5) + fray));
                    half churn = (1 - smoothstep(6, 22, length(float2(p.x * 0.75, p.y)) + fray * 2)) * saturate(n2 * 1.4);
                    half march = max(path * (0.48 + 0.34 * n2), max(apron * 0.83, max(crossing * 0.53, churn * 0.57)));
                    if (_ScanGround > .5)
                    {
                        // One continuous strip between camps. Only the margins break up
                        // with the field noise, so the photographed tracks stay coherent.
                        float span = trackHalfWidth();
                        trackUV = float2(.5 + (p.x - bend) / (2 * span), .5 + p.y / 114);
                        scan = field * (1 - smoothstep(span * .55, span, track + .48 * fray));
                        rut *= 1 - scan;
                        rutSlope *= 1 - scan;
                        march = max(march, max(scan * .88h, churn * .74h));
                    }
                    w.g = lerp(w.g, saturate(march + 0.2 * rut), field * (1 - w.a));
                    w.r = lerp(w.r, saturate((n1 - 0.29) * 0.8 + churn * 0.25) * (1 - w.g), field * 0.7);
                }
                else if (_ScanGround > .5)
                {
                    // The arena follows the existing lanes. Keep the rain mask,
                    // river banks, slopes and resource clearings in board space.
                    trackUV = i.route.xy;
                    float shoulder = abs(trackUV.x-.5) + .08*(n2-.5);
                    scan = saturate(i.route.z) * (1-smoothstep(.24,.49,shoulder))
                        * smoothstep(.08h,.55h,w.g) * saturate(1-w.b-w.a);
                    w.g = max(w.g,scan*.88h);
                }
                // 松针和枯叶混入树下的裸土，保留河面及岩石。
                w.rg = lerp(w.rg, half2(0.53h, 0.39h), undergrowth * saturate(1 - w.b - w.a));
                half jit = (n2 - 0.5) * 0.42 * (1.0 - sc) + (n1 - 0.5) * 0.14 * sc;
                w = saturate(w + w * jit * 1.35);
                w = pow(w, 1.0 / max(1, _BlendSharp * 0.25));
                float2 yard = i.positionOS.xz * 100;
                float2 turfUV = yard / 12.6;
                float2 strawUV = yard / 18.7 + float2(.32,.61);
                half3 edge = 0;
                half3 straw = 0;
                if (_ScanGround > .5)
                {
                    // Break up the dirt edge with the actual grass under it. Preserve
                    // pure materials and leave rock faces and the river untouched.
                    edge = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, turfUV).rgb;
                    straw = SAMPLE_TEXTURE2D(_DryTex, sampler_GrassTex, strawUV).rgb;
                    half cover = smoothstep(.035h, .25h, dot(edge, half3(.21h,.72h,.07h)));
                    half mixZone = 4 * w.g * (1 - w.g) * saturate(1 - w.b - w.a);
                    w.g = saturate(w.g + (.44h - cover) * .38h * mixZone);
                }
                half g = saturate(1 - (w.r + w.g + w.b + w.a));
                half invSum = rcp(g + w.r + w.g + w.b + w.a + 1e-4);

                half3 alb = 0;
                half rough = 0;
                // 切线空间法线累加量 (nx, ny) 与三向岩石偏移，用于按需扰动地表法线
                float2 normOff = float2(0.0, 0.0);
                float3 rockWorldOff = float3(0.0, 0.0, 0.0);
                float nStr = _NormalStrength * gm;
                bool alternate = _SurfaceEra > 0.5;
                bool plated = _SurfaceEra > 2.5;
                // Water settles in the old wheel tracks. Campaign roads have their own bends.
                half pooled = 0, wet = 0, wheel = 0, weather = 1;
                UNITY_BRANCH
                if (!alternate && _WTRainOn > .5h && gm > .001h)
                {
                    half4 rain = SAMPLE_TEXTURE2D(_WTRainGround, sampler_WTFieldSurface, boardUV);
                    half level = smoothstep(.938h, .995h, i.normalOS.y) * saturate(1 - w.b - w.a) * gm;
                    half lane = saturate(w.g * invSum);
                    wheel = lerp(rain.r, rut, field) * level;
                    half pocket = smoothstep(.80h, .95h, rain.b) * smoothstep(.35h, .78h, n2);
                    half collected = lerp(rain.g, max(pocket, rut * smoothstep(.29h, .65h, rain.b)), field);
                    pooled = collected * level * saturate(.42h + lane + wheel);
                    // Break the continuous white sky reflection into damp pockets.
                    if (_ScanGround > .5) pooled *= .32h * smoothstep(.32h, .76h, n2);
                    else if (_Expedition.x > 1.5)
                        pooled *= .085h * smoothstep(.42h, .78h, n2) * smoothstep(.24h, .68h, soil.a);
                    wet = saturate(.65h * rain.b + .28h * wheel + .23h * lane) * level;
                    weather = lerp(.84h, 1.57h, rain.a);
                    normOff *= 1 - pooled * .95h;
                }

                // Keep UVs continuous across mesh and tile borders. One board yard
                // is .01 local units. The sampler repeats on both axes. Normal and
                // colour always use the same coordinates, including on the verge.
                if (g > 0.005h)
                {
                    float2 guv = _ScanGround > .5 ? turfUV : uv * lerp(1.0, 0.88, sc);
                    half3 grass = lerp(_GrassColor.rgb, _GrassColor2.rgb, saturate((n1 - 0.35) * 2.2) * _NoiseAmount) * detailN;
                    half3 gTex = _ScanGround > .5 ? edge : SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, guv).rgb;
                    if (_ScanGround > .5)
                    {
                        // Fallen straw, stems and exposed soil visible at soldier scale.
                        // Subtract a coarser octave to avoid a second colour wash.
                        half3 coarse = SAMPLE_TEXTURE2D_BIAS(_DryTex, sampler_GrassTex, strawUV, 2.4).rgb;
                        half3 luma = half3(.25h,.62h,.13h);
                        half contrast = dot(straw - coarse, luma) / (.024h + dot(coarse, luma));
                        gTex *= 1 + clamp(contrast * 1.45h, -.52h, .95h);
                    }
                    grass *= lerp(gTex, pow(max(0.01h, gTex), 0.88h), sc * 0.65h);
                    alb += grass * g;
                    rough += 0.92h * g;
                    if (!alternate && nStr > 0.01h && g > 0.04h)
                    {
                        float3 ns = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNorm, sampler_GrassNorm, guv), nStr);
                        normOff += ns.xy * g;
                    }
                }
                if (w.r > 0.005h)
                {
                    float2 duv = _ScanGround > .5 ? strawUV : uv * lerp(1.13, 0.94, sc);
                    half3 dTex = _ScanGround > .5 ? straw : SAMPLE_TEXTURE2D(_DryTex, sampler_GrassTex, duv).rgb;
                    half3 dry = _DryColor.rgb * detailN * lerp(dTex, pow(max(0.01h, dTex), 0.88h), sc * 0.60h);
                    alb += dry * w.r;
                    rough += 0.92h * w.r;
                    if (!alternate && nStr > 0.01h && w.r > 0.04h)
                    {
                        float3 ns = UnpackNormalScale(SAMPLE_TEXTURE2D(_DryNorm, sampler_GrassNorm, duv), nStr);
                        normOff += ns.xy * w.r;
                    }
                }
                if (w.g > 0.005h)
                {
                    float2 ruv = _ScanGround > .5 ? yard / 5.6 + float2(.67,.14) : uv * dirtScale(sc);
                    half3 roadTex = SAMPLE_TEXTURE2D(_DirtTex, sampler_GrassTex, ruv).rgb;
                    half3 dirt = _DirtColor.rgb * lerp(0.88 + 0.24 * n2, 0.97 + 0.06 * n1, sc) * roadTex;
                    // 干爽压实泥土（rough=0.88），仅极深车辙沟底有轻微暗沉与微弱粗糙变化，彻底消除塑料镜面反光
                    half rl = dot(roadTex, half3(0.3h, 0.59h, 0.11h));
                    half rut = (1.0h - smoothstep(0.02h, 0.06h, rl)) * gm;
                    dirt *= 1.0h - rut * 0.22h;
                    half roadRough = plated ? lerp(0.65h, 0.39h, smoothstep(0.035h, 0.38h, rl)) : lerp(0.88h, 0.62h, rut);
                    half2 trackNormal = 0;
                    UNITY_BRANCH
                    if (scan > .001h)
                    {
                        half3 pathColor = SAMPLE_TEXTURE2D(_TrackColor, sampler_TrackColor, trackUV).rgb;
                        half3 data = SAMPLE_TEXTURE2D(_TrackSurface, sampler_TrackColor, trackUV).rgb;
                        // The long road scan carries the ruts. Restore soil grain from
                        // the repeating high-resolution layer without changing its hue.
                        half3 localSoil = SAMPLE_TEXTURE2D_BIAS(_DirtTex, sampler_GrassTex, ruv, 2.5).rgb;
                        half mean = dot(localSoil, half3(.3h,.59h,.11h));
                        half grain = clamp((rl - mean) * 1.15h / (.025h + mean), -.40h, .55h);
                        half3 trackAlbedo = pathColor * half3(.36h,.29h,.23h) * (1.0h + grain);
                        dirt = lerp(dirt, trackAlbedo, scan * .86h);
                        roadRough = lerp(roadRough, clamp(data.b, .68h, .96h), scan);
                        trackNormal = (data.rg * 2 - 1) * nStr;
                    }
                    alb += dirt * w.g;
                    rough += roadRough * w.g;
                    if (!alternate && nStr > 0.01h && w.g > 0.04h)
                    {
                        float3 ns = UnpackNormalScale(SAMPLE_TEXTURE2D(_DirtNorm, sampler_GrassNorm, ruv), nStr);
                        normOff += lerp(ns.xy, trackNormal, scan * .56h) * w.g;
                    }
                }
                if (w.b > 0.005h)
                {
                    float3 nOS = normalize(i.normalOS);
                    bool steep = abs(nOS.y) < 0.84;
                    half3 rTex = steep
                        ? tri(TEXTURE2D_ARGS(_RockTex, sampler_GrassTex), i.positionOS, nOS, _RockTile)
                        : SAMPLE_TEXTURE2D(_RockTex, sampler_GrassTex, i.positionOS.xz * _RockTile).rgb;
                    half3 rock = _RockColor.rgb * lerp(0.8 + 0.4 * n1, 0.92 + 0.16 * n1, sc) * rTex;
                    alb += rock * w.b;
                    rough += 0.80h * w.b;
                    if (nStr > 0.01h && w.b > 0.04h)
                    {
                        if (steep)
                        {
                            float3 blend = pow(abs(nOS), 4.0);
                            blend /= max(blend.x + blend.y + blend.z, 1e-4);
                            float3 nX = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNorm, sampler_GrassNorm, i.positionOS.zy * _RockTile), nStr);
                            float3 nY = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNorm, sampler_GrassNorm, i.positionOS.xz * _RockTile), nStr);
                            float3 nZ = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNorm, sampler_GrassNorm, i.positionOS.xy * _RockTile), nStr);
                            float3 offOS = blend.x * float3(0.0, nX.y, nX.x) + blend.y * float3(nY.x, 0.0, nY.y) + blend.z * float3(nZ.x, nZ.y, 0.0);
                            rockWorldOff += TransformObjectToWorldDir(offOS, false) * w.b;
                        }
                        else
                        {
                            float3 ns = UnpackNormalScale(SAMPLE_TEXTURE2D(_RockNorm, sampler_GrassNorm, i.positionOS.xz * _RockTile), nStr);
                            normOff += ns.xy * w.b;
                        }
                    }
                }
                if (w.a > 0.005h)
                {
                    float2 suv = uv * 1.25;
                    half3 sand = _SandColor.rgb * detailN * SAMPLE_TEXTURE2D(_SandTex, sampler_GrassTex, suv).rgb;
                    sand *= 1.0h - 0.28h * gm;
                    alb += sand * w.a;
                    rough += 0.52h * w.a;
                    if (!plated && nStr > 0.01h && w.a > 0.04h)
                    {
                        float3 ns = UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNorm, sampler_GrassNorm, suv), nStr);
                        normOff += ns.xy * w.a;
                    }
                }
                alb *= invSum;
                rough = clamp(rough * invSum, 0.45h, 0.96h);
                normOff *= invSum;
                if (!plated) normOff.x += rutSlope * 0.54h;
                rockWorldOff *= invSum;

                // 非中古的地表贴图各异，按当前纹理亮度在物体空间求坡度，保留岩壁专用法线。
                if (alternate && nStr > 0.01)
                {
                    float2 dx = ddx(uv), dy = ddy(uv);
                    float h = dot(alb, float3(0.30, 0.59, 0.11));
                    float det = dx.x * dy.y - dx.y * dy.x;
                    float2 grad = ddx(h) * float2(dy.y, -dy.x) + ddy(h) * float2(-dx.y, dx.x);
                    float relief = plated ? 0.004 : 0.008;
                    float weight = saturate((g + w.r + w.g + (plated ? w.a : 0)) * invSum);
                    normOff -= clamp(grad * (relief * sign(det) / max(abs(det), 1e-8)), -0.24, 0.24) * nStr * weight;
                }

                // 写实墨洗与微颗粒
                if (gm > 0.001h)
                {
                    // 沿用地表噪声分出冷绿草洼与暖黄草尖，路肩积土比路心更暗。
                    half meadow = plated || _SurfaceEra == 1 ? 0.0h : saturate((g + w.r) * invSum);
                    half road = saturate(w.g * invSum);
                    half shoulder = 4.0h * road * (1.0h - road);
                    half sunDry = smoothstep(0.22h, 0.78h, n1 * 0.75h + n2 * 0.25h);
                    half3 turfTint = lerp(half3(0.74h, 0.89h, 1.03h), half3(1.08h, 1.02h, 0.94h), sunDry);
                    alb *= lerp(half3(1, 1, 1), turfTint, meadow * gm);
                    alb *= 1.0h + gm * (road * (plated || _SurfaceEra == 1 ? half3(0.01h, 0.055h, 0.10h) : half3(0.22h, 0.13h, 0.045h)) - shoulder * 0.17h);
                    half al = dot(alb, half3(0.3h, 0.59h, 0.11h));
                    alb = lerp(alb, al.xxx, 0.24h * gm);
                    alb *= lerp(1.0h, lerp(0.68h, 1.0h, smoothstep(0.03h, 0.26h, al)), _GrimWashDepth * gm) * grit;
                }

                // 构造地形物体空间正交切线基 (+U=+X, +V=+Z) 并合成最终世界空间法线
                float3 nOSBase = normalize(i.normalOS);
                float3 tOS = normalize(float3(1.0, 0.0, 0.0) - nOSBase * nOSBase.x);
                float3 bOS = normalize(cross(tOS, nOSBase));
                float3 perturbedOS = normalize(nOSBase + (tOS * normOff.x + bOS * normOff.y));
                float3 nrm = normalize(TransformObjectToWorldNormal(perturbedOS) + rockWorldOff);

                Light main = GetMainLight();
                half3 baked = half3(1,1,0);
                if (_WTBoardLightOn > 0.5h)
                    baked = SAMPLE_TEXTURE2D(_WTBoardLight, sampler_WTBoardLight, boardUV).rgb;
                // Keep the baked terrain intact and receive moving miniature shadows
                // when the review light is casting. Normal table play has no shadow map.
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS) && !defined(WT_SURFACE_CAPTURE)
                    baked.r = min(baked.r, MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS)));
                #endif
                // Canopy occlusion supplements the terrain bake under alpha-cutout foliage.
                baked.g *= 1.0h - 0.51h * undergrowth;
                baked.r = min(baked.r, 1.0h - 0.48h * undergrowth);
                alb *= 1 - max(rut, wheel) * 0.28h - apron * 0.18h - undergrowth * 0.15h;
                if (!alternate && _WTRainOn > .5h)
                {
                    half turf = saturate((g + w.r) * invSum);
                    // Drier grasses catch the light, wet peat and exposed gravel stay dark.
                    alb *= lerp(half3(1,1,1), half3(1.15h,1.24h, .88h), turf * gm);
                    alb *= 1.0h - .36h * wet;
                    alb *= lerp(half3(1,1,1), half3(1.15h,1.18h,1.18h), saturate(w.g * invSum) * gm);
                }
                main.shadowAttenuation = lerp(0.16h, 1.0h, baked.r);
                half ndlRaw = dot(nrm, main.direction);
                half wrap = saturate(ndlRaw * 0.5 + 0.5);
                half cartoonLit = smoothstep(0.5 - _ShadeSoft * 0.5, 0.5 + _ShadeSoft * 0.5, wrap) * lerp(0.18h, 1.0h, main.shadowAttenuation);
                half3 shCol = lerp(_ShadowColor.rgb, half3(0.32, 0.43, 0.68), sc * 0.85);
                half3 warmHi = lerp(1.0.xxx, half3(1.10, 1.03, 0.88), sc);
                half3 cartoonCol = alb * lerp(shCol, warmHi, cartoonLit) * main.color;
                // 卡通模式下保留岩脊淡雅干扫；写实模式由真实法线凹凸取代
                cartoonCol += alb * pow(saturate(nrm.y), 3.0) * (w.b * 0.24 + w.g * 0.06 + 0.04) * sc * cartoonLit;
                cartoonCol *= lerp(1.0h, baked.g, 0.58h);
                cartoonCol += alb * SampleSH(nrm) * lerp(_Ambient, _Ambient * 0.85h, sc) * baked.g;

                // 写实物理照明：直接暖太阳光与间接冷蓝天光物理分离，暗部呈现自然冷清环境散射
                half directVis = saturate((ndlRaw + 0.06h) * 0.94h) * main.shadowAttenuation;
                half3 skyHemi = SampleSH(nrm) * _Ambient * baked.g;
                skyHemi += half3(.110h,.096h,.077h) * baked.b;
                half3 shadowBounce = _GrimWash.rgb * (0.24h + 0.76h * baked.g) * (0.65h + 0.35h * saturate(nrm.y * 0.5h + 0.5h));
                half3 grimCol = alb * (main.color * directVis * weather + skyHemi + shadowBounce);
                grimCol *= lerp(1.0h, baked.g, 0.18h);
                // Shallow pools reflect the sky at grazing angles; use the flat surface
                // normal so the reflection is stable when the player leans in.
                if (!alternate && _WTRainOn > .5h)
                {
                    half facing = saturate(dot(normalize(GetWorldSpaceViewDir(i.positionWS)), i.normalWS));
                    half sheen = (.088h + .11h * (1 - facing)) * (.62h + .38h * main.shadowAttenuation);
                    half3 sky = half3(.82h, .91h, 1.0h) * sheen * baked.g;
                    grimCol += sky * (pooled * (.74h + .52h * soil.a) + wet * wet * .075h);
                }

                // 写实物理微表面高光 + 微量 IBL 天光反射（草地/泥土极其哑光，湿润河床石面泛自然微光）
                // Skip environment lookup and GGX on matte turf and dry dirt.
                UNITY_BRANCH
                if (gm > 0.001h && (plated || rough < 0.86h))
                {
                    float3 vdir = normalize(GetWorldSpaceViewDir(i.positionWS));
                    half spec = GrimSpec(nrm, main.direction, vdir, rough) * saturate(ndlRaw) * main.shadowAttenuation;
                    grimCol += main.color * 0.04h * spec * lerp(0.18h, 0.48h, saturate(1.0h - rough));
                    float3 rVec = reflect(-vdir, nrm);
                    half ndv = saturate(dot(nrm, vdir));
                    half wetGloss = smoothstep(0.12h, 0.52h, 1.0h - rough);
                    grimCol += GrimEnvIBL(rVec, rough) * GrimFresnelRoughness(ndv, half3(0.025h, 0.025h, 0.025h), rough) * wetGloss * baked.g * 0.35h;
                }
                // 甲板接缝积灰，金属表面保留低角度反射。熔渣给岸边矿砂染上暖光。
                if (plated)
                {
                    half plate = saturate(w.g * invSum);
                    half facing = 1.0h - saturate(dot(nrm, normalize(GetWorldSpaceViewDir(i.positionWS))));
                    grimCol += half3(0.085h, 0.12h, 0.16h) * facing * facing * plate * baked.g;
                    if (_SurfaceEra == 4) grimCol += half3(0.14h, 0.026h, 0.003h) * w.a * w.a * baked.g;
                }
                half3 col = lerp(cartoonCol, grimCol, gm);
                #if defined(WT_SURFACE_CAPTURE)
                    // Table mode has neither distance fog nor a fog-of-war overlay.
                    // Grade once, before mip generation, rather than once per eye.
                    return half4(FieldGrade(GrimTonemapACES(col), plated ? .13h : .39h), saturate(w.g * invSum));
                #endif
                col = ApplyWarTableFogOfWar(col, i.positionWS, 1.0h);
                col = MixFog(col, i.fog);
                col = FieldGrade(GrimTonemapACES(col), plated ? 0.13h : 0.39h);
                return half4(StudyAir(col,i.positionWS), 1);
                #endif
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
