using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;

namespace Showcase.Orders;

/// <summary>What the shop does with orders. Every change is written down and told to the pages that are open.</summary>
public sealed class OrderDesk
{
    private const int MostOrders = 1000;
    private const int MostActivity = 40;
    private readonly ShopStore _store;
    private readonly WebRealtimeHub _hub;
    private readonly TimeProvider _time;

    /// <summary>Creates the desk.</summary>
    public OrderDesk(ShopStore store, WebRealtimeHub hub, TimeProvider time)
    {
        _store = store;
        _hub = hub;
        _time = time;
    }

    /// <summary>One page of orders.</summary>
    public Task<OrderPage> ListAsync(OrderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return _store.ReadAsync(state =>
        {
            var words = query.Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = state.Orders
                .Where(o => query.Status is { } status ? o.Status == status : state.Settings.ShowDrafts || o.Status != OrderStatus.Draft)
                .Where(o => words.All(w => $"{o.Number} {o.Title} {o.Customer}".Contains(w, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            IEnumerable<Order> sorted = query.Sort switch
            {
                "customer" => found.OrderBy(o => o.Customer, StringComparer.CurrentCultureIgnoreCase).ThenBy(o => o.Number),
                "deliver" => found.OrderBy(o => o.DeliverOn).ThenBy(o => o.Number),
                "total" => found.OrderBy(o => o.Total).ThenBy(o => o.Number),
                _ => found.OrderBy(o => o.Number)
            };
            if (query.Descending)
                sorted = sorted.Reverse();
            var size = state.Settings.PageSize;
            var pages = Math.Max(1, (found.Count + size - 1) / size);
            var page = Math.Min(query.Page, pages);
            return new OrderPage([.. sorted.Skip((page - 1) * size).Take(size)], found.Count, pages, query with { Page = page },
                Enum.GetValues<OrderStatus>().ToDictionary(s => s, s => state.Orders.Count(o => o.Status == s)));
        }, cancellationToken);
    }

    /// <summary>One order, or null.</summary>
    public Task<Order?> FindAsync(int number, CancellationToken cancellationToken) =>
        _store.ReadAsync(state => state.Orders.Find(o => o.Number == number), cancellationToken);

    /// <summary>True when another order of the same customer has this title.</summary>
    public Task<bool> TitleTakenAsync(string title, string? customer, int except, CancellationToken cancellationToken) =>
        _store.ReadAsync(state => state.Orders.Exists(o => o.Number != except && o.Customer == customer && string.Equals(o.Title, title.Trim(), StringComparison.OrdinalIgnoreCase)), cancellationToken);

    /// <summary>Saves a new order (number 0) or replaces one; null when it is gone or the shop is full.</summary>
    public async Task<Order?> SaveAsync(Order order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var isNew = order.Number == 0;
        var saved = await _store.ChangeAsync(state =>
        {
            if (isNew)
            {
                if (state.Orders.Count >= MostOrders)
                    return false;
                order.Number = state.Orders.Select(o => o.Number).DefaultIfEmpty(1000).Max() + 1;
                order.Created = _time.GetUtcNow();
                state.Orders.Add(order);
            }
            else
            {
                var at = state.Orders.FindIndex(o => o.Number == order.Number);
                if (at < 0)
                    return false;
                order.Created = state.Orders[at].Created;
                state.Orders[at] = order;
            }
            Write(state, isNew ? "was created" : "was changed", "info", order.Number);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        if (!saved)
            return null;
        await TellAsync($"Order {order.Number} {(isNew ? "was created" : "was changed")}.", cancellationToken).ConfigureAwait(false);
        return order;
    }

    /// <summary>Marks orders as paid; returns how many changed.</summary>
    public async Task<int> MarkPaidAsync(IReadOnlyCollection<int> numbers, CancellationToken cancellationToken)
    {
        var changed = await _store.ChangeAsync(state =>
        {
            var orders = state.Orders.Where(o => numbers.Contains(o.Number) && o.Status != OrderStatus.Paid).ToList();
            foreach (var order in orders)
            {
                order.Status = OrderStatus.Paid;
                Write(state, "was paid", "success", order.Number);
            }
            return orders.Count;
        }, cancellationToken).ConfigureAwait(false);
        if (changed > 0)
            await TellAsync(changed == 1 ? "An order was paid." : $"{changed} orders were paid.", cancellationToken).ConfigureAwait(false);
        return changed;
    }

    /// <summary>Gives an order another status, pulled there on the board. Null when it is gone.</summary>
    public async Task<string?> MoveAsync(int number, OrderStatus status, CancellationToken cancellationToken)
    {
        var problem = await _store.ChangeAsync(state =>
        {
            if (state.Orders.Find(o => o.Number == number) is not { } order)
                return "The order is gone. Load the page again.";
            if (order.Status == OrderStatus.Paid && status == OrderStatus.Draft)
                return "A paid order cannot become a draft again.";
            if (order.Status != status)
            {
                order.Status = status;
                Write(state, "is now " + status.ToString().ToLowerInvariant(), status == OrderStatus.Paid ? "success" : status == OrderStatus.Overdue ? "danger" : "info", number);
            }
            return null;
        }, cancellationToken).ConfigureAwait(false);
        if (problem is not null)
            return problem;
        await _hub.PublishAsync("showcase.moved", new { id = number, to = status.ToString().ToLowerInvariant() }, WebRealtimeAudience.Public, cancellationToken: cancellationToken).ConfigureAwait(false);
        await TellAsync($"Order {number} is now {status.ToString().ToLowerInvariant()}.", cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>The newest orders of every status, for the board.</summary>
    public Task<IReadOnlyDictionary<OrderStatus, List<Order>>> BoardAsync(int most, CancellationToken cancellationToken) =>
        _store.ReadAsync(state => (IReadOnlyDictionary<OrderStatus, List<Order>>)Enum.GetValues<OrderStatus>().ToDictionary(
            status => status, status => state.Orders.Where(o => o.Status == status).OrderByDescending(o => o.Number).Take(most).ToList()), cancellationToken);

    /// <summary>Deletes an order.</summary>
    public async Task<bool> DeleteAsync(int number, CancellationToken cancellationToken)
    {
        var gone = await _store.ChangeAsync(state =>
        {
            if (state.Orders.RemoveAll(o => o.Number == number) == 0)
                return false;
            Write(state, "was deleted", "danger", number);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        if (gone)
            await TellAsync($"Order {number} was deleted.", cancellationToken).ConfigureAwait(false);
        return gone;
    }

    private void Write(ShopState state, string text, string tone, int number)
    {
        state.Activity.Insert(0, new Activity(_time.GetUtcNow(), text, tone, number));
        if (state.Activity.Count > MostActivity)
            state.Activity.RemoveRange(MostActivity, state.Activity.Count - MostActivity);
    }

    /// <summary>Everyone may see the list, so everyone may hear about it.</summary>
    private async Task TellAsync(string message, CancellationToken cancellationToken)
    {
        var aloud = await _store.ReadAsync(state => state.Settings.LiveMessages, cancellationToken).ConfigureAwait(false);
        await _hub.PublishAsync("showcase.orders", new { message, aloud }, WebRealtimeAudience.Public, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
