using CodeLogic.Core.Configuration;

namespace CL.WebLogic.Configuration.Models;

/// <summary>Browser and CDN speed features: speculation rules, preload hints and CDN cache tags.</summary>
public sealed class PerformanceConfig
{
    /// <summary>
    /// Speculation Rules for HTML pages: <c>prefetch</c> (default), <c>prerender</c> or <c>off</c>. The rules come
    /// from <c>/_weblogic/speculation-rules.json</c> through the <c>Speculation-Rules</c> header, so no inline script is needed.
    /// </summary>
    [ConfigField(Label = "Speculation Rules", Description = "prefetch, prerender or off: let browsers load same-site links before they are clicked.", Group = "Performance", Order = 1)]
    public string SpeculationRules { get; set; } = "prefetch";

    /// <summary>When browsers speculate: <c>conservative</c> (on press), <c>moderate</c> (on hover, default) or <c>eager</c>.</summary>
    [ConfigField(Label = "Speculation Eagerness", Group = "Performance", Order = 2)]
    public string SpeculationEagerness { get; set; } = "moderate";

    /// <summary>
    /// Extra URL patterns never speculated (<c>/cart/*</c>). Sign-out, account, admin and WebLogic paths, links with
    /// <c>rel="nofollow"</c> or <c>data-no-speculate</c> and links to other sites are always excluded.
    /// </summary>
    [ConfigField(Label = "Speculation Exclusions", Group = "Performance", Order = 3, Collapsed = true)]
    public List<string> SpeculationExclude { get; set; } = [];

    /// <summary>
    /// Adds <c>Link: rel=preload</c> headers for the stylesheets and fonts a page uses (<c>{asset:…}</c>), up to
    /// <see cref="MaxPreloadHints"/>. CDNs such as Cloudflare turn them into <c>103 Early Hints</c>.
    /// </summary>
    [ConfigField(Label = "Preload Hints", Description = "Link preload headers for a page's stylesheets and fonts (CDNs turn them into 103 Early Hints).", Group = "Performance", Order = 4)]
    public bool PreloadHints { get; set; } = true;

    /// <summary>Most preload hints per page.</summary>
    [ConfigField(Label = "Max Preload Hints", Min = 1, Max = 16, Group = "Performance", Order = 5, Collapsed = true)]
    public int MaxPreloadHints { get; set; } = 4;

    /// <summary>
    /// Sends the output-cache tags of a cacheable response as <c>Cache-Tag</c> and <c>Surrogate-Key</c> headers, so a
    /// CDN can purge by tag; evicting tags also calls every registered <c>IWebCdnPurger</c>.
    /// </summary>
    [ConfigField(Label = "CDN Cache Tags", Group = "Performance", Order = 6)]
    public bool CdnCacheTags { get; set; }

    /// <summary>
    /// Seconds a CDN or browser may serve a stale copy of a public, cacheable page while it fetches a new one
    /// (<c>stale-while-revalidate</c>); 0 = not sent.
    /// </summary>
    [ConfigField(Label = "Stale While Revalidate (s)", Min = 0, Max = 86400, Group = "Performance", Order = 7)]
    public int StaleWhileRevalidateSeconds { get; set; }
}
