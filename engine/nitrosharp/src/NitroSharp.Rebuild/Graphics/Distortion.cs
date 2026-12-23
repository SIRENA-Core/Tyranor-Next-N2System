using System;
using NitroSharp.NsScript;

namespace NitroSharp.Graphics;

/// <summary>The numbers are those of fx.frag.</summary>
internal enum DistortionKind
{
    None = 0,
    LowWave = 1,
    MiddleWave = 2,
    HighWave = 3,
    SuperWave = 4,
    Ripple = 5,
    SoftSplit = 6,
    Split = 7,
    HardSplit = 8,
    Lens = 9
}

/// <summary>
/// DrawEffect. The amplitude goes from one value to the other in the given time and then stays,
/// while the waves keep running: scripts start one with 50 ms and leave it on for a whole scene.
/// The names tell the density of the waves and fragments; their exact shape is our own.
/// </summary>
internal sealed class Distortion(
    DistortionKind kind, float start, float end, TimeSpan duration, NsEaseFunction easeFunction)
{
    // Keeps the precision of the shader's floats; every wave repeats after whole seconds.
    private const float TimePeriod = 60;

    private float _elapsed;

    public DistortionKind Kind => kind;
    public float Amplitude { get; private set; } = duration > TimeSpan.Zero ? start : end;
    public float Time { get; private set; }

    public static DistortionKind Parse(string name)
        => Enum.TryParse(name.Trim(), ignoreCase: true, out DistortionKind kind) && kind != DistortionKind.Lens
            && Enum.IsDefined(kind) && !int.TryParse(name, out _)
            ? kind
            : DistortionKind.None;

    public void Advance(float milliseconds)
    {
        Time = (Time + milliseconds / 1000) % TimePeriod;
        _elapsed += milliseconds;
        float progress = duration > TimeSpan.Zero
            ? Math.Clamp(_elapsed / (float)duration.TotalMilliseconds, 0, 1)
            : 1;
        Amplitude = start + (end - start) * Easing.Apply(progress, easeFunction);
    }
}
