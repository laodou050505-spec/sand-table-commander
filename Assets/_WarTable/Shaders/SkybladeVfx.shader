// 大天使破界圣剑专属着色器（支持流光符文脉动、贯地白金脉冲与自剑尖向上熔金溶解退场）
Shader "WarTable/SkybladeVfx"
{
    Properties
    {
        _BaseMap ("圣剑贴图", 2D) = "white" {}
        _BaseColor ("主染色", Color) = (1, 1, 1, 1)
        _ShadowColor ("暗部冷影色", Color) = (0.18, 0.22, 0.36, 1)
        _RimColor ("剑身边缘辉光色", Color) = (0.45, 0.90, 1.0, 1)
        _RimStrength ("边缘辉光强度", Range(0, 3)) = 0.85
        _RuneGlowColor ("符文与宝石流光色", Color) = (0.35, 0.88, 1.0, 1)
        _ImpactPulse ("贯地脉冲倍率", Range(0, 2)) = 0.0
        _SweepSpeed ("符文下流扫光速度", Float) = 6.5
        _Gloss ("金属清漆高光", Range(0, 1.5)) = 0.72
        _Ambient ("环境基础亮度", Range(0, 1.5)) = 0.68
        _Dissolve ("溶解进度(0实体->1熔解)", Range(0, 1)) = 0.0
        _DissolveEdgeColor ("熔边灼热高光色", Color) = (1.0, 0.82, 0.32, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("剔除模式", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "SkybladeForward"
            Tags { "LightMode"="UniversalForward" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _ShadowColor;
                half4 _RimColor;
                half4 _RuneGlowColor;
                half4 _DissolveEdgeColor;
                half _RimStrength;
                half _ImpactPulse;
                float _SweepSpeed;
                half _Gloss;
                half _Ambient;
                half _Dissolve;
                half _Cull;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float3 localPos   : TEXCOORD3;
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
                o.localPos = v.positionOS.xyz;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);

                half edgeGlow = 0.0h;
                if (_Dissolve > 0.001h)
                {
                    float n3 = 0.5
                        + 0.25 * sin(i.localPos.x * 26.0 + i.localPos.y * 19.0)
                        + 0.15 * cos(i.localPos.y * 34.0 - i.localPos.z * 29.0)
                        + 0.10 * sin(i.localPos.z * 43.0 + i.localPos.x * 31.0);
                    float dField = saturate(saturate(i.localPos.y) * 0.72 + n3 * 0.28);
                    float cut = (float)_Dissolve * 1.12 - 0.04;
                    float diff = dField - cut;
                    clip(diff);
                    edgeGlow = (half)(1.0 - smoothstep(0.0, 0.085, diff));
                }

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb;

                Light mainLight = GetMainLight();
                half3 N = normalize(i.normalWS);
                half3 V = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half3 L = normalize(mainLight.direction);
                half3 H = normalize(L + V);

                half ndl = dot(N, L) * 0.5h + 0.5h;
                half ramp = smoothstep(0.32h, 0.74h, ndl);
                half3 diffuse = lerp(_ShadowColor.rgb, mainLight.color * 1.05h, ramp);
                half3 lit = albedo * (diffuse + _Ambient * 0.55h);

                // 圣洁金属高光与晴空边缘勾边
                half ndh = saturate(dot(N, H));
                half spec = pow(ndh, 36.0h) * _Gloss;
                half rim = pow(1.0h - saturate(dot(N, V)), 2.5h) * (_RimStrength + _ImpactPulse * 0.85h);

                // 自动提取剑身蓝色圣辉符文掩码并叠加向下流动扫光
                half runeMask = saturate((tex.b - max(tex.r, tex.g) * 0.85h) * 3.8h);
                float flowPhase = i.localPos.y * 14.0 + _Time.y * _SweepSpeed;
                half flowWave = (half)(0.55 + 0.45 * sin(flowPhase));
                half sweepBand = pow((half)saturate(sin(i.localPos.y * 4.5 + _Time.y * _SweepSpeed * 0.65)), 6.0h);
                half3 runeEmission = _RuneGlowColor.rgb * (runeMask * (0.95h + 0.75h * flowWave + _ImpactPulse * 1.2h) + sweepBand * 0.28h * (0.4h + _ImpactPulse));

                half3 col = lit + spec * half3(1.0h, 0.96h, 0.86h) + _RimColor.rgb * rim + runeEmission;
                col += _DissolveEdgeColor.rgb * (edgeGlow * 2.8h);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
}
