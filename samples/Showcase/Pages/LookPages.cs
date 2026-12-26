using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Runtime.Services;
using Showcase.Looks;

namespace Showcase.Pages;

/// <summary>The themes, choosing one, and the page with every component.</summary>
public sealed class LookPages : IWebContributor
{
    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/themes", (r, _) =>
        {
            var current = VisitorLook.Theme(r.HttpContext);
            return ValueTask.FromResult<WebResult>(WebResult.Page("templates/themes", new
            {
                Current = current,
                Themes = LookCatalog.Themes.Select(t => new { t.Name, t.Title, t.About, t.GoodFor, Pressed = t == current ? "true" : "false" }).ToList()
            }, PageMeta.Title("Themes")));
        }).AllowAnonymous();
        builder.MapPage("/components", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/components", null, PageMeta.Title("Components")))).AllowAnonymous();
        builder.MapPage("/menus", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/menus", null, PageMeta.Title("Menus")))).AllowAnonymous();
        builder.MapPage("/common", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/common", null, PageMeta.Title("Common")))).AllowAnonymous();
        builder.MapPage("/network", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/network", null, PageMeta.Title("Network")))).AllowAnonymous();
        builder.MapPage("/icons", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/icons", null, PageMeta.Title("Icons")))).AllowAnonymous();
        builder.MapPage("/look", ChooseAsync, "POST").AllowAnonymous();
        return Task.CompletedTask;
    }

    /// <summary>Remembers the look. The page's script has already shown it; without a script the page is loaded again.</summary>
    private static async ValueTask<WebResult> ChooseAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        if (!VisitorLook.Choose(request.HttpContext, Text("theme"), Text("scheme"), Text("size")))
            return WebResult.Problem(400, "There is no such look.");
        return request.IsWebLogicClient ? WebResult.NoContent() : WebResult.Redirect(WebUrl.SafeReturnUrl(Text("back"), "/themes"));

        string? Text(string name) => form[name] is { Count: > 0 } value && !string.IsNullOrEmpty(value[0]) ? value[0] : null;
    }
}
