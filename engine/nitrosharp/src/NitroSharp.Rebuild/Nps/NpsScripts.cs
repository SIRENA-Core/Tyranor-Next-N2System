using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.Content;

namespace NitroSharp.Nps;

/// <summary>
/// The scripts of an NPS game as the NSS compiler sees them: translated story scripts, the built-in
/// system scripts (what the original executable did itself) and the settings those read.
/// </summary>
internal sealed class NpsScripts
{
    public static readonly Encoding OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private const string ResourcePrefix = "NitroSharp.Nps.";
    private const string SettingsModule = "nps_settings.nss";
    private const string ImageRoot = "image/", SoundRoot = "sound/";

    private readonly NpsSettings _settings;
    private readonly ContentManager _content;
    private readonly string _scriptRoot;
    private readonly string _font;
    private readonly Encoding _encoding;
    private readonly Action<string> _warn;
    private readonly Dictionary<string, string> _stories;
    private readonly HashSet<string> _images, _sounds;
    private readonly NpsBox[] _boxes;

    public NpsScripts(
        NpsSettings settings, ContentManager content, string scriptRoot, string font, Encoding? encoding, Action<string> warn)
    {
        _settings = settings;
        _content = content;
        _scriptRoot = scriptRoot.Trim('/') + "/";
        _font = font;
        _encoding = encoding ?? NpsTag.FileNames;
        _warn = warn;
        _stories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in content.EnumerateFiles(scriptRoot.Trim('/'), "*.nps"))
        {
            _stories[Path.ChangeExtension(file[_scriptRoot.Length..], ".nss")] = file;
        }
        _images = Files(ImageRoot);
        _sounds = Files(SoundRoot);
        _boxes = content.TryOpenStream(_scriptRoot + "textbox.ini") is { } ini ? ReadBoxes(ini) : [];

