"""
秋日暖金石板奇幻战场（参考 Pinterest Lucas Dee / Clash Royale）美术资产生产管线：
  - --textures : 调用 GPT Image 2.5 生成 5 张低噪点欧美卡通手绘俯视地表原图，并通过 Tools/make_tileable.py 无缝平铺入库；
  - --refs     : 调用 GPT Image 2.5 生成 7 件纯白底无地基奇幻场景核心资产定妆原画（待审图合格后再建模）；
  - --run      : 将审图合格的 7 件原画批量提交 Tripo v3 四视图 → P2 四边面建模 → Smart UV 2K 烘焙；
  - --status   : 查看 7 件场景资产的建模进度。
"""
import argparse
import json
import pathlib
import subprocess
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api

PROJ = pathlib.Path(__file__).resolve().parents[2]
OUT_BASE = PROJ / "ArtSource" / "StylizedCartoon" / "autumn_scene"
TEX_RAW_DIR = OUT_BASE / "textures_raw"
REFS_DIR = OUT_BASE / "refs"
MODELS_DIR = OUT_BASE / "models"
TEX_UNITY_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Textures" / "Stylized"

TEX_COMMON = (
    "Top-down 100% flat orthographic 90-degree bird's-eye view seamless game ground texture, "
    "zero perspective distortion, no horizon, no cast directional shadows, soft diffused even studio light, "
    "clean low-noise hand-painted Western cartoon fantasy style (World of Warcraft x Clash Royale x Lucas Dee), "
    "rich velvety simplified color shapes without messy high-frequency grain or photorealistic clutter, "
    "no text, no watermark."
)

TEXTURES = {
    "stylized_autumn_grass": (
        f"{TEX_COMMON} Warm vibrant sunlit autumn meadow grass surface, soft olive-emerald and warm chartreuse grass strokes, "
        "clean smooth painterly brush patches with only tiny subtle warm-gold clover and micro-leaf accents, "
        "bright and airy background that lets colorful miniature warriors stand out clearly."
    ),
    "stylized_autumn_dry": (
        f"{TEX_COMMON} Sun-kissed golden amber autumn hillside grass surface, warm ochre-gold and soft olive-tan painterly patches, "
        "a few scattered crisp fallen orange-gold maple leaves, clean low-noise storybook finish."
    ),
    "stylized_flagstone_road": (
        f"{TEX_COMMON} Stylized warm cream-beige and soft sandy-tan large square stone flagstones and cobblestones neatly fitted in a gentle grid pattern, "
        "rounded beveled edges on every stone tile, warm dusty taupe grout seams, tiny scattered golden-orange autumn leaves in crevices, "
        "super clean calm readable stone floor ideal for tabletop miniature battles."
    ),
    "stylized_cliff_rock": (
        f"{TEX_COMMON} Stylized chunky hand-painted cliff and rock surface, clean faceted warm-grey and soft lavender-slate stone planes, "
        "subtle sunlit golden top-bevel strokes and clean shadows, zero noisy cracks or dark mud spots."
    ),
    "stylized_river_bed": (
        f"{TEX_COMMON} Stylized shallow river bed texture with warm sandy gravel and smooth rounded aqua-grey and warm-beige river pebbles, "
        "clean translucent shallow water feel, gentle painted brushwork."
    ),
}

PROP_STYLE = (
    "Single isolated stylized Western cartoon fantasy tabletop miniature diorama asset inspired by World of Warcraft, Clash Royale and Lucas Dee concept art. "
    "Centered cleanly on a completely empty pure solid white (#FFFFFF) background. "
    "NO ground plane, NO grass floor slab, NO round pedestal base, NO cast shadows, NO text, NO watermark. "
    "Chunky 3D-printable silhouette with bold smooth bevels, warm hand-painted color gradients and crisp bright edge highlights."
)

