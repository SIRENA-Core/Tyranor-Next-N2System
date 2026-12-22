using System;
using NitroSharp.NsScript;

namespace NitroSharp.Media;

/// <summary>
/// Bookkeeping for a movie started by MoviePlay. It outlives the call that
/// started it, because Thread.Wait only registers a wait and returns: the
/// script resumes on a later frame, so nothing after the wait can be used to
/// clean up.
///
/// The session is over when playback stops, the player skips it, or the
/// deadline passes. The entity is removed exactly once, and the key that ended
/// it is consumed so the following dialogue does not advance with it.
/// </summary>
internal sealed class MovieSession
{
    public MovieSession(
        in EntityQuery query,
        IMediaEntity media,
        bool skippable,
        TimeSpan deadline)
    {
        Query = query;
        Media = media;
        Skippable = skippable;
        Deadline = deadline;
    }

    public EntityQuery Query { get; }
    public IMediaEntity Media { get; }
    public bool Skippable { get; }
    public TimeSpan Deadline { get; }

    /// <summary>Set once the session has ended and the entity was removed.</summary>
    public bool IsFinished { get; private set; }

    /// <summary>True when playback ended on its own (or never started).</summary>
    public bool HasPlayedOut => !Media.IsMediaPlaying;

    /// <summary>
    /// Decides whether this session ends now. <paramref name="now"/> is the
    /// engine clock, and <paramref name="skipRequested"/> is true when the
    /// player pressed confirm/back while skipping is allowed.
    /// </summary>
    public MovieEndReason Evaluate(TimeSpan now, bool skipRequested)
    {
        if (IsFinished) { return MovieEndReason.AlreadyFinished; }

        if (HasPlayedOut)
        {
            Finish();
            return MovieEndReason.PlayedOut;
        }

        if (now >= Deadline)
        {
            Finish();
            return MovieEndReason.TimedOut;
        }

        if (skipRequested && Skippable)
        {
            Finish();
            return MovieEndReason.Skipped;
        }

        return MovieEndReason.Running;
    }

    private void Finish() => IsFinished = true;
}

internal enum MovieEndReason
{
    Running,
    PlayedOut,
    Skipped,
    TimedOut,
    AlreadyFinished
}
