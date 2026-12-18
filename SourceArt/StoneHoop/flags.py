"""Текстуры знамён и вымпелов: красная и зелёная, ткань с переплетением, золотая кайма, герб-кольцо с метлой."""
import sys, os, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(3)

TEAMS = {
    'Red': ((0.50, 0.05, 0.05), (0.80, 0.12, 0.10)),
    'Green': ((0.04, 0.24, 0.08), (0.12, 0.45, 0.16)),
}
GOLD = (0.83, 0.64, 0.24)
GOLD_DARK = (0.52, 0.36, 0.10)


def fabric(w, h, dark, light):
    """Ткань: переплетение нитей + крупные складки + шум."""
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    weave = 0.5 + 0.25 * np.sin(x * 1.9) * np.sin(y * 1.9) + 0.12 * np.sin(x * 0.95 + np.sin(y * 0.3))
    folds = 0.5 + 0.5 * np.sin(x / w * math.pi * 5 + np.sin(y / h * 6) * 0.8)
    noise = rng.normal(0, 1, (h // 8 + 1, w // 8 + 1)).astype(np.float32)
    noise = np.array(Image.fromarray(noise).resize((w, h), Image.BICUBIC))
    t = np.clip(0.55 * folds + 0.25 * weave + 0.08 * noise, 0, 1)[..., None]
    img = np.array(dark)[None, None] * (1 - t) + np.array(light)[None, None] * t
    return img


def to_img(arr):
    return Image.fromarray((np.clip(arr, 0, 1) ** (1 / 2.2) * 255).astype(np.uint8))


def gold(draw_fn, size, mask_img):
    """Рисует золотой узор по маске с лёгким объёмом."""
    pass


def emblem(draw, cx, cy, r, color, dark):
    # кольцо-обруч
    w = int(r * 0.22)
    draw.ellipse((cx - r - 4, cy - r - 4, cx + r + 4, cy + r + 4), outline=dark, width=w + 8)
    draw.ellipse((cx - r, cy - r, cx + r, cy + r), outline=color, width=w)
    # метла по диагонали сквозь кольцо: древко + прутья
    ang = math.radians(-35)
    dx, dy = math.cos(ang), math.sin(ang)
    L = r * 1.55
    x0, y0 = cx - dx * L, cy - dy * L
    x1, y1 = cx + dx * L * 0.55, cy + dy * L * 0.55
    draw.line((x0, y0, x1, y1), fill=dark, width=int(r * 0.13) + 6)
    draw.line((x0, y0, x1, y1), fill=color, width=int(r * 0.13))
    nx, ny = -dy, dx
    bw = r * 0.38
    tip = (cx + dx * L, cy + dy * L)
    poly = [(x1 + nx * bw * 0.35, y1 + ny * bw * 0.35), (tip[0] + nx * bw, tip[1] + ny * bw),
            (tip[0] - nx * bw, tip[1] - ny * bw), (x1 - nx * bw * 0.35, y1 - ny * bw * 0.35)]
    draw.polygon(poly, fill=color, outline=dark)
    for k in range(-3, 4):
        f = k / 3.5
        a = (x1 + nx * bw * 0.3 * f, y1 + ny * bw * 0.3 * f)
        b = (tip[0] + nx * bw * f, tip[1] + ny * bw * f)
        draw.line((a, b), fill=dark, width=3)
    # звёзды вокруг
    for k in range(3):
        a = math.radians(-90 + (k - 1) * 40)
        sx, sy = cx + math.cos(a) * r * 1.55, cy + math.sin(a) * r * 1.55
        star(draw, sx, sy, r * 0.16, color, dark)


def star(draw, x, y, s, color, dark):
    pts = []
    for i in range(10):
        a = math.pi / 2 + i * math.pi / 5
        rr = s if i % 2 == 0 else s * 0.45
        pts.append((x + math.cos(a) * rr, y - math.sin(a) * rr))
    draw.polygon(pts, fill=color, outline=dark)


def c255(c):
    return tuple(int((v ** (1 / 2.2)) * 255) for v in c)


for team, (dark, light) in TEAMS.items():
    # ---- знамя (UV: u поперёк 0..1, v снизу вверх 0..1) ----
    W, H = 512, 2048
    base = to_img(fabric(W, H, dark, light)).convert('RGB')
    d = ImageDraw.Draw(base)
    g, gd = c255(GOLD), c255(GOLD_DARK)
    m = 26
    d.rectangle((m, m, W - m, H - m), outline=gd, width=30)
    d.rectangle((m + 4, m + 4, W - m - 4, H - m - 4), outline=g, width=20)
    d.rectangle((m + 46, m + 46, W - m - 46, H - m - 46), outline=g, width=5)
    # верхняя «трубка» под перекладину
    d.rectangle((0, 0, W, 70), fill=gd)
    d.rectangle((0, 8, W, 58), fill=g)
    emblem(d, W // 2, int(H * 0.33), 150, g, gd)
    # орнамент-зигзаг внизу
    for i in range(8):
        x = 40 + i * (W - 80) / 7
        d.polygon([(x - 26, H * 0.80), (x, H * 0.80 + 44), (x + 26, H * 0.80)], fill=g, outline=gd)
    base = base.filter(ImageFilter.GaussianBlur(0.6))
    base.save(os.path.join(OUT, f'Banner_{team}.png'))

    # ---- вымпел (u вдоль, v поперёк) ----
    W, H = 1024, 512
    pen = to_img(fabric(W, H, dark, light)).convert('RGB')
    d = ImageDraw.Draw(pen)
    d.rectangle((0, 0, 60, H), fill=gd)                 # у древка
    d.rectangle((8, 0, 52, H), fill=g)
    for y0 in (int(H * 0.16), int(H * 0.80)):
        d.rectangle((60, y0 - 14, W, y0 + 14), fill=gd)
        d.rectangle((60, y0 - 8, W, y0 + 8), fill=g)
    star(d, 230, H // 2, 70, g, gd)
    pen = pen.filter(ImageFilter.GaussianBlur(0.6))
    pen.save(os.path.join(OUT, f'Pennant_{team}.png'))
print('flags ok')
