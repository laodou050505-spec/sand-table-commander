"""棋子雕塑高清贴图第 1 步（Blender）。照封面主角 Tools/hero_hd_mesh.py 改的通用版（12-16 用户：“要达到封面雕像那样的质感”）。
雕塑展示时约 15 cm 高，单张 2048 的贴图密度就和封面主角（44 cm、两张 2048）差不多，所以这里只出一张。
  Blender -b -P Tools/sculpt_hd.py -- dump  <名称>     导出网格 → /tmp/sp8/hd/<名称>/mesh.npz
  python3 Tools/sculpt_atlas.py <名称>                 xatlas 展开 → newuv.npz
  Blender -b -P Tools/sculpt_hd.py -- build <名称>     套新坐标、导出 final/lod0.fbx；把原图颜色 / 遮蔽 / 位置 / 法线 / 掩码烘到新坐标 → *.npy
  之后：python3 Tools/sculpt_pbr.py <名称>
原来的 final/lod0.fbx 第一次运行时备份成 final/lod0_olduv.fbx（之后每次都从它出发，可重复跑）。"""
import os
import shutil
import sys
import bpy
import numpy as np

R = '/Users/ld/Documents/ChatGPT/WarTable/'
args = sys.argv[sys.argv.index('--') + 1:]
mode, name = args[0], args[1]
P2 = R + 'ArtSource/ModelsP2/' + name + '/'
OUT = '/tmp/sp8/hd/' + name + '/'
W = H = 2048
os.makedirs(OUT, exist_ok=True)
if not os.path.exists(P2 + 'final/lod0_olduv.fbx'):
    shutil.copy(P2 + 'final/lod0.fbx', P2 + 'final/lod0_olduv.fbx')

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=P2 + 'final/lod0_olduv.fbx')
ob = max([o for o in bpy.context.scene.objects if o.type == 'MESH'], key=lambda o: len(o.data.polygons))
me = ob.data
bpy.ops.object.select_all(action='DESELECT'); ob.select_set(True); bpy.context.view_layer.objects.active = ob
if not all(len(p.vertices) == 3 for p in me.polygons):
    bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.mesh.quads_convert_to_tris(); bpy.ops.object.mode_set(mode='OBJECT')
T = len(me.polygons)
tri = np.empty(T * 3, np.int32); me.polygons.foreach_get('vertices', tri); tri = tri.reshape(T, 3)
co = np.empty(len(me.vertices) * 3, np.float64); me.vertices.foreach_get('co', co); co = co.reshape(-1, 3)
mw = np.array(ob.matrix_world)
world = co @ mw[:3, :3].T + mw[:3, 3]
print('网格', ob.name, '顶点', len(co), '三角', T, '世界包围盒', world.min(0).round(3), world.max(0).round(3), flush=True)
if mode == 'dump':
    np.savez(OUT + 'mesh.npz', v=world, f=tri)
    print('已导出', OUT + 'mesh.npz')
    sys.exit(0)

# ───────── build：套新坐标
d = np.load(OUT + 'newuv.npz')
uv = d['uv'].astype(np.float64)
assert len(uv) == T, (len(uv), T)
while me.uv_layers: me.uv_layers.remove(me.uv_layers[0])
real = me.uv_layers.new(name='UVMap'); real.data.foreach_set('uv', uv.reshape(-1))
me.materials.clear(); me.materials.append(bpy.data.materials.new('sculpt'))
me.update()
me.uv_layers.active = real; real.active_render = True
bpy.ops.export_scene.fbx(filepath=P2 + 'final/lod0.fbx', use_selection=True, path_mode='STRIP', embed_textures=False, mesh_smooth_type='OFF',
                         apply_scale_options='FBX_SCALE_ALL', axis_forward='-Z', axis_up='Y', bake_space_transform=True, use_mesh_modifiers=True, add_leaf_bones=False)
print('已导出 final/lod0.fbx', flush=True)
for p in me.polygons: p.use_smooth = True

# ───────── 烘焙
sc = bpy.context.scene; sc.render.engine = 'CYCLES'; sc.cycles.device = 'CPU'
w = bpy.data.worlds.new('w'); sc.world = w
height = float(world[:, 2].max() - world[:, 2].min())
w.light_settings.distance = height * 0.06          # 甲片交叠、关节缝里才算被挡住


