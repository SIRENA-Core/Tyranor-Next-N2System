using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using NitroSharp.NsScript.Utilities;

namespace NitroSharp.NsScript.Compiler;

/// <summary>
/// The state of one compilation that later modules can be added to. Global variable and flag
/// tokens only grow, so bytecode emitted earlier stays valid.
/// </summary>
public sealed class CompilationSession
{
    private readonly Compilation _compilation;
    private readonly EmitContext _context;
    private readonly HashSet<ResolvedPath> _compiled = new();
    private readonly HashSet<ResolvedPath> _reported = new();
    private HashSet<ResolvedPath>? _keptTrees;
    private HashSet<ResolvedPath>? _keptBuilders;

    public CompilationSession(Compilation compilation)
    {
        _compilation = compilation;
        _context = new EmitContext(compilation);
    }

    public Compilation Compilation => _compilation;

    /// <summary>
    /// Compiles the modules and everything they refer to that has not been compiled yet.
    /// </summary>
    /// <param name="createOutput">Given a module name, the stream its bytecode goes to.</param>
    /// <param name="emitted">Called once the module's stream has been written completely.</param>
    /// <returns>The diagnostics of this run.</returns>
    public ImmutableArray<Diagnostic> Compile(
        ReadOnlySpan<SourceModuleSymbol> roots,
        Func<string, Stream> createOutput,
        Action<string>? emitted = null)
    {
        _context.DiagnosticBuilder = new DiagnosticBuilder();
        foreach (SourceModuleSymbol module in roots)
        {
            Emit(_context.GetNsxModuleBuilder(module.RootSourceFile));
        }

        bool compiledAny;
        do
        {
            compiledAny = false;
            foreach (NsxModuleBuilder builder in _context.NsxModuleBuilders.Values.ToArray())
            {
                compiledAny |= Emit(builder);
            }
        } while (compiledAny);

        DiagnosticBuilder diagnostics = _context.DiagnosticBuilder;
        _compilation.CollectDiagnostics(diagnostics, _reported);
        return diagnostics.ToImmutable();

        bool Emit(NsxModuleBuilder builder)
        {
            if (_compiled.Contains(builder.SourceFile.FilePath)) { return false; }
            using (Stream output = createOutput(builder.SourceFile.Name))
            {
                builder.Emit(output);
            }
            _compiled.Add(builder.SourceFile.FilePath);
            emitted?.Invoke(builder.SourceFile.Name);
            return true;
        }
    }

    /// <summary>Everything loaded so far stays loaded; <see cref="Trim"/> drops the rest.</summary>
    public void Keep()
    {
        _keptTrees = _compilation.ParsedFiles.ToHashSet();
        _keptBuilders = _context.NsxModuleBuilders.Keys.ToHashSet();
    }

    /// <summary>
    /// Releases the syntax trees of modules compiled after <see cref="Keep"/>. Hundreds of
    /// story scripts would otherwise accumulate in memory.
    /// </summary>
    public void Trim()
    {
        if (_keptTrees is null || _keptBuilders is null) { return; }
        foreach (ResolvedPath path in _context.NsxModuleBuilders.Keys.Where(x => !_keptBuilders.Contains(x)).ToArray())
        {
            _context.NsxModuleBuilders.Remove(path);
        }
        _compilation.Forget(_keptTrees);
    }

    public void WriteGlobals(Stream output)
    {
        using var nameHeapBuffer = PooledBuffer<byte>.Allocate(32 * 1024);
        var nameWriter = new BufferWriter(nameHeapBuffer);
        (BufferSlice<byte> varOffsets, BufferSlice<byte> sysVarList) = appendGlobals(
            _context.Variables,
            _context.SystemVariables,
            ref nameWriter
        );
        (BufferSlice<byte> flagOffsets, BufferSlice<byte> sysFlagList) = appendGlobals(
            _context.Flags,
            _context.SystemFlags,
            ref nameWriter
        );

        output.Write(varOffsets.AsSpan());
        output.Write(sysVarList.AsSpan());
        output.Write(flagOffsets.AsSpan());
        output.Write(sysFlagList.AsSpan());
        output.Write(nameWriter.Written);

        varOffsets.Buffer.Dispose();
        sysVarList.Buffer.Dispose();
        flagOffsets.Buffer.Dispose();
        sysFlagList.Buffer.Dispose();

        static (BufferSlice<byte> offsets, BufferSlice<byte> sysList) appendGlobals(
            TokenMap<string> globals,
            List<string> systemGlobals,
            ref BufferWriter nameWriter)
        {
            int offsetTableSize = globals.Count * 4 + 2;
            var offsetTableBuffer = PooledBuffer<byte>.Allocate(offsetTableSize);
            var offsetWriter = new BufferWriter(offsetTableBuffer);
            offsetWriter.WriteUInt16LE((ushort)globals.Count);

            int sysListSize = systemGlobals.Count * 2 + 4;
            var sysListBuffer = PooledBuffer<byte>.Allocate(sysListSize);
            var sysListWriter = new BufferWriter(sysListBuffer);
            sysListWriter.WriteUInt16LE((ushort)systemGlobals.Count);

            ReadOnlySpan<string> globalsSpan = globals.AsSpan();
            for (int i = 0; i < globalsSpan.Length; i++)
            {
                string name = globalsSpan[i];
                offsetWriter.WriteInt32LE(nameWriter.Position);
                if (name.StartsWith("SYSTEM"))
                {
                    sysListWriter.WriteUInt16LE((ushort)i);
                }
                nameWriter.WriteLengthPrefixedUtf8String(name);
            }

            var offsets = new BufferSlice<byte>(offsetTableBuffer, offsetWriter.Position);
            var sysList = new BufferSlice<byte>(sysListBuffer, sysListWriter.Position);
            return (offsets, sysList);
        }
    }
}
