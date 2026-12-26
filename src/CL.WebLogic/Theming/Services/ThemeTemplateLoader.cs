using System.Collections.Concurrent;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Loads templates from the request's theme (<see cref="WebActiveTheme"/>: the theme folder, then each parent theme)
/// and caches them compiled, per theme. <c>{extends}</c> chains are resolved here, so a cached template depends on
/// every file of its chain. A cached entry is re-validated at most every <c>Theme.TemplateChangeCheckSeconds</c>: each
/// file's timestamp and length are checked first, then the source hash, so touching a file never forces a recompile.
/// Paths are contained to each theme folder; links are refused. Templates no theme layer has fall back to those
/// contributed by plugins (<see cref="WebContributedTemplates"/>).
/// </summary>
public sealed class ThemeTemplateLoader : ITemplateLoader, IWebThemeCache
{
    private static readonly StringComparison PathComparison = ThemePaths.Comparison;

    private readonly ConcurrentDictionary<string, Entry> _cache = new(ThemePaths.Comparer);
    private readonly ConcurrentDictionary<string, (bool Exists, DateTimeOffset CheckedAt)> _existence = new(ThemePaths.Comparer);
    private readonly WebActiveTheme _theme;
    private readonly WebLogicConfigHolder _config;
    private readonly TemplateInterpreter _interpreter;
    private readonly ClosureTemplateCompiler _closure;
    private readonly TimeProvider _time;
    private readonly WebContributedTemplates? _contributed;
    private readonly IReadOnlyList<IWebCompiledTemplateProvider> _compiled;

    /// <summary>Creates a loader for one fixed theme folder (and its parents).</summary>
    public ThemeTemplateLoader(IWebThemeRoot root, WebLogicConfigHolder config, TemplateInterpreter interpreter, ClosureTemplateCompiler closure,
        TimeProvider? time = null, WebContributedTemplates? contributed = null)
        : this(root, config, interpreter, closure, time, contributed, [])
    {
    }

    /// <summary>Creates a loader for one fixed theme folder (and its parents) with build-time compiled template providers.</summary>
    public ThemeTemplateLoader(IWebThemeRoot root, WebLogicConfigHolder config, TemplateInterpreter interpreter, ClosureTemplateCompiler closure,
        TimeProvider? time, WebContributedTemplates? contributed, IEnumerable<IWebCompiledTemplateProvider> compiled)
        : this(new WebActiveTheme(root, new WebThemeChain(config, time), []), config, interpreter, closure, time, contributed, compiled)
    {
    }