ASSETS = {
    "KnightStatue_Brazier": {
        "faces": 12000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a heroic stylized ancient stone Knight Paladin Statue landmark: "
            "a proud carved warm ivory-limestone armored knight holding a vertical spear upright at his side with sculpted gold-trimmed cloak, "
            "standing firmly atop a chunky carved square stone pedestal plinth; "
            "mounted on the front edge of the stone plinth is a stout round bronze-and-gold brazier bowl filled with glowing warm orange embers (no tall flame spikes or smoke). "
            "Clean solid white background."
        ),
    },
    "Bridge_Stone": {
        "faces": 12000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front-side view of a charming stylized medieval double-arch stone bridge spanning horizontally left-to-right: "
            "wide flat road deck paved with clean cream-beige square flagstones, chunky rounded warm-grey carved stone arch piers and low sturdy parapet walls "
            "with gold lion emblem plaques and tiny clusters of warm autumn orange ivy leaves clinging to the stone sides. "
            "No water under the bridge, no riverbank terrain attached, pure white background."
        ),
    },
    "Tree_Oak_A": {
        "faces": 8000,
        "prompt": (
            f"{PROP_STYLE} Front view of a lush stylized autumn oak tree miniature: "
            "thick stout stylized warm-brown curved trunk splitting into sturdy roots at the bottom, "
            "topped with big fluffy layered cloud-like foliage clusters painted in vibrant golden amber, warm pumpkin orange, and rich crimson-red autumn leaves. "
            "Chunky sculpted shapes, no thin loose twigs, pure white background."
        ),
    },
    "Tree_Pine_A": {
        "faces": 8000,
        "prompt": (
            f"{PROP_STYLE} Front view of a charming stylized fantasy autumn pine evergreen tree miniature: "
            "stout carved warm wooden trunk supporting thick rounded tiered conical bough clusters in rich jade-pine green blended with warm golden-amber upper tips. "
            "Chunky Clash Royale stylized toy silhouette, pure white background."
        ),
    },
    "Cottage_B": {
        "faces": 12000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a cozy stylized storybook medieval village cottage: "
            "chunky rounded warm cream stone walls and timber framing, a steeply pitched rounded terracotta-orange shingled roof with warm gold trim, "
            "glowing warm amber arched doorway and windows, and a cute stout crooked stone chimney. "
            "Cut cleanly flat at the stone foundation bottom, no grass patch, pure white background."
        ),
    },
    "Chapel": {
        "faces": 14000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a noble stylized Royal Lion Kingdom stone chapel bell tower building: "
            "clean cream-white carved stone buttress walls matching a royal cobalt-blue shingled steep gabled roof and tall turret spire with a golden sunburst finial, "
            "warm glowing golden stained-glass arched windows and sturdy oak double doors. "
            "Cut cleanly at the stone foundation, no grass floor, pure white background."
        ),
    },
    "Rock_A": {
        "faces": 6000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter view of a stylized hand-painted fantasy boulder rock cluster: "
            "chunky faceted interlocking slate-grey and warm limestone monoliths with smooth beveled edges and a couple of crisp golden-orange autumn leaves resting in crevices. "
            "Pure white background, no flat grass base."
        ),
    },
    "Kingdom_Gatehouse": {
        "faces": 15000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a heroic stylized fantasy Royal Lion Kingdom stone castle gatehouse citadel: "
            "two stout chunky cream-ivory stone cylindrical towers flanking an open arched gateway with studded oak doors and golden portcullis teeth, "
            "crowned with royal cobalt-blue conical shingle roofs, golden finial spires, golden lion crest banners over the arch, and two small flanking stone pedestals with warm glowing orange ember braziers. "
            "Flat clean bottom along the stone foundation, pure solid #FFFFFF white background."
        ),
    },
    "Clan_Stronghold": {
        "faces": 15000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a fierce stylized cartoon orc barbarian Clan Stronghold fortress gate: "
            "massive red-brown timber log bastions reinforced with dark wrought-iron spiky bands and chunky stone pillars, "
            "heavy horned ivory beast-skull emblem mounted above the arched log gateway, tattered crimson war banners, "
            "and two flanking bronze fire-bowls filled with glowing orange embers. "
            "Flat clean bottom along the fortification base, pure solid #FFFFFF white background."
        ),
    },
    "Ruined_Arch": {
        "faces": 10000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a charming stylized ancient weathered ivory-stone ruined gothic archway: "
            "two thick carved limestone pillars with broken upper stone blocks and a half-collapsed stone arch curve, "
            "draped with lush emerald green cartoon vine leaves and patches of golden autumn moss. "
            "Flat clean bottom under both stone pillar bases, zero grass ground slab, pure solid #FFFFFF white background."
        ),
    },
    "Windmill": {
        "faces": 12000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter front view of a cozy stylized storybook fantasy timber-and-stone Windmill: "
            "stout tapered warm cream limestone tower with chunky brown wooden beams, arched glowing amber windows, a pointed bright terracotta-orange shingle cap roof, "
            "and a bold chunky four-blade wooden wind wheel covered in warm cream stitched canvas sails mounted prominently on the front. "
            "Flat clean bottom at the stone foundation, zero ground slab, pure solid #FFFFFF white background."
        ),
    },
    "Cliff_Cluster": {
        "faces": 8000,
        "prompt": (
            f"{PROP_STYLE} Three-quarter view of a towering stylized Western cartoon layered cliff monolith rock formation: "
            "bold blocky beveled warm slate-grey and sandstone-grey stone slabs stacked cleanly in dramatic stepped cliff tiers, "
            "crowned on the flat upper ledges with thick sculpted cushion caps of vibrant lush emerald-olive moss grass overhanging the rock lip. "
            "Roughly cubic proportions, flat bottom base, zero loose ground skirt, pure solid #FFFFFF white background."
        ),
    },
}

