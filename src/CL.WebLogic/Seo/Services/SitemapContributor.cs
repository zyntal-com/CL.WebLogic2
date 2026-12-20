using System.Globalization;
using System.Text;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Seo.Models;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Serves <c>/sitemap.xml</c> (a list, or a sitemap index of <c>/sitemap-{n}.xml</c> files for large sites),
/// <c>/robots.txt</c>, the optional HTML sitemap and the IndexNow key file (anonymous GET). Registered only by
/// <c>web.AddSitemap(...)</c>; apps that do not call it get none of these routes.
/// </summary>
public sealed class SitemapContributor : IWebContributor
{
    /// <summary>Contributor id.</summary>
    public const string ContributorId = "weblogic.sitemap";

    private readonly WebSitemapService _sitemap;
    private readonly WebSitemapOptions _options;
    private readonly Configuration.Services.WebLogicConfigHolder _config;
    private readonly Hosting.Services.IWebLogicContext _context;

    /// <summary>Creates the contributor.</summary>
    public SitemapContributor(WebSitemapService sitemap, WebSitemapOptions options, Configuration.Services.WebLogicConfigHolder config, Hosting.Services.IWebLogicContext context)
    {
        _sitemap = sitemap ?? throw new ArgumentNullException(nameof(sitemap));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>Descriptor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = ContributorId,
        Name = "WebLogic sitemap",
        Kind = "System",
        Description = "Serves /sitemap.xml, /robots.txt and the HTML sitemap."
    };

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _options.EnsureValid();

        if (_options.ServeSitemap)
        {
            builder.MapApi("/sitemap.xml", SitemapAsync).AllowAnonymous().ExcludeFromOpenApi()
                .WithName("weblogic.sitemap").WithDescription("XML sitemap (or sitemap index)");
            builder.MapApi("/sitemap-{file:int}.xml", SitemapFileAsync).AllowAnonymous().ExcludeFromOpenApi()
                .WithName("weblogic.sitemap-file").WithDescription("XML sitemap file of the index");
        }

        if (_options.ServeHtml)
        {
            builder.MapPage(_options.HtmlPath, HtmlAsync).AllowAnonymous().WithRobots("noindex, follow")
                .WithTags(WebSitemapOptions.ExcludeTag).WithName("weblogic.sitemap-html").WithDescription("HTML sitemap");
        }

        if (_options.ServeRobots)
        {
            builder.MapApi("/robots.txt", (_, _) => ValueTask.FromResult(Cached(WebResult.Text(_sitemap.BuildRobots()))))
                .AllowAnonymous().ExcludeFromOpenApi().WithName("weblogic.robots").WithDescription("robots.txt");
        }

        if (_options.IndexNowKey is { } key)
        {
            builder.MapApi("/" + key + ".txt", (_, _) => ValueTask.FromResult(Cached(WebResult.Text(key))))
                .AllowAnonymous().ExcludeFromOpenApi().WithName("weblogic.indexnow-key").WithDescription("IndexNow key");
        }

        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> SitemapAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (For(request) is not { } target)
            return WebResult.Status(404);
        var limit = _options.MaxEntries;
        var count = await _sitemap.GetListedCountAsync(target, cancellationToken).ConfigureAwait(false);
        if (count <= limit)
            return Cached(new WebSitemapStreamResult((stream, ct) => _sitemap.WriteUrlSetAsync(stream, target, 0, ct), _options.Gzip));

