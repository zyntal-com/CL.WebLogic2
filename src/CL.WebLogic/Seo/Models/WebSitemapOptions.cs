namespace CL.WebLogic.Seo.Models;

/// <summary>
/// Options of <c>web.AddSitemap(...)</c>. Set once at startup by the app; the public base URL is
/// read from the live config on every request.
/// </summary>
public sealed class WebSitemapOptions
{
    /// <summary>Route tag that keeps an otherwise eligible page out of the sitemap: <c>.WithTags(WebSitemapOptions.ExcludeTag)</c>.</summary>
    public const string ExcludeTag = "sitemap:exclude";

    /// <summary>The sitemap protocol's limit of URLs per file.</summary>
    public const int ProtocolMaxEntries = 50_000;

    /// <summary>Serve <c>/sitemap.xml</c>.</summary>
    public bool ServeSitemap { get; set; } = true;

    /// <summary>Serve <c>/robots.txt</c>.</summary>
    public bool ServeRobots { get; set; } = true;

    /// <summary>
    /// List anonymous GET page routes without route parameters (<c>/</c>, <c>/about</c>). Routes that
    /// need sign-in, groups, permissions or policies, system routes under <c>/_weblogic</c> and routes tagged
    /// <see cref="ExcludeTag"/> are never listed.
    /// </summary>
    public bool IncludeRoutes { get; set; } = true;

    /// <summary>Path patterns left out of the sitemap (<c>/login</c>, <c>/account/**</c>), for routes and provider entries alike.</summary>
    public IList<string> ExcludePaths { get; } = [];

    /// <summary>
    /// Most URLs per sitemap file (at most <see cref="ProtocolMaxEntries"/>). Up to this many, <c>/sitemap.xml</c> is the
    /// list itself; beyond it, <c>/sitemap.xml</c> is a sitemap index pointing at <c>/sitemap-1.xml</c>, <c>/sitemap-2.xml</c>…
    /// </summary>
    public int MaxEntries { get; set; } = ProtocolMaxEntries;

    /// <summary>The protocol's limit of files in a sitemap index.</summary>
    public const int ProtocolMaxFiles = 50_000;

    /// <summary>
    /// Write <c>changefreq</c> and <c>priority</c> from the entries. Off by default: search engines ignore them, and
    /// guessed values only add bytes. <c>lastmod</c> is always written when an entry has it.
    /// </summary>
    public bool WriteChangeFrequencyAndPriority { get; set; }

    /// <summary>Send the XML gzip-compressed to clients that accept it (crawlers do).</summary>
    public bool Gzip { get; set; } = true;

    /// <summary>
    /// Serve a plain, readable list of the pages at <see cref="HtmlPath"/> (paged by <see cref="HtmlPageSize"/>) for
    /// people, instead of styling the XML. With <see cref="HtmlTemplate"/> it is rendered by that page template, with a
    /// model of <c>entries</c> (path, url, title), <c>page</c>, <c>pages</c>, <c>previous</c> and <c>next</c>.
    /// </summary>
    public bool ServeHtml { get; set; }

    /// <summary>Path of the HTML sitemap.</summary>
    public string HtmlPath { get; set; } = "/sitemap";

    /// <summary>Links per page of the HTML sitemap.</summary>
    public int HtmlPageSize { get; set; } = 500;

    /// <summary>Theme template for the HTML sitemap (<c>templates/sitemap</c>); null = the built-in page.</summary>
    public string? HtmlTemplate { get; set; }

    /// <summary>
    /// The IndexNow key (8–128 letters, digits or dashes). When set, <c>/{key}.txt</c> is served and
    /// <c>IWebIndexNow.Submit(...)</c> tells IndexNow search engines (Bing, Yandex, Naver, Seznam…) about changed pages.
    /// </summary>
    public string? IndexNowKey { get; set; }

    /// <summary>The IndexNow endpoint the URLs are posted to.</summary>
    public string IndexNowEndpoint { get; set; } = "https://api.indexnow.org/indexnow";

    /// <summary>Seconds submitted URLs are collected before they are posted together (a burst of edits becomes one post).</summary>
    public int IndexNowDelaySeconds { get; set; } = 10;

    /// <summary>
    /// The body of <c>/robots.txt</c> without the <c>Sitemap:</c> line, which is added from
    /// <c>PublicBaseUrl</c> when the sitemap is served. The default allows everything.
    /// </summary>
    public string RobotsText { get; set; } = "User-agent: *\nDisallow:\n";

    /// <summary>Seconds browsers and proxies may cache both files (<c>Cache-Control: public, max-age</c>); 0 sends <c>no-cache</c>.</summary>
    public int CacheSeconds { get; set; } = 3600;

    /// <summary>Throws when the options are unusable (startup error).</summary>
    internal void EnsureValid()
    {
        if (MaxEntries is < 1 or > ProtocolMaxEntries)
            throw new InvalidOperationException($"WebSitemapOptions.MaxEntries must be 1–{ProtocolMaxEntries}.");
        if (CacheSeconds < 0)
            throw new InvalidOperationException("WebSitemapOptions.CacheSeconds must not be negative.");
        if (RobotsText is null)
            throw new InvalidOperationException("WebSitemapOptions.RobotsText must not be null.");
        if (HtmlPageSize is < 1 or > 5000)
            throw new InvalidOperationException("WebSitemapOptions.HtmlPageSize must be 1–5000.");
        if (ServeHtml && (string.IsNullOrEmpty(HtmlPath) || HtmlPath[0] != '/' || HtmlPath.StartsWith("//", StringComparison.Ordinal)))
            throw new InvalidOperationException("WebSitemapOptions.HtmlPath must be a site path such as /sitemap.");
        if (IndexNowKey is not null && (IndexNowKey.Length is < 8 or > 128 || !IndexNowKey.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new InvalidOperationException("WebSitemapOptions.IndexNowKey must be 8–128 letters, digits or dashes.");
        if (!Uri.TryCreate(IndexNowEndpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("WebSitemapOptions.IndexNowEndpoint must be an https URL.");
        if (IndexNowDelaySeconds is < 0 or > 3600)
            throw new InvalidOperationException("WebSitemapOptions.IndexNowDelaySeconds must be 0–3600.");
    }
}
