"""
棋子库货架用的低精度贴图（配 sculpt_lo.py 的 5000 面模型）。
用法：python3 Tools/sculpt_lo_tex.py [Sculpt_<id> ...]（不给就全部）
  输入  Assets/…/P2/Sculpt_<id>/{albedo_pbr,normal,mask,emission}.png（2048 / 2048 / 2048 / 2048 原图）
  输出  同目录 lo/ 下：底色 512、法线 512（缩小后重新归一化）、遮罩 256、自发光 128
货架格子里雕塑约 12 cm、离眼 0.6 m 左右，512 一像素约 0.25 mm，看不出比 2048 糊；拿上转台细看时换回高精度。
"""
import sys, os, glob
import numpy as np
from PIL import Image

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
DST = os.path.join(ROOT, 'Assets', '_WarTable', 'Art', 'Models', 'P2')
SIZES = {'albedo_pbr': 512, 'normal': 512, 'mask': 256, 'emission': 128}

names = sys.argv[1:] or sorted(os.path.basename(p) for p in glob.glob(os.path.join(DST, 'Sculpt_*')) if os.path.isdir(p))
for n in names:
    src = os.path.join(DST, n)
    out = os.path.join(src, 'lo'); os.makedirs(out, exist_ok=True)
    for k, size in SIZES.items():
        p = os.path.join(src, k + '.png')
        if not os.path.exists(p):
            continue
        im = Image.open(p)
        im = im.resize((size, size), Image.LANCZOS)
        if k == 'normal':
            a = np.asarray(im.convert('RGB')).astype(np.float32) / 255 * 2 - 1
            a /= np.maximum(np.linalg.norm(a, axis=2, keepdims=True), 1e-6)
            im = Image.fromarray(((a + 1) / 2 * 255 + 0.5).clip(0, 255).astype(np.uint8))
        im.save(os.path.join(out, k + '.png'), optimize=True)
    print('LO_TEX', n, sorted(os.listdir(out)))
