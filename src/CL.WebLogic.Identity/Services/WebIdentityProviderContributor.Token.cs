using System.Text.Json.Nodes;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Jose;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Identity.Services;

public sealed partial class WebIdentityProviderContributor
{
    private async ValueTask<WebResult> TokenAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (form is null)
            return OAuthError("invalid_request", "A parameter is repeated.");
        var (client, error) = await AuthenticateClientAsync(request, form, cancellationToken).ConfigureAwait(false);
        if (client is null)
            return error!;
        var result = form.GetValueOrDefault("grant_type") switch
        {
            "authorization_code" => await _tokens.ExchangeCodeAsync(client, form.GetValueOrDefault("code"), form.GetValueOrDefault("redirect_uri"),
                form.GetValueOrDefault("code_verifier"), cancellationToken).ConfigureAwait(false),
            "refresh_token" => await _tokens.RefreshAsync(client, form.GetValueOrDefault("refresh_token"), form.GetValueOrDefault("scope"), cancellationToken).ConfigureAwait(false),
            "client_credentials" => await _tokens.ClientCredentialsAsync(client, form.GetValueOrDefault("scope"), cancellationToken).ConfigureAwait(false),
            null => WebOidcTokenResult.Fail("invalid_request", "grant_type is missing."),
            _ => WebOidcTokenResult.Fail("unsupported_grant_type", "The grant type is not supported.")
        };
        return result.Response is { } response ? Json(response) : OAuthError(result.Error!, result.Description!);
    }

    private async ValueTask<WebResult> PushAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (form is null)
            return OAuthError("invalid_request", "A parameter is repeated.");
        var (client, error) = await AuthenticateClientAsync(request, form, cancellationToken).ConfigureAwait(false);
        if (client is null)
            return error!;
        if (form.ContainsKey("request_uri"))
            return OAuthError("invalid_request", "request_uri cannot be pushed.");
        var result = Check(client, form);
        if (result.Request is null)
            return OAuthError(result.Error ?? "invalid_request", result.Description ?? result.PageError!);
        var handle = WebOidcCrypto.NewHandle();
        await _store.SavePendingAsync(new WebOidcPendingAuthorization
        {
            HandleHash = WebOidcCrypto.Hash(handle),
            Request = result.Request,
            ExpiresAt = Now + _options.PushedRequestLifetime,
            Pushed = true
        }, cancellationToken).ConfigureAwait(false);
        return Json(new JsonObject
        {
            ["request_uri"] = WebOidcEndpoints.RequestUriPrefix + handle,
            ["expires_in"] = (long)_options.PushedRequestLifetime.TotalSeconds
        }, StatusCodes.Status201Created);
    }

    // RFC 7009: always 200 for tokens that are unknown or belong to another client.
    private async ValueTask<WebResult> RevokeAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (form is null)
            return OAuthError("invalid_request", "A parameter is repeated.");
        var (client, error) = await AuthenticateClientAsync(request, form, cancellationToken).ConfigureAwait(false);
        if (client is null)
            return error!;
        if (form.GetValueOrDefault("token") is not { } token)
            return OAuthError("invalid_request", "token is missing.");

        if (token.StartsWith(WebOidcCrypto.RefreshTokenPrefix, StringComparison.Ordinal))
        {
            var record = await _store.FindRefreshTokenAsync(WebOidcCrypto.Hash(token), cancellationToken).ConfigureAwait(false);
            if (record is not null && record.ClientId == client.ClientId && await IssuedHereAsync(record.GrantId, client, cancellationToken).ConfigureAwait(false))
                await _tokens.RevokeGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
        }
        else if (token.StartsWith(WebOidcCrypto.AccessTokenPrefix, StringComparison.Ordinal))
        {
            var record = await _store.FindAccessTokenAsync(WebOidcCrypto.Hash(token), cancellationToken).ConfigureAwait(false);
            if (record is not null && record.ClientId == client.ClientId && await IssuedHereAsync(record.GrantId, client, cancellationToken).ConfigureAwait(false))
                await _store.RevokeAccessTokenAsync(record.Id, record.ExpiresAt, cancellationToken).ConfigureAwait(false);
        }
        else if (_tokens.IsOurs(token) && WebJwt.TryParse(token, out var jwt))
        {
            var keys = await _keys.GetPublicKeysAsync(cancellationToken).ConfigureAwait(false);
            if (keys.FirstOrDefault(k => k.KeyId == jwt.KeyId) is { } key && key.Verify(jwt)
                && WebOidcTokenService.Text(jwt.Payload, "client_id") == client.ClientId
                && WebOidcTokenService.Text(jwt.Payload, "jti") is { } jti
                && jwt.Payload.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var expires)
                && WebOidcTokenService.Text(jwt.Payload, "grant_id") is { } grantId
                && await IssuedHereAsync(grantId, client, cancellationToken).ConfigureAwait(false))
                await _store.RevokeAccessTokenAsync(jti, DateTimeOffset.FromUnixTimeSeconds(expires), cancellationToken).ConfigureAwait(false);
        }
        return WebResult.Status(StatusCodes.Status200OK).WithHeader("Cache-Control", "no-store");
    }

    // True when the grant was issued on this tenant at this issuer (revoking from elsewhere is ignored, as RFC 7009 allows).
    private async Task<bool> IssuedHereAsync(string grantId, WebOidcClient client, CancellationToken cancellationToken) =>
        await _store.FindGrantAsync(grantId, cancellationToken).ConfigureAwait(false) is { } grant && _tokens.IssuedHere(grant, client);

    // RFC 7662, for confidential clients: their own tokens, or any token for a client with MayIntrospectAnyToken.
    private async ValueTask<WebResult> IntrospectAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await ReadParametersAsync(request, cancellationToken).ConfigureAwait(false);
        if (form is null)
            return OAuthError("invalid_request", "A parameter is repeated.");
        var (client, error) = await AuthenticateClientAsync(request, form, cancellationToken).ConfigureAwait(false);
        if (client is null)
            return error!;
        if (client.Type != WebOidcClientType.Confidential)
            return OAuthError("invalid_client", "Only confidential clients may introspect tokens.", StatusCodes.Status401Unauthorized);
        if (form.GetValueOrDefault("token") is not { } token)
            return OAuthError("invalid_request", "token is missing.");
        var inactive = new JsonObject { ["active"] = false };
        var now = Now;

        if (token.StartsWith(WebOidcCrypto.RefreshTokenPrefix, StringComparison.Ordinal))
        {
            var record = await _store.FindRefreshTokenAsync(WebOidcCrypto.Hash(token), cancellationToken).ConfigureAwait(false);
            if (record is null || record.ClientId != client.ClientId || record.UsedAt is not null || record.ExpiresAt <= now)
                return Json(inactive);
            var grant = await _store.FindGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
            if (grant is null || !grant.IsActive(now) || !_tokens.IssuedHere(grant, client))
                return Json(inactive);
            return Json(new JsonObject
            {
                ["active"] = true, ["token_type"] = "refresh_token", ["client_id"] = grant.ClientId, ["sub"] = grant.UserId,
                ["scope"] = string.Join(' ', grant.Scopes), ["exp"] = record.ExpiresAt.ToUnixTimeSeconds(), ["iss"] = _endpoints.Issuer
            });
        }

        var access = await _tokens.ValidateAccessTokenAsync(token, cancellationToken).ConfigureAwait(false);
        // RFC 7662 section 4: only the token's own client, or a resource server allowed to, learns about it.
        if (access is null || (access.Grant.ClientId != client.ClientId && !client.MayIntrospectAnyToken))
            return Json(inactive);
        var body = new JsonObject
        {
            ["active"] = true,
            ["token_type"] = "Bearer",
            ["client_id"] = access.Grant.ClientId,
            ["sub"] = access.Subject,
            ["scope"] = string.Join(' ', access.Scopes),
            ["iat"] = access.IssuedAt.ToUnixTimeSeconds(),
            ["exp"] = access.ExpiresAt.ToUnixTimeSeconds(),
            ["iss"] = _endpoints.Issuer,
            ["aud"] = _endpoints.AccessTokenAudience,
            ["jti"] = access.Id
        };
        if (access.User is { } user)
            body["username"] = user.UserName;
        if (access.Grant.AuthTime is { } authTime)
            body["auth_time"] = authTime.ToUnixTimeSeconds();
        return Json(body);
    }
}
