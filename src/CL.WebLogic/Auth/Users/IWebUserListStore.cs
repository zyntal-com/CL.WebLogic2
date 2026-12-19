namespace CL.WebLogic.Auth.Users;

/// <summary>
/// Optional <see cref="IWebUserStore"/> capability for admin screens: lists the users of one tenant scope.
/// </summary>
public interface IWebUserListStore
{
    /// <summary>
    /// The users of a tenant scope (<paramref name="tenantId"/> <c>null</c> = users without a tenant), ordered by user name,
    /// optionally filtered by user name or e-mail text. <paramref name="take"/> is capped at 500.
    /// </summary>
    Task<IReadOnlyList<WebUser>> ListAsync(string? tenantId, string? search, int skip, int take, CancellationToken cancellationToken);
}
