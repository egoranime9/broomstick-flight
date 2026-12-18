import sys, os, math
import bpy
from mathutils import Vector
D = sys.argv[sys.argv.index('--') + 1]
out = sys.argv[sys.argv.index('--') + 2]
bpy.ops.wm.open_mainfile(filepath=os.path.join(D, 'IronBall.blend'))
scene = bpy.context.scene
ball = bpy.data.objects['IronBall']

m = bpy.data.materials.new('Leather')
nt = m.node_tree; n = nt.nodes; l = nt.links
n.clear()
o = n.new('ShaderNodeOutputMaterial'); b = n.new('ShaderNodeBsdfPrincipled')
def img(name, nc=False):
    i = bpy.data.images.load(os.path.join(D, name))
    if nc: i.colorspace_settings.name = 'Non-Color'
    t = n.new('ShaderNodeTexImage'); t.image = i
    return t
a = img('IronBall_Albedo.png'); nm = img('IronBall_Normal.png', True); sm = img('IronBall_MetallicSmoothness.png', True); em = img('IronBall_Emission.png')
nmap = n.new('ShaderNodeNormalMap')
inv = n.new('ShaderNodeMath'); inv.operation = 'SUBTRACT'; inv.inputs[0].default_value = 1.0
l.new(a.outputs['Color'], b.inputs['Base Color'])
l.new(nm.outputs['Color'], nmap.inputs['Color']); l.new(nmap.outputs['Normal'], b.inputs['Normal'])
l.new(sm.outputs['Alpha'], inv.inputs[1]); l.new(inv.outputs[0], b.inputs['Roughness'])
sep = n.new('ShaderNodeSeparateColor'); l.new(sm.outputs['Color'], sep.inputs['Color']); l.new(sep.outputs[0], b.inputs['Metallic'])
l.new(em.outputs['Color'], b.inputs['Emission Color']); b.inputs['Emission Strength'].default_value = 6.0
l.new(b.outputs['BSDF'], o.inputs['Surface'])
ball.data.materials.append(m)

# второй мяч, повёрнутый гербом к камере
b2 = ball.copy(); scene.collection.objects.link(b2)
b2.location = (0.36, 0, 0); b2.rotation_euler = (0, 0, math.radians(-90 + 20))
ball.location = (0, 0, 0); ball.rotation_euler = (math.radians(35), 0, math.radians(30))

world = bpy.data.worlds.new('W'); scene.world = world
bg = world.node_tree.nodes['Background']; bg.inputs['Color'].default_value = (0.03, 0.035, 0.06, 1)
bpy.ops.object.light_add(type='AREA', location=(0.6, -0.8, 0.9)); L = bpy.context.active_object
L.data.energy = 60; L.data.size = 0.8
L.rotation_euler = (Vector((0.2, 0, 0)) - L.location).to_track_quat('-Z', 'Y').to_euler()
bpy.ops.object.light_add(type='AREA', location=(-0.8, 0.6, 0.3)); L2 = bpy.context.active_object
L2.data.energy = 15; L2.data.size = 1.0
L2.rotation_euler = (Vector((0.2, 0, 0)) - L2.location).to_track_quat('-Z', 'Y').to_euler()

cam_d = bpy.data.cameras.new('C'); cam = bpy.data.objects.new('C', cam_d); scene.collection.objects.link(cam)
scene.camera = cam; cam.location = (0.18, -1.0, 0.2)
cam.rotation_euler = (Vector((0.18, 0, 0)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
cam_d.lens = 55
scene.render.engine = 'CYCLES'; scene.cycles.device = 'CPU'; scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.render.resolution_x = 1100; scene.render.resolution_y = 650
scene.view_settings.view_transform = 'AgX'
scene.render.filepath = out
bpy.ops.render.render(write_still=True)
print('rendered')
