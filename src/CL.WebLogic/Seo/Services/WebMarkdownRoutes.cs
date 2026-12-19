using CL.WebLogic.Routing.Services;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;

namespace CL.WebLogic.Seo.Services;

/// <summary>Knows which paths belong to GET routes with <c>WithMarkdown()</c> (rebuilt when the routes change).</summary>
public sealed class WebMarkdownRoutes
{
    /// <summary>The suffix of Markdown versions.</summary>
    public const string Suffix = ".md";

    private readonly WebRouteRegistry _routes;
    private (long Version, TemplateMatcher[] Matchers)? _cache;

    /// <summary>Creates the service.</summary>
    public WebMarkdownRoutes(WebRouteRegistry routes) => _routes = routes ?? throw new ArgumentNullException(nameof(routes));

    /// <summary>True when <paramref name="path"/> (a page path, without <c>.md</c>) matches a route with Markdown.</summary>
    public bool IsMarkdown(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var matchers = Matchers();
        return matchers.Length > 0 && matchers.Any(m => m.TryMatch(path, new RouteValueDictionary()));
    }

    /// <summary>The Markdown URL path of a page path: <c>/about</c> → <c>/about.md</c>, <c>/</c> → <c>/index.md</c>.</summary>
    public static string MarkdownPath(string path) => (path.Length == 0 || path == "/" ? "/index" : path.TrimEnd('/')) + Suffix;

    /// <summary>The page path of a Markdown URL path, or null when it is not one.</summary>
    public static string? PagePath(string path)
    {
        if (path.Length <= Suffix.Length + 1 || !path.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase))
            return null;
        var page = path[..^Suffix.Length];
        return page.Equals("/index", StringComparison.OrdinalIgnoreCase) ? "/" : page;
    }

    private TemplateMatcher[] Matchers()
    {
        var version = _routes.Version;
        if (_cache is { } cached && cached.Version == version)
            return cached.Matchers;
        var matchers = _routes.Routes
            .Select(r => r.Metadata)
            .Where(m => m.Markdown && m.Methods.Contains("GET", StringComparer.OrdinalIgnoreCase))
            .Select(m => new TemplateMatcher(TemplateParser.Parse(m.Pattern.TrimStart('/')), new RouteValueDictionary()))
            .ToArray();
        _cache = (version, matchers);
        return matchers;
    }
}
