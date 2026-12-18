"""Текстуры мяча: багровая кожа с зерном, утопленные швы, двойные стежки светлой нитью, тиснёный герб на двух панелях.
Атлас 4096x2048, клетки 4x2 по 1024 (как UV в build_ball.py). Выход: Albedo, Normal (OpenGL), MetallicSmoothness."""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = sys.argv[1]
C = 1024
GROOVE = 0.06
rng = np.random.default_rng(11)


def smooth_noise(size, cells, octaves=4, persistence=0.55):
    out = np.zeros((size, size), np.float32)
    amp, total = 1.0, 0.0
    for o in range(octaves):
        n = cells * (2 ** o)
        base = rng.normal(0, 1, (n + 1, n + 1)).astype(np.float32)
        img = Image.fromarray(base).resize((size, size), Image.BICUBIC)
        out += np.array(img) * amp
        total += amp
        amp *= persistence
    out /= total
    return (out - out.min()) / (out.max() - out.min() + 1e-6)


def emblem_mask(size):
    """Герб как на знамёнах: кольцо, сквозь которое летит метла, и три звезды."""
    im = Image.new('L', (size, size), 0)
    d = ImageDraw.Draw(im)
    cx, cy, r = size / 2, size / 2, size * 0.2
    d.ellipse((cx - r, cy - r, cx + r, cy + r), outline=255, width=int(size * 0.035))
    ang = math.radians(-35)
    dx, dy = math.cos(ang), math.sin(ang)
    L = r * 1.6
    d.line((cx - dx * L, cy - dy * L, cx + dx * L * 0.5, cy + dy * L * 0.5), fill=255, width=int(size * 0.022))
    nx, ny = -dy, dx
    x1, y1 = cx + dx * L * 0.5, cy + dy * L * 0.5
    tx, ty = cx + dx * L, cy + dy * L
    bw = r * 0.38
    d.polygon([(x1 + nx * bw * 0.3, y1 + ny * bw * 0.3), (tx + nx * bw, ty + ny * bw),
               (tx - nx * bw, ty - ny * bw), (x1 - nx * bw * 0.3, y1 - ny * bw * 0.3)], fill=255)
    for k in (-1, 0, 1):
        a = math.radians(-90 + k * 38)
        sx, sy, s = cx + math.cos(a) * r * 1.6, cy + math.sin(a) * r * 1.6, size * 0.035
        pts = [(sx + math.cos(math.pi / 2 + i * math.pi / 5) * (s if i % 2 == 0 else s * 0.45),
                sy - math.sin(math.pi / 2 + i * math.pi / 5) * (s if i % 2 == 0 else s * 0.45)) for i in range(10)]
        d.polygon(pts, fill=255)
    return np.array(im.filter(ImageFilter.GaussianBlur(size * 0.004))).astype(np.float32) / 255


def panel(with_emblem):
    y, x = np.mgrid[0:C, 0:C].astype(np.float32)
    a = (x + 0.5) / C                 # поперёк панели
    b = 1 - (y + 0.5) / C             # снизу вверх (как v в UV)
    d_left, d_right, d_bottom, d_top = a, 1 - a, b, 1 - b
    d = np.minimum(np.minimum(d_left, d_right), np.minimum(d_bottom, d_top))

    # шов: широкая мягкая ложбина + узкая щель по самому краю
    t = np.clip(1 - d / GROOVE, 0, 1)
    soft = t * t * (3 - 2 * t)
    slit = np.clip(1 - d / 0.008, 0, 1)
    height = 1.0 - 0.45 * soft - 0.6 * slit

    # двойная строчка: короткие наклонные стежки по обе стороны шва
    thread = np.zeros_like(a)
    for dist, s_along in ((d_left, b), (d_right, b), (d_bottom, a), (d_top, a)):
        nearest = dist <= np.minimum.reduce([d_left, d_right, d_bottom, d_top]) + 1e-6
        for row in (0.03,):
            band = np.clip(1 - np.abs(dist - row) / 0.0075, 0, 1)
            phase = np.mod(s_along / 0.03 + (dist - row) * 30, 1.0)
            dash = np.clip(1 - np.abs(phase - 0.5) / 0.22, 0, 1)
            thread = np.maximum(thread, band * dash * nearest)
    thread = np.clip(thread * 1.6, 0, 1)
    height += 0.35 * thread

    # кожа: «пупырчатое» зерно + мягкие вмятины
    grain = smooth_noise(C, 96, 3, 0.5)
    pebble = 1 - np.abs(grain - 0.5) * 2
    dents = smooth_noise(C, 6, 3, 0.5)
    height += 0.05 * pebble + 0.12 * dents

    emb = np.zeros_like(a)
    if with_emblem:
        emb = emblem_mask(C)
        height -= 0.22 * emb

    # потёртости
    wear = smooth_noise(C, 10, 4, 0.6)
    wear = np.clip((wear - 0.68) * 3, 0, 1) * (1 - soft)

    # цвет
    tone = smooth_noise(C, 4, 3, 0.5)
    dark = np.array([0.075, 0.002, 0.008])
    light = np.array([0.20, 0.005, 0.016])
    col = dark + (light - dark) * (0.35 + 0.5 * tone + 0.15 * pebble)[..., None]
    col = col * (1 - 0.18 * emb)[..., None]
    col = col + (np.array([0.30, 0.05, 0.04]) - col) * (0.35 * wear)[..., None]
    col = col * (1 - 0.55 * soft - 0.3 * slit)[..., None]
    thread_col = np.array([0.42, 0.33, 0.20]) * (0.85 + 0.15 * grain)[..., None]
    col = col * (1 - thread[..., None]) + thread_col * thread[..., None]

    smooth = 0.42 + 0.08 * tone - 0.18 * soft + 0.12 * wear - 0.15 * thread
    return height, col, np.clip(smooth, 0, 1)


H = np.zeros((2 * C, 4 * C), np.float32)
COL = np.zeros((2 * C, 4 * C, 3), np.float32)
SM = np.zeros((2 * C, 4 * C), np.float32)
cells = [(0, 0, True), (1, 0, True), (2, 0, False), (3, 0, False), (0, 1, False), (1, 1, False)]
for col_i, row_i, emblem in cells:
    h, c, s = panel(emblem)
    y0 = (1 - row_i) * C
    x0 = col_i * C
    H[y0:y0 + C, x0:x0 + C] = h
    COL[y0:y0 + C, x0:x0 + C] = c
    SM[y0:y0 + C, x0:x0 + C] = s

# нормали из высоты (OpenGL: зелёный — вверх по V)
strength = 9.0
gy, gx = np.gradient(H)
nx = -gx * strength
ny = gy * strength            # строки идут вниз, а V — вверх
nz = np.ones_like(H)
ln = np.sqrt(nx * nx + ny * ny + nz * nz)
normal = np.stack([nx / ln, ny / ln, nz / ln], -1) * 0.5 + 0.5

srgb = np.clip(COL, 0, 1) ** (1 / 2.2)
Image.fromarray((srgb * 255).astype(np.uint8)).save(os.path.join(OUT, 'Ball_Albedo.png'))
Image.fromarray((normal * 255).astype(np.uint8)).save(os.path.join(OUT, 'Ball_Normal.png'))
ms = np.zeros((2 * C, 4 * C, 4), np.uint8)
ms[..., 3] = (SM * 255).astype(np.uint8)
Image.fromarray(ms, 'RGBA').save(os.path.join(OUT, 'Ball_MetallicSmoothness.png'))
print('textures ok')
