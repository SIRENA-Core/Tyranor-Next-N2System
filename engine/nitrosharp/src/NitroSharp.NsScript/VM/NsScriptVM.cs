using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using NitroSharp.NsScript.Primitives;
using NitroSharp.NsScript.Utilities;
using ZeroLog;

namespace NitroSharp.NsScript.VM;

[Persistable]
public readonly partial struct GlobalsDump
{
    internal (string, ConstantValue)[] Globals { get; init; }
}

public sealed partial class NsScriptVM
{
    private readonly Log _log;
    private readonly NsxModuleLocator _moduleLocator;
    private readonly Dictionary<string, NsxModule> _loadedModules;
    private readonly BuiltInFunctionDispatcher _builtInCallDispatcher;
    private readonly ConstantValue[] _variables;
    private readonly ConstantValue[] _flags;
    private readonly Stack<CubicBezierSegment> _bezierSegmentStack;

    public NsScriptVM(NsxModuleLocator moduleLocator, Stream globalsLookupTableStream)
    {
        _log = LogManager.GetLogger("VM");
        _loadedModules = new Dictionary<string, NsxModule>(16, StringComparer.OrdinalIgnoreCase);
        _moduleLocator = moduleLocator;
        // Every script of a game shares these tables; tokens go up to short.MaxValue.
        _variables = new ConstantValue[short.MaxValue];
        _flags = new ConstantValue[short.MaxValue];
        _builtInCallDispatcher = new BuiltInFunctionDispatcher(_variables);
        GlobalsLookup = GlobalsLookupTable.Load(globalsLookupTableStream);
        SystemVariables = new SystemVariableLookup(this);
        _bezierSegmentStack = new Stack<CubicBezierSegment>();
    }

    internal GlobalsLookupTable GlobalsLookup { get; private set; }

    public SystemVariableLookup SystemVariables { get; }

    public GlobalsDump DumpVariables() => DumpGlobals(_variables, GlobalsLookup.Variables);
    public GlobalsDump DumpFlags() => DumpGlobals(_flags, GlobalsLookup.Flags);

    public void RestoreVariables(GlobalsDump dump)
    {
        RestoreGlobals(_variables, GlobalsLookup.Variables, dump);
    }

    public void RestoreFlags(GlobalsDump dump)
    {
        RestoreGlobals(_flags, GlobalsLookup.Flags, dump);
    }

    private static GlobalsDump DumpGlobals(
        ConstantValue[] table,
        FrozenDictionary<string, int> lookup)
    {
        var globals = new (string, ConstantValue)[lookup.Count];
        foreach ((string name, int i) in lookup)
        {
            globals[i] = (name, table[i]);
        }
        return new GlobalsDump { Globals = globals };
    }

    private static void RestoreGlobals(
        ConstantValue[] table,
        FrozenDictionary<string, int> lookup,
        in GlobalsDump dump)
    {
        foreach ((string name, ConstantValue val) in dump.Globals)
        {
            if (lookup.TryGetValue(name, out int index))
            {
                table[index] = val;
            }
        }
    }

    internal NsxModule GetModule(string name)
    {
        if (!_loadedModules.TryGetValue(name, out NsxModule? module))
        {
            Stream stream = _moduleLocator.OpenModule(name);
            if (_moduleLocator.TakeGlobalsUpdate() is { } globals) { ReloadGlobals(globals); }
            module = NsxModule.LoadModule(stream, name);
            _loadedModules.Add(name, module);
        }

        return module;
    }

    public NsScriptThreadState? CreateThread(string moduleName, string symbol)
    {
        NsxModule? module = GetModule(moduleName);
        if (!module.TryLookupSubroutineIndex(symbol, out int index))
        {
            module = module.Imports
                .Select(GetModule)
                .FirstOrDefault(import => import.TryLookupSubroutineIndex(symbol, out index));
        }

        if (module is null) { return null; }
        var frame = CreateEntryPointCallFrame(module, (ushort)index);
        return new NsScriptThreadState(frame);
    }

