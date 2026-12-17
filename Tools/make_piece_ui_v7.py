"""棋子库 12-17 英文版式整改的纸片（只重出 / 新增下面这些键，sizes.json 只改这些）：
  act_forge / act_import 的英文改短（UPLOAD A PICTURE → UPLOAD，REDEEM FIGURE CARD → REDEEM）：
    英文大写衬线字同字高比中文宽 2～3 倍，陈列架顶排四张英文加起来 0.89 m，架子只有 0.62 m，会互相压住。中文不动。
  rim_hdr 沙盘边缘搁板头上的签（备战托盘 / MUSTER）：搁板只有 10 cm 深，MUSTER TRAY 太宽会插进沙盘底座。
用法：python3 Tools/make_piece_ui_v7.py"""
import json, os, sys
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

def rec(key, lang, im):
    name = f'{key}_{lang}' if lang else key
    im.save(OUT + name + '.png'); sizes[name] = [im.width, im.height]

# 和 make_piece_ui_v2 同一套：靛蓝底金字，撕边方向按 ORDER 里的位置交替（不变）
ORDER = list(mp.ACTS.keys()) + ['receive']
for k, en in (('forge', 'UPLOAD'), ('import', 'REDEEM')):
    flip = bool(ORDER.index(k) % 2)
    rec(f'act_{k}', 'en', mp.chip(en, mp.EN_B, mp.INDIGO, ck.GOLD, flip=flip))
    rec(f'act_{k}_hot', 'en', mp.chip(en, mp.EN_B, ck.IVORY, ck.INK, flip=flip))
# 沙盘边缘的签：和备战托盘签同一套纸（象牙白、藏青字、左边撕口）
rec('rim_hdr', 'zh', mp.chip('备战托盘', mp.ZH_S, ck.IVORY, mp.INDIGO, padx=22, cut='l'))
rec('rim_hdr', 'en', mp.chip('MUSTER', mp.EN_S, ck.IVORY, mp.INDIGO, padx=22, cut='l'))

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
prev = ['act_forge_en', 'act_forge_hot_en', 'act_import_en', 'act_import_hot_en', 'act_forge_zh', 'act_import_zh', 'rim_hdr_zh', 'rim_hdr_en']
sheet = Image.new('RGBA', (1400, 600), (70, 52, 38, 255)); x = y = 10; rowh = 0
for k in prev:
    t = Image.open(OUT + k + '.png'); t.thumbnail((420, 300))
    if x + t.width > 1390: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(t, (x, y)); x += t.width + 10; rowh = max(rowh, t.height)
os.makedirs('/tmp/sp8', exist_ok=True)
sheet.crop((0, 0, 1400, y + rowh + 10)).convert('RGB').save('/tmp/sp8/piece_ui_v7.jpg', quality=88)
print('英文改短 + 边缘签完成')
