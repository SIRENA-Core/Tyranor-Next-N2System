using System.Text.Json;
using System.Text.Json.Nodes;
using NitroSharp;

internal static class Profiles
{
    public static Stream Resource(string name) =>
        typeof(Profiles).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);

    public static GameProfile Select(string root)
    {
        using var manifest = Resource("profiles.json");
        var entries = JsonNode.Parse(manifest)!["profiles"]!.AsArray();
        // Shared storage can resolve file names case-insensitively. Match the
        // actual names so runtime selection agrees with the profile snapshots.
        var directories = new Dictionary<string, HashSet<string>>();
        bool Has(JsonNode? path)
        {
            string current = root;
            foreach (string part in path!.GetValue<string>().Split('/'))
            {
                if (!directories.TryGetValue(current, out var names))
                {
                    if (!Directory.Exists(current)) return false;
                    names = Directory.EnumerateFileSystemEntries(current)
                        .Select(file => Path.GetFileName(file)).ToHashSet(StringComparer.Ordinal);
                    directories.Add(current, names);
                }
                if (!names.Contains(part)) return false;
                current = Path.Combine(current, part);
            }
            return File.Exists(current);
        }
        var matches = entries.Where(p =>
        {
            var rule = p!["detect"]!;
            return rule["allOf"]!.AsArray().All(Has) && rule["noneOf"]?.AsArray().Any(Has) != true;
        }).ToArray();
        if (matches.Length != 1)
            throw new InvalidDataException(matches.Length == 0
                ? "No matching NitroSharp profile. Check archives and extracted nss/boot.nss."
                : "Ambiguous NitroSharp profiles.");
        var entry = matches[0]!;
        if (entry["encryption"]?.ToString() is not (null or "none" or "npa-muramasa" or "npa-muramasa-jyanen" or "npa-kikokugai" or "npa-demonbane") ||
            entry["vertical"]?.GetValue<bool>() == true ||
            entry["archives"]?.AsArray().Any(a => a!.ToString() is not ("npa" or "afs" or "pk2")) == true)
            throw new NotSupportedException("Unsupported archive or text layout");
        entry["dev.useUtf8"] = entry["encoding"]?.ToString() switch
        {
            "utf-8" => true,
            null or "shift_jis" or "gbk" => false,
            _ => throw new NotSupportedException("Unknown script encoding")
        };
        entry["dev.contentRoot"] = root;
        entry["product.name"] = entry["name"]!.ToString();
        entry["product.displayName"] = entry["name"]!.ToString();
        string id = entry["id"]!.ToString();
        var config = new JsonObject { ["activeProfile"] = id,
            ["profiles"] = new JsonObject { [id] = entry.DeepClone() } };
        using var json = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(config.ToJsonString()));
        return GameProfile.Read(json);
    }
}
