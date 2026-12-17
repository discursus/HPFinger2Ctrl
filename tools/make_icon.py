# -*- coding: utf-8 -*-
"""Generates app.ico / app_paused.ico for FingerCtrl (Pillow required)."""
import math
import os
import sys
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
RES = os.path.join(ROOT, "src", "FingerCtrl", "Resources")
PREVIEW = os.path.join(HERE, "preview")
os.makedirs(RES, exist_ok=True)
os.makedirs(PREVIEW, exist_ok=True)

S = 1024  # master size


def lerp(a, b, t):
    return int(round(a + (b - a) * t))


def rounded_mask(size, radius, ss=4):
    w = size * ss
    m = Image.new("L", (w, w), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle((0, 0, w - 1, w - 1), radius=radius * ss, fill=255)
    return m.resize((size, size), Image.LANCZOS)


def gradient(size, c1, c2):
    img = Image.new("RGB", (size, size), c1)
    px = img.load()
    for y in range(size):
        for x in range(size):
            t = (x * 0.35 + y * 0.65) / (size - 1)
            px[x, y] = (lerp(c1[0], c2[0], t), lerp(c1[1], c2[1], t), lerp(c1[2], c2[2], t))
    return img


def ellipse_points(cx, cy, rx, ry, a0, a1, step=4.0):
    pts = []
    n = max(2, int(abs(a1 - a0) / step) + 1)
    for i in range(n + 1):
        a = math.radians(a0 + (a1 - a0) * i / n)
        # 0 deg = east, 90 deg = south (screen coordinates)
        pts.append((cx + rx * math.cos(a), cy + ry * math.sin(a)))
    return pts


def draw_ridge(d, pts, width, fill=(255, 255, 255, 255)):
    """Draws a smooth thick stroke by stamping round dots along the polyline."""
    if len(pts) < 2:
        return
    r = width / 2.0
    spacing = max(1.0, width / 10.0)
    box = (0, 0, 0, 0)
    for i in range(len(pts) - 1):
        x0, y0 = pts[i]
        x1, y1 = pts[i + 1]
        seg = math.hypot(x1 - x0, y1 - y0)
        n = max(1, int(seg / spacing))
        for k in range(n + (1 if i == len(pts) - 2 else 0)):
            t = k / n
            x = x0 + (x1 - x0) * t
            y = y0 + (y1 - y0) * t
            d.ellipse((x - r, y - r, x + r, y + r), fill=fill)


def fingerprint_layer(scale, color=(255, 255, 255, 255)):
    """Draws the fingerprint onto a transparent RGBA layer of S x S."""
    layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    cx, cy = 512, 548
    w = int(46 * scale)
    # (index, angle intervals) - nested arches opening at the bottom
    ridges = [
        (0, [(128, 412)]),
        (1, [(122, 250), (262, 405), (417, 432)]),
        (2, [(140, 292), (304, 398)]),
        (3, [(150, 262), (276, 386)]),
        (4, [(160, 252), (270, 372)]),
        (5, [(172, 232), (296, 358)]),
    ]
    for i, intervals in ridges:
        rx = 84 + 56 * i
        ry = 118 + 76 * i
        for (a0, a1) in intervals:
            pts = ellipse_points(cx, cy, rx, ry, a0, a1)
            draw_ridge(d, pts, w, color)
    # short "delta" strokes near the bottom to make it look less like plain rings
    for (rx, ry, a0, a1) in [(150, 210, 108, 142), (320, 420, 62, 84)]:
        pts = ellipse_points(cx, cy, rx, ry, a0, a1)
        draw_ridge(d, pts, w, color)
    return layer


def make_icon(paused=False, size=S):
    if paused:
        c1, c2 = (100, 116, 139), (71, 85, 105)  # slate
    else:
        c1, c2 = (13, 148, 136), (29, 78, 216)  # teal -> blue
    bg = gradient(size, c1, c2).convert("RGBA")
    mask = rounded_mask(size, 216)
    bg.putalpha(mask)

    # subtle top highlight
    hl = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    hd = ImageDraw.Draw(hl)
    hd.ellipse((-size * 0.25, -size * 0.72, size * 1.25, size * 0.42), fill=(255, 255, 255, 26))
    bg = Image.alpha_composite(bg, Image.composite(hl, Image.new("RGBA", (size, size), (0, 0, 0, 0)), mask))

    # fingerprint: thicker on small sizes so it stays readable
    scale = 1.35 if size <= 24 else (1.15 if size <= 48 else 1.0)
    fp = fingerprint_layer(scale)
    if paused:
        # grayscale fingerprint
        r, g, b, a = fp.split()
        gray = Image.merge("RGBA", (r, g, b, a))
        fp = gray
    bg = Image.alpha_composite(bg, fp)

    if paused:
        # amber "pause" badge at bottom-right
        badge = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        bd = ImageDraw.Draw(badge)
        cx, cy, r = 742, 742, 176
        bd.ellipse((cx - r, cy - r, cx + r, cy + r), fill=(245, 158, 11, 255), outline=(255, 255, 255, 255), width=28)
        bw, bh, gap = 52, 160, 52
        bd.rounded_rectangle((cx - gap - bw, cy - bh // 2, cx - gap, cy + bh // 2), radius=18, fill=(30, 41, 59, 255))
        bd.rounded_rectangle((cx + gap, cy - bh // 2, cx + gap + bw, cy + bh // 2), radius=18, fill=(30, 41, 59, 255))
        bg = Image.alpha_composite(bg, badge)
    return bg


def render_at(master, size):
    return master.resize((size, size), Image.LANCZOS)


SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]


def save_ico(master, path):
    base = master.resize((256, 256), Image.LANCZOS)
    base.save(path, format="ICO", sizes=[(s, s) for s in SIZES], bitmap_format="bmp")
    with Image.open(path) as ico:
        print("wrote", path, os.path.getsize(path), "bytes, sizes:", sorted(ico.ico.sizes()))


def save_preview(master, name):
    sheet = Image.new("RGBA", (256 + 128 + 64 + 48 + 32 + 24 + 16 + 80, 280), (243, 244, 246, 255))
    x = 10
    for s in [256, 128, 64, 48, 32, 24, 16]:
        im = render_at(master, s)
        sheet.alpha_composite(im, (x, 270 - s))
        x += s + 10
    sheet.convert("RGB").save(os.path.join(PREVIEW, name))
    print("preview", os.path.join(PREVIEW, name))


def main():
    normal = make_icon(False)
    paused = make_icon(True)
    render_at(normal, 256).save(os.path.join(PREVIEW, "app_256.png"))
    render_at(paused, 256).save(os.path.join(PREVIEW, "app_paused_256.png"))
    save_preview(normal, "sheet_normal.png")
    save_preview(paused, "sheet_paused.png")
    save_ico(normal, os.path.join(RES, "app.ico"))
    save_ico(paused, os.path.join(RES, "app_paused.ico"))


if __name__ == "__main__":
    main()
