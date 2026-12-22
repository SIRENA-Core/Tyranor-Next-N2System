using System;
using System.Numerics;
using NitroSharp.Content;
using NitroSharp.Graphics.Core;
using Veldrid;

namespace NitroSharp.Graphics;

internal class Sprite : RenderItem
{
    private readonly SpriteTexture _texture;

    public Sprite(EntityName name, Entity? parent, int priority, in SpriteTexture texture)
        : base(name, parent, priority)
    {
        _texture = texture;
    }

    public SpriteTexture Texture => _texture;

    public override DesignSize GetSize(RenderContext ctx)
        => _texture.GetSize(ctx);

    public override void Render(GameContext ctx)
    {
        RenderCore(ctx);
    }

    private void RenderCore(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        (Vector2 uvTopLeft, Vector2 uvBottomRight) = _texture.GetTexCoords(rc);
        Vector4 color = Color.ToVector4();
        if (_texture.Kind == SpriteTextureKind.SolidColor)
        {
            // LoadColor images carry their color in the texture.
            color *= _texture.Color.ToVector4();
        }
        DrawQuad(ctx, _texture.Resolve(rc), GetSize(rc), uvTopLeft, uvBottomRight, color,
            opaqueSource: _texture.Kind == SpriteTextureKind.Capture);
    }

    public override void Dispose()
    {
        SetTransition(null);
        _texture.ReleaseCapture();
    }
}

internal enum SpriteTextureKind
{
    SolidColor,
    Asset,
    Owned,
    Borrowed,
    Pooled,
    Capture
}

internal readonly partial struct SpriteTexture : IDisposable
{
    private readonly AssetRef<Texture>? _assetRef;
    private readonly Texture? _texture;
    private readonly PooledTexture? _pooledTexture;
    private readonly SharedTexture? _capture;

    public readonly SpriteTextureKind Kind;
    public readonly RgbaFloat Color;
    public DesignRectU? SourceRectangle { get; private init; }

    private SpriteTexture(
        SpriteTextureKind kind,
        AssetRef<Texture>? assetRef,
        DesignRectU? sourceRectangle,
        Texture? texture,
        PooledTexture? pooledTexture,
        in RgbaFloat color)
    {
        Kind = kind;
        _assetRef = assetRef;
        SourceRectangle = sourceRectangle;
        _texture = texture;
        _pooledTexture = pooledTexture;
        Color = color;
    }

    public static SpriteTexture FromAsset(AssetRef<Texture> assetRef, DesignRectU? srcRectangle = null)
        => new(SpriteTextureKind.Asset, assetRef, srcRectangle, null, null, RgbaFloat.White);

    public static SpriteTexture SolidColor(in RgbaFloat color, DesignSizeU size) => new(
        SpriteTextureKind.SolidColor,
        null,
        new DesignRectU(0, 0, size.Width, size.Height), null,
        null,
        color
    );

    public static SpriteTexture FromPooledTexture(PooledTexture texture) => new(
        SpriteTextureKind.Pooled,
        null,
        new DesignRectU(0, 0, texture.Get().Width, texture.Get().Height),
        texture: null,
        pooledTexture: texture,
        color: RgbaFloat.White
    );

    public static SpriteTexture FromOwnedTexture(Texture texture)
        => FromTexture(SpriteTextureKind.Owned, texture);

    public static SpriteTexture FromBorrowedTexture(Texture texture)
        => FromTexture(SpriteTextureKind.Borrowed, texture);

    private static SpriteTexture FromTexture(SpriteTextureKind kind, Texture texture)
    {
        return new SpriteTexture(
            kind,
            null,
            new DesignRectU(0, 0, texture.Width, texture.Height),
            texture,
            pooledTexture: null,
            color: RgbaFloat.White
        );
    }

    public Texture Resolve(RenderContext ctx)
        => this switch
        {
            { Kind: SpriteTextureKind.Asset, _assetRef: { } assetRef } => ctx.Content.Get(assetRef),
            { Kind: SpriteTextureKind.SolidColor } => ctx.WhiteTexture,
            { Kind: SpriteTextureKind.Capture } => _capture!.Texture,
            { Kind: SpriteTextureKind.Owned or SpriteTextureKind.Borrowed, _texture: not null } => _texture,
            { Kind: SpriteTextureKind.Pooled, _pooledTexture: { } pooledTexture } => pooledTexture.Get(),
            _ => throw ThrowHelper.Unreachable()
        };

    public DesignSize GetSize(RenderContext ctx)
        => this switch
        {
            { SourceRectangle: { } srcRect } => new DesignSize(srcRect.Width, srcRect.Height),
            { _assetRef: { } assetRef } => ctx.Content.GetTextureSize(assetRef).Reinterpret<DesignPixel>().ToFloatSize(),
            _ => throw ThrowHelper.Unreachable()
        };

    public (Vector2, Vector2) GetTexCoords(RenderContext ctx)
    {
        if (this is { _assetRef: { } assetRef, SourceRectangle: { } srcRect })
        {
            const float adjustment = 0.2f;
            var texSize = ctx.Content.GetTextureSize(assetRef).ToVector2();
            var topLeft = new Vector2(srcRect.Left + adjustment, srcRect.Top + adjustment) / texSize;
            var bottomRight = new Vector2(srcRect.Right - adjustment, srcRect.Bottom - adjustment) / texSize;
            return (topLeft, bottomRight);
        }

        if (Kind == SpriteTextureKind.Capture)
        {
            return CaptureTexCoords(ctx);
        }

        return (Vector2.Zero, Vector2.One);
    }

    public SpriteTexture WithSourceRectangle(DesignRectU? sourceRect)
    {
        SpriteTexture clone = Clone();
        return clone with { SourceRectangle = sourceRect ?? clone.SourceRectangle };
    }

    private SpriteTexture Clone()
        => this switch
        {
            { Kind: SpriteTextureKind.Capture } => CloneCapture(),
            { _assetRef: { } assetRef } => FromAsset(assetRef.Clone(), SourceRectangle),
            { _pooledTexture: { } pooledTexture } => FromBorrowedTexture(pooledTexture.Get()),
            _ => this
        };

    public void Dispose()
    {
        switch (this)
        {
            case { Kind: SpriteTextureKind.Asset, _assetRef: { } assetRef }:
                assetRef.Dispose();
                break;
            case { Kind: SpriteTextureKind.Pooled, _pooledTexture: { } pooledTexture}:
                pooledTexture.Dispose();
                break;
            case { Kind: SpriteTextureKind.Owned, _texture: { } standaloneTexture }:
                standaloneTexture.Dispose();
                break;
            case { Kind: SpriteTextureKind.Borrowed }:
                break;
            case { Kind: SpriteTextureKind.Capture }:
                ReleaseCapture();
                break;
        }
    }
}
