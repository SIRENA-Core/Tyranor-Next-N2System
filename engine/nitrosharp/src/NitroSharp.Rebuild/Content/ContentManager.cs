using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Threading;
using NitroSharp.Utilities;
using Veldrid;
using ZeroLog;

namespace NitroSharp.Content;

internal readonly struct AssetRef<T> : IEquatable<AssetRef<T>>, IDisposable
    where T : class, IDisposable
{
    private readonly ContentManager _contentManager;

    public readonly string Path;
    public readonly FreeListHandle Handle;

    public AssetRef(ContentManager contentManager, string path, FreeListHandle handle)
    {
        _contentManager = contentManager;
        Path = path;
        Handle = handle;
    }

    public AssetRef<T> Clone()
    {
        _contentManager.IncrementRefCount(Path);
        return this;
    }

    public void Dispose()
    {
        _contentManager.ReleaseRef(this);
    }

    public bool Equals(AssetRef<T> other) => Handle.Equals(other.Handle);
    public override int GetHashCode() => Handle.GetHashCode();
    public override string ToString() => $"Asset '{Path}'";
}

internal sealed class ContentManager : IDisposable
{
    private static readonly Encoding s_defaultEncoding;

    private readonly TextureLoader? _textureLoader;
    private readonly Log _log;
    private readonly ConcurrentDictionary<string, byte> _warnedPaths;

    private readonly FreeList<CacheEntry> _cache;
    private readonly Dictionary<string, FreeListHandle> _strongHandles;
    private readonly ConcurrentQueue<PendingTexture> _pendingTextures;
    private volatile int _nbPending;

    private readonly record struct PendingTexture(
        string Path,
        FreeListHandle Handle,
        Stream Stream,
        bool Staging
    );

    private readonly VfsNode _root;
    private readonly Encoding _encoding;
    private readonly Func<MemoryMappedFile, Encoding, ArchiveFile?>[] _archiveLoadFuncs;

    [StructLayout(LayoutKind.Auto)]
    private struct CacheEntry
    {
        public uint RefCount;
        public TextureSizeU TextureSize;
        public IDisposable? Asset;
    }