        var files = (int)Math.Min(WebSitemapOptions.ProtocolMaxFiles, (count + limit - 1) / limit);
        if (count > (long)limit * WebSitemapOptions.ProtocolMaxFiles)
            _context.Logger.Warning($"The sitemap has more than {WebSitemapOptions.ProtocolMaxFiles} files of {limit} URLs; the rest were left out.");
        return Cached(new WebSitemapStreamResult((stream, ct) => WebSitemapService.WriteIndexAsync(stream, target.BaseUrl, files, ct), _options.Gzip));
    }

    private async ValueTask<WebResult> SitemapFileAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (For(request) is not { } target
            || !int.TryParse(request.GetRouteValue("file"), NumberStyles.None, CultureInfo.InvariantCulture, out var file)
            || file is < 1 or > WebSitemapOptions.ProtocolMaxFiles)
            return WebResult.Status(404);
        var skip = (long)(file - 1) * _options.MaxEntries;
        // A file exists only when the index lists it: there are more entries than one file holds, and some at this position.
        // The (cached) count answers that without reading the catalog up to the file.
        var count = await _sitemap.GetListedCountAsync(target, cancellationToken).ConfigureAwait(false);
        if (count <= _options.MaxEntries || count <= skip)
            return WebResult.Status(404);
        return Cached(new WebSitemapStreamResult((stream, ct) => _sitemap.WriteUrlSetAsync(stream, target, skip, ct), _options.Gzip));
    }

    private async ValueTask<WebResult> HtmlAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var target = For(request) ?? new WebSitemapRequest(Security.Pipeline.WebSecurityContext.Get(request.HttpContext)?.TenantId, "");
        var size = _options.HtmlPageSize;
        var page = int.TryParse(request.GetQuery("page"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p >= 1 ? p : 1;
        var skip = (long)(page - 1) * size;
        // Pages past the end answer 404 from the (cached) count, without reading the catalog up to them.
        if (page > 1 && await _sitemap.GetListedCountAsync(target, cancellationToken).ConfigureAwait(false) <= skip)
            return WebResult.Status(404);
        var entries = new List<WebSitemapEntry>();
        long position = 0;
        var more = false;
        await foreach (var entry in _sitemap.StreamEntriesAsync(target, cancellationToken).ConfigureAwait(false))
        {
            if (position++ < skip)
                continue;
            if (entries.Count == size)
            {
                more = true;
                break;
            }
            entries.Add(entry);
        }
        if (entries.Count == 0 && page > 1)
            return WebResult.Status(404);

        var path = request.HttpContext.Request.PathBase + _options.HtmlPath;
        string? Link(int n) => n < 1 ? null : path + (n == 1 ? "" : "?page=" + n.ToString(CultureInfo.InvariantCulture));
        var previous = page > 1 ? Link(page - 1) : null;
        var next = more ? Link(page + 1) : null;
        var items = entries.Select(e => new { path = e.Path, url = request.HttpContext.Request.PathBase + e.Path, title = e.Title ?? e.Path }).ToList();
        if (_options.HtmlTemplate is { } template)
            return WebResult.Page(template, new { entries = items, page, previous, next });

        var html = new StringBuilder("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>")
            .Append(Encode(_config.Current.SiteName)).Append(" – Sitemap</title>")
            .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"></head><body><main><h1>Sitemap</h1><ul>\n");
        foreach (var item in items)
            html.Append("<li><a href=\"").Append(Encode(item.url)).Append("\">").Append(Encode(item.title)).Append("</a></li>\n");
        html.Append("</ul>");
        if (previous is not null || next is not null)
        {
            html.Append("<nav aria-label=\"Pages\">");
            if (previous is not null)
                html.Append("<a rel=\"prev\" href=\"").Append(Encode(previous)).Append("\">Previous</a> ");
            if (next is not null)
                html.Append("<a rel=\"next\" href=\"").Append(Encode(next)).Append("\">Next</a>");
            html.Append("</nav>");
        }
        html.Append("</main></body></html>\n");
        return Cached(WebResult.Html(html.ToString()));
    }

    private WebSitemapRequest? For(WebRequestContext request)
    {
        var target = _sitemap.RequestFor(request.HttpContext);
        if (target is null)
            _context.Logger.Warning("PublicBaseUrl is not set; the sitemap answers 404. Set PublicBaseUrl.");
        return target;
    }

    private static string Encode(string value) => System.Net.WebUtility.HtmlEncode(value);

    private WebResult Cached(WebResult result) =>
        result.WithHeader("Cache-Control", _options.CacheSeconds == 0
            ? "no-cache"
            : "public, max-age=" + _options.CacheSeconds.ToString(CultureInfo.InvariantCulture));
}
