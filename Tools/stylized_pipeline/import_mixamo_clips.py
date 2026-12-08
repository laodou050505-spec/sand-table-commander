"""
Blender 5.2 Mixamo FBX 动作自动化提取、骨骼重定向与一键注入工具：
  - 将从 mixamo.com 下载的无皮肤/带皮肤 FBX 动作（Without Skin / With Skin）
    自动映射骨名到本工程标准 Mixamo 骨架（Root + mixamorig:* 23 骨）；
  - 按目标模型与源骨架的 mixamorig:Hips 高度比值等比缩放位移动画；
  - 可选 --in-place 自动消除水平 X/Y 轴斜坡漂移，保留垂直起伏；
  - 保留目标 FBX 的全部原有网格、骨骼、GripR/GripL/ShieldL 挂点与既有动作集，仅增补/更新指定动作片段。

用法示例：
  1. 自检目标骨架并干跑（不覆盖文件）：
     /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/stylized_pipeline/import_mixamo_clips.py -- \
       --target Assets/_WarTable/Resources/Mythic/ObsidianColossus/model.fbx --dry-run

  2. 为黑曜巨神注入咆哮与重砸动作：
     /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/stylized_pipeline/import_mixamo_clips.py -- \
       --target Assets/_WarTable/Resources/Mythic/ObsidianColossus/model.fbx \
       --clip Mixamo_ColossusRoar=ArtSource/MixamoClips/Mutant_Roaring.fbx \
       --clip Mixamo_ColossusSlam=ArtSource/MixamoClips/Standing_Melee_Attack_Downward.fbx

  3. 为全部士兵模型批量注入重剑劈砍、剑盾冲锋与胜利欢呼动作（移动类开 --in-place）：
     /Applications/Blender.app/Contents/MacOS/Blender -b -P Tools/stylized_pipeline/import_mixamo_clips.py -- \
       --all-troops --in-place \
       --clip Mixamo_GreatSwordSlash=ArtSource/MixamoClips/Great_Sword_Slash.fbx \
       --clip Mixamo_ShieldRun=ArtSource/MixamoClips/Sword_And_Shield_Run.fbx \
       --clip Mixamo_Victory=ArtSource/MixamoClips/Victory.fbx
"""
import argparse
import pathlib
import sys
import bpy

SCRIPT_DIR = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(SCRIPT_DIR))
import blender_assemble as ba

PROJ = ba.PROJ

TROOPS_DIR = PROJ / "Assets" / "_WarTable" / "Art" / "Models" / "Demo" / "troops"


def _resolve_bone_name(raw_name: str, valid_bones: set[str]) -> str | None:
    if raw_name in valid_bones:
        return raw_name
    clean = raw_name.lower().split(":")[-1].replace(".", "").replace(" ", "").replace("_", "")
    # 先尝试 BONE_ALIAS（无下划线键）
    clean_no_us = raw_name.lower().split(":")[-1].replace(".", "").replace(" ", "")
    mapped = ba.BONE_ALIAS.get(clean_no_us) or ba.BONE_ALIAS.get(clean)
    if mapped and mapped in valid_bones:
        return mapped
    # 兜底尾部匹配（兼容 Mixamo 导出带前缀如 mixamorig9:Hips 或 Character1_Hips）
    for ak, av in ba.BONE_ALIAS.items():
        if clean.endswith(ak) and av in valid_bones:
            return av
    return None


def _hips_world_z(arm_obj) -> float:
    for cand in ("mixamorig:Hips", "Hips", "hips", "Pelvis", "pelvis"):
        b = arm_obj.data.bones.get(cand)
        if b is not None:
            return abs(float(b.head_local.z * arm_obj.scale.z))
    # 退化兜底：查找名称结尾为 Hips 的骨骼
    for b in arm_obj.data.bones:
        if b.name.lower().endswith("hips"):
            return abs(float(b.head_local.z * arm_obj.scale.z))
    return 1.0


