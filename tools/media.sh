#!/usr/bin/env bash
# Run from build-native.sh after selecting one Android ABI.
set -euo pipefail
cd "$N2_BUILD"
fetch() {
    local file=gh$1.tgz
    if [[ ! -s $file ]]; then
        curl -fsSL --retry 3 "https://codeload.github.com/$2/tar.gz/refs/tags/$3" -o "$file.part"
        mv "$file.part" "$file"
    fi
    echo "$4  $file" | sha256sum -c -
    mkdir -p "$abi/$1"
    tar xf "$file" --strip-components=1 -C "$abi/$1"
}
fetch ff FFmpeg/FFmpeg n8.0.1 679aa13a19415d5ddab91e580084e3ab20c963c8240001e5cbb955a97bdd81b1
fetch ft freetype/freetype VER-2-13-3 bc5c898e4756d373e0d991bab053036c5eb2aa7c0d5c67e8662ddc6da40c4103
fetch al kcat/openal-soft 1.24.3 7e1fecdeb45e7f78722b776c5cf30bd33934b961d7fd2a11e0494e064cc631ce
cd "$abi"
cc=$triple-clang
(
    cd ff
    ./configure --target-os=android --arch="$arch" --enable-cross-compile --cc="$cc" \
      --ar=llvm-ar --strip=llvm-strip --ranlib=llvm-ranlib --nm=llvm-nm --enable-pic \
      --disable-autodetect --disable-doc --disable-programs --disable-debug --disable-network \
      --disable-avdevice --disable-avfilter --disable-everything --enable-protocol=file \
      --enable-demuxer=ogg,wav,mp3,asf,avi,mov,mpegps,mpegts,matroska,flac,aac \
      --enable-parser=aac,ac3,h264,mpegaudio,mpegvideo,mpeg4video,vorbis,flac,vc1 \
      --enable-decoder=vorbis,opus,flac,aac,mp3,mp3float,pcm_s16le,pcm_u8,adpcm_ms,adpcm_ima_wav,wmav1,wmav2,wmapro,wmv1,wmv2,wmv3,vc1,h264,mpeg1video,mpeg2video,mpeg4,msmpeg4v3,mjpeg,vp8,vp9,theora
    make -j3
    "$cc" -shared -Wl,-z,max-page-size=16384 -Wl,-Bsymbolic,--no-undefined -o "$out/libaether_n2system_media.so" \
      -Wl,--whole-archive lib{avformat,avcodec,swresample,swscale,avutil}/*.a -Wl,--no-whole-archive -lm -lz -ldl -llog
)
common=(-G Ninja -DCMAKE_TOOLCHAIN_FILE="$ANDROID_NDK_HOME/build/cmake/android.toolchain.cmake"
  -DANDROID_ABI="$abi" -DANDROID_PLATFORM=android-30 -DCMAKE_BUILD_TYPE=Release
  -DANDROID_STL=c++_static -DBUILD_SHARED_LIBS=ON)
cmake -S ft -B ft-out "${common[@]}" -DFT_DISABLE_HARFBUZZ=ON -DFT_DISABLE_PNG=ON \
  -DFT_DISABLE_BZIP2=ON -DFT_DISABLE_BROTLI=ON
cmake --build ft-out -j3
cp -L ft-out/libfreetype.so "$out/libaether_n2system_freetype.so"
cmake -S al -B al-out "${common[@]}" -DALSOFT_UTILS=OFF -DALSOFT_EXAMPLES=OFF \
  -DALSOFT_TESTS=OFF -DALSOFT_REQUIRE_OBOE=OFF -DALSOFT_BACKEND_OBOE=OFF
cmake --build al-out -j3
cp -L al-out/libopenal.so "$out/libaether_n2system_openal.so"
llvm-strip --strip-unneeded "$out"/libaether_n2system_*.so
mkdir -p "$licenses"
cp ff/COPYING.LGPLv2.1 "$licenses/FFmpeg-LGPL.txt"
cp al/COPYING "$licenses/OpenAL-Soft.txt"
cp ft/docs/FTL.TXT "$licenses/FreeType.txt"
