"""
Blender 自动化后处理、骨骼规整、动作重定向、挂点生成与 FBX 导出脚本：
  - 将 Tripo 生成的 P2 + 智能UV + Mixamo 自动绑骨模型转化为可直接替换进 Unity 的资产；
  - 从原版备份模型提取完整 50 段战斗动作并等比重定向到新 Q 版 3.8~4.5 头身骨架；
  - 同时整合 Tripo animate_retarget 返回的预设动作集；
  - 自动生成武器握持挂点（GripR / GripL / ShieldL）并导出 LOD0 / LOD1 与清晰贴图；
  - 自动规整武器（柄心归零、刃指 +Y）与城堡（匹配原 Watchtower_Ruin 包围盒生成 LOD0..3 + albedo）。

用法：
  /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/stylized_pipeline/blender_assemble.py -- [all|名称...]
"""
import math
import pathlib
import shutil
import sys
import bpy
import bmesh
from mathutils import Euler, Matrix, Vector

PROJ = pathlib.Path(__file__).resolve().parents[2]
SLICE_MODELS = PROJ / "ArtSource" / "StylizedCartoon" / "models"
AUTUMN_MODELS = PROJ / "ArtSource" / "StylizedCartoon" / "autumn_scene" / "models"
GRIM_MODELS = PROJ / "ArtSource" / "Grim" / "models"   # 12-08 战锤写实微缩重生成（generate_grim_assets.py）
GRIM_MJ_MODELS = PROJ / "ArtSource" / "GrimMJ" / "models"   # 12-11 Midjourney 版战锤写实地图与边缘建筑（generate_grim_mj_assets.py）
GRIM_CHARS = PROJ / "ArtSource" / "Grim" / "chars" / "models"   # 12-08 战锤写实 18 兵种（generate_grim_roster.py）
GRIM_MJ_CHARS = PROJ / "ArtSource" / "GrimMJ" / "chars" / "models"   # 12-11 Midjourney 版主力兵种（generate_grim_mj_assets.py）
# 实机里部分 Tripo Smart UV 烘焙输出整体偏暗（p50 仅为参考图 0.44~0.59x），在装配时做一次线性光提亮以保留战锤明暗细节。
GRIM_ALBEDO_LIFT = {"Windmill": 1.55}
GRIM_MJ_ALBEDO_LIFT = {
    "Windmill": 1.55,
    "Bush_A": 1.85,
    "Clan_Stronghold": 1.45,
    "Kingdom_Gatehouse": 1.35,
    "Tree_Pine_A": 1.25,
    "Tree_Oak_A": 1.25,
}
PIECES_MODELS = PROJ / "ArtSource" / "Pieces" / "models"   # 12-15 棋子库机甲棋子（piece_batch.py）
# 棋子 id 后缀（职业）→ 借动作的现有兵种（这些 FBX 里都有整套 50 段动作）
PIECE_ANIM_DONOR = {"shield": "kd_guard", "spear": "kd_halberdier", "archer": "kd_archer", "rider": "kd_knight", "heavy": "kd_hammer", "banner": "kd_footman"}
BACKUP_DIR = PROJ / "ArtSource" / "StylizedCartoon" / "backup_orig"
TROOPS_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops"
PROPS_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "props"
P2_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "P2"

AUTUMN_BUILDINGS = (
    "KnightStatue_Brazier",
    "Bridge_Stone",
    "Tree_Oak_A",
    "Tree_Pine_A",
    "Cottage_B",
    "Chapel",
    "Rock_A",
    "Kingdom_Gatehouse",
    "Clan_Stronghold",
    "Ruined_Arch",
    "Windmill",
    "Cliff_Cluster",
)

# 将不同绑骨版本或 Tripo Mixamo 骨名统一映射为标准 mixamorig:* 骨名
BONE_ALIAS = {
    "hips": "mixamorig:Hips",
    "pelvis": "mixamorig:Hips",
    "spine": "mixamorig:Spine",
    "spine01": "mixamorig:Spine",
    "spine1": "mixamorig:Spine1",
    "spine02": "mixamorig:Spine1",
    "spine2": "mixamorig:Spine2",
    "chest": "mixamorig:Spine2",
    "neck": "mixamorig:Neck",
    "head": "mixamorig:Head",
    "leftshoulder": "mixamorig:LeftShoulder",
    "clavicle_l": "mixamorig:LeftShoulder",
    "leftarm": "mixamorig:LeftArm",
    "upperarm_l": "mixamorig:LeftArm",
    "leftforearm": "mixamorig:LeftForeArm",
    "lowerarm_l": "mixamorig:LeftForeArm",
    "lefthand": "mixamorig:LeftHand",
    "hand_l": "mixamorig:LeftHand",
    "rightshoulder": "mixamorig:RightShoulder",
    "clavicle_r": "mixamorig:RightShoulder",
    "rightarm": "mixamorig:RightArm",
    "upperarm_r": "mixamorig:RightArm",
    "rightforearm": "mixamorig:RightForeArm",
    "lowerarm_r": "mixamorig:RightForeArm",
    "righthand": "mixamorig:RightHand",
    "hand_r": "mixamorig:RightHand",
    "leftupleg": "mixamorig:LeftUpLeg",
    "thigh_l": "mixamorig:LeftUpLeg",
    "leftleg": "mixamorig:LeftLeg",
    "calf_l": "mixamorig:LeftLeg",
    "leftfoot": "mixamorig:LeftFoot",
    "foot_l": "mixamorig:LeftFoot",
    "lefttoebase": "mixamorig:LeftToeBase",
    "toe_l": "mixamorig:LeftToeBase",
    "rightupleg": "mixamorig:RightUpLeg",
    "thigh_r": "mixamorig:RightUpLeg",
    "rightleg": "mixamorig:RightLeg",
    "calf_r": "mixamorig:RightLeg",
    "rightfoot": "mixamorig:RightFoot",
    "foot_r": "mixamorig:RightFoot",
    "righttoebase": "mixamorig:RightToeBase",
    "toe_r": "mixamorig:RightToeBase",
}

