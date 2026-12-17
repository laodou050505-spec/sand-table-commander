"""棋子库 12-17 第 2 步（展示区 + 备战托盘）新增的纸片，只生成新增的键，sizes.json 只追加：
  desk_hdr 贴在展示台正面的签（展示台 / DISPLAY）；tray_hdr 贴在备战托盘前围栏上的签（备战托盘 / MUSTER TRAY）。
  和陈列架的职业签同一套：象牙白撕边纸、藏青字。
用法：python3 Tools/make_piece_ui_v4.py"""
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

# 展示区的两张签：和职业签同一套纸（象牙白、藏青字），两张撕边方向相反
for key, zh, en, cut in (('desk_hdr', '展示台', 'DISPLAY', 'r'), ('tray_hdr', '备战托盘', 'MUSTER TRAY', 'l')):
    rec(key, 'zh', mp.chip(zh, mp.ZH_S, ck.IVORY, mp.INDIGO, padx=22, cut=cut))
    rec(key, 'en', mp.chip(en, mp.EN_S, ck.IVORY, mp.INDIGO, padx=22, cut=cut))

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
prev = ['desk_hdr_zh', 'tray_hdr_zh', 'desk_hdr_en', 'tray_hdr_en', 'role_shield_zh']
sheet = Image.new('RGBA', (1400, 400), (70, 52, 38, 255)); x = y = 10; rowh = 0
for k in prev:
    t = Image.open(OUT + k + '.png'); t.thumbnail((420, 300))
    if x + t.width > 1390: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(t, (x, y)); x += t.width + 10; rowh = max(rowh, t.height)
os.makedirs('/tmp/sp8', exist_ok=True)
sheet.crop((0, 0, 1400, y + rowh + 10)).convert('RGB').save('/tmp/sp8/piece_ui_v4.jpg', quality=88)
print('展示台 / 备战托盘签完成')
