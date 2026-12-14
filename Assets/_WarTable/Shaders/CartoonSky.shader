// 欧美晴空渐变 & 写实阴云战地全景双态天穹（内半球渲染，支持深空等时代切换色彩）
Shader "WarTable/CartoonSky"
{
    Properties
    {
        _ZenithColor ("天顶钴蓝", Color) = (0.22, 0.56, 0.92, 1)
        _MidColor ("中空蔚蓝", Color) = (0.48, 0.78, 0.98, 1)
        _HorizonColor ("地平暖霞", Color) = (0.96, 0.93, 0.82, 1)
        _LowerColor ("云海天蓝", Color) = (0.62, 0.78, 0.94, 1)
        _SunColor ("日光晕彩", Color) = (1.0, 0.95, 0.78, 1)
        _SunDir ("太阳方位向量", Vector) = (0.76, 0.50, 0.42, 0)
        _CloudOpacity ("流云不透明度", Range(0, 1)) = 0.22
        _StarField ("星空", Range(0, 1)) = 0
        _DistantHills ("桌面远山", Range(0, 1)) = 0
        _UseEnvSky ("写实阴云全景混合", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Background" "Queue"="Background" "RenderPipeline"="UniversalPipeline" "PreviewType"="Skybox" }
        Cull Front
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "CartoonSkyForward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "WarTableGrim.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor, _MidColor, _HorizonColor, _LowerColor, _SunColor;
                float4 _SunDir;
                half _CloudOpacity, _UseEnvSky, _DistantHills, _StarField;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirOS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dirOS = v.positionOS.xyz;
                return o;
            }

            float hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 43.21);
                return frac(p.x * p.y);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(hash21(i), hash21(i + float2(1.0, 0.0)), f.x),
                    lerp(hash21(i + float2(0.0, 1.0)), hash21(i + float2(1.0, 1.0)), f.x),
                    f.y);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dirOS);
                float h = d.y;

                // 四段式程序渐变天穹（卡通 / 深空 / 未来时代沿用各自调色板）
                half3 upper = lerp(_MidColor.rgb, _ZenithColor.rgb, smoothstep(0.10, 0.72, h));
                half3 skyCol = lerp(_HorizonColor.rgb, upper, smoothstep(-0.04, 0.24, h));
                half3 col = lerp(_LowerColor.rgb, skyCol, smoothstep(-0.34, 0.02, h));

                if (h > 0.02)
                {
                    float2 skyUv = d.xz / (h + 0.35);
                    float wisp = vnoise(skyUv * 1.4 + float2(1.7, 3.1)) * 0.65 + vnoise(skyUv * 3.1 + float2(5.2, 2.4)) * 0.35;
                    half wispMask = smoothstep(0.56, 0.80, wisp) * smoothstep(0.02, 0.25, h) * (1.0 - smoothstep(0.55, 0.92, h));
                    col = lerp(col, lerp(_HorizonColor.rgb, half3(1.0, 1.0, 1.0), 0.75), wispMask * _CloudOpacity);
                }

                float3 sdir = normalize(_SunDir.xyz);
                float sunDot = saturate(dot(d, sdir));
                half halo = pow(sunDot, 10.0) * 0.32 + pow(sunDot, 120.0) * 0.75;
                col += _SunColor.rgb * halo;

                // 写实中古战地模式下直接叠加真实全景阴云 Cubemap（与金属/溪流 IBL 倒影严丝合缝）
                half envBlend = saturate(_GrimMini) * saturate(_UseEnvSky);
                if (envBlend > 0.001h && _WTEnvIntensity > 0.01h)
                {
                    half3 realSky = SAMPLE_TEXTURECUBE_LOD(_WTEnvCube, sampler_WTEnvCube, d, 0.0h).rgb;
                    col = lerp(col, realSky, envBlend);
                }

                // 方向空间三维格点避免经纬贴图的接缝，用像素足迹稳定细小星点。
                if (_StarField > 0.0h)
                {
                    float3 cell = d * 72.0;
                    float3 id = floor(cell);
                    float seed = hash21(id.xy + id.z * float2(13.1, 7.7));
                    float dist = length(frac(cell) - 0.5);
                    float width = clamp(length(fwidth(cell)) * 0.45, 0.055, 0.36);
                    half star = smoothstep(0.82, 1.0, seed) * (1.0 - smoothstep(0.0, width, dist));
                    col += half3(0.68h, 0.83h, 1.0h) * star * _StarField * min(1.0, 0.1 / width);
                }
                // 桌面俯视时视线低于地平线。沿水平单位圆采样，环绕沙盘时没有接缝。
                if (_DistantHills > 0.0h && h < 0.14 && h > -0.36)
                {
                    float2 bearing = normalize(d.xz);
                    float crags = vnoise(bearing * 88.0) * 0.009 + vnoise(bearing * 155.0) * 0.004;
                    float ridge = crags + vnoise(bearing * 7.0 + 12.0) * 0.12 + vnoise(bearing * 24.0) * 0.038;
                    float foothill = crags + vnoise(bearing * 10.0 + 8.0) * 0.095 + vnoise(bearing * 37.0) * 0.024;
                    half farMask = 1.0 - smoothstep(-0.012, 0.012, h + 0.09 - ridge);
                    half nearMask = 1.0 - smoothstep(-0.006, 0.006, h + 0.17 - foothill);
                    half haze = smoothstep(-0.35, -0.15, h) * _DistantHills;
                    col = lerp(col, half3(0.135h, 0.16h, 0.19h), farMask * haze * 0.64h);
                    col = lerp(col, half3(0.052h, 0.078h, 0.096h), nearMask * haze * 0.78h);
                }
                col = GrimTonemapACES(col);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
