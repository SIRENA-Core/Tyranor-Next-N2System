using System;
using System.IO;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using NitroSharp.Text;
using Veldrid;
using ZeroLog;

namespace NitroSharp;

internal sealed partial class GameContext : ISaveHost
{
    internal SaveManager Saves { get; private set; } = null!;

    World ISaveHost.World => World;
    NsScriptVM ISaveHost.VM => VM;
    TimeSpan ISaveHost.Now => Clock.Elapsed;
    FontSettings ISaveHost.FontSettings { get => FontSettings; set => FontSettings = value; }
    ChoiceController? ISaveHost.Choices => Builtins.Choices;
    ChoiceController ISaveHost.ResetChoices() => Builtins.ResetChoices();

    // Must run before the first script instruction: the boot script reads persisted flags.
    private void InitializeSaves()
    {
        string private_ = WorkDirectory
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "N2System");
        var store = new SaveStore(
            Path.Combine(Profile.ContentRoot, "savedata", "N2System", Profile.Name),
            Path.Combine(private_, "savedata", Profile.Name),
            LogManager.GetLogger("Saves"));
        Saves = new SaveManager(this, store, Profile.Name, LogManager.GetLogger("Saves"));
        Saves.Register(Builtins.ReadRecord);
        Saves.Register(Builtins.Backlog);
        Saves.RegisterEntity(Sound.EntityKind, (name, parent, reader)
            => Sound.Load(name, parent, reader, AudioContext, Content.TryOpenStream, RootLog));
        Saves.RegisterEntity(Camera.EntityKind, Camera.Load);
        Saves.RegisterEntity(BackdropEffect.EntityKind, BackdropEffect.Load);
        Saves.RegisterEntity(AlphaMask.EntityKind, (name, parent, reader) => AlphaMask.Load(name, parent, reader, Content));
        Saves.RegisterEntity(ParticleEffect.EntityKind, (name, parent, reader) => ParticleEffect.Load(name, parent, reader, Content));
        Saves.LoadGlobals();
        ApplySystemIni();
        VM.SystemVariables.SavePath = ConstantValue.String(SaveStore.VirtualRoot);
    }

    internal SystemIni SystemIni { get; private set; } = SystemIni.Empty;

    // The original engine hands the configured volumes to the scripts as "*_default"; the
    // config screen resets to them, and reads a missing one as silence.
    private void ApplySystemIni()
    {
        if (Content.TryOpenStream("system/system.ini") is { } stream) { SystemIni = SystemIni.Parse(stream); }
        SystemVariableLookup sys = VM.SystemVariables;
        foreach (string kind in (ReadOnlySpan<string>)["bgm", "se", "voice"])
        {
            sys.TrySetNumber($"SYSTEM_sound_volume_{kind}_default",
                SystemIni.Number($"{kind}_volume", 0, 1000, fallback: 1000));
        }
    }

    SpriteTexture ISaveHost.LoadTexture(string path, DesignRectU? sourceRect)
    {
        // Cached save thumbnails carry a version suffix, see Builtins.GetSpriteTexture.
        int version = path.IndexOf(ContentManager.VersionSeparator);
        if (version >= 0) { path = path[..version]; }
        return Builtins.LoadSavedTexture(path, sourceRect);
    }

    Entity ISaveHost.CreateTextBlock(EntityName name, Entity parent, int priority, string markup,
        FontSettings font, uint? maxWidth, uint? maxHeight)
        => new TextBlock(name, parent, priority, markup, RenderContext.Text, font, maxWidth, maxHeight);

    DialogueText ISaveHost.RestoreDialogueText(
        EntityName name, Entity parent, int priority, DialogueTextState state)
    {
        DialogueText text = Builtins.NewDialogueText(
            name, parent, priority, state.Block, state.Font, state.MaxWidth, state.MaxHeight, state.LineSpacing);
        text.Restore(GlyphRasterizer, state);
        return text;
    }

    void ISaveHost.ClearInput() => InputContext.ClearTriggers();

    bool ISaveHost.LoadStopsSkipping => Profile.Nps is not null;

    RgbaImage? ISaveHost.CaptureScreen()
    {
        try
        {
            RenderContext rc = RenderContext;
            int width = (int)rc.RenderResolution.Width, height = (int)rc.RenderResolution.Height;
            var pixels = new byte[width * height * 4];
            rc.Capture(pixels);
            if (rc.OffscreenTarget.ColorTarget.Format == PixelFormat.B8_G8_R8_A8_UNorm) { SwapRedBlue(pixels); }

            // Leave the letterbox out of the thumbnail.
            int left = (int)MathF.Round(rc.ViewportLeft), top = (int)MathF.Round(rc.ViewportTop);
            int cropWidth = Math.Min(width - left, (int)MathF.Round(rc.ViewportRight) - left);
            int cropHeight = Math.Min(height - top, (int)MathF.Round(rc.ViewportBottom) - top);
            var cropped = new byte[cropWidth * cropHeight * 4];
            for (int y = 0; y < cropHeight; y++)
            {
                Array.Copy(pixels, ((top + y) * width + left) * 4, cropped, y * cropWidth * 4, cropWidth * 4);
            }
            for (int i = 3; i < cropped.Length; i += 4) { cropped[i] = 255; }
            return new RgbaImage(cropped, cropWidth, cropHeight);
        }
        catch (Exception e)
        {
            RootLog.Warn($"Screen capture failed: {e.Message}");
            return null;
        }
    }

    private static void SwapRedBlue(byte[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        }
    }

    SpriteTexture ISaveHost.LoadPixels(byte[] png)
        => SpriteTexture.FromOwnedTexture(Content.LoadTexture(new MemoryStream(png)));

    unsafe byte[]? ISaveHost.EncodeTexture(in SpriteTexture texture)
    {
        try
        {
            RenderContext rc = RenderContext;
            GraphicsDevice gd = rc.GraphicsDevice;
            Texture source = texture.Resolve(rc);
            using Texture staging = rc.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
                source.Width, source.Height, 1, 1, source.Format, TextureUsage.Staging));
            using CommandList cl = rc.ResourceFactory.CreateCommandList();
            cl.Begin();
            cl.CopyTexture(source, 0, 0, 0, 0, 0, staging, 0, 0, 0, 0, 0, source.Width, source.Height, 1, 1);
            cl.End();
            gd.SubmitCommands(cl);
            gd.WaitForIdle();
            int width = (int)source.Width, height = (int)source.Height;
            var pixels = new byte[width * height * 4];
            MappedResource map = gd.Map(staging, MapMode.Read);
            try
            {
                for (int y = 0; y < height; y++)
                {
                    new ReadOnlySpan<byte>((byte*)map.Data + y * map.RowPitch, width * 4)
                        .CopyTo(pixels.AsSpan(y * width * 4));
                }
            }
            finally { gd.Unmap(staging); }
            if (source.Format == PixelFormat.B8_G8_R8_A8_UNorm) { SwapRedBlue(pixels); }
            return new RgbaImage(pixels, width, height).ToPng();
        }
        catch (Exception e)
        {
            RootLog.Warn($"Texture readback failed: {e.Message}");
            return null;
        }
    }
}
