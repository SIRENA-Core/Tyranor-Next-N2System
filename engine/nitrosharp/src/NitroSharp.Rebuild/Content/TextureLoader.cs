using System;
using System.IO;
using Veldrid;

namespace NitroSharp.Content;

internal abstract class TextureLoader : IDisposable
{
    protected readonly GraphicsDevice _gd;
    protected readonly ResourceFactory _rf;
    private readonly CommandList _cl;

    protected TextureLoader(GraphicsDevice graphicsDevice)
    {
        _gd = graphicsDevice;
        _rf = graphicsDevice.ResourceFactory;
        _cl = _gd.ResourceFactory.CreateCommandList();
        _cl.Name = "Content loading";
    }

    // Test seam: subclasses that only exercise CPU-side scheduling do not need a device.
    protected TextureLoader()
    {
        _gd = null!;
        _rf = null!;
        _cl = null!;
    }

    protected abstract Texture LoadStaging(Stream stream);
    public abstract TextureSizeU GetTextureSize(Stream stream);

    public virtual Texture LoadTexture(Stream stream, bool staging)
    {
        using (stream)
        {
            Texture stagingTex = LoadStaging(stream);
            if (staging) { return stagingTex; }

            Texture sampledTex = _rf.CreateTexture(TextureDescription.Texture2D(
                stagingTex.Width, stagingTex.Height, mipLevels: 1, arrayLayers: 1,
                PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Sampled
            ));

            // TODO: why are we creating a new command list per texture load?
            using CommandList cl = _gd.ResourceFactory.CreateCommandList();
            cl.Begin();
            cl.CopyTexture(source: stagingTex, destination: sampledTex);
            cl.End();
            _gd.SubmitCommands(cl);
            stagingTex.Dispose();
            return sampledTex;
        }
    }

    /// <summary>
    /// A transparent texel standing in for an image that could not be decoded,
    /// so that the render items already holding its reference stay drawable.
    /// Null when there is no device.
    /// </summary>
    public virtual Texture? CreatePlaceholder(bool staging)
    {
        if (_gd is null) { return null; }
        Texture texture = _rf.CreateTexture(TextureDescription.Texture2D(
            1, 1, mipLevels: 1, arrayLayers: 1, PixelFormat.R8_G8_B8_A8_UNorm,
            staging ? TextureUsage.Staging : TextureUsage.Sampled));
        ReadOnlySpan<byte> transparent = [0, 0, 0, 0];
        _gd.UpdateTexture(texture, transparent, 0, 0, 0, 1, 1, 1, mipLevel: 0, arrayLayer: 0);
        return texture;
    }

    public virtual void Dispose()
    {
        _cl?.Dispose();
    }
}
