using System.IO.Compression;
using CL.WebLogic.Results;
using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.Seo.Services;

/// <summary>Writes a sitemap document straight to the response, gzip-compressed when the client accepts it and it is allowed.</summary>
internal sealed class WebSitemapStreamResult : WebResult
{
    private readonly Func<Stream, CancellationToken, Task> _write;
    private readonly bool _gzip;

    public WebSitemapStreamResult(Func<Stream, CancellationToken, Task> write, bool gzip)
    {
        _write = write;
        _gzip = gzip;
    }

    public override async Task ExecuteAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var response = request.HttpContext.Response;
        ApplyStatusAndHeaders(response);
        response.ContentType = "application/xml; charset=utf-8";
        if (_gzip)
            response.Headers.Vary = "Accept-Encoding";
        if (_gzip && AcceptsGzip(request.HttpContext.Request.Headers.AcceptEncoding.ToString()))
        {
            response.Headers.ContentEncoding = "gzip";
            await using var gzip = new GZipStream(response.Body, CompressionLevel.Fastest, leaveOpen: true);
            await _write(gzip, cancellationToken).ConfigureAwait(false);
            return;
        }
        await _write(response.Body, cancellationToken).ConfigureAwait(false);
    }

    private static bool AcceptsGzip(string acceptEncoding) =>
        acceptEncoding.Split(',', StringSplitOptions.TrimEntries).Any(item =>
        {
            var parts = item.Split(';', StringSplitOptions.TrimEntries);
            return parts[0].Equals("gzip", StringComparison.OrdinalIgnoreCase)
                && !parts.Skip(1).Any(p => p.Replace(" ", "", StringComparison.Ordinal) is "q=0" or "q=0.0" or "q=0.00" or "q=0.000");
        });
}
