"""离线生成战锤写实渲染所需的多尺度无缝法线贴图与阴云战地 HDRI 环境全景图。

所有生成贴图均写入 Assets/_WarTable/Art/Textures/Grim/：
1. 7 张 1024×1024 无缝切线空间法线贴图（*_n.png）：使用周期 2D FFT 多尺度带通分解高度场 + Scharr 算子，
   保证四边严格无缝，兼具宏观凹凸体积感与微观颗粒质感。
2. 1 张 1024×512 Equirectangular 写实阴云破晓战地全景图（grim_war_env.png）：
   基于 3D 球面多倍频 FBM 构建零接缝阴云层、破云暖阳辉光与湿地/远山暗调下半球，
   在 Unity 中导入为 Cubemap，同时驱动全场景 IBL 金属/水体反射与 1:1 沉浸模式真实天空。
"""

import pathlib
import numpy as np
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[2]
TEX_DIR = ROOT / "Assets" / "_WarTable" / "Art" / "Textures"
GRIM_DIR = TEX_DIR / "Grim"

NORMAL_TASKS = [
    (TEX_DIR / "grass_turf.png", GRIM_DIR / "grass_turf_n.png", 1.4),
    (TEX_DIR / "dry_turf.png", GRIM_DIR / "dry_turf_n.png", 1.5),
    (TEX_DIR / "dirt_path.png", GRIM_DIR / "dirt_path_n.png", 2.2),
    (TEX_DIR / "rock_face.png", GRIM_DIR / "rock_face_n.png", 3.0),
    (TEX_DIR / "river_bed.png", GRIM_DIR / "river_bed_n.png", 2.4),
    (GRIM_DIR / "grim_castle_wall.png", GRIM_DIR / "grim_castle_wall_n.png", 2.8),
    (GRIM_DIR / "grim_dressed_stone.png", GRIM_DIR / "grim_dressed_stone_n.png", 2.4),
]


def _periodic_gauss_blur(field: np.ndarray, sigma: float) -> np.ndarray:
    """使用周期 2D FFT 高斯低通滤波，保证边缘 100% 无缝且各向同性。"""
    h, w = field.shape
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    kernel = np.exp(-2.0 * (np.pi ** 2) * (sigma ** 2) * (fx ** 2 + fy ** 2))
    spec = np.fft.rfft2(field) * kernel
    return np.fft.irfft2(spec, s=(h, w))


def _srgb_to_linear_luma(img_rgb: np.ndarray) -> np.ndarray:
    """将 sRGB uint8/float RGB 图转为线性亮度高度近似。"""
    lin = np.power(np.clip(img_rgb, 0.0, 1.0), 2.2)
    return 0.2126 * lin[..., 0] + 0.7152 * lin[..., 1] + 0.0722 * lin[..., 2]


def generate_normal_map(src_path: pathlib.Path, dst_path: pathlib.Path, strength: float, size: int = 1024) -> None:
    """从漫反射贴图提取高/中/低三频混合高度场，并用周期 Scharr 算子生成切线空间法线贴图。"""
    if not src_path.exists():
        raise FileNotFoundError(f"缺少源贴图: {src_path}")

    im = Image.open(src_path).convert("RGB").resize((size, size), Image.Resampling.LANCZOS)
    luma = _srgb_to_linear_luma(np.asarray(im, dtype=np.float32) / 255.0)

    # 归一化亮度尺度，避免不同来源贴图整体反差差异导致凹凸深浅失衡
    mean = float(luma.mean())
    std = float(max(luma.std(), 1e-4))
    norm_luma = (luma - mean) / std

    # 多尺度细节层分离：高频保留颗粒微孔，中/低频保留石块砖缝与车辙凹陷
    b_hi = _periodic_gauss_blur(norm_luma, 1.4)
    b_mid = _periodic_gauss_blur(norm_luma, 5.5)
    b_lo = _periodic_gauss_blur(norm_luma, 18.0)

    hi_detail = norm_luma - b_hi
    mid_detail = b_hi - b_mid
    lo_detail = b_mid - b_lo

    height = hi_detail * 0.45 + mid_detail * 0.35 + lo_detail * 0.20

    # 3×3 周期 Scharr 微分核（权重 3/10/3 降低离散角度误差）
    h_p1x = np.roll(height, -1, axis=1)
    h_m1x = np.roll(height, 1, axis=1)
    h_p1y = np.roll(height, -1, axis=0)
    h_m1y = np.roll(height, 1, axis=0)

    h_p1x_p1y = np.roll(h_p1x, -1, axis=0)
    h_p1x_m1y = np.roll(h_p1x, 1, axis=0)
    h_m1x_p1y = np.roll(h_m1x, -1, axis=0)
    h_m1x_m1y = np.roll(h_m1x, 1, axis=0)

    dx = (3.0 * (h_p1x_m1y - h_m1x_m1y) + 10.0 * (h_p1x - h_m1x) + 3.0 * (h_p1x_p1y - h_m1x_p1y)) / 32.0
    # 图像行向下为 +y，而切线 UV +V（OpenGL 法线 +G）向上，因此对 row 差分取正使高处向上抬起
    dy = (3.0 * (h_m1x_p1y - h_m1x_m1y) + 10.0 * (h_p1y - h_m1y) + 3.0 * (h_p1x_p1y - h_p1x_m1y)) / 32.0

    nx = -dx * strength
    ny = dy * strength
    nz = np.ones_like(height, dtype=np.float32)

    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    nx *= inv_len
    ny *= inv_len
    nz = np.maximum(nz * inv_len, 1e-3)

    out_rgb = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, nz * 0.5 + 0.5], axis=-1)
    out_u8 = np.clip(np.round(out_rgb * 255.0), 0, 255).astype(np.uint8)
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(out_u8, mode="RGB").save(dst_path, format="PNG")
    print(f"[法线生成] {dst_path.relative_to(ROOT)} (strength={strength}, min_nz={nz.min():.3f})")


