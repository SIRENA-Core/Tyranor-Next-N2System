using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using NitroSharp.Graphics;
using NitroSharp.Input;
using NitroSharp.NsScript;
using NitroSharp.NsScript.Compiler;
using NitroSharp.NsScript.VM;
using NitroSharp.Text;
using NitroSharp.Ui;
using Veldrid;
using Xunit;

namespace NitroSharp.Tests;

public sealed class UiTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("n2-ui").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void ATapShorterThanAFrameStaysClickableUntilASelectLoopPollsIt()
    {
        var window = new FakeWindow();
        using var input = new InputContext(window);
        SystemVariableLookup variables = LoadVariables();

        window.Tap(new Vector2(20, 30));
        input.Update(window, variables);
        Assert.True(input.PointerPressed);
        Assert.True(input.Consume(InputAction.Advance));

        // The loop was busy that frame and only polls two frames later.
        input.Update(window, variables);
        input.Update(window, variables);
        Assert.False(input.PointerPressed);
        Assert.Equal(new Vector2(20, 30), input.PendingClick);

        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, thread);
        var choice = new Choice(EntityName.Parse("A"), thread);
        world.AddEntity(choice);
        choice.InitializeParts(world);
        world.AddEntity(new Sprite(EntityName.Parse("hit"), choice.MouseUsual, 10,
            SpriteTexture.SolidColor(RgbaFloat.White, new SizeU<DesignPixel>(100, 40))));
        world.BeginFrame();

        var controller = new ChoiceController(world);
        var sampled = new ChoiceInputState(input.PendingClick!.Value, true, true, input.PointerDown,
            false, false, false, false, false, true);
        Assert.True(controller.HandleInputEvents(EntityQuery.Parse("A"), sampled, frameId: 1));
        Assert.True(controller.TakeClickUsed());
        Assert.True(choice.MouseClick!.IsEnabled);
        Assert.False(choice.MouseUsual!.IsEnabled);

        input.DiscardPending();
        Assert.Null(input.PendingClick);
    }

    [Fact]
    public void UnusedClicksExpire()
    {
        var window = new FakeWindow();
        using var input = new InputContext(window);
        SystemVariableLookup variables = LoadVariables();
        window.Tap(new Vector2(5, 5));
        for (int frame = 0; frame < 30; frame++) { input.Update(window, variables); }
        Assert.Null(input.PendingClick);
    }

    [Fact]
    public void LoadedTextStartsAtItsWindow()
    {
        var window = new DialogueBox(EntityName.Parse("box"), null, 1, 700, 200);
        window.Transform.Position = new Vector3(50, 406, 0);
        var text = new Sprite(EntityName.Parse("text"), window, 1,
            SpriteTexture.SolidColor(RgbaFloat.White, new SizeU<DesignPixel>(1, 1)));

        Builtins.StartAtWindow(text, window);

        Assert.Equal(new Vector3(50, 406, 0), text.Transform.Position);
    }

    [Fact]
    public void OnlyTextInsideAChoiceIsAChoiceLabel()
    {
        var choice = new Choice(EntityName.Parse("A"), null);
        var part = new BlankEntity(EntityName.Parse("MouseUsual"), choice);
        Assert.True(Builtins.IsChoiceLabel(new BlankEntity(EntityName.Parse("label"), part)));

        var window = new DialogueBox(EntityName.Parse("box"), part, 1, 10, 10);
        Assert.False(Builtins.IsChoiceLabel(new BlankEntity(EntityName.Parse("label"), window)));
        Assert.False(Builtins.IsChoiceLabel(new BlankEntity(EntityName.Parse("label"), null)));
    }

    [Fact]
    public void AChoiceWithoutNamedHitAreaIsClickableOnEveryChild()
    {
        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, thread);
        var choice = new Choice(EntityName.Parse("A"), thread);
        world.AddEntity(choice);
        choice.InitializeParts(world);
        // A short label first, then the wider rectangle meant for clicking.
        foreach ((string name, int width, float x) in new[] { ("label", 40, 0f), ("area", 400, 50f) })
        {
            var sprite = new Sprite(EntityName.Parse(name), choice.MouseUsual, 10,
                SpriteTexture.SolidColor(RgbaFloat.White, new SizeU<DesignPixel>((uint)width, 40)));
            sprite.Transform.Position.X = x;
            world.AddEntity(sprite);
        }
        world.BeginFrame();

        var controller = new ChoiceController(world);
        var click = new ChoiceInputState(new Vector2(300, 20), true, true, true,
            false, false, false, false, false, true);
        Assert.True(controller.HandleInputEvents(EntityQuery.Parse("A"), click, frameId: 1));
    }

    [Fact]
    public void KeyboardFocusStaysAmongTheChoicesTheSelectLoopAsksAbout()
    {
        var process = new Process(EntityName.Parse("test"), null, new FontSettings());
        var thread = new Thread(EntityName.Parse("main"), process, default, isMain: true);
        var world = new World(process, thread);
        // A quick menu button that comes first on screen, then the story's choice.
        foreach (string name in new[] { "Quick", "A" })
        {
            var choice = new Choice(EntityName.Parse(name), thread);
            world.AddEntity(choice);
            choice.InitializeParts(world);
        }
        world.BeginFrame();

        var controller = new ChoiceController(world);
        var idle = new ChoiceInputState(default, false, false, false, false, false, false, false, false);
        var confirm = idle with { Confirm = true };
        Assert.False(controller.HandleInputEvents(EntityQuery.Parse("A"), idle, frameId: 1));
        Assert.False(controller.HandleInputEvents(EntityQuery.Parse("A"), idle, frameId: 2));
        Assert.True(controller.HandleInputEvents(EntityQuery.Parse("A"), confirm, frameId: 3));
    }

    [Fact]
    public void AQuotedMarkupAttributeMayContainSpaces()
    {
        Dialogue dialogue = Dialogue.Parse("<RUBY text=\"Escape Zone\">避难区</RUBY>。", new FontSettings());
        var runs = dialogue.Segments.OfType<TextSegment>().SelectMany(x => x.TextRuns).ToArray();
        Assert.Equal("Escape Zone", runs[0].RubyText.ToString());
        Assert.Equal("避难区", runs[0].Text.ToString());
    }

    [Fact]
    public void ScrollbarFollowsDragAndScrollRequests()
    {
        // Bottom to top, like the backlog: 0 is the newest line.
        var bar = new Scrollbar(EntityName.Parse("bar"), null, 0,
            new Vector2(860, 461), new Vector2(860, 50), 0, "knob",
            SpriteTexture.SolidColor(RgbaFloat.White, new SizeU<DesignPixel>(20, 20)));
        var knob = new Vector2(20, 20);

        bar.Drag(pressed: true, down: true, new Vector2(100, 100), knob);
        Assert.False(bar.Held);
        bar.Drag(pressed: true, down: true, new Vector2(870, 265.5f), knob);
        Assert.True(bar.Held);
        Assert.Equal(0.5f, bar.Value, 3);
        // Dragging keeps hold outside the track and clamps.
        bar.Drag(pressed: false, down: true, new Vector2(400, -100), knob);
        Assert.Equal(1.0f, bar.Value);
        Assert.Equal(50, bar.Transform.Position.Y);
        bar.Drag(pressed: false, down: false, new Vector2(870, 60), knob);
        Assert.False(bar.Held);

        bar.Value = 0;
        bar.LineStep = 0.2f;
        bar.PageStep = 0.5f;
        Assert.True(bar.Request(NsEntityAction.ScrollDecrement)); // up on screen: older
        Assert.Equal(0.2f, bar.Value, 3);
        Assert.True(bar.Request(NsEntityAction.ScrollNext));
        Assert.Equal(0.0f, bar.Value, 3);
    }

    [Fact]
    public void BacklogWrapsRecordsAndScrolls()
    {
        var backlog = new Backlog();
        backlog.Add("一二三四五");
        backlog.Add("ab\ncd");
        Assert.Equal(["一二", "三四", "五", "ab", "cd"], backlog.Lines(2));
        Assert.Equal(3, Backlog.FirstLine(5, rows: 2, scroll: 0));
        Assert.Equal(0, Backlog.FirstLine(5, rows: 2, scroll: 1));
        Assert.Equal(0, Backlog.FirstLine(1, rows: 2, scroll: 0));
        int version = backlog.Version;
        backlog.Clear();
        Assert.Empty(backlog.Lines(2));
        Assert.NotEqual(version, backlog.Version);
    }

    [Fact]
    public void TransitionRunsFromSourceToDestinationAmount()
    {
        var transition = new TransitionEffect(0, 1, 0.1f, TimeSpan.FromMilliseconds(100), NsEaseFunction.Linear, null);
        Assert.Equal(0, transition.Amount);
        transition.Advance(50);
        Assert.Equal(0.5f, transition.Amount, 3);
        Assert.False(transition.Completed);
        transition.Advance(500);
        Assert.Equal(1, transition.Amount);
        Assert.True(transition.Completed);

        var instant = new TransitionEffect(1, 0, 0, TimeSpan.Zero, NsEaseFunction.Linear, null);
        Assert.True(instant.Completed);
        Assert.Equal(0, instant.Amount);
    }

    [Fact]
    public void DialoguePagesWaitAtBlankLinesAndHalts()
    {
        var steps = new List<DialogueStep>();
        bool hasText = false;
        DialogueScript.AddMarkup(steps, "one<k>two", new FontSettings(), ref hasText);
        steps.Add(new DialogueStep(DialogueStepKind.PageBreak));
        steps.Add(new DialogueStep(DialogueStepKind.Code));
        hasText = false;
        DialogueScript.AddMarkup(steps, "<voice name=\"a\" class=\"a\" src=\"voice/x\">\n三<UNKNOWN>四", new FontSettings(), ref hasText);
        steps.Add(new DialogueStep(DialogueStepKind.PageBreak));

        var pager = new DialoguePager(steps);
        var events = new List<PagerEventKind>();
        PagerEvent next;
        do
        {
            next = pager.Next();
            events.Add(next.Kind);
        } while (next.Kind != PagerEventKind.End && events.Count < 20);

        Assert.Equal(
            [
                PagerEventKind.Text, PagerEventKind.Wait,   // <k>: same page
                PagerEventKind.Text, PagerEventKind.Wait,   // blank line
                PagerEventKind.Code, PagerEventKind.Voice, PagerEventKind.Clear, PagerEventKind.Text,
                PagerEventKind.Wait, PagerEventKind.End
            ],
            events);
    }

    [Fact]
    public void WaitIconPatternsExpandToFramePaths()
    {
        Assert.Equal(["a/01.png", "a/02.png"], DialogueText.IconFrames("a/%02d.png#2"));
        Assert.Empty(DialogueText.IconFrames("a/plain.png"));
        Assert.Empty(DialogueText.IconFrames("a/%99d.png#2"));
    }

    [Fact]
    public void VerticalFontsKeepBracketsTurnedAndGlyphsUpright()
    {
        Assert.True(VerticalText.IsUpright(new Rune('字')));
        Assert.True(VerticalText.IsUpright(new Rune('。')));
        Assert.False(VerticalText.IsUpright(new Rune('「')));
        Assert.False(VerticalText.IsUpright(new Rune('ー')));
        Assert.False(VerticalText.IsUpright(new Rune('A')));
    }

    private SystemVariableLookup LoadVariables()
    {
        File.WriteAllText(Path.Combine(_root, "script.nss"), "chapter main { $SYSTEM_skip = false; }", Encoding.UTF8);
        string outDir = Path.Combine(_root, "out");
        Directory.CreateDirectory(outDir);
        var compilation = new Compilation(_root, Encoding.UTF8);
        compilation.Emit([compilation.GetSourceModule("script.nss")], outDir, "_globals");
        using var globals = File.OpenRead(Path.Combine(outDir, "_globals"));
        return new NsScriptVM(new FileSystemNsxModuleLocator(outDir, _root, Encoding.UTF8), globals).SystemVariables;
    }

    private sealed class FakeWindow : InputSnapshot, GameWindow
    {
        private MouseButtonEvent[] _buttons = [];

        public SizeU<ScreenPixel> Size => new(1024, 576);
        public SwapchainSource SwapchainSource => throw new NotSupportedException();
        public bool Exists => true;
        public event Action? CloseRequested { add { } remove { } }
        public event Action Resized { add { } remove { } }
        public void SetCursor(SystemCursor cursor) { }
        public void SetMousePosition(Vector2 pos) => MousePosition = pos;
        public void Dispose() { }

        public override ReadOnlySpan<KeyEvent> KeyEvents => [];
        public override ReadOnlySpan<MouseButtonEvent> MouseEvents => _buttons;
        public override ReadOnlySpan<GamepadEvent> GamepadEvents => [];
        public override ReadOnlySpan<TouchEvent> TouchEvents => [];

        public void Tap(Vector2 position)
        {
            MousePosition = position;
            _buttons = [new(0, 0, MouseButton.Left, true, 1), new(0, 0, MouseButton.Left, false, 1)];
        }

        public InputSnapshot PumpEvents()
        {
            Refresh();
            _buttons = [];
            return this;
        }
    }
}
