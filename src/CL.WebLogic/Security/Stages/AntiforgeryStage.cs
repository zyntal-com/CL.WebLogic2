using CL.WebLogic.Security.Antiforgery;
using CL.WebLogic.Security.Models;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Security.Services;
using CL.WebLogic.Security.Sessions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CL.WebLogic.Security.Stages;

/// <summary>
/// CSRF protection for every unsafe request — anonymous ones and the fallback route included.
/// Checks <c>Sec-Fetch-Site</c> and <c>Origin</c>/<c>Referer</c>, then the synchronizer token
/// (header or form field). Trusted origins are this site's (<see cref="IWebSiteOrigins"/>) and, on a route
/// with a CORS policy that allows credentials, the origins that policy lists by name (never a predicate).
/// Exempt: routes with <c>WithoutCsrf()</c>, endpoints with <c>DisableAntiforgery()</c>, non-ambient callers
/// (API key / bearer) that sent no browser cookies, and non-WebLogic endpoints called without WebLogic cookies.
/// Routes with <c>AllowCrossSitePost()</c> skip the origin checks, and the token too when no cookies were sent.
/// </summary>
public sealed class AntiforgeryStage : IWebSecurityStage
{
    private readonly IWebCsrfTokens _tokens;
    private readonly IWebSiteOrigins _origins;
    private readonly IOptions<CorsOptions> _cors;

    /// <summary>Creates the stage.</summary>
    public AntiforgeryStage(IWebCsrfTokens tokens, IWebSiteOrigins origins, IOptions<CorsOptions> cors)
    {
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _origins = origins ?? throw new ArgumentNullException(nameof(origins));
        _cors = cors ?? throw new ArgumentNullException(nameof(cors));
    }

    /// <inheritdoc/>
    public string Name => "antiforgery";

    /// <inheritdoc/>
    public WebSecurityPhase Phase => WebSecurityPhase.Endpoint;

    /// <inheritdoc/>
    public int Order => 800;

    /// <inheritdoc/>
    public async ValueTask<WebSecurityDecision> ExecuteAsync(WebSecurityContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.HttpContext;
        var request = httpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
            return WebSecurityDecision.Continue;
        if (context.Route?.SkipCsrf == true
            || httpContext.GetEndpoint()?.Metadata.GetMetadata<IAntiforgeryMetadata>() is { RequiresValidation: false })
            return WebSecurityDecision.Continue;
        var crossSiteAllowed = context.Route?.AllowCrossSitePost == true;

        var config = context.Settings.Config;
        var hasBrowserCookies = request.Cookies.ContainsKey(WebSessionCookies.SessionName(httpContext, config.Session))
            || request.Cookies.ContainsKey(WebSessionCookies.Name(httpContext, config.Csrf.PreSessionCookieName));
        if (context.Identity.IsAuthenticated && !context.Identity.IsAmbient && !hasBrowserCookies)
            return WebSecurityDecision.Continue;
        // AllowCrossSitePost (webhooks): servers send no cookies or ambient credentials and need no token. A browser that
        // sends the site's session does: otherwise any site could post as the signed-in user.
        if (crossSiteAllowed && !hasBrowserCookies && !context.Identity.IsAmbient)
            return WebSecurityDecision.Continue;

        // WebLogic routes are always checked (login CSRF included). Other endpoints (minimal APIs,
        // ASP.NET's 405 endpoint…) are checked when the browser sent WebLogic cookies.
        if (context.Route is null && !hasBrowserCookies && !context.Identity.IsAmbient)
            return WebSecurityDecision.Continue;

        if (!crossSiteAllowed)
        {
            if (string.Equals(request.Headers["Sec-Fetch-Site"].ToString(), "cross-site", StringComparison.OrdinalIgnoreCase)
                && !IsTrusted(context, request.Headers.Origin.ToString()))
                return WebSecurityDecision.Reject(StatusCodes.Status403Forbidden, "csrf-cross-site-fetch");

            var origin = request.Headers.Origin.ToString();
            if (string.IsNullOrEmpty(origin) || origin == "null")
                origin = request.Headers.Referer.ToString();
            if (!string.IsNullOrEmpty(origin) && !IsTrusted(context, origin))
                return WebSecurityDecision.Reject(StatusCodes.Status403Forbidden, "csrf-origin-mismatch");
        }

        var token = request.Headers[config.Csrf.HeaderName].ToString();
        if (string.IsNullOrEmpty(token) && request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            token = form[config.Csrf.FieldName].ToString();
        }

        return _tokens.Validate(httpContext, token)
            ? WebSecurityDecision.Continue
            : WebSecurityDecision.Reject(StatusCodes.Status403Forbidden, string.IsNullOrEmpty(token) ? "csrf-token-missing" : "csrf-token-invalid");
    }

    private bool IsTrusted(WebSecurityContext context, string originOrReferer)
    {
        var origin = WebSecuritySettings.NormalizeOrigin(originOrReferer);
        return origin.Length > 0
            && (_origins.IsSiteOrigin(context.HttpContext, origin) || CorsPolicyTrusts(context, origin));
    }

    /// <summary>A credentialed CORS policy on this route trusts the origins it lists by name.</summary>
    private bool CorsPolicyTrusts(WebSecurityContext context, string origin) =>
        context.Route?.CorsPolicy is { } name
        && _cors.Value.GetPolicy(name) is { SupportsCredentials: true } policy
        && policy.Origins.Any(o => WebSecuritySettings.NormalizeOrigin(o) == origin);
}
