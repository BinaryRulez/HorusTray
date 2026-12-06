"""
Draws the Eye of Horus and writes src/HorusTray/Resources/HorusTray.ico (16 to 256 px).

    python tools/make-icon.py

Needs Pillow (pip install pillow). The .ico is committed, so this only has to run
again when the drawing changes. Same design as the original script: gold strokes
with a lapis-blue outline so the icon stays readable on light and dark taskbars.
"""
import math
import os

from PIL import Image, ImageDraw

LAPIS = (18, 38, 92, 255)
GOLD = (238, 186, 48, 255)
SCALE = 16  # draw on a 32-unit grid, supersampled


def bezier(p0, p1, p2, p3, steps=48):
    pts = []
    for i in range(steps + 1):
        t = i / steps
        u = 1 - t
        x = u**3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t**3 * p3[0]
        y = u**3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t**3 * p3[1]
        pts.append((x, y))
    return pts


def strokes():
    """Polylines of the drawing, in 32-unit coordinates."""
    eye = bezier((5, 15), (10, 9), (21, 9), (27, 14)) + bezier((27, 14), (21, 19), (11, 19.5), (5, 15))[1:]
    return [
        bezier((4, 8.5), (11, 3.5), (21, 3.5), (29, 6.5)),             # brow
        eye,                                                           # upper and lower lid
        [(27, 14), (30, 14)],                                          # kohl line
        [(12, 19), (11, 28)],                                          # teardrop
        bezier((18, 19), (20, 24), (22, 28), (26, 27))
        + bezier((26, 27), (29, 26), (28.5, 22), (25, 23))[1:],       # spiral
    ]


def polyline(draw, pts, width, color):
    s = [(x * SCALE, y * SCALE) for x, y in pts]
    w = int(round(width * SCALE))
    r = w / 2
    # Segment by segment with a round cap at every vertex: no gaps on tight curves.
    for a, b in zip(s, s[1:]):
        draw.line([a, b], fill=color, width=w)
    for x, y in s:
        draw.ellipse((x - r, y - r, x + r, y + r), fill=color)


def disc(draw, cx, cy, r, color):
    draw.ellipse(((cx - r) * SCALE, (cy - r) * SCALE, (cx + r) * SCALE, (cy + r) * SCALE), fill=color)


def render():
    size = 32 * SCALE
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    for pts in strokes():
        polyline(d, pts, 4.4, LAPIS)
    for pts in strokes():
        polyline(d, pts, 2.4, GOLD)
    disc(d, 16, 14, 4.4, LAPIS)   # pupil outline
    disc(d, 16, 14, 3.2, GOLD)    # pupil
    return img


def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = os.path.join(root, "src", "HorusTray", "Resources", "HorusTray.ico")
    big = render()
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [big.resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(out, format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    frames[-1].save(os.path.join(root, "docs", "icon.png"))
    print("wrote", out)


if __name__ == "__main__":
    main()
