using System;
using System.Collections.Generic;

namespace NitroSharp.Media;

internal enum AudioEffectKind
{
    Reverb,
    Chorus,
    Echo
}

/// <summary>I3DL2 room: levels in millibels, times in seconds, diffusion and density in percent.</summary>
internal readonly record struct ReverbPreset(
    int Room, int RoomHF, float DecayTime, float DecayHFRatio,
    int Reflections, float ReflectionsDelay, int Reverb, float ReverbDelay,
    float Diffusion = 100, float Density = 100);

/// <summary>
/// What SoundEffect puts on a sound. The original engine hands these to the DirectSound
/// effects: an I3DL2 environment by name, or Chorus and Echo with their own parameters.
/// </summary>
internal sealed record AudioEffect
{
    // The DSFX_I3DL2_ENVIRONMENT_PRESET_* values of the Windows SDK.
    private static readonly Dictionary<string, ReverbPreset> s_rooms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DEFAULT"] = new(-10000, 0, 1.00f, 0.50f, -10000, 0.020f, -10000, 0.040f),
        ["GENERIC"] = new(-1000, -100, 1.49f, 0.83f, -2602, 0.007f, 200, 0.011f),
        ["PADDEDCELL"] = new(-1000, -6000, 0.17f, 0.10f, -1204, 0.001f, 207, 0.002f),
        ["ROOM"] = new(-1000, -454, 0.40f, 0.83f, -1646, 0.002f, 53, 0.003f),
        ["BATHROOM"] = new(-1000, -1200, 1.49f, 0.54f, -370, 0.007f, 1030, 0.011f, 100, 60),
        ["LIVINGROOM"] = new(-1000, -6000, 0.50f, 0.10f, -1376, 0.003f, -1104, 0.004f),
        ["STONEROOM"] = new(-1000, -300, 2.31f, 0.64f, -711, 0.012f, 83, 0.017f),
        ["AUDITORIUM"] = new(-1000, -476, 4.32f, 0.59f, -789, 0.020f, -289, 0.030f),
        ["CONCERTHALL"] = new(-1000, -500, 3.92f, 0.70f, -1230, 0.020f, -2, 0.029f),
        ["CAVE"] = new(-1000, 0, 2.91f, 1.30f, -602, 0.015f, -302, 0.022f),
        ["ARENA"] = new(-1000, -698, 7.24f, 0.33f, -1166, 0.020f, 16, 0.030f),
        ["HANGAR"] = new(-1000, -1000, 10.05f, 0.23f, -602, 0.020f, 198, 0.030f),
        ["CARPETEDHALLWAY"] = new(-1000, -4000, 0.30f, 0.10f, -1831, 0.002f, -1630, 0.030f),
        ["HALLWAY"] = new(-1000, -300, 1.49f, 0.59f, -1219, 0.007f, 441, 0.011f),
        ["STONECORRIDOR"] = new(-1000, -237, 2.70f, 0.79f, -1214, 0.013f, 395, 0.020f),
        ["ALLEY"] = new(-1000, -270, 1.49f, 0.86f, -1204, 0.007f, -4, 0.011f),
        ["FOREST"] = new(-1000, -3300, 1.49f, 0.54f, -2560, 0.162f, -613, 0.088f, 79),
        ["CITY"] = new(-1000, -800, 1.49f, 0.67f, -2273, 0.007f, -2217, 0.011f, 50),
        ["MOUNTAINS"] = new(-1000, -2500, 1.49f, 0.21f, -2780, 0.300f, -2014, 0.100f, 27),
        ["QUARRY"] = new(-1000, -1000, 1.49f, 0.83f, -10000, 0.061f, 500, 0.025f),
        ["PLAIN"] = new(-1000, -2000, 1.49f, 0.50f, -2466, 0.179f, -2514, 0.100f, 21),
        ["PARKINGLOT"] = new(-1000, 0, 1.65f, 1.50f, -1363, 0.008f, -1153, 0.012f),
        ["SEWERPIPE"] = new(-1000, -1000, 2.81f, 0.14f, 429, 0.014f, 648, 0.021f, 80, 60),
        ["UNDERWATER"] = new(-1000, -4000, 1.49f, 0.10f, -449, 0.007f, 1700, 0.011f),
        ["SMALLROOM"] = new(-1000, -600, 1.10f, 0.83f, -400, 0.005f, 500, 0.010f),
        ["MEDIUMROOM"] = new(-1000, -600, 1.30f, 0.83f, -1000, 0.010f, -200, 0.020f),
        ["LARGEROOM"] = new(-1000, -600, 1.50f, 0.83f, -1600, 0.020f, -1000, 0.040f),
        ["MEDIUMHALL"] = new(-1000, -600, 1.80f, 0.70f, -1300, 0.015f, -800, 0.030f),
        ["LARGEHALL"] = new(-1000, -600, 1.80f, 0.70f, -2000, 0.030f, -1400, 0.060f),
        ["PLATE"] = new(-1000, -200, 1.30f, 0.90f, 0, 0.002f, 0, 0.010f, 100, 75)
    };

    private AudioEffect(string name, AudioEffectKind kind) => (Name, Kind) = (name, kind);

    public string Name { get; }
    public AudioEffectKind Kind { get; }
    public ReverbPreset Room { get; private init; }

    /// <summary>Share of the processed signal, 0..100. A room is added to the dry sound instead.</summary>
    public int Mix { get; private init; } = 100;
    /// <summary>Chorus only, 0..100.</summary>
    public int Depth { get; private init; }
    /// <summary>Percent: -99..99 for Chorus, 0..100 for Echo.</summary>
    public int Feedback { get; private init; }
    /// <summary>Milliseconds: 0..20 for Chorus, 1..2000 for the left side of Echo.</summary>
    public int Delay { get; private init; }
    /// <summary>Echo only, milliseconds.</summary>
    public int RightDelay { get; private init; }

    public float DryGain => Kind == AudioEffectKind.Reverb ? 1.0f : 1.0f - Mix / 100.0f;
    public float WetGain => Mix / 100.0f;

    /// <summary>The numbers <see cref="TryCreate"/> takes to build this effect again.</summary>
    public int[] Parameters => Kind switch
    {
        AudioEffectKind.Chorus => [Mix, Depth, Feedback, Delay],
        AudioEffectKind.Echo => [Mix, Feedback, Delay, RightDelay],
        _ => []
    };

    /// <summary>
    /// SoundEffect(name, "SEWERPIPE"), (name, "Chorus", mix, depth, feedback, delay) or
    /// (name, "Echo", mix, feedback, left delay, right delay). Omitted numbers take the
    /// DirectSound defaults. Null for a name DirectSound does not have.
    /// </summary>
    public static AudioEffect? TryCreate(string name, ReadOnlySpan<int> parameters)
    {
        name = name.Trim();
        if (name.Equals("Chorus", StringComparison.OrdinalIgnoreCase))
        {
            return new AudioEffect(name, AudioEffectKind.Chorus)
            {
                Mix = Take(parameters, 0, 50, 0, 100),
                Depth = Take(parameters, 1, 10, 0, 100),
                Feedback = Take(parameters, 2, 25, -99, 99),
                Delay = Take(parameters, 3, 16, 0, 20)
            };
        }
        if (name.Equals("Echo", StringComparison.OrdinalIgnoreCase))
        {
            return new AudioEffect(name, AudioEffectKind.Echo)
            {
                Mix = Take(parameters, 0, 50, 0, 100),
                Feedback = Take(parameters, 1, 50, 0, 100),
                Delay = Take(parameters, 2, 500, 1, 2000),
                RightDelay = Take(parameters, 3, 500, 1, 2000)
            };
        }
        return s_rooms.TryGetValue(name, out ReverbPreset room)
            ? new AudioEffect(name, AudioEffectKind.Reverb) { Room = room }
            : null;

        static int Take(ReadOnlySpan<int> values, int index, int missing, int min, int max)
            => Math.Clamp(index < values.Length ? values[index] : missing, min, max);
    }
}
