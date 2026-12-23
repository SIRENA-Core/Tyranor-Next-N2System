using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace NitroSharp.Content;

public enum NpaEncryptionScheme
{
    None,
    Muramasa,
    // 装甲悪鬼村正 邪念編: same algorithm, different byte order table.
    MuramasaJyanen,
    // 鬼哭街 (2011 remake): its own byte order table and entry name key.
    Kikokugai,
    // 斬魔大聖デモンベイン: same algorithm, different byte order table.
    Demonbane
}

internal sealed class NpaFile : ArchiveFile
{
    private static ReadOnlySpan<byte> Magic => [0x4E, 0x50, 0x41, 0x01, 0x00, 0x00, 0x00];

    // Standard NPA v1 scheme constants (NameKey and Order).
    private const uint MuramasaNameKey = 0x87654321;
    private const uint KikokugaiNameKey = 0x20101118;

    private static ReadOnlySpan<byte> MuramasaOrder =>
    [
        53, 112, 46, 102, 103, 101, 102, 103,
        133, 137, 137, 59, 59, 139, 129, 133
    ];

    private static ReadOnlySpan<byte> MuramasaJyanenOrder =>
    [
        0x00, 0x04, 0x04, 0x68, 0x68, 0x68, 0x68, 0x68,
        0x6F, 0x6F, 0x9F, 0x96, 0x96, 0x96, 0x96, 0x9B
    ];

    private static ReadOnlySpan<byte> KikokugaiOrder =>
    [
        0x0F, 0x07, 0x07, 0x90, 0xF7, 0xF7, 0xF7, 0xF7,
        0xF2, 0x47, 0x47, 0x49, 0xC9, 0xC9, 0xC9, 0xC3
    ];

    private static ReadOnlySpan<byte> DemonbaneOrder =>
    [
        0x96, 0xB9, 0x47, 0x48, 0x99, 0x97, 0x9C, 0xAA,
        0x88, 0xCA, 0xEA, 0x73, 0x73, 0x7B, 0xC9, 0xC6
    ];

    private static ReadOnlySpan<byte> BaseTable =>
    [
        0x6F, 0x05, 0x6A, 0xBF, 0xA1, 0xC7, 0x8E, 0xFB, 0xD4, 0x2F, 0x80, 0x58, 0x4A, 0x17, 0x3B, 0xB1,
        0x89, 0xEC, 0xA0, 0x9F, 0xD3, 0xFC, 0xC2, 0x04, 0x68, 0x03, 0xF3, 0x25, 0xBE, 0x24, 0xF1, 0xBD,
        0xB8, 0x41, 0xC9, 0x27, 0x0E, 0xA3, 0xD8, 0x7F, 0x5B, 0x8F, 0x16, 0x49, 0xAA, 0xB2, 0x18, 0xA7,
        0x33, 0xE4, 0xDB, 0x48, 0xCA, 0xDE, 0xAE, 0xCD, 0x13, 0x1F, 0x15, 0x2E, 0x39, 0xF5, 0x1E, 0xDD,
        0x0F, 0x88, 0x4C, 0x98, 0x36, 0xB4, 0x3F, 0x09, 0x83, 0xFD, 0x32, 0xBA, 0x14, 0x30, 0x7A, 0x63,
        0xB9, 0x56, 0x95, 0x61, 0xCC, 0x8B, 0xEF, 0xDA, 0xE5, 0x2C, 0xDC, 0x12, 0x1A, 0x67, 0x23, 0x50,
        0xD1, 0xC3, 0x7E, 0x6D, 0xB6, 0x90, 0x3C, 0xB3, 0x0B, 0xE2, 0x91, 0x70, 0xA8, 0xDF, 0x44, 0xC4,
        0xF4, 0x01, 0x5C, 0x10, 0x06, 0xE7, 0x54, 0x40, 0x43, 0x72, 0x38, 0xBC, 0xE3, 0x07, 0xFA, 0x34,
        0x02, 0xA4, 0xF7, 0x74, 0xA9, 0x4D, 0x42, 0xA5, 0x85, 0x35, 0x79, 0xD2, 0x76, 0x97, 0x45, 0x4F,
        0x08, 0x5A, 0xB0, 0xEE, 0x51, 0x73, 0x69, 0x9E, 0x94, 0x47, 0x77, 0x29, 0xD9, 0x64, 0x11, 0xEB,
        0x37, 0xAC, 0x20, 0x62, 0x9A, 0x6B, 0x9C, 0x75, 0x22, 0x87, 0xAB, 0x78, 0x53, 0xC8, 0x5D, 0xAD,
        0x2A, 0xF2, 0xCB, 0xB7, 0x0D, 0xED, 0x86, 0x55, 0xFF, 0x19, 0x57, 0xD7, 0xD5, 0x60, 0xC6, 0x3D,
        0xEA, 0xC1, 0x6C, 0xE1, 0xC0, 0x65, 0x84, 0xC5, 0xE0, 0x3E, 0x7D, 0x28, 0x66, 0xAF, 0x1C, 0x9B,
        0xCF, 0x81, 0x4E, 0x26, 0x59, 0x2B, 0x5F, 0x7B, 0xE8, 0x8D, 0x52, 0x7C, 0xF8, 0x82, 0x0C, 0xF9,
        0x8C, 0xE9, 0xB5, 0xE6, 0x31, 0x93, 0x46, 0x5E, 0x1D, 0x1B, 0x4B, 0x71, 0xD6, 0x92, 0x3A, 0xA6,
        0x2D, 0x00, 0x9D, 0xBB, 0x6E, 0xF0, 0x99, 0xCE, 0x21, 0x0A, 0xD0, 0xF6, 0xFE, 0xA2, 0x8A, 0x96,
    ];

