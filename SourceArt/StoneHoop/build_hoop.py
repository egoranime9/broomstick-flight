"""
Каменное кольцо на колонне для уровня 2 (Broomstick Flight).
Blender (bpy) скрипт: модели -> UV -> запекание текстур камня -> FBX + превью.
Оси Blender: Z вверх, кольцо в плоскости XZ (пролёт вдоль Y).
"""
import math, random, sys, os
import bpy, bmesh
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index('--') + 1] if '--' in sys.argv else '/tmp/claude-0/hoop/out'
BAKE_SIZE = int(os.environ.get('BAKE_SIZE', '4096'))
BAKE_SAMPLES = int(os.environ.get('BAKE_SAMPLES', '24'))
os.makedirs(OUT, exist_ok=True)
random.seed(7)

# ---------------- размеры (м) ----------------
R_IN, R_OUT, DEPTH = 2.25, 2.75, 0.55       # кольцо из клиньев
N_BLOCKS = 20
GAP = 0.022                                  # шов между клиньями
KEY_EXTRA = 0.24                             # замковый камень выступает наружу
CAP_TOP = -R_OUT + 0.10                      # верх капители (кольцо чуть утоплено)
CAP_BOTTOM = CAP_TOP - 1.2                   # отсюда вниз идёт колонна  (= -3.85)
DRUM_R, DRUM_H = 0.46, 1.0
CAP_W, CAP_D = 1.6, 1.2                      # плита капители
BASE_TOP = 0.9

# ---------------- очистка сцены ----------------
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene


def new_object(name, bm):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    scene.collection.objects.link(ob)
    return ob


def add_modifier_bevel(ob, width, segments=2, angle=40):
    m = ob.modifiers.new('Bevel', 'BEVEL')
    m.width = width
    m.segments = segments
    m.limit_method = 'ANGLE'
    m.angle_limit = math.radians(angle)
    m.profile = 0.6
    m.miter_outer = 'MITER_ARC'
    return m


def apply_all(ob):
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    for m in list(ob.modifiers):
        bpy.ops.object.modifier_apply(modifier=m.name)


def join(objs, name):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = name
    ob.data.name = name
    return ob


def smooth_by_angle(ob, deg=32):
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(deg))


