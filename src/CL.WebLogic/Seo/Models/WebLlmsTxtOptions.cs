namespace CL.WebLogic.Seo.Models;

/// <summary>Options of <c>web.AddLlmsTxt(...)</c>: the content of <c>/llms.txt</c> (llmstxt.org format).</summary>
public sealed class WebLlmsTxtOptions
{
    /// <summary>The H1 title; default <c>siteName</c>.</summary>
    public string? Title { get; set; }

    /// <summary>The one-paragraph summary written as a quote under the title.</summary>
    public string? Summary { get; set; }

    /// <summary>Free Markdown after the summary (what the site is, how to use the links).</summary>
    public string? Details { get; set; }

    /// <summary>
    /// List the sitemap's pages (needs <c>web.AddSitemap()</c>) under <see cref="PagesHeading"/>; pages with
    /// <c>WithMarkdown()</c> link to their <c>.md</c> version.
    /// </summary>
    public bool IncludeSitemapPages { get; set; } = true;

    /// <summary>
    /// Most pages listed (routes first, then the sitemap providers' entries). Independent of the sitemap's
    /// <c>MaxEntries</c>, which sizes sitemap files.
    /// </summary>
    public int MaxPages { get; set; } = 1000;

    /// <summary>Heading of the page list.</summary>
    public string PagesHeading { get; set; } = "Pages";

    /// <summary>Extra sections: heading → links (<c>Path</c> local or absolute, <c>Title</c>, <c>Description</c>).</summary>
    public IDictionary<string, IList<WebSitemapEntry>> Sections { get; } = new Dictionary<string, IList<WebSitemapEntry>>(StringComparer.Ordinal);

    /// <summary>Seconds browsers and proxies may cache the file; 0 sends <c>no-cache</c>.</summary>
    public int CacheSeconds { get; set; } = 3600;
}
