using System;
using NitroSharp.Input;
using Xunit;

namespace NitroSharp.Tests;

public sealed partial class SaveTests
{
    private sealed class Keyboard : IDisposable
    {
        private readonly Harness _game;

        public Keyboard(string root)
        {
            // Only names a compiled script mentions exist.
            _game = new Harness(root, """
                chapter main
                {
                    $SYSTEM_keydown_up = false;
                    $SYSTEM_keydown_enter = false;
                    $SYSTEM_keydown_esc = false;
                    $SYSTEM_keydown_l = false;
                    $SYSTEM_l_button_down = false;
                    $SYSTEM_r_button_down = false;
                    $SYSTEM_mousewheel_up = false;
                    $SYSTEM_mousewheel_down = false;
                }
                """);
            Input = new InputContext(Window);
        }

        public KeyWindow Window { get; } = new();
        public InputContext Input { get; }
        public World World => _game.Host.World;

        public void Frame(int count = 1)
        {
            for (int i = 0; i < count; i++) { Input.Update(Window, _game.Vm.SystemVariables); }
        }

        public void Frame(BackRoute back) => Input.Update(Window, _game.Vm.SystemVariables, back);

        public bool IsSet(string name) => _game.Vm.SystemVariables.IsSet("SYSTEM_" + name);
        public void ScriptClears(string name) => _game.Vm.SystemVariables.TrySet("SYSTEM_" + name, false);

        public void Dispose()
        {
            Input.Dispose();
            _game.Dispose();
        }
    }

    [Fact]
    public void APressIsReportedOnceUntilTheScriptTakesIt()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Up, down: true);
        keyboard.Frame();
        Assert.True(keyboard.IsSet("keydown_up"));
        keyboard.Frame(100);
        Assert.True(keyboard.IsSet("keydown_up"));

        keyboard.ScriptClears("keydown_up");
        keyboard.Frame(2);
        // Still held, but it was one press.
        Assert.False(keyboard.IsSet("keydown_up"));
    }

    [Fact]
    public void AnUnreadPressLingersForSlowScriptLoopsAndIsThenDropped()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Return, down: true);
        keyboard.Frame();
        keyboard.Window.Press(Key.Return, down: false);
        keyboard.Frame(InputContext.UnreadPressFrames);
        Assert.True(keyboard.IsSet("keydown_enter"));
        keyboard.Frame(2);
        Assert.False(keyboard.IsSet("keydown_enter"));
    }

    [Fact]
    public void ButtonsAndWheelSetTheirVariables()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Window.Press(Key.Escape, down: true);
        keyboard.Frame();
        Assert.True(keyboard.IsSet("keydown_esc"));
        Assert.True(keyboard.IsSet("r_button_down"));

        keyboard.Input.ClearScriptVariables();
        keyboard.Window.Press(Key.Backspace, down: true);
        keyboard.Frame();
        Assert.True(keyboard.IsSet("r_button_down"));
        Assert.False(keyboard.IsSet("keydown_esc"));

        keyboard.Input.ClearScriptVariables();
        keyboard.Window.Click(MouseButton.Left, down: true);
        keyboard.Frame();
        Assert.True(keyboard.IsSet("l_button_down"));
        Assert.False(keyboard.IsSet("r_button_down"));

        keyboard.Window.Click(MouseButton.Right, down: true);
        keyboard.Window.Wheel(-1);
        keyboard.Frame();
        keyboard.Window.Wheel(0);
        Assert.True(keyboard.IsSet("r_button_down"));
        Assert.True(keyboard.IsSet("mousewheel_down"));
        Assert.False(keyboard.IsSet("mousewheel_up"));
    }

    [Fact]
    public void AShortcutLetterDoesNotAlsoReachTheMenuItOpens()
    {
        using var keyboard = new Keyboard(_root);
        keyboard.Input.RegisterShortcut("L", "nss/sys_load.nss");
        keyboard.Window.Press(Key.L, down: true);
        keyboard.Frame();
        Assert.True(keyboard.Input.TryConsumeShortcut(out _));
        // What launching the shortcut does; the menu would read "L" as "close me".
        keyboard.Input.ClearScriptVariables();
        keyboard.Frame(3);
        Assert.False(keyboard.IsSet("keydown_l"));

        // With the menu open the shortcut is refused, and the next press is for the menu.
        keyboard.Window.Press(Key.L, down: false);
        keyboard.Frame();
        keyboard.Window.Press(Key.L, down: true);
        keyboard.Frame();
        Assert.True(keyboard.IsSet("keydown_l"));
    }
}
