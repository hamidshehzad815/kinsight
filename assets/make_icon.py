"""Generates assets/kinsight.ico (the app / tray / installer icon). Run: python3 assets/make_icon.py"""
from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).with_name("kinsight.ico")
S = 1024  # draw large, then downscale for smooth edges


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def make():
    top, bottom = (139, 124, 255), (63, 198, 255)
    grad = Image.new("RGB", (S, S))
    px = grad.load()
    for y in range(S):
        for x in range(S):
            px[x, y] = lerp(top, bottom, (x + y) / (2 * S))

    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, S - 1, S - 1], radius=int(S * 0.28), fill=255)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    img.paste(grad, (0, 0), mask)

    d = ImageDraw.Draw(img)
    # Eye outline: one closed lens-shaped curve.
    import math

    def lens(left, right, h, n=240):
        cy = S * 0.5
        upper = [(left + (right - left) * i / n, cy - h * math.sin(math.pi * i / n)) for i in range(n + 1)]
        lower = [(left + (right - left) * i / n, cy + h * math.sin(math.pi * i / n)) for i in range(n, -1, -1)]
        return upper + lower

    ring = Image.new("L", (S, S), 0)
    rd = ImageDraw.Draw(ring)
    rd.polygon(lens(S * 0.12, S * 0.88, S * 0.27), fill=255)
    rd.polygon(lens(S * 0.22, S * 0.78, S * 0.185), fill=0)
    img.paste((255, 255, 255, 255), (0, 0), ring)
    r = int(S * 0.12)
    c = S // 2
    d.ellipse([c - r, c - r, c + r, c + r], fill="white")

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    img.save(OUT, sizes=[(s, s) for s in sizes])
    img.resize((256, 256), Image.LANCZOS).save(OUT.with_suffix(".png"))
    print("wrote", OUT)


if __name__ == "__main__":
    make()
