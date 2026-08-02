#!/usr/bin/env python3
"""Builds Platforms/DesktopGL/Icon.icns out of the icon that's already there.

    python Tools/make-icns.py

The macOS bundle needs an .icns and nothing else in the repo produces one. This
reads Icon.ico, which tops out at 256, and upscales for the two Retina sizes
above it. That's fine for flat art and it would not be fine for anything else,
so when the real icon lands this file gets replaced by a generator that draws
every size at its own detail level.

Needs Pillow: python -m pip install pillow
"""

import io
import struct
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "Platforms/DesktopGL/Icon.ico"
TARGET = ROOT / "Platforms/DesktopGL/Icon.icns"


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


def main():
    master = Image.open(SOURCE)
    # Pillow hands back the smallest frame by default, so ask for the biggest.
    master.size = max(master.ico.sizes())
    master = master.convert("RGBA")

    sizes = {px: master.resize((px, px), Image.LANCZOS)
             for px in (16, 32, 64, 128, 256, 512, 1024)}

    written = write_icns(TARGET, sizes)
    print(f"{TARGET.relative_to(ROOT).as_posix():40} {written:>8} bytes "
          f"(from {master.size[0]}px)")


if __name__ == "__main__":
    main()
