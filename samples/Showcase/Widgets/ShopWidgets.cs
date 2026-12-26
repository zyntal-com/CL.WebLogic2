using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Widgets.Models;
using CL.WebLogic.Widgets.Services;
using Showcase.Orders;

namespace Showcase.Widgets;

/// <summary>What happened lately. The page's script loads it again when the server says something changed.</summary>
public sealed class ShopWidgets : IWebContributor
{
    private readonly ShopStore _store;

    /// <summary>Creates the contributor.</summary>
    public ShopWidgets(ShopStore store) => _store = store;

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapWidget("activity", async (_, ct) => WebWidgetResult.Template("widgets/activity", new
        {
            Items = await _store.ReadAsync(s => s.Activity.Take(6).Select(a => new { a.At, a.Text, a.Tone, a.Order }).ToList(), ct).ConfigureAwait(false)
        }), o =>
        {
            o.AllowAnonymous();
            o.Description = "The latest changes to orders";
            o.RefreshSeconds = 60; // "5m ago" gets older; changes come at once, over realtime
        });
        return Task.CompletedTask;
    }
}