    /// <summary>Creates the loader for the request's theme.</summary>
    public ThemeTemplateLoader(WebActiveTheme theme, WebLogicConfigHolder config, TemplateInterpreter interpreter, ClosureTemplateCompiler closure,
        TimeProvider? time, WebContributedTemplates? contributed, IEnumerable<IWebCompiledTemplateProvider> compiled, IWebLogicContext? context = null)
    {
        _compiled = [.. compiled ?? throw new ArgumentNullException(nameof(compiled))];
        foreach (var provider in _compiled.Where(p => p.FormatVersion != WebCompiledTemplateFormat.CurrentVersion))
        {
            context?.Logger.Warning($"The templates compiled into {provider.GetType().Assembly.GetName().Name} (theme '{provider.ThemeId}') are ignored: they have format {provider.FormatVersion}, "
                + $"this version reads {WebCompiledTemplateFormat.CurrentVersion}. They are compiled at run time instead. Update the CodeLogic.WebLogic.TemplateCompiler tool to the version of CodeLogic.WebLogic and build again.");
        }
        _contributed = contributed;
        if (contributed is not null)
            contributed.Changed += _ => _cache.Clear(); // a contributed template may be part of any {extends} chain
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _interpreter = interpreter ?? throw new ArgumentNullException(nameof(interpreter));
        _closure = closure ?? throw new ArgumentNullException(nameof(closure));
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Answers are reused like compiled templates (<c>Theme.TemplateChangeCheckSeconds</c>): form
    /// fields and error pages ask for optional override templates on every render, and each
    /// file-system check costs more than rendering the field.
    /// </remarks>
    public bool Exists(string normalizedPath)
    {
        if (_contributed?.TryGet(normalizedPath, out _, out _) ?? false)
            return true;
        var layers = _theme.Current;
        var key = Key(layers, normalizedPath);
        var now = _time.GetUtcNow();
        var checkSeconds = _config.Current.Theme.TemplateChangeCheckSeconds;
        if (_cache.TryGetValue(key, out var cached) && cached.FromTheme
            && (checkSeconds == 0 || now - cached.CheckedAt < TimeSpan.FromSeconds(checkSeconds)))
            return true;
        if (_existence.TryGetValue(key, out var known)
            && (checkSeconds == 0 || now - known.CheckedAt < TimeSpan.FromSeconds(checkSeconds)))
            return known.Exists;

        var exists = TryResolve(layers, normalizedPath, out _);
        if (_existence.Count >= 4096)
            _existence.Clear();
        _existence[key] = (exists, now);
        return exists;
    }

    /// <inheritdoc/>
    public async ValueTask<CompiledTemplate> LoadAsync(string normalizedPath, CancellationToken cancellationToken)
    {
        var compiler = Compiler();
        var themeId = _config.Current.Theme.CompiledTemplateId ?? string.Empty;
        var now = _time.GetUtcNow();
        var checkSeconds = _config.Current.Theme.TemplateChangeCheckSeconds;
        var layers = _theme.Current;
        var key = Key(layers, normalizedPath);

        if (_cache.TryGetValue(key, out var cached) && (cached.Compiler != compiler.Name || cached.ThemeId != themeId))
            cached = null;
        if (cached is not null && (checkSeconds == 0 || now - cached.CheckedAt < TimeSpan.FromSeconds(checkSeconds)))
            return cached.Template;
        if (cached is not null && cached.Stamps.All(s => Current(layers, s.Path, s.MinimumLayer) == s))
        {
            _cache[key] = cached with { CheckedAt = now };
            return cached.Template;
        }

        var stamps = new List<Stamp>();
        var resolved = await TemplateInheritance.ResolveAsync(normalizedPath,
            (path, minimumLayer, ct) => ReadAsync(layers, path, minimumLayer, stamps, ct), cancellationToken).ConfigureAwait(false);
        if (resolved is null)
        {
            _cache.TryRemove(key, out _);
            throw new TemplateRenderException("Template not found.", normalizedPath);
        }
        var template = cached is not null && cached.Template.SourceHash == resolved.SourceHash && cached.ExactHash == resolved.ExactHash
            ? cached.Template
            : Compile(compiler, normalizedPath, resolved, themeId);

        if (_cache.Count >= 8192)
            _cache.Clear();
        _cache[key] = new Entry(template, stamps, now, compiler.Name, resolved.ExactHash, themeId, stamps[0].File is not null);
        return template;
    }

    /// <summary>Drops one cached template (in every theme), or all when <paramref name="normalizedPath"/> is null.</summary>
    public void Invalidate(string? normalizedPath = null)
    {
        if (normalizedPath is null)
        {
            _cache.Clear();
            _existence.Clear();
            return;
        }
        // Templates that extend this one are cached under their own paths: drop everything that depends on it.
        foreach (var (key, entry) in _cache)
            if (entry.Stamps.Any(s => string.Equals(s.Path, normalizedPath, StringComparison.OrdinalIgnoreCase)))
                _cache.TryRemove(key, out _);
        foreach (var key in _existence.Keys)
            if (key.EndsWith("\n" + normalizedPath, StringComparison.OrdinalIgnoreCase))
                _existence.TryRemove(key, out _);
    }

    /// <inheritdoc/>
    void IWebThemeCache.Invalidate() => Invalidate(null);

    private static string Key(Models.WebThemeLayers layers, string path) => layers.Key + "\n" + path;

    private ITemplateCompiler Compiler() =>
        _config.Current.Theme.TemplateEngine == TemplateEngineKind.Interpreter ? _interpreter : _closure;

    private CompiledTemplate Compile(ITemplateCompiler compiler, string path, ResolvedTemplateSource resolved, string themeId)
    {
        if (compiler == _closure)
        {
            CompiledTemplate? found = null;
            foreach (var provider in _compiled)
            {
                if (provider.FormatVersion != WebCompiledTemplateFormat.CurrentVersion || !string.Equals(provider.ThemeId, themeId, StringComparison.Ordinal))
                    continue;
                var candidate = provider.Find(path, resolved.SourceHash, resolved.ExactHash);
                if (candidate is null)
                    continue;
                if (!string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase) || candidate.SourceHash != resolved.SourceHash)
                    throw new InvalidOperationException("A compiled template provider returned a mismatched template.");
                if (found is not null)
                    throw new InvalidOperationException($"More than one compiled template provider matches '{path}'.");
                found = candidate;
            }
            if (found is not null)
                return found;
        }
        return compiler.Compile(path, resolved.SourceHash, resolved.Document);
    }

