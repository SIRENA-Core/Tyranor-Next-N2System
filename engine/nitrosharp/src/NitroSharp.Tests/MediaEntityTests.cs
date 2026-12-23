using System;
using System.IO;
using System.IO.Pipelines;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.Media.NullAudio;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// Media entities own a decoder, a rented audio source and a file handle. These
/// tests keep that contract honest without needing a real device: script waits
/// must end, and destroying an entity must release everything it holds.
/// </summary>
public sealed class MediaEntityTests
{
    [Fact]
    public void WaitPlayReturnsImmediatelyWhenNothingMatches()
    {
        World world = CreateWorld(out Thread thread);
        world.BeginFrame();

        // A query that matches no entity must not park the thread.
        Assert.True(Thread.IsMediaIdle(world, EntityQuery.Parse("Missing")));

        thread.Wait(Thread.WaitOperation.MediaCompleted(
            EntityQuery.Parse("Missing"),
            TimeSpan.FromSeconds(1)));
        Assert.NotNull(thread.PendingWait);
        Assert.Equal(Thread.WaitCondition.MediaCompleted, thread.PendingWait!.Value.Condition);
    }

    [Fact]
    public void MediaIdleReportsOnlyWhileStreamIsPlaying()
    {
        World world = CreateWorld(out Thread thread);
        var pipe = new Pipe();
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        source.Play(pipe.Reader);
        world.AddEntity(new FakeMediaEntity("sound", thread, source));
        world.BeginFrame();

        EntityQuery query = EntityQuery.Parse("sound");
        Assert.False(Thread.IsMediaIdle(world, query));

        source.Stop();
        Assert.True(Thread.IsMediaIdle(world, query));
    }

