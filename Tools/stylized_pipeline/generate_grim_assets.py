"""
战锤式写实微缩涂装（Grim Diorama，12-08）Phase 2 资产生产管线：
  - --textures : GPT Image 生成 2 张写实手涂微缩地形石材（城墙方石 / 粗凿压顶石）→ Tools/make_tileable.py 无缝化入 Textures/Grim/
  - --refs     : GPT Image 生成纯白底主模型定妆原画（王国哥特主堡 / 蛮族黑木要塞 / 荆棘灌丛 / 暗松 / 虬枝老橡）
  - --run      : 审图合格的原画 → Tripo v3 四视图 → P2 四边面建模 → Smart UV 烘焙（断点续跑，state.json）
  - --status   : 查看进度
之后：Blender -b -P Tools/stylized_pipeline/blender_assemble.py -- grim [名称...]  → P2/<名称>/lod0..3.fbx + albedo.png
     Unity：WarTable/海外风格工具/一键切换战锤微缩写实涂装 → 重建同 GUID 预制体

Tripo 状态机直接复用 generate_autumn_scene.py（同一套 upload → multiview → P2 → UV），只换资产表与目录。
"""
import argparse
import pathlib
import subprocess
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api
import generate_autumn_scene as base

PROJ = pathlib.Path(__file__).resolve().parents[2]
OUT_BASE = PROJ / "ArtSource" / "Grim"
TEX_RAW_DIR = OUT_BASE / "textures_raw"
REFS_DIR = OUT_BASE / "refs"
MODELS_DIR = OUT_BASE / "models"
TEX_UNITY_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Textures" / "Grim"

TEX_COMMON = (
    "Perfectly flat front-on orthographic texture scan, zero perspective, no horizon, no directional cast shadows, "
    "keep painted light-and-shadow depth inside every block, crack and joint (deeply shaded recesses, lit top bevels; 12-09 领导：光影要保留), "
    "but no single long directional cast shadow so it still tiles seamlessly; seamless tileable game texture. "
    "Realistic professionally hand-painted 28mm tabletop wargaming terrain finish: muted desaturated cold palette, "
    "dark wash pooled in every joint and crack, subtle pale drybrushed edges. No text, no watermark."
)

TEXTURES = {
    "grim_castle_wall": (
        f"{TEX_COMMON} Weathered medieval fortress wall of rough-dressed cold grey granite ashlar blocks laid in about eight irregular horizontal courses, "
        "deep dark mortar joints, chipped and rounded worn block corners, faint vertical soot and rain streaks, "
        "sparse tiny dark olive moss tufts in a few joints, a couple of fine hairline cracks. Low saturation grey-taupe stone."
    ),
    "grim_dressed_stone": (
        f"{TEX_COMMON} Large heavy worn dark slate-grey and basalt dressed stone slabs and lintel blocks, irregular rectangular cuts with bevelled broken edges, "
        "deep dark joints, pitted chisel-marked surfaces, subtle cracks and weathering stains, a few lichen speckles. "
        "Darker and chunkier than ordinary wall brick, cold charcoal-grey palette."
    ),
}

GRIM_STYLE = (
    "Single isolated realistic dark-fantasy medieval 28mm tabletop wargaming miniature terrain piece, "
    "looks like a professionally hand-painted display model photographed in a studio: muted desaturated earthy palette, "
    "dark wash shading pooled in every crevice and joint, subtle pale drybrushed edge highlights, chipped weathered stone, "
    "soot stains, faint dark moss, tarnished metal. Realistic architectural proportions, NOT cartoon, NOT chibi, NOT toy-like, no oversized bevels. "
    "KEEP strong sculpted light and shadow on the model itself: a clear directional key light from the upper left, deep painted shadows and ambient occlusion in every recess, crisp lit top edges and bevels, so the form reads with real depth (do NOT flatten or de-light it); only the background stays clean. "
    "Centered on a completely empty pure solid white (#FFFFFF) background. "
    "NO ground plane, NO grass slab, NO round base, NO pedestal, NO cast shadow on the background, NO text, NO watermark."
)

