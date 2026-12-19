using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Services;

/// <summary>
/// The origins that are this site: the request's own origin, <c>PublicBaseUrl</c>'s and
/// <c>SiteOrigins</c>. CSRF, passkeys and realtime trust them. Replace it
/// (<c>web.UseSiteOrigins&lt;T&gt;()</c>) when the origins depend on the tenant.
/// </summary>
public interface IWebSiteOrigins
{
    /// <summary>The site's origins for this request, normalized (<c>scheme://host[:port]</c>, lower case).</summary>
    IReadOnlyCollection<string> GetOrigins(HttpContext httpContext);

    /// <summary>True when <paramref name="origin"/> (an origin or a full URL) is one of this site's origins.</summary>
    bool IsSiteOrigin(HttpContext httpContext, string? origin);
}
