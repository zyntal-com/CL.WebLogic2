namespace Showcase.Orders;

/// <summary>Where an order is.</summary>
public enum OrderStatus
{
    /// <summary>Not sent yet.</summary>
    Draft,

    /// <summary>Accepted, waiting for payment.</summary>
    Open,

    /// <summary>Paid too late.</summary>
    Overdue,

    /// <summary>Done.</summary>
    Paid
}
