"""棋子雕塑高清贴图第 2 步：xatlas 重新展贴图坐标（单张 2048）。照 Tools/hero_hd_atlas.py 改的通用版。
岩座细节少，展开前缩小（贴图密度约为人物的 0.55 倍），把像素让给人物。
输入 /tmp/sp8/hd/<名称>/mesh.npz，输出同目录 newuv.npz：uv = 每个三角形三个角的新坐标（T×3×2）。
用法：python3 Tools/sculpt_atlas.py <名称>"""
import sys
import numpy as np
import xatlas
sys.path.insert(0, '/Users/ld/Documents/ChatGPT/WarTable/Tools')
from sculpt_common import plinth_top, surface_points

name = sys.argv[1]
D = '/tmp/sp8/hd/' + name + '/'
RES, ROCK = 2048, 0.55
TALL = 0.31                       # 雕塑“原尺寸”（米）：按这个尺寸算贴图密度、做旧花纹的大小（和封面主角同一个像素尺度）
d = np.load(D + 'mesh.npz')
v, f = d['v'], d['f'].astype(np.int64)
a, b, c = v[f[:, 0]], v[f[:, 1]], v[f[:, 2]]
cr = np.cross(b - a, c - a)
area = np.linalg.norm(cr, axis=1) / 2
nz = cr[:, 2] / np.maximum(np.linalg.norm(cr, axis=1), 1e-12)
top, _, _ = plinth_top(surface_points(v, f))
hgt_all = v[:, 2].max() - v[:, 2].min()
zc = (a[:, 2] + b[:, 2] + c[:, 2]) / 3
rock = (zc < top - 0.01 * hgt_all) | ((zc < top + 0.02 * hgt_all) & (nz > 0.5))
print('岩座顶 %.3f（像高 %.3f 的 %.0f%%）；岩座三角形 %d / %d' % (top - v[:, 2].min(), hgt_all, (top - v[:, 2].min()) / hgt_all * 100, rock.sum(), len(f)))

groups = [(np.where(~rock)[0], 1.0), (np.where(rock)[0], ROCK)]


def pack(tpu, brute):
    """固定 2048 画布、给定“每单位长度几个像素”打包；装不下时 xatlas 会开第二张（atlas_count > 1）。"""
    at = xatlas.Atlas()
    for idx, k in groups:
        used, inv = np.unique(f[idx], return_inverse=True)
        at.add_mesh((v[used] * k).astype(np.float32), inv.reshape(-1, 3).astype(np.uint32))
    co = xatlas.ChartOptions(); co.max_iterations = 4; co.max_cost = 6.0   # 图块大一些、少一些：留边浪费少
    po = xatlas.PackOptions(); po.resolution = RES; po.padding = 3; po.bilinear = True; po.blockAlign = False; po.bruteForce = brute; po.texels_per_unit = tpu
    at.generate(co, po)
    return at


# 二分查找：最大的“每单位像素数”使所有图块正好装进一张 2048（xatlas 只给 resolution 时不保证装进一张）
lo, hi = 300.0, 6000.0
for it in range(9):
    mid = (lo * hi) ** 0.5
    if pack(mid, False).atlas_count == 1: lo = mid
    else: hi = mid
at = pack(lo, True)
while at.atlas_count > 1:
    lo *= 0.97; at = pack(lo, True)
print('图块', at.chart_count, '每单位 %.0f 像素' % lo, '图集', at.width, 'x', at.height, '张数', at.atlas_count, '利用率 %.3f' % float(at.utilization))
uv = np.zeros((len(f), 3, 2))
for i, (idx, k) in enumerate(groups):
    vmap, ind, uvs = at[i]
    used, inv = np.unique(f[idx], return_inverse=True)
    assert len(ind) == len(idx) and (vmap[ind] == inv.reshape(-1, 3)).all(), '三角形顺序变了'
    uv[idx] = uvs[ind].astype(np.float64) * np.array([at.width, at.height]) / RES     # xatlas 按实际用到的宽高归一化 → 换算到 2048 画布
ua = np.abs((uv[:, 1, 0] - uv[:, 0, 0]) * (uv[:, 2, 1] - uv[:, 0, 1]) - (uv[:, 2, 0] - uv[:, 0, 0]) * (uv[:, 1, 1] - uv[:, 0, 1])) / 2
unit = TALL / hgt_all
for nm, m in (('人物', ~rock), ('岩座', rock)):
    mm = np.sqrt(area[m].sum() * unit ** 2 / (ua[m].sum() * RES ** 2)) * 1000
    print('%s：三角形 %d，占贴图 %.1f%%，按 %.0f cm 原尺寸一个像素约 %.2f mm（展示 15 cm 时 %.2f mm）' % (nm, m.sum(), ua[m].sum() * 100, TALL * 100, mm, mm * 0.15 / TALL))
assert uv.min() >= 0 and uv.max() <= 1
np.savez(D + 'newuv.npz', uv=uv, rock=rock, top=top)
print('→', D + 'newuv.npz')
