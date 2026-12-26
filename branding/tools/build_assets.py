#!/usr/bin/env python3
"""BulkPrinter brand asset generator.
Needs: Python 3, Pillow, and rsvg-convert (librsvg). Run from the repo root:  python branding/tools/build_assets.py
Everything in branding/ and installer/ is regenerated from the SVG strings in this file."""
import os, struct, io, subprocess, sys, html
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
def P(*a):
    p = os.path.join(ROOT, *a); os.makedirs(os.path.dirname(p), exist_ok=True); return p

BLUE_TOP, BLUE_BOT, BRAND = "#2E8DF0", "#0A56B8", "#0B63CE"
SLOT = "#06326E"

def rsvg(svg_text, out_png, w, h, bg=None):
    cmd = ["rsvg-convert", "-w", str(w), "-h", str(h), "-o", out_png]
    if bg: cmd += ["-b", bg]
    subprocess.run(cmd, input=svg_text.encode(), check=True)

def svg_png_bytes(svg_text, w, h):
    return subprocess.run(["rsvg-convert", "-w", str(w), "-h", str(h)], input=svg_text.encode(), check=True, capture_output=True).stdout

# ---------------------------------------------------------------- app icon mark (1024 grid)
def glyph(variant="master", c=None):
    """pages stack coming out of a printer slot. c = colour dict for the non-tile version."""
    c = c or dict(back="#6FA9F2", mid="#A9CDF8", front="#FFFFFF", fold="#BFD9FB", line=BRAND, bar=SLOT, slot="#041E45", led="#5FD38D")
    s = []
    if variant == "tiny":
        s.append(f'<rect x="362" y="150" width="330" height="640" rx="40" fill="{c["mid"]}"/>')
        s.append(f'<path d="M 334 250 H 622 L 734 362 V 790 H 290 V 294 Q 290 250 334 250 Z" fill="{c["front"]}"/>')
        s.append(f'<path d="M 622 250 V 330 Q 622 362 654 362 H 734 Z" fill="{c["fold"]}"/>')
        s.append(f'<rect x="352" y="450" width="300" height="80" rx="40" fill="{c["line"]}"/>')
        s.append(f'<rect x="352" y="580" width="200" height="80" rx="40" fill="{c["line"]}"/>')
        s.append(f'<rect x="220" y="720" width="584" height="130" rx="58" fill="{c["bar"]}"/>')
        return "".join(s)
    s.append(f'<rect x="356" y="128" width="336" height="650" rx="38" fill="{c["back"]}"/>')
    s.append(f'<rect x="328" y="199" width="372" height="590" rx="40" fill="{c["mid"]}"/>')
    s.append(f'<path d="M 336 270 H 614 L 724 380 V 790 H 300 V 306 Q 300 270 336 270 Z" fill="{c["front"]}"/>')
    s.append(f'<path d="M 614 270 V 344 Q 614 380 650 380 H 724 Z" fill="{c["fold"]}"/>')
    if variant == "master":
        for y, w in ((450, 296), (520, 296), (590, 200)):
            s.append(f'<rect x="364" y="{y}" width="{w}" height="34" rx="17" fill="{c["line"]}"/>')
    else:  # small
        for y, w in ((450, 296), (550, 200)):
            s.append(f'<rect x="364" y="{y}" width="{w}" height="56" rx="28" fill="{c["line"]}"/>')
    s.append(f'<rect x="240" y="730" width="544" height="110" rx="52" fill="{c["bar"]}"/>')
    if variant == "master":
        s.append(f'<rect x="288" y="748" width="448" height="14" rx="7" fill="{c["slot"]}"/>')
        s.append(f'<circle cx="722" cy="800" r="15" fill="{c["led"]}"/>')
    return "".join(s)

def tile_svg(variant="master", size=1024):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="{size}" height="{size}">'
            f'<defs><linearGradient id="g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{BLUE_TOP}"/><stop offset="1" stop-color="{BLUE_BOT}"/></linearGradient>'
            f'<linearGradient id="h" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#FFFFFF" stop-opacity="0.22"/><stop offset="0.45" stop-color="#FFFFFF" stop-opacity="0"/></linearGradient></defs>'
            f'<rect x="32" y="32" width="960" height="960" rx="216" fill="url(#g)"/>'
            f'<rect x="32" y="32" width="960" height="960" rx="216" fill="url(#h)"/>'
            f'{glyph(variant)}</svg>')

