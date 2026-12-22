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
