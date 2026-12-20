using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Performance.Services;

/// <summary>
/// Speed headers on HTML pages: <c>Speculation-Rules</c> (pointing at <see cref="SpeculationRulesPath"/>) and
/// <c>Link: rel=preload</c> for the stylesheets and fonts the page used through <c>{asset:…}</c>, which CDNs such as
/// Cloudflare turn into <c>103 Early Hints</c> (Kestrel cannot send 1xx responses itself).
/// </summary>
public sealed class WebPerformanceHeaders
{
    /// <summary>Where the speculation rules are served.</summary>
    public const string SpeculationRulesPath = "/_weblogic/speculation-rules.json";

    private static readonly object HintsKey = new();

    private readonly WebLogicConfigHolder _config;

    /// <summary>Creates the service.</summary>
    public WebPerformanceHeaders(WebLogicConfigHolder config) => _config = config ?? throw new ArgumentNullException(nameof(config));

    /// <summary>Adds the headers when the response starts.</summary>
    public void Register(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (!HttpMethods.IsGet(httpContext.Request.Method) && !HttpMethods.IsHead(httpContext.Request.Method))
            return;
        httpContext.Response.OnStarting(static state =>
        {
            var (self, http) = ((WebPerformanceHeaders, HttpContext))state;
            self.Apply(http);
            return Task.CompletedTask;
        }, (this, httpContext));
    }

    /// <summary>Remembers a stylesheet or font URL a page wrote (called by <c>{asset:…}</c>).</summary>
    public static void RecordAsset(HttpContext? httpContext, string url)
    {
        if (httpContext is null || string.IsNullOrEmpty(url))
            return;
        var kind = Kind(url);
        if (kind is null || url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or ','))
            return;
        if (httpContext.Items[HintsKey] is not List<string> hints)
            httpContext.Items[HintsKey] = hints = [];
        if (hints.Count < 16 && !hints.Contains(url, StringComparer.Ordinal))
            hints.Add(url);
    }

    private void Apply(HttpContext http)
    {
        var response = http.Response;
        if (response.StatusCode != StatusCodes.Status200OK || response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true)
            return;
        if (http.GetEndpoint()?.Metadata.GetMetadata<Routing.Models.WebRouteMetadata>() is { Markdown: true })
        {
            // Escaped: a decoded path ("%3E; rel=preload") would add its own Link parameters.
            response.Headers.Append("Link", "<" + http.Request.PathBase.ToUriComponent()
                + new PathString(Seo.Services.WebMarkdownRoutes.MarkdownPath(http.Request.Path.Value ?? "/")).ToUriComponent()
                + ">; rel=\"alternate\"; type=\"text/markdown\"");
            if (_config.Current.Bots.MarkdownForAcceptHeader)
                response.Headers.Append("Vary", "Accept");
        }
        var config = _config.Current.Performance;
        if (config.SpeculationRules != "off" && !response.Headers.ContainsKey("Speculation-Rules"))
            response.Headers["Speculation-Rules"] = "\"" + http.Request.PathBase + SpeculationRulesPath + "\"";
        if (config.PreloadHints && http.Items[HintsKey] is List<string> hints)
        {
            foreach (var url in hints.Take(config.MaxPreloadHints))
                response.Headers.Append("Link", Kind(url) == "style"
                    ? "<" + url + ">; rel=preload; as=style"
                    : "<" + url + ">; rel=preload; as=font; type=\"font/" + Path.GetExtension(UrlPath(url)).TrimStart('.').ToLowerInvariant() + "\"; crossorigin");
        }
    }

    private static string? Kind(string url) => Path.GetExtension(UrlPath(url)).ToLowerInvariant() switch
    {
        ".css" => "style",
        ".woff2" or ".woff" => "font",
        _ => null
    };

    private static string UrlPath(string url)
    {
        var end = url.IndexOfAny(['?', '#']);
        return end < 0 ? url : url[..end];
    }

    /// <summary>The speculation rules for <paramref name="config"/>: same-site links, minus excluded paths and marked links.</summary>
    public static string BuildRules(PerformanceConfig config, string pathBase = "")
    {
        ArgumentNullException.ThrowIfNull(config);
        string[] builtIn = ["/signout*", "/sign-out*", "/logout*", "/account/*", "/admin/*", "/_weblogic/*", "/*\\?*"];
        var excluded = builtIn.Concat(config.SpeculationExclude).Select(p => pathBase + p).Distinct(StringComparer.Ordinal).ToArray();
        var rule = new Dictionary<string, object>
        {
            ["source"] = "document",
            ["where"] = new Dictionary<string, object>
            {
                ["and"] = new object[]
                {
                    new Dictionary<string, object> { ["href_matches"] = pathBase + "/*" },
                    new Dictionary<string, object> { ["not"] = new Dictionary<string, object> { ["href_matches"] = excluded } },
                    new Dictionary<string, object> { ["not"] = new Dictionary<string, object> { ["selector_matches"] = "[rel~=nofollow], [data-no-speculate], [download], [target=_blank]" } }
                }
            },
            ["eagerness"] = config.SpeculationEagerness
        };
        var rules = new Dictionary<string, object> { [config.SpeculationRules == "prerender" ? "prerender" : "prefetch"] = new[] { rule } };
        return System.Text.Json.JsonSerializer.Serialize(rules);
    }
}
