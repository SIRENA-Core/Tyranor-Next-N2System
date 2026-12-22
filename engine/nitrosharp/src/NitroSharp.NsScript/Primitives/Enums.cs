namespace NitroSharp.NsScript;

public enum MouseState
{
    Invalid,
    Normal,
    Over,
    Down,
    Leave
}

public enum NsEntityAction
{
    Lock,
    Unlock,
    DestroyWhenIdle,
    Disable,
    Enable,
    Start,
    Stop,

    EnableFiltering,
    SetAdditiveBlend,
    SetReverseSubtractiveBlend,
    SetMultiplicativeBlend,

    Play,
    Pause,
    Resume,

    NoTextAnimation,

    Other,

    SetNormalBlend,
    SetOverlayBlend,
    SetScreenBlend,
    Hideable,
    Clickable,
    UnClickable,
    Passive,
    ScrollDecrement,
    ScrollPrev,
    ScrollIncrement,
    ScrollNext,
    Suspend,
    EntrustSuspend,
    NoLog,
    NoIcon,
}

public enum NsEaseFunction
{
    Linear = 0,
    QuadraticEaseIn,
    CubicEaseIn,
    QuarticEaseIn,
    QuadraticEaseOut,
    CubicEaseOut,
    QuarticEaseOut,
    SineEaseIn,
    SineEaseOut,
    SineEaseInOut,
    SineEaseOutIn
}

public enum NsAudioKind
{
    BackgroundMusic,
    SoundEffect,
    Voice
}

public enum NsVoiceAction
{
    Play,
    Stop
}

public enum NsScrollDirection
{
    Vertical,
    Horizontal
}

public enum NsOutlineOffset
{
    Unspecified,
    Center,
    Left,
    Top,
    TopLeft,
    TopRight,
    Right,
    BottomLeft,
    BottomRight,
    Bottom
}

public enum NsFocusDirection
{
    Left,
    Up,
    Right,
    Down
}

/// <summary>
/// Colour tone applied by SetTone. Monochrome was the only value the original
/// engine supported; the rest are named by the game scripts.
/// </summary>
public enum NsTone
{
    Monochrome,
    Sepia,
    NegaPositive,
    KitanoBlue
}

public enum XboxTrigger
{
    Unknown,
    Left,
    Right
}