    internal ref ConstantValue GetVariable(int index)
    {
        ref ConstantValue val = ref _variables[index];
        if (val.Type == BuiltInType.Uninitialized)
        {
            val = ConstantValue.Number(0);
        }

        return ref val;
    }

    internal ref ConstantValue GetFlag(int index)
    {
        ref ConstantValue val = ref _flags[index];
        if (val.Type == BuiltInType.Uninitialized)
        {
            val = ConstantValue.Number(0);
        }

        return ref val;
    }

    public enum TickResult
    {
        Ok,
        Yield
    }

    public TickResult Tick(ref NsScriptThreadState thread, BuiltInFunctions builtins)
    {
        try
        {
            return TickCore(ref thread, builtins);
        }
        catch (Exception e)
        {
            ReportException(thread, e);
            throw;
        }
    }

    private TickResult TickCore(ref NsScriptThreadState thread, BuiltInFunctions builtins)
    {
        if (thread.CallFrameStack.Count == 0)
        {
            return TickResult.Yield;
        }

        ref CallFrame frame = ref thread.CurrentFrame;
        NsxModule thisModule = frame.Module;
        builtins._vm = this;
        builtins.CurrentModule = thisModule;
        var program = new BytecodeStream(thisModule.Code, frame.ProgramCounter);
        ref ValueStack<ConstantValue> evalStack = ref thread.EvalStack;
        while (true)
        {
            frame.ProgramCounter = program.Position;
            Opcode opcode = program.NextOpcode();
            if (opcode is >= Opcode.LoadImm0 and <= Opcode.LoadFlag)
            {
                handleLoadOp(opcode, ref program, ref thread);
                continue;
            }

            switch (opcode)
            {
                case Opcode.StoreVar:
                    int index = program.DecodeToken();
                {
                    ref ConstantValue cell = ref GetVariable(index);
                    cell = MergeWholeSlotStore(cell, evalStack.Pop());
                    break;
                }
                case Opcode.StoreFlag:
                    index = program.DecodeToken();
                {
                    ref ConstantValue cell = ref GetFlag(index);
                    cell = MergeWholeSlotStore(cell, evalStack.Pop());
                    break;
                }
                case Opcode.Binary:
                    var opKind = (BinaryOperatorKind)program.ReadByte();
                    ConstantValue op1 = evalStack.Pop();
                    ConstantValue op2 = evalStack.Pop();
                    try { evalStack.Push(BinOp(op1, opKind, op2)); }
                    catch (InvalidOperationException e)
                    {
                        ReportFailure(thisModule, program.Position - 2, $"{opKind}", e);
                        evalStack.Push(ConstantValue.Number(0));
                    }
                    break;
                case Opcode.Equal:
                    op1 = evalStack.Pop();
                    op2 = evalStack.Pop();
                    evalStack.Push(op1 == op2);
                    break;
                case Opcode.NotEqual:
                    op1 = evalStack.Pop();
                    op2 = evalStack.Pop();
                    evalStack.Push(op1 != op2);
                    break;
                case Opcode.Neg:
                    ref ConstantValue val = ref evalStack.Peek();
                    val = val.UnwrapScalar().AsDeltaNumber() is { } negated
                        ? ConstantValue.Delta(-negated)
                        : ConstantValue.Number(-(val.AsNumber() ?? 0));
                    break;
                case Opcode.Inc:
                    val = ref evalStack.Peek();
                    val = val.UnwrapScalar().AsDeltaNumber() is { } incremented
                        ? ConstantValue.Delta(incremented + 1)
                        : ConstantValue.Number((val.AsNumber() ?? 0) + 1);
                    break;
                case Opcode.Dec:
                    val = ref evalStack.Peek();
                    val = val.UnwrapScalar().AsDeltaNumber() is { } decremented
                        ? ConstantValue.Delta(decremented - 1)
                        : ConstantValue.Number((val.AsNumber() ?? 0) - 1);
                    break;
                case Opcode.Delta:
                    val = ref evalStack.Peek();
                    // "@$x" where $x already is relative.
                    if (val.UnwrapScalar().Type == BuiltInType.DeltaNumeric) { break; }
                    if (val.AsNumber() is { } num)
                    {
                        val = ConstantValue.Delta(num);
                    }
                    else
                    {
                        val = ConstantValue.String("@" + (val.AsString() ?? val.ConvertToString()));
                    }
                    break;
                case Opcode.Invert:
                    val = ref evalStack.Peek();
                    val = ConstantValue.Boolean(!(val.AsBool() ?? false));
                    break;
                case Opcode.Pop:
                    evalStack.Pop();
                    break;
                case Opcode.Call:
                    ushort subroutineToken = program.DecodeToken();
                    frame.ProgramCounter = program.Position;
                    CallFrame newFrame = CreateEntryPointCallFrame(frame.Module, subroutineToken);
                    newFrame.ChapterMark = frame.ChapterMark;
                    thread.CallFrameStack.Push(newFrame);
                    if (_log.IsDebugEnabled)
                    {
                        logCall(newFrame);
                    }
                    return TickResult.Ok;
                case Opcode.CallFar:
                case Opcode.CallChapter:
                case Opcode.CallScene:
                    newFrame = externalCall(ref program);
                    frame.ProgramCounter = program.Position;
                    newFrame.ChapterMark = opcode == Opcode.CallChapter
                        ? builtins.CreationMark
                        : frame.ChapterMark;
                    thread.CallFrameStack.Push(newFrame);
                    return TickResult.Ok;
                case Opcode.CallIndirect:
                    CodeOffset instruction = program.Position - 1;
                    var kind = (SubroutineKind)program.ReadByte();
                    return CallIndirect(ref thread, kind, instruction, program.Position);
                case Opcode.Jump:
                    int @base = program.Position - 1;
                    int offset = program.DecodeOffset();
                    program.Position = @base + offset;
                    thread.LoopedBack |= offset < 0;
                    break;
                case Opcode.JumpIfTrue:
                    @base = program.Position - 1;
                    ConstantValue condition = evalStack.Pop();
                    offset = program.DecodeOffset();
                    if (condition.AsBool() ?? false)
                    {
                        program.Position = @base + offset;
                        thread.LoopedBack |= offset < 0;
                    }
                    break;
                case Opcode.JumpIfFalse:
                    @base = program.Position - 1;
                    condition = evalStack.Pop();
                    offset = program.DecodeOffset();
                    if (!(condition.AsBool() ?? false))
                    {
                        program.Position = @base + offset;
                        thread.LoopedBack |= offset < 0;
                    }
                    break;
                case Opcode.Return:
                    if (thread.CallFrameStack.Count > 0)
                    {
                        if (frame.RuntimeInfo.SubroutineKind == SubroutineKind.Scene)
                        {
                            builtins.SceneCompleted(thisModule.Name, frame.RuntimeInfo.SubroutineName);
                        }
                        thread.CallFrameStack.Pop();
                    }
                    return TickResult.Ok;
                case Opcode.BezierStart:
                    _bezierSegmentStack.Clear();
                    break;
                case Opcode.BezierEndSeg:
                    PushBezierSegment(ref evalStack, thisModule, program.Position - 1);
                    break;
                case Opcode.BezierEnd:
                    var curve = new CompositeBezier(_bezierSegmentStack.ToImmutableArray());
                    evalStack.Push(ConstantValue.BezierCurve(curve));
                    break;
                case Opcode.Dispatch:
                    dispatchBuiltIn(ref program, ref thread);
                    frame.ProgramCounter = program.Position;
                    return TickResult.Ok;
                case Opcode.ActivateBlock:
                    ushort blockId = program.DecodeToken();
                    (string box, string textName) = frame.RuntimeInfo.DialogueBlockInfos[blockId];
                    SystemVariables.CurrentDialogueBox = ConstantValue.String(box);
                    SystemVariables.CurrentDialogueBlock = ConstantValue.String($"@{textName}");
                    break;
                case Opcode.MakeArray:
                    ExecuteMakeArray(ref evalStack, program.ReadByte());
                    break;
                case Opcode.LoadVarIndexed:
                {
                    ushort token = program.DecodeToken();
                    int count = program.ReadByte();
                    ExecuteLoadIndexed(ref evalStack, isFlag: false, token, count);
                    break;
                }
                case Opcode.LoadFlagIndexed:
                {
                    ushort token = program.DecodeToken();
                    int count = program.ReadByte();
                    ExecuteLoadIndexed(ref evalStack, isFlag: true, token, count);
                    break;
                }
                case Opcode.StoreVarIndexed:
                {
                    ushort token = program.DecodeToken();
                    int count = program.ReadByte();
                    ExecuteStoreIndexed(ref evalStack, isFlag: false, token, count);
                    break;
                }
                case Opcode.StoreFlagIndexed:
                {
                    ushort token = program.DecodeToken();
                    int count = program.ReadByte();
                    ExecuteStoreIndexed(ref evalStack, isFlag: true, token, count);
                    break;
                }
                case Opcode.AssocVar:
                {
                    ushort token = program.DecodeToken();
                    int keyCount = program.ReadByte();
                    ExecuteAssoc(ref evalStack, isFlag: false, token, keyCount);
                    break;
                }
                case Opcode.AssocFlag:
                {
                    ushort token = program.DecodeToken();
                    int keyCount = program.ReadByte();
                    ExecuteAssoc(ref evalStack, isFlag: true, token, keyCount);
                    break;
                }
                case Opcode.AssocVarIndexed:
                {
                    ushort token = program.DecodeToken();
                    int indexCount = program.ReadByte();
                    int keyCount = program.ReadByte();
                    ExecuteAssocIndexed(ref evalStack, isFlag: false, token, indexCount, keyCount);
                    break;
                }
                case Opcode.AssocFlagIndexed:
                {
                    ushort token = program.DecodeToken();
                    int indexCount = program.ReadByte();
                    int keyCount = program.ReadByte();
                    ExecuteAssocIndexed(ref evalStack, isFlag: true, token, indexCount, keyCount);
                    break;
                }
                case Opcode.SelectLoopStart:
                    thread.SelectResult = false;
                    builtins.BeginSelect();
                    break;
                case Opcode.IsPressed:
                    string choice = thisModule.GetString(program.DecodeToken());
                    bool pressed = builtins.HandleInputEvents(EntityQuery.Parse(choice));
                    evalStack.Push(ConstantValue.Boolean(pressed));
                    thread.SelectResult |= pressed;
                    break;
                case Opcode.IsPressedIndirect:
                    ConstantValue label = evalStack.Pop();
                    string name = label.Type == BuiltInType.Null ? "" : label.ConvertToString();
                    bool hit = EntityQuery.TryParse(name) is { } query
                        && builtins.HandleInputEvents(query);
                    evalStack.Push(ConstantValue.Boolean(hit));
                    thread.SelectResult |= hit;
                    break;
                case Opcode.SelectLoopEnd:
                    evalStack.Push(ConstantValue.Boolean(thread.SelectResult));
                    frame.ProgramCounter = program.Position;
                    return TickResult.Yield;
                case Opcode.SelectEnd:
                    builtins.SelectEnd();
                    break;
            }
        }

        void handleLoadOp(Opcode opcode, ref BytecodeStream program, ref NsScriptThreadState thread)
        {
            ushort varToken = ushort.MaxValue;
            ushort flagToken;
            ConstantValue? imm = opcode switch
            {
                Opcode.LoadImm => readConst(ref program),
                Opcode.LoadImm0 => ConstantValue.Number(0),
                Opcode.LoadImm1 => ConstantValue.Number(1),
                Opcode.LoadImmTrue => ConstantValue.True,
                Opcode.LoadImmFalse => ConstantValue.False,
                Opcode.LoadImmNull => ConstantValue.Null,
                Opcode.LoadImmEmptyStr => ConstantValue.EmptyString,
                Opcode.LoadVar => GetVariable(varToken = program.DecodeToken())
                    .WithSlot((short)varToken),
                Opcode.LoadFlag => GetFlag(flagToken = program.DecodeToken())
                    .WithSlot((short)flagToken),
                _ => null
            };

            if (varToken != ushort.MaxValue && varToken == SystemVariables.PresentProcess)
            {
                string subName = thisModule.GetSubroutineName(thread.CurrentFrame.SubroutineIndex);
                imm = _variables[varToken] = ConstantValue.String(subName);
            }

            ConstantValue value = imm!.Value;
            thread.EvalStack.Push(ref value);
        }

        void dispatchBuiltIn(ref BytecodeStream program, ref NsScriptThreadState thread)
        {
            ref CallFrame frame = ref thread.CurrentFrame;
            ref ValueStack<ConstantValue> evalStack = ref thread.EvalStack;
            var func = (BuiltInFunction)program.ReadByte();
            int argCount = program.ReadByte();
            ReadOnlySpan<ConstantValue> args = evalStack.AsSpan(evalStack.Count - argCount, argCount);
            ConstantValue? result = null;
            switch (func)
            {
                case BuiltInFunction.Escape:
                    int levels = args.Length > 0 ? (int)(args[0].AsNumber() ?? 1) : 1;
                    evalStack.Pop(argCount);
                    // No result: the statement that would discard it is in a frame being left.
                    Escape(ref thread, levels);
                    return;
                case BuiltInFunction.Count:
                    result = args.Length > 0
                        ? ExecuteCount(args[0])
                        : ConstantValue.Number(0);
                    break;
                case BuiltInFunction.VariableValue:
                    result = ExecuteVariableValue(args);
                    break;
                case BuiltInFunction.Array:
                case BuiltInFunction.AssocArray:
                    result = ConstantValue.Null;
                    break;
                default:
                    // Operands the built-in cannot interpret are a problem of the script and
                    // cost that one call. Engine failures (null references, device errors,
                    // ...) still propagate.
                    try
                    {
                        _builtInCallDispatcher.BeginCall();
                        result = _builtInCallDispatcher.Dispatch(builtins, func, args);
                    }
                    catch (Exception e) when (e is NsxArgumentException or NsxCallDispatchException
                        or FormatException)
                    {
                        ReportFailure(thisModule, program.Position - 3, $"{func}", e, args);
                        result = ConstantValue.Null;
                    }
                    break;

                case BuiltInFunction.log:
                    _log.Info(args[0].ConvertToString());
                    break;
                case BuiltInFunction.fail:
                    string subName = frame.RuntimeInfo.SubroutineName;
                    _log.Error($"{subName} + {program.Position - 1}: test failed.");
                    break;
                case BuiltInFunction.fail_msg:
                    subName = frame.RuntimeInfo.SubroutineName;
                    _log.Error($"{subName} + {program.Position - 1}: {args[0].ToString()}.");
                    break;
            }

            evalStack.Pop(argCount);
            evalStack.Push(result ?? ConstantValue.Null);
        }

        CallFrame externalCall(ref BytecodeStream program)
        {
            ushort importTableIndex = program.DecodeToken();
            ushort subroutineToken = program.DecodeToken();
            string externalModuleName = thisModule.Imports[importTableIndex];
            NsxModule externalModule = GetModule(externalModuleName);
            return CreateEntryPointCallFrame(externalModule, subroutineToken);
        }

        ConstantValue readConst(ref BytecodeStream stream)
        {
            Immediate imm = stream.DecodeImmediateValue();
            return imm.Type switch
            {
                BuiltInType.Numeric => ConstantValue.Number(imm.Numeric),
                BuiltInType.DeltaNumeric => ConstantValue.Delta(imm.Numeric),
                BuiltInType.BuiltInConstant => ConstantValue.BuiltInConstant(imm.Constant),
                BuiltInType.Sigil => ConstantValue.Sigil(imm.Sigil),
                BuiltInType.String => ConstantValue.String(thisModule.GetString(imm.StringToken)),
                _ => throw ThrowHelper.UnexpectedValueOf<BuiltInType>()
            };
        }

        void logCall(in CallFrame callFrame)
        {
            string moduleName = callFrame.Module.Name;
            string routineName = callFrame.RuntimeInfo.SubroutineName;
            _log.Debug($"{moduleName}::{routineName}");
        }
    }