# ---------- примитивы через bmesh ----------
def bm_sector(r_in, r_out, a0, a1, y0, y1, segs):
    """Клин кольца: дуга a0..a1 в плоскости XZ, толщина по Y от y0 до y1."""
    bm = bmesh.new()
    ring_front, ring_back = [], []
    pts = []
    for i in range(segs + 1):
        a = a0 + (a1 - a0) * i / segs
        pts.append((r_out * math.cos(a), r_out * math.sin(a)))
    for i in range(segs, -1, -1):
        a = a0 + (a1 - a0) * i / segs
        pts.append((r_in * math.cos(a), r_in * math.sin(a)))
    for (x, z) in pts:
        ring_front.append(bm.verts.new((x, y0, z)))
        ring_back.append(bm.verts.new((x, y1, z)))
    n = len(pts)
    bm.faces.new(ring_front[::-1])
    bm.faces.new(ring_back)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((ring_front[i], ring_front[j], ring_back[j], ring_back[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def bm_box(sx, sy, sz, center=(0, 0, 0)):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    bmesh.ops.scale(bm, vec=(sx, sy, sz), verts=bm.verts)
    bmesh.ops.translate(bm, vec=center, verts=bm.verts)
    return bm


def bm_cylinder(r1, r2, h, segs=16, z0=0.0, cap=True):
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=cap, cap_tris=False, segments=segs, radius1=r1, radius2=r2, depth=h)
    bmesh.ops.translate(bm, vec=(0, 0, z0 + h / 2), verts=bm.verts)
    return bm


def bm_torus(R, r, seg=48, side=12, z=0.0, axis='Z'):
    bm = bmesh.new()
    verts = []
    for i in range(seg):
        u = 2 * math.pi * i / seg
        row = []
        for j in range(side):
            v = 2 * math.pi * j / side
            rr = R + r * math.cos(v)
            p = Vector((rr * math.cos(u), rr * math.sin(u), r * math.sin(v)))
            if axis == 'Y':
                p = Vector((p.x, p.z, p.y))
            p.z += z if axis == 'Z' else 0
            row.append(bm.verts.new(p))
        verts.append(row)
    for i in range(seg):
        for j in range(side):
            a, b = verts[i][j], verts[(i + 1) % seg][j]
            c, d = verts[(i + 1) % seg][(j + 1) % side], verts[i][(j + 1) % side]
            bm.faces.new((a, b, c, d))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return bm


def jitter_object(ob, amount, seed):
    """Лёгкая неровность — камень тёсан вручную."""
    rnd = random.Random(seed)
    for v in ob.data.vertices:
        n = v.normal
        k = (math.sin(v.co.x * 7.1 + seed) + math.sin(v.co.y * 5.3 + seed * 2) + math.sin(v.co.z * 6.7 + seed * 3)) / 3
        v.co += n * (k * amount + rnd.uniform(-amount, amount) * 0.3)


# =====================================================================
# 1. ВЕРХ: кольцо из клиньев + замковый камень + капитель
# =====================================================================
stone_parts = []
step = 2 * math.pi / N_BLOCKS
key_index = N_BLOCKS // 4          # блок сверху (90°)
for i in range(N_BLOCKS):
    a_mid = math.pi / 2 + (i - key_index) * step
    half = step / 2 - GAP / R_OUT
    rin = R_IN + random.uniform(-0.01, 0.01)
    rout = R_OUT + random.uniform(-0.03, 0.03)
    d = DEPTH / 2 + random.uniform(-0.025, 0.02)
    if i == key_index:
        # Замковый камень: шире, выступает наружу и вперёд/назад
        half = step * 0.62
        rout = R_OUT + KEY_EXTRA
        d = DEPTH / 2 + 0.08
    bm = bm_sector(rin, rout, a_mid - half, a_mid + half, -d, d, 6)
    ob = new_object(f'blk{i}', bm)
    # небольшой поворот/сдвиг каждого клина
    ob.rotation_euler = (0, math.radians(random.uniform(-0.5, 0.5)), 0)
    ob.location = (0, random.uniform(-0.012, 0.012), 0)
    add_modifier_bevel(ob, 0.028 if i != key_index else 0.04, 3)
    apply_all(ob)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    stone_parts.append(ob)

# Медальоны на замковом камне (спереди и сзади)
for side in (-1, 1):
    bm = bm_cylinder(0.17, 0.17, 0.05, 24)
    bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=Matrix.Rotation(math.radians(90), 3, 'X'))
    ob = new_object('medal', bm)
    ob.location = (0, side * (DEPTH / 2 + 0.08 + 0.02), R_OUT + 0.05)
    add_modifier_bevel(ob, 0.018, 3, 30)
    apply_all(ob)
    bpy.ops.object.transform_apply(location=True)
    stone_parts.append(ob)
    # кольцо-рельеф внутри медальона
    bm = bm_torus(0.1, 0.018, 32, 8, axis='Y')
    ob = new_object('medal_ring', bm)
    ob.location = (0, side * (DEPTH / 2 + 0.08 + 0.05), R_OUT + 0.05)
    bpy.ops.object.select_all(action='DESELECT')
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.object.transform_apply(location=True)
    stone_parts.append(ob)

# Сердечник-раствор между клиньями (чтобы сквозь швы не было видно неба)
bm = bm_sector(R_IN + 0.05, R_OUT - 0.05, 0, 2 * math.pi - 0.0001, -DEPTH / 2 + 0.06, DEPTH / 2 - 0.06, 72)
core = new_object('core', bm)
stone_parts.append(core)

# Капитель: плита + полка + расширение к колонне + «сёдла», обнимающие кольцо
cap = []
bm = bm_box(CAP_W, CAP_D, 0.32, (0, 0, CAP_TOP - 0.16))
cap.append(new_object('cap_slab', bm))
bm = bm_box(CAP_W - 0.25, CAP_D - 0.18, 0.18, (0, 0, CAP_TOP - 0.32 - 0.09))
cap.append(new_object('cap_shelf', bm))
bm = bm_cylinder(DRUM_R + 0.04, 0.66, 0.5, 20, CAP_BOTTOM + 0.2)
cap.append(new_object('cap_flare', bm))
bm = bm_cylinder(DRUM_R + 0.07, DRUM_R + 0.07, 0.2, 20, CAP_BOTTOM)
cap.append(new_object('cap_neck', bm))
for side in (-1, 1):
    # опорные «сёдла» по бокам низа кольца
    a = math.radians(-90 + side * 22)
    bm = bm_sector(R_OUT - 0.2, R_OUT + 0.2, a - math.radians(12), a + math.radians(12), -DEPTH / 2 - 0.07, DEPTH / 2 + 0.07, 4)
    cap.append(new_object('saddle', bm))
for ob in cap:
    add_modifier_bevel(ob, 0.03, 3)
    apply_all(ob)
stone_parts += cap

top_stone = join(stone_parts, 'Hoop_Top_Stone')
jitter_object(top_stone, 0.006, 3)
smooth_by_angle(top_stone)

# Металл: навершие, флагшток, перекладины для знамён
metal = []
KEY_TOP = R_OUT + KEY_EXTRA
bm = bm_cylinder(0.09, 0.07, 0.12, 16, KEY_TOP - 0.02)
metal.append(new_object('collar', bm))
bm = bm_cylinder(0.032, 0.026, 2.1, 12, KEY_TOP + 0.08)
metal.append(new_object('pole', bm))
bm = bmesh.new()
bmesh.ops.create_uvsphere(bm, u_segments=16, v_segments=10, radius=0.07)
bmesh.ops.translate(bm, vec=(0, 0, KEY_TOP + 2.2), verts=bm.verts)
metal.append(new_object('knob', bm))
bm = bm_cylinder(0.05, 0.0, 0.22, 12, KEY_TOP + 2.25)
metal.append(new_object('spike', bm))
for side in (-1, 1):
    y = side * (CAP_D / 2 + 0.07)
    # горизонтальная перекладина для знамени + шарики на концах
    bm = bm_cylinder(0.022, 0.022, 0.78, 10)
    bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=Matrix.Rotation(math.radians(90), 3, 'Y'))
    bmesh.ops.translate(bm, vec=(-0.39, y, CAP_TOP - 0.27), verts=bm.verts)
    metal.append(new_object('rod', bm))
    for x in (-0.4, 0.4):
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=10, v_segments=6, radius=0.04)
        bmesh.ops.translate(bm, vec=(x, y, CAP_TOP - 0.27), verts=bm.verts)
        metal.append(new_object('rod_knob', bm))
    # кронштейны, держащие перекладину
    for x in (-0.3, 0.3):
        bm = bm_box(0.04, 0.08, 0.05, (x, side * (CAP_D / 2 + 0.035), CAP_TOP - 0.27))
        metal.append(new_object('bracket', bm))
