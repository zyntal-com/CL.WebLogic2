using CL.WebLogic.Security.Identity;

namespace CL.WebLogic.Realtime.Models;

/// <summary>
/// What a connection is allowed to receive, captured when it opens. <c>RealtimeSessionMonitor</c> re-checks it every
/// round (session, key, grant, expiry, groups and permissions) and closes the connection when it no longer holds.
/// </summary>
public sealed record WebRealtimeIdentity
{
    /// <summary>Anonymous.</summary>
    public static WebRealtimeIdentity Anonymous { get; } = new();

    /// <summary>User id (null = anonymous).</summary>
    public string? UserId { get; init; }

    /// <summary>Id hash of the session the user signed in with (null for anonymous and non-session schemes); the connection closes when that session ends.</summary>
    public string? SessionId { get; init; }

    /// <summary>Id of the API key the connection was opened with (null otherwise); the connection closes when the key is revoked.</summary>
    public string? ApiKeyId { get; init; }

    /// <summary>The OAuth grant behind a bearer token (claim <c>WebIdentityClaims.GrantId</c>), so the connection can end when it is revoked.</summary>
    public string? GrantId { get; init; }

    /// <summary>
    /// Tenant: the identity's own, or for anonymous visitors the tenant of the host they connected to (so tenant
    /// messages reach them). Null for a tenant-less identity on a tenant-less host.
    /// </summary>
    public string? TenantId { get; init; }

    /// <summary>Groups.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>Resolved permissions.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Member of the Internal audience.</summary>
    public bool IsInternal { get; init; }

    /// <summary>When the credential behind the connection expires (a bearer token's <c>exp</c>); the connection closes then.</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>
    /// The identity the connection was opened with, minus resolved permissions (its scheme, groups, own permissions and
    /// scopes), so its rights can be resolved again while it is open. Null for anonymous connections.
    /// </summary>
    internal WebIdentity? Source { get; init; }

    /// <summary>True when signed in.</summary>
    public bool IsAuthenticated => UserId is not null;
}