    private static ConstantValue BinOp(
        in ConstantValue left,
        BinaryOperatorKind opKind,
        in ConstantValue right)
    {
        // Array slots may carry a scalar value alongside their container
        // (N2 keeps e.g. "#CgCount = Count(#Cg)" and "#CgCount[i] = ..." at once).
        // Every operator works on that scalar; pure arrays degrade per operator.
        ConstantValue lhs = left.UnwrapScalar();
        ConstantValue rhs = right.UnwrapScalar();
        return opKind switch
        {
            BinaryOperatorKind.Add => lhs + rhs,
            BinaryOperatorKind.Subtract => lhs - rhs,
            BinaryOperatorKind.Multiply => lhs * rhs,
            BinaryOperatorKind.Divide => lhs / rhs,
            BinaryOperatorKind.LessThan => lhs < rhs,
            BinaryOperatorKind.LessThanOrEqual => lhs <= rhs,
            BinaryOperatorKind.GreaterThan => lhs > rhs,
            BinaryOperatorKind.GreaterThanOrEqual => lhs >= rhs,
            // Note: 'lhs && rhs' / 'lhs || rhs' would short-circuit through
            // ConstantValue.operator true/false and yield an operand instead of
            // a boolean, so the logical result is computed explicitly.
            BinaryOperatorKind.And => ConstantValue.Boolean(
                (lhs.AsBool() ?? false) && (rhs.AsBool() ?? false)),
            BinaryOperatorKind.Or => ConstantValue.Boolean(
                (lhs.AsBool() ?? false) || (rhs.AsBool() ?? false)),
            BinaryOperatorKind.Remainder => lhs % rhs,
            _ => throw ThrowHelper.UnexpectedValueOf<BinaryOperatorKind>()
        };
    }

