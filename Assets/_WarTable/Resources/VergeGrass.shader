Shader "WarTable/VergeGrass"
{
    Properties
    {
        _RootShade ("Root contact", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-59" }
        Pass
        {
            Name "Verge"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "../Shaders/WarTableGrim.hlsl"
            #include "../Shaders/WarTableFogOfWar.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _RootShade;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 world : TEXCOORD0;
                half4 color : TEXCOORD1;
                half fog : TEXCOORD2;
                half shade : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.world);

                // The mesh is in board yards. Use projected size so changing the
                // table scale, field of view or eye resolution also changes LOD.
                float yard = length(TransformObjectToWorldDir(float3(0,1,0),false));
                float pixels = yard * .5 * _ScaledScreenParams.y * abs(UNITY_MATRIX_P._m11)
                             / max(.0001, o.positionCS.w);
                half detail = smoothstep(14.0, 54.0, pixels);
                half opacity;
                bool tuft = v.uv.x > .25;
                // Clip fully faded geometry before rasterization. Keep xy/w
                // intact so triangles crossing the transition cannot stretch.
                if ((tuft && _RootShade.a == 0 && pixels > 56.0) || (!tuft && pixels < 12.0))
                {
                    o.positionCS.z = -2.0 * abs(o.positionCS.w);
                    return o;
                }
                if (tuft)
                {
                    // Grounded colour with the same falloff as the root shadow.
                    opacity = (1.0h-detail) * v.uv.y * .60h;
                    o.shade = v.uv.y * _RootShade.a;
                }
                else
                {
                    // UV stores the signed offset from the blade centreline.
                    // Broaden a hairline with a matching reduction in opacity.
                    float width = 2.0 * length(v.uv) * pixels;
                    float coverage = saturate(width / 1.35);
                    float growth = rcp(max(.25,coverage)) - 1.0;
                    o.world += TransformObjectToWorldDir(float3(v.uv.x,0,v.uv.y),false) * growth;
                    o.positionCS = TransformWorldToHClip(o.world);
                    opacity = detail * coverage;
                }

                // Matte lighting shared by the two sides. No per-pixel edge
                // wear or screen-space stippling on the subpixel leaves.
                half3 n = TransformObjectToWorldNormal(v.normalOS);
                Light sun = GetMainLight();
                half diffuse = saturate(dot(n,sun.direction)*.74h+.26h);
                half3 albedo = v.color.rgb;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    albedo = SRGBToLinear(albedo);
                #endif
                half3 lighting = sun.color * diffuse + SampleSH(n)*.58h + _GrimWash.rgb*.2h;
                o.color = half4(albedo * lighting * (tuft ? .34h : .79h), opacity);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 col = i.color.rgb;
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    col *= lerp(.42h,1.0h,MainLightRealtimeShadow(TransformWorldToShadowCoord(i.world)));
                #endif
                col = ApplyWarTableFogOfWar(col,i.world,0.0h);
                col = FieldGrade(GrimTonemapACES(MixFog(col,i.fog)),.24h);
                // Premultiplied source-over. Only the uncovered fraction of
                // the contact shadow contributes, even in the LOD transition.
                half behind = i.shade * (1.0h - i.color.a);
                return half4(StudyAir(col,i.world) * i.color.a + _RootShade.rgb * behind,
                             i.color.a + behind);
            }
            ENDHLSL
        }
    }
}
