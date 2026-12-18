Shader "Hidden/WarTable/DesktopLens"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 p = uv * 2.0 - 1.0;
                // Leave the whole line of troops in focus, even at the edges of the frame.
                float blur = smoothstep(.36, 1.05, abs(p.y) + .07 * p.x * p.x);
                float2 radius = .009 * blur * float2(_BlitTexture_TexelSize.x * _BlitTexture_TexelSize.w, 1);
                float4 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0);
                if (blur > .015)
                {
                    float2 d = float2(1, 0);
                    [loop] for (int i = 1; i < 64; i++)
                    {
                        d = mul(float2x2(-.737369, -.675490, .675490, -.737369), d);
                        float2 offset = radius * d * sqrt(i * (1.0 / 64));
                        col += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + offset, 0);
                    }
                    col *= 1.0 / 64;
                }
                float3 c = col.rgb;
                // Broad sky fill for the shaded masonry, with a soft shoulder on polished armour.
                c = c * float3(1.17, 1.20, 1.14) + float3(.007, .010, .014);
                c = lerp(dot(c, float3(.2126, .7152, .0722)), c, 1.08);
                float3 high = max(c - .48, 0);
                c = min(c, .48) + high / (1 + high * 1.85);
                c *= 1 - .085 * dot(p, p);
                return half4(c, col.a);
            }
            ENDHLSL
        }
    }
}
