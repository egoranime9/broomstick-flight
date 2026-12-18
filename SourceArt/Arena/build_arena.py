"""
Стадион для квиддича (уровень 5): овальная чаша трибун, 14 башен с ложами, большая ложа комментатора,
разметка поля, парящие фонари. Графика простая, упор на масштаб.
Оси Blender: Z вверх, длинная ось поля — X. Центр поля в (0,0,0), земля z = 0.
Экспорт: Arena.fbx (+ пустышки LIGHT_* для источников света в Unity).
"""
import math, os, sys, random
import bpy, bmesh
from mathutils import Vector, Matrix

OUT = sys.argv[sys.argv.index('--') + 1]
os.makedirs(OUT, exist_ok=True)
random.seed(5)

PITCH_A, PITCH_B = 76.0, 27.5           # поле 152 × 55 м
STAND_A, STAND_B = 90.0, 44.0           # передняя стенка трибун
ROWS, TREAD, RISE, FRONT_H = 18, 1.45, 1.0, 4.5
SEG = 240                               # шаг по окружности
CHUNKS = 16                             # трибуны режем на куски — так каждому куску достаются свои ближние огни
TOWERS = 14

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
col = scene.collection

# ---------------- материалы (имена ловит Unity при импорте) ----------------
MATS = {}
def mat(name, color):
    m = bpy.data.materials.new(name)
    b = m.node_tree.nodes.get('Principled BSDF')
    if b: b.inputs['Base Color'].default_value = (*color, 1)
    MATS[name] = m
    return m
for name, c in [('Arena_Stone', (0.4, 0.38, 0.35)), ('Arena_Wood', (0.42, 0.3, 0.2)),
                ('Arena_PaintRed', (0.45, 0.05, 0.05)), ('Arena_PaintGreen', (0.05, 0.3, 0.1)), ('Arena_PaintNavy', (0.06, 0.08, 0.25)),
                ('Arena_RoofRed', (0.35, 0.05, 0.05)), ('Arena_RoofGreen', (0.05, 0.22, 0.08)), ('Arena_RoofNavy', (0.06, 0.07, 0.2)),
                ('Arena_Windows', (1, 0.7, 0.3)), ('Arena_Fire', (1, 0.5, 0.15)), ('Arena_Lines', (0.9, 0.9, 0.85)),
                ('Arena_Iron', (0.05, 0.05, 0.05)), ('Arena_Lantern', (1, 0.85, 0.55)),
                ('Arena_BannerRed', (0.6, 0.1, 0.1)), ('Arena_BannerGreen', (0.1, 0.4, 0.15)), ('Arena_BannerNavy', (0.08, 0.1, 0.3)),
                ('Arena_PennantRed', (0.6, 0.1, 0.1)), ('Arena_PennantGreen', (0.1, 0.4, 0.15)), ('Arena_PennantNavy', (0.08, 0.1, 0.3))]:
    mat(name, c)

def team_of(t):
    s = math.sin(t)
    return 'Red' if s > 0.35 else ('Green' if s < -0.35 else 'Navy')


