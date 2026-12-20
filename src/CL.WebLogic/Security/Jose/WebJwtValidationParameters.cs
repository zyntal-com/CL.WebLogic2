namespace CL.WebLogic.Security.Jose;

/// <summary>What a JWT must satisfy (an OpenID Connect ID token by default, or an access token).</summary>
public sealed class WebJwtValidationParameters
{
    /// <summary>The JOSE <c>typ</c> of OAuth 2.0 JWT access tokens (RFC 9068).</summary>
    public const string AccessTokenType = "at+jwt";

    /// <summary>
    /// The expected <c>iss</c>. A <c>{tenantid}</c> placeholder (Microsoft's multi-tenant
    /// endpoints) is replaced with the token's own <c>tid</c> claim before comparing.
    /// </summary>
    public required string Issuer { get; init; }

    /// <summary>The audience that must be in <c>aud</c> (for ID tokens the client id).</summary>
    public required string Audience { get; init; }

    /// <summary>The nonce sent with the authorization request, or null to skip the check.</summary>
    public string? Nonce { get; init; }

    /// <summary>The time to validate at.</summary>
    public required DateTimeOffset Now { get; init; }

    /// <summary>Tolerated clock difference.</summary>
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The JOSE <c>typ</c> values accepted (compared without case and without an <c>application/</c>
    /// prefix). Null accepts ID tokens only: no <c>typ</c> or <c>JWT</c>, so an access token
    /// (<see cref="AccessTokenType"/>) or a logout token (<c>logout+jwt</c>) never passes as one;
    /// set <c>["at+jwt"]</c> to accept access tokens only.
    /// </summary>
    public IReadOnlyList<string>? AllowedTypes { get; init; }

    /// <summary>
    /// Apply the ID token <c>azp</c> rules (OpenID Connect Core 3.1.3.7): with several audiences
    /// <c>azp</c> must be present and equal <see cref="Audience"/>. Turn off for access tokens, whose
    /// <c>azp</c> names the client and not the API.
    /// </summary>
    public bool CheckAuthorizedParty { get; init; } = true;
}
