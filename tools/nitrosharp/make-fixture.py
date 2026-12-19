"""Generate original, non-game data for the host's archive/VM/render smoke test."""
from pathlib import Path
import struct
import zlib

root = Path(__file__).resolve().parents[2] / "build" / "nitro-smoke"
for folder in ("nss", "system", "cg"):
    (root / folder).mkdir(parents=True, exist_ok=True)

for name in ("system", "cg"):
    (root / (name + ".npa")).write_bytes(b"NPA\x01" + bytes(37))
for name in ("voice", "bgm"):
    (root / (name + ".afs")).write_bytes(b"AFS" + bytes(9))
    (root / "system" / (name + ".ini")).write_bytes(b"0\n")


def chunk(kind, data):
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


# Asymmetric RGB bars with a white stripe at the top to check orientation.
header = struct.pack(">IIBBBBB", 480, 240, 8, 2, 0, 0, 0)
row = b"".join(bytes(rgb) * 160 for rgb in ((255, 0, 0), (0, 255, 0), (0, 0, 255)))
pixels = (b"\0" + b"\xff" * 1440) * 24 + (b"\0" + row) * 216
(root / "cg" / "bars.png").write_bytes(
    b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) +
    chunk(b"IDAT", zlib.compress(pixels)) + chunk(b"IEND", b""))

(root / "nss" / "boot.nss").write_text("""
chapter main
{
    CreateColor("sky", 500, center, middle, 1280, 720, "BLUE");
    CreateTexture("chart", 1000, center, middle, "cg/bars.png");
    WaitKey();
    CreateColor("next", 1500, center, middle, 1280, 720, "RED");
    CreateTexture("chart2", 2000, center, middle, "cg/bars.png");
    WaitKey();
    CreateColor("end", 2500, center, middle, 1280, 720, "WHITE");
    WaitKey();
}
""", encoding="ascii")
print(root)
