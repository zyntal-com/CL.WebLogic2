using CL.WebLogic.Forms.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Uploads.Parts;

/// <summary>
/// The uploads one request has taken for its form. When the form is refused they are free again before the answer goes out,
/// so nobody sends a large file twice; when it is taken they are removed after the response.
/// </summary>
internal sealed class WebPartClaims
{
    private readonly HttpResponse _response;
    private readonly WebPartUploads _uploads;
    private readonly Dictionary<string, (WebPartTicket Upload, IFormFile File)> _taken = new(StringComparer.Ordinal);
    private readonly HashSet<WebFormErrors> _errors = new(ReferenceEqualityComparer.Instance);

    private WebPartClaims(HttpResponse response, WebPartUploads uploads)
    {
        _response = response;
        _uploads = uploads;
        response.OnStarting(() =>
        {
            if (IsRefused)
                ReleaseAll();
            return Task.CompletedTask;
        });
        response.OnCompleted(() =>
        {
            // Never started: the visitor left before there was an answer, so the form will come again.
            if (IsRefused || !_response.HasStarted)
                ReleaseAll();
            foreach (var (upload, _) in _taken.Values)
                _uploads.RemoveTaken(upload);
            return Task.CompletedTask;
        });
    }

    /// <summary>The visitor went back a step: nothing was done with the files.</summary>
    public bool KeepAll { get; set; }

    // The errors count as well as the status: a plain post can be refused with a redirect back to the form.
    private bool IsRefused => KeepAll || _response.StatusCode >= StatusCodes.Status400BadRequest || _errors.Any(e => e.Any);

    /// <summary>The claims of this request.</summary>
    public static WebPartClaims Of(HttpContext http, WebPartUploads uploads)
    {
        if (http.Items.TryGetValue(typeof(WebPartClaims), out var known) && known is WebPartClaims claims)
            return claims;
        http.Items[typeof(WebPartClaims)] = claims = new WebPartClaims(http.Response, uploads);
        return claims;
    }

    /// <summary>The whole file, or null when parts are missing or another form has it. <paramref name="errors"/> decide whether the form is refused.</summary>
    public async Task<IFormFile?> TakeAsync(WebPartTicket upload, WebFormErrors errors, CancellationToken cancellationToken)
    {
        _errors.Add(errors);
        if (_taken.TryGetValue(upload.Id, out var mine)) // the form is bound twice in one request
            return mine.File;
        if (await _uploads.TakeAsync(upload, cancellationToken).ConfigureAwait(false) is not { } file)
            return null;
        _taken[upload.Id] = (upload, file);
        return file;
    }

    private void ReleaseAll()
    {
        foreach (var (id, claim) in _taken.ToList())
            if (_uploads.Release(claim.Upload))
                _taken.Remove(id);
    }
}
