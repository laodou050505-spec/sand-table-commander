"""把 refs_v2 的定妆图拼成确认用总览（每个棋子：A 字版 + 雕塑版 + 名字 / 职业）。
输出：Logs/PieceRefsV2/sheet_<阵营>.jpg、sheet_user_sample.jpg。"""
import json
import pathlib

from PIL import Image, ImageDraw, ImageFont

HERE = pathlib.Path(__file__).resolve().parent
PROJ = HERE.parents[1]
SRC = PROJ / "ArtSource" / "Pieces" / "refs_v2"
OUT = PROJ / "Logs" / "PieceRefsV2"
ROSTER = json.loads((HERE / "piece_roster.json").read_text(encoding="utf-8"))
FONT = "/System/Library/Fonts/STHeiti Medium.ttc"
CW, CH, PAD, LAB = 520, 400, 16, 56
FAC = {"void": "虚空军团", "argent": "银誓骑团"}


def font(sz):
    try:
        return ImageFont.truetype(FONT, sz)
    except Exception:
        return ImageFont.load_default()


def fit(path, w, h, bg):
    cell = Image.new("RGB", (w, h), bg)
    if path.exists():
        im = Image.open(path).convert("RGB")
        im.thumbnail((w, h))
        cell.paste(im, ((w - im.width) // 2, (h - im.height) // 2))
    else:
        ImageDraw.Draw(cell).text((20, h // 2), "（缺图）", fill=(150, 60, 50), font=font(28))
    return cell


def card(pid, name, sub):
    w = CW * 2 + PAD
    c = Image.new("RGB", (w, CH + LAB), (246, 244, 240))
    c.paste(fit(SRC / f"{pid}_apose.png", CW, CH, (255, 255, 255)), (0, LAB))
    c.paste(fit(SRC / f"{pid}_sculpt.png", CW, CH, (232, 232, 234)), (CW + PAD, LAB))
    d = ImageDraw.Draw(c)
    d.text((12, 10), name, fill=(30, 30, 36), font=font(30))
    d.text((12 + d.textlength(name, font=font(30)) + 16, 16), sub, fill=(110, 110, 118), font=font(22))
    d.text((w - 330, 18), "A 字版（绑骨）  ｜  雕塑版（展示）", fill=(120, 120, 128), font=font(20))
    return c


def sheet(cards, title, path, cols=2):
    rows = (len(cards) + cols - 1) // cols
    cw, ch = cards[0].size
    s = Image.new("RGB", (cols * cw + (cols + 1) * 24, rows * ch + (rows + 1) * 24 + 70), (222, 220, 215))
    ImageDraw.Draw(s).text((24, 18), title, fill=(20, 20, 26), font=font(36))
    for i, c in enumerate(cards):
        s.paste(c, (24 + (i % cols) * (cw + 24), 70 + 24 + (i // cols) * (ch + 24)))
    s.save(path, quality=86)
    print(path)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    for fac, zh in FAC.items():
        cards = [card(pid, f"{p['name_zh']} {p['name_en']}", p["role"]) for pid, p in ROSTER["pieces"].items() if p["faction"] == fac]
        sheet(cards, f"{zh}（6 个）", OUT / f"sheet_{fac}.jpg")
    # 玩家上传示例：草图 → A 字版 → 雕塑版
    w = CW
    s = Image.new("RGB", (3 * w + 4 * 24, CH + LAB + 70 + 24), (222, 220, 215))
    d = ImageDraw.Draw(s)
    d.text((24, 18), "玩家上传示例：玩家的草图 → 后台做出的专属棋子", fill=(20, 20, 26), font=font(36))
    for i, (suf, lab, bg) in enumerate([("sketch", "① 玩家上传的草图", (255, 255, 255)), ("apose", "② 专属棋子 A 字版", (255, 255, 255)), ("sculpt", "③ 专属棋子 雕塑版", (232, 232, 234))]):
        x = 24 + i * (w + 24)
        d.text((x, 70), lab, fill=(60, 60, 66), font=font(24))
        s.paste(fit(SRC / f"user_sample_{suf}.png", w, CH, bg), (x, 70 + LAB - 10))
    s.save(OUT / "sheet_user_sample.jpg", quality=86)
    print(OUT / "sheet_user_sample.jpg")


if __name__ == "__main__":
    main()
