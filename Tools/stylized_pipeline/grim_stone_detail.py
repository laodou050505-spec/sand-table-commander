"""12-08 主堡近看用的细石纹灰度图（本地程序生成，无付费调用）。

MR 1:1 放大模式下主堡贴图约 8 mm / 像素，3 米外看会被放大约 3 倍，砖面一片光滑。这张图叠在 MiniLit 的 _STONE_DETAIL 上补石头颗粒：
- 频域带通噪声（每格 10~260 周期，1/f 衰减）：天然无缝平铺；去掉 >20 cm 的大斑，不和贴图上画好的砖块 / 污渍打架
- 细小凹坑（暗点）+ 极淡的斜向凿痕
- 线性灰度、均值 0.5：远处 mip 平均成 0.5，乘上去等于不改颜色
用法：uv run --with numpy --with pillow python grim_stone_detail.py <输出.png> [尺寸=1024] [种子=7]
"""
import sys
import numpy as np
from PIL import Image


def band_noise(n, rng, f_lo, f_hi, slope=1.0, aniso=None):
    fx = np.fft.fftfreq(n) * n
    FX, FY = np.meshgrid(fx, fx)
    if aniso is not None:   # (角度, 拉伸)：沿一个方向拉长 → 凿痕
        a, k = aniso
        u = FX * np.cos(a) + FY * np.sin(a)
        v = -FX * np.sin(a) + FY * np.cos(a)
        f = np.sqrt((u * k) ** 2 + (v / k) ** 2)
    else:
        f = np.sqrt(FX ** 2 + FY ** 2)
    amp = np.where((f >= f_lo) & (f <= f_hi), 1.0 / np.maximum(f, 1e-6) ** slope, 0.0)
    # 带边柔化，避免振铃
    amp *= np.clip((f - f_lo) / max(f_lo * 0.5, 1), 0, 1) * np.clip((f_hi - f) / (f_hi * 0.2), 0, 1)
    spec = amp * np.exp(2j * np.pi * rng.random((n, n)))
    x = np.real(np.fft.ifft2(spec))
    return (x - x.mean()) / (x.std() + 1e-9)


def blur_periodic(x, sigma):
    n = x.shape[0]
    fx = np.fft.fftfreq(n)
    FX, FY = np.meshgrid(fx, fx)
    g = np.exp(-2 * (np.pi * sigma) ** 2 * (FX ** 2 + FY ** 2))
    return np.real(np.fft.ifft2(np.fft.fft2(x) * g))


def main():
    out = sys.argv[1]
    n = int(sys.argv[2]) if len(sys.argv) > 2 else 1024
    rng = np.random.default_rng(int(sys.argv[3]) if len(sys.argv) > 3 else 7)
    s = n / 1024.0
    grain = band_noise(n, rng, 10, 180 * s, slope=0.8)          # 主颗粒：2 m 一格 → 1.1 cm ~ 20 cm 的起伏（PICO 3 米外 1 像素 ≈ 2.5 mm，比这更细的会被 mip 平均掉）
    fine = band_noise(n, rng, 90 * s, 260 * s, slope=0.5)       # 砂粒（0.8 ~ 2 cm）
    chisel = band_noise(n, rng, 20, 200 * s, slope=1.0, aniso=(np.deg2rad(28), 3.0))
    pits_src = blur_periodic(band_noise(n, rng, 200 * s, 500 * s, slope=0.0), 0.8 * s)
    thr = np.quantile(pits_src, 0.985)
    pits = blur_periodic((pits_src > thr).astype(np.float64), 1.2 * s)
    pits /= pits.max() + 1e-9
    x = 0.70 * grain + 0.20 * fine + 0.22 * chisel - 1.8 * pits
    x = (x - x.mean()) / x.std()
    x = 0.5 + 0.13 * x
    x = np.clip(x, 0.0, 1.0)
    x += 0.5 - x.mean()                                          # 裁切后再把均值拉回 0.5
    img = np.clip(np.round(x * 255), 0, 255).astype(np.uint8)
    Image.fromarray(img, "L").save(out)
    print(f"{out}: {n}x{n} mean={img.mean() / 255:.4f} std={img.std() / 255:.4f} min={img.min()} max={img.max()}")


if __name__ == "__main__":
    main()