class Builder:
    """Собирает один меш из многих кусков с разными материалами."""
    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.slots = []

    def slot(self, mat_name):
        if mat_name not in self.slots: self.slots.append(mat_name)
        return self.slots.index(mat_name)

    def face(self, verts, mat_name):
        vs = [self.bm.verts.new(v) for v in verts]
        f = self.bm.faces.new(vs)
        f.material_index = self.slot(mat_name)
        return f

    def box(self, center, size, mat_name, rot=None, taper=1.0):
        """Ящик; taper < 1 сужает верх. rot — матрица 3×3 (поворот вокруг Z)."""
        cx, cy, cz = center
        sx, sy, sz = size[0] / 2, size[1] / 2, size[2] / 2
        R = rot or Matrix.Identity(3)
        pts = []
        for z, k in ((-sz, 1.0), (sz, taper)):
            for x, y in ((-sx, -sy), (sx, -sy), (sx, sy), (-sx, sy)):
                pts.append(Vector((cx, cy, cz)) + R @ Vector((x * k, y * k, z)))
        b, t = pts[:4], pts[4:]
        idx = self.slot(mat_name)
        vs = [self.bm.verts.new(p) for p in pts]
        quads = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        for q in quads:
            f = self.bm.faces.new([vs[i] for i in q])
            f.material_index = idx

    def pyramid(self, center, base, height, mat_name, rot=None):
        cx, cy, cz = center
        R = rot or Matrix.Identity(3)
        s = base / 2
        b = [Vector((cx, cy, cz)) + R @ Vector(v) for v in ((-s, -s, 0), (s, -s, 0), (s, s, 0), (-s, s, 0))]
        apex = Vector((cx, cy, cz + height))
        vs = [self.bm.verts.new(p) for p in b]
        va = self.bm.verts.new(apex)
        idx = self.slot(mat_name)
        for i in range(4):
            f = self.bm.faces.new((vs[i], vs[(i + 1) % 4], va)); f.material_index = idx
        f = self.bm.faces.new(vs[::-1]); f.material_index = idx

    def cylinder(self, center, r1, r2, h, segs, mat_name):
        bm2 = bmesh.new()
        bmesh.ops.create_cone(bm2, cap_ends=True, segments=segs, radius1=r1, radius2=r2, depth=h)
        bmesh.ops.translate(bm2, vec=Vector(center) + Vector((0, 0, h / 2)), verts=bm2.verts)
        self.merge(bm2, mat_name)

    def sphere(self, center, r, mat_name, squash=1.0):
        bm2 = bmesh.new()
        bmesh.ops.create_icosphere(bm2, subdivisions=2, radius=r)
        bmesh.ops.scale(bm2, vec=(1, 1, squash), verts=bm2.verts)
        bmesh.ops.translate(bm2, vec=center, verts=bm2.verts)
        self.merge(bm2, mat_name)

    def merge(self, bm2, mat_name):
        idx = self.slot(mat_name)
        me = bpy.data.meshes.new('tmp')
        bm2.to_mesh(me); bm2.free()
        for p in me.polygons: p.material_index = 0
        offset = len(self.bm.faces)
        self.bm.from_mesh(me)
        self.bm.faces.ensure_lookup_table()
        for f in self.bm.faces[offset:]: f.material_index = idx
        bpy.data.meshes.remove(me)

    def finish(self, origin=(0, 0, 0), uv_size=2.0, smooth=False):
        me = bpy.data.meshes.new(self.name)
        bmesh.ops.translate(self.bm, vec=-Vector(origin), verts=self.bm.verts)
        self.bm.to_mesh(me); self.bm.free()
        ob = bpy.data.objects.new(self.name, me)
        col.objects.link(ob)
        ob.location = origin
        for s in self.slots: me.materials.append(MATS[s])
        for p in me.polygons: p.use_smooth = smooth
        if uv_size:
            bpy.ops.object.select_all(action='DESELECT')
            ob.select_set(True); bpy.context.view_layer.objects.active = ob
            bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT')
            bpy.ops.uv.cube_project(cube_size=uv_size, scale_to_bounds=False, correct_aspect=False)
            bpy.ops.object.mode_set(mode='OBJECT')
        return ob


def ellipse(a, b, t, d=0.0):
    p = Vector((a * math.cos(t), b * math.sin(t), 0))
    n = Vector((b * math.cos(t), a * math.sin(t), 0)).normalized()
    return p + n * d, n

# =====================================================================
# 1. ЧАША ТРИБУН: профиль (стенка, ряды-ступени, верхний проход, задняя стена) вдоль овала
# =====================================================================
profile = [((0.0, -1.5), 'wall'), ((0.0, FRONT_H), 'wall'), ((0.6, FRONT_H), 'top')]
d, z = 0.6, FRONT_H
for i in range(ROWS):
    profile.append(((d, z + RISE), 'riser'))
    z += RISE
    d += TREAD
    profile.append(((d, z), 'tread'))