def mono_svg(color):
    # single-colour silhouette: pages + slot bar, with cut lines
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024">'
            f'<g fill="{color}"><rect x="344" y="150" width="336" height="620" rx="38" opacity="0.55"/>'
            f'<rect x="322" y="198" width="380" height="580" rx="40" opacity="0.8"/>'
            f'<path d="M 336 246 H 614 L 724 356 V 790 H 300 V 282 Q 300 246 336 246 Z"/>'
            f'<rect x="220" y="740" width="584" height="120" rx="56"/></g>'
            f'<g fill="none" stroke="#000" stroke-opacity="0"/></svg>')

def variant_for(px):
    return "tiny" if px <= 20 else ("small" if px <= 40 else "master")

# ---------------------------------------------------------------- ICO writer (BMP frames <256, PNG frame 256)
def png_frame(px): return svg_png_bytes(tile_svg(variant_for(px)), px, px)
def bmp_frame(img):
    w, h = img.size; img = img.convert("RGBA")
    pix = img.load(); xor = bytearray(); 
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = pix[x, y]; xor += bytes((b, g, r, a))
    mask_row = ((w + 31) // 32) * 4
    andmask = bytes(mask_row * h)
    hdr = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(xor) + len(andmask), 0, 0, 0, 0)
    return hdr + bytes(xor) + andmask

def write_ico(path, sizes):
    frames = []
    for s in sizes:
        data = png_frame(s)
        blob = data if s >= 256 else bmp_frame(Image.open(io.BytesIO(data)))
        frames.append((s, blob))
    out = bytearray(struct.pack("<HHH", 0, 1, len(frames)))
    off = 6 + 16 * len(frames)
    for s, blob in frames:
        out += struct.pack("<BBBBHHII", 0 if s >= 256 else s, 0 if s >= 256 else s, 0, 0, 1, 32, len(blob), off); off += len(blob)
    for _, blob in frames: out += blob
    open(path, "wb").write(out)

ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

