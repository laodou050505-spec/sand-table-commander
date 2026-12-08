"""
战锤写实微缩（Grim Diorama，12-08）兵种「材质分区遮罩」管线 —— 借映纹工坊「多视角投射 + ORM 分区」思路：
  --gen   兵种...  : 用兵种 Tripo 四视图里的正 / 背视图，调 Lumina /images/edits 生成平涂材质 ID 图
                    （钢铁蓝 / 黄铜黄 / 皮木红 / 皮肤绿 / 布料品红 / 白底），落到 chars/models/<兵种>/matid_<视图>.png
                    付费请求：顺序提交，单张失败直接跳过、不自动重跑；已存在的跳过。
  --qa    兵种...  : 剪影 IoU（ID 图 vs 原视图）+ 各类占比，不合格的视图在投射时会被忽略（退回着色器色度猜测）
  --bake  兵种...  : Blender 导出 rig.glb 的三角面 / UV / 法线（blender_dump_mesh.py）→ numpy Z-buffer 正交投射，
                    按法线朝向在正 / 背两视图间择优 → 1024 UV 类别图 → 写进 Demo/troops/<兵种>_tex/Color_stylized.png 的 Alpha
                    （RGB 原样保留；原图备份到 ArtSource/Grim/chars/albedo_orig/）。
Alpha 编码（StylizedMini 的 _MatMask=1 时读取）：1.0 布 / 0.75 皮木 / 0.5 皮肤 / 0.25 黄铜 / 0.0 钢铁。
注意：blender_assemble.py grimchar 重组装会把 Color_stylized.png 覆盖成纯 RGB（Unity 侧自动退回色度猜测），
     重组装后需再跑一次 --bake（ID 图已在，不再花钱）。
"""
import argparse
import json
import pathlib
import shutil
import subprocess
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

PROJ = pathlib.Path(__file__).resolve().parents[2]
CHARS = PROJ / "ArtSource" / "Grim" / "chars" / "models"
ALBEDO_BAK = PROJ / "ArtSource" / "Grim" / "chars" / "albedo_orig"
TROOPS_TEX = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops"
BLENDER = "/Applications/Blender.app/Contents/MacOS/Blender"
VIEWS = ("front", "back")

# 类别：名称、ID 图颜色、写入 Alpha 的值
CLASSES = [
    ("steel", (0, 0, 255), 0.0),
    ("brass", (255, 255, 0), 0.25),
    ("skin", (0, 255, 0), 0.5),
    ("leather", (255, 0, 0), 0.75),
    ("cloth", (255, 0, 255), 1.0),
]
BG = (255, 255, 255)

PROMPT = (
    "Convert this exact image into a flat material-ID segmentation map for a 3D texturing pipeline. "
    "Keep the figure's silhouette, pose, framing, scale and position EXACTLY identical and pixel-aligned to the input image; "
    "do not move, resize, crop or redraw the figure. Fill every visible surface of the figure with ONE flat solid colour according to its material, "
    "with absolutely no shading, no gradients, no outlines, no texture, no lighting, no anti-aliasing noise: "
    "pure blue #0000FF = all steel and iron (armour plates, breastplate, helmet, gorget, chainmail, bracers made of metal, rusted iron plates, iron collars and bands); "
    "pure yellow #FFFF00 = brass, bronze or gold (buckles, rivets, studs, round bosses, decorative trim); "
    "pure red #FF0000 = leather, wood, fur, bone, rope and hair (belts, straps, pouches, boots, leather bracers and armour, pelts, bone trophies, hair, beard); "
    "pure green #00FF00 = bare skin (face, ears, hands, bare arms, bare torso); "
    "pure magenta #FF00FF = cloth and fabric (doublet, puffed sleeves, hose, trousers, tabard, surcoat, rags, hood, padded gambeson, loincloth, bandana). "
    "The background stays pure white #FFFFFF. Only these six colours may appear in the image."
)


