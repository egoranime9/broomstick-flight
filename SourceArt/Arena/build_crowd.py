"""
Зрители на трибунах стадиона (уровень 5). Без анимации — сидят.
5 поз (спокойно, машет флажком, руки вверх, в остроконечной шляпе, подался вперёд) × 64 раскраски из палитры.
Каждый зритель — ~150 треугольников; все зрители сектора слиты в один меш (16 мешей на стадион).
Цвет берётся из палитры Crowd_Palette.png: столбец = часть тела, строка = раскраска.
Красный сектор болеет в красном, зелёный — в зелёном, торцы — вперемешку.
"""
import math, os, sys, random
import numpy as np
import bpy, bmesh
from mathutils import Vector, Matrix
from PIL import Image

OUT = sys.argv[sys.argv.index('--') + 1]
random.seed(17)
rng = np.random.default_rng(17)

# --- те же размеры, что в build_arena.py ---
STAND_A, STAND_B = 90.0, 44.0
ROWS, TREAD, RISE, FRONT_H = 18, 1.45, 1.0, 4.5
CHUNKS = 16
SPACING = 0.72          # шаг мест вдоль ряда, м
OCCUPANCY = 0.62
AISLES = 40             # радиальные проходы

COLS, PROWS = 8, 64     # палитра: 8 частей тела × 64 раскраски
ROBE, SKIN, HAIR, TEAM, GOLD, DARK, HAT, ACCENT = range(8)

bpy.ops.wm.read_factory_settings(use_empty=True)

# =====================================================================
# 1. Позы (меш: вершины + треугольники + номер части тела на каждом треугольнике)
#    Локально: смотрит вдоль +Y, сидит на краю ступени в точке (0,0,0), ноги свисают вперёд и вниз.
# =====================================================================
class Part:
    def __init__(self):
        self.v, self.t, self.r = [], [], []

    def box(self, c, s, region, rot=None, taper=1.0):
        R = rot or Matrix.Identity(3)
        hx, hy, hz = s[0] / 2, s[1] / 2, s[2] / 2
        base = len(self.v)
        for z, k in ((-hz, 1.0), (hz, taper)):
            for x, y in ((-hx, -hy), (hx, -hy), (hx, hy), (-hx, hy)):
                self.v.append(Vector(c) + R @ Vector((x * k, y * k, z)))
        for q in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
            self.t += [(base + q[0], base + q[1], base + q[2]), (base + q[0], base + q[2], base + q[3])]
            self.r += [region, region]

    def head(self, c, r, region):
        bm = bmesh.new()
        bmesh.ops.create_icosphere(bm, subdivisions=1, radius=r)
        bmesh.ops.dissolve_limit(bm, angle_limit=0.35, verts=bm.verts, edges=bm.edges)
        bmesh.ops.triangulate(bm, faces=bm.faces)
        base = len(self.v)
        for v in bm.verts:
            self.v.append(Vector(c) + Vector((v.co.x, v.co.y, v.co.z * 1.12)))
        for f in bm.faces:
            self.t.append(tuple(base + v.index for v in f.verts))
            self.r.append(region)
        bm.free()

    def cone(self, c, r, h, segs, region):
        base = len(self.v)
        for i in range(segs):
            a = 2 * math.pi * i / segs
            self.v.append(Vector(c) + Vector((r * math.cos(a), r * math.sin(a), 0)))
        self.v.append(Vector(c) + Vector((0.03, -0.04, h)))
        apex = len(self.v) - 1
        for i in range(segs):
            self.t.append((base + i, base + (i + 1) % segs, apex)); self.r.append(region)
        for i in range(1, segs - 1):
            self.t.append((base, base + i + 1, base + i)); self.r.append(region)