    static ContentManager()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        s_defaultEncoding = Encoding.GetEncoding("shift-jis");
    }

    public ContentManager(
        string rootDirectory,
        TextureLoader? textureLoader,
        MountPoint[]? mountPoints,
        Encoding? encoding = null,
        NpaEncryptionScheme npaEncryption = NpaEncryptionScheme.None)
    {
        RootDirectory = rootDirectory;
        _textureLoader = textureLoader;
        _log = LogManager.GetLogger("Content");
        _warnedPaths = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
        _cache = new FreeList<CacheEntry>();
        _strongHandles = new Dictionary<string, FreeListHandle>();
        _pendingTextures = [];
        _encoding = encoding ?? s_defaultEncoding;
        _root = new VfsNode();
        _archiveLoadFuncs =
        [
            (mm, enc) => NpaFile.TryLoad(mm, enc, npaEncryption),
            AfsFile.TryLoad,
            Pk2File.TryLoad
        ];
        if (mountPoints is not null)
        {
            foreach (MountPoint mountPoint in mountPoints)
            {
                TryAddMount(mountPoint);
            }
        }
    }

    public string RootDirectory { get; }

    public Texture LoadTexture(string path, bool staging)
    {
        Stream stream = OpenStream(path);
        return _textureLoader?.LoadTexture(stream, staging)
            ?? throw new InvalidOperationException("No texture loader is configured.");
    }

    /// <summary>Uploads an image that is not part of the VFS, e.g. one embedded in a save.</summary>
    public Texture LoadTexture(Stream stream)
        => _textureLoader?.LoadTexture(stream, staging: false)
            ?? throw new InvalidOperationException("No texture loader is configured.");

    public T? TryGet<T>(AssetRef<T> assetRef) where T : class, IDisposable
        => _cache.Get(assetRef.Handle).Asset as T;

    public T Get<T>(AssetRef<T> assetRef)
        where T : class, IDisposable
    {
        if (_cache.Get(assetRef.Handle).Asset is not T loadedAsset)
        {
            throw new InvalidOperationException(
                $"BUG: asset '{assetRef.Path}' is missing from the cache."
            );
        }

        return loadedAsset;
    }

    // TODO: consider replacing with RequestAsset<T>
    public void IncrementRefCount(string path)
    {
        if (_strongHandles.TryGetValue(path, out FreeListHandle existing))
        {
            _cache.Get(existing).RefCount++;
        }
    }

    public TextureSizeU GetTextureSize(AssetRef<Texture> textureRef)
        => _cache.Get(textureRef.Handle).TextureSize;

    public AssetRef<Texture>? RequestTexture(string path, bool staging = false)
        => RequestTexture(path, out _, staging);

    private AssetRef<Texture>? RequestTexture(string path, out TextureSizeU size, bool staging = false)
    {
        if (_strongHandles.TryGetValue(path, out FreeListHandle existing))
        {
            ref CacheEntry cacheEntry = ref _cache.Get(existing);
            cacheEntry.RefCount++;
            size = cacheEntry.TextureSize;
            return new AssetRef<Texture>(this, path, existing);
        }

        if (_textureLoader is null)
        {
            size = TextureSizeU.Zero;
            return null;
        }

        Stream? stream = null;
        FreeListHandle handle;
        try
        {
            stream = OpenStream(path);
            size = _textureLoader.GetTextureSize(stream);
            handle = _cache.Insert(new CacheEntry
            {
                TextureSize = size,
                RefCount = 1
            });
            _strongHandles.Add(path, handle);
        }
        catch (Exception e)
        {
            stream?.Dispose();
            WarnOnce("texture:" + path, $"Failed to load texture '{path}': {e.GetBaseException().Message}");
            size = TextureSizeU.Zero;
            return null;
        }
        // Veldrid/Vulkan is not thread-safe and must only be used on the engine
        // thread. Queue the decode/upload and process it in ResolveAssets().
        Interlocked.Increment(ref _nbPending);
        _pendingTextures.Enqueue(new PendingTexture(path, handle, stream!, staging));
        return new AssetRef<Texture>(this, path, handle);
    }

    public void ReleaseRef<T>(AssetRef<T> assetRef)
        where T : class, IDisposable
    {
        if (!_strongHandles.TryGetValue(assetRef.Path, out FreeListHandle current) ||
            !current.Equals(assetRef.Handle))
        {
            return;
        }
        ref CacheEntry cacheEntry = ref _cache.Get(assetRef.Handle);
        if (--cacheEntry.RefCount == 0)
        {
            if (cacheEntry.Asset is T asset)
            {
                asset.Dispose();
            }
            _cache.Free(assetRef.Handle);
            _strongHandles.Remove(assetRef.Path);
        }
    }

    public bool ResolveAssets()
    {
        while (_pendingTextures.TryDequeue(out PendingTexture pending))
        {
            try
            {
                if (!_strongHandles.TryGetValue(pending.Path, out FreeListHandle currentHandle) ||
                    !currentHandle.Equals(pending.Handle))
                {
                    pending.Stream.Dispose();
                    continue;
                }

                Texture tex = _textureLoader!.LoadTexture(pending.Stream, pending.Staging);
                ref CacheEntry cacheEntry = ref _cache.Get(pending.Handle);
                cacheEntry.Asset = tex;
            }
            catch (Exception e)
            {
                pending.Stream.Dispose();
                WarnOnce("texture-decode:" + pending.Path,
                    $"Failed to decode texture '{pending.Path}': {e}");
                // Sprites created from this request already hold the reference.
                if (_textureLoader!.CreatePlaceholder(pending.Staging) is { } placeholder)
                {
                    _cache.Get(pending.Handle).Asset = placeholder;
                }
                else
                {
                    RemovePendingEntry(pending.Handle, pending.Path);
                }
            }
            finally
            {
                Interlocked.Decrement(ref _nbPending);
            }
        }

        return _nbPending == 0;
    }

    private void RemovePendingEntry(FreeListHandle handle, string path)
    {
        if (_strongHandles.TryGetValue(path, out FreeListHandle current) &&
            current.Equals(handle))
        {
            _strongHandles.Remove(path);
            _cache.Free(handle);
        }
    }

    public Stream? TryOpenStream(string path)
    {
        try
        {
            return OpenStream(path);
        }
        catch
        {
            return null;
        }
    }

    public IEnumerable<string> EnumerateFiles(string directory, string searchPattern = "*")
    {
        string normalizedDir = directory.Replace('\\', '/').Trim('/');
        string physicalDir = Path.Combine(RootDirectory, normalizedDir);
        if (Directory.Exists(physicalDir))
        {
            foreach (string file in Directory.EnumerateFiles(physicalDir, searchPattern, SearchOption.AllDirectories))
            {
                yield return Path.GetRelativePath(RootDirectory, file).Replace('\\', '/');
            }
        }

        VfsNode? node = FindNode(normalizedDir);
        if (node is not null)
        {
            foreach (string file in EnumerateNodeFiles(node, normalizedDir, searchPattern))
            {
                yield return file;
            }
        }
    }

    private VfsNode? FindNode(string directory)
    {
        VfsNode node = _root;
        if (string.IsNullOrEmpty(directory))
        {
            return node;
        }
        foreach (string part in directory.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (node.Children is null || !node.Children.TryGetValue(part.ToLowerInvariant(), out VfsNode? child))
            {
                return null;
            }
            node = child;
        }
        return node;
    }

    private static IEnumerable<string> EnumerateNodeFiles(VfsNode node, string prefix, string searchPattern)
    {
        var archives = new ArchiveFile[node.MountedArchives.Count];
        node.MountedArchives.AsSpan().CopyTo(archives);
        foreach (ArchiveFile archive in archives)
        {
            foreach (string entryPath in archive.EnumerateFiles())
            {
                if (!System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(
                        searchPattern, Path.GetFileName(entryPath), ignoreCase: true))
                {
                    continue;
                }
                yield return string.IsNullOrEmpty(prefix) ? entryPath : prefix + "/" + entryPath;
            }
        }
        if (node.Children is not null)
        {
            foreach ((string name, VfsNode child) in node.Children)
            {
                string childPrefix = string.IsNullOrEmpty(prefix) ? name : prefix + "/" + name;
                foreach (string file in EnumerateNodeFiles(child, childPrefix, searchPattern))
                {
                    yield return file;
                }
            }
        }
    }

    private void WarnOnce(string key, string message)
    {
        if (_warnedPaths.TryAdd(key, 0))
        {
            _log.Warn(message);
        }
    }

    /// <summary>Text after this character only distinguishes cache entries of one file.</summary>
    public const char VersionSeparator = '\u0001';

    private Stream OpenStream(string path)
    {
        int version = path.IndexOf(VersionSeparator);
        if (version >= 0) { path = path[..version]; }
        string fsPath = path;
        if (Path.GetDirectoryName(path) is { } dir && Path.GetFileName(path) is { } filename)
        {
            fsPath = Path.Combine(dir, filename.ToLowerInvariant());
        }
        string fullPath = Path.Combine(RootDirectory, fsPath);

        if (File.Exists(fullPath))
        {
            return File.OpenRead(fullPath);
        }

        (ArchiveFile, string)? archiveDetails = LocateFileInArchives(path);
        if (archiveDetails is null)
        {
            if (FindLooseFile(path) is { } loose) { return File.OpenRead(loose); }
            throw new FileNotFoundException("File not found in the VFS", path);
        }
        (ArchiveFile archive, string archivePath) = archiveDetails.Value;
        return archive.OpenStream(archivePath);
    }

    /// <summary>
    /// Finds a file outside the archives the way Windows would, ignoring case. Translated
    /// scripts are stored in another code page but keep the Shift-JIS bytes of the original
    /// file names, so the name those bytes spell is tried as well.
    /// </summary>
    private string? FindLooseFile(string path)
    {
        if (FindIgnoringCase(path) is { } found) { return found; }
        if (_encoding.CodePage == s_defaultEncoding.CodePage) { return null; }
        string original = s_defaultEncoding.GetString(_encoding.GetBytes(path));
        return original != path ? FindIgnoringCase(original) : null;
    }

    private string? FindIgnoringCase(string path)
    {
        string normalized = path.Replace('\\', '/');
        string directory = Path.Combine(RootDirectory, Path.GetDirectoryName(normalized) ?? "");
        string name = Path.GetFileName(normalized);
        if (name.Length == 0 || !Directory.Exists(directory)) { return null; }
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            if (Path.GetFileName(file.AsSpan()).Equals(name, StringComparison.OrdinalIgnoreCase)) { return file; }
        }
        return null;
    }

    private void TryAddMount(in MountPoint mountPoint)
    {
        VfsNode head = _root;
        string[] pathParts = mountPoint.MountName.ToLowerInvariant().Split("/");
        foreach (string part in pathParts)
        {
            head.Children ??= new Dictionary<string, VfsNode>();
            if (!head.Children.TryGetValue(part, out VfsNode? value))
            {
                value = new VfsNode();
                head.Children[part] = value;
            }
            head = value;
        }

        string fullPath = Path.Combine(RootDirectory, mountPoint.ArchiveName);
        if (File.Exists(fullPath))
        {
            var file = MemoryMappedFile.CreateFromFile(
                fullPath,
                FileMode.Open,
                mapName: null,
                capacity: 0,
                MemoryMappedFileAccess.Read
            );
            ArchiveFile? archive = _archiveLoadFuncs
                .Select(load => load(file, _encoding))
                .FirstOrDefault(archive => archive is not null);
            if (archive is null)
            {
                throw new FileLoadException("Archive format not recognized", fullPath);
            }
            if (mountPoint.FileNamesIni is { } fileNamesIni)
            {
                // Only AFSFile supports INI files
                ((AfsFile)archive).LoadFileNames(OpenStream(fileNamesIni));
            }
            head.MountedArchives.Add(archive);
        }
        else
        {
            // Only AFSFile supports sub-archives
            (ArchiveFile, string)? parentArchiveDetails = LocateFileInArchives(mountPoint.ArchiveName);
            if (parentArchiveDetails is null)
            {
                WarnOnce($"mount:{mountPoint.MountName}:{mountPoint.ArchiveName}",
                    $"Archive '{mountPoint.ArchiveName}' for mount '{mountPoint.MountName}' was not found");
                return;
            }
            (ArchiveFile parentArchive, string archivePath) = parentArchiveDetails.Value;
            var archive = AfsFile.Load((AfsFile) parentArchive, archivePath, _encoding);
            if (mountPoint.FileNamesIni is { } fileNamesIni)
            {
                archive.LoadFileNames(OpenStream(fileNamesIni));
            }
            head.MountedArchives.Add(archive);
        }
    }

    private (ArchiveFile archive, string path)? LocateFileInArchives(string path)
    {
        string[] pathParts = path.ToLowerInvariant().Split("/");
        VfsNode head = _root;

        // This way of browsing folders is not perfect because we can have two possible paths :
        // one through the Children and one through the MountedArchives.
        // If nobody does weird stuff with the archives, this shouldn't happen.
        int depth;
        for (depth = 0; depth < pathParts.Length - 1; depth++)
        {
            if (head.Children is not null &&
                head.Children.TryGetValue(pathParts[depth], out VfsNode? child))
            {
                head = child;
            }
            else
            {
                break;
            }
        }

        string archivePath = string.Join("/", pathParts, depth, pathParts.Length - depth);
        foreach (ArchiveFile archive in head.MountedArchives)
        {
            if (archive.Contains(archivePath))
            {
                return (archive, archivePath);
            }
        }

        return null;
    }

    public void Dispose()
    {
        ResolveAssets();
        while (_pendingTextures.TryDequeue(out PendingTexture pending))
        {
            pending.Stream.Dispose();
            Interlocked.Decrement(ref _nbPending);
        }
        foreach ((_, FreeListHandle handle) in _strongHandles)
        {
            _cache.Get(handle).Asset?.Dispose();
        }
        _strongHandles.Clear();
        _textureLoader?.Dispose();
        _root.Dispose();
    }
}
