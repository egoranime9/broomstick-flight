"""
Игрок в квиддич на метле (уровень 5). Blender: тело лепится из примитивов, сливается вокселями в цельную
плавную фигуру и упрощается. Раскраска — из палитры (как у зрителей): строка палитры = игрок
(команда + цвет кожи + волосы), в Unity строка выбирается сдвигом текстуры, материал один на всех.

Объекты (у каждого своя точка вращения — для процедурной анимации на этапе 9):
  Rider_Body          — тело в мантии, сидит верхом (точка — под седлом, на древке)
  Rider_Arm_L/R       — руки с перчатками (точка — плечо), держат древко
  Rider_Arm_L/R_Keeper— руки вратаря: огромные перчатки и щитки
  Rider_Cape          — плащ за спиной (точка — шея)
  Rider_Number        — нашивка с номером на плаще (цифра — из атласа)
  Rider_Broom         — метла: древко с кольцами, стремена, связка прутьев
  Rider_Bat           — бита загонщика (точка — рукоять)
  Rider_Goggles       — очки ловца
Оси Blender: вперёд = −Y, вверх = Z (в Unity вперёд станет +Z).
"""
import math, os, sys, random
import numpy as np
import bpy, bmesh
from mathutils import Vector, Matrix, Euler
from PIL import Image

OUT = sys.argv[sys.argv.index('--') + 1]
os.makedirs(OUT, exist_ok=True)
random.seed(9)

COLS, ROWS = 12, 16
SKIN, HAIR, ROBE, TRIM, DARK, LEATHER, WOOD, BRISTLE, IRON, LENS, PAD = range(11)

bpy.ops.wm.read_factory_settings(use_empty=True)
col = bpy.context.scene.collection


# ───────────────────────── лепка из примитивов ─────────────────────────
class Sculpt:
    """Части фигуры: эллипсоиды и капсулы, у каждой — номер области раскраски."""
    def __init__(self):
        self.parts = []
        self.bm = bmesh.new()

    def ell(self, c, r, region, rot=(0, 0, 0)):
        R = Euler([math.radians(a) for a in rot]).to_matrix()
        self.parts.append(('ell', Vector(c), Vector(r), R, region))
        bm = bmesh.new()
        bmesh.ops.create_uvsphere(bm, u_segments=24, v_segments=16, radius=1.0)
        for v in bm.verts:
            v.co = Vector(c) + R @ Vector((v.co.x * r[0], v.co.y * r[1], v.co.z * r[2]))
        self._add(bm)

    def cap(self, a, b, r, region, r2=None):
        a, b = Vector(a), Vector(b)
        r2 = r if r2 is None else r2
        self.parts.append(('cap', a, b, (r, r2), region))
        bm = bmesh.new()
        L = (b - a).length
        bmesh.ops.create_cone(bm, cap_ends=True, segments=16, radius1=r, radius2=r2, depth=L)
        rot = (b - a).normalized().to_track_quat('Z', 'Y').to_matrix()
        for v in bm.verts:
            v.co = (a + b) / 2 + rot @ v.co
        self._add(bm)
        for p, rr in ((a, r), (b, r2)):
            s = bmesh.new()
            bmesh.ops.create_uvsphere(s, u_segments=16, v_segments=10, radius=rr)
            for v in s.verts: v.co += p
            self._add(s)

    def _add(self, bm):
        me = bpy.data.meshes.new('t'); bm.to_mesh(me); bm.free()
        self.bm.from_mesh(me); bpy.data.meshes.remove(me)

    def region_at(self, p):
        best, region = 1e9, 0
        for kind, a, b, c, reg in self.parts:
            if kind == 'ell':
                q = c.transposed() @ (p - a)
                d = (Vector((q.x / b.x, q.y / b.y, q.z / b.z)).length - 1.0) * min(b)
            else:
                ab = b - a
                t = max(0.0, min(1.0, (p - a).dot(ab) / ab.length_squared))
                r = c[0] + (c[1] - c[0]) * t
                d = (p - (a + ab * t)).length - r
            if d < best:
                best, region = d, reg
        return region

    def build(self, name, voxel=0.011, faces=3500, smooth=6):
        me = bpy.data.meshes.new(name)
        self.bm.to_mesh(me); self.bm.free()
        ob = bpy.data.objects.new(name, me); col.objects.link(ob)
        m = ob.modifiers.new('R', 'REMESH'); m.mode = 'VOXEL'; m.voxel_size = voxel
        s = ob.modifiers.new('S', 'SMOOTH'); s.factor = 0.6; s.iterations = smooth
        d = ob.modifiers.new('D', 'DECIMATE'); d.ratio = 1.0
        bpy.context.view_layer.objects.active = ob
        ob.select_set(True)
        dg = bpy.context.evaluated_depsgraph_get()
        count = len(ob.evaluated_get(dg).data.polygons)
        d.ratio = min(1.0, faces / max(1, count))
        for mod in list(ob.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)
        ob.select_set(False)
        paint(ob, self.region_at)
        for p in ob.data.polygons: p.use_smooth = True
        return ob


