using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;

namespace NitroSharp.Graphics;

/// <summary>
/// CreateBacklog: the visible part of the history. Scripts fade it together with their
/// buttons, so it ignores its own opacity.
/// </summary>
internal sealed class BacklogView : RenderItem
{
    private readonly Backlog _backlog;
    private readonly TextRenderContext _textContext;
    private readonly FontSettings _font;
    private readonly List<TextLayout> _rows = [];
    private (int First, int Version) _built = (-1, -1);

    public BacklogView(
        EntityName name,
        Entity? parent,
        int priority,
        Backlog backlog,
        TextRenderContext textContext,
        FontSettings font,
        int rowCount,
        int rowHeight,
        int columns) : base(name, parent, priority)
    {
        _backlog = backlog;
        _textContext = textContext;
        _font = font;
        RowCount = Math.Max(1, rowCount);
        RowHeight = rowHeight;
        Columns = columns;
    }

    public int RowCount { get; }
    public int RowHeight { get; }
    public int Columns { get; }
    public Scrollbar? Scrollbar { get; set; }

    // Where a finger dragging the text was in the last frame, in design coordinates.
    private float? _dragY;

    /// <summary>
    /// A finger on the text drags it: downwards brings the older lines, a row per row height.
    /// The official scrollbar follows, being what holds the position.
    /// </summary>
    public void DragText(bool pressed, bool down, Vector2 pointer, DesignSize size)
    {
        var origin = new Vector2(Transform.Position.X, Transform.Position.Y);
        if (pressed)
        {
            Vector2 inside = pointer - origin;
            _dragY = inside.X >= 0 && inside.Y >= 0 && inside.X <= size.Width && inside.Y <= size.Height
                ? pointer.Y
                : null;
        }
        if (!down) { _dragY = null; }
        if (_dragY is not { } last || Scrollbar is not { } scrollbar || RowHeight <= 0) { return; }
        scrollbar.Value += (pointer.Y - last) / RowHeight * scrollbar.LineStep;
        _dragY = pointer.Y;
    }

    public override DesignSize GetSize(RenderContext ctx)
        => new(Columns * (_font.DefaultFontSize.Value.Value / 64.0f), RowCount * RowHeight);

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        IReadOnlyList<string> lines = _backlog.Lines(Columns);
        if (Scrollbar is { } scrollbar)
        {
            int hidden = Math.Max(1, lines.Count - RowCount);
            scrollbar.LineStep = 1.0f / hidden;
            scrollbar.PageStep = (float)RowCount / hidden;
        }
        int first = Backlog.FirstLine(lines.Count, RowCount, Scrollbar?.Value ?? 0);
        if (_built != (first, _backlog.Version))
        {
            _built = (first, _backlog.Version);
            _rows.Clear();
            for (int i = first; i < Math.Min(lines.Count, first + RowCount); i++)
            {
                TextRun run = TextRun.Regular(
                    lines[i].AsMemory(), _font.DefaultFont, _font.DefaultFontSize,
                    new RgbaFloat(_font.DefaultTextColor),
                    _font.DefaultOutlineColor is { } outline && outline != _font.DefaultTextColor
                        ? new RgbaFloat(outline) : null);
                _rows.Add(new TextLayout(ctx.GlyphRasterizer, new[] { run }));
            }
        }
        foreach (TextLayout row in _rows) { _textContext.RequestGlyphs(row); }
    }

    public override void Render(GameContext ctx)
    {
        RenderContext rc = ctx.RenderContext;
        var screen = new ScreenRectU(PointU<ScreenPixel>.Zero, rc.RenderResolution);
        Matrix4x4 transform = rc.GetTransformMatrix(RenderTransform, GetSize(rc), useScaling: true, aligned: false);
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].GlyphRuns.Length == 0) { continue; }
            _textContext.Render(rc, rc.MainBatch, _rows[i], transform, new Vector2(0, i * RowHeight), screen, 1.0f);
        }
    }
}
