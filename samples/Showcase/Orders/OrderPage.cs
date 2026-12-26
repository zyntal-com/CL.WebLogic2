namespace Showcase.Orders;

/// <summary>One page of the list.</summary>
/// <param name="Orders">The orders on it.</param>
/// <param name="Count">How many the search found.</param>
/// <param name="PageCount">How many pages that is.</param>
/// <param name="Query">The list, with a page number that exists.</param>
/// <param name="PerStatus">How many orders each status has.</param>
public sealed record OrderPage(IReadOnlyList<Order> Orders, int Count, int PageCount, OrderQuery Query, IReadOnlyDictionary<OrderStatus, int> PerStatus);
