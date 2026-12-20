using System.Text.Json;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Content.Services;
using CL.WebLogic.Hosting.Services;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Cms.Services;

/// <summary>
/// Creates, edits, publishes and renames entries. Bodies are sanitized on save, every change names the version it
/// changes, and each change runs the publish effects (<see cref="WebCmsPublisher"/>).
/// </summary>
public sealed partial class WebCmsService
{
    private readonly WebCmsOptions _options;
    private readonly IWebCmsStore _store;
    private readonly IWebHtmlSanitizer _sanitizer;
    private readonly WebCmsPublisher _publisher;
    private readonly ITimeLimitedDataProtector _preview;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    public WebCmsService(WebCmsOptions options, IWebCmsStore store, IWebHtmlSanitizer sanitizer, WebCmsPublisher publisher,
        IDataProtectionProvider protection, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _sanitizer = sanitizer ?? throw new ArgumentNullException(nameof(sanitizer));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        ArgumentNullException.ThrowIfNull(protection);
        _preview = protection.CreateProtector("CL.WebLogic.Cms.Preview").ToTimeLimitedDataProtector();
        _time = time ?? TimeProvider.System;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Creates a draft (revision 1).</summary>
    public async Task<Result<WebCmsEntry>> CreateAsync(string tenantId, string type, string? slug, WebCmsContent content, string? userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (_options.FindType(type) is null)
            return Fail<WebCmsEntry>("cms.type", $"There is no content type '{type}'.");
        var checkedContent = Check(content);
        if (checkedContent.IsFailure)
            return Result<WebCmsEntry>.Failure(checkedContent.Error!);
        slug ??= WebCmsSlugs.FromTitle(content.Title);
        if (!WebCmsSlugs.IsValid(slug))
            return Fail<WebCmsEntry>("cms.slug", "The slug may only have lowercase letters, digits and single dashes.");
        var now = Now;
        var entry = new WebCmsEntry
        {
            Id = Guid.CreateVersion7().ToString("N"),
            TenantId = tenantId,
            Type = type,
            Slug = slug,
            Title = checkedContent.Value!.Title,
            CreatedBy = userId,
            CreatedAt = now,
            UpdatedAt = now
        };
        var revision = new WebCmsRevision { EntryId = entry.Id, Number = 1, Content = checkedContent.Value, CreatedBy = userId, CreatedAt = now };
        if (!await _store.CreateAsync(entry, revision, cancellationToken).ConfigureAwait(false))
            return Result<WebCmsEntry>.Failure(Error.Conflict("cms.slug-taken", $"The slug '{slug}' is already used."));
        await _store.DeleteRedirectAsync(tenantId, type, slug, cancellationToken).ConfigureAwait(false);
        await _publisher.ChangedAsync(entry, "saved", [], cancellationToken).ConfigureAwait(false);
        return Result<WebCmsEntry>.Success(entry);
    }

    /// <summary>Saves new content as the next revision (the live revision stays until published).</summary>
    public async Task<Result<WebCmsEntry>> SaveDraftAsync(string tenantId, string id, WebCmsContent content, long expectedVersion, string? userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var checkedContent = Check(content);
        if (checkedContent.IsFailure)
            return Result<WebCmsEntry>.Failure(checkedContent.Error!);
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return NotFound();
        var updated = entry with
        {
            Version = entry.Version + 1,
            LatestRevision = entry.LatestRevision + 1,
            Title = checkedContent.Value!.Title,
            UpdatedAt = Now
        };
        if (!await _store.UpdateAsync(updated, expectedVersion, cancellationToken).ConfigureAwait(false))
            return Stale();
        await _store.AddRevisionAsync(new WebCmsRevision
        {
            EntryId = id, Number = updated.LatestRevision, Content = checkedContent.Value, CreatedBy = userId, CreatedAt = updated.UpdatedAt
        }, cancellationToken).ConfigureAwait(false);
        var below = updated.LatestRevision - _options.MaxRevisions + 1;
        if (below > 1)
            await _store.PruneRevisionsAsync(id, below, updated.PublishedRevision, cancellationToken).ConfigureAwait(false);
        await _publisher.ChangedAsync(updated, "saved", [], cancellationToken).ConfigureAwait(false);
        return Result<WebCmsEntry>.Success(updated);
    }

    /// <summary>Makes <paramref name="revision"/> (default: the newest) live.</summary>
    public async Task<Result<WebCmsEntry>> PublishAsync(string tenantId, string id, int? revision, long expectedVersion, CancellationToken cancellationToken)
    {
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return NotFound();
        var number = revision ?? entry.LatestRevision;
        var stored = await _store.FindRevisionAsync(id, number, cancellationToken).ConfigureAwait(false);
        if (stored is null)
            return Fail<WebCmsEntry>("cms.revision", $"Revision {number} does not exist.");
        var now = Now;
        var updated = entry with
        {
            Version = entry.Version + 1,
            Status = WebCmsEntryStatus.Published,
            PublishedRevision = number,
            Published = stored.Content,
            PublishedAt = now,
            FirstPublishedAt = entry.FirstPublishedAt ?? now,
            UpdatedAt = now
        };
        if (!await _store.UpdateAsync(updated, expectedVersion, cancellationToken).ConfigureAwait(false))
            return Stale();
        await _publisher.ChangedAsync(updated, "published", [_publisher.PathOf(updated)], cancellationToken).ConfigureAwait(false);
        return Result<WebCmsEntry>.Success(updated);
    }

    /// <summary>Takes the entry down (its URL answers 404; the revisions stay).</summary>
    public async Task<Result<WebCmsEntry>> UnpublishAsync(string tenantId, string id, long expectedVersion, CancellationToken cancellationToken)
    {
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return NotFound();
        if (entry.Status != WebCmsEntryStatus.Published)
            return Result<WebCmsEntry>.Success(entry);
        // Taken down: links shared for review stop working too.
        var updated = entry with { Version = entry.Version + 1, Status = WebCmsEntryStatus.Unpublished, Published = null, PublishedRevision = null, UpdatedAt = Now, PreviewsRevokedAt = Now };
        if (!await _store.UpdateAsync(updated, expectedVersion, cancellationToken).ConfigureAwait(false))
            return Stale();
        await _publisher.ChangedAsync(updated, "unpublished", [_publisher.PathOf(updated)], cancellationToken).ConfigureAwait(false);
        return Result<WebCmsEntry>.Success(updated);
    }

    /// <summary>
    /// Renames the entry. Once it has been public, the old slug redirects permanently to the new one, and every older
    /// slug is repointed too (A→B→C becomes A→C), so a redirect never leads to another redirect.
    /// </summary>
    public async Task<Result<WebCmsEntry>> ChangeSlugAsync(string tenantId, string id, string slug, long expectedVersion, CancellationToken cancellationToken)
    {
        if (!WebCmsSlugs.IsValid(slug))
            return Fail<WebCmsEntry>("cms.slug", "The slug may only have lowercase letters, digits and single dashes.");
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return NotFound();
        if (entry.Slug == slug)
            return Result<WebCmsEntry>.Success(entry);
        var updated = entry with { Version = entry.Version + 1, Slug = slug, UpdatedAt = Now };
        if (!await _store.UpdateAsync(updated, expectedVersion, cancellationToken).ConfigureAwait(false))
        {
            var current = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
            return current?.Version == expectedVersion
                ? Result<WebCmsEntry>.Failure(Error.Conflict("cms.slug-taken", $"The slug '{slug}' is already used."))
                : Stale();
        }

        // The new slug is live now: it can no longer redirect anywhere.
        await _store.DeleteRedirectAsync(tenantId, entry.Type, slug, cancellationToken).ConfigureAwait(false);
        if (entry.FirstPublishedAt is not null)
        {
            foreach (var older in await _store.ListRedirectsToAsync(tenantId, entry.Type, entry.Slug, cancellationToken).ConfigureAwait(false))
                await _store.SaveRedirectAsync(older with { ToSlug = slug }, cancellationToken).ConfigureAwait(false);
            await _store.SaveRedirectAsync(new WebCmsRedirect { TenantId = tenantId, Type = entry.Type, FromSlug = entry.Slug, ToSlug = slug }, cancellationToken).ConfigureAwait(false);
            await CheckNoChainAsync(tenantId, entry.Type, slug, cancellationToken).ConfigureAwait(false);
        }
        var oldPath = _publisher.PathOf(entry);
        await _publisher.ChangedAsync(updated, "slug-changed", updated.Status == WebCmsEntryStatus.Published ? [oldPath, _publisher.PathOf(updated)] : [], cancellationToken).ConfigureAwait(false);
        return Result<WebCmsEntry>.Success(updated);
    }

    /// <summary>Deletes the entry, its revisions and the redirects to it.</summary>
    public async Task<Result<bool>> DeleteAsync(string tenantId, string id, CancellationToken cancellationToken)
    {
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null || !await _store.DeleteAsync(tenantId, id, cancellationToken).ConfigureAwait(false))
            return Result<bool>.Failure(Error.NotFound("cms.not-found", "The entry does not exist."));
        await _publisher.ChangedAsync(entry, "deleted", entry.Status == WebCmsEntryStatus.Published ? [_publisher.PathOf(entry)] : [], cancellationToken).ConfigureAwait(false);
        return Result<bool>.Success(true);
    }

