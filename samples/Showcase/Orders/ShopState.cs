namespace Showcase.Orders;

/// <summary>Everything in the file.</summary>
public sealed class ShopState
{
    /// <summary>All orders.</summary>
    public List<Order> Orders { get; set; } = [];

    /// <summary>What happened, newest first.</summary>
    public List<Activity> Activity { get; set; } = [];

    /// <summary>The settings.</summary>
    public ShopSettings Settings { get; set; } = new();
}
