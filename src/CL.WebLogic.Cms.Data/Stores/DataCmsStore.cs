using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CL.Data.Query;
using CL.WebLogic.Cms.Data.Entities;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Data.Services;

namespace CL.WebLogic.Cms.Data.Stores;

/// <summary>
/// CMS content in <c>wl_cms_entries</c>, <c>wl_cms_revisions</c> and <c>wl_cms_redirects</c>. A slug is claimed by a
/// unique index on tenant, type and slug; an update is a conditional <c>UPDATE</c> on the version it replaces.
/// </summary>
public sealed class DataCmsStore : IWebCmsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly WebDataDatabase _db;

    /// <summary>Creates the store.</summary>
    public DataCmsStore(WebDataDatabase db) => _db = db ?? throw new ArgumentNullException(nameof(db));

    /// <inheritdoc/>
    public async Task<WebCmsEntry?> FindAsync(string tenantId, string id, CancellationToken cancellationToken)
    {
        var row = await _db.FindAsync<CmsEntryRow>(e => e.Id == id && e.TenantId == tenantId, cancellationToken).ConfigureAwait(false);
        return row is null ? null : Read(row);
    }

    /// <inheritdoc/>
    public async Task<WebCmsEntry?> FindBySlugAsync(string tenantId, string type, string slug, CancellationToken cancellationToken)
    {
        var row = await _db.FindAsync<CmsEntryRow>(e => e.TenantId == tenantId && e.Type == type && e.Slug == slug, cancellationToken).ConfigureAwait(false);
        return row is null ? null : Read(row);
    }

    /// <inheritdoc/>
    public async Task<bool> CreateAsync(WebCmsEntry entry, WebCmsRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(revision);
        // A taken id is ignored everywhere; a taken slug is ignored on MySQL and reported as a duplicate elsewhere.
        var outcome = await _db.Repository<CmsEntryRow>().InsertIgnoreAsync(Row(entry), cancellationToken).ConfigureAwait(false);
        if (!outcome.IsSuccess && WebDataDatabase.IsDuplicate(outcome.Error))
            return false;
        if (WebDataDatabase.Value(outcome) != InsertOutcome.Inserted)
            return false;
        try
        {
            await AddRevisionAsync(revision, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await _db.Query<CmsEntryRow>().Where(e => e.Id == entry.Id).DeleteAsync(ct: CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        return true;
    }

    /// <inheritdoc/>
    public async Task<bool> UpdateAsync(WebCmsEntry entry, long expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var row = Row(entry);
        var (id, tenant, slug, status, version, sort, json) = (row.Id, row.TenantId, row.Slug, row.Status, row.Version, row.SortUtc, row.EntryJson);
        var outcome = await _db.Query<CmsEntryRow>().Where(e => e.Id == id && e.TenantId == tenant && e.Version == expectedVersion)
            .UpdateAsync(e => new CmsEntryRow { Slug = slug, Status = status, Version = version, SortUtc = sort, EntryJson = json }, cancellationToken).ConfigureAwait(false);
        if (!outcome.IsSuccess && WebDataDatabase.IsDuplicate(outcome.Error))
            return false;
        return WebDataDatabase.Value(outcome) == 1;
    }

    /// <inheritdoc/>
    public async Task<bool> DeleteAsync(string tenantId, string id, CancellationToken cancellationToken)
    {
        var entry = await FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return false;
        return await _db.InTransactionAsync(async (transaction, ct) =>
        {
            WebDataDatabase.Value(await transaction.Query<CmsRevisionRow>().Where(r => r.EntryId == id).DeleteAsync(ct: ct).ConfigureAwait(false));
            WebDataDatabase.Value(await transaction.Query<CmsRedirectRow>()
                .Where(r => r.TenantId == tenantId && r.Type == entry.Type && r.ToSlug == entry.Slug).DeleteAsync(ct: ct).ConfigureAwait(false));
            return WebDataDatabase.Value(await transaction.Query<CmsEntryRow>().Where(e => e.Id == id && e.TenantId == tenantId).DeleteAsync(ct: ct).ConfigureAwait(false)) > 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WebCmsEntry>> ListAsync(WebCmsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = query.TenantId;
        var rows = _db.Query<CmsEntryRow>().Where(e => e.TenantId == tenant);
        if (query.Type is { } type)
            rows = rows.Where(e => e.Type == type);
        if (query.Status is { } wanted)
        {
            var status = (int)wanted;
            rows = rows.Where(e => e.Status == status);
        }
        var list = WebDataDatabase.Value(await rows.OrderByDescending(e => e.SortUtc).ThenBy(e => e.Id)
            .Skip(Math.Max(0, query.Skip)).Take(Math.Clamp(query.Take, 0, 500)).ToListAsync(cancellationToken).ConfigureAwait(false));
        return [.. list.Select(Read)];
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<WebCmsEntry> StreamPublishedAsync(string tenantId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Pages ordered by id: steady memory however many entries there are.
        const int page = 500;
        var published = (int)WebCmsEntryStatus.Published;
        for (var skip = 0; ; skip += page)
        {
            var rows = WebDataDatabase.Value(await _db.Query<CmsEntryRow>()
                .Where(e => e.TenantId == tenantId && e.Status == published)
                .OrderBy(e => e.Id).Skip(skip).Take(page).ToListAsync(cancellationToken).ConfigureAwait(false));
            foreach (var row in rows)
                yield return Read(row);
            if (rows.Count < page)
                yield break;
        }
    }

    /// <inheritdoc/>
    public async Task AddRevisionAsync(WebCmsRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(revision);
        WebDataDatabase.Value(await _db.Repository<CmsRevisionRow>().UpsertAsync(new CmsRevisionRow
        {
            RevisionKey = RevisionKey(revision.EntryId, revision.Number),
            EntryId = revision.EntryId,
            Number = revision.Number,
            RevisionJson = JsonSerializer.Serialize(revision, Json)
        }, null, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<WebCmsRevision?> FindRevisionAsync(string entryId, int number, CancellationToken cancellationToken)
    {
        var key = RevisionKey(entryId, number);
        var row = await _db.FindAsync<CmsRevisionRow>(r => r.RevisionKey == key, cancellationToken).ConfigureAwait(false);
        return row is null ? null : JsonSerializer.Deserialize<WebCmsRevision>(row.RevisionJson, Json);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WebCmsRevision>> ListRevisionsAsync(string entryId, CancellationToken cancellationToken)
    {
        var rows = WebDataDatabase.Value(await _db.Query<CmsRevisionRow>().Where(r => r.EntryId == entryId)
            .OrderByDescending(r => r.Number).ToListAsync(cancellationToken).ConfigureAwait(false));
        return [.. rows.Select(r => JsonSerializer.Deserialize<WebCmsRevision>(r.RevisionJson, Json)!)];
    }

    /// <inheritdoc/>
    public async Task PruneRevisionsAsync(string entryId, int belowNumber, int? keep, CancellationToken cancellationToken)
    {
        var kept = keep ?? -1;
        WebDataDatabase.Value(await _db.Query<CmsRevisionRow>().Where(r => r.EntryId == entryId && r.Number < belowNumber && r.Number != kept)
            .DeleteAsync(ct: cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task<WebCmsRedirect?> FindRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken)
    {
        var key = RedirectKey(tenantId, type, fromSlug);
        var row = await _db.FindAsync<CmsRedirectRow>(r => r.RedirectKey == key, cancellationToken).ConfigureAwait(false);
        return row is null || row.FromSlug != fromSlug ? null : Read(row);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<WebCmsRedirect>> ListRedirectsToAsync(string tenantId, string type, string toSlug, CancellationToken cancellationToken)
    {
        var rows = WebDataDatabase.Value(await _db.Query<CmsRedirectRow>().Where(r => r.TenantId == tenantId && r.Type == type && r.ToSlug == toSlug)
            .ToListAsync(cancellationToken).ConfigureAwait(false));
        return [.. rows.Select(Read)];
    }

    /// <inheritdoc/>
    public async Task SaveRedirectAsync(WebCmsRedirect redirect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redirect);
        WebDataDatabase.Value(await _db.Repository<CmsRedirectRow>().UpsertAsync(new CmsRedirectRow
        {
            RedirectKey = RedirectKey(redirect.TenantId, redirect.Type, redirect.FromSlug),
            TenantId = redirect.TenantId,
            Type = redirect.Type,
            FromSlug = redirect.FromSlug,
            ToSlug = redirect.ToSlug
        }, null, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public async Task DeleteRedirectAsync(string tenantId, string type, string fromSlug, CancellationToken cancellationToken)
    {
        var key = RedirectKey(tenantId, type, fromSlug);
        WebDataDatabase.Value(await _db.Query<CmsRedirectRow>().Where(r => r.RedirectKey == key).DeleteAsync(ct: cancellationToken).ConfigureAwait(false));
    }

    private static CmsEntryRow Row(WebCmsEntry entry) => new()
    {
        Id = entry.Id,
        TenantId = entry.TenantId,
        Type = entry.Type,
        Slug = entry.Slug,
        Status = (int)entry.Status,
        Version = entry.Version,
        SortUtc = WebDataDatabase.Utc(entry.Status == WebCmsEntryStatus.Published && entry.PublishedAt is { } published ? published : entry.UpdatedAt),
        EntryJson = JsonSerializer.Serialize(entry, Json)
    };

    private static WebCmsEntry Read(CmsEntryRow row) => JsonSerializer.Deserialize<WebCmsEntry>(row.EntryJson, Json)! with
    {
        Slug = row.Slug,
        Status = (WebCmsEntryStatus)row.Status,
        Version = row.Version
    };

    private static WebCmsRedirect Read(CmsRedirectRow row) => new() { TenantId = row.TenantId, Type = row.Type, FromSlug = row.FromSlug, ToSlug = row.ToSlug };

    private static string RevisionKey(string entryId, int number) => entryId + ":" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string RedirectKey(string tenantId, string type, string slug) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tenantId + "\0" + type + "\0" + slug)));
}
