"""Превью: собираем кольцо из модулей как в игре и рендерим Cycles с запечёнными текстурами."""
import sys, os, math
import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
D = args[0]
team = args[1] if len(args) > 1 else 'Red'
outfile = args[2] if len(args) > 2 else os.path.join(D, 'preview.png')
mode = args[3] if len(args) > 3 else 'day'
cam_spec = args[4] if len(args) > 4 else 'full'

bpy.ops.wm.open_mainfile(filepath=os.path.join(D, 'StoneHoop.blend'))
scene = bpy.context.scene
ob = bpy.data.objects

def img(name, noncolor=False):
    i = bpy.data.images.load(os.path.join(D, name), check_existing=True)
    if noncolor:
        i.colorspace_settings.name = 'Non-Color'
    return i

# ---- материалы как в Unity ----
def stone_mat():
    m = bpy.data.materials.new('StonePreview')
    nt = m.node_tree; n = nt.nodes; l = nt.links
    n.clear()
    out = n.new('ShaderNodeOutputMaterial'); b = n.new('ShaderNodeBsdfPrincipled')
    a = n.new('ShaderNodeTexImage'); a.image = img('StoneHoop_Albedo.png')
    r = n.new('ShaderNodeTexImage'); r.image = img('StoneHoop_Rough.png', True)
    nm = n.new('ShaderNodeTexImage'); nm.image = img('StoneHoop_Normal.png', True)
    nmap = n.new('ShaderNodeNormalMap')
    l.new(a.outputs['Color'], b.inputs['Base Color'])
    l.new(r.outputs['Color'], b.inputs['Roughness'])
    l.new(nm.outputs['Color'], nmap.inputs['Color'])
    l.new(nmap.outputs['Normal'], b.inputs['Normal'])
    l.new(b.outputs['BSDF'], out.inputs['Surface'])
    return m

def simple(name, color, metal=0.0, rough=0.5, tex=None):
    m = bpy.data.materials.new(name)
    nt = m.node_tree; n = nt.nodes; l = nt.links
    b = n.get('Principled BSDF') or n.new('ShaderNodeBsdfPrincipled')
    out = n.get('Material Output') or n.new('ShaderNodeOutputMaterial')
    b.inputs['Base Color'].default_value = color
    b.inputs['Metallic'].default_value = metal
    b.inputs['Roughness'].default_value = rough
    if tex:
        t = n.new('ShaderNodeTexImage'); t.image = img(tex)
        l.new(t.outputs['Color'], b.inputs['Base Color'])
    l.new(b.outputs['BSDF'], out.inputs['Surface'])
    return m

def glow(color, strength):
    m = bpy.data.materials.new('Glow')
    nt = m.node_tree; n = nt.nodes; l = nt.links
    n.clear()
    out = n.new('ShaderNodeOutputMaterial'); e = n.new('ShaderNodeEmission')
    e.inputs['Color'].default_value = color; e.inputs['Strength'].default_value = strength
    l.new(e.outputs['Emission'], out.inputs['Surface'])
    return m

stone = stone_mat()
iron = simple('Iron', (0.05, 0.045, 0.04, 1), 0.85, 0.42)
banner = simple('Banner', (1, 1, 1, 1), 0, 0.8, f'Banner_{team}.png')
pennant = simple('Pennant', (1, 1, 1, 1), 0, 0.8, f'Pennant_{team}.png')

def assign(o, m):
    o.data.materials.clear(); o.data.materials.append(m)

H = 11.0                          # высота центра кольца, как у крайних колец
CAP_BOTTOM = -3.85
for name in ['Hoop_Top_Stone', 'Hoop_Base', 'Hoop_Drum_A', 'Hoop_Drum_B', 'Hoop_Drum_C']:
    assign(ob[name], stone)