# Железные стяжки, обхватывающие кольцо, с заклёпками
for ang_deg in (45, 135, 225, 315):
    a = math.radians(ang_deg)
    half = math.radians(2.2)
    bm = bm_sector(R_IN - 0.03, R_OUT + 0.045, a - half, a + half, -DEPTH / 2 - 0.045, DEPTH / 2 + 0.045, 2)
    metal.append(new_object('strap', bm))
    for side in (-1, 1):
        for rr in (R_IN + 0.12, R_OUT - 0.12):
            bm = bmesh.new()
            bmesh.ops.create_uvsphere(bm, u_segments=8, v_segments=5, radius=0.028)
            bmesh.ops.translate(bm, vec=(rr * math.cos(a), side * (DEPTH / 2 + 0.05), rr * math.sin(a)), verts=bm.verts)
            metal.append(new_object('rivet', bm))
top_metal = join(metal, 'Hoop_Top_Metal')
smooth_by_angle(top_metal, 40)

# =====================================================================
# 2. ФЛАГИ (сетки с UV 0..1, толщина через Solidify — нормальные с обеих сторон)
# =====================================================================
def flag_grid(name, nu, nv, fn):
    """fn(u, v) -> Vector — положение вершины; UV = (u, v)."""
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new('UVMap')
    grid = [[bm.verts.new(fn(i / nu, j / nv)) for j in range(nv + 1)] for i in range(nu + 1)]
    for i in range(nu):
        for j in range(nv):
            f = bm.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
            for loop, (a, b) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                loop[uv_layer].uv = (a / nu, b / nv)
    ob = new_object(name, bm)
    m = ob.modifiers.new('Solidify', 'SOLIDIFY')
    m.thickness = 0.008
    m.offset = 0
    apply_all(ob)
    for p in ob.data.polygons:
        p.use_smooth = True
    return ob

# Вымпел-«ласточкин хвост» на флагштоке: от шеста вдоль +X
P_LEN, P_H, P_Z = 1.55, 0.62, KEY_TOP + 1.45
def pennant(u, v):
    taper = 1.0 - 0.35 * u
    z = P_Z + (v - 0.5) * P_H * taper
    x = 0.04 + u * P_LEN
    notch = 0.38 * (1.0 - abs(2 * v - 1)) * max(0.0, (u - 0.6) / 0.4)
    x -= notch * P_LEN * 0.25 * (u ** 4) * 4 if u > 0.6 else 0
    # лёгкая волна, чтобы в статике не был плоским
    y = 0.04 * math.sin(u * 5.0) * u
    return Vector((x, y, z))
