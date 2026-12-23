using System;
using System.IO;
using System.Threading.Tasks;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;

namespace NitroSharp;

internal sealed partial class Builtins
{
    private const int AudioBytesPerSample = AudioDevice.BitDepth / 8;

    /// <summary>
    /// Applies the config-screen audio settings (#SYSTEM_sound_volume_*,
    /// #SYSTEM_sound_bgm/se/voice) to a sound. Called on creation and every
    /// frame so slider changes reach sounds that are already playing.
    /// </summary>
    private void ApplySystemVolume(Sound sound)
    {
        SystemVariableLookup sys = _ctx.VM.SystemVariables;
        (ConstantValue volume, ConstantValue enabled) = sound.Kind switch
        {
            NsAudioKind.BackgroundMusic => (sys.SoundVolumeBgm, sys.SoundBgmEnabled),
            NsAudioKind.SoundEffect => (sys.SoundVolumeSe, sys.SoundSeEnabled),
            NsAudioKind.Voice => (sys.SoundVolumeVoice, sys.SoundVoiceEnabled),
            _ => (ConstantValue.Null, ConstantValue.Null)
        };

        float normalized = volume.AsNumber() is { } raw
            ? Math.Clamp(raw / 1000.0f, 0.0f, 1.0f)
            : 1.0f;
        // Missing or unset flags mean "enabled", which is what the script does
        // before ConfigFormat runs.
        bool isEnabled = enabled.AsBool() ?? true;
        sound.SetSystemVolume(normalized, isEnabled);
    }

    /// <summary>
    /// Re-applies the config volumes to every sound in the world. Cheap enough
    /// to run once per frame and it keeps live slider changes audible.
    /// </summary>
    internal void UpdateSystemVolumes()
    {
        foreach (Sound sound in _world.CurrentProcess.DescendantsOfType<Sound>())
        {
            ApplySystemVolume(sound);
        }
    }

