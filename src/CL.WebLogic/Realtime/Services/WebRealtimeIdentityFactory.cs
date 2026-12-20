using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Security.Sessions;

namespace CL.WebLogic.Realtime.Services;

/// <summary>Captures what a request's caller may receive (groups, resolved permissions, Internal membership).</summary>
public sealed class WebRealtimeIdentityFactory
{
    private readonly WebPermissionService _permissions;
    private readonly WebLogicConfigHolder _config;

    /// <summary>Creates the factory.</summary>
    public WebRealtimeIdentityFactory(WebPermissionService permissions, WebLogicConfigHolder config)
    {
        _permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>
    /// The caller's realtime identity. Its tenant is the identity's own; an identity of another tenant than the host's
    /// (or without one on a tenant host) fails the same-tenant rule and connects as an anonymous visitor of the host's
    /// tenant, like every anonymous visitor (so <c>PublishToTenantAsync(tenant, …, Public)</c> reaches them).
    /// </summary>
    public async ValueTask<WebRealtimeIdentity> CreateAsync(WebSecurityContext? security, CancellationToken cancellationToken)
    {
        if (security is null)
            return WebRealtimeIdentity.Anonymous;
        var identity = security.Identity;
        if (!identity.IsAuthenticated
            || (security.TenantId is not null && !string.Equals(identity.TenantId, security.TenantId, StringComparison.Ordinal)))
            return security.TenantId is null ? WebRealtimeIdentity.Anonymous : new WebRealtimeIdentity { TenantId = security.TenantId };
        var permissions = (await _permissions.GetAsync(security, cancellationToken).ConfigureAwait(false)).ToList();
        return new WebRealtimeIdentity
        {
            UserId = identity.UserId,
            SessionId = SessionIdHash(security),
            ApiKeyId = identity.Scheme == WebAuthenticationSchemes.ApiKey && identity.Claims.TryGetValue(WebIdentityClaims.KeyId, out var keyId) ? keyId : null,
            GrantId = identity.Claims.TryGetValue(WebIdentityClaims.GrantId, out var grantId) ? grantId : null,
            TenantId = identity.TenantId,
            Groups = identity.Groups,
            Permissions = permissions,
            IsInternal = WebPermissionMatcher.Grants(permissions, _config.Current.Realtime.InternalPermission),
            ExpiresAt = identity.ExpiresAt,
            Source = identity
        };
    }

    // The session behind a session-scheme identity, so the connection can end with it.
    private static string? SessionIdHash(WebSecurityContext security) =>
        security.Identity.Scheme == WebAuthenticationSchemes.Session
        && security.HttpContext.Features.Get<IWebSession>() is LazyWebSession { AuthStage: WebSessionAuthStage.Authenticated } session
        && string.Equals(session.UserId, security.Identity.UserId, StringComparison.Ordinal)
            ? session.Loaded?.IdHash
            : null;
}
