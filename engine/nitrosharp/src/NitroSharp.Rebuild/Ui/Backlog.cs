using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NitroSharp.Saving;

namespace NitroSharp.Ui;

/// <summary>
/// Text history. <see cref="Entries"/> is the whole state (what a save has to keep);
/// wrapped lines are derived from it.
/// </summary>
internal sealed class Backlog : ISaveParticipant
{
    public const int Capacity = 500;

    private readonly List<string> _entries = [];
    private readonly List<string> _lines = [];
    private int _wrapColumns = -1;

    public IReadOnlyList<string> Entries => _entries;
    public int Version { get; private set; }

    string ISaveParticipant.SaveKey => "backlog";
    SaveScope ISaveParticipant.SaveScope => SaveScope.Slot;

    void ISaveParticipant.Save(BinaryWriter writer)
    {
        writer.Write(_entries.Count);
        foreach (string entry in _entries) { writer.Write(entry); }
    }

    void ISaveParticipant.Load(BinaryReader? reader)
    {
        var entries = new List<string>();
        for (int i = 0, count = reader?.ReadInt32() ?? 0; i < count && i < Capacity; i++)
        {
            entries.Add(reader!.ReadString());
        }
        Restore(entries);
    }

    public void Add(string text)
    {
        _entries.Add(text);
        if (_entries.Count > Capacity) { _entries.RemoveAt(0); }
        Changed();
    }

    public void Clear()
    {
        _entries.Clear();
        Changed();
    }

    public void Restore(IEnumerable<string> entries)
    {
        _entries.Clear();
        _entries.AddRange(entries);
        Changed();
    }

    private void Changed()
    {
        _wrapColumns = -1;
        Version++;
    }

    /// <summary>Entries broken into screen lines of at most <paramref name="columns"/> full-width cells.</summary>
    public IReadOnlyList<string> Lines(int columns)
    {
        columns = Math.Max(1, columns);
        if (columns != _wrapColumns)
        {
            _wrapColumns = columns;
            _lines.Clear();
            foreach (string entry in _entries) { Wrap(entry, columns, _lines); }
        }
        return _lines;
    }

    internal static void Wrap(string text, int columns, List<string> lines)
    {
        foreach (string paragraph in text.Replace("\r", "").Split('\n'))
        {
            var line = new StringBuilder();
            int width = 0; // in half-width cells
            foreach (Rune rune in paragraph.EnumerateRunes())
            {
                int cell = rune.Value < 0x2000 ? 1 : 2;
                if (width + cell > columns * 2 && line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                    width = 0;
                }
                line.Append(rune.ToString());
                width += cell;
            }
            lines.Add(line.ToString());
        }
    }

    /// <summary>First visible line for a scroll value: 0 shows the newest text, 1 the oldest.</summary>
    public static int FirstLine(int lineCount, int rows, float scroll)
        => (int)MathF.Round(Math.Max(0, lineCount - rows) * (1.0f - Math.Clamp(scroll, 0, 1)));
}
