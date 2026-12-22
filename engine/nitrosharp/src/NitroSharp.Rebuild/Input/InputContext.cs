using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.NsScript;
using NitroSharp.NsScript.VM;

namespace NitroSharp.Input;

internal enum InputAction
{
    Enter = 0,
    Advance,
    Back,
    Left,
    Up,
    Right,
    Down,
    Skip,
    TriggerLeft,
    TriggerRight
}

internal sealed partial class InputContext(GameWindow window) : IDisposable
{
    private static readonly InputAction[] s_allActions = Enum.GetValues<InputAction>();

    private readonly InputMap _inputMap = CreateDefaultMap();
    private readonly float[] _actionValues = new float[s_allActions.Length];
    private readonly bool[] _actionDown = new bool[s_allActions.Length];
    private readonly bool[] _actionTriggered = new bool[s_allActions.Length];
    private readonly Dictionary<Key, string> _shortcuts = new();
    private string? _pendingShortcut;
    private bool _wasTouchDown;
    private bool _hasPointer;
    private bool _usedTouch;
    private bool _confirmTriggered;

    // select loops poll once per iteration, which may be later than the frame of the press,
    // so clicks and navigation keys stay pending for a short while.
    private const int PendingFrames = 20;
    private int _clickFrames;
    private Vector2 _clickPosition;
    private int _keyFrames;
    private bool _pendingConfirm, _pendingLeft, _pendingRight, _pendingUp, _pendingDown;

    private InputSnapshot Snapshot { get; set; } = null!;

    public Vector2 PointerPosition { get; private set; }
    public bool HasPointer => _hasPointer;
    public bool PointerDown { get; private set; }
    public bool PointerPressed { get; private set; }
    public bool PointerMoved { get; private set; }

    public Vector2? PendingClick => _clickFrames > 0 ? _clickPosition : null;

    /// <summary>Marks the pending click and keys as handled, by a button or by the story text.</summary>
    public void DiscardPending()
    {
        _clickFrames = 0;
        _keyFrames = 0;
        _pendingConfirm = _pendingLeft = _pendingRight = _pendingUp = _pendingDown = false;
    }

    public (bool Confirm, bool Left, bool Right, bool Up, bool Down) TakeSelectKeys()
    {
        var keys = (_pendingConfirm, _pendingLeft, _pendingRight, _pendingUp, _pendingDown);
        _pendingConfirm = _pendingLeft = _pendingRight = _pendingUp = _pendingDown = false;
        return keys;
    }

    private void LatchSelectInput()
    {
        if (_clickFrames > 0) { _clickFrames--; }
        if (PointerPressed)
        {
            _clickFrames = PendingFrames;
            _clickPosition = PointerPosition;
        }
        if (_keyFrames > 0 && --_keyFrames == 0)
        {
            _pendingConfirm = _pendingLeft = _pendingRight = _pendingUp = _pendingDown = false;
        }
        bool left = IsActionTriggered(InputAction.Left), right = IsActionTriggered(InputAction.Right);
        bool up = IsActionTriggered(InputAction.Up), down = IsActionTriggered(InputAction.Down);
        if (_confirmTriggered || left || right || up || down)
        {
            _keyFrames = PendingFrames;
            _pendingConfirm |= _confirmTriggered;
            _pendingLeft |= left;
            _pendingRight |= right;
            _pendingUp |= up;
            _pendingDown |= down;
        }
    }

    public bool SkipHeld => IsActionDown(InputAction.Skip);

    public bool ConsumeConfirm()
    {
        bool result = _confirmTriggered;
        _confirmTriggered = false;
        return result;
    }

    /// <summary>
    /// True when the player asked to skip a movie this frame. The press is then
    /// used up for every reader (dialogue waits, choice confirm and pointer
    /// click), because menu threads keep running while a movie plays.
    /// </summary>
    public bool ConsumeMovieSkip()
    {
        if (!IsActionTriggered(InputAction.Advance) && !IsActionTriggered(InputAction.Back))
        {
            return false;
        }

        Array.Clear(_actionTriggered);
        _confirmTriggered = false;
        PointerPressed = false;
        return true;
    }

    private Gamepad Gamepad { get; set; } = Gamepad.Default(window is Sdl3Window);

    private float GetActionValue(InputAction action) => _actionValues[(int)action];
    private bool IsActionDown(InputAction action) => _actionDown[(int)action];
    private bool IsActionTriggered(InputAction action) => _actionTriggered[(int)action];