    // Reads a template from the first theme layer at or after minimumLayer that has it, else from plugin contributions
    // (the layer after the last theme); records what was read so a change to any file of the chain is noticed.
    private async ValueTask<TemplateSourceFile?> ReadAsync(Models.WebThemeLayers layers, string path, int minimumLayer, List<Stamp> stamps, CancellationToken cancellationToken)
    {
        var stamp = Current(layers, path, minimumLayer);
        stamps.Add(stamp);
        if (stamp.File is not null)
            return new TemplateSourceFile(await File.ReadAllTextAsync(stamp.File, cancellationToken).ConfigureAwait(false), stamp.Layer);
        return stamp.ContributedHash is not null && _contributed is not null && _contributed.TryGet(path, out var source, out _)
            ? new TemplateSourceFile(source, stamp.Layer)
            : null;
    }

    private Stamp Current(Models.WebThemeLayers layers, string path, int minimumLayer)
    {
        for (var layer = minimumLayer; layer < layers.Roots.Count; layer++)
        {
            if (TryResolve(layers.Roots[layer], path, out var file))
                return new Stamp(path, minimumLayer, layer, file.FullName, file.LastWriteTimeUtc, file.Length, null);
        }
        return _contributed is not null && _contributed.TryGet(path, out _, out var hash)
            ? new Stamp(path, minimumLayer, layers.Roots.Count, null, DateTime.MinValue, -1, hash)
            : new Stamp(path, minimumLayer, -1, null, DateTime.MinValue, -1, null);
    }

    private static bool TryResolve(Models.WebThemeLayers layers, string normalizedPath, out FileInfo file)
    {
        foreach (var layer in layers.Roots)
        {
            if (TryResolve(layer, normalizedPath, out file))
                return true;
        }
        file = null!;
        return false;
    }

    private static bool TryResolve(string rootPath, string normalizedPath, out FileInfo file)
    {
        file = null!;
        var root = Path.GetFullPath(rootPath);
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, normalizedPath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(rootWithSeparator, PathComparison))
            return false;

        var candidate = new FileInfo(full);
        if (!candidate.Exists || ThemeLinks.AnyBelow(root, candidate))
            return false;

        file = candidate;
        return true;
    }

    /// <summary>What one file of a template's chain looked like when it was read.</summary>
    private sealed record Stamp(string Path, int MinimumLayer, int Layer, string? File, DateTime LastWriteUtc, long Length, string? ContributedHash);

    private sealed record Entry(CompiledTemplate Template, IReadOnlyList<Stamp> Stamps, DateTimeOffset CheckedAt, string Compiler, string ExactHash, string ThemeId, bool FromTheme);
}
