namespace CL.WebLogic.Identity.Models;

/// <summary>A scope clients may ask for.</summary>
public sealed class WebOidcScope
{
    /// <summary>The scope name (<c>openid</c>, <c>orders:read</c>).</summary>
    public required string Name { get; init; }

    /// <summary>What the user agrees to, shown on the consent page.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// Access tokens carrying this scope are opaque (revocable at once, never readable by the client) even when the
    /// client gets JWTs otherwise.
    /// </summary>
    public bool Sensitive { get; init; }

    /// <summary>The user claims this scope releases (see <c>IWebOidcClaimsProvider</c>).</summary>
    public IList<string> Claims { get; init; } = [];
}
