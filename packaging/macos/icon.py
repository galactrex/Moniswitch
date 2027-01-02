# Copyright (c) 2026 Galactrex
# SPDX-License-Identifier: GPL-3.0-only
"""Takes the pictures out of the Windows icon and names them the way iconutil wants."""
import struct
import sys
from pathlib import Path

NAMES = {
    16: ["icon_16x16"],
    32: ["icon_16x16@2x", "icon_32x32"],
    64: ["icon_32x32@2x"],
    256: ["icon_128x128@2x", "icon_256x256"],
}

source, target = Path(sys.argv[1]).read_bytes(), Path(sys.argv[2])
target.mkdir(parents=True)
(count,) = struct.unpack_from("<H", source, 4)
written = set()
for index in range(count):
    width, _, _, _, _, _, size, offset = struct.unpack_from("<BBBBHHII", source, 6 + 16 * index)
    picture = source[offset : offset + size]
    if not picture.startswith(b"\x89PNG"):
        sys.exit("The icon holds a picture that is not a PNG.")
    for name in NAMES.get(width or 256, []):
        (target / f"{name}.png").write_bytes(picture)
        written.add(width or 256)
if written != set(NAMES):
    sys.exit(f"The icon is missing a size: {sorted(set(NAMES) - written)}")
