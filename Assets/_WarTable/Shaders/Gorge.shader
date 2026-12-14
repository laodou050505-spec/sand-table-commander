Shader "WarTable/Gorge"
{
    Properties
    {
        _Stone ("Strata", 2D) = "white" {}
        [Normal] _Grain ("Fissures", 2D) = "bump" {}
        [HideInInspector] _SurfaceEra ("Era", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "WarTableGrim.hlsl"
            TEXTURE2D(_Stone); SAMPLER(sampler_Stone);
            TEXTURE2D(_Grain); SAMPLER(sampler_Grain);
            CBUFFER_START(UnityPerMaterial)
                float _SurfaceEra;
            CBUFFER_END
            struct A { float4 p:POSITION; float3 n:NORMAL; half4 c:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct V { float4 p:SV_POSITION; float3 obj:TEXCOORD0; float3 ws:TEXCOORD1; float3 n:TEXCOORD2; half4 c:COLOR; UNITY_VERTEX_OUTPUT_STEREO };
            V vert(A a)
            {
                V o=(V)0;
                UNITY_SETUP_INSTANCE_ID(a);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.obj=a.p.xyz; o.ws=TransformObjectToWorld(o.obj);
                o.p=TransformWorldToHClip(o.ws); o.n=a.n; o.c=a.c;
                return o;
            }
            half4 frag(V i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n=normalize(i.n);
                float3 p=i.obj*14;
                p.y=(p.y+p.x*.14+p.z*.18)*1.58;
                half3 weights=n*n; weights*=weights; weights/=max(dot(weights,half3(1,1,1)),.001h);
                half3 stone=SAMPLE_TEXTURE2D(_Stone,sampler_Stone,p.zy).rgb*weights.x
                    +SAMPLE_TEXTURE2D(_Stone,sampler_Stone,p.xz).rgb*weights.y
                    +SAMPLE_TEXTURE2D(_Stone,sampler_Stone,p.xy).rgb*weights.z;
                half2 a=UnpackNormal(SAMPLE_TEXTURE2D(_Grain,sampler_Grain,p.zy)).xy*weights.x;
                half2 b=UnpackNormal(SAMPLE_TEXTURE2D(_Grain,sampler_Grain,p.xz)).xy*weights.y;
                half2 c=UnpackNormal(SAMPLE_TEXTURE2D(_Grain,sampler_Grain,p.xy)).xy*weights.z;
                half3 N=TransformObjectToWorldNormal(normalize(n+half3(b.x+c.x,a.y+c.y,a.x+b.y)*.83h));
                Light sun=GetMainLight(TransformWorldToShadowCoord(i.ws));
                half wet=i.c.b;
                half3 col=stone*half3(.72,.79,.83)*i.c.r;
                half moss=smoothstep(.22h,.8h,n.y)*smoothstep(.42h,.78h,i.c.a+stone.r*.7h);
                if(_SurfaceEra<3) col*=lerp(half3(1,1,1),half3(.68,.83,.45),moss);
                else col*= _SurfaceEra==4 ? half3(.76,.53,.49) : half3(.68,.81,.97);
                half3 Vw=SafeNormalize(GetWorldSpaceViewDir(i.ws));
                half rim=1-saturate(dot(N,Vw));
                half3 sky=SampleSH(N)*.67h+half3(.054,.072,.092);
                col*=lerp(half3(1,1,1),half3(.38,.49,.52),wet);
                col*=sky+sun.color*(.055h+.84h*saturate(dot(N,sun.direction)))*sun.shadowAttenuation;
                half glint=pow(saturate(dot(N,SafeNormalize(sun.direction+Vw))),46);
                col+=wet*(.09h*glint*sun.shadowAttenuation+half3(.04,.06,.076)*rim*rim);
                col*=i.c.g;
                return half4(FieldGrade(GrimTonemapACES(col),.29h),1);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
