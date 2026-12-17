"""棋子雕塑质感贴图（第 3 步）：照封面主角 Tools/hero_hd_tex.py + hero_pbr.py 合成的通用版。
12-16 用户：“要达到封面雕像那样的质感，要做好”。
输入 /tmp/sp8/hd/<名称>/{raw,mask,pos,nrm,ao}.npy（2048×2048，由 Tools/sculpt_hd.py 烘出）。
输出 Assets/_WarTable/Art/Models/P2/<名称>/：
  albedo_pbr.png  底色：Tripo 8K 原图 + 棱边磨损（漆面掉漆露钢、金属磨亮、铜边磨出亮金）+ 缝里积灰 + 旧渍；目镜处压暗（交给自发光）
  mask.png        R 金属度 / G 遮蔽 / B 磨损（调试用）/ A 光滑度
  normal.png      切线空间法线（绿色朝上）：锻打起伏、划痕（素材库划痕钢板三轴投影）、小坑、布纹、岩石粗细起伏
  emission.png    目镜 / 能量件的自发光
分区按原图颜色（色相 / 饱和度 / 亮度）+ 高度：岩座（sculpt_common.plinth_top）/ 目镜发光 / 铜饰边 / 布料 / 漆面 / 金属甲 / 黑色软件。
阵营不同，哪种颜色算漆面、哪种算金属不一样（见 FACTION）。
凡是要看“周围”的运算都在三维空间里做（贴图被切成很多块，平面上相邻的像素在模型上可能隔得很远）。
用法：python3 Tools/sculpt_pbr.py <名称> [预览目录]"""
import os
import sys
import numpy as np
from PIL import Image
from scipy import ndimage as ndi
from scipy.spatial import cKDTree
sys.path.insert(0, '/Users/ld/Documents/ChatGPT/WarTable/Tools')
from sculpt_common import plinth_top

R = '/Users/ld/Documents/ChatGPT/WarTable/'
name = sys.argv[1]
PREVIEW = sys.argv[2] if len(sys.argv) > 2 else None
B = '/tmp/sp8/hd/' + name + '/'
D = R + 'Assets/_WarTable/Art/Models/P2/' + name + '/'
TILE = R + 'ArtSource/Hero/pbr/'
os.makedirs(D, exist_ok=True)
TALL = 0.31                                   # 和 sculpt_atlas.py 一致：按 31 cm 原尺寸算做旧花纹的大小（与封面主角同一个像素尺度）
pid = name.replace('Sculpt_', '')
fac = 'void' if pid.startswith('vd_') else 'argent' if pid.startswith('ag_') else 'user'
# glow = 目镜色相范围；cloth = 布料判定；paint = 哪些颜色是漆面（不导电的彩色涂装）
FACTION = {
    'void':   dict(glow=(18, 52), cloth=lambda h, s, v: ((h < 16) | (h > 335)) & (s > 0.35) & (v > 0.12), bright_paint=False, trim_sat=0.20),
    # 银誓：象牙白偏暖（色相 22–46），饱和度 0.1–0.2、阴影里到 0.3，和青铜（0.3 以上）挨着 → 铜边要 > 0.3，低饱和的全算漆面（12-16 白垩壁卫第一版 35% 被当成铜）
    'argent': dict(glow=(175, 220), cloth=lambda h, s, v: (h > 200) & (h < 250) & (s > 0.25) & (v < 0.55), bright_paint=True, trim_sat=0.31),
    'user':   dict(glow=(12, 40), cloth=lambda h, s, v: np.zeros_like(h, bool), bright_paint=False, trim_sat=0.20),
}[fac]


