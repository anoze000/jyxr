"""Draw the title-river example's original moon gate (GPLv3). Requires Pillow."""

import argparse
from math import cos, sin
from pathlib import Path

from PIL import Image, ImageDraw


def draw():
    image = Image.new("RGBA", (1800, 1600), "#203543")
    d = ImageDraw.Draw(image)
    for y in range(1600):
        d.line((0, y, 1800, y), fill=(21 + int(190*y/1600), 53 + int(118*y/1600), 64 + int(64*y/1600)))
    d.ellipse((755, 229, 1135, 609), fill="#ffe9b0")
    for i, color in enumerate(("#638080", "#486566", "#29484d", "#112f3b")):
        ridge = [(x, 800 + i*120 - (abs(x-900)/740)*380 + sin(x/129+i*2)*115
                  + sin(x/55+i)*34 + cos(x/12)*5) for x in range(1800)]
        d.polygon([(0, 1600)] + ridge + [(1800, 1600)], fill=color)
    d.rectangle((0, 1135, 1800, 1600), fill="#56797b")
    for i in range(112):
        x = 920 + int(125*cos(i*7)*sin(i))
        d.line((x-i, 1140+3*i, x+i, 1140+3*i), fill="#efd79d", width=2)
    for x, y in ((538, 431), (604, 385), (1230, 525), (1315, 490), (680, 414)):
        d.polygon([(x-31, y-12), (x-18, y-11), (x, y), (x+30, y-15), (x, y+8)], fill="#132837")
    d.polygon([(580, 1237), (795, 1237), (769, 1258), (620, 1258)], fill="#102530")
    d.polygon([(692, 1084), (688, 1231), (595, 1224)], fill="#f8e2ab")
    d.line((697, 1071, 697, 1242), fill="#182c2f", width=6)
    mask = Image.new("L", image.size)
    m = ImageDraw.Draw(mask)
    for r in (735, 761, 776):
        rect = (900-r, 800-r, 900+r, 800+r)
        m.ellipse(rect, 255 if r == 735 else None, 255, 6)
        d.ellipse(rect, None, "#ebcd8e", 6)
    image.putalpha(mask)
    return image.resize((900, 800), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="directory for moon.png")
    target = parser.parse_args().output
    target.mkdir(exist_ok=True, parents=True)
    with (target / "moon.png").open("xb") as output:
        draw().save(output, format="PNG")
