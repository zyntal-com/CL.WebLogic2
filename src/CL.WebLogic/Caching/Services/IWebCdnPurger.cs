namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Purges tagged responses from a CDN (Cloudflare, Fastly, Bunny…) when WebLogic evicts tags
/// (<see cref="IWebCacheInvalidator.EvictTagsAsync"/>). Register with <c>web.AddCdnPurger&lt;T&gt;()</c>; pair with
/// <c>performance.cdnCacheTags</c> so the CDN knows each response's tags.
/// </summary>
public interface IWebCdnPurger
{
    /// <summary>Purges everything tagged with any of <paramref name="tags"/>.</summary>
    ValueTask PurgeTagsAsync(IReadOnlyList<string> tags, CancellationToken cancellationToken);
}
