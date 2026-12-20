using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Realtime.Models;

namespace CL.WebLogic.Realtime.Services;

/// <summary>Re-checks the API key and OAuth grant behind a realtime identity against the shared stores.</summary>
internal static class RealtimeCredentials
{
    /// <summary>True while the key exists, is not revoked and has not expired.</summary>
    public static async Task<bool> ApiKeyActiveAsync(IWebApiKeyStore? keys, string keyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (keys is null)
            return true;
        var key = await keys.FindByIdAsync(keyId, cancellationToken).ConfigureAwait(false);
        return key is { RevokedAt: null } && (key.ExpiresAt is not { } expires || expires > now);
    }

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