    /// <summary>
    /// A published entry by slug, or where its old slug points now. An old slug only redirects to an entry that is
    /// published: the new slug of an entry taken down stays unknown.
    /// </summary>
    public async Task<(WebCmsEntry? Entry, string? RedirectTo)> ResolveAsync(string tenantId, WebCmsType type, string slug, CancellationToken cancellationToken)
    {
        var (entry, redirectTo, _) = await ResolveWithTargetAsync(tenantId, type, slug, cancellationToken).ConfigureAwait(false);
        return (entry, redirectTo);
    }

    // Also returns the published entry a redirect leads to, so callers can check the reader may see it.
    internal async Task<(WebCmsEntry? Entry, string? RedirectTo, WebCmsEntry? Target)> ResolveWithTargetAsync(string tenantId, WebCmsType type, string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (!WebCmsSlugs.IsValid(slug))
            return (null, null, null);
        var entry = await _store.FindBySlugAsync(tenantId, type.Name, slug, cancellationToken).ConfigureAwait(false);
        if (entry is not null)
            return (entry.Status == WebCmsEntryStatus.Published ? entry : null, null, null);
        var redirect = await _store.FindRedirectAsync(tenantId, type.Name, slug, cancellationToken).ConfigureAwait(false);
        if (redirect is null)
            return (null, null, null);
        var target = await _store.FindBySlugAsync(tenantId, type.Name, redirect.ToSlug, cancellationToken).ConfigureAwait(false);
        return target is { Status: WebCmsEntryStatus.Published }
            ? (null, WebCmsPublisher.PathOf(type, redirect.ToSlug), target)
            : (null, null, null);
    }

