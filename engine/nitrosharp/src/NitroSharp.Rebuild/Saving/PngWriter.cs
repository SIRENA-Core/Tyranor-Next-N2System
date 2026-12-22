using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using NitroSharp.NsScript.VM;

namespace NitroSharp.Saving;

internal readonly record struct RgbaImage(byte[] Pixels, int Width, int Height)
{
    /// <summary>Box filter; enough for thumbnails.</summary>
    public RgbaImage Resize(int width, int height)
    {
        var result = new byte[checked(width * height * 4)];
        for (int y = 0; y < height; y++)
        {
            int top = y * Height / height, bottom = Math.Max(top + 1, (y + 1) * Height / height);
            for (int x = 0; x < width; x++)
            {
                int left = x * Width / width, right = Math.Max(left + 1, (x + 1) * Width / width);
                int r = 0, g = 0, b = 0, a = 0, n = (bottom - top) * (right - left);
                for (int sy = top; sy < bottom; sy++)
                {
                    for (int sx = left; sx < right; sx++)
                    {
                        int s = (sy * Width + sx) * 4;
                        r += Pixels[s]; g += Pixels[s + 1]; b += Pixels[s + 2]; a += Pixels[s + 3];
                    }
                }
                int d = (y * width + x) * 4;
                result[d] = (byte)(r / n); result[d + 1] = (byte)(g / n);
                result[d + 2] = (byte)(b / n); result[d + 3] = (byte)(a / n);
            }
        }
        return new RgbaImage(result, width, height);
    }

    public byte[] ToPng()
    {
        using var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < Height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(Pixels, y * Width * 4, Width * 4);
            }
        }

        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], Height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR"u8, header);
        Chunk(png, "IDAT"u8, raw.ToArray());
        Chunk(png, "IEND"u8, default);
        return png.ToArray();
    }

    private static void Chunk(Stream png, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(type);
        png.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32.Compute(data, Crc32.Compute(type)));
        png.Write(number);
    }
}
