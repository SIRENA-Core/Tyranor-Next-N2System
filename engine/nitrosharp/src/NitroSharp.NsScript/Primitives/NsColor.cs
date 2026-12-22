using System;
using System.Globalization;

namespace NitroSharp.NsScript;

public readonly record struct NsColor
{
    private NsColor(byte r, byte g, byte b)
    {
        R = r;
        G = g;
        B = b;
    }

    public byte R { get; }
    public byte G { get; }
    public byte B { get; }

    public static NsColor Black  => new(0, 0, 0);
    public static NsColor White => new(255, 255, 255);
    public static NsColor Red => new(255, 0, 0);
    public static NsColor Green => new(0, 128, 0);
    public static NsColor Blue => new(0, 0, 255);
    public static NsColor Gray => new(128, 128, 128);

    public static NsColor FromRgb(int rgb)
    {
        byte r = (byte)((rgb >> 16) & 255);
        byte g = (byte)((rgb >> 8) & 255);
        byte b = (byte)(rgb & 255);
        return new NsColor(r, g, b);
    }

    public static NsColor FromConstant(BuiltInConstant constant) => constant switch
    {
        BuiltInConstant.Black => Black,
        BuiltInConstant.White => White,
        BuiltInConstant.Whited => White,
        BuiltInConstant.Gray => Gray,
        BuiltInConstant.Red => Red,
        BuiltInConstant.Green => Green,
        BuiltInConstant.Blue => Blue,
        BuiltInConstant.Yellow => new NsColor(255, 255, 0),
        _ => throw ThrowHelper.ArgumentOutOfRange(nameof(constant))
    };

    /// <summary>
    /// Lenient like the original engine: quotes, whitespace, a "#" or "0x" prefix and any
    /// number of hex digits are accepted ("#00000" is black). Extra high digits are dropped,
    /// and text that is neither hex nor a color name reads as black.
    /// </summary>
    public static NsColor FromString(string colorString)
    {
        ReadOnlySpan<char> code = colorString.AsSpan().Trim().Trim('"').Trim();
        if (code.StartsWith("#")) { code = code[1..]; }
        else if (code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) { code = code[2..]; }

        if (code.Length > 0 && code.IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
        {
            ReadOnlySpan<char> low = code.Length > 6 ? code[^6..] : code;
            return FromRgb(int.Parse(low, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }

        return Enum.TryParse(code, true, out BuiltInConstant value) ? value switch
        {
            BuiltInConstant.White or BuiltInConstant.Whited or BuiltInConstant.Gray
                or BuiltInConstant.Red or BuiltInConstant.Green or BuiltInConstant.Blue
                or BuiltInConstant.Yellow => FromConstant(value),
            _ => Black
        } : Black;
    }
}
