using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.Utilities;
using NitroSharp.NsScript.VM;

namespace NitroSharp.NsScript.Compiler;

internal ref struct Emitter
{
    private readonly ref struct SourceMappingScope(SyntaxNode syntaxNode, ref Emitter emitter)
    {
        private readonly ref readonly int _currentOffset = ref emitter._code.PositionRef;
        private readonly CodeOffset _startOffset = emitter._code.Position;
        private readonly NsxModuleBuilder _moduleBuilder = emitter._module;

        public void Dispose()
        {
            int length = _currentOffset - _startOffset;
            if (length == 0) { return; }
            var bytecodeSpan = new BytecodeSpan(_startOffset, length);
            _moduleBuilder.AddSourceMapping(new SourceMapping(bytecodeSpan, syntaxNode.Span));
        }
    }

    private readonly NsxModuleBuilder _module;
    private readonly SubroutineSymbol _subroutine;
    private readonly Checker _checker;
    private readonly EmitContext _context;
    private BufferWriter _code;
    private int _textId;
    private ValueStack<BreakScope> _breakScopes;
    private bool _suppressConstantLookup;

    private Emitter(
        NsxModuleBuilder moduleBuilder,
        SubroutineSymbol subroutine,
        scoped in BufferWriter codeBuffer)
    {
        _module = moduleBuilder;
        _subroutine = subroutine;
        _checker = new Checker(moduleBuilder.EmitContext, subroutine);
        _context = moduleBuilder.EmitContext;
        _breakScopes = new ValueStack<BreakScope>(initialCapacity: 4);
        _code = codeBuffer;
        _textId = 0;
        _suppressConstantLookup = false;

        if (subroutine is FunctionSymbol { Parameters.Length: > 0 } function)
        {
            foreach (ParameterSymbol p in function.Parameters)
            {
                _ = GetVariableToken(p.Name);
            }
        }
    }

    private readonly struct JumpPlaceholder(int instrPos)
    {
        public readonly int InstructionPos = instrPos;

        public int OffsetPos => InstructionPos + 1;
    }

    private struct BreakScope
    {
        private Queue<JumpPlaceholder>? _breakPlaceholders;

        public Queue<JumpPlaceholder> BreakPlaceholders
            => _breakPlaceholders ??= new Queue<JumpPlaceholder>();
    };

    private void EmitOpcode(Opcode opcode)
    {
        _code.WriteByte((byte)opcode);
    }

    private ushort GetVariableToken(string name)
        => _context.GetVariableToken(name);

    private ushort GetFlagToken(string name)
        => _context.GetFlagToken(name);

    [UnscopedRef]
    private SourceMappingScope BeginSourceMapping(SyntaxNode syntaxNode)
        => new(syntaxNode, ref this);

    public static void CompileSubroutine(
        NsxModuleBuilder moduleBuilder, SubroutineSymbol subroutine,
        ref BufferWriter codeBuffer, List<int> dialogueBlockOffsets)
    {
        Debug.Assert(dialogueBlockOffsets.Count == 0);
        int subroutineCodeStart = codeBuffer.Position;
        var emitter = new Emitter(moduleBuilder, subroutine, codeBuffer);
        emitter.EmitStatement(subroutine.Declaration.Body);
        emitter.EmitOpcode(Opcode.Return);

        SubroutineDeclaration decl = subroutine.Declaration;
        ImmutableArray<DialogueBlock> dialogueBlocks = decl.DialogueBlocks;
        foreach (DialogueBlock dialogueBlock in dialogueBlocks)
        {
            dialogueBlockOffsets.Add(emitter._code.Position - subroutineCodeStart);
            emitter.EmitDialogueBlock(dialogueBlock);
        }

        codeBuffer = emitter._code;
    }

    private void EmitUnary(UnaryOperatorKind opKind)
    {
        switch (opKind)
        {
            case UnaryOperatorKind.Not:
                EmitOpcode(Opcode.Invert);
                break;
            case UnaryOperatorKind.Minus:
                EmitOpcode(Opcode.Neg);
                break;
            case UnaryOperatorKind.Delta:
                EmitOpcode(Opcode.Delta);
                break;
        }
    }

    private void EmitBinary(BinaryOperatorKind opKind)
    {
        switch (opKind)
        {
            case BinaryOperatorKind.Equals:
                EmitOpcode(Opcode.Equal);
                break;
            case BinaryOperatorKind.NotEquals:
                EmitOpcode(Opcode.NotEqual);
                break;
            default:
                EmitOpcode(Opcode.Binary);
                _code.WriteByte((byte)opKind);
                break;
        }
    }

    private void EmitExpression(Expression expression)
    {
        switch (expression.Kind)
        {
            // Something still has to be pushed, or a call would read its neighbours' operands.
            case SyntaxNodeKind.ErrorExpression:
                EmitOpcode(Opcode.LoadImmNull);
                break;
            case SyntaxNodeKind.LiteralExpression:
                EmitLiteral((LiteralExpression)expression);
                break;
            case SyntaxNodeKind.NameExpression:
                EmitNameExpression((NameExpression)expression);
                break;
            case SyntaxNodeKind.IndexExpression:
                EmitIndexExpression((IndexExpression)expression);
                break;
            case SyntaxNodeKind.UnaryExpression:
                EmitUnaryExpression((UnaryExpression)expression);
                break;
            case SyntaxNodeKind.BinaryExpression:
                EmitBinaryExpression((BinaryExpression)expression);
                break;
            case SyntaxNodeKind.AssignmentExpression:
                EmitAssignmentExpression((AssignmentExpression)expression);
                break;
            case SyntaxNodeKind.FunctionCallExpression:
                EmitFunctionCall((FunctionCallExpression)expression);
                break;
            case SyntaxNodeKind.BezierExpression:
                EmitBezierExpression((BezierExpression)expression);
                break;
            case SyntaxNodeKind.EmptyArrayExpression:
                EmitOpcode(Opcode.MakeArray);
                _code.WriteByte(0);
                break;
        }
    }

    private void EmitLiteral(LiteralExpression literal)
    {
        ConstantValue val = literal.Value;
        if (val.IsString && !_suppressConstantLookup)
        {
            string strVal = val.AsString()!;
            if (WellKnownSymbols.LookupBuiltInConstant(strVal) is { } constant
                && !WellKnownSymbols.IsMuramasaActionExtension(constant))
            {
                val = ConstantValue.BuiltInConstant(constant);
            }
        }
        EmitLoadImm(val);
    }

    private void EmitNameExpression(NameExpression expression)
    {
        // A bare word in an array is text, also when some script has a variable of that name:
        // Array($ExtraNutName[画像],534,114,okdk,CG,Start).
        if (_suppressConstantLookup && expression.Sigil == SigilKind.None && !_checker.IsParameter(expression))
        {
            EmitLoadImm(ConstantValue.String(expression.Name));
            return;
        }

        LookupResult lookupResult = _checker.LookupNonInvocableSymbol(expression);
        switch (lookupResult.Variant)
        {
            case LookupResultVariant.BuiltInConstant:
                if (_suppressConstantLookup)
                {
                    EmitLoadImm(ConstantValue.String(expression.Name));
                }
                else
                {
                    EmitLoadImm(ConstantValue.BuiltInConstant(lookupResult.BuiltInConstant));
                }
                break;
            case LookupResultVariant.Variable:
                Debug.Assert(lookupResult.Global is not null);
                ushort varToken = GetVariableToken(lookupResult.Global);
                EmitOpcode(Opcode.LoadVar);
                _code.WriteUInt16LE(varToken);
                break;
            case LookupResultVariant.Flag:
                Debug.Assert(lookupResult.Global is not null);
                ushort flagToken = GetFlagToken(lookupResult.Global);
                EmitOpcode(Opcode.LoadFlag);
                _code.WriteUInt16LE(flagToken);
                break;
            case LookupResultVariant.Empty:
                var literal = ConstantValue.String(expression.Name);
                EmitLoadImm(literal);
                break;
        }
    }

    private void EmitIndexExpression(IndexExpression expression)
    {
        if (!TryFlattenIndexExpression(expression, out NameExpression? root, out ImmutableArray<Expression> indices))
        {
            EmitLoadImm(ConstantValue.Null);
            return;
        }

        LookupResult lookup = _checker.LookupNonInvocableSymbol(root);
        if (lookup.Variant is LookupResultVariant.Variable or LookupResultVariant.Flag)
        {
            EmitIndexedLoad(lookup, indices);
        }
        else
        {
            EmitLoadImm(ConstantValue.Null);
        }
    }

    private static bool TryFlattenIndexExpression(
        Expression expression,
        out NameExpression root,
        out ImmutableArray<Expression> indices)
    {
        List<Expression>? reversed = null;
        while (expression is IndexExpression indexed)
        {
            reversed ??= [];
            reversed.Add(indexed.Index);
            expression = indexed.Target;
        }

        if (expression is not NameExpression nameExpression)
        {
            root = null!;
            indices = default;
            return false;
        }

        root = nameExpression;
        if (reversed is null)
        {
            indices = ImmutableArray<Expression>.Empty;
        }
        else
        {
            reversed.Reverse();
            indices = ImmutableArray.CreateRange(reversed);
        }
        return true;
    }

    private void EmitIndexExpressions(ImmutableArray<Expression> indices)
    {
        bool previous = _suppressConstantLookup;
        _suppressConstantLookup = true;
        try
        {
            foreach (Expression index in indices)
            {
                EmitExpression(index);
            }
        }
        finally
        {
            _suppressConstantLookup = previous;
        }
    }

    private void EmitIndexedLoad(LookupResult lookup, ImmutableArray<Expression> indices)
    {
        Debug.Assert(lookup.Global is not null);
        EmitIndexExpressions(indices);
        bool isVariable = lookup.Variant == LookupResultVariant.Variable;
        EmitOpcode(isVariable ? Opcode.LoadVarIndexed : Opcode.LoadFlagIndexed);
        _code.WriteUInt16LE(isVariable ? GetVariableToken(lookup.Global) : GetFlagToken(lookup.Global));
        _code.WriteByte((byte)indices.Length);
    }

    private void EmitIndexedStore(LookupResult lookup, ImmutableArray<Expression> indices)
    {
        Debug.Assert(lookup.Global is not null);
        EmitIndexExpressions(indices);
        bool isVariable = lookup.Variant == LookupResultVariant.Variable;
        EmitOpcode(isVariable ? Opcode.StoreVarIndexed : Opcode.StoreFlagIndexed);
        _code.WriteUInt16LE(isVariable ? GetVariableToken(lookup.Global) : GetFlagToken(lookup.Global));
        _code.WriteByte((byte)indices.Length);
    }

    private void EmitArrayStore(Expression target, bool associative)
    {
        bool isVariable;
        ushort token;
        ImmutableArray<Expression> indices = default;
        if (target is NameExpression name)
        {
            LookupResult lookup = _checker.LookupNonInvocableSymbol(name);
            if (lookup.Variant is not (LookupResultVariant.Variable or LookupResultVariant.Flag))
            {
                if (!associative) { EmitOpcode(Opcode.Pop); }
                return;
            }
            isVariable = lookup.Variant == LookupResultVariant.Variable;
            token = isVariable ? GetVariableToken(lookup.Global!) : GetFlagToken(lookup.Global!);
            if (associative)
            {
                // Keys have already been pushed onto the stack.
                EmitOpcode(isVariable ? Opcode.AssocVar : Opcode.AssocFlag);
                _code.WriteUInt16LE(token);
                _code.WriteByte((byte)(_pendingAssocKeyCount));
            }
            else if (isVariable)
            {
                _code.WriteByte((byte)Opcode.StoreVar);
                _code.WriteUInt16LE(token);
            }
            else
            {
                _code.WriteByte((byte)Opcode.StoreFlag);
                _code.WriteUInt16LE(token);
            }
            return;
        }

        if (target is IndexExpression indexed &&
            TryFlattenIndexExpression(indexed, out NameExpression? root, out indices))
        {
            LookupResult lookup = _checker.LookupNonInvocableSymbol(root);
            if (lookup.Variant is LookupResultVariant.Variable or LookupResultVariant.Flag)
            {
                isVariable = lookup.Variant == LookupResultVariant.Variable;
                token = isVariable ? GetVariableToken(lookup.Global!) : GetFlagToken(lookup.Global!);
                if (associative)
                {
                    // Stack currently contains path indices followed by keys.
                    EmitOpcode(isVariable ? Opcode.AssocVarIndexed : Opcode.AssocFlagIndexed);
                    _code.WriteUInt16LE(token);
                    _code.WriteByte((byte)indices.Length);
                    _code.WriteByte((byte)_pendingAssocKeyCount);
                }
                else
                {
                    EmitIndexExpressions(indices);
                    EmitOpcode(isVariable ? Opcode.StoreVarIndexed : Opcode.StoreFlagIndexed);
                    _code.WriteUInt16LE(token);
                    _code.WriteByte((byte)indices.Length);
                }
                return;
            }
        }

        if (!associative) { EmitOpcode(Opcode.Pop); }
    }

    private int _pendingAssocKeyCount;

    private bool TryEmitSpecialArrayCall(
        FunctionCallExpression call,
        BuiltInFunction function,
        ImmutableArray<Expression> arguments)
    {
        if (function is not (BuiltInFunction.Array or BuiltInFunction.AssocArray))
        {
            return false;
        }
        if (arguments.Length == 0)
        {
            EmitLoadImm(ConstantValue.Null);
            return true;
        }

        Expression target = arguments[0];
        bool associative = function == BuiltInFunction.AssocArray;
        bool previousSuppress = _suppressConstantLookup;
        _suppressConstantLookup = true;
        try
        {
            if (!associative)
            {
                for (int i = 1; i < arguments.Length; i++)
                {
                    EmitExpression(arguments[i]);
                }
                EmitOpcode(Opcode.MakeArray);
                _code.WriteByte((byte)(arguments.Length - 1));
                EmitArrayStore(target, associative: false);
            }
            else
            {
                if (target is IndexExpression indexed &&
                    TryFlattenIndexExpression(indexed, out NameExpression? root, out ImmutableArray<Expression> indices))
                {
                    LookupResult rootLookup = _checker.LookupNonInvocableSymbol(root);
                    if (rootLookup.Variant is LookupResultVariant.Variable or LookupResultVariant.Flag)
                    {
                        EmitIndexExpressions(indices);
                    }
                }
                _pendingAssocKeyCount = arguments.Length - 1;
                for (int i = 1; i < arguments.Length; i++)
                {
                    EmitExpression(arguments[i]);
                }
                EmitArrayStore(target, associative: true);
            }
        }
        finally
        {
            _suppressConstantLookup = previousSuppress;
        }

        EmitLoadImm(ConstantValue.Null);
        return true;
    }

    private void EmitUnaryExpression(UnaryExpression expression)
    {
        EmitExpression(expression.Operand);
        EmitUnary(expression.OperatorKind.Value);
    }

    private void EmitBinaryExpression(BinaryExpression expression)
    {
        EmitExpression(expression.Right);
        EmitExpression(expression.Left);
        EmitBinary(expression.OperatorKind.Value);
    }

    private void EmitAssignmentExpression(AssignmentExpression assignmentExpr)
    {
        if (assignmentExpr.Target is IndexExpression indexedTarget &&
            TryFlattenIndexExpression(indexedTarget, out _, out ImmutableArray<Expression> indexedParts))
        {
            EmitIndexedAssignment(assignmentExpr, indexedParts);
            return;
        }

        LookupResult target = _checker.ResolveAssignmentTarget(assignmentExpr.Target);
        if (target.IsEmpty)
        {
            EmitLoadImm(ConstantValue.Null);
            return;
        }

        EmitExpression(assignmentExpr.Value);

        Debug.Assert(target.Variant is LookupResultVariant.Variable or LookupResultVariant.Flag);
        Debug.Assert(target.Global is not null);
        AssignmentOperatorKind opKind = assignmentExpr.OperatorKind.Value;

        Opcode loadOp;
        ushort token;
        if (target.Variant == LookupResultVariant.Variable)
        {
            token = GetVariableToken(target.Global);
            loadOp = Opcode.LoadVar;
        }
        else
        {
            token = GetFlagToken(target.Global);
            loadOp = Opcode.LoadFlag;
        }

        if (opKind != AssignmentOperatorKind.Assign)
        {
            EmitOpcode(loadOp);
            _code.WriteUInt16LE(token);
        }

        switch (opKind)
        {
            case AssignmentOperatorKind.Assign:
                break;
            case AssignmentOperatorKind.AddAssign:
                EmitBinary(BinaryOperatorKind.Add);
                break;
            case AssignmentOperatorKind.SubtractAssign:
                EmitBinary(BinaryOperatorKind.Subtract);
                break;
            case AssignmentOperatorKind.MultiplyAssign:
                EmitBinary(BinaryOperatorKind.Multiply);
                break;
            case AssignmentOperatorKind.DivideAssign:
                EmitBinary(BinaryOperatorKind.Divide);
                break;
            case AssignmentOperatorKind.Increment:
                EmitOpcode(Opcode.Inc);
                break;
            case AssignmentOperatorKind.Decrement:
                EmitOpcode(Opcode.Dec);
                break;
        }

        Opcode storeOp = target.Variant == LookupResultVariant.Variable
            ? Opcode.StoreVar
            : Opcode.StoreFlag;
        EmitStore(storeOp, token);
        EmitLoadImm(ConstantValue.Null);
    }

    private void EmitIndexedAssignment(
        AssignmentExpression assignmentExpr,
        ImmutableArray<Expression> indices)
    {
        LookupResult target = _checker.ResolveAssignmentTarget(assignmentExpr.Target);
        if (target.IsEmpty ||
            target.Variant is not (LookupResultVariant.Variable or LookupResultVariant.Flag))
        {
            EmitLoadImm(ConstantValue.Null);
            return;
        }

        AssignmentOperatorKind opKind = assignmentExpr.OperatorKind.Value;
        switch (opKind)
        {
            case AssignmentOperatorKind.Increment:
            case AssignmentOperatorKind.Decrement:
            {
                EmitIndexedLoad(target, indices);
                EmitOpcode(opKind == AssignmentOperatorKind.Increment ? Opcode.Inc : Opcode.Dec);
                EmitIndexedStore(target, indices);
                break;
            }
            default:
            {
                EmitExpression(assignmentExpr.Value);
                if (opKind != AssignmentOperatorKind.Assign)
                {
                    EmitIndexedLoad(target, indices);
                    switch (opKind)
                    {
                        case AssignmentOperatorKind.AddAssign:
                            EmitBinary(BinaryOperatorKind.Add);
                            break;
                        case AssignmentOperatorKind.SubtractAssign:
                            EmitBinary(BinaryOperatorKind.Subtract);
                            break;
                        case AssignmentOperatorKind.MultiplyAssign:
                            EmitBinary(BinaryOperatorKind.Multiply);
                            break;
                        case AssignmentOperatorKind.DivideAssign:
                            EmitBinary(BinaryOperatorKind.Divide);
                            break;
                    }
                }
                EmitIndexedStore(target, indices);
                break;
            }
        }

        EmitLoadImm(ConstantValue.Null);
    }

    private void EmitFunctionCall(FunctionCallExpression callExpression)
    {
        LookupResult lookupResult = _checker.LookupFunction(callExpression, callExpression.TargetName);
        if (lookupResult.IsEmpty)
        {
            EmitLoadImm(ConstantValue.Null);
            return;
        }
        bool isBuiltIn = lookupResult.Variant == LookupResultVariant.BuiltInFunction;
        ImmutableArray<Expression> arguments = callExpression.Arguments;
        if (isBuiltIn && TryEmitSpecialArrayCall(callExpression, lookupResult.BuiltInFunction, arguments))
        {
            return;
        }
        bool suppressConstantLookup = _suppressConstantLookup;

        if (!isBuiltIn)
        {
            Debug.Assert(lookupResult.Subroutine is not null);
            var target = (FunctionSymbol)lookupResult.Subroutine;
            int count = Math.Min(arguments.Length, target.Parameters.Length);
            for (int i = 0; i < count; i++)
            {
                _suppressConstantLookup = true;
                EmitExpression(arguments[i]);
                EmitStore(Opcode.StoreVar, GetVariableToken(target.Parameters[i].Name));
                _suppressConstantLookup = suppressConstantLookup;
            }
        }
        else
        {
            // Assumption: the first argument is never a built-in constant
            // Even if it looks like one (e.g. "Black"), it should be treated
            // as a string literal, not as a built-in constant.
            // Reasoning: "Black" and "White" are sometimes used as entity names.
            // Update: also make an exception for regular function calls (see code above).
            for (int i = 0; i < arguments.Length; i++)
            {
                _suppressConstantLookup = i == 0;
                EmitExpression(arguments[i]);
                _suppressConstantLookup = suppressConstantLookup;
            }
        }

        if (isBuiltIn)
        {
            EmitOpcode(Opcode.Dispatch);
            _code.WriteByte((byte)lookupResult.BuiltInFunction);
            _code.WriteByte((byte)arguments.Length);
            if (lookupResult.BuiltInFunction == BuiltInFunction.SetShortcut)
            {
                CompileShortcutTarget(arguments);
            }
        }
        else
        {
            Debug.Assert(lookupResult.Subroutine is not null);
            var function = (FunctionSymbol)lookupResult.Subroutine;
            if (function.Declaration is FunctionDeclaration { IsEndlessProcess: true })
            {
                // Scripts call a process body directly right after CreateProcess
                // started it; the call must not trap the scene in its loop.
            }
            else if (ReferenceEquals(function.DeclaringSourceFile, _subroutine.DeclaringSourceFile))
            {
                EmitOpcode(Opcode.Call);
                _code.WriteUInt16LE(_module.GetSubroutineToken(function));
            }
            else
            {
                EmitCallFar(Opcode.CallFar, function);
            }

            // TODO: is it still necessary?
            EmitLoadImm(ConstantValue.Null);
        }
    }

    // A shortcut launches its script by name at run time, and nothing else may refer to
    // that module: schedule it for compilation like the target of call_chapter.
    private void CompileShortcutTarget(ImmutableArray<Expression> arguments)
    {
        if (arguments is [_, LiteralExpression literal, ..]
            && literal.Value.AsString() is { Length: > 0 } path
            && _context.Compilation.TryGetSourceModule(path) is { } target)
        {
            _context.GetNsxModuleBuilder(target.RootSourceFile);
        }
    }

    private void EmitBezierExpression(BezierExpression expr)
    {
        if (_checker.ParseBezierCurve(expr, out ImmutableArray<CompileTimeBezierSegment> segments))
        {
            EmitOpcode(Opcode.BezierStart);
            foreach (CompileTimeBezierSegment seg in segments.Reverse())
            {
                seg.Points.Reverse();
                foreach (BezierControlPoint cp in seg.Points)
                {
                    EmitExpression(cp.Y);
                    EmitExpression(cp.X);
                }
                EmitOpcode(Opcode.BezierEndSeg);
            }
            EmitOpcode(Opcode.BezierEnd);
        }
    }

    private void EmitCallChapter(CallChapterStatement statement)
    {
        string file = statement.TargetModule.Value.Trim();
        string? symbol = statement.TargetChapter?.Value.Trim();
        if (!IsVariable(file) && _checker.ResolveCallChapterTarget(statement) is { } chapter)
        {
            using (BeginSourceMapping(statement))
            {
                EmitCallFar(Opcode.CallChapter, chapter);
            }
        }
        else
        {
            EmitCallIndirect(statement, SubroutineKind.Chapter, file, symbol);
        }
    }

    private void EmitCallScene(CallSceneStatement statement)
    {
        string? file = statement.TargetModule?.Value.Trim();
        string symbol = statement.TargetScene.Value.Trim();
        if ((file is null || !IsVariable(file)) && _checker.ResolveCallSceneTarget(statement) is { } scene)
        {
            using (BeginSourceMapping(statement))
            {
                EmitCallFar(Opcode.CallScene, scene);
            }
        }
        else
        {
            EmitCallIndirect(statement, SubroutineKind.Scene, file, symbol);
        }
    }

    private static bool IsVariable(string target) => target.StartsWith('$') || target.StartsWith('#');

    // Targets only known at run time, and static ones that do not resolve: the VM looks the
    // target up when it gets there and reports the script line if there is none.
    private void EmitCallIndirect(Statement statement, SubroutineKind kind, string? file, string? symbol)
    {
        using (BeginSourceMapping(statement))
        {
            string target = file is null ? symbol! : symbol is null ? file : $"{file}->{symbol}";
            if (IsVariable(target) && !target.Contains("->", StringComparison.Ordinal))
            {
                if (target[0] == '$')
                {
                    EmitOpcode(Opcode.LoadVar);
                    _code.WriteUInt16LE(GetVariableToken(target[1..]));
                }
                else
                {
                    EmitOpcode(Opcode.LoadFlag);
                    _code.WriteUInt16LE(GetFlagToken(target[1..]));
                }
            }
            else
            {
                EmitLoadImm(ConstantValue.String(target));
            }
            EmitOpcode(Opcode.CallIndirect);
            _code.WriteByte((byte)kind);
        }
    }

    private void EmitCallFar(Opcode opcode, SubroutineSymbol target)
    {
        EmitOpcode(opcode);
        SourceFileSymbol externalSourceFile = target.DeclaringSourceFile;
        NsxModuleBuilder externalNsxBuilder = _context.GetNsxModuleBuilder(externalSourceFile);
        _code.WriteUInt16LE(_module.GetExternalModuleToken(externalSourceFile));
        _code.WriteUInt16LE(externalNsxBuilder.GetSubroutineToken(target));
    }

    private void EmitStatement(Statement statement)
    {
        switch (statement.Kind)
        {
            case SyntaxNodeKind.Block:
                EmitBlock((Block)statement);
                break;
            case SyntaxNodeKind.ExpressionStatement:
                EmitExpressionStatement(statement);
                break;
            case SyntaxNodeKind.IfStatement:
                EmitIfStatement((IfStatement)statement);
                break;
            case SyntaxNodeKind.BreakStatement:
                EmitBreakStatement((BreakStatement)statement);
                break;
            case SyntaxNodeKind.WhileStatement:
                EmitWhileStatement((WhileStatement)statement);
                break;
            case SyntaxNodeKind.ReturnStatement:
                EmitOpcode(Opcode.Return);
                break;
            case SyntaxNodeKind.CallChapterStatement:
                EmitCallChapter((CallChapterStatement)statement);
                break;
            case SyntaxNodeKind.CallSceneStatement:
                EmitCallScene((CallSceneStatement)statement);
                break;
            case SyntaxNodeKind.SelectStatement:
                EmitSelect((SelectStatement)statement);
                break;
            case SyntaxNodeKind.SelectSection:
                EmitSelectSection((SelectSection)statement);
                break;
            case SyntaxNodeKind.DialogueBlock:
                EmitOpcode(Opcode.ActivateBlock);
                _code.WriteUInt16LE((ushort)_textId++);
                break;
        }
    }

    private void EmitExpressionStatement(Statement statement)
    {
        using (BeginSourceMapping(statement))
        {
            EmitExpression(((ExpressionStatement)statement).Expression);
            EmitOpcode(Opcode.Pop);
        }
    }

    private void EmitBlock(Block block)
    {
        foreach (Statement statement in block.Statements)
        {
            EmitStatement(statement);
        }
    }

    private void EmitIfStatement(IfStatement ifStmt)
    {
        using (BeginSourceMapping(ifStmt.Condition))
        {
            EmitExpression(ifStmt.Condition);
        }

        if (ifStmt.IfFalseStatement is null)
        {
            // if (<condition>)
            //      <consequence>
            //
            // ---->
            //
            // <condition>
            // JumpIfFalse exit
            // <consequence>
            // exit:

            JumpPlaceholder exitJump = EmitJump(Opcode.JumpIfFalse);
            using (BeginSourceMapping(ifStmt.IfTrueStatement))
            {
                EmitStatement(ifStmt.IfTrueStatement);
            }
            PatchJump(exitJump, _code.Position);
        }
        else
        {
            // if <condition>
            //      <consequence>
            // else
            //      <alternative>
            //
            // ---->
            //
            // <condition>
            // JumpIfFalse alternative
            // <consequence>
            // Jump exit
            // <alternative>
            // exit:

            JumpPlaceholder altJump = EmitJump(Opcode.JumpIfFalse);
            using (BeginSourceMapping(ifStmt.IfTrueStatement))
            {
                EmitStatement(ifStmt.IfTrueStatement);
            }

            JumpPlaceholder exitJump = EmitJump(Opcode.Jump);
            int alternativePos = _code.Position;
            using (BeginSourceMapping(ifStmt.IfFalseStatement))
            {
                EmitStatement(ifStmt.IfFalseStatement);
            }
            PatchJump(exitJump, _code.Position);
            PatchJump(altJump, alternativePos);
        }
    }

    private void EmitWhileStatement(WhileStatement whileStmt)
    {
        // while (<condition>)
        //     <body>
        //
        // ---->
        //
        // <condition>
        // JumpIfFalse exit
        // <body>
        // Jump <condition>
        // exit:

        int loopStart = _code.Position;
        using (BeginSourceMapping(whileStmt.Condition))
        {
            EmitExpression(whileStmt.Condition);
        }

        JumpPlaceholder exitJump = EmitJump(Opcode.JumpIfFalse);
        using (BeginSourceMapping(whileStmt.Body))
        {
            BreakScope bodyScope = EmitLoopBody(whileStmt.Body);
            EmitJump(Opcode.Jump, loopStart);
            PatchJump(exitJump, _code.Position);
            PatchBreaks(ref bodyScope, _code.Position);
        }
    }

    private void EmitSelect(SelectStatement selectStmt)
    {
        int loopStart = _code.Position;
        EmitOpcode(Opcode.SelectLoopStart);
        BreakScope bodyScope = EmitLoopBody(selectStmt.Body);
        EmitOpcode(Opcode.SelectLoopEnd);
        EmitJump(Opcode.JumpIfFalse, loopStart);
        PatchBreaks(ref bodyScope, _code.Position);
        EmitOpcode(Opcode.SelectEnd);
    }

    private void EmitSelectSection(SelectSection section)
    {
        using SourceMappingScope scope = BeginSourceMapping(section);
        if (section.LabelExpression is { } label)
        {
            EmitExpression(label);
            EmitOpcode(Opcode.IsPressedIndirect);
        }
        else
        {
            EmitOpcode(Opcode.IsPressed);
            _code.WriteUInt16LE(_module.GetStringToken(section.Label.Value));
        }
        JumpPlaceholder jmp = EmitJump(Opcode.JumpIfFalse);
        EmitStatement(section.Body);
        PatchJump(jmp, _code.Position);
    }

    private BreakScope EmitLoopBody(Statement body)
    {
        _breakScopes.Push(new BreakScope());
        using (BeginSourceMapping(body))
        {
            EmitStatement(body);
        }
        return _breakScopes.Pop();
    }

    private void EmitBreakStatement(BreakStatement breakStmt)
    {
        if (_breakScopes.Count == 0)
        {
            _checker.Report(breakStmt, DiagnosticId.MisplacedBreak);
            return;
        }

        EmitBreakPlaceholder();
    }

    private void EmitBreakPlaceholder()
    {
        ref BreakScope scope = ref _breakScopes.Peek();
        scope.BreakPlaceholders.Enqueue(EmitJump(Opcode.Jump));
    }

    private void PatchBreaks(scoped ref BreakScope scope, int destination)
    {
        while (scope.BreakPlaceholders.TryDequeue(out JumpPlaceholder jump))
        {
            PatchJump(jump, destination);
        }
    }

    private void EmitJump(Opcode opcode, int dst)
    {
        AssertJumpInstr(opcode);
        int pos = _code.Position;
        EmitOpcode(opcode);
        _code.WriteInt16LE(checked((short)(dst - pos)));
    }

    private JumpPlaceholder EmitJump(Opcode opcode)
    {
        AssertJumpInstr(opcode);
        int pos = _code.Position;
        EmitOpcode(opcode);
        _code.WriteInt16LE(0);
        return new JumpPlaceholder(pos);
    }

    private static void AssertJumpInstr(Opcode opcode)
    {
        Debug.Assert(opcode is Opcode.Jump or Opcode.JumpIfFalse or Opcode.JumpIfTrue);
    }

    private void PatchJump(JumpPlaceholder jumpPlaceholder, int dst)
    {
        int oldPos = _code.Position;
        _code.Position = jumpPlaceholder.OffsetPos;
        _code.WriteInt16LE(checked((short)(dst - jumpPlaceholder.InstructionPos)));
        _code.Position = oldPos;
    }

    private void EmitStore(Opcode opcode, ushort tk)
    {
        EmitOpcode(opcode);
        _code.WriteUInt16LE(tk);
    }

    private void EmitLoadImm(scoped in ConstantValue value)
    {
        switch (value.Type)
        {
            case BuiltInType.Numeric:
                float num = value.AsNumber()!.Value;
                switch (num)
                {
                    case 0:
                        EmitOpcode(Opcode.LoadImm0);
                        break;
                    case 1:
                        EmitOpcode(Opcode.LoadImm1);
                        break;
                    default:
                        EmitOpcode(Opcode.LoadImm);
                        _code.WriteByte((byte)value.Type);
                        _code.WriteSingle(num);
                        break;
                }
                break;
            case BuiltInType.DeltaNumeric:
                EmitOpcode(Opcode.LoadImm);
                _code.WriteByte((byte)value.Type);
                _code.WriteSingle(value.AsDeltaNumber()!.Value);
                break;
            case BuiltInType.Boolean:
                Opcode opcode = value.AsBool()!.Value
                    ? Opcode.LoadImmTrue
                    : Opcode.LoadImmFalse;
                EmitOpcode(opcode);
                break;
            case BuiltInType.String:
                string str = value.AsString()!;
                if (string.IsNullOrEmpty(str))
                {
                    EmitOpcode(Opcode.LoadImmEmptyStr);
                }
                else
                {
                    EmitOpcode(Opcode.LoadImm);
                    _code.WriteByte((byte)value.Type);
                    ushort token = _module.GetStringToken(str);
                    _code.WriteUInt16LE(token);
                }
                break;
            case BuiltInType.BuiltInConstant:
                EmitOpcode(Opcode.LoadImm);
                _code.WriteByte((byte)value.Type);
                _code.WriteByte((byte)value.AsBuiltInConstant()!.Value);
                break;
            case BuiltInType.Sigil:
                EmitOpcode(Opcode.LoadImm);
                _code.WriteByte((byte)value.Type);
                _code.WriteByte((byte)value.AsSigil()!.Value);
                break;
            case BuiltInType.Null:
                EmitOpcode(Opcode.LoadImmNull);
                break;
        }
    }

    private void EmitDialogueBlock(DialogueBlock dialogueBlock)
    {
        _code.WriteUInt16LE(checked((ushort)dialogueBlock.Parts.Length));
        foreach (DialogueBlockPart part in dialogueBlock.Parts)
        {
            EmitDialogueBlockPart(part);
        }
        EmitOpcode(Opcode.Return);
    }

    private void EmitDialogueBlockPart(DialogueBlockPart part)
    {
        switch (part)
        {
            case DialogueBlockPart.Markup { Text: var text }:
            {
                _code.WriteByte((byte)CompiledDialogueBlockPart.Kind.Markup);
                ushort token = _module.GetStringToken(text.ToString());
                _code.WriteUInt16LE(token);
                break;
            }
            case DialogueBlockPart.BlankLine:
            {
                _code.WriteByte((byte)CompiledDialogueBlockPart.Kind.BlankLine);
                break;
            }
            case DialogueBlockPart.CodeBlock { Statements: var statements }:
            {
                _code.WriteByte((byte)CompiledDialogueBlockPart.Kind.CodeBlock);
                int lengthOffset = _code.Position;
                _code.WriteUInt16LE(0);
                foreach (Statement statement in statements)
                {
                    EmitStatement(statement);
                }
                // The block runs as its own call frame while the text is being shown.
                EmitOpcode(Opcode.Return);

                int newPosition = _code.Position;
                _code.Position = lengthOffset;
                // The reader skips this many bytes after the length field itself.
                _code.WriteUInt16LE(checked((ushort)(newPosition - lengthOffset - sizeof(ushort))));
                _code.Position = newPosition;
                break;
            }
            default:
                throw ThrowHelper.UnexpectedValueOf<DialogueBlockPart>();
        }
    }
}
