using System;
using System.IO;
using System.Threading.Tasks;
using NitroSharp.Media.OpenAL;
using NitroSharp.NsScript;

namespace NitroSharp.Media;

/// <summary>
/// A script-created audio entity. The stream owns the decoder, the rented
/// source and the file handle; everything is released in Dispose.
///
/// Two volumes are kept apart on purpose:
/// <list type="bullet">
/// <item><c>Volume</c> is the logical script value (0..1) that SetVolume ramps.</item>
/// <item><c>SystemVolume</c> is the config-screen slider for this audio kind.</item>
/// </list>
/// The device gain is the product of both, recomputed every frame so a slider
/// change affects sounds that are already playing.
/// </summary>
internal sealed class Sound : Entity, IVolumeTarget, IMediaEntity
{
    private readonly AudioContext _audioContext;
    private readonly Func<Stream?> _openStream;
    private PooledAudioSource _audioSource;
    private VolumeAnimation? _volumeAnimation;
    private bool _playbackStarted;
    private bool _disposed;
    private bool _suspended;
    private bool _scriptPaused;

    public Sound(
        EntityName name,
        Entity? parent,
        NsAudioKind kind,
        Stream stream,
        AudioContext audioContext,
        ZeroLog.Log log)
        : this(name, parent, kind, () => stream, audioContext, log)
    {
    }

    /// <summary>
    /// <paramref name="openStream"/> is used again when the script replays the
    /// entity, so a finished stream can be rebuilt from the beginning.
    /// </summary>
    public Sound(
        EntityName name,
        Entity? parent,
        NsAudioKind kind,
        Func<Stream?> openStream,
        AudioContext audioContext,
        ZeroLog.Log log)
        : base(name, parent)
    {
        Kind = kind;
        _audioContext = audioContext;
        _openStream = openStream;
        _audioSource = audioContext.RentAudioSource();
        try
        {
            Stream = OpenStream(_audioSource);
        }
        catch
        {
            _audioSource.Dispose();
            throw;
        }

        Log = log;
        Volume = 1.0f;
    }

    private MediaStream OpenStream(PooledAudioSource source)
    {
        Stream? stream = _openStream();
        if (stream is null)
        {
            throw new InvalidOperationException("Audio stream is no longer available.");
        }

        return new MediaStream(
            stream,
            graphicsDevice: null,
            source.Value,
            _audioContext.Device.AudioParameters);
    }

    public NsAudioKind Kind { get; }
    public MediaStream Stream { get; private set; }
    public ZeroLog.Log Log { get; }

    public ReadOnlySpan<short> CurrentBuffer => _audioSource.Value.GetCurrentBuffer();

    public bool IsMediaPlaying => Stream.IsPlaying;

    /// <summary>
    /// Set by the Disused action: the entity is collected once playback ends.
    /// </summary>
    public bool DestroyWhenIdle { get; private set; }

    /// <summary>Logical script volume, 0..1. This is what fades animate.</summary>
    public float Volume
    {
        get => _audioSource.Value.Volume;
        set
        {
            _audioSource.Value.Volume = Math.Clamp(value, 0.0f, 1.0f);
            ApplyGain();
        }
    }

    /// <summary>
    /// Config-screen volume for this audio kind (0..1). The script stores it as
    /// #SYSTEM_sound_volume_bgm/se/voice in 0..1000.
    /// </summary>
    public float SystemVolume { get; private set; } = 1.0f;

    /// <summary>False when #SYSTEM_sound_bgm/se/voice disables this kind.</summary>
    public bool KindEnabled { get; private set; } = true;

    public float Gain
        => _audioSource.Value is OpenALAudioSource openAl
            ? openAl.Gain
            : _audioSource.Value.Volume;

    public void SetSystemVolume(float volume, bool enabled)
    {
        SystemVolume = Math.Clamp(volume, 0.0f, 1.0f);
        KindEnabled = enabled;
        ApplyGain();
    }

    /// <summary>
    /// Device gain for a logical volume, system volume and kind switch. Kept
    /// static so the mix rules can be tested without a decoder.
    /// </summary>
    internal static float ComputeGain(float logicalVolume, float systemVolume, bool kindEnabled)
        => kindEnabled
            ? Math.Clamp(logicalVolume, 0.0f, 1.0f) * Math.Clamp(systemVolume, 0.0f, 1.0f)
            : 0.0f;

