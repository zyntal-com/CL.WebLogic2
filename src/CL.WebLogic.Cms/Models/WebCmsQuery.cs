namespace CL.WebLogic.Cms.Models;

/// <summary>Which entries to list.</summary>
public sealed record WebCmsQuery
{
    /// <summary>The tenant.</summary>
    public string TenantId { get; init; } = string.Empty;

    /// <summary>Only this type; null for all.</summary>
    public string? Type { get; init; }

    /// <summary>Only this status; null for all.</summary>
    public WebCmsEntryStatus? Status { get; init; }

    /// <summary>Entries to skip.</summary>
    public int Skip { get; init; }

    /// <summary>Most entries to return (at most 500).</summary>
    public int Take { get; init; } = 50;
}