PROP_TARGETS = {
    "arming_sword": {"length": 1.24, "grip_ratio": 0.11},
    "clan_axe": {"length": 1.11, "grip_ratio": 0.11},
}


def ensure_backup(src_path: pathlib.Path, rel_key: str) -> pathlib.Path:
    dst = BACKUP_DIR / rel_key
    if not dst.exists() and src_path.exists():
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(src_path, dst)
    return dst if dst.exists() else src_path


def smart_import(filepath: pathlib.Path):
    """按文件头字节流自动识别 Kaydara FBX 或 glTF 格式并调用对应 Blender 导入器。"""
    hdr = filepath.read_bytes()[:16]
    if hdr.startswith(b"Kaydara"):
        bpy.ops.import_scene.fbx(filepath=str(filepath))
    else:
        bpy.ops.import_scene.gltf(filepath=str(filepath))


def get_action_fcurve_collections(act):
    """兼容 Blender 5.2 Slotted Action API 与旧版 Action API，返回包含 fcurves 的集合列表。"""
    if hasattr(act, "fcurves"):
        return [act.fcurves]
    cols = []
    for layer in getattr(act, "layers", ()):
        for strip in getattr(layer, "strips", ()):
            for cb in getattr(strip, "channelbags", ()):
                if hasattr(cb, "fcurves"):
                    cols.append(cb.fcurves)
    return cols


def drop_debris(objs, min_faces=24):
    """按顶点空间位置计算连通块并清理极小悬浮碎面。"""
    removed = 0
    for o in objs:
        if o.type != "MESH" or not o.data.polygons:
            continue
        bm = bmesh.new()
        bm.from_mesh(o.data)
        parent = {}

        def find(k):
            while parent.setdefault(k, k) != k:
                parent[k] = parent[parent[k]]
                k = parent[k]
            return k

        def vkey(v):
            return (round(v.co.x, 4), round(v.co.y, 4), round(v.co.z, 4))

        for f in bm.faces:
            ks = [find(vkey(v)) for v in f.verts]
            for k in ks[1:]:
                parent[find(k)] = find(ks[0])

        sizes = {}
        for f in bm.faces:
            r = find(vkey(f.verts[0]))
            sizes[r] = sizes.get(r, 0) + 1

        kill = [f for f in bm.faces if sizes[find(vkey(f.verts[0]))] < min_faces]
        if kill and len(kill) < len(bm.faces) * 0.8:
            verts = {v for f in kill for v in f.verts}
            bmesh.ops.delete(bm, geom=list(verts), context="VERTS")
            removed += len(kill)
            bm.to_mesh(o.data)
            o.data.update()
        bm.free()
    return removed


def save_first_texture(objs, out_path: pathlib.Path, max_dim=1024):
    """从材质 Principled BSDF Base Color 槽位优先提取漫反射贴图，缩放到安全分辨率并保存为 PNG。"""
    skip_kw = ("norm", "rough", "metal", "ao", "orm", "emissive", "height", "spec", "opacity")
    base_imgs = []
    fallback_imgs = []

    for o in objs:
        for mat in (o.data.materials or []):
            nt = getattr(mat, "node_tree", None) if mat else None
            if not nt:
                continue
            # 1. 回溯 Principled BSDF 的 Base Color 输入端（或直连 Base Color 端口）
            for node in nt.nodes:
                if node.type == "BSDF_PRINCIPLED":
                    base_in = node.inputs.get("Base Color")
                    if base_in and base_in.is_linked:
                        stack = [lnk.from_node for lnk in base_in.links if lnk.from_node]
                        visited = set()
                        while stack:
                            cur = stack.pop()
                            if cur in visited:
                                continue
                            visited.add(cur)
                            if cur.type == "TEX_IMAGE" and cur.image and cur.image.size[0] > 0:
                                base_imgs.append(cur.image)
                            for inp in cur.inputs:
                                if inp.is_linked:
                                    stack.extend(lnk.from_node for lnk in inp.links if lnk.from_node)
                elif node.type == "TEX_IMAGE" and node.image and node.image.size[0] > 0:
                    if any(lnk.to_socket and lnk.to_socket.name == "Base Color" for out in node.outputs for lnk in out.links):
                        base_imgs.append(node.image)
                    elif not any(k in node.image.name.lower() for k in skip_kw):
                        fallback_imgs.append(node.image)

    imgs = base_imgs or fallback_imgs
    if not imgs:
        for im in bpy.data.images:
            if im.size[0] > 0 and not any(k in im.name.lower() for k in skip_kw):
                imgs.append(im)
                break
    if not imgs:
        return None
    img = imgs[0]
    try:
        if not img.colorspace_settings.name:
            img.colorspace_settings.name = "sRGB"
    except Exception:
        pass
    if max(img.size) > max_dim:
        scale = max_dim / float(max(img.size))
        img.scale(max(64, int(img.size[0] * scale)), max(64, int(img.size[1] * scale)))
    out_path.parent.mkdir(parents=True, exist_ok=True)
    img.filepath_raw = str(out_path)
    img.file_format = "PNG"
    img.save()
    return out_path