def _strip_horizontal_drift(fcurves, clip_len: float):
    """清除 mixamorig:Hips 水平两轴（index 0/1）的斜坡净位移漂移，保留垂直起步起伏。"""
    for fc in list(fcurves):
        dp = fc.data_path
        if 'pose.bones["mixamorig:Hips"]' not in dp or not dp.endswith(".location"):
            continue
        if fc.array_index not in (0, 1):
            continue
        keys = fc.keyframe_points
        if len(keys) < 2:
            continue
        v0 = float(fc.evaluate(0.0))
        v1 = float(fc.evaluate(clip_len))
        slope = (v1 - v0) / max(0.001, clip_len)
        mean = sum(float(kp.co.y) - slope * float(kp.co.x) for kp in keys) / len(keys)
        sub_mean = mean if abs(mean) > 0.25 else 0.0
        for kp in keys:
            t = float(kp.co.x)
            kp.co.y -= slope * t + sub_mean
            kp.handle_left.y -= slope * float(kp.handle_left.x) + sub_mean
            kp.handle_right.y -= slope * float(kp.handle_right.x) + sub_mean


def _import_clip_to_armature(clip_name: str, src_path: pathlib.Path, dst_arm, dst_hips_z: float, in_place: bool):
    if not src_path.exists():
        raise FileNotFoundError(f"Mixamo 动作文件不存在: {src_path}")

    prev_objs = set(bpy.data.objects)
    prev_acts = set(bpy.data.actions)
    ba.smart_import(src_path)
    imp_objs = set(bpy.data.objects) - prev_objs
    imp_acts = [a for a in (set(bpy.data.actions) - prev_acts) if not a.name.startswith("__")]

    src_arm = next((o for o in imp_objs if o.type == "ARMATURE"), None)
    src_hips_z = _hips_world_z(src_arm) if src_arm else 1.0
    k_hips = dst_hips_z / max(0.05, src_hips_z)

    # 选择关键帧/曲线最多的主动作
    best_act = None
    best_score = -1
    for act in imp_acts:
        n_fc = sum(len(fcs) for fcs in ba.get_action_fcurve_collections(act))
        if n_fc > best_score:
            best_score = n_fc
            best_act = act

    for act in list(imp_acts):
        if act is not best_act:
            bpy.data.actions.remove(act)
    for o in list(imp_objs):
        bpy.data.objects.remove(o, do_unlink=True)

    if best_act is None or best_score <= 0:
        raise RuntimeError(f"未能从 {src_path} 解析出有效骨骼动作曲线")

    valid_bones = {b.name for b in dst_arm.data.bones}
    target_act_name = f"Armature|{clip_name}"
    existing = bpy.data.actions.get(target_act_name)
    if existing and existing is not best_act:
        bpy.data.actions.remove(existing)
    best_act.name = target_act_name

    fcs_list = ba.get_action_fcurve_collections(best_act)
    kept_curves = 0
    for fcs in fcs_list:
        for fc in list(fcs):
            dp = fc.data_path
            if not dp.startswith('pose.bones["'):
                fcs.remove(fc)
                continue
            raw_b = dp.split('pose.bones["', 1)[1].split('"]', 1)[0]
            mapped_b = _resolve_bone_name(raw_b, valid_bones)
            if not mapped_b:
                fcs.remove(fc)
                continue
            if mapped_b != raw_b:
                fc.data_path = dp.replace(f'pose.bones["{raw_b}"]', f'pose.bones["{mapped_b}"]')
            if mapped_b == "mixamorig:Hips" and fc.data_path.endswith(".location") and abs(k_hips - 1.0) > 1e-4:
                for kp in fc.keyframe_points:
                    kp.co.y *= k_hips
                    kp.handle_left.y *= k_hips
                    kp.handle_right.y *= k_hips
            kept_curves += 1
        if in_place:
            f0, f1 = float(best_act.frame_range[0]), float(best_act.frame_range[1])
            _strip_horizontal_drift(fcs, max(0.001, f1 - f0))

    if kept_curves <= 0:
        bpy.data.actions.remove(best_act)
        raise RuntimeError(f"[{target_act_name}] 重定向后没有匹配到目标骨架的任何骨骼")

    best_act.use_fake_user = True
    return best_act, kept_curves, k_hips


