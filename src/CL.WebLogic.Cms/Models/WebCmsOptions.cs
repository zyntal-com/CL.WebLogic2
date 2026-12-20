namespace CL.WebLogic.Cms.Models;

/// <summary>Settings of the CMS (<c>web.AddCms</c>).</summary>
public sealed class WebCmsOptions
{
    /// <summary>The content types.</summary>
    public IList<WebCmsType> Types { get; } = [];

    /// <summary>The webhooks.</summary>
    public IList<WebCmsWebhook> Webhooks { get; } = [];

    /// <summary>How long a preview link works by default.</summary>
    public TimeSpan PreviewLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>The longest a preview link may work.</summary>
    public TimeSpan MaxPreviewLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Path of the preview page.</summary>
    public string PreviewPath { get; set; } = "/_cms/preview";

    /// <summary>Base path of the JSON API; null to leave it out.</summary>
    public string? ApiPath { get; set; } = "/api/cms/v1";

    /// <summary>
    /// A scope bearer tokens need to read the delivery API; null lets every token read it. It does not make the API
    /// private: requests without credentials and session users can always read published content. To keep entries from
    /// some readers, use <c>IWebCmsEntryAccess</c>; <see cref="ApiPath"/> null leaves out the whole JSON API.
    /// </summary>
    public string? DeliveryScope { get; set; }

    /// <summary>The scope bearer tokens need for the management API (on top of the permissions).</summary>
    public string ManagementScope { get; set; } = "cms:write";

    /// <summary>Permission to create and edit drafts.</summary>
    public string EditPermission { get; set; } = "cms.edit";

    /// <summary>Permission to publish, unpublish, rename and delete.</summary>
    public string PublishPermission { get; set; } = "cms.publish";

    /// <summary>Largest body, in characters.</summary>
    public int MaxBodyLength { get; set; } = 1_000_000;

    /// <summary>Revisions kept per entry (the oldest beyond this are removed; the live one is always kept).</summary>
    public int MaxRevisions { get; set; } = 100;

    /// <summary>Adds a content type.</summary>
    public WebCmsOptions AddType(WebCmsType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Types.Add(type);
        return this;
    }

    /// <summary>Adds a webhook.</summary>
    public WebCmsOptions AddWebhook(string url, string secret, params string[] events)
    {
        Webhooks.Add(new WebCmsWebhook { Url = url, Secret = secret, Events = [.. events] });
        return this;
    }

    /// <summary>The type named <paramref name="name"/>, or null.</summary>
    public WebCmsType? FindType(string? name) => Types.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));

    /// <summary>Throws when the settings are not usable.</summary>
    public void Validate()
    {
        var errors = new List<string>();
        if (Types.Count == 0)
            errors.Add("add at least one content type");
        foreach (var type in Types)
        {
            if (!Services.WebCmsSlugs.IsValid(type.Name))
                errors.Add($"type name '{type.Name}' must be lowercase letters, digits and dashes");
            if (type.PathPrefix.Length > 0 && (!type.PathPrefix.StartsWith('/') || type.PathPrefix.EndsWith('/') || type.PathPrefix.Contains("//", StringComparison.Ordinal)
                || type.PathPrefix.Contains('{', StringComparison.Ordinal)))
                errors.Add($"type '{type.Name}': PathPrefix must be empty or a path like /blog");
            if (string.IsNullOrWhiteSpace(type.Template))
                errors.Add($"type '{type.Name}' needs a Template");
            if (type.PageSize is < 1 or > 500)
                errors.Add($"type '{type.Name}': PageSize must be 1-500");
        }
        foreach (var duplicate in Types.GroupBy(t => t.Name, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"type '{duplicate.Key}' is declared twice");
        foreach (var duplicate in Types.GroupBy(t => t.PathPrefix, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"types {string.Join(", ", duplicate.Select(t => t.Name))} share the path '{duplicate.Key}'");
        foreach (var hook in Webhooks)
        {
            if (!Uri.TryCreate(hook.Url, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
                errors.Add($"webhook '{hook.Url}' must be an https URL");
            if (hook.Secret is not { Length: >= 32 })
                errors.Add($"webhook '{hook.Url}' needs a secret of at least 32 characters");
        }
        if (PreviewLifetime <= TimeSpan.Zero || PreviewLifetime > MaxPreviewLifetime)
            errors.Add("PreviewLifetime must be above zero and at most MaxPreviewLifetime");
        if (!PreviewPath.StartsWith('/') || (ApiPath is { } api && (!api.StartsWith('/') || api.EndsWith('/'))))
            errors.Add("PreviewPath and ApiPath must be local paths");
        if (MaxRevisions < 2 || MaxBodyLength < 1)
            errors.Add("MaxRevisions must be at least 2 and MaxBodyLength above zero");
        if (errors.Count > 0)
            throw new InvalidOperationException("The CMS settings are not valid: " + string.Join("; ", errors) + ".");
    }
}
