using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NitroSharp.NsScript.VM;
using ZeroLog;

namespace NitroSharp.Saving;

/// <summary>
/// Files of one profile's save data. The game folder is preferred; when it cannot be
/// written the private fallback is used, and reads take whichever copy is newer.
/// </summary>
internal sealed class SaveStore
{
    /// <summary>What scripts see as #SYSTEM_save_path. Never a real directory.</summary>
    public const string VirtualRoot = "__savedata__";

    private const string DeletedList = "deleted";
    private const int HeaderSize = 16;
    private const int MaxPayload = 64 * 1024 * 1024;
    private const ushort Version = 1;
    private static ReadOnlySpan<byte> Magic => "N2SV"u8;

    private readonly string _primary;
    private readonly string _fallback;
    private readonly Log _log;

    public SaveStore(string primary, string fallback, Log log)
    {
        _primary = Path.GetFullPath(primary);
        _fallback = Path.GetFullPath(fallback);
        _log = log;
    }

    public static string SlotName(uint slot) => slot.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Returns the path relative to the save root, or null if it is not a safe save path.</summary>
    public static string? MapVirtual(string scriptPath)
    {
        string[] parts = scriptPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != VirtualRoot) { return null; }
        foreach (string part in parts.AsSpan(1))
        {
            if (part is "." or ".." || part.Contains(':')) { return null; }
        }
        return string.Join('/', parts, 1, parts.Length - 1);
    }

    /// <summary>Existing copies of a file: current ones newest first, then backups newest first.</summary>
    public IEnumerable<string> Candidates(string relative)
    {
        foreach (string suffix in new[] { "", ".bak" })
        {
            foreach (string path in new[] { _primary, _fallback }
                .Select(root => Path.Combine(root, relative + suffix))
                .Where(path => File.Exists(path) && !IsDeleted(path))
                .OrderByDescending(File.GetLastWriteTimeUtc))
            {
                yield return path;
            }
        }
    }

    public bool Exists(string relative) => Candidates(relative).Any();

    public string? Find(string relative) => Candidates(relative).FirstOrDefault();

    public byte[]? ReadBytes(string relative)
    {
        foreach (string path in Candidates(relative))
        {
            try { return File.ReadAllBytes(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Cannot read '{path}': {e.Message}");
            }
        }
        return null;
    }

    /// <summary>
    /// Replaces a file atomically, keeping the previous content as .bak. A previous file that
    /// fails <paramref name="isValid"/> never overwrites a backup.
    /// </summary>
    public bool Write(string relative, ReadOnlySpan<byte> data, Func<byte[], bool>? isValid = null)
    {
        foreach (string root in new[] { _primary, _fallback })
        {
            string path = Path.Combine(root, relative);
            string temp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
                {
                    file.Write(data);
                    file.Flush(flushToDisk: true);
                }
                if (File.Exists(path) && (isValid is null || isValid(File.ReadAllBytes(path))))
                {
                    File.Copy(path, path + ".bak.tmp", overwrite: true);
                    File.Move(path + ".bak.tmp", path + ".bak", overwrite: true);
                }
                File.Move(temp, path, overwrite: true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Cannot write '{path}': {e.Message}");
                try { File.Delete(temp); }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            }
        }
        _log.Error($"Save data '{relative}' could not be written anywhere.");
        return false;
    }

    /// <summary>Removes the files this engine or the scripts put in a slot directory.</summary>
    public void DeleteSlot(string slot)
    {
        var survivors = new List<string>();
        foreach (string root in new[] { _primary, _fallback })
        {
            string directory = Path.Combine(root, slot);
            if (!Directory.Exists(directory)) { continue; }
            foreach (string path in Directory.GetFiles(directory))
            {
                if (Path.GetFileName(path) == DeletedList) { continue; }
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _log.Warn($"Cannot delete '{path}': {e.Message}");
                    survivors.Add(path);
                }
            }
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any()) { Directory.Delete(directory); }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // A read-only game folder cannot be cleared: remember which of its files are gone.
        if (survivors.Count > 0)
        {
            var list = new StringBuilder();
            foreach (string path in survivors) { list.Append(Stamp(path)).Append('\n'); }
            Write(slot + "/" + DeletedList, Encoding.UTF8.GetBytes(list.ToString()));
        }
    }

    private static string Stamp(string path)
        => $"{Path.GetFileName(path)}|{File.GetLastWriteTimeUtc(path).Ticks}";

    private bool IsDeleted(string path)
    {
        if (!path.StartsWith(_primary + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { return false; }
        string slot = Path.GetRelativePath(_primary, Path.GetDirectoryName(path)!);
        string list = Path.Combine(_fallback, slot, DeletedList);
        return File.Exists(list) && File.ReadLines(list).Contains(Stamp(path));
    }

    public static byte[] Seal(ReadOnlySpan<byte> payload)
    {
        var file = new byte[HeaderSize + payload.Length];
        Magic.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), Version);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), Crc32.Compute(payload));
        payload.CopyTo(file.AsSpan(HeaderSize));
        return file;
    }

    public static bool TryOpen(byte[] file, out ArraySegment<byte> payload)
    {
        payload = default;
        if (file.Length < HeaderSize || !file.AsSpan(0, 4).SequenceEqual(Magic)
            || BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4)) != Version)
        {
            return false;
        }
        int length = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        if (length < 0 || length > MaxPayload || length != file.Length - HeaderSize
            || BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(12)) != Crc32.Compute(file.AsSpan(HeaderSize)))
        {
            return false;
        }
        payload = new ArraySegment<byte>(file, HeaderSize, length);
        return true;
    }
}
