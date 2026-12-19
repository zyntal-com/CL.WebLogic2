namespace CL.WebLogic.Cms.Models;

/// <summary>The content of one revision. The body is sanitized HTML.</summary>
public sealed record WebCmsContent
{
    /// <summary>The title.</summary>
    public required string Title { get; init; }

    /// <summary>A short summary (meta description, listings, llms.txt).</summary>
    public string? Summary { get; init; }

    /// <summary>The body, sanitized when saved.</summary>
    public string Body { get; init; } = string.Empty;

    /// <summary>Extra fields for the template (plain text, encoded when written).</summary>
    public IReadOnlyDictionary<string, string> Fields { get; init; } = new Dictionary<string, string>();
}
