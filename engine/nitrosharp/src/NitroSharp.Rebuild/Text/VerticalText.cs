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

    /// <summary>Commas and full stops sit in the upper right corner of a vertical cell.</summary>
    public static bool IsCorneredPunctuation(Rune rune) => rune.Value is '、' or '。' or '，' or '．';
}
