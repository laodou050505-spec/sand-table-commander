"""
欧美卡通《皇室战争 × 魔兽》微缩手办标杆切片自动化生产入口（5 件核心资产）：
  1. kd_guard      蓝方主力：圣光金狮御林队长（3.8~4.5 头身欧美卡通手办 + P2 + 智能UV + Mixamo绑骨 + 重定向动画）
  2. cl_guardian   红方主力：赤牙氏族护卫领主（3.8~4.5 头身欧美卡通手办 + P2 + 智能UV + Mixamo绑骨 + 重定向动画）
  3. arming_sword  蓝方独立武器：圣光金狮宽刃阔剑（P2 + 智能UV）
  4. clan_axe      红方独立武器：赤牙炽焰战斧（P2 + 智能UV）
  5. Watchtower_Ruin 欧美卡通石砌蓝顶高地哨塔城堡（P2 + 智能UV）

用法：
  python3 Tools/stylized_pipeline/generate_slice.py --compare
  python3 Tools/stylized_pipeline/generate_slice.py --refs --img-model <flare|sunburst>
  python3 Tools/stylized_pipeline/generate_slice.py --run
  python3 Tools/stylized_pipeline/generate_slice.py --status
"""
import argparse
import json
import pathlib
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api

PROJ = pathlib.Path(__file__).resolve().parents[2]
SLICE_DIR = PROJ / "ArtSource" / "StylizedCartoon"
COMPARE_DIR = SLICE_DIR / "compare"
REFS_DIR = SLICE_DIR / "refs"
MODELS_DIR = SLICE_DIR / "models"

CHAR_STYLE = (
    "Stylized Western cartoon tabletop miniature figurine aesthetic inspired by Clash Royale and World of Warcraft. "
    "Chunky heroic 4-head-tall chibi proportions (1:4.2 ratio), bold beveled armor plates, oversized boots and gauntlets, "
    "expressive stylized silhouette, vibrant clean hand-painted toy resin finish with crisp bright edge highlights and soft color gradients, "
    "3D-printable solid thick geometry without thin wires or dangling cloth. "
)

CHAR_TPOSE = (
    "Full-body front ortholinear view on a completely empty pure solid white (#FFFFFF) background. "
    "No ground, no pedestal, no circular base, no cast shadow, no text, no watermark. "
    "Strict symmetrical T-POSE for 3D rigging: standing straight upright facing straight forward, "
    "both arms stretched out horizontally 90 degrees straight sideways at shoulder height, empty open hands with palms down, "
    "NO weapon, NO shield, NO cape, legs straight and slightly apart."
)

PROP_STYLE = (
    "Single isolated stylized Western cartoon fantasy tabletop weapon prop inspired by Clash Royale and World of Warcraft, "
    "chunky oversized thick 3D-printable silhouette, bold gold/bronze beveled edges, clean hand-painted stylized resin finish, "
    "centered vertically on a pure empty solid white (#FFFFFF) background, hilt pointing down and blade/head pointing straight up, "
    "no hand holding it, no shadow, no text, no watermark."
)

