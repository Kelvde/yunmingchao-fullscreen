from PIL import Image, ImageDraw, ImageFont, ImageFilter
import os, math

SIZE = 512
img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
# Rounded square base with vertical deep-sea gradient
mask = Image.new("L", (SIZE, SIZE), 0)
md = ImageDraw.Draw(mask)
md.rounded_rectangle((16, 16, SIZE-16, SIZE-16), radius=112, fill=255)
grad = Image.new("RGBA", (SIZE, SIZE))
gp = grad.load()
for y in range(SIZE):
    t = y / (SIZE - 1)
    # deep navy -> teal blue
    r = int(8 + 8 * t)
    g = int(24 + 68 * t)
    b = int(44 + 86 * t)
    for x in range(SIZE):
        gp[x, y] = (r, g, b, 255)
img.paste(grad, (0, 0), mask)

d = ImageDraw.Draw(img)
# Soft glow behind glyph
glow = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
gd.ellipse((70, 70, SIZE-70, SIZE-70), fill=(68, 205, 255, 75))
glow = glow.filter(ImageFilter.GaussianBlur(48))
img = Image.alpha_composite(img, Image.composite(glow, Image.new("RGBA", (SIZE, SIZE), (0,0,0,0)), mask))
d = ImageDraw.Draw(img)

# Stylised wave/cloud arcs
def arc_pts(cx, cy, rx, ry, start, end, n=80):
    pts=[]
    for i in range(n+1):
        a = math.radians(start + (end-start)*i/n)
        pts.append((cx + rx*math.cos(a), cy + ry*math.sin(a)))
    return pts
# outer ring opening on the right, resembling a tuning-wave / cloud crest
d.line(arc_pts(256, 256, 188, 188, 48, 312), fill=(125, 225, 255, 235), width=18, joint="curve")
d.line(arc_pts(256, 256, 152, 152, 58, 302), fill=(255, 255, 255, 70), width=6, joint="curve")
# small golden resonance dot at the opening
d.ellipse((386, 214, 430, 258), fill=(255, 203, 96, 255))

# Main Chinese character
font_path = None
for cand in [r"C:\Windows\Fonts\msyhbd.ttc", r"C:\Windows\Fonts\msyh.ttc", r"C:\Windows\Fonts\simhei.ttf"]:
    if os.path.exists(cand):
        font_path = cand
        break
font = ImageFont.truetype(font_path, 252)
text = "鸣"
bbox = d.textbbox((0, 0), text, font=font)
tw, th = bbox[2]-bbox[0], bbox[3]-bbox[1]
tx = (SIZE - tw)//2 - bbox[0]
ty = (SIZE - th)//2 - bbox[1] - 6
# subtle shadow, then white glyph with cyan tint
shadow = Image.new("RGBA", (SIZE, SIZE), (0,0,0,0))
sd = ImageDraw.Draw(shadow)
sd.text((tx+4, ty+8), text, font=font, fill=(0, 10, 26, 190))
shadow = shadow.filter(ImageFilter.GaussianBlur(10))
img = Image.alpha_composite(img, Image.composite(shadow, Image.new("RGBA", (SIZE, SIZE), (0,0,0,0)), mask))
d = ImageDraw.Draw(img)
d.text((tx, ty), text, font=font, fill=(246, 253, 255, 255))

assets = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "assets"))
img.resize((256, 256), Image.LANCZOS).save(os.path.join(assets, "icon.png"))
img.save(os.path.join(assets, "icon.ico"), format="ICO", sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
print("icon written", os.path.join(assets, "icon.ico"))
