using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NitroSharp.Common;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Graphics.Core;
using NitroSharp.Input;
using NitroSharp.Media;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.VM;
using NitroSharp.Nps;
using NitroSharp.Text;
using NitroSharp.Utilities;
using Veldrid;
using ZeroLog;

[assembly: InternalsVisibleTo("NitroSharp.Tests")]
[assembly: InternalsVisibleTo("n2system")]

namespace NitroSharp;

internal readonly record struct FrameStamp(long FrameId, long StopwatchTicks)
{
    public static FrameStamp Invalid => new(-1, -1);
    public bool IsValid => FrameId >= 0 && StopwatchTicks >= 0;
}

internal sealed partial class GameContext
{
    public required GameWindow Window { get; init; }
    internal required GameProfile Profile { get; init; }
    internal string? WorkDirectory { get; init; }
    internal required RenderContext RenderContext { get; init; }
    internal FontSettings FontSettings { get; set; } = new();
    internal required ContentManager Content { get; init; }
    internal required GlyphRasterizer GlyphRasterizer { get; init; }
    internal required AudioContext AudioContext { get; init; }
    internal required InputContext InputContext { get; init; }
    internal required NsScriptVM VM { get; init; }
    /// <summary>Dispose before <see cref="Content"/>: it may be compiling a script from it.</summary>
    internal required CompilingModuleLocator Scripts { get; init; }
    internal Builtins Builtins { get; private set; }
    internal required World World { get; init; }
    internal Stopwatch Clock { get; } = Stopwatch.StartNew();
    internal required Log RootLog { get; init; }
    internal CancellationTokenSource ShutdownSignal { get; } = new();

    internal float DeltaTime { get; private set; }
    internal FrameStamp FrameStamp { get; private set; }

