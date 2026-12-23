using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Primitives;

namespace NitroSharp;

internal sealed partial class Choice : Entity
{
    public const string MouseUsualName = "MouseUsual";
    public const string MouseOverName = "MouseOver";
    public const string MouseClickName = "MouseClick";
    public const string MouseLeaveName = "MouseLeave";

    private bool _initialized;

    public Choice(EntityName name, Entity? parent) : base(name, parent)
    {
    }

    public bool IsHighlighted { get; private set; }
    public bool IsPressed { get; private set; }

    public Entity? MouseUsual => TryGetChild(EntityName.Parse(MouseUsualName));
    public Entity? MouseOver => TryGetChild(EntityName.Parse(MouseOverName));
    public Entity? MouseClick => TryGetChild(EntityName.Parse(MouseClickName));
    public Entity? MouseLeave => TryGetChild(EntityName.Parse(MouseLeaveName));

    public void InitializeParts(World world)
    {
        if (_initialized) { return; }
        _initialized = true;
        AddPart(world, MouseUsualName, enabledOnSpawn: true);
        AddPart(world, MouseOverName, enabledOnSpawn: false);
        AddPart(world, MouseClickName, enabledOnSpawn: false);
        AddPart(world, MouseLeaveName, enabledOnSpawn: true);
    }

    private void AddPart(World world, string name, bool enabledOnSpawn)
    {
        var part = new BlankEntity(EntityName.Parse(name), this)
        {
            EnabledOnSpawn = enabledOnSpawn
        };
        world.AddEntity(part);
    }

    public void SetHighlighted(bool highlighted)
    {
        if (_initialized)
        {
            if (highlighted == IsHighlighted)
            {
                return;
            }

            IsHighlighted = highlighted;
            if (highlighted)
            {
                MouseUsual?.Disable();
                MouseClick?.Disable();
                if (MouseOver is { } mouseOver)
                {
                    ResetOpacity(mouseOver);
                    mouseOver.Enable();
                    StartProcessThreads(mouseOver);
                }
            }
            else
            {
                MouseOver?.Disable();
                MouseClick?.Disable();
                if (MouseUsual is { } mouseUsual)
                {
                    ResetOpacity(mouseUsual);
                    mouseUsual.Enable();
                }
                if (MouseLeave is { } mouseLeave) { StartProcessThreads(mouseLeave); }
            }
        }
        else
        {
            IsHighlighted = highlighted;
        }
    }

    public void SetPressed(bool pressed)
    {
        if (!_initialized)
        {
            IsPressed = pressed;
            return;
        }
        if (pressed == IsPressed) { return; }
        IsPressed = pressed;
        if (pressed)
        {
            MouseUsual?.Disable();
            MouseOver?.Disable();
            if (MouseClick is { } mouseClick)
            {
                ResetOpacity(mouseClick);
                mouseClick.Enable();
            }
        }
        else
        {
            MouseClick?.Disable();
            if (IsHighlighted)
            {
                MouseUsual?.Disable();
                MouseOver?.Enable();
            }
            else
            {
                MouseOver?.Disable();
                MouseUsual?.Enable();
            }
        }
    }

    private static void ResetOpacity(Entity group)
    {
        if (group is RenderItem item)
        {
            item.Color.SetAlpha(1.0f);
        }
        foreach (Entity entity in group.GetDescendants())
        {
            if (entity is RenderItem renderItem)
            {
                renderItem.Color.SetAlpha(1.0f);
            }
        }
    }

    private static void StartProcessThreads(Entity group)
    {
        if (group.TryGetChild(EntityName.Parse("button")) is Thread direct)
        {
            direct.Request(NsEntityAction.Start);
        }

        foreach (Entity entity in group.GetDescendants())
        {
            if (entity is Thread thread)
            {
                thread.Request(NsEntityAction.Start);
            }
        }
    }
}

internal readonly record struct ChoiceInputState(
    Vector2 PointerPosition,
    bool HasPointer,
    bool PointerPressed,
    bool PointerDown,
    bool Confirm,
    bool Left,
    bool Right,
    bool Up,
    bool Down,
    bool PointerMoved = false);

internal sealed partial class ChoiceController
{
    private static readonly EntityName s_mouseUsual = EntityName.Parse(Choice.MouseUsualName);
    private static readonly EntityName s_mouseOver = EntityName.Parse(Choice.MouseOverName);
    private static readonly EntityName s_mouseClick = EntityName.Parse(Choice.MouseClickName);
    private static readonly EntityName s_hit = EntityName.Parse("hit");
    private static readonly EntityName s_img = EntityName.Parse("img");

    private readonly World _world;
    private readonly RenderContext? _renderContext;
    private readonly Dictionary<(Choice Source, NsFocusDirection Direction), Choice> _nextFocus = new();
    // The choices each thread's select loop asked about: in the last full pass and in this one.
    // Other buttons on screen (a quick menu) belong to other loops.
    private readonly Dictionary<Thread, (List<Choice> Last, List<Choice> Current)> _polled = new();
    private Choice? _focused;
    private Choice? _hovered;
    private Choice? _activated;
    private long _lastFrameId = -1;
    private bool _processedFrameInput;
    private bool _pointerConsumed;
    private bool _clickUsed;

