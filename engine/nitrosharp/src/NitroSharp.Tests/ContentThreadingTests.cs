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
        Assert.Equal(first, content.RequestTexture("bad.bin"));
        Assert.Equal(new SizeU<TexturePixel>(1, 1), content.GetTextureSize(first.Value));
    }

    private sealed class RecordingTextureLoader : TextureLoader
    {
        public int LoadCalls;
        public int LoadThreadId;
        public int SizeThreadId;
        public bool FailOnLoad;
        public int Placeholders;

        public override Texture CreatePlaceholder()
        {
            Placeholders++;
            return null!;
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
