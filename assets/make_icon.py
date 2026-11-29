"""Generates assets/kinsight.ico and assets/kinsight.png.

Fluent-style tile: a blue squircle with a white app window showing activity bars.
Small sizes (<= 24 px) use a simplified drawing so they stay crisp in the tray.

Run: python3 assets/make_icon.py
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

HERE = Path(__file__).parent
SS = 8  # supersampling factor

BLUE_TOP = (38, 140, 220)
BLUE_BOTTOM = (12, 92, 173)
WINDOW = (255, 255, 255)
TITLEBAR = (226, 233, 242)
BAR = (15, 108, 189)
BAR_HI = (247, 166, 0)


def vertical_gradient(size, top, bottom):
    img = Image.new("RGB", (1, size))
    for y in range(size):
        t = y / max(1, size - 1)
        img.putpixel((0, y), tuple(round(top[i] + (bottom[i] - top[i]) * t) for i in range(3)))
    return img.resize((size, size))


def tile(size):
    """Rounded tile with a gentle top-to-bottom gradient and a hairline highlight."""
    s = size * SS
    radius = int(s * 0.225)
    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=radius, fill=255)
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    img.paste(vertical_gradient(s, BLUE_TOP, BLUE_BOTTOM), (0, 0), mask)
    # subtle inner highlight along the top edge
    hl = Image.new("L", (s, s), 0)
    ImageDraw.Draw(hl).rounded_rectangle([0, 0, s - 1, s - 1], radius=radius, outline=60, width=max(1, s // 64))
    hl = Image.composite(hl, Image.new("L", (s, s), 0), Image.linear_gradient("L").rotate(180).resize((s, s)))
    img.paste((255, 255, 255, 255), (0, 0), hl)
    return img, s


def draw_full(size):
    img, s = tile(size)
    # soft shadow under the window
    shadow = Image.new("L", (s, s), 0)
    wx0, wy0, wx1, wy1 = s * 0.17, s * 0.22, s * 0.83, s * 0.80
    r = s * 0.075
    ImageDraw.Draw(shadow).rounded_rectangle([wx0, wy0 + s * 0.025, wx1, wy1 + s * 0.035], radius=r, fill=110)
    shadow = shadow.filter(ImageFilter.GaussianBlur(s * 0.03))
    img.paste((4, 40, 90, 255), (0, 0), shadow)

    d = ImageDraw.Draw(img)
    d.rounded_rectangle([wx0, wy0, wx1, wy1], radius=r, fill=WINDOW)
    # title bar strip
    tb = wy0 + (wy1 - wy0) * 0.19
    title = Image.new("L", (s, s), 0)
    ImageDraw.Draw(title).rounded_rectangle([wx0, wy0, wx1, wy1], radius=r, fill=255)
    strip = Image.new("L", (s, s), 0)
    ImageDraw.Draw(strip).rectangle([0, 0, s, tb], fill=255)
    title = Image.composite(title, Image.new("L", (s, s), 0), strip)
    img.paste(TITLEBAR + (255,), (0, 0), title)
    dot_r = s * 0.018
    for i in range(3):
        cx = wx0 + s * 0.06 + i * s * 0.05
        cy = (wy0 + tb) / 2
        d.ellipse([cx - dot_r, cy - dot_r, cx + dot_r, cy + dot_r], fill=(160, 175, 195))

    # activity bars
    base = wy1 - (wy1 - tb) * 0.16
    area_h = (base - tb) * 0.82
    bw = s * 0.095
    gap = s * 0.05
    total = 4 * bw + 3 * gap
    x = (s - total) / 2
    for i, h in enumerate([0.38, 0.62, 0.48, 0.92]):
        color = BAR_HI if i == 3 else BAR
        d.rounded_rectangle([x, base - area_h * h, x + bw, base], radius=bw * 0.28, fill=color)
        x += bw + gap
    return img.resize((size, size), Image.LANCZOS)


def draw_small(size):
    """Tray-size version: just the tile and three bold bars."""
    img, s = tile(size)
    d = ImageDraw.Draw(img)
    base = s * 0.76
    bw = s * 0.16
    gap = s * 0.07
    total = 3 * bw + 2 * gap
    x = (s - total) / 2
    for i, h in enumerate([0.30, 0.46, 0.56]):
        color = BAR_HI if i == 2 else (255, 255, 255)
        d.rounded_rectangle([x, base - s * h, x + bw, base], radius=bw * 0.3, fill=color)
        x += bw + gap
    return img.resize((size, size), Image.LANCZOS)


def main():
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    frames = [draw_small(n) if n <= 24 else draw_full(n) for n in sizes]
    frames[-1].save(HERE / "kinsight.ico", sizes=[(n, n) for n in sizes], append_images=frames[:-1])
    draw_full(256).save(HERE / "kinsight.png")
    draw_full(128).save(HERE.parent / "src" / "Kinsight.App" / "ui" / "icon.png")
    print("wrote", HERE / "kinsight.ico")


if __name__ == "__main__":
    main()
