namespace CL.WebLogic.Seo.Models;

/// <summary>
/// A language version of a sitemap URL (<c>&lt;xhtml:link rel="alternate" hreflang="…"&gt;</c>).
/// </summary>
/// <param name="Language">BCP 47 language (<c>da</c>, <c>en-GB</c>) or <c>x-default</c>.</param>
/// <param name="Path">Local path, or an absolute https URL for a version on another domain.</param>
public sealed record WebSitemapAlternate(string Language, string Path);