BACK_D = d + 1.6
profile.append(((BACK_D, z), 'tread'))           # верхний проход
profile.append(((BACK_D, z + 4.2), 'wall'))       # парапет задней стены
profile.append(((BACK_D + 1.3, z + 4.2), 'top'))
profile.append(((BACK_D + 1.3, -1.5), 'wall'))
TOP_Z = z + 4.2

for c in range(CHUNKS):
    bld = Builder(f'Arena_Stands_{c:02d}')
    s0, s1 = c * SEG // CHUNKS, (c + 1) * SEG // CHUNKS
    stations = []
    for i in range(s0, s1 + 1):
        t = 2 * math.pi * i / SEG
        p0, n = ellipse(STAND_A, STAND_B, t)
        stations.append([(p0 + n * pd + Vector((0, 0, pz))) for (pd, pz), _ in profile])
    for i in range(len(stations) - 1):
        t_mid = 2 * math.pi * (s0 + i + 0.5) / SEG
        team = team_of(t_mid)
        for j in range(len(profile) - 1):
            kind = profile[j + 1][1]
            m = {'wall': 'Arena_Stone', 'top': 'Arena_Stone', 'tread': 'Arena_Wood', 'riser': f'Arena_Paint{team}'}[kind]
            a, b2 = stations[i][j], stations[i + 1][j]
            c2, d2 = stations[i + 1][j + 1], stations[i][j + 1]
            bld.face((a, d2, c2, b2), m)
    # зубцы на задней стене
    for i in range(s0, s1, 2):
        t = 2 * math.pi * (i + 0.5) / SEG
        p, n = ellipse(STAND_A, STAND_B, t, BACK_D + 0.65)
        yaw = math.atan2(n.y, n.x)
        bld.box((p.x, p.y, TOP_Z + 0.9), (1.3, 1.6, 1.8), 'Arena_Stone', Matrix.Rotation(yaw, 3, 'Z'))
    mid = 2 * math.pi * (s0 + s1) / 2 / SEG
    origin, _ = ellipse(STAND_A, STAND_B, mid, BACK_D / 2)
    bld.finish(origin=(origin.x, origin.y, 0))

# =====================================================================
# 2. БАШНИ С ЛОЖАМИ (в цветах сектора) + знамёна + вымпелы + пустышки для света
# =====================================================================
TOWER_D = BACK_D + 9
lights = []

