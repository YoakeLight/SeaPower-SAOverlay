from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageChops
import numpy as np
import math
import os


W = 512
S = 4
HW = W * S
ROOT = os.path.dirname(os.path.abspath(__file__))
OUT_JPG = os.path.join(ROOT, "thumbnail.jpg")
FONT_REG = r"C:\Windows\Fonts\msyh.ttc"
FONT_BOLD = r"C:\Windows\Fonts\msyhbd.ttc"

_fonts = {}


def font(kind, size):
    key = (kind, size)
    if key not in _fonts:
        _fonts[key] = ImageFont.truetype(FONT_BOLD if kind == "bold" else FONT_REG, size, index=0)
    return _fonts[key]


def rgba(color, alpha=255):
    return (color[0], color[1], color[2], alpha)


def pbox(cx, cy, r):
    return ((cx - r) * S, (cy - r) * S, (cx + r) * S, (cy + r) * S)


def rotate(cx, cy, pts, scale=1.0, angle=0.0):
    a = math.radians(angle)
    ca = math.cos(a)
    sa = math.sin(a)
    out = []
    for x, y in pts:
        x *= scale
        y *= scale
        rx = x * ca - y * sa
        ry = x * sa + y * ca
        out.append(((cx + rx) * S, (cy + ry) * S))
    return out


def ellipse_pts(rx, ry, n=36, oy=0.0):
    out = []
    for i in range(n):
        t = 2.0 * math.pi * i / n
        out.append((math.cos(t) * rx, math.sin(t) * ry + oy))
    return out


def dashed(draw, p0, p1, color, width, dash_len, gap_len):
    dx = p1[0] - p0[0]
    dy = p1[1] - p0[1]
    dist = math.hypot(dx, dy)
    if dist <= 0:
        return
    ux = dx / dist
    uy = dy / dist
    t = 0.0
    while t < dist:
        end = min(t + dash_len, dist)
        draw.line(
            [
                (p0[0] + ux * t, p0[1] + uy * t),
                (p0[0] + ux * end, p0[1] + uy * end),
            ],
            fill=color,
            width=width,
        )
        t += dash_len + gap_len


def make_background():
    yy, xx = np.mgrid[0:HW, 0:HW].astype(np.float32)
    xn = xx / (HW - 1)
    yn = yy / (HW - 1)
    t = 0.60 * yn + 0.40 * xn
    top = np.array([5, 17, 28], dtype=np.float32)
    bottom = np.array([7, 24, 37], dtype=np.float32)
    arr = top[None, None, :] + (bottom - top)[None, None, :] * t[..., None]

    def add_glow(cx, cy, r, color, strength):
        d2 = ((xx - cx * S) ** 2 + (yy - cy * S) ** 2) / ((r * S) ** 2)
        arr[:] += np.array(color, dtype=np.float32)[None, None, :] * (np.exp(-d2 * 2.1) * strength)[..., None]

    add_glow(436, 78, 155, (17, 62, 86), 0.9)
    add_glow(80, 395, 270, (8, 39, 56), 0.8)
    add_glow(430, 480, 230, (6, 32, 47), 0.9)

    d = np.sqrt(((xn - 0.5) / 0.77) ** 2 + ((yn - 0.46) / 0.72) ** 2)
    vig = 1.0 - 0.25 * np.clip((d - 0.54) / 0.66, 0, 1)
    arr *= vig[..., None]
    rng = np.random.default_rng(20261230)
    arr += rng.normal(0, 0.55, (HW, HW, 1)).astype(np.float32)
    base = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB").convert("RGBA")

    grid = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grid)
    for x in range(0, W + 1, 32):
        major = (x % 128 == 0)
        gd.line([(x * S, 0), (x * S, HW - 1)], fill=(98, 177, 210, 58 if major else 28), width=3 if major else 2)
    for y in range(0, W + 1, 32):
        major = (y % 128 == 0)
        gd.line([(0, y * S), (HW - 1, y * S)], fill=(98, 177, 210, 58 if major else 28), width=3 if major else 2)
    return Image.alpha_composite(base, grid)