    private static CallFrame CreateEntryPointCallFrame(NsxModule module, ushort subroutineIndex)
    {
        Subroutine subroutine = module.GetSubroutine(subroutineIndex);
        return new CallFrame(module, subroutineIndex, subroutine.BytecodeStart);
    }

    private void ReportException(in NsScriptThreadState thread, Exception exception)
    {
        LogMessage message = _log.ForLevel(LogLevel.Error)
            .Append("Runtime error: ")
            .Append(exception.Message)
            .Append("\n");

        message = WriteStackTrace(thread.CallFrameStack, message);
        message.Log();
    }

    private LogMessage WriteStackTrace(ValueStack<CallFrame> frames, LogMessage message)
    {
        using SourceMappingScope sourceMapping = _moduleLocator.BeginSourceMapping();
        for (int i = frames.Count - 1; i >= 0; i--)
        {
            ref CallFrame frame = ref frames[i];
            NsxModule module = frame.Module;
            string routineName = frame.RuntimeInfo.SubroutineName;
            CodeOffset codeOffset = i == frames.Count - 1
                ? frame.ProgramCounter
                : frame.ProgramCounter - 1;

            int? lineNumber = null;
            if (module.GetSourceSpan(codeOffset) is { } sourceSpan)
            {
                SourceText sourceText = sourceMapping.GetSourceText(module.Name);
                lineNumber = sourceText.GetLineNumberFromPosition(sourceSpan.Start) + 1;
                if (i == frames.Count - 1)
                {
                    ReadOnlySpan<char> context = sourceText.GetCharacterSpan(sourceSpan);
                    message = message.Append($"Context: {context.TrimEnd()}\n");
                }
            }

            message = message.Append($"    at {routineName} in {module.Name}.nss");
            if (lineNumber is not null)
            {
                message = message.Append($":line {lineNumber}");
            }

            message = message.Append('\n');
        }

        return message;
    }
}
