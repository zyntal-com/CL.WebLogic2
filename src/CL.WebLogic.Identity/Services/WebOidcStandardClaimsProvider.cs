using System.Text.Json.Nodes;
using CL.WebLogic.Auth.Users;

namespace CL.WebLogic.Identity.Services;

/// <summary>The built-in claims: <c>profile</c> gives name and preferred_username, <c>email</c> the address and whether it is confirmed.</summary>
public sealed class WebOidcStandardClaimsProvider : IWebOidcClaimsProvider
{
    /// <inheritdoc/>
    public ValueTask AddClaimsAsync(WebUser user, IReadOnlyCollection<string> scopes, JsonObject claims, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(claims);
        if (scopes.Contains("profile"))
        {
            claims["name"] = user.UserName;
            claims["preferred_username"] = user.UserName;
        }
        if (scopes.Contains("email") && user.Email is { Length: > 0 } email)
        {
            claims["email"] = email;
            claims["email_verified"] = user.EmailConfirmed;
        }
        return ValueTask.CompletedTask;
    }
}
