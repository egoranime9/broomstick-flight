import sys, os, math
import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index('--') + 1:]
D, out, view, mode = args[0], args[1], args[2], args[3]
bpy.ops.wm.open_mainfile(filepath=os.path.join(D, 'Arena.blend'))
scene = bpy.context.scene
crowd_path = os.path.join(D, 'Crowd.blend')
if os.path.exists(crowd_path):
    with bpy.data.libraries.load(crowd_path) as (src, dst):
        dst.objects = [n for n in src.objects if n.startswith('Arena_Crowd')]
    for o in dst.objects:
        scene.collection.objects.link(o)
    cm = bpy.data.materials.get('Arena_Crowd')
    if cm:
        n_ = cm.node_tree.nodes; l_ = cm.node_tree.links
        b_ = n_.get('Principled BSDF')
        t_ = n_.new('ShaderNodeTexImage'); t_.image = bpy.data.images.load(os.path.join(D, 'Crowd_Palette.png')); t_.interpolation = 'Closest'
        l_.new(t_.outputs['Color'], b_.inputs['Base Color']); b_.inputs['Roughness'].default_value = 0.95

def tex_mat(m, name, tint=(1, 1, 1)):
    nt = m.node_tree; n = nt.nodes; l = nt.links
    b = n.get('Principled BSDF')
    a = n.new('ShaderNodeTexImage'); a.image = bpy.data.images.load(os.path.join(D, name + '_Albedo.png'))
    nm = n.new('ShaderNodeTexImage'); nm.image = bpy.data.images.load(os.path.join(D, name + '_Normal.png')); nm.image.colorspace_settings.name = 'Non-Color'
    nmap = n.new('ShaderNodeNormalMap')
    mix = n.new('ShaderNodeMix'); mix.data_type = 'RGBA'; mix.blend_type = 'MULTIPLY'; mix.inputs['Factor'].default_value = 1
    l.new(a.outputs['Color'], mix.inputs[6]); mix.inputs[7].default_value = (*tint, 1)
    l.new(mix.outputs[2], b.inputs['Base Color'])
    l.new(nm.outputs['Color'], nmap.inputs['Color']); l.new(nmap.outputs['Normal'], b.inputs['Normal'])
    b.inputs['Roughness'].default_value = 0.85

def img_mat(m, file):
    nt = m.node_tree; n = nt.nodes; l = nt.links
    b = n.get('Principled BSDF')
    a = n.new('ShaderNodeTexImage'); a.image = bpy.data.images.load(os.path.join(D, file))
    l.new(a.outputs['Color'], b.inputs['Base Color'])
    b.inputs['Roughness'].default_value = 0.9

def emissive(m, color, strength):
    nt = m.node_tree; n = nt.nodes; l = nt.links
    n.clear()
    o = n.new('ShaderNodeOutputMaterial'); e = n.new('ShaderNodeEmission')
    e.inputs['Color'].default_value = (*color, 1); e.inputs['Strength'].default_value = strength
    l.new(e.outputs['Emission'], o.inputs['Surface'])

M = bpy.data.materials
tex_mat(M['Arena_Stone'], 'Arena_Stone')
tex_mat(M['Arena_Wood'], 'Arena_Wood')
tex_mat(M['Arena_PaintRed'], 'Arena_Wood', (1.6, 0.25, 0.22))
tex_mat(M['Arena_PaintGreen'], 'Arena_Wood', (0.3, 1.2, 0.4))
tex_mat(M['Arena_PaintNavy'], 'Arena_Wood', (0.35, 0.45, 1.3))
tex_mat(M['Arena_RoofRed'], 'Arena_Roof', (0.9, 0.15, 0.12))
tex_mat(M['Arena_RoofGreen'], 'Arena_Roof', (0.15, 0.55, 0.2))
tex_mat(M['Arena_RoofNavy'], 'Arena_Roof', (0.18, 0.22, 0.6))
for team in ('Red', 'Green', 'Navy'):
    img_mat(M[f'Arena_Banner{team}'], f'Banner_{team}.png')
    img_mat(M[f'Arena_Pennant{team}'], f'Pennant_{team}.png')