    private readonly uint _dataStart;
    private readonly Dictionary<string, Entry> _entries;
    private readonly MemoryMappedFile _file;
    private readonly byte[]? _keyTable;
    private readonly bool _compressed;

    private readonly record struct Entry(
        uint Offset,
        uint CompressedSize,
        uint OriginalSize,
        byte Key,
        int EncryptedLength
    )
    {
        public bool IsCompressed => CompressedSize != OriginalSize;
    }

    private NpaFile(
        MemoryMappedFile file,
        uint dataStart,
        Dictionary<string, Entry> entries,
        byte[]? keyTable,
        bool compressed)
    {
        _compressed = compressed;
        _entries = entries;
        _file = file;
        _dataStart = dataStart;
        _keyTable = keyTable;
    }

    public static NpaFile? TryLoad(
        MemoryMappedFile mmFile,
        Encoding encoding,
        NpaEncryptionScheme scheme = NpaEncryptionScheme.None)
    {
        using MemoryMappedViewStream stream = mmFile
            .CreateViewStream(0, 0, MemoryMappedFileAccess.Read);
        var reader = new BinaryReader(stream);
        Span<byte> magic = stackalloc byte[7];
        _ = reader.Read(magic);
        if (!magic.SequenceEqual(Magic))
        {
            return null;
        }

        uint key1 = reader.ReadUInt32();
        uint key2 = reader.ReadUInt32();

        bool compressed = Convert.ToBoolean(reader.ReadByte());
        bool encrypted = Convert.ToBoolean(reader.ReadByte());
        byte[]? keyTable = null;
        if (encrypted)
        {
            if (scheme == NpaEncryptionScheme.None)
            {
                throw new ArchiveException("NPA", "Data encryption is not supported");
            }
            keyTable = GenerateKeyTable(scheme);
        }

        uint entryCount = reader.ReadUInt32();
        uint folderCount = reader.ReadUInt32();
        uint fileCount = reader.ReadUInt32();
        if (entryCount != folderCount + fileCount)
        {
            throw new ArchiveException("NPA", "entriesCount != folderCount + fileCount");
        }

        // NPA v1 reserves 8 bytes here. Some releases store a marker such as
        // "\0#ensure\0" instead of zeroes; the field is not needed for reading.
        _ = reader.ReadUInt64();

        uint dataStart = reader.ReadUInt32();

        var entries = new Dictionary<string, Entry>();
        uint archiveKey = unchecked(key1 * key2);
        for (uint fileIndex = 0; fileIndex < entryCount; fileIndex++)
        {
            (string name, Entry entry)? fileDetails = ReadFileEntry(
                reader, fileIndex, (key1, key2), archiveKey, encoding,
                encrypted, keyTable is not null, scheme, compressed
            );
            if (fileDetails is not null)
            {
                entries[fileDetails.Value.name] = fileDetails.Value.entry;
            }
        }

        return new NpaFile(mmFile, dataStart, entries, keyTable, compressed);
    }

