using System;
using System.Collections.Generic;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.Text;

namespace NitroSharp;

internal sealed class Process : Entity
{
    private readonly FontSettings _fontSettings;
    private readonly List<Entity> _updateList = [];
    private readonly List<RenderItem> _renderList = [];
    private readonly List<Entity> _finishedMedia = [];
    private readonly List<IMediaEntity> _resumeMedia = [];

    public Process(EntityName name, Entity? parent, FontSettings fontSettings)
        : base(name, parent)
    {
        _fontSettings = fontSettings;
        Aliases = new AliasMap(this);
    }

    public AliasMap Aliases { get; }

    public Thread MainThread
    {
        get
        {
            foreach (Thread thread in GetChildren<Thread>())
            {
                if (thread.IsMain)
                {
                    return thread;
                }
            }

            throw new InvalidOperationException("Main thread does not exist.");
        }
    }

    public Thread CurrentThread
    {
        get => field ?? MainThread;
        private set;
    }

    public void RenderAll(GameContext ctx)
    {
        if (!IsEnabled) { return; }
        _renderList.Clear();

        foreach (RenderItem renderItem in GetDescendants<RenderItem>())
        {
            if (!IsNodeEffectivelyEnabled(renderItem)) { continue; }
            _renderList.Add(renderItem);
        }

        // A system menu or the backlog covers the story, whatever the priorities are. Until it
        // has drawn something of its own, the story stays visible so that it can capture it.
        if (World.HasActiveSystemThread && _renderList.Exists(IsInSystemMenu))
        {
            _renderList.RemoveAll(item => !IsInSystemMenu(item));
        }

        _renderList.Sort();

        foreach (RenderItem renderItem in _renderList)
        {
            renderItem.Render(ctx);
        }
    }

    public override void Update(GameContext ctx)
    {
        if (!IsEnabled) { return; }
        CollectFinishedMedia();
        _updateList.Clear();

        foreach (Entity node in GetDescendants())
        {
            _updateList.Add(node);
        }

        // The story waits while a system menu is open, otherwise menu clicks would advance it.
        bool inSystemMenu = World.HasActiveSystemThread;
        foreach (Entity node in _updateList)
        {
            if (!IsNodeEffectivelyEnabled(node))
            {
                // Hidden parts still animate, as in the original: scripts zoom a button's
                // pressed images along with the rest and then WaitAction on all of them.
                (node as RenderItem)?.AdvanceAnimations(ctx.DeltaTime);
                continue;
            }
            // A finished system script takes what it drew with it, such as its screen captures.
            if (node is Thread { IsSystem: true } finished && finished.State.CallDepth == 0)
            {
                World.DestroyEntity(finished);
                continue;
            }
            if (inSystemMenu && node is Thread && !IsInSystemMenu(node)) { continue; }
            if (node is Thread thread)
            {
                if (!thread.IsRunning || thread.IsPaused) { continue; }
                CurrentThread = thread;
                thread.Update(ctx);
            }
            else
            {
                node.Update(ctx);
            }
        }
    }

    private static bool IsInSystemMenu(Entity entity)
    {
        for (Entity? current = entity; current is not null; current = current.Parent)
        {
            if (current is Thread { IsSystem: true }) { return true; }
        }
        return false;
    }

    /// <summary>
    /// Pauses media decoding while the app is in the background. Only streams
    /// that were actually running are resumed later.
    /// </summary>
    internal void SuspendMedia()
    {
        _resumeMedia.Clear();
        foreach (Entity entity in GetDescendants())
        {
            if (entity is not IMediaEntity media || !media.IsMediaPlaying) { continue; }
            media.SuspendMedia();
            _resumeMedia.Add(media);
        }
    }

    internal void ResumeMedia()
    {
        foreach (IMediaEntity media in _resumeMedia)
        {
            media.ResumeMedia();
        }
        _resumeMedia.Clear();
    }

    /// <summary>
    /// Removes sounds and movies that were marked Disused and have finished
    /// playing. Collected entities release their decoder and audio source.
    /// </summary>
    internal void CollectFinishedMedia()
    {
        _finishedMedia.Clear();
        foreach (Entity entity in GetDescendants())
        {
            if (entity is IMediaEntity { DestroyWhenIdle: true, IsMediaFinished: true })
            {
                _finishedMedia.Add(entity);
            }
        }

        foreach (Entity entity in _finishedMedia)
        {
            World?.RetireMedia((IMediaEntity)entity);
        }
        _finishedMedia.Clear();
    }

    private bool IsNodeEffectivelyEnabled(Entity entity)
    {
        for (Entity? current = entity; current is not null; current = current.Parent)
        {
            if (!current.IsEnabled) { return false; }
            if (ReferenceEquals(current, this)) { return true; }
        }
        return true;
    }

    public override bool Request(NsEntityAction action)
    {
        if (base.Request(action)) { return true; }
        switch (action)
        {
            case NsEntityAction.Start:
            case NsEntityAction.Stop:
            case NsEntityAction.Pause:
            case NsEntityAction.Resume:
            case NsEntityAction.Suspend:
            case NsEntityAction.EntrustSuspend:
                foreach (Thread thread in GetDescendants<Thread>())
                {
                    thread.Request(action);
                }
                return true;
            default:
                return false;
        }
    }
}
