using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CL.WebLogic.Auth.Events;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Hosting.Services;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Issues, checks and revokes the provider's tokens: code exchange (PKCE), refresh with rotation (a retry within
/// <c>RefreshRetryWindow</c> gets the same answer, any other reuse revokes the grant), client credentials.
/// </summary>
public sealed partial class WebOidcTokenService
{
    private readonly WebIdentityProviderOptions _options;
    private readonly IWebOidcGrantStore _store;
    private readonly WebSigningKeyRing _keys;
    private readonly IWebUserStore _users;
    private readonly IWebOidcClaimsProvider[] _claims;
    private readonly IDataProtector _retryProtector;
    private readonly WebOidcEndpoints _endpoints;
    private readonly WebOidcClients _clients;
    private readonly IWebLogicContext _context;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    public WebOidcTokenService(WebIdentityProviderOptions options, IWebOidcGrantStore store, WebSigningKeyRing keys, IWebUserStore users,
        IEnumerable<IWebOidcClaimsProvider> claims, IDataProtectionProvider protection, WebOidcEndpoints endpoints, WebOidcClients clients, IWebLogicContext context, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _claims = [.. claims ?? []];
        ArgumentNullException.ThrowIfNull(protection);
        _retryProtector = protection.CreateProtector("CL.WebLogic.Identity.RefreshRetry");
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _time = time ?? TimeProvider.System;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Revokes a grant (every token issued for it) and tells the app (<see cref="WebGrantRevokedEvent"/>).</summary>
    public async Task<bool> RevokeGrantAsync(string grantId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(grantId);
        var grant = await _store.FindGrantAsync(grantId, cancellationToken).ConfigureAwait(false);
        if (!await _store.RevokeGrantAsync(grantId, Now, cancellationToken).ConfigureAwait(false))
            return false;
        _context.Events.Publish(new WebGrantRevokedEvent(grantId, grant?.UserId));
        return true;
    }

    /// <summary>True when <paramref name="user"/> may still use tokens of <paramref name="grant"/>.</summary>
    internal bool UserMayUse(WebUser? user, WebOidcGrant grant) =>
        user is not null && !user.IsDisabled && !(user.SuspendedUntil > Now)
        && string.Equals(user.SecurityStamp, grant.SecurityStamp, StringComparison.Ordinal);

    internal async Task<WebOidcTokenResult> ExchangeCodeAsync(WebOidcClient client, string? code, string? redirectUri, string? verifier, CancellationToken cancellationToken)
    {
        if (!client.GrantTypes.Contains("authorization_code", StringComparer.Ordinal))
            return WebOidcTokenResult.Fail("unauthorized_client", "The client may not use authorization codes.");
        if (string.IsNullOrEmpty(code))
            return WebOidcTokenResult.Fail("invalid_request", "code is missing.");
        var now = Now;
        var record = await _store.RedeemCodeAsync(WebOidcCrypto.Hash(code), now, cancellationToken).ConfigureAwait(false);
        if (record is null)
            return WebOidcTokenResult.Fail("invalid_grant", "The code is not valid.");
        if (record.RedeemedAt is not null)
        {
            // A code used twice was stolen or replayed: end everything issued with it.
            await RevokeGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
            _context.Logger.Warning($"OIDC: authorization code of client {record.ClientId} used twice; grant revoked.");
            return WebOidcTokenResult.Fail("invalid_grant", "The code was already used.");
        }
        if (!string.Equals(record.ClientId, client.ClientId, StringComparison.Ordinal) || record.ExpiresAt <= now)
            return WebOidcTokenResult.Fail("invalid_grant", "The code is not valid.");
        if (!string.Equals(record.RedirectUri, redirectUri, StringComparison.Ordinal))
            return WebOidcTokenResult.Fail("invalid_grant", "redirect_uri does not match the authorization request.");
        if (!WebOidcCrypto.CheckPkce(verifier, record.CodeChallenge))
            return WebOidcTokenResult.Fail("invalid_grant", "code_verifier does not match the code challenge.");

        var grant = await _store.FindGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
        if (grant is null || !grant.IsActive(now))
            return WebOidcTokenResult.Fail("invalid_grant", "The authorization was revoked.");
        if (!IssuedHere(grant, client))
            return WebOidcTokenResult.Fail("invalid_grant", "The code is not valid.");
        var user = await _users.FindByIdAsync(grant.UserId!, cancellationToken).ConfigureAwait(false);
        if (!UserMayUse(user, grant))
        {
            await RevokeGrantAsync(grant.Id, cancellationToken).ConfigureAwait(false);
            return WebOidcTokenResult.Fail("invalid_grant", "The account changed since the authorization.");
        }

        var response = await BuildResponseAsync(client, grant, user, grant.Scopes, record.Nonce, includeIdToken: true, now, cancellationToken).ConfigureAwait(false);
        if (IssuesRefreshTokens(client, grant))
            response.Refresh = await NewRefreshTokenAsync(client, grant, now, cancellationToken).ConfigureAwait(false);
        return WebOidcTokenResult.Ok(await response.CompleteAsync(_store, cancellationToken).ConfigureAwait(false));
    }

    internal async Task<WebOidcTokenResult> RefreshAsync(WebOidcClient client, string? refreshToken, string? scope, CancellationToken cancellationToken)
    {
        if (!client.GrantTypes.Contains("refresh_token", StringComparer.Ordinal))
            return WebOidcTokenResult.Fail("unauthorized_client", "The client may not use refresh tokens.");
        if (string.IsNullOrEmpty(refreshToken))
            return WebOidcTokenResult.Fail("invalid_request", "refresh_token is missing.");
        var now = Now;
        var hash = WebOidcCrypto.Hash(refreshToken);
        var record = await _store.FindRefreshTokenAsync(hash, cancellationToken).ConfigureAwait(false);
        if (record is null)
            return WebOidcTokenResult.Fail("invalid_grant", "The refresh token is not valid.");
        if (!string.Equals(record.ClientId, client.ClientId, StringComparison.Ordinal))
        {
            await RevokeGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
            _context.Logger.Warning($"OIDC: a refresh token of client {record.ClientId} was presented by {client.ClientId}; grant revoked.");
            return WebOidcTokenResult.Fail("invalid_grant", "The refresh token is not valid.");
        }
        // A grant counts only at the provider (issuer and tenant) that issued it, retries included.
        var grant = await _store.FindGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
        if (grant is not null && !IssuedHere(grant, client))
            return WebOidcTokenResult.Fail("invalid_grant", "The refresh token is not valid.");
        if (record.UsedAt is not null)
            return await ReusedAsync(record, cancellationToken).ConfigureAwait(false);
        if (record.ExpiresAt <= now)
            return WebOidcTokenResult.Fail("invalid_grant", "The refresh token has expired.");

        if (grant is null || !grant.IsActive(now))
            return WebOidcTokenResult.Fail("invalid_grant", "The authorization was revoked or has expired.");
        var user = grant.UserId is null ? null : await _users.FindByIdAsync(grant.UserId, cancellationToken).ConfigureAwait(false);
        if (!UserMayUse(user, grant))
        {
            await RevokeGrantAsync(grant.Id, cancellationToken).ConfigureAwait(false);
            return WebOidcTokenResult.Fail("invalid_grant", "The account changed since the authorization.");
        }
        var scopes = grant.Scopes;
        if (!string.IsNullOrEmpty(scope))
        {
            var requested = SplitScopes(scope);
            if (requested.Any(s => !grant.Scopes.Contains(s, StringComparer.Ordinal)))
                return WebOidcTokenResult.Fail("invalid_scope", "A refresh can only narrow the granted scopes.");
            scopes = requested;
        }

        var response = await BuildResponseAsync(client, grant, user, scopes, nonce: null, includeIdToken: true, now, cancellationToken).ConfigureAwait(false);
        response.Refresh = NewRefreshToken(client, grant, now);
        var json = response.ToJson();
        var protectedResponse = Convert.ToBase64String(_retryProtector.Protect(JsonSerializer.SerializeToUtf8Bytes(json)));
        if (!await _store.TryUseRefreshTokenAsync(hash, now, protectedResponse, cancellationToken).ConfigureAwait(false))
        {
            // Another request used the token a moment ago: it is either the client's own retry or a thief.
            var current = await _store.FindRefreshTokenAsync(hash, cancellationToken).ConfigureAwait(false);
            return current is null
                ? WebOidcTokenResult.Fail("invalid_grant", "The refresh token is not valid.")
                : await ReusedAsync(current, cancellationToken).ConfigureAwait(false);
        }
        return WebOidcTokenResult.Ok(await response.CompleteAsync(_store, cancellationToken).ConfigureAwait(false));
    }

    // A used refresh token again: the same answer within the retry window, otherwise the family is revoked.
    private async Task<WebOidcTokenResult> ReusedAsync(WebOidcRefreshToken record, CancellationToken cancellationToken)
    {
        if (record.UsedAt is { } usedAt && Now - usedAt <= _options.RefreshRetryWindow && record.ProtectedResponse is { } stored)
        {
            var grant = await _store.FindGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
            // The retry answer holds fresh tokens: only while the account may still use them.
            var user = grant?.UserId is null ? null : await _users.FindByIdAsync(grant.UserId, cancellationToken).ConfigureAwait(false);
            if (grant is not null && grant.IsActive(Now) && (grant.UserId is null || UserMayUse(user, grant)))
            {
                try
                {
                    var json = JsonSerializer.Deserialize<JsonObject>(_retryProtector.Unprotect(Convert.FromBase64String(stored)));
                    if (json is not null)
                        return WebOidcTokenResult.Ok(json);
                }
                catch (CryptographicException)
                {
                    // Fall through: treat as reuse.
                }
            }
        }
        await RevokeGrantAsync(record.GrantId, cancellationToken).ConfigureAwait(false);
        _context.Logger.Warning($"OIDC: a used refresh token of client {record.ClientId} was presented again; grant revoked.");
        return WebOidcTokenResult.Fail("invalid_grant", "The refresh token was already used.");
    }

    internal async Task<WebOidcTokenResult> ClientCredentialsAsync(WebOidcClient client, string? scope, CancellationToken cancellationToken)
    {
        if (client.Type != WebOidcClientType.Confidential || !client.GrantTypes.Contains("client_credentials", StringComparer.Ordinal))
            return WebOidcTokenResult.Fail("unauthorized_client", "The client may not use client credentials.");
        var userScopes = new[] { "openid", "profile", "email", "offline_access" };
        IReadOnlyList<string> scopes = string.IsNullOrEmpty(scope)
            ? [.. client.AllowedScopes.Where(s => !userScopes.Contains(s))]
            : SplitScopes(scope);
        if (scopes.Any(s => userScopes.Contains(s) || !client.AllowedScopes.Contains(s, StringComparer.Ordinal)))
            return WebOidcTokenResult.Fail("invalid_scope", "A scope is not allowed for this client.");
        var now = Now;
        var grant = new WebOidcGrant
        {
            Id = WebOidcCrypto.NewId(),
            ClientId = client.ClientId,
            Scopes = scopes,
            TenantId = _endpoints.RequestTenantId,
            Issuer = _endpoints.Issuer,
            CreatedAt = now,
            ExpiresAt = now + (client.AccessTokenLifetime ?? _options.AccessTokenLifetime)
        };
        await _store.SaveGrantAsync(grant, cancellationToken).ConfigureAwait(false);
        var response = await BuildResponseAsync(client, grant, null, scopes, nonce: null, includeIdToken: false, now, cancellationToken).ConfigureAwait(false);
        return WebOidcTokenResult.Ok(await response.CompleteAsync(_store, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The access token if it is one of the provider's and still valid (grant active, account unchanged); otherwise null.</summary>
    public async Task<WebOidcAccessToken?> ValidateAccessTokenAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || token.Length > WebJwt.MaxLength)
            return null;
        var now = Now;
        string id, grantId;
        IReadOnlyList<string> scopes;
        DateTimeOffset issuedAt, expiresAt;
        if (token.StartsWith(WebOidcCrypto.AccessTokenPrefix, StringComparison.Ordinal))
        {
            var record = await _store.FindAccessTokenAsync(WebOidcCrypto.Hash(token), cancellationToken).ConfigureAwait(false);
            if (record is null || record.ExpiresAt <= now)
                return null;
            (id, grantId, scopes, issuedAt, expiresAt) = (record.Id, record.GrantId, record.Scopes, record.IssuedAt, record.ExpiresAt);
        }
        else
        {
            if (!IsOurs(token))
                return null;
            var keys = await _keys.GetPublicKeysAsync(cancellationToken).ConfigureAwait(false);
            var (claims, _) = WebJwtValidator.Validate(token, keys, new WebJwtValidationParameters
            {
                Issuer = _endpoints.Issuer,
                Audience = _endpoints.AccessTokenAudience,
                Now = now,
                ClockSkew = TimeSpan.FromSeconds(30),
                AllowedTypes = [WebJwtValidationParameters.AccessTokenType],
                CheckAuthorizedParty = false
            });
            if (claims is not { } payload || Text(payload, "jti") is not { } jti || Text(payload, "grant_id") is not { } grant)
                return null;
            (id, grantId, scopes) = (jti, grant, SplitScopes(Text(payload, "scope") ?? ""));
            issuedAt = DateTimeOffset.FromUnixTimeSeconds(payload.GetProperty("iat").GetInt64());
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(payload.GetProperty("exp").GetInt64());
        }
        if (await _store.IsAccessTokenRevokedAsync(id, cancellationToken).ConfigureAwait(false))
            return null;
        var stored = await _store.FindGrantAsync(grantId, cancellationToken).ConfigureAwait(false);
        if (stored is null || !stored.IsActive(now))
            return null;
        // One grant store serves every tenant: a token only counts at the issuer and on the tenant its grant was
        // issued on (opaque tokens are found by hash alone, and without an issuer resolver every tenant shares one iss).
        var client = await _clients.FindAnyAsync(stored.ClientId, cancellationToken).ConfigureAwait(false);
        if (client is null || !IssuedHere(stored, client))
            return null;
        WebUser? user = null;
        if (stored.UserId is not null)
        {
            user = await _users.FindByIdAsync(stored.UserId, cancellationToken).ConfigureAwait(false);
            if (!UserMayUse(user, stored))
                return null;
        }
        return new WebOidcAccessToken { Id = id, Grant = stored, User = user, Scopes = scopes, IssuedAt = issuedAt, ExpiresAt = expiresAt, ClientTenantId = client.TenantId };
    }

    /// <summary>
    /// True when <paramref name="grant"/> was issued by the current request's issuer on its tenant, so its tokens may be
    /// used here. A grant saved by an earlier version (no <see cref="WebOidcGrant.Issuer"/>) falls back to its client's
    /// tenant.
    /// </summary>
    internal bool IssuedHere(WebOidcGrant grant, WebOidcClient? client)
    {
        var tenant = _endpoints.RequestTenantId;
        var issuer = _endpoints.Issuer;
        if (grant.Issuer is not null)
            return string.Equals(grant.Issuer, issuer, StringComparison.Ordinal) && string.Equals(grant.TenantId, tenant, StringComparison.Ordinal);
        return client is not null && (client.TenantId is null || string.Equals(client.TenantId, tenant, StringComparison.Ordinal))
            && string.Equals(_endpoints.IssuerFor(client.TenantId), issuer, StringComparison.Ordinal);
    }

    /// <summary>True when <paramref name="token"/> is a JWT whose issuer is this provider (signature not checked).</summary>
    internal bool IsOurs(string token) =>
        WebJwt.TryParse(token, out var jwt) && Text(jwt.Payload, "iss") is { } iss && string.Equals(iss, _endpoints.Issuer, StringComparison.Ordinal);

    /// <summary>The claims of an ID token this provider signed (expired ones too), or null.</summary>
    internal async Task<JsonElement?> ReadIdTokenHintAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || !WebJwt.TryParse(token, out var jwt) || !IsOurs(token))
            return null;
        var keys = await _keys.GetPublicKeysAsync(cancellationToken).ConfigureAwait(false);
        var key = keys.FirstOrDefault(k => k.KeyId == jwt.KeyId);
        if (key is null || !key.Verify(jwt) || WebJwtValidator.NormalizedType(jwt) is not (null or "jwt"))
            return null;
        return jwt.Payload;
    }

