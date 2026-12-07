// 欧美卡通奇幻晴空渐变天穹（内半球渲染，支持深空时代切换色彩）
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

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor, _MidColor, _HorizonColor, _LowerColor, _SunColor;
                float4 _SunDir;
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

                // 四段式晴空垂直色彩插值：天顶 -> 中天 -> 暖霞地平 -> 底层云海蓝
                half3 upper = lerp(_MidColor.rgb, _ZenithColor.rgb, smoothstep(0.10, 0.72, h));
                half3 skyCol = lerp(_HorizonColor.rgb, upper, smoothstep(-0.04, 0.24, h));
                half3 col = lerp(_LowerColor.rgb, skyCol, smoothstep(-0.34, 0.02, h));

                // 柔和的高空丝状流云，增加奇幻天空透视层次
                if (h > 0.02)
                {
                    float2 skyUv = d.xz / (h + 0.35);
                    float wisp = vnoise(skyUv * 1.4 + float2(1.7, 3.1)) * 0.65 + vnoise(skyUv * 3.1 + float2(5.2, 2.4)) * 0.35;
                    half wispMask = smoothstep(0.56, 0.80, wisp) * smoothstep(0.02, 0.25, h) * (1.0 - smoothstep(0.55, 0.92, h));
                    col = lerp(col, lerp(_HorizonColor.rgb, half3(1.0, 1.0, 1.0), 0.75), wispMask * 0.22);
                }

                // 太阳光晕：增强暖阳侧照方向感
                float3 sdir = normalize(_SunDir.xyz);
                float sunDot = saturate(dot(d, sdir));
                half halo = pow(sunDot, 10.0) * 0.32 + pow(sunDot, 120.0) * 0.75;
                col += _SunColor.rgb * halo;

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
}
