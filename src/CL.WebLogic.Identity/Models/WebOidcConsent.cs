namespace CL.WebLogic.Identity.Models;

/// <summary>The scopes a user approved for a client.</summary>
public sealed record WebOidcConsent
{
    /// <summary>The user.</summary>
    public required string UserId { get; init; }

    /// <summary>The client.</summary>
    public required string ClientId { get; init; }

    /// <summary>The approved scopes.</summary>
    public required IReadOnlyList<string> Scopes { get; init; }

    /// <summary>When it was given.</summary>
    public required DateTimeOffset GrantedAt { get; init; }
}