# ---------------------------------------------------------------- UI icons (24 grid, stroke style)
CIRCLE = "M 12 3 A 9 9 0 1 1 12 21 A 9 9 0 1 1 12 3 Z"
UI = {
 "Folder": "M 3 7 A 2 2 0 0 1 5 5 L 9 5 L 11 7 L 19 7 A 2 2 0 0 1 21 9 L 21 17 A 2 2 0 0 1 19 19 L 5 19 A 2 2 0 0 1 3 17 Z",
 "Files": "M 7 3 L 14 3 L 19 8 L 19 19 A 2 2 0 0 1 17 21 L 7 21 A 2 2 0 0 1 5 19 L 5 5 A 2 2 0 0 1 7 3 Z M 14 3 L 14 8 L 19 8",
 "Pdf": "M 7 3 L 14 3 L 19 8 L 19 19 A 2 2 0 0 1 17 21 L 7 21 A 2 2 0 0 1 5 19 L 5 5 A 2 2 0 0 1 7 3 Z M 14 3 L 14 8 L 19 8 M 8.5 13 L 15.5 13 M 8.5 17 L 13.5 17",
 "Printer": "M 7 9 L 7 3 L 17 3 L 17 9 M 7 17 L 5 17 A 2 2 0 0 1 3 15 L 3 11 A 2 2 0 0 1 5 9 L 19 9 A 2 2 0 0 1 21 11 L 21 15 A 2 2 0 0 1 19 17 L 17 17 M 7 14 L 17 14 L 17 21 L 7 21 Z",
 "Stop": "M 8 5 L 16 5 A 3 3 0 0 1 19 8 L 19 16 A 3 3 0 0 1 16 19 L 8 19 A 3 3 0 0 1 5 16 L 5 8 A 3 3 0 0 1 8 5 Z",
 "Pause": "M 9 5 L 9 19 M 15 5 L 15 19",
 "Check": "M 5 12.5 L 10 17.5 L 19 7",
 "Printed": CIRCLE + " M 8 12.5 L 11 15.5 L 16.5 9",
 "Waiting": CIRCLE + " M 12 7 L 12 12 L 15.5 14",
 "Sent": "M 21 3 L 10 14 M 21 3 L 14 21 L 10 14 L 3 10 Z",
 "Skipped": CIRCLE + " M 8 12 L 16 12",
 "Failed": CIRCLE + " M 9 9 L 15 15 M 15 9 L 9 15",
 "Warning": "M 10.3 4 L 2.7 17.5 A 2 2 0 0 0 4.4 20.5 L 19.6 20.5 A 2 2 0 0 0 21.3 17.5 L 13.7 4 A 2 2 0 0 0 10.3 4 Z M 12 9.5 L 12 14 M 12 17 L 12 17.01",
 "Info": CIRCLE + " M 12 11 L 12 16 M 12 8 L 12 8.01",
 "Help": CIRCLE + " M 9.5 9.5 A 2.5 2.5 0 1 1 12 12 L 12 13.5 M 12 16.5 L 12 16.51",
 "Lock": "M 6 11 L 18 11 A 1 1 0 0 1 19 12 L 19 19 A 2 2 0 0 1 17 21 L 7 21 A 2 2 0 0 1 5 19 L 5 12 A 1 1 0 0 1 6 11 Z M 8 11 L 8 7 A 4 4 0 0 1 16 7 L 16 11",
 "Settings": "M 4 8 L 20 8 M 4 16 L 20 16 M 9 4.5 L 9 11.5 M 15 12.5 L 15 19.5",
 "Sun": "M 12 8 A 4 4 0 1 1 12 16 A 4 4 0 1 1 12 8 Z M 12 2 L 12 4 M 12 20 L 12 22 M 2 12 L 4 12 M 20 12 L 22 12 M 4.9 4.9 L 6.3 6.3 M 17.7 17.7 L 19.1 19.1 M 4.9 19.1 L 6.3 17.7 M 17.7 6.3 L 19.1 4.9",
 "Moon": "M 20 14.5 A 8 8 0 1 1 9.5 4 A 8 8 0 0 0 20 14.5 Z",
 "Monitor": "M 4 5 L 20 5 A 1 1 0 0 1 21 6 L 21 15 A 1 1 0 0 1 20 16 L 4 16 A 1 1 0 0 1 3 15 L 3 6 A 1 1 0 0 1 4 5 Z M 8 20 L 16 20 M 12 16 L 12 20",
 "Refresh": "M 20 12 A 8 8 0 1 1 17.66 6.34 M 20 4 L 20 8.5 L 15.5 8.5",
 "Sort": "M 7 4 L 7 20 M 3 16 L 7 20 L 11 16 M 17 20 L 17 4 M 13 8 L 17 4 L 21 8",
 "Close": "M 6 6 L 18 18 M 18 6 L 6 18",
 "ChevronDown": "M 6 9 L 12 15 L 18 9",
 "History": "M 3 12 A 9 9 0 1 0 5.64 5.64 M 3 4 L 3 9 L 8 9 M 12 7 L 12 12 L 15.5 14",
}

def ui_svg(name, color="#222", size=96, bg=None):
    r = f'<rect width="24" height="24" fill="{bg}"/>' if bg else ""
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" width="{size}" height="{size}">{r}'
            f'<path d="{UI[name]}" fill="none" stroke="{color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>')

def xaml_icons():
    L = ['<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
         '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
         '  <!-- BulkPrinter UI icons. 24 x 24 grid, 2 px round stroke. Generated by tools/build_assets.py - do not hand-edit. -->',
         '  <!-- Usage: <ContentControl Style="{StaticResource IconHost}" Content="{StaticResource Icon.Folder}" Width="24" Height="24"',
         '                             Foreground="{DynamicResource <your text brush>}"/> -->',
         '  <Style x:Key="IconHost" TargetType="ContentControl">',
         '    <Setter Property="Focusable" Value="False"/>',
         '    <Setter Property="IsTabStop" Value="False"/>',
         '    <Setter Property="Width" Value="24"/>',
         '    <Setter Property="Height" Value="24"/>',
         '    <Setter Property="Template">',
         '      <Setter.Value>',
         '        <ControlTemplate TargetType="ContentControl">',
         '          <Viewbox Stretch="Uniform">',
         '            <Canvas Width="24" Height="24">',
         '              <Path Data="{TemplateBinding Content}" Stroke="{TemplateBinding Foreground}" StrokeThickness="2"',
         '                    StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Fill="Transparent"/>',
         '            </Canvas>',
         '          </Viewbox>',
         '        </ControlTemplate>',
         '      </Setter.Value>',
         '    </Setter>',
         '  </Style>']
    for n, d in UI.items():
        L.append(f'  <Geometry x:Key="Icon.{n}">{d}</Geometry>')
    L.append('</ResourceDictionary>')
    return "\n".join(L) + "\n"