    /// <summary>Stops every preview link of the entry created so far.</summary>
    public async Task<Result<WebCmsEntry>> RevokePreviewsAsync(string tenantId, string id, long expectedVersion, CancellationToken cancellationToken)
    {
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return NotFound();
        var updated = entry with { Version = entry.Version + 1, PreviewsRevokedAt = Now };
        return await _store.UpdateAsync(updated, expectedVersion, cancellationToken).ConfigureAwait(false)
            ? Result<WebCmsEntry>.Success(updated)
            : Stale();
    }

    /// <summary>
    /// A preview link for one revision of one entry, for <paramref name="tenantId"/> only, working for
    /// <paramref name="lifetime"/> (default <c>PreviewLifetime</c>) or until <see cref="RevokePreviewsAsync"/> or
    /// unpublishing. Anyone with the link can read that revision.
    /// </summary>
    public async Task<Result<string>> CreatePreviewLinkAsync(string tenantId, string id, int? revision, TimeSpan? lifetime, CancellationToken cancellationToken)
    {
        var entry = await _store.FindAsync(tenantId, id, cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return Result<string>.Failure(Error.NotFound("cms.not-found", "The entry does not exist."));
        var number = revision ?? entry.LatestRevision;
        if (await _store.FindRevisionAsync(id, number, cancellationToken).ConfigureAwait(false) is null)
            return Result<string>.Failure(Error.Validation("cms.revision", $"Revision {number} does not exist."));
        var span = lifetime ?? _options.PreviewLifetime;
        if (span <= TimeSpan.Zero || span > _options.MaxPreviewLifetime)
            return Result<string>.Failure(Error.Validation("cms.preview-lifetime", "The preview lifetime is out of range."));
        var token = _preview.Protect(JsonSerializer.Serialize(new PreviewTicket(tenantId, id, number, Now.ToUnixTimeMilliseconds())), Now + span);
        return Result<string>.Success(_options.PreviewPath + "?token=" + Uri.EscapeDataString(token));
    }

    /// <summary>The entry and revision of a preview link, when it is valid for <paramref name="tenantId"/>.</summary>
    public async Task<(WebCmsEntry Entry, WebCmsRevision Revision)?> ReadPreviewAsync(string? token, string tenantId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096)
            return null;
        PreviewTicket? ticket;
        try
        {
            ticket = JsonSerializer.Deserialize<PreviewTicket>(_preview.Unprotect(token, out var expiration));
            if (expiration < Now)
                return null;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException)
        {
            return null;
        }
        if (ticket is null || ticket.TenantId != tenantId)
            return null;
        var entry = await _store.FindAsync(tenantId, ticket.EntryId, cancellationToken).ConfigureAwait(false);
        if (entry?.PreviewsRevokedAt is { } revoked && ticket.IssuedAt <= revoked.ToUnixTimeMilliseconds())
            return null;
        var revision = entry is null ? null : await _store.FindRevisionAsync(entry.Id, ticket.Revision, cancellationToken).ConfigureAwait(false);
        return entry is null || revision is null ? null : (entry, revision);
    }

