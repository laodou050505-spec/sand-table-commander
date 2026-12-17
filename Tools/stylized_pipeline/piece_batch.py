"""
棋子库批量生产驱动（12-15）：
  1. 定妆图：按 piece_roster.json 串行调 Tripo 生图（banana_pro，一次只能跑一个任务）→ ArtSource/Pieces/refs/<id>.png
  2. 建模：复用 generate_starter_roster._advance（四视图 → P2 → Smart UV → Mixamo 绑骨，断点续跑、429 退避）
     → ArtSource/Pieces/models/<id>/{model.glb, smart_uv.glb, rig.glb}
密钥：运行时从钥匙串 codex.tripo-image.api-key 读，不写文件、不打印。不改同事的 api_client / generate_starter_roster。
用法：python3 piece_batch.py [--refs] [--run] [--status] [--v2] [id ...]
  --v2（12-16）：用新定妆图的 A 字版（refs_v2/<id>_apose.png，用户已确认外观）→ models_v2/<id>/，可带 user_sample（模拟玩家上传的那个）
"""
import argparse
import json
import pathlib
import shutil
import subprocess
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import api_client as api
import generate_starter_roster as base

PROJ = HERE.parents[1]
OUT = PROJ / "ArtSource" / "Pieces"
REFS_DIR = OUT / "refs"
MODELS_DIR = OUT / "models"
ROSTER = json.loads((HERE / "piece_roster.json").read_text(encoding="utf-8"))
CLIENT = pathlib.Path.home() / "Library" / "Application Support" / "Claude-Tripo" / "tripo_client.py"

STYLE = ("Character reference of ONE figure: a realistic heroic-scale grimdark 28mm tabletop wargaming miniature, "
         "like a professionally hand-painted display miniature in a studio photo: muted desaturated palette, dark wash in recesses, "
         "drybrushed edge highlights, chipped tarnished metal, scuffed leather, weathered cloth. Strong sculpted light and shadow on the model "
         "(key light upper left, deep painted shadows, lit edges); about 6 heads tall, slightly enlarged hands and head; NOT chibi, NOT cartoon, NOT toy-like.")
POSE = ("Pose: strict symmetrical T-pose for rigging, upright, facing camera, arms straight out horizontally at shoulder height, palms down, "
        "empty open hands, legs straight slightly apart, full body head to feet, front view. Pure white background, no base, no ground, no shadow, "
        "no weapon, no shield, nothing in hands, no text. Compact solid silhouette: no cape, no loose chains, no floating parts, no thin dangling strips, no tall spikes.")


def prompt(pid):
    p = ROSTER["pieces"][pid]
    return f"{STYLE}\n{ROSTER['factions'][p['faction']]}\nThe figure: {p['desc']}.\n{POSE}"


def keychain_key():
    return subprocess.run(["security", "find-generic-password", "-s", "codex.tripo-image.api-key", "-w"],
                          check=True, capture_output=True, text=True).stdout.strip()


def _upload_v3_only(cfg, file_path):
    """同事的 api.tripo_upload 在 v3 上传失败（慢网络）时会退到 v2，拿到的 uuid 凭证 v3 建模接口不认（报 input task not found）→ 只走 v3，失败就重试。"""
    last = None
    for i in range(6):
        try:
            res = api._multipart_upload(f"{cfg.tripo_v3_base}/files", cfg.tripo_key, file_path)
            data = res.get("data") or res
            tok = data.get("file_token")
            if tok and str(tok).startswith("file_"):
                return tok
            last = res
        except Exception as e:
            last = e
        time.sleep(10 * (i + 1))
    raise RuntimeError(f"v3 上传失败 {file_path.name}: {str(last)[:200]}")


api.tripo_upload = _upload_v3_only


def make_cfg():
    cfg = object.__new__(api.EnvConfig)   # 绕过它读 ~/Downloads/.env 的构造函数
    cfg.tripo_key = keychain_key()
    cfg.tripo_v3_base = "https://openapi.tripo3d.ai/v3"
    cfg.tripo_v2_base = "https://api.tripo3d.ai/v2/openapi"
    cfg.lumina_base, cfg.lumina_key = "", ""
    return cfg