# ---------------------------------------------------------------- installer art
def panel_svg(w, h, base_w=164):
    k = base_w; H = h * base_w / w
    wc = dict(back="#7FB6F6", mid="#B7D5F9", front="#FFFFFF", fold="#C9DFFB", line=BRAND, bar="#052B5E", slot="#031A3C", led="#5FD38D")
    gs = 0.095  # glyph scale
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {k} {H:.2f}" width="{w}" height="{h}">'
            f'<defs><linearGradient id="p" x1="0" y1="0" x2="0.35" y2="1"><stop offset="0" stop-color="{BLUE_TOP}"/><stop offset="1" stop-color="#0A4DA8"/></linearGradient></defs>'
            f'<rect width="{k}" height="{H:.2f}" fill="url(#p)"/>'
            f'<g transform="translate(14 28) scale({gs})">{glyph("master", wc)}</g>'
            f'<text x="16" y="{H-62:.1f}" font-family="Inter, Segoe UI, sans-serif" font-weight="700" font-size="21" fill="#FFFFFF">BulkPrinter</text>'
            f'<text x="16" y="{H-42:.1f}" font-family="Inter, Segoe UI, sans-serif" font-size="10.5" fill="#DCEBFD">Prints every PDF in a</text>'
            f'<text x="16" y="{H-28:.1f}" font-family="Inter, Segoe UI, sans-serif" font-size="10.5" fill="#DCEBFD">folder, one by one.</text></svg>')

def wix_dialog_svg():
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 493 312" width="493" height="312"><rect width="493" height="312" fill="#FFFFFF"/>'
            f'<svg x="0" y="0" width="164" height="312" viewBox="0 0 164 312" preserveAspectRatio="none">{panel_inner(164,312)}</svg></svg>')

def panel_inner(w, h):
    s = panel_svg(w, h)
    return s[s.index(">") + 1: s.rindex("</svg>")]

def to_bmp(png_path, bmp_path, bg="#FFFFFF"):
    im = Image.open(png_path).convert("RGBA"); base = Image.new("RGBA", im.size, bg); base.alpha_composite(im)
    base.convert("RGB").save(bmp_path, "BMP")

def banner_svg():
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 493 58" width="493" height="58"><rect width="493" height="58" fill="#FFFFFF"/>'
            f'<g transform="translate(433 7) scale(0.0430)">' + tile_inner("master") + '</g></svg>')
def tile_inner(v):
    s = tile_svg(v); return s[s.index("</defs>") + 7: s.rindex("</svg>")] if False else s[s.index(">") + 1: s.rindex("</svg>")]

# ---------------------------------------------------------------- empty-state illustration
def empty_svg(dark=False):
    line = "#B8B8B8" if dark else "#5A6B82"
    fold_back = "#2E2E2E" if dark else "#DCE8F8"
    pg = "#1A1A1A" if dark else "#FFFFFF"
    pg_edge = "#6AB0FF" if dark else BRAND
    fol = "#6AB0FF" if dark else BRAND
    fol2 = "#4A90E0" if dark else "#0A56B8"
    ink = "#6AB0FF" if dark else BRAND
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 480 320" width="480" height="320">'
      f'<ellipse cx="240" cy="286" rx="150" ry="14" fill="{"#FFFFFF" if dark else "#0B63CE"}" opacity="{0.06 if dark else 0.10}"/>'
      # pages sticking out of folder
      f'<g stroke="{pg_edge}" stroke-width="5" stroke-linejoin="round" fill="{pg}">'
      f'<rect x="150" y="62" width="120" height="156" rx="10" transform="rotate(-8 210 140)"/>'
      f'<rect x="212" y="52" width="120" height="156" rx="10" transform="rotate(7 272 130)"/>'
      f'<rect x="180" y="40" width="120" height="164" rx="10"/></g>'
      f'<g stroke="{ink}" stroke-width="6" stroke-linecap="round"><path d="M 204 78 H 276"/><path d="M 204 100 H 276"/><path d="M 204 122 H 252"/></g>'
      # folder front
      f'<path d="M 92 168 A 14 14 0 0 1 106 154 L 190 154 L 208 174 L 374 174 A 14 14 0 0 1 388 188 L 388 252 A 14 14 0 0 1 374 266 L 106 266 A 14 14 0 0 1 92 252 Z" fill="{fol}"/>'
      f'<path d="M 92 196 L 388 196 L 388 252 A 14 14 0 0 1 374 266 L 106 266 A 14 14 0 0 1 92 252 Z" fill="{fol2}"/>'
      f'</svg>')

