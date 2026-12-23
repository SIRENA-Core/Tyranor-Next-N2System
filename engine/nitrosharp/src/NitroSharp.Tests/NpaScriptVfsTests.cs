using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using NitroSharp.Content;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using Xunit;

namespace NitroSharp.Tests;

public sealed class NpaScriptVfsTests
{
    static NpaScriptVfsTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [Fact]
    public void NpaV1_DecryptsCompressedAndRawEntriesWithNonZeroReservedBytes()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "nss.npa");
        var encoding = Encoding.GetEncoding(936);
        string scriptName = "脚本测试.nss";
        string plainName = "数据.txt";
        byte[] scriptContent = encoding.GetBytes(
            "// 中文测试\nchapter main\n{\n    WaitKey();\n}\n");
        byte[] rawContent = encoding.GetBytes("未压缩的数据内容");
        WriteMuramasaNpa(archivePath,
            [(scriptName, scriptContent, true), (plainName, rawContent, false)],
            encoding,
            reserved: [0x00, 0x23, 0x65, 0x6E, 0x73, 0x75, 0x72, 0x65]);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        using NpaFile? archive = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.Muramasa);
        Assert.NotNull(archive);

        Assert.Equal(new[] { scriptName, plainName }, archive!.EnumerateFiles().ToArray());
        using (Stream stream = archive.OpenStream(scriptName))
        using (var reader = new StreamReader(stream, encoding))
        {
            Assert.Equal(encoding.GetString(scriptContent), reader.ReadToEnd());
        }
        using (Stream stream = archive.OpenStream(plainName))
        using (var memory = new MemoryStream())
        {
            stream.CopyTo(memory);
            Assert.Equal(rawContent, memory.ToArray());
        }
    }

    [Fact]
    public void NpaV1_JyanenSchemeUsesItsOwnByteTable()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "nss.npa");
        var encoding = Encoding.GetEncoding(936);
        byte[] content = encoding.GetBytes("chapter main\n{\n    WaitKey();\n}\n");
        WriteMuramasaNpa(archivePath, [("0_boot.nss", content, true)], encoding,
            order: [0x00, 0x04, 0x04, 0x68, 0x68, 0x68, 0x68, 0x68,
                    0x6F, 0x6F, 0x9F, 0x96, 0x96, 0x96, 0x96, 0x9B]);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        using NpaFile? archive = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.MuramasaJyanen);
        using Stream stream = archive!.OpenStream("0_boot.nss");
        using var reader = new StreamReader(stream, encoding);
        Assert.Equal(encoding.GetString(content), reader.ReadToEnd());

        using NpaFile? wrong = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.Muramasa);
        Assert.ThrowsAny<InvalidDataException>(() =>
        {
            using Stream bad = wrong!.OpenStream("0_boot.nss");
        });
    }

    [Fact]
    public void NpaV1_KikokugaiSchemeUsesItsOwnByteTableAndNameKey()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "nss.npa");
        var encoding = Encoding.GetEncoding(936);
        byte[] content = encoding.GetBytes("chapter main\n{\n    WaitKey();\n}\n");
        WriteMuramasaNpa(archivePath, [("0_boot.nss", content, true)], encoding,
            order: [0x0F, 0x07, 0x07, 0x90, 0xF7, 0xF7, 0xF7, 0xF7,
                    0xF2, 0x47, 0x47, 0x49, 0xC9, 0xC9, 0xC9, 0xC3],
            nameKey: 0x20101118);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        using NpaFile? archive = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.Kikokugai);
        using Stream stream = archive!.OpenStream("0_boot.nss");
        using var reader = new StreamReader(stream, encoding);
        Assert.Equal(encoding.GetString(content), reader.ReadToEnd());
    }

    [Fact]
    public void NpaV1_DemonbaneSchemeUsesItsOwnByteTable()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "cg.npa");
        var encoding = Encoding.GetEncoding(936);
        byte[] content = encoding.GetBytes("chapter main\n{\n    WaitKey();\n}\n");
        WriteMuramasaNpa(archivePath, [("ev/一.png", content, true)], encoding,
            order: [0x96, 0xB9, 0x47, 0x48, 0x99, 0x97, 0x9C, 0xAA,
                    0x88, 0xCA, 0xEA, 0x73, 0x73, 0x7B, 0xC9, 0xC6]);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        using NpaFile? archive = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.Demonbane);
        using Stream stream = archive!.OpenStream("ev/一.png");
        using var reader = new StreamReader(stream, encoding);
        Assert.Equal(encoding.GetString(content), reader.ReadToEnd());
    }

    [Fact]
    public void NpaV1_InflatesAZlibEntryAsLongAsItsContent()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "cg.npa");
        var encoding = Encoding.GetEncoding(936);
        byte[] content = IncompressibleToSameLength();
        WriteMuramasaNpa(archivePath, [("fw.png", content, true)], encoding);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        using NpaFile? archive = NpaFile.TryLoad(mmf, encoding, NpaEncryptionScheme.Muramasa);
        using Stream stream = archive!.OpenStream("fw.png");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        Assert.Equal(content, memory.ToArray());

        // Random bytes followed by just enough repetition to pay for the zlib framing.
        static byte[] IncompressibleToSameLength()
        {
            var random = new Random(1);
            for (int noise = 200; noise < 1000; noise++)
            {
                for (int run = 1; run < 64; run++)
                {
                    var data = new byte[noise + run];
                    random.NextBytes(data.AsSpan(0, noise));
                    using var packed = new MemoryStream();
                    using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
                    {
                        zlib.Write(data);
                    }
                    if (packed.Length == data.Length) { return data; }
                }
            }
            throw new InvalidOperationException("No same-length sample found.");
        }
    }

    [Fact]
    public void NpaV1_EncryptedArchiveWithoutSchemeStillFails()
    {
        using var temp = new TempDirectory();
        string archivePath = Path.Combine(temp.Path, "encrypted.npa");
        var encoding = Encoding.GetEncoding(936);
        WriteMuramasaNpa(archivePath, [("脚本.nss", encoding.GetBytes("chapter main {}"), true)], encoding);

        using var mmf = MemoryMappedFile.CreateFromFile(
            archivePath, FileMode.Open, mapName: null, capacity: 0, MemoryMappedFileAccess.Read);
        Assert.Throws<ArchiveException>(() => NpaFile.TryLoad(mmf, encoding));
    }

    [Fact]
    public void VfsScriptResolver_CompilesMountedNpaScriptsWithoutPhysicalNssDirectory()
    {
        using var temp = new TempDirectory();
        var encoding = Encoding.GetEncoding(936);
        string root = temp.Path;
        byte[] script = encoding.GetBytes(
            "// 装甲恶鬼村正测试脚本\nchapter main\n{\n    WaitKey();\n}\n");
        string archivePath = Path.Combine(root, "nss.npa");
        WriteMuramasaNpa(archivePath, [("0_boot.nss", script, true)], encoding);

        var mounts = new[]
        {
            new MountPoint { MountName = "nss", ArchiveName = "nss.npa", FileNamesIni = null }
        };
        using (var content = new ContentManager(root, null, mounts, encoding, NpaEncryptionScheme.Muramasa))
        {
            Assert.False(Directory.Exists(Path.Combine(root, "nss")));
            Assert.Contains("nss/0_boot.nss", content.EnumerateFiles("nss", "*.nss"));

            DefaultSourceReferenceResolver resolver = GameContext.CreateScriptResolver(root, "nss", content);
            Assert.NotNull(resolver.TryResolvePath("0_boot.nss"));
            Assert.NotNull(resolver.TryResolvePath("nss/0_boot.nss"));
            ResolvedPath resolved = resolver.ResolvePath("0_boot.nss");
            Assert.Equal(encoding.GetString(script), resolver.ReadText(resolved, encoding).Source);

            var compilation = new Compilation(resolver, encoding);
            SourceModuleSymbol module = compilation.GetSourceModule("0_boot.nss");
            string outDir = Path.Combine(root, "out");
            Directory.CreateDirectory(outDir);
            EmittedCompilation emitted = compilation.Emit([module], outDir, "_globals");
            Assert.Empty(emitted.Diagnostics);
            Assert.True(File.Exists(Path.Combine(outDir, "0_boot.nsx")));
            Assert.True(File.Exists(Path.Combine(outDir, "_globals")));
        }
    }

    [Fact]
    public void VfsScriptResolver_PrefersPhysicalFileOverArchive()
    {
        using var temp = new TempDirectory();
        var encoding = Encoding.GetEncoding(936);
        string root = temp.Path;
        byte[] archiveScript = encoding.GetBytes("chapter main\n{\n    WaitKey();\n}\n");
        WriteMuramasaNpa(Path.Combine(root, "nss.npa"),
            [("0_boot.nss", archiveScript, true)], encoding);
        string physicalDir = Path.Combine(root, "nss");
        Directory.CreateDirectory(physicalDir);
        string physicalText = "// physical override\nchapter main\n{\n    WaitKey();\n}\n";
        File.WriteAllBytes(Path.Combine(physicalDir, "0_boot.nss"), encoding.GetBytes(physicalText));

        var mounts = new[]
        {
            new MountPoint { MountName = "nss", ArchiveName = "nss.npa", FileNamesIni = null }
        };
        using var content = new ContentManager(root, null, mounts, encoding, NpaEncryptionScheme.Muramasa);
        DefaultSourceReferenceResolver resolver = GameContext.CreateScriptResolver(root, "nss", content);
        ResolvedPath resolved = resolver.ResolvePath("0_boot.nss");
        Assert.Equal(physicalText, resolver.ReadText(resolved, encoding).Source);
    }

    private static void WriteMuramasaNpa(
        string path,
        IReadOnlyList<(string Name, byte[] Content, bool Compress)> entries,
        Encoding encoding,
        byte[]? reserved = null,
        uint key1 = 0x12345678,
        uint key2 = 0x9ABCDEF0,
        byte[]? order = null,
        uint nameKey = 0x87654321)
    {
        reserved ??= [0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(8, reserved.Length);
        byte[] table = BuildTable(order);
        byte[] inverse = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            inverse[table[i]] = (byte)i;
        }

        uint archiveKey = unchecked(key1 * key2);
        var entryBlobs = new List<(byte[] RawName, byte[] Stored, uint OriginalSize, bool Compressed)>();
        uint dataOffset = 0;
        foreach ((string name, byte[] content, bool compress) in entries)
        {
            byte[] rawName = encoding.GetBytes(name);
            byte[] stored;
            if (compress)
            {
                using var compressed = new MemoryStream();
                using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zlib.Write(content, 0, content.Length);
                }
                stored = compressed.ToArray();
            }
            else
            {
                stored = (byte[])content.Clone();
            }

            uint nameSum = 0;
            foreach (byte b in rawName)
            {
                nameSum += b;
            }
            uint key = unchecked(nameKey - nameSum);
            key = unchecked(key * (uint)rawName.Length);
            key = unchecked(key + archiveKey);
            key = unchecked(key * (uint)content.Length);
            byte entryKey = (byte)key;
            int encryptedLength = (int)Math.Min(0x1000u + (uint)rawName.Length, (uint)stored.Length);

            byte[] encrypted = new byte[stored.Length];
            for (int i = 0; i < stored.Length; i++)
            {
                if (i < encryptedLength)
                {
                    int value = (stored[i] + entryKey + i) & 0xff;
                    encrypted[i] = inverse[value];
                }
                else
                {
                    encrypted[i] = stored[i];
                }
            }
            bool isCompressed = compress && encrypted.Length != content.Length;
            entryBlobs.Add((rawName, encrypted, (uint)content.Length, isCompressed));
        }

        uint entryTableSize = 0;
        foreach (var entry in entryBlobs)
        {
            entryTableSize += 4 + (uint)entry.RawName.Length + 17;
        }

        using var file = File.Create(path);
        using var writer = new BinaryWriter(file, Encoding.ASCII, leaveOpen: true);
        writer.Write(new byte[] { 0x4E, 0x50, 0x41, 0x01, 0x00, 0x00, 0x00 });
        writer.Write(key1);
        writer.Write(key2);
        writer.Write((byte)1); // compressed archive flag
        writer.Write((byte)1); // encrypted archive flag
        writer.Write((uint)entryBlobs.Count);
        writer.Write(0u);
        writer.Write((uint)entryBlobs.Count);
        writer.Write(reserved);
        writer.Write(entryTableSize);
        for (int fileIndex = 0; fileIndex < entryBlobs.Count; fileIndex++)
        {
            var entry = entryBlobs[fileIndex];
            writer.Write((uint)entry.RawName.Length);
            for (int i = 0; i < entry.RawName.Length; i++)
            {
                byte crypt = Crypt((uint)i, (uint)fileIndex, key1, key2);
                writer.Write((byte)(entry.RawName[i] - crypt));
            }
            writer.Write((byte)2); // file
            writer.Write((uint)0); // folder id
            writer.Write(dataOffset);
            writer.Write((uint)entry.Stored.Length);
            writer.Write(entry.OriginalSize);
            dataOffset += (uint)entry.Stored.Length;
        }
        foreach (var entry in entryBlobs)
        {
            writer.Write(entry.Stored);
        }
    }

    private static byte Crypt(uint charIndex, uint fileIndex, uint key1, uint key2)
    {
        uint key = 0xFC * charIndex;
        uint keysMultiplied = unchecked(key1 * key2);
        key -= keysMultiplied >> 0x18;
        key -= keysMultiplied >> 0x10;
        key -= keysMultiplied >> 0x08;
        key -= keysMultiplied & 0xff;
        key -= fileIndex >> 0x18;
        key -= fileIndex >> 0x10;
        key -= fileIndex >> 0x08;
        key -= fileIndex;
        return (byte)key;
    }

    private static byte[] BuildTable(byte[]? order)
    {
        order ??=
        [
            53, 112, 46, 102, 103, 101, 102, 103,
            133, 137, 137, 59, 59, 139, 129, 133
        ];
        byte[] baseTable =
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
        var table = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int edx = i << 4;
            int dl = (edx + order[i & 0x0f]) & 0xff;
            int dh = (edx + (order[i >> 4] << 8)) & 0xff00;
            edx = (dh | dl) >> 4;
            table[baseTable[i]] = (byte)(edx & 0xff);
        }
        return table;
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "n2system-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch
            {
            }
        }
    }
}
