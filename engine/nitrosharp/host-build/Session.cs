using System.Runtime.InteropServices;
using NitroSharp;
using Veldrid;

internal sealed class Session : IDisposable
{
    readonly GameContext game;
    readonly Window window;
    readonly GameProfile profile;
    public readonly byte[] Pixels;
    public bool Exiting => game.ShutdownSignal.IsCancellationRequested;
    public int Width => (int)window.Size.Width;
    public int Height => (int)window.Size.Height;

    public Session(string root, string work, bool preferGles)
    {
        Directory.CreateDirectory(Path.Combine(work, "Fonts"));
        foreach (string font in new[] { "VL-Gothic-Regular.ttf", "VL-PGothic-Regular.ttf" })
        {
            using var input = Profiles.Resource(font);
            using var output = File.Create(Path.Combine(work, "Fonts", font));
            input.CopyTo(output);
        }
        profile = Profiles.Select(root);
        window = new Window(profile);
        Pixels = GC.AllocateArray<byte>(checked(Width * Height * 4), pinned: true);
        var options = new GraphicsDeviceOptions(false, null, false) { PreferStandardClipSpaceYDirection = true };
        GraphicsDevice device = RendererPolicy.Create(preferGles,
            () => GraphicsDevice.CreateVulkan(options), () => Egl.Create(options, window), Log);
        Log($"{profile.Name} backend={device.BackendType}");
        try { game = GameContext.Create(window, new Config(), profile, device, work).GetAwaiter().GetResult(); }
        catch { device.Dispose(); throw; }
    }

    [DllImport("liblog.so", EntryPoint = "__android_log_write")]
    static extern int Write(int level, string tag, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    internal static void WriteLog(int level, string text)
    {
        try { Write(level, "TYN-N2", text); }
        catch { }
    }
    static void Log(string text) => WriteLog(4, text);

    public void Input(int kind, int code, float x, float y) => window.Send(kind, code, x, y);

    public void Tick(double seconds)
    {
        game.Step((float)(seconds * 1000));
        game.RenderContext.Capture(Pixels);
    }

    public void Pause(bool paused)
    {
        if (paused)
        {
            game.Clock.Stop();
            // Audio must not keep playing in the background; videos pause with
            // it so decoding does not run behind a hidden surface.
            game.AudioContext.Suspend();
            game.World.CurrentProcess.SuspendMedia();
            game.Saves.SaveGlobals();
        }
        else
        {
            game.World.CurrentProcess.ResumeMedia();
            game.AudioContext.Resume();
            game.Clock.Start();
        }
    }

    public void Dispose()
    {
        game.Saves.SaveGlobals();
        game.RenderContext.GraphicsDevice.WaitForIdle();
        game.InputContext.Dispose();
        game.Scripts.Dispose();
        game.Content.Dispose();
        game.RenderContext.Dispose();
        game.GlyphRasterizer.Dispose();
        game.ShutdownSignal.Dispose();
        game.AudioContext.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
