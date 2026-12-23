#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
root=$PWD
export N2_BUILD=${N2_BUILD:-$root/build/native}
export abi=arm64-v8a arch=aarch64 triple=aarch64-linux-android30
export out=$root/build/jni/$abi licenses=$root/build/licenses
ndk=${ANDROID_NDK_HOME:?Set ANDROID_NDK_HOME}/toolchains/llvm/prebuilt/linux-x86_64
export PATH="$ndk/bin:$PATH"
mkdir -p "$N2_BUILD" "$out" "$licenses"
src=$(mktemp -d "$N2_BUILD/source.XXXXXXXX")
trap 'rm -rf -- "$src"' EXIT
mkdir "$src/engine"
tar -C engine/nitrosharp --exclude=host-apk --exclude=bin --exclude=obj -cf - . | tar -C "$src/engine" -xf -
cd "$src/engine"
export PATH="$HOME/n2/spv/usr/bin:$PATH"
bash "$root/tools/nitrosharp/shaders.sh"
rid=linux-bionic-arm64
aarch64-linux-android30-clang -std=c17 -fPIC -O2 -Wall -Werror -c host-build/suspend.c -o "$src/suspend.o"
dotnet publish host-build/Host.csproj -c Release -m:2 -r "$rid" \
    -p:NativeRid="$rid" -p:NuGetAudit=false -p:SysRoot="$ndk/sysroot" \
    -p:CppCompilerAndLinker=clang -p:SuspendObject="$src/suspend.o" -o "$src/output"
cp "$src/output/n2system.so" "$out/libn2system.so"
mkdir -p "$licenses/fonts"
cp fonts/LICENSE* "$licenses/fonts/"
cp third_party/FFmpeg.AutoGen/LICENSE.txt "$licenses/FFmpeg.AutoGen.txt"
cp third_party/OpenAL-CS/LICENSE "$licenses/OpenAL-CS.txt"
cp LICENSE.TXT THIRDPARTY.md "$licenses/"
cp third_party/veldrid/LICENSE "$licenses/Veldrid.txt"
cd "$root"
if [[ ${N2_REUSE_MEDIA:-0} == 1 ]]; then
    for lib in openal freetype media; do test -s "$out/libn2system_$lib.so"; done
    for license in FFmpeg-LGPL OpenAL-Soft FreeType; do test -s "$licenses/$license.txt"; done
else
    bash tools/nitrosharp/media.sh
fi
bash tools/nitrosharp/jni.sh "$src/engine/host-build"
