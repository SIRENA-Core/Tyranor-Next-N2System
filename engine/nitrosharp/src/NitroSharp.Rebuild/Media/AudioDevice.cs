using System;
using System.Threading.Tasks;
using NitroSharp.Media.NullAudio;
using NitroSharp.Media.OpenAL;
using NitroSharp.Media.XAudio2;
using ZeroLog;

namespace NitroSharp.Media;

internal abstract class AudioDevice(in AudioParameters audioParameters) : IAsyncDisposable
{
    public const int BitDepth = 16;

    public AudioParameters AudioParameters { get; } = audioParameters;
    public abstract AudioBackend Backend { get; }

    public abstract AudioSource CreateAudioSource(
        int bufferSize = 16 * 1024,
        int bufferCount = 16
    );

    public abstract ValueTask DisposeAsync();

    /// <summary>
    /// Stops output while the app is in the background. Backends without a
    /// device-wide pause pause their playing sources instead.
    /// </summary>
    public virtual void Suspend()
    {
    }

    /// <summary>Restores only what was playing before <see cref="Suspend"/>.</summary>
    public virtual void Resume()
    {
    }

    public static AudioBackend GetPlatformDefaultBackend()
    {
        if (OperatingSystem.IsWindows())
        {
            return AudioBackend.XAudio2;
        }

        // Android ships OpenAL Soft as libn2system_openal.so; other Unix hosts
        // use the system OpenAL. Either way Create() falls back to Null when the
        // device cannot be opened.
        return AudioBackend.OpenAL;
    }

    public static bool IsBackendAvailable(AudioBackend backend)
    {
        if (backend == AudioBackend.XAudio2)
        {
            return OperatingSystem.IsWindows();
        }

        return true;
    }

    public static AudioDevice Create(
        AudioBackend backend,
        in AudioParameters audioParameters,
        Log? log = null)
    {
        switch (backend)
        {
            case AudioBackend.Null:
                return new NullAudioDevice(in audioParameters);
            case AudioBackend.XAudio2:
                return new XAudio2AudioDevice(in audioParameters);
            case AudioBackend.OpenAL:
            {
                if (OpenALAudioDevice.TryCreate(in audioParameters, log) is { } openAl)
                {
                    return openAl;
                }

                log?.Warn("Audio backend 'OpenAL' unavailable; falling back to Null (no sound).");
                return new NullAudioDevice(in audioParameters);
            }
            default:
                throw new NotImplementedException($"Backend '{backend}' is not implemented");
        }
    }
}

public enum AudioBackend
{
    Null,
    XAudio2,
    OpenAL
}

public readonly record struct AudioParameters(ChannelLayout ChannelLayout, uint SampleRate)
{
    public static readonly AudioParameters Default = new(ChannelLayout.Stereo, 44100);

    public int ChannelCount => ChannelLayout == ChannelLayout.Mono ? 1 : 2;
}

public enum ChannelLayout
{
    Mono,
    Stereo
}