def figure(pose):
    """Лёгкая фигура ~110 треугольников: читается с 40+ м, а трибуны дальше не бывают."""
    p = Part()
    lean = Matrix.Rotation(math.radians(18 if pose == 4 else 4), 3, 'X')
    p.box((0, 0.16, 0.09), (0.38, 0.6, 0.18), ROBE)                 # таз + бёдра одним блоком
    p.box((0, 0.42, -0.2), (0.34, 0.16, 0.46), ROBE)                # голени, свисают со ступени
    p.box((0, 0.0, 0.47), (0.44, 0.27, 0.6), ROBE, lean, taper=0.82)
    neck = Vector((0, 0.04, 0.8)) if pose != 4 else Vector((0, 0.14, 0.78))
    p.box((neck.x, neck.y, neck.z - 0.04), (0.3, 0.24, 0.09), TEAM)  # шарф
    p.head((neck.x, neck.y, neck.z + 0.12), 0.115, SKIN)
    if pose == 3:
        p.cone((neck.x, neck.y, neck.z + 0.2), 0.17, 0.42, 6, HAT)
    else:
        p.box((neck.x, neck.y - 0.02, neck.z + 0.19), (0.24, 0.22, 0.1), HAIR)
    sh_z = 0.74
    if pose in (0, 3):
        for sx in (-0.24, 0.24):
            p.box((sx, 0.16, 0.45), (0.11, 0.36, 0.11), ROBE, Matrix.Rotation(math.radians(-35), 3, 'X'))
    elif pose == 4:
        for sx in (-0.22, 0.22):
            p.box((sx, 0.24, 0.5), (0.11, 0.12, 0.34), ROBE, Matrix.Rotation(math.radians(30), 3, 'X'))
    else:
        raised = (0.25,) if pose == 1 else (-0.25, 0.25)
        for sx in (-0.25, 0.25):
            if sx in raised:
                p.box((sx * 1.15, 0.02, sh_z + 0.3), (0.11, 0.11, 0.62), ROBE, Matrix.Rotation(math.radians(-12 if sx < 0 else 12), 3, 'Y'))
            else:
                p.box((sx, 0.16, 0.45), (0.11, 0.36, 0.11), ROBE, Matrix.Rotation(math.radians(-35), 3, 'X'))
        if pose == 1:
            p.box((0.5, 0.02, sh_z + 0.95), (0.3, 0.01, 0.22), TEAM)    # флажок
    v = np.array([tuple(x) for x in p.v], np.float32)
    t = np.array(p.t, np.int32)
    r = np.array(p.r, np.int32)
    return v, t, r

POSES = [figure(i) for i in range(5)]
POSE_WEIGHTS = [0.36, 0.14, 0.12, 0.18, 0.2]
print('tris per pose', [len(p[1]) for p in POSES])

# =====================================================================
# 2. Палитра
# =====================================================================
robes = [(0.05, 0.05, 0.06), (0.12, 0.11, 0.1), (0.2, 0.16, 0.12), (0.08, 0.09, 0.16), (0.22, 0.22, 0.24),
         (0.25, 0.08, 0.07), (0.07, 0.14, 0.09), (0.3, 0.26, 0.2), (0.15, 0.12, 0.2)]
skins = [(0.92, 0.75, 0.62), (0.82, 0.62, 0.48), (0.65, 0.45, 0.32), (0.45, 0.3, 0.2), (0.3, 0.2, 0.14), (0.95, 0.82, 0.72)]
hairs = [(0.05, 0.04, 0.03), (0.25, 0.15, 0.08), (0.55, 0.4, 0.2), (0.85, 0.7, 0.4), (0.5, 0.18, 0.06), (0.6, 0.6, 0.6)]
teams = {'Red': (0.7, 0.06, 0.05), 'Green': (0.06, 0.45, 0.14), 'Navy': (0.1, 0.14, 0.45), 'Gold': (0.85, 0.65, 0.2)}
row_team = []
pal = np.zeros((PROWS, COLS, 3), np.float32)
for row in range(PROWS):
    team = 'Red' if row < 24 else ('Green' if row < 48 else random.choice(['Red', 'Green', 'Navy', 'Gold']))
    row_team.append(team)
    neutral = [r_ for r_ in robes if not (team in ('Red', 'Green') and (r_[0] > r_[1] * 2.5 or r_[1] > r_[0] * 1.6))]
    if team in ('Red', 'Green') and random.random() < 0.5:
        robe = np.array(teams[team]) * random.uniform(0.45, 0.85)      # мантия в цвет команды
    else:
        robe = np.array(random.choice(neutral)) * random.uniform(0.85, 1.15)
    pal[row, ROBE] = robe
    pal[row, SKIN] = random.choice(skins)
    pal[row, HAIR] = random.choice(hairs)
    pal[row, TEAM] = teams[team]
    pal[row, GOLD] = teams['Gold']
    pal[row, DARK] = (0.04, 0.035, 0.03)
    pal[row, HAT] = teams[team] if random.random() < 0.75 else robe * 0.7
    pal[row, HAIR] = np.array(teams[team]) * 0.9 if random.random() < 0.3 else pal[row, HAIR]     # шапка цвета команды
    pal[row, ACCENT] = teams['Gold'] if random.random() < 0.4 else robe * 1.4