    /// <summary>A signed logout token (back-channel logout) for <paramref name="grant"/>'s client.</summary>
    internal Task<string> CreateLogoutTokenAsync(WebOidcClient client, WebOidcGrant grant, CancellationToken cancellationToken)
    {
        var now = Now;
        var payload = new JsonObject
        {
            // The issuer the user signed in to the app with (the ID token's iss).
            ["iss"] = grant.Issuer ?? _endpoints.IssuerFor(client.TenantId),
            ["aud"] = client.ClientId,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(2).ToUnixTimeSeconds(),
            ["jti"] = WebOidcCrypto.NewId(),
            ["sub"] = grant.UserId,
            ["events"] = new JsonObject { ["http://schemas.openid.net/event/backchannel-logout"] = new JsonObject() }
        };
        if (grant.SessionId is not null)
            payload["sid"] = grant.SessionId;
        return _keys.SignAsync("logout+jwt", payload, cancellationToken);
    }

    /// <summary>The user claims the granted scopes release (ID token and userinfo).</summary>
    internal async Task AddUserClaimsAsync(WebUser user, IReadOnlyCollection<string> scopes, JsonObject claims, CancellationToken cancellationToken)
    {
        foreach (var provider in _claims)
            await provider.AddClaimsAsync(user, scopes, claims, cancellationToken).ConfigureAwait(false);
    }

    internal static IReadOnlyList<string> SplitScopes(string value) =>
        [.. value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)];

    internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IssuesRefreshTokens(WebOidcClient client, WebOidcGrant grant) =>
        client.GrantTypes.Contains("refresh_token", StringComparer.Ordinal) && grant.Scopes.Contains("offline_access", StringComparer.Ordinal);
}
