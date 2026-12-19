#!/usr/bin/env bash
set -euo pipefail
out=$PWD/build/jni/arm64-v8a
"$ANDROID_NDK_HOME/toolchains/llvm/prebuilt/linux-x86_64/bin/aarch64-linux-android30-clang" \
    -std=c17 -fPIC -shared -O2 -Wall -Werror -I"$1" engine/nitrosharp/host-apk/app/src/main/cpp/host.c \
    -Wl,-z,max-page-size=16384,--no-undefined -L"$out" -ln2system -landroid -llog -o "$out/libtyn_n2.so"
