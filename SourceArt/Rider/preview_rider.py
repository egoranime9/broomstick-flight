import sys, os, math
import bpy
from mathutils import Vector
D = sys.argv[sys.argv.index('--') + 1]
out = sys.argv[sys.argv.index('--') + 2]
view = sys.argv[sys.argv.index('--') + 3] if len(sys.argv) > sys.argv.index('--') + 3 else 'front'
bpy.ops.wm.open_mainfile(filepath=os.path.join(D, 'Rider.blend'))
scene = bpy.context.scene
ROWS = 16
pal = bpy.data.images.load(os.path.join(D, 'Rider_Palette.png'))
nums = bpy.data.images.load(os.path.join(D, 'Rider_Numbers.png'))

def row_material(row):
    m = bpy.data.materials.new(f'Row{row}')
    nt = m.node_tree; n = nt.nodes; l = nt.links
    b = n['Principled BSDF']; b.inputs['Roughness'].default_value = 0.7
    tc = n.new('ShaderNodeTexCoord'); mp = n.new('ShaderNodeMapping')
    mp.inputs['Location'].default_value = (0, -row / ROWS, 0)
    t = n.new('ShaderNodeTexImage'); t.image = pal; t.interpolation = 'Closest'; t.extension = 'EXTEND'
    l.new(tc.outputs['UV'], mp.inputs['Vector']); l.new(mp.outputs['Vector'], t.inputs['Vector'])
    l.new(t.outputs['Color'], b.inputs['Base Color'])
    return m

def number_material(k):
    m = bpy.data.materials.new(f'Num{k}')
    nt = m.node_tree; n = nt.nodes; l = nt.links
    b = n['Principled BSDF']
    tc = n.new('ShaderNodeTexCoord'); mp = n.new('ShaderNodeMapping')
    mp.inputs['Location'].default_value = ((k % 4) * 0.25, -(k // 4) * 0.5, 0)
    t = n.new('ShaderNodeTexImage'); t.image = nums
    l.new(tc.outputs['UV'], mp.inputs['Vector']); l.new(mp.outputs['Vector'], t.inputs['Vector'])
    l.new(t.outputs['Color'], b.inputs['Base Color'])
    return m

src = {o.name: o for o in bpy.data.objects}
lineup = [('Chaser', 2, 0), ('Keeper', 9, 1), ('Beater', 4, 3), ('Seeker', 12, 6)]
for i, (role, row, num) in enumerate(lineup):
    offset = Vector(((i - 1.5) * 1.6, 0, 1.0))
    mat = row_material(row)
    parts = ['Rider_Body', 'Rider_Cape', 'Rider_Number', 'Rider_Broom']
    parts += ['Rider_Arm_L_Keeper', 'Rider_Arm_R_Keeper'] if role == 'Keeper' else ['Rider_Arm_L', 'Rider_Arm_R']
    if role == 'Beater': parts.append('Rider_Bat')
    if role == 'Seeker': parts.append('Rider_Goggles')
    for name in parts:
        o = src[name].copy(); o.data = src[name].data.copy()
        scene.collection.objects.link(o)
        o.location = src[name].location + offset
        o.data.materials.clear()
        o.data.materials.append(number_material(num) if name == 'Rider_Number' else mat)
for o in src.values(): o.hide_render = True

bpy.ops.mesh.primitive_plane_add(size=20, location=(0, 0, 0))
g = bpy.context.active_object
gm = bpy.data.materials.new('G'); gm.node_tree.nodes['Principled BSDF'].inputs['Base Color'].default_value = (0.05, 0.1, 0.03, 1)
g.data.materials.append(gm)
world = bpy.data.worlds.new('W'); scene.world = world
world.node_tree.nodes['Background'].inputs['Color'].default_value = (0.5, 0.55, 0.65, 1)
world.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.8
bpy.ops.object.light_add(type='SUN', rotation=(math.radians(50), 0, math.radians(30)))
bpy.context.active_object.data.energy = 3.5

cam_d = bpy.data.cameras.new('C'); cam = bpy.data.objects.new('C', cam_d); scene.collection.objects.link(cam)
scene.camera = cam
if view == 'front':
    cam.location = (2.0, -6.5, 2.2); target = Vector((0, 0, 1.25))
else:
    cam.location = (-2.5, 5.0, 2.4); target = Vector((0, 0, 1.25))
cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
cam_d.lens = 38
scene.render.engine = 'CYCLES'; scene.cycles.device = 'CPU'; scene.cycles.samples = 32; scene.cycles.use_denoising = True
scene.render.resolution_x = 1280; scene.render.resolution_y = 640
scene.view_settings.view_transform = 'AgX'
scene.render.filepath = out
bpy.ops.render.render(write_still=True)
print('rendered')
