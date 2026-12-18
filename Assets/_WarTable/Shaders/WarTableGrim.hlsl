// 《将军沙盘》战锤写实物理渲染共用库（URP + PICO Single-Pass Stereo）
//  - 全部轻量内联 ALU + 可选全局 IBL 环境 Cubemap 采样，兼顾写实光影质感与 PICO 一体机 72Hz 帧率。
//  - 包含：墨洗暗槽压暗（GrimWashAO）、屏幕空间曲率磨损（GrimCurvature）、
//    GGX 微表面高光（GrimSpec）、粗糙度衰减菲涅尔（GrimFresnelRoughness）、
//    阴云战地 IBL 环境反射（GrimEnvIBL）、无贴图微凹凸法线扰动（GrimMicroBump）、
//    以及片元内联 ACES Filmic 色调映射（GrimTonemapACES，保留 Alpha 不破 MR 透视）。
#ifndef WARTABLE_GRIM_INCLUDED
#define WARTABLE_GRIM_INCLUDED

half _GrimMini;        // 0 = 原童话卡通手办，1 = 战锤写实微缩涂装（BoardLook.grimMini）
half4 _GrimWash;       // 墨洗暗部色
half _GrimEdgeWear;    // 棱边磨损强度
half _GrimWashDepth;   // 墨洗凹槽压暗强度

TEXTURECUBE(_WTEnvCube);
SAMPLER(sampler_WTEnvCube);
half _WTEnvIntensity;  // 0 = 退回物理三段渐变拟合，>0 采样 _WTEnvCube
half _WTAcesOn;        // 1 = 开启片元级 ACES Filmic 色调映射（零全屏 Pass、保 MR 透视 Alpha=0）
half _WTExposure;      // 写实曝光补偿（默认 1.12）

half GrimWashAO(half luma)
{
    return lerp(1.0h, lerp(0.64h, 1.0h, smoothstep(0.04h, 0.36h, luma)), _GrimWashDepth);
}

// 每像素法线沿屏幕方向的转角（带符号）：> 0 凸棱，< 0 凹槽。平面上恒为 0，只在棱边 / 圆角处起作用
half GrimCurvature(float3 n, float3 dpx, float3 dpy)
{
    float3 dnx = ddx(n), dny = ddy(n);
    float kx = dot(dnx, dpx) * rsqrt(max(dot(dpx, dpx), 1e-14));
    float ky = dot(dny, dpy) * rsqrt(max(dot(dpy, dpy), 1e-14));
    return (half)clamp((kx + ky) * 2.0, -1.0, 1.0);
}

// perceptualRough：0.3 钢 / 0.42 青铜 / 0.85 皮布石；返回已乘 NdotL 前的微表面高光项（压到移动端 half 安全范围）
half GrimSpec(float3 n, float3 l, float3 v, half perceptualRough)
{
    float3 h = SafeNormalize(l + v);
    half nh = saturate(dot(n, h));
    half lh = saturate(dot(l, h));
    half r = max(perceptualRough * perceptualRough, 0.045h);
    half a2 = r * r;
    half d = nh * nh * (a2 - 1.0h) + 1.00001h;
    half s = a2 / ((d * d) * max(0.1h, lh * lh) * (r * 4.0h + 2.0h));
    return clamp(s, 0.0h, 16.0h);
}

// Schlick-Lagarde 粗糙度衰减菲涅尔反射率：避免哑光石土布料在掠射角泛白，让钢甲与水面呈现真实物理反射边缘
half3 GrimFresnelRoughness(half ndv, half3 f0, half rough)
{
    half3 maxR = max((1.0h - rough).xxx, f0);
    return f0 + (maxR - f0) * pow(saturate(1.0h - ndv), 5.0h);
}