def normalize_mixamo_armature(arm_obj):
    """将 Tripo 自动绑出的骨名统一规整为 Root + mixamorig:* 标准 23 骨命名，同时补全 Root 根骨。"""
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_obj.data.edit_bones
    for b in list(eb):
        raw = b.name.lower()
        clean = raw.split(":")[-1].replace(".", "").replace(" ", "")
        if clean in BONE_ALIAS:
            target = BONE_ALIAS[clean]
            if b.name != target and target not in eb:
                b.name = target
        elif not b.name.startswith("mixamorig:") and b.name != "Root":
            # 处理如 MixamoRib/mixamorig9 等前缀
            for ak, av in BONE_ALIAS.items():
                if clean.endswith(ak) and av not in eb:
                    b.name = av
                    break

    hips = eb.get("mixamorig:Hips")
    if "Root" not in eb and hips:
        root_b = eb.new("Root")
        root_b.head = Vector((0.0, 0.0, 0.0))
        root_b.tail = Vector((0.0, -0.5, 0.0))
        hips.parent = root_b
    elif "Root" in eb and hips and hips.parent != eb["Root"]:
        hips.parent = eb["Root"]

    bpy.ops.object.mode_set(mode="OBJECT")

    # 同样清理顶点组（Vertex Groups）名称，保证蒙皮与骨骼名称精确一致
    for o in bpy.data.objects:
        if o.type != "MESH":
            continue
        for vg in o.vertex_groups:
            clean = vg.name.lower().split(":")[-1].replace(".", "").replace(" ", "")
            if clean in BONE_ALIAS and vg.name != BONE_ALIAS[clean]:
                vg.name = BONE_ALIAS[clean]


def create_hand_grips(arm_obj):
    """在标准左右手骨下创建 GripR / GripL / ShieldL 空物体（复刻原版朝向与局部偏移规则）。"""
    for gn in ("GripR", "GripL", "ShieldL"):
        old = bpy.data.objects.get(gn)
        if old:
            bpy.data.objects.remove(old, do_unlink=True)

    # 复刻原版验证好的局部挂点相对偏置（单位米/码级对齐手掌心）
    specs = [
        ("GripR", "mixamorig:RightHand", Vector((0.002, -0.055, 0.0)), Euler((-math.pi, 0.0, 1.516), "XYZ")),
        ("GripL", "mixamorig:LeftHand", Vector((0.004, -0.055, 0.0)), Euler((0.0, 0.0, 1.438), "XYZ")),
        ("ShieldL", "mixamorig:LeftHand", Vector((-0.002, -0.085, -0.025)), Euler((math.pi * 0.5, 0.0, -1.704), "XYZ")),
    ]
    for name, bone_name, loc, rot in specs:
        if bone_name not in arm_obj.data.bones:
            continue
        empty = bpy.data.objects.new(name, None)
        empty.empty_display_size = 0.08
        bpy.context.collection.objects.link(empty)
        empty.parent = arm_obj
        empty.parent_type = "BONE"
        empty.parent_bone = bone_name
        # Blender 中 BONE 父级坐标原点在骨骼 tail；设到接近手掌中央的位置
        b = arm_obj.data.bones[bone_name]
        blen = max(0.02, (b.tail_local - b.head_local).length)
        empty.location = Vector((loc.x, -blen * 0.45, loc.z))
        empty.rotation_euler = rot


def retarget_actions_from_fbx(src_fbx: pathlib.Path, dst_arm, new_hips_z: float, old_hips_z: float = 1.161):
    """
    从原版已对齐的 FBX 中读取全套 50 段动作，并按新 Q 版躯干高度比值缩放 Hips 位移曲线，
    精确粘贴到新骨架上，实现新旧武器战斗动画无缝零错位兼容。
    """
    prev_objs = set(bpy.data.objects)
    prev_acts = set(bpy.data.actions)
    bpy.ops.import_scene.fbx(filepath=str(src_fbx))
    imp_objs = set(bpy.data.objects) - prev_objs
    imp_acts = set(bpy.data.actions) - prev_acts

    src_arm = next((o for o in imp_objs if o.type == "ARMATURE"), None)
    if src_arm and "mixamorig:Hips" in src_arm.data.bones:
        # 使用 Rest Pose 的 head_local.z，避免受默认激活帧动画位移影响
        old_hips_z = src_arm.data.bones["mixamorig:Hips"].head_local.z * src_arm.scale.z
    k_hips = new_hips_z / max(0.1, old_hips_z)

    # 删除导入源的模型/骨架物体，只保留纯净动作数据
    for o in list(imp_objs):
        bpy.data.objects.remove(o, do_unlink=True)

    valid_bones = {b.name for b in dst_arm.data.bones}
    kept_actions = []
    for act in list(imp_acts):
        # 剔除与当前骨架无关的曲线，仅保留合法骨骼曲线并对 Hips 位移按高度比例缩齐
        fcs_list = get_action_fcurve_collections(act)
        for fcs in fcs_list:
            for fc in list(fcs):
                dp = fc.data_path
                if not dp.startswith('pose.bones["'):
                    continue
                bname = dp.split('pose.bones["', 1)[1].split('"]', 1)[0]
                if bname not in valid_bones:
                    fcs.remove(fc)
                    continue
                if bname == "mixamorig:Hips" and dp.endswith(".location"):
                    for kp in fc.keyframe_points:
                        kp.co.y *= k_hips
                        kp.handle_left.y *= k_hips
                        kp.handle_right.y *= k_hips
        total_curves = sum(len(fcs) for fcs in get_action_fcurve_collections(act))
        if total_curves > 0:
            kept_actions.append(act)
        else:
            bpy.data.actions.remove(act)
    return kept_actions


