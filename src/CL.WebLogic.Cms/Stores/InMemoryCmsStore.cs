using System.Runtime.CompilerServices;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Security.Services;

namespace CL.WebLogic.Cms.Stores;

/// <summary>The default <see cref="IWebCmsStore"/>: in memory, one node, lost on restart. For development and tests.</summary>
public sealed class InMemoryCmsStore : IWebCmsStore, IWebDevelopmentStore
{
    private readonly Dictionary<(string Tenant, string Id), WebCmsEntry> _entries = [];
    private readonly Dictionary<(string EntryId, int Number), WebCmsRevision> _revisions = [];
    private readonly Dictionary<(string Tenant, string Type, string From), WebCmsRedirect> _redirects = [];
    private readonly Lock _lock = new();

    /// <inheritdoc/>
    public Task<WebCmsEntry?> FindAsync(string tenantId, string id, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult(_entries.GetValueOrDefault((tenantId, id)));
    }

    /// <inheritdoc/>
    public Task<WebCmsEntry?> FindBySlugAsync(string tenantId, string type, string slug, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult(_entries.Values.FirstOrDefault(e => e.TenantId == tenantId && e.Type == type && e.Slug == slug));
    }

    /// <inheritdoc/>
    public Task<bool> CreateAsync(WebCmsEntry entry, WebCmsRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(revision);
        lock (_lock)
        {
            if (_entries.ContainsKey((entry.TenantId, entry.Id)) || SlugTaken(entry))
                return Task.FromResult(false);
            _entries[(entry.TenantId, entry.Id)] = entry;
            _revisions[(revision.EntryId, revision.Number)] = revision;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<bool> UpdateAsync(WebCmsEntry entry, long expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_lock)
        {
            if (!_entries.TryGetValue((entry.TenantId, entry.Id), out var current) || current.Version != expectedVersion || SlugTaken(entry))
                return Task.FromResult(false);
            _entries[(entry.TenantId, entry.Id)] = entry;
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<bool> DeleteAsync(string tenantId, string id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_entries.Remove((tenantId, id), out var entry))
                return Task.FromResult(false);
            foreach (var key in _revisions.Keys.Where(k => k.EntryId == id).ToList())
                _revisions.Remove(key);
            foreach (var key in _redirects.Where(r => r.Key.Tenant == tenantId && r.Key.Type == entry.Type && r.Value.ToSlug == entry.Slug).Select(r => r.Key).ToList())
                _redirects.Remove(key);
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebCmsEntry>> ListAsync(WebCmsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        lock (_lock)
        {
            return Task.FromResult<IReadOnlyList<WebCmsEntry>>([.. _entries.Values
                .Where(e => e.TenantId == query.TenantId && (query.Type is null || e.Type == query.Type) && (query.Status is null || e.Status == query.Status))
                .OrderByDescending(e => e.Status == WebCmsEntryStatus.Published ? e.PublishedAt : e.UpdatedAt).ThenBy(e => e.Id, StringComparer.Ordinal)
                .Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 0, 500))]);
        }
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<WebCmsEntry> StreamPublishedAsync(string tenantId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<WebCmsEntry> entries;
        lock (_lock)
            entries = [.. _entries.Values.Where(e => e.TenantId == tenantId && e.Status == WebCmsEntryStatus.Published).OrderBy(e => e.Id, StringComparer.Ordinal)];
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return entry;
        }
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task AddRevisionAsync(WebCmsRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(revision);
        lock (_lock)
            _revisions[(revision.EntryId, revision.Number)] = revision;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebCmsRevision?> FindRevisionAsync(string entryId, int number, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult(_revisions.GetValueOrDefault((entryId, number)));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebCmsRevision>> ListRevisionsAsync(string entryId, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<WebCmsRevision>>([.. _revisions.Values.Where(r => r.EntryId == entryId).OrderByDescending(r => r.Number)]);
    }

    /// <inheritdoc/>
    public Task PruneRevisionsAsync(string entryId, int belowNumber, int? keep, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var key in _revisions.Keys.Where(k => k.EntryId == entryId && k.Number < belowNumber && k.Number != keep).ToList())
                _revisions.Remove(key);
        }
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebCmsRedirect?> FindRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult(_redirects.GetValueOrDefault((tenantId, type, fromSlug)));
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebCmsRedirect>> ListRedirectsToAsync(string tenantId, string type, string toSlug, CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult<IReadOnlyList<WebCmsRedirect>>([.. _redirects.Values.Where(r => r.TenantId == tenantId && r.Type == type && r.ToSlug == toSlug)]);
    }

    /// <inheritdoc/>
    public Task SaveRedirectAsync(WebCmsRedirect redirect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redirect);
        lock (_lock)
            _redirects[(redirect.TenantId, redirect.Type, redirect.FromSlug)] = redirect;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task DeleteRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken)
    {
        lock (_lock)
            _redirects.Remove((tenantId, type, fromSlug));
        return Task.CompletedTask;
    }

    private bool SlugTaken(WebCmsEntry entry) =>
        _entries.Values.Any(e => e.Id != entry.Id && e.TenantId == entry.TenantId && e.Type == entry.Type && e.Slug == entry.Slug);
}
