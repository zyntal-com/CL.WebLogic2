using CL.WebLogic.Runtime.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Results;

/// <summary>
/// An HTTP redirect. Create through <see cref="WebResult.Redirect"/> (local only) or
/// <see cref="WebResult.ExternalRedirect"/>. When the WebLogic client made the request, the
/// target is also announced in <c>X-WebLogic-Redirect</c> so the client can navigate.
/// Local targets are written percent-encoded (non-ASCII, spaces, control characters and
/// backslashes) and never as a protocol-relative <c>//host</c> URL, so a target built from a
/// request path cannot leave the site or fail on a non-ASCII header value.
/// </summary>
public sealed class RedirectResult : WebResult
{
    internal RedirectResult(string location, bool permanent, bool preserveMethod)
    {
        Location = location;
        IsLocal = location.StartsWith('/');
        Permanent = permanent;
        PreserveMethod = preserveMethod;
        StatusCode = (permanent, preserveMethod) switch
        {
            (true, true) => StatusCodes.Status308PermanentRedirect,
            (true, false) => StatusCodes.Status301MovedPermanently,
            (false, true) => StatusCodes.Status307TemporaryRedirect,
            _ => StatusCodes.Status302Found
        };
    }

    /// <summary>The redirect target.</summary>
    public string Location { get; }

    /// <summary>True for a permanent redirect.</summary>
    public bool Permanent { get; }

    /// <summary>True to keep the request method (307/308).</summary>
    public bool PreserveMethod { get; }

    private bool IsLocal { get; }

    /// <inheritdoc/>
    public override Task ExecuteAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var response = request.HttpContext.Response;
        ApplyStatusAndHeaders(response);
        var location = IsLocal ? SafeLocal(request.HttpContext.Request.PathBase + Location) : Location;
        response.Headers.Location = location;
        if (request.IsWebLogicClient)
            response.Headers["X-WebLogic-Redirect"] = location;
        return Task.CompletedTask;
    }

    /// <summary>
    /// A local target as a header-safe, same-origin path: characters that are not allowed in a URL
    /// are percent-encoded (UTF-8) and leading slashes collapse to one, so it is never <c>//host</c>.
    /// </summary>
    internal static string SafeLocal(string location)
    {
        var builder = new System.Text.StringBuilder(location.Length + 8);
        Span<byte> utf8 = stackalloc byte[4];
        foreach (var rune in location.EnumerateRunes())
        {
            if (rune.Value is > 0x20 and < 0x7F and not ('\\' or '"' or '<' or '>' or '`' or '^' or '{' or '}' or '|'))
            {
                builder.Append((char)rune.Value);
                continue;
            }
            var count = rune.EncodeToUtf8(utf8);
            for (var i = 0; i < count; i++)
                builder.Append('%').Append(utf8[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        var start = 0;
        while (start < builder.Length - 1 && builder[start] == '/' && builder[start + 1] == '/')
            start++;
        var safe = builder.ToString(start, builder.Length - start);
        return safe.StartsWith('/') ? safe : "/" + safe;
    }
}
