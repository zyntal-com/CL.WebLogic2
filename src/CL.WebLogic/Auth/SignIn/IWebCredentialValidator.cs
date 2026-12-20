using CL.WebLogic.Security.Pipeline;

namespace CL.WebLogic.Auth.SignIn;

/// <summary>Checks a login and password (throttling, lockout, hash upgrade) without signing in.</summary>
public interface IWebCredentialValidator
{
    /// <summary>Validates the credentials.</summary>
    Task<WebSignInResult> ValidateAsync(string login, string password, WebSecurityContext security, CancellationToken cancellationToken);

    /// <summary>
    /// Validates the password of a user already known by id (re-authentication, password change), with
    /// the same throttling and lockout. Looking the user up by name could find another account with
    /// that name (a tenant's user and a global one). The default validates by
    /// <see cref="Users.WebUser.UserName"/>; callers still check that the result is the same user.
    /// </summary>
    Task<WebSignInResult> ValidateUserAsync(Users.WebUser user, string password, WebSecurityContext security, CancellationToken cancellationToken) =>
        ValidateAsync((user ?? throw new ArgumentNullException(nameof(user))).UserName, password, security, cancellationToken);
}
