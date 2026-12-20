using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Realtime.Services;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Lets realtime connections opened with an OAuth access token end when the grant is revoked or expires on any
/// node: the realtime session check asks the grant store.
/// </summary>
public sealed class WebOidcRealtimeGrantCheck : IWebRealtimeGrantCheck
{
    private readonly IWebOidcGrantStore _store;
    private readonly TimeProvider _time;

    /// <summary>Creates the check.</summary>
    public WebOidcRealtimeGrantCheck(IWebOidcGrantStore store, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async Task<bool> IsActiveAsync(string grantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grantId);
        var grant = await _store.FindGrantAsync(grantId, cancellationToken).ConfigureAwait(false);
        return grant is { RevokedAt: null } && grant.ExpiresAt > _time.GetUtcNow();
    }
}
