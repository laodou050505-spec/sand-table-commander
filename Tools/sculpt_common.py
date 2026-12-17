"""棋子雕塑脚本共用：找岩座顶面高度。
做法：把模型按高度切成薄片，每片的点投到水平面的 2 mm 格子上、填掉内部空洞，算占地面积。
岩座是一整块实心的大饼，人物（腿、盾、披风）只是细条 → 像高下半截里最后一片面积还 ≥ 最大值 30% 的高度就是岩座顶。"""
import numpy as np
from scipy import ndimage as ndi


def surface_points(v, f, n=600000, seed=0):
    """在三角面上按面积均匀撒点（顶点太稀，直接拿顶点切片得到的占地面积是噪声）。"""
    a, b, c = v[f[:, 0]], v[f[:, 1]], v[f[:, 2]]
    area = np.linalg.norm(np.cross(b - a, c - a), axis=1) / 2
    rng = np.random.default_rng(seed)
    i = rng.choice(len(f), n, p=area / area.sum())
    r1, r2 = rng.random(n), rng.random(n)
    s = np.sqrt(r1)
    return a[i] * (1 - s)[:, None] + b[i] * (s * (1 - r2))[:, None] + c[i] * (s * r2)[:, None]


def plinth_top(pts, cell_frac=0.004, slab_frac=0.012):
    """pts = N×3（z 朝上），要够密（网格先用 surface_points 撒点）。返回岩座顶面的高度（和 pts 同单位）。"""
    z = pts[:, 2]
    z0, z1 = z.min(), z.max()
    hgt = z1 - z0
    cell, slab = hgt * cell_frac, hgt * slab_frac
    lo = pts[:, :2].min(0)
    shape = tuple(np.ceil((pts[:, :2].max(0) - lo) / cell).astype(int) + 3)
    areas, zs = [], np.arange(z0, z0 + hgt * 0.6, slab)
    for zz in zs:
        s = pts[(z >= zz) & (z < zz + slab)]
        g = np.zeros(shape, bool)
        if len(s):
            q = np.floor((s[:, :2] - lo) / cell).astype(int) + 1
            g[q[:, 0], q[:, 1]] = True
            g = ndi.binary_fill_holes(ndi.binary_closing(g, iterations=2))
        areas.append(g.sum())
    areas = np.array(areas, float)
    med = ndi.median_filter(areas, size=3, mode='nearest') / areas.max()   # 个别薄片恰好落在一大片水平面上、点很少：中值滤掉
    # 像高下半截里最后一片占地面积还 ≥ 最大值 30% 的薄片，它的上沿 = 岩座顶（再往上只剩腿和盾）。
    # 不能用“第一片掉到 30% 以下”：有的岩座底下是一层薄底板，往上的碎石一度变窄（12-16 长枪兵误判成 1%）
    lower = np.where((med >= 0.3) & (zs < z0 + hgt * 0.5))[0]
    k = int(lower[-1]) + 1 if len(lower) else 0
    return float(zs[min(k, len(zs) - 1)]), areas, zs