    public bool Consume(InputAction action)
    {
        int index = (int)action;
        bool result = _actionTriggered[index];
        _actionTriggered[index] = false;
        return result;
    }

    public void RegisterShortcut(string key, string scriptPath)
    {
        key = key.Trim();
        if (!Enum.TryParse(key, ignoreCase: true, out Key parsed) || parsed == Key.Unknown)
        {
            if (key.Length == 1 && char.IsDigit(key[0]) && key[0] != '0')
            {
                _ = Enum.TryParse("Num" + key, ignoreCase: true, out parsed);
            }
        }
        if (parsed != Key.Unknown)
        {
            _shortcuts[parsed] = scriptPath;
        }
    }

    /// <summary>The key and script of a registered shortcut.</summary>
    public (Key Key, string Script)? FindShortcut(Func<string, bool> scriptMatches)
    {
        foreach ((Key key, string script) in _shortcuts)
        {
            if (scriptMatches(script)) { return (key, script); }
        }
        return null;
    }

    public bool TryConsumeShortcut(out string scriptPath)
    {
        if (_pendingShortcut is { } pending)
        {
            _pendingShortcut = null;
            scriptPath = pending;
            return true;
        }
        scriptPath = string.Empty;
        return false;
    }

    public void Update(GameWindow window, SystemVariableLookup? systemVariables, BackRoute back = default)
    {
        Snapshot = window.PumpEvents();
        UpdatePointerState();
        foreach ((Key key, string scriptPath) in _shortcuts)
        {
            if (Snapshot.IsKeyDown(key))
            {
                _pendingShortcut = scriptPath;
            }
        }
        ProcessGamepadEvents();

        foreach (InputAction action in s_allActions)
        {
            PollAction(action);
        }

        if (back.Kind == BackKind.OpenMenu && BackPressed) { _pendingShortcut = back.MenuScript; }

        _confirmTriggered =
            Snapshot.IsKeyDown(Key.Return) ||
            Snapshot.IsKeyDown(Key.KeypadEnter) ||
            Snapshot.IsKeyDown(Key.Space) ||
            Gamepad.IsButtonDown(GamepadButton.SouthA);
        LatchSelectInput();

        if (systemVariables is null) { return; }
        SystemVariableLookup sys = systemVariables;
        UpdateScriptVariables(sys, back);
        set(out sys.X360StartButtonDown, IsActionDown(InputAction.Advance));
        set(out sys.X360AButtonDown, IsActionDown(InputAction.Advance));
        set(out sys.X360BButtonDown, IsActionDown(InputAction.Back));
        set(out sys.X360YButtonDown, Gamepad.ButtonState(GamepadButton.NorthY));
        set(out sys.X360LeftButtonDown, IsActionDown(InputAction.Left));
        set(out sys.X360UpButtonDown, IsActionDown(InputAction.Up));
        set(out sys.X360RightButtonDown, IsActionDown(InputAction.Right));
        set(out sys.X360DownButtonDown, IsActionDown(InputAction.Down));
        set(out sys.X360LbButtonDown, Gamepad.ButtonState(GamepadButton.LeftShoulder));
        set(out sys.X360RbButtonDown, Gamepad.ButtonState(GamepadButton.RightShoulder));
        return;

        static void set(out ConstantValue target, bool value)
        {
            target = ConstantValue.Boolean(value);
        }
    }

    private bool BackPressed => Snapshot.IsKeyDown(Key.Escape) || Gamepad.IsButtonDown(GamepadButton.EastB);

    private void UpdatePointerState()
    {
        bool touchDown = Snapshot.ActiveTouches.Count > 0;
        bool mouseDown = Snapshot.MouseState(MouseButton.Left);
        bool mousePressed = Snapshot.IsMouseDown(MouseButton.Left);
        bool touchPressed = touchDown && !_wasTouchDown;

        bool moved = Snapshot.MouseMoved || Snapshot.IsMouseDown(MouseButton.Left)
            || Snapshot.IsMouseDown(MouseButton.Right) || Snapshot.IsMouseDown(MouseButton.Middle);
        if (touchDown || touchPressed)
        {
            _hasPointer = true;
            _usedTouch = true;
        }
        else if (Snapshot.MouseMoved || mouseDown || mousePressed)
        {
            _hasPointer = true;
            _usedTouch = false;
        }
        else if (_usedTouch)
        {
            _hasPointer = false;
            _usedTouch = false;
        }

        PointerPosition = Snapshot.MousePosition;
        PointerDown = mouseDown || touchDown;
        PointerPressed = mousePressed || touchPressed;
        PointerMoved = Snapshot.MouseMoved || touchDown && !_wasTouchDown;
        _wasTouchDown = touchDown;
    }

