namespace CL.WebLogic.Auth.Users;

/// <summary>Links external identities (Steam, OpenID Connect…) to users.</summary>
public interface IWebUserExternalLoginStore
{
    /// <summary>The user linked to <paramref name="provider"/> / <paramref name="providerKey"/>, or null.</summary>
    Task<WebUser?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken);

    /// <summary>
    /// Links an external identity to a user. An identity already linked to another user must stay with that user
    /// (ignore the call, or throw): a link never moves from one account to another.
    /// </summary>
    Task AddExternalLoginAsync(string userId, string provider, string providerKey, CancellationToken cancellationToken);

    /// <summary>
    /// The user's external identities (for a "connected accounts" page). Stores written before 5.2.39 do not implement
    /// it and throw <see cref="NotSupportedException"/>.
    /// </summary>
    Task<IReadOnlyList<WebExternalLogin>> ListExternalLoginsAsync(string userId, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} does not support listing external logins.");

    /// <summary>
    /// Unlinks the user's identity at <paramref name="provider"/>; false when there was none. Stores written before
    /// 4.9.9 do not implement it and throw <see cref="NotSupportedException"/>.
    /// </summary>
    Task<bool> RemoveExternalLoginAsync(string userId, string provider, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} does not support unlinking external logins.");

    /// <summary>
    /// Unlinks every external identity of the user; returns how many were removed. Used when the owner of
    /// an e-mail address claims an account someone else registered with it (the squatter's links must
    /// not keep working). Stores written before 5.1 do not implement it and throw
    /// <see cref="NotSupportedException"/>.
    /// </summary>
    Task<int> RemoveExternalLoginsAsync(string userId, CancellationToken cancellationToken) =>
        throw new NotSupportedException($"{GetType().Name} does not support unlinking all external logins of a user.");
}