def draw_emblem(canvas):
    cx, cy, R = 436, 80, 38
    halo = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    hd = ImageDraw.Draw(halo)
    hd.ellipse(pbox(cx, cy, 42), fill=(15, 55, 78, 125))
    halo = halo.filter(ImageFilter.GaussianBlur(6 * S))
    canvas.alpha_composite(halo)

    disc = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    dd = ImageDraw.Draw(disc)
    dd.ellipse(pbox(cx, cy, 38.5), fill=(4, 18, 29, 205))
    canvas.alpha_composite(disc)

    outline_glow = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    og = ImageDraw.Draw(outline_glow)
    og.ellipse(pbox(cx, cy, R), outline=(92, 194, 229, 100), width=3 * S)
    ang = math.radians(-32)
    og.line(
        [
            (cx * S + math.cos(ang) * 6 * S, cy * S + math.sin(ang) * 6 * S),
            (cx * S + math.cos(ang) * (R - 2) * S, cy * S + math.sin(ang) * (R - 2) * S),
        ],
        fill=(118, 222, 255, 120),
        width=4 * S,
    )
    outline_glow = outline_glow.filter(ImageFilter.GaussianBlur(3 * S))
    canvas.alpha_composite(outline_glow)

    sweep = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    sd = ImageDraw.Draw(sweep)
    for deg in range(-112, -28):
        a0 = math.radians(deg)
        a1 = math.radians(deg + 0.9)
        p1 = (cx * S + math.cos(a0) * R * S, cy * S + math.sin(a0) * R * S)
        p2 = (cx * S + math.cos(a1) * R * S, cy * S + math.sin(a1) * R * S)
        alpha = int(3 + (deg + 112) * 0.62)
        sd.polygon([(cx * S, cy * S), p1, p2], fill=(78, 188, 228, alpha))
    sweep = sweep.filter(ImageFilter.GaussianBlur(2 * S))
    mask = Image.new("L", (HW, HW), 0)
    ImageDraw.Draw(mask).ellipse(pbox(cx, cy, R - 2), fill=255)
    sweep.putalpha(ImageChops.multiply(sweep.getchannel("A"), mask))
    canvas.alpha_composite(sweep)

    ring = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    rd.ellipse(pbox(cx, cy, 34), outline=(94, 192, 226, 80), width=3)
    rd.ellipse(pbox(cx, cy, 24), outline=(98, 200, 233, 140), width=4)
    rd.ellipse(pbox(cx, cy, 12), outline=(98, 200, 233, 95), width=3)
    rd.line([(cx * S - R * S, cy * S), (cx * S + R * S, cy * S)], fill=(110, 190, 220, 30), width=2)
    rd.line([(cx * S, cy * S - R * S), (cx * S, cy * S + R * S)], fill=(110, 190, 220, 30), width=2)
    for k in range(12):
        a = math.radians(k * 30)
        r1, r2 = 39.5, 43.0
        rd.line(
            [
                (cx * S + math.cos(a) * r1 * S, cy * S + math.sin(a) * r1 * S),
                (cx * S + math.cos(a) * r2 * S, cy * S + math.sin(a) * r2 * S),
            ],
            fill=(118, 199, 229, 100),
            width=3,
        )
    rd.line(
        [
            (cx * S + math.cos(ang) * 5 * S, cy * S + math.sin(ang) * 5 * S),
            (cx * S + math.cos(ang) * (R - 2) * S, cy * S + math.sin(ang) * (R - 2) * S),
        ],
        fill=(143, 232, 255, 175),
        width=3,
    )
    canvas.alpha_composite(ring)

    blip_glow = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    bgd = ImageDraw.Draw(blip_glow)
    for bx, by, col in [(445, 67, (241, 250, 255)), (451, 94, (255, 231, 82)), (425, 93, (65, 242, 145))]:
        bgd.ellipse(pbox(bx, by, 3.8), fill=rgba(col, 150))
    blip_glow = blip_glow.filter(ImageFilter.GaussianBlur(2 * S))
    canvas.alpha_composite(blip_glow)
    blip = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    bd = ImageDraw.Draw(blip)
    for bx, by, col, r in [(445, 67, (247, 252, 255), 1.9), (451, 94, (255, 236, 98), 1.7), (425, 93, (74, 247, 153), 1.5)]:
        bd.ellipse(pbox(bx, by, r), fill=rgba(col, 255))
    bd.ellipse(pbox(cx, cy, 1.4), fill=(235, 250, 255, 235))
    bd.line([(cx * S - 4.5 * S, cy * S), (cx * S + 4.5 * S, cy * S)], fill=(185, 235, 250, 160), width=3)
    bd.line([(cx * S, cy * S - 4.5 * S), (cx * S, cy * S + 4.5 * S)], fill=(185, 235, 250, 160), width=3)
    canvas.alpha_composite(blip)


