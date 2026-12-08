"""
战锤写实微缩（12-08）：兵器贴图「暗钢提亮」。
Tripo 把阔剑剑身平面（血槽一带）烘成了近黑灰，写实着色下整把剑发黑。微缩涂装的剑刃是银漆 + 墨洗：
只把低色度（灰钢）的暗部 / 中间调往 0.42 明度提，皮革握把（有色度）与已亮的刃口不动。原图备份到 ArtSource/Grim/props_orig/。
用法：uv run --with numpy --with pillow python grim_steel_lift.py <贴图.png> [强度=0.5]
"""
import pathlib
import shutil
import sys

import numpy as np
from PIL import Image

PROJ = pathlib.Path(__file__).resolve().parents[2]
BAK = PROJ / "ArtSource" / "Grim" / "props_orig"


def smoothstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0.0, 1.0)
    return t * t * (3 - 2 * t)


def main():
    src = pathlib.Path(sys.argv[1])
    k = float(sys.argv[2]) if len(sys.argv) > 2 else 0.5
    BAK.mkdir(parents=True, exist_ok=True)
    bak = BAK / f"{src.parent.name}_{src.name}"
    if not bak.exists():
        shutil.copy2(src, bak)
    im = Image.open(bak)
    a = np.asarray(im.convert("RGBA")).astype(np.float32) / 255.0
    rgb = a[..., :3]
    chroma = rgb.max(-1) - rgb.min(-1)
    v = rgb @ np.array([0.299, 0.587, 0.114], np.float32)
    w = k * (1 - smoothstep(0.04, 0.10, chroma)) * (1 - smoothstep(0.26, 0.46, v)) * smoothstep(0.015, 0.05, v)
    target = 0.42
    nv = v + (target - v) * w
    out = rgb * (nv / np.maximum(v, 1e-4))[..., None]
    a[..., :3] = np.clip(out, 0, 1)
    mode = "RGBA" if "A" in im.getbands() else "RGB"
    Image.fromarray((a[..., :4 if mode == "RGBA" else 3] * 255 + 0.5).astype(np.uint8), mode).save(src)
    used = v > 0.015
    print(f"[暗钢提亮] {src.name}: 平均明度 {v[used].mean():.3f} → {nv[used].mean():.3f}（备份 {bak.relative_to(PROJ)}）")


if __name__ == "__main__":
    main()
