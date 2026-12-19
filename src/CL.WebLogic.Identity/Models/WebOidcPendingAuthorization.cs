namespace CL.WebLogic.Identity.Models;

/// <summary>
/// An authorization waiting for the user (to sign in or consent), or a pushed authorization request (PAR); found by
/// a random handle.
/// </summary>
public sealed record WebOidcPendingAuthorization
{
    /// <summary>SHA-256 of the handle.</summary>
    public required string HandleHash { get; init; }

    /// <summary>The checked request.</summary>
    public required WebOidcAuthorizationRequest Request { get; init; }

    /// <summary>When it stops working.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Pushed by the client (PAR): usable once, then kept under a new handle while the user signs in.</summary>
    public bool Pushed { get; init; }
}
