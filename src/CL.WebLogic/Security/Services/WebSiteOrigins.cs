using CL.WebLogic.Security.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Services;

/// <summary>The default <see cref="IWebSiteOrigins"/>: the request origin plus the configured ones.</summary>
public sealed class WebSiteOrigins : IWebSiteOrigins
{
    private readonly WebSecuritySettingsProvider _settings;

    /// <summary>Creates the service.</summary>
    public WebSiteOrigins(WebSecuritySettingsProvider settings) =>
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    /// <inheritdoc/>
    public IReadOnlyCollection<string> GetOrigins(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var configured = _settings.Current.SiteOrigins;
        var own = RequestOrigin(httpContext);
        return own.Length == 0 || configured.Contains(own) ? configured : [own, .. configured];
    }

    /// <inheritdoc/>
    public bool IsSiteOrigin(HttpContext httpContext, string? origin)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var normalized = WebSecuritySettings.NormalizeOrigin(origin);
        return normalized.Length > 0
            && (normalized == RequestOrigin(httpContext) || _settings.Current.SiteOrigins.Contains(normalized));
    }

    private static string RequestOrigin(HttpContext httpContext) =>
        WebSecuritySettings.NormalizeOrigin(httpContext.Request.Scheme + "://" + httpContext.Request.Host.Value);
}
