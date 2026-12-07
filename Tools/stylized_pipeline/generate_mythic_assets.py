"""
纯正欧美奇幻 MR 三大巨物与奇幻指挥台高精 3D 资产生成管线：
  - --refs   : 调用 Lumina GPT Image 2.5 生成 6 张纯白底欧美卡通手办风格定妆原画（先审图合格后再建模）；
  - --run    : 提交至 Tripo v3 (image-to-multiview → P2-20260801 四边面建模 → Smart UV 2K 烘焙)；
  - --status : 查看 6 件资产进度。

用法：
  python3 Tools/stylized_pipeline/generate_mythic_assets.py --refs
  python3 Tools/stylized_pipeline/generate_mythic_assets.py --refs --force ObsidianColossus
  python3 Tools/stylized_pipeline/generate_mythic_assets.py --run
"""
import argparse
import json
import pathlib
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api

PROJ = pathlib.Path(__file__).resolve().parents[2]
OUT_BASE = PROJ / "ArtSource" / "StylizedCartoon" / "mythic"
REFS_DIR = OUT_BASE / "refs"
MODELS_DIR = OUT_BASE / "models"

MYTHIC_STYLE = (
    "Single isolated stylized Western cartoon fantasy tabletop miniature figurine/prop inspired by "
    "World of Warcraft, Clash Royale, and Demeo. "
    "Centered cleanly with full uncropped silhouette on a completely empty pure solid white (#FFFFFF) background. "
    "NO floor slab, NO grass patch, NO cast ground shadow, NO text, NO watermark. "
    "Chunky 3D-printable solid forms with bold smooth bevels, rich stylized hand-painted toy resin shading and crisp highlights."
)

