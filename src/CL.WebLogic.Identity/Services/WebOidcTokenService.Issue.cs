using System.Text.Json.Nodes;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;

namespace CL.WebLogic.Identity.Services;

public sealed partial class WebOidcTokenService
{
    // A token response being built; the opaque token and refresh token are saved when it completes.
    private sealed class PendingResponse
    {
        public required string AccessToken { get; init; }
        public required long ExpiresIn { get; init; }
        public required IReadOnlyList<string> Scopes { get; init; }
        public string? IdToken { get; init; }
        public WebOidcOpaqueToken? Opaque { get; init; }
        public (string Token, WebOidcRefreshToken Record)? Refresh { get; set; }

        public JsonObject ToJson()
        {
            var json = new JsonObject
            {
                ["access_token"] = AccessToken,
                ["token_type"] = "Bearer",
                ["expires_in"] = ExpiresIn,
                ["scope"] = string.Join(' ', Scopes)
            };
            if (IdToken is not null)
                json["id_token"] = IdToken;
            if (Refresh is { } refresh)
                json["refresh_token"] = refresh.Token;
            return json;
        }

        public async Task<JsonObject> CompleteAsync(IWebOidcGrantStore store, CancellationToken cancellationToken)
        {
            if (Opaque is not null)
                await store.SaveAccessTokenAsync(Opaque, cancellationToken).ConfigureAwait(false);
            if (Refresh is { } refresh)
                await store.SaveRefreshTokenAsync(refresh.Record, cancellationToken).ConfigureAwait(false);
            return ToJson();
        }
    }

    private async Task<PendingResponse> BuildResponseAsync(WebOidcClient client, WebOidcGrant grant, WebUser? user, IReadOnlyList<string> scopes,
        string? nonce, bool includeIdToken, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var lifetime = client.AccessTokenLifetime ?? _options.AccessTokenLifetime;
        var expiresAt = now + lifetime;
        if (expiresAt > grant.ExpiresAt)
            expiresAt = grant.ExpiresAt;
        var id = WebOidcCrypto.NewId();
        var opaque = client.AccessTokenFormat == WebAccessTokenFormat.Opaque || scopes.Any(s => _options.FindScope(s)?.Sensitive == true);

        string accessToken;
        WebOidcOpaqueToken? record = null;
        if (opaque)
        {
            accessToken = WebOidcCrypto.NewHandle(WebOidcCrypto.AccessTokenPrefix);
            record = new WebOidcOpaqueToken
            {
                TokenHash = WebOidcCrypto.Hash(accessToken), Id = id, GrantId = grant.Id, ClientId = client.ClientId,
                Scopes = scopes, IssuedAt = now, ExpiresAt = expiresAt
            };
        }
        else
        {
            var payload = new JsonObject
            {
                ["iss"] = _endpoints.Issuer,
                ["sub"] = user?.Id ?? client.ClientId,
                ["aud"] = _endpoints.AccessTokenAudience,
                ["client_id"] = client.ClientId,
                ["iat"] = now.ToUnixTimeSeconds(),
                ["exp"] = expiresAt.ToUnixTimeSeconds(),
                ["jti"] = id,
                ["scope"] = string.Join(' ', scopes),
                ["grant_id"] = grant.Id
            };
            if (grant.AuthTime is { } authTime)
                payload["auth_time"] = authTime.ToUnixTimeSeconds();
            accessToken = await _keys.SignAsync("at+jwt", payload, cancellationToken).ConfigureAwait(false);
        }

        string? idToken = null;
        if (includeIdToken && user is not null && scopes.Contains("openid", StringComparer.Ordinal))
        {
            var claims = new JsonObject
            {
                ["iss"] = _endpoints.Issuer,
                ["sub"] = user.Id,
                ["aud"] = client.ClientId,
                ["iat"] = now.ToUnixTimeSeconds(),
                ["exp"] = (now + _options.IdTokenLifetime).ToUnixTimeSeconds(),
                ["at_hash"] = WebOidcCrypto.LeftHalfHash(accessToken)
            };
            if (grant.AuthTime is { } authTime)
                claims["auth_time"] = authTime.ToUnixTimeSeconds();
            if (nonce is not null)
                claims["nonce"] = nonce;
            if (grant.AuthenticationMethods.Count > 0)
                claims["amr"] = new JsonArray([.. grant.AuthenticationMethods.Select(m => JsonValue.Create(m))]);
            if (grant.SessionId is not null)
                claims["sid"] = grant.SessionId;
            await AddUserClaimsAsync(user, scopes, claims, cancellationToken).ConfigureAwait(false);
            idToken = await _keys.SignAsync("JWT", claims, cancellationToken).ConfigureAwait(false);
        }

        return new PendingResponse
        {
            AccessToken = accessToken,
            ExpiresIn = Math.Max(1, (long)(expiresAt - now).TotalSeconds),
            Scopes = scopes,
            IdToken = idToken,
            Opaque = record
        };
    }

    private (string Token, WebOidcRefreshToken Record) NewRefreshToken(WebOidcClient client, WebOidcGrant grant, DateTimeOffset now)
    {
        var token = WebOidcCrypto.NewHandle(WebOidcCrypto.RefreshTokenPrefix);
        var expiresAt = now + _options.RefreshTokenIdleLifetime;
        if (expiresAt > grant.ExpiresAt)
            expiresAt = grant.ExpiresAt;
        return (token, new WebOidcRefreshToken { TokenHash = WebOidcCrypto.Hash(token), GrantId = grant.Id, ClientId = client.ClientId, ExpiresAt = expiresAt });
    }

    private Task<(string Token, WebOidcRefreshToken Record)?> NewRefreshTokenAsync(WebOidcClient client, WebOidcGrant grant, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult<(string, WebOidcRefreshToken)?>(NewRefreshToken(client, grant, now));
}
