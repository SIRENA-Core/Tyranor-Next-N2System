using System;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;
using Xunit;
using DesignSize = NitroSharp.Size<NitroSharp.DesignPixel>;

namespace NitroSharp.Tests;

/// <summary>Where the save system, the official screens and the Android back key meet.</summary>
public sealed partial class SaveTests
{
    private const string StoryScript = """
        chapter main { WaitKey(); }

        scene talk
        {
        <PRE box00>
        [text001]
        第一页的正文。

        第二页的正文。</PRE>
            WaitKey();
        }
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LoadStopsSkippingWhenTheGameAsksForIt(bool stops)
    {
        using var game = new Harness(_root, "chapter main { $SYSTEM_skip = false; $SYSTEM_text_auto = false; WaitKey(); }");
        game.Host.LoadStopsSkipping = stops;
        Assert.True(game.Vm.SystemVariables.TrySet("SYSTEM_skip", true));
        Assert.True(game.Vm.SystemVariables.TrySet("SYSTEM_text_auto", true));
        Assert.True(game.Saves.Save(1));
        Assert.True(game.Saves.Load(1));

        Assert.Equal(!stops, game.Vm.GetGlobal("SYSTEM_skip").AsBool());
        Assert.Equal(!stops, game.Vm.GetGlobal("SYSTEM_text_auto").AsBool());
    }

    [Fact]
    public void LoadBringsBackTheBacklog()
    {
        using var game = new Harness(_root);
        var backlog = new Backlog();
        game.Saves.Register(backlog);
        backlog.Add("第一句");
        backlog.Add("第二句");
        Assert.True(game.Saves.Save(1));

        backlog.Clear();
        backlog.Add("读档前的另一句");
        Assert.True(game.Saves.Load(1));

        Assert.Equal(["第一句", "第二句"], backlog.Entries);
    }

    [Fact]
    public void LoadBringsBackTheDialoguePageBeingRead()
    {
        using var game = new Harness(_root, StoryScript);
        World world = game.Host.World;
        Thread main = world.MainProcess.MainThread;
        NsScriptThreadState scene = game.Vm.CreateThread("game", "talk")!.Value;
        DialogueBlockRef block = game.Vm.FindDialogueBlock(ref scene, "talk", "text001")!.Value;
        var font = new FontSettings
        {
            DefaultFont = new FontFaceKey("VL Gothic", FontStyle.Regular),
            DefaultFontSize = new PtFontSize(18),
            Vertical = true
        };
        // Text, wait, clear, text: the reader is on the second page, four characters in.
        var position = new DialogueTextState(
            block, font, 800, 200, 30, Events: 4, Revealed: 4, Waiting: true, Done: false,
            NoLog: false, NoIcon: true, Instant: false);
        DialogueText text = game.Host.RestoreDialogueText(EntityName.Parse("page"), main, 7, position);
        world.AddEntity(text).SetAlias(EntityAlias.Parse("text001"));
        // SetVertex: the scripts turn vertical text around its corner.
        text.Pivot = Vector2.Zero;
        main.Wait(new Thread.WaitOperation(Thread.WaitCondition.TextPage, EntityQuery.Parse("@text001"), null));
        world.BeginFrame();
        DesignSize size = text.GetSize(null!);
        Assert.True(size.Width > 0);
        Assert.True(game.Saves.Save(1));

        world.DestroyEntity(text);
        world.BeginFrame();
        Assert.True(game.Saves.Load(1));

        Thread restoredMain = game.Host.World.MainProcess.MainThread;
        var found = game.Host.World.Query(EntityQuery.Parse("@text001"));
        Assert.Equal(1, found.Count);
        DialogueText restored = Assert.IsType<DialogueText>(found[0]);
        Assert.Equal(Thread.WaitCondition.TextPage, restoredMain.PendingWait!.Value.Condition);
        DialogueTextState state = restored.State;
        Assert.Equal((4, 4.0f, true, false), (state.Events, state.Revealed, state.Waiting, state.Done));
        Assert.True(state.Font.Vertical);
        Assert.True(state.NoIcon);
        Assert.Equal(size, restored.GetSize(null!));
        Assert.Equal(7, restored.Priority);
        Assert.Equal(Vector2.Zero, restored.Pivot);
    }

    [Fact]
    public void SkippingShowsEachPageWholeWhileReadingTypesIt()
    {
        using var game = new Harness(_root, StoryScript + "\nchapter flags { $SYSTEM_skip = false; $SYSTEM_text_auto = false; }");
        World world = game.Host.World;
        NsScriptThreadState scene = game.Vm.CreateThread("game", "talk")!.Value;
        DialogueBlockRef block = game.Vm.FindDialogueBlock(ref scene, "talk", "text001")!.Value;
        var font = new FontSettings
        {
            DefaultFont = new FontFaceKey("VL Gothic", FontStyle.Regular),
            DefaultFontSize = new PtFontSize(18)
        };
        var start = new DialogueTextState(
            block, font, 800, 200, 30, Events: 0, Revealed: 0, Waiting: false, Done: false,
            NoLog: false, NoIcon: true, Instant: false);
        DialogueText NewText() => game.Host.RestoreDialogueText(
            EntityName.Parse("page"), world.MainProcess.MainThread, 7, start);
        using var input = new InputContext(new KeyWindow());
        var context = (GameContext)RuntimeHelpers.GetUninitializedObject(typeof(GameContext));
        Set(nameof(GameContext.InputContext), input);
        Set(nameof(GameContext.VM), game.Vm);
        Set(nameof(GameContext.GlyphRasterizer), Host.Rasterizer);

        // Reading: typed over time, and the page stays until the reader turns it.
        DialogueText read = NewText();
        Assert.Equal(PageStatus.Waiting, read.Step(context, out _));
        Assert.Equal(0, read.State.Revealed);
        read.Reveal(40, skipping: false);
        Assert.False(read.FullyRevealed);
        read.Reveal(10_000, skipping: false);
        Assert.True(read.WaitingForInput);
        int page = read.State.Events;
        Assert.Equal(PageStatus.Waiting, read.Step(context, out _));
        Assert.Equal(page, read.State.Events);

        // Skip switched on in the middle of a page.
        DialogueText interrupted = NewText();
        interrupted.Step(context, out _);
        interrupted.Reveal(1, skipping: true);
        Assert.True(interrupted.FullyRevealed);

        // Skipping: every frame has a whole page.
        Assert.True(game.Vm.SystemVariables.TrySet("SYSTEM_skip", true));
        DialogueText skipped = NewText();
        int pages = 0;
        while (skipped.Step(context, out _) == PageStatus.Waiting)
        {
            pages++;
            Assert.True(skipped.State.Revealed > 0);
            Assert.True(skipped.FullyRevealed);
        }
        Assert.Equal(2, pages);

        void Set(string property, object value)
            => typeof(GameContext)
                .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(context, value);
    }

    [Fact]
    public void SetColorTintsWithoutTouchingTheFade()
    {
        using var game = new Harness(_root);
        World world = game.Host.World;
        var rect = new SolidColorRect(EntityName.Parse("st"), world.MainProcess.MainThread, 1, RgbaFloat.White, default);
        rect.Color.SetAlpha(0.5f);
        world.AddEntity(rect);
        world.BeginFrame();
        var context = (GameContext)RuntimeHelpers.GetUninitializedObject(typeof(GameContext));
        typeof(GameContext).GetField("<World>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(context, world);

        new Builtins(context).SetColor(EntityQuery.Parse("st"), NsColor.FromRgb(0xff8000));

        Assert.Equal(new Vector4(1, 128 / 255.0f, 0, 0.5f), rect.Color.ToVector4());
    }

    [Fact]
    public void EngineSuppliedDefaultsReachTheScript()
    {
        using var game = new Harness(_root, """
            chapter main
            {
                #SYSTEM_sound_volume_bgm = #SYSTEM_sound_volume_bgm_default;
                WaitKey();
            }
            """);
        Assert.True(game.Vm.SystemVariables.TrySetNumber("SYSTEM_sound_volume_bgm_default", 600));
        game.RunToInput();

        Assert.Equal(600, game.Flag("SYSTEM_sound_volume_bgm"));
    }

    [Fact]
    public void BackRouteDependsOnTheScreen()
    {
        (Key, string)? menu = (Key.M, "nss/sys_menu.nss");
        BackRoute route(string? screen, bool locked = false, bool reading = true, bool movie = false)
            => BackRoute.Decide(movie, screen, "sys_menu", menu, locked, reading);

        Assert.Equal(new BackRoute(BackKind.OpenMenu, "nss/sys_menu.nss"), route(null));
        Assert.Equal(new BackRoute(BackKind.PressKey, Key: Key.M), route("sys_menu"));
        Assert.Equal(BackKind.Cancel, route("sys_config").Kind);
        Assert.Equal(BackKind.Cancel, route("sys_backlog", locked: true).Kind);
        // Title screen and choices lock the menu: the game decides.
        Assert.Equal(BackKind.Game, route(null, locked: true).Kind);
        Assert.Equal(BackKind.Game, route(null, reading: false).Kind);
        Assert.Equal(BackKind.Swallow, route(null, movie: true).Kind);
        // A game without its own menu shortcut keeps the plain behaviour.
        Assert.Equal(BackKind.Game, BackRoute.Decide(false, null, "sys_menu", null, false, true).Kind);
    }

    [Fact]
    public void BackOnTheStoryOpensTheMenuWithoutAskingToQuit()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Escape, down: true);
        keyboard.Frame(new BackRoute(BackKind.OpenMenu, "nss/sys_menu.nss"));

        Assert.True(keyboard.Input.TryConsumeShortcut(out string script));
        Assert.Equal("nss/sys_menu.nss", script);
        Assert.False(keyboard.IsSet("keydown_esc"));
        Assert.False(keyboard.IsSet("r_button_down"));
    }

    [Fact]
    public void BackOnASystemScreenOnlyCancels()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Escape, down: true);
        keyboard.Frame(new BackRoute(BackKind.Cancel));

        Assert.True(keyboard.IsSet("r_button_down"));
        Assert.False(keyboard.IsSet("keydown_esc"));
        Assert.False(keyboard.Input.TryConsumeShortcut(out _));
    }

    [Fact]
    public void BackOnTheMenuPressesItsOwnKeyOnly()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Escape, down: true);
        keyboard.Frame(new BackRoute(BackKind.PressKey, Key: Key.L));

        Assert.True(keyboard.IsSet("keydown_l"));
        Assert.False(keyboard.IsSet("r_button_down"));
        Assert.False(keyboard.IsSet("keydown_esc"));
    }

    [Fact]
    public void ATapThatEndsASelectLoopDoesNotReachTheNextOne()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Click(MouseButton.Left, down: true);
        keyboard.Frame();
        Assert.NotNull(keyboard.Input.PendingClick);

        // The dialog saw the button variable and left its loop.
        var context = (GameContext)RuntimeHelpers.GetUninitializedObject(typeof(GameContext));
        Set(context, nameof(GameContext.World), keyboard.World);
        Set(context, nameof(GameContext.InputContext), keyboard.Input);
        new Builtins(context).SelectEnd();

        Assert.Null(keyboard.Input.PendingClick);

        static void Set(object target, string property, object value)
            => target.GetType()
                .GetField($"<{property}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(target, value);
    }

    [Fact]
    public void DraggingTheBacklogTextMovesItsScrollbar()
    {
        var bar = new Scrollbar("bar", null, 0, new Vector2(0, 100), new Vector2(0, 0), 0, "",
            SpriteTexture.SolidColor(default, new NitroSharp.SizeU<NitroSharp.DesignPixel>(1, 1))) { LineStep = 0.1f };
        var view = new BacklogView("log", null, 0, new Backlog(), null!, new FontSettings(), 10, 20, 10)
        {
            Scrollbar = bar
        };
        var size = new DesignSize(200, 200);

        view.DragText(pressed: true, down: true, new Vector2(50, 50), size);
        view.DragText(pressed: false, down: true, new Vector2(50, 90), size);
        Assert.Equal(0.2f, bar.Value, precision: 3);

        // A finger that started outside the text does nothing, nor does a released one.
        view.DragText(pressed: false, down: false, new Vector2(50, 90), size);
        view.DragText(pressed: true, down: true, new Vector2(500, 50), size);
        view.DragText(pressed: false, down: true, new Vector2(500, 150), size);
        Assert.Equal(0.2f, bar.Value, precision: 3);
    }

    // A dialog zooms all parts of its buttons, hidden ones too, then waits for them.
    [Fact]
    public void AHiddenItemStillFinishesItsAnimation()
    {
        var process = new Process("menu", null, new FontSettings());
        var main = new Thread("main", process, default, isMain: true);
        var world = new World(process, main);
        var part = world.AddEntity(new SolidColorRect(
            "part", main, 0, Veldrid.RgbaFloat.White, new DesignSize(1, 1)));
        world.BeginFrame();
        part.Disable();
        main.Disable(); // no script to run here
        part.Fade(0, TimeSpan.FromMilliseconds(100), NsEaseFunction.Linear);
        Assert.True(Builtins.IsBusy(part));

        var context = (GameContext)RuntimeHelpers.GetUninitializedObject(typeof(GameContext));
        typeof(GameContext).GetField("<DeltaTime>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(context, 60.0f);
        for (int i = 0; i < 4; i++) { process.Update(context); }

        Assert.False(Builtins.IsBusy(part));
    }
}