def append_tripo_retarget_actions(anim_glb: pathlib.Path, dst_arm, hips_scale: float = 1.0):
    """将 Tripo animate_retarget 导出的预设动作也整合入同一动作集（命名 Tripo_*），并按角色缩放比例同步位移。"""
    if not anim_glb.exists():
        return []
    prev_objs = set(bpy.data.objects)
    prev_acts = set(bpy.data.actions)
    smart_import(anim_glb)
    imp_objs = set(bpy.data.objects) - prev_objs
    imp_acts = set(bpy.data.actions) - prev_acts
    for o in list(imp_objs):
        bpy.data.objects.remove(o, do_unlink=True)

    valid_bones = {b.name for b in dst_arm.data.bones}
    added = []
    for idx, act in enumerate(imp_acts):
        clean_name = act.name.split("|")[-1].split(":")[-1].strip() or f"Action_{idx}"
        act.name = f"Armature|Tripo_{clean_name}"
        fcs_list = get_action_fcurve_collections(act)
        for fcs in fcs_list:
            for fc in list(fcs):
                dp = fc.data_path
                if not dp.startswith('pose.bones["'):
                    continue
                raw_b = dp.split('pose.bones["', 1)[1].split('"]', 1)[0]
                clean_b = raw_b.lower().split(":")[-1].replace(".", "").replace(" ", "")
                mapped = BONE_ALIAS.get(clean_b, raw_b)
                if mapped != raw_b:
                    fc.data_path = dp.replace(f'pose.bones["{raw_b}"]', f'pose.bones["{mapped}"]')
                    raw_b = mapped
                if raw_b not in valid_bones:
                    fcs.remove(fc)
                    continue
                if raw_b == "mixamorig:Hips" and fc.data_path.endswith(".location") and abs(hips_scale - 1.0) > 1e-4:
                    for kp in fc.keyframe_points:
                        kp.co.y *= hips_scale
                        kp.handle_left.y *= hips_scale
                        kp.handle_right.y *= hips_scale
        total_curves = sum(len(fcs) for fcs in get_action_fcurve_collections(act))
        if total_curves > 0:
            added.append(act)
        else:
            bpy.data.actions.remove(act)
    return added


def process_character(name: str, anim_src: pathlib.Path = None):
    folder = SLICE_MODELS / name
    rig_glb = folder / "rig.glb"
    if not rig_glb.exists():
        rig_glb = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not rig_glb.exists():
        print(f"[{name}] 缺少 rig.glb / model.glb，跳过")
        return

    fbx_out = TROOPS_DIR / f"{name}.fbx"
    # 12-15 棋子库：新棋子没有原版备份，动作从同职业的现有兵种 FBX（anim_src）重定向
    orig_fbx = anim_src if anim_src else ensure_backup(fbx_out, f"troops/{name}.fbx")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    smart_import(rig_glb)

    # 清除导入伴随的灯光/相机/孤立 Icosphere
    for o in list(bpy.data.objects):
        if o.type in ("LIGHT", "CAMERA") or (o.type == "MESH" and o.name.startswith("Icosphere") and o.parent is None):
            bpy.data.objects.remove(o, do_unlink=True)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes or not arm:
        raise RuntimeError(f"[{name}] 导入模型缺少骨架或网格 (arm={arm}, meshes={len(meshes)})")

    removed = drop_debris(meshes, min_faces=20)
    print(f"[{name}] 清理碎片面数: {removed}")

    # 把贴图直接保存到 Assets 贴图目录
    tex_dir = TROOPS_DIR / f"{name}_tex"
    if tex_dir.exists():
        for old_f in tex_dir.glob("*.png"):
            old_f.unlink()
    tex_path = save_first_texture(meshes, tex_dir / "Color_stylized.png", max_dim=1024)

    # 归一旋转与尺度：先烘焙变换再把角色站直在 +Z 向上、面朝 -Y、脚底贴 Z=0、总高约 2.18 码
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    # 测算网格包围盒高度并缩放到 ~2.18 码（对齐原版沙盘比例）
    all_pts = [m.matrix_world @ v.co for m in meshes for v in m.data.vertices]
    min_z = min(p.z for p in all_pts)
    max_z = max(p.z for p in all_pts)
    cur_h = max(0.01, max_z - min_z)
    target_h = 2.18
    sc = target_h / cur_h

    # 注意：严格保持 Tripo 导入的原始 Rest Pose 朝向（正面朝 +X，左手 +Y，右手 -Y），与原版骨架 100% 同构
    arm.scale = (sc, sc, sc)
    bpy.context.view_layer.update()
    all_pts2 = [m.matrix_world @ v.co for m in meshes for v in m.data.vertices]
    cx = (min(p.x for p in all_pts2) + max(p.x for p in all_pts2)) * 0.5
    cy = (min(p.y for p in all_pts2) + max(p.y for p in all_pts2)) * 0.5
    min_z2 = min(p.z for p in all_pts2)
    arm.location = Vector((-cx, -cy, -min_z2))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    normalize_mixamo_armature(arm)
    create_hand_grips(arm)

    new_hips_z = arm.data.bones["mixamorig:Hips"].head_local.z if "mixamorig:Hips" in arm.data.bones else 1.05

    # 清空 glb 自带临时未命名空动作
    for a in list(bpy.data.actions):
        if not a.users:
            bpy.data.actions.remove(a)

    acts_orig = retarget_actions_from_fbx(orig_fbx, arm, new_hips_z) if orig_fbx.exists() else []
    acts_tripo = append_tripo_retarget_actions(folder / "anim_tripo.glb", arm, hips_scale=sc)

    # 全体绑定完动作与挂点后，整体刚体绕 Z 转 +90°（使 Tripo 正面 +X 严格转向 Blender +Y / Unity +Z，兼容全军阵型朝向与 55 段动作）
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for m in meshes:
        m.select_set(True)
    for gn in ("GripR", "GripL", "ShieldL"):
        g = bpy.data.objects.get(gn)
        if g:
            g.select_set(True)
    bpy.context.view_layer.objects.active = arm
    arm.rotation_euler.z += math.pi * 0.5
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    # 强制保留所有动作引用并绑定第一个 slot（适配 Blender 5.2 Slotted Action）
    for a in acts_orig + acts_tripo:
        a.use_fake_user = True
    if not arm.animation_data:
        arm.animation_data_create()
    if acts_orig:
        arm.animation_data.action = acts_orig[0]
        if hasattr(arm.animation_data, "action_slot") and getattr(acts_orig[0], "slots", None):
            arm.animation_data.action_slot = acts_orig[0].slots[0]

    # 平滑着色
    for m in meshes:
        bpy.ops.object.select_all(action="DESELECT")
        m.select_set(True)
        bpy.context.view_layer.objects.active = m
        try:
            bpy.ops.object.shade_auto_smooth(angle=0.85)
        except Exception:
            bpy.ops.object.shade_smooth()

    # 导出 LOD0（含全部动作）
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for m in meshes:
        m.select_set(True)
    for gn in ("GripR", "GripL", "ShieldL"):
        g = bpy.data.objects.get(gn)
        if g:
            g.select_set(True)
    bpy.context.view_layer.objects.active = arm

    bpy.ops.export_scene.fbx(
        filepath=str(fbx_out),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode="RELATIVE",
        embed_textures=False,
    )

    # 导出 LOD1（约 35% 减面低模，不带动作）
    for m in meshes:
        mod = m.modifiers.new("DecimateLOD1", "DECIMATE")
        mod.ratio = 0.35
        bpy.context.view_layer.objects.active = m
        bpy.ops.object.modifier_apply(modifier=mod.name)

    lod1_out = TROOPS_DIR / f"{name}_lod1.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(lod1_out),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="RELATIVE",
        embed_textures=False,
    )
    print(f"[{name}] 装配导出成功! orig_acts={len(acts_orig)}, tripo_acts={len(acts_tripo)}, tex={tex_path}")


