using System.Collections.Concurrent;
using CL.WebLogic.Configuration.Services;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Maps a request path to a file inside the assets folder of the request's theme, or of the first parent theme
/// that has it (<see cref="WebActiveTheme"/>), refusing anything that
/// could escape it: traversal segments, rooted or drive paths, backslashes, alternate data
/// streams, dotfiles, symbolic links and extensions outside the allowlist. Results (including
/// misses) are reused for <see cref="RecheckInterval"/>, and small files are kept in memory, so a
/// busy page does not stat and open every asset on every request. A path must match the file's name exactly, letter
/// case included, on every platform: on Windows and macOS a different casing is refused as it is on Linux, so each
/// casing of a URL cannot get its own cache entries and compression.
/// </summary>
public sealed class ThemeAssetResolver : IWebThemeCache
{
    /// <summary>How long a resolution (and cached content) is trusted before the file is checked again.</summary>
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Files up to this size are served from memory, and precompressed when they are text. Large enough for a UI kit's
    /// one stylesheet and one script.
    /// </summary>
    public const int MaxCachedFileBytes = 2 * 1024 * 1024;

    /// <summary>Most bytes of file content kept in memory at once (older entries are dropped to make room).</summary>
    public const long MaxCachedBytes = 64L * 1024 * 1024;

    private const int MaxEntries = 2048;
    private static readonly bool CaseInsensitiveFileSystem = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    private static readonly EnumerationOptions ExactNameOptions = new()
    {
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseInsensitive,
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false
    };
    private static readonly StringComparison PathComparison = ThemePaths.Comparison;

    private readonly ConcurrentDictionary<string, Resolution> _resolutions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Content> _contents = new(StringComparer.Ordinal);
    private readonly WebActiveTheme _theme;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;
    private long _cachedBytes;

    /// <summary>Creates a resolver for one fixed theme folder (and its parents).</summary>
    public ThemeAssetResolver(IWebThemeRoot root, WebLogicConfigHolder config, TimeProvider? time = null)
        : this(new WebActiveTheme(root, new WebThemeChain(config, time), []), config, time)
    {
    }

