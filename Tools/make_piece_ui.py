"""棋子库（12-15）界面上的字：全部预先印在撕边纸片上（和封面 / 战役同一套 collage_kit），运行时不排字。
输出 Assets/_WarTable/Resources/Pieces/ui/<键>_<zh|en>.png，PieceLibrary 用 Resources.Load 取。
  role_<职业>     职业牌（象牙白纸、藏青字）
  act_<动作>      动作纸条（藏青纸烫金字）+ act_<动作>_hot（被看着：象牙白纸、墨字）
  name_<棋子>     名签（象牙白纸、藏青大字）
  st_<状态>       印章（暗朱红、斑驳）：已下单 / 打印中 / 已发货 / 未解锁 / 初始 / 铸造 / 订单
  step_<k>        生成步骤小签
  hdr             标题（直接用封面“棋子库”纸片 shard_era_*）
用法：python3 Tools/make_piece_ui.py"""
import json, os, shutil, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import collage_kit as ck

R = ck.R
OUT = R + 'Assets/_WarTable/Resources/Pieces/ui/'
F = R + 'ArtSource/Fonts/'
os.makedirs(OUT, exist_ok=True)
ZH_B = ImageFont.truetype(F + 'SourceHanSerifCN-Heavy.otf', 64)
ZH_S = ImageFont.truetype(F + 'SourceHanSerifCN-Bold.otf', 46)
EN_B = ImageFont.truetype(F + 'Cinzel.ttf', 54)
EN_S = ImageFont.truetype(F + 'Cinzel.ttf', 38)
for f in (EN_B, EN_S):
    try: f.set_variation_by_axes([900])
    except Exception: pass
INDIGO = (22, 30, 56)
OXBLOOD = (164, 46, 34)

ROLES = {'shield': ('盾兵', 'SHIELD'), 'spear': ('长枪', 'SPEAR'), 'ranged': ('射手', 'RANGED'),
         'cavalry': ('突击', 'ASSAULT'), 'heavy': ('重击', 'HEAVY'), 'support': ('支援', 'SUPPORT')}
ACTS = {'forge': ('生成新棋子', 'FORGE A PIECE'), 'import': ('导入订单', 'IMPORT ORDER'), 'back': ('返回', 'BACK'),
        'order': ('下单实体手办', 'ORDER FIGURE'), 'putback': ('放回', 'PUT BACK'), 'scan': ('模拟扫码', 'SIMULATE SCAN')}
STAMPS = {'ordered': ('已下单', 'ORDERED'), 'printing': ('打印中', 'PRINTING'), 'shipped': ('已发货', 'SHIPPED'),
          'locked': ('未解锁', 'LOCKED'), 'starter': ('初始', 'STARTER'), 'forged': ('铸造', 'FORGED'), 'order': ('订单', 'ORDER'),
          'new': ('新入库', 'NEW')}
STEPS = [('上传图片', 'UPLOAD'), ('生成模型', 'SCULPT'), ('减面', 'RETOPO'), ('写实涂装', 'PAINT'),
         ('绑骨', 'RIG'), ('套动作', 'ANIMATE'), ('质检', 'INSPECT'), ('入库', 'SHELVE')]
TIPS = {'scan_tip': ('把礼盒上的二维码对准视线', 'HOLD THE BOX CODE IN VIEW'),
        'forge_tip': ('演示：用预先生成好的结果回放', 'DEMO: REPLAYING A PRE-MADE RESULT')}

# 现有 18 个战锤风兵种 + 试产 12 个（piece_roster.json）
LOC = {}
for line in open(R + 'Assets/_WarTable/Runtime/Loc.cs', encoding='utf-8'):
    s = line.strip()
    if s.startswith('["troop.') and '=' in s:
        key = s.split('"')[1][6:]
        parts = s.split('"')
        LOC[key] = (parts[3], parts[5])
NAMES = {k: v for k, v in LOC.items() if k[:3] in ('kd_', 'cl_')}
roster = json.load(open(R + 'Tools/stylized_pipeline/piece_roster.json', encoding='utf-8'))['pieces']
for k, v in roster.items():
    NAMES[k] = (v['name_zh'], v['name_en'])


def save(im, key, lang):
    im.save(OUT + f'{key}_{lang}.png')


def chip(text, font, color, ink, padx=26, pad=10, cut='l', flip=False, h=None):
    return ck.chip(text, font, color=color, ink=ink, padx=padx, pad=pad, cut=cut, flip=flip, h=h)


