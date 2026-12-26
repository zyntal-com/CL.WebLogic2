namespace Showcase.Orders;

/// <summary>A product on an order.</summary>
/// <param name="Product">What.</param>
/// <param name="Quantity">How many.</param>
/// <param name="Price">For one.</param>
public sealed record OrderLine(string Product, int Quantity, decimal Price);