WEAPON_STYLE = (
    "Single isolated realistic dark-fantasy late-medieval 28mm tabletop wargaming miniature weapon, professionally hand-painted: "
    "tarnished battle-worn steel with dark wash in the grooves and subtle pale drybrushed edge nicks, scuffed dark leather, muted desaturated palette, "
    "realistic proportions, NOT cartoon, NOT chunky toy, no glowing gems, no runes. "
    "Shown perfectly vertical and centered, hilt / haft end pointing straight down and blade / head pointing straight up, flat side facing the camera, "
    "KEEP strong sculpted light and shadow on the model itself: a clear directional key light from the upper left, deep painted shadows and ambient occlusion in every recess, crisp lit top edges and bevels, so the form reads with real depth (do NOT flatten or de-light it); only the background stays clean. "
    "on a completely empty pure solid white (#FFFFFF) background, no hand holding it, no cast shadow on the background, no text, no watermark."
)

ASSETS = {
    # ---- 兵器（Blender grimprop 模式：沿用 process_prop 的刃朝 +Y / 握把归零规范）
    "arming_sword": {
        "faces": 1800,
        "prompt": (
            f"{WEAPON_STYLE} Weapon: a plain functional late-medieval arming sword with a straight double-edged tarnished steel blade with a central fuller, "
            "a simple straight blackened-iron crossguard, a dark leather-wrapped grip and a round iron wheel pommel."
        ),
    },
    "clan_axe": {
        "faces": 1800,
        "prompt": (
            f"{WEAPON_STYLE} Weapon: a brutal crude orc war cleaver-axe with a massive chipped rusted iron crescent blade crudely riveted onto a thick knotted "
            "dark wooden haft wrapped in leather strips, a short blunt iron spike on top, a tattered dark oxblood-red rag tied below the head."
        ),
    },
    # ---- 建筑 / 植被
    "Kingdom_Gatehouse": {
        "faces": 16000,
        "prompt": (
            f"{GRIM_STYLE} Three-quarter front view of a stern gothic human-empire fortress keep gatehouse: "
            "two tall square buttressed towers of dark weathered cold grey granite ashlar blocks topped with steep pointed dark slate-tiled spires "
            "and small verdigris-green copper finials, a tall pointed gothic arch gateway with a lowered black iron portcullis "
            "and heavy blackened oak doors bound with iron straps, machicolated crenellated battlements, narrow arrow slits, "
            "a tarnished bronze heraldic griffin crest above the arch, two faded deep navy-blue tattered heraldic banners hanging from the battlements, "
            "soot-blackened stone around the gate, crumbling chipped corners and patches of dark moss. "
            "Flat clean bottom along the stone foundation."
        ),
    },
    "Clan_Stronghold": {
        "faces": 16000,
        "prompt": (
            f"{GRIM_STYLE} Three-quarter front view of a brutal barbarian warlord stronghold gate fortress: "
            "two crude massive towers of blackened weathered timber logs lashed with rusted iron bands and jagged iron spikes, "
            "standing on rough-hewn dark basalt stone footings, a heavy spiked log gate beneath a large bleached horned beast skull, "
            "crude rusted iron plates riveted over the walls, tattered dark oxblood-red hide banners on spear poles, "
            "two smouldering iron fire-baskets with dull orange embers, soot and ash streaks, muddy weathered wood grain. "
            "Flat clean bottom along the stone footings."
        ),
    },
    "Bush_A": {
        "faces": 6000,
        "prompt": (
            # 12-08 第一版是拱起的细荆条，P2 把内部补成一块平板暗墙 → 改成实心低矮灌丛土丘，外轮廓全是叶团，没有镂空和细枝
            f"{GRIM_STYLE} Three-quarter view of a dense compact low wild gorse and bramble shrub mound: a solid rounded-irregular dome "
            "completely covered in tightly packed clusters of small dark olive-green and dull sage-green leaves with a few withered brown leaf patches "
            "and tiny dull crimson berries, short thorny twigs barely poking out at the edges, wider than tall, no gaps, no holes, no arching stems, "
            "no visible trunk, realistic foliage texture, NOT round cartoon puffballs. Flat clean bottom."
        ),
    },
    "Tree_Pine_A": {
        "faces": 8000,
        "prompt": (
            f"{GRIM_STYLE} Front view of a tall gnarled dark fir tree: weathered dark grey-brown bark trunk with a few exposed roots at the bottom, "
            "dense layered drooping boughs of deep muted blue-green and dark olive needles, slightly ragged irregular realistic silhouette. "
            "Flat clean bottom at the roots."
        ),
    },
    "Windmill": {
        "faces": 14000,
        "prompt": (
            # 12-10 用户：“风车确实模型有问题，去重新生成” —— 旧卡通版顶盖有个大洞、四叶风轮从洞里穿出来还跟屋顶相交。
            #          新版把顶盖做成实心锥顶，风轮整组装在锥顶正前方的铁轴上，叶片整根贴轴，不许有洞、缺板或穿插。
            f"{GRIM_STYLE} Three-quarter front view of a weathered dark-fantasy medieval timber-and-stone windmill: "
            "a stout tapered round tower of soot-stained cold grey and dull ochre rough-dressed masonry, "
            "eroded chipped block corners, dark moss and grime in the mortar joints, a heavy dark oak gallery band with exposed blackened timber beams, "
            "a few narrow arched slit windows with a faint dull amber glow, "
            "a COMPLETELY SOLID pointed conical cap roof laid in dark weathered slate shingles with a small iron finial on top and NO opening, NO hole, NO skylight anywhere, "
            "and one complete four-blade timber wind wheel with solid dark canvassed sails on a heavy iron axle projecting straight out of the front face of the cap, "
            "all four sails fully framed, fully canvassed and rigidly attached to the axle hub, none of them passing through the roof or cutting into it. "
            "Flat clean bottom at the stone foundation."
        ),
    },
    "Tree_Oak_A": {
        "faces": 8000,
        "prompt": (
            f"{GRIM_STYLE} Front view of an old gnarled twisted oak tree: thick knotted dark bark trunk with exposed roots, splitting into crooked twisted branches, "
            "sparse heavy clumps of dull olive-brown and faded ochre late-autumn leaves, a few bare crooked branch tips, windswept brooding silhouette. "
            "Flat clean bottom at the roots."
        ),
    },
}


