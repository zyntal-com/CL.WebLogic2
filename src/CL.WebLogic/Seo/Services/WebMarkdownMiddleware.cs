using System.Text;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Routing.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Serves the Markdown version of pages with <c>WithMarkdown()</c>: <c>/about.md</c> runs <c>/about</c> (with all of
/// its security) and converts the HTML (<see cref="WebMarkdownConverter"/>). With <c>bots.markdownForAcceptHeader</c>,
/// a request for the page itself that prefers <c>text/markdown</c> gets it too. Other requests pass straight through.
/// </summary>
public sealed class WebMarkdownMiddleware
{
    private readonly RequestDelegate _next;
    private readonly WebMarkdownRoutes _routes;
    private readonly WebLogicConfigHolder _config;

    /// <summary>Creates the middleware.</summary>
    public WebMarkdownMiddleware(RequestDelegate next, WebMarkdownRoutes routes, WebLogicConfigHolder config)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>Processes the request.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var byUrl = WebMarkdownRoutes.PagePath(request.Path.Value ?? "") is { } page && _routes.IsMarkdown(page);
        var byAccept = !byUrl && _config.Current.Bots.MarkdownForAcceptHeader && PrefersMarkdown(request.Headers.Accept.ToString())
            && _routes.IsMarkdown(request.Path.Value ?? "/");
        if (!byUrl && !byAccept)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var pagePath = byUrl ? WebMarkdownRoutes.PagePath(request.Path.Value!)! : request.Path.Value!;
        if (byUrl)
            request.Path = pagePath;
        // The HTML is converted here: it must reach this point uncompressed and in full.
        request.Headers.Remove("Accept-Encoding");
        request.Headers.Remove("If-None-Match");
        request.Headers.Remove("If-Modified-Since");

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = original;
        }

        var response = context.Response;
        var isMarkdownRoute = context.GetEndpoint()?.Metadata.GetMetadata<WebRouteMetadata>() is { Markdown: true };
        if (byUrl && !isMarkdownRoute)
        {
            // The pattern matched but routing chose another endpoint (a constraint failed): no Markdown version here.
            response.Clear();
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (response.StatusCode == StatusCodes.Status200OK && isMarkdownRoute
            && response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true
            && TryConvert(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length)) is { } converted)
        {
            var markdown = Encoding.UTF8.GetBytes(converted);
            response.ContentType = "text/markdown; charset=utf-8";
            response.ContentLength = markdown.Length;
            response.Headers.Remove("ETag");
            response.Headers.Remove("Content-Encoding");
            var baseUrl = _config.Current.PublicBaseUrl.Trim().TrimEnd('/');
            // Escaped: a decoded path ("%3E; rel=preload") would add its own Link parameters.
            response.Headers.Append("Link", "<" + (baseUrl.Length > 0 ? baseUrl : request.PathBase.ToUriComponent()) + new PathString(pagePath).ToUriComponent() + ">; rel=\"canonical\"");
            if (byAccept)
                response.Headers.Append("Vary", "Accept");
            if (!HttpMethods.IsHead(request.Method))
                await original.WriteAsync(markdown, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted).ConfigureAwait(false);
    }

    // text/markdown with a higher weight than text/html (ties go to the one listed first); q=0 refuses it.
    private static bool PrefersMarkdown(string accept)
    {
        double? markdown = null, html = null;
        int markdownAt = -1, htmlAt = -1, index = 0;
        foreach (var item in accept.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(';', StringSplitOptions.TrimEntries);
            var q = 1d;
            foreach (var parameter in parts.Skip(1))
            {
                if (parameter.StartsWith("q=", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(parameter[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var weight))
                    q = weight;
            }
            if (parts[0].Equals("text/markdown", StringComparison.OrdinalIgnoreCase) && markdown is null)
                (markdown, markdownAt) = (q, index);
            else if (parts[0].Equals("text/html", StringComparison.OrdinalIgnoreCase) && html is null)
                (html, htmlAt) = (q, index);
            index++;
        }
        return markdown is > 0 && (html is null || markdown > html || (markdown == html && markdownAt < htmlAt));
    }

    // A page whose markup makes the converter's patterns run too long is sent as HTML instead.
    private static string? TryConvert(string html)
    {
        try
        {
            return WebMarkdownConverter.Convert(html);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return null;
        }
    }
}