def paint(ob, region_fn):
    """UV в палитре по области каждого треугольника (строка 0 — в Unity сдвигается на нужную)."""
    me = ob.data
    if not me.uv_layers: me.uv_layers.new(name='UVMap')
    uv = me.uv_layers[0].data
    for poly in me.polygons:
        reg = region_fn(ob.matrix_world @ poly.center)
        for li in poly.loop_indices:
            uv[li].uv = ((reg + 0.5) / COLS, 1.0 - 0.5 / ROWS)


def set_origin(ob, point):
    """Перенести точку вращения объекта, не сдвигая геометрию."""
    point = Vector(point)
    ob.data.transform(Matrix.Translation(-point))
    ob.location = point


def rigid(name, build_fn, region):
    """Жёсткая деталь без лепки (метла, бита, очки): строится bmesh-ем, одна область."""
    bm = bmesh.new()
    build_fn(bm)
    me = bpy.data.meshes.new(name); bm.to_mesh(me); bm.free()
    ob = bpy.data.objects.new(name, me); col.objects.link(ob)
    if callable(region): paint(ob, region)
    else: paint(ob, lambda p: region)
    for p in me.polygons: p.use_smooth = True
    return ob


def cyl(bm, a, b, r1, r2, segs=12):
    a, b = Vector(a), Vector(b)
    tmp = bmesh.new()
    bmesh.ops.create_cone(tmp, cap_ends=True, segments=segs, radius1=r1, radius2=r2, depth=(b - a).length)
    rot = (b - a).normalized().to_track_quat('Z', 'Y').to_matrix()
    for v in tmp.verts: v.co = (a + b) / 2 + rot @ v.co
    me = bpy.data.meshes.new('t'); tmp.to_mesh(me); tmp.free(); bm.from_mesh(me); bpy.data.meshes.remove(me)


def torus(bm, c, R, r, axis, segs=24, sides=8):
    tmp = bmesh.new()
    verts = []
    for i in range(segs):
        u = 2 * math.pi * i / segs
        row = []
        for j in range(sides):
            v = 2 * math.pi * j / sides
            p = Vector(((R + r * math.cos(v)) * math.cos(u), (R + r * math.cos(v)) * math.sin(u), r * math.sin(v)))
            row.append(tmp.verts.new(p))
        verts.append(row)
    for i in range(segs):
        for j in range(sides):
            tmp.faces.new((verts[i][j], verts[(i + 1) % segs][j], verts[(i + 1) % segs][(j + 1) % sides], verts[i][(j + 1) % sides]))
    rot = Vector(axis).normalized().to_track_quat('Z', 'Y').to_matrix()
    for v in tmp.verts: v.co = Vector(c) + rot @ v.co
    me = bpy.data.meshes.new('t'); tmp.to_mesh(me); tmp.free(); bm.from_mesh(me); bpy.data.meshes.remove(me)


