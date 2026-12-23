using System.Numerics;
using System.Text;

namespace NitroSharp.Text;

/// <summary>
/// "@" fonts write vertically: the block is laid out horizontally and turned clockwise by
/// the script, so full-width characters have to be turned back.
/// </summary>
internal static class VerticalText
{
    // Brackets, dashes and ellipses keep the turn: that is their vertical form.
    private const string Turned = "ー—―‐－〜～…‥（）「」『』【】《》〈〉［］｛｝〔〕＝：；｜";

    public static bool IsUpright(Rune rune)
        => rune.Value >= 0x2000 && !(rune.IsBmp && Turned.Contains((char)rune.Value));

    /// <summary>
    /// Center of the turn when the script sets none for a block inside another item: the middle
    /// of the parent's top square. The column then comes down from the parent's top edge,
    /// whatever the length of the text; turning about the block's own middle would move longer
    /// texts above their parent.
    /// </summary>
    public static Vector2 ColumnPivot(float parentWidth) => new(parentWidth / 2.0f);

    /// <summary>Commas and full stops sit in the upper right corner of a vertical cell.</summary>
    public static bool IsCorneredPunctuation(Rune rune) => rune.Value is '、' or '。' or '，' or '．';
}
