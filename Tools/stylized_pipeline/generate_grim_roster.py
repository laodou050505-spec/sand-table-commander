"""
战锤式写实微缩涂装（Grim Diorama，12-08）中世纪 18 兵种重生成：
  - --refs : GPT Image 生成白底 T 字姿势定妆图（写实英雄比例 ≈6 头身、做旧手涂、不拿武器）→ ArtSource/Grim/chars/refs/
  - --run  : Tripo 四视图 → P2 → Smart UV → Mixamo Biped 绑骨（断点续跑；调度沿用 generate_starter_roster._advance）
  - --status
之后：Blender -b -P Tools/stylized_pipeline/blender_assemble.py -- grimchar [兵种...]
      （从 backup_orig 原版 FBX 重定向全套 50 段战斗动作 + 握持挂点 → Demo/troops/<兵种>.fbx，GUID 不变）
蓝 = 王国：深海军蓝 / 骨白分色剪口衬衣、做旧钢甲、黄铜扣件（晚期中世纪帝国州军）。
红 = 赤牙氏族：墨橄榄绿皮兽人、锈铁粗铆甲、暗牛血红破布与皮绳、骨饰。
不用任何现成 IP 的徽记（不画双头鹰 / 八芒星 / 专有符文）。
"""
import argparse
import pathlib
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import api_client as api
import generate_starter_roster as base

PROJ = pathlib.Path(__file__).resolve().parents[2]
OUT = PROJ / "ArtSource" / "Grim" / "chars"
REFS_DIR = OUT / "refs"
MODELS_DIR = OUT / "models"

STYLE = (
    "Character design reference of ONE single figure: a realistic heroic-scale dark-fantasy late-medieval 28mm tabletop wargaming miniature, "
    "looks like a professionally hand-painted display miniature photographed in a studio: muted desaturated earthy palette, dark wash pooled in recesses, "
    "subtle drybrushed edge highlights, battle-worn chipped tarnished steel, scuffed leather, weathered faded cloth. "
    "KEEP strong sculpted light and shadow on the model itself: a clear directional key light from the upper left, deep painted shadows and ambient occlusion in every recess, crisp lit top edges and bevels, so the form reads with real depth (do NOT flatten or de-light it); only the background stays clean. "
    "Classic fantasy wargame miniature proportions about 6 heads tall with slightly enlarged hands and head, "
    "NOT chibi, NOT cartoon, NOT anime, NOT toy-like."
)
POSE = (
    "Pose: strict symmetrical T-pose for 3D rigging, standing straight upright facing the camera, both arms held straight out horizontally "
    "to the sides at shoulder height (not angled down), palms down, empty open hands, legs straight and slightly apart, full body from head to feet, front view. "
    "Pure plain white (#FFFFFF) background, no base, no pedestal, no ground, no cast shadow on the background, no weapon, no shield, no bow, nothing in the hands, no text, no watermark. "
    "Everything attached to the body must be solid and compact: no cape, no loose chains, no floating parts, no long thin dangling strips, no tall thin spikes."
)
BLUE = ("Faction: a grim late-medieval human empire's state troops; team colours deep navy blue and bone white "
        "(quartered or slashed cloth), tarnished steel and dark brass fittings.")
RED = ("Faction: a brutal greenskin orc warband; dark mottled olive-green skin, heavy tusked jaw, small deep-set eyes, hulking muscular build, "
       "crude rusted riveted iron armour, dark oxblood-red rags and leather straps, a few bone trophies.")

