using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace NitroSharp.Content;

/// <summary>
/// The "ARCV" container (.PK2) of early Nitro+ games: a list of names, an "INDX" table and a "DATA"
/// section. Text is deflated, pictures and sounds are stored. Nothing is encrypted.
/// </summary>
internal sealed class Pk2File : ArchiveFile
{
    private readonly record struct Entry(uint Offset, uint Size);

    private const int IndexEntrySize = 12;
    // The low three bytes hold the inflated size, the high one is 'Z'.
    private const int DeflateHeaderSize = 4;
    private const byte DeflateMarker = (byte)'Z';
    private const byte ZlibMethod = 0x78;

    private readonly MemoryMappedFile _file;
    private readonly Dictionary<string, Entry> _entries;

    private Pk2File(MemoryMappedFile file, Dictionary<string, Entry> entries)
    {
        _file = file;
        _entries = entries;
    }

    /// <summary>
    /// Names are Shift-JIS whatever the scripts are written in: translations replace the text
    /// inside the archive and keep the original file names.
    /// </summary>
    public static Pk2File? TryLoad(MemoryMappedFile file, Encoding _)
    {
        using MemoryMappedViewStream stream = file.CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
        using var reader = new BinaryReader(stream);
        // The view is rounded up to whole pages, so its length only guards against wild values.
        long length = stream.Length;
        if (length < 8 || !HasMagic(reader, "ARCV"u8)) { return null; }

        string[] names = ReadNames(ReadBlock(reader, length));
        if (!HasMagic(reader, "INDX"u8)) { throw Malformed("missing file table"); }
        byte[] index = ReadBlock(reader, length);
        if (index.Length % IndexEntrySize != 0 || index.Length / IndexEntrySize > names.Length)
        {
            throw Malformed("file table does not match the names");
        }
        if (!HasMagic(reader, "DATA"u8)) { throw Malformed("missing data section"); }

        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        for (int i = 0; i < index.Length / IndexEntrySize; i++)
        {
            uint offset = BitConverter.ToUInt32(index, i * IndexEntrySize);
            uint size = BitConverter.ToUInt32(index, i * IndexEntrySize + 4);
            if (size == 0) { continue; } // The archive itself comes first, without data.
            if (offset + (long)size > length) { throw Malformed($"'{names[i]}' lies outside the file"); }
            entries[Normalize(names[i])] = new Entry(offset, size);
        }
        return new Pk2File(file, entries);
    }

    public override bool Contains(string path) => _entries.ContainsKey(Normalize(path));
    public override IEnumerable<string> EnumerateFiles() => _entries.Keys;

    public override Stream OpenStream(string path)
    {
        if (!_entries.TryGetValue(Normalize(path), out Entry entry))
        {
            throw new FileNotFoundException("File not found in the PK2 archive", path);
        }
        Stream stored = _file.CreateViewStream(entry.Offset, entry.Size, MemoryMappedFileAccess.Read);
        Span<byte> head = stackalloc byte[DeflateHeaderSize + 1];
        int read = stored.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        stored.Position = 0;
        if (read < head.Length || !IsDeflated(head)) { return stored; }
        using (stored)
        {
            var bytes = new byte[entry.Size];
            stored.ReadExactly(bytes);
            return new MemoryStream(Inflate(bytes), writable: false);
        }
    }

    public override void Dispose() => _file.Dispose();

    private static string Normalize(string path) => path.Replace('\\', '/').ToLowerInvariant();

    private static bool IsDeflated(ReadOnlySpan<byte> data)
        => data.Length > DeflateHeaderSize && data[3] == DeflateMarker && data[DeflateHeaderSize] == ZlibMethod;

    private static byte[] Inflate(byte[] data)
    {
        var result = new byte[data[0] | data[1] << 8 | data[2] << 16];
        using var zlib = new ZLibStream(
            new MemoryStream(data, DeflateHeaderSize, data.Length - DeflateHeaderSize), CompressionMode.Decompress);
        zlib.ReadExactly(result);
        return result;
    }

    private static byte[] ReadBlock(BinaryReader reader, long length)
    {
        uint size = reader.ReadUInt32();
        if (reader.BaseStream.Position + size > length) { throw Malformed("block exceeds the file"); }
        byte[] block = reader.ReadBytes((int)size);
        return IsDeflated(block) ? Inflate(block) : block;
    }

    private static string[] ReadNames(byte[] block)
        => GameEncoding.Get("shift_jis").GetString(block).Split('\r');

    private static bool HasMagic(BinaryReader reader, ReadOnlySpan<byte> magic)
    {
        Span<byte> actual = stackalloc byte[4];
        return reader.BaseStream.ReadAtLeast(actual, 4, throwOnEndOfStream: false) == 4 && actual.SequenceEqual(magic);
    }

    private static ArchiveException Malformed(string message) => new("PK2", message);
}