# ───────────────────────── тело (сидит верхом, наклон вперёд) ─────────────────────────
HANDLE_Z = 0.0          # древко проходит по оси Y на высоте 0 (это и есть точка объекта)
body = Sculpt()
body.ell((0, 0.06, 0.13), (0.17, 0.14, 0.12), DARK)                       # таз
body.ell((0, -0.05, 0.42), (0.18, 0.13, 0.26), ROBE, rot=(-24, 0, 0))     # туловище
body.ell((0, -0.12, 0.55), (0.2, 0.12, 0.14), ROBE, rot=(-24, 0, 0))      # грудь
body.ell((0, -0.02, 0.27), (0.195, 0.15, 0.06), TRIM)                     # пояс
body.cap((0, -0.17, 0.67), (0, -0.21, 0.77), 0.05, SKIN)                  # шея
body.ell((0, -0.24, 0.87), (0.095, 0.11, 0.12), SKIN)                     # голова
body.ell((0, -0.345, 0.86), (0.02, 0.03, 0.026), SKIN)                    # нос
for sx in (-1, 1):
    body.ell((sx * 0.094, -0.235, 0.87), (0.018, 0.03, 0.04), SKIN)       # уши
body.ell((0, -0.22, 0.925), (0.104, 0.118, 0.085), HAIR)                  # волосы
body.ell((0, -0.15, 0.89), (0.09, 0.07, 0.1), HAIR)                       # затылок
body.ell((0, -0.13, 0.7), (0.17, 0.07, 0.05), ROBE, rot=(-24, 0, 0))      # воротник
for sx in (-1, 1):
    hip = (sx * 0.1, 0.04, 0.1)
    knee = (sx * 0.21, -0.3, 0.0)
    ankle = (sx * 0.17, -0.18, -0.36)
    body.cap(hip, knee, 0.08, DARK, 0.065)                                 # бедро
    body.cap(knee, ankle, 0.06, DARK, 0.048)                              # голень
    body.ell((sx * 0.2, -0.29, 0.0), (0.07, 0.07, 0.07), PAD)             # наколенник
    body.ell((sx * 0.17, -0.25, -0.41), (0.055, 0.13, 0.055), LEATHER)    # сапог
    body.cap((sx * 0.17, -0.19, -0.3), (sx * 0.17, -0.18, -0.4), 0.058, LEATHER)
rider_body = body.build('Rider_Body', faces=4200)

# ───────────────────────── руки (точка — плечо) ─────────────────────────
def arm(name, side, keeper=False):
    a = Sculpt()
    sh = Vector((side * 0.19, -0.16, 0.6))
    el = Vector((side * 0.26, -0.38, 0.38))
    hand = Vector((side * 0.07, -0.6, 0.06))
    a.ell(sh, (0.085, 0.085, 0.08), ROBE)                                 # плечо мантии
    a.cap(sh, el, 0.06, ROBE, 0.055)
    a.cap(el, hand + (el - hand).normalized() * 0.08, 0.05, ROBE, 0.045)
    bracer_a = el + (hand - el) * 0.35
    bracer_b = el + (hand - el) * 0.8
    a.cap(bracer_a, bracer_b, 0.062 if keeper else 0.052, PAD if keeper else LEATHER)
    if keeper:
        a.ell(hand, (0.085, 0.1, 0.07), LEATHER)                          # огромная перчатка вратаря
        a.ell(hand + Vector((side * -0.05, -0.04, 0.04)), (0.03, 0.05, 0.03), LEATHER)
    else:
        a.ell(hand, (0.045, 0.06, 0.04), LEATHER)                         # перчатка
        a.ell(hand + Vector((side * -0.04, -0.02, 0.02)), (0.018, 0.035, 0.018), LEATHER)
    ob = a.build(name, voxel=0.009, faces=1400 if not keeper else 1700)
    set_origin(ob, sh)
    return ob