def bake(bname, kind, margin, samples, build=None):
    mat = bpy.data.materials.new(bname); mat.use_nodes = True; nt = mat.node_tree; nt.nodes.clear()
    o = nt.nodes.new('ShaderNodeOutputMaterial')
    sh = nt.nodes.new('ShaderNodeEmission' if build else 'ShaderNodeBsdfDiffuse'); nt.links.new(sh.outputs[0], o.inputs[0])
    if build: build(nt, sh)
    img = bpy.data.images.new(bname, W, H, float_buffer=True, alpha=True); img.colorspace_settings.name = 'Non-Color'
    it = nt.nodes.new('ShaderNodeTexImage'); it.image = img; nt.nodes.active = it
    me.materials.clear(); me.materials.append(mat)
    sc.cycles.samples = samples; b = sc.render.bake; b.margin = margin; b.use_selected_to_active = False
    bpy.ops.object.bake(type=kind)
    a = np.empty(W * H * 4, np.float32); img.pixels.foreach_get(a)
    a = a.reshape(H, W, 4)[::-1].copy()
    np.save(OUT + bname + '.npy', a); print('saved', bname, a.shape, float(a[..., :3].min()), float(a[..., :3].max()), flush=True)
    bpy.data.images.remove(img)


def white(nt, em): em.inputs[0].default_value = (1, 1, 1, 1)
def position(nt, em): nt.links.new(nt.nodes.new('ShaderNodeNewGeometry').outputs['Position'], em.inputs[0])
def normal(nt, em): nt.links.new(nt.nodes.new('ShaderNodeNewGeometry').outputs['Normal'], em.inputs[0])


bake('mask', 'EMIT', 0, 1, white)
bake('pos', 'EMIT', 8, 1, position)
bake('nrm', 'EMIT', 8, 1, normal)
bake('ao', 'AO', 8, 96)

# 原图颜色：Tripo 原始模型（8K 贴图）→ 新坐标。原模型的材质换成“把贴图当自发光”，烘出来就是贴图本身的颜色（线性），不带光照
bpy.ops.import_scene.gltf(filepath=P2 + 'model.glb')
src = [o for o in bpy.context.selected_objects if o.type == 'MESH']
sv = np.concatenate([np.array([o.matrix_world @ v.co for v in o.data.vertices]) for o in src])
print('原模型', [o.name for o in src], '世界包围盒', sv.min(0).round(3), sv.max(0).round(3), '重心偏移', (sv.mean(0) - world.mean(0)).round(4), flush=True)
for o in src:
    for m in o.data.materials:
        nt = m.node_tree; tex = next(n for n in nt.nodes if n.type == 'TEX_IMAGE'); out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
        print('原贴图', tex.image.size[:], tex.image.colorspace_settings.name, flush=True)
        em = nt.nodes.new('ShaderNodeEmission'); nt.links.new(tex.outputs['Color'], em.inputs[0]); nt.links.new(em.outputs[0], out.inputs['Surface'])
bpy.ops.object.select_all(action='DESELECT')
for o in src: o.select_set(True)
ob.select_set(True); bpy.context.view_layer.objects.active = ob
mat = bpy.data.materials.new('rawbake'); mat.use_nodes = True; nt = mat.node_tree
img = bpy.data.images.new('raw', W, H, float_buffer=True, alpha=True); img.colorspace_settings.name = 'Non-Color'
it = nt.nodes.new('ShaderNodeTexImage'); it.image = img; nt.nodes.active = it
me.materials.clear(); me.materials.append(mat)
sc.cycles.samples = 1; b = sc.render.bake; b.margin = 0; b.use_selected_to_active = True; b.use_clear = True
b.cage_extrusion = 0.012 * height; b.max_ray_distance = 0.035 * height
bpy.ops.object.bake(type='EMIT')
a = np.empty(W * H * 4, np.float32); img.pixels.foreach_get(a)
a = a.reshape(H, W, 4)[::-1].copy()
np.save(OUT + 'raw.npy', a); print('saved raw', a.shape, '命中率(透明度>0.5) %.3f' % float((a[..., 3] > 0.5).mean()), flush=True)
print('完成 height=', height)