# ---------------------------------------------------------------- build
def main():
    # sources
    for name, v in (("master", "master"), ("small", "small"), ("tiny", "tiny")):
        open(P("branding", "source", f"BulkPrinter-mark-{name}.svg"), "w").write(tile_svg(v))
    open(P("branding", "source", "BulkPrinter-mono-black.svg"), "w").write(mono_svg("#000000"))
    open(P("branding", "source", "BulkPrinter-mono-white.svg"), "w").write(mono_svg("#FFFFFF"))
    open(P("branding", "illustrations", "empty-state-light.svg"), "w").write(empty_svg(False))
    open(P("branding", "illustrations", "empty-state-dark.svg"), "w").write(empty_svg(True))
    # app icon PNGs
    for s in [16, 20, 24, 30, 32, 36, 40, 44, 48, 60, 64, 72, 80, 96, 128, 150, 192, 256, 310, 384, 512, 1024]:
        open(P("branding", "app-icon", "png", f"BulkPrinter-{s}.png"), "wb").write(png_frame(s))
    for col in ("black", "white"):
        for s in (16, 24, 32, 48, 256):
            open(P("branding", "app-icon", "mono", f"BulkPrinter-mono-{col}-{s}.png"), "wb").write(svg_png_bytes(mono_svg("#000000" if col == "black" else "#FFFFFF"), s, s))
    write_ico(P("branding", "app-icon", "BulkPrinter.ico"), ICO_SIZES)
    write_ico(P("installer", "assets", "BulkPrinter.ico"), ICO_SIZES)
    # illustrations
    for d in (False, True):
        n = "dark" if d else "light"
        rsvg(empty_svg(d), P("branding", "illustrations", f"empty-state-{n}.png"), 480, 320)
        rsvg(empty_svg(d), P("branding", "illustrations", f"empty-state-{n}@2x.png"), 960, 640)
    # UI icons
    open(P("branding", "ui-icons", "Icons.xaml"), "w").write(xaml_icons())
    for n in UI:
        open(P("branding", "ui-icons", "svg", f"{n}.svg"), "w").write(ui_svg(n, "#1A2433"))
    # installer: WiX
    rsvg(banner_svg(), P("installer", "assets", "wix", "WixUIBannerBmp.png"), 493, 58)
    rsvg(wix_dialog_svg(), P("installer", "assets", "wix", "WixUIDialogBmp.png"), 493, 312)
    to_bmp(P("installer", "assets", "wix", "WixUIBannerBmp.png"), P("installer", "assets", "wix", "WixUIBannerBmp.bmp"))
    to_bmp(P("installer", "assets", "wix", "WixUIDialogBmp.png"), P("installer", "assets", "wix", "WixUIDialogBmp.bmp"))
    for s in (64, 128):
        open(P("installer", "assets", "wix", f"bootstrapper-logo-{s}.png"), "wb").write(png_frame(s))
    # installer: EXE wizard (Inno Setup sizes; also fine for any setup tool)
    for w, h in [(164, 314), (192, 386), (246, 459), (273, 556), (328, 604), (355, 700), (410, 797)]:
        png = P("installer", "assets", "exe-setup", "png", f"wizard-{w}x{h}.png")
        rsvg(panel_svg(w, h), png, w, h)
        to_bmp(png, P("installer", "assets", "exe-setup", f"wizard-{w}x{h}.bmp"))
    for s in (58, 77, 97, 116, 124, 143, 159):
        png = P("installer", "assets", "exe-setup", "png", f"wizard-small-{s}.png")
        open(png, "wb").write(png_frame(s))
        to_bmp(png, P("installer", "assets", "exe-setup", f"wizard-small-{s}.bmp"))
    # tiles (optional, for a later MSIX/Store package)
    for s in (44, 50, 71, 150, 310):
        open(P("branding", "tiles", f"Square{s}.png"), "wb").write(png_frame(s))
    print("assets built in", ROOT)

if __name__ == "__main__":
    main()
