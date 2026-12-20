namespace CL.WebLogic.Identity.Models;

/// <summary>
/// One authorization: a user (or a client acting as itself) allowed a client some scopes. Every token issued for it
/// carries its id; revoking it ends them all.
/// </summary>
public sealed record WebOidcGrant
{
    /// <summary>Random id (the <c>grant_id</c> claim).</summary>
    public required string Id { get; init; }

    /// <summary>The client.</summary>
    public required string ClientId { get; init; }

    /// <summary>The user; null for client credentials.</summary>
    public string? UserId { get; init; }

    /// <summary>The granted scopes.</summary>
    public required IReadOnlyList<string> Scopes { get; init; }

    /// <summary>The sign-in the grant came from (the <c>sid</c> claim).</summary>
    public string? SessionId { get; init; }

    /// <summary>When the user last authenticated.</summary>
    public DateTimeOffset? AuthTime { get; init; }

    /// <summary>How the user authenticated (<c>amr</c>).</summary>
    public IReadOnlyList<string> AuthenticationMethods { get; init; } = [];

    /// <summary>The user's security stamp when granted; a changed stamp ends the grant.</summary>
    public string? SecurityStamp { get; init; }

    /// <summary>
    /// The tenant of the request the grant was issued on (null: no tenant). Its tokens are accepted only on that
    /// tenant's host. Stores must keep it; a grant saved by an earlier version has none and falls back to the client's tenant.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>
    /// The issuer (<c>iss</c>) the grant was issued by. Its tokens are accepted only at that issuer, and logout tokens
    /// are signed with it. Null for a grant saved by an earlier version (the client's tenant decides then).
    /// </summary>
    public string? Issuer { get; init; }

    /// <summary>When it was granted.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>When it ends at the latest.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>When it was revoked; null while active.</summary>
    public DateTimeOffset? RevokedAt { get; init; }

    /// <summary>True when not revoked and not expired at <paramref name="now"/>.</summary>
    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;
}
