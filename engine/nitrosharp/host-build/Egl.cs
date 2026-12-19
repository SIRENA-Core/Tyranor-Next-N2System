using System.Runtime.InteropServices;
using Veldrid;
using Veldrid.OpenGL;

// Veldrid moves the current context onto its GL worker. Never bind the Java Surface:
// JNI owns it and consumes the same RGBA readback as the Vulkan path.
internal static class Egl
{
    const string Lib = "libEGL.so";
    [DllImport(Lib)] static extern nint eglGetDisplay(nint display);
    [DllImport(Lib)] static extern int eglInitialize(nint display, out int major, out int minor);
    [DllImport(Lib)] static extern int eglChooseConfig(nint display, int[] attrs, out nint config, int size, out int count);
    [DllImport(Lib)] static extern nint eglCreateContext(nint display, nint config, nint share, int[] attrs);
    [DllImport(Lib)] static extern nint eglCreatePbufferSurface(nint display, nint config, int[] attrs);
    [DllImport(Lib)] static extern int eglMakeCurrent(nint display, nint draw, nint read, nint ctx);
    [DllImport(Lib)] static extern nint eglGetCurrentContext();
    [DllImport(Lib)] static extern nint eglGetProcAddress(string name);
    [DllImport(Lib)] static extern int eglDestroySurface(nint display, nint surface);
    [DllImport(Lib)] static extern int eglDestroyContext(nint display, nint ctx);
    [DllImport(Lib)] static extern int eglTerminate(nint display);

    public static GraphicsDevice Create(GraphicsDeviceOptions options, Window w)
    {
        nint d = eglGetDisplay(0), surface = 0, ctx = 0;
        const int end = 0x3038;
        void Bind(nint c)
        {
            nint s = c == 0 ? 0 : surface;
            if (eglMakeCurrent(d, s, s, c) == 0) throw new Exception("eglMakeCurrent failed");
        }
        void Release(nint c)
        {
            eglMakeCurrent(d, 0, 0, 0);
            if (surface != 0) eglDestroySurface(d, surface);
            if (c != 0) eglDestroyContext(d, c);
            eglTerminate(d);
        }
        if (eglInitialize(d, out _, out _) == 0) throw new Exception("eglInitialize failed");
        try
        {
            // EGL_SURFACE_TYPE=PBUFFER_BIT, EGL_RENDERABLE_TYPE=OPENGL_ES3_BIT
            if (eglChooseConfig(d, [0x3033,1,0x3040,64,0x3024,8,0x3023,8,0x3022,8,end],
                out nint config, 1, out int count) == 0 || count == 0)
                throw new Exception("No GLES 3 pbuffer config");
            ctx = eglCreateContext(d, config, 0, [0x3098,3,end]);
            surface = eglCreatePbufferSurface(d, config, [0x3057,1,0x3056,1,end]);
            if (ctx == 0 || surface == 0) throw new Exception("GLES 3 context creation failed");
            Bind(ctx);
            var info = new OpenGLPlatformInfo(ctx, eglGetProcAddress, Bind,
                eglGetCurrentContext, () => Bind(0), Release, () => { }, _ => { });
            return GraphicsDevice.CreateOpenGL(options, info, w.Size.Width, w.Size.Height);
        }
        catch { Release(ctx); throw; }
    }
}
