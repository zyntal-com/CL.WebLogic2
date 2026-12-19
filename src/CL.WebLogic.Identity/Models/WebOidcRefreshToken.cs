namespace CL.WebLogic.Identity.Models;

/// <summary>A refresh token (stored by hash). Each use replaces it; the answer is kept briefly for retries.</summary>
public sealed record WebOidcRefreshToken
{
    /// <summary>SHA-256 of the token.</summary>
    public required string TokenHash { get; init; }

    /// <summary>The grant (the token family).</summary>
    public required string GrantId { get; init; }

    /// <summary>The client.</summary>
    public required string ClientId { get; init; }

    /// <summary>When it stops working unused.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was used; null while unused.</summary>
    public DateTimeOffset? UsedAt { get; init; }

    /// <summary>The token response of that use, encrypted, for a retry within the retry window.</summary>
    public string? ProtectedResponse { get; init; }
}
