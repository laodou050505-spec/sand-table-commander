"""棋子库 12-16 晚流程改造新增的纸片（只生成新增的键，不重写 make_piece_ui.py 已出的图，sizes.json 只追加）：
  act_receive / act_forge（改字：上传图片）/ act_import（改字：兑换手办卡）/ act_scan（改字：扫卡）
  job_hdr 制作单抬头；st_queued / st_modeling / st_painting / st_done 工序章；st_uploaded 已上传；st_redeemed 已兑换；st_made 已入库
  scan_tip / forge_tip 改字；name_user_sample 玩家定制棋子的名签
  photo_sketch 玩家上传的那张草图（拍立得白框照片，不分语言）
用法：python3 Tools/make_piece_ui_v2.py"""
import json, os, sys
import numpy as np
from PIL import Image, ImageFilter
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import collage_kit as ck
# make_piece_ui 一导入就会整套重出原有纸片：先把它的输出目录指到临时目录，只借它的字体和 chip / stamp 函数
OUT = ck.R + 'Assets/_WarTable/Resources/Pieces/ui/'
_tmp = '/tmp/piece_ui_scratch/'
os.makedirs(_tmp, exist_ok=True)
_src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'make_piece_ui.py'), encoding='utf-8').read()
_src = _src.replace("OUT = R + 'Assets/_WarTable/Resources/Pieces/ui/'", "OUT = %r" % _tmp).replace("'/tmp/sp2/piece_ui.jpg'", "%r" % (_tmp + 'sheet.jpg'))
assert repr(_tmp) in _src
import types
mp = types.ModuleType('make_piece_ui'); mp.__file__ = __file__
exec(compile(_src, 'make_piece_ui.py', 'exec'), mp.__dict__)
sizes = json.load(open(OUT + 'sizes.json', encoding='utf-8')) if os.path.exists(OUT + 'sizes.json') else {}

def rec(key, lang, im):
    name = f'{key}_{lang}' if lang else key
    im.save(OUT + name + '.png'); sizes[name] = [im.width, im.height]

ACTS = {'forge': ('上传图片', 'UPLOAD A PICTURE'), 'import': ('兑换手办卡', 'REDEEM FIGURE CARD'),
        'scan': ('扫卡', 'SCAN CARD'), 'receive': ('收货', 'RECEIVE')}
ORDER = list(mp.ACTS.keys()) + ['receive']
for k, (zh, en) in ACTS.items():
    flip = bool(ORDER.index(k) % 2)
    for lang, t, f in (('zh', zh, mp.ZH_B), ('en', en, mp.EN_B)):
        rec(f'act_{k}', lang, mp.chip(t, f, mp.INDIGO, ck.GOLD, flip=flip))
        rec(f'act_{k}_hot', lang, mp.chip(t, f, ck.IVORY, ck.INK, flip=flip))
STAMPS = {'queued': ('排队中', 'QUEUED'), 'modeling': ('建模中', 'SCULPTING'), 'painting': ('涂装中', 'PAINTING'),
          'done': ('已完成', 'DONE'), 'uploaded': ('已上传', 'SENT'), 'redeemed': ('已兑换', 'USED'),
          'made': ('已入库', 'OWNED'), 'forged': ('定制', 'CUSTOM'), 'order': ('手办卡', 'FIGURE CARD')}
for i, (k, (zh, en)) in enumerate(STAMPS.items()):
    rec(f'st_{k}', 'zh', mp.stamp(zh, mp.ZH_B, 60 + i))
    rec(f'st_{k}', 'en', mp.stamp(en, mp.EN_B, 80 + i))
TIPS = {'scan_tip': ('把手办盒里的卡对准扫描框', 'CARD IN THE FRAME'),
        'forge_tip': ('捏住照片上传', 'PINCH THE PICTURE TO UPLOAD'),
        'job_hdr': ('制作单', 'IN THE WORKS')}
for k, (zh, en) in TIPS.items():
    rec(k, 'zh', mp.chip(zh, mp.ZH_S, ck.IVORY, mp.INDIGO, padx=24))
    rec(k, 'en', mp.chip(en, mp.EN_S, ck.IVORY, mp.INDIGO, padx=24))
rec('name_user_sample', 'zh', mp.chip('翠铠骑士', mp.ZH_B, ck.IVORY, mp.INDIGO, padx=30, flip=True))
rec('name_user_sample', 'en', mp.chip('EMERALD PALADIN', mp.EN_B, ck.IVORY, mp.INDIGO, padx=30, flip=True))

# 草图照片：拍立得白框（下边宽）+ 一点暖色、纸纹、投影
src = Image.open(ck.R + 'ArtSource/Pieces/refs_v2/user_sample_sketch.png').convert('RGB')
W0, H0 = src.size; s = min(W0, H0 * 1.18)
src = src.crop((int((W0 - s) / 2), 0, int((W0 + s) / 2), H0)).resize((520, 440), Image.LANCZOS)
ph = np.asarray(src, np.float32) * np.array([1.02, 1.0, 0.95])
bw, top, bottom = 26, 26, 92
w, h = 520 + bw * 2, 440 + top + bottom
frame = ck._paper(w, h, (241, 237, 228), 5, grad=0.05)
frame[top:top + 440, bw:bw + 520] = ph
a = np.ones((h, w), np.float32)
im = ck.shadowed(frame.clip(0, 255), a, 18, sh=(5, 8), blur=7, op=0.45)
rec('photo_sketch', None, im)

json.dump(sizes, open(OUT + 'sizes.json', 'w', encoding='utf-8'), indent=0, ensure_ascii=False)
prev = ['act_forge_zh', 'act_import_zh', 'act_receive_zh', 'job_hdr_zh', 'st_queued_zh', 'st_modeling_zh', 'st_painting_zh', 'st_done_zh',
        'st_uploaded_zh', 'st_redeemed_zh', 'st_made_zh', 'st_forged_zh', 'st_order_zh', 'scan_tip_zh', 'forge_tip_zh', 'name_user_sample_zh',
        'act_forge_en', 'act_import_en', 'scan_tip_en', 'st_made_en', 'name_user_sample_en', 'photo_sketch']
sheet = Image.new('RGBA', (1800, 1100), (70, 70, 70, 255)); x = y = 10; rowh = 0
for k in prev:
    t = Image.open(OUT + k + '.png'); t.thumbnail((420, 300))
    if x + t.width > 1790: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(t, (x, y)); x += t.width + 10; rowh = max(rowh, t.height)
sheet.crop((0, 0, 1800, y + rowh + 10)).convert('RGB').save('/tmp/sp8/piece_ui_v2.jpg', quality=88)
print('新增 / 改字纸片完成')
