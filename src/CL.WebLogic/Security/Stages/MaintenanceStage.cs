using System.Globalization;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Maintenance.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Stages;

/// <summary>
/// While maintenance mode is on, answers 503 with <c>Retry-After</c> and the (themed) error page. Through get: probe
/// paths, theme and client files, the CSRF token endpoint (the client needs it to sign in), the sign-in page and <c>Maintenance.AllowPaths</c>, and signed-in users in
/// <c>Maintenance.AllowGroups</c> or with one of <c>Maintenance.AllowPermissions</c>.
/// </summary>
public sealed class MaintenanceStage : IWebSecurityStage
{
    private readonly WebMaintenanceMode _mode;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebAuthorizationService _authorization;

    /// <summary>Creates the stage.</summary>
    public MaintenanceStage(WebMaintenanceMode mode, WebLogicConfigHolder config, IWebAuthorizationService authorization)
    {
        _mode = mode ?? throw new ArgumentNullException(nameof(mode));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _authorization = authorization ?? throw new ArgumentNullException(nameof(authorization));
    }

    /// <inheritdoc/>
    public string Name => "maintenance";

    /// <inheritdoc/>
    public WebSecurityPhase Phase => WebSecurityPhase.Endpoint;

    /// <inheritdoc/>
    public int Order => 675;

    /// <inheritdoc/>
    public async ValueTask<WebSecurityDecision> ExecuteAsync(WebSecurityContext context, CancellationToken cancellationToken)
    {
        // What is always open comes first: it never waits for, or fails with, the store of the switch.
        var path = context.HttpContext.Request.Path.Value;
        var config = _config.Current.Maintenance;
        if (context.Route?.Kind == WebRouteKind.Asset || context.Settings.IsProbePath(path) || string.Equals(path, "/_weblogic/csrf", StringComparison.OrdinalIgnoreCase) || IsOpen(path, context.Settings.Config.LoginPath, config))
            return WebSecurityDecision.Continue;

        if (await _mode.GetAsync(cancellationToken).ConfigureAwait(false) is not { } state
            || await IsAdmitted(context, config, cancellationToken).ConfigureAwait(false))
            return WebSecurityDecision.Continue;

        var wait = ((long)Math.Ceiling(state.RetryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        WebResult result = DefaultErrorPageRenderer.WantsProblemJson(context.HttpContext)
            ? WebResult.Problem(StatusCodes.Status503ServiceUnavailable, detail: "The site is closed for maintenance.")
            : WebResult.Status(StatusCodes.Status503ServiceUnavailable);
        result.WithHeader("Retry-After", wait).WithHeader("Cache-Control", "no-store");
        return WebSecurityDecision.ShortCircuit(result, "maintenance");
    }

    private static bool IsOpen(string? path, string loginPath, MaintenanceConfig config) =>
        path is not null && config.AllowPaths.Prepend(loginPath).Any(open =>
        {
            var prefix = open.TrimEnd('/');
            // "/" alone opens only the start page, never the whole site.
            if (prefix.Length == 0)
                return path == "/";
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && (path.Length == prefix.Length || path[prefix.Length] == '/');
        });

    private async ValueTask<bool> IsAdmitted(WebSecurityContext context, MaintenanceConfig config, CancellationToken cancellationToken)
    {
        if (!context.Identity.IsAuthenticated)
            return false;
        if (config.AllowGroups.Count > 0
            && (await _authorization.AuthorizeAsync(context, [WebAuthorizationRequirements.AnyGroup([.. config.AllowGroups])], null, cancellationToken).ConfigureAwait(false)).Succeeded)
            return true;
        return config.AllowPermissions.Count > 0
            && (await _authorization.AuthorizeAsync(context, [WebAuthorizationRequirements.AnyPermission([.. config.AllowPermissions])], null, cancellationToken).ConfigureAwait(false)).Succeeded;
    }
}
