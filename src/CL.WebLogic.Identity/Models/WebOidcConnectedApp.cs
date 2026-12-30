namespace CL.WebLogic.Identity.Models;

/// <summary>An app a user let in: it has their approval, a running authorization, or both.</summary>
public sealed record WebOidcConnectedApp
{
    /// <summary>The <c>client_id</c>.</summary>
    public required string ClientId { get; init; }

    /// <summary>The client's display name (its id when the client is gone).</summary>
    public required string Name { get; init; }

    /// <summary>The scopes it was given.</summary>
    public required IReadOnlyList<string> Scopes { get; init; }

    /// <summary>What those scopes let it do, in the words of the consent page.</summary>
    public required IReadOnlyList<string> Permissions { get; init; }

    /// <summary>When it was last approved or authorized.</summary>
    public required DateTimeOffset LastAuthorizedAt { get; init; }
}
