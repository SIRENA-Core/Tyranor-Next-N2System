namespace NitroSharp.NsScript;

internal static class EnumConversions
{
    public static NsEntityAction ToEntityAction(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.Lock => NsEntityAction.Lock,
            BuiltInConstant.Unlock => NsEntityAction.Unlock,
            BuiltInConstant.Disused => NsEntityAction.DestroyWhenIdle,
            BuiltInConstant.Erase or BuiltInConstant.Disable => NsEntityAction.Disable,
            BuiltInConstant.Enter or BuiltInConstant.Enable => NsEntityAction.Enable,
            BuiltInConstant.Start => NsEntityAction.Start,
            BuiltInConstant.Stop => NsEntityAction.Stop,
            BuiltInConstant.Smoothing => NsEntityAction.EnableFiltering,
            BuiltInConstant.NormalRender => NsEntityAction.SetNormalBlend,
            BuiltInConstant.AddRender => NsEntityAction.SetAdditiveBlend,
            BuiltInConstant.SubRender => NsEntityAction.SetReverseSubtractiveBlend,
            BuiltInConstant.MulRender => NsEntityAction.SetMultiplicativeBlend,
            BuiltInConstant.OverlayRender => NsEntityAction.SetOverlayBlend,
            BuiltInConstant.ScreenRender => NsEntityAction.SetScreenBlend,
            BuiltInConstant.Play => NsEntityAction.Play,
            BuiltInConstant.PushText => NsEntityAction.NoTextAnimation,
            BuiltInConstant.Pause => NsEntityAction.Pause,
            BuiltInConstant.Resume => NsEntityAction.Resume,
            BuiltInConstant.Hideable => NsEntityAction.Hideable,
            BuiltInConstant.Clickable => NsEntityAction.Clickable,
            BuiltInConstant.UnClickable => NsEntityAction.UnClickable,
            BuiltInConstant.Passive => NsEntityAction.Passive,
            BuiltInConstant.Decrement => NsEntityAction.ScrollDecrement,
            BuiltInConstant.Prev => NsEntityAction.ScrollPrev,
            BuiltInConstant.Increment => NsEntityAction.ScrollIncrement,
            BuiltInConstant.Next => NsEntityAction.ScrollNext,
            BuiltInConstant.CompulsorySuspend => NsEntityAction.Suspend,
            BuiltInConstant.EntrustSuspend => NsEntityAction.EntrustSuspend,
            BuiltInConstant.NoLog => NsEntityAction.NoLog,
            BuiltInConstant.NoIcon => NsEntityAction.NoIcon,
            _ => NsEntityAction.Other,
        };
    }

    public static NsEaseFunction ToEaseFunction(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant._None => NsEaseFunction.Linear,
            BuiltInConstant.Axl1 => NsEaseFunction.QuadraticEaseIn,
            BuiltInConstant.Axl2 => NsEaseFunction.CubicEaseIn,
            BuiltInConstant.Axl3 => NsEaseFunction.QuarticEaseIn,
            BuiltInConstant.Dxl1 => NsEaseFunction.QuadraticEaseOut,
            BuiltInConstant.Dxl2 => NsEaseFunction.CubicEaseOut,
            BuiltInConstant.Dxl3 => NsEaseFunction.QuarticEaseOut,
            BuiltInConstant.AxlAuto => NsEaseFunction.SineEaseIn,
            BuiltInConstant.DxlAuto => NsEaseFunction.SineEaseOut,
            BuiltInConstant.AxlDxl => NsEaseFunction.SineEaseInOut,
            BuiltInConstant.DxlAxl => NsEaseFunction.SineEaseOutIn,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }

    public static NsAudioKind ToAudioKind(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.BGM => NsAudioKind.BackgroundMusic,
            BuiltInConstant.SE => NsAudioKind.SoundEffect,
            BuiltInConstant.Voice => NsAudioKind.Voice,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }

    public static NsOutlineOffset ToOutlineOffset(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.LightDown or BuiltInConstant.None or BuiltInConstant._None => NsOutlineOffset.Unspecified,
            BuiltInConstant.Around => NsOutlineOffset.Center,
            BuiltInConstant.Left => NsOutlineOffset.Left,
            BuiltInConstant.Up => NsOutlineOffset.Top,
            BuiltInConstant.LeftUp => NsOutlineOffset.TopLeft,
            BuiltInConstant.RightUp => NsOutlineOffset.TopRight,
            BuiltInConstant.Right => NsOutlineOffset.Right,
            BuiltInConstant.LeftDown => NsOutlineOffset.BottomLeft,
            BuiltInConstant.RightDown => NsOutlineOffset.BottomRight,
            BuiltInConstant.Down => NsOutlineOffset.Bottom,
            _ => NsOutlineOffset.Unspecified
        };
    }

    public static NsScrollDirection ToScrollDirection(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.Vertical => NsScrollDirection.Vertical,
            BuiltInConstant.Horizon => NsScrollDirection.Horizontal,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }

    public static NsFocusDirection ToFocusDirection(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.Left => NsFocusDirection.Left,
            BuiltInConstant.Up => NsFocusDirection.Up,
            BuiltInConstant.Right => NsFocusDirection.Right,
            BuiltInConstant.Down => NsFocusDirection.Down,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }

    /// <summary>
    /// SetShade grade to box-blur pass count.
    /// Heavy (16) and Medium (8) are the two grades the original dispatcher knew.
    /// The remaining grades are named only by the scripts; their pass counts are
    /// an approximation that keeps the ordering extra-light &lt; light &lt; medium
    /// &lt; semi-heavy &lt; heavy &lt; extra-heavy. <c>Nomore</c> means "stop
    /// blurring" and maps to zero passes.
    /// </summary>
    public static uint ToBlurPasses(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.ExtraLight => 2u,
            BuiltInConstant.Light => 4u,
            BuiltInConstant.Medium => 8u,
            BuiltInConstant.SemiHeavy => 12u,
            BuiltInConstant.Heavy => 16u,
            BuiltInConstant.ExtraHeavy => 24u,
            BuiltInConstant.Nomore => 0u,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }

    public static NsTone ToTone(BuiltInConstant val)
    {
        return val switch
        {
            BuiltInConstant.Monochrome => NsTone.Monochrome,
            BuiltInConstant.Sepia => NsTone.Sepia,
            BuiltInConstant.NegaPosi => NsTone.NegaPositive,
            BuiltInConstant.KitanoBlue => NsTone.KitanoBlue,
            _ => throw new NsxArgumentException($"'{val}' does not fit this parameter.")
        };
    }
}
