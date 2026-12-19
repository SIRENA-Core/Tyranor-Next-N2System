using System.IO;
using StbImageSharp;
using Veldrid;

namespace NitroSharp.Content;

internal sealed class MobileImages(GraphicsDevice gd) : TextureLoader(gd)
{
    public override TextureSizeU GetTextureSize(Stream stream)
    {
        var info = ImageInfo.FromStream(stream) ?? throw new InvalidDataException("Invalid image");
        stream.Position = 0;
        return new TextureSizeU((uint)info.Width, (uint)info.Height);
    }

    protected override unsafe Texture LoadStaging(Stream stream)
    {
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        Texture target = _rf.CreateTexture(TextureDescription.Texture2D(
            (uint)image.Width, (uint)image.Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.Staging));
        var map = _gd.Map(target, MapMode.Write);
        try
        {
            int bytes = image.Width * 4;
            for (int y = 0; y < image.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(image.Data, y * bytes, map.Data + (int)(y * map.RowPitch), bytes);
        }
        finally { _gd.Unmap(target); }
        return target;
    }
}
