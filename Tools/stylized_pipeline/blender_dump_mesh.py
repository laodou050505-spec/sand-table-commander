"""Blender 无头：导入兵种 rig.glb，把静止姿态（T 字）的世界坐标三角面 / UV / 面法线导出成 npz，供 grim_material_mask.py 投射。
用法：Blender -b --factory-startup -P blender_dump_mesh.py -- <rig.glb> <out.npz>"""
import sys

import bpy
import numpy as np

argv = sys.argv[sys.argv.index("--") + 1:]
glb, out = argv[0], argv[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
if open(glb, "rb").read(16).startswith(b"Kaydara"):   # Tripo 绑骨结果虽叫 rig.glb，实为 FBX
    bpy.ops.import_scene.fbx(filepath=glb)
else:
    bpy.ops.import_scene.gltf(filepath=glb)
for ob in bpy.data.objects:
    if ob.type == "ARMATURE":
        ob.data.pose_position = "REST"
bpy.context.view_layer.update()

dg = bpy.context.evaluated_depsgraph_get()
Vs, Fs, UVs, Ns = [], [], [], []
off = 0
for ob in bpy.data.objects:
    if ob.type != "MESH":
        continue
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    me.calc_loop_triangles()
    mw = np.array(ob.matrix_world)
    nv = len(me.vertices)
    co = np.empty(nv * 3, np.float32)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3]
    nt = len(me.loop_triangles)
    tv = np.empty(nt * 3, np.int32)
    me.loop_triangles.foreach_get("vertices", tv)
    tl = np.empty(nt * 3, np.int32)
    me.loop_triangles.foreach_get("loops", tl)
    uvl = me.uv_layers.active
    print(f"[dump] {ob.name}: verts={nv} tris={nt} uv_layers={[u.name for u in me.uv_layers]} active={uvl.name if uvl else None}")
    uv = np.empty(len(me.loops) * 2, np.float32)
    uvl.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)[tl].reshape(nt, 3, 2)
    tv = tv.reshape(nt, 3)
    a, b, c = co[tv[:, 0]], co[tv[:, 1]], co[tv[:, 2]]
    n = np.cross(b - a, c - a)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
    Vs.append(co); Fs.append(tv + off); UVs.append(uv); Ns.append(n)
    off += nv
    ev.to_mesh_clear()

V = np.concatenate(Vs)
print(f"[dump] bbox min={V.min(0)} max={V.max(0)}")
np.savez(out, verts=V, faces=np.concatenate(Fs), uvs=np.concatenate(UVs), fnormals=np.concatenate(Ns).astype(np.float32))
