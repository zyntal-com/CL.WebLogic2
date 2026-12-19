namespace CL.WebLogic.Auth.Users;

/// <summary>
/// Optional <see cref="IWebUserStore"/> capability for multi-tenant apps: user names and e-mail addresses are
/// unique per tenant (not globally), so the same person can have an account in two tenants. Without it a
/// store keeps one global name/e-mail space.
/// </summary>
public interface IWebUserTenantStore
{
    /// <summary>
    /// Finds a user by user name or e-mail inside one tenant scope (case-insensitive).
    /// <paramref name="tenantId"/> <c>null</c> means the users that belong to no tenant.
    /// </summary>
    Task<WebUser?> FindByLoginAsync(string? tenantId, string login, CancellationToken cancellationToken);

    /// <summary>Finds a user by e-mail inside one tenant scope (<c>null</c> = users without a tenant).</summary>
    Task<WebUser?> FindByEmailAsync(string? tenantId, string email, CancellationToken cancellationToken);
}
