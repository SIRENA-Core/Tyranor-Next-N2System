using System;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript;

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

    public override void MoviePlay(string path, bool wait)
    {
        // .ngs files are MPEG-PS movies. They play full screen in their own
        // process so WaitKey/Stop on the calling thread can still skip them.
        const string movieThreadName = "MoviePlay";
        EntityName name = EntityName.Parse(movieThreadName);
        Entity? parent = _world.CurrentProcess;
        if (parent?.TryGetChild(name) is { } existing)
        {
            _world.DestroyEntity(existing);
        }

        PlayVideo(
            EntityPath.Parse(movieThreadName),
            priority: 100_000,
            NsCoordinate.FromValue(ConstantValue.Number(0)),
            NsCoordinate.FromValue(ConstantValue.Number(0)),
            loop: false,
            alpha: false,
            source: path);

        if (!wait) { return; }

        EntityQuery query = EntityQuery.Parse(movieThreadName);
        if (Query(query).Count == 0) { return; }

        // Bounded wait and skippable: a broken file or a missing decoder must
        // never park the script thread.
        CurrentThread.Wait(new Thread.WaitOperation(
            Thread.WaitCondition.MediaCompleted,
            query,
            Clock.Elapsed + TimeSpan.FromMinutes(10)));
    }
}
