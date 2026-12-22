using System;
using System.Collections.Generic;
using System.IO;

namespace NitroSharp.Saving;

/// <summary>
/// What the player has already read, shared by all save slots; behind the scripts' Conquest().
/// The semantics are inferred from how scripts use it, not from the original engine:
/// <list type="bullet">
/// <item>Conquest(file, name, null) asks whether that block was read, Conquest(file, name, true) marks it.</item>
/// <item>A null name stands for the whole file.</item>
/// <item>Scripts query story scenes they never mark, so a scene that runs to its end is marked here.</item>
/// </list>
/// </summary>
internal sealed class ReadRecord : ISaveParticipant
{
    private const string WholeFile = "*";

    private readonly HashSet<string> _read = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _scriptPrefix;

    public ReadRecord(string scriptRoot) => _scriptPrefix = scriptRoot.Replace('\\', '/').Trim('/') + "/";

    public string SaveKey => "read";
    public SaveScope SaveScope => SaveScope.Global;

    /// <returns>For a query, whether it was read; for a mark, the new state.</returns>
    public bool Conquest(string file, string? name, bool? mark)
    {
        string module = Module(file);
        if (mark is null)
        {
            return _read.Contains(Key(module, WholeFile)) || name is not null && _read.Contains(Key(module, name));
        }
        if (mark.Value) { Mark(module, name ?? WholeFile); }
        else { _read.Remove(Key(module, name ?? WholeFile)); }
        return mark.Value;
    }

    public void Mark(string file, string name) => _read.Add(Key(Module(file), name));

    // Scripts say "nss/dir/x.nss", compiled modules are called "dir/x".
    private string Module(string file)
    {
        string path = file.Replace('\\', '/').TrimStart('/');
        if (path.StartsWith(_scriptPrefix, StringComparison.OrdinalIgnoreCase)) { path = path[_scriptPrefix.Length..]; }
        return path.EndsWith(".nss", StringComparison.OrdinalIgnoreCase) ? path[..^4] : path;
    }

    private static string Key(string module, string name) => module + "\n" + name;

    public void Save(BinaryWriter writer)
    {
        writer.Write(_read.Count);
        foreach (string key in _read) { writer.Write(key); }
    }

    public void Load(BinaryReader? reader)
    {
        _read.Clear();
        if (reader is null) { return; }
        int count = reader.ReadCount();
        for (int i = 0; i < count; i++) { _read.Add(reader.ReadString()); }
    }
}
