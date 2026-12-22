using System;
using System.Collections.Generic;
using System.IO;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.Utilities;

namespace NitroSharp.NsScript.VM;

public sealed partial class NsScriptVM
{
    private readonly HashSet<(string, CodeOffset, string)> _reportedCalls = new();

    /// <summary>A script did something that could not be carried out. The message names script and line.</summary>
    public event Action<string>? ScriptError;

    /// <summary>Subroutine, module and line of every frame, innermost first.</summary>
    public string DescribeStack(in NsScriptThreadState thread)
    {
        NsScriptThreadState state = thread;
        using SourceMappingScope sources = _moduleLocator.BeginSourceMapping();
        var lines = new List<string>();
        for (int i = state.CallFrameStack.Count - 1; i >= 0; i--)
        {
            ref CallFrame frame = ref state.CallFrameStack[i];
            CodeOffset offset = i == state.CallFrameStack.Count - 1 ? frame.ProgramCounter : frame.ProgramCounter - 1;
            lines.Add($"{frame.RuntimeInfo.SubroutineName} at {Location(sources, frame.Module, offset)}");
        }
        return string.Join(" < ", lines);
    }

    private static string Location(SourceMappingScope sources, NsxModule module, CodeOffset offset)
    {
        try
        {
            if (module.GetSourceSpan(offset) is { } span)
            {
                return $"{module.Name}.nss:{sources.GetSourceText(module.Name).GetLineNumberFromPosition(span.Start) + 1}";
            }
        }
        catch (IOException) { }
        return $"{module.Name}.nss";
    }

    /// <summary>
    /// call_scene and call_chapter whose target is only known now. The target string stays on the
    /// stack until its module is ready, so that waiting for the compiler just repeats the instruction.
    /// </summary>
    private TickResult CallIndirect(
        ref NsScriptThreadState thread, SubroutineKind kind, CodeOffset instruction, CodeOffset next)
    {
        ref CallFrame frame = ref thread.CurrentFrame;
        NsxModule caller = frame.Module;
        ConstantValue value = thread.EvalStack.Peek().UnwrapScalar();
        string target = value.AsString() ?? value.ConvertToString();
        string keyword = kind == SubroutineKind.Scene ? "call_scene" : "call_chapter";
        CallFrame? callee = null;
        string problem;
        try
        {
            if (!TryResolveTarget(caller, target, kind, out NsxModule? module, out string moduleName,
                out string symbol, out problem))
            {
                if (module is null && moduleName.Length > 0)
                {
                    // Still compiling: try again on the next tick.
                    frame.ProgramCounter = instruction;
                    return TickResult.Yield;
                }
            }
            else
            {
                int index = 0;
                NsxModule? owner = module!.TryLookupSubroutineIndex(symbol, out index) ? module : null;
                if (owner is null)
                {
                    foreach (string import in module.Imports)
                    {
                        NsxModule imported = GetModule(import);
                        if (imported.TryLookupSubroutineIndex(symbol, out index))
                        {
                            owner = imported;
                            break;
                        }
                    }
                }

                if (owner is null || owner.GetSubroutineRuntimeInfo(index).SubroutineKind != kind)
                {
                    problem = $"no {kind.ToString().ToLowerInvariant()} '{symbol}' in {module.Name}.nss";
                }
                else
                {
                    callee = CreateEntryPointCallFrame(owner, (ushort)index);
                }
            }
        }
        // Loading or compiling the target can fail in many ways; defects of the engine
        // itself are not one of them.
        catch (Exception e) when (e is not (OperationCanceledException or NullReferenceException
            or ObjectDisposedException or OutOfMemoryException))
        {
            problem = e.Message;
        }

        thread.EvalStack.Pop();
        frame.ProgramCounter = next;
        if (callee is { } newFrame)
        {
            thread.CallFrameStack.Push(newFrame);
            return TickResult.Ok;
        }

        // Carry on after the call. Yield, so that a loop around a broken call cannot hang the game.
        if (_reportedCalls.Add((caller.Name, instruction, target)))
        {
            using SourceMappingScope sources = _moduleLocator.BeginSourceMapping();
            string message = $"{keyword} \"{target}\" failed: {problem} (at {Location(sources, caller, instruction)})";
            _log.Error(message);
            ScriptError?.Invoke(message);
        }
        return TickResult.Yield;
    }

