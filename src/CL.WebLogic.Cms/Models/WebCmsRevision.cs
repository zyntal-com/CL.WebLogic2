namespace CL.WebLogic.Cms.Models;

/// <summary>One saved version of an entry's content.</summary>
public sealed record WebCmsRevision
{
    /// <summary>The entry.</summary>
    public required string EntryId { get; init; }

    /// <summary>1, 2, 3…</summary>
    public required int Number { get; init; }

    /// <summary>The content.</summary>
    public required WebCmsContent Content { get; init; }

    /// <summary>Who saved it.</summary>
    public string? CreatedBy { get; init; }

    /// <summary>When it was saved.</summary>
    public required DateTimeOffset CreatedAt { get; init; }
}
