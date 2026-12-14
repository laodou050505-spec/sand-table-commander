"""
Midjourney 美术版战锤微缩地图 + 边缘建筑 + 主力兵种（GrimMJ）独立生产管线：
  - --clean-refs  : 对 ArtSource/GrimMJ/refs_raw/<名称>.* 做边界连通去灰底提纯，输出 1024x1024 纯白底 PNG 到 refs/
  - --clean-chars : 对 ArtSource/GrimMJ/chars/refs_raw/<兵种>.* 做同样去灰底提纯，输出至 chars/refs/
  - --textures    : 对 textures_raw/<名称>.* 做周期大尺度匀光与 GPT 亮度对齐，入库 Unity 贴图目录
  - --run         : 将建筑/植被白底原画送入 Tripo v3（多视图 -> P2-20260801 四边面 -> Smart UV 烘焙，断点续跑）
  - --run-chars   : 将 12 大主力兵种白底 T-Pose 原画送入 Tripo v3（四视图 -> P2-20260801 -> Smart UV -> Mixamo 绑骨）
  - --status      : 查看全流程（7 贴图 + 14 建筑植被 + 12 主力兵种）就绪状态
"""
import argparse
import collections
import pathlib
import shutil
import subprocess
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api
import generate_autumn_scene as base
import generate_starter_roster as char_base

PROJ = pathlib.Path(__file__).resolve().parents[2]
OUT_BASE = PROJ / "ArtSource" / "GrimMJ"
TEX_RAW_DIR = OUT_BASE / "textures_raw"
TEX_TILED_DIR = OUT_BASE / "textures_tiled"
REFS_RAW_DIR = OUT_BASE / "refs_raw"
REFS_DIR = OUT_BASE / "refs"
MODELS_DIR = OUT_BASE / "models"

CHARS_BASE = OUT_BASE / "chars"
CHARS_REFS_RAW_DIR = CHARS_BASE / "refs_raw"
CHARS_REFS_DIR = CHARS_BASE / "refs"
CHARS_MODELS_DIR = CHARS_BASE / "models"

GPT_SNAP = PROJ / "ArtSource" / "Grim_GPT_Snapshot"

# 7 张地图核心贴图配置：(目标路径相对于 Assets/_WarTable/Art/Textures, GPT 快照路径, 无缝尺寸, flatten, 是否颗粒硬切)
TEX_SPECS = {
    "grass_turf": ("grass_turf.png", "Textures/grass_turf.png", 1024, 0.65, True),
    "dry_turf": ("dry_turf.png", "Textures/dry_turf.png", 1024, 0.65, True),
    "dirt_path": ("dirt_path.png", "Textures/dirt_path.png", 1024, 0.65, True),
    "rock_face": ("rock_face.png", "Textures/rock_face.png", 1024, 0.65, True),
    "river_bed": ("river_bed.png", "Textures/river_bed.png", 1024, 0.65, True),
    "grim_castle_wall": ("Grim/grim_castle_wall.png", "Textures/Grim/grim_castle_wall.png", 2048, 0.55, False),
    "grim_dressed_stone": ("Grim/grim_dressed_stone.png", "Textures/Grim/grim_dressed_stone.png", 2048, 0.55, False),
}

# 14 件地图建筑与植被（首批 6 件核心 + 新增 8 件其余核心边缘建筑地标）
ASSETS = {
    "Kingdom_Gatehouse": {"faces": 16000, "prompt": "MJ reference"},
    "Clan_Stronghold": {"faces": 16000, "prompt": "MJ reference"},
    "Windmill": {"faces": 14000, "prompt": "MJ reference"},
    "Bush_A": {"faces": 6000, "prompt": "MJ reference"},
    "Tree_Pine_A": {"faces": 8000, "prompt": "MJ reference"},
    "Tree_Oak_A": {"faces": 8000, "prompt": "MJ reference"},
    # 新增 8 件边缘建筑地标
    "Watchtower_Ruin": {"faces": 14000, "prompt": "MJ reference"},
    "Chapel": {"faces": 14000, "prompt": "MJ reference"},
    "Ruined_Arch": {"faces": 10000, "prompt": "MJ reference"},
    "KnightStatue_Brazier": {"faces": 12000, "prompt": "MJ reference"},
    "Bridge_Stone": {"faces": 12000, "prompt": "MJ reference"},
    "Cottage_B": {"faces": 12000, "prompt": "MJ reference"},
    "Wagon_Supply": {"faces": 10000, "prompt": "MJ reference"},
    "Market_Stall": {"faces": 10000, "prompt": "MJ reference"},
    # 战争机器：帝国重型蒸汽坦克（Midjourney + Tripo P2 + Smart UV 保留光影）
    "Imperial_SteamTank": {"faces": 16000, "prompt": "MJ reference"},
}

