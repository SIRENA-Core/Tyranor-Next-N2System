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
    /// <summary>DrawEffect: waves, ripples and splitting of the picture, null for none.</summary>
    public Distortion? Distortion { get; set; }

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
        // Nothing would ever finish on a paused item.
        => !_animationsPaused && (_fadeAnimation is not null || _moveAnimation is not null || _scaleAnimation is not null
            || _rotateAnimation is not null || _bezierAnimation is not null || _shakeAnimation is not null
            || Transition is { Completed: false });

    /// <summary>Request(Stop) on a picture: it stays where it has got to.</summary>
    private void StopMotion()
    {
        _moveAnimation = null;
        _bezierAnimation = null;
        _scaleAnimation = null;
        _rotateAnimation = null;
        _shakeAnimation = null;
    }

    private void UpdateEffects(float dt)
    {
        AdvanceAnimation(ref _bezierAnimation, dt);
        AdvanceAnimation(ref _shakeAnimation, dt);
        Distortion?.Advance(dt);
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

    /// <summary>
    /// The transform to the screen, seen through the camera the item was created under.
    /// False when the item is behind that camera.
    /// </summary>
    internal bool TryGetScreenMatrix(RenderContext rc, DesignSize size, Vector2? pivot, out Matrix4x4 matrix)
    {
        matrix = rc.GetTransformMatrix(RenderTransform, size, useScaling: true, aligned: false, pivot);
        for (Entity? current = Parent; current is not null; current = current.Parent)
        {
            if (current is not Camera camera) { continue; }
            DesignSizeU design = rc.DesignResolution;
            Vector2 center = rc.DesignToScreen(new Vector2(design.Width, design.Height) / 2);
            if (!camera.TryGetView(Priority, center, rc.RenderScale, out Matrix4x4 view)) { return false; }
            matrix *= view;
            return true;
        }
        return true;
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
        if (TryGetScreenMatrix(ctx.RenderContext, size, Pivot, out Matrix4x4 matrix))
        {
            DrawQuad(ctx, texture, size, matrix, uvTopLeft, uvBottomRight, color, opaqueSource, new Vector4(0, 0, 1, 1));
        }
    }

    /// <param name="ruleArea">Offset and size of the quad within the transition's rule image.</param>
    protected void DrawQuad(
        GameContext ctx,
        Texture texture,
        DesignSize size,
        in Matrix4x4 matrix,
        Vector2 uvTopLeft,
        Vector2 uvBottomRight,
        Vector4 color,
        bool opaqueSource,
        Vector4 ruleArea)
    {
        RenderContext rc = ctx.RenderContext;
        var quad = QuadPrimitive.Create(size, matrix, uvTopLeft, uvBottomRight, color);
        AlphaMask? mask = FindAlphaMask();
        bool effects = mask is not null || Transition is not null || Tone is not null || BlurRadius > 0
            || Distortion is not null || opaqueSource || BlendMode == BlendMode.Overlay;
        if (!effects)
        {
            rc.MainBatch.PushQuad(quad, texture, rc.WhiteTexture, default, BlendMode, FilterMode, null);
            return;
        }

        var parameters = new FxParams
        {
            Mode = new Vector4(ShaderTone(Tone), BlurRadius, 0, opaqueSource ? 1 : 0),
            RuleArea = ruleArea
        };
        if (Distortion is { } distortion)
        {
            parameters.Distortion = new Vector4((int)distortion.Kind, distortion.Amplitude, distortion.Time, 0);
        }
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
            (parameters.MaskU, parameters.MaskV) = mask.GetScreenMapping(rc);
        }
        rc.MainBatch.PushFxQuad(quad, texture, rule, maskTexture, parameters, BlendMode, FilterMode);
    }
}