def process_target(target_fbx: pathlib.Path, clips: list[tuple[str, pathlib.Path]], in_place: bool, dry_run: bool):
    if not target_fbx.exists():
        raise FileNotFoundError(f"目标 FBX 不存在: {target_fbx}")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(target_fbx))

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    empties = [o for o in bpy.data.objects if o.type == "EMPTY"]
    if not arm:
        raise RuntimeError(f"[{target_fbx.name}] 找不到骨架 ARMATURE")

    dst_hips_z = _hips_world_z(arm)
    orig_acts = [a for a in bpy.data.actions if not a.name.startswith("__")]
    for a in orig_acts:
        a.use_fake_user = True

    print(
        f"[MixamoRetarget] 目标={target_fbx.relative_to(PROJ)} | 骨骼数={len(arm.data.bones)} | "
        f"网格数={len(meshes)} | 挂点数={len(empties)} | 已有动作数={len(orig_acts)} | HipsZ={dst_hips_z:.3f}m"
    )

    if dry_run:
        if clips:
            for cname, cpath in clips:
                exists = cpath.exists()
                print(f"  [DryRun] 待注入片段: Armature|{cname} <= {cpath} (存在={exists})")
        else:
            sample = [a.name.split("|")[-1] for a in orig_acts[:10]]
            print(f"  [DryRun] 现有前10段动作示例: {sample}")
        return

    if not clips:
        print(f"[MixamoRetarget] 未指定任何 --clip，跳过覆盖导出: {target_fbx.name}")
        return

    added = []
    for cname, cpath in clips:
        act, n_curves, scale_ratio = _import_clip_to_armature(cname, cpath, arm, dst_hips_z, in_place)
        added.append((act.name, n_curves, scale_ratio))

    if not arm.animation_data:
        arm.animation_data_create()
    keep_idle = next((a for a in bpy.data.actions if "Ready" in a.name or "Stand" in a.name or "Idle" in a.name), orig_acts[0] if orig_acts else None)
    if keep_idle:
        arm.animation_data.action = keep_idle
        if hasattr(arm.animation_data, "action_slot") and getattr(keep_idle, "slots", None):
            arm.animation_data.action_slot = keep_idle.slots[0]

    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    for o in meshes + empties:
        o.select_set(True)
    bpy.context.view_layer.objects.active = arm

    path_mode = "STRIP" if "Resources/Mythic/" in str(target_fbx).replace("\\", "/") else "RELATIVE"
    bpy.ops.export_scene.fbx(
        filepath=str(target_fbx),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=True,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True,
        bake_anim_simplify_factor=0.0,
        path_mode=path_mode,
        embed_textures=False,
    )
    print(f"[MixamoRetarget] 导出成功 -> {target_fbx.name} | 注入结果: {added}")


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(description="Mixamo FBX 动作自动化重定向与注入工具")
    parser.add_argument("--target", action="append", default=[], help="目标 FBX 路径（可相对工程根）")
    parser.add_argument("--all-troops", action="store_true", help="批量注入 Assets/_WarTable/Art/Models/Demo/troops/*.fbx（排除 _lod1）")
    parser.add_argument("--clip", action="append", default=[], help="格式 ClipName=path/to/mixamo.fbx，可多次传入")
    parser.add_argument("--in-place", action="store_true", help="消除 Mixamo 移动动作水平漂移（奔跑/行走必开）")
    parser.add_argument("--dry-run", action="store_true", help="仅自检骨架信息与输入路径，不修改文件")
    args = parser.parse_args(argv)

    clips = []
    for item in args.clip:
        if "=" not in item:
            raise ValueError(f"--clip 参数格式必须为 ClipName=path.fbx，收到: {item}")
        k, v = item.split("=", 1)
        p = pathlib.Path(v)
        if not p.is_absolute():
            p = (PROJ / p).resolve()
        clips.append((k.strip(), p))

    targets = []
    for t in args.target:
        p = pathlib.Path(t)
        if not p.is_absolute():
            p = (PROJ / p).resolve()
        targets.append(p)
    if args.all_troops:
        for f in sorted(TROOPS_DIR.glob("*.fbx")):
            if not f.name.endswith("_lod1.fbx"):
                targets.append(f)

    if not targets:
        raise ValueError("请通过 --target <fbx> 或 --all-troops 指定至少一个目标模型")

    for tgt in targets:
        process_target(tgt, clips, args.in_place, args.dry_run)


if __name__ == "__main__":
    main()
