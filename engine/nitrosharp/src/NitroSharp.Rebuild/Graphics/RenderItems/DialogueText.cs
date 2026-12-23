using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using NitroSharp.Content;
using NitroSharp.Input;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;

namespace NitroSharp.Graphics;

internal enum PageStatus
{
    Waiting,
    RunCode,
    Done
}

/// <summary>What a save keeps of a <see cref="DialogueText"/>; the text itself is in the script.</summary>
internal sealed record DialogueTextState(
    DialogueBlockRef Block,
    FontSettings Font,
    uint MaxWidth,
    uint MaxHeight,
    int LineSpacing,
    int Events,
    float Revealed,
    bool Waiting,
    bool Done,
    bool NoLog,
    bool NoIcon,
    bool Instant);

/// <summary>LoadText: a dialogue block shown page by page while its thread is in WaitText.</summary>
internal sealed class DialogueText : RenderItem
{
    private const float IconFrameTime = 80.0f;

    private readonly TextRenderContext _textContext;
    private readonly DialoguePager _pager;
    private readonly TextLayout _layout;
    private readonly Action<VoiceSegment> _playVoice;
    private readonly Action<string> _log;
    private readonly StringBuilder _unlogged = new();
    private readonly List<AssetRef<Texture>> _icon = [];
    private float _revealed;
    private float _waited;
    private float _iconTime;
    private bool _waiting;
    private bool _done;
    private bool _iconRequested;
    private readonly FontSettings _font;
    private readonly uint _maxWidth;
    private readonly uint _maxHeight;
    private readonly int _lineSpacing;
    // Pager events taken so far: replaying as many rebuilds the page on load.
    private int _events;
    private readonly IconPathPattern _fallbackIcon;
    private float _glyphInterval = 25.0f;

    public DialogueText(
        EntityName name,
        Entity? parent,
        int priority,
        DialogueBlockRef block,
        List<DialogueStep> steps,
        TextRenderContext textContext,
        FontSettings fontSettings,
        uint maxWidth,
        uint maxHeight,
        int lineSpacing,
        IconPathPattern fallbackIcon,
        Action<VoiceSegment> playVoice,
        Action<string> log) : base(name, parent, priority)
    {
        Block = block;
        _font = fontSettings;
        _maxWidth = maxWidth;
        _maxHeight = maxHeight;
        _lineSpacing = lineSpacing;
        _pager = new DialoguePager(steps);
        _textContext = textContext;
        _layout = new TextLayout(maxWidth, maxHeight, lineSpacing > 0 ? lineSpacing : null,
            fontSettings.RubyFontSizeMultiplier);
        _fallbackIcon = fallbackIcon;
        _playVoice = playVoice;
        _log = log;
        EnabledOnSpawn = false;
    }

    public DialogueBlockRef Block { get; }
    public bool NoLog { get; private set; }
    public bool NoIcon { get; private set; }
    public bool Instant { get; private set; }

    public bool WaitingForInput => _waiting && FullyRevealed;
    public bool FullyRevealed => _revealed >= _layout.Glyphs.Length;
    public override bool IsBusy => !_done || base.IsBusy;

    public override bool Request(NsEntityAction action)
    {
        switch (action)
        {
            case NsEntityAction.NoLog: NoLog = true; return true;
            case NsEntityAction.NoIcon: NoIcon = true; return true;
            case NsEntityAction.NoTextAnimation: Instant = true; return true;
            default: return base.Request(action);
        }
    }

    /// <summary>Called once per frame by the waiting thread.</summary>
    public PageStatus Step(GameContext ctx, out CompiledDialogueBlockPart.CodeBlock? code)
    {
        code = null;
        if (_done) { return PageStatus.Done; }
        Enable();
        InputContext input = ctx.InputContext;
        bool skip = IsSkipping(ctx);
        LoadIcon(ctx);
        _glyphInterval = GlyphInterval(ctx.VM);

        if (_waiting)
        {
            bool advance = input.Consume(InputAction.Advance);
            if (advance) { input.DiscardPending(); }
            if (skip) { RevealAll(); }
            else if (!FullyRevealed)
            {
                if (advance) { RevealAll(); }
                return PageStatus.Waiting;
            }
            else if (!advance && !AutoAdvance(ctx)) { return PageStatus.Waiting; }
            _waiting = false;
        }

        while (true)
        {
            PagerEvent next = _pager.Next();
            _events++;
            switch (next.Kind)
            {
                case PagerEventKind.Clear:
                    _layout.Clear();
                    _revealed = 0;
                    break;
                case PagerEventKind.Text:
                    Append(ctx.GlyphRasterizer, next.Step);
                    break;
                case PagerEventKind.Voice:
                    if (!skip) { _playVoice(next.Step.Voice!); }
                    break;
                case PagerEventKind.Code:
                    code = next.Step.Code;
                    return PageStatus.RunCode;
                case PagerEventKind.Wait:
                    _waiting = true;
                    _waited = 0;
                    FlushLog();
                    if (Instant || skip) { RevealAll(); }
                    return PageStatus.Waiting;
                default:
                    _done = true;
                    return PageStatus.Done;
            }
        }
    }

