using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using NitroSharp;

internal static unsafe class Exports
{
    static IDisposable? logger;
    static nint error;
    static int hooksRegistered;

    static void RegisterExceptionHooks()
    {
        if (Interlocked.Exchange(ref hooksRegistered, 1) != 0) { return; }
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                Session.WriteLog(6,
                    $"[CRI] Unhandled exception (terminating={e.IsTerminating}): {e.ExceptionObject}");
            }
            catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            try
            {
                Session.WriteLog(6, $"[CRI] Unobserved task exception: {e.Exception}");
            }
            catch { }
            e.SetObserved();
        };
    }
    static Session Get(nint id) => (Session)GCHandle.FromIntPtr(id).Target!;
    static int Fail(Exception e)
    {
        Marshal.FreeCoTaskMem(error);
        error = Marshal.StringToCoTaskMemUTF8(e.GetBaseException().Message + "\n" + e);
        return -1;
    }
    [UnmanagedCallersOnly(EntryPoint="n2system_abi_version")]
    static int Version() => 1;

    [UnmanagedCallersOnly(EntryPoint="n2system_create")]
    static int Create(nint root, nint work, int width, int height, nint* result)
        => Open(root, work, false, result);

    [UnmanagedCallersOnly(EntryPoint="n2system_create_with_renderer")]
    static int CreateWithRenderer(nint root, nint work, int preferGles, nint* result)
        => Open(root, work, preferGles == 1, result);

    static int Open(nint root, nint work, bool preferGles, nint* result)
    {
        try
        {
            logger ??= Game.InitLogManager();
            RegisterExceptionHooks();
            var session = new Session(Marshal.PtrToStringUTF8(root)!, Marshal.PtrToStringUTF8(work)!, preferGles);
            *result = GCHandle.ToIntPtr(GCHandle.Alloc(session));
            return 0;
        }
        catch (Exception e) { return Fail(e); }
    }

    [UnmanagedCallersOnly(EntryPoint="n2system_destroy")]
    static void Destroy(nint id)
    {
        try { Get(id).Dispose(); }
        catch (Exception e) { Fail(e); }
        finally { GCHandle.FromIntPtr(id).Free(); }
    }

    [UnmanagedCallersOnly(EntryPoint="n2system_event")]
    static int Event(nint id, int kind, int code, float x, float y)
    {
        try { Get(id).Input(kind,code,x,y); return 0; }
        catch (Exception e) { return Fail(e); }
    }

    [UnmanagedCallersOnly(EntryPoint="n2system_tick")]
    static int Tick(nint id, double dt)
    {
        try { Get(id).Tick(dt); return 0; }
        catch (Exception e) { return Fail(e); }
    }

    [UnmanagedCallersOnly(EntryPoint="n2system_pause")]
    static int Pause(nint id, int paused)
    {
        try { Get(id).Pause(paused != 0); return 0; }
        catch (Exception e) { return Fail(e); }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Frame { public byte* Pixels; public int Width, Height, Stride; }

    [UnmanagedCallersOnly(EntryPoint="n2system_frame")]
    static int Copy(nint id, Frame* frame)
    {
        try
        {
            var s = Get(id);
            fixed (byte* pixels = s.Pixels)
                *frame = new Frame { Pixels = pixels, Width = s.Width, Height = s.Height, Stride = s.Width * 4 };
            return 0;
        }
        catch (Exception e) { return Fail(e); }
    }

    [UnmanagedCallersOnly(EntryPoint="n2system_status")]
    static int Status(nint id)
    {
        try { return Get(id).Exiting ? 2 : 0; }
        catch (Exception e) { return Fail(e); }
    }
    [UnmanagedCallersOnly(EntryPoint="n2system_last_error")]
    static nint Error(nint id) => error;
}