pen = flag_grid('Hoop_Pennant', 28, 8, pennant)

# Знамёна спереди и сзади капители: висят с перекладины, низ клином
B_W, B_L = 0.66, 2.7
banners = []
for side in (-1, 1):
    y0 = side * (CAP_D / 2 + 0.075)
    def banner(u, v, y0=y0, side=side):
        x = (u - 0.5) * B_W
        z = CAP_TOP - 0.29 - (1 - v) * B_L
        point = 0.32 * (1 - abs(2 * u - 1))
        if v < 0.02:
            z -= point
        else:
            z -= point * max(0.0, 1 - v / 0.12) if v < 0.12 else 0
        y = y0 + side * 0.03 * math.sin(v * 3.0) * (1 - v)
        return Vector((x, y, z))
    banners.append(flag_grid(f'banner{side}', 8, 22, banner))
ban = join(banners, 'Hoop_Banners')

# =====================================================================
# 3. БАРАБАНЫ КОЛОННЫ (3 варианта, высота 1 м, начало координат внизу)
# =====================================================================
def drum(name, variant, seed):
    parts = []
    r = DRUM_R + random.uniform(-0.008, 0.008)
    bm = bm_cylinder(r, r * 0.985, DRUM_H - 0.01, 20, 0.005)
    parts.append(new_object(name + '_body', bm))
    if variant == 1:
        # резной поясок посередине
        bm = bm_torus(r + 0.015, 0.035, 40, 8, z=DRUM_H * 0.5)
        parts.append(new_object(name + '_band', bm))
    for p in parts[:1]:
        add_modifier_bevel(p, 0.035, 3, 30)
        apply_all(p)
    ob = join(parts, name) if len(parts) > 1 else parts[0]
    ob.name = name
    ob.data.name = name
    jitter_object(ob, 0.008 if variant != 2 else 0.018, seed)
    if variant == 2:
        # выщербленный верхний край
        for v in ob.data.vertices:
            if v.co.z > DRUM_H - 0.08 and random.random() < 0.35:
                v.co.z -= random.uniform(0.0, 0.035)
                v.co.x *= 0.985
                v.co.y *= 0.985
    smooth_by_angle(ob, 35)
    return ob

drums = [drum('Hoop_Drum_A', 0, 11), drum('Hoop_Drum_B', 1, 12), drum('Hoop_Drum_C', 2, 13)]

# =====================================================================
# 4. ОСНОВАНИЕ: ступенчатый постамент + база колонны + обломки вокруг
# =====================================================================
base_parts = []
bm = bm_box(2.4, 2.4, 0.55, (0, 0, -0.2 + 0.275))       # нижняя ступень (утоплена в землю)
base_parts.append(new_object('step1', bm))
bm = bm_box(1.8, 1.8, 0.38, (0, 0, 0.35 + 0.19))
base_parts.append(new_object('step2', bm))
bm = bm_cylinder(0.72, 0.6, 0.13, 24, 0.73)
base_parts.append(new_object('plinth_round', bm))
bm = bm_torus(0.53, 0.07, 48, 10, z=0.86)
base_parts.append(new_object('torus_molding', bm))
for p in base_parts[:3]:
    add_modifier_bevel(p, 0.04, 3)
    apply_all(p)
# сколотый угол нижней ступени
for v in base_parts[0].data.vertices:
    if v.co.x > 1.0 and v.co.y > 1.0 and v.co.z > 0.2:
        v.co.z -= 0.09
        v.co.x -= 0.04
# обломки
rnd = random.Random(21)
for k in range(6):
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=1.0)
    for v in bm.verts:
        v.co *= 1 + rnd.uniform(-0.25, 0.25)
    s = rnd.uniform(0.08, 0.2)
    bmesh.ops.scale(bm, vec=(s * rnd.uniform(1, 1.8), s, s * rnd.uniform(0.5, 0.9)), verts=bm.verts)
    ang = rnd.uniform(0, 2 * math.pi)
    dist = rnd.uniform(1.45, 2.0)
    bmesh.ops.rotate(bm, verts=bm.verts, cent=(0, 0, 0), matrix=Matrix.Rotation(rnd.uniform(0, 3), 3, 'Z'))
    bmesh.ops.translate(bm, vec=(math.cos(ang) * dist, math.sin(ang) * dist, s * 0.3), verts=bm.verts)
    base_parts.append(new_object('rubble', bm))
base = join(base_parts, 'Hoop_Base')
jitter_object(base, 0.008, 5)
smooth_by_angle(base, 35)

