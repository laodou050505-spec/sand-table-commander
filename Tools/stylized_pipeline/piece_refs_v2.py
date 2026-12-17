"""
棋子库 v2 定妆图（12-16 用户：每个棋子做“雕塑版”（像封面主角）+ “A 字版”（方便以后绑骨），全部精致 40K 风，先出图确认再建模）。
  1. A 字版：text-to-image（banana_pro 1:1）→ ArtSource/Pieces/refs_v2/<id>_apose.png
  2. 雕塑版：以 A 字版为底图 image-to-image（同一角色、握武器、岩石底座，3:4）→ <id>_sculpt.png
  3. 玩家上传示例：一张手绘草图 → 由草图生成专属棋子（A 字版 + 雕塑版）
串行跑（Tripo 一次一个任务），已有且是完整图片的跳过；坏图（下载截断）重出。
用法：python3 piece_refs_v2.py [id ...]   （不给 id = 全部 + 上传示例）
"""
import json
import pathlib
import shutil
import subprocess
import sys
import time

from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
PROJ = HERE.parents[1]
OUT = PROJ / "ArtSource" / "Pieces" / "refs_v2"
ROSTER = json.loads((HERE / "piece_roster.json").read_text(encoding="utf-8"))
CLIENT = pathlib.Path.home() / "Library" / "Application Support" / "Claude-Tripo" / "tripo_client.py"

STYLE = ("An exquisitely detailed premium grimdark gothic sci-fi tabletop miniature, top-tier resin collector sculpt quality, "
         "crisp sharp sculpted details: rivets, panel lines, armour seams, vents, cables and pipes, blank parchment purity seals, "
         "ornate gothic filigree trim, battle damage and chipped edges; expertly hand-painted with dark washes, "
         "layered edge highlights, weathering, subtle metallic sheen. Heroic proportions, massive power armour. "
         "Not chibi, not cartoon, not toy-like.")
APOSE = ("Pose: strict symmetrical A-pose for rigging: standing straight facing the camera, arms straight and angled down about 40 degrees "
         "away from the body with a clear gap between arms and torso, hands open and empty, legs straight and slightly apart with a clear gap. "
         "Full body head to feet, front view, pure white background, no base, no ground, no shadow, nothing in the hands, no text. "
         "Weapons are NOT held: {stow}. Compact solid silhouette: no cape, no loose chains, no floating parts, no thin dangling strips, "
         "nothing hanging between the legs; any cloth ends at mid-thigh, both armoured legs fully visible from the belt down.")
SCULPT = ("Use the reference image as the exact character design: keep the same armour shapes, helmet, colours, trim, cloth and every detail. "
          "Turn it into a premium collector display statue of this single figure: {pose}, holding {weapon}. "
          "The figure stands on a craggy dark basalt rock display base with a little rubble. Dramatic but static heroic pose, solid readable "
          "silhouette, the whole figure and the whole base visible and centred, three-quarter front view, soft studio lighting, "
          "plain light grey studio background. No text, no logo, no emblems, no eagles, no skulls.")

# 玩家上传示例：玩家画的草图 → 专属棋子（第三种配色，和两支阵营区分开）
CUSTOM_ID = "user_sample"
SKETCH = ("A loose amateur pencil sketch on lined notebook paper drawn by a teenage fan: a bulky armoured robot knight with big rounded "
          "shoulder pads, a narrow visor helmet with a small crest, a large straight sword and a small round shield. Wobbly lines, a few "
          "eraser smudges, simple hatching, the notebook photographed from above in daylight, slightly crooked.")
CUSTOM_APOSE = ("Turn this player's pencil drawing into the following, keeping the drawing's key ideas (overall silhouette, helmet shape with "
                "the small crest, the big rounded shoulder pads, a straight sword and a small round shield): " + STYLE +
                " Colour scheme: deep emerald-green armour with weathered silver trim, black cloth, warm orange eye lenses; no emblems, no text. ")
CUSTOM = {"stow": "the straight sword magnetised on the left hip and the small round shield slung on the back",
          "weapon": "the straight power sword and the small round shield", "pose": "a confident knightly stance, sword point resting on the rock"}


def ok(png):
    try:
        with Image.open(png) as im:
            im.load()
        return True
    except Exception:
        return False


def gen(dst, args, tries=6):
    if dst.exists() and ok(dst):
        print(f"[已有] {dst.name}", flush=True)
        return True
    tmp = OUT / ("_tmp_" + dst.stem)
    for t in range(tries):
        shutil.rmtree(tmp, ignore_errors=True)
        print(f"[生成] {dst.name}（第 {t + 1} 次）", flush=True)
        r = subprocess.run([sys.executable, str(CLIENT), "--timeout", "600", "--output-dir", str(tmp)] + args,
                           capture_output=True, text=True)
        files = sorted(p for p in tmp.glob("*") if p.suffix.lower() in (".png", ".jpg", ".jpeg", ".webp")) if tmp.exists() else []
        if r.returncode == 0 and files and ok(files[0]):
            Image.open(files[0]).convert("RGB").save(dst)
            shutil.rmtree(tmp, ignore_errors=True)
            print(f"[完成] {dst.name}", flush=True)
            return True
        msg = (r.stderr or r.stdout)[-240:].replace("\n", " ")
        print(f"[失败] {dst.name}: {msg}", flush=True)
        time.sleep(25 if "429" in msg else 8)
    return False


def t2i(prompt, ar):
    assert len(prompt) <= 1800, len(prompt)
    return ["text-to-image", "--prompt", prompt, "--model", "banana_pro", "--aspect-ratio", ar]


def i2i(src, prompt, ar):
    """底图先压成 1024 的 JPEG 再上传（2048 的 PNG 在慢网络上传常超时）。"""
    assert len(prompt) <= 1800, len(prompt)
    small = OUT / "_upload" / (src.stem + ".jpg")
    small.parent.mkdir(exist_ok=True)
    im = Image.open(src).convert("RGB")
    im.thumbnail((1024, 1024))
    im.save(small, quality=92)
    return ["image-to-image", "--input", str(small), "--prompt", prompt, "--model", "banana_pro", "--aspect-ratio", ar]


def piece(pid):
    p = ROSTER["pieces"][pid]
    a = OUT / f"{pid}_apose.png"
    pr = f"{STYLE}\n{ROSTER['factions'][p['faction']]}\nThe figure: {p['desc']}.\n" + APOSE.format(stow=p["stow"])
    if gen(a, t2i(pr, "1:1")):
        gen(OUT / f"{pid}_sculpt.png", i2i(a, SCULPT.format(pose=p["pose"], weapon=p["weapon"]), "3:4"))


def custom():
    s = OUT / f"{CUSTOM_ID}_sketch.png"
    if not gen(s, t2i(SKETCH, "4:3")):
        return
    a = OUT / f"{CUSTOM_ID}_apose.png"
    if gen(a, i2i(s, CUSTOM_APOSE + APOSE.format(stow=CUSTOM["stow"]), "1:1")):
        gen(OUT / f"{CUSTOM_ID}_sculpt.png", i2i(a, SCULPT.format(pose=CUSTOM["pose"], weapon=CUSTOM["weapon"]), "3:4"))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    ids = [i for i in sys.argv[1:] if i in ROSTER["pieces"]]
    want_custom = not sys.argv[1:] or CUSTOM_ID in sys.argv[1:]
    for pid in ids or ([] if sys.argv[1:] else list(ROSTER["pieces"])):
        piece(pid)
    if want_custom:
        custom()
    print("[全部结束]", flush=True)


if __name__ == "__main__":
    main()
