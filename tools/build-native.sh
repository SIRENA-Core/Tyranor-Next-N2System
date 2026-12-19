#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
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
tar -C engine/n2system --exclude=bin --exclude=obj -cf - . | tar -C "$src/engine" -xf -
cd "$src/engine"
dotnet test src/N2System.Tests -c Release -m:2
dotnet test src/N2System.NsScript.Tests -c Release -m:2
dotnet test tests/LegacyNpsInstall -c Release -m:2
dotnet run --project runtime/tests/archives/ArchiveSmoke.csproj -c Release
rid=linux-bionic-arm64
dotnet publish runtime/N2System.Host.csproj -c Release -m:2 -r "$rid" \
    -p:NativeRid="$rid" -p:TyranorAndroidTargetTriple="$triple" -p:SysRoot="$ndk/sysroot" \
    -p:CppCompilerAndLinker=clang -o "$src/output"
cp "$src/output/n2system.so" "$out/libn2system.so"
mkdir -p "$licenses/fonts"
cp fonts/LICENSE* "$licenses/fonts/"
cp third_party/FFmpeg.AutoGen/LICENSE.txt "$licenses/FFmpeg.AutoGen.txt"
cp third_party/OpenAL-CS/LICENSE "$licenses/OpenAL-CS.txt"
cp "$root/engine/n2system/fonts/OFL.txt" "$licenses/"
cd "$root"
if [[ ${N2_REUSE_MEDIA:-0} == 1 ]]; then
    for lib in openal freetype media; do test -s "$out/libn2system_$lib.so"; done
    for license in FFmpeg-LGPL OpenAL-Soft FreeType; do test -s "$licenses/$license.txt"; done
else
    bash tools/media.sh
fi
bash tools/jni.sh "$src/engine/runtime/include"
