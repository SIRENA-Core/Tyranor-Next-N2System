using System;
using System.IO;
using NitroSharp.NsScript;

namespace NitroSharp.Media;

/// <summary>
/// A script-created audio entity. The stream owns the decoder, the rented
/// source and the file handle; everything is released in Dispose.
/// </summary>
internal sealed class Sound : Entity, IVolumeTarget, IMediaEntity
{
    private readonly PooledAudioSource _audioSource;
    private VolumeAnimation? _volumeAnimation;
    private bool _playbackStarted;
    private bool _disposed;

    public Sound(
        EntityName name,
        Entity? parent,
        NsAudioKind kind,
        Stream stream,
        AudioContext audioContext,
        ZeroLog.Log log)
        : base(name, parent)
    {
        Kind = kind;
        _audioSource = audioContext.RentAudioSource();
        try
        {
            Stream = new MediaStream(
                stream,
                graphicsDevice: null,
                _audioSource.Value,
                audioContext.Device.AudioParameters);
        }
        catch
        {
            stream.Dispose();
            _audioSource.Dispose();
            throw;
        }

        Log = log;
        Volume = 1.0f;
    }

    public NsAudioKind Kind { get; }
    public MediaStream Stream { get; }
    public ZeroLog.Log Log { get; }

    public ReadOnlySpan<short> CurrentBuffer => _audioSource.Value.GetCurrentBuffer();

    public bool IsMediaPlaying => Stream.IsPlaying;

    /// <summary>
    /// Set by the Disused action: the entity is collected once playback ends.
    /// </summary>
    public bool DestroyWhenIdle { get; private set; }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        _volumeAnimation?.Update(ctx.DeltaTime);
        if (_volumeAnimation is { HasCompleted: true })
        {
            _volumeAnimation = null;
        }
    }

    public void Play()
    {
        if (_playbackStarted) { return; }
        _playbackStarted = true;
        Stream.Start();
    }

    public void Stop() => Stream.Stop();

    public void Pause() => Stream.Pause();

    public void Resume() => Stream.Resume();

    public float Volume
    {
        get => _audioSource.Value.Volume;
        set => _audioSource.Value.Volume = ScaleVolume(Kind, value);
    }

    /// <summary>
    /// Applies the per-kind mix multiplier and clamps to the AL gain range.
    /// </summary>
    internal static float ScaleVolume(NsAudioKind kind, float volume)
        => Math.Clamp(volume * GetVolumeMultiplier(kind), 0.0f, 1.0f);

    private static float GetVolumeMultiplier(NsAudioKind kind) => kind switch
    {
        NsAudioKind.BackgroundMusic => 0.7f,
        NsAudioKind.SoundEffect => 1.0f,
        NsAudioKind.Voice => 0.9f,
        _ => 1.0f
    };

    public void AnimateVolume(float target, TimeSpan duration)
    {
        float clamped = Math.Clamp(target, 0.0f, 1.0f);
        if (duration > TimeSpan.Zero)
        {
            _volumeAnimation = new VolumeAnimation(this, Volume, clamped, duration, NsEaseFunction.Linear);
        }
        else
        {
            _volumeAnimation = null;
            Volume = clamped;
        }
    }

    public override bool Request(NsEntityAction action)
    {
        if (base.Request(action)) { return true; }
        switch (action)
        {
            case NsEntityAction.Play:
                Play();
                return true;
            case NsEntityAction.Stop:
                Stop();
                return true;
            case NsEntityAction.Pause:
            case NsEntityAction.Suspend:
                Pause();
                return true;
            case NsEntityAction.Resume:
                Resume();
                return true;
            case NsEntityAction.DestroyWhenIdle:
                // The game uses Disused to let a one-shot sound/video finish and
                // then be collected; it must not cut playback short.
                DestroyWhenIdle = true;
                return true;
            default:
                return false;
        }
    }

    public override void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Stream.Dispose();
        _audioSource.Dispose();
    }
}