    /// <summary>
    /// Accepts "@-&gt;name", "name", "file.nss-&gt;name" and, for chapters, "file.nss".
    /// Returns false with a module name when that module is still being compiled.
    /// </summary>
    private bool TryResolveTarget(
        NsxModule caller, string target, SubroutineKind kind,
        out NsxModule? module, out string moduleName, out string symbol, out string problem)
    {
        module = null;
        moduleName = string.Empty;
        problem = string.Empty;
        target = target.Trim();
        int arrow = target.IndexOf("->", StringComparison.Ordinal);
        string file = arrow >= 0 ? target[..arrow].Trim() : string.Empty;
        symbol = arrow >= 0 ? target[(arrow + 2)..].Trim() : target;
        if (arrow < 0 && kind == SubroutineKind.Chapter && target.EndsWith(".nss", StringComparison.OrdinalIgnoreCase))
        {
            (file, symbol) = (target, "main");
        }

        if (symbol.Length == 0)
        {
            problem = "the target is empty";
            return false;
        }
        if (file is "" or "@")
        {
            module = caller;
            return true;
        }
        if (_moduleLocator.ResolveModule(file) is not { } name)
        {
            problem = $"script '{file}' does not exist";
            return false;
        }
        moduleName = name;
        if (!_loadedModules.ContainsKey(name) && !_moduleLocator.TryPrepare(name)) { return false; }
        module = GetModule(name);
        return true;
    }

    private void ReportFailure(
        NsxModule module, CodeOffset offset, string what, Exception exception,
        ReadOnlySpan<ConstantValue> operands = default)
    {
        if (!_reportedCalls.Add((module.Name, offset, what))) { return; }
        if (operands.Length > 0) { what = $"{what}({string.Join(", ", operands.ToArray())})"; }
        using SourceMappingScope sources = _moduleLocator.BeginSourceMapping();
        string message = $"{what} failed: {exception.Message} (at {Location(sources, module, offset)})";
        _log.Warn(message);
        ScriptError?.Invoke(message);
    }

    private void PushBezierSegment(ref ValueStack<ConstantValue> stack, NsxModule module, CodeOffset offset)
    {
        // Pop all of a segment's values first, so a bad coordinate leaves the stack balanced.
        var values = new ConstantValue[8];
        for (int i = 0; i < values.Length; i++) { values[i] = stack.Pop(); }
        var points = new BezierControlPoint[4];
        for (int i = 0; i < points.Length; i++)
        {
            NsCoordinate x = Coordinate(values[2 * i]), y = Coordinate(values[2 * i + 1]);
            points[i] = new BezierControlPoint(x, y);
        }
        _bezierSegmentStack.Push(new CubicBezierSegment(points[0], points[1], points[2], points[3]));

        NsCoordinate Coordinate(in ConstantValue value)
        {
            try { return NsCoordinate.FromValue(value); }
            catch (NsxArgumentException e)
            {
                ReportFailure(module, offset, $"Bezier point \"{value.ConvertToString()}\"", e);
                return NsCoordinate.FromValue(ConstantValue.Delta(0));
            }
        }
    }

    /// <summary>Escape(n): leaves the n innermost subroutines, e.g. a helper and the scene that called it.</summary>
    private static void Escape(ref NsScriptThreadState thread, int count)
    {
        while (count-- > 0 && thread.CallFrameStack.Count > 0) { thread.CallFrameStack.Pop(); }
    }

    // Names appear when a module is compiled on demand. Indices of existing names never change.
    private void ReloadGlobals(Stream stream)
    {
        GlobalsLookup = GlobalsLookupTable.Load(stream);
        SystemVariables.Refresh();
        Adopt(_dynamicVariables, GlobalsLookup.Variables, _variables);
        Adopt(_dynamicFlags, GlobalsLookup.Flags, _flags);

        // Values written by name before the name had a slot (by VariableValue or a loaded save).
        static void Adopt(
            Dictionary<string, ConstantValue> dynamic,
            IReadOnlyDictionary<string, int> lookup,
            ConstantValue[] table)
        {
            foreach (string name in new List<string>(dynamic.Keys))
            {
                if (!lookup.TryGetValue(name, out int index)) { continue; }
                if (table[index].Type == BuiltInType.Uninitialized) { table[index] = dynamic[name]; }
                dynamic.Remove(name);
            }
        }
    }
}
