using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Providers;

/// <summary>
/// The access rule of an options provider (<see cref="IWebFormOptionsProvider.AllowAnonymous"/>,
/// <see cref="IWebFormOptionsProvider.Policy"/>), shared by the options endpoint and the form renderer, so
/// options a caller may not fetch are not written into a form either.
/// </summary>
internal static class WebFormOptionsAccess
{
    /// <summary>0 when <paramref name="identity"/> may read the provider's options, else 401 or 403.</summary>
    public static async ValueTask<int> CheckAsync(IWebFormOptionsProvider provider, WebIdentity identity, WebSecurityContext? security,
        IWebAuthorizationService? authorization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!provider.AllowAnonymous && !identity.IsAuthenticated)
            return StatusCodes.Status401Unauthorized;
        if (provider.Policy is null)
            return 0;
        if (security is null || authorization is null)
            return StatusCodes.Status403Forbidden;
        var result = await authorization.AuthorizeAsync(security, provider.Policy, null, cancellationToken).ConfigureAwait(false);
        return result.Succeeded ? 0 : result.Challenge ? StatusCodes.Status401Unauthorized : StatusCodes.Status403Forbidden;
    }
}