ASSETS = {
    "ObsidianColossus": {
        "faces": 12000,
        "prompt": (
            f"{MYTHIC_STYLE} Three-quarter front full-body view of a fearsome stylized Obsidian Lava Titan Colossus Boss: "
            "hulking broad-shouldered fantasy golem clad in faceted dark charcoal-blue obsidian armor plates with bold burnished gold shoulder pauldrons and horned helm; "
            "bright molten amber-orange lava glow glowing inside chest core crevices and rune seams; "
            "wielding a thick carved runic warhammer resting cleanly beside or across his fist; sturdy solid dark stone legs standing straight together. "
            "Uncropped top to toe inside frame, zero dark background, zero floor disc."
        ),
    },
    "SkyDragon": {
        "faces": 10000,
        "prompt": (
            f"{MYTHIC_STYLE} Three-quarter top-front dynamic flying pose of a heroic stylized Sapphire Sky Dragon miniature: "
            "muscular winged Western fantasy dragon with vibrant royal cobalt-blue scales, warm golden chest belly plates, golden twin horns and crest; "
            "broad sculpted feathered-edge leather wings spread symmetrically wide open to both sides for clear silhouette, roaring open jaw ready for breath attack, curved spiked tail. "
            "Floating cleanly in empty space with zero clouds, zero stand, zero base."
        ),
    },
    "Skyblade": {
        "faces": 6000,
        "prompt": (
            f"{MYTHIC_STYLE} Perfectly vertical centered front view of a sacred Archangel Rune Greatsword weapon prop, "
            "sharp broad silver-steel double-edged blade pointing straight down and ornate pommel pointing straight up: "
            "glowing sky-blue arcane runes etched down the center fuller of the thick beveled blade, "
            "majestic winged gold crossguard with a bright glowing sapphire crystal gem at the heart, cobalt-blue leather grip and lion-crest gold pommel. "
            "No hand holding it, full tip-to-pommel centered vertically inside frame."
        ),
    },
    "StarPortal": {
        "faces": 6000,
        "prompt": (
            f"{MYTHIC_STYLE} Three-quarter elevated angled view of an ancient floating circular fantasy Arcane Summoning Portal Ring: "
            "thick sculpted cool grey carved stone circle ring framed with ornate bronze-gold brackets and eight glowing sky-blue arcane rune stones around the rim. "
            "CRITICAL: The center inside the ring is 100% empty open pure solid white hole (#FFFFFF) with NO swirling vortex plane and NO solid glass blocking the hole. "
            "Solid continuous thick circular stone ring only."
        ),
    },
    "DeckPod_Center": {
        "faces": 6000,
        "prompt": (
            f"{MYTHIC_STYLE} Three-quarter top-down view of a chunky stylized octagonal medieval fantasy tabletop command pedestal base (empty plinth ONLY): "
            "warm dark walnut timber bottom rim frame supporting a clean carved slate-grey stone bevel tier and ornate brushed bronze-gold corner trims with tiny gold rivets. "
            "CRITICAL: Completely flat, smooth, empty top stone deck surface with NO buttons, NO statues, NO crystals on top. Empty pedestal block only."
        ),
    },
    "DeckPod_Wing": {
        "faces": 6000,
        "prompt": (
            f"{MYTHIC_STYLE} Three-quarter top-down view of a wide horizontal rectangular stylized medieval fantasy tabletop console tray plinth (aspect ratio ~2.6 wide by 1.0 deep, empty tray ONLY): "
            "sturdy dark walnut oak wooden outer base cradle, flat clean slate-grey carved stone top deck panel, and chunky burnished gold corner brackets and front bevel trim strip. "
            "CRITICAL: Completely flat, smooth, empty stone top deck with NO buttons, NO pegs, NO figures placed on top. Clean rectangular stone-wood-gold tray base only."
        ),
    },
    "ObsidianColossus_Rig": {
        "kind": "char",
        "faces": 12000,
        "prompt": (
            f"{MYTHIC_STYLE} Full-body strict symmetrical T-POSE front view of a stylized Western fantasy Obsidian Lava Titan Colossus Boss for 3D skeletal rigging: "
            "standing completely straight upright facing straight forward, head looking forward; "
            "BOTH arms stretched straight out horizontally sideways 90 degrees at shoulder height in exact symmetrical T-pose, empty open gauntleted hands with palms facing down, NO hammer, NO weapon, NO shield; "
            "legs straight and slightly apart, flat stone boots side by side; "
            "faceted dark charcoal-slate obsidian armor plates with bold burnished gold shoulder pauldrons and horned helm, deep glowing orange magma seams inside chest armor cracks. "
            "Pure solid white (#FFFFFF) background, zero base, zero shadow, completely uncropped head-to-toe and hand-to-hand."
        ),
    },
    "ColossusHammer": {
        "kind": "prop",
        "faces": 3500,
        "prompt": (
            f"{MYTHIC_STYLE} Vertically centered front view of an oversized heavy fantasy Runic Doom Warhammer prop for a molten titan boss, "
            "long dark obsidian handle wrapped with bronze bands pointing straight DOWN, massive beveled dark stone-and-gold rectangular warhammer head with glowing orange molten runes pointing straight UP. "
            "No hand holding it, full shaft-to-hammerhead centered vertically inside frame on empty pure white (#FFFFFF) background."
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


def run_refs(cfg: api.EnvConfig, img_model: str, only_names=None, force: bool = False):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    targets = only_names or list(ASSETS.keys())
    for name in targets:
        if name not in ASSETS:
            print(f"[警告] 未知资产: {name}")
            continue
        dst = REFS_DIR / f"{name}.png"
        if dst.exists() and not force:
            print(f"[奇幻原画] 已存在跳过: {dst}")
            continue
        print(f"[奇幻原画] 正在生成 {name} ({img_model})...", flush=True)
        api.generate_image(cfg, ASSETS[name]["prompt"], img_model, dst, size="1024x1024")
        print(f"[奇幻原画] 完成 → {dst}", flush=True)


def _load_state(sf: pathlib.Path) -> dict:
    return json.loads(sf.read_text(encoding="utf-8")) if sf.exists() else {}


def _save_state(sf: pathlib.Path, st: dict):
    sf.parent.mkdir(parents=True, exist_ok=True)
    sf.write_text(json.dumps(st, indent=2, ensure_ascii=False), encoding="utf-8")


def _advance_asset(cfg: api.EnvConfig, name: str) -> str:
    spec = ASSETS[name]
    ref_path = REFS_DIR / f"{name}.png"
    if not ref_path.exists():
        return "missing-ref"

    folder = MODELS_DIR / name
    folder.mkdir(parents=True, exist_ok=True)
    sf = folder / "state.json"
    st = _load_state(sf)
    if st.get("done"):
        return "done"

    if "ref_token" not in st:
        st["ref_token"] = api.tripo_upload(cfg, ref_path)
        _save_state(sf, st)
        return "uploaded"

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

    if "model" not in st:
        seed = 20261204 + sum(ord(c) for c in name) + 97 * st.get("retries", 0)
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
                st["uv_result"] = d
                _save_state(sf, st)
            else:
                return "uv-download-retry"

    if spec.get("kind") != "char":
        st["done"] = True
        _save_state(sf, st)
        return "done"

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
        except Exception:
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
            return f"ERROR: rig-{s}"
        if s not in DONE_STATES:
            return f"rig-{s}"
        u = api.extract_model_url(d.get("output"))
        if not (u and api.download_file(u, folder / "rig.glb")):
            return "rig-download-retry"
        st["rig_result"] = d
        _save_state(sf, st)
        return "rig-done"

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
        if u and api.download_file(u, folder / "anim_tripo.glb"):
            st["retarget_result"] = d
            st["done"] = True
            _save_state(sf, st)
            return "done"
        return "retarget-download-retry"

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
            except api.BusyError:
                res = "busy(429)"
                busy = True
            except Exception as e:
                res = f"ERROR: {str(e)[:220]}"
            print(f"{time.strftime('%H:%M:%S')} [{name}] {res}", flush=True)
            if not (res.startswith("done") or res.startswith("missing-ref") or res.startswith("ERROR")):
                pending.append(name)
        if not pending:
            break
        time.sleep(16 if busy else 10)


def print_status():
    print("=== 6 件欧美奇幻 MR 高精资产 ===")
    for name in ASSETS:
        sf = MODELS_DIR / name / "state.json"
        if not sf.exists():
            print(f"  {name}: 未开始 (ref_exists={(REFS_DIR / f'{name}.png').exists()})")
            continue
        st = _load_state(sf)
        keys = [k for k in ("ref_token", "mv_result", "model_result", "uv_result", "done") if k in st]
        print(f"  {name}: {keys} | uv_skipped={st.get('uv_skipped')}")


def main():
    parser = argparse.ArgumentParser()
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
    if args.refs:
        run_refs(cfg, args.img_model, args.names or None, force=args.force)
    if args.run:
        run_tripo_pipeline(cfg, args.names or None)


if __name__ == "__main__":
    main()
