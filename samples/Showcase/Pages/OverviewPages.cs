using System.Globalization;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Orders;

namespace Showcase.Pages;

/// <summary>The first page: the shop at a glance.</summary>
public sealed class OverviewPages : IWebContributor
{
    private const int Days = 14;
    private readonly ShopStore _store;
    private readonly TimeProvider _time;

    /// <summary>Creates the contributor.</summary>
    public OverviewPages(ShopStore store, TimeProvider time)
    {
        _store = store;
        _time = time;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/", ShowAsync).AllowAnonymous().WithName("overview");
        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var now = _time.GetLocalNow();
        var model = await _store.ReadAsync(state =>
        {
            var month = state.Orders.Where(o => o.Status != OrderStatus.Draft && o.Created >= now.AddDays(-30)).Sum(o => o.Total);
            var share = (int)Math.Min(100, Math.Round(month / (state.Settings.Goal * 1000m) * 100));
            var perDay = Enumerable.Range(0, Days).Select(back => now.Date.AddDays(back - Days + 1))
                .Select(day => state.Orders.Where(o => o.Created.LocalDateTime.Date == day).Sum(o => o.Total)).ToList();
            return new
            {
                Greeting = now.Hour switch { < 11 => "Good morning", < 18 => "Good afternoon", _ => "Good evening" },
                Shop = state.Settings.ShopName,
                Month = month.ToString("N0", CultureInfo.InvariantCulture),
                Open = state.Orders.Count(o => o.Status == OrderStatus.Open),
                Overdue = state.Orders.Count(o => o.Status == OrderStatus.Overdue),
                Drafts = state.Orders.Count(o => o.Status == OrderStatus.Draft),
                Share = share,
                state.Settings.Goal,
                Spark = string.Join(',', perDay.Select(v => v.ToString("0", CultureInfo.InvariantCulture))),
                Best = perDay.Max().ToString("N0", CultureInfo.InvariantCulture),
                Days,
                Orders = state.Orders.OrderByDescending(o => o.Number).Take(6).Select(o => OrderRows.Row(o, "/")).ToList()
            };
        }, cancellationToken).ConfigureAwait(false);
        return WebResult.Page("templates/overview", model, PageMeta.Title("Overview"));
    }
}
