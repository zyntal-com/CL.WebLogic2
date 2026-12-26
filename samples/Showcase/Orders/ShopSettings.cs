namespace Showcase.Orders;

/// <summary>The shop's own settings.</summary>
public sealed class ShopSettings
{
    /// <summary>Orders per page.</summary>
    public int PageSize { get; set; } = 8;

    /// <summary>The goal for a month.</summary>
    public int Goal { get; set; } = 400;

    /// <summary>Tell everybody who has the site open when an order changes.</summary>
    public bool LiveMessages { get; set; } = true;

    /// <summary>Show drafts among all orders.</summary>
    public bool ShowDrafts { get; set; } = true;

    /// <summary>The shop's name.</summary>
    public string ShopName { get; set; } = "Harbour";

    /// <summary>Who runs it.</summary>
    public string? Owner { get; set; }
}