    private void PollAction(InputAction action)
    {
        int index = (int)action;
        float value = _inputMap.GetValue(action, Snapshot, Gamepad);
        bool isDown = value > 0.5f;
        _actionTriggered[index] = !_actionDown[index] && isDown;
        _actionDown[index] = isDown;
        _actionValues[index] = value;
    }

    private void ProcessGamepadEvents()
    {
        Gamepad.Refresh();
        foreach (GamepadEvent ev in Snapshot.GamepadEvents)
        {
            switch (ev.Kind)
            {
                case GamepadEventKind.Added:
                {
                    if (Gamepad is NullGamepad)
                    {
                        Gamepad = new Sdl3Gamepad(ev.GamepadId);
                    }
                    break;
                }
                case GamepadEventKind.Removed:
                {
                    if (Gamepad is Sdl3Gamepad gamepad && gamepad.InstanceId == ev.GamepadId)
                    {
                        Gamepad.Dispose();
                        Gamepad = new NullGamepad();
                    }
                    break;
                }
                case GamepadEventKind.ButtonDown:
                case GamepadEventKind.ButtonUp:
                case GamepadEventKind.AxisMotion:
                {
                    Gamepad.HandleEvent(ev);
                    break;
                }
            }
        }
    }

    private static InputMap CreateDefaultMap()
    {
        var map = new InputMapBuilder();
        map.Bind(InputAction.Advance, new Binding { MouseButton = MouseButton.Left });
        map.Bind(InputAction.Advance, new Binding { Key = Key.Return });
        map.Bind(InputAction.Advance, new Binding { Key = Key.KeypadEnter });
        map.Bind(InputAction.Advance, new Binding { Key = Key.Space });
        map.Bind(InputAction.Advance, new Binding { GamepadButton = GamepadButton.SouthA });
        map.Bind(InputAction.Advance, new Binding { Touch = true });

        map.Bind(InputAction.Back, new Binding { MouseButton = MouseButton.Right });
        map.Bind(InputAction.Back, new Binding { Key = Key.Backspace });
        map.Bind(InputAction.Back, new Binding { Key = Key.Escape });
        map.Bind(InputAction.Back, new Binding { GamepadButton = GamepadButton.EastB });

        map.Bind(InputAction.Enter, new Binding { MouseButton = MouseButton.Left });
        map.Bind(InputAction.Enter, new Binding { Key = Key.Return });
        map.Bind(InputAction.Enter, new Binding { Key = Key.KeypadEnter });
        map.Bind(InputAction.Enter, new Binding { GamepadButton = GamepadButton.SouthA });

        map.Bind(InputAction.Left, new Binding { Key = Key.Left });
        map.Bind(InputAction.Left, new Binding { GamepadButton = GamepadButton.DPadLeft });

        map.Bind(InputAction.Up, new Binding { Key = Key.Up });
        map.Bind(InputAction.Up, new Binding { WheelUp = true });
        map.Bind(InputAction.Up, new Binding { GamepadButton = GamepadButton.DPadUp });

        map.Bind(InputAction.Right, new Binding { Key = Key.Right });
        map.Bind(InputAction.Right, new Binding { GamepadButton = GamepadButton.DPadRight });

        map.Bind(InputAction.Down, new Binding { Key = Key.Down });
        map.Bind(InputAction.Down, new Binding { WheelDown = true });
        map.Bind(InputAction.Down, new Binding { GamepadButton = GamepadButton.DPadDown });

        map.Bind(InputAction.Skip, new Binding { Key = Key.LeftControl });
        map.Bind(InputAction.Skip, new Binding { Key = Key.RightControl });

        map.Bind(InputAction.TriggerLeft, new Binding { Key = Key.Left });
        map.Bind(InputAction.TriggerLeft, new Binding { GamepadAxis = GamepadAxis.LeftTrigger });

        map.Bind(InputAction.TriggerRight, new Binding { Key = Key.Right });
        map.Bind(InputAction.TriggerRight, new Binding { GamepadAxis = GamepadAxis.RightTrigger });

        return map.Build();
    }

    public void Dispose()
    {
        Gamepad.Dispose();
    }
}
