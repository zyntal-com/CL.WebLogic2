using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security;
using System.Text;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.Seo.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Builds the sitemap and <c>/robots.txt</c>. Entries are streamed: the listed routes, then every provider's entries,
/// filtered (local paths only, <c>ExcludePaths</c>, no repeat of a route) and written as they arrive, so a site with
/// millions of pages never holds them in memory. Absolute URLs come from <c>PublicBaseUrl</c> (or, for a tenant, the
/// request's origin when it is one of the tenant's site origins), never from an unchecked Host header; every value is
/// XML-escaped.
/// </summary>
public sealed class WebSitemapService
{
    private const string UrlSetOpen = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\""
        + " xmlns:xhtml=\"http://www.w3.org/1999/xhtml\" xmlns:image=\"http://www.google.com/schemas/sitemap-image/1.1\">\n";
    private const int MaxImages = 1000;

    private readonly WebRouteRegistry _routes;
    private readonly IReadOnlyList<IWebSitemapProvider> _providers;
    private readonly WebSitemapOptions _options;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebLogicContext _context;
    private readonly Bots.Services.WebBotVerifier? _bots;
    private readonly Security.Services.IWebSiteOrigins? _origins;
    private readonly TimeProvider _time;
    private readonly Security.Services.BoundedTtlCache<long> _counts;
    private readonly ConcurrentDictionary<string, Lazy<Task<long>>> _counting = new(StringComparer.Ordinal);

    /// <summary>Creates the service.</summary>
    public WebSitemapService(WebRouteRegistry routes, IEnumerable<IWebSitemapProvider> providers, WebSitemapOptions options, WebLogicConfigHolder config,
        IWebLogicContext context, Bots.Services.WebBotVerifier? bots = null, Security.Services.IWebSiteOrigins? origins = null)
        : this(routes, providers, options, config, context, bots, origins, null)
    {
    }

    /// <summary>Creates the service with the clock that times the cached entry counts.</summary>
    public WebSitemapService(WebRouteRegistry routes, IEnumerable<IWebSitemapProvider> providers, WebSitemapOptions options, WebLogicConfigHolder config,
        IWebLogicContext context, Bots.Services.WebBotVerifier? bots, Security.Services.IWebSiteOrigins? origins, TimeProvider? time)
    {
        _time = time ?? TimeProvider.System;
        _counts = new Security.Services.BoundedTtlCache<long>(1024, _time);
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _providers = providers?.ToArray() ?? throw new ArgumentNullException(nameof(providers));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _bots = bots;
        _origins = origins;
    }

    /// <summary><c>PublicBaseUrl</c> without a trailing slash, or null when it is not set.</summary>
    public string? BaseUrl
    {
        get
        {
            var value = _config.Current.PublicBaseUrl.Trim().TrimEnd('/');
            return value.Length == 0 ? null : value;
        }
    }

    /// <summary>
    /// The sitemap request for <paramref name="http"/>: its tenant, and the base URL (the request's origin when a
    /// tenant's site origins include it, else <c>PublicBaseUrl</c>); null when there is no usable base URL.
    /// </summary>
    public WebSitemapRequest? RequestFor(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var tenant = Security.Pipeline.WebSecurityContext.Get(http)?.TenantId;
        if (tenant is not null && _origins is not null)
        {
            var origin = http.Request.Scheme + "://" + http.Request.Host.Value;
            if (_origins.IsSiteOrigin(http, origin))
                return new WebSitemapRequest(tenant, origin + http.Request.PathBase);
        }
        return BaseUrl is { } baseUrl ? new WebSitemapRequest(tenant, baseUrl) : null;
    }

