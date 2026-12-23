namespace NitroSharp.Media;

/// <summary>
/// An entity that owns a playing media stream. WaitPlay and WaitAction use this
/// to decide whether a script thread still has to wait, without depending on
/// the concrete Sound/Video render items.
/// </summary>
internal interface IMediaEntity
{
    bool IsMediaPlaying { get; }

    /// <summary>Looping playback never finishes, so WaitPlay must not wait for it.</summary>
    bool IsLooping { get; }

    /// <summary>
    /// Nothing is left to hear or see: played to the end, or a loop faded out to silence.
    /// False while the script has it paused.
    /// </summary>
    bool IsMediaFinished { get; }

    void Stop();

    /// <summary>
    /// True when the script asked for the entity to disappear after playback
    /// (the Disused action).
    /// </summary>
    bool DestroyWhenIdle { get; }

    /// <summary>Pauses decoding/playback for a background app.</summary>
    void SuspendMedia();

    /// <summary>Resumes only what <see cref="SuspendMedia"/> paused.</summary>
    void ResumeMedia();
}