arms = [arm('Rider_Arm_L', 1), arm('Rider_Arm_R', -1), arm('Rider_Arm_L_Keeper', 1, True), arm('Rider_Arm_R_Keeper', -1, True)]

# ───────────────────────── плащ и номер ─────────────────────────
NECK = Vector((0, -0.1, 0.68))
def cape_point(u, v):
    """u — поперёк (0..1), v — от плеч (0) к низу (1). Плащ лежит на спине и спадает назад за седло."""
    w = 0.42 + 0.22 * v
    x = (u - 0.5) * w
    # по спине вниз, потом назад вдоль метлы
    y = NECK.y + 0.12 + 0.5 * v + 0.05 * math.sin(v * math.pi)
    z = NECK.z - 0.55 * v + 0.08 * math.sin(u * math.pi) * (1 - v)
    bulge = 0.1 * math.sin(u * math.pi) * (0.3 + v)
    return Vector((x, y + bulge * 0.2, z + bulge * 0.3))

bm = bmesh.new()
nu, nv = 8, 12
grid = [[bm.verts.new(cape_point(i / nu, j / nv)) for j in range(nv + 1)] for i in range(nu + 1)]
for i in range(nu):
    for j in range(nv):
        bm.faces.new((grid[i][j], grid[i][j + 1], grid[i + 1][j + 1], grid[i + 1][j]))
me = bpy.data.meshes.new('Rider_Cape'); bm.to_mesh(me); bm.free()
cape = bpy.data.objects.new('Rider_Cape', me); col.objects.link(cape)
m = cape.modifiers.new('S', 'SOLIDIFY'); m.thickness = 0.012; m.offset = 0
bpy.context.view_layer.objects.active = cape; cape.select_set(True)
bpy.ops.object.modifier_apply(modifier='S'); cape.select_set(False)
paint(cape, lambda p: TRIM if p.z < NECK.z - 0.52 else ROBE)              # золотая кайма по низу
for p in me.polygons: p.use_smooth = True
set_origin(cape, NECK)

# нашивка с номером: квадрат на плаще (UV — первая клетка атласа цифр 4×2)
c0 = cape_point(0.5, 0.42)
n0 = (cape_point(0.5, 0.47) - cape_point(0.5, 0.37)).cross(Vector((1, 0, 0))).normalized()
if n0.y < 0: n0 = -n0
up = (cape_point(0.5, 0.36) - cape_point(0.5, 0.48)).normalized()
right = up.cross(n0).normalized()
bm = bmesh.new()
uvl = bm.loops.layers.uv.new('UVMap')
s = 0.12
corners = [c0 + n0 * 0.02 + (-right * s - up * s), c0 + n0 * 0.02 + (right * s - up * s),
           c0 + n0 * 0.02 + (right * s + up * s), c0 + n0 * 0.02 + (-right * s + up * s)]
vs = [bm.verts.new(p) for p in corners]
f = bm.faces.new(vs)
for lp, uvv in zip(f.loops, ((0, 0.5), (0.25, 0.5), (0.25, 1.0), (0, 1.0))):
    lp[uvl].uv = uvv
if f.normal.dot(n0) < 0: f.normal_flip()
me = bpy.data.meshes.new('Rider_Number'); bm.to_mesh(me); bm.free()
number = bpy.data.objects.new('Rider_Number', me); col.objects.link(number)
set_origin(number, NECK)

# ───────────────────────── метла ─────────────────────────
def broom_mesh(bm):
    cyl(bm, (0, -1.15, 0), (0, 0.55, 0), 0.019, 0.025, 14)               # древко
    bm2 = bm
    for y in (-1.12, -0.45, 0.5):
        torus(bm2, (0, y, 0), 0.027, 0.006, (0, 1, 0), 18, 6)             # кольца
    for sx in (-1, 1):                                                    # стремена
        cyl(bm, (0, -0.2, 0), (sx * 0.17, -0.22, -0.4), 0.007, 0.007, 6)
        torus(bm, (sx * 0.17, -0.25, -0.43), 0.045, 0.008, (0, 0, 1), 14, 6)