night = mode == 'night'
emissive(M['Arena_Windows'], (1.0, 0.65, 0.3), 6 if night else 2)
emissive(M['Arena_Fire'], (1.0, 0.45, 0.12), 25 if night else 6)
emissive(M['Arena_Lantern'], (1.0, 0.85, 0.55), 30 if night else 6)
emissive(M['Arena_Lines'], (0.8, 0.8, 0.75), 0.6 if night else 1.2)

# земля
bpy.ops.mesh.primitive_plane_add(size=1200, location=(0, 0, 0))
g = bpy.context.active_object
gm = bpy.data.materials.new('Grass'); gm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.04, 0.09, 0.025, 1)
g.data.materials.append(gm)

# заглушки колец
stone = M['Arena_Stone']
for sx in (-1, 1):
    for y, h in ((-9, 11), (0, 14), (9, 11)):
        bpy.ops.mesh.primitive_cylinder_add(radius=0.47, depth=h - 2.75, location=(sx * 68, y, (h - 2.75) / 2))
        bpy.context.active_object.data.materials.append(stone)
        bpy.ops.mesh.primitive_torus_add(major_radius=2.5, minor_radius=0.25, location=(sx * 68, y, h), rotation=(0, math.radians(90), 0))
        bpy.context.active_object.data.materials.append(stone)

for o in list(bpy.data.objects):
    if o.type == 'EMPTY' and o.name.startswith('LIGHT_'):
        L = bpy.data.lights.new(o.name, 'POINT')
        tower = o.name.startswith('LIGHT_Tower')
        L.energy = (60000 if tower else 45000) if night else 0
        L.color = (1.0, 0.7, 0.4) if tower else (1.0, 0.88, 0.65)
        L.shadow_soft_size = 1.0
        lo = bpy.data.objects.new(o.name + '_L', L); lo.location = o.location
        scene.collection.objects.link(lo)

world = bpy.data.worlds.new('W'); scene.world = world
bg = world.node_tree.nodes['Background']
if night:
    bg.inputs['Color'].default_value = (0.012, 0.018, 0.045, 1); bg.inputs['Strength'].default_value = 1
    bpy.ops.object.light_add(type='SUN', rotation=(math.radians(55), 0, math.radians(200)))
    bpy.context.active_object.data.energy = 0.25; bpy.context.active_object.data.color = (0.6, 0.7, 1)
else:
    bg.inputs['Color'].default_value = (0.5, 0.6, 0.75, 1); bg.inputs['Strength'].default_value = 0.7
    bpy.ops.object.light_add(type='SUN', rotation=(math.radians(45), math.radians(10), math.radians(30)))
    bpy.context.active_object.data.energy = 3

cam_d = bpy.data.cameras.new('C'); cam = bpy.data.objects.new('C', cam_d); scene.collection.objects.link(cam)
scene.camera = cam
views = {
    'aerial': ((150, -175, 120), (0, 0, 5), 24),
    'player': ((-30, -6, 2.2), (60, 10, 14), 16),
    'flying': ((-40, 20, 30), (30, -10, 12), 18),
    'stands': ((-8, 22, 8), (8, 56, 14), 22),
}
loc, tgt, lens = views[view]
cam.location = loc
cam.rotation_euler = (Vector(tgt) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
cam_d.lens = lens
cam_d.clip_end = 3000
scene.render.engine = 'CYCLES'; scene.cycles.device = 'CPU'; scene.cycles.samples = 20
scene.cycles.use_denoising = True
scene.render.resolution_x = 1280; scene.render.resolution_y = 720
scene.view_settings.view_transform = 'AgX'
scene.render.filepath = out
bpy.ops.render.render(write_still=True)
print('rendered')