def _np():
    import numpy as np
    from PIL import Image
    return np, Image


# ---------------------------------------------------------------------------
# 1) 生图：正 / 背视图 → 材质 ID 图
# ---------------------------------------------------------------------------
def run_gen(names, model, force=False):
    import api_client as api
    cfg = api.EnvConfig()
    for n in names:
        for v in VIEWS:
            src = CHARS / n / f"view_{v}.png"
            dst = CHARS / n / f"matid_{v}.png"
            if not src.exists():
                print(f"[材质ID] {n}/{v} 缺少视图，跳过", flush=True)
                continue
            if dst.exists() and not force:
                print(f"[材质ID] {n}/{v} 已存在跳过", flush=True)
                continue
            print(f"[材质ID] {n}/{v} 提交 {model} ...", flush=True)
            try:
                api.edit_image(cfg, PROMPT, model, src, dst, size="1024x1024")
                print(f"[材质ID] {n}/{v} 完成 → {dst.relative_to(PROJ)}", flush=True)
            except Exception as e:   # 付费请求失败：记录后跳过，不自动重跑
                print(f"[材质ID] {n}/{v} 失败（不重跑）：{str(e)[:200]}", flush=True)


# ---------------------------------------------------------------------------
# 2) 审图：剪影 IoU 与类别占比
# ---------------------------------------------------------------------------
OFF_PALETTE = 70.0    # 离最近调色板颜色超过这个 RGB 距离 = 生图模型画的图案 / 描边（如罩袍鹰徽画成深蓝）→ 视为未知


def classify(rgb, off_palette=None):
    """把 ID 图的每个像素吸附到最近的类别（白底 = -1）；off_palette 给定时，离调色板太远的像素记 -2（未知）。"""
    np, _ = _np()
    pal = np.array([c[1] for c in CLASSES] + [BG], dtype=np.float32)
    d = ((rgb[..., None, :].astype(np.float32) - pal[None, None]) ** 2).sum(-1)
    idx = d.argmin(-1)
    idx[idx == len(CLASSES)] = -1
    if off_palette is not None:
        idx[np.sqrt(d.min(-1)) > off_palette] = -2
    return idx


def silhouette(rgb):
    np, _ = _np()
    return (rgb.astype(np.int16).min(-1) < 236)


def qa_view(n, v):
    np, Image = _np()
    src = CHARS / n / f"view_{v}.png"
    idp = CHARS / n / f"matid_{v}.png"
    if not idp.exists():
        return None
    a = np.asarray(Image.open(src).convert("RGB"))
    b = np.asarray(Image.open(idp).convert("RGB").resize(a.shape[1::-1], Image.NEAREST))
    cls = classify(b)
    sa, sb = silhouette(a), cls >= 0
    iou = float((sa & sb).sum()) / max(1, float((sa | sb).sum()))
    fr = {c[0]: round(float((cls == i).sum()) / max(1, sb.sum()), 3) for i, c in enumerate(CLASSES)}
    # 平涂程度：离最近类别颜色的平均距离（越小越干净）
    pal = np.array([c[1] for c in CLASSES] + [BG], dtype=np.float32)
    dmin = np.sqrt(((b[..., None, :].astype(np.float32) - pal[None, None]) ** 2).sum(-1).min(-1))
    flat = float(dmin[sb].mean()) if sb.any() else 999.0
    return {"iou": round(iou, 3), "flat": round(flat, 1), "frac": fr, "ok": iou >= 0.88 and flat < 40}


def run_qa(names):
    out = {}
    for n in names:
        for v in VIEWS:
            r = qa_view(n, v)
            if r is None:
                continue
            out[f"{n}/{v}"] = r
            print(f"[审图] {n:14s} {v:5s} IoU={r['iou']:.3f} 平涂残差={r['flat']:5.1f} {'合格' if r['ok'] else '不合格'} {r['frac']}", flush=True)
        (CHARS / n / "matid_qa.json").write_text(json.dumps({k: v for k, v in out.items() if k.startswith(n + "/")}, ensure_ascii=False, indent=1))
    return out


