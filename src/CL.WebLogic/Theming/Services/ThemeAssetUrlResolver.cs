using System.Collections.Concurrent;
using System.Globalization;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Templates.Rendering;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// <c>{asset:path}</c> URLs: <c>{AssetsUrlPrefix}/{path}?v={fingerprint}</c>, where the fingerprint
/// changes whenever the file changes, so the asset can be cached as immutable. Missing assets
/// get no fingerprint. With <c>Theme.AssetsBaseUrl</c> set, theme assets point at that copy instead. <c>{asset:name:path}</c> points at a contributed asset
/// (<see cref="WebContributedAssets"/>), unless the theme has <c>plugins/{name}/{path}</c>, which wins.
/// </summary>
public sealed class ThemeAssetUrlResolver : ITemplateAssetUrlResolver, IWebThemeCache
{
    private const int MaxEntries = 2048;
    // Keyed by the request's theme too: a previewed theme's URLs must not be served to the configured one.
    private readonly ConcurrentDictionary<string, (DateTimeOffset CheckedAt, string Prefix, string Url)> _cache = new(StringComparer.Ordinal);
    private readonly ThemeAssetResolver _assets;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;
    private readonly WebContributedAssets? _contributed;

    /// <summary>Creates the resolver.</summary>
    public ThemeAssetUrlResolver(ThemeAssetResolver assets, WebLogicConfigHolder config, TimeProvider? time = null, WebContributedAssets? contributed = null)
    {
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
        _contributed = contributed;
        if (contributed is not null)
            contributed.Changed += _ => _cache.Clear();
    }

    /// <inheritdoc/>
    public string GetUrl(string path)
    {
        var relative = (path ?? string.Empty).Trim().TrimStart('/');
        var now = _time.GetUtcNow();
        var theme = _config.Current.Theme;
        var prefix = string.IsNullOrWhiteSpace(theme.AssetsBaseUrl) ? theme.AssetsUrlPrefix.TrimEnd('/') : theme.AssetsBaseUrl.Trim().TrimEnd('/');
        var checkSeconds = theme.TemplateChangeCheckSeconds;
        var key = _assets.CurrentKey + "\n" + relative;
        if (_cache.TryGetValue(key, out var cached) && cached.Prefix == prefix
            && (checkSeconds == 0 || now - cached.CheckedAt < TimeSpan.FromSeconds(checkSeconds)))
            return cached.Url;

        var url = relative.IndexOf(':', StringComparison.Ordinal) is > 0 and var colon
            ? ContributedUrl(prefix, relative[..colon], relative[(colon + 1)..].TrimStart('/'))
            : ThemeUrl(prefix, relative);

        if (_cache.Count >= MaxEntries)
            _cache.Clear();
        _cache[key] = (now, prefix, url);
        return url;
    }

    /// <summary>Drops the cached URLs (and their fingerprints), so the next lookup checks the files again.</summary>
    public void Invalidate() => _cache.Clear();

    private string ThemeUrl(string prefix, string relative)
    {
        var url = prefix + "/" + Escape(relative);
        return _assets.TryResolve(relative, out var file) ? url + "?v=" + Fingerprint(file) : url;
    }

    private string ContributedUrl(string prefix, string name, string path)
    {
        var overridePath = "plugins/" + name + "/" + path;
        if (_assets.TryResolve(overridePath, out _))
            return ThemeUrl(prefix, overridePath);
        var url = WebContributedAssets.UrlPrefix + Uri.EscapeDataString(name) + "/" + Escape(path);
        return _contributed is not null && _contributed.TryGet(name, path, out var asset) ? url + "?v=" + asset.Fingerprint : url;
    }

    private static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private static string Fingerprint(FileInfo file)
    {
        var mixed = unchecked((ulong)file.LastWriteTimeUtc.Ticks ^ ((ulong)file.Length * 0x9E3779B97F4A7C15UL));
        return mixed.ToString("x", CultureInfo.InvariantCulture);
    }
}
