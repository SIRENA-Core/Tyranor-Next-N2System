using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.Media.OpenAL;
using NitroSharp.NsScript;
using Xunit;
using ZeroLog;

namespace NitroSharp.Tests;

/// <summary>
/// Real Sound and MediaStream over FFmpeg and OpenAL Soft, fed with generated
/// WAV data. Compiled only with -p:N2RealMedia=true because it needs the native
/// libraries (LD_LIBRARY_PATH); ALSOFT_DRIVERS=null keeps it silent.
/// </summary>
// One OpenAL context is current per process, so media classes must not overlap.
[Collection("RealMedia")]
public sealed class RealMediaTests : IAsyncLifetime
{
    private const int Rate = 44100;
    private AudioContext _audio = null!;

    public Task InitializeAsync()
    {
        AudioDevice device = AudioDevice.Create(AudioBackend.OpenAL, AudioParameters.Default);
        Assert.Equal(AudioBackend.OpenAL, device.Backend);
        _audio = new AudioContext(device);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _audio.DisposeAsync();

    [Theory]
    [InlineData("DEFAULT")]
    [InlineData("SEWERPIPE")]
    [InlineData("SMALLROOM")]
    [InlineData("HALLWAY")]
    [InlineData("PARKINGLOT")]
    [InlineData("MOUNTAINS")]
    [InlineData("Chorus", 100, 100, 0, 10)]
    [InlineData("Echo", 60, 70, 170, 170)]
    [InlineData("Echo", 100, 100, 1, 2000)]
    public void OpenALAcceptsTheParametersOfAnEffect(string name, params int[] parameters)
    {
        IOpenALApi api = ((OpenALAudioDevice)_audio.Device).Api;
        AudioEffect effect = AudioEffect.TryCreate(name, parameters)!;
        uint source = api.CreateSource();
        uint slot = api.CreateEffectSlot(effect);
        Assert.NotEqual(0u, slot);
        api.SetEffectSlot(source, slot, effect.DryGain);
        Assert.Equal(OpenAL.AL10.AL_NO_ERROR, OpenAL.AL10.alGetError());
        api.SetEffectSlot(source, 0, 1.0f);
        api.DeleteEffectSlot(slot);
        api.DeleteSource(source);
        Assert.Equal(OpenAL.AL10.AL_NO_ERROR, OpenAL.AL10.alGetError());
    }

    [Fact]
    public async Task ShortSoundPlaysToItsFullLength()
    {
        using Sound sound = Create(seconds: 0.3);
        var clock = Stopwatch.StartNew();
        sound.Play();
        await RunUntilIdle(sound);

        Assert.InRange(clock.Elapsed.TotalSeconds, 0.29, 0.6);
        Assert.InRange(sound.Elapsed.TotalSeconds, 0.29, 0.31);
    }

    [Fact]
    public async Task StoppedSoundReplaysFromTheStartAndNeverLooksIdle()
    {
        using Sound sound = Create(seconds: 0.4);
        sound.Play();
        await Run(sound, 0.15);
        sound.Stop();
        Assert.False(sound.IsMediaPlaying);

        sound.Play();
        // Disused and WaitPlay look at this before the next frame.
        Assert.True(sound.IsMediaPlaying);
        await RunUntilIdle(sound);
        Assert.InRange(sound.Elapsed.TotalSeconds, 0.39, 0.41);
    }

    [Fact]
    public async Task ReplayKeepsTheLoopRegion()
    {
        using Sound sound = Create(seconds: 0.5);
        var region = new LoopRegion(TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.3));
        sound.Stream.SetLoopRegion(region);
        sound.Stream.ToggleLooping(true);
        sound.Play();
        await Run(sound, 0.1);
        sound.Stop();
        sound.Play();
        await Run(sound, 1.2);

        Assert.True(sound.Stream.Looping);
        Assert.Equal(region, sound.Stream.LoopRegion);
        Assert.True(sound.IsMediaPlaying);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoopingSoundKeepsPlayingPastItsLength(bool regionPastTheEnd)
    {
        using Sound sound = Create(seconds: 0.2);
        if (regionPastTheEnd)
        {
            sound.Stream.SetLoopRegion(new LoopRegion(TimeSpan.Zero, TimeSpan.FromSeconds(999)));
        }
        sound.Stream.ToggleLooping(true);
        sound.Play();
        await Run(sound, 1.0);

        Assert.True(sound.IsMediaPlaying);
        Assert.InRange(sound.Elapsed.TotalSeconds, 0.7, 1.2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeekPlaysOnlyTheRemainder(bool whilePlaying)
    {
        using Sound sound = Create(seconds: 2.0);
        if (whilePlaying)
        {
            sound.Play();
            await Run(sound, 0.2);
        }
        sound.Seek(TimeSpan.FromSeconds(1.5));
        var clock = Stopwatch.StartNew();
        if (!whilePlaying) { sound.Play(); }
        Assert.True(sound.IsMediaPlaying);
        await RunUntilIdle(sound);

        Assert.InRange(clock.Elapsed.TotalSeconds, 0.45, 0.8);
        Assert.InRange(sound.Elapsed.TotalSeconds, 1.95, 2.05);
    }

    [Fact]
    public async Task DisposingWhileDecodingLeavesNoUnobservedException()
    {
        var unobserved = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        void Record(object? sender, UnobservedTaskExceptionEventArgs e) => unobserved.Enqueue(e.Exception);
        TaskScheduler.UnobservedTaskException += Record;
        try
        {
            for (int i = 0; i < 30; i++)
            {
                Sound sound = Create(seconds: 5.0);
                sound.Play();
                await Task.Delay(i % 10);
                Task disposal = sound.Stream.DisposalTask;
                sound.Dispose();
                await sound.Stream.DisposalTask;
                await disposal;
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        finally { TaskScheduler.UnobservedTaskException -= Record; }
        Assert.DoesNotContain(unobserved, e => e.ToString().Contains("ChannelClosedException"));
    }

    [Fact]
    public async Task StopOrDisposeDuringARebuildWins()
    {
        for (int i = 0; i < 20; i++)
        {
            using Sound sound = Create(seconds: 1.0);
            sound.Play();
            await Run(sound, 0.02);
            sound.Seek(TimeSpan.FromSeconds(0.5));
            if (i % 2 == 0)
            {
                sound.Stop();
                await Run(sound, 0.05);
                Assert.False(sound.IsMediaPlaying);
            }
            sound.Dispose();
            sound.Dispose();
        }
    }

    [Fact]
    public async Task SuspendNeverResumesAScriptPausedSound()
    {
        using Sound sound = Create(seconds: 1.0);
        sound.Play();
        await Run(sound, 0.15);
        sound.Pause();
        TimeSpan paused = sound.Elapsed;

        sound.SuspendMedia();
        sound.ResumeMedia();
        await Run(sound, 0.2);
        Assert.InRange((sound.Elapsed - paused).TotalSeconds, -0.01, 0.01);

        sound.Resume();
        sound.SuspendMedia();
        sound.ResumeMedia();
        await RunUntilIdle(sound);
        Assert.InRange(sound.Elapsed.TotalSeconds, 0.99, 1.01);
    }

    [Fact]
    public async Task FrequencyRampReachesTheTargetAndShortensPlayback()
    {
        using Sound sound = Create(seconds: 1.0);
        var clock = Stopwatch.StartNew();
        sound.Play();
        sound.AnimatePlaybackRate(2.0f, TimeSpan.FromMilliseconds(100), NsEaseFunction.Linear);
        await RunUntilIdle(sound);

        Assert.Equal(2.0f, sound.PlaybackRate, precision: 3);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.45, 0.8);
    }

    private Sound Create(double seconds)
    {
        byte[] wav = SilentWav(seconds);
        return new Sound(
            EntityName.Parse("sound"), null, default,
            () => new MemoryStream(wav, writable: false),
            _audio, LogManager.GetLogger("test"));
    }

    private static async Task Run(Sound sound, double seconds)
    {
        var clock = Stopwatch.StartNew();
        double previous = 0;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            await Task.Delay(10);
            double now = clock.Elapsed.TotalMilliseconds;
            sound.Advance((float)(now - previous));
            previous = now;
        }
    }

    private static async Task RunUntilIdle(Sound sound)
    {
        var clock = Stopwatch.StartNew();
        while (sound.IsMediaPlaying)
        {
            Assert.True(clock.Elapsed.TotalSeconds < 10, "playback never ended");
            await Run(sound, 0.01);
        }
    }

    private static byte[] SilentWav(double seconds)
    {
        int dataSize = (int)(Rate * seconds) * 4;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataSize);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(Rate);
        writer.Write(Rate * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataSize);
        writer.Write(new byte[dataSize]);
        writer.Flush();
        return stream.ToArray();
    }
}
