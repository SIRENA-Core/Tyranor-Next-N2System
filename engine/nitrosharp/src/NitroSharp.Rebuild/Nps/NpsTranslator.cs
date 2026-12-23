using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace NitroSharp.Nps;

/// <summary>Where a text window ("BOX") stands, from textbox.ini.</summary>
internal readonly record struct NpsBox(int Left, int Top, int Width, int Height)
{
    public static NpsBox Default => new(40, 400, 720, 180);
}

/// <summary>
/// Turns an NPS script into NSS. NPS is one stream of text with tags in it: pictures are set up out of
/// sight and appear with the next "wipe", text runs on until the window is full and stops at every
/// "k". The generated code calls the functions of nps.nss for all of that.
/// </summary>
internal sealed class NpsTranslator
{
    internal const int LineHeight = 34;
    private const int CharacterWidth = 22;
    private const int Margin = 10;

    private readonly Encoding _encoding;
    private readonly IReadOnlyList<NpsBox> _boxes;
    private readonly Func<byte[], string?> _findImage;
    private readonly Func<byte[], string?> _findSound;
    private readonly Action<string> _warn;

    private readonly StringBuilder _code = new();
    private readonly List<string> _pending = [];
    // The page being put together: finished stops, and the piece since the last one.
    private readonly StringBuilder _page = new();
    private readonly StringBuilder _piece = new();
    private double _pageCells, _pieceCells;
    private NpsBox _box = NpsBox.Default;
    private int _blocks;
    private bool _ended;

    private NpsTranslator(
        Encoding encoding, IReadOnlyList<NpsBox> boxes,
        Func<byte[], string?> findImage, Func<byte[], string?> findSound, Action<string> warn)
    {
        _encoding = encoding;
        _boxes = boxes;
        _findImage = findImage;
        _findSound = findSound;
        _warn = warn;
    }

    /// <param name="script">The script as stored; its text is in <paramref name="encoding"/>.</param>
    /// <param name="findImage">
    /// Path of a picture by the bytes of its bare name (see <see cref="NpsTag.FileNames"/>), null when there is none.
    /// </param>
    /// <param name="findSound">Same for sounds.</param>
    public static string Translate(
        string name, byte[] script, Encoding encoding, IReadOnlyList<NpsBox> boxes,
        Func<byte[], string?> findImage, Func<byte[], string?> findSound, Action<string>? warn = null)
    {
        var translator = new NpsTranslator(encoding, boxes, findImage, findSound, warn ?? (_ => { }));
        return translator.Run(name, script);
    }

    private string Run(string name, byte[] script)
    {
        _code.Append("#include \"nss/nps.nss\"\n\nchapter main\n{\n");
        Line($"$GameName = {Quote(name)};");
        SetBox(0);
        int position = 0;
        while (position < script.Length && !_ended)
        {
            if (script[position] == (byte)'<' && FindTagEnd(script, position) is var end && end > 0)
            {
                Tag(script.AsSpan(position + 1, end - position - 1));
                position = end + 1;
                continue;
            }
            int start = position++;
            // '<' is never the second byte of a character, in Shift-JIS or GBK.
            while (position < script.Length && script[position] != (byte)'<') { position++; }
            Text(_encoding.GetString(script, start, position - start));
        }
        EndPage();
        // Pictures set up for a wipe that never came must not leak into the next script.
        FlushPending();
        _code.Append("}\n");
        return _code.ToString();
    }

