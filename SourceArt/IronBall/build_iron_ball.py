"""
Чёрный чугунный мяч для уровня 4 (Broomstick Flight).
Геометрия: «куб-сфера» из 6 кожаных панелей, швы чуть утоплены. UV: каждая панель — своя клетка атласа 4x2.
Текстуры (кожа, швы со стежками, тиснёный герб) рисуются отдельно, в ball_textures.py.
"""
import math, os, sys
import bpy, bmesh
from mathutils import Vector

OUT = sys.argv[sys.argv.index('--') + 1]
os.makedirs(OUT, exist_ok=True)
R = 0.13           # радиус, м (диаметр 26 см)
N = 40             # сетка на панель
GROOVE = 0.065     # ширина обода в долях панели
DEPTH = -0.006     # обод выступает наружу, м

bpy.ops.wm.read_factory_settings(use_empty=True)

# 6 граней куба: (нормаль, ось u, ось v), клетка атласа (col, row)
FACES = [
    ((1, 0, 0), (0, 1, 0), (0, 0, 1), (0, 0)),
    ((-1, 0, 0), (0, -1, 0), (0, 0, 1), (1, 0)),
    ((0, 1, 0), (-1, 0, 0), (0, 0, 1), (2, 0)),
    ((0, -1, 0), (1, 0, 0), (0, 0, 1), (3, 0)),
    ((0, 0, 1), (0, 1, 0), (-1, 0, 0), (0, 1)),
    ((0, 0, -1), (0, 1, 0), (1, 0, 0), (1, 1)),
]

bm = bmesh.new()
uv_layer = bm.loops.layers.uv.new('UVMap')

def groove(a, b):
    """0 в середине панели, 1 прямо на шве."""
    d = min(a, 1 - a, b, 1 - b)
    t = max(0.0, min(1.0, (GROOVE - d) / 0.012))
    return t * t * (3 - 2 * t)

for normal, au, av, (col, row) in FACES:
    n, u, v = Vector(normal), Vector(au), Vector(av)
    grid = []
    for i in range(N + 1):
        line = []
        for j in range(N + 1):
            a, b = i / N, j / N
            # равноугловая раскладка — ячейки почти одинакового размера по всей сфере
            x = math.tan((a - 0.5) * math.pi / 2)
            y = math.tan((b - 0.5) * math.pi / 2)
            p = (n + u * x + v * y).normalized()
            r = R - DEPTH * groove(a, b)
            line.append((bm.verts.new(p * r), a, b))
        grid.append(line)
    for i in range(N):
        for j in range(N):
            quad = (grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1])
            f = bm.faces.new([q[0] for q in quad])
            for loop, (_, a, b) in zip(f.loops, quad):
                loop[uv_layer].uv = ((col + a) / 4.0, (row + b) / 2.0)

bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)   # швы общие — нормали непрерывные, UV раздельные
bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
me = bpy.data.meshes.new('IronBall')
bm.to_mesh(me)
bm.free()
for p in me.polygons:
    p.use_smooth = True
ob = bpy.data.objects.new('IronBall', me)
bpy.context.scene.collection.objects.link(ob)

bpy.ops.object.select_all(action='DESELECT')
ob.select_set(True)
bpy.context.view_layer.objects.active = ob
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, 'IronBall.fbx'), use_selection=True, object_types={'MESH'},
    apply_scale_options='FBX_SCALE_ALL', apply_unit_scale=True,
    axis_forward='-Z', axis_up='Y', bake_space_transform=True,
    mesh_smooth_type='OFF', add_leaf_bones=False, use_tspace=True, path_mode='STRIP')
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'IronBall.blend'))
print('faces', len(me.polygons), 'verts', len(me.vertices))
