"""王国纹章盾（shield_crest）卡通皇家蓝 + 亮黄狮 → 写实涂装：深海军蓝、做旧黄铜狮、骨白，并加一点低频污渍。
贴图 UV 碎、只有 256px，不重生成模型，只按色相重映射。原图备份在 ArtSource/Grim/props_orig/。
用法：uv run --with numpy --with pillow python Tools/stylized_pipeline/grim_shield_recolor.py <原贴图> <输出贴图>"""
import sys
import numpy as np
from PIL import Image, ImageFilter

src, dst = sys.argv[1], sys.argv[2]
im = Image.open(src).convert("RGB")
a = np.asarray(im).astype(np.float32) / 255.0
r, g, b = a[..., 0], a[..., 1], a[..., 2]
mx, mn = a.max(-1), a.min(-1)
d = mx - mn + 1e-6
h = np.where(mx == r, ((g - b) / d) % 6, np.where(mx == g, (b - r) / d + 2, (r - g) / d + 4)) / 6.0
s = np.where(mx > 0, d / (mx + 1e-6), 0)
blue = (h > 0.52) & (h < 0.72) & (s > 0.3)
yellow = (h > 0.08) & (h < 0.2) & (s > 0.35)
out = a.copy()
out[blue] = (np.array([0.13, 0.17, 0.27]) * (0.6 + 0.6 * mx[blue, None]))          # 深海军蓝
out[yellow] = (np.array([0.58, 0.46, 0.26]) * (0.55 + 0.5 * mx[yellow, None]))     # 做旧黄铜
rest = ~(blue | yellow)
out[rest] = a[rest] * np.array([0.86, 0.83, 0.76])                                  # 白 / 灰 → 骨白偏暖
rng = np.random.default_rng(3)
n = Image.fromarray((rng.random((32, 32)) * 255).astype(np.uint8)).resize(im.size, Image.BICUBIC).filter(ImageFilter.GaussianBlur(4))
grime = 0.86 + 0.14 * (np.asarray(n).astype(np.float32) / 255.0)
out *= grime[..., None]
Image.fromarray((out.clip(0, 1) * 255).astype(np.uint8)).save(dst)
print("ok", dst)
