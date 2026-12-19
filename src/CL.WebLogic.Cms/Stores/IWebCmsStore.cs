using CL.WebLogic.Cms.Models;

namespace CL.WebLogic.Cms.Stores;

/// <summary>
/// Where entries, revisions and redirects live. <see cref="CreateAsync"/> and <see cref="UpdateAsync"/> must be
/// atomic: a slug is unique per tenant and type, and an update only applies to the version it names.
/// </summary>
public interface IWebCmsStore
{
    /// <summary>The entry, or null.</summary>
    Task<WebCmsEntry?> FindAsync(string tenantId, string id, CancellationToken cancellationToken);

    /// <summary>The entry with this slug, or null.</summary>
    Task<WebCmsEntry?> FindBySlugAsync(string tenantId, string type, string slug, CancellationToken cancellationToken);

    /// <summary>Saves a new entry and its first revision; false when the slug is taken.</summary>
    Task<bool> CreateAsync(WebCmsEntry entry, WebCmsRevision revision, CancellationToken cancellationToken);

    /// <summary>Replaces the entry when it is still at <paramref name="expectedVersion"/> and the slug is free; false otherwise.</summary>
    Task<bool> UpdateAsync(WebCmsEntry entry, long expectedVersion, CancellationToken cancellationToken);

    /// <summary>Deletes the entry, its revisions and the redirects to it.</summary>
    Task<bool> DeleteAsync(string tenantId, string id, CancellationToken cancellationToken);

    /// <summary>Entries matching <paramref name="query"/>, newest first (published by publish time, others by update time).</summary>
    Task<IReadOnlyList<WebCmsEntry>> ListAsync(WebCmsQuery query, CancellationToken cancellationToken);

    /// <summary>Every published entry of the tenant, in a stable order (for the sitemap).</summary>
    IAsyncEnumerable<WebCmsEntry> StreamPublishedAsync(string tenantId, CancellationToken cancellationToken);

    /// <summary>Saves a revision.</summary>
    Task AddRevisionAsync(WebCmsRevision revision, CancellationToken cancellationToken);

    /// <summary>The revision, or null.</summary>
    Task<WebCmsRevision?> FindRevisionAsync(string entryId, int number, CancellationToken cancellationToken);

    /// <summary>The entry's revisions, newest first.</summary>
    Task<IReadOnlyList<WebCmsRevision>> ListRevisionsAsync(string entryId, CancellationToken cancellationToken);

    /// <summary>Removes revisions below <paramref name="belowNumber"/> except <paramref name="keep"/>.</summary>
    Task PruneRevisionsAsync(string entryId, int belowNumber, int? keep, CancellationToken cancellationToken);

    /// <summary>Where an old slug points now, or null.</summary>
    Task<WebCmsRedirect?> FindRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken);

    /// <summary>The redirects that point at <paramref name="toSlug"/>.</summary>
    Task<IReadOnlyList<WebCmsRedirect>> ListRedirectsToAsync(string tenantId, string type, string toSlug, CancellationToken cancellationToken);

    /// <summary>Saves (replaces) a redirect.</summary>
    Task SaveRedirectAsync(WebCmsRedirect redirect, CancellationToken cancellationToken);

    /// <summary>Removes a redirect.</summary>
    Task DeleteRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken);
}
