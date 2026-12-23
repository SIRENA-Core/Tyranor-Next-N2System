using System;
using System.Collections.Generic;

namespace NitroSharp.NsScript.Compiler;

internal static class WellKnownSymbols
{
    private static readonly Dictionary<string, BuiltInFunction> s_builtInFunctions;
    private static readonly Dictionary<string, BuiltInConstant> s_builtInConstants;

    static WellKnownSymbols()
    {
        s_builtInFunctions = new Dictionary<string, BuiltInFunction>();
        foreach (BuiltInFunction function in Enum.GetValues<BuiltInFunction>())
        {
            s_builtInFunctions[function.ToString()] = function;
        }

        // Script aliases that map to existing implementations.
        s_builtInFunctions["LockVideo"] = BuiltInFunction.XBOX360_LockVideo;
        s_builtInFunctions["RANDOM"] = BuiltInFunction.Random;

        s_builtInConstants = new Dictionary<string, BuiltInConstant>(StringComparer.OrdinalIgnoreCase);
        foreach (BuiltInConstant enumValue in Enum.GetValues<BuiltInConstant>())
        {
            s_builtInConstants[enumValue.ToString()] = enumValue;
        }
    }

    public static BuiltInFunction? LookupBuiltInFunction(string name)
    {
        name = FixKnownTypos(name);
        return s_builtInFunctions.TryGetValue(name, out BuiltInFunction function)
            ? function : null;
    }

    public static BuiltInConstant? LookupBuiltInConstant(string name)
    {
        name = FixKnownTypos(name);
        return s_builtInConstants.TryGetValue(name, out BuiltInConstant value)
            ? value : null;
    }

    public static bool IsMuramasaActionExtension(BuiltInConstant value)
    {
        return value is BuiltInConstant.OverlayRender
            or BuiltInConstant.NormalRender
            or BuiltInConstant.ScreenRender
            or BuiltInConstant.Clickable
            or BuiltInConstant.UnClickable
            or BuiltInConstant.Passive
            or BuiltInConstant.Decrement
            or BuiltInConstant.Prev
            or BuiltInConstant.Increment
            or BuiltInConstant.Next
            or BuiltInConstant.Enable
            or BuiltInConstant.Disable;
    }

    private static string FixKnownTypos(string s)
    {
        if (s.Equals("Smooting", StringComparison.OrdinalIgnoreCase))
        {
            return nameof(BuiltInConstant.Smoothing);
        }
        return s;
    }
}
