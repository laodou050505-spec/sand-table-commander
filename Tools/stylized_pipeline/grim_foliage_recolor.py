"""Tripo P2 给灌丛烤出的贴图偏黑褐（12-08 Bush_A 均值 RGB≈38/21/6，绿色全丢）：
褐 / 黑褐叶 → 橄榄绿并 gamma 提亮暗部，高饱和红莓保留。
用法：uv run --with numpy --with pillow python Tools/stylized_pipeline/grim_foliage_recolor.py <原贴图> <输出贴图>"""
import sys
import numpy as np
from PIL import Image

src, dst = sys.argv[1], sys.argv[2]
a = np.asarray(Image.open(src).convert("RGB")).astype(np.float32) / 255.0
r, g, b = a[..., 0], a[..., 1], a[..., 2]
mx, mn = a.max(-1), a.min(-1)
d = mx - mn + 1e-6
h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) / 6.0
s = np.where(mx > 0, d / (mx + 1e-6), 0)
v = mx
berry = ((h < 0.03) | (h > 0.92)) & (s > 0.55) & (v > 0.18)
h2 = np.where(berry, h, 0.19 + (h - 0.08) * 0.35)           # 褐 ≈0.08 → 橄榄 ≈0.19
s2 = np.where(berry, s * 0.8, np.clip(s * 0.55, 0, 0.46))
v2 = np.clip(np.where(berry, v * 1.45, v ** 0.62 * 1.0), 0, 1)
i = np.floor(h2 * 6) % 6
f = h2 * 6 - np.floor(h2 * 6)
p, q, t = v2 * (1 - s2), v2 * (1 - f * s2), v2 * (1 - (1 - f) * s2)
out = np.zeros_like(a)
for k, (x, y, z) in enumerate([(v2, t, p), (q, v2, p), (p, v2, t), (p, q, v2), (t, p, v2), (v2, p, q)]):
    m = i == k
    out[..., 0][m], out[..., 1][m], out[..., 2][m] = x[m], y[m], z[m]
Image.fromarray((out * 255).clip(0, 255).astype(np.uint8)).save(dst)
print("mean RGB", (out.reshape(-1, 3).mean(0) * 255).round())