    private static int FindTagEnd(byte[] script, int start)
    {
        if (script.AsSpan(start).StartsWith("<!"u8))
        {
            // A comment may enclose another tag: <!--<bgm src="x">>, with or without "--" at the end.
            int depth = 0;
            for (int i = start; i < script.Length; i++)
            {
                if (script[i] == (byte)'<') { depth++; }
                else if (script[i] == (byte)'>' && --depth == 0) { return i; }
            }
            return -1;
        }
        bool quoted = false;
        for (int i = start + 1; i < script.Length; i++)
        {
            switch (script[i])
            {
                case (byte)'"': quoted = !quoted; break;
                case (byte)'>' when !quoted: return i;
                // A quote left open: the tag ends at the first '>' after all.
                case (byte)'<' or (byte)'\r' or (byte)'\n' when quoted: return Array.IndexOf(script, (byte)'>', start);
            }
        }
        return -1;
    }

    private void Tag(ReadOnlySpan<byte> content)
    {
        NpsTag tag = NpsTag.Parse(content);
        switch (tag.Name)
        {
            case "k": Stop(); break;
            case "p": EndPage(); break;
            case "br": _piece.Append("<BR>"); _pieceCells = NextLine(_pageCells + _pieceCells) - _pageCells; break;
            case "r": _piece.Append($"<RUBY text=\"{Clean(tag.Text("alt", _encoding)).Replace('"', '”')}\">"); break;
            case "/r": _piece.Append("</RUBY>"); break;
            case "font" or "/font" or "i" or "/i" or "b" or "/b": break;
            case "box": EndPage(); SetBox(tag.Number("type", 0)); break;
            // Everything but the background goes, with the next wipe.
            case "clear": _pending.Add("NpsClear();"); break;
            case "background": Picture(tag, "NpsBackground", 100, 100); break;
            case "layer": Layer(tag); break;
            case "bustup": Bustup(tag); break;
            case "wipe": Wipe(tag); break;
            case "wait": EndPage(); Line($"NpsWait({tag.Number("time", 0) * 100});"); break;
            case "whiteout": EndPage(); Line($"NpsWhiteout({tag.Number("time", 1) * 100});"); break;
            case "bgm": Sound(tag, music: true); break;
            case "se": Sound(tag, music: false); break;
            case "a":
                EndPage();
                FlushPending();
                // By way of a variable: a literal name would compile the whole game at once.
                Line($"$NpsNext = {Quote($"nss/{tag.Text("href", NpsTag.FileNames).TrimStart('#')}.nss")};");
                Line("call_chapter $NpsNext;");
                _ended = true;
                break;
            case "scroll":
                EndPage();
                Line("NpsCredits();");
                _ended = true;
                break;
            case "end": EndPage(); _ended = true; break;
            // The original engine accepts these and does nothing with them.
            case "movie" or "marker" or "starttimer": break;
            case "" or "!": break;
            case var other when other.StartsWith('!'): break;
            case var other: _warn($"unknown tag <{other}>"); break;
        }
    }

    private void Text(string text)
    {
        // Line ends only format the file. The text itself flows on.
        foreach (char c in Clean(text))
        {
            _piece.Append(c);
            _pieceCells += c < 0x80 ? 0.5 : 1;
            // Longer than a whole window: the original stops when it is full and goes on in an empty one.
            if (_pieceCells >= Capacity && !InsideRuby()) { Stop(); }
        }
    }

    private bool InsideRuby()
    {
        string piece = _piece.ToString();
        return piece.LastIndexOf("<RUBY", StringComparison.Ordinal) > piece.LastIndexOf("</RUBY", StringComparison.Ordinal);
    }

    // Characters that mean something inside a dialogue block become their wide forms.
    private static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            result.Append(c switch
            {
                '\r' or '\n' or '\0' => "",
                '{' => "｛",
                '}' => "｝",
                '<' => "＜",
                '>' => "＞",
                '[' => "［",
                ']' => "］",
                '/' => "／",
                _ => c.ToString()
            });
        }
        return result.ToString();
    }

    // The line breaker may move a character or two down, so a cell per line stays free.
    private int LineCells => Math.Max(1, (_box.Width - 2 * Margin) / CharacterWidth - 1);
    private int Capacity => LineCells * Math.Max(1, _box.Height / LineHeight);
    private double NextLine(double cells) => (Math.Floor(cells / LineCells) + 1) * LineCells;

    /// <summary>&lt;k&gt;: the reader is waited for, then the text goes on behind what is there.</summary>
    private void Stop()
    {
        if (_piece.Length == 0) { return; }
        if (_pageCells > 0 && _pageCells + _pieceCells > Capacity)
        {
            _page.Append("\n\n");
            _pageCells = 0;
        }
        _page.Append(_piece).Append("<k>");
        _pageCells += _pieceCells;
        _piece.Clear();
        _pieceCells = 0;
    }

    private void EndPage()
    {
        if (_pieceCells > 0) { Stop(); }
        else if (_piece.Length > 0)
        {
            // Only sounds.
            _page.Append(_piece);
            _piece.Clear();
        }
        if (_page.Length == 0) { return; }
        if (_pageCells == 0)
        {
            _code.Append('\t').Append(_page.Replace("{", "").Replace("}", "")).Append('\n');
        }
        else
        {
            string block = $"text{++_blocks:D5}";
            _code.Append($"<PRE @NpsBox>\n[{block}]\n{_page}\n</PRE>\n\tNpsText();\n");
        }
        _page.Clear();
        _pageCells = 0;
    }

    private void SetBox(int type)
    {
        if (type < 0 || type >= _boxes.Count)
        {
            if (type != 0) { _warn($"unknown box type {type}"); }
            _box = NpsBox.Default;
        }
        else { _box = _boxes[type]; }
        Line($"NpsSetBox({_box.Left},{_box.Top},{_box.Width},{_box.Height});");
    }

    private void Layer(NpsTag tag)
    {
        // Number 1 lies behind the figures, 2 and 3 in front of them.
        int number = Math.Clamp(tag.Number("num", 2), 1, 3);
        Picture(tag, $"NpsLayer{number}", number == 1 ? 110 : 300 + number * 10, tag.Number("transparent", 100));
    }

    private void Picture(NpsTag tag, string entity, int priority, int opacity)
    {
        if (IsOff(tag))
        {
            _pending.Add($"Delete(\"{entity}\");");
            return;
        }
        string source = tag.Text("src", NpsTag.FileNames);
        opacity = Math.Clamp(opacity, 0, 100) * 10;
        if (source.StartsWith('#'))
        {
            _pending.Add($"NpsColor(\"{entity}\",{priority},{Quote(source)},{opacity});");
        }
        else if (Find(_findImage, tag.Bytes("src")) is { } path)
        {
            _pending.Add($"NpsPicture(\"{entity}\",{priority},{Quote(path)},{opacity});");
        }
    }

    private void Bustup(NpsTag tag)
    {
        // Each place holds one figure, centred on it and standing on the lower edge.
        (string entity, int priority, int center) = tag.Text("align", NpsTag.FileNames).ToLowerInvariant() switch
        {
            "center" => ("NpsCenter", 210, 400),
            "right" => ("NpsRight", 220, 560),
            _ => ("NpsLeft", 200, 240)
        };
        if (IsOff(tag))
        {
            _pending.Add($"Delete(\"{entity}\");");
            return;
        }
        byte[] name = [.. tag.Bytes("name"), (byte)'_', .. tag.Bytes("face")];
        if (Find(_findImage, name) is { } path)
        {
            _pending.Add($"NpsFigure(\"{entity}\",{priority},{center},{Quote(path)});");
        }
    }

    private void Wipe(NpsTag tag)
    {
        EndPage();
        // "noize" and the other effects fade as well; the scripts use them with no time, as a cut.
        int time = tag.Number("time", 10) * 100;
        Line($"NpsWipeBegin({time});");
        FlushPending();
        Line($"NpsWipeEnd({time});");
    }

    private void Sound(NpsTag tag, bool music)
    {
        string kind = music ? "Music" : "Sound";
        string mode = tag.Text("mode", NpsTag.FileNames).ToLowerInvariant();
        int time = tag.Number("time", 20) * 100;
        string? call = mode switch
        {
            "off" => $"NpsStop{kind}(0);",
            "fadeout" => $"NpsStop{kind}({time});",
            "on" or "fadein" => Find(_findSound, tag.Bytes("src")) is { } path
                ? $"NpsPlay{kind}({Quote(path)},{(mode == "on" ? 0 : time)}," +
                  $"{(tag.Text("option", NpsTag.FileNames).ToLowerInvariant() is "loop" or "random" ? "true" : "false")});"
                : null,
            _ => null
        };
        if (call is null) { return; }
        // In the middle of a page the sound goes with the text.
        if (_page.Length > 0 || _piece.Length > 0) { _piece.Append('{').Append(call).Append('}'); }
        else { Line(call); }
    }

    private string? Find(Func<byte[], string?> find, byte[] name)
    {
        string? path = name.Length == 0 ? null : find(name);
        if (path is null) { _warn($"missing file '{NpsTag.FileNames.GetString(name)}'"); }
        return path;
    }

    private static bool IsOff(NpsTag tag)
        => tag.Text("mode", NpsTag.FileNames).Equals("off", StringComparison.OrdinalIgnoreCase);

    private void FlushPending()
    {
        foreach (string line in _pending) { Line(line); }
        _pending.Clear();
    }

    private void Line(string code) => _code.Append('\t').Append(code).Append('\n');

    internal static string Quote(string value) => '"' + value.Replace("\"", "") + '"';
}

