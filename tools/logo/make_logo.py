"""Draws the Terminus logo: an activity graph on its grid, like the Performance tab of the Windows Task Manager. Flat, blue and white.
Writes terminus.ico and terminus.png (256 px). Needs Pillow: python tools/logo/make_logo.py src/Terminus/Resources"""
import io
import os
import struct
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


def dib(img):
    """One icon image as a 32-bit bitmap: header, BGRA pixels bottom-up, then the 1-bit transparency mask."""
    w, h = img.size
    pixels = img.transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    stride = (w + 31) // 32 * 4
    mask = bytearray(stride * h)
    for i, alpha in enumerate(pixels[3::4]):
        if alpha == 0:
            mask[i // w * stride + i % w // 8] |= 0x80 >> (i % w % 8)
    return struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(pixels) + len(mask), 0, 0, 0, 0) + pixels + bytes(mask)


def png(img):
    out = io.BytesIO()
    img.save(out, "PNG")
    return out.getvalue()


def write_ico(path, frames):
    """Bitmaps up to 128 px and PNG at 256 only, as Windows recommends: some programs cannot read small PNG icons.
    Pillow's own ICO writer uses one format for every size."""
    data = [png(f) if f.width >= 256 else dib(f) for f in frames]
    offset = 6 + 16 * len(frames)
    with open(path, "wb") as ico:
        ico.write(struct.pack("<HHH", 0, 1, len(frames)))
        for f, d in zip(frames, data):
            ico.write(struct.pack("<BBBBHHII", f.width % 256, f.height % 256, 0, 0, 1, 32, len(d), offset))
            offset += len(d)
        ico.writelines(data)


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    big, tiny = build(), build(small=True)
    big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "terminus.png"))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [(tiny if s <= 24 else big).resize((s, s), Image.LANCZOS) for s in sizes]
    write_ico(os.path.join(out, "terminus.ico"), frames)
