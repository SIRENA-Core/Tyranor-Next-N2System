using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.IO.Hashing;
using StbImageSharp;

namespace N2System.Content;

// RGBA8 throughout. Header probing must not consume the texture stream.
internal static class RgbaCodec
{
    private static int ByteCount(int width, int height)
    {
        if (width is <= 0 or > 32768 || height is <= 0 or > 32768
            || (long)width * height > 64L * 1024 * 1024)
            throw new InvalidDataException("Image dimensions exceed the texture limit.");
        return checked(width * height * 4);
    }

    public static ImageInfo Identify(Stream stream)
    {
        stream.Position = 0;
        try
        {
            ImageInfo info = ImageInfo.FromStream(stream)
                ?? throw new InvalidDataException("Unsupported image header.");
            _ = ByteCount(info.Width, info.Height);
            return info;
        }
        finally { stream.Position = 0; }
    }

    public static ImageResult Decode(Stream stream)
    {
        ImageInfo info = Identify(stream);
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        if (image.Width != info.Width || image.Height != info.Height
            || image.Data.Length != ByteCount(info.Width, info.Height))
            throw new InvalidDataException("Image dimensions changed during decode.");
        return image;
    }

    // The viewport uses exclusive right/bottom edges. Sample pixel centers,
    // clamping within the image so black letterboxes cannot bleed into a save.
    public static byte[] Thumbnail(byte[] rgba, int width, int height, int w, int h,
        int left, int top, int right, int bottom)
    {
        if (rgba.Length != ByteCount(width, height)) throw new InvalidDataException("Invalid RGBA frame.");
        left = Math.Max(0, left);
        top = Math.Max(0, top);
        right = Math.Min(width, right);
        bottom = Math.Min(height, bottom);
        if (left >= right || top >= bottom) throw new InvalidDataException("Empty thumbnail crop.");
        if (w == width && h == height && left == 0 && top == 0 && right == width && bottom == height)
            return Png(rgba, width, height);
        var pixels = new byte[ByteCount(w, h)];
        for (int y = 0; y < h; y++)
        {
            double sy = Math.Clamp(top + (y + 0.5) * (bottom - top) / h - 0.5, top, bottom - 1);
            int row = (int)sy, next = Math.Min(row + 1, bottom - 1);
            double fy = sy - row;
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp(left + (x + 0.5) * (right - left) / w - 0.5, left, right - 1);
                int col = (int)sx, adjacent = Math.Min(col + 1, right - 1);
                double fx = sx - col;
                for (int c = 0; c < 4; c++)
                {
                    double a = rgba[(row * width + col) * 4 + c] * (1 - fx)
                        + rgba[(row * width + adjacent) * 4 + c] * fx;
                    double b = rgba[(next * width + col) * 4 + c] * (1 - fx)
                        + rgba[(next * width + adjacent) * 4 + c] * fx;
                    pixels[(y * w + x) * 4 + c] = (byte)Math.Round(a * (1 - fy) + b * fy);
                }
            }
        }
        return Png(pixels, w, h);
    }

    public static byte[] Png(byte[] pixels, int width, int height)
    {
        if (pixels.Length != ByteCount(width, height)) throw new InvalidDataException("Invalid RGBA image.");
        using var output = new MemoryStream();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;
        header[9] = 6;
        Chunk(output, "IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(pixels.AsSpan(y * width * 4, width * 4));
            }
        }
        Chunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        Chunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(type);
        output.Write(data);
        var crc = new Crc32();
        crc.Append(type);
        crc.Append(data);
        BinaryPrimitives.WriteUInt32BigEndian(number, crc.GetCurrentHashAsUInt32());
        output.Write(number);
    }
}
