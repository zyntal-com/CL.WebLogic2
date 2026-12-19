using System.Runtime.CompilerServices;
using CL.WebLogic.Seo.Models;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Supplies the dynamic URLs of the sitemap (posts, products, …). Register with <c>web.AddSitemapProvider&lt;T&gt;()</c>
/// (several are listed in registration order). Return only public pages: the sitemap is served to anyone.
/// Implement <see cref="GetEntriesAsync"/> for short lists, or <see cref="StreamEntriesAsync"/> for large ones (read
/// page by page from the database: the sitemap is written as entries arrive, and split into files of
/// <c>MaxEntries</c>), and for per-tenant entries.
/// </summary>
public interface IWebSitemapProvider
{
    /// <summary>The entries to list, in order.</summary>
    ValueTask<IReadOnlyList<WebSitemapEntry>> GetEntriesAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} must implement GetEntriesAsync or StreamEntriesAsync.");

    /// <summary>The entries for <paramref name="request"/>'s tenant, in a stable order (files are cut by position).</summary>
    async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var entry in await GetEntriesAsync(cancellationToken).ConfigureAwait(false))
            yield return entry;
    }
}
