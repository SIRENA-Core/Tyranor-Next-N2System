using System;
using System.IO;
using NitroSharp.Graphics;
using NitroSharp.Input;

namespace NitroSharp;

internal sealed partial class Builtins
{
    /// <summary>Per frame, before input is read: what the back key would do now.</summary>
    internal BackRoute RouteBack()
    {
        string menuModule = ModuleOf(_ctx.Profile.SysScripts.Menu);
        return BackRoute.Decide(
            _movieSession is not null,
            SystemScreen(),
            menuModule,
            _ctx.InputContext.FindShortcut(script => ModuleOf(script).Equals(menuModule, StringComparison.OrdinalIgnoreCase)),
            menuLocked: _ctx.VM.GetGlobal("SYSTEM_menu_lock").AsBool() == true,
            readingStory: IsReadingStory());

        string ModuleOf(string script) => ShortcutModuleName(script, _ctx.Profile.ScriptRoot);
    }

    // System scripts are the "sys_*" ones: launched by a shortcut, or called by the title screen.
    private string? SystemScreen()
    {
        static bool isSystem(string module) => Path.GetFileName(module).StartsWith("sys_", StringComparison.OrdinalIgnoreCase);
        string? called = null;
        foreach (Entity entity in _world.CurrentProcess.GetDescendants())
        {
            if (entity is not Thread thread || thread.State.CallDepth == 0) { continue; }
            string? module = _ctx.VM.FindModuleOnStack(ref thread.State, isSystem);
            // A menu in front of the story wins over whatever the story has called.
            if (thread.IsActiveSystemThread) { return module ?? "sys_"; }
            if (thread.IsRunning) { called ??= module; }
        }
        return called;
    }

    private bool IsReadingStory()
    {
        foreach (Entity entity in _world.CurrentProcess.GetDescendants())
        {
            if (entity is DialogueText { IsEffectivelyEnabled: true }) { return true; }
            if (entity is Thread { IsSystem: false, PendingWait.Condition: Thread.WaitCondition.UserInput }) { return true; }
        }
        return false;
    }
}
