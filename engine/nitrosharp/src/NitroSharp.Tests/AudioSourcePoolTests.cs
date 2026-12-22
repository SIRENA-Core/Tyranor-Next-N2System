using System;
using System.IO.Pipelines;
using System.Linq;
using System.Threading.Tasks;
using NitroSharp.Media;
using NitroSharp.Media.NullAudio;
using NitroSharp.Media.OpenAL;
using NitroSharp.NsScript;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// Pool reuse and replay. A pooled audio source must not be handed to the next
/// owner while the previous stream is still winding down, otherwise the late
/// teardown silences the new voice. And a finished sound must be replayable,
/// which the scripts do rely on.
/// </summary>
public sealed class AudioSourcePoolTests
{
    [Fact]
    public async Task StaleStopDoesNotSilenceTheNextOwner()
    {
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var first = new Pipe();
        source.Play(first.Reader);
        int firstToken = source.PlayToken;
        Assert.True(source.IsPlaying);

        // The stream is disposed and its teardown runs late, after the pool has
        // already rented the source to a new voice.
        var second = new Pipe();
        source.Play(second.Reader);
        Assert.NotEqual(firstToken, source.PlayToken);
        Assert.True(source.IsPlaying);

        source.StopIfCurrent(firstToken);

        Assert.True(source.IsPlaying, "a stale stop must not silence the new playback");
        source.StopIfCurrent(source.PlayToken);
        Assert.False(source.IsPlaying);
        await source.DisposeAsync();
    }

    [Fact]
    public async Task CurrentTokenStillStops()
    {
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        var pipe = new Pipe();
        source.Play(pipe.Reader);
        source.StopIfCurrent(source.PlayToken);
        Assert.False(source.IsPlaying);
        await source.DisposeAsync();
    }

    [Fact]
    public void EveryPlayAdvancesTheToken()
    {
        var source = new NullAudioSource(sampleRate: 1000, channelCount: 2);
        int a = source.PlayToken;
        source.Play(new Pipe().Reader);
        int b = source.PlayToken;
        source.Play(new Pipe().Reader);
        int c = source.PlayToken;

        Assert.True(b > a);
        Assert.True(c > b);
        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public void OpenALSourceExposesRateAndPan()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, 44100, 2, 1024, 2);

        source.PlaybackRate = 1.5f;
        Assert.Equal(1.5f, source.PlaybackRate, precision: 3);
        Assert.Equal(1.5f, api.PitchOf(api.SourceHandles.First()), precision: 3);

        source.Pan = -0.5f;
        Assert.Equal(-0.5f, source.Pan, precision: 3);
        Assert.Equal(-0.5f, api.PositionXOf(api.SourceHandles.First()), precision: 3);

        // Values are clamped to sane ranges.
        source.PlaybackRate = 99.0f;
        Assert.Equal(4.0f, source.PlaybackRate, precision: 3);
        source.Pan = -9.0f;
        Assert.Equal(-1.0f, source.Pan, precision: 3);

        source.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task PausedSourceKeepsItsSampleOffset()
    {
        var api = new FakeOpenALApi();
        var source = new OpenALAudioSource(api, 1000, 2, 400, 4);
        uint handle = api.SourceHandles.First();
        var pipe = new Pipe();
        source.Play(pipe.Reader);

        await pipe.Writer.WriteAsync(new byte[800]);
        await Task.Delay(80);
        api.SetSampleOffset(handle, 120);
        Assert.Equal(0.12, source.SecondsElapsed, precision: 3);

        source.Pause();
        // Pausing must not rewind elapsed time to the start of the buffer.
        Assert.Equal(0.12, source.SecondsElapsed, precision: 3);

        source.Resume();
        Assert.Equal(0.12, source.SecondsElapsed, precision: 3);

        source.Stop();
        await source.DisposeAsync();
    }

    [Fact]
    public async Task ReturnedSourceIsResetForItsNextOwner()
    {
        var api = new FakeOpenALApi();
        var device = new OpenALAudioDevice(AudioParameters.Default, api, log: null);
        var context = new AudioContext(device, initialSize: 0);

        PooledAudioSource first = context.RentAudioSource();
        var source = (OpenALAudioSource)first.Value;
        source.Volume = 0.2f;
        source.SystemVolume = 0.0f;
        source.PlaybackRate = 3.0f;
        source.Pan = -1.0f;
        first.Dispose();

        PooledAudioSource second = context.RentAudioSource();
        Assert.Same(source, second.Value);
        Assert.Equal(1.0f, source.Volume, precision: 3);
        Assert.Equal(1.0f, source.SystemVolume, precision: 3);
        Assert.Equal(1.0f, source.Gain, precision: 3);
        Assert.Equal(1.0f, source.PlaybackRate, precision: 3);
        Assert.Equal(0.0f, source.Pan, precision: 3);
        second.Dispose();
        await context.DisposeAsync();
    }

    [Fact]
    public void ScalarAnimationFollowsItsDurationToTheTarget()
    {
        float value = 1.0f;
        var animation = new ScalarAnimation(
            v => value = v, 1.0f, 3.0f, TimeSpan.FromMilliseconds(100), NsEaseFunction.Linear);

        // The first Update only initializes the animation clock.
        animation.Update(50.0f);
        animation.Update(50.0f);
        Assert.InRange(value, 1.5f, 2.5f);
        Assert.False(animation.HasCompleted);

        for (int i = 0; i < 5; i++) { animation.Update(50.0f); }
        Assert.Equal(3.0f, value, precision: 3);
        Assert.True(animation.HasCompleted);
    }
}