    /// <summary>Whether the last poll spent the click on a button.</summary>
    public bool TakeClickUsed()
    {
        bool used = _clickUsed;
        _clickUsed = false;
        return used;
    }

    public ChoiceController(World world, RenderContext? renderContext = null)
    {
        _world = world;
        _renderContext = renderContext;
    }

    public void SetNextFocus(in EntityQuery first, in EntityQuery second, NsFocusDirection direction)
    {
        Choice? source = ResolveChoice(first);
        Choice? target = ResolveChoice(second);
        if (source is null || target is null) { return; }
        _nextFocus[(source, direction)] = target;
    }

    public void SelectEnd()
    {
        _activated = null;
        _pointerConsumed = false;
    }

    public bool HandleInputEvents(in EntityQuery query, in ChoiceInputState input, long frameId)
    {
        if (frameId != _lastFrameId)
        {
            _lastFrameId = frameId;
            _processedFrameInput = false;
            _activated = null;
            // A pending click is only reported until it is used, so a new one is never stale.
            _pointerConsumed = false;
            Thread thread = GetCurrentThread();
            _polled[thread] = (_polled.TryGetValue(thread, out var passes) ? passes.Current : [], []);
            // Keep the MouseClick image up while the button is still held.
            if (!input.PointerDown)
            {
                foreach (Choice choice in EnumerateChoices(GetCurrentThread()))
                {
                    choice.SetPressed(false);
                }
            }
        }

        if (!_processedFrameInput)
        {
            _processedFrameInput = true;
            ProcessFrameInput(input);
        }

        Choice? queried = ResolveChoice(query);
        if (queried is not null && _polled.TryGetValue(GetCurrentThread(), out var polled)
            && !ContainsReference(polled.Current, queried))
        {
            polled.Current.Add(queried);
        }
        if (_activated is null) { return false; }
        if (queried is not null && ReferenceEquals(queried, _activated))
        {
            _activated = null;
            return true;
        }
        return false;
    }

    private void ProcessFrameInput(in ChoiceInputState input)
    {
        List<Choice> choices = EnumerateChoices(GetCurrentThread());
        if (_focused is not null
            && (!ContainsReference(choices, _focused) || !_focused.IsClickable || _focused.IsPassive))
        {
            _focused = null;
        }

        // Keyboard focus stays among the choices of the running loop.
        List<Choice> own = _polled.TryGetValue(GetCurrentThread(), out var passes)
            ? passes.Last.FindAll(c => ContainsReference(choices, c))
            : [];
        if (_focused is not null && own.Count > 0 && !ReferenceEquals(_focused, _hovered)
            && !ContainsReference(own, _focused))
        {
            _focused = null;
        }

        Choice? hovered = _hovered;
        bool pointerEvent = input.HasPointer && (input.PointerMoved || input.PointerPressed);
        if (pointerEvent && choices.Count > 0)
        {
            Vector2 designPosition = _renderContext is null
                ? input.PointerPosition
                : _renderContext.ScreenToDesign(input.PointerPosition);
            hovered = HitTest(choices, designPosition);
            if (!ReferenceEquals(hovered, _hovered))
            {
                _hovered = hovered;
                if (hovered is not null)
                {
                    _focused = hovered;
                }
                else if (_focused is not null && ContainsReference(choices, _focused))
                {
                    _focused = null;
                }
            }
        }
        else if (!input.HasPointer)
        {
            _hovered = null;
        }
        if (hovered is not null && !ContainsReference(choices, hovered))
        {
            hovered = null;
            _hovered = null;
        }
        if (hovered is not null)
        {
            _focused = hovered;
        }

        bool pointerLeftChoices = pointerEvent && hovered is null;
        if (_focused is null && !pointerLeftChoices)
        {
            _focused = FindFirstClickable(own.Count > 0 ? own : choices);
        }

        NsFocusDirection? direction = input.Left ? NsFocusDirection.Left
            : input.Right ? NsFocusDirection.Right
            : input.Up ? NsFocusDirection.Up
            : input.Down ? NsFocusDirection.Down
            : null;
        if (direction is { } dir && _focused is not null)
        {
            if (_nextFocus.TryGetValue((_focused, dir), out Choice? next)
                && ContainsReference(choices, next)
                && next.IsClickable
                && !next.IsPassive)
            {
                _focused = next;
                hovered = null;
                _hovered = null;
            }
        }

        Choice? highlighted = hovered ?? _focused;
        foreach (Choice choice in choices)
        {
            choice.SetHighlighted(ReferenceEquals(choice, highlighted));
        }

        if (input.PointerPressed && hovered is not null && !_pointerConsumed)
        {
            _pointerConsumed = true;
            _clickUsed = true;
            _activated = hovered;
            hovered.SetPressed(true);
        }
        else if (input.Confirm && !input.PointerPressed && _focused is not null)
        {
            _activated = _focused;
            _focused.SetPressed(true);
        }
    }