JET = [
    (0, -14.0), (1.8, -7.2), (3.0, -4.6), (13.5, 0.8), (13.5, 3.8), (3.4, 1.8),
    (2.6, 7.4), (6.8, 10.8), (6.8, 13.2), (1.4, 11.6), (0, 13.6), (-1.4, 11.6),
    (-6.8, 13.2), (-6.8, 10.8), (-2.6, 7.4), (-3.4, 1.8), (-13.5, 3.8), (-13.5, 0.8),
    (-3.0, -4.6), (-1.8, -7.2),
]
SHIP = [
    (0, -15.0), (2.5, -10.0), (4.2, -3.0), (4.7, 4.0), (3.7, 10.0), (2.2, 13.0),
    (-2.2, 13.0), (-3.7, 10.0), (-4.7, 4.0), (-4.2, -3.0), (-2.5, -10.0),
]
SUPER = [(0, -4.2), (2.2, -1.5), (2.2, 3.2), (-2.2, 3.2), (-2.2, -1.5)]


def panel_pbox(cx, cy, r):
    return ((cx - r) * S, (cy - r) * S, (cx + r) * S, (cy + r) * S)


def make_panel():
    pw, ph = 448, 272
    LW, LH = pw * S, ph * S
    ly, lx = np.mgrid[0:LH, 0:LW].astype(np.float32)
    tx = lx / (LW - 1)
    ty = ly / (LH - 1)
    t = 0.55 * ty + 0.45 * tx
    c_top = np.array([10, 33, 48], dtype=np.float32)
    c_bot = np.array([5, 19, 31], dtype=np.float32)
    arr = c_top[None, None, :] + (c_bot - c_top)[None, None, :] * t[..., None]

    def add_glow(cx, cy, r, color, strength):
        d2 = ((lx - cx * S) ** 2 + (ly - cy * S) ** 2) / ((r * S) ** 2)
        arr[:] += np.array(color, dtype=np.float32)[None, None, :] * (np.exp(-d2 * 2.2) * strength)[..., None]

    add_glow(166, 166, 135, (10, 44, 61), 0.95)
    add_glow(380, 62, 150, (6, 28, 42), 0.6)
    rx = (lx / LW - 0.5) / 0.68
    ry = (ly / LH - 0.5) / 0.62
    dd = np.sqrt(rx * rx + ry * ry)
    vig = 1.0 - 0.25 * np.clip((dd - 0.52) / 0.68, 0, 1)
    arr *= vig[..., None]
    rng = np.random.default_rng(512)
    arr += rng.normal(0, 0.45, (LH, LW, 1)).astype(np.float32)
    panel = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGB").convert("RGBA")

    grid = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grid)
    for x in range(0, pw + 1, 32):
        major = (x % 128 == 0)
        gd.line([(x * S, 0), (x * S, LH - 1)], fill=(104, 177, 202, 56 if major else 28), width=3 if major else 2)
    for y in range(0, ph + 1, 32):
        major = (y % 128 == 0)
        gd.line([(0, y * S), (LW - 1, y * S)], fill=(104, 177, 202, 56 if major else 28), width=3 if major else 2)
    panel = Image.alpha_composite(panel, grid)

    coast = [
        (448, 24), (434, 28), (425, 36), (421, 50), (409, 57), (401, 70), (391, 81),
        (383, 96), (380, 111), (386, 124), (397, 132), (394, 147), (402, 160), (405, 174),
        (417, 188), (419, 204), (430, 217), (448, 222),
    ]
    land = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    ld = ImageDraw.Draw(land)
    ld.polygon([(x * S, y * S) for x, y in coast], fill=(14, 43, 47, 245))
    island = [(318, 231), (324, 228), (332, 231), (336, 236), (330, 240), (323, 239), (317, 236)]
    ld.polygon([(x * S, y * S) for x, y in island], fill=(14, 43, 47, 245))
    panel.alpha_composite(land)

    coast_glow = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    cgd = ImageDraw.Draw(coast_glow)
    cgd.line([(x * S, y * S) for x, y in coast], fill=(48, 119, 128, 95), width=4 * S, joint="curve")
    cgd.line([(x * S, y * S) for x, y in island + [island[0]]], fill=(48, 119, 128, 75), width=2 * S, joint="curve")
    coast_glow = coast_glow.filter(ImageFilter.GaussianBlur(2 * S))
    panel.alpha_composite(coast_glow)

    coast_line = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    cld = ImageDraw.Draw(coast_line)
    cld.line([(x * S, y * S) for x, y in coast], fill=(73, 149, 153, 155), width=4, joint="curve")
    cld.line([(x * S, y * S) for x, y in island + [island[0]]], fill=(70, 141, 147, 150), width=4, joint="curve")
    contours = [
        [(438, 38), (429, 42), (424, 52), (421, 64), (414, 74), (408, 88), (403, 100)],
        [(442, 64), (434, 70), (430, 80), (424, 92), (421, 104)],
        [(430, 130), (420, 136), (415, 148), (420, 160)],
        [(436, 174), (426, 182), (425, 194), (433, 206)],
        [(440, 210), (432, 215), (429, 219)],
    ]
    for line in contours:
        cld.line([(x * S, y * S) for x, y in line], fill=(35, 81, 84, 150), width=3, joint="curve")
    panel.alpha_composite(coast_line)

    cx, cy = 166, 166
    fill = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    ImageDraw.Draw(fill).ellipse(panel_pbox(cx, cy, 26), fill=(255, 255, 255, 28))
    panel.alpha_composite(fill)

    ring_specs = [
        (42, (236, 247, 255, 190), 5),
        (58, (255, 234, 80, 185), 5),
        (73, (65, 246, 141, 178), 5),
        (88, (255, 91, 94, 195), 6),
    ]
    ring_glow = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    rgd = ImageDraw.Draw(ring_glow)
    for r, col, _ in ring_specs:
        rgd.ellipse(panel_pbox(cx, cy, r), outline=rgba(col[:3], 85), width=14)
    ring_glow = ring_glow.filter(ImageFilter.GaussianBlur(9))
    panel.alpha_composite(ring_glow)

    ring = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    for r, col, width in ring_specs:
        rd.ellipse(panel_pbox(cx, cy, r), outline=col, width=width)
    for k in range(12):
        a = math.radians(k * 30)
        rd.line(
            [
                (cx * S + math.cos(a) * 89.5 * S, cy * S + math.sin(a) * 89.5 * S),
                (cx * S + math.cos(a) * 93.0 * S, cy * S + math.sin(a) * 93.0 * S),
            ],
            fill=(255, 113, 113, 105),
            width=3,
        )
    panel.alpha_composite(ring)

    contacts = [
        ((278, 105), (238, 247, 255), False),
        ((337, 188), (255, 233, 76), False),
        ((236, 228), (64, 246, 140), False),
        ((78, 124), (224, 128, 255), True),
    ]
    link_glow = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    lgd = ImageDraw.Draw(link_glow)
    for (ex, ey), col, is_dash in contacts:
        dx = ex - cx
        dy = ey - cy
        dist = math.hypot(dx, dy)
        ux = dx / dist
        uy = dy / dist
        p0 = ((cx + ux * 16.5) * S, (cy + uy * 16.5) * S)
        p1 = (ex * S, ey * S)
        if is_dash:
            dashed(lgd, p0, p1, rgba(col, 88), 11, 24, 17)
        else:
            lgd.line([p0, p1], fill=rgba(col, 88), width=11)
    link_glow = link_glow.filter(ImageFilter.GaussianBlur(9))
    panel.alpha_composite(link_glow)

    links = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    lkd = ImageDraw.Draw(links)
    for (ex, ey), col, is_dash in contacts:
        dx = ex - cx
        dy = ey - cy
        dist = math.hypot(dx, dy)
        ux = dx / dist
        uy = dy / dist
        p0 = ((cx + ux * 16.5) * S, (cy + uy * 16.5) * S)
        p1 = (ex * S, ey * S)
        if is_dash:
            dashed(lkd, p0, p1, rgba(col, 238), 5, 24, 17)
        else:
            lkd.line([p0, p1], fill=rgba(col, 232), width=6)
    panel.alpha_composite(links)

    icon_glow = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    icon = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))

    gd = ImageDraw.Draw(icon_glow)
    gd.polygon(rotate(278, 105, JET, 0.97, 34), fill=(234, 248, 255, 150))
    gd.polygon(rotate(166, 166, SHIP, 0.72, 28), fill=(138, 230, 255, 125))
    gd.ellipse(panel_pbox(166, 166, 15.2), outline=(100, 225, 255, 95), width=16)
    diamond = rotate(337, 188, [(0, -11), (11, 0), (0, 11), (-11, 0)], 1.0, 0)
    gd.polygon(diamond, fill=(255, 232, 76, 80))
    gd.line(diamond + [diamond[0]], fill=(255, 232, 76, 95), width=15, joint="curve")
    hull = rotate(236, 228, ellipse_pts(13.6, 5.6), 1.0, 24)
    gd.polygon(hull, fill=(64, 246, 140, 95))
    sdglow = rotate(236, 228, ellipse_pts(3.9, 2.9, oy=-4.2), 1.0, 24)
    gd.polygon(sdglow, fill=(64, 246, 140, 95))
    esm = rotate(78, 124, [(0, -10), (10, 0), (0, 10), (-10, 0)], 1.0, 0)
    gd.polygon(esm, fill=(224, 128, 255, 70))
    gd.line(esm + [esm[0]], fill=(224, 128, 255, 90), width=15, joint="curve")
    icon_glow = icon_glow.filter(ImageFilter.GaussianBlur(9))
    panel.alpha_composite(icon_glow)

    d = ImageDraw.Draw(icon)
    d.polygon(rotate(278, 105, JET, 0.92, 34), fill=(244, 252, 255, 255))
    d.ellipse(panel_pbox(166, 166, 15.2), outline=(110, 235, 255, 220), width=5)
    d.polygon(rotate(166, 166, SHIP, 0.72, 28), fill=(228, 251, 255, 255))
    d.polygon(rotate(166, 166, SUPER, 0.72, 28), fill=(45, 126, 150, 255))
    diamond = rotate(337, 188, [(0, -11), (11, 0), (0, 11), (-11, 0)], 1.0, 0)
    d.polygon(diamond, fill=(43, 36, 12, 255))
    d.line(diamond + [diamond[0]], fill=(255, 234, 80, 255), width=5, joint="curve")
    d.ellipse(panel_pbox(337, 188, 1.8), fill=(255, 234, 80, 255))
    hull = rotate(236, 228, ellipse_pts(13.6, 5.6), 1.0, 24)
    d.polygon(hull, fill=(8, 41, 29, 255))
    d.line(hull + [hull[0]], fill=(64, 246, 140, 255), width=5, joint="curve")
    sail = rotate(236, 228, ellipse_pts(3.9, 2.9, oy=-4.2), 1.0, 24)
    d.polygon(sail, fill=(64, 246, 140, 255))
    esm = rotate(78, 124, [(0, -10), (10, 0), (0, 10), (-10, 0)], 1.0, 0)
    d.polygon(esm, fill=(39, 20, 53, 255))
    d.line(esm + [esm[0]], fill=(224, 128, 255, 255), width=5, joint="curve")
    d.line([(74 * S, 124 * S), (82 * S, 124 * S)], fill=(231, 159, 255, 225), width=3)
    d.line([(78 * S, 120 * S), (78 * S, 128 * S)], fill=(231, 159, 255, 225), width=3)
    d.ellipse(panel_pbox(78, 124, 1.5), fill=(255, 240, 255, 255))
    panel.alpha_composite(icon)

    compass = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    cd = ImageDraw.Draw(compass)
    ccx, ccy = 393, 236
    cd.ellipse(panel_pbox(ccx, ccy, 14), outline=(94, 172, 197, 95), width=3)
    cd.polygon(
        [((ccx + x) * S, (ccy + y) * S) for x, y in [(0, -14), (3.5, 0), (0, -2), (-3.5, 0)]],
        fill=(126, 222, 247, 130),
    )
    cd.polygon(
        [((ccx + x) * S, (ccy + y) * S) for x, y in [(0, 14), (3.5, 0), (0, 2), (-3.5, 0)]],
        fill=(78, 140, 164, 85),
    )
    cd.line([((ccx - 13) * S, ccy * S), ((ccx + 13) * S, ccy * S)], fill=(86, 159, 184, 70), width=3)
    panel.alpha_composite(compass)

    ui = Image.new("RGBA", (LW, LH), (0, 0, 0, 0))
    ud = ImageDraw.Draw(ui)
    ud.rounded_rectangle([12 * S, 200 * S, 74 * S, 260 * S], radius=6 * S, fill=(4, 17, 28, 165), outline=(77, 146, 171, 95), width=3)
    ud.rounded_rectangle([358 * S, 14 * S, 436 * S, 38 * S], radius=12 * S, fill=(4, 17, 28, 175), outline=(85, 163, 190, 95), width=3)
    ud.ellipse(panel_pbox(368, 26, 2.6), fill=(64, 242, 157, 255))
    ud.rounded_rectangle([14 * S, 18 * S, 16 * S, 55 * S], radius=1 * S, fill=(51, 153, 255, 235))
    ud.rounded_rectangle([0, 0, LW - 1, LH - 1], radius=16 * S, outline=(52, 116, 140, 200), width=4)
    panel.alpha_composite(ui)

    mask = Image.new("L", (LW, LH), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, LW - 1, LH - 1], radius=16 * S, fill=255)
    panel.putalpha(ImageChops.multiply(panel.getchannel("A"), mask))
    return panel


