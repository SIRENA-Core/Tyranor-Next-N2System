using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NitroSharp;

/// <summary>
/// The values of a game's system.ini that the engine itself has to supply. Keys and numbers are
/// ASCII; the comments and names are in the game's code page and are not needed, so no decoding.
/// </summary>
internal sealed class SystemIni
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public static SystemIni Empty { get; } = new();

    public static SystemIni Parse(Stream stream)
    {
        var ini = new SystemIni();
        using var reader = new StreamReader(stream, Encoding.Latin1);
        while (reader.ReadLine() is { } line)
        {
            int equals = line.IndexOf('=');
            if (equals <= 0 || line.TrimStart().StartsWith(';')) { continue; }
            ini._values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
        }
        return ini;
    }

    /// <summary>A whole number in the given range, or the fallback.</summary>
    public int Number(string key, int min, int max, int fallback)
        => _values.TryGetValue(key, out string? text) && int.TryParse(text, out int value)
            && value >= min && value <= max ? value : fallback;
}
