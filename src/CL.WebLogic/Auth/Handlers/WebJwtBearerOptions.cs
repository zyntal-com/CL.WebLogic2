using System.Text.Json;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Jose;

namespace CL.WebLogic.Auth.Handlers;

/// <summary>
/// Options of <c>web.AddJwtBearer(...)</c>: JWT access tokens from an OpenID Connect issuer, checked
/// with WebLogic's own JOSE code against the issuer's published keys.
/// </summary>
public sealed record WebJwtBearerOptions
{
    /// <summary>The issuer URL (<c>https</c>); its discovery document must name the same issuer.</summary>
    public required string Authority { get; init; }

    /// <summary>The audience this API answers to; tokens for other audiences are refused.</summary>
    public required string Audience { get; init; }

    /// <summary>
    /// Accepted JOSE <c>typ</c> values. The default accepts RFC 9068 access tokens only, so ID tokens and
    /// client assertions are never taken as access tokens. Issuers that type access tokens as plain
    /// <c>JWT</c> (Microsoft Entra, Auth0, Keycloak) need <c>["at+jwt", "JWT"]</c>; then keep
    /// <see cref="Audience"/> distinct from every client id.
    /// </summary>
    public IReadOnlyList<string> AllowedTypes { get; init; } = [WebJwtValidationParameters.AccessTokenType];

    /// <summary>Tolerated clock difference.</summary>
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>Claim that becomes <see cref="WebIdentity.UserName"/> (falls back to <c>sub</c>).</summary>
    public string NameClaim { get; init; } = "preferred_username";

    /// <summary>Claim with the granted scopes: a space-separated string (<c>scope</c>) or an array (<c>scp</c>).</summary>
    public IReadOnlyList<string> ScopeClaims { get; init; } = ["scope", "scp"];

    /// <summary>Claim with the user's groups (string or array), or null.</summary>
    public string? GroupsClaim { get; init; } = "groups";

    /// <summary>Claim with the user's permissions (string or array), or null.</summary>
    public string? PermissionsClaim { get; init; } = "permissions";

    /// <summary>Claim with the user's tenant, or null when tokens carry none.</summary>
    public string? TenantClaim { get; init; }

    /// <summary>Optional last step: adjust or refuse (return null) the identity built from the claims.</summary>
    public Func<JsonElement, WebIdentity, WebIdentity?>? MapIdentity { get; init; }

    /// <summary>Throws when the options are unusable (startup error).</summary>
    public void Validate()
    {
        WebOidcMetadata.RequireHttps(Authority);
        if (string.IsNullOrWhiteSpace(Audience))
            throw new InvalidOperationException("WebJwtBearerOptions.Audience is required.");
        if (AllowedTypes.Count == 0)
            throw new InvalidOperationException("WebJwtBearerOptions.AllowedTypes must name at least one type.");
    }
}