def process_prop(name: str):
    folder = SLICE_MODELS / name
    src_glb = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not src_glb.exists():
        print(f"[{name}] 缺少 smart_uv.glb / model.glb，跳过")
        return

    fbx_out = PROPS_DIR / f"{name}.fbx"
    ensure_backup(fbx_out, f"props/{name}.fbx")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    smart_import(src_glb)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    drop_debris(meshes, min_faces=16)

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # 确保贴图导出
    tex_dir = PROPS_DIR / f"{name}_tex"
    if tex_dir.exists():
        for old_f in tex_dir.glob("*.png"):
            old_f.unlink()
    tex_path = save_first_texture([obj], tex_dir / "Color_stylized.png", max_dim=1024)

    # 匹配原版武器约定：主长度沿 Blender +Y，护手/斧刃展宽沿 X，厚度沿 Z，握把置于原点 (0,0,0)
    dims = obj.dimensions
    max_axis = max(range(3), key=lambda i: dims[i])
    if max_axis == 2:  # Z 最长 → 绕 X 转 -90° 让原 +Z 指向 +Y
        obj.rotation_euler = Euler((-math.pi * 0.5, 0.0, 0.0), "XYZ")
    elif max_axis == 0:  # X 最长 → 绕 Z 转 +90°
        obj.rotation_euler = Euler((0.0, 0.0, math.pi * 0.5), "XYZ")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # 展宽轴校验：保证护手/斧刃宽面位于 X 轴，薄厚度位于 Z 轴（与原版武器 100% 同构）
    pts_span = [v.co for v in obj.data.vertices]
    x_span = max(p.x for p in pts_span) - min(p.x for p in pts_span)
    z_span = max(p.z for p in pts_span) - min(p.z for p in pts_span)
    if z_span > x_span * 1.15:
        obj.rotation_euler = Euler((0.0, math.pi * 0.5, 0.0), "XYZ")
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # 让最宽端（剑护手/斧头刃所在半边）朝向 +Y：对比 -Y 半边 vs +Y 半边顶点平均宽度
    pts = [v.co for v in obj.data.vertices]
    y_min, y_max = min(p.y for p in pts), max(p.y for p in pts)
    y_mid = (y_min + y_max) * 0.5
    top_spread = sum(p.x * p.x + p.z * p.z for p in pts if p.y > y_mid + (y_max - y_mid) * 0.3) / max(1, sum(1 for p in pts if p.y > y_mid + (y_max - y_mid) * 0.3))
    bot_spread = sum(p.x * p.x + p.z * p.z for p in pts if p.y < y_mid - (y_mid - y_min) * 0.3) / max(1, sum(1 for p in pts if p.y < y_mid - (y_mid - y_min) * 0.3))
    # 战斧顶部宽；剑护手偏下但如果是刀刃细长也可以通过局部宽高区分；对于 clan_axe 若底比顶宽说明头朝下了，翻转 180°
    if name == "clan_axe" and bot_spread > top_spread:
        obj.rotation_euler = Euler((0.0, 0.0, math.pi), "XYZ")
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    elif name == "arming_sword":
        # 剑在护手下方极短、刃较窄长：以最高点/质心偏哪边判，如果重心和下端较宽则在下方(护手/柄端占短)
        low_cnt = sum(1 for p in pts if p.y < y_mid)
        hi_cnt = len(pts) - low_cnt
        # 护手+剑柄通常顶点密度比细长剑尖略集中？反过来：最尖点处半径最细，若上端 10% 平均宽 > 下端 10% 平均宽说明剑柄在上面了
        top10 = [math.hypot(p.x, p.z) for p in pts if p.y > y_max - (y_max - y_min) * 0.12]
        bot10 = [math.hypot(p.x, p.z) for p in pts if p.y < y_min + (y_max - y_min) * 0.12]
        if top10 and bot10 and (sum(top10) / len(top10)) > (sum(bot10) / len(bot10)) * 1.4:
            obj.rotation_euler = Euler((0.0, 0.0, math.pi), "XYZ")
            bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    spec = PROP_TARGETS[name]
    pts = [v.co for v in obj.data.vertices]
    y0, y1 = min(p.y for p in pts), max(p.y for p in pts)
    sc = spec["length"] / max(0.01, y1 - y0)
    obj.scale = (sc, sc, sc)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)

    pts = [v.co for v in obj.data.vertices]
    cx = (min(p.x for p in pts) + max(p.x for p in pts)) * 0.5
    cz = (min(p.z for p in pts) + max(p.z for p in pts)) * 0.5
    y0, y1 = min(p.y for p in pts), max(p.y for p in pts)
    grip_y = y0 + (y1 - y0) * spec["grip_ratio"]
    obj.location = Vector((-cx, -grip_y, -cz))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    try:
        bpy.ops.object.shade_auto_smooth(angle=0.75)
    except Exception:
        bpy.ops.object.shade_smooth()

    bpy.ops.export_scene.fbx(
        filepath=str(fbx_out),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="RELATIVE",
        embed_textures=False,
    )
    print(f"[{name}] 武器导出成功! tex={tex_path}")