    public override Stream OpenStream(string path)
    {
        if (!_entries.TryGetValue(path, out Entry entry))
        {
            throw new FileNotFoundException("File not found in the NPA archive", path);
        }
        Stream stream = OpenStored(entry);
        if (entry.IsCompressed) { return Inflate(stream, entry); }
        return _compressed && TryInflateSameSize(entry) is { } inflated ? Dispose(stream, inflated) : stream;

        static Stream Dispose(Stream stored, Stream result)
        {
            stored.Dispose();
            return result;
        }
    }

    private Stream OpenStored(Entry entry)
    {
        // The header is 41 bytes long
        uint offset = unchecked(entry.Offset + _dataStart + 41);
        Stream stream = _file.CreateViewStream(offset, entry.CompressedSize, MemoryMappedFileAccess.Read);
        if (_keyTable is { } keyTable && entry.EncryptedLength > 0)
        {
            stream = new NpaDecryptStream(stream, keyTable, entry.Key, entry.EncryptedLength);
        }
        return stream;
    }

    private static MemoryStream Inflate(Stream stored, Entry entry)
    {
        using (stored)
        using (var zlib = new ZLibStream(stored, CompressionMode.Decompress, leaveOpen: true))
        {
            int capacity = entry.OriginalSize <= int.MaxValue ? (int)entry.OriginalSize : 0;
            var decompressed = new MemoryStream(capacity);
            zlib.CopyTo(decompressed);
            decompressed.Position = 0;
            return decompressed;
        }
    }

