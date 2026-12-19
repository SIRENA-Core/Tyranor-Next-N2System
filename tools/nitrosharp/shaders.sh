#!/usr/bin/env bash
set -euo pipefail
out=bin/obj/NitroSharp.Rebuild/Shaders.Generated
mkdir -p "$out"
for shader in src/NitroSharp.Rebuild/Graphics/Shaders/*.{vert,frag}; do
    stem=$(basename "${shader%.*}")
    stage=vertex
    if [[ $shader == *.frag ]]; then stage=fragment; fi
    file=$out/$stem-$stage
    "$ANDROID_NDK_HOME/shader-tools/linux-x86_64/glslc" "$shader" -o "$file.450.glsl.spv"
    # Veldrid looks up texture units by resource name, not SPIRV-Cross combined names.
    spirv-cross "$file.450.glsl.spv" --es --version 300 --output "$file.300.glsles"
    sed -i -E 's/SPIRV_Cross_Combined([A-Za-z0-9_]+)(SPIRV_Cross_DummySampler|Sampler)/\1/g' "$file.300.glsles"
done