ASSETS = {
    "kd_guard": {
        "kind": "char",
        "faces": 8000,
        "prompt": (
            f"{CHAR_STYLE} Subject: Royal Golden Lion Kingdom Knight Captain (Blue Faction). "
            "Wearing bright cobalt-blue painted rounded armor breastplate with warm bright gold lion-crest bevel trim, "
            "chunky rounded steel helmet with cheerful stylized knight visor and subtle golden brow band, "
            "ivory-cream tunic hem, sturdy cobalt-blue greaves and chunky armored boots. "
            f"{CHAR_TPOSE}"
        ),
    },
    "cl_guardian": {
        "kind": "char",
        "faces": 8000,
        "prompt": (
            f"{CHAR_STYLE} Subject: Crimson Fang Clan Orc Guardian Warlord (Red Faction). "
            "Chunky vibrant olive-green orc muscle build with expressive stylized tusks and big eyebrows, "
            "wearing fiery crimson-red horned iron shoulder pauldrons with warm bronze studs, "
            "stout iron breastplate, studded leather belt, heavy fur-trimmed war boots. "
            f"{CHAR_TPOSE}"
        ),
    },
    "arming_sword": {
        "kind": "prop",
        "faces": 1800,
        "prompt": (
            f"{PROP_STYLE} Weapon: Royal Golden Lion Broad Arming Sword. "
            "Wide chunky stylized silvery-steel blade with crisp bright bevels, thick glowing arcane sky-blue crystal core gem embedded in an ornate warm gold crossguard, "
            "wrapped cobalt-blue leather grip and chunky golden pommel."
        ),
    },
    "clan_axe": {
        "kind": "prop",
        "faces": 1800,
        "prompt": (
            f"{PROP_STYLE} Weapon: Crimson Fang Heavy Orc Battle Axe. "
            "Thick chunky dark bronze axe shaft wrapped in crimson leather straps, "
            "oversized crescent-shaped hammered iron blade with warm fiery orange painted rune edge and sturdy iron spikes."
        ),
    },
    "Watchtower_Ruin": {
        "kind": "building",
        "faces": 16000,
        "prompt": (
            "Single isolated stylized Western cartoon fantasy stone castle watchtower miniature building inspired by Clash Royale and Demeo tabletop dioramas. "
            "Three-quarter front view centered on an empty pure white (#FFFFFF) background, no grass floor slab, no text, no watermark. "
            "Chunky rounded light-grey carved stone masonry bricks, bright royal cobalt-blue shingled pointed turret roof topped with a cute golden lion pennant flag, "
            "warm timber arched double door, stout golden wall sconces, clean hand-painted stylized diorama resin texture."
        ),
    },
}

RETARGET_ANIMS = [
    "preset:biped:idle",
    "preset:biped:walk",
    "preset:biped:run",
    "preset:biped:slash",
    "preset:biped:victory_celebration",
]

DONE_STATES = ("success",)
BAD_STATES = ("failed", "cancelled", "banned", "expired", "unknown")


def run_compare(cfg: api.EnvConfig):
    COMPARE_DIR.mkdir(parents=True, exist_ok=True)
    prompt = ASSETS["kd_guard"]["prompt"]
    for tag, model in [("flare", "gpt-image-2.5-flare"), ("sunburst", "gpt-image-2.5-sunburst")]:
        dst = COMPARE_DIR / f"kd_guard_{tag}.png"
        if dst.exists():
            print(f"[对比] 已存在跳过: {dst}")
            continue
        print(f"[对比] 正在调用 {model} 生成 kd_guard...", flush=True)
        api.generate_image(cfg, prompt, model, dst)
        print(f"[对比] 完成 → {dst}", flush=True)


def run_refs(cfg: api.EnvConfig, img_model: str, only_names=None, force: bool = False):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    targets = only_names or list(ASSETS.keys())
    for name in targets:
        if name not in ASSETS:
            print(f"[警告] 未知资产名: {name}")
            continue
        dst = REFS_DIR / f"{name}.png"
        if dst.exists() and not force:
            print(f"[原画] 已存在跳过: {dst}")
            continue
        print(f"[原画] 正在调用 {img_model} 生成 {name}...", flush=True)
        api.generate_image(cfg, ASSETS[name]["prompt"], img_model, dst)
        print(f"[原画] 完成 → {dst}", flush=True)


def _load_state(sf: pathlib.Path) -> dict:
    return json.loads(sf.read_text(encoding="utf-8")) if sf.exists() else {}


def _save_state(sf: pathlib.Path, st: dict):
    sf.parent.mkdir(parents=True, exist_ok=True)
    sf.write_text(json.dumps(st, indent=2, ensure_ascii=False), encoding="utf-8")


