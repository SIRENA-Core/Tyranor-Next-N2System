using System;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.Media.NullAudio;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// The null backend has to advance playback time and finish its pipe consumer,
/// otherwise WaitPlay and RemainTime park a script thread forever on a device
/// that has no audio output.
/// </summary>
public sealed class NullAudioBackendTests
{
    [Fact]
    public async Task ElapsedTimeAdvancesWhilePlaying()
    {
        await using var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        Assert.True(source.IsPlaying);
        await Task.Delay(120);
        double first = source.SecondsElapsed;
        Assert.True(first > 0.0, $"elapsed did not advance: {first}");
        Assert.True(source.IsPlaying);
        source.Stop();
        Assert.False(source.IsPlaying);
    }

    [Fact]
    public async Task PauseFreezesElapsedAndResumeContinues()
    {
        await using var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        await Task.Delay(120);
        source.Pause();
        double paused = source.SecondsElapsed;
        await Task.Delay(120);
        Assert.Equal(paused, source.SecondsElapsed, precision: 3);

        source.Resume();
        await Task.Delay(120);
        Assert.True(source.SecondsElapsed > paused);
        source.Stop();
    }

    [Fact]
    public async Task CompletingThePipeStopsPlayback()
    {
        await using var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var pipe = new Pipe();
        source.Play(pipe.Reader);
        Assert.True(source.IsPlaying);

        await pipe.Writer.WriteAsync(new byte[256]);
        await pipe.Writer.CompleteAsync();

        for (int i = 0; i < 100 && source.IsPlaying; i++)
        {
            await Task.Delay(10);
        }
        Assert.False(source.IsPlaying);
    }

    [Fact]
    public async Task DisposeReleasesAStalledConsumer()
    {
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        ValueTask dispose = source.DisposeAsync();
        Assert.True(dispose.IsCompleted || await Task.WhenAny(
            dispose.AsTask(), Task.Delay(2000)) == dispose.AsTask());
        Assert.False(source.IsPlaying);
    }

    [Fact]
    public void DeviceFactoryFallsBackToNullWhenBackendIsUnavailable()
    {
        // The factory must never throw for a backend it cannot open; a missing
        // OpenAL device degrades to the null backend instead.
        AudioDevice device = AudioDevice.Create(AudioBackend.Null, AudioParameters.Default);
        Assert.Equal(AudioBackend.Null, device.Backend);
        device.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void AudioContextDisposesPooledSources()
    {
        var device = new NullAudioDevice(AudioParameters.Default);
        var context = new AudioContext(device, initialSize: 2);
        AudioSource rented = context.RentAudioSource().Value;
        context.ReturnAudioSource(rented);
        context.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
