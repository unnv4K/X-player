from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter
import math

root = Path(__file__).parent
N = 512

def gradient(size, top, bottom, horizontal=False):
    w, h = size
    im = Image.new("RGBA", size)
    p = im.load()
    span = max(1, w - 1 if horizontal else h - 1)
    for y in range(h):
        for x in range(w):
            t = (x if horizontal else y) / span
            p[x, y] = tuple(round(top[i] * (1-t) + bottom[i] * t) for i in range(3)) + (255,)
    return im

# Deep graphite tile with a restrained brushed-metal rim.
im = Image.new("RGBA", (N, N), (0, 0, 0, 0))
shadow = Image.new("RGBA", (N, N), (0, 0, 0, 0))
ImageDraw.Draw(shadow).rounded_rectangle((25, 30, 487, 492), radius=112, fill=(0, 0, 0, 210))
im.alpha_composite(shadow.filter(ImageFilter.GaussianBlur(16)))

tile = gradient((464, 464), (31, 34, 40), (5, 7, 11))
mask = Image.new("L", (N, N), 0)
ImageDraw.Draw(mask).rounded_rectangle((24, 24, 488, 488), radius=108, fill=255)
im.alpha_composite(Image.composite(tile, Image.new("RGBA", (N, N)), mask))

# Subtle inner sheen and metallic outer frame.
shine = Image.new("RGBA", (N, N), (0, 0, 0, 0))
sd = ImageDraw.Draw(shine)
sd.rounded_rectangle((31, 31, 481, 481), radius=100, outline=(255, 255, 255, 28), width=3)
sd.arc((48, 42, 464, 458), 198, 342, fill=(210, 220, 232, 38), width=3)
im.alpha_composite(shine.filter(ImageFilter.GaussianBlur(1)))
d = ImageDraw.Draw(im)
d.rounded_rectangle((24, 24, 488, 488), radius=108, outline=(155, 166, 181, 235), width=5)
d.rounded_rectangle((32, 32, 480, 480), radius=100, outline=(255, 255, 255, 38), width=2)

# Low-contrast equalizer bars in the background.
for i, height in enumerate([86, 128, 104, 70, 116, 145, 98, 76]):
    x = 94 + i * 42
    y = 292 - height // 2
    d.rounded_rectangle((x, y, x + 17, y + height), radius=8, fill=(150, 164, 181, 32))

# Metallic orbital ring behind the mark.
ring = Image.new("RGBA", (N, N), (0, 0, 0, 0))
rd = ImageDraw.Draw(ring)
rd.ellipse((91, 91, 421, 421), outline=(0, 0, 0, 190), width=22)
rd.ellipse((91, 91, 421, 421), outline=(119, 133, 151, 175), width=10)
rd.arc((91, 91, 421, 421), 205, 325, fill=(245, 249, 255, 220), width=5)
rd.arc((91, 91, 421, 421), 25, 145, fill=(74, 86, 103, 210), width=5)
im.alpha_composite(ring.filter(ImageFilter.GaussianBlur(1)))

# Bold chrome X, with a dark extrusion and a bright bevel.
points = [(139, 137), (208, 137), (256, 202), (304, 137), (373, 137),
          (291, 256), (373, 375), (304, 375), (256, 310), (208, 375),
          (139, 375), (221, 256)]
xmask = Image.new("L", (N, N), 0)
ImageDraw.Draw(xmask).polygon(points, fill=255)
extrude = Image.new("RGBA", (N, N), (0, 0, 0, 0))
ImageDraw.Draw(extrude).polygon([(x+7, y+10) for x, y in points], fill=(0, 0, 0, 220))
im.alpha_composite(extrude.filter(ImageFilter.GaussianBlur(7)))
metal = gradient((N, N), (244, 248, 255), (76, 89, 107))
metal.putalpha(xmask)
im.alpha_composite(metal)
d = ImageDraw.Draw(im)
d.line(points + [points[0]], fill=(250, 252, 255, 230), width=4, joint="curve")
d.line([(145, 144), (205, 144), (255, 210)], fill=(255, 255, 255, 135), width=3)

# Center play glyph, a small dark glass inset with a silver edge.
play = [(231, 211), (231, 301), (309, 256)]
pd = ImageDraw.Draw(im)
pd.polygon([(x+5, y+7) for x, y in play], fill=(0, 0, 0, 190))
pd.polygon(play, fill=(22, 27, 35, 255), outline=(238, 243, 250, 255))
pd.line([(239, 220), (239, 291)], fill=(135, 149, 166, 190), width=2)

# Tiny restrained highlights, not decorative clutter.
for cx, cy in [(111, 112), (397, 395)]:
    d.line((cx-9, cy, cx+9, cy), fill=(240, 245, 252, 190), width=2)
    d.line((cx, cy-9, cx, cy+9), fill=(240, 245, 252, 190), width=2)
    d.ellipse((cx-2, cy-2, cx+2, cy+2), fill=(255, 255, 255, 255))

im.save(root / "app.ico", format="ICO", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
im.resize((512, 512), Image.Resampling.LANCZOS).save(root / "icon-preview.png", optimize=True)