# ---------------------------------------------------------------------------
# 3) 投射烘焙：rig.glb 三角面 → 正交 Z-buffer → UV 类别图 → Alpha
# ---------------------------------------------------------------------------
def dump_mesh(n):
    npz = CHARS / n / "mesh_dump.npz"
    glb = CHARS / n / "rig.glb"
    if npz.exists() and npz.stat().st_mtime > glb.stat().st_mtime:
        return npz
    script = pathlib.Path(__file__).resolve().parent / "blender_dump_mesh.py"
    subprocess.run([BLENDER, "-b", "--factory-startup", "-P", str(script), "--", str(glb), str(npz)],
                   check=True, stdout=subprocess.DEVNULL)
    return npz


def _raster(tri2d, attr, W, H, zbuf=None, depth=None, out=None):
    """逐三角形重心插值光栅化（numpy 向量化到三角形内像素）。
    tri2d: (T,3,2) 像素坐标；depth: (T,3) 越小越靠近相机；attr: (T,3,C) 待插值属性。
    zbuf 模式：只写 Z-buffer；out 模式：写属性（不做深度测试）。"""
    np, _ = _np()
    for t in range(tri2d.shape[0]):
        p = tri2d[t]
        x0, y0 = np.floor(p.min(0)).astype(int)
        x1, y1 = np.ceil(p.max(0)).astype(int)
        x0, y0 = max(x0, 0), max(y0, 0)
        x1, y1 = min(x1, W - 1), min(y1, H - 1)
        if x1 < x0 or y1 < y0:
            continue
        xs, ys = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
        (ax, ay), (bx, by), (cx, cy) = p
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        w0 = ((by - cy) * (xs - cx) + (cx - bx) * (ys - cy)) / den
        w1 = ((cy - ay) * (xs - cx) + (ax - cx) * (ys - cy)) / den
        w2 = 1.0 - w0 - w1
        eps = -1e-3
        inside = (w0 >= eps) & (w1 >= eps) & (w2 >= eps)
        if not inside.any():
            continue
        yy = (ys[inside] - 0.5).astype(int)
        xx = (xs[inside] - 0.5).astype(int)
        ww = np.stack([w0[inside], w1[inside], w2[inside]], -1)
        if zbuf is not None:
            z = ww @ depth[t]
            np.minimum.at(zbuf, (yy, xx), z)
        if out is not None:
            out[yy, xx] = ww @ attr[t]
    return zbuf if zbuf is not None else out


def _fit_view(P2, sil):
    """把网格正交投影坐标 P2 (N,2：横向、纵向，单位米) 映射到视图像素：按剪影外框等比缩放 + 平移。"""
    np, _ = _np()
    ys, xs = np.nonzero(sil)
    ix0, ix1, iy0, iy1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    mx0, my0 = P2.min(0)
    mx1, my1 = P2.max(0)
    s = (iy1 - iy0) / (my1 - my0)                     # 纵向（身高）最稳：按高度定比例
    cx_img, cx_m = 0.5 * (ix0 + ix1), 0.5 * (mx0 + mx1)
    px = (P2[:, 0] - cx_m) * s + cx_img
    py = iy1 - (P2[:, 1] - my0) * s                   # 图像 y 向下
    return np.stack([px, py], -1), s


MIN_FACING = 0.25     # 掠射面（法线与视线夹角 > ~75°）不直接投射，交给 UV 岛内扩散
EDGE_R = 5            # ID 图类别交界 ±5 像素内视为「不确定」，改由反照率颜色似然在候选类别间裁决


