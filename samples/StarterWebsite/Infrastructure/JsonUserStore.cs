using CL.WebLogic.Auth.Users;
using CodeLogic.Core.Results;

namespace StarterWebsite.Infrastructure;

/// <summary>
/// Users in <c>users.json</c>, external logins in <c>external-logins.json</c>. Implements every
/// optional capability (lockout counters, e-mail lookup, external logins) the toolkit looks for.
/// </summary>
public sealed class JsonUserStore : IWebUserStore, IWebUserLockoutStore, IWebUserEmailStore, IWebUserExternalLoginStore, IDisposable
{
    private readonly JsonFileStore<WebUser> _users;
    private readonly JsonFileStore<string> _externalLogins;

    /// <summary>Stores in <paramref name="folder"/>.</summary>
    public JsonUserStore(StarterDataFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _users = new JsonFileStore<WebUser>(folder.File("users.json"));
        _externalLogins = new JsonFileStore<string>(folder.File("external-logins.json"));
    }

    /// <inheritdoc/>
    public Task<WebUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => _users.GetAsync(userId, cancellationToken);

    /// <inheritdoc/>
    public async Task<WebUser?> FindByLoginAsync(string login, CancellationToken cancellationToken) =>
        (await _users.WhereAsync(u => Same(u.UserName, login) || Same(u.Email, login), cancellationToken).ConfigureAwait(false)).FirstOrDefault();

    /// <inheritdoc/>
    public async Task<WebUser?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        (await _users.WhereAsync(u => Same(u.Email, email), cancellationToken).ConfigureAwait(false)).FirstOrDefault();

    /// <inheritdoc/>
    public Task<Result> CreateAsync(WebUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return _users.UpdateAsync(items =>
        {
            var taken = items.ContainsKey(user.Id) || items.Values.Any(u => Same(u.UserName, user.UserName) || (user.Email is not null && Same(u.Email, user.Email)));
            if (taken)
                return (false, Result.Failure(Error.Conflict("starter.duplicate_user", "The user name or e-mail address is already in use.")));
            items[user.Id] = user;
            return (true, Result.Success());
        }, cancellationToken);
    }

    /// <summary>
    /// Replaces the user, but keeps the stored failure count and lockout end: those change only through
    /// <see cref="RecordFailedAccessAsync"/> and <see cref="ResetFailedAccessAsync"/>, so a stale copy cannot undo them.
    /// </summary>
    public Task UpdateAsync(WebUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        return _users.UpdateAsync(items =>
        {
            items[user.Id] = items.TryGetValue(user.Id, out var stored)
                ? user with { FailedAccessCount = stored.FailedAccessCount, LockoutEnd = stored.LockoutEnd }
                : user;
            return (true, true);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<WebUser?> RecordFailedAccessAsync(string userId, int maxFailures, DateTimeOffset lockUntil, CancellationToken cancellationToken) =>
        _users.UpdateAsync(items =>
        {
            if (!items.TryGetValue(userId, out var user))
                return (false, (WebUser?)null);
            var count = user.FailedAccessCount + 1;
            var locks = maxFailures > 0 && count >= maxFailures;
            user = user with { FailedAccessCount = locks ? 0 : count, LockoutEnd = locks ? lockUntil : user.LockoutEnd };
            items[userId] = user;
            return (true, (WebUser?)user);
        }, cancellationToken);

    /// <inheritdoc/>
    public Task ResetFailedAccessAsync(string userId, CancellationToken cancellationToken) =>
        _users.UpdateAsync(items =>
        {
            if (!items.TryGetValue(userId, out var user) || (user.FailedAccessCount == 0 && user.LockoutEnd is null))
                return (false, false);
            items[userId] = user with { FailedAccessCount = 0, LockoutEnd = null };
            return (true, true);
        }, cancellationToken);

    /// <inheritdoc/>
    public async Task<WebUser?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken)
    {
        var userId = await _externalLogins.GetAsync(provider + "|" + providerKey, cancellationToken).ConfigureAwait(false);
        return userId is null ? null : await _users.GetAsync(userId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task AddExternalLoginAsync(string userId, string provider, string providerKey, CancellationToken cancellationToken) =>
        _externalLogins.UpdateAsync(all => (all.TryAdd(provider + "|" + providerKey, userId), true), cancellationToken); // never moves a link

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebExternalLogin>> ListExternalLoginsAsync(string userId, CancellationToken cancellationToken) =>
        _externalLogins.UpdateAsync(all => (false, (IReadOnlyList<WebExternalLogin>)[.. all.Where(p => p.Value == userId)
            .Select(p => p.Key.Split('|', 2)).Select(k => new WebExternalLogin(k[0], k[1]))]), cancellationToken);

    /// <inheritdoc/>
    public async Task<bool> RemoveExternalLoginAsync(string userId, string provider, CancellationToken cancellationToken) =>
        await _externalLogins.RemoveWhereAsync((key, owner) => owner == userId && key.StartsWith(provider + "|", StringComparison.Ordinal), cancellationToken).ConfigureAwait(false) > 0;

    /// <summary>Number of accounts (for the home page).</summary>
    public async Task<int> CountAsync(CancellationToken cancellationToken) =>
        (await _users.WhereAsync(_ => true, cancellationToken).ConfigureAwait(false)).Count;

    /// <inheritdoc/>
    public void Dispose()
    {
        _users.Dispose();
        _externalLogins.Dispose();
    }

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
