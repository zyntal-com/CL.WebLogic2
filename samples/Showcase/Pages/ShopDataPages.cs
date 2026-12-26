using System.Globalization;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using Showcase.Orders;

namespace Showcase.Pages;

/// <summary>What charts and menus fetch for themselves.</summary>
public sealed class ShopDataPages : IWebContributor
{
    private const int Days = 30;
    private readonly ShopStore _store;
    private readonly TimeProvider _time;

    /// <summary>Creates the contributor.</summary>
    public ShopDataPages(ShopStore store, TimeProvider time)
    {
        _store = store;
        _time = time;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/charts", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/charts", null, PageMeta.Title("Charts")))).AllowAnonymous();

        // A chart takes rows as they are: the first column runs along the bottom, the numbers are its lines.
        builder.MapApi("/charts/sales", async (_, ct) =>
        {
            var today = _time.GetLocalNow().Date;
            return WebResult.Json(await _store.ReadAsync(state => Enumerable.Range(0, Days).Select(back => today.AddDays(back - Days + 1)).Select(day =>
            {
                var orders = state.Orders.Where(o => o.Created.LocalDateTime.Date == day).ToList();
                return new { day = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), paid = orders.Where(o => o.Status == OrderStatus.Paid).Sum(o => o.Total), waiting = orders.Where(o => o.Status != OrderStatus.Paid).Sum(o => o.Total) };
            }).ToList(), ct).ConfigureAwait(false));
        }).AllowAnonymous();
        builder.MapApi("/charts/customers", async (_, ct) => WebResult.Json(await _store.ReadAsync(state => state.Orders.GroupBy(o => o.Customer)
            .Select(g => new { customer = g.Key, total = g.Sum(o => o.Total) }).OrderByDescending(c => c.total).Take(6).ToList(), ct).ConfigureAwait(false))).AllowAnonymous();

        // A panel of the menu: a template of this site, put together when somebody opens it.
        builder.MapPage("/menu/news", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Fragment("templates/menu-news", null))).AllowAnonymous();

        // A menu whose levels are fetched when they are opened: customers, their statuses, their orders.
        builder.MapApi("/menu/customers", async (_, ct) => WebResult.Json(await _store.ReadAsync(state => state.Orders.GroupBy(o => o.Customer).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new { text = g.Key, badge = g.Count(), src = "/menu/customers/" + Uri.EscapeDataString(g.Key) }).ToList(), ct).ConfigureAwait(false))).AllowAnonymous();
        builder.MapApi("/menu/customers/{name}", async (r, ct) =>
        {
            var name = r.GetRouteValue("name");
            return WebResult.Json(await _store.ReadAsync(state => state.Orders.Where(o => o.Customer == name).GroupBy(o => o.Status).OrderBy(g => g.Key).Select(g => new
            {
                text = g.Key.ToString(),
                items = g.OrderByDescending(o => o.Number).Take(8).Select(o => new { text = $"{o.Number} {o.Title}", href = $"/orders/{o.Number}" }).ToList()
            }).ToList(), ct).ConfigureAwait(false));
        }).AllowAnonymous();
        return Task.CompletedTask;
    }
}
