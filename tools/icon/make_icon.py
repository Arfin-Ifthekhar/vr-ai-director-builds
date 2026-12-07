"""Draws the VR AI Director app icon: a VR headset visor whose lens is a camera aperture,
with a red on-air dot. Writes app.ico (16-256 px) and app-icon.png (256 px)."""
import math, sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

S = 1024
out = Path(sys.argv[1])

def lerp(a, b, t): return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))
def gradient():
    stops = [((0x89, 0xC5, 0xFF), 0.0), ((0x42, 0x6C, 0xE9), 0.6), ((0x7A, 0x5C, 0xE6), 1.0)]
    g = Image.new("RGB", (S, S))
    px = g.load()
    for y in range(S):
        for x in range(S):
            t = (x + y) / (2 * (S - 1))
            for (c0, t0), (c1, t1) in zip(stops, stops[1:]):
                if t <= t1:
                    px[x, y] = lerp(c0, c1, (t - t0) / (t1 - t0)); break
    return g

icon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle((40, 40, S - 40, S - 40), radius=230, fill=255)
icon.paste(gradient(), (0, 0), mask)

# soft top highlight for the glass look
hl = Image.new("L", (S, S), 0)
ImageDraw.Draw(hl).ellipse((-200, -620, S + 200, 430), fill=60)
hl = Image.composite(hl, Image.new("L", (S, S), 0), mask).filter(ImageFilter.GaussianBlur(40))
icon = Image.alpha_composite(icon, Image.merge("RGBA", (Image.new("L", (S, S), 255),) * 3 + (hl,)))

d = ImageDraw.Draw(icon)
white = (255, 255, 255, 255)
# headset visor with a nose notch
visor = Image.new("L", (S, S), 0)
vd = ImageDraw.Draw(visor)
vd.rounded_rectangle((150, 310, S - 150, 720), radius=160, fill=255)
vd.pieslice((447, 655, 577, 785), 180, 360, fill=0)
vd.rectangle((447, 719, 577, 760), fill=0)
icon.paste(Image.new("RGBA", (S, S), white), (0, 0), visor)
# strap stubs
d.rounded_rectangle((90, 450, 170, 600), radius=36, fill=(255, 255, 255, 220))
d.rounded_rectangle((S - 170, 450, S - 90, 600), radius=36, fill=(255, 255, 255, 220))

# camera aperture lens in the visor
cx, cy, r = S // 2, 490, 132
d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=(0x2F, 0x4F, 0xC9, 255))
blade = (0xA9, 0xC4, 0xFF, 255)
ri = 52
for k in range(6):
    a0 = math.radians(k * 60)
    a1 = math.radians(k * 60 + 60)
    p = [(cx + ri * math.cos(a0), cy + ri * math.sin(a0)),
         (cx + (r - 14) * math.cos(a0 + 0.35), cy + (r - 14) * math.sin(a0 + 0.35)),
         (cx + (r - 14) * math.cos(a1 + 0.05), cy + (r - 14) * math.sin(a1 + 0.05)),
         (cx + ri * math.cos(a1), cy + ri * math.sin(a1))]
    d.line(p[:2], fill=blade, width=18)
d.ellipse((cx - ri, cy - ri, cx + ri, cy + ri), fill=(0x1B, 0x2A, 0x6B, 255))
# on-air dot
d.ellipse((S - 296, 372, S - 220, 448), fill=(0xE0, 0x2D, 0x4F, 255))

out.mkdir(parents=True, exist_ok=True)
sizes = [16, 24, 32, 48, 64, 128, 256]
icon.resize((256, 256), Image.LANCZOS).save(out / "app-icon.png")
icon.save(out / "app.ico", sizes=[(s, s) for s in sizes])
# NSIS cannot read PNG-compressed ICO frames; the installer gets an uncompressed bitmap icon.
icon.save(out / "installer.ico", sizes=[(s, s) for s in (16, 24, 32, 48, 64)], bitmap_format="bmp")
icon.resize((512, 512), Image.LANCZOS).save(out / "app-icon-512.png")
print("wrote", out)