    public DialogueTextState State => new(
        Block, _font, _maxWidth, _maxHeight, _lineSpacing,
        _events, _revealed, _waiting, _done, NoLog, NoIcon, Instant);

    /// <summary>
    /// Brings a freshly built text to a saved position. Voices and code blocks of the replayed
    /// part are not run again, and nothing is logged twice.
    /// </summary>
    public void Restore(GlyphRasterizer glyphRasterizer, DialogueTextState state)
    {
        while (_events < state.Events)
        {
            PagerEvent next = _pager.Next();
            _events++;
            switch (next.Kind)
            {
                case PagerEventKind.Clear:
                    _layout.Clear();
                    break;
                case PagerEventKind.Text:
                    Append(glyphRasterizer, next.Step);
                    break;
                case PagerEventKind.Wait:
                    _unlogged.Clear();
                    break;
                case PagerEventKind.End:
                    _events = state.Events;
                    break;
            }
        }
        _revealed = Math.Clamp(state.Revealed, 0, _layout.Glyphs.Length);
        Span<float> opacity = _layout.GetOpacityValuesMut(..);
        for (int i = 0; i < opacity.Length; i++) { opacity[i] = Math.Clamp(_revealed - i, 0, 1); }
        _waiting = state.Waiting;
        _done = state.Done;
        NoLog = state.NoLog;
        NoIcon = state.NoIcon;
        Instant = state.Instant;
    }

    private void Append(GlyphRasterizer glyphRasterizer, in DialogueStep step)
    {
        int start = _layout.Glyphs.Length;
        _layout.Append(glyphRasterizer, step.Runs.AsSpan());
        _layout.GetOpacityValuesMut(start..).Fill(0);
        foreach (TextRun run in step.Runs) { _unlogged.Append(run.Text.Span); }
    }

    private void FlushLog()
    {
        string text = _unlogged.ToString().Trim('\n');
        _unlogged.Clear();
        if (text.Length > 0 && !NoLog) { _log(text); }
    }

    private void RevealAll()
    {
        _revealed = _layout.Glyphs.Length;
        _layout.GetOpacityValuesMut(..).Fill(1);
    }

    // Milliseconds per character: #SYSTEM_text_speed runs from 0 (fastest) to 1000 (slowest).
    private static float GlyphInterval(NsScriptVM vm)
        => 15.0f + (vm.GetGlobal("SYSTEM_text_speed").AsNumber() ?? 0) * 0.1f;

    private bool AutoAdvance(GameContext ctx)
    {
        if (ctx.VM.GetGlobal("SYSTEM_text_auto").AsBool() != true) { return false; }
        _waited += ctx.DeltaTime;
        float perCharacter = ctx.VM.GetGlobal("SYSTEM_auto_wait_per_character").AsNumber() ?? 60;
        return _waited >= 1000 + perCharacter * _layout.Glyphs.Length;
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        _iconTime += ctx.DeltaTime;
        if (!FullyRevealed) { Reveal(ctx.DeltaTime, IsSkipping(ctx)); }
        _textContext.RequestGlyphs(_layout);
    }

    private static bool IsSkipping(GameContext ctx)
        => ctx.InputContext.SkipHeld || ctx.VM.GetGlobal("SYSTEM_skip").AsBool() == true;

    /// <summary>
    /// Types on. While skipping, whatever is there shows at once: a page is up for a single
    /// frame, and text before a code block for as long as the block runs, both too short to type.
    /// </summary>
    internal void Reveal(float milliseconds, bool skipping)
    {
        if (Instant || skipping)
        {
            RevealAll();
            return;
        }
        int from = (int)_revealed;
        _revealed = Math.Min(_revealed + milliseconds / _glyphInterval, _layout.Glyphs.Length);
        Span<float> opacity = _layout.GetOpacityValuesMut(from..);
        for (int i = 0; i < opacity.Length; i++)
        {
            opacity[i] = Math.Clamp(_revealed - (from + i), 0, 1);
        }
    }

