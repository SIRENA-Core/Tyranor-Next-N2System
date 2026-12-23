using System;
using System.Diagnostics;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;

namespace NitroSharp;

internal sealed partial class Thread : Entity, IVmThread
{
    private NsScriptThreadState _vmState;
    private WaitOperation? _waitOperation;
    private bool _isRunning;
    private bool _isPaused;
    private bool _stopped;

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
        // Stop ends a process and Start runs it anew; only Pause and Resume carry on.
        // The title counts idle time with "while(1) { Wait(20000); ... }".
        if (_stopped)
        {
            _stopped = false;
            _interrupted = null;
            _vmState.Restart();
        }
        _isRunning = true;
        _isPaused = false;
    }

    public void Stop()
    {
        if (IsMain) { return; }
        _stopped = true;
        _isRunning = false;
        _waitOperation = null;
    }

    // A runaway script must not freeze the frame.
    private const int MaxCallsPerFrame = 4000;

    // The wait to resume when a code block inside dialogue text returns.
    private (WaitOperation Wait, int Depth)? _interrupted;

    public override bool IsBusy => _isRunning && !IsMain && _vmState.CallDepth > 0;

    public override void Update(GameContext ctx)
    {
        if (!IsEnabled || !_isRunning || _isPaused || !HasWaitExpired(ctx)) { return; }
        _waitOperation = null;
        bool animated = false;
        _vmState.ConsumeLoopedBack();
        for (int calls = 0; calls < MaxCallsPerFrame; calls++)
        {
            NsScriptVM.TickResult result = ctx.VM.Tick(ref _vmState, ctx.Builtins);
            if (_interrupted is { } interrupted && _vmState.CallDepth <= interrupted.Depth)
            {
                _waitOperation = interrupted.Wait;
                _interrupted = null;
                return;
            }
            if (result == NsScriptVM.TickResult.Yield || _waitOperation is not null
                || !_isRunning || _isPaused || !IsEnabled || ctx.ShutdownSignal.IsCancellationRequested
                || ctx.Builtins.TakePresentRequest())
            {
                return;
            }
            // Loops that animate without Wait advance one iteration per frame.
            animated |= ctx.Builtins.TakeAnimated();
            if (_vmState.ConsumeLoopedBack() && animated) { return; }
        }
    }

    private bool AdvanceText(GameContext ctx, in WaitOperation wait)
    {
        foreach (Entity entity in World.Query(wait.EntityQuery!.Value))
        {
            if (entity is not DialogueText text) { continue; }
            switch (text.Step(ctx, out CompiledDialogueBlockPart.CodeBlock? code))
            {
                case PageStatus.Waiting:
                    return false;
                case PageStatus.RunCode:
                    _interrupted = (wait, _vmState.CallDepth);
                    ctx.VM.CallCodeBlock(ref _vmState, text.Block, code!);
                    return true;
            }
        }
        return true;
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
            { Condition: WaitCondition.UserInput } => input.Consume(InputAction.Advance) && discard(),
            { Condition: WaitCondition.TextPage } => AdvanceText(ctx, waitOperation),
            {
                Condition: WaitCondition.ActionCompleted or WaitCondition.MovementCompleted,
                EntityQuery: { } waited
            } => hasActionCompleted(waited, waitOperation.Condition),
            {
                Condition: WaitCondition.MoveCompleted or WaitCondition.FadeCompleted or WaitCondition.ZoomCompleted or WaitCondition.RotateCompleted,
                EntityQuery: { } query
            } => hasAnimationCompleted(query, waitOperation.Condition),
            { Condition: WaitCondition.MediaCompleted, EntityQuery: { } mediaQuery }
                => isMediaCompleted(mediaQuery),
            _ => false
        };

        bool discard()
        {
            input.DiscardPending();
            return true;
        }

        bool hasActionCompleted(in EntityQuery query, WaitCondition condition)
        {
            foreach (Entity entity in World.Query(query))
            {
                bool busy = condition == WaitCondition.MovementCompleted
                    ? entity.IsAnimationActive(AnimationKind.Move)
                    : Builtins.IsBusy(entity);
                if (busy) { return false; }
            }
            return true;
        }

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
            if (entity is IMediaEntity { IsMediaPlaying: true, IsLooping: false })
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
        ActionCompleted,
        MovementCompleted,
        TextPage,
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