def stamp(text, font, seed):
    d0 = ImageDraw.Draw(Image.new('L', (8, 8))); bb = d0.textbbox((0, 0), text, font=font)
    tw, th = bb[2] - bb[0], bb[3] - bb[1]
    W, H = tw + 70, th + 56
    m = Image.new('L', (W, H), 0); d = ImageDraw.Draw(m)
    d.rounded_rectangle((6, 6, W - 7, H - 7), radius=10, outline=255, width=6)
    d.rounded_rectangle((15, 15, W - 16, H - 16), radius=6, outline=255, width=2)
    d.text((W / 2, H / 2), text, font=font, fill=255, anchor='mm')
    a = np.asarray(m, np.float32) / 255
    rng = np.random.default_rng(seed)
    noise = np.asarray(Image.fromarray((rng.random((H // 4 + 2, W // 4 + 2)) * 255).astype(np.uint8)).resize((W, H), Image.BICUBIC), np.float32) / 255
    fine = rng.random((H, W)).astype(np.float32)
    a = a * np.clip((noise - 0.05) * 4.0, 0.62, 1) * np.where(fine < 0.03, 0.45, 1.0)
    out = np.zeros((H, W, 4), np.float32); out[..., :3] = OXBLOOD; out[..., 3] = a * 235
    return Image.fromarray(out.astype(np.uint8)).rotate(-4 if seed % 2 else 3, resample=Image.BICUBIC, expand=True)


sizes = {}
def rec(key, lang, im):
    save(im, key, lang); sizes[f'{key}_{lang}'] = [im.width, im.height]

for k, (zh, en) in ROLES.items():
    rec(f'role_{k}', 'zh', chip(zh, ZH_S, ck.IVORY, INDIGO, padx=22, cut='r'))
    rec(f'role_{k}', 'en', chip(en, EN_S, ck.IVORY, INDIGO, padx=22, cut='r'))
for i, (k, (zh, en)) in enumerate(ACTS.items()):
    for lang, t, f in (('zh', zh, ZH_B), ('en', en, EN_B)):
        rec(f'act_{k}', lang, chip(t, f, INDIGO, ck.GOLD, flip=bool(i % 2)))
        rec(f'act_{k}_hot', lang, chip(t, f, ck.IVORY, ck.INK, flip=bool(i % 2)))
for i, (k, (zh, en)) in enumerate(NAMES.items()):
    rec(f'name_{k}', 'zh', chip(zh, ZH_B, ck.IVORY, INDIGO, padx=30, flip=bool(i % 2)))
    rec(f'name_{k}', 'en', chip(en.upper(), EN_B, ck.IVORY, INDIGO, padx=30, flip=bool(i % 2)))
for i, (k, (zh, en)) in enumerate(STAMPS.items()):
    rec(f'st_{k}', 'zh', stamp(zh, ZH_B, 10 + i))
    rec(f'st_{k}', 'en', stamp(en, EN_B, 30 + i))
for i, (zh, en) in enumerate(STEPS):
    rec(f'step_{i}', 'zh', chip(f'{i + 1}  {zh}', ZH_S, ck.IVORY, INDIGO, padx=18, cut='r', flip=bool(i % 2)))
    rec(f'step_{i}', 'en', chip(f'{i + 1}  {en}', EN_S, ck.IVORY, INDIGO, padx=18, cut='r', flip=bool(i % 2)))
for k, (zh, en) in TIPS.items():
    rec(k, 'zh', chip(zh, ZH_S, ck.IVORY, INDIGO, padx=24))
    rec(k, 'en', chip(en, EN_S, ck.IVORY, INDIGO, padx=24))
for lang in ('zh', 'en'):
    src = R + f'ArtSource/Cover/v6/alpha/shard_era_{lang}.png'
    shutil.copy(src, OUT + f'hdr_{lang}.png'); im = Image.open(src); sizes[f'hdr_{lang}'] = [im.width, im.height]
# 空白纸条：订单号（手写数字，运行时现拼）垫在上面
for lang in ('zh', 'en'):
    rec('slip', lang, chip('\u3000' * 6, ZH_S, ck.IVORY, INDIGO, padx=26, cut='r', h=92))
json.dump(sizes, open(OUT + 'sizes.json', 'w'), indent=0)

# 预览
keys = sorted(k for k in sizes if k.endswith('_zh'))[:60]
sheet = Image.new('RGBA', (2400, 2200), (70, 70, 70, 255)); x = y = 10; rowh = 0
for k in keys:
    im = Image.open(OUT + k + '.png'); im.thumbnail((380, 160))
    if x + im.width > 2390: x = 10; y += rowh + 10; rowh = 0
    sheet.alpha_composite(im, (x, y)); x += im.width + 10; rowh = max(rowh, im.height)
sheet.crop((0, 0, 2400, y + rowh + 10)).convert('RGB').save('/tmp/sp2/piece_ui.jpg', quality=88)
print('piece ui', len(sizes))
