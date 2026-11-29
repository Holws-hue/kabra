"""Resize the oversized Windows HUD texture in the Android staging directory."""
import gzip
from io import BytesIO
import json
from pathlib import Path
import re
import sys

from cryptography.hazmat.primitives import padding
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
from PIL import Image


def unpack(path, cipher):
    decryptor = cipher.decryptor()
    unpadder = padding.PKCS7(128).unpadder()
    data = decryptor.update(gzip.decompress(path.read_bytes())) + decryptor.finalize()
    return unpadder.update(data) + unpadder.finalize()


def pack(path, cipher, data):
    padder = padding.PKCS7(128).padder()
    encryptor = cipher.encryptor()
    data = padder.update(data) + padder.finalize()
    path.write_bytes(gzip.compress(encryptor.update(data) + encryptor.finalize(), mtime=0))


def main(resources, engine):
    loose = next((path for path in (resources / "gui").glob("*")
                  if path.name.lower() == "entitybox2.png"), None)
    if loose is not None:
        with Image.open(loose) as image:
            original_size = image.size
            if max(original_size) > 4096:
                image.thumbnail((4096, 4096), Image.Resampling.LANCZOS)
                resized = image.copy()
            else:
                resized = None
        if resized is not None:
            resized.save(loose, format="PNG")
            print(f"Android HUD {loose.name}: {original_size} -> {resized.size}")
        return

    codec = engine / "Intersect (Core)/Compression/GzipCompression.cs"
    key = re.search(r'cryptoKey = "([^"]+)"', codec.read_text(encoding="utf-8-sig"))[1].encode("ascii")
    cipher = Cipher(algorithms.AES(key[:16]), modes.CBC(key[::-1][:16]))
    packs = resources / "packs"
    for metadata_path in sorted(packs.glob("graphics*.meta")):
        metadata = json.loads(unpack(metadata_path, cipher))
        frames = metadata["frames"]
        if len(frames) != 1 or frames[0]["filename"].replace("\\", "/").lower() != "resources/gui/entitybox2.png":
            continue
        frame = frames[0]
        asset = packs / metadata["meta"]["image"]
        with Image.open(BytesIO(unpack(asset, cipher))) as image:
            original_size = image.size
            if max(original_size) <= 4096:
                return
            rect = frame["frame"]
            if frame["rotated"] or (rect["x"], rect["y"], rect["w"], rect["h"]) != (0, 0, *original_size):
                raise ValueError("Unexpected entitybox2 frame geometry")
            image.thumbnail((4096, 4096), Image.Resampling.LANCZOS)
            width, height = image.size
            output = BytesIO()
            image.save(output, format="PNG")
        pack(asset, cipher, output.getvalue())
        frame["frame"].update(w=width, h=height)
        frame["spriteSourceSize"].update(x=0, y=0, w=width, h=height)
        frame["sourceSize"].update(w=width, h=height)
        metadata["meta"]["size"].update(w=width, h=height)
        pack(metadata_path, cipher, json.dumps(metadata, ensure_ascii=False).encode())
        print(f"Android HUD entitybox2: {original_size[0]}x{original_size[1]} -> {width}x{height}")
        return
    raise ValueError("The Windows entitybox2 texture was not found in the staged graphics packs")


if __name__ == "__main__":
    main(Path(sys.argv[1]), Path(sys.argv[2]))
