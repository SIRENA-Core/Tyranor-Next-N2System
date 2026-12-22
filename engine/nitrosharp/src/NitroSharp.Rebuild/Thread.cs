using System;
using System.Diagnostics;
using NitroSharp.Input;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;

namespace NitroSharp;

internal sealed class Thread : Entity, IVmThread
{
    private NsScriptThreadState _vmState;
    private WaitOperation? _waitOperation;
    private bool _isRunning;
    private bool _isPaused;

    public Thread(EntityName name, Entity? parent, NsScriptThreadState vmState, bool isMain)
        : base(name, parent)
    {
        _vmState = vmState;
        IsMain = isMain;
        _isRunning = isMain;
    }

    internal bool Waiting => _waitOperation?.Condition == WaitCondition.UserInput;
    internal WaitOperation? PendingWait => _waitOperation;
    internal bool HasWaitExpiredFor(GameContext ctx) => HasWaitExpired(ctx);
    public bool IsMain { get; }
    public bool IsRunning => _isRunning;
    public bool IsPaused => _isPaused;
    public ref NsScriptThreadState State => ref _vmState;

    public void Start()
    {
        _isRunning = true;
        _isPaused = false;
    }

    public void Stop()
    {
        if (IsMain) { return; }
        _isRunning = false;
        _waitOperation = null;
    }

    public override void Update(GameContext ctx)
    {
        if (!IsEnabled || !_isRunning || _isPaused) { return; }
        if (HasWaitExpired(ctx))
        {
            _waitOperation = null;
            ctx.VM.Tick(ref _vmState, ctx.Builtins);
        }
    }

    public override bool Request(NsEntityAction action)
    {
        if (base.Request(action)) { return true; }
        switch (action)
        {
            case NsEntityAction.Start:
                Start();
                return true;
            case NsEntityAction.Stop:
                Stop();
                return true;
            case NsEntityAction.Pause:
            case NsEntityAction.Suspend:
            case NsEntityAction.EntrustSuspend:
                if (!IsMain) { _isPaused = true; }
                return true;
            case NsEntityAction.Resume:
                _isPaused = false;
                return true;
            default:
                return false;
        }
    }

    public void Wait(WaitOperation waitOperation)
    {
        Debug.Assert(_waitOperation is null, "Thread is already suspended.");
        _waitOperation = waitOperation;
    }

    private bool HasWaitExpired(GameContext ctx)
    {
        Stopwatch clock = ctx.Clock;
        if (_waitOperation is not { } waitOperation) { return true; }
        if (waitOperation.Deadline is { } deadline && clock.Elapsed >= deadline)
        {
            return true;
        }

        InputContext input = ctx.InputContext;
        return waitOperation switch
        {
            { Condition: WaitCondition.UserInput } => input.Consume(InputAction.Advance),
            {
                Condition: WaitCondition.MoveCompleted or WaitCondition.FadeCompleted or WaitCondition.ZoomCompleted or WaitCondition.RotateCompleted,
                EntityQuery: { } query
            } => hasAnimationCompleted(query, waitOperation.Condition),
            { Condition: WaitCondition.MediaCompleted, EntityQuery: { } mediaQuery }
                => isMediaCompleted(mediaQuery),
            _ => false
        };

        bool isMediaCompleted(in EntityQuery query) => IsMediaIdle(World, query);

        bool hasAnimationCompleted(in EntityQuery query, WaitCondition condition)
        {
            AnimationKind animationKind = condition switch
            {
                WaitCondition.FadeCompleted => AnimationKind.Fade,
                WaitCondition.ZoomCompleted => AnimationKind.Zoom,
                WaitCondition.RotateCompleted => AnimationKind.Rotate,
                WaitCondition.MoveCompleted => AnimationKind.Move,
                _ => throw ThrowHelper.UnexpectedValueOf<WaitCondition>()
            };

            foreach (Entity entity in World.Query(query))
            {
                if (entity.IsAnimationActive(animationKind)) { return false; }
            }

            return true;
        }
    }

    /// <summary>
    /// True when no matching entity is still playing. A query that matches
    /// nothing counts as finished so a missing or already destroyed sound can
    /// never park the script thread.
    /// </summary>
    internal static bool IsMediaIdle(World world, in EntityQuery query)
    {
        foreach (Entity entity in world.Query(query))
        {
            if (entity is IMediaEntity media && media.IsMediaPlaying)
            {
                return false;
            }
        }

        return true;
    }

    internal enum WaitCondition
    {
        Timeout,
        UserInput,
        MoveCompleted,
        ZoomCompleted,
        RotateCompleted,
        FadeCompleted,
        BezierMoveCompleted,
        TransitionCompleted,
        EntityIdle,
        MediaCompleted,
    }

    internal record struct WaitOperation(WaitCondition Condition, EntityQuery? EntityQuery, TimeSpan? Deadline)
    {
        public static WaitOperation Suspend(TimeSpan deadline) => new(WaitCondition.Timeout, null, deadline);
        public static WaitOperation UserInput(TimeSpan? deadline) => new(WaitCondition.UserInput, null, deadline);
        public static WaitOperation MediaCompleted(EntityQuery query, TimeSpan deadline)
            => new(WaitCondition.MediaCompleted, query, deadline);

    }
}
