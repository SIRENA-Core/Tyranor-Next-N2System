using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using NitroSharp.Content;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.VM;
using NitroSharp.Saving;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;
using Xunit;
using ZeroLog;
using DesignSize = NitroSharp.Size<NitroSharp.DesignPixel>;
using DesignRectU = NitroSharp.RectangleU<NitroSharp.DesignPixel>;
using TextureSizeU = NitroSharp.SizeU<NitroSharp.TexturePixel>;

namespace NitroSharp.Tests;

public sealed partial class SaveTests : IDisposable
{
    private const string Script = """
        chapter main
        {
            $count = 1;
            Array($list, 10, 20, 30);
            AssocArray($list, "x", "y", "z");
            #shared = 7;
            $SYSTEM_menu_open = false;
            #SYSTEM_save_path = "";
            WaitKey();
            $count = $count + 1;
            $probe = $count + $list["y"];
            $list["y"] = 99;
            WaitKey();
            $probe = $count + $list["y"];
            WaitKey();
        }
        """;

    private readonly string _root = Directory.CreateTempSubdirectory("n2-save-test").FullName;

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (string directory in Directory.GetDirectories(_root, "*", SearchOption.AllDirectories))
            {
                File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void ALoadBringsBackTheCameraAndTheEffects()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        World world = game.Host.World;
        var camera = new Camera("cam", world.MainProcess.MainThread);
        camera.MoveTo(NsCoordinate.FromValue(ConstantValue.Number(30)), default, new NsNumeric(500, false), TimeSpan.Zero, default);
        camera.MoveTo(NsCoordinate.FromValue(ConstantValue.Delta(100)), default, new NsNumeric(300, true), TimeSpan.FromSeconds(1), default);
        camera.Advance(0);
        camera.Advance(500);
        world.AddEntity(camera);
        var snow = world.AddEntity(new ParticleEffect("snow", world.MainProcess.MainThread, 800, new DesignSize(1024, 580),
            new ParticleSettings(false, "cg/a.png", 15, 4, 64, default), null));
        snow.Transform.Position = new Vector3(5, 6, 0);
        world.AddEntity(new BackdropEffect("lens", world.MainProcess.MainThread, 900, new DesignSize(10, 10), "Lens"));
        world.BeginFrame();
        Register(game);
        Assert.True(game.Saves.Save(4));

        using var cold = new Harness(_root);
        Register(cold);
        Assert.True(cold.Saves.Load(4));
        World loaded = cold.Host.World;
        var restored = Assert.IsType<Camera>(loaded.Get(EntityPath.Parse("cam")));
        Assert.Equal(new Vector3(80, 0, 650), restored.Position);
        Assert.True(restored.IsAnimationActive(AnimationKind.Move));
        restored.Advance(500);
        Assert.Equal(new Vector3(130, 0, 800), restored.Position);
        var effect = Assert.IsType<ParticleEffect>(loaded.Get(EntityPath.Parse("snow")));
        Assert.Equal(15, effect.Particles.Length);
        Assert.Equal(new Vector3(5, 6, 0), effect.Transform.Position);
        Assert.Equal("Lens", Assert.IsType<BackdropEffect>(loaded.Get(EntityPath.Parse("lens"))).Effect);

        static void Register(Harness harness)
        {
            harness.Saves.RegisterEntity(Camera.EntityKind, Camera.Load);
            harness.Saves.RegisterEntity(BackdropEffect.EntityKind, BackdropEffect.Load);
            harness.Saves.RegisterEntity(ParticleEffect.EntityKind, (n, p, r) => ParticleEffect.Load(n, p, r, null));
        }
    }

    [Fact]
    public void ALoadKeepsWhatIsToBeDestroyedWhenIdle()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        World world = game.Host.World;
        var old = world.AddEntity(new BlankEntity("StL01", world.MainProcess.MainThread));
        world.AddEntity(new BlankEntity("StL02", world.MainProcess.MainThread));
        world.BeginFrame();
        old.Request(NsEntityAction.DestroyWhenIdle);
        Assert.True(game.Saves.Save(4));

