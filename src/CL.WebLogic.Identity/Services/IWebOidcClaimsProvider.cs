using System.Text.Json.Nodes;
using CL.WebLogic.Auth.Users;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Adds user claims for the granted scopes to ID tokens and userinfo. Every registered provider runs, in
/// registration order; the built-in one handles <c>profile</c> and <c>email</c>.
/// </summary>
public interface IWebOidcClaimsProvider
{
    /// <summary>Adds the claims <paramref name="scopes"/> release about <paramref name="user"/> to <paramref name="claims"/>.</summary>
    ValueTask AddClaimsAsync(WebUser user, IReadOnlyCollection<string> scopes, JsonObject claims, CancellationToken cancellationToken);
}