def _refine_fit(pix, F, depth, sil, W, H):
    """在等比缩放 ±4%、平移 ±16 像素内搜索，使网格剪影与原视图剪影 IoU 最大（先粗后细，半分辨率评估）。"""
    np, _ = _np()
    zbuf = np.full((H, W), np.inf, np.float32)
    _raster(pix[F], None, W, H, zbuf=zbuf, depth=depth[F])
    m2, s2 = np.isfinite(zbuf)[::2, ::2], sil[::2, ::2]
    ys, xs = np.nonzero(sil)
    cx, cy = 0.5 * (xs.min() + xs.max()), float(ys.max())
    qy, qx = np.mgrid[0:H:2, 0:W:2].astype(np.float32)

    def iou(sc, dx, dy):
        ix = ((cx + (qx - dx - cx) / sc) / 2).astype(int)
        iy = ((cy + (qy - dy - cy) / sc) / 2).astype(int)
        ok = (ix >= 0) & (ix < m2.shape[1]) & (iy >= 0) & (iy < m2.shape[0])
        mt = np.zeros_like(s2)
        mt[ok] = m2[iy[ok], ix[ok]]
        return float((mt & s2).sum()) / max(1, float((mt | s2).sum()))

    best = (iou(1.0, 0, 0), 1.0, 0, 0)
    for sc in np.linspace(0.96, 1.04, 5):
        for dx in range(-16, 17, 4):
            for dy in range(-16, 17, 4):
                r = iou(sc, dx, dy)
                if r > best[0]:
                    best = (r, sc, dx, dy)
    _, sc0, dx0, dy0 = best
    for sc in (sc0 - 0.01, sc0, sc0 + 0.01):
        for dx in range(dx0 - 3, dx0 + 4):
            for dy in range(dy0 - 3, dy0 + 4):
                r = iou(sc, dx, dy)
                if r > best[0]:
                    best = (r, sc, dx, dy)
    _, sc, dx, dy = best
    out = pix.copy()
    out[:, 0] = cx + sc * (pix[:, 0] - cx) + dx
    out[:, 1] = cy + sc * (pix[:, 1] - cy) + dy
    return out, (round(float(sc), 3), int(dx), int(dy))


def _project(V, F, N, tri_uv, look, sil, UVW=1024, W=1024, H=1024, refine=True):
    """沿 look 方向正交投影：返回每个 UV 纹素在视图中的像素坐标、可见性（Z-buffer 深度测试）、朝向、网格剪影 IoU。
    画面右 = look × 上(+Z)，与真实相机一致（不镜像）。"""
    np, _ = _np()
    up = np.array([0.0, 0.0, 1.0])
    right = np.cross(look, up)
    P2 = np.stack([V @ right, V[:, 2]], -1)
    pix, _s = _fit_view(P2, sil)
    depth = V @ look                                    # 沿视线越小越靠近相机
    fit = None
    if refine:
        pix, fit = _refine_fit(pix, F, depth, sil, W, H)
    zbuf = np.full((H, W), np.inf, np.float32)
    _raster(pix[F], None, W, H, zbuf=zbuf, depth=depth[F])
    mesh_sil = np.isfinite(zbuf)
    iou = float((mesh_sil & sil).sum()) / max(1, float((mesh_sil | sil).sum()))
    facing = -(N @ look)                                # >0：面朝相机
    Tsel = np.nonzero(facing > 0.05)[0]
    attr = np.concatenate([pix[F][Tsel], depth[F][Tsel][..., None], np.repeat(facing[Tsel][:, None, None], 3, 1)], -1)
    texel = np.full((UVW, UVW, 4), np.nan, np.float32)
    _raster(tri_uv[Tsel], attr, UVW, UVW, out=texel)
    ok = np.isfinite(texel[..., 0])
    tx = np.clip(np.nan_to_num(texel[..., 0]), 0, W - 1).astype(int)
    ty = np.clip(np.nan_to_num(texel[..., 1]), 0, H - 1).astype(int)
    tol = 0.012 * (V[:, 2].max() - V[:, 2].min())    # 身高 1.2% 的深度容差
    vis = ok & (texel[..., 2] <= zbuf[ty, tx] + tol)
    return {"tx": tx, "ty": ty, "vis": vis, "facing": np.nan_to_num(texel[..., 3]), "iou": iou, "mesh_sil": mesh_sil, "fit": fit}


