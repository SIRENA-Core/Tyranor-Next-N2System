using System;
using System.IO;
using System.Threading.Tasks;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;

namespace NitroSharp;

internal sealed partial class Builtins
{
    private const int AudioBytesPerSample = AudioDevice.BitDepth / 8;

    public override void LoadAudio(in EntityPath entityPath, NsAudioKind kind, string fileName)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            return;
        }

        Stream? stream = _ctx.Content.TryOpenStream(fileName);
        if (stream is null)
        {
            if (_warnedMissingAudio.Add(fileName))
            {
                _log.Warn($"Thread {CurrentThread.Name.ToString()} | missing audio '{fileName}'");
            }
            return;
        }

        var sound = new Sound(
            name,
            parent,
            kind,
            stream,
            _ctx.AudioContext,
            _ctx.RootLog);
        _world.AddEntity(sound);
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

    public override void WaitAction(in EntityQuery query, TimeSpan? timeout)
    {
        if (Thread.IsMediaIdle(_world, query) && !HasRunningAnimations(query)) { return; }

        TimeSpan deadline = timeout is { } explicitTimeout && explicitTimeout > TimeSpan.Zero
            ? Clock.Elapsed + explicitTimeout
            : Clock.Elapsed + TimeSpan.FromSeconds(10);
        CurrentThread.Wait(new Thread.WaitOperation(
            Thread.WaitCondition.MediaCompleted,
            query,
            deadline));
    }

    private bool HasRunningAnimations(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity.IsAnimationActive(AnimationKind.Move)
                || entity.IsAnimationActive(AnimationKind.Fade)
                || entity.IsAnimationActive(AnimationKind.Zoom)
                || entity.IsAnimationActive(AnimationKind.Rotate))
            {
                return true;
            }
        }

        return false;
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
                    return (int)sound.Stream.Elapsed.TotalMilliseconds;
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
                    return (int)Math.Max(0, (sound.Stream.Duration - sound.Stream.Elapsed).TotalMilliseconds);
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