CELL = 4
img = np.repeat(np.repeat(pal, CELL, 0), CELL, 1)
Image.fromarray((np.clip(img, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(os.path.join(OUT, 'Crowd_Palette.png'))
red_rows = [r for r in range(PROWS) if row_team[r] == 'Red']
green_rows = [r for r in range(PROWS) if row_team[r] == 'Green']

def team_of(t):
    s = math.sin(t)
    return 'Red' if s > 0.35 else ('Green' if s < -0.35 else 'Navy')

# =====================================================================
# 3. Рассадка
# =====================================================================
def ellipse(a, b, t, d=0.0):
    p = np.array([a * math.cos(t), b * math.sin(t)])
    n = np.array([b * math.cos(t), a * math.sin(t)])
    n /= np.linalg.norm(n)
    return p + n * d, n

chunks = [[] for _ in range(CHUNKS)]
total = 0
for i in range(ROWS):
    d = 0.6 + i * TREAD + 0.32
    z = FRONT_H + (i + 1) * RISE
    t = 0.0
    while t < 2 * math.pi:
        p, n = ellipse(STAND_A, STAND_B, t, d)
        speed = math.hypot((STAND_A + d) * math.sin(t), (STAND_B + d) * math.cos(t))
        dt = SPACING / speed
        k = round(t / (2 * math.pi / AISLES))
        aisle = abs(t - k * 2 * math.pi / AISLES) * speed < 0.75
        # «кучки» болельщиков: заполненность плавно гуляет вдоль трибуны
        density = OCCUPANCY + 0.25 * math.sin(t * 7 + i * 0.6) * math.sin(t * 3.1)
        if not aisle and random.random() < density:
            team = team_of(t)
            pool = red_rows if team == 'Red' else green_rows if team == 'Green' else list(range(PROWS))
            if team != 'Navy' and random.random() < 0.08:
                pool = list(range(PROWS))                  # кое-кто сел «не на свою» трибуну
            row = random.choice(pool)
            pose = random.choices(range(5), POSE_WEIGHTS)[0]
            yaw = math.atan2(-n[1], -n[0]) - math.pi / 2 + random.uniform(-0.25, 0.25)
            scale = random.uniform(0.88, 1.08)
            jitter = np.array([random.uniform(-0.08, 0.08), random.uniform(-0.06, 0.04)])
            pos = np.array([p[0] + jitter[0], p[1] + jitter[1], z])
            chunk = int(t / (2 * math.pi) * CHUNKS) % CHUNKS
            chunks[chunk].append((pos, yaw, scale, pose, row))
            total += 1
        t += dt
print('spectators', total)

# =====================================================================
# 4. Слитые меши по секторам
# =====================================================================
mat = bpy.data.materials.new('Arena_Crowd')
objs = []
for c, people in enumerate(chunks):
    if not people:
        continue
    V, F, UV = [], [], []
    offset = 0
    mid = (c + 0.5) / CHUNKS * 2 * math.pi
    center, _ = ellipse(STAND_A, STAND_B, mid, 13)
    origin = np.array([center[0], center[1], 0.0], np.float32)
    for pos, yaw, scale, pose, row in people:
        v, t, r = POSES[pose]
        cy, sy = math.cos(yaw), math.sin(yaw)
        R = np.array([[cy, -sy, 0], [sy, cy, 0], [0, 0, 1]], np.float32)
        vv = (v * scale) @ R.T + pos.astype(np.float32) - origin
        V.append(vv)
        F.append(t + offset)
        u = (r + 0.5) / COLS
        vcoord = 1.0 - (row + 0.5) / PROWS                # строка 0 палитры — вверху картинки
        UV.append(np.repeat(np.stack([u, np.full_like(u, vcoord, dtype=np.float64)], -1)[:, None, :], 3, 1))
        offset += len(v)
    V = np.concatenate(V); F = np.concatenate(F); UV = np.concatenate(UV).reshape(-1, 2)
    me = bpy.data.meshes.new(f'Arena_Crowd_{c:02d}')
    me.vertices.add(len(V)); me.vertices.foreach_set('co', V.ravel())
    me.loops.add(len(F) * 3); me.loops.foreach_set('vertex_index', F.ravel())
    me.polygons.add(len(F))
    me.polygons.foreach_set('loop_start', np.arange(0, len(F) * 3, 3, dtype=np.int32))
    me.polygons.foreach_set('loop_total', np.full(len(F), 3, np.int32))
    uvl = me.uv_layers.new(name='UVMap')
    uvl.data.foreach_set('uv', UV.astype(np.float32).ravel())
    me.update(); me.validate()
    me.materials.append(mat)
    ob = bpy.data.objects.new(me.name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob.location = tuple(origin)
    objs.append(ob)

# два файла по половине стадиона — так каждый меньше и быстрее импортируется
half = len(objs) // 2
for name, part in (('Crowd_A.fbx', objs[:half]), ('Crowd_B.fbx', objs[half:])):
    bpy.ops.object.select_all(action='DESELECT')
    for o in part: o.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=os.path.join(OUT, name), use_selection=True, object_types={'MESH'},
        apply_scale_options='FBX_SCALE_ALL', apply_unit_scale=True, axis_forward='-Z', axis_up='Y',
        bake_space_transform=True, mesh_smooth_type='FACE', add_leaf_bones=False, path_mode='STRIP')
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'Crowd.blend'), compress=True)
print('faces', sum(len(o.data.polygons) for o in objs), 'objects', len(objs))