def adopt_existing(pid):
    """之前用生图工具单独出的图在 refs/<id>/01_*.png，收成 refs/<id>.png。"""
    dst = REFS_DIR / f"{pid}.png"
    folder = REFS_DIR / pid
    if not dst.exists() and folder.is_dir():
        for f in sorted(folder.glob("*.png")):
            shutil.copy(f, dst)
            break
    return dst.exists()


def run_refs(ids):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    for pid in ids:
        if adopt_existing(pid):
            print(f"[定妆] 已有 {pid}", flush=True)
            continue
        for attempt in range(8):
            print(f"[定妆] 生成 {pid}（第 {attempt + 1} 次）", flush=True)
            r = subprocess.run([sys.executable, str(CLIENT), "--timeout", "600", "--output-dir", str(REFS_DIR / pid),
                                "text-to-image", "--prompt", prompt(pid), "--model", "banana_pro", "--aspect-ratio", "1:1"],
                               capture_output=True, text=True)
            if r.returncode == 0 and adopt_existing(pid):
                print(f"[定妆] 完成 {pid}", flush=True)
                break
            msg = (r.stderr or r.stdout)[-200:].replace("\n", " ")
            print(f"[定妆] 失败 {pid}: {msg}", flush=True)
            time.sleep(20 if "429" in msg else 8)


def run_tripo(cfg, ids):
    base.REFS_DIR = REFS_DIR
    base.MODELS_DIR = MODELS_DIR
    for rnd in range(600):
        summary, all_terminal, limited, submits = {}, True, False, 0
        for pid in ids:
            allow = (not limited) and submits < 3
            try:
                res, sub, hit = base._advance(cfg, pid, allow_new_submit=allow)
                if sub:
                    submits += 1
                    time.sleep(1.0)
                limited = limited or hit
            except Exception as e:
                res = f"err({str(e)[:80]})"
            summary[pid] = res
            if res not in ("done", "missing-ref", "rig-failed") and not res.startswith("err("):
                all_terminal = False
        print(f"[{time.strftime('%H:%M:%S')} 轮次 {rnd:03d}] " + " | ".join(f"{k}:{v}" for k, v in summary.items()), flush=True)
        if all_terminal:
            break
        time.sleep(12 if limited else 8)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--refs", action="store_true")
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--status", action="store_true")
    ap.add_argument("--v2", action="store_true")
    ap.add_argument("ids", nargs="*")
    a = ap.parse_args()
    global REFS_DIR, MODELS_DIR
    if a.v2:
        # 同事的 _advance 读 REFS_DIR/<id>.png：把 A 字版定妆图拷成这个名字放进单独的文件夹
        src = OUT / "refs_v2"
        REFS_DIR, MODELS_DIR = OUT / "refs_v2_apose", OUT / "models_v2"
        REFS_DIR.mkdir(parents=True, exist_ok=True)
        for f in src.glob("*_apose.png"):
            d = REFS_DIR / (f.stem[:-len("_apose")] + ".png")
            if not d.exists(): shutil.copy(f, d)
        known = [f.stem for f in REFS_DIR.glob("*.png")]
        ids = [i for i in a.ids if i in known] or sorted(known)
    else:
        ids = [i for i in a.ids if i in ROSTER["pieces"]] or list(ROSTER["pieces"])
    if a.status:
        for pid in ids:
            st = base._load(MODELS_DIR / pid / "state.json")
            print(f"{pid:10s} ref={(REFS_DIR / f'{pid}.png').exists()} rig={(MODELS_DIR / pid / 'rig.glb').exists()} keys={list(st.keys())}")
        return
    if a.refs:
        run_refs(ids)
    if a.run:
        run_tripo(make_cfg(), ids)


if __name__ == "__main__":
    main()
