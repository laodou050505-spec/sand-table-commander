"""
棋子库货架用的低精度雕塑（12-17 用户反馈“以后几千个棋子”：货架上摆低精度，拿上转台才加载高精度）。
用法：Blender -b -P Tools/sculpt_lo.py -- Sculpt_<id> [目标三角面数，默认 5000]
  输入  ArtSource/ModelsP2/Sculpt_<id>/final/lod0.fbx（sculpt_hd 重展 UV 之后的那份，3 万面）
  输出  ArtSource/ModelsP2/Sculpt_<id>/final/lod_lo.fbx（坍缩减面，UV 保留，贴图坐标和高精度版同一套）
贴图缩小在 sculpt_lo_tex.py（不用 Blender）。
"""
import sys, bpy

argv = sys.argv[sys.argv.index('--') + 1:]
name = argv[0]
target = int(argv[1]) if len(argv) > 1 else 5000
import os
root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'ArtSource', 'ModelsP2', name, 'final') + '/'   # 工程根 = Tools 的上一级

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=root + 'lod0.fbx')
meshes = [o for o in bpy.context.scene.objects if o.type == 'MESH']
tris0 = 0
for o in meshes:
    tris0 += sum(len(p.vertices) - 2 for p in o.data.polygons)
ratio = min(1.0, target / max(tris0, 1))
for o in meshes:
    bpy.context.view_layer.objects.active = o
    m = o.modifiers.new('lo', 'DECIMATE')
    m.decimate_type = 'COLLAPSE'; m.ratio = ratio; m.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=m.name)
tris1 = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in meshes)
bpy.ops.object.select_all(action='SELECT')
# 导出参数和 sculpt_hd.py 导出 lod0.fbx 时完全一样（坐标轴 / 缩放一致，Unity 里两档才能严丝合缝地互换）
bpy.ops.export_scene.fbx(filepath=root + 'lod_lo.fbx', use_selection=True, path_mode='STRIP', embed_textures=False, mesh_smooth_type='OFF',
                         apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y', bake_space_transform=True, use_mesh_modifiers=True,
                         add_leaf_bones=False, bake_anim=False)
print('SCULPT_LO %s %d -> %d tris (ratio %.3f)' % (name, tris0, tris1, ratio))
