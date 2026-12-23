using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.NsScript;
using NitroSharp.Text;
using Veldrid;

namespace NitroSharp.Graphics;

internal sealed partial class TextBlock : RenderItem
{
    private readonly TextRenderContext _textContext;
    private readonly string _markup;
    private readonly FontSettings _fontSettings;
    private readonly uint? _maxWidth;
    private readonly uint? _maxHeight;
    private TextLayout? _layout;

    public TextBlock(
        EntityName name,
        Entity? parent,
        int priority,
        string markup,
        TextRenderContext textContext,
        FontSettings fontSettings,
        uint? maxWidth,
        uint? maxHeight,
        Action<string>? warnUnknownTag = null)
        : base(name, parent, priority)
    {
        _textContext = textContext;
        _markup = markup;
        _fontSettings = fontSettings;
        _maxWidth = maxWidth;
        _maxHeight = maxHeight;
        BuildLayout(warnUnknownTag);
    }

    private void BuildLayout(Action<string>? warnUnknownTag)
    {
        var runs = new List<TextRun>();
        try
        {
            Dialogue dialogue = Dialogue.Parse(_markup, _fontSettings, warnUnknownTag);
            foreach (DialogueSegment segment in dialogue.Segments)
            {
                if (segment is TextSegment textSegment)
                {
                    runs.AddRange(textSegment.TextRuns);
                }
            }
        }
        catch
        {
            RgbaFloat color = new(_fontSettings.DefaultTextColor);
            RgbaFloat? outline = _fontSettings.DefaultOutlineColor is { } outlineColor
                ? new RgbaFloat(outlineColor)
                : null;
            runs.Add(TextRun.Regular(
                _markup.AsMemory(),
                _fontSettings.DefaultFont,
                _fontSettings.DefaultFontSize,
                color,
                outline));
        }

        _layout = new TextLayout(
            _textContext.GlyphRasterizer,
            runs.ToArray(),
            maxWidth: _maxWidth,
            maxHeight: _maxHeight,
            fixedLineHeight: null,
            rubyFontSizeMultiplier: _fontSettings.RubyFontSizeMultiplier
        );
    }

    public override void Update(GameContext ctx)
    {
        base.Update(ctx);
        if (_layout is not null)
        {
            _textContext.RequestGlyphs(_layout);
        }
    }

    public override DesignSize GetSize(RenderContext ctx)
    {
        if (_layout is null) { return DesignSize.Zero; }
        Rectangle<DesignPixel> bounds = _layout.BoundingBox;
        return new DesignSize(MathF.Max(0.0f, bounds.Width), MathF.Max(0.0f, bounds.Height));
    }

    private Vector2? ColumnPivot(RenderContext ctx)
        => _fontSettings.Vertical && Transform.Rotation.Z != 0.0f && Parent is RenderItem parent
            ? VerticalText.ColumnPivot(parent.GetSize(ctx).ToVector2(), GetSize(ctx).Width)
            : null;

    public override void Render(GameContext ctx)
    {
        if (_layout is null || _layout.GlyphRuns.Length == 0) { return; }
        RenderContext renderContext = ctx.RenderContext;
        DesignSize size = GetSize(renderContext);
        Matrix4x4 transform = renderContext.GetTransformMatrix(
            RenderTransform,
            size,
            useScaling: true,
            aligned: false,
            Pivot ?? ColumnPivot(renderContext)
        );
        var rect = new ScreenRectU(PointU<ScreenPixel>.Zero, renderContext.RenderResolution);
        _textContext.Render(
            renderContext,
            renderContext.MainBatch,
            _layout,
            transform,
            Vector2.Zero,
            rect,
            Color.A
        );
    }
}
