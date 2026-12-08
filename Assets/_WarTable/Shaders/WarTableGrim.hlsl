// 《将军沙盘》战锤实体涂装（Grim Diorama）共用函数（12-08）
// 全部是 ALU，不加任何贴图采样：PICO Single-Pass 下 60~100 个单位同屏也不涨带宽。
//  - 墨洗（Nuln Oil Wash）：贴图里越暗的笔触（甲片接缝、衣褶、砖缝）沉得越深
//  - 屏幕空间带符号曲率：凸棱 → 冷白干扫磨损高光（Dry-Brush Edge Wear），凹槽 → 墨洗沉积
//  - 极简 GGX（URP 移动端同款近似）：钢甲锐利冷白高光 / 青铜暗金高光 / 皮布哑光，靠粗糙度分级拉开材质
#ifndef WARTABLE_GRIM_INCLUDED
#define WARTABLE_GRIM_INCLUDED

half _GrimMini;        // 0 = 原童话卡通手办，1 = 战锤写实微缩涂装（BoardLook.grimMini）
half4 _GrimWash;       // 墨洗暗部色
half _GrimEdgeWear;    // 棱边磨损强度
half _GrimWashDepth;   // 墨洗凹槽压暗强度

half GrimWashAO(half luma)
{
    return lerp(1.0h, lerp(0.6h, 1.0h, smoothstep(0.04h, 0.36h, luma)), _GrimWashDepth);
}

// 每像素法线沿屏幕方向的转角（带符号）：> 0 凸棱，< 0 凹槽。平面上恒为 0，只在棱边 / 圆角处起作用
half GrimCurvature(float3 n, float3 dpx, float3 dpy)
{
    float3 dnx = ddx(n), dny = ddy(n);
    float kx = dot(dnx, dpx) * rsqrt(max(dot(dpx, dpx), 1e-14));
    float ky = dot(dny, dpy) * rsqrt(max(dot(dpy, dpy), 1e-14));
    return (half)clamp((kx + ky) * 2.2, -1.0, 1.0);
}

// perceptualRough：0.3 钢 / 0.42 青铜 / 0.85 皮布石；返回已乘 NdotL 前的高光项（已压到移动端 half 安全范围）
half GrimSpec(float3 n, float3 l, float3 v, half perceptualRough)
{
    float3 h = SafeNormalize(l + v);
    half nh = saturate(dot(n, h));
    half lh = saturate(dot(l, h));
    half r = max(perceptualRough * perceptualRough, 0.045h);
    half a2 = r * r;
    half d = nh * nh * (a2 - 1.0h) + 1.00001h;
    half s = a2 / ((d * d) * max(0.1h, lh * lh) * (r * 4.0h + 2.0h));
    return clamp(s, 0.0h, 24.0h);
}

#endif
