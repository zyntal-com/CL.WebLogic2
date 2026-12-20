namespace CL.WebLogic.Realtime.Services;

/// <summary>
/// Says whether an OAuth grant (claim <c>WebIdentityClaims.GrantId</c>) can still be used. The realtime session
/// check and ticket redemption ask it, so a grant revoked on another node ends this node's connections too.
/// The identity provider package registers one; with none registered, grants are only closed by
/// <see cref="Auth.Events.WebGrantRevokedEvent"/> on the node that revoked them.
/// </summary>
public interface IWebRealtimeGrantCheck
{
    /// <summary>True while <paramref name="grantId"/> exists, is not revoked and has not expired.</summary>
    Task<bool> IsActiveAsync(string grantId, CancellationToken cancellationToken);
}
