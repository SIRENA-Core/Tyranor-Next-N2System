using System.Numerics;
using Veldrid;

namespace NitroSharp.Graphics;

internal readonly partial struct SpriteTexture
{
    private SpriteTexture(SharedTexture capture, DesignSizeU size)
    {
        Kind = SpriteTextureKind.Capture;
        _capture = capture;
        SourceRectangle = new DesignRectU(0, 0, size.Width, size.Height);
        Color = RgbaFloat.White;
    }

    /// <summary>The SCREEN source: a copy of the last frame, sized like the design surface.</summary>
    public static SpriteTexture FromCapture(Texture texture, DesignSizeU designSize)
        => new(new SharedTexture(texture), designSize);

    private SpriteTexture CloneCapture()
    {
        _capture!.Retain();
        return this;
    }

    public void ReleaseCapture() => _capture?.Release();

    // The frame may be letterboxed, and GL stores render targets bottom-up.
    private (Vector2, Vector2) CaptureTexCoords(RenderContext ctx)
    {
        DesignRectU source = SourceRectangle!.Value;
        var size = new Vector2(_capture!.Texture.Width, _capture.Texture.Height);
        Vector2 topLeft = ctx.DesignToScreen(new Vector2(source.Left, source.Top)) / size;
        Vector2 bottomRight = ctx.DesignToScreen(new Vector2(source.Right, source.Bottom)) / size;
        if (!ctx.GraphicsDevice.IsUvOriginTopLeft)
        {
            topLeft.Y = 1 - topLeft.Y;
            bottomRight.Y = 1 - bottomRight.Y;
        }
        return (topLeft, bottomRight);
    }
}
