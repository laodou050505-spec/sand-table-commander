"""
战锤微缩写实地图 + 边缘建筑 + 主力兵种数据源一键切换器（GPT 快照 <-> Midjourney 快照）：
  python3 Tools/stylized_pipeline/switch_grim_source.py save-mj   # 将当前 MJ 版贴图/P2模型/兵种FBX/烘焙保存至 ArtSource/GrimMJ/applied_snapshot/
  python3 Tools/stylized_pipeline/switch_grim_source.py gpt       # 从 ArtSource/Grim_GPT_Snapshot/ 瞬间切回 GPT 版资产
  python3 Tools/stylized_pipeline/switch_grim_source.py mj        # 从 ArtSource/GrimMJ/applied_snapshot/ 瞬间切到 MJ 版资产
  python3 Tools/stylized_pipeline/switch_grim_source.py status    # 查看两套快照是否存在与数量
说明：切换后可在 Unity 中运行 WarTable.EditorTools.GrimDioramaOverhaul.ApplyAll（或 Leadership1209.Run）重建预制体生效。
"""
import argparse
import pathlib
import shutil
import sys

PROJ = pathlib.Path(__file__).resolve().parents[2]
GPT_SNAP = PROJ / "ArtSource" / "Grim_GPT_Snapshot"
MJ_SNAP = PROJ / "ArtSource" / "GrimMJ" / "applied_snapshot"

TEX_FILES = [
    ("Textures/grass_turf.png", "Assets/_WarTable/Art/Textures/grass_turf.png"),
    ("Textures/dry_turf.png", "Assets/_WarTable/Art/Textures/dry_turf.png"),
    ("Textures/dirt_path.png", "Assets/_WarTable/Art/Textures/dirt_path.png"),
    ("Textures/rock_face.png", "Assets/_WarTable/Art/Textures/rock_face.png"),
    ("Textures/river_bed.png", "Assets/_WarTable/Art/Textures/river_bed.png"),
    ("Textures/Grim/grim_castle_wall.png", "Assets/_WarTable/Art/Textures/Grim/grim_castle_wall.png"),
    ("Textures/Grim/grim_dressed_stone.png", "Assets/_WarTable/Art/Textures/Grim/grim_dressed_stone.png"),
    ("Generated/BoardLight.png", "Assets/_WarTable/Art/Generated/BoardLight.png"),
]

P2_MODELS = (
    "Kingdom_Gatehouse",
    "Clan_Stronghold",
    "Windmill",
    "Bush_A",
    "Tree_Pine_A",
    "Tree_Oak_A",
    "Watchtower_Ruin",
    "Chapel",
    "Ruined_Arch",
    "KnightStatue_Brazier",
    "Bridge_Stone",
    "Cottage_B",
    "Wagon_Supply",
    "Market_Stall",
    "Imperial_SteamTank",
)

TROOPS = (
    "kd_footman",
    "kd_spearman",
    "kd_archer",
    "kd_knight",
    "kd_swordsman",
    "kd_guard",
    "cl_warrior",
    "cl_pikeman",
    "cl_hunter",
    "cl_wolfrider",
    "cl_berserker",
    "cl_guardian",
)


def _copy_dir_no_meta(src_dir: pathlib.Path, dst_dir: pathlib.Path):
    """按文件覆盖目录内容并保留目标目录中 Unity 原有 .meta，避免 GUID 丢失。"""
    dst_dir.mkdir(parents=True, exist_ok=True)
    for item in src_dir.iterdir():
        if item.is_file() and not item.name.endswith(".meta"):
            shutil.copy2(item, dst_dir / item.name)


def save_snapshot(dst_root: pathlib.Path, label: str):
    """将当前 Unity 工程中的贴图、14 件 P2 模型、12 主力兵种和烘焙图保存进指定快照目录。"""
    for snap_rel, proj_rel in TEX_FILES:
        src = PROJ / proj_rel
        dst = dst_root / snap_rel
        if src.exists():
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
    for name in P2_MODELS:
        src_dir = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "P2" / name
        dst_dir = dst_root / "P2" / name
        if src_dir.exists():
            if dst_dir.exists():
                shutil.rmtree(dst_dir)
            shutil.copytree(src_dir, dst_dir)
    troops_root = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops"
    for t in TROOPS:
        fbx = troops_root / f"{t}.fbx"
        tex_dir = troops_root / f"{t}_tex"
        dst_troops = dst_root / "Troops"
        dst_troops.mkdir(parents=True, exist_ok=True)
        if fbx.exists():
            shutil.copy2(fbx, dst_troops / f"{t}.fbx")
        if tex_dir.exists():
            dst_tex = dst_troops / f"{t}_tex"
            if dst_tex.exists():
                shutil.rmtree(dst_tex)
            shutil.copytree(tex_dir, dst_tex)
    print(f"[快照保存] 已将当前工程地图、{len(P2_MODELS)} 件模型与 {len(TROOPS)} 兵种保存为 {label} 快照 -> {dst_root.relative_to(PROJ)}")


def restore_snapshot(src_root: pathlib.Path, label: str):
    """从指定快照目录恢复贴图、P2 模型、兵种与烘焙图到 Unity 工程。"""
    if not src_root.exists():
        print(f"[错误] 找不到 {label} 快照目录: {src_root}", file=sys.stderr)
        sys.exit(2)
    restored_tex = 0
    for snap_rel, proj_rel in TEX_FILES:
        src = src_root / snap_rel
        dst = PROJ / proj_rel
        if src.exists():
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
            restored_tex += 1
    restored_p2 = 0
    for name in P2_MODELS:
        src_dir = src_root / "P2" / name
        dst_dir = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "P2" / name
        if src_dir.exists():
            _copy_dir_no_meta(src_dir, dst_dir)
            restored_p2 += 1
    restored_troops = 0
    troops_root = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops"
    for t in TROOPS:
        src_fbx = src_root / "Troops" / f"{t}.fbx"
        src_tex = src_root / "Troops" / f"{t}_tex"
        if src_fbx.exists():
            shutil.copy2(src_fbx, troops_root / f"{t}.fbx")
            restored_troops += 1
        if src_tex.exists():
            _copy_dir_no_meta(src_tex, troops_root / f"{t}_tex")
    print(f"[切换完成] 已切回 {label} 版本（贴图/烘焙 {restored_tex} 项，P2 模型 {restored_p2} 组，兵种 {restored_troops} 位）。")
    print("请在 Unity 执行 GrimDioramaOverhaul.ApplyAll（或 Leadership1209.Run）使新贴图与预制体生效。")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("action", choices=["save-mj", "gpt", "mj", "status"])
    args = ap.parse_args()
    if args.action == "status":
        for name, root in (("GPT 快照", GPT_SNAP), ("MJ 快照 ", MJ_SNAP)):
            p2_n = len(list((root / "P2").iterdir())) if (root / "P2").exists() else 0
            tr_n = len(list((root / "Troops").glob("*.fbx"))) if (root / "Troops").exists() else 0
            print(f"{name} ({root.relative_to(PROJ)}): exists={root.exists()} P2={p2_n}/{len(P2_MODELS)} Troops={tr_n}/{len(TROOPS)}")
        return
    if args.action == "save-mj":
        save_snapshot(MJ_SNAP, "Midjourney")
    elif args.action == "gpt":
        restore_snapshot(GPT_SNAP, "GPT")
    elif args.action == "mj":
        restore_snapshot(MJ_SNAP, "Midjourney")


if __name__ == "__main__":
    main()
