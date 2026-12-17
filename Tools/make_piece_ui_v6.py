# -*- coding: utf-8 -*-
"""棋子库 12-17 补做“搜索”：头显里不打字，改成卡片目录式的“首字母”索引卡（中文按拼音首字母，英文按英文名首字母）。
只生成新增的键，sizes.json 只追加：fi_all（全部）、fi_A … fi_Z。卡的样式和 v5 的阵营 / 品质卡一样（象牙白卡 + 左上角藏青小页签）。
用法：python3 Tools/make_piece_ui_v6.py"""
import json, os, sys, string
from PIL import Image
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
    fb, fs = (mp.ZH_B, mp.ZH_S) if lang == 'zh' else (mp.EN_B, mp.EN_S)
    body = mp.chip(val, fb, ck.IVORY, mp.INDIGO, padx=30, pad=22)
    tab = mp.chip(hdr, fs, mp.INDIGO, ck.GOLD, padx=14, cut='r')
    tab = tab.resize((int(tab.width * 0.62), int(tab.height * 0.62)), Image.LANCZOS)
    W = max(body.width, tab.width + 30); H = body.height + int(tab.height * 0.55)
    out = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    out.alpha_composite(body, ((W - body.width) // 2, H - body.height))
    out.alpha_composite(tab.rotate(2 if seed % 2 else -2, resample=Image.BICUBIC, expand=True), (8, 0))
    return out

vals = [('all', '全部', 'ALL')] + [(c, c, c) for c in string.ascii_uppercase]
for i, (k, vz, ve) in enumerate(vals):
    # 单个字母太窄：两边补空格，卡不会窄成一条
    rec('fi_' + k, 'zh', card('首字母', vz if k == 'all' else f'  {vz}  ', 'zh', i))
    rec('fi_' + k, 'en', card('INITIAL', ve if k == 'all' else f'  {ve}  ', 'en', i))

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
sheet = Image.new('RGBA', (1500, 420), (60, 44, 32, 255)); x = y = 10
for k in ['fi_all_zh', 'fi_all_en', 'fi_L_zh', 'fi_T_en', 'fi_W_zh', 'fi_I_en']:
    t = Image.open(OUT + k + '.png'); t.thumbnail((360, 180))
    if x + t.width > 1490: x = 10; y += 200
    sheet.alpha_composite(t, (x, y)); x += t.width + 20
sheet.convert('RGB').save('/tmp/sp8/piece_ui_v6.jpg', quality=88)
print(len(made), 'made')