    [Fact]
    public void LoopingMediaIsNotWaitedFor()
    {
        World world = CreateWorld(out Thread thread);
        var pipe = new Pipe();
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        source.Play(pipe.Reader);
        world.AddEntity(new FakeMediaEntity("bgm", thread, source) { IsLooping = true });
        world.BeginFrame();

        // A looping BGM never ends; scripts fade it out and then WaitPlay on it.
        Assert.True(Thread.IsMediaIdle(world, EntityQuery.Parse("bgm")));
        source.Stop();
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void SystemVolumeAndKindSwitchMultiplyWithoutChangingLogicalVolume()
    {
        // The config screen stores 0..1000 in #SYSTEM_sound_volume_*, and
        // #SYSTEM_sound_bgm/se/voice disables a kind outright. Neither may
        // overwrite the logical value that a fade animates.
        Assert.Equal(0.5f, Sound.ComputeGain(1.0f, 0.5f, kindEnabled: true), precision: 3);
        Assert.Equal(0.25f, Sound.ComputeGain(0.5f, 0.5f, kindEnabled: true), precision: 3);
        Assert.Equal(0.0f, Sound.ComputeGain(0.5f, 1.0f, kindEnabled: false), precision: 3);
        Assert.Equal(1.0f, Sound.ComputeGain(5.0f, 1.0f, kindEnabled: true), precision: 3);
        Assert.Equal(0.0f, Sound.ComputeGain(1.0f, -1.0f, kindEnabled: true), precision: 3);
    }

    [Fact]
    public void VolumeAnimationRampsTowardItsTarget()
    {
        var target = new FakeVolumeTarget { Volume = 1.0f };
        var animation = new VolumeAnimation(target, 1.0f, 0.0f, TimeSpan.FromMilliseconds(100), NsEaseFunction.Linear);

        // The first Update only initializes the animation clock.
        animation.Update(50.0f);
        Assert.Equal(1.0f, target.Volume, precision: 3);

        animation.Update(50.0f);
        Assert.InRange(target.Volume, 0.0f, 1.0f);
        Assert.True(target.Volume < 1.0f, $"volume should have started ramping down, was {target.Volume}");

        for (int i = 0; i < 20; i++) { animation.Update(50.0f); }
        Assert.Equal(0.0f, target.Volume, precision: 3);
        Assert.True(animation.HasCompleted);
    }

    [Fact]
    public void DestroyingAMediaEntityStopsItsStream()
    {
        World world = CreateWorld(out Thread thread);
        var pipe = new Pipe();
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        source.Play(pipe.Reader);
        var entity = new FakeMediaEntity("se", thread, source);
        world.AddEntity(entity);
        world.BeginFrame();
        Assert.True(Thread.IsMediaIdle(world, EntityQuery.Parse("se")) == false);

        world.DestroyEntity(entity);
        world.BeginFrame();
        Assert.Null(thread.TryGetChild(EntityName.Parse("se")));
        Assert.False(source.IsPlaying);
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void DisusedLockedMusicIsStoppedButKeptForTheNextScene()
    {
        World world = CreateWorld(out Thread thread);
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var music = new FakeMediaEntity("mbgm17", thread, source);
        world.AddEntity(music);
        world.BeginFrame();
        Assert.True(music.Request(NsEntityAction.Lock));
        Assert.True(music.Request(NsEntityAction.DestroyWhenIdle));

        ((Process)thread.Parent!).CollectFinishedMedia();
        world.BeginFrame();
        Assert.Same(music, thread.TryGetChild(EntityName.Parse("mbgm17")));
        Assert.False(music.DestroyWhenIdle);
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void DisusedKeepsPlayingAndIsCollectedOnlyWhenIdle()
    {
        World world = CreateWorld(out Thread thread);
        var pipe = new Pipe();
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        source.Play(pipe.Reader);
        var entity = new FakeMediaEntity("oneShot", thread, source);
        world.AddEntity(entity);
        world.BeginFrame();

        // Disused must not cut playback short.
        Assert.True(entity.Request(NsEntityAction.DestroyWhenIdle));
        Assert.True(entity.DestroyWhenIdle);
        Assert.True(source.IsPlaying);
        Assert.NotNull(thread.TryGetChild(EntityName.Parse("oneShot")));

        // A paused sound is not finished.
        source.Stop();
        var process = (Process)thread.Parent!;
        entity.IsMediaPaused = true;
        process.CollectFinishedMedia();
        world.BeginFrame();
        Assert.NotNull(thread.TryGetChild(EntityName.Parse("oneShot")));

        // Once idle, the process collects it on the next update.
        entity.IsMediaPaused = false;
        process.CollectFinishedMedia();
        world.BeginFrame();
        Assert.Null(thread.TryGetChild(EntityName.Parse("oneShot")));
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static World CreateWorld(out Thread thread)
    {
        var process = new Process(EntityName.Parse("test"), null, new NitroSharp.Text.FontSettings());
        thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        return new World(process, thread);
    }

    private sealed class FakeMediaEntity : Entity, IMediaEntity
    {
        private readonly AudioSource _source;

        public FakeMediaEntity(EntityName name, Entity? parent, AudioSource source) : base(name, parent)
        {
            _source = source;
        }

        public bool IsMediaPlaying => _source.IsPlaying;
        public bool IsLooping { get; init; }
        public bool IsMediaPaused { get; set; }
        public bool IsMediaFinished => !IsMediaPaused && !IsMediaPlaying;
        public void Stop() => _source.Stop();
        public void SuspendMedia() => _source.Pause();
        public void ResumeMedia() => _source.Resume();

        public override void Dispose() => _source.Stop();
    }

    private sealed class FakeVolumeTarget : IVolumeTarget
    {
        public float Volume { get; set; }
    }

    private static void WriteSilentWav(string path)
    {
        const int sampleRate = 44100;
        const int channels = 2;
        const int frames = 4410; // 100 ms
        int dataSize = frames * channels * 2;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataSize);
        writer.Write(new byte[dataSize]);
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "n2media-" + Guid.NewGuid().ToString("N"));

        public TempDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { }
        }
    }
}