def draw_feature_icon(canvas, idx, x, y):
    layer = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    d.rounded_rectangle([x * S, y * S, (x + 24) * S, (y + 24) * S], radius=5 * S, fill=(10, 35, 50, 228), outline=(90, 178, 208, 160), width=4)
    cx, cy = x + 12, y + 12
    main = (130, 245, 255, 246)
    soft = (176, 242, 255, 165)
    if idx == 0:
        for r, a, w in [(8.2, 235, 4), (5.2, 190, 4), (2.1, 235, 4)]:
            d.ellipse(panel_pbox(cx, cy, r), outline=rgba(main[:3], a), width=w)
        d.ellipse(panel_pbox(cx, cy, 1.2), fill=(240, 252, 255, 255))
        d.ellipse(panel_pbox(cx + 4.0, cy - 4.5, 1.3), fill=(255, 255, 255, 235))
    elif idx == 1:
        p0 = ((x + 6) * S, (y + 17) * S)
        p1 = ((x + 18) * S, (y + 7) * S)
        dashed(d, p0, p1, rgba(main[:3], 225), 4, 12, 9)
        d.ellipse(panel_pbox(x + 6, y + 17, 2.5), fill=rgba(main[:3], 245))
        d.ellipse(panel_pbox(x + 18, y + 7, 2.5), fill=(241, 251, 255, 255))
        d.ellipse(panel_pbox(x + 14, y + 16, 1.2), fill=rgba(main[:3], 150))
    elif idx == 2:
        heights = [5, 10, 15, 8, 12]
        for i, h in enumerate(heights):
            bx = x + 5.3 + i * 3.35
            by = y + 12 - h * 0.5
            col = (236, 251, 255, 245) if i == 2 else rgba(main[:3], 230 if i % 2 == 0 else 175)
            d.rounded_rectangle([bx * S, by * S, (bx + 2.1) * S, (by + h) * S], radius=1.05 * S, fill=col)
    else:
        diamond = [((cx + px) * S, (cy + py) * S) for px, py in [(0, -8.4), (8.4, 0), (0, 8.4), (-8.4, 0)]]
        d.line(diamond + [diamond[0]], fill=rgba(main[:3], 235), width=4, joint="curve")
        d.line(
            [((cx - 3.7) * S, (cy + 0.4) * S), ((cx - 0.8) * S, (cy + 3.3) * S), ((cx + 4.3) * S, (cy - 3.2) * S)],
            fill=(239, 252, 255, 250),
            width=5,
            joint="curve",
        )
    canvas.alpha_composite(layer)


