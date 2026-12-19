using System.IO;
using N2System.Content;
using Xunit;

namespace N2System.Tests;

public sealed class RgbaCodecTests
{
    [Fact]
    public void PreservesAlphaAndResetsHeaderStream()
    {
        byte[] data = [0, 80, 19, 0, 23, 44, 91, 128, 255, 1, 4, 255, 47, 5, 241, 8];
        using var file = new MemoryStream(RgbaCodec.Png(data, 2, 2));
        Assert.Equal(2, RgbaCodec.Identify(file).Height);
        Assert.Equal(0, file.Position);
        Assert.Equal(data, RgbaCodec.Decode(file).Data);
    }

    [Fact]
    public void CropsBordersBeforeBilinearResize()
    {
        byte[] data = [0,0,0,0, 20,40,60,255, 100,80,60,255, 0,0,0,0];
        using var file = new MemoryStream(RgbaCodec.Thumbnail(data, 4, 1, 1, 1, 1, 0, 3, 1));
        Assert.Equal(new byte[] {60,60,60,255}, RgbaCodec.Decode(file).Data);
        Assert.Throws<InvalidDataException>(() => RgbaCodec.Thumbnail(data, 4, 1, 1, 1, 2, 0, 2, 1));
    }
}