    public override void LoadAudio(in EntityPath entityPath, NsAudioKind kind, string fileName)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            return;
        }

        CreateSound(name, parent, kind, fileName);
    }

    private Sound? CreateSound(EntityName name, Entity? parent, NsAudioKind kind, string fileName)
    {
        if (ResolveAudioPath(fileName) is not { } audioPath)
        {
            if (_warnedMissingAudio.Add(fileName))
            {
                _log.Warn($"Thread {CurrentThread.Name.ToString()} | missing audio '{fileName}'");
            }
            return null;
        }

        // The factory is kept so a replay (Request Play after Stop or after the
        // stream finished) can rebuild the decoder from the beginning.
        var sound = new Sound(
            name,
            parent,
            kind,
            () => _ctx.Content.TryOpenStream(audioPath),
            _ctx.AudioContext,
            _ctx.RootLog) { SourcePath = audioPath };
        _world.AddEntity(sound);
        ApplySystemVolume(sound);
        return sound;
    }

    /// <summary>
    /// Scripts may leave the extension out ("sound/bgm/x", "voice/a/b"); the
    /// archives hold Ogg files. Probing also reports a missing file here rather
    /// than on play. Null when there is no such file.
    /// </summary>
    private string? ResolveAudioPath(string fileName)
    {
        foreach (string path in (ReadOnlySpan<string>)[fileName, fileName + ".ogg"])
        {
            if (_ctx.Content.TryOpenStream(path) is { } probe)
            {
                probe.Dispose();
                return path;
            }
        }
        return null;
    }

    // The voice of the dialogue line: one at a time, until the next line or <voice mode="off">.
    private Sound? _dialogueVoice;

    partial void PlayDialogueVoice(VoiceSegment voice)
    {
        if (_dialogueVoice is { } previous)
        {
            if (IsAttached(previous)) { _world.DestroyEntity(previous); }
            _dialogueVoice = null;
        }
        if (voice.Action != NsVoiceAction.Play) { return; }

        string path = voice.FileName.StartsWith("voice/", StringComparison.OrdinalIgnoreCase)
            ? voice.FileName
            : "voice/" + voice.FileName;
        // Named after the speaker, under the story thread: GetSoundAmplitude looks it up that way.
        string speaker = voice.CharacterName.Replace('/', '_').Replace('@', '_').Replace('*', '_').Replace('<', '_');
        Entity parent = _world.CurrentProcess.MainThread;
        if (CreateSound(EntityName.Parse("voice " + speaker), parent, NsAudioKind.Voice, path) is { } sound)
        {
            sound.Request(NsEntityAction.Play);
            _dialogueVoice = sound;
        }
    }

    public override void SetVolume(in EntityQuery query, TimeSpan duration, NsRational volume)
    {
        duration = AdjustDuration(duration);
        float target = volume.Rebase(1.0f);
        foreach (Entity entity in Query(query))
        {
            switch (entity)
            {
                case Sound sound:
                    sound.AnimateVolume(target, duration);
                    break;
                case Video video:
                    video.AnimateVolume(target, duration);
                    break;
            }
        }

        WaitOpt(Thread.WaitCondition.FadeCompleted, query, duration);
    }

    public override void SetFrequency(in EntityQuery query, TimeSpan duration, int value, NsEaseFunction easeFunction)
        => ApplyFrequency(query, duration, value, easeFunction);

    public override void SetPan(in EntityQuery query, TimeSpan duration, int value, NsEaseFunction easeFunction)
        => ApplyPan(query, duration, value, easeFunction);

    public override void SoundEffect(in EntityQuery query, string? effect, ReadOnlySpan<int> parameters)
    {
        AudioEffect? audioEffect = null;
        if (!string.IsNullOrEmpty(effect))
        {
            audioEffect = AudioEffect.TryCreate(effect, parameters);
            if (audioEffect is null)
            {
                _log.Warn($"SoundEffect: unknown effect '{effect}'; ignored.");
                return;
            }
        }
        foreach (Entity entity in Query(query))
        {
            if (entity is Sound sound) { sound.Effect = audioEffect; }
        }
    }

    public override void SetStream(in EntityQuery query, TimeSpan position)
        => ApplyStream(query, position);

    /// <summary>
    /// Original name: SetFrequency. Playback rate in thousandths (1000 = normal),
    /// reached over <paramref name="duration"/>. 0 is read as "original speed",
    /// as DirectSound's DSBFREQUENCY_ORIGINAL does (an inference).
    /// </summary>
    internal void ApplyFrequency(in EntityQuery query, TimeSpan duration, int value, NsEaseFunction easeFunction)
    {
        float rate = value > 0 ? value / 1000.0f : 1.0f;
        duration = AdjustDuration(duration);
        foreach (Entity entity in Query(query))
        {
            if (entity is Sound sound) { sound.AnimatePlaybackRate(rate, duration, easeFunction); }
        }
    }

    /// <summary>Original name: SetPan. Stereo panning in thousandths.</summary>
    internal void ApplyPan(in EntityQuery query, TimeSpan duration, int value, NsEaseFunction easeFunction)
    {
        float pan = Math.Clamp(value / 1000.0f, -1.0f, 1.0f);
        duration = AdjustDuration(duration);
        foreach (Entity entity in Query(query))
        {
            if (entity is Sound sound) { sound.AnimatePan(pan, duration, easeFunction); }
        }
    }

    /// <summary>
    /// Original name: SetStream. Seeks an audio stream to a position.
    /// </summary>
    internal void ApplyStream(in EntityQuery query, TimeSpan position)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is Sound sound) { sound.Seek(position); }
        }
    }

    public override void ToggleLooping(in EntityQuery query, bool enable)
    {
        foreach (Entity entity in Query(query))
        {
            switch (entity)
            {
                case Sound sound:
                    sound.Stream.ToggleLooping(enable);
                    break;
                case Video video:
                    video.Stream.ToggleLooping(enable);
                    break;
            }
        }
    }

    public override void SetLoopRegion(in EntityQuery query, TimeSpan loopStart, TimeSpan loopEnd)
    {
        foreach (Entity entity in Query(query))
        {
            switch (entity)
            {
                case Sound sound:
                    sound.Stream.SetLoopRegion(new LoopRegion(loopStart, loopEnd));
                    sound.Stream.ToggleLooping(true);
                    break;
                case Video video:
                    video.Stream.SetLoopRegion(new LoopRegion(loopStart, loopEnd));
                    video.Stream.ToggleLooping(true);
                    break;
            }
        }
    }

    public override void WaitPlay(in EntityQuery query)
    {
        // Nothing to wait for: no entity, or every match already stopped.
        if (Thread.IsMediaIdle(_world, query)) { return; }

        // Keep a deadline derived from the media length so a stuck decoder or a
        // null audio backend can never park the script thread forever.
        TimeSpan longest = TimeSpan.Zero;
        foreach (Entity entity in Query(query))
        {
            if (GetMediaDuration(entity) is { } duration && duration > longest)
            {
                longest = duration;
            }
        }

        TimeSpan timeout = longest > TimeSpan.Zero
            ? longest + TimeSpan.FromSeconds(2)
            : TimeSpan.FromSeconds(5);
        CurrentThread.Wait(Thread.WaitOperation.MediaCompleted(query, Clock.Elapsed + timeout));
    }

    public override int GetMediaDuration(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (GetMediaDuration(entity) is { } duration)
            {
                return (int)duration.TotalMilliseconds;
            }
        }

        return 0;
    }

    private static TimeSpan? GetMediaDuration(Entity entity) => entity switch
    {
        Sound sound => sound.Stream.Duration,
        Video video => video.Stream.Duration,
        _ => null
    };

    public override int GetTimeElapsed(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            switch (entity)
            {
                case Sound sound:
                    return (int)sound.Elapsed.TotalMilliseconds;
                case Video video:
                    return (int)video.Stream.Elapsed.TotalMilliseconds;
            }
        }

        return 0;
    }

    public override int GetTimeRemaining(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            switch (entity)
            {
                case Sound sound:
                    return (int)Math.Max(0, (sound.Stream.Duration - sound.Elapsed).TotalMilliseconds);
                case Video video:
                    return (int)Math.Max(0, (video.Stream.Duration - video.Stream.Elapsed).TotalMilliseconds);
            }
        }

        return 0;
    }

    public override int GetSoundAmplitude(string characterName)
    {
        if (GetVoice(characterName) is not { } voice)
        {
            return 0;
        }

        ReadOnlySpan<short> samples = voice.CurrentBuffer;
        if (samples.Length < 4) { return 0; }

        long total = Math.Abs((int)samples[0])
            + Math.Abs((int)samples[samples.Length / 4])
            + Math.Abs((int)samples[samples.Length / 2])
            + Math.Abs((int)samples[^1]);
        return (int)(total / 4);
    }

    private Sound? GetVoice(string characterName)
    {
        if (string.IsNullOrEmpty(characterName)) { return null; }

        foreach (Sound sound in _world.CurrentProcess.MainThread.DescendantsAndSelf<Sound>())
        {
            if (sound.Kind == NsAudioKind.Voice
                && sound.GetAbsolutePath().Contains(characterName, StringComparison.Ordinal))
            {
                return sound;
            }
        }

        return null;
    }

    private void DisposeMediaEntity(Entity entity)
    {
        switch (entity)
        {
            case Sound sound:
                sound.Stop();
                break;
            case Video video:
                video.Stop();
                break;
        }
    }
}
