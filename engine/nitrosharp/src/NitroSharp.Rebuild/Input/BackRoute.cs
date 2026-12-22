namespace NitroSharp.Input;

internal enum BackKind
{
    /// <summary>Title screen, choices and the like: Escape and the right button, as the scripts expect.</summary>
    Game,
    /// <summary>Reading the story: open the game's menu.</summary>
    OpenMenu,
    /// <summary>A system screen: the right button only, Escape would ask to quit.</summary>
    Cancel,
    /// <summary>The menu ignores the right button and closes on the key that opens it.</summary>
    PressKey,
    /// <summary>Only the engine reacts (a movie is skipped).</summary>
    Swallow
}

/// <summary>What the Android back key (Escape, or a gamepad's cancel button) means on this screen.</summary>
internal readonly record struct BackRoute(BackKind Kind, string? MenuScript = null, Key Key = Key.Unknown)
{
    /// <param name="screen">The system script on screen, null outside of system screens.</param>
    /// <param name="menu">The shortcut the game registered for its menu, if it did.</param>
    /// <param name="menuModule">Module name of that menu.</param>
    public static BackRoute Decide(
        bool moviePlaying,
        string? screen,
        string menuModule,
        (Key Key, string Script)? menu,
        bool menuLocked,
        bool readingStory)
    {
        if (moviePlaying) { return new(BackKind.Swallow); }
        if (screen is not null)
        {
            return string.Equals(screen, menuModule, System.StringComparison.OrdinalIgnoreCase)
                && menu is { Key: >= Key.A and <= Key.Z } opener
                    ? new(BackKind.PressKey, Key: opener.Key)
                    : new(BackKind.Cancel);
        }
        return !menuLocked && readingStory && menu is { } shortcut
            ? new(BackKind.OpenMenu, shortcut.Script)
            : new(BackKind.Game);
    }
}