/// <summary>A tag with its attributes; the values stay bytes, as file names and text differ in encoding.</summary>
internal readonly struct NpsTag
{
    /// <summary>File names keep their Shift-JIS bytes in translated scripts.</summary>
    public static readonly Encoding FileNames = GameEncoding.Get("shift_jis");

    private readonly Dictionary<string, byte[]> _attributes;

    private NpsTag(string name, Dictionary<string, byte[]> attributes)
    {
        Name = name;
        _attributes = attributes;
    }

    /// <summary>In lower case.</summary>
    public string Name { get; }

    public byte[] Bytes(string attribute) => _attributes.GetValueOrDefault(attribute) ?? [];

    public string Text(string attribute, Encoding encoding) => encoding.GetString(Bytes(attribute)).Trim();

    public int Number(string attribute, int fallback)
        => int.TryParse(Text(attribute, FileNames), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value : fallback;

    public static NpsTag Parse(ReadOnlySpan<byte> content)
    {
        int i = 0;
        string name = Encoding.ASCII.GetString(Word(content, ref i)).ToLowerInvariant();
        var attributes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        while (i < content.Length)
        {
            string key = Encoding.ASCII.GetString(Word(content, ref i));
            SkipSpace(content, ref i);
            if (i >= content.Length || content[i] != (byte)'=')
            {
                if (key.Length == 0) { i++; }
                continue;
            }
            i++;
            SkipSpace(content, ref i);
            if (i < content.Length && content[i] == (byte)'"')
            {
                int close = content[(i + 1)..].IndexOf((byte)'"');
                int end = close < 0 ? content.Length : i + 1 + close;
                attributes[key] = content[(i + 1)..end].ToArray();
                i = end + 1;
            }
            // Shipped scripts also leave out one of the quotes.
            else { attributes[key] = Word(content, ref i).Trim((byte)'"').ToArray(); }
        }
        return new NpsTag(name, attributes);
    }

    private static ReadOnlySpan<byte> Word(ReadOnlySpan<byte> content, ref int i)
    {
        SkipSpace(content, ref i);
        int start = i;
        while (i < content.Length && content[i] is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'=')) { i++; }
        return content[start..i];
    }

    private static void SkipSpace(ReadOnlySpan<byte> content, ref int i)
    {
        while (i < content.Length && content[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') { i++; }
    }
}