# 12 大核心主力兵种（蓝 6 + 红 6，统一 face_limit=8000）
CHAR_TROOPS = {
    "kd_footman": {"faces": 8000},
    "kd_spearman": {"faces": 8000},
    "kd_archer": {"faces": 8000},
    "kd_knight": {"faces": 8000},
    "kd_swordsman": {"faces": 8000},
    "kd_guard": {"faces": 8000},
    "cl_warrior": {"faces": 8000},
    "cl_pikeman": {"faces": 8000},
    "cl_hunter": {"faces": 8000},
    "cl_wolfrider": {"faces": 8000},
    "cl_berserker": {"faces": 8000},
    "cl_guardian": {"faces": 8000},
}

IMG_EXTS = (".png", ".jpg", ".jpeg", ".webp")


def _find_raw_image(folder: pathlib.Path, stem: str):
    """按常见图片后缀在目录中查找原始素材文件。"""
    for ext in IMG_EXTS:
        p = folder / f"{stem}{ext}"
        if p.exists():
            return p
    return None


def _bind_base():
    """将 autumn_scene 的全局资产表与路径重定向到 GrimMJ，复用其 Tripo v3 状态机。"""
    base.ASSETS = ASSETS
    base.REFS_DIR = REFS_DIR
    base.MODELS_DIR = MODELS_DIR


