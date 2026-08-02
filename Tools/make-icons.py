#!/usr/bin/env python3
"""Draws the game's icon at every size it ships in.

    python Tools/make-icons.py

Writes Icon.ico and Icon.bmp for both desktop platforms, Icon.icns for the macOS
bundle, and favicon.ico for the web build. Nothing is upscaled: each size is
drawn at its own detail level, because three lanes converging on a core reads at
512 and turns to mush at 16, so the small sizes drop them and keep the hex.

Needs Pillow: python -m pip install pillow
"""

import io
import math
import struct
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent

# Straight out of Game/TWColor.cs, so the icon and the game agree.
GRAY900 = (17, 24, 39, 255)
GRAY800 = (31, 41, 55, 255)
AMBER300 = (252, 211, 77, 255)
AMBER500 = (245, 158, 11, 255)
LANES = [(56, 189, 248, 255), (167, 139, 250, 255), (52, 211, 153, 255)]

# Supersample, then shrink. Pillow has no antialiased polygon fill.
SS = 8


def hexagon(cx, cy, r):
    """Pointy top, matching the board."""
    return [(cx + r * math.cos(math.radians(60 * i + 90)),
             cy - r * math.sin(math.radians(60 * i + 90))) for i in range(6)]


def draw_icon(px):
    s = px * SS
    img = Image.new("RGBA", (s, s), GRAY900)
    d = ImageDraw.Draw(img)

    c = s / 2
    core = s * 0.21

    # Below about 32 the lanes are thinner than a pixel once shrunk, so they read
    # as grey mush around the hex rather than as lanes. The hex alone is cleaner.
    if px >= 32:
        lane_w = s * 0.09
        for i, colour in enumerate(LANES):
            a = math.radians(30 + i * 120)
            # Run well past the canvas and let the rounded mask cut them, so every
            # lane meets the edge instead of stopping short of a corner.
            far = (c + s * 0.95 * math.cos(a), c - s * 0.95 * math.sin(a))
            near = (c + core * 1.16 * math.cos(a), c - core * 1.16 * math.sin(a))

            # Casing first, then the lane, the same trick the board uses so a lane
            # crossing another reads as an overpass.
            d.line([near, far], fill=GRAY800, width=int(lane_w * 1.9))
            d.line([near, far], fill=colour, width=int(lane_w))

    d.polygon(hexagon(c, c, core * 1.32), fill=GRAY900)
    d.polygon(hexagon(c, c, core * 1.16), fill=AMBER500)
    d.polygon(hexagon(c, c, core * 0.70), fill=AMBER300)

    mask = Image.new("L", (s, s), 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.22, fill=255)
    img.putalpha(mask)

    return img.resize((px, px), Image.LANCZOS)


def png_bytes(image):
    buf = io.BytesIO()
    image.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def write_icns(path, sizes):
    """Flat container: 'icns', total length, then OSType + length + PNG each."""
    types = [(b"icp4", 16), (b"icp5", 32), (b"icp6", 64), (b"ic07", 128),
             (b"ic08", 256), (b"ic09", 512), (b"ic10", 1024), (b"ic11", 32),
             (b"ic12", 64), (b"ic13", 256), (b"ic14", 512)]
    body = b""
    for ostype, px in types:
        data = png_bytes(sizes[px])
        body += ostype + struct.pack(">I", len(data) + 8) + data
    path.write_bytes(b"icns" + struct.pack(">I", len(body) + 8) + body)
    return len(body) + 8


def report(path, size):
    print(f"{path.relative_to(ROOT).as_posix():44} {size:>8} bytes")


def main():
    sizes = {px: draw_icon(px) for px in (16, 32, 48, 64, 128, 256, 512, 1024)}
    ico_sizes = [(px, px) for px in (16, 32, 48, 64, 128, 256)]

    for platform in ("DesktopGL", "WindowsDX"):
        ico = ROOT / f"Platforms/{platform}/Icon.ico"
        sizes[256].save(ico, format="ICO", sizes=ico_sizes)
        report(ico, ico.stat().st_size)

        # MonoGame wants the window icon as a bmp, and bmp has no alpha worth
        # relying on, so it gets flattened onto the background it already uses.
        bmp = ROOT / f"Platforms/{platform}/Icon.bmp"
        flat = Image.new("RGB", (64, 64), GRAY900[:3])
        flat.paste(sizes[64], (0, 0), sizes[64])
        flat.save(bmp, format="BMP")
        report(bmp, bmp.stat().st_size)

    icns = ROOT / "Platforms/DesktopGL/Icon.icns"
    report(icns, write_icns(icns, sizes))

    favicon = ROOT / "Platforms/BlazorGL.KNI/wwwroot/favicon.ico"
    sizes[256].save(favicon, format="ICO", sizes=[(16, 16), (32, 32), (48, 48)])
    report(favicon, favicon.stat().st_size)

    preview = ROOT / "Images/icon.png"
    preview.parent.mkdir(exist_ok=True)
    sizes[512].save(preview)
    report(preview, preview.stat().st_size)


if __name__ == "__main__":
    main()
