using System;
using System.Collections.Generic;
using NitroSharp.NsScript.VM;

namespace NitroSharp.Input;

/// <summary>
/// The $SYSTEM_* variables scripts poll for keys, mouse buttons and the wheel.
/// A press sets the variable once; the script that handles it writes false. A script loop runs one
/// built-in per frame and so reads late, therefore an unread press stays for a while after release
/// and is then dropped, or it would fire on some later screen.
/// </summary>
internal sealed partial class InputContext
{
    internal const int UnreadPressFrames = 30;

    private readonly record struct ScriptKey(
        string Variable, Key[] Keys, GamepadButton? Button = null, MouseButton? Mouse = null);

    private static readonly ScriptKey[] s_scriptKeys = CreateScriptKeys();
    private const string LeftButton = "SYSTEM_l_button_down";
    private const string WheelUp = "SYSTEM_mousewheel_up";
    private const string WheelDown = "SYSTEM_mousewheel_down";

    // Variables this class set, with the frames left after the source was let go.
    private readonly Dictionary<string, int> _unread = new(StringComparer.Ordinal);
    private SystemVariableLookup? _scriptVariables;

    private static ScriptKey[] CreateScriptKeys()
    {
        var keys = new List<ScriptKey>
        {
            new("SYSTEM_keydown_up", [Key.Up], GamepadButton.DPadUp),
            new("SYSTEM_keydown_down", [Key.Down], GamepadButton.DPadDown),
            new("SYSTEM_keydown_left", [Key.Left], GamepadButton.DPadLeft),
            new("SYSTEM_keydown_right", [Key.Right], GamepadButton.DPadRight),
            new("SYSTEM_keydown_enter", [Key.Return, Key.KeypadEnter], GamepadButton.SouthA),
            new("SYSTEM_keydown_space", [Key.Space]),
            new("SYSTEM_keydown_ctrl", [Key.LeftControl, Key.RightControl]),
            // The Android back key and a gamepad's cancel button arrive as Escape. Scripts go one
            // level up on the right button and test it before Escape, which asks to quit.
            new("SYSTEM_keydown_esc", [Key.Escape], GamepadButton.EastB),
            new("SYSTEM_r_button_down", [Key.Escape, Key.Backspace], GamepadButton.EastB, MouseButton.Right)
        };
        for (char letter = 'a'; letter <= 'z'; letter++)
        {
            keys.Add(new("SYSTEM_keydown_" + letter, [(Key)((int)Key.A + (letter - 'a'))]));
        }
        return keys.ToArray();
    }

    private void UpdateScriptVariables(SystemVariableLookup variables, BackRoute back)
    {
        _scriptVariables = variables;
        foreach (ScriptKey key in s_scriptKeys)
        {
            bool pressed = false, held = false;
            foreach (Key code in key.Keys)
            {
                if (code == Key.Escape && !TakesBack(key, back)) { continue; }
                pressed |= Snapshot.IsKeyDown(code);
                held |= Snapshot.KeyState(code);
            }
            if (key.Button is { } button && (button != GamepadButton.EastB || TakesBack(key, back)))
            {
                pressed |= Gamepad.IsButtonDown(button);
                held |= Gamepad.ButtonState(button);
            }
            if (back.Kind == BackKind.PressKey && key.Keys is [var opener] && opener == back.Key)
            {
                pressed |= BackPressed;
            }
            if (key.Mouse is { } mouse)
            {
                pressed |= Snapshot.IsMouseDown(mouse);
                held |= Snapshot.MouseState(mouse);
            }
            UpdateScriptVariable(key.Variable, pressed, held);
        }

        UpdateScriptVariable(LeftButton, PointerPressed, PointerDown);
        UpdateScriptVariable(WheelUp, Snapshot.WheelDelta.Y > 0, held: false);
        UpdateScriptVariable(WheelDown, Snapshot.WheelDelta.Y < 0, held: false);
    }

    // Whether the back key writes this one of "keydown_esc" and "r_button_down".
    private static bool TakesBack(in ScriptKey key, BackRoute back) => back.Kind switch
    {
        BackKind.Game => true,
        BackKind.Cancel => key.Mouse == MouseButton.Right,
        _ => false
    };

    private void UpdateScriptVariable(string name, bool pressed, bool held)
    {
        SystemVariableLookup variables = _scriptVariables!;
        if (pressed)
        {
            if (variables.TrySet(name, true)) { _unread[name] = UnreadPressFrames; }
            return;
        }
        if (!_unread.TryGetValue(name, out int frames)) { return; }

        if (!variables.IsSet(name))
        {
            // The script has taken it. Holding the key does not set it again.
            _unread.Remove(name);
        }
        else if (!held)
        {
            if (frames > 0) { _unread[name] = frames - 1; }
            else
            {
                variables.TrySet(name, false);
                _unread.Remove(name);
            }
        }
    }

    /// <summary>
    /// Forgets all presses, for a screen that must not see the ones that led to it: a system
    /// menu opening (the shortcut letter is also the key that closes it) or closing, or a load.
    /// </summary>
    internal void ClearScriptVariables()
    {
        _unread.Clear();
        if (_scriptVariables is not { } variables) { return; }
        foreach (ScriptKey key in s_scriptKeys) { Clear(key.Variable); }
        Clear(LeftButton);
        Clear(WheelUp);
        Clear(WheelDown);

        void Clear(string name)
        {
            if (variables.IsSet(name)) { variables.TrySet(name, false); }
        }
    }
}
