using System.Text.Json;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Application;
using Showcase.Layouts;

namespace Showcase.Pages;

/// <summary>A page that people arrange themselves, in groups. The kit sends the whole layout when it is saved.</summary>
public sealed class ArrangePages : IWebContributor
{
    private readonly JsonFile<LayoutState> _file;

    /// <summary>Creates the contributor.</summary>
    public ArrangePages(JsonFile<LayoutState> file) => _file = file;

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/arrange", ShowAsync).AllowAnonymous();
        builder.MapApi("/arrange", SaveAsync, "POST").AllowAnonymous().WithBodyLimit(16 * 1024);
        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var (overview, links) = await _file.ReadAsync(state => (Json(state, "overview"), Json(state, "links")), cancellationToken).ConfigureAwait(false);
        return WebResult.Page("templates/arrange", new { Overview = overview, Links = links }, PageMeta.Title("Arrange"));

        static string Json(LayoutState state, string name) => state.Pages.TryGetValue(name, out var layout) ? JsonSerializer.Serialize(layout, JsonSerializerOptions.Web) : string.Empty;
    }

    private async ValueTask<WebResult> SaveAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<PageLayout>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        if (body.Model is not { } layout || !LayoutRules.Fits(layout))
            return WebResult.Problem(400, "That layout does not fit this page.");
        await _file.ChangeAsync(state =>
        {
            state.Pages[layout.Name!] = layout;
            return true;
        }, cancellationToken).ConfigureAwait(false);
        return WebResult.NoContent();
    }
}
