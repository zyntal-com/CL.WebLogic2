namespace CL.WebLogic.Cms.Models;

/// <summary>A piece of content (a page, a post…) with its live revision.</summary>
public sealed record WebCmsEntry
{
    /// <summary>Random id.</summary>
    public required string Id { get; init; }

    /// <summary>The tenant ("" without tenants).</summary>
    public string TenantId { get; init; } = string.Empty;

    /// <summary>The content type (<see cref="WebCmsType.Name"/>).</summary>
    public required string Type { get; init; }

    /// <summary>The URL slug, unique per tenant and type.</summary>
    public required string Slug { get; init; }

    /// <summary>Draft, published or unpublished.</summary>
    public WebCmsEntryStatus Status { get; init; }

    /// <summary>Bumped on every change; updates must name the version they change (optimistic concurrency).</summary>
    public long Version { get; init; } = 1;

    /// <summary>The newest revision number.</summary>
    public int LatestRevision { get; init; } = 1;

    /// <summary>The live revision number.</summary>
    public int? PublishedRevision { get; init; }

    /// <summary>The title of the newest revision (for editors' lists).</summary>
    public required string Title { get; init; }

    /// <summary>The live content (a copy of the published revision).</summary>
    public WebCmsContent? Published { get; init; }

    /// <summary>Who created it.</summary>
    public string? CreatedBy { get; init; }

    /// <summary>When it was created.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it last changed.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>When the live revision was published.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>When it was first published (kept when republished).</summary>
    public DateTimeOffset? FirstPublishedAt { get; init; }

    /// <summary>
    /// Preview links created up to this moment no longer work (set by <c>RevokePreviewsAsync</c> and when the entry is
    /// unpublished). A custom store must keep it for revocation to work.
    /// </summary>
    public DateTimeOffset? PreviewsRevokedAt { get; init; }
}