# =====================================================================
# 5. МАТЕРИАЛ КАМНЯ (процедурный, для запекания) + UV
# =====================================================================
stone_objs = [top_stone, base] + drums

for o in stone_objs:
    bm = bmesh.new(); bm.from_mesh(o.data)
    ngons = [f for f in bm.faces if len(f.verts) > 4]
    bmesh.ops.triangulate(bm, faces=ngons, quad_method='BEAUTY', ngon_method='BEAUTY')
    bm.to_mesh(o.data); bm.free()

# раскладываем «в сборе», чтобы AO в стыках был правдоподобным
TOP_Z = BASE_TOP + 3 * DRUM_H - CAP_BOTTOM
base.location = (0, 0, 0)
for i, d in enumerate(drums):
    d.location = (0, 0, BASE_TOP + i * DRUM_H)
    d.rotation_euler = (0, 0, i * 0.7)
top_stone.location = (0, 0, TOP_Z)
top_metal.location = (0, 0, TOP_Z)
pen.location = (0, 0, TOP_Z)
ban.location = (0, 0, TOP_Z)

bpy.ops.object.select_all(action='DESELECT')
for o in stone_objs:
    o.select_set(True)
bpy.context.view_layer.objects.active = top_stone
bpy.ops.object.mode_set(mode='EDIT')
bpy.ops.mesh.select_all(action='SELECT')
bpy.ops.uv.smart_project(angle_limit=math.radians(60), island_margin=0.003, area_weight=0.0, scale_to_bounds=False)
bpy.ops.object.mode_set(mode='OBJECT')

img_color = bpy.data.images.new('StoneHoop_Albedo', BAKE_SIZE, BAKE_SIZE, alpha=False)
NORMAL_SIZE = int(os.environ.get('NORMAL_SIZE', str(BAKE_SIZE)))
img_normal = bpy.data.images.new('StoneHoop_Normal', NORMAL_SIZE, NORMAL_SIZE, alpha=False, float_buffer=False)
img_normal.colorspace_settings.name = 'Non-Color'
img_mask = bpy.data.images.new('StoneHoop_Rough', BAKE_SIZE, BAKE_SIZE, alpha=False)
img_mask.colorspace_settings.name = 'Non-Color'

mat = bpy.data.materials.new('StoneHoop')
nt = mat.node_tree
nodes, links = nt.nodes, nt.links
nodes.clear()
N = lambda t, x, y: (lambda n: (setattr(n, 'location', (x, y)), n)[1])(nodes.new(t))

out = N('ShaderNodeOutputMaterial', 1400, 0)
bsdf = N('ShaderNodeBsdfPrincipled', 1100, 0)
emit = N('ShaderNodeEmission', 1100, -400)
tc = N('ShaderNodeTexCoord', -1400, 0)
geo = N('ShaderNodeNewGeometry', -1400, -400)

mapping = N('ShaderNodeMapping', -1200, 0)
links.new(tc.outputs['Object'], mapping.inputs['Vector'])

noise_big = N('ShaderNodeTexNoise', -900, 300)
noise_big.inputs['Scale'].default_value = 0.6
noise_big.inputs['Detail'].default_value = 3
links.new(mapping.outputs['Vector'], noise_big.inputs['Vector'])

noise_fine = N('ShaderNodeTexNoise', -900, 0)
noise_fine.inputs['Scale'].default_value = 5.0
noise_fine.inputs['Detail'].default_value = 10
noise_fine.inputs['Roughness'].default_value = 0.62
links.new(mapping.outputs['Vector'], noise_fine.inputs['Vector'])

vor = N('ShaderNodeTexVoronoi', -900, -300)
vor.inputs['Scale'].default_value = 22
links.new(mapping.outputs['Vector'], vor.inputs['Vector'])

cracks = N('ShaderNodeTexVoronoi', -900, -600)
cracks.feature = 'DISTANCE_TO_EDGE'
cracks.inputs['Scale'].default_value = 2.2
warp = N('ShaderNodeTexNoise', -1100, -700)
warp.inputs['Scale'].default_value = 2.5
warp.inputs['Detail'].default_value = 4
warp_mix = N('ShaderNodeMix', -1000, -650)
warp_mix.data_type = 'VECTOR'
warp_mix.inputs['Factor'].default_value = 0.35
links.new(mapping.outputs['Vector'], warp_mix.inputs[4])
links.new(warp.outputs['Color'], warp_mix.inputs[5])
links.new(warp_mix.outputs[1], cracks.inputs['Vector'])