def _candidate_bits(idimg):
    """每个像素 EDGE_R 邻域内出现过的类别位掩码（bit k = 类别 k）。"""
    np, Image = _np()
    bits = np.zeros(idimg.shape, np.int32)
    for k in range(len(CLASSES)):
        m = Image.fromarray(((idimg == k) * 255).astype(np.uint8)).filter(__import__("PIL.ImageFilter").ImageFilter.MaxFilter(2 * EDGE_R + 1))
        bits |= (np.asarray(m) > 0).astype(np.int32) << k
    return bits


def _color_bin(rgb):
    np, _ = _np()
    q = (rgb.astype(np.int32) >> 4)                     # 16 级 / 通道
    return (q[..., 0] << 8) | (q[..., 1] << 4) | q[..., 2]


def bake(n, albedo, dbg_dir=None):
    np, Image = _np()
    d = np.load(dump_mesh(n))
    V, F, UV, N = d["verts"], d["faces"], d["uvs"], d["fnormals"]   # Blender 世界坐标 Z 向上；UV:(T,3,2)
    qa = json.loads((CHARS / n / "matid_qa.json").read_text()) if (CHARS / n / "matid_qa.json").exists() else {}
    UVW = albedo.shape[0]
    K = len(CLASSES)
    tri_uv = UV * UVW
    tri_uv[..., 1] = UVW - tri_uv[..., 1]               # UV v 向上 → 图像行向下
    used = np.isfinite(_raster(tri_uv, np.zeros((len(F), 3, 1), np.float32), UVW, UVW,
                               out=np.full((UVW, UVW, 1), np.nan, np.float32))[..., 0])
    # 双臂展开方向 = 横轴；另一水平轴 = 视线轴。正 / 反两个朝向用「反照率 vs 原正视图」颜色差二选一
    ext = V.max(0) - V.min(0)
    D = np.array([0.0, 1.0, 0.0]) if ext[0] > ext[1] else np.array([1.0, 0.0, 0.0])
    src_f = np.asarray(Image.open(CHARS / n / "view_front.png").convert("RGB")).astype(np.float32)
    sil_f = silhouette(src_f.astype(np.uint8))
    best = None
    for sd in (1.0, -1.0):
        pr = _project(V, F, N, tri_uv, sd * D, sil_f, UVW, refine=False)
        vis, tx, ty = pr["vis"], pr["tx"], pr["ty"]
        diff = float(np.abs(albedo[vis].astype(np.float32) - src_f[ty[vis], tx[vis]]).mean())
        print(f"[投射] {n} 正视图候选 look={sd * D} 剪影IoU={pr['iou']:.3f} 颜色差={diff:.1f}", flush=True)
        if best is None or diff < best[1]:
            best = (sd * D, diff)
    look_front = best[0]
    report = {"look_front": look_front.tolist(), "color_diff": round(best[1], 1)}

    # 1) 各视图投射：确定纹素（邻域单一类别）直接取类；交界纹素只记候选位
    per = {}
    for v in VIEWS:
        key = f"{n}/{v}"
        idp = CHARS / n / f"matid_{v}.png"
        if not idp.exists() or not qa.get(key, {}).get("ok"):
            print(f"[投射] {key} 无合格 ID 图，跳过", flush=True)
            continue
        src = np.asarray(Image.open(CHARS / n / f"view_{v}.png").convert("RGB"))
        idimg = classify(np.asarray(Image.open(idp).convert("RGB").resize(src.shape[1::-1], Image.NEAREST)), OFF_PALETTE)
        sil = silhouette(src)
        pr = _project(V, F, N, tri_uv, look_front if v == "front" else -look_front, sil, UVW)
        bits = _candidate_bits(idimg)[pr["ty"], pr["tx"]]
        use = pr["vis"] & (pr["facing"] >= MIN_FACING) & (bits > 0)
        cls = idimg[pr["ty"], pr["tx"]]
        single = use & (bits & (bits - 1) == 0) & (cls >= 0)
        per[v] = {"bits": np.where(use, bits, 0), "cls": np.where(single, cls, -1), "w": np.where(use, pr["facing"] ** 2, -1.0), "pr": pr}
        report[v] = {"mesh_iou": round(pr["iou"], 3), "fit": pr["fit"], "texels": int(use.sum()), "certain": int(single.sum())}
        print(f"[投射] {key} 精配准 {pr['fit']} 网格剪影 IoU={pr['iou']:.3f} 采样纹素 {int(use.sum())}（确定 {int(single.sum())}）", flush=True)
        if dbg_dir:
            dbg = np.zeros(src.shape, np.uint8)
            dbg[sil] = (120, 120, 120)
            dbg[pr["mesh_sil"] & ~sil] = (255, 0, 0)
            dbg[pr["mesh_sil"] & sil] = (230, 230, 230)
            Image.fromarray(dbg).save(dbg_dir / f"{n}_{v}_silfit.png")
    if not per:
        return None, report

    # 2) 用确定纹素建「类别 → 反照率颜色」直方图似然
    cb = _color_bin(albedo)
    hist = np.ones((K, 4096), np.float64)
    for p in per.values():
        m = p["cls"] >= 0
        np.add.at(hist, (p["cls"][m], cb[m]), 1.0)
    loglik = np.log(hist / hist.sum(1, keepdims=True))

    # 3) 每个视图裁决交界纹素：候选类别中颜色似然最大者；再按朝向权重在视图间择优
    best_w = np.full((UVW, UVW), -1.0, np.float32)
    best_c = np.full((UVW, UVW), -1, np.int16)
    for p in per.values():
        c = p["cls"].copy()
        amb = (p["bits"] > 0) & (c < 0)
        if amb.any():
            ll = loglik[:, cb[amb]]                                       # (K, M)
            allowed = ((p["bits"][amb][None, :] >> np.arange(K)[:, None]) & 1) > 0
            c[amb] = np.where(allowed, ll, -np.inf).argmax(0)
        upd = (p["w"] > best_w) & (c >= 0)
        best_w[upd] = p["w"][upd]
        best_c[upd] = c[upd]
    covered = float((best_c[used] >= 0).mean())

    # 4) 没被投射到的纹素（侧面 / 腋下 / 掠射面）：只在 UV 岛内部扩散（不跨缝隙），剩余的按颜色似然全类别判定
    c = best_c.copy()
    for _ in range(48):
        miss = used & (c < 0)
        if not miss.any():
            break
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            nb = np.roll(np.roll(c, dy, 0), dx, 1)
            take = miss & (nb >= 0) & (c < 0)
            c[take] = nb[take]
    rest = used & (c < 0)
    if rest.any():
        c[rest] = loglik[:, cb[rest]].argmax(0)
    # 4b) 颜色否决：生图模型偶尔把王国海军蓝布条 / 罩袍鹰徽画成「钢」蓝。真钢在这批贴图里几乎没有色度（p90 < 0.06）且不偏蓝，
    #     所以「钢」标签 + 反照率明显偏蓝且有色度 → 改判为布（实测 kd_swordsman 7%、kd_guard 1%，kd_footman / 兽人 0%）
    f = albedo.astype(np.float32) / 255.0
    navy = ((f[..., 2] - f[..., 0]) > 0.06) & ((f.max(-1) - f.min(-1)) > 0.08)
    veto = used & (c == 0) & navy
    c[veto] = K - 1
    report["navy_veto"] = int(veto.sum())
    # 5) 外扩进 UV 缝隙 8 圈（防 mip 渗色），其余空白填布料
    for _ in range(8):
        miss = c < 0
        for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
            nb = np.roll(np.roll(c, dy, 0), dx, 1)
            take = miss & (nb >= 0) & (c < 0)
            c[take] = nb[take]
    c[c < 0] = K - 1
    report["covered"] = round(covered, 3)
    report["used_frac"] = {cl[0]: round(float((c[used] == i).mean()), 3) for i, cl in enumerate(CLASSES)}

    # 6) 目检图：最终 UV 类别回投到正 / 背视图（应与 matid_*.png 一致）
    if dbg_dir:
        pal = np.array([cl[1] for cl in CLASSES], np.uint8)
        for v, p in per.items():
            pr = p["pr"]
            img = np.full((1024, 1024, 3), 255, np.uint8)
            m = pr["vis"]
            img[pr["ty"][m], pr["tx"][m]] = pal[c[m]]
            Image.fromarray(img).save(dbg_dir / f"{n}_{v}_reproj.png")
    return c, report


