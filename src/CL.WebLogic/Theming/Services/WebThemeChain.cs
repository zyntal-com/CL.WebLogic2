using System.Collections.Concurrent;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Resolves a theme folder into its <see cref="WebThemeLayers"/> by following <c>theme.json</c> <c>parent</c>
/// entries to sibling folders (<see cref="WebThemeLayerLoader"/>). Results are reused for <c>Theme.TemplateChangeCheckSeconds</c>, then
/// rebuilt when a <c>theme.json</c> changed.
/// </summary>
public sealed class WebThemeChain : IWebThemeCache
{
    private readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.Ordinal);
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;

    /// <summary>Creates the resolver.</summary>
    public WebThemeChain(WebLogicConfigHolder config, TimeProvider? time = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The layers of the theme in <paramref name="themeFolder"/>.</summary>
    /// <exception cref="InvalidDataException">The chain is not valid.</exception>
    public WebThemeLayers Resolve(string themeFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themeFolder);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(themeFolder));
        var now = _time.GetUtcNow();
        var checkSeconds = _config.Current.Theme.TemplateChangeCheckSeconds;
        if (_cache.TryGetValue(root, out var cached))
        {
            if (checkSeconds == 0 || now - cached.CheckedAt < TimeSpan.FromSeconds(checkSeconds))
                return cached.Layers;
            if (cached.Stamps.All(s => Stamp(s.Path) == s))
            {
                _cache[root] = cached with { CheckedAt = now };
                return cached.Layers;
            }
        }

        var (layers, stamps) = Build(root);
        if (_cache.Count >= 256)
            _cache.Clear();
        _cache[root] = new Entry(layers, stamps, now);
        return layers;
    }

    /// <summary>Drops the resolved chains, so the next lookup reads every <c>theme.json</c> again.</summary>
    public void Invalidate() => _cache.Clear();

    private static (WebThemeLayers Layers, IReadOnlyList<FileStamp> Stamps) Build(string root)
    {
        var layers = WebThemeLayerLoader.Load(root);
        return (layers, [.. layers.Roots.Select(r => Stamp(Path.Combine(r, WebThemeManifestReader.FileName)))]);
    }

    private static FileStamp Stamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new FileStamp(path, file.LastWriteTimeUtc, file.Length) : new FileStamp(path, DateTime.MinValue, -1);
    }

    private sealed record FileStamp(string Path, DateTime LastWriteUtc, long Length);

    private sealed record Entry(WebThemeLayers Layers, IReadOnlyList<FileStamp> Stamps, DateTimeOffset CheckedAt);
}
