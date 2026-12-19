namespace CL.WebLogic.Identity.Models;

/// <summary>A checked authorization request, kept while the user signs in and consents.</summary>
public sealed record WebOidcAuthorizationRequest
{
    /// <summary>The client.</summary>
    public required string ClientId { get; init; }

    /// <summary>The registered redirect URI the answer goes to.</summary>
    public required string RedirectUri { get; init; }

    /// <summary>The requested scopes (all allowed for the client).</summary>
    public required IReadOnlyList<string> Scopes { get; init; }

    /// <summary>The client's state, returned unchanged.</summary>
    public string? State { get; init; }

    /// <summary>The nonce for the ID token.</summary>
    public string? Nonce { get; init; }

    /// <summary>The PKCE S256 challenge.</summary>
    public required string CodeChallenge { get; init; }

    /// <summary>The <c>prompt</c> values (none, login, consent).</summary>
    public IReadOnlyList<string> Prompt { get; init; } = [];

    /// <summary>The <c>max_age</c> in seconds.</summary>
    public long? MaxAge { get; init; }

    /// <summary>The user must have signed in at or after this time (set when sending them to sign in again).</summary>
    public DateTimeOffset? AuthenticatedAfter { get; init; }

    /// <summary>The user was already sent to the sign-in page once for this request.</summary>
    public bool SentToSignIn { get; init; }
}
