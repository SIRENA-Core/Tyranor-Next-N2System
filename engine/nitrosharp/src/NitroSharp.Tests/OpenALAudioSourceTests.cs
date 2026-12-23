using System;
using System.IO.Pipelines;
using System.Threading.Tasks;
using System.Linq;
using NitroSharp.Media;
using NitroSharp.Media.NullAudio;
using NitroSharp.Media.OpenAL;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// Streaming, timing and volume behaviour of the OpenAL source, exercised
/// through a fake API so no audio device is needed.
/// </summary>
public sealed class OpenALAudioSourceTests
{
    private const int SampleRate = 1000;
    private const int Channels = 2;
    private const int FrameBytes = 2 * Channels;

    [Fact]
    public async Task PlaybackContinuesUntilTheSourceActuallyDrains()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: FrameBytes * 10, bufferCount: 2);
        uint handle = api.SourceHandles.First();
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        // Push a short effect that fits in one buffer, then finish the stream.
        await pipe.Writer.WriteAsync(new byte[FrameBytes * 10]);
        await pipe.Writer.CompleteAsync();

        // The producer is done, but the queued buffer is still audible.
        await Task.Delay(120);
        Assert.True(source.IsPlaying, "playback must not end while buffers are still queued");
        Assert.True(api.QueuedOf(handle) > 0);

        api.CompleteAllBuffers(handle);
        for (int i = 0; i < 100 && source.IsPlaying; i++) { await Task.Delay(10); }
        Assert.False(source.IsPlaying);
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task AnEffectLeavesWithTheSoundThatHadIt()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: FrameBytes, bufferCount: 1);
        uint handle = api.SourceHandles.First();

        source.Effect = AudioEffect.TryCreate("SEWERPIPE", []);
        (uint slot, float dry) = api.EffectOf(handle);
        Assert.Equal((AudioEffectKind.Reverb, 1.0f), (api.EffectSlots[slot].Kind, dry));

        source.Effect = AudioEffect.TryCreate("Echo", [60, 70, 170, 170]);
        (slot, dry) = api.EffectOf(handle);
        Assert.Equal(0.4f, dry, precision: 3);
        Assert.Equal(slot, Assert.Single(api.EffectSlots).Key);

        source.ResetForReuse();
        Assert.Equal((0u, 1.0f), api.EffectOf(handle));
        Assert.Empty(api.EffectSlots);

        source.Effect = AudioEffect.TryCreate("Chorus", [100, 100, 0, 10]);
        await source.DisposeAsync();
        Assert.Empty(api.EffectSlots);
    }

    [Fact]
    public void EffectsOnlyExistUnderTheirDirectSoundNames()
    {
        Assert.Null(AudioEffect.TryCreate("NOSUCHROOM", []));
        Assert.Equal(-1363, AudioEffect.TryCreate("parkinglot", [])!.Room.Reflections);
        AudioEffect echo = AudioEffect.TryCreate("Echo", [160, 70])!;
        Assert.Equal([100, 70, 500, 500], echo.Parameters);
        Assert.Equal(1.0f, OpenALEffects.Gain(0, 1.0f));
        Assert.Equal(0.1f, OpenALEffects.Gain(-2000, 1.0f), precision: 4);
        Assert.Equal((0.17f, 0.0f), OpenALEffects.EchoDelays(170, 170));
        Assert.Equal((0.207f, 0.404f), OpenALEffects.EchoDelays(2000, 500 + 2000));
    }

    [Fact]
    public async Task ElapsedTimeUsesRealFramesAndSampleOffset()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: FrameBytes * 100, bufferCount: 4);
        uint handle = api.SourceHandles.First();
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        // 250 frames in one buffer: elapsed must reflect 250, not the nominal size.
        await pipe.Writer.WriteAsync(new byte[FrameBytes * 250]);
        await Task.Delay(80);
        Assert.Equal(0.0, source.SecondsElapsed, precision: 3);

        api.SetSampleOffset(handle, 100);
        Assert.Equal(0.1, source.SecondsElapsed, precision: 3);

        api.CompleteOneBuffer(handle);
        api.SetSampleOffset(handle, 0);
        await Task.Delay(80);
        Assert.Equal(0.25, source.SecondsElapsed, precision: 3);

        source.Stop();
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task PartialBuffersDoNotInflateElapsedTime()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: FrameBytes * 100, bufferCount: 4);
        uint handle = api.SourceHandles.First();
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        // Three short writes of 10 frames each.
        for (int i = 0; i < 3; i++)
        {
            await pipe.Writer.WriteAsync(new byte[FrameBytes * 10]);
            await Task.Delay(40);
        }

        api.CompleteAllBuffers(handle);
        for (int i = 0; i < 100 && source.IsPlaying; i++) { await Task.Delay(10); }

        Assert.Equal(0.03, source.SecondsElapsed, precision: 3);
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task UnderrunRestartsPlaybackSoTheTailIsHeard()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: FrameBytes * 50, bufferCount: 2);
        uint handle = api.SourceHandles.First();
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        await pipe.Writer.WriteAsync(new byte[FrameBytes * 50]);
        await Task.Delay(80);
        Assert.Equal((int)OpenALSourceState.Playing, api.StateOf(handle));

        // Simulate the device underrunning while a buffer is still queued.
        api.Stop(handle);
        bool restarted = false;
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(10);
            if (api.StateOf(handle) == (int)OpenALSourceState.Playing) { restarted = true; break; }
        }
        Assert.True(restarted, "playback must restart so the queued tail is still heard");

        source.Stop();
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void VolumeKeepsLogicalAndSystemPartsSeparate()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, SampleRate, Channels, bufferSize: 1024, bufferCount: 2);
        uint handle = api.SourceHandles.First();

        source.Volume = 1.0f;
        Assert.Equal(1.0f, api.GainOf(handle), precision: 3);

        source.SystemVolume = 0.7f;
        Assert.Equal(0.7f, api.GainOf(handle), precision: 3);

        // A fade from the logical volume must not start from the scaled gain.
        Assert.Equal(1.0f, source.Volume, precision: 3);
        source.Volume = 0.5f;
        Assert.Equal(0.35f, api.GainOf(handle), precision: 3);

        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task DeviceSuspendOnlyResumesWhatWasPlaying()
    {
        var api = new FakeOpenALApi();
        var device = CreateDevice(api);
        var playing = (OpenALAudioSource)device.CreateAudioSource(1024, 2);
        var paused = (OpenALAudioSource)device.CreateAudioSource(1024, 2);
        var pipe = new Pipe();
        playing.Play(pipe.Reader);
        await Task.Delay(30);

        device.Suspend();
        Assert.True(playing.SuspendForDevice());
        device.Resume();

        // The source that was never started must not begin playing on resume.
        Assert.False(paused.IsPlaying);
        playing.Stop();
        await device.DisposeAsync();
    }

    [Fact]
    public void DevicePauseExtensionIsPreferredWhenAvailable()
    {
        var api = new FakeOpenALApi { DevicePauseSupported = true };
        var device = CreateDevice(api);

        device.Suspend();
        Assert.Equal(1, api.DevicePauses);
        device.Resume();
        Assert.Equal(1, api.DeviceResumes);

        device.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static OpenALAudioDevice CreateDevice(FakeOpenALApi api)
        => new(AudioParameters.Default, api, log: null);

    [Fact]
    public void NullBackendIgnoresDeviceSuspend()
    {
        var device = new NullAudioDevice(AudioParameters.Default);
        device.Suspend();
        device.Resume();
        device.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
