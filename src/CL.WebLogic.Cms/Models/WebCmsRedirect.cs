namespace CL.WebLogic.Cms.Models;

/// <summary>An old slug that now answers with a permanent redirect. Always points at a live slug (history is flattened).</summary>
public sealed record WebCmsRedirect
{
    /// <summary>The tenant.</summary>
    public string TenantId { get; init; } = string.Empty;

    /// <summary>The content type.</summary>
    public required string Type { get; init; }

    /// <summary>The old slug.</summary>
    public required string FromSlug { get; init; }

    /// <summary>The current slug.</summary>
    public required string ToSlug { get; init; }
}
