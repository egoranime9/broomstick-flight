"""Текстуры чугунного мяча: кованая поверхность с вмятинами, выпуклые ободы с двумя рядами заклёпок,
по центру ободов — светящаяся красная прожилка (чтобы мяч было видно ночью).
Атлас 4096x2048, клетки 4x2 по 1024 (UV как у багрового мяча). Выход: Albedo, Normal, MetallicSmoothness, Emission."""
import os, sys
import numpy as np
from PIL import Image

OUT = sys.argv[1]
C = 1024
BAND = 0.065
rng = np.random.default_rng(23)


def smooth_noise(size, cells, octaves=4, persistence=0.55):
    out = np.zeros((size, size), np.float32)
    amp, total = 1.0, 0.0
    for o in range(octaves):
        n = cells * (2 ** o)
        base = rng.normal(0, 1, (n + 1, n + 1)).astype(np.float32)
        out += np.array(Image.fromarray(base).resize((size, size), Image.BICUBIC)) * amp
        total += amp
        amp *= persistence
    out /= total
    return (out - out.min()) / (out.max() - out.min() + 1e-6)


def panel():
    y, x = np.mgrid[0:C, 0:C].astype(np.float32)
    a = (x + 0.5) / C
    b = 1 - (y + 0.5) / C
    dl, dr, db, dt = a, 1 - a, b, 1 - b
    d = np.minimum(np.minimum(dl, dr), np.minimum(db, dt))

    band = np.clip((BAND - d) / 0.01, 0, 1)
    band = band * band * (3 - 2 * band)
    channel = np.clip(1 - d / 0.011, 0, 1)                      # прожилка по центру обода (на стыке панелей)

    # кованые вмятины: много мягких лунок
    dents = np.zeros((C, C), np.float32)
    for _ in range(140):
        cx, cy = rng.uniform(0, C, 2)
        r = rng.uniform(25, 70)
        dist2 = ((x - cx) ** 2 + (y - cy) ** 2) / (r * r)
        dents -= np.exp(-dist2 * 2.5) * rng.uniform(0.4, 1.0)
    dents = (dents - dents.min()) / (dents.max() - dents.min() + 1e-6)

    rivets = np.zeros((C, C), np.float32)
    for edge in range(4):
        for k in range(1, 8):
            s = k / 8
            px, py = {0: (0.04, s), 1: (0.96, s), 2: (s, 0.04), 3: (s, 0.96)}[edge]
            rx, ry = px * C, (1 - py) * C
            dist = np.sqrt((x - rx) ** 2 + (y - ry) ** 2) / (0.017 * C)
            rivets = np.maximum(rivets, np.sqrt(np.clip(1 - dist * dist, 0, 1)))

    grain = smooth_noise(C, 120, 2, 0.5)
    height = (1 - band) * (0.35 * dents + 0.04 * grain) + band * (0.9 + 0.02 * grain)
    height += 0.3 * rivets - 0.55 * channel

    tone = smooth_noise(C, 5, 3, 0.5)
    iron = np.array([0.028, 0.027, 0.03]) * (0.7 + 0.6 * tone)[..., None]
    worn = np.array([0.11, 0.10, 0.095])
    edge_wear = np.clip((band - 0.5) * 2, 0, 1) * np.clip(1 - np.abs(d - 0.045) / 0.02, 0, 1)
    col = iron * (0.85 + 0.3 * dents)[..., None]
    col = col + (worn - col) * (0.6 * edge_wear + 0.7 * rivets)[..., None]
    col = col * (1 - 0.7 * channel)[..., None]
    # рыжеватая окалина в вмятинах
    rust = np.clip((0.35 - dents) * 3, 0, 1) * (1 - band) * smooth_noise(C, 8, 3, 0.5)
    col = col + (np.array([0.09, 0.035, 0.015]) - col) * (0.5 * rust)[..., None]

    metal = 0.85 * (1 - 0.6 * rust)
    smooth = 0.32 + 0.25 * band + 0.2 * rivets - 0.2 * rust + 0.05 * grain
    glow = channel * (0.75 + 0.25 * smooth_noise(C, 12, 2, 0.5))
    return height, col, metal, np.clip(smooth, 0, 1), glow


H = np.zeros((2 * C, 4 * C), np.float32)
COL = np.zeros((2 * C, 4 * C, 3), np.float32)
MET = np.zeros_like(H)
SM = np.zeros_like(H)
EM = np.zeros_like(H)
for ci, ri in [(0, 0), (1, 0), (2, 0), (3, 0), (0, 1), (1, 1)]:
    h, c, m, s, e = panel()
    y0, x0 = (1 - ri) * C, ci * C
    H[y0:y0 + C, x0:x0 + C] = h
    COL[y0:y0 + C, x0:x0 + C] = c
    MET[y0:y0 + C, x0:x0 + C] = m
    SM[y0:y0 + C, x0:x0 + C] = s
    EM[y0:y0 + C, x0:x0 + C] = e

gy, gx = np.gradient(H)
strength = 8.0
nx, ny, nz = -gx * strength, gy * strength, np.ones_like(H)
ln = np.sqrt(nx * nx + ny * ny + nz * nz)
normal = np.stack([nx / ln, ny / ln, nz / ln], -1) * 0.5 + 0.5

Image.fromarray((np.clip(COL, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(os.path.join(OUT, 'IronBall_Albedo.png'), optimize=True)
Image.fromarray((normal * 255).astype(np.uint8)).save(os.path.join(OUT, 'IronBall_Normal.png'), optimize=True)
ms = np.zeros((2 * C, 4 * C, 4), np.uint8)
ms[..., 0] = (MET * 255).astype(np.uint8)
ms[..., 3] = (SM * 255).astype(np.uint8)
Image.fromarray(ms, 'RGBA').save(os.path.join(OUT, 'IronBall_MetallicSmoothness.png'), optimize=True)
emi = np.stack([EM, EM * 0.22, EM * 0.05], -1)
Image.fromarray((np.clip(emi, 0, 1) * 255).astype(np.uint8)).save(os.path.join(OUT, 'IronBall_Emission.png'), optimize=True)
print('textures ok')
