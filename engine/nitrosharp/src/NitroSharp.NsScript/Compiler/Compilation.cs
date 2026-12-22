using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using JetBrains.Annotations;
using NitroSharp.NsScript.Syntax;
using NitroSharp.NsScript.Utilities;

namespace NitroSharp.NsScript.Compiler;

public class Compilation
{
    private readonly Encoding? _sourceTextEncoding;
    protected readonly Dictionary<ResolvedPath, SyntaxTree> _syntaxTrees;
    private readonly Dictionary<SyntaxTree, SourceModuleSymbol> _sourceModuleSymbols;
    private readonly DiagnosticBuilder _referenceResolveDiagnostics = new();

    public Compilation(string rootSourceDirectory, Encoding? sourceTextEncoding = null)
        : this(new DefaultSourceReferenceResolver(rootSourceDirectory), sourceTextEncoding)
    {
    }

    public Compilation(SourceReferenceResolver sourceReferenceResolver, Encoding? sourceTextEncoding = null)
        : this(sourceReferenceResolver, sourceTextEncoding, new(), new())
    {
    }

    protected Compilation(Compilation source)
        : this(source.SourceReferenceResolver, source._sourceTextEncoding,
            source._syntaxTrees, source._sourceModuleSymbols)
    {
    }

    private Compilation(
        SourceReferenceResolver sourceReferenceResolver,
        Encoding? sourceTextEncoding,
        Dictionary<ResolvedPath, SyntaxTree> syntaxTrees,
        Dictionary<SyntaxTree, SourceModuleSymbol> sourceModuleSymbols)
    {
        SourceReferenceResolver = sourceReferenceResolver;
        _sourceTextEncoding = sourceTextEncoding;
        _syntaxTrees = syntaxTrees;
        _sourceModuleSymbols = sourceModuleSymbols;
    }

    public ResolvedPath SourceDirectory => SourceReferenceResolver.RootDirectory;
    public SourceReferenceResolver SourceReferenceResolver { get; }
    public virtual ImmutableArray<Diagnostic> Diagnostics => [];

    [MustUseReturnValue]
    public virtual EmittedCompilation Emit(
        ReadOnlySpan<SourceModuleSymbol> roots,
        string outputDirectory,
        string globalsFileName)
    {
        FileStream globalsStream = File.Create(Path.Combine(outputDirectory, globalsFileName));
        return Emit(roots, name => CreateModuleFile(outputDirectory, name), globalsStream);
    }

    public static Stream CreateModuleFile(string outputDirectory, string moduleName)
    {
        string? subDir = Path.GetDirectoryName(moduleName);
        if (!string.IsNullOrEmpty(subDir))
        {
            Directory.CreateDirectory(Path.Combine(outputDirectory, subDir));
        }
        return File.Create(Path.Combine(outputDirectory, Path.ChangeExtension(moduleName, "nsx")));
    }

    [MustUseReturnValue]
    public virtual EmittedCompilation EmitDiagnostics(ReadOnlySpan<SourceModuleSymbol> roots)
    {
        return Emit(roots, _ => Stream.Null, Stream.Null);
    }

    [MustUseReturnValue]
    private EmittedCompilation Emit(
        ReadOnlySpan<SourceModuleSymbol> roots,
        Func<string, Stream> outputStreamFactory,
        Stream globalsOutputStream)
    {
        var session = new CompilationSession(this);
        ImmutableArray<Diagnostic> diagnostics = session.Compile(roots, outputStreamFactory);
        using (globalsOutputStream)
        {
            session.WriteGlobals(globalsOutputStream);
        }
        return new EmittedCompilation(this, diagnostics);
    }

    internal IEnumerable<ResolvedPath> ParsedFiles => _syntaxTrees.Keys;

    /// <summary>Adds reference errors and the parse errors of files not reported yet.</summary>
    internal void CollectDiagnostics(DiagnosticBuilder target, HashSet<ResolvedPath> reported)
    {
        target.MergeFrom(_referenceResolveDiagnostics);
        foreach ((ResolvedPath path, SyntaxTree tree) in _syntaxTrees)
        {
            if (reported.Add(path))
            {
                target.MergeFrom(tree.DiagnosticBuilder);
            }
        }
    }

    /// <summary>Releases every parsed file not in <paramref name="keep"/>.</summary>
    internal void Forget(HashSet<ResolvedPath> keep)
    {
        foreach (ResolvedPath path in _syntaxTrees.Keys.Where(x => !keep.Contains(x)).ToArray())
        {
            _sourceModuleSymbols.Remove(_syntaxTrees[path]);
            _syntaxTrees.Remove(path);
        }
    }

