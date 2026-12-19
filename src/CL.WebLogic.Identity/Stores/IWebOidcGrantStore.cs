using CL.WebLogic.Identity.Models;

namespace CL.WebLogic.Identity.Stores;

/// <summary>
/// Where the provider keeps grants, codes, pending requests, refresh tokens, opaque access tokens and consents.
/// Secrets are stored as SHA-256 hashes. The default keeps them in memory on one node; a cluster needs a shared
/// store whose <see cref="RedeemCodeAsync"/>, <see cref="TakePendingAsync"/> and <see cref="TryUseRefreshTokenAsync"/>
/// are atomic.
/// </summary>
public interface IWebOidcGrantStore
{
    /// <summary>Saves a new grant.</summary>
    Task SaveGrantAsync(WebOidcGrant grant, CancellationToken cancellationToken);

    /// <summary>The grant with <paramref name="grantId"/>, or null.</summary>
    Task<WebOidcGrant?> FindGrantAsync(string grantId, CancellationToken cancellationToken);

    /// <summary>The user's grants (active or not, until purged).</summary>
    Task<IReadOnlyList<WebOidcGrant>> FindGrantsByUserAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Revokes a grant and drops its refresh and opaque tokens; false when it was not active.</summary>
    Task<bool> RevokeGrantAsync(string grantId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Saves an authorization code.</summary>
    Task SaveCodeAsync(WebOidcAuthorizationCode code, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the code redeemed and returns it as it was before (so a non-null <c>RedeemedAt</c> means a replay);
    /// null when unknown.
    /// </summary>
    Task<WebOidcAuthorizationCode?> RedeemCodeAsync(string codeHash, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Saves a pending authorization or pushed request.</summary>
    Task SavePendingAsync(WebOidcPendingAuthorization pending, CancellationToken cancellationToken);

    /// <summary>The pending authorization, or null when unknown or expired.</summary>
    Task<WebOidcPendingAuthorization?> FindPendingAsync(string handleHash, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Removes and returns the pending authorization (single use), or null when unknown or expired.</summary>
    Task<WebOidcPendingAuthorization?> TakePendingAsync(string handleHash, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Saves a refresh token.</summary>
    Task SaveRefreshTokenAsync(WebOidcRefreshToken token, CancellationToken cancellationToken);

    /// <summary>The refresh token, or null.</summary>
    Task<WebOidcRefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>
    /// Marks an unused refresh token used, with the (encrypted) answer kept for retries. False when it was already
    /// used or is gone — only one caller wins.
    /// </summary>
    Task<bool> TryUseRefreshTokenAsync(string tokenHash, DateTimeOffset usedAt, string protectedResponse, CancellationToken cancellationToken);

    /// <summary>Saves an opaque access token.</summary>
    Task SaveAccessTokenAsync(WebOidcOpaqueToken token, CancellationToken cancellationToken);

    /// <summary>The opaque access token, or null.</summary>
    Task<WebOidcOpaqueToken?> FindAccessTokenAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Revokes one access token by id (<c>jti</c>) until <paramref name="expiresAt"/>.</summary>
    Task RevokeAccessTokenAsync(string tokenId, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>True when the access token with this id was revoked.</summary>
    Task<bool> IsAccessTokenRevokedAsync(string tokenId, CancellationToken cancellationToken);

    /// <summary>Saves (replaces) a consent.</summary>
    Task SaveConsentAsync(WebOidcConsent consent, CancellationToken cancellationToken);

    /// <summary>The user's consent for the client, or null.</summary>
    Task<WebOidcConsent?> FindConsentAsync(string userId, string clientId, CancellationToken cancellationToken);

    /// <summary>The user's consents.</summary>
    Task<IReadOnlyList<WebOidcConsent>> FindConsentsByUserAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Removes a consent (and so asks again next time).</summary>
    Task DeleteConsentAsync(string userId, string clientId, CancellationToken cancellationToken);

    /// <summary>Removes what expired (grants a day after they end, so replays are still recognized).</summary>
    Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