    private void ApplyGain()
    {
        if (_audioSource.Value is OpenALAudioSource openAl)
        {
            // OpenAL keeps the logical and system volumes apart internally so a
            // fade always starts from the script value.
            openAl.Volume = Volume;
            openAl.SystemVolume = KindEnabled ? SystemVolume : 0.0f;
        }
        else
        {
            // Backends without the split only get the product.
            _audioSource.Value.Volume = ComputeGain(Volume, SystemVolume, KindEnabled);
        }
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        _volumeAnimation?.Update(ctx.DeltaTime);
        if (_volumeAnimation is { HasCompleted: true })
        {
            _volumeAnimation = null;
        }

        ApplyGain();
    }

    /// <summary>
    /// Starts playback, or restarts it from the beginning when the stream has
    /// already been played or stopped. The scripts do both (config voice test
    /// stops then plays the same entity, the sound library replays BGM).
    /// </summary>
    public void Play()
    {
        if (!_playbackStarted)
        {
            _playbackStarted = true;
            Stream.Start();
            return;
        }

        if (Stream.HasEnded)
        {
            // Rebuild the pipeline: a finished stream cannot be restarted, and
            // the script does replay the same entity (config voice test, sound
            // library BGM, button sounds after Stop).
            Restart();
            return;
        }

        Stream.Resume();
    }

    private void Restart()
    {
        MediaStream previous = Stream;
        previous.Dispose();

        // Rebuild only after the old decoder stopped touching the shared
        // source; ContinueWith runs synchronously when it is already done.
        previous.DisposalTask.ContinueWith(
            _ => RestartCore(),
            TaskContinuationOptions.ExecuteSynchronously);
    }

    private void RestartCore()
    {
        if (_disposed) { return; }
        try
        {
            Stream = OpenStream(_audioSource);
            Stream.Start();
        }
        catch (Exception e)
        {
            Log.Warn($"Cannot replay '{Kind}' audio: {e.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// Seeks the stream. MediaStream has no seek API, so the closest behaviour
    /// is to restart from the beginning when the target is near zero; other
    /// positions are ignored and reported.
    /// </summary>
    public void Seek(TimeSpan position)
    {
        if (position <= TimeSpan.FromMilliseconds(1))
        {
            if (_playbackStarted && Stream.HasEnded) { Play(); }
            return;
        }

        Log.Warn($"Seek to {position.TotalMilliseconds} ms is not supported; ignored.");
    }

    public void Stop()
    {
        _scriptPaused = false;
        Stream.Stop();
    }

    public void Pause()
    {
        _scriptPaused = true;
        Stream.Pause();
    }

    public void Resume()
    {
        _scriptPaused = false;
        Stream.Resume();
    }

    /// <summary>
    /// Pauses decoding for a backgrounded app. A sound the script paused itself
    /// stays paused, and resume only restores what suspend paused.
    /// </summary>
    public void SuspendMedia()
    {
        if (_suspended || !Stream.IsPlaying || _scriptPaused) { return; }
        _suspended = true;
        Stream.Pause();
    }

    public void ResumeMedia()
    {
        if (!_suspended) { return; }
        _suspended = false;
        if (!_scriptPaused) { Stream.Resume(); }
    }

    /// <summary>Playback rate; 1.0 is the original speed (SetFrequency / 1000).</summary>
    public float PlaybackRate
    {
        get => _audioSource.Value.PlaybackRate;
        set => _audioSource.Value.PlaybackRate = value;
    }

    /// <summary>Stereo pan, -1 left .. 1 right (SetPan / 1000).</summary>
    public float Pan
    {
        get => _audioSource.Value.Pan;
        set => _audioSource.Value.Pan = value;
    }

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
                // The game uses Disused to let a one-shot sound finish and then
                // be collected; it must not cut playback short.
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

        // The decoder finishes asynchronously and its teardown stops the
        // source. Returning it to the pool before that would let the next voice
        // rent the same source and be silenced by the late Stop.
        Task disposal = Stream.DisposalTask;
        if (disposal.IsCompleted)
        {
            _audioSource.Dispose();
            return;
        }

        disposal.ContinueWith(
            _ => _audioSource.Dispose(),
            TaskContinuationOptions.ExecuteSynchronously);
    }
}
