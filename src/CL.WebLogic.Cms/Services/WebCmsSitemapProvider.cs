using System.Runtime.CompilerServices;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Seo.Models;
using CL.WebLogic.Seo.Services;

namespace CL.WebLogic.Cms.Services;

/// <summary>Lists the published entries of the request's tenant in the sitemap (and so in llms.txt).</summary>
public sealed class WebCmsSitemapProvider : IWebSitemapProvider
{
    private readonly WebCmsOptions _options;
    private readonly IWebCmsStore _store;
    private readonly IWebCmsEntryAccess _access;

    /// <summary>Creates the provider.</summary>
    public WebCmsSitemapProvider(WebCmsOptions options, IWebCmsStore store, IWebCmsEntryAccess? access = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _access = access ?? new WebCmsOpenAccess();
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await foreach (var entry in _store.StreamPublishedAsync(request.TenantId ?? "", cancellationToken).ConfigureAwait(false))
        {
            if (_options.FindType(entry.Type) is not { InSitemap: true } type || entry.Published is null
                || !await _access.CanReadAsync(entry, null, cancellationToken).ConfigureAwait(false))
                continue;
            yield return new WebSitemapEntry
            {
                Path = WebCmsPublisher.PathOf(type, entry.Slug),
                Title = entry.Published.Title,
                Description = entry.Published.Summary,
                LastModified = entry.PublishedAt
            };
        }
    }
}
