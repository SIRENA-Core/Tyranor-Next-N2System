using System;
using System.Collections.Generic;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using ZeroLog;

namespace NitroSharp.Saving;

/// <summary>The parts of the running game the save system touches.</summary>
internal interface ISaveHost
{
    World World { get; }
    NsScriptVM VM { get; }
    TimeSpan Now { get; }
    FontSettings FontSettings { get; set; }
    ChoiceController? Choices { get; }
    ChoiceController ResetChoices();
    SpriteTexture LoadTexture(string path, DesignRectU? sourceRect);
    SpriteTexture LoadPixels(byte[] png);
    byte[]? EncodeTexture(in SpriteTexture texture);
    Entity CreateTextBlock(EntityName name, Entity parent, int priority, string markup, FontSettings font,
        uint? maxWidth, uint? maxHeight);
    DialogueText RestoreDialogueText(EntityName name, Entity parent, int priority, DialogueTextState state);
    RgbaImage? CaptureScreen();
    void ClearInput();

    /// <summary>
    /// Whether a load ends skipping and automatic reading. Otherwise that is up to the game's scripts:
    /// a slot keeps what was on when its menu opened.
    /// </summary>
    bool LoadStopsSkipping => false;
}

/// <summary>
/// Save(n) and Load(n) of the scripts. Slot 0 is the data shared by all slots ('#' flags and global
/// participants); every other slot holds '$' variables, threads and the entity tree.
/// </summary>
internal sealed class SaveManager
{
    private const uint GlobalSlot = 0;
    private const uint CheckpointSlot = 9999;
    private const string GlobalFile = "global.dat";
    private const string SlotFile = "save.dat";
    private const string ThumbnailFile = "thum.npf";

    // Menus change SYSTEM_* variables, so a save made from one takes them from before it opened.
    private const string SystemPrefix = "SYSTEM_";

    private readonly ISaveHost _host;
    private readonly SaveStore _store;
    private readonly string _profile;
    private readonly Log _log;
    private readonly Queue<(bool Load, uint Slot)> _pending = new();
    private readonly List<ISaveParticipant> _participants = [];
    private readonly Dictionary<string, byte[]> _globalBlobs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SavedEntityFactory> _factories = new(StringComparer.Ordinal);
    private Dictionary<string, ConstantValue>? _menuVariables;
    private RgbaImage? _menuScreen;
    private bool _inSystemMenu;

    public SaveManager(ISaveHost host, SaveStore store, string profile, Log log)
    {
        _host = host;
        _store = store;
        _profile = profile;
        _log = log;
    }

    public SaveStore Store => _store;

    public void Register(ISaveParticipant participant)
    {
        _participants.Add(participant);
        // Late registration: hand over what the startup load already read.
        if (participant.SaveScope == SaveScope.Global && _globalBlobs.TryGetValue(participant.SaveKey, out byte[]? blob))
        {
            Restore(participant, blob);
        }
    }

    public void RegisterEntity(string kind, SavedEntityFactory factory) => _factories[kind] = factory;

    public void RequestSave(uint slot) => _pending.Enqueue((false, slot));
    public void RequestLoad(uint slot) => _pending.Enqueue((true, slot));

    public bool Exists(uint slot)
        => _store.Exists(slot == GlobalSlot ? GlobalFile : SaveStore.SlotName(slot) + "/" + SlotFile);

    public void Delete(uint slot)
    {
        if (slot != GlobalSlot) { _store.DeleteSlot(SaveStore.SlotName(slot)); }
    }

    /// <summary>Call before a system menu thread starts, while the screen still shows the game.</summary>
    public void BeginSystemMenu()
    {
        if (_inSystemMenu) { return; }
        _inSystemMenu = true;
        _menuVariables = _host.VM.CaptureVariables(SystemPrefix);
        _menuScreen = _host.CaptureScreen();
    }

    /// <summary>Runs requests made by scripts, once no thread is in the middle of an instruction.</summary>
    public void EndFrame()
    {
        while (_pending.TryDequeue(out (bool Load, uint Slot) request))
        {
            if (!request.Load) { Save(request.Slot); }
            else if (Load(request.Slot))
            {
                _pending.Clear();
                return;
            }
        }

        if (_inSystemMenu && !_host.World.HasActiveSystemThread)
        {
            EndSystemMenu();
        }
    }

    private void EndSystemMenu()
    {
        _inSystemMenu = false;
        _menuVariables = null;
        _menuScreen = null;
        // The click that closed the menu must not also advance the story.
        _host.ClearInput();
    }

    public bool Save(uint slot)
    {
        try
        {
            if (slot == GlobalSlot) { return SaveGlobals(); }

            byte[] payload = Serialize();
            string directory = SaveStore.SlotName(slot) + "/";
            if (!_store.Write(directory + SlotFile, SaveStore.Seal(payload), IsSealed)) { return false; }
            if (slot != CheckpointSlot) { WriteThumbnail(directory + ThumbnailFile); }
            SaveGlobals();
            return true;
        }
        catch (Exception e)
        {
            _log.Error($"Saving slot {slot} failed: {e.Message}");
            return false;
        }
    }

    private static bool IsSealed(byte[] file) => SaveStore.TryOpen(file, out _);

    private void WriteThumbnail(string relative)
    {
        if ((_inSystemMenu ? _menuScreen : _host.CaptureScreen()) is not { } screen) { return; }
        SystemVariableLookup sys = _host.VM.SystemVariables;
        int width = Dimension(sys.SaveThumbnailWidth.AsNumber(), 160);
        int height = Dimension(sys.SaveThumbnailHeight.AsNumber(), 90);
        _store.Write(relative, screen.Resize(width, height).ToPng());

        static int Dimension(float? value, int fallback) => value is >= 1 and <= 1024 ? (int)value : fallback;
    }

