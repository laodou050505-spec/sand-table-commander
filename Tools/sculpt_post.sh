#!/bin/bash
# 棋子展示雕塑：P2 贴图下载完之后的收尾（12-16）。用法：bash Tools/sculpt_post.sh Sculpt_vd_spear [Sculpt_...]
#   1. p2_finalize.py   体素修复成封闭网格（final/lod0.fbx，3 万面）
#   2. sculpt_hd.py dump → sculpt_atlas.py → sculpt_hd.py build   重展贴图坐标、从 Tripo 原图重烘成一张 2048
#   3. sculpt_pbr.py    底色 / 金属度·遮蔽·光滑度 / 法线 / 自发光 → Assets/_WarTable/Art/Models/P2/<名称>/
# 之后在 Unity 里 SculptBuilder.Build("<id>")，SculptShots.Run("<id>") 拍自查图。
cd "$(dirname "$0")/.." || exit 1
B=/Applications/Blender.app/Contents/MacOS/Blender
for n in "$@"; do
  echo "== $n"
  if [ ! -f "ArtSource/ModelsP2/$n/model.glb" ]; then echo "  还没有贴图模型，跳过"; continue; fi
  r=$(python3 -I Tools/p2_finalize.py "$n" | tail -1); echo "  $r"
  grep -q '"pass": true' "ArtSource/ModelsP2/$n/final/report.json" 2>/dev/null || { echo "  收尾不合格，停"; continue; }
  case "$r" in *already-final*) ;; *) rm -f "ArtSource/ModelsP2/$n/final/lod0_olduv.fbx" ;; esac   # 刚重新收尾：新出的 lod0 才是旧坐标版
  $B -b -P Tools/sculpt_hd.py -- dump "$n" 2>&1 | grep "网格"
  python3 Tools/sculpt_atlas.py "$n" | grep -v "^→"
  $B -b -P Tools/sculpt_hd.py -- build "$n" 2>&1 | grep "saved raw\|Error"
  python3 Tools/sculpt_pbr.py "$n" /tmp/sp8/prev | grep "提亮\|分区\|金属度"
done
