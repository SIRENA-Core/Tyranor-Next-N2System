using System;
using System.Runtime.InteropServices;
using Veldrid;

namespace NitroSharp.Text;

[Flags]
internal enum TextRunFlags
{
    None = 0,
    RubyText = 1,
    Outline = 2,
    Vertical = 4
}

[StructLayout(LayoutKind.Auto)]
internal readonly struct TextRun
{
    public readonly ReadOnlyMemory<char> Text;
    public readonly ReadOnlyMemory<char> RubyText;
    public readonly FontFaceKey Font;
    public readonly PtFontSize FontSize;
    public readonly RgbaFloat Color;
    public readonly RgbaFloat OutlineColor;
    private readonly TextRunFlags Flags;

    public bool DrawOutline => (Flags & TextRunFlags.Outline) == TextRunFlags.Outline;
    public bool HasRubyText => (Flags & TextRunFlags.RubyText) == TextRunFlags.RubyText;

    public static TextRun Regular(
        ReadOnlyMemory<char> text,
        FontFaceKey font, PtFontSize ptFontSize,
        RgbaFloat color, RgbaFloat? outlineColor)
    {
        return new TextRun(
            font, ptFontSize,
            color, outlineColor,
            text, rubyText: default
        );
    }

    public static TextRun WithRubyText(
        ReadOnlyMemory<char> rubyBase, ReadOnlyMemory<char> rubyText,
        FontFaceKey font, PtFontSize ptFontSize,
        RgbaFloat color, RgbaFloat? outlineColor)
    {
        return new TextRun(
            font, ptFontSize,
            color, outlineColor,
            rubyBase, rubyText
        );
    }

    public TextRun WithText(ReadOnlyMemory<char> text)
        => new(Font, FontSize, Color, DrawOutline ? OutlineColor : null, text, RubyText, Vertical);

    public TextRun AsVertical()
        => new(Font, FontSize, Color, DrawOutline ? OutlineColor : null, Text, RubyText, true);

    public bool Vertical => (Flags & TextRunFlags.Vertical) != 0;

    private TextRun(
        FontFaceKey font, PtFontSize fontSize,
        RgbaFloat color, RgbaFloat? outlineColor,
        ReadOnlyMemory<char> text, ReadOnlyMemory<char> rubyText, bool vertical = false)
    {
        Font = font;
        FontSize = fontSize;
        Color = color;
        OutlineColor = outlineColor ?? default;
        Text = text;
        RubyText = rubyText;
        Flags = TextRunFlags.None;
        if (rubyText.Length > 0)
        {
            Flags |= TextRunFlags.RubyText;
        }
        if (outlineColor is not null)
        {
            Flags |= TextRunFlags.Outline;
        }
        if (vertical)
        {
            Flags |= TextRunFlags.Vertical;
        }
    }
}