    private byte[] Serialize()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var vm = new VmStateWriter(_host.VM, writer);
        writer.Write(_profile);
        vm.WriteGlobals(flags: false, _inSystemMenu ? SystemPrefix : null, _menuVariables);
        WorldSnapshot.Write(_host, writer, vm, Warn);
        WriteParticipants(writer, SaveScope.Slot, null);
        writer.Flush();
        return stream.ToArray();
    }

    public bool Load(uint slot)
    {
        if (slot == GlobalSlot) { return LoadGlobals(); }

        string relative = SaveStore.SlotName(slot) + "/" + SlotFile;
        foreach (string path in _store.Candidates(relative))
        {
            try
            {
                Apply(File.ReadAllBytes(path));
                return true;
            }
            catch (Exception e)
            {
                _log.Warn($"Cannot load '{path}': {e.Message}");
            }
        }
        _log.Error($"Slot {slot} has no readable save.");
        return false;
    }

    // Everything is decoded before the running game is touched, so a bad file changes nothing.
    private void Apply(byte[] file)
    {
        using BinaryReader reader = Open(file);
        var vm = new VmStateReader(_host.VM, reader);
        if (reader.ReadString() != _profile) { throw new InvalidDataException("Save belongs to another game."); }
        VmGlobals variables = vm.ReadGlobals(flags: false);
        LoadedWorld world = WorldSnapshot.Read(_host, reader, vm, _factories, Warn);
        Dictionary<string, byte[]> blobs = ReadParticipants(reader);

        variables.Apply();
        if (_host.LoadStopsSkipping)
        {
            _host.VM.SystemVariables.TrySet("SYSTEM_skip", false);
            _host.VM.SystemVariables.TrySet("SYSTEM_text_auto", false);
        }
        _host.World.Reset(world.Process);
        _host.FontSettings = world.Font;
        ChoiceController choices = _host.ResetChoices();
        foreach ((Choice source, NsFocusDirection direction, Choice target) in world.NextFocus)
        {
            choices.AddNextFocus(source, direction, target);
        }
        foreach (ISaveParticipant participant in _participants)
        {
            if (participant.SaveScope == SaveScope.Slot)
            {
                Restore(participant, blobs.GetValueOrDefault(participant.SaveKey));
            }
        }
        EndSystemMenu();
    }

    public bool SaveGlobals()
    {
        try
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var vm = new VmStateWriter(_host.VM, writer);
            writer.Write(_profile);
            vm.WriteGlobals(flags: true);
            WriteParticipants(writer, SaveScope.Global, _globalBlobs);
            writer.Flush();
            return _store.Write(GlobalFile, SaveStore.Seal(stream.ToArray()), IsSealed);
        }
        catch (Exception e)
        {
            _log.Error($"Saving global data failed: {e.Message}");
            return false;
        }
    }

    public bool LoadGlobals()
    {
        foreach (string path in _store.Candidates(GlobalFile))
        {
            try
            {
                using BinaryReader reader = Open(File.ReadAllBytes(path));
                var vm = new VmStateReader(_host.VM, reader);
                if (reader.ReadString() != _profile) { throw new InvalidDataException("Data of another game."); }
                VmGlobals flags = vm.ReadGlobals(flags: true);
                Dictionary<string, byte[]> blobs = ReadParticipants(reader);
                flags.Apply();
                _globalBlobs.Clear();
                foreach ((string key, byte[] blob) in blobs) { _globalBlobs[key] = blob; }
                foreach (ISaveParticipant participant in _participants)
                {
                    if (participant.SaveScope == SaveScope.Global)
                    {
                        Restore(participant, _globalBlobs.GetValueOrDefault(participant.SaveKey));
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                _log.Warn($"Cannot load '{path}': {e.Message}");
            }
        }
        return false;
    }

    private static BinaryReader Open(byte[] file)
    {
        if (!SaveStore.TryOpen(file, out ArraySegment<byte> payload))
        {
            throw new InvalidDataException("Damaged or unsupported save file.");
        }
        return new BinaryReader(new MemoryStream(payload.Array!, payload.Offset, payload.Count, writable: false));
    }

    private void WriteParticipants(BinaryWriter writer, SaveScope scope, Dictionary<string, byte[]>? known)
    {
        // Global blobs of participants that are not registered (yet) are carried over.
        var blobs = known is null
            ? new Dictionary<string, byte[]>(StringComparer.Ordinal)
            : new Dictionary<string, byte[]>(known, StringComparer.Ordinal);
        foreach (ISaveParticipant participant in _participants)
        {
            if (participant.SaveScope != scope) { continue; }
            using var stream = new MemoryStream();
            using var inner = new BinaryWriter(stream);
            participant.Save(inner);
            inner.Flush();
            blobs[participant.SaveKey] = stream.ToArray();
        }
        writer.Write(blobs.Count);
        foreach ((string key, byte[] blob) in blobs)
        {
            writer.Write(key);
            writer.WriteBlob(blob);
        }
    }

    private static Dictionary<string, byte[]> ReadParticipants(BinaryReader reader)
    {
        int count = reader.ReadCount();
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string key = reader.ReadString();
            blobs[key] = reader.ReadBlob();
        }
        return blobs;
    }

    private void Restore(ISaveParticipant participant, byte[]? blob)
    {
        try
        {
            using BinaryReader? reader = blob is null ? null : new BinaryReader(new MemoryStream(blob));
            participant.Load(reader);
        }
        catch (Exception e)
        {
            _log.Warn($"Restoring '{participant.SaveKey}' failed: {e.Message}");
        }
    }

    private void Warn(string message) => _log.Warn(message);
}
