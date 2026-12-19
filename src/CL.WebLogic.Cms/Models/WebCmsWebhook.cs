namespace CL.WebLogic.Cms.Models;

/// <summary>
/// A URL told about content changes. The JSON body is signed: <c>WebLogic-Signature: t={unix},v1={hex}</c> where
/// v1 is HMAC-SHA256 with <see cref="Secret"/> over <c>{t}.{body}</c>.
/// </summary>
public sealed class WebCmsWebhook
{
    /// <summary>An https URL on the public internet.</summary>
    public required string Url { get; init; }

    /// <summary>The signing secret (at least 32 characters).</summary>
    public required string Secret { get; init; }

    /// <summary>The events to send (<c>published</c>, <c>unpublished</c>, <c>slug-changed</c>, <c>deleted</c>, <c>saved</c>); empty for all.</summary>
    public IList<string> Events { get; init; } = [];
}