    // "cg/…/name%04d.png#12": printf-style frame number starting at 1, then the frame count.
    // The script variable wins; the profile's icon covers flows that never set it.
    private void LoadIcon(GameContext ctx)
    {
        if (_iconRequested || NoIcon) { return; }
        _iconRequested = true;
        ConstantValue value = ctx.VM.GetGlobal("SYSTEM_text_icon_page");
        string pattern = value.IsString && value.AsString()!.Contains('#')
            ? value.AsString()!
            : $"{_fallbackIcon.FormatString}#{_fallbackIcon.IconCount}";
        foreach (string path in IconFrames(pattern))
        {
            if (ctx.Content.RequestTexture(path) is { } frame) { _icon.Add(frame); }
        }
    }

    internal static IEnumerable<string> IconFrames(string pattern)
    {
        int hash = pattern.LastIndexOf('#');
        int start = pattern.IndexOf('%');
        int end = start < 0 ? -1 : pattern.IndexOf('d', start);
        if (end < 0 || hash < end || !int.TryParse(pattern.AsSpan(hash + 1), out int count)) { yield break; }
        _ = int.TryParse(pattern.AsSpan(start + 1, end - start - 1), out int width);
        // The pattern can come from a script variable; keep a bad width from throwing.
        if ((uint)width > 32) { yield break; }
        for (int i = 1; i <= Math.Min(count, 100); i++)
        {
            yield return pattern[..start] + i.ToString("D" + width) + pattern[(end + 1)..hash];
        }
    }

    public override DesignSize GetSize(RenderContext ctx)
    {
        Rectangle<DesignPixel> bounds = _layout.BoundingBox;
        return _layout.Glyphs.Length == 0
            ? DesignSize.Zero
            : new DesignSize(MathF.Max(0, bounds.Right), MathF.Max(0, bounds.Bottom));
    }

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        if (_layout.GlyphRuns.Length > 0)
        {
            Matrix4x4 transform = rc.GetTransformMatrix(
                RenderTransform, GetSize(rc), useScaling: true, aligned: false, Pivot);
            var screen = new ScreenRectU(PointU<ScreenPixel>.Zero, rc.RenderResolution);
            _textContext.Render(rc, rc.MainBatch, _layout, transform, Vector2.Zero, screen, Color.A);
        }
        if (WaitingForInput && !NoIcon && _icon.Count > 0) { RenderIcon(ctx); }
    }

    // Where the next character would go: right of the last line that has something on it, level
    // with that line's tallest glyph (not a full stop, which sits low). A page may end in empty lines.
    internal static Vector2? AfterLastGlyph(TextLayout layout)
    {
        ReadOnlySpan<Line> lines = layout.Lines;
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            float top = float.PositiveInfinity;
            foreach (PositionedGlyph glyph in layout.Glyphs[lines[i].GlyphSpan])
            {
                if (!glyph.IsWhitespace) { top = MathF.Min(top, glyph.Position.Y); }
            }
            if (!float.IsPositiveInfinity(top)) { return new Vector2(lines[i].Right, top); }
        }
        return null;
    }

    private void RenderIcon(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        AssetRef<Texture> frame = _icon[(int)(_iconTime / IconFrameTime) % _icon.Count];
        Texture texture = rc.Content.Get(frame);
        var size = new DesignSize(texture.Width, texture.Height);
        float? x = ctx.VM.GetGlobal("SYSTEM_position_x_text_icon").AsNumber();
        float? y = ctx.VM.GetGlobal("SYSTEM_position_y_text_icon").AsNumber();
        // A script that names no position wants the icon after the last character.
        Vector2 end = (x ?? 0) == 0 && (y ?? 0) == 0 && AfterLastGlyph(_layout) is { } after
            ? new Vector2(Transform.Position.X, Transform.Position.Y) + after
            : default;
        var position = end != default ? new Vector3(end, 0) : new Vector3(x ?? 0, y ?? 0, 0);
        Transform placed = Transform.Default;
        placed.Position = position;
        var quad = QuadPrimitive.Create(
            size,
            rc.GetTransformMatrix(placed, size, useScaling: true, aligned: false),
            Vector2.Zero, Vector2.One, Vector4.One);
        rc.MainBatch.PushQuad(quad, texture, rc.WhiteTexture, default, BlendMode.Alpha, FilterMode.Linear, null);
    }

    public override void Dispose()
    {
        foreach (AssetRef<Texture> frame in _icon) { frame.Dispose(); }
        _icon.Clear();
    }
}
