using System;
using System.Linq;
using System.Text.Json;

namespace NitroSharp.Nps;

/// <summary>A picture and where the title screen puts it.</summary>
internal readonly record struct NpsButton(string Image, int X, int Y);

/// <summary>
/// What an NPS game keeps in its executable rather than in its scripts: the first script, the title
/// screen and the staff roll. Names are those of the archives, without extension.
/// </summary>
internal sealed record NpsSettings
{
    public required string StartScript { get; init; }
    public required string TitleBackground { get; init; }
    public required string TitleMusic { get; init; }
    public required string ClickSound { get; init; }
    public required NpsButton Start { get; init; }
    public required NpsButton Load { get; init; }
    public required NpsButton Exit { get; init; }
    public required string[] Credits { get; init; }
    public required string CreditsEnd { get; init; }

    public static NpsSettings Read(JsonElement json)
    {
        JsonElement title = json.GetProperty("title");
        return new NpsSettings
        {
            StartScript = text(json, "startScript"),
            TitleBackground = text(title, "background"),
            TitleMusic = text(title, "music"),
            ClickSound = text(title, "clickSound"),
            Start = button("start"),
            Load = button("load"),
            Exit = button("exit"),
            Credits = json.GetProperty("credits").EnumerateArray().Select(x => x.GetString()!).ToArray(),
            CreditsEnd = text(json, "creditsEnd")
        };

        static string text(JsonElement parent, string key) => parent.GetProperty(key).GetString()
            ?? throw new FormatException($"Bad NPS settings: '{key}' is null");

        NpsButton button(string key)
        {
            JsonElement item = title.GetProperty(key);
            return new NpsButton(text(item, "image"), item.GetProperty("x").GetInt32(), item.GetProperty("y").GetInt32());
        }
    }
}