TROOPS = {
    # ---- 王国（蓝）
    "kd_footman": ("blue", "a state infantry soldier in a padded navy-blue and bone-white slashed doublet, a dented steel breastplate, a simple steel kettle-hat helmet, a leather belt with pouches, tall worn leather boots, a stern stubbled face"),
    "kd_guard": ("blue", "an elite palace guard captain in full tarnished steel plate armour with dark brass trim, a short navy-blue and bone-white quartered tabard, a steel sallet helmet with the visor raised and a short navy plume, a weathered bearded face"),
    "kd_spearman": ("blue", "a border spearman in a navy-blue quilted gambeson over a chainmail shirt, a steel open-face helmet with cheek guards, leather bracers and belt, worn boots"),
    "kd_halberdier": ("blue", "a halberdier in a navy-blue and bone-white slashed doublet with puffed sleeves under a steel breastplate and gorget, a steel morion helmet with a small crest, striped hose and leather boots"),
    "kd_swordsman": ("blue", "a veteran greatswordsman in fluted steel half-plate over a navy-blue and bone-white slashed doublet, a steel burgonet helmet with a short navy plume, a grizzled scarred face with a moustache"),
    "kd_hammer": ("blue", "a heavy temple warrior-priest in full steel plate armour with dark brass edges, a navy-blue surcoat with a simple bone-white sunburst emblem, a closed steel great helm, a short chainmail skirt"),
    "kd_archer": ("blue", "a longbow archer with a navy-blue wool hood, a brown leather jerkin over a bone-white shirt, leather bracers, a leather quiver strap across the chest (no arrows sticking out)"),
    "kd_crossbow": ("blue", "a stocky dwarf crossbowman with dwarf proportions (about 4 heads tall, broad and short), a long braided grey beard, a round steel helmet, a navy-blue padded coat over chainmail, a leather bandolier, heavy iron-shod boots"),
    "kd_knight": ("blue", "a mounted knight in full ornate tarnished steel plate armour with dark brass trim, a short navy-blue and bone-white heraldic tabard ending above the knees, a steel great helm with a short navy plume, NO cape, armoured legs suited for riding"),
    # ---- 赤牙氏族（红）
    "cl_warrior": ("red", "an orc warrior with a crude rusted iron shoulder plate on one shoulder, a leather harness across the chest, iron bracers, a dark oxblood-red loincloth over heavy leather trousers, bare muscular arms, an iron-banded leather cap"),
    "cl_guardian": ("red", "a huge orc boss in heavy crude rusted iron plate armour bolted together, an iron helmet with two short thick horns and a jagged visor, dark oxblood-red hide cloth at the waist, iron-shod boots"),
    "cl_skirmisher": ("red", "a lean orc javelin skirmisher in light hide and leather wraps, a few bone ornaments, a dark red war-paint stripe across the face, leather-wrapped feet"),
    "cl_pikeman": ("red", "an orc spearman in a rusted iron cuirass over oxblood-red rags, an iron pot helmet with cheek plates, leather greaves and boots"),
    "cl_berserker": ("red", "a savage orc berserker with a bare scarred muscular torso daubed with dark red war paint, an iron collar, a crude leather kilt, iron bracers, no helmet, a short black mohawk"),
    "cl_crusher": ("red", "a massive hulking black orc brute in thick layered rusted iron plate armour, an iron jaw guard, a heavy iron helmet, enormous arms and fists, broad but solid humanoid proportions"),
    "cl_hunter": ("red", "an orc hunter in a hide hood with a wolf pelt over the shoulders, a leather jerkin, a bone necklace, leather bracers and leggings"),
    "cl_wolfrider": ("red", "an orc wolf rider in dark leather armour with small rusted iron plates, a helmet made from a wolf skull, a short fur mantle, legs suited for riding"),
    "cl_wolfarcher": ("red", "a lean orc wolf-rider archer in light leather armour with a rusted iron collar, a dark red cloth bandana, leather bracers, legs suited for riding"),
}
PILOT = ["kd_footman", "cl_warrior"]


def prompt(name: str) -> str:
    side, desc = TROOPS[name]
    return f"{STYLE} {BLUE if side == 'blue' else RED} The figure: {desc}. {POSE}"


def run_refs(cfg, names, img_model, force=False):
    REFS_DIR.mkdir(parents=True, exist_ok=True)
    for n in names:
        dst = REFS_DIR / f"{n}.png"
        if dst.exists() and not force:
            print(f"[定妆] 已存在跳过 {n}", flush=True)
            continue
        print(f"[定妆] 生成 {n} ({img_model})...", flush=True)
        api.generate_image(cfg, prompt(n), img_model, dst, size="1024x1024")
        print(f"[定妆] 完成 → {dst}", flush=True)


def run_tripo(cfg, names):
    # generate_starter_roster._advance 按模块全局 REFS_DIR / MODELS_DIR 查找，换成 Grim 目录即可原样复用（含 429 退避、绑骨回退）
    base.REFS_DIR = REFS_DIR
    base.MODELS_DIR = MODELS_DIR
    for rnd in range(400):
        summary, all_terminal, limited, submits = {}, True, False, 0
        for n in names:
            allow = (not limited) and submits < 3
            try:
                res, sub, hit = base._advance(cfg, n, allow_new_submit=allow)
                if sub:
                    submits += 1
                    time.sleep(1.0)
                limited = limited or hit
            except Exception as e:
                res = f"err({str(e)[:80]})"
            summary[n] = res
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
    ap.add_argument("--force", action="store_true")
    ap.add_argument("--pilot", action="store_true", help="只跑试点两名（kd_footman / cl_warrior）")
    ap.add_argument("--img-model", default="gpt-image-2.5-sunburst")
    ap.add_argument("names", nargs="*")
    a = ap.parse_args()
    names = PILOT if a.pilot else ([n for n in a.names if n in TROOPS] or list(TROOPS))
    if a.status:
        for n in names:
            st = base._load(MODELS_DIR / n / "state.json")
            print(f"{n:14s} ref={(REFS_DIR / f'{n}.png').exists()} rig={(MODELS_DIR / n / 'rig.glb').exists()} keys={list(st.keys())}")
        return
    cfg = api.EnvConfig()
    if a.refs:
        run_refs(cfg, names, a.img_model, a.force)
    if a.run:
        run_tripo(cfg, names)


if __name__ == "__main__":
    main()
