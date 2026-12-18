// 《将军沙盘》河水：自然物理溪流与透明树脂水双态着色器
//  - 写实模式（_GrimMini = 1）：
//    1) 双层反向流动涟漪法线 + 真实物理水体菲涅尔（F0=0.02）+ 阴云战地 IBL 天空倒影（GrimEnvIBL）；
//    2) 基于水深的 Beer-Lambert 指数吸收：浅岸清晰透出卵石河床、深处自然沉郁；
//    3) 柔和岸际泡沫过渡与片元 ACES Filmic 色调映射（完全保留半透明 Alpha 通道）。
Shader "WarTable/ResinWater"
{
    Properties
    {
        [HideInInspector] _SurfaceEra ("时代", Float) = 0
        _DeepColor ("深处", Color) = (0.10,0.30,0.38,0.88)
        _ShallowColor ("浅处", Color) = (0.38,0.62,0.62,0.35)
        _SkyColor ("天光", Color) = (0.78,0.86,0.92,1)
        _FoamColor ("岸边泡沫", Color) = (0.92,0.94,0.90,1)
        _Flow ("流向（物体空间 xz）与速度", Vector) = (0,1,0.012,0)
        _RippleScale ("涟漪尺度", Float) = 160
        _RippleStrength ("涟漪强度", Range(0,1)) = 0.12
        _Gloss ("高光锐度", Range(8,512)) = 90
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            half _StylizedCartoon;
            #include "WarTableGrim.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float _SurfaceEra;
                half4 _DeepColor, _ShallowColor, _SkyColor, _FoamColor; float4 _Flow; float _RippleScale, _RippleStrength, _Gloss;
            CBUFFER_END

            float hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x), lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
            }

            struct A { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 positionOS : TEXCOORD1; half4 color : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            V vert(A v)
            {
                V o = (V)0; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS; o.positionWS = p.positionWS; o.positionOS = v.positionOS.xyz; o.color = v.color;
                return o;
            }

            float height(float2 p)
            {
                float2 flow = _Flow.xy * _Flow.z * _Time.y;
                // Break up the square highlights from two aligned noise grids.
                float2 slow = mul(float2x2(.96, -.28, .28, .96), (p - flow) * _RippleScale);
                float2 fast = mul(float2x2(.8, .6, -.6, .8), (p - flow * .74) * _RippleScale);
                return vnoise(slow * float2(.78, 1.56)) * .68
                     + vnoise(fast * float2(1.65, 3.12) + 5) * .32;
            }

            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.positionOS.xz;
                // 拉远时平滑掉亚像素波峰，避免双眼高光跳闪。
                half resolved = 1.0h - smoothstep(0.45, 1.65, length(fwidth(p * _RippleScale)));
                // 熔渣表面的暗壳缓慢平移，热裂缝在深槽内更亮，岸边先冷却。
                if (_SurfaceEra == 4)
                {
                    float2 q = (p - _Flow.xy * _Time.y * _Flow.z * 0.36) * 46.0;
                    float crust = vnoise(q) * 0.71 + vnoise(q * 2.7 + 8.0) * 0.29;
                    float seam = abs(crust - 0.49);
                    float width = max(fwidth(seam), 0.012);
                    half hot = (1.0 - smoothstep(0.012, 0.035 + width, seam)) * (0.04 / (0.028 + width));
                    half pool = smoothstep(0.10, 0.72, i.color.a);
                    half3 rock = half3(0.038h, 0.017h, 0.014h) * (0.5h + crust);
                    half3 molten = half3(0.74h, 0.055h, 0.004h) * smoothstep(0.43, 0.73, crust);
                    molten += half3(1.65h, 0.39h, 0.022h) * hot;
                    return half4(GrimTonemapACES(rock + molten * (0.24h + 0.76h * pool)), 0.99h);
                }
                float e = 0.5 / max(_RippleScale, 0.001);
                float h0 = height(p), hx = height(p + float2(e, 0)), hz = height(p + float2(0, e));
                float3 nOS = normalize(float3(-(hx - h0) * _RippleStrength * 4, 1, -(hz - h0) * _RippleStrength * 4));
                nOS.xz *= lerp(1.0h, resolved * (_SurfaceEra < 3 ? 0.60h : 1.0h), saturate(_GrimMini));
                float3 n = normalize(TransformObjectToWorldNormal(nOS));
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light main = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half depth = saturate(i.color.a);
                half sc = saturate(_StylizedCartoon);
                half gm = saturate(_GrimMini);

                // 写实下使用基于水深的 Beer-Lambert 指数吸收，俯视浅处透出卵石河床，深处自然沉稳
                half beer = 1.0h - exp(-depth * 3.2h);
                half4 body = lerp(_ShallowColor, _DeepColor, lerp(smoothstep(0.0, lerp(0.9, 0.72, sc), depth), beer, gm));
                // 浅水的透光带与深槽的冷色吸收。
                half shelf = 4.0h * beer * (1.0h - beer);
                body.rgb *= lerp(half3(1, 1, 1), half3(0.76h, 1.12h, 1.22h), gm);
                body.rgb += half3(0.012h, 0.052h, 0.044h) * shelf * gm;
                half ndv = saturate(dot(n, v));
                half fresCartoon = pow(1.0h - ndv, lerp(4.0h, 3.0h, sc));
                half fresPhys = 0.02h + 0.98h * pow(1.0h - ndv, 5.0h);
                half fres = lerp(fresCartoon, fresPhys, gm);

                float3 rVec = reflect(-v, n);
                half3 envSky = gm > 0.001h ? GrimEnvIBL(rVec, 0.05h) : _SkyColor.rgb;
                half3 reflectCol = lerp(_SkyColor.rgb * lerp(0.5h, 0.72h, sc), envSky * 0.95h, gm);
                half3 col = body.rgb * (lerp(0.55h, 0.72h, sc) * (1.0h - gm) + 0.36h * gm + 0.38h * main.color * main.shadowAttenuation) + reflectCol * fres;

                float3 hv = normalize(main.direction + v);
                half glint = pow(saturate(dot(n, hv)), _Gloss);
                half toonGlint = lerp(glint, smoothstep(0.18, 0.34, glint) * 0.85 + glint * 0.45, sc * (1.0 - gm));
                col += main.color * half3(1.0, 0.96, 0.84) * lerp(toonGlint * 0.65h, glint * .11h * resolved, gm) * main.shadowAttenuation;

                half noiseRipple = vnoise(p * _RippleScale * 0.7 - _Time.y * _Flow.xy * 1.4);
                half foamBase = smoothstep(0.18, 0.02, depth) * (0.45 + 0.55 * noiseRipple);
                half foamCartoon = saturate(step(0.12, smoothstep(0.24, 0.03, depth) * (0.45 + 0.55 * noiseRipple)) * 0.85 + foamBase * 0.4);
                half foam = lerp(foamBase, foamCartoon, sc * (1.0 - gm)) * lerp(1.0h, 0.28h, gm);
                // 水深等值线被波纹打散，浅滩只留下断续的细浪。
                float crestDist = abs(depth - 0.135 - (noiseRipple - 0.5) * 0.15);
                float aa = max(0.012, fwidth(crestDist));
                half crest = (1.0 - smoothstep(0.012, 0.012 + aa, crestDist)) * (0.012 / aa);
                foam += gm * crest * smoothstep(0.34h, 0.70h, h0) * resolved * 0.48h;
                if (_SurfaceEra == 3)
                {
                    foam *= 0.10h;
                    col += half3(0.01h, 0.09h, 0.13h) * shelf * (0.65h + 0.35h * noiseRipple);
                }
                col = lerp(col, _FoamColor.rgb, foam * lerp(0.6h, 0.78h, sc));

                // Dispersing whitewater follows the local river axis from the impact.
                if (_SurfaceEra < 3 && p.y < -.30 && p.x > .52)
                {
                    float2 q = (p - float2(.61424,-.422))*100;
                    q.x += q.y*.244;
                    float radius = length(q*float2(.61,1));
                    float swirl = vnoise(q*1.6 + float2(.31,-1.95)*_Time.y);
                    float wash = vnoise(q*3.8 + float2(swirl*1.3, -3.9*_Time.y));
                    float d = radius + .9*(swirl-.5) + .6*(wash-.5);
                    half churn = 1-smoothstep(.52,2.35,d);
                    half drift = (1-smoothstep(1,8.4,q.y)) * smoothstep(-.7,1,q.y) *
                        (1-smoothstep(1.68,3.52,abs(q.x)));
                    float froth = vnoise(q*10.2 + float2(swirl*3.1, -5.2*_Time.y));
                    half bubble = smoothstep(.54,.73,.24*h0+.29*wash+.20*swirl+.27*froth);
                    half ring = smoothstep(.58,.96,sin(d*6.2-_Time.y*4.25+swirl*3.0)*.5+.5);
                    half lace = saturate(churn*(.20+.22*wash+.36*froth+.22*bubble)+drift*(.44*bubble+.13*ring*swirl));
                    col = lerp(col, half3(.038,.117,.115), .45h*drift);
                    col = lerp(col, half3(.47,.54,.53), lace);
                    foam = max(foam,lace);
                }
                half bank = smoothstep(0.28h, 0.0h, depth) * gm;
                if (_SurfaceEra < .5 && gm > .001h)
                {
                    // Broken silver light on the moving current, warmer visible shallows.
                    half flicker = smoothstep(.52h, .79h, .65h * h0 + .35h * noiseRipple) * resolved;
                    half eddy = smoothstep(.46h, .84h, h0) * smoothstep(.4h, .77h, noiseRipple);
                    col *= lerp(half3(1,1,1), half3(1.18h, .94h, .81h), gm);
                    col += half3(.029h, .030h, .028h) * shelf * gm;
                    col += half3(.055h,.060h,.065h) * (flicker * .36h + eddy * .35h) * gm
                        * (.43h + .57h * main.shadowAttenuation);
                }
                col *= 1.0h - bank * 0.25h;
                col = FieldGrade(GrimTonemapACES(col), 0.32h);
                half alpha = lerp(saturate(body.a + fres * 0.3 + foam * 0.42 + bank * 0.3), saturate(body.a + fres * 0.45h + foam * 0.18h), gm);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