    /// <summary>Creates the resolver for the request's theme.</summary>
    public ThemeAssetResolver(WebActiveTheme theme, WebLogicConfigHolder config, TimeProvider? time)
    {
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The request's theme (its folders), for caches of what <see cref="TryResolve"/> found.</summary>
    internal string CurrentKey => _theme.Current.Key;

    /// <summary>True when the request uses the configured theme, not one a selector or preview picked.</summary>
    internal bool IsConfiguredTheme => string.Equals(_theme.Current.Key, _theme.Configured.Key, StringComparison.Ordinal);

    /// <summary>Resolves <paramref name="relativePath"/> (the part after the assets URL prefix) to an existing file.</summary>
    public bool TryResolve(string? relativePath, out FileInfo file)
    {
        file = null!;
        if (!IsSafeRelativePath(relativePath))
            return false;

        var layers = _theme.Current;
        var key = layers.Key + "\n" + relativePath;
        var now = _time.GetTimestamp();
        if (_resolutions.TryGetValue(key, out var cached) && _time.GetElapsedTime(cached.CheckedAt, now) < RecheckInterval)
        {
            file = cached.File!;
            return cached.File is not null;
        }

        var resolved = layers.Roots.Select(root => Resolve(root, relativePath!)).FirstOrDefault(f => f is not null);
        if (_resolutions.Count >= MaxEntries)
            TrimResolutions(now);
        _resolutions[key] = new Resolution(resolved, now);
        file = resolved!;
        return resolved is not null;
    }

    /// <summary>
    /// Drops the cached resolutions and file content, so the next request reads the files again (after a theme sync).
    /// </summary>
    public void Invalidate()
    {
        _resolutions.Clear();
        // One by one, so the byte count stays right while requests are storing.
        foreach (var key in _contents.Keys)
        {
            if (_contents.TryRemove(key, out var removed))
                Interlocked.Add(ref _cachedBytes, -removed.Bytes.Length);
        }
    }

    /// <summary>
    /// The bytes of <paramref name="file"/> when it is small enough to keep in memory (re-read when
    /// its timestamp or length changes); null for larger files, which are streamed.
    /// </summary>
    public byte[]? GetSmallFileContent(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length > MaxCachedFileBytes)
            return null;
        if (_contents.TryGetValue(file.FullName, out var cached) && cached.LastWriteUtc == file.LastWriteTimeUtc && cached.SourceLength == file.Length)
            return cached.Bytes;

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(file.FullName);
        }
        catch (IOException)
        {
            return null;
        }
        // The count is approximate under races, which is fine for a memory bound.
        var replaced = _contents.TryGetValue(file.FullName, out var old) ? old.Bytes.Length : 0;
        if (_contents.Count >= MaxEntries || Interlocked.Read(ref _cachedBytes) - replaced + bytes.Length > ByteLimit)
            MakeRoom(bytes.Length - replaced);
        Store(file.FullName, new Content(bytes, file.LastWriteTimeUtc, file.Length));
        return bytes;
    }

    /// <summary>
    /// The <paramref name="encoding"/> (<c>br</c> or <c>gzip</c>) form of a small, compressible file (CSS, JavaScript, SVG,
    /// JSON, text…), compressed once (Brotli quality 5, GZip optimal: fast enough to do on demand) and kept with the file's
    /// bytes (inside <see cref="MaxCachedBytes"/>).
    /// Null when the file is large, not compressible, or does not get at least 10% smaller.
    /// </summary>
    public byte[]? GetCompressedContent(FileInfo file, string encoding)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (encoding is not ("br" or "gzip") || !Compressible.Contains(file.Extension))
            return null;
        var key = file.FullName + "\n" + encoding;
        if (_contents.TryGetValue(key, out var cached) && cached.LastWriteUtc == file.LastWriteTimeUtc && cached.SourceLength == file.Length)
            return cached.Bytes.Length == 0 ? null : cached.Bytes;
        if (GetSmallFileContent(file) is not { } source || Interlocked.Read(ref _cachedBytes) + source.Length / 2 > ByteLimit)
            return null;

        using var output = new MemoryStream();
        using (Stream compressor = encoding == "br"
            ? new System.IO.Compression.BrotliStream(output, BrotliOptions, leaveOpen: true)
            : new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            compressor.Write(source);
        var compressed = output.Length < source.Length * 0.9 ? output.ToArray() : [];
        var replaced = _contents.TryGetValue(key, out var old) ? old.Bytes.Length : 0;
        if (Interlocked.Read(ref _cachedBytes) - replaced + compressed.Length > ByteLimit)
            return null; // no room to keep it: serve uncompressed rather than compress on every request
        Store(key, new Content(compressed, file.LastWriteTimeUtc, file.Length));
        return compressed.Length == 0 ? null : compressed;
    }

    private static readonly System.IO.Compression.BrotliCompressionOptions BrotliOptions = new() { Quality = 5 };

    private static readonly HashSet<string> Compressible = new(StringComparer.OrdinalIgnoreCase)
    {
        ".css", ".js", ".mjs", ".map", ".svg", ".json", ".txt", ".xml", ".html", ".htm", ".wasm", ".ico", ".webmanifest"
    };

    /// <summary>The byte bound in use (<see cref="MaxCachedBytes"/>; lower in tests).</summary>
    internal long ByteLimit { get; init; } = MaxCachedBytes;

    /// <summary>Bytes of file content currently held in memory.</summary>
    public long CachedBytes => Interlocked.Read(ref _cachedBytes);

    private FileInfo? Resolve(string themeRoot, string relativePath)
    {
        var theme = _config.Current.Theme;
        var assetsRoot = Path.GetFullPath(Path.Combine(themeRoot, theme.AssetsFolder));
        var assetsRootWithSeparator = assetsRoot.EndsWith(Path.DirectorySeparatorChar) ? assetsRoot : assetsRoot + Path.DirectorySeparatorChar;

        var fullPath = Path.GetFullPath(Path.Combine(assetsRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!fullPath.StartsWith(assetsRootWithSeparator, PathComparison))
            return null;

        var extension = Path.GetExtension(fullPath);
        if (string.IsNullOrEmpty(extension) || !theme.AllowedAssetExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            return null;

        var candidate = new FileInfo(fullPath);
        if (!candidate.Exists || !HasExactCase(assetsRoot, relativePath) || ThemeLinks.AnyBelow(themeRoot, candidate))
            return null;
        return candidate;
    }

    // Each segment must be the real name on disk, letter case included (a no-op where the file system already
    // compares exactly). Also refuses Windows short (8.3) names, whose real name differs.
    private static bool HasExactCase(string assetsRoot, string relativePath)
    {
        if (!CaseInsensitiveFileSystem)
            return true;
        var folder = assetsRoot;
        try
        {
            foreach (var segment in relativePath.Split('/'))
            {
                if (!Directory.EnumerateFileSystemEntries(folder, segment, ExactNameOptions)
                        .Any(entry => string.Equals(Path.GetFileName(entry), segment, StringComparison.Ordinal)))
                    return false;
                folder = Path.Combine(folder, segment);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Stores an entry and keeps the byte count in step with what it replaced.
    private void Store(string key, Content content)
    {
        var replaced = 0;
        _contents.AddOrUpdate(key, content, (_, old) =>
        {
            replaced = old.Bytes.Length;
            return content;
        });
        Interlocked.Add(ref _cachedBytes, content.Bytes.Length - replaced);
    }

    // Drops entries until the new one fits with an eighth of the budget to spare, instead of emptying the whole cache.
    private void MakeRoom(long incoming)
    {
        var targetBytes = ByteLimit - incoming - ByteLimit / 8;
        var targetCount = MaxEntries * 3 / 4;
        foreach (var key in _contents.Keys)
        {
            if (_contents.Count <= targetCount && Interlocked.Read(ref _cachedBytes) <= targetBytes)
                return;
            if (_contents.TryRemove(key, out var removed))
                Interlocked.Add(ref _cachedBytes, -removed.Bytes.Length);
        }
    }

    // Drops resolutions past their recheck time first, then arbitrary ones, down to three quarters of the bound.
    private void TrimResolutions(long now)
    {
        foreach (var (key, resolution) in _resolutions)
        {
            if (_time.GetElapsedTime(resolution.CheckedAt, now) >= RecheckInterval)
                _resolutions.TryRemove(key, out _);
        }
        foreach (var key in _resolutions.Keys)
        {
            if (_resolutions.Count <= MaxEntries * 3 / 4)
                return;
            _resolutions.TryRemove(key, out _);
        }
    }

    /// <summary>Syntactic checks done before touching the file system.</summary>
    internal static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512)
            return false;

        if (path.Contains('\\') || path.Contains(':') || path.StartsWith('/'))
            return false;

        foreach (var c in path)
        {
            if (char.IsControl(c))
                return false;
        }

        foreach (var segment in path.Split('/'))
        {
            // Empty (//), current/parent (., ..) and dot-prefixed (.git, .env) segments are refused.
            if (segment.Length == 0 || segment[0] == '.' || segment.EndsWith('.') || segment.EndsWith(' '))
                return false;
        }

        return true;
    }

    private sealed record Resolution(FileInfo? File, long CheckedAt);

    private sealed record Content(byte[] Bytes, DateTime LastWriteUtc, long SourceLength);
}
