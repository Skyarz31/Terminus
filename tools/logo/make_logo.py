"""Draws the Terminus logo: a white program window with its activity line and a close button, on a blue-to-pink tile.
Writes terminus.ico and terminus.png (256 px). Needs Pillow: python tools/logo/make_logo.py src/Terminus/Resources"""
import os
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

S, SS = 1024, 2             # drawing size, supersampling
W = S * SS
BLUE, INK = (57, 95, 206, 255), (16, 27, 69, 255)
TILE = (66, 104, 232, 255), (255, 122, 146, 255)     # blue to pink, the two colours of Vice City


def box(*v):
    return [x * SS for x in v]


def gradient(c0, c1, diagonal=True):
    g = Image.new("RGBA", (256, 256))
    px = g.load()
    for y in range(256):
        for x in range(256):
            t = (x + y) / 510 if diagonal else y / 255
            px[x, y] = tuple(int(a + (b - a) * t) for a, b in zip(c0, c1))
    return g.resize((W, W), Image.BILINEAR)


def line(d, points, width, fill):
    pts = [(x * SS, y * SS) for x, y in points]
    d.line(pts, fill=fill, width=width * SS, joint="curve")
    r = width * SS / 2
    for x, y in pts:
        d.ellipse([x - r, y - r, x + r, y + r], fill=fill)


def mask_of(draw):
    m = Image.new("L", (W, W), 0)
    draw(ImageDraw.Draw(m))
    return m


def build(small=False):
    """small: the 16 to 24 px icons, with fewer and thicker shapes."""
    img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    tile = mask_of(lambda d: d.rounded_rectangle(box(40, 40, 984, 984), 232 * SS, fill=255))
    img.paste(gradient(*TILE), (0, 0), tile)
    # soft light from the top, without a visible edge
    ramp = Image.new("L", (1, 256))
    for y in range(256):
        ramp.putpixel((0, y), int(52 * max(0.0, 1 - y / 150)))
    light = Image.new("RGBA", (W, W), (255, 255, 255, 0))
    light.putalpha(ImageChops.multiply(ramp.resize((W, W), Image.BILINEAR), tile))
    img = Image.alpha_composite(img, light)

    left, top, right, bottom, radius = (150, 200, 874, 824, 100) if small else (206, 252, 818, 756, 84)
    shadow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle(box(left + 8, top + 50, right - 8, bottom + 44), radius * SS, fill=(24, 20, 80, 105))
    img = Image.alpha_composite(img, shadow.filter(ImageFilter.GaussianBlur(28 * SS)))

    # the window: a translucent title bar, then a white page
    window = mask_of(lambda d: d.rounded_rectangle(box(left, top, right, bottom), radius * SS, fill=255))
    img.paste(Image.alpha_composite(img, Image.new("RGBA", (W, W), (255, 255, 255, 205))), (0, 0), window)
    page = mask_of(lambda d: d.rectangle(box(left, top + 132, right, bottom), fill=255))
    img.paste(gradient((255, 255, 255, 255), (240, 243, 255, 255), diagonal=False), (0, 0), ImageChops.multiply(window, page))

    d = ImageDraw.Draw(img)
    if not small:
        for i in range(2):
            x = left + 74 + i * 66
            d.ellipse(box(x - 20, top + 46, x + 20, top + 86), fill=(140, 162, 226, 255))
    # activity of the program
    mid = (top + 132 + bottom) / 2
    if small:
        line(d, [(236, mid), (366, mid), (454, mid - 118), (560, mid + 118), (636, mid)], 74, BLUE)
    else:
        line(d, [(282, mid), (384, mid), (446, mid - 108), (532, mid + 108), (592, mid), (640, mid)], 46, BLUE)

    # the close button, over the corner, with a ring cut into the window
    cx, cy, r = (806, 262, 176) if small else (790, 280, 132)
    ring = r + (34 if small else 26)
    img.paste(gradient(*TILE), (0, 0),
              ImageChops.multiply(tile, mask_of(lambda m: m.ellipse(box(cx - ring, cy - ring, cx + ring, cy + ring), fill=255))))
    d = ImageDraw.Draw(img)
    d.ellipse(box(cx - r, cy - r, cx + r, cy + r), fill=INK)
    k, w = (66, 52) if small else (48, 34)
    line(d, [(cx - k, cy - k), (cx + k, cy + k)], w, (255, 255, 255, 255))
    line(d, [(cx + k, cy - k), (cx - k, cy + k)], w, (255, 255, 255, 255))
    return img.resize((S, S), Image.LANCZOS)


if __name__ == "__main__":
    out = sys.argv[1] if len(sys.argv) > 1 else "."
    os.makedirs(out, exist_ok=True)
    big, tiny = build(), build(small=True)
    big.resize((256, 256), Image.LANCZOS).save(os.path.join(out, "terminus.png"))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [(tiny if s <= 24 else big).resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(os.path.join(out, "terminus.ico"), sizes=[(s, s) for s in sizes], append_images=frames[:-1])
