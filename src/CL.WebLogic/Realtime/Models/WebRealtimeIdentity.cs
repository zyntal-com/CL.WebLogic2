namespace CL.WebLogic.Realtime.Models;

/// <summary>What a connection is allowed to receive, captured when it opens.</summary>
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

    /// <summary>Tenant.</summary>
    public string? TenantId { get; init; }

    /// <summary>Groups.</summary>
    public IReadOnlyList<string> Groups { get; init; } = [];

    /// <summary>Resolved permissions.</summary>
    public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Member of the Internal audience.</summary>
    public bool IsInternal { get; init; }

    /// <summary>True when signed in.</summary>
    public bool IsAuthenticated => UserId is not null;
}
