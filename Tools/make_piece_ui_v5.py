# -*- coding: utf-8 -*-
"""棋子库 12-17 第 3 步（实物化的筛选 / 排序 / 收藏 / 编组）新增的纸片，只生成新增的键，sizes.json 只追加：
  fc_* 阵营索引卡、fq_* 品质索引卡、ff_* 收藏索引卡（抽屉里立着，捏一下翻到下一张）——卡 = 象牙白卡片 + 左上角一枚藏青小页签写类别；
  so_* 排序拨片（按入手 / 按品质 / 按阵营；_on = 选中的朱红纸、_hot = 看着时的象牙白）；
  tg_1..3 托盘编组小签（同上三态）；act_fav / act_faved 收藏 / 已收藏（细看时展牌左边的小木台上）；
  empty_clear 筛空时的“暂无此类 · 清除筛选”；x_wax 红蜡封（不分语言）。
用法：python3 Tools/make_piece_ui_v5.py"""
import json, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import collage_kit as ck
OUT = ck.R + 'Assets/_WarTable/Resources/Pieces/ui/'
_tmp = '/tmp/piece_ui_scratch/'
os.makedirs(_tmp, exist_ok=True)
_src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'make_piece_ui.py'), encoding='utf-8').read()
_src = _src.replace("OUT = R + 'Assets/_WarTable/Resources/Pieces/ui/'", "OUT = %r" % _tmp).replace("'/tmp/sp2/piece_ui.jpg'", "%r" % (_tmp + 'sheet.jpg'))
assert repr(_tmp) in _src
import types
mp = types.ModuleType('make_piece_ui'); mp.__file__ = __file__
exec(compile(_src, 'make_piece_ui.py', 'exec'), mp.__dict__)
sizes = json.load(open(OUT + 'sizes.json', encoding='utf-8'))
made = []

def rec(key, lang, im):
    name = f'{key}_{lang}' if lang else key
    im.save(OUT + name + '.png'); sizes[name] = [im.width, im.height]; made.append(name)