def apply_albedo_lift(png_path: pathlib.Path, gain: float):
    """在 Blender 线性缓冲里乘增益后按原 sRGB 编码写回（不碰色彩管理，避免二次 gamma）。"""
    img = bpy.data.images.load(str(png_path))
    before = list(img.pixels[0:3])
    n = len(img.pixels)
    img.pixels[:] = [min(1.0, x * gain) for x in img.pixels]
    img.filepath_raw = str(png_path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)
    print(f"[提亮] {png_path.name}: gain={gain} 像素 {n // 4} 首像素 {before} -> {[min(1.0, x * gain) for x in before]}")


def process_building(name: str, src_root: pathlib.Path = None):
    models_base = src_root or SLICE_MODELS
    folder = models_base / name
    src_glb = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not src_glb.exists():
        print(f"[{name}] 缺少 smart_uv.glb / model.glb，跳过")
        return

    out_dir = P2_DIR / name
    orig_lod0 = ensure_backup(out_dir / "lod0.fbx", f"P2/{name}/lod0.fbx")
    ensure_backup(out_dir / "albedo.png", f"P2/{name}/albedo.png")

    # 测量原版资产真实导入边界框，保证 100% 同位置与朝向落地不浮空不穿地
    has_orig_bounds = False
    target_min = Vector((-0.5, -0.5, -0.5))
    target_max = Vector((0.5, 0.5, 0.5))
    if orig_lod0.exists():
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=str(orig_lod0))
        ms_orig = [o for o in bpy.data.objects if o.type == "MESH"]
        if ms_orig:
            pts = [o.matrix_world @ v.co for o in ms_orig for v in o.data.vertices]
            target_min = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
            target_max = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
            has_orig_bounds = True

    bpy.ops.wm.read_factory_settings(use_empty=True)
    smart_import(src_glb)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    drop_debris(meshes, min_faces=24)

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # 桥梁方向严格校准：依据原版 Bridge_Stone 的长轴跨度决定通行轴向（横跨河两岸），绝不顺河竖放
    if name == "Bridge_Stone" and has_orig_bounds:
        orig_dx = target_max.x - target_min.x
        orig_dy = target_max.y - target_min.y
        pts_b = [v.co for v in obj.data.vertices]
        cur_dx = max(p.x for p in pts_b) - min(p.x for p in pts_b)
        cur_dy = max(p.y for p in pts_b) - min(p.y for p in pts_b)
        want_x_span = orig_dx >= orig_dy
        have_x_span = cur_dx >= cur_dy
        if want_x_span != have_x_span:
            obj.rotation_euler = Euler((0.0, 0.0, math.pi * 0.5), "XYZ")
            bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
        print(f"[Bridge_Stone] 跨度方向校验 orig=({orig_dx:.2f},{orig_dy:.2f}) -> want_x_span={want_x_span}")
    else:
        # Tripo 正视图正面位于 +X 侧，绕 Z 转 +90° 使正面转向 Blender +Y（Unity +Z）并固定 Mesh 命名
        obj.rotation_euler = Euler((0.0, 0.0, math.pi * 0.5), "XYZ")
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    obj.name = name
    obj.data.name = name

    # 贴图另存为 albedo.png
    save_first_texture([obj], out_dir / "albedo.png", max_dim=2048)
    lift_map = GRIM_MJ_ALBEDO_LIFT if models_base == GRIM_MJ_MODELS else GRIM_ALBEDO_LIFT
    if name in lift_map:
        apply_albedo_lift(out_dir / "albedo.png", lift_map[name])

    # 等比缩放到原边界盒内，底部 Z 对齐原 min_z（全新资产统一落底 z=-0.5、高度 1.0），水平居中
    pts = [v.co for v in obj.data.vertices]
    cur_min = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    cur_max = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    cur_sz = cur_max - cur_min
    tgt_sz = target_max - target_min
    if has_orig_bounds:
        sc = min(tgt_sz.x / max(0.01, cur_sz.x), tgt_sz.y / max(0.01, cur_sz.y), tgt_sz.z / max(0.01, cur_sz.z)) * 1.05
    else:
        sc = 1.0 / max(0.01, cur_sz.z)

    obj.scale = (sc, sc, sc)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)

    pts = [v.co for v in obj.data.vertices]
    cmin = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    cmax = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    tgt_mid = (target_min + target_max) * 0.5
    cur_mid = (cmin + cmax) * 0.5
    obj.location = Vector((tgt_mid.x - cur_mid.x, tgt_mid.y - cur_mid.y, target_min.z - cmin.z))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    try:
        bpy.ops.object.shade_auto_smooth(angle=0.75)
    except Exception:
        bpy.ops.object.shade_smooth()

    # 按 p2_lods.py 规范导出 lod0..3.fbx
    lods = [("lod0", 1.0), ("lod1", 0.40), ("lod2", 0.15), ("lod3", 0.05)]
    base_data = obj.data.copy()
    for lod_name, ratio in lods:
        if ratio < 1.0:
            obj.data = base_data.copy()
            mod = obj.modifiers.new("dec", "DECIMATE")
            mod.decimate_type = "COLLAPSE"
            mod.ratio = ratio
            mod.use_collapse_triangulate = True
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier=mod.name)
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.export_scene.fbx(
            filepath=str(out_dir / f"{lod_name}.fbx"),
            use_selection=True,
            path_mode="STRIP",
            embed_textures=False,
            mesh_smooth_type="OFF",
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="-Z",
            axis_up="Y",
            bake_space_transform=True,
            use_mesh_modifiers=True,
            add_leaf_bones=False,
        )
    print(f"[{name}] P2 LOD0..3 导出成功! faces={len(base_data.polygons)} tgt_min_z={target_min.z:.3f}")


