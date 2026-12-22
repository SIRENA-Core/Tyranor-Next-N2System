using System;

namespace NitroSharp.NsScript.VM;

/// <summary>
/// A dialogue block found on a thread's call stack.
/// </summary>
public readonly record struct DialogueBlockRef(
    NsxModule Module,
    ushort SubroutineIndex,
    int BlockIndex,
    CompiledDialogueBlock Block);

public sealed partial class NsScriptVM
{
    /// <summary>
    /// Text is loaded by a helper function, so the block belongs to one of its callers.
    /// </summary>
    public DialogueBlockRef? FindDialogueBlock(
        ref NsScriptThreadState thread,
        string subroutineName,
        string blockName)
    {
        for (int i = thread.CallFrameStack.Count - 1; i >= 0; i--)
        {
            CallFrame frame = thread.CallFrameStack.AsSpan(i, 1)[0];
            ref readonly SubroutineRuntimeInfo info = ref frame.RuntimeInfo;
            if (info.SubroutineName != subroutineName) { continue; }
            for (int block = 0; block < info.DialogueBlockInfos.Length; block++)
            {
                if (info.DialogueBlockInfos[block].name == blockName)
                {
                    Subroutine subroutine = frame.Module.GetSubroutine(frame.SubroutineIndex);
                    return new DialogueBlockRef(
                        frame.Module, frame.SubroutineIndex, block, subroutine.DialogueBlocks[block]);
                }
            }
        }
        return null;
    }

    /// <summary>The module nearest the top of the thread's call stack that matches, if any.</summary>
    public string? FindModuleOnStack(ref NsScriptThreadState thread, Func<string, bool> matches)
    {
        for (int i = thread.CallFrameStack.Count - 1; i >= 0; i--)
        {
            string name = thread.CallFrameStack.AsSpan(i, 1)[0].Module.Name;
            if (matches(name)) { return name; }
        }
        return null;
    }

    /// <summary>
    /// Runs a code block embedded in dialogue text as a call on top of the thread.
    /// </summary>
    public void CallCodeBlock(
        ref NsScriptThreadState thread,
        in DialogueBlockRef block,
        CompiledDialogueBlockPart.CodeBlock code)
    {
        var frame = new CallFrame(block.Module, block.SubroutineIndex, code.Position)
        {
            ChapterMark = thread.ChapterMark
        };
        thread.CallFrameStack.Push(frame);
    }

    /// <summary>
    /// Calls a chapter of another module on top of the thread (system menu, backlog).
    /// </summary>
    public bool CallModule(ref NsScriptThreadState thread, string moduleName, string symbol = "main")
    {
        try
        {
            NsxModule module = GetModule(moduleName);
            if (!module.TryLookupSubroutineIndex(symbol, out int index)) { return false; }
            thread.CallFrameStack.Push(CreateEntryPointCallFrame(module, (ushort)index));
            return true;
        }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException)
        {
            _log.Warn($"Cannot call module '{moduleName}': {e.Message}");
            return false;
        }
    }

    /// <summary>A $variable or #flag by name (without sigil); null when the scripts have none.</summary>
    public ConstantValue GetGlobal(string name)
    {
        if (GlobalsLookup.TryLookupSystemVariable(name, out int index)) { return GetVariable(index); }
        return GlobalsLookup.TryLookupSystemFlag(name, out index) ? GetFlag(index) : ConstantValue.Null;
    }
}