    /// <summary>
    /// Equal stored and original sizes usually mean a raw entry, but a zlib stream of
    /// incompressible data can be exactly as long as its contents. Only a valid zlib header
    /// whose output has the recorded length counts as compressed.
    /// </summary>
    private Stream? TryInflateSameSize(Entry entry)
    {
        using (Stream probe = OpenStored(entry))
        {
            Span<byte> header = stackalloc byte[2];
            if (probe.ReadAtLeast(header, 2, throwOnEndOfStream: false) < 2
                || (header[0] & 0x0f) != 8 || (header[0] * 256 + header[1]) % 31 != 0)
            {
                return null;
            }
        }
        try
        {
            MemoryStream inflated = Inflate(OpenStored(entry), entry);
            return inflated.Length == entry.OriginalSize ? inflated : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    public override bool Contains(string path)
    {
        return _entries.ContainsKey(path);
    }

    public override IEnumerable<string> EnumerateFiles() => _entries.Keys;

    private static byte Crypt(uint charIndex, uint fileIndex, (uint, uint) keys)
    {
        uint key = 0xFC * charIndex;
        uint keysMultiplied = keys.Item1 * keys.Item2;

        key -= keysMultiplied >> 0x18;
        key -= keysMultiplied >> 0x10;
        key -= keysMultiplied >> 0x08;
        key -= keysMultiplied  & 0xff;

        key -= fileIndex >> 0x18;
        key -= fileIndex >> 0x10;
        key -= fileIndex >> 0x08;
        key -= fileIndex;

        return (byte) key;
    }

    private static (string name, Entry entry)? ReadFileEntry(
        BinaryReader reader,
        uint fileIndex,
        (uint, uint) keys,
        uint archiveKey,
        Encoding encoding,
        bool encrypted,
        bool hasKeyTable,
        NpaEncryptionScheme scheme,
        bool archiveCompressed)
    {
        uint nameLength = reader.ReadUInt32();
        Span<byte> nameBytes = nameLength < 256
            ? stackalloc byte[(int)nameLength]
            : new byte[nameLength];
        _ = reader.Read(nameBytes);
        for (int i = 0; i < nameLength; i++)
        {
            nameBytes[i] += Crypt((uint)i, fileIndex, keys);
        }
        string name = encoding.GetString(nameBytes);

        byte fileType = reader.ReadByte();
        uint id = reader.ReadUInt32();
        uint offset = reader.ReadUInt32();
        uint compressedSize = reader.ReadUInt32();
        uint originalSize = reader.ReadUInt32();
        // We ignore folders
        if (fileType == 2)
        {
            // NPA uses '\' but NitroSharp uses '/'
            // This shouldn't break if there is no magic escape character I don't know about
            // and no file name contains a '/'
            name = name.Replace("\\", "/").ToLowerInvariant();

            byte entryKey = 0;
            int encryptedLength = 0;
            if (encrypted && hasKeyTable)
            {
                uint nameSum = 0;
                for (int i = 0; i < nameLength; i++)
                {
                    nameSum += nameBytes[i];
                }
                uint nameKey = scheme == NpaEncryptionScheme.Kikokugai ? KikokugaiNameKey : MuramasaNameKey;
                uint key = unchecked(nameKey - nameSum);
                key = unchecked(key * nameLength);
                key = unchecked(key + archiveKey);
                key = unchecked(key * originalSize);
                entryKey = (byte)key;
                encryptedLength = (int)Math.Min(0x1000u + nameLength, compressedSize);
            }
            else if (encrypted)
            {
                throw new ArchiveException("NPA", "Data encryption is not supported");
            }

            // Header 'compressed' indicates that the archive may contain zlib
            // compressed entries; entries whose stored and original sizes match
            // are stored raw (for example images in a compressed archive).
            if (!archiveCompressed && compressedSize != originalSize)
            {
                throw new ArchiveException("NPA", "Compressed entry in an uncompressed archive");
            }
            var entry = new Entry(offset, compressedSize, originalSize, entryKey, encryptedLength);
            return (name, entry);
        }

        return null;
    }

    private static byte[] GenerateKeyTable(NpaEncryptionScheme scheme)
    {
        ReadOnlySpan<byte> order = scheme switch
        {
            NpaEncryptionScheme.Muramasa => MuramasaOrder,
            NpaEncryptionScheme.MuramasaJyanen => MuramasaJyanenOrder,
            NpaEncryptionScheme.Kikokugai => KikokugaiOrder,
            NpaEncryptionScheme.Demonbane => DemonbaneOrder,
            _ => throw new NotSupportedException($"Unsupported NPA encryption scheme '{scheme}'")
        };
        var table = new byte[256];
        for (int i = 0; i < 256; ++i)
        {
            int edx = i << 4;
            int dl = (edx + order[i & 0x0f]) & 0xff;
            int dh = (edx + (order[i >> 4] << 8)) & 0xff00;
            edx = (dh | dl) >> 4;
            table[BaseTable[i]] = (byte)(edx & 0xff);
        }
        for (int i = 17; i < order.Length; i += 2)
        {
            int ecx = order[i - 1];
            int edx = order[i];
            (table[ecx], table[edx]) = (table[edx], table[ecx]);
        }
        return table;
    }

    public override void Dispose()
    {
        _file.Dispose();
    }

    private sealed class NpaDecryptStream : Stream
    {
        private readonly Stream _inner;
        private readonly byte[] _table;
        private readonly byte _key;
        private readonly int _encryptedLength;

        public NpaDecryptStream(Stream inner, byte[] table, byte key, int encryptedLength)
        {
            _inner = inner;
            _table = table;
            _key = key;
            _encryptedLength = encryptedLength;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long position = _inner.Position;
            int read = _inner.Read(buffer, offset, count);
            Decrypt(buffer.AsSpan(offset, read), position);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            long position = _inner.Position;
            int read = _inner.Read(buffer);
            Decrypt(buffer[..read], position);
            return read;
        }

        public override int ReadByte()
        {
            long position = _inner.Position;
            int value = _inner.ReadByte();
            if (value < 0)
            {
                return -1;
            }
            if (position < _encryptedLength)
            {
                value = (byte)(_table[value] - _key - position);
            }
            return value;
        }

        private void Decrypt(Span<byte> data, long startPosition)
        {
            for (int i = 0; i < data.Length; i++)
            {
                long position = startPosition + i;
                if (position >= _encryptedLength)
                {
                    break;
                }
                data[i] = (byte)(_table[data[i]] - _key - position);
            }
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void Flush() => _inner.Flush();

        public override void SetLength(long value)
            => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
            => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
