using System;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp;

internal sealed partial class Builtins
{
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
    /// #SYSTEM_break_play_movie: it says whether the player may skip the movie,
    /// not whether to wait. Both cases block until playback ends; when skipping
    /// is allowed, confirm/back/cancel ends it early.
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
        if (Query(query).Count == 0) { return; }

        foreach (Entity entity in Query(query))
        {
            if (entity is Video video) { video.FitToDesignResolution = true; }
        }

        // The movie plays in its own entity while the calling thread waits. A
        // bounded deadline keeps a missing decoder from parking the script.
        TimeSpan timeout = GetMovieTimeout(query) + TimeSpan.FromSeconds(5);
        // Only a skippable movie watches for input; the wait itself is bounded
        // either way so a broken file cannot park the script thread.
        _skippableMovieQuery = skippable ? query : null;
        CurrentThread.Wait(Thread.WaitOperation.MediaCompleted(query, Clock.Elapsed + timeout));
        _skippableMovieQuery = null;
    }

    private TimeSpan GetMovieTimeout(in EntityQuery query)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is Video video)
            {
                return video.Stream.Duration;
            }
        }

        return TimeSpan.FromMinutes(10);
    }

    /// <summary>
    /// Called once per frame while a skippable movie is playing: confirm, back
    /// or cancel ends the movie early. The entity is removed either way.
    /// </summary>
    internal void UpdateSkippableMovie()
    {
        if (_skippableMovieQuery is not { } query) { return; }

        bool playing = false;
        Video? movie = null;
        foreach (Entity entity in Query(query))
        {
            if (entity is Video video && video.Stream.IsPlaying)
            {
                playing = true;
                movie = video;
                break;
            }
        }

        if (!playing)
        {
            // Playback ended on its own; drop the entity and stop watching.
            foreach (Entity entity in Query(query))
            {
                _world.DestroyEntity(entity);
            }
            _skippableMovieQuery = null;
            return;
        }

        if (_ctx.InputContext.Consume(Input.InputAction.Advance)
            || _ctx.InputContext.Consume(Input.InputAction.Back))
        {
            movie!.Stop();
            _world.DestroyEntity(movie);
            _skippableMovieQuery = null;
        }
    }
}
