"""Compare the recorder's GPU R8 readbacks with the installed mask PNGs (Pillow)."""

import argparse
import hashlib
from pathlib import Path

from PIL import Image


def verify(root, capture):
    files = {str(p.relative_to(root).with_suffix("")).replace("\\", "/"): p
             for p in root.rglob("*.png")}
    rows = capture.read_text(encoding="utf-8-sig").splitlines()
    if not rows:
        raise ValueError(f"No R8 masks recorded in {capture}")
    for row in rows:
        digest, width, height, texture = row.split(maxsplit=3)
        name = texture.removeprefix("CloakMask:")
        with Image.open(files[name]) as image:
            red = image.convert("RGB").getchannel("R").transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        if red.size != (int(width), int(height)) or hashlib.sha256(red.tobytes()).hexdigest() != digest.lower():
            raise ValueError(f"{capture}: GPU mismatch for {name}")
    print(f"{capture}: {len(rows)} loaded R8 textures match their source PNGs")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mask_root", type=Path)
    parser.add_argument("captures", nargs="+", type=Path)
    args = parser.parse_args()
    for path in args.captures:
        verify(args.mask_root, path)
