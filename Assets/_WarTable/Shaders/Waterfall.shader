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
                float2 current : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float2 current : TEXCOORD3;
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
                if (v.current.x < 0 && _Emissive < .14)
                {
                    float age=frac(-v.current.x + _Time.y*(1.43+.35*v.current.y));
                    float angle=v.current.x*8.79;
                    v.positionOS.xz+=float2(cos(angle),sin(angle)+.42)*(.015*age*v.current.y);
                    v.positionOS.y+=.036*age*(1-age)*v.current.y;
                }
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.current = v.current;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 uv = i.uv;
                float flow = _Time.y * _Speed;

                if (i.current.x < 0)
                {
                    float age=frac(-i.current.x+_Time.y*(1.43+.35*i.current.y));
                    float2 q=uv*2-1;
                    float alpha=saturate(1-dot(q,q))*4*age*(1-age);
                    return half4(.73,.81,.83,_Emissive<.14 ? .69*alpha : 0);
                }
                // Mesh UV1 identifies the currents at the source. The outer island
                // falls and emissive lava retain their separate material response.
                if (abs(i.current.y) > .01 && _Emissive < .14)
                {
                    float seed = i.current.x;
                    float width = abs(i.current.y);
                    bool inlet = i.current.y < 0;
                    float x = uv.x*width;
                    float t = uv.y;
                    float travel = t*6.5 - flow*2.7 + seed*3.74;
                    float n = vnoise(float2(x*3.4+seed,travel));
                    float curl = vnoise(float2(x*6.5 + n,travel*1.93));
                    float s = x + .038*(curl-.5) + .062*(n-.5);
                    float detail = vnoise(float2(s*36+seed,travel*3.3));
                    float aa = saturate(1.4 - fwidth(s)*27);
                    detail = lerp(.5,detail,aa);
                    float vein = vnoise(float2(s*6+seed,seed+.57*t));
                    float bubbly = vnoise(float2(s*13+curl,travel*5.2));
                    float edge = min(uv.x,1-uv.x);
                    float coverage = smoothstep(0,.145,edge + (n-.5)*.19 + (detail-.5)*.08);
                    float grain = vnoise(float2(s*58 + 1.73*seed,travel*7.5));
                    grain = lerp(.5,grain,saturate(1.62-fwidth(s)*47));
                    float fleck = curl*.18 + n*.14 + detail*.39 + grain*.29;
                    float density = smoothstep(.27,.75,vein*.65+fleck*.35);
                    float impact = smoothstep(.60,1,t)*(.34+.66*bubbly);
                    float air = smoothstep(.18,.83,t)*.14;
                    float froth = saturate(smoothstep(.36,.77,fleck)*.64 + air + impact*.52);
                    float film = density*.71+.09;
                    if(inlet)
                    {
                        // The pool at the step receives the upper current.
                        float eddy = smoothstep(.26,.66, .48*curl+.32*bubbly+.20*n);
                        froth = seed<4 ? .04+.17*eddy : .09+.47*eddy;
                        coverage *= 1-smoothstep(.89,1.06,t+.12*(curl-.5));
                        froth *= .63+.42*grain;
                        film = .92;
                        coverage *= smoothstep(0,.18,t);
                    }
                    half3 deep = half3(.067,.114,.119);
                    half3 bright = half3(.66,.72,.72);
                    half3 waterCol = lerp(deep,half3(.22,.29,.30),fleck*density);
                    waterCol = lerp(waterCol,bright,froth);
                    waterCol *= .66 + .24*saturate(dot(normalize(i.normalWS),GetMainLight().direction));
                    float alpha = coverage*saturate(film + .29*froth);
                    if(!inlet)
                    {
                        alpha = max(alpha,coverage*(1-smoothstep(.04,.24,t))*.77);
                        alpha *= (1-smoothstep(.88,1.04,t+.13*(curl-.5)));
                        alpha *= .69+.39*grain+.23*impact;
                    }
                    return half4(waterCol,alpha);
                }

                // Fine streams accelerate below the lip and break up at the plunge pool.
                float n1 = vnoise(float2(uv.x * _StreakScale.x, uv.y * _StreakScale.y - flow));
                float n2 = vnoise(float2(uv.x * _StreakScale.x * 1.9 + 3.7, uv.y * _StreakScale.y * 1.6 - flow * 1.35 + 1.9));
                float streak = n1 * 0.6 + n2 * 0.4;
                float water = 1.0 - smoothstep(.12,.4,_Emissive);
                float v = sqrt(uv.y + 0.04);
                float thin = vnoise(float2(uv.x*45 + n1, v*14 - flow*2.05));
                float spray = vnoise(float2(uv.x*79+n2*1.8, v*52 - flow*3.1));
                float fine = lerp(.5, spray, saturate(1.25 - fwidth(uv.x)*52));
                streak = lerp(streak, .32*streak + .46*thin + .22*fine, water);

                half bodyGrad = smoothstep(0.28, 0.72, streak);
                half4 body = lerp(_DeepColor, _ShallowColor, bodyGrad);

                // 顶部翻涌白沫、水帘锐利高光丝带、底部激起水雾浪花
                half crestFoam = smoothstep(0.18, 0.01, uv.y) * (0.65 + 0.35 * n2);
                half mistFoam = smoothstep(0.68, 0.94, uv.y) * (0.55 + 0.45 * n1);
                half ribbonFoam = smoothstep(0.60, 0.74, streak);
                half foam = saturate(crestFoam * 0.95 + mistFoam * 0.92 + ribbonFoam * 0.75);
                foam = lerp(foam, saturate(foam*.71 + .19*thin + mistFoam*fine*.62), water);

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
                alpha *= lerp(1, .56 + .44*smoothstep(.22,.55,streak),water);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
