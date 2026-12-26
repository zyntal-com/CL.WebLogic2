using System.Globalization;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Runtime.Services;
using Showcase.Forms;
using Showcase.Orders;

namespace Showcase.Pages;

/// <summary>The order list and the order form. All of it works without JavaScript; with it, pages change without a reload.</summary>
public sealed class OrderPages : IWebContributor
{
    private const string FormTemplate = "templates/orders/edit";
    private const int BoardLength = 12;
    private const int UploadLimit = 3 * 1024 * 1024;
    private readonly OrderDesk _desk;
    private readonly OrderFormValidator _rules;

    /// <summary>Creates the contributor.</summary>
    public OrderPages(OrderDesk desk, TimeProvider time)
    {
        _desk = desk;
        _rules = new OrderFormValidator(desk, time);
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/orders", ListAsync).AllowAnonymous();
        builder.MapPage("/orders/new", (r, _) =>
        {
            r.Forms.Prefill(new OrderForm { Lines = [new OrderLineForm()] });
            return ValueTask.FromResult<WebResult>(FormPage(null));
        }).AllowAnonymous();
        builder.MapPage("/orders/new", (r, ct) => SaveAsync(r, null, ct), "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(UploadLimit);
        builder.MapPage("/orders/{number:int}", EditAsync).AllowAnonymous();
        builder.MapPage("/orders/{number:int}", async (r, ct) => await FindAsync(r, ct).ConfigureAwait(false) is { } order ? await SaveAsync(r, order, ct).ConfigureAwait(false) : WebResult.Status(404), "POST")
            .AllowAnonymous().WithRateLimit("forms").WithBodyLimit(UploadLimit);

        builder.MapPage("/orders/board", async (_, ct) => WebResult.Page("templates/orders/board", new
        {
            Lanes = (await _desk.BoardAsync(BoardLength, ct).ConfigureAwait(false)).Select(lane => new
            {
                Key = lane.Key.ToString().ToLowerInvariant(),
                Name = lane.Key.ToString(),
                Tone = OrderRows.Tone(lane.Key),
                lane.Value.Count,
                Orders = lane.Value.Select(o => OrderRows.Row(o, "/orders/board")).ToList()
            }).ToList()
        }, PageMeta.Title("Order board"))).AllowAnonymous();
        builder.MapApi("/orders/move", MoveAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(4096);
        builder.MapPage("/orders/paid", PayManyAsync, "POST").AllowAnonymous().WithRateLimit("forms");
        builder.MapApi("/orders/{number:int}/paid", (r, ct) => RowActionAsync(r, async n => await _desk.MarkPaidAsync([n], ct).ConfigureAwait(false) > 0, "is paid", ct), "POST").AllowAnonymous().WithRateLimit("forms");
        builder.MapApi("/orders/{number:int}/delete", (r, ct) => RowActionAsync(r, n => _desk.DeleteAsync(n, ct), "is deleted", ct), "POST").AllowAnonymous().WithRateLimit("forms");
        return Task.CompletedTask;
    }

    // ── The list ──────────────────────────────────────────────────────────────

    private async ValueTask<WebResult> ListAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var page = await _desk.ListAsync(OrderQuery.From(request), cancellationToken).ConfigureAwait(false);
        var query = page.Query;
        var here = query.Url;
        return WebResult.Page("templates/orders/list", new
        {
            Orders = page.Orders.Select(o => OrderRows.Row(o, here)).ToList(),
            page.Count,
            Back = here,
            query.Search,
            StatusName = query.Status?.ToString().ToLowerInvariant(),
            Tabs = new[] { (OrderStatus?)null, OrderStatus.Open, OrderStatus.Overdue, OrderStatus.Paid, OrderStatus.Draft }.Select(status => new
            {
                Name = status?.ToString() ?? "All",
                Url = (query with { Status = status, Page = 1 }).Url,
                Current = status == query.Status,
                Count = status is { } s ? page.PerStatus[s] : (int?)null
            }).ToList(),
            Columns = new[] { ("number", "Order", ""), ("customer", "Customer", ""), ("deliver", "Deliver on", ""), ("total", "Total", "wui-end") }.ToDictionary(
                c => c.Item1, c => (object)new { Name = c.Item2, Url = query.SortUrl(c.Item1), Sort = query.SortState(c.Item1) }),
            Previous = query.Page > 1 ? (query with { Page = query.Page - 1 }).Url : null,
            Next = query.Page < page.PageCount ? (query with { Page = query.Page + 1 }).Url : null,
            Pages = Enumerable.Range(1, page.PageCount).Where(n => n == 1 || n == page.PageCount || Math.Abs(n - query.Page) <= 2)
                .Select(n => new { Number = n, (query with { Page = n }).Url, Current = n == query.Page, Gap = n > 1 && (n == page.PageCount ? n - query.Page > 3 : n == query.Page - 2 && n > 2) }).ToList(),
            Several = page.PageCount > 1
        }, PageMeta.Title("Orders"));
    }

    /// <summary>The ticked rows, sent by an ordinary form.</summary>
    private async ValueTask<WebResult> PayManyAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        var numbers = form["number"].Take(100).Select(v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0).Where(n => n > 0).ToHashSet();
        var changed = await _desk.MarkPaidAsync(numbers, cancellationToken).ConfigureAwait(false);
        var message = numbers.Count == 0 ? "Tick the orders that are paid first." : changed == 1 ? "1 order is marked as paid." : $"{changed} orders are marked as paid.";
        return FormResult.Success(message, WebUrl.SafeReturnUrl(form["back"], "/orders"));
    }