# базовый цвет камня
ramp = N('ShaderNodeValToRGB', -600, 0)
ramp.color_ramp.elements[0].color = (0.20, 0.19, 0.175, 1)
ramp.color_ramp.elements[1].color = (0.46, 0.44, 0.40, 1)
links.new(noise_fine.outputs['Fac'], ramp.inputs['Fac'])

# тёплый/холодный оттенок по блокам (Random Per Island) + крупный шум
tint = N('ShaderNodeValToRGB', -600, 300)
tint.color_ramp.elements[0].color = (0.78, 0.82, 0.88, 1)
tint.color_ramp.elements[1].color = (1.15, 1.02, 0.82, 1)
mix_isl = N('ShaderNodeMath', -750, 400)
mix_isl.operation = 'ADD'
links.new(geo.outputs['Random Per Island'], mix_isl.inputs[0])
links.new(noise_big.outputs['Fac'], mix_isl.inputs[1])
mul_half = N('ShaderNodeMath', -680, 450)
mul_half.operation = 'MULTIPLY'
mul_half.inputs[1].default_value = 0.6
links.new(mix_isl.outputs[0], mul_half.inputs[0])
links.new(mul_half.outputs[0], tint.inputs['Fac'])

col1 = N('ShaderNodeMix', -350, 100)
col1.data_type = 'RGBA'
col1.blend_type = 'MULTIPLY'
col1.inputs['Factor'].default_value = 1.0
links.new(ramp.outputs['Color'], col1.inputs[6])
links.new(tint.outputs['Color'], col1.inputs[7])

# тёмные вкрапления
speck = N('ShaderNodeMath', -600, -300)
speck.operation = 'GREATER_THAN'
speck.inputs[1].default_value = 0.0
speck_ramp = N('ShaderNodeValToRGB', -600, -250)
speck_ramp.color_ramp.elements[0].position = 0.0
speck_ramp.color_ramp.elements[1].position = 0.08
speck_ramp.color_ramp.elements[0].color = (0.55, 0.55, 0.55, 1)
speck_ramp.color_ramp.elements[1].color = (1, 1, 1, 1)
links.new(vor.outputs['Distance'], speck_ramp.inputs['Fac'])
col2 = N('ShaderNodeMix', -150, 100)
col2.data_type = 'RGBA'
col2.blend_type = 'MULTIPLY'
col2.inputs['Factor'].default_value = 1.0
links.new(col1.outputs[2], col2.inputs[6])
links.new(speck_ramp.outputs['Color'], col2.inputs[7])

# трещины
crack_ramp = N('ShaderNodeValToRGB', -600, -600)
crack_ramp.color_ramp.elements[0].position = 0.0
crack_ramp.color_ramp.elements[1].position = 0.018
crack_ramp.color_ramp.elements[0].color = (0.45, 0.43, 0.40, 1)
crack_ramp.color_ramp.elements[1].color = (1, 1, 1, 1)
crack_gate = N('ShaderNodeTexNoise', -800, -800)
crack_gate.inputs['Scale'].default_value = 1.3
links.new(mapping.outputs['Vector'], crack_gate.inputs['Vector'])
gate_map = N('ShaderNodeMapRange', -700, -800)
gate_map.inputs['From Min'].default_value = 0.42
gate_map.inputs['From Max'].default_value = 0.6
gate_map.inputs['To Min'].default_value = 1.0
gate_map.inputs['To Max'].default_value = 0.0
links.new(crack_gate.outputs['Fac'], gate_map.inputs['Value'])
crack_add = N('ShaderNodeMath', -700, -650)
crack_add.operation = 'ADD'
links.new(cracks.outputs['Distance'], crack_add.inputs[0])
links.new(gate_map.outputs['Result'], crack_add.inputs[1])
links.new(crack_add.outputs[0], crack_ramp.inputs['Fac'])
col3 = N('ShaderNodeMix', 50, 100)
col3.data_type = 'RGBA'
col3.blend_type = 'MULTIPLY'
col3.inputs['Factor'].default_value = 1.0
links.new(col2.outputs[2], col3.inputs[6])
links.new(crack_ramp.outputs['Color'], col3.inputs[7])