def _advance_asset(cfg: api.EnvConfig, name: str) -> str:
    spec = ASSETS[name]
    kind = spec["kind"]
    ref_path = REFS_DIR / f"{name}.png"
    if not ref_path.exists():
        return "missing-ref"

    folder = MODELS_DIR / name
    folder.mkdir(parents=True, exist_ok=True)
    sf = folder / "state.json"
    st = _load_state(sf)

    if st.get("done"):
        return "done"

    # 1. 上传定妆图
    if "ref_token" not in st:
        st["ref_token"] = api.tripo_upload(cfg, ref_path)
        _save_state(sf, st)
        return "uploaded"

    # 2. 四视图生成
    if "mv" not in st:
        st["mv"] = api.tripo_v3_post(cfg, "/generation/image-to-multiview", {"input": st["ref_token"]})
        _save_state(sf, st)
        return "mv-submitted"
    if "mv_result" not in st:
        d = api.tripo_poll(cfg, st["mv"])
        s = d.get("status")
        if s in BAD_STATES:
            st.pop("mv", None)
            _save_state(sf, st)
            return f"mv-{s}(retry)"
        if s not in DONE_STATES:
            return f"mv-{s}"
        st["mv_result"] = d
        _save_state(sf, st)
        out = api.extract_nested_dict(
            d.get("output") or {},
            ("front_view_url", "left_view_url", "back_view_url", "right_view_url"),
        )
        for k in ("front", "left", "back", "right"):
            u = out.get(f"{k}_view_url")
            if isinstance(u, str) and u.startswith("http"):
                api.download_file(u, folder / f"view_{k}.png")
        return "mv-done"

    # 3. P2 四边面建模（P2-20260801 + quad=True + texture=True）
    if "model" not in st:
        seed = 20261202 + sum(ord(c) for c in name) + 97 * st.get("retries", 0)
        body = {
            "inputs": [{"task_id": st["mv"]}],
            "model": "P2-20260801",
            "face_limit": spec["faces"],
            "quad": True,
            "texture": True,
            "pbr": False,
            "model_seed": seed,
        }
        st["model"] = api.tripo_v3_post(cfg, "/generation/multiview-to-model", body)
        _save_state(sf, st)
        return "p2-submitted"
    if "model_result" not in st:
        d = api.tripo_poll(cfg, st["model"])
        s = d.get("status")
        if s in BAD_STATES:
            st["retries"] = st.get("retries", 0) + 1
            st.pop("model", None)
            _save_state(sf, st)
            return f"p2-{s}(retry)"
        if s not in DONE_STATES:
            return f"p2-{s}"
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "model.glb")):
            return "p2-download-retry"
        st["model_result"] = d
        _save_state(sf, st)
        return "p2-done"

    # 4. 智能 UV（POST /v3/mesh/uv）
    if "uv" not in st and not st.get("uv_skipped"):
        try:
            st["uv"] = api.tripo_v3_post(cfg, "/mesh/uv", {"input": st["model"], "bake": True})
            _save_state(sf, st)
            return "uv-submitted"
        except Exception as e:
            if "Busy" in type(e).__name__ or "429" in str(e):
                raise api.BusyError(str(e))
            st["uv_skipped"] = str(e)[:240]
            _save_state(sf, st)
    if "uv" in st and "uv_result" not in st and not st.get("uv_skipped"):
        d = api.tripo_poll(cfg, st["uv"])
        s = d.get("status")
        if s in BAD_STATES:
            st["uv_skipped"] = f"status:{s}"
            _save_state(sf, st)
        elif s not in DONE_STATES:
            return f"uv-{s}"
        else:
            out = d.get("output") or {}
            u = api.extract_model_url(out)
            if u and api.download_file(u, folder / "smart_uv.glb"):
                uv_meta = api.extract_nested_dict(out, ("uv_render_url",))
                uv_img = uv_meta.get("uv_render_url")
                if isinstance(uv_img, str) and uv_img.startswith("http"):
                    api.download_file(uv_img, folder / "uv_layout.png")
                st["uv_result"] = d
                _save_state(sf, st)
                return "uv-done"
            else:
                return "uv-download-retry"

    # 武器与建筑到此直接完成
    if kind != "char":
        st["done"] = True
        _save_state(sf, st)
        return "done"

    # 5. 角色自动绑骨（Mixamo Biped；优先试 uv_tid，不支持则自动降级传 model_tid）
    if "rig" not in st:
        rig_source = st["uv"] if (st.get("uv_result") and not st.get("rig_fallback_model")) else st["model"]
        try:
            st["rig"] = api.tripo_v2_post(
                cfg,
                {
                    "type": "animate_rig",
                    "original_model_task_id": rig_source,
                    "out_format": "glb",
                    "rig_type": "biped",
                    "spec": "mixamo",
                    "model_version": "v1.0-20240301",
                },
            )
            st["rig_source_used"] = rig_source
            _save_state(sf, st)
            return "rig-submitted"
        except Exception as e:
            if not st.get("rig_fallback_model") and rig_source != st["model"]:
                st["rig_fallback_model"] = True
                _save_state(sf, st)
                return "rig-retry-on-p2-model"
            raise
    if "rig_result" not in st:
        d = api.tripo_poll(cfg, st["rig"])
        s = d.get("status")
        if s in BAD_STATES:
            if not st.get("rig_fallback_model") and st.get("rig_source_used") != st["model"]:
                st["rig_fallback_model"] = True
                st.pop("rig", None)
                _save_state(sf, st)
                return "rig-fallback-p2"
            st["rig_error"] = d
            _save_state(sf, st)
            return f"rig-{s}"
        if s not in DONE_STATES:
            return f"rig-{s}"
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "rig.glb")):
            return "rig-download-retry"
        st["rig_result"] = d
        _save_state(sf, st)
        return "rig-done"

    # 6. 动作重定向（Tripo animate_retarget 移动 + 攻击 + 胜利预设动画）
    if "retarget" not in st:
        st["retarget"] = api.tripo_v2_post(
            cfg,
            {
                "type": "animate_retarget",
                "original_model_task_id": st["rig"],
                "out_format": "glb",
                "bake_animation": True,
                "export_with_geometry": False,
                "animate_in_place": True,
                "animations": RETARGET_ANIMS,
            },
        )
        _save_state(sf, st)
        return "retarget-submitted"
    if "retarget_result" not in st:
        d = api.tripo_poll(cfg, st["retarget"])
        s = d.get("status")
        if s in BAD_STATES:
            st["retarget_error"] = d
            st["done"] = True
            _save_state(sf, st)
            return f"done(retarget-{s})"
        if s not in DONE_STATES:
            return f"retarget-{s}"
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "anim_tripo.glb")):
            return "retarget-download-retry"
        st["retarget_result"] = d
        st["done"] = True
        _save_state(sf, st)
        return "done"

    st["done"] = True
    _save_state(sf, st)
    return "done"


