using System;
using System.Text;

namespace NitroSharp;

internal static class GameEncoding
{
    static GameEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static bool IsSupported(string? name)
    {
        return Normalize(name) is "shift_jis" or "utf-8" or "gbk" or "gb18030";
    }

    public static Encoding Get(string? name)
    {
        return Normalize(name) switch
        {
            "shift_jis" or "shift-jis" or "sjis" => Encoding.GetEncoding("shift-jis"),
            "utf-8" or "utf8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            "gbk" or "gb2312" or "cp936" => Encoding.GetEncoding(936),
            "gb18030" => Encoding.GetEncoding("gb18030"),
            var other => throw new NotSupportedException($"Unsupported script encoding '{other}'")
        };
    }

    private static string Normalize(string? name)
        => (name ?? "shift_jis").Trim().ToLowerInvariant();
}
