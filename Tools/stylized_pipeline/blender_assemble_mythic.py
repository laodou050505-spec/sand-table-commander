"""
欧美奇幻 MR 高精资产 + 真实骨骼动画一体化 Blender 装配导出脚本：
  - ObsidianColossus : 读入 Tripo 绑出的 rig.glb，规整 Mixamo 23 骨 + GripR/L/ShieldL 挂点，
                       重定向 cl_crusher 全套双手大锤动画 + anim_tripo.glb，导出 model.fbx + albedo.png
  - ColossusHammer   : 读入战锤 smart_uv.glb，主长沿 +Y、握柄置 (0,0,0)、总长 1.45 码匹配巨神右手 GripR
  - SkyDragon        : 读入飞龙 smart_uv.glb，自动构建 17 骨骨架 + 热扩散自动蒙皮 + 最近骨兜底权重，
                       烘焙 60 帧循环 DragonFly 大幅振翅与 S 形摆尾骨骼动画并验证翼尖物理行程
  - Skyblade / StarPortal / DeckPod_Center / DeckPod_Wing : 保持静态高精规整导出

用法：
  /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/stylized_pipeline/blender_assemble_mythic.py -- [all|ObsidianColossus|ColossusHammer|SkyDragon|...]
"""
import math
import pathlib
import sys
import bpy
import numpy as np
from mathutils import Euler, Matrix, Vector

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import blender_assemble as ba

PROJ = pathlib.Path(__file__).resolve().parents[2]
MYTHIC_MODELS = PROJ / "ArtSource" / "StylizedCartoon" / "mythic" / "models"
CRUSHER_FBX = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops" / "cl_crusher.fbx"
OUT_RES = PROJ / "Assets" / "_WarTable" / "Resources" / "Mythic"

TARGETS = (
    "ObsidianColossus",
    "ColossusHammer",
    "SkyDragon",
    "Skyblade",
    "StarPortal",
    "DeckPod_Center",
    "DeckPod_Wing",
)


def _bounds(obj):
    pts = [v.co for v in obj.data.vertices]
    bmin = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    bmax = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return bmin, bmax, bmax - bmin


def _apply_rot(obj, rx=0.0, ry=0.0, rz=0.0):
    obj.rotation_euler = Euler((rx, ry, rz), "XYZ")
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)


