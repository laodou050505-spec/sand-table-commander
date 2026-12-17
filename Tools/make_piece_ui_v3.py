"""棋子库 12-17 第 1 步（几千个棋子：翻页 / 重复卡）新增的纸片，只生成新增的键，sizes.json 只追加：
  pg_prev / pg_next（+ _hot）两侧侧板外的翻页纸签；st_dup “重复待换”章（已有的棋子又兑换一张卡）
用法：python3 Tools/make_piece_ui_v3.py"""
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

# 翻页纸签：和顶上的动作纸签同一套（靛蓝底金字，看着时翻成象牙底墨字）；左右两张撕边方向相反
PAGES = {'prev': ('上一页', 'PREV'), 'next': ('下一页', 'NEXT')}
for i, (k, (zh, en)) in enumerate(PAGES.items()):
    flip = bool(i)
    for lang, t, f in (('zh', zh, mp.ZH_B), ('en', en, mp.EN_B)):
        rec(f'pg_{k}', lang, mp.chip(t, f, mp.INDIGO, ck.GOLD, flip=flip))
        rec(f'pg_{k}_hot', lang, mp.chip(t, f, ck.IVORY, ck.INK, flip=flip))
rec('st_dup', 'zh', mp.stamp('重复待换', mp.ZH_B, 91))
rec('st_dup', 'en', mp.stamp('DUPLICATE', mp.EN_B, 92))

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
prev = ['pg_prev_zh', 'pg_prev_hot_zh', 'pg_next_zh', 'pg_next_hot_zh', 'st_dup_zh', 'pg_prev_en', 'pg_next_en', 'pg_next_hot_en', 'st_dup_en']
sheet = Image.new('RGBA', (1400, 600), (70, 70, 70, 255)); x = y = 10; rowh = 0
for k in prev:
    t = Image.open(OUT + k + '.png'); t.thumbnail((420, 300))
    if x + t.width > 1390: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(t, (x, y)); x += t.width + 10; rowh = max(rowh, t.height)
os.makedirs('/tmp/sp8', exist_ok=True)
sheet.crop((0, 0, 1400, y + rowh + 10)).convert('RGB').save('/tmp/sp8/piece_ui_v3.jpg', quality=88)
print('翻页纸签 / 重复待换章完成')
