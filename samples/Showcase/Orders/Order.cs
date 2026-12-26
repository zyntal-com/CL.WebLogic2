namespace Showcase.Orders;

/// <summary>An order, as it is stored.</summary>
public sealed class Order
{
    /// <summary>The number people use.</summary>
    public int Number { get; set; }

    /// <summary>What it is about.</summary>
    public string Title { get; set; } = "";

    /// <summary>Who bought it.</summary>
    public string Customer { get; set; } = "";

    /// <summary>Where it is.</summary>
    public OrderStatus Status { get; set; }

    /// <summary>Free labels.</summary>
    public List<string> Labels { get; set; } = [];

    /// <summary>The day it is delivered.</summary>
    public DateOnly DeliverOn { get; set; }

    /// <summary>The time, when one was agreed.</summary>
    public TimeOnly? Time { get; set; }

    /// <summary>How it is sent.</summary>
    public string Shipping { get; set; } = "post";

    /// <summary>In percent.</summary>
    public int Discount { get; set; }

    /// <summary>The ribbon's colour when it is wrapped as a gift.</summary>
    public string? Ribbon { get; set; }

    /// <summary>A note for the packers.</summary>
    public string? Note { get; set; }

    /// <summary>The products.</summary>
    public List<OrderLine> Lines { get; set; } = [];

    /// <summary>When it was made.</summary>
    public DateTimeOffset Created { get; set; }

    /// <summary>What to pay, after the discount.</summary>
    public decimal Total => Math.Round(Lines.Sum(line => line.Quantity * line.Price) * (100 - Discount) / 100m, 2);
}
