"""Draws the Terminus logo: an activity graph on its grid, like the Performance tab of the Windows Task Manager. Flat, blue and white.
Writes terminus.ico and terminus.png (256 px). Needs Pillow: python tools/logo/make_logo.py src/Terminus/Resources"""
import os
import sys

from PIL import Image, ImageDraw

S, K = 1024, 2              # drawing size, supersampling
N = S * K
BLUE, WHITE = (57, 95, 206, 255), (255, 255, 255, 255)
GRID, AREA = (226, 233, 252, 255), (57, 95, 206, 70)
GRAPH = [(-60, 700), (230, 700), (390, 430), (560, 600), (760, 290), (1084, 470)]


def layer(color=(0, 0, 0, 0)):
    return Image.new("RGBA", (N, N), color)


def build(small=False):
    """small: the 16 to 24 px icons, without the grid and with thicker lines."""
    stroke, border = (84, 60) if small else (58, 44)
    card = layer(WHITE)
    if not small:
        d = ImageDraw.Draw(card)
        for v in (276, 512, 748):
            d.rectangle([(v - 9) * K, 0, (v + 9) * K, N], fill=GRID)
            d.rectangle([0, (v - 9) * K, N, (v + 9) * K], fill=GRID)

    points = [(x * K, y * K) for x, y in GRAPH]
    area = layer()
    ImageDraw.Draw(area).polygon([(points[0][0], N), *points, (points[-1][0], N)], fill=AREA)
    card = Image.alpha_composite(card, area)
    d = ImageDraw.Draw(card)
    d.line(points, fill=BLUE, width=stroke * K)
    r = stroke * K / 2
    for x, y in points:
        d.ellipse([x - r, y - r, x + r, y + r], fill=BLUE)

    shape = [40 * K, 40 * K, 984 * K, 984 * K]
    mask = Image.new("L", (N, N), 0)
    ImageDraw.Draw(mask).rounded_rectangle(shape, 225 * K, fill=255)
    img = layer()
    img.paste(card, (0, 0), mask)
    ImageDraw.Draw(img).rounded_rectangle(shape, 225 * K, outline=BLUE, width=border * K)
    return img.resize((S, S), Image.LANCZOS)


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    big, tiny = build(), build(small=True)
    big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "terminus.png"))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [(tiny if s <= 24 else big).resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(os.path.join(out, "terminus.ico"), sizes=[(s, s) for s in sizes], append_images=frames[:-1])