def _align_pod_upright(obj, align_obb_xy: bool):
    """使用顶面法线与 3D OBB 对底座网格执行纯刚体拉平摆正，消除斜拍生成的倾斜与剪切畸变。"""
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    mesh = obj.data
    pts = np.array([[v.co.x, v.co.y, v.co.z] for v in mesh.vertices], dtype=np.float64)
    normals = np.array([[p.normal.x, p.normal.y, p.normal.z] for p in mesh.polygons], dtype=np.float64)
    areas = np.array([p.area for p in mesh.polygons], dtype=np.float64)

    mean = pts.mean(axis=0)
    centered = pts - mean
    cov = np.cov(centered.T)
    _, eigvecs = np.linalg.eigh(cov)

    # 最小方差主轴近似垂直高度方向，再用顶面高权重平面法线精修
    z_axis = eigvecs[:, 0].copy()
    if z_axis[2] < 0.0:
        z_axis = -z_axis
    top_mask = (normals @ z_axis) > 0.85
    if int(top_mask.sum()) >= 10:
        z_fine = (normals[top_mask] * areas[top_mask, None]).sum(axis=0)
        nrm = float(np.linalg.norm(z_fine))
        if nrm > 1e-6:
            z_axis = z_fine / nrm

    if align_obb_xy:
        # 构造正交基底并按 XY 最小包围矩形精修偏航角，确保长边严格平行 X 轴
        x_axis = eigvecs[:, 2].copy()
        x_axis = x_axis - float(x_axis @ z_axis) * z_axis
        x_axis /= max(1e-8, float(np.linalg.norm(x_axis)))
        y_axis = np.cross(z_axis, x_axis)
        y_axis /= max(1e-8, float(np.linalg.norm(y_axis)))
        R = np.vstack([x_axis, y_axis, z_axis])
        if np.linalg.det(R) < 0.0:
            y_axis = -y_axis
            R = np.vstack([x_axis, y_axis, z_axis])

        apts = centered @ R.T
        xs, ys = apts[:, 0], apts[:, 1]
        best_area = 1e18
        best_deg = 0.0
        for deg2 in range(-450, 451, 1):
            deg = deg2 * 0.1
            rad = math.radians(deg)
            cs, sn = math.cos(rad), math.sin(rad)
            rx = xs * cs - ys * sn
            ry = xs * sn + ys * cs
            area = float((rx.max() - rx.min()) * (ry.max() - ry.min()))
            if area < best_area:
                best_area = area
                best_deg = deg

        rad = math.radians(best_deg)
        cs, sn = math.cos(rad), math.sin(rad)
        Rz = np.array([[cs, -sn, 0.0], [sn, cs, 0.0], [0.0, 0.0, 1.0]], dtype=np.float64)
        R = Rz @ R

        apts = centered @ R.T
        if (apts[:, 1].max() - apts[:, 1].min()) > (apts[:, 0].max() - apts[:, 0].min()):
            Rz90 = np.array([[0.0, -1.0, 0.0], [1.0, 0.0, 0.0], [0.0, 0.0, 1.0]], dtype=np.float64)
            R = Rz90 @ R
            apts = centered @ R.T

        # 锁定正面极性：中央带菱形浮雕凸起更明显的一侧朝向 Blender -Y（导出至 Unity 后面向玩家 -Z）
        w_span = float(apts[:, 0].max() - apts[:, 0].min())
        mid_mask = np.abs(apts[:, 0]) < w_span * 0.08
        if bool(mid_mask.any()):
            pos_ext = float(apts[mid_mask, 1].max())
            neg_ext = float(-apts[mid_mask, 1].min())
            if pos_ext > neg_ext:
                Rz180 = np.array([[-1.0, 0.0, 0.0], [0.0, -1.0, 0.0], [0.0, 0.0, 1.0]], dtype=np.float64)
                R = Rz180 @ R
    else:
        # 八边形底座仅用最小角度 Rodrigues 旋转将顶面法线校平至 +Z，保留原有八角朝向
        up = np.array([0.0, 0.0, 1.0], dtype=np.float64)
        v = np.cross(z_axis, up)
        s = float(np.linalg.norm(v))
        c = float(np.dot(z_axis, up))
        if s > 1e-6:
            vx = np.array([[0.0, -v[2], v[1]], [v[2], 0.0, -v[0]], [-v[1], v[0], 0.0]], dtype=np.float64)
            R = np.eye(3) + vx + (vx @ vx) * ((1.0 - c) / (s * s))
        else:
            R = np.eye(3)

    obj.location = -Vector((float(mean[0]), float(mean[1]), float(mean[2])))
    bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
    obj.matrix_world = Matrix([row.tolist() for row in R]).to_4x4()
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=False)


def _log_pod_alignment_metrics(obj, name: str):
    """输出底座摆正后的定量几何自检指标（PCA XY 偏差、前后/左右对称度、顶面平整度）。"""
    pts = np.array([[v.co.x, v.co.y, v.co.z] for v in obj.data.vertices], dtype=np.float64)
    xs, ys, zs = pts[:, 0], pts[:, 1], pts[:, 2]
    mx, my = xs.mean(), ys.mean()
    cxx = float(((xs - mx) ** 2).mean())
    cyy = float(((ys - my) ** 2).mean())
    cxy = float(((xs - mx) * (ys - my)).mean())
    pca_xy = 0.5 * math.degrees(math.atan2(2.0 * cxy, cxx - cyy))
    top95, top100 = np.percentile(zs, [95, 100])
    print(
        f"[{name}] 对齐自检: PCA_XY={pca_xy:.2f}deg, "
        f"X=[{xs.min():.4f},{xs.max():.4f}], Y=[{ys.min():.4f},{ys.max():.4f}], "
        f"Z=[{zs.min():.4f},{zs.max():.4f}], topZ95..100=[{top95:.4f},{top100:.4f}]"
    )


def _band_span(obj, z0_frac: float, z1_frac: float) -> float:
    bmin, bmax, bsz = _bounds(obj)
    z0 = bmin.z + bsz.z * z0_frac
    z1 = bmin.z + bsz.z * z1_frac
    pts = [v.co for v in obj.data.vertices if z0 <= v.co.z <= z1]
    if not pts:
        return 0.0
    return max(max(p.x for p in pts) - min(p.x for p in pts), max(p.y for p in pts) - min(p.y for p in pts))


