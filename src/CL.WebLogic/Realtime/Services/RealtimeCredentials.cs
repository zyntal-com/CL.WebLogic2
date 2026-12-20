using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Sessions;

namespace CL.WebLogic.Realtime.Services;

/// <summary>Re-checks the session, API key and OAuth grant behind a realtime identity against the shared stores.</summary>
internal static class RealtimeCredentials
{
    /// <summary>True while the session is signed in and has not expired.</summary>
    public static bool SessionLive(WebSessionRecord? record, DateTimeOffset now) =>
        record is { AuthStage: WebSessionAuthStage.Authenticated } && record.ExpiresAt > now && record.AbsoluteExpiresAt > now;

    /// <summary>The identity a request with this session has now (as the session cookie handler builds it).</summary>
    public static WebIdentity SessionIdentity(WebSessionRecord record) => new()
    {
        UserId = record.UserId,
        UserName = record.UserName,
        Scheme = WebAuthenticationSchemes.Session,
        IsAmbient = true,
        Groups = record.Groups,
        Permissions = record.Permissions,
        AuthenticationMethods = record.AuthenticationMethods,
        TenantId = record.TenantId,
        AuthenticatedAt = record.AuthenticatedAt
    };

    /// <summary>True while the key exists, is not revoked and has not expired.</summary>
    public static async Task<bool> ApiKeyActiveAsync(IWebApiKeyStore? keys, string keyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (keys is null)
            return true;
        return ApiKeyActive(await keys.FindByIdAsync(keyId, cancellationToken).ConfigureAwait(false), now);
    }

    /// <summary>True while the key exists, is not revoked and has not expired.</summary>
    public static bool ApiKeyActive(WebApiKey? key, DateTimeOffset now) =>
        key is { RevokedAt: null } && (key.ExpiresAt is not { } expires || expires > now);

    /// <summary>The identity an API-key connection opened with, with the key's groups, permissions and scopes as they are now.</summary>
    public static WebIdentity ApiKeyIdentity(WebIdentity opened, WebApiKey key) => new()
    {
        UserId = opened.UserId,
        UserName = opened.UserName,
        Scheme = opened.Scheme,
        IsAmbient = opened.IsAmbient,
        Groups = key.Groups,
        Permissions = key.Permissions,
        Scopes = key.Scopes,
        TenantId = opened.TenantId,
        AuthenticationMethods = opened.AuthenticationMethods,
        ExpiresAt = key.ExpiresAt,
        Claims = opened.Claims
    };

    /// <summary>True unless a registered check says the grant ended.</summary>
    public static async Task<bool> GrantActiveAsync(IEnumerable<IWebRealtimeGrantCheck> checks, string grantId, CancellationToken cancellationToken)
    {
        foreach (var check in checks)
        {
            if (!await check.IsActiveAsync(grantId, cancellationToken).ConfigureAwait(false))
                return false;
        }
        return true;
    }

    /// <summary>True when the identity's key and grant (when it has them) are both still active.</summary>
    public static async Task<bool> ActiveAsync(WebRealtimeIdentity identity, IWebApiKeyStore? keys, IEnumerable<IWebRealtimeGrantCheck> checks, DateTimeOffset now, CancellationToken cancellationToken) =>
        (identity.ApiKeyId is not { } keyId || await ApiKeyActiveAsync(keys, keyId, now, cancellationToken).ConfigureAwait(false))
        && (identity.GrantId is not { } grantId || await GrantActiveAsync(checks, grantId, cancellationToken).ConfigureAwait(false));
}