    /// <summary>An action in a row's menu: does it, says so, and shows the list again.</summary>
    private static async ValueTask<WebResult> RowActionAsync(WebRequestContext request, Func<int, Task<bool>> act, string done, CancellationToken cancellationToken)
    {
        // Where to go afterwards is all the body says, so there need not be one; read first, so a broken one changes nothing.
        var body = request.HttpContext.Request.ContentLength is > 0 ? await request.BindJsonAsync<RowAction>(cancellationToken).ConfigureAwait(false) : null;
        if (body is { IsValid: false })
            return body.ToProblem();
        if (!request.TryGetRouteValue<int>("number", out var number) || !await act(number).ConfigureAwait(false))
            return WebResult.Problem(409, "Nothing changed", "The order was changed by somebody else. Load the page again.");
        return WebResult.Commands(WebCommand.Toast($"Order {number} {done}."), WebCommand.Navigate(WebUrl.SafeReturnUrl(body?.Model?.Back, "/orders")));
    }

    private sealed record RowAction(string? Back);

    /// <summary>What data-wui="drag" sends when an order lands: its id, and the list it came to.</summary>
    private async ValueTask<WebResult> MoveAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<Drop>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var drop = body.Model!;
        if (!int.TryParse(drop.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || !Enum.TryParse<OrderStatus>(drop.To, ignoreCase: true, out var status) || !Enum.IsDefined(status))
            return WebResult.Problem(400, "That cannot be moved.");
        return await _desk.MoveAsync(number, status, cancellationToken).ConfigureAwait(false) is { } problem ? WebResult.Problem(409, "Not moved", problem) : WebResult.NoContent();
    }

    private sealed record Drop(string? Id, string? To);

    // ── The form ──────────────────────────────────────────────────────────────

    private async Task<Order?> FindAsync(WebRequestContext request, CancellationToken cancellationToken) =>
        request.TryGetRouteValue<int>("number", out var number) ? await _desk.FindAsync(number, cancellationToken).ConfigureAwait(false) : null;

    private async ValueTask<WebResult> EditAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (await FindAsync(request, cancellationToken).ConfigureAwait(false) is not { } order)
            return WebResult.Status(404);
        request.Forms.Prefill(new OrderForm
        {
            Title = order.Title,
            Customer = order.Customer,
            Status = order.Status.ToString(),
            Labels = [.. order.Labels],
            DeliverOn = order.DeliverOn,
            Time = order.Time,
            Shipping = order.Shipping,
            Discount = order.Discount,
            Gift = order.Ribbon is not null,
            Ribbon = order.Ribbon ?? "#c2410c",
            Note = order.Note,
            Lines = [.. order.Lines.Select(l => new OrderLineForm { Product = l.Product, Quantity = l.Quantity, Price = l.Price })]
        });
        return FormPage(order);
    }

    private static PageResult FormPage(Order? order) =>
        WebResult.Page(FormTemplate, FormModel(order), PageMeta.Title(order is null ? "New order" : $"Order {order.Number}"));

    private static object FormModel(Order? order) => new
    {
        Heading = order is null ? "New order" : $"Order {order.Number}",
        Order = order is null ? null : OrderRows.Row(order, "/orders"),
        Lines = order?.Lines.Select(l => new { l.Product, l.Quantity, Price = OrderRows.Money(l.Price), Total = OrderRows.Money(l.Price * l.Quantity) }).ToList()
    };

    private async ValueTask<WebResult> SaveAsync(WebRequestContext request, Order? existing, CancellationToken cancellationToken)
    {
        var submission = await request.Forms.BindAsync<OrderForm>(cancellationToken).ConfigureAwait(false);
        var form = submission.Model;
        if (submission.IsValid && await _rules.TitleErrorAsync(form, existing?.Number ?? 0, cancellationToken).ConfigureAwait(false) is { } taken)
            submission.AddError(nameof(OrderForm.Title), taken);
        if (!submission.IsValid)
            return submission.Invalid(submission.Rejected ? null : "Please check the marked fields.", FormTemplate, FormModel(existing)); // a rejected form says why itself

        var saved = await _desk.SaveAsync(new Order
        {
            Number = existing?.Number ?? 0,
            Title = form.Title!.Trim(),
            Customer = form.Customer!,
            Status = Enum.Parse<OrderStatus>(form.Status!),
            Labels = form.Labels,
            DeliverOn = form.DeliverOn!.Value,
            Time = form.Time,
            Shipping = form.Shipping!,
            Discount = form.Discount,
            Ribbon = form.Gift ? form.Ribbon : null,
            Note = form.Note,
            Lines = [.. form.Lines.Select(l => new OrderLine(l.Product!, l.Quantity ?? 1, l.Price ?? 0))]
        }, cancellationToken).ConfigureAwait(false);
        if (saved is null)
            return submission.AddError("", existing is null ? "The shop is full: delete an order first." : "Somebody deleted this order meanwhile.").Invalid(null, FormTemplate, FormModel(existing));
        var file = form.Attachments.Count > 0 ? $" Checked files: {string.Join(", ", form.Attachments.Select(a => $"{a.FileName} ({a.DetectedType})"))}." : "";
        return FormResult.Success($"Order {saved.Number} is saved.{file}", "/orders");
    }
}
