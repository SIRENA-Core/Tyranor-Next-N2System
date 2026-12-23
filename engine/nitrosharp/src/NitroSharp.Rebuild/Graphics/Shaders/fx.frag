#version 450

#extension GL_EXT_samplerless_texture_functions : enable

// Everything the fixed blend state cannot do: tone, blur, rule-image transitions,
// alpha masks, overlay blending and effects over the frame drawn so far.

layout(set = 1, binding = 0) uniform texture2D Texture;
layout(set = 1, binding = 1) uniform texture2D Backdrop;
layout(set = 1, binding = 2) uniform texture2D Rule;
layout(set = 1, binding = 3) uniform sampler Sampler;

layout(set = 2, binding = 0) uniform texture2D AlphaMask;
layout(set = 2, binding = 1) uniform sampler MaskSampler;
layout(set = 2, binding = 2) uniform Params
{
    // x: tone (1 mono, 2 sepia, 3 negative, 4 blue), y: blur radius, z: overlay, w: opaque source
    vec4 _Mode;
    // x: amount, y: feather, z: 0 off, 1 rule image, 2 plain fade, w: source is the backdrop
    vec4 _Transition;
    // xyz: screen position (x, y, 1) to mask image coordinate, one row each;
    // _MaskU.w: on, _MaskV.w: alpha threshold of a stencil, 0 for a red channel mask
    vec4 _MaskU;
    vec4 _MaskV;
    // x: the render target is stored bottom-up, y: its height
    vec4 _Frame;
    // x: kind (see DistortionKind), y: amplitude, z: seconds, w: lens radius on screen
    vec4 _Distortion;
    // offset and size of this quad within the rule image
    vec4 _RuleArea;
};

layout(location = 0) in vec4 fs_Color;
layout(location = 1) in vec2 fs_TexCoord;

layout(location = 0) out vec4 OutColor;

const float TAU = 6.2831853;

// How many waves fit into the picture, how many pass per second.
vec2 waves(int kind)
{
    if (kind == 1) { return vec2(2.0, 0.5); }
    if (kind == 2) { return vec2(5.0, 1.0); }
    if (kind == 3) { return vec2(12.0, 2.0); }
    return vec2(30.0, 4.0);
}

vec2 scatter(vec2 cell)
{
    float a = fract(sin(dot(cell, vec2(127.1, 311.7))) * 43758.5453);
    float b = fract(sin(dot(cell, vec2(269.5, 183.3))) * 43758.5453);
    return vec2(a, b) * 2.0 - 1.0;
}

vec4 backdrop(vec2 uv, int kind)
{
    vec2 offset = vec2(0.0);
    if (kind == 9) {
        // A lens draws the frame below it towards its middle.
        vec2 p = uv * 2.0 - 1.0;
        float r2 = dot(p, p);
        if (r2 >= 1.0) { return vec4(0.0); }
        offset = -p * (1.0 - r2) * _Distortion.y * _Distortion.w;
        if (_Frame.x > 0.5) { offset.y = -offset.y; }
    }
    vec2 screen = (gl_FragCoord.xy + offset) / vec2(textureSize(Backdrop, 0));
    return texture(sampler2D(Backdrop, Sampler), screen);
}

vec2 distort(vec2 uv, int kind)
{
    float amount = _Distortion.y * 0.1;
    if (kind >= 1 && kind <= 4) {
        vec2 wave = waves(kind);
        float time = _Distortion.z * wave.y;
        uv += amount * vec2(sin(TAU * (uv.y * wave.x + time)), 0.5 * cos(TAU * (uv.x * wave.x - time)));
    } else if (kind == 5) {
        vec2 p = uv - 0.5;
        float r = length(p);
        uv += p / max(r, 0.0001) * sin(TAU * (r * 6.0 - _Distortion.z)) * amount * 0.5;
    } else if (kind >= 6 && kind <= 8) {
        float cells = kind == 6 ? 6.0 : (kind == 7 ? 12.0 : 32.0);
        uv += scatter(floor(uv * cells)) * amount * 2.0;
    }
    return uv;
}

