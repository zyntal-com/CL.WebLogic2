using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Signatures;
using CL.WebLogic.Forms.Uploads;
using CL.WebLogic.Ordering.Models;
using CL.WebLogic.Ordering.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Application;

namespace Showcase.Pages;

/// <summary>
/// The server side of four of the kit's controls outside an ordinary form: a list pulled into order, pictures dropped or
/// edited, a signature, and a note that reaches every open window. Nobody signs in here, so everybody shares the desk;
/// a real site requires sign-in and passes the user's own ids.
/// </summary>
public sealed class DeskPages : IWebContributor
{
    private const int NotesKept = 20;
    private const long PictureBytes = 3 * 1024 * 1024;

    private static readonly WebFileRules Pictures = new()
    {
        ImagesOnly = true, Extensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"], MaxFiles = 4, MaxBytes = PictureBytes, MaxWidth = 4096, MaxHeight = 4096
    };

    private readonly JsonFile<DeskState> _file;
    private readonly TimeProvider _time;

    /// <summary>Creates the contributor.</summary>
    public DeskPages(JsonFile<DeskState> file, TimeProvider time)
    {
        _file = file;
        _time = time;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/desk", ShowAsync).AllowAnonymous();
        builder.MapApi("/desk/order", OrderAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(16 * 1024);
        builder.MapApi("/desk/pictures", (r, ct) => CheckAsync(r, "pictures", Pictures, ct), "POST")
            .AllowAnonymous().WithRateLimit("forms").WithBodyLimit(4 * PictureBytes);
        builder.MapApi("/desk/picture", (r, ct) => CheckAsync(r, "picture", Pictures with { MaxFiles = 1 }, ct), "POST")
            .AllowAnonymous().WithRateLimit("forms").WithBodyLimit(PictureBytes + 16 * 1024);
        builder.MapPage("/desk/sign", SignAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(512 * 1024);
        builder.MapPage("/desk/note", NoteAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(16 * 1024);
        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var model = await _file.ReadAsync(state => new
        {
            Jobs = state.Jobs.ToList(),
            Notes = state.Notes.Select(n => new { n.Text, At = n.At.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) }).ToList()
        }, cancellationToken).ConfigureAwait(false);
        return WebResult.Page("templates/desk", model, PageMeta.Title("Desk"));
    }

    private async ValueTask<WebResult> OrderAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<WebDrop>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var order = await _file.ChangeAsync(state =>
        {
            // Everybody may move every job here. With accounts, pass only the ids this user may move.
            var ids = state.Jobs.ConvertAll(job => job.Id);
            var placed = WebDragOrder.Place(body.Model!, ids, ids);
            if (placed.IsSuccess)
                state.Jobs = [.. placed.Value!.Select(id => state.Jobs.Find(job => job.Id == id)!)];
            return placed;
        }, cancellationToken).ConfigureAwait(false);
        return order.IsSuccess ? WebResult.NoContent() : WebResult.Problem(order.Error);
    }

    /// <summary>Checked, not kept: hand the files to an <c>IWebUploadSink</c> to save them.</summary>
    private static async ValueTask<WebResult> CheckAsync(WebRequestContext request, string name, WebFileRules rules, CancellationToken cancellationToken)
    {
        var files = await request.CheckUploadsAsync(name, rules, cancellationToken).ConfigureAwait(false);
        return files.IsSuccess
            ? WebResult.Json(new { files = files.Value!.Select(f => new { f.FileName, f.DetectedType, f.Width, f.Height }).ToList() })
            : WebResult.Problem(files.Error);
    }

    private static async ValueTask<WebResult> SignAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        var signature = WebSignatureReader.Read(form, "signature");
        return signature.IsSuccess
            ? Done(request, $"Checked: {(signature.Value!.Kind == WebSignatureKind.Drawn ? "a drawing" : "a typed name")}. It is not kept.")
            : Refused(signature.Error!.Message);
    }

    private async ValueTask<WebResult> NoteAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var message = await request.ReadMessageAsync(new WebMessageRules { MaxTextLength = 200 }, cancellationToken).ConfigureAwait(false);
        if (!message.IsSuccess)
            return Refused(message.Error!.Message);
        var note = new DeskNote(message.Value!.Text, _time.GetUtcNow());
        await _file.ChangeAsync(state =>
        {
            state.Notes.Add(note);
            state.Notes.RemoveRange(0, Math.Max(0, state.Notes.Count - NotesKept));
            return true;
        }, cancellationToken).ConfigureAwait(false);
        // Everybody sees the desk. A conversation between users goes with request.PushMessageAsync(participants, …).
        await request.GetRequiredService<WebRealtimeHub>().PublishAsync("showcase.note", new
        {
            note.Text,
            At = note.At.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        }, WebRealtimeAudience.Public, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Done(request, null);
    }

    // Without the script the browser goes back to the page; with it, the form stays and says so.
    private static FormResult Done(WebRequestContext request, string? message) =>
        FormResult.Success(message, request.IsWebLogicClient ? null : "/desk");

    private static FormResult Refused(string message)
    {
        var errors = new WebFormErrors();
        errors.Add(string.Empty, message);
        return FormResult.Failure("desk", errors);
    }
}