def tower(k, t, wide=False):
    p, n = ellipse(STAND_A, STAND_B, t, TOWER_D + (4 if wide else 0))
    team = 'Navy' if wide else team_of(t)
    face = -n                                   # «перед» башни смотрит на поле
    yaw = math.atan2(face.y, face.x) - math.pi / 2
    R = Matrix.Rotation(yaw, 3, 'Z')
    W = 30.0 if wide else 9.0                   # ширина ствола
    D = 9.0
    H = 26.0 if wide else 31.0                  # высота ствола
    bld = Builder(f'Arena_Tower_{k:02d}')
    def P(x, y, z): return p + R @ Vector((x, y, 0)) + Vector((0, 0, z))
    c = P(0, 0, 0)
    bld.box((c.x, c.y, H / 2 - 1), (W, D, H + 2), 'Arena_Stone', R, taper=0.9 if not wide else 0.97)
    for zb in (H * 0.33, H * 0.66):             # каменные пояса
        bld.box((c.x, c.y, zb), (W * (0.96 - zb / H * 0.1) + 0.6, D * (0.96 - zb / H * 0.1) + 0.6, 0.7), 'Arena_Stone', R)
    BW, BD, BH = (W + 3, D + 2, 9.0) if wide else (11.0, 11.0, 7.5)
    bld.box((c.x, c.y, H + BH / 2), (BW, BD, BH), 'Arena_Stone', R)            # ложа
    bal = P(0, D / 2 + 1.5, H + 0.3)
    bld.box((bal.x, bal.y, bal.z), (BW, 3.2, 0.6), 'Arena_Stone', R)            # балкон
    rail = P(0, D / 2 + 3.0, H + 1.2)
    bld.box((rail.x, rail.y, rail.z), (BW, 0.3, 1.2), 'Arena_Wood', R)
    # окна: светящиеся проёмы по четырём сторонам ложи
    nwin = int(BW // 2.2)
    for side in range(4):
        Rs = R @ Matrix.Rotation(side * math.pi / 2, 3, 'Z')
        half_depth = (BD if side % 2 == 0 else BW) / 2
        span = BW if side % 2 == 0 else BD
        count = nwin if side % 2 == 0 else int(BD // 2.2)
        for w in range(count):
            x = -span / 2 + (w + 0.5) * span / count
            q = p + Rs @ Vector((x, half_depth + 0.02, 0)) + Vector((0, 0, H + BH * 0.55))
            bld.box((q.x, q.y, q.z), (span / count * 0.55, 0.12, BH * 0.45), 'Arena_Windows', Rs)
    # крыша
    roof_z = H + BH
    if wide:
        # двускатная: призма вдоль ширины
        hw, hd, rh = BW / 2 + 0.8, BD / 2 + 0.8, 8.0
        pts = [P(-hw, -hd, roof_z), P(hw, -hd, roof_z), P(hw, hd, roof_z), P(-hw, hd, roof_z), P(-hw, 0, roof_z + rh), P(hw, 0, roof_z + rh)]
        rm = f'Arena_Roof{team}'
        bld.face((pts[0], pts[1], pts[5], pts[4]), rm)
        bld.face((pts[2], pts[3], pts[4], pts[5]), rm)
        bld.face((pts[1], pts[2], pts[5]), rm)
        bld.face((pts[3], pts[0], pts[4]), rm)
        peak = [P(x, 0, roof_z + rh) for x in (-hw * 0.6, 0, hw * 0.6)]
    else:
        bld.pyramid((c.x, c.y, roof_z), BW + 1.6, 14.0, f'Arena_Roof{team}', R)
        peak = [Vector((c.x, c.y, roof_z + 14.0))]
    # флагштоки
    for q in peak:
        bld.cylinder((q.x, q.y, q.z - 0.5), 0.12, 0.09, 7.0, 8, 'Arena_Iron')
        bld.sphere((q.x, q.y, q.z + 6.6), 0.22, 'Arena_Iron')
    # жаровни на углах балкона
    for sx in (-1, 1):
        q = P(sx * (BW / 2 - 0.8), D / 2 + 2.6, H + 0.6)
        bld.cylinder((q.x, q.y, q.z), 0.25, 0.75, 0.9, 12, 'Arena_Iron')
        bld.sphere((q.x, q.y, q.z + 1.2), 0.55, 'Arena_Fire', squash=1.4)
    ob = bld.finish(origin=(c.x, c.y, 0))

    # знамёна: длинные снаружи башни и короткие внутри, над задней стеной трибун (видно с поля)
    def banner(name, bx, bw, bt, inward, length):
        bb = bmesh.new()
        uv = bb.loops.layers.uv.new('UVMap')
        nu, nv = 4, 16
        y = (D / 2 * 0.93 + 0.35) * (1 if inward else -1)
        grid = []
        for i in range(nu + 1):
            row = []
            for j in range(nv + 1):
                u, v = i / nu, j / nv
                point = 1.4 * (1 - abs(2 * u - 1)) if j == 0 else 0.0
                x = bx + ((0.5 - u) if inward else (u - 0.5)) * bw
                q = P(x, y, H - 1.0 - (1 - v) * length - point)
                row.append(bb.verts.new(q - Vector((c.x, c.y, 0))))
            grid.append(row)
        for i in range(nu):
            for j in range(nv):
                f = bb.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
                for lp, (a, b2) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                    lp[uv].uv = (a / nu, b2 / nv)
        me = bpy.data.meshes.new(name)
        bb.to_mesh(me); bb.free()
        me.materials.append(MATS[f'Arena_Banner{bt}'])
        bo = bpy.data.objects.new(me.name, me); col.objects.link(bo)
        bo.location = (c.x, c.y, 0)
        m = bo.modifiers.new('S', 'SOLIDIFY'); m.thickness = 0.06; m.offset = 0
        for poly in me.polygons: poly.use_smooth = True

    xs = (-10.0, 0.0, 10.0) if wide else (0.0,)
    teams = ('Red', 'Navy', 'Green') if wide else (team,)
    for bi, (bx, bt) in enumerate(zip(xs, teams)):
        banner(f'Arena_Banner_{k:02d}_out{bi}', bx, 6.0 if wide else 5.5, bt, False, H - 5.0)
        banner(f'Arena_Banner_{k:02d}_in{bi}', bx, 6.0 if wide else 5.5, bt, True, 9.0)

    # вымпелы на флагштоках: начало координат — у древка (для колыхания в Unity)
    for pi_, q in enumerate(peak):
        pb = bmesh.new()
        uv = pb.loops.layers.uv.new('UVMap')
        LEN, HH = 5.5, 2.0
        nu, nv = 16, 5
        grid = []
        for i in range(nu + 1):
            row = []
            for j in range(nv + 1):
                u, v = i / nu, j / nv
                taper = 1 - 0.4 * u
                x = 0.15 + u * LEN - (0.9 * (1 - abs(2 * v - 1)) * max(0, (u - 0.75) / 0.25))
                row.append(pb.verts.new((x, 0.0, (v - 0.5) * HH * taper)))
            grid.append(row)
        for i in range(nu):
            for j in range(nv):
                f = pb.faces.new((grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]))
                for lp, (a, b2) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                    lp[uv].uv = (a / nu, b2 / nv)
        me = bpy.data.meshes.new(f'Arena_Pennant_{k:02d}_{pi_}')
        pb.to_mesh(me); pb.free()
        me.materials.append(MATS[f'Arena_Pennant{team if not wide else ("Red", "Navy", "Green")[pi_]}'])
        po = bpy.data.objects.new(me.name, me); col.objects.link(po)
        po.location = (q.x, q.y, q.z + 5.4)
        po.rotation_euler = (0, 0, random.uniform(0, 0.6) + yaw + math.pi / 2)
        m = po.modifiers.new('S', 'SOLIDIFY'); m.thickness = 0.04; m.offset = 0
        for poly in me.polygons: poly.use_smooth = True

    lights.append(('LIGHT_Tower', P(0, D / 2 + 4.0, H + 3.0)))

k = 0
for i in range(TOWERS):
    t = 2 * math.pi * (i + 0.5) / TOWERS
    if abs(math.sin(t) - 1) < 0.05:            # место над серединой «красной» стороны — под ложу
        continue
    tower(k, t); k += 1
tower(k, math.pi / 2, wide=True)            # большая ложа комментатора

# =====================================================================
# 2б. ПОЛОТНИЩА НА БОРТИКЕ вокруг поля (в цвет сектора)
# =====================================================================
skirts = {}
for i in range(60):
    t = 2 * math.pi * (i + 0.5) / 60
    team = team_of(t)
    if team not in skirts:
        bld_new = Builder(f'Arena_Skirts_{team}')
        bld_new.uv = bld_new.bm.loops.layers.uv.new('UVMap')
        skirts[team] = bld_new
    bld = skirts[team]
    p, n = ellipse(STAND_A, STAND_B, t, -0.08)
    tang = Vector((-n.y, n.x, 0))
    w, top = 3.6, FRONT_H - 0.3
    nu = 4
    cols = []
    for u in range(nu + 1):
        f = u / nu
        x = (f - 0.5) * w
        point = 0.9 * (1 - abs(2 * f - 1))
        cols.append((f, p + tang * x + Vector((0, 0, top)), p + tang * x + Vector((0, 0, 0.9 - point))))
    for u in range(nu):
        (fa, a_t, a_b), (fb, b_t, b_b) = cols[u], cols[u + 1]
        face = bld.face((a_b, b_b, b_t, a_t), f'Arena_Banner{team}')
        for lp, (uu, pz) in zip(face.loops, ((fa, a_b.z), (fb, b_b.z), (fb, b_t.z), (fa, a_t.z))):
            lp[bld.uv].uv = (uu, 0.55 + 0.43 * (pz / top))
for team, bld in skirts.items():
    bld.finish(uv_size=0)

# =====================================================================
# 3. РАЗМЕТКА ПОЛЯ: овальная граница, средняя линия, центральный круг, зоны вратарей
# =====================================================================
lines = Builder('Arena_FieldLines')
W = 0.35
def strip(points, closed=False):
    n = len(points)
    rng_ = range(n if closed else n - 1)
    for i in rng_:
        a, b = points[i], points[(i + 1) % n]
        dvec = (b - a).normalized()
        side = Vector((-dvec.y, dvec.x, 0)) * W / 2
        z = Vector((0, 0, 0.04))
        lines.face((a - side + z, b - side + z, b + side + z, a + side + z), 'Arena_Lines')
strip([Vector((PITCH_A * math.cos(t), PITCH_B * math.sin(t), 0)) for t in [2 * math.pi * i / 200 for i in range(200)]], True)
strip([Vector((0, -PITCH_B + 0.5, 0)), Vector((0, PITCH_B - 0.5, 0))])
strip([Vector((6 * math.cos(t), 6 * math.sin(t), 0)) for t in [2 * math.pi * i / 48 for i in range(48)]], True)
for sx in (-1, 1):
    arc = [Vector((sx * (68 - 17 * math.cos(t)), 17 * math.sin(t) * 1.15, 0)) for t in [math.pi * (i / 40 - 0.5) for i in range(41)]]
    strip(arc)
lines.finish(uv_size=0)

# =====================================================================
# 4. ПАРЯЩИЕ ФОНАРИ над полем (свет в Unity — по пустышкам)
# =====================================================================
lan = Builder('Arena_Lanterns')
for i, x in enumerate((-55, -18, 18, 55)):
    for y in (-14, 14):
        z = 34 + 3 * math.sin(i + y)
        lan.sphere((x, y, z), 0.9, 'Arena_Lantern', squash=1.25)
        lan.cylinder((x, y, z - 1.4), 0.5, 0.65, 0.35, 10, 'Arena_Iron')
        lan.cylinder((x, y, z + 1.1), 0.65, 0.2, 0.5, 10, 'Arena_Iron')
        lights.append(('LIGHT_Lantern', Vector((x, y, z))))
lan.finish(uv_size=0)

for i, (name, p) in enumerate(lights):
    e = bpy.data.objects.new(f'{name}_{i:02d}', None)
    e.location = p
    col.objects.link(e)

# =====================================================================
# 5. ЭКСПОРТ
# =====================================================================
bpy.ops.object.select_all(action='SELECT')
for o in bpy.context.selected_objects:
    if o.type == 'MESH':
        o.data.name = o.name
bpy.ops.export_scene.fbx(
    filepath=os.path.join(OUT, 'Arena.fbx'), use_selection=True, object_types={'MESH', 'EMPTY'},
    apply_scale_options='FBX_SCALE_ALL', apply_unit_scale=True, axis_forward='-Z', axis_up='Y',
    bake_space_transform=True, mesh_smooth_type='OFF', use_mesh_modifiers=True, add_leaf_bones=False,
    use_tspace=False, path_mode='STRIP')
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(OUT, 'Arena.blend'))
tris = sum(len(o.data.polygons) for o in bpy.data.objects if o.type == 'MESH')
print('objects', len(bpy.data.objects), 'faces', tris, 'stands top', round(TOP_Z, 1), 'back', round(BACK_D, 1))