def load_albedo(n):
    """当前贴图的 RGB（写 Alpha 时 RGB 原样保留，所以已写过遮罩的贴图 RGB 仍是原色）。
    贴图还没有 Alpha（Blender 刚导出 / 重组装过）→ 刷新备份。"""
    np, Image = _np()
    tex = TROOPS_TEX / f"{n}_tex" / "Color_stylized.png"
    im = Image.open(tex)
    if "A" not in im.getbands():
        ALBEDO_BAK.mkdir(parents=True, exist_ok=True)
        shutil.copy2(tex, ALBEDO_BAK / f"{n}_Color_stylized.png")
    return np.asarray(im.convert("RGB"))


def write_alpha(n, rgb, cls):
    np, Image = _np()
    tex = TROOPS_TEX / f"{n}_tex" / "Color_stylized.png"
    lut = np.array([round(c[2] * 255) for c in CLASSES], np.uint8)
    Image.fromarray(np.dstack([rgb, lut[cls]]), "RGBA").save(tex)
    # Unity 侧（GrimDioramaOverhaul）凭这个标记 + 贴图确有 Alpha 才把材质切到 _MatMask=1
    (CHARS / n / "matmask.txt").write_text(" ".join(f"{c[0]}={c[2]}" for c in CLASSES) + "\n")


