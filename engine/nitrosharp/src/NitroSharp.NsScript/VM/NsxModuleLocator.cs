using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NitroSharp.NsScript.VM;

public readonly struct SourceMappingScope(NsxModuleLocator moduleLocator) : IDisposable
{
    private readonly Dictionary<string, SourceText> _sourceTexts = new();

    public SourceText GetSourceText(string moduleName)
    {
        if (!_sourceTexts.TryGetValue(moduleName, out SourceText? sourceText))
        {
            _sourceTexts[moduleName] = sourceText = moduleLocator.LoadSourceText(moduleName);
        }

        return sourceText;
    }

    public void Dispose()
    {
    }
}

public abstract class NsxModuleLocator
{
    /// <param name="name">Name without extension.</param>
    public abstract Stream OpenModule(string name);

    protected internal abstract SourceText LoadSourceText(string moduleName);
    public SourceMappingScope BeginSourceMapping() => new(this);

    /// <summary>Maps a script path such as "nss/dir/x.nss" to a module name, or null if there is none.</summary>
    public virtual string? ResolveModule(string scriptPath) => null;

    /// <summary>False while the module is still being compiled; ask again later.</summary>
    public virtual bool TryPrepare(string name) => true;

    /// <summary>The global names table, if compiling added to it since the last call.</summary>
    public virtual Stream? TakeGlobalsUpdate() => null;
}

public sealed class FileSystemNsxModuleLocator : NsxModuleLocator
{
    private readonly string _bytecodeDirectory;
    private readonly string _sourceDirectory;
    private readonly Encoding? _sourceEncoding;
    private readonly Func<string, Stream?>? _sourceFallback;

    public FileSystemNsxModuleLocator(string bytecodeDirectory, string sourceDirectory)
        : this(bytecodeDirectory, sourceDirectory, null, null)
    {
    }

    public FileSystemNsxModuleLocator(
        string bytecodeDirectory,
        string sourceDirectory,
        Encoding? sourceEncoding,
        Func<string, Stream?>? sourceFallback = null)
    {
        _bytecodeDirectory = bytecodeDirectory;
        _sourceDirectory = sourceDirectory;
        _sourceEncoding = sourceEncoding;
        _sourceFallback = sourceFallback;
    }

    // The source directory's name is the prefix scripts put in front of module paths.
    public override string? ResolveModule(string scriptPath)
    {
        string path = scriptPath.Replace('\\', '/').Trim().TrimStart('/');
        string prefix = Path.GetFileName(Path.TrimEndingDirectorySeparator(_sourceDirectory)) + "/";
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { path = path[prefix.Length..]; }
        if (path.EndsWith(".nss", StringComparison.OrdinalIgnoreCase)) { path = path[..^4]; }
        return path.Length > 0 && !path.Contains("..", StringComparison.Ordinal)
            && File.Exists(Path.Combine(_bytecodeDirectory, path) + ".nsx")
            ? path
            : null;
    }

    public override Stream OpenModule(string name)
    {
        string path = Path.Combine(_bytecodeDirectory, name) + ".nsx";
        return File.OpenRead(path);
    }

    protected internal override SourceText LoadSourceText(string moduleName)
    {
        string path = Path.Combine(_sourceDirectory, moduleName) + ".nss";
        if (File.Exists(path))
        {
            return SourceText.From(File.ReadAllText(path));
        }
        if (_sourceFallback is not null &&
            _sourceFallback(moduleName.Replace('\\', '/') + ".nss") is { } stream)
        {
            using (stream)
            {
                return SourceText.From(stream, new ResolvedPath(path), _sourceEncoding);
            }
        }
        throw new FileNotFoundException($"File not found: '{path}'", path);
    }
}
