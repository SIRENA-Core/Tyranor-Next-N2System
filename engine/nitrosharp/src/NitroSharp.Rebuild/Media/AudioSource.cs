using System;
using System.IO.Pipelines;
using System.Threading.Tasks;

namespace NitroSharp.Media;

internal abstract class AudioSource : IAsyncDisposable
{
    private int _playToken;

    /// <summary>
    /// Incremented on every Play. A pooled source can be handed to a new owner
    /// while the previous stream is still winding down; the old stream must not
    /// silence the new playback, so its late Stop is dropped when the token has
    /// moved on.
    /// </summary>
    public int PlayToken => _playToken;

    protected int BeginPlay() => ++_playToken;

    public void StopIfCurrent(int token)
    {
        if (token == _playToken) { Stop(); }
    }

    /// <summary>Pause, flush and stop, but only for the given play session.</summary>
    public void SilenceIfCurrent(int token)
    {
        if (token != _playToken) { return; }
        Pause();
        FlushBuffers();
        Stop();
    }

    public abstract bool IsPlaying { get; }
    public abstract double SecondsElapsed { get; }
    public abstract float Volume { get; set; }

    /// <summary>Playback rate; 1.0 is the original speed.</summary>
    public virtual float PlaybackRate
    {
        get => 1.0f;
        set { }
    }

    /// <summary>Stereo pan, -1 (left) .. 1 (right).</summary>
    public virtual float Pan
    {
        get => 0.0f;
        set { }
    }

    /// <summary>Reverb, chorus or echo; null plays the sound as it is.</summary>
    public virtual AudioEffect? Effect
    {
        get => null;
        set { }
    }

    /// <summary>
    /// Restores every per-sound setting before a pooled source gets a new owner,
    /// so one sound's speed or position cannot carry over to the next.
    /// </summary>
    public virtual void ResetForReuse()
    {
        Volume = 1.0f;
        PlaybackRate = 1.0f;
        Pan = 0.0f;
        Effect = null;
    }

    public abstract void Play(PipeReader audioData);
    public abstract void Pause();
    public abstract void Resume();
    public abstract void Stop();
    public abstract void FlushBuffers();
    public abstract ReadOnlySpan<short> GetCurrentBuffer();

    public abstract ValueTask DisposeAsync();
}
