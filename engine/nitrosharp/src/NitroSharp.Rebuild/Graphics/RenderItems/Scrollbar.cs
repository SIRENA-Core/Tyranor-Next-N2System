using System;
using System.Numerics;
using NitroSharp.Input;
using NitroSharp.NsScript;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>
/// A knob dragged between two points; 0 is the first one, 1 the second. It reacts to the
/// pointer even while disabled or transparent, because scripts hide it behind their own art.
/// State to keep: the two points, <see cref="Value"/>, <see cref="ScrollSpeed"/> and the knob image.
/// </summary>
internal sealed class Scrollbar : RenderItem
{
    private readonly SpriteTexture _knob;

    public Scrollbar(
        EntityName name,
        Entity? parent,
        int priority,
        Vector2 start,
        Vector2 end,
        float value,
        string knobImage,
        in SpriteTexture knob) : base(name, parent, priority)
    {
        Start = start;
        End = end;
        KnobImage = knobImage;
        _knob = knob;
        Value = value;
    }

    public Vector2 Start { get; }
    public Vector2 End { get; }
    public string KnobImage { get; }
    public int ScrollSpeed { get; set; } = 1;
    public bool Held { get; private set; }

    /// <summary>Distance of one Increment/Decrement and of one Prev/Next, as part of the track.</summary>
    public float LineStep { get; set; } = 0.1f;
    public float PageStep { get; set; } = 0.25f;

    public float Value
    {
        get;
        set
        {
            field = Math.Clamp(value, 0, 1);
            Transform.Position = new Vector3(Vector2.Lerp(Start, End, field), 0);
        }
    }

    /// <summary>The value that centers the knob on the pointer.</summary>
    public static float ValueAt(Vector2 start, Vector2 end, Vector2 knob, Vector2 pointer)
    {
        Vector2 track = end - start;
        float length = track.LengthSquared();
        return length <= 0 ? 0 : Math.Clamp(Vector2.Dot(pointer - knob / 2 - start, track) / length, 0, 1);
    }

    public static bool HitsTrack(Vector2 start, Vector2 end, Vector2 knob, Vector2 pointer)
    {
        Vector2 min = Vector2.Min(start, end);
        Vector2 max = Vector2.Max(start, end) + knob;
        return pointer.X >= min.X && pointer.X <= max.X && pointer.Y >= min.Y && pointer.Y <= max.Y;
    }

    public void Drag(bool pressed, bool down, Vector2 pointer, Vector2 knob)
    {
        if (pressed && HitsTrack(Start, End, knob, pointer)) { Held = true; }
        if (Held) { Value = ValueAt(Start, End, knob, pointer); }
        if (!down) { Held = false; }
    }

    public override bool Request(NsEntityAction action)
    {
        // Decrement moves up or left on screen, whichever end of the track that is.
        float toward = (End - Start) is { X: var x, Y: var y } && x + y < 0 ? 1 : -1;
        switch (action)
        {
            case NsEntityAction.ScrollDecrement: Value += toward * LineStep; return true;
            case NsEntityAction.ScrollIncrement: Value -= toward * LineStep; return true;
            case NsEntityAction.ScrollPrev: Value += toward * PageStep; return true;
            case NsEntityAction.ScrollNext: Value -= toward * PageStep; return true;
            default: return base.Request(action);
        }
    }

    public override DesignSize GetSize(RenderContext ctx) => _knob.GetSize(ctx);

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        (Vector2 topLeft, Vector2 bottomRight) = _knob.GetTexCoords(rc);
        DrawQuad(ctx, _knob.Resolve(rc), GetSize(rc), topLeft, bottomRight, Color.ToVector4(),
            opaqueSource: _knob.Kind == SpriteTextureKind.Capture);
    }

    public override void Dispose() => _knob.Dispose();
}