        HashSet<string> Files(string root)
            => content.EnumerateFiles(root.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public IEnumerable<string> Names => _stories.Keys
        .Append(SettingsModule)
        .Concat(typeof(NpsScripts).Assembly.GetManifestResourceNames()
            .Where(x => x.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(x => x[ResourcePrefix.Length..]));

    public Stream? TryOpen(string name)
    {
        name = name.Replace('\\', '/').TrimStart('/');
        if (name.Equals(SettingsModule, StringComparison.OrdinalIgnoreCase)) { return ToStream(SettingsSource()); }
        if (_stories.TryGetValue(name, out string? file)) { return Translate(name, file); }
        return typeof(NpsScripts).Assembly.GetManifestResourceStream(ResourcePrefix + name.ToLowerInvariant());
    }

    private Stream? Translate(string name, string file)
    {
        if (_content.TryOpenStream(file) is not { } source) { return null; }
        using var bytes = new MemoryStream();
        using (source) { source.CopyTo(bytes); }
        string module = Path.ChangeExtension(name, null);
        return ToStream(NpsTranslator.Translate(
            module, bytes.ToArray(), _encoding, _boxes, FindImage, FindSound,
            message => _warn($"{module}: {message}")));
    }

    // The order the original looks in.
    private string? FindImage(string name) => Find(_images, ImageRoot + name, ".jpg", ".png");
    private string? FindSound(string name) => Find(_sounds, SoundRoot + name, ".wav", ".ogg");

    private string? FindImage(byte[] name)
        => FindImage(NpsTag.FileNames.GetString(name).Trim()) ?? FindDamaged(_images, name);

    private string? FindSound(byte[] name)
        => FindSound(NpsTag.FileNames.GetString(name).Trim()) ?? FindDamaged(_sounds, name);

    private static string? Find(HashSet<string> files, string path, params ReadOnlySpan<string> extensions)
    {
        foreach (string extension in extensions)
        {
            if (files.TryGetValue(path + extension, out string? file)) { return file; }
        }
        return null;
    }

    // Replacing characters throughout a translated script also hits file names, whose bytes read as
    // other characters in its code page. The length and many of the bytes survive.
    private string? FindDamaged(HashSet<string> files, byte[] name)
        => _encoding.CodePage == NpsTag.FileNames.CodePage ? null : FindClosest(files, name);

    /// <summary>The one file whose name has the length of <paramref name="name"/> and shares the most bytes, at least a third.</summary>
    internal static string? FindClosest(IEnumerable<string> files, byte[] name)
    {
        const int shortest = 8;
        if (name.Length < shortest) { return null; }
        string? found = null;
        int best = 0;
        bool unique = false;
        foreach (string file in files)
        {
            byte[] candidate = NpsTag.FileNames.GetBytes(Path.GetFileNameWithoutExtension(file));
            if (candidate.Length != name.Length) { continue; }
            int same = 0;
            for (int i = 0; i < name.Length; i++)
            {
                if (ToLower(candidate[i]) == ToLower(name[i])) { same++; }
            }
            if (same < best) { continue; }
            unique = same > best;
            best = same;
            found = file;
        }
        return unique && best * 3 >= name.Length ? found : null;

        static byte ToLower(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + 32) : value;
    }

    /// <summary>[BOX0], [BOX1]... of textbox.ini.</summary>
    internal static NpsBox[] ReadBoxes(Stream ini)
    {
        var boxes = new SortedDictionary<int, NpsBox>();
        using var reader = new StreamReader(ini, NpsTag.FileNames);
        int current = -1;
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.StartsWith('['))
            {
                current = line.StartsWith("[box", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line.AsSpan(4).TrimEnd(']'), out int number) && number is >= 0 and < 100
                        ? number : -1;
                if (current >= 0) { boxes[current] = NpsBox.Default; }
                continue;
            }
            int separator = line.IndexOf('=');
            if (current < 0 || separator < 0
                || !int.TryParse(line.AsSpan(separator + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                continue;
            }
            NpsBox box = boxes[current];
            boxes[current] = line[..separator].Trim().ToLowerInvariant() switch
            {
                "boxleft" => box with { Left = value },
                "boxtop" => box with { Top = value },
                "boxwidth" => box with { Width = value },
                "boxheight" => box with { Height = value },
                _ => box
            };
        }
        var result = new NpsBox[boxes.Count == 0 ? 0 : boxes.Keys.Max() + 1];
        Array.Fill(result, NpsBox.Default);
        foreach ((int number, NpsBox box) in boxes) { result[number] = box; }
        return result;
    }

    private string SettingsSource()
    {
        var code = new StringBuilder("function NpsSettings()\n{\n");
        Set("Font", NpsTranslator.Quote(_font));
        Set("StartScript", Quote($"nss/{_settings.StartScript}.nss"));
        Set("TitleBackground", Quote(FindImage(_settings.TitleBackground)));
        Set("TitleMusic", Quote(FindSound(_settings.TitleMusic)));
        Set("ClickSound", Quote(FindSound(_settings.ClickSound)));
        Button("Start", _settings.Start);
        Button("Load", _settings.Load);
        Button("Exit", _settings.Exit);
        code.Append("}\n\nfunction NpsCreditsLoad()\n{\n");
        int count = 0;
        foreach (string name in _settings.Credits)
        {
            if (FindImage(name) is { } path)
            {
                code.Append($"\tNpsCreditsAdd(\"NpsRoll{++count:D2}\",{NpsTranslator.Quote(path)});\n");
            }
        }
        Set("CreditsEnd", Quote(FindImage(_settings.CreditsEnd)));
        return code.Append("}\n").ToString();

        void Set(string name, string value) => code.Append($"\t$Nps{name} = {value};\n");
        static string Quote(string? value) => NpsTranslator.Quote(value ?? "");
        void Button(string name, NpsButton button)
        {
            Set(name + "Out", Quote(FindImage(button.Image + "_out")));
            Set(name + "Over", Quote(FindImage(button.Image + "_over")));
            Set(name + "X", button.X.ToString(CultureInfo.InvariantCulture));
            Set(name + "Y", button.Y.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static MemoryStream ToStream(string source) => new(OutputEncoding.GetBytes(source), writable: false);
}
