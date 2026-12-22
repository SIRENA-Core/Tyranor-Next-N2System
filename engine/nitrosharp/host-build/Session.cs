using System.Runtime.InteropServices;
using NitroSharp;
using Veldrid;

internal sealed class Session : IDisposable
{
    readonly GameContext game;
    readonly Window window;
    readonly string root, work;
    readonly GameProfile profile;
    readonly List<(float X, float Y)> clicks = [];
    readonly Queue<(float X, float Y)> replay = [];
    bool replayUp, dirty;
    public readonly byte[] Pixels;
    public bool Exiting => game.ShutdownSignal.IsCancellationRequested;
    public int Width => (int)window.Size.Width;
    public int Height => (int)window.Size.Height;

    public Session(string root, string work, bool preferGles)
    {
        this.root = root;
        this.work = work;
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
        ReadCheckpoint();
    }

    [DllImport("liblog.so", EntryPoint = "__android_log_write")]
    static extern int Write(int level, string tag, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    internal static void WriteLog(int level, string text)
    {
        try { Write(level, "TYN-N2", text); }
        catch { }
    }
    static void Log(string text) => WriteLog(4, text);

    // This upstream VM has no save-state implementation. Reconstruct linear WaitKey
    // sequences from accepted advances only. Never record raw key streams or wall time.
    string Primary => Path.Combine(root, "savedata", "N2System", profile.Name, "resume.bin");
    string Fallback => Path.Combine(work, "savedata", profile.Name, "resume.bin");
    const int Magic = 0x314E5954;
    const int MaxClicks = 100000;
    string? verifiedPath;
    void ReadCheckpoint()
    {
        foreach (string path in new[] { Primary, Fallback, Primary + ".bak", Fallback + ".bak" }
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                using var file = File.OpenRead(path);
                using var data = new BinaryReader(file);
                if (data.ReadInt32() != Magic) continue;
                int count = data.ReadInt32();
                if ((uint)count > MaxClicks || file.Length != 8 + 8L * count) continue;
                var items = new List<(float, float)>();
                while (items.Count < count)
                {
                    float x = data.ReadSingle(), y = data.ReadSingle();
                    if (!(x >= 0 && x < Width && y >= 0 && y < Height)) throw new InvalidDataException();
                    items.Add((x,y));
                }
                foreach (var item in items) replay.Enqueue(item);
                verifiedPath = path;
                Log($"Loading {path}: {count} advances");
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            { Log(e.Message); }
        }
    }

    void Save()
    {
        if (!dirty || replay.Count > 0 || clicks.Count > MaxClicks) return;
        foreach (var path in new[] { Primary, Fallback })
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var file = File.Create(path + ".tmp"))
                using (var data = new BinaryWriter(file))
                {
                    data.Write(Magic);
                    data.Write(clicks.Count);
                    foreach (var (x, y) in clicks) { data.Write(x); data.Write(y); }
                    file.Flush(true);
                }
                // Never rotate a rejected file over the last good backup.
                if (verifiedPath == path && File.Exists(path)) File.Copy(path, path + ".bak", true);
                File.Move(path + ".tmp", path, true);
                verifiedPath = path;
                dirty = false;
                Log($"Saved {path}: {clicks.Count} advances");
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { Log(e.Message); }
        }
        throw new IOException("Cannot write game or private save directory");
    }

    public void Input(int kind, int code, float x, float y)
    {
        if (replay.Count > 0 || replayUp) return;
        if (kind == 1 && code == 62) { Save(); return; }
        if ((kind == 4 || (kind == 1 && code == 40)) && game.World.StartupThread.Waiting)
        {
            clicks.Add((x,y));
            dirty = true;
        }
        window.Send(kind, code, x, y);
    }

    public void Tick(double seconds)
    {
        if (replayUp) { window.Send(5, 1, 0, 0); replayUp = false; }
        else if (game.World.StartupThread.Waiting && replay.TryDequeue(out var point))
        {
            window.Send(4, 1, point.X, point.Y);
            clicks.Add(point);
            replayUp = true;
        }
        game.Step((float)(seconds * 1000));
        game.RenderContext.Capture(Pixels);
        if (game.World.StartupThread.Waiting) Save();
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
            Save();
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
        game.RenderContext.GraphicsDevice.WaitForIdle();
        game.InputContext.Dispose();
        game.Content.Dispose();
        game.RenderContext.Dispose();
        game.GlyphRasterizer.Dispose();
        game.ShutdownSignal.Dispose();
        game.AudioContext.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