def ink_tile(text, fnt, fill, tracking=0.0):
    probe_w = int(fnt.size * max(1, len(text)) * 1.5) + 80
    probe_h = int(fnt.size * 3) + 80
    probe = Image.new("RGBA", (probe_w, probe_h), (0, 0, 0, 0))
    pd = ImageDraw.Draw(probe)
    if tracking:
        cx = 40.0
        n = len(text)
        for i, ch in enumerate(text):
            pd.text((cx, 40), ch, font=fnt, fill=fill)
            if i + 1 < n:
                cx += fnt.getlength(text[:i + 1]) - fnt.getlength(text[:i]) + tracking
    else:
        pd.text((40, 40), text, font=fnt, fill=fill)
    bbox = probe.getchannel("A").getbbox()
    if bbox is None:
        return Image.new("RGBA", (1, 1), (0, 0, 0, 0))
    return probe.crop(bbox)


def put_text(canvas, text, kind, size, fill, target, report=None, tracking=0.0):
    tile = ink_tile(text, font(kind, size), fill, tracking)
    x, y = target
    canvas.alpha_composite(tile, (int(round(x)), int(round(y))))
    if report is not None:
        report.append((text, tile.size, target))
    return tile.size


def build():
    hi = make_background()
    draw_emblem(hi)

    panel = make_panel()
    shadow = Image.new("RGBA", (HW, HW), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(
        [32 * S, 144 * S + 5 * S, (32 + 448) * S, (144 + 272) * S + 5 * S],
        radius=16 * S,
        fill=(0, 0, 0, 135),
    )
    shadow = shadow.filter(ImageFilter.GaussianBlur(8 * S))
    hi.alpha_composite(shadow)
    hi.alpha_composite(panel, (32 * S, 144 * S))

    for i, x in enumerate([40, 150, 263, 378]):
        draw_feature_icon(hi, i, x, 437)

    final = hi.resize((W, W), Image.Resampling.LANCZOS).convert("RGBA")
    d = ImageDraw.Draw(final)
    d.rectangle([0, 0, W - 1, 7], fill=(51, 153, 255, 255))
    d.rectangle([32, 127, 479, 128], fill=(51, 102, 153, 255))

    rep = []
    put_text(final, "态势感知叠加", "bold", 40, (255, 255, 255, 255), (32, 40), rep)
    put_text(final, "SA Overlay", "regular", 32, (102, 204, 255, 255), (32, 88), rep)
    put_text(final, "态势信息一图叠加", "regular", 18, (247, 253, 255, 255), (56, 163), rep)
    put_text(final, "SITUATIONAL INFO IN ONE OVERLAY", "regular", 12, (102, 204, 255, 255), (56, 189), rep)

    labels = [("范围环", "RANGE RING"), ("发现连线", "SENSOR LINE"), ("噪声详情", "NOISE DETAIL"), ("阵营标注", "SIDE MARK")]
    xs = [71, 181, 294, 409]
    for (cn, en), x in zip(labels, xs):
        put_text(final, cn, "regular", 16, (247, 252, 255, 255), (x, 434), rep)
        put_text(final, en, "regular", 12, (102, 204, 255, 255), (x, 456), rep, tracking=-0.5)

    legend = [
        ("R10", (239, 248, 255)),
        ("R1000", (255, 234, 80)),
        ("SONAR", (65, 246, 141)),
        ("SAM", (255, 112, 112)),
    ]
    for i, (txt, col) in enumerate(legend):
        row_y = 208 + i * 11
        gy = 144 + row_y + 4
        d.rectangle([49, gy, 60, gy + 1], fill=rgba(col))
        put_text(final, txt, "regular", 10, rgba(col), (65, 144 + row_y + 1), rep)

    put_text(final, "实时", "regular", 12, (233, 251, 255, 255), (408, 165), rep)
    put_text(final, "LIVE", "regular", 12, (102, 204, 255, 255), (438, 166), rep)

    rgb = final.convert("RGB")
    rgb.save(OUT_JPG, "JPEG", quality=95, subsampling=0, optimize=True)
    return rgb, rep


if __name__ == "__main__":
    img, placements = build()
    print("saved", OUT_JPG)
    print("size", img.size, "bytes", os.path.getsize(OUT_JPG))
    for text, size, target in placements:
        print("text", repr(text), "ink", size, "target0", target, "target1", (target[0] + 1, target[1] + 1))