        using var cold = new Harness(_root);
        Assert.True(cold.Saves.Load(4));
        World loaded = cold.Host.World;
        Assert.True(loaded.Get(EntityPath.Parse("StL01"))!.DestroyWhenIdle);
        Assert.False(loaded.Get(EntityPath.Parse("StL02"))!.DestroyWhenIdle);

        // The builtins learn of it from the tree, since nothing asked for it in this world.
        var disused = new List<Entity>();
        Builtins.CollectDisused(loaded.MainProcess, disused);
        Assert.Equal("StL01", Assert.Single(disused).Name.Value);
    }

    [Fact]
    public void ModulesAreFoundInAnyCase()
    {
        using var game = new Harness(_root, modules: new Dictionary<string, string>
        {
            ["sys_menu.nss"] = "chapter main { $menu = 1; }"
        });
        // One compiled at startup and one on demand.
        Assert.NotNull(game.Vm.CreateThread("Game", "main"));
        Assert.NotNull(game.Vm.CreateThread("sys_Menu", "main"));
        Assert.NotNull(game.Vm.CreateThread("sys_menu", "main"));
    }

    [Fact]
    public void ColdStartRestoresVariablesArraysThreadAndEntities()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        game.SetUpScene();
        Assert.True(game.Saves.Save(3));

        // Move on, so that nothing of the saved state is left by accident.
        game.RunToInput();
        Assert.Equal(22, game.Number("probe"));
        game.Host.World.DestroyEntities(EntityQuery.Parse("*"));

        using var cold = new Harness(_root);
        Assert.Equal(7, cold.Flag("shared"));
        Assert.True(cold.Saves.Load(3));

        Assert.Equal(1, cold.Number("count"));
        cold.RunToInput();
        Assert.Equal(2, cold.Number("count"));
        Assert.Equal(22, cold.Number("probe"));
        cold.RunToInput();
        Assert.Equal(101, cold.Number("probe"));

        World world = cold.Host.World;
        Thread main = world.MainProcess.MainThread;
        Assert.Same(main, world.StartupThread);

        var rect = Assert.IsType<SolidColorRect>(world.Get(EntityPath.Parse("group/rect")));
        Assert.Equal(new Vector3(12, 34, 0), rect.Transform.Position);
        Assert.Equal(0.25f, rect.Color.R);
        Assert.Equal(BlendMode.Additive, rect.BlendMode);
        Assert.True(rect.IsLocked);
        Assert.True(rect.IsAnimationActive(AnimationKind.Fade));
        Assert.True(world.Query(EntityQuery.Parse("@box")) is [var found] && ReferenceEquals(found, rect));

        var sprite = Assert.IsType<Sprite>(world.Get(EntityPath.Parse("sprite")));
        Assert.Equal("cg/a.png", sprite.Texture.AssetPath);
        Assert.Equal(5u, sprite.Texture.SourceRectangle!.Value.Width);
        Assert.True(sprite.CompareTo(rect) > 0);

        var choice = Assert.IsType<Choice>(world.Get(EntityPath.Parse("choice")));
        Assert.NotNull(choice.MouseUsual);
        Assert.False(choice.MouseOver!.IsEnabled);
        Assert.Single(cold.Host.Choices!.NextFocus);

        var worker = Assert.IsType<Thread>(world.Get(EntityPath.Parse("worker")));
        Assert.True(worker.IsRunning);
        Assert.True(worker.IsPaused);
    }

    [Fact]
    public void MenuSaveExcludesTheMenuAndKeepsStateFromBeforeIt()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        game.Saves.BeginSystemMenu();
        var menu = new Thread("sys_save", game.Host.World.MainProcess, game.NewThread(), isMain: false) { IsSystem = true };
        menu.Start();
        game.Host.World.AddEntity(menu);
        game.Host.World.AddEntity(new BlankEntity("panel", menu));
        game.SetVariable("SYSTEM_menu_open", ConstantValue.True);
        game.SetVariable("count", ConstantValue.Number(41));
        Assert.True(game.Host.World.HasActiveSystemThread);

        game.Saves.RequestSave(1);
        Assert.False(game.Saves.Exists(1));
        game.Saves.EndFrame();
        Assert.True(game.Saves.Exists(1));

        byte[] png = game.Saves.Store.ReadBytes("0001/thum.npf")!;
        Assert.Equal(0x89, png[0]);
        Assert.Equal(160, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(90, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        var image = StbImageSharp.ImageResult.FromMemory(png, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(200, image.Data[0]);

        game.Saves.RequestLoad(1);
        game.Saves.EndFrame();
        Assert.False(game.Host.World.HasActiveSystemThread);
        Assert.Null(game.Host.World.Get(EntityPath.Parse("sys_save")));
        Assert.Equal(41, game.Number("count"));
        Assert.False(game.Vm.CaptureVariables("SYSTEM_menu_open")["SYSTEM_menu_open"].AsBool());
        Assert.True(game.Host.InputCleared > 0);
    }

    [Fact]
    public void DamagedSaveFallsBackToBackupAndTwoDamagedFilesAreHarmless()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        Assert.True(game.Saves.Save(2));
        game.RunToInput();
        Assert.True(game.Saves.Save(2));

        string file = Path.Combine(game.Primary, "0002", "save.dat");
        Assert.True(File.Exists(file + ".bak"));
        byte[] bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 0x55;
        File.WriteAllBytes(file, bytes);
        Assert.True(game.Saves.Load(2));
        Assert.Equal(1, game.Number("count"));

        // A damaged file must not replace the good backup.
        Assert.True(game.Saves.Save(2));
        Assert.True(SaveStore.TryOpen(File.ReadAllBytes(file + ".bak"), out _));

        game.SetVariable("count", ConstantValue.Number(50));
        File.WriteAllText(file, "garbage");
        File.WriteAllBytes(file + ".bak", [1, 2, 3]);
        Process before = game.Host.World.MainProcess;
        Assert.False(game.Saves.Load(2));
        Assert.Same(before, game.Host.World.MainProcess);
        Assert.Equal(50, game.Number("count"));
    }

    [Fact]
    public void ChangedScriptIsRejected()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        Assert.True(game.Saves.Save(4));
        using var changed = new Harness(_root, Script.Replace("$count = 1;", "$count = 1; $count = 1;"));
        Assert.False(changed.Saves.Load(4));
    }

    [Fact]
    public void UnwritableGameFolderUsesThePrivateDirectory()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        Directory.CreateDirectory(Path.GetDirectoryName(game.Primary)!);
        File.WriteAllText(game.Primary, "a file blocks the save directory");

        Assert.True(game.Saves.Save(5));
        Assert.True(File.Exists(Path.Combine(game.Fallback, "0005", "save.dat")));
        using var cold = new Harness(_root);
        Assert.True(cold.Saves.Load(5));
        Assert.Equal(7, cold.Flag("shared"));
    }

    [Fact]
    public void DeletedSlotStaysDeletedEvenWhenTheGameFolderBecameReadOnly()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        Assert.True(game.Saves.Save(6));
        Assert.True(game.Saves.Save(7));
        game.Saves.Delete(6);
        Assert.False(game.Saves.Exists(6));
        Assert.False(Directory.Exists(Path.Combine(game.Primary, "0006")));

        if (OperatingSystem.IsWindows() || Environment.UserName == "root") { return; }
        string slot = Path.Combine(game.Primary, "0007");
        File.SetUnixFileMode(slot, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        game.Saves.Delete(7);
        Assert.False(game.Saves.Exists(7));
        Assert.True(game.Saves.Save(7));
        Assert.True(game.Saves.Exists(7));
        Assert.True(File.Exists(Path.Combine(game.Fallback, "0007", "save.dat")));
    }

    [Fact]
    public void ParticipantsFollowTheirScope()
    {
        using var game = new Harness(_root);
        game.RunToInput();
        var slot = new Participant("backlog", SaveScope.Slot) { Value = "line one" };
        var global = new Participant("mixer", SaveScope.Global) { Value = "loud" };
        game.Saves.Register(slot);
        game.Saves.Register(global);
        Assert.True(game.Saves.Save(8));

        using var cold = new Harness(_root);
        var slotAgain = new Participant("backlog", SaveScope.Slot);
        var globalAgain = new Participant("mixer", SaveScope.Global);
        cold.Saves.Register(slotAgain);
        cold.Saves.Register(globalAgain);
        Assert.Equal("loud", globalAgain.Value);
        Assert.Null(slotAgain.Value);
        Assert.True(cold.Saves.Load(8));
        Assert.Equal("line one", slotAgain.Value);
    }

    [Theory]
    [InlineData("__savedata__/0001/date.npf", "0001/date.npf")]
    [InlineData("__savedata__\\0001\\thum.npf", "0001/thum.npf")]
    [InlineData("__savedata__/../secret", null)]
    [InlineData("__savedata__", null)]
    [InlineData("cg/sys/save/a.png", null)]
    public void OnlySafePathsMapIntoTheSaveDirectory(string path, string? expected)
        => Assert.Equal(expected, SaveStore.MapVirtual(path));

    private const string ReadScript = """
        chapter main
        {
            $q1 = Conquest("nss/game.nss", "block", null);
            $m = Conquest("nss/game.nss", "block", true);
            $q2 = Conquest("nss/game.nss", "block", null);
            $q3 = Conquest("nss/lib.nss", "anything", null);
            Conquest("nss/lib.nss", null, true);
            $q4 = Conquest("nss/lib.nss", "anything", null);
            $q5 = Conquest("nss/game.nss", "story.nss", null);
            WaitKey();
        }
        scene story.nss
        {
            $done = 1;
        }
        """;

    [Fact]
    public void ReadRecordAnswersQueriesMarksScenesAndIsSharedByAllSlots()
    {
        using var game = new Harness(_root, ReadScript);
        game.RunToInput();
        Assert.Equal(0, game.Number("q1"));
        Assert.Equal(1, game.Number("m"));
        Assert.Equal(1, game.Number("q2"));
        Assert.Equal(0, game.Number("q3"));
        Assert.Equal(1, game.Number("q4"));
        Assert.Equal(0, game.Number("q5"));

        game.RunScene("story.nss");
        Assert.True(game.Read.Conquest("nss/game.nss", "story.nss", null));
        Assert.True(game.Saves.Save(0));

        using var cold = new Harness(_root, ReadScript);
        Assert.True(cold.Read.Conquest("nss/game.nss", "story.nss", null));
        Assert.True(cold.Read.Conquest("nss/lib.nss", "other", null));
        Assert.False(cold.Read.Conquest("nss/game.nss", "unread", null));
    }

    [Fact]
    public void EveryShortcutTargetIsCompiledAndCanStartAThread()
    {
        string source = Path.Combine(_root, "nss");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        void Write(string name, string text) => File.WriteAllText(Path.Combine(source, name), text, Encoding.UTF8);
        Write("boot.nss", """
            chapter main
            {
                SetShortcut("S", "nss/first.nss");
                SetShortcut("X", "nss/absent.nss");
            }
            """);
        // Registered by another shortcut target only, and kept in a sub directory.
        Write("first.nss", """
            chapter main { SetShortcut("L", "nss/sub/second.nss"); }
            """);
        Write("sub/second.nss", "chapter main { $loaded = 1; }");

        string output = Path.Combine(_root, "shortcut-out");
        Directory.CreateDirectory(output);
        var compilation = new Compilation(source, Encoding.UTF8);
        EmittedCompilation emitted = compilation.Emit([compilation.GetSourceModule("boot.nss")], output, "_globals");
        Assert.DoesNotContain(emitted.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        using FileStream globals = File.OpenRead(Path.Combine(output, "_globals"));
        var vm = new NsScriptVM(new FileSystemNsxModuleLocator(output, source), globals);
        foreach (string path in new[] { "nss/first.nss", "nss/sub/second.nss" })
        {
            Assert.NotNull(vm.CreateThread(Builtins.ShortcutModuleName(path, "nss"), "main"));
        }
    }

    [Theory]
    [InlineData(4, "A")]
    [InlineData(5, "B")]
    [InlineData(6, "C")]
    [InlineData(15, "L")]
    [InlineData(16, "M")]
    [InlineData(17, "N")]
    [InlineData(19, "P")]
    [InlineData(20, "Q")]
    [InlineData(22, "S")]
    public void ScancodeSentByTheTouchBarTriggersTheScriptShortcut(int scancode, string key)
    {
        using var game = new Harness(_root);
        var window = new KeyWindow();
        using var input = new InputContext(window);
        input.RegisterShortcut(key, "nss/menu.nss");

        window.Press((Key)scancode, down: true);
        input.Update(window, game.Vm.SystemVariables);
        Assert.True(input.TryConsumeShortcut(out string script));
        Assert.Equal("nss/menu.nss", script);
        // A letter must not advance the story as a side effect.
        Assert.False(input.Consume(InputAction.Advance));
        Assert.False(input.ConsumeConfirm());

        window.Press((Key)scancode, down: false);
        input.Update(window, game.Vm.SystemVariables);
        Assert.False(input.TryConsumeShortcut(out _));
    }

    private sealed class KeyWindow : InputSnapshot, GameWindow
    {
        private KeyEvent[] _keys = [];
        private MouseButtonEvent[] _buttons = [];

        public void Press(Key key, bool down) => _keys = [new KeyEvent(0, 0, down, false, key, default, default)];

        public void Click(MouseButton button, bool down) => _buttons = [new MouseButtonEvent(0, 0, button, down, 1)];
        public void Wheel(float amount) => WheelDelta = new Vector2(0, amount);

        public SizeU<ScreenPixel> Size => new(1024, 576);
        public SwapchainSource SwapchainSource => throw new NotSupportedException();
        public bool Exists => true;
        public event Action? CloseRequested { add { } remove { } }
        public event Action Resized { add { } remove { } }
        public void SetCursor(SystemCursor cursor) { }
        public void SetMousePosition(Vector2 position) { }
        public InputSnapshot PumpEvents()
        {
            Refresh();
            _keys = [];
            _buttons = [];
            return this;
        }
        public void Dispose() { }

        public override ReadOnlySpan<KeyEvent> KeyEvents => _keys;
        public override ReadOnlySpan<MouseButtonEvent> MouseEvents => _buttons;
        public override ReadOnlySpan<GamepadEvent> GamepadEvents => [];
        public override ReadOnlySpan<TouchEvent> TouchEvents => [];
    }

    private sealed class Participant(string key, SaveScope scope) : ISaveParticipant
    {
        public string? Value { get; set; }
        public string SaveKey => key;
        public SaveScope SaveScope => scope;
        public void Save(BinaryWriter writer) => writer.Write(Value ?? "");
        public void Load(BinaryReader? reader) => Value = reader?.ReadString();
    }

    private sealed class Loader : TextureLoader
    {
        protected override Texture LoadStaging(Stream stream) => throw new NotSupportedException();
        public override TextureSizeU GetTextureSize(Stream stream) => new(8, 8);
    }

    private sealed class Input : BuiltInFunctions
    {
        public bool Waiting;
        public readonly ReadRecord Read = new("nss");
        public override void WaitForInput() => Waiting = true;
        public override ConstantValue ConquestValue(string file, string? name, bool? mark)
            => ConstantValue.Boolean(Read.Conquest(file, name, mark));
        public readonly List<string> Scenes = [];
        public readonly List<NsCoordinate> Rectangles = [];
        public readonly List<string> Calls = [];
        public override void Move(in EntityQuery query, TimeSpan duration, NsCoordinate dstX, NsCoordinate dstY,
            NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Calls.Add($"Move {query} {duration.TotalMilliseconds} {Show(dstX)} {Show(dstY)} {easeFunction}");
        public override void Fade(in EntityQuery query, TimeSpan duration, NsRational dstOpacity,
            NsEaseFunction easeFunction, TimeSpan waitTimeout)
            => Calls.Add($"Fade {query} {duration.TotalMilliseconds} {dstOpacity.Numerator}");
        private static string Show(NsCoordinate c)
            => c.Value is { } value ? (value.isRelative ? "@" : "") + value.pos : c.Kind.ToString();
        public override void SceneCompleted(string moduleName, string sceneName)
        {
            Read.Mark(moduleName, sceneName);
            Scenes.Add(sceneName);
        }
        public override void CreateRectangle(in EntityPath entityPath, int priority, NsCoordinate x, NsCoordinate y,
            uint width, uint height, NsColor color) => Rectangles.Add(x);
    }

    private sealed class Host(World world, NsScriptVM vm, ContentManager content) : ISaveHost
    {
        private ChoiceController? _choices;
        public int InputCleared;
        public World World => world;
        public NsScriptVM VM => vm;
        public TimeSpan Now => TimeSpan.FromSeconds(100);
        public FontSettings FontSettings { get; set; } = new();
        public ChoiceController? Choices => _choices;
        public ChoiceController ResetChoices() => _choices = new ChoiceController(world);

        public SpriteTexture LoadTexture(string path, DesignRectU? sourceRect)
            => SpriteTexture.FromAsset(content.RequestTexture(path)!.Value, sourceRect);

        public SpriteTexture LoadPixels(byte[] png) => throw new NotSupportedException();
        public byte[]? EncodeTexture(in SpriteTexture texture) => null;

        public Entity CreateTextBlock(EntityName name, Entity parent, int priority, string markup,
            FontSettings font, uint? maxWidth, uint? maxHeight) => new BlankEntity(name, parent);

        private static readonly Lazy<FontContext> s_fonts = new();
        public static GlyphRasterizer Rasterizer => s_fonts.Value.Rasterizer;

        public DialogueText RestoreDialogueText(EntityName name, Entity parent, int priority, DialogueTextState state)
        {
            var text = new DialogueText(
                name, parent, priority, state.Block, DialogueScript.Build(state.Block, state.Font), null!, state.Font,
                state.MaxWidth, state.MaxHeight, state.LineSpacing, new IconPathPattern("cg/%d.png#1"),
                _ => { }, _ => { });
            text.Restore(s_fonts.Value.Rasterizer, state);
            return text;
        }

        public RgbaImage? CaptureScreen()
        {
            var pixels = new byte[320 * 180 * 4];
            Array.Fill(pixels, (byte)200);
            return new RgbaImage(pixels, 320, 180);
        }

        public void ClearInput() => InputCleared++;
        public bool LoadStopsSkipping { get; set; }
    }

    private sealed class Harness : IDisposable
    {
        private readonly Input _builtins = new();
        private readonly ContentManager _content;
        private readonly FileStream _globals;

        /// <param name="modules">Scripts that only get compiled when something calls them.</param>
        public Harness(string root, string script = Script, IReadOnlyDictionary<string, string>? modules = null)
        {
            string work = Path.Combine(root, "src-" + Guid.NewGuid().ToString("N"));
            string source = Path.Combine(work, "nss");
            string output = Path.Combine(work, "out");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(source, "game.nss"), script, Encoding.UTF8);
            foreach ((string name, string text) in modules ?? new Dictionary<string, string>())
            {
                File.WriteAllText(Path.Combine(source, name), text, Encoding.UTF8);
            }
            var compilation = new Compilation(source, Encoding.UTF8);
            var session = new CompilationSession(compilation);
            session.Compile(
                [compilation.GetSourceModule("game.nss")], name => Compilation.CreateModuleFile(output, name));
            using (FileStream globals = File.Create(Path.Combine(output, "_globals"))) { session.WriteGlobals(globals); }
            _globals = File.OpenRead(Path.Combine(output, "_globals"));
            Locator = new CompilingModuleLocator(session, output, source, Encoding.UTF8);
            Vm = new NsScriptVM(Locator, _globals);
            Vm.ScriptError += Errors.Add;

            var assets = Path.Combine(root, "assets");
            Directory.CreateDirectory(Path.Combine(assets, "cg"));
            File.WriteAllBytes(Path.Combine(assets, "cg", "a.png"), [0]);
            _content = new ContentManager(assets, new Loader(), null);

            var process = new Process("game", null, new FontSettings());
            var world = new World(process, new Thread("main", process, NewThread(), isMain: true));
            world.BeginFrame();
            Host = new Host(world, Vm, _content);

            Primary = Path.Combine(root, "game", "savedata");
            Fallback = Path.Combine(root, "private", "savedata");
            Log log = LogManager.GetLogger("test");
            Saves = new SaveManager(Host, new SaveStore(Primary, Fallback, log), "test", log);
            Saves.Register(_builtins.Read);
            Saves.LoadGlobals();
        }

        public NsScriptVM Vm { get; }
        public CompilingModuleLocator Locator { get; }
        public List<string> Errors { get; } = [];
        public List<string> Scenes => _builtins.Scenes;
        public List<NsCoordinate> Rectangles => _builtins.Rectangles;
        public List<string> Calls => _builtins.Calls;
        public Host Host { get; }
        public SaveManager Saves { get; }
        public string Primary { get; }
        public string Fallback { get; }

        public ReadRecord Read => _builtins.Read;

        public void RunScene(string name)
        {
            NsScriptThreadState scene = Vm.CreateThread("game", name)!.Value;
            for (int i = 0; i < 100 && !scene.IsFinished; i++) { Vm.Tick(ref scene, _builtins); }
            Assert.True(scene.IsFinished);
        }

        public NsScriptThreadState NewThread() => Vm.CreateThread("game", "main")!.Value;

        public void RunToInput()
        {
            Thread main = Host.World.MainProcess.MainThread;
            _builtins.Waiting = false;
            for (int i = 0; i < 1000 && !_builtins.Waiting; i++) { Vm.Tick(ref main.State, _builtins); }
            Assert.True(_builtins.Waiting);
        }

        public NsScriptVM.TickResult Tick() => Vm.Tick(ref Host.World.MainProcess.MainThread.State, _builtins);
        public bool Waiting => _builtins.Waiting;

        public float Number(string name) => Vm.CaptureVariables(name)[name].AsNumber()!.Value;

        // Round trip through the public writer: flags have no direct accessor.
        public float Flag(string name)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            new VmStateWriter(Vm, writer).WriteGlobals(flags: true);
            writer.Flush();
            byte[] data = stream.ToArray();
            int at = data.AsSpan().IndexOf([(byte)name.Length, .. Encoding.UTF8.GetBytes(name)]);
            Assert.True(at >= 0);
            return BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(at + 1 + name.Length + 1));
        }

        public void SetVariable(string name, ConstantValue value)
        {
            Thread main = Host.World.MainProcess.MainThread;
            ConstantValue[] args = [ConstantValue.Sigil(NsScript.Syntax.SigilKind.Dollar), ConstantValue.String(name), value];
            Vm.ExecuteVariableValue(args);
        }

        public void SetUpScene()
        {
            World world = Host.World;
            Thread main = world.MainProcess.MainThread;
            var group = world.AddEntity(new BlankEntity("group", main));
            var rect = world.AddEntity(new SolidColorRect(
                "rect", group, 10, new RgbaFloat(0.25f, 0.5f, 0.75f, 1), new DesignSize(20, 30)));
            rect.Transform.Position = new Vector3(12, 34, 0);
            rect.BlendMode = BlendMode.Additive;
            rect.Request(NsEntityAction.Lock);
            rect.Fade(0, TimeSpan.FromSeconds(5), NsEaseFunction.Linear);
            rect.SetAlias(EntityAlias.Parse("box"));

            Assert.True(_content.RequestTexture("cg/a.png") is { } asset && Add(asset));
            bool Add(AssetRef<Texture> texture)
            {
                world.AddEntity(new Sprite("sprite", main, 10,
                    SpriteTexture.FromAsset(texture, new DesignRectU(1, 2, 5, 6))));
                return true;
            }

            var choice = world.AddEntity(new Choice("choice", main));
            choice.InitializeParts(world);
            var other = world.AddEntity(new Choice("other", main));
            other.InitializeParts(world);
            Host.ResetChoices().AddNextFocus(choice, NsFocusDirection.Down, other);

            var worker = world.AddEntity(new Thread("worker", main, NewThread(), isMain: false));
            worker.Start();
            worker.Request(NsEntityAction.Pause);
        }

        public void Dispose()
        {
            Locator.Dispose();
            _content.Dispose();
            _globals.Dispose();
        }
    }
}
