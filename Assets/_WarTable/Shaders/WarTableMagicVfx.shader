// 欧美奇幻流动魔法与高光能量特效专用 Shader：
// 支持双纹理流动扭曲、核芯白热高光映射、侧视菲涅尔柔边消隐（告别硬直圆柱/锥体轮廓）、
// 纵端渐隐、软边溶解与 Single-Pass Stereo 双目立体渲染。
Shader "WarTable/MagicVfx"
{
    Properties
    {
        _MainTex ("主能量纹理", 2D) = "white" {}
        _NoiseTex ("流动扰动噪声", 2D) = "gray" {}
        _CoreColor ("高能白热芯色", Color) = (1, 0.98, 0.88, 1)
        _OuterColor ("魔法外沿主色", Color) = (0.25, 0.82, 1, 1)
        _BaseColor ("实例染色与淡出(MPB)", Color) = (1, 1, 1, 1)
        _ScrollSpeed ("UV滚动(xy主图,zw噪声)", Vector) = (0.15, -1.2, -0.35, -1.8)
        _Distort ("流动扭曲强度", Range(0, 0.35)) = 0.08
        _FresnelPower ("侧视柔边菲涅尔", Range(0, 5)) = 0
        _InvFresnel ("反向菲涅尔亮边(穹顶/气罩)", Range(0, 6)) = 0
        _VFade ("底/顶纵向柔化(x底,y顶)", Vector) = (0.08, 0.16, 0, 0)
        _RadialFade ("径向软边衰减", Range(0, 2)) = 0
        _CorePower ("芯色过渡锐度", Range(0.5, 6)) = 2.2
        _Intensity ("亮度倍率", Range(0.2, 4)) = 1.65
        _Dissolve ("溶解阈值", Range(0, 1)) = 0
        _DissolveSoft ("溶解软边", Range(0.02, 0.5)) = 0.18
        _EdgeGlow ("溶解亮边强度", Range(0, 4)) = 0
        _EdgeColor ("溶解亮边色", Color) = (1, 0.88, 0.45, 1)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+50" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_NoiseTex); SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float4 _NoiseTex_ST;
                half4 _CoreColor;
                half4 _OuterColor;
                half4 _BaseColor;
                float4 _ScrollSpeed;
                half _Distort;
                half _FresnelPower;
                half _InvFresnel;
                half4 _VFade;
                half _RadialFade;
                half _CorePower;
                half _Intensity;
                half _Dissolve;
                half _DissolveSoft;
                half _EdgeGlow;
                half4 _EdgeColor;
                half _SrcBlend;
                half _DstBlend;
                half _Cull;
            CBUFFER_END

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
                half4 color       : COLOR;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.color = (half4)v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                float2 nUv1 = TRANSFORM_TEX(i.uv, _NoiseTex) + _ScrollSpeed.zw * _Time.y;
                float2 nUv2 = TRANSFORM_TEX(i.uv, _NoiseTex) * 1.47 - _ScrollSpeed.zw * _Time.y * 0.65 + float2(0.31, 0.73);
                half n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, nUv1).r;
                half n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, nUv2).r;

                float2 mUv = TRANSFORM_TEX(i.uv, _MainTex) + _ScrollSpeed.xy * _Time.y + (float2(n1, n2) - 0.5) * _Distort;
                half mainSample = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, mUv).a;
                // 兼容灰度白底 R 通道纹理与 Alpha 通道纹理
                half mainR = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, mUv).r;
                mainSample = min(mainSample, mainR);

                half noiseMod = lerp(0.55h, 1.35h, n1 * 0.65h + n2 * 0.35h);
                half energy = saturate(mainSample * noiseMod);

                half fade = 1.0h;
                if (_VFade.x > 0.001h)
                    fade *= (half)smoothstep(0.0, (float)_VFade.x, i.uv.y);
                if (_VFade.y > 0.001h)
                    fade *= (half)smoothstep(0.0, (float)_VFade.y, 1.0 - i.uv.y);

                if (_RadialFade > 0.01h)
                {
                    float rDist = length(i.uv - 0.5) * 2.0;
                    float edgeStart = max(0.05, 1.0 - 0.28 * (float)_RadialFade);
                    fade *= (half)(1.0 - smoothstep(edgeStart, 1.0, rDist));
                }

                if (_FresnelPower > 0.01h || _InvFresnel > 0.01h)
                {
                    half ndv = abs(dot(normalize(i.normalWS), GetWorldSpaceNormalizeViewDir(i.positionWS)));
                    if (_FresnelPower > 0.01h)
                        fade *= pow(saturate(ndv), _FresnelPower);
                    if (_InvFresnel > 0.01h)
                    {
                        half rim = pow(1.0h - saturate(ndv), _InvFresnel);
                        fade *= rim;
                        energy = saturate(max(energy, rim * 0.72h));
                    }
                }

                half edgeAdd = 0.0h;
                if (_Dissolve > 0.001h)
                {
                    float soft = max(0.02, (float)_DissolveSoft);
                    float dThresh = lerp(-soft, 1.0 + soft, (float)_Dissolve);
                    float dField = saturate((float)n1 * 0.62 + (float)n2 * 0.23 + (float)energy * 0.15);
                    half dMask = (half)smoothstep(dThresh - soft, dThresh + soft, dField);
                    half edgeBand = (half)(smoothstep(dThresh - soft * 1.35, dThresh, dField)
                                        * (1.0 - smoothstep(dThresh, dThresh + soft * 0.65, dField)));
                    fade *= dMask;
                    edgeAdd = edgeBand * _EdgeGlow;
                }

                half coreT = pow(max(energy, 0.001h), _CorePower);
                half3 rampCol = lerp(_OuterColor.rgb, _CoreColor.rgb, coreT) * _Intensity + _EdgeColor.rgb * edgeAdd;
                half3 rgb = rampCol * _BaseColor.rgb * i.color.rgb;
                half alpha = saturate((energy * fade + edgeAdd * 0.35h * fade) * _BaseColor.a * i.color.a);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