def run_tripo_pipeline(cfg: api.EnvConfig, target_names=None):
    names = target_names or list(ASSETS.keys())
    while True:
        busy = False
        pending = []
        for name in names:
            try:
                res = _advance_asset(cfg, name)
            except api.BusyError as be:
                res = f"busy(429)"
                busy = True
            except Exception as e:
                res = f"ERROR: {str(e)[:220]}"
            print(f"{time.strftime('%H:%M:%S')} [{name}] {res}", flush=True)
            if not (res.startswith("done") or res.startswith("missing-ref") or res.startswith("ERROR") or res.startswith("rig-failed")):
                pending.append(name)
        if not pending:
            break
        time.sleep(16 if busy else 10)


def print_status():
    for name in ASSETS:
        sf = MODELS_DIR / name / "state.json"
        if not sf.exists():
            print(f"  {name}: 未开始 (ref_exists={(REFS_DIR / f'{name}.png').exists()})")
            continue
        st = _load_state(sf)
        keys = [k for k in ("ref_token", "mv_result", "model_result", "uv_result", "rig_result", "retarget_result", "done") if k in st]
        print(f"  {name}: {keys} | uv_skipped={st.get('uv_skipped')}")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--compare", action="store_true")
    parser.add_argument("--refs", action="store_true")
    parser.add_argument("--run", action="store_true")
    parser.add_argument("--status", action="store_true")
    parser.add_argument("--force", action="store_true")
    parser.add_argument("--img-model", default="gpt-image-2.5-sunburst")
    parser.add_argument("names", nargs="*")
    args = parser.parse_args()

    if args.status:
        print_status()
        return

    cfg = api.EnvConfig()
    if args.compare:
        run_compare(cfg)
    if args.refs:
        run_refs(cfg, args.img_model, args.names or None, force=args.force)
    if args.run:
        run_tripo_pipeline(cfg, args.names or None)


if __name__ == "__main__":
    main()