def _clean_single_ref(src: pathlib.Path, dst: pathlib.Path):
    """从图像四边向外做低饱和高亮度区域连通泛洪，仅净化外部背景为 #FFFFFF 并裁切居中留 7% 白边。"""
    import numpy as np
    from PIL import Image

    im = Image.open(src).convert("RGB")
    arr = np.asarray(im, dtype=np.uint8)
    h, w, _ = arr.shape

    # 判定潜在背景候选像素：高亮（min 通道 > 205）且低彩度（RGB 极差 < 26）
    cmin = arr.min(axis=2)
    cmax = arr.max(axis=2)
    bg_cand = (cmin >= 205) & ((cmax - cmin) <= 26)

    # 仅从外边框（宽度 2 像素）出发做 4 邻域 BFS，防止误吞模型内部白色石砖或高光
    bg_mask = np.zeros((h, w), dtype=bool)
    q = collections.deque()
    for x in range(w):
        for y in (0, 1, h - 2, h - 1):
            if 0 <= y < h and bg_cand[y, x] and not bg_mask[y, x]:
                bg_mask[y, x] = True
                q.append((y, x))
    for y in range(h):
        for x in (0, 1, w - 2, w - 1):
            if 0 <= x < w and bg_cand[y, x] and not bg_mask[y, x]:
                bg_mask[y, x] = True
                q.append((y, x))

    while q:
        cy, cx = q.popleft()
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            ny, nx = cy + dy, cx + dx
            if 0 <= ny < h and 0 <= nx < w and not bg_mask[ny, nx] and bg_cand[ny, nx]:
                bg_mask[ny, nx] = True
                q.append((ny, nx))

    out = arr.copy()
    out[bg_mask] = 255

    # 根据前景非白区域计算紧致包围盒
    fg = ~bg_mask
    ys, xs = np.where(fg)
    if len(xs) == 0 or len(ys) == 0:
        crop_im = Image.fromarray(out)
    else:
        y0, y1 = int(ys.min()), int(ys.max()) + 1
        x0, x1 = int(xs.min()), int(xs.max()) + 1
        crop_im = Image.fromarray(out[y0:y1, x0:x1])

    # 缩放入 1024x1024 纯白画布中央，四边各留约 7% 安全白边
    canvas = Image.new("RGB", (1024, 1024), (255, 255, 255))
    max_span = int(1024 * 0.86)
    cw, ch = crop_im.size
    scale = min(max_span / max(1, cw), max_span / max(1, ch))
    nw, nh = max(1, int(round(cw * scale))), max(1, int(round(ch * scale)))
    resized = crop_im.resize((nw, nh), Image.LANCZOS)
    canvas.paste(resized, ((1024 - nw) // 2, (1024 - nh) // 2))
    dst.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(dst, "PNG")
    bg_pct = float(bg_mask.mean()) * 100.0
    print(f"[白底净化] {src.name} -> {dst.name} | 外部背景={bg_pct:.1f}% 前景裁剪=({cw}x{ch})->{nw}x{nh}", flush=True)


def run_clean_group(keys, raw_dir: pathlib.Path, out_dir: pathlib.Path, label: str, only=None, force=False):
    """通用白底清洗：分别支持建筑/植被与兵种 T-Pose 原画。"""
    out_dir.mkdir(parents=True, exist_ok=True)
    for name in keys:
        if only and name not in only:
            continue
        raw = _find_raw_image(raw_dir, name)
        if not raw:
            print(f"[警告] 缺少 {label} MJ 原画: {raw_dir / name}.*", flush=True)
            continue
        dst = out_dir / f"{name}.png"
        if dst.exists() and not force:
            print(f"[白底净化:{label}] 已存在跳过: {dst.name}", flush=True)
            continue
        _clean_single_ref(raw, dst)


def _luma_p50(png_path: pathlib.Path) -> float:
    """计算贴图的中位感知亮度（0..1）。"""
    import numpy as np
    from PIL import Image

    arr = np.asarray(Image.open(png_path).convert("RGB"), dtype=np.float32) / 255.0
    lum = 0.299 * arr[..., 0] + 0.587 * arr[..., 1] + 0.114 * arr[..., 2]
    return float(np.median(lum))


def _align_luma_if_needed(img_path: pathlib.Path, ref_gpt: pathlib.Path):
    """对比 GPT 原贴图中位亮度；仅在明显过暗(<0.65x)或过亮(>1.45x)时做线性增益校准。"""
    import numpy as np
    from PIL import Image

    mj_p50 = _luma_p50(img_path)
    if not ref_gpt.exists():
        print(f"  亮度检查 {img_path.name}: MJ_p50={mj_p50:.3f} (无 GPT 参考)", flush=True)
        return
    gpt_p50 = _luma_p50(ref_gpt)
    ratio = mj_p50 / max(1e-4, gpt_p50)
    gain = 1.0
    if ratio < 0.65:
        gain = (gpt_p50 * 0.78) / max(1e-4, mj_p50)
    elif ratio > 1.45:
        gain = (gpt_p50 * 1.25) / max(1e-4, mj_p50)

    if abs(gain - 1.0) > 1e-3:
        arr = np.asarray(Image.open(img_path).convert("RGB"), dtype=np.float32)
        arr = np.clip(arr * gain, 0.0, 255.0).astype(np.uint8)
        Image.fromarray(arr).save(img_path, "PNG")
        new_p50 = _luma_p50(img_path)
        print(
            f"  亮度校准 {img_path.name}: GPT_p50={gpt_p50:.3f}, MJ_p50={mj_p50:.3f} ({ratio:.2f}x) -> gain={gain:.2f} -> {new_p50:.3f}",
            flush=True,
        )
    else:
        print(
            f"  亮度匹配 {img_path.name}: GPT_p50={gpt_p50:.3f}, MJ_p50={mj_p50:.3f} ({ratio:.2f}x，保持原图)",
            flush=True,
        )


def _process_mj_tile_texture(src: pathlib.Path, dst: pathlib.Path, size: int, flatten: float):
    """处理 MJ --tile 原生无缝贴图：使用周期包裹大尺度匀光，避免错位叠影破坏砖缝与清晰度。"""
    import numpy as np
    from PIL import Image, ImageFilter

    im = Image.open(src).convert("RGB")
    if im.size != (size, size):
        im = im.resize((size, size), Image.LANCZOS)
    arr = np.asarray(im, dtype=np.float32)

    if flatten > 0:
        tiled3 = np.tile(arr, (3, 3, 1)).astype(np.uint8)
        blur_full = np.asarray(
            Image.fromarray(tiled3).filter(ImageFilter.GaussianBlur(size / 6)),
            dtype=np.float32,
        )
        blur = blur_full[size : 2 * size, size : 2 * size]
        lum = blur.mean(axis=2, keepdims=True) + 1e-3
        arr = arr * ((lum.mean() / lum) ** flatten)

    dst.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(np.clip(arr, 0.0, 255.0).astype(np.uint8)).save(dst, "PNG")


def run_textures(only=None, force=False):
    """处理 7 张 MJ 地表与城墙无缝贴图并覆盖至 Unity Assets/_WarTable/Art/Textures/。"""
    TEX_RAW_DIR.mkdir(parents=True, exist_ok=True)
    TEX_TILED_DIR.mkdir(parents=True, exist_ok=True)
    unity_tex_root = PROJ / "Assets" / "_WarTable" / "Art" / "Textures"

    for name, (unity_rel, gpt_rel, size, flatten, _hard) in TEX_SPECS.items():
        if only and name not in only:
            continue
        raw = _find_raw_image(TEX_RAW_DIR, name)
        if not raw:
            print(f"[警告] 缺少 MJ 纹理原图: {TEX_RAW_DIR / name}.*", flush=True)
            continue
        tiled = TEX_TILED_DIR / f"{name}.png"
        if not tiled.exists() or force:
            _process_mj_tile_texture(raw, tiled, size, flatten * 0.65)
            _align_luma_if_needed(tiled, GPT_SNAP / gpt_rel)
        dst = unity_tex_root / unity_rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(tiled, dst)
        print(f"[MJ 纹理入库] {tiled.name} -> {dst.relative_to(PROJ)}", flush=True)


def run_chars_tripo(cfg: api.EnvConfig, target_names):
    """复用 generate_starter_roster._advance 并发调度 12 位 MJ 主力兵种建模 + Smart UV + Mixamo 绑骨。"""
    char_base.REFS_DIR = CHARS_REFS_DIR
    char_base.MODELS_DIR = CHARS_MODELS_DIR
    for rnd in range(400):
        summary, all_terminal, limited, submits = {}, True, False, 0
        for n in target_names:
            allow = (not limited) and submits < 3
            try:
                res, sub, hit = char_base._advance(cfg, n, allow_new_submit=allow, faces=CHAR_TROOPS[n]["faces"])
                if sub:
                    submits += 1
                    time.sleep(1.0)
                limited = limited or hit
            except Exception as e:
                res = f"err({str(e)[:80]})"
            summary[n] = res
            if res not in ("done", "missing-ref", "rig-failed") and not res.startswith("err("):
                all_terminal = False
        print(f"[{time.strftime('%H:%M:%S')} 兵种轮次 {rnd:03d}] " + " | ".join(f"{k}:{v}" for k, v in summary.items()), flush=True)
        if all_terminal:
            break
        time.sleep(12 if limited else 8)


def print_status():
    """打印 MJ 7 张贴图、14 件建筑植被与 12 位主力兵种的全链路完成状态。"""
    print("=== MJ 地图贴图 (7 张) ===")
    for name in TEX_SPECS:
        raw = _find_raw_image(TEX_RAW_DIR, name)
        tiled = TEX_TILED_DIR / f"{name}.png"
        print(f"  {name:20s}: raw={raw.name if raw else None} tiled={tiled.exists()}")
    print(f"=== MJ 建筑与植被 ({len(ASSETS)} 件) ===")
    for name in ASSETS:
        raw = _find_raw_image(REFS_RAW_DIR, name)
        ref = REFS_DIR / f"{name}.png"
        sf = MODELS_DIR / name / "state.json"
        st = base._load_state(sf) if sf.exists() else {}
        keys = [k for k in ("ref_token", "mv_result", "model_result", "uv_result", "done") if k in st]
        asm = (MODELS_DIR / name / "assembled.txt").exists()
        print(f"  {name:20s}: raw={bool(raw)} ref={ref.exists()} tripo={keys} assembled={asm}")
    print(f"=== MJ 主力兵种 ({len(CHAR_TROOPS)} 位) ===")
    for name in CHAR_TROOPS:
        raw = _find_raw_image(CHARS_REFS_RAW_DIR, name)
        ref = CHARS_REFS_DIR / f"{name}.png"
        st = char_base._load(CHARS_MODELS_DIR / name / "state.json")
        keys = [k for k in ("ref_token", "mv_result", "model_result", "uv_result", "rig_result", "done") if k in st]
        rig = (CHARS_MODELS_DIR / name / "rig.glb").exists()
        asm = (CHARS_MODELS_DIR / name / "assembled.txt").exists()
        print(f"  {name:20s}: raw={bool(raw)} ref={ref.exists()} rig={rig} tripo={keys} assembled={asm}")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--clean-refs", action="store_true", help="净化建筑/植被原画背景到 refs/")
    ap.add_argument("--clean-chars", action="store_true", help="净化兵种 T-Pose 原画背景到 chars/refs/")
    ap.add_argument("--textures", action="store_true", help="处理并入库 7 张无缝贴图")
    ap.add_argument("--run", action="store_true", help="推进建筑/植被 Tripo v3 -> P2 -> Smart UV")
    ap.add_argument("--run-chars", action="store_true", help="推进主力兵种 Tripo v3 -> P2 -> Smart UV -> Mixamo 绑骨")
    ap.add_argument("--status", action="store_true", help="显示当前全资产进度")
    ap.add_argument("--force", action="store_true", help="强制覆盖已有产出")
    ap.add_argument("names", nargs="*")
    args = ap.parse_args()

    _bind_base()
    only = set(args.names) or None

    if args.status:
        print_status()
        return

    if args.clean_refs or args.clean_chars or args.textures:
        try:
            import numpy  # noqa: F401
            from PIL import Image  # noqa: F401
        except ImportError:
            subprocess.run(["uv", "run", "--quiet", "--with", "numpy", "--with", "pillow", "python", __file__, *sys.argv[1:]], check=True)
            return

    if args.clean_refs:
        run_clean_group(ASSETS.keys(), REFS_RAW_DIR, REFS_DIR, "建筑/植被", only, args.force)
    if args.clean_chars:
        run_clean_group(CHAR_TROOPS.keys(), CHARS_REFS_RAW_DIR, CHARS_REFS_DIR, "兵种T-Pose", only, args.force)
    if args.textures:
        run_textures(only, args.force)
    if args.run:
        cfg = api.EnvConfig()
        target_names = [n for n in ASSETS if not only or n in only]
        base.run_tripo_pipeline(cfg, target_names)
        print("=== Tripo 建筑产出明细 ===")
        for n in target_names:
            folder = MODELS_DIR / n
            st = base._load_state(folder / "state.json")
            uv_p = folder / "smart_uv.glb"
            mod_p = folder / "model.glb"
            glb = uv_p if uv_p.exists() else mod_p
            sz = f"{glb.stat().st_size / 1024:.1f} KB" if glb.exists() else "缺失"
            print(f"  {n}: done={st.get('done')} glb={glb.name if glb.exists() else None} ({sz})")
    if args.run_chars:
        cfg = api.EnvConfig()
        target_names = [n for n in CHAR_TROOPS if not only or n in only]
        run_chars_tripo(cfg, target_names)
        print("=== Tripo 兵种产出明细 ===")
        for n in target_names:
            folder = CHARS_MODELS_DIR / n
            st = char_base._load(folder / "state.json")
            rig_p = folder / "rig.glb"
            sz = f"{rig_p.stat().st_size / 1024:.1f} KB" if rig_p.exists() else "缺失"
            print(f"  {n}: done={st.get('done')} rig={rig_p.exists()} ({sz}) uv_skip={st.get('uv_skipped')} rig_err={bool(st.get('rig_error'))}")


if __name__ == "__main__":
    main()
