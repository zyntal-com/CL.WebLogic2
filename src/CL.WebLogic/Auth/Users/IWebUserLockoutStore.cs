namespace CL.WebLogic.Auth.Users;

/// <summary>
/// Atomic failed-sign-in counting (avoids lost updates under parallel attempts). A store that
/// implements it should keep <see cref="IWebUserStore.UpdateAsync"/> from writing the lockout state
/// (<see cref="WebUser.FailedAccessCount"/>, <see cref="WebUser.LockoutEnd"/>): flows save copies read
/// earlier in the request, and writing those back would lose a concurrent failure or lift a fresh lock.
/// The built-in stores do; the auth flows change lockout only through these methods.
/// </summary>
public interface IWebUserLockoutStore
{
    /// <summary>Increments the failure count and locks the account until <paramref name="lockUntil"/> once it reaches <paramref name="maxFailures"/>; returns the updated user.</summary>
    Task<WebUser?> RecordFailedAccessAsync(string userId, int maxFailures, DateTimeOffset lockUntil, CancellationToken cancellationToken);

    /// <summary>Clears the failure count and lockout.</summary>
    Task ResetFailedAccessAsync(string userId, CancellationToken cancellationToken);
}