// 真实阴云战地 IBL 环境反射：有 _WTEnvCube 时按粗糙度 Mip 采样全景立方图，否则使用物理三段渐变拟合
half3 GrimEnvIBL(float3 rVec, half rough)
{
    if (_WTEnvIntensity > 0.01h)
    {
        return SAMPLE_TEXTURECUBE_LOD(_WTEnvCube, sampler_WTEnvCube, rVec, rough * 5.2h).rgb * _WTEnvIntensity;
    }
    half up = (half)rVec.y;
    half3 ground = half3(0.08h, 0.075h, 0.068h);
    half3 horizon = half3(0.36h, 0.35h, 0.33h);
    half3 zenith = half3(0.19h, 0.22h, 0.27h);
    half3 lower = lerp(ground, horizon, smoothstep(-0.45h, 0.02h, up));
    return lerp(lower, zenith, smoothstep(0.02h, 0.72h, up));
}

// 零额外采样的屏幕空间明暗微凹凸法线扰动（按像素脚印限幅抑制 VR 闪烁）
float3 GrimMicroBump(float3 nGeo, float3 posWS, half luma, half strength)
{
    #if defined(SHADER_API_MOBILE)
    // Screen-space derivatives on subpixel triangles crawl as the two eyes move.
    // Preserve the authored normal maps, skip synthetic relief on mobile.
    return nGeo;
    #else
    if (strength <= 0.001h) return nGeo;
    float3 dPdx = ddx(posWS);
    float3 dPdy = ddy(posWS);
    float dLdx = ddx((float)luma);
    float dLdy = ddy((float)luma);
    float3 r1 = cross(dPdy, nGeo);
    float3 r2 = cross(nGeo, dPdx);
    float det = dot(dPdx, r1);
    float3 surfGrad = sign(det) * (dLdx * r1 + dLdy * r2);
    float gradScale = 1.0 / (max(abs(det), 1e-6) * 0.25 + 1.0);
    // 像素级微粒随距离自动淡出，防止头显远看闪点
    float aa = saturate(1.4 - length(fwidth(posWS)) * 8.0);
    return normalize(nGeo - clamp(surfGrad * gradScale, -0.42, 0.42) * strength * (0.35 + 0.65 * aa));
    #endif
}

// 片元内联 Narkowicz ACES Filmic 色调映射：只作用于 RGB，绝不改动 Alpha，兼容 PICO MR 透明背景
half3 GrimTonemapACES(half3 col)
{
    if (_GrimMini <= 0.5h || _WTAcesOn <= 0.5h) return col;
    half exp = _WTExposure > 0.01h ? _WTExposure : 1.12h;
    half3 x = max(col * exp, 0.0h);
    // Keep a finite slope near black and a soft shoulder on sunlit metal.
    // Zero input remains black, including the passthrough background.
    return saturate((x * (2.13h * x + 0.132h)) / (x * (2.43h * x + 0.62h) + 0.14h));
}

// Grade after the film curve so dark ochres and deep greens retain shadow colour.
// This is only used on scenery, leaving the orders, flags and character cues intact.
half3 FieldGrade(half3 c, half amount)
{
    half l = dot(c,half3(.2126h,.7152h,.0722h));
    // Separate earth, foliage and stone around the field's mid-grey (linear 0.07).
    // Scale RGB together. Keep shadow detail and roll the gain off before highlights.
    half gain = lerp(.86h, 1.12h, smoothstep(.018h, .126h, l));
    gain = lerp(gain, 1.0h, smoothstep(.16h, .48h, l));
    half3 grade = lerp(c,l.xxx,amount * .76h);
    grade *= half3(.97h,.995h,1.02h) * gain;
    grade += half3(.004h,.005h,.007h) * saturate(1.0h-5.0h*l);
    return lerp(c,grade,_GrimMini);
}

// Optional air perspective for the desktop lens study. The preview camera sets
// the clear plane; keep the player's headset and the board light bake untouched.
float4 _WTStudyAir;
half3 StudyAir(half3 color, float3 ws)
{
    // xyz is the preview direction divided by table scale. A zero vector
    // disables the effect in normal play, including stereo rendering.
    float depth = dot(float4(ws, 1.0), _WTStudyAir);
    half amount = .19h * smoothstep(.095, .46, depth);
    return lerp(color, half3(.32h,.367h,.389h), amount);
}

#endif
