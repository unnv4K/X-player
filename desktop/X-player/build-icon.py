from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

root = Path(__file__).parent
n = 512
im = Image.new("RGBA", (n, n), (0, 0, 0, 0))
draw = ImageDraw.Draw(im)

# Soft shadow and dark rounded glass tile.
shadow = Image.new("RGBA", im.size, (0, 0, 0, 0))
sd = ImageDraw.Draw(shadow)
sd.rounded_rectangle((24, 30, 488, 494), radius=112, fill=(0, 0, 0, 170))
shadow = shadow.filter(ImageFilter.GaussianBlur(12))
im.alpha_composite(shadow)
draw = ImageDraw.Draw(im)
for y in range(24, 489):
    t = (y - 24) / 465
    c = tuple(round(a + (b-a)*t) for a,b in zip((39,53,72),(7,12,20))) + (255,)
    draw.line((24, y, 488, y), fill=c)
draw.rounded_rectangle((24,24,488,488), radius=108, outline=(113,130,151,255), width=8)

# Vinyl grooves.
draw.ellipse((76,76,436,436), fill=(17,26,39,255), outline=(105,122,144,255), width=7)
draw.ellipse((105,105,407,407), outline=(54,70,91,255), width=4)
draw.ellipse((134,134,378,378), outline=(40,56,77,255), width=3)

# Metallic X with a vertical silver gradient.
mask = Image.new("L", (n,n), 0)
md = ImageDraw.Draw(mask)
points = [(168,151),(225,151),(282,221),(339,151),(396,151),(311,256),
          (396,361),(339,361),(282,291),(225,361),(168,361),(253,256)]
md.polygon(points, fill=255)
metal = Image.new("RGBA", (n,n), (0,0,0,0))
pix = metal.load()
stops = [(0,(248,251,255)),(.35,(139,154,173)),(.62,(229,236,245)),(1,(82,99,120))]
for y in range(n):
    t=y/(n-1)
    for x in range(n):
        for k in range(len(stops)-1):
            if stops[k][0] <= t <= stops[k+1][0]:
                a,ca=stops[k]; b,cb=stops[k+1]
                q=(t-a)/(b-a)
                col=tuple(round(ca[j]+(cb[j]-ca[j])*q) for j in range(3))+(255,)
                pix[x,y]=col
                break
metal.putalpha(mask)
im.alpha_composite(metal)
draw = ImageDraw.Draw(im)
draw.ellipse((234,234,278,278), fill=(215,224,235,255), outline=(245,248,252,255), width=2)
draw.ellipse((248,248,264,264), fill=(23,34,49,255))
im.save(root / "app.ico", format="ICO", sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
