Shader "WarTable/Woodland"
{
    Properties
    {
        [MainTexture] _WoodlandMap ("Bark and sprays", 2D) = "white" {}
        _WorldTint ("Season", Color) = (1,1,1,1)
        _Cutoff ("Coverage", Range(0,1)) = 0.38
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Cull Off
        ZWrite On
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "WarTableGrim.hlsl"
        #include "WarTableFogOfWar.hlsl"
        half _WTRainOn;
        TEXTURE2D(_WoodlandMap); SAMPLER(sampler_WoodlandMap);
        CBUFFER_START(UnityPerMaterial)
            half4 _WorldTint;
            half _Cutoff;
        CBUFFER_END
        struct Input
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct V
        {
            float4 pos : SV_POSITION;
            float2 uv : TEXCOORD0;
            float3 world : TEXCOORD1;
            half3 normal : TEXCOORD2;
            half4 tint : COLOR;
            half fog : TEXCOORD3;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        // The wind acts on the branch tips. Its amplitude is in board space so the
        // depth, shadow and stereo views agree at every physical table size.
        V vert(Input a)
        {
            UNITY_SETUP_INSTANCE_ID(a);
            V o = (V)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            float3 axis = normalize(TransformObjectToWorldDir(float3(1,0,0)));
            float seed = dot(axis, float3(7.73, 0, 11.29));
            float3 p = a.positionOS.xyz;
            float wave = sin(_Time.y * 1.62 + seed + p.y * 39);
            p.xz += float2(0.00027,0.00013) * wave * a.color.a;
            o.world = TransformObjectToWorld(p);
            o.pos = TransformWorldToHClip(o.world);
            o.normal = TransformObjectToWorldNormal(a.normalOS);
            o.tint = a.color;
            o.tint.rgb *= 1.0h + 0.105h * sin(seed*2.5);
            // Stable variation per crown, anchored to each tree's local orientation.
            half patch = .5h + .5h * sin(seed * 1.17);
            o.tint.rgb *= lerp(half3(1,1,1),lerp(half3(.83h,.96h,.91h),half3(1.28h,1.15h,.79h),patch),
                               saturate(a.color.a*4) * _WTRainOn * _GrimMini);
            #if defined(SHADER_API_MOBILE) && !defined(_MAIN_LIGHT_SHADOWS) && !defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                // With the board's baked shadows, light each spray before rasterizing
                // its overlapping leaf cards. Alpha coverage still uses the full atlas.
                Light sun = GetMainLight();
                half ndl = dot(o.normal, sun.direction);
                half leaf = saturate(a.color.a * 4);
                half wrap = lerp(saturate(ndl), saturate(.36h + ndl * .64h), leaf);
                half trans = leaf * saturate(-ndl) * .20h;
                half3 diffuse = half3(.21h,.235h,.26h) * (.80h + .24h * o.normal.y) + SampleSH(o.normal) * .28h;
                diffuse += sun.color * (wrap + half3(.96h,1,.66h)*trans);
                o.tint.rgb *= diffuse * (1 + leaf * _WTRainOn * _GrimMini * (.31h * wrap - .11h));
            #endif
            o.uv = a.uv;
            o.fog = ComputeFogFactor(o.pos.z);
            return o;
        }
        half4 sampleTwig(float2 uv)
        {
            half4 tex = SAMPLE_TEXTURE2D(_WoodlandMap,sampler_WoodlandMap,uv);
            clip(tex.a - _Cutoff);
            return tex;
        }
        half4 depth(V i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            sampleTwig(i.uv);
            return 0;
        }
        ENDHLSL
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            half4 frag(V i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 base = sampleTwig(i.uv).rgb * i.tint.rgb * _WorldTint.rgb;
                // Keep needles cooler and less reflective than broad leaves.
                half pine = (1-step(0.5h,i.uv.x)) * (1-step(0.5h,i.uv.y));
                half3 albedo = base * lerp(half3(.76h,.78h,.86h),half3(.51h,.60h,.72h),pine);
                #if defined(SHADER_API_MOBILE) && !defined(_MAIN_LIGHT_SHADOWS) && !defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                half3 c = albedo;
                #else
                half3 n = normalize(i.normal);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                half ndl = dot(n, sun.direction);
                half leaf = saturate(i.tint.a*4);
                half wrap = lerp(saturate(ndl), saturate(0.36h + ndl*0.64h),leaf);
                half trans = leaf * saturate(-ndl) * 0.20h;
                half3 diffuse = half3(0.21h,0.235h,0.26h) * (0.80h+0.24h*n.y) + SampleSH(n)*0.28h;
                diffuse += sun.color * sun.shadowAttenuation * (wrap + half3(0.96h,1,0.66h)*trans);
                albedo *= 1 + leaf * _WTRainOn * _GrimMini * (.31h * wrap * sun.shadowAttenuation - .11h);
                half3 c = ApplyWarTableFogOfWar(albedo*diffuse, i.world, 0);
                #endif
                return half4(StudyAir(FieldGrade(GrimTonemapACES(MixFog(c,i.fog)),.39h),i.world),1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex shadow
            #pragma fragment depth
            #pragma multi_compile_instancing
            float3 _LightDirection;
            V shadow(Input a)
            {
                V o = vert(a);
                o.pos = TransformWorldToHClip(ApplyShadowBias(o.world, o.normal, _LightDirection));
                return o;
            }
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depth
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