def _hash3(ix: np.ndarray, iy: np.ndarray, iz: np.ndarray) -> np.ndarray:
    """向量化 3D 整数格点伪随机哈希，返回 [0, 1]。"""
    n = ix * 15731 + iy * 789221 + iz * 1376312589
    n = (n << 13) ^ n
    m = (n * (n * n * 15731 + 789221) + 1376312589) & 0x7FFFFFFF
    return (m.astype(np.float32)) / 2147483647.0


def _vnoise3(p: np.ndarray) -> np.ndarray:
    """连续 3D 值噪声，直接定义在 3D 球面方向坐标上以确保 Equirectangular 零接缝。"""
    ip = np.floor(p).astype(np.int32)
    fp = p - ip
    u = fp * fp * (3.0 - 2.0 * fp)
    ix, iy, iz = ip[..., 0], ip[..., 1], ip[..., 2]
    ux, uy, uz = u[..., 0], u[..., 1], u[..., 2]

    c000 = _hash3(ix, iy, iz)
    c100 = _hash3(ix + 1, iy, iz)
    c010 = _hash3(ix, iy + 1, iz)
    c110 = _hash3(ix + 1, iy + 1, iz)
    c001 = _hash3(ix, iy, iz + 1)
    c101 = _hash3(ix + 1, iy, iz + 1)
    c011 = _hash3(ix, iy + 1, iz + 1)
    c111 = _hash3(ix + 1, iy + 1, iz + 1)

    x00 = c000 + (c100 - c000) * ux
    x10 = c010 + (c110 - c010) * ux
    x01 = c001 + (c101 - c001) * ux
    x11 = c011 + (c111 - c011) * ux
    y0 = x00 + (x10 - x00) * uy
    y1 = x01 + (x11 - x01) * uy
    return y0 + (y1 - y0) * uz


def _fbm3(p: np.ndarray, octaves: int = 5) -> np.ndarray:
    """3D 多倍频 FBM 分形云噪。"""
    val = np.zeros(p.shape[:-1], dtype=np.float32)
    amp = 0.52
    freq = 1.0
    for idx in range(octaves):
        val += amp * _vnoise3(p * freq + idx * 7.31)
        freq *= 2.07
        amp *= 0.5
    return val


