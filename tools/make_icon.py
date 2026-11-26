"""Generates the DataHawk icon: src/DataHawk.Desktop/Assets/datahawk.ico + .png and assets/datahawk-256.png.
Run: python tools/make_icon.py   (needs Pillow)

A teal tile holding a white three-tier database cylinder, with a small datasheet card (amber header row and grid
lines) tucked in front of its lower right side.
"""
from PIL import Image, ImageDraw, ImageFilter
import os

S = 1024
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


def mask_of(draw_fn):
    m = Image.new("L", (S, S), 0)
    draw_fn(ImageDraw.Draw(m))
    return m


def shadow(m, color, blur, offset):
    sh = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sh.paste(color, (0, 0), m)
    img.alpha_composite(sh.filter(ImageFilter.GaussianBlur(blur)), offset)


img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# Tile
tile = [96, 96, 928, 928]
tile_mask = mask_of(lambda d: d.rounded_rectangle(tile, radius=196, fill=255))
shadow(mask_of(lambda d: d.rounded_rectangle([110, 130, 914, 934], radius=190, fill=255)), (0, 40, 44, 130), 34, (0, 0))
img.paste(grad(tile, (38, 196, 190, 255), (8, 86, 96, 255)), (0, 0), tile_mask)

hl = Image.new("RGBA", (S, S), (0, 0, 0, 0))
ImageDraw.Draw(hl).ellipse([60, -260, 964, 360], fill=(255, 255, 255, 40))
hl = hl.filter(ImageFilter.GaussianBlur(40))
img.paste(hl, (0, 0), Image.composite(hl.split()[3], Image.new("L", (S, S), 0), tile_mask))

# Database cylinder: three stacked tiers
cx, w, rh = 430, 470, 74          # centre x, width, ellipse half-height
x0, x1 = cx - w // 2, cx + w // 2
top, tier = 230, 168
bottom = top + tier * 3


def cylinder(d):
    d.rectangle([x0, top, x1, bottom], fill=255)
    d.ellipse([x0, bottom - rh, x1, bottom + rh], fill=255)
    d.ellipse([x0, top - rh, x1, top + rh], fill=255)


cyl = mask_of(cylinder)
shadow(cyl, (0, 40, 46, 150), 24, (0, 18))
img.paste(grad([x0, top - rh, x1, bottom + rh], (255, 255, 255, 255), (214, 240, 240, 255), vertical=0.2), (0, 0), cyl)

d = ImageDraw.Draw(img)
# Top face
d.ellipse([x0, top - rh, x1, top + rh], fill=(236, 250, 249, 255))
d.ellipse([x0 + 36, top - rh + 20, x1 - 36, top + rh - 20], fill=(198, 236, 234, 255))
# Tier seams (lower half of an ellipse)
for i in (1, 2):
    y = top + tier * i
    d.arc([x0, y - rh, x1, y + rh], 0, 180, fill=(10, 110, 118, 255), width=18)
# Little status lights on each tier
for i in range(3):
    y = top + tier * i + tier // 2 + 34
    d.ellipse([x1 - 98, y - 15, x1 - 68, y + 15], fill=(255, 196, 70, 255))

# Datasheet card in front, lower right
gx0, gy0, gx1, gy1 = 520, 520, 860, 800
card = mask_of(lambda m: m.rounded_rectangle([gx0, gy0, gx1, gy1], radius=34, fill=255))
shadow(card, (0, 36, 40, 160), 20, (0, 14))
img.paste(grad([gx0, gy0, gx1, gy1], (255, 255, 255, 255), (238, 246, 246, 255)), (0, 0), card)
d = ImageDraw.Draw(img)
head = mask_of(lambda m: m.rounded_rectangle([gx0, gy0, gx1, gy0 + 74], radius=34, fill=255))
head_rect = mask_of(lambda m: m.rectangle([gx0, gy0 + 36, gx1, gy0 + 74], fill=255))
head = Image.composite(Image.new("L", (S, S), 255), head, head_rect)
head = Image.composite(head, Image.new("L", (S, S), 0), card)
img.paste(grad([gx0, gy0, gx1, gy0 + 74], (255, 200, 84, 255), (244, 150, 44, 255)), (0, 0), head)
d = ImageDraw.Draw(img)
line = (176, 214, 214, 255)
for y in (gy0 + 74 + 68, gy0 + 74 + 136):
    d.line([(gx0 + 6, y), (gx1 - 6, y)], fill=line, width=8)
for x in (gx0 + 112, gx0 + 226):
    d.line([(x, gy0 + 74), (x, gy1 - 8)], fill=line, width=8)
# A key cell highlighted
d.rounded_rectangle([gx0 + 22, gy0 + 96, gx0 + 92, gy0 + 120], radius=12, fill=(14, 124, 134, 255))
for x, y, ww in [(gx0 + 134, gy0 + 96, 72), (gx0 + 248, gy0 + 96, 70), (gx0 + 22, gy0 + 164, 64), (gx0 + 134, gy0 + 164, 80), (gx0 + 248, gy0 + 164, 56)]:
    d.rounded_rectangle([x, y, x + ww, y + 24], radius=12, fill=(150, 186, 188, 255))

out_dir = os.path.join(root, "src", "DataHawk.Desktop", "Assets")
os.makedirs(out_dir, exist_ok=True)
os.makedirs(os.path.join(root, "assets"), exist_ok=True)
small = img.resize((256, 256), Image.LANCZOS)
small.save(os.path.join(out_dir, "datahawk.png"))
small.save(os.path.join(root, "assets", "datahawk-256.png"))
img.save(os.path.join(out_dir, "datahawk.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("icon written")
