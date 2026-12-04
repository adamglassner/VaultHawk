"""Generates the VaultHawk icon: src/VaultHawk.Desktop/Assets/vaulthawk.ico + .png and assets/vaulthawk-256.png.
Run: python tools/make_icon.py   (needs Pillow)

A teal tile holding a white shield. On the shield sits a gold vault dial with tick marks around its rim and a
keyhole cut through the middle.
"""
from PIL import Image, ImageDraw, ImageFilter
import math
import os

S = 1024
BIG = 4
here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(here)


def lerp(a, b, t):
    t = max(0.0, min(1.0, t))
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def grad(box, c0, c1, vertical=0.65):
    x0, y0, x1, y1 = box
    g = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    px = g.load()
    for y in range(max(0, int(y0)), min(S, int(y1))):
        for x in range(max(0, int(x0)), min(S, int(x1))):
            t = (x - x0) / (x1 - x0) * (1 - vertical) + (y - y0) / (y1 - y0) * vertical
            px[x, y] = lerp(c0, c1, t)
    return g


def mask_of(draw_fn, scale=1):
    m = Image.new("L", (S * scale, S * scale), 0)
    draw_fn(ImageDraw.Draw(m))
    return m.resize((S, S), Image.LANCZOS) if scale > 1 else m


def shadow(m, color, blur, offset):
    sh = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sh.paste(color, (0, 0), m)
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(blur)), offset)


img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Tile
tile = [96, 96, 928, 928]
tile_mask = mask_of(lambda d: d.rounded_rectangle([v * BIG for v in tile], radius=196 * BIG, fill=255), BIG)
shadow(mask_of(lambda d: d.rounded_rectangle([110, 130, 914, 934], radius=190, fill=255)), (4, 40, 50, 130), 34, (0, 0))
img.paste(grad(tile, (34, 190, 190, 255), (8, 70, 92, 255)), (0, 0), tile_mask)
hl = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(hl).ellipse([60, -260, 964, 360], fill=(255, 255, 255, 46))
hl = hl.filter(ImageFilter.GaussianBlur(40))
img.paste(hl, (0, 0), Image.composite(hl.split()[3], Image.new("L", (S, S), 0), tile_mask))


# Shield: flat top with rounded corners, sides curving in to a point at the bottom
def shield_points(cx, top, w, h, steps=80):
    pts = []
    half = w / 2
    r = 70
    # top edge with rounded corners
    pts += [(cx - half + r * (1 - math.cos(a)), top + r * (1 - math.sin(a))) for a in [i / 10 * math.pi / 2 for i in range(11)]]
    pts += [(cx + half - r * (1 - math.sin(a)), top + r * (1 - math.cos(a))) for a in [i / 10 * math.pi / 2 for i in range(11)]]
    # right side down to the point
    for i in range(steps + 1):
        t = i / steps
        y = top + r + (h - r) * t
        x = cx + half * (1 - t ** 2.2) ** 0.85 if t < 1 else cx
        pts.append((x, y))
    for i in range(steps, -1, -1):
        t = i / steps
        y = top + r + (h - r) * t
        x = cx - half * (1 - t ** 2.2) ** 0.85 if t < 1 else cx
        pts.append((x, y))
    return pts


cx = 512
sh_pts = shield_points(cx, 210, 560, 620)
shield = mask_of(lambda d: d.polygon([(x * BIG, y * BIG) for x, y in sh_pts], fill=255), BIG)
shadow(shield, (2, 30, 40, 150), 26, (0, 18))
img.paste(grad([232, 210, 792, 830], (255, 255, 255, 255), (214, 236, 238, 255), vertical=1.0), (0, 0), shield)
# a faint inner rim
inner = shield_points(cx, 244, 492, 548)
rim = mask_of(lambda d: d.line([(x * BIG, y * BIG) for x, y in inner] + [(inner[0][0] * BIG, inner[0][1] * BIG)],
                               fill=255, width=10 * BIG), BIG)
img.paste((170, 214, 218, 255), (0, 0), rim)

# Gold vault dial
dcx, dcy, R = 512, 470, 168
dial = mask_of(lambda d: d.ellipse([(dcx - R) * BIG, (dcy - R) * BIG, (dcx + R) * BIG, (dcy + R) * BIG], fill=255), BIG)
shadow(dial, (90, 60, 0, 120), 12, (0, 8))
img.paste(grad([dcx - R, dcy - R, dcx + R, dcy + R], (255, 214, 102, 255), (222, 146, 24, 255), vertical=0.8), (0, 0), dial)
# inner face
r2 = 124
face = mask_of(lambda d: d.ellipse([(dcx - r2) * BIG, (dcy - r2) * BIG, (dcx + r2) * BIG, (dcy + r2) * BIG], fill=255), BIG)
img.paste(grad([dcx - r2, dcy - r2, dcx + r2, dcy + r2], (255, 232, 160, 255), (240, 176, 52, 255), vertical=1.0), (0, 0), face)


# tick marks around the rim
def ticks(d):
    for i in range(24):
        a = i / 24 * 2 * math.pi
        long = i % 6 == 0
        r_in = R - (34 if long else 24)
        r_out = R - 10
        d.line([((dcx + r_in * math.cos(a)) * BIG, (dcy + r_in * math.sin(a)) * BIG),
                ((dcx + r_out * math.cos(a)) * BIG, (dcy + r_out * math.sin(a)) * BIG)],
               fill=255, width=(9 if long else 6) * BIG)


img.paste((150, 90, 10, 255), (0, 0), mask_of(ticks, BIG))


# keyhole: a circle over a tapered slot, cut in deep teal
def keyhole(d):
    kr = 38
    d.ellipse([(dcx - kr) * BIG, (dcy - 40 - kr) * BIG, (dcx + kr) * BIG, (dcy - 40 + kr) * BIG], fill=255)
    d.polygon([((dcx - 20) * BIG, (dcy - 40) * BIG), ((dcx + 20) * BIG, (dcy - 40) * BIG),
               ((dcx + 32) * BIG, (dcy + 70) * BIG), ((dcx - 32) * BIG, (dcy + 70) * BIG)], fill=255)


kh = mask_of(keyhole, BIG)
img.paste((10, 64, 78, 255), (0, 0), kh)

# three small "bolts" under the dial, like a vault door's locking bars
bolts = mask_of(lambda d: [d.rounded_rectangle([(bx - 34) * BIG, 690 * BIG, (bx + 34) * BIG, 718 * BIG], radius=14 * BIG, fill=255)
                           for bx in (432, 512, 592)], BIG)
img.paste((20, 120, 130, 255), (0, 0), bolts)

out_dir = os.path.join(root, "src", "VaultHawk.Desktop", "Assets")
os.makedirs(out_dir, exist_ok=True)
os.makedirs(os.path.join(root, "assets"), exist_ok=True)
small = img.resize((256, 256), Image.LANCZOS)
small.save(os.path.join(out_dir, "vaulthawk.png"))
small.save(os.path.join(root, "assets", "vaulthawk-256.png"))
img.save(os.path.join(out_dir, "vaulthawk.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("icon written")