def _bind_base():
    """把 autumn 管线的全局资产表与目录指向 Grim，状态机函数在调用时按全局查找，可直接复用。"""
    base.ASSETS = ASSETS
    base.REFS_DIR = REFS_DIR
    base.MODELS_DIR = MODELS_DIR


def run_textures(cfg, img_model, only=None, force=False):
    TEX_RAW_DIR.mkdir(parents=True, exist_ok=True)
    TEX_UNITY_DIR.mkdir(parents=True, exist_ok=True)
    tile_tool = PROJ / "Tools" / "make_tileable.py"
    for name, prompt in TEXTURES.items():
        if only and name not in only:
            continue
        raw = TEX_RAW_DIR / f"{name}_raw.png"
        dst = TEX_UNITY_DIR / f"{name}.png"
        if not raw.exists() or force:
            print(f"[石材原图] 生成 {name} ({img_model})...", flush=True)
            api.generate_image(cfg, prompt, img_model, raw, size="1024x1024")
        if not dst.exists() or force:
            try:
                import numpy  # noqa: F401
                py = [sys.executable]
            except ImportError:   # 本机默认 python 没装 numpy：交给 uv 起一个临时环境
                py = ["uv", "run", "--quiet", "--with", "numpy", "--with", "pillow", "python"]
            subprocess.run(py + [str(tile_tool), str(raw), str(dst), "1024", "--flatten", "0.6"], check=True)
            print(f"[无缝处理] → {dst}", flush=True)


def run_refs(cfg, img_model, only=None, force=False):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    for name, spec in ASSETS.items():
        if only and name not in only:
            continue
        dst = REFS_DIR / f"{name}.png"
        if dst.exists() and not force:
            print(f"[定妆原画] 已存在跳过: {dst.name}", flush=True)
            continue
        print(f"[定妆原画] 生成 {name} ({img_model})...", flush=True)
        api.generate_image(cfg, spec["prompt"], img_model, dst, size="1024x1024")
        print(f"[定妆原画] 完成 → {dst}", flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--textures", action="store_true")
    ap.add_argument("--refs", action="store_true")
    ap.add_argument("--run", action="store_true")
    ap.add_argument("--status", action="store_true")
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--img-model", default="gpt-image-2.5-sunburst")
    ap.add_argument("names", nargs="*")
    a = ap.parse_args()
    _bind_base()
    if a.status:
        for name in ASSETS:
            sf = MODELS_DIR / name / "state.json"
            st = base._load_state(sf) if sf.exists() else {}
            keys = [k for k in ("ref_token", "mv_result", "model_result", "uv_result", "done") if k in st]
            print(f"  {name}: ref={(REFS_DIR / f'{name}.png').exists()} {keys} uv_skipped={st.get('uv_skipped')}")
        return
    cfg = api.EnvConfig()
    only = set(a.names) or None
    if a.textures:
        run_textures(cfg, a.img_model, only, a.force)
    if a.refs:
        run_refs(cfg, a.img_model, only, a.force)
    if a.run:
        base.run_tripo_pipeline(cfg, [n for n in ASSETS if not only or n in only])


if __name__ == "__main__":
    main()