DONE_STATES = ("success",)
BAD_STATES = ("failed", "cancelled", "banned", "expired", "unknown")


def run_textures(cfg: api.EnvConfig, img_model: str, force: bool = False):
    TEX_RAW_DIR.mkdir(parents=True, exist_ok=True)
    TEX_UNITY_DIR.mkdir(parents=True, exist_ok=True)
    tile_tool = PROJ / "Tools" / "make_tileable.py"
    for name, prompt in TEX_NAMES_ITER():
        raw = TEX_RAW_DIR / f"{name}_raw.png"
        dst = TEX_UNITY_DIR / f"{name}.png"
        if not raw.exists() or force:
            print(f"[地表原图] 正在生成 {name} ({img_model})...", flush=True)
            api.generate_image(cfg, prompt, img_model, raw, size="1024x1024")
        else:
            print(f"[地表原图] 已存在跳过生成: {raw.name}", flush=True)
        if not dst.exists() or force:
            subprocess.run(
                [sys.executable, str(tile_tool), str(raw), str(dst), "1024", "--flatten", "0.75"],
                check=True,
            )
            print(f"[无缝处理] 完成 → {dst}", flush=True)


def TEX_NAMES_ITER():
    return list(TEXTURES.items())


def run_refs(cfg: api.EnvConfig, img_model: str, only_names=None, force: bool = False):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    targets = only_names or list(ASSETS.keys())
    for name in targets:
        if name not in ASSETS:
            print(f"[警告] 未知资产: {name}")
            continue
        dst = REFS_DIR / f"{name}.png"
        if dst.exists() and not force:
            print(f"[场景原画] 已存在跳过: {dst}")
            continue
        print(f"[场景原画] 正在生成 {name} ({img_model})...", flush=True)
        api.generate_image(cfg, ASSETS[name]["prompt"], img_model, dst, size="1024x1024")
        print(f"[场景原画] 完成 → {dst}", flush=True)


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
        seed = 20261203 + sum(ord(c) for c in name) + 97 * st.get("retries", 0)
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
    print("=== 地表贴图 ===")
    for name in TEXTURES:
        p = TEX_UNITY_DIR / f"{name}.png"
        print(f"  {name}: exists={p.exists()}")
    print("=== 7 件场景核心资产 ===")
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
    parser.add_argument("--textures", action="store_true")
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
    if args.textures:
        run_textures(cfg, args.img_model, force=args.force)
    if args.refs:
        run_refs(cfg, args.img_model, args.names or None, force=args.force)
    if args.run:
        run_tripo_pipeline(cfg, args.names or None)


if __name__ == "__main__":
    main()
