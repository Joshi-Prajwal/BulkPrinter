import os, io, struct, subprocess
from PIL import Image, ImageDraw, ImageFont
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
def ico_frames(path):
    d = open(path, "rb").read(); n = struct.unpack_from("<H", d, 4)[0]; out = []
    for i in range(n):
        w, h, _, _, _, bpp, size, off = struct.unpack_from("<BBBBHHII", d, 6 + 16 * i)
        blob = d[off:off + size]; w = w or 256
        if blob[:4] == b"\x89PNG": im = Image.open(io.BytesIO(blob)).convert("RGBA")
        else:
            hs, bw, bh = struct.unpack_from("<Iii", blob, 0); bh //= 2
            px = blob[hs:hs + bw * bh * 4]; im = Image.new("RGBA", (bw, bh))
            for y in range(bh):
                row = px[(bh - 1 - y) * bw * 4:(bh - y) * bw * 4]
                for x in range(bw):
                    b, g, r, a = row[x * 4:x * 4 + 4]; im.putpixel((x, y), (r, g, b, a))
        out.append((w, im))
    return out
f = ImageFont.truetype("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", 13)
W, H = 1400, 1180
sheet = Image.new("RGB", (W, H), "#FFFFFF"); d = ImageDraw.Draw(sheet)
fr = ico_frames(os.path.join(ROOT, "branding/app-icon/BulkPrinter.ico"))
# icon sizes on 3 backgrounds
for row, (bg, fg) in enumerate((("#F4F8FE", "#222"), ("#202020", "#EEE"), ("#000000", "#EEE"))):
    d.rectangle([0, row * 150, W, row * 150 + 150], fill=bg); x = 20
    for s, im in fr[:-1]:
        sheet.paste(im, (x, row * 150 + 14), im); d.text((x, row * 150 + 14 + max(s, 20) + 6), f"{s}", fill=fg, font=f); x += s + 28
    # 'taskbar' 16/24/32 upscaled 4x nearest to inspect pixels
x = 800
for s, im in fr[:4]:
    big = im.resize((s * 4, s * 4), Image.NEAREST); sheet.paste(big, (x, 20), big); x += s * 4 + 12
big=fr[-1][1].resize((120,120), Image.LANCZOS); sheet.paste(big,(1240,20),big)
# UI icons
import re
names = re.findall(r'x:Key="Icon\.(\w+)"', open(os.path.join(ROOT, "branding/ui-icons/Icons.xaml")).read())
for i, n in enumerate(names):
    png = subprocess.run(["rsvg-convert", "-w", "56", "-h", "56", "-b", "#FFFFFF", os.path.join(ROOT, f"branding/ui-icons/svg/{n}.svg")], capture_output=True).stdout
    im = Image.open(io.BytesIO(png)); cx = 20 + (i % 14) * 98; cy = 470 + (i // 14) * 90
    sheet.paste(im, (cx + 10, cy)); d.text((cx, cy + 60), n, fill="#333", font=f)
# installer art
y = 660
a = Image.open(os.path.join(ROOT, "installer/assets/wix/WixUIDialogBmp.bmp")); sheet.paste(a, (20, y))
b = Image.open(os.path.join(ROOT, "installer/assets/wix/WixUIBannerBmp.bmp")); sheet.paste(b, (20, y + 330))
c = Image.open(os.path.join(ROOT, "installer/assets/exe-setup/wizard-164x314.bmp")); sheet.paste(c, (540, y))
for i, s in enumerate((58, 97, 159)):
    im = Image.open(os.path.join(ROOT, f"installer/assets/exe-setup/wizard-small-{s}.bmp")); sheet.paste(im, (740 + i * 175, y))
e1 = Image.open(os.path.join(ROOT, "branding/illustrations/empty-state-light.png")).convert("RGBA").resize((300, 200))
bg1 = Image.new("RGBA", (300, 200), "#F4F8FE"); bg1.alpha_composite(e1); sheet.paste(bg1.convert("RGB"), (740, y + 175))
e2 = Image.open(os.path.join(ROOT, "branding/illustrations/empty-state-dark.png")).convert("RGBA").resize((300, 200))
bg2 = Image.new("RGBA", (300, 200), "#000000"); bg2.alpha_composite(e2); sheet.paste(bg2.convert("RGB"), (1060, y + 175))
os.makedirs(os.path.join(ROOT, "branding", "preview"), exist_ok=True)
sheet.save(os.path.join(ROOT, "branding/preview/contact-sheet.png"))
print("ok", [s for s, _ in fr])
