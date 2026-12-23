using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using NitroSharp.Content;
using NitroSharp.Nps;
using NitroSharp.Text;
using SprintfNET;

namespace NitroSharp;

public sealed class GameProfile
{
    public required string Name { get; init; }
    public required string ProductName { get; init; }
    public required string ProductDisplayName { get; init; }
    public required DesignSizeU DesignResolution { get; init; }
    public required string ContentRoot { get; init; }
    public required string ScriptRoot { get; init; }
    public required bool EnableDiagnostics { get; init; }
    public required SystemScripts SysScripts { get; init; }

    public required string EncodingName { get; init; }
    public required NpaEncryptionScheme Encryption { get; init; }
    public required bool UseUtf8 { get; init; }
    public required bool DetectEncoding { get; init; }
    public required bool SkipUpToDateCheck { get; init; }

    public required string FontFamily { get; init; }
    public required PtFontSize FontSize { get; init; }

    public required IconPathPatterns IconPathPatterns { get; init; }
    public required int PlatformId { get; init; }

    public required MountPoint[]? MountPoints { get; init; }

    /// <summary>Set for games whose scripts are NPS markup instead of NSS.</summary>
    internal NpsSettings? Nps { get; init; }

    public static GameProfile Read(Stream stream)
    {
        JsonElement root = JsonDocument.Parse(stream).RootElement;
        string? profileName = root.GetProperty("activeProfile").GetString();

        JsonElement? activeProfile = null;
        if (profileName is not null)
        {
            activeProfile = root.GetProperty("profiles").GetProperty(profileName);
        }

        string contentRoot = getStringOpt("dev.contentRoot") ?? "content";

        // A mount with an "encoding" is an optional script archive, e.g. a translation. When the game
        // directory has it, it replaces the other mounts of the same name, and its text encoding (and
        // font, if it names one) applies. Otherwise it is ignored.
        MountPoint[]? mountPoints = null;
        JsonElement? replacement = null;
        if (propertyOpt("dev.mounts") is { } jsonMounts)
        {
            JsonElement[] mounts = jsonMounts.EnumerateArray().ToArray();
            foreach (JsonElement mount in mounts)
            {
                if (mount.TryGetProperty("encoding", out _)
                    && File.Exists(Path.Combine(contentRoot, mount.GetProperty("archive").GetString()!)))
                {
                    replacement = mount;
                    break;
                }
            }
            string? replaced = replacement?.GetProperty("mount").GetString();
            mountPoints = mounts
                .Where(x => !x.TryGetProperty("encoding", out _)
                    && !string.Equals(x.GetProperty("mount").GetString(), replaced, StringComparison.OrdinalIgnoreCase))
                .Concat(replacement is { } chosen ? [chosen] : Array.Empty<JsonElement>())
                .Select(mountPoint)
                .ToArray();
        }

        uint? fontSize = getUIntOpt("font.size");
        bool useUtf8 = getBoolOpt("dev.useUtf8") ?? false;
        string encodingName = replacementOpt("encoding") ?? getStringOpt("encoding") ?? (useUtf8 ? "utf-8" : "shift_jis");
        if (!GameEncoding.IsSupported(encodingName))
        {
            throw new NotSupportedException($"Unsupported script encoding '{encodingName}'");
        }
        NpaEncryptionScheme encryption = (getStringOpt("encryption") ?? "none").ToLowerInvariant() switch
        {
            "none" => NpaEncryptionScheme.None,
            "npa-muramasa" => NpaEncryptionScheme.Muramasa,
            "npa-muramasa-jyanen" => NpaEncryptionScheme.MuramasaJyanen,
            "npa-kikokugai" => NpaEncryptionScheme.Kikokugai,
            "npa-demonbane" => NpaEncryptionScheme.Demonbane,
            var other => throw new NotSupportedException($"Unsupported NPA encryption '{other}'")
        };

        return new GameProfile
        {
            Name = profileName ?? "Default",
            ProductName = getString("product.name"),
            ProductDisplayName = getString("product.displayName"),
            DesignResolution = Config.TryParseResolution<DesignPixel>(getString("designResolution")) ?? throw new BadGameProfileException("designResolution"),
            ContentRoot = contentRoot,
            ScriptRoot = getStringOpt("dev.scriptRoot") ?? "nss",
            EnableDiagnostics = false,
            EncodingName = encodingName,
            Encryption = encryption,
            UseUtf8 = useUtf8,
            DetectEncoding = getBoolOpt("dev.detectEncoding") ?? false,
            PlatformId = (int)(getUIntOpt("dev.platformId") ?? 100),
            SkipUpToDateCheck = true,
            SysScripts = new SystemScripts(getStringOpt("startupScript") ?? "boot.nss"),
            MountPoints = mountPoints,
            Nps = propertyOpt("nps") is { } nps ? NpsSettings.Read(nps) : null,
            IconPathPatterns = new IconPathPatterns
            {
                WaitLine = new IconPathPattern(getString("icons.waitLine")),
                WaitPage = new IconPathPattern(getString("icons.waitPage")),
                WaitAuto = new IconPathPattern(getString("icons.waitAuto")),
                BacklogVoice = new IconPathPattern(getString("icons.backlogVoice"))
            },
            FontFamily = replacementOpt("font.family") ?? getStringOpt("font.family") ?? "VL Gothic",
            FontSize = new PtFontSize(fontSize ?? 20)
        };

        string getString(string key) => property(key).GetString()!;
        string? getStringOpt(string key) => propertyOpt(key)?.GetString();
        string? replacementOpt(string key)
            => replacement?.TryGetProperty(key, out JsonElement value) == true ? value.GetString() : null;

        uint getUInt(string key) => property(key).GetUInt32();
        uint? getUIntOpt(string key) => propertyOpt(key)?.GetUInt32();

        bool? getBoolOpt(string key) => propertyOpt(key)?.GetBoolean();

        JsonElement property(string key) => propertyOpt(key) ?? throw new BadGameProfileException(key);

        JsonElement? propertyOpt(string key)
        {
            if (activeProfile?.TryGetProperty(key, out JsonElement value) == true)
            {
                return value;
            }

            return root.TryGetProperty(key, out value) ? value : null;
        }

        MountPoint mountPoint(JsonElement json)
            => new()
            {
                ArchiveName = json.GetProperty("archive").GetString()!,
                MountName = json.GetProperty("mount").GetString()!,
                FileNamesIni = json.TryGetProperty("fileNamesIni", out JsonElement value) ? value.GetString() : null
            };
    }
}

