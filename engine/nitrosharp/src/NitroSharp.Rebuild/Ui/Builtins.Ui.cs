using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.Common;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;

namespace NitroSharp;

internal sealed partial class Builtins
{
    private readonly List<Scrollbar> _scrollbars = [];
    private readonly List<BacklogView> _backlogViews = [];
    private readonly List<Entity> _disused = [];
    private Process? _disusedOf;
    private bool _animated;
    private bool _presentRequested;

    /// <summary>Text history, part of the state of a save slot.</summary>
    internal Backlog Backlog { get; } = new();

    /// <summary>Whether an animation was started since the last call; paces loops without Wait.</summary>
    internal bool TakeAnimated() => Take(ref _animated);

    /// <summary>Whether the script asked for the frame to be shown (Draw).</summary>
    internal bool TakePresentRequest() => Take(ref _presentRequested);

    private static bool Take(ref bool flag)
    {
        bool value = flag;
        flag = false;
        return value;
    }

    public override void Draw() => _presentRequested = true;

    public override int CreationMark => RenderItem.NextCreationId;

    private static bool IsWildcard(in EntityQuery query)
    {
        foreach (EntityQueryPart part in query.Parts)
        {
            if (part.Pattern.ContainsWildcard) { return true; }
        }
        return false;
    }

    /// <summary>Voice line of the dialogue text being shown; the audio side plays it.</summary>
    partial void PlayDialogueVoice(VoiceSegment voice);

    /// <summary>Per frame, before the scripts run: scrollbars follow the pointer.</summary>
    internal void UpdatePointerControls()
    {
        InputContext input = _ctx.InputContext;
        for (int i = _backlogViews.Count - 1; i >= 0; i--)
        {
            BacklogView view = _backlogViews[i];
            if (!IsAttached(view))
            {
                _backlogViews.RemoveAt(i);
                continue;
            }
            if (view.IsEffectivelyEnabled)
            {
                view.DragText(
                    input.PointerPressed,
                    input.PointerDown,
                    _ctx.RenderContext.ScreenToDesign(input.PointerPosition),
                    view.GetSize(_ctx.RenderContext));
            }
        }
        for (int i = _scrollbars.Count - 1; i >= 0; i--)
        {
            Scrollbar scrollbar = _scrollbars[i];
            if (!IsAttached(scrollbar))
            {
                _scrollbars.RemoveAt(i);
                continue;
            }
            if (scrollbar.Parent is { IsEffectivelyEnabled: false }) { continue; }
            if (!input.PointerPressed && !scrollbar.Held) { continue; }
            DesignSize size = scrollbar.GetSize(_ctx.RenderContext);
            scrollbar.Drag(
                input.PointerPressed,
                input.PointerDown,
                _ctx.RenderContext.ScreenToDesign(input.PointerPosition),
                new Vector2(size.Width, size.Height));
        }
    }

    /// <summary>Per frame, after the scripts ran: destroy disused entities that have finished.</summary>
    internal void DestroyIdleEntities()
    {
        if (!ReferenceEquals(_disusedOf, _world.MainProcess))
        {
            // A load brought another world, with entities that were already marked.
            _disusedOf = _world.MainProcess;
            CollectDisused(_disusedOf, _disused);
        }
        for (int i = _disused.Count - 1; i >= 0; i--)
        {
            Entity entity = _disused[i];
            bool attached = IsAttached(entity);
            if (attached && entity is IMediaEntity media)
            {
                if (!media.IsMediaFinished) { continue; }
                _world.RetireMedia(media);
            }
            else if (attached)
            {
                if (IsBusy(entity)) { continue; }
                _world.DestroyEntity(entity);
            }
            _disused.RemoveAt(i);
        }
    }

    internal static void CollectDisused(Process process, List<Entity> disused)
    {
        disused.Clear();
        foreach (Entity entity in process.GetDescendants())
        {
            if (entity.DestroyWhenIdle) { disused.Add(entity); }
        }
    }

