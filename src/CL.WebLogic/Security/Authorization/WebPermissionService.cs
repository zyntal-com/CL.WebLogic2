using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;

namespace CL.WebLogic.Security.Authorization;

/// <summary>Resolves an identity's permissions once per request through <see cref="IWebPermissionResolver"/>.</summary>
public sealed class WebPermissionService
{
    private static readonly object CacheKey = new();
    private readonly IWebPermissionResolver _resolver;

    /// <summary>Creates the service.</summary>
    public WebPermissionService(IWebPermissionResolver resolver) =>
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));

    /// <summary>The permissions of the request's identity.</summary>
    public async ValueTask<IReadOnlyCollection<string>> GetAsync(WebSecurityContext security, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(security);
        if (Peek(security) is { } cached)
            return cached;
        if (!security.Identity.IsAuthenticated)
            return [];

        var merged = await ResolveAsync(security.Identity, cancellationToken).ConfigureAwait(false);
        security.HttpContext.Items[CacheKey] = (security.Identity, merged);
        return merged;
    }

    /// <summary>
    /// The permissions of <paramref name="identity"/> resolved now, outside a request and without the per-request cache
    /// (realtime connections re-check theirs with it): the identity's own plus the resolver's.
    /// </summary>
    public async ValueTask<IReadOnlyCollection<string>> ResolveAsync(WebIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (!identity.IsAuthenticated)
            return [];
        var resolved = await _resolver.ResolveAsync(identity, cancellationToken).ConfigureAwait(false);
        return identity.Permissions.Concat(resolved).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Permissions already resolved for this request (and identity), or null.</summary>
    public static IReadOnlyCollection<string>? Peek(WebSecurityContext security) =>
        security.HttpContext.Items.TryGetValue(CacheKey, out var value)
        && value is (WebIdentity identity, IReadOnlyCollection<string> permissions)
        && ReferenceEquals(identity, security.Identity)
            ? permissions
            : null;
}