def card(hdr, val, lang, seed):
    """索引卡：值写在象牙白撕边卡上（大字），类别写在左上角压着的藏青小页签上（小字），像卡片目录里的分隔卡。"""
    fb, fs = (mp.ZH_B, mp.ZH_S) if lang == 'zh' else (mp.EN_B, mp.EN_S)
    body = mp.chip(val, fb, ck.IVORY, mp.INDIGO, padx=30, pad=22)
    tab = mp.chip(hdr, fs, mp.INDIGO, ck.GOLD, padx=14, cut='r')
    tab = tab.resize((int(tab.width * 0.62), int(tab.height * 0.62)), Image.LANCZOS)
    W = max(body.width, tab.width + 30); H = body.height + int(tab.height * 0.55)
    out = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    out.alpha_composite(body, ((W - body.width) // 2, H - body.height))
    out.alpha_composite(tab.rotate(2 if seed % 2 else -2, resample=Image.BICUBIC, expand=True), (8, 0))
    return out

CARDS = {
    'fc': (('阵营', 'FACTION'), {'all': ('全部', 'ALL'), 'void': ('虚空军团', 'VOID'), 'argent': ('银誓骑团', 'ARGENT'), 'custom': ('定制', 'CUSTOM')}),
    'fq': (('品质', 'GRADE'), {'all': ('全部', 'ALL'), 'common': ('普通', 'COMMON'), 'fine': ('精良', 'FINE'), 'rare': ('稀有', 'RARE'), 'legendary': ('传说', 'MYTHIC')}),
    'ff': (('收藏', 'FAVS'), {'all': ('全部', 'ALL'), 'only': ('只看收藏', 'FAVS ONLY')}),
}
s = 0
for pre, ((hz, he), vals) in CARDS.items():
    for k, (vz, ve) in vals.items():
        s += 1
        rec(f'{pre}_{k}', 'zh', card(hz, vz, 'zh', s))
        rec(f'{pre}_{k}', 'en', card(he, ve, 'en', s))

# 三态小签：平时藏青金字，看着时象牙白墨字，选中是朱红纸象牙字（像盖了印）
def tri(key, zh, en, small=False):
    for lang, t in (('zh', zh), ('en', en)):
        f = (mp.ZH_S if small else mp.ZH_B) if lang == 'zh' else (mp.EN_S if small else mp.EN_B)
        rec(key, lang, mp.chip(t, f, mp.INDIGO, ck.GOLD, padx=18))
        rec(key + '_hot', lang, mp.chip(t, f, ck.IVORY, ck.INK, padx=18))
        rec(key + '_on', lang, mp.chip(t, f, mp.OXBLOOD, ck.IVORY, padx=18))
tri('so_date', '按入手', 'DATE', True)
tri('so_grade', '按品质', 'GRADE', True)
tri('so_side', '按阵营', 'FACTION', True)
for i, (z, e) in enumerate((('一', 'I'), ('二', 'II'), ('三', 'III')), 1):
    tri(f'tg_{i}', z, e)

for key, z, e in (('act_fav', '收藏', 'STAR'), ('act_faved', '已收藏', 'STARRED')):
    rec(key, 'zh', mp.chip(z, mp.ZH_B, mp.INDIGO, ck.GOLD, padx=22))
    rec(key + '_hot', 'zh', mp.chip(z, mp.ZH_B, ck.IVORY, ck.INK, padx=22))
    rec(key, 'en', mp.chip(e, mp.EN_B, mp.INDIGO, ck.GOLD, padx=22))
    rec(key + '_hot', 'en', mp.chip(e, mp.EN_B, ck.IVORY, ck.INK, padx=22))
rec('empty_clear', 'zh', mp.chip('暂无 · 清除筛选', mp.ZH_S, mp.INDIGO, ck.GOLD, padx=24))
rec('empty_clear_hot', 'zh', mp.chip('暂无 · 清除筛选', mp.ZH_S, ck.IVORY, ck.INK, padx=24))
rec('empty_clear', 'en', mp.chip('NONE · CLEAR', mp.EN_S, mp.INDIGO, ck.GOLD, padx=24))
rec('empty_clear_hot', 'en', mp.chip('NONE · CLEAR', mp.EN_S, ck.IVORY, ck.INK, padx=24))

# 红蜡封：不规则的蜡饼边 + 中间压下去的一圈环和四芒星，按“左上来光”做明暗（凸边亮、压痕暗），不画字
def wax(S=256, seed=7):
    rng = np.random.default_rng(seed)
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    c = S / 2; ang = np.arctan2(yy - c, xx - c); r = np.hypot(xx - c, yy - c) / (S * 0.5)
    edge = 0.86 + 0.05 * np.sin(ang * 5 + 1.3) + 0.03 * np.sin(ang * 11 + 0.4) + 0.02 * np.sin(ang * 17)
    a = np.clip((edge - r) * 40, 0, 1)
    h = np.clip((edge - r) * 6, 0, 1) ** 0.5          # 蜡饼：边上鼓起来
    seal = Image.new('L', (S, S), 0); d = ImageDraw.Draw(seal)
    d.ellipse((S * 0.22, S * 0.22, S * 0.78, S * 0.78), outline=255, width=int(S * 0.035))
    ck.star4(d, S / 2, S / 2, S * 0.17, 255)
    imp = np.asarray(seal.filter(ImageFilter.GaussianBlur(S * 0.008)), np.float32) / 255
    disk = (r < 0.62).astype(np.float32)
    h = h - 0.35 * disk * 0.6 - 0.25 * imp                # 中间印章压下去一层，环和星再压深一点
    h = np.asarray(Image.fromarray((np.clip(h, 0, 1) * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(S * 0.006)), np.float32) / 255
    gy, gx = np.gradient(h)
    shade = np.clip(0.78 + (-gx - gy) * S * 0.09, 0.45, 1.18)
    base = np.array([128, 22, 20], np.float32)
    rgb = base[None, None, :] * shade[..., None] * (0.92 + 0.08 * rng.random((S, S, 1)))
    spec = np.clip((-gx - gy) * S * 0.12 - 0.35, 0, 1)[..., None] * 70   # 蜡的一点油光（克制）
    rgb = np.clip(rgb + spec, 0, 235)
    out = np.dstack([rgb, a[..., None] * 255]).astype(np.uint8)
    return Image.fromarray(out)
rec('x_wax', None, wax())

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
prev = ['fc_all_zh', 'fc_void_zh', 'fc_argent_en', 'fq_legendary_zh', 'ff_only_zh', 'ff_all_en', 'so_date_zh', 'so_grade_zh_hot', 'so_side_zh_on',
        'so_side_en', 'tg_1_zh_on', 'tg_2_zh', 'tg_3_en_hot', 'act_fav_zh', 'act_faved_en', 'empty_clear_zh', 'empty_clear_en', 'x_wax']
sheet = Image.new('RGBA', (1500, 900), (70, 52, 38, 255)); x = y = 10; rowh = 0
for k in prev:
    t = Image.open(OUT + (k.replace('_hot', '').replace('_on', '') if False else k) + '.png') if os.path.exists(OUT + k + '.png') else Image.open(OUT + k.replace('_zh_hot', '_hot_zh').replace('_zh_on', '_on_zh').replace('_en_hot', '_hot_en') + '.png')
    t.thumbnail((420, 220))
    if x + t.width > 1490: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(t, (x, y)); x += t.width + 10; rowh = max(rowh, t.height)
os.makedirs('/tmp/sp8', exist_ok=True)
sheet.crop((0, 0, 1500, y + rowh + 10)).convert('RGB').save('/tmp/sp8/piece_ui_v5.jpg', quality=88)
print(len(made), '张：索引卡 / 拨片 / 编组签 / 收藏 / 蜡封完成')
