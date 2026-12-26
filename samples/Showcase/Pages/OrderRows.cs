using System.Globalization;
using System.Text.Json;
using Showcase.Orders;

namespace Showcase.Pages;

/// <summary>Orders as the templates show them: every text is ready to write.</summary>
internal static class OrderRows
{
    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.InvariantCulture);

    public static string Tone(OrderStatus status) => status switch
    {
        OrderStatus.Paid => "success",
        OrderStatus.Open => "info",
        OrderStatus.Overdue => "danger",
        _ => "neutral"
    };

    /// <param name="order">The order.</param>
    /// <param name="back">Where a row's action returns to.</param>
    public static object Row(Order order, string back) => new
    {
        order.Number,
        order.Title,
        order.Customer,
        Status = order.Status.ToString(),
        Tone = Tone(order.Status),
        Paid = order.Status == OrderStatus.Paid,
        order.Labels,
        DeliverOn = order.DeliverOn.ToString("d MMM yyyy", CultureInfo.InvariantCulture),
        Total = Money(order.Total),
        Payload = JsonSerializer.Serialize(new { back })
    };
}
