using System;
using System.IO;
using System.Text;
using System.Threading;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using Veldrid;
using Xunit;

namespace NitroSharp.Tests;

public sealed class ContentThreadingTests
{
    [Fact]
    public void RequestTextureDefersUploadUntilResolveAssetsOnCallingThread()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "img.bin"), [1, 2, 3, 4]);
        var loader = new RecordingTextureLoader();
        using var content = new ContentManager(
            temp.Path, loader, mountPoints: null, Encoding.UTF8, NpaEncryptionScheme.None);

        var refTexture = content.RequestTexture("img.bin");
        Assert.NotNull(refTexture);
        Assert.Equal(0, loader.LoadCalls);
        Assert.Equal(0, loader.LoadThreadId);

        Assert.True(content.ResolveAssets());
        Assert.Equal(1, loader.LoadCalls);
        Assert.Equal(Environment.CurrentManagedThreadId, loader.LoadThreadId);
        Assert.Equal(Environment.CurrentManagedThreadId, loader.SizeThreadId);
    }

    [Fact]
    public void FailedUploadCleansPendingStateAndDoesNotDeadlock()
    {
        using var temp = new TempDirectory();
        File.WriteAllBytes(Path.Combine(temp.Path, "bad.bin"), [1, 2, 3, 4]);
        var loader = new RecordingTextureLoader { FailOnLoad = true };
        using var content = new ContentManager(
            temp.Path, loader, mountPoints: null, Encoding.UTF8, NpaEncryptionScheme.None);

        var first = content.RequestTexture("bad.bin");
        Assert.NotNull(first);
        Assert.True(content.ResolveAssets());
        Assert.Equal(1, loader.LoadCalls);
        // Whoever asked for it keeps a usable reference to a placeholder.
        Assert.Equal(1, loader.Placeholders);
        Assert.Same(loader.Placeholder, content.Get(first.Value));
        Assert.Equal(first, content.RequestTexture("bad.bin"));
        Assert.Equal(new SizeU<TexturePixel>(1, 1), content.GetTextureSize(first.Value));
    }

    [Fact]
    public void LooseFilesAreFoundByCaseAndByTheirShiftJisName()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, "dx"));
        File.WriteAllText(Path.Combine(temp.Path, "dx", "mv正宗ＶＳ村正.ngs"), "movie");
        File.WriteAllText(Path.Combine(temp.Path, "dx", "Movie_01.ngs"), "case");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding gbk = Encoding.GetEncoding(936);
        using var content = new ContentManager(
            temp.Path, new RecordingTextureLoader(), mountPoints: null, gbk, NpaEncryptionScheme.None);

        // What a GBK script reads from the Shift-JIS bytes of the name.
        string garbled = gbk.GetString(Encoding.GetEncoding(932).GetBytes("dx/mv正宗ＶＳ村正.ngs"));
        Assert.NotEqual("dx/mv正宗ＶＳ村正.ngs", garbled);
        Assert.Equal("movie", Read(garbled));
        Assert.Equal("case", Read("dx/Movie_01.ngs"));
        Assert.Equal("case", Read("dx/movie_01.NGS"));
        Assert.Null(content.TryOpenStream("dx/missing.ngs"));
        Assert.Null(content.TryOpenStream("nowhere/missing.ngs"));

        string Read(string path)
        {
            using Stream? stream = content.TryOpenStream(path);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    private sealed class RecordingTextureLoader : TextureLoader
    {
        public int LoadCalls;
        public int LoadThreadId;
        public int SizeThreadId;
        public bool FailOnLoad;
        public int Placeholders;
        // Textures cannot be subclassed outside Veldrid; this one needs no device.
        public readonly Texture Placeholder = (Texture)Activator.CreateInstance(
            typeof(Texture).Assembly.GetType("Veldrid.MTL.MTLPlaceholderTexture", throwOnError: true)!,
            PixelFormat.R8_G8_B8_A8_UNorm)!;

        public override Texture CreatePlaceholder(bool staging)
        {
            Placeholders++;
            return Placeholder;
        }

        public RecordingTextureLoader() : base()
        {
        }

        public override SizeU<TexturePixel> GetTextureSize(Stream stream)
        {
            SizeThreadId = Environment.CurrentManagedThreadId;
            return new SizeU<TexturePixel>(1, 1);
        }

        protected override Texture LoadStaging(Stream stream) => throw new NotSupportedException();


        public override Texture LoadTexture(Stream stream, bool staging)
        {
            LoadCalls++;
            LoadThreadId = Environment.CurrentManagedThreadId;
            stream.Dispose();
            if (FailOnLoad)
            {
                throw new InvalidDataException("decode failed");
            }
            return null!;
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "n2content-tests-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