def ss(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


# ───────── 读入，只留有效像素
ok = np.load(B + 'mask.npy')[..., 0] > 0.5
TH, TW = ok.shape
raw4 = np.load(B + 'raw.npy')
pos_img = np.load(B + 'pos.npy')[..., :3].astype(np.float64)
lin = np.clip(raw4[..., :3], 0, 1).astype(np.float64)
srgb = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)
hit = ok & (raw4[..., 3] > 0.5) & (lin.sum(-1) > 1e-5)
miss = ok & ~hit
if miss.any():                                # 修补过的地方原模型上没有对应的面：用三维上最近的像素补
    hy, hx = np.where(hit)
    step = max(1, len(hy) // 1500000)
    _, j = cKDTree(pos_img[hy[::step], hx[::step]]).query(pos_img[miss])
    srgb[miss] = srgb[hy[::step][j], hx[::step][j]]
print('有效像素 %d（占 %.1f%%），没打到原模型的 %.2f%%' % (ok.sum(), ok.mean() * 100, miss.sum() / ok.sum() * 100))

pb = pos_img[ok]
z0, z1 = pb[:, 2].min(), pb[:, 2].max()
UNIT = TALL / (z1 - z0)
p = (pb - pb.mean(0)) * UNIT                                              # 米
nr = np.load(B + 'nrm.npy')[..., :3][ok].astype(np.float64)
nr /= np.maximum(np.linalg.norm(nr, axis=1, keepdims=True), 1e-6)
ao = np.clip(np.load(B + 'ao.npy')[..., 0][ok], 0, 1).astype(np.float64)
hgt = (pb[:, 2] - z0) / (z1 - z0)                                         # 0 底 → 1 顶
top, _, _ = plinth_top(pb)
th = (top - z0) / (z1 - z0)
col = srgb[ok]
# 提亮：Tripo 贴图把定妆照里的阴影也画进了底色，人物中位亮度只有定妆图的一半（铁幕卫士 0.10 对 0.21）。
# 按人物部分（岩座以上）的中位亮度提到 LIFT_TO；暗部按比例放大、亮部压着不溢出（c·g / (1 + c·(g−1))，0→0、1→1）
LIFT_TO = 0.19
g = float(np.clip(LIFT_TO / max(np.median(col[hgt > th + 0.03].max(1)), 1e-3), 1.0, 2.0))
sat0 = (col.max(1) - col.min(1)) / np.maximum(col.max(1), 1e-6)
ge = (1 + (g - 1) * (1 - np.clip(sat0 * 1.3, 0, 0.9)))[:, None]             # 饱和色（深红布、黄铜）少提：整块提亮会把深红提成粉色
col = col * ge / (1 + col * (ge - 1))
print('提亮倍数 %.2f' % g)
lum = col.mean(1)
mx, mn = col.max(1), col.min(1)
dd = np.maximum(mx - mn, 1e-6)
sat = dd / np.maximum(mx, 1e-6)
hue = np.where(mx == col[:, 0], ((col[:, 1] - col[:, 2]) / dd) % 6,
               np.where(mx == col[:, 1], (col[:, 2] - col[:, 0]) / dd + 2, (col[:, 0] - col[:, 1]) / dd + 4)) * 60


# ───────── 三维工具（同 hero_pbr.py）
def noise(cell, seed, octaves=1):
    out = np.zeros(len(p))
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        vol = np.random.default_rng(seed + o * 17).random((24, 24, 24))
        out += amp * ndi.map_coordinates(vol, (p / cell * 2 ** o + 100.0).T % 24, order=3, mode='grid-wrap')
        tot += amp
        amp *= 0.5
    return np.clip(out / tot, 0, 1)


def blur3(val, cell, sigma):
    lo = p.min(0) - cell * (3 * sigma + 2)
    q = (p - lo) / cell
    shape = tuple(np.ceil(q.max(0) + 3 * sigma + 3).astype(int))
    flat = np.ravel_multi_index(np.floor(q + 0.5).astype(int).T, shape)
    size = int(np.prod(shape))
    cnt = ndi.gaussian_filter(np.bincount(flat, minlength=size).reshape(shape).astype(np.float64), sigma)
    val = np.atleast_2d(val.T).T
    out = []
    for k in range(val.shape[1]):
        s = ndi.gaussian_filter(np.bincount(flat, val[:, k], minlength=size).reshape(shape), sigma)
        out.append(ndi.map_coordinates(s / np.maximum(cnt, 1e-9), q.T, order=1, mode='nearest'))
    return np.stack(out, 1) if len(out) > 1 else out[0]


def triplanar(tile, size, shift=0.0):
    w = np.abs(nr) ** 4
    w /= w.sum(1, keepdims=True)
    n = tile.shape[0]

    def take(a, b):
        return ndi.map_coordinates(tile, [(a / size * n + shift) % n, (b / size * n + shift * 1.7) % n], order=1, mode='grid-wrap')
    return w[:, 0] * take(p[:, 1], p[:, 2]) + w[:, 1] * take(p[:, 2], p[:, 0]) + w[:, 2] * take(p[:, 0], p[:, 1])


def height_of(normal_png, n=512):
    a = np.asarray(Image.open(normal_png).convert('RGB').resize((n, n), Image.LANCZOS), np.float64) / 127.5 - 1
    gx = -a[..., 0] / np.maximum(a[..., 2], 0.2)
    gy = a[..., 1] / np.maximum(a[..., 2], 0.2)
    fx, fy = np.meshgrid(np.fft.fftfreq(n) * 2 * np.pi, np.fft.fftfreq(n) * 2 * np.pi)
    den = fx ** 2 + fy ** 2
    den[0, 0] = 1
    h = np.real(np.fft.ifft2((-1j * fx * np.fft.fft2(gx) - 1j * fy * np.fft.fft2(gy)) / den))
    return h - h.mean()


# ───────── 分区
rock = np.where(hgt < th - 0.012, 1.0, 0.0) + np.where((hgt >= th - 0.012) & (hgt < th + 0.025), ss(0.35, 0.6, nr[:, 2]), 0.0)
# 岩座顶下面 10% 这一段，人物的脚 / 小腿也在这个高度（银翼突击兵岩顶 41%、虚空弓手 35%）：只让暗色算岩石，亮的归回盔甲。
# 12-16 第一版这一段整段算岩座，象牙白的小腿成了哑光碎石
lo, hi = (0.25, 0.32) if fac == 'void' else (0.30, 0.40)
rock = rock * np.where(hgt > th - 0.10, ss(hi, lo, blur3(mx, 0.0008, 1.0)), 1.0)
rock = ss(0.35, 0.65, blur3(rock, 0.002, 1.0))
# 喷射背包的排气（突击兵）：烟团 / 火焰按三维范围 + 颜色认出来（坐标按整尊高度归一，x/y 从包围盒最小角量起；范围是看 /tmp/sp8/proj.py 的正、侧投影定的）。
# 12-16 第一版：银翼突击兵的烟团被算进岩座（加了碎石凹凸，成了石头），喷口火焰没发光；虚空突击兵头顶的两柱灰烟被当成会反光的金属甲
pn = (pb - pb.min(0)) / (z1 - z0)
smoke = np.zeros(len(p)); flame = np.zeros(len(p))
if pid == 'ag_rider':
    zone_x = (pn[:, 0] < 0.19) & (hgt > 0.28) & (hgt < 0.67)
    flame = zone_x * ss(0.45, 0.65, mx) * ss(0.18, 0.32, sat)
    smoke = zone_x * ss(0.22, 0.30, mx) * (1 - flame)
elif pid == 'vd_rider':
    smoke = ((hgt > 0.895) | ((hgt > 0.80) & (mx > 0.52) & (sat < 0.22))).astype(float)
if smoke.any() or flame.any():
    smoke = np.clip(blur3(smoke, 0.0010, 1.0) * 1.4, 0, 1)
    flame = np.clip(blur3(flame, 0.0010, 1.0) * 1.2, 0, 1) * (1 - smoke * 0.5)
    rock = rock * (1 - np.clip(smoke + flame, 0, 1))
g0, g1 = FACTION['glow']
# 目镜：头部高度（像高 55% 以上）里的目镜色，按三维位置聚团，只留“小而集中”的团（目镜那么大）。
# 12-16 第一版只认“又亮又艳”的像素，银誓的冰蓝目镜偏暗（亮度 0.34–0.45、饱和度 0.40–0.47）一个没认出来；
# 单纯放宽阈值又会把同色的布料 / 饰件当成目镜，所以加“团的大小”这一条
cand = (mx > 0.28) & (sat > 0.33) & (hue > g0) & (hue < g1) & (hgt > 0.55)
glow_c = np.zeros(len(p), bool)
if cand.sum() > 20:
    cell = 0.0015
    q = np.floor((p[cand] - p.min(0)) / cell).astype(int) + 2
    grid = np.zeros(tuple(q.max(0) + 3), bool); grid[tuple(q.T)] = True
    lab, nlab = ndi.label(ndi.binary_dilation(grid, iterations=1))
    ids = lab[tuple(q.T)]
    keep = np.zeros(nlab + 1, bool)
    for k in range(1, nlab + 1):
        m = ids == k
        if m.sum() < 25: continue
        ext = (q[m].max(0) - q[m].min(0) + 1) * cell
        if ext.max() < 0.028: keep[k] = True                # 31 cm 原尺寸下 2.8 cm 以内：目镜 / 小灯；更大的是布料、肩甲
    glow_c[np.where(cand)[0][keep[ids]]] = True
glow_c = glow_c | ((mx > 0.85) & (sat < 0.45) & (blur3(glow_c.astype(float), 0.0012, 1.0) > 0.25))   # 发光中心偏白的那一点
glow = ss(0.20, 0.45, blur3(glow_c.astype(float), 0.0012, 1.0)) * glow_c
glow = np.clip(glow, 0, 1) * (1 - rock)
glow = np.maximum(glow * (1 - smoke), flame)
rock = rock * (1 - smoke)
trim = ((hue > 18) & (hue < 62) & (sat > FACTION['trim_sat']) & (mx > 0.10)).astype(float) * (1 - glow) * (1 - rock)
trim = trim * (1 - smoke)
cloth = FACTION['cloth'](hue, sat, mx).astype(float) * (1 - trim) * (1 - glow) * (1 - rock) * (1 - smoke)
soft = ss(0.075, 0.045, mx) * (1 - rock) * (1 - glow) * (1 - cloth) * (1 - smoke)                                 # 黑色软件：关节、线缆、内衬
colour_paint = (sat > 0.32) & ~((hue > 18) & (hue < 62))                                         # 彩色漆面（翠绿等）
if FACTION['bright_paint']:
    colour_paint = colour_paint | ((sat < FACTION['trim_sat']) & (mx > 0.16))                     # 银誓：象牙白漆（阴影里的也算）
paint = colour_paint.astype(float) * (1 - trim) * (1 - glow) * (1 - rock) * (1 - cloth) * (1 - soft) * (1 - smoke)
metal_plate = np.clip(1 - rock - glow - trim - cloth - soft - paint - smoke, 0, 1)
for k in ('trim', 'cloth', 'paint', 'metal_plate', 'soft', 'glow', 'rock', 'smoke'):
    globals()[k] = np.clip(blur3(globals()[k], 0.0006, 0.8), 0, 1)                            # 分区边缘抹一点，免得一格一格的锯齿
tot = rock + glow + trim + cloth + soft + paint + metal_plate + smoke
rock, glow, trim, cloth, soft, paint, metal_plate, smoke = [x / np.maximum(tot, 1e-6) for x in (rock, glow, trim, cloth, soft, paint, metal_plate, smoke)]
hard = metal_plate + trim + paint                                                                # 硬表面（会磨损、有划痕）

turn = np.linalg.norm(blur3(nr, 0.003, 3.0), axis=1)
t15, t40 = np.percentile(turn[rock < 0.5], [15, 40])
fine = ss(min(0.56, t40), min(0.34, t15), turn)  # 阈值随雕塑自己的分布走：细件最多约四成（12-16 攻城圣甲 / 号令祭司第一版 73–86%，做旧几乎全被压掉）                                                                       # 手指、扣件这种细小部件：做旧只留一点
calm = 1 - 0.85 * fine
bulge = ((p - blur3(p, 0.0025, 2.0)) * nr).sum(1)
edge = ss(0.0005, 0.0020, bulge) * ss(0.75, 0.95, ao)
wear = edge * ss(0.30, 0.62, noise(0.006, 3, 2)) * calm * hard
cavity = np.clip(np.maximum(ss(0.68, 0.22, ao), 0.6 * ss(0.0007, 0.0022, -bulge) * ss(0.95, 0.6, ao)), 0, 1) * calm
ink = ss(0.12, 0.05, lum) * hard
stain = ss(0.56, 0.80, noise(0.028, 11, 3)) * hard * calm
print('分区占比  烟 %.3f 岩座 %.3f 发光 %.4f 铜边 %.3f 布 %.3f 软件 %.3f 漆面 %.3f 金属甲 %.3f | 磨损 %.3f 缝隙 %.3f 细件 %.3f；岩座顶 %.0f%%' % (
    smoke.mean(), rock.mean(), (glow > 0.3).mean(), trim.mean(), cloth.mean(), soft.mean(), paint.mean(), metal_plate.mean(), wear.mean(), cavity.mean(), fine.mean(), th * 100))

# ───────── 划痕钢板 → 粗糙度起伏 + 划痕高度
t_rough = np.asarray(Image.open(TILE + 'scratched_orm.png').convert('RGB').resize((512, 512), Image.LANCZOS), np.float64)[..., 1] / 255
t_rough = (t_rough - t_rough.mean()) / t_rough.std()
t_high = height_of(TILE + 'scratched_normal.png', 512)
t_high -= ndi.gaussian_filter(t_high, 8, mode='wrap')
S1, S2, TN = 0.16, 0.10, 512
scr_r = np.clip(0.6 * triplanar(t_rough, S1) + 0.4 * triplanar(t_rough[:, ::-1], S2, 137.0), -2.5, 2.5)
scr_h = triplanar(t_high, S1) * (S1 / TN) + 0.5 * triplanar(t_high[:, ::-1], S2, 137.0) * (S2 / TN)

# ───────── 高度（米）→ 法线
dent = noise(0.014, 21, 2) - 0.5
pit = ss(0.80, 0.93, noise(0.0030, 31))
grain = noise(0.0012, 41) - 0.5
crag = (noise(0.020, 51, 4) - 0.5) * 0.0030 + (noise(0.0045, 61, 2) - 0.5) * 0.0007
weave = (noise(0.00045, 71) - 0.5) * 0.00003 + (noise(0.006, 73, 2) - 0.5) * 0.00012               # 布纹 + 布料的软起伏
h = metal_plate * ((dent * 0.00022 + scr_h * 1.6 - pit * 0.00013 + grain * 0.00003) * calm - ink * 0.00030) \
    + trim * ((dent * 0.00012 + scr_h * 1.0 - pit * 0.00008) * calm - ink * 0.0002) \
    + paint * ((dent * 0.00016 + scr_h * 0.7 - pit * 0.00006) * calm - wear * 0.00006 - ink * 0.00025) \
    + cloth * weave + soft * (grain * 0.00004) \
    + rock * (crag + (lum - 0.2) * 0.0018) \
    + smoke * (noise(0.006, 63, 2) - 0.5) * 0.0005                                                 # 烟团：只有柔和的起伏
H = np.zeros(ok.shape)
H[ok] = h
P3 = np.zeros(ok.shape + (3,))
P3[ok] = p


def slope(axis, sign):
    a, b = np.roll(H, -1, axis), np.roll(H, 1, axis)
    pa, pb_ = np.roll(P3, -1, axis), np.roll(P3, 1, axis)
    oa, ob = np.roll(ok, -1, axis) & ok, np.roll(ok, 1, axis) & ok
    da, db = np.linalg.norm(pa - P3, axis=2), np.linalg.norm(P3 - pb_, axis=2)
    lim = 4 * np.median(da[oa])
    oa &= (da < lim) & (da > 1e-7)
    ob &= (db < lim) & (db > 1e-7)
    fa = np.where(oa, (a - H) / np.maximum(da, 1e-7), 0.0)
    fb = np.where(ob, (H - b) / np.maximum(db, 1e-7), 0.0)
    cnt = oa.astype(np.float64) + ob
    return sign * (fa + fb) / np.maximum(cnt, 1), np.median(da[oa])


su, texel = slope(1, 1.0)
sv, _ = slope(0, -1.0)
su, sv = np.clip(su, -1.5, 1.5), np.clip(sv, -1.5, 1.5)
nm = np.dstack([-su, -sv, np.ones_like(su)])
nm /= np.linalg.norm(nm, axis=2, keepdims=True)
tilt = np.degrees(np.arccos(np.clip(nm[..., 2][ok], -1, 1)))
print('一个像素约 %.2f mm（按 %.0f cm 原尺寸）；法线偏角 中位 %.1f°  P90 %.1f°' % (texel * 1000, TALL * 100, np.median(tilt), np.percentile(tilt, 90)))

# ───────── 金属度 / 光滑度 / 遮蔽
chip = ss(0.40, 0.75, wear) * ss(0.66, 0.84, noise(0.0025, 5))                                   # 漆面掉漆：只在磨损最狠的棱上零星露钢（12-17 第一版占漆面 7%，象牙白上一片片暗斑）
metal = metal_plate * (0.78 + 0.18 * wear) * (1 - 0.45 * ink) * (1 - 0.30 * cavity) \
        + trim * (0.92 - 0.25 * cavity) + paint * (0.04 + 0.85 * chip) + soft * 0.12 \
        + cloth * 0.5                                                                           # 布：半金属 → 高光带布本身的颜色（天鹅绒那种同色光泽）。12-17 不导电的 4% 白高光在正对主光的大旗上铺成一层灰白，深红被冲成鲑红
smooth_plate = 0.40 + (-0.065 * scr_r + (noise(0.032, 81, 3) - 0.5) * 0.26) * calm + 0.22 * wear - 0.22 * cavity - 0.20 * ink - 0.18 * pit * calm - 0.12 * stain
smooth_trim = 0.52 + (-0.05 * scr_r + (noise(0.020, 83, 2) - 0.5) * 0.18) * calm + 0.18 * wear - 0.25 * cavity
smooth_paint = 0.50 + (noise(0.030, 85, 2) - 0.5) * 0.14 - 0.04 * scr_r * calm + 0.20 * chip - 0.20 * cavity - 0.10 * stain     # 缎面漆
smooth_cloth = 0.14 + 0.06 * noise(0.004, 87)
smooth_rock = 0.09 + 0.12 * noise(0.012, 89, 2)
smooth = np.clip(metal_plate * np.maximum(smooth_plate, 0.14) + trim * np.maximum(smooth_trim, 0.18) + paint * np.maximum(smooth_paint, 0.2)
                 + cloth * smooth_cloth + soft * 0.32 + rock * smooth_rock + glow * (0.93 - 0.6 * flame) + smoke * (0.10 + 0.06 * noise(0.008, 91)), 0.05, 0.95)
occ = np.clip((0.14 + 0.86 * ao) * (1 - 0.35 * ink) * (1 - 0.25 * pit * hard), 0, 1)
occ = occ + fine * 0.6 * (1 - occ)
occ = occ * (1 - 0.45 * cloth)                                                                  # 布：少吃环境光和摄影棚反射（12-17 大旗被白色宽高光冲成鲑红）
occ = occ * (1 - glow) + glow

# ───────── 底色
out = col.copy()
# 金属甲压成偏冷的钢灰：原图的炮铜带一点暖黄，封面 / 展台的暖主光一照就成了黄铜，和黄铜饰边分不开（12-16 第一、二版对比图）。
# 封面主角的底色也是偏蓝的钢色（hero_hd_tex.py 的 STEEL_D / STEEL_L），暖光一照正好回到中性。保留两成原色
steel_tone = lum[:, None] * 0.88 * np.array([0.86, 0.97, 1.16])
out = out + (metal_plate * 0.8)[:, None] * (steel_tone - out)
trim_rich = np.clip(lum[:, None] + (col - lum[:, None]) * 1.35, 0, 1) * 1.08                 # 黄铜 / 青铜饰边：饱和度和亮度各提一点，和钢甲拉开
out = out + trim[:, None] * (trim_rich - out)
if fac == 'argent':                                                                           # 象牙白：略偏冷、略压暗——暖主光一照正好回到定妆图那种偏灰的米白
    ivory = np.clip(lum[:, None] * np.array([0.96, 0.98, 1.03]) * 0.86, 0, 1)                  # （12-17：原来往暖白拉 ×1.04，渲染成发黄的奶油色、亮处顶满；再从 0.92 压到 0.86，棋子库转台离主光近）
    out = out + (paint * 0.6)[:, None] * (ivory - out)
deep = np.clip((lum[:, None] + (col - lum[:, None]) * 1.3) * 0.82, 0, 1)                       # 布料压暗、提饱和：深红别成橙粉，午夜蓝别发灰
if fac == 'void':                                                                             # 虚空的布：往深绛红拉（暖光一照原色发橙红，号令祭司的大旗最明显）
    deep = deep * 0.4 + np.clip(lum[:, None] * np.array([1.65, 0.20, 0.44]), 0, 1) * 0.6
elif fac == 'argent':                                                                         # 银誓的布：往深午夜蓝拉（12-17 渲染偏灰蓝，定妆图是很深的藏青）
    deep = deep * 0.35 + np.clip(lum[:, None] * np.array([0.55, 0.72, 1.65]), 0, 1) * 0.65
deep = deep * 0.8                                                                             # 布再暗一点（哑光大平面最容易被主光打亮，整体压暗见下面 DIELECTRIC）
out = out + (cloth * 0.8)[:, None] * (deep - out)
out = out * (1 + (1 - rock)[:, None] * ((1.06 + 0.10 * calm * (noise(0.004, 101, 2) - 0.5))[:, None] - 1))
steel = np.array([0.64, 0.63, 0.61])
gold = np.minimum(col * 1.45 + 0.06, 1.0)
out = out + (metal_plate * wear * 0.50)[:, None] * (steel - out)                               # 金属甲棱边磨亮
out = out + (trim * wear * 0.55)[:, None] * (gold - out)                                       # 铜边磨出亮金
out = out + (paint * chip * 0.85)[:, None] * (steel - out)                                     # 漆面掉漆露钢
out = out + (paint * wear * (1 - chip) * 0.18)[:, None] * (np.minimum(col * 1.25 + 0.04, 1) - out)   # 漆面棱边磨薄、发亮
grime = out * 0.42 * np.array([1.18, 0.96, 0.76])
out = out + ((hard + cloth * 0.6) * cavity * 0.55)[:, None] * (grime - out)
out = out * (1 + (stain * 0.20)[:, None] * (np.array([1.10, 0.93, 0.76]) - 1))
out = out + (cloth * (noise(0.010, 103, 2) - 0.5) * 0.10)[:, None] * out                        # 布料深浅不匀
out = out * (1 + (rock * (noise(0.010, 105, 3) - 0.5) * 0.35)[:, None])
out = out + (smoke * 0.75)[:, None] * (np.clip(lum[:, None] * np.array([0.92, 0.97, 1.06]) * 1.12, 0, 1) - out)   # 烟：偏冷的浅灰（暖主光一照回到中性灰；12-17 原色在暖光下发米黄）
gk = glow * (1 - 0.7 * flame)                                                                   # 火焰保留原色当底色（目镜压黑，只靠自发光）
out = out * (1 - gk[:, None] * 0.75) + gk[:, None] * 0.75 * np.array([0.03, 0.03, 0.03])
# 不导电的部分（漆 / 布 / 烟 / 岩石）整体压暗，金属按金属度少压或不压：
# 封面和棋子库的灯是给深色金属主角配的（暖主光 2.05 + 冷轮廓光 + 摄影棚反射），漫反射材质在这套灯下亮了将近一倍——
# 12-17 白垩壁卫象牙白渲染顶满（定妆图 0.73），号令祭司大旗 0.74/0.29/0.24（定妆图 0.36/0.18/0.20），岩石灰白（定妆图炭黑）。
# 在 Unity 里给底色乘 0.35 / 0.5 / 0.65 / 0.97 四档对比，0.65 最接近定妆图；金属的亮度来自反射，不压
DIELECTRIC = 0.67
out = out * (DIELECTRIC + (1 - DIELECTRIC) * np.clip(metal, 0, 1))[:, None]
out = np.clip(out, 0, 1)
# 软肩：最亮通道超过 0.70 的部分按 0.55 的斜率压（最亮约 0.87），按比例缩三个通道 → 色相不变、亮部层次还在。
# 12-17 棋子库转台特写：白垩壁卫的黄铜包边底色有纯 1.0，金属一反光就顶满成一条平白弧线，掉漆 / 划痕全丢
KNEE, KSLOPE = 0.70, 0.55
pk = out.max(1)
out = out * (np.where(pk > KNEE, KNEE + (pk - KNEE) * KSLOPE, pk) / np.maximum(pk, 1e-6))[:, None]
gc = col / np.maximum(col.max(1, keepdims=True), 1e-6)
emi = glow[:, None] * np.clip(gc * 1.05, 0, 1) * (1 - 0.35 * flame)[:, None]                         # 火焰大片发光，压一点免得盖过人物


def fill(img):
    idx = ndi.distance_transform_edt(~ok, return_distances=False, return_indices=True)
    return img[idx[0], idx[1]]


def put(v, k):
    a = np.zeros(ok.shape + (k,))
    a[ok] = v.reshape(len(p), k)
    return fill(a)


def u8(a):
    return (np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)


mk = put(np.stack([metal, occ, wear, smooth], 1), 4)
nimg = fill(nm) * 0.5 + 0.5
aimg = put(out, 3)
eimg = put(emi, 3)
Image.fromarray(u8(mk)).save(D + 'mask.png')
Image.fromarray(u8(nimg)).save(D + 'normal.png')
Image.fromarray(u8(aimg)).save(D + 'albedo_pbr.png')
Image.fromarray(u8(eimg)).save(D + 'emission.png')
print('金属度 均值 %.2f | 光滑度 金属甲中位 %.2f 漆面 %.2f 布 %.2f 岩 %.2f | 遮蔽均值 %.2f' % (
    metal.mean(), np.median(smooth[metal_plate > 0.8]) if (metal_plate > 0.8).any() else -1, np.median(smooth[paint > 0.8]) if (paint > 0.8).any() else -1,
    np.median(smooth[cloth > 0.8]) if (cloth > 0.8).any() else -1, np.median(smooth[rock > 0.8]), occ.mean()))
print('→', D)
if PREVIEW:
    os.makedirs(PREVIEW, exist_ok=True)
    zone = np.stack([trim + glow + smoke, paint + glow * 0.5 + smoke, cloth + metal_plate * 0.5 + glow + smoke], 1) * (1 - rock[:, None] * 0.6) + rock[:, None] * 0.3
    q = 2
    sheet = np.concatenate([np.concatenate([put(col, 3)[::q, ::q], aimg[::q, ::q]], 1),
                            np.concatenate([put(zone, 3)[::q, ::q], np.repeat(mk[::q, ::q, 3:4], 3, 2)], 1),
                            np.concatenate([nimg[::q, ::q], eimg[::q, ::q]], 1)], 0)
    Image.fromarray(u8(sheet)).resize((TW, TH * 3 // 2)).save(PREVIEW + '/' + name + '_maps.jpg', quality=85)
    print('预览 →', PREVIEW)
