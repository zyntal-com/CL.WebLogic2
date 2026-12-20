namespace CL.WebLogic.Security.Sessions;

/// <summary>
/// Session persistence, supplied by the app (database, Redis, files…). The in-memory default is
/// for development only.
/// </summary>
public interface IWebSessionStore
{
    /// <summary>Loads a session by token hash, or null.</summary>
    Task<WebSessionRecord?> GetAsync(string idHash, CancellationToken cancellationToken);

    /// <summary>Inserts or replaces a session. Used for session ids that were just issued.</summary>
    Task SaveAsync(WebSessionRecord record, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces a session that still exists and never creates one: returns false when no session with
    /// <see cref="WebSessionRecord.IdHash"/> is stored (it was revoked, signed out everywhere or
    /// evicted while the request ran), so a revoked session cannot come back. Implement it as one
    /// conditional write (<c>UPDATE … WHERE IdHash = @id</c>). The default reads the session first and
    /// then saves it, which leaves a small race; stores should override it.
    /// </summary>
    async Task<bool> UpdateAsync(WebSessionRecord record, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (await GetAsync(record.IdHash, cancellationToken).ConfigureAwait(false) is null)
            return false;
        await SaveAsync(record, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Deletes a session.</summary>
    Task DeleteAsync(string idHash, CancellationToken cancellationToken);

    /// <summary>Deletes every session of a user (sign out everywhere); returns the count.</summary>
    Task<int> DeleteForUserAsync(string userId, CancellationToken cancellationToken);

    /// <summary>Deletes sessions whose <see cref="WebSessionRecord.ExpiresAt"/> is before <paramref name="now"/>; returns the count.</summary>
    Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