    /// <exception cref="FileNotFoundException"></exception>
    public SyntaxTree GetSyntaxTree(string relativePath)
    {
        ResolvedPath resolvedPath = SourceReferenceResolver.ResolvePath(relativePath);
        return GetSyntaxTree(resolvedPath);
    }

    protected virtual SyntaxTree GetSyntaxTree(ResolvedPath resolvedPath)
    {
        if (_syntaxTrees.TryGetValue(resolvedPath, out SyntaxTree? syntaxTree))
        {
            return syntaxTree;
        }

        SourceText sourceText = SourceReferenceResolver.ReadText(resolvedPath, _sourceTextEncoding);
        syntaxTree = SyntaxTree.ParseText(sourceText);
        _syntaxTrees[resolvedPath] = syntaxTree;
        return syntaxTree;
    }

    /// <exception cref="FileNotFoundException" />
    public SourceModuleSymbol GetSourceModule(ResolvedPath resolvedPath)
    {
        SyntaxTree tree = GetSyntaxTree(resolvedPath);
        return GetModuleSymbol(tree);
    }

    /// <exception cref="FileNotFoundException" />
    public SourceModuleSymbol GetSourceModule(string relativePath)
    {
        SyntaxTree tree = GetSyntaxTree(relativePath);
        return GetModuleSymbol(tree);
    }

    public SourceModuleSymbol? TryGetSourceModule(string relativePath)
    {
        if (SourceReferenceResolver.TryResolvePath(relativePath) is not { } resolvedPath)
        {
            return null;
        }

        SyntaxTree tree = GetSyntaxTree(resolvedPath);
        return GetModuleSymbol(tree);
    }

    internal FunctionSymbol? FindFunctionInCompilation(string name)
    {
        foreach (SourceModuleSymbol module in _sourceModuleSymbols.Values)
        {
            FunctionSymbol? function = module.LookupFunction(name);
            if (function is not null)
            {
                return function;
            }
        }
        return null;
    }

    private SourceModuleSymbol GetModuleSymbol(SyntaxTree syntaxTree)
    {
        if (!_sourceModuleSymbols.TryGetValue(syntaxTree, out SourceModuleSymbol? symbol))
        {
            symbol = CreateModuleSymbol(syntaxTree);
            _sourceModuleSymbols[syntaxTree] = symbol;
        }

        return symbol;
    }

    private SourceModuleSymbol CreateModuleSymbol(SyntaxTree syntaxTree)
    {
        if (syntaxTree.Root is SourceFileRoot { FileReferences.Length: 0 })
        {
            return new SourceModuleSymbol(this, [syntaxTree]);
        }

        var trees = ImmutableArray.CreateBuilder<SyntaxTree>(4);
        trees.Add(syntaxTree);
        CollectReferences(syntaxTree, trees);
        return new SourceModuleSymbol(this, trees.ToImmutable());
    }

    private void CollectReferences(SyntaxTree syntaxTree, ImmutableArray<SyntaxTree>.Builder results)
    {
        var root = (SourceFileRoot)syntaxTree.Root;
        foreach (Spanned<string> include in root.FileReferences)
        {
            try
            {
                SyntaxTree tree = GetSyntaxTree(include.Value);
                results.Add(tree);
                CollectReferences(tree, results);
            }
            catch (FileNotFoundException)
            {
                var location = new SourceLocation(syntaxTree.SourceText, include.Span);
                _referenceResolveDiagnostics
                    .Add(Diagnostic.Create(location, DiagnosticId.ExternalModuleNotFound, include.Value));
            }
        }
    }
}

public sealed class EmittedCompilation : Compilation
{
    internal EmittedCompilation(Compilation source, ImmutableArray<Diagnostic> diagnostics)
        : base(source)
    {
        Diagnostics = diagnostics;
    }

    public override ImmutableArray<Diagnostic> Diagnostics { get; }

    protected override SyntaxTree GetSyntaxTree(ResolvedPath resolvedPath)
        => _syntaxTrees[resolvedPath];

    public override EmittedCompilation Emit(
        ReadOnlySpan<SourceModuleSymbol> roots, string outputDirectory, string globalsFileName)
    {
        throw new InvalidOperationException();
    }

    public override EmittedCompilation EmitDiagnostics(ReadOnlySpan<SourceModuleSymbol> roots)
    {
        throw new InvalidOperationException();
    }
}