assign(ob['Hoop_Top_Metal'], iron)
assign(ob['Hoop_Banners'], banner)
assign(ob['Hoop_Pennant'], pennant)
for name in ['Hoop_Top_Stone', 'Hoop_Top_Metal', 'Hoop_Banners', 'Hoop_Pennant']:
    ob[name].location = (0, 0, H)

# колонна из барабанов, как в игре
col_bottom, col_top = 0.9, H + CAP_BOTTOM
n = max(1, round(col_top - col_bottom))
hgt = (col_top - col_bottom) / n
drums = [ob['Hoop_Drum_A'], ob['Hoop_Drum_B'], ob['Hoop_Drum_C']]
order = [0, 1, 0, 2, 0, 1, 2, 0, 1]
for i in range(n):
    src = drums[order[i % len(order)]]
    c = src.copy(); c.data = src.data
    scene.collection.objects.link(c)
    c.location = (0, 0, col_bottom + i * hgt)
    c.rotation_euler = (0, 0, i * 1.3)
    c.scale = (1, 1, hgt)
for d in drums:
    d.hide_render = True

# светящиеся вставки (как FlightRing): два тора на гранях кольца
def torus(name, y, mat):
    bpy.ops.mesh.primitive_torus_add(major_radius=2.5, minor_radius=0.045, major_segments=96, minor_segments=10,
                                     location=(0, y, H), rotation=(math.radians(90), 0, 0))
    o = bpy.context.active_object; o.name = name; assign(o, mat)
gm = glow((1.0, 0.72, 0.25, 1), 18 if mode == 'night' else 6)
torus('glowF', -0.275, gm); torus('glowB', 0.275, gm)

# земля
bpy.ops.mesh.primitive_plane_add(size=60, location=(0, 0, 0))
g = bpy.context.active_object
assign(g, simple('Grass', (0.05, 0.11, 0.03, 1), 0, 0.95))

# свет
world = bpy.data.worlds.new('W'); scene.world = world
bg = world.node_tree.nodes.get('Background')
if mode == 'night':
    bg.inputs['Color'].default_value = (0.01, 0.015, 0.04, 1); bg.inputs['Strength'].default_value = 1.0
    bpy.ops.object.light_add(type='SUN', rotation=(math.radians(60), 0, math.radians(200)))
    bpy.context.active_object.data.energy = 0.6
    bpy.context.active_object.data.color = (0.6, 0.7, 1.0)
    bpy.ops.object.light_add(type='POINT', location=(0, -1.0, H))
    bpy.context.active_object.data.energy = 900
    bpy.context.active_object.data.color = (1.0, 0.75, 0.4)
else:
    bg.inputs['Color'].default_value = (0.5, 0.6, 0.75, 1); bg.inputs['Strength'].default_value = 0.6
    bpy.ops.object.light_add(type='SUN', rotation=(math.radians(50), math.radians(10), math.radians(35)))
    bpy.context.active_object.data.energy = 3.5

# камера
cam_data = bpy.data.cameras.new('Cam'); cam = bpy.data.objects.new('Cam', cam_data)
scene.collection.objects.link(cam); scene.camera = cam
specs = {
    'full': ((11.5, -18.5, 8.0), (0, 0, 7.0), 40),
    'top':  ((3.2, -6.8, H + 1.4), (0, 0, H + 0.4), 40),
    'base': ((2.6, -4.2, 1.6), (0, 0, 1.0), 45),
    'cap':  ((2.2, -4.0, H - 3.6), (0, 0, H - 3.9), 45),
}
loc, target, lens = specs[cam_spec]
cam.location = loc
cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
cam_data.lens = lens

scene.render.engine = 'CYCLES'
scene.cycles.device = 'CPU'
scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.render.resolution_x = 900
scene.render.resolution_y = 1100 if cam_spec == 'full' else 800
scene.render.filepath = outfile
scene.view_settings.view_transform = 'AgX'
bpy.ops.render.render(write_still=True)
print('rendered', outfile)
