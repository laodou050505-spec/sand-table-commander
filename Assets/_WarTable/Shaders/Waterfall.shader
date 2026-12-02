// 欧美卡通奇幻透明滚动瀑布水帘着色器（支持翠蓝瀑布与深空熔岩瀑布切换）
Shader "WarTable/Waterfall"
{
    Properties
    {
        _ShallowColor ("浅水亮青", Color) = (0.36, 0.88, 0.86, 0.88)
        _DeepColor ("深水碧蓝", Color) = (0.08, 0.46, 0.68, 0.95)
        _FoamColor ("浪花泡沫", Color) = (0.96, 0.99, 1.0, 1)
        _Speed ("流速", Float) = 1.65
        _StreakScale ("水痕尺度", Vector) = (12, 2.8, 0, 0)
        _Emissive ("自发光强度", Range(0, 2)) = 0.08
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-5" }

        Pass
        {
            Name "WaterfallForward"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor, _DeepColor, _FoamColor;
                float4 _StreakScale;
                float _Speed;
                half _Emissive;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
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

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float flow = _Time.y * _Speed;

                // 双层向下滚动的纵条纹噪声，塑造利落的欧美卡通水流条带
                float n1 = vnoise(float2(uv.x * _StreakScale.x, uv.y * _StreakScale.y - flow));
                float n2 = vnoise(float2(uv.x * _StreakScale.x * 1.9 + 3.7, uv.y * _StreakScale.y * 1.6 - flow * 1.35 + 1.9));
                float streak = n1 * 0.6 + n2 * 0.4;

                half bodyGrad = smoothstep(0.28, 0.72, streak);
                half4 body = lerp(_DeepColor, _ShallowColor, bodyGrad);

                // 顶部翻涌白沫、水帘锐利高光丝带、底部激起水雾浪花
                half crestFoam = smoothstep(0.18, 0.01, uv.y) * (0.65 + 0.35 * n2);
                half mistFoam = smoothstep(0.68, 0.94, uv.y) * (0.55 + 0.45 * n1);
                half ribbonFoam = smoothstep(0.60, 0.74, streak);
                half foam = saturate(crestFoam * 0.95 + mistFoam * 0.92 + ribbonFoam * 0.75);

                Light main = GetMainLight();
                float3 n = normalize(i.normalWS);
                half wrap = saturate(dot(n, main.direction) * 0.5 + 0.5);
                half lit = smoothstep(0.20, 0.75, wrap);

                half3 col = body.rgb * lerp(half3(0.68, 0.78, 0.94), half3(1.06, 1.03, 0.96), lit) * main.color;
                col += body.rgb * _Emissive;
                col = lerp(col, _FoamColor.rgb, foam * 0.90);

                // 左右边缘及最底端羽化渐隐，使水流自然没入深潭与云海
                half sideMask = smoothstep(0.0, 0.10, uv.x) * smoothstep(1.0, 0.90, uv.x);
                half botFade = smoothstep(1.0, 0.78, uv.y);
                half alpha = saturate((body.a + foam * 0.35) * sideMask * botFade);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
