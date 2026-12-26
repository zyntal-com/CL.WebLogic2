using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using StarterWebsite.Forms;

namespace StarterWebsite.Pages;

/// <summary>The forms gallery and the wizard (both work with and without JavaScript).</summary>
public sealed class FormPages : IWebContributor
{
    private const string GalleryTemplate = "templates/forms/index";
    private const string WizardTemplate = "templates/forms/wizard";

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/forms", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page(GalleryTemplate, GalleryModel(r, r.GetQuery("done")), PageModels.Meta("Forms gallery"))))
            .AllowAnonymous();
        builder.MapPage("/forms", SubmitGalleryAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(3 * 1024 * 1024);
        builder.MapApi("/forms/preferences", SavePreferenceAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(1024);
        builder.MapPage("/forms/wizard", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page(WizardTemplate, new { Done = r.GetQuery("done") }, PageModels.Meta("Wizard"))))
            .AllowAnonymous();
        builder.MapPage("/forms/wizard", SubmitWizardAsync, "POST").AllowAnonymous().WithRateLimit("forms");
        return Task.CompletedTask;
    }

    private static async ValueTask<WebResult> SubmitGalleryAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var submission = await request.Forms.BindAsync<EventSignupForm>(cancellationToken).ConfigureAwait(false);
        if (!submission.IsValid)
            return submission.Invalid(fallbackTemplate: GalleryTemplate, fallbackModel: GalleryModel(request, null));

        var model = submission.Model;
        var photo = model.Photo is { } file ? $" Photo: {file.DetectedType} {file.Width}×{file.Height}." : string.Empty;
        var message = $"Thanks {model.Name}! {model.Attendance}, {model.Guests.Count} guest(s), {model.Tracks.Count} track(s).{photo}";
        return FormResult.Success(message, "/forms?done=" + Uri.EscapeDataString(model.Name!), new
        {
            model.Name, model.Country, model.Attendance, model.Tracks, model.Arrival, model.Experience, model.BadgeColor,
            Guests = model.Guests.Select(g => g.Name).ToList(),
            Photo = model.Photo is null ? null : new { model.Photo.FileName, model.Photo.DetectedType, model.Photo.Width, model.Photo.Height, model.Photo.Length }
        });
    }

    /// <summary>One changed control (<c>data-wl-save</c>): only the property that was sent is saved.</summary>
    private static async ValueTask<WebResult> SavePreferenceAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var change = await request.ReadJsonAsync<PreferenceChange>(cancellationToken).ConfigureAwait(false);
        if (change?.TextSize is < 1 or > 5 || change is null or { Newsletter: null, TextSize: null })
            return WebResult.Problem(400, "Unknown preference.");
        if (change.Newsletter is { } newsletter)
            request.Session.SetJson("starter.newsletter", newsletter);
        if (change.TextSize is { } size)
            request.Session.SetJson("starter.text-size", size);
        return WebResult.NoContent();
    }

    private static object GalleryModel(WebRequestContext request, string? done) => new
    {
        Done = done,
        Newsletter = request.Session.GetJson<bool>("starter.newsletter"),
        TextSize = request.Session.GetJson<int?>("starter.text-size") ?? 3
    };

    private sealed record PreferenceChange(bool? Newsletter, int? TextSize);

    private static async ValueTask<WebResult> SubmitWizardAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var submission = await request.Forms.BindAsync<ProjectWizardForm>(cancellationToken).ConfigureAwait(false);
        if (!submission.IsComplete || !submission.IsValid)
            return submission.Continue(WizardTemplate, new { Done = (string?)null });
        return FormResult.Success($"Project '{submission.Model.ProjectName}' launches {submission.Model.LaunchDate:yyyy-MM-dd}.",
            "/forms/wizard?done=" + Uri.EscapeDataString(submission.Model.ProjectName!));
    }
}
