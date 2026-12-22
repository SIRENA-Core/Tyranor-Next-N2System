using System;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp;

internal sealed partial class Builtins
{
    private MovieSession? _movieSession;

    public override void PlayVideo(
        in EntityPath entityPath,
        int priority,
        NsCoordinate x,
        NsCoordinate y,
        bool loop,
        bool alpha,
        string source)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            return;
        }

        Stream? stream = _ctx.Content.TryOpenStream(source);
        if (stream is null)
        {
            if (_warnedMissingAudio.Add(source))
            {
                _log.Warn($"Thread {CurrentThread.Name.ToString()} | missing video '{source}'");
            }
            return;
        }

        Video video;
        try
        {
            video = new Video(
                name,
                parent,
                priority,
                _ctx.RenderContext,
                _ctx.AudioContext,
                stream,
                alpha,
                _ctx.RootLog);
        }
        catch (Exception e)
        {
            stream.Dispose();
            if (_warnedMissingAudio.Add(source))
            {
                _log.Warn($"Thread {CurrentThread.Name.ToString()} | cannot open video '{source}': {e.GetBaseException().Message}");
            }
            return;
        }

        _world.AddEntity(video).WithPosition(_ctx.RenderContext, x, y);
        video.Stream.ToggleLooping(loop);
        video.Stream.Start();
    }

    /// <summary>
    /// Plays a full-screen movie. The second script argument is
    /// #SYSTEM_break_play_movie: it says whether the player may skip, not
    /// whether to wait. Both cases block until playback ends; when skipping is
    /// allowed, confirm/back/cancel ends it early.
    /// </summary>
    public override void MoviePlay(string path, bool skippable)
    {
        const string movieName = "MoviePlay";
        EntityName name = EntityName.Parse(movieName);
        Entity? parent = _world.CurrentProcess;

        if (parent.TryGetChild(name) is { } existing)
        {
            _world.DestroyEntity(existing);
        }

        PlayVideo(
            EntityPath.Parse(movieName),
            priority: 100_000,
            NsCoordinate.FromValue(ConstantValue.Number(0)),
            NsCoordinate.FromValue(ConstantValue.Number(0)),
            loop: false,
            alpha: false,
            source: path);

        EntityQuery query = EntityQuery.Parse(movieName);
        Video? video = null;
        foreach (Entity entity in Query(query))
        {
            if (entity is Video found)
            {
                video = found;
                break;
            }
        }

        if (video is null) { return; }

        video.FitToDesignResolution = true;
        TimeSpan timeout = video.Stream.Duration + TimeSpan.FromSeconds(5);

        // Thread.Wait only registers the wait and returns, so the session must
        // be kept here: UpdateMovie finishes it on a later frame, and the
        // bounded deadline guarantees the wait cannot park forever.
        _movieSession = new MovieSession(query, video, skippable, Clock.Elapsed + timeout);
        CurrentThread.Wait(Thread.WaitOperation.MediaCompleted(query, Clock.Elapsed + timeout));
    }

    /// <summary>
    /// Per-frame upkeep for the running movie. A skippable movie ends on confirm
    /// or back; any ending removes the entity exactly once.
    /// </summary>
    internal void UpdateMovie()
    {
        if (_movieSession is not { } session) { return; }

        bool skip = session.Skippable
            && (_ctx.InputContext.Consume(Input.InputAction.Advance)
                || _ctx.InputContext.Consume(Input.InputAction.Back));

        MovieEndReason reason = session.Evaluate(Clock.Elapsed, skip);
        if (reason is MovieEndReason.Running or MovieEndReason.AlreadyFinished) { return; }

        if (session.Media is Video video)
        {
            video.Stop();
            _world.DestroyEntity(video);
        }

        _movieSession = null;
        _log.Info($"MoviePlay finished: {reason}.");
    }

    /// <summary>Test seam: the session currently being watched, if any.</summary>
    internal MovieSession? CurrentMovie => _movieSession;
}