# потёртые светлые рёбра (Pointiness)
edge_ramp = N('ShaderNodeValToRGB', -150, -150)
edge_ramp.color_ramp.elements[0].position = 0.5
edge_ramp.color_ramp.elements[1].position = 0.62
edge_ramp.color_ramp.elements[0].color = (0, 0, 0, 1)
edge_ramp.color_ramp.elements[1].color = (1, 1, 1, 1)
links.new(geo.outputs['Pointiness'], edge_ramp.inputs['Fac'])
col4 = N('ShaderNodeMix', 250, 100)
col4.data_type = 'RGBA'
col4.blend_type = 'SCREEN'
links.new(edge_ramp.outputs['Color'], col4.inputs['Factor'])
col4.inputs['Factor'].default_value = 0.25
links.new(col3.outputs[2], col4.inputs[6])
col4.inputs[7].default_value = (0.45, 0.43, 0.40, 1)
edge_scale = N('ShaderNodeMath', 100, -150)
edge_scale.operation = 'MULTIPLY'
edge_scale.inputs[1].default_value = 0.22
links.new(edge_ramp.outputs['Color'], edge_scale.inputs[0])
links.new(edge_scale.outputs[0], col4.inputs['Factor'])

# AO: тёмные швы + мох в углублениях, смотрящих вверх
ao = N('ShaderNodeAmbientOcclusion', -150, -450)
ao.samples = 16
ao.inputs['Distance'].default_value = 0.35
ao_ramp = N('ShaderNodeValToRGB', 50, -450)
ao_ramp.color_ramp.elements[0].position = 0.15
ao_ramp.color_ramp.elements[0].color = (0.32, 0.32, 0.32, 1)
ao_ramp.color_ramp.elements[1].color = (1, 1, 1, 1)
links.new(ao.outputs['AO'], ao_ramp.inputs['Fac'])
col5 = N('ShaderNodeMix', 450, 100)
col5.data_type = 'RGBA'
col5.blend_type = 'MULTIPLY'
col5.inputs['Factor'].default_value = 1.0
links.new(col4.outputs[2], col5.inputs[6])
links.new(ao_ramp.outputs['Color'], col5.inputs[7])

sep_n = N('ShaderNodeSeparateXYZ', -150, -750)
links.new(geo.outputs['Normal'], sep_n.inputs['Vector'])
up_ramp = N('ShaderNodeMapRange', 50, -750)
up_ramp.inputs['From Min'].default_value = 0.35
up_ramp.inputs['From Max'].default_value = 0.85
links.new(sep_n.outputs['Z'], up_ramp.inputs['Value'])
inv_ao = N('ShaderNodeMath', 50, -600)
inv_ao.operation = 'SUBTRACT'
inv_ao.inputs[0].default_value = 1.0
links.new(ao.outputs['AO'], inv_ao.inputs[1])
moss_mask = N('ShaderNodeMath', 250, -650)
moss_mask.operation = 'MULTIPLY'
links.new(up_ramp.outputs['Result'], moss_mask.inputs[0])
moss_noise = N('ShaderNodeTexNoise', 50, -900)
moss_noise.inputs['Scale'].default_value = 9
moss_noise.inputs['Detail'].default_value = 6
links.new(mapping.outputs['Vector'], moss_noise.inputs['Vector'])
moss_sum = N('ShaderNodeMath', 250, -850)
moss_sum.operation = 'MULTIPLY_ADD'
links.new(inv_ao.outputs[0], moss_sum.inputs[0])
moss_sum.inputs[1].default_value = 1.6
links.new(moss_noise.outputs['Fac'], moss_sum.inputs[2])
moss_sub = N('ShaderNodeMath', 380, -850)
moss_sub.operation = 'SUBTRACT'
links.new(moss_sum.outputs[0], moss_sub.inputs[0])
moss_sub.inputs[1].default_value = 0.62
links.new(moss_sub.outputs[0], moss_mask.inputs[1])
moss_clamp = N('ShaderNodeClamp', 450, -650)
links.new(moss_mask.outputs[0], moss_clamp.inputs['Value'])
moss_amt = N('ShaderNodeMath', 550, -650)
moss_amt.operation = 'MULTIPLY'
moss_amt.inputs[1].default_value = 2.2
links.new(moss_clamp.outputs[0], moss_amt.inputs[0])
moss_amt.use_clamp = True
col6 = N('ShaderNodeMix', 650, 100)
col6.data_type = 'RGBA'
col6.blend_type = 'MIX'
links.new(moss_amt.outputs[0], col6.inputs['Factor'])
links.new(col5.outputs[2], col6.inputs[6])
col6.inputs[7].default_value = (0.11, 0.17, 0.05, 1)