def _lrot(pb, world_axis: Vector, deg: float):
    B = pb.bone.matrix_local.to_3x3()
    return (B.inverted() @ Matrix.Rotation(math.radians(deg), 3, world_axis.normalized()) @ B).to_quaternion()


def _loff(pb, world_vec: Vector):
    return pb.bone.matrix_local.to_3x3().inverted() @ world_vec


def process_colossus() -> bool:
    folder = MYTHIC_MODELS / "ObsidianColossus_Rig"
    rig_glb = folder / "rig.glb"
    if not rig_glb.exists():
        print(f"[错误] 缺少 {rig_glb}")
        return False

    out_dir = OUT_RES / "ObsidianColossus"
    out_dir.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    ba.smart_import(rig_glb)

    for o in list(bpy.data.objects):
        if o.type in ("LIGHT", "CAMERA") or (o.type == "MESH" and o.name.startswith("Icosphere") and o.parent is None):
            bpy.data.objects.remove(o, do_unlink=True)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes or not arm:
        print(f"[错误] ObsidianColossus_Rig 缺少骨架或网格 (arm={arm}, meshes={len(meshes)})")
        return False

    removed = ba.drop_debris(meshes, min_faces=20)
    ba.save_first_texture(meshes, out_dir / "albedo.png", max_dim=2048)

    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)

    # 等比缩放到高 2.18（匹配项目 Mixamo 动画库 Hips 比例），保持底部踩 Z=0
    all_pts = [m.matrix_world @ v.co for m in meshes for v in m.data.vertices]
    cur_h = max(0.01, max(p.z for p in all_pts) - min(p.z for p in all_pts))
    sc = 2.18 / cur_h
    arm.scale = (sc, sc, sc)
    bpy.context.view_layer.update()
    pts2 = [m.matrix_world @ v.co for m in meshes for v in m.data.vertices]
    cx = (min(p.x for p in pts2) + max(p.x for p in pts2)) * 0.5
    cy = (min(p.y for p in pts2) + max(p.y for p in pts2)) * 0.5
    min_z2 = min(p.z for p in pts2)
    arm.location = Vector((-cx, -cy, -min_z2))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    ba.normalize_mixamo_armature(arm)
    ba.create_hand_grips(arm)

    new_hips_z = arm.data.bones["mixamorig:Hips"].head_local.z if "mixamorig:Hips" in arm.data.bones else 1.05

    for a in list(bpy.data.actions):
        if not a.users:
            bpy.data.actions.remove(a)

    acts_orig = ba.retarget_actions_from_fbx(CRUSHER_FBX, arm, new_hips_z) if CRUSHER_FBX.exists() else []
    acts_tripo = ba.append_tripo_retarget_actions(folder / "anim_tripo.glb", arm, hips_scale=sc)

    # 全体刚体绕 Z 转 +90°（Tripo 正面 +X 转向 Blender +Y / Unity +Z）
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

    all_acts = acts_orig + acts_tripo
    for a in all_acts:
        a.use_fake_user = True
    if not arm.animation_data:
        arm.animation_data_create()
    if all_acts:
        arm.animation_data.action = all_acts[0]
        if hasattr(arm.animation_data, "action_slot") and getattr(all_acts[0], "slots", None):
            arm.animation_data.action_slot = all_acts[0].slots[0]

    # 校验动作真实驱动 mixamorig:RightHand 骨骼位移幅度
    hand_pb = arm.pose.bones.get("mixamorig:RightHand")
    test_act = next((a for a in all_acts if "2HOverhead" in a.name or "2HSwing" in a.name or "slash" in a.name.lower()), all_acts[0] if all_acts else None)
    hand_span = 0.0
    if hand_pb and test_act:
        arm.animation_data.action = test_act
        if hasattr(arm.animation_data, "action_slot") and getattr(test_act, "slots", None):
            arm.animation_data.action_slot = test_act.slots[0]
        f0, f1 = int(test_act.frame_range[0]), int(test_act.frame_range[1])
        z_samples = []
        for f in range(f0, f1 + 1, max(1, (f1 - f0) // 10)):
            bpy.context.scene.frame_set(f)
            bpy.context.view_layer.update()
            z_samples.append((arm.matrix_world @ hand_pb.head).z)
        if z_samples:
            hand_span = max(z_samples) - min(z_samples)
        # 复原第一段 Idle/Ready 为默认动作并归帧 0
        idle_act = next((a for a in all_acts if "Ready" in a.name or "Idle" in a.name), all_acts[0])
        arm.animation_data.action = idle_act
        if hasattr(arm.animation_data, "action_slot") and getattr(idle_act, "slots", None):
            arm.animation_data.action_slot = idle_act.slots[0]
        bpy.context.scene.frame_set(int(idle_act.frame_range[0]))

    for m in meshes:
        bpy.ops.object.select_all(action="DESELECT")
        m.select_set(True)
        bpy.context.view_layer.objects.active = m
        try:
            bpy.ops.object.shade_auto_smooth(angle=0.85)
        except Exception:
            bpy.ops.object.shade_smooth()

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
        filepath=str(out_dir / "model.fbx"),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode="STRIP",
        embed_textures=False,
    )
    print(
        f"[ObsidianColossus] 骨骼角色导出成功 -> bones={len(arm.data.bones)}, debris={removed}, "
        f"orig_acts={len(acts_orig)}, tripo_acts={len(acts_tripo)}, RightHand_Z行程={hand_span:.3f}m, "
        f"tex={(out_dir / 'albedo.png').exists()}"
    )
    return True


def process_hammer() -> bool:
    folder = MYTHIC_MODELS / "ColossusHammer"
    src_glb = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not src_glb.exists():
        print(f"[跳过] 未找到源模型: ColossusHammer")
        return False

    out_dir = OUT_RES / "ColossusHammer"
    out_dir.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    ba.smart_import(src_glb)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    ba.drop_debris(meshes, min_faces=16)

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    ba.save_first_texture([obj], out_dir / "albedo.png", max_dim=1024)

    # 武器规整：主长沿 +Y，锤头宽面沿 X，厚度沿 Z，握柄置 (0,0,0)，长度 1.48 码匹配 2.18 码巨神
    dims = obj.dimensions
    max_axis = max(range(3), key=lambda i: dims[i])
    if max_axis == 2:
        _apply_rot(obj, rx=-math.pi * 0.5)
    elif max_axis == 0:
        _apply_rot(obj, rz=math.pi * 0.5)

    pts = [v.co for v in obj.data.vertices]
    x_span = max(p.x for p in pts) - min(p.x for p in pts)
    z_span = max(p.z for p in pts) - min(p.z for p in pts)
    if z_span > x_span * 1.15:
        _apply_rot(obj, ry=math.pi * 0.5)

    # 确保锤头（截面积更宽端）在 +Y
    pts = [v.co for v in obj.data.vertices]
    y_min, y_max = min(p.y for p in pts), max(p.y for p in pts)
    y_mid = (y_min + y_max) * 0.5
    top_w = sum(p.x * p.x + p.z * p.z for p in pts if p.y > y_mid + (y_max - y_mid) * 0.25) / max(1, sum(1 for p in pts if p.y > y_mid + (y_max - y_mid) * 0.25))
    bot_w = sum(p.x * p.x + p.z * p.z for p in pts if p.y < y_mid - (y_mid - y_min) * 0.25) / max(1, sum(1 for p in pts if p.y < y_mid - (y_mid - y_min) * 0.25))
    if bot_w > top_w:
        _apply_rot(obj, rz=math.pi)

    pts = [v.co for v in obj.data.vertices]
    y0, y1 = min(p.y for p in pts), max(p.y for p in pts)
    sc = 1.48 / max(0.01, y1 - y0)
    obj.scale = (sc, sc, sc)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)

    pts = [v.co for v in obj.data.vertices]
    cx = (min(p.x for p in pts) + max(p.x for p in pts)) * 0.5
    cz = (min(p.z for p in pts) + max(p.z for p in pts)) * 0.5
    y0, y1 = min(p.y for p in pts), max(p.y for p in pts)
    grip_y = y0 + (y1 - y0) * 0.22
    obj.location = Vector((-cx, -grip_y, -cz))
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    try:
        bpy.ops.object.shade_auto_smooth(angle=0.75)
    except Exception:
        bpy.ops.object.shade_smooth()

    bpy.ops.export_scene.fbx(
        filepath=str(out_dir / "model.fbx"),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="STRIP",
        embed_textures=False,
    )
    print(f"[ColossusHammer] 巨神战锤导出成功! tex={(out_dir / 'albedo.png').exists()}")
    return True


