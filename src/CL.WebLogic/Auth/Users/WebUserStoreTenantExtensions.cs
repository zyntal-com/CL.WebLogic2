namespace CL.WebLogic.Auth.Users;

/// <summary>Tenant-aware look-ups over any <see cref="IWebUserStore"/>.</summary>
public static class WebUserStoreTenantExtensions
{
    /// <summary>
    /// Finds the user a sign-in on <paramref name="tenantId"/> means: the tenant's own user first, then (when
    /// <paramref name="tenantId"/> is set) a user without a tenant, which is allowed on every tenant. Stores
    /// without <see cref="IWebUserTenantStore"/> use their single global look-up.
    /// </summary>
    public static async Task<WebUser?> FindForTenantAsync(this IWebUserStore store, string? tenantId, string login, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store is not IWebUserTenantStore scoped)
            return await store.FindByLoginAsync(login, cancellationToken).ConfigureAwait(false);
        var user = await scoped.FindByLoginAsync(tenantId, login, cancellationToken).ConfigureAwait(false);
        if (user is null && tenantId is not null)
            user = await scoped.FindByLoginAsync(null, login, cancellationToken).ConfigureAwait(false);
        return user;
    }

    /// <summary>The user with this e-mail address in the tenant scope (same rules as <see cref="FindForTenantAsync"/>).</summary>
    public static async Task<WebUser?> FindByEmailForTenantAsync(this IWebUserStore store, string? tenantId, string email, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (store is IWebUserTenantStore scoped)
        {
            var user = await scoped.FindByEmailAsync(tenantId, email, cancellationToken).ConfigureAwait(false);
            if (user is null && tenantId is not null)
                user = await scoped.FindByEmailAsync(null, email, cancellationToken).ConfigureAwait(false);
            return user;
        }

        if (store is IWebUserEmailStore byEmail)
            return await byEmail.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false);
        return await store.FindByLoginAsync(email, cancellationToken).ConfigureAwait(false) is { } found
               && string.Equals(found.Email, email, StringComparison.OrdinalIgnoreCase) ? found : null;
    }

    /// <summary>True when <paramref name="login"/> is already a user name or e-mail inside exactly this tenant scope (no fallback).</summary>
    public static async Task<bool> LoginTakenInScopeAsync(this IWebUserStore store, string? tenantId, string login, string? exceptUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var other = store is IWebUserTenantStore scoped
            ? await scoped.FindByLoginAsync(tenantId, login, cancellationToken).ConfigureAwait(false)
            : await store.FindByLoginAsync(login, cancellationToken).ConfigureAwait(false);
        return other is not null && other.Id != exceptUserId;
    }
}