    /// <summary>
    /// The listed entries for <paramref name="request"/>: routes first, then each provider's, with normalized local
    /// paths (percent-encoded), excluded paths and entries repeating a route left out.
    /// </summary>
    public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var routePaths = new HashSet<string>(StringComparer.Ordinal);
        if (_options.IncludeRoutes)
        {
            foreach (var entry in RouteEntries())
            {
                if (Filter(entry) is { } listed && routePaths.Add(listed.Path))
                    yield return listed;
            }
        }
        foreach (var provider in _providers)
        {
            await foreach (var entry in provider.StreamEntriesAsync(request, cancellationToken).ConfigureAwait(false))
            {
                if (entry is not null && Filter(entry) is { } listed && !routePaths.Contains(listed.Path))
                    yield return listed;
            }
        }
    }

    /// <summary>The first <see cref="WebSitemapOptions.MaxEntries"/> listed entries for <c>PublicBaseUrl</c> (no tenant).</summary>
    public Task<IReadOnlyList<WebSitemapEntry>> GetEntriesAsync(CancellationToken cancellationToken) =>
        GetEntriesAsync(_options.MaxEntries, cancellationToken);

    /// <summary>The first <paramref name="limit"/> listed entries for <c>PublicBaseUrl</c> (no tenant): what <c>llms.txt</c> lists.</summary>
    public async Task<IReadOnlyList<WebSitemapEntry>> GetEntriesAsync(int limit, CancellationToken cancellationToken)
    {
        var max = Math.Max(1, limit);
        var list = new List<WebSitemapEntry>();
        await foreach (var entry in StreamEntriesAsync(new WebSitemapRequest(null, BaseUrl ?? ""), cancellationToken).ConfigureAwait(false))
        {
            list.Add(entry);
            if (list.Count >= max)
                break;
        }
        return list;
    }

    /// <summary>Counts the listed entries, stopping at <paramref name="stopAt"/>.</summary>
    public async Task<long> CountAsync(WebSitemapRequest request, long stopAt, CancellationToken cancellationToken)
    {
        long count = 0;
        await foreach (var _ in StreamEntriesAsync(request, cancellationToken).ConfigureAwait(false))
        {
            if (++count >= stopAt)
                break;
        }
        return count;
    }

    /// <summary>
    /// The number of listed entries for <paramref name="request"/>, counted up to what a full sitemap index holds
    /// (<see cref="WebSitemapOptions.MaxEntries"/> × <see cref="WebSitemapOptions.ProtocolMaxFiles"/> + 1) and reused per
    /// tenant and base URL for <see cref="WebSitemapOptions.CacheSeconds"/>, so anonymous requests for the sitemap, its
    /// files and the HTML pages do not each scan the whole catalog. Requests that arrive while a count runs share it.
    /// </summary>
    public async Task<long> GetListedCountAsync(WebSitemapRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var key = request.TenantId + "\n" + request.BaseUrl;
        if (_counts.TryGet(key, out var cached))
            return cached;
        var lazy = _counting.GetOrAdd(key, _ => NewCount(request, key));
        return await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private Lazy<Task<long>> NewCount(WebSitemapRequest request, string key)
    {
        Lazy<Task<long>>? lazy = null;
        lazy = new Lazy<Task<long>>(() => CountOnceAsync(request, key, lazy!));
        return lazy;
    }

    // Not tied to one caller's token: the count is shared, and kept for the next requests.
    private async Task<long> CountOnceAsync(WebSitemapRequest request, string key, Lazy<Task<long>> self)
    {
        try
        {
            var count = await CountAsync(request, (long)_options.MaxEntries * WebSitemapOptions.ProtocolMaxFiles + 1, CancellationToken.None).ConfigureAwait(false);
            if (_options.CacheSeconds > 0)
                _counts.Set(key, count, TimeSpan.FromSeconds(_options.CacheSeconds));
            return count;
        }
        finally
        {
            _counting.TryRemove(new KeyValuePair<string, Lazy<Task<long>>>(key, self));
        }
    }

    /// <summary>Writes a <c>urlset</c> with the listed entries from position <paramref name="skip"/>, at most <see cref="WebSitemapOptions.MaxEntries"/>.</summary>
    public async Task WriteUrlSetAsync(Stream output, WebSitemapRequest request, long skip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(request);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false), 32 * 1024, leaveOpen: true) { NewLine = "\n" };
        await writer.WriteAsync(UrlSetOpen).ConfigureAwait(false);
        long position = 0;
        var written = 0;
        var line = new StringBuilder();
        await foreach (var entry in StreamEntriesAsync(request, cancellationToken).ConfigureAwait(false))
        {
            if (position++ < skip)
                continue;
            if (written++ == _options.MaxEntries)
                break;
            line.Clear();
            AppendUrl(line, entry, request.BaseUrl);
            await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
        }
        await writer.WriteAsync("</urlset>\n").ConfigureAwait(false);
    }

    /// <summary>Writes a sitemap index of <paramref name="files"/> files (<c>/sitemap-1.xml</c>…).</summary>
    public static async Task WriteIndexAsync(Stream output, string baseUrl, int files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        await using var writer = new StreamWriter(output, new UTF8Encoding(false), 32 * 1024, leaveOpen: true) { NewLine = "\n" };
        await writer.WriteAsync("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n").ConfigureAwait(false);
        for (var i = 1; i <= files; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteAsync("  <sitemap><loc>" + SecurityElement.Escape(baseUrl + "/sitemap-" + i.ToString(CultureInfo.InvariantCulture) + ".xml") + "</loc></sitemap>\n").ConfigureAwait(false);
        }
        await writer.WriteAsync("</sitemapindex>\n").ConfigureAwait(false);
    }

    /// <summary>
    /// The robots.txt body: the AI crawler groups of the <c>bots</c> settings, <see cref="WebSitemapOptions.RobotsText"/>,
    /// and a <c>Sitemap:</c> line when the sitemap is served and <c>PublicBaseUrl</c> is set (<see cref="Bots.Services.WebRobotsBuilder"/>).
    /// </summary>
    public string BuildRobots() =>
        Bots.Services.WebRobotsBuilder.Build(_options.RobotsText, _config.Current.Bots, _bots?.Catalog ?? Bots.Models.WebBotCatalog.BuiltIn(),
            _options.ServeSitemap && BaseUrl is { } baseUrl ? baseUrl + "/sitemap.xml" : null);

    private void AppendUrl(StringBuilder xml, WebSitemapEntry entry, string baseUrl)
    {
        xml.Append("  <url><loc>").Append(SecurityElement.Escape(baseUrl + entry.Path)).Append("</loc>");
        if (entry.LastModified is { } modified)
            xml.Append("<lastmod>").Append(modified.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append("</lastmod>");
        if (_options.WriteChangeFrequencyAndPriority)
        {
            if (entry.ChangeFrequency is { } frequency)
                xml.Append("<changefreq>").Append(frequency.ToString().ToLowerInvariant()).Append("</changefreq>");
            if (entry.Priority is { } priority && double.IsFinite(priority))
                xml.Append("<priority>").Append(Math.Clamp(priority, 0, 1).ToString("0.0", CultureInfo.InvariantCulture)).Append("</priority>");
        }
        foreach (var alternate in entry.Alternates)
        {
            if (alternate is null || !IsLanguage(alternate.Language) || Url(alternate.Path, baseUrl) is not { } href)
                continue;
            xml.Append("<xhtml:link rel=\"alternate\" hreflang=\"").Append(SecurityElement.Escape(alternate.Language))
                .Append("\" href=\"").Append(SecurityElement.Escape(href)).Append("\"/>");
        }
        foreach (var image in entry.Images.Take(MaxImages))
        {
            if (Url(image, baseUrl) is { } src)
                xml.Append("<image:image><image:loc>").Append(SecurityElement.Escape(src)).Append("</image:loc></image:image>");
        }
        xml.Append("</url>\n");
    }

    // A local path (made absolute) or an absolute https URL; anything else is dropped.
    private static string? Url(string? value, string baseUrl)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        if (Normalize(value) is { } path)
            return baseUrl + path;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && !value.Any(char.IsControl) ? uri.AbsoluteUri : null;
    }

    private static bool IsLanguage(string? language) =>
        language is { Length: > 0 and <= 35 }
        && (language == "x-default" || (char.IsAsciiLetter(language[0]) && language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')));

    private WebSitemapEntry? Filter(WebSitemapEntry entry) =>
        Normalize(entry.Path) is { } path && WebPathPattern.Passes(PathOnly(path), [], [.. _options.ExcludePaths])
            ? (path == entry.Path ? entry : entry with { Path = path })
            : null;

    private IEnumerable<WebSitemapEntry> RouteEntries() =>
        _routes.Routes
            .Select(r => r.Metadata)
            .Where(IsListed)
            .Select(m => m.Pattern)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .Select(p => new WebSitemapEntry { Path = p });

    private static bool IsListed(WebRouteMetadata route) =>
        route.Kind == WebRouteKind.Page
        && route.AllowAnonymous
        && !route.HasAccessRequirements
        && route.Methods.Contains("GET", StringComparer.OrdinalIgnoreCase)
        && !route.Pattern.Contains('{', StringComparison.Ordinal) && !route.Pattern.Contains('*', StringComparison.Ordinal)
        && !route.Pattern.StartsWith("/_weblogic", StringComparison.OrdinalIgnoreCase)
        && !route.Tags.Contains(WebSitemapOptions.ExcludeTag, StringComparer.OrdinalIgnoreCase)
        && !(route.Robots?.Contains("noindex", StringComparison.OrdinalIgnoreCase) ?? false); // asks not to be indexed

    /// <summary>A local path with its path part percent-encoded, or null when it is not local.</summary>
    private static string? Normalize(string? path)
    {
        if (!WebUrl.IsLocal(path) || path!.Length > 2048)
            return null;
        var hash = path.IndexOf('#', StringComparison.Ordinal);
        if (hash >= 0)
            path = path[..hash];
        var query = path.IndexOf('?', StringComparison.Ordinal);
        var encoded = new PathString(query < 0 ? path : path[..query]).ToUriComponent();
        return query < 0 ? encoded : encoded + path[query..].Replace(" ", "%20", StringComparison.Ordinal);
    }

    private static string PathOnly(string path) =>
        path.IndexOf('?', StringComparison.Ordinal) is var query and >= 0 ? path[..query] : path;
}
