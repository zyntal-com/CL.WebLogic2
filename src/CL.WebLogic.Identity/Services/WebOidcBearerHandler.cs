using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Authenticates the provider's own access tokens on the site's APIs (<c>Authorization: Bearer</c>). Tokens of other
/// issuers are left to the other handlers (<c>AddJwtBearer</c>, API keys).
/// </summary>
public sealed class WebOidcBearerHandler : IWebAuthenticationHandler
{
    /// <summary>Claim holding the client of the token.</summary>
    public const string ClientIdClaim = "client_id";

    private readonly WebOidcTokenService _tokens;

    /// <summary>Creates the handler.</summary>
    public WebOidcBearerHandler(WebOidcTokenService tokens) => _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));

    /// <inheritdoc/>
    public string Scheme => WebAuthenticationSchemes.Bearer;

    /// <inheritdoc/>
    public int Order => 290;

    /// <inheritdoc/>
    public async ValueTask<WebAuthenticationResult> AuthenticateAsync(WebSecurityContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var authorization = context.HttpContext.Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return WebAuthenticationResult.NoResult;
        var token = authorization[7..].Trim();
        if (token.Length == 0 || WebApiKeyFormat.LooksLikeKey(token)
            || !(token.StartsWith(WebOidcCrypto.AccessTokenPrefix, StringComparison.Ordinal) || _tokens.IsOurs(token)))
            return WebAuthenticationResult.NoResult;

        var access = await _tokens.ValidateAccessTokenAsync(token, cancellationToken).ConfigureAwait(false);
        if (access is null)
            return WebAuthenticationResult.Fail("bearer-invalid");

        var user = access.User;
        // Like API keys: a token of one tenant never signs anybody in on another tenant's host.
        var tenantId = user?.TenantId ?? access.Grant.TenantId ?? access.ClientTenantId;
        if (context.TenantId is not null && tenantId is not null && !string.Equals(context.TenantId, tenantId, StringComparison.Ordinal))
            return WebAuthenticationResult.Fail("bearer-tenant");
        var claims = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sub"] = access.Subject,
            [ClientIdClaim] = access.Grant.ClientId,
            [WebIdentityClaims.GrantId] = access.Grant.Id,
            ["jti"] = access.Id,
            ["scope"] = string.Join(' ', access.Scopes)
        };
        if (access.Grant.SessionId is not null)
            claims["sid"] = access.Grant.SessionId;
        return WebAuthenticationResult.Success(new WebIdentity
        {
            // A client acting as itself gets "client:" + id, so it can never collide with a user id.
            UserId = user?.Id ?? "client:" + access.Grant.ClientId,
            UserName = user?.UserName ?? access.Grant.ClientId,
            Scheme = WebAuthenticationSchemes.Bearer,
            IsAmbient = false,
            Groups = user?.Groups ?? [],
            Permissions = user?.Permissions ?? [],
            Scopes = access.Scopes,
            TenantId = tenantId,
            AuthenticationMethods = access.Grant.AuthenticationMethods.Count > 0 ? access.Grant.AuthenticationMethods : ["bearer"],
            AuthenticatedAt = access.Grant.AuthTime,
            ExpiresAt = access.ExpiresAt,
            Claims = claims
        });
    }
}
