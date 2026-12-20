using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Services;

/// <summary>A valid access token of the provider, as resolved by <see cref="WebOidcTokenService.ValidateAccessTokenAsync"/>.</summary>
public sealed record WebOidcAccessToken
{
    /// <summary>The token id (<c>jti</c>).</summary>
    public required string Id { get; init; }

    /// <summary>The grant.</summary>
    public required WebOidcGrant Grant { get; init; }

    /// <summary>The user; null for client credentials.</summary>
    public WebUser? User { get; init; }

    /// <summary>The scopes of this token (may be fewer than the grant's).</summary>
    public required IReadOnlyList<string> Scopes { get; init; }

    /// <summary>When it was issued.</summary>
    public required DateTimeOffset IssuedAt { get; init; }

    /// <summary>When it expires.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>The tenant of the client the token was issued to; null for a client of every tenant.</summary>
    public string? ClientTenantId { get; init; }

    /// <summary>The subject: the user id, or the client id for client credentials.</summary>
    public string Subject => User?.Id ?? Grant.ClientId;
}