def broom_bristles(bm):
    rnd = random.Random(4)
    for k in range(70):
        a = rnd.uniform(0, 2 * math.pi)
        r0 = rnd.uniform(0, 0.04)
        r1 = rnd.uniform(0.04, 0.17)
        start = Vector((math.cos(a) * r0, 0.5, math.sin(a) * r0))
        end = Vector((math.cos(a) * r1 + rnd.uniform(-0.02, 0.02), 1.25 + rnd.uniform(-0.08, 0.06), math.sin(a) * r1 * 0.9))
        cyl(bm, start, end, 0.012, 0.006, 5)
    torus(bm, (0, 0.58, 0), 0.05, 0.012, (0, 1, 0), 18, 6)
    torus(bm, (0, 0.66, 0), 0.06, 0.012, (0, 1, 0), 18, 6)

def broom_region(p):
    if p.y > 0.53 and math.hypot(p.x, p.z) > 0.03:
        return BRISTLE
    if abs(abs(p.y + 1.12) < 0.02 or abs(p.y + 0.45) < 0.02 or abs(p.y - 0.5) < 0.02) and math.hypot(p.x, p.z) > 0.021:
        return IRON
    if abs(p.x) > 0.03 or p.z < -0.05:
        return IRON
    return WOOD

bm = bmesh.new()
broom_mesh(bm)
broom_bristles(bm)
me = bpy.data.meshes.new('Rider_Broom'); bm.to_mesh(me); bm.free()
broom = bpy.data.objects.new('Rider_Broom', me); col.objects.link(broom)
paint(broom, broom_region)
for p in me.polygons: p.use_smooth = True
# обвязка прутьев — железо
uv = me.uv_layers[0].data
for poly in me.polygons:
    c = poly.center
    if 0.55 < c.y < 0.7 and 0.04 < math.hypot(c.x, c.z) < 0.08:
        for li in poly.loop_indices: uv[li].uv = ((IRON + 0.5) / COLS, 1.0 - 0.5 / ROWS)

# ───────────────────────── снаряжение ─────────────────────────
def bat(bm):
    cyl(bm, (0, 0, -0.06), (0, 0, 0.22), 0.016, 0.018, 10)                # рукоять
    cyl(bm, (0, 0, 0.22), (0, 0, 0.62), 0.03, 0.05, 12)                   # бита
    s = bmesh.new(); bmesh.ops.create_uvsphere(s, u_segments=12, v_segments=6, radius=0.05)
    for v in s.verts: v.co += Vector((0, 0, 0.62))
    me_ = bpy.data.meshes.new('t'); s.to_mesh(me_); s.free(); bm.from_mesh(me_); bpy.data.meshes.remove(me_)
bat_ob = rigid('Rider_Bat', bat, lambda p: LEATHER if p.z < 0.2 else WOOD)
bat_ob.location = (-0.07, -0.6, 0.06)            # в правой руке (вдоль древка вверх)

HEAD = Vector((0, -0.24, 0.87))
def goggles(bm):
    torus(bm, HEAD + Vector((0, 0.0, 0.03)), 0.108, 0.012, (0, 0, 1), 28, 6)
    for sx in (-1, 1):
        cyl(bm, HEAD + Vector((sx * 0.042, -0.095, 0.035)), HEAD + Vector((sx * 0.042, -0.125, 0.035)), 0.033, 0.03, 14)
gog = rigid('Rider_Goggles', goggles, lambda p: LENS if p.y < HEAD.y - 0.11 else LEATHER)

