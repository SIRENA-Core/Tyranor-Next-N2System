using System;
using System.IO;
using Veldrid;

namespace N2System.Content;

// Static images do not need FFmpeg initialization and remain AOT-compatible.
internal sealed class RgbaTextureLoader(GraphicsDevice device) : TextureLoader(device)
{
    public override TextureSizeU GetTextureSize(Stream stream)
    {
        stream.Position = 0;
        var info = RgbaCodec.Identify(stream);
        return new TextureSizeU((uint)info.Width, (uint)info.Height);
    }

    protected override unsafe Texture LoadStaging(Stream stream)
    {
        stream.Position = 0;
        var image = RgbaCodec.Decode(stream);
        Texture texture = _rf.CreateTexture(
            TextureDescription.Texture2D(
                (uint)image.Width,
                (uint)image.Height,
                1,
                1,
                PixelFormat.R8_G8_B8_A8_UNorm,
                TextureUsage.Staging
            )
        );
        MappedResource map = _gd.Map(texture, MapMode.Write);
        try
        {
            int stride = checked(image.Width * 4);
            for (int y = 0; y < image.Height; y++)
                image.Data.AsSpan(y * stride, stride)
                    .CopyTo(new Span<byte>((byte*)map.Data + y * map.RowPitch, stride));
        }
        finally
        {
            _gd.Unmap(texture);
        }
        return texture;
    }
}