    private static bool IsAttached(Entity entity)
    {
        for (Entity current = entity; current.Parent is { } parent; current = parent)
        {
            if (!ReferenceEquals(parent.TryGetChild(current.Name), current)) { return false; }
        }
        return true;
    }

    internal static bool IsBusy(Entity entity)
    {
        foreach (Entity node in entity.DescendantsAndSelf())
        {
            if (node.IsBusy) { return true; }
        }
        return false;
    }

    private void ForEachItem(in EntityQuery query, Action<RenderItem> action)
    {
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf())
            {
                if (node is RenderItem item) { action(item); }
            }
        }
    }

    public override void LoadColor(in EntityPath entityPath, uint width, uint height, NsColor color)
    {
        if (ResolveEntityPath(entityPath, out EntityName name, out Entity? parent))
        {
            var texture = SpriteTexture.SolidColor(color.ToRgbaFloat(), new DesignSizeU(width, height));
            _world.AddEntity(new Image(name, parent, texture));
        }
    }

    public override void CreateAlphaMask(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, string imagePath, bool inheritTransform)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) { return; }
        if (_ctx.Content.RequestTexture(imagePath) is not { } texture)
        {
            WarnMissingTexture(imagePath);
            return;
        }
        _world.AddEntity(new AlphaMask(name, parent, priority, imagePath, texture) { IsContainer = inheritTransform })
            .WithPosition(_ctx.RenderContext, x, y);
    }

    public override void CreateEffect(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, uint width, uint height, string effectName)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) { return; }
        effectName = effectName.Trim();
        var size = new DesignSize(width, height);
        RenderItem effect;
        if (ParticleSettings.For(effectName, EffectVariable) is { } particles)
        {
            effect = new ParticleEffect(name, parent, priority, size, particles, _ctx.Content);
        }
        else
        {
            if (!BackdropEffect.IsKnown(effectName)) { WarnUnsupported($"CreateEffect {effectName}"); }
            effect = new BackdropEffect(name, parent, priority, size, effectName,
                EffectVariable("lens_curvature").AsNumber() ?? 1000, EffectVariable("lens_distance").AsNumber() ?? 10);
        }
        _world.AddEntity(effect).WithPosition(_ctx.RenderContext, x, y);

        ConstantValue EffectVariable(string variable) => _ctx.VM.GetGlobal("SYSTEM_effect_" + variable);
    }

    public override void CreateStencil(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y, int threshold, string imagePath, bool inheritTransform)
    {
        if (!ResolveEntityPath(entityPath, out EntityName name, out Entity? parent)) { return; }
        if (_ctx.Content.RequestTexture(imagePath) is not { } texture)
        {
            WarnMissingTexture(imagePath);
            return;
        }
        _world.AddEntity(new AlphaMask(name, parent, priority, imagePath, texture, Math.Clamp(threshold, 1, 255))
            { IsContainer = inheritTransform })
            .WithPosition(_ctx.RenderContext, x, y);
    }

    public override void DrawEffect(in EntityQuery query, TimeSpan duration, string effect, NsRational startAmplitude, NsRational endAmplitude, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        DistortionKind kind = Distortion.Parse(effect);
        if (kind == DistortionKind.None && effect.Trim() is { Length: > 0 } name) { WarnUnsupported($"DrawEffect {name}"); }
        ForEachItem(query, item => item.Distortion = kind == DistortionKind.None
            ? null
            : new Distortion(kind, startAmplitude.Rebase(1.0f), endAmplitude.Rebase(1.0f), duration, easeFunction));
        _animated = true;
        // The distortion goes on afterwards, so it is the time that is waited for.
        if (waitTimeout > TimeSpan.Zero) { Wait(waitTimeout); }
    }

    public override void BoxBlur(in EntityQuery query, uint nbPasses)
        => ForEachItem(query, item => item.BlurRadius = nbPasses);

    public override void Grayscale(in EntityQuery query)
        => ForEachItem(query, item => item.Tone = NsTone.Monochrome);

    public override void BeginTransition(in EntityQuery query, TimeSpan duration, NsRational srcFadeAmount, NsRational dstFadeAmount, NsRational feather, NsEaseFunction easeFunction, string maskFileName, TimeSpan waitTimeout)
    {
        float from = srcFadeAmount.Rebase(1.0f), to = dstFadeAmount.Rebase(1.0f), width = feather.Rebase(1.0f);
        bool hasRule = maskFileName.Length > 0 && !maskFileName.Equals("null", StringComparison.OrdinalIgnoreCase);
        ForEachItem(query, item => item.SetTransition(new TransitionEffect(
            from, to, width, duration, easeFunction,
            hasRule ? _ctx.Content.RequestTexture(maskFileName) : null)));
        _animated = true;
        WaitOpt(Thread.WaitCondition.ActionCompleted, query, waitTimeout);
    }

    public override void BezierMove(in EntityQuery query, TimeSpan duration, CompositeBezier curve, NsEaseFunction easeFunction, bool wait)
    {
        foreach (Entity entity in Query(query))
        {
            foreach (Entity node in entity.DescendantsAndSelf(selfFirst: false))
            {
                (node as RenderItem)?.BezierMove(_ctx.RenderContext, curve, duration, easeFunction);
            }
        }
        _animated = true;
        if (wait) { WaitOpt(Thread.WaitCondition.MovementCompleted, query, duration); }
    }

    public override void Shake(in EntityQuery query, TimeSpan duration, NsCoordinate startX, NsCoordinate startY, NsCoordinate endX, NsCoordinate endY, uint freq, NsEaseFunction easeFunction, TimeSpan waitTimeout)
    {
        var start = new Vector2(Amplitude(startX), Amplitude(startY));
        var end = new Vector2(Amplitude(endX), Amplitude(endY));
        ForEachItem(query, item => item.Shake(duration, start, end, easeFunction));
        _animated = true;
        WaitOpt(Thread.WaitCondition.ActionCompleted, query, waitTimeout);

        static float Amplitude(NsCoordinate c) => c.Kind == NsCoordinateKind.Value ? c.Value.pos : 0;
    }

    public override void SetVertex(in EntityQuery query, NsCoordinate x, NsCoordinate y)
    {
        foreach (Entity entity in Query(query))
        {
            if (entity is not RenderItem item) { continue; }
            DesignSize size = item.GetSize(_ctx.RenderContext);
            item.Pivot = new Vector2(Axis(x, size.Width), Axis(y, size.Height));
        }

        static float Axis(NsCoordinate c, float extent) => c switch
        {
            { Kind: NsCoordinateKind.Value, Value: var value } => value.pos,
            { Kind: NsCoordinateKind.Alignment, Alignment: NsAlignment.Center } => extent / 2,
            { Kind: NsCoordinateKind.Alignment, Alignment: NsAlignment.Right or NsAlignment.Bottom } => extent,
            _ => 0
        };
    }

    public override void WaitAction(in EntityQuery query, TimeSpan? timeout)
    {
        CurrentThread.Wait(new Thread.WaitOperation(
            Thread.WaitCondition.ActionCompleted, query,
            timeout is { } t ? Clock.Elapsed + t : null));
    }

    public override void WaitFade(in EntityQuery query, TimeSpan? timeout)
        => CurrentThread.Wait(new Thread.WaitOperation(
            Thread.WaitCondition.FadeCompleted, query,
            timeout is { } t ? Clock.Elapsed + t : null));

    public override void WaitMove(in EntityQuery query)
        => CurrentThread.Wait(new Thread.WaitOperation(Thread.WaitCondition.MovementCompleted, query, null));

    public override void CreateScrollbar(in EntityPath path, int priority, int x1, int y1, int x2, int y2, NsRational initialValue, NsScrollDirection scrollDirection, string knobImage)
    {
        if (!ResolveEntityPath(path, out EntityName name, out Entity? parent)) { return; }
        var scrollbar = new Scrollbar(
            name, parent, priority,
            new Vector2(x1, y1), new Vector2(x2, y2),
            initialValue.Rebase(1.0f),
            knobImage, GetSpriteTexture(knobImage));
        _world.AddEntity(scrollbar);
        _scrollbars.Add(scrollbar);
    }

    public override void SetScrollbar(in EntityQuery scrollbar, in EntityQuery parent)
    {
        // A scrollbar linked to itself only reports its value.
        if (_world.Query(scrollbar) is [Scrollbar bar, ..] && _world.Query(parent) is [BacklogView view, ..])
        {
            view.Scrollbar = bar;
        }
    }

    public override float GetScrollbarValue(in EntityQuery scrollbarEntity)
        => _world.Query(scrollbarEntity) is [Scrollbar bar, ..] ? bar.Value : 0;

    public override void SetScrollSpeed(in EntityQuery query, int speed)
    {
        if (_world.Query(query) is [Scrollbar bar, ..]) { bar.ScrollSpeed = speed; }
    }

    public override void CreateBacklog(in EntityPath path, int priority)
    {
        if (!ResolveEntityPath(path, out EntityName name, out Entity? parent)) { return; }
        int number(string variable, int fallback)
            => (int)(VM.GetGlobal(variable).AsNumber() ?? fallback);
        var view = new BacklogView(
            name, parent, priority, Backlog, _ctx.RenderContext.Text, _ctx.FontSettings,
            number("SYSTEM_backlog_row_max", 16),
            number("SYSTEM_backlog_row_interval", 30),
            columns: _ctx.SystemIni.Number("word_in_row", 8, 200, fallback: 32));
        view.Transform.Position = new Vector3(
            number("SYSTEM_backlog_position_x", 0), number("SYSTEM_backlog_position_y", 0), 0);
        _world.AddEntity(view);
        _backlogViews.Add(view);
    }

    public override void SetBacklog(string text) => Backlog.Add(text);

    public override void ClearBacklog() => Backlog.Clear();

    private void LogDialogue(string text)
    {
        Backlog.Add(text);
        _ctx.VM.SystemVariables.LastText = ConstantValue.String(text);
    }

    public override void LoadText(string subroutineName, in EntityPath boxName, string blockName, uint maxWidth, uint maxHeight, int letterSpacing, int lineSpacing)
    {
        if (VM.FindDialogueBlock(ref CurrentThread.State, subroutineName, blockName) is not { } block)
        {
            _log.Warn($"LoadText: no block '{blockName}' in '{subroutineName}'.");
            return;
        }
        if (!ResolveEntityPath(boxName, out EntityName name, out Entity? parent)) { return; }

        DialogueText text = NewDialogueText(
            name, parent!,
            parent is RenderItem box ? box.Priority : 0,
            block, _ctx.FontSettings,
            maxWidth, maxHeight, lineSpacing);
        StartAtWindow(text, parent);
        _world.AddEntity(text);
        text.SetAlias(EntityAlias.Parse(blockName));
    }

    // Positions are absolute once set, so loaded text starts where its window is.
    // Later moves by an offset, or to a coordinate relative to the parent, then stay inside it.
    internal static void StartAtWindow(RenderItem text, Entity? parent)
    {
        if (parent is RenderItem window) { text.Transform.Position = window.Transform.Position; }
    }

    internal DialogueText NewDialogueText(
        EntityName name, Entity parent, int priority, in DialogueBlockRef block, FontSettings font,
        uint maxWidth, uint maxHeight, int lineSpacing)
        => new(
            name, parent, priority, block,
            DialogueScript.Build(block, font),
            _ctx.RenderContext.Text,
            font,
            maxWidth, maxHeight, lineSpacing,
            _ctx.Profile.IconPathPatterns.WaitPage,
            voice => PlayDialogueVoice(voice),
            LogDialogue);

    public override void WaitText(in EntityQuery query, TimeSpan timeout)
    {
        if (_world.Query(query) is not [DialogueText, ..]) { return; }
        CurrentThread.Wait(new Thread.WaitOperation(
            Thread.WaitCondition.TextPage, query,
            timeout > TimeSpan.Zero ? Clock.Elapsed + timeout : null));
    }
}