void main()
{
    int kind = int(_Distortion.x + 0.5);
    vec4 texel;
    if (_Transition.w > 0.5) {
        texel = backdrop(fs_TexCoord, kind);
    } else {
        vec2 uv = kind == 0 ? fs_TexCoord : distort(fs_TexCoord, kind);
        if (_Mode.y > 0.0) {
            vec2 step = vec2(_Mode.y / 3.0) / vec2(textureSize(Texture, 0));
            vec4 sum = vec4(0.0);
            for (int y = -3; y <= 3; y++) {
                for (int x = -3; x <= 3; x++) {
                    sum += texture(sampler2D(Texture, Sampler), uv + vec2(float(x), float(y)) * step);
                }
            }
            texel = sum / 49.0;
        } else {
            texel = texture(sampler2D(Texture, Sampler), uv);
        }
        // Fragments of a split picture that come from outside it are gaps.
        if (kind >= 6 && kind <= 8
            && (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))))) { texel = vec4(0.0); }
    }
    bool lens = kind == 9;
    if (_Mode.w > 0.5 && !(lens && distance(fs_TexCoord, vec2(0.5)) >= 0.5)) { texel.a = 1.0; }

    vec3 rgb = texel.rgb * fs_Color.rgb;
    float alpha = texel.a * fs_Color.a;

    int tone = int(_Mode.x + 0.5);
    if (tone == 1) {
        rgb = vec3(dot(rgb, vec3(0.299, 0.587, 0.114)));
    } else if (tone == 2) {
        float luma = dot(rgb, vec3(0.299, 0.587, 0.114));
        rgb = clamp(vec3(luma) * vec3(1.07, 0.87, 0.67), 0.0, 1.0);
    } else if (tone == 3) {
        rgb = vec3(1.0) - rgb;
    } else if (tone == 4) {
        // "Kitano blue": drained colour with a cold cast. The exact curve of the original is unknown.
        float luma = dot(rgb, vec3(0.299, 0.587, 0.114));
        rgb = clamp(mix(vec3(luma), rgb, 0.3) * vec3(0.78, 0.93, 1.16), 0.0, 1.0);
    }

    if (_Transition.z > 1.5) {
        alpha *= _Transition.x;
    } else if (_Transition.z > 0.5) {
        float feather = _Transition.y;
        float rule = texture(sampler2D(Rule, Sampler), _RuleArea.xy + fs_TexCoord * _RuleArea.zw).r * (1.0 - feather) + feather * 0.5;
        alpha *= clamp((_Transition.x - rule) / feather + 0.5, 0.0, 1.0);
    }

    if (_MaskU.w > 0.5) {
        float y = _Frame.x > 0.5 ? _Frame.y - gl_FragCoord.y : gl_FragCoord.y;
        vec3 position = vec3(gl_FragCoord.x, y, 1.0);
        vec2 maskUV = vec2(dot(position, _MaskU.xyz), dot(position, _MaskV.xyz));
        vec4 mask = texture(sampler2D(AlphaMask, MaskSampler), maskUV);
        if (_MaskV.w > 0.0) {
            bool inside = all(greaterThanEqual(maskUV, vec2(0.0))) && all(lessThanEqual(maskUV, vec2(1.0)));
            alpha *= inside && mask.a >= _MaskV.w ? 1.0 : 0.0;
        } else {
            alpha *= mask.r;
        }
    }

    if (_Mode.z > 0.5) {
        vec3 base = texture(sampler2D(Backdrop, Sampler), gl_FragCoord.xy / vec2(textureSize(Backdrop, 0))).rgb;
        vec3 dark = 2.0 * base * rgb;
        vec3 light = vec3(1.0) - 2.0 * (vec3(1.0) - base) * (vec3(1.0) - rgb);
        rgb = mix(dark, light, step(vec3(0.5), base));
    }

    OutColor = vec4(rgb * alpha, alpha);
}