# грязь у земли (только основание стоит ниже 0.8 м)
sep_p = N('ShaderNodeSeparateXYZ', 450, -1000)
links.new(geo.outputs['Position'], sep_p.inputs['Vector'])
dirt = N('ShaderNodeMapRange', 650, -1000)
dirt.inputs['From Min'].default_value = 0.75
dirt.inputs['From Max'].default_value = -0.1
links.new(sep_p.outputs['Z'], dirt.inputs['Value'])
dirt_amt = N('ShaderNodeMath', 800, -1000)
dirt_amt.operation = 'MULTIPLY'
dirt_amt.inputs[1].default_value = 0.6
links.new(dirt.outputs['Result'], dirt_amt.inputs[0])
col7 = N('ShaderNodeMix', 850, 100)
col7.data_type = 'RGBA'
col7.blend_type = 'MIX'
links.new(dirt_amt.outputs[0], col7.inputs['Factor'])
links.new(col6.outputs[2], col7.inputs[6])
col7.inputs[7].default_value = (0.13, 0.11, 0.08, 1)

# рельеф: мелкий шум + трещины
bump_mix = N('ShaderNodeMath', 600, -300)
bump_mix.operation = 'MULTIPLY_ADD'
links.new(noise_fine.outputs['Fac'], bump_mix.inputs[0])
bump_mix.inputs[1].default_value = 0.45
links.new(crack_ramp.outputs['Color'], bump_mix.inputs[2])
bump = N('ShaderNodeBump', 850, -300)
bump.inputs['Strength'].default_value = 0.55
bump.inputs['Distance'].default_value = 0.025
links.new(bump_mix.outputs[0], bump.inputs['Height'])
links.new(bump.outputs['Normal'], bsdf.inputs['Normal'])

rough_ramp = N('ShaderNodeMapRange', 850, -150)
rough_ramp.inputs['To Min'].default_value = 0.72
rough_ramp.inputs['To Max'].default_value = 0.95
links.new(noise_fine.outputs['Fac'], rough_ramp.inputs['Value'])
links.new(rough_ramp.outputs['Result'], bsdf.inputs['Roughness'])
links.new(col7.outputs[2], bsdf.inputs['Base Color'])

img_node = N('ShaderNodeTexImage', 1100, 400)
nodes.active = img_node

for o in stone_objs:
    o.data.materials.clear()
    o.data.materials.append(mat)

# =====================================================================
# 6. ЗАПЕКАНИЕ
# =====================================================================
scene.render.engine = 'CYCLES'
scene.cycles.device = 'CPU'
scene.cycles.samples = BAKE_SAMPLES
scene.render.bake.margin = 12
scene.render.bake.use_clear = True

SKIP = os.environ.get('SKIP_EXISTING') == '1'

def bake(kind, image, source):
    path = os.path.join(OUT, image.name + '.png')
    if SKIP and os.path.exists(path):
        print('skip', image.name)
        return
    img_node.image = image
    nodes.active = img_node
    for l in list(out.inputs['Surface'].links):
        links.remove(l)
    if source == 'emit':
        links.new(emit.outputs['Emission'], out.inputs['Surface'])
    else:
        links.new(bsdf.outputs['BSDF'], out.inputs['Surface'])
    bpy.ops.object.select_all(action='DESELECT')
    for o in stone_objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = top_stone
    bpy.ops.object.bake(type=kind)
    image.filepath_raw = os.path.join(OUT, image.name + '.png')
    image.file_format = 'PNG'
    image.save()
    print('baked', image.name)

links.new(col7.outputs[2], emit.inputs['Color'])
bake('EMIT', img_color, 'emit')
for l in list(emit.inputs['Color'].links):
    links.remove(l)
links.new(rough_ramp.outputs['Result'], emit.inputs['Color'])
bake('EMIT', img_mask, 'emit')
bake('NORMAL', img_normal, 'bsdf')

# =====================================================================
# 7. ЭКСПОРТ FBX (все объекты в нуле, поворот барабанов сброшен)
# =====================================================================
for o in [top_stone, top_metal, pen, ban, base] + drums:
    o.location = (0, 0, 0)
    o.rotation_euler = (0, 0, 0)
    o.data.name = o.name

bpy.ops.object.select_all(action='DESELECT')
for o in [top_stone, top_metal, pen, ban, base] + drums:
    o.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, 'StoneHoop.fbx'),
    use_selection=True, object_types={'MESH'},
    apply_scale_options='FBX_SCALE_ALL', apply_unit_scale=True,
    axis_forward='-Z', axis_up='Y', bake_space_transform=True,
    mesh_smooth_type='OFF', use_mesh_modifiers=True, add_leaf_bones=False,
    use_tspace=True, path_mode='STRIP', embed_textures=False)

bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'StoneHoop.blend'))
for o in [top_stone, top_metal, pen, ban, base] + drums:
    print(o.name, len(o.data.polygons), 'faces')
print('DONE')