def _auto_lift_albedo(name: str, alb_path: pathlib.Path, ref_path: pathlib.Path, min_ratio=0.68, target_ratio=0.78, max_gain=1.75, allow_lift=True):
    """对比导出贴图与参考原画的有效非背景均值亮度；若偏暗则自动线性提亮并打印前后比值。"""
    if not (ref_path.exists() and alb_path.exists()):
        return
    try:
        alb_img = bpy.data.images.load(str(alb_path))
        ref_img = bpy.data.images.load(str(ref_path))

        def mean_luma(img, skip_black_pad=False):
            px = img.pixels[:]
            vals = []
            step = max(4, (len(px) // 4 // 4000) * 4)
            for i in range(0, len(px) - 3, step):
                r, g, b = px[i], px[i + 1], px[i + 2]
                if r > 0.96 and g > 0.96 and b > 0.96:
                    continue
                if skip_black_pad and (r + g + b) < 0.02:
                    continue
                vals.append(0.299 * r + 0.587 * g + 0.114 * b)
            return sum(vals) / max(1, len(vals))

        la = mean_luma(alb_img, skip_black_pad=True)
        lr = mean_luma(ref_img, skip_black_pad=False)
        ratio = la / max(1e-4, lr)
        bpy.data.images.remove(alb_img)
        bpy.data.images.remove(ref_img)

        if allow_lift and ratio < min_ratio:
            gain = min(max_gain, target_ratio / max(1e-4, ratio))
            apply_albedo_lift(alb_path, gain)
            alb2 = bpy.data.images.load(str(alb_path))
            la2 = mean_luma(alb2, skip_black_pad=True)
            bpy.data.images.remove(alb2)
            print(f"[{name}] 自动提亮校准: {la:.3f}/{lr:.3f} ({ratio:.2f}x) -> gain={gain:.2f} -> {la2:.3f} ({la2 / max(1e-4, lr):.2f}x)")
        else:
            print(f"[{name}] albedo 亮度比值: albedo={la:.3f} vs ref={lr:.3f} ({ratio:.2f}x)")
    except Exception as e:
        print(f"[{name}] 亮度比值统计跳过: {e}")


def main():
    global SLICE_MODELS   # grimchar / grimprop / grimchar_mj 模式把模型源目录切到对应目录
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    if "pieces" in args:
        # 12-15 棋子库机甲棋子：ArtSource/Pieces/models/<id>/rig.glb → Demo/troops/<id>.fbx；动作按职业借现有写实兵种
        SLICE_MODELS = PIECES_MODELS
        targets = [a for a in args if a != "pieces"] or sorted(d.name for d in PIECES_MODELS.iterdir() if d.is_dir())
        for b in targets:
            if not (PIECES_MODELS / b / "rig.glb").exists():
                print(f"[{b}] 棋子缺 rig.glb，跳过")
                continue
            donor = PIECE_ANIM_DONOR[b.split("_", 1)[1]]
            process_character(b, anim_src=TROOPS_DIR / f"{donor}.fbx")
            _auto_lift_albedo(b, TROOPS_DIR / f"{b}_tex" / "Color_stylized.png", PROJ / "ArtSource" / "Pieces" / "refs" / f"{b}.png", allow_lift=True)
            (PIECES_MODELS / b / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "grim_mj" in args:
        sub = [a for a in args if a != "grim_mj"]
        targets = sub or sorted(d.name for d in GRIM_MJ_MODELS.iterdir() if d.is_dir() and d.name not in PROP_TARGETS)
        for b in targets:
            folder = GRIM_MJ_MODELS / b
            if not (folder / "model.glb").exists() and not (folder / "smart_uv.glb").exists():
                print(f"[{b}] GrimMJ 模型未就绪，跳过")
                continue
            # 同名 P2 目录原地替换（Unity 预制体 GUID 不变）；GPT 原版已备份在 ArtSource/Grim_GPT_Snapshot
            process_building(b, src_root=GRIM_MJ_MODELS)
            _auto_lift_albedo(
                b,
                P2_DIR / b / "albedo.png",
                PROJ / "ArtSource" / "GrimMJ" / "refs" / f"{b}.png",
                allow_lift=(b not in GRIM_MJ_ALBEDO_LIFT),
            )
            (folder / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "grimchar_mj" in args:
        # Midjourney 版主力兵种：从 ArtSource/GrimMJ/chars/models/<id>/rig.glb 装配并从 backup_orig 重定向 50 段动作
        SLICE_MODELS = GRIM_MJ_CHARS
        targets = [a for a in args if a != "grimchar_mj"] or sorted(d.name for d in GRIM_MJ_CHARS.iterdir() if d.is_dir())
        for b in targets:
            if not (GRIM_MJ_CHARS / b / "rig.glb").exists():
                print(f"[{b}] GrimMJ 兵种缺 rig.glb，跳过")
                continue
            process_character(b)
            _auto_lift_albedo(
                b,
                TROOPS_DIR / f"{b}_tex" / "Color_stylized.png",
                PROJ / "ArtSource" / "GrimMJ" / "chars" / "refs" / f"{b}.png",
                allow_lift=True,
            )
            (GRIM_MJ_CHARS / b / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "grimchar" in args:
        # 写实兵种：process_character 按模块全局 SLICE_MODELS 找 rig.glb，换成 Grim 目录；
        # 动作仍从 backup_orig/troops/<兵种>.fbx（最早的写实原版骨架动作）重定向，Demo/troops/<兵种>.fbx 原地覆盖、GUID 不变
        SLICE_MODELS = GRIM_CHARS
        targets = [a for a in args if a != "grimchar"] or sorted(d.name for d in GRIM_CHARS.iterdir() if d.is_dir())
        for b in targets:
            if not (GRIM_CHARS / b / "rig.glb").exists():
                print(f"[{b}] Grim 兵种缺 rig.glb，跳过")
                continue
            process_character(b)
            (GRIM_CHARS / b / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "grimprop" in args:
        # 写实兵器：沿用 process_prop（刃朝 +Y、握把归零、按 PROP_TARGETS 长度），模型源换成 Grim 目录，Demo/props/<名>.fbx 原地覆盖
        SLICE_MODELS = GRIM_MODELS
        for b in [a for a in args if a != "grimprop"] or [n for n in PROP_TARGETS if (GRIM_MODELS / n).exists()]:
            if not ((GRIM_MODELS / b / "smart_uv.glb").exists() or (GRIM_MODELS / b / "model.glb").exists()):
                print(f"[{b}] Grim 兵器未就绪，跳过")
                continue
            process_prop(b)
            (GRIM_MODELS / b / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "grim" in args:
        sub = [a for a in args if a != "grim"]
        targets = sub or sorted(d.name for d in GRIM_MODELS.iterdir() if d.is_dir() and d.name not in PROP_TARGETS)
        for b in targets:
            folder = GRIM_MODELS / b
            if not (folder / "model.glb").exists() and not (folder / "smart_uv.glb").exists():
                print(f"[{b}] Grim 模型未就绪，跳过")
                continue
            # 同名 P2 目录原地替换（Unity 预制体 GUID 不变）；原卡通版已在 git / backup_orig 里
            process_building(b, src_root=GRIM_MODELS)
            (folder / "assembled.txt").write_text("ok\n", encoding="utf-8")
        return
    if "autumn" in args:
        sub = [a for a in args if a != "autumn"]
        targets = [a for a in sub if a in AUTUMN_BUILDINGS] or list(AUTUMN_BUILDINGS)
        for b in targets:
            process_building(b, src_root=AUTUMN_MODELS)
        return
    want = set(args) if args and "all" not in args else {"kd_guard", "cl_guardian", "arming_sword", "clan_axe", "Watchtower_Ruin"}
    known_props = {"arming_sword", "clan_axe"}
    known_buildings = set(AUTUMN_BUILDINGS) | {"Watchtower_Ruin"}
    # 支持任意在 StylizedCartoon/models/<id>/ 下拥有 rig.glb 或智能模型的兵种批量重定向导出
    for name in (args if (args and "all" not in args) else ("kd_guard", "cl_guardian")):
        if name in known_props or name in known_buildings:
            continue
        if (SLICE_MODELS / name).exists() and (TROOPS_DIR / f"{name}.fbx").exists():
            process_character(name)
    for p in ("arming_sword", "clan_axe"):
        if p in want:
            process_prop(p)
    if "Watchtower_Ruin" in want:
        process_building("Watchtower_Ruin", src_root=SLICE_MODELS)
    for b in AUTUMN_BUILDINGS:
        if b in want and (AUTUMN_MODELS / b).exists():
            process_building(b, src_root=AUTUMN_MODELS)


if __name__ == "__main__":
    main()