def _dist_pt_to_seg(p: Vector, a: Vector, b: Vector) -> float:
    ab = b - a
    l2 = ab.length_squared
    if l2 < 1e-8:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / l2))
    return (p - (a + ab * t)).length


def process_dragon() -> bool:
    folder = MYTHIC_MODELS / "SkyDragon"
    src_glb = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not src_glb.exists():
        print(f"[跳过] 未找到 SkyDragon 源模型")
        return False

    out_dir = OUT_RES / "SkyDragon"
    out_dir.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    ba.smart_import(src_glb)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    ba.drop_debris(meshes, min_faces=24)

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # 龙头转向 Blender +Y（Unity +Z），双翼沿 X 轴对称展宽 1.0，施加 -28° 流线俯冲前倾角，几何中心归零
    _apply_rot(obj, rz=math.pi * 0.5)
    _apply_rot(obj, rx=-math.radians(28.0))
    obj.name = "SkyDragonMesh"
    obj.data.name = "SkyDragonMesh"
    ba.save_first_texture([obj], out_dir / "albedo.png", max_dim=2048)

    bmin, bmax, bsz = _bounds(obj)
    sc = 1.0 / max(0.01, max(bsz.x, bsz.y))
    obj.scale = (sc, sc, sc)
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    bmin, bmax, bsz = _bounds(obj)
    mid = (bmin + bmax) * 0.5
    obj.location = -mid
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    bmin, bmax, bsz = _bounds(obj)
    # 按前倾后的龙躯/翼展尺寸搭建 17 骨飞龙骨架（+Y 头前、-Y 尾后、±X 左右翼，含 Head 末端的 BreathMuzzle 吐息骨）
    half_w = max(abs(bmin.x), abs(bmax.x))
    z_mid = (bmin.z + bmax.z) * 0.5
    y_head = bmax.y * 0.88
    y_tail = bmin.y * 0.90
    wing_y = bsz.y * 0.04
    wing_z = z_mid + bsz.z * 0.14

    arm_data = bpy.data.armatures.new("DragonRig")
    arm = bpy.data.objects.new("Armature", arm_data)
    bpy.context.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm.data.edit_bones

    def add_bone(name, head, tail, parent=None):
        b = eb.new(name)
        b.head = Vector(head)
        b.tail = Vector(tail)
        if parent:
            b.parent = parent
            b.use_connect = False
        return b

    root = add_bone("Root", (0.0, -0.04, z_mid), (0.0, 0.04, z_mid + 0.01))
    chest = add_bone("Chest", (0.0, 0.04, z_mid + 0.01), (0.0, y_head * 0.36, z_mid + 0.02), root)
    neck1 = add_bone("Neck1", (0.0, y_head * 0.36, z_mid + 0.02), (0.0, y_head * 0.64, z_mid + 0.04), chest)
    neck2 = add_bone("Neck2", (0.0, y_head * 0.64, z_mid + 0.04), (0.0, y_head * 0.84, z_mid + 0.03), neck1)
    head_bone = add_bone("Head", (0.0, y_head * 0.84, z_mid + 0.03), (0.0, y_head * 1.04, z_mid - 0.01), neck2)
    muzzle_bone = add_bone("BreathMuzzle", (0.0, y_head * 1.04, z_mid - 0.02), (0.0, y_head * 1.18, z_mid - 0.05), head_bone)
    muzzle_bone.use_deform = False

    tail1 = add_bone("Tail1", (0.0, -0.04, z_mid), (0.0, y_tail * 0.42, z_mid + 0.02), root)
    tail2 = add_bone("Tail2", (0.0, y_tail * 0.42, z_mid + 0.02), (0.0, y_tail * 0.72, z_mid + 0.04), tail1)
    add_bone("Tail3", (0.0, y_tail * 0.72, z_mid + 0.04), (0.0, y_tail * 1.02, z_mid + 0.05), tail2)

    # 左右各 3 段巨翼（内翼/中翼/翼尖）+ 双爪腿
    for sign, side in ((-1.0, "L"), (1.0, "R")):
        w_in = add_bone(f"Wing{side}_In", (sign * 0.05, wing_y, wing_z), (sign * half_w * 0.38, wing_y - 0.01, wing_z + 0.05), chest)
        w_mid = add_bone(f"Wing{side}_Mid", (sign * half_w * 0.38, wing_y - 0.01, wing_z + 0.05), (sign * half_w * 0.70, wing_y - 0.04, wing_z + 0.08), w_in)
        add_bone(f"Wing{side}_Tip", (sign * half_w * 0.70, wing_y - 0.04, wing_z + 0.08), (sign * half_w * 0.96, wing_y - 0.08, wing_z + 0.04), w_mid)
        add_bone(f"Leg{side}", (sign * 0.07, -0.06, z_mid - 0.04), (sign * 0.09, -0.10, bmin.z * 0.72), root)

    bpy.ops.object.mode_set(mode="OBJECT")

    # 绑定自动权重（ARMATURE_AUTO），并对未分配或微弱孤立顶点用最近骨骼权重 1.0 兜底
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = arm
    try:
        bpy.ops.object.parent_set(type="ARMATURE_AUTO")
    except Exception:
        bpy.ops.object.parent_set(type="ARMATURE_NAME")

    segs = [(b.name, b.head_local.copy(), b.tail_local.copy()) for b in arm.data.bones if b.use_deform]
    for bname, _, _ in segs:
        if bname not in obj.vertex_groups:
            obj.vertex_groups.new(name=bname)
    fixed_verts = 0
    for v in obj.data.vertices:
        wsum = sum(g.weight for g in v.groups)
        if wsum < 0.05:
            best_b = min(segs, key=lambda it: _dist_pt_to_seg(v.co, it[1], it[2]))[0]
            obj.vertex_groups[best_b].add([v.index], 1.0, "REPLACE")
            fixed_verts += 1

    # 对翼根与躯干交界顶点权重做平滑过滤，消除翼膜内侧锐利折痕
    try:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.mode_set(mode="WEIGHT_PAINT")
        bpy.ops.object.vertex_group_smooth(group_select_mode="ALL", factor=0.45, repeat=2)
        bpy.ops.object.mode_set(mode="OBJECT")
    except Exception as ex:
        print(f"[SkyDragon] 权重平滑跳过: {ex}")
        bpy.ops.object.mode_set(mode="OBJECT")

    # 烘焙 60 帧（2.0 秒无缝循环）DragonFly 非对称强力下拍振翅与颈尾协调动作
    bpy.context.view_layer.objects.active = arm
    bpy.ops.object.mode_set(mode="POSE")
    pbs = arm.pose.bones
    for pb in pbs:
        pb.rotation_mode = "QUATERNION"

    FPS = 30
    TOTAL_F = 60
    bpy.context.scene.render.fps = FPS
    act = bpy.data.actions.new("Armature|DragonFly")
    act.use_fake_user = True
    arm.animation_data_create()
    arm.animation_data.action = act
    if hasattr(arm.animation_data, "action_slot") and getattr(act, "slots", None):
        arm.animation_data.action_slot = act.slots[0]

    axis_x = Vector((1.0, 0.0, 0.0))
    axis_y = Vector((0.0, 1.0, 0.0))
    axis_z = Vector((0.0, 0.0, 1.0))

    def kbone(name, q, loc=None, f=0):
        pb = pbs[name]
        pb.rotation_quaternion = q
        pb.keyframe_insert("rotation_quaternion", frame=f)
        if loc is not None:
            pb.location = loc
            pb.keyframe_insert("location", frame=f)

    def flap_wave(angle_rad: float) -> float:
        # 非对称强力下拍波形：下拍有力迅速、上抬舒展滑翔
        return math.sin(angle_rad) + 0.25 * math.sin(2.0 * angle_rad)

    for f in range(TOTAL_F + 1):
        ph = 2.0 * math.pi * (f / float(TOTAL_F))
        # 躯干随振翅反相起伏与俯仰，颈部蓄力前伸探头吐息
        kbone("Root", _lrot(pbs["Root"], axis_x, 5.5 * math.sin(ph)), _loff(pbs["Root"], Vector((0.0, 0.0, -0.042 * math.sin(ph)))), f)
        kbone("Chest", _lrot(pbs["Chest"], axis_x, 6.0 * math.sin(ph + 0.3)), f=f)
        kbone(
            "Neck1",
            _lrot(pbs["Neck1"], axis_x, -8.5 * math.sin(ph + 0.35)),
            _loff(pbs["Neck1"], Vector((0.0, 0.018 * math.sin(ph + 0.2), 0.0))),
            f=f,
        )
        kbone(
            "Neck2",
            _lrot(pbs["Neck2"], axis_x, 7.0 * math.sin(ph + 0.55)),
            _loff(pbs["Neck2"], Vector((0.0, 0.014 * math.sin(ph + 0.35), 0.0))),
            f=f,
        )
        kbone("Head", _lrot(pbs["Head"], axis_x, -9.0 * math.sin(ph + 0.5)), f=f)

        # 三段龙尾 S 形上下/左右摇曳
        kbone("Tail1", _lrot(pbs["Tail1"], axis_z, 11.0 * math.sin(ph)) @ _lrot(pbs["Tail1"], axis_x, 8.5 * math.cos(ph)), f=f)
        kbone("Tail2", _lrot(pbs["Tail2"], axis_z, 18.0 * math.sin(ph - 0.8)) @ _lrot(pbs["Tail2"], axis_x, 11.0 * math.cos(ph - 0.8)), f=f)
        kbone("Tail3", _lrot(pbs["Tail3"], axis_z, 25.0 * math.sin(ph - 1.6)), f=f)

        # 双翼三段非对称强力下拍 + 翼尖更强柔性波浪延迟（绕世界 +Y 轴上下拍打）
        in_ang = 26.0 * flap_wave(ph)
        mid_ang = 36.0 * flap_wave(ph - 0.55)
        tip_ang = 48.0 * flap_wave(ph - 1.15)
        kbone("WingL_In", _lrot(pbs["WingL_In"], axis_y, -in_ang), f=f)
        kbone("WingL_Mid", _lrot(pbs["WingL_Mid"], axis_y, -mid_ang), f=f)
        kbone("WingL_Tip", _lrot(pbs["WingL_Tip"], axis_y, -tip_ang), f=f)
        kbone("WingR_In", _lrot(pbs["WingR_In"], axis_y, in_ang), f=f)
        kbone("WingR_Mid", _lrot(pbs["WingR_Mid"], axis_y, mid_ang), f=f)
        kbone("WingR_Tip", _lrot(pbs["WingR_Tip"], axis_y, tip_ang), f=f)

        kbone("LegL", _lrot(pbs["LegL"], axis_x, -9.0 * math.sin(ph)), f=f)
        kbone("LegR", _lrot(pbs["LegR"], axis_x, -9.0 * math.sin(ph)), f=f)

    bpy.ops.object.mode_set(mode="OBJECT")

    # 实测翼尖骨在 0..60 帧垂直 Z 行程，确保大幅振翅真实生效
    tip_pb = pbs["WingR_Tip"]
    z_vals = []
    for f in range(0, TOTAL_F + 1, 5):
        bpy.context.scene.frame_set(f)
        bpy.context.view_layer.update()
        z_vals.append((arm.matrix_world @ tip_pb.tail).z)
    wing_z_span = max(z_vals) - min(z_vals)
    bpy.context.scene.frame_set(0)

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    try:
        bpy.ops.object.shade_auto_smooth(angle=0.75)
    except Exception:
        bpy.ops.object.shade_smooth()

    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = arm

    bpy.ops.export_scene.fbx(
        filepath=str(out_dir / "model.fbx"),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode="STRIP",
        embed_textures=False,
    )
    print(f"[SkyDragon] 17骨飞龙导出成功! bones={len(arm.data.bones)}, fixed_verts={fixed_verts}, WingR_Tip_Z行程={wing_z_span:.3f}m, tex={(out_dir / 'albedo.png').exists()}")
    return True