    private static Choice? FindFirstClickable(List<Choice> choices)
    {
        foreach (Choice choice in choices)
        {
            if (choice.IsClickable && !choice.IsPassive) { return choice; }
        }
        return null;
    }

    private static bool ContainsReference(List<Choice> choices, Choice choice)
    {
        foreach (Choice candidate in choices)
        {
            if (ReferenceEquals(candidate, choice)) { return true; }
        }
        return false;
    }

    private Thread GetCurrentThread() => _world.CurrentProcess.CurrentThread;

    private Choice? ResolveChoice(in EntityQuery query)
    {
        foreach (Entity entity in _world.Query(query))
        {
            Choice? choice = FindChoiceAncestor(entity);
            if (choice is not null) { return choice; }
        }
        return null;
    }

    private static Choice? FindChoiceAncestor(Entity? entity)
    {
        for (Entity? current = entity; current is not null; current = current.Parent)
        {
            if (current is Choice choice) { return choice; }
        }
        return null;
    }

    private static List<Choice> EnumerateChoices(Entity root)
    {
        var results = new List<Choice>();
        if (root is Choice rootChoice)
        {
            if (rootChoice.IsEffectivelyEnabled) { results.Add(rootChoice); }
            return results;
        }
        Walk(root, results);
        return results;

        static void Walk(Entity parent, List<Choice> results)
        {
            foreach (Entity child in parent.Children)
            {
                if (!child.IsEnabled) { continue; }
                if (child is Choice choice)
                {
                    if (!choice.IsEffectivelyEnabled) { continue; }
                    results.Add(choice);
                    continue;
                }
                Walk(child, results);
            }
        }
    }

    private Choice? HitTest(List<Choice> choices, Vector2 position)
    {
        Choice? best = null;
        int bestPriority = int.MinValue;
        foreach (Choice choice in choices)
        {
            if (!choice.IsClickable || choice.IsPassive) { continue; }
            foreach (RenderItem hitbox in HitAreas(choice))
            {
                if (!TryGetBounds(hitbox, out float x, out float y, out float width, out float height)
                    || position.X < x || position.X > x + width
                    || position.Y < y || position.Y > y + height)
                {
                    continue;
                }
                if (best is null || hitbox.Priority > bestPriority)
                {
                    best = choice;
                    bestPriority = hitbox.Priority;
                }
            }
        }
        return best;
    }

    // A "hit" or "img" child is the button's area. Without one, anything the script put
    // directly under MouseUsual counts, so a label beside a wider invisible rectangle is
    // clickable across the rectangle.
    private static List<RenderItem> HitAreas(Choice choice)
    {
        Entity? usual = choice.TryGetChild(s_mouseUsual);
        if ((usual?.TryGetChild(s_hit) ?? usual?.TryGetChild(s_img)) is RenderItem named)
        {
            return [named];
        }
        var areas = new List<RenderItem>();
        if (usual is RenderItem self)
        {
            areas.Add(self);
        }
        else if (usual is not null)
        {
            foreach (Entity child in usual.Children)
            {
                if (child is RenderItem item) { areas.Add(item); }
            }
        }
        if (areas.Count == 0 && (FirstRenderItem(usual)
            ?? FirstRenderItem(choice.TryGetChild(s_mouseOver))
            ?? FirstRenderItem(choice.TryGetChild(s_mouseClick))) is { } fallback)
        {
            areas.Add(fallback);
        }
        return areas;
    }

    private bool TryGetBounds(RenderItem hitbox, out float x, out float y, out float width, out float height)
    {
        x = y = width = height = 0;
        DesignSize size;
        try
        {
            size = hitbox.GetSize(_renderContext!);
        }
        catch
        {
            return false;
        }

        float scaleX = MathF.Abs(hitbox.Transform.Scale.X);
        float scaleY = MathF.Abs(hitbox.Transform.Scale.Y);
        if (scaleX <= 0.0f) { scaleX = 1.0f; }
        if (scaleY <= 0.0f) { scaleY = 1.0f; }
        x = hitbox.Transform.Position.X;
        y = hitbox.Transform.Position.Y;
        width = size.Width * scaleX;
        height = size.Height * scaleY;
        return width > 0 && height > 0;
    }

    private static RenderItem? FirstRenderItem(Entity? root)
    {
        if (root is null) { return null; }
        if (root is RenderItem item) { return item; }
        foreach (Entity child in root.Children)
        {
            if (child is RenderItem renderItem) { return renderItem; }
        }
        foreach (Entity child in root.Children)
        {
            RenderItem? nested = FirstRenderItem(child);
            if (nested is not null) { return nested; }
        }
        return null;
    }
}