internal sealed class BadGameProfileException : Exception
{
    public BadGameProfileException(string missingProperty, Exception? innerException = null)
        : base($"Bad game profile: missing required property '{missingProperty}'", innerException)
    {
    }
}

public sealed class SystemScripts(string startupScript)
{
    public string Startup { get; } = startupScript;
    public string Menu { get; set; } = "sys_menu.nss";
    public string Save { get; set; } = "sys_save.nss";
    public string Load { get; set; } = "sys_load.nss";
    public string Config { get; set; } = "sys_config.nss";
    public string Backlog { get; set; } = "sys_backlog.nss";
    public string ExitConfirmation { get; set; } = "sys_close.nss";
    public string ReturnToMenu { get; set; } = "sys_reset.nss";
}

public readonly struct IconPathPattern
{
    public readonly string FormatString;
    public readonly uint IconCount;

    public IconPathPattern(string pattern)
    {
        int fmtEnd = pattern.IndexOf('#');
        FormatString = pattern[..fmtEnd];
        IconCount = uint.Parse(pattern.AsSpan()[(fmtEnd + 1)..]);
    }

    public IconPathEnumerable EnumeratePaths() => new(this);
}

public struct IconPathEnumerable(IconPathPattern pattern)
{
    private int _index = 1;

    public IconPathEnumerable GetEnumerator() => this;

    public string Current { get; private set; } = string.Empty;

    public bool MoveNext()
    {
        if (_index == pattern.IconCount) { return false; }

#if TYN_ANDROID
        // Sprintf.NET ships no bionic swprintf library. Icon patterns use one decimal index.
        string format = pattern.FormatString;
        int start = format.IndexOf('%');
        int end = format.IndexOf('d', start);
        var digits = format.AsSpan(start + 1, end - start - 1);
        int width = digits.IsEmpty ? 0 : int.Parse(digits);
        if ((uint)width > 32) throw new FormatException("Invalid icon index width");
        Current = format[..start] + _index.ToString("D" + width,
            System.Globalization.CultureInfo.InvariantCulture) + format[(end + 1)..];
#else
        Current = StringFormatter.PrintF(pattern.FormatString, _index);
#endif
        _index++;
        return true;
    }
}

public sealed class IconPathPatterns
{
    public required IconPathPattern WaitLine { get; init; }
    public required IconPathPattern WaitPage { get; init; }
    public required IconPathPattern WaitAuto { get; init; }
    public required IconPathPattern BacklogVoice { get; init; }
}

public readonly struct MountPoint
{
    public required string ArchiveName { get; init; }
    public required string MountName { get; init; }
    public required string? FileNamesIni { get; init; }
}