def process_static(name: str) -> bool:
    folder = MYTHIC_MODELS / name
    src = folder / "smart_uv.glb" if (folder / "smart_uv.glb").exists() else folder / "model.glb"
    if not src.exists():
        print(f"[跳过] 未找到源模型: {name}")
        return False

    out_dir = OUT_RES / name
    out_dir.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    ba.smart_import(src)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        return False
    ba.drop_debris(meshes, min_faces=24)

    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    _apply_rot(obj, rz=math.pi * 0.5)
    obj.name = name
    obj.data.name = name
    ba.save_first_texture([obj], out_dir / "albedo.png", max_dim=2048)

    bmin, bmax, bsz = _bounds(obj)
    if name == "Skyblade":
        if bsz.x >= bsz.z and bsz.x >= bsz.y:
            _apply_rot(obj, ry=math.pi * 0.5)
        elif bsz.y >= bsz.z and bsz.y >= bsz.x:
            _apply_rot(obj, rx=math.pi * 0.5)
        bmin, bmax, bsz = _bounds(obj)
        if _band_span(obj, 0.02, 0.25) > _band_span(obj, 0.60, 0.90) * 1.15:
            _apply_rot(obj, ry=math.pi)
            bmin, bmax, bsz = _bounds(obj)
        sc = 1.0 / max(0.01, bsz.z)
        obj.scale = (sc, sc, sc)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bmin, bmax, _ = _bounds(obj)
        mid = (bmin + bmax) * 0.5
        obj.location = Vector((-mid.x, -mid.y, -bmin.z))
    elif name == "StarPortal":
        if bsz.x <= bsz.y and bsz.x <= bsz.z:
            _apply_rot(obj, ry=math.pi * 0.5)
        elif bsz.y <= bsz.x and bsz.y <= bsz.z:
            _apply_rot(obj, rx=math.pi * 0.5)
        bmin, bmax, bsz = _bounds(obj)
        sc = 1.0 / max(0.01, max(bsz.x, bsz.y))
        obj.scale = (sc, sc, sc)
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bmin, bmax, _ = _bounds(obj)
        obj.location = -((bmin + bmax) * 0.5)
    elif name == "DeckPod_Center":
        if bsz.x < bsz.z and bsz.x < bsz.y:
            _apply_rot(obj, ry=math.pi * 0.5)
        elif bsz.y < bsz.z and bsz.y < bsz.x:
            _apply_rot(obj, rx=math.pi * 0.5)
        _align_pod_upright(obj, align_obb_xy=False)
        bmin, bmax, bsz = _bounds(obj)
        obj.scale = (0.114 / max(0.01, bsz.x), 0.104 / max(0.01, bsz.y), 0.022 / max(0.005, bsz.z))
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bmin, bmax, _ = _bounds(obj)
        mid = (bmin + bmax) * 0.5
        obj.location = Vector((-mid.x, -mid.y, -bmax.z))
        bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
        _log_pod_alignment_metrics(obj, name)
    elif name == "DeckPod_Wing":
        if bsz.x < bsz.z and bsz.x < bsz.y:
            _apply_rot(obj, ry=math.pi * 0.5)
        elif bsz.y < bsz.z and bsz.y < bsz.x:
            _apply_rot(obj, rx=math.pi * 0.5)
        _align_pod_upright(obj, align_obb_xy=True)
        bmin, bmax, bsz = _bounds(obj)
        obj.scale = (0.256 / max(0.01, bsz.x), 0.094 / max(0.01, bsz.y), 0.020 / max(0.005, bsz.z))
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        bmin, bmax, _ = _bounds(obj)
        mid = (bmin + bmax) * 0.5
        obj.location = Vector((-mid.x, -mid.y, -bmax.z))
        bpy.ops.object.transform_apply(location=True, rotation=False, scale=False)
        _log_pod_alignment_metrics(obj, name)

    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    try:
        bpy.ops.object.shade_auto_smooth(angle=0.75)
    except Exception:
        bpy.ops.object.shade_smooth()

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(out_dir / "model.fbx"),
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
    print(f"[{name}] 静态规范化导出成功! faces={len(obj.data.polygons)}, tex={(out_dir / 'albedo.png').exists()}")
    return True


def main():
    args = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    targets = [a for a in args if a in TARGETS] or list(TARGETS)
    ok = 0
    for name in targets:
        if name == "ObsidianColossus":
            ok += 1 if process_colossus() else 0
        elif name == "ColossusHammer":
            ok += 1 if process_hammer() else 0
        elif name == "SkyDragon":
            ok += 1 if process_dragon() else 0
        else:
            ok += 1 if process_static(name) else 0
    print(f"[blender_assemble_mythic] 完成 {ok}/{len(targets)}")


if __name__ == "__main__":
    main()