    public void Run()
    {
        long prevFrameTicks = 0L;
        long frameId = 0L;

        bool needsResize = false;
        bool closeRequested = false;
        Window.Resized += () => needsResize = true;
        Window.CloseRequested += () => closeRequested = true;

        while (!ShutdownSignal.IsCancellationRequested && !closeRequested)
        {
            long currentFrameTicks = Clock.ElapsedTicks;
            float deltaMilliseconds = (float)(currentFrameTicks - prevFrameTicks)
                / Stopwatch.Frequency * 1000.0f;
            prevFrameTicks = currentFrameTicks;

            try
            {
                DeltaTime = deltaMilliseconds;
                FrameStamp = new FrameStamp(frameId++, Clock.ElapsedTicks);
                Tick();
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    internal void Step(float milliseconds)
    {
        DeltaTime = milliseconds;
        FrameStamp = new FrameStamp(FrameStamp.FrameId + 1, Clock.ElapsedTicks);
        Tick();
    }

    private void Tick()
    {
        InputContext.Update(Window, VM.SystemVariables, Builtins.RouteBack());
        if (InputContext.TryConsumeShortcut(out string shortcut)) { Builtins.LaunchShortcut(shortcut); }
        RenderContext.BeginFrame(FrameStamp);
        World.BeginFrame();
        Builtins.UpdatePointerControls();
        // Config-screen volumes are script flags; re-apply them every frame so
        // slider changes reach sounds that are already playing.
        Builtins.UpdateSystemVolumes();
        Builtins.UpdateMovie();
        World.Update(this);
        Builtins.DestroyIdleEntities();
        if (Content.ResolveAssets())
        {
            RenderContext.ResolveGlyphs();
            RenderContext.MainBatch.Clear(RgbaFloat.Black);
            World.Render(this);
        }
        RenderContext.EndFrame();
        RenderContext.Present();
        Saves.EndFrame();
    }

    public static async Task<GameContext> Create(GameWindow window, Config config, GameProfile profile, GraphicsDevice? headless = null, string? work = null)
    {
        Log log = LogManager.GetLogger("root");
        log.Info("**** Start apprication ****");
        log.Info(
            $"""
             Game: {profile.ProductDisplayName}
             Profile: {profile.Name}
             """
        );

        var initAudio = Task.Run(() => InitAudio(config));
        var loadFonts = Task.Run(async () => await LoadFonts(profile, work));

        (GraphicsDevice gd, Swapchain? swapchain) = headless is null ? InitGraphics(window, config) : (headless, null);
        Encoding contentEncoding = GameEncoding.Get(profile.EncodingName);
        ContentManager contentMgr = headless is null ? CreateContentManager(gd, profile, contentEncoding)
            : new ContentManager(profile.ContentRoot, new MobileImages(gd), profile.MountPoints,
                contentEncoding, profile.Encryption);
        var startVM = Task.Run(() => LoadStartupScript(profile, log, work, contentMgr));
        (GlyphRasterizer glyphRasterizer, FontSettings fontSettings) = await loadFonts;

        var inputContext = new InputContext(window);
        (NsScriptVM vm, CompilingModuleLocator scripts, NsScriptThreadState mainThreadState) = await startVM;
        var renderContext = new RenderContext(
            window,
            config,
            profile,
            gd,
            swapchain,
            contentMgr,
            glyphRasterizer,
            vm.SystemVariables
        );

        AudioContext audioContext = await initAudio;

        log.Info(
            $"""
            Init successful.
            Graphics backend: {gd.BackendType.ToString()}
            Audio backend: {audioContext.Device.Backend.ToString()}
            """
        );

        (Process process, Thread thread) = CreateProcess(mainThreadState, profile.SysScripts.Startup, fontSettings);
        var world = new World(process, thread);
        var ctx =  new GameContext
        {
            Window = window,
            AudioContext = audioContext,
            Content = contentMgr,
            GlyphRasterizer = glyphRasterizer,
            Profile = profile,
            WorkDirectory = work,
            RenderContext = renderContext,
            FontSettings = fontSettings,
            InputContext = inputContext,
            VM = vm,
            Scripts = scripts,
            World = world,
            RootLog = log
        };
        ctx.Builtins = new Builtins(ctx);
        ctx.InitializeSaves();
        return ctx;
    }

    private static async Task<(GlyphRasterizer, FontSettings)> LoadFonts(GameProfile gameProfile, string? work)
    {
        var glyphRasterizer = new GlyphRasterizer();
        glyphRasterizer.SetDefaultFontFamily(gameProfile.FontFamily);
        var defaultFont = new FontFaceKey(gameProfile.FontFamily, FontStyle.Regular);
        var defaultFontSettings = new FontSettings
        {
            DefaultFont = defaultFont,
            ItalicFont = null,
            DefaultFontSize = gameProfile.FontSize,
            DefaultTextColor = RgbaFloat.White.ToVector4(),
            DefaultOutlineColor = RgbaFloat.Black.ToVector4(),
            RubyFontSizeMultiplier = 0.4f
        };

        if (OperatingSystem.IsWindows())
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            await glyphRasterizer.AddFontAsync($@"{winDir}\Fonts\msgothic.ttc");
        }

        string fonts = Path.Combine(work ?? "", "Fonts");
        if (Directory.Exists(fonts))
        {
            await glyphRasterizer.AddFontsAsync(Directory.EnumerateFiles(fonts, "*.ttf"));
        }

#if TYN_ANDROID
        Log fontLog = LogManager.GetLogger("Fonts");
        foreach (string fontPath in EnumerateAndroidSystemCjkFonts())
        {
            try
            {
                await glyphRasterizer.AddFontAsync(fontPath);
            }
            catch (Exception e)
            {
                fontLog.Warn($"Failed to load system font '{fontPath}': {e.GetBaseException().Message}");
            }
        }
#endif

        return (glyphRasterizer, defaultFontSettings);
    }

#if TYN_ANDROID
    private static IEnumerable<string> EnumerateAndroidSystemCjkFonts()
    {
        const string fontDir = "/system/fonts";
        if (!Directory.Exists(fontDir))
        {
            yield break;
        }

        string[] preferred =
        [
            "NotoSansCJK-Regular.ttc",
            "NotoSansCJKsc-Regular.otf",
            "NotoSansCJK-Regular.otf",
            "NotoSerifCJK-Regular.ttc",
            "NotoSerifCJKsc-Regular.otf",
            "DroidSansFallback.ttf",
            "DroidSansFallbackFull.ttf",
            "SourceHanSansCN-Regular.otf",
            "SourceHanSans-Regular.otf",
            "SourceHanSerif-Regular.otf"
        ];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in preferred)
        {
            string path = Path.Combine(fontDir, name);
            if (File.Exists(path))
            {
                seen.Add(name);
                yield return path;
            }
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(fontDir);
        }
        catch (Exception)
        {
            yield break;
        }
        Array.Sort(files, StringComparer.Ordinal);
        foreach (string path in files)
        {
            string name = Path.GetFileName(path);
            if (seen.Contains(name))
            {
                continue;
            }
            if (name.Contains("CJK", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Fallback", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("SourceHan", StringComparison.OrdinalIgnoreCase))
            {
                seen.Add(name);
                yield return path;
            }
        }
    }
#endif

    private static AudioContext InitAudio(Config config)
    {
        Log log = LogManager.GetLogger("audio");
        var audioParameters = AudioParameters.Default;
        AudioBackend backend = AudioDevice.GetPlatformDefaultBackend();
        if (config.PreferredAudioBackend is { } preferredBackend && AudioDevice.IsBackendAvailable(preferredBackend))
        {
            backend = preferredBackend;
        }

        var audioDevice = AudioDevice.Create(backend, audioParameters, log);
        return new AudioContext(audioDevice);
    }

    private static (GraphicsDevice device, Swapchain swapchain) InitGraphics(GameWindow window, Config configuration)
    {
        var options = new GraphicsDeviceOptions(debug: false, swapchainDepthFormat: null, configuration.EnableVSync);
        options.PreferStandardClipSpaceYDirection = true;
#if DEBUG
        options.Debug = true;
#endif
        GraphicsBackend backend = configuration.GraphicsBackend;
        ScreenSizeU renderResolution = window.Size;
        var swapchainDesc = new SwapchainDescription(
            window.SwapchainSource,
            renderResolution.Width,
            renderResolution.Height,
            options.SwapchainDepthFormat,
            options.SyncToVerticalBlank
        );

        if (backend is GraphicsBackend.OpenGL or GraphicsBackend.OpenGLES)
        {
            var wnd = (Sdl3Window)window;
            GraphicsDevice glDevice = backend == GraphicsBackend.OpenGL
                ? VeldridStartupGL.CreateDefaultOpenGLGraphicsDevice(options, wnd, backend)
                : GraphicsDevice.CreateOpenGLES(options, swapchainDesc);
            return (glDevice, glDevice.MainSwapchain.NotNull());
        }

        GraphicsDevice device = backend switch
        {
            GraphicsBackend.Direct3D11 => GraphicsDevice.CreateD3D11(options),
            GraphicsBackend.Vulkan => GraphicsDevice.CreateVulkan(options),
            _ => throw new Exception($"Backend {backend} is not currently supported.")
        };

        Swapchain swapchain = device.ResourceFactory.CreateSwapchain(in swapchainDesc);
        return (device, swapchain);
    }

    private static ContentManager CreateContentManager(GraphicsDevice device, GameProfile gameProfile, Encoding encoding)
    {
        TextureLoader textureLoader = OperatingSystem.IsWindows()
            ? new WicTextureLoader(device)
            : new FFmpegTextureLoader(device);

        var content = new ContentManager(gameProfile.ContentRoot, textureLoader, gameProfile.MountPoints,
            encoding, gameProfile.Encryption);
        return content;
    }

    internal static DefaultSourceReferenceResolver CreateScriptResolver(GameProfile gameProfile, ContentManager content)
        => CreateScriptResolver(gameProfile.ContentRoot, gameProfile.ScriptRoot, content);

    internal static DefaultSourceReferenceResolver CreateScriptResolver(
        string contentRoot, string scriptRootName, ContentManager content)
    {
        string scriptRoot = NormalizeScriptRoot(scriptRootName);
        string nssFolder = Path.Combine(contentRoot, scriptRootName);
        string[] virtualScripts = content.EnumerateFiles(scriptRoot, "*.nss")
            .Select(path => path.StartsWith(scriptRoot + "/", StringComparison.OrdinalIgnoreCase)
                ? path[(scriptRoot.Length + 1)..]
                : path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new DefaultSourceReferenceResolver(
            nssFolder,
            virtualScripts,
            relativePath => content.TryOpenStream(ToVirtualScriptPath(scriptRoot, relativePath)));
    }

    internal static string ToVirtualScriptPath(string scriptRoot, string relativePath)
    {
        string root = NormalizeScriptRoot(scriptRoot);
        string relative = relativePath.Replace('\\', '/').TrimStart('/');
        return string.IsNullOrEmpty(root) ? relative : root + "/" + relative;
    }

    private static string NormalizeScriptRoot(string scriptRoot)
        => scriptRoot.Replace('\\', '/').Trim('/');

    private static void LogCompilationDiagnostics(Log log, System.Collections.Immutable.ImmutableArray<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
        {
            (LinePosition start, _) = diagnostic.Location.GetLineSpan();
            string file = diagnostic.Location.FilePath.FileName;
            string message =
                $"{diagnostic.Severity}: {diagnostic.Message} ({file}:{start.Line + 1}:{start.Column + 1})";
            switch (diagnostic.Severity)
            {
                case DiagnosticSeverity.Error:
                    log.Error(message);
                    break;
                case DiagnosticSeverity.Warning:
                    log.Warn(message);
                    break;
                default:
                    log.Info(message);
                    break;
            }
        }
    }

    private static (NsScriptVM vm, CompilingModuleLocator scripts, NsScriptThreadState mainThread) LoadStartupScript(
        GameProfile gameProfile, Log log, string? work, ContentManager content)
    {
        DirectoryInfo tempDir = work == null ? Directory.CreateTempSubdirectory("NitroSharp")
            : Directory.CreateDirectory(Path.Combine(work, $"scripts-{Guid.NewGuid():N}"));

        const string globalsFileName = "_globals";

        string nssFolder = Path.Combine(gameProfile.ContentRoot, gameProfile.ScriptRoot);
        string bytecodeCacheDir = tempDir.FullName;
        string globalsPath = Path.Combine(bytecodeCacheDir, globalsFileName);
        Encoding? sourceEncoding = gameProfile.DetectEncoding ? null : GameEncoding.Get(gameProfile.EncodingName);

        // Only the startup scripts and what they refer to statically. Story scripts are named at run
        // time and get compiled when first called.
        // NPS games have no NSS files: their scripts are translated when they are asked for.
        NpsScripts? nps = gameProfile.Nps is { } settings
            ? new NpsScripts(settings, content, gameProfile.ScriptRoot, gameProfile.FontFamily,
                sourceEncoding, LogManager.GetLogger("Nps").Warn)
            : null;
        if (nps is not null) { sourceEncoding = NpsScripts.OutputEncoding; }
        DefaultSourceReferenceResolver resolver = nps is not null
            ? new DefaultSourceReferenceResolver(nssFolder, nps.Names, nps.TryOpen)
            : CreateScriptResolver(gameProfile, content);

        SystemScripts sysScripts = gameProfile.SysScripts;
        string[] moduleNames =
        [
            sysScripts.Startup,
            sysScripts.Backlog,
            sysScripts.Menu,
            sysScripts.Load,
            sysScripts.Save
        ];

        string[] existingModules = moduleNames
            .Where(x => resolver.TryResolvePath(x) is not null)
            .ToArray();
        IEnumerable<string> nonExistingModules = moduleNames.Except(existingModules);

        foreach (string nonExistingModule in nonExistingModules)
        {
            log.Warn($"System module '{nonExistingModule}' is missing");
        }

        var compilation = new Compilation(resolver, sourceEncoding);
        var session = new CompilationSession(compilation);
        TimeSpan compilationTime;
        using (TimingScope.Start(out compilationTime))
        {
            SourceModuleSymbol[] modules = existingModules
                .Select(compilation.GetSourceModule)
                .ToArray();
            LogCompilationDiagnostics(log, session.Compile(
                modules, name => Compilation.CreateModuleFile(bytecodeCacheDir, name)));
            using FileStream globals = File.Create(globalsPath);
            session.WriteGlobals(globals);
        }
        log.Info($"Compilation finished in {compilationTime.TotalMilliseconds} ms.");

        string scriptRoot = NormalizeScriptRoot(gameProfile.ScriptRoot);
        var scripts = new CompilingModuleLocator(
            session,
            bytecodeCacheDir,
            nssFolder,
            sourceEncoding,
            nps is not null
                ? nps.TryOpen
                : relativePath => content.TryOpenStream(ToVirtualScriptPath(scriptRoot, relativePath)))
        {
            Background = true,
            DiagnosticReported = diagnostic => LogCompilationDiagnostics(log, [diagnostic])
        };
        var vm = new NsScriptVM(scripts, File.OpenRead(globalsPath));
        string moduleName = Path.ChangeExtension(gameProfile.SysScripts.Startup, null);
        NsScriptThreadState mainThread = vm.CreateThread(moduleName, "main")!.Value;
        return (vm, scripts, mainThread);
    }

    private static (Process process, Thread thread) CreateProcess(
        in NsScriptThreadState threadState,
        string modulePath,
        FontSettings fontSettings)
    {
        string moduleName = Path.GetFileNameWithoutExtension(modulePath);
        var process = new Process(EntityName.Parse(moduleName), parent: null, fontSettings);
        var thread = new Thread(EntityName.Parse("main"), parent: process, threadState, isMain: true);
        return (process, thread);
    }
}
