#ifndef WARTABLE_FOG_OF_WAR_INCLUDED
#define WARTABLE_FOG_OF_WAR_INCLUDED

// 全局沙盘战争迷雾参数（放在 UnityPerMaterial 之外，确保 URP SRP Batcher 零打断）
// _WTFogMap 线性通道：R = 未探索浓度(0~1)，G = 无实时视野阴影浓度(0~1)，B = 核心战场羽化遮罩(0~1)
// _WTFogBounds：xy = 贴图覆盖半宽/半深（米），z = 全局开关(0=关, 1=开)
TEXTURE2D(_WTFogMap);
SAMPLER(sampler_WTFogMap);
float4 _WTFogBounds;
float4x4 _WTBoardWorldToLocal;

float wt_fog_hash21(float2 p)
{
    p = frac(p * float2(127.1, 311.7));
    p += dot(p, p + 43.21);
    return frac(p.x * p.y);
}

float wt_fog_vnoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(
        lerp(wt_fog_hash21(i), wt_fog_hash21(i + float2(1.0, 0.0)), f.x),
        lerp(wt_fog_hash21(i + float2(0.0, 1.0)), wt_fog_hash21(i + float2(1.0, 1.0)), f.x),
        f.y);
}

/// <summary>
/// 原生日光云影战争迷雾：直接在地形、石墙、箭楼、主堡及草木表面投下随微风飘动的高空清凉云影。
/// 无任何悬浮贴片与模型穿插，零额外 DrawCall。
/// </summary>
half3 ApplyWarTableFogOfWar(half3 col, float3 posWS, half isTerrain)
{
    #if defined(SHADER_API_MOBILE)
    // FogOfWarView keeps the visual mask disabled. Unit visibility is handled in C#.
    return col;
    #else
    if (_WTFogBounds.z < 0.5)
        return col;

    // 转回当前沙盘本地米制坐标（支持 XR 随时拖拽/旋转/缩放沙盘而不偏移）
    float3 lp = mul(_WTBoardWorldToLocal, float4(posWS, 1.0)).xyz;
    float2 uv = lp.xz / max(float2(0.01, 0.01), _WTFogBounds.xy * 2.0) + 0.5;
    if (uv.x <= 0.001 || uv.x >= 0.999 || uv.y <= 0.001 || uv.y >= 0.999 || lp.y < -0.10 || lp.y > 0.26)
        return col;

    half3 f = SAMPLE_TEXTURE2D(_WTFogMap, sampler_WTFogMap, uv).rgb;
    half hFade = 1.0h - (half)smoothstep(0.14, 0.25, lp.y);
    half arena = f.b * hFade;
    if (arena <= 0.004h || f.g <= 0.004h)
        return col;

    // 基于沙盘本地 XZ 的高空游云投影纹理，随微风缓缓飘动
    float2 cp = lp.xz * 6.8;
    float2 tMove = float2(_Time.y * 0.042, _Time.y * 0.024);
    float c1 = wt_fog_vnoise(cp + tMove);
    float c2 = wt_fog_vnoise(cp * 2.15 - tMove * 1.35 + float2(7.3, 4.1));
    float cloudDapple = c1 * 0.65 + c2 * 0.35;

    // 轻微破除圆形与方格轮廓感，使云影边界呈柔和波纹过渡
    float shroudSoft = saturate(f.g + (cloudDapple - 0.5) * 0.14 * saturate(f.g * 2.5));
    half shadowWeight = (half)(shroudSoft * arena);
    half unexpWeight = (half)(saturate(f.r) * arena);

    // 柔和天光阴影：适度降饱和 + 晴空冷青蓝滤镜 + 未探深荫/已探薄荫分层，不脏不黑
    half luma = dot(col, half3(0.299h, 0.587h, 0.114h));
    half desatAmt = lerp(shadowWeight * 0.18h, 0.30h * arena, unexpWeight);
    half3 cooled = lerp(col, luma.xxx, desatAmt);

    half targetDark = lerp(0.56h, 0.44h, unexpWeight) + (half)(cloudDapple - 0.5) * 0.08h;
    half shadeMul = lerp(1.0h, targetDark, shadowWeight);

    half3 coolTone = lerp(half3(0.84h, 0.90h, 1.04h), half3(0.73h, 0.84h, 1.06h), unexpWeight);
    half3 tint = lerp(half3(1.0h, 1.0h, 1.0h), coolTone, shadowWeight);
    half3 shaded = cooled * tint * shadeMul;

    // 仅在地面日光与云影交界薄带轻轻溢出云缝金光，提高边界可读性又自然写实
    if (isTerrain > 0.5h)
    {
        half edgeBand = (half)(smoothstep(0.03, 0.14, shroudSoft) * (1.0 - smoothstep(0.16, 0.34, shroudSoft))) * arena;
        shaded += col * half3(0.15h, 0.11h, 0.04h) * edgeBand;
    }

    return shaded;
    #endif
}

#endif
