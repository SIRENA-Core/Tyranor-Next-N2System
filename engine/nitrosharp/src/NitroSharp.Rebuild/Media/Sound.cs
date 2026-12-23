using System;
using System.IO;
using System.Threading.Tasks;
using NitroSharp.Media.OpenAL;
using NitroSharp.NsScript;
using NitroSharp.Saving;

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
internal sealed class Sound : Entity, IVolumeTarget, IMediaEntity, ISaveableEntity
{
    public const string EntityKind = "sound";

    /// <summary>The file in the game data; a sound without one is not saved.</summary>
    public string? SourcePath { get; init; }

    // Where the ramps are heading: a save keeps the end of a fade, not a value in the middle of it.
    private float _targetVolume = 1.0f;
    private float _targetRate = 1.0f;
    private float _targetPan;
    // Loaded from a save: starts on the first frame of the restored world.
    private bool _playPending;

    private readonly AudioContext _audioContext;
    private readonly Func<Stream?> _openStream;
    private PooledAudioSource _audioSource;
    private VolumeAnimation? _volumeAnimation;
    private ScalarAnimation? _rateAnimation;
    private ScalarAnimation? _panAnimation;
    private float _playbackRate = 1.0f;
    private float _pan;
    private AudioEffect? _effect;
    // Where the next start begins; set by SetStream.
    private TimeSpan _startAt;
    // The old stream is being torn down and the new one is not running yet.
    private bool _restartPending;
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

    /// <summary>A rebuild in progress counts as playing: the sound must neither
    /// be collected as Disused nor release a WaitPlay.</summary>
    public bool IsMediaPlaying => _playPending || _restartPending || Stream.IsPlaying;

    public bool IsMediaFinished
        => !(_scriptPaused && _playbackStarted)
            && (!IsMediaPlaying || (Stream.Looping && _volumeAnimation is null && _targetVolume <= 0));

    public bool IsLooping => Stream.Looping;

    public TimeSpan Elapsed => _restartPending ? _startAt : Stream.Elapsed;

