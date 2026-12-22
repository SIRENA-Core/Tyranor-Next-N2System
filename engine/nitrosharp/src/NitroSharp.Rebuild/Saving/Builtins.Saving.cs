using System;
using System.IO;
using System.Text;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using Veldrid;

namespace NitroSharp;

internal sealed partial class Builtins
{
    internal ReadRecord ReadRecord => _readRecord ??= new ReadRecord(_ctx.Profile.ScriptRoot);
    private ReadRecord? _readRecord;

    public override ConstantValue ConquestValue(string file, string? name, bool? mark)
        => ConstantValue.Boolean(ReadRecord.Conquest(file, name, mark));

    public override void SceneCompleted(string moduleName, string sceneName)
        => ReadRecord.Mark(moduleName, sceneName);

    public override bool SaveExists(uint slot) => _ctx.Saves.Exists(slot);

    // Slot files are reachable through #SYSTEM_save_path at any time; nothing to mount.
    public override bool MountSaveData(uint slot) => _ctx.Saves.Exists(slot);

    // Saving happens between frames, on a consistent world. The calling script waits for it: its
    // next lines read the slot back (the thumbnail of the slot just saved).
    public override void SaveGame(uint slot)
    {
        _ctx.Saves.RequestSave(slot);
        CurrentThread.Wait(Thread.WaitOperation.Suspend(Clock.Elapsed));
    }

    public override void LoadGame(uint slot) => _ctx.Saves.RequestLoad(slot);

    public override void DeleteSave(uint slot) => _ctx.Saves.Delete(slot);

    public override bool FileExists(string path)
    {
        if (SaveStore.MapVirtual(path) is { } relative) { return _ctx.Saves.Store.Exists(relative); }
        if (ResolveDataPath(path) is { } data && File.Exists(data)) { return true; }
        using Stream? content = _ctx.Content.TryOpenStream(path.Replace('\\', '/'));
        return content is not null;
    }

    private string ReadSaveFile(string relative)
    {
        if (_ctx.Saves.Store.ReadBytes(relative) is not { } bytes) { return "0"; }
        return Encoding.UTF8.GetString(bytes);
    }

    internal ChoiceController? Choices => _choiceController;

    internal ChoiceController ResetChoices()
    {
        _choiceController = null;
        _choiceInputFrameId = long.MinValue;
        return GetChoiceController();
    }

    internal SpriteTexture LoadSavedTexture(string path, DesignRectU? sourceRect)
    {
        if (_ctx.Content.RequestTexture(path) is { } asset) { return SpriteTexture.FromAsset(asset, sourceRect); }
        WarnMissingTexture(path);
        return SpriteTexture.SolidColor(RgbaFloat.CornflowerBlue,
            new SizeU<DesignPixel>(sourceRect?.Width ?? 50, sourceRect?.Height ?? 50));
    }

    // A rewritten thumbnail must not be served from the texture cache.
    private string ResolveTexturePath(string source)
    {
        if (SaveStore.MapVirtual(source) is { } relative && _ctx.Saves.Store.Find(relative) is { } file)
        {
            return $"{file}{ContentManager.VersionSeparator}{File.GetLastWriteTimeUtc(file).Ticks}";
        }
        return source;
    }
}
