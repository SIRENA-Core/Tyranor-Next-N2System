"""Validate both packaging variants without requiring a device or Android SDK."""
from pathlib import Path
import struct
from zipfile import ZipFile

root = Path(__file__).resolve().parents[2]
base = root / "engine/nitrosharp/host-apk/app/build/outputs/apk"
libraries = {"libtyn_n2.so"} | {
    f"libn2system{suffix}.so" for suffix in ("", "_media", "_openal", "_freetype")
}
# The release APK is named after whether a signing configuration was supplied.
release = "release/app-release.apk"
if not (base / release).is_file():
    release = "release/app-release-unsigned.apk"
for name in ("debug/app-debug.apk", release):
    with ZipFile(base / name) as apk:
        profiles = apk.read("assets/tyn/profiles.json")
        if profiles != (root / "engine/nitrosharp/profiles.json").read_bytes():
            raise SystemExit("Profile manifest mismatch")
        files = {f for f in apk.namelist() if f.startswith("lib/") and f.endswith(".so")}
        if files != {"lib/arm64-v8a/" + lib for lib in libraries}:
            raise SystemExit(f"{name}: unexpected native payload: {files}")
        for entry in files:
            elf = apk.read(entry)
            # NativeAOT embeds this resource verbatim. An APK-only repack with
            # stale native libraries would scan a game but fail to launch it.
            if entry.endswith("/libn2system.so") and profiles not in elf:
                raise SystemExit(f"{name}: rebuild NativeAOT with the same profile manifest")
            if entry.endswith(("/libn2system.so", "/libtyn_n2.so")) and b"n2system_create_with_renderer\0" not in elf:
                raise SystemExit(f"{name}: stale renderer bridge in {entry}")
            if elf[:6] != b"\x7fELF\x02\x01" or struct.unpack_from("<HH", elf, 16) != (3, 183):
                raise SystemExit(f"Not AArch64 ELF64 shared object: {entry}")
            offset = struct.unpack_from("<Q", elf, 32)[0]
            size, count = struct.unpack_from("<HH", elf, 54)
            for i in range(count):
                header = struct.unpack_from("<IIQQQQQQ", elf, offset + i * size)
                if header[0] == 1 and header[-1] < 16384:
                    raise SystemExit(f"LOAD alignment below 16 KiB: {entry}")
        for notice in ("LICENSE", "NOTICE.md"):
            if apk.read("assets/licenses/" + notice) != (root / notice).read_bytes():
                raise SystemExit("License mismatch: " + notice)
        for license_file in ("Apache-2.0.txt", "FFmpeg-LGPL.txt", "OpenAL-Soft.txt", "FreeType.txt", "LICENSE.TXT", "THIRDPARTY.md", "Veldrid.txt", "fonts/LICENSE"):
            if not apk.read("assets/licenses/" + license_file):
                raise SystemExit("Missing license: " + license_file)
        print(name, "OK: five arm64-v8a libraries, 16 KiB LOAD alignment, notices")
