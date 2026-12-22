using System;
using System.Numerics;
using NitroSharp.Content;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>CreateMask: children are only visible through the red channel of the mask image.</summary>
internal sealed class AlphaMask : RenderItem
{
    private readonly AssetRef<Texture> _texture;

    public AlphaMask(EntityName name, Entity? parent, int priority, string source, AssetRef<Texture> texture)
        : base(name, parent, priority)
    {
        Source = source;
        _texture = texture;
    }

    public string Source { get; }

    public Texture Resolve(RenderContext ctx) => ctx.Content.Get(_texture);

    public override DesignSize GetSize(RenderContext ctx)
        => ctx.Content.GetTextureSize(_texture).Reinterpret<DesignPixel>().ToFloatSize();

    public override void Dispose() => _texture.Dispose();
}

/// <summary>CreateEffect: filters everything drawn below it.</summary>
internal sealed class BackdropEffect : RenderItem
{
    private readonly DesignSize _size;

    public BackdropEffect(EntityName name, Entity? parent, int priority, DesignSize size, string effect)
        : base(name, parent, priority)
    {
        _size = size;
        Effect = effect;
    }

    public string Effect { get; }

    /// <summary>The fx.frag tone for the effect name, 0 for effects without a filter.</summary>
    public static int ToneOf(string effect) => effect.ToUpperInvariant() switch
    {
        "MONOCHROME" => 1,
        "SEPIA" => 2,
        "NEGAPOSI" => 3,
        "KITANOBLUE" => 4,
        _ => 0
    };

    public override DesignSize GetSize(RenderContext ctx) => _size;

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        int tone = ToneOf(Effect);
        if (tone == 0 || !rc.CanSampleBackdrop) { return; }
        var quad = QuadPrimitive.Create(
            _size,
            rc.GetTransformMatrix(RenderTransform, _size, useScaling: true, aligned: false, Pivot),
            Vector2.Zero, Vector2.One,
            new Vector4(1, 1, 1, Color.A));
        var parameters = new FxParams
        {
            Mode = new Vector4(tone, 0, 0, 1),
            Transition = new Vector4(0, 0, 0, 1)
        };
        rc.MainBatch.PushFxQuad(quad, rc.WhiteTexture, null, null, parameters, BlendMode.Alpha, FilterMode);
    }
}