def run_bake(names, dbg_dir):
    np, Image = _np()
    dbg_dir = pathlib.Path(dbg_dir)
    dbg_dir.mkdir(parents=True, exist_ok=True)
    pal = np.array([c[1] for c in CLASSES], np.uint8)
    summary = {}
    for n in names:
        if not (CHARS / n / "rig.glb").exists():
            continue
        albedo = load_albedo(n)
        cls, rep = bake(n, albedo, dbg_dir)
        summary[n] = rep
        if cls is None:
            print(f"[投射] {n} 无可用视图，保持色度猜测（不写 Alpha）", flush=True)
            continue
        write_alpha(n, albedo, cls)
        Image.fromarray(pal[cls]).save(dbg_dir / f"{n}_uvclass.png")
        print(f"[投射] {n} 投射覆盖 {rep['covered']:.1%} → Alpha 已写入；UV 类别占比 {rep['used_frac']}", flush=True)
    (dbg_dir / "bake_summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--gen", action="store_true")
    ap.add_argument("--qa", action="store_true")
    ap.add_argument("--bake", action="store_true")
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--model", default="gpt-image-2.5-sunburst")
    ap.add_argument("--dbg", default="/tmp/grim_matid")
    ap.add_argument("names", nargs="*")
    a = ap.parse_args()
    names = a.names or sorted(p.name for p in CHARS.iterdir() if (p / "rig.glb").exists())
    if a.gen:
        run_gen(names, a.model, a.force)
    if a.qa:
        run_qa(names)
    if a.bake:
        run_bake(names, a.dbg)


if __name__ == "__main__":
    main()
