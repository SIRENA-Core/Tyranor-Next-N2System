using System;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.NsScript;
using Veldrid;

namespace NitroSharp.Graphics;

internal sealed class BezierMoveAnimation : AnimationWithDuration
{
    private readonly RenderItem _entity;
    private readonly ProcessedBezierSegment[] _segments;

    public BezierMoveAnimation(
        RenderItem entity,
        ProcessedBezierSegment[] segments,
        TimeSpan duration,
        NsEaseFunction easeFunction) : base(duration, easeFunction)
    {
        _entity = entity;
        _segments = segments;
    }

    public static Vector2 Evaluate(ReadOnlySpan<ProcessedBezierSegment> segments, float progress)
    {
        float scaled = Math.Clamp(progress, 0, 1) * segments.Length;
        int index = Math.Min((int)scaled, segments.Length - 1);
        return segments[index].CalcPoint(scaled - index);
    }

    protected override AdvanceResult Advance()
    {
        Vector2 position = Evaluate(_segments, GetFactor(Progress, EaseFunction));
        _entity.Transform.Position = new Vector3(position, _entity.Transform.Position.Z);
        return base.Advance();
    }
}

internal sealed class ShakeAnimation : AnimationWithDuration
{
    // The script's frequency unit is unknown; the direction flips at a fixed 30 Hz.
    private const float HalfPeriod = 33.0f;

    private readonly Vector2 _start;
    private readonly Vector2 _end;

    public ShakeAnimation(TimeSpan duration, Vector2 start, Vector2 end, NsEaseFunction easeFunction)
        : base(duration, easeFunction)
    {
        _start = start;
        _end = end;
    }

    public Vector2 Offset { get; private set; }

    protected override AdvanceResult Advance()
    {
        float sign = (int)(Elapsed / HalfPeriod) % 2 == 0 ? 1.0f : -1.0f;
        Offset = HasCompleted
            ? Vector2.Zero
            : Vector2.Lerp(_start, _end, GetFactor(Progress, EaseFunction)) * sign;
        return base.Advance();
    }
}

/// <summary>DrawTransition: reveals or hides an item following the brightness of a rule image.</summary>
internal sealed class TransitionEffect : IDisposable
{
    private readonly float _from;
    private readonly float _to;
    private readonly float _duration;
    private readonly NsEaseFunction _ease;
    private float _elapsed;

    public TransitionEffect(
        float from, float to, float feather,
        TimeSpan duration, NsEaseFunction ease,
        AssetRef<Texture>? rule)
    {
        _from = from;
        _to = to;
        _duration = (float)duration.TotalMilliseconds;
        _ease = ease;
        Feather = Math.Clamp(feather, 0.001f, 1.0f);
        Rule = rule;
    }

    public float Feather { get; }
    public AssetRef<Texture>? Rule { get; }
    public bool Completed => _elapsed >= _duration;

    public float Amount => _duration <= 0
        ? _to
        : _from + (_to - _from) * Easing.Apply(Math.Clamp(_elapsed / _duration, 0, 1), _ease);

    public void Advance(float dt) => _elapsed = Math.Min(_elapsed + dt, _duration);

    public void Dispose() => Rule?.Dispose();
}
