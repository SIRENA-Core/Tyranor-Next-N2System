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
    // mask origin and size on screen; size 0 disables it
    vec4 _Mask;
    // x: the render target is stored bottom-up, y: its height
    vec4 _Frame;
};

layout(location = 0) in vec4 fs_Color;
layout(location = 1) in vec2 fs_TexCoord;

layout(location = 0) out vec4 OutColor;

vec4 source(vec2 uv)
{
    if (_Transition.w > 0.5) {
        vec2 screen = gl_FragCoord.xy / vec2(textureSize(Backdrop, 0));
        return texture(sampler2D(Backdrop, Sampler), screen);
    }
    return texture(sampler2D(Texture, Sampler), uv);
}

void main()
{
    vec4 texel = source(fs_TexCoord);
    if (_Mode.y > 0.0) {
        vec2 step = vec2(_Mode.y / 3.0) / vec2(textureSize(Texture, 0));
        vec4 sum = vec4(0.0);
        for (int y = -3; y <= 3; y++) {
            for (int x = -3; x <= 3; x++) {
                sum += source(fs_TexCoord + vec2(float(x), float(y)) * step);
            }
        }
        texel = sum / 49.0;
    }
    if (_Mode.w > 0.5) { texel.a = 1.0; }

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
        float rule = texture(sampler2D(Rule, Sampler), fs_TexCoord).r * (1.0 - feather) + feather * 0.5;
        alpha *= clamp((_Transition.x - rule) / feather + 0.5, 0.0, 1.0);
    }

    if (_Mask.z > 0.0) {
        float y = _Frame.x > 0.5 ? _Frame.y - gl_FragCoord.y : gl_FragCoord.y;
        vec2 maskUV = (vec2(gl_FragCoord.x, y) - _Mask.xy) / _Mask.zw;
        alpha *= texture(sampler2D(AlphaMask, MaskSampler), maskUV).r;
    }

    if (_Mode.z > 0.5) {
        vec3 base = texture(sampler2D(Backdrop, Sampler), gl_FragCoord.xy / vec2(textureSize(Backdrop, 0))).rgb;
        vec3 dark = 2.0 * base * rgb;
        vec3 light = vec3(1.0) - 2.0 * (vec3(1.0) - base) * (vec3(1.0) - rgb);
        rgb = mix(dark, light, step(vec3(0.5), base));
    }

    OutColor = vec4(rgb * alpha, alpha);
}