    // IssuedAt (Unix ms) is 0 in links made before revocation existed: any revocation stops them.
    private sealed record PreviewTicket(string TenantId, string EntryId, int Revision, long IssuedAt = 0);

    // A redirect never points at another redirect, and never at itself.
    private async Task CheckNoChainAsync(string tenantId, string type, string liveSlug, CancellationToken cancellationToken)
    {
        if (await _store.FindRedirectAsync(tenantId, type, liveSlug, cancellationToken).ConfigureAwait(false) is not null)
            throw new InvalidOperationException($"CMS slug history of '{liveSlug}' would form a cycle.");
        foreach (var redirect in await _store.ListRedirectsToAsync(tenantId, type, liveSlug, cancellationToken).ConfigureAwait(false))
        {
            if (redirect.FromSlug == redirect.ToSlug)
                throw new InvalidOperationException($"CMS slug '{liveSlug}' would redirect to itself.");
        }
    }

    private Result<WebCmsContent> Check(WebCmsContent content)
    {
        var title = content.Title?.Trim() ?? "";
        if (title.Length is 0 or > 300)
            return Result<WebCmsContent>.Failure(Error.Validation("cms.title", "The title must be 1-300 characters."));
        if (content.Body.Length > _options.MaxBodyLength)
            return Result<WebCmsContent>.Failure(Error.Validation("cms.body", "The body is too long."));
        if (content.Summary is { Length: > 1000 })
            return Result<WebCmsContent>.Failure(Error.Validation("cms.summary", "The summary must be at most 1000 characters."));
        if (content.Fields.Count > 100 || content.Fields.Any(f => f.Key.Length is 0 or > 100 || f.Value.Length > 10_000))
            return Result<WebCmsContent>.Failure(Error.Validation("cms.fields", "Too many fields, or a field is too long."));
        return Result<WebCmsContent>.Success(content with
        {
            Title = title,
            Summary = string.IsNullOrWhiteSpace(content.Summary) ? null : content.Summary.Trim(),
            Body = _sanitizer.Sanitize(content.Body).Html,
            Fields = new Dictionary<string, string>(content.Fields, StringComparer.Ordinal)
        });
    }

    private static Result<T> Fail<T>(string code, string message) => Result<T>.Failure(Error.Validation(code, message));

    private static Result<WebCmsEntry> NotFound() => Result<WebCmsEntry>.Failure(Error.NotFound("cms.not-found", "The entry does not exist."));

    private static Result<WebCmsEntry> Stale() =>
        Result<WebCmsEntry>.Failure(Error.Conflict("cms.stale", "The entry changed since you loaded it; reload and try again."));
}
