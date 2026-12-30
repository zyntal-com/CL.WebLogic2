using System.Globalization;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.Forms.Uploads.Parts;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Forms.Services;

/// <summary>Uploads in parts, for fields marked <c>[WebFile(InParts = true)]</c>; every other field answers 404.</summary>
public sealed partial class FormsContributor
{
    private const string TicketHeader = "X-WebLogic-Upload";

    // The largest part the part route takes, as it was mapped.
    private int _largestPart;

    private void MapUploads(WebContributionBuilder builder, string ratePolicy)
    {
        _largestPart = _config.Current.Forms.UploadPartBytes;
        builder.MapApi("/_weblogic/forms/{form}/upload/{field}", StartUploadAsync, "POST")
            .AllowAnonymous().WithRateLimit(ratePolicy).WithBodyLimit(4096)
            .WithName("weblogic.forms.upload").WithDescription("Starts an upload in parts for a file field");
        // Not under the forms rate policy: a ticket allows a fixed number of parts of a fixed size, and starting is limited.
        builder.MapApi("/_weblogic/forms/upload-parts/{index:int}", KeepPartAsync, "POST")
            .AllowAnonymous().WithBodyLimit(_largestPart + 16 * 1024)
            .WithName("weblogic.forms.upload-part").WithDescription("Takes one part of an upload");
        builder.MapApi("/_weblogic/forms/upload-parts", UploadStateAsync, "GET")
            .AllowAnonymous().WithName("weblogic.forms.upload-state").WithDescription("Which parts of an upload have arrived");
        builder.MapApi("/_weblogic/forms/upload-parts/cancel", CancelUploadAsync, "POST")
            .AllowAnonymous().WithName("weblogic.forms.upload-cancel").WithDescription("Forgets an upload");
    }

    private async ValueTask<WebResult> StartUploadAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var formId = request.GetRouteValue("form");
        var key = request.GetRouteValue("field");
        if (Target(formId, key) is not { } field)
            return WebResult.Problem(StatusCodes.Status404NotFound, "Unknown form or field");
        // The access rule of the page with the form: only somebody who got the form from it may start.
        if (!request.GetRequiredService<WebPartUploads>().MayStart(request, formId!, request.GetQuery("grant")))
            return WebResult.Problem(StatusCodes.Status403Forbidden, "Reload the page and choose the file again.");
        var body = await request.BindJsonAsync<UploadStart>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        if (body.Model is not { Name: { Length: > 0 } name, Size: > 0 } file)
            return WebResult.Problem(StatusCodes.Status400BadRequest, "A name and a size are needed");

        var rules = await WebFormService.RulesAsync(request, formId!, field, cancellationToken).ConfigureAwait(false);
        name = WebUploadChecker.CleanName(name);
        if (request.GetRequiredService<WebUploadChecker>().CheckName(field.Label, name, file.Size, rules) is { } refused)
            return WebResult.Problem(StatusCodes.Status422UnprocessableEntity, refused);
        if (request.GetRequiredService<WebPartUploads>().Start(request, formId!, key!, name, file.Size, _largestPart, out var ownLimit) is not { } started)
            return ownLimit
                ? WebResult.Problem(StatusCodes.Status429TooManyRequests, "Your other uploads take all the room there is for you. Send or remove them first.")
                : WebResult.Problem(StatusCodes.Status503ServiceUnavailable, "Too many uploads are waiting. Try again later.");
        return WebResult.Json(new { ticket = started.Ticket, partBytes = started.Upload.PartBytes, parts = started.Upload.Count });
    }

    private async ValueTask<WebResult> KeepPartAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var uploads = request.GetRequiredService<WebPartUploads>();
        if (uploads.Read(request, request.GetHeader(TicketHeader)) is not { } upload || Target(upload.Form, upload.Field) is not { } field)
            return Over();
        var index = int.TryParse(request.GetRouteValue("index"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;
        var had = uploads.Has(upload, index);
        var (outcome, progressed) = (WebPartOutcome.NotKept, false);
        IFormCollection posted;
        var arrival = uploads.Arriving(upload, index);
        try
        {
            posted = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
            if (posted.Files.Count == 1)
                outcome = await uploads.KeepAsync(upload, index, posted.Files[0], cancellationToken).ConfigureAwait(false);
            progressed = outcome == WebPartOutcome.Kept && !had;
        }
        finally
        {
            // A rejected, broken or repeated part must not hold the reserved room any longer.
            uploads.Arrived(upload, arrival, progressed);
        }
        if (outcome == WebPartOutcome.NoRoom)
            return WebResult.Problem(StatusCodes.Status503ServiceUnavailable, "Too many uploads are waiting. Try again later.");
        if (outcome != WebPartOutcome.Kept)
            return uploads.Read(request, request.GetHeader(TicketHeader)) is null ? Over() : WebResult.Problem(StatusCodes.Status400BadRequest, "That is not a part of this upload");

        // The first part shows what the file really is: a wrong one is refused now, not after the last part.
        if (index == 0)
        {
            var rules = await WebFormService.RulesAsync(request, upload.Form, field, cancellationToken).ConfigureAwait(false);
            var refused = await request.GetRequiredService<WebUploadChecker>()
                .CheckBeginningAsync(field, posted.Files[0], upload.Name, whole: upload.Count == 1, rules, cancellationToken).ConfigureAwait(false);
            if (refused is not null)
            {
                uploads.Remove(upload);
                return WebResult.Problem(StatusCodes.Status422UnprocessableEntity, refused);
            }
        }
        return WebResult.NoContent();
    }

    private static ValueTask<WebResult> UploadStateAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var uploads = request.GetRequiredService<WebPartUploads>();
        return ValueTask.FromResult<WebResult>(uploads.Read(request, request.GetHeader(TicketHeader)) is { } upload
            ? WebResult.Json(new { received = uploads.Received(upload), partBytes = upload.PartBytes, parts = upload.Count })
            : Over());
    }

    private static ValueTask<WebResult> CancelUploadAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var uploads = request.GetRequiredService<WebPartUploads>();
        if (uploads.Read(request, request.GetHeader(TicketHeader)) is { } upload)
            uploads.Remove(upload);
        return ValueTask.FromResult<WebResult>(WebResult.NoContent());
    }

    private static ProblemResult Over() => WebResult.Problem(StatusCodes.Status410Gone, "This upload is over. Choose the file again.");

    /// <summary>The file field a posted name means (<c>Photo</c>, <c>Lines[2].Photo</c>), when it takes uploads in parts.</summary>
    private WebFieldDefinition? Target(string? formId, string? key) =>
        _forms.Find(formId) is { } type && key is { Length: > 0 and <= 256 } ? _service.Definitions.Get(type).FileField(key) : null;

    private sealed record UploadStart(string? Name, long Size);
}
