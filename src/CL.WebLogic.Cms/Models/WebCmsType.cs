namespace CL.WebLogic.Cms.Models;

/// <summary>A kind of content with its URL and templates.</summary>
public sealed class WebCmsType
{
    /// <summary>The name (<c>page</c>, <c>post</c>): lowercase letters, digits and dashes.</summary>
    public required string Name { get; init; }

    /// <summary>Where its entries live: <c>/blog</c> gives <c>/blog/{slug}</c>; empty for <c>/{slug}</c>.</summary>
    public string PathPrefix { get; init; } = string.Empty;

    /// <summary>The theme template that renders an entry (model: <c>entry</c>, <c>preview</c>).</summary>
    public required string Template { get; init; }

    /// <summary>The theme template of the listing at <see cref="PathPrefix"/> (model: <c>entries</c>, <c>page</c>); null for none.</summary>
    public string? ListTemplate { get; init; }

    /// <summary>Entries per listing page.</summary>
    public int PageSize { get; init; } = 20;

    /// <summary>Published entries are listed in the sitemap.</summary>
    public bool InSitemap { get; init; } = true;

    /// <summary>Entries are also served as Markdown (<c>/blog/x.md</c>) for AI agents.</summary>
    public bool Markdown { get; init; } = true;

    /// <summary>
    /// Output cache policy (<c>web.AddOutputCachePolicy</c>) for the entry and listing pages, or null for none. Cached
    /// pages are tagged per entry and type, so publishing replaces them at once. Ignored unless the registered
    /// <c>IWebCmsEntryAccess</c> answers every anonymous visitor alike (<c>SameForEveryAnonymousReader</c>; the default
    /// open access does).
    /// </summary>
    public string? OutputCachePolicy { get; init; }
}
