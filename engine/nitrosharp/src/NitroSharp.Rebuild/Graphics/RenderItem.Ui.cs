using System;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using Veldrid;

namespace NitroSharp.Graphics;

internal abstract partial class RenderItem
{
    /// <summary>Order of creation; ids below <see cref="NextCreationId"/> already exist.</summary>
    public int CreationId => _key.Id;
    public static int NextCreationId => s_lastId;

    private BezierMoveAnimation? _bezierAnimation;
    private ShakeAnimation? _shakeAnimation;

    /// <summary>Center of rotation and scaling in local pixels (SetVertex); null is the middle.</summary>
    public Vector2? Pivot { get; set; }

    public TransitionEffect? Transition { get; private set; }
    /// <summary>SetTone: a colour filter over the item, null for none.</summary>
    public NsTone? Tone { get; set; }
    public float BlurRadius { get; set; }

    /// <summary>Displacement added by Shake, not part of the entity's position.</summary>
    public Vector2 ShakeOffset => _shakeAnimation?.Offset ?? Vector2.Zero;

    public Transform RenderTransform
    {
        get
        {
            Transform transform = Transform;
            transform.Position += new Vector3(ShakeOffset, 0);
            return transform;
        }
    }

    public override bool IsBusy
        => _fadeAnimation is not null || _moveAnimation is not null || _scaleAnimation is not null
            || _rotateAnimation is not null || _bezierAnimation is not null || _shakeAnimation is not null
            || Transition is { Completed: false };

    private void UpdateEffects(float dt)
    {
        AdvanceAnimation(ref _bezierAnimation, dt);
        AdvanceAnimation(ref _shakeAnimation, dt);
        if (Transition is { } transition)
        {
            transition.Advance(dt);
            // A finished reveal is the same as no transition at all.
            if (transition is { Completed: true, Amount: >= 1.0f }) { SetTransition(null); }
        }
    }

    public void SetTransition(TransitionEffect? transition)
    {
        Transition?.Dispose();
        Transition = transition;
    }

    public void BezierMove(RenderContext ctx, in CompositeBezier curve, TimeSpan duration, NsEaseFunction ease)
    {
        // Relative control points are relative to where the move starts.
        var segments = new ProcessedBezierSegment[curve.Segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            CubicBezierSegment source = curve.Segments[i];
            segments[i] = new ProcessedBezierSegment(
                point(source.P0), point(source.P1), point(source.P2), point(source.P3));
        }
        if (segments.Length == 0) { return; }
        _moveAnimation = null;
        _bezierAnimation = new BezierMoveAnimation(this, segments, duration, ease);
        if (duration <= TimeSpan.Zero)
        {
            Transform.Position = new Vector3(segments[^1].P3, Transform.Position.Z);
            _bezierAnimation = null;
        }

        Vector2 point(BezierControlPoint p)
        {
            Vector3 result = Point(ctx, p.X, p.Y);
            return new Vector2(result.X, result.Y);
        }
    }

    public void Shake(TimeSpan duration, Vector2 startAmplitude, Vector2 endAmplitude, NsEaseFunction ease)
    {
        _shakeAnimation = duration > TimeSpan.Zero
            ? new ShakeAnimation(duration, startAmplitude, endAmplitude, ease)
            : null;
    }

    // The tone numbers of fx.frag.
    internal static int ShaderTone(NsTone? tone) => tone switch
    {
        NsTone.Monochrome => 1,
        NsTone.Sepia => 2,
        NsTone.NegaPositive => 3,
        NsTone.KitanoBlue => 4,
        _ => 0
    };

    private AlphaMask? FindAlphaMask()
    {
        for (Entity? current = Parent; current is not null; current = current.Parent)
        {
            if (current is AlphaMask mask) { return mask; }
        }
        return null;
    }

    /// <summary>Draws a textured quad, switching to fx.frag only when an effect needs it.</summary>
    protected void DrawQuad(
        GameContext ctx,
        Texture texture,
        DesignSize size,
        Vector2 uvTopLeft,
        Vector2 uvBottomRight,
        Vector4 color,
        bool opaqueSource = false)
    {
        RenderContext rc = ctx.RenderContext;
        var quad = QuadPrimitive.Create(
            size,
            rc.GetTransformMatrix(RenderTransform, size, useScaling: true, aligned: false, Pivot),
            uvTopLeft,
            uvBottomRight,
            color
        );
        AlphaMask? mask = FindAlphaMask();
        bool effects = mask is not null || Transition is not null || Tone is not null || BlurRadius > 0
            || opaqueSource || BlendMode == BlendMode.Overlay;
        if (!effects)
        {
            rc.MainBatch.PushQuad(quad, texture, rc.WhiteTexture, default, BlendMode, FilterMode, null);
            return;
        }

        var parameters = new FxParams
        {
            Mode = new Vector4(ShaderTone(Tone), BlurRadius, 0, opaqueSource ? 1 : 0)
        };
        Texture? rule = null;
        if (Transition is { } transition)
        {
            rule = transition.Rule is { } asset ? rc.Content.Get(asset) : null;
            parameters.Transition = new Vector4(transition.Amount, transition.Feather, rule is null ? 2 : 1, 0);
        }
        Texture? maskTexture = null;
        if (mask is not null)
        {
            maskTexture = mask.Resolve(rc);
            Vector2 origin = rc.DesignToScreen(new Vector2(mask.Transform.Position.X, mask.Transform.Position.Y));
            parameters.Mask = new Vector4(origin, maskTexture.Width * rc.RenderScale, maskTexture.Height * rc.RenderScale);
        }
        rc.MainBatch.PushFxQuad(quad, texture, rule, maskTexture, parameters, BlendMode, FilterMode);
    }
}
