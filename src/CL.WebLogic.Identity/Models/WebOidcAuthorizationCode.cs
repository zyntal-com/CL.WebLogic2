namespace CL.WebLogic.Identity.Models;

/// <summary>A one-time authorization code (stored by hash).</summary>
public sealed record WebOidcAuthorizationCode
{
    /// <summary>SHA-256 of the code.</summary>
    public required string CodeHash { get; init; }

    /// <summary>The grant the code redeems into.</summary>
    public required string GrantId { get; init; }

    /// <summary>The client.</summary>
    public required string ClientId { get; init; }

    /// <summary>The redirect URI of the request (must be repeated at the token endpoint).</summary>
    public required string RedirectUri { get; init; }

    /// <summary>The PKCE S256 challenge.</summary>
    public required string CodeChallenge { get; init; }

    /// <summary>The request's nonce, copied into the ID token.</summary>
    public string? Nonce { get; init; }

    /// <summary>When it stops working.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was redeemed; a second redemption revokes the grant.</summary>
    public DateTimeOffset? RedeemedAt { get; init; }
}