def generate_war_env(dst_path: pathlib.Path, width: int = 1024, height: int = 512) -> None:
    """生成 1024×512 写实欧洲破云自然战地 Equirectangular 天穹环境图（匹配 29.5° 斜阳与冷暖天光反射）。"""
    u = (np.arange(width, dtype=np.float32) + 0.5) / width
    v = (np.arange(height, dtype=np.float32) + 0.5) / height  # 0=天顶, 1=天底
    uu, vv = np.meshgrid(u, v)

    theta = vv * np.pi
    phi = (uu - 0.5) * (2.0 * np.pi)
    dx = np.sin(theta) * np.sin(phi)
    dy = np.cos(theta)
    dz = np.sin(theta) * np.cos(phi)
    dirs = np.stack([dx, dy, dz], axis=-1)

    # 匹配场景太阳方向 normalize(-0.84, 0.52, 0.26)（约 29.5° 低角度午后斜阳）
    sun_dir = np.array([-0.84, 0.52, 0.26], dtype=np.float32)
    sun_dir /= np.linalg.norm(sun_dir)
    sun_dot = np.clip(np.sum(dirs * sun_dir[None, None, :], axis=-1), 0.0, 1.0)

    # 上半球压扁的云层透视向量，模拟高空层积自然破云
    sky_h = np.maximum(dy, 0.04)
    cloud_coord = np.stack([dx / (sky_h + 0.45), dy * 1.4, dz / (sky_h + 0.45)], axis=-1)
    warp = _fbm3(cloud_coord * 1.3 + 3.7, octaves=4)
    cloud_density = _fbm3(cloud_coord * 2.1 + warp[..., None] * 0.65, octaves=5)
    cloud_detail = _fbm3(cloud_coord * 5.8 - warp[..., None] * 0.4, octaves=3)

    # 清透欧洲自然蓝灰天穹：晴朗深蓝灰天顶 -> 柔润冷灰蓝中空 -> 微暖银灰晨霭地平线
    zenith_col = np.array([0.16, 0.24, 0.36], dtype=np.float32)
    mid_col = np.array([0.32, 0.40, 0.49], dtype=np.float32)
    horizon_col = np.array([0.52, 0.50, 0.46], dtype=np.float32)

    t_upper = np.clip((dy - 0.12) / 0.72, 0.0, 1.0)
    t_upper = t_upper * t_upper * (3.0 - 2.0 * t_upper)
    upper = mid_col * (1.0 - t_upper[..., None]) + zenith_col * t_upper[..., None]

    t_sky = np.clip((dy + 0.04) / 0.34, 0.0, 1.0)
    t_sky = t_sky * t_sky * (3.0 - 2.0 * t_sky)
    sky_base = horizon_col * (1.0 - t_sky[..., None]) + upper * t_sky[..., None]

    # 自然破云层次：透光薄云与温润日缘高光（减少沉闷黑铅云面积）
    thick = np.clip((cloud_density - 0.38) / 0.46, 0.0, 1.0)
    wisps = np.clip((cloud_detail - 0.34) / 0.46, 0.0, 1.0)
    dark_cloud = np.array([0.17, 0.21, 0.27], dtype=np.float32)
    silver_rim = np.array([0.68, 0.67, 0.63], dtype=np.float32) + np.array([0.30, 0.22, 0.11], dtype=np.float32) * (sun_dot[..., None] ** 3.0)

    cloud_col = dark_cloud * (1.0 - wisps[..., None] * 0.62) + silver_rim * (wisps[..., None] * 0.62)
    above_horizon = np.clip((dy + 0.02) / 0.20, 0.0, 1.0)
    sky = sky_base * (1.0 - thick[..., None] * 0.68 * above_horizon[..., None]) + cloud_col * (thick[..., None] * 0.68 * above_horizon[..., None])

    # 破云暖金日光散射与柔和辉光（不过曝白斑，提供金属铠甲/水面真实方向高光 IBL）
    sun_halo = (sun_dot ** 8.0) * 0.32 * (1.0 - thick * 0.40) + (sun_dot ** 84.0) * 0.68 * (1.0 - thick * 0.50)
    sky += np.array([1.00, 0.88, 0.68], dtype=np.float32) * sun_halo[..., None]

    # 远山剪影薄霭与沉稳暗土下半球（地面/甲胄底面反射保持自然大地色调）
    mtn_profile = -0.02 + 0.035 * np.sin(phi * 3.0 + 0.8) + 0.02 * np.cos(phi * 7.0 - 1.2)
    mtn_mask = np.clip((mtn_profile - dy) / 0.05, 0.0, 1.0)
    ground_noise = _fbm3(dirs * 6.0, octaves=4)
    ground_col = (
        np.array([0.085, 0.080, 0.068], dtype=np.float32) * (0.7 + 0.6 * ground_noise[..., None])
        + np.array([0.045, 0.052, 0.036], dtype=np.float32) * np.clip(1.0 + dy[..., None], 0.0, 1.0)
    )
    fog_haze = np.array([0.41, 0.40, 0.37], dtype=np.float32)
    ground_blend = fog_haze * (1.0 - np.clip((-dy) / 0.26, 0.0, 1.0)[..., None]) + ground_col * np.clip((-dy) / 0.26, 0.0, 1.0)[..., None]

    col_lin = sky * (1.0 - mtn_mask[..., None]) + ground_blend * mtn_mask[..., None]

    # 输出标准 sRGB PNG（Unity Cubemap sRGB 导入后还原正确线性分布）
    col_srgb = np.power(np.clip(col_lin, 0.0, 1.0), 1.0 / 2.2)
    out_u8 = np.clip(np.round(col_srgb * 255.0), 0, 255).astype(np.uint8)
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(out_u8, mode="RGB").save(dst_path, format="PNG")
    print(f"[天穹生成] {dst_path.relative_to(ROOT)} ({width}x{height})")


def main() -> None:
    """批量生成全套法线与写实阴云全景贴图。"""
    for src, dst, strength in NORMAL_TASKS:
        generate_normal_map(src, dst, strength)
    generate_war_env(GRIM_DIR / "grim_war_env.png")


if __name__ == "__main__":
    main()