# ───────────────────────── палитра: 16 игроков (0–7 красные, 8–15 зелёные) ─────────────────────────
skins = [(0.92, 0.75, 0.62), (0.82, 0.62, 0.48), (0.65, 0.45, 0.32), (0.45, 0.3, 0.2), (0.95, 0.82, 0.72), (0.72, 0.52, 0.38)]
hairs = [(0.05, 0.04, 0.03), (0.25, 0.15, 0.08), (0.55, 0.4, 0.2), (0.85, 0.7, 0.4), (0.5, 0.18, 0.06), (0.15, 0.1, 0.08)]
teams = {'Red': (0.55, 0.05, 0.04), 'Green': (0.05, 0.32, 0.1), 'Navy': (0.06, 0.08, 0.25)}
pal = np.zeros((ROWS, COLS, 3), np.float32)
for row in range(ROWS):
    team = 'Red' if row < 8 else 'Green'
    if row == 15: team = 'Navy'                                         # строка 15 — судья
    pal[row, SKIN] = skins[row % len(skins)]
    pal[row, HAIR] = hairs[(row * 5 + 2) % len(hairs)]
    pal[row, ROBE] = teams[team]
    pal[row, TRIM] = (0.85, 0.65, 0.22)
    pal[row, DARK] = (0.12, 0.1, 0.09)
    pal[row, LEATHER] = (0.32, 0.2, 0.11)
    pal[row, WOOD] = (0.38, 0.22, 0.1)
    pal[row, BRISTLE] = (0.55, 0.42, 0.22)
    pal[row, IRON] = (0.12, 0.12, 0.12)
    pal[row, LENS] = (0.55, 0.75, 0.85)
    pal[row, PAD] = (0.5, 0.36, 0.22)
CELL = 8
img = np.repeat(np.repeat(pal, CELL, 0), CELL, 1)
Image.fromarray((np.clip(img, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(os.path.join(OUT, 'Rider_Palette.png'))

# атлас номеров 4×2: золотая нашивка с тёмной цифрой 1–7, восьмая клетка — «R» (судья)
from PIL import ImageDraw, ImageFont
W, H = 1024, 512
atlas = Image.new('RGB', (W, H), (60, 40, 15))
d = ImageDraw.Draw(atlas)
try:
    font = ImageFont.truetype('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf', 190)
except Exception:
    font = ImageFont.load_default()
labels = ['1', '2', '3', '4', '5', '6', '7', 'R']
for k, lab in enumerate(labels):
    cx, cy = (k % 4) * 256, (k // 4) * 256
    d.rectangle((cx + 6, cy + 6, cx + 250, cy + 250), fill=(214, 166, 64), outline=(120, 80, 20), width=10)
    tw = d.textlength(lab, font=font)
    d.text((cx + 128 - tw / 2, cy + 22), lab, fill=(40, 20, 10), font=font)
atlas.save(os.path.join(OUT, 'Rider_Numbers.png'))

# ───────────────────────── материалы и экспорт ─────────────────────────
mat = bpy.data.materials.new('Rider_Palette')
nmat = bpy.data.materials.new('Rider_Number')
for ob in [rider_body, cape, broom, bat_ob, gog] + arms:
    ob.data.materials.append(mat)
number.data.materials.append(nmat)

objs = [rider_body, cape, number, broom, bat_ob, gog] + arms
bpy.ops.object.select_all(action='DESELECT')
for o in objs:
    o.data.name = o.name
    o.select_set(True)
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, 'Rider.fbx'), use_selection=True, object_types={'MESH'},
    apply_scale_options='FBX_SCALE_ALL', apply_unit_scale=True, axis_forward='-Z', axis_up='Y',
    bake_space_transform=True, mesh_smooth_type='OFF', add_leaf_bones=False, path_mode='STRIP')
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'Rider.blend'))
for o in objs:
    print(o.name, len(o.data.polygons), tuple(round(x, 3) for x in o.location))