    /// <summary>
    /// A one-shot that is still playing, or a fade, keeps WaitAction and Disused
    /// waiting. Disused must not cut playback short.
    /// </summary>
    public override bool IsBusy
        => _volumeAnimation is not null || (IsMediaPlaying && !Stream.Looping);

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
        Advance(ctx.DeltaTime);
    }

    /// <summary>
    /// One frame of upkeep on the engine thread: finishes a pending rebuild and
    /// runs the volume, speed and position ramps.
    /// </summary>
    internal void Advance(float milliseconds)
    {
        if (_disposed) { return; }
        CompleteRestart();
        if (_playPending)
        {
            _playPending = false;
            bool paused = _scriptPaused;
            Play();
            if (paused) { Pause(); }
        }

        _volumeAnimation?.Update(milliseconds);
        if (_volumeAnimation is { HasCompleted: true }) { _volumeAnimation = null; }
        _rateAnimation?.Update(milliseconds);
        if (_rateAnimation is { HasCompleted: true }) { _rateAnimation = null; }
        _panAnimation?.Update(milliseconds);
        if (_panAnimation is { HasCompleted: true }) { _panAnimation = null; }

        ApplyGain();
    }

    /// <summary>
    /// Starts playback, or restarts it from the beginning when the stream has
    /// already been played or stopped. The scripts do both (config voice test
    /// stops then plays the same entity, the sound library replays BGM).
    /// </summary>
    public void Play()
    {
        _scriptPaused = false;
        if (_restartPending) { return; }

        if (!_playbackStarted)
        {
            _playbackStarted = true;
            Stream.Start(_startAt);
            _startAt = TimeSpan.Zero;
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

    /// <summary>
    /// Disposes the current stream and starts a new one once its decoder has
    /// stopped: at once when it already has, otherwise from a later frame.
    /// </summary>
    private void Restart()
    {
        _restartPending = true;
        Stream.Dispose();
        CompleteRestart();
    }

    // Only ever called on the engine thread, so it cannot race Dispose.
    private void CompleteRestart()
    {
        if (!_restartPending || !Stream.DisposalTask.IsCompleted) { return; }
        _restartPending = false;

        MediaStream previous = Stream;
        TimeSpan startAt = _startAt;
        _startAt = TimeSpan.Zero;
        try
        {
            MediaStream next = OpenStream(_audioSource);
            next.ToggleLooping(previous.Looping);
            if (previous.LoopRegion is { } region) { next.SetLoopRegion(region); }
            Stream = next;
            next.Start(startAt);
            if (_scriptPaused || _suspended) { next.Pause(); }
        }
        catch (Exception e)
        {
            Log.Warn($"Cannot replay '{Kind}' audio: {e.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// SetStream: moves playback to <paramref name="position"/>. A playing sound
    /// is rebuilt there, so that audio already queued from the old position is
    /// dropped; otherwise the next Play starts from it.
    /// </summary>
    public void Seek(TimeSpan position)
    {
        if (position < TimeSpan.Zero
            || (Stream.Duration > TimeSpan.Zero && position >= Stream.Duration))
        {
            Log.Warn($"Seek to {position.TotalMilliseconds} ms is out of range; ignored.");
            return;
        }

        _startAt = position;
        if (_playbackStarted && !_restartPending && !Stream.HasEnded)
        {
            Restart();
        }
    }

    public void Stop()
    {
        _scriptPaused = false;
        _playPending = false;
        _restartPending = false;
        _startAt = TimeSpan.Zero;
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
        if (_suspended || !IsMediaPlaying || _scriptPaused) { return; }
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
        get => _playbackRate;
        set
        {
            _playbackRate = Math.Clamp(value, 0.1f, 4.0f);
            _audioSource.Value.PlaybackRate = _playbackRate;
        }
    }

    /// <summary>Stereo pan, -1 left .. 1 right (SetPan / 1000).</summary>
    public float Pan
    {
        get => _pan;
        set
        {
            _pan = Math.Clamp(value, -1.0f, 1.0f);
            _audioSource.Value.Pan = _pan;
        }
    }

    /// <summary>SoundEffect: stays on the sound across replays.</summary>
    public AudioEffect? Effect
    {
        get => _effect;
        set
        {
            _effect = value;
            _audioSource.Value.Effect = value;
        }
    }

    public void AnimatePlaybackRate(float target, TimeSpan duration, NsEaseFunction easeFunction)
    {
        _targetRate = target;
        _rateAnimation = null;
        if (duration > TimeSpan.Zero)
        {
            _rateAnimation = new ScalarAnimation(
                value => PlaybackRate = value, PlaybackRate, target, duration, easeFunction);
        }
        else
        {
            PlaybackRate = target;
        }
    }

    public void AnimatePan(float target, TimeSpan duration, NsEaseFunction easeFunction)
    {
        _targetPan = target;
        _panAnimation = null;
        if (duration > TimeSpan.Zero)
        {
            _panAnimation = new ScalarAnimation(
                value => Pan = value, Pan, target, duration, easeFunction);
        }
        else
        {
            Pan = target;
        }
    }

    public void AnimateVolume(float target, TimeSpan duration)
    {
        float clamped = Math.Clamp(target, 0.0f, 1.0f);
        _targetVolume = clamped;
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

    string ISaveableEntity.SaveKind => EntityKind;

    void ISaveableEntity.Save(BinaryWriter writer)
    {
        // Music and looping ambience go on after a load; a one-shot or a voice is not replayed,
        // and neither is a loop that was fading out to be destroyed.
        bool resume = (IsMediaPlaying || (_scriptPaused && _playbackStarted))
            && (Kind == NsAudioKind.BackgroundMusic || Stream.Looping)
            && !(DestroyWhenIdle && _targetVolume <= 0);
        writer.Write(SourcePath ?? string.Empty);
        writer.Write((int)Kind);
        writer.Write(_targetVolume);
        writer.Write(_targetRate);
        writer.Write(_targetPan);
        writer.Write(Stream.Looping);
        writer.Write(Stream.LoopRegion is not null);
        if (Stream.LoopRegion is { } region)
        {
            writer.Write(region.Start.Ticks);
            writer.Write(region.End.Ticks);
        }
        writer.Write(resume);
        writer.Write(_scriptPaused);
        int[] parameters = _effect?.Parameters ?? [];
        writer.Write(_effect?.Name ?? string.Empty);
        writer.Write((byte)parameters.Length);
        foreach (int parameter in parameters) { writer.Write(parameter); }
    }

    /// <summary>Rebuilds a saved sound; a blank placeholder when its file cannot be opened.</summary>
    public static Entity Load(
        EntityName name, Entity parent, BinaryReader reader,
        AudioContext audioContext, Func<string, Stream?> open, ZeroLog.Log log)
    {
        string path = reader.ReadString();
        var kind = (NsAudioKind)reader.ReadInt32();
        float volume = reader.ReadSingle(), rate = reader.ReadSingle(), pan = reader.ReadSingle();
        bool looping = reader.ReadBoolean();
        LoopRegion? region = reader.ReadBoolean()
            ? new LoopRegion(TimeSpan.FromTicks(reader.ReadInt64()), TimeSpan.FromTicks(reader.ReadInt64()))
            : null;
        bool resume = reader.ReadBoolean(), paused = reader.ReadBoolean();
        AudioEffect? effect = null;
        // Saves made before SoundEffect existed end here.
        if (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            string effectName = reader.ReadString();
            var parameters = new int[reader.ReadByte()];
            for (int i = 0; i < parameters.Length; i++) { parameters[i] = reader.ReadInt32(); }
            effect = AudioEffect.TryCreate(effectName, parameters);
        }
        if (path.Length == 0) { return new BlankEntity(name, parent); }

        Sound sound;
        try
        {
            sound = new Sound(name, parent, kind, () => open(path), audioContext, log) { SourcePath = path };
        }
        catch (Exception e)
        {
            log.Warn($"Cannot restore '{path}': {e.GetBaseException().Message}");
            return new BlankEntity(name, parent);
        }
        sound.AnimateVolume(volume, TimeSpan.Zero);
        sound.AnimatePlaybackRate(rate, TimeSpan.Zero, NsEaseFunction.Linear);
        sound.AnimatePan(pan, TimeSpan.Zero, NsEaseFunction.Linear);
        sound.Effect = effect;
        if (region is not null) { sound.Stream.SetLoopRegion(region); }
        sound.Stream.ToggleLooping(looping);
        sound._playPending = resume;
        sound._scriptPaused = resume && paused;
        return sound;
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
                Pause();
                return true;
            case NsEntityAction.Suspend:
            case NsEntityAction.EntrustSuspend:
                // Whether playback has to stop while the game is not in front. The host always
                // does that; the end roll sends this to a song that must be heard.
                return true;
            case NsEntityAction.Resume:
                Resume();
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
