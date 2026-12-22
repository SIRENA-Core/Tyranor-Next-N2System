using System.Numerics;
using NitroSharp;
using NitroSharp.Input;
using Veldrid;

internal sealed class Window(GameProfile profile) : InputSnapshot, GameWindow
{
    public SizeU<ScreenPixel> Size { get; } = new(profile.DesignResolution.Width, profile.DesignResolution.Height);
    public SwapchainSource SwapchainSource => throw new NotSupportedException("Offscreen window");
    public bool Exists => true;
    public event Action? CloseRequested { add { } remove { } }
    public event Action Resized { add { } remove { } }
    public void SetCursor(SystemCursor cursor) { }
    public void SetMousePosition(Vector2 pos) => MousePosition = pos;
    public void Dispose() { }

    private KeyEvent[] keys = [];
    private MouseButtonEvent[] buttons = [];
    public override ReadOnlySpan<KeyEvent> KeyEvents => keys;
    public override ReadOnlySpan<MouseButtonEvent> MouseEvents => buttons;
    public override ReadOnlySpan<GamepadEvent> GamepadEvents => [];
    public override ReadOnlySpan<TouchEvent> TouchEvents => [];

    public void Send(int kind, int code, float x, float y)
    {
        if (kind is 1 or 2) keys = [..keys, new(0, 0, kind == 1, false, (Key)code, default, default)];
        else
        {
            MousePosition = new(x, y);
            // A tap can deliver down and up before the next frame; keep both.
            if (kind is 4 or 5) buttons = [..buttons, new(0, 0, MouseButton.Left, kind == 4, 1)];
        }
    }

    public InputSnapshot PumpEvents()
    {
        Refresh();
        keys = [];
        buttons = [];
        return this;
    }
}
