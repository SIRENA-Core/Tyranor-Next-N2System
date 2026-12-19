#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
root=$PWD
export N2_BUILD=${N2_BUILD:-$root/build/native}
export abi=arm64-v8a arch=aarch64 triple=aarch64-linux-android30
export out=$root/build/libs/$abi licenses=$root/build/licenses
ndk=${ANDROID_NDK_HOME:?Set ANDROID_NDK_HOME}/toolchains/llvm/prebuilt/linux-x86_64
export PATH="$ndk/bin:$PATH"
mkdir -p "$N2_BUILD" "$out" "$licenses"
src=$(mktemp -d "$N2_BUILD/source.XXXXXXXX")
trap 'rm -rf -- "$src"' EXIT
python3 tools/prepare.py "$src/runtime"
cd "$src/runtime"
dotnet test src/NitroSharp.Tests -c Release -m:2
dotnet test src/NitroSharp.NsScript.Tests -c Release -m:2
rid=linux-bionic-arm64
dotnet publish aether_runtime/AetherN2System.Host.csproj -c Release -m:2 -r "$rid" \
    -p:NativeRid="$rid" -p:AetherAndroidTargetTriple="$triple" -p:SysRoot="$ndk/sysroot" \
    -p:AetherRuntimeCjkFontPath="$root/engine/n2system/fonts/NotoSansSC-Regular.ttf" \
    -p:CppCompilerAndLinker=clang -o "$src/output"
cp "$src/output/aether_n2system.so" "$out/libaether_n2system.so"
mkdir -p "$licenses/fonts"
cp fonts/LICENSE* "$licenses/fonts/"
cp third_party/FFmpeg.AutoGen/LICENSE.txt "$licenses/FFmpeg.AutoGen.txt"
cp third_party/OpenAL-CS/LICENSE "$licenses/OpenAL-CS.txt"
cp "$root/engine/n2system/fonts/OFL.txt" "$licenses/"
cd "$root"
if [[ ${N2_REUSE_MEDIA:-0} == 1 ]]; then
    for lib in openal freetype media; do test -s "$out/libaether_n2system_$lib.so"; done
    for license in FFmpeg-LGPL OpenAL-Soft FreeType; do test -s "$licenses/$license.txt"; done
else
    bash tools/media.sh
fi
bash tools/jni.sh "$src/runtime/aether_runtime/include"
