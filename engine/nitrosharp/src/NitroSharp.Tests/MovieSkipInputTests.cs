using System;
using System.Collections.Generic;
using System.Numerics;
using NitroSharp.Input;
using Veldrid;
using Xunit;

namespace NitroSharp.Tests;

/// <summary>
/// The press that skips a movie must be used up: dialogue waits read Advance,
/// the choice controller reads confirm and the pointer click.
/// </summary>
public sealed class MovieSkipInputTests
{
    [Fact]
    public void SkippingClickReachesNobodyElse()
    {
        var window = new FakeWindow();
        var input = new InputContext(window);
        window.Snapshot.Mouse.Add(new MouseButtonEvent(0, 0, MouseButton.Left, Down: true, Clicks: 1));
        input.Update(window, systemVariables: null);
        Assert.True(input.PointerPressed);

        Assert.True(input.ConsumeMovieSkip());

        Assert.False(input.Consume(InputAction.Advance));
        Assert.False(input.Consume(InputAction.Enter));
        Assert.False(input.ConsumeConfirm());
        Assert.False(input.PointerPressed);
        Assert.False(input.ConsumeMovieSkip());

        // Holding the button must not turn into a new press on the next frame.
        window.Snapshot.Mouse.Clear();
        input.Update(window, systemVariables: null);
        Assert.False(input.Consume(InputAction.Advance));
        Assert.False(input.PointerPressed);
    }

    [Theory]
    [InlineData(Key.Return)]
    [InlineData(Key.Space)]
    public void SkippingKeyDoesNotConfirmAChoice(Key key)
    {
        var window = new FakeWindow();
        var input = new InputContext(window);
        window.Snapshot.Keys.Add(new KeyEvent(0, 0, Down: true, Repeat: false, key, default, default));
        input.Update(window, systemVariables: null);

        Assert.True(input.ConsumeMovieSkip());
        Assert.False(input.ConsumeConfirm());
        Assert.False(input.Consume(InputAction.Advance));
    }

    [Fact]
    public void NothingPressedDoesNotSkip()
    {
        var window = new FakeWindow();
        var input = new InputContext(window);
        input.Update(window, systemVariables: null);
        Assert.False(input.ConsumeMovieSkip());
    }

    private sealed class FakeSnapshot : InputSnapshot
    {
        public List<KeyEvent> Keys { get; } = [];
        public List<MouseButtonEvent> Mouse { get; } = [];
        public override ReadOnlySpan<KeyEvent> KeyEvents => Keys.ToArray();
        public override ReadOnlySpan<MouseButtonEvent> MouseEvents => Mouse.ToArray();
        public override ReadOnlySpan<GamepadEvent> GamepadEvents => [];
        public override ReadOnlySpan<TouchEvent> TouchEvents => [];
    }

    private sealed class FakeWindow : GameWindow
    {
        public FakeSnapshot Snapshot { get; } = new();
        public SwapchainSource SwapchainSource => null!;
        public SizeU<ScreenPixel> Size => default;
        public bool Exists => true;
        public event Action? CloseRequested { add { } remove { } }
        public event Action Resized { add { } remove { } }

        public InputSnapshot PumpEvents()
        {
            Snapshot.Refresh();
            return Snapshot;
        }

        public void SetMousePosition(Vector2 pos) { }
        public void SetCursor(SystemCursor cursor) { }
        public void Dispose() { }
    }
}
