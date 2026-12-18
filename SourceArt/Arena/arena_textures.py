"""Бесшовные текстуры арены (1024², одна плитка = 2 м): каменная кладка, доски трибун, черепица.
Нарочно простые — арена большая, важнее масштаб, чем детали. Выход: *_Albedo.png и *_Normal.png."""
import os, sys
import numpy as np
from PIL import Image

OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
S = 1024
rng = np.random.default_rng(42)


def tile_noise(scale_cells, octaves=4, persistence=0.5):
    """Периодический шум через FFT — края плитки совпадают."""
    out = np.zeros((S, S), np.float32)
    amp, total = 1.0, 0.0
    for o in range(octaves):
        f = scale_cells * (2 ** o)
        white = rng.normal(0, 1, (S, S))
        F = np.fft.fft2(white)
        ky = np.fft.fftfreq(S)[:, None] * S
        kx = np.fft.fftfreq(S)[None, :] * S
        k = np.sqrt(kx * kx + ky * ky)
        mask = np.exp(-(k / f) ** 2)
        n = np.real(np.fft.ifft2(F * mask)).astype(np.float32)
        n = (n - n.mean()) / (n.std() + 1e-6)
        out += n * amp
        total += amp
        amp *= persistence
    out /= total
    return (out - out.min()) / (out.max() - out.min())


def normal_from_height(h, strength):
    gy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5
    gx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5
    nx, ny, nz = -gx * strength, gy * strength, np.ones_like(h)
    l = np.sqrt(nx * nx + ny * ny + nz * nz)
    return np.stack([nx / l, ny / l, nz / l], -1) * 0.5 + 0.5


def save(name, color, normal):
    Image.fromarray((np.clip(color, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8)).save(os.path.join(OUT, name + '_Albedo.png'), optimize=True)
    Image.fromarray((normal * 255).astype(np.uint8)).save(os.path.join(OUT, name + '_Normal.png'), optimize=True)


y, x = np.mgrid[0:S, 0:S].astype(np.float32)

# ---------------- каменная кладка: 4 ряда по 2 блока (блок 1 × 0.5 м), со сдвигом ----------------
rows, cols, mortar = 4, 2, 9
row = (y // (S / rows)).astype(int)
shift = (row % 2) * (S / cols / 2)
bx = ((x + shift) % S) // (S / cols)
block_id = row * 7 + bx.astype(int) * 13
in_y = (y % (S / rows))
in_x = ((x + shift) % (S / cols))
edge = np.minimum(np.minimum(in_y, S / rows - in_y), np.minimum(in_x, S / cols - in_x))
mortar_mask = np.clip(1 - (edge - mortar) / 6, 0, 1)
rand_tone = np.vectorize(lambda i: np.random.default_rng(int(i)).uniform(0.82, 1.15))(block_id).astype(np.float32)
n1 = tile_noise(6, 4)
n2 = tile_noise(40, 3)
stone = np.array([0.36, 0.34, 0.31])[None, None] * (rand_tone * (0.8 + 0.35 * n1) * (0.9 + 0.2 * n2))[..., None]
stone = stone * (1 - 0.6 * mortar_mask)[..., None] + np.array([0.12, 0.11, 0.10]) * (0.6 * mortar_mask)[..., None]
bevel = np.clip(edge / 28, 0, 1)
h = bevel * 0.8 + 0.12 * n2 + 0.08 * n1 - 0.5 * mortar_mask
save('Arena_Stone', stone, normal_from_height(h, 6))

# ---------------- доски: 6 досок поперёк плитки, волокна вдоль ----------------
planks = 6
pid = (y // (S / planks)).astype(int)
in_p = y % (S / planks)
gap = np.clip(1 - np.minimum(in_p, S / planks - in_p) / 5, 0, 1)
grain = tile_noise(3, 3)
streak = 0.5 + 0.5 * np.sin((y + grain * 120) * 0.35 + pid * 3)
ptone = np.vectorize(lambda i: np.random.default_rng(int(i) + 99).uniform(0.85, 1.15))(pid).astype(np.float32)
wood = np.array([0.42, 0.30, 0.19])[None, None] * (ptone * (0.85 + 0.15 * streak) * (0.85 + 0.3 * tile_noise(10, 3)))[..., None]
wood = wood * (1 - 0.7 * gap)[..., None]
h = 0.8 - 0.8 * gap + 0.05 * streak
save('Arena_Wood', wood, normal_from_height(h, 5))

# ---------------- черепица: ряды полукруглых плиток (светлая — красится цветом материала) ----------------
rows = 8
r_h = S / rows
row = (y // r_h).astype(int)
shift = (row % 2) * (S / 16)
cell = S / 8
cx = ((x + shift) % cell) - cell / 2
cy = (y % r_h)
scallop = np.clip((cy - (np.abs(cx) / (cell / 2)) ** 2 * r_h * 0.35) / (r_h * 0.65), 0, 1)
edge_dark = np.clip(1 - scallop * 4, 0, 1)
roof = np.array([0.55, 0.53, 0.52])[None, None] * (0.75 + 0.35 * tile_noise(12, 3))[..., None]
roof = roof * (1 - 0.55 * edge_dark)[..., None]
h = scallop * 0.9 + 0.05 * tile_noise(40, 2)
save('Arena_Roof', roof, normal_from_height(h, 5))
print('arena textures ok')
