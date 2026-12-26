using CL.WebLogic.UiKits.Services;
using CodeLogic.Framework.Libraries;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CL.WebLogic.Hosting.Services;

/// <summary>ASP.NET readiness check backed by the WebLogic library's CodeLogic health.</summary>
public sealed class WebLogicHealthCheck : IHealthCheck
{
    private readonly IWebLogicContext _context;
    private readonly WebUiKitRegistry? _kits;

    /// <summary>Creates the check.</summary>
    public WebLogicHealthCheck(IWebLogicContext context, WebUiKitRegistry? kits = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _kits = kits;
    }

    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = await _context.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        return status.Status switch
        {
            // The site works, in the plain kit instead of its own (its plugin was unloaded, or a live config change).
            HealthStatusLevel.Healthy when _kits?.Problem is { } problem => HealthCheckResult.Degraded(problem),
            HealthStatusLevel.Healthy => HealthCheckResult.Healthy(status.Message),
            HealthStatusLevel.Degraded => HealthCheckResult.Degraded(status.Message),
            _ => HealthCheckResult.Unhealthy(status.Message)
        };
    }
}
