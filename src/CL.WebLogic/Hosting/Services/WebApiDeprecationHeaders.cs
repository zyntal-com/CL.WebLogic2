using System.Globalization;
using CL.WebLogic.Routing.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Writes the deprecation headers of a deprecated API route.</summary>
public static class WebApiDeprecationHeaders
{
    /// <summary>
    /// <c>Deprecation: @&lt;unix seconds&gt;</c> (RFC 9745), <c>Sunset: &lt;HTTP date&gt;</c> (RFC 8594) and
    /// <c>Link: &lt;url&gt;; rel="deprecation"</c>, for whichever of them <paramref name="api"/> sets.
    /// </summary>
    public static void Write(IHeaderDictionary headers, WebApiDescription api)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(api);
        if (api.DeprecatedAt is { } since)
            headers["Deprecation"] = "@" + since.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        if (api.Sunset is { } sunset)
            headers["Sunset"] = sunset.ToUniversalTime().ToString("r", CultureInfo.InvariantCulture);
        if (api.DeprecationLink is { } link)
            headers.Append(HeaderNames.Link, "<" + link + ">; rel=\"deprecation\"; type=\"text/html\"");
    }
}
