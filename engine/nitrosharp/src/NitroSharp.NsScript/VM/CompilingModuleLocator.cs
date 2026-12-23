using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NitroSharp.NsScript.Compiler;

namespace NitroSharp.NsScript.VM;

/// <summary>
/// Serves the modules compiled at startup from disk and compiles any other one the first time
/// it is asked for, into memory. Only <see cref="Compile"/> touches the compiler, under a lock,
/// so it may run on a worker thread.
/// </summary>
public sealed class CompilingModuleLocator : NsxModuleLocator, IDisposable
{
    private readonly string _bytecodeDirectory;
    private readonly NsxModuleLocator _sources;
    private readonly CompilationSession _session;
    private readonly ConcurrentDictionary<string, byte[]> _compiled = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private byte[]? _globals;

    /// <param name="session">Already holds the startup modules written to the bytecode directory.</param>
    public CompilingModuleLocator(
        CompilationSession session,
        string bytecodeDirectory,
        string sourceDirectory,
        Encoding? sourceEncoding,
        Func<string, Stream?>? sourceFallback = null)
    {
        _session = session;
        _session.Keep();
        _bytecodeDirectory = bytecodeDirectory;
        _sources = new FileSystemNsxModuleLocator(bytecodeDirectory, sourceDirectory, sourceEncoding, sourceFallback);
    }

    /// <summary>When set, <see cref="TryPrepare"/> compiles on a worker thread instead of blocking.</summary>
    public bool Background { get; set; }

    /// <summary>Receives the diagnostics of modules compiled on demand. May be called from a worker.</summary>
    public Action<Diagnostic>? DiagnosticReported { get; set; }

    private string DiskPath(string name) => Path.Combine(_bytecodeDirectory, name) + ".nsx";

    private bool IsReady(string name) => _compiled.ContainsKey(name) || File.Exists(DiskPath(name));

    public override Stream OpenModule(string name)
    {
        // Scripts spell file names in any case; modules are kept under the real one.
        name = ResolveModule(name) ?? name;
        if (!_compiled.TryGetValue(name, out byte[]? bytes))
        {
            if (File.Exists(DiskPath(name)))
            {
                // Modules keep their stream open; hundreds of file handles would not do.
                bytes = File.ReadAllBytes(DiskPath(name));
            }
            else
            {
                Compile(name);
                bytes = _compiled[name];
            }
        }
        return new MemoryStream(bytes, writable: false);
    }

    public override string? ResolveModule(string scriptPath)
    {
        string path = scriptPath.Replace('\\', '/').Trim().TrimStart('/');
        if (path.Length == 0) { return null; }
        if (!path.EndsWith(".nss", StringComparison.OrdinalIgnoreCase)) { path += ".nss"; }
        SourceReferenceResolver resolver = _session.Compilation.SourceReferenceResolver;
        if (resolver.TryResolvePath(path) is not { } resolved) { return null; }
        return Path.ChangeExtension(resolved.RelativeTo(resolver.RootDirectory).Value, null);
    }

    public override bool TryPrepare(string name)
    {
        if (!Background) { return true; }
        if (_pending.TryGetValue(name, out Task? task))
        {
            if (!task.IsCompleted) { return false; }
            // A failed compilation is repeated by OpenModule, which reports why.
            _pending.Remove(name);
            return true;
        }
        if (IsReady(name) || ResolveModule(name) is null) { return true; }
        _pending[name] = Task.Run(() => Compile(name));
        return false;
    }

    public override Stream? TakeGlobalsUpdate()
        => Interlocked.Exchange(ref _globals, null) is { } globals
            ? new MemoryStream(globals, writable: false)
            : null;

    protected internal override SourceText LoadSourceText(string moduleName) => _sources.LoadSourceText(moduleName);

    private void Compile(string name)
    {
        lock (_gate)
        {
            if (_compiled.ContainsKey(name)) { return; }
            var outputs = new Dictionary<string, MemoryStream>(StringComparer.OrdinalIgnoreCase);
            var complete = new List<string>();
            try
            {
                SourceModuleSymbol module = _session.Compilation.GetSourceModule(name + ".nss");
                foreach (Diagnostic diagnostic in _session.Compile(
                    [module], x => outputs[x] = new MemoryStream(), complete.Add))
                {
                    DiagnosticReported?.Invoke(diagnostic);
                }
            }
            finally
            {
                // The names must be known before a module using them can be picked up.
                var globals = new MemoryStream();
                _session.WriteGlobals(globals);
                Interlocked.Exchange(ref _globals, globals.ToArray());
                foreach (string compiled in complete) { _compiled[compiled] = outputs[compiled].ToArray(); }
                _session.Trim();
            }
        }
    }

    public void Dispose()
    {
        try { Task.WaitAll(_pending.Values.ToArray()); }
        catch (AggregateException) { /* reported when the module is requested */ }
        _pending.Clear();
    }
}
