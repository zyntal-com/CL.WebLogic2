using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Forms;
using Showcase.Orders;

namespace Showcase.Pages;

/// <summary>Settings that save the moment they change, and the wizard.</summary>
public sealed class SettingsPages : IWebContributor
{
    private const string WizardTemplate = "templates/shop";
    private readonly ShopStore _store;

    /// <summary>Creates the contributor.</summary>
    public SettingsPages(ShopStore store) => _store = store;

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/settings", async (_, ct) => WebResult.Page("templates/settings", await _store.ReadAsync(s => new
        {
            s.Settings.PageSize, s.Settings.LiveMessages, s.Settings.ShowDrafts, s.Settings.ShopName, s.Settings.Owner, s.Settings.Goal
        }, ct).ConfigureAwait(false), PageMeta.Title("Settings"))).AllowAnonymous();
        builder.MapApi("/settings", SaveAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(1024);
        builder.MapPage("/settings/shop", async (r, ct) =>
        {
            r.Forms.Prefill(await _store.ReadAsync(s => new ShopForm { ShopName = s.Settings.ShopName, Owner = s.Settings.Owner, Goal = s.Settings.Goal }, ct).ConfigureAwait(false));
            return WebResult.Page(WizardTemplate, null, PageMeta.Title("Set up the shop"));
        }).AllowAnonymous();
        builder.MapPage("/settings/shop", FinishAsync, "POST").AllowAnonymous().WithRateLimit("forms");
        return Task.CompletedTask;
    }

    /// <summary>One changed control (<c>data-wl-save</c>). Anything but 2xx puts the control back.</summary>
    private async ValueTask<WebResult> SaveAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<SettingChange>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var change = body.Model!;
        if (change is { PageSize: null, LiveMessages: null, ShowDrafts: null } or { PageSize: < 4 or > 20 })
            return WebResult.Problem(400, "Unknown setting.");
        await _store.ChangeAsync(state =>
        {
            state.Settings.PageSize = change.PageSize ?? state.Settings.PageSize;
            state.Settings.LiveMessages = change.LiveMessages ?? state.Settings.LiveMessages;
            state.Settings.ShowDrafts = change.ShowDrafts ?? state.Settings.ShowDrafts;
            return true;
        }, cancellationToken).ConfigureAwait(false);
        return WebResult.NoContent();
    }

    private sealed record SettingChange(int? PageSize, bool? LiveMessages, bool? ShowDrafts);

    private async ValueTask<WebResult> FinishAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var submission = await request.Forms.BindAsync<ShopForm>(cancellationToken).ConfigureAwait(false);
        if (!submission.IsComplete || !submission.IsValid)
            return submission.Continue(WizardTemplate);
        await _store.ChangeAsync(state =>
        {
            (state.Settings.ShopName, state.Settings.Owner, state.Settings.Goal) = (submission.Model.ShopName!, submission.Model.Owner, submission.Model.Goal);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        return FormResult.Success($"{submission.Model.ShopName} is ready.", "/");
    }
}
